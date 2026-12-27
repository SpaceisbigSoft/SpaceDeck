namespace SpaceDeck.Core.Protocol;

/// <summary>
/// Room for the one newest <see cref="ValuesMessage"/> between a sender and a receiver that may be slower. A message that
/// takes the place of one nobody took keeps what was news in it (<see cref="ValuesMessage.After"/>). Any threads.
/// </summary>
public sealed class ValuesMailbox
{
    private ValuesMessage? _waiting;

    public void Put(ValuesMessage values)
    {
        ArgumentNullException.ThrowIfNull(values);
        while (true)
        {
            var before = Volatile.Read(ref _waiting);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _waiting, values.After(before), before), before))
            {
                return;
            }
        }
    }

    /// <summary>The waiting message, once; null when there is none.</summary>
    public ValuesMessage? Take() => Interlocked.Exchange(ref _waiting, null);
}
