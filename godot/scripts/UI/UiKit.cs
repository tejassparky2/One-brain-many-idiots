using System;
using Godot;
using OneBrain.Godot.World;

namespace OneBrain.Godot.UI
{
    /// <summary>Code-built cartoon UI: chunky rounded panels, Fredoka type, ink outlines, springy buttons.</summary>
    public static class UiKit
    {
        public static readonly Color Ink = new Color("2a1d2e");
        public static readonly Color Cream = new Color("fff6e5");
        public static readonly Color Paper = new Color("fffdf7");
        public static readonly Color Tomato = new Color("ff6b6b");
        public static readonly Color Sun = new Color("ffd43b");
        public static readonly Color Mint = new Color("69db7c");
        public static readonly Color Sky = new Color("4dabf7");
        public static readonly Color Grape = new Color("9775fa");

        private static Theme _theme;
        public static Theme Theme
        {
            get
            {
                if (_theme != null) return _theme;
                var t = new Theme { DefaultFont = Fonts.Regular, DefaultFontSize = 22 };
                t.SetColor("font_color", "Label", Ink);
                t.SetStylebox("normal", "Button", Box(Sun, 14, 4));
                t.SetStylebox("hover", "Button", Box(Sun.Lightened(0.25f), 14, 4));
                t.SetStylebox("pressed", "Button", Box(Sun.Darkened(0.1f), 14, 4));
                var focus = Box(new Color(0, 0, 0, 0), 14, 5, Sky); focus.ShadowSize = 0; t.SetStylebox("focus", "Button", focus);
                t.SetStylebox("disabled", "Button", Box(new Color("d7d2c8"), 14, 4));
                t.SetColor("font_color", "Button", Ink);
                t.SetColor("font_hover_color", "Button", Ink);
                t.SetColor("font_pressed_color", "Button", Ink);
                t.SetColor("font_focus_color", "Button", Ink);
                t.SetColor("font_disabled_color", "Button", new Color("8a8090"));
                t.SetFont("font", "Button", Fonts.Bold);
                t.SetFontSize("font_size", "Button", 26);
                t.SetStylebox("panel", "PanelContainer", Box(Paper, 18, 4));
                t.SetStylebox("grabber_area", "HSlider", Box(Sky, 6, 0));
                t.SetStylebox("slider", "HSlider", Box(new Color("e8e0d0"), 6, 0));
                _theme = t;
                return t;
            }
        }

        public static StyleBoxFlat Box(Color bg, int radius = 16, int border = 4, Color? borderColor = null, int pad = 14)
        {
            var b = new StyleBoxFlat
            {
                BgColor = bg, BorderColor = borderColor ?? Ink,
                CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius, CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
                ContentMarginLeft = pad, ContentMarginRight = pad, ContentMarginTop = pad * 0.6f, ContentMarginBottom = pad * 0.6f,
                ShadowColor = new Color(0, 0, 0, 0.25f), ShadowSize = border > 0 ? 6 : 0, ShadowOffset = new Vector2(0, 4),
            };
            b.SetBorderWidthAll(border);
            return b;
        }

        public static Label Text(string text, int size = 22, Color? color = null, bool bold = false, HorizontalAlignment align = HorizontalAlignment.Left, int outline = 0)
        {
            var l = new Label { Text = text, HorizontalAlignment = align, AutowrapMode = TextServer.AutowrapMode.Off };
            l.AddThemeFontSizeOverride("font_size", size);
            l.AddThemeColorOverride("font_color", color ?? Ink);
            if (bold) l.AddThemeFontOverride("font", Fonts.Bold);
            if (outline > 0) { l.AddThemeConstantOverride("outline_size", outline); l.AddThemeColorOverride("font_outline_color", Ink); }
            return l;
        }

        public static Label Wrap(string text, int size = 20, Color? color = null)
        {
            var l = Text(text, size, color);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            return l;
        }

        public static PanelContainer Panel(Color bg, int radius = 18, int pad = 16)
        {
            var p = new PanelContainer();
            p.AddThemeStyleboxOverride("panel", Box(bg, radius, 4, null, pad));
            return p;
        }

        public static Button Btn(string text, Action onPressed, Color? color = null, int size = 26)
        {
            var b = new Button { Text = text, CustomMinimumSize = new Vector2(0, 58), FocusMode = Control.FocusModeEnum.All };
            b.AddThemeFontSizeOverride("font_size", size);
            if (color.HasValue)
            {
                b.AddThemeStyleboxOverride("normal", Box(color.Value, 14, 4));
                b.AddThemeStyleboxOverride("hover", Box(color.Value.Lightened(0.2f), 14, 4));
                b.AddThemeStyleboxOverride("pressed", Box(color.Value.Darkened(0.1f), 14, 4));
            }
            b.Pressed += () => { FX.Sfx.Play("click"); onPressed(); };
            b.MouseEntered += () => b.GrabFocus();
            b.FocusEntered += () =>
            {
                b.PivotOffset = b.Size / 2;
                var tw = b.CreateTween();
                tw.TweenProperty(b, "scale", new Vector2(1.06f, 1.06f), 0.08f);
                tw.TweenProperty(b, "scale", Vector2.One, 0.12f);
            };
            return b;
        }

        public static VBoxContainer VBox(int sep = 10) { var v = new VBoxContainer(); v.AddThemeConstantOverride("separation", sep); return v; }
        public static HBoxContainer HBox(int sep = 10) { var h = new HBoxContainer(); h.AddThemeConstantOverride("separation", sep); return h; }

        public static ColorRect Dot(Color c, float size = 18) => new ColorRect { Color = c, CustomMinimumSize = new Vector2(size, size) };

        /// <summary>Fills the parent and centres one child.</summary>
        public static CenterContainer Center(Control child)
        {
            var c = new CenterContainer();
            c.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            c.AddChild(child);
            return c;
        }

        public static string Clock(float seconds)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
            return (s / 60) + ":" + (s % 60).ToString("00");
        }

        /// <summary>A springy entrance for a control.</summary>
        public static void PopIn(Control c, float delay = 0f)
        {
            c.PivotOffset = c.Size / 2;
            c.Scale = new Vector2(0.6f, 0.6f);
            c.Modulate = new Color(1, 1, 1, 0);
            var tw = c.CreateTween();
            if (delay > 0) tw.TweenInterval(delay);
            tw.SetParallel();
            tw.TweenProperty(c, "scale", Vector2.One, 0.35f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
            tw.TweenProperty(c, "modulate:a", 1f, 0.2f);
        }
    }
}
