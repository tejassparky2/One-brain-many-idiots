using Godot;
using OneBrain.Godot.Body;
using OneBrain.Godot.World;

namespace OneBrain.Godot.Game
{
    /// <summary>
    /// Lets a crew bot that owns a leg walk the body toward the next job along the kitchen navmesh
    /// (Recast, baked by <see cref="Crowd"/>). Bots never touch the hands - grabbing, chopping and
    /// stirring stay human - so a solo player or a small group still gets a body that goes where the
    /// work is, while any teammate can pilot the leg instead.
    /// </summary>
    public sealed class BotWalker
    {
        private Vector3[] _path;
        private int _i;
        private float _repath;
        private Vector3 _goal;

        public Vector2 Steer(ActiveRagdoll body, Crowd crowd, Vector3? goal, float dt)
        {
            if (goal == null || crowd == null || body.Fallen) { _path = null; return Vector2.Zero; }
            var here = body.PelvisPos; here.Y = 0;
            var g = goal.Value;
            _repath -= dt;
            if (_path == null || _repath <= 0f || g.DistanceTo(_goal) > 0.4f)
            {
                _goal = g;
                _path = crowd.Path(here, g, Crowd.KitchenLayer);
                _i = 0;
                _repath = 1.2f;
            }
            float toGoal = new Vector2(g.X - here.X, g.Z - here.Z).Length();
            if (toGoal < 0.3f) return Vector2.Zero;
            while (_i < _path.Length - 1 && new Vector2(_path[_i].X - here.X, _path[_i].Z - here.Z).Length() < 0.3f) _i++;
            var next = _path[_i];
            var dir = new Vector2(next.X - here.X, next.Z - here.Z);
            if (dir.LengthSquared() < 1e-4f) return Vector2.Zero;
            return dir.Normalized() * (toGoal < 0.9f ? 0.45f : 0.85f);
        }
    }
}
