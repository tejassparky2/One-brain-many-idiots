using OneBrain.Core;

namespace OneBrain.Game.Sim
{
    /// <summary>Connects the kitchen simulation to the authoritative rules.</summary>
    public sealed class MatchBridge : IMatchBridge
    {
        private readonly MatchController _match;
        public MatchBridge(MatchController match) { _match = match; }

        public TaskState TaskState(string taskId) => _match.Tasks.Get(taskId)?.State ?? Core.TaskState.Locked;
        public int TaskSteps(string taskId) => _match.Tasks.Get(taskId)?.StepsCompleted ?? 0;
        public bool ReportStep(string taskId, int stepIndex) => _match.ReportTaskStep(taskId, stepIndex) == TaskReportResult.Accepted;
        public void ReportSetback(string taskId) => _match.ReportTaskSetback(taskId);
        public void ReportEvent(PhysicalEvent evt) => _match.ReportPhysicalEvent(evt);
    }
}
