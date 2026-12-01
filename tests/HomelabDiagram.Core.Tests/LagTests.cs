using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Themes;

namespace HomelabDiagram.Core.Tests;

public class LagTests
{
    /// <summary>A switch with two QSFP28 ports bonded to a server, 100G each.</summary>
    private static Project Bonded()
    {
        Port Q(string id, string lag) => new() { Id = id, Label = id.ToUpperInvariant(), Type = PortType.Qsfp, Untagged = "lan", Lag = lag };
        var sw = new DeviceNode { Id = "sw", Role = "switch", Name = "core", ShowPortRow = true, Ports = [Q("q1", "Po1"), Q("q2", "Po1")] };
        var srv = new DeviceNode { Id = "srv", Role = "server", Name = "pve", Ports = [Q("nic0", "bond0"), Q("nic1", "bond0")] };
        var p = new Project
        {
            Vlans = [new Vlan { Id = "lan", Name = "LAN", Color = "#58a6ff" }],
            Nodes = [new LegendNode { Id = "legend" }, sw, srv],
            Cables =
            [
                new Cable { Id = "c1", A = new PortRef("sw", "q1"), B = new PortRef("srv", "nic0"), Speed = "100G" },
                new Cable { Id = "c2", A = new PortRef("sw", "q2"), B = new PortRef("srv", "nic1"), Speed = "100G" },
            ],
        };
        return AutoPlace.Apply(p);
    }

    [Fact]
    public void Qsfp_and_lag_survive_a_json_round_trip()
    {
        var back = ProjectJson.Deserialize(ProjectJson.Serialize(Bonded()));
        var port = back.Find<DeviceNode>("srv")!.Ports[0];
        Assert.Equal(PortType.Qsfp, port.Type);
        Assert.Equal("bond0", port.Lag);
        Assert.Contains("\"qsfp\"", ProjectJson.Serialize(back));
    }

    [Fact]
    public void Bundles_get_a_ring_a_bracket_and_a_legend_row()
    {
        var svg = SvgExporter.Export(Bonded(), new ExportOptions { Redacted = false });
        Assert.Contains("lag-bundles", svg);
        Assert.Contains("LACP · bond0", svg);
        Assert.Contains("LACP · Po1", svg);
        Assert.Contains("LACP bundle", svg);
        Assert.Contains("lag", LegendInfo.Of(Bonded()).Used);
        if (Environment.GetEnvironmentVariable("HOMELAB_EXPORT_DIR") is { } dir)
            File.WriteAllText(Path.Combine(dir, "lag.svg"), svg);
    }

    [Fact]
    public void A_single_bonded_cable_is_not_a_bundle()
    {
        var p = Bonded();
        p = p with { Cables = p.Cables.RemoveAt(1) };
        Assert.DoesNotContain("lag-bundles", SvgExporter.Export(p, new ExportOptions { Redacted = false }));
        Assert.DoesNotContain("lag", LegendInfo.Of(p).Used);
    }

    [Fact]
    public void Faster_links_draw_wider()
    {
        var t = Theme.Load("dark");
        Assert.True(t.SpeedWidth("100G") > t.SpeedWidth("40G"));
        Assert.True(t.SpeedWidth("40G") > t.SpeedWidth("25G"));
        Assert.True(t.SpeedWidth("25G") > t.SpeedWidth("10G"));
    }
}
