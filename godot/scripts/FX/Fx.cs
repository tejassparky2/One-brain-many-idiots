using System.Collections.Generic;
using Godot;
using OneBrain.Game.Sim;
using OneBrain.Godot.World;

namespace OneBrain.Godot.FX
{
    /// <summary>Turns world events into juice: particle bursts, pop-up words, camera shake and sounds.</summary>
    public partial class Fx : Node3D
    {
        public CameraRig Camera;
        private sealed class Pop { public Label3D Label; public float T, Life; public Vector3 Vel; }
        private readonly List<Pop> _pops = new List<Pop>();

        private static Vector3 At(Vec2 p, float y) => new Vector3(p.X, y, p.Y);

        public void Play(WorldEvent e)
        {
            var p = At(e.Pos, Kitchen.H + 0.2f);
            switch (e.Kind)
            {
                case WorldEventKind.Grab: Sfx.Play("grab", 1f, 0.5f); break;
                case WorldEventKind.Drop: Sfx.Play("drop"); Burst(At(e.Pos, 0.05f), "#e8e2d6", 10, 1.5f, 0.06f); break;
                case WorldEventKind.Throw: Sfx.Play("whoosh"); Vfx.Play(this, Vfx.Wind, p, 0.12f, 1.6f); Word(p, "YEET!", "#ffd43b"); break;
                case WorldEventKind.Break: Sfx.Play("crash"); Burst(At(e.Pos, 0.2f), "#fbf7ef", 24, 3.5f, 0.05f); Vfx.Play(this, Vfx.Smash, At(e.Pos, 0.15f), 0.35f); Word(p, "CRASH!", "#ff6b6b", 1.3f); Camera?.Shake(0.45f); break;
                case WorldEventKind.Spill: Sfx.Play("splash"); Burst(At(e.Pos, 0.4f), "#e0602a", 36, 3f, 0.05f); Word(p, "SPLASH!", "#ff922b", 1.3f); Camera?.Shake(0.3f); break;
                case WorldEventKind.Fall: Sfx.Play("thud"); Sfx.Play("boing", 0.8f); Burst(At(e.Pos, 0.1f), "#d6c4aa", 20, 2f, 0.08f); Vfx.Play(this, Vfx.Impact, At(e.Pos, 0.2f), 0.4f); Word(At(e.Pos, 1.8f), "OOF!", "#ffffff", 1.4f); Camera?.Shake(0.6f); break;
                case WorldEventKind.Chop: Sfx.Play("chop"); Burst(p, "#ff8a3d", 8, 2f, 0.03f); Word(p, "CHOP!", "#ffd43b", 0.8f); break;
                case WorldEventKind.ChopSlip: Sfx.Play("clang", 1.4f, 0.6f); Word(p, e.Text == "hold it steady" ? "HOLD IT STEADY!" : "NOTHING TO CHOP", "#ff6b6b", 0.8f); break;
                case WorldEventKind.Dial: Sfx.Play("click"); Word(p + new Vector3(0, 0.1f, 0.4f), e.Text, "#ff922b", 0.9f); break;
                case WorldEventKind.Stir: Sfx.Play("bubble"); Burst(p + Vector3.Up * 0.2f, "#ffffff", 6, 0.8f, 0.06f, up: true); if (e.Text == "ready") Word(p, "SOUP'S UP!", "#69db7c", 1.2f); break;
                case WorldEventKind.Tip: Sfx.Play("splash", 1.3f, 0.7f); Word(p, "IN IT GOES!", "#69db7c"); break;
                case WorldEventKind.Ladle: Sfx.Play("bubble", 0.8f); if (e.Text != null) Word(p, "NEED AN EMPTY BOWL", "#ff6b6b", 0.8f); else Word(p, "SLOSH!", "#ff922b"); break;
                case WorldEventKind.Absorb: Sfx.Play("bubble", 1.5f); Burst(p, "#69db7c", 10, 1.2f, 0.04f, up: true); Word(p, "+1", "#69db7c"); break;
                case WorldEventKind.TaskStep: Sfx.Play("task"); Burst(p + Vector3.Up * 0.3f, "#ffd43b", 30, 3f, 0.04f, up: true, confetti: true); Vfx.Play(this, Vfx.Holy, p, 0.22f); break;
                case WorldEventKind.WrongDelivery: Sfx.Play("buzz"); Word(p + Vector3.Up * 0.5f, "WRONG TABLE!", "#ff6b6b", 1.4f); Camera?.Shake(0.2f); break;
                case WorldEventKind.Delivered: Sfx.Play("fanfare"); Vfx.Play(this, Vfx.Holy, p, 0.5f); Burst(p + Vector3.Up * 0.5f, "#ffd43b", 60, 4f, 0.05f, up: true, confetti: true); Word(p + Vector3.Up * 0.5f, "DELIVERED!", "#69db7c", 1.6f); break;
                case WorldEventKind.CartWarning: Sfx.Play("alarm"); break;
                case WorldEventKind.CartHit: Sfx.Play("crash", 0.7f); Vfx.Play(this, Vfx.Smash, At(e.Pos, 0.6f), 0.5f); Camera?.Shake(0.8f); Word(At(e.Pos, 1.8f), "TROLLEY'D!", "#ff6b6b", 1.4f); break;
                case WorldEventKind.LightsOut: Sfx.Play("buzz", 0.6f); break;
                case WorldEventKind.LightsOn: Sfx.Play("click", 0.7f); break;
                case WorldEventKind.Dig: Sfx.Play("dig", 0.9f + (e.Pos.X * 7.3f % 1f) * 0.2f); Burst(At(e.Pos, 0.08f), "#5b3a22", 14, 2.2f, 0.035f, up: true); Vfx.Play(this, Vfx.Gust, At(e.Pos, 0.05f), 0.12f, 1.4f, new Color("#8a6a4a")); break;
                case WorldEventKind.Unearth: Sfx.Play("pop"); Sfx.Play("task", 1.2f, 0.6f); Burst(At(e.Pos, 0.15f), "#6b4a2a", 26, 3f, 0.04f, up: true); Vfx.Play(this, Vfx.Holy, At(e.Pos, 0.1f), 0.18f); Word(At(e.Pos, 0.9f), "GOT ONE!", "#a9e34b", 1.1f); break;
                case WorldEventKind.SlickWarning: Sfx.Play("alarm", 1.3f, 0.6f); Vfx.Play(this, Vfx.Ice, At(e.Pos, 0.02f), 0.25f, 1f, new Color("#bfe9ff")); break;
            }
        }

        /// <summary>A floating word that rises and fades.</summary>
        public void Word(Vector3 pos, string text, string color, float size = 1f)
        {
            var l = Look.Label(this, text, pos, 0.3f * size, color);
            l.OutlineSize = 24;
            _pops.Add(new Pop { Label = l, Life = 1.3f, Vel = new Vector3(0, 0.9f, 0) });
        }

        public void Burst(Vector3 pos, string color, int count, float speed, float size, bool up = false, bool confetti = false)
        {
            var c = new CpuParticles3D
            {
                Emitting = false, OneShot = true, Amount = count, Lifetime = confetti ? 1.4f : 0.8f, Explosiveness = 1f,
                Direction = Vector3.Up, Spread = up ? 50f : 180f, InitialVelocityMin = speed * 0.4f, InitialVelocityMax = speed,
                Gravity = new Vector3(0, confetti ? -4f : -9.8f, 0), ScaleAmountMin = 0.6f, ScaleAmountMax = 1.2f,
                Position = pos, DampingMin = confetti ? 1.5f : 0.2f, DampingMax = confetti ? 2.5f : 0.6f,
                AngularVelocityMin = -360, AngularVelocityMax = 360,
            };
            var mesh = confetti ? (Mesh)new BoxMesh { Size = new Vector3(size, size * 0.25f, size * 0.6f) } : new SphereMesh { Radius = size, Height = size * 2, RadialSegments = 6, Rings = 3 };
            mesh.SurfaceSetMaterial(0, new StandardMaterial3D { AlbedoColor = new Color(color), VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded });
            c.Mesh = mesh;
            if (confetti)
            {
                var g = new Gradient();
                g.SetColor(0, new Color("#ff6b6b"));
                g.SetColor(1, new Color("#4dabf7"));
                g.AddPoint(0.33f, new Color("#ffd43b"));
                g.AddPoint(0.66f, new Color("#69db7c"));
                c.ColorInitialRamp = g;
            }
            AddChild(c);
            c.Emitting = true;
            GetTree().CreateTimer(c.Lifetime + 0.5f).Timeout += c.QueueFree;
        }

        public override void _Process(double delta)
        {
            float dt = (float)delta;
            for (int i = _pops.Count - 1; i >= 0; i--)
            {
                var p = _pops[i];
                p.T += dt;
                p.Label.Position += p.Vel * dt;
                p.Vel *= Mathf.Exp(-2f * dt);
                float a = 1f - Mathf.Clamp((p.T - p.Life * 0.6f) / (p.Life * 0.4f), 0f, 1f);
                float s = p.T < 0.12f ? Mathf.Lerp(0.3f, 1.25f, p.T / 0.12f) : Mathf.Lerp(1.25f, 1f, Mathf.Min(1f, (p.T - 0.12f) / 0.1f));
                p.Label.Scale = Vector3.One * s;
                p.Label.Modulate = new Color(p.Label.Modulate, a);
                p.Label.OutlineModulate = new Color(Look.Ink, a);
                if (p.T >= p.Life) { p.Label.QueueFree(); _pops.RemoveAt(i); }
            }
        }
    }
}
