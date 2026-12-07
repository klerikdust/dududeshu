using System;
using Dalamud.Bindings.ImGui;
using Glasswork;
using Glasswork.Backend;

namespace SamplePlugin.Windows;

/// <summary>
/// How much of a long list is loaded: one page at first, the next each time the list is
/// scrolled near its end. The rows loaded are still drawn only while in view (a clipper
/// does that), so a list of thousands costs a page until someone scrolls through it.
/// </summary>
internal sealed class LoadMore
{
    private const int PageSize = 100;

    private int loaded = PageSize;

    /// <summary>The rows to lay out, of <paramref name="total"/>.</summary>
    public int Count(int total) => Math.Min(loaded, total);

    /// <summary>Back to one page, for a list that now holds something else (a new search).</summary>
    public void Reset() => loaded = PageSize;

    /// <summary>
    /// After the rows, inside the list's scrolling child: says how many are loaded while
    /// more remain (<paramref name="format"/> takes the loaded count and the total), and
    /// loads the next page once the view is within a screen of the end. A first page
    /// shorter than the view fills it on the frames that follow.
    /// </summary>
    public void DrawFooter(int total, string format)
    {
        if (loaded >= total)
            return;

        var look = Frame.Look;
        Ui.Space(look.SpaceSmall);
        Gw.TextWrapped(string.Format(format, loaded, total), TextRole.Footnote, look.TertiaryLabel);
        Ui.Space(look.SpaceSmall);
        if (ImGui.GetScrollMaxY() - ImGui.GetScrollY() <= ImGui.GetWindowHeight())
            loaded += PageSize;
    }
}
