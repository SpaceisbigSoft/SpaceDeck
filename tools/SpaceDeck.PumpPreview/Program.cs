using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.PumpPreview;

// SpaceDeck.PumpPreview <outdir> [design ids; "sample" too]: <id>.html per design with every example state as #<state>.
// SpaceDeck.PumpPreview --sheets <outdir>: every display, twelve on a page, a page per state.
// SpaceDeck.PumpPreview --pixels <outdir> <id> [video] [size=240]: a display computed per pixel (Screens/Pixels), as raw pictures.
if (args is ["--pixels", .. var rest])
{
    return PixelPreview.Run(rest);
}

if (args is ["--sheets", var sheets])
{
    return ContactSheets.Run(sheets);
}

if (args.Length == 0)
{
    Console.Error.WriteLine("SpaceDeck.PumpPreview <outdir> [design ids]");
    return 1;
}

var root = new DirectoryInfo(AppContext.BaseDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "SpaceDeck.slnx")))
{
    root = root.Parent;
}

var fonts = Path.Combine(root!.FullName, "src", "SpaceDeck.App", "Assets", "Fonts");
var wanted = args[1..];
IArtDesign[] known = [new SampleDesign(), .. ArtDesigns.All];
var designs = wanted.Length == 0 ? [.. ArtDesigns.All] : known.Where(d => wanted.Contains(d.Id)).ToArray();
foreach (var missing in wanted.Except(designs.Select(d => d.Id)))
{
    Console.Error.WriteLine($"No design '{missing}'. There are: {string.Join(", ", known.Select(d => d.Id))}");
}

Directory.CreateDirectory(args[0]);
foreach (var design in designs)
{
    var used = new SortedSet<ArtFont>();
    var states = ArtModel.Examples.Select(e => (e.Name, e.Model, Palette: new ArtPalette(design.Colours)))
        .Append(("recoloured", ArtModel.Example, ArtPalette.Recoloured(design.Colours))).ToList();
    var body = "";
    foreach (var (name, model, palette) in states)
    {
        var canvas = SvgArtCanvas.DrawOn(new SvgArtCanvas(name + "-"), design, model, palette);
        used.UnionWith(canvas.Fonts);
        body += $"""<div id="{name}">{canvas.ToSvg()}</div>""" + "\n";
        foreach (var text in canvas.Texts.Where(t => t.Box.X < 0 || t.Box.Y < 0 || t.Box.Right > 480 || t.Box.Bottom > 480))
        {
            Console.WriteLine($"{design.Id} {name}: \"{text.Text}\" goes over the edge: {text.Box}");
        }
    }

    var faces = string.Concat(used.Select(f =>
        $"@font-face{{font-family:\"{ArtFonts.FamilyOf(f)}\";src:url(data:font/otf;base64,{Convert.ToBase64String(File.ReadAllBytes(Path.Combine(fonts, ArtFonts.FileOf(f))))})}}\n"));
    File.WriteAllText(Path.Combine(args[0], design.Id + ".html"),
        $"<!doctype html><meta charset=\"utf-8\"><title>{design.Name}</title><style>{faces}body{{margin:0;background:#555}}div{{width:480px;height:480px;overflow:hidden;margin-bottom:40px}}</style>\n{body}");
    WriteMotion(design, faces);
    Console.WriteLine(design.Id);
}

return 0;

// <id>_motion.html: 4 seconds of it at 20 frames a second, with readings that change every second.
void WriteMotion(IArtDesign design, string faces)
{
    const int rate = 20;
    var palette = new ArtPalette(design.Colours);
    var animator = new ArtAnimator();
    var frames = new List<string>();
    var clock = new System.Diagnostics.Stopwatch();
    for (var i = 0; i < 16 * rate; i++)
    {
        var time = i / (double)rate;
        var shown = animator.Next(Live((int)time), time);
        clock.Start();
        var canvas = SvgArtCanvas.DrawOn(new SvgArtCanvas("m"), design, shown, palette);
        clock.Stop();
        if (i >= 12 * rate)
        {
            frames.Add(canvas.ToSvg());
        }
    }

    var elements = frames[0].Split("<path").Length + frames[0].Split("<text").Length - 2;
    Console.WriteLine($"{design.Id} motion: {clock.Elapsed.TotalMilliseconds / (16 * rate):0.00} ms a frame in Draw (as SVG), {elements} shapes and texts, {frames[0].Length / 1024} KB of SVG");
    File.WriteAllText(Path.Combine(args[0], design.Id + "_motion.html"),
        $"<!doctype html><meta charset=\"utf-8\"><style>{faces}body{{margin:0}}div{{width:480px;height:480px;overflow:hidden}}</style><div id=\"f\"></div>\n<script>const F={System.Text.Json.JsonSerializer.Serialize(frames)};function show(i){{document.getElementById('f').innerHTML=F[i]}}show(0)</script>");
}

// Readings that wander a little, as in a game.
static ArtModel Live(int second)
{
    double Wander(double middle, double range, double pace) => middle + (range * Math.Sin(second * pace)) + (range * 0.4 * Math.Sin(second * pace * 2.7));
    var culture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
    var (cpu, gpu, load, pump) = (Wander(72, 4, 0.9), Wander(74, 2, 0.7), Wander(46, 18, 1.3), Wander(2910, 60, 0.5));
    var m = ArtModel.Example;
    PumpDisplayValue Now(PumpDisplayValue v, double share, double value) => v with { Fraction = share, Number = value.ToString("N0", culture) };
    IReadOnlyList<ArtPast> Past(IReadOnlyList<ArtPast> past, double value) => [.. past.SkipLast(1), new ArtPast(value / 100, value)];
    return m with
    {
        Readings = m.Readings with { Main = Now(m.Main, cpu / 100, cpu), Others = [Now(m.Gpu!, gpu / 100, gpu), m.Coolant!, Now(m.Pump!, pump / 3620, pump)] },
        CpuLoad = ArtReading.Load(load, culture),
        CpuHistory = Past(m.CpuHistory, cpu),
        GpuHistory = Past(m.GpuHistory, gpu),
    };
}
