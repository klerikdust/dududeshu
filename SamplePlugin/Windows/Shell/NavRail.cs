using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Glasswork.Backend;

namespace SamplePlugin.Windows.Shell;

/// <summary>The column of page icons down the window's left edge.</summary>
internal static class NavRail
{
    private readonly record struct Entry(AppWindow.Page Page, string Glyph, string LabelKey);

    private const float TopPad = 16f;
    private const float Gap = 12f;

    private static readonly Entry[] Entries =
    [
        new(AppWindow.Page.Settings, FontAwesomeIcon.Cog.ToIconString(), "nav.settings"),
        new(AppWindow.Page.Review, FontAwesomeIcon.BookOpen.ToIconString(), "nav.review"),
        new(AppWindow.Page.Dictionary, FontAwesomeIcon.Atlas.ToIconString(), "nav.dictionary"),
    ];

    /// <summary>Draws the rail; returns the page whose icon was clicked.</summary>
    public static AppWindow.Page? Draw(AppWindow.Page current, Func<string, string> t)
    {
        var look = Frame.Look;
        var button = Ui.Px(look.ControlHeightLarge);
        var gap = Ui.Px(Gap);
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var x = origin.X + (width - button) * 0.5f;
        AppWindow.Page? clicked = null;

        for (var i = 0; i < Entries.Length; i++)
        {
            var entry = Entries[i];
            ImGui.SetCursorScreenPos(new Vector2(x, origin.Y + Ui.Px(TopPad) + (button + gap) * i));
            // In greys the accent ink is dimmer than the labels, so the current page is
            // told apart by a soft wash and full ink, the others by a quieter ink.
            var selected = entry.Page == current;
            var style = selected ? ButtonStyle.Tinted : ButtonStyle.Plain;
            var ink = selected ? look.Label : look.TertiaryLabel;
            if (Gw.IconButton(entry.Glyph, style, ButtonSize.Large, t(entry.LabelKey), ink))
                clicked = entry.Page;
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(width, Ui.Px(TopPad) + (button + gap) * Entries.Length));
        return clicked;
    }
}
