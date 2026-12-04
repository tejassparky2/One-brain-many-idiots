using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    /// <summary>Helpers that drive a MatchController the way the server loop and physics would.</summary>
    internal static class TestMatch
    {
        public static List<PlayerSlot> Slots(int count)
        {
            var list = new List<PlayerSlot>();
            for (int i = 0; i < count; i++) list.Add(new PlayerSlot(new PlayerId(i), "Player" + i));
            return list;
        }

        public static MatchController Create(int players = 4, ulong seed = 1, BalanceConfig config = null, RoleHistory history = null)
            => new MatchController(config ?? new BalanceConfig(), KitchenCatastrophe.Create(), Slots(players), seed, history);

        public static MatchController InGameplay(int players = 4, ulong seed = 1, BalanceConfig config = null)
        {
            var m = Create(players, seed, config);
            ToGameplay(m);
            return m;
        }

        public static void ToGameplay(MatchController m)
        {
            foreach (var p in m.Players.All) m.ReportClientLoaded(p.Id);
            int guard = 0;
            while (m.Phase != MatchPhase.Gameplay)
            {
                m.Tick();
                if (++guard > 100000) Assert.Fail("Never reached gameplay");
            }
        }

        public static int Ticks(MatchController m, float seconds) => m.Config.ToTicks(seconds);

        public static void TickN(MatchController m, int n)
        {
            for (int i = 0; i < n; i++) m.Tick();
        }

        /// <summary>Ticks until the active mission clock reaches <paramref name="activeTick"/> (or a meeting/end interrupts).</summary>
        public static void RunActiveUntil(MatchController m, int activeTick)
        {
            int guard = 0;
            while (m.ActiveTick < activeTick && m.Phase == MatchPhase.Gameplay)
            {
                m.Tick();
                if (++guard > 1000000) Assert.Fail("RunActiveUntil runaway");
            }
        }

        /// <summary>Advances through gameplay and any meetings (all players skip) until the active clock hits the target.</summary>
        public static void RunActiveThroughMeetings(MatchController m, int activeTick, Action<MatchController> eachTick = null)
        {
            int guard = 0;
            while (m.ActiveTick < activeTick && m.Phase != MatchPhase.Results)
            {
                if (m.Phase == MatchPhase.Voting)
                    foreach (var p in m.Players.All) m.SubmitVote(p.Id, VoteChoice.Skip);
                m.Tick();
                eachTick?.Invoke(m);
                if (++guard > 2000000) Assert.Fail("RunActiveThroughMeetings runaway");
            }
        }

        public static void ToVoting(MatchController m)
        {
            int guard = 0;
            while (m.Phase != MatchPhase.Voting)
            {
                m.Tick();
                if (++guard > 1000000) Assert.Fail("Never reached voting");
            }
        }

        /// <summary>From Voting: closes the ballot and returns to Gameplay.</summary>
        public static void FinishMeeting(MatchController m)
        {
            int guard = 0;
            while (m.Phase == MatchPhase.Voting || m.Phase == MatchPhase.Resolution || m.Phase == MatchPhase.Discussion)
            {
                m.Tick();
                if (++guard > 100000) Assert.Fail("Meeting never finished");
            }
        }

        public static PlayerSession Saboteur(MatchController m) => m.Players.Saboteur;

        public static List<PlayerSession> Crew(MatchController m)
        {
            var list = new List<PlayerSession>();
            foreach (var p in m.Players.All) if (p.Role == Role.Crew) list.Add(p);
            return list;
        }

        public static BodyChannel FirstChannel(PlayerSession p) => p.AssignedChannels[0];

        public static void CompleteTask(MatchController m, string taskId)
        {
            var t = m.Tasks.Get(taskId);
            while (t.State != TaskState.Completed)
            {
                if (m.Phase == MatchPhase.Results) Assert.Fail("Match ended before " + taskId + " completed");
                if (t.State == TaskState.Locked || t.State == TaskState.Recovery || m.Phase != MatchPhase.Gameplay) { m.Tick(); continue; }
                Assert.AreEqual(TaskReportResult.Accepted, m.ReportTaskStep(taskId, t.StepsCompleted), "step of " + taskId);
            }
        }

        public static InputPacket Packet(MatchController m, PlayerId sender, BodyChannel ch, uint seq, float x = 0.5f, float y = 0f, bool grab = false)
            => new InputPacket { Sender = sender, Epoch = m.Players.Get(sender).SessionEpoch, Sequence = seq, Channel = ch, AxisX = x, AxisY = y, Grab = grab };

        /// <summary>Plays a whole match with tasks finished in order as soon as gates allow.</summary>
        public static void PlayCrewWin(MatchController m)
        {
            CompleteTask(m, "gather_ingredients");
            CompleteTask(m, "clean_station");
            CompleteTask(m, "chop_vegetables");
            CompleteTask(m, "cook_soup");
            RunActiveThroughMeetings(m, m.Config.ToTicks(m.Config.MeetingTimesSeconds[0]) + 1);
            CompleteTask(m, "serve_customer");
            m.Tick();
        }
    }
}
