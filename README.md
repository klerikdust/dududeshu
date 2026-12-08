# dudu的書

Smart player-messages translation tool for FF14, built on top of the Dalamud API.

dudu的書 listens to the chat channels you choose and echoes a translation back in your target language. Japanese lines can show romaji and Chinese lines can show pinyin in parentheses (separate toggles). Two extra slash commands, `/jp` and `/zh`, translate the rest of the line into Japanese or Traditional Chinese and send it on your active channel.

> Released under the [AGPL-3.0-or-later](LICENSE.md). This is a Dalamud plugin and runs as a third-party addon to FFXIV; use at your own discretion.

---

## Features

- Auto-translates incoming chat in your enabled channels and echoes the result back in chat.
- Optional romaji for Japanese and pinyin for Chinese (separate toggles), shown in parentheses next to the translation. Works whether the source is JP/ZH **or** the target is JP/ZH.
- `/jp <text>` -> translates the text into Japanese and sends it on your active channel.
- `/zh <text>` -> translates into Traditional Chinese and sends it on your active channel.
- Auto-send toggle: instead of sending, the plugin can copy the translation to your clipboard and preview it in chat so you can paste it yourself with `Ctrl+V`.
- FFXIV Japanese glossary: when the text being translated is Japanese, raid callouts, Party Finder shorthand and JP chat slang (頭割り, 消化, 野良, クリ目, おつ, 草…) come out as the terms players use in your target language (English, Chinese or Indonesian) instead of Google's literal reading ("head split", "digestion", "stray"). Built from [`Data/ffxiv_jp_en_dataset.json`](Data/ffxiv_jp_en_dataset.json), toggleable in the settings.
- Glossary collector (opt-in): Japanese chat lines players keep using are collected on your PC so you can review them and add your own glossary entries.
- Source-language filter (English / Japanese / Traditional Chinese).
- One app window (`/ducfg`, `/duconfig`, or `/duduconfig`) with its own title bar and a side rail of three pages (Settings, Review, Dictionary). It folds down to just the title bar, and it wears one flat, greyscale look. Built with [Glasswork](https://github.com/XeldarAlz/FFXIV-Glasswork).

---

## Commands

| Command | What it does |
|---|---|
| `/ducfg`, `/duconfig`, `/duduconfig` | Open or close the dudu的書 window. |
| `/jp <message>` | Translate `<message>` into Japanese and send it on the currently active chat channel. |
| `/zh <message>` | Translate `<message>` into Traditional Chinese and send it on the currently active chat channel. |

You can prefix the message with another channel command if you want to override your active channel. For example: `/jp /p let's pull` translates "let's pull" into japanese and sends it to party.

---

## Installation

dudu的書 is **not on the official Dalamud repository**. To install it you add this repo's manifest URL as a custom Dalamud plugin source. This is sometimes called a "third-party repo" or "experimental repo" in Dalamud.

### Step 1 : Make sure Dalamud is up and running

1. Install [XIVLauncher](https://goatcorp.github.io/) and use it to launch FFXIV at least once with Dalamud enabled.
2. Once you're in the game, type `/xlsettings` in chat to confirm Dalamud is alive.

### Step 2 : Add the dudu的書 custom repository

1. In game, type `/xlsettings`.
2. Go to the **Experimental** tab.
3. Scroll down to **Custom Plugin Repositories**.
4. Paste the manifest URL into the empty text box and click the **+** button:
   ```
   https://raw.githubusercontent.com/klerikdust/dududeshu/master/repo.json
   ```
5. Tick the **Enabled** checkbox next to the new row.
6. Click **Save and Close** at the bottom of the settings window.

### Step 3 : install the plugin

1. Type `/xlplugins` in chat.
2. Go to the **All Plugins** tab and search for `dudu的書` (or just `dudu` should pop up).
3. Click **Install**.
4. After it installs, click it in the list and hit **Open Configuration** or type `/ducfg` in chat to set your channels and target language.

### Updating

Dalamud will check the custom repo automatically on launch. To force a refresh, open `/xlplugins`, hit the refresh icon at the top, and any newer version will install on next game start.

### Uninstalling

`/xlplugins` -> **Installed Plugins** -> find `dudu的書` -> **Uninstall**. To stop pulling updates entirely, remove the custom repo URL from `/xlsettings → Experimental`.

---

## Configuration

Everything is on one **Settings** page (`/ducfg`), in three groups, with an icon on every row. The buttons under the title jump to a group. The on/off switch for incoming-chat translation is in the title bar.

**Languages**
- **UI language** : the language of this window (English, Bahasa Indonesia, 繁體中文), shown with its flag.
- **Translate into** : your target language (English, Japanese, Traditional Chinese, Indonesian), shown with its flag.
- **Translate messages written in** : one switch per language, with its flag. Lines already in your target language are skipped.
- **Pronunciation** : **Show romaji** and **Show pinyin** append the reading to Japanese and Chinese translations.

**Chat**
- **Ignore my own messages** : skip messages you sent yourself.
- **Translate emote messages**, **Print translations on the Echo channel**, **Add 'Translate' to the Party Finder right-click menu**.
- **Channels** : which chat channels are translated, as checkboxes grouped into main channels, cross-world linkshells and linkshells, with **All** / **None**.

**Glossary**
- **Sources** : where translations come from besides Google, each with its own switch (all on by default):
  - **Verified** : the FFXIV glossary that ships with the plugin, checked by hand. Japanese messages, Party Finder descriptions and `/en` `/zh` input go through it before translation, so jargon comes out as the words players use (頭割り → stack / 分攤 / berkumpul). `/jp` copies the Japanese of its common lines and terms when you type one exactly (`/jp Good night!` → おやすみなさい, `/jp Seal Rock` → シルロ, `/jp stack` → 頭割り).
  - **Collected** : lines Japanese players really said, for `/jp` only. When what you type means the same as one of them ("good evening" → こんばんはー), `/jp` copies that line instead of Google's wording. About 80 common lines ship with the plugin; the ones you collect are added to them.
  - **Personal** : your own entries, written or approved on the Review or Dictionary page and saved in `user_glossary.json`. Used like Verified.
- **Reference priority** : the order the sources are tried in, by default Personal, then Verified, then Collected. Google Translate is always last. When Personal and Verified both have a line, the higher one's wording is used.
- **Collect Japanese lines to improve the glossary** : off by default. When on, short Japanese chat lines that get translated are saved locally (`glossary_candidates.json` in the plugin config folder; player names are not stored, nothing is uploaded). The **Review** page lists them under **Collected**: write how one should read in English / Chinese / Indonesian and add it to **Personal**. Your Personal entries are saved in `user_glossary.json` in the same folder, in the Verified glossary's format, so they can be shared and shipped to everyone.

Two pages sit next to Settings in the rail:

- **Dictionary** : every line from Verified, Personal and Collected as small cards, for looking up how to say something without typing a command. Each card shows the Japanese and its English, Indonesian and Traditional Chinese wording, with the sources as tags and, for Verified lines, the romaji of the Japanese. Copy a wording with its button or select it by hand. A filter next to the search box shows one source at a time, and the search forgives typos and finds a line by any of its wordings. Click a wording to change it, or a blank one ("Add Indonesian") to fill it in: it's saved to Personal when you click away. **New entry** at the top adds your own line from any two of Japanese, English, Indonesian and Traditional Chinese (with Japanese, `/jp` and chat translation can use it too).
- **Review** : the lines you collected and your Personal entries, with an editor for each.

How the glossary is used:

- **Parts of a line** : when no source knows your whole `/jp` line, the parts they do know are used and Google translates the rest: `/jp Paladin, can you stop?` → ナイトさん、やめてもらえますか？, `/jp Thanks for the party, see you!` → PTをありがとう、またね！.
- **Blanks in an entry** : write `{role}` or `{lap}` in an entry and one entry covers every value. With `is {role} available?` = `{role}空いてますか？`, `/jp is D3 available?` → D3空いてますか？, and an incoming `H1空いてますか` reads "is H1 available?". `{role}` takes MT, ST, H1, H2 and D1–D4; any other name takes a number (`{lap}周` = `{lap} times`). Nothing else fills a blank, so other lines are left to Google.

---

## Notes and limitations

- **Translation backend.** Translations come from Google's public `translate.googleapis.com/translate_a/single` endpoint. It works without an API key but is unofficial; if it ever rate-limits or changes shape, swap `SamplePlugin/Services/Translator.cs` for DeepL, Azure, or self-hosted LibreTranslate.
- **Game ToS.** Square Enix officially prohibits all third-party tools; running Dalamud already accepts that risk. dudu的書 does not send anything to the FFXIV server that the game wouldn't normally produce, `/jp` and `/zh` go through the same `RaptureShellModule.ExecuteCommandInner` path as anything you type into the chat box yourself.

---

## License

Source: [AGPL-3.0-or-later](LICENSE.md). Use, modify, and redistribute under those terms.
