namespace SpaceDeck.Core.Screens;

/// <summary>
/// Whether each picture or GIF file animates, as its last decode found (false when it couldn't be decoded), by path.
/// An answer holds while the file's time stamp and length are the ones it was decoded at. Kept apart from the decoded
/// pictures themselves, so the answer outlives a picture dropped from a small cache: a missing, broken or one-frame GIF
/// isn't taken for an animation again. At most <see cref="Capacity"/> files (then it starts over). Thread-safe.
/// </summary>
public sealed class AnimatedFiles
{
    public const int Capacity = 256;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Fact> _facts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Notes what decoding <paramref name="path"/> (at <paramref name="stamp"/> and <paramref name="length"/>) found.</summary>
    public void Remember(string path, DateTime stamp, long length, bool animated)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        lock (_gate)
        {
            if (_facts.Count >= Capacity && !_facts.ContainsKey(path))
            {
                _facts.Clear(); // a slideshow of a big folder: the files shown now are decoded again anyway
            }

            _facts[path] = new Fact(stamp, length, animated);
        }
    }

    /// <summary>What the last decode of <paramref name="path"/> found, or null when it wasn't decoded at this stamp and length.</summary>
    public bool? Recall(string path, DateTime stamp, long length)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        lock (_gate)
        {
            return _facts.TryGetValue(path, out var fact) && fact.Stamp == stamp && fact.Length == length ? fact.Animated : null;
        }
    }

    private readonly record struct Fact(DateTime Stamp, long Length, bool Animated);
}
