using System.Collections.Generic;
using System.Linq;
using OneBrain.Core;
using OneBrain.Game.Sim;

namespace OneBrain.Godot.Game
{
    /// <summary>
    /// Task tracking for Practice mode (one player, whole body, no Saboteur): the same task graph as a
    /// match, with prerequisites but no meetings, evidence or votes.
    /// </summary>
    public sealed class PracticeBridge : IMatchBridge
    {
        public readonly MapDefinition Map = KitchenCatastrophe.Create();
        private readonly Dictionary<string, int> _steps = new Dictionary<string, int>();
        public readonly List<string> Log = new List<string>();

        public PracticeBridge() { foreach (var t in Map.Tasks) _steps[t.Id] = 0; }

        private TaskDefinition Def(string id) => Map.Tasks.FirstOrDefault(t => t.Id == id);

        public TaskState TaskState(string id)
        {
            var d = Def(id);
            if (d == null) return Core.TaskState.Locked;
            if (_steps[id] >= d.Steps.Length) return Core.TaskState.Completed;
            if (d.Prerequisites.Any(p => TaskState(p) != Core.TaskState.Completed)) return Core.TaskState.Locked;
            return _steps[id] > 0 ? Core.TaskState.InProgress : Core.TaskState.Available;
        }

        public int TaskSteps(string id) => _steps.TryGetValue(id, out int n) ? n : 0;

        public bool ReportStep(string id, int step)
        {
            var s = TaskState(id);
            if ((s != Core.TaskState.Available && s != Core.TaskState.InProgress) || _steps[id] != step) return false;
            _steps[id] = step + 1;
            Log.Add(Def(id).Steps[step]);
            return true;
        }

        public void ReportSetback(string id)
        {
            var d = Def(id);
            int keep = 0;
            foreach (int c in d.CheckpointAfterSteps) if (c < _steps[id]) keep = System.Math.Max(keep, c + 1);
            _steps[id] = keep;
        }

        public void ReportEvent(PhysicalEvent evt) { }

        public bool AllDone => Map.Tasks.Where(t => t.Required).All(t => TaskState(t.Id) == Core.TaskState.Completed);
    }
}
