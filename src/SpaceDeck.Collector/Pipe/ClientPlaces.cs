namespace SpaceDeck.Collector.Pipe;

/// <summary>
/// Whether one more client gets a place on the app pipe. Any signed-in user may connect, so without this one program could
/// take every place and lock the others out: an account gets at most <see cref="PerAccount"/>, and the last
/// <see cref="Kept"/> are for clients that may change things (the user at the PC's screen, an administrator). It can't
/// protect an account from its own programs. Pure.
/// </summary>
internal static class ClientPlaces
{
    public const int PerAccount = 12;

    public const int Kept = 4;

    /// <param name="connected">The clients connected now.</param>
    /// <param name="client">The one that wants in.</param>
    /// <param name="max">Places in all.</param>
    public static bool HasPlace(IReadOnlyCollection<ClientAccess> connected, ClientAccess client, int max)
    {
        ArgumentNullException.ThrowIfNull(connected);
        ArgumentNullException.ThrowIfNull(client);
        return connected.Count < (client.ChangesRefused is null ? max : max - Kept)
            && connected.Count(c => string.Equals(c.Token?.UserSid, client.Token?.UserSid, StringComparison.OrdinalIgnoreCase)) < PerAccount;
    }
}
