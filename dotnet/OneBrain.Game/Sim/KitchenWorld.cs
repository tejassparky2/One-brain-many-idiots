using System;
using System.Collections.Generic;
using OneBrain.Core;

namespace OneBrain.Game.Sim
{
    /// <summary>What one body channel receives this tick (built from BodyInputRouter.GetEffective).</summary>
    public struct ChannelDrive
    {
        public bool Human;
        public bool Idle;
        public ChannelInput Input;
    }

    /// <summary>The world's only way to touch match rules: report physical facts, read task gates.</summary>
    public interface IMatchBridge
    {
        TaskState TaskState(string taskId);
        int TaskSteps(string taskId);
        bool ReportStep(string taskId, int stepIndex);
        void ReportSetback(string taskId);
        void ReportEvent(PhysicalEvent evt);
    }

    public enum WorldEventKind
    {
        Grab, Drop, Throw, Break, Spill, Fall, GetUp, Bump, Kick, Chop, ChopSlip, Dial, Stir, Tip, Ladle,
        Absorb, TaskStep, WrongDelivery, Delivered, CartWarning, CartHit, LightsOut, LightsOn, SlickWarning, Ping, Tug,
        Dig, Unearth,
    }

    public struct WorldEvent
    {
        public WorldEventKind Kind;
        public BodyChannel? Channel;
        public Vec2 Pos;
        public string Text;
    }

    public sealed class WorldObject
    {
        public int Id;
        public ObjKind Kind;
        public Vec2 Pos, Vel;
        public float Z;
        public bool OnCounter;
        /// <summary>Bit 0 = left hand, bit 1 = right hand.</summary>
        public int HeldMask;
        public bool Hidden;
        public float RespawnTimer;
        public float FlyTimer;
        public float Wobble;
        public BodyChannel? LastChannel;
        // container state
        public readonly List<ObjKind> Contents = new List<ObjKind>();
        public bool Chopped;
        public bool Veg;
        public bool SoupReady;
        public bool Full;

        public bool Available => !Hidden && RespawnTimer <= 0;
        public bool Held => HeldMask != 0;
        public float Radius => Kind == ObjKind.Pot ? 0.2f : Kind == ObjKind.PrepBowl ? 0.16f : Kind == ObjKind.SoupBowl ? 0.13f : 0.09f;
        public bool Fragile => Kind == ObjKind.SoupBowl;
        public bool TwoHandable => Kind == ObjKind.PrepBowl || Kind == ObjKind.Pot || Kind == ObjKind.SoupBowl;
        public bool Heavy => (Kind == ObjKind.Pot && (Veg || SoupReady)) || (Kind == ObjKind.SoupBowl && Full);
    }

    public sealed class Hand
    {
        public Vec2 Offset, Pos, Vel;
        public int Held = -1;
        public bool Steadying;
        public bool Reaching;
    }

    public sealed class Foot
    {
        public Vec2 Pos;
        public float Lift;
    }

    public sealed class Puddle
    {
        public Vec2 Pos;
        public float Radius;
        public float TimeLeft;
    }

    public enum ChaosKind { None, Cart, Lights, Slick }

    /// <summary>
    /// Authoritative 2D (top-down) simulation of the shared body in Kitchen Catastrophe.
    /// It is an "assisted active ragdoll" in spirit: players give intents (step direction,
    /// reach direction, grip) and bounded, smoothed motion results. Rendering adds the wobble.
    /// Deterministic for a given seed and input stream.
    /// </summary>
    public sealed class KitchenWorld
    {
        public const float BodyRadius = 0.32f;
        public const float MaxSpeed = 2.2f;
        public const float Reach = 0.95f;
        public const float GrabRadius = 0.36f;
        public const int ChopsNeeded = 8;
        public const float StirRadiansNeeded = 4f * MathF.PI;
        public const float WipeDistanceNeeded = 4f;

        private readonly IMatchBridge _bridge;
        private readonly DeterministicRandom _rng;
        private readonly bool[] _prevAction = new bool[BodyChannels.Count];
        private readonly float[] _blame = new float[BodyChannels.Count];
        private bool _drainedThisTick;

        public float Time { get; private set; }
        public Vec2 BodyPos, BodyVel;
        public float Facing = -MathF.PI / 2; // facing north
        public float HeadAngle = -MathF.PI / 2;
        public float Balance = 1f;
        public bool Fallen;
        public float FallTimer;
        public float Crouch;
        public bool Brace;
        public bool Splits;
        public bool Limping;
        public float StepPhase;
        public readonly Hand[] Hands = { new Hand(), new Hand() };
        public readonly Foot[] Feet = { new Foot(), new Foot() };
        public readonly List<WorldObject> Objects = new List<WorldObject>();
        public readonly List<Puddle> Puddles = new List<Puddle>();
        public readonly List<WorldEvent> Events = new List<WorldEvent>();

        public int Dial = 1;
        public readonly int Recipe;
        public readonly int CorrectCustomer;
        public float DialHold;
        public float StirAccum;
        private float? _lastStirAngle;
        public int ChopCount;
        public float WipeDone;

        public Vec2? PingPos;
        public float PingTimer;

        // chaos director
        public ChaosKind Chaos = ChaosKind.None;
        public bool ChaosWarning;
        public float ChaosTimer;
        public float NextChaosAt;
        public Vec2 ChaosPos;
        public Vec2 CartPos;
        public int CartDir;
        private bool _cartHit;
        public bool Dark => Chaos == ChaosKind.Lights && !ChaosWarning;
        public bool ChaosEnabled = true;

        public KitchenWorld(IMatchBridge bridge, ulong seed)
        {
            _bridge = bridge;
            _rng = new DeterministicRandom(seed);
            Recipe = 1 + _rng.NextInt(5);
            CorrectCustomer = _rng.NextInt(2);
            NextChaosAt = 45f + (float)_rng.NextDouble() * 20f;

            BodyPos = KitchenLayout.Spawn;
            for (int k = 0; k <= (int)ObjKind.Sponge; k++)
            {
                var kind = (ObjKind)k;
                var o = new WorldObject { Id = Objects.Count, Kind = kind };
                PlaceHome(o);
                Objects.Add(o);
            }
            for (int i = 0; i < 2; i++)
            {
                Hands[i].Offset = RestOffset(i);
                Hands[i].Pos = Shoulder(i) + Hands[i].Offset;
                Feet[i].Pos = BodyPos + Side(i) * 0.15f;
            }
        }

        public WorldObject Obj(ObjKind k) => Objects[(int)k];

        // ================================================================ geometry helpers

        public Vec2 FacingDir => Vec2.FromAngle(Facing);
        public Vec2 HeadDir => Vec2.FromAngle(HeadAngle);
        /// <summary>Hand/foot index 0 = left, 1 = right (relative to facing).</summary>
        public Vec2 Side(int i)
        {
            var f = FacingDir;
            return i == 0 ? new Vec2(f.Y, -f.X) : new Vec2(-f.Y, f.X);
        }
        public Vec2 Shoulder(int i) => BodyPos + Side(i) * 0.26f + FacingDir * 0.05f;
        private Vec2 RestOffset(int i) => Side(i) * 0.28f + FacingDir * 0.22f;

        public bool HeadLooksAt(Vec2 p)
        {
            var d = p - BodyPos;
            if (d.Length > 8f) return false;
            return MathF.Abs(MathUtil.WrapAngle(d.Angle - HeadAngle)) < 0.55f;
        }

        private static BodyChannel ArmChannel(int i) => i == 0 ? BodyChannel.LeftArm : BodyChannel.RightArm;
        private static BodyChannel LegChannel(int i) => i == 0 ? BodyChannel.LeftLeg : BodyChannel.RightLeg;

        private void Emit(WorldEventKind kind, Vec2 pos, BodyChannel? ch = null, string text = null)
            => Events.Add(new WorldEvent { Kind = kind, Pos = pos, Channel = ch, Text = text });

        private void Drain(float amount, BodyChannel? culprit)
        {
            if (Brace) amount *= 0.5f;
            Balance -= amount;
            _drainedThisTick = true;
            if (culprit.HasValue) _blame[(int)culprit.Value] += amount;
        }

        private static Vec2 Axis(ChannelDrive d) => new Vec2(d.Input.AxisX, d.Input.AxisY).ClampLength(1f);

        private bool TaskActive(string id, int step)
        {
            var s = _bridge.TaskState(id);
            return (s == TaskState.Available || s == TaskState.InProgress) && _bridge.TaskSteps(id) == step;
        }

        private void Step(string id, int step, Vec2 pos)
        {
            if (_bridge.ReportStep(id, step)) Emit(WorldEventKind.TaskStep, pos, null, id + ":" + step);
        }

        // ================================================================ main step

        public void Step(float dt, ChannelDrive[] drives)
        {
            Time += dt;
            _drainedThisTick = false;

            if (ChaosEnabled) UpdateChaos(dt);

            if (Fallen)
            {
                var torso = drives[(int)BodyChannel.Torso];
                bool helped = torso.Human && torso.Input.Action;
                FallTimer -= dt * (helped ? 2f : 1f);
                BodyVel = Vec2.MoveTowards(BodyVel, Vec2.Zero, 4f * dt);
                if (FallTimer <= 0)
                {
                    Fallen = false;
                    Balance = 0.7f;
                    Emit(WorldEventKind.GetUp, BodyPos);
                }
            }
            else
            {
                Legs(dt, drives);
                TorsoAndHead(dt, drives);
            }

            for (int i = 0; i < 2; i++) Arm(i, dt, drives[(int)ArmChannel(i)]);
            MoveBody(dt);
            UpdateHeld(dt);
            UpdateFree(dt);
            Stations(dt);
            UpdateBalance(dt);

            for (int i = Puddles.Count - 1; i >= 0; i--)
            {
                Puddles[i].TimeLeft -= dt;
                if (Puddles[i].TimeLeft <= 0) Puddles.RemoveAt(i);
            }
            if (PingTimer > 0) { PingTimer -= dt; if (PingTimer <= 0) PingPos = null; }

            for (int c = 0; c < BodyChannels.Count; c++) _prevAction[c] = drives[c].Human && drives[c].Input.Action;
        }

        private bool Pressed(ChannelDrive[] drives, BodyChannel ch) => drives[(int)ch].Human && drives[(int)ch].Input.Action && !_prevAction[(int)ch];

        // ================================================================ legs

        private Vec2 ArmIntent(ChannelDrive[] drives)
        {
            var sum = Vec2.Zero;
            int n = 0;
            for (int i = 0; i < 2; i++)
            {
                var d = drives[(int)ArmChannel(i)];
                if (!d.Human) continue;
                var a = Axis(d);
                if (a.Length > 0.2f) { sum += a; n++; }
            }
            return n == 0 ? Vec2.Zero : (sum / n).ClampLength(1f);
        }

        private void Legs(float dt, ChannelDrive[] drives)
        {
            var dl = drives[(int)BodyChannel.LeftLeg];
            var dr = drives[(int)BodyChannel.RightLeg];
            bool hl = dl.Human && !dl.Idle, hr = dr.Human && !dr.Idle;
            Vec2 L = hl ? Axis(dl) : Vec2.Zero, R = hr ? Axis(dr) : Vec2.Zero;

            // Automatic assistance: a missing leg mirrors its partner at reduced strength; with no
            // human legs at all, the body shuffles slowly toward where the arms are reaching.
            if (!hl && hr) L = R * 0.75f;
            else if (hl && !hr) R = L * 0.75f;
            else if (!hl && !hr) { var a = ArmIntent(drives) * 0.5f; L = a; R = a; }

            Splits = L.Length > 0.4f && R.Length > 0.4f && Vec2.Dot(L.Normalized, R.Normalized) < -0.3f;
            Limping = hl && hr && ((L.Length > 0.3f && R.Length < 0.15f) || (R.Length > 0.3f && L.Length < 0.15f));

            var move = (L + R) * 0.5f;
            var desired = move * MaxSpeed;
            if (Crouch > 0.5f) desired *= 0.6f;
            if (Brace) desired *= 0.6f;
            foreach (var o in Objects) if (o.Held && o.Heavy && (o.HeldMask == 1 || o.HeldMask == 2)) { desired *= 0.75f; break; }
            if (Splits) desired *= 0.15f;
            if (Limping) desired *= 0.8f;

            bool slippery = OnPuddle();
            float accel = slippery ? 1.6f : 9f;

            if (BodyVel.Length > 1.3f && desired.Length > 0.5f && Vec2.Dot(BodyVel.Normalized, desired.Normalized) < -0.3f)
            {
                // Hard reversal at speed: whichever human leg is pushing hardest gets the blame.
                var culprit = L.Length >= R.Length ? LegChannel(0) : LegChannel(1);
                Drain(0.9f * dt, hl || hr ? culprit : (BodyChannel?)null);
            }
            if (Splits) { Drain(0.75f * dt, null); _blame[(int)BodyChannel.LeftLeg] += 0.4f * dt; _blame[(int)BodyChannel.RightLeg] += 0.4f * dt; }
            if (slippery && BodyVel.Length > 1.0f) Drain(0.45f * dt, null);
            if (Limping) Facing = MathUtil.WrapAngle(Facing + MathF.Sin(Time * 9f) * 0.8f * dt);

            BodyVel = Vec2.MoveTowards(BodyVel, desired, accel * dt);

            // Kicks
            for (int i = 0; i < 2; i++)
            {
                var ch = LegChannel(i);
                if (!Pressed(drives, ch)) continue;
                var dir = (i == 0 ? L : R).Normalized;
                if (dir.LengthSq < 0.01f) dir = FacingDir;
                bool hit = false;
                foreach (var o in Objects)
                {
                    if (!o.Available || o.Held || o.OnCounter) continue;
                    if (Vec2.Distance(o.Pos, Feet[i].Pos) < 0.65f) { o.Vel += dir * 4.5f; o.LastChannel = ch; hit = true; }
                }
                Drain(0.05f, ch);
                Emit(WorldEventKind.Kick, Feet[i].Pos, ch, hit ? "hit" : null);
            }

            // Foot animation (sent to clients; purely cosmetic)
            float speed = BodyVel.Length;
            for (int i = 0; i < 2; i++)
            {
                var hip = BodyPos + Side(i) * 0.14f;
                if (Splits)
                {
                    var dir = (i == 0 ? L : R).Normalized;
                    Feet[i].Pos = Vec2.MoveTowards(Feet[i].Pos, hip + dir * 0.45f, 3f * dt);
                    Feet[i].Lift = 0;
                }
                else if (speed > 0.1f)
                {
                    float ph = StepPhase + i * MathF.PI;
                    float amp = MathF.Min(1f, speed / 1.5f);
                    Feet[i].Pos = hip + BodyVel.Normalized * (MathF.Sin(ph) * 0.24f * amp);
                    Feet[i].Lift = MathF.Max(0, MathF.Cos(ph)) * 0.14f * amp;
                }
                else
                {
                    Feet[i].Pos = Vec2.MoveTowards(Feet[i].Pos, hip, 2f * dt);
                    Feet[i].Lift = 0;
                }
            }
            StepPhase += speed * dt * 4.2f;
        }

        private bool OnPuddle()
        {
            foreach (var p in Puddles) if (Vec2.Distance(p.Pos, BodyPos) < p.Radius) return true;
            return false;
        }

        // ================================================================ torso / head

        private void TorsoAndHead(float dt, ChannelDrive[] drives)
        {
            var torso = drives[(int)BodyChannel.Torso];
            bool humanTorso = torso.Human && !torso.Idle;
            float target = Facing;
            float rate = 4f;
            if (humanTorso)
            {
                var a = Axis(torso);
                if (a.Length > 0.3f) target = a.Angle;
                rate = 5.5f;
                Crouch = Math.Clamp(Crouch + (torso.Input.Action ? 4f : -4f) * dt, 0f, 1f);
                Brace = torso.Input.Grab;
            }
            else
            {
                Crouch = Math.Clamp(Crouch - 4f * dt, 0f, 1f);
                Brace = false;
                var intent = ArmIntent(drives);
                if (BodyVel.Length > 0.35f) target = BodyVel.Angle;
                else if (intent.Length > 0.2f) target = intent.Angle;
            }
            Facing = MathUtil.MoveAngle(Facing, target, rate * dt);

            var head = drives[(int)BodyChannel.Head];
            float headTarget = Facing;
            if (head.Human && !head.Idle)
            {
                var a = Axis(head);
                if (a.Length > 0.3f)
                {
                    float rel = Math.Clamp(MathUtil.WrapAngle(a.Angle - Facing), -2.1f, 2.1f);
                    headTarget = Facing + rel;
                }
                else headTarget = HeadAngle;
                if (Pressed(drives, BodyChannel.Head))
                {
                    PingPos = BodyPos + HeadDir * 2.5f;
                    PingTimer = 2.5f;
                    Emit(WorldEventKind.Ping, PingPos.Value, BodyChannel.Head);
                }
            }
            HeadAngle = MathUtil.MoveAngle(HeadAngle, MathUtil.WrapAngle(headTarget), 7f * dt);
        }

        // ================================================================ arms

        private void Arm(int i, float dt, ChannelDrive d)
        {
            var hand = Hands[i];
            var ch = ArmChannel(i);
            Vec2 target = RestOffset(i);
            bool grab, action = false;

            if (Fallen) { grab = false; hand.Reaching = false; }
            else if (d.Human)
            {
                var a = Axis(d);
                hand.Reaching = a.Length >= 0.12f;
                if (hand.Reaching)
                {
                    // Arms can't reach behind the body: clamp to +/-110 degrees of facing.
                    float rel = MathUtil.WrapAngle(a.Angle - Facing);
                    const float limit = 1.92f;
                    if (MathF.Abs(rel) > limit) rel = MathF.Sign(rel) * limit;
                    target = Vec2.FromAngle(Facing + rel) * (a.Length * Reach * (1f + 0.25f * Crouch));
                }
                grab = d.Input.Grab;
                action = d.Input.Action && !_prevAction[(int)ch];
            }
            else
            {
                // Assistance: relax but never let go of something already held.
                grab = hand.Held >= 0;
                hand.Reaching = false;
            }

            // Relaxed hands sharing one object carry it together in front of the chest.
            if (!hand.Reaching && hand.Held >= 0 && Objects[hand.Held].HeldMask == 3) target = FacingDir * 0.4f;

            hand.Offset = Vec2.MoveTowards(hand.Offset, target, 5.5f * dt);
            var newPos = Shoulder(i) + hand.Offset;
            hand.Vel = (newPos - hand.Pos) / dt;
            hand.Pos = newPos;

            if (grab)
            {
                if (hand.Held < 0 && hand.Steadying)
                {
                    // Keep steadying until the grip is released or the hand leaves the board.
                    hand.Steadying = Vec2.Distance(hand.Pos, KitchenLayout.ChoppingBoard) < 0.45f;
                }
                else if (hand.Held < 0)
                {
                    var obj = NearestGrabbable(hand.Pos);
                    if (obj != null)
                    {
                        hand.Held = obj.Id;
                        obj.HeldMask |= 1 << i;
                        obj.OnCounter = false;
                        obj.FlyTimer = 0;
                        obj.Vel = Vec2.Zero;
                        obj.LastChannel = ch;
                        hand.Steadying = false;
                        Emit(WorldEventKind.Grab, obj.Pos, ch, KitchenLayout.Tag(obj.Kind));
                    }
                    else hand.Steadying = Vec2.Distance(hand.Pos, KitchenLayout.ChoppingBoard) < 0.38f;
                }
            }
            else
            {
                hand.Steadying = false;
                if (hand.Held >= 0) Release(i, null);
            }

            if (action && !Fallen) HandAction(i);
        }

        private WorldObject NearestGrabbable(Vec2 p)
        {
            WorldObject best = null;
            float bestD = GrabRadius;
            // While vegetables are being held steady and chopped, a hand on the board steadies
            // the bowl rather than picking it up.
            int chopSteps = _bridge.TaskSteps("chop_vegetables");
            bool bowlLocked = BowlOnBoard() && !Obj(ObjKind.PrepBowl).Chopped && (chopSteps == 1 || chopSteps == 2);
            foreach (var o in Objects)
            {
                if (!o.Available || o.FlyTimer > 0) continue;
                if (bowlLocked && o.Kind == ObjKind.PrepBowl) continue;
                if (o.Held && !o.TwoHandable) continue; // only bowls and the pot can be shared by both hands
                float dd = Vec2.Distance(o.Pos, p) - o.Radius * 0.5f;
                if (dd < bestD) { bestD = dd; best = o; }
            }
            return best;
        }

        private void Release(int i, Vec2? throwVel)
        {
            var hand = Hands[i];
            var o = Objects[hand.Held];
            hand.Held = -1;
            o.HeldMask &= ~(1 << i);
            o.LastChannel = ArmChannel(i);
            if (o.HeldMask != 0) return; // the other hand still has it
            o.Wobble = 0;
            if (throwVel.HasValue)
            {
                o.Vel = throwVel.Value;
                o.FlyTimer = 0.45f;
                o.Z = 1.1f;
                Emit(WorldEventKind.Throw, o.Pos, ArmChannel(i), KitchenLayout.Tag(o.Kind));
                return;
            }
            Land(o, (hand.Vel * 0.5f).ClampLength(3f), ArmChannel(i));
        }

        /// <summary>An object stops being carried/flying and comes to rest somewhere.</summary>
        private void Land(WorldObject o, Vec2 vel, BodyChannel? ch)
        {
            if (KitchenLayout.IsIngredient(o.Kind) && TryAbsorb(o)) return;

            var counter = KitchenLayout.CounterAt(o.Pos);
            if (counter != null)
            {
                o.OnCounter = true;
                o.Z = KitchenLayout.CounterHeight;
                o.Vel = Vec2.Zero;
                OnCounterLanding(o, counter, ch);
                return;
            }

            o.OnCounter = false;
            o.Z = 0;
            o.Vel = vel;
            _bridge.ReportEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectReleased, Channel = ch, ObjectId = KitchenLayout.Tag(o.Kind), ObjectTag = KitchenLayout.Tag(o.Kind) });
            Emit(WorldEventKind.Drop, o.Pos, ch, KitchenLayout.Tag(o.Kind));

            if (o.Kind == ObjKind.Pot && (o.Veg || o.SoupReady)) SpillPot(o, ch);
            else if (o.Fragile) Break(o, ch);
        }

        private void HandAction(int i)
        {
            var hand = Hands[i];
            var ch = ArmChannel(i);
            var held = hand.Held >= 0 ? Objects[hand.Held] : null;
            var pot = Obj(ObjKind.Pot);
            bool potOnStove = pot.Available && !pot.Held && Vec2.Distance(pot.Pos, KitchenLayout.Stove) < 0.3f;

            if (held != null && held.Kind == ObjKind.Knife && Vec2.Distance(hand.Pos, KitchenLayout.ChoppingBoard) < 0.55f)
            {
                var bowl = Obj(ObjKind.PrepBowl);
                bool steady = Hands[1 - i].Steadying;
                if (TaskActive("chop_vegetables", 2) && BowlOnBoard() && steady)
                {
                    ChopCount++;
                    Emit(WorldEventKind.Chop, KitchenLayout.ChoppingBoard, ch);
                    if (ChopCount >= ChopsNeeded) { bowl.Chopped = true; Step("chop_vegetables", 2, KitchenLayout.ChoppingBoard); }
                }
                else Emit(WorldEventKind.ChopSlip, KitchenLayout.ChoppingBoard, ch, steady ? "nothing to chop" : "hold it steady");
                return;
            }
            if (held != null && held.Kind == ObjKind.PrepBowl && potOnStove && Vec2.Distance(held.Pos, pot.Pos) < 0.75f)
            {
                if (TaskActive("cook_soup", 0) && held.Chopped && held.Contents.Count >= 3)
                {
                    held.Contents.Clear();
                    held.Chopped = false;
                    pot.Veg = true;
                    Emit(WorldEventKind.Tip, pot.Pos, ch);
                    Step("cook_soup", 0, pot.Pos);
                }
                return;
            }
            if (held != null && held.Kind == ObjKind.Ladle && potOnStove && Vec2.Distance(hand.Pos, pot.Pos) < 0.65f)
            {
                if (pot.SoupReady)
                {
                    var bowl = Obj(ObjKind.SoupBowl);
                    if (TaskActive("serve_customer", 0) && bowl.Available && !bowl.Full && Vec2.Distance(bowl.Pos, pot.Pos) < 1.0f)
                    {
                        bowl.Full = true;
                        Emit(WorldEventKind.Ladle, bowl.Pos, ch);
                        Step("serve_customer", 0, bowl.Pos);
                    }
                    else Emit(WorldEventKind.Ladle, pot.Pos, ch, "need an empty bowl next to the pot");
                }
                else if (pot.Veg && TaskActive("cook_soup", 2))
                {
                    StirAccum += MathF.PI / 2f; // tapping also stirs (accessibility)
                    Emit(WorldEventKind.Stir, pot.Pos, ch);
                }
                return;
            }
            if (held == null && Vec2.Distance(hand.Pos, KitchenLayout.StoveDial) < 0.45f)
            {
                Dial = Dial % 5 + 1;
                DialHold = 0;
                Emit(WorldEventKind.Dial, KitchenLayout.StoveDial, ch, Dial.ToString());
                return;
            }
            if (held != null)
            {
                var dir = (hand.Pos - Shoulder(i)).Normalized;
                if (dir.LengthSq < 0.01f) dir = FacingDir;
                // Throwing: release everyone's grip on it.
                for (int h = 0; h < 2; h++)
                    if (h != i && Hands[h].Held == held.Id) { Hands[h].Held = -1; held.HeldMask &= ~(1 << h); }
                Release(i, dir * 4.5f + BodyVel);
            }
        }

        // ================================================================ body

        private void MoveBody(float dt)
        {
            BodyPos += BodyVel * dt;
            var push = Vec2.Zero;
            foreach (var c in KitchenLayout.Counters) push += MathUtil.PushOutOfRect(BodyPos, BodyRadius, c.Area);
            var room = KitchenLayout.Room;
            if (BodyPos.X < room.MinX + BodyRadius) push.X += room.MinX + BodyRadius - BodyPos.X;
            if (BodyPos.X > room.MaxX - BodyRadius) push.X -= BodyPos.X - (room.MaxX - BodyRadius);
            if (BodyPos.Y < room.MinY + BodyRadius) push.Y += room.MinY + BodyRadius - BodyPos.Y;
            if (BodyPos.Y > room.MaxY - BodyRadius) push.Y -= BodyPos.Y - (room.MaxY - BodyRadius);

            if (push.LengthSq > 1e-8f)
            {
                BodyPos += push;
                var n = push.Normalized;
                float into = -Vec2.Dot(BodyVel, n);
                if (into > 0)
                {
                    if (into > 1.4f && !Fallen)
                    {
                        Drain(0.3f, null);
                        Emit(WorldEventKind.Bump, BodyPos);
                    }
                    BodyVel += n * into;
                }
            }

            // Walking into loose floor objects shoves them.
            foreach (var o in Objects)
            {
                if (!o.Available || o.Held || o.OnCounter || o.FlyTimer > 0) continue;
                var d = o.Pos - BodyPos;
                float min = BodyRadius + o.Radius;
                if (d.Length < min && d.Length > 1e-4f)
                {
                    o.Pos = BodyPos + d.Normalized * min;
                    o.Vel += d.Normalized * MathF.Max(0.5f, BodyVel.Length * 1.1f);
                }
            }
        }

        private void UpdateBalance(float dt)
        {
            for (int c = 0; c < _blame.Length; c++) _blame[c] *= MathF.Exp(-dt / 3f);
            if (Fallen) return;
            if (!_drainedThisTick) Balance = MathF.Min(1f, Balance + 0.3f * dt);
            if (Balance <= 0f) Fall();
        }

        private void Fall()
        {
            Fallen = true;
            FallTimer = 2.5f;
            Balance = 0f;
            BodyVel *= 0.4f;
            int worst = -1;
            float worstBlame = 0.05f;
            for (int c = 0; c < _blame.Length; c++) if (_blame[c] > worstBlame) { worstBlame = _blame[c]; worst = c; }
            BodyChannel? culprit = worst >= 0 ? (BodyChannel)worst : (BodyChannel?)null;
            _bridge.ReportEvent(new PhysicalEvent { Kind = PhysicalEventKind.CharacterFell, Channel = culprit, ObjectId = "character" });
            Emit(WorldEventKind.Fall, BodyPos, culprit);
            for (int i = 0; i < 2; i++)
            {
                if (Hands[i].Held < 0) continue;
                var o = Objects[Hands[i].Held];
                for (int h = 0; h < 2; h++) if (Hands[h].Held == o.Id) { Hands[h].Held = -1; }
                o.HeldMask = 0;
                o.Pos += new Vec2((float)_rng.NextDouble() - 0.5f, (float)_rng.NextDouble() - 0.5f) * 0.6f;
                o.Pos = ClampToRoom(o.Pos, o.Radius);
                Land(o, BodyVel + new Vec2((float)_rng.NextDouble() - 0.5f, (float)_rng.NextDouble() - 0.5f), ArmChannel(i));
            }
            for (int c = 0; c < _blame.Length; c++) _blame[c] = 0;
        }

        // ================================================================ objects

        private void UpdateHeld(float dt)
        {
            foreach (var o in Objects)
            {
                if (!o.Held) continue;
                bool l = (o.HeldMask & 1) != 0, r = (o.HeldMask & 2) != 0;
                if (l && r)
                {
                    if ((Hands[0].Reaching || Hands[1].Reaching) && Vec2.Distance(Hands[0].Pos, Hands[1].Pos) > 1.05f)
                    {
                        // Tug of war: it slips out of both hands.
                        Hands[0].Held = -1;
                        Hands[1].Held = -1;
                        o.HeldMask = 0;
                        Emit(WorldEventKind.Tug, o.Pos, null, KitchenLayout.Tag(o.Kind));
                        Land(o, (Hands[0].Vel + Hands[1].Vel) * 0.25f, null);
                        continue;
                    }
                    o.Pos = (Hands[0].Pos + Hands[1].Pos) * 0.5f;
                    o.Wobble = MathF.Max(0, o.Wobble - dt);
                }
                else
                {
                    int h = l ? 0 : 1;
                    o.Pos = Hands[h].Pos;
                    if (o.Heavy)
                    {
                        o.Wobble += dt * (0.3f + BodyVel.Length * 0.35f);
                        Drain(0.08f * dt, ArmChannel(h));
                        if (o.Wobble >= 1f) { o.Wobble = 0; SpillContents(o, ArmChannel(h)); }
                    }
                }
                o.Z = 1.0f;

                if (o.Kind == ObjKind.Pot && (o.Veg || o.SoupReady) && Vec2.Distance(o.Pos, KitchenLayout.Stove) > 0.85f)
                {
                    ReleaseFromHands(o);
                    SpillPot(o, o.LastChannel);
                }
                if (o.Kind == ObjKind.SoupBowl && o.Full && TaskActive("serve_customer", 1) && KitchenLayout.HatchArea.DistanceTo(o.Pos) < 1.3f)
                    Step("serve_customer", 1, o.Pos);
            }
        }

        private void ReleaseFromHands(WorldObject o)
        {
            for (int h = 0; h < 2; h++) if (Hands[h].Held == o.Id) Hands[h].Held = -1;
            o.HeldMask = 0;
        }

        private void UpdateFree(float dt)
        {
            foreach (var o in Objects)
            {
                if (o.RespawnTimer > 0)
                {
                    o.RespawnTimer -= dt;
                    if (o.RespawnTimer <= 0) Respawn(o);
                    continue;
                }
                if (o.Hidden || o.Held || o.OnCounter) continue;

                if (o.FlyTimer > 0)
                {
                    o.Pos = ClampToRoom(o.Pos + o.Vel * dt, o.Radius);
                    o.FlyTimer -= dt;
                    o.Z = MathF.Max(0.2f, o.Z - dt * 1.5f);
                    if (KitchenLayout.IsIngredient(o.Kind) && TryAbsorb(o)) continue;
                    if (o.FlyTimer <= 0) Land(o, o.Vel * 0.35f, o.LastChannel);
                    continue;
                }

                o.Pos += o.Vel * dt;
                o.Vel *= MathF.Exp(-2.5f * dt);
                foreach (var c in KitchenLayout.Counters)
                {
                    var push = MathUtil.PushOutOfRect(o.Pos, o.Radius, c.Area);
                    if (push.LengthSq > 0) { o.Pos += push; var n = push.Normalized; o.Vel -= n * (1.5f * Vec2.Dot(o.Vel, n)); }
                }
                var clamped = ClampToRoom(o.Pos, o.Radius);
                if (clamped.X != o.Pos.X) o.Vel.X = -o.Vel.X * 0.5f;
                if (clamped.Y != o.Pos.Y) o.Vel.Y = -o.Vel.Y * 0.5f;
                o.Pos = clamped;
            }
        }

        private static Vec2 ClampToRoom(Vec2 p, float r) => new Vec2(Math.Clamp(p.X, r, KitchenLayout.Width - r), Math.Clamp(p.Y, r, KitchenLayout.Depth - r));

        private void PlaceHome(WorldObject o)
        {
            o.Pos = KitchenLayout.HomeOf(o.Kind);
            o.Vel = Vec2.Zero;
            o.OnCounter = true;
            o.Z = KitchenLayout.CounterHeight;
            o.HeldMask = 0;
            o.FlyTimer = 0;
            o.Wobble = 0;
        }

        private void Respawn(WorldObject o)
        {
            PlaceHome(o);
            o.Hidden = false;
            if (o.Kind == ObjKind.Pot)
            {
                bool cookDone = _bridge.TaskState("cook_soup") == TaskState.Completed;
                o.SoupReady = cookDone;
                o.Veg = cookDone || _bridge.TaskSteps("cook_soup") >= 1;
                StirAccum = 0;
                _lastStirAngle = null;
            }
            if (o.Kind == ObjKind.SoupBowl) o.Full = false;
        }

        private void Break(WorldObject o, BodyChannel? ch)
        {
            _bridge.ReportEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectBroken, Channel = ch, ObjectId = KitchenLayout.Tag(o.Kind), ObjectTag = KitchenLayout.Tag(o.Kind) });
            Emit(WorldEventKind.Break, o.Pos, ch, KitchenLayout.Tag(o.Kind));
            if (o.Kind == ObjKind.SoupBowl)
            {
                if (o.Full) AddPuddle(o.Pos, 0.6f);
                if (_bridge.TaskState("serve_customer") == TaskState.InProgress) _bridge.ReportSetback("serve_customer");
            }
            o.Full = false;
            o.Hidden = true;
            o.RespawnTimer = 3f;
        }

        private void SpillContents(WorldObject o, BodyChannel? ch)
        {
            if (o.Kind == ObjKind.Pot) { ReleaseFromHands(o); SpillPot(o, ch); return; }
            if (o.Kind == ObjKind.SoupBowl && o.Full)
            {
                o.Full = false;
                AddPuddle(o.Pos, 0.55f);
                _bridge.ReportEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectSpilled, Channel = ch, ObjectId = "soup_bowl", ObjectTag = "soup_bowl" });
                Emit(WorldEventKind.Spill, o.Pos, ch, "soup_bowl");
                if (_bridge.TaskState("serve_customer") == TaskState.InProgress) _bridge.ReportSetback("serve_customer");
            }
        }

        private void SpillPot(WorldObject pot, BodyChannel? ch)
        {
            AddPuddle(pot.Pos, 0.75f);
            _bridge.ReportEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectSpilled, Channel = ch, ObjectId = "soup_pot", ObjectTag = "soup_pot" });
            Emit(WorldEventKind.Spill, pot.Pos, ch, "soup_pot");
            var cook = _bridge.TaskState("cook_soup");
            if (cook == TaskState.InProgress) _bridge.ReportSetback("cook_soup");
            pot.Veg = false;
            pot.SoupReady = false;
            pot.Hidden = true;
            pot.RespawnTimer = cook == TaskState.Completed ? 4f : 5f;
        }

        private void AddPuddle(Vec2 p, float r) => Puddles.Add(new Puddle { Pos = ClampToRoom(p, 0.1f), Radius = r, TimeLeft = 20f });

        private bool TryAbsorb(WorldObject ing)
        {
            var bowl = Obj(ObjKind.PrepBowl);
            if (!bowl.Available || Vec2.Distance(bowl.Pos, ing.Pos) > 0.34f) return false;
            if (bowl.Contents.Contains(ing.Kind) || bowl.Chopped) return false;
            int step = bowl.Contents.Count;
            if (!TaskActive("gather_ingredients", step)) return false;
            bowl.Contents.Add(ing.Kind);
            ing.Hidden = true;
            ing.HeldMask = 0;
            ing.FlyTimer = 0;
            Emit(WorldEventKind.Absorb, bowl.Pos, ing.LastChannel, KitchenLayout.Tag(ing.Kind));
            Step("gather_ingredients", step, bowl.Pos);
            return true;
        }

        private void OnCounterLanding(WorldObject o, Counter counter, BodyChannel? ch)
        {
            if (o.Kind == ObjKind.Sponge && Vec2.Distance(o.Pos, KitchenLayout.SinkBasin) < 0.6f && TaskActive("clean_station", 2))
                Step("clean_station", 2, o.Pos);

            if (o.Kind == ObjKind.SoupBowl && o.Full && counter.Name == "hatch")
            {
                var right = CorrectCustomer == 0 ? KitchenLayout.CustomerA : KitchenLayout.CustomerB;
                var wrong = CorrectCustomer == 0 ? KitchenLayout.CustomerB : KitchenLayout.CustomerA;
                if (Vec2.Distance(o.Pos, right) < 0.65f && TaskActive("serve_customer", 2))
                {
                    Emit(WorldEventKind.Delivered, o.Pos, ch);
                    Step("serve_customer", 2, o.Pos);
                }
                else if (Vec2.Distance(o.Pos, wrong) < 0.65f)
                {
                    _bridge.ReportEvent(new PhysicalEvent { Kind = PhysicalEventKind.WrongDelivery, Channel = ch, ObjectId = "soup_bowl", ObjectTag = "soup_bowl" });
                    Emit(WorldEventKind.WrongDelivery, o.Pos, ch);
                    if (_bridge.TaskState("serve_customer") == TaskState.InProgress) _bridge.ReportSetback("serve_customer");
                    o.Full = false;
                    o.Hidden = true;
                    o.RespawnTimer = 2f;
                }
            }
        }

        private bool BowlOnBoard()
        {
            var bowl = Obj(ObjKind.PrepBowl);
            return bowl.Available && bowl.OnCounter && Vec2.Distance(bowl.Pos, KitchenLayout.ChoppingBoard) < 0.45f;
        }

        // ================================================================ stations (continuous checks)

        private void Stations(float dt)
        {
            var bowl = Obj(ObjKind.PrepBowl);
            var pot = Obj(ObjKind.Pot);

            if (TaskActive("chop_vegetables", 0) && bowl.Contents.Count >= 3 && BowlOnBoard())
                Step("chop_vegetables", 0, bowl.Pos);
            if (TaskActive("chop_vegetables", 1) && BowlOnBoard() && (Hands[0].Steadying || Hands[1].Steadying))
                Step("chop_vegetables", 1, bowl.Pos);

            bool potOnStove = pot.Available && !pot.Held && Vec2.Distance(pot.Pos, KitchenLayout.Stove) < 0.3f;
            if (TaskActive("cook_soup", 1) && potOnStove && pot.Veg)
            {
                if (Dial == Recipe) { DialHold += dt; if (DialHold >= 1.2f) Step("cook_soup", 1, KitchenLayout.StoveDial); }
                else DialHold = 0;
            }

            if (TaskActive("cook_soup", 2) && potOnStove && pot.Veg)
            {
                int stirHand = -1;
                for (int i = 0; i < 2; i++)
                    if (Hands[i].Held == (int)ObjKind.Ladle && Vec2.Distance(Hands[i].Pos, pot.Pos) < 0.65f) stirHand = i;
                if (stirHand >= 0)
                {
                    float ang = (Hands[stirHand].Pos - pot.Pos).Angle;
                    if (_lastStirAngle.HasValue)
                    {
                        float delta = MathF.Abs(MathUtil.WrapAngle(ang - _lastStirAngle.Value));
                        if (delta < 1.0f) StirAccum += delta;
                    }
                    _lastStirAngle = ang;
                }
                else _lastStirAngle = null;
                if (StirAccum >= StirRadiansNeeded)
                {
                    pot.SoupReady = true;
                    Emit(WorldEventKind.Stir, pot.Pos, null, "ready");
                    Step("cook_soup", 2, pot.Pos);
                }
            }

            for (int i = 0; i < 2; i++)
            {
                if (Hands[i].Held != (int)ObjKind.Sponge) continue;
                if (TaskActive("clean_station", 0)) Step("clean_station", 0, Hands[i].Pos);
                if (TaskActive("clean_station", 1) && Vec2.Distance(Hands[i].Pos, KitchenLayout.GreaseSpot) < 0.7f)
                {
                    WipeDone += MathF.Min(Hands[i].Vel.Length, 4f) * dt;
                    if (WipeDone >= WipeDistanceNeeded) Step("clean_station", 1, KitchenLayout.GreaseSpot);
                }
            }
        }

        // ================================================================ chaos director

        private void UpdateChaos(float dt)
        {
            if (Chaos == ChaosKind.None)
            {
                if (Time < NextChaosAt) return;
                Chaos = (ChaosKind)(1 + _rng.NextInt(3));
                ChaosWarning = true;
                ChaosTimer = Chaos == ChaosKind.Lights ? 1.5f : 2.5f;
                switch (Chaos)
                {
                    case ChaosKind.Cart:
                        CartDir = _rng.NextInt(2) == 0 ? 1 : -1;
                        ChaosPos = new Vec2(CartDir > 0 ? -0.8f : KitchenLayout.Width + 0.8f, _rng.NextInt(2) == 0 ? 2.2f : 5.9f);
                        CartPos = ChaosPos;
                        _cartHit = false;
                        Emit(WorldEventKind.CartWarning, ChaosPos);
                        break;
                    case ChaosKind.Lights:
                        Emit(WorldEventKind.LightsOut, BodyPos);
                        break;
                    case ChaosKind.Slick:
                        ChaosPos = new Vec2(1.5f + (float)_rng.NextDouble() * 9f, 1.6f + (float)_rng.NextDouble() * 5f);
                        if (KitchenLayout.CounterAt(ChaosPos, 0.9f) != null) ChaosPos = new Vec2(3.2f, 5.8f);
                        Emit(WorldEventKind.SlickWarning, ChaosPos);
                        break;
                }
                return;
            }

            ChaosTimer -= dt;
            if (ChaosWarning)
            {
                if (ChaosTimer > 0) return;
                ChaosWarning = false;
                ChaosTimer = Chaos == ChaosKind.Lights ? 7f : Chaos == ChaosKind.Slick ? 0f : 10f;
                if (Chaos == ChaosKind.Slick) AddPuddle(ChaosPos, 0.95f);
            }

            if (Chaos == ChaosKind.Cart)
            {
                CartPos += new Vec2(CartDir * 3.6f * dt, 0);
                if (!_cartHit && !Fallen && Vec2.Distance(CartPos, BodyPos) < 0.8f)
                {
                    _cartHit = true;
                    Drain(0.6f, null);
                    BodyVel += new Vec2(CartDir * 2.5f, 0);
                    Emit(WorldEventKind.CartHit, BodyPos);
                }
                foreach (var o in Objects)
                    if (o.Available && !o.Held && !o.OnCounter && Vec2.Distance(o.Pos, CartPos) < 0.6f) o.Vel += new Vec2(CartDir * 3f, (float)_rng.NextDouble() - 0.5f);
                if (CartPos.X < -1.5f || CartPos.X > KitchenLayout.Width + 1.5f) EndChaos();
            }
            else if (ChaosTimer <= 0)
            {
                if (Chaos == ChaosKind.Lights) Emit(WorldEventKind.LightsOn, BodyPos);
                EndChaos();
            }
        }

        private void EndChaos()
        {
            Chaos = ChaosKind.None;
            ChaosWarning = false;
            NextChaosAt = Time + 40f + (float)_rng.NextDouble() * 25f;
        }
    }
}
