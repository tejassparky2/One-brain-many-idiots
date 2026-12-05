using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using OneBrain.Core;
using OneBrain.Game.Sim;
using OneBrain.Godot.FX;
using OneBrain.Godot.Game;

namespace OneBrain.Godot.UI
{
    /// <summary>
    /// In-game HUD for couch matches and Practice. Private information (role, objectives, hijack
    /// controls, private observations) appears only while that player holds their Peek button; in
    /// streamer mode it is drawn in a fixed corner box instead, which can be cropped out of a stream.
    /// </summary>
    public partial class Hud : Control
    {
        private sealed class SeatInfo
        {
            public Role? Role;
            public List<string> Objectives = new List<string>();
            public Dictionary<string, string> Missions = new Dictionary<string, string>();
            public List<string> Observations = new List<string>();
            public string Overridden;
            public float OverriddenFlash;
            public string HijackNote;
        }

        private readonly Session _s;
        private readonly Settings _settings;
        private readonly Dictionary<PlayerId, SeatInfo> _info = new Dictionary<PlayerId, SeatInfo>();
        private readonly List<string> _feed = new List<string>();
        private MeetingBoardEvent _board;
        private string _voteResult;

        private Label _phase, _timer, _sub, _tasks, _feedLabel, _status, _center, _centerSub, _controls, _secretBox;
        private PanelContainer _centerPanel, _secretPanel, _controlsPanel, _feedPanel;
        private HBoxContainer _cards;
        private ProgressBar _balance;
        private VBoxContainer _vote;
        private string _lastPhase = "";
        private int _cardsFor = -1;
        public bool Clean; // streamer "clean feed": hide everything

        public Hud(Session s, Settings settings)
        {
            _s = s;
            _settings = settings;
            SetAnchorsPreset(LayoutPreset.FullRect);
            MouseFilter = MouseFilterEnum.Ignore;
            Theme = UiKit.Theme;
            Build();
            s.RuleEvent += OnRuleEvent;
            s.WorldEvent += OnWorldEvent;
        }

        public void Detach()
        {
            _s.RuleEvent -= OnRuleEvent;
            _s.WorldEvent -= OnWorldEvent;
        }

        private void Build()
        {
            // top centre: phase + timer
            var top = UiKit.Panel(UiKit.Paper, 22, 12);
            var tv = UiKit.VBox(0);
            _phase = UiKit.Text("", 22, UiKit.Ink, true, HorizontalAlignment.Center);
            _timer = UiKit.Text("", 44, UiKit.Ink, true, HorizontalAlignment.Center);
            _sub = UiKit.Text("", 16, new Color("6c6070"), false, HorizontalAlignment.Center);
            tv.AddChild(_phase); tv.AddChild(_timer); tv.AddChild(_sub);
            top.AddChild(tv);
            top.CustomMinimumSize = new Vector2(330, 0);
            var topWrap = new CenterContainer();
            topWrap.SetAnchorsPreset(LayoutPreset.CenterTop);
            topWrap.Position = new Vector2(-165, 12);
            topWrap.CustomMinimumSize = new Vector2(330, 0);
            topWrap.AddChild(top);
            AddChild(topWrap);

            // top left: tasks + balance
            var left = UiKit.Panel(UiKit.Paper, 18, 14);
            var lv = UiKit.VBox(6);
            lv.AddChild(UiKit.Text("TASKS", 18, UiKit.Tomato, true));
            _tasks = UiKit.Text("", 18);
            lv.AddChild(_tasks);
            lv.AddChild(UiKit.Text("BALANCE", 14, new Color("6c6070"), true));
            _balance = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(260, 14) };
            _balance.AddThemeStyleboxOverride("background", UiKit.Box(new Color("e8e0d0"), 7, 2, null, 0));
            _balance.AddThemeStyleboxOverride("fill", UiKit.Box(UiKit.Mint, 7, 2, null, 0));
            lv.AddChild(_balance);
            _status = UiKit.Text("", 16, UiKit.Tomato, true);
            lv.AddChild(_status);
            left.AddChild(lv);
            left.Position = new Vector2(16, 16);
            AddChild(left);

            // top right: event feed
            _feedPanel = UiKit.Panel(new Color(1, 1, 1, 0.88f), 16, 12);
            _feedLabel = UiKit.Text("", 16);
            _feedLabel.CustomMinimumSize = new Vector2(360, 0);
            _feedLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _feedPanel.AddChild(_feedLabel);
            _feedPanel.SetAnchorsPreset(LayoutPreset.TopRight);
            _feedPanel.Position = new Vector2(-396, 16);
            AddChild(_feedPanel);

            // centre banner (phase overlays)
            _centerPanel = UiKit.Panel(UiKit.Cream, 26, 26);
            var cv = UiKit.VBox(8);
            _center = UiKit.Text("", 48, UiKit.Ink, true, HorizontalAlignment.Center);
            _centerSub = UiKit.Wrap("", 22);
            _centerSub.HorizontalAlignment = HorizontalAlignment.Center;
            _centerSub.CustomMinimumSize = new Vector2(760, 0);
            cv.AddChild(_center); cv.AddChild(_centerSub);
            _vote = UiKit.VBox(8);
            cv.AddChild(_vote);
            _centerPanel.AddChild(cv);
            var cc = new CenterContainer();
            cc.SetAnchorsPreset(LayoutPreset.FullRect);
            cc.MouseFilter = MouseFilterEnum.Ignore;
            cc.AddChild(_centerPanel);
            AddChild(cc);

            // bottom: player cards
            _cards = UiKit.HBox(12);
            _cards.Alignment = BoxContainer.AlignmentMode.Center;
            _cards.SetAnchorsPreset(LayoutPreset.BottomWide);
            _cards.GrowVertical = GrowDirection.Begin;
            _cards.Position += new Vector2(0, -12);
            AddChild(_cards);

            // streamer secret box (fixed corner, cropable)
            _secretPanel = UiKit.Panel(new Color("2a1d2e"), 12, 10);
            _secretBox = UiKit.Text("", 15, UiKit.Cream);
            _secretBox.CustomMinimumSize = new Vector2(300, 0);
            _secretBox.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _secretPanel.AddChild(_secretBox);
            _secretPanel.SetAnchorsPreset(LayoutPreset.BottomRight);
            _secretPanel.Position = new Vector2(-330, -260);
            AddChild(_secretPanel);

            // practice controls card
            _controlsPanel = UiKit.Panel(new Color(1, 1, 1, 0.9f), 16, 12);
            _controls = UiKit.Text("", 16);
            _controlsPanel.AddChild(_controls);
            _controlsPanel.SetAnchorsPreset(LayoutPreset.BottomLeft);
            _controlsPanel.Position = new Vector2(16, -250);
            AddChild(_controlsPanel);
        }

        // ================================================================ events

        private SeatInfo Info(PlayerId id)
        {
            if (!_info.TryGetValue(id, out var i)) _info[id] = i = new SeatInfo();
            return i;
        }

        private void Feed(string text)
        {
            _feed.Add(text);
            while (_feed.Count > 6) _feed.RemoveAt(0);
        }

        private string Who(PlayerId id) => _settings.StreamerMode ? "Player " + (id.Value + 1) : _s.NameOf(id);

        private void OnRuleEvent(GameEvent e)
        {
            if (e.Audience.Kind == AudienceKind.Player)
            {
                var info = Info(e.Audience.Player);
                switch (e)
                {
                    case RoleBriefingEvent rb: info.Role = rb.Role; info.Objectives = rb.Objectives.ToList(); break;
                    case SecretMissionUpdateEvent sm: info.Missions[sm.MissionId] = sm.State + (sm.RewardNote != null ? " · " + sm.RewardNote : ""); break;
                    case PrivateObservationEvent po: info.Observations.Add(po.Describe()); if (info.Observations.Count > 3) info.Observations.RemoveAt(0); break;
                    case ControlOverriddenEvent co:
                        info.Overridden = co.Overridden ? "YOUR " + BodyChannels.DisplayName(co.Channel).ToUpperInvariant() + " IS BEING OVERRIDDEN!" : null;
                        info.OverriddenFlash = co.Overridden ? 3f : 0f;
                        if (co.Overridden) Sfx.Play("alarm", 1.4f, 0.5f);
                        break;
                    case HijackStatusEvent hs: info.HijackNote = hs.Describe(); break;
                }
                return;
            }
            if (e.Audience.Kind != AudienceKind.Everyone) return;
            switch (e)
            {
                case PhaseChangedEvent pc:
                    if (pc.Phase == MatchPhase.Discussion) { Sfx.Play("alarm"); _voteResult = null; }
                    if (pc.Phase == MatchPhase.Voting) Sfx.Play("ding");
                    if (pc.Phase == MatchPhase.Gameplay) Sfx.Play("fanfare", 1.2f, 0.6f);
                    break;
                case MeetingBoardEvent mb: _board = mb; break;
                case VoteResultEvent vr:
                    var o = vr.Outcome;
                    _voteResult = o.Eliminated.IsValid ? Who(o.Eliminated) + " was voted out" + (o.EliminatedWasSaboteur ? " - and WAS the Saboteur!" : " - and was innocent...") : "Nobody was voted out (" + o.SkipVotes + " skipped)";
                    Feed(_voteResult);
                    Sfx.Play(o.Eliminated.IsValid ? (o.EliminatedWasSaboteur ? "fanfare" : "sad") : "boing");
                    break;
                case TaskStateChangedEvent ts when ts.State == TaskState.Completed: Feed("Task done: " + TaskName(ts.TaskId)); break;
                case ChannelPilotChangedEvent cp: Feed(BodyChannels.DisplayName(cp.Channel) + (cp.Pilot.IsValid ? " piloted by " + Who(cp.Pilot) : " back on auto-assist")); break;
                case SaboteurDepartedEvent: Feed("The Saboteur left. Finish the soup together!"); break;
                case PlayerConnectionEvent: break;
            }
        }

        private static string Channel(BodyChannel? c) => c.HasValue ? "the " + BodyChannels.DisplayName(c.Value) : "someone";

        private void OnWorldEvent(WorldEvent e)
        {
            switch (e.Kind)
            {
                case WorldEventKind.Drop: Feed(Channel(e.Channel) + " dropped the " + Pretty(e.Text)); break;
                case WorldEventKind.Break: Feed(Channel(e.Channel) + " broke the " + Pretty(e.Text) + "!"); break;
                case WorldEventKind.Spill: Feed(Channel(e.Channel) + " spilled the " + Pretty(e.Text) + "!"); break;
                case WorldEventKind.Fall: Feed("The body fell over" + (e.Channel.HasValue ? " (" + BodyChannels.DisplayName(e.Channel.Value) + ")" : "")); break;
                case WorldEventKind.WrongDelivery: Feed(Channel(e.Channel) + " served the WRONG customer"); break;
                case WorldEventKind.Delivered: Feed("Soup delivered!"); break;
                case WorldEventKind.CartWarning: Feed("Runaway trolley incoming!"); break;
                case WorldEventKind.LightsOut: Feed("Lights out!"); break;
                case WorldEventKind.SlickWarning: Feed("Something slippery is about to happen..."); break;
                case WorldEventKind.Throw: Feed(Channel(e.Channel) + " threw the " + Pretty(e.Text)); break;
            }
        }

        private static string Pretty(string tag) => (tag ?? "thing").Replace("_", " ");

        private static readonly Dictionary<string, string> TaskNames = new Dictionary<string, string>
        {
            ["gather_ingredients"] = "Gather ingredients", ["chop_vegetables"] = "Chop vegetables", ["cook_soup"] = "Cook soup",
            ["serve_customer"] = "Serve the customer", ["clean_station"] = "Clean the station",
        };
        public static string TaskName(string id) => TaskNames.TryGetValue(id, out var n) ? n : id;

        // ================================================================ per frame

        public override void _Process(double delta)
        {
            float dt = (float)delta;
            Visible = !Clean;
            if (_s.Mode == SessionMode.Practice) UpdatePractice();
            else if (_s.Mode == SessionMode.Match && _s.Match != null) UpdateMatch(dt);
            var b = _s.Body;
            if (b != null)
            {
                _balance.Value = b.Balance;
                _status.Text = b.Fallen ? "FALLEN! (Torso: Action helps up)" : b.Splits ? "DOING THE SPLITS" : b.Bracing ? "BRACED" : b.Crouching ? "CROUCHING" : "";
            }
            _feedLabel.Text = string.Join("\n", _feed);
            _feedPanel.Visible = _feed.Count > 0;
        }

        private int BuriedVeg()
        {
            var g = _s.Kitchen?.Garden;
            if (g == null) return 0;
            int n = 0;
            foreach (var pl in g.Plots) if (pl.Buried) n++;
            return n;
        }

        private string TaskLines(System.Func<string, (TaskState state, int steps, string[] names, int gate)> get, IEnumerable<string> ids)
        {
            var sb = new StringBuilder();
            foreach (var id in ids)
            {
                var (state, steps, names, gate) = get(id);
                string mark = state == TaskState.Completed ? "[OK]" : state == TaskState.Locked ? "[--]" : "[  ]";
                sb.Append(mark).Append(' ').Append(TaskName(id)).Append("  ").Append(steps).Append('/').Append(names.Length);
                if (state == TaskState.Available || state == TaskState.InProgress)
                    if (steps < names.Length)
                    {
                        sb.Append("\n      next: ").Append(names[steps]);
                        if (id == "gather_ingredients" && BuriedVeg() > 0) sb.Append("\n      (dig them up in the GARDEN: west door, empty hand + Use)");
                    }
                if (state == TaskState.Locked && gate > 0 && _s.Match != null && _s.Match.MeetingSlotsPassed < gate) sb.Append("  (after meeting ").Append(gate).Append(')');
                sb.Append('\n');
            }
            return sb.ToString().TrimEnd();
        }

        private void UpdatePractice()
        {
            var p = _s.Practice;
            _phase.Text = "PRACTICE";
            _timer.Text = UiKit.Clock(_s.PracticeTime);
            _sub.Text = _s.PracticeDone ? "All tasks done!" : "Cook the soup, solo";
            _tasks.Text = TaskLines(id =>
            {
                var d = p.Map.Tasks.First(t => t.Id == id);
                return (p.TaskState(id), p.TaskSteps(id), d.Steps, 0);
            }, p.Map.Tasks.Select(t => t.Id));
            _controlsPanel.Visible = _settings.ShowControls;
            _controls.Text = _s.FullBody.Device.Kind == DeviceKind.Keyboard
                ? "WASD  walk\nMouse  face + aim\nHold LMB / RMB  reach + grab (left / right hand)\nQ / E  use left / right hand (chop, stir, dial, throw)\nSpace  use both   Ctrl  crouch   F  brace\nEsc  pause   H  hide this"
                : "L-stick  walk   R-stick  aim\nLT / RT  reach + grab\nLB / RB  use hand\nB crouch   X brace   Start pause";
            if (_s.PracticeDone) Center("KITCHEN CLEARED!", "Soup served in " + UiKit.Clock(_s.PracticeTime) + ". Press Esc / Start for the menu.");
            else if (_s.PracticeTime < 6f) Center("PRACTICE KITCHEN", "One brain, ONE idiot: you drive every limb. Follow the task list.");
            else HideCenter();
            _cards.Visible = false;
            _secretPanel.Visible = false;
        }

        private void Center(string title, string sub)
        {
            _centerPanel.Visible = true;
            if (_center.Text != title) { _center.Text = title; UiKit.PopIn(_centerPanel); }
            _centerSub.Text = sub;
        }

        private void HideCenter() { _centerPanel.Visible = false; _center.Text = ""; }

        private void UpdateMatch(float dt)
        {
            var m = _s.Match;
            var cfg = m.Config;
            float phaseLeft = Mathf.Max(0, m.PhaseEndsAtServerTick - m.ServerTick) / (float)cfg.TickRate;
            float missionLeft = m.MissionTicksRemaining / (float)cfg.TickRate;
            _controlsPanel.Visible = false;

            string phase = m.Phase switch
            {
                MatchPhase.Loading => "LOADING", MatchPhase.RoleAssignment => "ROLES", MatchPhase.Warmup => "WARM-UP",
                MatchPhase.Gameplay => "MISSION", MatchPhase.Discussion => "MEETING", MatchPhase.Voting => "VOTE!",
                MatchPhase.Resolution => "VERDICT", _ => "RESULTS",
            };
            _phase.Text = phase;
            _timer.Text = m.Phase == MatchPhase.Gameplay ? UiKit.Clock(missionLeft) : UiKit.Clock(phaseLeft);
            if (m.Phase == MatchPhase.Gameplay)
            {
                float next = m.NextMeetingIndex < cfg.MeetingTimesSeconds.Length && !m.MeetingsCancelled ? cfg.MeetingTimesSeconds[m.NextMeetingIndex] - m.ActiveTick / (float)cfg.TickRate : -1;
                _sub.Text = next > 0 ? "meeting in " + UiKit.Clock(next) : "no more meetings";
            }
            else _sub.Text = m.Phase == MatchPhase.Warmup ? "practice kitchen - nothing counts" : "mission " + UiKit.Clock(missionLeft);

            _tasks.Text = TaskLines(id =>
            {
                var t = m.Tasks.Get(id);
                var d = m.Map.Tasks.First(x => x.Id == id);
                return (t?.State ?? TaskState.Locked, t?.StepsCompleted ?? 0, d.Steps, d.RequiresMeetingSlotsPassed);
            }, m.Map.Tasks.Select(t => t.Id));

            if (_lastPhase != m.Phase.ToString()) { _lastPhase = m.Phase.ToString(); _center.Text = ""; }
            _vote.Visible = false;
            switch (m.Phase)
            {
                case MatchPhase.RoleAssignment:
                    Center("ROLES ARE IN!", "One of you is the SABOTEUR. Each player: hold PEEK (" + PeekKeys() + ") to see your role and limbs - everyone else, look away!");
                    break;
                case MatchPhase.Warmup:
                    Center("WARM-UP", "Practice kitchen: find your limbs. Hold PEEK to light them up. Vacant limb? Press PILOT (P / X) to drive it. The real mission starts in " + UiKit.Clock(phaseLeft) + ".");
                    break;
                case MatchPhase.Gameplay:
                    if (m.ActiveTick < cfg.TickRate * 4) Center("COOK!", "Make soup for the right customer. The Head reads the recipe card.");
                    else HideCenter();
                    break;
                case MatchPhase.Discussion:
                    Center("EMERGENCY MEETING", BoardText() + "\nTalk it out! Voting opens in " + UiKit.Clock(phaseLeft) + ".");
                    break;
                case MatchPhase.Voting:
                    Center("VOTE!", "Left / right to choose, " + ConfirmKeys() + " to vote. " + UiKit.Clock(phaseLeft) + " left.");
                    BuildVote();
                    break;
                case MatchPhase.Resolution:
                    Center("THE VERDICT", _voteResult ?? "...");
                    break;
                default: HideCenter(); break;
            }
            UpdateCards(dt);
        }

        private string PeekKeys() => string.Join(" / ", _s.Seats.Where(x => !x.IsBot && x.Device != null).Select(x => x.Device.PeekHint).Distinct());
        private string ConfirmKeys() => string.Join(" / ", _s.Seats.Where(x => !x.IsBot && x.Device != null).Select(x => x.Device.ConfirmHint).Distinct());

        private string BoardText()
        {
            if (_board == null) return "";
            var sb = new StringBuilder();
            var tick = _s.Match.Config.TickRate;
            if (_board.Incidents.Count == 0) sb.Append("No incidents logged. Suspicious...\n");
            foreach (var i in _board.Incidents.Skip(System.Math.Max(0, _board.Incidents.Count - 6))) sb.Append("- ").Append(i.Describe(tick)).Append('\n');
            foreach (var t in _board.Traces)
                sb.Append("TRACE: interference near ").Append(TimeFormat.Clock(t.ApproxActiveTick, tick)).Append(" came from one of ").Append(string.Join(", ", t.Candidates.Select(Who))).Append('\n');
            return sb.ToString();
        }

        private void BuildVote()
        {
            _vote.Visible = true;
            foreach (var c in _vote.GetChildren()) c.QueueFree();
            var options = _s.VoteOptions();
            var row = UiKit.HBox(10);
            row.Alignment = BoxContainer.AlignmentMode.Center;
            for (int i = 0; i < options.Count; i++)
            {
                var id = options[i];
                var card = UiKit.Panel(id.IsValid ? _s.ColorOf(id).Lightened(0.35f) : new Color("e8e0d0"), 14, 10);
                var v = UiKit.VBox(2);
                v.AddChild(UiKit.Text(id.IsValid ? Who(id) : "SKIP", 20, UiKit.Ink, true, HorizontalAlignment.Center));
                var pickers = _s.Seats.Where(s => !s.IsBot && s.Device != null && s.VoteCursor == i && _s.Match.Voting.EligibleVoters.Contains(s.Id)).ToList();
                var marks = UiKit.HBox(4);
                marks.Alignment = BoxContainer.AlignmentMode.Center;
                foreach (var p in pickers) marks.AddChild(UiKit.Dot(Palette.Of(p.Color), 16));
                v.AddChild(marks);
                card.AddChild(v);
                row.AddChild(card);
            }
            _vote.AddChild(row);
            var voted = string.Join("   ", _s.Seats.Where(s => !s.IsBot && s.Device != null).Select(s => Who(s.Id) + (_s.HasVoted(s.Id) ? " [voted]" : " ...")));
            _vote.AddChild(UiKit.Text(voted, 18, UiKit.Ink, false, HorizontalAlignment.Center));
        }

        // ---------------------------------------------------------------- player cards

        private void UpdateCards(float dt)
        {
            var humans = _s.Seats.Where(x => !x.IsBot && x.Device != null).ToList();
            if (_cardsFor != humans.Count)
            {
                foreach (var c in _cards.GetChildren()) c.QueueFree();
                foreach (var h in humans)
                {
                    var p = UiKit.Panel(Palette.Of(h.Color).Lightened(0.55f), 16, 12);
                    p.CustomMinimumSize = new Vector2(300, 0);
                    var l = UiKit.Text("", 16);
                    l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    l.CustomMinimumSize = new Vector2(280, 0);
                    p.AddChild(l);
                    _cards.AddChild(p);
                }
                _cardsFor = humans.Count;
            }
            _cards.Visible = true;
            var secrets = new StringBuilder();
            for (int i = 0; i < humans.Count && i < _cards.GetChildCount(); i++)
            {
                var h = humans[i];
                var label = (Label)((Control)_cards.GetChild(i)).GetChild(0);
                var info = Info(h.Id);
                info.OverriddenFlash = Mathf.Max(0, info.OverriddenFlash - dt);
                var sb = new StringBuilder();
                sb.Append(h.Name.ToUpperInvariant()).Append("  (").Append(h.Device.Label).Append(")\n");
                bool active = _s.Match.Players.TryGet(h.Id, out var ps) && ps.IsActive;
                if (!active) sb.Append(ps != null && ps.Eliminated ? "Voted out - spectating\n" : "Away\n");
                var mine = _s.ChannelsOf(h.Id);
                var hijacking = _s.Match.Router.HijackerOf(mine.FirstOrDefault()) == h.Id && mine.Count > 0;
                bool showHijack = hijacking && (h.Peeking && !_settings.StreamerMode);
                for (int k = 0; k < mine.Count; k++)
                {
                    bool secretLimb = _s.Match.Router.HijackerOf(mine[k]) == h.Id;
                    if (secretLimb && !showHijack) continue; // never reveal a hijack on the shared screen
                    sb.Append(k < 2 ? (k == 0 ? "[1] " : "[2] ") : "[-] ").Append(BodyChannels.DisplayName(mine[k]).ToUpperInvariant());
                    if (_s.Match.Router.PilotOf(mine[k]) == h.Id) sb.Append(" (piloting)");
                    sb.Append('\n');
                }
                if (mine.Count == 0 && active) sb.Append("No limbs - press ").Append(h.Device.PilotHint).Append(" to pilot a vacant one\n");
                if (_settings.ShowControls && mine.Count > 0) sb.Append(h.Device.Hint(0)).Append('\n');
                if (_settings.ShowControls && mine.Count > 1) sb.Append(h.Device.Hint(1)).Append('\n');
                sb.Append("Hold ").Append(h.Device.PeekHint).Append(" peek · ").Append(h.Device.PilotHint).Append(" pilot");
                if (info.Overridden != null) sb.Append('\n').Append(info.OverriddenFlash > 0 && (int)(info.OverriddenFlash * 6) % 2 == 0 ? "!! " : "").Append(info.Overridden);
                if (h.ToastTime > 0) sb.Append('\n').Append("> ").Append(h.Toast);
                string secret = h.Peeking ? SecretText(h, info) : null;
                if (secret != null && !_settings.StreamerMode) sb.Append("\n--------\n").Append(secret);
                if (secret != null && _settings.StreamerMode) secrets.Append(h.Name).Append(":\n").Append(secret).Append("\n\n");
                label.Text = sb.ToString();
            }
            _secretPanel.Visible = _settings.StreamerMode && secrets.Length > 0;
            _secretBox.Text = secrets.ToString().TrimEnd();
        }

        private string SecretText(LocalSeat h, SeatInfo info)
        {
            var sb = new StringBuilder();
            if (info.Role == null) return "Role not assigned yet";
            sb.Append(info.Role == Role.Saboteur ? "YOU ARE THE SABOTEUR" : "YOU ARE CREW").Append('\n');
            foreach (var o in info.Objectives) sb.Append("- ").Append(o).Append('\n');
            foreach (var kv in info.Missions) sb.Append("Mission ").Append(kv.Key).Append(": ").Append(kv.Value).Append('\n');
            if (info.Role == Role.Saboteur && _s.Match.Phase == MatchPhase.Gameplay)
            {
                var hj = _s.Match.Hijack;
                float cd = hj.CooldownRemainingTicks(_s.Match.ActiveTick) / (float)_s.Match.Config.TickRate;
                sb.Append("Hijacks: ").Append(hj.Charges).Append(cd > 0 ? "  cooldown " + UiKit.Clock(cd) : "  READY").Append('\n');
                var targets = _s.HijackTargets(h);
                for (int i = 0; i < targets.Count; i++)
                    sb.Append(i == h.HijackCursor ? "> " : "  ").Append(BodyChannels.DisplayName(targets[i])).Append(" (").Append(Who(_s.PublicDriver(targets[i]))).Append(")\n");
                sb.Append("Up/Down choose, ").Append(h.Device.ConfirmHint).Append(" hijack");
                if (info.HijackNote != null) sb.Append('\n').Append(info.HijackNote);
            }
            foreach (var o in info.Observations) sb.Append('\n').Append(o);
            return sb.ToString().TrimEnd();
        }
    }
}
