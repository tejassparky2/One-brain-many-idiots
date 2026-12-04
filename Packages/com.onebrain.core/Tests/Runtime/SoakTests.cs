using System.Collections.Generic;
using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    /// <summary>
    /// Randomized whole-match fuzzing: every client does arbitrary (often invalid) things every
    /// tick. Checks rules invariants after every tick. This finds state machine and authority
    /// bugs; it says nothing about whether the game is fun.
    /// </summary>
    public class SoakTests
    {
        private const int Matches = 120;
        /// <summary>Per-tick chance (per 100,000) that physics reports task progress; varied so timeouts and wins both occur.</summary>
        private static readonly int[] TaskRatesPer100k = { 0, 40, 70, 100, 400 };

        [Test]
        public void RandomizedMatchesKeepEveryInvariant()
        {
            var outcomes = new Dictionary<MatchOutcome, int>();
            for (int n = 0; n < Matches; n++)
            {
                ulong seed = (ulong)(1000 + n);
                var chaos = new DeterministicRandom(seed * 31);
                int players = 4 + n % 3;
                var m = TestMatch.Create(players, seed);
                foreach (var p in m.Players.All) m.ReportClientLoaded(p.Id);

                var seq = new Dictionary<PlayerId, uint>();
                var completedTicks = new Dictionary<string, int>();
                int guard = 0;

                while (m.Phase != MatchPhase.Results)
                {
                    Act(m, chaos, seq, TaskRatesPer100k[n % TaskRatesPer100k.Length]);
                    int activeBefore = m.ActiveTick;
                    var phaseBefore = m.Phase;
                    m.Tick();
                    Check(m, activeBefore, phaseBefore, completedTicks, seed);
                    Assert.Less(++guard, 200000, "match never ended, seed " + seed);
                }

                int ended = 0;
                foreach (var e in m.Log.OfType<MatchEndedEvent>()) ended++;
                Assert.AreEqual(1, ended, "seed " + seed);
                Assert.LessOrEqual(m.Result.Hijacks.Count, 7, "hijack budget exceeded, seed " + seed);
                outcomes.TryGetValue(m.Result.Outcome, out int c);
                outcomes[m.Result.Outcome] = c + 1;
            }
            TestContext.WriteLine("Outcomes over " + Matches + " chaotic matches:");
            foreach (var kv in outcomes) TestContext.WriteLine("  " + kv.Key + ": " + kv.Value);
        }

        private static void Act(MatchController m, DeterministicRandom r, Dictionary<PlayerId, uint> seq, int taskRatePer100k)
        {
            if (r.NextInt(100000) < taskRatePer100k)
            {
                foreach (var t in m.Tasks.Tasks)
                    if (t.State == TaskState.Available || t.State == TaskState.InProgress) { m.ReportTaskStep(t.Definition.Id, r.NextInt(5) == 0 ? 99 : t.StepsCompleted); break; }
            }

            var all = m.Players.All;
            var actor = all[r.NextInt(all.Count)];
            int roll = r.NextInt(1000);

            if (roll < 400)
            {
                seq.TryGetValue(actor.Id, out uint s);
                // Sometimes replay an old sequence number or send garbage.
                uint use = r.NextInt(10) == 0 && s > 3 ? s - 3 : ++s;
                seq[actor.Id] = s;
                var ch = (BodyChannel)r.NextInt(BodyChannels.Count);
                float x = r.NextInt(50) == 0 ? float.NaN : (float)(r.NextDouble() * 4 - 2);
                m.SubmitInput(new InputPacket { Sender = actor.Id, Epoch = actor.SessionEpoch - (r.NextInt(30) == 0 ? 1 : 0), Sequence = use, Channel = ch, AxisX = x, AxisY = (float)r.NextDouble(), Grab = r.NextInt(2) == 0 });
            }
            else if (roll < 430) m.RequestHijack(actor.Id, (BodyChannel)r.NextInt(BodyChannels.Count));
            else if (roll < 470 && m.Phase == MatchPhase.Voting)
            {
                var target = all[r.NextInt(all.Count)].Id;
                m.SubmitVote(actor.Id, r.NextInt(4) == 0 ? VoteChoice.Skip : VoteChoice.Against(target));
            }
            else if (roll < 471)
            {
                var t = m.Tasks.Tasks[r.NextInt(m.Tasks.Tasks.Count)];
                m.ReportTaskSetback(t.Definition.Id);
            }
            else if (roll < 500)
            {
                m.ReportPhysicalEvent(new PhysicalEvent
                {
                    Kind = (PhysicalEventKind)r.NextInt(7),
                    Channel = r.NextInt(4) == 0 ? (BodyChannel?)null : (BodyChannel)r.NextInt(BodyChannels.Count),
                    ObjectTag = r.NextInt(2) == 0 ? "tomato" : "soup_bowl",
                    ObjectId = "thing",
                });
            }
            else if (roll < 502) m.OnPlayerDisconnected(actor.Id);
            else if (roll < 510) m.OnPlayerReconnected(actor.Id);
            else if (roll < 515) m.RequestPilot(actor.Id, (BodyChannel)r.NextInt(BodyChannels.Count));
            else if (roll < 517) m.ReleasePilot(actor.Id);
        }

        private static void Check(MatchController m, int activeBefore, MatchPhase phaseBefore, Dictionary<string, int> completed, ulong seed)
        {
            string ctx = " (seed " + seed + ", tick " + m.ServerTick + ", phase " + m.Phase + ")";
            var errors = m.Router.CheckInvariants();
            if (errors.Count > 0) Assert.Fail(string.Join("; ", errors) + ctx);

            Assert.LessOrEqual(m.ActiveTick, m.Config.MissionTicks, "active clock overran" + ctx);
            Assert.GreaterOrEqual(m.ActiveTick, activeBefore, ctx);
            if (phaseBefore != MatchPhase.Gameplay) Assert.AreEqual(activeBefore, m.ActiveTick, "active clock moved outside gameplay" + ctx);

            Assert.GreaterOrEqual(m.Hijack.Charges, 0, ctx);
            Assert.LessOrEqual(m.Hijack.Charges, m.Config.MaxHijackCharges, ctx);
            Assert.LessOrEqual(m.Hijack.BonusChargesGranted, m.Config.MaxBonusChargesPerMatch, ctx);
            if (m.Hijack.Active != null)
            {
                Assert.AreEqual(MatchPhase.Gameplay, m.Phase, "hijack outside gameplay" + ctx);
                Assert.IsTrue(m.Players.Get(m.Hijack.Active.Saboteur).IsActive, ctx);
                Assert.LessOrEqual(m.ActiveTick - m.Hijack.Active.StartActiveTick, m.Config.ToTicks(m.Config.HijackDurationSeconds), "hijack overran" + ctx);
            }

            foreach (var t in m.Tasks.Tasks)
            {
                if (completed.ContainsKey(t.Definition.Id)) Assert.AreEqual(TaskState.Completed, t.State, "completed task reverted" + ctx);
                else if (t.State == TaskState.Completed) completed[t.Definition.Id] = m.ActiveTick;
                Assert.LessOrEqual(t.CheckpointedSteps, t.StepsCompleted, ctx);
            }

            var sab = m.Players.Saboteur;
            if (sab != null && (sab.Eliminated || sab.Departed)) Assert.IsFalse(m.Hijack.Enabled, ctx);
            if (m.Phase == MatchPhase.Results)
            {
                if (m.Result.Outcome == MatchOutcome.CrewVictory) Assert.IsTrue(m.Tasks.AllRequiredCompleted, ctx);
                if (m.Result.Outcome == MatchOutcome.SaboteurVictory) Assert.IsFalse(m.Tasks.AllRequiredCompleted, ctx);
            }
        }
    }
}
