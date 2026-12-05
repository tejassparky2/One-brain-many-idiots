using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OneBrain.Core;
using OneBrain.Game.Rooms;
using OneBrain.Godot.Game;

namespace OneBrain.Godot.UI
{
    /// <summary>Title screen: logo over the live kitchen (attract mode) and the main menu.</summary>
    public partial class TitleScreen : Control
    {
        private Label _logo1, _logo2;
        private float _t;
        private readonly Button _first;

        public TitleScreen(Main app)
        {
            SetAnchorsPreset(LayoutPreset.FullRect);
            Theme = UiKit.Theme;
            var root = UiKit.VBox(18);
            root.Alignment = BoxContainer.AlignmentMode.Center;
            _logo1 = UiKit.Text("ONE BRAIN,", 86, UiKit.Sun, true, HorizontalAlignment.Center, 22);
            _logo2 = UiKit.Text("MANY IDIOTS", 98, UiKit.Tomato, true, HorizontalAlignment.Center, 24);
            var sub = UiKit.Text("THE IMPOSTOR WITHIN", 30, UiKit.Cream, true, HorizontalAlignment.Center, 10);
            root.AddChild(_logo1);
            root.AddChild(_logo2);
            root.AddChild(sub);
            root.AddChild(new Control { CustomMinimumSize = new Vector2(0, 18) });
            var menu = UiKit.VBox(12);
            menu.CustomMinimumSize = new Vector2(420, 0);
            _first = UiKit.Btn("PARTY MATCH", app.ShowLobby, UiKit.Sun, 30);
            menu.AddChild(_first);
            menu.AddChild(UiKit.Btn("PRACTICE KITCHEN", app.StartPractice, UiKit.Mint, 26));
            menu.AddChild(UiKit.Btn("SETTINGS", app.ShowSettings, UiKit.Sky, 26));
            menu.AddChild(UiKit.Btn("QUIT", () => FX.Vfx.QuitGracefully(app.GetTree()), new Color("e8e0d0"), 22));
            var mc = new CenterContainer();
            mc.AddChild(menu);
            root.AddChild(mc);
            AddChild(UiKit.Center(root));

            var foot = UiKit.Text("4-6 players share ONE body. One of you is secretly sabotaging it.   " + (app.Settings.StreamerMode ? "[STREAMER MODE]" : ""), 18, UiKit.Cream, false, HorizontalAlignment.Center, 6);
            foot.SetAnchorsPreset(LayoutPreset.CenterBottom);
            foot.Position = new Vector2(-460, -46);
            foot.CustomMinimumSize = new Vector2(920, 0);
            AddChild(foot);
            var ver = UiKit.Text(Platform.SteamService.Status + " · local couch play · online: see roadmap", 14, UiKit.Cream, false, HorizontalAlignment.Right, 5);
            ver.SetAnchorsPreset(LayoutPreset.BottomRight);
            ver.Position = new Vector2(-520, -28);
            ver.CustomMinimumSize = new Vector2(500, 0);
            AddChild(ver);
        }

        public override void _Ready() => CallDeferred(nameof(FocusFirst));
        private void FocusFirst() => _first.GrabFocus();

        public override void _Process(double delta)
        {
            _t += (float)delta;
            _logo1.PivotOffset = _logo1.Size / 2;
            _logo2.PivotOffset = _logo2.Size / 2;
            _logo1.Rotation = Mathf.Sin(_t * 1.7f) * 0.025f;
            _logo2.Rotation = Mathf.Sin(_t * 1.7f + 1.4f) * 0.03f;
            float s = 1f + Mathf.Sin(_t * 2.4f) * 0.02f;
            _logo2.Scale = new Vector2(s, s);
        }
    }

    /// <summary>Video / audio / streamer options.</summary>
    public partial class SettingsScreen : Control
    {
        public SettingsScreen(Main app)
        {
            SetAnchorsPreset(LayoutPreset.FullRect);
            Theme = UiKit.Theme;
            var s = app.Settings;
            var panel = UiKit.Panel(UiKit.Cream, 26, 28);
            var v = UiKit.VBox(14);
            v.CustomMinimumSize = new Vector2(640, 0);
            v.AddChild(UiKit.Text("SETTINGS", 48, UiKit.Ink, true, HorizontalAlignment.Center));
            Button first = null;
            void Toggle(string label, Func<bool> get, Action<bool> set, string help)
            {
                var row = UiKit.HBox(12);
                var b = UiKit.Btn((get() ? "ON  " : "OFF ") + label, () => { }, get() ? UiKit.Mint : new Color("e8e0d0"), 22);
                b.CustomMinimumSize = new Vector2(330, 52);
                b.Pressed += () =>
                {
                    set(!get());
                    b.Text = (get() ? "ON  " : "OFF ") + label;
                    var c = get() ? UiKit.Mint : new Color("e8e0d0");
                    b.AddThemeStyleboxOverride("normal", UiKit.Box(c, 14, 4));
                    b.AddThemeStyleboxOverride("hover", UiKit.Box(c.Lightened(0.2f), 14, 4));
                    s.Save();
                    s.Apply();
                };
                first ??= b;
                row.AddChild(b);
                row.AddChild(UiKit.Wrap(help, 16, new Color("5c5060")));
                v.AddChild(row);
            }
            Toggle("High quality", () => s.HighQuality, x => s.HighQuality = x, "Shadows, SSAO, glow and ink outlines. Applies on the next match.");
            Toggle("Fullscreen", () => s.Fullscreen, x => s.Fullscreen = x, "F11 also toggles.");
            Toggle("Streamer mode", () => s.StreamerMode, x => s.StreamerMode = x, "Secret role info goes in a fixed bottom-right box you can crop out of the stream; player names become numbers in the feed. F1 hides the HUD, F2 cinematic camera.");
            Toggle("Show controls", () => s.ShowControls, x => s.ShowControls = x, "Key / button hints on player cards.");
            var vol = UiKit.HBox(12);
            vol.AddChild(UiKit.Text("Volume", 22, UiKit.Ink, true));
            var slider = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.05, Value = s.Volume, CustomMinimumSize = new Vector2(360, 30), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            slider.ValueChanged += x => { s.Volume = (float)x; s.Apply(); s.Save(); FX.Sfx.Play("ding", 1f, 0.6f); };
            vol.AddChild(slider);
            v.AddChild(vol);
            v.AddChild(UiKit.Btn("BACK", app.ShowTitle, UiKit.Sun));
            panel.AddChild(v);
            AddChild(UiKit.Center(panel));
            _first = first;
        }

        private readonly Button _first;
        public override void _Ready() => _first?.CallDeferred(Control.MethodName.GrabFocus);
    }

    /// <summary>
    /// Couch lobby: anyone presses Confirm on a keyboard or gamepad to take a seat; bots fill the rest
    /// (4-6 seats). Bots never drive the body - their limbs fall back to auto-assist and can be piloted.
    /// </summary>
    public partial class LobbyScreen : Control
    {
        private readonly Main _app;
        private readonly GridContainer _grid;
        private readonly Label _status, _settingsLabel;
        private static readonly string[] BotNames = { "Bot Bernard", "Bot Ladle", "Bot Crouton", "Bot Gristle", "Bot Noodle", "Bot Clatter" };

        public LobbyScreen(Main app)
        {
            _app = app;
            SetAnchorsPreset(LayoutPreset.FullRect);
            Theme = UiKit.Theme;
            var panel = UiKit.Panel(UiKit.Cream, 26, 26);
            var v = UiKit.VBox(14);
            v.CustomMinimumSize = new Vector2(1100, 0);
            v.AddChild(UiKit.Text("PARTY MATCH", 50, UiKit.Ink, true, HorizontalAlignment.Center));
            v.AddChild(UiKit.Text("Press ENTER (keyboard) or A (gamepad) to join.  Left/right: colour.  Esc / B: leave.", 20, new Color("5c5060"), false, HorizontalAlignment.Center));
            _grid = new GridContainer { Columns = 3 };
            _grid.AddThemeConstantOverride("h_separation", 14);
            _grid.AddThemeConstantOverride("v_separation", 14);
            var gc = new CenterContainer();
            gc.AddChild(_grid);
            v.AddChild(gc);
            _settingsLabel = UiKit.Text("", 20, UiKit.Ink, false, HorizontalAlignment.Center);
            v.AddChild(_settingsLabel);
            var row = UiKit.HBox(12);
            row.Alignment = BoxContainer.AlignmentMode.Center;
            Button B(string t, Action a, Color c) { var b = UiKit.Btn(t, a, c, 20); b.FocusMode = FocusModeEnum.None; b.CustomMinimumSize = new Vector2(150, 50); row.AddChild(b); return b; }
            B("+ BOT  (P / X)", AddBot, UiKit.Sky);
            B("- BOT  (Tab / Y)", RemoveBot, UiKit.Sky);
            B("LENGTH  (T)", CycleLength, UiKit.Grape.Lightened(0.3f));
            B("CHAOS", () => { app.Settings.Chaos = !app.Settings.Chaos; app.Settings.Save(); }, UiKit.Grape.Lightened(0.3f));
            B("BOT SABOTEUR", () => { app.Settings.BotsSabotage = !app.Settings.BotsSabotage; app.Settings.Save(); }, UiKit.Grape.Lightened(0.3f));
            B("START", TryStart, UiKit.Mint);
            B("BACK", app.ShowTitle, new Color("e8e0d0"));
            v.AddChild(row);
            _status = UiKit.Text("", 22, UiKit.Tomato, true, HorizontalAlignment.Center);
            v.AddChild(_status);
            panel.AddChild(v);
            AddChild(UiKit.Center(panel));
            Rebuild();
        }

        private List<LocalSeat> Seats => _app.LobbySeats;

        private int FreeColor()
        {
            for (int c = 0; c < Palette.Players.Length; c++) if (!Seats.Any(s => s.Color == c)) return c;
            return 0;
        }

        private void AddBot()
        {
            if (Seats.Count >= 6) return;
            int n = Seats.Count(s => s.IsBot);
            Seats.Add(new LocalSeat { Name = BotNames[n % BotNames.Length], IsBot = true, Color = FreeColor() });
            FX.Sfx.Play("grab");
            Rebuild();
        }

        private void RemoveBot()
        {
            var bot = Seats.LastOrDefault(s => s.IsBot);
            if (bot != null) { Seats.Remove(bot); FX.Sfx.Play("drop", 1.5f, 0.5f); Rebuild(); }
        }

        private void CycleLength()
        {
            _app.Settings.Length = (_app.Settings.Length + 1) % 3;
            _app.Settings.Save();
        }

        private string Why()
        {
            int humans = Seats.Count(s => !s.IsBot);
            if (humans == 0) return "Join with a keyboard or gamepad first.";
            if (Seats.Count < 4) return "Need at least 4 seats - add bots (P / X).";
            return null;
        }

        private void TryStart()
        {
            var why = Why();
            if (why != null) { _status.Text = why; FX.Sfx.Play("buzz"); return; }
            _app.StartMatch();
        }

        public override void _Process(double delta)
        {
            foreach (var d in _app.Devices)
            {
                var seat = Seats.FirstOrDefault(s => !s.IsBot && s.Device != null && s.Device.Kind == d.Kind && s.Device.Pad == d.Pad);
                if (seat == null)
                {
                    if (d.Pressed(Btn.Confirm) && Seats.Count(s => !s.IsBot) < 6)
                    {
                        if (Seats.Count >= 6) Seats.Remove(Seats.Last(s => s.IsBot));
                        int n = Seats.Count(s => !s.IsBot) + 1;
                        Seats.Insert(Seats.Count(s => !s.IsBot), new LocalSeat { Name = "Player " + n, Device = d, Color = FreeColor() });
                        FX.Sfx.Play("ding");
                        Rebuild();
                    }
                    else if (d.Pressed(Btn.Back) && d.Kind == DeviceKind.Keyboard && !Seats.Any(s => !s.IsBot)) _app.ShowTitle();
                    continue;
                }
                if (d.Pressed(Btn.Back)) { Seats.Remove(seat); FX.Sfx.Play("drop"); Rebuild(); continue; }
                if (d.Pressed(Btn.Left) || d.Pressed(Btn.Right))
                {
                    int dir = d.Pressed(Btn.Left) ? -1 : 1;
                    int c = seat.Color;
                    for (int k = 0; k < Palette.Players.Length; k++)
                    {
                        c = (c + dir + Palette.Players.Length) % Palette.Players.Length;
                        if (!Seats.Any(s => s != seat && s.Color == c)) break;
                    }
                    seat.Color = c;
                    FX.Sfx.Play("click");
                    Rebuild();
                }
                if (d.Pressed(Btn.Pilot)) AddBot();
                if (d.Pressed(Btn.Peek)) RemoveBot();
                if (d.Pressed(Btn.Emote)) CycleLength();
                if (d.Pressed(Btn.Start) || (d.Kind == DeviceKind.Keyboard && d.Pressed(Btn.Confirm) && !d.Pressed(Btn.Start))) TryStart();
            }
            var s2 = _app.Settings;
            _settingsLabel.Text = "Length: " + ((MatchLength)s2.Length) + "   ·   Chaos events: " + (s2.Chaos ? "ON" : "OFF") + "   ·   Bots can be the Saboteur: " + (s2.BotsSabotage ? "YES" : "NO");
            if (Why() == null) _status.Text = "Ready! Press START (Enter / Start button).";
            else if (_status.Text == "" || !_status.Text.StartsWith("Need") && !_status.Text.StartsWith("Join")) _status.Text = Why();
            else _status.Text = Why();
        }

        private void Rebuild()
        {
            foreach (var c in _grid.GetChildren()) c.QueueFree();
            for (int i = 0; i < 6; i++)
            {
                var card = UiKit.Panel(i < Seats.Count ? Palette.Of(Seats[i].Color).Lightened(0.45f) : new Color(1, 1, 1, 0.5f), 18, 14);
                card.CustomMinimumSize = new Vector2(330, 110);
                var v = UiKit.VBox(4);
                if (i < Seats.Count)
                {
                    var s = Seats[i];
                    var h = UiKit.HBox(10);
                    h.AddChild(UiKit.Dot(Palette.Of(s.Color), 26));
                    h.AddChild(UiKit.Text(s.Name, 26, UiKit.Ink, true));
                    v.AddChild(h);
                    v.AddChild(UiKit.Text(s.IsBot ? "Bot - its limbs go on auto-assist" : s.Device.Label, 18, new Color("4c4050")));
                }
                else v.AddChild(UiKit.Text(i < 4 ? "Empty seat (needed)" : "Empty seat", 20, new Color("8a8090")));
                card.AddChild(v);
                _grid.AddChild(card);
            }
        }
    }

    /// <summary>End of match: who won, who the Saboteur was, joke awards and highlights.</summary>
    public partial class ResultsScreen : Control
    {
        private readonly Button _first;

        public ResultsScreen(Main app, Session s, MatchResult r)
        {
            SetAnchorsPreset(LayoutPreset.FullRect);
            Theme = UiKit.Theme;
            var m = s.Match;
            var panel = UiKit.Panel(UiKit.Cream, 26, 28);
            var v = UiKit.VBox(12);
            v.CustomMinimumSize = new Vector2(980, 0);
            string title = r == null ? "MATCH OVER" : r.Outcome switch
            {
                MatchOutcome.CrewVictory => "CREW WINS!",
                MatchOutcome.SaboteurVictory => "SABOTEUR WINS!",
                MatchOutcome.NoContest => "NO CONTEST",
                _ => "MATCH ABORTED",
            };
            var titleColor = r != null && r.Outcome == MatchOutcome.SaboteurVictory ? UiKit.Tomato : UiKit.Mint;
            var t = UiKit.Text(title, 72, titleColor, true, HorizontalAlignment.Center, 18);
            v.AddChild(t);
            if (r != null)
            {
                string why = r.Reason switch
                {
                    MatchEndReason.AllTasksCompleted => "Every dish done - the kitchen survived.",
                    MatchEndReason.MissionTimerExpired => "Time ran out before the soup got served.",
                    MatchEndReason.SaboteurDeparted => "The Saboteur left the building.",
                    _ => r.Reason.ToString(),
                };
                v.AddChild(UiKit.Text(why, 24, UiKit.Ink, false, HorizontalAlignment.Center));
                var sabRow = UiKit.HBox(10);
                sabRow.Alignment = BoxContainer.AlignmentMode.Center;
                sabRow.AddChild(UiKit.Text("The Saboteur was", 30, UiKit.Ink, false));
                sabRow.AddChild(UiKit.Dot(s.ColorOf(r.Saboteur), 30));
                sabRow.AddChild(UiKit.Text(s.NameOf(r.Saboteur).ToUpperInvariant(), 34, UiKit.Tomato, true));
                v.AddChild(sabRow);
                v.AddChild(UiKit.Text("Tasks " + r.RequiredTasksCompleted + "/" + r.RequiredTasks + "   ·   Hijacks " + r.Hijacks.Count + "   ·   " + (r.SaboteurIdentified ? "Saboteur caught in a vote" : "Saboteur never caught"), 20, new Color("5c5060"), false, HorizontalAlignment.Center));
                var cols = UiKit.HBox(24);
                cols.Alignment = BoxContainer.AlignmentMode.Center;
                var aw = UiKit.VBox(6);
                aw.AddChild(UiKit.Text("AWARDS", 24, UiKit.Tomato, true));
                foreach (var a in s.Stats.Awards(m))
                    aw.AddChild(UiKit.Text(a["title"] + " - " + s.NameOf(new PlayerId((int)a["p"])) + " (" + a["blurb"] + ")", 18));
                if (aw.GetChildCount() == 1) aw.AddChild(UiKit.Text("Nobody did anything award-worthy. Impressive.", 18));
                cols.AddChild(aw);
                var hl = UiKit.VBox(6);
                hl.AddChild(UiKit.Text("HIGHLIGHTS", 24, UiKit.Sky, true));
                foreach (var h in s.Stats.TopHighlights(6)) hl.AddChild(UiKit.Text(h["at"] + "  " + h["text"], 18));
                if (hl.GetChildCount() == 1) hl.AddChild(UiKit.Text("A suspiciously calm kitchen.", 18));
                cols.AddChild(hl);
                v.AddChild(cols);
                var roles = UiKit.HBox(16);
                roles.Alignment = BoxContainer.AlignmentMode.Center;
                foreach (var p in m.Players.All)
                {
                    var rr = UiKit.HBox(6);
                    rr.AddChild(UiKit.Dot(s.ColorOf(p.Id), 18));
                    rr.AddChild(UiKit.Text(p.DisplayName + (p.ServerRole == Role.Saboteur ? " (SAB)" : ""), 18, p.ServerRole == Role.Saboteur ? UiKit.Tomato : UiKit.Ink, p.ServerRole == Role.Saboteur));
                    roles.AddChild(rr);
                }
                v.AddChild(roles);
            }
            var row = UiKit.HBox(14);
            row.Alignment = BoxContainer.AlignmentMode.Center;
            _first = UiKit.Btn("PLAY AGAIN", app.ShowLobby, UiKit.Mint);
            _first.CustomMinimumSize = new Vector2(260, 58);
            row.AddChild(_first);
            var menu = UiKit.Btn("MAIN MENU", app.ShowTitle, UiKit.Sun);
            menu.CustomMinimumSize = new Vector2(260, 58);
            row.AddChild(menu);
            v.AddChild(row);
            panel.AddChild(v);
            AddChild(UiKit.Center(panel));
            UiKit.PopIn(panel);
            FX.Sfx.Play(r != null && r.Outcome == MatchOutcome.CrewVictory ? "fanfare" : "sad");
        }

        public override void _Ready() => _first.CallDeferred(Control.MethodName.GrabFocus);
    }

    /// <summary>Pause overlay for Practice and couch matches (a match keeps running underneath - it is a party game).</summary>
    public partial class PauseScreen : Control
    {
        private readonly Button _first;

        public PauseScreen(Main app, bool practice)
        {
            SetAnchorsPreset(LayoutPreset.FullRect);
            Theme = UiKit.Theme;
            AddChild(new ColorRect { Color = new Color(0.1f, 0.06f, 0.12f, 0.55f), AnchorRight = 1, AnchorBottom = 1 });
            var panel = UiKit.Panel(UiKit.Cream, 26, 28);
            var v = UiKit.VBox(12);
            v.CustomMinimumSize = new Vector2(420, 0);
            v.AddChild(UiKit.Text(practice ? "PAUSED" : "MENU", 46, UiKit.Ink, true, HorizontalAlignment.Center));
            if (!practice) v.AddChild(UiKit.Wrap("The match keeps running for everyone else!", 18));
            _first = UiKit.Btn("RESUME", app.Resume, UiKit.Mint);
            v.AddChild(_first);
            if (practice) v.AddChild(UiKit.Btn("RESTART", app.StartPractice, UiKit.Sun));
            v.AddChild(UiKit.Btn("QUIT TO MENU", app.ShowTitle, new Color("e8e0d0")));
            panel.AddChild(v);
            AddChild(UiKit.Center(panel));
        }

        public override void _Ready() => _first.CallDeferred(Control.MethodName.GrabFocus);
    }
}
