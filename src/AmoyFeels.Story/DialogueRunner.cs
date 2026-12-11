namespace AmoyFeels;

/// <summary>
/// Drives one dialogue playthrough: which node is showing, how much of its text the
/// typewriter has revealed, and where the player can go next.
///
/// Usage loop each frame: <c>runner.Update(dt)</c>, render <see cref="VisibleText"/>,
/// show <see cref="CurrentChoices"/> once <see cref="IsFullyRevealed"/>, and feed
/// player input into <see cref="Advance"/> / <see cref="Select"/>. Pure logic — no
/// rendering, no timers of its own, fully deterministic for a given dt sequence.
/// </summary>
public sealed class DialogueRunner
{
    private readonly DialogueGraph _graph;
    private DialogueNode? _current;
    private float _revealedChars;
    private bool _finished;

    /// <summary>Typewriter speed in characters per second (default 40).</summary>
    public float CharactersPerSecond { get; set; } = 40f;

    public DialogueRunner(DialogueGraph graph)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
    }

    /// <summary>Begins at <paramref name="nodeId"/>, or the graph's <see cref="DialogueGraph.StartNodeId"/> when null.</summary>
    /// <exception cref="InvalidOperationException">No node id is available, or the id is not in the graph.</exception>
    public void Start(string? nodeId = null)
    {
        var id = nodeId ?? _graph.StartNodeId;
        if (string.IsNullOrEmpty(id))
            throw new InvalidOperationException("No start node: pass a node id or set DialogueGraph.StartNodeId.");
        if (!_graph.TryGet(id, out var node))
            throw new InvalidOperationException($"Dialogue node '{id}' is not in the graph.");

        _current = node;
        _revealedChars = 0;
        _finished = false;
    }

    /// <summary>Advances the typewriter reveal by <paramref name="dt"/> seconds.</summary>
    public void Update(float dt)
    {
        if (_current is null || dt <= 0 || IsFullyRevealed)
            return;

        _revealedChars = Math.Min(_current.Text.Length, _revealedChars + dt * CharactersPerSecond);
    }

    /// <summary>The active dialogue node, or null before Start / after Finish.</summary>
    public DialogueNode? CurrentNode => _finished ? null : _current;

    /// <summary>The active node's id, or null before Start / after Finish.</summary>
    public string? CurrentNodeId => _finished ? null : _current?.Id;

    /// <summary>The active node's speaker name, or empty before Start / after Finish.</summary>
    public string Speaker => _finished || _current is null ? string.Empty : _current.Speaker;

    /// <summary>The substring of the current text revealed so far (empty before Start or after the end).</summary>
    public string VisibleText =>
        _finished || _current is null ? string.Empty : _current.Text[..(int)_revealedChars];

    /// <summary>0..1 typewriter progress on the current node's text.</summary>
    public float RevealProgress01 =>
        _current is null || _current.Text.Length == 0 ? 1f : _revealedChars / _current.Text.Length;

    public bool IsFullyRevealed =>
        _current is not null && _revealedChars >= _current.Text.Length;

    /// <summary>Skips the typewriter: the whole text becomes visible at once.</summary>
    public void CompleteReveal()
    {
        if (_current is not null)
            _revealedChars = _current.Text.Length;
    }

    /// <summary>
    /// Player pressed "advance". While the reveal is running this completes it and
    /// returns false. Once revealed: with no choices it jumps to <see cref="DialogueNode.NextNodeId"/>
    /// (returns true; the dialogue finishes when there is none); with choices it does
    /// nothing and returns false — the player must <see cref="Select"/>.
    /// </summary>
    public bool Advance()
    {
        if (_current is null || _finished)
            return false;

        if (!IsFullyRevealed)
        {
            CompleteReveal();
            return false;
        }

        if (_current.Choices.Length > 0)
            return false;

        if (_current.NextNodeId is not null)
        {
            Start(_current.NextNodeId);
            return true;
        }

        _finished = true;
        return true;
    }

    /// <summary>
    /// The current node's choices — empty until the text is fully revealed (choices
    /// appear after the typewriter finishes, like a visual novel), and empty on
    /// linear nodes.
    /// </summary>
    public Choice[] CurrentChoices =>
        !_finished && _current is not null && IsFullyRevealed ? _current.Choices : [];

    /// <summary>Jumps to the chosen option's node. False when not revealed, or the index is invalid.</summary>
    public bool Select(int choiceIndex)
    {
        if (_current is null || _finished || !IsFullyRevealed)
            return false;
        if (choiceIndex < 0 || choiceIndex >= _current.Choices.Length)
            return false;

        var next = _current.Choices[choiceIndex].NextNodeId;
        if (next is not null)
        {
            Start(next);
            return true;
        }

        _finished = true;
        return true;
    }

    /// <summary>True once the dialogue has run off its last node.</summary>
    public bool IsFinished => _finished;
}
