namespace HomelabDiagram.Core.Model;

/// <summary>Finds broken references in a project: unknown parents, networks, cable ends, and ports with more cables than lanes.</summary>
public static class ProjectValidator
{
    public static List<string> Check(Project p)
    {
        var problems = new List<string>();
        var ids = new HashSet<string>();
        foreach (var n in p.Nodes)
            if (!ids.Add(n.Id)) problems.Add($"duplicate node id '{n.Id}'");
        var vlans = p.Vlans.Select(v => v.Id).ToHashSet();

        void Vlan(string? id, string where)
        {
            if (id is not null && !vlans.Contains(id)) problems.Add($"{where}: unknown network '{id}'");
        }

        foreach (var n in p.Nodes)
        {
            if (n.Parent is { } parent && !ids.Contains(parent)) problems.Add($"{n.Id}: unknown parent '{parent}'");
            var ports = n switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => [] };
            foreach (var port in ports)
            {
                Vlan(port.Untagged, $"{n.Id}:{port.Id}");
                foreach (var t in port.Tagged) Vlan(t, $"{n.Id}:{port.Id}");
            }
            switch (n)
            {
                case DeviceNode d:
                    Vlan(d.Vlan, d.Id);
                    foreach (var s in d.Ssids) Vlan(s.Vlan, $"{d.Id} SSID {s.Name}");
                    break;
                case ZoneNode z: Vlan(z.Vlan, z.Id); break;
                case GuestNode g: Vlan(g.Vlan, g.Id); break;
                case AreaNode a: Vlan(a.Vlan, a.Id); break;
            }
        }

        var used = new Dictionary<string, int>();
        foreach (var c in p.Cables)
        {
            foreach (var end in new[] { c.A, c.B })
            {
                var node = p.Find(end.Node);
                var ports = node switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => null };
                if (ports is null) problems.Add($"cable {c.Id}: unknown node '{end.Node}'");
                else if (!ports.Any(x => x.Id == end.Port)) problems.Add($"cable {c.Id}: unknown port '{end}'");
                var count = used[end.ToString()] = used.GetValueOrDefault(end.ToString()) + 1;
                var max = p.PortAt(end.Node, end.Port)?.MaxCables ?? 1;
                if (count == max + 1) problems.Add(max == 1 ? $"port {end} has more than one cable" : $"port {end} has more than {max} cables");
            }
        }
        return problems;
    }
}
