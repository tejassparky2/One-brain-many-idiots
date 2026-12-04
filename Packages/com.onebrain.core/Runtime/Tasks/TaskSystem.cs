using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    [Flags]
    public enum InteractionType
    {
        None = 0,
        Grab = 1 << 0,
        Carry = 1 << 1,
        TwoHanded = 1 << 2,
        Operate = 1 << 3,
        Navigate = 1 << 4,
        Inspect = 1 << 5,
        Balance = 1 << 6,
    }

    public enum TaskState
    {
        Locked = 0,
        Available = 1,
        InProgress = 2,
        Recovery = 3,
        Completed = 4,
    }

    /// <summary>
    /// Data definition of a public task (ScriptableObject-friendly). Steps are completed in
    /// order by authoritative physics/trigger code on the server, never by client claims.
    /// </summary>
    [Serializable]
    public sealed class TaskDefinition
    {
        public string Id;
        public string Description;
        public string[] Prerequisites = Array.Empty<string>();
        /// <summary>Human-readable step names; their count is the task length.</summary>
        public string[] Steps = Array.Empty<string>();
        /// <summary>Indices of steps that become permanent once reached (setbacks roll back to the latest one).</summary>
        public int[] CheckpointAfterSteps = Array.Empty<int>();
        public string[] RequiredObjects = Array.Empty<string>();
        public InteractionType Interactions;
        public bool Required = true;
        /// <summary>Number of scheduled meeting slots that must have passed (held or skipped) before unlocking.</summary>
        public int RequiresMeetingSlotsPassed;
        public float RecoverySeconds = 3f;
        public int Difficulty = 1;
        /// <summary>Tags secret missions may target (e.g. "fragile", "ingredient").</summary>
        public string[] SabotageTags = Array.Empty<string>();
        public string FailureConditions = "";
        public string RecoveryConditions = "";

        public int StepCount => Steps.Length;
    }

    public sealed class TaskRuntime
    {
        public readonly TaskDefinition Definition;
        public TaskState State = TaskState.Locked;
        public int StepsCompleted;
        public int CheckpointedSteps;
        public int RecoveryEndsActiveTick;
        public int Setbacks;
        public int CompletedAtActiveTick = -1;

        public TaskRuntime(TaskDefinition def) { Definition = def; }
    }

    public enum TaskReportResult
    {
        Accepted = 0,
        UnknownTask,
        NotActive,
        OutOfOrder,
        AlreadyCompleted,
    }

    public sealed class TaskManager
    {
        private readonly BalanceConfig _config;
        private readonly Action<GameEvent> _emit;
        private readonly Dictionary<string, TaskRuntime> _byId = new Dictionary<string, TaskRuntime>();
        private readonly List<TaskRuntime> _ordered = new List<TaskRuntime>();

        public IReadOnlyList<TaskRuntime> Tasks => _ordered;

        public TaskManager(BalanceConfig config, IEnumerable<TaskDefinition> definitions, Action<GameEvent> emit)
        {
            _config = config;
            _emit = emit;
            foreach (var d in definitions)
            {
                if (string.IsNullOrEmpty(d.Id)) throw new ArgumentException("Task without id");
                if (d.StepCount == 0) throw new ArgumentException("Task " + d.Id + " has no steps");
                if (_byId.ContainsKey(d.Id)) throw new ArgumentException("Duplicate task " + d.Id);
                var rt = new TaskRuntime(d);
                _byId.Add(d.Id, rt);
                _ordered.Add(rt);
            }
            foreach (var rt in _ordered)
                foreach (var p in rt.Definition.Prerequisites)
                    if (!_byId.ContainsKey(p)) throw new ArgumentException("Task " + rt.Definition.Id + " has unknown prerequisite " + p);
            DetectCycles();
        }

        public TaskRuntime Get(string id) => _byId.TryGetValue(id, out var t) ? t : null;

        public bool AllRequiredCompleted
        {
            get
            {
                foreach (var t in _ordered) if (t.Definition.Required && t.State != TaskState.Completed) return false;
                return true;
            }
        }

        public int RequiredCompletedCount
        {
            get { int n = 0; foreach (var t in _ordered) if (t.Definition.Required && t.State == TaskState.Completed) n++; return n; }
        }

        public int RequiredCount
        {
            get { int n = 0; foreach (var t in _ordered) if (t.Definition.Required) n++; return n; }
        }

        /// <summary>Unlock tasks whose gates are met and finish recovery periods.</summary>
        public void Update(int activeTick, int meetingSlotsPassed)
        {
            foreach (var t in _ordered)
            {
                if (t.State == TaskState.Locked && PrerequisitesMet(t) && meetingSlotsPassed >= t.Definition.RequiresMeetingSlotsPassed)
                    SetState(t, TaskState.Available, activeTick);
                else if (t.State == TaskState.Recovery && activeTick >= t.RecoveryEndsActiveTick)
                    SetState(t, t.StepsCompleted > 0 ? TaskState.InProgress : TaskState.Available, activeTick);
            }
        }

        private bool PrerequisitesMet(TaskRuntime t)
        {
            foreach (var p in t.Definition.Prerequisites) if (_byId[p].State != TaskState.Completed) return false;
            return true;
        }

        /// <summary>Server physics reports that step <paramref name="stepIndex"/> was physically achieved.</summary>
        public TaskReportResult ReportStep(string taskId, int stepIndex, int activeTick)
        {
            if (!_byId.TryGetValue(taskId, out var t)) return TaskReportResult.UnknownTask;
            if (t.State == TaskState.Completed) return TaskReportResult.AlreadyCompleted;
            if (t.State != TaskState.Available && t.State != TaskState.InProgress) return TaskReportResult.NotActive;
            if (stepIndex != t.StepsCompleted) return TaskReportResult.OutOfOrder;

            t.StepsCompleted++;
            if (Array.IndexOf(t.Definition.CheckpointAfterSteps, stepIndex) >= 0) t.CheckpointedSteps = t.StepsCompleted;
            if (t.StepsCompleted >= t.Definition.StepCount)
            {
                t.CheckpointedSteps = t.StepsCompleted;
                t.CompletedAtActiveTick = activeTick;
                SetState(t, TaskState.Completed, activeTick);
            }
            else SetState(t, TaskState.InProgress, activeTick, force: true);
            return TaskReportResult.Accepted;
        }

        /// <summary>
        /// A recoverable setback (dropped dish, spilled pot). Rolls back to the last checkpoint and
        /// enters Recovery. Completed tasks are immutable: setbacks against them are ignored.
        /// </summary>
        public TaskReportResult ReportSetback(string taskId, int activeTick)
        {
            if (!_byId.TryGetValue(taskId, out var t)) return TaskReportResult.UnknownTask;
            if (t.State == TaskState.Completed) return TaskReportResult.AlreadyCompleted;
            if (t.State != TaskState.InProgress && t.State != TaskState.Available) return TaskReportResult.NotActive;
            t.StepsCompleted = t.CheckpointedSteps;
            t.Setbacks++;
            t.RecoveryEndsActiveTick = activeTick + _config.ToTicks(t.Definition.RecoverySeconds);
            SetState(t, TaskState.Recovery, activeTick, force: true);
            return TaskReportResult.Accepted;
        }

        private void SetState(TaskRuntime t, TaskState s, int activeTick, bool force = false)
        {
            if (t.State == s && !force) return;
            if (t.State == TaskState.Completed) throw new InvalidOperationException("Completed tasks are immutable");
            t.State = s;
            _emit(new TaskStateChangedEvent { Audience = Audience.Everyone, TaskId = t.Definition.Id, State = s, StepsCompleted = t.StepsCompleted, StepCount = t.Definition.StepCount });
        }

        private void DetectCycles()
        {
            var visiting = new HashSet<string>();
            var done = new HashSet<string>();
            foreach (var t in _ordered) Visit(t.Definition.Id, visiting, done);
        }

        private void Visit(string id, HashSet<string> visiting, HashSet<string> done)
        {
            if (done.Contains(id)) return;
            if (!visiting.Add(id)) throw new ArgumentException("Task prerequisite cycle at " + id);
            foreach (var p in _byId[id].Definition.Prerequisites) Visit(p, visiting, done);
            visiting.Remove(id);
            done.Add(id);
        }
    }
}
