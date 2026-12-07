"""Give every Verified glossary entry the romaji of its Japanese.

The Dictionary page shows an entry's romaji after its Japanese, so a player who
can't read kana or kanji can still say the line. It is stored in the shipped
glossary as `"romaji"`, right after `"ja"`, so the plugin never has to ask for it.

The romaji comes from Google's romanisation of the Japanese (the gtx endpoint
the plugin uses for /jp, `dt=rm`): Hepburn, long vowels with macrons (arigatō,
rīpā), lower-cased except for Latin text the Japanese already holds (LB, PT).
Google reads FF14 jargon like any other text, so it gets game words wrong
(白魔道士 as "hakuma dōshi", not shiromadōshi), passes symbols through (〆), and
splits names oddly (シルロ as "Shiru Ro"). Read every line it prints and fix
those by hand in the file. Only entries without a romaji are filled, so a
hand-fixed one stays. Entries whose Japanese has no kana or kanji are left to
you: "ＰＴ" needs none, "○" reads "maru" and "w" reads "wara". Spell long vowels
with macrons and keep words apart ("arigatō gozaimasu", "otsukaresama deshita").

Usage (from the repo root):
  python tools/add_romaji.py            # fill what's missing
  python tools/add_romaji.py --dry-run  # print what would be filled
  python tools/add_romaji.py --force    # redo every entry (drops hand fixes)
"""

import argparse
import json
import re
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
GLOSSARY = REPO / "Data" / "ffxiv_jp_glossary.json"

# Kana, kanji and the two CJK marks glossary entries use (々 〆).
JAPANESE = re.compile(r"[々〆぀-ヿ㐀-鿿豈-﫿ｦ-ﾟ]")
LATIN_WORD = re.compile(r"[A-Za-zÀ-ɏ̀-ͯ]+")
# Google keeps a full-width bar between lines as "|"; a newline it would merge away.
SEPARATOR = " ｜ "
BATCH = 30


def romanise(lines: list[str]) -> list[str] | None:
    """Google's romaji for each line, sent as one request; None when the lines don't come back one for one."""
    query = urllib.parse.urlencode({"client": "gtx", "sl": "ja", "tl": "en", "dt": ["t", "rm"], "q": SEPARATOR.join(lines)},
                                   doseq=True)
    request = urllib.request.Request(f"https://translate.googleapis.com/translate_a/single?{query}",
                                     headers={"User-Agent": "Mozilla/5.0"})
    for attempt in range(3):
        try:
            with urllib.request.urlopen(request, timeout=20) as response:
                body = json.loads(response.read().decode("utf-8"))
            text = "".join(seg[3] for seg in body[0] if seg and seg[0] is None and len(seg) > 3 and isinstance(seg[3], str))
            out = [part.strip() for part in text.split("|")]
            return out if len(out) == len(lines) else None
        except Exception as e:  # noqa: BLE001 - any failure just means "try again / leave it"
            if attempt == 2:
                print(f"    ! Google failed: {e}")
            time.sleep(1 + attempt)
    return None


def tidy(romaji: str, japanese: str) -> str:
    """Lower-cased, except Latin words the Japanese itself holds (LB, PT); empty when Google gave no Latin at all."""
    if not LATIN_WORD.search(romaji):
        return ""
    def word(m: re.Match) -> str:
        return m.group(0) if m.group(0) in japanese else m.group(0).lower()
    return re.sub(r"\s+", " ", LATIN_WORD.sub(word, romaji)).strip()


def ordered(entry: dict) -> dict:
    """The romaji right after the ja, the other keys as they were."""
    out = {}
    for key, value in entry.items():
        if key == "romaji":
            continue
        out[key] = value
        if key == "ja" and entry.get("romaji"):
            out["romaji"] = entry["romaji"]
    return out


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--glossary", type=Path, default=GLOSSARY)
    parser.add_argument("--dry-run", action="store_true", help="print what would be filled, write nothing")
    parser.add_argument("--force", action="store_true", help="redo every entry, hand fixes included")
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")

    raw = args.glossary.read_bytes()
    newline = "\r\n" if b"\r\n" in raw else "\n"
    glossary = json.loads(raw.decode("utf-8-sig"))
    entries: list[dict] = glossary["entries"]

    todo = []
    for entry in entries:
        japanese = (entry.get("ja") or "").strip()
        # Google has nothing to read in "PT" or "○"; a romaji written by hand ("maru") stays.
        if JAPANESE.search(japanese) and (args.force or not entry.get("romaji")):
            todo.append(entry)

    filled = 0
    for start in range(0, len(todo), BATCH):
        batch = todo[start:start + BATCH]
        lines = [e["ja"].strip() for e in batch]
        results = romanise(lines)
        if results is None:  # one at a time, so one odd line can't shift the rest
            results = [(romanise([line]) or [""])[0] for line in lines]
        for entry, line, romaji in zip(batch, lines, results):
            romaji = tidy(romaji, line)
            if not romaji:
                print(f"  ✗ {line}: no romaji; write one by hand")
                continue
            entry["romaji"] = romaji
            filled += 1
            print(f"  {line}  →  {romaji}")
        time.sleep(0.5)

    print(f"\n{filled} filled, {len(todo) - filled} failed, {len(entries) - len(todo)} already had one or need none.")
    if args.dry_run or not filled:
        if args.dry_run:
            print("Dry run: nothing written.")
        return

    glossary["entries"] = [ordered(e) for e in entries]
    text = json.dumps(glossary, ensure_ascii=False, indent=1) + "\n"
    args.glossary.write_bytes(text.replace("\n", newline).encode("utf-8"))
    print(f"Wrote {args.glossary.relative_to(REPO)}. Check every printed line before committing.")


if __name__ == "__main__":
    main()
