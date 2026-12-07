"""Share collected native lines with every user, for /jp.

With "Collect glossary candidates" on, the plugin keeps short Japanese lines
from chat in glossary_candidates.json, each with Google's English reading.
/jp's NativeLineMatcher offers one of them instead of Google's wording when it
means what the user typed. This script copies the shareable ones into
Data/ffxiv_native_lines.json, which is embedded in the plugin, so /jp can use
them for players who never collected anything.

The collection is other players' chat, and the repo is public, so only lines
that at least --min-players different players said (default 2) are shared:
stock phrases (こんばんはー, お疲れ様でしたー), never one person's message.
Only the line, Google's English and the number of players are written: no
sender hashes, counts or dates. On top of the filters the matcher applies when
it loads the lines (emotes, -san names, <se.N> tags, mostly kaomoji or
English), it drops raid-macro lines (■ ◎ 【】), Name@World and lines naming
someone (カタカナ + さん/くん/ちゃん/様), and anything dismissed in the
review window.

Google's English is often wrong for chat (ひぇ -> "Hey", りょうかいです ->
"This is Ryoukai!"), and /jp matches on it, so check new lines and fix their
"en" by hand in the file; lines with no usable meaning go in its "skip" list.
Both survive the next export: lines already in the file keep their English
and only take the larger player count, skipped lines are never added again,
and lines pruned from the collection since (because the glossary now covers
them) stay shared. --replace drops lines that are no longer in the collection.

Usage (from the repo root):
  python tools/export_native_lines.py                # read the plugin's own collection
  python tools/export_native_lines.py candidates.json
  python tools/export_native_lines.py --dry-run      # show what would change, write nothing

Review the printed lines (and `git diff Data/`) before committing.
"""

import argparse
import json
import os
import re
import sys
import unicodedata
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
OUTPUT = REPO / "Data" / "ffxiv_native_lines.json"
COLLECTION = Path(os.environ.get("APPDATA", "")) / "XIVLauncher" / "pluginConfigs" / "dududeshu" / "glossary_candidates.json"

ABOUT = ("Short Japanese lines several different players said in FFXIV chat, each with Google's English "
         "reading and how many players said it. /jp offers one instead of Google's wording when it means "
         "what the user typed (NativeLineMatcher). No names, sender data or dates. Update with "
         "tools/export_native_lines.py, which keeps hand-fixed English and never re-adds a line in 'skip'.")

# NativeLineMatcher's build-time filters, kept in step with the C#.
SOUND_TAG = re.compile(r"<se\.\d+>")
TRAILING_NOISE = re.compile(r"(?:[\s;；^＾*＊]|(?<![A-Za-z])[wｗ])+$")
HONORIFIC = re.compile(r"-(san|kun|chan|sama|tan)\b", re.IGNORECASE)
EMOTE = re.compile(r"^[がはをにのとも][\sA-Za-z]")
CONTRACTION = re.compile(r"'(re|ll|ve|m|d|s)\b")
WORD = re.compile(r"[a-z0-9]+")
MAX_NOISE = 0.3
# Sharing only: macro markers, a character's Name@World, a name with an honorific.
MACRO = re.compile(r"[■□◆◇●○◎【】<>＜＞]")
NAMED = re.compile(r"@|[A-Za-zァ-ヺー]+\s*(さん|くん|ちゃん|様|さま|氏)")


def tidy(japanese: str) -> str:
    return TRAILING_NOISE.sub("", SOUND_TAG.sub("", japanese).strip()).strip()


def is_kana_or_kanji(c: str) -> bool:
    return "぀" <= c <= "ヿ" or "一" <= c <= "鿿"


def noise(japanese: str) -> float:
    kept = sum(1 for c in japanese if is_kana_or_kanji(c) or c in "ー〜~!?！？、。…")
    return 1 - kept / max(1, len(japanese))


def words(english: str) -> list[str]:
    text = unicodedata.normalize("NFKC", SOUND_TAG.sub("", english)).lower().replace("’", "'").replace("n't", " not")
    return WORD.findall(CONTRACTION.sub(r" \1", text))


def shareable(line: dict, min_players: int, dismissed: set[str]) -> tuple[str, str, int] | None:
    if str(line.get("translationLang", "")).lower() != "en":
        return None
    raw = str(line.get("ja", ""))
    japanese = tidy(raw)
    english = SOUND_TAG.sub("", str(line.get("translation", ""))).strip()
    players = len(line.get("senders") or [])
    if (players < min_players or raw.strip() in dismissed or japanese in dismissed or len(japanese) < 2
            or not any(map(is_kana_or_kanji, japanese)) or EMOTE.search(japanese) or HONORIFIC.search(english)
            or MACRO.search(raw) or NAMED.search(japanese) or noise(japanese) > MAX_NOISE or not words(english)):
        return None
    return japanese, english, players


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("collection", nargs="?", type=Path, default=COLLECTION,
                        help="glossary_candidates.json; default: the plugin's own")
    parser.add_argument("--output", type=Path, default=OUTPUT, help="file to write")
    parser.add_argument("--min-players", type=int, default=2,
                        help="share a line only when this many different players said it (default 2)")
    parser.add_argument("--replace", action="store_true", help="drop shared lines no longer in the collection")
    parser.add_argument("--dry-run", action="store_true", help="print the changes without writing")
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    if args.min_players < 2:
        print("Note: --min-players below 2 shares lines only one player said, i.e. their own messages.")

    collection = json.loads(args.collection.read_text(encoding="utf-8-sig"))
    dismissed = {tidy(str(d)) for d in collection.get("dismissed") or []} | {str(d).strip() for d in collection.get("dismissed") or []}

    previous = json.loads(args.output.read_text(encoding="utf-8-sig")) if args.output.exists() else {}
    skip = [s.strip() for s in previous.get("skip") or [] if isinstance(s, str) and s.strip()]
    blocked = dismissed | {tidy(s) for s in skip}
    old = {l["ja"]: l for l in previous.get("lines") or [] if isinstance(l, dict) and l.get("ja")}

    collected: dict[str, tuple[str, int]] = {}
    for line in collection.get("lines") or []:
        found = shareable(line, args.min_players, dismissed)
        if not found or found[0] in blocked:
            continue
        japanese, english, players = found
        # Variants that tidy to the same line (ごめんなさい / ごめんなさい;;) keep the most-said one.
        if japanese not in collected or players > collected[japanese][1]:
            collected[japanese] = (english, players)

    shared = {} if args.replace else {key: line for key, line in old.items() if key not in blocked}
    for japanese, (english, players) in collected.items():
        if japanese in old:
            shared[japanese] = {**old[japanese], "players": max(players, int(old[japanese].get("players") or 0))}
        else:
            shared[japanese] = {"ja": japanese, "en": english, "players": players}

    lines = sorted(shared.values(), key=lambda l: (-l["players"], l["ja"]))
    added = [l for l in lines if l["ja"] not in old]
    changed = [l for l in lines if l["ja"] in old and l != old[l["ja"]]]
    removed = [l for key, l in old.items() if key not in shared]
    for label, group in (("+", added), ("~", changed), ("-", removed)):
        for l in group:
            print(f"  {label} {l['players']:>2}  {l['ja']}  |  {l['en']}")
    print(f"\n{len(lines)} lines: {len(added)} added, {len(changed)} updated, {len(removed)} removed.")

    if args.dry_run:
        print("Dry run: nothing written.")
        return
    text = json.dumps({"about": ABOUT, "skip": skip, "lines": lines}, ensure_ascii=False, indent=1) + "\n"
    args.output.write_bytes(text.encode("utf-8"))
    print(f"Wrote {args.output.relative_to(REPO) if args.output.is_relative_to(REPO) else args.output}. "
          "Review with `git diff Data/`, then commit and release.")


if __name__ == "__main__":
    main()
