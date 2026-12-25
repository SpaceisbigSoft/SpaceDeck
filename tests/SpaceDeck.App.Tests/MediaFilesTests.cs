using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SpaceDeck.App.Services.Media;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.Tests;

/// <summary>Real picture, GIF and video files through Windows' decoders, and what shows at which moment. No waiting: the time is given.</summary>
public sealed class MediaFilesTests : IDisposable
{
    /// <summary>64 × 64, H.264, ten frames a second: red, green, blue. Made with ffmpeg.</summary>
    private const string ThreeFrameVideo =
        "AAAAIGZ0eXBpc29tAAACAGlzb21pc28yYXZjMW1wNDEAAAMxbW9vdgAAAGxtdmhkAAAAAAAAAAAAAAAAAAAD6AAAASwAAQAAAQAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAlt0cmFrAAAAXHRraGQAAAADAAAAAAAAAAAAAAABAAAAAAAAASwAAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAABAAAAAAEAAAABAAAAAAAAkZWR0cwAAABxlbHN0AAAAAAAAAAEAAAEsAAAAAAABAAAAAAHTbWRpYQAAACBtZGhkAAAAAAAAAAAAAAAAAAAoAAAADABVxAAAAAAALWhkbHIAAAAAAAAAAHZpZGUAAAAAAAAAAAAAAABWaWRlb0hhbmRsZXIAAAABfm1pbmYAAAAUdm1oZAAAAAEAAAAAAAAAAAAAACRkaW5mAAAAHGRyZWYAAAAAAAAAAQAAAAx1cmwgAAAAAQAAAT5zdGJsAAAAunN0c2QAAAAAAAAAAQAAAKphdmMxAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAEAAQABIAAAASAAAAAAAAAABFUxhdmM2MC4zMS4xMDIgbGlieDI2NAAAAAAAAAAAAAAAGP//AAAAMGF2Y0MBQsAK/+EAGGdCwAqmERCbARAAAAMAEAAAAwFA8SJhGAEABWjIQjLIAAAAEHBhc3AAAAABAAAAAQAAABRidHJ0AAAAAAAAC5AAAAuQAAAAGHN0dHMAAAAAAAAAAQAAAAMAAAQAAAAAFHN0c3MAAAAAAAAAAQAAAAEAAAAcc3RzYwAAAAAAAAABAAAAAQAAAAMAAAABAAAAIHN0c3oAAAAAAAAAAAAAAAMAAAAjAAAAKQAAACMAAAAUc3RjbwAAAAAAAAABAAADYQAAAGJ1ZHRhAAAAWm1ldGEAAAAAAAAAIWhkbHIAAAAAAAAAAG1kaXJhcHBsAAAAAAAAAAAAAAAALWlsc3QAAAAlqXRvbwAAAB1kYXRhAAAAAQAAAABMYXZmNjAuMTYuMTAxAAAACGZyZWUAAAB3bWRhdAAAAB9liIICPiMUAATO44AAjKxwABTwvvvrrrrrrrrrrrrwAAAAJUGaHAR+NxQABEUjgACZvHAAFCHE+J8T5/P5/P5/P5/P5/P5/P4AAAAfQYiICPiMUAAWFY4AAp4RwABCrvvvrrrrrrrrrrrrwA==";

    private readonly string _folder = Directory.CreateTempSubdirectory("SpaceDeck.App.Tests.").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    private string FileOf(string name, byte[] content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>The colour in the middle, in a word; "" for a transparent one.</summary>
    private static string Colour(BgraImage image, bool isOpaque = false)
    {
        var at = ((image.Height / 2) * image.Stride) + ((image.Width / 2) * 4);
        var (b, g, r, a) = (image.Pixels[at], image.Pixels[at + 1], image.Pixels[at + 2], image.Pixels[at + 3]);
        return a == 0 && !isOpaque ? "" : r > 150 && g < 100 && b < 100 ? "red" : g > 150 && r < 100 && b < 100 ? "green" : b > 150 && r < 100 && g < 100 ? "blue" : $"{r},{g},{b}";
    }

    // ---- Pictures ---------------------------------------------------------------------------------------------------

    [Fact]
    public void APicture_KeepsItsPixels()
    {
        var clip = MediaDecoder.Load(FileOf("red.png", TestMedia.Png(3, 2, Colors.Red)));

        Assert.Equal((3, 2, false), (clip.Width, clip.Height, clip.IsAnimated));
        Assert.Equal([0, 0, 255, 255], clip.Frames[0].Pixels[..4]);
    }

    [Theory]
    [InlineData(2048, 512, 1024, 256)]
    [InlineData(512, 2048, 256, 1024)]
    [InlineData(1024, 512, 1024, 512)] // just small enough
    public void ALargePicture_IsShrunk_InItsShape(int width, int height, int shownWidth, int shownHeight)
    {
        var clip = MediaDecoder.Load(FileOf("large.png", TestMedia.Png(width, height, Colors.Blue)));

        Assert.Equal((shownWidth, shownHeight), (clip.Width, clip.Height));
        Assert.Equal("blue", Colour(new ClipContent(clip).Picture));
    }

    [Theory]
    [InlineData("empty.png")]
    [InlineData("text.png", "not a picture at all")]
    [InlineData("text.gif", "GIF, or so it says")]
    public void AFileThatIsNoPicture_IsRefused(string name, string content = "") =>
        Assert.ThrowsAny<Exception>(() => MediaDecoder.Load(FileOf(name, System.Text.Encoding.ASCII.GetBytes(content))));

    [Fact]
    public void AFileInUseOrGone_IsAnIOException()
    {
        var path = FileOf("red.png", TestMedia.Png(2, 2, Colors.Red));
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => MediaDecoder.Load(path));
        }

        Assert.ThrowsAny<IOException>(() => MediaDecoder.Load(Path.Combine(_folder, "gone.png")));
    }

    // ---- GIFs -------------------------------------------------------------------------------------------------------

    [Fact]
    public void AGif_KeepsItsFramesPlacesAndTimes()
    {
        var clip = MediaDecoder.Load(FileOf("loop.gif", TestMedia.Gif(6, 4,
            new(0, 0, 6, 4, TestMedia.Red, Delay: 20),
            new(1, 2, 3, 2, TestMedia.Green, Delay: 1, Disposal: 2),
            new(0, 0, 6, 4, TestMedia.Blue, Delay: 5, Disposal: 3))));

        Assert.Equal((6, 4, true), (clip.Width, clip.Height, clip.IsAnimated));
        Assert.Equal([Ms(200), Ms(100), Ms(50)], clip.Frames.Select(f => f.Delay)); // 10 ms is played at 100, as browsers do
        Assert.Equal([GifDisposal.Keep, GifDisposal.Background, GifDisposal.Previous], clip.Frames.Select(f => f.Disposal));
        var small = clip.Frames[1];
        Assert.Equal((1, 2, 3, 2), (small.Left, small.Top, small.Width, small.Height));
        Assert.Equal([0, 255, 0, 255], small.Pixels[..4]);
    }

    [Fact]
    public void AGif_PlaysByTheClock_AndLoops()
    {
        using var content = new ClipContent(MediaDecoder.Load(FileOf("loop.gif", TwoColours)));
        Assert.True(content.IsAnimated);

        (string, TimeSpan?) At(double ms)
        {
            content.Seek(Ms(ms));
            return (Colour(content.Picture), content.NextChange);
        }

        Assert.Equal(("red", Ms(200)), At(0));
        var version = content.Version;
        Assert.Equal(("red", Ms(200)), At(199));
        Assert.Equal(version, content.Version); // the same picture isn't sent again
        Assert.Equal(("green", Ms(500)), At(200));
        Assert.NotEqual(version, content.Version);
        Assert.Equal(("red", Ms(700)), At(500));
        Assert.NotEqual(version, content.Version); // the same frame of the next round is a new picture
        Assert.Equal(("green", Ms(3_600_500)), At(3_600_499)); // after the PC slept: at once where it would be
    }

    /// <summary>Red for 200 ms, green for 300 ms.</summary>
    private static byte[] TwoColours => TestMedia.Gif(4, 4, new(0, 0, 4, 4, TestMedia.Red, Delay: 20), new(0, 0, 4, 4, TestMedia.Green, Delay: 30));

    // ---- The shared cache -------------------------------------------------------------------------------------------

    [Fact]
    public async Task AFile_IsDecodedOnce_UntilItChanges()
    {
        var path = FileOf("shown.gif", TwoColours);
        var first = MediaCache.LoadAsync(path);
        Assert.Same(first, MediaCache.LoadAsync(path.ToUpperInvariant()));
        Assert.True((await first).IsAnimated);
        Assert.True(MediaCache.IsAnimated(path));

        File.WriteAllBytes(path, TestMedia.Png(5, 5, Colors.Blue)); // another picture under the same name
        var second = await MediaCache.LoadAsync(path);
        Assert.Equal((5, false), (second.Width, second.IsAnimated));
        Assert.False(MediaCache.IsAnimated(path));
    }

    [Fact]
    public async Task ABrokenFile_DoesNotAnimate_AndWorksOnceItIsReplaced()
    {
        var path = FileOf("broken.gif", [1, 2, 3]);
        await Assert.ThrowsAnyAsync<Exception>(() => MediaCache.LoadAsync(path));
        Assert.False(MediaCache.IsAnimated(path));

        File.WriteAllBytes(path, TwoColours);
        Assert.True((await MediaCache.LoadAsync(path)).IsAnimated);
        Assert.True(MediaCache.IsAnimated(path));
    }

    // ---- Slideshow --------------------------------------------------------------------------------------------------

    [Fact]
    public void ASlideshow_SkipsABrokenPicture_AndPlaysItsGifs()
    {
        using var content = new SlideshowContent(
            [FileOf("1.png", TestMedia.Png(4, 4, Colors.Blue)), FileOf("2.png", [9, 9, 9]), FileOf("3.gif", TwoColours)], TimeSpan.FromSeconds(5));

        content.Seek(TimeSpan.Zero);
        Assert.Equal(("blue", false, null, Ms(5000)), (Colour(content.Picture), content.IsAnimated, content.LastError, content.NextChange));

        content.Seek(Ms(5000));
        Assert.Equal(("", false, Ms(10_000)), (Colour(content.Picture), content.IsAnimated, content.NextChange)); // the background shows
        Assert.StartsWith("2.png", content.LastError, StringComparison.Ordinal);

        content.Seek(Ms(10_100));
        Assert.Equal(("red", true, null, Ms(10_200)), (Colour(content.Picture), content.IsAnimated, content.LastError, content.NextChange));
        content.Seek(Ms(14_900)); // its round ends with the slide
        Assert.Equal(("green", Ms(15_000)), (Colour(content.Picture), content.NextChange));

        content.Seek(Ms(15_000));
        Assert.Equal(("blue", Ms(20_000)), (Colour(content.Picture), content.NextChange));
    }

    // ---- Videos -----------------------------------------------------------------------------------------------------

    [Fact]
    public void AFileThatIsNoVideo_IsAnIOException()
    {
        Assert.ThrowsAny<IOException>(() => new VideoContent(FileOf("text.mp4", "not a video at all"u8.ToArray()), 480));
        Assert.ThrowsAny<IOException>(() => new VideoContent(FileOf("cut.mp4", Convert.FromBase64String(ThreeFrameVideo)[..400]), 480));
        Assert.ThrowsAny<IOException>(() => new VideoContent(Path.Combine(_folder, "gone.mp4"), 480));
    }

    [Fact]
    public void AVideo_PlaysByTheClock_Loops_AndCatchesUpInSmallSteps()
    {
        VideoContent content;
        try
        {
            content = new VideoContent(FileOf("three.mp4", Convert.FromBase64String(ThreeFrameVideo)), 480);
        }
        catch (IOException ex) when (ex.InnerException is DllNotFoundException)
        {
            return; // a Windows N without the Media Feature Pack
        }

        using (content)
        {
            string At(double ms)
            {
                content.Seek(Ms(ms));
                return Colour(content.Picture, isOpaque: true);
            }

            Assert.Equal((64, 64, true), (content.Picture.Width, content.Picture.Height, content.IsAnimated));
            var version = content.Version;
            Assert.Equal("red", At(50)); // between the changes: Windows may round the frames' times
            Assert.Equal(version, content.Version);
            Assert.InRange(content.NextChange!.Value, Ms(99), Ms(101));
            Assert.Equal("green", At(150));
            Assert.Equal("blue", At(250));
            Assert.InRange(content.NextChange!.Value, Ms(299), Ms(301)); // the last frame is shown as long as the others
            Assert.Equal("red", At(350));
            Assert.Equal("green", At(450));
            Assert.Equal(version + 4, content.Version);

            // After the PC slept, a whole minute is due: a few frames at a time, never the player's thread for long.
            version = content.Version;
            content.Seek(TimeSpan.FromMinutes(1));
            Assert.InRange(content.Version - version, 1, 30);
            Assert.NotNull(content.NextChange);
        }
    }
}

/// <summary>Small picture files made in the tests.</summary>
internal static class TestMedia
{
    /// <summary>Indexes of the GIFs' colours.</summary>
    public const int Red = 1, Green = 2, Blue = 3;

    /// <param name="Delay">In hundredths of a second, as the file keeps it.</param>
    /// <param name="Disposal">1 keep, 2 background, 3 previous.</param>
    public sealed record GifFrame(int Left, int Top, int Width, int Height, int Colour, int Delay, int Disposal = 1);

    public static byte[] Png(int width, int height, Color colour)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (colour.B, colour.G, colour.R, 255);
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>A looping GIF of plain rectangles. By hand: WPF's encoder writes neither times nor places.</summary>
    public static byte[] Gif(int width, int height, params GifFrame[] frames)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("GIF89a"u8);
        writer.Write((ushort)width);
        writer.Write((ushort)height);
        writer.Write([0xF1, 0, 0]); // four colours
        writer.Write([0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255]); // black, red, green, blue
        writer.Write([0x21, 0xFF, 11]);
        writer.Write("NETSCAPE2.0"u8);
        writer.Write([3, 1, 0, 0, 0]);
        foreach (var frame in frames)
        {
            writer.Write([0x21, 0xF9, 4, (byte)(frame.Disposal << 2)]);
            writer.Write((ushort)frame.Delay);
            writer.Write([0, 0, 0x2C]);
            writer.Write((ushort)frame.Left);
            writer.Write((ushort)frame.Top);
            writer.Write((ushort)frame.Width);
            writer.Write((ushort)frame.Height);
            writer.Write([0, 2]);
            var data = Pixels(frame.Width * frame.Height, frame.Colour);
            for (var at = 0; at < data.Length; at += 255)
            {
                var block = data[at..Math.Min(data.Length, at + 255)];
                writer.Write((byte)block.Length);
                writer.Write(block);
            }

            writer.Write((byte)0);
        }

        writer.Write((byte)0x3B);
        return stream.ToArray();
    }

    /// <summary>LZW without compression: the table is cleared before it grows past codes of three bits.</summary>
    private static byte[] Pixels(int count, int colour)
    {
        const int Clear = 4, End = 5;
        var codes = new List<int>();
        for (var i = 0; i < count; i++)
        {
            if (i % 2 == 0)
            {
                codes.Add(Clear);
            }

            codes.Add(colour);
        }

        codes.Add(End);
        var bytes = new byte[((codes.Count * 3) + 7) / 8];
        for (var bit = 0; bit < codes.Count * 3; bit++)
        {
            bytes[bit / 8] |= (byte)(((codes[bit / 3] >> (bit % 3)) & 1) << (bit % 8));
        }

        return bytes;
    }
}
