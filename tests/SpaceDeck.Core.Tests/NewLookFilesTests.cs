using System.Text.RegularExpressions;
using Colour = (byte A, byte R, byte G, byte B);

namespace SpaceDeck.Core.Tests;

/// <summary>
/// The new look (0.3): Themes/NewLook/&lt;skin&gt;.xaml laid over the unchanged skin file, and the control styles in
/// Themes/NewLookControls.xaml. Checked as text, like <see cref="SkinFilesTests"/>.
/// </summary>
public partial class NewLookFilesTests
{
    /// <summary>Below this two colours are hard to tell apart on a thin bar (CIEDE2000).</summary>
    private const double Distinct = 11.5;

    public static TheoryData<string> Skins() => SkinFilesTests.Skins();

    [Fact]
    public void EverySkinHasANewLook() =>
        Assert.Equal(
            Directory.GetFiles(SkinFilesTests.SkinDirectory(), "*.xaml").Select(Path.GetFileName).Order(StringComparer.Ordinal),
            Directory.GetFiles(Path.Combine(Themes, "NewLook"), "*.xaml").Select(Path.GetFileName).Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(Skins))]
    public void ChangesOnlyWhatTheSkinHas(string skin)
    {
        // A key only the new look has would be missing in classic. These accents are looked up by SkinManager.AccentFor, the rule by NewLookControls.xaml, never by a page.
        var own = SkinFilesTests.Keys(ReadNew(skin)).Except(SkinFilesTests.Keys(SkinFilesTests.Read(skin)));
        Assert.Equal(["Skin.Accent.Blue", "Skin.Accent.Indigo", "Skin.Rule.Quiet"], own.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Skins))]
    public void TextHasFourAndAHalfToOneContrast(string skin)
    {
        var c = New(skin);
        Contrast(skin, c, 4.5, ["Skin.Background", "Skin.Card.Background"],
            ["Skin.Text", "Skin.TextMuted", "Skin.TextFaint", "Skin.Accent", "Skin.Warning", "Skin.Critical"]);
        Contrast(skin, c, 4.5, ["Skin.Card.Background"], [.. Enumerable.Range(0, 6).Select(i => $"Skin.Series.{i}")]);
        Contrast(skin, c, 4.5, ["Skin.Surface", "Skin.Hover", "Skin.Notice"], ["Skin.Text", "Skin.TextMuted"]);
        Contrast(skin, c, 4.5, ["Skin.Accent"], ["Skin.OnAccent"]);
    }

    [Theory]
    [MemberData(nameof(Skins))]
    public void ControlsAndBarsHaveThreeToOneContrast(string skin)
    {
        var c = New(skin);
        Contrast(skin, c, 3, ["Skin.Background", "Skin.Card.Background"],
        [
            "Skin.Track", "Skin.Fill", "Skin.Line", "Skin.Line.Second", "Skin.FullLoad", "Skin.FullLoad.Quiet", "Skin.Warning", "Skin.Critical",
            "Skin.Unknown", "Skin.Connected", "Skin.Connecting", "Skin.Disconnected", "Skin.Accent.Blue", "Skin.Accent.Indigo",
        ]);
        Contrast(skin, c, 3, ["Skin.Background", "Skin.Card.Background", "Skin.Surface", "Skin.Hover", "Skin.Notice"], ["Skin.Control.Edge"]);
        Contrast(skin, c, 3, ["Skin.Hover", "Skin.Notice"], ["Skin.Warning", "Skin.Critical"]); // the symbols
    }

    /// <summary>An unavailable control must not stand out more than one that can be used, nor the tabs' line more than the open tab's mark.</summary>
    [Theory]
    [MemberData(nameof(Skins))]
    public void TheQuietRuleIsDimmerThanAControlsEdge(string skin)
    {
        var c = New(skin);
        foreach (var ground in new[] { "Skin.Background", "Skin.Card.Background" })
        {
            var page = Ground(c, ground);
            var quiet = SkinFilesTests.ContrastOn(c["Skin.Rule.Quiet"], page);
            Assert.True(quiet * 1.4 < SkinFilesTests.ContrastOn(c["Skin.Control.Edge"], page), $"{skin}: the quiet rule is {quiet:0.00}:1 on {ground}");
        }

        // Only High contrast's own rule is too bright for this.
        Assert.Equal(skin == "HighContrast", c["Skin.Rule.Quiet"] != c["Skin.Rule"]);
    }

    [Fact]
    public void NoUnavailableControlHasTheFullRule()
    {
        var controls = File.ReadAllText(Path.Combine(Themes, "NewLookControls.xaml"));
        var disabled = DisabledPattern().Matches(controls);
        Assert.NotEmpty(disabled);
        Assert.DoesNotContain(disabled, m => m.Value.Contains("{DynamicResource Skin.Rule}", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Skins))]
    public void FullLoadIsNotTakenForNormalWarningOrCritical(string skin)
    {
        var c = New(skin);
        Apart(skin, c, Distinct, "Skin.FullLoad", "Skin.Text", "Skin.Fill", "Skin.Series.3", "Skin.Warning", "Skin.Critical");

        Apart(skin, c, Distinct, "Skin.FullLoad.Quiet", "Skin.Text", "Skin.Fill", "Skin.Warning", "Skin.Critical");

        // The accent "Blue" (#2563EB) is the full-load blue of most skins, "Indigo" is close to it: the new look has its own for both.
        Apart(skin, c, Distinct, "Skin.FullLoad", "Skin.Accent", "Skin.Accent.Blue", "Skin.Accent.Indigo");
        Apart(skin, c, Distinct, "Skin.Accent.Indigo", "Skin.Accent.Blue", "Skin.Text", "Skin.Warning", "Skin.Critical");
    }

    [Theory]
    [MemberData(nameof(Skins))]
    public void NormalIsNotTakenForWarningOrCritical(string skin)
    {
        var c = New(skin);
        Apart(skin, c, 17.5, "Skin.Fill", "Skin.Warning", "Skin.Critical");
        Apart(skin, c, Distinct, "Skin.Series.3", "Skin.Warning", "Skin.Critical"); // the sidebar's usual bar colour
        Apart(skin, c, Distinct, "Skin.Warning", "Skin.Critical");
        Assert.NotEqual(c["Skin.Accent"], c["Skin.Warning"]);
    }

    /// <summary>High contrast: normal data must not be yellow beside orange warnings.</summary>
    [Fact]
    public void HighContrast_KeepsDataFarFromWarnings()
    {
        var c = New("HighContrast");
        foreach (var key in (string[])["Skin.Fill", "Skin.Line", "Skin.Line.Second", .. Enumerable.Range(0, 6).Select(i => $"Skin.Series.{i}")])
        {
            Apart("HighContrast", c, 28, key, "Skin.Warning", "Skin.Critical");
            Assert.NotEqual(c["Skin.Accent"], c[key]);
        }

        // The lines of one chart; the first one is the same white by either name.
        Assert.Equal(c["Skin.Line"], c["Skin.Series.0"]);
        Apart("HighContrast", c, 19, "Skin.Line", [.. new[] { 1, 2, 3, 4, 5 }.Select(i => $"Skin.Series.{i}"), "Skin.Line.Second"]);
    }

    /// <summary>Six lines in one chart: the last one was a second grey, dashed like the other.</summary>
    [Theory]
    [InlineData("Monochrome")]
    [InlineData("MonochromeDark")]
    public void TheSixthLine_HasAColourOfItsOwn(string skin) => Apart(skin, New(skin), 20, "Skin.Series.4",
        "Skin.Line", "Skin.Line.Second", "Skin.Series.1", "Skin.Series.2", "Skin.Series.3", "Skin.Series.5", "Skin.Warning", "Skin.Critical", "Skin.FullLoad.Quiet");

    /// <summary>The hint in an empty box ("Search sensors") turns to TextMuted on the hover background, where TextFaint is too weak in most skins.</summary>
    [Theory]
    [MemberData(nameof(Skins))]
    public void ABoxsHint_IsReadableUnderTheMouse(string skin)
    {
        var box = StylePattern("Ui.TextBox").Match(File.ReadAllText(Path.Combine(Themes, "NewLookControls.xaml"))).Value;
        var hint = Regex.Match(box, """IsMouseOver" Value="True">\s*<Setter TargetName="Hint" Property="Foreground" Value="\{DynamicResource (Skin\.\w+)\}""").Groups[1].Value;
        Assert.NotEqual("", hint);
        Contrast(skin, New(skin), 4.5, ["Skin.Hover"], [hint]);
    }

    /// <summary>The highlight that the arrow keys move in a drop-down list has a ring: its background is as good as invisible (1.1:1).</summary>
    [Theory]
    [MemberData(nameof(Skins))]
    public void TheHighlightInADropDownList_CanBeSeen(string skin)
    {
        var item = StylePattern("Ui.ComboBoxItem").Match(File.ReadAllText(Path.Combine(Themes, "NewLookControls.xaml"))).Value;
        var ring = Regex.Match(item, """x:Name="Ring"[^>]*Stroke="\{DynamicResource (Skin\.\w+)\}" StrokeThickness="2\x22""").Groups[1].Value;
        Assert.NotEqual("", ring);
        Assert.Matches("""x:Name="Ring"[^>]*Visibility="Hidden" />""", item);
        Assert.Matches("""IsHighlighted" Value="True">\s*<Setter TargetName="Ring" Property="Visibility" Value="Visible""", item);
        Contrast(skin, New(skin), 3, ["Skin.Background", "Skin.Hover"], [ring]);
    }

    /// <summary>Frosted glass with a white window behind it, where the tint is all that text has.</summary>
    [Fact]
    public void FrostedGlass_IsReadableOverAWhiteWindow()
    {
        var c = New("FrostedGlass");
        var ground = SkinFilesTests.Over(c["Skin.Overlay.Background"], (255, 255, 255, 255));
        var card = SkinFilesTests.Over(c["Skin.Card.Background"], ground);
        Assert.All((string[])["Skin.Text", "Skin.TextMuted", "Skin.Warning"], key => Assert.True(SkinFilesTests.ContrastOn(c[key], card) >= 4.5, key));
        Assert.All((string[])["Skin.Text", "Skin.TextMuted", "Skin.Warning", "Skin.Critical"], key => Assert.True(SkinFilesTests.ContrastOn(c[key], ground) >= 4.5, key));
        Assert.True(SkinFilesTests.ContrastOn(c["Skin.Critical"], card) >= 3); // its mark; a critical number itself is white
    }

    /// <summary>The status line keeps its height, so nothing moves under it: two lines of every skin's text must fit.</summary>
    [Theory]
    [MemberData(nameof(Skins))]
    public void TwoLinesFitInTheStatusLine(string skin)
    {
        const double lineSpacing = 1.33; // Segoe UI, the tallest of the fonts used
        var shell = File.ReadAllText(Path.Combine(Themes, "..", "Views", "MainShell.xaml"));
        var height = double.Parse(Regex.Match(shell, """<Border Height="(\d+)" Margin="32,8,32,8\x22""").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var size = Regex.Match(ReadNew(skin), """Skin\.Size\.Body">(\d+)""") is { Success: true } own ? own : Regex.Match(SkinFilesTests.Read(skin), """Skin\.Size\.Body">(\d+)""");
        Assert.True(2 * lineSpacing * int.Parse(size.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) <= height);
    }

    private static Regex StylePattern(string key) => new($"<Style x:Key=\"{Regex.Escape(key)}\".*?\n  </Style>", RegexOptions.Singleline);

    [Fact]
    public void FullLoadColoursAreTheAgreedOnes()
    {
        var other = new Dictionary<string, string>
        {
            ["FluentDark"] = "3D70FF", ["Gruvbox"] = "3B73FF", ["Dracula"] = "4474FF", ["FrostedGlass"] = "5C7DFF",
            ["Nord"] = "5F8BFF", ["HighContrast"] = "3B72FF", ["FluentLight"] = "03409C",
        };
        foreach (var file in Directory.GetFiles(SkinFilesTests.SkinDirectory(), "*.xaml"))
        {
            var skin = Path.GetFileNameWithoutExtension(file);
            var (_, r, g, b) = New(skin)["Skin.FullLoad"];
            Assert.Equal((skin, other.GetValueOrDefault(skin, "2563EB")), (skin, $"{r:X2}{g:X2}{b:X2}"));
        }
    }

    /// <summary>Muted slate where the look is black, white and gray; a skin with colours of its own keeps its blue.</summary>
    [Fact]
    public void FullLoadOnDashboards_IsQuietInTheGrayLooks()
    {
        foreach (var file in Directory.GetFiles(SkinFilesTests.SkinDirectory(), "*.xaml"))
        {
            var skin = Path.GetFileNameWithoutExtension(file);
            var c = New(skin);
            var (_, r, g, b) = c["Skin.FullLoad.Quiet"];
            var (_, r2, g2, b2) = c["Skin.FullLoad"];
            var expected = skin switch { "MonochromeDark" => "7F93AD", "Monochrome" => "5E738F", _ => $"{r2:X2}{g2:X2}{b2:X2}" };
            Assert.Equal((skin, expected), (skin, $"{r:X2}{g:X2}{b:X2}"));
        }
    }

    [Fact]
    public void ControlStyles_UseKnownSkinKeys_AndHaveAClassicCounterpart()
    {
        var controls = File.ReadAllText(Path.Combine(Themes, "NewLookControls.xaml"));
        Assert.Empty(SkinKeyPattern().Matches(controls).Select(m => m.Groups[1].Value).Except(SkinFilesTests.Keys(SkinFilesTests.Read("Monochrome")))
            .Except(["Skin.Rule.Quiet"])); // the new look has it in every skin (ChangesOnlyWhatTheSkinHas)

        // No style for every control of a type: a page that hasn't been changed must keep its stock controls.
        Assert.DoesNotMatch(ImplicitStylePattern(), controls);

        // Without a counterpart a page would lose its style in classic. Borders and the focus ring need none.
        var keys = SkinFilesTests.Keys(controls).Where(k => k.StartsWith("Ui.", StringComparison.Ordinal))
            .Except(["Ui.FocusRing", "Ui.FocusRing.Inside", "Ui.Segments", "Ui.SettingRow"]);
        var classic = ClassicPattern().Matches(File.ReadAllText(Path.Combine(Themes, "SkinManager.cs"))).Select(m => m.Groups[1].Value);
        Assert.Equal(keys.Order(StringComparer.Ordinal), classic.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("0000FF", "0000FF", 0)]
    [InlineData("000000", "FFFFFF", 100)]
    [InlineData("2563EB", "60A5FA", 21.5)] // the two blues of the owner's sidebar, as calculated for the design
    [InlineData("FACC15", "F87171", 46)]
    public void Distance_IsCiede2000(string a, string b, double expected) =>
        Assert.Equal(expected, Distance(Parse(a), Parse(b)), tolerance: 0.6);

    private static string Themes => Path.GetDirectoryName(SkinFilesTests.SkinDirectory())!;

    private static string ReadNew(string skin) => File.ReadAllText(Path.Combine(Themes, "NewLook", skin + ".xaml"));

    /// <summary>The colours that show in the new look: the skin's, with the new look's over them.</summary>
    private static Dictionary<string, Colour> New(string skin)
    {
        var colours = SkinFilesTests.Colours(SkinFilesTests.Read(skin));
        foreach (var (key, colour) in SkinFilesTests.Colours(ReadNew(skin)))
        {
            colours[key] = colour;
        }

        return colours;
    }

    /// <summary>A ground as it is seen: translucent ones lie on the page, a "Transparent" card is the page.</summary>
    private static Colour Ground(Dictionary<string, Colour> colours, string key) =>
        colours.TryGetValue(key, out var colour) ? SkinFilesTests.Over(colour, colours["Skin.Background"]) : colours["Skin.Background"];

    private static void Contrast(string skin, Dictionary<string, Colour> colours, double need, string[] grounds, string[] keys)
    {
        var low = from key in keys
                  from ground in grounds
                  let ratio = SkinFilesTests.ContrastOn(colours[key], Ground(colours, ground))
                  where ratio < need
                  select $"{skin}: {key} on {ground} is {ratio:0.00}:1, needs {need}";
        Assert.Empty(low);
    }

    private static void Apart(string skin, Dictionary<string, Colour> colours, double need, string key, params string[] others)
    {
        var near = from other in others
                   let distance = Distance(colours[key], colours[other])
                   where distance < need
                   select $"{skin}: {key} and {other} are {distance:0.0} apart, need {need}";
        Assert.Empty(near);
    }

    private static Colour Parse(string hex) =>
        (255, Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..], 16));

    /// <summary>CIEDE2000 distance of two opaque colours (0 = same, about 100 = black and white).</summary>
    private static double Distance(Colour first, Colour second)
    {
        var (l1, a1, b1) = Lab(first);
        var (l2, a2, b2) = Lab(second);
        var chroma = (Math.Sqrt((a1 * a1) + (b1 * b1)) + Math.Sqrt((a2 * a2) + (b2 * b2))) / 2;
        var g = 1.5 - (0.5 * Math.Sqrt(Math.Pow(chroma, 7) / (Math.Pow(chroma, 7) + Math.Pow(25, 7))));
        a1 *= g;
        a2 *= g;
        var c1 = Math.Sqrt((a1 * a1) + (b1 * b1));
        var c2 = Math.Sqrt((a2 * a2) + (b2 * b2));
        var h1 = Math.Atan2(b1, a1) * 180 / Math.PI;
        var h2 = Math.Atan2(b2, a2) * 180 / Math.PI;
        var dh = c1 * c2 == 0 ? 0 : h2 - h1 > 180 ? h2 - h1 - 360 : h2 - h1 < -180 ? h2 - h1 + 360 : h2 - h1;
        var h = c1 * c2 == 0 ? h1 + h2 : h1 + (dh / 2);
        var l = (l1 + l2) / 2;
        var c = (c1 + c2) / 2;
        var t = 1 - (0.17 * Cos(h - 30)) + (0.24 * Cos(2 * h)) + (0.32 * Cos((3 * h) + 6)) - (0.2 * Cos((4 * h) - 63));
        var hue = ((h % 360) + 360) % 360;
        var turn = -2 * Math.Sqrt(Math.Pow(c, 7) / (Math.Pow(c, 7) + Math.Pow(25, 7)))
            * Math.Sin(60 * Math.Exp(-Math.Pow((hue - 275) / 25, 2)) * Math.PI / 180);
        var dl = (l2 - l1) / (1 + (0.015 * (l - 50) * (l - 50) / Math.Sqrt(20 + ((l - 50) * (l - 50)))));
        var dc = (c2 - c1) / (1 + (0.045 * c));
        var dhue = 2 * Math.Sqrt(c1 * c2) * Math.Sin(dh / 2 * Math.PI / 180) / (1 + (0.015 * c * t));
        return Math.Sqrt((dl * dl) + (dc * dc) + (dhue * dhue) + (turn * dc * dhue));

        static double Cos(double degrees) => Math.Cos(degrees * Math.PI / 180);
    }

    private static (double L, double A, double B) Lab(Colour colour)
    {
        var (r, g, b) = (Linear(colour.R), Linear(colour.G), Linear(colour.B));
        var x = F(((0.4124564 * r) + (0.3575761 * g) + (0.1804375 * b)) / 0.95047);
        var y = F((0.2126729 * r) + (0.7151522 * g) + (0.0721750 * b));
        var z = F(((0.0193339 * r) + (0.1191920 * g) + (0.9503041 * b)) / 1.08883);
        return ((116 * y) - 16, 500 * (x - y), 200 * (y - z));

        static double Linear(byte value) => value / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        static double F(double v) => v > 216.0 / 24389 ? Math.Cbrt(v) : ((24389.0 / 27 * v) + 16) / 116;
    }

    [GeneratedRegex(@"DynamicResource (Skin\.[\w.]+)")]
    private static partial Regex SkinKeyPattern();

    [GeneratedRegex("""<Trigger Property="IsEnabled" Value="False">.*?</Trigger>""", RegexOptions.Singleline)]
    private static partial Regex DisabledPattern();

    [GeneratedRegex("""^  <Style (?!x:Key)""", RegexOptions.Multiline)]
    private static partial Regex ImplicitStylePattern();

    [GeneratedRegex("""\("(Ui\.[\w.]+)", """)]
    private static partial Regex ClassicPattern();
}
