using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Glasswork.Backend;
using SamplePlugin.Services;

namespace SamplePlugin.Windows.Pages;

/// <summary>
/// Every setting on one page, in three categories, each under a heading with its glyph:
/// Languages (the window's language, what chat is translated into and from, and the
/// readings shown with it), Chat (how translated chat is handled, and which channels)
/// and Glossary (its sources, the order they're tried in, and collecting new lines).
/// Every row carries an icon (a flag for a language). Buttons under the title jump to a
/// category. The master switch lives in the title bar.
/// </summary>
internal sealed class SettingsPage : AppPage
{
    private const float ColumnWidth = 170f;
    private const int MaxColumns = 4;

    private static readonly string[] Languages = ["en", "ja", "zh-TW", "id"];

    // Labels carry their ids, so a channel keeps its checkbox state whatever its neighbours are.
    private static readonly (XivChatType Type, string Label)[] MainChannels =
    [
        (XivChatType.Say, "Say##chan_say"),
        (XivChatType.Yell, "Yell##chan_yell"),
        (XivChatType.Shout, "Shout##chan_shout"),
        (XivChatType.Party, "Party##chan_party"),
        (XivChatType.Alliance, "Alliance##chan_alliance"),
        (XivChatType.FreeCompany, "Free Company##chan_fc"),
        (XivChatType.TellIncoming, "Tell (incoming)##chan_tell"),
        (XivChatType.NoviceNetwork, "Novice Network##chan_novice"),
        (XivChatType.PvPTeam, "PvP Team##chan_pvp"),
    ];

    private static readonly (XivChatType Type, string Label)[] CrossWorldLinkshells =
    [
        (XivChatType.CrossLinkShell1, "CWLS 1##chan_cwls1"),
        (XivChatType.CrossLinkShell2, "CWLS 2##chan_cwls2"),
        (XivChatType.CrossLinkShell3, "CWLS 3##chan_cwls3"),
        (XivChatType.CrossLinkShell4, "CWLS 4##chan_cwls4"),
        (XivChatType.CrossLinkShell5, "CWLS 5##chan_cwls5"),
        (XivChatType.CrossLinkShell6, "CWLS 6##chan_cwls6"),
        (XivChatType.CrossLinkShell7, "CWLS 7##chan_cwls7"),
        (XivChatType.CrossLinkShell8, "CWLS 8##chan_cwls8"),
    ];

    private static readonly (XivChatType Type, string Label)[] Linkshells =
    [
        (XivChatType.Ls1, "LS 1##chan_ls1"),
        (XivChatType.Ls2, "LS 2##chan_ls2"),
        (XivChatType.Ls3, "LS 3##chan_ls3"),
        (XivChatType.Ls4, "LS 4##chan_ls4"),
        (XivChatType.Ls5, "LS 5##chan_ls5"),
        (XivChatType.Ls6, "LS 6##chan_ls6"),
        (XivChatType.Ls7, "LS 7##chan_ls7"),
        (XivChatType.Ls8, "LS 8##chan_ls8"),
    ];

    private static readonly XivChatType[] AllChannels =
        MainChannels.Concat(CrossWorldLinkshells).Concat(Linkshells).Select(c => c.Type).ToArray();

    // The categories, in page order: the heading's glyph and its title.
    private static readonly (string Glyph, string TitleKey)[] Categories =
    [
        (FontAwesomeIcon.Language.ToIconString(), "tab.languages"),
        (FontAwesomeIcon.Comments.ToIconString(), "section.chat"),
        (FontAwesomeIcon.Book.ToIconString(), "tab.glossary"),
    ];

    private static readonly string AllGlyph = FontAwesomeIcon.CheckDouble.ToIconString();
    private static readonly string NoneGlyph = FontAwesomeIcon.Times.ToIconString();
    private static readonly string UpGlyph = FontAwesomeIcon.ArrowUp.ToIconString();
    private static readonly string DownGlyph = FontAwesomeIcon.ArrowDown.ToIconString();
    private static readonly string MainChannelsGlyph = FontAwesomeIcon.CommentDots.ToIconString();
    private static readonly string CrossWorldGlyph = FontAwesomeIcon.Globe.ToIconString();
    private static readonly string LinkshellGlyph = FontAwesomeIcon.Link.ToIconString();

    private readonly Action openReview;
    private readonly float[] categoryTops = new float[Categories.Length];
    private int jumpTo = -1;

    // The target-language drop-down's items, named in the window's language.
    private readonly (string Code, string Label)[] targetItems = new (string, string)[Languages.Length];
    private string targetItemsLanguage = string.Empty;

    public SettingsPage(Plugin plugin, Action openReview)
        : base(plugin)
    {
        this.openReview = openReview;
    }

    public override void Draw()
    {
        if (jumpTo >= 0)
        {
            ImGui.SetScrollY(categoryTops[jumpTo]);
            jumpTo = -1;
        }

        Ui.PageHeader(T("nav.settings"));
        DrawJumps();

        categoryTops[0] = Ui.CategoryHeader(Categories[0].Glyph, T(Categories[0].TitleKey));
        DrawLanguages();
        DrawTranslateFrom();
        DrawReadings();

        categoryTops[1] = Ui.CategoryHeader(Categories[1].Glyph, T(Categories[1].TitleKey));
        DrawChat();
        DrawChannels();

        categoryTops[2] = Ui.CategoryHeader(Categories[2].Glyph, T(Categories[2].TitleKey));
        DrawSources();
        DrawPriority();
        DrawCollecting();
    }

    /// <summary>A button per category under the title, scrolling to it.</summary>
    private void DrawJumps()
    {
        var look = Frame.Look;
        var indent = Ui.Px(look.SpaceLarge);
        ImGui.Indent(indent);
        for (var i = 0; i < Categories.Length; i++)
        {
            if (i > 0)
                ImGui.SameLine(0f, Ui.Px(look.SpaceSmall));
            using var id = ImRaii.PushId(i);
            if (Gw.Button(T(Categories[i].TitleKey), ButtonStyle.Default, ButtonSize.Small, Categories[i].Glyph))
                jumpTo = i;
        }

        ImGui.Unindent(indent);
    }

    // ── Languages ────────────────────────────────────────────────────────────

    private void DrawLanguages()
    {
        if (Ui.BeginSection())
        {
            var locale = Math.Max(0, Array.FindIndex(Localization.AvailableLocales, l => l.Code == Configuration.UiLanguage));
            if (Ui.IconFlagComboRow(RowIcon.Of(FontAwesomeIcon.Desktop), T("section.uiLanguage"), ref locale,
                                    Localization.AvailableLocales))
            {
                Configuration.UiLanguage = Localization.AvailableLocales[locale].Code;
                Configuration.Save();
            }

            var target = Math.Max(0, Array.IndexOf(Languages, Configuration.TargetLanguage));
            if (Ui.IconFlagComboRow(RowIcon.Of(FontAwesomeIcon.Bullseye), T("section.translateInto"), ref target, TargetItems()))
            {
                Configuration.TargetLanguage = Languages[target];
                Configuration.Save();
            }
        }

        Ui.EndSection();
    }

    private (string Code, string Label)[] TargetItems()
    {
        if (targetItemsLanguage != Configuration.UiLanguage)
        {
            targetItemsLanguage = Configuration.UiLanguage;
            for (var i = 0; i < Languages.Length; i++)
                targetItems[i] = (Languages[i], T($"lang.{Languages[i]}"));
        }
        return targetItems;
    }

    private void DrawTranslateFrom()
    {
        if (Ui.BeginSection(T("section.translateFrom")))
        {
            foreach (var code in Languages)
            {
                var on = Configuration.EnabledSourceLanguages.Contains(code);
                if (Ui.IconToggleRow(RowIcon.FlagOf(code), T($"lang.{code}"), ref on))
                {
                    if (on) Configuration.EnabledSourceLanguages.Add(code);
                    else Configuration.EnabledSourceLanguages.Remove(code);
                    Configuration.Save();
                }
            }
        }

        Ui.EndSection();
    }

    private void DrawReadings()
    {
        if (Ui.BeginSection(T("section.reading")))
        {
            Ui.IconSettingRow(Configuration, RowIcon.Letter("あ"), T("enable.romaji"), T("tooltip.romaji"),
                              () => Configuration.ShowRomaji, v => Configuration.ShowRomaji = v);
            Ui.IconSettingRow(Configuration, RowIcon.Letter("中"), T("enable.pinyin"), null,
                              () => Configuration.ShowPinyin, v => Configuration.ShowPinyin = v);
        }

        Ui.EndSection();
    }

    // ── Chat ─────────────────────────────────────────────────────────────────

    private void DrawChat()
    {
        if (Ui.BeginSection())
        {
            Ui.IconSettingRow(Configuration, RowIcon.Of(FontAwesomeIcon.UserSlash), T("enable.ignoreOwn"), null,
                              () => Configuration.IgnoreOwnMessages, v => Configuration.IgnoreOwnMessages = v);
            Ui.IconSettingRow(Configuration, RowIcon.Of(FontAwesomeIcon.Smile), T("enable.translateEmotes"), T("tooltip.translateEmotes"),
                              () => Configuration.TranslateEmoteMessages, v => Configuration.TranslateEmoteMessages = v);
            Ui.IconSettingRow(Configuration, RowIcon.Of(FontAwesomeIcon.Terminal), T("enable.useEcho"), T("tooltip.useEcho"),
                              () => Configuration.UseEchoChannel, v => Configuration.UseEchoChannel = v);
            Ui.IconSettingRow(Configuration, RowIcon.Of(FontAwesomeIcon.Users), T("enable.translatePfMenu"), T("tooltip.translatePfMenu"),
                              () => Configuration.TranslatePartyFinderContextMenu, v => Configuration.TranslatePartyFinderContextMenu = v);
        }

        Ui.EndSection();
    }

    /// <summary>How many channels are on with All / None, then a grid of checkboxes per kind of channel.</summary>
    private void DrawChannels()
    {
        if (Ui.BeginSection(T("section.channels")))
        {
            var enabled = AllChannels.Count(Configuration.EnabledChannels.Contains);
            // A fixed id: the title's count changes, the row's remembered layout shouldn't.
            Ui.BeginIconRow(RowIcon.Of(FontAwesomeIcon.Hashtag), string.Format(T("channels.count"), enabled, AllChannels.Length),
                            null, "##channelCount");
            if (Gw.Button(T("channels.all"), ButtonStyle.Default, ButtonSize.Small, AllGlyph))
            {
                Configuration.EnabledChannels.UnionWith(AllChannels);
                Configuration.Save();
            }

            ImGui.SameLine(0f, Ui.Px(Frame.Look.SpaceExtraSmall));
            if (Gw.Button(T("channels.none"), ButtonStyle.Default, ButtonSize.Small, NoneGlyph))
            {
                Configuration.EnabledChannels.ExceptWith(AllChannels);
                Configuration.Save();
            }

            Ui.EndIconRow();

            Ui.BeginInsetBlock();
            DrawChannelGroup(MainChannelsGlyph, T("channels.group.main"), MainChannels);
            DrawChannelGroup(CrossWorldGlyph, T("channels.group.cwls"), CrossWorldLinkshells);
            DrawChannelGroup(LinkshellGlyph, T("channels.group.ls"), Linkshells);
            Ui.EndInsetBlock();
        }

        Ui.EndSection();
    }

    private void DrawChannelGroup(string glyph, string title, (XivChatType Type, string Label)[] channels)
    {
        Ui.SubLabel(glyph, title);
        var left = ImGui.GetCursorPosX();
        var width = ImGui.GetContentRegionAvail().X;
        var columns = Math.Clamp((int)(width / Ui.Px(ColumnWidth)), 1, MaxColumns);
        var columnWidth = width / columns;
        for (var i = 0; i < channels.Length; i++)
        {
            var (type, label) = channels[i];
            if (i % columns != 0)
                ImGui.SameLine(left + columnWidth * (i % columns));

            var on = Configuration.EnabledChannels.Contains(type);
            if (Gw.Checkbox(ref on, label))
            {
                if (on) Configuration.EnabledChannels.Add(type);
                else Configuration.EnabledChannels.Remove(type);
                Configuration.Save();
            }
        }

        Ui.Space(Frame.Look.SpaceSmall);
    }

    // ── Glossary ─────────────────────────────────────────────────────────────

    /// <summary>One switch per source, each saying what it is, how big it is and where it applies.</summary>
    private void DrawSources()
    {
        if (Ui.BeginSection(T("section.sources"), T("sources.note")))
        {
            Ui.IconSettingRow(Configuration, SourceIcon(GlossarySource.Verified), T("source.verified"), T("tooltip.verified"),
                              () => Configuration.UseFfxivGlossary, v => Configuration.UseFfxivGlossary = v,
                              string.Format(T("source.verified.about"), Plugin.VerifiedGlossaryCount));
            Ui.IconSettingRow(Configuration, SourceIcon(GlossarySource.Collected), T("source.collected"), T("tooltip.collected"),
                              () => Configuration.UseNativeLines, v => Configuration.UseNativeLines = v,
                              string.Format(T("source.collected.about"), Plugin.SharedNativeLineCount, Plugin.Collector.Count));
            Ui.IconSettingRow(Configuration, SourceIcon(GlossarySource.Personal), T("source.personal"), T("tooltip.personal"),
                              () => Configuration.UsePersonalGlossary, v => Configuration.UsePersonalGlossary = v,
                              string.Format(T("source.personal.about"), Plugin.UserGlossary.Count));
        }

        Ui.EndSection();
    }

    /// <summary>
    /// The sources in the order they are tried, each moved with up and down buttons,
    /// and Google fixed under them as the last step.
    /// </summary>
    private void DrawPriority()
    {
        var look = Frame.Look;
        var order = Configuration.GlossaryOrder();
        var move = -1;
        var by = 0;
        if (Ui.BeginSection(T("section.priority"), T("priority.note")))
        {
            for (var i = 0; i < order.Length; i++)
            {
                var source = order[i];
                // Keyed by the source, so a row keeps its layout when it moves.
                Ui.BeginIconRow(SourceIcon(source), $"{i + 1}   {T(NameKey(source))}",
                                Configuration.Uses(source) ? null : T("priority.off"), $"##priority{(int)source}");
                using (ImRaii.Disabled(i == 0))
                {
                    if (Gw.IconButton(UpGlyph, ButtonStyle.Plain, ButtonSize.Small, T("priority.up")))
                        (move, by) = (i, -1);
                }

                // SameLine alone can leave the second button a few pixels off the first.
                var top = ImGui.GetItemRectMin().Y;
                ImGui.SameLine(0f, Ui.Px(look.SpaceExtraSmall));
                ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, top));
                using (ImRaii.Disabled(i == order.Length - 1))
                {
                    if (Gw.IconButton(DownGlyph, ButtonStyle.Plain, ButtonSize.Small, T("priority.down")))
                        (move, by) = (i, 1);
                }

                Ui.EndIconRow();
            }

            Ui.IconRow(RowIcon.Of(FontAwesomeIcon.Globe), $"{order.Length + 1}   {T("source.google")}", T("priority.google"));
        }

        Ui.EndSection();

        if (move >= 0)
        {
            (order[move], order[move + by]) = (order[move + by], order[move]);
            Configuration.GlossaryPriority = order;
            Configuration.Save();
        }
    }

    private void DrawCollecting()
    {
        if (Ui.BeginSection(T("section.collecting")))
        {
            Ui.IconSettingRow(Configuration, RowIcon.Of(FontAwesomeIcon.Download), T("enable.collect"), T("tooltip.collect"),
                              () => Configuration.CollectGlossaryCandidates, v => Configuration.CollectGlossaryCandidates = v);
            var collected = Plugin.Collector.Count;
            if (Ui.IconLinkRow(RowIcon.Of(FontAwesomeIcon.BookOpen), string.Format(T("button.review"), collected),
                               string.Format(T("glossary.stats"), collected, Plugin.UserGlossary.Count), "##openReview"))
                openReview();
        }

        Ui.EndSection();
    }

    private static RowIcon SourceIcon(GlossarySource source) => source switch
    {
        GlossarySource.Verified => RowIcon.Of(FontAwesomeIcon.CheckCircle),
        GlossarySource.Personal => RowIcon.Of(FontAwesomeIcon.User),
        _ => RowIcon.Of(FontAwesomeIcon.Inbox),
    };

    private static string NameKey(GlossarySource source) => source switch
    {
        GlossarySource.Personal => "source.personal",
        GlossarySource.Verified => "source.verified",
        _ => "source.collected",
    };
}
