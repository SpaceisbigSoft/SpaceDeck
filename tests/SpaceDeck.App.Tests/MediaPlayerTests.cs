using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services.Media;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.Tests;

/// <summary>The cooler screen's player and the picture on a tile, from the file to what is shown. The frames go to the test, not to a cooler.</summary>
public sealed class MediaPlayerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("SpaceDeck.App.Tests.").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string FileOf(string name, byte[] content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static MediaPlayback Playback(string? file, ScreenContentMode mode = ScreenContentMode.Picture, string? folder = null) =>
        new(mode, file, folder, 5, ImageFit.Fill, 0, 0, 85, 24, 48, 32);

    /// <summary>Keeps the UI thread going until it is so; the limit is for a test that fails.</summary>
    private static void PumpUntil(Func<bool> done)
    {
        var frame = new DispatcherFrame();
        var limit = Environment.TickCount64 + 20_000;
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
        timer.Tick += (_, _) => frame.Continue = !done() && Environment.TickCount64 < limit;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Assert.True(done(), "Waited in vain.");
    }

    [Fact]
    public void APicture_ReachesTheScreen_InItsSize_AndNothingAfterTheStop() => WpfApp.Run(() =>
    {
        var host = new Host();
        var sent = new List<byte[]>();
        var player = new ScreenMediaPlayer(Playback(FileOf("red.png", TestMedia.Png(8, 8, Colors.Red))), Send, Dispatcher.CurrentDispatcher, host);
        player.Start();
        PumpUntil(() => host.Frames > 0 || host.Problems.Count > 0);
        Assert.Empty(host.Problems);
        player.Dispose();
        var (frames, reports) = (Sent(), host.Frames);

        var frame = BitmapFrame.Create(new MemoryStream(sent[0]), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Assert.Equal((48, 32), (frame.PixelWidth, frame.PixelHeight));
        var pixel = new byte[4];
        new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(24, 16, 1, 1), pixel, 4, 0);
        Assert.True(pixel[2] > 200 && pixel[1] < 60 && pixel[0] < 60, string.Join(", ", pixel));

        WpfApp.Settle();
        Assert.Equal((frames, reports), (Sent(), host.Frames));
        Assert.Empty(host.Problems);

        Task Send(byte[] jpeg, CancellationToken token)
        {
            lock (sent)
            {
                sent.Add(jpeg);
            }

            return Task.CompletedTask;
        }

        int Sent()
        {
            lock (sent)
            {
                return sent.Count;
            }
        }
    });

    [Fact]
    public void WhatCantBePlayed_IsSaidOnce_AndSendsNothing() => WpfApp.Run(() =>
    {
        var empty = Directory.CreateDirectory(Path.Combine(_folder, "empty")).FullName;
        MediaPlayback[] all =
        [
            Playback(Path.Combine(_folder, "gone.png")),
            Playback(FileOf("broken.png", [1, 2, 3])),
            Playback(FileOf("broken.mp4", [1, 2, 3]), ScreenContentMode.Animation),
            Playback(null, ScreenContentMode.Slideshow, empty),
            Playback(null, ScreenContentMode.Slideshow, Path.Combine(_folder, "gone")),
        ];
        foreach (var playback in all)
        {
            var host = new Host();
            var sent = 0;
            using var player = new ScreenMediaPlayer(playback, (_, _) => { Interlocked.Increment(ref sent); return Task.CompletedTask; }, Dispatcher.CurrentDispatcher, host);
            player.Start();
            PumpUntil(() => host.Problems.Count > 0);
            WpfApp.Settle();

            Assert.NotNull(Assert.Single(host.Problems).Error);
            Assert.Equal((0, 0), (Volatile.Read(ref sent), host.Frames));
        }
    });

    [Fact]
    public void WithoutACollector_ThePlayerWaits_AndGoesOnWhenItIsBack() => WpfApp.Run(() =>
    {
        var host = new Host();
        var away = true;
        using var player = new ScreenMediaPlayer(
            Playback(FileOf("loop.gif", TestMedia.Gif(4, 4, new(0, 0, 4, 4, TestMedia.Red, Delay: 5), new(0, 0, 4, 4, TestMedia.Blue, Delay: 5))), ScreenContentMode.Animation),
            (_, _) => Volatile.Read(ref away) ? Task.FromException(new IOException("gone")) : Task.CompletedTask, Dispatcher.CurrentDispatcher, host);
        player.Start();
        PumpUntil(() => host.Problems.Count > 0);
        Assert.Null(host.Problems[0].Error); // not the end of it
        Assert.Equal(0, host.Frames);

        Volatile.Write(ref away, false);
        PumpUntil(() => host.Frames > 0);
    });

    [Fact]
    public void ATilesPicture_IsShown_AlsoAfterABrokenOne() => WpfApp.Run(() =>
    {
        var shown = 0;
        var picture = new AnimatedImage { MediaPath = FileOf("broken.png", [1, 2, 3]) };
        picture.FrameShown += (_, _) => shown++;
        var good = FileOf("green.gif", TestMedia.Gif(4, 4, new(0, 0, 4, 4, TestMedia.Green, Delay: 50), new(0, 0, 4, 4, TestMedia.Green, Delay: 50)));

        WpfApp.Show(() => picture, 40, 40, _ =>
        {
            PumpUntil(() => MediaCache.LoadAsync(picture.MediaPath!).IsCompleted);
            WpfApp.Settle();
            Assert.Equal(0, shown);

            picture.MediaPath = good;
            PumpUntil(() => shown > 0);
            picture.UpdateLayout();
            var bitmap = new RenderTargetBitmap(40, 40, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(picture);
            var pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect(20, 20, 1, 1), pixel, 4, 0);
            Assert.True(pixel[0] < 10 && pixel[1] > 245 && pixel[2] < 10 && pixel[3] > 245, string.Join(", ", pixel));
        });
    });

    private sealed class Host : IScreenPlayerHost
    {
        public int Frames { get; private set; }

        public List<(string Status, Exception? Error)> Problems { get; } = [];

        public void OnFrameSent(ScreenMediaPlayer player, BitmapSource? preview, int bytes, double framesPerSecond) => Frames++;

        public void OnProblem(ScreenMediaPlayer player, string status, Exception? error) => Problems.Add((status, error));

        public void OnSkipped(ScreenMediaPlayer player, string status) => Problems.Add((status, null));
    }
}
