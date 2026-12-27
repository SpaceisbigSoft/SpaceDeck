using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.App.Themes;

/// <summary>A look the user can pick in Settings.</summary>
/// <param name="Id">Saved in settings.</param>
/// <param name="NewLook">False for a skin as it was before 0.3 (saved in settings too).</param>
public sealed record SkinChoice(string Id, string Name, string Description, bool NewLook)
{
    /// <summary>Heading in the Look list; the new ones stand first, without a heading.</summary>
    public string Group => NewLook ? "" : "As before 0.3";
}

/// <summary>
/// Loads a skin (a ResourceDictionary of "Skin.*" keys) into the application resources and gives code access
/// to skin brushes. Swapping the dictionary restyles everything that uses DynamicResource, live. The skin's
/// "Skin.Base" (Light/Dark) also switches WPF's Fluent theme so stock controls match.
/// The new look (0.3) lays a second dictionary with changed values (Themes/NewLook) and one with control styles
/// ("Ui.*", Themes/NewLookControls.xaml) over the skin; the skin files themselves are the classic look.
/// </summary>
public static class SkinManager
{
    public const string DefaultSkin = "Monochrome";
    public const string FluentSkin = "Fluent";

    /// <summary>
    /// Accent choices that the new look draws in a colour of its own, see <see cref="AccentFor"/>: "Blue" is the full-load
    /// blue of most skins, "Indigo" is too close to it.
    /// </summary>
    private static readonly Dictionary<Color, string> OwnAccents = new()
    {
        [Color.FromRgb(0x25, 0x63, 0xEB)] = "Skin.Accent.Blue",
        [Color.FromRgb(0x4F, 0x46, 0xE5)] = "Skin.Accent.Indigo",
    };

    /// <summary>The dictionaries in use, the skin first; later ones win.</summary>
    private static ResourceDictionary[] _layers = [];
    private static string? _currentFile;
    private static bool _listeningForWindowsTheme;

    /// <summary>
    /// A tooltip closes by itself after an hour. WPF's own time, the longest there is, overflows when a timer is late as the
    /// tooltip opens: then no timer of the app runs until the tooltip is closed.
    /// </summary>
    static SkinManager()
    {
        // WPF fills in a template's properties in the order they were made known: the tooltip's must not come before DataContext.
        RuntimeHelpers.RunClassConstructor(typeof(FrameworkElement).TypeHandle);
        RuntimeHelpers.RunClassConstructor(typeof(FrameworkContentElement).TypeHandle);

        const int hourMs = 3_600_000;
        ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(hourMs));
        ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkContentElement), new FrameworkPropertyMetadata(hourMs));
    }

    /// <summary>Raised after a skin is applied, so code that captured brushes can refresh.</summary>
    public static event Action? SkinChanged;

    /// <summary>Raised when <see cref="NewLook"/> changes; WPF looks for it by this name, so a trigger can bind to the property.</summary>
    public static event EventHandler? NewLookChanged;

    private static readonly (string Id, string Name, string Description)[] Skins =
    [
        (DefaultSkin, "Monochrome light", "Ink on paper, one accent (default)"),
        ("MonochromeDark", "Monochrome dark", "Light ink on a dark background"),
        (FluentSkin, "Fluent", "Windows 11 cards, follows light/dark"),
        ("DarkHud", "Dark HUD", "Gaming HUD in cyan and lime"),
        ("Nord", "Nord", "Arctic blue-gray with frost accents"),
        ("Dracula", "Dracula", "Purple, pink and green on violet-gray"),
        ("Gruvbox", "Gruvbox", "Warm retro browns, orange and aqua"),
        ("Cyberpunk", "Cyberpunk", "Neon yellow, pink and cyan; hard edges"),
        ("Synthwave", "Synthwave", "80s sunset pink and cyan on purple"),
        ("RedTeam", "Red Team", "Black and graphite with racing red"),
        ("OledBlack", "OLED black", "Pure black, dimmed text, easy on OLED"),
        ("Paper", "Paper", "Warm off-white page with dark ink"),
        ("HighContrast", "High contrast", "White and yellow on black, bigger text"),
        ("AmberCrt", "Amber CRT", "Amber phosphor terminal, monospaced"),
        ("FrostedGlass", "Frosted glass", "Blurred see-through dashboards and sidebar"),
    ];

    /// <summary>Every skin in the new look, then the same ones as they were before 0.3.</summary>
    public static IReadOnlyList<SkinChoice> Available { get; } =
    [
        .. Skins.Select(s => new SkinChoice(s.Id, s.Name, s.Id == DefaultSkin ? "Dark ink on a light background" : s.Description, NewLook: true)),
        .. Skins.Select(s => new SkinChoice(s.Id, s.Name + ", classic", s.Id == DefaultSkin ? "Ink on paper, one accent" : s.Description, NewLook: false)),
    ];

    /// <summary>The skin id currently applied (the user's choice, e.g. "Fluent", not "FluentDark").</summary>
    public static string Current { get; private set; } = DefaultSkin;

    /// <summary>Whether the new look is on (false: classic, as before 0.3).</summary>
    public static bool NewLook { get; private set; }

    /// <summary>The current skin's own accent (ignoring the user's override).</summary>
    public static Brush SkinAccent => FromSkin("Skin.Accent") as Brush ?? Brushes.Gray;

    /// <summary>The user's accent color (null = the skin's own). Applied on top of every skin.</summary>
    public static Color? AccentOverride { get; private set; }

    /// <summary>
    /// How a picked accent is drawn: the new look keeps the blue that means full load for that alone.
    /// </summary>
    public static Color AccentFor(Color picked) =>
        NewLook && OwnAccents.TryGetValue(picked, out var key) && FromSkin(key) is SolidColorBrush own ? own.Color : picked;

    /// <summary>A value of the skin itself, without what the user picked on top.</summary>
    private static object? FromSkin(string key) =>
        _layers.Reverse().Select(layer => layer[key]).FirstOrDefault(value => value is not null);

    /// <summary>Sets (or clears) the accent override and re-applies it live.</summary>
    public static void SetAccent(Color? color)
    {
        AccentOverride = color;
        ApplyAccent();
        SkinChanged?.Invoke();
    }

    /// <summary>
    /// WPF's Fluent theme colours checked checkboxes, sliders, radio buttons and AccentButtonStyle with the
    /// Windows accent: its brushes point (via its SystemAccentColor* resources) at these SystemColors keys.
    /// Defining the keys at application level makes those lookups find the skin's accent instead.
    /// </summary>
    private static readonly ResourceKey[] FluentAccentColorKeys =
    [
        SystemColors.AccentColorKey,
        SystemColors.AccentColorLight1Key,
        SystemColors.AccentColorLight2Key,
        SystemColors.AccentColorLight3Key,
        SystemColors.AccentColorDark1Key,
        SystemColors.AccentColorDark2Key,
        SystemColors.AccentColorDark3Key,
    ];

    /// <summary>
    /// The Fluent accent brushes the app's stock controls use, set directly as well (with Fluent's own opacities), so
    /// they follow the skin even where a template looks a brush up by name. Names from PresentationFramework.Fluent's
    /// theme dictionaries; an unknown name is just an unused resource.
    /// </summary>
    private static readonly (string Key, double Opacity)[] FluentAccentBrushes =
    [
        ("AccentFillColorDefaultBrush", 1),
        ("AccentFillColorSecondaryBrush", 0.9),
        ("AccentFillColorTertiaryBrush", 0.8),
        ("AccentTextFillColorPrimaryBrush", 1),
        ("AccentButtonBackground", 1),
        ("CheckBoxCheckBackgroundFillChecked", 1),
        ("CheckBoxCheckBackgroundFillCheckedPointerOver", 0.9),
        ("CheckBoxCheckBackgroundStrokeChecked", 1),
        ("RadioButtonOuterEllipseCheckedFill", 1),
        ("SliderThumbBackground", 1),
        ("ToggleButtonBackgroundChecked", 1),
    ];

    /// <summary>Fluent brushes for text and glyphs drawn on an accent fill (button text, check marks).</summary>
    private static readonly string[] FluentOnAccentBrushes =
    [
        "TextOnAccentFillColorPrimaryBrush",
        "AccentButtonForeground",
    ];

    private static void ApplyAccent()
    {
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        // App-level keys win over the merged skin dictionary.
        resources.Remove("Skin.Accent");
        resources.Remove("Skin.OnAccent");
        if (AccentOverride is { } picked)
        {
            var color = AccentFor(picked);
            resources["Skin.Accent"] = Frozen(color, 1);
            if (NewLook)
            {
                // Its filled buttons and switches put text and marks on the accent (classic never changed this one).
                resources["Skin.OnAccent"] = Frozen(TextOn(color), 1);
            }
        }

        ApplyFluentAccent(resources);
    }

    /// <summary>Points WPF's Fluent accent resources at the effective accent (the override, else the skin's own).</summary>
    private static void ApplyFluentAccent(ResourceDictionary resources)
    {
        var accent = AccentOverride is { } picked ? AccentFor(picked) : (SkinAccent as SolidColorBrush)?.Color;
        if (accent is not { } color)
        {
            return;
        }

        // The skin's own text-on-accent colour fits its own accent; for a user-picked accent pick black or white.
        var onAccent = AccentOverride is null && FromSkin("Skin.OnAccent") is SolidColorBrush skinOnAccent
            ? skinOnAccent.Color
            : TextOn(color);

        foreach (var key in FluentAccentColorKeys)
        {
            resources[key] = color;
        }

        resources[SystemColors.AccentColorBrushKey] = Frozen(color, 1);
        foreach (var (key, opacity) in FluentAccentBrushes)
        {
            resources[key] = Frozen(color, opacity);
        }

        foreach (var key in FluentOnAccentBrushes)
        {
            resources[key] = Frozen(onAccent, 1);
        }
    }

    private static Color TextOn(Color fill) =>
        ColorContrast.PrefersDarkText(fill.R, fill.G, fill.B) ? Colors.Black : Colors.White;

    private static SolidColorBrush Frozen(Color color, double opacity)
    {
        var brush = new SolidColorBrush(color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// What a page's "Ui.*" style means in the classic look: the stock control or the app's own style that stood there
    /// before 0.3 (a type, or a resource key). So one page serves both looks. "Ui.Segments" and "Ui.SettingRow" are
    /// Borders and simply have no style in classic.
    /// </summary>
    private static readonly (string Key, object Classic)[] ClassicStyles =
    [
        ("Ui.Button", typeof(Button)),
        ("Ui.Button.Filled", "AccentButtonStyle"),
        ("Ui.Button.Danger", typeof(Button)),
        ("Ui.Button.Quiet", typeof(Button)),
        ("Ui.Button.Small", typeof(Button)),
        ("Ui.Button.Quiet.Small", typeof(Button)),
        ("Ui.Switch", typeof(CheckBox)),
        ("Ui.CheckBox", typeof(CheckBox)),
        ("Ui.Radio", typeof(RadioButton)),
        ("Ui.Segment", typeof(RadioButton)),
        ("Ui.TextBox", typeof(TextBox)),
        ("Ui.CopyText", typeof(TextBox)),
        ("Ui.Expander", typeof(Expander)),
        ("Ui.ColumnHead", typeof(Button)),
        ("Ui.ComboBox", typeof(ComboBox)),
        ("Ui.ComboBoxItem", typeof(ComboBoxItem)),
        ("Ui.TabStrip", typeof(ListBox)),
        ("Ui.Tab", "ChipStyle"),
        ("Ui.MenuRow", "NavItemStyle"),
        ("Ui.MenuRow.Narrow", "NavItemStyle"),
        ("Ui.ListRow", "RowButton"),
        ("Ui.ListItem", typeof(ListBoxItem)),
        ("Ui.PageTitle", "PageTitle"),
        ("Ui.Heading", "SectionTitle"),
        ("Ui.Label", "Body"),
        ("Ui.Caption", "Caption"),
        ("Ui.FocusRing", "ClassicFocusRing"), // else WPF's own, dotted black: not seen on a dark skin
        ("Ui.FocusRing.Inside", "ClassicFocusRing.Inside"),
    ];

    /// <summary>Shows a skin (an unknown id is the default one), in the new look or the classic one.</summary>
    public static void Apply(string? id, bool newLook)
    {
        var skin = Skins.Any(s => s.Id == id) ? id! : DefaultSkin;
        var file = skin == FluentSkin ? (WindowsUsesLightTheme() ? "FluentLight" : "FluentDark") : skin;
        if (file == _currentFile && newLook == NewLook)
        {
            ApplyAccent();
            return;
        }

        ResourceDictionary[] layers = newLook
            ? [Load($"Skins/{file}"), Load($"NewLook/{file}"), Load("NewLookControls")]
            : [Load($"Skins/{file}")];

        var app = Application.Current;

        // Switch WPF's own Fluent theme first (it manages its own dictionaries), then swap the skin in.
#pragma warning disable WPF0001 // Fluent ThemeMode is experimental
        app.ThemeMode = layers[0]["Skin.Base"] as string == "Dark" ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001

        var merged = app.Resources.MergedDictionaries;
        foreach (var layer in _layers)
        {
            merged.Remove(layer);
        }

        // Insert first so Tokens.xaml (which references skin keys) can be merged after it.
        for (var i = 0; i < layers.Length; i++)
        {
            merged.Insert(i, layers[i]);
        }

        var lookChanged = newLook != NewLook;
        _layers = layers;
        _currentFile = file;
        Current = skin;
        NewLook = newLook;
        ApplyClassicStyles(app);
        ApplyAccent();
        if (lookChanged)
        {
            NewLookChanged?.Invoke(null, EventArgs.Empty);
        }

        if (skin == FluentSkin && !_listeningForWindowsTheme)
        {
            // Follow Windows when the user switches light/dark while the app runs.
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _listeningForWindowsTheme = true;
        }

        SkinChanged?.Invoke();
    }

    private static ResourceDictionary Load(string file) => new()
    {
        Source = new Uri($"pack://application:,,,/SpaceDeck;component/Themes/{file}.xaml", UriKind.Absolute),
    };

    /// <summary>Points the "Ui.*" keys at <see cref="ClassicStyles"/>, or clears them so that the new look's own are found.</summary>
    private static void ApplyClassicStyles(Application app)
    {
        foreach (var (key, classic) in ClassicStyles)
        {
            // App-level keys win over the merged dictionaries. Every change makes WPF look through all windows, so only real ones.
            if (NewLook)
            {
                if (app.Resources.Keys.Cast<object>().Contains(key))
                {
                    app.Resources.Remove(key);
                }
            }
            else if (app.TryFindResource(classic) is Style style && app.TryFindResource(key) != style)
            {
                app.Resources[key] = style;
            }
        }
    }

    /// <summary>A skin number (size, thickness) by key, or <paramref name="fallback"/>.</summary>
    public static double Double(string key, double fallback) =>
        Application.Current?.TryFindResource(key) is double d ? d : fallback;

    /// <summary>A skin brush by key, or a neutral fallback if the skin doesn't define it.</summary>
    public static Brush Brush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General || Current != FluentSkin)
        {
            return;
        }

        // Raised on a system thread; skins must be applied on the UI thread.
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (Current == FluentSkin)
            {
                Apply(FluentSkin, NewLook);
            }
        });
    }

    /// <summary>Windows "app mode" (Settings → Personalization → Colors). Light if it can't be read.</summary>
    internal static bool WindowsUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return true;
        }
    }
}
