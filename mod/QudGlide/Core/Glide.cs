using System.Collections.Generic;

namespace QudGlide.Core
{
    public sealed class Glide
    {
        internal readonly List<Vec2> Path = new List<Vec2>(4);
        internal int Segment;

        public long Id { get; internal set; }
        public bool IsPlayer { get; internal set; }
        public long Serial { get; internal set; }
        public double StartMs { get; internal set; }
        public double DurationMs { get; internal set; }
        public double LastNotifyMs { get; internal set; }
        public GridPos Destination { get; internal set; }
        public float Progress { get; internal set; }
        public Vec2 Visual { get; internal set; }

        public bool Started
        {
            get { return !double.IsNaN(StartMs); }
        }

        public int WaypointCount
        {
            get { return Path.Count - 1; }
        }

        public double TileLength()
        {
            double len = 0;
            for (int i = 1; i < Path.Count; i++)
                len += System.Math.Max(System.Math.Abs(Path[i].X - Path[i - 1].X), System.Math.Abs(Path[i].Y - Path[i - 1].Y));
            return len;
        }

        public Vec2 PathPoint(int i)
        {
            return Path[i];
        }

        internal void Evaluate(float u)
        {
            int n = Path.Count;
            if (n == 1)
            {
                Visual = Path[0];
                Segment = 0;
                return;
            }
            float total = 0f;
            for (int i = 1; i < n; i++) total += Path[i - 1].DistanceTo(Path[i]);
            if (total <= 1e-6f || u >= 1f)
            {
                Visual = Path[n - 1];
                Segment = n - 2;
                return;
            }
            if (u < 0f) u = 0f;
            float target = u * total;
            for (int i = 1; i < n; i++)
            {
                float seg = Path[i - 1].DistanceTo(Path[i]);
                if (target <= seg || i == n - 1)
                {
                    float t = seg <= 1e-6f ? 1f : target / seg;
                    if (t > 1f) t = 1f;
                    Visual = Vec2.Lerp(Path[i - 1], Path[i], t);
                    Segment = i - 1;
                    return;
                }
                target -= seg;
            }
        }
    }
}
