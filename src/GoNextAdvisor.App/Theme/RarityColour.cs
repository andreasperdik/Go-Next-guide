using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace GoNextAdvisor.App;

/// <summary>The game's rarity colors as text on the brown panels, where some would be too dark to read.</summary>
public static class RarityColour
{
    private const double ReadableContrast = 4.5;
    private static readonly Color Panel = Color.Parse("#3B312C");

    /// <summary>The same color, made lighter until it can be read.</summary>
    public static IBrush Readable(string colour)
    {
        var color = Color.Parse(colour);
        while (Contrast(color) < ReadableContrast) color = Color.FromRgb(Lighter(color.R), Lighter(color.G), Lighter(color.B));
        return new ImmutableSolidColorBrush(color);

        static byte Lighter(byte part) => (byte)(part + (255 - part + 9) / 10);
    }

    private static double Contrast(Color light) => (Luminance(light) + 0.05) / (Luminance(Panel) + 0.05);

    private static double Luminance(Color c)
    {
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

        static double Linear(byte part) => part / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }
}
