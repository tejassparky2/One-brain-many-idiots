using Godot;
using OneBrain.Godot.World;

namespace OneBrain.Godot.Body
{
    /// <summary>Builds the physical props: collision shape, mass and a cartoon model.</summary>
    public static class PropFactory
    {
        private static readonly string[] VegColors = { "#ff8a3d", "#e8433a", "#b07cc6" };

        public static Prop Create(PropKind kind)
        {
            var p = new Prop
            {
                Name = kind.ToString(), Kind = kind, CanSleep = true, ContinuousCd = true,
                CollisionLayer = PhysicsLayers.Props, CollisionMask = PhysicsLayers.World | PhysicsLayers.Props | PhysicsLayers.Body,
                PhysicsMaterialOverride = new PhysicsMaterial { Friction = 0.8f, Bounce = 0.1f },
                AngularDamp = 1.5f,
            };
            var model = new Node3D { Name = "Model" };
            p.AddChild(model);
            switch (kind)
            {
                case PropKind.Carrot:
                    Shape(p, new CapsuleShape3D { Radius = 0.05f, Height = 0.3f }, new Vector3(0, 0, Mathf.Pi / 2));
                    p.Mass = 0.3f; p.RestHeight = 0.05f; p.GrabRadius = 0.1f;
                    Look.Mesh(model, Look.Cylinder(0.055f, 0.012f, 0.28f, 14), Look.Toon("#ff8a3d", 0.55f, true), new Vector3(0.02f, 0, 0), rot: new Vector3(0, 0, Mathf.Pi / 2));
                    for (int i = 0; i < 3; i++)
                        Look.Mesh(model, Look.Cylinder(0f, 0.02f, 0.11f, 6), Look.Toon("#4caf50", 0.7f), new Vector3(-0.16f, 0, (i - 1) * 0.025f), rot: new Vector3((i - 1) * 0.4f, 0, Mathf.Pi / 2 + 0.15f));
                    break;
                case PropKind.Tomato:
                    Shape(p, new SphereShape3D { Radius = 0.08f });
                    p.Mass = 0.25f; p.RestHeight = 0.07f; p.GrabRadius = 0.09f;
                    Look.Mesh(model, Look.Sphere(0.085f, 20), Look.Toon("#e8433a", 0.25f, true), Vector3.Zero, scale: new Vector3(1, 0.85f, 1));
                    for (int i = 0; i < 5; i++)
                        Look.Mesh(model, Look.Cylinder(0f, 0.018f, 0.05f, 5), Look.Toon("#3f9b3f", 0.7f), new Vector3(Mathf.Cos(i * 1.26f) * 0.02f, 0.072f, Mathf.Sin(i * 1.26f) * 0.02f), rot: new Vector3(Mathf.Sin(i * 1.26f) * 1.3f, 0, -Mathf.Cos(i * 1.26f) * 1.3f));
                    break;
                case PropKind.Onion:
                    Shape(p, new SphereShape3D { Radius = 0.08f });
                    p.Mass = 0.25f; p.RestHeight = 0.07f; p.GrabRadius = 0.09f;
                    Look.Mesh(model, Look.Sphere(0.085f, 20), Look.Toon("#b07cc6", 0.5f, true), Vector3.Zero, scale: new Vector3(1, 1.05f, 1));
                    Look.Mesh(model, Look.Cylinder(0f, 0.02f, 0.06f, 6), Look.Toon("#a1887f", 0.8f), new Vector3(0, 0.1f, 0));
                    break;
                case PropKind.PrepBowl:
                    Shape(p, new CylinderShape3D { Radius = 0.2f, Height = 0.13f });
                    p.Mass = 0.7f; p.RestHeight = 0.066f; p.GrabRadius = 0.2f;
                    Bowl(model, 0.2f, 0.13f, 0.13f, "#7fc4e8");
                    Look.Mesh(model, Look.Torus(0.19f, 0.21f, 32), Look.Toon("#ffffff", 0.3f), new Vector3(0, 0.065f, 0));
                    Pieces(p, model, 0.13f, 0.0f);
                    break;
                case PropKind.Knife:
                    Shape(p, new BoxShape3D { Size = new Vector3(0.34f, 0.03f, 0.06f) });
                    p.Mass = 0.25f; p.RestHeight = 0.016f; p.GrabRadius = 0.13f;
                    Look.Mesh(model, Look.Box(0.2f, 0.008f, 0.055f), Look.Toon("#dfe6ea", 0.15f, false, 0.9f), new Vector3(0.07f, 0, 0));
                    Look.Mesh(model, Look.Box(0.12f, 0.03f, 0.04f), Look.Toon("#6d4c41", 0.6f, true), new Vector3(-0.1f, 0, 0));
                    break;
                case PropKind.Pot:
                    Shape(p, new CylinderShape3D { Radius = 0.26f, Height = 0.3f });
                    p.Mass = 3.5f; p.RestHeight = 0.15f; p.GrabRadius = 0.27f;
                    Bowl(model, 0.26f, 0.25f, 0.3f, "#9aa7b0", metal: true);
                    Look.Mesh(model, Look.Cylinder(0.262f, 0.262f, 0.08f, 32), Look.Toon("#e85d4a", 0.45f), new Vector3(0, 0.0f, 0));
                    foreach (int s in new[] { -1, 1 })
                        Look.Mesh(model, Look.Torus(0.03f, 0.05f, 12), Look.Toon("#3a3a44", 0.5f), new Vector3(s * 0.29f, 0.08f, 0), rot: new Vector3(Mathf.Pi / 2, 0, 0));
                    p.Soup = Soup(model, 0.24f, 0.1f, "#e0602a");
                    Pieces(p, model, 0.15f, 0.06f);
                    break;
                case PropKind.Ladle:
                    Shape(p, new CapsuleShape3D { Radius = 0.05f, Height = 0.4f }, new Vector3(0, 0, Mathf.Pi / 2));
                    p.Mass = 0.3f; p.RestHeight = 0.05f; p.GrabRadius = 0.14f;
                    var steel = Look.Toon("#c4cdd3", 0.2f, false, 0.85f);
                    Look.Mesh(model, new SphereMesh { Radius = 0.06f, Height = 0.06f, IsHemisphere = true, RadialSegments = 16, Rings = 6 }, steel, new Vector3(0.14f, -0.0f, 0), rot: new Vector3(Mathf.Pi, 0, 0));
                    Look.Mesh(model, Look.Cylinder(0.011f, 0.011f, 0.3f, 8), steel, new Vector3(-0.03f, 0.03f, 0), rot: new Vector3(0, 0, Mathf.Pi / 2 - 0.2f));
                    Look.Mesh(model, Look.Capsule(0.017f, 0.08f), Look.Toon("#e74c3c", 0.5f), new Vector3(-0.19f, 0.06f, 0), rot: new Vector3(0, 0, Mathf.Pi / 2 - 0.2f));
                    break;
                case PropKind.SoupBowl:
                    Shape(p, new CylinderShape3D { Radius = 0.15f, Height = 0.1f });
                    p.Mass = 0.5f; p.RestHeight = 0.05f; p.GrabRadius = 0.15f;
                    Bowl(model, 0.15f, 0.09f, 0.1f, "#fbf7ef");
                    Look.Mesh(model, Look.Torus(0.138f, 0.15f, 32), Look.Toon("#3d7fc1", 0.4f), new Vector3(0, 0.02f, 0));
                    p.Soup = Soup(model, 0.13f, 0.035f, "#e0602a");
                    break;
                default:
                    Shape(p, new BoxShape3D { Size = new Vector3(0.17f, 0.07f, 0.11f) });
                    p.Mass = 0.12f; p.RestHeight = 0.035f; p.GrabRadius = 0.1f;
                    Look.Mesh(model, Look.Box(0.17f, 0.05f, 0.11f), Look.Toon("#ffd54a", 0.95f), new Vector3(0, -0.01f, 0));
                    Look.Mesh(model, Look.Box(0.17f, 0.02f, 0.11f), Look.Toon("#43a047", 0.95f), new Vector3(0, 0.025f, 0));
                    break;
            }
            p.Refresh();
            return p;
        }

        private static void Shape(Prop p, Shape3D s, Vector3? rot = null)
        {
            var cs = new CollisionShape3D { Shape = s };
            if (rot.HasValue) cs.Rotation = rot.Value;
            p.AddChild(cs);
        }

        /// <summary>Open container: outside wall, base and a darker inside.</summary>
        private static void Bowl(Node3D parent, float top, float bottom, float h, string color, bool metal = false)
        {
            var outside = Look.Toon(color, metal ? 0.3f : 0.35f, true, metal ? 0.75f : 0f);
            var inside = (StandardMaterial3D)Look.Toon(color, 0.5f, false, metal ? 0.6f : 0f).Duplicate();
            inside.CullMode = BaseMaterial3D.CullModeEnum.Front;
            inside.AlbedoColor = inside.AlbedoColor.Darkened(0.2f);
            var wall = new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = h, CapTop = false, RadialSegments = 28 };
            Look.Mesh(parent, wall, outside, Vector3.Zero);
            Look.Mesh(parent, wall, inside, Vector3.Zero, scale: new Vector3(0.97f, 0.99f, 0.97f), shadow: false);
        }

        private static Node3D Soup(Node3D parent, float r, float y, string color)
        {
            var n = new Node3D { Position = new Vector3(0, y, 0) };
            parent.AddChild(n);
            Look.Mesh(n, Look.Cylinder(r, r, 0.01f, 28), Look.Toon(color, 0.15f, false, 0, color, 0.15f), Vector3.Zero, shadow: false);
            for (int i = 0; i < 5; i++)
                Look.Mesh(n, Look.Box(0.03f, 0.02f, 0.03f), Look.Toon(VegColors[i % 3]), new Vector3(Mathf.Cos(i * 1.7f) * r * 0.5f, 0.008f, Mathf.Sin(i * 1.7f) * r * 0.5f), shadow: false);
            return n;
        }

        private static void Pieces(Prop p, Node3D parent, float r, float y)
        {
            var list = new Node3D[12];
            for (int i = 0; i < 12; i++)
            {
                float a = i * 2.4f, rr = r * (0.2f + 0.55f * ((i * 37) % 10) / 10f);
                var n = new Node3D { Position = new Vector3(Mathf.Cos(a) * rr * (i < 3 ? 0.5f : 1f), y - 0.02f + (i % 3) * 0.012f, Mathf.Sin(a) * rr * (i < 3 ? 0.5f : 1f)) };
                parent.AddChild(n);
                Look.Mesh(n, i < 3 ? Look.Sphere(0.06f, 12) : Look.Box(0.05f, 0.05f, 0.05f), Look.Toon(VegColors[i % 3], 0.5f), Vector3.Zero, rot: new Vector3(i, i * 2, i * 3), shadow: false);
                list[i] = n;
            }
            p.Pieces = list;
        }
    }
}
