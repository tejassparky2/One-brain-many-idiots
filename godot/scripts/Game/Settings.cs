using Godot;

namespace OneBrain.Godot.Game
{
    /// <summary>Player settings, saved to user://settings.cfg.</summary>
    public sealed class Settings
    {
        private const string Path = "user://settings.cfg";
        public bool HighQuality = true;
        public bool Fullscreen;
        public float Volume = 0.8f;
        /// <summary>Streamer mode: secrets only in the cropable corner box, no names in the feed, big captions.</summary>
        public bool StreamerMode;
        public bool ShowControls = true;
        public bool Chaos = true;
        public bool BotsSabotage = true;
        public int Length = 1; // MatchLength: 0 Standard, 1 Quick, 2 Turbo

        public static Settings Load()
        {
            var s = new Settings();
            var cfg = new ConfigFile();
            if (cfg.Load(Path) != Error.Ok) return s;
            s.HighQuality = (bool)cfg.GetValue("video", "high_quality", s.HighQuality);
            s.Fullscreen = (bool)cfg.GetValue("video", "fullscreen", s.Fullscreen);
            s.Volume = (float)cfg.GetValue("audio", "volume", s.Volume);
            s.StreamerMode = (bool)cfg.GetValue("stream", "streamer_mode", s.StreamerMode);
            s.ShowControls = (bool)cfg.GetValue("game", "show_controls", s.ShowControls);
            s.Chaos = (bool)cfg.GetValue("game", "chaos", s.Chaos);
            s.BotsSabotage = (bool)cfg.GetValue("game", "bots_sabotage", s.BotsSabotage);
            s.Length = (int)cfg.GetValue("game", "length", s.Length);
            return s;
        }

        public void Save()
        {
            var cfg = new ConfigFile();
            cfg.SetValue("video", "high_quality", HighQuality);
            cfg.SetValue("video", "fullscreen", Fullscreen);
            cfg.SetValue("audio", "volume", Volume);
            cfg.SetValue("stream", "streamer_mode", StreamerMode);
            cfg.SetValue("game", "show_controls", ShowControls);
            cfg.SetValue("game", "chaos", Chaos);
            cfg.SetValue("game", "bots_sabotage", BotsSabotage);
            cfg.SetValue("game", "length", Length);
            cfg.Save(Path);
        }

        public void Apply()
        {
            DisplayServer.WindowSetMode(Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
            if (FX.Sfx.I != null) FX.Sfx.I.Volume = Volume;
        }
    }
}
