using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Glasswork;
using Glasswork.Backend;
using SamplePlugin.Services;
using SamplePlugin.Windows.Pages;

namespace SamplePlugin.Windows.Shell;

/// <summary>
/// dudu的書's one window, drawn with Glasswork instead of ImGui's own chrome: a
/// header bar of its own that drags the window and folds it down to itself, a rail
/// of page icons on the left and the page on the right, in dudu's one greyscale
/// Look (<see cref="Theme"/>).
/// </summary>
public sealed class AppWindow : Window, IDisposable
{
    public enum Page { Settings, Review, Dictionary }

    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
        ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove;

    private const float RailWidth = 76f;
    private const float ContentPadding = 32f;
    private const float MinimumWidth = 640f;
    private const float MinimumBodyHeight = 420f;
    private const float MaxRounding = 14f;
    private const float PageRevealMs = 240f;
    private const float PageSlide = 10f;
    private const float CollapseMs = 260f;
    private const float GripSize = 12f;
    private const float GripInset = 4f;

    private static readonly Vector2 DefaultSize = new(880f, 720f);
    private static readonly Vector2 Unbounded = new(float.MaxValue, float.MaxValue);
    private static readonly WindowSizeConstraints CompactConstraints = new()
    {
        MinimumSize = new Vector2(MinimumWidth, HeaderBar.Height),
        MaximumSize = Unbounded,
    };
    private static readonly WindowSizeConstraints ExpandedConstraints = new()
    {
        MinimumSize = new Vector2(MinimumWidth, HeaderBar.Height + MinimumBodyHeight),
        MaximumSize = Unbounded,
    };

    private readonly Plugin plugin;
    private readonly AppPage[] pages;

    private Page page = Page.Settings;
    private long pageShownTick = Environment.TickCount64;
    private bool resetScroll;

    // Collapsing to the header bar: collapse runs 0 (expanded) → 1 (just the bar).
    private bool compact;
    private float collapse;
    private float collapseFrom;
    private long collapseTick;
    private bool sizeDriven;
    private Vector2 expandedSize = DefaultSize;
    private IDisposable? chrome;

    public AppWindow(Plugin plugin)
        : base("dudu的書###DuduBookApp", BaseFlags)
    {
        this.plugin = plugin;
        pages =
        [
            new SettingsPage(plugin, () => Show(Page.Review)),
            new ReviewPage(plugin),
            new DictionaryPage(plugin),
        ];

        Size = DefaultSize;
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = ExpandedConstraints;
        AllowPinning = false;
        AllowClickthrough = false;
    }

    public void Dispose() { }

    public void Show(Page target)
    {
        if (page != target)
        {
            page = target;
            pageShownTick = Environment.TickCount64;
            resetScroll = true;
            // A closed window tells the page from OnOpen instead.
            if (IsOpen)
                pages[(int)page].OnShown();
        }

        if (compact)
            ToggleCompact();
        IsOpen = true;
    }

    /// <summary>Opens on <paramref name="target"/>, or closes when it's already showing.</summary>
    public void TogglePage(Page target)
    {
        if (IsOpen && page == target && !compact)
            IsOpen = false;
        else
            Show(target);
    }

    public void ToggleCompact()
    {
        compact = !compact;
        collapseFrom = collapse;
        collapseTick = Environment.TickCount64;
    }

    public override void OnOpen()
    {
        pageShownTick = Environment.TickCount64;
        pages[(int)page].OnShown();
    }

    public override void PreDraw()
    {
        chrome = PushChrome(Frame.Look);
        AdvanceCollapse();

        var wasSizeDriven = sizeDriven;
        sizeDriven = compact || collapse > 0f;
        Flags = BaseFlags;
        if (sizeDriven)
            Flags |= ImGuiWindowFlags.NoResize;
        SizeConstraints = sizeDriven ? CompactConstraints : ExpandedConstraints;

        if (sizeDriven)
        {
            var height = expandedSize.Y + (HeaderBar.Height - expandedSize.Y) * collapse;
            Size = new Vector2(expandedSize.X, height);
            SizeCondition = ImGuiCond.Always;
        }
        else if (wasSizeDriven)
        {
            Size = expandedSize;
            SizeCondition = ImGuiCond.Always;
        }
        else
        {
            SizeCondition = ImGuiCond.FirstUseEver;
        }
    }

    public override void PostDraw()
    {
        chrome?.Dispose();
        chrome = null;
    }

    public override void Draw()
    {
        var look = Frame.Look;
        var scale = ImGuiHelpers.GlobalScale;
        var windowPos = ImGui.GetWindowPos();
        var windowSize = ImGui.GetWindowSize();
        var drawList = ImGui.GetWindowDrawList();
        var headerHeight = HeaderBar.Height * scale;
        if (HeaderBar.HandleDrag(windowPos, windowSize.X, headerHeight))
            ToggleCompact();

        if (collapse >= 0.999f)
        {
            HeaderBar.Draw(this, plugin, windowPos, windowSize.X, headerHeight, compact: true);
            return;
        }

        if (!sizeDriven)
            expandedSize = windowSize / scale;

        HeaderBar.Draw(this, plugin, windowPos, windowSize.X, headerHeight, compact: false);

        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, MathF.Max(0.001f, 1f - collapse)))
            DrawBody(windowPos, windowSize, headerHeight);

        if (!sizeDriven)
            DrawResizeGrip(drawList, windowPos + windowSize, look);
    }

    private void DrawBody(Vector2 windowPos, Vector2 windowSize, float headerHeight)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var railWidth = RailWidth * scale;
        var bodyTop = windowPos.Y + headerHeight;
        var bodyHeight = windowSize.Y - headerHeight;
        if (bodyHeight < 1f)
            return;

        ImGui.SetCursorScreenPos(new Vector2(windowPos.X, bodyTop));
        using (var rail = ImRaii.Child("##duduRail", new Vector2(railWidth, bodyHeight), false,
                                       ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (rail.Success && NavRail.Draw(page, T) is { } target)
                Show(target);
        }

        ImGui.SetCursorScreenPos(new Vector2(windowPos.X + railWidth, bodyTop));
        var padding = ContentPadding * scale;
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(padding, padding * 0.8f)))
        using (var content = ImRaii.Child("##duduPage", new Vector2(windowSize.X - railWidth, bodyHeight), false,
                                          ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (content)
                DrawPage();
        }
    }

    private void DrawPage()
    {
        if (resetScroll)
        {
            ImGui.SetScrollY(0f);
            resetScroll = false;
        }

        // A switched-to page fades in and settles from a little below.
        var reveal = Frame.Look.ReduceMotion
            ? 1f
            : EaseOutCubic(Math.Clamp((Environment.TickCount64 - pageShownTick) / PageRevealMs, 0f, 1f));
        if (reveal < 1f)
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (1f - reveal) * PageSlide * ImGuiHelpers.GlobalScale);

        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, MathF.Max(0.001f, reveal * ImGui.GetStyle().Alpha)))
            pages[(int)page].Draw();
    }

    private void AdvanceCollapse()
    {
        var target = compact ? 1f : 0f;
        var span = MathF.Abs(target - collapseFrom);
        if (Frame.Look.ReduceMotion || span <= 0.0001f)
        {
            collapse = target;
            return;
        }

        var t = Math.Clamp((Environment.TickCount64 - collapseTick) / (CollapseMs * span), 0f, 1f);
        collapse = collapseFrom + (target - collapseFrom) * EaseInOutCubic(t);
    }

    private static void DrawResizeGrip(ImDrawListPtr drawList, Vector2 corner, Look look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var grip = GripSize * scale;
        var inset = GripInset * scale;
        var anchor = corner - new Vector2(inset, inset);
        var hovered = ImGui.IsMouseHoveringRect(corner - new Vector2(grip + inset, grip + inset), corner);
        var color = (hovered ? look.SecondaryLabel : look.TertiaryLabel).ToAbgr();
        for (var line = 1; line <= 3; line++)
        {
            var offset = line * grip / 3f;
            drawList.AddLine(anchor - new Vector2(offset, 0f), anchor - new Vector2(0f, offset), color, 1.4f * scale);
        }
    }

    /// <summary>The Look's colours on ImGui's own window parts, around ImGui.Begin.</summary>
    private static IDisposable PushChrome(Look look)
    {
        // No outline anywhere: the window, its children and its pop-ups stand on their shade alone.
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, Rounding(look) * scale)
            .Push(ImGuiStyleVar.WindowBorderSize, 0f)
            .Push(ImGuiStyleVar.WindowPadding, Vector2.Zero)
            .Push(ImGuiStyleVar.ChildBorderSize, 0f)
            .Push(ImGuiStyleVar.PopupBorderSize, 0f)
            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(12f, 10f) * scale)
            .Push(ImGuiStyleVar.ScrollbarSize, 9f * scale)
            .Push(ImGuiStyleVar.ScrollbarRounding, 9f * scale);
        var color = ImRaii.PushColor(ImGuiCol.WindowBg, look.Background.ToVector4())
            .Push(ImGuiCol.ChildBg, Vector4.Zero)
            .Push(ImGuiCol.Border, Vector4.Zero)
            .Push(ImGuiCol.Text, look.Label.ToVector4())
            .Push(ImGuiCol.TextDisabled, look.TertiaryLabel.ToVector4())
            .Push(ImGuiCol.TextSelectedBg, look.Accent.WithAlpha(0.35f).ToVector4())
            .Push(ImGuiCol.ScrollbarBg, Vector4.Zero)
            .Push(ImGuiCol.ScrollbarGrab, look.Fill.ToVector4())
            .Push(ImGuiCol.ScrollbarGrabHovered, look.SecondaryLabel.ToVector4())
            .Push(ImGuiCol.ScrollbarGrabActive, look.Label.ToVector4())
            .Push(ImGuiCol.ResizeGrip, Vector4.Zero)
            .Push(ImGuiCol.ResizeGripHovered, Vector4.Zero)
            .Push(ImGuiCol.ResizeGripActive, Vector4.Zero);
        return new ChromeScope(style, color);
    }

    // The window rounds like a card, but no further than this.
    private static float Rounding(Look look) => MathF.Min(look.RadiusLarge, MaxRounding);

    private string T(string key) => Localization.Get(plugin.Configuration.UiLanguage, key);

    private static float EaseOutCubic(float t)
    {
        var u = 1f - t;
        return 1f - u * u * u;
    }

    private static float EaseInOutCubic(float t) =>
        t < 0.5f ? 4f * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 3f) * 0.5f;

    private sealed class ChromeScope(IDisposable style, IDisposable color) : IDisposable
    {
        public void Dispose()
        {
            color.Dispose();
            style.Dispose();
        }
    }
}
