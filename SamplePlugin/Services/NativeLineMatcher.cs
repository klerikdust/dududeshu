using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SamplePlugin.Services;

/// <summary>
/// Finds the collected native line that says what the user typed, for /jp. A line
/// is compared twice: its English (Google's reading of it) against the user's
/// English, by IDF-weighted word cosine, and its Japanese against Google's Japanese
/// for the user's text, by kana bigram Dice. The English decides whether it means
/// the same; the Japanese breaks ties Google's lossy English creates (よろしく and
/// ありがとう both come back as "thank you").
/// <para>
/// It is deliberately strict: one-off chat is not a phrasebook, so only short stock
/// phrases match and everything else falls through to Google. Tuned on ~1.9k
/// collected lines; see the thresholds below before loosening them.
/// </para>
/// <para>
/// The lines are the user's own collection plus the ones the plugin ships
/// (<c>Data/ffxiv_native_lines.json</c>, from <c>tools/export_native_lines.py</c>):
/// lines several players said, with their English checked by hand.
/// </para>
/// </summary>
public sealed class NativeLineMatcher
{
    /// <summary>The line to copy, what it was read as, and how many players said it.</summary>
    public sealed record Match(string Japanese, string Translation, int Players);

    // The user's English and the line's must mean nearly the same thing.
    private const double MinEnglish = 0.85;
    // Lines that are mostly kaomoji, symbols or pasted English are never copied.
    private const double MaxNoise = 0.3;
    // A line one player said has to look like Google's Japanese too; a one-word
    // input ("yes", "no") has to look a lot like it, since its English is the least reliable.
    private const double MinJapaneseFromOnePlayer = 0.3;
    private const double MinJapaneseForOneWord = 0.8;
    private const int ConfirmedPlayers = 2;
    private const double JapaneseWeight = 0.35;
    private const double PlayersWeight = 0.04;
    private const double NoiseWeight = 0.6;

    private const string ShippedResource = "dududeshu.ffxiv_native_lines.json";

    private static readonly Regex SoundTag = new(@"<se\.\d+>", RegexOptions.CultureInvariant);
    private static readonly Regex TrailingNoise = new(@"(?:[\s;；^＾*＊]|(?<![A-Za-z])[wｗ])+$", RegexOptions.CultureInvariant);
    private static readonly Regex Honorific = new(@"-(san|kun|chan|sama|tan)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    // Emote lines arrive with the player's name cut off the front: "が Napu の頬にキスをした".
    private static readonly Regex Emote = new(@"^[がはをにのとも][\sA-Za-z]", RegexOptions.CultureInvariant);
    private static readonly Regex Contraction = new(@"'(re|ll|ve|m|d|s)\b", RegexOptions.CultureInvariant);
    private static readonly Regex Word = new(@"[a-z0-9]+", RegexOptions.CultureInvariant);

    public static readonly NativeLineMatcher Empty = new(Array.Empty<Entry>(), new Dictionary<string, double>(), 0);

    private readonly Entry[] entries;
    private readonly Dictionary<string, double> documentFrequency;
    private readonly int documents;

    private NativeLineMatcher(Entry[] entries, Dictionary<string, double> documentFrequency, int documents)
    {
        this.entries = entries;
        this.documentFrequency = documentFrequency;
        this.documents = documents;
    }

    public int Count => entries.Length;

    /// <summary>The lines it searches, tidied and without repeats, in the order they were given.</summary>
    public IEnumerable<Line> Lines => entries.Select(e => new Line(e.Japanese, e.Translation, e.Players));

    /// <summary>A native line, its English reading and how many players said it.</summary>
    public sealed record Line(string Japanese, string Translation, int Players);

    /// <summary>The user's own collection, as lines: only those Google read into English.</summary>
    public static IEnumerable<Line> FromCollected(IEnumerable<CollectedLine> collected) =>
        collected.Where(l => l.TranslationLang.Equals("en", StringComparison.OrdinalIgnoreCase))
                 .Select(l => new Line(l.Japanese, l.Translation, l.Senders.Count));

    /// <summary>
    /// The lines that ship with the plugin (Data/ffxiv_native_lines.json): stock
    /// phrases several players said, so /jp has some for users who collect nothing.
    /// </summary>
    public static IReadOnlyList<Line> LoadShipped()
    {
        using var stream = typeof(NativeLineMatcher).Assembly.GetManifestResourceStream(ShippedResource);
        if (stream == null)
            return Array.Empty<Line>();

        using var document = JsonDocument.Parse(stream);
        if (!document.RootElement.TryGetProperty("lines", out var array) || array.ValueKind != JsonValueKind.Array)
            return Array.Empty<Line>();

        var lines = new List<Line>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object &&
                item.TryGetProperty("ja", out var ja) && ja.ValueKind == JsonValueKind.String &&
                item.TryGetProperty("en", out var en) && en.ValueKind == JsonValueKind.String)
            {
                var players = item.TryGetProperty("players", out var p) && p.TryGetInt32(out var n) ? n : 1;
                lines.Add(new Line(ja.GetString()!, en.GetString()!, players));
            }
        }

        return lines;
    }

    /// <summary>
    /// Builds the matcher. A line listed twice (shipped and collected, or variants
    /// that tidy to the same text, ごめんなさい / ごめんなさい;;) is kept once with
    /// the first listing's English, so pass the shipped lines, whose English was
    /// checked by hand, first. It takes the largest player count; counts aren't
    /// added, since both listings may be the same players.
    /// </summary>
    public static NativeLineMatcher Build(IEnumerable<Line> lines)
    {
        var byJapanese = new Dictionary<string, (string Japanese, string Translation, List<string> Words, int Players)>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var japanese = Tidy(line.Japanese);
            if (japanese.Length < 2 || !japanese.Any(IsKanaOrKanji) || Emote.IsMatch(japanese) ||
                Honorific.IsMatch(line.Translation))
                continue;
            if (byJapanese.TryGetValue(japanese, out var known))
            {
                if (line.Players > known.Players)
                    byJapanese[japanese] = known with { Players = line.Players };
                continue;
            }

            var words = Words(line.Translation);
            if (words.Count > 0)
                byJapanese[japanese] = (japanese, SoundTag.Replace(line.Translation, string.Empty).Trim(), words, line.Players);
        }

        var usable = byJapanese.Values.ToList();

        var frequency = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var word in usable.SelectMany(u => u.Words.Distinct()))
            frequency[word] = frequency.GetValueOrDefault(word) + 1;

        var matcher = new NativeLineMatcher(Array.Empty<Entry>(), frequency, usable.Count);
        var built = usable.Select(u => new Entry(u.Japanese, u.Translation, u.Players, FfxivGlossary.ReverseKey(u.Translation),
                                                 matcher.Vector(u.Words), Bigrams(u.Japanese), Noise(u.Japanese)))
                          .ToArray();
        return new NativeLineMatcher(built, frequency, usable.Count);
    }

    /// <summary>
    /// The best line for <paramref name="english"/> (the user's text in English) given
    /// Google's Japanese for it, or null when no line is close enough to trust.
    /// </summary>
    public Match? Find(string english, string googleJapanese)
    {
        if (entries.Length == 0 || string.IsNullOrWhiteSpace(english))
            return null;

        var words = Words(english);
        if (words.Count == 0)
            return null;

        var query = Vector(words);
        var queryBigrams = Bigrams(googleJapanese ?? string.Empty);
        var minJapanese = words.Count == 1 ? MinJapaneseForOneWord : MinJapaneseFromOnePlayer;
        Entry? best = null;
        var bestScore = double.MinValue;
        foreach (var entry in entries)
        {
            if (entry.Noise > MaxNoise)
                continue;
            var englishScore = Cosine(query, entry.Vector);
            if (englishScore < MinEnglish)
                continue;
            var japaneseScore = Dice(queryBigrams, entry.Bigrams);
            if (entry.Players < ConfirmedPlayers && japaneseScore < minJapanese)
                continue;

            var score = englishScore + JapaneseWeight * japaneseScore +
                        PlayersWeight * Math.Log2(1 + entry.Players) - NoiseWeight * entry.Noise;
            if (score > bestScore)
            {
                bestScore = score;
                best = entry;
            }
        }

        return best == null ? null : new Match(best.Japanese, best.Translation, best.Players);
    }

    /// <summary>
    /// The line whose English is exactly <paramref name="english"/>, for a whole part
    /// of a longer /jp line. With no Google Japanese to compare against, only lines
    /// several players said count; the most said wins.
    /// </summary>
    public Match? FindExact(string english)
    {
        var key = FfxivGlossary.ReverseKey(english);
        if (key.Length == 0)
            return null;

        var best = entries.Where(e => e.Players >= ConfirmedPlayers && e.Noise <= MaxNoise && e.Key == key)
                          .MaxBy(e => e.Players);
        return best == null ? null : new Match(best.Japanese, best.Translation, best.Players);
    }

    /// <summary>The line as it would be copied: no sound tags, no trailing ;; ^^ or w.</summary>
    private static string Tidy(string japanese) =>
        TrailingNoise.Replace(SoundTag.Replace(japanese, string.Empty).Trim(), string.Empty).Trim();

    private static List<string> Words(string english)
    {
        var text = SoundTag.Replace(english, string.Empty).Normalize(NormalizationForm.FormKC).ToLowerInvariant()
                           .Replace('’', '\'').Replace("n't", " not");
        text = Contraction.Replace(text, " $1");
        return Word.Matches(text).Select(m => m.Value).ToList();
    }

    private Dictionary<string, double> Vector(List<string> words)
    {
        var vector = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var word in words)
        {
            var idf = Math.Log((documents + 1d) / (documentFrequency.GetValueOrDefault(word) + 1d)) + 1d;
            vector[word] = vector.GetValueOrDefault(word) + idf;
        }

        var norm = Math.Sqrt(vector.Values.Sum(v => v * v));
        if (norm > 0)
        {
            foreach (var word in vector.Keys.ToList())
                vector[word] /= norm;
        }

        return vector;
    }

    private static double Cosine(Dictionary<string, double> a, Dictionary<string, double> b)
    {
        var sum = 0d;
        foreach (var (word, weight) in a)
        {
            if (b.TryGetValue(word, out var other))
                sum += weight * other;
        }

        return sum;
    }

    /// <summary>Kana-folded bigrams of the Japanese alone: katakana read as hiragana, everything else dropped.</summary>
    private static Dictionary<string, int> Bigrams(string japanese)
    {
        var folded = new StringBuilder();
        foreach (var c in SoundTag.Replace(japanese, string.Empty).Normalize(NormalizationForm.FormKC))
        {
            if (c is >= 'ァ' and <= 'ヶ')
                folded.Append((char)(c - 0x60));
            else if (c is >= 'ぁ' and <= 'ゖ' or >= '一' and <= '鿿' || char.IsAsciiDigit(c))
                folded.Append(c);
        }

        var grams = new Dictionary<string, int>(StringComparer.Ordinal);
        var text = folded.ToString();
        if (text.Length == 1)
            grams[text] = 1;
        for (var i = 0; i + 1 < text.Length; i++)
        {
            var gram = text.Substring(i, 2);
            grams[gram] = grams.GetValueOrDefault(gram) + 1;
        }

        return grams;
    }

    private static double Dice(Dictionary<string, int> a, Dictionary<string, int> b)
    {
        var total = a.Values.Sum() + b.Values.Sum();
        if (total == 0)
            return 0;
        var shared = 0;
        foreach (var (gram, count) in a)
            shared += Math.Min(count, b.GetValueOrDefault(gram));
        return 2d * shared / total;
    }

    /// <summary>The share of the line that isn't Japanese text or its punctuation: kaomoji, symbols, pasted English.</summary>
    private static double Noise(string japanese)
    {
        var kept = japanese.Count(c => IsKanaOrKanji(c) || "ー〜~!?！？、。…".Contains(c));
        return 1d - (double)kept / Math.Max(1, japanese.Length);
    }

    private static bool IsKanaOrKanji(char c) => c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿';

    private sealed record Entry(string Japanese, string Translation, int Players, string Key,
                                Dictionary<string, double> Vector, Dictionary<string, int> Bigrams, double Noise);
}
