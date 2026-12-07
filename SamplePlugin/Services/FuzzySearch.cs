using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace SamplePlugin.Services;

/// <summary>
/// The Review page's search: forgiving about how a line is typed, and ranked. Case,
/// width, spaces, apostrophes and punctuation never matter. A text that holds the query
/// as typed matches best ("itsokay" finds "It's okay!", "疲れ" finds "お疲れ様"), as long
/// as an English query starts where a word does, so "heal" doesn't find "the allies".
/// Otherwise every word of the query has to find a word in the text: the same word, the
/// start of one ("thank" finds "thanks"), its stem ("thanks" finds "thank"), or one a
/// typo or two away ("tahnks", "thnak", "parrty"). Word order doesn't matter, and small
/// words like "the" or "for" may be missing. Japanese has no spaces, so a Japanese line
/// counts as one long word.
/// </summary>
public sealed class FuzzySearch
{
    /// <summary>The score of a text that is the query, as typed: ranked above the texts that only hold it.</summary>
    public const float Whole = 1.1f;

    /// <summary>The score of a text that holds the query as typed.</summary>
    public const float Exact = 1f;

    private const float SameWord = 0.9f;
    private const float StartOfWord = 0.8f;
    private const float Stem = 0.75f;
    private const float Typo = 0.7f;
    private const float TypoPenalty = 0.15f;
    private const float InsideWord = 0.6f;
    private const float SmallWordWeight = 0.25f;
    private const int MinStem = 5;
    private const int MaxSuffix = 3;
    private const int MinInside = 5;
    private const int MinSlip = 3;

    // Words a query may have that the text doesn't ("thank you for the help"
    // finds "Thank you for your help"). They can't make a match on their own.
    private static readonly HashSet<string> SmallWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "to", "of", "for", "in", "on", "at", "with", "is", "are", "was", "be", "it", "its", "and", "or",
    };

    // Searched texts are split into words once. The page's lists keep the same string
    // instances from one snapshot to the next, so the table forgets a text with them.
    private static readonly ConditionalWeakTable<string, Prepared> PreparedTexts = new();

    private readonly Prepared query;
    private readonly bool onlySmallWords;

    public FuzzySearch(string text)
    {
        query = Prepare(text ?? string.Empty);
        // "for the" has nothing but small words, so they all count.
        onlySmallWords = query.Words.All(SmallWords.Contains);
    }

    /// <summary>False for a query with nothing to look for, which every text matches.</summary>
    public bool IsActive => query.Joined.Length > 0;

    /// <summary>How well <paramref name="text"/> matches, from 0 (not at all) to <see cref="Whole"/>.</summary>
    public float Score(string? text)
    {
        if (!IsActive || string.IsNullOrWhiteSpace(text))
            return 0f;

        var prepared = PreparedTexts.GetValue(text, Prepare);
        if (prepared.Joined == query.Joined)
            return Whole;
        if (HoldsQuery(prepared))
            return Exact;

        float total = 0f, weights = 0f;
        var found = false;
        foreach (var word in query.Words)
        {
            var small = !onlySmallWords && SmallWords.Contains(word);
            var best = Best(word, prepared);
            if (best <= 0f && !small)
                return 0f;
            found |= best > 0f && !small;
            var weight = small ? SmallWordWeight : 1f;
            total += best * weight;
            weights += weight;
        }

        return found ? total / weights : 0f;
    }

    /// <summary>The best of the scores of <paramref name="texts"/>.</summary>
    public float Score(IEnumerable<string?> texts)
    {
        var best = 0f;
        foreach (var text in texts)
        {
            best = MathF.Max(best, Score(text));
            if (best >= Whole)
                break;
        }
        return best;
    }

    /// <summary>
    /// The items with any text that matches, best match first; equally good ones
    /// keep their order in <paramref name="items"/>. Safe off the draw thread.
    /// </summary>
    public List<T> Rank<T>(IEnumerable<T> items, Func<T, IEnumerable<string?>> texts) =>
        items.Select(item => (item, score: Score(texts(item))))
             .Where(match => match.score > 0f)
             .OrderByDescending(match => match.score)
             .Select(match => match.item)
             .ToList();

    /// <summary>
    /// The query's letters appear in the text's, in a row. In English they must start
    /// where a word does; Japanese has no word breaks to start at.
    /// </summary>
    private bool HoldsQuery(Prepared text)
    {
        var at = text.Joined.IndexOf(query.Joined, StringComparison.Ordinal);
        while (at >= 0)
        {
            if (at == 0 || Array.BinarySearch(text.Starts, at) >= 0 || !IsLatin(text.Joined[at]) || !IsLatin(text.Joined[at - 1]))
                return true;
            at = text.Joined.IndexOf(query.Joined, at + 1, StringComparison.Ordinal);
        }
        return false;
    }

    private static bool IsLatin(char c) => c < 0x250 && char.IsLetterOrDigit(c);

    private static float Best(string word, Prepared text)
    {
        var best = 0f;
        foreach (var candidate in text.Words)
        {
            best = MathF.Max(best, WordScore(word, candidate));
            if (best >= SameWord)
                return best;
        }

        // Typed as one word what the text splits in two ("goodjob thanks"). Only whole
        // or started words: anything looser across the seam finds "heal" in "the allies".
        foreach (var pair in text.Pairs)
        {
            if (pair == word)
                return SameWord;
            if (pair.StartsWith(word, StringComparison.Ordinal))
                best = MathF.Max(best, StartOfWord);
        }
        return best;
    }

    private static float WordScore(string word, string candidate)
    {
        if (word == candidate)
            return SameWord;
        if (candidate.StartsWith(word, StringComparison.Ordinal))
            return StartOfWord;
        if (IsStemOf(candidate, word) && word.StartsWith(candidate, StringComparison.Ordinal))
            return Stem;
        if (word.Length >= MinSlip && SameStart(word, candidate) && Typos(word, candidate) is > 0 and var typos)
            return Typo - TypoPenalty * (typos - 1);

        // "heals" in "overheals"; shorter words sit inside too many others ("sage" in "message", "art" in "party").
        return word.Length >= MinInside && candidate.Contains(word, StringComparison.Ordinal) ? InsideWord : 0f;
    }

    /// <summary>
    /// How many typos <paramref name="word"/> is from <paramref name="candidate"/>, or from
    /// its start for a word still being typed ("thnak" finds "thanks"); 0 when it's further.
    /// </summary>
    private static int Typos(string word, string candidate)
    {
        // The commonest slips count even in short words: two neighbours swapped ("wrok",
        // "teh") and a doubled letter typed once or twice ("sory", "parrty"). A slip in a
        // longer form still finds the stem ("tahnks" finds "thank"), other typos don't:
        // "thanks" would find "think".
        if (IsSlip(word, candidate))
            return 1;
        for (var length = Math.Max(1, word.Length - 1); length <= word.Length + 1 && length < candidate.Length; length++)
        {
            if (IsSlip(word, candidate.AsSpan(0, length)))
                return 1;
        }
        if (IsStemOf(candidate, word) && IsSlip(word.AsSpan(0, candidate.Length), candidate))
            return 1;

        var allowed = AllowedTypos(word.Length);
        if (allowed == 0 || candidate.Length < word.Length - allowed)
            return 0;
        var distance = Distance(word, candidate);
        var longest = Math.Min(candidate.Length - 1, word.Length + allowed);
        for (var length = word.Length - allowed; length <= longest && distance > 1; length++)
            distance = Math.Min(distance, Distance(word, candidate.AsSpan(0, length)));
        return distance <= allowed ? distance : 0;
    }

    private static bool IsSlip(ReadOnlySpan<char> a, ReadOnlySpan<char> b) =>
        IsSwap(a, b) || (a.Length > b.Length ? IsDoubling(a, b) : IsDoubling(b, a));

    /// <summary>Equal but for two neighbours in swapped places: "wrok" and "work".</summary>
    private static bool IsSwap(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        if (a.Length != b.Length)
            return false;
        var i = 0;
        while (i < a.Length && a[i] == b[i])
            i++;
        return i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && a[(i + 2)..].SequenceEqual(b[(i + 2)..]);
    }

    /// <summary><paramref name="longer"/> is <paramref name="shorter"/> with one letter doubled: "sorry" and "sory".</summary>
    private static bool IsDoubling(ReadOnlySpan<char> longer, ReadOnlySpan<char> shorter)
    {
        if (longer.Length != shorter.Length + 1)
            return false;
        var i = 0;
        while (i < shorter.Length && longer[i] == shorter[i])
            i++;
        var doubled = (i > 0 && longer[i] == longer[i - 1]) || (i + 1 < longer.Length && longer[i] == longer[i + 1]);
        return doubled && longer[(i + 1)..].SequenceEqual(shorter[i..]);
    }

    // Long enough that it isn't just a short word ("than" is no stem of "thanks", "good" none of "goodjob").
    private static bool IsStemOf(string stem, string word) =>
        stem.Length >= MinStem && stem.Length < word.Length && word.Length - stem.Length <= MaxSuffix;

    // Short words have too many neighbours one typo away ("tank" and "thank", "heal" and "hell").
    private static int AllowedTypos(int length) => length switch
    {
        < 5 => 0,
        < 8 => 1,
        _ => 2,
    };

    // Typos rarely hit the first letter, and checking it first skips most words.
    private static bool SameStart(string word, string candidate) =>
        word[0] == candidate[0] || (word.Length > 1 && candidate.Length > 1 && word[0] == candidate[1] && word[1] == candidate[0]);

    /// <summary>Edits between two words: inserts, deletes, substitutions and swaps of neighbours ("teh").</summary>
    private static int Distance(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        Span<int> rows = stackalloc int[(b.Length + 1) * 3];
        var previous2 = rows[..(b.Length + 1)];
        var previous = rows.Slice(b.Length + 1, b.Length + 1);
        var current = rows[((b.Length + 1) * 2)..];
        for (var j = 0; j <= b.Length; j++)
            previous[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    current[j] = Math.Min(current[j], previous2[j - 2] + 1);
            }

            var spare = previous2;
            previous2 = previous;
            previous = current;
            current = spare;
        }

        return previous[b.Length];
    }

    /// <summary>
    /// Lower-case words of letters and digits, apostrophes dropped ("Don't" is "dont"),
    /// width folded; everything else (spaces, punctuation, kaomoji, game glyphs) splits
    /// words. Joined is the words run together, Starts where each one begins in it.
    /// </summary>
    private static Prepared Prepare(string text)
    {
        var folded = text.Normalize(NormalizationForm.FormKC).ToLower(CultureInfo.InvariantCulture);
        var words = new List<string>();
        var joined = new StringBuilder(folded.Length);
        var word = new StringBuilder();
        foreach (var c in folded)
        {
            if (char.IsLetterOrDigit(c))
                word.Append(c);
            else if (c is not ('\'' or '‘' or '’' or 'ʼ' or '`' or '´') && word.Length > 0)
                Flush();
        }

        if (word.Length > 0)
            Flush();

        var starts = new int[words.Count];
        for (int i = 0, at = 0; i < words.Count; at += words[i].Length, i++)
            starts[i] = at;
        var pairs = new string[Math.Max(0, words.Count - 1)];
        for (var i = 0; i < pairs.Length; i++)
            pairs[i] = words[i] + words[i + 1];
        return new Prepared(joined.ToString(), words.ToArray(), starts, pairs);

        void Flush()
        {
            words.Add(word.ToString());
            joined.Append(word);
            word.Clear();
        }
    }

    private sealed record Prepared(string Joined, string[] Words, int[] Starts, string[] Pairs);
}
