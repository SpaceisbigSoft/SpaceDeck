using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.PumpPreview;

/// <summary>
/// Every ready-made display, twelve on a page of 1960 × 1550 and a page per state, to look at all of them before a release.
/// Any browser turns a page into a picture.
/// </summary>
internal static class ContactSheets
{
    private const int PerPage = 12;

    private static readonly (string Name, ArtModel Model)[] States =
    [
        ("normal", ArtModel.Example), ("warning", ArtModel.Warning), ("critical-coolant", ArtModel.HotCoolant),
        ("missing-coolant", ArtModel.LostCoolant), ("full-load", ArtModel.FullLoad), ("no-readings", ArtModel.NoReadings),
    ];

    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var faces = string.Concat(Enum.GetValues<ArtFont>().Select(f =>
            $"@font-face{{font-family:\"{ArtFonts.FamilyOf(f)}\";src:url(data:font/otf;base64,{Convert.ToBase64String(File.ReadAllBytes(Path.Combine(Fonts(), ArtFonts.FileOf(f))))})}}\n"));
        foreach (var (state, model) in States)
        {
            var cells = ArtDesigns.All.Select((d, i) => (d.Name, d.Id, Picture: SvgArtCanvas.DrawOn(new SvgArtCanvas($"d{i}-"), d, model).ToSvg()))
                .Concat(PixelDesigns.All.Select(d => (d.Name, d.Id, Picture: $"<img src=\"data:image/bmp;base64,{Convert.ToBase64String(Bitmap(d, model))}\">"))).ToArray();
            foreach (var (page, number) in cells.Chunk(PerPage).Select((p, i) => (p, i + 1)))
            {
                File.WriteAllText(Path.Combine(folder, $"{state}-{number}.html"),
                    $"<!doctype html><meta charset=\"utf-8\"><style>{faces}body{{margin:0;width:1960px;background:#777;font:20px sans-serif;color:#fff}}div{{float:left;width:480px;height:510px;white-space:nowrap;margin:0 0 4px 8px}}svg,img{{display:block;width:480px;height:480px}}</style>\n"
                    + string.Join('\n', page.Select(c => $"<div>{c.Name} ({c.Id}): {state}{c.Picture}</div>")));
            }

            // Each text smaller than 18 is hard to read on the cooler from a chair.
            foreach (var d in ArtDesigns.All)
            {
                var small = SvgArtCanvas.DrawOn(new SvgArtCanvas(), d, model).Texts.Where(t => t.Size < 17.95).Select(t => $"{t.Text} ({t.Size:0.0})").ToList();
                if (small.Count > 0)
                {
                    Console.WriteLine($"{state}, {d.Id}: {string.Join(", ", small)}");
                }
            }
        }

        return 0;
    }

    /// <summary>A growing display as it stands once it has caught up with the readings, as a bitmap file.</summary>
    private static byte[] Bitmap(IPixelDesign design, ArtModel model)
    {
        const int size = 480, head = 54;
        using var still = new PixelPicture(design, size, size, Environment.ProcessorCount);
        var picture = still.Still(PixelTarget.Of(model, PixelGrowth.LoadAndTemperature), new(design.Colours));
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write((ushort)0x4D42);
        w.Write(head + picture.Length);
        w.Write(0);
        w.Write(head);
        w.Write(40);
        w.Write(size);
        w.Write(-size); // the top row first
        w.Write((ushort)1);
        w.Write((ushort)32);
        w.Write(new byte[24]);
        w.Write(picture);
        w.Flush();
        return file.ToArray();
    }

    private static string Fonts()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "SpaceDeck.slnx")))
        {
            root = root.Parent;
        }

        return Path.Combine(root.FullName, "src", "SpaceDeck.App", "Assets", "Fonts");
    }
}
