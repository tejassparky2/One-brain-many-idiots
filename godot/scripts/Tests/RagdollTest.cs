using System;
using Godot;
using OneBrain.Core;
using OneBrain.Godot.Body;

namespace OneBrain.Godot.Tests
{
    /// <summary>
    /// Headless physics checks for the active ragdoll: it stands, walks where the legs push, does the
    /// splits and falls, gets back up, reaches with an arm and grabs a prop.
    /// Run: godot --headless --path godot --fixed-fps 60 -- --test=ragdoll
    /// </summary>
    public partial class RagdollTest : Node3D
    {
        private ActiveRagdoll _body;
        private Prop _cube;
        private int _frame;
        private readonly ChannelDrive[] _drives = new ChannelDrive[BodyChannels.Count];
        private int _failures;
        private string _stage = "";
        private Vector3 _mark;
        private bool _fell;

        public override void _Ready()
        {
            var floor = new StaticBody3D { CollisionLayer = PhysicsLayers.World };
            floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(40, 1, 40) }, Position = new Vector3(0, -0.5f, 0) });
            AddChild(floor);
            var table = new StaticBody3D { CollisionLayer = PhysicsLayers.World };
            table.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1.2f, 0.9f, 0.7f) }, Position = new Vector3(0, 0.45f, -3.2f) });
            AddChild(table);
            _body = new ActiveRagdoll { Name = "Body" };
            AddChild(_body);
            _body.Build(Vector3.Zero, -Mathf.Pi / 2); // facing north (-Z)
            _body.FellOver += _ => _fell = true;
            _cube = new Prop { Kind = PropKind.Tomato, Mass = 0.4f, CollisionLayer = PhysicsLayers.Props, CollisionMask = PhysicsLayers.World | PhysicsLayers.Props | PhysicsLayers.Body };
            _cube.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = 0.07f } });
            AddChild(_cube);
            _cube.GlobalPosition = new Vector3(0.3f, 0.98f, -2.95f);
        }

        private float Surface(Vector3 p)
        {
            using var q = PhysicsRayQueryParameters3D.Create(new Vector3(p.X, 3f, p.Z), new Vector3(p.X, -1f, p.Z), PhysicsLayers.World);
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
            return hit.Count > 0 ? ((Vector3)hit["position"]).Y : 0f;
        }

        private void Set(BodyChannel c, float x, float y, bool grab = false, bool act = false)
            => _drives[(int)c] = new ChannelDrive { Human = true, Input = new ChannelInput { AxisX = x, AxisY = y, Grab = grab, Action = act } };

        private void Check(bool ok, string what)
        {
            GD.Print((ok ? "  ok   " : "  FAIL ") + what);
            if (!ok) _failures++;
        }

        public override void _PhysicsProcess(double delta)
        {
            float dt = (float)delta;
            _frame++;
            float t = _frame / 60f;
            bool At(float sec) => _frame == (int)Mathf.Round(sec * 60f);
            for (int i = 0; i < _drives.Length; i++) _drives[i] = new ChannelDrive { Human = false };
            var p = _body.PelvisPos;

            if (t < 4f) { if (_stage != "stand") { _stage = "stand"; GD.Print("stand still 4 s"); } }
            else if (At(4f))
            {
                Check(!_fell && p.Y > 0.8f, $"standing after 4 s (pelvis y={p.Y:0.00}, balance {_body.Balance:0.00})");
                _mark = p;
                GD.Print("both legs push east 3 s");
            }
            else if (t < 7f) { Set(BodyChannel.LeftLeg, 1, 0); Set(BodyChannel.RightLeg, 1, 0); }
            else if (At(7f))
            {
                Check(!_fell && p.X - _mark.X > 3.5f, $"walked east {p.X - _mark.X:0.00} m (expect > 3.5, ~1.9 m/s)");
                Check(Mathf.Abs(p.Z - _mark.Z) < 0.6f, $"stayed on course (dz {p.Z - _mark.Z:0.00})");
                Check(p.Y > 0.8f, $"upright while walking (pelvis y={p.Y:0.00})");
                GD.Print("legs pull apart (the splits) until it falls");
            }
            else if (t < 11f) { Set(BodyChannel.LeftLeg, -1, 0); Set(BodyChannel.RightLeg, 1, 0); }
            else if (At(11f))
            {
                Check(_fell, "the splits drained balance and the body fell");
                GD.Print("let it get back up");
            }
            else if (t < 16f) { }
            else if (At(16f))
            {
                Check(!_body.Fallen && p.Y > 0.8f, $"got back up (pelvis y={p.Y:0.00})");
                GD.Print("walk to the table and reach for the tomato with the right arm");
            }
            else if (t < 26f)
            {
                var target = new Vector3(0.0f, 0, -2.25f);
                var d = target - new Vector3(p.X, 0, p.Z);
                if (d.Length() > 0.15f) { var n = d.Normalized(); Set(BodyChannel.LeftLeg, n.X, n.Z); Set(BodyChannel.RightLeg, n.X, n.Z); }
                Set(BodyChannel.Torso, 0, -1);
                var hand = _body.Hand[1].GlobalPosition;
                var aim = (_cube.GlobalPosition - (_body.Chest.GlobalPosition + _body.Side(1) * 0.31f)) / ActiveRagdoll.Reach;
                bool near = hand.DistanceTo(_cube.GlobalPosition) < 0.2f;
                Set(BodyChannel.RightArm, aim.X, aim.Z, grab: t > 18f);
            }
            else if (At(26f))
            {
                Check(_body.Grip[1].Holding && _body.Grip[1].Prop == _cube, $"right hand holds the tomato (hand-tomato {_body.Hand[1].GlobalPosition.DistanceTo(_cube.GlobalPosition):0.00} m)");
                GD.Print("carry it back south 2 s");
            }
            else if (t < 28f) { Set(BodyChannel.LeftLeg, 0, 1); Set(BodyChannel.RightLeg, 0, 1); Set(BodyChannel.RightArm, 0, -0.3f, grab: true); }
            else if (At(28f))
            {
                Check(_body.Grip[1].Holding && _cube.GlobalPosition.Y > 0.5f, $"still carrying it (tomato y={_cube.GlobalPosition.Y:0.00})");
                GD.Print(_failures == 0 ? "PASS ragdoll" : "FAIL ragdoll (" + _failures + ")");
                FX.Vfx.QuitGracefully(GetTree(), _failures == 0 ? 0 : 1);
            }
            _body.Drive(_drives, dt, Surface);
            if (_frame % 30 == 0 && t > 17) GD.Print($"    t={t:0.0} tomato={_cube.GlobalPosition} hand={_body.Hand[1].GlobalPosition} tgt={_body.HandTarget[1]} stoop={_body.Stoop:0.00} held={_body.Grip[1].Holding}");
            if (_frame % 60 == 0) GD.Print($"    t={t:0} pelvis=({p.X:0.00},{p.Y:0.00},{p.Z:0.00}) bal={_body.Balance:0.00} fallen={_body.Fallen} splits={_body.Splits}");
        }
    }
}
