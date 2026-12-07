using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Glasswork;

namespace SamplePlugin.Windows;

/// <summary>
/// Small flags for the languages the plugin shows (en, id, zh-TW, ja), painted with
/// draw-list shapes. Dalamud's fonts have no flag emoji, and painting keeps them sharp
/// at any scale with no textures to load. English shows the United Kingdom's flag.
/// </summary>
internal static class Flags
{
    /// <summary>Width over height. One shape for every flag, so labels after them line up.</summary>
    public const float Aspect = 1.5f;

    private static readonly uint White = Rgb(0xFFFFFF);
    private static readonly uint UkBlue = Rgb(0x012169);
    private static readonly uint UkRed = Rgb(0xC8102E);
    private static readonly uint IndonesiaRed = Rgb(0xE70011);
    private static readonly uint TaiwanRed = Rgb(0xFE0000);
    private static readonly uint TaiwanBlue = Rgb(0x000095);
    private static readonly uint JapanRed = Rgb(0xBC002D);

    /// <summary>Paints the flag for <paramref name="locale"/> with its top-left corner at <paramref name="min"/>.
    /// A locale without a flag paints nothing.</summary>
    public static void Draw(ImDrawListPtr drawList, Vector2 min, float height, string locale)
    {
        // Snapped to whole pixels: rectangle fills aren't anti-aliased, so a fractional edge would smear.
        min = new Vector2(MathF.Round(min.X), MathF.Round(min.Y));
        var size = new Vector2(MathF.Round(height * Aspect), MathF.Round(height));
        var max = min + size;
        switch (locale)
        {
            case "en":
                UnitedKingdom(drawList, min, max);
                break;
            case "id":
                Indonesia(drawList, min, max);
                break;
            case "zh-TW":
                Taiwan(drawList, min, max);
                break;
            case "ja":
                Japan(drawList, min, max);
                break;
        }
    }

    private static void Japan(ImDrawListPtr drawList, Vector2 min, Vector2 max)
    {
        drawList.AddRectFilled(min, max, White);
        // The disc is three fifths of the flag's height across.
        drawList.AddCircleFilled((min + max) * 0.5f, (max.Y - min.Y) * 0.3f, JapanRed);
    }

    private static void UnitedKingdom(ImDrawListPtr drawList, Vector2 min, Vector2 max)
    {
        var h = max.Y - min.Y;
        var center = (min + max) * 0.5f;
        drawList.PushClipRect(min, max, true);
        drawList.AddRectFilled(min, max, UkBlue);

        // Saltires: white bands a fifth of the height, red ones inside them.
        var bottomLeft = new Vector2(min.X, max.Y);
        var topRight = new Vector2(max.X, min.Y);
        drawList.AddLine(min, max, White, h * 0.2f);
        drawList.AddLine(bottomLeft, topRight, White, h * 0.2f);
        drawList.AddLine(min, max, UkRed, h * 0.08f);
        drawList.AddLine(bottomLeft, topRight, UkRed, h * 0.08f);

        // St George's cross on a white border.
        Cross(drawList, min, max, center, MathF.Round(h / 3f), White);
        Cross(drawList, min, max, center, MathF.Round(h / 5f), UkRed);
        drawList.PopClipRect();
    }

    private static void Cross(ImDrawListPtr drawList, Vector2 min, Vector2 max, Vector2 center, float width, uint color)
    {
        var x = MathF.Round(center.X - width * 0.5f);
        var y = MathF.Round(center.Y - width * 0.5f);
        drawList.AddRectFilled(new Vector2(x, min.Y), new Vector2(x + width, max.Y), color);
        drawList.AddRectFilled(new Vector2(min.X, y), new Vector2(max.X, y + width), color);
    }

    private static void Indonesia(ImDrawListPtr drawList, Vector2 min, Vector2 max)
    {
        var middle = MathF.Round((min.Y + max.Y) * 0.5f);
        drawList.AddRectFilled(min, new Vector2(max.X, middle), IndonesiaRed);
        drawList.AddRectFilled(new Vector2(min.X, middle), max, White);
    }

    private static void Taiwan(ImDrawListPtr drawList, Vector2 min, Vector2 max)
    {
        drawList.AddRectFilled(min, max, TaiwanRed);
        var canton = new Vector2(MathF.Round((min.X + max.X) * 0.5f), MathF.Round((min.Y + max.Y) * 0.5f));
        drawList.AddRectFilled(min, canton, TaiwanBlue);

        // The white sun: twelve rays around a blue ring and a white disc.
        var sun = (min + canton) * 0.5f;
        var rays = (canton.Y - min.Y) * 0.375f;
        var ring = rays * 0.53f;
        const float step = MathF.PI / 6f;
        for (var i = 0; i < 12; i++)
        {
            var angle = i * step - MathF.PI * 0.5f;
            drawList.AddTriangleFilled(sun + Polar(ring, angle - step * 0.5f),
                                       sun + Polar(rays, angle),
                                       sun + Polar(ring, angle + step * 0.5f), White);
        }

        drawList.AddCircleFilled(sun, ring, TaiwanBlue);
        drawList.AddCircleFilled(sun, rays * 0.47f, White);
    }

    private static Vector2 Polar(float radius, float angle) => new(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius);

    private static uint Rgb(uint rgb) => Color.FromHex(rgb).ToAbgr();
}
