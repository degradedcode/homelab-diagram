using HomelabDiagram.Core.Commands;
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

    // ring around x 100–200 at y 50, card above it (cables leave downwards)
    private static List<(IReadOnlyList<Pt>, double)> Lines(params double[] xs) =>
        [.. xs.Select(x => ((IReadOnlyList<Pt>)[new Pt(x, 0), new Pt(x, 400)], 4.0))];

    [Fact]
    public void The_lacp_tag_sits_right_of_the_ring_when_that_is_clear()
    {
        var (x, _, anchor, _) = CableRenderer.TagSpot(80, 150, 50, 50, false, Lines(), []);
        Assert.Equal(("start", 206.0), (anchor, x));
    }

    [Fact]
    public void The_lacp_tag_moves_off_a_cable_that_runs_past_the_ring()
    {
        var (_, _, anchor, box) = CableRenderer.TagSpot(80, 150, 50, 50, false, Lines(240), []);
        Assert.Equal("end", anchor); // left of the ring
        Assert.True(box.X1 <= 94);
        var both = CableRenderer.TagSpot(80, 150, 50, 50, false, Lines(60, 240, 150), []);
        Assert.True(both.Box.X0 > 240, $"tag at {both.Box} should clear the cable at x 240");
        var taken = CableRenderer.TagSpot(80, 150, 50, 50, false, Lines(), [new CableRenderer.Box(200, 30, 300, 70)]);
        Assert.Equal("end", taken.Anchor);
    }

    private static List<CableRenderer.BundleTag> TagsOf(Project p, bool editor = false)
    {
        var layout = new LayoutCache().Build(p, new RenderOptions { Redacted = false, Editor = editor });
        return CableRenderer.Tags(layout.Ctx, layout.Cables);
    }

    [Fact]
    public void A_dragged_lacp_tag_stays_where_it_was_put_relative_to_its_ring()
    {
        var p = Bonded();
        var r = new MoveLagTag { Node = "srv", Lag = "bond0", Dx = -120, Dy = 40 }.Apply(p);
        Assert.True(r.Ok, r.Error);
        var tag = TagsOf(r.Project!).Single(t => t.Lag == "bond0");
        Assert.True(tag.Manual);
        Assert.Equal((-120.0, 40.0), (Math.Round(tag.Offset.X, 6), Math.Round(tag.Offset.Y, 6)));
        Assert.Equal("bond0", r.Project!.Find<DeviceNode>("srv")!.LagTags!.Single().Lag);
        Assert.Contains("\"lagTags\"", ProjectJson.Serialize(r.Project!));
        // far from the ring: a leader line points back at it
        Assert.NotNull(CableRenderer.Leader(tag));

        // moving the server moves the tag with it
        var srv = r.Project!.Find<DeviceNode>("srv")!;
        var moved = new MoveNode { Id = "srv", X = srv.X!.Value + 100, Y = srv.Y!.Value }.Apply(r.Project!).Project!;
        var after = TagsOf(moved).Single(t => t.Lag == "bond0");
        Assert.Equal((-120.0, 40.0), (Math.Round(after.Offset.X, 6), Math.Round(after.Offset.Y, 6)));
        Assert.Equal(Math.Round(tag.Center.X + 100, 6), Math.Round(after.Center.X, 6));
    }

    [Fact]
    public void Resetting_a_lacp_tag_places_it_automatically_again()
    {
        var p = new MoveLagTag { Node = "srv", Lag = "bond0", Dx = 5, Dy = 5 }.Apply(Bonded()).Project!;
        var back = new MoveLagTag { Node = "srv", Lag = "bond0" }.Apply(p).Project!;
        Assert.Null(back.Find<DeviceNode>("srv")!.LagTags);
        Assert.False(TagsOf(back).Single(t => t.Lag == "bond0").Manual);
        Assert.DoesNotContain("lagTags", ProjectJson.Serialize(back));
    }

    [Fact]
    public void Moving_a_lacp_tag_of_an_unknown_lag_fails()
    {
        Assert.False(new MoveLagTag { Node = "srv", Lag = "nope", Dx = 1, Dy = 1 }.Apply(Bonded()).Ok);
        Assert.False(new MoveLagTag { Node = "srv", Lag = "bond0", Dx = 1 }.Apply(Bonded()).Ok);
    }

    [Fact]
    public void Lacp_tags_are_draggable_only_in_the_editor()
    {
        var handle = CableRenderer.Handle("my/node", "Po 1");
        Assert.Equal(("my/node", "Po 1"), CableRenderer.ParseHandle(handle));
        Assert.Null(CableRenderer.ParseHandle("corner:3"));
        var layout = new LayoutCache().Build(Bonded(), new RenderOptions { Redacted = false, Editor = true });
        var sb = new System.Text.StringBuilder();
        CableRenderer.Bundles(layout.Ctx, layout.Cables)!.WriteTo(sb);
        Assert.Contains("data-handle=\"lag:srv/bond0\"", sb.ToString());
        Assert.DoesNotContain("data-handle", SvgExporter.Export(Bonded(), new ExportOptions { Redacted = false }));
    }
}
