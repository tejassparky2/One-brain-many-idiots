using System;
using Godot;
using OneBrain.Game.Sim;
using OneBrain.Godot.Body;

namespace OneBrain.Godot.World
{
    /// <summary>
    /// The land around the restaurant: a procedurally generated height field (flat plateau for the
    /// building, a sunken pit under the garden bed, rolling hills beyond) rendered and collided by
    /// Terrain3D with slope-based texturing of CC0 grass and rock. When Terrain3D is unavailable
    /// (headless tests, a platform with no binary) the same height field becomes a plain mesh and
    /// a HeightMapShape3D, so the ground under the garden always exists.
    /// </summary>
    public partial class Landscape : Node3D
    {
        public const float Plateau = -0.06f;
        private const int Size = 192;
        private static readonly Vector2 Corner = new Vector2(-90, -80);
        private static readonly Rect2 Flat = new Rect2(-7f, -3f, 27f, 21f);   // x -7..20, z -3..18
        private FastNoiseLite _noise;
        public bool UsesTerrain3D { get; private set; }
        public GodotObject Terrain { get; private set; }

        public float Height(float x, float z)
        {
            if (x >= Garden.Bed.Position.X - 0.01f && x <= Garden.Bed.End.X + 0.11f && z >= Garden.Bed.Position.Y + 0.39f && z <= Garden.Bed.End.Y - 0.59f)
                return -0.8f; // pit under the soil bed (vertex grid is 1 m)
            float dx = Mathf.Max(Mathf.Max(Flat.Position.X - x, x - Flat.End.X), 0f);
            float dz = Mathf.Max(Mathf.Max(Flat.Position.Y - z, z - Flat.End.Y), 0f);
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            float rise = Mathf.SmoothStep(0f, 16f, d);
            float n = _noise.GetNoise2D(x, z) * 0.5f + 0.5f;
            float bumps = _noise.GetNoise2D(x * 3.1f + 40f, z * 3.1f) * 0.25f;
            return Plateau + rise * (2.5f + n * 9f) + bumps * Mathf.Min(1f, d / 3f);
        }

        public void Build(bool high)
        {
            _noise = new FastNoiseLite { Seed = 1771, Frequency = 0.035f, FractalOctaves = 4, NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth };
            UsesTerrain3D = Ext.Terrain;
            if (UsesTerrain3D)
            {
                try { BuildTerrain3D(high); }
                catch (Exception e) { GD.PushWarning("Terrain3D failed, using a mesh: " + e.Message); UsesTerrain3D = false; }
            }
            if (!UsesTerrain3D) BuildFallback();
            Scatter();
        }

        private Image HeightImage()
        {
            var img = Image.CreateEmpty(Size, Size, false, Image.Format.Rf);
            for (int j = 0; j < Size; j++)
                for (int i = 0; i < Size; i++)
                    img.SetPixel(i, j, new Color(Height(Corner.X + i, Corner.Y + j), 0, 0, 1));
            return img;
        }

        private void BuildTerrain3D(bool high)
        {
            var t = (Node3D)Ext.New("Terrain3D");
            t.Name = "Terrain3D";
            Terrain = t;
            t.Set("collision_mode", 3);           // full collision, game
            t.Set("collision_layer", PhysicsLayers.World);
            t.Set("collision_mask", 0);
            t.Set("mesh_size", high ? 48 : 32);
            t.Set("cast_shadows", 1);

            var assets = Ext.New("Terrain3DAssets");
            int id = 0;
            foreach (var (name, uv) in new[] { ("leafy_grass", 0.22f), ("rocky_terrain_02", 0.12f) })
            {
                var a = Ext.New("Terrain3DTextureAsset");
                a.Set("name", name);
                a.Set("id", id);
                a.Set("albedo_texture", Tex2($"res://assets/cc0/{name}/{name}_albedo_height.png"));
                a.Set("normal_texture", Tex2($"res://assets/cc0/{name}/{name}_normal_rough.png"));
                a.Set("uv_scale", uv);
                if (name == "leafy_grass") a.Set("albedo_color", new Color("#a8d08a"));
                a.Set("detiling_rotation", 0.3f);
                assets.Call("set_texture_asset", id, a);
                id++;
            }
            t.Set("assets", assets);
            var mat = (GodotObject)t.Get("material");
            mat.Set("auto_shader_enabled", true);
            mat.Call("set_shader_param", "auto_slope", 1.6f);
            mat.Call("set_shader_param", "auto_base_texture", 0);
            mat.Call("set_shader_param", "auto_overlay_texture", 1);
            AddChild(t);

            var data = (GodotObject)t.Get("data");
            var images = new global::Godot.Collections.Array { HeightImage(), default(Variant), default(Variant) };
            data.Call("import_images", images, new Vector3(Corner.X, 0, Corner.Y), 0f, 1f);
        }

        private static Texture2D Tex2(string path)
        {
            // Terrain3D wants matching, mipmapped textures (it builds texture arrays from them)
            var img = ResourceLoader.Load<Texture2D>(path).GetImage();
            if (img.IsCompressed()) img.Decompress();
            img.Convert(Image.Format.Rgba8);
            img.GenerateMipmaps();
            return ImageTexture.CreateFromImage(img);
        }

        private void BuildFallback()
        {
            // a mesh for looks and a height map for the feet, both from the same field
            const int n = 72; // 72 m square around the restaurant is all the camera ever sees
            var origin = new Vector2(-30, -26);
            using var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    Vector3 V(int a, int b) => new Vector3(origin.X + a, Height(origin.X + a, origin.Y + b), origin.Y + b);
                    var p00 = V(i, j); var p10 = V(i + 1, j); var p01 = V(i, j + 1); var p11 = V(i + 1, j + 1);
                    foreach (var v in new[] { p00, p10, p01, p10, p11, p01 }) { st.SetUV(new Vector2(v.X, v.Z) * 0.25f); st.AddVertex(v); }
                }
            st.GenerateNormals();
            var mi = new MeshInstance3D { Name = "Ground", Mesh = st.Commit(), MaterialOverride = Look.Pbr("leafy_grass", 1f, fallback: "#6f9a4a", tint: "#a8d08a") };
            AddChild(mi);

            var hm = new HeightMapShape3D { MapWidth = n + 1, MapDepth = n + 1 };
            var data = new float[(n + 1) * (n + 1)];
            for (int j = 0; j <= n; j++)
                for (int i = 0; i <= n; i++)
                    data[j * (n + 1) + i] = Height(origin.X + i, origin.Y + j);
            hm.MapData = data;
            var body = new StaticBody3D { Name = "GroundBody", CollisionLayer = PhysicsLayers.World, CollisionMask = 0, Position = new Vector3(origin.X + n / 2f, 0, origin.Y + n / 2f) };
            body.AddChild(new CollisionShape3D { Shape = hm });
            AddChild(body);
        }

        // ------------------------------------------------------------ dressing

        private void Scatter()
        {
            var rng = new Random(91);
            var leaves = new[] { Look.Toon("#4f8f3a", 0.8f), Look.Toon("#5e9e3f", 0.8f), Look.Toon("#3f7a35", 0.8f), Look.Toon("#7aa83c", 0.8f) };
            var bark = Look.Toon("#6b4a32", 0.9f);
            int trees = 0;
            for (int k = 0; k < 400 && trees < 46; k++)
            {
                float x = -34f + (float)rng.NextDouble() * 86f, z = -30f + (float)rng.NextDouble() * 46f;
                // keep the plateau, the patio and the camera's sight line clear
                if (x > Flat.Position.X - 2 && x < Flat.End.X + 2 && z > Flat.Position.Y - 2) continue;
                Tree(new Vector3(x, Height(x, z) - 0.1f, z), 0.8f + (float)rng.NextDouble() * 0.7f, (float)rng.NextDouble() * Mathf.Tau, bark, leaves[rng.Next(leaves.Length)], rng);
                trees++;
            }
            // shrubs and ferns hug the plateau edge
            for (int k = 0; k < 26; k++)
            {
                float a = (float)rng.NextDouble();
                Vector2 p = k % 3 == 0 ? new Vector2(Flat.Position.X + 0.5f + (float)rng.NextDouble() * 1.2f, -2f + a * 9f)   // west, past the garden
                    : k % 3 == 1 ? new Vector2(-4f + a * 25f, Flat.Position.Y + 0.3f + (float)rng.NextDouble())                 // north, behind the wall
                    : new Vector2(Flat.End.X - 1.2f + (float)rng.NextDouble() * 1.4f, -2f + a * 18f);                           // east
                var at = new Vector3(p.X, Height(p.X, p.Y), p.Y);
                Look.Model(this, k % 2 == 0 ? "shrub_02" : "fern_02", at, (float)rng.NextDouble() * Mathf.Tau, 0.9f + (float)rng.NextDouble() * 0.6f);
            }
        }

        private void Tree(Vector3 at, float s, float yaw, Material bark, Material leaf, Random rng)
        {
            var g = new Node3D { Position = at, Rotation = new Vector3(0, yaw, 0), Scale = Vector3.One * s };
            AddChild(g);
            bool pine = rng.NextDouble() < 0.4;
            Look.Mesh(g, Look.Cylinder(0.12f, 0.2f, pine ? 1.6f : 2.2f, 8), bark, new Vector3(0, pine ? 0.8f : 1.1f, 0));
            if (pine)
            {
                for (int i = 0; i < 3; i++)
                    Look.Mesh(g, Look.Cylinder(0.05f, 1.25f - i * 0.3f, 1.4f, 9), leaf, new Vector3(0, 1.6f + i * 0.8f, 0));
            }
            else
            {
                for (int i = 0; i < 5; i++)
                {
                    float a = i * 1.3f;
                    float r = 0.75f + (float)rng.NextDouble() * 0.45f;
                    Look.Mesh(g, new SphereMesh { Radius = r, Height = r * 1.7f, RadialSegments = 10, Rings = 6 }, leaf,
                        new Vector3(Mathf.Cos(a) * 0.55f * (i % 4 == 0 ? 0 : 1), 2.4f + (i % 3) * 0.45f, Mathf.Sin(a) * 0.55f * (i % 4 == 0 ? 0 : 1)));
                }
            }
        }
    }
}
