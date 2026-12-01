using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class PortBulkTests
{
    private static Project Switch(int n)
    {
        var sw = new DeviceNode
        {
            Id = "sw", Role = "switch", Name = "sw", ShowPortRow = true,
            Ports = [.. Enumerable.Range(1, n).Select(i => new Port { Id = $"port{i}", Label = $"{i}", Type = PortType.Rj45 })],
        };
        var pc = new DeviceNode { Id = "pc", Role = "workstation", Name = "pc", Ports = [new Port { Id = "eth0" }] };
        return new Project
        {
            Nodes = [sw, pc],
            Cables = [new Cable { Id = "c", A = new PortRef("sw", "port3"), B = new PortRef("pc", "eth0") }],
        };
    }

    [Fact]
    public void Relabels_and_retypes_every_port_and_keeps_ids_and_cables()
    {
        var p = Switch(24);
        var cmd = PortBulk.Edit("sw", p.Find<DeviceNode>("sw")!.Ports, true, "x", 1, PortType.Sfp)!;
        var after = p.Run(cmd);
        var ports = after.Find<DeviceNode>("sw")!.Ports;
        Assert.Equal(Enumerable.Range(1, 24).Select(i => $"x{i}"), ports.Select(x => x.Label));
        Assert.All(ports, x => Assert.Equal(PortType.Sfp, x.Type));
        Assert.Equal(Enumerable.Range(1, 24).Select(i => $"port{i}"), ports.Select(x => x.Id));
        Assert.NotNull(after.CableAt("sw", "port3"));
    }

    [Fact]
    public void A_run_of_ports_can_start_at_any_number_and_keep_its_type()
    {
        var p = Switch(8);
        var run = p.Find<DeviceNode>("sw")!.Ports.Skip(4).ToList();
        var after = p.Run(PortBulk.Edit("sw", run, true, "sfp+", 1, null)!);
        var ports = after.Find<DeviceNode>("sw")!.Ports;
        Assert.Equal(["1", "2", "3", "4", "sfp+1", "sfp+2", "sfp+3", "sfp+4"], ports.Select(x => x.Label));
        Assert.All(ports, x => Assert.Equal(PortType.Rj45, x.Type));
    }

    [Fact]
    public void Type_only_keeps_labels_and_nothing_to_do_is_null()
    {
        var p = Switch(4);
        var ports = p.Find<DeviceNode>("sw")!.Ports;
        var after = p.Run(PortBulk.Edit("sw", ports, false, null, 1, PortType.Qsfp)!);
        Assert.Equal(["1", "2", "3", "4"], after.Find<DeviceNode>("sw")!.Ports.Select(x => x.Label));
        Assert.Null(PortBulk.Edit("sw", ports, true, null, 1, PortType.Rj45));
    }

    [Fact]
    public void It_is_one_undo_step()
    {
        var p = Switch(4);
        var cmd = PortBulk.Edit("sw", p.Find<DeviceNode>("sw")!.Ports, true, "x", 1, PortType.Sfp)!;
        Assert.IsType<Batch>(cmd);
        Assert.Equal("Edit ports", cmd.Label);
    }
}
