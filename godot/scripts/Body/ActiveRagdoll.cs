using System;
using System.Collections.Generic;
using Godot;
using OneBrain.Core;

namespace OneBrain.Godot.Body
{
    /// <summary>What one channel asks of the body this physics frame (from <see cref="BodyInputRouter.GetEffective"/>).</summary>
    public struct ChannelDrive
    {
        /// <summary>A human (owner, pilot or hijacker) drives it; false = automatic assistance.</summary>
        public bool Human;
        public bool Idle;
        public bool Frozen;
        public ChannelInput Input;
    }

    /// <summary>
    /// Physics-driven character: 15 rigid bodies joined by limited joints, kept upright and moved by
    /// controllers (PD torques and forces) rather than by playing animation clips. Each body channel
    /// steers only its own part, so the motion that comes out is whatever the six players together
    /// ask for, including the arguments.
    /// Axes: world +X east, +Z south (toward the camera), +Y up. Input axis Y maps to world Z.
    /// </summary>
    public partial class ActiveRagdoll : Node3D
    {
        // ------------------------------------------------------------ tuning
        public const float StandHeight = 0.98f;      // pelvis centre above the floor
        public const float WalkSpeed = 1.9f;
        public const float Reach = 0.95f;
        public const float FallSeconds = 2.4f;
        public const float GetUpSeconds = 0.9f;

        // ------------------------------------------------------------ parts
        public RigidBody3D Pelvis, Chest, Head;
        public readonly RigidBody3D[] UpperArm = new RigidBody3D[2], ForeArm = new RigidBody3D[2], Hand = new RigidBody3D[2];
        public readonly RigidBody3D[] Thigh = new RigidBody3D[2], Shin = new RigidBody3D[2], Foot = new RigidBody3D[2];
        public readonly List<RigidBody3D> Parts = new List<RigidBody3D>();
        private readonly Dictionary<RigidBody3D, float> _inertia = new Dictionary<RigidBody3D, float>();

        // ------------------------------------------------------------ state readable by the game
        public float Balance { get; private set; } = 1f;
        public bool Fallen { get; private set; }
        public bool Splits { get; private set; }
        public bool Crouching { get; private set; }
        /// <summary>0..1: how far the body is bent over so an empty hand can reach the ground.</summary>
        public float Stoop { get; private set; }
        private float _stoopHold, _stoopGrace;
        private readonly bool[] _lowReach = new bool[2];
        public bool Bracing { get; private set; }
        public float FacingYaw { get; private set; }      // radians, 0 = facing +X, PI/2 = facing +Z
        public float LookYaw { get; private set; }
        public float GaitPhase { get; private set; }
        public Vector3 DesiredVelocity { get; private set; }
        public readonly Vector3[] HandTarget = new Vector3[2];
        public readonly Grab[] Grip = { new Grab(), new Grab() };
        /// <summary>Who caused the last fall (largest balance drain), for evidence.</summary>
        public BodyChannel? LastFallCulprit { get; private set; }
        public event Action<BodyChannel?> FellOver;
        public event Action<int, Prop> Released;
        public event Action<int, Prop> Grabbed;

        private float _fallTimer, _getUp = 1f, _tiltTimer;
        private readonly float[] _blame = new float[BodyChannels.Count];
        private readonly bool[] _grabWas = new bool[2];
        private float _totalMass;
        private Vector3 _spawn;

        public sealed class Grab
        {
            public Prop Prop;
            public Generic6DofJoint3D Joint;
            public bool Holding => Prop != null;
        }

        public Vector3 PelvisPos => Pelvis.GlobalPosition;
        public Vector3 Forward => new Vector3(Mathf.Cos(FacingYaw), 0, Mathf.Sin(FacingYaw));
        /// <summary>Left = -1, right = +1 side vector (right-handed: facing +X means right is +Z).</summary>
        public Vector3 Side(int i) => (i == 0 ? -1f : 1f) * new Vector3(-Mathf.Sin(FacingYaw), 0, Mathf.Cos(FacingYaw));

        // ============================================================ construction

        public void Build(Vector3 spawn, float yaw = -Mathf.Pi / 2)
        {
            _spawn = spawn;
            FacingYaw = LookYaw = yaw;
            var rot = new Basis(Vector3.Up, -yaw - Mathf.Pi / 2); // model space faces -Z; rotate to the facing
            Vector3 At(float x, float y, float z) => spawn + rot * new Vector3(x, y, z);
            // model space: +X right, -Z forward, +Y up
            Pelvis = Part("Pelvis", 9f, Capsule(0.17f, 0.42f, horizontal: true), At(0, StandHeight, 0));
            Chest = Part("Chest", 13f, Capsule(0.21f, 0.62f), At(0, StandHeight + 0.38f, 0));
            Head = Part("Head", 4f, new SphereShape3D { Radius = 0.17f }, At(0, StandHeight + 0.86f, 0));
            for (int i = 0; i < 2; i++)
            {
                float s = i == 0 ? -1 : 1;
                UpperArm[i] = Part(i == 0 ? "UpperArmL" : "UpperArmR", 2.2f, Capsule(0.065f, 0.34f), At(s * 0.31f, StandHeight + 0.47f, 0));
                ForeArm[i] = Part(i == 0 ? "ForeArmL" : "ForeArmR", 1.5f, Capsule(0.055f, 0.3f), At(s * 0.31f, StandHeight + 0.17f, 0));
                Hand[i] = Part(i == 0 ? "HandL" : "HandR", 0.7f, new SphereShape3D { Radius = 0.075f }, At(s * 0.31f, StandHeight - 0.02f, 0));
                Thigh[i] = Part(i == 0 ? "ThighL" : "ThighR", 5.5f, Capsule(0.085f, 0.46f), At(s * 0.12f, StandHeight - 0.3f, 0));
                Shin[i] = Part(i == 0 ? "ShinL" : "ShinR", 3.5f, Capsule(0.07f, 0.42f), At(s * 0.12f, StandHeight - 0.68f, 0));
                Foot[i] = Part(i == 0 ? "FootL" : "FootR", 1.2f, new BoxShape3D { Size = new Vector3(0.13f, 0.08f, 0.26f) }, At(s * 0.12f, 0.045f, -0.05f));
                Foot[i].PhysicsMaterialOverride = new PhysicsMaterial { Friction = 0.6f };
            }
            foreach (var a in Parts) foreach (var b in Parts) if (a != b) a.AddCollisionExceptionWith(b);

            // joints: twist axis = joint X for cone-twist; hinge axis = joint Z
            Cone(Pelvis, Chest, At(0, StandHeight + 0.12f, 0), Vector3.Up, 0.45f, 0.5f);
            Cone(Chest, Head, At(0, StandHeight + 0.7f, 0), Vector3.Up, 0.6f, 1.2f);
            for (int i = 0; i < 2; i++)
            {
                float s = i == 0 ? -1 : 1;
                Cone(Chest, UpperArm[i], At(s * 0.31f, StandHeight + 0.62f, 0), Vector3.Down, 1.7f, 1.2f);
                Hinge(UpperArm[i], ForeArm[i], At(s * 0.31f, StandHeight + 0.31f, 0), rot * Vector3.Right, -2.5f, 0.05f);
                Cone(ForeArm[i], Hand[i], At(s * 0.31f, StandHeight + 0.03f, 0), Vector3.Down, 0.6f, 0.6f);
                Cone(Pelvis, Thigh[i], At(s * 0.12f, StandHeight - 0.08f, 0), Vector3.Down, 1.3f, 0.4f);
                Hinge(Thigh[i], Shin[i], At(s * 0.12f, StandHeight - 0.5f, 0), rot * Vector3.Right, 0f, 2.4f);
                Cone(Shin[i], Foot[i], At(s * 0.12f, 0.09f, 0), Vector3.Down, 0.5f, 0.3f);
            }
            _totalMass = 0;
            foreach (var p in Parts) _totalMass += p.Mass;
        }

        private static Shape3D Capsule(float r, float h, bool horizontal = false)
            => new CapsuleShape3D { Radius = r, Height = h };

        private RigidBody3D Part(string name, float mass, Shape3D shape, Vector3 pos)
        {
            var b = new RigidBody3D { Name = name, Mass = mass, CanSleep = false, ContinuousCd = true, AngularDamp = 2f, LinearDamp = 0.1f };
            b.CollisionLayer = PhysicsLayers.Body;
            b.CollisionMask = PhysicsLayers.World | PhysicsLayers.Props;
            var cs = new CollisionShape3D { Shape = shape };
            if (shape is CapsuleShape3D && name == "Pelvis") cs.Rotation = new Vector3(0, 0, Mathf.Pi / 2);
            b.AddChild(cs);
            AddChild(b);
            b.GlobalPosition = pos;
            Parts.Add(b);
            return b;
        }

        private void Cone(RigidBody3D a, RigidBody3D b, Vector3 at, Vector3 twistAxis, float swing, float twist)
        {
            var j = new ConeTwistJoint3D();
            j.SetParam(ConeTwistJoint3D.Param.SwingSpan, swing);
            j.SetParam(ConeTwistJoint3D.Param.TwistSpan, twist);
            AddJoint(j, a, b, new Transform3D(BasisWithX(twistAxis), at));
        }

        private void Hinge(RigidBody3D a, RigidBody3D b, Vector3 at, Vector3 axis, float lower, float upper)
        {
            var j = new HingeJoint3D();
            j.SetFlag(HingeJoint3D.Flag.UseLimit, true);
            j.SetParam(HingeJoint3D.Param.LimitLower, lower);
            j.SetParam(HingeJoint3D.Param.LimitUpper, upper);
            AddJoint(j, a, b, new Transform3D(BasisWithZ(axis), at));
        }

        /// <summary>
        /// Configures a joint completely (bodies and placement) before it enters the tree, so it is
        /// wired once. Setting NodeB on a joint already in the tree makes Godot 4.7 rewire it and log
        /// connect/disconnect errors.
        /// </summary>
        private void AddJoint(Joint3D j, RigidBody3D a, RigidBody3D b, Transform3D global)
        {
            j.NodeA = a.GetPath();
            j.NodeB = b.GetPath();
            j.Transform = GlobalTransform.AffineInverse() * global;
            AddChild(j);
        }

        private static Basis BasisWithX(Vector3 x)
        {
            x = x.Normalized();
            var up = Mathf.Abs(x.Dot(Vector3.Up)) > 0.9f ? Vector3.Forward : Vector3.Up;
            var z = x.Cross(up).Normalized();
            var y = z.Cross(x).Normalized();
            return new Basis(x, y, z);
        }

        private static Basis BasisWithZ(Vector3 z)
        {
            z = z.Normalized();
            var up = Mathf.Abs(z.Dot(Vector3.Up)) > 0.9f ? Vector3.Forward : Vector3.Up;
            var x = up.Cross(z).Normalized();
            var y = z.Cross(x).Normalized();
            return new Basis(x, y, z);
        }

        // ============================================================ control

        private float Inertia(RigidBody3D b)
        {
            if (_inertia.TryGetValue(b, out var i)) return i;
            var st = PhysicsServer3D.BodyGetDirectState(b.GetRid());
            if (st == null) return b.Mass * 0.02f;
            var inv = st.InverseInertia;
            float avg = (inv.X + inv.Y + inv.Z) / 3f;
            i = avg > 1e-6f ? 1f / avg : b.Mass * 0.02f;
            _inertia[b] = i;
            return i;
        }

        /// <summary>PD torque that turns a body toward a target orientation.</summary>
        private void Orient(RigidBody3D b, Basis target, float kp, float kd, float maxTorque)
        {
            var q = new Quaternion(target.Orthonormalized()) * new Quaternion(b.GlobalBasis.Orthonormalized()).Inverse();
            if (q.W < 0) q = -q;
            float angle = 2f * Mathf.Acos(Mathf.Clamp(q.W, -1f, 1f));
            Vector3 axis = angle > 1e-4f ? new Vector3(q.X, q.Y, q.Z).Normalized() : Vector3.Zero;
            var torque = (axis * angle * kp - b.AngularVelocity * kd) * Inertia(b);
            b.ApplyTorque(torque.LimitLength(maxTorque));
        }

        /// <summary>PD force that pulls a body's centre toward a point.</summary>
        private static void Pull(RigidBody3D b, Vector3 target, float kp, float kd, float massScale, float maxForce)
        {
            var f = ((target - b.GlobalPosition) * kp - b.LinearVelocity * kd) * massScale;
            b.ApplyCentralForce(f.LimitLength(maxForce));
        }

        private static Vector2 Axis(in ChannelDrive d) => new Vector2(d.Input.AxisX, d.Input.AxisY).LimitLength(1f);

        private void Drain(float amount, BodyChannel? culprit)
        {
            if (Bracing) amount *= 0.5f;
            Balance -= amount;
            if (culprit.HasValue) _blame[(int)culprit.Value] += amount;
        }

        public void Knock(float amount, BodyChannel? culprit = null) => Drain(amount, culprit);

        /// <summary>One physics step. drives is indexed by <see cref="BodyChannel"/>.</summary>
        public void Drive(ChannelDrive[] drives, float dt, Func<Vector3, float> surfaceHeight, Func<Vector3, float> reachSurface = null)
        {
            bool frozen = drives[0].Frozen;
            var torso = drives[(int)BodyChannel.Torso];
            var head = drives[(int)BodyChannel.Head];
            Crouching = !frozen && torso.Human && torso.Input.Action;
            Bracing = !frozen && torso.Human && torso.Input.Grab;

            // ---------------------------------------------------------- stoop: an empty hand pushed out over low ground
            // (holding Grab or Use) bends the whole body down so it can reach the floor or the garden soil
            for (int i = 0; i < 2; i++)
            {
                var d = drives[i == 0 ? (int)BodyChannel.LeftArm : (int)BodyChannel.RightArm];
                _lowReach[i] = false;
                if (frozen || Fallen || !d.Human || Grip[i].Holding || !(d.Input.Grab || d.Input.Action)) continue;
                var a = Axis(d);
                if (a.Length() < (_stoopHold > 0f ? 0.05f : 0.3f)) continue;
                var sh = Chest.GlobalTransform * new Vector3(i == 0 ? -0.31f : 0.31f, 0.24f, 0);
                var tgt = new Vector3(sh.X + a.X * Reach, 0, sh.Z + a.Y * Reach);
                var probe = reachSurface ?? surfaceHeight;
                if (probe(tgt) >= 0.3f) continue;
                if (_stoopHold <= 0f)
                {
                    // only start bending down when standing nearly still and reaching at open ground,
                    // not while walking up to a table (the floor just short of its edge is low too)
                    var v = Pelvis.LinearVelocity; v.Y = 0;
                    var reachDir = new Vector3(a.X, 0, a.Y).Normalized();
                    if (v.Length() > 0.8f || probe(tgt + reachDir * 0.3f) >= 0.3f) continue;
                }
                _lowReach[i] = true; _stoopHold = 0.6f;
            }
            _stoopHold = Mathf.Max(0f, _stoopHold - dt);
            Stoop = Mathf.MoveToward(Stoop, _stoopHold > 0f && !Fallen ? 1f : 0f, dt * 3.5f);
            _stoopGrace = Mathf.Max(Stoop, _stoopGrace - dt * 0.7f); // the chest needs a moment to straighten up

            // ---------------------------------------------------------- legs decide where the body goes
            var legs = new[] { drives[(int)BodyChannel.LeftLeg], drives[(int)BodyChannel.RightLeg] };
            var dir = new Vector2[2];
            for (int i = 0; i < 2; i++) dir[i] = legs[i].Human && !frozen ? Axis(legs[i]) : Vector2.Zero;
            // automatic assistance: a vacant leg mirrors its partner at 75%
            for (int i = 0; i < 2; i++) if (!legs[i].Human && legs[1 - i].Human) dir[i] = dir[1 - i] * 0.75f;
            Vector2 move;
            Splits = false;
            if (dir[0].Length() > 0.3f && dir[1].Length() > 0.3f && dir[0].Normalized().Dot(dir[1].Normalized()) < -0.3f)
            {
                Splits = true;
                move = Vector2.Zero;
                Drain(0.35f * dt, legs[0].Human ? BodyChannel.LeftLeg : BodyChannel.RightLeg);
            }
            else
            {
                move = (dir[0] + dir[1]) * 0.5f;
                bool limp = (dir[0].Length() < 0.1f) != (dir[1].Length() < 0.1f);
                if (limp) move *= 0.55f;
            }
            float speedMul = Crouching ? 0.5f : 1f;
            DesiredVelocity = new Vector3(move.X, 0, move.Y) * WalkSpeed * speedMul;

            // ---------------------------------------------------------- torso decides the facing
            if (!frozen)
            {
                var ta = Axis(torso);
                if (torso.Human && ta.Length() > 0.3f) FacingYaw = TurnToward(FacingYaw, Mathf.Atan2(ta.Y, ta.X), 4.5f * dt);
                else if (DesiredVelocity.Length() > 0.3f && !torso.Human) FacingYaw = TurnToward(FacingYaw, Mathf.Atan2(DesiredVelocity.Z, DesiredVelocity.X), 3f * dt);
                var ha = Axis(head);
                float look = head.Human && ha.Length() > 0.3f ? Mathf.Atan2(ha.Y, ha.X) : FacingYaw;
                float rel = Mathf.Clamp(Mathf.AngleDifference(FacingYaw, look), -1.4f, 1.4f);
                LookYaw = FacingYaw + rel;
            }

            // ---------------------------------------------------------- balance and falling
            var up = Chest.GlobalBasis.Y;
            float tilt = Mathf.Acos(Mathf.Clamp(up.Dot(Vector3.Up), -1f, 1f));
            _tiltTimer = tilt > 1.0f + _stoopGrace * 1.1f && !Fallen && _getUp >= 1f ? _tiltTimer + dt : 0f;
            if (!Fallen && !frozen && (Balance <= 0f || _tiltTimer > 0.35f)) FallNow();
            if (Fallen)
            {
                bool help = torso.Human && torso.Input.Action;
                _fallTimer -= dt * (help ? 1.6f : 1f);
                if (_fallTimer <= 0f) { Fallen = false; _getUp = 0f; Balance = 0.6f; }
            }
            else
            {
                _getUp = Mathf.Min(1f, _getUp + dt / GetUpSeconds);
                if (!Splits) Balance = Mathf.Min(1f, Balance + 0.22f * dt);
            }
            // frozen (meetings, role reveal): no player input, but the body keeps standing on assistance

            float strength = Fallen ? 0f : 0.35f + 0.65f * Mathf.SmoothStep(0f, 1f, _getUp);
            bool gettingUp = !Fallen && _getUp < 1f;
            float wobble = (1f - Balance) * 0.35f;

            // ---------------------------------------------------------- stand: hover spring + upright torques
            var pelvisPos = Pelvis.GlobalPosition;
            float ground = surfaceHeight(pelvisPos);
            float height = StandHeight - (Crouching ? 0.22f : 0f) - (Splits ? 0.25f : 0f) - Stoop * 0.42f;
            float above = pelvisPos.Y - ground;
            if (gettingUp)
            {
                // stand-up assist: haul the chest and pelvis back over the feet
                Pull(Chest, new Vector3(pelvisPos.X, ground + height + 0.4f, pelvisPos.Z), 60f, 12f, Chest.Mass + Head.Mass + 4f, 1800f);
                Pull(Pelvis, new Vector3(pelvisPos.X, ground + height, pelvisPos.Z), 40f, 10f, _totalMass * 0.5f, 2400f);
            }
            if (strength > 0f && above < height + 0.45f)
            {
                float lift = (_totalMass * 9.8f + (height - above) * 2600f - Pelvis.LinearVelocity.Y * 380f) * strength;
                Pelvis.ApplyCentralForce(new Vector3(0, Mathf.Clamp(lift, 0, _totalMass * 25f), 0));
            }
            float leanFwd = Mathf.Clamp(DesiredVelocity.Length() * 0.08f, 0f, 0.2f) + (Crouching ? 0.35f : 0f) + Stoop * 1.05f;
            float t = Time.GetTicksMsec() / 1000f;
            var bodyBasis = YawBasis(FacingYaw)
                * new Basis(Vector3.Right, -leanFwd + Mathf.Sin(t * 9.5f) * wobble * 0.3f)
                * new Basis(Vector3.Forward, Mathf.Sin(t * 7f) * wobble * 0.4f + (Splits ? Mathf.Sin(t * 17f) * 0.15f : 0f));
            float stiff = Bracing ? 1.6f : 1f;
            Orient(Pelvis, YawBasis(FacingYaw), 260f * strength * stiff, 30f * strength, 900f);
            Orient(Chest, bodyBasis, 320f * strength * stiff, 34f * strength, 1100f);
            Orient(Head, YawBasis(LookYaw), 160f * strength, 14f * strength, 200f);

            // walk: drive the pelvis (and a little of the chest) toward the desired velocity
            if (strength > 0f)
            {
                var v = Pelvis.LinearVelocity; v.Y = 0;
                var f = (DesiredVelocity - v) * _totalMass * 7f * strength;
                Pelvis.ApplyCentralForce(f.LimitLength(_totalMass * 14f) * 0.75f);
                Chest.ApplyCentralForce(f.LimitLength(_totalMass * 14f) * 0.25f);
            }

            // ---------------------------------------------------------- feet: procedural stepping
            var vel = Pelvis.LinearVelocity; vel.Y = 0;
            float speed = vel.Length();
            GaitPhase += dt * (3.2f + speed * 4.4f) * (speed > 0.15f || Splits ? 1f : 0f);
            for (int i = 0; i < 2; i++)
            {
                var hipGround = pelvisPos + Side(i) * 0.13f; hipGround.Y = ground;
                Vector3 target;
                if (Fallen) continue;
                if (Splits)
                {
                    var d = new Vector3(dir[i].X, 0, dir[i].Y).Normalized();
                    target = hipGround + d * 0.55f;
                    target.Y = ground + 0.05f;
                }
                else
                {
                    float ph = GaitPhase + i * Mathf.Pi;
                    var stride = speed > 0.15f ? vel.Normalized() * Mathf.Min(0.32f, 0.12f + speed * 0.14f) : Vector3.Zero;
                    target = hipGround + vel * 0.12f + stride * Mathf.Sin(ph);
                    float lift = speed > 0.15f ? Mathf.Max(0f, Mathf.Cos(ph)) * 0.16f : 0f;
                    target.Y = ground + 0.05f + lift;
                }
                Pull(Foot[i], target, 260f * strength, 22f * strength, Foot[i].Mass + Shin[i].Mass, 900f);
                Orient(Foot[i], YawBasis(FacingYaw), 90f * strength, 8f * strength, 60f);
                // keep the knee bending forward
                Shin[i].ApplyCentralForce(Forward * 25f * strength);
            }

            // ---------------------------------------------------------- arms: reach toward the hand targets
            for (int i = 0; i < 2; i++)
            {
                var ch = i == 0 ? BodyChannel.LeftArm : BodyChannel.RightArm;
                var d = drives[(int)ch];
                var shoulder = Chest.GlobalTransform * new Vector3(i == 0 ? -0.31f : 0.31f, 0.24f, 0);
                Vector3 target;
                float armStrength;
                if (d.Human && !Fallen)
                {
                    var a = Axis(d);
                    var flat = new Vector3(a.X, 0, a.Y) * Reach;
                    if (Crouching) flat *= 1.15f;
                    target = new Vector3(shoulder.X, 0, shoulder.Z) + flat;
                    // rest the hand on whatever surface is under the target, or hold it at chest height
                    float surf = (reachSurface ?? surfaceHeight)(target);
                    float y = surf > 0.3f ? surf + 0.12f : (a.Length() < 0.25f ? shoulder.Y - 0.45f : shoulder.Y - 0.2f);
                    if (Grip[i].Holding && surf < 0.3f) y = Mathf.Max(y, shoulder.Y - 0.25f);
                    if (_lowReach[i] || (Stoop > 0.3f && !Grip[i].Holding && surf < 0.3f && (d.Input.Grab || d.Input.Action))) y = surf + 0.07f;
                    target.Y = y;
                    armStrength = 1f;
                }
                else
                {
                    // assisted arm: relaxed at the side, slightly forward (keeps holding what it holds)
                    target = shoulder + Side(i) * 0.08f + Forward * (Grip[i].Holding ? 0.35f : 0.1f) + Vector3.Down * (Grip[i].Holding ? 0.25f : 0.55f);
                    armStrength = Fallen ? 0f : 0.45f;
                }
                // keep within reach of the shoulder (arms are not rubber in 3D)
                var off = target - shoulder;
                float reach = Reach * (1f + Stoop * 0.35f);
                if (off.Length() > reach) target = shoulder + off.Normalized() * reach;
                HandTarget[i] = target;
                float armMass = Hand[i].Mass + ForeArm[i].Mass + UpperArm[i].Mass + (Grip[i].Holding ? Grip[i].Prop.Mass : 0f);
                Pull(Hand[i], target, 220f * armStrength, 20f * armStrength, armMass, 500f);
                // gravity compensation so arms do not sag
                if (armStrength > 0f)
                {
                    UpperArm[i].ApplyCentralForce(Vector3.Up * UpperArm[i].Mass * 9.8f * armStrength);
                    ForeArm[i].ApplyCentralForce(Vector3.Up * ForeArm[i].Mass * 9.8f * armStrength);
                }
                UpdateGrip(i, d, ch);
            }
        }

        // ============================================================ grabbing

        private void UpdateGrip(int i, in ChannelDrive d, BodyChannel ch)
        {
            bool want = d.Human ? d.Input.Grab : Grip[i].Holding; // assistance never lets go
            if (Fallen && Grip[i].Holding) want = false;
            // sticky hands: while grab is held, the hand catches whatever it touches
            if (want && !Grip[i].Holding && (d.Human || !_grabWas[i]))
            {
                var prop = Prop.Nearest(Hand[i].GlobalPosition, 0.22f, this);
                if (prop != null) Attach(i, prop);
            }
            else if (!want && Grip[i].Holding) Release(i, Vector3.Zero);
            _grabWas[i] = want;
        }

        public void Attach(int i, Prop prop)
        {
            if (prop.HeldBy != null && prop.HeldBy != this) prop.HeldBy.ReleaseProp(prop);
            // snap the prop into the palm so held things sit in the hand, not floating beside it
            var hp = Hand[i].GlobalPosition;
            var dir = prop.GlobalPosition - hp;
            if (dir.Length() > 0.075f + prop.GrabRadius * 0.7f) prop.GlobalPosition = hp + dir.Normalized() * (0.075f + prop.GrabRadius * 0.7f);
            var j = new Generic6DofJoint3D();
            AddChild(j);
            j.GlobalPosition = hp;
            if (prop.KeepUpright)
            {
                // containers swing freely on the grip and level themselves (see Prop), so carried soup stays in
                j.SetFlagX(Generic6DofJoint3D.Flag.EnableAngularLimit, false);
                j.SetFlagY(Generic6DofJoint3D.Flag.EnableAngularLimit, false);
                j.SetFlagZ(Generic6DofJoint3D.Flag.EnableAngularLimit, false);
            }
            j.NodeA = Hand[i].GetPath();
            j.NodeB = prop.GetPath();
            Grip[i].Prop = prop;
            Grip[i].Joint = j;
            prop.OnGrabbed(this, i);
            Grabbed?.Invoke(i, prop);
        }

        public void ReleaseProp(Prop prop)
        {
            for (int i = 0; i < 2; i++) if (Grip[i].Prop == prop) Release(i, Vector3.Zero);
        }

        public void Release(int i, Vector3 impulse)
        {
            var g = Grip[i];
            if (!g.Holding) return;
            var prop = g.Prop;
            g.Joint.QueueFree();
            g.Joint = null;
            g.Prop = null;
            prop.OnReleased(this, i);
            if (impulse != Vector3.Zero) prop.ApplyCentralImpulse(impulse);
            Released?.Invoke(i, prop);
        }

        private void FallNow()
        {
            Fallen = true;
            _fallTimer = FallSeconds;
            Balance = 0f;
            int worst = -1; float most = 0f;
            for (int c = 0; c < _blame.Length; c++) if (_blame[c] > most) { most = _blame[c]; worst = c; }
            LastFallCulprit = worst >= 0 ? (BodyChannel?)(BodyChannel)worst : null;
            Array.Clear(_blame, 0, _blame.Length);
            for (int i = 0; i < 2; i++) Release(i, Vector3.Zero);
            FellOver?.Invoke(LastFallCulprit);
        }

        /// <summary>Moves the whole body (standing, empty-handed) to a new spot, e.g. when the mission starts.</summary>
        public void Teleport(Vector3 pelvisFloorPos, float yaw)
        {
            for (int i = 0; i < 2; i++) Release(i, Vector3.Zero);
            var offset = new Vector3(pelvisFloorPos.X, pelvisFloorPos.Y + StandHeight, pelvisFloorPos.Z) - Pelvis.GlobalPosition;
            var rot = new Basis(Vector3.Up, -(yaw - FacingYaw));
            var centre = Pelvis.GlobalPosition;
            foreach (var part in Parts)
            {
                var t = part.GlobalTransform;
                var rel = t.Origin - centre;
                part.GlobalTransform = new Transform3D(rot * t.Basis, centre + rot * rel + offset);
                part.LinearVelocity = Vector3.Zero;
                part.AngularVelocity = Vector3.Zero;
            }
            FacingYaw = yaw;
            LookYaw = yaw;
            Balance = 1f;
            Fallen = false;
            _getUp = 1f;
            _tiltTimer = 0f;
            Array.Clear(_blame, 0, _blame.Length);
        }

        public static Basis YawBasis(float yaw) => new Basis(Vector3.Up, -yaw - Mathf.Pi / 2);

        private static float TurnToward(float from, float to, float maxStep)
        {
            float d = Mathf.AngleDifference(from, to);
            return from + Mathf.Clamp(d, -maxStep, maxStep);
        }
    }

    public static class PhysicsLayers
    {
        public const uint World = 1, Body = 2, Props = 4;
    }
}
