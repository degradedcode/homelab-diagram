using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// Relabels and/or retypes a run of a device's ports in one undoable step (e.g. 24 RJ45 ports → SFP+ labelled x1…x24).
/// Port ids stay as they are, so cables stay plugged in.
/// </summary>
public static class PortBulk
{
    /// <summary>The label the port at <paramref name="index"/> (0-based, within the run) gets.</summary>
    public static string Label(string? prefix, int start, int index) => $"{prefix}{start + index}";

    /// <param name="node">Device (or internet node) the ports belong to.</param>
    /// <param name="ports">The ports to change, in the order they are numbered.</param>
    /// <param name="relabel">Number the ports: <paramref name="prefix"/> + <paramref name="start"/>, start + 1, …</param>
    /// <param name="type">New connector type for all of them; null keeps each port's own.</param>
    /// <returns>Null when nothing would change.</returns>
    public static Command? Edit(string node, IReadOnlyList<Port> ports, bool relabel, string? prefix, int start, PortType? type)
    {
        var cmds = new List<Command>();
        for (var i = 0; i < ports.Count; i++)
        {
            var before = ports[i];
            var after = before;
            if (relabel) after = after with { Label = Label(prefix, start, i) };
            if (type is { } t) after = after with { Type = t };
            if (after == before) continue;
            var json = ProjectJson.ToJsonObject(after);
            var props = new JsonObject();
            if (after.Label != before.Label) props["label"] = json["label"]?.DeepClone();
            if (after.Type != before.Type) props["type"] = json["type"]!.DeepClone();
            cmds.Add(new SetPort { Node = node, Port = before.Id, Props = props });
        }
        return cmds.Count == 0 ? null : new Batch { Commands = [.. cmds], Name = "Edit ports" };
    }
}
