using AmoyFeels.Story;

namespace AmoyFeels.Spike.StoryWasm;

// ── DTOs crossing the C# ⇄ TS boundary (Bootsharp maps these to plain JS objects) ──

public sealed class LinkInfo
{
    public string Label { get; set; } = "";
    public string Target { get; set; } = "";
    public bool IsChoice { get; set; }
}

public sealed class NodeInfo
{
    public string Id { get; set; } = "";
    public string Speaker { get; set; } = "";
    public string Text { get; set; } = "";
    public LinkInfo[] Links { get; set; } = [];
}

public sealed class ParseResult
{
    public bool Ok { get; set; }
    public string[] Errors { get; set; } = [];
    public NodeInfo[] Nodes { get; set; } = [];
    public string StartNode { get; set; } = "";
}

public sealed class PlayResult
{
    public bool Ok { get; set; }
    public string[] Errors { get; set; } = [];
    public string VisibleText { get; set; } = "";
    public bool FullyRevealed { get; set; }
    public bool Finished { get; set; }
}

/// <summary>
/// SPIKE: a tiny line-based dialogue DSL parsed into the REAL engine types
/// (AmoyFeels.Story.DialogueGraph / DialogueRunner), then exported to JS via Bootsharp.
///
/// DSL (one node per block):
///   !start &lt;id&gt;                 optional start override (default: first node)
///   @&lt;id&gt;                        node header
///   Speaker: text                body (any line without -&gt;; "Speaker:" optional)
///   -&gt; target                    linear next
///   -&gt; target "Label"            player choice
/// </summary>
public sealed class StoryApi
{
    /// <summary>Parses a dialogue script into nodes/links; errors are strings, never exceptions.</summary>
    public ParseResult Parse(string script)
    {
        var result = new ParseResult();
        var errors = new List<string>();
        var order = new List<string>();
        var nodes = new Dictionary<string, (string Speaker, string Text, List<LinkInfo> Links)>();
        string? startOverride = null;
        string? current = null;

        var lines = (script ?? "").Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("//"))
                continue;
            int ln = i + 1;

            if (line.StartsWith("!start "))
            {
                startOverride = line[7..].Trim();
                continue;
            }
            if (line.StartsWith("@"))
            {
                current = line[1..].Trim();
                if (current.Length == 0) { errors.Add($"line {ln}: empty node id"); current = null; continue; }
                if (!nodes.TryAdd(current, ("", "", [])))
                    errors.Add($"line {ln}: duplicate node id '{current}'");
                else
                    order.Add(current);
                continue;
            }
            if (line.StartsWith("->"))
            {
                if (current is null) { errors.Add($"line {ln}: transition outside a node"); continue; }
                var rest = line[2..].Trim();
                string target, label = "";
                int sp = rest.IndexOf(' ');
                if (sp < 0) { target = rest; }
                else
                {
                    target = rest[..sp].Trim();
                    label = rest[(sp + 1)..].Trim().Trim('"');
                }
                if (target.Length == 0) { errors.Add($"line {ln}: transition with no target"); continue; }
                bool isChoice = label.Length > 0;
                nodes[current].Links.Add(new LinkInfo { Target = target, Label = label, IsChoice = isChoice });
                continue;
            }
            // body line: optional "Speaker: text"
            if (current is null) { errors.Add($"line {ln}: body outside a node"); continue; }
            var n = nodes[current];
            string speaker = n.Speaker, text = n.Text;
            int colon = line.IndexOf(':');
            if (text.Length == 0 && colon > 0 && colon < 24)
            {
                speaker = line[..colon].Trim();
                text = line[(colon + 1)..].Trim();
            }
            else
            {
                text = text.Length == 0 ? line : text + " " + line;
            }
            nodes[current] = (speaker, text, n.Links);
        }

        if (order.Count == 0)
            errors.Add("no nodes found");

        // reference check (after the full pass so forward refs resolve)
        foreach (var (id, (_, _, links)) in nodes)
        {
            foreach (var link in links)
                if (!nodes.ContainsKey(link.Target))
                    errors.Add($"node '{id}': link target '{link.Target}' does not exist");
            bool hasLinear = links.Exists(l => !l.IsChoice);
            bool hasChoice = links.Exists(l => l.IsChoice);
            if (hasLinear && hasChoice)
                errors.Add($"node '{id}': mixes linear '->' with choices — choices win at runtime, fix the script");
        }

        string start = startOverride ?? (order.Count > 0 ? order[0] : "");
        if (start.Length > 0 && !nodes.ContainsKey(start))
            errors.Add($"start node '{start}' does not exist");

        result.Nodes = order.Select(id =>
        {
            var (speaker, text, links) = nodes[id];
            return new NodeInfo { Id = id, Speaker = speaker, Text = text, Links = links.ToArray() };
        }).ToArray();
        result.Errors = errors.ToArray();
        result.Ok = errors.Count == 0;
        result.StartNode = start;
        return result;
    }

    /// <summary>Cheap lint: the same parse, only the verdict and errors.</summary>
    public ParseResult Validate(string script) => Parse(script);

    /// <summary>
    /// Proves the REAL DialogueRunner works in WASM: builds the graph, starts it,
    /// ticks the typewriter by 0.5s and reports the visible text.
    /// </summary>
    public PlayResult PlaySmoke(string script)
    {
        var parsed = Parse(script);
        if (!parsed.Ok)
            return new PlayResult { Ok = false, Errors = parsed.Errors };

        var graph = new DialogueGraph { StartNodeId = parsed.StartNode };
        foreach (var n in parsed.Nodes)
        {
            var choices = n.Links.Where(l => l.IsChoice)
                .Select(l => new Choice(l.Label, l.Target)).ToArray();
            string? next = n.Links.FirstOrDefault(l => !l.IsChoice)?.Target;
            graph.Add(new DialogueNode(n.Id, n.Text, n.Speaker, choices, next));
        }

        var runner = new DialogueRunner(graph);
        runner.Start();
        runner.Update(0.5f);
        return new PlayResult
        {
            Ok = true,
            VisibleText = runner.VisibleText,
            FullyRevealed = runner.IsFullyRevealed,
            Finished = runner.IsFinished
        };
    }
}
