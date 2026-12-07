using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Glasswork;
using Glasswork.Backend;

namespace SamplePlugin.Windows;

/// <summary>Small pieces the app window's pages share, drawn with Glasswork.</summary>
internal static partial class Ui
{
    private const float GlyphSize = 14f;
    private const float SmallGlyphSize = 12f;
    private const int MaxSearchLength = 64;
    private const float FlagHeight = 14f;
    private const float ChevronWidth = 9f;
    private const float CheckWidth = 11f;

    private const ImGuiWindowFlags ListFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
                                               ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
                                               ImGuiWindowFlags.NoSavedSettings;

    private static readonly string InfoGlyph = FontAwesomeIcon.InfoCircle.ToIconString();
    private static readonly string SearchGlyph = FontAwesomeIcon.Search.ToIconString();
    private static readonly string ClearSearchGlyph = FontAwesomeIcon.Times.ToIconString();

    public static float Px(float logical) => logical * Frame.Scale;

    /// <summary>
    /// The height a control drawn <paramref name="drawnPixels"/> tall takes as an item:
    /// Glasswork pads it to the Look's minimum hit height and centres the drawing inside,
    /// so a control placed by hand is placed by this height.
    /// </summary>
    public static float ItemHeight(float drawnPixels) => MathF.Max(drawnPixels, Px(Frame.Look.MinHit));

    /// <summary>A settings row: the title (and <paramref name="subtitle"/> under it) on the left,
    /// a switch on the right, and the explanation behind an info glyph when there is one.
    /// True on the frame it flips.</summary>
    public static bool ToggleRow(string title, ref bool value, string? help = null, string? subtitle = null)
    {
        if (string.IsNullOrEmpty(subtitle))
            Gw.BeginRow(title);
        else
            Gw.BeginRow(title, subtitle);
        if (help != null)
        {
            HelpGlyph(help);
            ImGui.SameLine(0f, Px(Frame.Look.SpaceExtraSmall));
        }

        var changed = Gw.Toggle(ref value, "##toggle"u8);
        Gw.EndRow();
        return changed;
    }

    /// <summary>A <see cref="ToggleRow"/> bound to a configuration flag; saves on change.</summary>
    public static void SettingRow(Configuration configuration, string title, string? help, Func<bool> get, Action<bool> set,
                                  string? subtitle = null)
    {
        var value = get();
        if (ToggleRow(title, ref value, help, subtitle))
        {
            set(value);
            configuration.Save();
        }
    }

    /// <summary>A settings row holding a drop-down. True on the frame another item is picked.</summary>
    public static bool ComboRow(string title, ref int selected, string[] items, float width = 210f)
    {
        Gw.BeginRow(title);
        ImGui.SetNextItemWidth(Px(width));
        var changed = Gw.ComboBox(ref selected, items);
        Gw.EndRow();
        return changed;
    }

    /// <summary>
    /// A settings row holding a drop-down of locales, each shown with its flag. Glasswork's
    /// drop-down lists text only, so this one draws its own field and list with the geometry
    /// and colours Glasswork's uses. True on the frame another item is picked.
    /// </summary>
    public static bool FlagComboRow(string title, ref int selected, ReadOnlySpan<(string Code, string Label)> items,
                                    float width = 240f)
    {
        Gw.BeginRow(title);
        var changed = FlagCombo(ref selected, items, width);
        Gw.EndRow();
        return changed;
    }

    private static bool FlagCombo(ref int selected, ReadOnlySpan<(string Code, string Label)> items, float width)
    {
        var look = Frame.Look;
        var scale = Frame.Scale;
        var drawList = ImGui.GetWindowDrawList();
        var fieldHeight = Px(look.ControlHeight);
        var itemHeight = ItemHeight(fieldHeight);
        var start = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##flagCombo", new Vector2(Px(width), itemHeight));
        var popupId = ImGui.GetID("##flagComboList");

        var top = start.Y + (itemHeight - fieldHeight) * 0.5f;
        var field = new Rect(new Vector2(start.X, top), new Vector2(start.X + Px(width), top + fieldHeight));
        var corners = Corners.All(look.CapsuleControls ? fieldHeight * 0.5f : MathF.Min(Px(look.RadiusMedium), fieldHeight * 0.5f));
        var open = ImGuiP.IsPopupOpen(popupId, ImGuiPopupFlags.None);
        Paint.Fill(drawList, field, corners, look.CornerStyle, Accessible.Surface(look, look.TertiaryBackground));
        Paint.Stroke(drawList, field, corners, look.CornerStyle, open ? look.Accent : Accessible.Separator(look), Px(1f));

        var pad = Px(look.SpaceMedium);
        var chevron = Px(ChevronWidth);
        var current = items[Math.Clamp(selected, 0, items.Length - 1)];
        DrawFlagLabel(drawList, field, current.Code, current.Label, field.Max.X - pad - chevron - Px(look.SpaceSmall),
                      look.Label, look, scale);
        DrawChevron(drawList, new Vector2(field.Max.X - pad - chevron * 0.5f, field.Center.Y), chevron, look.SecondaryLabel);

        if (clicked)
            ImGui.OpenPopup(popupId, ImGuiPopupFlags.None);
        return DrawFlagList(popupId, field, ref selected, items, look, scale);
    }

    /// <summary>The open list, under the field (over it when there's no room below), one row per item.</summary>
    private static bool DrawFlagList(uint popupId, Rect field, ref int selected, ReadOnlySpan<(string Code, string Label)> items,
                                     Look look, float scale)
    {
        if (!ImGuiP.IsPopupOpen(popupId, ImGuiPopupFlags.None))
            return false;

        var pad = Px(look.SpaceSmall);
        var rowHeight = ItemHeight(Px(look.ControlHeight));
        var height = rowHeight * items.Length + pad * 2f;
        var gap = Px(look.SpaceExtraSmall);
        var y = field.Max.Y + gap;
        var viewport = ImGui.GetMainViewport();
        if (y + height > viewport.WorkPos.Y + viewport.WorkSize.Y)
            y = MathF.Max(viewport.WorkPos.Y, field.Y - gap - height);
        ImGui.SetNextWindowPos(new Vector2(field.X, y));
        ImGui.SetNextWindowSize(new Vector2(field.Width, height));

        // ImGui's own popup frame is cleared; the card is painted like Glasswork's lists.
        var radius = Corners.All(Px(look.RadiusMedium));
        ImGui.PushStyleColor(ImGuiCol.PopupBg, 0u);
        ImGui.PushStyleColor(ImGuiCol.Border, 0u);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(pad, pad));
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, radius.TopLeft);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 0f);
        var visible = ImGuiP.BeginPopupEx(popupId, ListFlags);
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor(2);
        if (!visible)
            return false;

        DrawListCard(look, radius);
        var drawList = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var rowPad = Px(look.SpaceMedium);
        var check = Px(CheckWidth);
        var rowCorners = Corners.All(Px(look.RadiusSmall));
        var changed = false;
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        for (var i = 0; i < items.Length; i++)
        {
            ImGui.PushID(i);
            var start = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##entry", new Vector2(width, rowHeight));
            var row = new Rect(start, start + new Vector2(width, rowHeight));
            if (ImGui.IsItemActive())
                Paint.Fill(drawList, row, rowCorners, look.CornerStyle, look.Fill);
            else if (ImGui.IsItemHovered())
                Paint.Fill(drawList, row, rowCorners, look.CornerStyle, look.SecondaryFill);

            // The picked item reads in the accent with a check, as in Glasswork's lists.
            var picked = i == selected;
            DrawFlagLabel(drawList, row, items[i].Code, items[i].Label, row.Max.X - rowPad - check - Px(look.SpaceSmall),
                          picked ? look.Accent : look.Label, look, scale);
            if (picked)
                DrawCheck(drawList, new Vector2(row.Max.X - rowPad - check * 0.5f, row.Center.Y), check, look.Accent);

            if (pressed)
            {
                changed = i != selected;
                selected = i;
                ImGui.CloseCurrentPopup();
            }

            ImGui.PopID();
        }

        ImGui.PopStyleVar();
        ImGui.EndPopup();
        return changed;
    }

    /// <summary>The list's card: shadow, the Look's panel material and a hairline, drawn past the popup's clip.</summary>
    private static void DrawListCard(Look look, Corners radius)
    {
        var drawList = ImGui.GetWindowDrawList();
        var card = Rect.FromSize(ImGui.GetWindowPos(), ImGui.GetWindowSize());
        var blur = Px(look.SpaceMedium);
        var offset = new Vector2(0f, Px(look.SpaceExtraSmall) * 0.5f);
        var margin = new Vector2(blur + offset.Y);
        drawList.PushClipRect(card.Min - margin, card.Max + margin, false);
        Paint.Shadow(drawList, card, radius, look.CornerStyle, look.ShadowColor, blur, offset);
        Paint.Material(drawList, card, radius, look.CornerStyle, look.PanelMaterial, look, Frame.Glass, Frame.Scale, 1f);
        Paint.Stroke(drawList, card, radius, look.CornerStyle, Accessible.Separator(look), Px(1f));
        drawList.PopClipRect();
    }

    /// <summary>A flag at the row's leading inset, then <paramref name="label"/> up to <paramref name="right"/>.</summary>
    private static void DrawFlagLabel(ImDrawListPtr drawList, Rect row, string code, string label, float right, Color color,
                                      Look look, float scale)
    {
        var flagHeight = Px(FlagHeight);
        var left = row.X + Px(look.SpaceMedium);
        Flags.Draw(drawList, new Vector2(left, row.Center.Y - flagHeight * 0.5f), flagHeight, code);
        var textLeft = left + flagHeight * Flags.Aspect + Px(look.SpaceSmall);
        TextPaint.DrawInBox(drawList, new Rect(new Vector2(textLeft, row.Y), new Vector2(MathF.Max(textLeft, right), row.Max.Y)),
                            label, TextRole.Body, color, look, scale, TextAlign.Start, TextTruncation.End);
    }

    private static void DrawChevron(ImDrawListPtr drawList, Vector2 center, float width, Color color)
    {
        var half = width * 0.5f;
        var rise = width * 0.28f;
        drawList.PathLineTo(center + new Vector2(-half, -rise));
        drawList.PathLineTo(center + new Vector2(0f, rise));
        drawList.PathLineTo(center + new Vector2(half, -rise));
        drawList.PathStroke(color.ToAbgr(), ImDrawFlags.None, Px(1.5f));
    }

    private static void DrawCheck(ImDrawListPtr drawList, Vector2 center, float width, Color color)
    {
        drawList.PathLineTo(center + new Vector2(-0.45f, 0.02f) * width);
        drawList.PathLineTo(center + new Vector2(-0.12f, 0.33f) * width);
        drawList.PathLineTo(center + new Vector2(0.45f, -0.33f) * width);
        drawList.PathStroke(color.ToAbgr(), ImDrawFlags.None, Px(1.5f));
    }

    /// <summary>
    /// A search field across the line (or <paramref name="width"/> pixels of it, clear button
    /// included), with a clear button beside it while it holds text. The field is sized
    /// before the button is drawn, so <paramref name="clearWidth"/> carries the button's
    /// width over from the frame before. True on the frames the text changed.
    /// </summary>
    public static bool SearchField(string id, ref string text, string hint, string clearLabel, ref float clearWidth,
                                   float width = 0f)
    {
        var clear = text.Length > 0 && clearWidth > 0f ? clearWidth + ImGui.GetStyle().ItemSpacing.X : 0f;
        ImGui.SetNextItemWidth((width > 0f ? width : ImGui.GetContentRegionAvail().X) - clear);
        using var scope = ImRaii.PushId(id);
        var changed = Gw.TextField(ref text, hint, default, MaxSearchLength, leadingIcon: SearchGlyph);
        if (text.Length > 0)
        {
            ImGui.SameLine();
            if (Gw.IconButton(ClearSearchGlyph, ButtonStyle.Plain, ButtonSize.Regular, clearLabel))
            {
                text = string.Empty;
                changed = true;
            }

            clearWidth = ImGui.GetItemRectSize().X;
        }

        return changed;
    }

    /// <summary>
    /// A small square button showing <paramref name="glyph"/> with its top-left corner at
    /// <paramref name="min"/>, for dense lists: a Glasswork button is at least the Look's
    /// <c>MinHit</c> tall, which several to a list entry can't afford. It washes on hover
    /// and press like Glasswork's plain buttons. True on click.
    /// </summary>
    public static bool GlyphButton(string id, string glyph, Vector2 min, float size, string tooltip)
    {
        var look = Frame.Look;
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton(id, new Vector2(size));
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var drawList = ImGui.GetWindowDrawList();
        var rect = Rect.FromSize(min, new Vector2(size));
        if (hovered || held)
            Paint.Fill(drawList, rect, Corners.All(Px(look.RadiusSmall)), look.CornerStyle, held ? look.Fill : look.SecondaryFill);
        TextPaint.Icon(drawList, rect.Center, glyph, Px(SmallGlyphSize), hovered ? look.Label : look.SecondaryLabel, look);
        Gw.Tooltip(tooltip);
        return clicked;
    }

    /// <summary>An info glyph, as tall as a switch's item, that shows <paramref name="help"/> when hovered.</summary>
    public static void HelpGlyph(string help)
    {
        var look = Frame.Look;
        var height = ItemHeight(Px(look.SwitchSize.Y));
        ImGui.Dummy(new Vector2(Px(look.SwitchSize.Y) * 0.7f, height));
        var color = ImGui.IsItemHovered() ? look.SecondaryLabel : look.TertiaryLabel;
        var center = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) * 0.5f;
        TextPaint.Icon(ImGui.GetWindowDrawList(), center, InfoGlyph, Px(GlyphSize), color, look);
        Gw.Tooltip(help);
    }

    /// <summary>
    /// The page title. Sections inset their content by the Look's large spacing, and with
    /// no card drawn that inset is all that shows, so the title is inset to line up with
    /// it; a page without sections passes <paramref name="alignWithSections"/> false.
    /// </summary>
    public static void PageHeader(string title, string? subtitle = null, bool alignWithSections = true)
    {
        var look = Frame.Look;
        var indent = alignWithSections ? Px(look.SpaceLarge) : 0f;
        if (indent > 0f)
            ImGui.Indent(indent);
        // Title, one step over the Title2 of the Settings page's category headings.
        Gw.Text(title, TextRole.Title);
        if (!string.IsNullOrEmpty(subtitle))
            Gw.TextWrapped(subtitle, TextRole.Footnote, look.SecondaryLabel);
        if (indent > 0f)
            ImGui.Unindent(indent);
        ImGui.Dummy(new Vector2(0f, Px(look.SpaceMedium)));
    }

    /// <summary>
    /// A <see cref="Gw.BeginSection"/> with no card behind it: everything in the window
    /// sits on one layer, grouped by headers, spacing and row hairlines. Glasswork paints
    /// the card (and its soft shadow) from the Look's panel material and shadow colour,
    /// which tooltips and drop-down lists use too, so both are taken away only around
    /// the calls that paint the card.
    /// </summary>
    public static bool BeginSection(string? title = null, string? footer = null)
    {
        // The first icon row of a section has no separator above it.
        rowsInSection = 0;
        using (Flat())
        {
            if (footer != null)
                return Gw.BeginSection(title ?? string.Empty, footer);
            return title == null ? Gw.BeginSection() : Gw.BeginSection(title);
        }
    }

    public static void EndSection()
    {
        using (Flat())
            Gw.EndSection();
    }

    private static FlatScope Flat()
    {
        var look = Frame.Look;
        var scope = new FlatScope(look, look.PanelMaterial, look.ShadowColor);
        look.PanelMaterial = MaterialSpec.None;
        look.ShadowColor = look.ShadowColor.WithAlpha(0f);
        return scope;
    }

    private readonly struct FlatScope(Look look, MaterialSpec material, Color shadow) : IDisposable
    {
        public void Dispose()
        {
            look.PanelMaterial = material;
            look.ShadowColor = shadow;
        }
    }

    /// <summary>A glyph followed by wrapped text, both in <paramref name="color"/>.</summary>
    public static void IconLine(string glyph, string text, Color color)
    {
        var look = Frame.Look;
        var lineHeight = TextPaint.LineHeight(TextRole.Body, look, Frame.Scale);
        var start = ImGui.GetCursorScreenPos();
        TextPaint.Icon(ImGui.GetWindowDrawList(), start + new Vector2(lineHeight * 0.5f, lineHeight * 0.5f),
                       glyph, Px(GlyphSize), color, look);
        ImGui.SetCursorScreenPos(start + new Vector2(lineHeight + Px(look.SpaceSmall), 0f));
        Gw.TextWrapped(text, TextRole.Body, color);
    }

    public static void Space(float logical) => ImGui.Dummy(new Vector2(0f, Px(logical)));
}
