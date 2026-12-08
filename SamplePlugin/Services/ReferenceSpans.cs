using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SamplePlugin.Services;

/// <summary>
/// What a reference has for a wording: its Japanese, the language the wording is
/// in, and whether the entry is a term (a name, job or callout) rather than a whole line.
/// </summary>
public readonly record struct ReferenceHit(string Japanese, string Lang, bool IsTerm);

/// <summary>
/// /jp for a line no reference knows whole, from the parts the references do know.
/// <para>
/// A line splits at punctuation into parts. A part that is exactly a whole-line
/// entry (こんばんは, またね) is used as it is, and the text around it is translated
/// on its own: handed to Google as a stand-in, a whole line reads as a noun and
/// breaks the grammar ("Thanks for the X1, X2!" → 「X1、X2をありがとう！」).
/// Terms (names, jobs, callouts) are matched as whole parts and as runs of words
/// inside one, longest first and then in the player's source order, and go to
/// Google as stand-ins, which it keeps and treats as names: "Paladin, can you
/// stop?" → "X1, can you stop?" → 「X1さん、やめてもらえますか？」 → 「ナイトさん、…」.
/// Everyday English words that are also loot or chat jargon ("need", "tell") are
/// left to Google inside a sentence.
/// </para>
/// <para>
/// A job name gets さん, as Japanese players call each other by job (ナイトさん,
/// 白魔さん): unless Google already gave it an honorific, and unless the line is
/// about the speaker ("I'm a Paladin" is 私はナイトです, never ナイトさん).
/// </para>
/// </summary>
public static class ReferenceSpans
{
    /// <summary>
    /// One reference: asked for a whole part of the line and, when it has terms,
    /// for a run of words inside one.
    /// </summary>
    public sealed record Source(string Name, Func<string, ReferenceHit?> Whole, Func<string, ReferenceHit?>? Term);

    /// <summary>The Japanese, the language of the line, and what was matched (for the log).</summary>
    public sealed record Result(string Japanese, string Lang, IReadOnlyList<string> Matched);

    private const int MaxWords = 8;

    // Where a line splits into parts looked up whole.
    private static readonly Regex Break = new(@"([,，、.。!！?？;；:：…~〜]+)", RegexOptions.CultureInvariant);

    // A stand-in as Google may give it back: X1, x1, X 1, Ｘ１, ×1.
    private static readonly Regex Placeholder = new(
        @"(?<![A-Za-z0-9])[XxＸｘ×]\s?([0-9０-９]{1,3})(?![0-9０-９])", RegexOptions.CultureInvariant);

    // A space between two Japanese characters, or before Japanese punctuation, once stand-ins are back.
    private static readonly Regex CjkGap = new(
        @"(?<=[　-〿぀-ヿ㐀-鿿＀-￯])[ \t]+(?=[　-〿぀-ヿ㐀-鿿＀-￯])", RegexOptions.CultureInvariant);

    // Words right before a job that make it the speaker's own: "I'm a", "I'll play",
    // "as", "my"; Indonesian "aku pakai", "sebagai"; Chinese 我是, 我玩.
    private static readonly Regex AboutMe = new(
        @"(?:(?:^|\s)(?:i'?m|i am|i'?ll be|i will be|i'?ll (?:go|play|take|switch to|swap to|change to)|i will (?:go|play|take)|i (?:play|main)|i'?m (?:playing|maining|on)|as|my|(?:aku|saya|gue|gw)(?:\s+(?:pakai|pake|main|jadi|mau|bawa))?|sebagai)\s+(?:(?:a|an|the)\s+)?|(?:我是|我玩|我用|我當|我來|我来)\s*)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // "I'm a X1" reads to Google as a place (「私はX1にいます」); "I am a X1" doesn't.
    private static readonly Regex ImContraction = new(@"\bI['’]?m\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // An honorific Google already put after a stand-in ("X1さん").
    private static readonly string[] Honorifics = ["さん", "サン", "様", "さま", "ちゃん", "くん", "君", "殿", "氏"];

    private const string Honorific = "さん";

    // Glossary terms that are everyday English inside a sentence: "I need a healer"
    // is not ニード, "tell me" is not テル. They still match as a whole part.
    private static readonly HashSet<string> EverydayWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "need", "greed", "pass", "roll", "tell", "taken", "carry",
    };

    /// <summary>
    /// The Japanese for <paramref name="text"/> built from the parts the references
    /// know, with <paramref name="google"/> translating the rest. Null when no part is
    /// known, or when Google lost a stand-in; the caller then translates the plain line.
    /// </summary>
    public static async Task<Result?> TranslateAsync(
        string text, IReadOnlyList<Source> sources, Func<string, Task<(string? Text, string Lang)>> google,
        Func<string, bool>? isJob = null)
    {
        isJob ??= _ => false;
        // A line that already holds something like a stand-in can't be restored safely.
        if (string.IsNullOrWhiteSpace(text) || sources.Count == 0 || Placeholder.IsMatch(text))
            return null;

        var parts = Break.Split(text);
        var matched = new List<string>();
        var output = new StringBuilder();
        var run = new StringBuilder();
        var runJapanese = new List<StandIn>();
        string? lang = null;
        string? pendingBreak = null;
        var afterLine = false;

        // Translates the text gathered since the last whole-line entry.
        async Task<bool> Flush()
        {
            var pending = run.ToString().Trim();
            run.Clear();
            if (pending.Length == 0)
                return true;

            string? done;
            if (runJapanese.Count > 0 && OnlyStandIns(pending))
            {
                // "Paladin, Warrior": nothing for Google to add.
                done = Restore(pending, runJapanese) is { } restored ? Punctuate(restored) : null;
            }
            else
            {
                var sent = runJapanese.Count > 0 ? ImContraction.Replace(pending, "I am") : pending;
                var (translated, detected) = await google(sent).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(translated))
                    return false;
                lang ??= detected;
                done = runJapanese.Count == 0 ? translated : Restore(translated, runJapanese);
            }

            runJapanese.Clear();
            if (done == null)
                return false;
            output.Append(done);
            return true;
        }

        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            // Split keeps the breaks at odd indexes.
            if (i % 2 == 1)
            {
                if (afterLine)
                    output.Append(Unrepeated(output, Punctuate(part)));
                else
                    pendingBreak = part;
                continue;
            }

            if (part.Trim().Length == 0)
                continue;

            var core = part.Trim();
            // A question keeps its '?' for the lookup: "okay?" is not "okay".
            var asks = i + 1 < parts.Length && parts[i + 1].IndexOfAny(['?', '？']) >= 0;
            var hit = (asks ? Ask(sources, core + "?", whole: true) : null) ?? Ask(sources, core, whole: true);
            if (hit is { IsTerm: false } line)
            {
                // A whole-line entry: what came before is translated on its own.
                if (!await Flush().ConfigureAwait(false))
                    return null;
                if (pendingBreak != null && output.Length > 0 && !IsPunctuation(output[^1]))
                    output.Append(Punctuate(pendingBreak));
                output.Append(line.Japanese).Append(isJob(line.Japanese) ? Honorific : string.Empty);
                matched.Add($"{core} → {line.Japanese}");
                lang ??= line.Lang;
                pendingBreak = null;
                afterLine = true;
                continue;
            }

            if (pendingBreak != null)
                run.Append(pendingBreak);
            pendingBreak = null;
            afterLine = false;
            run.Append(' ');
            if (hit is { } term)
                run.Append(Mark(term, core, isJob(term.Japanese), runJapanese, matched, ref lang));
            else
                run.Append(ShieldTerms(core, sources, isJob, runJapanese, matched, ref lang));
        }

        if (matched.Count == 0)
            return null;
        if (pendingBreak != null)
            run.Append(pendingBreak);
        if (!await Flush().ConfigureAwait(false))
            return null;

        return new Result(CjkGap.Replace(output.ToString(), string.Empty).Trim(), lang ?? string.Empty, matched);
    }

    /// <summary>A stand-in's Japanese, and whether it is a job that takes さん.</summary>
    private readonly record struct StandIn(string Japanese, bool Honor);

    /// <summary>
    /// Google's translation of a stand-in text with the Japanese put back, or null when
    /// a stand-in went missing or came back as something else.
    /// </summary>
    private static string? Restore(string translated, IReadOnlyList<StandIn> japanese)
    {
        var seen = new bool[japanese.Count];
        var broken = false;
        var restored = Placeholder.Replace(translated, m =>
        {
            var n = int.Parse(m.Groups[1].Value.Normalize(NormalizationForm.FormKC), CultureInfo.InvariantCulture) - 1;
            if (n < 0 || n >= japanese.Count)
            {
                broken = true;
                return m.Value;
            }

            seen[n] = true;
            var after = translated[(m.Index + m.Length)..].TrimStart(' ');
            var honored = !japanese[n].Honor || Honorifics.Any(h => after.StartsWith(h, StringComparison.Ordinal));
            return honored ? japanese[n].Japanese : japanese[n].Japanese + Honorific;
        });

        return broken || seen.Contains(false) ? null : CjkGap.Replace(restored, string.Empty);
    }

    private static ReferenceHit? Ask(IReadOnlyList<Source> sources, string text, bool whole)
    {
        foreach (var source in sources)
        {
            var lookup = whole ? source.Whole : source.Term;
            if (lookup?.Invoke(text) is { } hit)
                return hit;
        }

        return null;
    }

    private static string Mark(ReferenceHit hit, string wording, bool honor, List<StandIn> japanese, List<string> matched,
                               ref string? lang)
    {
        japanese.Add(new StandIn(hit.Japanese, honor));
        matched.Add($"{wording} → {hit.Japanese}");
        lang ??= hit.Lang;
        return $"X{japanese.Count}";
    }

    /// <summary>The part with every term it holds replaced by a stand-in, the longest run of words first.</summary>
    private static string ShieldTerms(string part, IReadOnlyList<Source> sources, Func<string, bool> isJob,
                                      List<StandIn> japanese, List<string> matched, ref string? lang)
    {
        var words = Words(part);
        var shielded = new StringBuilder();
        var cursor = 0;
        for (var w = 0; w < words.Count;)
        {
            var took = 0;
            for (var count = Math.Min(MaxWords, words.Count - w); count >= 1 && took == 0; count--)
            {
                var start = words[w].Start;
                var end = words[w + count - 1].End;
                var span = part[start..end];
                if (span.Length < 2 || (count == 1 && EverydayWords.Contains(span)))
                    continue;
                var hit = Ask(sources, span, whole: false);
                // "Paladin's mit": the term is the name, and the 's stays for Google ("X1's mit" → 「X1の軽減」).
                if (hit == null && span.Length > 3 && (span.EndsWith("'s", StringComparison.OrdinalIgnoreCase) ||
                                                       span.EndsWith("’s", StringComparison.OrdinalIgnoreCase)))
                {
                    hit = Ask(sources, span[..^2], whole: false);
                    if (hit != null)
                    {
                        end -= 2;
                        span = span[..^2];
                    }
                }

                if (hit is not { } found)
                    continue;

                // A job takes さん unless the words before it make it the speaker's own.
                var honor = isJob(found.Japanese) && !AboutMe.IsMatch(part[..start].Replace('’', '\''));
                shielded.Append(part, cursor, start - cursor).Append(Mark(found, span, honor, japanese, matched, ref lang));
                cursor = end;
                took = count;
            }

            w += Math.Max(took, 1);
        }

        return shielded.Append(part, cursor, part.Length - cursor).ToString();
    }

    /// <summary>
    /// The words of a part: runs of Latin letters and digits (with inner ' and -),
    /// and each Chinese or Japanese character on its own, since those aren't spaced.
    /// </summary>
    private static List<(int Start, int End)> Words(string part)
    {
        var words = new List<(int, int)>();
        for (var i = 0; i < part.Length;)
        {
            if (IsCjk(part[i]))
            {
                words.Add((i, i + 1));
                i++;
                continue;
            }

            if (!char.IsLetterOrDigit(part[i]))
            {
                i++;
                continue;
            }

            var end = i + 1;
            while (end < part.Length &&
                   (IsWordChar(part[end]) ||
                    (part[end] is '\'' or '’' or '-' && end + 1 < part.Length && IsWordChar(part[end + 1]))))
                end++;
            words.Add((i, end));
            i = end;
        }

        return words;
    }

    /// <summary>Whether a text is nothing but stand-ins, punctuation and spaces.</summary>
    private static bool OnlyStandIns(string text) =>
        Placeholder.Replace(text, string.Empty).All(c => char.IsWhiteSpace(c) || char.IsPunctuation(c));

    /// <summary>Breaks in Japanese punctuation: , → 、 . → 。 ! → ！ ? → ？ ... → …</summary>
    private static string Punctuate(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Replace("...", "…"))
        {
            sb.Append(c switch
            {
                ',' or '，' or ';' or '；' or ':' or '：' => '、',
                '.' => '。',
                '!' => '！',
                '?' => '？',
                '~' => '〜',
                _ => c,
            });
        }

        return sb.ToString().Replace(" ", string.Empty);
    }

    /// <summary>
    /// The marks typed after a whole-line entry, less the one the entry already ends with:
    /// 他いませんか？ followed by "?" stays 他いませんか？, not 他いませんか？？ ("?!" still adds ！).
    /// </summary>
    private static string Unrepeated(StringBuilder output, string marks) =>
        output.Length > 0 && marks.Length > 0 && Punctuate(output[^1].ToString()) == marks[..1] ? marks[1..] : marks;

    private static bool IsPunctuation(char c) => char.IsPunctuation(c) || c is '〜' or '~';

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) && !IsCjk(c);

    private static bool IsCjk(char c) => c is >= '぀' and <= 'ヿ' or >= '㐀' and <= '鿿' or >= '豈' and <= '﫿';
}
