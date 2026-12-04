using Godot;

namespace OneBrain.Godot.World
{
    /// <summary>A hungry customer behind the serving hatch: bobs, waves, shows a speech bubble.</summary>
    public partial class Customer : Node3D
    {
        public int Index;
        public Label3D Bubble;
        private Node3D _body, _head, _armL, _armR, _mouth;
        private float _t, _happy, _angry;
        private static readonly string[] Shirts = { "#4dabf7", "#f783ac" };
        private static readonly string[] Skins = { "#ffd7b5", "#c68c62" };

        public void Build(int index, Vector3 pos)
        {
            Index = index;
            Position = pos;
            _body = new Node3D();
            AddChild(_body);
            var shirt = Look.Toon(Shirts[index % 2], 0.7f, true);
            var skin = Look.Toon(Skins[index % 2], 0.6f, true);
            Look.Mesh(_body, Look.Capsule(0.3f, 0.95f), shirt, new Vector3(0, 0.75f, 0));
            _head = new Node3D { Position = new Vector3(0, 1.42f, 0) };
            _body.AddChild(_head);
            Look.Mesh(_head, Look.Sphere(0.24f), skin, Vector3.Zero);
            foreach (int s in new[] { -1, 1 })
            {
                Look.Mesh(_head, Look.Sphere(0.045f, 10), Look.Toon("#ffffff", 0.2f), new Vector3(s * 0.085f, 0.04f, -0.2f));
                Look.Mesh(_head, Look.Sphere(0.025f, 8), Look.Toon("#1b1b1b", 0.2f), new Vector3(s * 0.085f, 0.04f, -0.235f));
                var arm = new Node3D { Position = new Vector3(s * 0.33f, 1.05f, 0) };
                _body.AddChild(arm);
                Look.Mesh(arm, Look.Capsule(0.07f, 0.5f), shirt, new Vector3(0, -0.22f, 0));
                Look.Mesh(arm, Look.Sphere(0.08f, 12), skin, new Vector3(0, -0.48f, 0));
                if (s < 0) _armL = arm; else _armR = arm;
            }
            // hair / hat to make them distinguishable
            if (index == 0) Look.Mesh(_head, Look.Cylinder(0.2f, 0.25f, 0.12f), Look.Toon("#5c3b1e", 0.8f, true), new Vector3(0, 0.2f, 0));
            else Look.Mesh(_head, Look.Sphere(0.2f), Look.Toon("#ffd43b", 0.8f, true), new Vector3(0, 0.1f, 0.06f), scale: new Vector3(1.15f, 0.9f, 1.1f));
            _mouth = Look.Mesh(_head, Look.Torus(0.035f, 0.05f, 12), Look.Toon("#7a2e2e", 0.6f), new Vector3(0, -0.08f, -0.215f), rot: new Vector3(Mathf.Pi / 2, 0, 0));
            Look.Label(this, index == 0 ? "A" : "B", new Vector3(0, 2.1f, 0), 0.3f, Shirts[index % 2]);
            Bubble = Look.Label(this, "", new Vector3(0, 2.45f, 0), 0.22f, "#ffffff");
        }

        public void Cheer() { _happy = 2.5f; Bubble.Text = "YUM!"; }
        public void Complain() { _angry = 2.5f; Bubble.Text = "NOT MINE!"; }
        public void SetWaiting(bool waiting, bool isTarget)
        {
            if (_happy > 0 || _angry > 0) return;
            Bubble.Text = waiting && isTarget ? "SOUP?" : "";
        }

        public override void _Process(double delta)
        {
            float dt = (float)delta;
            _t += dt;
            _happy = Mathf.Max(0, _happy - dt);
            _angry = Mathf.Max(0, _angry - dt);
            float bob = _happy > 0 ? Mathf.Abs(Mathf.Sin(_t * 9f)) * 0.18f : Mathf.Sin(_t * 1.8f + Index) * 0.02f;
            _body.Position = new Vector3(_angry > 0 ? Mathf.Sin(_t * 30f) * 0.03f : 0, bob, 0);
            _head.Rotation = new Vector3(0, Mathf.Sin(_t * 0.7f + Index * 2) * 0.35f, 0);
            float wave = _happy > 0 ? 2.6f + Mathf.Sin(_t * 14f) * 0.4f : (Mathf.Sin(_t * 0.9f + Index) > 0.93f ? 2.2f : 0.1f);
            _armR.Rotation = _armR.Rotation.Lerp(new Vector3(0, 0, wave), Mathf.Min(1, dt * 8));
            _armL.Rotation = _armL.Rotation.Lerp(new Vector3(0, 0, _happy > 0 ? -2.6f : -0.1f), Mathf.Min(1, dt * 8));
            _mouth.Scale = new Vector3(1, _angry > 0 ? 0.4f : 1f + (_happy > 0 ? 0.6f : 0), 1);
            if (_happy <= 0 && _angry <= 0 && (Bubble.Text == "YUM!" || Bubble.Text == "NOT MINE!")) Bubble.Text = "";
        }
    }
}
