using System.Collections.Generic;
using System.Linq;
using Godot;
using OneBrain.Core;
using OneBrain.Game.Rooms;
using OneBrain.Godot.Game;

namespace OneBrain.Godot.Tests
{
    /// <summary>
    /// Plays a whole couch match headless with the real Session, HUD and rules core: one scripted
    /// player (wanders, grabs things) plus three bots, Turbo length. Checks every phase is reached in
    /// order, the live kitchen replaces the warm-up kitchen, events flow to the HUD, and a result appears.
    /// Run: godot --headless --path godot --fixed-fps 60 -- --test=match
    /// With screenshot: true (used by --shot=match) it saves gameplay and meeting screenshots instead.
    /// </summary>
    public partial class MatchTest : Node
    {
        private readonly Main _app;
        private readonly bool _shots;
        private readonly List<MatchPhase> _phases = new List<MatchPhase>();
        private int _frames, _ruleEvents, _worldEvents, _failures;
        private MatchResult _result;
        private bool _ended, _sawLiveReset, _shotPlay, _shotMeet, _fellWhileFrozen;
        private int _warmFrames;
        private readonly System.Collections.Generic.Dictionary<OneBrain.Game.Sim.WorldEventKind, int> _kinds = new();
        private float _phaseT;

        public MatchTest(Main app, bool screenshot = false) { _app = app; _shots = screenshot; }

        public override void _Ready()
        {
            var s = _app.Session;
            var seats = new List<LocalSeat>
            {
                new LocalSeat { Name = "Tester", Color = 0 },
                new LocalSeat { Name = "Bot Bernard", IsBot = true, Color = 1 },
                new LocalSeat { Name = "Bot Ladle", IsBot = true, Color = 2 },
                new LocalSeat { Name = "Bot Crouton", IsBot = true, Color = 3 },
            };
            if (_shots)
            {
                // a 2-player couch picture: keyboard + scripted second player
                seats[0].Device = new LocalDevice(DeviceKind.Keyboard);
                seats.Insert(1, new LocalSeat { Name = "Player 2", Color = 4 });
            }
            float t = 0;
            s.ScriptedSlot = (seat, k) =>
            {
                t = _frames / 60f;
                var a = new Vector2(Mathf.Cos(t * 0.6f + k), Mathf.Sin(t * 0.9f + k));
                return new Slot { Axis = a * 0.8f, Grab = (int)(t * 0.5f + k) % 2 == 0, Action = (int)(t * 3) % 5 == 0 };
            };
            s.RuleEvent += e => _ruleEvents++;
            s.WorldEvent += e =>
            {
                _worldEvents++;
                _kinds[e.Kind] = _kinds.TryGetValue(e.Kind, out var n) ? n + 1 : 1;
                if (e.Kind == OneBrain.Game.Sim.WorldEventKind.Fall) GD.Print($"    fall at t={_frames / 60f:0.0}s pelvis={_app.Session.Body.PelvisPos}");
            };
            s.MatchEnded += r => { _ended = true; _result = r; };
            _app.LobbySeats.Clear();
            _app.LobbySeats.AddRange(seats);
            _app.Settings.Length = (int)(_shots ? MatchLength.Quick : MatchLength.Turbo);
            _app.Settings.Chaos = true;
            _app.Settings.BotsSabotage = !_shots;
            _app.StartMatch();
            GD.Print("match started: " + string.Join(", ", s.Match.Players.All.Select(p => p.DisplayName + (p.IsBot ? "(bot)" : ""))));
        }

        private void Check(bool ok, string what)
        {
            GD.Print((ok ? "  ok   " : "  FAIL ") + what);
            if (!ok) _failures++;
        }

        public override void _PhysicsProcess(double delta)
        {
            _frames++;
            var s = _app.Session;
            var m = s.Match;
            if (m != null)
            {
                if (_phases.Count == 0 || _phases[_phases.Count - 1] != m.Phase)
                {
                    _phases.Add(m.Phase);
                    _phaseT = 0;
                    GD.Print($"  t={_frames / 60f:0.0}s phase {m.Phase}  (rule events {_ruleEvents}, world events {_worldEvents})");
                }
                _phaseT += (float)delta;
                if (m.Phase == MatchPhase.Gameplay && s.WorldIsLive) _sawLiveReset = true;
                if (!m.IsSimulationRunning && m.Phase != MatchPhase.Results && _phaseT > 1.5f && s.Body.Fallen && m.Phase == MatchPhase.RoleAssignment) _fellWhileFrozen = true;
            }
            if (_shots)
            {
                // rendering is off between shots (software Vulkan is slow); switch it on just before each
                bool soon = m != null && ((m.Phase == MatchPhase.RoleAssignment && _phaseT > 0.6f && !_shotMeet) || (m.Phase == MatchPhase.Gameplay && _phaseT > 3.6f && !_shotPlay));
                RenderingServer.RenderLoopEnabled = soon;
                _warmFrames = soon ? _warmFrames + 1 : 0; // a capture needs freshly drawn frames, not the last one
                if (m != null && m.Phase == MatchPhase.RoleAssignment) s.Seats[0].ForcePeek = true;
                if (m != null && m.Phase == MatchPhase.Gameplay && _phaseT > 5f && !_shotPlay && _warmFrames > 3)
                {
                    _shotPlay = true;
                    _app.SaveShot("match", quit: false);
                }
                if (m != null && m.Phase == MatchPhase.RoleAssignment && _phaseT > 1.5f && !_shotMeet && _warmFrames > 3)
                {
                    _shotMeet = true;
                    _app.SaveShot("roles", quit: false);
                    s.Seats[0].ForcePeek = false;
                }
                if (_shotPlay && _shotMeet) FX.Vfx.QuitGracefully(GetTree());
                return;
            }
            if (_ended || _frames > 60 * 400)
            {
                var order = new[] { MatchPhase.RoleAssignment, MatchPhase.Warmup, MatchPhase.Gameplay, MatchPhase.Discussion, MatchPhase.Voting, MatchPhase.Results };
                int idx = 0;
                foreach (var p in _phases) if (idx < order.Length && p == order[idx]) idx++;
                Check(idx == order.Length, "phases in order: " + string.Join(" > ", _phases));
                Check(_sawLiveReset, "fresh live kitchen when the mission started");
                Check(!_fellWhileFrozen, "body stays standing while the match is frozen (role reveal)");
                Check(_ruleEvents > 10, $"rule events reached the HUD ({_ruleEvents})");
                Check(_worldEvents > 0, $"kitchen events fired ({_worldEvents}: {string.Join(", ", _kinds.Select(k => k.Key + " " + k.Value))})");
                Check(_ended && _result != null, "match ended with a result: " + _result);
                GD.Print(_failures == 0 ? "PASS match" : "FAIL match (" + _failures + ")");
                FX.Vfx.QuitGracefully(GetTree(), _failures == 0 ? 0 : 1);
            }
        }
    }
}
