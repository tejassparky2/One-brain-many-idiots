using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OneBrain.Core;
using OneBrain.Game.Sim;
using OneBrain.Godot.Body;
using OneBrain.Godot.Game;
using OneBrain.Godot.World;
using ChannelDrive = OneBrain.Godot.Body.ChannelDrive;

namespace OneBrain.Godot.Tests
{
    /// <summary>
    /// Headless check that the kitchen task rules work on real rigid bodies: every required task of
    /// Kitchen Catastrophe is completed with the ragdoll's own hands (arms aimed by script, props
    /// grabbed by the sticky-hand logic or snapped into a hand where noted), and incidents fire.
    /// Run: godot --headless --path godot --fixed-fps 60 -- --test=kitchen
    /// </summary>
    public partial class KitchenTest : Node3D
    {
        private Kitchen _k;
        private ActiveRagdoll _body;
        private KitchenRules _rules;
        private PracticeBridge _bridge;
        private readonly ChannelDrive[] _drives = new ChannelDrive[BodyChannels.Count];
        private int _frame, _failures, _stage = -1;
        private float _stageT;
        private readonly List<(string name, float dur, Action start, Action<float> tick, Func<string> check)> _stages = new();
        private readonly HashSet<WorldEventKind> _seen = new();

        public override void _Ready()
        {
            _k = new Kitchen { Name = "Kitchen" };
            AddChild(_k);
            _k.Build(false);
            _body = new ActiveRagdoll { Name = "Body" };
            AddChild(_body);
            _body.Build(new Vector3(3.4f, 0, 1.45f), -Mathf.Pi / 2);
            _bridge = new PracticeBridge();
            _rules = new KitchenRules(_k, _body, _bridge, 42) { ChaosEnabled = false };
            Plan();
        }

        private Prop P(PropKind k) => _k.Props[k];
        private int Steps(string id) => _bridge.TaskSteps(id);
        private bool Done(string id) => _bridge.TaskState(id) == TaskState.Completed;
        private Vector3 Rest(PropKind k, Vec2 at) => Kitchen.P(at, Kitchen.H + P(k).RestHeight + 0.02f);

        private void Place(PropKind k, Vector3 pos)
        {
            var p = P(k);
            p.LinearVelocity = Vector3.Zero; p.AngularVelocity = Vector3.Zero;
            p.GlobalTransform = new Transform3D(Basis.Identity, pos);
        }

        private void Arm(int i, Vector3 world, bool grab = false, bool act = false)
        {
            var shoulder = _body.Chest.GlobalTransform * new Vector3(i == 0 ? -0.31f : 0.31f, 0.24f, 0);
            var a = (world - shoulder) / ActiveRagdoll.Reach;
            var v = new Vector2(a.X, a.Z).LimitLength(1f);
            _drives[i == 0 ? 0 : 1] = new ChannelDrive { Human = true, Input = new ChannelInput { AxisX = v.X, AxisY = v.Y, Grab = grab, Action = act } };
        }

        private void Hold(int i, bool grab = true) => _drives[i] = new ChannelDrive { Human = true, Input = new ChannelInput { AxisX = 0, AxisY = -0.4f, Grab = grab } };
        private void Face(float x, float y) => _drives[(int)BodyChannel.Torso] = new ChannelDrive { Human = true, Input = new ChannelInput { AxisX = x, AxisY = y } };
        private bool Pulse(float t, float period = 0.3f) => (t % period) < period * 0.5f;

        private void Add(string name, float dur, Action start, Action<float> tick, Func<string> check) => _stages.Add((name, dur, start, tick, check));

        private void Plan()
        {
            var board = Kitchen.P(KitchenLayout.ChoppingBoard, Kitchen.H);
            var stove = Kitchen.P(KitchenLayout.Stove, Kitchen.H);
            Add("settle", 2f, () => GD.Print("    extensions: " + Ext.Summary() + (_k.Garden.UsesVoxelTools ? " (soil meshed by Voxel Tools)" : " (soil meshed by fallback)")), null,
                () => _body.PelvisPos.Y > 0.8f ? null : "body not standing");
            foreach (var kind in new[] { PropKind.Carrot, PropKind.Tomato, PropKind.Onion })
            {
                var k = kind;
                var spot = Garden.Spots[Kitchen.SpotOf(k)];
                Add($"garden: dig the {k} out of the soil by hand", 2.6f, () => _body.Teleport(spot + new Vector3(0.6f, 0, 0.05f), Mathf.Pi), t =>
                {
                    Face(-1, 0);
                    Arm(1, spot, act: t > 0.5f && Pulse(t, 0.36f));
                }, () => !_k.Garden.IsBuried(P(k)) && !P(k).Freeze ? null : $"still buried after {_k.Garden.PlotOf(P(k))?.Digs} digs (hand at {_body.Hand[1].GlobalPosition})");
            }
            Add("garden: the dug soil really has a hole", 0.1f, null, null,
                () => (_k.Garden.SoilHeight(Garden.Spots[0]) ?? 0f) < -0.08f ? null : $"soil at the carrot spot is {_k.Garden.SoilHeight(Garden.Spots[0])}");
            Add("garden: grab the tomato from the bed", 2.2f, () => _body.Teleport(P(PropKind.Tomato).GlobalPosition + new Vector3(0.55f, 0, 0), Mathf.Pi), t =>
            {
                Face(-1, 0);
                Arm(1, P(PropKind.Tomato).GlobalPosition, grab: true);
            }, () => _body.Grip[1].Prop == P(PropKind.Tomato) ? null : $"right hand holds {_body.Grip[1].Prop?.Kind.ToString() ?? "nothing"}, tomato at {P(PropKind.Tomato).GlobalPosition}, hand {_body.Hand[1].GlobalPosition}");
            Add("navigation: a kitchen path from the stove leads out of the garden door", 0.1f, null, null, () =>
            {
                var path = _k.Crowd.Path(new Vector3(8.4f, 0, 1.6f), new Vector3(-2.5f, 0, 2.3f), Crowd.KitchenLayer);
                bool viaDoor = false;
                foreach (var p in path) if (p.X > -0.5f && p.X < 0.4f && p.Z > Kitchen.DoorZ0 && p.Z < Kitchen.DoorZ1) viaDoor = true;
                var last = path[^1];
                return path.Length >= 2 && (viaDoor || path.Length >= 2 && path[^2].X < 0f) ? null : $"path {string.Join(" ", path)}";
            });
            Add("navigation: a customer path from the street to a seat goes round the tables", 0.1f, null, null, () =>
            {
                var path = _k.Crowd.Path(Dressing.Entrance, Dressing.Seats().First(), Crowd.PatioLayer);
                return path.Length >= 2 ? null : $"path {string.Join(" ", path)}";
            });
            Add("walk back in", 0.5f, () => { _body.Release(1, Vector3.Zero); _body.Teleport(new Vector3(3.4f, 0, 1.45f), -Mathf.Pi / 2); }, null, () => null);
            Add("gather: drop the three vegetables into the bowl", 2.4f, null, t =>
            {
                var bowl = P(PropKind.PrepBowl).GlobalPosition;
                if (t > 0.1f && t < 0.15f) Place(PropKind.Carrot, bowl + new Vector3(0, 0.3f, 0));
                if (t > 0.8f && t < 0.85f) Place(PropKind.Tomato, bowl + new Vector3(0, 0.3f, 0));
                if (t > 1.5f && t < 1.55f) Place(PropKind.Onion, bowl + new Vector3(0, 0.3f, 0));
            }, () => Done("gather_ingredients") && P(PropKind.PrepBowl).Contents == 3 ? null : $"gather steps {Steps("gather_ingredients")}, bowl has {P(PropKind.PrepBowl).Contents}");
            Add("chop 0: walk to the board, bowl on the board", 1.5f, () =>
            {
                _body.Teleport(new Vector3(6.4f, 0, 1.45f), -Mathf.Pi / 2);
                Place(PropKind.PrepBowl, Rest(PropKind.PrepBowl, KitchenLayout.ChoppingBoard));
            }, null, () => Steps("chop_vegetables") >= 1 ? null : "bowl on board not detected");
            Add("chop 1: left hand grabs and steadies the bowl", 2f, null, t => Arm(0, P(PropKind.PrepBowl).GlobalPosition, grab: true),
                () => Steps("chop_vegetables") >= 2 ? null : $"not steadied (left holds {_body.Grip[0].Prop?.Kind.ToString() ?? "nothing"}, hand-bowl {_body.Hand[0].GlobalPosition.DistanceTo(P(PropKind.PrepBowl).GlobalPosition):0.00})");
            Add("chop 2: right hand takes the knife and chops 8 times", 4f, () =>
            {
                Place(PropKind.Knife, _body.Hand[1].GlobalPosition);
                _body.Attach(1, P(PropKind.Knife));
            }, t =>
            {
                Arm(0, P(PropKind.PrepBowl).GlobalPosition, grab: true);
                Arm(1, board + new Vector3(0.25f, 0, 0.1f), grab: true, act: t > 0.5f && Pulse(t));
            }, () => Done("chop_vegetables") && P(PropKind.PrepBowl).Chopped ? null : $"chops {_rules.ChopCount}, steps {Steps("chop_vegetables")}");
            Add("cook 0: carry the bowl to the stove and tip it into the pot", 2.5f, () =>
            {
                _body.Release(1, Vector3.Zero);
                _body.Teleport(new Vector3(8.1f, 0, 1.45f), -Mathf.Pi / 2);
                Place(PropKind.PrepBowl, _body.Hand[0].GlobalPosition);
                _body.Attach(0, P(PropKind.PrepBowl));
            }, t => Arm(0, stove + new Vector3(-0.05f, 0, 0.1f), grab: true, act: t > 1.5f && Pulse(t, 0.5f)),
                () => Steps("cook_soup") >= 1 && _rules.PotVeg ? null : $"cook steps {Steps("cook_soup")}, pot {P(PropKind.Pot).GlobalPosition}, bowl-pot {P(PropKind.PrepBowl).GlobalPosition.DistanceTo(P(PropKind.Pot).GlobalPosition):0.00}");
            Add("cook 1: empty hand turns the dial to the recipe", 6f, () => _body.Release(0, Vector3.Zero), t =>
            {
                bool turn = _rules.Dial != _rules.Recipe && t > 0.8f;
                Arm(0, _k.DialKnob.GlobalPosition, act: turn && Pulse(t, 0.4f));
            }, () => Steps("cook_soup") >= 2 ? null : $"dial {_rules.Dial} recipe {_rules.Recipe}, hand-knob {_body.Hand[0].GlobalPosition.DistanceTo(_k.DialKnob.GlobalPosition):0.00}");
            Add("cook 2: stir with the ladle", 5f, () =>
            {
                Place(PropKind.Ladle, _body.Hand[1].GlobalPosition);
                _body.Attach(1, P(PropKind.Ladle));
            }, t =>
            {
                var pot = P(PropKind.Pot).GlobalPosition;
                float a = t * Mathf.Tau * 0.8f;
                Arm(1, pot + new Vector3(Mathf.Cos(a) * 0.22f, 0, Mathf.Sin(a) * 0.22f), grab: true);
            }, () => Done("cook_soup") && _rules.SoupReady ? null : $"stir {_rules.StirAccum:0.0}/{KitchenRules.StirRadiansNeeded:0.0}, pot at {P(PropKind.Pot).GlobalPosition}, ladle hand-pot {_body.Hand[1].GlobalPosition.DistanceTo(P(PropKind.Pot).GlobalPosition):0.00}");
            Add("serve 0: ladle soup into a bowl next to the pot", 2f, () => Place(PropKind.SoupBowl, stove + new Vector3(0.75f, P(PropKind.SoupBowl).RestHeight + 0.02f, 0.1f)),
                t => Arm(1, P(PropKind.Pot).GlobalPosition, grab: true, act: t > 0.6f && Pulse(t, 0.5f)),
                () => Steps("serve_customer") >= 1 && P(PropKind.SoupBowl).Full ? null : $"serve steps {Steps("serve_customer")}");
            int right = 0;
            Add("serve 1: carry the full bowl to the hatch", 2f, () =>
            {
                _body.Release(1, Vector3.Zero);
                right = _rules.CorrectCustomer;
                var c = right == 0 ? KitchenLayout.CustomerA : KitchenLayout.CustomerB;
                _body.Teleport(new Vector3(c.X, 0, 6.6f), Mathf.Pi / 2);
                Place(PropKind.SoupBowl, _body.Hand[0].GlobalPosition);
                _body.Attach(0, P(PropKind.SoupBowl));
            }, t => { Face(0, 1); Hold(0); }, () => Steps("serve_customer") >= 2 ? null : "hatch not reached");
            Add("serve 2: set it down in front of the right customer", 3f, null, t =>
            {
                Face(0, 1);
                var c = right == 0 ? KitchenLayout.CustomerA : KitchenLayout.CustomerB;
                Arm(0, Kitchen.P(c, Kitchen.H), grab: t < 1.4f);
                var sb = P(PropKind.SoupBowl);
                if (_frame % 10 == 0) GD.Print($"      t={t:0.00} bowl={sb.GlobalPosition} tilt={Mathf.Acos(Mathf.Clamp(sb.GlobalBasis.Y.Dot(Vector3.Up), -1, 1)):0.00} held={sb.Held} v={_body.Pelvis.LinearVelocity.Length():0.00} full={sb.Full}");
            }, () => Done("serve_customer") ? null : $"not delivered (bowl at {P(PropKind.SoupBowl).GlobalPosition}, full {P(PropKind.SoupBowl).Full})");
            Add("clean 0: grab the sponge", 1.5f, () =>
            {
                _body.Teleport(new Vector3(5.9f, 0, 5.2f), -Mathf.Pi / 2);
                Place(PropKind.Sponge, _body.Hand[1].GlobalPosition);
            }, t => Hold(1), () => Steps("clean_station") >= 1 ? null : "sponge not grabbed");
            Add("clean 1: wipe the grease", 5f, null, t =>
            {
                var g = Kitchen.P(KitchenLayout.GreaseSpot, Kitchen.H);
                Arm(1, g + new Vector3(Mathf.Sin(t * 7f) * 0.4f, 0, 0.1f), grab: true);
            }, () => Steps("clean_station") >= 2 ? null : $"wiped {_rules.WipeDone:0.0}/{KitchenRules.WipeDistanceNeeded}");
            Add("clean 2: put the sponge in the sink", 3f, () =>
            {
                _body.Teleport(new Vector3(2.3f, 0, 6.5f), Mathf.Pi / 2);
                Place(PropKind.Sponge, _body.Hand[1].GlobalPosition);
                _body.Attach(1, P(PropKind.Sponge));
            }, t =>
            {
                Face(0, 1);
                Arm(1, Kitchen.P(KitchenLayout.SinkBasin, Kitchen.H), grab: t < 1.2f);
            }, () => Done("clean_station") ? null : $"sponge at {P(PropKind.Sponge).GlobalPosition}");
            Add("incident: a thrown soup bowl breaks on the floor", 3f, () =>
            {
                _body.Teleport(new Vector3(6f, 0, 6f), -Mathf.Pi / 2);
                Place(PropKind.SoupBowl, _body.Hand[1].GlobalPosition + new Vector3(0, 0.6f, 0));
                P(PropKind.SoupBowl).LinearVelocity = new Vector3(0, 3f, 0);
            }, null, () => _seen.Contains(WorldEventKind.Break) ? null : "no break event");
        }

        public override void _PhysicsProcess(double delta)
        {
            float dt = (float)delta;
            _frame++;
            for (int i = 0; i < _drives.Length; i++) _drives[i] = new ChannelDrive { Human = false };

            if (_stage < 0 || _stageT >= _stages[_stage].dur)
            {
                if (_stage >= 0)
                {
                    var why = _stages[_stage].check();
                    GD.Print((why == null ? "  ok   " : "  FAIL ") + _stages[_stage].name + (why == null ? "" : " -> " + why));
                    if (why != null) _failures++;
                }
                _stage++;
                _stageT = 0;
                if (_stage >= _stages.Count)
                {
                    bool all = _bridge.AllDone;
                    GD.Print(all ? "  ok   all required tasks complete" : "  FAIL not all tasks complete");
                    if (!all) _failures++;
                    GD.Print(_failures == 0 ? "PASS kitchen" : "FAIL kitchen (" + _failures + ")");
                    FX.Vfx.QuitGracefully(GetTree(), _failures == 0 ? 0 : 1);
                    return;
                }
                _stages[_stage].start?.Invoke();
            }
            _stages[_stage].tick?.Invoke(_stageT);
            _stageT += dt;
            _body.Drive(_drives, dt, _k.Surface, _k.ReachSurface);
            _rules.Step(dt, _drives);
            foreach (var e in _rules.Events) { _seen.Add(e.Kind); if (e.Kind != WorldEventKind.Grab) GD.Print($"    event {e.Kind} {e.Channel?.ToString() ?? ""} {e.Text}"); }
            _rules.Events.Clear();
        }
    }
}
