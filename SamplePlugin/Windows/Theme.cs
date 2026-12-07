using System;
using Glasswork;
using Glasswork.Dalamud;

namespace SamplePlugin.Windows;

/// <summary>
/// The app window's one Look, which players can't change: Glasswork's flat Minimal,
/// recoloured to pure greys with no hue anywhere, cards without frames, and more
/// room between things. Structure comes from a shade step and from spacing, not lines.
/// </summary>
internal static class Theme
{
    private const float TextScaleTolerance = 0.001f;

    public static void Apply(GlassworkHost host) => host.Look = Create();

    public static Look Create()
    {
        var look = Look.Minimal();
        look.Name = "dudu";

        // Surfaces, one grey step apart: the window, cards and sections, inputs.
        look.Background = Grey(0x11);
        look.SecondaryBackground = Grey(0x19);
        look.TertiaryBackground = Grey(0x22);
        look.Fill = Grey(0xFF, 0.10f);
        look.SecondaryFill = Grey(0xFF, 0.05f);
        look.Separator = Grey(0xFF, 0.06f);

        look.Label = Grey(0xED);
        look.SecondaryLabel = Grey(0xA0);
        look.TertiaryLabel = Grey(0x75);
        look.Link = Grey(0xD0);

        // A mid grey, not white, because switch knobs are drawn in OnAccent:
        // white knobs then read on both the on track and the off track.
        look.Accent = Grey(0x6E);
        look.OnAccent = Grey(0xFF);
        look.ToggleOn = look.Accent;
        look.ToggleOff = Grey(0x2E);
        look.FocusRing = Grey(0x8C);

        // Statuses differ by lightness only; "on" is bright, "off" is dim.
        look.Success = Grey(0xE0);
        look.Warning = Grey(0x9A);
        look.Destructive = Grey(0xC4);
        look.Info = Grey(0x9A);

        // No frames around cards and sections.
        look.PanelBorder = Grey(0x00, 0f);
        look.PanelBorderWidth = 0f;

        // Rounder and roomier than Minimal.
        look.RadiusSmall = 6f;
        look.RadiusMedium = 8f;
        look.RadiusLarge = 12f;
        look.RadiusExtraLarge = 16f;
        look.ControlRadius = 8f;
        look.SpaceExtraSmall = 6f;
        look.SpaceSmall = 10f;
        look.SpaceMedium = 16f;
        look.SpaceLarge = 24f;
        look.SpaceExtraLarge = 32f;
        look.RowHeight = 52f;
        return look;
    }

    /// <summary>
    /// Glasswork sizes text from its own type scale; stretching it to Dalamud's font
    /// size keeps the window's text at the size the player picked in /xlsettings.
    /// </summary>
    public static void SyncTextScale(GlassworkHost host, float bodyPixels)
    {
        var type = host.Look.Type;
        var scale = bodyPixels / type.Size(TextRole.Body);
        if (MathF.Abs(type.TextScale - scale) > TextScaleTolerance)
            type.TextScale = scale;
    }

    private static Color Grey(uint level, float alpha = 1f) => Color.FromHex(level << 16 | level << 8 | level, alpha);
}
