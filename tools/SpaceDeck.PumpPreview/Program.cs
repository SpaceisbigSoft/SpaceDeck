using SpaceDeck.Core.Screens.Art;
using SpaceDeck.PumpPreview;

// SpaceDeck.PumpPreview <outdir> [design ids; "sample" too]: <id>.html per design with every example state as #<state>.
// SpaceDeck.PumpPreview --pixels <outdir> <id> [video] [size=240]: a display computed per pixel (Screens/Pixels), as raw pictures.
if (args is ["--pixels", .. var rest])
{
    return PixelPreview.Run(rest);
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
    Console.WriteLine(design.Id);
}

return 0;
