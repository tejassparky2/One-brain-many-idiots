using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OneBrain.Core;
using OneBrain.Game.Rooms;
using OneBrain.Game.Sim;
using OneBrain.Godot.Body;
using OneBrain.Godot.FX;
using OneBrain.Godot.World;
using ChannelDrive = OneBrain.Godot.Body.ChannelDrive;

namespace OneBrain.Godot.Game
{
    public enum SessionMode { None, Attract, Practice, Match }

    /// <summary>A seat at a local (couch) match: a person on a device, or a bot.</summary>
    public sealed class LocalSeat
    {
        public string Name;
        public int Color;
        public bool IsBot;
        public LocalDevice Device;
        public PlayerId Id;
        public uint Sequence;
        public bool Peeking;
        public bool ForcePeek; // screenshots / tests
        public int VoteCursor;
        public int HijackCursor;
        public string Toast;
        public float ToastTime;
    }

    /// <summary>
    /// Hosts the playable world: the kitchen, the shared ragdoll body, camera and effects, and runs
    /// either Practice (one player, whole body), a couch Match (rules core + bots, 50 Hz rules tick,
    /// 60 Hz physics) or the title-screen attract loop.
    /// </summary>
    public partial class Session : Node3D
    {
        public const int TickRate = 50;
        private const float TickDt = 1f / TickRate;

        public SessionMode Mode { get; private set; }
        public Kitchen Kitchen;
        public ActiveRagdoll Body;
        public ChefLook Chef;
        public CameraRig Cam;
        public Fx Fx;
        public KitchenRules Rules;
        public PracticeBridge Practice;
        public MatchController Match;
        public MatchStats Stats;
        public bool WorldIsLive { get; private set; }
        public readonly List<LocalSeat> Seats = new List<LocalSeat>();
        public readonly FullBodyControl FullBody = new FullBodyControl();
        public float PracticeTime;
        public bool PracticeDone;
        public bool Paused;
        public bool ChaosEnabled = true;

        /// <summary>Tests: input for seats that are neither bots nor on a device.</summary>
        public Func<LocalSeat, int, Slot> ScriptedSlot;

        public event Action<GameEvent> RuleEvent;
        public event Action<WorldEvent> WorldEvent;
        public event Action<MatchResult> MatchEnded;
        public event Action PracticeCompleted;

        private readonly BotWalker _walker = new BotWalker();
        public bool BotsWalk = true;
        private readonly Dictionary<PlayerId, BotBrain> _bots = new Dictionary<PlayerId, BotBrain>();
        private readonly ChannelDrive[] _drives = new ChannelDrive[BodyChannels.Count];
        private float _acc, _dark;
        private int _logCursor;
        private ulong _seed;
        private bool _ended;
        private float _attractT;
        private float _sunEnergy = 1f;

        // ================================================================ setup

        public void BuildWorld(bool highQuality)
        {
            Look.Outlines = highQuality;
            Kitchen = new Kitchen { Name = "Kitchen" };
            AddChild(Kitchen);
            Kitchen.Build(highQuality);
            _sunEnergy = Kitchen.Sun.LightEnergy;
            Body = new ActiveRagdoll { Name = "Body" };
            AddChild(Body);
            Body.Build(Kitchen.P(KitchenLayout.Spawn), -Mathf.Pi / 2);
            Chef = new ChefLook { Name = "Chef" };
            AddChild(Chef);
            Chef.Dress(Body);
            Cam = new CameraRig { Name = "Camera", Target = Body.Pelvis };
            AddChild(Cam);
            Cam.Snap();
            Fx = new Fx { Name = "Fx", Camera = Cam };
            AddChild(Fx);
        }

        private void ResetWorld()
        {
            Rules?.Dispose();
            Rules = null;
            Kitchen.ResetProps();
            Body.Teleport(Kitchen.P(KitchenLayout.Spawn), -Mathf.Pi / 2);
            Cam.Snap();
            _acc = 0;
            _dark = 0;
        }

        public void StartAttract()
        {
            Stop();
            Mode = SessionMode.Attract;
            ResetWorld();
            Practice = new PracticeBridge();
            Rules = new KitchenRules(Kitchen, Body, Practice, 7) { ChaosEnabled = false };
            Cam.Cinematic = true;
            _attractT = 0;
        }

        public void StartPractice(LocalDevice device, bool chaos)
        {
            Stop();
            Mode = SessionMode.Practice;
            ResetWorld();
            FullBody.Device = device ?? new LocalDevice(DeviceKind.Keyboard);
            Practice = new PracticeBridge();
            Rules = new KitchenRules(Kitchen, Body, Practice, (ulong)DateTime.Now.Ticks) { ChaosEnabled = chaos };
            Cam.Cinematic = false;
            PracticeTime = 0;
            PracticeDone = false;
        }

        public void StartMatch(IEnumerable<LocalSeat> seats, MatchLength length, bool botsCanSabotage, bool chaos)
        {
            Stop();
            Mode = SessionMode.Match;
            ResetWorld();
            Cam.Cinematic = false;
            ChaosEnabled = chaos;
            Seats.Clear();
            Seats.AddRange(seats);
            _seed = (ulong)DateTime.Now.Ticks;
            int n = 0;
            foreach (var s in Seats) { s.Id = new PlayerId(n++); s.Sequence = 0; s.Peeking = false; s.VoteCursor = 0; }
            var slots = Seats.Select(s => new PlayerSlot(s.Id, s.Name, s.IsBot)).ToList();
            Match = new MatchController(Presets.For(length), KitchenCatastrophe.Create(), slots, _seed) { BotsMayBeSaboteur = botsCanSabotage };
            Stats = new MatchStats();
            _bots.Clear();
            foreach (var s in Seats) if (s.IsBot) _bots[s.Id] = new BotBrain(_seed + (ulong)s.Id.Value * 7919UL);
            foreach (var s in Seats) Match.ReportClientLoaded(s.Id); // everyone is on this machine
            WorldIsLive = false;
            _logCursor = 0;
            _ended = false;
        }

        public void Stop()
        {
            Rules?.Dispose();
            Rules = null;
            Match = null;
            Practice = null;
            Mode = SessionMode.None;
            Paused = false;
        }

        // ================================================================ queries for the UI

        public LocalSeat SeatOf(PlayerId id) => Seats.FirstOrDefault(s => s.Id == id);
        public Color ColorOf(PlayerId id) { var s = SeatOf(id); return s == null ? ChefLook.Unowned : Palette.Of(s.Color); }
        public string NameOf(PlayerId id) => SeatOf(id)?.Name ?? (id.IsValid ? "Player " + id.Value : "nobody");

        /// <summary>Channels a player drives right now, in slot order (a hijacked limb first, then owned, then piloted).</summary>
        public List<BodyChannel> ChannelsOf(PlayerId id)
        {
            var list = new List<BodyChannel>();
            if (Match == null) return list;
            var r = Match.Router;
            foreach (var c in BodyChannels.All) if (r.HijackerOf(c) == id) list.Add(c);
            foreach (var c in BodyChannels.All)
            {
                if (list.Contains(c)) continue;
                var e = r.GetEffective(c);
                if (e.Controller == id && e.Source != ControlSource.AutomaticAssist && e.Source != ControlSource.Frozen && r.OwnerOf(c) == id) list.Add(c);
            }
            foreach (var c in BodyChannels.All) if (!list.Contains(c) && r.PilotOf(c) == id) list.Add(c);
            return list;
        }

        /// <summary>The public driver of a channel: its pilot or owner. A hijack is invisible here.</summary>
        public PlayerId PublicDriver(BodyChannel c)
        {
            var r = Match.Router;
            if (r.PilotOf(c).IsValid) return r.PilotOf(c);
            var owner = r.OwnerOf(c);
            if (owner.IsValid && Match.Players.TryGet(owner, out var p) && p.IsActive) return owner;
            return PlayerId.None;
        }

        public bool IsSaboteur(LocalSeat s) => Match != null && Match.Players.TryGet(s.Id, out var p) && p.ServerRole == Role.Saboteur;

        public bool RecipeVisible()
        {
            if (Rules == null) return false;
            if (Mode == SessionMode.Match)
            {
                var head = Match.Router.GetEffective(BodyChannel.Head);
                if (!WorldIsLive) return false;
                if (head.Source == ControlSource.AutomaticAssist) return true;
            }
            return Rules.HeadLooksAt(KitchenLayout.RecipeCard);
        }

        public bool CustomerVisible()
        {
            if (Rules == null) return false;
            if (Mode == SessionMode.Match && Match.Router.GetEffective(BodyChannel.Head).Source == ControlSource.AutomaticAssist) return WorldIsLive;
            return Rules.HeadLooksAt(KitchenLayout.CustomerA) || Rules.HeadLooksAt(KitchenLayout.CustomerB);
        }

        public void Toast(LocalSeat s, string text) { s.Toast = text; s.ToastTime = 2.5f; }

        // ================================================================ per-frame meta input (match)

        public override void _Process(double delta)
        {
            float dt = (float)delta;
            if (Mode == SessionMode.Match && Match != null && !Paused) MatchMeta(dt);
            UpdateLook(dt);
        }

        private void MatchMeta(float dt)
        {
            var m = Match;
            foreach (var s in Seats)
            {
                s.ToastTime = Mathf.Max(0, s.ToastTime - dt);
                if (s.IsBot || s.Device == null) continue;
                var d = s.Device;
                s.Peeking = d.Down(Btn.Peek) || s.ForcePeek;
                if (!m.Players.TryGet(s.Id, out var me) || !me.IsActive) continue;

                if (m.IsSimulationRunning && d.Pressed(Btn.Pilot))
                {
                    var piloted = m.Router.PilotedChannelOf(s.Id);
                    if (piloted.HasValue) { m.ReleasePilot(s.Id); Toast(s, "Let go of the " + BodyChannels.DisplayName(piloted.Value)); }
                    else if (ChannelsOf(s.Id).Count >= 2) Toast(s, "Both of your sticks are busy");
                    else
                    {
                        var free = BodyChannels.All.Where(c => m.Router.IsVacant(c)).ToList();
                        if (free.Count == 0) Toast(s, "No vacant limb to pilot");
                        else
                        {
                            var r = m.RequestPilot(s.Id, free[0]);
                            Toast(s, r == PilotRequestResult.Accepted ? "Piloting the " + BodyChannels.DisplayName(free[0]) : "Can't pilot: " + r);
                        }
                    }
                }

                if (s.Peeking && m.Phase == MatchPhase.Gameplay && IsSaboteur(s))
                {
                    var targets = HijackTargets(s);
                    if (targets.Count > 0)
                    {
                        if (d.Pressed(Btn.Up)) s.HijackCursor = (s.HijackCursor + targets.Count - 1) % targets.Count;
                        if (d.Pressed(Btn.Down)) s.HijackCursor = (s.HijackCursor + 1) % targets.Count;
                        s.HijackCursor = Mathf.Clamp(s.HijackCursor, 0, targets.Count - 1);
                        if (d.Pressed(Btn.Confirm) || d.Pressed(Btn.Right))
                        {
                            var r = m.RequestHijack(s.Id, targets[s.HijackCursor]);
                            Toast(s, r == HijackRequestResult.Started ? "Hijacking the " + BodyChannels.DisplayName(targets[s.HijackCursor]) + "!" : "Hijack: " + r);
                        }
                    }
                }

                if (m.Phase == MatchPhase.Voting)
                {
                    var options = VoteOptions();
                    if (d.Pressed(Btn.Left)) s.VoteCursor = (s.VoteCursor + options.Count - 1) % options.Count;
                    if (d.Pressed(Btn.Right)) s.VoteCursor = (s.VoteCursor + 1) % options.Count;
                    s.VoteCursor = Mathf.Clamp(s.VoteCursor, 0, options.Count - 1);
                    if (d.Pressed(Btn.Confirm))
                    {
                        var target = options[s.VoteCursor];
                        var r = m.SubmitVote(s.Id, target.IsValid ? VoteChoice.Against(target) : VoteChoice.Skip);
                        Toast(s, r == VoteSubmitResult.Accepted ? "Voted " + (target.IsValid ? NameOf(target) : "skip") : "Vote: " + r);
                    }
                }
            }
        }

        public List<BodyChannel> HijackTargets(LocalSeat s)
            => BodyChannels.All.Where(c =>
            {
                var e = Match.Router.GetEffective(c);
                return (e.Source == ControlSource.Owner || e.Source == ControlSource.Pilot) && e.Controller != s.Id;
            }).ToList();

        /// <summary>Vote targets: every candidate, then Skip (PlayerId.None).</summary>
        public List<PlayerId> VoteOptions()
        {
            var list = Match.Voting.Candidates.OrderBy(p => p.Value).ToList();
            list.Add(PlayerId.None);
            return list;
        }

        public bool HasVoted(PlayerId id) => Match.Log.OfType<VoteAcknowledgedEvent>().Any(e => e.Audience.Player == id && e.ServerTick >= Match.PhaseEndsAtServerTick - Match.Config.ToTicks(Match.Config.VotingSeconds));

        // ================================================================ physics + rules

        public override void _PhysicsProcess(double delta)
        {
            if (Mode == SessionMode.None || Paused) return;
            float dt = (float)delta;
            _acc += dt;
            int guard = 0;
            while (_acc >= TickDt && guard++ < 6)
            {
                _acc -= TickDt;
                RulesTick();
            }
            FillDrives(dt);
            Body.Drive(_drives, dt, Kitchen.Surface, Kitchen.ReachSurface);
        }

        private void FillDrives(float dt)
        {
            for (int i = 0; i < _drives.Length; i++) _drives[i] = new ChannelDrive { Human = false };
            switch (Mode)
            {
                case SessionMode.Practice:
                    FullBody.Fill(_drives, Body, Cam, GetViewport());
                    break;
                case SessionMode.Attract:
                    Attract(dt);
                    break;
                case SessionMode.Match:
                    if (Match == null) break;
                    bool frozen = !Match.IsSimulationRunning;
                    foreach (var c in BodyChannels.All)
                    {
                        var e = Match.Router.GetEffective(c);
                        bool human = e.Source == ControlSource.Owner || e.Source == ControlSource.Pilot || e.Source == ControlSource.Hijacker;
                        _drives[(int)c] = new ChannelDrive { Human = human && !frozen, Idle = e.Idle, Frozen = frozen, Input = e.Input };
                    }
                    // crew bots that own a leg walk it toward the next job (hands always stay human)
                    if (BotsWalk && !frozen && Rules != null && Match.Phase == MatchPhase.Gameplay)
                    {
                        Vector2? step = null;
                        foreach (var c in new[] { BodyChannel.LeftLeg, BodyChannel.RightLeg })
                        {
                            var e = Match.Router.GetEffective(c);
                            var owner = Match.Router.OwnerOf(c);
                            if (e.Source != ControlSource.AutomaticAssist || !owner.IsValid || !Match.Players.TryGet(owner, out var op) || !op.IsBot || !op.IsActive) continue;
                            step ??= _walker.Steer(Body, Kitchen.Crowd, Rules.WalkGoal(), dt);
                            _drives[(int)c] = new ChannelDrive { Human = true, Input = new ChannelInput { AxisX = step.Value.X, AxisY = step.Value.Y } };
                        }
                    }
                    break;
            }
        }

        private void RulesTick()
        {
            if (Mode == SessionMode.Match) { MatchTick(); return; }
            if (Rules == null) return;
            var drives = (ChannelDrive[])_drives.Clone();
            Rules.Step(TickDt, drives);
            foreach (var e in Rules.Events) WorldEvent?.Invoke(e);
            Rules.Events.Clear();
            if (Mode == SessionMode.Practice && !PracticeDone)
            {
                PracticeTime += TickDt;
                if (Practice.AllDone) { PracticeDone = true; PracticeCompleted?.Invoke(); }
            }
        }

        private void MatchTick()
        {
            var m = Match;
            if (m == null) return;
            // 1. local inputs: each person's sticks feed the channels they drive
            if (m.IsSimulationRunning)
                foreach (var s in Seats)
                {
                    if (s.IsBot || (s.Device == null && ScriptedSlot == null) || !m.Players.TryGet(s.Id, out var me) || !me.IsActive) continue;
                    var mine = ChannelsOf(s.Id);
                    for (int k = 0; k < mine.Count && k < 2; k++)
                    {
                        var slot = s.Device == null ? ScriptedSlot(s, k) : s.Peeking ? new Slot() : s.Device.Read(k);
                        m.SubmitInput(new InputPacket
                        {
                            Sender = s.Id, Epoch = me.SessionEpoch, Sequence = ++s.Sequence, Channel = mine[k],
                            AxisX = slot.Axis.X, AxisY = slot.Axis.Y, Grab = slot.Grab, Action = slot.Action,
                        });
                    }
                }
            // 2. bots
            foreach (var kv in _bots) if (m.Players.TryGet(kv.Key, out var bot)) kv.Value.Act(bot, m, null);
            // 3. rules
            m.Tick();
            // 4. world lifecycle: practice kitchen during warm-up, a fresh one when the mission starts
            if (m.Phase == MatchPhase.Warmup && Rules == null)
                Rules = new KitchenRules(Kitchen, Body, new MatchBridge(m), _seed ^ 0x5eed) { ChaosEnabled = false };
            if (m.Phase == MatchPhase.Gameplay && !WorldIsLive)
            {
                ResetWorld();
                Rules = new KitchenRules(Kitchen, Body, new MatchBridge(m), _seed) { ChaosEnabled = ChaosEnabled };
                WorldIsLive = true;
            }
            // 5. kitchen rules on the physics state
            if (m.IsSimulationRunning && Rules != null)
            {
                var drives = (ChannelDrive[])_drives.Clone();
                Rules.Step(TickDt, drives);
                foreach (var e in Rules.Events)
                {
                    if (WorldIsLive) Stats.Record(e, m.Router, m.ActiveTick / (float)TickRate, m.Config.MissionDurationSeconds);
                    WorldEvent?.Invoke(e);
                }
                Rules.Events.Clear();
            }
            // 6. rule events for the HUD
            var log = m.Log.All;
            for (; _logCursor < log.Count; _logCursor++) RuleEvent?.Invoke(log[_logCursor]);
            if (m.Phase == MatchPhase.Results && !_ended) { _ended = true; MatchEnded?.Invoke(m.Result); }
        }

        // ================================================================ title-screen demo

        private static readonly Vector3[] Waypoints = { new Vector3(3.4f, 0, 1.6f), new Vector3(6.4f, 0, 1.6f), new Vector3(8.4f, 0, 1.6f), new Vector3(5.9f, 0, 5.3f), new Vector3(2.4f, 0, 5.5f) };
        private int _wp;

        private void Attract(float dt)
        {
            _attractT += dt;
            var p = Body.PelvisPos;
            var target = Waypoints[_wp];
            var d = new Vector2(target.X - p.X, target.Z - p.Z);
            if (d.Length() < 0.4f) { _wp = (_wp + 1) % Waypoints.Length; }
            var walk = d.Length() > 0.4f && (_attractT % 9f) < 6.5f ? d.Normalized() * 0.7f : Vector2.Zero;
            ChannelDrive D(Vector2 a, bool g = false) => new ChannelDrive { Human = true, Input = new ChannelInput { AxisX = a.X, AxisY = a.Y, Grab = g } };
            _drives[(int)BodyChannel.LeftLeg] = D(walk);
            _drives[(int)BodyChannel.RightLeg] = D(walk);
            float wave = _attractT % 9f;
            if (wave > 6.5f)
            {
                // stop and wave at the camera
                _drives[(int)BodyChannel.Torso] = D(new Vector2(0, 1));
                _drives[(int)BodyChannel.Head] = D(new Vector2(0, 1));
                _drives[(int)BodyChannel.RightArm] = D(new Vector2(0.5f + Mathf.Sin(_attractT * 9f) * 0.4f, 0.6f));
            }
        }

        // ================================================================ looks: limb colours, recipe, lights

        private void UpdateLook(float dt)
        {
            if (Body == null || Chef == null) return;
            var colors = new Color?[BodyChannels.Count];
            var highlight = new bool[BodyChannels.Count];
            if (Mode == SessionMode.Match && Match != null)
            {
                foreach (var c in BodyChannels.All)
                {
                    var who = PublicDriver(c);
                    colors[(int)c] = who.IsValid ? ColorOf(who) : (Color?)null;
                }
                foreach (var s in Seats)
                    if (s.Peeking)
                        foreach (var c in BodyChannels.All) if (Match.Router.OwnerOf(c) == s.Id || Match.Router.PilotOf(c) == s.Id) highlight[(int)c] = true;
            }
            else
            {
                var practice = new Color("#ff6b6b");
                for (int i = 0; i < colors.Length; i++) colors[i] = Mode == SessionMode.Practice ? practice : new Color(Palette.Players[i]);
            }
            Chef.SetColors(colors, highlight);

            if (Rules != null)
            {
                Rules.ShowRecipe(RecipeVisible());
                bool serving = Practice != null ? Practice.TaskState("serve_customer") != TaskState.Locked && Practice.TaskState("serve_customer") != TaskState.Completed
                    : Match != null && (Match.Tasks.Get("serve_customer")?.State ?? TaskState.Locked) is var st && st != TaskState.Locked && st != TaskState.Completed;
                bool seen = CustomerVisible();
                for (int i = 0; i < 2; i++) Kitchen.Customers[i].SetWaiting(serving, seen && Rules.CorrectCustomer == i);
                _dark = Mathf.MoveToward(_dark, Rules.Dark ? 1f : 0f, dt * 2.5f);
            }
            else _dark = Mathf.MoveToward(_dark, 0f, dt * 2.5f);
            Kitchen.Sun.LightEnergy = _sunEnergy * (1f - 0.92f * _dark);
            if (Kitchen.Env?.Environment != null) Kitchen.Env.Environment.AmbientLightEnergy = 0.65f * (1f - 0.8f * _dark);
        }
    }
}
