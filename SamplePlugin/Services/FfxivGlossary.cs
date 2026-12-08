using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SamplePlugin.Services;

/// <summary>
/// FFXIV glossary applied to Japanese text before it reaches the translator.
/// Google translates JP raid callouts, Party Finder shorthand and chat slang
/// literally (消化 → "digestion", 頭割り → "head split", 野良 → "stray"), so
/// those terms are swapped for the words the community uses in the target
/// language first and Google only has to translate the grammar around them.
///
/// Entries live in <c>Data/ffxiv_jp_glossary.json</c>, embedded at build time
/// and compiled from <c>Data/ffxiv_jp_en_dataset.json</c> plus curated
/// additions. Every entry carries a rendering per target language (en, zh-TW,
/// id), so a Chinese or Indonesian translation never falls back to English
/// jargon. Entries come in two kinds:
/// <list type="bullet">
/// <item><b>phrase</b>: a whole chat line (よろしくお願いします, おつ, 草). Used
/// only when every segment of a message is a known entry; the line is then
/// composed directly in the target language and Google never sees it.</item>
/// <item><b>term</b>: jargon injected inside a sentence, with script-boundary
/// checks so it never fires inside a longer word (ナイト in ナイトメア, 線 in
/// 直線).</item>
/// </list>
/// </summary>
public sealed class FfxivGlossary
{
    private const string ResourceName = "dududeshu.ffxiv_jp_glossary.json";
    private const string English = "en";

    // Where a message splits into independently glossed segments. '?' is
    // deliberately absent: dropping it would answer 大丈夫? with "It's all
    // right." instead of asking.
    private const string SegmentBreaks = "、,。.!~〜…♪☆★♡♥";

    // Kanji that attach to a one- or two-kanji term without forming a
    // different word (消化中, 固定組, 未消化). Any other kanji neighbour means
    // the term is part of another word: 固定位置, 範囲内, 直線.
    private const string KanjiSuffixes = "中済組後前時用式勢回目側";
    private const string KanjiPrefixes = "未初再今各全";

    // Stand-ins for glossary terms when translating into a language other
    // than English. Google carries X1, X2… through untouched and places them
    // sensibly ("請X1", "Setelah X1 adalah X2"), and the target-language term
    // goes back in afterwards. Handing Google the term itself instead gets it
    // re-translated literally (farming → 養殖, wipe → 擦拭).
    private static readonly Regex Placeholder = new(
        @"(?<![A-Za-z])X(\d{1,3})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A space Google leaves between two CJK characters once a placeholder has
    // been swapped back ("如果 裝備箱 則") reads as a typo in Chinese.
    private static readonly Regex CjkGap = new(
        @"(?<=[　-〿぀-ヿ㐀-鿿＀-￯])[ \t]+(?=[　-〿぀-ヿ㐀-鿿＀-￯])",
        RegexOptions.CultureInvariant);

    private static readonly Rendering Lol = new(new Dictionary<string, string> { [English] = "lol" });

    private readonly Dictionary<string, Line> lines = new(StringComparer.Ordinal);
    private readonly Dictionary<char, Term[]> termsByFirstChar;
    private readonly Dictionary<string, (string Japanese, string Lang, bool IsTerm)> byRendering = new(StringComparer.Ordinal);
    // Terms alone, for words inside a /jp line, where a whole-line phrase would break the grammar.
    private readonly Dictionary<string, (string Japanese, string Lang, bool IsTerm)> termsByRendering = new(StringComparer.Ordinal);
    // Jobs and classes ("job": true), which /jp calls people by with さん.
    private readonly HashSet<string> jobs = new(StringComparer.Ordinal);
    // Official abbreviations ("abbr": "PLD") to the job's English name, matched as typed.
    private readonly Dictionary<string, string> abbreviations = new(StringComparer.Ordinal);
    private readonly Regex? abbreviation;
    private readonly Rendering laugh;
    // Lines with slots, matched against JapaneseKey of a whole line or segment.
    private readonly List<(GlossarySlots.Pattern Pattern, Rendering Text)> slotLines = new();
    // Their other wordings and aliases, for /jp: matched against ReverseKey of a whole line or part.
    private readonly List<(GlossarySlots.Pattern Pattern, string Japanese, string Lang)> slotWordings = new();

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant);

    // Abbreviations that are also everyday English words. In a line typed all in
    // capitals ("WAIT 1 MIN") they are words, not jobs, so they stay as typed there.
    private static readonly HashSet<string> WordLikeAbbreviations = new(StringComparer.Ordinal)
    {
        "WAR", "MIN", "ARM", "ARC", "SAM",
    };

    private static readonly Regex LowerCase = new(@"\p{Ll}", RegexOptions.CultureInvariant);

    public static FfxivGlossary Empty { get; } = new(Array.Empty<Entry>());

    public int Count { get; }

    private FfxivGlossary(IReadOnlyCollection<Entry> all)
    {
        // An entry with slots ("{role}空いてますか？") only ever matches a whole line, by
        // its Japanese (see GlossarySlots); it is never a term or a wording looked up here.
        var slotted = all.Where(HasSlots).ToList();
        foreach (var entry in slotted)
        {
            Count++;
            if (GlossarySlots.Agree(entry.Japanese, entry.Text.All.Select(p => p.Value)) &&
                GlossarySlots.Compile(entry.Japanese, JapaneseKey) is { } pattern)
                slotLines.Add((pattern, entry.Text));
        }

        // As for the other entries: renderings first, then aliases; the first listed wins.
        void AddWording(Entry entry, string lang, string text)
        {
            if (GlossarySlots.Same(entry.Japanese, text) && GlossarySlots.Compile(text, ReverseKey) is { } pattern)
                slotWordings.Add((pattern, entry.Japanese.Trim(), lang));
        }
        var usable = slotted.Where(e => GlossarySlots.Agree(e.Japanese, e.Text.All.Select(p => p.Value))).ToList();
        foreach (var entry in usable)
            foreach (var (lang, text) in entry.Text.All)
                AddWording(entry, lang, text);
        foreach (var entry in usable)
            foreach (var (lang, aliases) in entry.Aliases)
                foreach (var alias in aliases)
                    AddWording(entry, lang, alias);

        var entries = all.Where(e => !HasSlots(e)).ToList();
        var termsByKey = new Dictionary<char, List<Term>>();
        foreach (var entry in entries)
        {
            var key = KeyOf(entry.Japanese);
            if (key.Length == 0)
                continue;

            if (entry.IsJob)
                jobs.Add(key);
            if (!string.IsNullOrEmpty(entry.Abbreviation))
                abbreviations.TryAdd(entry.Abbreviation, entry.Text.For(English));

            // A phrase wins a tie with a term so the line keeps its sentence form.
            if (entry.IsPhrase || !lines.ContainsKey(key))
                lines[key] = new Line(entry.Text, entry.IsPhrase);
            Count++;

            if (entry.IsPhrase)
            {
                // Variants of one line share a rendering (よろしくお願いします,
                // よろしくです…); the first listed is the standard form, so it
                // is the one /jp gives back.
                foreach (var (lang, text) in entry.Text.All)
                    byRendering.TryAdd(ReverseKey(text), (entry.Japanese.Trim(), lang, false));
                continue;
            }

            if (!termsByKey.TryGetValue(key[0], out var bucket))
                termsByKey[key[0]] = bucket = new List<Term>();
            bucket.Add(new Term(key, entry.Text, entry.Next, key.Length <= 2 && key.All(IsKanji)));
        }

        // Aliases only fill keys no rendering claimed, so another phrase's own
        // wording always beats an alternative spelling of this one.
        foreach (var entry in entries.Where(e => e.IsPhrase && KeyOf(e.Japanese).Length > 0))
            AddAliases(entry);

        // Then the terms, so /jp finds a name or a callout typed on its own
        // (Seal Rock → シルロ, stack → 頭割り), as the user's own glossary does.
        // They only fill wordings no phrase claimed, so every line a phrase
        // answered before still gets the same answer (lol → w, not 草); of two
        // terms with one wording, the first listed wins.
        var terms = entries.Where(e => !e.IsPhrase && KeyOf(e.Japanese).Length > 0).ToList();
        foreach (var entry in terms)
        {
            foreach (var (lang, text) in entry.Text.All)
            {
                byRendering.TryAdd(ReverseKey(text), (entry.Japanese.Trim(), lang, true));
                termsByRendering.TryAdd(ReverseKey(text), (entry.Japanese.Trim(), lang, true));
            }
        }

        foreach (var entry in terms)
        {
            AddAliases(entry);
            foreach (var (lang, aliases) in entry.Aliases)
                foreach (var alias in aliases)
                    termsByRendering.TryAdd(ReverseKey(alias), (entry.Japanese.Trim(), lang, true));
        }

        termsByFirstChar = termsByKey.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.OrderByDescending(term => term.Key.Length).ToArray());

        // The w entry says how a laugh reads in each language (lol, 哈哈, wkwk).
        laugh = lines.TryGetValue("w", out var w) ? w.Text : Lol;

        // Whole words only, so "PLDs", "WARNING" and "SAMPLE" stay as typed; "PLD's" still counts.
        abbreviation = abbreviations.Count == 0
            ? null
            : new Regex(@"(?<![\p{L}\p{N}])(?:" + string.Join("|", abbreviations.Keys.Select(Regex.Escape)) + @")(?![\p{L}\p{N}])",
                        RegexOptions.CultureInvariant);
    }

    private static bool HasSlots(Entry entry) =>
        GlossarySlots.Has(entry.Japanese) || entry.Text.All.Any(p => GlossarySlots.Has(p.Value));

    // Japanese the way a line with slots is matched: folded, and without spaces, so
    // "D3 空いてますか" and 「Ｄ３空いてますか？」 both fit 「{role}空いてますか？」.
    private static string JapaneseKey(string text) => Spaces.Replace(KeyOf(text), string.Empty);

    // The line with slots that fits <paramref name="reduced"/> (already through
    // JapaneseKey), with the values written into every language.
    private Line? FillSlots(string reduced)
    {
        foreach (var (pattern, text) in slotLines)
        {
            if (pattern.Match(reduced) is { } values)
                return new Line(text.Filled(values), true);
        }
        return null;
    }

    private void AddAliases(Entry entry)
    {
        foreach (var (lang, aliases) in entry.Aliases)
            foreach (var alias in aliases)
                byRendering.TryAdd(ReverseKey(alias), (entry.Japanese.Trim(), lang, !entry.IsPhrase));
    }

    /// <summary>
    /// Loads the shipped glossary. <paramref name="overrides"/> is the user's
    /// own glossary in the same format; its entries replace any built-in entry
    /// with the same Japanese.
    /// </summary>
    public static FfxivGlossary LoadEmbedded(Stream? overrides = null)
    {
        using var stream = OpenEmbedded();
        return Parse(stream, overrides);
    }

    /// <summary>The shipped glossary's JSON, for <see cref="Parse"/>.</summary>
    public static Stream OpenEmbedded() =>
        typeof(FfxivGlossary).Assembly.GetManifestResourceStream(ResourceName)
        ?? throw new FileNotFoundException($"Embedded resource '{ResourceName}' is missing.");

    public static FfxivGlossary Parse(Stream json, Stream? overrides = null)
    {
        var entries = ReadEntries(json);
        if (overrides != null)
        {
            // A language the user left blank keeps the built-in wording, so
            // correcting the English doesn't lose the Chinese and Indonesian,
            // and an entry that only changes the Chinese needs no English of its
            // own. What only the built-in entry says (a job, its abbreviation,
            // what may follow it) stays too.
            var builtIn = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var entry in entries)
                builtIn.TryAdd(KeyOf(entry.Japanese), entry);

            var mine = ReadEntries(overrides, requireEnglish: false)
                .Select(e => builtIn.TryGetValue(KeyOf(e.Japanese), out var old)
                    ? e with
                    {
                        Text = e.Text.Over(old.Text), Aliases = MergeAliases(e.Aliases, old.Aliases),
                        Next = e.Next == Follow.Any ? old.Next : e.Next, IsJob = e.IsJob || old.IsJob,
                        Abbreviation = e.Abbreviation ?? old.Abbreviation,
                    }
                    : e)
                // Every language falls back to the English, so an entry needs one.
                .Where(e => e.Text.Has(English))
                .ToList();
            var keys = mine.Select(e => KeyOf(e.Japanese)).ToHashSet(StringComparer.Ordinal);
            entries.RemoveAll(e => keys.Contains(KeyOf(e.Japanese)));
            entries.AddRange(mine);
        }

        return new FfxivGlossary(entries);
    }

    /// <summary>
    /// A glossary file's entries as plain rows, in file order, for the Dictionary page:
    /// the Japanese, each rendering it has (null where it has none) and its aliases.
    /// </summary>
    public static IReadOnlyList<GlossaryRow> ReadRows(Stream json) =>
        ReadEntries(json)
            .Select(e => new GlossaryRow(e.Japanese.Trim(), e.Text.For(English), RenderingOrNull(e.Text, "id"),
                                         RenderingOrNull(e.Text, "zh-TW"), e.Aliases.Values.SelectMany(a => a).ToArray(),
                                         e.Romaji, e.IsPhrase))
            .ToList();

    private static string? RenderingOrNull(Rendering text, string lang) => text.Has(lang) ? text.For(lang) : null;

    /// <summary>The form two spellings of the same entry share (ＰＴ and pt, おつ。 and おつ).</summary>
    public static string KeyOf(string japanese) => Fold(japanese).TrimEnd(SegmentBreaks.ToCharArray());

    /// <summary>
    /// The Japanese entry whose English, Chinese or Indonesian rendering, or one
    /// of its aliases, is exactly <paramref name="text"/> as <see cref="ReverseKey"/>
    /// compares it, for /jp: phrases first, then terms. Whole lines only; a term
    /// inside a longer sentence is left to Google.
    /// </summary>
    public (string Japanese, string Lang)? ToJapanese(string text)
    {
        if (ReverseKey(text) is not { Length: > 0 } key)
            return null;
        if (byRendering.TryGetValue(key, out var hit))
            return (hit.Japanese, hit.Lang);
        return FillSlotWording(key);
    }

    // The Japanese of the first wording with slots that fits <paramref name="key"/>
    // (already through ReverseKey), with the values written in.
    private (string Japanese, string Lang)? FillSlotWording(string key)
    {
        foreach (var (pattern, japanese, lang) in slotWordings)
        {
            if (pattern.Match(key) is { } values)
                return (GlossarySlots.Fill(japanese, values), lang);
        }
        return null;
    }

    /// <summary>Whether <paramref name="japanese"/> is a job or class name (ナイト, 白魔, 鍛冶師).</summary>
    public bool IsJob(string japanese) => jobs.Contains(KeyOf(japanese));

    /// <summary>
    /// <paramref name="text"/> with every official job abbreviation written out in
    /// English, for /jp: "PLD, can you stop?" → "Paladin, can you stop?", "WHM's" →
    /// "White Mage's". Only as typed in capitals: "war", "Pld" and "sam" stay. In a
    /// line typed all in capitals, the ones that are also English words (WAR, MIN…)
    /// stay too: "WAIT 1 MIN" is not about a Miner.
    /// </summary>
    public string ExpandAbbreviations(string text)
    {
        if (abbreviation == null || string.IsNullOrEmpty(text))
            return text;

        var shouting = !LowerCase.IsMatch(text);
        return abbreviation.Replace(text, m =>
            shouting && WordLikeAbbreviations.Contains(m.Value) ? m.Value : abbreviations[m.Value]);
    }

    /// <summary>
    /// The entry whose wording is exactly <paramref name="text"/>, or whose wording with slots
    /// fits it, for a whole part of a /jp line.
    /// </summary>
    public ReferenceHit? Lookup(string text)
    {
        if (ReverseKey(text) is not { Length: > 0 } key)
            return null;
        if (byRendering.TryGetValue(key, out var hit))
            return new ReferenceHit(hit.Japanese, hit.Lang, hit.IsTerm);
        return FillSlotWording(key) is { } line ? new ReferenceHit(line.Japanese, line.Lang, false) : null;
    }

    /// <summary>The term whose wording is exactly <paramref name="text"/>, for words inside a /jp line.</summary>
    public ReferenceHit? LookupTerm(string text) =>
        ReverseKey(text) is { Length: > 0 } key && termsByRendering.TryGetValue(key, out var hit)
            ? new ReferenceHit(hit.Japanese, hit.Lang, true)
            : null;

    /// <summary>
    /// How a rendering is looked up: case, width, spaces, apostrophes and
    /// trailing punctuation other than '?' are ignored, so "Don't worry!",
    /// "dont worry", "Don’t worry" and "ＤＯＮＴ ＷＯＲＲＹ！！" are one key, as
    /// are "it's okay" and "itsokay".
    /// </summary>
    public static string ReverseKey(string text) =>
        KeyOf(ReverseNoise.Replace(text.Normalize(NormalizationForm.FormKC), string.Empty));

    // How people mistype a line, never what tells two lines apart.
    private static readonly Regex ReverseNoise = new(@"[\s'‘’ʼ`´]+", RegexOptions.CultureInvariant);

    private static IReadOnlyDictionary<string, string[]> MergeAliases(
        IReadOnlyDictionary<string, string[]> mine, IReadOnlyDictionary<string, string[]> builtIn)
    {
        var merged = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var lang in mine.Keys.Concat(builtIn.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            merged[lang] = mine.GetValueOrDefault(lang, Array.Empty<string>())
                               .Concat(builtIn.GetValueOrDefault(lang, Array.Empty<string>()))
                               .DistinctBy(ReverseKey)
                               .ToArray();
        }
        return merged;
    }

    /// <summary>True when every segment of <paramref name="text"/> is already a known line.</summary>
    public bool Knows(string text) => Prepare(text, English).Composed != null;

    private static List<Entry> ReadEntries(Stream json, bool requireEnglish = true)
    {
        using var doc = JsonDocument.Parse(json);
        var entries = new List<Entry>();
        foreach (var row in doc.RootElement.GetProperty("entries").EnumerateArray())
        {
            var japanese = row.GetProperty("ja").GetString();
            if (string.IsNullOrWhiteSpace(japanese))
                continue;

            // Every other string property is a rendering keyed by language code.
            var text = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in row.EnumerateObject())
            {
                if (property.Name is "ja" or "aliases" or "mode" or "next" or "job" or "abbr" or "romaji" or "src" ||
                    property.Value.ValueKind != JsonValueKind.String)
                    continue;
                var value = property.Value.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                    text[property.Name] = value.Trim();
            }
            if (requireEnglish ? !text.ContainsKey(English) : text.Count == 0)
                continue;

            var isPhrase = row.TryGetProperty("mode", out var mode) && mode.GetString() == "phrase";
            var next = !row.TryGetProperty("next", out var rule)
                ? Follow.Any
                : rule.GetString() switch
                {
                    "katakana" => Follow.Katakana,
                    "end" => Follow.End,
                    _ => Follow.Any,
                };
            var isJob = row.TryGetProperty("job", out var job) && job.ValueKind == JsonValueKind.True;
            var abbr = row.TryGetProperty("abbr", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
            var romaji = row.TryGetProperty("romaji", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            entries.Add(new Entry(japanese, new Rendering(text), isPhrase, next, ReadAliases(row), isJob, abbr,
                                  string.IsNullOrWhiteSpace(romaji) ? null : romaji.Trim()));
        }

        return entries;
    }

    // "aliases": { "en": ["no worries", "dont worry about that"], "id": [...] }
    private static IReadOnlyDictionary<string, string[]> ReadAliases(JsonElement row)
    {
        var aliases = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (!row.TryGetProperty("aliases", out var map) || map.ValueKind != JsonValueKind.Object)
            return aliases;

        foreach (var lang in map.EnumerateObject())
        {
            if (lang.Value.ValueKind != JsonValueKind.Array)
                continue;
            var list = lang.Value.EnumerateArray()
                           .Where(v => v.ValueKind == JsonValueKind.String)
                           .Select(v => v.GetString()!.Trim())
                           .Where(v => v.Length > 0)
                           .ToArray();
            if (list.Length > 0)
                aliases[lang.Name] = list;
        }
        return aliases;
    }

    /// <summary>
    /// Translates Japanese <paramref name="text"/> into
    /// <paramref name="targetLang"/> with the glossary applied. Returns null
    /// when no entry matched, so the caller falls back to its plain
    /// translation path.
    /// </summary>
    public async Task<TranslationResult?> TranslateAsync(
        Translator translator, string text, string targetLang, CancellationToken ct)
    {
        var plan = Prepare(text, targetLang);

        if (plan.Composed != null)
        {
            DebugLog($"[dudu的書] glossary composed {plan.Hits} line(s): '{plan.Composed}'");
            if (!plan.ComposedNeedsTranslation)
                return new TranslationResult(plan.Composed, string.Empty, "ja");

            // A target the glossary has no renderings for: the English lines
            // still translate cleanly as whole sentences.
            var viaEnglish = await translator.TranslateAsync(
                plan.Composed, English, targetLang, false, ct).ConfigureAwait(false);
            return viaEnglish == null ? null : viaEnglish with { DetectedSource = "ja" };
        }

        if (plan.Rewritten == null)
            return null;

        DebugLog($"[dudu的書] glossary injected {plan.Terms.Count} term(s): '{plan.Rewritten}'");

        // Into English the terms go in as words, so Google can build its
        // grammar around their meaning ("stack お願いします" → "stack please").
        if (!IsEnglish(targetLang) && plan.Shielded != null)
        {
            var shielded = await translator.TranslateAsync(
                plan.Shielded, "ja", targetLang, false, ct).ConfigureAwait(false);
            var restored = shielded == null ? null : Restore(shielded.Translated, plan.Terms);
            if (restored != null)
                return shielded! with { Translated = Tidy(restored, targetLang), DetectedSource = "ja" };

            DebugLog("[dudu的書] glossary placeholders did not survive translation; using inline terms");
        }

        var result = await translator.TranslateAsync(
            plan.Rewritten, "ja", targetLang, false, ct).ConfigureAwait(false);
        return result == null ? null : result with { Translated = Tidy(result.Translated, targetLang), DetectedSource = "ja" };
    }

    public GlossaryPlan Prepare(string text, string targetLang)
    {
        if (Count == 0 || string.IsNullOrWhiteSpace(text))
            return GlossaryPlan.None;

        // NFKC folds full-width Latin and half-width kana (ＰＴ → PT,
        // ﾉｼ → ノシ, ｗｗ → ww) so one entry covers every way it gets typed.
        var normalized = text.Normalize(NormalizationForm.FormKC).Trim();
        var folded = normalized.ToLowerInvariant();

        var composed = Compose(folded, targetLang, out var lineCount, out var needsTranslation);
        var terms = new List<string>();
        var (rewritten, shielded) = Inject(normalized, folded, targetLang, terms);

        // Our own X1/X2 can't be told apart from text that already has them.
        if (Placeholder.IsMatch(normalized))
            shielded = null;

        if (composed == null && rewritten == null)
            return GlossaryPlan.None;

        return new GlossaryPlan(composed, needsTranslation, rewritten, shielded, terms,
                                composed != null ? lineCount : terms.Count);
    }

    private string? Compose(string folded, string lang, out int count, out bool needsTranslation)
    {
        var parts = new List<(Line Line, bool Laugh)>();
        count = 0;
        needsTranslation = false;

        // A line with slots is tried whole first, so a space ("D3 空いてますか") doesn't split it.
        if (slotLines.Count > 0 && FillSlots(JapaneseKey(folded)) is { } whole)
        {
            parts.Add((whole, false));
        }
        else
        {
            var start = 0;
            for (var i = 0; i <= folded.Length; i++)
            {
                if (i < folded.Length && !IsSegmentBreak(folded[i]))
                    continue;

                var segment = folded[start..i].Trim();
                start = i + 1;
                if (segment.Length == 0)
                    continue;

                if (GlossLine(segment) is not { } part)
                    return null;
                parts.Add(part);
            }
        }

        count = parts.Count;
        if (parts.Count == 0)
            return null;

        if (parts.All(p => p.Line.Text.Has(lang) && (!p.Laugh || laugh.Has(lang))))
            return Join(parts, lang);

        // No rendering for this target. Whole English sentences still
        // translate well; bare English jargon would come back literal, so a
        // line made of terms goes through the placeholder path instead.
        if (!parts.All(p => p.Line.IsPhrase))
            return null;
        needsTranslation = true;
        return Join(parts, English);
    }

    private (Line Line, bool Laugh)? GlossLine(string segment)
    {
        if (Known(segment) is { } line)
            return (line, false);

        // A laugh tacked onto a known line (おつw, 了解笑) stays a laugh.
        var core = segment.TrimEnd('w', '笑', '草');
        if (core.Length == segment.Length)
            return null;
        if (core.Length == 0)
            return (new Line(laugh, true), false);
        return Known(core) is { } known ? (known, true) : null;
    }

    // An entry for the segment as written, else a line with slots that fits it.
    private Line? Known(string segment) =>
        lines.TryGetValue(segment, out var line) ? line
        : slotLines.Count > 0 ? FillSlots(JapaneseKey(segment))
        : null;

    private string Join(IReadOnlyList<(Line Line, bool Laugh)> parts, string lang)
    {
        // Chinese and Japanese run sentences together without spaces.
        var cjk = IsCjkLanguage(lang);
        var sb = new StringBuilder();
        foreach (var (line, withLaugh) in parts)
        {
            if (sb.Length > 0)
            {
                // Sentences already end in punctuation; bare terms ("ready
                // check", "disband after 3 wipes") need a comma between them.
                sb.Append(EndsSentence(sb) ? (cjk ? "" : " ") : (cjk ? "，" : ", "));
            }
            sb.Append(line.Text.For(lang));
            if (withLaugh)
                sb.Append(cjk ? "" : " ").Append(laugh.For(lang));
        }
        return sb.ToString();
    }

    // "Bye! (waves)" ends a sentence; "every food (30 min)" doesn't, so a
    // closing parenthesis counts only when the text before it does.
    private static bool EndsSentence(StringBuilder sb)
    {
        var end = sb.Length - 1;
        if (sb[end] is ')' or '）')
        {
            while (end >= 0 && sb[end] is not ('(' or '（'))
                end--;
            end--;
            while (end >= 0 && sb[end] == ' ')
                end--;
            if (end < 0)
                return false;
        }

        return sb[end] is '.' or '!' or '?' or '。' or '！' or '？';
    }

    private (string? Rewritten, string? Shielded) Inject(
        string normalized, string folded, string lang, List<string> terms)
    {
        var rewritten = new StringBuilder(normalized.Length + 32);
        var shielded = new StringBuilder(normalized.Length + 16);
        var lastWasTerm = false;

        var i = 0;
        while (i < folded.Length)
        {
            Rendering? text = null;
            var length = 0;

            var laughLength = folded[i] == 'w' ? LaughterLength(folded, i) : 0;
            if (laughLength > 0)
            {
                text = laugh;
                length = laughLength;
            }
            else if (termsByFirstChar.TryGetValue(folded[i], out var candidates))
            {
                foreach (var term in candidates)
                {
                    if (folded.AsSpan(i).StartsWith(term.Key) && Fits(folded, i, term))
                    {
                        text = term.Text;
                        length = term.Key.Length;
                        break;
                    }
                }
            }

            if (text != null)
            {
                var word = text.For(lang);
                terms.Add(word);
                // Inline words are spaced off from any letter, Japanese
                // included: fused, Google misreads them ("cofferあればloot-
                // and-leave" came back as "root-and-leave"). Placeholders read
                // more naturally fused and only need room from Latin text
                // (MT〆 → "MT X1").
                AppendSpaced(rewritten, word, char.IsLetterOrDigit);
                AppendSpaced(shielded, $"X{terms.Count}", char.IsAsciiLetterOrDigit);
                lastWasTerm = true;
                i += length;
                continue;
            }

            var c = normalized[i];
            if (lastWasTerm && char.IsLetterOrDigit(c))
                rewritten.Append(' ');
            if (lastWasTerm && char.IsAsciiLetterOrDigit(c))
                shielded.Append(' ');
            rewritten.Append(c);
            shielded.Append(c);
            lastWasTerm = false;
            i++;
        }

        return terms.Count == 0 ? (null, null) : (rewritten.ToString(), shielded.ToString());
    }

    private static void AppendSpaced(StringBuilder sb, string word, Func<char, bool> needsGap)
    {
        if (sb.Length > 0 && needsGap(sb[^1]))
            sb.Append(' ');
        sb.Append(word);
    }

    /// <summary>
    /// Swaps X1, X2… back for their terms, or returns null when any of them
    /// was dropped or duplicated by the translator.
    /// </summary>
    private static string? Restore(string translated, IReadOnlyList<string> terms)
    {
        var seen = new int[terms.Count];
        var restored = Placeholder.Replace(translated, match =>
        {
            var index = int.Parse(match.Groups[1].Value) - 1;
            if (index < 0 || index >= terms.Count)
                return match.Value;
            seen[index]++;
            return terms[index];
        });
        return seen.All(n => n == 1) ? restored : null;
    }

    private static string Tidy(string translated, string lang) =>
        IsCjkLanguage(lang) ? CjkGap.Replace(translated, string.Empty) : translated;

    private static bool Fits(string s, int start, Term term)
    {
        var end = start + term.Key.Length;
        var prev = start > 0 ? s[start - 1] : '\0';
        var next = end < s.Length ? s[end] : '\0';
        var first = term.Key[0];
        var last = term.Key[^1];

        // Never split a katakana, Latin or hiragana word: ナイト is not a
        // match inside ナイトメア, nor PT inside OPT.
        if (IsKatakana(first) && IsKatakana(prev)) return false;
        if (IsKatakana(last) && IsKatakana(next)) return false;
        if (char.IsAsciiLetterOrDigit(first) && char.IsAsciiLetterOrDigit(prev)) return false;
        if (char.IsAsciiLetterOrDigit(last) && char.IsAsciiLetterOrDigit(next)) return false;
        if (IsHiragana(first) && IsHiragana(prev)) return false;

        if (term.ShortKanji)
        {
            if (IsKanji(prev) && !KanjiPrefixes.Contains(prev)) return false;
            if (IsKanji(next) && !KanjiSuffixes.Contains(next)) return false;
        }

        return term.Next switch
        {
            Follow.Katakana => IsKatakana(next),
            Follow.End => next is '\0' or 'w' || char.IsWhiteSpace(next) ||
                          char.IsPunctuation(next) || char.IsSymbol(next),
            _ => true,
        };
    }

    // ｗｗｗ (www after NFKC) is laughter, but only standing apart from Latin
    // text: never inside "wow" or "www.example". A lone w counts only right
    // after Japanese (了解w), where it can't be an English word.
    private static int LaughterLength(string folded, int start)
    {
        var end = start;
        while (end < folded.Length && folded[end] == 'w')
            end++;

        var prev = start > 0 ? folded[start - 1] : '\0';
        var next = end < folded.Length ? folded[end] : '\0';
        if (char.IsAsciiLetterOrDigit(prev) || char.IsAsciiLetterOrDigit(next) || next == '.')
            return 0;
        if (end - start == 1 && !IsCjk(prev) && prev is not ('!' or '?'))
            return 0;

        return end - start;
    }

    private static string Fold(string s) => s.Normalize(NormalizationForm.FormKC).Trim().ToLowerInvariant();

    private static bool IsEnglish(string lang) => string.Equals(lang, English, StringComparison.OrdinalIgnoreCase);

    private static bool IsCjkLanguage(string lang) =>
        lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
        lang.StartsWith("ja", StringComparison.OrdinalIgnoreCase);

    private static bool IsSegmentBreak(char c) => char.IsWhiteSpace(c) || SegmentBreaks.Contains(c);

    // ・ (U+30FB) is punctuation, not part of a katakana word.
    private static bool IsKatakana(char c) => c is >= 'ァ' and <= 'ヺ' or >= 'ー' and <= 'ヾ';

    private static bool IsHiragana(char c) => c is >= 'ぁ' and <= 'ゖ' or 'ゝ' or 'ゞ';

    private static bool IsKanji(char c) => c is >= '一' and <= '鿿' or >= '㐀' and <= '䶿' or '々';

    private static bool IsCjk(char c) => c is >= '　' and <= '鿿';

    private static void DebugLog(string message)
    {
        try
        {
            Plugin.Log?.Debug(message);
        }
        catch
        {
            // Plugin services are unavailable in standalone build/test contexts.
        }
    }

    private enum Follow
    {
        Any,
        Katakana,
        End,
    }

    /// <summary>One glossary meaning, written out per target language.</summary>
    private sealed class Rendering
    {
        private readonly Dictionary<string, string> byLanguage;

        public Rendering(Dictionary<string, string> byLanguage) => this.byLanguage = byLanguage;

        public bool Has(string lang) => byLanguage.ContainsKey(lang);

        public IEnumerable<KeyValuePair<string, string>> All => byLanguage;

        public string For(string lang) => byLanguage.TryGetValue(lang, out var text) ? text : byLanguage[English];

        /// <summary>This rendering with its slots filled in (see <see cref="GlossarySlots"/>).</summary>
        public Rendering Filled(IReadOnlyDictionary<string, string> values) =>
            new(byLanguage.ToDictionary(p => p.Key, p => GlossarySlots.Fill(p.Value, values), StringComparer.OrdinalIgnoreCase));

        /// <summary>This rendering, with any language it lacks taken from <paramref name="fallback"/>.</summary>
        public Rendering Over(Rendering fallback)
        {
            var merged = new Dictionary<string, string>(fallback.byLanguage, StringComparer.OrdinalIgnoreCase);
            foreach (var (lang, text) in byLanguage)
                merged[lang] = text;
            return new Rendering(merged);
        }
    }

    /// <summary><see cref="Aliases"/>: other wordings per language that /jp also recognises; never output.</summary>
    private sealed record Entry(
        string Japanese, Rendering Text, bool IsPhrase, Follow Next, IReadOnlyDictionary<string, string[]> Aliases,
        bool IsJob = false, string? Abbreviation = null, string? Romaji = null);

    private sealed record Term(string Key, Rendering Text, Follow Next, bool ShortKanji);

    private readonly record struct Line(Rendering Text, bool IsPhrase);
}

/// <summary>
/// One entry of a glossary file, as <see cref="FfxivGlossary.ReadRows"/> lists it, with the
/// romaji of its Japanese when the file has one.
/// </summary>
public sealed record GlossaryRow(
    string Japanese, string English, string? Indonesian, string? Chinese, string[] Aliases,
    string? Romaji = null, bool IsPhrase = false)
{
    /// <summary>The wording in <paramref name="lang"/> ("ja", "en", "zh-TW" or "id").</summary>
    public string? TextOf(string lang) => lang switch
    {
        "ja" => Japanese,
        "en" => English,
        "zh-TW" => Chinese,
        "id" => Indonesian,
        _ => null,
    };
}

/// <summary>
/// What the glossary would do to one message, for one target language.
/// <see cref="Composed"/>: the whole message, set when every segment is a
/// known entry; already in the target language unless
/// <see cref="ComposedNeedsTranslation"/> (English for a target the glossary
/// has no renderings for). <see cref="Rewritten"/>: the Japanese with the
/// target-language <see cref="Terms"/> inlined. <see cref="Shielded"/>: the
/// same with X1, X2… placeholders standing in for them.
/// </summary>
public sealed record GlossaryPlan(
    string? Composed,
    bool ComposedNeedsTranslation,
    string? Rewritten,
    string? Shielded,
    IReadOnlyList<string> Terms,
    int Hits)
{
    public static GlossaryPlan None { get; } = new(null, false, null, null, Array.Empty<string>(), 0);
}
