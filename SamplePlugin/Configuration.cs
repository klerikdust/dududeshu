using Dalamud.Configuration;
using Dalamud.Game.Text;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SamplePlugin;

/// <summary>Where a translation can come from before Google, which is always the last resort.</summary>
public enum GlossarySource
{
    /// <summary>The player's own entries (user_glossary.json), made on the Review page.</summary>
    Personal,

    /// <summary>The checked glossary that ships with the plugin (Data/ffxiv_jp_glossary.json).</summary>
    Verified,

    /// <summary>Lines Japanese players said: the shipped ones and the player's own collection. /jp only.</summary>
    Collected,
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    private static readonly HashSet<string> AllowedSourceLanguages = new() { "en", "ja", "zh-TW", "id" };
    private static readonly HashSet<string> AllowedTargetLanguages = new() { "en", "ja", "zh-TW", "id" };

    public int Version { get; set; } = 5;

    public bool Enabled { get; set; } = true;
    public bool IgnoreOwnMessages { get; set; } = true;
    public bool ShowRomaji { get; set; } = true;
    public bool ShowPinyin { get; set; } = true;

    public bool ShowTransliteration { get; set; } = true;
    public bool TranslateEmoteMessages { get; set; } = true;

    // When true, translated echoes go to XivChatType.Echo (neutral colour).
    // When false (default), they go to the source channel so FFXIV tints the
    // line with the user's own per-channel chat colour.
    public bool UseEchoChannel { get; set; } = false;

    // When true, adds a "Translate" item to the right-click context menu of
    // the Party Finder Detail window. Reads the description directly from the
    // addon and prints the translation to Echo.
    public bool TranslatePartyFinderContextMenu { get; set; } = true;

    // The Verified source: the FFXIV glossary that ships with the plugin
    // (Data/ffxiv_jp_glossary.json). Japanese text goes through it before
    // translation, so raid callouts, PF shorthand and chat slang come out as the
    // words the community uses instead of Google's literal reading, and /jp looks
    // up its phrases. The name predates the other sources and is kept so saved
    // settings carry over.
    public bool UseFfxivGlossary { get; set; } = true;

    // The Personal source: the user's own entries (user_glossary.json). Used
    // wherever Verified is.
    public bool UsePersonalGlossary { get; set; } = true;

    // When true, short Japanese chat lines the plugin translates are recorded
    // locally (Services/GlossaryCollector.cs) so recurring ones can be reviewed
    // and added to the user's own glossary. Off by default: it stores other
    // players' messages, so it has to be the user's choice.
    public bool CollectGlossaryCandidates { get; set; } = false;

    // The Collected source: /jp copies a line Japanese players said that means
    // the same as the user's text (Services/NativeLineMatcher.cs). Not the same
    // as CollectGlossaryCandidates, which records new lines.
    public bool UseNativeLines { get; set; } = true;

    // The order /jp tries the sources in, and which of Personal and Verified wins
    // when both have an entry for the same Japanese. Google always comes last.
    // An array, not a list: the JSON reader replaces an array but appends a saved
    // list to the default one.
    public GlossarySource[] GlossaryPriority { get; set; } = DefaultGlossaryPriority();

    public string UiLanguage { get; set; } = "en";

    private string targetLanguage = "en";
    public string TargetLanguage
    {
        get => targetLanguage;
        set => targetLanguage = AllowedTargetLanguages.Contains(value) ? value : "en";
    }

    public HashSet<string> EnabledSourceLanguages { get; set; } = new()
    {
        "ja",
        "zh-TW",
        "en",
        "id",
    };

    public HashSet<XivChatType> EnabledChannels { get; set; } = new()
    {
        XivChatType.Say,
        XivChatType.Yell,
        XivChatType.Shout,
        XivChatType.Party,
        XivChatType.Alliance,
        XivChatType.FreeCompany,
        XivChatType.TellIncoming,
        XivChatType.CrossLinkShell1,
        XivChatType.CrossLinkShell2,
    };

    public static GlossarySource[] DefaultGlossaryPriority() =>
        [GlossarySource.Personal, GlossarySource.Verified, GlossarySource.Collected];

    /// <summary>
    /// <see cref="GlossaryPriority"/> as a full order: each source once, in the saved
    /// order, with anything a hand-edited file left out appended in the default order.
    /// </summary>
    public GlossarySource[] GlossaryOrder()
    {
        var order = (GlossaryPriority ?? []).Where(s => Enum.IsDefined(s)).Distinct().ToList();
        order.AddRange(DefaultGlossaryPriority().Where(s => !order.Contains(s)));
        return order.ToArray();
    }

    public bool Uses(GlossarySource source) => source switch
    {
        GlossarySource.Personal => UsePersonalGlossary,
        GlossarySource.Verified => UseFfxivGlossary,
        GlossarySource.Collected => UseNativeLines,
        _ => false,
    };

    /// <summary>Whether Japanese text goes through a glossary before translation (Verified, Personal or both).</summary>
    public bool UsesGlossary() => UseFfxivGlossary || UsePersonalGlossary;

    /// <summary>Whether a Personal entry beats a Verified one for the same Japanese.</summary>
    public bool PersonalBeforeVerified()
    {
        var order = GlossaryOrder();
        return Array.IndexOf(order, GlossarySource.Personal) < Array.IndexOf(order, GlossarySource.Verified);
    }

    public void Save()
    {
        EnabledSourceLanguages.RemoveWhere(l => !AllowedSourceLanguages.Contains(l));
        if (!AllowedTargetLanguages.Contains(targetLanguage))
            targetLanguage = "en";
        Plugin.PluginInterface.SavePluginConfig(this);
    }

    public bool Migrate()
    {
        var changed = false;

        if (Version < 2)
        {
            var legacy = ShowTransliteration;
            ShowRomaji = legacy;
            ShowPinyin = legacy;
            Version = 2;
            changed = true;
        }

        if (Version < 3)
        {
            EnabledSourceLanguages.Add("id");
            Version = 3;
            changed = true;
        }

        if (Version < 4)
        {
            TranslateEmoteMessages = true;
            Version = 4;
            changed = true;
        }

        // The glossary switch used to cover the user's own entries too.
        if (Version < 5)
        {
            UsePersonalGlossary = UseFfxivGlossary;
            Version = 5;
            changed = true;
        }

        return changed;
    }
}
