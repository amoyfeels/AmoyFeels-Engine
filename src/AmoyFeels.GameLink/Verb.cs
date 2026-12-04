namespace AmoyFeels.GameLink;

/// <summary>
/// One console verb exposed over the link: the name the user types, its usage
/// string and the handler. The handler receives the raw argument text after the
/// verb name and returns the output line (the same text the in-game console
/// prints) — one source of truth for console, HTTP and agent callers.
/// </summary>
public sealed class Verb
{
    public Verb(string name, string usage, string help, Func<string, string> handler)
    {
        Name = name;
        Usage = usage;
        Help = help;
        Handler = handler;
    }

    /// <summary>The typed verb, e.g. "volume".</summary>
    public string Name { get; }

    /// <summary>Usage line, e.g. "volume &lt;master|music|sfx|ui&gt; &lt;0..1&gt;".</summary>
    public string Usage { get; }

    /// <summary>One-line description for help listings.</summary>
    public string Help { get; }

    /// <summary>Runs the verb with the raw argument text; returns the output line.</summary>
    public Func<string, string> Handler { get; }
}
