using System;

namespace OneBrain.Game.Sim
{
    /// <summary>Plane vector. World units are metres; +X right, +Y toward the camera (the "south" wall).</summary>
    public struct Vec2
    {
        public float X, Y;
        public Vec2(float x, float y) { X = x; Y = y; }

        public static readonly Vec2 Zero = new Vec2(0, 0);
        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Y - b.Y);
        public static Vec2 operator -(Vec2 a) => new Vec2(-a.X, -a.Y);
        public static Vec2 operator *(Vec2 a, float s) => new Vec2(a.X * s, a.Y * s);
        public static Vec2 operator *(float s, Vec2 a) => new Vec2(a.X * s, a.Y * s);
        public static Vec2 operator /(Vec2 a, float s) => new Vec2(a.X / s, a.Y / s);

        public float Length => MathF.Sqrt(X * X + Y * Y);
        public float LengthSq => X * X + Y * Y;
        public Vec2 Normalized { get { float l = Length; return l > 1e-6f ? this / l : Zero; } }
        public static float Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
        public static float Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;
        public static float Distance(Vec2 a, Vec2 b) => (a - b).Length;
        public static Vec2 FromAngle(float a) => new Vec2(MathF.Cos(a), MathF.Sin(a));
        public float Angle => MathF.Atan2(Y, X);
        public Vec2 ClampLength(float max) { float l = Length; return l > max ? this * (max / l) : this; }
        public static Vec2 Lerp(Vec2 a, Vec2 b, float t) => a + (b - a) * t;
        /// <summary>Moves toward target by at most maxDelta.</summary>
        public static Vec2 MoveTowards(Vec2 a, Vec2 b, float maxDelta)
        {
            var d = b - a;
            float l = d.Length;
            return l <= maxDelta || l < 1e-6f ? b : a + d / l * maxDelta;
        }
        public Vec2 Rotate(float a) { float c = MathF.Cos(a), s = MathF.Sin(a); return new Vec2(X * c - Y * s, X * s + Y * c); }
        public override string ToString() => "(" + X.ToString("0.00") + "," + Y.ToString("0.00") + ")";
    }

    public struct Rect
    {
        public float MinX, MinY, MaxX, MaxY;
        public Rect(float minX, float minY, float maxX, float maxY) { MinX = minX; MinY = minY; MaxX = maxX; MaxY = maxY; }
        public bool Contains(Vec2 p, float margin = 0) => p.X >= MinX - margin && p.X <= MaxX + margin && p.Y >= MinY - margin && p.Y <= MaxY + margin;
        public Vec2 ClosestPoint(Vec2 p) => new Vec2(Math.Clamp(p.X, MinX, MaxX), Math.Clamp(p.Y, MinY, MaxY));
        public float DistanceTo(Vec2 p) => Vec2.Distance(p, ClosestPoint(p));
        public Vec2 Center => new Vec2((MinX + MaxX) / 2, (MinY + MaxY) / 2);
    }

    public static class MathUtil
    {
        public static float WrapAngle(float a)
        {
            while (a > MathF.PI) a -= 2 * MathF.PI;
            while (a < -MathF.PI) a += 2 * MathF.PI;
            return a;
        }

        public static float MoveAngle(float from, float to, float maxDelta)
        {
            float d = WrapAngle(to - from);
            if (MathF.Abs(d) <= maxDelta) return to;
            return WrapAngle(from + MathF.Sign(d) * maxDelta);
        }

        /// <summary>Push a circle out of a rectangle. Returns the push vector (zero if no overlap).</summary>
        public static Vec2 PushOutOfRect(Vec2 c, float r, Rect rect)
        {
            var closest = rect.ClosestPoint(c);
            var d = c - closest;
            float dist = d.Length;
            if (dist >= r) return Vec2.Zero;
            if (dist > 1e-5f) return d / dist * (r - dist);
            // centre inside the rect: push out along the shallowest axis
            float left = c.X - rect.MinX, right = rect.MaxX - c.X, top = c.Y - rect.MinY, bottom = rect.MaxY - c.Y;
            float m = MathF.Min(MathF.Min(left, right), MathF.Min(top, bottom));
            if (m == left) return new Vec2(-(left + r), 0);
            if (m == right) return new Vec2(right + r, 0);
            if (m == top) return new Vec2(0, -(top + r));
            return new Vec2(0, bottom + r);
        }
    }
}
