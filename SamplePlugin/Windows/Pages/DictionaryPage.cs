using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Glasswork;
using Glasswork.Backend;
using SamplePlugin.Services;

namespace SamplePlugin.Windows.Pages;

/// <summary>
/// Every line the plugin knows, Verified, Personal and Collected condensed into one list of
/// small cards, for players who'd rather look a wording up than type a command. A card
/// shows the Japanese and its English, Indonesian and Traditional Chinese, each behind its
/// flag with a button that copies it, the sources as capsule tags, and the romaji of a
/// Verified entry's Japanese. Every wording is a borderless text field: it can be selected
/// and copied by hand, and a change is saved to the player's Personal glossary when the
/// field is left (<see cref="DictionaryEdits"/>). A blank wording is a field to fill in.
/// The New entry button adds an entry from any two of the four languages. A filter beside
/// the search shows one source at a time. Everything loads only when needed: the list is
/// built the first time the page opens, searched off the draw thread, laid out a page at a
/// time as it's scrolled, and only the rows of cards in view are drawn.
/// </summary>
internal sealed class DictionaryPage : AppPage
{
    private const float FlagHeight = 13f;
    private const float MinimumListHeight = 160f;
    private const float MinimumCardWidth = 300f;
    private const float MinimumSearchWidth = 220f;
    private const float FilterCellPadding = 28f;
    private const float FieldPadding = 5f;
    private const float TagPadding = 7f;
    private const float TagGap = 4f;
    private const float TagExtraHeight = 4f;
    private const float ReadingMinimumWidth = 24f;
    private const float NewEntryWidth = 440f;
    private const float NewButtonWidth = 150f;
    private const float SelectionAlpha = 0.55f;
    private const float CollectedTagAlpha = 0.6f;
    private const int MaxFieldLength = 256;
    private const int MaxCachedWidths = 4096;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(2);

    private static readonly string CopyGlyph = FontAwesomeIcon.Copy.ToIconString();
    private static readonly string SearchGlyph = FontAwesomeIcon.Search.ToIconString();
    private static readonly string LoadingGlyph = FontAwesomeIcon.Spinner.ToIconString();
    private static readonly string AddGlyph = FontAwesomeIcon.Plus.ToIconString();
    private static readonly string SaveGlyph = FontAwesomeIcon.Save.ToIconString();
    private static readonly string InfoGlyph = FontAwesomeIcon.InfoCircle.ToIconString();

    // A card's lines, top to bottom, and the New entry form's fields.
    private static readonly string[] Languages = ["ja", "en", "id", "zh-TW"];
    private static readonly string[] FieldIds = ["##ja", "##en", "##id", "##zh"];
    private static readonly string[] NewFieldIds = ["##newJa", "##newEn", "##newId", "##newZh"];

    // The filter's choices after "All".
    private static readonly GlossarySource[] FilterSources = [GlossarySource.Verified, GlossarySource.Personal, GlossarySource.Collected];

    // The long vowels romaji writes with a macron, all outside Latin-1.
    private const string MacronVowels = "āīūēō";

    private sealed record Built(string Edits, int Collected, int Serial, IReadOnlyList<DictionaryEntry> Entries);

    private sealed record Notice(string Text, ToastKind Kind);

    // A wording saved on this page, shown in its card until a rebuilt list has it.
    private readonly record struct Pending(string? Text, int Serial);

    private IReadOnlyList<DictionaryEntry> entries = Array.Empty<DictionaryEntry>();
    private bool loaded;
    private string builtEdits = string.Empty;
    private int builtCollected;
    private bool checkCollected = true;
    private DateTime checkedAt = DateTime.MinValue;
    private int building;

    // Both set off the draw thread and taken up on the next frame: a finished build,
    // and the outcome of a copy (the clipboard can be held by another process a moment).
    private Built? pendingBuild;
    private Notice? pendingNotice;

    private string search = string.Empty;
    private readonly LazySearch<DictionaryEntry> results = new(Texts);
    private readonly LoadMore load = new();
    private bool listToTop;
    private float clearSearchWidth;

    // 0 is everything; otherwise only entries FilterSources[filter - 1] lists.
    private int filter;
    private bool filterChanged;
    private IReadOnlyList<DictionaryEntry> filtered = Array.Empty<DictionaryEntry>();
    private IReadOnlyList<DictionaryEntry>? filteredFrom;
    private int filteredBy = -1;

    // The field being edited, what's typed in it so far, and whether it was drawn this
    // frame: one scrolled out of view loses ImGui's focus without a deactivation, so its
    // text is saved at the end of the frame instead.
    private string? editKey;
    private string editLang = string.Empty;
    private DictionaryEntry? editEntry;
    private string editBuffer = string.Empty;
    private bool editSeen;
    private int editSerial;
    private readonly Dictionary<(string Key, string Lang), Pending> pending = new();

    // The New entry form.
    private bool newOpen;
    private bool newFocus;
    private string newJapanese = string.Empty;
    private string newEnglish = string.Empty;
    private string newIndonesian = string.Empty;
    private string newChinese = string.Empty;
    private bool newPhrase = true;
    private Vector2 newButtonSize;

    // Worked out once per UI language and text size: names, hints, tooltips, the filter's
    // width and the widths of texts.
    private readonly Dictionary<(string Text, TextRole Role), float> widths = new();
    private readonly string[] copyTooltips = new string[Languages.Length];
    private readonly string[] addHints = new string[Languages.Length];
    private readonly string[] languageNames = new string[Languages.Length];
    private readonly string[] sourceNames = new string[3];
    private readonly string[] filterLabels = new string[FilterSources.Length + 1];
    private float filterWidth;
    private int readingFontGeneration = -1;
    private bool fontHasMacrons = true;
    private readonly Dictionary<string, string> spelledOut = new();
    private string cachedLanguage = string.Empty;
    private float cachedScale;
    private float cachedTextScale;

    public DictionaryPage(Plugin plugin)
        : base(plugin) { }

    public override void OnShown()
    {
        checkedAt = DateTime.MinValue;
        checkCollected = true;
    }

    public override void Draw()
    {
        editSeen = false;
        CheckForChanges();
        if (Interlocked.Exchange(ref pendingBuild, null) is { } built)
            TakeBuild(built);
        if (Interlocked.Exchange(ref pendingNotice, null) is { } notice)
            Gw.Toast(notice.Text, notice.Kind);

        var look = Frame.Look;
        SyncCaches(look);
        DrawHeader(look);
        DrawToolbar(look);
        Ui.Space(look.SpaceExtraSmall);
        DrawBody(look);

        if (editKey != null && !editSeen)
            CommitLostEdit();
        DrawNewEntry(look);
    }

    private void TakeBuild(Built built)
    {
        entries = built.Entries;
        builtEdits = built.Edits;
        builtCollected = built.Collected;
        loaded = true;
        // The list now has every change saved before the build began.
        foreach (var key in pending.Where(p => p.Value.Serial <= built.Serial).Select(p => p.Key).ToList())
            pending.Remove(key);
    }

    private void DrawBody(Look look)
    {
        var list = Filtered();
        results.Update(search, list);
        if (results.NewQuery || filterChanged)
        {
            load.Reset();
            listToTop = true;
            filterChanged = false;
        }

        if (!loaded)
        {
            Ui.IconLine(LoadingGlyph, T("dict.loading"), look.TertiaryLabel);
            return;
        }

        var visible = results.Results;
        var count = !results.IsActive ? string.Format(T("dict.count"), list.Count)
                    : results.IsSearching ? T("list.searching")
                    : string.Format(T("review.matches"), visible.Count);
        Gw.TextWrapped(count, TextRole.Footnote, look.SecondaryLabel);
        if (visible.Count == 0)
        {
            if (results.IsActive && !results.IsSearching)
                Ui.IconLine(SearchGlyph, T("review.noMatch"), look.TertiaryLabel);
            return;
        }

        Ui.Space(look.SpaceExtraSmall);
        DrawList(visible, look);
    }

    /// <summary>The title and what the page is for, with the New entry button at the right.</summary>
    private void DrawHeader(Look look)
    {
        var scale = Frame.Scale;
        var drawList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        // The button is measured as it's drawn, so the text makes room for last frame's size.
        var button = newButtonSize.X > 0f
                         ? newButtonSize
                         : new Vector2(Ui.Px(NewButtonWidth), Ui.ItemHeight(Ui.Px(look.ControlHeightLarge)));
        var textRight = MathF.Max(start.X + width * 0.4f, start.X + width - button.X - Ui.Px(look.SpaceMedium));

        var titleHeight = TextPaint.LineHeight(TextRole.Title, look, scale);
        TextPaint.Draw(drawList, start, T("nav.dictionary"), TextRole.Title, look.Label, look, scale);
        var introTop = start.Y + titleHeight;
        var introHeight = TextPaint.DrawWrapped(drawList, new Rect(new Vector2(start.X, introTop), new Vector2(textRight, introTop + titleHeight * 8f)),
                                                T("dict.intro"), TextRole.Footnote, look.SecondaryLabel, look, scale);

        ImGui.SetCursorScreenPos(new Vector2(start.X + width - button.X, start.Y));
        if (Gw.Button(T("dict.new"), ButtonStyle.Prominent, ButtonSize.Large, AddGlyph))
            OpenNewEntry();
        newButtonSize = ImGui.GetItemRectSize();

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, MathF.Max(titleHeight + introHeight, newButtonSize.Y)));
        Ui.Space(look.SpaceMedium);
    }

    /// <summary>The search box and, beside it (under it when the window is narrow), the source filter.</summary>
    private void DrawToolbar(Look look)
    {
        var available = ImGui.GetContentRegionAvail().X;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var inline = available - filterWidth - spacing >= Ui.Px(MinimumSearchWidth);
        Ui.SearchField("##dictionarySearch", ref search, T("dict.search"), T("review.searchClear"), ref clearSearchWidth,
                       inline ? available - filterWidth - spacing : 0f);
        if (inline)
            ImGui.SameLine(0f, spacing);

        ImGui.SetNextItemWidth(MathF.Min(filterWidth, ImGui.GetContentRegionAvail().X));
        var selected = filter;
        if (Gw.Segmented(ref selected, filterLabels) && selected != filter)
        {
            filter = selected;
            filterChanged = true;
        }
    }

    private IReadOnlyList<DictionaryEntry> Filtered()
    {
        if (ReferenceEquals(filteredFrom, entries) && filteredBy == filter)
            return filtered;

        filteredFrom = entries;
        filteredBy = filter;
        var source = filter > 0 ? FilterSources[filter - 1] : (GlossarySource?)null;
        filtered = source is { } only ? entries.Where(e => e.Sources.Contains(only)).ToList() : entries;
        return filtered;
    }

    /// <summary>
    /// Builds the list in the background the first time the page opens, and again only
    /// when it's stale. While the page is open that means the player's own changes (an
    /// entry changed here or on the Review page, a new source order); lines collected from
    /// chat meanwhile are picked up the next time the page is opened, so a busy chat
    /// doesn't rebuild it every few seconds.
    /// </summary>
    private void CheckForChanges()
    {
        var now = DateTime.UtcNow;
        if (now - checkedAt < CheckInterval)
            return;
        checkedAt = now;

        var edits = Plugin.DictionaryEditsKey();
        var collectedVersion = Plugin.Collector.Version;
        var stale = !loaded || edits != builtEdits || (checkCollected && collectedVersion != builtCollected);
        if (!stale)
        {
            checkCollected = false;
            return;
        }
        if (Interlocked.CompareExchange(ref building, 1, 0) != 0)
            return;
        checkCollected = false;

        var serial = editSerial;
        _ = Task.Run(() =>
        {
            IReadOnlyList<DictionaryEntry> built;
            try
            {
                built = Plugin.BuildDictionary();
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning($"[dudu的書] dictionary build failed: {ex.Message}");
                built = Array.Empty<DictionaryEntry>();
            }
            finally
            {
                Volatile.Write(ref building, 0);
            }

            pendingBuild = new Built(edits, collectedVersion, serial, built);
        });
    }

    // What a search looks through: every wording, and the other wordings /jp recognises.
    private static IEnumerable<string?> Texts(DictionaryEntry entry)
    {
        yield return entry.Japanese;
        yield return entry.English;
        yield return entry.Indonesian;
        yield return entry.Chinese;
        foreach (var alias in entry.Aliases)
            yield return alias;
    }

    /// <summary>
    /// The cards in a scrolling child that fills the rest of the page, as many to a row as
    /// fit: the pages loaded so far are laid out, and of those only the rows in view are drawn.
    /// </summary>
    private void DrawList(IReadOnlyList<DictionaryEntry> visible, Look look)
    {
        var height = MathF.Max(ImGui.GetContentRegionAvail().Y, Ui.Px(MinimumListHeight));
        using var list = ImRaii.Child("##dictionaryList", new Vector2(0f, height), false);
        if (!list)
            return;
        if (listToTop)
        {
            ImGui.SetScrollY(0f);
            listToTop = false;
        }

        var width = ImGui.GetContentRegionAvail().X;
        var gap = Ui.Px(look.SpaceSmall);
        var columns = Math.Max(1, (int)((width + gap) / (Ui.Px(MinimumCardWidth) + gap)));
        var cardWidth = (width - gap * (columns - 1)) / columns;
        var line = Ui.Px(look.ControlHeightSmall);
        var pad = Ui.Px(look.SpaceSmall);
        var cardHeight = line * Languages.Length + pad * 2f;
        var count = load.Count(visible.Count);
        var rows = (count + columns - 1) / columns;

        // The wordings are ImGui text fields with no frame until hovered or edited,
        // exactly one line of a card tall.
        var fieldPadding = new Vector2(Ui.Px(FieldPadding), MathF.Max(0f, (line - ImGui.GetFontSize()) * 0.5f));
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero)
                     .Push(ImGuiStyleVar.FramePadding, fieldPadding)
                     .Push(ImGuiStyleVar.FrameRounding, Ui.Px(look.RadiusSmall))
                     .Push(ImGuiStyleVar.FrameBorderSize, 0f))
        using (ImRaii.PushColor(ImGuiCol.FrameBg, 0u)
                     .Push(ImGuiCol.FrameBgHovered, look.SecondaryFill.ToAbgr())
                     .Push(ImGuiCol.FrameBgActive, look.Fill.ToAbgr())
                     .Push(ImGuiCol.Text, look.Label.ToAbgr())
                     .Push(ImGuiCol.TextDisabled, look.TertiaryLabel.ToAbgr())
                     .Push(ImGuiCol.TextSelectedBg, look.Accent.WithAlpha(SelectionAlpha).ToAbgr()))
        {
            // Every row is the same height, so the clipper can skip the ones out of view.
            var clipper = new ImGuiListClipper();
            clipper.Begin(rows, cardHeight + gap);
            while (clipper.Step())
            {
                for (var row = clipper.DisplayStart; row < clipper.DisplayEnd; row++)
                {
                    var top = ImGui.GetCursorScreenPos();
                    for (var column = 0; column < columns; column++)
                    {
                        var i = row * columns + column;
                        if (i >= count)
                            break;
                        DrawCard(visible[i], new Vector2(top.X + (cardWidth + gap) * column, top.Y),
                                 new Vector2(cardWidth, cardHeight), line, pad, look);
                    }

                    ImGui.SetCursorScreenPos(top);
                    ImGui.Dummy(new Vector2(width, cardHeight + gap));
                }
            }
        }

        load.DrawFooter(visible.Count, T("list.more"));
    }

    /// <summary>
    /// One card: a line per language with its flag, the wording as a field, and a copy
    /// button at the right; the Japanese line also carries the sources as tags.
    /// </summary>
    private void DrawCard(DictionaryEntry entry, Vector2 min, Vector2 size, float line, float pad, Look look)
    {
        var scale = Frame.Scale;
        var drawList = ImGui.GetWindowDrawList();
        Paint.Fill(drawList, Rect.FromSize(min, size), Corners.All(Ui.Px(look.RadiusMedium)), look.CornerStyle,
                   look.SecondaryBackground);

        var gap = Ui.Px(look.SpaceExtraSmall);
        var flagHeight = Ui.Px(FlagHeight);
        var left = min.X + pad;
        var textLeft = left + flagHeight * Flags.Aspect + gap;
        var copyLeft = min.X + size.X - pad - line;

        // By its key, not its place in the list, so a field being edited keeps its
        // focus when the list is rebuilt or filtered under it.
        using var id = ImRaii.PushId(entry.Key);
        for (var k = 0; k < Languages.Length; k++)
        {
            var top = min.Y + pad + line * k;
            Flags.Draw(drawList, new Vector2(left, top + (line - flagHeight) * 0.5f), flagHeight, Languages[k]);
            var fieldRight = copyLeft - gap;
            if (k == 0)
                fieldRight = DrawTags(drawList, entry.Sources, top, line, fieldRight, look, scale) - gap;

            var text = DisplayText(entry, Languages[k]);
            var box = new Rect(new Vector2(textLeft, top), new Vector2(MathF.Max(textLeft + line, fieldRight), top + line));
            DrawField(drawList, entry, k, text, box, look, scale);
            if (text != null && Ui.GlyphButton($"##copy{k}", CopyGlyph, new Vector2(copyLeft, top), line, copyTooltips[k]))
                Copy(text);
        }
    }

    /// <summary>
    /// The sources that list the entry as capsules, highest ranked first, right-aligned
    /// ending at <paramref name="right"/>; returns where they start.
    /// </summary>
    private float DrawTags(ImDrawListPtr drawList, IReadOnlyList<GlossarySource> sources, float top, float line, float right,
                           Look look, float scale)
    {
        var height = TextPaint.LineHeight(TextRole.Caption, look, scale) + Ui.Px(TagExtraHeight);
        var y = top + (line - height) * 0.5f;
        var padding = Ui.Px(TagPadding);
        var tagGap = Ui.Px(TagGap);
        var x = right;
        for (var i = sources.Count - 1; i >= 0; i--)
        {
            var source = sources[i];
            var name = sourceNames[(int)source];
            var tagWidth = Width(name, TextRole.Caption, look, scale) + padding * 2f;
            x -= tagWidth;
            var tag = new Rect(new Vector2(x, y), new Vector2(x + tagWidth, y + height));
            var capsule = Corners.All(height * 0.5f);
            // Verified stands out the most; Collected is only outlined.
            var ink = look.Label;
            switch (source)
            {
                case GlossarySource.Verified:
                    Paint.Fill(drawList, tag, capsule, look.CornerStyle, look.Accent);
                    ink = look.OnAccent;
                    break;
                case GlossarySource.Personal:
                    Paint.Fill(drawList, tag, capsule, look.CornerStyle, look.Fill);
                    break;
                default:
                    Paint.Stroke(drawList, tag, capsule, look.CornerStyle, look.TertiaryLabel.WithAlpha(CollectedTagAlpha), Ui.Px(1f));
                    ink = look.SecondaryLabel;
                    break;
            }

            TextPaint.DrawInBox(drawList, tag, name, TextRole.Caption, ink, look, scale, TextAlign.Center, TextTruncation.None);
            x -= tagGap;
        }

        return x + tagGap;
    }

    /// <summary>
    /// One wording as a text field: selectable and copyable by hand, and saved to Personal
    /// when changed and left. The Japanese of an entry Verified or Collected also lists is
    /// read-only, since it's what ties the entry to them. The Japanese of a Verified entry
    /// is followed by its romaji.
    /// </summary>
    private void DrawField(ImDrawListPtr drawList, DictionaryEntry entry, int k, string? text, Rect box, Look look, float scale)
    {
        var lang = Languages[k];
        var editing = editKey == entry.Key && editLang == lang;
        var readOnly = lang == "ja" && !entry.IsPersonalOnly;
        var value = editing ? editBuffer : text ?? string.Empty;

        ImGui.SetCursorScreenPos(box.Min);
        ImGui.SetNextItemWidth(box.Width);
        ImGui.InputTextWithHint(FieldIds[k], readOnly ? string.Empty : addHints[k], ref value, MaxFieldLength,
                                readOnly ? ImGuiInputTextFlags.ReadOnly : ImGuiInputTextFlags.None);
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();

        if (!readOnly && ImGui.IsItemActivated())
        {
            editKey = entry.Key;
            editLang = lang;
            editEntry = entry;
            editing = true;
        }
        if (editing)
        {
            editBuffer = value;
            editSeen = true;
            if (ImGui.IsItemDeactivated())
            {
                editKey = null;
                Commit(entry, lang, value);
            }
        }

        if (active && !readOnly)
            Paint.Stroke(drawList, new Rect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax()), Corners.All(Ui.Px(look.RadiusSmall)),
                         look.CornerStyle, look.FocusRing, Ui.Px(1f));
        if (editing || text == null)
            return;

        var padding = Ui.Px(FieldPadding);
        var textWidth = ImGui.CalcTextSize(text).X;
        if (lang == "ja" && entry.Romaji is { } marked)
        {
            var romaji = Readable(marked, look);
            var romajiBox = new Rect(new Vector2(box.X + padding + textWidth + Ui.Px(look.SpaceSmall), box.Y),
                                     new Vector2(box.Max.X - padding, box.Max.Y));
            if (romajiBox.Width >= Ui.Px(ReadingMinimumWidth))
                TextPaint.DrawInBox(drawList, romajiBox, romaji, TextRole.Footnote, look.TertiaryLabel, look, scale,
                                    TextAlign.Start, TextTruncation.End);
            if (romajiBox.Width < Width(romaji, TextRole.Footnote, look, scale))
                Gw.TooltipFor(hovered, $"{text}\n{romaji}");
        }
        else if (textWidth > box.Width - padding * 2f)
        {
            Gw.TooltipFor(hovered, text);
        }
    }

    /// <summary>
    /// <paramref name="romaji"/> as the font can draw it. Long vowels are written with
    /// macrons (arigatō, rīpā), which are outside Latin-1, all the game's face may have;
    /// without them they are spelled out the way players type them (arigatou, riipaa),
    /// which reads better than missing-glyph boxes. ō is written "ou", its usual spelling,
    /// so the rare おお word comes out with "ou" too. Checked again whenever Glasswork's
    /// fonts change.
    /// </summary>
    private string Readable(string romaji, Look look)
    {
        var fonts = Frame.Fonts;
        if (fonts.Generation != readingFontGeneration)
        {
            readingFontGeneration = fonts.Generation;
            var font = fonts.Font(TextRole.Footnote, FontWeight.Regular, look.Type.Size(TextRole.Footnote) * Frame.Scale);
            var hasMacrons = MacronVowels.All(vowel => HasGlyph(font, vowel));
            if (hasMacrons != fontHasMacrons)
                Plugin.Log.Information($"[dudu的書] romaji shown {(hasMacrons ? "with macrons" : "with long vowels spelled out")} (font generation {fonts.Generation})");
            fontHasMacrons = hasMacrons;
        }
        if (fontHasMacrons)
            return romaji;

        if (!spelledOut.TryGetValue(romaji, out var plain))
        {
            var sb = new StringBuilder(romaji.Length + 8);
            foreach (var c in romaji)
            {
                sb.Append(c switch
                {
                    'ā' => "aa",
                    'ī' => "ii",
                    'ū' => "uu",
                    'ē' => "ee",
                    'ō' => "ou",
                    _ => c.ToString(),
                });
            }
            spelledOut[romaji] = plain = sb.ToString();
        }
        return plain;
    }

    private static unsafe bool HasGlyph(ImFontPtr font, char c) => font.FindGlyphNoFallback(c) != null;

    // A wording as the card shows it: what was saved here last, until the rebuilt list has it.
    private string? DisplayText(DictionaryEntry entry, string lang) =>
        pending.Count > 0 && pending.TryGetValue((entry.Key, lang), out var saved) ? saved.Text : entry.TextOf(lang);

    private DictionaryEntry WithPending(DictionaryEntry entry) =>
        pending.Count == 0
            ? entry
            : entry with
            {
                Japanese = DisplayText(entry, "ja") ?? string.Empty,
                English = DisplayText(entry, "en"),
                Indonesian = DisplayText(entry, "id"),
                Chinese = DisplayText(entry, "zh-TW"),
            };

    // The field being edited scrolled out of view (or the list under it went away).
    private void CommitLostEdit()
    {
        var entry = editEntry;
        var lang = editLang;
        editKey = null;
        if (entry != null)
            Commit(entry, lang, editBuffer);
    }

    /// <summary>Saves a changed wording to Personal and says what became of it.</summary>
    private void Commit(DictionaryEntry entry, string lang, string typed)
    {
        var outcome = DictionaryEdits.Edit(Plugin.UserGlossary, WithPending(entry), lang, typed);
        switch (outcome)
        {
            case EditOutcome.Unchanged:
                return;
            case EditOutcome.NeedTwo:
                Gw.Toast(T("entry.needTwo"), ToastKind.Error);
                return;
            case EditOutcome.Keep:
                Gw.Toast(T("dict.keep"), ToastKind.Info);
                return;
            case EditOutcome.Taken:
                Gw.Toast(T("dict.taken"), ToastKind.Error);
                return;
        }

        Saved();
        var cleared = string.IsNullOrWhiteSpace(typed);
        // Ranked under Verified, a Personal wording doesn't show where Verified has one.
        var outranked = lang != "ja" && entry.Verified?.TextOf(lang) != null && !Configuration.PersonalBeforeVerified();
        if (outcome == EditOutcome.Reverted || cleared)
        {
            // Blank falls back to what the next source says, Verified first.
            pending[(entry.Key, lang)] = new Pending(entry.Verified?.TextOf(lang) ?? (cleared ? null : typed.Trim()), editSerial);
            Gw.Toast(T(outcome == EditOutcome.Reverted ? "dict.reverted" : SavedMessage()), ToastKind.Success);
        }
        else if (outranked)
        {
            Gw.Toast(T("dict.savedBelow"), ToastKind.Info);
        }
        else
        {
            pending[(entry.Key, lang)] = new Pending(typed.Trim(), editSerial);
            Gw.Toast(T(SavedMessage()), ToastKind.Success);
        }
    }

    // After anything is saved: the glossary reloads and the list is rebuilt at once.
    private void Saved()
    {
        Plugin.ReloadGlossary();
        editSerial++;
        checkedAt = DateTime.MinValue;
    }

    // Saved, and whether translations will use it yet.
    private string SavedMessage() => Configuration.UsePersonalGlossary ? "dict.saved" : "dict.savedOff";

    private void OpenNewEntry()
    {
        newJapanese = newEnglish = newIndonesian = newChinese = string.Empty;
        newPhrase = true;
        newOpen = true;
        newFocus = true;
    }

    /// <summary>
    /// The New entry form in a dialog: the four languages, at least two of them filled
    /// in, and whether the entry is a whole chat line or a term used inside sentences.
    /// </summary>
    private void DrawNewEntry(Look look)
    {
        if (!Gw.Dialog("##dictionaryNew", ref newOpen, T("dict.new"), new Vector2(NewEntryWidth, 0f)))
            return;

        Gw.TextWrapped(T("dict.new.note"), TextRole.Footnote, look.SecondaryLabel);
        Ui.Space(look.SpaceSmall);
        NewField(0, ref newJapanese, look);
        NewField(1, ref newEnglish, look);
        NewField(2, ref newIndonesian, look);
        NewField(3, ref newChinese, look);
        Ui.Space(look.SpaceSmall);
        Gw.Toggle(ref newPhrase, T("review.phrase"));
        Gw.Tooltip(T("tooltip.phrase"));

        var filled = new[] { newJapanese, newEnglish, newIndonesian, newChinese }.Count(t => !string.IsNullOrWhiteSpace(t));
        if (filled >= 2 && string.IsNullOrWhiteSpace(newJapanese))
        {
            Ui.Space(look.SpaceExtraSmall);
            Ui.IconLine(InfoGlyph, T("dict.new.noJapanese"), look.SecondaryLabel);
        }

        Ui.Space(look.SpaceMedium);
        using (ImRaii.Disabled(filled < 2))
        {
            if (Gw.Button(T("dict.new.save"), ButtonStyle.Prominent, ButtonSize.Regular, SaveGlyph))
                SaveNewEntry();
        }
        ImGui.SameLine();
        if (Gw.Button(T("dict.new.cancel"), ButtonStyle.Plain, ButtonSize.Regular))
            newOpen = false;

        Gw.EndDialog();
    }

    private void NewField(int k, ref string value, Look look)
    {
        var drawList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var labelHeight = TextPaint.LineHeight(TextRole.Footnote, look, Frame.Scale);
        var flagHeight = Ui.Px(FlagHeight);
        Flags.Draw(drawList, new Vector2(start.X, start.Y + (labelHeight - flagHeight) * 0.5f), flagHeight, Languages[k]);
        ImGui.SetCursorScreenPos(new Vector2(start.X + flagHeight * Flags.Aspect + Ui.Px(look.SpaceExtraSmall), start.Y));
        Gw.Text(languageNames[k], TextRole.Footnote, look.SecondaryLabel);

        if (k == 0 && newFocus)
        {
            ImGui.SetKeyboardFocusHere();
            newFocus = false;
        }
        using (ImRaii.PushId(NewFieldIds[k]))
            Gw.TextField(ref value, default, default, MaxFieldLength);
    }

    private void SaveNewEntry()
    {
        var outcome = DictionaryEdits.Create(Plugin.UserGlossary, newJapanese, newEnglish, newIndonesian, newChinese, newPhrase);
        if (outcome == EditOutcome.NeedTwo)
        {
            Gw.Toast(T("entry.needTwo"), ToastKind.Error);
            return;
        }

        Saved();
        newOpen = false;
        Gw.Toast(T(outcome == EditOutcome.Updated ? "dict.new.updated" : SavedMessage()), ToastKind.Success);
    }

    /// <summary>Works out again what depends on the UI language or the text size.</summary>
    private void SyncCaches(Look look)
    {
        var language = Configuration.UiLanguage;
        var scale = Frame.Scale;
        var textScale = look.Type.TextScale;
        if (language == cachedLanguage && scale == cachedScale && textScale == cachedTextScale)
            return;

        cachedLanguage = language;
        cachedScale = scale;
        cachedTextScale = textScale;
        widths.Clear();
        for (var k = 0; k < Languages.Length; k++)
        {
            languageNames[k] = T($"lang.{Languages[k]}");
            copyTooltips[k] = string.Format(T("dict.copy"), languageNames[k]);
            addHints[k] = string.Format(T("dict.add"), languageNames[k]);
        }

        sourceNames[(int)GlossarySource.Personal] = T("source.personal");
        sourceNames[(int)GlossarySource.Verified] = T("source.verified");
        sourceNames[(int)GlossarySource.Collected] = T("source.collected");
        filterLabels[0] = T("dict.filter.all");
        for (var i = 0; i < FilterSources.Length; i++)
            filterLabels[i + 1] = sourceNames[(int)FilterSources[i]];

        // Equal cells, each wide enough for the longest name.
        var cell = filterLabels.Max(label => TextPaint.Measure(label, TextRole.Body, look, scale).X) + Ui.Px(FilterCellPadding);
        filterWidth = cell * filterLabels.Length;
    }

    // Texts are measured the first time they're drawn and remembered.
    private float Width(string text, TextRole role, Look look, float scale)
    {
        if (widths.TryGetValue((text, role), out var width))
            return width;
        if (widths.Count >= MaxCachedWidths)
            widths.Clear();
        return widths[(text, role)] = TextPaint.Measure(text, role, look, scale).X;
    }

    private void Copy(string text)
    {
        var copied = string.Format(T("dict.copied"), text);
        var failed = T("dict.copyFailed");
        _ = Task.Run(() =>
        {
            bool success;
            try
            {
                success = Win32Clipboard.SetText(text);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning($"[dudu的書] clipboard copy failed: {ex.Message}");
                success = false;
            }

            pendingNotice = success ? new Notice(copied, ToastKind.Success) : new Notice(failed, ToastKind.Error);
        });
    }
}
