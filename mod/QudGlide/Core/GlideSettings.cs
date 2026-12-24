namespace QudGlide.Core
{
    public enum EasingKind
    {
        Linear,
        SmoothStep,
        EaseOutQuad
    }

    public static class Easing
    {
        public static float Apply(EasingKind kind, float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            switch (kind)
            {
                case EasingKind.SmoothStep:
                    return t * t * (3f - 2f * t);
                case EasingKind.EaseOutQuad:
                    return 1f - (1f - t) * (1f - t);
                default:
                    return t;
            }
        }
    }

    public sealed class GlideSettings
    {
        public bool Enabled = true;
        public bool PlayerOnly = false;
        public double DurationMs = 150.0;
        public double MinDurationMs = 50.0;
        public double MaxDurationMs = 1600.0;
        public double TickMs = 50.0;
        public bool DiagonalStretch = true;
        public double SpeedCapBacklogTiles = 2.0;
        public double MaxBackdateMs = 20.0;
        public float MaxStepTiles = 0.95f;
        public double MaxStepFrameMs = 50.0;
        public bool AdaptToCadence = true;
        public int MaxStepDistance = 1;
        public int MaxWaypoints = 6;
        public EasingKind Easing = EasingKind.Linear;

        public GlideSettings Clone()
        {
            return (GlideSettings)MemberwiseClone();
        }
    }
}
