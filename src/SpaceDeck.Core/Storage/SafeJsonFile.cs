using System.Globalization;
using System.Text;

namespace SpaceDeck.Core.Storage;

/// <summary>What <see cref="SafeJsonFile.Load"/> found.</summary>
public enum StoredFileState
{
    /// <summary>There is no file (first run), and no copy either.</summary>
    Missing,

    /// <summary>Read normally.</summary>
    Loaded,

    /// <summary>The file was damaged or gone; the last good copy was used and put back.</summary>
    Recovered,

    /// <summary>The file couldn't be understood and there is no good copy: the caller starts with defaults.</summary>
    Damaged,

    /// <summary>The file couldn't be opened; whatever is in it is left alone (see <see cref="SafeJsonFile.CanSave"/>).</summary>
    Locked,
}

/// <summary>
/// One of the user's JSON files, read and written so that its content is never lost: a file another program holds is
/// tried again for a moment, an unreadable one is kept under a dated name before anything replaces it, the version before
/// the last save stays next to it as ".bak", and a file that was never read is never written over.
/// </summary>
public sealed class SafeJsonFile
{
    /// <summary>How long <see cref="Load"/> waits for a locked file (antivirus, sync and backup tools at sign-in).</summary>
    public static readonly TimeSpan DefaultRetry = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan RetryStep = TimeSpan.FromMilliseconds(100);
    private const int MoveAttempts = 4;

    private readonly TimeSpan _retryFor;

    /// <summary>False while the file on disk is known to be damaged: it must not become the ".bak".</summary>
    private bool _fileIsGood = true;

    public SafeJsonFile(string path, TimeSpan? retryFor = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        FilePath = path;
        _retryFor = retryFor ?? DefaultRetry;
    }

    private enum ReadResult
    {
        Ok,
        Missing,
        Locked,
        Damaged,
    }

    public string FilePath { get; }

    /// <summary>The last good copy: the file as it was before the latest save.</summary>
    public string CopyPath => FilePath + ".bak";

    public StoredFileState State { get; private set; } = StoredFileState.Missing;

    /// <summary>With <see cref="StoredFileState.Locked"/>: the last good copy was read instead of the file.</summary>
    public bool UsedCopy { get; private set; }

    /// <summary>Where the unreadable file was kept; null if there was none.</summary>
    public string? KeptAs { get; private set; }

    /// <summary>False when the file holds something that was neither read nor kept: saving would destroy it.</summary>
    public bool CanSave { get; private set; } = true;

    /// <summary>
    /// Reads the file, or its last good copy; null when neither can be used (see <see cref="State"/>).
    /// <paramref name="parse"/> throws a JsonException (or returns null) for content it can't use.
    /// </summary>
    /// <param name="keepDamaged">
    /// False: a damaged file without a good copy is only reported and left where it is (nothing will be saved over it).
    /// </param>
    public T? Load<T>(Func<string, T?> parse, bool keepDamaged = true)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(parse);
        CanSave = true;
        UsedCopy = false;
        KeptAs = null;
        _fileIsGood = true;

        var read = TryRead(FilePath, parse, _retryFor, out var value, out _);
        if (read == ReadResult.Ok)
        {
            State = StoredFileState.Loaded;
            return value;
        }

        // Without the file the copy is all there is: a locked one is waited for as long as the file itself.
        var copyRead = TryRead(CopyPath, parse, read == ReadResult.Locked ? RetryStep : _retryFor, out var copy, out var copyText);
        var copyIsGood = copyRead == ReadResult.Ok;
        switch (read)
        {
            case ReadResult.Missing or ReadResult.Damaged when copyRead == ReadResult.Locked:
                State = StoredFileState.Locked; // the next saves would write over what may be the only good version
                CanSave = false;
                return null;

            case ReadResult.Missing when copyRead == ReadResult.Damaged:
                // Not a first run: there was a file once.
                KeptAs = KeepDamaged(CopyPath);
                CanSave = KeptAs is not null;
                break;

            case ReadResult.Locked:
                State = StoredFileState.Locked;
                UsedCopy = copyIsGood;
                CanSave = false;
                return copy;

            case ReadResult.Missing when !copyIsGood:
                State = StoredFileState.Missing;
                return null;

            case ReadResult.Damaged:
                _fileIsGood = false;
                if (copyIsGood || keepDamaged)
                {
                    KeptAs = KeepDamaged(FilePath);
                }

                CanSave = KeptAs is not null;
                break;
        }

        State = copyIsGood ? StoredFileState.Recovered : StoredFileState.Damaged;
        if (copyIsGood && CanSave)
        {
            try
            {
                WriteAtomic(FilePath, copyText!);
                _fileIsGood = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The next save writes it.
            }
        }

        return copy;
    }

    /// <summary>
    /// Writes the file, keeping the version it replaces as <see cref="CopyPath"/>. False (nothing written) when
    /// <see cref="CanSave"/> is false.
    /// </summary>
    /// <exception cref="IOException">Disk full, folder gone…: the file is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">No permission: the file is as it was.</exception>
    public bool Save(string text)
    {
        if (!CanSave)
        {
            return false;
        }

        WriteAtomic(FilePath, text, KeepCopy);
        _fileIsGood = true;
        return true;
    }

    /// <summary>
    /// Makes the file on disk the ".bak", once the new one is safely written beside it: a save that fails before that (disk
    /// full) leaves both as they were.
    /// </summary>
    private void KeepCopy()
    {
        if (!_fileIsGood || !File.Exists(FilePath))
        {
            return;
        }

        try
        {
            var text = File.ReadAllText(FilePath);
            if (!IsJson(text))
            {
                KeepDamaged(FilePath); // damaged since it was read: the copy there is may be the last good one
                return;
            }

            // Copied, not renamed: there is never a moment without the file itself. Written beside the last copy first, so a
            // full disk leaves that one whole.
            WriteAtomic(CopyPath, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The copy is only a second safety net; the save matters more.
        }
    }

    private static bool IsJson(string text)
    {
        try
        {
            using (System.Text.Json.JsonDocument.Parse(text))
            {
                return true;
            }
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// What to tell the user after <see cref="Load"/>, or null when all is well. <paramref name="what"/>: what the file
    /// holds, e.g. "your settings".
    /// </summary>
    public string? Problem(string what)
    {
        var name = Path.GetFileName(FilePath);
        var kept = KeptAs is null ? "" : $" The unreadable file was kept as {Path.GetFileName(KeptAs)} in {Path.GetDirectoryName(FilePath)}.";
        var notSaved = CanSave ? "" : " Changes won't be saved until you restart SpaceDeck.";
        return State switch
        {
            StoredFileState.Recovered => $"{name} ({what}) was damaged or missing, so SpaceDeck went back to the last good copy.{kept}{notSaved}",
            StoredFileState.Damaged => $"{name} ({what}) couldn't be read, so SpaceDeck started without it.{kept}{notSaved}",
            StoredFileState.Locked => $"{name} ({what}) couldn't be opened; another program may be using it. SpaceDeck started "
                + $"{(UsedCopy ? "with the last good copy" : "without it")} and left the file alone.{notSaved}",
            _ => null,
        };
    }

    /// <summary>
    /// Writes <paramref name="text"/> to a temporary file, waits until it is really on the disk, then puts it in place in
    /// one step: a crash, a full disk or a power cut leaves either the old file or the new one, never a cut-off or empty one.
    /// </summary>
    public static void WriteAtomic(string path, string text) => WriteAtomic(path, text, null);

    /// <param name="beforeReplacing">Runs when the new file is on the disk and the old one still in its place.</param>
    private static void WriteAtomic(string path, string text, Action? beforeReplacing)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }

        var temp = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }

            beforeReplacing?.Invoke();
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temp, path, overwrite: true);
                    return;
                }
                catch (Exception ex) when (attempt < MoveAttempts && (ex is IOException or UnauthorizedAccessException))
                {
                    Thread.Sleep(50); // an antivirus or sync tool is reading the old file
                }
            }
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The next save overwrites it.
            }

            throw;
        }
    }

    private static ReadResult TryRead<T>(string path, Func<string, T?> parse, TimeSpan retryFor, out T? value, out string? text)
        where T : class
    {
        value = null;
        text = null;
        var until = DateTime.UtcNow + retryFor;
        while (true)
        {
            try
            {
                text = File.ReadAllText(path);
                break;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return ReadResult.Missing;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= until)
                {
                    return ReadResult.Locked;
                }

                Thread.Sleep(RetryStep);
            }
        }

        try
        {
            value = parse(text);
            return value is null ? ReadResult.Damaged : ReadResult.Ok;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return ReadResult.Damaged;
        }
    }

    private static string? KeepDamaged(string path)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        for (var n = 1; n <= 20; n++)
        {
            var target = $"{path}.unreadable-{stamp}{(n == 1 ? "" : "-" + n.ToString(CultureInfo.InvariantCulture))}";
            if (File.Exists(target))
            {
                continue;
            }

            try
            {
                File.Copy(path, target, overwrite: false);
                return target;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }
}
