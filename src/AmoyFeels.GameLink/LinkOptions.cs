namespace AmoyFeels.GameLink;

/// <summary>
/// Configuration for <see cref="LinkServer"/>.
///
/// Enabled policy (the game's build flavour decides, via the package's own build):
/// DEBUG builds default to <c>Enabled = true</c>, Release builds default to
/// <c>false</c> — a shipped binary does not expose a control port unless the game
/// opts in explicitly. Games can flip either way with their own env/config logic
/// (the demo uses <c>AMOY_GAMELINK=0/1</c>).
/// </summary>
public sealed class LinkOptions
{
    /// <summary>Build-flavour default: true in DEBUG, false in Release (see summary).</summary>
    public static bool BuildDefaultEnabled
#if DEBUG
        => true;
#else
        => false;
#endif

    /// <summary>Serve the link at all. False = construct-and-Start is a no-op.</summary>
    public bool Enabled { get; set; } = BuildDefaultEnabled;

    /// <summary>Game name shown in discovery and /hello.</summary>
    public string Name { get; set; } = "game";

    /// <summary>Game version reported in discovery and /hello.</summary>
    public string Version { get; set; } = "0.0.0";

    /// <summary>
    /// Session token required as <c>X-GameLink-Token</c> on every endpoint except
    /// /hello. Null = generate a fresh random hex token at construction.
    /// </summary>
    public string? Token { get; set; }

    /// <summary>
    /// Discovery directory override (tests use an isolated temp dir). Null =
    /// <c>~/.amoyfeels/gamelinks</c>. One JSON file per live link:
    /// <c>&lt;name&gt;-&lt;pid&gt;.json</c>, removed on dispose.
    /// </summary>
    public string? Directory { get; set; }

    /// <summary>
    /// Optional main-thread marshaller for console commands: the link posts
    /// handlers through this and waits (see <see cref="LinkServer.CommandTimeout"/>).
    /// Null = handlers run inline on the link's HTTP thread (fine for thread-safe
    /// verbs). Games whose verbs touch renderer/scene state should supply one and
    /// drain the queue from their frame loop.
    /// </summary>
    public Action<Action>? Marshal { get; set; }
}
