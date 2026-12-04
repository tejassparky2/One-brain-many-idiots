using System;
using System.Collections.Generic;
using Godot;

namespace OneBrain.Godot.World
{
    /// <summary>Small procedural textures (no image assets needed): tiles, wood, marble, splats, sky.</summary>
    public static class Tex
    {
        private static readonly Dictionary<string, ImageTexture> Cache = new Dictionary<string, ImageTexture>();
        private static readonly Random Rng = new Random(7);

        private static ImageTexture Make(string key, int w, int h, Func<int, int, Color> px)
        {
            if (Cache.TryGetValue(key, out var t)) return t;
            var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) img.SetPixel(x, y, px(x, y));
            img.GenerateMipmaps();
            t = ImageTexture.CreateFromImage(img);
            Cache[key] = t;
            return t;
        }

        private static float Noise(int x, int y, int seed = 0)
        {
            unchecked
            {
                int n = x * 374761393 + y * 668265263 + seed * 1442695041;
                n = (n ^ (n >> 13)) * 1274126177;
                return ((n ^ (n >> 16)) & 0xffff) / 65535f;
            }
        }

        /// <summary>n x n checker tiles with grout lines, one tile = 1 m when repeated W/4.</summary>
        public static ImageTexture Checker(string a, string b, int n) => Make("chk" + a + b + n, 256, 256, (x, y) =>
        {
            int s = 256 / n;
            bool light = ((x / s) + (y / s)) % 2 == 0;
            var c = new Color(light ? a : b);
            if (x % s < 2 || y % s < 2) c = c.Darkened(0.28f);
            else if (y % s < 8 && y % s > 4) c = c.Lightened(0.08f);
            return c.Darkened((Noise(x, y) - 0.5f) * 0.05f);
        });

        public static ImageTexture Subway() => Make("subway", 128, 64, (x, y) =>
        {
            int row = y / 16;
            int xx = (x + (row % 2 == 1 ? 16 : 0)) % 32;
            if (xx < 1 || y % 16 < 1) return new Color("b8c4ca");
            float g = (y % 16) / 16f;
            return new Color(1f, 1f, 1f).Lerp(new Color("e3ebee"), g);
        });

        public static ImageTexture Wood(string baseColor) => Make("wood" + baseColor, 256, 64, (x, y) =>
        {
            var c = new Color(baseColor);
            float grain = Mathf.Sin(y * 0.35f + Mathf.Sin(x * 0.03f) * 3f + Noise(0, y) * 2f) * 0.5f + 0.5f;
            c = c.Darkened(grain * 0.12f + Noise(x, y) * 0.04f);
            if (y % 16 == 0) c = c.Darkened(0.25f);
            return c;
        });

        public static StandardMaterial3D WoodMat(string baseColor) => new StandardMaterial3D
        {
            AlbedoTexture = Wood(baseColor), Roughness = 0.6f, DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Toon,
        };

        public static ImageTexture Marble() => Make("marble", 256, 256, (x, y) =>
        {
            float v = Mathf.Sin((x + y * 0.6f) * 0.04f + Mathf.Sin(y * 0.05f) * 2.5f + Noise(x / 8, y / 8) * 1.5f);
            float vein = Mathf.Pow(Mathf.Abs(v), 12f);
            return new Color("f5f3ef").Darkened(vein * 0.18f + Noise(x, y) * 0.02f);
        });

        public static ImageTexture Splat(string color) => Make("splat" + color, 128, 128, (x, y) =>
        {
            float dx = x - 64, dy = y - 64;
            float a = Mathf.Atan2(dy, dx), r = Mathf.Sqrt(dx * dx + dy * dy);
            float edge = 34 + Mathf.Sin(a * 5) * 7 + Mathf.Sin(a * 11 + 1) * 4;
            float alpha = r < edge ? 0.85f : 0f;
            // a few droplets
            for (int i = 0; i < 7; i++)
            {
                float da = i * 0.9f, dr = 46 + (i % 3) * 6;
                float px = 64 + Mathf.Cos(da) * dr, py = 64 + Mathf.Sin(da) * dr;
                if ((x - px) * (x - px) + (y - py) * (y - py) < 25 + (i % 2) * 20) alpha = 0.85f;
            }
            var c = new Color(color);
            return new Color(c.R, c.G, c.B, alpha);
        });

        public static ImageTexture Sky() => Make("sky", 64, 32, (x, y) =>
        {
            var c = new Color("7ec8f5").Lerp(new Color("ffe9c4"), y / 32f);
            float cloud = 0;
            foreach (var (cx, cy, r) in new[] { (14, 10, 6), (21, 9, 7), (28, 11, 5), (46, 20, 5), (52, 18, 6) })
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) < r * r) cloud = 1;
            return c.Lerp(Colors.White, cloud * 0.85f);
        });
    }
}
