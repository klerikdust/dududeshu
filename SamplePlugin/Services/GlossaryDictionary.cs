using System;
using System.Collections.Generic;
using System.Linq;

namespace SamplePlugin.Services;

/// <summary>
/// One entry of the Dictionary page: the Japanese (empty for a Personal entry that links
/// other languages only) and how it reads in English, Indonesian and Traditional Chinese
/// (null where no source has it), with every source that lists it, highest ranked first.
/// <see cref="Key"/> is what the Personal glossary knows it by
/// (<see cref="UserGlossaryEntry.Identity"/>). <see cref="Verified"/> is the Verified entry with
/// this Japanese, if there is one, and <see cref="Romaji"/> its reading.
/// </summary>
public sealed record DictionaryEntry(
    string Key, string Japanese, string? English, string? Indonesian, string? Chinese, string? Romaji,
    IReadOnlyList<GlossarySource> Sources, IReadOnlyList<string> Aliases, GlossaryRow? Verified)
{
    /// <summary>The wording in <paramref name="lang"/> ("ja", "en", "zh-TW" or "id"); null when blank.</summary>
    public string? TextOf(string lang) => lang switch
    {
        "ja" => string.IsNullOrEmpty(Japanese) ? null : Japanese,
        "en" => English,
        "zh-TW" => Chinese,
        "id" => Indonesian,
        _ => null,
    };

    /// <summary>Only the player's own glossary lists it, so everything about it is theirs to change.</summary>
    public bool IsPersonalOnly => Sources.Count == 1 && Sources[0] == GlossarySource.Personal;
}

/// <summary>
/// Condenses the three glossary sources into one list for the Dictionary page. A line
/// two sources share (by <see cref="FfxivGlossary.KeyOf"/>) is one entry: the higher
/// ranked source's wording wins each language, and a language it leaves blank is
/// filled from the next. Entries come in the player's source order, each source in
/// its own order (Verified as the file lists it, Collected most-checked first).
/// </summary>
public static class GlossaryDictionary
{
    public static IReadOnlyList<DictionaryEntry> Build(
        IEnumerable<GlossarySource> order,
        IReadOnlyList<GlossaryRow> verified,
        IReadOnlyList<UserGlossaryEntry> personal,
        IEnumerable<NativeLineMatcher.Line> collected)
    {
        var byKey = new Dictionary<string, Merged>(StringComparer.Ordinal);
        var merged = new List<Merged>();
        foreach (var source in order)
        {
            var rows = source switch
            {
                GlossarySource.Personal => personal.Select(e => new Row(
                    e.Identity, e.Japanese, e.English, e.Indonesian, e.Chinese, null,
                    e.Aliases?.Values.SelectMany(list => list) ?? Enumerable.Empty<string>(), null)),
                GlossarySource.Verified => verified.Select(r => new Row(
                    FfxivGlossary.KeyOf(r.Japanese), r.Japanese, r.English, r.Indonesian, r.Chinese, r.Romaji, r.Aliases, r)),
                // Google's English reading, which for the shipped lines was checked by hand.
                GlossarySource.Collected => collected.Select(l => new Row(
                    FfxivGlossary.KeyOf(l.Japanese), l.Japanese, l.Translation, null, null, null, Array.Empty<string>(), null)),
                _ => Enumerable.Empty<Row>(),
            };

            foreach (var row in rows)
            {
                if (row.Key.Length == 0)
                    continue;
                if (!byKey.TryGetValue(row.Key, out var entry))
                {
                    byKey[row.Key] = entry = new Merged(row.Key, row.Japanese.Trim());
                    merged.Add(entry);
                }
                entry.Add(source, row);
            }
        }

        return merged.Select(m => m.ToEntry()).ToList();
    }

    private sealed record Row(
        string Key, string Japanese, string? English, string? Indonesian, string? Chinese, string? Romaji,
        IEnumerable<string> Aliases, GlossaryRow? Verified);

    private sealed class Merged(string key, string japanese)
    {
        private readonly List<GlossarySource> sources = new(3);
        private readonly List<string> aliases = new();
        private string? english;
        private string? indonesian;
        private string? chinese;
        private string? romaji;
        private GlossaryRow? verified;

        public void Add(GlossarySource source, Row row)
        {
            if (!sources.Contains(source))
                sources.Add(source);
            english ??= Clean(row.English);
            indonesian ??= Clean(row.Indonesian);
            chinese ??= Clean(row.Chinese);
            // Every source lists the same Japanese for the entry, so the Verified reading fits whichever wording shows.
            romaji ??= row.Romaji;
            verified ??= row.Verified;
            foreach (var alias in row.Aliases)
            {
                if (Clean(alias) is { } clean && !aliases.Contains(clean))
                    aliases.Add(clean);
            }
        }

        public DictionaryEntry ToEntry() =>
            new(key, japanese, english, indonesian, chinese, romaji, sources.ToArray(), aliases.ToArray(), verified);

        private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
