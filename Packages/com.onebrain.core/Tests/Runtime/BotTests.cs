using System.Collections.Generic;
using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    public class BotTests
    {
        private static MatchController WithBots(int humans, int bots, ulong seed = 1)
        {
            var slots = new List<PlayerSlot>();
            for (int i = 0; i < humans; i++) slots.Add(new PlayerSlot(new PlayerId(i), "H" + i));
            for (int i = 0; i < bots; i++) slots.Add(new PlayerSlot(new PlayerId(100 + i), "Bot" + i, true));
            var m = new MatchController(new BalanceConfig(), KitchenCatastrophe.Create(), slots, seed);
            for (int i = 0; i < humans; i++) m.ReportClientLoaded(new PlayerId(i));
            Assert.AreEqual(MatchPhase.RoleAssignment, m.Phase, "bots never block loading");
            while (m.Phase != MatchPhase.Gameplay) m.Tick();
            return m;
        }

        [Test]
        public void BotChannelsAreAssistedAndPilotableByHumans()
        {
            var m = WithBots(2, 2);
            var bot = m.Players.Get(new PlayerId(100));
            var ch = bot.AssignedChannels[0];
            Assert.AreEqual(ControlSource.AutomaticAssist, m.Router.GetEffective(ch).Source);
            Assert.AreEqual(PilotRequestResult.Accepted, m.RequestPilot(new PlayerId(0), ch));
            Assert.AreEqual(new PlayerId(0), m.Router.GetEffective(ch).Controller);
            CollectionAssert.IsEmpty(m.Router.CheckInvariants());
        }

        [Test]
        public void BotSaboteurCanHijackHumansAndDriveTheirChannel()
        {
            for (ulong seed = 1; seed < 200; seed++)
            {
                var m = WithBots(1, 3, seed);
                var sab = m.Players.Saboteur;
                if (!sab.IsBot) continue;
                var human = m.Players.Get(new PlayerId(0));
                TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 31));
                var target = human.AssignedChannels[0];
                Assert.AreEqual(HijackRequestResult.Started, m.RequestHijack(sab.Id, target));
                Assert.AreEqual(InputRejection.Accepted, m.SubmitInput(new InputPacket { Sender = sab.Id, Sequence = 1, Channel = target, AxisX = 1 }));
                return;
            }
            Assert.Fail("no seed made a bot the saboteur");
        }

        [Test]
        public void MatchAbortsWhenEveryHumanLeaves()
        {
            var m = WithBots(1, 3);
            m.OnPlayerDisconnected(new PlayerId(0));
            TestMatch.TickN(m, TestMatch.Ticks(m, m.Config.ReconnectGraceSeconds) + 2);
            Assert.AreEqual(MatchOutcome.Aborted, m.Result.Outcome);
        }

        [Test]
        public void LobbyTreatsBotsAsReady()
        {
            var host = new PlayerSlot(new PlayerId(0), "Host");
            var room = new LobbyRoom(host, 3);
            for (int i = 1; i < 4; i++) room.Join(new PlayerSlot(new PlayerId(i), "Bot" + i, true));
            Assert.IsFalse(room.CanStart);
            room.SetReady(host.Id, true);
            Assert.IsTrue(room.CanStart);
            var match = room.Start(host.Id);
            Assert.AreEqual(4, match.Players.Count);
        }
    }
}
