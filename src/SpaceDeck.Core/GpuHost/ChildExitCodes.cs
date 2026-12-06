using System.Globalization;

namespace SpaceDeck.Core.GpuHost;

/// <summary>Exit codes of a child process in words, for the collector's log.</summary>
public static class ChildExitCodes
{
    /// <summary>
    /// <paramref name="exitCode"/> as Windows tools show it: small codes in decimal, NTSTATUS and HRESULT values (negative
    /// as an <c>int</c>) in hex, followed by a name for the ones a crash usually ends with: <c>-1073741819 → 0xC0000005, access
    /// violation</c>.
    /// </summary>
    public static string Describe(int exitCode)
    {
        var code = unchecked((uint)exitCode);
        var name = code switch
        {
            0xC0000005 => "access violation",
            0xC0000409 => "fail-fast / stack buffer overrun",
            0xC00000FD => "stack overflow",
            0xC0000374 => "heap corruption",
            0xC000001D => "illegal instruction",
            0xC0000094 => "integer division by zero",
            0xE0434352 => "unhandled .NET exception",
            0x80131506 => ".NET runtime failure",
            0xFFFFFFFF => "ended by the collector",
            _ => null,
        };

        var number = code <= 0xFFFF
            ? code.ToString(CultureInfo.InvariantCulture)
            : "0x" + code.ToString("X8", CultureInfo.InvariantCulture);
        return name is null ? number : $"{number}, {name}";
    }
}
