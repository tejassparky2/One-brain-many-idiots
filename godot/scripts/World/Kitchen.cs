using System.Collections.Generic;
using Godot;
using OneBrain.Game.Sim;
using OneBrain.Godot.Body;

namespace OneBrain.Godot.World
{
    /// <summary>
    /// The kitchen set, built from the same <see cref="KitchenLayout"/> the browser server uses
    /// (sim x,y = Godot x,z; 12 x 8 m; counters 0.9 m high). Static geometry has real collision;
    /// props are rigid bodies the hands can grab.
    /// </summary>
    public partial class Kitchen : Node3D
    {
        public const float H = KitchenLayout.CounterHeight;
        public readonly Dictionary<PropKind, Prop> Props = new Dictionary<PropKind, Prop>();
        public Node3D DialKnob, Grease, Flames, RecipeCard;
        public Label3D RecipeLabel, ChopBadge, StirBadge, DialBadge, WipeBadge;
        public OmniLight3D StoveGlow;
        public Node3D StoveFire; // Effekseer flame loop over the burner (null without the extension)
        public readonly Customer[] Customers = new Customer[2];
        public DirectionalLight3D Sun;
        public WorldEnvironment Env;
        public Landscape Land;
        public Garden Garden;
        public Crowd Crowd;
        public bool HighQuality;

        public static Vector3 P(Vec2 v, float y = 0) => new Vector3(v.X, y, v.Y);

        public void Build(bool highQuality = true)
        {
            HighQuality = highQuality;
            BuildEnvironment(highQuality);
            Land = new Landscape { Name = "Landscape" };
            AddChild(Land);
            Land.Build(highQuality);
            BuildRoom();
            foreach (var c in KitchenLayout.Counters) Counter(c.Name, c.Area.MinX, c.Area.MinY, c.Area.MaxX, c.Area.MaxY);
            BuildStations();
            BuildProps();
            Garden = new Garden { Name = "Garden" };
            AddChild(Garden);
            Garden.Build(Look.Pbr("farm_soil", 0.9f, triplanar: true, fallback: "#5b3a22"));
            foreach (var p in Props.Values) if (p.IsVegetable) Garden.Bury(p, SpotOf(p.Kind));
            Dressing.Build(this);
            for (int i = 0; i < 2; i++)
            {
                var p = i == 0 ? KitchenLayout.CustomerA : KitchenLayout.CustomerB;
                Customers[i] = new Customer { Name = "Customer" + (i == 0 ? "A" : "B") };
                AddChild(Customers[i]);
                Customers[i].Build(i, P(p) + new Vector3(0, 0, 0.9f));
            }
            Crowd = new Crowd { Name = "Crowd" };
            AddChild(Crowd);
            Crowd.Build(this);
        }

        // ------------------------------------------------------------ light and atmosphere

        private void BuildEnvironment(bool high)
        {
            // a real sky (CC0 HDRI from Poly Haven) lights and reflects the scene; a painted one if it is missing
            const string hdri = "res://assets/cc0/citrus_orchard_puresky/citrus_orchard_puresky_1k.hdr";
            Material sky = ResourceLoader.Exists(hdri)
                ? new PanoramaSkyMaterial { Panorama = ResourceLoader.Load<Texture2D>(hdri), EnergyMultiplier = 1.1f }
                : new ProceduralSkyMaterial
                {
                    SkyTopColor = new Color("7ec8f5"), SkyHorizonColor = new Color("ffe9c4"),
                    GroundBottomColor = new Color("3a2e40"), GroundHorizonColor = new Color("b89a8a"),
                };
            var env = new Environment
            {
                BackgroundMode = Environment.BGMode.Sky,
                ReflectedLightSource = Environment.ReflectionSource.Sky,
                AmbientLightSource = Environment.AmbientSource.Sky,
                AmbientLightSkyContribution = 0.55f,
                AmbientLightEnergy = 0.65f,
                Sky = new Sky { SkyMaterial = sky },
                TonemapMode = Environment.ToneMapper.Aces,
                TonemapExposure = 0.92f,
                GlowEnabled = true,
                GlowIntensity = 0.35f,
                GlowBloom = 0.05f,
                SsaoEnabled = high,
                SsaoIntensity = 1.4f,
                SsaoRadius = 0.6f,
                AdjustmentEnabled = true,
                AdjustmentSaturation = 1.12f,
            };
            Env = new WorldEnvironment { Environment = env };
            AddChild(Env);
            Sun = new DirectionalLight3D
            {
                LightColor = new Color("ffeccc"), LightEnergy = 1.2f, ShadowEnabled = true,
                DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits, DirectionalShadowMaxDistance = 30f,
                ShadowBlur = 1.5f,
            };
            AddChild(Sun);
            Sun.LookAtFromPosition(new Vector3(3, 13, 9), new Vector3(6, 0, 4), Vector3.Up);
            var fill = new DirectionalLight3D { LightColor = new Color("bcd7ff"), LightEnergy = 0.35f };
            AddChild(fill);
            fill.LookAtFromPosition(new Vector3(15, 6, 2), new Vector3(6, 0, 4), Vector3.Up);
        }

        // ------------------------------------------------------------ room shell

        private StaticBody3D Solid(Vector3 size, Vector3 pos, Material mat, Node3D parent = null)
        {
            var b = new StaticBody3D { Position = pos, CollisionLayer = Body.PhysicsLayers.World, CollisionMask = 0 };
            b.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
            if (mat != null) Look.Mesh(b, Look.Box(size.X, size.Y, size.Z), mat, Vector3.Zero);
            (parent ?? this).AddChild(b);
            return b;
        }

        private void BuildRoom()
        {
            float W = KitchenLayout.Width, D = KitchenLayout.Depth;
            var floorMat = (StandardMaterial3D)Look.Pbr("floor_tiles_06", 1f, fallback: "#e6d3b3").Duplicate();
            floorMat.Uv1Scale = new Vector3(W / 2.2f, D / 2.2f, 1);
            if (floorMat.AlbedoTexture == null) { floorMat.AlbedoTexture = Tex.Checker("efe2c8", "c7ab86", 4); floorMat.Uv1Scale = new Vector3(W / 4, D / 4, 1); }
            var floor = Solid(new Vector3(W, 0.2f, D), new Vector3(W / 2, -0.1f, D / 2), null);
            Look.Mesh(floor, new PlaneMesh { Size = new Vector2(W, D) }, floorMat, new Vector3(0, 0.1f, 0), shadow: false);
            // the patio in front of the hatch, and a solid floor under it for walking customers
            var patio = (StandardMaterial3D)Look.Pbr("cobblestone_floor_01", 1f, fallback: "#b07a4f").Duplicate();
            patio.Uv1Scale = new Vector3((W + 8) / 2.5f, 7 / 2.5f, 1);
            Look.Mesh(this, new PlaneMesh { Size = new Vector2(W + 8, 7) }, patio, new Vector3(W / 2, 0.005f, D + 3.65f), shadow: false);
            Solid(new Vector3(W + 8, 0.2f, 7), new Vector3(W / 2, -0.1f, D + 3.65f), null);

            var paint = Look.Pbr("white_plaster_rough_01", 0.6f, triplanar: true, fallback: "#f6dcae", tint: "#fbe8c8");
            var trim = Look.Toon("#e9c58a", 0.6f);
            Solid(new Vector3(W + 0.6f, 3f, 0.3f), new Vector3(W / 2, 1.5f, -0.15f), paint);
            var tiles = (StandardMaterial3D)Look.Pbr("long_white_tiles", 1f, fallback: "#ffffff").Duplicate();
            tiles.Uv1Scale = new Vector3((W - 0.8f) / 1.0f, 0.8f / 1.0f, 1);
            if (tiles.AlbedoTexture == null) { tiles.AlbedoTexture = Tex.Subway(); tiles.Uv1Scale = new Vector3((W - 0.8f) / 1.2f, 0.8f / 0.6f, 1); }
            Look.Mesh(this, new PlaneMesh { Size = new Vector2(W - 0.8f, 0.8f), Orientation = PlaneMesh.OrientationEnum.Z }, tiles, new Vector3(W / 2, H + 0.4f, 0.005f), shadow: false);
            Look.Mesh(this, Look.Box(W + 0.7f, 0.12f, 0.38f), trim, new Vector3(W / 2, 3f, -0.12f));
            // east wall whole; the west wall has a door out to the garden
            Solid(new Vector3(0.3f, 1.1f, D + 0.3f), new Vector3(W + 0.15f, 0.55f, D / 2 - 0.15f), paint);
            Look.Mesh(this, Look.Box(0.38f, 0.08f, D + 0.36f), trim, new Vector3(W + 0.15f, 1.12f, D / 2 - 0.15f));
            foreach (var (z0, z1) in new[] { (-0.3f, DoorZ0), (DoorZ1, D) })
            {
                Solid(new Vector3(0.3f, 1.1f, z1 - z0), new Vector3(-0.15f, 0.55f, (z0 + z1) / 2), paint);
                Look.Mesh(this, Look.Box(0.38f, 0.08f, z1 - z0 + 0.06f), trim, new Vector3(-0.15f, 1.12f, (z0 + z1) / 2));
            }
            // door posts and a lintel sign
            foreach (float z in new[] { DoorZ0, DoorZ1 }) Look.Mesh(this, Look.Box(0.34f, 2.2f, 0.14f), Look.Pbr("kitchen_wood", 0.5f, triplanar: true, fallback: "#8a5a35"), new Vector3(-0.15f, 1.1f, z));
            Look.Mesh(this, Look.Box(0.34f, 0.16f, DoorZ1 - DoorZ0 + 0.14f), Look.Pbr("kitchen_wood", 0.5f, triplanar: true, fallback: "#8a5a35"), new Vector3(-0.15f, 2.2f, (DoorZ0 + DoorZ1) / 2));
            Look.Label(this, "GARDEN", new Vector3(-0.35f, 2.45f, (DoorZ0 + DoorZ1) / 2), 0.26f, "#a9e34b");
            // invisible walls keep the body (not thrown props) inside on the open south side
            var southGap = Solid(new Vector3(W, 2f, 0.3f), new Vector3(W / 2, 1f, D + 0.15f), null);
            southGap.CollisionLayer = Body.PhysicsLayers.World;
            // low planter wall between the sink and the hatch
            Look.Mesh(this, Look.Box(4f, 0.42f, 0.3f), Look.Toon("#d9a273", 0.7f), new Vector3(5.2f, 0.21f, D + 0.15f));
            for (int i = 0; i < 5; i++) Plant(new Vector3(3.6f + i * 0.8f, 0.42f, D + 0.15f), 0.85f);

            // wall dressing
            Window(new Vector3(2.6f, 2.15f, 0.02f));
            Shelf(new Vector3(5.9f, 2.0f, 0f));
            Hood(new Vector3(KitchenLayout.Stove.X, 0, 0));
            Clock(new Vector3(3.6f, 2.6f, 0.03f));
            Plant(new Vector3(11.4f, H, 0.3f), 0.9f);
        }

        public const float DoorZ0 = 1.25f, DoorZ1 = 3.35f;

        public static int SpotOf(PropKind k) => k == PropKind.Carrot ? 0 : k == PropKind.Tomato ? 1 : 2;

        private void Counter(string name, float x0, float z0, float x1, float z1)
        {
            float w = x1 - x0, d = z1 - z0;
            var (body, door) = name switch
            {
                "island" => ("#c48a5a", "#d9a273"),
                "hatch" => ("#e07a5f", "#ec9479"),
                _ => ("#5fb3a5", "#79c8ba"),
            };
            var b = Solid(new Vector3(w, H, d), new Vector3((x0 + x1) / 2, H / 2, (z0 + z1) / 2), null);
            Look.Mesh(b, Look.Box(w, H - 0.14f, d), Look.Toon(body, 0.6f), new Vector3(0, 0.02f, 0));
            Look.Mesh(b, Look.Box(w - 0.1f, 0.09f, d - 0.1f), Look.Toon("#3b2f36", 0.9f), new Vector3(0, -H / 2 + 0.045f, 0));
            var top = name == "island"
                ? Look.Pbr("kitchen_wood", 0.8f, triplanar: true, fallback: "#e0b07a")
                : Look.Pbr("marble_01", 0.7f, triplanar: true, fallback: "#f2efe9");
            Look.Mesh(b, Look.Box(w + 0.06f, 0.07f, d + 0.06f), top, new Vector3(0, H / 2 - 0.035f, 0));
            // doors on the side facing the camera (+z)
            int n = Mathf.Max(1, Mathf.RoundToInt(w / 0.62f));
            float dw = w / n;
            for (int i = 0; i < n; i++)
            {
                float x = -w / 2 + dw * (i + 0.5f);
                Look.Mesh(b, Look.Box(dw - 0.07f, H - 0.3f, 0.03f), Look.Toon(door, 0.55f), new Vector3(x, 0.03f, d / 2 + 0.01f));
                Look.Mesh(b, Look.Sphere(0.025f, 10), Look.Toon("#f2c14e", 0.3f, false, 0.7f), new Vector3(x + (i % 2 == 1 ? -1 : 1) * (dw / 2 - 0.1f), H / 2 - 0.3f, d / 2 + 0.04f));
            }
        }

        // ------------------------------------------------------------ stations

        private void BuildStations()
        {
            // pantry crate (low tray so the vegetables stay visible)
            var crate = Tex.WoodMat("d4a373");
            var pantry = P(KitchenLayout.PantryCrate, H);
            Look.Mesh(this, Look.Box(1.35f, 0.03f, 0.55f), crate, pantry + new Vector3(0, 0.015f, 0));
            foreach (float dz in new[] { -0.27f, 0.27f }) Look.Mesh(this, Look.Box(1.35f, 0.07f, 0.035f), crate, pantry + new Vector3(0, 0.035f, dz));
            // chopping board (static, the prep bowl sits on it)
            Look.Mesh(this, Look.Box(0.72f, 0.045f, 0.46f), Tex.WoodMat("d9a066"), P(KitchenLayout.ChoppingBoard, H + 0.022f));
            ChopBadge = Look.Label(this, "", P(KitchenLayout.ChoppingBoard, H + 0.35f) + new Vector3(0, 0, 0.6f), 0.28f, "#ffd43b");
            // stove top, burner, flames, glow
            var stove = P(KitchenLayout.Stove, H);
            Look.Mesh(this, Look.Box(0.86f, 0.05f, 0.62f), Look.Toon("#2b2d33", 0.25f, false, 0.3f), stove + new Vector3(0, 0.025f, 0));
            Look.Mesh(this, Look.Torus(0.17f, 0.21f, 32), Look.Toon("#3a3d44", 0.4f, false, 0, "#ff4d1a", 0.6f), stove + new Vector3(0, 0.06f, 0));
            Flames = new Node3D { Position = stove + new Vector3(0, 0.06f, 0) };
            AddChild(Flames);
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.Tau / 12;
                var c = i % 2 == 0 ? "#4fa3ff" : "#ffb02e";
                Look.Mesh(Flames, Look.Cylinder(0f, 0.025f, 0.1f, 6), Look.Toon(c, 0.5f, false, 0, c, 2.5f), new Vector3(Mathf.Cos(a) * 0.25f, 0.05f, Mathf.Sin(a) * 0.25f), shadow: false);
            }
            StoveFire = FX.Vfx.Loop(this, FX.Vfx.Fire, stove + new Vector3(0, 0.05f, 0), 0.18f);
            FX.Vfx.Stop(StoveFire);
            StoveGlow = new OmniLight3D { LightColor = new Color("ff7a2e"), OmniRange = 2.2f, LightEnergy = 0f, Position = stove + new Vector3(0, 0.35f, 0.2f) };
            AddChild(StoveGlow);
            StirBadge = Look.Label(this, "", stove + new Vector3(-0.55f, 0.4f, 0.6f), 0.28f, "#7fd3ff");
            // dial knob on the counter front
            DialKnob = new Node3D { Position = new Vector3(KitchenLayout.StoveDial.X, H - 0.14f, 0.79f) };
            AddChild(DialKnob);
            Look.Mesh(DialKnob, Look.Cylinder(0.065f, 0.075f, 0.06f), Look.Toon("#f1f1f1", 0.3f, true), Vector3.Zero, rot: new Vector3(Mathf.Pi / 2, 0, 0));
            Look.Mesh(DialKnob, Look.Box(0.02f, 0.075f, 0.03f), Look.Toon("#e53935"), new Vector3(0, 0.03f, 0.03f));
            Look.Mesh(this, Look.Cylinder(0.13f, 0.13f, 0.01f, 32), Look.Toon("#2e3138", 0.5f), new Vector3(KitchenLayout.StoveDial.X, H - 0.14f, 0.757f), rot: new Vector3(Mathf.Pi / 2, 0, 0));
            DialBadge = Look.Label(this, "", new Vector3(KitchenLayout.StoveDial.X + 0.45f, H + 0.3f, 1.05f), 0.26f, "#ff922b");
            // recipe card on the wall (readable text only for whoever may see it)
            RecipeCard = new Node3D { Position = P(KitchenLayout.RecipeCard, 1.62f) + new Vector3(0, 0, 0.04f) };
            AddChild(RecipeCard);
            Look.Mesh(RecipeCard, Look.Box(0.5f, 0.36f, 0.01f), Look.Toon("#fffdf4", 0.9f), Vector3.Zero, rot: new Vector3(0, 0, -0.04f));
            Look.Mesh(RecipeCard, Look.Sphere(0.025f, 10), Look.Toon("#e53935", 0.4f), new Vector3(0, 0.15f, 0.01f));
            RecipeLabel = Look.Label(RecipeCard, "RECIPE\nDIAL ?", new Vector3(0, 0, 0.02f), 0.2f, "#2a1d2e");
            RecipeLabel.Billboard = BaseMaterial3D.BillboardModeEnum.Disabled;
            RecipeLabel.OutlineSize = 0;
            // bowl shelf, ladle mat, sink
            Look.Mesh(this, Look.Box(0.72f, 0.04f, 0.46f), Tex.WoodMat("a86f45"), P(KitchenLayout.BowlShelf, H + 0.02f));
            Look.Mesh(this, Look.Cylinder(0.2f, 0.2f, 0.008f), Look.Toon("#d9cbb5", 0.9f), P(KitchenLayout.LadleHome, H + 0.004f));
            var sink = P(KitchenLayout.SinkBasin, H);
            var steel = Look.Toon("#c9d1d6", 0.2f, false, 0.85f);
            Look.Mesh(this, Look.Box(0.95f, 0.03f, 0.55f), steel, sink + new Vector3(0, 0.015f, 0));
            Look.Mesh(this, Look.Box(0.8f, 0.02f, 0.4f), Look.Toon("#7fd3ff", 0.05f), sink + new Vector3(0, 0.032f, 0), shadow: false);
            Look.Mesh(this, Look.Cylinder(0.022f, 0.022f, 0.38f, 10), steel, sink + new Vector3(0, 0.19f, 0.27f));
            Look.Mesh(this, Look.Cylinder(0.022f, 0.022f, 0.2f, 10), steel, sink + new Vector3(0, 0.37f, 0.18f), rot: new Vector3(Mathf.Pi / 2, 0, 0));
            // grease stain on the island
            Grease = new Node3D { Position = P(KitchenLayout.GreaseSpot, H + 0.075f) };
            AddChild(Grease);
            var greaseMat = new StandardMaterial3D { AlbedoTexture = Tex.Splat("6d4c2f"), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            Look.Mesh(Grease, new PlaneMesh { Size = new Vector2(1f, 1f) }, greaseMat, Vector3.Zero, shadow: false);
            WipeBadge = Look.Label(this, "", P(KitchenLayout.GreaseSpot, H + 0.5f), 0.26f, "#5ad1c4");
            // service bell
            Look.Mesh(this, Look.Sphere(0.08f, 16), Look.Toon("#f2c14e", 0.25f, true, 0.8f), new Vector3(11.3f, H + 0.04f, 7.65f), scale: new Vector3(1, 0.6f, 1));
        }

        // ------------------------------------------------------------ props

        private void BuildProps()
        {
            AddProp(PropKind.Carrot, KitchenLayout.HomeOf(ObjKind.Carrot));
            AddProp(PropKind.Tomato, KitchenLayout.HomeOf(ObjKind.Tomato));
            AddProp(PropKind.Onion, KitchenLayout.HomeOf(ObjKind.Onion));
            AddProp(PropKind.PrepBowl, KitchenLayout.PrepBowlHome);
            AddProp(PropKind.Knife, KitchenLayout.KnifeHome);
            AddProp(PropKind.Pot, KitchenLayout.Stove);
            AddProp(PropKind.Ladle, KitchenLayout.LadleHome);
            AddProp(PropKind.SoupBowl, KitchenLayout.BowlShelf);
            AddProp(PropKind.Sponge, KitchenLayout.SpongeHome);
        }

        private Prop AddProp(PropKind kind, Vec2 at)
        {
            var p = PropFactory.Create(kind);
            AddChild(p);
            p.Home = P(at, H + p.RestHeight + 0.01f);
            p.GlobalPosition = p.Home;
            Props[kind] = p;
            return p;
        }

        /// <summary>Height of the walkable/placeable surface under a point (floor 0, counter tops 0.9).</summary>
        public float Surface(Vector3 p)
        {
            using var q = PhysicsRayQueryParameters3D.Create(new Vector3(p.X, 3f, p.Z), new Vector3(p.X, -1f, p.Z), Body.PhysicsLayers.World);
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
            return hit.Count > 0 ? ((Vector3)hit["position"]).Y : 0f;
        }

        private readonly global::Godot.Collections.Array<Rid> _exclude = new global::Godot.Collections.Array<Rid>();

        /// <summary>Like <see cref="Surface"/> but loose props count too (hands hover over a pot's rim, not inside its wall). Held props are ignored.</summary>
        public float ReachSurface(Vector3 p)
        {
            _exclude.Clear();
            foreach (var prop in Props.Values) if (prop.Held || !prop.Visible) _exclude.Add(prop.GetRid());
            using var q = PhysicsRayQueryParameters3D.Create(new Vector3(p.X, 3f, p.Z), new Vector3(p.X, -1f, p.Z), Body.PhysicsLayers.World | Body.PhysicsLayers.Props, _exclude);
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
            return hit.Count > 0 ? ((Vector3)hit["position"]).Y : 0f;
        }

        /// <summary>Every prop back home, cleared of contents (a fresh mission).</summary>
        public void ResetProps()
        {
            Garden?.ResetSoil();
            Crowd?.ResetHatch();
            foreach (var p in Props.Values)
            {
                p.Contents = 0; p.Chopped = false; p.Full = false;
                Respawn(p);
                p.Refresh();
            }
        }

        public void Respawn(Prop p)
        {
            if (p.IsVegetable && Garden != null)
            {
                p.Broken = false;
                Garden.Bury(p, SpotOf(p.Kind));
                return;
            }
            p.LinearVelocity = Vector3.Zero;
            p.AngularVelocity = Vector3.Zero;
            p.GlobalTransform = new Transform3D(Basis.Identity, p.Home);
            p.Broken = false;
            p.Visible = true;
            p.Freeze = false;
            p.CollisionLayer = Body.PhysicsLayers.Props;
        }

        // ------------------------------------------------------------ decor

        private void Plant(Vector3 pos, float s)
        {
            var g = new Node3D { Position = pos, Scale = Vector3.One * s };
            AddChild(g);
            Look.Mesh(g, Look.Cylinder(0.12f, 0.09f, 0.18f, 16), Look.Toon("#d9673b", 0.7f, true), new Vector3(0, 0.09f, 0));
            for (int i = 0; i < 7; i++)
            {
                float a = i * 2.2f;
                Look.Mesh(g, Look.Sphere(0.07f, 10), Look.Toon(i % 2 == 0 ? "#4caf50" : "#66bb6a", 0.6f), new Vector3(Mathf.Cos(a) * 0.06f, 0.28f + (i % 3) * 0.04f, Mathf.Sin(a) * 0.06f),
                    rot: new Vector3(Mathf.Sin(a) * 0.6f, a, Mathf.Cos(a) * 0.6f), scale: new Vector3(0.6f, 1.6f, 0.35f));
            }
        }

        private void Window(Vector3 pos)
        {
            Look.Mesh(this, Look.Box(1.7f, 0.95f, 0.1f), Look.Toon("#ffffff", 0.5f), pos);
            var sky = new StandardMaterial3D { AlbedoTexture = Tex.Sky(), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            Look.Mesh(this, new PlaneMesh { Size = new Vector2(1.52f, 0.78f), Orientation = PlaneMesh.OrientationEnum.Z }, sky, pos + new Vector3(0, 0, 0.056f), shadow: false);
            Look.Mesh(this, Look.Box(0.05f, 0.8f, 0.04f), Look.Toon("#ffffff", 0.5f), pos + new Vector3(0, 0, 0.07f));
            Look.Mesh(this, Look.Box(1.55f, 0.05f, 0.04f), Look.Toon("#ffffff", 0.5f), pos + new Vector3(0, 0, 0.07f));
            Look.Mesh(this, Look.Box(1.85f, 0.06f, 0.2f), Look.Toon("#e9c58a", 0.6f), pos + new Vector3(0, -0.5f, 0.08f));
        }

        private void Shelf(Vector3 pos)
        {
            Look.Mesh(this, Look.Box(2.8f, 0.05f, 0.3f), Tex.WoodMat("b5793f"), pos + new Vector3(0, 0, 0.15f));
            string[] jars = { "#ffb4a2", "#ffd166", "#a0e7a0", "#9bd0ff", "#d0a7ff", "#ffadad" };
            float x = -1.15f;
            for (int i = 0; i < jars.Length; i++)
            {
                float h = 0.18f + (i % 3) * 0.05f;
                Look.Mesh(this, Look.Cylinder(0.065f, 0.065f, h * 0.75f, 16), Look.Toon(jars[i], 0.8f), pos + new Vector3(x, 0.025f + h * 0.38f, 0.15f));
                Look.Mesh(this, Look.Cylinder(0.072f, 0.072f, h, 16), new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.96f, 1f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.05f }, pos + new Vector3(x, 0.025f + h / 2, 0.15f), shadow: false);
                Look.Mesh(this, Look.Cylinder(0.077f, 0.077f, 0.035f, 16), Look.Toon(new[] { "#e85d4a", "#3d7fc1", "#2a9d8f" }[i % 3]), pos + new Vector3(x, 0.025f + h + 0.017f, 0.15f));
                x += 0.22f;
                if (i == 2) x += 0.6f;
            }
        }

        private void Hood(Vector3 pos)
        {
            var steel = Look.Toon("#c9d1d6", 0.3f, false, 0.8f);
            Look.Mesh(this, new CylinderMesh { TopRadius = 0.3f, BottomRadius = 0.62f, Height = 0.4f, RadialSegments = 4 }, steel, new Vector3(pos.X, 2.15f, 0.3f), rot: new Vector3(0, Mathf.Pi / 4, 0), scale: new Vector3(1, 1, 0.55f));
            Look.Mesh(this, Look.Box(0.4f, 0.7f, 0.3f), steel, new Vector3(pos.X, 2.65f, 0.15f));
            var lamp = new OmniLight3D { LightColor = new Color("fff2c4"), LightEnergy = 0.6f, OmniRange = 1.6f, Position = new Vector3(pos.X, 1.85f, 0.4f) };
            AddChild(lamp);
        }

        private Node3D _minute;
        private void Clock(Vector3 pos)
        {
            Look.Mesh(this, Look.Cylinder(0.2f, 0.2f, 0.05f, 32), Look.Toon("#fffdf4", 0.6f), pos, rot: new Vector3(Mathf.Pi / 2, 0, 0));
            Look.Mesh(this, Look.Torus(0.19f, 0.23f, 32), Look.Toon("#e85d4a", 0.5f), pos, rot: new Vector3(Mathf.Pi / 2, 0, 0));
            _minute = new Node3D { Position = pos + new Vector3(0, 0, 0.035f) };
            AddChild(_minute);
            Look.Mesh(_minute, Look.Box(0.014f, 0.14f, 0.01f), Look.Toon("#2a1d2e"), new Vector3(0, 0.07f, 0), shadow: false);
        }

        private float _t;
        public override void _Process(double delta)
        {
            _t += (float)delta;
            if (_minute != null) _minute.Rotation = new Vector3(0, 0, -_t * 0.5f);
        }
    }
}
