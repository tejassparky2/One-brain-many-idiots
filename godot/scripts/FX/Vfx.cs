using System.Collections.Generic;
using Godot;
using OneBrain.Godot.World;

namespace OneBrain.Godot.FX
{
    /// <summary>
    /// Authored particle effects played through Effekseer (the sample effects shipped with
    /// EffekseerForGodot4, MIT). Each call spawns a self-freeing EffekseerEmitter3D. When the
    /// extension is missing, or under the headless renderer, it does nothing and the built-in
    /// CPUParticles bursts in <see cref="Fx"/> carry the moment alone.
    /// </summary>
    public static class Vfx
    {
        public const string Impact = "ef_parts_hit01", Smash = "ef_parts_hit02", Holy = "ef_holy01",
            Fire = "ef_fire01", Wind = "ef_wind01", Gust = "ef_wind02", Ice = "ef_ice01";

        private static readonly Dictionary<string, Resource> Cache = new Dictionary<string, Resource>();
        public static bool Enabled = true;
        public static bool Available => Enabled && Ext.Effekseer;

        /// <summary>
        /// Drops the cached effect resources while the engine is still up. Effekseer's own teardown
        /// crashes (on a freed server mutex) if a C# reference keeps an effect alive past it.
        /// </summary>
        public static void Shutdown()
        {
            foreach (var r in Cache.Values) r?.Dispose();
            Cache.Clear();
        }

        /// <summary>
        /// Quits the game without tripping Effekseer's teardown. Its manager frees effect instances
        /// (and the Godot textures and meshes they hold) only when it next updates, and doing that
        /// during engine shutdown crashes. So stop and free every emitter, let two frames pass so
        /// the manager flushes, and only then quit.
        /// </summary>
        public static async void QuitGracefully(SceneTree tree, int code = 0)
        {
            if (tree == null) return;
            if (Ext.Has("EffekseerEmitter3D"))
            {
                foreach (var n in tree.Root.FindChildren("*", "EffekseerEmitter3D", true, false)) n.Free();
                var sys = Engine.HasSingleton("EffekseerSystem") ? Engine.GetSingleton("EffekseerSystem") : null;
                sys?.Call("stop_all_effects");
                Shutdown();
                // a managed wrapper that still holds an effect would release it from a finalizer
                // after Effekseer has shut down (that is the crash), so collect them now
                System.GC.Collect();
                System.GC.WaitForPendingFinalizers();
                System.GC.Collect();
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }
            tree.Quit(code);
        }

        private static Resource Effect(string name)
        {
            if (Cache.TryGetValue(name, out var r)) return r;
            string path = $"res://assets/effekseer/{name}.efkefc";
            r = ResourceLoader.Exists(path) ? ResourceLoader.Load(path) : null;
            Cache[name] = r;
            return r;
        }

        /// <summary>Plays an effect once at a point. Returns the emitter (null when unavailable).</summary>
        public static Node3D Play(Node parent, string name, Vector3 pos, float scale = 1f, float speed = 1f, Color? color = null)
        {
            if (!Available || parent == null) return null;
            var fx = Effect(name);
            if (fx == null) return null;
            var e = (Node3D)Ext.New("EffekseerEmitter3D");
            e.Set("effect", fx);
            e.Set("autoplay", true);
            e.Set("autofree", true);
            e.Set("speed", speed);
            if (color.HasValue) e.Set("color", color.Value);
            parent.AddChild(e);
            Place(e, pos);
            e.Scale = Vector3.One * scale;
            return e;
        }

        private static void Place(Node3D e, Vector3 pos)
        {
            if (e.IsInsideTree()) e.GlobalPosition = pos; else e.Position = pos;
        }

        /// <summary>A looping effect the caller owns (stop it with <see cref="Stop"/>).</summary>
        public static Node3D Loop(Node parent, string name, Vector3 pos, float scale = 1f)
        {
            if (!Available || parent == null) return null;
            var fx = Effect(name);
            if (fx == null) return null;
            var e = (Node3D)Ext.New("EffekseerEmitter3D");
            e.Set("effect", fx);
            e.Set("autoplay", true);
            e.Set("autofree", false);
            parent.AddChild(e);
            Place(e, pos);
            e.Scale = Vector3.One * scale;
            e.Connect("finished", Callable.From(() => { if (GodotObject.IsInstanceValid(e) && e.IsInsideTree() && e.Visible) e.Call("play"); }));
            return e;
        }

        public static void Stop(Node3D e)
        {
            if (e != null && GodotObject.IsInstanceValid(e) && e.Visible) { e.Visible = false; e.Call("stop"); }
        }

        public static void Resume(Node3D e)
        {
            if (e != null && GodotObject.IsInstanceValid(e) && !e.Visible) { e.Visible = true; e.Call("play"); }
        }
    }
}
