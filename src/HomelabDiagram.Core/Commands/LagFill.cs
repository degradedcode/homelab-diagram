using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// Plugs in the rest of a LAG once one of its ports is cabled: the other free members of the bundle go to the
/// same breakout port (one per free lane) or, LAG to LAG, to the next free members on the other side.
/// </summary>
public static class LagFill
{
    /// <summary>Lanes given to a QSFP port that gets a LAG member without being set up as a breakout port.</summary>
    public const int QsfpLanes = 4;

    /// <summary>The cables <see cref="Fill"/> would add for <paramref name="cable"/>, without changing anything.</summary>
    public static IReadOnlyList<Cable> Missing(Project p, Cable cable) => Plan(AutoBreakout(p, cable), cable);

    /// <summary>The LAG name the fill is for, or null.</summary>
    public static string? LagOf(Project p, Cable cable) => p.PortAt(cable.A.Node, cable.A.Port)?.Lag ?? p.PortAt(cable.B.Node, cable.B.Port)?.Lag;

    internal static Project Fill(Project p, Cable cable, bool shareNetworks, List<string> created)
    {
        p = AutoBreakout(p, cable);
        foreach (var extra in Plan(p, cable))
        {
            var r = new Connect { Cable = extra, ShareNetworks = shareNetworks }.Apply(p);
            if (!r.Ok) break;
            p = r.Project!;
            created.AddRange(r.Created);
        }
        return p;
    }

    /// <summary>
    /// A QSFP port outside any LAG that takes a member of a LAG with 2+ ports can only be the single end of a
    /// breakout cable (QSFP+ → 4× SFP+), so it gets 4 lanes.
    /// </summary>
    private static Project AutoBreakout(Project p, Cable cable)
    {
        foreach (var (q, other) in new[] { (cable.A, cable.B), (cable.B, cable.A) })
        {
            var qp = p.PortAt(q.Node, q.Port);
            var op = p.PortAt(other.Node, other.Port);
            if (qp is not { Type: PortType.Qsfp, Breakout: null, Lag: null } || op?.Lag is not { } lag) continue;
            if (Members(p, other.Node, lag).Count < 2) continue;
            var r = new SetPort { Node = q.Node, Port = q.Port, Props = new() { ["breakout"] = QsfpLanes } }.Apply(p);
            if (r.Ok) p = r.Project!;
        }
        return p;
    }

    private static List<Cable> Plan(Project p, Cable cable)
    {
        var pa = p.PortAt(cable.A.Node, cable.A.Port);
        var pb = p.PortAt(cable.B.Node, cable.B.Port);
        if (pa is null || pb is null || (pa.Lag is null && pb.Lag is null) || cable.A.Node == cable.B.Node) return [];
        var a = Open(p, cable.A, pa);
        var b = Open(p, cable.B, pb);
        return [.. a.Zip(b, (x, y) => cable with { Id = "", A = new PortRef(cable.A.Node, x), B = new PortRef(cable.B.Node, y), Waypoints = [] })];
    }

    /// <summary>Where more cables of the bundle can go at this end: the free lanes of a breakout port, else the free LAG members.</summary>
    private static List<string> Open(Project p, PortRef end, Port port)
    {
        if (port.MaxCables > 1) return [.. Enumerable.Repeat(end.Port, port.MaxCables - p.CablesAt(end.Node, end.Port).Count)];
        if (port.Lag is not { } lag) return [];
        return [.. Members(p, end.Node, lag).Where(x => x.Id != end.Port && p.PortFree(end.Node, x.Id)).Select(x => x.Id)];
    }

    private static List<Port> Members(Project p, string node, string lag) =>
        p.Find(node) is { } n && Command.PortsOf(n) is { } ports ? [.. ports.Where(x => x.Lag == lag)] : [];
}
