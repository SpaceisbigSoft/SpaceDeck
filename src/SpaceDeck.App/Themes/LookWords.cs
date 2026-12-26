using SpaceDeck.Core.Formatting;

namespace SpaceDeck.App.Themes;

/// <summary>Texts made in code that both looks show. In XAML of the new look the converter "PlainWords" does the same.</summary>
public static class LookWords
{
    /// <summary>The message as it is in the classic look, in plain words in the new one.</summary>
    public static string Of(string classic) => SkinManager.NewLook ? PlainWords.Of(classic)! : classic;

    public static string Pick(string classic, string now) => SkinManager.NewLook ? now : classic;
}
