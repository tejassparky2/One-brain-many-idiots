using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    public class HijackTests
    {
        private static MatchController AfterProtection(int players = 4, ulong seed = 1)
        {
            var m = TestMatch.InGameplay(players, seed);
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, m.Config.InitialProtectionSeconds));
            return m;
        }

        [Test]
        public void OnlyTheSaboteurCanHijack()
        {
            var m = AfterProtection();
            var crew = TestMatch.Crew(m);
            Assert.AreEqual(HijackRequestResult.NotSaboteur, m.RequestHijack(crew[0].Id, TestMatch.FirstChannel(crew[1])));
            Assert.AreEqual(HijackRequestResult.NotSaboteur, m.RequestHijack(new PlayerId(77), TestMatch.FirstChannel(crew[1])));
        }

        [Test]
        public void InitialProtectionBlocksEarlyHijacks()
        {
            var m = TestMatch.InGameplay();
            var sab = TestMatch.Saboteur(m);
            var target = TestMatch.FirstChannel(TestMatch.Crew(m)[0]);
            Assert.AreEqual(HijackRequestResult.InitialProtection, m.RequestHijack(sab.Id, target));
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 30));
            Assert.AreEqual(HijackRequestResult.Started, m.RequestHijack(sab.Id, target));
        }

        [Test]
        public void HijackIsDisabledDuringWarmup()
        {
            var m = TestMatch.Create();
            foreach (var p in m.Players.All) m.ReportClientLoaded(p.Id);
            while (m.Phase != MatchPhase.Warmup) m.Tick();
            var sab = TestMatch.Saboteur(m);
            Assert.AreEqual(HijackRequestResult.WrongPhase, m.RequestHijack(sab.Id, TestMatch.FirstChannel(TestMatch.Crew(m)[0])));
        }

        [Test]
        public void HijackConsumesExactlyOneChargeAndExpiresAndReturnsControl()
        {
            var m = AfterProtection();
            var sab = TestMatch.Saboteur(m);
            var victim = TestMatch.Crew(m)[0];
            var ch = TestMatch.FirstChannel(victim);
            int charges = m.Hijack.Charges;

            Assert.AreEqual(HijackRequestResult.Started, m.RequestHijack(sab.Id, ch));
            Assert.AreEqual(charges - 1, m.Hijack.Charges);
            Assert.AreEqual(ControlSource.AutomaticAssist, m.Router.GetEffective(TestMatch.FirstChannel(sab)).Source, "saboteur's own channel falls back to assistance");

            int duration = TestMatch.Ticks(m, m.Config.HijackDurationSeconds);
            TestMatch.TickN(m, duration - 1);
            Assert.AreEqual(sab.Id, m.Router.GetEffective(ch).Controller);
            TestMatch.TickN(m, 2);
            Assert.IsNull(m.Hijack.Active);
            Assert.AreEqual(victim.Id, m.Router.GetEffective(ch).Controller);
            Assert.AreEqual(sab.Id, m.Router.GetEffective(TestMatch.FirstChannel(sab)).Controller);
            Assert.AreEqual(HijackEndReason.Expired, m.Hijack.History[0].EndReason);
        }

        [Test]
        public void VictimInputIsIgnoredDuringHijackAndSaboteurInputIsAccepted()
        {
            var m = AfterProtection();
            var sab = TestMatch.Saboteur(m);
            var victim = TestMatch.Crew(m)[0];
            var ch = TestMatch.FirstChannel(victim);
            m.RequestHijack(sab.Id, ch);
            Assert.AreEqual(InputRejection.NotController, m.SubmitInput(TestMatch.Packet(m, victim.Id, ch, 1, grab: true)));
            Assert.AreEqual(InputRejection.Accepted, m.SubmitInput(TestMatch.Packet(m, sab.Id, ch, 1, -1f, 0f, grab: false)));
            Assert.AreEqual(InputRejection.NotController, m.SubmitInput(TestMatch.Packet(m, sab.Id, TestMatch.FirstChannel(sab), 2)));
        }

        [Test]
        public void SimultaneousHijacksAreRejected()
        {
            var m = AfterProtection(6);
            m.Hijack.TryGrantBonusCharge();
            var sab = TestMatch.Saboteur(m);
            var crew = TestMatch.Crew(m);
            Assert.AreEqual(HijackRequestResult.Started, m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[0])));
            Assert.AreEqual(HijackRequestResult.AlreadyActive, m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[1])));
            CollectionAssert.IsEmpty(m.Router.CheckInvariants());
        }

        [Test]
        public void CannotTargetOwnOrAssistedChannels()
        {
            var m = AfterProtection(4);
            var sab = TestMatch.Saboteur(m);
            Assert.AreEqual(HijackRequestResult.TargetIsOwnChannel, m.RequestHijack(sab.Id, TestMatch.FirstChannel(sab)));
            Assert.AreEqual(HijackRequestResult.TargetNotHumanControlled, m.RequestHijack(sab.Id, BodyChannel.Head), "4p head is automatic assistance");
        }

        [Test]
        public void CooldownBlocksUntilItExpires()
        {
            var m = AfterProtection(4);
            m.Hijack.TryGrantBonusCharge();
            var sab = TestMatch.Saboteur(m);
            var crew = TestMatch.Crew(m);
            m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[0]));
            TestMatch.TickN(m, TestMatch.Ticks(m, m.Config.HijackDurationSeconds) + 1);
            Assert.AreEqual(HijackRequestResult.OnCooldown, m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[1])));
            TestMatch.TickN(m, TestMatch.Ticks(m, m.Config.HijackCooldownSeconds));
            Assert.Greater(m.Hijack.Charges, 0);
            Assert.AreEqual(HijackRequestResult.Started, m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[1])), "cooldown over");
        }

        [Test]
        public void SameVictimIsProtectedAfterAHijack()
        {
            var cfg = new BalanceConfig { HijackCooldownSeconds = 5f };
            var m = TestMatch.InGameplay(4, 1, cfg);
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 30));
            m.Hijack.TryGrantBonusCharge();
            var sab = TestMatch.Saboteur(m);
            var crew = TestMatch.Crew(m);
            m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[0]));
            TestMatch.TickN(m, TestMatch.Ticks(m, 2.5f + 6f));
            Assert.AreEqual(HijackRequestResult.TargetProtected, m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[0])));
            Assert.AreEqual(HijackRequestResult.Started, m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[1])));
        }

        [Test]
        public void NoChargesMeansNoHijack()
        {
            var cfg = new BalanceConfig { HijackCooldownSeconds = 0f };
            var m = TestMatch.InGameplay(4, 1, cfg);
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 30));
            var sab = TestMatch.Saboteur(m);
            var crew = TestMatch.Crew(m);
            Assert.AreEqual(HijackRequestResult.Started, m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[0])));
            TestMatch.TickN(m, TestMatch.Ticks(m, 3f));
            Assert.AreEqual(0, m.Hijack.Charges);
            Assert.AreEqual(HijackRequestResult.NoCharges, m.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[1])));
        }

        [Test]
        public void ChargesRegenerateOnActiveTimeAndCapAtMaximum()
        {
            var m = TestMatch.InGameplay();
            Assert.AreEqual(1, m.Hijack.Charges);
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 91));
            Assert.AreEqual(2, m.Hijack.Charges);
            TestMatch.RunActiveThroughMeetings(m, TestMatch.Ticks(m, 400));
            Assert.AreEqual(m.Config.MaxHijackCharges, m.Hijack.Charges);
        }

        [Test]
        public void MeetingCancelsHijackAndDoesNotAdvanceCooldownOrRegen()
        {
            var m = TestMatch.InGameplay();
            var sab = TestMatch.Saboteur(m);
            var victim = TestMatch.Crew(m)[0];
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 150) - 10);
            m.RequestHijack(sab.Id, TestMatch.FirstChannel(victim));
            TestMatch.TickN(m, 15);
            Assert.AreEqual(MatchPhase.Discussion, m.Phase);
            Assert.IsNull(m.Hijack.Active);
            Assert.AreEqual(HijackEndReason.MeetingStarted, m.Hijack.History[0].EndReason);
            Assert.AreEqual(HijackRequestResult.WrongPhase, m.RequestHijack(sab.Id, TestMatch.FirstChannel(TestMatch.Crew(m)[1])));

            int cooldownBefore = m.Hijack.CooldownRemainingTicks(m.ActiveTick);
            int chargesBefore = m.Hijack.Charges;
            int activeBefore = m.ActiveTick;
            TestMatch.FinishMeeting(m);
            Assert.AreEqual(activeBefore, m.ActiveTick, "meeting must not advance the mission clock");
            Assert.AreEqual(cooldownBefore, m.Hijack.CooldownRemainingTicks(m.ActiveTick));
            Assert.AreEqual(chargesBefore, m.Hijack.Charges);
        }

        [Test]
        public void BonusChargeIsGrantedAtMostOncePerMatchAndRespectsCapacity()
        {
            var m = TestMatch.InGameplay();
            Assert.IsTrue(m.Hijack.TryGrantBonusCharge());
            Assert.AreEqual(2, m.Hijack.Charges);
            Assert.IsFalse(m.Hijack.TryGrantBonusCharge());
            var m2 = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m2, TestMatch.Ticks(m2, 91));
            Assert.AreEqual(2, m2.Hijack.Charges);
            Assert.IsFalse(m2.Hijack.TryGrantBonusCharge(), "at capacity the bonus is refused");
            Assert.AreEqual(0, m2.Hijack.BonusChargesGranted);
        }

        /// <summary>
        /// Reproduces the prompt's "estimated upper bound": a saboteur who hijacks at every legal
        /// opportunity over the full 8-minute mission gets 6 hijacks, 7 with the bonus charge.
        /// </summary>
        [TestCase(false, 6)]
        [TestCase(true, 7)]
        public void MaximumHijacksPerMatchMatchesDesignEstimate(bool bonus, int expected)
        {
            var m = TestMatch.InGameplay(6, 3);
            var sab = TestMatch.Saboteur(m);
            var crew = TestMatch.Crew(m);
            bool bonusGiven = false;
            int victimIndex = 0;
            TestMatch.RunActiveThroughMeetings(m, m.Config.MissionTicks + 10, mm =>
            {
                if (mm.Phase != MatchPhase.Gameplay) return;
                if (bonus && !bonusGiven && mm.ActiveTick > TestMatch.Ticks(mm, 100)) bonusGiven = mm.Hijack.TryGrantBonusCharge();
                for (int i = 0; i < crew.Count; i++)
                {
                    var r = mm.RequestHijack(sab.Id, TestMatch.FirstChannel(crew[(victimIndex + i) % crew.Count]));
                    if (r == HijackRequestResult.Started) { victimIndex++; break; }
                }
            });
            Assert.AreEqual(MatchPhase.Results, m.Phase);
            Assert.AreEqual(expected, m.Result.Hijacks.Count);
        }

        [Test]
        public void EliminatedSaboteurCannotInterfere()
        {
            var m = TestMatch.InGameplay();
            var sab = TestMatch.Saboteur(m);
            TestMatch.ToVoting(m);
            foreach (var p in TestMatch.Crew(m)) m.SubmitVote(p.Id, VoteChoice.Against(sab.Id));
            TestMatch.FinishMeeting(m);
            Assert.IsTrue(sab.Eliminated);
            Assert.AreEqual(HijackRequestResult.AbilitiesDisabled, m.RequestHijack(sab.Id, TestMatch.FirstChannel(TestMatch.Crew(m)[0])));
            Assert.AreEqual(InputRejection.SenderNotActive, m.SubmitInput(TestMatch.Packet(m, sab.Id, TestMatch.FirstChannel(sab), 999)));
            Assert.AreEqual(0, m.Hijack.Charges);
        }
    }
}
