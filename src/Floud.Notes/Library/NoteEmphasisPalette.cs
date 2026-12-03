using Windows.UI;

namespace Floud.Notes.Library;

internal static class NoteEmphasisPalette
{
    public static readonly Color LinkColor = Color.FromArgb(255, 0xEA, 0xB8, 0x1B);

    private static readonly Color[] LightColors =
    [
        Color.FromArgb(255, 0xAF, 0x52, 0xDE), // 1: purple
        Color.FromArgb(255, 0xFF, 0x2D, 0x55), // 2: pink
        Color.FromArgb(255, 0xFF, 0x95, 0x00), // 3: orange
        Color.FromArgb(255, 0x00, 0xC7, 0xBE), // 4: mint
        Color.FromArgb(255, 0x00, 0x7A, 0xFF), // 5: blue
    ];

    private static readonly Color[] DarkColors =
    [
        Color.FromArgb(255, 0xBF, 0x5A, 0xF2), // 1: purple
        Color.FromArgb(255, 0xFF, 0x37, 0x5F), // 2: pink
        Color.FromArgb(255, 0xFF, 0x9F, 0x0A), // 3: orange
        Color.FromArgb(255, 0x63, 0xE6, 0xE2), // 4: mint
        Color.FromArgb(255, 0x0A, 0x84, 0xFF), // 5: blue
    ];

    public static Color? ToColor(uint? emphasis, bool isDark) => emphasis is >= 1 and <= 5
        ? (isDark ? DarkColors : LightColors)[emphasis.Value - 1]
        : null;

    public static bool TryToEmphasis(Color? color, out uint? emphasis)
    {
        if (color is null || color.Value == LinkColor)
        {
            emphasis = null;
            return true;
        }

        Color value = color.Value;
        for (int i = 0; i < LightColors.Length; i++)
        {
            if (value == LightColors[i] || value == DarkColors[i])
            {
                emphasis = (uint)(i + 1);
                return true;
            }
        }

        emphasis = null;
        return false;
    }
}
