using System.Text.RegularExpressions;

namespace RootEngineProbe;

// Keep the game's formatted, localized text. Only change explicit TMP color
// tags, leaving links, sprite tint, alpha and literal text intact.
internal static class HistoryInk
{
    private static readonly Regex Tags = new(
        @"</?noparse>|<(?:color=)?#([0-9a-f]{6})(?:[0-9a-f]{2})?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Apply(string text)
    {
        if (!text.Contains('#')) return text;
        var literal = false;
        return Tags.Replace(text, match =>
        {
            var hex = match.Groups[1];
            if (!hex.Success)
            {
                literal = match.Value[1] != '/';
                return match.Value;
            }
            if (literal) return match.Value;
            var rgb = Convert.ToUInt32(hex.Value, 16);
            var r = Linear((byte)(rgb >> 16));
            var g = Linear((byte)(rgb >> 8));
            var b = Linear((byte)rgb);
            var luminance = .2126 * r + .7152 * g + .0722 * b;
            // The darker alternating paper measures #CABB93. Leave a small
            // rounding margin above 4.5:1, preserving hue in linear light.
            const double paper = .502;
            if ((paper + .05) / (luminance + .05) >= 4.5) return match.Value;
            var factor = ((paper + .05) / 4.65 - .05) / luminance;
            var ink = $"{Srgb(r * factor):X2}{Srgb(g * factor):X2}{Srgb(b * factor):X2}";
            return match.Value.Replace(hex.Value, ink, StringComparison.Ordinal);
        });
    }

    private static double Linear(byte channel)
    {
        var v = channel / 255d;
        return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
    }

    private static int Srgb(double v) =>
        (int)Math.Round(255 * (v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - .055));
}
