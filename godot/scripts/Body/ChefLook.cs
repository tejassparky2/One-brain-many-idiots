using Godot;
using OneBrain.Core;
using OneBrain.Godot.World;

namespace OneBrain.Godot.Body
{
    /// <summary>
    /// Dresses the ragdoll as a cartoon chef and animates the face. Every mesh is a child of a physics
    /// part, so the body's motion comes entirely from the simulation. Part-local frames: -Z forward,
    /// +X right, +Y up.
    /// Colours: each limb shows its public driver (owner or pilot). The hat band is the Head, the
    /// apron is the Torso. A hijack changes nothing visible.
    /// </summary>
    public partial class ChefLook : Node
    {
        public static readonly Color Unowned = new Color("a3a8b4");
        private ActiveRagdoll _b;
        private readonly StandardMaterial3D[] _chan = new StandardMaterial3D[BodyChannels.Count];
        private Node3D[] _eyes, _pupils, _xEyes;
        private MeshInstance3D _smile, _oMouth, _sweat;
        private Node3D _hat, _stars;
        private Node3D[] _brows;
        private float _blinkT = 2f, _blink, _happyT, _t;
        private bool[] _highlight = new bool[BodyChannels.Count];

        public void Dress(ActiveRagdoll body)
        {
            _b = body;
            for (int c = 0; c < _chan.Length; c++) _chan[c] = Look.ToonUnique("#a3a8b4");
            var skin = Look.Toon("#f6c4a0", 0.6f, true);
            var white = Look.Toon("#fbfaf5", 0.8f, true);
            var glove = Look.Toon("#ffffff", 0.6f, true);
            var dark = Look.Toon("#2a1d2e", 0.4f);
            var shoe = Look.Toon("#4e342e", 0.5f, true);
            var gold = Look.Toon("#e0b040", 0.3f, false, 0.6f);
            var apron = _chan[(int)BodyChannel.Torso];
            var band = _chan[(int)BodyChannel.Head];

            // pelvis: jacket hem + apron skirt
            Look.Mesh(body.Pelvis, Look.Sphere(0.25f), white, new Vector3(0, 0.05f, 0), scale: new Vector3(1f, 0.75f, 0.85f));
            Look.Mesh(body.Pelvis, Look.Box(0.4f, 0.34f, 0.04f), apron, new Vector3(0, -0.02f, -0.22f), rot: new Vector3(-0.12f, 0, 0));
            Look.Mesh(body.Pelvis, Look.Torus(0.235f, 0.27f), dark, new Vector3(0, 0.14f, 0), scale: new Vector3(1, 1.2f, 0.88f));

            // chest: pear-shaped jacket with apron bib, buttons and collar
            Look.Mesh(body.Chest, Look.Sphere(0.27f), white, new Vector3(0, -0.04f, 0), scale: new Vector3(1f, 1.22f, 0.86f));
            Look.Mesh(body.Chest, Look.Box(0.3f, 0.3f, 0.03f), apron, new Vector3(0, -0.14f, -0.225f), rot: new Vector3(0.18f, 0, 0));
            for (int i = 0; i < 2; i++) for (int s = -1; s <= 1; s += 2)
                Look.Mesh(body.Chest, Look.Sphere(0.02f, 8), gold, new Vector3(s * 0.07f, 0.12f - i * 0.09f, -0.225f + i * 0.01f));
            Look.Mesh(body.Chest, Look.Torus(0.09f, 0.14f), white, new Vector3(0, 0.28f, 0), scale: new Vector3(1, 1.6f, 1));

            // head
            var head = body.Head;
            Look.Mesh(head, Look.Sphere(0.2f, 32), skin, Vector3.Zero);
            for (int s = -1; s <= 1; s += 2)
            {
                Look.Mesh(head, Look.Sphere(0.05f, 12), skin, new Vector3(s * 0.195f, 0, 0.01f), scale: new Vector3(0.5f, 1, 0.7f));
                Look.Mesh(head, Look.Sphere(0.035f, 12), Look.Toon("#ff9a9a", 0.9f), new Vector3(s * 0.105f, -0.055f, -0.165f), scale: new Vector3(1, 0.7f, 0.3f), shadow: false);
            }
            Look.Mesh(head, Look.Sphere(0.045f, 16), Look.Toon("#f0a882", 0.5f), new Vector3(0, -0.01f, -0.2f));
            for (int s = -1; s <= 1; s += 2)
                Look.Mesh(head, Look.Capsule(0.02f, 0.11f), Look.Toon("#5b3a29", 0.8f), new Vector3(s * 0.045f, -0.055f, -0.19f), rot: new Vector3(0, 0, Mathf.Pi / 2 + s * 0.35f));
            _eyes = new Node3D[2]; _pupils = new Node3D[2]; _xEyes = new Node3D[2]; _brows = new Node3D[2];
            for (int i = 0; i < 2; i++)
            {
                float s = i == 0 ? -1 : 1;
                var eye = new Node3D { Position = new Vector3(s * 0.075f, 0.06f, -0.15f) };
                head.AddChild(eye);
                Look.Mesh(eye, Look.Sphere(0.05f, 16), Look.Toon("#ffffff", 0.2f), Vector3.Zero, scale: new Vector3(0.85f, 1.15f, 0.6f), shadow: false);
                var pupil = new Node3D { Position = new Vector3(0, 0, -0.028f) };
                eye.AddChild(pupil);
                Look.Mesh(pupil, Look.Sphere(0.024f, 12), dark, Vector3.Zero, shadow: false);
                Look.Mesh(pupil, Look.Sphere(0.008f, 6), Look.Toon("#ffffff", 0.1f, false, 0, "#ffffff"), new Vector3(0.008f, 0.01f, -0.02f), shadow: false);
                var x = new Node3D { Position = new Vector3(0, 0, -0.035f), Visible = false };
                eye.AddChild(x);
                Look.Mesh(x, Look.Box(0.012f, 0.07f, 0.01f), dark, Vector3.Zero, rot: new Vector3(0, 0, 0.8f), shadow: false);
                Look.Mesh(x, Look.Box(0.012f, 0.07f, 0.01f), dark, Vector3.Zero, rot: new Vector3(0, 0, -0.8f), shadow: false);
                var brow = new Node3D { Position = new Vector3(s * 0.075f, 0.14f, -0.17f) };
                head.AddChild(brow);
                Look.Mesh(brow, Look.Capsule(0.012f, 0.07f), Look.Toon("#5b3a29", 0.8f), Vector3.Zero, rot: new Vector3(0, 0, Mathf.Pi / 2), shadow: false);
                _eyes[i] = eye; _pupils[i] = pupil; _xEyes[i] = x; _brows[i] = brow;
            }
            var smileMesh = new TorusMesh { InnerRadius = 0.035f, OuterRadius = 0.05f, Rings = 16, RingSegments = 6 };
            _smile = Look.Mesh(head, smileMesh, dark, new Vector3(0, -0.1f, -0.17f), rot: new Vector3(Mathf.Pi / 2, 0, 0), scale: new Vector3(1, 1, 0.55f), shadow: false);
            _oMouth = Look.Mesh(head, Look.Sphere(0.03f, 12), Look.Toon("#7a2030"), new Vector3(0, -0.105f, -0.175f), scale: new Vector3(0.8f, 1.1f, 0.5f), shadow: false);
            _sweat = Look.Mesh(head, Look.Sphere(0.025f, 10), Look.Toon("#7fd3ff", 0.1f), new Vector3(0.16f, 0.12f, -0.08f), scale: new Vector3(1, 1.5f, 1), shadow: false);

            // chef's hat: the band is the Head channel's colour
            _hat = new Node3D { Position = new Vector3(0, 0.17f, 0.01f) };
            head.AddChild(_hat);
            Look.Mesh(_hat, Look.Cylinder(0.17f, 0.18f, 0.1f), band, new Vector3(0, 0.03f, 0));
            var puff = Look.Toon("#ffffff", 0.9f, true);
            foreach (var (x, y, z, r) in new[] { (0f, 0.17f, 0f, 0.15f), (0.08f, 0.14f, 0.07f, 0.11f), (-0.08f, 0.14f, 0.07f, 0.11f), (0.08f, 0.14f, -0.07f, 0.11f), (-0.08f, 0.14f, -0.07f, 0.11f), (0f, 0.25f, 0f, 0.12f) })
                Look.Mesh(_hat, Look.Sphere(r, 16), puff, new Vector3(x, y, z));

            // arms: sleeves in the arm owner's colour, white gloves
            for (int i = 0; i < 2; i++)
            {
                var c = _chan[i];
                Look.Mesh(body.UpperArm[i], Look.Capsule(0.075f, 0.38f), c, Vector3.Zero);
                Look.Mesh(body.ForeArm[i], Look.Capsule(0.064f, 0.33f), c, Vector3.Zero);
                Look.Mesh(body.Hand[i], Look.Sphere(0.08f, 16), glove, Vector3.Zero, scale: new Vector3(1, 0.9f, 1.1f));
                Look.Mesh(body.Hand[i], Look.Torus(0.05f, 0.075f), c, new Vector3(0, 0.07f, 0));
                Look.Mesh(body.Hand[i], Look.Sphere(0.032f, 10), glove, new Vector3(i == 0 ? 0.06f : -0.06f, 0.01f, -0.03f));
            }
            // legs: trousers in the leg owner's colour, shoes with a coloured toe cap
            for (int i = 0; i < 2; i++)
            {
                var c = _chan[2 + i];
                Look.Mesh(body.Thigh[i], Look.Capsule(0.095f, 0.5f), c, Vector3.Zero);
                Look.Mesh(body.Shin[i], Look.Capsule(0.08f, 0.46f), c, Vector3.Zero);
                Look.Mesh(body.Foot[i], Look.Capsule(0.065f, 0.3f), shoe, new Vector3(0, -0.01f, -0.01f), rot: new Vector3(Mathf.Pi / 2, 0, 0), scale: new Vector3(1.05f, 1, 0.85f));
                Look.Mesh(body.Foot[i], Look.Sphere(0.05f, 12), c, new Vector3(0, 0.01f, -0.12f), scale: new Vector3(1.1f, 0.8f, 0.8f));
            }

            // dizzy stars (world space, orbit the head when fallen)
            _stars = new Node3D { TopLevel = true, Visible = false };
            AddChild(_stars);
            for (int i = 0; i < 3; i++)
                Look.Mesh(_stars, new PrismMesh { Size = new Vector3(0.09f, 0.09f, 0.03f) }, Look.Toon("#ffd43b", 0.3f, false, 0, "#ffd43b", 0.6f), Vector3.Zero, shadow: false);
        }

        /// <summary>colors[c] = the public driver's colour, or null for automatic assistance.</summary>
        public void SetColors(Color?[] colors, bool[] highlight)
        {
            for (int c = 0; c < _chan.Length; c++)
            {
                _chan[c].AlbedoColor = colors[c] ?? Unowned;
                _highlight[c] = highlight != null && highlight[c];
                _chan[c].EmissionEnabled = _highlight[c];
                _chan[c].Emission = new Color("ffb547");
                _chan[c].EmissionEnergyMultiplier = 0.25f;
            }
        }

        public void Happy() => _happyT = 1.5f;

        public override void _Process(double delta)
        {
            if (_b == null) return;
            float dt = (float)delta;
            _t += dt;
            _blinkT -= dt;
            if (_blinkT < 0) { _blink = 0.14f; _blinkT = 2f + GD.Randf() * 3.5f; }
            _blink = Mathf.Max(0, _blink - dt);
            _happyT = Mathf.Max(0, _happyT - dt);
            bool dizzy = _b.Fallen;
            bool worried = !dizzy && (_b.Balance < 0.45f || _b.Splits);
            bool happy = _happyT > 0 && !worried && !dizzy;
            for (int i = 0; i < 2; i++)
            {
                float open = _blink > 0 ? 0.12f : happy ? 0.35f : worried ? 1.25f : 1f;
                _eyes[i].Scale = new Vector3(1, open, 1);
                _pupils[i].Visible = !dizzy;
                _xEyes[i].Visible = dizzy;
                _pupils[i].Position = new Vector3(Mathf.Sin(_t * 0.6f + i) * 0.008f + (worried ? Mathf.Sin(_t * 23f) * 0.006f : 0), Mathf.Sin(_t * 0.8f) * 0.005f, -0.028f);
                float s = i == 0 ? -1 : 1;
                _brows[i].Position = new Vector3(s * 0.075f, worried ? 0.16f : happy ? 0.155f : 0.14f, -0.17f);
                _brows[i].Rotation = new Vector3(0, 0, worried ? -s * 0.4f : happy ? s * 0.15f : 0);
            }
            _smile.Visible = !worried && !dizzy;
            _smile.Scale = new Vector3(happy ? 1.3f : 1f, 1, 0.55f);
            _oMouth.Visible = worried || dizzy;
            _oMouth.Scale = new Vector3(0.8f, worried ? 1.1f + Mathf.Sin(_t * 12f) * 0.2f : 0.7f, 0.5f);
            _sweat.Visible = _b.Balance < 0.4f && !dizzy;
            if (_sweat.Visible) _sweat.Position = new Vector3(0.16f, 0.12f - (_t * 0.6f % 1f) * 0.18f, -0.08f);
            // hat flops with head motion
            var av = _b.Head.AngularVelocity;
            _hat.Rotation = _hat.Rotation.Lerp(new Vector3(Mathf.Clamp(-av.X * 0.05f, -0.4f, 0.4f), 0, Mathf.Clamp(-av.Z * 0.05f, -0.4f, 0.4f)), Mathf.Min(1f, dt * 6f));
            _stars.Visible = dizzy;
            if (dizzy)
            {
                var hp = _b.Head.GlobalPosition;
                int k = 0;
                foreach (var n in _stars.GetChildren())
                {
                    var star = (Node3D)n;
                    float a = k * Mathf.Tau / 3 + _t * 4f;
                    star.GlobalPosition = hp + new Vector3(Mathf.Cos(a) * 0.28f, 0.3f + Mathf.Sin(a * 2) * 0.04f, Mathf.Sin(a) * 0.28f);
                    star.Rotation = new Vector3(0, _t * 6f, 0);
                    k++;
                }
            }
            for (int c = 0; c < _chan.Length; c++)
                if (_highlight[c]) _chan[c].EmissionEnergyMultiplier = 0.18f + 0.1f * Mathf.Sin(_t * 4f);
        }
    }
}
