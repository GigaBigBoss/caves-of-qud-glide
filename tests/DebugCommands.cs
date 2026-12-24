using QudGlide.Core;

namespace QudGlide.Tests;

public static class DebugCommands
{
    sealed class SnapSpy : IGlideObserver
    {
        public readonly List<GlideEvent> Events = new();
        public IGlideObserver Inner;
        public void OnEvent(in GlideEvent e)
        {
            Events.Add(e);
            Inner?.OnEvent(e);
        }
    }

    public static int ExternalSnaps(string scenario, int seed)
    {
        var res = ProtocolSim.Run(ProtocolScenario.Get(scenario), seed);
        var m = res.Model;
        int shown = 0;
        for (int i = 0; i < m.Frames.Count && shown < 4; i++)
        {
            var f = m.Frames[i];
            foreach (var e in f.Events.Where(e => e.Kind == "Snapped" && e.Reason == "External"))
            {
                shown++;
                Console.WriteLine($"EXTERNAL id={e.Id} t={f.T:0.#} dest=({e.Tx},{e.Ty})");
                for (int k = Math.Max(0, i - 6); k <= Math.Min(m.Frames.Count - 1, i + 1); k++)
                {
                    var fk = m.Frames[k];
                    var o = fk.Objects.FirstOrDefault(x => x.Id == e.Id);
                    var evs = string.Join(" ", fk.Events.Where(x => x.Id == e.Id).Select(x => $"{x.Kind}/{x.Reason}({x.Fx},{x.Fy})->({x.Tx},{x.Ty})"));
                    var mvs = string.Join(" ", fk.Moves.Where(x => x.Id == e.Id).Select(x => $"({x.Fx},{x.Fy})->({x.Tx},{x.Ty})"));
                    Console.WriteLine($"  t={fk.T:0.#} L=({o?.Lx},{o?.Ly}) V=({o?.Vx:0.##},{o?.Vy:0.##}) G={o?.G} H={o?.H} | ev: {evs} | truth: {mvs}");
                }
            }
        }
        return 0;
    }
}
