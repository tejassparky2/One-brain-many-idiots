using System.Collections.Generic;
using System.Linq;
using Godot;
using OneBrain.Core;
using OneBrain.Game.Rooms;
using OneBrain.Godot.FX;
using OneBrain.Godot.Game;
using OneBrain.Godot.Platform;
using OneBrain.Godot.UI;

namespace OneBrain.Godot
{
    /// <summary>
    /// App entry: owns the 3D session, the UI layer, input devices and settings, and switches between
    /// title, lobby, practice, match and results. Headless test hooks: -- --test=ragdoll|kitchen|match.
    /// Screenshot hook: -- --shot=title|practice|match|lobby  (renders, saves to user://, quits).
    /// </summary>
    public partial class Main : Node3D
    {
        public Settings Settings;
        public Session Session;
        public readonly List<LocalDevice> Devices = new List<LocalDevice>();
        public readonly List<LocalSeat> LobbySeats = new List<LocalSeat>();
        private CanvasLayer _ui;
        private Control _screen;
        private Hud _hud;
        private PauseScreen _pause;
        private string _shot;
        private int _shotFrames;

        public override void _Ready()
        {
            GetTree().AutoAcceptQuit = false; // closing the window goes through Vfx.QuitGracefully
            var args = OS.GetCmdlineUserArgs();
            var test = args.FirstOrDefault(a => a.StartsWith("--test="))?.Substring(7);
            if (test == "ragdoll") { AddChild(new Tests.RagdollTest()); return; }
            if (test == "kitchen") { AddChild(new Tests.KitchenTest()); return; }
            _shot = args.FirstOrDefault(a => a.StartsWith("--shot="))?.Substring(7);

            Settings = Settings.Load();
            if (args.Contains("--low")) Settings.HighQuality = false;
            if (args.Contains("--streamer")) Settings.StreamerMode = true;
            AddInputAliases();
            AddChild(new Sfx { Name = "Sfx" });
            if (DisplayServer.GetName() != "headless") Settings.Apply();
            Input.JoyConnectionChanged += (_, _) => RefreshDevices();
            RefreshDevices();

            SteamService.Init();
            GD.Print(SteamService.Status);
            Session = new Session { Name = "Session" };
            AddChild(Session);
            Session.BuildWorld(Settings.HighQuality);
            Session.MatchEnded += r => { Achieve(r); CallDeferred(nameof(ShowResultsDeferred)); };
            Session.PracticeCompleted += () =>
            {
                SteamService.Unlock(SteamService.Achievements.SoloChef);
                if (Session.PracticeTime < 240f) SteamService.Unlock(SteamService.Achievements.SpeedChef);
            };
            _ui = new CanvasLayer { Name = "UI" };
            AddChild(_ui);

            if (test == "match") { AddChild(new Tests.MatchTest(this)); return; }
            switch (_shot)
            {
                case "practice": case "garden": StartPractice(); break;
                case "lobby": ShowLobby(); break;
                case "match": AddChild(new Tests.MatchTest(this, screenshot: true)); break;
                default: ShowTitle(); break;
            }
        }

        /// <summary>WASD / gamepad stick also drive menu focus.</summary>
        private static void AddInputAliases()
        {
            void Key(string action, Key k) { if (InputMap.HasAction(action)) InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = k }); }
            Key("ui_up", global::Godot.Key.W); Key("ui_down", global::Godot.Key.S);
            Key("ui_left", global::Godot.Key.A); Key("ui_right", global::Godot.Key.D);
        }

        private void RefreshDevices()
        {
            var fresh = LocalDevice.Available();
            foreach (var d in fresh)
                if (!Devices.Any(x => x.Kind == d.Kind && x.Pad == d.Pad)) Devices.Add(d);
            Devices.RemoveAll(d => !d.Connected);
        }

        /// <summary>Steam achievements for the people playing on this machine.</summary>
        private void Achieve(MatchResult r)
        {
            if (r == null || Session.Match == null) return;
            var m = Session.Match;
            bool anyCrew = false, anySab = false;
            foreach (var s in Session.Seats.Where(x => !x.IsBot && x.Device != null))
            {
                if (!m.Players.TryGet(s.Id, out var p)) continue;
                if (p.ServerRole == Role.Saboteur) anySab = true; else anyCrew = true;
                if (Session.Stats.Get(s.Id, "drops") >= 10) SteamService.Unlock(SteamService.Achievements.Butterfingers);
            }
            if (anyCrew && r.Outcome == MatchOutcome.CrewVictory) SteamService.Unlock(SteamService.Achievements.FirstSoup);
            if (anyCrew && r.SaboteurIdentified) SteamService.Unlock(SteamService.Achievements.Detective);
            if (anySab && r.Outcome == MatchOutcome.SaboteurVictory && !r.SaboteurIdentified) SteamService.Unlock(SteamService.Achievements.Impostor);
        }

        public override void _Notification(int what)
        {
            if (what == NotificationWMCloseRequest || what == NotificationPredelete) SteamService.Shutdown();
            if (what == NotificationWMCloseRequest) Vfx.QuitGracefully(GetTree()); // auto-accept quit is off, see _Ready
        }

        // ================================================================ screens

        private void SetScreen(Control c)
        {
            _screen?.QueueFree();
            _screen = c;
            if (c != null) _ui.AddChild(c);
        }

        private void ClearGameUi()
        {
            _pause?.QueueFree();
            _pause = null;
            if (_hud != null) { _hud.Detach(); _hud.QueueFree(); _hud = null; }
        }

        public void ShowTitle()
        {
            ClearGameUi();
            Session.StartAttract();
            SteamService.Presence("In the menus");
            SetScreen(new TitleScreen(this));
        }

        public void ShowSettings() => SetScreen(new SettingsScreen(this));

        public void ShowLobby()
        {
            ClearGameUi();
            if (Session.Mode != SessionMode.Attract) Session.StartAttract();
            foreach (var s in LobbySeats) { s.Peeking = false; }
            SetScreen(new LobbyScreen(this));
        }

        public void StartPractice()
        {
            ClearGameUi();
            SetScreen(null);
            // whichever device was used last drives the body; keyboard + mouse by default
            var pad = Devices.FirstOrDefault(d => d.Kind == DeviceKind.Gamepad && (d.Down(Btn.Confirm) || d.Down(Btn.Start)));
            Session.StartPractice(pad ?? Devices.First(d => d.Kind == DeviceKind.Keyboard), Settings.Chaos);
            SteamService.Presence("Practising in the kitchen");
            _hud = new Hud(Session, Settings);
            _ui.AddChild(_hud);
        }

        public void StartMatch()
        {
            ClearGameUi();
            SetScreen(null);
            Session.StartMatch(LobbySeats.ToList(), (MatchLength)Settings.Length, Settings.BotsSabotage, Settings.Chaos);
            SteamService.Presence("Couch match - " + LobbySeats.Count + " chefs, one body");
            _hud = new Hud(Session, Settings);
            _ui.AddChild(_hud);
        }

        private void ShowResultsDeferred()
        {
            if (Session.Match == null) return;
            var r = Session.Match.Result;
            ClearGameUi();
            SetScreen(new ResultsScreen(this, Session, r));
        }

        public void Resume()
        {
            _pause?.QueueFree();
            _pause = null;
            Session.Paused = false;
        }

        private void TogglePause()
        {
            if (_pause != null) { Resume(); return; }
            bool practice = Session.Mode == SessionMode.Practice;
            _pause = new PauseScreen(this, practice);
            _ui.AddChild(_pause);
            Session.Paused = practice; // a couch match keeps running
        }

        // ================================================================ per frame

        public override void _Process(double delta)
        {
            if (Session == null) return;
            foreach (var d in Devices) d.Poll();
            if (!Devices.Contains(Session.FullBody.Device)) Session.FullBody.Device.Poll();

            bool inGame = Session.Mode == SessionMode.Practice || Session.Mode == SessionMode.Match;
            if (inGame && _hud != null)
            {
                var kb = Devices.First(d => d.Kind == DeviceKind.Keyboard);
                bool esc = kb.Pressed(Btn.Back) || Devices.Any(d => d.Kind == DeviceKind.Gamepad && d.Pressed(Btn.Start));
                if (Session.Mode == SessionMode.Practice && Session.PracticeDone && esc) { ShowTitle(); return; }
                if (esc) TogglePause();
            }
            if (_shot != null) Screenshot();
        }

        public override void _UnhandledInput(InputEvent e)
        {
            if (e is InputEventKey k && k.Pressed && !k.Echo)
            {
                if (k.PhysicalKeycode == Key.F11) { Settings.Fullscreen = !Settings.Fullscreen; Settings.Apply(); Settings.Save(); }
                if (k.PhysicalKeycode == Key.F1 && _hud != null) _hud.Clean = !_hud.Clean;
                if (k.PhysicalKeycode == Key.F2) Session.Cam.Cinematic = !Session.Cam.Cinematic;
                if (k.PhysicalKeycode == Key.H) { Settings.ShowControls = !Settings.ShowControls; Settings.Save(); }
            }
            if (e is InputEventMouseButton mb && mb.Pressed && Session != null)
            {
                if (mb.ButtonIndex == MouseButton.WheelUp) Session.Cam.Zoom = Mathf.Clamp(Session.Cam.Zoom - 0.06f, 0.55f, 1.35f);
                if (mb.ButtonIndex == MouseButton.WheelDown) Session.Cam.Zoom = Mathf.Clamp(Session.Cam.Zoom + 0.06f, 0.55f, 1.35f);
            }
        }

        // ================================================================ screenshots (docs / store page)

        private void Screenshot()
        {
            _shotFrames++;
            if (_shot == "garden" && _shotFrames == 3) StageGarden();
            int wait = _shot == "practice" || _shot == "garden" ? 150 : _shot == "match" ? int.MaxValue : 90; // MatchTest takes the match shots itself
            if (_shotFrames == wait) SaveShot(_shot);
        }

        /// <summary>Screenshot set-up: the chef in the garden mid-dig, one vegetable already out, diners on the patio.</summary>
        private void StageGarden()
        {
            var k = Session.Kitchen;
            Session.Body.Teleport(new Vector3(-2.1f, 0, 4.45f), 0f);
            var carrot = World.Garden.Spots[0];
            for (int i = 0; i < World.Garden.DigsNeeded; i++) k.Garden.Dig(carrot, out _);
            k.Garden.Dig(World.Garden.Spots[1], out _);
            k.Garden.Carve(new Vector3(-1.9f, 0, 3.1f), 0.18f);
            k.Crowd.Stage();
            Session.Cam.Snap();
        }

        public void SaveShot(string name, bool quit = true)
        {
            var img = GetViewport().GetTexture().GetImage();
            var path = OS.GetUserDataDir() + "/shot-" + name + ".png";
            img.SavePng(path);
            GD.Print("saved " + path);
            if (quit) Vfx.QuitGracefully(GetTree());
        }
    }
}
