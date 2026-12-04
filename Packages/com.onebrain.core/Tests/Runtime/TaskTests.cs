using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace OneBrain.Core.Tests
{
    public class TaskTests
    {
        private static TaskManager Manager(params TaskDefinition[] defs) => new TaskManager(new BalanceConfig(), defs, _ => { });

        private static TaskDefinition Def(string id, int steps, string[] prereq = null, int[] checkpoints = null, int meetings = 0)
        {
            var s = new string[steps];
            for (int i = 0; i < steps; i++) s[i] = id + "_step" + i;
            return new TaskDefinition { Id = id, Steps = s, Prerequisites = prereq ?? Array.Empty<string>(), CheckpointAfterSteps = checkpoints ?? Array.Empty<int>(), RequiresMeetingSlotsPassed = meetings };
        }

        [Test]
        public void StepsMustBeReportedInOrder()
        {
            var tm = Manager(Def("a", 3));
            tm.Update(0, 0);
            Assert.AreEqual(TaskReportResult.OutOfOrder, tm.ReportStep("a", 1, 0));
            Assert.AreEqual(TaskReportResult.Accepted, tm.ReportStep("a", 0, 0));
            Assert.AreEqual(TaskReportResult.OutOfOrder, tm.ReportStep("a", 0, 0), "duplicate step report");
            Assert.AreEqual(TaskReportResult.UnknownTask, tm.ReportStep("nope", 0, 0));
        }

        [Test]
        public void PrerequisitesAndMeetingGatesControlUnlocking()
        {
            var tm = Manager(Def("a", 1), Def("b", 1, new[] { "a" }), Def("final", 1, new[] { "b" }, meetings: 1));
            tm.Update(0, 0);
            Assert.AreEqual(TaskState.Available, tm.Get("a").State);
            Assert.AreEqual(TaskState.Locked, tm.Get("b").State);
            Assert.AreEqual(TaskReportResult.NotActive, tm.ReportStep("b", 0, 0));
            tm.ReportStep("a", 0, 0);
            tm.Update(1, 0);
            tm.ReportStep("b", 0, 1);
            tm.Update(2, 0);
            Assert.AreEqual(TaskState.Locked, tm.Get("final").State, "finale waits for the first meeting");
            tm.Update(3, 1);
            Assert.AreEqual(TaskState.Available, tm.Get("final").State);
        }

        [Test]
        public void SetbackRollsBackToCheckpointAndRecovers()
        {
            var cfg = new BalanceConfig();
            var def = Def("serve", 4, checkpoints: new[] { 1 });
            def.RecoverySeconds = 2f;
            var tm = new TaskManager(cfg, new[] { def }, _ => { });
            tm.Update(0, 0);
            tm.ReportStep("serve", 0, 0);
            tm.ReportStep("serve", 1, 0);
            tm.ReportStep("serve", 2, 0);
            Assert.AreEqual(3, tm.Get("serve").StepsCompleted);
            Assert.AreEqual(TaskReportResult.Accepted, tm.ReportSetback("serve", 10));
            var t = tm.Get("serve");
            Assert.AreEqual(TaskState.Recovery, t.State);
            Assert.AreEqual(2, t.StepsCompleted, "checkpointed progress survives");
            Assert.AreEqual(TaskReportResult.NotActive, tm.ReportStep("serve", 2, 11), "no progress during recovery");
            tm.Update(10 + cfg.ToTicks(2f), 0);
            Assert.AreEqual(TaskState.InProgress, t.State);
            Assert.AreEqual(TaskReportResult.Accepted, tm.ReportStep("serve", 2, 200));
        }

        [Test]
        public void CompletedTasksAreImmutable()
        {
            var tm = Manager(Def("a", 1));
            tm.Update(0, 0);
            tm.ReportStep("a", 0, 0);
            Assert.AreEqual(TaskState.Completed, tm.Get("a").State);
            Assert.AreEqual(TaskReportResult.AlreadyCompleted, tm.ReportSetback("a", 1));
            Assert.AreEqual(TaskReportResult.AlreadyCompleted, tm.ReportStep("a", 0, 1));
            Assert.AreEqual(TaskState.Completed, tm.Get("a").State);
            Assert.IsTrue(tm.AllRequiredCompleted);
        }

        [Test]
        public void InvalidDefinitionsAreRejected()
        {
            Assert.Throws<ArgumentException>(() => Manager(Def("a", 1, new[] { "b" }), Def("b", 1, new[] { "a" })), "cycle");
            Assert.Throws<ArgumentException>(() => Manager(Def("a", 1, new[] { "ghost" })), "unknown prerequisite");
            Assert.Throws<ArgumentException>(() => Manager(Def("a", 1), Def("a", 2)), "duplicate");
            Assert.Throws<ArgumentException>(() => Manager(Def("a", 0)), "no steps");
        }

        [Test]
        public void KitchenMapIsCompletableAndFinaleIsGatedBehindFirstMeeting()
        {
            var map = KitchenCatastrophe.Create();
            var tm = new TaskManager(new BalanceConfig(), map.Tasks, _ => { });
            Assert.AreEqual(5, tm.RequiredCount);
            var m = TestMatch.InGameplay();
            TestMatch.CompleteTask(m, "gather_ingredients");
            TestMatch.CompleteTask(m, "chop_vegetables");
            TestMatch.CompleteTask(m, "cook_soup");
            m.Tick();
            Assert.AreEqual(TaskState.Locked, m.Tasks.Get("serve_customer").State);
            Assert.Less(m.ActiveTick, TestMatch.Ticks(m, 150));
            var mission = new List<string>();
            foreach (var t in map.SecretMissions) mission.Add(t.Id);
            Assert.GreaterOrEqual(mission.Count, m.Config.SecretMissionsPerMatch);
        }

        [Test]
        public void TaskReportsOutsideGameplayAreIgnored()
        {
            var m = TestMatch.InGameplay();
            TestMatch.RunActiveUntil(m, TestMatch.Ticks(m, 150));
            Assert.AreEqual(MatchPhase.Discussion, m.Phase);
            Assert.AreEqual(TaskReportResult.NotActive, m.ReportTaskStep("gather_ingredients", 0));
            Assert.IsNull(m.ReportPhysicalEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectReleased, Channel = BodyChannel.LeftArm }));
        }
    }
}
