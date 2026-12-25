namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A bright sea whose surface rises with the coolant's temperature; the figures dip into it. Its waves roll as fast as the pump.
/// </summary>
internal sealed class AstraTideDesign : IArtDesign
{
    private const double Cell = 158;

    private static readonly ArtPath RearEdge = ArtPath.Parse("M-12 343C95 370 211 370 294 344C350 327 377 296 409 259C441 222 458 201 492 180");
    private static readonly ArtPath MiddleEdge = ArtPath.Parse("M-12 356C104 381 224 372 303 347C370 326 407 281 447 246C464 231 479 222 492 217");
    private static readonly ArtPath FrontEdge = ArtPath.Parse("M-12 303C69 313 128 356 216 356C277 356 323 341 368 319C413 297 453 274 492 264");
    private static readonly ArtPath RearLightOne = ArtPath.Parse("M248 355C325 346 372 312 417 261C445 229 467 208 492 196");
    private static readonly ArtPath RearLightTwo = ArtPath.Parse("M293 348C349 333 383 304 426 260C451 234 473 216 492 207");
    private static readonly ArtPath MiddleFold = ArtPath.Parse("M269 355C343 345 397 302 447 259C465 244 479 235 492 230C452 255 422 302 360 332C325 349 293 354 269 355Z");
    private static readonly ArtPath MiddleLight = ArtPath.Parse("M294 355C374 338 435 270 492 248");
    private static readonly ArtPath FrontFold = ArtPath.Parse("M146 355C259 380 397 295 492 263V326C408 324 331 391 146 355Z");
    private static readonly ArtPath LeftFold = ArtPath.Parse("M-12 302C59 311 108 348 213 356C122 361 56 329-12 340Z");
    private static readonly ArtPath LongFold = ArtPath.Parse("M-12 339C70 334 166 384 289 360C189 393 83 350-12 358Z");
    private static readonly ArtPath LeftLight = ArtPath.Parse("M-12 321C68 326 153 380 266 359");
    private static readonly ArtPath RightLight = ArtPath.Parse("M181 360C287 374 375 322 492 282");
    private static readonly ArtPath LowLight = ArtPath.Parse("M266 367C347 350 441 306 492 300");
    private static readonly ArtPath LowFold = ArtPath.Parse("M-12 353C65 346 113 378 190 376C105 383 63 361-12 369Z");
    private static readonly ArtPath CrestLeft = ArtPath.Parse("M-5 304C30 310 64 324 104 337");
    private static readonly ArtPath CrestTrough = ArtPath.Parse("M174 353C190 355 201 356 216 356C254 356 285 351 316 342");
    private static readonly ArtPath Lens = ArtPath.Ellipse(129, 355, 221, 91);
    private static readonly ArtPath SkyLight = ArtPath.Ellipse(526, 153, 294, 272);
    private static readonly ArtPath SkyDepth = ArtPath.Ellipse(96, 76, 358, 284);
    private static readonly ArtPath Drop = ArtPath.Parse("M0-19C-4-10-13 0-13 7A13 13 0 0 0 13 7C13 0 4-10 0-19Z");
    private static readonly ArtPath DropShine = ArtPath.Parse("M-7 7Q-6.5 13-1 14");
    private static readonly ArtPath NarrowOne = ArtPath.Parse("M7 45L44 12H57V196");
    private static readonly ArtPath Dash = ArtPath.Parse("M45 98H293");

    /// <summary>Lines of 24 units; the 1 of three figures has no foot.</summary>
    private static readonly ArtPath[] Digits =
    [
        ArtPath.Parse("M79 12C123 12 146 44 146 98C146 152 123 184 79 184C35 184 12 152 12 98C12 44 35 12 79 12Z"),
        ArtPath.Parse("M25 46L78 12H91V184M36 184H146"),
        ArtPath.Parse("M14 62C17 30 41 12 80 12C119 12 144 30 144 59C144 84 128 101 96 124L12 184H146"),
        ArtPath.Parse("M16 53C21 27 46 12 80 12C117 12 140 29 140 55C140 81 117 96 87 96H59M87 96C124 96 146 112 146 140C146 167 119 184 80 184C43 184 17 168 12 141"),
        ArtPath.Parse("M118 196V12H104L12 132H158"),
        ArtPath.Parse("M143 12H27L19 94C35 82 54 76 77 76C119 76 146 97 146 130C146 163 119 184 78 184C42 184 18 168 12 143"),
        ArtPath.Parse("M142 47C134 25 115 12 84 12C36 12 12 47 12 106C12 155 35 184 81 184C120 184 146 161 146 127C146 94 121 73 83 73C47 73 21 91 13 115"),
        ArtPath.Parse("M0 12H146L49 191"),
        ArtPath.Parse("M79 94C39 94 17 79 17 53C17 28 41 12 79 12C117 12 141 28 141 53C141 79 119 94 79 94ZM79 94C36 94 12 111 12 139C12 167 38 184 79 184C120 184 146 167 146 139C146 111 122 94 79 94Z"),
        ArtPath.Parse("M142 47C134 25 115 12 84 12C36 12 12 47 12 106C12 155 35 184 81 184C120 184 146 161 146 127C146 94 121 73 83 73C47 73 21 91 13 115").Moved(new(-1, 0, 0, -1, 158, 196)),
    ];

    public string Id => "astra-tide";

    public string Name => "Astra Tide";

    public string Group => "Astra";

    public int Order => 14;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("water", "Water", "#22E9EE"),
        new("sky", "Sky", "#1043ED"),
        new("depth", "Depth", "#08165D"),
        new("numbers", "Numbers", "#FFFFFF"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Linear(44, -13, 357, 400,
        new(0, p["depth"]), new(0.235, p["depth"]), new(0.565, p["sky"]), new(0.84, p.Follow("#008DFF", "sky")), new(1, p.Follow("#22E9EE", "water")));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var main = m.Coolant ?? m.Main;
        var (ice, depth) = (p["numbers"], p["depth"]);
        var light = p.Follow("#008DFF", "sky");
        c.Fill(SkyLight, ArtPaint.RadialInBox(0.5, 0.5, 0.5, new(0, light.Alpha(0.77)), new(0.48, light.Alpha(0.48)), new(1, light.Alpha(0))));
        c.Fill(SkyDepth, ArtPaint.RadialInBox(0.5, 0.5, 0.5, new(0, depth.Alpha(0.67)), new(0.63, depth.Alpha(0.31)), new(1, depth.Alpha(0))));

        // 30 °C is where the picture was drawn; the everyday range of a coolant moves the surface the most.
        var level = main.HasValue ? AstraFigures.Along(main.Fraction, (0, 30), (0.2, 20), (0.6, -60), (1, -84)) : 34;
        var sea = Sea.Of(main.State, p, m.Motion);
        var motion = m.Motion;
        var front = FrontRoll.Of(FrontEdge, motion);
        using (c.Translate(0, level))
        {
            Water(c, sea, ice, level, front, motion);
        }

        Label(c, main, p, motion);
        Number(c, main, p, ice, isUnderWater: false);

        // Below the surface the figures are dark, as the words on the water.
        using (c.Clip(Body(front).Moved(ArtMatrix.Translate(0, level))))
        {
            if (main.HasValue && level < 0)
            {
                Number(c, main, p, sea.Ink, isUnderWater: true);
            }
        }

        BottomLine(c, m, main, p, sea);
    }

    /// <summary>The water's colours: its own, or amber or red when the reading it shows is past a limit.</summary>
    private readonly record struct Sea(Rgba Bright, Rgba Clear, Rgba Deep, Rgba Ink)
    {
        public static Sea Of(PumpDisplayState state, ArtPalette p, ArtMotion motion)
        {
            var bright = p["water"];
            var ink = p.Readable(p["depth"], bright, 4.5);
            if (state is not (PumpDisplayState.Warning or PumpDisplayState.Critical))
            {
                return new(bright, p.Follow("#008DFF", "water"), p.Follow("#1043ED", "water"), ink);
            }

            var alarm = ArtPalette.ForState(state, bright, "#0B1230");
            alarm = alarm.Mix(AstraFigures.Pulsing(alarm, state, motion), 0.4);
            return state == PumpDisplayState.Warning
                ? new(alarm.Lighter(0.04), alarm.Darker(0.06), alarm.Darker(0.2), "#231503")
                : new(alarm.Lighter(0.02), alarm.Darker(0.12), alarm.Darker(0.26), "#2B0507");
        }
    }

    private static readonly Roll RearRoll = new(8, 300, 2.1);
    private static readonly Roll MiddleRoll = new(7, 350, 1);
    private static readonly Roll FrontRoll = new(6, 430, 0);

    /// <summary>A wave that runs to the right along a layer of the water: once its length for a turn of the pump, with a slow swell.</summary>
    private readonly record struct Roll(double Height, double Length, double Start)
    {
        private double Phase(double x, ArtMotion motion) => (2 * Math.PI * ((x / Length) - motion.PumpTurns)) + Start;

        /// <summary>How far down the water is moved there; 0 in a still picture.</summary>
        public double At(double x, ArtMotion motion) =>
            AstraFigures.Presence(motion) * ((Height * Math.Sin(Phase(x, motion))) + (1.6 * motion.Sway(7 + Start)));

        /// <summary>A line of the layer on the wave. The curves' handles turn with their ends, so that it stays smooth.</summary>
        public ArtPath Of(ArtPath path, ArtMotion motion)
        {
            var roll = this;
            if (motion.Seconds <= 0)
            {
                return path;
            }

            var steep = AstraFigures.Presence(motion) * Height * 2 * Math.PI / Length;
            ArtPoint Handle(ArtPoint handle, ArtPoint end) =>
                new(handle.X, handle.Y + roll.At(end.X, motion) + (steep * Math.Cos(roll.Phase(end.X, motion)) * (handle.X - end.X)));
            var rolled = new ArtPath();
            var from = default(ArtPoint);
            foreach (var s in path.Segments)
            {
                var y = s.P3.Y + At(s.P3.X, motion);
                switch (s.Verb)
                {
                    case ArtVerb.Move:
                        rolled.MoveTo(s.P3.X, y);
                        break;
                    case ArtVerb.Line:
                        rolled.LineTo(s.P3.X, y);
                        break;
                    case ArtVerb.Cubic:
                        var (a, b) = (Handle(s.P1, from), Handle(s.P2, s.P3));
                        rolled.CubicTo(a.X, a.Y, b.X, b.Y, s.P3.X, y);
                        break;
                    default:
                        rolled.Close();
                        break;
                }

                from = s.P3;
            }

            return rolled;
        }
    }

    private static ArtPath Body(ArtPath edge) => new ArtPath().Append(edge).LineTo(492, 1100).LineTo(-12, 1100).Close();

    private static void Water(IArtCanvas c, Sea sea, Rgba ice, double level, ArtPath front, ArtMotion motion)
    {
        ArtPath Front(ArtPath path) => FrontRoll.Of(path, motion);
        var (rearEdge, rearLightOne, rearLightTwo) = (RearRoll.Of(RearEdge, motion), RearRoll.Of(RearLightOne, motion), RearRoll.Of(RearLightTwo, motion));
        var (middleEdge, middleFold, middleLight) = (MiddleRoll.Of(MiddleEdge, motion), MiddleRoll.Of(MiddleFold, motion), MiddleRoll.Of(MiddleLight, motion));
        void Light(ArtPath path, double width, double opacity) => c.Stroke(path, ice.Alpha(opacity), ArtStroke.Round(width));
        void Halo(ArtPath path, Rgba colour, params (double Width, double Opacity)[] layers)
        {
            foreach (var (width, opacity) in layers)
            {
                c.Stroke(path, colour.Alpha(opacity), width);
            }
        }

        Halo(rearEdge, sea.Bright, (36, 0.035), (23, 0.065), (13, 0.11), (6, 0.18));
        c.Fill(Body(rearEdge), ArtPaint.Linear(326, 294, 379, 370, new(0, sea.Bright), new(0.21, sea.Clear), new(0.68, sea.Deep), new(1, sea.Clear)));
        c.Stroke(rearEdge, ArtPaint.Linear(211, 355, 474, 189, new(0, sea.Bright.Alpha(0.12)), new(0.36, sea.Bright.Alpha(0.62)), new(0.72, ice.Alpha(0.87)), new(1, sea.Bright)), 3.3);
        Light(rearLightOne, 1.8, 0.53);
        Light(rearLightTwo, 1.5, 0.31);

        c.Fill(Body(middleEdge), ArtPaint.Linear(335, 301, 381, 370, new(0, ice), new(0.13, sea.Bright), new(0.41, sea.Clear), new(0.85, sea.Deep), new(1, sea.Clear)));
        c.Stroke(middleEdge, ice.Alpha(0.78), 2.6);
        c.Fill(middleFold, sea.Bright.Alpha(0.72));
        c.Stroke(middleLight, ice.Alpha(0.63), 1.8);

        Halo(front, ice, (30, 0.029), (18, 0.061), (10, 0.12), (6, 0.18));
        var body = Body(front);
        c.Fill(body, ArtPaint.Linear(209, 334, 224, 496 - Math.Min(0, level), new(0, ice), new(0.16, sea.Bright), new(0.58, sea.Bright), new(1, sea.Clear)));
        c.Fill(body, ArtPaint.Linear(30, 363, 439, 465, new(0, sea.Bright.Alpha(0.4)), new(0.51, sea.Bright.Alpha(0.26)), new(1, sea.Bright.Alpha(0.6))));
        using (c.Clip(body))
        {
            c.Fill(body, ArtPaint.Linear(75, 329, 99, 460, new(0, ice.Alpha(0.77)), new(0.28, ice.Alpha(0.34)), new(0.72, ice.Alpha(0.06)), new(1, ice.Alpha(0))));
            c.Fill(Lens.Moved(ArtMatrix.Translate(0, FrontRoll.At(129, motion))), ArtPaint.RadialInBox(0.5, 0.5, 0.5, new(0, ice.Alpha(0.57)), new(0.55, ice.Alpha(0.22)), new(1, ice.Alpha(0))));
            c.Fill(Front(FrontFold), ArtPaint.Linear(339, 310, 405, 365, new(0, ice.Alpha(0.97)), new(0.47, ice.Alpha(0.52)), new(1, sea.Bright.Alpha(0))));
            c.Fill(Front(LeftFold), ArtPaint.Linear(0, 314, 212, 358, new(0, ice.Alpha(0.76)), new(0.6, ice.Alpha(0.31)), new(1, ice.Alpha(0))));
            c.Fill(Front(LongFold), ice.Alpha(0.22));
            c.Stroke(Front(LeftLight), ice.Alpha(0.69), 2);
            c.Stroke(Front(RightLight), ice.Alpha(0.72), 2.2);
            c.Stroke(Front(LowLight), ice.Alpha(0.48), 1.6);
            c.Fill(Front(LowFold), ice.Alpha(0.105));
        }

        c.Stroke(front, ArtPaint.Linear(0, 0, 480, 0, new(0, ice), new(0.31, ice.Alpha(0.77)), new(0.53, ice.Alpha(0.96)), new(0.78, ice.Alpha(0.85)), new(1, ice)), 3.8);
        c.Stroke(Front(CrestLeft), ice.Alpha(0.98), 2.6);
        c.Stroke(Front(CrestTrough), ice, ArtStroke.Round(4.5));
    }

    private static void Label(IArtCanvas c, PumpDisplayValue main, ArtPalette p, ArtMotion motion)
    {
        var ice = p["numbers"];
        var alarm = AstraFigures.Pulsing(ArtPalette.ForState(main.State, ice, p["depth"]), main.State, motion);
        var left = 74d;
        if (main.IsTrouble)
        {
            c.Mark(main.State, 23, 30, 42, alarm);
        }
        else if (main.Part == PumpDisplayPart.Coolant)
        {
            using (c.Translate(43, 49))
            using (c.Opacity(main.HasValue ? 1 : 0.6))
            {
                c.Stroke(Drop, ice, ArtStroke.Round(3.5));
                c.Stroke(DropShine, ice, ArtStroke.Round(2.7));
            }
        }
        else
        {
            left = 30;
        }

        c.Text(main.Name.ToUpperInvariant(), left, 62, new(ArtFont.InterBold, 29, ice) { Spacing = 4.1, MaxWidth = 300 });
    }

    private static void Number(IArtCanvas c, PumpDisplayValue main, ArtPalette p, Rgba colour, bool isUnderWater)
    {
        using (c.Translate(28, 98))
        {
            if (!main.HasValue)
            {
                c.Stroke(Dash, colour, 24);
                AstraFigures.Unit(c, main.Unit, 350, 0, 1.4, colour.Alpha(0.6));
                return;
            }

            ArtPaint paint = ArtPaint.Linear(0, 0, 0, 196, new(0, colour), new(0.74, colour), new(1, colour.Alpha(0.97)));
            var line = new ArtStroke(24, ArtCap.Butt, ArtJoin.Round);
            var cells = AstraFigures.Lay(main.Number, 338, Cell, 22, 12, 69, out var scale);
            using (c.Transform(new(scale, 0, 0, scale, 0, 196 * (1 - scale))))
            {
                foreach (var (sign, x, width, isNarrow) in cells)
                {
                    if (!char.IsAsciiDigit(sign))
                    {
                        c.Line(x + 12, sign is '-' or '\u2212' ? 98 : 172, x + 12, sign is '-' or '\u2212' ? 122 : 214, paint, sign is '-' or '\u2212' ? 40 : 24);
                    }
                    else if (isNarrow)
                    {
                        using (c.Translate(x, 0))
                        {
                            c.Stroke(NarrowOne, paint, line);
                        }
                    }
                    else if (width >= Cell)
                    {
                        using (c.Translate(x, 0))
                        {
                            c.Stroke(Digits[sign - '0'], paint, line);
                        }
                    }
                    else
                    {
                        // Narrower figures, but lines as strong as before.
                        var squeeze = (width - 24) / (Cell - 24);
                        c.Stroke(Digits[sign - '0'].Moved(new(squeeze, 0, 0, 1, x + 12 - (12 * squeeze), 0)), paint, line);
                    }
                }
            }

            var end = main.Number.Length == 2 ? 338 : AstraFigures.End(cells, scale);
            AstraFigures.Unit(c, main.Unit, end + 12, 0, 1.4, main.IsTrouble && !isUnderWater ? ArtPalette.ForState(main.State, colour, p["sky"]) : colour);
        }
    }

    /// <summary>On the water: the pump, a plate with words when there is trouble, or the time on a PC without a pump sensor.</summary>
    private static void BottomLine(IArtCanvas c, ArtModel m, PumpDisplayValue main, ArtPalette p, Sea sea)
    {
        var ink = sea.Ink;
        if (m.Notice.Length > 0)
        {
            var (first, second) = AstraFigures.InTwo(m.Notice);
            var style = new ArtText(ArtFont.InterBold, 28, ink) { MaxWidth = 424 };
            c.Text(first, 28, 424, style);
            c.Text(second, 28, 458, style);
            return;
        }

        var second2 = m.Pump is { } pump && pump.Part != main.Part ? pump : m.Readings.Main.Part != main.Part ? m.Main : m.Readings.Others.FirstOrDefault(o => o.Part != main.Part);
        var alert = m.Alert;
        if (alert is not null)
        {
            var colour = ArtPalette.ForState(alert.State, ink, "#0B1230");
            var isCritical = alert.State == PumpDisplayState.Critical;
            var isAmberSea = !isCritical && main.State == PumpDisplayState.Warning;
            var plate = isCritical ? colour.Darker(0.14) : isAmberSea ? ink : colour;
            var sign = isCritical ? Rgba.White : isAmberSea ? colour : alert.State == PumpDisplayState.NoReading ? ArtPalette.InkOn(plate) : (Rgba)"#231503";
            c.Rect(20, 396, 440, 62, plate.Mix(AstraFigures.Pulsing(plate, alert.State, m.Motion), 0.7), 31);
            if (isCritical)
            {
                c.Stroke(ArtPath.RoundRect(20, 396, 440, 62, 31), sign, 3);
            }

            c.Mark(alert.State, 40, 409, 36, sign);
            if (second2 is { IsTrouble: true } own && own.State == alert.State && main.State != alert.State && own.Part == PumpDisplayPart.Pump)
            {
                Row(c, own.Name.ToUpperInvariant(), own.Number, own.Unit, sign, 90, 430, 438);
            }
            else
            {
                c.Text(Words(m, alert, main), alert.State == PumpDisplayState.NoReading ? 44 : 90, 437, new(ArtFont.InterBold, 29, sign) { MaxWidth = 346 });
            }

            return;
        }

        if (second2 is null)
        {
            Row(c, m.Date, m.Time, m.AmPm, ink, 28, 452, 443);
        }
        else
        {
            Row(c, second2.Name.ToUpperInvariant(), second2.Number, second2.Unit, ink, 28, 452, 443);
        }
    }

    /// <summary>The main reading's alert doesn't name it; on this display it has to, as the big number is another one.</summary>
    private static string Words(ArtModel m, PumpDisplayAlert alert, PumpDisplayValue shown)
    {
        if (m.Main.Part == shown.Part || m.Main.State != alert.State)
        {
            return alert.Text;
        }

        var at = alert.Text.IndexOf(": ", StringComparison.Ordinal) is var colon and >= 0 ? colon + 2 : 0;
        return $"{alert.Text[..at]}{m.Main.Name} {char.ToLowerInvariant(alert.Text[at])}{alert.Text[(at + 1)..]}";
    }

    private static void Row(IArtCanvas c, string name, string number, string unit, Rgba ink, double left, double right, double y)
    {
        var small = new ArtText(ArtFont.InterExtraBold, 30, ink) { Spacing = 2.3, MaxWidth = 170 };
        c.Text(name, left, y, small);
        var end = unit.Length == 0 ? right : right - 12 - c.Text(unit, right, y, small with { Anchor = ArtAnchor.End, Spacing = 0.3 });
        c.Text(number, end, y + 1, new(ArtFont.InterBold, 51, ink) { Anchor = ArtAnchor.End, Spacing = -1.7, MaxWidth = 170, EqualDigits = true });
    }
}
