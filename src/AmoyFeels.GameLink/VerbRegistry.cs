namespace AmoyFeels.GameLink;

/// <summary>
/// The game's console verbs, addressable from the in-game console, the link's
/// <c>POST /console</c> and agents alike. Registration order is preserved (the
/// built-in <c>help</c> verb lists them that way). Registration is expected at
/// startup; execution is lock-guarded so the HTTP thread can call in.
/// </summary>
public sealed class VerbRegistry
{
    private readonly object _gate = new();
    private readonly List<Verb> _verbs = new();

    /// <summary>Registers the built-in "help" verb (lists name + usage of every verb).</summary>
    public VerbRegistry()
    {
        Register("help", "help", "List the available verbs", _ => HelpText());
    }

    /// <summary>Adds a verb. Throws on a duplicate name (deterministic, catches wiring bugs).</summary>
    public void Register(string name, string usage, string help, Func<string, string> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            foreach (var v in _verbs)
            {
                if (string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"verb '{name}' is already registered");
            }
            _verbs.Add(new Verb(name, usage, help, handler));
        }
    }

    /// <summary>
    /// Runs a full command line ("volume sfx 0.5"). True when the verb existed.
    /// Unknown verbs and empty input return false with an explanatory line.
    /// </summary>
    public bool TryExecute(string command, out string output)
    {
        command = (command ?? string.Empty).Trim();
        if (command.Length == 0)
        {
            output = "empty command (try 'help')";
            return false;
        }

        var sp = command.IndexOfAny(new[] { ' ', '\t' });
        var name = sp < 0 ? command : command[..sp];
        var args = sp < 0 ? string.Empty : command[(sp + 1)..].Trim();

        Verb? verb = null;
        lock (_gate)
        {
            foreach (var v in _verbs)
            {
                if (string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    verb = v;
                    break;
                }
            }
        }

        if (verb is null)
        {
            output = $"unknown verb '{name}' (try 'help')";
            return false;
        }

        output = verb.Handler(args);
        return true;
    }

    /// <summary>Runs a command line and returns its output (status discarded).</summary>
    public string Execute(string command) => TryExecute(command, out var o) ? o : o;

    /// <summary>All registered verbs, in registration order.</summary>
    public IReadOnlyList<Verb> List()
    {
        lock (_gate)
            return _verbs.ToArray();
    }

    private string HelpText()
    {
        lock (_gate)
        {
            var lines = new List<string>(_verbs.Count + 1) { "verbs:" };
            foreach (var v in _verbs)
                lines.Add($"  {v.Usage} — {v.Help}");
            return string.Join('\n', lines);
        }
    }
}
