namespace SpaceDeck.Core.Accessibility;

/// <summary>What SpaceDeck takes over from the accessibility settings of Windows.</summary>
public static class WindowsAids
{
    /// <summary>The skin that stands in while Windows has a contrast theme on.</summary>
    public const string ContrastSkin = "HighContrast";

    /// <summary>The skin to show. The chosen one stays saved, and shows again when the contrast theme goes off.</summary>
    /// <param name="chosen">The saved skin.</param>
    /// <param name="newLook">Whether it shows in the new look.</param>
    /// <param name="follows">The setting: High contrast while Windows has a contrast theme on.</param>
    /// <param name="isOn">Windows has a contrast theme on.</param>
    /// <param name="isLight">…one with dark text on a light background.</param>
    public static string SkinToShow(string chosen, bool newLook, bool follows, bool isOn, bool isLight) =>
        // In the classic look the stock controls take the contrast theme's own colours: its dark text can't be read on the skin's black.
        follows && isOn && (newLook || !isLight) ? ContrastSkin : chosen;

    /// <summary>
    /// The setting for somebody who has none yet: on, except for who already used SpaceDeck in another skin beside a contrast
    /// theme when the update came. An update changes nobody's look.
    /// </summary>
    public static bool FollowsAtFirst(bool isOn) => !isOn;

    /// <summary>
    /// SpaceDeck's size for a new installation, from Windows' text size (100 to 225 %). Not above 125 %: the whole layout grows,
    /// not only its text, and a small screen must still hold the window.
    /// </summary>
    public static double FirstScale(int textPercent) => textPercent switch
    {
        >= 125 => 1.25,
        >= 110 => 1.1,
        _ => 1.0,
    };

    /// <summary>The skin of a new installation: light or dark, as Windows shows its apps. Never asked again later.</summary>
    public static string FirstSkin(bool windowsIsLight) => windowsIsLight ? "Monochrome" : "MonochromeDark";
}
