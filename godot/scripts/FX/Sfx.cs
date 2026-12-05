using System;
using System.Collections.Generic;
using Godot;

namespace OneBrain.Godot.FX
{
    /// <summary>
    /// Sound effects synthesised at start-up (no audio files): squelches, clangs, chops, dings and
    /// thuds built from sine sweeps and filtered noise, played through a small voice pool.
    /// </summary>
    public partial class Sfx : Node
    {
        public static Sfx I;
        private const int Rate = 22050;
        private readonly Dictionary<string, AudioStreamWav> _sounds = new Dictionary<string, AudioStreamWav>();
        private readonly List<AudioStreamPlayer> _voices = new List<AudioStreamPlayer>();
        private readonly Random _rng = new Random(3);
        public float Volume = 0.8f;

        public override void _Ready()
        {
            I = this;
            for (int i = 0; i < 12; i++) { var p = new AudioStreamPlayer(); AddChild(p); _voices.Add(p); }
            Make("chop", 0.09f, (t, n) => Noise(n) * Env(t, 0.002f, 0.08f) * 0.9f + Sine(t, 900 - t * 4000) * Env(t, 0.001f, 0.05f) * 0.3f);
            Make("grab", 0.08f, (t, n) => Sine(t, 300 + t * 2500) * Env(t, 0.003f, 0.07f) * 0.5f);
            Make("drop", 0.25f, (t, n) => (Sine(t, 120 - t * 200) + Noise(n) * 0.4f) * Env(t, 0.002f, 0.22f) * 0.8f);
            Make("clang", 0.6f, (t, n) => (Sine(t, 523) * 0.5f + Sine(t, 1307) * 0.3f + Sine(t, 2093) * 0.2f) * Env(t, 0.001f, 0.55f) * 0.6f);
            Make("crash", 0.5f, (t, n) => (Noise(n) * 0.8f + Sine(t, 1800 + 600 * MathF.Sin(t * 90)) * 0.2f) * Env(t, 0.001f, 0.45f));
            Make("splash", 0.55f, (t, n) => LowNoise(n, 0.15f) * Env(t, 0.01f, 0.5f) * 1.3f + Sine(t, 220 - t * 250) * Env(t, 0.005f, 0.3f) * 0.3f);
            Make("ding", 0.7f, (t, n) => (Sine(t, 880) * 0.5f + Sine(t, 1320) * 0.35f) * Env(t, 0.002f, 0.65f) * 0.6f);
            Make("task", 0.6f, (t, n) => (t < 0.12f ? Sine(t, 660) : t < 0.24f ? Sine(t, 880) : Sine(t, 1320)) * Env(t, 0.002f, 0.55f) * 0.5f);
            Make("thud", 0.4f, (t, n) => (Sine(t, 80 - t * 60) + LowNoise(n, 0.3f) * 0.5f) * Env(t, 0.002f, 0.35f));
            Make("boing", 0.45f, (t, n) => Sine(t, 260 + 120 * MathF.Sin(t * 40) * (1 - t * 2)) * Env(t, 0.005f, 0.42f) * 0.5f);
            Make("whoosh", 0.35f, (t, n) => LowNoise(n, 0.08f + t * 0.4f) * MathF.Sin(MathF.PI * t / 0.35f) * 0.8f);
            Make("dig", 0.22f, (t, n) => LowNoise(n, 0.35f) * Env(t, 0.004f, 0.2f) * 1.1f + Sine(t, 90 - t * 120) * Env(t, 0.002f, 0.12f) * 0.4f);
            Make("pop", 0.18f, (t, n) => Sine(t, 300 + t * 2600) * Env(t, 0.002f, 0.16f) * 0.6f);
            Make("click", 0.05f, (t, n) => Sine(t, 1600) * Env(t, 0.001f, 0.04f) * 0.4f);
            Make("bubble", 0.2f, (t, n) => Sine(t, 400 + t * 1800) * Env(t, 0.01f, 0.18f) * 0.35f);
            Make("alarm", 0.8f, (t, n) => Square(t, ((int)(t * 6) % 2 == 0) ? 740 : 560) * Env(t, 0.01f, 0.78f) * 0.25f);
            Make("buzz", 0.4f, (t, n) => Square(t, 110) * Env(t, 0.01f, 0.38f) * 0.3f);
            Make("fanfare", 1.1f, (t, n) =>
            {
                float f = t < 0.18f ? 523 : t < 0.36f ? 659 : t < 0.54f ? 784 : 1046;
                return (Square(t, f) * 0.3f + Sine(t, f * 2) * 0.2f) * Env(t, 0.005f, 1.05f) * 0.5f;
            });
            Make("sad", 1.0f, (t, n) => Sine(t, 392 - t * 160) * Env(t, 0.01f, 0.95f) * 0.45f);
        }

        private float _lp;
        private float Noise(int n) => (float)(_rng.NextDouble() * 2 - 1);
        private float LowNoise(int n, float k) { _lp += (Noise(n) - _lp) * k; return _lp * 2.5f; }
        private static float Sine(float t, float f) => MathF.Sin(MathF.Tau * f * t);
        private static float Square(float t, float f) => MathF.Sin(MathF.Tau * f * t) > 0 ? 1f : -1f;
        private static float Env(float t, float attack, float length) => t < attack ? t / attack : MathF.Max(0f, 1f - (t - attack) / (length - attack)) * MathF.Max(0f, 1f - (t - attack) / (length - attack));

        private void Make(string name, float seconds, Func<float, int, float> f)
        {
            int n = (int)(seconds * Rate);
            var data = new byte[n * 2];
            _lp = 0;
            for (int i = 0; i < n; i++)
            {
                float v = Mathf.Clamp(f(i / (float)Rate, i), -1f, 1f);
                short s = (short)(v * 30000);
                data[i * 2] = (byte)(s & 0xff);
                data[i * 2 + 1] = (byte)((s >> 8) & 0xff);
            }
            _sounds[name] = new AudioStreamWav { Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate, Stereo = false };
        }

        public static void Play(string name, float pitch = 1f, float volume = 1f)
        {
            if (I == null || !I._sounds.TryGetValue(name, out var s)) return;
            foreach (var v in I._voices)
            {
                if (v.Playing) continue;
                v.Stream = s;
                v.PitchScale = pitch * (0.94f + (float)I._rng.NextDouble() * 0.12f);
                v.VolumeDb = Mathf.LinearToDb(Mathf.Max(0.001f, volume * I.Volume));
                v.Play();
                return;
            }
        }
    }
}
