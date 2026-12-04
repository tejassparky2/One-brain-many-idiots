using System;
using System.Collections.Generic;
using System.Text;

namespace OneBrain.Core
{
    public enum MatchPhase
    {
        Loading = 0,
        RoleAssignment,
        Warmup,
        Gameplay,
        Discussion,
        Voting,
        Resolution,
        Results,
    }

    public enum MatchOutcome
    {
        CrewVictory = 0,
        SaboteurVictory,
        /// <summary>Saboteur left and the timer ran out: technical, unranked, no winner.</summary>
        NoContest,
        /// <summary>Interrupted (host left, not enough players).</summary>
        Aborted,
    }

    public enum MatchEndReason
    {
        AllTasksCompleted = 0,
        MissionTimerExpired,
        SaboteurDeparted,
        HostLeft,
        NotEnoughPlayers,
    }

    [Serializable]
    public sealed class MatchResult
    {
        public MatchOutcome Outcome;
        public MatchEndReason Reason;
        public bool Ranked;
        public Team WinningTeam;
        public PlayerId Saboteur;
        public bool SaboteurIdentified;
        public bool SaboteurDeparted;
        public int ActiveTicks;
        public int ServerTicks;
        public int RequiredTasksCompleted;
        public int RequiredTasks;
        public int SabotageScore;
        public List<HijackRecord> Hijacks = new List<HijackRecord>();
        public List<VoteOutcome> Votes = new List<VoteOutcome>();
        public List<string> SecretMissionResults = new List<string>();

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append(Outcome).Append(" (").Append(Reason).Append(Ranked ? ", ranked" : ", unranked").Append(") ");
            sb.Append("saboteur=").Append(Saboteur).Append(SaboteurIdentified ? " [identified]" : "").Append(SaboteurDeparted ? " [departed]" : "");
            sb.Append(" tasks ").Append(RequiredTasksCompleted).Append('/').Append(RequiredTasks);
            sb.Append(" hijacks=").Append(Hijacks.Count);
            return sb.ToString();
        }
    }

    public struct PlayerSlot
    {
        public PlayerId Id;
        public string Name;
        public bool IsBot;
        public PlayerSlot(PlayerId id, string name, bool isBot = false) { Id = id; Name = name; IsBot = isBot; }
    }

    public enum PilotRequestResult { Accepted = 0, WrongPhase, NotActive, ChannelNotVacant, ChannelTaken, AlreadyPiloting }

    /// <summary>
    /// Authoritative match state machine:
    /// Loading -> RoleAssignment -> Warmup -> Gameplay -> (Discussion -> Voting -> Resolution -> Gameplay)* -> Results.
    /// Driven by a fixed-rate <see cref="Tick"/> from the server loop. Physics/trigger code on the
    /// server reports facts via the Report* methods; clients only ever reach the Submit*/Request* entry points.
    /// </summary>
    public sealed class MatchController
    {
        public readonly BalanceConfig Config;
        public readonly MapDefinition Map;
        public readonly PlayerRegistry Players = new PlayerRegistry();
        public readonly BodyInputRouter Router;
        public readonly HijackService Hijack;
        public readonly EvidenceService Evidence;
        public readonly SabotageMissionService Missions;
        public readonly TaskManager Tasks;
        public readonly VotingService Voting;
        public readonly EventLog Log = new EventLog();

        private readonly DeterministicRandom _roleRng, _channelRng, _missionRng;
        private readonly RoleHistory _history;
        private readonly HashSet<PlayerId> _loaded = new HashSet<PlayerId>();
        private readonly Dictionary<PlayerId, RoleBriefingEvent> _briefings = new Dictionary<PlayerId, RoleBriefingEvent>();
        private readonly List<VoteOutcome> _votes = new List<VoteOutcome>();
        private readonly int[] _meetingTicks;

        public MatchPhase Phase { get; private set; } = MatchPhase.Loading;
        public int ServerTick { get; private set; }
        public int ActiveTick { get; private set; }
        public int PhaseEndsAtServerTick { get; private set; }
        public int MeetingSlotsPassed { get; private set; }
        public int NextMeetingIndex { get; private set; }
        public bool MeetingsCancelled { get; private set; }
        public bool SaboteurIdentified { get; private set; }
        public bool SaboteurDeparted { get; private set; }
        public MatchResult Result { get; private set; }
        /// <summary>Room option: when false, only humans can be dealt the Saboteur role. Set before roles are assigned.</summary>
        public bool BotsMayBeSaboteur { get; set; } = true;

        public int MissionTicksRemaining => Math.Max(0, Config.MissionTicks - ActiveTick);
        /// <summary>Whether server physics should step and accept body input.</summary>
        public bool IsSimulationRunning => Phase == MatchPhase.Gameplay || Phase == MatchPhase.Warmup;

        public MatchController(BalanceConfig config, MapDefinition map, IReadOnlyList<PlayerSlot> players, ulong seed, RoleHistory history = null)
        {
            var errors = config.Validate();
            if (errors.Count > 0) throw new ArgumentException("Invalid balance config: " + string.Join(" ", errors));
            if (players.Count < RoleAssignmentService.MinPlayers || players.Count > RoleAssignmentService.MaxPlayers)
                throw new ArgumentException("Social deduction mode needs 4-6 players.");

            Config = config.Clone();
            Map = map;
            _history = history;
            foreach (var p in players)
            {
                Players.Add(p.Id, p.Name, p.IsBot);
                if (p.IsBot) _loaded.Add(p.Id);
            }

            var root = new DeterministicRandom(seed);
            _roleRng = root.Fork(1);
            _channelRng = root.Fork(2);
            _missionRng = root.Fork(3);
            var evidenceRng = root.Fork(4);

            Router = new BodyInputRouter(Players, Config);
            Hijack = new HijackService(Config, Players, Router, Emit);
            Tasks = new TaskManager(Config, map.Tasks, Emit);
            Evidence = new EvidenceService(Config, Players, Router, evidenceRng, Emit);
            Missions = new SabotageMissionService(Config, Players, Router, Hijack, Emit);
            Voting = new VotingService(Config);
            Hijack.HijackStarted += Evidence.OnHijackStarted;

            _meetingTicks = new int[Config.MeetingTimesSeconds.Length];
            for (int i = 0; i < _meetingTicks.Length; i++) _meetingTicks[i] = Config.ToTicks(Config.MeetingTimesSeconds[i]);

            SetPhase(MatchPhase.Loading, Config.LoadingTimeoutSeconds);
        }

        private void Emit(GameEvent e)
        {
            e.ServerTick = ServerTick;
            e.ActiveTick = ActiveTick;
            Log.Add(e);
        }

        private void SetPhase(MatchPhase phase, float durationSeconds)
        {
            Phase = phase;
            PhaseEndsAtServerTick = ServerTick + Config.ToTicks(durationSeconds);
            Router.SetInputsEnabled(phase == MatchPhase.Gameplay || phase == MatchPhase.Warmup);
            Emit(new PhaseChangedEvent { Audience = Audience.Everyone, Phase = phase });
        }

        // =============================================================== main loop

        public void Tick()
        {
            if (Phase == MatchPhase.Results) return;
            ServerTick++;
            Router.SetClock(ServerTick, ActiveTick);
            UpdateConnections();
            if (Phase == MatchPhase.Results) return;

            switch (Phase)
            {
                case MatchPhase.Loading:
                    if (ServerTick >= PhaseEndsAtServerTick) LoadingTimedOut();
                    break;
                case MatchPhase.RoleAssignment:
                    if (ServerTick >= PhaseEndsAtServerTick) SetPhase(MatchPhase.Warmup, Config.WarmupSeconds);
                    break;
                case MatchPhase.Warmup:
                    if (ServerTick >= PhaseEndsAtServerTick) EnterGameplay();
                    break;
                case MatchPhase.Gameplay:
                    GameplayTick();
                    break;
                case MatchPhase.Discussion:
                    if (ServerTick >= PhaseEndsAtServerTick)
                    {
                        SetPhase(MatchPhase.Voting, Config.VotingSeconds);
                        Voting.OpenVoting();
                    }
                    break;
                case MatchPhase.Voting:
                    if (ServerTick >= PhaseEndsAtServerTick) ResolveVote();
                    break;
                case MatchPhase.Resolution:
                    if (ServerTick >= PhaseEndsAtServerTick) SetPhase(MatchPhase.Gameplay, 0f);
                    break;
            }
        }

        private void GameplayTick()
        {
            // 1. Fold in everything physics reported since the last tick.
            Tasks.Update(ActiveTick, MeetingSlotsPassed);
            Missions.Update(Tasks);

            // 2. Crew victory is evaluated before the clock can expire on this tick.
            if (Tasks.AllRequiredCompleted) { End(MatchOutcome.CrewVictory, MatchEndReason.AllTasksCompleted); return; }

            // 3. Advance the active mission clock.
            Hijack.Tick(ActiveTick);
            ActiveTick++;
            Router.SetClock(ServerTick, ActiveTick);

            // 4. Timeout.
            if (ActiveTick >= Config.MissionTicks)
            {
                if (SaboteurDeparted) End(MatchOutcome.NoContest, MatchEndReason.SaboteurDeparted);
                else End(MatchOutcome.SaboteurVictory, MatchEndReason.MissionTimerExpired);
                return;
            }

            // 5. Scheduled meetings (skipped slots still count toward gates).
            while (NextMeetingIndex < _meetingTicks.Length && ActiveTick >= _meetingTicks[NextMeetingIndex])
            {
                if (MeetingsCancelled) { NextMeetingIndex++; MeetingSlotsPassed++; continue; }
                StartMeeting();
                break;
            }
        }

        // =============================================================== loading / roles

        public void ReportClientLoaded(PlayerId player)
        {
            if (Phase != MatchPhase.Loading || !Players.Contains(player)) return;
            _loaded.Add(player);
            if (_loaded.Count == Players.Count) EnterRoleAssignment();
        }

        private void LoadingTimedOut()
        {
            foreach (var p in Players.All)
                if (!_loaded.Contains(p.Id) && p.Connected) { p.Connected = false; p.DisconnectedAtServerTick = ServerTick; }
            int loaded = 0;
            foreach (var p in Players.All) if (p.Connected) loaded++;
            if (loaded < RoleAssignmentService.MinPlayers) { End(MatchOutcome.Aborted, MatchEndReason.NotEnoughPlayers); return; }
            EnterRoleAssignment();
        }

        private void EnterRoleAssignment()
        {
            var ids = new List<PlayerId>();
            var eligible = new List<PlayerId>();
            foreach (var p in Players.All)
            {
                ids.Add(p.Id);
                if (BotsMayBeSaboteur || !p.IsBot) eligible.Add(p.Id);
            }
            if (eligible.Count == 0) eligible = ids;

            var saboteur = RoleAssignmentService.PickSaboteur(eligible, _history, _roleRng);
            Players.Get(saboteur).Role = Role.Saboteur;

            var channels = RoleAssignmentService.AssignChannels(ids, _channelRng);
            foreach (var kv in channels) Players.Get(kv.Key).AssignedChannels.AddRange(kv.Value);
            Router.AssignOwners(channels);

            var published = new ChannelAssignmentsPublishedEvent { Audience = Audience.Everyone };
            foreach (var ch in BodyChannels.All) published.Owners[ch] = Router.OwnerOf(ch);

            Missions.Assign(Map.Id, Map.SecretMissions, Tasks, _missionRng);

            SetPhase(MatchPhase.RoleAssignment, Config.RoleRevealSeconds);
            Emit(published);

            int lines = Config.SecretMissionsPerMatch;
            foreach (var p in Players.All)
            {
                var b = new RoleBriefingEvent { Audience = Audience.To(p.Id), Role = p.Role };
                b.Channels.AddRange(p.AssignedChannels);
                if (p.Role == Role.Saboteur)
                {
                    b.Objectives.Add("Stop the crew finishing before time runs out. Stay unsuspected.");
                    for (int i = 0; i < lines; i++)
                        b.Objectives.Add(i < Missions.Missions.Count ? Missions.Missions[i].Definition.Description : "Create a convincing accident.");
                }
                else
                {
                    b.Objectives.Add("Finish every task before time runs out. Find the Saboteur.");
                    for (int i = 0; i < lines; i++)
                        b.Objectives.Add(Map.CrewPersonalChallenges.Count > 0 ? Map.CrewPersonalChallenges[(p.Id.Value + i) % Map.CrewPersonalChallenges.Count] : "Help your team.");
                }
                _briefings[p.Id] = b;
                Emit(b);
            }
        }

        private void EnterGameplay()
        {
            SetPhase(MatchPhase.Gameplay, 0f);
            Tasks.Update(ActiveTick, MeetingSlotsPassed);
            Missions.Update(Tasks);
        }

        // =============================================================== meetings

        private void StartMeeting()
        {
            Hijack.Cancel(HijackEndReason.MeetingStarted, ActiveTick);

            var voters = new List<PlayerId>();
            var candidates = new List<PlayerId>();
            foreach (var p in Players.All)
            {
                if (p.IsActive) voters.Add(p.Id);
                if (p.InMatch) candidates.Add(p.Id);
            }
            Voting.BeginMeeting(NextMeetingIndex, voters, candidates);
            SetPhase(MatchPhase.Discussion, Config.DiscussionSeconds);

            var board = new MeetingBoardEvent { Audience = Audience.Everyone, MeetingIndex = NextMeetingIndex, VotesRequired = Voting.VotesRequired };
            board.EligibleVoters.AddRange(voters);
            board.Candidates.AddRange(candidates);
            Evidence.FillBoard(board);
            Emit(board);
        }

        private void ResolveVote()
        {
            var outcome = Voting.Close();
            if (outcome.Eliminated.IsValid) outcome.EliminatedWasSaboteur = Players.IsSaboteur(outcome.Eliminated);
            _votes.Add(outcome);
            NextMeetingIndex++;
            MeetingSlotsPassed++;
            SetPhase(MatchPhase.Resolution, Config.ResolutionSeconds);
            Emit(new VoteResultEvent { Audience = Audience.Everyone, Outcome = outcome });
            if (outcome.Eliminated.IsValid) Eliminate(outcome.Eliminated);
        }

        private void Eliminate(PlayerId id)
        {
            var p = Players.Get(id);
            p.Eliminated = true;
            Router.ClearPilotsOf(id);
            Router.RefreshAll();
            bool wasSaboteur = p.Role == Role.Saboteur;
            Emit(new PlayerEliminatedEvent { Audience = Audience.Everyone, Player = id, WasSaboteur = wasSaboteur });
            foreach (var ch in p.AssignedChannels) Emit(new ChannelPilotChangedEvent { Audience = Audience.Everyone, Channel = ch, Pilot = PlayerId.None });
            if (wasSaboteur)
            {
                SaboteurIdentified = true;
                Hijack.Disable(HijackEndReason.SaboteurRemoved, ActiveTick);
                Missions.Disable();
                MeetingsCancelled = true; // no hidden traitor left
            }
        }

        // =============================================================== client entry points

        public InputRejection SubmitInput(InputPacket packet)
        {
            if (Phase == MatchPhase.Results) return InputRejection.InputsDisabled;
            return Router.Submit(packet);
        }

        public HijackRequestResult RequestHijack(PlayerId requester, BodyChannel target)
        {
            if (Phase == MatchPhase.Results) return HijackRequestResult.WrongPhase;
            return Hijack.TryStart(requester, target, ActiveTick, Phase == MatchPhase.Gameplay);
        }

        public VoteSubmitResult SubmitVote(PlayerId voter, VoteChoice choice)
        {
            if (Phase != MatchPhase.Voting) return VoteSubmitResult.NotVotingStage;
            var r = Voting.Submit(voter, choice);
            if (r == VoteSubmitResult.Accepted) Emit(new VoteAcknowledgedEvent { Audience = Audience.To(voter), Choice = choice });
            return r;
        }

        public PilotRequestResult RequestPilot(PlayerId player, BodyChannel channel)
        {
            if (!IsSimulationRunning) return PilotRequestResult.WrongPhase;
            if (!Players.TryGet(player, out var s) || !s.IsActive) return PilotRequestResult.NotActive;
            if (!Router.IsVacant(channel)) return PilotRequestResult.ChannelNotVacant;
            var current = Router.PilotOf(channel);
            if (current.IsValid && current != player) return PilotRequestResult.ChannelTaken;
            if (current == player) return PilotRequestResult.Accepted;
            if (Router.PilotedChannelOf(player).HasValue) return PilotRequestResult.AlreadyPiloting;
            Router.SetPilot(channel, player);
            Emit(new ChannelPilotChangedEvent { Audience = Audience.Everyone, Channel = channel, Pilot = player });
            return PilotRequestResult.Accepted;
        }

        public void ReleasePilot(PlayerId player)
        {
            var ch = Router.PilotedChannelOf(player);
            if (!ch.HasValue || Phase == MatchPhase.Results) return;
            Router.SetPilot(ch.Value, PlayerId.None);
            Emit(new ChannelPilotChangedEvent { Audience = Audience.Everyone, Channel = ch.Value, Pilot = PlayerId.None });
        }

        // =============================================================== server physics reports

        public TaskReportResult ReportTaskStep(string taskId, int stepIndex)
        {
            if (Phase != MatchPhase.Gameplay) return TaskReportResult.NotActive;
            return Tasks.ReportStep(taskId, stepIndex, ActiveTick);
        }

        public TaskReportResult ReportTaskSetback(string taskId)
        {
            if (Phase != MatchPhase.Gameplay) return TaskReportResult.NotActive;
            return Tasks.ReportSetback(taskId, ActiveTick);
        }

        /// <summary>Records a confirmed physical incident. Returns null if outside active gameplay.</summary>
        public Incident ReportPhysicalEvent(PhysicalEvent evt)
        {
            if (Phase != MatchPhase.Gameplay) return null;
            var inc = Evidence.RecordIncident(evt, ActiveTick);
            Missions.OnPhysicalEvent(evt, ActiveTick);
            return inc;
        }

        // =============================================================== connections

        public void OnPlayerDisconnected(PlayerId id)
        {
            if (Phase == MatchPhase.Results || !Players.TryGet(id, out var p) || !p.InMatch || !p.Connected) return;
            p.Connected = false;
            p.DisconnectedAtServerTick = ServerTick;
            if (p.Role == Role.Saboteur)
            {
                Hijack.Cancel(HijackEndReason.SaboteurDisconnected, ActiveTick);
                Hijack.Suspended = true;
            }
            else if (Hijack.Active != null && Hijack.Active.Victim == id)
            {
                Hijack.Cancel(HijackEndReason.VictimUnavailable, ActiveTick);
            }
            Router.ClearPilotsOf(id);
            Router.RefreshAll();
            Emit(new PlayerConnectionEvent { Audience = Audience.Everyone, Player = id, Change = ConnectionChange.Lost });
        }

        /// <summary>
        /// Verified reconnection (transport already authenticated the identity). Returns the new
        /// session epoch the client must stamp on inputs, or -1 if the slot cannot be resumed.
        /// </summary>
        public int OnPlayerReconnected(PlayerId id)
        {
            if (Phase == MatchPhase.Results || !Players.TryGet(id, out var p) || p.Connected || !p.InMatch) return -1;
            p.Connected = true;
            p.DisconnectedAtServerTick = -1;
            p.SessionEpoch++;
            Router.ResetSequence(id);
            Router.RefreshAll();
            if (p.Role == Role.Saboteur) Hijack.Suspended = false;
            Emit(new PlayerConnectionEvent { Audience = Audience.Everyone, Player = id, Change = ConnectionChange.Restored });
            if (_briefings.TryGetValue(id, out var b))
            {
                var copy = new RoleBriefingEvent { Audience = Audience.To(id), Role = b.Role };
                copy.Channels.AddRange(b.Channels);
                copy.Objectives.AddRange(b.Objectives);
                Emit(copy);
            }
            return p.SessionEpoch;
        }

        private void UpdateConnections()
        {
            int grace = Config.ToTicks(Config.ReconnectGraceSeconds);
            foreach (var p in Players.All)
            {
                if (p.Connected || !p.InMatch || p.DisconnectedAtServerTick < 0) continue;
                if (ServerTick - p.DisconnectedAtServerTick < grace) continue;
                p.Departed = true;
                Router.RefreshAll();
                if (p.Role == Role.Saboteur && !p.Eliminated)
                {
                    SaboteurDeparted = true;
                    Hijack.Disable(HijackEndReason.SaboteurDisconnected, ActiveTick);
                    Missions.Disable();
                    MeetingsCancelled = true;
                    Emit(new SaboteurDepartedEvent { Audience = Audience.Everyone, Player = p.Id });
                }
                else Emit(new PlayerConnectionEvent { Audience = Audience.Everyone, Player = p.Id, Change = ConnectionChange.Departed });
            }

            if (Phase == MatchPhase.Loading) return;
            int crewLeft = 0, humansLeft = 0;
            foreach (var p in Players.All)
            {
                if (p.InMatch && p.Role == Role.Crew) crewLeft++;
                if (p.InMatch && !p.IsBot) humansLeft++;
            }
            if (crewLeft == 0 || humansLeft == 0) End(MatchOutcome.Aborted, MatchEndReason.NotEnoughPlayers);
        }

        /// <summary>Host left without migration, or any other unrecoverable interruption.</summary>
        public void Abort(MatchEndReason reason) => End(MatchOutcome.Aborted, reason);

        // =============================================================== results

        private void End(MatchOutcome outcome, MatchEndReason reason)
        {
            if (Phase == MatchPhase.Results) return; // results trigger exactly once
            Hijack.Cancel(HijackEndReason.MatchEnded, ActiveTick);
            if (Voting.MeetingInProgress) Voting.Close();

            var sab = Players.Saboteur;
            var r = new MatchResult
            {
                Outcome = outcome,
                Reason = reason,
                Ranked = (outcome == MatchOutcome.CrewVictory || outcome == MatchOutcome.SaboteurVictory) && !SaboteurDeparted,
                WinningTeam = outcome == MatchOutcome.CrewVictory ? Team.Crew : outcome == MatchOutcome.SaboteurVictory ? Team.Saboteur : Team.None,
                Saboteur = sab != null ? sab.Id : PlayerId.None,
                SaboteurIdentified = SaboteurIdentified,
                SaboteurDeparted = SaboteurDeparted,
                ActiveTicks = ActiveTick,
                ServerTicks = ServerTick,
                RequiredTasksCompleted = Tasks.RequiredCompletedCount,
                RequiredTasks = Tasks.RequiredCount,
                SabotageScore = Missions.SabotageScore,
            };
            r.Hijacks.AddRange(Hijack.History);
            r.Votes.AddRange(_votes);
            foreach (var m in Missions.Missions) r.SecretMissionResults.Add(m.Definition.Id + ": " + m.State);
            Result = r;

            if (sab != null && _history != null && outcome != MatchOutcome.Aborted) _history.Record(sab.Id);

            SetPhase(MatchPhase.Results, 0f);
            Emit(new MatchEndedEvent { Audience = Audience.Everyone, Result = r });
        }
    }
}
