using System;

namespace SamplePlugin.Services;

/// <summary>What became of a change made on the Dictionary page.</summary>
public enum EditOutcome
{
    /// <summary>The wording is what it already was; nothing was saved.</summary>
    Unchanged,

    /// <summary>Saved to the Personal glossary.</summary>
    Saved,

    /// <summary>An existing Personal entry took the new wordings.</summary>
    Updated,

    /// <summary>The Personal entry was set back to the Verified wording, so it was removed.</summary>
    Reverted,

    /// <summary>Not saved: an entry needs at least two languages.</summary>
    NeedTwo,

    /// <summary>Not saved: a Verified or Collected wording can be replaced, not removed.</summary>
    Keep,

    /// <summary>Not saved: another Personal entry already has that Japanese.</summary>
    Taken,
}

/// <summary>
/// How a change on the Dictionary page lands in the Personal glossary. Every wording on
/// the page can be changed in place: the change goes into the player's own entry for that
/// Japanese, created when there is none. A Personal entry over a Verified one holds only
/// what differs from it (the rest is inherited when the glossary loads), so later fixes to
/// the Verified wording still reach the languages the player didn't touch. Over a
/// Collected line it holds every wording shown, since nothing is inherited from there.
/// The caller reloads the glossary after anything is saved.
/// </summary>
public static class DictionaryEdits
{
    private static readonly string[] Renderings = ["en", "zh-TW", "id"];

    /// <summary>
    /// Sets <paramref name="lang"/> of <paramref name="entry"/> to <paramref name="typed"/>
    /// (blank clears it). Japanese changes only on an entry that is the player's alone;
    /// on the others it is what links the entry to Verified and Collected.
    /// </summary>
    public static EditOutcome Edit(UserGlossary store, DictionaryEntry entry, string lang, string? typed)
    {
        var text = Clean(typed);
        if (string.Equals(text, Clean(entry.TextOf(lang)), StringComparison.Ordinal))
            return EditOutcome.Unchanged;

        var mine = store.Find(entry.Key);
        if (lang == "ja")
        {
            if (mine == null || !entry.IsPersonalOnly)
                return EditOutcome.Keep;
            mine.Set("ja", text);
            if (!mine.IsUsable)
                return EditOutcome.NeedTwo;
            if (mine.Identity != entry.Key && store.Find(mine.Identity) != null)
                return EditOutcome.Taken;
            store.Replace(entry.Key, mine);
            return EditOutcome.Saved;
        }

        var verified = entry.Verified;
        if (mine == null)
        {
            // Nothing of the player's to clear; the shared wording stays.
            if (text == null)
                return EditOutcome.Keep;
            mine = new UserGlossaryEntry
            {
                Japanese = entry.Japanese,
                Mode = (verified?.IsPhrase ?? true) ? "phrase" : null,
            };
            if (verified == null)
            {
                foreach (var other in Renderings)
                    mine.Set(other, entry.TextOf(other));
            }
        }

        // The Verified wording typed back in is the Verified wording, not the player's.
        mine.Set(lang, verified != null && text == Clean(verified.TextOf(lang)) ? null : text);
        if (Filled(mine, verified) < 2)
            return EditOutcome.NeedTwo;
        if (verified != null && !mine.HasOwnWording)
        {
            store.RemoveIdentity(entry.Key);
            return EditOutcome.Reverted;
        }

        store.Replace(entry.Key, mine);
        return EditOutcome.Saved;
    }

    /// <summary>
    /// A new Personal entry from the New entry form; at least two of the four languages.
    /// When the player already has an entry for that Japanese, the languages filled in here
    /// replace its wordings and the rest stay.
    /// </summary>
    public static EditOutcome Create(UserGlossary store, string? japanese, string? english, string? indonesian,
                                     string? chinese, bool phrase)
    {
        var entry = new UserGlossaryEntry { Mode = phrase ? "phrase" : null };
        entry.Set("ja", japanese);
        entry.Set("en", english);
        entry.Set("id", indonesian);
        entry.Set("zh-TW", chinese);
        if (!entry.IsUsable)
            return EditOutcome.NeedTwo;

        var existing = store.Find(entry.Identity);
        if (existing != null)
        {
            foreach (var lang in Renderings)
            {
                if (entry.Get(lang) == null)
                    entry.Set(lang, existing.Get(lang));
            }
            entry.Aliases = existing.Aliases;
        }

        store.Upsert(entry);
        return existing != null ? EditOutcome.Updated : EditOutcome.Saved;
    }

    // The languages the entry ends up with once its Verified entry fills what it leaves blank.
    private static int Filled(UserGlossaryEntry mine, GlossaryRow? verified)
    {
        var count = string.IsNullOrWhiteSpace(mine.Japanese) ? 0 : 1;
        foreach (var lang in Renderings)
        {
            if (Clean(mine.Get(lang) ?? verified?.TextOf(lang)) != null)
                count++;
        }
        return count;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
