namespace SpaceDeck.Core.Model;

/// <summary>
/// A provider of hardware sensors (LibreHardwareMonitor, the Lian Li cooler, …).
/// </summary>
/// <remarks>
/// <para>Threading: every member except <see cref="Name"/>, <see cref="Status"/> and <see cref="StatusMessage"/>
/// must be called from a single thread (the collector's poll thread). LibreHardwareMonitor is not thread-safe.</para>
/// <para>Poll cycle: <see cref="Update"/> → <see cref="TryRefreshCatalog"/> → <see cref="Read"/>.</para>
/// </remarks>
public interface ISensorSource : IDisposable
{
    /// <summary>Short source key used as the id prefix, e.g. <c>lhm</c>.</summary>
    string Name { get; }

    SourceStatus Status { get; }

    /// <summary>
    /// User-facing explanation when <see cref="Status"/> isn't <see cref="SourceStatus.Ok"/>. With Ok: what the user should
    /// know although reading works (a processor temperature this PC doesn't give, an outdated driver), or null.
    /// </summary>
    string? StatusMessage { get; }

    SensorCatalog Catalog { get; }

    /// <summary>Opens the source and builds the first catalog. Never throws for "hardware missing" cases; sets <see cref="Status"/> instead.</summary>
    void Open();

    /// <summary>Refreshes hardware readings.</summary>
    void Update();

    /// <summary>Rebuilds the catalog if hardware was added or removed. Returns true if <see cref="Catalog"/> changed.</summary>
    bool TryRefreshCatalog();

    /// <summary>Copies current readings into <paramref name="into"/>, whose length must equal <c>Catalog.Sensors.Count</c>.</summary>
    void Read(Span<SensorReading> into);

    /// <summary>
    /// A line for the collector's log about something the source did by itself (such as looking for missing hardware
    /// again), or null. Each notice is returned once; asked after <see cref="Update"/>.
    /// </summary>
    string? TakeNotice() => null;

    /// <summary>The device being read right now, for the log when a poll gets stuck; null when unknown. Any thread.</summary>
    string? CurrentDevice => null;

    /// <summary>The devices that took long in the last <see cref="Update"/> ("DIMM #1 3388, DIMM #3 3394", in ms), or null.</summary>
    string? SlowDevices => null;

    /// <summary>
    /// True when the source can only start reading by being opened again (a driver installed after it opened): the
    /// collector then closes and reopens the sources, as after a sensor-group change. Asked after <see cref="Update"/>.
    /// </summary>
    bool WantsReopen => false;

    /// <summary>
    /// True while a read the source runs by itself (on its own thread) hasn't returned: closing it now would wait for that
    /// read, so the collector puts a reopen off. Any thread.
    /// </summary>
    bool IsBusy => false;

    /// <summary>
    /// True when the last <see cref="Read"/> handed out values an earlier one did already, because a new read isn't back yet:
    /// fine to show for a moment, but no proof of anything now.
    /// </summary>
    bool IsRepeating => false;

    /// <summary>While <see cref="IsRepeating"/>: an app from before <see cref="Protocol.ValuesMessage.Held"/> gets no value any more, as it did then.</summary>
    bool IsRepeatingLong => false;

    /// <summary>
    /// When the read behind the values of the last <see cref="Read"/> began (a timestamp of <see cref="TimeProvider.System"/>);
    /// null when it ran in the same poll. A read on its own thread can be handed out most of an interval after it ended.
    /// </summary>
    long? ReadAt => null;

    /// <summary>The PC just woke up: time spent asleep must not count as a device or process not answering.</summary>
    void OnResumed()
    {
    }
}
