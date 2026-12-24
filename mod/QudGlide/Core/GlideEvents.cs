namespace QudGlide.Core
{
    public enum GlideEventKind
    {
        Ignored,
        Queued,
        Appended,
        Rebased,
        Started,
        Finished,
        Snapped,
        Removed,
        Cleared
    }

    public enum SnapReason
    {
        None,
        Disabled,
        NotPlayer,
        TooFar,
        TooManyWaypoints,
        Discontinuity,
        External
    }

    public struct GlideEvent
    {
        public readonly GlideEventKind Kind;
        public readonly long Id;
        public readonly SnapReason Reason;
        public readonly double TimeMs;
        public readonly GridPos From;
        public readonly GridPos To;
        public readonly long Serial;

        public GlideEvent(GlideEventKind kind, long id, SnapReason reason, double timeMs, GridPos from, GridPos to, long serial)
        {
            Kind = kind;
            Id = id;
            Reason = reason;
            TimeMs = timeMs;
            From = from;
            To = to;
            Serial = serial;
        }
    }

    public interface IGlideObserver
    {
        void OnEvent(in GlideEvent e);
    }
}
