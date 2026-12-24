using System;
using System.Globalization;

namespace QudGlide.Core
{
    public struct GridPos : IEquatable<GridPos>
    {
        public readonly int X;
        public readonly int Y;

        public GridPos(int x, int y)
        {
            X = x;
            Y = y;
        }

        public int Chebyshev(GridPos o)
        {
            return Math.Max(Math.Abs(X - o.X), Math.Abs(Y - o.Y));
        }

        public Vec2 ToVec()
        {
            return new Vec2(X, Y);
        }

        public bool Equals(GridPos o)
        {
            return X == o.X && Y == o.Y;
        }

        public override bool Equals(object obj)
        {
            return obj is GridPos && Equals((GridPos)obj);
        }

        public override int GetHashCode()
        {
            return (X * 397) ^ Y;
        }

        public static bool operator ==(GridPos a, GridPos b)
        {
            return a.Equals(b);
        }

        public static bool operator !=(GridPos a, GridPos b)
        {
            return !a.Equals(b);
        }

        public override string ToString()
        {
            return "(" + X + "," + Y + ")";
        }
    }

    public struct Vec2
    {
        public readonly float X;
        public readonly float Y;

        public Vec2(float x, float y)
        {
            X = x;
            Y = y;
        }

        public static Vec2 Lerp(Vec2 a, Vec2 b, float t)
        {
            return new Vec2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }

        public float DistanceTo(Vec2 o)
        {
            float dx = X - o.X;
            float dy = Y - o.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public override string ToString()
        {
            return "(" + X.ToString("0.###", CultureInfo.InvariantCulture) + "," + Y.ToString("0.###", CultureInfo.InvariantCulture) + ")";
        }
    }
}
