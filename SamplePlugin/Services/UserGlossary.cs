using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SamplePlugin.Services;

/// <summary>
/// The user's own glossary entries, approved from collected chat lines in the
/// review window. Stored as <c>user_glossary.json</c> in the plugin config
/// folder, in the same format as <c>Data/ffxiv_jp_glossary.json</c>, so an
/// export can be pasted straight into the shipped glossary. Loaded on top of
/// the built-in glossary: an entry here replaces a built-in one with the same
/// Japanese.
/// </summary>
public sealed class UserGlossary
{
    public const string FileName = "user_glossary.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Keep Japanese and Chinese readable in the file and in exports.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // Where /jp input splits into lines looked up one by one ("Hey! GG").
    // '?' stays part of its line, as in the glossary: "okay?" is not "okay".
    private static readonly Regex SentenceBreak = new(@"([!.。！…]+)", RegexOptions.CultureInvariant);

    private readonly object gate = new();
    private readonly string path;
    private List<UserGlossaryEntry> entries = new();
    private Dictionary<string, (string Japanese, string Lang, bool IsTerm)> toJapanese = new(StringComparer.Ordinal);
    // The same, for the entries that are terms only: what /jp may swap inside a sentence.
    private Dictionary<string, (string Japanese, string Lang, bool IsTerm)> termsToJapanese = new(StringComparer.Ordinal);
    // Wordings with slots ("is {role} available?"), matched as whole lines only.
    private List<(GlossarySlots.Pattern Pattern, string Japanese, string Lang)> slotted = new();
    private DateTime loadedWriteTime;

    public UserGlossary(string configDirectory)
    {
        path = Path.Combine(configDirectory, FileName);
        Load();
    }

    /// <summary>
    /// Reloads the file if it was edited outside the plugin since it was last
    /// read or written. Returns true when it was.
    /// </summary>
    public bool ReloadIfChanged()
    {
        lock (gate)
        {
            if (WriteTime() == loadedWriteTime)
                return false;
            Load();
            return true;
        }
    }

    /// <summary>
    /// The Japanese for <paramref name="text"/> when it is exactly the
    /// English, Chinese or Indonesian of one of the user's entries or one of
    /// its aliases (compared by <see cref="FfxivGlossary.ReverseKey"/>), or a
    /// run of such lines ("Hey! GG, thanks!"). Null when any part is unknown, so
    /// the caller translates the whole text normally. Only whole lines match:
    /// a word inside a sentence ("stack" in "stack on me") can mean too many
    /// things to swap blindly.
    /// </summary>
    public (string Japanese, string Lang)? ToJapanese(string text)
    {
        lock (gate)
        {
            if ((toJapanese.Count == 0 && slotted.Count == 0) || string.IsNullOrWhiteSpace(text))
                return null;

            if (toJapanese.TryGetValue(FfxivGlossary.ReverseKey(text), out var whole))
                return (whole.Japanese, whole.Lang);
            if (FillSlots(text) is { } filled)
                return filled;

            var sb = new StringBuilder();
            string? lang = null;
            foreach (var part in SentenceBreak.Split(text))
            {
                if (SentenceBreak.IsMatch(part))
                {
                    // Keep the user's emphasis unless the Japanese already has its own.
                    if (sb.Length > 0 && !char.IsPunctuation(sb[^1]))
                        sb.Append(part.Contains('!') || part.Contains('！') ? "！" : part.Length > 1 ? "…" : "。");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(part))
                    continue;
                if (toJapanese.TryGetValue(FfxivGlossary.ReverseKey(part), out var hit))
                {
                    sb.Append(hit.Japanese);
                    lang ??= hit.Lang;
                }
                else if (FillSlots(part) is { } line)
                {
                    sb.Append(line.Japanese);
                    lang ??= line.Lang;
                }
                else
                {
                    return null;
                }
            }

            return lang == null ? null : (sb.ToString(), lang);
        }
    }

    /// <summary>
    /// The entry whose wording is exactly <paramref name="text"/>, or whose wording with
    /// slots fits it, for a whole part of a /jp line.
    /// </summary>
    public ReferenceHit? Lookup(string text)
    {
        if (Find(toJapanese, text) is { } hit)
            return hit;
        lock (gate)
            return FillSlots(text) is { } line ? new ReferenceHit(line.Japanese, line.Lang, false) : null;
    }

    // The Japanese of the first wording with slots that fits text, its values written in.
    // Callers hold the lock.
    private (string Japanese, string Lang)? FillSlots(string text)
    {
        if (slotted.Count == 0)
            return null;
        var key = FfxivGlossary.ReverseKey(text);
        foreach (var (pattern, japanese, lang) in slotted)
        {
            if (pattern.Match(key) is { } values)
                return (GlossarySlots.Fill(japanese, values), lang);
        }
        return null;
    }

    /// <summary>The term entry whose wording is exactly <paramref name="text"/>, for words inside a /jp line.</summary>
    public ReferenceHit? LookupTerm(string text) => Find(termsToJapanese, text);

    private ReferenceHit? Find(Dictionary<string, (string Japanese, string Lang, bool IsTerm)> index, string text)
    {
        lock (gate)
        {
            return FfxivGlossary.ReverseKey(text) is { Length: > 0 } key && index.TryGetValue(key, out var hit)
                ? new ReferenceHit(hit.Japanese, hit.Lang, hit.IsTerm)
                : null;
        }
    }

    public int Count
    {
        get { lock (gate) return entries.Count; }
    }

    public IReadOnlyList<UserGlossaryEntry> Snapshot()
    {
        lock (gate)
            return entries.Select(e => e.Clone()).ToList();
    }

    /// <summary>Adds the entry, or replaces the one with the same <see cref="UserGlossaryEntry.Identity"/>.</summary>
    public void Upsert(UserGlossaryEntry entry) => Replace(entry.Identity, entry);

    /// <summary>
    /// Puts <paramref name="entry"/> in place of the entry known as <paramref name="identity"/>,
    /// for an edit that may change what identifies it (the Japanese, or for an entry without
    /// Japanese any wording). An entry already known as the new identity is replaced too.
    /// </summary>
    public void Replace(string identity, UserGlossaryEntry entry)
    {
        var key = entry.Identity;
        lock (gate)
        {
            var at = entries.FindIndex(e => e.Identity == identity);
            entries.RemoveAll(e => e.Identity == identity || e.Identity == key);
            // An edited entry keeps its place in the file.
            entries.Insert(at >= 0 ? Math.Min(at, entries.Count) : entries.Count, entry.Clone());
            Indexed();
            Save();
        }
    }

    /// <summary>The entry known as <paramref name="identity"/>, as a copy; null when there is none.</summary>
    public UserGlossaryEntry? Find(string identity)
    {
        lock (gate)
            return entries.FirstOrDefault(e => e.Identity == identity)?.Clone();
    }

    /// <summary>Removes the entry with this Japanese.</summary>
    public void Remove(string japanese)
    {
        if (!string.IsNullOrWhiteSpace(japanese))
            RemoveIdentity(FfxivGlossary.KeyOf(japanese));
    }

    public void RemoveIdentity(string identity)
    {
        lock (gate)
        {
            if (entries.RemoveAll(e => e.Identity == identity) > 0)
            {
                Indexed();
                Save();
            }
        }
    }

    /// <summary>The entries as glossary JSON, ready to feed to <see cref="FfxivGlossary.Parse"/>.</summary>
    public string ToJson()
    {
        lock (gate)
            return JsonSerializer.Serialize(new UserGlossaryFile { Entries = entries }, JsonOptions);
    }

    public Stream ToStream() => new MemoryStream(Encoding.UTF8.GetBytes(ToJson()));

    private void Load()
    {
        try
        {
            loadedWriteTime = WriteTime();
            if (!File.Exists(path))
            {
                entries = new();
                Indexed();
                return;
            }
            var file = JsonSerializer.Deserialize<UserGlossaryFile>(File.ReadAllText(path), JsonOptions);
            entries = file?.Entries?.Where(e => e.IsUsable).ToList() ?? new();
            Indexed();
        }
        catch (Exception ex)
        {
            // Keep the broken file for the user to fix; it is only overwritten
            // once they approve a new entry.
            Plugin.Log.Warning($"[dudu的書] user glossary unreadable: {ex.Message}");
        }
    }

    private void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(new UserGlossaryFile { Entries = entries }, JsonOptions);
            var temp = path + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, path, true);
            loadedWriteTime = WriteTime();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning($"[dudu的書] could not save user glossary: {ex.Message}");
        }
    }

    // Rebuilds the /jp lookup. A later entry wins when two share a rendering,
    // and any entry's own rendering wins over another entry's alias.
    private void Indexed()
    {
        var plain = entries.Where(e => !HasSlots(e)).ToList();
        toJapanese = Index(plain);
        termsToJapanese = Index(plain.Where(e => !e.IsPhrase));
        slotted = SlotIndex(entries.Where(HasSlots).ToList());
    }

    private static bool HasSlots(UserGlossaryEntry entry) =>
        GlossarySlots.Has(entry.Japanese) || GlossarySlots.Has(entry.English) ||
        GlossarySlots.Has(entry.Chinese) || GlossarySlots.Has(entry.Indonesian);

    // The wordings of entries with slots. As in Index, a later entry wins and any
    // entry's own wording comes before another entry's alias. An entry whose
    // wordings don't share the same slots is left out: a slot can't be filled
    // from a wording that doesn't have it.
    private static List<(GlossarySlots.Pattern, string, string)> SlotIndex(IReadOnlyList<UserGlossaryEntry> source)
    {
        var usable = new List<UserGlossaryEntry>();
        foreach (var entry in source.Reverse())
        {
            if (GlossarySlots.Agree(entry.Japanese, [entry.English, entry.Chinese, entry.Indonesian]))
                usable.Add(entry);
            else
                Warn($"[dudu的書] Personal entry '{entry.Japanese ?? entry.English}' is not used: " +
                     "its Japanese needs {slots}, and every other wording the same ones.");
        }

        var list = new List<(GlossarySlots.Pattern, string, string)>();
        void Add(UserGlossaryEntry entry, string? text, string lang)
        {
            if (!string.IsNullOrWhiteSpace(text) && GlossarySlots.Same(entry.Japanese, text) &&
                GlossarySlots.Compile(text, FfxivGlossary.ReverseKey) is { } pattern)
                list.Add((pattern, entry.Japanese!.Trim(), lang));
        }

        foreach (var entry in usable)
        {
            Add(entry, entry.English, "en");
            Add(entry, entry.Chinese, "zh-TW");
            Add(entry, entry.Indonesian, "id");
        }
        foreach (var entry in usable)
            foreach (var (lang, aliases) in entry.Aliases ?? new())
                foreach (var alias in aliases)
                    Add(entry, alias, lang);
        return list;
    }

    private static void Warn(string message)
    {
        try
        {
            Plugin.Log?.Warning(message);
        }
        catch
        {
            // Plugin services are unavailable in standalone build/test contexts.
        }
    }

    private static Dictionary<string, (string, string, bool)> Index(IEnumerable<UserGlossaryEntry> source)
    {
        // An entry without Japanese has nothing to give /jp.
        var list = source.Where(e => !string.IsNullOrWhiteSpace(e.Japanese)).ToList();
        var index = new Dictionary<string, (string, string, bool)>(StringComparer.Ordinal);
        void Put(string? text, UserGlossaryEntry entry, string lang)
        {
            if (!string.IsNullOrWhiteSpace(text) && FfxivGlossary.ReverseKey(text) is { Length: > 0 } key)
                index[key] = (entry.Japanese.Trim(), lang, !entry.IsPhrase);
        }

        foreach (var entry in list)
        {
            foreach (var (lang, aliases) in entry.Aliases ?? new())
                foreach (var alias in aliases)
                    Put(alias, entry, lang);
        }
        foreach (var entry in list)
        {
            Put(entry.English, entry, "en");
            Put(entry.Chinese, entry, "zh-TW");
            Put(entry.Indonesian, entry, "id");
        }
        return index;
    }

    private DateTime WriteTime() => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

    private sealed class UserGlossaryFile
    {
        [JsonPropertyName("about")]
        public string About { get; set; } =
            "Your own dudu的書 glossary entries, approved in the glossary review window. " +
            "Same format as Data/ffxiv_jp_glossary.json.";

        [JsonPropertyName("entries")]
        public List<UserGlossaryEntry> Entries { get; set; } = new();
    }
}

public sealed class UserGlossaryEntry
{
    // The languages an entry can hold, as the glossary files name them.
    private static readonly string[] Languages = ["ja", "en", "zh-TW", "id"];

    /// <summary>The Japanese; empty for an entry that links other languages only.</summary>
    [JsonPropertyName("ja")]
    public string Japanese { get; set; } = string.Empty;

    /// <summary>
    /// The English; null when the entry leaves it to the Verified entry with the same
    /// Japanese, or has none. Every other rendering is optional the same way.
    /// </summary>
    [JsonPropertyName("en")]
    public string? English { get; set; }

    [JsonPropertyName("zh-TW")]
    public string? Chinese { get; set; }

    [JsonPropertyName("id")]
    public string? Indonesian { get; set; }

    /// <summary>
    /// Other ways people type this line, per language ("no worries" for
    /// どまです). /jp recognises them too; they are never used as a translation.
    /// </summary>
    [JsonPropertyName("aliases")]
    public Dictionary<string, List<string>>? Aliases { get; set; }

    /// <summary>"phrase" for a whole chat line; null for a term used inside sentences.</summary>
    [JsonPropertyName("mode")]
    public string? Mode { get; set; }

    [JsonPropertyName("src")]
    public string Source { get; set; } = "user";

    [JsonIgnore]
    public bool IsPhrase => Mode == "phrase";

    /// <summary>
    /// What tells this entry from the others: its Japanese as <see cref="FfxivGlossary.KeyOf"/>
    /// compares it, the same key the Verified glossary and collected lines use. An entry
    /// without Japanese is known by all its wordings instead.
    /// </summary>
    [JsonIgnore]
    public string Identity => IdentityOf(Japanese, English, Chinese, Indonesian);

    public static string IdentityOf(string? japanese, string? english, string? chinese, string? indonesian) =>
        !string.IsNullOrWhiteSpace(japanese)
            ? FfxivGlossary.KeyOf(japanese)
            : $"~{Reverse(english)}|{Reverse(chinese)}|{Reverse(indonesian)}";

    private static string Reverse(string? text) => string.IsNullOrWhiteSpace(text) ? string.Empty : FfxivGlossary.ReverseKey(text);

    /// <summary>How many of Japanese, English, Chinese and Indonesian are filled in.</summary>
    [JsonIgnore]
    public int FilledCount => Languages.Count(lang => !string.IsNullOrWhiteSpace(Get(lang)));

    /// <summary>At least two languages, so the entry links one wording to another.</summary>
    [JsonIgnore]
    public bool IsUsable => FilledCount >= 2;

    /// <summary>Whether it says anything of its own besides the Japanese: a rendering or an alias.</summary>
    [JsonIgnore]
    public bool HasOwnWording =>
        !string.IsNullOrWhiteSpace(English) || !string.IsNullOrWhiteSpace(Chinese) || !string.IsNullOrWhiteSpace(Indonesian) ||
        Aliases?.Values.Any(list => list.Count > 0) == true;

    /// <summary>The wording in <paramref name="lang"/> ("ja", "en", "zh-TW" or "id").</summary>
    public string? Get(string lang) => lang switch
    {
        "ja" => Japanese,
        "en" => English,
        "zh-TW" => Chinese,
        "id" => Indonesian,
        _ => null,
    };

    /// <summary>Sets the wording in <paramref name="lang"/>; blank clears it.</summary>
    public void Set(string lang, string? text)
    {
        var value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        switch (lang)
        {
            case "ja": Japanese = value ?? string.Empty; break;
            case "en": English = value; break;
            case "zh-TW": Chinese = value; break;
            case "id": Indonesian = value; break;
        }
    }

    public UserGlossaryEntry Clone()
    {
        var copy = (UserGlossaryEntry)MemberwiseClone();
        copy.Aliases = Aliases?.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        return copy;
    }
}
