using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    public class MatchFlowTests
    {
        [Test]
        public void PhasesFollowTheLifecycle()
        {
            var m = TestMatch.Create();
            var seen = new List<MatchPhase>();
            foreach (var p in m.Players.All) m.ReportClientLoaded(p.Id);
            TestMatch.RunActiveThroughMeetings(m, int.MaxValue);
            foreach (var e in m.Log.OfType<PhaseChangedEvent>()) if (seen.Count == 0 || seen[seen.Count - 1] != e.Phase) seen.Add(e.Phase);
            CollectionAssert.AreEqual(new[]
            {
                MatchPhase.Loading, MatchPhase.RoleAssignment, MatchPhase.Warmup, MatchPhase.Gameplay,
                MatchPhase.Discussion, MatchPhase.Voting, MatchPhase.Resolution, MatchPhase.Gameplay,
                MatchPhase.Discussion, MatchPhase.Voting, MatchPhase.Resolution, MatchPhase.Gameplay,
                MatchPhase.Results,
            }, seen);
        }

        [Test]
        public void TimeoutWithIncompleteTasksIsSaboteurVictory()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveThroughMeetings(m, int.MaxValue);
            Assert.AreEqual(MatchOutcome.SaboteurVictory, m.Result.Outcome);
            Assert.AreEqual(Team.Saboteur, m.Result.WinningTeam);
            Assert.IsTrue(m.Result.Ranked);
            Assert.AreEqual(m.Config.MissionTicks, m.Result.ActiveTicks);
            Assert.AreEqual(1, new List<MatchEndedEvent>(m.Log.OfType<MatchEndedEvent>()).Count);
        }

        [Test]
        public void CompletingEveryTaskIsCrewVictory()
        {
            var m = TestMatch.InGameplay();
            TestMatch.PlayCrewWin(m);
            Assert.AreEqual(MatchPhase.Results, m.Phase);
            Assert.AreEqual(MatchOutcome.CrewVictory, m.Result.Outcome);
            Assert.AreEqual(5, m.Result.RequiredTasksCompleted);
            Assert.IsFalse(m.Result.SaboteurIdentified, "crew can win without finding the saboteur");
        }

        [Test]
        public void TaskCompletedOnTheFinalTickBeatsTimeout()
        {
            var m = TestMatch.InGameplay();
            TestMatch.CompleteTask(m, "gather_ingredients");
            TestMatch.CompleteTask(m, "clean_station");
            TestMatch.CompleteTask(m, "chop_vegetables");
            TestMatch.CompleteTask(m, "cook_soup");
            TestMatch.RunActiveThroughMeetings(m, m.Config.MissionTicks - 1);
            Assert.AreEqual(MatchPhase.Gameplay, m.Phase);
            var serve = m.Tasks.Get("serve_customer");
            for (int i = 0; i < serve.Definition.StepCount; i++) m.ReportTaskStep("serve_customer", i);
            m.Tick(); // this tick would also expire the timer
            Assert.AreEqual(MatchOutcome.CrewVictory, m.Result.Outcome);
        }

        [Test]
        public void ResultTriggersOnceAndLateMessagesAreIgnored()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveThroughMeetings(m, int.MaxValue);
            var result = m.Result;
            int events = m.Log.All.Count;
            var a = m.Players.All[0];
            Assert.AreEqual(InputRejection.InputsDisabled, m.SubmitInput(TestMatch.Packet(m, a.Id, TestMatch.FirstChannel(a), 99999)));
            Assert.AreEqual(TaskReportResult.NotActive, m.ReportTaskStep("gather_ingredients", 0));
            Assert.AreEqual(HijackRequestResult.WrongPhase, m.RequestHijack(TestMatch.Saboteur(m).Id, BodyChannel.LeftArm));
            Assert.AreEqual(VoteSubmitResult.NotVotingStage, m.SubmitVote(a.Id, VoteChoice.Skip));
            m.Abort(MatchEndReason.HostLeft);
            m.OnPlayerDisconnected(a.Id);
            m.Tick();
            Assert.AreSame(result, m.Result);
            Assert.AreEqual(events, m.Log.All.Count, "nothing happens after results");
        }

        [Test]
        public void HostLeavingAbortsCleanly()
        {
            var m = TestMatch.InGameplay();
            m.Abort(MatchEndReason.HostLeft);
            Assert.AreEqual(MatchOutcome.Aborted, m.Result.Outcome);
            Assert.AreEqual(Team.None, m.Result.WinningTeam);
            Assert.IsFalse(m.Result.Ranked);
        }

        [Test]
        public void LoadingTimeoutProceedsIfEnoughPlayersOtherwiseAborts()
        {
            var m = TestMatch.Create(5);
            for (int i = 0; i < 4; i++) m.ReportClientLoaded(m.Players.All[i].Id);
            while (m.Phase == MatchPhase.Loading) m.Tick();
            Assert.AreEqual(MatchPhase.RoleAssignment, m.Phase);
            Assert.IsFalse(m.Players.All[4].Connected, "the straggler is treated as disconnected and can still reconnect");

            var m2 = TestMatch.Create(4);
            m2.ReportClientLoaded(m2.Players.All[0].Id);
            while (m2.Phase == MatchPhase.Loading) m2.Tick();
            Assert.AreEqual(MatchOutcome.Aborted, m2.Result.Outcome);
        }

        [Test]
        public void InvalidSetupsAreRejected()
        {
            Assert.Throws<ArgumentException>(() => TestMatch.Create(3));
            Assert.Throws<ArgumentException>(() => TestMatch.Create(7));
            Assert.Throws<ArgumentException>(() => TestMatch.Create(4, 1, new BalanceConfig { TraceMinCandidates = 1 }));
            Assert.Throws<ArgumentException>(() => TestMatch.Create(4, 1, new BalanceConfig { MeetingTimesSeconds = new[] { 300f, 200f } }));
        }

        [Test]
        public void SameSeedReproducesTheSameMatch()
        {
            var a = TestMatch.Create(6, 42);
            var b = TestMatch.Create(6, 42);
            TestMatch.ToGameplay(a);
            TestMatch.ToGameplay(b);
            Assert.AreEqual(a.Players.Saboteur.Id, b.Players.Saboteur.Id);
            foreach (var ch in BodyChannels.All) Assert.AreEqual(a.Router.OwnerOf(ch), b.Router.OwnerOf(ch));
        }

        // ------------------------------------------------------------- connections

        [Test]
        public void SaboteurDisconnectSuspendsHijacksAndReconnectRestores()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 40));
            var sab = TestMatch.Saboteur(m);
            var victim = TestMatch.FirstChannel(TestMatch.Crew(m)[0]);
            m.RequestHijack(sab.Id, victim);
            m.OnPlayerDisconnected(sab.Id);
            Assert.IsNull(m.Hijack.Active);
            Assert.AreEqual(ControlSource.AutomaticAssist, m.Router.GetEffective(TestMatch.FirstChannel(sab)).Source);
            TestMatch.TickN(m, TestMatch.Ticks(m, m.Config.ReconnectGraceSeconds / 2)); // still within grace
            Assert.AreEqual(HijackRequestResult.AbilitiesDisabled, m.RequestHijack(sab.Id, victim));

            int epoch = m.OnPlayerReconnected(sab.Id);
            Assert.AreEqual(1, epoch);
            Assert.AreEqual(sab.Id, m.Router.GetEffective(TestMatch.FirstChannel(sab)).Controller);
            Assert.IsFalse(m.Hijack.Suspended);
            Assert.AreEqual(-1, m.OnPlayerReconnected(sab.Id), "cannot reconnect an already-connected slot");
            int briefings = 0;
            foreach (var b in m.Log.OfType<RoleBriefingEvent>()) if (b.Audience.Player == sab.Id) briefings++;
            Assert.AreEqual(2, briefings, "private role state is re-sent privately after reconnection");
        }

        [Test]
        public void ReconnectingClientsOutdatedInputsAreDiscarded()
        {
            var m = TestMatch.InGameplay();
            var p = TestMatch.Crew(m)[0];
            var ch = TestMatch.FirstChannel(p);
            Assert.AreEqual(InputRejection.Accepted, m.SubmitInput(TestMatch.Packet(m, p.Id, ch, 500)));
            m.OnPlayerDisconnected(p.Id);
            Assert.AreEqual(InputRejection.SenderNotActive, m.SubmitInput(TestMatch.Packet(m, p.Id, ch, 501)));
            int epoch = m.OnPlayerReconnected(p.Id);
            var stale = TestMatch.Packet(m, p.Id, ch, 502);
            stale.Epoch = epoch - 1;
            Assert.AreEqual(InputRejection.StaleEpoch, m.SubmitInput(stale));
            Assert.AreEqual(InputRejection.Accepted, m.SubmitInput(TestMatch.Packet(m, p.Id, ch, 1)), "new epoch restarts sequence numbering");
        }

        [Test]
        public void SaboteurDepartureAfterGraceMakesMatchUnranked()
        {
            var m = TestMatch.InGameplay();
            var sab = TestMatch.Saboteur(m);
            m.OnPlayerDisconnected(sab.Id);
            TestMatch.TickN(m, TestMatch.Ticks(m, m.Config.ReconnectGraceSeconds) + 1);
            Assert.IsTrue(sab.Departed);
            Assert.IsTrue(m.SaboteurDeparted);
            Assert.IsTrue(m.MeetingsCancelled);
            Assert.AreEqual(1, new List<SaboteurDepartedEvent>(m.Log.OfType<SaboteurDepartedEvent>()).Count);
            Assert.AreEqual(-1, m.OnPlayerReconnected(sab.Id), "slot is gone after grace");

            TestMatch.RunActiveThroughMeetings(m, int.MaxValue);
            Assert.AreEqual(MatchOutcome.NoContest, m.Result.Outcome);
            Assert.IsFalse(m.Result.Ranked);
            Assert.AreEqual(0, new List<MeetingBoardEvent>(m.Log.OfType<MeetingBoardEvent>()).Count, "no meetings without a hidden traitor");
        }

        [Test]
        public void FinaleStillUnlocksWhenMeetingsAreCancelled()
        {
            var m = TestMatch.InGameplay();
            var sab = TestMatch.Saboteur(m);
            m.OnPlayerDisconnected(sab.Id);
            TestMatch.TickN(m, TestMatch.Ticks(m, 50));
            TestMatch.PlayCrewWin(m);
            Assert.AreEqual(MatchOutcome.CrewVictory, m.Result.Outcome);
            Assert.IsFalse(m.Result.Ranked);
        }

        [Test]
        public void HijackVictimDisconnectEndsHijack()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 40));
            var sab = TestMatch.Saboteur(m);
            var victim = TestMatch.Crew(m)[0];
            m.RequestHijack(sab.Id, TestMatch.FirstChannel(victim));
            m.OnPlayerDisconnected(victim.Id);
            Assert.IsNull(m.Hijack.Active);
            Assert.AreEqual(ControlSource.AutomaticAssist, m.Router.GetEffective(TestMatch.FirstChannel(victim)).Source);
            CollectionAssert.IsEmpty(m.Router.CheckInvariants());
        }

        [Test]
        public void EveryCrewMemberLeavingAbortsTheMatch()
        {
            var m = TestMatch.InGameplay();
            foreach (var p in TestMatch.Crew(m)) m.OnPlayerDisconnected(p.Id);
            TestMatch.TickN(m, TestMatch.Ticks(m, m.Config.ReconnectGraceSeconds) + 2);
            Assert.AreEqual(MatchOutcome.Aborted, m.Result.Outcome);
            Assert.AreEqual(MatchEndReason.NotEnoughPlayers, m.Result.Reason);
        }
    }
}
