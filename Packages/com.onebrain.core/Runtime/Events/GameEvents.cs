using System.Collections.Generic;

namespace OneBrain.Core
{
    public enum AudienceKind
    {
        /// <summary>Every client in the match, active or spectating.</summary>
        Everyone = 0,
        /// <summary>Exactly one player.</summary>
        Player = 1,
        /// <summary>Eliminated/removed players only (separate spectator channel).</summary>
        Spectators = 2,
        /// <summary>Never leaves the authoritative server until results (replay / verification log).</summary>
        ServerOnly = 3,
    }

    public readonly struct Audience
    {
        public readonly AudienceKind Kind;
        public readonly PlayerId Player;

        private Audience(AudienceKind kind, PlayerId player) { Kind = kind; Player = player; }

        public static readonly Audience Everyone = new Audience(AudienceKind.Everyone, PlayerId.None);
        public static readonly Audience Spectators = new Audience(AudienceKind.Spectators, PlayerId.None);
        public static readonly Audience ServerOnly = new Audience(AudienceKind.ServerOnly, PlayerId.None);
        public static Audience To(PlayerId player) => new Audience(AudienceKind.Player, player);

        public override string ToString() => Kind == AudienceKind.Player ? "->" + Player : Kind.ToString();
    }

    /// <summary>
    /// Base type of everything the rules layer tells the outside world. The networking layer
    /// must route each event strictly by <see cref="Audience"/>; that single rule is what
    /// keeps hidden-role information off unauthorized clients.
    /// </summary>
    public abstract class GameEvent
    {
        /// <summary>Total server tick (wall-clock of the match, includes meetings).</summary>
        public int ServerTick;
        /// <summary>Active mission tick (paused during meetings).</summary>
        public int ActiveTick;
        public Audience Audience;

        public abstract string Describe();
        public override string ToString() => "[" + Audience + "] " + Describe();
    }

    /// <summary>Append-only event log with audience filtering helpers.</summary>
    public sealed class EventLog
    {
        private readonly List<GameEvent> _events = new List<GameEvent>();
        public IReadOnlyList<GameEvent> All => _events;

        public void Add(GameEvent e) => _events.Add(e);

        /// <summary>Events an active (non-spectating) player's client is allowed to receive.</summary>
        public static bool IsVisibleTo(GameEvent e, PlayerId player, bool isSpectator)
        {
            switch (e.Audience.Kind)
            {
                case AudienceKind.Everyone: return true;
                case AudienceKind.Player: return e.Audience.Player == player;
                case AudienceKind.Spectators: return isSpectator;
                default: return false;
            }
        }

        public IEnumerable<T> OfType<T>() where T : GameEvent
        {
            foreach (var e in _events) if (e is T t) yield return t;
        }
    }

    // ---------------------------------------------------------------- Phase / lifecycle

    public sealed class PhaseChangedEvent : GameEvent
    {
        public MatchPhase Phase;
        public override string Describe() => "Phase -> " + Phase;
    }

    public sealed class ChannelAssignmentsPublishedEvent : GameEvent
    {
        /// <summary>Public mapping of who owns which channel. Head/Torso may be unowned (automatic assistance).</summary>
        public Dictionary<BodyChannel, PlayerId> Owners = new Dictionary<BodyChannel, PlayerId>();
        public override string Describe()
        {
            var parts = new List<string>();
            foreach (var kv in Owners) parts.Add(BodyChannels.DisplayName(kv.Key) + "=" + kv.Value);
            return "Body assignments: " + string.Join(", ", parts);
        }
    }

    /// <summary>
    /// Private role briefing. Crew and Saboteur receive the same event type with the same
    /// number of objective lines so the UI cannot reveal the role by shape alone.
    /// </summary>
    public sealed class RoleBriefingEvent : GameEvent
    {
        public Role Role;
        public List<BodyChannel> Channels = new List<BodyChannel>();
        public List<string> Objectives = new List<string>();
        public override string Describe() => "Briefing: " + Role + " controlling " + string.Join("+", Channels) + " | " + string.Join("; ", Objectives);
    }

    public sealed class MatchEndedEvent : GameEvent
    {
        public MatchResult Result;
        public override string Describe() => "MATCH ENDED: " + Result;
    }

    // ---------------------------------------------------------------- Connections / control

    public sealed class PlayerConnectionEvent : GameEvent
    {
        public PlayerId Player;
        public ConnectionChange Change;
        public override string Describe() => Player + " " + Change;
    }

    public enum ConnectionChange { Lost, Restored, Departed }

    /// <summary>Public: a vacant channel was picked up or released by a teammate (or returned to assistance).</summary>
    public sealed class ChannelPilotChangedEvent : GameEvent
    {
        public BodyChannel Channel;
        public PlayerId Pilot; // None => automatic assistance
        public override string Describe() => BodyChannels.DisplayName(Channel) + " now " + (Pilot.IsValid ? "piloted by " + Pilot : "on automatic assistance");
    }

    // ---------------------------------------------------------------- Hijack (all private)

    /// <summary>Saboteur-only status update.</summary>
    public sealed class HijackStatusEvent : GameEvent
    {
        public bool Active;
        public BodyChannel Target;
        public int RemainingCharges;
        public int ActiveUntilTick;
        public string Note;
        public override string Describe() => (Active ? "Hijacking " + BodyChannels.DisplayName(Target) : "Hijack ended") + " (charges " + RemainingCharges + ")" + (Note != null ? " " + Note : "");
    }

    /// <summary>Victim-only notification. Deliberately has no attacker field.</summary>
    public sealed class ControlOverriddenEvent : GameEvent
    {
        public BodyChannel Channel;
        public bool Overridden; // true at start, false when control returns
        public override string Describe() => Overridden ? "Your " + BodyChannels.DisplayName(Channel) + " is being overridden!" : "Control of your " + BodyChannels.DisplayName(Channel) + " restored.";
    }

    /// <summary>Server-only ground-truth hijack record, revealed in results.</summary>
    public sealed class HijackRecordEvent : GameEvent
    {
        public HijackRecord Record;
        public override string Describe() => "HijackRecord " + Record;
    }

    // ---------------------------------------------------------------- Tasks / missions

    public sealed class TaskStateChangedEvent : GameEvent
    {
        public string TaskId;
        public TaskState State;
        public int StepsCompleted;
        public int StepCount;
        public override string Describe() => "Task " + TaskId + " -> " + State + " (" + StepsCompleted + "/" + StepCount + ")";
    }

    public sealed class SecretMissionUpdateEvent : GameEvent
    {
        public string MissionId;
        public SecretMissionState State;
        public string RewardNote;
        public override string Describe() => "Secret mission " + MissionId + " -> " + State + (RewardNote != null ? " (" + RewardNote + ")" : "");
    }

    // ---------------------------------------------------------------- Evidence / meetings

    public sealed class PrivateObservationEvent : GameEvent
    {
        public int IncidentId;
        public BodyChannel Channel;
        public bool YouWereInControl;
        public override string Describe() => "Private: during incident #" + IncidentId + " you " + (YouWereInControl ? "WERE" : "were NOT") + " in control of " + BodyChannels.DisplayName(Channel);
    }

    public sealed class MeetingBoardEvent : GameEvent
    {
        public int MeetingIndex;
        public List<Incident> Incidents = new List<Incident>();
        public List<InterferenceTrace> Traces = new List<InterferenceTrace>();
        public List<PlayerId> EligibleVoters = new List<PlayerId>();
        public List<PlayerId> Candidates = new List<PlayerId>();
        public int VotesRequired;
        public override string Describe() => "Meeting " + (MeetingIndex + 1) + " board: " + Incidents.Count + " incidents, " + Traces.Count + " traces, " + VotesRequired + " votes needed";
    }

    public sealed class VoteAcknowledgedEvent : GameEvent
    {
        public VoteChoice Choice;
        public override string Describe() => "Your vote: " + Choice;
    }

    public sealed class VoteResultEvent : GameEvent
    {
        public VoteOutcome Outcome;
        public override string Describe() => Outcome.ToString();
    }

    public sealed class PlayerEliminatedEvent : GameEvent
    {
        public PlayerId Player;
        public bool WasSaboteur;
        public override string Describe() => Player + " was removed and was " + (WasSaboteur ? "THE SABOTEUR" : "innocent");
    }

    public sealed class SaboteurDepartedEvent : GameEvent
    {
        public PlayerId Player;
        public override string Describe() => Player + " (the Saboteur) left the match. Continuing as cooperative, unranked.";
    }
}
