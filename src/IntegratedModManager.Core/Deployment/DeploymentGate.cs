namespace IntegratedModManager.Core.Deployment;

/// <summary>What a change to a loader folder was started for, captured when it starts (OV-13).</summary>
/// <param name="Operation">What it does, for the message to a second request (for example "toggle" or "combination").</param>
/// <param name="RepositoryId">The repository it was started in.</param>
/// <param name="TargetRoot">The loader folder it writes.</param>
/// <param name="ModPath">The Mod it changes, when it changes one.</param>
/// <param name="Character">That Mod's character folder name, when it has one.</param>
public sealed record DeploymentContext(string Operation, string RepositoryId, string TargetRoot, string? ModPath = null, string? Character = null);

/// <summary>
/// One change at a time per loader folder, whoever starts it: the main window, the overlay or a global shortcut
/// (OV-13). A request while another change to the same folder runs is refused, not queued, so a repeated click or key
/// runs once and a late result never lands on a target chosen after it. The lease is released when disposed, also
/// after an error.
/// </summary>
public sealed class DeploymentGate
{
    private readonly object _sync = new();
    private readonly Dictionary<string, DeploymentContext> _held = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Takes <paramref name="context"/>'s loader folder, or returns null when a change to it is running.</summary>
    public DeploymentLease? TryEnter(DeploymentContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        string key = Key(context.TargetRoot);
        lock (_sync)
        {
            if (_held.ContainsKey(key)) return null;
            _held[key] = context;
        }
        return new DeploymentLease(this, key, context);
    }

    /// <summary>The change running in <paramref name="targetRoot"/>, if any.</summary>
    public DeploymentContext? Holder(string? targetRoot)
    {
        lock (_sync) return _held.TryGetValue(Key(targetRoot), out DeploymentContext? context) ? context : null;
    }

    /// <summary>Some change to a loader folder is running.</summary>
    public bool AnyHeld
    {
        get { lock (_sync) return _held.Count > 0; }
    }

    internal void Release(string key, DeploymentContext context)
    {
        lock (_sync)
        {
            // Only the lease that took it frees it: a disposed lease never frees a later change's.
            if (_held.TryGetValue(key, out DeploymentContext? current) && ReferenceEquals(current, context)) _held.Remove(key);
        }
    }

    // The same folder however it is written: case, a trailing separator, a relative path. A path that cannot be
    // resolved is its own key, trimmed; an empty one is the empty key, so requests without a target still exclude each
    // other.
    private static string Key(string? targetRoot)
    {
        if (string.IsNullOrWhiteSpace(targetRoot)) return string.Empty;
        string trimmed = targetRoot.Trim();
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return trimmed;
        }
    }
}

/// <summary>A loader folder taken by <see cref="DeploymentGate.TryEnter"/>; disposing it frees the folder once.</summary>
public sealed class DeploymentLease : IDisposable
{
    private readonly DeploymentGate _gate;
    private readonly string _key;
    private int _disposed;

    internal DeploymentLease(DeploymentGate gate, string key, DeploymentContext context)
    {
        _gate = gate;
        _key = key;
        Context = context;
    }

    /// <summary>What the change was started for.</summary>
    public DeploymentContext Context { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0) _gate.Release(_key, Context);
    }
}
