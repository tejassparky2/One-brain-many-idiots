using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OneBrain.Game.Sim;

namespace OneBrain.Godot.World
{
    /// <summary>
    /// Navigation for everyone who walks on their own. Two navmeshes are baked at load with Godot's
    /// NavigationServer3D (Recast/Detour underneath): the patio, where customers come in from the
    /// street, queue at the hatch, sit down to eat and leave; and the kitchen plus garden, which
    /// crew bots use to walk the body's legs to the next job (see <see cref="BotWalker"/>).
    /// </summary>
    public partial class Crowd : Node3D
    {
        public const uint PatioLayer = 2, KitchenLayer = 1;
        private Kitchen _k;
        private Rid _map;
        private float _t;
        private readonly Random _rng = new Random(5150);
        private readonly List<Diner> _diners = new List<Diner>();
        private readonly bool[] _seatTaken = new bool[Dressing.Tables.Length * 2];
        private Vector3[] _seats;

        private sealed class Diner
        {
            public Customer C;
            public int Seat = -1;
            public float Wait;
            public int State; // 0 away, 1 walking in, 2 seated, 3 leaving
            public bool HatchCustomer;
        }

        public static Vector3 HatchSpot(int i) => Kitchen.P(i == 0 ? KitchenLayout.CustomerA : KitchenLayout.CustomerB) + new Vector3(0, 0, 0.9f);

        public void Build(Kitchen k)
        {
            _k = k;
            _seats = Dressing.Seats().ToArray();
            _map = k.GetWorld3D().NavigationMap;
            NavigationServer3D.MapSetCellSize(_map, 0.1f);
            NavigationServer3D.MapSetCellHeight(_map, 0.1f);
            AddChild(new NavigationRegion3D { Name = "PatioNav", NavigationMesh = BakePatio(), NavigationLayers = PatioLayer });
            AddChild(new NavigationRegion3D { Name = "KitchenNav", NavigationMesh = BakeKitchen(), NavigationLayers = KitchenLayer });

            // the two hatch customers start out at the hatch; three diners come and go
            for (int i = 0; i < 2; i++) _diners.Add(new Diner { C = k.Customers[i], HatchCustomer = true, State = 2 });
            for (int i = 0; i < 3; i++)
            {
                var c = new Customer { Name = "Diner" + i };
                AddChild(c);
                c.Build(2 + i, Dressing.Entrance);
                c.Visible = false;
                _diners.Add(new Diner { C = c, Wait = 1f + i * 4f });
            }
        }

        private static NavigationMesh NewMesh() => new NavigationMesh
        {
            CellSize = 0.1f, CellHeight = 0.1f, AgentRadius = 0.3f, AgentHeight = 1.6f, AgentMaxClimb = 0.2f, AgentMaxSlope = 40f,
            GeometryParsedGeometryType = NavigationMesh.ParsedGeometryType.MeshInstances,
        };

        private static void Floor(NavigationMeshSourceGeometryData3D src, float x0, float z0, float x1, float z1, float y = 0f)
            => src.AddFaces(new PlaneMesh { Size = new Vector2(x1 - x0, z1 - z0) }.GetFaces(), new Transform3D(Basis.Identity, new Vector3((x0 + x1) / 2, y, (z0 + z1) / 2)));

        private static void Block(NavigationMeshSourceGeometryData3D src, float x0, float z0, float x1, float z1, float h = 1f)
            => src.AddFaces(new BoxMesh { Size = new Vector3(x1 - x0, h, z1 - z0) }.GetFaces(), new Transform3D(Basis.Identity, new Vector3((x0 + x1) / 2, h / 2, (z0 + z1) / 2)));

        private static NavigationMesh BakePatio()
        {
            var nm = NewMesh();
            var src = new NavigationMeshSourceGeometryData3D();
            Floor(src, -4f, 8.35f, 21f, 15.3f);
            foreach (var t in Dressing.Tables) Block(src, t.X - 0.45f, t.Z - 0.45f, t.X + 0.45f, t.Z + 0.45f);
            NavigationServer3D.BakeFromSourceGeometryData(nm, src);
            return nm;
        }

        private static NavigationMesh BakeKitchen()
        {
            var nm = NewMesh();
            var src = new NavigationMeshSourceGeometryData3D();
            Floor(src, 0f, 0f, KitchenLayout.Width, KitchenLayout.Depth);
            Floor(src, Garden.Outer.Position.X, Garden.Outer.Position.Y, 0.05f, Garden.Outer.End.Y);
            foreach (var c in KitchenLayout.Counters) Block(src, c.Area.MinX, c.Area.MinY, c.Area.MaxX, c.Area.MaxY);
            // the west wall, with its door
            Block(src, -0.3f, -0.3f, 0f, Kitchen.DoorZ0, 1.2f);
            Block(src, -0.3f, Kitchen.DoorZ1, 0f, KitchenLayout.Depth, 1.2f);
            NavigationServer3D.BakeFromSourceGeometryData(nm, src);
            return nm;
        }

        /// <summary>A walkable route between two points on one of the navmeshes (straight line until the map is ready).</summary>
        public Vector3[] Path(Vector3 from, Vector3 to, uint layer)
        {
            if (NavigationServer3D.MapGetIterationId(_map) > 0)
            {
                var p = NavigationServer3D.MapGetPath(_map, from, to, true, layer);
                if (p.Length > 0) return p.Skip(1).Append(to).ToArray();
            }
            return new[] { to };
        }

        /// <summary>New mission: hatch customers back at the hatch, waiting.</summary>
        public void ResetHatch()
        {
            for (int i = 0; i < 2; i++)
            {
                var d = _diners[i];
                if (d.Seat >= 0) _seatTaken[d.Seat] = false;
                d.Seat = -1;
                d.State = 2;
                d.Wait = 0;
                d.C.Visible = true;
                d.C.Stand(HatchSpot(i), 0f);
            }
        }

        /// <summary>For screenshots: every diner already seated and eating.</summary>
        public void Stage()
        {
            foreach (var d in _diners)
            {
                if (d.HatchCustomer || d.Seat >= 0) continue;
                int s = FreeSeat();
                if (s < 0) break;
                d.Seat = s; _seatTaken[s] = true;
                d.C.Visible = true;
                d.C.Sit(_seats[s], SeatYaw(s));
                d.State = 2; d.Wait = 60f;
                d.C.Bubble.Text = "nom nom";
            }
        }

        private int FreeSeat()
        {
            var free = Enumerable.Range(0, _seats.Length).Where(i => !_seatTaken[i]).ToList();
            return free.Count == 0 ? -1 : free[_rng.Next(free.Count)];
        }

        private float SeatYaw(int seat)
        {
            var table = Dressing.Tables[seat / 2];
            return Customer.YawTo(table - _seats[seat]);
        }

        public override void _Process(double delta)
        {
            float dt = (float)delta;
            _t += dt;
            if (_t < 0.3f) return; // let the navigation map sync once
            foreach (var d in _diners)
            {
                var c = d.C;
                if (d.HatchCustomer)
                {
                    // served: wander off to a seat with the soup, eat, then come back for the next order
                    if (d.State == 2 && d.Seat < 0 && c.Happy && !c.Walking)
                    {
                        int s = FreeSeat();
                        if (s < 0) continue;
                        d.Seat = s; _seatTaken[s] = true;
                        var seat = _seats[s];
                        c.Walk(Path(c.Position, seat, PatioLayer), () => { c.Sit(seat, SeatYaw(s)); d.Wait = 9f; d.State = 4; c.Bubble.Text = "nom nom"; });
                        d.State = 1;
                    }
                    else if (d.State == 4 && (d.Wait -= dt) <= 0)
                    {
                        _seatTaken[d.Seat] = false; d.Seat = -1;
                        c.Bubble.Text = "";
                        int idx = _diners.IndexOf(d);
                        var spot = HatchSpot(idx);
                        c.Walk(Path(c.Position, spot, PatioLayer), () => { c.Face(0f); d.State = 2; });
                        d.State = 1;
                    }
                    continue;
                }
                switch (d.State)
                {
                    case 0: // away: wait, then come in and sit down
                        if ((d.Wait -= dt) > 0) break;
                        int s = FreeSeat();
                        if (s < 0) { d.Wait = 3f; break; }
                        d.Seat = s; _seatTaken[s] = true;
                        c.Stand(Dressing.Entrance, Mathf.Pi / 2);
                        c.Visible = true;
                        var seat = _seats[s];
                        c.Walk(Path(Dressing.Entrance, seat, PatioLayer), () => { c.Sit(seat, SeatYaw(s)); d.Wait = 12f + (float)_rng.NextDouble() * 10f; d.State = 2; });
                        d.State = 1;
                        break;
                    case 2: // eating
                        if ((d.Wait -= dt) > 0) break;
                        _seatTaken[d.Seat] = false; d.Seat = -1;
                        c.Walk(Path(c.Position, Dressing.Entrance, PatioLayer), () => { c.Visible = false; d.State = 0; d.Wait = 3f + (float)_rng.NextDouble() * 8f; });
                        d.State = 3;
                        break;
                }
            }
        }
    }
}
