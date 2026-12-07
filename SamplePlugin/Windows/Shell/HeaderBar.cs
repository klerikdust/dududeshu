using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Glasswork;
using Glasswork.Backend;
using SamplePlugin.Services;

namespace SamplePlugin.Windows.Shell;

/// <summary>
/// The window's own title bar: the name on the left; the master switch, collapse
/// and close on the right. The switch shows whether chat is being translated, so
/// nothing else repeats it. The empty part drags the window, and a double click
/// folds the window down to the bar.
/// </summary>
internal static class HeaderBar
{
    public const float Height = 52f;

    private const string Title = "dudu的書";
    private const float PadX = 20f;
    private const float Gap = 12f;
    private const float ButtonGap = 4f;

    private static readonly string CloseGlyph = FontAwesomeIcon.Times.ToIconString();
    private static readonly string CollapseGlyph = FontAwesomeIcon.ChevronUp.ToIconString();
    private static readonly string ExpandGlyph = FontAwesomeIcon.ChevronDown.ToIconString();

    /// <summary>The width the master switch and the two buttons take on the right.</summary>
    private static float ControlsWidth(Look look) =>
        Ui.Px(look.SwitchSize.X + Gap + look.ControlHeight * 2f + ButtonGap);

    /// <summary>Drags the window by the bar's empty part. True on a double click.</summary>
    public static bool HandleDrag(Vector2 origin, float width, float height)
    {
        var dragWidth = width - Ui.Px(PadX + Gap) - ControlsWidth(Frame.Look);
        ImGui.SetCursorScreenPos(origin);
        ImGui.InvisibleButton("##duduDrag", new Vector2(MathF.Max(1f, dragWidth), height));
        var doubleClicked = ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
        if (ImGui.IsItemActive())
        {
            var delta = ImGui.GetIO().MouseDelta;
            if (delta != Vector2.Zero)
                ImGui.SetWindowPos(ImGui.GetWindowPos() + delta, ImGuiCond.Always);
        }

        return doubleClicked;
    }

    public static void Draw(AppWindow window, Plugin plugin, Vector2 origin, float width, float height, bool compact)
    {
        var look = Frame.Look;
        var scale = Frame.Scale;
        var end = origin + new Vector2(width, height);

        // No fill and no rule under it: the bar is the window's own background, set apart by space.
        var midY = origin.Y + height * 0.5f;
        var x = origin.X + Ui.Px(PadX);
        var titleSize = TextPaint.Measure(Title, TextRole.Headline, look, scale);
        if (x + titleSize.X <= end.X - Ui.Px(PadX + Gap) - ControlsWidth(look))
        {
            TextPaint.Draw(ImGui.GetWindowDrawList(), new Vector2(x, midY - titleSize.Y * 0.5f), Title,
                           TextRole.Headline, look.Label, look, scale);
        }

        DrawControls(window, plugin, end, midY, compact);
    }

    private static void DrawControls(AppWindow window, Plugin plugin, Vector2 end, float midY, bool compact)
    {
        var look = Frame.Look;
        var button = Ui.Px(look.ControlHeight);
        var buttonTop = midY - Ui.ItemHeight(button) * 0.5f;
        var right = end.X - Ui.Px(PadX);

        ImGui.SetCursorScreenPos(new Vector2(right - button, buttonTop));
        if (Gw.IconButton(CloseGlyph, ButtonStyle.Plain, ButtonSize.Regular, T(plugin, "shell.close")))
            window.IsOpen = false;

        right -= button + Ui.Px(ButtonGap);
        ImGui.SetCursorScreenPos(new Vector2(right - button, buttonTop));
        if (Gw.IconButton(compact ? ExpandGlyph : CollapseGlyph, ButtonStyle.Plain, ButtonSize.Regular,
                          T(plugin, compact ? "shell.restore" : "shell.minimize")))
            window.ToggleCompact();

        // The master switch stays reachable from every page, and while collapsed.
        right -= button + Ui.Px(Gap);
        var track = look.SwitchSize * Frame.Scale;
        ImGui.SetCursorScreenPos(new Vector2(right - track.X, midY - Ui.ItemHeight(track.Y) * 0.5f));
        var configuration = plugin.Configuration;
        var enabled = configuration.Enabled;
        if (Gw.Toggle(ref enabled, "##duduEnabled"u8))
        {
            configuration.Enabled = enabled;
            configuration.Save();
        }

        Gw.Tooltip(T(plugin, "enable.translator"));
    }

    private static string T(Plugin plugin, string key) => Localization.Get(plugin.Configuration.UiLanguage, key);
}
