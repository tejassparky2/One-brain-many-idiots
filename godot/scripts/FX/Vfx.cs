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
