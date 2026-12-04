using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    public class BodyInputRouterTests
    {
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void EveryChannelHasExactlyOneEffectiveSource(int players)
        {
            var m = TestMatch.InGameplay(players);
            int humanChannels = 0;
            foreach (var ch in BodyChannels.All)
            {
                var eff = m.Router.GetEffective(ch);
                Assert.AreNotEqual(ControlSource.Frozen, eff.Source);
                if (eff.Source == ControlSource.Owner) humanChannels++;
                else Assert.AreEqual(ControlSource.AutomaticAssist, eff.Source);
            }
            Assert.AreEqual(players == 4 ? 4 : 6, humanChannels);
            if (players == 4)
            {
                Assert.AreEqual(ControlSource.AutomaticAssist, m.Router.GetEffective(BodyChannel.Head).Source);
                Assert.AreEqual(ControlSource.AutomaticAssist, m.Router.GetEffective(BodyChannel.Torso).Source);
            }
            CollectionAssert.IsEmpty(m.Router.CheckInvariants());
        }

        [Test]
        public void OwnerInputIsAcceptedAndOthersAreRejected()
        {
            var m = TestMatch.InGameplay();
            var a = m.Players.All[0];
            var b = m.Players.All[1];
            var chA = TestMatch.FirstChannel(a);

            Assert.AreEqual(InputRejection.Accepted, m.SubmitInput(TestMatch.Packet(m, a.Id, chA, 1, 0.7f)));
            Assert.AreEqual(0.7f, m.Router.GetEffective(chA).Input.AxisX, 1e-5);
            Assert.AreEqual(InputRejection.NotController, m.SubmitInput(TestMatch.Packet(m, b.Id, chA, 1, -1f)));
            Assert.AreEqual(0.7f, m.Router.GetEffective(chA).Input.AxisX, 1e-5, "foreign input must not change the channel");
            Assert.AreEqual(InputRejection.UnknownSender, m.SubmitInput(new InputPacket { Sender = new PlayerId(99), Channel = chA, Sequence = 5 }));
        }

        [Test]
        public void StaleSequenceAndInvalidNumbersAreDiscarded()
        {
            var m = TestMatch.InGameplay();
            var a = m.Players.All[0];
            var ch = TestMatch.FirstChannel(a);
            Assert.AreEqual(InputRejection.Accepted, m.SubmitInput(TestMatch.Packet(m, a.Id, ch, 10)));
            Assert.AreEqual(InputRejection.StaleSequence, m.SubmitInput(TestMatch.Packet(m, a.Id, ch, 10)));
            Assert.AreEqual(InputRejection.StaleSequence, m.SubmitInput(TestMatch.Packet(m, a.Id, ch, 3)));
            Assert.AreEqual(InputRejection.InvalidNumbers, m.SubmitInput(TestMatch.Packet(m, a.Id, ch, 11, float.NaN)));
            Assert.AreEqual(InputRejection.InvalidNumbers, m.SubmitInput(TestMatch.Packet(m, a.Id, ch, 12, float.PositiveInfinity)));
            Assert.AreEqual(InputRejection.InvalidNumbers, m.SubmitInput(new InputPacket { Sender = a.Id, Sequence = 13, Channel = (BodyChannel)42 }));
        }

        [Test]
        public void OutOfRangeAxesAreClampedToUnitCircle()
        {
            var m = TestMatch.InGameplay();
            var a = m.Players.All[0];
            var ch = TestMatch.FirstChannel(a);
            m.SubmitInput(TestMatch.Packet(m, a.Id, ch, 1, 50f, 50f));
            var input = m.Router.GetEffective(ch).Input;
            Assert.LessOrEqual(input.AxisX * input.AxisX + input.AxisY * input.AxisY, 1.0001f);
        }

        [Test]
        public void ExcessivePacketsPerTickAreRateLimited()
        {
            var m = TestMatch.InGameplay();
            var a = m.Players.All[0];
            var ch = TestMatch.FirstChannel(a);
            for (uint i = 1; i <= BodyInputRouter.MaxPacketsPerPlayerPerTick; i++)
                Assert.AreEqual(InputRejection.Accepted, m.SubmitInput(TestMatch.Packet(m, a.Id, ch, i)));
            Assert.AreEqual(InputRejection.RateLimited, m.SubmitInput(TestMatch.Packet(m, a.Id, ch, 100)));
            m.Tick();
            Assert.AreEqual(InputRejection.Accepted, m.SubmitInput(TestMatch.Packet(m, a.Id, ch, 101)));
        }

        [Test]
        public void InputsAreFrozenOutsideSimulation()
        {
            var m = TestMatch.Create();
            foreach (var p in m.Players.All) m.ReportClientLoaded(p.Id);
            Assert.AreEqual(MatchPhase.RoleAssignment, m.Phase);
            var a = m.Players.All[0];
            Assert.AreEqual(InputRejection.InputsDisabled, m.SubmitInput(TestMatch.Packet(m, a.Id, TestMatch.FirstChannel(a), 1)));
            foreach (var ch in BodyChannels.All) Assert.AreEqual(ControlSource.Frozen, m.Router.GetEffective(ch).Source);
        }

        [Test]
        public void ControlTransferKeepsGripButZeroesMotion()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 31));
            var sab = TestMatch.Saboteur(m);
            var victim = TestMatch.Crew(m)[0];
            var ch = TestMatch.FirstChannel(victim);
            m.SubmitInput(TestMatch.Packet(m, victim.Id, ch, 1, 0.9f, 0f, grab: true));

            Assert.AreEqual(HijackRequestResult.Started, m.RequestHijack(sab.Id, ch));
            var eff = m.Router.GetEffective(ch);
            Assert.AreEqual(ControlSource.Hijacker, eff.Source);
            Assert.AreEqual(sab.Id, eff.Controller);
            Assert.IsTrue(eff.Input.Grab, "a hand holding the cake keeps holding it until the new controller acts");
            Assert.AreEqual(0f, eff.Input.AxisX);
        }

        [Test]
        public void IdleChannelIsFlaggedForAssistanceUnderIdenticalRules()
        {
            var m = TestMatch.InGameplay();
            var a = m.Players.All[0];
            var ch = TestMatch.FirstChannel(a);
            Assert.IsFalse(m.Router.GetEffective(ch).Idle);
            TestMatch.RunActiveUntil(m, m.ActiveTick + TestMatch.Ticks(m, m.Config.InactivitySeconds) + 2);
            Assert.IsTrue(m.Router.GetEffective(ch).Idle);
            m.SubmitInput(TestMatch.Packet(m, a.Id, ch, 1, 1f));
            Assert.IsFalse(m.Router.GetEffective(ch).Idle);
        }

        [Test]
        public void ControllerHistoryReportsEveryoneInWindow()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 31));
            var sab = TestMatch.Saboteur(m);
            var victim = TestMatch.Crew(m)[0];
            var ch = TestMatch.FirstChannel(victim);
            int before = m.ActiveTick;
            m.RequestHijack(sab.Id, ch);
            TestMatch.TickN(m, 10);
            var during = m.Router.ControllersDuring(ch, m.ActiveTick - 5, m.ActiveTick);
            Assert.AreEqual(1, during.Count);
            Assert.IsTrue(during.Contains(sab.Id));
            var spanning = m.Router.ControllersDuring(ch, before - 5, m.ActiveTick);
            Assert.IsTrue(spanning.Contains(sab.Id) && spanning.Contains(victim.Id));
        }
    }
}
