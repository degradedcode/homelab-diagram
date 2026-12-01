using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class InternetPortsTests
{
    private static Project Lab() => new()
    {
        Nodes =
        [
            new InternetNode { Id = "net", Ports = [new Port { Id = "wan", Label = "WAN" }] },
            new DeviceNode { Id = "fw", Role = "firewall", Ports = [new Port { Id = "wan1" }, new Port { Id = "wan2" }] },
        ],
    };

    private static Cable Plug(string fw, string net) => new() { Id = "", A = new PortRef("fw", fw), B = new PortRef("net", net) };

    private static List<string> Free(History h) =>
        [.. h.Current.Find<InternetNode>("net")!.Ports.Where(x => h.Current.PortFree("net", x.Id)).Select(x => x.Id)];

    [Fact]
    public void The_cloud_always_has_one_free_port_for_the_next_wan()
    {
        var h = new History(Lab());
        Assert.Equal(["wan"], Free(h));

        Assert.True(h.Dispatch(new Connect { Cable = Plug("wan1", "wan") }).Ok);
        Assert.Single(Free(h));
        var spare = Free(h)[0];
        Assert.True(h.Dispatch(new Connect { Cable = Plug("wan2", spare) }).Ok);
        Assert.Equal(3, h.Current.Find<InternetNode>("net")!.Ports.Count);
        Assert.Single(Free(h));

        // removing a cable drops the spare port again
        h.Dispatch(new Disconnect { Id = h.Current.CablesAt("fw", "wan2")[0].Id });
        Assert.Equal(2, h.Current.Find<InternetNode>("net")!.Ports.Count);
        Assert.Single(Free(h));

        h.Undo();
        Assert.Equal(2, h.Current.Cables.Count);
    }

    [Fact]
    public void A_file_whose_only_cloud_port_is_used_opens_with_a_spare()
    {
        var p = new Connect { Cable = Plug("wan1", "wan") }.Apply(Lab()).Project!;
        Assert.DoesNotContain(p.Find<InternetNode>("net")!.Ports, x => p.PortFree("net", x.Id));
        Assert.Single(Free(new History(p)));
    }

    [Fact]
    public void Nothing_changes_when_the_cloud_already_has_one_free_port()
    {
        var p = Lab();
        Assert.Same(p, InternetPorts.Spare(p));
    }
}
