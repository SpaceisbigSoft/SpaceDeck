namespace SpaceDeck.Core.Storage;

/// <summary>
/// Problems with the user's own files (a settings file that couldn't be read, a save that failed) for the app's notice
/// bar. Each is shown until the user closes it or it is over, and a closed one doesn't come back while it lasts.
/// </summary>
public sealed class StorageNotices
{
    private readonly Lock _gate = new();
    private readonly List<(string Key, string Text)> _open = [];
    private readonly HashSet<string> _dismissed = new(StringComparer.Ordinal);

    /// <summary>The app's own: settings load before any service exists.</summary>
    public static StorageNotices Shared { get; } = new();

    /// <summary>Something to show appeared or went. Can come from any thread.</summary>
    public event Action? Changed;

    /// <summary>The text to show now (the oldest open problem); null when there is none.</summary>
    public string? Current
    {
        get
        {
            lock (_gate)
            {
                return _open.Count == 0 ? null : _open[0].Text;
            }
        }
    }

    /// <summary>Adds a problem. <paramref name="key"/> names its cause: one that is already shown or was closed is not repeated.</summary>
    public void Report(string key, string text)
    {
        lock (_gate)
        {
            if (_dismissed.Contains(key) || _open.Exists(n => n.Key == key))
            {
                return;
            }

            _open.Add((key, text));
        }

        Changed?.Invoke();
    }

    /// <summary>The problem is over (e.g. a save worked again): it goes away, and is shown again if it comes back.</summary>
    public void Clear(string key)
    {
        bool removed;
        lock (_gate)
        {
            _dismissed.Remove(key);
            removed = _open.RemoveAll(n => n.Key == key) > 0;
        }

        if (removed)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>The user closed the notice shown.</summary>
    public void Dismiss()
    {
        lock (_gate)
        {
            if (_open.Count == 0)
            {
                return;
            }

            _dismissed.Add(_open[0].Key);
            _open.RemoveAt(0);
        }

        Changed?.Invoke();
    }

    /// <summary>Saves <paramref name="file"/> and keeps its "couldn't save" notice in step. Never throws for IO problems. True if it was saved.</summary>
    public bool Save(SafeJsonFile file, string text)
    {
        ArgumentNullException.ThrowIfNull(file);
        var name = Path.GetFileName(file.FilePath);
        try
        {
            var saved = file.Save(text); // refused: Load already said so
            Clear("save " + name);
            return saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report("save " + name, $"Couldn't save {name}: {ex.Message} Your changes last until you close SpaceDeck.");
            return false;
        }
    }
}
