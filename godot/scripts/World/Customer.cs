using System;
using Godot;

namespace OneBrain.Godot.World
{
    /// <summary>
    /// A customer: walks paths from the patio navmesh with a little gait, waits at the hatch (bobs,
    /// waves, speech bubble), sits down to eat, cheers or complains. Customers A and B are the two
    /// the recipe can be for; the others are diners who just make the place look busy.
    /// </summary>
    public partial class Customer : Node3D
    {
        public int Index;
        public Label3D Bubble;
        private Node3D _body, _head, _armL, _armR, _mouth, _legL, _legR;
        private float _t, _happy, _angry, _gait, _sit;
        private static readonly string[] Shirts = { "#4dabf7", "#f783ac", "#ffa94d", "#69db7c", "#b197fc", "#ffd43b", "#ff8787" };
        private static readonly string[] Skins = { "#ffd7b5", "#c68c62", "#8d5a3b", "#f1c27d", "#e0ac69" };
        private static readonly string[] Pants = { "#364fc7", "#495057", "#5c3b1e", "#2b8a3e", "#343a40" };

        public bool Walking => _path != null;
        public bool Seated { get; private set; }
        public float Speed = 1.25f;
        private Vector3[] _path;
        private int _next;
        private Action _arrived;
        private float _yaw, _faceYaw;

        public void Build(int index, Vector3 pos)
        {
            Index = index;
            Position = pos;
            _body = new Node3D();
            AddChild(_body);
            var shirt = Look.Toon(Shirts[index % Shirts.Length], 0.7f, true);
            var skin = Look.Toon(Skins[index % Skins.Length], 0.6f, true);
            var pants = Look.Toon(Pants[index % Pants.Length], 0.8f, true);
            Look.Mesh(_body, Look.Capsule(0.3f, 0.8f), shirt, new Vector3(0, 0.86f, 0));
            foreach (int s in new[] { -1, 1 })
            {
                var leg = new Node3D { Position = new Vector3(s * 0.13f, 0.52f, 0) };
                _body.AddChild(leg);
                Look.Mesh(leg, Look.Capsule(0.09f, 0.5f), pants, new Vector3(0, -0.24f, 0));
                Look.Mesh(leg, Look.Box(0.14f, 0.07f, 0.22f), Look.Toon("#2a1d2e", 0.6f), new Vector3(0, -0.49f, -0.04f));
                if (s < 0) _legL = leg; else _legR = leg;
            }
            _head = new Node3D { Position = new Vector3(0, 1.48f, 0) };
            _body.AddChild(_head);
            Look.Mesh(_head, Look.Sphere(0.24f), skin, Vector3.Zero);
            foreach (int s in new[] { -1, 1 })
            {
                Look.Mesh(_head, Look.Sphere(0.045f, 10), Look.Toon("#ffffff", 0.2f), new Vector3(s * 0.085f, 0.04f, -0.2f));
                Look.Mesh(_head, Look.Sphere(0.025f, 8), Look.Toon("#1b1b1b", 0.2f), new Vector3(s * 0.085f, 0.04f, -0.235f));
                var arm = new Node3D { Position = new Vector3(s * 0.33f, 1.1f, 0) };
                _body.AddChild(arm);
                Look.Mesh(arm, Look.Capsule(0.07f, 0.5f), shirt, new Vector3(0, -0.22f, 0));
                Look.Mesh(arm, Look.Sphere(0.08f, 12), skin, new Vector3(0, -0.48f, 0));
                if (s < 0) _armL = arm; else _armR = arm;
            }
            // hair / hats so people are easy to tell apart
            switch (index % 4)
            {
                case 0: Look.Mesh(_head, Look.Cylinder(0.2f, 0.25f, 0.12f), Look.Toon("#5c3b1e", 0.8f, true), new Vector3(0, 0.2f, 0)); break;
                case 1: Look.Mesh(_head, Look.Sphere(0.2f), Look.Toon("#ffd43b", 0.8f, true), new Vector3(0, 0.1f, 0.06f), scale: new Vector3(1.15f, 0.9f, 1.1f)); break;
                case 2: Look.Mesh(_head, Look.Cylinder(0.26f, 0.26f, 0.03f), Look.Toon("#e03131", 0.7f, true), new Vector3(0, 0.17f, 0)); Look.Mesh(_head, Look.Cylinder(0.16f, 0.18f, 0.16f), Look.Toon("#e03131", 0.7f, true), new Vector3(0, 0.26f, 0)); break;
                default: Look.Mesh(_head, Look.Sphere(0.22f), Look.Toon("#212529", 0.8f, true), new Vector3(0, 0.07f, 0.05f), scale: new Vector3(1.05f, 0.85f, 1.05f)); break;
            }
            _mouth = Look.Mesh(_head, Look.Torus(0.035f, 0.05f, 12), Look.Toon("#7a2e2e", 0.6f), new Vector3(0, -0.08f, -0.215f), rot: new Vector3(Mathf.Pi / 2, 0, 0));
            if (index < 2) Look.Label(this, index == 0 ? "A" : "B", new Vector3(0, 2.15f, 0), 0.3f, Shirts[index]);
            Bubble = Look.Label(this, "", new Vector3(0, 2.5f, 0), 0.22f, "#ffffff");
        }

        public void Cheer() { _happy = 2.5f; Bubble.Text = "YUM!"; }
        public void Complain() { _angry = 2.5f; Bubble.Text = "NOT MINE!"; }
        public bool Happy => _happy > 0;
        public void SetWaiting(bool waiting, bool isTarget)
        {
            if (_happy > 0 || _angry > 0 || Walking || Seated) return;
            Bubble.Text = waiting && isTarget ? "SOUP?" : "";
        }

        /// <summary>Follow a path (world points), then call <paramref name="arrived"/>.</summary>
        public void Walk(Vector3[] path, Action arrived = null)
        {
            Seated = false;
            _path = path != null && path.Length > 0 ? path : null;
            _next = 0;
            _arrived = arrived;
            if (_path == null) arrived?.Invoke();
        }

        public void Stand(Vector3 at, float yaw)
        {
            _path = null;
            Seated = false;
            Position = at;
            _yaw = _faceYaw = yaw;
            Rotation = new Vector3(0, yaw, 0);
        }

        /// <summary>Sit on a chair at <paramref name="seat"/>, facing <paramref name="faceYaw"/>.</summary>
        public void Sit(Vector3 seat, float faceYaw)
        {
            _path = null;
            Seated = true;
            Position = seat;
            _faceYaw = faceYaw;
        }

        public void Face(float yaw) => _faceYaw = yaw;

        /// <summary>Yaw that points the face (local -Z) along a world direction.</summary>
        public static float YawTo(Vector3 dir) => Mathf.Atan2(-dir.X, -dir.Z);

        public override void _Process(double delta)
        {
            float dt = (float)delta;
            _t += dt;
            _happy = Mathf.Max(0, _happy - dt);
            _angry = Mathf.Max(0, _angry - dt);

            float moving = 0f;
            if (_path != null)
            {
                var p = Position;
                var goal = _path[_next];
                var to = new Vector3(goal.X - p.X, 0, goal.Z - p.Z);
                float step = Speed * dt;
                if (to.Length() <= step)
                {
                    Position = new Vector3(goal.X, 0, goal.Z);
                    if (++_next >= _path.Length)
                    {
                        _path = null;
                        var a = _arrived; _arrived = null;
                        a?.Invoke();
                    }
                }
                else
                {
                    Position = p + to.Normalized() * step;
                    _faceYaw = YawTo(to);
                    moving = 1f;
                }
            }
            _yaw = Mathf.LerpAngle(_yaw, _faceYaw, Mathf.Min(1f, dt * 8f));
            Rotation = new Vector3(0, _yaw, 0);
            _sit = Mathf.MoveToward(_sit, Seated ? 1f : 0f, dt * 3f);
            _gait += dt * 9f * moving;

            float swing = Mathf.Sin(_gait) * 0.55f * moving;
            _legL.Rotation = new Vector3(swing - _sit * 1.45f, 0, 0);
            _legR.Rotation = new Vector3(-swing - _sit * 1.45f, 0, 0);
            float bob = _happy > 0 ? Mathf.Abs(Mathf.Sin(_t * 9f)) * 0.18f : moving > 0 ? Mathf.Abs(Mathf.Sin(_gait)) * 0.05f : Mathf.Sin(_t * 1.8f + Index) * 0.02f;
            _body.Position = new Vector3(_angry > 0 ? Mathf.Sin(_t * 30f) * 0.03f : 0, bob - _sit * 0.36f, 0);
            _head.Rotation = new Vector3(0, moving > 0 ? 0 : Mathf.Sin(_t * 0.7f + Index * 2) * 0.35f, 0);
            float wave = _happy > 0 ? 2.6f + Mathf.Sin(_t * 14f) * 0.4f : moving > 0 ? 0.1f : (Mathf.Sin(_t * 0.9f + Index) > 0.93f && !Seated ? 2.2f : 0.1f);
            float armSwing = -swing * 0.8f;
            _armR.Rotation = _armR.Rotation.Lerp(new Vector3(armSwing - (Seated ? 0.9f : 0f), 0, wave), Mathf.Min(1, dt * 8));
            _armL.Rotation = _armL.Rotation.Lerp(new Vector3(-armSwing - (Seated ? 0.9f : 0f), 0, _happy > 0 ? -2.6f : -0.1f), Mathf.Min(1, dt * 8));
            _mouth.Scale = new Vector3(1, _angry > 0 ? 0.4f : 1f + (_happy > 0 ? 0.6f : 0), 1);
            if (_happy <= 0 && _angry <= 0 && (Bubble.Text == "YUM!" || Bubble.Text == "NOT MINE!")) Bubble.Text = "";
        }
    }
}
