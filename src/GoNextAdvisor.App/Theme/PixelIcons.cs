using Avalonia.Media.Imaging;
using GoNextAdvisor.Core.Game;

namespace GoNextAdvisor.App;

/// <summary>
/// The trainer's own drawings, as 12 rows of 12 pixels, for stats that the game has no picture file for.
/// None of them come from the game.
/// </summary>
/// <remarks>. is empty, o the outline, a the main color, b the second color and w the highlight.</remarks>
internal static class PixelIcons
{
    private const int Side = 12;
    private const uint Outline = 0x17131A, Highlight = 0xFFF3D6;

    // By the key of the stat.
    private static readonly Dictionary<string, (string Rows, uint Main, uint Second)> Drawings = new()
    {
        ["regen"] = ("""
            ............
            ..oo....oo..
            .oaao..oaao.
            oawaaooaaaao
            oawaaaaaaabo
            oaaaaaaaaabo
            oaaaaaaaabbo
            .oaaaaaabbo.
            ..oaaaabbo..
            ...oaabbo...
            ....oboo....
            .....oo.....
            """, 0xE23F44, 0xA3263A),
        ["dashdistance"] = ("""
            ............
            .......oo...
            .......oao..
            oooo...oaao.
            ....oooowaao
            ooooaaaaaaaa
            ....aaaaaaab
            oooo.ooobaab
            .......oabb.
            .......obb..
            .......oo...
            ............
            """, 0x5CB8E6, 0x2F78B0),
        ["powerupchance"] = ("""
            ............
            .oooo..oooo.
            .owwo..owwo.
            .owwo..owwo.
            .oaao..obbo.
            .oaao..obbo.
            .oaao..obbo.
            .oaaaoobbbo.
            ..oaaabbbo..
            ...oaabbo...
            ....oooo....
            ............
            """, 0xE23F44, 0x3F6FC4),
        ["poweruppower"] = ("""
            .....o......
            ....oao.....
            ....oaao....
            ..o.oaaao...
            .oaooaaaao..
            .oaaaaaaao..
            oaaaawaaabo.
            oaaawwwaabo.
            oaaawwwabbo.
            .oaawwwabo..
            ..oabwabo...
            ...ooooo....
            """, 0xEE7A2B, 0xC23B22),
    };
    private static readonly Dictionary<string, Bitmap?> Drawn = [];

    /// <param name="stat">The game's name for the stat, or ours.</param>
    public static Bitmap? For(string stat)
    {
        if (Stats.FromGame(stat) is not { } key || !Drawings.TryGetValue(key, out var drawing)) return null;
        if (Drawn.TryGetValue(key, out var done)) return done;
        var pixels = drawing.Rows.ReplaceLineEndings("").Where(c => c != ' ').SelectMany(c => Rgba(c switch
        {
            'o' => Outline, 'a' => drawing.Main, 'b' => drawing.Second, 'w' => Highlight, _ => null,
        })).ToArray();
        return Drawn[key] = GameIcons.ToBitmap(new IconPixels(Side, Side, pixels));
    }

    private static byte[] Rgba(uint? color) => color is { } rgb ? [(byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255] : [0, 0, 0, 0];
}
