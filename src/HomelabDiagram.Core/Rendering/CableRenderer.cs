using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Rendering;

/// <summary>
/// Cables: width = link speed; trunks (tagged VLANs) are light with a dark core; access links use the VLAN colour.
/// Solid = physical, dotted = logical / over the internet, dashed grey = console.
/// </summary>
public static class CableRenderer
{
    public sealed record Look(bool Trunk, string Color, double Width);

    public static Look LookOf(RenderContext ctx, Cable c)
    {
        var t = ctx.Theme;
        var pa = PortOf(ctx.Project, c.A);
        var pb = PortOf(ctx.Project, c.B);
        var trunk = (pa?.Tagged.Count ?? 0) > 0 || (pb?.Tagged.Count ?? 0) > 0;
        var vlan = pa?.Untagged ?? pb?.Untagged;
        var color = trunk ? t.Trunk : vlan is not null ? ctx.VlanColor(vlan) : t.Unknown;
        return new Look(trunk, color, trunk ? t.TrunkWidth(c.Speed) : t.SpeedWidth(c.Speed));
    }

    /// <summary>A LAG bundle's ring and its "LACP" tag. <see cref="Center"/> is the middle of the tag.</summary>
    public sealed record BundleTag(string Node, string Lag, bool Above, double Cx, double Cy, double Rx, Pt Center, double W, bool Manual)
    {
        public string Text => $"LACP · {Lag}";
        public Pt Offset => new(Center.X - Cx, Center.Y - Cy);
        internal Box Box => new(Center.X - W / 2, Center.Y - 10, Center.X + W / 2, Center.Y + 10);
    }

    /// <summary>
    /// LAG bundles: where two or more cables of one link aggregation group (ports of a device sharing <see cref="Port.Lag"/>)
    /// leave the card, a ring is drawn around them with an "LACP" tag. The tag sits where the device's
    /// <see cref="DeviceNode.LagTags"/> put it, else on the first nearby spot that covers no cable and no other tag.
    /// </summary>
    public static List<BundleTag> Tags(RenderContext ctx, IEnumerable<RoutedCable> cables)
    {
        var d = new Draw(ctx);
        var all = cables.ToList();
        var groups = new Dictionary<(string Node, string Lag, bool Above), List<(Pt Point, double Width)>>();
        foreach (var rc in all)
        {
            if (rc.Cable.Style != CableStyle.Physical) continue;
            var width = LookOf(ctx, rc.Cable).Width;
            foreach (var (end, r) in new[] { (rc.A, rc.Cable.A), (rc.B, rc.Cable.B) })
            {
                if (PortOf(ctx.Project, r)?.Lag is not { Length: > 0 } lag) continue;
                // a point on the cable just outside the card: close to a port row, beyond the speed tags elsewhere
                var off = end.OnRow ? 10 : 34;
                var p = new Pt(end.Point.X, end.Point.Y + (end.FromAbove ? -off : off));
                var key = (r.Node, lag, end.FromAbove);
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
                list.Add((p, width));
            }
        }
        var rings = groups.Where(g => g.Value.Count >= 2).Select(g =>
        {
            var ((node, lag, above), ends) = (g.Key, g.Value);
            var x0 = ends.Min(e => e.Point.X - e.Width / 2);
            var x1 = ends.Max(e => e.Point.X + e.Width / 2);
            var hand = (ctx.Project.Find(node) as DeviceNode)?.LagTags?.Find(t => t.Lag == lag);
            return (Node: node, Lag: lag, Above: above, Cx: (x0 + x1) / 2, Cy: ends.Average(e => e.Point.Y), Rx: (x1 - x0) / 2 + 7,
                    W: d.Width($"LACP · {lag}", 11, 500, true) + 12, Hand: hand);
        }).ToList();
        // hand-placed tags first, so the automatic ones keep clear of them too
        var tags = rings.Where(r => r.Hand is not null)
            .Select(r => new BundleTag(r.Node, r.Lag, r.Above, r.Cx, r.Cy, r.Rx, new Pt(r.Cx + r.Hand!.Dx, r.Cy + r.Hand.Dy), r.W, true))
            .ToList();
        // what an automatic tag must not cover: every cable (with its width) and the tags already placed
        var lines = all.Select(rc => (rc.Points, LookOf(ctx, rc.Cable).Width)).ToList();
        var placed = tags.Select(t => t.Box).ToList();
        foreach (var r in rings.Where(r => r.Hand is null))
        {
            var (_, _, _, box) = TagSpot(r.W, r.Cx, r.Cy, r.Rx, r.Above, lines, placed);
            placed.Add(box);
            tags.Add(new BundleTag(r.Node, r.Lag, r.Above, r.Cx, r.Cy, r.Rx, new Pt((box.X0 + box.X1) / 2, (box.Y0 + box.Y1) / 2 - 1), r.W, false));
        }
        return tags;
    }

    /// <summary>The rings and "LACP" tags of <see cref="Tags"/> (drawn over the nodes, after the cable labels).</summary>
    public static SvgEl? Bundles(RenderContext ctx, IEnumerable<RoutedCable> cables)
    {
        var tags = Tags(ctx, cables);
        if (tags.Count == 0) return null;
        var d = new Draw(ctx);
        var t = ctx.Theme;
        var g = d.Group("lag-bundles");
        foreach (var b in tags)
        {
            g.Add(new SvgEl("ellipse").A("cx", Draw.F(b.Cx)).A("cy", Draw.F(b.Cy)).A("rx", Draw.F(b.Rx)).A("ry", 6)
                .A("fill", "none").A("stroke", t.Trunk).A("stroke-width", 1.6));
            if (b.Manual && Leader(b) is var (from, to))
                g.Add(d.Line([from, to], t.Trunk, 1, op: 0.7));
            var label = d.Label(b.Center.X, b.Center.Y + 4, b.Text, t.Trunk, 11, "middle", true);
            if (ctx.Options.Editor)
                label = d.Group("lag-tag").A("data-handle", Handle(b.Node, b.Lag)).Add(label);
            g.Add(label);
        }
        return g;
    }

    /// <summary>The handle id of a tag on the canvas; <see cref="ParseHandle"/> reads it back.</summary>
    public static string Handle(string node, string lag) => $"lag:{Uri.EscapeDataString(node)}/{Uri.EscapeDataString(lag)}";

    public static (string Node, string Lag)? ParseHandle(string handle)
    {
        if (!handle.StartsWith("lag:")) return null;
        var parts = handle[4..].Split('/');
        return parts.Length == 2 ? (Uri.UnescapeDataString(parts[0]), Uri.UnescapeDataString(parts[1])) : null;
    }

    /// <summary>A line from the ring to a tag that was dragged away from it; null while the tag still touches the ring.</summary>
    internal static (Pt From, Pt To)? Leader(BundleTag b)
    {
        var (dx, dy) = (b.Center.X - b.Cx, b.Center.Y - b.Cy);
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1) return null;
        var (ux, uy) = (dx / len, dy / len);
        var ring = 1 / Math.Sqrt(ux * ux / (b.Rx * b.Rx) + uy * uy / 36);                       // centre → ellipse edge
        var tag = Math.Min(ux == 0 ? double.MaxValue : b.W / 2 / Math.Abs(ux), uy == 0 ? double.MaxValue : 10 / Math.Abs(uy)); // tag centre → box edge
        if (len - tag - ring < 8) return null;
        return (new Pt(b.Cx + ux * ring, b.Cy + uy * ring), new Pt(b.Center.X - ux * tag, b.Center.Y - uy * tag));
    }

    internal readonly record struct Box(double X0, double Y0, double X1, double Y1)
    {
        public bool Overlaps(Box o) => X0 < o.X1 && o.X0 < X1 && Y0 < o.Y1 && o.Y0 < Y1;

        /// <summary>Whether the segment a–b, drawn <paramref name="pad"/> thick on each side, touches the box.</summary>
        public bool Hits(Pt a, Pt b, double pad)
        {
            var e = new Box(X0 - pad, Y0 - pad, X1 + pad, Y1 + pad);
            // clip the segment against the box (Liang–Barsky)
            double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y;
            foreach (var (p, q) in new[] { (-dx, a.X - e.X0), (dx, e.X1 - a.X), (-dy, a.Y - e.Y0), (dy, e.Y1 - a.Y) })
            {
                if (p == 0) { if (q < 0) return false; continue; }
                var r = q / p;
                if (p < 0) { if (r > t1) return false; t0 = Math.Max(t0, r); }
                else { if (r < t0) return false; t1 = Math.Min(t1, r); }
            }
            return true;
        }
    }

    /// <summary>
    /// Where a bundle's tag goes: right of the ring, else left of it, else away from the card, else further out to the
    /// right; the first spot that covers no cable and no other tag wins.
    /// </summary>
    internal static (double X, double Y, string Anchor, Box Box) TagSpot(double w, double cx, double cy, double rx, bool above,
        List<(IReadOnlyList<Pt> Points, double Width)> lines, List<Box> placed)
    {
        const double h = 20, gap = 6;
        var outward = above ? cy - 6 - gap - h : cy + 6 + gap; // top of a tag just beyond the ring, away from the card
        var spots = new List<(double X, double Y, string Anchor, Box Box)>
        {
            (cx + rx + gap, cy + 4, "start", new Box(cx + rx + gap, cy - 9, cx + rx + gap + w, cy + 11)),
            (cx - rx - gap, cy + 4, "end", new Box(cx - rx - gap - w, cy - 9, cx - rx - gap, cy + 11)),
            (cx, outward + 13, "middle", new Box(cx - w / 2, outward, cx + w / 2, outward + h)),
        };
        for (var i = 1; i <= 12; i++)
        {
            var x = cx + rx + gap + i * 24;
            spots.Add((x, cy + 4, "start", new Box(x, cy - 9, x + w, cy + 11)));
        }
        foreach (var s in spots)
            if (!placed.Any(s.Box.Overlaps) && !lines.Any(l => Crosses(s.Box, l.Points, l.Width / 2 + 2)))
                return s;
        return spots[0];
    }

    private static bool Crosses(Box b, IReadOnlyList<Pt> pts, double pad)
    {
        for (var i = 1; i < pts.Count; i++)
            if (b.Hits(pts[i - 1], pts[i], pad)) return true;
        return false;
    }

    private static Port? PortOf(Project p, PortRef r) => p.Find(r.Node) switch
    {
        DeviceNode d => d.Ports.Find(x => x.Id == r.Port),
        InternetNode i => i.Ports.Find(x => x.Id == r.Port),
        _ => null,
    };

    /// <summary>The cable itself (drawn under the nodes).</summary>
    public static SvgEl Render(RenderContext ctx, RoutedCable rc)
    {
        var d = new Draw(ctx);
        var t = ctx.Theme;
        var c = rc.Cable;
        var look = LookOf(ctx, c);
        var g = d.Group("cable").A("data-cable", c.Id);
        var pts = rc.Points;
        switch (c.Style)
        {
            case CableStyle.Console:
                g.Add(d.Line(pts, t.Muted, 2, "5 5", cap: "butt"));
                break;
            case CableStyle.Logical:
                g.Add(d.Line(pts, look.Trunk ? t.Faint : look.Color, 1.8, "2 5", r: 0));
                break;
            default:
                g.Add(d.Line(pts, t.Background, look.Width + 6, cap: "butt"));   // knock-out where cables cross
                g.Add(look.Trunk ? d.Trunk(pts, look.Width) : d.Line(pts, look.Color, look.Width));
                break;
        }
        if (ctx.Options.Editor)
            g.Add(d.Line(pts, "transparent", Math.Max(14, look.Width + 8)).A("class", "cable-hit"));
        return g;
    }

    /// <summary>Speed tags where a cable enters a device card, and the cable's own label (drawn over the nodes).</summary>
    public static SvgEl? Labels(RenderContext ctx, RoutedCable rc)
    {
        var d = new Draw(ctx);
        var c = rc.Cable;
        var look = LookOf(ctx, c);
        var g = d.Group("cable-labels");
        var any = false;
        if (c.Style == CableStyle.Physical)
            foreach (var end in new[] { rc.A, rc.B })
            {
                if (end.OnRow || ctx.Project.Find(end.NodeId) is not DeviceNode) continue;
                var y = end.FromAbove ? end.Point.Y - 9 : end.Point.Y + 20;
                g.Add(d.Label(end.Point.X + look.Width / 2 + 5, y, c.Speed, look.Trunk ? ctx.Theme.Trunk : look.Color, 11, "start", true));
                any = true;
            }
        if (!string.IsNullOrWhiteSpace(c.Label) && rc.Points.Count >= 2)
        {
            var best = 0;
            var bestLen = -1.0;
            for (var i = 0; i < rc.Points.Count - 1; i++)
            {
                var len = Math.Abs(rc.Points[i + 1].X - rc.Points[i].X) + Math.Abs(rc.Points[i + 1].Y - rc.Points[i].Y);
                if (len > bestLen) (best, bestLen) = (i, len);
            }
            var (p0, p1) = (rc.Points[best], rc.Points[best + 1]);
            var vertical = Math.Abs(p0.X - p1.X) < 0.5;
            var mx = (p0.X + p1.X) / 2;
            var my = (p0.Y + p1.Y) / 2;
            g.Add(vertical ? d.Label(mx + look.Width / 2 + 6, my + 4, c.Label!, look.Trunk ? ctx.Theme.Trunk : ctx.Theme.Muted, 11.5, "start")
                           : d.Label(mx, my + 4, c.Label!, ctx.Theme.Muted, 11.5));
            any = true;
        }
        return any ? g : null;
    }
}
