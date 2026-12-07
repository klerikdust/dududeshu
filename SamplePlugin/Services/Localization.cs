using System.Collections.Generic;

namespace SamplePlugin.Services;

public static class Localization
{
    public const string DefaultLocale = "en";

    public static readonly (string Code, string Label)[] AvailableLocales =
    {
        ("en", "English"),
        ("id", "Bahasa Indonesia"),
        ("zh-TW", "繁體中文"),
    };

    public static string Get(string locale, string key)
    {
        if (Strings.TryGetValue(locale, out var table) && table.TryGetValue(key, out var value))
            return value;
        if (Strings[DefaultLocale].TryGetValue(key, out var fallback))
            return fallback;
        return key;
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Strings = new()
    {
        ["en"] = new()
        {
            ["window.title"]              = "dudu's book",
            ["section.uiLanguage"]        = "UI language",
            ["enable.translator"]         = "Enable translator",
            ["enable.ignoreOwn"]          = "Ignore my own messages",
            ["enable.translateEmotes"]    = "Translate emote messages",
            ["tooltip.translateEmotes"] =
                "On: custom and standard emote lines are translated.\n" +
                "Off: emote lines are ignored.",
            ["enable.romaji"]            = "Show romaji",
            ["tooltip.romaji"]           = "Romaji next to Japanese chat lines. /jp always shows the romaji of what it copied, so you can check how it sounds.",
            ["enable.pinyin"]            = "Show pinyin",
            ["enable.collect"]            = "Collect Japanese lines to improve the glossary",
            ["tooltip.collect"] =
                "On: short Japanese chat lines that get translated are saved on this PC,\n" +
                "so the ones players keep using can be reviewed and added to your own\n" +
                "glossary. Only the line, how often it was seen and Google's translation\n" +
                "are kept; player names are not stored and nothing is uploaded.\n" +
                "Off: nothing is collected.",
            ["button.review"]             = "Review collected lines ({0})",
            ["review.intro"] =
                "Japanese lines seen in chat. Lines used by several players are listed first.\n" +
                "Pick one, write how it should read in each language, and add it to Personal.",
            ["review.stats"]              = "{0} lines collected, {1} used by several players",
            ["review.off"]                = "Collection is off, so no new lines are being saved.",
            ["review.tab.collected"]      = "Collected",
            ["review.tab.mine"]           = "Personal ({0})",
            ["review.empty"]              = "Nothing collected yet.",
            ["review.mineEmpty"]          = "No personal entries yet. Add one from the Collected tab.",
            ["review.pick"]               = "Select a line on the left.",
            ["review.search"]             = "Search Japanese, translations or aliases",
            ["review.searchClear"]        = "Clear search",
            ["review.matches"]            = "{0} found",
            ["review.noMatch"]            = "Nothing matches your search.",
            ["dict.intro"]                = "Every line dudu knows, from Verified, Personal and Collected. Click a wording to select, copy or change it; a change is saved to Personal.",
            ["dict.search"]               = "Search Japanese, English, Indonesian or Chinese",
            ["dict.count"]                = "{0} entries",
            ["dict.loading"]              = "Loading…",
            ["dict.copy"]                 = "Copy {0}",
            ["dict.copied"]               = "Copied: {0}",
            ["dict.copyFailed"]           = "Could not copy to the clipboard.",
            ["dict.filter.all"]           = "All",
            ["dict.add"]                  = "Add {0}",
            ["dict.saved"]                = "Saved to Personal.",
            ["dict.savedOff"]             = "Saved to Personal. Personal is off in Glossary settings, so translations don't use it yet.",
            ["dict.savedBelow"]           = "Saved to Personal, but Verified ranks higher in Reference priority, so its wording is still used.",
            ["dict.reverted"]             = "Removed from Personal; the Verified wording is used again.",
            ["dict.taken"]                = "Another Personal entry already has that Japanese.",
            ["dict.keep"]                 = "Wordings from Verified and Collected can be changed, not removed.",
            ["dict.new"]                  = "New entry",
            ["dict.new.note"]             = "Fill in at least two languages; they're linked to each other.",
            ["dict.new.noJapanese"]       = "Without Japanese it stays in your Dictionary, but /jp and chat translation can't use it.",
            ["dict.new.save"]             = "Save to Personal",
            ["dict.new.cancel"]           = "Cancel",
            ["dict.new.updated"]          = "Updated your Personal entry.",
            ["entry.needTwo"]             = "An entry needs at least two languages.",
            ["list.more"]                 = "Showing {0} of {1}. Scroll down for more.",
            ["list.searching"]            = "Searching…",
            ["review.seen"]               = "Seen {0}× from {1} player(s)",
            ["review.google"]             = "Google ({0}): ",
            ["review.japanese"]           = "Japanese",
            ["review.phrase"]             = "Whole line",
            ["tooltip.phrase"] =
                "On: used when a message is exactly this line (like よろしく or おつ).\n" +
                "Off: used as a term inside longer sentences (like 頭割り).",
            ["review.fill"]               = "Fill empty fields with Google",
            ["review.filling"]            = "Translating…",
            ["review.add"]                = "Add to Personal",
            ["review.save"]               = "Save",
            ["review.dismiss"]            = "Dismiss",
            ["tooltip.dismiss"]           = "Remove this line and never collect it again.",
            ["review.delete"]             = "Delete",
            ["review.aliases"]            = "also",
            ["review.aliasesHint"]        = "other ways to say it, separated by |",
            ["tooltip.aliases"] =
                "Other ways people type this line, for /jp only (like: no worries | dont worry about that).\n" +
                "Separate them with |. Case, spaces, apostrophes and a trailing ! or . don't matter.\n" +
                "They are never used as a translation.",
            ["enable.autoSend"]           = "/jp and /zh auto-send the translation",
            ["tooltip.autoSend"] =
                "On: the translated text is sent on the active channel automatically.\n" +
                "Off: the translation is copied to your clipboard and previewed in chat,\n" +
                "so you can paste it yourself with Ctrl+V before pressing Enter.",
            ["enable.useEcho"]            = "Print translations on the Echo channel",
            ["tooltip.useEcho"] =
                "On: translated lines print on the Echo channel (neutral grey).\n" +
                "Off: translated lines print on the same channel as the source,\n" +
                "so FFXIV's chat-log colour for that channel applies automatically.\n" +
                "\n" +
                "Tip: to recolour Echo lines, go to\n" +
                "Character Configuration → Log Window → Log Text Color\n" +
                "→ Announcement → Echo.",
            ["enable.translatePfMenu"]    = "Add 'Translate' to Party Finder right-click menu",
            ["tooltip.translatePfMenu"] =
                "Right-click inside the Party Finder Detail window and pick\n" +
                "Translate to send the description through the translator\n" +
                "and print the result in your Echo channel.",
            ["pfMenu.translate"]          = "Translate",
            ["pf.sender"]                 = "PF",
            ["section.translateInto"]     = "Translate into",
            ["section.translateFrom"]     = "Translate messages written in",
            ["section.channels"]          = "Channels",
            ["section.chat"]              = "Chat",
            ["section.reading"]           = "Pronunciation",
            ["nav.settings"]              = "Settings",
            ["tab.languages"]             = "Languages",
            ["tab.glossary"]              = "Glossary",
            ["nav.review"]                = "Review",
            ["nav.dictionary"]            = "Dictionary",
            ["shell.minimize"]            = "Collapse to the title bar",
            ["shell.restore"]             = "Expand",
            ["shell.close"]               = "Close",
            ["channels.group.main"]       = "Main channels",
            ["channels.group.cwls"]       = "Cross-world Linkshells",
            ["channels.group.ls"]         = "Linkshells",
            ["channels.count"]            = "{0} of {1} channels on",
            ["channels.all"]              = "All",
            ["channels.none"]             = "None",
            ["glossary.stats"]            = "{0} collected · {1} personal",
            ["review.turnOn"]             = "Turn on",
            ["review.added"]              = "Added to Personal.",
            ["lang.en"]                   = "English",
            ["lang.ja"]                   = "Japanese",
            ["lang.zh-TW"]                = "Chinese (Traditional)",
            ["lang.id"]                   = "Indonesian",
            ["clipboard.prefix"]          = "[dudu的書] ",
            ["clipboard.copyFailed"]      = "Could not copy translation to clipboard: ",
            ["clipboard.translateFailed"] = "Translation failed for: ",
            ["clipboard.usage"]           = "Usage: ",
            ["section.sources"]           = "Sources",
            ["sources.note"]              = "Verified and Personal are used whenever Japanese is translated, and by /jp. Collected is only used by /jp.",
            ["source.verified"]           = "Verified",
            ["source.verified.about"]     = "Checked FFXIV terms and phrases that come with dudu. {0} entries.",
            ["source.collected"]          = "Collected",
            ["source.collected.about"]    = "What Japanese players actually said, for /jp only. {0} shared, {1} from your chat.",
            ["source.personal"]           = "Personal",
            ["source.personal.about"]     = "Your own entries, from the Review and Dictionary pages. {0} entries.",
            ["source.google"]             = "Google Translate",
            ["tooltip.verified"] =
                "The FFXIV glossary that comes with dudu, checked by hand.\n" +
                "Before Japanese text is translated, jargon (raid callouts, Party Finder\n" +
                "shorthand, chat slang) is swapped for the words players use in your\n" +
                "target language, e.g. 頭割り → stack, 消化 → weekly reclear, 野良 → PUG.\n" +
                "Common lines like よろしくお願いします or おつ are translated directly,\n" +
                "and /jp copies their Japanese when you type one exactly.",
            ["tooltip.collected"] =
                "For /jp: when what you type means the same as a line Japanese players\n" +
                "actually said, that line is copied instead of Google's wording.\n" +
                "About 80 common lines come with dudu; the ones you collect are added.\n" +
                "Only close matches count, so it's mostly short everyday phrases.\n" +
                "Not the same as collecting, which saves new lines for you to review.",
            ["tooltip.personal"] =
                "Entries you added or edited on the Review and Dictionary pages, saved on this PC.\n" +
                "Used like Verified: for Japanese text being translated, and by /jp\n" +
                "when you type one of their wordings exactly.",
            ["section.priority"]          = "Reference priority",
            ["priority.note"]             = "Tried from the top. When two sources have the same line, the higher one is used.",
            ["priority.off"]              = "Off, skipped",
            ["priority.google"]           = "Always last, when no source has the line",
            ["priority.up"]               = "Move up",
            ["priority.down"]             = "Move down",
            ["section.collecting"]        = "Collecting",
            ["review.sourceOff.collected"] = "Collected is off in Glossary settings, so /jp doesn't use these lines.",
            ["review.sourceOff.personal"] = "Personal is off in Glossary settings, so these entries aren't used.",
        },
        ["id"] = new()
        {
            ["window.title"]              = "Buku dudu",
            ["section.uiLanguage"]        = "Bahasa antarmuka",
            ["enable.translator"]         = "Aktifkan penerjemah",
            ["enable.ignoreOwn"]          = "Abaikan pesan saya sendiri",
            ["enable.translateEmotes"]    = "Terjemahkan pesan emote",
            ["tooltip.translateEmotes"] =
                "Aktif: baris emote custom dan standar ikut diterjemahkan.\n" +
                "Nonaktif: baris emote diabaikan.",
            ["enable.romaji"]            = "Tampilkan romaji",
            ["tooltip.romaji"]           = "Romaji di samping chat berbahasa Jepang. /jp selalu menampilkan romaji dari kalimat yang disalin, supaya kamu bisa cek cara bacanya.",
            ["enable.pinyin"]            = "Tampilkan pinyin",
            ["enable.collect"]            = "Kumpulkan kalimat Jepang untuk memperbaiki glosarium",
            ["tooltip.collect"] =
                "Aktif: kalimat chat Jepang pendek yang diterjemahkan disimpan di PC ini,\n" +
                "agar kalimat yang sering dipakai pemain bisa ditinjau dan ditambahkan ke\n" +
                "glosarium milikmu. Yang disimpan hanya kalimatnya, berapa kali muncul, dan\n" +
                "terjemahan Google; nama pemain tidak disimpan dan tidak ada yang diunggah.\n" +
                "Nonaktif: tidak ada yang dikumpulkan.",
            ["button.review"]             = "Tinjau kalimat terkumpul ({0})",
            ["review.intro"] =
                "Kalimat Jepang yang muncul di chat. Kalimat yang dipakai banyak pemain tampil duluan.\n" +
                "Pilih satu, tulis artinya di tiap bahasa, lalu tambahkan ke Pribadi.",
            ["review.stats"]              = "{0} kalimat terkumpul, {1} dipakai beberapa pemain",
            ["review.off"]                = "Pengumpulan nonaktif, jadi tidak ada kalimat baru yang disimpan.",
            ["review.tab.collected"]      = "Terkumpul",
            ["review.tab.mine"]           = "Pribadi ({0})",
            ["review.empty"]              = "Belum ada yang terkumpul.",
            ["review.mineEmpty"]          = "Belum ada entri pribadi. Tambahkan dari tab Terkumpul.",
            ["review.pick"]               = "Pilih kalimat di sebelah kiri.",
            ["review.search"]             = "Cari kalimat Jepang, terjemahan atau alias",
            ["review.searchClear"]        = "Hapus pencarian",
            ["review.matches"]            = "{0} ditemukan",
            ["review.noMatch"]            = "Tidak ada yang cocok.",
            ["dict.intro"]                = "Semua kalimat yang dudu tahu, dari Terverifikasi, Pribadi dan Terkumpul. Klik sebuah kalimat untuk memilih, menyalin atau mengubahnya; perubahanmu disimpan ke Pribadi.",
            ["dict.search"]               = "Cari bahasa Jepang, Inggris, Indonesia atau Tionghoa",
            ["dict.count"]                = "{0} entri",
            ["dict.loading"]              = "Memuat…",
            ["dict.copy"]                 = "Salin {0}",
            ["dict.copied"]               = "Disalin: {0}",
            ["dict.copyFailed"]           = "Gagal menyalin ke clipboard.",
            ["dict.filter.all"]           = "Semua",
            ["dict.add"]                  = "Tambah terjemahan {0}",
            ["dict.saved"]                = "Disimpan ke Pribadi.",
            ["dict.savedOff"]             = "Disimpan ke Pribadi. Pribadi sedang nonaktif di pengaturan Glosarium, jadi terjemahan belum memakainya.",
            ["dict.savedBelow"]           = "Disimpan ke Pribadi, tapi Terverifikasi lebih atas di Prioritas rujukan, jadi kalimatnya yang tetap dipakai.",
            ["dict.reverted"]             = "Dihapus dari Pribadi; kalimat Terverifikasi dipakai lagi.",
            ["dict.taken"]                = "Entri Pribadi lain sudah memakai bahasa Jepang itu.",
            ["dict.keep"]                 = "Kalimat dari Terverifikasi dan Terkumpul bisa diubah, tapi tidak bisa dihapus.",
            ["dict.new"]                  = "Entri baru",
            ["dict.new.note"]             = "Isi minimal dua bahasa; semuanya akan saling terhubung.",
            ["dict.new.noJapanese"]       = "Tanpa bahasa Jepang, entri ini tetap ada di Kamus, tapi /jp dan terjemahan chat tidak bisa memakainya.",
            ["dict.new.save"]             = "Simpan ke Pribadi",
            ["dict.new.cancel"]           = "Batal",
            ["dict.new.updated"]          = "Entri Pribadimu diperbarui.",
            ["entry.needTwo"]             = "Entri perlu minimal dua bahasa.",
            ["list.more"]                 = "Menampilkan {0} dari {1}. Gulir ke bawah untuk melihat lagi.",
            ["list.searching"]            = "Mencari…",
            ["review.seen"]               = "Muncul {0}× dari {1} pemain",
            ["review.google"]             = "Google ({0}): ",
            ["review.japanese"]           = "Jepang",
            ["review.phrase"]             = "Satu kalimat utuh",
            ["tooltip.phrase"] =
                "Aktif: dipakai saat pesan persis berisi kalimat ini (seperti よろしく atau おつ).\n" +
                "Nonaktif: dipakai sebagai istilah di dalam kalimat panjang (seperti 頭割り).",
            ["review.fill"]               = "Isi kolom kosong dengan Google",
            ["review.filling"]            = "Menerjemahkan…",
            ["review.add"]                = "Tambahkan ke Pribadi",
            ["review.save"]               = "Simpan",
            ["review.dismiss"]            = "Abaikan",
            ["tooltip.dismiss"]           = "Hapus kalimat ini dan jangan kumpulkan lagi.",
            ["review.delete"]             = "Hapus",
            ["review.aliases"]            = "juga",
            ["review.aliasesHint"]        = "cara lain menulisnya, pisahkan dengan |",
            ["tooltip.aliases"] =
                "Cara lain orang mengetik kalimat ini, hanya untuk /jp (misalnya: gapapa | santai aja).\n" +
                "Pisahkan dengan |. Huruf besar/kecil, spasi, apostrof, dan ! atau . di akhir tidak berpengaruh.\n" +
                "Tidak pernah dipakai sebagai terjemahan.",
            ["enable.autoSend"]           = "Kirim otomatis terjemahan dari /jp dan /zh",
            ["tooltip.autoSend"] =
                "Aktif: terjemahan langsung dikirim ke saluran chat yang sedang aktif.\n" +
                "Nonaktif: terjemahan disalin ke clipboard dan ditampilkan di chat,\n" +
                "sehingga kamu bisa menempelnya sendiri dengan Ctrl+V sebelum menekan Enter.",
            ["enable.useEcho"]            = "Tampilkan terjemahan di saluran Echo",
            ["tooltip.useEcho"] =
                "Aktif: terjemahan ditampilkan di saluran Echo (warna abu-abu netral).\n" +
                "Nonaktif: terjemahan ditampilkan di saluran yang sama dengan pesan asli,\n" +
                "sehingga warna saluran dari pengaturan FFXIV berlaku otomatis.\n" +
                "\n" +
                "Tips: untuk mengubah warna baris Echo, buka\n" +
                "Character Configuration → Log Window → Log Text Color\n" +
                "→ Announcement → Echo.",
            ["enable.translatePfMenu"]    = "Tambahkan 'Translate' ke menu klik kanan Party Finder",
            ["tooltip.translatePfMenu"] =
                "Klik kanan di dalam jendela Party Finder Detail lalu pilih\n" +
                "Translate untuk mengirim deskripsi ke penerjemah dan\n" +
                "menampilkan hasilnya di saluran Echo kamu.",
            ["pfMenu.translate"]          = "Terjemahkan",
            ["pf.sender"]                 = "PF",
            ["section.translateInto"]     = "Terjemahkan ke",
            ["section.translateFrom"]     = "Terjemahkan pesan dalam bahasa",
            ["section.channels"]          = "Saluran chat",
            ["section.chat"]              = "Chat",
            ["section.reading"]           = "Cara baca",
            ["nav.settings"]              = "Pengaturan",
            ["tab.languages"]             = "Bahasa",
            ["tab.glossary"]              = "Glosarium",
            ["nav.review"]                = "Tinjau",
            ["nav.dictionary"]            = "Kamus",
            ["shell.minimize"]            = "Ciutkan ke bilah judul",
            ["shell.restore"]             = "Bentangkan",
            ["shell.close"]               = "Tutup",
            ["channels.group.main"]       = "Saluran utama",
            ["channels.group.cwls"]       = "Cross-world Linkshell",
            ["channels.group.ls"]         = "Linkshell",
            ["channels.count"]            = "{0} dari {1} saluran aktif",
            ["channels.all"]              = "Semua",
            ["channels.none"]             = "Kosongkan",
            ["glossary.stats"]            = "{0} terkumpul · {1} pribadi",
            ["review.turnOn"]             = "Aktifkan",
            ["review.added"]              = "Ditambahkan ke Pribadi.",
            ["lang.en"]                   = "Inggris",
            ["lang.ja"]                   = "Jepang",
            ["lang.zh-TW"]                = "Tionghoa (Tradisional)",
            ["lang.id"]                   = "Indonesia",
            ["clipboard.prefix"]          = "[dudu的書] ",
            ["clipboard.copyFailed"]      = "Gagal menyalin terjemahan ke clipboard: ",
            ["clipboard.translateFailed"] = "Terjemahan gagal untuk: ",
            ["clipboard.usage"]           = "Cara pakai: ",
            ["section.sources"]           = "Sumber",
            ["sources.note"]              = "Terverifikasi dan Pribadi dipakai setiap kali teks Jepang diterjemahkan, dan oleh /jp. Terkumpul hanya dipakai oleh /jp.",
            ["source.verified"]           = "Terverifikasi",
            ["source.verified.about"]     = "Istilah dan frasa FFXIV bawaan dudu, sudah dicek. {0} entri.",
            ["source.collected"]          = "Terkumpul",
            ["source.collected.about"]    = "Kalimat yang benar-benar diucapkan pemain Jepang, khusus /jp. {0} bawaan, {1} dari chatmu.",
            ["source.personal"]           = "Pribadi",
            ["source.personal.about"]     = "Entri milikmu sendiri dari halaman Tinjau dan Kamus. {0} entri.",
            ["source.google"]             = "Google Translate",
            ["tooltip.verified"] =
                "Glosarium FFXIV bawaan dudu, sudah dicek manual.\n" +
                "Sebelum teks Jepang diterjemahkan, istilah (callout raid, singkatan\n" +
                "Party Finder, slang chat) diganti dengan istilah yang dipakai pemain\n" +
                "dalam bahasa tujuanmu, misalnya 頭割り → berkumpul, 消化 → tamat ulang mingguan.\n" +
                "Kalimat umum seperti よろしくお願いします atau おつ langsung diterjemahkan,\n" +
                "dan /jp menyalin bahasa Jepangnya kalau kamu mengetiknya persis.",
            ["tooltip.collected"] =
                "Untuk /jp: kalau yang kamu ketik artinya sama dengan kalimat yang\n" +
                "benar-benar diucapkan pemain Jepang, kalimat itu yang disalin, bukan versi Google.\n" +
                "Sekitar 80 kalimat umum ikut dengan dudu, ditambah yang kamu kumpulkan.\n" +
                "Hanya yang benar-benar mirip yang dipakai, jadi kebanyakan frasa pendek.\n" +
                "Beda dengan pengumpulan, yang menyimpan kalimat baru untuk kamu tinjau.",
            ["tooltip.personal"] =
                "Entri yang kamu tambahkan atau ubah di halaman Tinjau dan Kamus, disimpan di PC ini.\n" +
                "Dipakai seperti Terverifikasi: untuk teks Jepang yang diterjemahkan, dan oleh /jp\n" +
                "kalau kamu mengetik salah satu kalimatnya persis.",
            ["section.priority"]          = "Prioritas rujukan",
            ["priority.note"]             = "Dicoba dari atas. Kalau dua sumber punya kalimat yang sama, yang lebih atas yang dipakai.",
            ["priority.off"]              = "Nonaktif, dilewati",
            ["priority.google"]           = "Selalu terakhir, kalau tidak ada sumber yang punya kalimatnya",
            ["priority.up"]               = "Naikkan",
            ["priority.down"]             = "Turunkan",
            ["section.collecting"]        = "Pengumpulan",
            ["review.sourceOff.collected"] = "Terkumpul nonaktif di pengaturan Glosarium, jadi /jp tidak memakai kalimat ini.",
            ["review.sourceOff.personal"] = "Pribadi nonaktif di pengaturan Glosarium, jadi entri ini tidak dipakai.",
        },
        ["zh-TW"] = new()
        {
            ["window.title"]              = "嘟嘟之書",
            ["section.uiLanguage"]        = "介面語言",
            ["enable.translator"]         = "啟用翻譯",
            ["enable.ignoreOwn"]          = "忽略自己發送的訊息",
            ["enable.translateEmotes"]    = "翻譯情感動作訊息",
            ["tooltip.translateEmotes"] =
                "開啟：會翻譯自訂與標準情感動作訊息。\n" +
                "關閉：忽略情感動作訊息。",
            ["enable.romaji"]            = "顯示羅馬字",
            ["tooltip.romaji"]           = "在日文聊天訊息旁顯示羅馬字。/jp 一律會顯示所複製句子的羅馬字，方便你確認讀音。",
            ["enable.pinyin"]            = "顯示拼音",
            ["enable.collect"]            = "收集日文訊息以改善術語表",
            ["tooltip.collect"] =
                "開啟：被翻譯的簡短日文聊天訊息會儲存在這台電腦上，\n" +
                "方便檢視玩家常用的說法並加入您自己的術語表。\n" +
                "只保存訊息本身、出現次數與 Google 翻譯；不保存玩家名稱，也不會上傳。\n" +
                "關閉：不收集任何訊息。",
            ["button.review"]             = "檢視收集到的訊息（{0}）",
            ["review.intro"]              = "聊天中出現的日文訊息，多位玩家使用過的排在前面。\n選擇一則，填寫各語言的說法，再加入「個人」。",
            ["review.stats"]              = "已收集 {0} 則，其中 {1} 則有多位玩家使用",
            ["review.off"]                = "收集功能已關閉，不會儲存新的訊息。",
            ["review.tab.collected"]      = "收集",
            ["review.tab.mine"]           = "個人（{0}）",
            ["review.empty"]              = "尚未收集到任何訊息。",
            ["review.mineEmpty"]          = "尚無個人條目，請從「收集」分頁加入。",
            ["review.pick"]               = "請從左側選擇一則訊息。",
            ["review.search"]             = "搜尋日文、翻譯或其他說法",
            ["review.searchClear"]        = "清除搜尋",
            ["review.matches"]            = "找到 {0} 則",
            ["review.noMatch"]            = "沒有符合的結果。",
            ["dict.intro"]                = "dudu 知道的所有說法，來自「已驗證」、「個人」和「收集」。點一下文字即可選取、複製或修改，修改會存到「個人」。",
            ["dict.search"]               = "搜尋日文、英文、印尼文或中文",
            ["dict.count"]                = "共 {0} 則",
            ["dict.loading"]              = "載入中…",
            ["dict.copy"]                 = "複製{0}",
            ["dict.copied"]               = "已複製：{0}",
            ["dict.copyFailed"]           = "無法複製到剪貼簿。",
            ["dict.filter.all"]           = "全部",
            ["dict.add"]                  = "新增{0}",
            ["dict.saved"]                = "已存到個人。",
            ["dict.savedOff"]             = "已存到個人。「個人」已在術語表設定中關閉，翻譯暫時不會使用。",
            ["dict.savedBelow"]           = "已存到個人，但「已驗證」在參考優先順序中排在前面，所以仍使用它的說法。",
            ["dict.reverted"]             = "已從個人移除，改回使用「已驗證」的說法。",
            ["dict.taken"]                = "另一個個人條目已經使用這個日文。",
            ["dict.keep"]                 = "「已驗證」和「收集」的說法可以修改，但不能刪除。",
            ["dict.new"]                  = "新增條目",
            ["dict.new.note"]             = "至少填寫兩種語言，它們會互相對應。",
            ["dict.new.noJapanese"]       = "沒有日文時，條目仍會留在辭典中，但 /jp 和聊天翻譯無法使用。",
            ["dict.new.save"]             = "存到個人",
            ["dict.new.cancel"]           = "取消",
            ["dict.new.updated"]          = "已更新你的個人條目。",
            ["entry.needTwo"]             = "條目至少需要兩種語言。",
            ["list.more"]                 = "已顯示 {0} / {1} 則，往下捲動載入更多。",
            ["list.searching"]            = "搜尋中…",
            ["review.seen"]               = "出現 {0} 次，來自 {1} 位玩家",
            ["review.google"]             = "Google（{0}）：",
            ["review.japanese"]           = "日文",
            ["review.phrase"]             = "整句",
            ["tooltip.phrase"] =
                "開啟：訊息完全是這句話時使用（如 よろしく、おつ）。\n" +
                "關閉：作為長句中的術語使用（如 頭割り）。",
            ["review.fill"]               = "用 Google 填入空白欄位",
            ["review.filling"]            = "翻譯中…",
            ["review.add"]                = "加入個人",
            ["review.save"]               = "儲存",
            ["review.dismiss"]            = "忽略",
            ["tooltip.dismiss"]           = "移除這則訊息，之後也不再收集。",
            ["review.delete"]             = "刪除",
            ["review.aliases"]            = "其他說法",
            ["review.aliasesHint"]        = "其他寫法，用 | 分隔",
            ["tooltip.aliases"] =
                "這句話的其他打法，僅供 /jp 使用（例如：沒事 | 別在意）。\n" +
                "用 | 分隔。大小寫、空格、撇號和句尾的 ! 或 . 都不影響比對。\n" +
                "不會被當成翻譯使用。",
            ["enable.autoSend"]           = "/jp 與 /zh 自動發送翻譯結果",
            ["tooltip.autoSend"] =
                "開啟：翻譯後的訊息會直接送到當前頻道。\n" +
                "關閉：翻譯結果會複製到剪貼簿並在聊天中預覽,\n" +
                "您可以自行用 Ctrl+V 貼上後再按 Enter 送出。",
            ["enable.useEcho"]            = "在 Echo 頻道輸出翻譯訊息",
            ["tooltip.useEcho"] =
                "開啟：翻譯訊息會顯示在 Echo 頻道（中性灰色）。\n" +
                "關閉：翻譯訊息會顯示在與原訊息相同的頻道,\n" +
                "FFXIV 的頻道顏色會自動套用。\n" +
                "\n" +
                "小提示：若想自訂 Echo 行的顏色，請前往\n" +
                "角色設定 → 日誌視窗設定 → 日誌文字顏色設定\n" +
                "→ 通知 → 默念。",
            ["enable.translatePfMenu"]    = "在招募右鍵選單加入 Translate",
            ["tooltip.translatePfMenu"] =
                "在招募詳情視窗按右鍵後選擇 Translate，\n" +
                "即可將留言送去翻譯並顯示在 Echo 頻道。",
            ["pfMenu.translate"]          = "翻譯",
            ["pf.sender"]                 = "招募",
            ["section.translateInto"]     = "翻譯為",
            ["section.translateFrom"]     = "翻譯以下語言的訊息",
            ["section.channels"]          = "頻道",
            ["section.chat"]              = "聊天",
            ["section.reading"]           = "讀音",
            ["nav.settings"]              = "設定",
            ["tab.languages"]             = "語言",
            ["tab.glossary"]              = "術語表",
            ["nav.review"]                = "檢視",
            ["nav.dictionary"]            = "辭典",
            ["shell.minimize"]            = "收合至標題列",
            ["shell.restore"]             = "展開",
            ["shell.close"]               = "關閉",
            ["channels.group.main"]       = "一般頻道",
            ["channels.group.cwls"]       = "跨服通訊貝",
            ["channels.group.ls"]         = "通訊貝",
            ["channels.count"]            = "已開啟 {0} / {1} 個頻道",
            ["channels.all"]              = "全選",
            ["channels.none"]             = "全不選",
            ["glossary.stats"]            = "已收集 {0} 則 · 個人 {1} 條",
            ["review.turnOn"]             = "開啟",
            ["review.added"]              = "已加入個人。",
            ["lang.en"]                   = "英文",
            ["lang.ja"]                   = "日文",
            ["lang.zh-TW"]                = "繁體中文",
            ["lang.id"]                   = "印尼文",
            ["clipboard.prefix"]          = "[dudu的書] ",
            ["clipboard.copyFailed"]      = "無法將翻譯複製到剪貼簿：",
            ["clipboard.translateFailed"] = "翻譯失敗：",
            ["clipboard.usage"]           = "用法：",
            ["section.sources"]           = "來源",
            ["sources.note"]              = "已驗證與個人會在翻譯日文時及 /jp 使用；收集只用於 /jp。",
            ["source.verified"]           = "已驗證",
            ["source.verified.about"]     = "dudu 內建、經人工確認的 FF14 術語與常用句。共 {0} 條。",
            ["source.collected"]          = "收集",
            ["source.collected.about"]    = "日本玩家實際說過的句子，僅供 /jp 使用。內建 {0} 則，來自你的聊天 {1} 則。",
            ["source.personal"]           = "個人",
            ["source.personal.about"]     = "你在「檢視」與「辭典」頁面建立的條目。共 {0} 條。",
            ["source.google"]             = "Google 翻譯",
            ["tooltip.verified"] =
                "dudu 內建的 FF14 術語表，經人工確認。\n" +
                "翻譯日文前，先把術語（攻略喊話、招募簡稱、聊天用語）換成\n" +
                "目標語言中玩家慣用的說法，例如 頭割り → 分攤、消化 → 每週通關、野良 → 野團。\n" +
                "よろしくお願いします、おつ 等常用語會直接翻譯，\n" +
                "你完整輸入其中一句時，/jp 也會複製它的日文。",
            ["tooltip.collected"] =
                "供 /jp 使用：當你輸入的意思與日本玩家實際說過的某句相同時，\n" +
                "會複製那一句而不是 Google 的譯文。\n" +
                "dudu 內建約 80 則常用句，再加上你自己收集的。\n" +
                "只採用非常接近的句子，因此多半是常用短句。\n" +
                "這與「收集日文訊息」不同，後者是儲存新訊息供你檢視。",
            ["tooltip.personal"]          = "你在「檢視」或「辭典」頁面新增或修改的條目，儲存在這台電腦上。\n用法與已驗證相同：用於翻譯日文，以及你完整輸入其中一句時的 /jp。",
            ["section.priority"]          = "參考優先順序",
            ["priority.note"]             = "從上往下嘗試。兩個來源都有同一句時，以排在上面的為準。",
            ["priority.off"]              = "已關閉，略過",
            ["priority.google"]           = "永遠最後，所有來源都沒有時才使用",
            ["priority.up"]               = "上移",
            ["priority.down"]             = "下移",
            ["section.collecting"]        = "收集訊息",
            ["review.sourceOff.collected"] = "「收集」已在術語表設定中關閉，/jp 不會使用這些訊息。",
            ["review.sourceOff.personal"] = "「個人」已在術語表設定中關閉，這些條目不會被使用。",
        },
    };
}
