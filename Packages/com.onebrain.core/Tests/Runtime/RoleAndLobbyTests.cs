using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    public class RoleAndLobbyTests
    {
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void ChannelAssignmentCoversBodyWithoutOverlap(int players)
        {
            var ids = new List<PlayerId>();
            for (int i = 0; i < players; i++) ids.Add(new PlayerId(i));
            var a = RoleAssignmentService.AssignChannels(ids, new DeterministicRandom(5));
            var used = new HashSet<BodyChannel>();
            foreach (var kv in a)
            {
                Assert.GreaterOrEqual(kv.Value.Count, 1);
                foreach (var ch in kv.Value) Assert.IsTrue(used.Add(ch), ch + " assigned twice");
            }
            Assert.AreEqual(players, a.Count);
            foreach (var limb in BodyChannels.Limbs) Assert.IsTrue(used.Contains(limb), "every limb is human-driven");
            Assert.AreEqual(players == 4 ? 4 : 6, used.Count);
            if (players == 5)
                foreach (var kv in a)
                    if (kv.Value.Contains(BodyChannel.Head)) CollectionAssert.AreEquivalent(new[] { BodyChannel.Head, BodyChannel.Torso }, kv.Value);
        }

        [Test]
        public void SaboteurSelectionIsRoughlyUniformWithoutHistory()
        {
            var ids = new List<PlayerId>();
            for (int i = 0; i < 5; i++) ids.Add(new PlayerId(i));
            var counts = new int[5];
            var rng = new DeterministicRandom(123);
            const int trials = 20000;
            for (int t = 0; t < trials; t++) counts[RoleAssignmentService.PickSaboteur(ids, null, rng).Value]++;
            foreach (var c in counts) Assert.AreEqual(trials / 5.0, c, trials * 0.02);
        }

        [Test]
        public void HistoryMakesRepeatsRarerButNeverImpossible()
        {
            var ids = new List<PlayerId>();
            for (int i = 0; i < 4; i++) ids.Add(new PlayerId(i));
            var history = new RoleHistory();
            history.Record(ids[0]);
            var rng = new DeterministicRandom(9);
            int repeats = 0;
            const int trials = 20000;
            for (int t = 0; t < trials; t++) if (RoleAssignmentService.PickSaboteur(ids, history, rng) == ids[0]) repeats++;
            // weight 0.25 vs 1,1,1 => ~7.7%
            Assert.Greater(repeats, 0);
            Assert.Less(repeats, trials * 0.12);
        }

        [Test]
        public void SaboteurStreaksAreRareAcrossRematches()
        {
            var host = new PlayerSlot(new PlayerId(0), "Host");
            var room = new LobbyRoom(host, 77);
            for (int i = 1; i < 4; i++) Assert.AreEqual(LobbyJoinResult.Joined, room.Join(new PlayerSlot(new PlayerId(i), "P" + i)));
            int streaks = 0;
            PlayerId last = PlayerId.None;
            const int matches = 300;
            for (int n = 0; n < matches; n++)
            {
                foreach (var mbr in room.Members) room.SetReady(mbr.Id, true);
                var m = room.Start(host.Id);
                foreach (var p in m.Players.All) m.ReportClientLoaded(p.Id);
                m.Abort(MatchEndReason.HostLeft); // aborted matches don't count in history...
                Assert.IsFalse(room.InMatch);
                if (m.Players.Saboteur.Id == last) streaks++;
                last = m.Players.Saboteur.Id;
                room.History.Record(m.Players.Saboteur.Id); // ...so record manually to model completed matches
            }
            Assert.Less(streaks, matches * 0.15, "uniform selection would repeat ~25% of the time");
            Assert.AreEqual(matches, room.MatchesPlayed);
        }

        [Test]
        public void LobbyEnforcesCapacityReadinessAndHost()
        {
            var host = new PlayerSlot(new PlayerId(0), "Host");
            var room = new LobbyRoom(host, 1);
            Assert.AreEqual(6, room.Code.Length);
            Assert.AreEqual(LobbyJoinResult.AlreadyJoined, room.Join(host));
            for (int i = 1; i < 6; i++) room.Join(new PlayerSlot(new PlayerId(i), "P" + i));
            Assert.AreEqual(LobbyJoinResult.RoomFull, room.Join(new PlayerSlot(new PlayerId(6), "Late")));
            Assert.IsFalse(room.CanStart);
            foreach (var m in room.Members) room.SetReady(m.Id, true);
            Assert.IsTrue(room.CanStart);
            Assert.Throws<InvalidOperationException>(() => room.Start(new PlayerId(3)));
            var match = room.Start(host.Id);
            Assert.AreEqual(6, match.Players.Count);
            Assert.AreEqual(LobbyJoinResult.MatchInProgress, room.Join(new PlayerSlot(new PlayerId(9), "X")));
            Assert.IsFalse(room.CanStart, "readiness resets for the rematch");
        }

        [Test]
        public void RngIsDeterministicAndUnbiasedEnough()
        {
            var a = new DeterministicRandom(55);
            var b = new DeterministicRandom(55);
            for (int i = 0; i < 100; i++) Assert.AreEqual(a.NextULong(), b.NextULong());
            var r = new DeterministicRandom(1);
            for (int i = 0; i < 1000; i++)
            {
                int v = r.NextInt(7);
                Assert.IsTrue(v >= 0 && v < 7);
                double d = r.NextDouble();
                Assert.IsTrue(d >= 0 && d < 1);
            }
        }
    }
}
