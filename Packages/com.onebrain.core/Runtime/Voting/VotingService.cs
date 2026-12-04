using System;
using System.Collections.Generic;
using System.Text;

namespace OneBrain.Core
{
    public readonly struct VoteChoice : IEquatable<VoteChoice>
    {
        public readonly PlayerId Target; // None => Skip
        private VoteChoice(PlayerId target) { Target = target; }
        public static readonly VoteChoice Skip = new VoteChoice(PlayerId.None);
        public static VoteChoice Against(PlayerId p) => new VoteChoice(p);
        public bool IsSkip => !Target.IsValid;
        public bool Equals(VoteChoice o) => Target == o.Target;
        public override bool Equals(object obj) => obj is VoteChoice o && Equals(o);
        public override int GetHashCode() => Target.GetHashCode();
        public override string ToString() => IsSkip ? "Skip" : "vote " + Target;
    }

    public enum VoteSubmitResult
    {
        Accepted = 0,
        NotVotingStage,
        NotEligibleVoter,
        InvalidCandidate,
        SelfVote,
        TooManyChanges,
    }

    [Serializable]
    public sealed class VoteOutcome
    {
        public int MeetingIndex;
        public int EligibleVoterCount;
        public int VotesRequired;
        public Dictionary<PlayerId, int> Tallies = new Dictionary<PlayerId, int>();
        public int SkipVotes;
        public int Abstentions;
        public PlayerId Eliminated = PlayerId.None;
        /// <summary>Filled in by the match once roles are checked.</summary>
        public bool EliminatedWasSaboteur;

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append("Meeting ").Append(MeetingIndex + 1).Append(" vote: ");
            foreach (var kv in Tallies) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
            sb.Append("skip=").Append(SkipVotes).Append(" abstain=").Append(Abstentions);
            sb.Append(" (need ").Append(VotesRequired).Append(") -> ");
            sb.Append(Eliminated.IsValid ? Eliminated + " removed (" + (EliminatedWasSaboteur ? "SABOTEUR" : "innocent") + ")" : "nobody removed");
            return sb.ToString();
        }
    }

    /// <summary>
    /// One meeting's ballot. The eligible voter list is frozen at meeting start; a candidate needs
    /// strictly more than half of that frozen count. Ties and pluralities remove nobody.
    /// </summary>
    public sealed class VotingService
    {
        private readonly BalanceConfig _config;
        private readonly HashSet<PlayerId> _eligibleVoters = new HashSet<PlayerId>();
        private readonly HashSet<PlayerId> _candidates = new HashSet<PlayerId>();
        private readonly Dictionary<PlayerId, VoteChoice> _votes = new Dictionary<PlayerId, VoteChoice>();
        private readonly Dictionary<PlayerId, int> _changes = new Dictionary<PlayerId, int>();

        public int MeetingIndex { get; private set; } = -1;
        public bool VotingOpen { get; private set; }
        public bool MeetingInProgress { get; private set; }
        public IReadOnlyCollection<PlayerId> EligibleVoters => _eligibleVoters;
        public IReadOnlyCollection<PlayerId> Candidates => _candidates;

        public VotingService(BalanceConfig config) { _config = config; }

        public static int VotesRequiredFor(int eligibleVoters) => eligibleVoters / 2 + 1;
        public int VotesRequired => VotesRequiredFor(_eligibleVoters.Count);

        public void BeginMeeting(int meetingIndex, IEnumerable<PlayerId> eligibleVoters, IEnumerable<PlayerId> candidates)
        {
            if (MeetingInProgress) throw new InvalidOperationException("Meeting already in progress");
            MeetingIndex = meetingIndex;
            MeetingInProgress = true;
            VotingOpen = false;
            _eligibleVoters.Clear(); _candidates.Clear(); _votes.Clear(); _changes.Clear();
            foreach (var v in eligibleVoters) _eligibleVoters.Add(v);
            foreach (var c in candidates) _candidates.Add(c);
        }

        public void OpenVoting()
        {
            if (!MeetingInProgress) throw new InvalidOperationException("No meeting");
            VotingOpen = true;
        }

        public VoteSubmitResult Submit(PlayerId voter, VoteChoice choice)
        {
            if (!MeetingInProgress || !VotingOpen) return VoteSubmitResult.NotVotingStage;
            if (!_eligibleVoters.Contains(voter)) return VoteSubmitResult.NotEligibleVoter;
            if (!choice.IsSkip)
            {
                if (choice.Target == voter) return VoteSubmitResult.SelfVote;
                if (!_candidates.Contains(choice.Target)) return VoteSubmitResult.InvalidCandidate;
            }
            _changes.TryGetValue(voter, out int n);
            if (n >= _config.MaxVoteChangesPerMeeting) return VoteSubmitResult.TooManyChanges;
            _changes[voter] = n + 1;
            _votes[voter] = choice; // latest valid vote wins
            return VoteSubmitResult.Accepted;
        }

        /// <summary>
        /// Closes voting. Any eligible voter without a recorded vote abstains (including players who
        /// disconnected without voting); a vote already cast by a now-disconnected player stands.
        /// </summary>
        public VoteOutcome Close()
        {
            if (!MeetingInProgress) throw new InvalidOperationException("No meeting");
            VotingOpen = false;
            MeetingInProgress = false;

            var outcome = new VoteOutcome { MeetingIndex = MeetingIndex, EligibleVoterCount = _eligibleVoters.Count, VotesRequired = VotesRequired };
            foreach (var c in _candidates) outcome.Tallies[c] = 0;
            foreach (var voter in _eligibleVoters)
            {
                if (!_votes.TryGetValue(voter, out var choice)) { outcome.Abstentions++; continue; }
                if (choice.IsSkip) outcome.SkipVotes++;
                else outcome.Tallies[choice.Target]++;
            }
            foreach (var kv in outcome.Tallies)
                if (kv.Value >= outcome.VotesRequired) { outcome.Eliminated = kv.Key; break; } // strict majority => at most one
            return outcome;
        }
    }
}
