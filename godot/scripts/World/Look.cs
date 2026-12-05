using System.Collections.Generic;
using Godot;

namespace OneBrain.Godot.World
{
    /// <summary>Shared art direction: toon-lit materials with ink outlines, and mesh helpers.</summary>
    public static class Look
    {
        public static readonly Color Ink = new Color("2a1d2e");
        private static readonly Dictionary<string, StandardMaterial3D> Cache = new Dictionary<string, StandardMaterial3D>();
        private static StandardMaterial3D _outline;
        public static bool Outlines = true;

        public static StandardMaterial3D OutlinePass
        {
            get
            {
                if (_outline != null) return _outline;
                _outline = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    CullMode = BaseMaterial3D.CullModeEnum.Front,
                    AlbedoColor = Ink,
                    Grow = true,
                    GrowAmount = 0.012f,
                };
                return _outline;
            }
        }

        /// <summary>Toon material. outline adds an inverted-hull ink line (smooth meshes only).</summary>
        public static StandardMaterial3D Toon(string color, float rough = 0.7f, bool outline = false, float metal = 0f, string emission = null, float emissionEnergy = 1f)
        {
            string key = color + rough + outline + metal + emission + emissionEnergy;
            if (Cache.TryGetValue(key, out var m)) return m;
            m = new StandardMaterial3D
            {
                AlbedoColor = new Color(color),
                Roughness = rough,
                Metallic = metal,
                DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Toon,
                SpecularMode = BaseMaterial3D.SpecularModeEnum.Toon,
                RimEnabled = true,
                Rim = 0.25f,
                RimTint = 0.6f,
            };
            if (emission != null) { m.EmissionEnabled = true; m.Emission = new Color(emission); m.EmissionEnergyMultiplier = emissionEnergy; }
            if (outline && Outlines) m.NextPass = OutlinePass;
            Cache[key] = m;
            return m;
        }

        /// <summary>A unique (uncached) toon material, for colours that change at run time.</summary>
        public static StandardMaterial3D ToonUnique(string color, bool outline = true)
        {
            var m = (StandardMaterial3D)Toon(color, 0.7f, outline).Duplicate();
            return m;
        }

        private static readonly Dictionary<string, StandardMaterial3D> PbrCache = new Dictionary<string, StandardMaterial3D>();

        private static Texture2D TryTex(string path) => ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;

        /// <summary>
        /// A physically based material from a Poly Haven (CC0) texture set in assets/cc0/&lt;id&gt;
        /// (diffuse, OpenGL normal, AO/rough/metal). Falls back to a flat colour if the set is missing.
        /// </summary>
        public static StandardMaterial3D Pbr(string id, float uv = 1f, bool triplanar = false, string fallback = "#999999", string tint = null)
        {
            string key = id + uv + triplanar + tint;
            if (PbrCache.TryGetValue(key, out var m)) return m;
            string dir = $"res://assets/cc0/{id}/";
            var diff = TryTex(dir + $"{id}_diff_1k.jpg") ?? TryTex(dir + $"textures/{id}_diff_1k.jpg");
            var nor = TryTex(dir + $"{id}_nor_1k.jpg") ?? TryTex(dir + $"textures/{id}_nor_gl_1k.jpg");
            var arm = TryTex(dir + $"{id}_arm_1k.jpg") ?? TryTex(dir + $"textures/{id}_arm_1k.jpg");
            Texture2D packedRough = null;
            if (diff == null)
            {
                // a Terrain3D-packed set (albedo + height in alpha, normal + roughness in alpha)
                diff = TryTex(dir + $"{id}_albedo_height.png");
                nor = TryTex(dir + $"{id}_normal_rough.png");
                packedRough = nor;
            }
            m = new StandardMaterial3D { AlbedoColor = new Color(diff != null ? (tint ?? "#ffffff") : fallback), Roughness = 0.8f };
            if (diff != null)
            {
                m.AlbedoTexture = diff;
                if (nor != null) { m.NormalEnabled = true; m.NormalTexture = nor; m.NormalScale = 1f; }
                if (packedRough != null) { m.RoughnessTexture = packedRough; m.RoughnessTextureChannel = BaseMaterial3D.TextureChannel.Alpha; m.Roughness = 1f; }
                if (arm != null)
                {
                    m.AOEnabled = true; m.AOTexture = arm; m.AOTextureChannel = BaseMaterial3D.TextureChannel.Red; m.AOLightAffect = 0.4f;
                    m.RoughnessTexture = arm; m.RoughnessTextureChannel = BaseMaterial3D.TextureChannel.Green; m.Roughness = 1f;
                    m.MetallicTexture = arm; m.MetallicTextureChannel = BaseMaterial3D.TextureChannel.Blue; m.Metallic = 1f;
                }
                m.Uv1Scale = new Vector3(uv, uv, uv);
                if (triplanar) { m.Uv1Triplanar = true; m.Uv1WorldTriplanar = true; m.Uv1TriplanarSharpness = 4f; }
                m.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
            }
            PbrCache[key] = m;
            return m;
        }

        /// <summary>Instantiates a CC0 model from assets/cc0/&lt;id&gt;/&lt;id&gt;.gltf (null if it is missing).</summary>
        public static Node3D Model(Node3D parent, string id, Vector3 pos, float yaw = 0f, float scale = 1f, bool shadow = true)
        {
            string path = $"res://assets/cc0/{id}/{id}.gltf";
            if (!ResourceLoader.Exists(path)) return null;
            var n = ResourceLoader.Load<PackedScene>(path).Instantiate<Node3D>();
            n.Position = pos;
            n.Rotation = new Vector3(0, yaw, 0);
            n.Scale = Vector3.One * scale;
            parent.AddChild(n);
            if (!shadow) foreach (var mi in n.FindChildren("*", "MeshInstance3D", true, false)) ((MeshInstance3D)mi).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            return n;
        }

        public static MeshInstance3D Mesh(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rot = null, Vector3? scale = null, bool shadow = true)
        {
            var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
            if (rot.HasValue) mi.Rotation = rot.Value;
            if (scale.HasValue) mi.Scale = scale.Value;
            mi.CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            parent.AddChild(mi);
            return mi;
        }

        public static SphereMesh Sphere(float r, int seg = 24) => new SphereMesh { Radius = r, Height = r * 2, RadialSegments = seg, Rings = seg / 2 };
        public static CapsuleMesh Capsule(float r, float h) => new CapsuleMesh { Radius = r, Height = h, RadialSegments = 20, Rings = 6 };
        public static CylinderMesh Cylinder(float top, float bottom, float h, int seg = 24) => new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = h, RadialSegments = seg };
        public static BoxMesh Box(float x, float y, float z) => new BoxMesh { Size = new Vector3(x, y, z) };
        public static TorusMesh Torus(float inner, float outer, int seg = 24) => new TorusMesh { InnerRadius = inner, OuterRadius = outer, Rings = seg, RingSegments = 10 };

        public static Label3D Label(Node3D parent, string text, Vector3 pos, float size = 0.25f, string color = "#ffffff")
        {
            var l = new Label3D
            {
                Text = text,
                Position = pos,
                PixelSize = 0.004f * size / 0.25f,
                FontSize = 64,
                OutlineSize = 18,
                Modulate = new Color(color),
                OutlineModulate = Ink,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                NoDepthTest = true,
                RenderPriority = 10,
                OutlineRenderPriority = 9,
                Font = Fonts.Bold,
            };
            parent.AddChild(l);
            return l;
        }
    }

    public static class Fonts
    {
        private static FontFile _bold, _regular;
        public static FontFile Bold => _bold ??= Load("res://assets/fonts/fredoka-latin-700-normal.woff2");
        public static FontFile Regular => _regular ??= Load("res://assets/fonts/fredoka-latin-600-normal.woff2");
        private static FontFile Load(string path) => ResourceLoader.Load<FontFile>(path);
    }
}
