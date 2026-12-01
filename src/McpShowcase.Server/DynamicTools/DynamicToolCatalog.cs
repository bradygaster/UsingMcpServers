namespace McpShowcase.Server.DynamicTools;

/// <summary>
/// The single source of truth for which beta tools are on. It is server-wide: one client turning the
/// beta tools on turns them on for every client.
/// </summary>
public sealed class DynamicToolCatalog(bool betaEnabled)
{
    /// <summary>Tools that exist only while the beta tools are enabled.</summary>
    public static readonly IReadOnlyList<string> BetaToolNames = ["beta_word_count", "beta_reverse_text"];

    private volatile bool _betaEnabled = betaEnabled;

    public bool BetaEnabled => _betaEnabled;

    /// <summary>Raised after the beta tools are turned on or off.</summary>
    public event Action<bool>? Changed;

    public static bool IsBetaTool(string name) => BetaToolNames.Contains(name, StringComparer.Ordinal);

    /// <summary>Sets the state and returns whether it changed. Changes raise <see cref="Changed"/>.</summary>
    public bool SetBetaEnabled(bool enabled)
    {
        lock (this)
        {
            if (_betaEnabled == enabled)
            {
                return false;
            }

            _betaEnabled = enabled;
        }

        Changed?.Invoke(enabled);
        return true;
    }
}
