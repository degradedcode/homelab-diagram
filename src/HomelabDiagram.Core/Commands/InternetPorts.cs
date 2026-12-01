using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// The internet cloud takes any number of uplinks: it always has exactly one free port to connect the next WAN to.
/// A port is added when the last one is taken, and spare ones go again when cables are removed.
/// <see cref="History"/> applies this after every step (not inside commands, so a batch can add a port and then use it).
/// </summary>
public static class InternetPorts
{
    /// <summary>The project with one free port on every internet node; the same instance when nothing changes.</summary>
    public static Project Spare(Project p)
    {
        var result = p;
        foreach (var i in p.Nodes.OfType<InternetNode>())
        {
            var free = i.Ports.Where(x => p.PortFree(i.Id, x.Id)).ToList();
            if (free.Count == 1) continue;
            var ports = free.Count == 0
                ? i.Ports.Add(new Port { Id = Ids.NewPortId(i.Ports, $"wan{i.Ports.Count + 1}"), Label = $"WAN {i.Ports.Count + 1}" })
                : i.Ports.RemoveAll(x => free.Skip(1).Contains(x));
            result = result with { Nodes = result.Nodes.Replace(result.Find(i.Id)!, i with { Ports = ports }) };
        }
        return result;
    }
}
