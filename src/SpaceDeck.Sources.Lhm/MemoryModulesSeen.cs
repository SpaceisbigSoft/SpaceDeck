using System.Globalization;

namespace SpaceDeck.Sources.Lhm;

/// <summary>
/// Remembers over restarts how many memory modules had a temperature. After some starts they are gone without an error (the
/// memory bus is stuck until the PC restarts), and only an earlier start can tell that from modules without a sensor.
/// </summary>
/// <param name="path">The file it is kept in; null remembers it for this source only.</param>
internal sealed class MemoryModulesSeen(string? path)
{
    private int? _count;

    public int Count => _count ??= Load();

    public void Set(int count)
    {
        if (count == Count)
        {
            return;
        }

        _count = count;
        try
        {
            if (path is not null)
            {
                File.WriteAllText(path, count.ToString(CultureInfo.InvariantCulture));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only costs the hint after the next start.
        }
    }

    private int Load()
    {
        try
        {
            return path is not null && File.Exists(path) && int.TryParse(File.ReadAllText(path), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
                ? Math.Min(count, 64)
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
