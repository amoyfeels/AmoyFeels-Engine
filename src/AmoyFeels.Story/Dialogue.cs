namespace AmoyFeels.Story;

/// <summary>A player-selectable option on a dialogue node.</summary>
public struct Choice
{
    /// <summary>Label shown to the player.</summary>
    public string Text;

    /// <summary>Node to jump to when selected. Null ends the dialogue.</summary>
    public string? NextNodeId;

    public Choice(string text, string? nextNodeId)
    {
        Text = text;
        NextNodeId = nextNodeId;
    }
}

/// <summary>
/// One node in a dialogue graph: speaker, body text, and either a linear
/// <see cref="NextNodeId"/> or a set of <see cref="Choices"/> (choices win when both
/// are set). A null <see cref="NextNodeId"/> with no choices ends the dialogue.
/// </summary>
public sealed class DialogueNode
{
    public string Id { get; }
    public string Speaker { get; set; }
    public string Text { get; set; }
    public Choice[] Choices { get; set; }
    public string? NextNodeId { get; set; }

    public DialogueNode(string id, string text, string speaker = "", Choice[]? choices = null, string? nextNodeId = null)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        Text = text ?? throw new ArgumentNullException(nameof(text));
        Speaker = speaker;
        Choices = choices ?? [];
        NextNodeId = nextNodeId;
    }
}

/// <summary>
/// A named collection of dialogue nodes. Pure data — no rendering, no I/O, AOT-safe.
/// </summary>
public sealed class DialogueGraph
{
    private readonly Dictionary<string, DialogueNode> _nodes = new();

    /// <summary>Node that <see cref="DialogueRunner.Start()"/> uses when no id is given. Empty = unset.</summary>
    public string StartNodeId { get; set; } = string.Empty;

    public void Add(DialogueNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!_nodes.TryAdd(node.Id, node))
            throw new ArgumentException($"A dialogue node with id '{node.Id}' already exists.", nameof(node));
    }

    /// <summary>Throws <see cref="KeyNotFoundException"/> when the id is unknown.</summary>
    public DialogueNode Get(string id) => _nodes[id];

    public bool TryGet(string id, out DialogueNode node) => _nodes.TryGetValue(id, out node!);
}
