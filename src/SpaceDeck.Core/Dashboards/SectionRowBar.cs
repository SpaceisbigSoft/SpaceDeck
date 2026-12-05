namespace SpaceDeck.Core.Dashboards;

/// <summary>A section row shown as one wide bar (<see cref="SectionBars.RowBar"/>).</summary>
/// <param name="Kind">What the bar counts as 100 % (<see cref="SectionBars.KindOf"/>): one of SectionBars' kind keys.</param>
/// <param name="ShowNumber">The row's number shows after the bar.</param>
public sealed record SectionRowBar(string Kind, bool ShowNumber);
