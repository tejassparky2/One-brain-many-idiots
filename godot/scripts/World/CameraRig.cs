using Godot;

namespace OneBrain.Godot.World
{
    /// <summary>
    /// Overhead party camera: always looks north (so stick directions match the screen), follows the
    /// body loosely while keeping the room framed, eases in and out, shakes on impacts, and has a slow
    /// cinematic orbit for the title screen and streamer "camera" mode.
    /// </summary>
    public partial class CameraRig : Camera3D
    {
        public Node3D Target;
        public float Distance = 10.2f;
        public float Pitch = Mathf.DegToRad(54f);
        public bool Cinematic;
        public float Zoom = 1f;
        private Vector3 _focus = new Vector3(6f, 0.6f, 4.2f);
        private float _shake, _orbit, _cineT;
        private readonly RandomNumberGenerator _rng = new RandomNumberGenerator();

        public override void _Ready()
        {
            Fov = 50f;
            Current = true;
            Far = 120f;
        }

        public void Shake(float amount) => _shake = Mathf.Min(1f, _shake + amount);

        public void Snap()
        {
            if (Target != null) _focus = FocusFor(Target.GlobalPosition);
            Place(1f);
        }

        private static Vector3 FocusFor(Vector3 body)
        {
            // keep the room centre partly in frame: follow 65% of the body's offset from the middle
            var centre = new Vector3(6f, 0.6f, 4.9f);
            var b = new Vector3(body.X, 0.6f, body.Z);
            return centre.Lerp(b, 0.45f);
        }

        public override void _Process(double delta)
        {
            float dt = (float)delta;
            if (Target != null && IsInstanceValid(Target)) _focus = _focus.Lerp(FocusFor(Target.GlobalPosition), 1f - Mathf.Exp(-3.5f * dt));
            _shake = Mathf.Max(0f, _shake - dt * 2.2f);
            if (Cinematic) { _cineT += dt; _orbit = Mathf.Sin(_cineT * 0.15f) * 0.45f; }
            else _orbit = Mathf.Lerp(_orbit, 0f, 1f - Mathf.Exp(-2f * dt));
            Place(dt);
        }

        private void Place(float dt)
        {
            float dist = Distance * Zoom * (Cinematic ? 0.95f : 1f);
            float pitch = Cinematic ? Pitch - 0.12f : Pitch;
            var back = new Vector3(Mathf.Sin(_orbit), 0, Mathf.Cos(_orbit)) * Mathf.Cos(pitch) * dist;
            var pos = _focus + back + Vector3.Up * Mathf.Sin(pitch) * dist;
            if (_shake > 0f)
            {
                float s = _shake * _shake * 0.18f;
                pos += new Vector3(_rng.RandfRange(-s, s), _rng.RandfRange(-s, s), _rng.RandfRange(-s, s));
            }
            GlobalPosition = pos;
            LookAt(_focus, Vector3.Up);
        }

        /// <summary>World point under the mouse cursor (physics ray, else the floor plane).</summary>
        public Vector3 MouseWorld(Vector2 screen, uint mask)
        {
            var from = ProjectRayOrigin(screen);
            var dir = ProjectRayNormal(screen);
            var q = PhysicsRayQueryParameters3D.Create(from, from + dir * 60f, mask);
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
            if (hit.Count > 0) return (Vector3)hit["position"];
            if (Mathf.Abs(dir.Y) < 1e-4f) return from;
            float t = -from.Y / dir.Y;
            return from + dir * t;
        }
    }
}
