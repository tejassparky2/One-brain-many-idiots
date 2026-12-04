using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    public class EvidenceAndSecrecyTests
    {
        private static List<GameEvent> VisibleTo(MatchController m, PlayerId p, bool untilResults = true)
        {
            var list = new List<GameEvent>();
            foreach (var e in m.Log.All)
            {
                if (untilResults && e is MatchEndedEvent) break;
                if (EventLog.IsVisibleTo(e, p, m.Players.Get(p).Eliminated)) list.Add(e);
            }
            return list;
        }

        /// <summary>Plays a busy match: hijacks whenever possible, incidents, meetings with a wrong elimination.</summary>
        private static MatchController BusyMatch(int players, ulong seed)
        {
            var m = TestMatch.InGameplay(players, seed);
            var sab = TestMatch.Saboteur(m);
            var crew = TestMatch.Crew(m);
            int victim = 0;
            bool votedWrong = false;
            TestMatch.RunActiveThroughMeetings(m, int.MaxValue, mm =>
            {
                if (mm.Phase == MatchPhase.Voting && !votedWrong)
                {
                    votedWrong = true;
                    foreach (var p in mm.Players.All) if (p.Id != crew[0].Id) mm.SubmitVote(p.Id, VoteChoice.Against(crew[0].Id));
                }
                if (mm.Phase != MatchPhase.Gameplay) return;
                if (mm.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[victim % crew.Count])) == HijackRequestResult.Started)
                {
                    victim++;
                    mm.ReportPhysicalEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectReleased, Channel = TestMatch.FirstChannel(crew[(victim - 1) % crew.Count]), ObjectId = "tomato", ObjectTag = "tomato" });
                }
                if (mm.ActiveTick % 1000 == 0)
                    mm.ReportPhysicalEvent(new PhysicalEvent { Kind = PhysicalEventKind.CharacterFell, Channel = BodyChannel.LeftLeg });
            });
            return m;
        }

        [TestCase(4, 1UL)]
        [TestCase(5, 2UL)]
        [TestCase(6, 3UL)]
        public void CrewClientsNeverReceiveHiddenRoleInformationBeforeResults(int players, ulong seed)
        {
            var m = BusyMatch(players, seed);
            var sab = TestMatch.Saboteur(m);
            Assert.Greater(m.Hijack.History.Count, 0, "the test must actually exercise hijacks");
            foreach (var c in TestMatch.Crew(m))
            {
                foreach (var e in VisibleTo(m, c.Id))
                {
                    Assert.IsFalse(e is HijackRecordEvent, "server-only record leaked");
                    Assert.IsFalse(e is HijackStatusEvent, "saboteur status leaked");
                    Assert.IsFalse(e is SecretMissionUpdateEvent, "secret mission leaked");
                    if (e is RoleBriefingEvent b) Assert.AreEqual(Role.Crew, b.Role, "received someone else's briefing");
                    if (e is PlayerEliminatedEvent pe && pe.WasSaboteur) Assert.Fail("only a correct vote may reveal the saboteur");
                }
            }
            foreach (var e in m.Log.All)
                if (e.Audience.Kind == AudienceKind.Everyone && !(e is MatchEndedEvent))
                    Assert.IsFalse(e is HijackRecordEvent || e is HijackStatusEvent || e is RoleBriefingEvent || e is SecretMissionUpdateEvent);
            Assert.AreEqual(sab.Id, m.Result.Saboteur, "results reveal the saboteur");
        }

        [Test]
        public void EveryRoleBriefingHasTheSameShape()
        {
            for (int players = 4; players <= 6; players++)
            {
                var m = TestMatch.InGameplay(players, (ulong)players * 7);
                var briefings = new List<RoleBriefingEvent>(m.Log.OfType<RoleBriefingEvent>());
                Assert.AreEqual(players, briefings.Count);
                foreach (var b in briefings)
                {
                    Assert.AreEqual(AudienceKind.Player, b.Audience.Kind);
                    Assert.AreEqual(1 + m.Config.SecretMissionsPerMatch, b.Objectives.Count);
                }
            }
        }

        [Test]
        public void VictimIsToldOfOverrideButNotByWhom()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 31));
            var sab = TestMatch.Saboteur(m);
            var victim = TestMatch.Crew(m)[0];
            var bystander = TestMatch.Crew(m)[1];
            m.RequestHijack(sab.Id, TestMatch.FirstChannel(victim));
            var forVictim = new List<ControlOverriddenEvent>();
            foreach (var e in VisibleTo(m, victim.Id)) if (e is ControlOverriddenEvent co) forVictim.Add(co);
            Assert.AreEqual(1, forVictim.Count);
            Assert.IsTrue(forVictim[0].Overridden);
            foreach (var f in typeof(ControlOverriddenEvent).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                Assert.AreNotEqual(typeof(PlayerId), f.FieldType, "the victim's notification must not be able to carry the attacker's identity");
            foreach (var e in VisibleTo(m, bystander.Id)) Assert.IsFalse(e is ControlOverriddenEvent);
        }

        [Test]
        public void NetworkLossNeverLooksLikeAHijack()
        {
            var m = TestMatch.InGameplay();
            var p = TestMatch.Crew(m)[0];
            m.OnPlayerDisconnected(p.Id);
            m.OnPlayerReconnected(p.Id);
            Assert.AreEqual(0, new List<ControlOverriddenEvent>(m.Log.OfType<ControlOverriddenEvent>()).Count);
            Assert.AreEqual(2, new List<PlayerConnectionEvent>(m.Log.OfType<PlayerConnectionEvent>()).Count);
        }

        [Test]
        public void IncidentsAppearOnBoardWithoutBlameAndOwnersGetPrivateObservations()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 40));
            var sab = TestMatch.Saboteur(m);
            var victim = TestMatch.Crew(m)[0];
            var honest = TestMatch.Crew(m)[1];
            var ch = TestMatch.FirstChannel(victim);
            m.RequestHijack(sab.Id, ch);
            TestMatch.TickN(m, 60);
            m.ReportPhysicalEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectReleased, Channel = ch, ObjectId = "wedding_cake" });
            TestMatch.TickN(m, 200);
            m.ReportPhysicalEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectBroken, Channel = TestMatch.FirstChannel(honest), ObjectId = "plate" });

            var obs = new List<PrivateObservationEvent>(m.Log.OfType<PrivateObservationEvent>());
            Assert.AreEqual(2, obs.Count);
            Assert.AreEqual(victim.Id, obs[0].Audience.Player);
            Assert.IsFalse(obs[0].YouWereInControl);
            Assert.AreEqual(honest.Id, obs[1].Audience.Player);
            Assert.IsTrue(obs[1].YouWereInControl);

            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 150));
            var board = new List<MeetingBoardEvent>(m.Log.OfType<MeetingBoardEvent>())[0];
            Assert.AreEqual(AudienceKind.Everyone, board.Audience.Kind);
            Assert.AreEqual(2, board.Incidents.Count);
            StringAssert.Contains("wedding_cake released by", board.Incidents[0].Describe(50));
            StringAssert.DoesNotContain("sabot", board.Incidents[0].Describe(50).ToLowerInvariant());
        }

        [Test]
        public void TracesAlwaysContainTheSaboteurAndNeverPinpointThem()
        {
            int tracesSeen = 0;
            for (ulong seed = 1; seed <= 60; seed++)
            {
                int players = 4 + (int)(seed % 3);
                var cfg = new BalanceConfig { InterferenceTraceChance = 1.0 };
                var m = TestMatch.InGameplay(players, seed, cfg);
                var sab = TestMatch.Saboteur(m);
                var crew = TestMatch.Crew(m);
                int v = 0;
                TestMatch.RunActiveThroughMeetings(m, int.MaxValue, mm =>
                {
                    if (mm.Phase == MatchPhase.Gameplay && mm.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[v % crew.Count])) == HijackRequestResult.Started) v++;
                });

                HashSet<PlayerId> intersection = null;
                foreach (var t in m.Evidence.Traces)
                {
                    tracesSeen++;
                    Assert.Contains(sab.Id, t.Candidates);
                    Assert.GreaterOrEqual(t.Candidates.Count, m.Config.TraceMinCandidates);
                    Assert.LessOrEqual(t.Candidates.Count, m.Config.TraceMaxCandidates);
                    Assert.AreEqual(t.Candidates.Count, new HashSet<PlayerId>(t.Candidates).Count, "no duplicate candidates");
                    if (intersection == null) intersection = new HashSet<PlayerId>(t.Candidates);
                    else intersection.IntersectWith(t.Candidates);
                    Assert.GreaterOrEqual(intersection.Count, 2, "traces combined must not identify the saboteur alone");
                }
            }
            Assert.Greater(tracesSeen, 100);
        }

        [Test]
        public void TraceChanceZeroLeavesNoTraces()
        {
            var cfg = new BalanceConfig { InterferenceTraceChance = 0.0 };
            var m = TestMatch.InGameplay(4, 9, cfg);
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 31));
            m.RequestHijack(TestMatch.Saboteur(m).Id, TestMatch.FirstChannel(TestMatch.Crew(m)[0]));
            CollectionAssert.IsEmpty(m.Evidence.Traces);
        }

        // ------------------------------------------------------------- secret mission attribution

        private static MatchController WithMission(string missionId, out SecretMissionRuntime mission)
        {
            for (ulong seed = 1; seed < 500; seed++)
            {
                var m = TestMatch.InGameplay(4, seed);
                foreach (var mm in m.Missions.Missions)
                    if (mm.Definition.Id == missionId) { mission = mm; return m; }
            }
            throw new InvalidOperationException("no seed assigns " + missionId);
        }

        [Test]
        public void SabotageCreditRequiresSaboteurToBeSoleController()
        {
            var m = WithMission("drop_tomato", out var mission);
            m.Tick();
            Assert.AreEqual(SecretMissionState.Active, mission.State);
            var sab = TestMatch.Saboteur(m);
            var crew = TestMatch.Crew(m);
            var tomato = new PhysicalEvent { Kind = PhysicalEventKind.ObjectReleased, ObjectTag = "tomato", ObjectId = "tomato" };

            // Innocent accident: no credit.
            tomato.Channel = TestMatch.FirstChannel(crew[0]);
            m.ReportPhysicalEvent(tomato);
            Assert.AreEqual(SecretMissionState.Active, mission.State);

            // Unattributable event: no credit.
            tomato.Channel = null;
            m.ReportPhysicalEvent(tomato);
            Assert.AreEqual(SecretMissionState.Active, mission.State);

            // Hijack just started: window still contains the victim's control -> ambiguous, no credit.
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 31));
            m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[0]));
            tomato.Channel = TestMatch.FirstChannel(crew[0]);
            m.ReportPhysicalEvent(tomato);
            Assert.AreEqual(SecretMissionState.Active, mission.State);

            // Sole control for the whole window: credit.
            TestMatch.TickN(m, TestMatch.Ticks(m, m.Config.SabotageAttributionWindowSeconds) + 1);
            m.ReportPhysicalEvent(tomato);
            Assert.AreEqual(SecretMissionState.Completed, mission.State);
            Assert.AreEqual(100, m.Missions.SabotageScore);
            Assert.AreEqual(1, m.Hijack.BonusChargesGranted);
        }

        [Test]
        public void SaboteurOwnChannelAlsoEarnsCredit()
        {
            var m = WithMission("drop_tomato", out var mission);
            m.Tick();
            var sab = TestMatch.Saboteur(m);
            TestMatch.TickN(m, 100);
            m.ReportPhysicalEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectReleased, ObjectTag = "tomato", Channel = TestMatch.FirstChannel(sab) });
            Assert.AreEqual(SecretMissionState.Completed, mission.State);
        }

        [Test]
        public void MissionsExpireWhenOpportunityPasses()
        {
            var m = WithMission("drop_tomato", out var mission);
            TestMatch.CompleteTask(m, "gather_ingredients");
            TestMatch.CompleteTask(m, "chop_vegetables");
            m.Tick();
            Assert.AreEqual(SecretMissionState.Expired, mission.State);
        }

        [Test]
        public void SecretMissionsNeverDecideTheMatch()
        {
            var m = WithMission("drop_tomato", out var mission);
            TestMatch.TickN(m, 100);
            m.ReportPhysicalEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectReleased, ObjectTag = "tomato", Channel = TestMatch.FirstChannel(TestMatch.Saboteur(m)) });
            Assert.AreEqual(SecretMissionState.Completed, mission.State);
            Assert.AreEqual(MatchPhase.Gameplay, m.Phase);
            TestMatch.PlayCrewWin(m);
            Assert.AreEqual(MatchOutcome.CrewVictory, m.Result.Outcome);
        }
    }
}
