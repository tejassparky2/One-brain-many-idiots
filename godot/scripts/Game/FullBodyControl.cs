using Godot;
using OneBrain.Core;
using OneBrain.Godot.Body;
using OneBrain.Godot.World;
using ChannelDrive = OneBrain.Godot.Body.ChannelDrive;

namespace OneBrain.Godot.Game
{
    /// <summary>
    /// Practice mode: one player drives all six channels, physics-brawler style.
    /// Mouse + keyboard: WASD walk, the body faces and looks at the cursor, hold left / right mouse to
    /// reach toward the cursor and grab with that hand, Q / E use the left / right hand (chop, stir,
    /// turn the dial, throw), Space uses both, Ctrl crouches, F braces.
    /// Gamepad: left stick walk, right stick aims, LT / RT reach and grab, LB / RB use, B crouch, X brace.
    /// </summary>
    public sealed class FullBodyControl
    {
        public LocalDevice Device = new LocalDevice(DeviceKind.Keyboard);
        private Vector3 _aim;

        private static ChannelDrive D(Vector2 a, bool grab = false, bool act = false)
            => new ChannelDrive { Human = true, Input = new ChannelInput { AxisX = a.X, AxisY = a.Y, Grab = grab, Action = act } };

        public void Fill(ChannelDrive[] drives, ActiveRagdoll body, CameraRig cam, Viewport vp)
        {
            var pelvis = body.PelvisPos;
            Vector2 walk;
            bool lReach, rReach, lAct, rAct, crouch, brace;
            if (Device.Kind == DeviceKind.Keyboard)
            {
                walk = Device.Read(0).Axis;
                if (cam != null && vp != null) _aim = cam.MouseWorld(vp.GetMousePosition(), PhysicsLayers.World | PhysicsLayers.Props);
                lReach = Input.IsMouseButtonPressed(MouseButton.Left);
                rReach = Input.IsMouseButtonPressed(MouseButton.Right);
                bool both = Input.IsPhysicalKeyPressed(Key.Space);
                lAct = Input.IsPhysicalKeyPressed(Key.Q) || both;
                rAct = Input.IsPhysicalKeyPressed(Key.E) || both;
                crouch = Input.IsPhysicalKeyPressed(Key.Ctrl);
                brace = Input.IsPhysicalKeyPressed(Key.F);
            }
            else
            {
                int pad = Device.Pad;
                var l = Device.Read(0);
                var r = Device.Read(1);
                walk = l.Axis;
                var stick = r.Axis.LengthSquared() > 0.04f ? r.Axis : (walk.LengthSquared() > 0.04f ? walk.Normalized() * 0.6f : Vector2.Zero);
                _aim = new Vector3(pelvis.X + stick.X * 1.1f, 0, pelvis.Z + stick.Y * 1.1f);
                lReach = l.Grab;
                rReach = r.Grab;
                lAct = l.Action;
                rAct = r.Action;
                crouch = Input.IsJoyButtonPressed(pad, JoyButton.B);
                brace = Input.IsJoyButtonPressed(pad, JoyButton.X);
            }

            drives[(int)BodyChannel.LeftLeg] = D(walk);
            drives[(int)BodyChannel.RightLeg] = D(walk);
            var toAim = new Vector2(_aim.X - pelvis.X, _aim.Z - pelvis.Z);
            var face = toAim.Length() > 0.35f ? toAim.Normalized() : Vector2.Zero;
            drives[(int)BodyChannel.Torso] = D(face, brace, crouch);
            drives[(int)BodyChannel.Head] = D(face);
            for (int i = 0; i < 2; i++)
            {
                bool reach = i == 0 ? lReach : rReach;
                bool act = i == 0 ? lAct : rAct;
                var shoulder = body.Chest.GlobalTransform * new Vector3(i == 0 ? -0.31f : 0.31f, 0.24f, 0);
                var a = new Vector2(_aim.X - shoulder.X, _aim.Z - shoulder.Z) / ActiveRagdoll.Reach;
                if (a.Length() > 1f) a = a.Normalized();
                // an arm whose button is up rests (and lets go); use still works with a held item
                drives[i] = reach ? D(a, true, act) : new ChannelDrive { Human = act, Input = new ChannelInput { AxisX = 0, AxisY = 0, Grab = false, Action = act } };
                if (!reach && act && body.Grip[i].Holding) drives[i] = D(a * 0.5f, true, true);
            }
        }

        public Vector3 Aim => _aim;
    }
}
