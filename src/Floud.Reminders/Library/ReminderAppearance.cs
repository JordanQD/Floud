using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Floud.Reminders.Library;

public sealed record ReminderColorOption(string Name, string Hex, string ResourceKey)
{
    public Color Color => ReminderAppearance.ParseHexColor(Hex, Colors.DodgerBlue);
}

public static class ReminderAppearance
{
    public static readonly IReadOnlyList<ReminderColorOption> Colors12 = new ReminderColorOption[]
    {
        new("red", "#FF3B30", "ColorRed"),
        new("orange", "#FF9500", "ColorOrange"),
        new("yellow", "#FFCC00", "ColorYellow"),
        new("green", "#34C759", "ColorGreen"),
        new("lightBlue", "#5AC8FA", "ColorLightBlue"),
        new("blue", "#007AFF", "ColorBlue"),
        new("indigo", "#5856D6", "ColorIndigo"),
        new("pink", "#FF2D55", "ColorPink"),
        new("purple", "#AF52DE", "ColorPurple"),
        new("brown", "#A2845E", "ColorBrown"),
        new("gray", "#8E8E93", "ColorGray"),
        new("rose", "#EA426A", "ColorRose"),
    };

    public static int FindColorIndex(string? nameOrHex)
    {
        if (string.IsNullOrWhiteSpace(nameOrHex))
            return 5; // blue

        string trimmed = nameOrHex.Trim();
        for (int i = 0; i < Colors12.Count; i++)
        {
            if (string.Equals(Colors12[i].Name, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Colors12[i].Hex, trimmed, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        // Closest RGB match for Apple's calibrated hex variants (e.g., #C077DB -> purple, #0E7AFE -> blue).
        if (TryParseHex(trimmed, out Color parsed))
        {
            int bestIndex = 5;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < Colors12.Count; i++)
            {
                Color c = Colors12[i].Color;
                int dr = parsed.R - c.R;
                int dg = parsed.G - c.G;
                int db = parsed.B - c.B;
                int dist = dr * dr + dg * dg + db * db;
                if (dist < bestDistance)
                {
                    bestDistance = dist;
                    bestIndex = i;
                }
            }
            return bestIndex;
        }

        return 5;
    }

    public static Color ResolveColor(string? cloudHex, int? colorIndex)
    {
        if (!string.IsNullOrWhiteSpace(cloudHex) && TryParseHex(cloudHex, out Color hexColor))
            return hexColor;
        if (colorIndex is int idx && idx >= 0 && idx < Colors12.Count)
            return Colors12[idx].Color;
        return Colors12[5].Color;
    }

    public static SolidColorBrush CreateBrush(string? cloudHex, int? colorIndex) =>
        new(ResolveColor(cloudHex, colorIndex));

    public static Color ParseHexColor(string? hex, Color fallback) =>
        TryParseHex(hex, out Color color) ? color : fallback;

    public static bool TryParseHex(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex))
            return false;

        string value = hex.Trim().TrimStart('#');
        if (value.Length == 6 && uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            color = Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return true;
        }

        if (value.Length == 8 && uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            color = Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
            return true;
        }

        return false;
    }

    public static string ResolveEmblemGlyph(string? emblem)
    {
        if (string.IsNullOrWhiteSpace(emblem))
            return "\uE8FD"; // BulletedList

        string key = emblem.Trim().ToLowerInvariant();
        if (key.Contains("home") || key.Contains("house")) return "\uE80F";
        if (key.Contains("work") || key.Contains("briefcase") || key.Contains("office")) return "\uE821";
        if (key.Contains("shop") || key.Contains("cart") || key.Contains("bag") || key.Contains("grocer")) return "\uE7BF";
        if (key.Contains("edu") || key.Contains("school") || key.Contains("book") || key.Contains("study")) return "\uE7BE";
        if (key.Contains("fit") || key.Contains("run") || key.Contains("sport") || key.Contains("walk")) return "\uE805";
        if (key.Contains("heart") || key.Contains("love") || key.Contains("health")) return "\uEB51";
        if (key.Contains("star") || key.Contains("fav")) return "\uE734";
        if (key.Contains("flag")) return "\uE7C1";
        if (key.Contains("travel") || key.Contains("plane") || key.Contains("flight")) return "\uE709";
        if (key.Contains("car") || key.Contains("drive") || key.Contains("commute")) return "\uE804";
        if (key.Contains("food") || key.Contains("eat") || key.Contains("coffee") || key.Contains("dining")) return "\uED56";
        if (key.Contains("music") || key.Contains("audio")) return "\uE8D6";
        if (key.Contains("gift") || key.Contains("party")) return "\uF133";
        if (key.Contains("calendar") || key.Contains("date")) return "\uE787";
        if (key.Contains("code") || key.Contains("dev") || key.Contains("computer") || key.Contains("laptop")) return "\uE943";
        if (key.Contains("money") || key.Contains("finance") || key.Contains("bank") || key.Contains("dollar")) return "\uE8C7";
        if (key.Contains("people") || key.Contains("family") || key.Contains("person")) return "\uE716";
        if (key.Contains("pin") || key.Contains("location") || key.Contains("map")) return "\uE707";
        if (key.Contains("bookmark")) return "\uE8A4";
        if (key.Contains("light") || key.Contains("idea") || key.Contains("bulb")) return "\uEA80";
        if (key.Contains("mail") || key.Contains("inbox")) return "\uE715";
        if (key.Contains("phone") || key.Contains("call")) return "\uE717";
        if (key.Contains("camera") || key.Contains("photo")) return "\uE722";
        if (key.Contains("lock") || key.Contains("key")) return "\uE72E";
        if (key.Contains("paw") || key.Contains("pet")) return "\uE77B";
        if (key.Contains("med") || key.Contains("pill") || key.Contains("pill")) return "\uE95E";
        return "\uE8FD";
    }
}
