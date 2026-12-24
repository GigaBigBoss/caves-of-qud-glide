using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace QudGlide.Core
{
    public struct ObjectSample
    {
        public long Id;
        public GridPos Logical;
        public Vec2 Visual;
        public bool Gliding;
        public bool Hidden;
        public long Serial;
        public float Progress;
    }

    public sealed class TraceRecorder : IGlideObserver
    {
        readonly TextWriter writer;
        readonly List<GlideEvent> events = new List<GlideEvent>();
        readonly StringBuilder moves = new StringBuilder();
        readonly StringBuilder zones = new StringBuilder();
        readonly StringBuilder sb = new StringBuilder(8192);

        public int FramesWritten { get; private set; }
        public string FrameExtra;

        public void WriteRaw(string line)
        {
            writer.WriteLine(line);
        }

        public TraceRecorder(TextWriter writer, GlideSettings s)
        {
            this.writer = writer;
            sb.Append("{\"meta\":{\"v\":1");
            sb.Append(",\"durationMs\":").Append(F(s.DurationMs));
            sb.Append(",\"minDurationMs\":").Append(F(s.MinDurationMs));
            double straight = GlideEngine.Cadence(s, double.PositiveInfinity, new GridPos(0, 0), new GridPos(1, 0));
            double diagonal = GlideEngine.Cadence(s, double.PositiveInfinity, new GridPos(0, 0), new GridPos(1, 1));
            sb.Append(",\"maxGlideMs\":").Append(F(System.Math.Max(straight, diagonal)));
            sb.Append(",\"diagonalStretch\":").Append(s.DiagonalStretch ? "true" : "false");
            sb.Append(",\"maxBackdateMs\":").Append(F(s.MaxBackdateMs));
            sb.Append(",\"maxStep\":").Append(s.MaxStepDistance);
            sb.Append(",\"maxWaypoints\":").Append(s.MaxWaypoints);
            sb.Append(",\"enabled\":").Append(s.Enabled ? "true" : "false");
            sb.Append(",\"playerOnly\":").Append(s.PlayerOnly ? "true" : "false");
            sb.Append("}}");
            writer.WriteLine(sb.ToString());
            sb.Length = 0;
        }

        public void OnEvent(in GlideEvent e)
        {
            events.Add(e);
        }

        public void LogMove(long id, GridPos from, GridPos to, long step, double t)
        {
            LogMove(id, from, to, step, t, true);
        }

        public void LogMove(long id, GridPos from, GridPos to, long step, double t, bool eligible)
        {
            if (moves.Length > 0) moves.Append(',');
            moves.Append('[').Append(id).Append(',').Append(from.X).Append(',').Append(from.Y).Append(',')
                .Append(to.X).Append(',').Append(to.Y).Append(',').Append(step).Append(',').Append(F(t)).Append(',')
                .Append(eligible ? '1' : '0').Append(']');
        }

        public void LogZoneChange(double t)
        {
            if (zones.Length > 0) zones.Append(',');
            zones.Append(F(t));
        }

        public void WriteFrame(double t, List<ObjectSample> objects)
        {
            sb.Append("{\"t\":").Append(F(t)).Append(",\"o\":[");
            for (int i = 0; i < objects.Count; i++)
            {
                ObjectSample o = objects[i];
                if (i > 0) sb.Append(',');
                sb.Append('[').Append(o.Id).Append(',').Append(o.Logical.X).Append(',').Append(o.Logical.Y).Append(',')
                    .Append(F(o.Visual.X)).Append(',').Append(F(o.Visual.Y)).Append(',')
                    .Append(o.Gliding ? '1' : '0').Append(',').Append(o.Hidden ? '1' : '0').Append(',')
                    .Append(o.Serial).Append(',').Append(F(o.Progress)).Append(']');
            }
            sb.Append("],\"e\":[");
            for (int i = 0; i < events.Count; i++)
            {
                GlideEvent e = events[i];
                if (i > 0) sb.Append(',');
                sb.Append("[\"").Append(e.Kind.ToString()).Append("\",").Append(e.Id).Append(",\"").Append(e.Reason.ToString()).Append("\",")
                    .Append(F(e.TimeMs)).Append(',').Append(e.From.X).Append(',').Append(e.From.Y).Append(',')
                    .Append(e.To.X).Append(',').Append(e.To.Y).Append(',').Append(e.Serial).Append(']');
            }
            sb.Append("],\"m\":[").Append(moves.ToString()).Append("],\"z\":[").Append(zones.ToString()).Append(']');
            if (FrameExtra != null) sb.Append(",\"x\":").Append(FrameExtra);
            sb.Append('}');
            FrameExtra = null;
            writer.WriteLine(sb.ToString());
            sb.Length = 0;
            events.Clear();
            moves.Length = 0;
            zones.Length = 0;
            FramesWritten++;
        }

        public void Flush()
        {
            writer.Flush();
        }

        static string F(double v)
        {
            return v.ToString("0.#####", CultureInfo.InvariantCulture);
        }
    }
}
