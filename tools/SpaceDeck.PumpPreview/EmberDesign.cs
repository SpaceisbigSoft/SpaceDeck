using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.PumpPreview;

/// <summary>
/// The example of a ported shader, also for the tests: a coal in the dark, a sphere of glowing cracks with thin light around
/// it. It grows with the load; an alarm splits it open in slow pulses.
/// </summary>
public sealed class EmberDesign : IPixelDesign
{
    public string Id => "pixel-ember";

    public string Name => "Ember";

    public string Group => "Opus";

    public int Order => 900;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("glow", "Glow", "#FF9A4A"),
        new("rock", "Rock", "#3A3230"),
    ];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    private sealed class Frame(PixelInputs u) : IPixelFrame
    {
        // The same for every pixel: worked out once.
        private readonly float _radius = float.Lerp(.2f, .86f, u.Load);
        private readonly float _reach = (float.Lerp(.2f, .86f, u.Load) * 2.3f) + .15f;
        private readonly float _pulse = 1 + (u.Alarm * .35f * MathF.Sin(u.Time * 6));
        private readonly (float Sin, float Cos) _turn = MathF.SinCos(u.Time * .05f);
        private readonly V3 _low = u.Tint("glow", 1f, .36f, .07f);
        private readonly V3 _high = u.Tint("glow", 1f, .75f, .4f);
        private readonly V3 _rock = u.Tint("rock", .035f, .026f, .024f);

        public V3 Shade(V2 at)
        {
            var p = ((at / PixelInputs.Res) - .5f) * 2f;
            var d = length(p);
            var glow = exp(-max(d - _radius, 0f) * float.Lerp(9, 3.5f, u.Load)) * float.Lerp(.06f, .34f, u.Load);
            var isOutside = d > _reach;
            if (all(isOutside))
            {
                return Film(Fire(glow * .6f) * _pulse);
            }

            var q = p / _radius;
            var haze = fbm3(vec3(q * 1.7f, u.Flow * .35f), 3);
            var c = Fire(glow * mix(.6f, .35f + (1.3f * haze), smoothstep(_reach, _radius, d))) * _pulse;
            var r2 = dot(q, q);
            var isOn = r2 < 1f;
            if (any(isOn))
            {
                c = iif(isOn, mix(c, Surface(q, r2), smoothstep(1f, .93f, sqrt(r2))), c);
            }

            return Film(c);
        }

        private V3 Surface(V2 q, F r2)
        {
            var z = sqrt(max(1f - r2, 0f));
            var n = vec3((q.x * _turn.Cos) + (z * _turn.Sin), q.y, (z * _turn.Cos) - (q.x * _turn.Sin));
            var s = n * float.Lerp(2.2f, 4.2f, u.Load);
            var w = fbm3(s + vec3(0f, u.Flow * .12f, 3.7f), 4);
            var v = fbm3((s * 1.9f) + (w * 2.4f) + (u.Flow * .09f), 5);
            var crack = pow(1f - abs((2f * v) - 1f), float.Lerp(16, 5, u.Load) * (1 - (.5f * u.Alarm)));
            var heat = (crack * float.Lerp(.35f, 1.5f, u.Load) * _pulse) + (smoothstep(.5f, .8f, w) * float.Lerp(.05f, .6f, u.Heat));
            return (_rock * (.4f + w) * z) + (Fire(heat) * (.35f + (.65f * z)));
        }

        private static V3 Film(V3 c) => pow(1f - exp(c * -1.9f), 1 / 2.2f);

        private V3 Fire(F t) => (_low * t) + (_high * (t * t * t));
    }
}
