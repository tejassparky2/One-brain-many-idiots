using System;
using System.Collections.Generic;
using Godot;
using OneBrain.Core;
using OneBrain.Game.Sim;
using OneBrain.Godot.Body;
using ChannelDrive = OneBrain.Godot.Body.ChannelDrive;

namespace OneBrain.Godot.World
{
    /// <summary>
    /// Kitchen Catastrophe's task logic on top of real 3D physics. It reads what the rigid bodies are
    /// doing (where the bowl rests, which hand holds the knife, how the pot is tilted) and reports
    /// task steps and physical incidents to the rules core through <see cref="IMatchBridge"/> -
    /// the same contract the 2D server world uses, so match rules, evidence and voting are unchanged.
    /// Runs at the rules tick rate (50 Hz).
    /// </summary>
    public sealed class KitchenRules
    {
        public const int ChopsNeeded = KitchenWorld.ChopsNeeded;
        public const float StirRadiansNeeded = KitchenWorld.StirRadiansNeeded;
        public const float WipeDistanceNeeded = KitchenWorld.WipeDistanceNeeded;
        private const float H = Kitchen.H;

        private readonly Kitchen _k;
        private readonly ActiveRagdoll _body;
        private readonly IMatchBridge _bridge;
        private readonly DeterministicRandom _rng;
        private readonly bool[] _prevAction = new bool[BodyChannels.Count];
        private readonly Dictionary<Prop, PropState> _state = new Dictionary<Prop, PropState>();

        public readonly List<WorldEvent> Events = new List<WorldEvent>();
        public readonly int Recipe;
        public readonly int CorrectCustomer;
        public int Dial = 1;
        public float DialHold;
        public int ChopCount;
        public float StirAccum;
        public float WipeDone;
        public bool PotVeg, SoupReady;
        public float Time { get; private set; }
        private float? _lastStirAngle;

        // chaos director
        public ChaosKind Chaos = ChaosKind.None;
        public bool ChaosWarning;
        public float ChaosTimer;
        public float NextChaosAt;
        public Vector3 ChaosPos;
        public bool ChaosEnabled = true;
        public bool Dark => Chaos == ChaosKind.Lights && !ChaosWarning;
        public readonly List<Puddle3> Puddles = new List<Puddle3>();
        public Cart Cart;

        private sealed class PropState
        {
            public BodyChannel? LastChannel;
            public float Hidden;   // respawn countdown while > 0
            public bool OnFloor;
            public float Wobble;
            public float TiltTime;
        }

        public sealed class Puddle3 { public Vector3 Pos; public float Radius, TimeLeft; public Node3D Node; }

        public KitchenRules(Kitchen kitchen, ActiveRagdoll body, IMatchBridge bridge, ulong seed)
        {
            _k = kitchen;
            _body = body;
            _bridge = bridge;
            _rng = new DeterministicRandom(seed);
            Recipe = 1 + _rng.NextInt(5);
            CorrectCustomer = _rng.NextInt(2);
            NextChaosAt = 45f + (float)_rng.NextDouble() * 20f;
            foreach (var p in _k.Props.Values) _state[p] = new PropState();
            _body.Released += OnReleased;
            _body.Grabbed += OnGrabbed;
            _body.FellOver += OnFell;
        }

        /// <summary>Unhooks body events (a fresh rules object is made when the real mission starts).</summary>
        public void Dispose()
        {
            _body.Released -= OnReleased;
            _body.Grabbed -= OnGrabbed;
            _body.FellOver -= OnFell;
            foreach (var p in Puddles) p.Node?.QueueFree();
            Puddles.Clear();
            Cart?.QueueFree();
            Cart = null;
        }

        public Prop Obj(PropKind k) => _k.Props[k];
        private static Vec2 V2(Vector3 v) => new Vec2(v.X, v.Z);
        private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
        private static float Flat(Vector3 a, Vec2 b) => new Vector2(a.X - b.X, a.Z - b.Y).Length();
        private static BodyChannel ArmChannel(int i) => i == 0 ? BodyChannel.LeftArm : BodyChannel.RightArm;

        private void Emit(WorldEventKind kind, Vector3 pos, BodyChannel? ch = null, string text = null)
            => Events.Add(new WorldEvent { Kind = kind, Pos = V2(pos), Channel = ch, Text = text });

        private bool TaskActive(string id, int step)
        {
            var s = _bridge.TaskState(id);
            return (s == TaskState.Available || s == TaskState.InProgress) && _bridge.TaskSteps(id) == step;
        }

        private void Step(string id, int step, Vector3 pos)
        {
            if (_bridge.ReportStep(id, step)) Emit(WorldEventKind.TaskStep, pos, null, id + ":" + step);
        }

        private void Report(PhysicalEventKind kind, BodyChannel? ch, string tag)
            => _bridge.ReportEvent(new PhysicalEvent { Kind = kind, Channel = ch, ObjectId = tag, ObjectTag = tag });

        public bool Available(Prop p) => p.Visible && _state[p].Hidden <= 0;

        /// <summary>Resting on a counter top (not held, nearly still).</summary>
        private bool OnCounter(Prop p) => Available(p) && !p.Held && p.GlobalPosition.Y > H - 0.05f && p.LinearVelocity.Length() < 0.5f;

        private float Tilt(Prop p) => Mathf.Acos(Mathf.Clamp(p.GlobalBasis.Y.Dot(Vector3.Up), -1f, 1f));

        public bool HeadLooksAt(Vec2 target)
        {
            var h = _body.Head.GlobalPosition;
            float dx = target.X - h.X, dz = target.Y - h.Z;
            if (Mathf.Sqrt(dx * dx + dz * dz) > 8f) return false;
            return Mathf.Abs(Mathf.AngleDifference(_body.LookYaw, Mathf.Atan2(dz, dx))) < 0.55f;
        }

        // ============================================================ body hooks

        private void OnGrabbed(int hand, Prop p)
        {
            _state[p].LastChannel = ArmChannel(hand);
            Emit(WorldEventKind.Grab, p.GlobalPosition, ArmChannel(hand), p.Tag);
        }

        private void OnReleased(int hand, Prop p)
        {
            _state[p].LastChannel = ArmChannel(hand);
        }

        private void OnFell(BodyChannel? culprit)
        {
            Report(PhysicalEventKind.CharacterFell, culprit, "character");
            Emit(WorldEventKind.Fall, _body.PelvisPos, culprit);
        }

        // ============================================================ main step

        public void Step(float dt, ChannelDrive[] drives)
        {
            Time += dt;
            if (ChaosEnabled) UpdateChaos(dt);
            UpdatePuddles(dt);
            UpdateProps(dt);

            for (int i = 0; i < 2; i++)
            {
                var ch = ArmChannel(i);
                var d = drives[(int)ch];
                bool act = d.Human && d.Input.Action;
                if (act && !_prevAction[(int)ch]) HandAction(i);
                _prevAction[(int)ch] = act;
            }
            Stations(dt);
            UpdateBadges();
        }

        private void UpdateProps(float dt)
        {
            foreach (var kv in _state)
            {
                var p = kv.Key;
                var s = kv.Value;
                if (s.Hidden > 0)
                {
                    s.Hidden -= dt;
                    if (s.Hidden <= 0) RespawnProp(p);
                    continue;
                }
                if (_k.Garden != null && _k.Garden.IsBuried(p)) continue; // still in the ground
                var pos = p.GlobalPosition;
                // fell out of the room (thrown over the hatch or the garden wall): bring it home
                bool outside = pos.Y < -2f || pos.X > KitchenLayout.Width + 1 || pos.Z < -1 || pos.Z > KitchenLayout.Depth + 3f
                    || (pos.X < -1 && !Garden.InGarden(pos));
                if (outside) { HideFor(p, 1.5f); continue; }

                if (p.IsVegetable && TryAbsorb(p)) continue;

                bool floor = pos.Y < 0.35f && !p.Held;
                if (floor && !s.OnFloor)
                {
                    float impact = p.LinearVelocity.Length();
                    Report(PhysicalEventKind.ObjectReleased, s.LastChannel, p.Tag);
                    Emit(WorldEventKind.Drop, pos, s.LastChannel, p.Tag);
                    if (p.Kind == PropKind.Pot && (PotVeg || SoupReady)) { SpillPot(p, s.LastChannel); continue; }
                    if (p.Kind == PropKind.SoupBowl && impact > 1.5f) { Break(p, s.LastChannel); continue; }
                    if (p.Kind == PropKind.SoupBowl && p.Full) { SpillContents(p, s.LastChannel); }
                }
                s.OnFloor = floor;

                // tipping spills
                float tilt = Tilt(p);
                s.TiltTime = tilt > 1.15f ? s.TiltTime + dt : 0f;
                bool tipped = tilt > 2.0f || s.TiltTime > 0.25f; // a brief bump does not spill; tipping over does
                if (p.Kind == PropKind.SoupBowl && p.Full && tipped) SpillContents(p, s.LastChannel);
                if (p.Kind == PropKind.Pot && (PotVeg || SoupReady))
                {
                    if (tipped || (p.Held && Flat(pos, KitchenLayout.Stove) > 0.95f))
                    {
                        _body.ReleaseProp(p);
                        SpillPot(p, s.LastChannel);
                        continue;
                    }
                }
                // a full bowl wobbles while carried quickly
                if (p.Kind == PropKind.SoupBowl && p.Full && p.Held)
                {
                    var v = _body.Pelvis.LinearVelocity; v.Y = 0;
                    s.Wobble += dt * Mathf.Max(0, v.Length() - 1.1f) * (p.HandCount >= 2 ? 0.25f : 0.9f);
                    if (s.Wobble >= 1f) { s.Wobble = 0; SpillContents(p, s.LastChannel); }
                }
                else s.Wobble = Mathf.Max(0, s.Wobble - dt * 0.5f);

                if (p.Kind == PropKind.SoupBowl && p.Full && TaskActive("serve_customer", 1) && KitchenLayout.HatchArea.DistanceTo(V2(pos)) < 1.3f)
                    Step("serve_customer", 1, pos);

                if (OnCounter(p)) OnCounterRest(p, s);

                // the burner gently pulls a pot that sits on it back to the middle (stirring shoves it)
                if (p.Kind == PropKind.Pot && !p.Held && Flat(pos, KitchenLayout.Stove) < 0.5f && pos.Y > H - 0.05f && pos.Y < H + 0.4f)
                {
                    var c = Kitchen.P(KitchenLayout.Stove, pos.Y);
                    var v = p.LinearVelocity; v.Y = 0;
                    p.ApplyCentralForce(((c - pos) * 60f - v * 8f) * p.Mass);
                }
            }
        }

        private void HideFor(Prop p, float seconds)
        {
            _body.ReleaseProp(p);
            _state[p].Hidden = seconds;
            p.Visible = false;
            p.Freeze = true;
            p.CollisionLayer = 0;
            p.GlobalPosition = p.Home + new Vector3(0, -5f, 0);
        }

        private void RespawnProp(Prop p)
        {
            _k.Respawn(p);
            var s = _state[p];
            s.OnFloor = false;
            s.Wobble = 0;
            if (p.Kind == PropKind.Pot)
            {
                bool cookDone = _bridge.TaskState("cook_soup") == TaskState.Completed;
                SoupReady = cookDone;
                PotVeg = cookDone || _bridge.TaskSteps("cook_soup") >= 1;
                StirAccum = 0;
                _lastStirAngle = null;
                SyncPot();
            }
            if (p.Kind == PropKind.SoupBowl) { p.Full = false; p.Refresh(); }
            if (p.Kind == PropKind.PrepBowl) p.Refresh();
        }

        private void SyncPot()
        {
            var pot = Obj(PropKind.Pot);
            pot.Contents = PotVeg && !SoupReady ? 3 : 0;
            pot.Full = SoupReady;
            pot.Refresh();
        }

        // ============================================================ hand actions (Action button on an arm)

        private void HandAction(int i)
        {
            var ch = ArmChannel(i);
            var hand = _body.Hand[i].GlobalPosition;
            var held = _body.Grip[i].Prop;
            var pot = Obj(PropKind.Pot);
            bool potOnStove = PotOnStove();

            // an empty hand over the garden bed digs
            if (held == null && _k.Garden != null && Garden.InBed(hand))
            {
                var freed = _k.Garden.Dig(hand, out bool dug);
                if (dug) Emit(WorldEventKind.Dig, hand, ch);
                if (freed != null)
                {
                    var fs = _state[freed];
                    fs.OnFloor = true; // landing in the bed is not a "drop"
                    fs.LastChannel = ch;
                    Emit(WorldEventKind.Unearth, freed.GlobalPosition, ch, freed.Tag);
                }
                if (dug || freed != null) return;
            }

            if (held != null && held.Kind == PropKind.Knife && Flat(hand, KitchenLayout.ChoppingBoard) < 0.6f)
            {
                var bowl = Obj(PropKind.PrepBowl);
                bool steady = Steadying(1 - i);
                if (TaskActive("chop_vegetables", 2) && BowlOnBoard() && steady)
                {
                    ChopCount++;
                    Emit(WorldEventKind.Chop, Kitchen.P(KitchenLayout.ChoppingBoard, H), ch);
                    if (ChopCount >= ChopsNeeded)
                    {
                        bowl.Chopped = true;
                        bowl.Refresh();
                        Step("chop_vegetables", 2, bowl.GlobalPosition);
                    }
                }
                else Emit(WorldEventKind.ChopSlip, Kitchen.P(KitchenLayout.ChoppingBoard, H), ch, steady ? "nothing to chop" : "hold it steady");
                return;
            }
            if (held != null && held.Kind == PropKind.PrepBowl && potOnStove && Flat(held.GlobalPosition, pot.GlobalPosition) < 0.8f)
            {
                TipIntoPot(held, ch);
                return;
            }
            if (held != null && held.Kind == PropKind.Ladle && potOnStove && Flat(hand, pot.GlobalPosition) < 0.7f)
            {
                if (SoupReady)
                {
                    var bowl = Obj(PropKind.SoupBowl);
                    if (TaskActive("serve_customer", 0) && Available(bowl) && !bowl.Full && Flat(bowl.GlobalPosition, pot.GlobalPosition) < 1.0f)
                    {
                        bowl.Full = true;
                        bowl.Refresh();
                        Emit(WorldEventKind.Ladle, bowl.GlobalPosition, ch);
                        Step("serve_customer", 0, bowl.GlobalPosition);
                    }
                    else Emit(WorldEventKind.Ladle, pot.GlobalPosition, ch, "need an empty bowl next to the pot");
                }
                else if (PotVeg && TaskActive("cook_soup", 2))
                {
                    StirAccum += Mathf.Pi / 2f; // tapping also stirs (accessibility)
                    Emit(WorldEventKind.Stir, pot.GlobalPosition, ch);
                }
                return;
            }
            if (held == null && NearDial(hand))
            {
                Dial = Dial % 5 + 1;
                DialHold = 0;
                Emit(WorldEventKind.Dial, _k.DialKnob.GlobalPosition, ch, Dial.ToString());
                return;
            }
            bool nearStation = Flat(hand, KitchenLayout.Stove) < 1.1f || Flat(hand, KitchenLayout.ChoppingBoard) < 0.9f || NearDial(hand);
            if (held != null && !nearStation)
            {
                // anything else: throw it where the body faces
                var dir = (_body.Forward * 3.2f + Vector3.Up * 1.6f) * held.Mass;
                _body.Release(i, dir);
                Emit(WorldEventKind.Throw, hand, ch, held.Tag);
            }
        }

        /// <summary>The dial sits on the counter front: reaching over that edge counts.</summary>
        private bool NearDial(Vector3 hand) => Flat(hand, _k.DialKnob.GlobalPosition) < 0.42f && hand.Y < Kitchen.H + 0.7f;

        private void TipIntoPot(Prop bowl, BodyChannel? ch)
        {
            if (TaskActive("cook_soup", 0) && bowl.Chopped && bowl.Contents >= 3)
            {
                bowl.Contents = 0;
                bowl.Chopped = false;
                bowl.Refresh();
                PotVeg = true;
                SyncPot();
                Emit(WorldEventKind.Tip, Obj(PropKind.Pot).GlobalPosition, ch);
                Step("cook_soup", 0, Obj(PropKind.Pot).GlobalPosition);
            }
        }

        // ============================================================ continuous station checks

        private bool PotOnStove()
        {
            var pot = Obj(PropKind.Pot);
            return Available(pot) && !pot.Held && Flat(pot.GlobalPosition, KitchenLayout.Stove) < 0.42f && pot.GlobalPosition.Y > H - 0.05f;
        }

        public bool BowlOnBoard()
        {
            var bowl = Obj(PropKind.PrepBowl);
            var p = bowl.GlobalPosition;
            return Available(bowl) && Flat(p, KitchenLayout.ChoppingBoard) < 0.45f && p.Y > H - 0.02f && p.Y < H + 0.3f;
        }

        /// <summary>Hand i holds the prep bowl down on the board.</summary>
        public bool Steadying(int i) => _body.Grip[i].Prop is Prop p && p.Kind == PropKind.PrepBowl && BowlOnBoard();

        private void Stations(float dt)
        {
            var bowl = Obj(PropKind.PrepBowl);
            var pot = Obj(PropKind.Pot);

            if (TaskActive("chop_vegetables", 0) && bowl.Contents >= 3 && BowlOnBoard())
                Step("chop_vegetables", 0, bowl.GlobalPosition);
            if (TaskActive("chop_vegetables", 1) && BowlOnBoard() && (Steadying(0) || Steadying(1)))
                Step("chop_vegetables", 1, bowl.GlobalPosition);

            // tipping the held prep bowl over the pot also pours it in
            if (bowl.Held && Tilt(bowl) > 1.2f && PotOnStove() && Flat(bowl.GlobalPosition, pot.GlobalPosition) < 0.5f)
                TipIntoPot(bowl, _state[bowl].LastChannel);

            bool potOnStove = PotOnStove();
            if (TaskActive("cook_soup", 1) && potOnStove && PotVeg)
            {
                if (Dial == Recipe) { DialHold += dt; if (DialHold >= 1.2f) Step("cook_soup", 1, _k.DialKnob.GlobalPosition); }
                else DialHold = 0;
            }

            if (TaskActive("cook_soup", 2) && potOnStove && PotVeg)
            {
                int stirHand = -1;
                for (int i = 0; i < 2; i++)
                    if (_body.Grip[i].Prop is Prop l && l.Kind == PropKind.Ladle && Flat(_body.Hand[i].GlobalPosition, pot.GlobalPosition) < 0.7f) stirHand = i;
                if (stirHand >= 0)
                {
                    var hp = _body.Hand[stirHand].GlobalPosition - pot.GlobalPosition;
                    float ang = Mathf.Atan2(hp.Z, hp.X);
                    if (_lastStirAngle.HasValue)
                    {
                        float delta = Mathf.Abs(Mathf.AngleDifference(_lastStirAngle.Value, ang));
                        if (delta < 1.0f) StirAccum += delta;
                    }
                    _lastStirAngle = ang;
                }
                else _lastStirAngle = null;
                if (StirAccum >= StirRadiansNeeded)
                {
                    SoupReady = true;
                    SyncPot();
                    Emit(WorldEventKind.Stir, pot.GlobalPosition, null, "ready");
                    Step("cook_soup", 2, pot.GlobalPosition);
                }
            }

            for (int i = 0; i < 2; i++)
            {
                if (!(_body.Grip[i].Prop is Prop sp) || sp.Kind != PropKind.Sponge) continue;
                if (TaskActive("clean_station", 0)) Step("clean_station", 0, sp.GlobalPosition);
                if (TaskActive("clean_station", 1) && Flat(_body.Hand[i].GlobalPosition, KitchenLayout.GreaseSpot) < 0.75f && _body.Hand[i].GlobalPosition.Y < H + 0.4f)
                {
                    var v = _body.Hand[i].LinearVelocity; v.Y = 0;
                    WipeDone += Mathf.Min(v.Length(), 4f) * dt;
                    if (WipeDone >= WipeDistanceNeeded) Step("clean_station", 1, Kitchen.P(KitchenLayout.GreaseSpot, H));
                }
            }
        }

        private void OnCounterRest(Prop p, PropState s)
        {
            var pos = p.GlobalPosition;
            if (p.Kind == PropKind.Sponge && Flat(pos, KitchenLayout.SinkBasin) < 0.6f && TaskActive("clean_station", 2))
                Step("clean_station", 2, pos);

            if (p.Kind == PropKind.SoupBowl && p.Full && KitchenLayout.HatchArea.Contains(V2(pos)))
            {
                var right = CorrectCustomer == 0 ? KitchenLayout.CustomerA : KitchenLayout.CustomerB;
                var wrong = CorrectCustomer == 0 ? KitchenLayout.CustomerB : KitchenLayout.CustomerA;
                if (Flat(pos, right) < 0.7f && TaskActive("serve_customer", 2))
                {
                    Emit(WorldEventKind.Delivered, pos, s.LastChannel);
                    Step("serve_customer", 2, pos);
                    _k.Customers[CorrectCustomer].Cheer();
                    p.Full = false;
                    p.Refresh();
                    HideFor(p, 2.5f);
                }
                else if (Flat(pos, wrong) < 0.7f)
                {
                    Report(PhysicalEventKind.WrongDelivery, s.LastChannel, "soup_bowl");
                    Emit(WorldEventKind.WrongDelivery, pos, s.LastChannel);
                    if (_bridge.TaskState("serve_customer") == TaskState.InProgress) _bridge.ReportSetback("serve_customer");
                    _k.Customers[1 - CorrectCustomer].Complain();
                    p.Full = false;
                    p.Refresh();
                    HideFor(p, 2f);
                }
            }
        }

        private bool TryAbsorb(Prop ing)
        {
            var bowl = Obj(PropKind.PrepBowl);
            if (!Available(bowl) || !Available(ing) || bowl.Chopped) return false;
            var d = ing.GlobalPosition - bowl.GlobalPosition;
            if (new Vector2(d.X, d.Z).Length() > 0.24f || d.Y < -0.08f || d.Y > 0.4f) return false;
            int step = bowl.Contents;
            if (!TaskActive("gather_ingredients", step)) return false;
            bowl.Contents++;
            bowl.Refresh();
            var ch = _state[ing].LastChannel;
            HideFor(ing, float.MaxValue); // gone into the bowl; brought back only if the task is set back
            Emit(WorldEventKind.Absorb, bowl.GlobalPosition, ch, ing.Tag);
            Step("gather_ingredients", step, bowl.GlobalPosition);
            return true;
        }

        // ============================================================ breaking and spilling

        private void Break(Prop o, BodyChannel? ch)
        {
            Report(PhysicalEventKind.ObjectBroken, ch, o.Tag);
            Emit(WorldEventKind.Break, o.GlobalPosition, ch, o.Tag);
            if (o.Kind == PropKind.SoupBowl)
            {
                if (o.Full) AddPuddle(o.GlobalPosition, 0.6f);
                if (_bridge.TaskState("serve_customer") == TaskState.InProgress) _bridge.ReportSetback("serve_customer");
            }
            o.Full = false;
            o.Refresh();
            HideFor(o, 3f);
        }

        private void SpillContents(Prop o, BodyChannel? ch)
        {
            if (o.Kind == PropKind.SoupBowl && o.Full)
            {
                o.Full = false;
                o.Refresh();
                AddPuddle(o.GlobalPosition, 0.55f);
                Report(PhysicalEventKind.ObjectSpilled, ch, "soup_bowl");
                Emit(WorldEventKind.Spill, o.GlobalPosition, ch, "soup_bowl");
                if (_bridge.TaskState("serve_customer") == TaskState.InProgress) _bridge.ReportSetback("serve_customer");
            }
        }

        private void SpillPot(Prop pot, BodyChannel? ch)
        {
            AddPuddle(pot.GlobalPosition, 0.75f);
            Report(PhysicalEventKind.ObjectSpilled, ch, "soup_pot");
            Emit(WorldEventKind.Spill, pot.GlobalPosition, ch, "soup_pot");
            var cook = _bridge.TaskState("cook_soup");
            if (cook == TaskState.InProgress) _bridge.ReportSetback("cook_soup");
            PotVeg = false;
            SoupReady = false;
            SyncPot();
            HideFor(pot, cook == TaskState.Completed ? 4f : 5f);
        }

        private void AddPuddle(Vector3 p, float r)
        {
            var pos = new Vector3(Mathf.Clamp(p.X, 0.1f, KitchenLayout.Width - 0.1f), 0.012f, Mathf.Clamp(p.Z, 0.1f, KitchenLayout.Depth - 0.1f));
            var node = new Node3D { Position = pos };
            _k.AddChild(node);
            var mat = new StandardMaterial3D
            {
                AlbedoTexture = Tex.Splat("e0602a"), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                Roughness = 0.05f, Metallic = 0.1f, DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Toon,
            };
            Look.Mesh(node, new PlaneMesh { Size = new Vector2(r * 2.4f, r * 2.4f) }, mat, Vector3.Zero, rot: new Vector3(0, p.X * 3f, 0), shadow: false);
            Puddles.Add(new Puddle3 { Pos = pos, Radius = r, TimeLeft = 20f, Node = node });
        }

        private void UpdatePuddles(float dt)
        {
            var feet = _body.PelvisPos;
            var v = _body.Pelvis.LinearVelocity; v.Y = 0;
            for (int i = Puddles.Count - 1; i >= 0; i--)
            {
                var p = Puddles[i];
                p.TimeLeft -= dt;
                if (p.Node != null) p.Node.Scale = Vector3.One * Mathf.Clamp(p.TimeLeft / 3f, 0f, 1f);
                if (p.TimeLeft <= 0) { p.Node?.QueueFree(); Puddles.RemoveAt(i); continue; }
                // slippery: moving fast through soup drains balance (blame the legs that walked in)
                if (!_body.Fallen && Flat(feet, p.Pos) < p.Radius && v.Length() > 0.7f)
                    _body.Knock(0.45f * dt * v.Length(), BodyChannel.LeftLeg);
            }
        }

        // ============================================================ chaos director

        private void UpdateChaos(float dt)
        {
            if (Chaos == ChaosKind.None)
            {
                if (Time < NextChaosAt) return;
                Chaos = (ChaosKind)(1 + _rng.NextInt(3));
                ChaosWarning = true;
                ChaosTimer = Chaos == ChaosKind.Lights ? 1.5f : 2.5f;
                switch (Chaos)
                {
                    case ChaosKind.Cart:
                        int dir = _rng.NextInt(2) == 0 ? 1 : -1;
                        ChaosPos = new Vector3(dir > 0 ? -0.8f : KitchenLayout.Width + 0.8f, 0, _rng.NextInt(2) == 0 ? 2.2f : 5.9f);
                        Cart = new Cart { Direction = dir };
                        _k.AddChild(Cart);
                        Cart.Build(ChaosPos);
                        Emit(WorldEventKind.CartWarning, ChaosPos);
                        break;
                    case ChaosKind.Lights:
                        Emit(WorldEventKind.LightsOut, _body.PelvisPos);
                        break;
                    case ChaosKind.Slick:
                        ChaosPos = new Vector3(1.5f + (float)_rng.NextDouble() * 9f, 0, 1.6f + (float)_rng.NextDouble() * 5f);
                        if (KitchenLayout.CounterAt(V2(ChaosPos), 0.9f) != null) ChaosPos = new Vector3(3.2f, 0, 5.8f);
                        Emit(WorldEventKind.SlickWarning, ChaosPos);
                        break;
                }
                return;
            }

            ChaosTimer -= dt;
            if (ChaosWarning)
            {
                if (ChaosTimer > 0) return;
                ChaosWarning = false;
                ChaosTimer = Chaos == ChaosKind.Lights ? 7f : Chaos == ChaosKind.Slick ? 0f : 10f;
                if (Chaos == ChaosKind.Slick) AddPuddle(ChaosPos, 0.95f);
                if (Chaos == ChaosKind.Cart) Cart.Go = true;
            }

            if (Chaos == ChaosKind.Cart)
            {
                if (Cart != null && !Cart.HitBody && !_body.Fallen && Flat(Cart.GlobalPosition, _body.PelvisPos) < 0.85f)
                {
                    Cart.HitBody = true;
                    _body.Knock(0.6f);
                    _body.Pelvis.ApplyCentralImpulse(new Vector3(Cart.Direction * 60f, 20f, 0));
                    Emit(WorldEventKind.CartHit, _body.PelvisPos);
                }
                if (Cart == null || Cart.GlobalPosition.X < -1.6f || Cart.GlobalPosition.X > KitchenLayout.Width + 1.6f) EndChaos();
            }
            else if (ChaosTimer <= 0)
            {
                if (Chaos == ChaosKind.Lights) Emit(WorldEventKind.LightsOn, _body.PelvisPos);
                EndChaos();
            }
        }

        private void EndChaos()
        {
            Chaos = ChaosKind.None;
            ChaosWarning = false;
            Cart?.QueueFree();
            Cart = null;
            NextChaosAt = Time + 40f + (float)_rng.NextDouble() * 25f;
        }

        // ============================================================ where the job is (for crew bots walking the legs)

        private bool Open(string id) { var s = _bridge.TaskState(id); return s == TaskState.Available || s == TaskState.InProgress; }

        /// <summary>
        /// Where the body should stand for the next unfinished job, as a crew bot sees it from public
        /// information (it does not know the recipe or which customer is right). Null: stay put.
        /// </summary>
        public Vector3? WalkGoal()
        {
            Vector3 Stand(Vec2 station, float dz = 1.05f) => new Vector3(station.X, 0, station.Y + dz);
            bool holding(PropKind k) => _body.Grip[0].Prop?.Kind == k || _body.Grip[1].Prop?.Kind == k;
            if (Open("gather_ingredients"))
            {
                foreach (var k in new[] { PropKind.Carrot, PropKind.Tomato, PropKind.Onion })
                    if (holding(k)) return Stand(V2(Obj(PropKind.PrepBowl).GlobalPosition));
                foreach (var k in new[] { PropKind.Carrot, PropKind.Tomato, PropKind.Onion })
                {
                    var p = Obj(k);
                    if (!Available(p)) continue;
                    var at = p.GlobalPosition;
                    if (_k.Garden != null && (_k.Garden.IsBuried(p) || Garden.InGarden(at))) return new Vector3(at.X + 0.6f, 0, at.Z);
                }
            }
            if (Open("chop_vegetables")) return Stand(KitchenLayout.ChoppingBoard);
            if (Open("cook_soup")) return Stand(KitchenLayout.Stove);
            if (Open("serve_customer"))
            {
                var bowl = Obj(PropKind.SoupBowl);
                if (bowl.Full && bowl.Held) return new Vector3((KitchenLayout.CustomerA.X + KitchenLayout.CustomerB.X) / 2, 0, KitchenLayout.HatchArea.MinY - 0.75f);
                return Stand(KitchenLayout.Stove);
            }
            if (Open("clean_station"))
            {
                bool sponge = holding(PropKind.Sponge);
                if (!sponge) return new Vector3(KitchenLayout.SpongeHome.X, 0, KitchenLayout.SpongeHome.Y - 0.85f);
                if (WipeDone < WipeDistanceNeeded) return new Vector3(KitchenLayout.GreaseSpot.X, 0, KitchenLayout.GreaseSpot.Y + 1.15f);
                return new Vector3(KitchenLayout.SinkBasin.X, 0, KitchenLayout.SinkBasin.Y - 0.85f);
            }
            return null;
        }

        // ============================================================ in-world progress badges

        private void UpdateBadges()
        {
            _k.ChopBadge.Text = TaskActive("chop_vegetables", 2) ? "CHOP " + ChopCount + "/" + ChopsNeeded : "";
            _k.StirBadge.Text = TaskActive("cook_soup", 2) && PotVeg ? "STIR " + Mathf.RoundToInt(100 * Mathf.Min(1f, StirAccum / StirRadiansNeeded)) + "%" : "";
            _k.DialBadge.Text = TaskActive("cook_soup", 1) ? "DIAL " + Dial : "";
            _k.WipeBadge.Text = TaskActive("clean_station", 1) ? "WIPE " + Mathf.RoundToInt(100 * Mathf.Min(1f, WipeDone / WipeDistanceNeeded)) + "%" : "";
            _k.DialKnob.Rotation = new Vector3(0, 0, Mathf.LerpAngle(_k.DialKnob.Rotation.Z, -(Dial - 1) * Mathf.Tau / 5f, 0.25f));
            bool cleaned = _bridge.TaskState("clean_station") == TaskState.Completed || WipeDone >= WipeDistanceNeeded;
            float g = cleaned ? 0f : 1f - 0.8f * Mathf.Min(1f, WipeDone / WipeDistanceNeeded);
            _k.Grease.Scale = Vector3.One * Mathf.Max(0.01f, g);
            _k.Grease.Visible = g > 0.02f;
            float heat = PotOnStove() && PotVeg ? 1f : 0.25f;
            _k.Flames.Scale = new Vector3(1, heat * (0.8f + 0.2f * Mathf.Sin(Time * 20f)), 1);
            _k.StoveGlow.LightEnergy = heat * 1.4f;
            if (heat > 0.9f) FX.Vfx.Resume(_k.StoveFire); else FX.Vfx.Stop(_k.StoveFire);
        }

        /// <summary>The kitchen shows the recipe on the card only to whoever is allowed to read it.</summary>
        public void ShowRecipe(bool visible)
        {
            _k.RecipeLabel.Text = visible ? "RECIPE\nDIAL " + Recipe + "\nfor " + (CorrectCustomer == 0 ? "A" : "B") : "RECIPE\n(Head reads)";
        }

        /// <summary>Gathered vegetables come back if the gather task loses progress (setbacks hide nothing here).</summary>
        public void RestoreVegetables()
        {
            foreach (var p in _k.Props.Values)
                if (p.IsVegetable && _state[p].Hidden > 1e6f) _state[p].Hidden = 0.01f;
        }
    }

    /// <summary>The runaway trolley: a kinematic body that physically sweeps through the kitchen.</summary>
    public partial class Cart : AnimatableBody3D
    {
        public int Direction = 1;
        public bool Go;
        public bool HitBody;

        public void Build(Vector3 pos)
        {
            Position = pos;
            SyncToPhysics = true;
            CollisionLayer = PhysicsLayers.World;
            CollisionMask = PhysicsLayers.Body | PhysicsLayers.Props;
            AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1.0f, 0.9f, 0.6f) }, Position = new Vector3(0, 0.55f, 0) });
            var steel = Look.Toon("#c9d1d6", 0.3f, true, 0.7f);
            Look.Mesh(this, Look.Box(1.0f, 0.06f, 0.6f), steel, new Vector3(0, 0.9f, 0));
            Look.Mesh(this, Look.Box(1.0f, 0.06f, 0.6f), steel, new Vector3(0, 0.45f, 0));
            foreach (var x in new[] { -0.46f, 0.46f }) foreach (var z in new[] { -0.26f, 0.26f })
                {
                    Look.Mesh(this, Look.Cylinder(0.02f, 0.02f, 0.8f, 8), steel, new Vector3(x, 0.55f, z));
                    Look.Mesh(this, Look.Sphere(0.08f, 10), Look.Toon("#2a1d2e", 0.6f), new Vector3(x, 0.08f, z));
                }
            Look.Mesh(this, Look.Box(0.3f, 0.25f, 0.3f), Look.Toon("#e85d4a", 0.6f, true), new Vector3(-0.2f, 1.06f, 0));
            Look.Mesh(this, Look.Cylinder(0.14f, 0.14f, 0.2f), Look.Toon("#ffd43b", 0.6f, true), new Vector3(0.22f, 1.03f, 0));
            Look.Label(this, "!", new Vector3(0, 1.7f, 0), 0.5f, "#ff4d4d");
        }

        public override void _PhysicsProcess(double delta)
        {
            if (!Go) return;
            Position += new Vector3(Direction * 3.6f * (float)delta, 0, 0);
            Rotation = new Vector3(0, 0, Mathf.Sin(Position.X * 6f) * 0.02f);
        }
    }
}
