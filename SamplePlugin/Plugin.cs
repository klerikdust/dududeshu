using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.IoC;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Glasswork.Dalamud;
using SamplePlugin.Services;
using SamplePlugin.Windows;
using SamplePlugin.Windows.Shell;

namespace SamplePlugin;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private static readonly string[] CommandNames = { "/ducfg", "/duconfig", "/duduconfig" };
    private const string SendJaCommand = "/jp";
    private const string SendZhCommand = "/zh";
    private const string SendEnCommand = "/en";

    public Configuration Configuration { get; }
    public WindowSystem WindowSystem { get; } = new("DuduBook");

    /// <summary>Glasswork's link to Dalamud: the Look, fonts and glass the app window draws with.</summary>
    public GlassworkHost GlassworkHost { get; }

    private readonly AppWindow appWindow;
    private readonly Translator translator;
    private readonly PartyFinderContextMenu partyFinderContextMenu;
    private readonly CancellationTokenSource cts = new();

    // The Verified source alone: what /jp's Verified step looks up.
    private readonly FfxivGlossary verifiedGlossary;
    // Verified with Personal on top, whatever the settings: the lines the collector
    // treats as known. Swapped whole when the user's entries change.
    private volatile FfxivGlossary knownGlossary;
    // What translations use: the sources the player turned on, the higher one
    // winning a line both have. Rebuilt on first use after the settings or the
    // user's entries change; readers on translation threads see one whole glossary.
    private volatile ActiveGlossary activeGlossary = new(null, FfxivGlossary.Empty);
    private int userGlossaryVersion;
    private volatile NativeLineCache nativeLines = new(-1, NativeLineMatcher.Empty);
    private volatile IReadOnlyList<NativeLineMatcher.Line>? shippedNativeLines;
    private volatile IReadOnlyList<GlossaryRow>? verifiedRows;
    private long userGlossaryCheckedAt;

    private static readonly TimeSpan UserGlossaryCheckInterval = TimeSpan.FromSeconds(2);

    /// <summary>The glossary in use, including edits made to user_glossary.json by hand.</summary>
    private FfxivGlossary Glossary
    {
        get
        {
            RefreshUserGlossary();
            var settings = new GlossarySettings(Configuration.UseFfxivGlossary, Configuration.UsePersonalGlossary,
                                                Configuration.PersonalBeforeVerified(), Volatile.Read(ref userGlossaryVersion));
            var current = activeGlossary;
            if (current.Settings == settings)
                return current.Glossary;

            var composed = ComposeGlossary(settings);
            activeGlossary = new ActiveGlossary(settings, composed);
            return composed;
        }
    }

    /// <summary>The number of entries in the shipped glossary, for the settings page.</summary>
    public int VerifiedGlossaryCount => verifiedGlossary.Count;

    /// <summary>The number of native lines that ship with the plugin, for the settings page.</summary>
    public int SharedNativeLineCount => ShippedNativeLines().Count;

    /// <summary>
    /// Changes when the player changes what the Dictionary page lists: their own entries
    /// (hand edits to user_glossary.json included) or the source order. The collection
    /// has its own <see cref="GlossaryCollector.Version"/>.
    /// </summary>
    public string DictionaryEditsKey()
    {
        RefreshUserGlossary();
        return $"{Volatile.Read(ref userGlossaryVersion)}|{string.Join(",", Configuration.GlossaryOrder())}";
    }

    /// <summary>
    /// Personal, Verified and Collected merged into one list for the Dictionary page, in
    /// the player's source order, whether or not a source is switched on for translating.
    /// Safe off the draw thread.
    /// </summary>
    public IReadOnlyList<DictionaryEntry> BuildDictionary() =>
        GlossaryDictionary.Build(Configuration.GlossaryOrder(), VerifiedRows(), UserGlossary.Snapshot(), NativeLines().Lines);

    // Read once: the shipped file doesn't change while the plugin runs.
    private IReadOnlyList<GlossaryRow> VerifiedRows()
    {
        if (verifiedRows != null)
            return verifiedRows;
        using var stream = FfxivGlossary.OpenEmbedded();
        return verifiedRows = FfxivGlossary.ReadRows(stream);
    }

    public Translator Translator => translator;
    public CancellationToken Token => cts.Token;
    public UserGlossary UserGlossary { get; }
    public GlossaryCollector Collector { get; }

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Configuration.Migrate())
            Configuration.Save();

        translator = new Translator();
        var configDirectory = PluginInterface.GetPluginConfigDirectory();
        UserGlossary = new UserGlossary(configDirectory);
        verifiedGlossary = LoadBuiltInGlossary();
        knownGlossary = LoadGlossary(UserGlossary);
        Collector = new GlossaryCollector(configDirectory, () => knownGlossary);
        GlassworkHost = new GlassworkHost(PluginInterface, Log);
        Theme.Apply(GlassworkHost);
        appWindow = new AppWindow(this);
        WindowSystem.AddWindow(appWindow);
        partyFinderContextMenu = new PartyFinderContextMenu(
            Configuration, translator, () => Glossary, ContextMenu, Framework, ChatGui, Log, cts.Token);

        for (var i = 0; i < CommandNames.Length; i++)
        {
            var name = CommandNames[i];
            CommandManager.AddHandler(name, new CommandInfo(OnCommand)
            {
                HelpMessage = i == 0 ? "Open dudu的書 settings." : string.Empty,
                ShowInHelp = i == 0,
            });
        }

        CommandManager.AddHandler(SendJaCommand, new CommandInfo(OnTranslateAndCopy)
        {
            HelpMessage = "Translate the rest of the line into Japanese and copy it to the clipboard.",
        });
        CommandManager.AddHandler(SendZhCommand, new CommandInfo(OnTranslateAndCopy)
        {
            HelpMessage = "Translate the rest of the line into Traditional Chinese and copy it to the clipboard.",
        });
        CommandManager.AddHandler(SendEnCommand, new CommandInfo(OnTranslateAndCopy)
        {
            HelpMessage = "Translate the rest of the line into English and copy it to the clipboard.",
        });

        PluginInterface.UiBuilder.Draw += OnDraw;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        ChatGui.ChatMessage += OnChatMessage;
    }

    public void Dispose()
    {
        ChatGui.ChatMessage -= OnChatMessage;
        // Unhook drawing before the host goes, so no glass callback outlives it.
        PluginInterface.UiBuilder.Draw -= OnDraw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;

        WindowSystem.RemoveAllWindows();
        appWindow.Dispose();
        GlassworkHost.Dispose();

        CommandManager.RemoveHandler(CommandNames[0]);
        for (var i = 1; i < CommandNames.Length; i++)
            CommandManager.RemoveHandler(CommandNames[i]);
        CommandManager.RemoveHandler(SendJaCommand);
        CommandManager.RemoveHandler(SendZhCommand);
        CommandManager.RemoveHandler(SendEnCommand);

        try { cts.Cancel(); } catch { /* ignore */ }
        cts.Dispose();
        partyFinderContextMenu.Dispose();
        Collector.Dispose();
        translator.Dispose();
    }

    public void ToggleConfigUi() => appWindow.TogglePage(AppWindow.Page.Settings);

    public void ToggleMainUi() => appWindow.Toggle();

    // Glasswork's widgets read the frame the host opens, so every window draws between its begin and end.
    private void OnDraw()
    {
        Theme.SyncTextScale(GlassworkHost, PluginInterface.UiBuilder.DefaultFontSpec.SizePx);
        GlassworkHost.BeginFrame();
        WindowSystem.Draw();
        GlassworkHost.EndFrame();
    }

    /// <summary>Rebuilds the glossary after the user's own entries changed.</summary>
    public void ReloadGlossary()
    {
        knownGlossary = LoadGlossary(UserGlossary);
        Interlocked.Increment(ref userGlossaryVersion);
        Collector.Prune();
    }

    // At most every couple of seconds: it costs a file stat.
    public void RefreshUserGlossary()
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref userGlossaryCheckedAt);
        if (now - last < UserGlossaryCheckInterval.TotalMilliseconds ||
            Interlocked.CompareExchange(ref userGlossaryCheckedAt, now, last) != last)
            return;

        if (UserGlossary.ReloadIfChanged())
        {
            Log.Information("[dudu的書] user_glossary.json changed on disk; reloaded");
            ReloadGlossary();
        }
    }

    private void OnCommand(string command, string args) => ToggleMainUi();

    private void OnTranslateAndCopy(string command, string args)
    {
        var text = (args ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text))
        {
            ChatGui.PrintError($"{T("clipboard.prefix")}{T("clipboard.usage")}{command} <message>");
            return;
        }

        var target = command switch
        {
            SendJaCommand => "ja",
            SendZhCommand => "zh-TW",
            SendEnCommand => "en",
            _ => "en",
        };

        // Defer source detection to Google. Our local codepoint detector returns
        // "en" for any Latin-script text, so /jp on Indonesian/Spanish/etc. would
        // be sent as sl=en and produce garbage. gtx accepts sl=auto and returns
        // the detected language in the response, which we surface in the echo.
        var useGlossary = Configuration.UsesGlossary();
        // /jp tries the sources the player turned on, in their order; Google is the last resort.
        var sources = IsJapanese(target)
            ? Configuration.GlossaryOrder().Where(Configuration.Uses).ToArray()
            : [];
        // /jp reads the game's job abbreviations as the jobs they name, as typed in
        // capitals only: "PLD, can you stop?" is looked up as "Paladin, can you stop?".
        var input = IsJapanese(target) ? verifiedGlossary.ExpandAbbreviations(text) : text;
        var ct = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                RefreshUserGlossary();
                if (input != text)
                    Log.Debug($"[dudu的書] {command} abbreviations: '{text}' → '{input}'");

                // Google's wording, asked for at most once: Collected compares
                // against it, and it is what's copied when every source misses.
                (string? Text, string Source)? google = null;
                async Task<(string? Text, string Source)> Google() =>
                    google ??= await TranslateForCopyAsync(input, target, useGlossary, ct).ConfigureAwait(false);

                string? translated = null;
                var detectedSource = string.Empty;
                GlossarySource? from = null;
                foreach (var source in sources)
                {
                    switch (source)
                    {
                        // Personal and Verified take exact lines only, used as they are.
                        case GlossarySource.Personal when UserGlossary.ToJapanese(input) is { } personal:
                            (translated, detectedSource) = personal;
                            break;
                        case GlossarySource.Verified when verifiedGlossary.ToJapanese(input) is { } verified:
                            (translated, detectedSource) = verified;
                            break;
                        // Collected swaps Google's wording for a line players said that means the same.
                        case GlossarySource.Collected:
                        {
                            var (wording, language) = await Google().ConfigureAwait(false);
                            if (!string.IsNullOrWhiteSpace(wording) && !IsJapanese(language) &&
                                await FindNativeLineAsync(input, language, wording, ct).ConfigureAwait(false) is { } line)
                            {
                                Log.Debug($"[dudu的書] {command}: native line said by {line.Players} player(s)");
                                translated = line.Japanese;
                                detectedSource = language;
                            }

                            break;
                        }
                    }

                    if (translated != null)
                    {
                        from = source;
                        break;
                    }
                }

                if (from is { } used)
                {
                    // A job on its own is someone being called: ナイトさん.
                    if (used != GlossarySource.Collected && verifiedGlossary.IsJob(translated!))
                        translated += "さん";
                    Log.Debug($"[dudu的書] {command} from {used}: '{translated}' (Google: '{google?.Text}')");
                }
                // No source knows the whole line: they answer for the parts they know, Google for the rest.
                else if (sources.Length > 0 && LanguageDetector.Detect(input) != "ja" &&
                         await TranslatePartsAsync(input, sources, useGlossary, ct).ConfigureAwait(false) is { } parts)
                    (translated, detectedSource) = parts;
                else
                    (translated, detectedSource) = await Google().ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(translated))
                {
                    await Framework.RunOnFrameworkThread(() =>
                        ChatGui.PrintError($"{T("clipboard.prefix")}{T("clipboard.translateFailed")}{text}"));
                    return;
                }

                // Clipboard work isn't framework-thread sensitive and may block
                // briefly waiting for the OS clipboard, so do it before we
                // marshal back to the framework thread for the chat echo. The
                // clipboard always gets the raw translation — pinyin/romaji is
                // appended to the echo preview only, never to what we copy.
                var copied = TryCopyToClipboard(translated);

                // Romanize the translated target text for the echo preview only.
                // /jp always gets romaji, so you can check how a line sounds before
                // you paste it; /zh's pinyin follows the Show pinyin toggle. dt=rm
                // romanizes the source, so this is a separate pass on the target text.
                var translit = string.Empty;
                if ((IsJapanese(target) || ShouldShowTransliterationFor(target)) &&
                    LanguageDetector.NeedsTransliteration(target))
                {
                    translit = await translator.RomanizeAsync(translated, target, ct)
                        .ConfigureAwait(false) ?? string.Empty;
                }

                await Framework.RunOnFrameworkThread(() =>
                {
                    if (!copied)
                    {
                        ChatGui.PrintError($"{T("clipboard.prefix")}{T("clipboard.copyFailed")}{translated}");
                        return;
                    }

                    var detectedTag = string.IsNullOrWhiteSpace(detectedSource)
                        ? string.Empty
                        : LanguageTag(detectedSource);
                    var direction = string.IsNullOrEmpty(detectedTag)
                        ? $"[{LanguageTag(target)}]"
                        : $"[{detectedTag}→{LanguageTag(target)}]";

                    // The prefix, the direction and the line: the first two stay in the Echo
                    // colour, so the translation and its reading, in brackets after it, stand out.
                    var line = string.IsNullOrWhiteSpace(translit) ? translated : $"{translated} ({translit})";
                    var preview = new SeStringBuilder()
                        .AddText($"{T("clipboard.prefix")}{direction} ")
                        .AddUiForeground(line, TranslationColor);

                    ChatGui.Print(new XivChatEntry { Type = XivChatType.Echo, Message = preview.Build() });
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log.Warning($"[dudu的書] {command} failed: {ex.Message}");
            }
        }, ct);
    }

    private string T(string key) => Localization.Get(Configuration.UiLanguage, key);

    // UIColor row for the translation in the /jp /zh /en echo (#FFFF66, a yellow).
    private const ushort TranslationColor = 25;

    private async Task<(string? Translated, string DetectedSource)> TranslateForCopyAsync(
        string text, string target, bool useGlossary, CancellationToken ct)
    {
        var result = await translator.TranslateAsync(
            text, "auto", target, false, ct).ConfigureAwait(false);

        var translated = result?.Translated;
        if (string.IsNullOrWhiteSpace(translated))
            return (null, string.Empty);

        var detectedSource = ResolveDetectedSource(
            text, result!.DetectedSource, out var sourceCorrected);

        var glossed = useGlossary && IsJapanese(detectedSource) && !IsJapanese(target)
            ? await Glossary.TranslateAsync(translator, text, target, ct).ConfigureAwait(false)
            : null;
        if (!string.IsNullOrWhiteSpace(glossed?.Translated))
            translated = glossed.Translated;
        else if (sourceCorrected)
        {
            var correctedResult = await translator.TranslateAsync(
                text, detectedSource, target, false, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(correctedResult?.Translated))
                translated = correctedResult.Translated;
        }

        return (translated, detectedSource);
    }

    /// <summary>
    /// /jp built from the parts of <paramref name="text"/> the sources know (in the
    /// player's order), with Google translating the rest; null when they know no part,
    /// or Google lost a stand-in, so the caller translates the plain line.
    /// </summary>
    private async Task<(string Translated, string DetectedSource)?> TranslatePartsAsync(
        string text, GlossarySource[] order, bool useGlossary, CancellationToken ct)
    {
        var references = order.Select(source => source switch
        {
            GlossarySource.Personal => new ReferenceSpans.Source("Personal", UserGlossary.Lookup, UserGlossary.LookupTerm),
            GlossarySource.Verified => new ReferenceSpans.Source("Verified", verifiedGlossary.Lookup, verifiedGlossary.LookupTerm),
            _ => new ReferenceSpans.Source("Collected", CollectedLine, null),
        }).ToList();

        var result = await ReferenceSpans.TranslateAsync(text, references, async part =>
        {
            var (translated, detected) = await TranslateForCopyAsync(part, "ja", useGlossary, ct).ConfigureAwait(false);
            return (translated, detected);
        }, verifiedGlossary.IsJob).ConfigureAwait(false);
        if (result == null)
            return null;

        Log.Debug($"[dudu的書] /jp from parts: {string.Join("; ", result.Matched)} → '{result.Japanese}'");
        return (result.Japanese, result.Lang);
    }

    /// <summary>A collected line whose checked English is exactly <paramref name="text"/>, as a whole-line reference.</summary>
    private ReferenceHit? CollectedLine(string text) =>
        NativeLines().FindExact(text) is { } line ? new ReferenceHit(line.Japanese, "en", false) : null;

    /// <summary>
    /// A collected native line that means what <paramref name="text"/> says, or null.
    /// The lines were read into English when collected, so the text is compared in
    /// English too: as typed when it is English, through Google otherwise.
    /// </summary>
    private async Task<NativeLineMatcher.Match?> FindNativeLineAsync(
        string text, string detectedSource, string googleJapanese, CancellationToken ct)
    {
        var matcher = NativeLines();
        if (matcher.Count == 0)
            return null;

        var english = text;
        if (!detectedSource.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            var source = string.IsNullOrWhiteSpace(detectedSource) ? "auto" : detectedSource;
            english = (await translator.TranslateAsync(text, source, "en", false, ct).ConfigureAwait(false))?.Translated;
            if (string.IsNullOrWhiteSpace(english))
                return null;
        }

        return matcher.Find(english, googleJapanese);
    }

    /// <summary>
    /// The matcher over the shipped lines and the user's own collection, rebuilt only
    /// after the collection changed. Shipped lines go first: their English was checked.
    /// </summary>
    private NativeLineMatcher NativeLines()
    {
        var version = Collector.Version;
        var cache = nativeLines;
        if (cache.Version == version)
            return cache.Matcher;

        var matcher = NativeLineMatcher.Build(
            ShippedNativeLines().Concat(NativeLineMatcher.FromCollected(Collector.Snapshot())));
        nativeLines = new NativeLineCache(version, matcher);
        return matcher;
    }

    private IReadOnlyList<NativeLineMatcher.Line> ShippedNativeLines()
    {
        if (shippedNativeLines != null)
            return shippedNativeLines;
        try
        {
            shippedNativeLines = NativeLineMatcher.LoadShipped();
        }
        catch (Exception ex)
        {
            Log.Warning($"[dudu的書] shipped native lines unavailable: {ex.Message}");
            shippedNativeLines = Array.Empty<NativeLineMatcher.Line>();
        }

        return shippedNativeLines;
    }

    private sealed record NativeLineCache(int Version, NativeLineMatcher Matcher);

    private static string ResolveDetectedSource(
        string text, string googleSource, out bool sourceCorrected)
    {
        var localSource = LanguageDetector.Detect(text);
        var normalizedGoogleSource = NormalizeSupportedSource(googleSource);
        sourceCorrected = IsJapaneseOrChinese(localSource) &&
                          (string.IsNullOrWhiteSpace(normalizedGoogleSource) ||
                           string.Equals(normalizedGoogleSource, "en", StringComparison.OrdinalIgnoreCase));

        return sourceCorrected ? localSource : normalizedGoogleSource;
    }

    private static string NormalizeSupportedSource(string lang)
    {
        if (string.IsNullOrWhiteSpace(lang))
            return string.Empty;

        return lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? "zh-TW"
            : lang;
    }

    private static bool IsJapaneseOrChinese(string lang) =>
        IsJapanese(lang) || lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    private static bool IsJapanese(string lang) =>
        string.Equals(lang, "ja", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The glossary made of the sources in <paramref name="settings"/>. Where Personal
    /// and Verified both have an entry for a line, the one ranked higher wins and takes
    /// any language it leaves blank from the other.
    /// </summary>
    private FfxivGlossary ComposeGlossary(GlossarySettings settings)
    {
        if (!settings.Personal || UserGlossary.Count == 0)
            return settings.Verified ? verifiedGlossary : FfxivGlossary.Empty;

        try
        {
            using var personal = UserGlossary.ToStream();
            if (!settings.Verified)
                return FfxivGlossary.Parse(personal);

            // Parse lays the second glossary over the first.
            using var verified = FfxivGlossary.OpenEmbedded();
            return settings.PersonalFirst ? FfxivGlossary.Parse(verified, personal) : FfxivGlossary.Parse(personal, verified);
        }
        catch (Exception ex)
        {
            // A bad user entry must not take the built-in glossary down with it.
            Log.Warning($"[dudu的書] your glossary entries could not be applied: {ex.Message}");
            return settings.Verified ? verifiedGlossary : FfxivGlossary.Empty;
        }
    }

    private readonly record struct GlossarySettings(bool Verified, bool Personal, bool PersonalFirst, int UserVersion);

    private sealed record ActiveGlossary(GlossarySettings? Settings, FfxivGlossary Glossary);

    private static FfxivGlossary LoadGlossary(UserGlossary userGlossary)
    {
        try
        {
            using var overrides = userGlossary.ToStream();
            var loaded = FfxivGlossary.LoadEmbedded(overrides);
            Log.Debug($"[dudu的書] FFXIV glossary loaded: {loaded.Count} entries ({userGlossary.Count} of yours)");
            return loaded;
        }
        catch (Exception ex) when (userGlossary.Count > 0)
        {
            // A bad user entry must not take the built-in glossary down with it.
            Log.Warning($"[dudu的書] your glossary entries could not be applied: {ex.Message}");
            return LoadBuiltInGlossary();
        }
        catch (Exception ex)
        {
            return GlossaryUnavailable(ex);
        }
    }

    private static FfxivGlossary LoadBuiltInGlossary()
    {
        try
        {
            return FfxivGlossary.LoadEmbedded();
        }
        catch (Exception ex)
        {
            return GlossaryUnavailable(ex);
        }
    }

    private static FfxivGlossary GlossaryUnavailable(Exception ex)
    {
        // A broken glossary only costs the jargon pass; translation itself
        // keeps working through the plain Google path.
        Log.Warning($"[dudu的書] FFXIV glossary unavailable: {ex.Message}");
        return FfxivGlossary.Empty;
    }

    private static bool SameText(string left, string right) =>
        string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

    private bool IsEnabledChatType(XivChatType type) =>
        IsEmoteChatType(type)
            ? Configuration.TranslateEmoteMessages
            : Configuration.EnabledChannels.Contains(type);

    private static bool IsEmoteChatType(XivChatType type) =>
        type is XivChatType.CustomEmote or XivChatType.StandardEmote;

    private bool ShouldShowTransliterationFor(string lang) =>
        ShouldShowTransliterationFor(lang, Configuration.ShowRomaji, Configuration.ShowPinyin);

    private static bool ShouldShowTransliterationFor(string lang, bool showRomaji, bool showPinyin)
    {
        if (string.IsNullOrWhiteSpace(lang))
            return false;

        if (string.Equals(lang, "ja", StringComparison.OrdinalIgnoreCase))
            return showRomaji;

        if (lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            return showPinyin;

        return false;
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        if (!Configuration.Enabled)
            return;

        var type = message.LogKind;
        var rawSender = message.Sender?.TextValue ?? string.Empty;
        var senderName = ExtractCleanSenderName(message.Sender);
        var text = ExtractPlainText(message.Message);

        if (string.IsNullOrWhiteSpace(text))
            return;

        // Defensive: don't recurse on our own translated output. Our echoes
        // either set Name to "[XX] Sender" or prefix the message body with
        // "[XX] ". Use the raw sender text — ExtractCleanSenderName strips
        // the leading '[' as if it were an FC-tag glyph, which would defeat
        // the check.
        if (LooksLikeOurEcho(rawSender, text))
            return;

        var preview = text.Length > 60 ? text[..60] + "…" : text;
        Log.Debug($"[dudu的書] in: type={type} sender='{senderName}' textLen={text.Length} '{preview}'");

        if (!IsEnabledChatType(type))
        {
            Log.Debug($"[dudu的書] skip: channel {type} not enabled");
            return;
        }

        if (Configuration.IgnoreOwnMessages && IsLocalPlayer(senderName))
        {
            Log.Debug($"[dudu的書] skip: own message from '{senderName}'");
            return;
        }

        var target = Configuration.TargetLanguage;
        var enabledSources = Configuration.EnabledSourceLanguages.ToArray();
        var showRomaji = Configuration.ShowRomaji;
        var showPinyin = Configuration.ShowPinyin;

        // Capture by value so the closure doesn't see further chat traffic.
        var capturedText = text;
        var capturedSender = senderName;
        var capturedType = type;
        var capturedTarget = target;
        var capturedPreview = preview;
        var capturedEnabledSources = enabledSources;
        var capturedShowRomaji = showRomaji;
        var capturedShowPinyin = showPinyin;
        var capturedUseGlossary = Configuration.UsesGlossary();
        // Decided here: ObjectTable may only be read on the framework thread.
        var capturedCollect = Configuration.CollectGlossaryCandidates && !IsLocalPlayer(senderName);
        var ct = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await translator.TranslateAsync(
                    capturedText, "auto", capturedTarget, false, ct).ConfigureAwait(false);
                if (result == null)
                {
                    Log.Debug($"[dudu的書] no result. target={capturedTarget} text={capturedText}");
                    return;
                }

                var sourceDetectionUnavailable = string.IsNullOrWhiteSpace(result.DetectedSource);
                var translationChanged = !SameText(capturedText, result.Translated);
                var detected = ResolveDetectedSource(
                    capturedText, result.DetectedSource, out var sourceCorrected);
                Log.Debug(
                    $"[dudu的書] detected={detected} googleDetected={result.DetectedSource} for '{capturedPreview}'");

                if (!capturedEnabledSources.Contains(detected))
                {
                    if (sourceDetectionUnavailable && translationChanged)
                    {
                        Log.Debug(
                            $"[dudu的書] continue: source detection unavailable, " +
                            $"but translation changed for '{capturedPreview}'");
                    }
                    else
                    {
                        Log.Debug(
                            $"[dudu的書] skip: source language '{detected}' not in enabled set " +
                            $"[{string.Join(",", capturedEnabledSources)}]");
                        return;
                    }
                }

                if (string.Equals(detected, capturedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    if (sourceDetectionUnavailable && translationChanged)
                    {
                        Log.Debug(
                            "[dudu的書] continue: source detection unavailable and fallback produced translation");
                    }
                    else
                    {
                        Log.Debug($"[dudu的書] skip: detected==target ({detected})");
                        return;
                    }
                }

                // Romanize whichever side is Japanese / Chinese, so the user always gets a
                // pronounceable form regardless of which direction we're translating.
                var wantSourceTranslit = ShouldShowTransliterationFor(
                                             detected, capturedShowRomaji, capturedShowPinyin) &&
                                         LanguageDetector.NeedsTransliteration(detected);
                var wantTargetTranslit = ShouldShowTransliterationFor(
                                             capturedTarget, capturedShowRomaji, capturedShowPinyin) &&
                                         !wantSourceTranslit &&
                                         LanguageDetector.NeedsTransliteration(capturedTarget);

                var glossed = capturedUseGlossary && IsJapanese(detected)
                    ? await Glossary.TranslateAsync(translator, capturedText, capturedTarget, ct).ConfigureAwait(false)
                    : null;

                if (!string.IsNullOrWhiteSpace(glossed?.Translated))
                {
                    // The glossary may have rewritten the Japanese before it was
                    // translated, so romaji has to come from the original text.
                    var romaji = wantSourceTranslit
                        ? await translator.RomanizeAsync(capturedText, detected, ct).ConfigureAwait(false)
                        : null;
                    result = glossed with { Transliteration = romaji ?? string.Empty };
                }
                else if (sourceCorrected || wantSourceTranslit)
                {
                    var correctedResult = await translator.TranslateAsync(
                        capturedText, detected, capturedTarget, wantSourceTranslit, ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(correctedResult?.Translated))
                        result = correctedResult;
                }

                var translit = result.Transliteration;
                if (wantTargetTranslit && !string.IsNullOrWhiteSpace(result.Translated))
                {
                    translit = await translator.RomanizeAsync(
                        result.Translated, capturedTarget, ct).ConfigureAwait(false) ?? string.Empty;
                }

                Log.Debug(
                    $"[dudu的書] detected={detected} target={capturedTarget} " +
                    $"trans='{result.Translated}' translit='{translit}'");

                if (capturedCollect && IsJapanese(detected))
                    Collector.Record(capturedText, capturedSender, result.Translated, capturedTarget);

                var finalResult = new TranslationResult(result.Translated, translit ?? string.Empty, detected);
                var showTranslit = !string.IsNullOrWhiteSpace(translit);

                await Framework.RunOnFrameworkThread(() =>
                    PrintTranslation(capturedType, capturedSender, finalResult, showTranslit, capturedTarget));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log.Debug($"[dudu的書] Translator pipeline error: {ex.Message}");
            }
        }, ct);
    }

    private void PrintTranslation(
        XivChatType origin, string senderName, TranslationResult result, bool wantTranslit, string targetLang)
    {
        var body = result.Translated;
        if (wantTranslit && !string.IsNullOrWhiteSpace(result.Transliteration))
            body = $"{body} ({result.Transliteration})";
        if (string.IsNullOrWhiteSpace(body))
            return;

        var langTag = LanguageTag(targetLang);

        if (Configuration.UseEchoChannel)
        {
            // Echo channel has no built-in sender slot, so we inline the
            // language tag and sender name into the message itself:
            //     "[EN] Napu D'catto: 測試 (Cèshì)"
            var prefix = string.IsNullOrEmpty(senderName)
                ? $"[{langTag}] "
                : $"[{langTag}] {senderName}: ";
            var line = new SeStringBuilder()
                .AddText(prefix)
                .AddText(body)
                .Build();

            ChatGui.Print(new XivChatEntry
            {
                Type = XivChatType.Echo,
                Message = line,
            });
            return;
        }

        // Source-channel path: FFXIV draws the channel marker ([CWLS3], etc.)
        // and fills the sender slot from Name. Tucking the language tag into
        // the sender slot gives "[CWLS3]<[EN] Napu D'catto> body" while
        // letting FFXIV's per-channel chat colour apply.
        var displayName = string.IsNullOrEmpty(senderName)
            ? $"[{langTag}]"
            : $"[{langTag}] {senderName}";

        var fullMessage = new SeStringBuilder()
            .AddText(body)
            .Build();

        ChatGui.Print(new XivChatEntry
        {
            Type = origin,
            Name = displayName,
            Message = fullMessage,
        });
    }

    private static string LanguageTag(string lang) => lang switch
    {
        "ja"    => "JP",
        "zh-TW" => "ZH",
        "zh-CN" => "ZH",
        "en"    => "EN",
        "id"    => "ID",
        "ko"    => "KO",
        _       => lang.ToUpperInvariant(),
    };

    private static string ExtractCleanSenderName(SeString? sender)
    {
        if (sender == null) return string.Empty;

        // Cross-world chat embeds a world-name suffix and a special glyph in
        // the SeString; the PlayerPayload carries just the bare character
        // name, which is what we want as the prefix.
        var playerPayload = sender.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        if (playerPayload != null && !string.IsNullOrEmpty(playerPayload.PlayerName))
            return playerPayload.PlayerName;

        // Fallback: strip any leading non-letter glyph (e.g. the FC tag arrow,
        // party-marker icons) and any " @ World" suffix from the plain text.
        var raw = sender.TextValue?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(raw)) return string.Empty;

        var atIndex = raw.IndexOf('@');
        if (atIndex > 0) raw = raw[..atIndex].TrimEnd();

        // Drop a leading run of non-letter characters (icons, glyphs).
        var i = 0;
        while (i < raw.Length && !char.IsLetter(raw[i])) i++;
        return i > 0 ? raw[i..] : raw;
    }

    private static string ExtractPlainText(SeString message)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var payload in message.Payloads)
        {
            switch (payload)
            {
                case TextPayload text:
                    sb.Append(text.Text);
                    break;
                case AutoTranslatePayload auto:
                    sb.Append(auto.Text);
                    break;
            }
        }
        return sb.ToString().Trim();
    }

    private static bool TryCopyToClipboard(string text)
    {
        try
        {
            return Win32Clipboard.SetText(text);
        }
        catch (Exception ex)
        {
            Log.Warning($"[dudu的書] clipboard copy failed: {ex.Message}");
            return false;
        }
    }

    private static bool LooksLikeOurEcho(string senderName, string text)
    {
        // Our Echo-channel output prefixes the body with "[XX] Sender: ...", and
        // /jp /zh /en print "[EN→JP][Personal] line"; errors start with "[dudu的書]".
        if (StartsWithLangTag(text) || text.StartsWith("[dudu的書]", StringComparison.Ordinal)) return true;

        // Our source-channel output puts "[XX] Sender" into the Name slot,
        // so the sanitised sender we extracted will start with "[XX]".
        if (StartsWithLangTag(senderName)) return true;

        return false;
    }

    /// <summary>Whether <paramref name="s"/> opens with one of our tags: a language code ([EN]) or a direction ([EN→JP]), always uppercase Latin, so a player's [笑] or [raid] still gets translated.</summary>
    private static bool StartsWithLangTag(string s)
    {
        if (string.IsNullOrEmpty(s) || s[0] != '[') return false;
        var close = s.IndexOf(']');
        if (close < 2 || close > 10) return false;
        var inner = s.AsSpan(1, close - 1);
        var arrow = inner.IndexOf('→');
        return arrow < 0 ? IsLangCode(inner) : IsLangCode(inner[..arrow]) && IsLangCode(inner[(arrow + 1)..]);
    }

    private static bool IsLangCode(ReadOnlySpan<char> code)
    {
        if (code.Length is < 1 or > 4) return false;
        foreach (var c in code)
            if (!char.IsAsciiLetterUpper(c)) return false;
        return true;
    }

    private static bool IsLocalPlayer(string senderName)
    {
        var local = ObjectTable.LocalPlayer;
        if (local == null) return false;
        var localName = local.Name.TextValue;
        if (string.IsNullOrEmpty(localName) || string.IsNullOrEmpty(senderName))
            return false;
        // Exact-match (case-insensitive) so a partial-name overlap with another
        // player doesn't cause us to ignore their messages.
        return string.Equals(senderName, localName, StringComparison.OrdinalIgnoreCase);
    }
}
