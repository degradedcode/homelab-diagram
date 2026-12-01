using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

/// <summary>Connecting one port of a LAG plugs in the rest of the bundle.</summary>
public class LagFillTests
{
    private static Project Lab(int? breakout = null, bool switchLag = false) => new()
    {
        Vlans = [new Vlan { Id = "lan", Name = "LAN" }],
        Nodes =
        [
            new DeviceNode
            {
                Id = "fw", Role = "firewall", Name = "fw",
                Ports = [new Port { Id = "wan", Type = PortType.Rj45 }, .. Enumerable.Range(1, 4).Select(i => new Port { Id = $"sfp{i}", Type = PortType.Sfp, Untagged = "lan", Lag = "lagg0" })],
            },
            new DeviceNode
            {
                Id = "sw", Role = "switch", Name = "sw",
                Ports =
                [
                    new Port { Id = "q1", Type = PortType.Qsfp, Breakout = breakout },
                    .. Enumerable.Range(1, 4).Select(i => new Port { Id = $"x{i}", Type = PortType.Sfp, Lag = switchLag ? "Po1" : null }),
                ],
            },
        ],
    };

    private static Connect Plug(string fw, string sw, bool fill = true) =>
        new() { Cable = new Cable { Id = "", A = new PortRef("fw", fw), B = new PortRef("sw", sw), Speed = "10G" }, ShareNetworks = true, FillLag = fill };

    [Fact]
    public void One_cable_into_a_breakout_port_plugs_in_the_whole_lag()
    {
        var p = Lab(breakout: 4).Run(Plug("sfp1", "q1"));
        Assert.Equal(4, p.CablesAt("sw", "q1").Count);
        Assert.All(Enumerable.Range(1, 4), i => Assert.Single(p.CablesAt("fw", $"sfp{i}")));
        Assert.All(p.Cables, c => Assert.Equal("10G", c.Speed));
        Assert.Equal("lan", p.PortAt("sw", "q1")!.Untagged);
        Assert.Empty(ProjectValidator.Check(p));
        Assert.Equal(4, new Connect { Cable = Plug("sfp1", "q1").Cable, FillLag = true }.Apply(Lab(breakout: 4)).Created.Count);
    }

    [Fact]
    public void A_plain_qsfp_port_becomes_a_4_lane_breakout_port()
    {
        var p = Lab().Run(Plug("sfp2", "q1"));
        Assert.Equal(4, p.PortAt("sw", "q1")!.Breakout);
        Assert.Equal(4, p.CablesAt("sw", "q1").Count);
    }

    [Fact]
    public void Lag_to_lag_pairs_the_free_members_in_order()
    {
        var p = Lab(switchLag: true).Run(Plug("sfp1", "x1"));
        Assert.Equal(4, p.Cables.Count);
        Assert.Contains(p.Cables, c => c.A == new PortRef("fw", "sfp3") && c.B == new PortRef("sw", "x3"));
        Assert.Null(p.PortAt("sw", "q1")!.Breakout);
    }

    [Fact]
    public void Ports_outside_a_lag_and_fill_off_connect_one_cable()
    {
        Assert.Single(Lab(breakout: 4).Run(Plug("sfp1", "q1", fill: false)).Cables);
        Assert.Single(Lab().Run(Plug("sfp1", "x1")).Cables); // the switch port is no breakout and not in a LAG
        Assert.Single(Lab().Run(new Connect { Cable = new Cable { Id = "", A = new PortRef("fw", "wan"), B = new PortRef("sw", "q1") }, FillLag = true }).Cables);
        Assert.Null(Lab().Run(new Connect { Cable = new Cable { Id = "", A = new PortRef("fw", "wan"), B = new PortRef("sw", "q1") }, FillLag = true }).PortAt("sw", "q1")!.Breakout);
    }

    [Fact]
    public void An_existing_single_cable_can_be_filled_later_in_one_step()
    {
        var one = Lab().Run(Plug("sfp1", "q1", fill: false));
        var cable = one.Cables[0];
        Assert.Equal(3, LagFill.Missing(one, cable).Count);
        Assert.Equal("lagg0", LagFill.LagOf(one, cable));
        var h = new History(one);
        Assert.True(h.Dispatch(new FillLag { Cable = cable.Id }).Ok);
        Assert.Equal(4, h.Current.Cables.Count);
        Assert.Empty(LagFill.Missing(h.Current, cable));
        Assert.Contains("no LAG ports left", h.Current.Fails(new FillLag { Cable = cable.Id }));
        h.Undo();
        Assert.Single(h.Current.Cables);
        Assert.Null(h.Current.PortAt("sw", "q1")!.Breakout);
    }
}
