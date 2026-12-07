using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Glasswork;
using Glasswork.Backend;

namespace SamplePlugin.Windows;

/// <summary>What a settings row shows at its left: an icon-font glyph or a character on a tile, or a flag.</summary>
internal readonly record struct RowIcon(string? Glyph, string? Text, string? Flag)
{
    public static RowIcon Of(FontAwesomeIcon icon) => new(icon.ToIconString(), null, null);

    public static RowIcon Letter(string text) => new(null, text, null);

    public static RowIcon FlagOf(string locale) => new(null, null, locale);
}

/// <summary>
/// Settings rows with an icon, and the headings that group them. Glasswork's own rows
/// can carry an icon only when the whole row is a button (<c>Gw.Row</c>), and a
/// <c>Gw.BeginRow</c> ignores <c>ImGui.Indent</c>, so these are drawn here with the same
/// geometry: a 32 px tile in the accent with the glyph in <c>OnAccent</c>, the title 16 px
/// after it, a footnote subtitle of up to two lines under it, hairlines between rows
/// inset to the titles, and the control right-aligned and centred. They tile with no gap,
/// so put them in a <see cref="BeginSection"/> of their own, not mixed with Gw rows.
/// </summary>
internal static partial class Ui
{
    private const float IconTile = 32f;
    private const float IconTileGlyph = 15f;
    private const float IconGap = 16f;
    private const float RowTextGap = 2f;
    private const float MinimumRowText = 80f;
    private const float DefaultTrailingWidth = 60f;
    private const float CategoryGlyph = 18f;
    private const float CategoryGap = 12f;
    private const float SubLabelGlyph = 12f;
    private const float LinkChevron = 8f;
    private const float LinkWashOutset = 8f;
    private const int SubtitleLines = 2;

    private readonly record struct RowLayout(
        Vector2 Start, float Width, float Height, float TextLeft, float TextRight, float TitleHeight, float SubtitleHeight)
    {
        public float Mid => Start.Y + Height * 0.5f;
    }

    private readonly record struct OpenRow(RowLayout Layout, string Key, float TrailingLeft);

    // What each row's controls measured last frame, so they can be right-aligned before they're drawn.
    private static readonly Dictionary<string, float> TrailingWidths = new();
    private static OpenRow? openRow;
    private static int rowsInSection;

    /// <summary>
    /// Opens an icon row: draws the icon, title and subtitle, then leaves the cursor where
    /// the row's controls go (right-aligned, vertically centred). Draw them, then call
    /// <see cref="EndIconRow"/>. Controls are inside an id scope of <paramref name="id"/>
    /// (the title when null), so every row can name its switch "##toggle".
    /// </summary>
    public static void BeginIconRow(RowIcon icon, string title, string? subtitle = null, string? id = null)
    {
        var key = id ?? title;
        var trailing = TrailingWidths.TryGetValue(key, out var known) ? known : Px(DefaultTrailingWidth);
        var row = LayoutRow(title, subtitle, trailing);
        PaintRow(row, icon, title, subtitle);

        var left = row.Start.X + row.Width - trailing;
        ImGui.SetCursorScreenPos(new Vector2(left, row.Mid - ItemHeight(Px(Frame.Look.ControlHeight)) * 0.5f));
        ImGui.PushID(key);
        openRow = new OpenRow(row, key, left);
    }

    /// <summary>Closes the row opened by <see cref="BeginIconRow"/> and moves the cursor under it.</summary>
    public static void EndIconRow()
    {
        ImGui.PopID();
        if (openRow is not { } open)
            return;
        openRow = null;

        var measured = ImGui.GetItemRectMax().X - open.TrailingLeft;
        if (measured > 0f && measured < open.Layout.Width)
            TrailingWidths[open.Key] = measured;
        Finish(open.Layout);
    }

    /// <summary>A row with a switch, and the explanation behind an info glyph when there is one. True on the frame it flips.</summary>
    public static bool IconToggleRow(RowIcon icon, string title, ref bool value, string? help = null, string? subtitle = null,
                                     string? id = null)
    {
        BeginIconRow(icon, title, subtitle, id);
        if (help != null)
        {
            HelpGlyph(help);
            ImGui.SameLine(0f, Px(Frame.Look.SpaceExtraSmall));
        }

        var changed = Gw.Toggle(ref value, "##toggle"u8);
        EndIconRow();
        return changed;
    }

    /// <summary>An <see cref="IconToggleRow"/> bound to a configuration flag; saves on change.</summary>
    public static void IconSettingRow(Configuration configuration, RowIcon icon, string title, string? help, Func<bool> get,
                                      Action<bool> set, string? subtitle = null)
    {
        var value = get();
        if (IconToggleRow(icon, title, ref value, help, subtitle))
        {
            set(value);
            configuration.Save();
        }
    }

    /// <summary>A row holding a drop-down of locales, each with its flag. True on the frame another one is picked.</summary>
    public static bool IconFlagComboRow(RowIcon icon, string title, ref int selected,
                                        ReadOnlySpan<(string Code, string Label)> items, float width = 240f)
    {
        BeginIconRow(icon, title);
        var changed = FlagCombo(ref selected, items, width);
        EndIconRow();
        return changed;
    }

    /// <summary>A row with nothing to change, only to read (Google's fixed place in an order).</summary>
    public static void IconRow(RowIcon icon, string title, string? subtitle = null)
    {
        var row = LayoutRow(title, subtitle, 0f);
        PaintRow(row, icon, title, subtitle);
        Finish(row);
    }

    /// <summary>A row that is one button, washing on hover, with a chevron at the right. True on click.</summary>
    public static bool IconLinkRow(RowIcon icon, string title, string? subtitle, string id)
    {
        var look = Frame.Look;
        var chevron = Px(LinkChevron);
        var row = LayoutRow(title, subtitle, chevron + Px(look.SpaceSmall));
        ImGui.SetCursorScreenPos(row.Start);
        var clicked = ImGui.InvisibleButton(id, new Vector2(row.Width, row.Height));

        var drawList = ImGui.GetWindowDrawList();
        var outset = Px(LinkWashOutset);
        var wash = new Rect(row.Start - new Vector2(outset, 0f), row.Start + new Vector2(row.Width + outset, row.Height));
        if (ImGui.IsItemActive())
            Paint.Fill(drawList, wash, Corners.All(Px(look.RadiusMedium)), look.CornerStyle, look.Fill);
        else if (ImGui.IsItemHovered())
            Paint.Fill(drawList, wash, Corners.All(Px(look.RadiusMedium)), look.CornerStyle, look.SecondaryFill);

        PaintRow(row, icon, title, subtitle);
        DrawChevronRight(drawList, new Vector2(row.Start.X + row.Width - chevron * 0.5f, row.Mid), chevron, look.TertiaryLabel);
        Finish(row);
        return clicked;
    }

    /// <summary>
    /// A part of a section that isn't a row (a grid of checkboxes), after a hairline like a
    /// row's and lined up with the rows' titles. Close it with <see cref="EndInsetBlock"/>.
    /// </summary>
    public static void BeginInsetBlock()
    {
        var look = Frame.Look;
        var start = ImGui.GetCursorScreenPos();
        var inset = Px(IconTile + IconGap);
        if (rowsInSection++ > 0)
            Hairline(start.X + inset, start.X + ImGui.GetContentRegionAvail().X, start.Y);
        Space(look.SpaceMedium);
        ImGui.Indent(inset);
    }

    public static void EndInsetBlock()
    {
        ImGui.Unindent(Px(IconTile + IconGap));
        Space(Frame.Look.SpaceExtraSmall);
    }

    /// <summary>A small glyph and a footnote label, naming a group inside an inset block.</summary>
    public static void SubLabel(string glyph, string text)
    {
        var look = Frame.Look;
        var start = ImGui.GetCursorScreenPos();
        var height = TextPaint.LineHeight(TextRole.Footnote, look, Frame.Scale);
        var size = Px(SubLabelGlyph);
        TextPaint.Icon(ImGui.GetWindowDrawList(), new Vector2(start.X + size * 0.5f, start.Y + height * 0.5f), glyph, size,
                       look.TertiaryLabel, look);
        ImGui.SetCursorScreenPos(new Vector2(start.X + size + Px(look.SpaceExtraSmall), start.Y));
        Gw.Text(text, TextRole.Footnote, look.SecondaryLabel);
    }

    /// <summary>
    /// A heading over a group of sections: a glyph and the title in Title2, lined up with
    /// the sections' content, with room above it. Returns its top, in the window's content
    /// coordinates, for scrolling to it.
    /// </summary>
    public static float CategoryHeader(string glyph, string title)
    {
        var look = Frame.Look;
        var scale = Frame.Scale;
        Space(look.SpaceLarge);
        var top = ImGui.GetCursorPosY();
        var start = ImGui.GetCursorScreenPos() + new Vector2(Px(look.SpaceLarge), 0f);
        var height = TextPaint.LineHeight(TextRole.Title2, look, scale);
        var size = Px(CategoryGlyph);
        var drawList = ImGui.GetWindowDrawList();
        TextPaint.Icon(drawList, new Vector2(start.X + size * 0.5f, start.Y + height * 0.5f), glyph, size, look.Label, look);
        TextPaint.Draw(drawList, new Vector2(start.X + size + Px(CategoryGap), start.Y), title, TextRole.Title2, look.Label,
                       look, scale);
        ImGui.Dummy(new Vector2(ImGui.GetContentRegionAvail().X, height));
        return top;
    }

    private static RowLayout LayoutRow(string title, string? subtitle, float trailing)
    {
        var look = Frame.Look;
        var scale = Frame.Scale;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var textLeft = start.X + Px(IconTile + IconGap);
        var textRight = start.X + width - trailing - (trailing > 0f ? Px(look.SpaceMedium) : 0f);
        textRight = MathF.Max(textLeft + Px(MinimumRowText), textRight);

        var titleHeight = TextPaint.LineHeight(TextRole.Body, look, scale);
        var subtitleHeight = string.IsNullOrEmpty(subtitle)
                                 ? 0f
                                 : Px(RowTextGap) + TextPaint.MeasureWrapped(subtitle, TextRole.Footnote, look, scale,
                                                                             textRight - textLeft, SubtitleLines).Y;
        var height = MathF.Max(Px(look.RowHeight), titleHeight + subtitleHeight + Px(look.SpaceMedium) * 2f);
        return new RowLayout(start, width, height, textLeft, textRight, titleHeight, subtitleHeight);
    }

    private static void PaintRow(RowLayout row, RowIcon icon, string title, string? subtitle)
    {
        var look = Frame.Look;
        var scale = Frame.Scale;
        var drawList = ImGui.GetWindowDrawList();
        if (rowsInSection++ > 0)
            Hairline(row.TextLeft, row.Start.X + row.Width, row.Start.Y);

        DrawRowIcon(drawList, icon, new Vector2(row.Start.X + Px(IconTile) * 0.5f, row.Mid), look, scale);
        var top = row.Mid - (row.TitleHeight + row.SubtitleHeight) * 0.5f;
        TextPaint.DrawInBox(drawList, new Rect(new Vector2(row.TextLeft, top), new Vector2(row.TextRight, top + row.TitleHeight)),
                            title, TextRole.Body, look.Label, look, scale, TextAlign.Start, TextTruncation.End);
        if (!string.IsNullOrEmpty(subtitle))
        {
            var subtitleTop = top + row.TitleHeight + Px(RowTextGap);
            TextPaint.DrawWrapped(drawList, new Rect(new Vector2(row.TextLeft, subtitleTop), new Vector2(row.TextRight, subtitleTop + row.SubtitleHeight)),
                                  subtitle, TextRole.Footnote, look.SecondaryLabel, look, scale, SubtitleLines);
        }
    }

    private static void DrawRowIcon(ImDrawListPtr drawList, RowIcon icon, Vector2 center, Look look, float scale)
    {
        var size = Px(IconTile);
        if (icon.Flag is { } flag)
        {
            var height = size / Flags.Aspect;
            Flags.Draw(drawList, new Vector2(center.X - size * 0.5f, center.Y - height * 0.5f), height, flag);
            return;
        }

        var tile = Rect.FromSize(center - new Vector2(size * 0.5f), new Vector2(size));
        Paint.Fill(drawList, tile, Corners.All(Px(look.RadiusSmall)), look.CornerStyle, look.Accent);
        if (icon.Glyph is { } glyph)
            TextPaint.Icon(drawList, center, glyph, Px(IconTileGlyph), look.OnAccent, look);
        else if (icon.Text is { } text)
            TextPaint.DrawInBox(drawList, tile, text, TextRole.Headline, look.OnAccent, look, scale, TextAlign.Center,
                                TextTruncation.None);
    }

    // Rows tile with no gap: the cursor ends exactly at the row's bottom.
    private static void Finish(RowLayout row)
    {
        ImGui.SetCursorScreenPos(row.Start);
        ImGui.Dummy(new Vector2(row.Width, MathF.Max(0f, row.Height - ImGui.GetStyle().ItemSpacing.Y)));
    }

    private static void Hairline(float left, float right, float y) =>
        ImGui.GetWindowDrawList().AddRectFilled(new Vector2(left, y), new Vector2(right, y + Px(1f)),
                                                Accessible.Separator(Frame.Look).ToAbgr());

    private static void DrawChevronRight(ImDrawListPtr drawList, Vector2 center, float size, Color color)
    {
        var half = size * 0.5f;
        var rise = size * 0.28f;
        drawList.PathLineTo(center + new Vector2(-rise, -half));
        drawList.PathLineTo(center + new Vector2(rise, 0f));
        drawList.PathLineTo(center + new Vector2(-rise, half));
        drawList.PathStroke(color.ToAbgr(), ImDrawFlags.None, Px(1.5f));
    }
}
