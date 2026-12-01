using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

/// <summary>A firewall's 4 SFP+ ports (LACP) on a 4× SFP+ breakout cable into one QSFP+ port of the switch.</summary>
public class BreakoutTests
{
    private static Project Lab(int cables = 4)
    {
        var sw = new DeviceNode
        {
            Id = "sw", Role = "switch", Name = "core", ShowPortRow = true,
            Ports = [new Port { Id = "q1", Label = "QSFP+1", Type = PortType.Qsfp, Breakout = 4, Untagged = "lan" }, new Port { Id = "x1", Type = PortType.Sfp }],
        };
        var fw = new DeviceNode
        {
            Id = "fw", Role = "firewall", Name = "fw", ShowPortRow = true,
            Ports = [.. Enumerable.Range(1, 5).Select(i => new Port { Id = $"sfp{i}", Type = PortType.Sfp, Untagged = "lan", Lag = "lagg0" })],
        };
        return AutoPlace.Apply(new Project
        {
            Vlans = [new Vlan { Id = "lan", Name = "LAN" }],
            Nodes = [new LegendNode { Id = "legend" }, fw, sw],
            Cables = [.. Enumerable.Range(1, cables).Select(i =>
                new Cable { Id = $"b{i}", A = new PortRef("fw", $"sfp{i}"), B = new PortRef("sw", "q1"), Speed = "10G" })],
        });
    }

    private static Connect Plug(string id, string fwPort, string swPort) =>
        new() { Cable = new Cable { Id = id, A = new PortRef("fw", fwPort), B = new PortRef("sw", swPort) } };

    [Fact]
    public void A_breakout_port_takes_one_cable_per_lane()
    {
        var p = Lab(3).Run(Plug("b4", "sfp4", "q1"));
        Assert.Equal(4, p.CablesAt("sw", "q1").Count);
        Assert.False(p.PortFree("sw", "q1"));
        Assert.Contains("all 4 lanes", Lab().Fails(Plug("b5", "sfp5", "q1")));
        Assert.Empty(ProjectValidator.Check(p));
    }

    [Fact]
    public void Ordinary_ports_still_take_one_cable()
    {
        var p = Lab().Run(Plug("u1", "sfp5", "x1"));
        Assert.Contains("already used", p.Fails(Plug("u2", "sfp5", "x1")));
        var twice = p with { Cables = p.Cables.Add(new Cable { Id = "dup", A = new PortRef("fw", "sfp1"), B = new PortRef("sw", "x1") }) };
        Assert.Contains(ProjectValidator.Check(twice), m => m.Contains("more than one cable"));
    }

    [Fact]
    public void Lanes_can_not_drop_below_the_plugged_cables()
    {
        var p = Lab();
        Assert.Contains("unplug", p.Fails(new SetPort { Node = "sw", Port = "q1", Props = new() { ["breakout"] = 2 } }));
        var q = Lab(2).Run(new SetPort { Node = "sw", Port = "q1", Props = new() { ["breakout"] = 2 } });
        Assert.Equal(2, q.PortAt("sw", "q1")!.MaxCables);
    }

    [Fact]
    public void Networks_set_on_a_breakout_port_reach_every_peer()
    {
        var p = Lab().Run(new SetPort { Node = "sw", Port = "q1", Props = new() { ["untagged"] = null, ["tagged"] = new System.Text.Json.Nodes.JsonArray("lan") }, SyncPeer = true });
        Assert.All(Enumerable.Range(1, 4), i => Assert.Equal(["lan"], p.PortAt("fw", $"sfp{i}")!.Tagged));
        Assert.Empty(p.PortAt("fw", "sfp5")!.Tagged);
    }

    [Fact]
    public void Breakout_cables_fan_out_of_the_jack()
    {
        var layout = new LayoutCache().Build(Lab(), new RenderOptions());
        var xs = layout.Cables.Select(c => (c.Cable.B.Node == "sw" ? c.B : c.A).Point.X).ToList();
        Assert.Equal(4, xs.Distinct().Count());
        Assert.True(xs.Max() - xs.Min() < 72, "all four leave within the QSFP jack");
    }

    [Fact]
    public void The_jack_names_its_peer_and_the_lag_gets_its_ring()
    {
        var svg = SvgExporter.Export(Lab(), new ExportOptions { Redacted = false });
        Assert.Contains("fw ×4", svg);
        Assert.Contains("LACP · lagg0", svg);
        Assert.Contains("lag", LegendInfo.Of(Lab()).Used);
        if (Environment.GetEnvironmentVariable("HOMELAB_EXPORT_DIR") is { } dir)
            File.WriteAllText(Path.Combine(dir, "breakout.svg"), svg);
    }
}
