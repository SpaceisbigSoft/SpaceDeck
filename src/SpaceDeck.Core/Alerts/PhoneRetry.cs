namespace SpaceDeck.Core.Alerts;

/// <summary>When a phone alert that didn't go out is sent again.</summary>
public static class PhoneRetry
{
    /// <summary>Waits before the second and third try.</summary>
    public static IReadOnlyList<TimeSpan> Delays { get; } = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60)];

    /// <summary>
    /// True when trying again can help: no answer at all (<paramref name="httpStatus"/> null), too many requests, or
    /// trouble at the server. A wrong topic or token stays wrong.
    /// </summary>
    public static bool IsWorthwhile(int? httpStatus) => httpStatus is null or 408 or 429 or >= 500;
}
