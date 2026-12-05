using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentIcons.Common;
using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using FluentSymbol = FluentIcons.Common.Symbol;
using FluentSymbolIcon = FluentIcons.WinUI.SymbolIcon;

namespace Floud.Reminders.Library;

public sealed record ReminderColorOption(string Name, string Hex, string ResourceKey)
{
    public Color Color => ReminderAppearance.ParseHexColor(Hex, Colors.DodgerBlue);
}

public static partial class ReminderAppearance
{
    // Exact 70 built-in Apple Reminders list BadgeEmblem icons, ordered 1-to-1 with iOS Reminders' icon picker.
    // Rendered via FluentIcons.WinUI.SymbolIcon (SeagullFluentIcons.otf), where all 71 glyphs are verified present.
    private static readonly Dictionary<string, FluentSymbol[]> EmblemFamilies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bookmarks"] = [FluentSymbol.Bookmark, FluentSymbol.Pin],
        ["celebration"] = [FluentSymbol.Gift, FluentSymbol.FoodCake],
        ["education"] = [FluentSymbol.HatGraduation, FluentSymbol.Backpack, FluentSymbol.Ruler, FluentSymbol.Document, FluentSymbol.BookOpen],
        ["finance"] = [FluentSymbol.Wallet, FluentSymbol.WalletCreditCard, FluentSymbol.Money],
        ["fitness"] = [FluentSymbol.Dumbbell, FluentSymbol.Run],
        ["food"] = [FluentSymbol.Food],
        ["wine"] = [FluentSymbol.DrinkWine],
        ["health"] = [FluentSymbol.Pill, FluentSymbol.Stethoscope],
        ["lifestyle"] = [FluentSymbol.Couch, FluentSymbol.Home],
        ["location"] = [FluentSymbol.Home, FluentSymbol.Building, FluentSymbol.BuildingBank, FluentSymbol.Tent],
        ["media"] = [FluentSymbol.Tv, FluentSymbol.MusicNote2, FluentSymbol.Desktop, FluentSymbol.Games, FluentSymbol.Headphones],
        ["nature"] = [FluentSymbol.LeafTwo, FluentSymbol.FoodCarrot],
        ["people"] = [FluentSymbol.Person, FluentSymbol.People, FluentSymbol.PeopleTeam],
        ["pet"] = [FluentSymbol.AnimalPawPrint, FluentSymbol.Teddy, FluentSymbol.FoodFish],
        ["shopping"] = [FluentSymbol.ShoppingBagTag, FluentSymbol.Cart, FluentSymbol.ShoppingBag, FluentSymbol.Box],
        ["sport"] = [FluentSymbol.SportSoccer, FluentSymbol.SportBaseball, FluentSymbol.SportBasketball, FluentSymbol.SportAmericanFootball, FluentSymbol.Sport],
        ["transport"] = [FluentSymbol.VehicleSubway, FluentSymbol.Airplane, FluentSymbol.VehicleShip, FluentSymbol.VehicleCar],
        ["vacation"] = [FluentSymbol.Beach],
        ["weather"] = [FluentSymbol.WeatherSunny, FluentSymbol.WeatherMoon, FluentSymbol.Drop, FluentSymbol.WeatherSnowflake, FluentSymbol.Fire],
        ["work"] = [FluentSymbol.Briefcase, FluentSymbol.WrenchScrewdriver, FluentSymbol.Cut, FluentSymbol.CompassNorthwest, FluentSymbol.Code],
        ["concept"] = [FluentSymbol.Lightbulb, FluentSymbol.Chat],
        ["symbol"] = [FluentSymbol.Important, FluentSymbol.TextAsterisk, FluentSymbol.Square, FluentSymbol.Circle, FluentSymbol.Triangle, FluentSymbol.Diamond, FluentSymbol.Heart, FluentSymbol.Star],
    };

    private static readonly Dictionary<string, FluentSymbol> DirectEmblems = new(StringComparer.OrdinalIgnoreCase)
    {
        ["home"] = FluentSymbol.Home,
        ["house"] = FluentSymbol.Home,
        ["briefcase"] = FluentSymbol.Briefcase,
        ["cart"] = FluentSymbol.Cart,
        ["box"] = FluentSymbol.Box,
        ["book"] = FluentSymbol.BookOpen,
        ["books"] = FluentSymbol.BookOpen,
        ["couch"] = FluentSymbol.Couch,
        ["desktop"] = FluentSymbol.Desktop,
        ["laptop"] = FluentSymbol.Laptop,
        ["heart"] = FluentSymbol.Heart,
        ["star"] = FluentSymbol.Star,
        ["flag"] = FluentSymbol.Flag,
        ["calendar"] = FluentSymbol.Calendar,
        ["mail"] = FluentSymbol.Mail,
        ["inbox"] = FluentSymbol.MailInbox,
        ["phone"] = FluentSymbol.Phone,
        ["lock"] = FluentSymbol.LockClosed,
        ["key"] = FluentSymbol.Key,
        ["list"] = FluentSymbol.TextBulletList,
        ["bullets"] = FluentSymbol.TextBulletList,
    };

    [GeneratedRegex("^([a-z]+)(\\d*)$", RegexOptions.CultureInvariant)]
    private static partial Regex EmblemPattern();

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

    public static string? ExtractEmblemEmoji(string? emblem)
    {
        if (string.IsNullOrWhiteSpace(emblem))
            return null;

        string trimmed = emblem.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.TryGetProperty("Emoji", out JsonElement prop)
                    && prop.ValueKind == JsonValueKind.String)
                {
                    string? value = prop.GetString()?.Trim();
                    return string.IsNullOrEmpty(value) ? null : value;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }

        // If a bare non-ASCII emoji was stored directly, render it as emoji too.
        if (trimmed.Length <= 16 && !trimmed.Any(char.IsAsciiLetterOrDigit))
            return trimmed;

        return null;
    }

    public static FluentSymbol ResolveEmblemSymbol(string? emblem)
    {
        if (string.IsNullOrWhiteSpace(emblem))
            return FluentSymbol.TextBulletList;

        string key = emblem.Trim().ToLowerInvariant();
        if (DirectEmblems.TryGetValue(key, out FluentSymbol direct))
            return direct;

        Match match = EmblemPattern().Match(key);
        if (match.Success && EmblemFamilies.TryGetValue(match.Groups[1].Value, out FluentSymbol[]? family) && family.Length > 0)
        {
            int number = match.Groups[2].Length > 0 && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                ? parsed
                : 1;
            int index = number > 0 ? (number - 1) % family.Length : 0;
            return family[index];
        }

        return FluentSymbol.TextBulletList;
    }

    private const string TwemojiFontFamily = "ms-appx:///Assets/Fonts/Twemoji.Mozilla.ttf#Twemoji Mozilla";
    private const string EmojiWithFallbackFontFamily = "Segoe UI Emoji, ms-appx:///Assets/Fonts/Twemoji.Mozilla.ttf#Twemoji Mozilla";

    public static bool ContainsFlagEmoji(string emoji)
    {
        bool hasBlackFlag = false;
        bool hasTagChar = false;
        foreach (var rune in emoji.EnumerateRunes())
        {
            int v = rune.Value;
            // Regional Indicator Symbols (U+1F1E6..U+1F1FF): Windows Segoe UI Emoji omits country/region flags.
            if (v is >= 0x1F1E6 and <= 0x1F1FF)
                return true;
            if (v == 0x1F3F4)
                hasBlackFlag = true;
            else if (v is >= 0xE0061 and <= 0xE007F)
                hasTagChar = true;
        }
        return hasBlackFlag && hasTagChar;
    }

    public static IconElement CreateEmblemIcon(string? emblem, string? cloudHex, int? colorIndex)
    {
        if (ExtractEmblemEmoji(emblem) is { } emoji)
        {
            return new FontIcon
            {
                FontFamily = new FontFamily(ContainsFlagEmoji(emoji) ? TwemojiFontFamily : EmojiWithFallbackFontFamily),
                Glyph = emoji,
                FontSize = 15,
                IsTextScaleFactorEnabled = false,
            };
        }

        return new FluentSymbolIcon
        {
            Symbol = ResolveEmblemSymbol(emblem),
            IconVariant = IconVariant.Regular,
            FontSize = 16,
            Foreground = CreateBrush(cloudHex, colorIndex),
        };
    }
}
