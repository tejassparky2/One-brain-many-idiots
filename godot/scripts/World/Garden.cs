using System.Collections.Generic;
using Godot;
using OneBrain.Godot.Body;

namespace OneBrain.Godot.World
{
    /// <summary>
    /// The kitchen garden outside the west door: a raised bed of real, diggable soil. The soil is a
    /// signed-distance field held in a Voxel Tools <c>VoxelBuffer</c> and meshed with its Transvoxel
    /// mesher (smooth terrain), and its collision is rebuilt from that mesh, so a hole dug by the
    /// physics hands is a real hole the feet step into. The vegetables start the mission buried here:
    /// an empty hand pressing Use over a sprout digs, and a few digs free the vegetable.
    /// Without the Voxel extension the same field is meshed as a height map instead.
    /// </summary>
    public partial class Garden : Node3D
    {
        public const float Voxel = 0.1f;
        public const int DigsNeeded = 3;
        // outer soil block and the inner diggable bed (world metres)
        public static readonly Rect2 Outer = new Rect2(-4.4f, 0.2f, 3.9f, 3.8f);   // x -4.4..-0.5, z 0.2..4.0
        public static readonly Rect2 Bed = new Rect2(-4.0f, 0.6f, 3.1f, 3.0f);     // x -4.0..-0.9, z 0.6..3.6
        public const float Top = 0f, Bottom = -0.75f, MaxDepth = -0.24f;
        public static readonly Vector3[] Spots = { new(-3.3f, 0, 1.35f), new(-2.45f, 0, 2.55f), new(-1.6f, 0, 1.45f) };

        private const int Pad0 = 1, Pad1 = 2;
        private int _nx, _ny, _nz;
        private float[] _sdf, _initial;
        private Vector3 _origin;
        private GodotObject _buffer, _mesher;
        private MeshInstance3D _view;
        private StaticBody3D _solid;
        private CollisionShape3D _shape;
        private Material _soil;
        private bool _dirty;
        public bool UsesVoxelTools { get; private set; }

        public sealed class Plot
        {
            public Prop Veg;
            public Vector3 Spot;
            public int Digs;
            public bool Buried;
            public Node3D Sprout;
        }
        public readonly List<Plot> Plots = new List<Plot>();

        public void Build(Material soil)
        {
            _soil = soil;
            _origin = new Vector3(Outer.Position.X, Bottom - 0.1f, Outer.Position.Y);
            _nx = Mathf.CeilToInt(Outer.Size.X / Voxel) + 1;
            _ny = Mathf.CeilToInt((Top + 0.3f - _origin.Y) / Voxel) + 1;
            _nz = Mathf.CeilToInt(Outer.Size.Y / Voxel) + 1;
            _sdf = new float[_nx * _ny * _nz];
            for (int z = 0; z < _nz; z++)
                for (int y = 0; y < _ny; y++)
                    for (int x = 0; x < _nx; x++)
                        _sdf[I(x, y, z)] = Initial(W(x, y, z));
            _initial = (float[])_sdf.Clone();

            _view = new MeshInstance3D { Name = "Soil", MaterialOverride = soil };
            AddChild(_view);
            _solid = new StaticBody3D { Name = "SoilBody", CollisionLayer = PhysicsLayers.World, CollisionMask = 0 };
            _shape = new CollisionShape3D();
            _solid.AddChild(_shape);
            AddChild(_solid);

            UsesVoxelTools = Ext.Voxel;
            if (UsesVoxelTools)
            {
                _buffer = Ext.New("VoxelBuffer");
                _buffer.Call("create", _nx + Pad0 + Pad1, _ny + Pad0 + Pad1, _nz + Pad0 + Pad1);
                _buffer.Call("set_channel_depth", 1, 1); // SDF channel, 16-bit
                _buffer.Call("fill_f", 1f, 1);
                _mesher = Ext.New("VoxelMesherTransvoxel");
                _mesher.Set("transitions_enabled", false);
                // the mesher works in voxel units from the first non-padding voxel
                _view.Position = _origin;
                _view.Scale = Vector3.One * Voxel;
                _solid.Position = _origin;
                _solid.Scale = Vector3.One * Voxel;
            }
            PushRegion(0, 0, 0, _nx - 1, _ny - 1, _nz - 1);
            Remesh();
            BuildFrame();
        }

        private int I(int x, int y, int z) => x + _nx * (y + _ny * z);
        private Vector3 W(int x, int y, int z) => _origin + new Vector3(x, y, z) * Voxel;

        /// <summary>Distance field of the untouched bed (voxel units, positive = air).</summary>
        private float Initial(Vector3 p)
        {
            float top = (p.Y - Top) / Voxel;
            float bottom = (Bottom - p.Y) / Voxel;
            float inset = Mathf.Min(Mathf.Min(p.X - Outer.Position.X, Outer.End.X - p.X), Mathf.Min(p.Z - Outer.Position.Y, Outer.End.Y - p.Z));
            float side = (Voxel * 1.5f - inset) / Voxel;
            return Mathf.Clamp(Mathf.Max(top, Mathf.Max(bottom, side)), -8f, 8f);
        }

        public static bool InBed(Vector3 p) => p.X > Bed.Position.X && p.X < Bed.End.X && p.Z > Bed.Position.Y && p.Z < Bed.End.Y;
        public static bool InGarden(Vector3 p) => p.X > Outer.Position.X - 1.2f && p.X < 0.2f && p.Z > Outer.Position.Y - 1.2f && p.Z < Outer.End.Y + 1.2f;

        // ------------------------------------------------------------ editing

        /// <summary>Carves a ball of soil out (a dig). Returns true when it removed any soil.</summary>
        public bool Carve(Vector3 c, float radius)
        {
            c.Y = Mathf.Max(c.Y, MaxDepth + radius * 0.6f);
            bool changed = false;
            int x0 = Mathf.Max(0, (int)((c.X - radius - _origin.X) / Voxel) - 1), x1 = Mathf.Min(_nx - 1, (int)((c.X + radius - _origin.X) / Voxel) + 2);
            int y0 = Mathf.Max(0, (int)((c.Y - radius - _origin.Y) / Voxel) - 1), y1 = Mathf.Min(_ny - 1, (int)((c.Y + radius - _origin.Y) / Voxel) + 2);
            int z0 = Mathf.Max(0, (int)((c.Z - radius - _origin.Z) / Voxel) - 1), z1 = Mathf.Min(_nz - 1, (int)((c.Z + radius - _origin.Z) / Voxel) + 2);
            for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var p = W(x, y, z);
                        if (!InBed(p)) continue;
                        float ball = (radius - p.DistanceTo(c)) / Voxel; // positive inside the ball
                        int i = I(x, y, z);
                        float v = Mathf.Max(_sdf[i], Mathf.Clamp(ball, -8f, 8f));
                        if (v != _sdf[i]) { _sdf[i] = v; changed = true; }
                    }
            if (changed) { PushRegion(x0, y0, z0, x1, y1, z1); _dirty = true; }
            return changed;
        }

        /// <summary>Puts the untouched soil back around a spot (replanting).</summary>
        public void Refill(Vector3 c, float radius)
        {
            int x0 = Mathf.Max(0, (int)((c.X - radius - _origin.X) / Voxel)), x1 = Mathf.Min(_nx - 1, (int)((c.X + radius - _origin.X) / Voxel) + 1);
            int z0 = Mathf.Max(0, (int)((c.Z - radius - _origin.Z) / Voxel)), z1 = Mathf.Min(_nz - 1, (int)((c.Z + radius - _origin.Z) / Voxel) + 1);
            for (int z = z0; z <= z1; z++)
                for (int y = 0; y < _ny; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var p = W(x, y, z);
                        if (new Vector2(p.X - c.X, p.Z - c.Z).Length() <= radius) _sdf[I(x, y, z)] = _initial[I(x, y, z)];
                    }
            PushRegion(x0, 0, z0, x1, _ny - 1, z1);
            _dirty = true;
        }

        public void ResetSoil()
        {
            System.Array.Copy(_initial, _sdf, _sdf.Length);
            PushRegion(0, 0, 0, _nx - 1, _ny - 1, _nz - 1);
            _dirty = true;
        }

        /// <summary>Top of the soil at a point (metres), or null outside the bed.</summary>
        public float? SoilHeight(Vector3 p)
        {
            int x = Mathf.RoundToInt((p.X - _origin.X) / Voxel), z = Mathf.RoundToInt((p.Z - _origin.Z) / Voxel);
            if (x < 0 || z < 0 || x >= _nx || z >= _nz) return null;
            for (int y = _ny - 2; y >= 0; y--)
            {
                float a = _sdf[I(x, y, z)], b = _sdf[I(x, y + 1, z)];
                if (a <= 0 && b > 0) return _origin.Y + (y + a / (a - b)) * Voxel;
            }
            return null;
        }

        private void PushRegion(int x0, int y0, int z0, int x1, int y1, int z1)
        {
            if (_buffer == null) return;
            for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        _buffer.Call("set_voxel_f", _sdf[I(x, y, z)], x + Pad0, y + Pad0, z + Pad0, 1);
        }

        public override void _PhysicsProcess(double delta)
        {
            if (_dirty) Remesh();
        }

        /// <summary>Rebuilds the soil mesh and its collision now (normally once per physics frame after edits).</summary>
        public void Remesh()
        {
            _dirty = false;
            Mesh mesh = null;
            if (_buffer != null)
            {
                var mats = new global::Godot.Collections.Array<Material> { _soil };
                mesh = _mesher.Call("build_mesh", _buffer, mats, new global::Godot.Collections.Dictionary()).As<Mesh>();
            }
            else mesh = HeightMesh();
            _view.Mesh = mesh;
            _shape.Shape = mesh != null && mesh.GetSurfaceCount() > 0 ? mesh.CreateTrimeshShape() : null;
        }

        /// <summary>Fallback mesher: the top surface of the field as a grid (no overhangs, which a bed of soil does not need).</summary>
        private ArrayMesh HeightMesh()
        {
            using var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            float H(int x, int z)
            {
                var p = W(x, 0, z);
                return SoilHeight(p) ?? Bottom;
            }
            for (int z = 1; z < _nz - 2; z++)
                for (int x = 1; x < _nx - 2; x++)
                {
                    var a = new Vector3(_origin.X + x * Voxel, H(x, z), _origin.Z + z * Voxel);
                    var b = new Vector3(a.X + Voxel, H(x + 1, z), a.Z);
                    var c = new Vector3(a.X, H(x, z + 1), a.Z + Voxel);
                    var d = new Vector3(a.X + Voxel, H(x + 1, z + 1), a.Z + Voxel);
                    foreach (var v in new[] { a, b, c, b, d, c }) { st.SetUV(new Vector2(v.X, v.Z)); st.AddVertex(v); }
                }
            st.GenerateNormals();
            return st.Commit();
        }

        private void BuildFrame()
        {
            var wood = Look.Pbr("planter_box_01", fallback: "#8a5a35");
            float y = 0.03f, t = 0.09f, h = 0.16f;
            var o = Outer;
            Look.Mesh(this, Look.Box(o.Size.X + t, h, t), wood, new Vector3(o.GetCenter().X, y, o.Position.Y));
            Look.Mesh(this, Look.Box(o.Size.X + t, h, t), wood, new Vector3(o.GetCenter().X, y, o.End.Y));
            Look.Mesh(this, Look.Box(t, h, o.Size.Y + t), wood, new Vector3(o.Position.X, y, o.GetCenter().Y));
            Look.Mesh(this, Look.Box(t, h, o.Size.Y + t), wood, new Vector3(o.End.X, y, o.GetCenter().Y));
        }

        // ------------------------------------------------------------ vegetables

        public Plot PlotOf(Prop p)
        {
            foreach (var pl in Plots) if (pl.Veg == p) return pl;
            return null;
        }

        public bool IsBuried(Prop p) => PlotOf(p) is Plot pl && pl.Buried;

        /// <summary>Plants a vegetable in its spot: soil restored, prop frozen in the ground with leaves showing.</summary>
        public void Bury(Prop veg, int spot)
        {
            var pl = PlotOf(veg);
            if (pl == null)
            {
                pl = new Plot { Veg = veg, Spot = Spots[spot % Spots.Length] };
                pl.Sprout = Sprout(veg.Kind);
                Plots.Add(pl);
            }
            Refill(pl.Spot, 0.42f);
            pl.Digs = 0;
            pl.Buried = true;
            pl.Sprout.Visible = true;
            pl.Sprout.Position = pl.Spot + new Vector3(0, Top, 0);
            veg.Freeze = true;
            veg.CollisionLayer = 0;
            veg.LinearVelocity = Vector3.Zero;
            veg.AngularVelocity = Vector3.Zero;
            veg.Visible = true;
            veg.GlobalTransform = new Transform3D(Basis.Identity, pl.Spot + new Vector3(0, Top - veg.RestHeight - 0.03f, 0));
        }

        /// <summary>
        /// An empty hand digs at <paramref name="hand"/>. Returns the vegetable it freed, if any.
        /// </summary>
        public Prop Dig(Vector3 hand, out bool dug)
        {
            dug = false;
            if (!InBed(hand) || hand.Y > 0.75f) return null;
            Plot best = null;
            float bestD = 0.5f;
            foreach (var pl in Plots)
            {
                if (!pl.Buried) continue;
                float d = new Vector2(hand.X - pl.Spot.X, hand.Z - pl.Spot.Z).Length();
                if (d < bestD) { bestD = d; best = pl; }
            }
            // dig next to the vegetable (or where the hand is), a bit deeper each time
            var at = best != null ? best.Spot + new Vector3((best.Digs - 1) * 0.12f, 0, ((best.Digs % 2) - 0.5f) * 0.14f) : hand;
            float floor = SoilHeight(at) ?? Top;
            dug = Carve(new Vector3(at.X, floor + 0.04f, at.Z), 0.17f);
            if (best == null) return null;
            best.Digs++;
            if (best.Digs < DigsNeeded) return null;
            Unearth(best);
            return best.Veg;
        }

        private void Unearth(Plot pl)
        {
            pl.Buried = false;
            pl.Sprout.Visible = false;
            Carve(pl.Spot + new Vector3(0, Top - 0.02f, 0), 0.2f);
            var v = pl.Veg;
            // it pops out of the ground and lands on the bed surface, a little toward the door
            v.GlobalTransform = new Transform3D(Basis.Identity, pl.Spot + new Vector3(0, Top + v.RestHeight + 0.15f, 0));
            v.Freeze = false;
            v.CollisionLayer = PhysicsLayers.Props;
            v.LinearVelocity = new Vector3(1.1f, 2.4f, 0.15f);
            v.AngularVelocity = new Vector3(3f, 1f, 2f);
        }

        private Node3D Sprout(PropKind kind)
        {
            var g = new Node3D { Name = "Sprout" + kind };
            AddChild(g);
            string leaf = kind == PropKind.Onion ? "#7fb069" : kind == PropKind.Tomato ? "#3f8f3a" : "#5fae3c";
            var mat = Look.Toon(leaf, 0.6f, true);
            int n = kind == PropKind.Onion ? 4 : 6;
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.Tau / n + 0.4f;
                float tall = kind == PropKind.Onion ? 0.34f : 0.22f;
                Look.Mesh(g, kind == PropKind.Onion ? Look.Cylinder(0.008f, 0.016f, tall, 6) : Look.Sphere(0.05f, 8), mat,
                    new Vector3(Mathf.Cos(a) * 0.04f, tall * 0.5f, Mathf.Sin(a) * 0.04f),
                    rot: new Vector3(Mathf.Sin(a) * 0.35f, a, Mathf.Cos(a) * 0.35f),
                    scale: kind == PropKind.Onion ? Vector3.One : new Vector3(0.5f, 1.9f, 0.3f), shadow: true);
            }
            if (kind == PropKind.Tomato)
                for (int i = 0; i < 3; i++)
                    Look.Mesh(g, Look.Sphere(0.03f, 10), Look.Toon("#e8433a", 0.4f, true), new Vector3(Mathf.Cos(i * 2.1f) * 0.09f, 0.16f + i * 0.03f, Mathf.Sin(i * 2.1f) * 0.09f));
            if (kind == PropKind.Carrot)
                Look.Mesh(g, Look.Cylinder(0.035f, 0.028f, 0.03f, 10), Look.Toon("#f28c28", 0.6f, true), new Vector3(0, 0.005f, 0));
            return g;
        }
    }
}
