using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Glasswork;
using Glasswork.Backend;
using SamplePlugin.Services;

namespace SamplePlugin.Windows.Pages;

/// <summary>
/// Turns collected Japanese chat lines into the user's own glossary entries.
/// The left pane lists collected lines (or the user's entries); the right pane
/// edits one entry's en / zh-TW / id renderings.
/// </summary>
internal sealed class ReviewPage : AppPage
{
    private const int MaxFieldLength = 256;
    private const int MaxAliasesLength = 512;
    private const char AliasSeparator = '|';
    private const float TabsWidth = 340f;
    private const float PaneMinimum = 200f;
    private const float PanesMinimumHeight = 260f;
    private const float PanePadding = 12f;
    private const float NoticeTint = 0.14f;
    private const float GlyphSize = 14f;
    private const float FloatingSaveWidth = 160f;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    private static readonly string WarningGlyph = FontAwesomeIcon.ExclamationTriangle.ToIconString();
    private static readonly string PowerGlyph = FontAwesomeIcon.PowerOff.ToIconString();
    private static readonly string InboxGlyph = FontAwesomeIcon.Inbox.ToIconString();
    private static readonly string BookGlyph = FontAwesomeIcon.Book.ToIconString();
    private static readonly string PickGlyph = FontAwesomeIcon.HandPointLeft.ToIconString();
    private static readonly string FillGlyph = FontAwesomeIcon.Language.ToIconString();
    private static readonly string FillingGlyph = FontAwesomeIcon.Spinner.ToIconString();
    private static readonly string AddGlyph = FontAwesomeIcon.Plus.ToIconString();
    private static readonly string SaveGlyph = FontAwesomeIcon.Save.ToIconString();
    private static readonly string DeleteGlyph = FontAwesomeIcon.Trash.ToIconString();
    private static readonly string DismissGlyph = FontAwesomeIcon.EyeSlash.ToIconString();
    private static readonly string AliasGlyph = FontAwesomeIcon.Tags.ToIconString();
    private static readonly string SearchGlyph = FontAwesomeIcon.Search.ToIconString();
    private static readonly string SourceOffGlyph = FontAwesomeIcon.PowerOff.ToIconString();

    private readonly string[] tabLabels = new string[2];

    private IReadOnlyList<CollectedLine> collected = Array.Empty<CollectedLine>();
    private IReadOnlyList<UserGlossaryEntry> mine = Array.Empty<UserGlossaryEntry>();
    private DateTime refreshedAt = DateTime.MinValue;
    private int tab;
    private float split = 0.4f;

    // The search box filters both tabs, off the draw thread. The lists load a page at
    // a time as they're scrolled, and only the rows in view are drawn.
    private string search = string.Empty;
    private readonly LazySearch<CollectedLine> collectedSearch = new(l => [l.Japanese, l.Translation]);
    private readonly LazySearch<UserGlossaryEntry> mineSearch = new(Texts);
    private readonly LoadMore collectedLoad = new();
    private readonly LoadMore mineLoad = new();
    private bool collectedToTop;
    private bool mineToTop;
    private int recurring;

    // The entry being edited. originalJapanese is what it was selected as, so
    // an edit to the Japanese replaces that entry instead of adding a second.
    private string? originalJapanese;
    // What the Personal glossary knows the edited entry by; Japanese may be blank.
    private string? originalIdentity;
    private bool editingMine;
    private string japanese = string.Empty;
    private string english = string.Empty;
    private string chinese = string.Empty;
    private string indonesian = string.Empty;
    // Other wordings /jp should also recognise, '|'-separated as typed.
    private string englishAliases = string.Empty;
    private string chineseAliases = string.Empty;
    private string indonesianAliases = string.Empty;
    private bool phrase = true;
    private string hint = string.Empty;
    private int editVersion;
    private volatile bool filling;

    // Controls placed before they're drawn use the size they had last frame.
    private float turnOnWidth;
    private float clearSearchWidth;
    private Vector2 saveSize;

    public ReviewPage(Plugin plugin)
        : base(plugin) { }

    public override void OnShown() => refreshedAt = DateTime.MinValue;

    public override void Draw()
    {
        if (DateTime.UtcNow - refreshedAt > RefreshInterval)
            Refresh();

        var look = Frame.Look;
        Ui.PageHeader(T("nav.review"), T("review.intro"), alignWithSections: false);
        if (!Configuration.CollectGlossaryCandidates)
            DrawCollectionOffNotice(look);

        DrawTabs();
        Ui.Space(look.SpaceExtraSmall);
        DrawPanes(look);
    }

    /// <summary>Collected / mine.</summary>
    private void DrawTabs()
    {
        tabLabels[0] = T("review.tab.collected");
        tabLabels[1] = string.Format(T("review.tab.mine"), mine.Count);
        var selected = tab;
        ImGui.SetNextItemWidth(MathF.Min(Ui.Px(TabsWidth), ImGui.GetContentRegionAvail().X));
        if (Gw.Segmented(ref selected, tabLabels) && selected != tab)
        {
            // An entry being edited belongs to the tab it was picked from.
            tab = selected;
            Deselect();
        }
    }

    private void Refresh()
    {
        Plugin.RefreshUserGlossary();
        collected = Plugin.Collector.Snapshot();
        mine = Plugin.UserGlossary.Snapshot();
        recurring = collected.Count(l => l.IsRecurring);
        refreshedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// The search box at the top of the list pane, with a clear button while it holds text.
    /// Only the list under it scrolls, so it stays in reach however far down the list is.
    /// </summary>
    private void DrawSearch(Look look)
    {
        Ui.SearchField("##search", ref search, T("review.search"), T("review.searchClear"), ref clearSearchWidth);
        Ui.Space(look.SpaceExtraSmall);
    }

    /// <summary>
    /// Hands the query and the lists to the searches. Without a query every collected line
    /// shows, raw; collected lines are found by their Japanese or Google's translation. A
    /// new query starts its list from the top, one page loaded.
    /// </summary>
    private void UpdateSearch()
    {
        collectedSearch.Update(search, collected);
        mineSearch.Update(search, mine);
        if (collectedSearch.NewQuery)
        {
            collectedLoad.Reset();
            collectedToTop = true;
        }
        if (mineSearch.NewQuery)
        {
            mineLoad.Reset();
            mineToTop = true;
        }
    }

    private static IEnumerable<string?> Texts(UserGlossaryEntry entry)
    {
        yield return entry.Japanese;
        yield return entry.English;
        yield return entry.Chinese;
        yield return entry.Indonesian;
        if (entry.Aliases == null)
            yield break;
        foreach (var alias in entry.Aliases.Values.SelectMany(list => list))
            yield return alias;
    }

    /// <summary>
    /// Opens the scrolling part of the list pane, under the search box and the counts,
    /// filling the rest of the pane. Starts it from the top when <paramref name="toTop"/> is set.
    /// </summary>
    private static ImRaii.ChildDisposable BeginList(string id, Look look, ref bool toTop)
    {
        var height = MathF.Max(ImGui.GetContentRegionAvail().Y, Ui.Px(look.ControlHeight) * 2f);
        var list = ImRaii.Child(id, new Vector2(0f, height), false);
        if (list.Success && toTop)
        {
            ImGui.SetScrollY(0f);
            toTop = false;
        }
        return list;
    }

    // The count over a list: "Searching…" until a search for the current query is in.
    private string SearchCount<TItem>(LazySearch<TItem> lazy, int found) =>
        lazy.IsSearching ? T("list.searching") : string.Format(T("review.matches"), found);

    /// <summary>A one-line warning-tinted banner with a button that turns collecting back on.</summary>
    private void DrawCollectionOffNotice(Look look)
    {
        var scale = Frame.Scale;
        var drawList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var pad = Ui.Px(look.SpaceSmall);
        var button = Ui.Px(look.ControlHeightSmall);
        var height = button + pad * 2f;
        Paint.Fill(drawList, Rect.FromSize(start, new Vector2(width, height)), Corners.All(Ui.Px(look.RadiusMedium)),
                   look.CornerStyle, look.Warning.WithAlpha(NoticeTint));

        var midY = start.Y + height * 0.5f;
        TextPaint.Icon(drawList, new Vector2(start.X + pad + button * 0.5f, midY), WarningGlyph, Ui.Px(GlyphSize), look.Warning, look);
        var buttonLeft = start.X + width - pad - turnOnWidth;
        var textLeft = start.X + pad * 2f + button;
        TextPaint.DrawInBox(drawList, new Rect(new Vector2(textLeft, start.Y), new Vector2(MathF.Max(textLeft, buttonLeft - pad), start.Y + height)),
                            T("review.off"), TextRole.Body, look.Label, look, scale);

        ImGui.SetCursorScreenPos(new Vector2(buttonLeft, midY - Ui.ItemHeight(button) * 0.5f));
        if (Gw.Button(T("review.turnOn"), ButtonStyle.Tinted, ButtonSize.Small, PowerGlyph))
        {
            Configuration.CollectGlossaryCandidates = true;
            Configuration.Save();
        }

        turnOnWidth = ImGui.GetItemRectSize().X;
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
    }

    /// <summary>The list and the editor side by side on the page itself, the divider between them draggable.</summary>
    private void DrawPanes(Look look)
    {
        // Short of room, the panes keep a usable height and the page scrolls instead.
        var size = ImGui.GetContentRegionAvail();
        size.Y = MathF.Max(size.Y, Ui.Px(PanesMinimumHeight));

        using var body = ImRaii.Child("##reviewBody", size, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (!body)
            return;

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(Ui.Px(PanePadding)));
        Gw.BeginSplit("##reviewSplit", ref split, SplitAxis.Horizontal, PaneMinimum);
        DrawSearch(look);
        UpdateSearch();
        if (tab == 0)
            DrawCollected(look);
        else
            DrawMine(look);
        Gw.SplitNext();
        DrawEditor(look);
        Gw.EndSplit();
    }

    private void DrawCollected(Look look)
    {
        var visible = collectedSearch.Results;
        var stats = collectedSearch.IsActive
                        ? SearchCount(collectedSearch, visible.Count)
                        : string.Format(T("review.stats"), collected.Count, recurring);
        Gw.TextWrapped(stats, TextRole.Footnote, look.SecondaryLabel);
        // The list is the Collected source too; say so when /jp isn't using it.
        if (!Configuration.UseNativeLines)
            Ui.IconLine(SourceOffGlyph, T("review.sourceOff.collected"), look.SecondaryLabel);

        if (visible.Count == 0)
        {
            if (collectedSearch.IsSearching)
                return;
            if (collectedSearch.IsActive)
                Ui.IconLine(SearchGlyph, T("review.noMatch"), look.TertiaryLabel);
            else
                Ui.IconLine(InboxGlyph, T("review.empty"), look.TertiaryLabel);
            return;
        }

        using var list = BeginList("##collectedList", look, ref collectedToTop);
        if (!list)
            return;

        if (Gw.BeginTable("##collected", 2, GwTableFlags.Selectable | GwTableFlags.Borderless))
        {
            Gw.TableColumn("line");
            Gw.TableColumn("count", 0f, stretch: false, numeric: true);
            // Only the rows in view are laid out, of the pages loaded so far.
            var clipper = new GwTableClipper(collectedLoad.Count(visible.Count));
            while (clipper.Step(out var first, out var last))
            {
                for (var i = first; i < last; i++)
                {
                    var line = visible[i];
                    if (Gw.TableRow(i, !editingMine && originalJapanese == line.Japanese))
                        Select(line);
                    Gw.TableCell();
                    Gw.TableText(line.Japanese);

                    // Lines several players use are the ones worth turning into entries.
                    Gw.TableCell();
                    Gw.TableText($"×{line.Count}", TextRole.Footnote, line.IsRecurring ? look.Label : look.TertiaryLabel);
                    Gw.Tooltip(string.Format(T("review.seen"), line.Count, line.Senders.Count));
                }
            }

            Gw.EndTable();
        }

        collectedLoad.DrawFooter(visible.Count, T("list.more"));
    }

    private void DrawMine(Look look)
    {
        if (!Configuration.UsePersonalGlossary)
            Ui.IconLine(SourceOffGlyph, T("review.sourceOff.personal"), look.SecondaryLabel);

        if (mine.Count == 0)
        {
            Ui.IconLine(BookGlyph, T("review.mineEmpty"), look.TertiaryLabel);
            return;
        }

        var visible = mineSearch.Results;
        if (mineSearch.IsActive)
        {
            Gw.TextWrapped(SearchCount(mineSearch, visible.Count), TextRole.Footnote, look.SecondaryLabel);
            if (visible.Count == 0)
            {
                if (!mineSearch.IsSearching)
                    Ui.IconLine(SearchGlyph, T("review.noMatch"), look.TertiaryLabel);
                return;
            }
        }

        using var list = BeginList("##mineList", look, ref mineToTop);
        if (!list)
            return;

        if (Gw.BeginTable("##mine", 2, GwTableFlags.Selectable | GwTableFlags.Borderless))
        {
            Gw.TableColumn("japanese");
            Gw.TableColumn("english");
            var clipper = new GwTableClipper(mineLoad.Count(visible.Count));
            while (clipper.Step(out var first, out var last))
            {
                for (var i = first; i < last; i++)
                {
                    var entry = visible[i];
                    if (Gw.TableRow(i, editingMine && originalIdentity == entry.Identity))
                        Select(entry);
                    Gw.TableCell();
                    Gw.TableText(entry.Japanese);
                    Gw.TableCell();
                    Gw.TableText(entry.English ?? entry.Chinese ?? entry.Indonesian ?? string.Empty, TextRole.Body, look.SecondaryLabel);
                }
            }

            Gw.EndTable();
        }

        mineLoad.DrawFooter(visible.Count, T("list.more"));
    }

    private void DrawEditor(Look look)
    {
        if (originalJapanese == null)
        {
            Ui.IconLine(PickGlyph, T("review.pick"), look.TertiaryLabel);
            return;
        }

        // The fields scroll on their own; Add/Save floats over their bottom right
        // corner, so saving never takes a scroll down to the end of the form.
        var origin = ImGui.GetCursorScreenPos();
        var pane = ImGui.GetContentRegionAvail();
        var formScrolls = false;
        using (var form = ImRaii.Child("##editorForm", pane, false))
        {
            if (form)
            {
                DrawEditorFields(look);
                // Room under the last control, so it can scroll clear of the button.
                ImGui.Dummy(new Vector2(0f, FloatingSaveSize(look).Y + Ui.Px(look.SpaceSmall)));
                formScrolls = ImGui.GetScrollMaxY() > 0f;
            }
        }

        DrawFloatingSave(look, origin + pane, formScrolls);
    }

    /// <summary>
    /// Add/Save in a child window of its own over the form's corner: a later sibling
    /// child sits on top of the form and takes the clicks there, which an item drawn
    /// over the form inside it would not.
    /// </summary>
    private void DrawFloatingSave(Look look, Vector2 corner, bool formScrolls)
    {
        var size = FloatingSaveSize(look);
        if (formScrolls)
            corner.X -= ImGui.GetStyle().ScrollbarSize + Ui.Px(look.SpaceExtraSmall);
        ImGui.SetCursorScreenPos(corner - size);
        using var floating = ImRaii.Child("##editorSave", size, false,
                                          ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar |
                                          ImGuiWindowFlags.NoScrollWithMouse);
        if (!floating)
            return;

        if (Gw.Button(editingMine ? T("review.save") : T("review.add"), ButtonStyle.Prominent, ButtonSize.Regular,
                      editingMine ? SaveGlyph : AddGlyph))
            Commit();
        saveSize = ImGui.GetItemRectSize();
    }

    // The button is measured as it's drawn, so it's placed with last frame's size.
    private Vector2 FloatingSaveSize(Look look) =>
        saveSize.X > 0f ? saveSize : new Vector2(Ui.Px(FloatingSaveWidth), Ui.ItemHeight(Ui.Px(look.ControlHeight)));

    private void DrawEditorFields(Look look)
    {
        if (!string.IsNullOrEmpty(hint))
        {
            Gw.TextWrapped(hint, TextRole.Footnote, look.SecondaryLabel);
            Ui.Space(look.SpaceSmall);
        }

        Field("##ja", T("review.japanese"), ref japanese);
        Field("##en", T("lang.en"), ref english);
        AliasField("##enAliases", ref englishAliases);
        Field("##zh", T("lang.zh-TW"), ref chinese);
        AliasField("##zhAliases", ref chineseAliases);
        Field("##id", T("lang.id"), ref indonesian);
        AliasField("##idAliases", ref indonesianAliases);

        Ui.Space(look.SpaceSmall);
        Gw.Toggle(ref phrase, T("review.phrase"));
        Gw.Tooltip(T("tooltip.phrase"));

        Ui.Space(look.SpaceSmall);
        using (ImRaii.Disabled(filling))
        {
            if (Gw.Button(filling ? T("review.filling") : T("review.fill"), ButtonStyle.Tinted, ButtonSize.Regular,
                          filling ? FillingGlyph : FillGlyph))
                FillWithGoogle();
        }

        Gw.Divider();
        if (editingMine)
        {
            if (Gw.Button(T("review.delete"), ButtonStyle.Destructive, ButtonSize.Regular, DeleteGlyph))
                DeleteMine();
        }
        else
        {
            if (Gw.Button(T("review.dismiss"), ButtonStyle.Default, ButtonSize.Regular, DismissGlyph))
                DismissCollected();
            Gw.Tooltip(T("tooltip.dismiss"));
        }
    }

    private static void Field(string id, string label, ref string value)
    {
        Gw.Text(label, TextRole.Footnote, Frame.Look.SecondaryLabel);
        using (ImRaii.PushId(id))
            Gw.TextField(ref value, default, default, MaxFieldLength);
    }

    private void AliasField(string id, ref string value)
    {
        using (ImRaii.PushId(id))
            Gw.TextField(ref value, $"{T("review.aliases")}: {T("review.aliasesHint")}", default, MaxAliasesLength,
                         leadingIcon: AliasGlyph);
        Gw.Tooltip(T("tooltip.aliases"));
    }

    private void Select(CollectedLine line)
    {
        Begin(line.Japanese, false);
        japanese = line.Japanese;
        phrase = true;
        hint = string.Format(T("review.seen"), line.Count, line.Senders.Count);

        // Google's reading is a starting point, put where it belongs.
        switch (line.TranslationLang)
        {
            case "en": english = line.Translation; break;
            case "zh-TW": chinese = line.Translation; break;
            case "id": indonesian = line.Translation; break;
        }
        if (!string.IsNullOrWhiteSpace(line.Translation))
            hint += $"\n{string.Format(T("review.google"), line.TranslationLang)}{line.Translation}";
    }

    private void Select(UserGlossaryEntry entry)
    {
        Begin(entry.Japanese, true);
        originalIdentity = entry.Identity;
        japanese = entry.Japanese;
        english = entry.English ?? string.Empty;
        chinese = entry.Chinese ?? string.Empty;
        indonesian = entry.Indonesian ?? string.Empty;
        englishAliases = JoinAliases(entry, "en");
        chineseAliases = JoinAliases(entry, "zh-TW");
        indonesianAliases = JoinAliases(entry, "id");
        phrase = entry.IsPhrase;
    }

    private void Begin(string original, bool isMine)
    {
        editVersion++;
        originalJapanese = original;
        originalIdentity = null;
        editingMine = isMine;
        english = chinese = indonesian = hint = string.Empty;
        englishAliases = chineseAliases = indonesianAliases = string.Empty;
    }

    private void Deselect()
    {
        editVersion++;
        originalJapanese = null;
        originalIdentity = null;
        editingMine = false;
        japanese = english = chinese = indonesian = hint = string.Empty;
        englishAliases = chineseAliases = indonesianAliases = string.Empty;
    }

    private static string JoinAliases(UserGlossaryEntry entry, string lang) =>
        entry.Aliases?.GetValueOrDefault(lang) is { Count: > 0 } list
            ? string.Join($" {AliasSeparator} ", list)
            : string.Empty;

    /// <summary>
    /// The typed aliases per language, minus blanks, repeats and the entry's
    /// own rendering. Null when there are none, so the file stays as before.
    /// </summary>
    private Dictionary<string, List<string>>? ParseAliases()
    {
        var aliases = new Dictionary<string, List<string>>();
        foreach (var (lang, typed, rendering) in new[]
                 {
                     ("en", englishAliases, english),
                     ("zh-TW", chineseAliases, chinese),
                     ("id", indonesianAliases, indonesian),
                 })
        {
            var own = FfxivGlossary.ReverseKey(rendering);
            var list = typed.Split(AliasSeparator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                            .Where(a => FfxivGlossary.ReverseKey(a) is { Length: > 0 } key && key != own)
                            .DistinctBy(FfxivGlossary.ReverseKey)
                            .ToList();
            if (list.Count > 0)
                aliases[lang] = list;
        }
        return aliases.Count > 0 ? aliases : null;
    }

    private void Commit()
    {
        var entry = new UserGlossaryEntry
        {
            Japanese = japanese.Trim(),
            English = NullIfBlank(english),
            Chinese = NullIfBlank(chinese),
            Indonesian = NullIfBlank(indonesian),
            Aliases = ParseAliases(),
            Mode = phrase ? "phrase" : null,
        };
        if (!entry.IsUsable)
        {
            Gw.Toast(T("entry.needTwo"), ToastKind.Error);
            return;
        }

        if (editingMine && originalIdentity != null)
        {
            Plugin.UserGlossary.Replace(originalIdentity, entry);
        }
        else
        {
            if (originalJapanese != null &&
                FfxivGlossary.KeyOf(originalJapanese) != FfxivGlossary.KeyOf(entry.Japanese))
                Plugin.Collector.Remove(originalJapanese);
            Plugin.UserGlossary.Upsert(entry);
        }
        Plugin.ReloadGlossary();
        Deselect();
        Gw.Toast(T("review.added"), ToastKind.Success);
        Refresh();
    }

    private void DeleteMine()
    {
        if (originalIdentity == null)
            return;
        Plugin.UserGlossary.RemoveIdentity(originalIdentity);
        Plugin.ReloadGlossary();
        Deselect();
        Refresh();
    }

    private void DismissCollected()
    {
        if (originalJapanese == null)
            return;
        Plugin.Collector.Dismiss(originalJapanese);
        Deselect();
        Refresh();
    }

    private void FillWithGoogle()
    {
        var text = japanese.Trim();
        if (text.Length == 0 || filling)
            return;

        var wanted = new List<string>();
        if (string.IsNullOrWhiteSpace(english)) wanted.Add("en");
        if (string.IsNullOrWhiteSpace(chinese)) wanted.Add("zh-TW");
        if (string.IsNullOrWhiteSpace(indonesian)) wanted.Add("id");
        if (wanted.Count == 0)
            return;

        filling = true;
        var version = editVersion;
        var ct = Plugin.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                foreach (var lang in wanted)
                {
                    var result = await Plugin.Translator.TranslateAsync(text, "ja", lang, false, ct)
                                     .ConfigureAwait(false);
                    var translated = result?.Translated;
                    if (string.IsNullOrWhiteSpace(translated))
                        continue;

                    await Plugin.Framework.RunOnFrameworkThread(() =>
                    {
                        // The user may have moved on to another line meanwhile.
                        if (version != editVersion)
                            return;
                        switch (lang)
                        {
                            case "en" when string.IsNullOrWhiteSpace(english): english = translated; break;
                            case "zh-TW" when string.IsNullOrWhiteSpace(chinese): chinese = translated; break;
                            case "id" when string.IsNullOrWhiteSpace(indonesian): indonesian = translated; break;
                        }
                    }).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Plugin.Log.Debug($"[dudu的書] glossary review fill failed: {ex.Message}");
            }
            finally
            {
                filling = false;
            }
        }, ct);
    }

    private static string? NullIfBlank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
