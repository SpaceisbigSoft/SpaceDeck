using System.Diagnostics;
using System.Globalization;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.PumpPreview;

/// <summary>
/// The displays computed per pixel, as raw BGRA files for pixel-preview.py: the same loads, times and states as the shaders'
/// own preview, and what a frame takes at each inner size on one thread.
/// </summary>
internal static class PixelPreview
{
    /// <summary>The states of the shaders' preview, then those only the program has.</summary>
    private static readonly (string Name, float Load, float Time, float Flow, float Heat, float Alarm)[] States =
    [
        ("0", 0, 50, 20, .1f, 0), ("30", .3f, 50, 20, .34f, 0), ("50", .5f, 50, 20, .5f, 0), ("80", .8f, 50, 20, .74f, 0),
        ("100", 1, 50, 20, .9f, 0), ("later", 1, 51.2f, 21.4f, .9f, 0), ("warning", .8f, 50, 20, .9f, .5f), ("critical", .9f, 50, 20, 1, 1),
    ];

    /// <param name="args">--pixels outdir id [video] [size=480]</param>
    public static int Run(string[] args)
    {
        IPixelDesign[] all = [new SamplePixelDesign(), new EmberDesign(), .. PixelDesigns.All];
        if (args.Length < 2 || all.FirstOrDefault(d => d.Id == args[1]) is not { } design)
        {
            Console.Error.WriteLine($"--pixels <outdir> <id> [video] [size=480|360|320|240]. There are: {string.Join(", ", all.Select(d => d.Id))}");
            return 1;
        }

        var size = args.FirstOrDefault(a => a.StartsWith("size=", StringComparison.Ordinal)) is { } s ? int.Parse(s[5..], CultureInfo.InvariantCulture) : 480;
        Directory.CreateDirectory(args[0]);
        using var renderer = new PixelRenderer(480, 480);
        var picture = new byte[480 * 480 * 4];
        var palette = new PixelPalette(design);
        void Save(string name) => File.WriteAllBytes(Path.Combine(args[0], $"{design.Id}_{name}.bgra"), picture);
        PixelInputs Of((string Name, float Load, float Time, float Flow, float Heat, float Alarm) state, PixelPalette? own = null) =>
            new(own ?? palette) { Time = state.Time, Flow = state.Flow, Load = state.Load, Heat = state.Heat, Alarm = state.Alarm, Pump = .8f };
        foreach (var state in States)
        {
            renderer.Render(design, Of(state), size, picture);
            Save(state.Name);
        }

        renderer.Render(design, Of(States[2]), 240, picture);
        Save("small");
        renderer.Render(design, Of(States[2], new(ArtPalette.Recoloured(design.Colours))), size, picture);
        Save("recoloured");
        var drive = new PixelDrive();
        drive.Settle(PixelTarget.None);
        renderer.Render(design, drive.Inputs(palette), size, picture, drive.Brightness);
        Save("no-readings");
        renderer.Render(design, Of(States[4]) with { Time = 1e5f, Flow = 1e5f }, size, picture);
        Save("days");

        // The compiler improves what runs often: warm up first.
        var warm = Stopwatch.StartNew();
        while (warm.ElapsedMilliseconds < 2500)
        {
            renderer.Render(design, Of(States[4]), 240, picture);
        }

        Console.WriteLine("ms a frame, one thread   " + string.Join("", PixelRenderer.Sizes.Select(v => $"{v,8}")));
        foreach (var state in new[] { States[0], States[2], States[4], States[7] })
        {
            Console.WriteLine($"  {state.Name,-22}" + string.Join("", PixelRenderer.Sizes.Select(v => $"{Milliseconds(() => renderer.Render(design, Of(state), v, picture)),8:0.0}")));
        }

        if (args.Contains("video"))
        {
            using var file = File.Create(Path.Combine(args[0], design.Id + ".video"));
            var flow = 20d;
            for (var i = 0; i < 240; i++)
            {
                var x = i / 240d;
                var load = x < .75 ? Math.Min(1, x / .62) is var l ? l * l * (3 - (2 * l)) : 0 : 1 - ((x - .75) / .25 * .6);
                flow += (.15 + (1.05 * load)) / 20;
                renderer.Render(design, new(palette) { Time = 50 + (i / 20f), Flow = (float)flow, Load = (float)load, Heat = (float)((load * .8) + .1), Pump = .8f }, size, picture);
                file.Write(picture);
            }
        }

        return 0;
    }

    /// <summary>Processor time, not the clock's: other programs run beside this one. The best of five times four frames.</summary>
    private static double Milliseconds(Action render)
    {
        var best = double.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var start = Environment.CpuUsage.TotalTime;
            for (var k = 0; k < 4; k++)
            {
                render();
            }

            best = Math.Min(best, (Environment.CpuUsage.TotalTime - start).TotalMilliseconds / 4);
        }

        return best;
    }
}
