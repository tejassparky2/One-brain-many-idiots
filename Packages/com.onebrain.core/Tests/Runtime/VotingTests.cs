using System.Collections.Generic;
using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    public class VotingTests
    {
        [TestCase(4, 3)]
        [TestCase(5, 3)]
        [TestCase(6, 4)]
        [TestCase(3, 2)]
        [TestCase(2, 2)]
        public void StrictMajorityOfFrozenVoters(int voters, int required)
        {
            Assert.AreEqual(required, VotingService.VotesRequiredFor(voters));
        }

        private static VotingService Ballot(int n, out List<PlayerId> ids)
        {
            ids = new List<PlayerId>();
            for (int i = 0; i < n; i++) ids.Add(new PlayerId(i));
            var v = new VotingService(new BalanceConfig());
            v.BeginMeeting(0, ids, ids);
            v.OpenVoting();
            return v;
        }

        [Test]
        public void TieRemovesNobody()
        {
            var v = Ballot(4, out var p);
            v.Submit(p[0], VoteChoice.Against(p[1]));
            v.Submit(p[1], VoteChoice.Against(p[0]));
            v.Submit(p[2], VoteChoice.Against(p[1]));
            v.Submit(p[3], VoteChoice.Against(p[0]));
            var o = v.Close();
            Assert.IsFalse(o.Eliminated.IsValid);
            Assert.AreEqual(2, o.Tallies[p[0]]);
            Assert.AreEqual(2, o.Tallies[p[1]]);
        }

        [Test]
        public void PluralityWithoutMajorityRemovesNobody()
        {
            var v = Ballot(5, out var p);
            v.Submit(p[0], VoteChoice.Against(p[4]));
            v.Submit(p[1], VoteChoice.Against(p[4]));
            v.Submit(p[2], VoteChoice.Skip);
            v.Submit(p[3], VoteChoice.Against(p[0]));
            var o = v.Close();
            Assert.IsFalse(o.Eliminated.IsValid);
            Assert.AreEqual(1, o.SkipVotes);
            Assert.AreEqual(1, o.Abstentions);
        }

        [Test]
        public void MajorityRemovesAndLatestVoteCounts()
        {
            var v = Ballot(4, out var p);
            v.Submit(p[0], VoteChoice.Against(p[3]));
            v.Submit(p[1], VoteChoice.Against(p[2]));
            v.Submit(p[1], VoteChoice.Against(p[3])); // changed mind
            v.Submit(p[2], VoteChoice.Against(p[3]));
            var o = v.Close();
            Assert.AreEqual(p[3], o.Eliminated);
            Assert.AreEqual(0, o.Tallies[p[2]]);
        }

        [Test]
        public void InvalidVotesAreRejected()
        {
            var v = new VotingService(new BalanceConfig { MaxVoteChangesPerMeeting = 3 });
            var ids = new List<PlayerId> { new PlayerId(0), new PlayerId(1), new PlayerId(2), new PlayerId(3) };
            var voters = ids.GetRange(0, 3); // P3 is a candidate but cannot vote (e.g. disconnected at meeting start)
            v.BeginMeeting(0, voters, ids);
            Assert.AreEqual(VoteSubmitResult.NotVotingStage, v.Submit(ids[0], VoteChoice.Skip), "no votes during discussion");
            v.OpenVoting();
            Assert.AreEqual(VoteSubmitResult.SelfVote, v.Submit(ids[0], VoteChoice.Against(ids[0])));
            Assert.AreEqual(VoteSubmitResult.InvalidCandidate, v.Submit(ids[0], VoteChoice.Against(new PlayerId(9))));
            Assert.AreEqual(VoteSubmitResult.NotEligibleVoter, v.Submit(ids[3], VoteChoice.Skip));
            Assert.AreEqual(VoteSubmitResult.NotEligibleVoter, v.Submit(new PlayerId(42), VoteChoice.Skip));
            for (int i = 0; i < 3; i++) Assert.AreEqual(VoteSubmitResult.Accepted, v.Submit(ids[1], VoteChoice.Skip));
            Assert.AreEqual(VoteSubmitResult.TooManyChanges, v.Submit(ids[1], VoteChoice.Against(ids[2])));
            var o = v.Close();
            Assert.AreEqual(3, o.EligibleVoterCount);
            Assert.AreEqual(VoteSubmitResult.NotVotingStage, v.Submit(ids[0], VoteChoice.Skip), "stale vote after close");
        }

        [Test]
        public void MeetingsHappenAtScheduledActiveTimes()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 150));
            Assert.AreEqual(MatchPhase.Discussion, m.Phase);
            Assert.AreEqual(TestMatch.Ticks(m, 150), m.ActiveTick);
            TestMatch.FinishMeeting(m);
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 330));
            Assert.AreEqual(MatchPhase.Discussion, m.Phase);
            Assert.AreEqual(1, m.MeetingSlotsPassed);
        }

        [Test]
        public void MeetingStageDurationsMatchConfig()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 150));
            int start = m.ServerTick;
            while (m.Phase == MatchPhase.Discussion) m.Tick();
            Assert.AreEqual(TestMatch.Ticks(m, 30), m.ServerTick - start);
            start = m.ServerTick;
            while (m.Phase == MatchPhase.Voting) m.Tick();
            Assert.AreEqual(TestMatch.Ticks(m, 15), m.ServerTick - start);
            start = m.ServerTick;
            while (m.Phase == MatchPhase.Resolution) m.Tick();
            Assert.AreEqual(TestMatch.Ticks(m, 5), m.ServerTick - start);
            Assert.AreEqual(MatchPhase.Gameplay, m.Phase);
        }

        [Test]
        public void CorrectAccusationRevokesSaboteurAndCancelsFutureMeetingsButMissionContinues()
        {
            var m = TestMatch.InGameplay();
            var sab = TestMatch.Saboteur(m);
            TestMatch.ToVoting(m);
            foreach (var p in TestMatch.Crew(m)) Assert.AreEqual(VoteSubmitResult.Accepted, m.SubmitVote(p.Id, VoteChoice.Against(sab.Id)));
            TestMatch.FinishMeeting(m);

            Assert.IsTrue(sab.Eliminated);
            Assert.IsTrue(m.SaboteurIdentified);
            Assert.IsTrue(m.MeetingsCancelled);
            Assert.AreEqual(MatchPhase.Gameplay, m.Phase, "identifying the saboteur does not complete the mission");
            Assert.AreEqual(ControlSource.AutomaticAssist, m.Router.GetEffective(TestMatch.FirstChannel(sab)).Source);
            var elim = new List<PlayerEliminatedEvent>(m.Log.OfType<PlayerEliminatedEvent>());
            Assert.AreEqual(1, elim.Count);
            Assert.IsTrue(elim[0].WasSaboteur);

            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 331));
            Assert.AreEqual(MatchPhase.Gameplay, m.Phase, "second meeting skipped");
            Assert.AreEqual(2, m.MeetingSlotsPassed);
        }

        [Test]
        public void IncorrectAccusationRemovesInnocentAndSaboteurStaysActive()
        {
            var m = TestMatch.InGameplay();
            var sab = TestMatch.Saboteur(m);
            var innocent = TestMatch.Crew(m)[0];
            TestMatch.ToVoting(m);
            foreach (var p in m.Players.All) if (p.Id != innocent.Id) m.SubmitVote(p.Id, VoteChoice.Against(innocent.Id));
            TestMatch.FinishMeeting(m);

            Assert.IsTrue(innocent.Eliminated);
            Assert.AreEqual(Role.Crew, innocent.Role);
            Assert.IsFalse(m.MeetingsCancelled);
            Assert.AreEqual(ControlSource.AutomaticAssist, m.Router.GetEffective(TestMatch.FirstChannel(innocent)).Source);
            Assert.AreEqual(InputRejection.SenderNotActive, m.SubmitInput(TestMatch.Packet(m, innocent.Id, TestMatch.FirstChannel(innocent), 500)));
            Assert.AreEqual(HijackRequestResult.TargetNotHumanControlled, m.RequestHijack(sab.Id, TestMatch.FirstChannel(innocent)));

            // Eliminated players cannot vote next meeting and the threshold shrinks.
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 330));
            var board = new List<MeetingBoardEvent>(m.Log.OfType<MeetingBoardEvent>())[1];
            Assert.AreEqual(3, board.EligibleVoters.Count);
            Assert.AreEqual(2, board.VotesRequired);
            TestMatch.ToVoting(m);
            Assert.AreEqual(VoteSubmitResult.NotEligibleVoter, m.SubmitVote(innocent.Id, VoteChoice.Against(sab.Id)));
        }

        [Test]
        public void TeammateCanPilotVacatedChannel()
        {
            var m = TestMatch.InGameplay();
            var crew = TestMatch.Crew(m);
            var innocent = crew[0];
            var helper = crew[1];
            var vacated = TestMatch.FirstChannel(innocent);
            Assert.AreEqual(PilotRequestResult.ChannelNotVacant, m.RequestPilot(helper.Id, vacated));
            TestMatch.ToVoting(m);
            foreach (var p in m.Players.All) if (p.Id != innocent.Id) m.SubmitVote(p.Id, VoteChoice.Against(innocent.Id));
            TestMatch.FinishMeeting(m);

            Assert.AreEqual(PilotRequestResult.Accepted, m.RequestPilot(helper.Id, vacated));
            Assert.AreEqual(PilotRequestResult.ChannelTaken, m.RequestPilot(crew[2].Id, vacated));
            var eff = m.Router.GetEffective(vacated);
            Assert.AreEqual(ControlSource.Pilot, eff.Source);
            Assert.AreEqual(helper.Id, eff.Controller);
            Assert.AreEqual(InputRejection.Accepted, m.SubmitInput(TestMatch.Packet(m, helper.Id, vacated, 1)));
            Assert.AreEqual(PilotRequestResult.ChannelNotVacant, m.RequestPilot(helper.Id, BodyChannel.Head), "never-owned 4p channels stay assisted");
            m.ReleasePilot(helper.Id);
            Assert.AreEqual(ControlSource.AutomaticAssist, m.Router.GetEffective(vacated).Source);
        }

        [Test]
        public void DisconnectDuringVotingKeepsCastVoteAndOthersAbstain()
        {
            var m = TestMatch.InGameplay();
            var sab = TestMatch.Saboteur(m);
            var crew = TestMatch.Crew(m);
            TestMatch.ToVoting(m);
            m.SubmitVote(crew[0].Id, VoteChoice.Against(sab.Id));
            m.SubmitVote(crew[1].Id, VoteChoice.Against(sab.Id));
            m.OnPlayerDisconnected(crew[0].Id);
            m.OnPlayerDisconnected(crew[2].Id); // never voted
            TestMatch.FinishMeeting(m);
            var o = new List<VoteResultEvent>(m.Log.OfType<VoteResultEvent>())[0].Outcome;
            Assert.AreEqual(4, o.EligibleVoterCount, "voter list frozen at meeting start");
            Assert.AreEqual(2, o.Tallies[sab.Id]);
            Assert.AreEqual(2, o.Abstentions);
            Assert.IsFalse(o.Eliminated.IsValid, "2 of 4 is not a strict majority");
        }
    }
}
