using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Tests;

/// <summary>Pictures, GIFs and videos on the cooler screen: settings, geometry, composition, pacing, the default layout.</summary>
public class ScreenMediaTests
{
    /// <summary>The app's settings.json options (AppSettings).</summary>
    private static readonly JsonSerializerOptions SettingsJson = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // ---- Settings ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Settings_RoundTripTheMediaFields()
    {
        var settings = new CoolerScreenSettings
        {
            HardwareId = "lianli:/LianLi/0",
            Content = ScreenContentMode.Animation,
            MediaPath = @"C:\Users\me\AppData\Roaming\SpaceDeck\screens\0123456789abcdef.gif",
            MediaName = "cat.gif",
            SlideshowFolder = @"D:\Pictures\Cooler",
            SlideSeconds = 30,
            Fit = ImageFit.Fit,
            Background = "#102030",
            MaxFramesPerSecond = 30,
        };

        var json = JsonSerializer.Serialize(settings, SettingsJson);
        Assert.Contains("\"Animation\"", json, StringComparison.Ordinal); // stored by name
        Assert.Contains("\"Fit\": \"Fit\"", json, StringComparison.Ordinal);
        var loaded = JsonSerializer.Deserialize<CoolerScreenSettings>(json, SettingsJson)!;
        loaded.Normalize();
        Assert.Equal(ScreenContentMode.Animation, loaded.Content);
        Assert.Equal(settings.MediaPath, loaded.MediaPath);
        Assert.Equal("cat.gif", loaded.MediaName);
        Assert.Equal(@"D:\Pictures\Cooler", loaded.SlideshowFolder);
        Assert.Equal(30, loaded.SlideSeconds);
        Assert.Equal(ImageFit.Fit, loaded.Fit);
        Assert.Equal("#102030", loaded.Background);
        Assert.Equal(0x102030, loaded.GetBackgroundRgb());
        Assert.Equal(30, loaded.MaxFramesPerSecond);
    }

    [Fact]
    public void Settings_WithoutTheMediaFields_ShowADashboard_At24FramesASecond()
    {
        // A settings.json from before pictures and videos.
        var loaded = JsonSerializer.Deserialize<CoolerScreenSettings>("""{"HardwareId":"lianli:/LianLi/0","Enabled":true,"DashboardId":"abc"}""", SettingsJson)!;
        loaded.Normalize();
        Assert.Equal(ScreenContentMode.Dashboard, loaded.Content);
        Assert.Null(loaded.MediaPath);
        Assert.Null(loaded.SlideshowFolder);
        Assert.Equal(10, loaded.SlideSeconds);
        Assert.Equal(ImageFit.Fill, loaded.Fit);
        Assert.Equal("#000000", loaded.Background);
        Assert.Equal(24, loaded.MaxFramesPerSecond);
    }

    [Fact]
    public void Settings_Clean_ClampsTheMediaFields()
    {
        var json = """
            [{"HardwareId":"lianli:/LianLi/0","Content":7,"Fit":9,"MaxFramesPerSecond":0,"SlideSeconds":1,
              "Background":"red","MediaPath":"  ","MediaName":" cat.gif ","SlideshowFolder":""},
             {"HardwareId":"lianli:/LianLi/1","MaxFramesPerSecond":500,"SlideSeconds":99999,"Background":"abcdef"}]
            """;
        var cleaned = CoolerScreenSettings.Clean(JsonSerializer.Deserialize<List<CoolerScreenSettings?>>(json, SettingsJson));
        Assert.Equal(2, cleaned.Count);
        Assert.Equal(ScreenContentMode.Dashboard, cleaned[0].Content);
        Assert.Equal(ImageFit.Fill, cleaned[0].Fit);
        Assert.Equal(1, cleaned[0].MaxFramesPerSecond);
        Assert.Equal(2, cleaned[0].SlideSeconds);
        Assert.Equal("#000000", cleaned[0].Background);
        Assert.Null(cleaned[0].MediaPath);
        Assert.Equal("cat.gif", cleaned[0].MediaName);
        Assert.Null(cleaned[0].SlideshowFolder);
        Assert.Equal(30, cleaned[1].MaxFramesPerSecond);
        Assert.Equal(3600, cleaned[1].SlideSeconds);
        Assert.Equal("#ABCDEF", cleaned[1].Background);
    }

    // ---- Media files ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("a.png", MediaKind.Picture)]
    [InlineData(@"C:\x\B.JPG", MediaKind.Picture)]
    [InlineData("loop.GIF", MediaKind.Gif)]
    [InlineData("clip.mp4", MediaKind.Video)]
    [InlineData("clip.MOV", MediaKind.Video)]
    [InlineData("clip.wmv", MediaKind.Video)]
    [InlineData("clip.avi", MediaKind.Video)]
    [InlineData("notes.txt", MediaKind.Unknown)]
    [InlineData("", MediaKind.Unknown)]
    [InlineData(null, MediaKind.Unknown)]
    public void MediaFiles_KnowTheKindByExtension(string? path, MediaKind expected) => Assert.Equal(expected, MediaFiles.KindOf(path));

    [Fact]
    public void MediaFiles_StoredName_IsTheHashAndTheExtension_Lowercase()
    {
        Assert.Equal("0123456789abcdef.gif", MediaFiles.StoredName("0123456789ABCDEF0011", @"C:\Pictures\Cat.GIF"));
        Assert.Equal("0123456789abcdef.mp4", MediaFiles.StoredName("0123456789abcdef", "clip.mp4"));
        Assert.Equal("0123456789abcdef.bin", MediaFiles.StoredName("0123456789abcdef", "no-extension"));
        Assert.Equal("0123456789abcdef.bin", MediaFiles.StoredName("0123456789abcdef", "odd.ex~t"));
        Assert.Throws<ArgumentException>(() => MediaFiles.StoredName("0123", "a.png"));
        Assert.Throws<ArgumentException>(() => MediaFiles.StoredName("0123456789abcdeg", "a.png"));
    }

    [Fact]
    public void MediaFiles_Slideshow_TakesPicturesAndGifs_ByName()
    {
        var order = MediaFiles.SlideshowOrder([@"D:\s\b.png", @"D:\s\A.gif", @"D:\s\c.mp4", @"D:\s\readme.txt", @"D:\s\a2.JPG"]);
        Assert.Equal(new[] { @"D:\s\A.gif", @"D:\s\a2.JPG", @"D:\s\b.png" }, order);
    }

    [Theory]
    [InlineData("0123456789abcdef.gif", true)]
    [InlineData("0123456789abcdef.png", true)]
    [InlineData("0123456789abcdef.mp4", true)]
    [InlineData("0123456789abcdef.jpeg", true)]
    [InlineData("0123456789ABCDEF.gif", false)] // StoredName lowercases
    [InlineData("0123456789abcdef.GIF", false)]
    [InlineData("0123456789abcde.gif", false)] // 15 digits
    [InlineData("0123456789abcdeg.gif", false)]
    [InlineData("0123456789abcdef.bin", false)] // not a picture or video
    [InlineData("0123456789abcdef.json", false)]
    [InlineData("0123456789abcdef.gif.tmp", false)] // a copy being made
    [InlineData("0123456789abcdef", false)]
    [InlineData("../0123456789abcdef.gif", false)]
    [InlineData(@"x\0123456789abcdef.gif", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void MediaFiles_IsStoredName_TakesOnlyNamesStoredNameMakes(string? name, bool expected) =>
        Assert.Equal(expected, MediaFiles.IsStoredName(name));

    [Fact]
    public void MediaFiles_IsStoredNameOf_ChecksTheContentsHash()
    {
        byte[] content = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 1, 2, 3];
        var name = MediaFiles.StoredName(Convert.ToHexStringLower(SHA256.HashData(content)), @"C:\Pictures\Cat.GIF");
        Assert.True(MediaFiles.IsStoredName(name));
        Assert.True(MediaFiles.IsStoredNameOf(name, content));

        byte[] changed = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 1, 2, 4];
        Assert.False(MediaFiles.IsStoredNameOf(name, changed)); // damaged or swapped in a backup
        Assert.False(MediaFiles.IsStoredNameOf(name[..16] + ".bin", content)); // the right hash, but not a stored media name
    }

    [Theory]
    [InlineData(@"C:\Users\old\AppData\Roaming\SpaceDeck\screens\0123456789abcdef.gif", @"D:\Me\SpaceDeck\screens\0123456789abcdef.gif")]
    [InlineData(@"C:\Users\old\AppData\Roaming\SpaceDeck\Screens\0123456789abcdef.mp4", @"D:\Me\SpaceDeck\screens\0123456789abcdef.mp4")]
    [InlineData(@"D:\Pictures\0123456789abcdef.gif", null)] // the user's own file, not a copy
    [InlineData(@"C:\Users\old\AppData\Roaming\SpaceDeck\screens\cat.gif", null)]
    [InlineData(@"screens\0123456789abcdef.gif", null)] // not a full path
    [InlineData(@"D:\Slides", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void MediaFiles_StoredCopyIn_PointsAnotherProfilesCopyAtThisOne(string? path, string? expected) =>
        Assert.Equal(expected, MediaFiles.StoredCopyIn(path, @"D:\Me\SpaceDeck\screens"));

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Roaming\SpaceDeck\screens\0123456789abcdef.gif", true)]
    [InlineData(@"d:\Videos\long.mp4", true)]
    [InlineData("E:/Pictures", true)]
    [InlineData(@"\\attacker\share\x.gif", false)] // a network path: Windows would sign in to that server
    [InlineData("//attacker/share/x.gif", false)]
    [InlineData(@"\\?\UNC\attacker\share\x.gif", false)]
    [InlineData(@"\\?\C:\x.gif", false)]
    [InlineData(@"\\.\pipe\x", false)]
    [InlineData(@"C:x.gif", false)] // relative to C:'s current folder
    [InlineData("x.gif", false)]
    [InlineData(@"\x.gif", false)]
    [InlineData("1:\\x.gif", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void MediaFiles_IsLocalPath_TakesOnlyFullPathsOnADrive(string? path, bool expected) =>
        Assert.Equal(expected, MediaFiles.IsLocalPath(path));

    [Fact]
    public void MediaPathGuard_TakesNetworkPathsOutOfRestoredSettings()
    {
        var settings = System.Text.Json.Nodes.JsonNode.Parse("""
            {"Theme":"Dark","CoolerScreens":[
              {"HardwareId":"a","MediaPath":"\\\\evil\\share\\x.gif","MediaName":"x.gif","SlideshowFolder":"\\\\evil\\share"},
              {"HardwareId":"b","MediaPath":"C:\\x.gif","MediaName":"x.gif","SlideshowFolder":"D:\\Pictures"},
              null]}
            """);

        Assert.Equal(2, MediaPathGuard.DropFromSettings(settings));
        var screens = settings!["CoolerScreens"]!.AsArray();
        var first = screens[0]!.AsObject();
        Assert.False(first.ContainsKey("MediaPath"));
        Assert.False(first.ContainsKey("MediaName")); // the name of a file no longer chosen goes too
        Assert.False(first.ContainsKey("SlideshowFolder"));
        Assert.Equal("a", (string?)first["HardwareId"]);
        Assert.Equal(@"C:\x.gif", (string?)screens[1]!["MediaPath"]); // local paths stay
        Assert.Equal("x.gif", (string?)screens[1]!["MediaName"]);
        Assert.Equal(@"D:\Pictures", (string?)screens[1]!["SlideshowFolder"]);
        Assert.Equal("Dark", (string?)settings!["Theme"]);

        // Each path is judged by itself, and the name goes only with its own file.
        var mixed = System.Text.Json.Nodes.JsonNode.Parse("""
            {"CoolerScreens":[
              {"MediaPath":"C:\\x.gif","MediaName":"x.gif","SlideshowFolder":"\\\\evil\\share"},
              {"MediaPath":"\\\\evil\\share\\x.gif","MediaName":"x.gif","SlideshowFolder":"D:\\Pictures"}]}
            """);
        Assert.Equal(2, MediaPathGuard.DropFromSettings(mixed));
        Assert.Equal("MediaPath,MediaName", string.Join(",", mixed!["CoolerScreens"]![0]!.AsObject().Select(p => p.Key)));
        Assert.Equal("SlideshowFolder", string.Join(",", mixed["CoolerScreens"]![1]!.AsObject().Select(p => p.Key)));

        Assert.Equal(0, MediaPathGuard.DropFromSettings(System.Text.Json.Nodes.JsonNode.Parse("""{"Theme":"Dark"}""")));
        Assert.Equal(0, MediaPathGuard.DropFromSettings(null));
    }

    [Fact]
    public void MediaPathGuard_TakesNetworkPathsOutOfARestoredDashboard()
    {
        var dashboard = System.Text.Json.Nodes.JsonNode.Parse("""
            {"name":"x","background":{"path":"\\\\evil\\share\\b.gif","opacity":0.5},
             "tiles":[{"type":"Image","media":"\\\\evil\\share\\a.png"},{"type":"Image","media":"C:\\a.png"},{"type":"Value"}]}
            """);

        Assert.Equal(2, MediaPathGuard.DropFromDashboard(dashboard));
        Assert.False(dashboard!.AsObject().ContainsKey("background")); // no picture: no background
        var tiles = dashboard!["tiles"]!.AsArray();
        Assert.False(tiles[0]!.AsObject().ContainsKey("media"));
        Assert.Equal(@"C:\a.png", (string?)tiles[1]!["media"]);

        var local = System.Text.Json.Nodes.JsonNode.Parse("""{"name":"x","background":{"path":"C:\\b.gif"}}""");
        Assert.Equal(0, MediaPathGuard.DropFromDashboard(local));
        Assert.True(local!.AsObject().ContainsKey("background"));
    }

    [Fact]
    public void AnimatedFiles_RememberWhatTheLastDecodeFound_ForThatVersionOfTheFile()
    {
        var known = new AnimatedFiles();
        var stamp = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
        const string Gif = @"C:\SpaceDeck\screens\0123456789abcdef.gif";
        Assert.Null(known.Recall(Gif, stamp, 1000)); // never decoded: not known

        known.Remember(Gif, stamp, 1000, animated: true);
        Assert.True(known.Recall(Gif, stamp, 1000));
        Assert.True(known.Recall(Gif.ToUpperInvariant(), stamp, 1000)); // Windows paths: case doesn't matter
        Assert.Null(known.Recall(Gif, stamp.AddSeconds(1), 1000)); // the file changed: decode again
        Assert.Null(known.Recall(Gif, stamp, 1001));

        // A file that couldn't be decoded (missing: no stamp, length -1) is remembered as not animated.
        known.Remember(@"C:\gone.gif", DateTime.MinValue, -1, animated: false);
        Assert.False(known.Recall(@"C:\gone.gif", DateTime.MinValue, -1));
    }

    [Fact]
    public void AnimatedFiles_StartOver_WhenFull()
    {
        var known = new AnimatedFiles();
        for (var i = 0; i < AnimatedFiles.Capacity; i++)
        {
            known.Remember($@"D:\slides\{i}.gif", DateTime.MinValue, i, animated: true);
        }

        Assert.True(known.Recall(@"D:\slides\0.gif", DateTime.MinValue, 0));
        known.Remember(@"D:\slides\0.gif", DateTime.MinValue, 0, animated: false); // updating one that is there keeps the rest
        Assert.True(known.Recall(@"D:\slides\1.gif", DateTime.MinValue, 1));

        known.Remember(@"D:\slides\new.gif", DateTime.MinValue, 7, animated: true);
        Assert.Null(known.Recall(@"D:\slides\1.gif", DateTime.MinValue, 1));
        Assert.True(known.Recall(@"D:\slides\new.gif", DateTime.MinValue, 7));
    }

    [Theory]
    [InlineData("#000000", true, 0x000000)]
    [InlineData("#FF8800", true, 0xFF8800)]
    [InlineData("ff8800", true, 0xFF8800)]
    [InlineData(" #102030 ", true, 0x102030)]
    [InlineData("#FFF", false, 0)]
    [InlineData("red", false, 0)]
    [InlineData("#GG0000", false, 0)]
    [InlineData(null, false, 0)]
    public void MediaFiles_ReadColors(string? text, bool ok, int rgb)
    {
        Assert.Equal(ok, MediaFiles.TryParseColor(text, out var parsed));
        Assert.Equal(rgb, parsed);
    }

    // ---- Fit, crop and rotation -------------------------------------------------------------------------------------

    [Fact]
    public void ImageRect_Fill_CoversTheBox_AndIsCentred()
    {
        Assert.Equal(new PixelRect(-50, 0, 200, 100), ScreenGeometry.ImageRect(400, 200, 100, 100, ImageFit.Fill));
        Assert.Equal(new PixelRect(0, -120, 480, 720), ScreenGeometry.ImageRect(200, 300, 480, 480, ImageFit.Fill));
    }

    [Fact]
    public void ImageRect_Fit_FitsInside_WithBars()
    {
        Assert.Equal(new PixelRect(0, 25, 100, 50), ScreenGeometry.ImageRect(400, 200, 100, 100, ImageFit.Fit));
        Assert.Equal(new PixelRect(80, 0, 320, 480), ScreenGeometry.ImageRect(200, 300, 480, 480, ImageFit.Fit));
        Assert.Equal(new PixelRect(0, 0, 480, 480), ScreenGeometry.ImageRect(10, 10, 480, 480, ImageFit.Fit)); // enlarged
        Assert.Equal(new PixelRect(0, 0, 480, 480), ScreenGeometry.ImageRect(0, 10, 480, 480, ImageFit.Fit)); // nothing to place
    }

    [Fact]
    public void VisibleSource_IsTheCroppedMiddle_ForFill_AndEverything_ForFit()
    {
        Assert.Equal(new PixelRect(100, 0, 200, 200), ScreenGeometry.VisibleSource(400, 200, 100, 100, ImageFit.Fill));
        Assert.Equal(new PixelRect(0, 50, 200, 200), ScreenGeometry.VisibleSource(200, 300, 480, 480, ImageFit.Fill));
        Assert.Equal(new PixelRect(0, 0, 400, 200), ScreenGeometry.VisibleSource(400, 200, 100, 100, ImageFit.Fit));
    }

    [Theory]
    [InlineData(0, 480, 272)]
    [InlineData(90, 272, 480)]
    [InlineData(180, 480, 272)]
    [InlineData(270, 272, 480)]
    [InlineData(-90, 272, 480)]
    public void DrawSize_SwapsForAQuarterTurn(int rotation, int width, int height) =>
        Assert.Equal((width, height), ScreenGeometry.DrawSize(480, 272, rotation));

    [Theory]
    [InlineData(3840, 2160, 480, 1706, 960)] // 4K: shorter side to twice the screen, aspect kept, even
    [InlineData(1920, 1080, 480, 1706, 960)]
    [InlineData(2160, 3840, 480, 960, 1706)] // portrait
    [InlineData(8192, 8192, 480, 960, 960)]
    [InlineData(1280, 720, 480, 1280, 720)] // small enough already: never enlarged
    [InlineData(960, 960, 480, 960, 960)]
    [InlineData(1921, 1081, 480, 1706, 960)]
    [InlineData(1920, 1080, 0, 1920, 1080)] // no screen size: as it is
    [InlineData(0, 1080, 480, 0, 1080)]
    public void VideoDecodeSize_ShrinksToTwiceTheScreen(int width, int height, int screenSide, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), ScreenGeometry.VideoDecodeSize(width, height, screenSide));

    [Fact]
    public void Rotate_TurnsClockwise_LikeWpf()
    {
        // An upright 3 × 2 picture; corners: top-left (0,0), top-right (2,0), bottom-left (0,1).
        Assert.Equal((0, 0), ScreenGeometry.Rotate(0, 0, 3, 2, 0));
        Assert.Equal((1, 0), ScreenGeometry.Rotate(0, 0, 3, 2, 90)); // top-left goes to the top-right of the 2 × 3 result
        Assert.Equal((1, 2), ScreenGeometry.Rotate(2, 0, 3, 2, 90));
        Assert.Equal((0, 0), ScreenGeometry.Rotate(0, 1, 3, 2, 90));
        Assert.Equal((2, 1), ScreenGeometry.Rotate(0, 0, 3, 2, 180)); // upside down
        Assert.Equal((0, 1), ScreenGeometry.Rotate(2, 0, 3, 2, 180));
        Assert.Equal((0, 2), ScreenGeometry.Rotate(0, 0, 3, 2, 270));
        Assert.Equal((0, 0), ScreenGeometry.Rotate(2, 0, 3, 2, 270));
    }

    [Fact]
    public void Compositor_Rotate_MovesEveryPixel_AndFourQuarterTurnsAreNone()
    {
        var image = Numbered(3, 2);
        var upsideDown = ScreenCompositor.Rotate(image, 180);
        Assert.Equal((3, 2), (upsideDown.Width, upsideDown.Height));
        Assert.Equal(Pixel(image, 0, 0), Pixel(upsideDown, 2, 1));
        Assert.Equal(Pixel(image, 2, 1), Pixel(upsideDown, 0, 0));

        var quarter = ScreenCompositor.Rotate(image, 90);
        Assert.Equal((2, 3), (quarter.Width, quarter.Height));
        Assert.Equal(Pixel(image, 0, 0), Pixel(quarter, 1, 0));
        Assert.Equal(Pixel(image, 0, 1), Pixel(quarter, 0, 0));

        var round = ScreenCompositor.Rotate(ScreenCompositor.Rotate(ScreenCompositor.Rotate(quarter, 90), 90), 90);
        Assert.Equal(image.Pixels, round.Pixels);
        Assert.Equal(image.Pixels, ScreenCompositor.Rotate(image, 0).Pixels);
        Assert.Throws<ArgumentException>(() => ScreenCompositor.Rotate(image, 90, new BgraImage(3, 2)));
    }

    [Fact]
    public void Compositor_Fit_DrawsBarsInTheBackground()
    {
        var source = Solid(40, 20, 0x20, 0x40, 0x80, 255); // wide: bars above and below on a square screen
        var screen = new BgraImage(10, 10);
        ScreenCompositor.Compose(source, opaque: false, screen, ImageFit.Fit, 0xFF0000);

        Assert.Equal(Bgra(0x00, 0x00, 0xFF, 0xFF), Pixel(screen, 5, 0)); // red bar (B, G, R, A)
        Assert.Equal(Bgra(0x00, 0x00, 0xFF, 0xFF), Pixel(screen, 5, 9));
        Assert.Equal(Bgra(0x20, 0x40, 0x80, 0xFF), Pixel(screen, 5, 5)); // the picture, colour kept through the scaling
        Assert.Equal(Bgra(0x20, 0x40, 0x80, 0xFF), Pixel(screen, 0, 3));
    }

    [Fact]
    public void Compositor_Fill_CropsTheMiddle()
    {
        // Left third red, middle third green, right third blue; a square screen filled from it shows only green.
        var source = new BgraImage(30, 10);
        for (var y = 0; y < 10; y++)
        {
            for (var x = 0; x < 30; x++)
            {
                var i = (y * source.Stride) + (x * 4);
                source.Pixels[i + (x < 10 ? 2 : x < 20 ? 1 : 0)] = 255;
                source.Pixels[i + 3] = 255;
            }
        }

        var screen = new BgraImage(10, 10);
        ScreenCompositor.Compose(source, opaque: false, screen, ImageFit.Fill, 0x000000);
        Assert.Equal(Bgra(0, 255, 0, 255), Pixel(screen, 5, 5));
        Assert.Equal(Bgra(0, 255, 0, 255), Pixel(screen, 2, 2));
        Assert.Equal(Bgra(0, 255, 0, 255), Pixel(screen, 7, 7));
    }

    [Fact]
    public void Compositor_ShowsTheBackgroundThroughTransparency_UnlessTheSourceIsOpaque()
    {
        var clear = Solid(4, 4, 0x10, 0x20, 0x30, 0); // fully transparent
        var screen = new BgraImage(4, 4);
        ScreenCompositor.Compose(clear, opaque: false, screen, ImageFit.Fill, 0x112233);
        Assert.Equal(Bgra(0x33, 0x22, 0x11, 0xFF), Pixel(screen, 1, 1));

        // A video frame's fourth byte means nothing: drawn as it is.
        ScreenCompositor.Compose(clear, opaque: true, screen, ImageFit.Fill, 0x112233);
        Assert.Equal(Bgra(0x10, 0x20, 0x30, 0xFF), Pixel(screen, 1, 1));
    }

    [Fact]
    public void Compositor_Shrinks_ByAveraging()
    {
        // A one-pixel checkerboard of black and white shrunk 4 times is mid grey, not black or white (no aliasing).
        var source = new BgraImage(16, 16);
        for (var y = 0; y < 16; y++)
        {
            for (var x = 0; x < 16; x++)
            {
                var i = (y * source.Stride) + (x * 4);
                var level = (byte)(((x + y) % 2) * 255);
                source.Pixels[i] = source.Pixels[i + 1] = source.Pixels[i + 2] = level;
                source.Pixels[i + 3] = 255;
            }
        }

        var screen = new BgraImage(4, 4);
        ScreenCompositor.Compose(source, opaque: true, screen, ImageFit.Fill, 0);
        var (b, _, _, _) = Pixel(screen, 1, 2);
        Assert.InRange(b, 100, 155);
    }

    // ---- GIF composition --------------------------------------------------------------------------------------------

    private static readonly (byte B, byte G, byte R, byte A) Clear = (0, 0, 0, 0);
    private static readonly (byte B, byte G, byte R, byte A) Red = (0, 0, 255, 255);
    private static readonly (byte B, byte G, byte R, byte A) Green = (0, 255, 0, 255);
    private static readonly (byte B, byte G, byte R, byte A) Blue = (255, 0, 0, 255);

    /// <summary>A frame of one colour (transparent = <see cref="Clear"/>).</summary>
    private static AnimationFrame Frame(int left, int top, int width, int height, (byte B, byte G, byte R, byte A) color, GifDisposal disposal, int delayMs = 100)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = color;
        }

        return new AnimationFrame(left, top, width, height, pixels, TimeSpan.FromMilliseconds(delayMs), disposal);
    }

    [Fact]
    public void Gif_FramesDrawAtTheirOffsets_OnTopOfWhatWasThere()
    {
        var clip = new AnimationClip(4, 4, [Frame(0, 0, 4, 4, Red, GifDisposal.Keep), Frame(1, 1, 2, 2, Green, GifDisposal.Keep)]);
        var composer = new GifComposer(clip);
        composer.MoveTo(0);
        Assert.Equal(Red, Pixel(composer.Canvas, 1, 1));

        composer.MoveTo(1);
        Assert.Equal(Green, Pixel(composer.Canvas, 1, 1));
        Assert.Equal(Green, Pixel(composer.Canvas, 2, 2));
        Assert.Equal(Red, Pixel(composer.Canvas, 0, 0)); // kept from the first frame
        Assert.Equal(Red, Pixel(composer.Canvas, 3, 3));
    }

    [Fact]
    public void Gif_TransparentPixels_LeaveTheCanvasShowing()
    {
        var hole = Frame(0, 0, 2, 1, Blue, GifDisposal.Keep);
        hole.Pixels[3] = 0; // the left pixel is transparent
        var clip = new AnimationClip(2, 1, [Frame(0, 0, 2, 1, Red, GifDisposal.Keep), hole]);
        var composer = new GifComposer(clip);
        composer.MoveTo(1);
        Assert.Equal(Red, Pixel(composer.Canvas, 0, 0));
        Assert.Equal(Blue, Pixel(composer.Canvas, 1, 0));
    }

    [Fact]
    public void Gif_RestoreToBackground_ClearsOnlyThatFramesRectangle()
    {
        var clip = new AnimationClip(4, 4,
        [
            Frame(0, 0, 4, 4, Red, GifDisposal.Keep),
            Frame(1, 1, 2, 2, Green, GifDisposal.Background),
            Frame(0, 0, 1, 1, Blue, GifDisposal.Keep),
        ]);
        var composer = new GifComposer(clip);
        composer.MoveTo(2);
        Assert.Equal(Clear, Pixel(composer.Canvas, 1, 1)); // the green rectangle went back to transparent
        Assert.Equal(Clear, Pixel(composer.Canvas, 2, 2));
        Assert.Equal(Red, Pixel(composer.Canvas, 3, 3)); // the rest is untouched
        Assert.Equal(Blue, Pixel(composer.Canvas, 0, 0));
    }

    [Fact]
    public void Gif_RestoreToPrevious_PutsBackTheCanvasFromBeforeTheFrame()
    {
        var clip = new AnimationClip(4, 4,
        [
            Frame(0, 0, 4, 4, Red, GifDisposal.Keep),
            Frame(0, 0, 4, 4, Green, GifDisposal.Previous),
            Frame(3, 3, 1, 1, Blue, GifDisposal.Keep),
        ]);
        var composer = new GifComposer(clip);
        composer.MoveTo(1);
        Assert.Equal(Green, Pixel(composer.Canvas, 0, 0));

        composer.MoveTo(2);
        Assert.Equal(Red, Pixel(composer.Canvas, 0, 0)); // green undone
        Assert.Equal(Blue, Pixel(composer.Canvas, 3, 3));
    }

    [Fact]
    public void Gif_FramesOutsideTheCanvas_AreClipped_AndGoingBackStartsOver()
    {
        var clip = new AnimationClip(2, 2, [Frame(-1, -1, 2, 2, Red, GifDisposal.Keep), Frame(1, 1, 5, 5, Green, GifDisposal.Keep)]);
        var composer = new GifComposer(clip);
        composer.MoveTo(1);
        Assert.Equal(Red, Pixel(composer.Canvas, 0, 0));
        Assert.Equal(Green, Pixel(composer.Canvas, 1, 1));
        Assert.Equal(Clear, Pixel(composer.Canvas, 1, 0));

        composer.MoveTo(0); // a new loop: the canvas is cleared first
        Assert.Equal(0, composer.Index);
        Assert.Equal(Clear, Pixel(composer.Canvas, 1, 1));
        composer.MoveTo(99);
        Assert.Equal(1, composer.Index);
    }

    [Fact]
    public void Gif_Composer_MatchesThePixelByPixelReference_OnEveryFrame()
    {
        // Frames of every disposal, with transparent holes, partly or wholly off the canvas, and two "restore to previous"
        // in a row: the row-by-row composer must give exactly the canvas the per-pixel one did.
        var seed = 0x2545F491u;
        byte Next()
        {
            seed ^= seed << 13;
            seed ^= seed >> 17;
            seed ^= seed << 5;
            return (byte)seed;
        }

        AnimationFrame Noise(int left, int top, int width, int height, GifDisposal disposal)
        {
            var pixels = new byte[width * height * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = Next();
                pixels[i + 1] = Next();
                pixels[i + 2] = Next();
                pixels[i + 3] = Next() % 3 == 0 ? (byte)0 : Next(); // about a third transparent, in runs and alone
            }

            return new AnimationFrame(left, top, width, height, pixels, TimeSpan.FromMilliseconds(100), disposal);
        }

        var clip = new AnimationClip(9, 7,
        [
            Noise(0, 0, 9, 7, GifDisposal.Keep),
            Noise(2, 1, 4, 3, GifDisposal.Previous),
            Noise(-2, -1, 5, 4, GifDisposal.Background),
            Noise(6, 4, 6, 6, GifDisposal.Previous),
            Noise(1, 2, 7, 3, GifDisposal.Previous),
            Noise(20, 20, 2, 2, GifDisposal.Previous), // off the canvas
            Noise(3, 0, 3, 7, GifDisposal.None),
            Noise(0, 3, 9, 2, GifDisposal.Background),
            Noise(-3, -3, 15, 13, GifDisposal.Keep),
            Noise(4, 4, 1, 1, GifDisposal.Previous),
        ]);

        var composer = new GifComposer(clip);
        var reference = new ReferenceComposer(clip);
        for (var pass = 0; pass < 2; pass++) // the second pass starts over, as a loop does
        {
            for (var i = 0; i < clip.Frames.Count; i++)
            {
                composer.MoveTo(i);
                reference.MoveTo(i);
                Assert.Equal(reference.Canvas, composer.Canvas.Pixels);
            }
        }

        composer.MoveTo(3); // a jump forward composes the frames in between
        reference.MoveTo(3);
        Assert.Equal(reference.Canvas, composer.Canvas.Pixels);
    }

    /// <summary>The composer as it was first written (a pixel at a time, the whole canvas saved), kept as the reference.</summary>
    private sealed class ReferenceComposer(AnimationClip clip)
    {
        private byte[]? _saved;
        private int _index = -1;

        // Sized on first use, not in an initializer: a primary-constructor parameter that is both captured and used in an
        // initializer is warning CS9124.
        public byte[] Canvas => _canvas ??= new byte[clip.Width * clip.Height * 4];

        private byte[]? _canvas;

        public void MoveTo(int index)
        {
            if (index < _index)
            {
                Array.Clear(Canvas);
                _saved = null;
                _index = -1;
            }

            while (_index < index)
            {
                if (_index >= 0)
                {
                    var done = clip.Frames[_index];
                    if (done.Disposal == GifDisposal.Background)
                    {
                        ForEachPixel(done, (canvas, _) => Array.Clear(Canvas, canvas, 4));
                    }
                    else if (done.Disposal == GifDisposal.Previous && _saved is not null)
                    {
                        Buffer.BlockCopy(_saved, 0, Canvas, 0, Canvas.Length);
                        _saved = null;
                    }
                }

                _index++;
                var frame = clip.Frames[_index];
                if (frame.Disposal == GifDisposal.Previous)
                {
                    _saved = (byte[])Canvas.Clone();
                }

                ForEachPixel(frame, (canvas, source) =>
                {
                    if (frame.Pixels[source + 3] != 0)
                    {
                        Buffer.BlockCopy(frame.Pixels, source, Canvas, canvas, 4);
                    }
                });
            }
        }

        private void ForEachPixel(AnimationFrame frame, Action<int, int> action)
        {
            var x0 = Math.Max(0, frame.Left);
            var y0 = Math.Max(0, frame.Top);
            var x1 = Math.Min(clip.Width, frame.Left + frame.Width);
            var y1 = Math.Min(clip.Height, frame.Top + frame.Height);
            for (var y = y0; y < y1; y++)
            {
                for (var x = x0; x < x1; x++)
                {
                    action((y * clip.Width * 4) + (x * 4), (((y - frame.Top) * frame.Width) + (x - frame.Left)) * 4);
                }
            }
        }
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(1, 100)]
    [InlineData(2, 20)]
    [InlineData(4, 40)]
    [InlineData(50, 500)]
    [InlineData(-3, 100)]
    public void Gif_Delays_UnderTwentyMilliseconds_PlayAtAHundred(int hundredths, int milliseconds) =>
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), AnimationTimeline.GifDelay(hundredths));

    [Fact]
    public void Timeline_FindsTheFrame_AndLoops()
    {
        var clip = new AnimationClip(1, 1,
        [
            Frame(0, 0, 1, 1, Red, GifDisposal.Keep, 100),
            Frame(0, 0, 1, 1, Green, GifDisposal.Keep, 50),
            Frame(0, 0, 1, 1, Blue, GifDisposal.Keep, 250),
        ]);
        Assert.Equal(TimeSpan.FromMilliseconds(400), clip.Duration);
        Assert.True(clip.IsAnimated);

        Assert.Equal((0, 0L, (TimeSpan?)TimeSpan.FromMilliseconds(100)), AnimationTimeline.At(clip, TimeSpan.Zero));
        Assert.Equal((1, 0L, (TimeSpan?)TimeSpan.FromMilliseconds(150)), AnimationTimeline.At(clip, TimeSpan.FromMilliseconds(100)));
        Assert.Equal((2, 0L, (TimeSpan?)TimeSpan.FromMilliseconds(400)), AnimationTimeline.At(clip, TimeSpan.FromMilliseconds(399)));
        Assert.Equal((0, 1L, (TimeSpan?)TimeSpan.FromMilliseconds(500)), AnimationTimeline.At(clip, TimeSpan.FromMilliseconds(400)));
        Assert.Equal((1, 2L, (TimeSpan?)TimeSpan.FromMilliseconds(950)), AnimationTimeline.At(clip, TimeSpan.FromMilliseconds(920)));
        Assert.Equal(0, AnimationTimeline.At(clip, TimeSpan.FromSeconds(-1)).Index);

        var still = AnimationClip.Still(new BgraImage(2, 2));
        Assert.False(still.IsAnimated);
        Assert.Equal((0, 0L, (TimeSpan?)null), AnimationTimeline.At(still, TimeSpan.FromSeconds(10)));
    }

    // ---- Pacing -----------------------------------------------------------------------------------------------------

    /// <summary>Runs a pacer on a manual clock in 1 ms steps, as the player does; returns the send times.</summary>
    private static List<TimeSpan> Run(FramePacer pacer, TimeSpan length, Func<TimeSpan, long> version)
    {
        var sent = new List<TimeSpan>();
        for (var now = TimeSpan.Zero; now < length; now += TimeSpan.FromMilliseconds(1))
        {
            if (pacer.ShouldSend(now, version(now)))
            {
                sent.Add(now);
            }
        }

        return sent;
    }

    [Fact]
    public void Pacer_ContentFasterThanTheCap_IsSentAtTheCap()
    {
        var pacer = new FramePacer(24, TimeSpan.FromSeconds(5));
        var sent = Run(pacer, TimeSpan.FromSeconds(10), now => (long)now.TotalMilliseconds / 10); // 100 changes a second
        Assert.InRange(sent.Count, 239, 241);
        Assert.All(sent.Zip(sent.Skip(1)), pair => Assert.True(pair.Second - pair.First >= TimeSpan.FromMilliseconds(41)));
    }

    [Fact]
    public void Pacer_ContentSlowerThanTheCap_IsSentAtEachChange()
    {
        var pacer = new FramePacer(24, TimeSpan.FromSeconds(5));
        var sent = Run(pacer, TimeSpan.FromSeconds(1), now => (long)now.TotalMilliseconds / 100); // a GIF at 10 frames a second
        Assert.Equal(Enumerable.Range(0, 10).Select(i => TimeSpan.FromMilliseconds(i * 100)), sent);
    }

    [Fact]
    public void Pacer_AStillPicture_IsSentAgainEveryFiveSeconds()
    {
        var pacer = new FramePacer(24, TimeSpan.FromSeconds(5));
        var sent = Run(pacer, TimeSpan.FromSeconds(16), _ => 1);
        Assert.Equal(new[] { TimeSpan.Zero, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15) }, sent);
    }

    [Fact]
    public void Pacer_StaysOnItsGrid_WhenTheTimerWakesLate()
    {
        // The player wakes on a 15.6 ms system tick: frames at 30 a second come out at 30 a second on average.
        var pacer = new FramePacer(30, TimeSpan.FromSeconds(5));
        var sent = 0;
        long version = 0;
        for (var tick = 0; tick < 640; tick++) // 10 s
        {
            var now = TimeSpan.FromTicks(tick * 156_250L);
            if (pacer.ShouldSend(now, ++version))
            {
                sent++;
            }
        }

        Assert.InRange(sent, 290, 301);
    }

    [Fact]
    public void Pacer_NextCheck_WaitsForTheSlot_TheChange_OrTheKeepAlive()
    {
        var pacer = new FramePacer(20, TimeSpan.FromSeconds(5)); // 50 ms slots
        Assert.Equal(TimeSpan.Zero, pacer.NextCheck(TimeSpan.Zero, 0, null)); // nothing sent yet
        Assert.True(pacer.ShouldSend(TimeSpan.Zero, 1));

        Assert.Equal(TimeSpan.FromMilliseconds(50), pacer.NextCheck(TimeSpan.FromMilliseconds(10), 2, null)); // changed: next slot
        Assert.Equal(TimeSpan.FromMilliseconds(200), pacer.NextCheck(TimeSpan.FromMilliseconds(10), 1, TimeSpan.FromMilliseconds(200)));
        Assert.Equal(TimeSpan.FromMilliseconds(50), pacer.NextCheck(TimeSpan.FromMilliseconds(10), 1, TimeSpan.FromMilliseconds(20)));
        Assert.Equal(TimeSpan.FromSeconds(5), pacer.NextCheck(TimeSpan.FromMilliseconds(10), 1, null)); // still: keep-alive
        Assert.Equal(TimeSpan.FromSeconds(5), pacer.NextCheck(TimeSpan.FromMilliseconds(10), 1, TimeSpan.FromSeconds(60)));
        Assert.Equal(TimeSpan.FromSeconds(6), pacer.NextCheck(TimeSpan.FromSeconds(6), 1, null)); // overdue: now

        pacer.Reset();
        Assert.True(pacer.ShouldSend(TimeSpan.FromMilliseconds(11), 1)); // after a reset the next frame goes at once
    }

    [Fact]
    public void Pacer_ADashboardWithAGif_IsSentWhenAFrameIsShown_NotOnEveryCheck()
    {
        // The cooler screen checks a dashboard with a GIF every 5 ms; its readings refresh every 2 s.
        var refresh = TimeSpan.FromSeconds(2);
        var moving = new FramePacer(30, TimeSpan.FromSeconds(5));
        var still = new FramePacer(30, TimeSpan.FromSeconds(5));
        var sentMoving = 0;
        var sentStill = 0;
        for (var ms = 0; ms < 10_000; ms += 5)
        {
            var now = TimeSpan.FromMilliseconds(ms);
            if (moving.ShouldSend(now, FramePacer.ContentVersion(ms / 125, now, refresh))) // a GIF at 8 frames a second
            {
                sentMoving++;
            }

            if (still.ShouldSend(now, FramePacer.ContentVersion(1, now, refresh))) // its GIF shows one frame
            {
                sentStill++;
            }
        }

        Assert.Equal(80, sentMoving); // each GIF frame once (the readings' refresh falls on a GIF frame here), not 300
        Assert.Equal(5, sentStill); // 0, 2, 4, 6 and 8 s
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(24, 24)]
    [InlineData(31, 30)]
    public void Pacer_ClampsTheRate(int asked, int used) => Assert.Equal(used, new FramePacer(asked, TimeSpan.FromSeconds(5)).MaxFramesPerSecond);

    [Fact]
    public void FrameRateMeter_CountsTheLastTwoSeconds()
    {
        var meter = new FrameRateMeter();
        Assert.Equal(0, meter.FramesPerSecond(TimeSpan.Zero));
        for (var i = 0; i <= 96; i++)
        {
            meter.Add(TimeSpan.FromMilliseconds(i * 1000.0 / 24)); // 4 s at 24 a second
        }

        Assert.Equal(24, meter.FramesPerSecond(TimeSpan.FromSeconds(4)), 1);
        Assert.Equal(0, meter.FramesPerSecond(TimeSpan.FromSeconds(10))); // nothing for a while
    }

    // ---- Screen layouts and the built-in cooler screen dashboard ----------------------------------------------------

    [Fact]
    public void ScreenGrid_ForTheGa2Lcd_IsSixColumnsByElevenRows()
    {
        var grid = ScreenLayoutGrid.For(480, 480);
        Assert.Equal(new ScreenLayoutGrid(6, 11), grid);
        Assert.Equal((504, 516), (grid.WidthPx, grid.HeightPx));
        Assert.InRange(grid.WidthPx / (double)grid.HeightPx, 0.97, 1.03); // square within 3 %

        var wide = ScreenLayoutGrid.For(320, 240);
        Assert.InRange(wide.WidthPx / (double)wide.HeightPx, 4 / 3.0 * 0.9, 4 / 3.0 * 1.1);
    }

    [Fact]
    public void ScreenGrid_Contains_OnlyTilesInsideTheArea()
    {
        var grid = ScreenLayoutGrid.For(480, 480);
        Assert.True(grid.Contains([]));
        Assert.True(grid.Contains([new TileSpec { Col = 0, Row = 0, ColSpan = 6, RowSpan = 11 }]));
        Assert.False(grid.Contains([new TileSpec { Col = 3, Row = 0, ColSpan = 4, RowSpan = 2 }]));
        Assert.False(grid.Contains([new TileSpec { Col = 0, Row = 10, ColSpan = 2, RowSpan = 2 }]));
    }

    [Theory]
    [InlineData(6, 5)] // CPU, across the top
    [InlineData(3, 3)] // GPU and coolant side by side
    [InlineData(6, 3)] // pump, across the bottom
    [InlineData(6, 11)] // a single reading
    public void ScreenTileText_OnTheGa2Lcd_LabelsAreReadable(int columns, int rows)
    {
        var grid = ScreenLayoutGrid.For(480, 480);
        var scale = Math.Min(480 * 0.92 / grid.WidthPx, 480 * 0.92 / grid.HeightPx); // 4 % kept free at each edge

        var text = ScreenTileText.For(columns, rows, hasTitle: true, showMinMax: false);
        Assert.InRange(text.Label * scale, 24, 32);
        Assert.True(text.Number >= text.Label * 1.3);
        Assert.InRange(text.Number * scale, 32, 180);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void ScreenTileText_MinMaxLine_FitsAcrossATallTile(int columns)
    {
        const double monoCharacter = 0.59; // Cascadia Mono, as a share of the size
        var width = (columns * GridLayout.ColumnPitchPx) - GridLayout.GapPx - 34;
        Assert.True("min 1,791 RPM · max 3,582 RPM".Length * monoCharacter * ScreenTileText.For(columns, 6, true, true).MinMax <= width);
    }

    [Fact]
    public void ScreenTileText_FitsItsTile()
    {
        for (var columns = 2; columns <= 12; columns++)
        {
            for (var rows = 3; rows <= 12; rows++)
            {
                foreach (var (title, minMax) in new[] { (true, false), (false, false), (true, true) })
                {
                    var t = ScreenTileText.For(columns, rows, title, minMax);
                    var used = 28 + 8 // the widest padding and bar of the skins
                        + (title ? (t.Label * ScreenTileText.TextLine) + ScreenTileText.TitleGap : 0)
                        + t.NumberHeight + ScreenTileText.BarGap
                        + (minMax ? (t.MinMax * ScreenTileText.TextLine) + ScreenTileText.MinMaxGap : 0);
                    var height = (rows * GridLayout.RowPitchPx) - GridLayout.GapPx;
                    Assert.True(used <= height + 2, $"{columns} x {rows}, title {title}, min/max {minMax}: {used} of {height}");
                }
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void CoolerLayout_Arrange_CoversTheWholeScreen_WithoutOverlaps(int count)
    {
        var grid = ScreenLayoutGrid.For(480, 480);
        var cells = CoolerScreenLayout.Arrange(count, grid);
        Assert.Equal(count, cells.Count);
        Assert.Equal(count == 0 ? 0 : grid.Columns * grid.Rows, cells.Sum(c => c.ColSpan * c.RowSpan));
        for (var i = 0; i < cells.Count; i++)
        {
            Assert.True(cells[i].Col >= 0 && cells[i].Row >= 0 && cells[i].Right <= grid.Columns && cells[i].Bottom <= grid.Rows, $"{cells[i]}");
            var (minCols, minRows) = TileSpec.MinimumSize(WidgetType.BigNumber);
            Assert.True(cells[i].ColSpan >= minCols && cells[i].RowSpan >= minRows, $"{cells[i]}");
            for (var j = i + 1; j < cells.Count; j++)
            {
                Assert.False(cells[i].Overlaps(cells[j]), $"{cells[i]} / {cells[j]}");
            }
        }

        if (count > 1)
        {
            Assert.True(cells[0].ColSpan * cells[0].RowSpan > cells[1].ColSpan * cells[1].RowSpan); // the first is the biggest
        }
    }

    private static ScreenSensor Sensor(string id, string hardware, HardwareKind hardwareKind, SensorKind kind, string name, bool advanced = false) =>
        new(id, hardware, hardwareKind, kind, name, advanced);

    [Fact]
    public void CoolerLayout_Picks_CpuGpuCoolantAndPump_ByOriginalName()
    {
        List<ScreenSensor> sensors =
        [
            Sensor("cpu-core", "cpu", HardwareKind.Cpu, SensorKind.Temperature, "Core #1"),
            Sensor("cpu-pkg", "cpu", HardwareKind.Cpu, SensorKind.Temperature, "CPU Package"),
            Sensor("igpu", "igpu", HardwareKind.Gpu, SensorKind.Load, "D3D 3D"),
            Sensor("gpu-hot", "dgpu", HardwareKind.Gpu, SensorKind.Temperature, "GPU Hot Spot"),
            Sensor("gpu-core", "dgpu", HardwareKind.Gpu, SensorKind.Temperature, "GPU Core"),
            Sensor("other-pump", "mb", HardwareKind.SuperIo, SensorKind.Fan, "Pump Fan"),
            Sensor("coolant", "lianli:/LianLi/0", HardwareKind.Cooler, SensorKind.Temperature, "Coolant"),
            Sensor("pump", "lianli:/LianLi/0", HardwareKind.Cooler, SensorKind.Fan, "Pump"),
        ];

        var picks = CoolerScreenLayout.Pick(sensors, "lianli:/LianLi/0");
        Assert.Equal("cpu-pkg", picks.Cpu?.Id);
        Assert.Equal("gpu-core", picks.Gpu?.Id); // the discrete GPU (it has a temperature), by name
        Assert.Equal("coolant", picks.Coolant?.Id);
        Assert.Equal("pump", picks.Pump?.Id); // the cooler's own pump beats the board's pump header

        var elsewhere = CoolerScreenLayout.Pick(sensors, "lianli:/LianLi/9");
        Assert.Equal("other-pump", elsewhere.Pump?.Id); // no such cooler: any pump
        Assert.Equal("coolant", elsewhere.Coolant?.Id); // any coolant
    }

    [Theory]
    [InlineData("Coolant", true)]
    [InlineData("Liquid Temperature", true)]
    [InlineData("Internal Water", true)]
    [InlineData("Pump Motor", false)]
    [InlineData("Temperature #1", false)]
    public void CoolerLayout_Coolant_OnlyByName(string name, bool isCoolant)
    {
        ScreenSensor[] sensors = [Sensor("board", "c", HardwareKind.Cooler, SensorKind.Temperature, "Controller"), Sensor("t", "c", HardwareKind.Cooler, SensorKind.Temperature, name)];
        Assert.Equal(isCoolant ? "t" : null, CoolerScreenLayout.Pick(sensors, "c").Coolant?.Id);
        Assert.Equal(isCoolant ? "t" : null, CoolerScreenLayout.Pick(sensors, null).Coolant?.Id);
    }

    [Fact]
    public void CoolerLayout_Create_IsAScreenLayout_WithTheCpuBiggest()
    {
        var cpu = Sensor("cpu", "cpu", HardwareKind.Cpu, SensorKind.Temperature, "CPU Package");
        var pump = Sensor("pump", "c", HardwareKind.Cooler, SensorKind.Fan, "Pump");
        var doc = CoolerScreenLayout.Create(new CoolerScreenPicks(cpu, null, null, pump), 480, 480);

        Assert.Equal("Cooler screen", doc.Name);
        Assert.Equal(480, doc.Screen?.Width);
        Assert.Equal(480, doc.Screen?.Height);
        Assert.Equal(2, doc.Tiles.Count);
        Assert.Equal(new[] { "cpu" }, doc.Tiles[0].Sensors);
        Assert.Equal("CPU package", doc.Tiles[0].Title);
        Assert.Equal("Pump", doc.Tiles[1].Title);
        Assert.All(doc.Tiles, t => Assert.False(t.ShowMinMax));
        Assert.True(ScreenLayoutGrid.For(480, 480).Contains(doc.Tiles));
        Assert.True(doc.Tiles[0].RowSpan >= doc.Tiles[1].RowSpan);

        var none = CoolerScreenLayout.Create(new CoolerScreenPicks(null, null, null, null), 480, 480);
        Assert.Empty(none.Tiles);
    }

    // ---- Dashboard files: backgrounds, screen layouts, picture tiles ------------------------------------------------

    [Fact]
    public void Dashboard_RoundTripsBackgroundScreenAndPictureTiles()
    {
        var doc = new DashboardDocument
        {
            Name = "Cooler",
            Background = new DashboardBackground { Path = @"C:\b.gif", Fit = ImageFit.Fit, Opacity = 0.5 },
            Screen = new DashboardScreen { Width = 480, Height = 480 },
            Tiles = [new TileSpec { Type = WidgetType.Image, Media = @"C:\a.png", Fit = ImageFit.Fit, Opacity = 0.8, ColSpan = 4, RowSpan = 4 }],
        };

        var json = DashboardRepository.Serialize(doc);
        Assert.Contains("\"Image\"", json, StringComparison.Ordinal); // the widget by name
        var loaded = DashboardRepository.Deserialize(json)!;
        Assert.Equal(@"C:\b.gif", loaded.Background?.Path);
        Assert.Equal(ImageFit.Fit, loaded.Background?.Fit);
        Assert.Equal(0.5, loaded.Background?.Opacity);
        Assert.Equal(480, loaded.Screen?.Width);
        var tile = Assert.Single(loaded.Tiles);
        Assert.Equal(WidgetType.Image, tile.Type);
        Assert.Equal(@"C:\a.png", tile.Media);
        Assert.Equal(ImageFit.Fit, tile.Fit);
        Assert.Equal(0.8, tile.Opacity);

        var copy = loaded.Clone("Copy");
        Assert.NotSame(loaded.Background, copy.Background);
        Assert.Equal(@"C:\b.gif", copy.Background?.Path);
        Assert.Equal(480, copy.Screen?.Height);
        Assert.Equal(@"C:\a.png", copy.Tiles[0].Media);
        Assert.Equal(0.8, copy.Tiles[0].Opacity);
    }

    [Fact]
    public void Dashboard_Deserialize_RepairsBackgroundScreenAndOpacity()
    {
        var json = """
            {"name":"x","background":{"path":"  ","opacity":3},"screen":{"width":0,"height":480},
             "tiles":[{"type":"Image","media":"","opacity":-1,"colSpan":4,"rowSpan":4}]}
            """;
        var doc = DashboardRepository.Deserialize(json)!;
        Assert.Null(doc.Background); // no picture: no background
        Assert.Null(doc.Screen); // not a screen size
        Assert.Null(doc.Tiles[0].Media);
        Assert.Equal(DashboardBackground.MinOpacity, doc.Tiles[0].Opacity);

        var dim = DashboardRepository.Deserialize("""{"name":"x","background":{"path":"C:\\a.png","opacity":7}}""")!;
        Assert.Equal(1, dim.Background?.Opacity);
        Assert.Null(DashboardRepository.Deserialize("""{"name":"x"}""")!.Screen); // ordinary dashboards stay ordinary
    }

    [Fact]
    public void Dashboard_Deserialize_DropsPicturesThatArentOnALocalDrive()
    {
        // A shared or restored dashboard is untrusted: opening \\server\share\… would sign in to that server.
        var json = """
            {"name":"x","background":{"path":"\\\\evil\\share\\b.gif"},
             "tiles":[{"type":"Image","media":"\\\\evil\\share\\a.png","colSpan":4,"rowSpan":4},
                      {"type":"Image","media":"relative.png","colSpan":4,"rowSpan":4},
                      {"type":"Image","media":"C:\\a.png","colSpan":4,"rowSpan":4}]}
            """;
        var doc = DashboardRepository.Deserialize(json)!;
        Assert.Null(doc.Background);
        Assert.Null(doc.Tiles[0].Media);
        Assert.Null(doc.Tiles[1].Media);
        Assert.Equal(@"C:\a.png", doc.Tiles[2].Media);
    }

    [Fact]
    public void FindFreeSpot_StaysInsideAScreenLayoutsColumns()
    {
        var tiles = new List<TileSpec> { new() { Col = 0, Row = 0, ColSpan = 6, RowSpan = 4 } };
        Assert.Equal((0, 4), GridLayout.FindFreeSpot(tiles, 3, 3, 6));
        Assert.Equal((6, 0), GridLayout.FindFreeSpot(tiles, 3, 3));
        Assert.Equal((0, 4), GridLayout.FindFreeSpot(tiles, 12, 3, 6)); // too wide: as wide as the layout
    }

    // ---- Helpers ----------------------------------------------------------------------------------------------------

    private static BgraImage Solid(int width, int height, byte b, byte g, byte r, byte a)
    {
        var image = new BgraImage(width, height);
        for (var i = 0; i < image.Pixels.Length; i += 4)
        {
            (image.Pixels[i], image.Pixels[i + 1], image.Pixels[i + 2], image.Pixels[i + 3]) = (b, g, r, a);
        }

        return image;
    }

    /// <summary>Every pixel different: B = x, G = y, R = 100, A = 255.</summary>
    private static BgraImage Numbered(int width, int height)
    {
        var image = new BgraImage(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * image.Stride) + (x * 4);
                (image.Pixels[i], image.Pixels[i + 1], image.Pixels[i + 2], image.Pixels[i + 3]) = ((byte)x, (byte)y, 100, 255);
            }
        }

        return image;
    }

    private static (byte B, byte G, byte R, byte A) Bgra(int b, int g, int r, int a) => ((byte)b, (byte)g, (byte)r, (byte)a);

    private static (byte B, byte G, byte R, byte A) Pixel(BgraImage image, int x, int y)
    {
        var i = (y * image.Stride) + (x * 4);
        return (image.Pixels[i], image.Pixels[i + 1], image.Pixels[i + 2], image.Pixels[i + 3]);
    }
}
