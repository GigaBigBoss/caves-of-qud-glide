using System.Text.Json;

namespace QudGlide.Tests;

public sealed class TraceMeta
{
    public double DurationMs, MinDurationMs, MaxBackdateMs, MaxGlideMs;
    public int MaxStep, MaxWaypoints;
    public bool Enabled, PlayerOnly;
}

public sealed class TObj
{
    public long Id;
    public int Lx, Ly;
    public double Vx, Vy;
    public bool G, H;
    public long Serial;
    public double P;
    public TObj Clone() => (TObj)MemberwiseClone();
}

public sealed class TEvent
{
    public string Kind, Reason;
    public long Id, Serial;
    public double T;
    public int Fx, Fy, Tx, Ty;
}

public sealed class TMove
{
    public long Id, Step;
    public int Fx, Fy, Tx, Ty;
    public double T;
    public int Dist => Math.Max(Math.Abs(Fx - Tx), Math.Abs(Fy - Ty));
}

public sealed class TFrame
{
    public double T;
    public List<TObj> Objects = new();
    public List<TEvent> Events = new();
    public List<TMove> Moves = new();
    public bool Zone;
}

public sealed class TraceModel
{
    public TraceMeta Meta = new();
    public List<TFrame> Frames = new();

    public static TraceModel Load(string path) => Parse(File.ReadAllText(path));

    public static TraceModel Parse(string text)
    {
        var m = new TraceModel();
        using var reader = new StringReader(text);
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("hb", out _)) continue;
            if (root.TryGetProperty("meta", out var meta))
            {
                m.Meta.DurationMs = meta.GetProperty("durationMs").GetDouble();
                m.Meta.MinDurationMs = meta.GetProperty("minDurationMs").GetDouble();
                m.Meta.MaxGlideMs = meta.TryGetProperty("maxGlideMs", out var mg) ? mg.GetDouble() : m.Meta.DurationMs;
                m.Meta.MaxBackdateMs = meta.GetProperty("maxBackdateMs").GetDouble();
                m.Meta.MaxStep = meta.GetProperty("maxStep").GetInt32();
                m.Meta.MaxWaypoints = meta.GetProperty("maxWaypoints").GetInt32();
                m.Meta.Enabled = meta.GetProperty("enabled").GetBoolean();
                m.Meta.PlayerOnly = meta.GetProperty("playerOnly").GetBoolean();
                continue;
            }
            var f = new TFrame { T = root.GetProperty("t").GetDouble() };
            foreach (var o in root.GetProperty("o").EnumerateArray())
                f.Objects.Add(new TObj
                {
                    Id = o[0].GetInt64(), Lx = o[1].GetInt32(), Ly = o[2].GetInt32(),
                    Vx = o[3].GetDouble(), Vy = o[4].GetDouble(),
                    G = o[5].GetInt32() == 1, H = o[6].GetInt32() == 1,
                    Serial = o[7].GetInt64(), P = o[8].GetDouble()
                });
            foreach (var e in root.GetProperty("e").EnumerateArray())
                f.Events.Add(new TEvent
                {
                    Kind = e[0].GetString(), Id = e[1].GetInt64(), Reason = e[2].GetString(), T = e[3].GetDouble(),
                    Fx = e[4].GetInt32(), Fy = e[5].GetInt32(), Tx = e[6].GetInt32(), Ty = e[7].GetInt32(), Serial = e[8].GetInt64()
                });
            foreach (var mv in root.GetProperty("m").EnumerateArray())
                f.Moves.Add(new TMove
                {
                    Id = mv[0].GetInt64(), Fx = mv[1].GetInt32(), Fy = mv[2].GetInt32(),
                    Tx = mv[3].GetInt32(), Ty = mv[4].GetInt32(), Step = mv[5].GetInt64(), T = mv[6].GetDouble()
                });
            f.Zone = root.GetProperty("z").GetArrayLength() > 0;
            m.Frames.Add(f);
        }
        return m;
    }
}
