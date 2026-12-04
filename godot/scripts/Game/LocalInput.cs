using System.Collections.Generic;
using Godot;

namespace OneBrain.Godot.Game
{
    public enum DeviceKind { Keyboard, Gamepad }

    /// <summary>Menu / meta buttons, read as edges.</summary>
    public enum Btn { Confirm, Back, Up, Down, Left, Right, Peek, Pilot, Start, Emote }

    /// <summary>One "hand" of a controller: a stick plus a grab and an action button.</summary>
    public struct Slot
    {
        public Vector2 Axis; // x = east, y = south (world-relative, camera looks north)
        public bool Grab, Action;
    }

    /// <summary>
    /// A local input device. Each device has two slots: a player drives their first body channel with
    /// slot 0 (left stick / WASD) and their second with slot 1 (right stick / IJKL or arrows).
    /// Keys are read by physical position so AZERTY/QWERTZ keyboards work the same.
    /// </summary>
    public sealed class LocalDevice
    {
        public readonly DeviceKind Kind;
        public readonly int Pad;
        private readonly HashSet<Btn> _down = new HashSet<Btn>(), _prev = new HashSet<Btn>();

        public LocalDevice(DeviceKind kind, int pad = -1) { Kind = kind; Pad = pad; }

        public string Label => Kind == DeviceKind.Keyboard ? "Keyboard" : "Gamepad " + (Pad + 1);
        public bool Connected => Kind == DeviceKind.Keyboard || Input.GetConnectedJoypads().Contains(Pad);

        private static bool K(Key k) => Input.IsPhysicalKeyPressed(k);
        private bool J(JoyButton b) => Input.IsJoyButtonPressed(Pad, b);
        private float JA(JoyAxis a) => Input.GetJoyAxis(Pad, a);

        private static Vector2 Dead(Vector2 v, float dz = 0.2f)
        {
            float l = v.Length();
            if (l < dz) return Vector2.Zero;
            return v / l * Mathf.Min(1f, (l - dz) / (1f - dz));
        }

        private static Vector2 Keys(bool up, bool down, bool left, bool right)
        {
            var v = new Vector2((right ? 1 : 0) - (left ? 1 : 0), (down ? 1 : 0) - (up ? 1 : 0));
            return v.LengthSquared() > 1f ? v.Normalized() : v;
        }

        public Slot Read(int slot)
        {
            if (Kind == DeviceKind.Keyboard)
            {
                if (slot == 0)
                    return new Slot { Axis = Keys(K(Key.W), K(Key.S), K(Key.A), K(Key.D)), Grab = K(Key.Shift) && !K(Key.Ctrl) || K(Key.Q), Action = K(Key.Space) || K(Key.E) };
                return new Slot
                {
                    Axis = Keys(K(Key.I) || K(Key.Up), K(Key.K) || K(Key.Down), K(Key.J) || K(Key.Left), K(Key.L) || K(Key.Right)),
                    Grab = K(Key.U) || K(Key.Slash), Action = K(Key.O) || K(Key.Enter) || K(Key.KpEnter),
                };
            }
            if (slot == 0)
                return new Slot { Axis = Dead(new Vector2(JA(JoyAxis.LeftX), JA(JoyAxis.LeftY))), Grab = JA(JoyAxis.TriggerLeft) > 0.4f, Action = J(JoyButton.LeftShoulder) };
            return new Slot { Axis = Dead(new Vector2(JA(JoyAxis.RightX), JA(JoyAxis.RightY))), Grab = JA(JoyAxis.TriggerRight) > 0.4f, Action = J(JoyButton.RightShoulder) };
        }

        /// <summary>Call once per frame before reading edges.</summary>
        public void Poll()
        {
            _prev.Clear();
            foreach (var b in _down) _prev.Add(b);
            _down.Clear();
            foreach (Btn b in System.Enum.GetValues(typeof(Btn))) if (Raw(b)) _down.Add(b);
        }

        private bool Raw(Btn b)
        {
            if (Kind == DeviceKind.Keyboard)
            {
                switch (b)
                {
                    case Btn.Confirm: return K(Key.Enter) || K(Key.Space) || K(Key.KpEnter);
                    case Btn.Back: return K(Key.Escape) || K(Key.Backspace);
                    case Btn.Up: return K(Key.W) || K(Key.Up);
                    case Btn.Down: return K(Key.S) || K(Key.Down);
                    case Btn.Left: return K(Key.A) || K(Key.Left);
                    case Btn.Right: return K(Key.D) || K(Key.Right);
                    case Btn.Peek: return K(Key.Tab);
                    case Btn.Pilot: return K(Key.P);
                    case Btn.Start: return K(Key.Enter);
                    case Btn.Emote: return K(Key.T);
                }
                return false;
            }
            var ls = new Vector2(JA(JoyAxis.LeftX), JA(JoyAxis.LeftY));
            switch (b)
            {
                case Btn.Confirm: return J(JoyButton.A);
                case Btn.Back: return J(JoyButton.B);
                case Btn.Up: return J(JoyButton.DpadUp) || ls.Y < -0.6f;
                case Btn.Down: return J(JoyButton.DpadDown) || ls.Y > 0.6f;
                case Btn.Left: return J(JoyButton.DpadLeft) || ls.X < -0.6f;
                case Btn.Right: return J(JoyButton.DpadRight) || ls.X > 0.6f;
                case Btn.Peek: return J(JoyButton.Y);
                case Btn.Pilot: return J(JoyButton.X);
                case Btn.Start: return J(JoyButton.Start);
                case Btn.Emote: return J(JoyButton.Back);
            }
            return false;
        }

        public bool Down(Btn b) => _down.Contains(b);
        public bool Pressed(Btn b) => _down.Contains(b) && !_prev.Contains(b);

        /// <summary>Short on-screen key hints for a slot.</summary>
        public string Hint(int slot)
        {
            if (Kind == DeviceKind.Keyboard)
                return slot == 0 ? "WASD · Shift/Q grab · Space/E act" : "IJKL/arrows · U grab · O/Enter act";
            return slot == 0 ? "L-stick · LT grab · LB act" : "R-stick · RT grab · RB act";
        }

        public string PeekHint => Kind == DeviceKind.Keyboard ? "Tab" : "Y";
        public string PilotHint => Kind == DeviceKind.Keyboard ? "P" : "X";
        public string ConfirmHint => Kind == DeviceKind.Keyboard ? "Enter" : "A";
        public string BackHint => Kind == DeviceKind.Keyboard ? "Esc" : "B";

        /// <summary>The keyboard plus every connected gamepad.</summary>
        public static List<LocalDevice> Available()
        {
            var list = new List<LocalDevice> { new LocalDevice(DeviceKind.Keyboard) };
            foreach (int p in Input.GetConnectedJoypads()) list.Add(new LocalDevice(DeviceKind.Gamepad, p));
            return list;
        }
    }

    public static class Palette
    {
        public static readonly string[] Players = { "#ff6b6b", "#4dabf7", "#ffd43b", "#69db7c", "#da77f2", "#ff922b", "#3bc9db", "#f783ac", "#a9e34b", "#9775fa", "#ffa8a8", "#ced4da" };
        public static Color Of(int i) => new Color(Players[((i % Players.Length) + Players.Length) % Players.Length]);
    }
}
