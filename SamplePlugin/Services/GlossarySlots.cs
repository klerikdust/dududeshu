using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SamplePlugin.Services;

/// <summary>
/// Glossary wordings with slots, written in braces: "is {role} available?" and
/// 「{role}空いてますか？」 are one entry. A line that has a real value where the
/// slot is ("is D3 available?") matches it, and the value is written into the
/// other language's wording (「D3空いてますか？」). <c>{role:d3}</c> reads as
/// <c>{role}</c>; what follows the colon is only an example.
/// <para>
/// A slot takes one kind of value, never free text, so "is the boss available?"
/// is left to Google: <c>{role}</c> takes a party role (MT, ST, H1, H2, D1–D4,
/// written back in capitals) and a slot with any other name takes a number of up
/// to three digits (「{lap}周」, "{lap} times"). Full-width input counts (Ｄ３, ５), and
/// a wording that ends in a question mark also matches without it.
/// An entry is used only when its Japanese has slots and every other wording has
/// the same ones; a slot can't be filled from a wording that doesn't have it.
/// </para>
/// </summary>
public static class GlossarySlots
{
    // {role}, { role }, {role:d3}, and the same with full-width braces.
    private static readonly Regex Slot = new(
        @"[{｛]\s*([A-Za-z][A-Za-z0-9_]*)\s*(?:[:：][^{}｛｝]*)?[}｝]", RegexOptions.CultureInvariant);

    private const string Role = "role";

    // Matched against text that is already lower-cased and folded to half-width.
    private const string RoleValue = "mt|st|h[12]|d[1-4]";
    private const string NumberValue = "[0-9]{1,3}";

    /// <summary>Whether <paramref name="text"/> has a slot.</summary>
    public static bool Has(string? text) => !string.IsNullOrEmpty(text) && Slot.IsMatch(text);

    /// <summary>
    /// Whether an entry with this Japanese and these other wordings can be used: the
    /// Japanese has slots, each appearing once, and every other wording has the same.
    /// </summary>
    public static bool Agree(string? japanese, IEnumerable<string?> wordings)
    {
        var expected = Signature(japanese);
        return expected is { Length: > 0 } &&
               wordings.Where(w => !string.IsNullOrWhiteSpace(w)).All(w => Signature(w) == expected);
    }

    /// <summary>Whether <paramref name="wording"/> has exactly the slots <paramref name="japanese"/> has.</summary>
    public static bool Same(string? japanese, string? wording) =>
        Signature(japanese) is { Length: > 0 } expected && Signature(wording) == expected;

    // The slot names, sorted; null when one appears twice, empty when there are none.
    private static string? Signature(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        var names = Slot.Matches(text).Select(m => m.Groups[1].Value.ToLowerInvariant()).ToList();
        return names.Distinct(StringComparer.Ordinal).Count() == names.Count
            ? string.Join(",", names.OrderBy(n => n, StringComparer.Ordinal))
            : null;
    }

    /// <summary>
    /// What matches <paramref name="wording"/> once a line is reduced by <paramref name="key"/>,
    /// the same reduction the line goes through before it is matched (case, width, spaces…).
    /// Null when the wording has no slot.
    /// </summary>
    public static Pattern? Compile(string wording, Func<string, string> key)
    {
        var reduced = key(wording);
        var names = new List<string>();
        var pattern = new StringBuilder("^");
        var last = 0;
        foreach (Match slot in Slot.Matches(reduced))
        {
            var name = slot.Groups[1].Value.ToLowerInvariant();
            if (names.Contains(name))
                return null;
            names.Add(name);
            pattern.Append(Regex.Escape(reduced[last..slot.Index]))
                   .Append('(').Append(name == Role ? RoleValue : NumberValue).Append(')');
            last = slot.Index + slot.Length;
        }

        if (names.Count == 0)
            return null;

        // A question may come without its mark (D3空いてますか, "is d3 available"): the
        // wording around the slot already says what it is. The output keeps the mark.
        var rest = reduced[last..];
        var asks = rest.EndsWith('?');
        pattern.Append(Regex.Escape(asks ? rest[..^1] : rest)).Append(asks ? @"\??$" : "$");
        return new Pattern(new Regex(pattern.ToString(), RegexOptions.CultureInvariant), names);
    }

    /// <summary><paramref name="wording"/> with each slot replaced by its value.</summary>
    public static string Fill(string wording, IReadOnlyDictionary<string, string> values) =>
        Slot.Replace(wording, m => values.TryGetValue(m.Groups[1].Value.ToLowerInvariant(), out var value) ? value : m.Value);

    /// <summary>A compiled slot wording.</summary>
    public sealed class Pattern
    {
        private readonly Regex regex;
        private readonly IReadOnlyList<string> names;

        internal Pattern(Regex regex, IReadOnlyList<string> names)
        {
            this.regex = regex;
            this.names = names;
        }

        /// <summary>
        /// The value of each slot in <paramref name="reduced"/> (a line already reduced by the
        /// same key as the wording), written the usual way (D3, 5); null when the line doesn't fit.
        /// </summary>
        public IReadOnlyDictionary<string, string>? Match(string reduced)
        {
            var match = regex.Match(reduced);
            if (!match.Success)
                return null;

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < names.Count; i++)
            {
                var value = match.Groups[i + 1].Value;
                values[names[i]] = names[i] == Role ? value.ToUpperInvariant() : value;
            }
            return values;
        }
    }
}
