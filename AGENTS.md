# AGENTS.md

This file provides guidance to Codex (Codex.ai/code) when working with code in this repository.

## What this is

`dudu的書` is a Dalamud plugin for FFXIV that auto-translates chat in selected channels and offers `/jp`, `/zh`, `/en` slash commands that translate the user's input and copy it to the Windows clipboard for manual paste. The user-facing identity (`dudu的書`, internal name `dududeshu`) is set via `<AssemblyName>` in the csproj and `dududeshu.json`. **The C# project file is still named `SamplePlugin.csproj` and the namespace is `SamplePlugin` — these are inherited from the goatcorp template and do not need to be renamed.** Dalamud only cares about the assembly/manifest names.

## Build & run

The Dalamud SDK is on disk at `%AppData%\XIVLauncher\addon\Hooks\dev\` and is referenced by `Dalamud.NET.Sdk/15.0.0` in the csproj — the project will not build without it.

```bash
# Build (Debug). Produces SamplePlugin/bin/x64/Debug/dududeshu.dll
"C:/Program Files/dotnet/dotnet.exe" build SamplePlugin.sln -c Debug

# Release also produces a publish-ready zip via DalamudPackager:
#   SamplePlugin/bin/x64/Release/dududeshu/latest.zip
"C:/Program Files/dotnet/dotnet.exe" build SamplePlugin.sln -c Release
```

There are no unit tests and no lint step beyond the Roslyn warnings the build emits. Use `dotnet build` as the verification step after every change.

To load in-game: `/xlsettings → Experimental → Dev Plugin Locations → add SamplePlugin/bin/x64/Debug/dududeshu.dll`, then `/xlplugins → Dev Tools → Installed Dev Plugins → enable dudu的書`. After a rebuild, **disable then re-enable** in `/xlplugins` to force Dalamud to drop the old assembly — the plugin won't pick up the new DLL on its own.

In-game commands: `/ducfg` (or `/duconfig`, `/duduconfig`) opens the settings window. `/jp <text>`, `/zh <text>`, `/en <text>` translate and copy to clipboard.

## Release flow

Releases are tag-driven and the workflow at `.github/workflows/release.yml` does the rest:

```bash
# 1. Bump <Version> in SamplePlugin/SamplePlugin.csproj (use four segments)
# 2. Commit and push to master
# 3. Tag and push - tag MUST start with v and match csproj exactly
git tag v0.1.4.0
git push origin v0.1.4.0
```

The workflow builds Release, copies the SDK-produced `latest.zip` out as `dududeshu.zip`, bumps `AssemblyVersion` in `repo.json`, commits that bump back to `master`, and creates a GitHub release with the zip attached. End users have `https://raw.githubusercontent.com/klerikdust/dududeshu/master/repo.json` registered as a custom Dalamud repository and pick up updates automatically.

**Two foot-guns to know:**

- `repo.json` MUST be a JSON array (`[ { ... } ]`), not a bare object. PowerShell's `ConvertTo-Json` unwraps single-element arrays — the workflow's "Update repo.json" step has explicit array-rewrap logic to defend against this. If you edit `repo.json` by hand or change that step, verify the file still starts with `[`.
- The csproj `<Version>` and the git tag (minus the `v`) must match. They get baked into different files; if they drift, Dalamud logs a version-mismatch and skips the update.

## Architecture

Single C# project under `SamplePlugin/`. Three logical layers, each living in its own subfolder:

**`Plugin.cs`** is the orchestrator. It registers slash commands and the chat hook, owns the `WindowSystem`, holds a single `Translator` and `CancellationTokenSource`, and contains both the inbound chat-translation pipeline (`OnChatMessage`) and the outbound translate-and-copy pipeline (`OnTranslateAndCopy`). Both pipelines are async-on-a-`Task.Run`, marshal back to the framework thread for any `ChatGui.Print` call, and respect `cts.Token` so a plugin disable/reload cancels in-flight HTTP.

**`Services/`** is stateless utility code:

- `Translator.cs` calls Google's unofficial `translate.googleapis.com/translate_a/single` gtx endpoint. The response is the legacy array format (not `dj=1` JSON object) — `ParseGtxResponse` pulls translated text from segments where slot 0 is a string, and romanization from segments where slot 0 is null and a later slot is a string. There's an in-memory cache keyed by `sl|tl|wantTranslit|text`, capped at 512 entries (full clear when the cap hits).
- `LanguageDetector.cs` is a Unicode-codepoint-range detector. Hiragana/katakana → `ja`; CJK Han → `zh-TW` (we let Google's translator distinguish simplified internally); Hangul → `ko`; Latin → `en`. There is no Indonesian detection — Latin always returns `en`. This is a deliberate rollback (see "Planned: Indonesian support" below); do not re-add it without a proper detector.
- `Localization.cs` is a flat `Dictionary<locale, Dictionary<key, string>>` keyed by `en`/`id`/`zh-TW`. `ConfigWindow` and `Plugin` route every user-facing string through `Localization.Get(configuration.UiLanguage, "key")`. The window title remains `dudu的書` literally; the brand prefix `[dudu的書]` in chat messages is also intentionally untranslated.
- `Win32Clipboard.cs` is a P/Invoke clipboard writer. Used instead of WinForms / WPF clipboard APIs because Dalamud doesn't guarantee STA threading and we don't want a heavier dependency. Retries 5× with 20 ms sleeps if the OS clipboard is briefly held by another process — that's why clipboard work is done off the framework thread.

**`Windows/ConfigWindow.cs`** is the only ImGui surface. Header image (`dudu.png`) plus a flat list of checkboxes / combos. All labels go through `T(key)` which reads `configuration.UiLanguage`. Saves immediately on every interaction via `configuration.Save()`.

## Inbound chat pipeline (read this before touching `OnChatMessage`)

The flow has subtle ordering. Read top-to-bottom in `Plugin.cs`:

1. **Loop guard first.** `LooksLikeOurEcho` checks whether the sender or message starts with a `[XX]` language tag — that's how our own output looks once it bounces back through the chat hook (esp. if a user enables `XivChatType.Echo` in `EnabledChannels`). Without this, source-channel echoes would re-trigger.
2. Channel filter, then own-message filter (exact-match against `ObjectTable.LocalPlayer.Name.TextValue` — substring match is wrong because of partial-name overlaps).
3. `LanguageDetector.Detect`. If detected language isn't enabled or equals `TargetLanguage`, drop.
4. Decide which side wants romanization (`NeedsTransliteration`). Source side is preferred; only romanize the target side if the source isn't a CJK script and the target is.
5. Capture every closure variable explicitly. Do not reference `message`, `type`, `senderName` etc. directly inside the `Task.Run` lambda — by the time it runs, the chat hook has fired again with different values.
6. Translate, optionally call `Translator.RomanizeAsync` for target-side romanization, then `Framework.RunOnFrameworkThread(() => PrintTranslation(...))`.

`PrintTranslation` has two output shapes governed by `Configuration.UseEchoChannel`:
- **Echo (`true`)**: inline prefix `[XX] Sender: body` in the message text, print on `XivChatType.Echo`. Neutral grey.
- **Source channel (`false`, default)**: put `[XX] Sender` in the `XivChatEntry.Name` slot, body unchanged, print on `origin`. FFXIV's chat-log renderer applies the user's per-channel chat color and fills the sender slot, producing `[CWLS3]<[EN] Sender> body`. This is how `kelvin124124/ChatTranslated` does color matching — we don't generate `UIForeground` payloads or guess UIColor rows.

## Auto-send was removed deliberately

The `Services/ChatSender.cs` file used to call `RaptureShellModule.ExecuteCommandInner` to send translated text directly to the active channel. It was removed (commit history shows the deletion) so the binary no longer contains any code path that calls into the game's chat-send pipeline. Translated text only enters the FFXIV process via the user's keystrokes after pasting from the clipboard. **Do not reintroduce `ChatSender` or any equivalent without explicit user approval** — the user removed it specifically to minimize TOS-violation surface.

## Data files

`Data/dudu.png` is the in-app header image, copied to the build output via the `<Content Include>` block in the csproj. `icon.png` at the repo root is what `IconUrl` in the manifest points at — it's served raw from `master` and is what Dalamud shows as the plugin thumbnail in `/xlplugins`. The two files don't have to be the same image, but they currently are.
