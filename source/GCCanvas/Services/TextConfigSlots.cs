using System;
using System.Text.RegularExpressions;
using GCCanvas.Patches;

namespace GCCanvas.Services;

// Typed slot resolvers for game-owned mTextConfig templates, plus anchored
// fallbacks for templates that DisplayTemplates cannot register (adjacent or
// both-ends slots, Japanese DateTime specifiers, {NORMAL}) or would mis-resolve
// on expiry (player/guild names, element names, and weekly reset 火).
internal static class TextConfigSlots
{
    private static readonly Regex CountWithUnit = new(
        @"\A(?<num>[0-9,]{1,12})(?<space>[ 　]*)(?<unit>個|枚|本|体|人|回|件|円|日|時間|分|秒|pt|Pt)\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex PaidStoneDate = new(
        @"\A(?<m>[0-9]{1,2})月(?<d>[0-9]{1,2})日 (?<h>[0-9]{1,2})時(?<min>[0-9]{2})分\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex CalendarDate = new(
        @"\A(?<y>[0-9]{4})年(?<m>[0-9]{1,2})月(?<d>[0-9]{1,2})日(?<time> [0-9]{1,2}:[0-9]{2}(?::[0-9]{2})?)?(?<until>[ 　]*まで)?\z",
        RegexOptions.CultureInvariant);

    // Anchored fallbacks for async popups that outlive TextConfigMatcher.MaxFrameAge (6 frames)
    // or templates excluded from DisplayTemplates (adjacent / both-ends / non-numeric braces).
    private static readonly Regex PresentIncompleteFallback = new(
        @"\A以下の贈り物を受け取りました。(?<nl>\r?\n)<color=#fb293d>一部の贈り物は(?<reason>[^<>\r\n]{1,80})受け取れませんでした。</color>\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex PresentConvertedTwoHead = new(
        @"\A(?<i1>[^<>\r\n×]{1,120})×(?<mid>[^<>×]{2,150})×(?<n2>[0-9,]{1,12})に変換\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex PresentConvertedOneFallback = new(
        @"\A(?<i1>[^<>\r\n×]{1,120})×(?<n1>[0-9,]{1,12})に変換\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex GachaConfirmFallback = new(
        @"\A<color=#fb293d>(?<item>[^<>\r\n]{1,120})</color> を <color=#fb293d>(?<amount>[^<>\r\n]{1,32})</color> 消費して(?<nl>\r?\n)<color=#fb293d>(?<count>[0-9,]{1,6})回</color> 引きますか？\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex GachaLackFallback = new(
        @"\A<color=#fb293d>(?<item>[^<>\r\n]{1,120})</color> が不足しています(?<dot>。?)(?<nl>\r?\n)<color=#fb293d>(?<amount>[^<>\r\n]{1,32})</color> の <color=#fb293d>\k<item></color> が必要です\k<dot>\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex PaidStoneExpireFallback = new(
        @"\A利用期限の迫った有償藝晶石があります。(?<nl>\r?\n)\k<nl><color=#fb293d>(?<m>[0-9]{1,2})月(?<d>[0-9]{1,2})日 (?<h>[0-9]{1,2})時(?<min>[0-9]{2})分に消失しますのでご注意ください。</color>\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex WeeklyResetFallback = new(
        @"\A挑戦回数は 毎週(?<day>[日月火水木金土])曜日 (?<time>[0-9]{2}:[0-9]{2}) にリセットされます。\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex ElementAttrFallback = new(
        @"\A(?<el>[^<>\r\n]{1,16})属性の(?<rest>ボーナス|藝術家|藝術家はいません|総マスターポイント)\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex EquipReplaceSimpleFallback = new(
        @"\A(?<left>[^<>\r\n]{1,120})を以下と入れ替えますか？(?<nl>\r?\n)\k<nl>(?<right>[^\0]{1,240})\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex EquipReplaceDetailFallback = new(
        @"\A(?<unit>[^<>\r\n]{1,120})の装備品を以下と入れ替えますか？(?<nl>\r?\n)\k<nl>(?<body_lines>[^\0]{1,240})\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex AchievementRewardFallback = new(
        @"\A(?<name>[^<>\r\n]{1,120}) (?<amount>[0-9,]{1,12}(?:個|枚|本|体|人|回|件|pt|Pt|%)?) 達成報酬\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex QuestShortageRedFallback = new(
        @"\A<color=#fb293d>(?<item>[^<>\r\n]{1,120}) が (?<amount>[^<>\r\n]{1,32}) 不足しています</color>\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex QuestShortageBareFallback = new(
        @"\A(?<item>[^<>\r\n]{1,120}) が (?<amount>[0-9,]{1,12}(?:個|枚|本|体|人|回|件|pt|Pt)?) 不足しています\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex QuestDeployShortageFallback = new(
        @"\A<color=#fb293d>(?<item>[^<>\r\n]{1,120})</color> が不足しているため(?<nl>\r?\n)このクエストには出撃できません\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex BossQuestDifficultyFallback = new(
        @"\Aボスクエスト\{?(?<diff>NORMAL|HARD|VERY HARD|Normal|Hard|Very Hard)\}?をクリアする必要があります。\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex RepeatCountFallback = new(
        @"\A(?<prefix>[^<>\r\n]{1,80}?)(?<num>[0-9,]{1,6})回目\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex BulkDownloadFallback = new(
        @"\Aゲームデータの一括ダウンロードができます。(?<nl>\r?\n)ダウンロードを行ってもよろしいですか？\r?\n（(?<size>(?:[0-9]{1,9}|[1-9][0-9]{0,2}(?:,[0-9]{3}){1,3})(?:\.[0-9]{1,2})?) (?<unit>MB|GB|KB)）\r?\n(?<sep>(?:\r?\n)?<color=#[0-9a-fA-F]{6}>(?:\r?\n)?)※(?<wifi>Wi-Fi接続環境下|WiFi環境)での実行をお勧めします。\r?\n※一括ダウンロードをすることで特定のロードが速くなります。(?<close></color>)\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex CompactUnlockFallback = new(
        @"\A(?<name>[^<>\r\n 　]{1,60}?)(?<count>[0-9,]{1,8})個で解放\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex AtelierCompleteFallback = new(
        @"\A(?<art>[^<>\r\n]{1,120})ができました。藝術家が「調子UP」(?<nl>\r?\n)状態だと完成品を2倍獲得できます。\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex ShortMonthDate = new(
        @"\A(?<m>[0-9]{1,2})月(?<d>[0-9]{1,2})日(?:[ 　]?(?<t>[0-9]{1,2}:[0-9]{2}))?\z",
        RegexOptions.CultureInvariant);

    // Protect player/guild names even after TextConfigMatcher's 6-frame expiry,
    // before DisplayTemplates can look up the captured name in _plain.
    private static readonly (Regex Pattern, Func<Match, string> Format)[] PlayerGuildProtected =
    {
        (new(@"\A(?<n>[^<>\r\n]{1,80})をフォローしました！\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}님을 팔로우했습니다!"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})に問題があるため(?<nl>\r?\n)フォローできません\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}에 문제가 있어{m.Groups["nl"].Value}팔로우할 수 없습니다"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})に加入しますか\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}에 가입하시겠습니까"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})への加入申請を取り消しますか？\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}에 대한 가입 신청을 취소하시겠습니까?"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})からの勧誘を拒否しますか？\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}의 초대를 거절하시겠습니까?"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})を勧誘しますか？\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}을(를) 초대하시겠습니까?"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})への勧誘を取り消しますか？\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}에 대한 초대를 취소하시겠습니까?"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})への勧誘を承認しますか？\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}의 초대를 수락하시겠습니까?"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})の加入申請を許可しますか？\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}의 가입 신청을 허가하시겠습니까?"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})の加入申請を拒否しますか？\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}의 가입 신청을 거절하시겠습니까?"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})をギルドから追放しますがよろしいですか？(?<nl>\r?\n)※追放するとギルドからいなくなります\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}을(를) 길드에서 추방합니다. 계속하시겠습니까?{m.Groups["nl"].Value}※추방하면 길드에서 나가게 됩니다"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})をサブリーダーに任命しますか？\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}을(를) 부리더로 임명하시겠습니까?"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})をサブリーダーから解任しますがよろしいですか？(?<nl>\r?\n)※解任されたサブリーダーはメンバーになります\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}을(를) 부리더에서 해임합니다. 계속하시겠습니까?{m.Groups["nl"].Value}※해임된 부리더는 멤버가 됩니다"),
        (new(@"\A(?<n>[^<>\r\n]{1,80})にリーダーを交代しますがよろしいですか？(?<nl>\r?\n)※交代すると、自分はメンバーになります。\k<nl>交代先がサブリーダーの場合、サブリーダーが１枠空席となります\z", RegexOptions.CultureInvariant),
            m => $"{m.Groups["n"].Value}에게 리더를 넘겨줍니다. 계속하시겠습니까?{m.Groups["nl"].Value}※교체하면 자신은 멤버가 됩니다.{m.Groups["nl"].Value}교체 대상이 부리더라면 부리더 １자리가 비게 됩니다"),
    };

    private static readonly string[] ItemTables =
    {
        "mCurrencies", "mItems", "mGachaMileages", "mEquipments",
        "mSubunits", "mUnits", "mLayers", "mArtPieces",
        "mMemories", "mProfileDecorations", "mInspirations"
    };

    private static readonly string[] AtelierTables =
    {
        "mArtPieces", "mSubunits", "mItems", "mEquipments", "mCurrencies"
    };

    private static readonly string[] QuestTables =
    {
        "mQuestStages", "mQuests", "mQuestAreas", "mEvents", "mNovels", "mIntermissionNovels", "mUnits"
    };

    private static readonly string[] EquipTables =
    {
        "mUnits", "mLayers", "mSubunits", "mEquipments", "mMemories", "mArtPieces", "mItems", "mInspirations"
    };

    private static bool TryFieldNonIdentity(UiTextLookup.FieldLookup field, string table, string col, string value, out string ko)
    {
        ko = null;
        return field != null && field(table, col, value, out ko) && !string.IsNullOrEmpty(ko) && ko != value;
    }

    private static string TranslateTextConfig(string value, UiTextLookup.FieldLookup field) =>
        TryFieldNonIdentity(field, "mTextConfig", "ml_value", value, out var ko) ? ko : value;

    private static string TranslateUnitToken(string unit) => unit switch
    {
        "個" or "本" => "개",
        "枚" => "장",
        "体" => "체",
        "人" => "명",
        "回" => "회",
        "件" => "건",
        "円" => "엔",
        "日" => "일",
        "時間" => "시간",
        "分" => "분",
        "秒" => "초",
        _ => unit
    };

    private static string TranslateCountUnit(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        if (value.Length <= 2)
        {
            string bare = TranslateUnitToken(value);
            if (bare != value) return bare;
        }
        var m = CountWithUnit.Match(value);
        if (!m.Success) return value;
        string unit = TranslateUnitToken(m.Groups["unit"].Value);
        return m.Groups["num"].Value + m.Groups["space"].Value + unit;
    }

    private static string TranslatePaidStoneDate(string value)
    {
        var m = PaidStoneDate.Match(value);
        return m.Success
            ? $"{m.Groups["m"].Value}월 {m.Groups["d"].Value}일 {m.Groups["h"].Value}시 {m.Groups["min"].Value}분"
            : value;
    }

    private static string TranslateFromTables(string value, string[] tables, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 180) return value;
        foreach (string table in tables)
            if (TryFieldNonIdentity(field, table, "ml_name", value, out var ko)) return ko;
        if (TryFieldNonIdentity(field, "mTextConfig", "ml_value", value, out var tc)) return tc;
        string u = ui?.Invoke(value);
        return !string.IsNullOrEmpty(u) && u != value ? u : value;
    }

    private static string TranslateItemOrCurrency(string value, UiTextLookup.FieldLookup field, Func<string, string> ui) =>
        TranslateFromTables(value, ItemTables, field, ui);

    private static string TranslateAtelierProduct(string value, UiTextLookup.FieldLookup field, Func<string, string> ui) =>
        string.IsNullOrEmpty(value) || value.Contains('{') || value.Contains('}')
            ? value
            : TranslateFromTables(value, AtelierTables, field, ui);

    private static bool TryTranslateAtelierProductStrict(string value, UiTextLookup.FieldLookup field, out string translated)
    {
        translated = null;
        if (string.IsNullOrEmpty(value) || value.Length > 180 || value.Contains('{') || value.Contains('}')) return false;
        foreach (string table in AtelierTables)
            if (TryFieldNonIdentity(field, table, "ml_name", value, out translated)) return true;
        return false;
    }

    private static bool IsFormattedNumber(string text, bool rejectLeadingZero = false)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 12) return false;
        if (rejectLeadingZero && text.Length > 1 && text[0] == '0') return false;
        int comma = text.IndexOf(',');
        if (comma == 0 || comma > 3) return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (comma >= 0 && (text.Length - i) % 4 == 0)
            {
                if (text[i] != ',') return false;
            }
            else if (text[i] is < '0' or > '9') return false;
        }
        return true;
    }

    // Split "{1:#,0}{2}" even when the second item starts with digits (e.g., "50010連プレミアムガチャチケット").
    private static bool TrySplitConvertedSecond(string value, UiTextLookup.FieldLookup field, Func<string, string> ui,
        out string num, out string sep, out string koItem)
    {
        num = sep = koItem = null;
        if (string.IsNullOrEmpty(value) || value.Length < 2) return false;
        int maxDigits = 0;
        while (maxDigits < value.Length && maxDigits < 12 && (value[maxDigits] is >= '0' and <= '9' or ','))
            maxDigits++;
        if (maxDigits == 0) return false;

        // First try with explicit separator right after the full numeric run.
        int sepEnd = maxDigits;
        while (sepEnd < value.Length && value[sepEnd] is ' ' or '　' or '、' or ',' or '\r' or '\n')
            sepEnd++;
        if (sepEnd > maxDigits && sepEnd < value.Length)
        {
            string n = value[..maxDigits];
            string s = value[maxDigits..sepEnd];
            string rawItem = value[sepEnd..];
            if (IsFormattedNumber(n))
            {
                string ko = TranslateItemOrCurrency(rawItem, field, ui);
                if (ko != rawItem)
                {
                    num = n; sep = s; koItem = ko;
                    return true;
                }
            }
        }

        // Otherwise try candidate numeric boundaries (longest valid formatted number down to 1)
        // so numeric item prefixes like "10連..." are not swallowed by the quantity.
        for (int cut = maxDigits; cut >= 1; cut--)
        {
            if (cut >= value.Length) continue;
            string n = value[..cut];
            if (!IsFormattedNumber(n)) continue;
            string rawItem = value[cut..];
            string ko = TranslateItemOrCurrency(rawItem, field, ui);
            if (ko != rawItem)
            {
                num = n; sep = ""; koItem = ko;
                return true;
            }
        }
        return false;
    }

    private static string TranslateConvertedSecond(string value, UiTextLookup.FieldLookup field, Func<string, string> ui) =>
        TrySplitConvertedSecond(value, field, ui, out var num, out var sep, out var koItem)
            ? num + sep + koItem
            : value;

    private static string TranslateShopProduct(string value, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 180) return value;
        if (TryFieldNonIdentity(field, "slim_mShopProducts", "ml_name", value, out var ko)) return ko;
        return TranslateItemOrCurrency(value, field, ui);
    }

    private static string TranslateSkillName(string value, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 180) return value;
        if (TryFieldNonIdentity(field, "mActiveSkills", "ml_name1", value, out var a1)) return a1;
        if (TryFieldNonIdentity(field, "mActiveSkills", "ml_name2", value, out var a2)) return a2;
        if (TryFieldNonIdentity(field, "mPassiveSkills", "ml_name", value, out var p)) return p;
        string u = ui?.Invoke(value);
        return !string.IsNullOrEmpty(u) && u != value ? u : value;
    }

    private static string TranslateElement(string value, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        if (string.IsNullOrEmpty(value)) return value;
        string exact = value switch
        {
            "火" or "炎" => "불",
            "水" => "물",
            "風" => "바람",
            "雷" => "번개",
            "物理" => "물리",
            "紅" => "홍",
            "蒼" => "창",
            "翠" => "취",
            "赤" => "적",
            "青" => "청",
            "緑" => "녹",
            "白" => "백",
            "黒" => "흑",
            "無" => "무",
            _ => null
        };
        if (exact != null) return exact;
        if (TryFieldNonIdentity(field, "mTextConfig", "ml_value", value, out var tc)) return tc;
        string u = ui?.Invoke(value);
        return !string.IsNullOrEmpty(u) && u != value ? u : value;
    }

    private static readonly Regex EventRankReward = new(
        @"\Aイベント\[(?<title>[^\[\]\r\n]{1,120})\]の(?<scope>全体順位|個人順位|ギルド順位)(?:Tier(?<tier>[1-9][0-9]{0,2})|(?<rank>(?:[1-9][0-9]{0,2}(?:,[0-9]{3})*|[1-9][0-9]{0,8}))位)(?<reward>報酬)?\z");

    internal static bool TryTranslateEventRank(string value, UiTextLookup.FieldLookup field, out string translated, bool allowRewardSuffix = true)
    {
        translated = null;
        if (field == null || string.IsNullOrEmpty(value) || !value.StartsWith("イベント[", StringComparison.Ordinal))
            return false;
        var m = EventRankReward.Match(value);
        if (!m.Success) return false;
        if (!allowRewardSuffix && m.Groups["reward"].Success) return false;
        if (!TryFieldNonIdentity(field, "mEvents", "ml_title", m.Groups["title"].Value, out var koTitle))
            return false;
        string scope = m.Groups["scope"].Value switch
        {
            "全体順位" => "전체 순위",
            "個人順位" => "개인 순위",
            "ギルド順位" => "길드 순위",
            _ => null
        };
        if (scope == null) return false;
        string tierOrRank = m.Groups["tier"].Success ? "Tier" + m.Groups["tier"].Value : m.Groups["rank"].Value + "위";
        string suffix = m.Groups["reward"].Success ? " 보상" : "";
        translated = $"이벤트 [{koTitle}] {scope} {tierOrRank}{suffix}";
        return true;
    }

    private static string TranslateQuestOrEvent(string value, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 180) return value;
        if (TryTranslateEventRank(value, field, out var eventRank, allowRewardSuffix: false)) return eventRank;
        foreach (string table in QuestTables)
        {
            string col = table is "mEvents" or "mNovels" or "mIntermissionNovels" ? "ml_title" : "ml_name";
            if (TryFieldNonIdentity(field, table, col, value, out var ko)) return ko;
        }
        if (TryFieldNonIdentity(field, "mTextConfig", "ml_value", value, out var tc)) return tc;
        string u = ui?.Invoke(value);
        return !string.IsNullOrEmpty(u) && u != value ? u : value;
    }

    private static string TranslateEquipmentOrUnit(string value, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 240) return value;
        if (value.Contains('\n'))
        {
            string nl = value.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var lines = value.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string next = TranslateEquipmentLine(lines[i], field, ui);
                if (next == lines[i]) continue;
                lines[i] = next;
                changed = true;
            }
            return changed ? string.Join(nl, lines) : value;
        }
        return TranslateEquipmentLine(value, field, ui);
    }

    private static string TranslateEquipmentLine(string line, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        int sep = line.IndexOf('：');
        if (sep > 0 && sep + 1 < line.Length && line.IndexOf('：', sep + 1) < 0)
        {
            string left = TranslateFromTables(line[..sep], EquipTables, field, ui);
            string right = TranslateFromTables(line[(sep + 1)..], EquipTables, field, ui);
            return left + "：" + right;
        }
        return TranslateFromTables(line, EquipTables, field, ui);
    }

    private static string TranslatePeriodValue(string value, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 120) return value;
        var cal = CalendarDate.Match(value);
        if (cal.Success)
            return $"{cal.Groups["y"].Value}년 {cal.Groups["m"].Value}월 {cal.Groups["d"].Value}일{cal.Groups["time"].Value}"
                + (cal.Groups["until"].Success ? "까지" : "");
        var sm = ShortMonthDate.Match(value);
        if (sm.Success)
        {
            string probe = sm.Groups["t"].Success
                ? $"2000/{sm.Groups["m"].Value}/{sm.Groups["d"].Value} {sm.Groups["t"].Value}"
                : $"2000/{sm.Groups["m"].Value}/{sm.Groups["d"].Value}";
            if (DateTime.TryParseExact(probe, new[] { "yyyy/M/d", "yyyy/M/d HH:mm", "yyyy/M/d H:mm" },
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _))
                return sm.Groups["t"].Success
                    ? $"{sm.Groups["m"].Value}월 {sm.Groups["d"].Value}일 {sm.Groups["t"].Value}"
                    : $"{sm.Groups["m"].Value}월 {sm.Groups["d"].Value}일";
        }
        string cu = TranslateCountUnit(value);
        if (cu != value) return cu;
        if (TryFieldNonIdentity(field, "mTextConfig", "ml_value", value, out var tc)) return tc;
        string u = ui?.Invoke(value);
        return !string.IsNullOrEmpty(u) && u != value ? u : value;
    }

    private static string TranslateUnitOrSubunit(string value, UiTextLookup.FieldLookup field)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 120) return value;
        if (TryFieldNonIdentity(field, "mUnits", "ml_name", value, out var u)) return u;
        if (TryFieldNonIdentity(field, "mSubunits", "ml_name", value, out var su)) return su;
        return value;
    }

    private static string TranslateKindOrUi(string value, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 120) return value;
        if (TryFieldNonIdentity(field, "mTextConfig", "ml_value", value, out var tc)) return tc;
        string u = ui?.Invoke(value);
        return !string.IsNullOrEmpty(u) && u != value ? u : value;
    }

    internal static string Resolve(string template, string token, string value,
        UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        if (string.IsNullOrEmpty(template) || string.IsNullOrEmpty(value)) return value;
        if (template.Contains('\r'))
            template = template.Replace("\r\n", "\n", StringComparison.Ordinal);

        return template switch
        {
            // P0: Present Box & red-text critical popups
            "以下の贈り物を受け取りました。\n<color=#fb293d>一部の贈り物は{0}受け取れませんでした。</color>" when token == "{0}" =>
                TranslateTextConfig(value, field),

            "{0}×{1:#,0}に変換" when token == "{0}" =>
                TranslateItemOrCurrency(value, field, ui),

            "{0}×{1:#,0}{2}×{3:#,0}に変換" => token switch
            {
                "{0}" => TranslateItemOrCurrency(value, field, ui),
                "{1:#,0}{2}" => TranslateConvertedSecond(value, field, ui),
                _ => value
            },

            "<color=#fb293d>{0}</color> を <color=#fb293d>{1}{2}</color> 消費して\n<color=#fb293d>{3}回</color> 引きますか？"
            or "<color=#fb293d>{0}</color> が不足しています。\n<color=#fb293d>{1}{2}</color> の <color=#fb293d>{0}</color> が必要です。"
            or "<color=#fb293d>{0}</color> が不足しています\n<color=#fb293d>{1}{2}</color> の <color=#fb293d>{0}</color> が必要です" => token switch
            {
                "{0}" => TranslateItemOrCurrency(value, field, ui),
                "{1}{2}" => TranslateCountUnit(value),
                _ => value
            },

            "<color=#fb293d>{0}</color> が不足しているため\nこのクエストには出撃できません"
            or "{0}が足りません" when token == "{0}" =>
                TranslateItemOrCurrency(value, field, ui),

            "<color=#fb293d>{0} が {1} 不足しています</color>"
            or "{0} {1} を消費して再戦しますか？" => token switch
            {
                "{0}" => TranslateItemOrCurrency(value, field, ui),
                "{1}" => TranslateCountUnit(value),
                _ => value
            },

            "利用期限の迫った有償藝晶石があります。\n\n<color=#fb293d>{0:MM月dd日 HH時mm分}に消失しますのでご注意ください。</color>"
                when token == "{0:MM月dd日 HH時mm分}" =>
                TranslatePaidStoneDate(value),

            // P1: Material conversion, skill enhance, recovery, shop, atelier
            "{0}×{1}を{2}×{3}に変換しますか？"
            or "{0}×{1}を{2}×{3}に変換しました。" when token is "{0}" or "{2}" =>
                TranslateItemOrCurrency(value, field, ui),

            "{0}×{1}と銀貨を使用して特技強化を実行しますか？"
            or "{0}を{1}個消費して\n挑戦回数を1回復しますか？"
            or "{0}を{1}個使用して"
            or "「{0}」を {1} 個消費" when token == "{0}" =>
                TranslateItemOrCurrency(value, field, ui),

            "{0}ができました。藝術家が「調子UP」\n状態だと完成品を2倍獲得できます。" when token == "{0}" =>
                TranslateAtelierProduct(value, field, ui),

            "{0}を購入しますか？"
            or "{0}を購入しました。"
            or "{0}を購入しました。\n藝晶石980個を受取りました。\n\n※デイリー特典は翌日ログインから受取れます。"
            or "【{0}】 が購入できるようになりました" when token == "{0}" =>
                TranslateShopProduct(value, field, ui),

            // P1: Skills, elements, weekly reset
            "スキル「{0}」開放" when token == "{0}" =>
                TranslateSkillName(value, field, ui),

            "{0}属性のボーナス"
            or "{0}属性の藝術家"
            or "{0}属性の藝術家はいません"
            or "{0}属性の総マスターポイント" when token == "{0}" =>
                TranslateElement(value, field, ui),

            "挑戦回数は 毎週{0}曜日 {1:HH:mm} にリセットされます。" when token == "{0}" =>
                TranslateTextConfig(value, field),

            // P1: Equipment / party replacement
            "{0}を以下と入れ替えますか？\n\n{1}" when token is "{0}" or "{1}" =>
                TranslateEquipmentOrUnit(value, field, ui),

            "{0}の装備品を以下と入れ替えますか？\n\n{1}：{2}" when token is "{0}" or "{1}" or "{2}" =>
                TranslateEquipmentOrUnit(value, field, ui),

            // P1: Quests, unlocks, events, affinity, campaigns
            "{0}をクリアする必要があります。"
            or "{0}のクリアが必要です"
            or "{0}をクリア"
            or "ギルド機能はメインストーリー\n{0}をクリアすると開放されます。"
            or "{0}のNormalクエストをすべてクリアで開放"
            or "{0}のHardクエストをすべてクリアで開放" when token == "{0}" =>
                TranslateQuestOrEvent(value, field, ui),

            "{0}「{1}」をクリア" when token is "{0}" or "{1}" =>
                TranslateQuestOrEvent(value, field, ui),

            "{0}の親密度が{1}以上必要" when token == "{0}" =>
                TranslateUnitOrSubunit(value, field),

            "{0}キャンペーン中"
            or "お気に入りに設定する{0}を選択してください"
            or "回想する{0}を選択してください"
            or "使用不可の{0}が含まれているため編成が解除されました。" when token == "{0}" =>
                TranslateKindOrUi(value, field, ui),

            "{0}報酬" when token == "{0}" =>
                TranslateQuestOrEvent(value, field, ui),

            "{0} {1:#,0}{2} 達成報酬" => token switch
            {
                "{0}" => TranslateQuestOrEvent(value, field, ui),
                "{1:#,0}{2}" => TranslateCountUnit(value),
                _ => value
            },

            // P1: Periods, countdowns, unconfirmed multi-battle result, skill turns
            "あと{0}{1}" when token == "{0}{1}" =>
                TranslatePeriodValue(value, field, ui),

            "あと {0}"
            or "{0}まで"
            or "{0}以降に解放"
            or "開催期間：{0}"
            or "イベント開催期間：{0}"
            or "報酬受取期間：{0}" when token == "{0}" =>
                TranslatePeriodValue(value, field, ui),

            "{0}{1}回目" when token == "{0}{1}" =>
                TranslateRepeatPrefix(value, field, ui),

            "{0}に実行した\n\r{1}の結果が未確認です\n\r結果を確認します" => token switch
            {
                "{0}" => TranslatePeriodValue(value, field, ui),
                "{1}" => TranslateQuestOrEvent(value, field, ui),
                _ => value
            },

            "{0}\n<color=#ffa800ff>必要ターン : {1}</color>" when token == "{0}" =>
                TranslateSkillOrQuest(value, field, ui),

            _ => value
        };
    }

    private static string TranslateRepeatPrefix(string value, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        var m = RepeatCountFallback.Match(value + "回目");
        if (!m.Success) return value;
        string prefix = m.Groups["prefix"].Value;
        string ko = TranslateKindOrUi(prefix, field, ui);
        return ko != prefix ? ko + m.Groups["num"].Value : value;
    }

    private static string TranslateSkillOrQuest(string value, UiTextLookup.FieldLookup field, Func<string, string> ui)
    {
        string sk = TranslateSkillName(value, field, ui);
        return sk != value ? sk : TranslateQuestOrEvent(value, field, ui);
    }

    internal static bool TryFallback(string original, UiTextLookup.FieldLookup field,
        Func<string, string> ui, out string translated)
    {
        translated = null;
        if (string.IsNullOrEmpty(original) || original.Length > 400) return false;
        Match m;

        // Keep player/guild names verbatim even after matcher expiry (before DisplayTemplates).
        if (original.Contains("フォロー", StringComparison.Ordinal) ||
            original.Contains("加入", StringComparison.Ordinal) ||
            original.Contains("勧誘", StringComparison.Ordinal) ||
            original.Contains("ギルド", StringComparison.Ordinal) ||
            original.Contains("リーダー", StringComparison.Ordinal))
        {
            foreach (var (pattern, format) in PlayerGuildProtected)
            {
                if ((m = pattern.Match(original)).Success)
                {
                    translated = format(m);
                    return true;
                }
            }
        }

        if (original.StartsWith("以下の贈り物を受け取りました。", StringComparison.Ordinal) &&
            (m = PresentIncompleteFallback.Match(original)).Success)
        {
            string reason = TranslateTextConfig(m.Groups["reason"].Value, field);
            string nl = m.Groups["nl"].Value;
            translated = $"다음 선물을 수령했습니다.{nl}<color=#fb293d>일부 선물은 {reason} 수령하지 못했습니다.</color>";
            return true;
        }

        if (original.StartsWith("<color=#fb293d>", StringComparison.Ordinal))
        {
            if ((m = GachaConfirmFallback.Match(original)).Success)
            {
                string item = TranslateItemOrCurrency(m.Groups["item"].Value, field, ui);
                string amount = TranslateCountUnit(m.Groups["amount"].Value);
                string nl = m.Groups["nl"].Value;
                translated = $"<color=#fb293d>{item}</color>을(를) <color=#fb293d>{amount}</color> 소모하여{nl}<color=#fb293d>{m.Groups["count"].Value}회</color> 뽑으시겠습니까?";
                return true;
            }
            if ((m = GachaLackFallback.Match(original)).Success)
            {
                string item = TranslateItemOrCurrency(m.Groups["item"].Value, field, ui);
                string amount = TranslateCountUnit(m.Groups["amount"].Value);
                string nl = m.Groups["nl"].Value;
                bool hasDot = m.Groups["dot"].Length > 0;
                translated = hasDot
                    ? $"<color=#fb293d>{item}</color>이(가) 부족합니다.{nl}<color=#fb293d>{amount}</color>의 <color=#fb293d>{item}</color>이(가) 필요합니다."
                    : $"<color=#fb293d>{item}</color> 부족{nl}<color=#fb293d>{amount}</color> 필요: <color=#fb293d>{item}</color>";
                return true;
            }
            if ((m = QuestShortageRedFallback.Match(original)).Success)
            {
                string item = TranslateItemOrCurrency(m.Groups["item"].Value, field, ui);
                string amount = TranslateCountUnit(m.Groups["amount"].Value);
                translated = $"<color=#fb293d>{item}이(가) {amount} 부족합니다</color>";
                return true;
            }
            if ((m = QuestDeployShortageFallback.Match(original)).Success)
            {
                string item = TranslateItemOrCurrency(m.Groups["item"].Value, field, ui);
                string nl = m.Groups["nl"].Value;
                translated = $"<color=#fb293d>{item}</color>이(가) 부족하여{nl}이 퀘스트에는 출격할 수 없습니다";
                return true;
            }
        }

        if (original.StartsWith("利用期限の迫った有償藝晶石があります。", StringComparison.Ordinal) &&
            (m = PaidStoneExpireFallback.Match(original)).Success)
        {
            string nl = m.Groups["nl"].Value;
            translated = $"사용 기한이 다가오는 유료 예정석이 있습니다.{nl}{nl}<color=#fb293d>{m.Groups["m"].Value}월 {m.Groups["d"].Value}일 {m.Groups["h"].Value}시 {m.Groups["min"].Value}분에 소멸하므로 주의해 주세요.</color>";
            return true;
        }

        if (original.StartsWith("挑戦回数は 毎週", StringComparison.Ordinal) &&
            (m = WeeklyResetFallback.Match(original)).Success)
        {
            string day = TranslateTextConfig(m.Groups["day"].Value, field);
            translated = $"도전 횟수는 매주 {day}요일 {m.Groups["time"].Value}에 초기화됩니다.";
            return true;
        }

        if (original.Contains("属性の", StringComparison.Ordinal) &&
            (m = ElementAttrFallback.Match(original)).Success)
        {
            string el = TranslateElement(m.Groups["el"].Value, field, ui);
            string suffix = m.Groups["rest"].Value switch
            {
                "ボーナス" => " 속성 보너스",
                "藝術家" => " 속성 예술가",
                "藝術家はいません" => " 속성 예술가가 없습니다",
                "総マスターポイント" => " 속성의 총 마스터 포인트",
                _ => null
            };
            if (suffix != null)
            {
                translated = el + suffix;
                return true;
            }
        }

        if (original.EndsWith("に変換", StringComparison.Ordinal) && original.Contains('×'))
        {
            if ((m = PresentConvertedTwoHead.Match(original)).Success &&
                TrySplitConvertedSecond(m.Groups["mid"].Value, field, ui, out var n1, out var sep, out var i2))
            {
                string i1 = TranslateItemOrCurrency(m.Groups["i1"].Value, field, ui);
                translated = $"{i1}×{n1}{sep}{i2}×{m.Groups["n2"].Value}(으)로 변환";
                return true;
            }
            if ((m = PresentConvertedOneFallback.Match(original)).Success)
            {
                string i1 = TranslateItemOrCurrency(m.Groups["i1"].Value, field, ui);
                translated = $"{i1}×{m.Groups["n1"].Value}(으)로 변환";
                return true;
            }
        }

        if (original.Contains("を以下と入れ替えますか？", StringComparison.Ordinal))
        {
            if ((m = EquipReplaceDetailFallback.Match(original)).Success)
            {
                string unit = TranslateEquipmentOrUnit(m.Groups["unit"].Value, field, ui);
                string body = TranslateEquipmentOrUnit(m.Groups["body_lines"].Value, field, ui);
                string nl = m.Groups["nl"].Value;
                translated = $"{unit}의 장비를 다음과 교체하시겠습니까?{nl}{nl}{body}";
                return true;
            }
            if ((m = EquipReplaceSimpleFallback.Match(original)).Success &&
                !m.Groups["left"].Value.EndsWith("の装備品", StringComparison.Ordinal))
            {
                string left = TranslateEquipmentOrUnit(m.Groups["left"].Value, field, ui);
                string right = TranslateEquipmentOrUnit(m.Groups["right"].Value, field, ui);
                string nl = m.Groups["nl"].Value;
                translated = $"{left}을(를) 다음과 교체하시겠습니까?{nl}{nl}{right}";
                return true;
            }
        }

        if (original.EndsWith(" 達成報酬", StringComparison.Ordinal) &&
            (m = AchievementRewardFallback.Match(original)).Success)
        {
            string name = TranslateQuestOrEvent(m.Groups["name"].Value, field, ui);
            string amount = TranslateCountUnit(m.Groups["amount"].Value);
            translated = $"{name} {amount} 달성 보상";
            return true;
        }

        if (original.EndsWith("不足しています", StringComparison.Ordinal) &&
            (m = QuestShortageBareFallback.Match(original)).Success)
        {
            string rawItem = m.Groups["item"].Value;
            string item = TranslateItemOrCurrency(rawItem, field, ui);
            if (item == rawItem && rawItem is not ("AP" or "BP")) return false;
            string amount = TranslateCountUnit(m.Groups["amount"].Value);
            translated = $"{item}이(가) {amount} 부족합니다";
            return true;
        }

        if (original.StartsWith("ボスクエスト", StringComparison.Ordinal) &&
            (m = BossQuestDifficultyFallback.Match(original)).Success)
        {
            string diff = m.Groups["diff"].Value;
            translated = original.Contains('{')
                ? $"보스 퀘스트 {{{diff}}}을 클리어해야 합니다."
                : $"보스 퀘스트 {diff}을(를) 클리어해야 합니다.";
            return true;
        }

        if (original.Contains("ができました。藝術家が「調子UP」", StringComparison.Ordinal) &&
            (m = AtelierCompleteFallback.Match(original)).Success &&
            TryTranslateAtelierProductStrict(m.Groups["art"].Value, field, out string art))
        {
            string nl = m.Groups["nl"].Value;
            translated = $"{art}이(가) 완성되었습니다. 예술가가 「컨디션 UP」{nl}상태라면 완성품을 2배로 획득할 수 있습니다.";
            return true;
        }

        if (original.StartsWith("ゲームデータの一括ダウンロードができます。", StringComparison.Ordinal) &&
            (m = BulkDownloadFallback.Match(original)).Success)
        {
            string nl = m.Groups["nl"].Value;
            string size = m.Groups["size"].Value;
            string unit = m.Groups["unit"].Value;
            string sep = m.Groups["sep"].Value;
            string close = m.Groups["close"].Value;
            string wifiLine = m.Groups["wifi"].Value == "Wi-Fi接続環境下"
                ? "※Wi-Fi에 연결된 환경에서 실행하는 것을 권장합니다."
                : "※WiFi 환경에서 실행할 것을 권장합니다.";
            translated = $"게임 데이터를 일괄 다운로드할 수 있습니다.{nl}다운로드하시겠습니까?{nl}（{size} {unit}）{nl}{sep}{wifiLine}{nl}※일괄 다운로드를 하면 일부 로딩이 빨라집니다.{close}";
            return true;
        }

        if (TryCompactUnlock(original, field, out translated))
            return true;

        if (original.EndsWith("回目", StringComparison.Ordinal) &&
            (m = RepeatCountFallback.Match(original)).Success)
        {
            string prefix = m.Groups["prefix"].Value;
            string ko = TranslateKindOrUi(prefix, field, ui);
            if (ko != prefix)
            {
                translated = $"{ko}{m.Groups["num"].Value}회째";
                return true;
            }
        }

        return false;
    }

    internal static bool TryCompactUnlock(string original, UiTextLookup.FieldLookup field, out string translated)
    {
        translated = null;
        if (field == null || string.IsNullOrEmpty(original) || original.Length > 80 ||
            !original.EndsWith("個で解放", StringComparison.Ordinal) ||
            original.Contains(' ') || original.Contains('　') ||
            !CompactUnlockFallback.IsMatch(original))
            return false;

        string stem = original[..^"個で解放".Length];
        int digitsStart = stem.Length;
        while (digitsStart > 0 && (stem[digitsStart - 1] is >= '0' and <= '9' or ','))
            digitsStart--;

        string matchedKo = null;
        string matchedCount = null;
        for (int cut = digitsStart; cut < stem.Length; cut++)
        {
            if (cut == 0) continue;
            string count = stem[cut..];
            if (count.Length > 8 || !IsFormattedNumber(count, rejectLeadingZero: true)) continue;
            string rawName = stem[..cut];
            string koName = null;
            if (TryFieldNonIdentity(field, "mCurrencies", "ml_name", rawName, out var c)) koName = c;
            else if (TryFieldNonIdentity(field, "mItems", "ml_name", rawName, out var it)) koName = it;
            if (koName == null) continue;
            if (matchedKo != null) return false; // Ambiguous numeric suffix split
            matchedKo = koName;
            matchedCount = count;
        }
        if (matchedKo == null) return false;
        translated = $"{matchedKo} {matchedCount}개로 해제";
        return true;
    }
}
