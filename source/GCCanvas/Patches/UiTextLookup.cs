using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GCCanvas.Services;

namespace GCCanvas.Patches;

internal enum ItemLabelMode { Exact, ReceiptRarity, QuantitySuffix, SubUnitRoots }

// Exact lookup remains first. These complete labels were observed in Native UI;
// no substring translation, hierarchy selectors, or general template parser.
internal static class UiTextLookup
{
    private static readonly (Regex Pattern, string Key)[] Counters = {
        (new Regex(@"^第([0-9]{1,3})章$"), "第{0}章"),
        (new Regex(@"^シーズン([0-9]{1,3})$"), "シーズン{0}"),
        (new Regex(@"^現在[：:]\s*([0-9]{1,3})周目フロア([0-9]{1,3})$"), "現在：{0}周目フロア{1}"),
        (new Regex(@"^([0-9]{1,3})箱目$"), "{0}箱目"),
        (new Regex(@"^ボックス[：:]\s*([0-9]{1,3})箱目$"), "ボックス：{0}箱目"),
        (new Regex(@"^([0-9]{1,3})回[ 　]*創作完了$"), "{0}回 創作完了"),
        (new Regex(@"^([0-9]{1,3})回開封$"), "{0}回開封"),
        (new Regex(@"^あと([0-9]{1,3})日$"), "あと{0}日"),
        (new Regex(@"^あと([0-9]{1,4})回$"), "あと{0}回"),
        (new Regex(@"^あと([0-9]{1,4})/([0-9]{1,4})回$"), "あと{0}/{1}回"),
        (new Regex(@"^本日あと([0-9]{1,4})回$"), "本日あと{0}回"),
        (new Regex(@"^あと([0-9]{1,9}|[0-9]{1,3}(?:,[0-9]{3}){1,2})$"), "あと{0}"),
        (new Regex(@"^あと([0-9]{1,3}:[0-9]{2}:[0-9]{2})$"), "あと{0}"),
        (new Regex(@"^([0-9]{1,3})ターン$"), "{0}ターン"),
        (new Regex(@"^([0-9]{1,4})日目$"), "{0}日目"),
        (new Regex(@"^([0-9]{1,6}|[0-9]{1,3},[0-9]{3})/月$"), "{0}/月"),
    };

    // Bounded shop / exchange / coupon / period / limit formats from PC global-metadata.
    // Every rule anchors the full string (\A...\z) and never performs arbitrary substring replacement.
    private static readonly Regex ShopPercentOffCap = new(@"\A(?<pct>[0-9]{1,3})%OFF\(上限金額(?<cap>[0-9,]{1,12})pt\)\z");
    private static readonly Regex ShopPointOffCap = new(@"\A(?<amt>[0-9,]{1,12})pt\(上限金額(?<cap>[0-9,]{1,12})pt\)\z");
    private static readonly Regex ShopSaveAmount = new(@"\A(?<amt>[0-9,]{1,12}(?:pt|円|個)?)お得[!！]\z");
    private static readonly Regex ShopAvailableCoupons = new(@"\A利用可能なクーポン(?<cnt>[0-9,]{1,6})件\z");
    private static readonly Regex ShopPointUsable = new(@"\A(?<amt>[0-9,]{1,12})\s*pt利用可能\z");
    private static readonly Regex ShopFirstComeCount = new(@"\A先着ご利用可能回数[：:]\s*(?<cnt>[0-9,]{1,9})\s*回\z");
    private static readonly Regex ShopUpperLimit = new(@"\A上限[：:]\s*(?<val>[0-9,]{1,12})(?<unit>pt|個|回|体|人|枚)?\z");
    private static readonly Regex ShopGrPointBonus = new(@"\A\+<b>(?<val>[0-9,]{1,12})</b>\s*GRポイント\z");
    private static readonly Regex ShopGamesRankBonus = new(@"\AGAMESランク特典・<b>(?<val>[^<>\r\n]{1,40})</b>\z");
    private static readonly Regex ShopCouponMinSpend = new(@"\A<color=(?<c>#[0-9a-fA-F]{6,8})>・(?<amt>[0-9,]{1,12})pt以上ご購入の場合</color>\z");
    private static readonly Regex ShopCouponPerPerson = new(@"\A<color=(?<c>#[0-9a-fA-F]{6,8})>・お一人様(?<cnt>[0-9,]{1,6})回限り</color>\z");
    private static readonly Regex ShopCouponFirstCome = new(@"\A<color=(?<c>#[0-9a-fA-F]{6,8})>・先着ご利用可能回数[：:]\s*(?<cnt>[0-9,]{1,9})\s*回</color>\z");
    private static readonly Regex ShopBracketPeriod = new(@"\A【期間\s*[:：]\s*(?<date>[^\]】\r\n]{4,40})まで】\z");
    private static readonly Regex ShopLabeledDeadline = new(@"\A(?<label>使用期限|受取期間|受け取り期間|開封期限|開催期間|購入期限|販売期間)\s*[:：]?\s*(?<date>[0-9]{2,4}/[0-9]{1,2}/[0-9]{1,2}(?: [0-9]{2}:[0-9]{2})?(?:\s*[~～\-]\s*[0-9]{2,4}/[0-9]{1,2}/[0-9]{1,2}(?: [0-9]{2}:[0-9]{2})?)?)(?<until>\s*まで)?\z");
    private static readonly Regex ShopLabeledRemaining = new(@"\A(?<label>受取期間|受け取り期間|購入期限|販売終了まで|終了まで)\s*残り\s*(?<n1>[0-9]{1,4})(?<u1>日|時間|分|秒)(?:(?<n2>[0-9]{1,2})(?<u2>時間|分|秒))?\z");
    private static readonly Regex RemainingTime = new(@"\A(?:残り\s*|あと[ \u3000]*)(?<n1>[0-9]{1,4})(?<u1>日|時間|分|秒)(?:(?<n2>[0-9]{1,2})(?<u2>時間|分|秒))?\z");
    private static readonly Regex ShopUpdateAt = new(@"\A(?<date>[0-9]{2,4}/[0-9]{1,2}/[0-9]{1,2}\s+[0-9]{2}:[0-9]{2})に更新\z");
    private static readonly Regex ShopPerPeriod = new(@"\A(?<cnt>[0-9,]{1,6})/(?<unit>日|週)\z");
    private static readonly Regex ShopDailyCount = new(@"\A毎日(?<cnt>[0-9,]{1,6})回\z");
    private static readonly Regex ShopDurationSpan = new(@"\A(?<cnt>[0-9]{1,3})(?<unit>か月|週間)\z");
    private static readonly Regex ShopStyledDays = new(@"\A<voffset=-0\.09em><size=130%><color=#F64873>(?<days>[0-9]{1,4})</color></size></voffset>日\z");
    private static readonly Regex ShopShortDateUntil = new(@"\A(?<date>[0-9]{1,2}/[0-9]{1,2}\s+[0-9]{2}:[0-9]{2})\s*まで\z");
    private static readonly Regex ShopOwnedCount = new(@"\A所持数\s*[：:]?\s*(?<cnt>[0-9,]{1,12})\z");
    private static readonly Regex ShopValidUpTo = new(@"\A(?<cnt>[0-9,]{1,6})(?<unit>個|体|人)まで有効\z");
    private static readonly Regex ShopDupUpTo = new(@"\A\(重複(?<cnt>[0-9,]{1,6})(?<unit>個|体|人)まで\)\z");
    private static readonly Regex ShopFirstDiscountPrefix = new(@"\A初回割引価格\s+(?<rest>[0-9,]{1,12}\s*(?:pt|Pt|円)?)\z");
    private static readonly Regex ShopFreeTrialPrefix = new(@"\A無料トライアル\s*/\s*(?<rest>[0-9]{1,3})(?<unit>日|週間|か月)\z");
    // Keep transaction slots intact until every required name can be resolved.
    // A recognized sentence with an unknown slot must not fall through to
    // a generic suffix template or line-by-line translation.
    private const string Slot = @"[^\r\n]{1,180}";
    private static readonly Regex Purchase = new(@"\A(?:(?<cost>" + Slot + @")で(?<nl>\r?\n))?(?<item>" + Slot + @")を購入しますか[？?]\z");
    private static readonly Regex Exchange = new(@"\A(?:(?<cost>" + Slot + @")を(?<nl>\r?\n))?(?<item>" + Slot + @")に交換しますか[？?]\z");
    private static readonly Regex ExchangeFor = new(@"\A(?<item>" + Slot + @")と交換します。(?<nl>\r?\n)よろしいですか[？?]\z");
    private static readonly Regex MaterialExchange = new(
        @"\A(?<cost>" + Slot + @")で(?<first>\r?\n)(?<item>" + Slot + @")と交換します。(?<second>\r?\n)よろしいですか[？?]\z");
    private static readonly Regex Shortage = new(@"\A(?<exchange>交換に)?必要な「(?<cost>" + Slot + @")」(?<short>が不足しています|が足りません)?。?\z");
    private const string Amount = @"(?:[0-9]{1,12}|[0-9]{1,3}(?:,[0-9]{3}){1,3})";
    private static readonly Regex Quantity = new(@"\A(?<item>[^\r\n]{1,180}?)(?<amount>[ 　]*[×x][ 　]*" + Amount + @")\z");
    private static readonly Regex TypedQuantity = new(@"\A(?:[ 　]*×[ 　]*|[ 　]+x[ 　]+)" + Amount + @"\z");
    private const string ColorOpen = @"<(?:color=(?:[a-zA-Z]{1,16}|#[a-fA-F0-9]{3,8})|#[a-fA-F0-9]{3,8})>";
    private static readonly Regex Colored = new(@"\A" + ColorOpen + @"(?<body>[^<>]+)</color>\z", RegexOptions.IgnoreCase);
    private static readonly Regex MaterialAmount = new(
        @"(?:×[ 　]*" + Amount + "|" + ColorOpen + "×[ 　]*" + Amount + "</color>|×[ 　]*" +
        ColorOpen + Amount + @"</color>)\z", RegexOptions.IgnoreCase);

    // ExchangeMaterialConfirmPopup can color the whole slot or the name and count
    // separately. Replace only the name so the original markup and quantity survive.
    private static string MaterialLabel(string slot, FieldLookup field)
    {
        var outer = Colored.Match(slot).Groups["body"];
        string body = outer.Success ? outer.Value : slot;
        var amount = MaterialAmount.Match(body);
        if (!amount.Success) return null;
        string name = body[..amount.Index].TrimEnd(' ', '　');
        var inner = Colored.Match(name).Groups["body"];
        string key = inner.Success ? inner.Value : name;
        if (key.Length == 0 || key.Contains('<') || key.Contains('>')) return null;
        // Korean item names also use U+30FB as punctuation. Ignore it only for
        // script detection, never when looking up or rendering the exact name.
        if (IsKoreanLabel(key.Replace('・', '·'))) return slot;
        if (field == null || !field("mItems", "ml_name", key, out var translated) ||
            string.IsNullOrEmpty(translated) || translated == key) return null;
        int start = outer.Index + inner.Index;
        return slot[..start] + translated + slot[(start + key.Length)..];
    }

    internal static bool MatchShop(string text, Func<string,bool,string> lookup, out string result, FieldLookup field = null)
    {
        result = null;
        if (string.IsNullOrEmpty(text) || text.Length > 400) return false;
        string Name(string slot, bool cost = false)
        {
            var span = Colored.Match(slot);
            Group body = span.Groups["body"];
            string key = span.Success ? body.Value : slot;
            if (key.Contains('<') || key.Contains('>')) return null;
            string label = IsKoreanLabel(key) ? key : lookup?.Invoke(key, cost);
            if (string.IsNullOrEmpty(label)) return null;
            return span.Success ? slot[..body.Index] + label + slot[(body.Index + body.Length)..] : label;
        }

        const string done = "と交換しました", daily = "＜毎日＞";
        bool completed = text.EndsWith(done, StringComparison.Ordinal);
        bool pass = text.StartsWith(daily, StringComparison.Ordinal);
        if (completed || pass || text.Contains('×') || text.Contains('x'))
        {
            var count = Quantity.Match(completed ? text[..^done.Length] : pass ? text[daily.Length..] : text);
            if (count.Success)
            {
                string amount = count.Groups["amount"].Value;
                // In bare reward labels ASCII x must be a separate token, never the end of "Box".
                int x = amount.IndexOf('x');
                if (!completed && !pass && x >= 0 &&
                    (x == 0 || amount[x + 1] is not (' ' or '　'))) return false;
                string item = Name(count.Groups["item"].Value);
                if (item != null)
                {
                    if (completed) result = $"{item} {amount.TrimStart()} 교환 완료";
                    else if (pass) result = $"＜매일＞ {item} {amount.TrimStart()}";
                    else result = item + amount;
                }
                return completed || pass || result != null;
            }
        }
        if (text.Contains("必要な「", StringComparison.Ordinal) && Shortage.Match(text) is { Success:true } need)
        {
            string cost = Name(need.Groups["cost"].Value, true);
            if (cost == null) return true;
            result = (need.Groups["exchange"].Success ? "교환에 필요한 " : "필요한 ") + "「" + cost + "」";
            if (need.Groups["short"].Success)
            {
                string particle = TryGetHangulBatchim(cost, out var final, out _) ? (final ? "이" : "가") : "이(가)";
                result += particle + " 부족합니다.";
            }
            return true;
        }
        if (text[^1] is not ('？' or '?')) return false;
        if (text.Contains("と交換します。", StringComparison.Ordinal) && MaterialExchange.Match(text) is { Success: true } material)
        {
            string spent = MaterialLabel(material.Groups["cost"].Value, field);
            string received = MaterialLabel(material.Groups["item"].Value, field);
            if (spent != null && received != null)
                result = $"{spent} 소모{material.Groups["first"].Value}{received} 획득{material.Groups["second"].Value}교환하시겠습니까?";
            return true;
        }
        bool buy = text.Contains("を購入しますか", StringComparison.Ordinal);
        Match question = buy ? Purchase.Match(text) :
            text.Contains("に交換しますか", StringComparison.Ordinal) ? Exchange.Match(text) :
            text.Contains("と交換します。", StringComparison.Ordinal) ? ExchangeFor.Match(text) : Match.Empty;
        if (!question.Success) return false;
        string product = Name(question.Groups["item"].Value);
        if (product == null) return true;
        string line = question.Groups["nl"].Value;
        string prefix = "";
        if (question.Groups["cost"].Success)
        {
            string cost = Name(question.Groups["cost"].Value, true);
            if (cost == null) return true;
            prefix = cost + (buy ? ParticleEuroRo(cost) : ParticleEulReul(cost)) + line;
        }
        else if (line.Length != 0)
        {
            result = $"{product}{ParticleGwaWa(product)} 교환합니다.{line}진행하시겠습니까?";
            return true;
        }
        result = prefix + product + (buy ? ParticleEulReul(product) + " 구매하시겠습니까?" :
            ParticleEuroRo(product) + " 교환하시겠습니까?");
        return true;
    }

    internal delegate bool FieldLookup(string table, string field, string name, out string value);
    private static readonly Regex ReceiptRarity = new(@"\A(?<name>[^<>\r\n]{1,180})\(★(?<rarity>[0-9]+)\)\z");

    // Gc.ItemType values. Only known ItemMaster categories share mItems.
    internal static string ItemNameTable(int itemType) =>
        itemType switch
        {
            1 or 2 or 11 => "mCurrencies",
            141 => "mProfileDecorations",
            201 => "mUnits",
            202 => "mLayers",
            301 => "mSubunits",
            401 => "mEquipments",
            402 => "mInspirations",
            451 => "mMemories",
            501 => "mArtPieces",
            101 or 102 or 111 or 112 or 113 or 114 or 115 or 116 or 118 or 119 or 120 or
            121 or 122 or 123 or 124 or 131 or 132 or 133 or 151 or 152 or 161 or 162 or
            163 or 171 or 172 or 173 or 181 or 182 or 191 or 601 or 602 or 603 or 604 or 621 or
            622 or 623 or 624 or 625 or 702 or 703 or 801 or 802 or 803 or 901 => "mItems",
            _ => null
        };

    internal static bool TryTypedItem(string source, int itemType, string expectedName, ItemLabelMode mode,
        int expectedRarity, FieldLookup lookup, out string translated)
    {
        translated = null;
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(expectedName) ||
            expectedName.Any(c => c is >= '가' and <= '힣' or '<' or '>' or '\r' or '\n') ||
            !source.StartsWith(expectedName, StringComparison.Ordinal)) return false;
        string table = itemType switch
        {
            701 => "mGachaMileages",
            999 when expectedName == "DMMポイント" => "mTextConfig",
            _ => ItemNameTable(itemType)
        };
        if (table == null) return false;
        string suffix = source[expectedName.Length..];
        if (mode == ItemLabelMode.ReceiptRarity && itemType is 201 or 202 or 301 or 401)
        {
            var match = ReceiptRarity.Match(source);
            if (!match.Success || match.Groups["name"].Value != expectedName ||
                match.Groups["rarity"].Value != expectedRarity.ToString(System.Globalization.CultureInfo.InvariantCulture))
                return false;
        }
        else if (mode == ItemLabelMode.QuantitySuffix)
        {
            // Present always concatenates a space, even when the count is absent.
            if (suffix is not ("" or " ") && (suffix.Length > 32 || !TypedQuantity.IsMatch(suffix))) return false;
        }
        else if (mode == ItemLabelMode.SubUnitRoots)
        {
            if (itemType != 301 || suffix.Length != 0) return false;
        }
        else if (suffix.Length != 0) return false;

        string field = mode == ItemLabelMode.SubUnitRoots ? "ml_roots"
            : table == "mTextConfig" ? "ml_value" : "ml_name";
        if (!lookup(table, field, expectedName, out var ko) || string.IsNullOrEmpty(ko) || ko == expectedName)
            return false;
        translated = ko + suffix;
        return true;
    }

    private static string TranslateTimeUnit(string unit) => unit switch
    {
        "日" => "일",
        "時間" => "시간",
        "分" => "분",
        "秒" => "초",
        "週" => "주",
        "週間" => "주",
        "か月" => "개월",
        _ => unit
    };

    private static string TranslateCountUnit(string unit) => unit switch
    {
        "個" => "개",
        "回" => "회",
        "体" => "체",
        "人" => "명",
        "枚" => "매",
        _ => unit ?? ""
    };

    private static string TranslatePeriodLabel(string label) => label switch
    {
        "使用期限" => "사용 기한",
        "受取期間" or "受け取り期間" => "수령 기간",
        "開封期限" => "개봉 기한",
        "開催期間" => "개최 기간",
        "購入期限" => "구매 기한",
        "販売期間" => "판매 기간",
        "販売終了まで" => "판매 종료까지",
        "終了まで" => "종료까지",
        _ => label
    };

    private static bool TryGetHangulBatchim(string text, out bool hasBatchim, out bool isRieul)
    {
        hasBatchim = false;
        isRieul = false;
        if (string.IsNullOrEmpty(text)) return false;
        string clean = Regex.Replace(text, @"<[^<>]*>", "").TrimEnd(' ', '\t', '」', '』', '）', ')', ']', '”', '"', '\'');
        if (clean.Length == 0) return false;
        char last = clean[^1];
        if (last < '\uac00' || last > '\ud7a3') return false;
        int jong = (last - '\uac00') % 28;
        hasBatchim = jong != 0;
        isRieul = jong == 8;
        return true;
    }

    private static string ParticleEulReul(string text) =>
        TryGetHangulBatchim(text, out bool b, out _) ? (b ? "을" : "를") : "을(를)";

    private static string ParticleGwaWa(string text) =>
        TryGetHangulBatchim(text, out bool b, out _) ? (b ? "과" : "와") : "과(와)";

    private static string ParticleEuroRo(string text) =>
        TryGetHangulBatchim(text, out bool b, out bool r) ? (!b || r ? "로" : "으로") : "(으)로";

    private static bool TryTranslateCouponBullets(string original, out string translated)
    {
        translated = null;
        if (!original.Contains("・", StringComparison.Ordinal) || !original.Contains("<color=", StringComparison.Ordinal))
            return false;
        string[] lines = original.Split('\n');
        bool any = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            if (line.Length == 0) continue;
            Match m;
            if ((m = ShopCouponMinSpend.Match(line)).Success)
            {
                lines[i] = $"<color={m.Groups["c"].Value}>・{m.Groups["amt"].Value}pt 이상 구매 시</color>";
                any = true;
            }
            else if ((m = ShopCouponPerPerson.Match(line)).Success)
            {
                lines[i] = $"<color={m.Groups["c"].Value}>・1인당 {m.Groups["cnt"].Value}회 한정</color>";
                any = true;
            }
            else if ((m = ShopCouponFirstCome.Match(line)).Success)
            {
                lines[i] = $"<color={m.Groups["c"].Value}>・선착순 이용 가능 횟수: {m.Groups["cnt"].Value}회</color>";
                any = true;
            }
            else
            {
                return false;
            }
        }
        if (!any) return false;
        translated = string.Join(original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n", lines);
        return true;
    }

    private static bool IsShopDate(string text)
    {
        string[] parts = Regex.Split(text.Trim(), @"\s*[~～\-]\s*");
        if (parts.Length > 2) return false;
        foreach (string part in parts)
        {
            // A leap year validates month/day-only labels without rejecting Feb 29.
            string value = part.Trim();
            if (value.Count(c => c == '/') == 1) value = "2000/" + value;
            if (!DateTime.TryParseExact(value,
                new[] { "yyyy/M/d", "yyyy/M/d HH:mm", "yyyy/M/d H:mm" },
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AllowWhiteSpaces, out _)) return false;
        }
        return true;
    }

    private static bool TryTranslateShopPattern(string original, out string translated)
    {
        translated = null;
        Match m;

        if (TryTranslateCouponBullets(original, out translated)) return true;

        if ((m = ShopPercentOffCap.Match(original)).Success)
        {
            translated = $"{m.Groups["pct"].Value}% OFF (최대 {m.Groups["cap"].Value}pt)";
            return true;
        }
        if ((m = ShopPointOffCap.Match(original)).Success)
        {
            translated = $"{m.Groups["amt"].Value}pt (최대 {m.Groups["cap"].Value}pt)";
            return true;
        }
        if ((m = ShopSaveAmount.Match(original)).Success)
        {
            translated = $"{m.Groups["amt"].Value.Replace("円", "엔").Replace("個", "개")} 이득!";
            return true;
        }
        if ((m = ShopAvailableCoupons.Match(original)).Success)
        {
            translated = $"이용 가능한 쿠폰 {m.Groups["cnt"].Value}장";
            return true;
        }
        if ((m = ShopPointUsable.Match(original)).Success)
        {
            translated = $"{m.Groups["amt"].Value}pt 이용 가능";
            return true;
        }
        if ((m = ShopFirstComeCount.Match(original)).Success)
        {
            translated = $"선착순 이용 가능 횟수: {m.Groups["cnt"].Value}회";
            return true;
        }
        if ((m = ShopUpperLimit.Match(original)).Success)
        {
            translated = $"상한: {m.Groups["val"].Value}{TranslateCountUnit(m.Groups["unit"].Value)}";
            return true;
        }
        if ((m = ShopGrPointBonus.Match(original)).Success)
        {
            translated = $"+<b>{m.Groups["val"].Value}</b> GR 포인트";
            return true;
        }
        if ((m = ShopGamesRankBonus.Match(original)).Success)
        {
            translated = $"GAMES 랭크 특전・<b>{m.Groups["val"].Value}</b>";
            return true;
        }
        if ((m = ShopBracketPeriod.Match(original)).Success && IsShopDate(m.Groups["date"].Value))
        {
            translated = $"[기간: {m.Groups["date"].Value.Trim()}까지]";
            return true;
        }
        if ((m = ShopLabeledDeadline.Match(original)).Success && IsShopDate(m.Groups["date"].Value))
        {
            string label = TranslatePeriodLabel(m.Groups["label"].Value);
            string suffix = m.Groups["until"].Success ? "까지" : "";
            translated = $"{label} {m.Groups["date"].Value.Trim()}{suffix}";
            return true;
        }
        if ((m = ShopLabeledRemaining.Match(original)).Success)
        {
            string label = TranslatePeriodLabel(m.Groups["label"].Value);
            string t1 = m.Groups["n1"].Value + TranslateTimeUnit(m.Groups["u1"].Value);
            string t2 = m.Groups["n2"].Success ? " " + m.Groups["n2"].Value + TranslateTimeUnit(m.Groups["u2"].Value) : "";
            translated = $"{label} {t1}{t2} 남음";
            return true;
        }
        if ((m = RemainingTime.Match(original)).Success)
        {
            string t1 = m.Groups["n1"].Value + TranslateTimeUnit(m.Groups["u1"].Value);
            string t2 = m.Groups["n2"].Success ? " " + m.Groups["n2"].Value + TranslateTimeUnit(m.Groups["u2"].Value) : "";
            translated = $"{t1}{t2} 남음";
            return true;
        }
        if ((m = ShopUpdateAt.Match(original)).Success && IsShopDate(m.Groups["date"].Value))
        {
            translated = $"{m.Groups["date"].Value}에 갱신";
            return true;
        }
        if ((m = ShopPerPeriod.Match(original)).Success)
        {
            translated = $"{m.Groups["cnt"].Value}/{TranslateTimeUnit(m.Groups["unit"].Value)}";
            return true;
        }
        if ((m = ShopDailyCount.Match(original)).Success)
        {
            translated = $"매일 {m.Groups["cnt"].Value}회";
            return true;
        }
        if ((m = ShopDurationSpan.Match(original)).Success)
        {
            translated = $"{m.Groups["cnt"].Value}{TranslateTimeUnit(m.Groups["unit"].Value)}";
            return true;
        }
        if ((m = ShopStyledDays.Match(original)).Success)
        {
            translated = $"<voffset=-0.09em><size=130%><color=#F64873>{m.Groups["days"].Value}</color></size></voffset>일";
            return true;
        }
        if ((m = ShopShortDateUntil.Match(original)).Success && IsShopDate(m.Groups["date"].Value))
        {
            translated = $"{m.Groups["date"].Value}까지";
            return true;
        }
        if ((m = ShopOwnedCount.Match(original)).Success)
        {
            translated = $"보유 수 {m.Groups["cnt"].Value}";
            return true;
        }
        if ((m = ShopValidUpTo.Match(original)).Success)
        {
            translated = $"{m.Groups["cnt"].Value}{TranslateCountUnit(m.Groups["unit"].Value)}까지 유효";
            return true;
        }
        if ((m = ShopDupUpTo.Match(original)).Success)
        {
            translated = $"(중복 {m.Groups["cnt"].Value}{TranslateCountUnit(m.Groups["unit"].Value)}까지)";
            return true;
        }
        if ((m = ShopFirstDiscountPrefix.Match(original)).Success)
        {
            translated = $"첫 회 할인가 {m.Groups["rest"].Value.Replace("円", "엔")}";
            return true;
        }
        if ((m = ShopFreeTrialPrefix.Match(original)).Success)
        {
            translated = $"무료 체험 / {m.Groups["rest"].Value}{TranslateTimeUnit(m.Groups["unit"].Value)}";
            return true;
        }
        return false;
    }
    private static readonly Regex ItemUnlock = new(@"\A([^<>\r\n]{1,80}) ([0-9]{1,5})個で解放\z");
    private static readonly Regex EpisodeUnlock = new(@"\A([^<>\r\n]{1,120}) の閲覧が必要\z");

    // AtelierItemSelectPopup formats whole percentages from the support item's value.
    private const string Percent = @"(100|[1-9]?[0-9])%";
    private static readonly (Regex Pattern, string Target)[] AtelierTools = {
        (new(@"\A★([1-5])美術品創作確率" + Percent + @"\z"), "★$1 미술품 창작 확률 $2%"),
        (new(@"\A美術品創作確率" + Percent + @"\z"), "미술품 창작 확률 $1%"),
        (new(@"\A★([1-5])イマージュ創作確率" + Percent + @"\z"), "★$1 이마쥬 창작 확률 $2%"),
        (new(@"\Aイマージュ創作確率" + Percent + @"\z"), "이마쥬 창작 확률 $1%"),
        (new(@"\A★([1-5])創作確率" + Percent + @"\z"), "★$1 창작 확률 $2%"),
        (new(@"\A創作時間" + Percent + @"減\z"), "창작 시간 $1% 감소"),
    };
    // The deck-copy producer inserts a user-owned team name in one color tag.
    // Preserve that entire span verbatim; never look up or translate the name.
    private static readonly Regex DeckCopy = new Regex(@"\A編成の内容を(<color=#[0-9a-fA-F]{6}(?:[0-9a-fA-F]{2})?>[^<>\r\n]{1,120}</color>)に上書きします\z");

    // Final values observed in Dungeon and ADF. Match only these complete labels.
    private static readonly Regex SupportCount = new(@"\A応援編成(?<separator>\r?\n| )(?<count>[0-9]{1,2})/(?<total>[0-9]{1,2})\z");
    private static readonly Regex ScoreMultiplier = new(@"\Aスコア倍率×(?<value>[0-9]{1,3}\.[0-9])\z");
    private static readonly Regex RecommendedPower = new(@"\A<color=(?<color>#[0-9A-Fa-f]{6}(?:[0-9A-Fa-f]{2})?)>推奨戦闘力</color> (?<value>[0-9]{1,12}|[0-9]{1,3}(?:,[0-9]{3}){1,3})\z");
    private static readonly Regex ReceiptDeadline = new(@"\A受け取り期間 (?<date>[0-9]{4}/[0-9]{2}/[0-9]{2} [0-9]{2}:[0-9]{2}) まで\z");
    private static readonly Regex FloorLimit = new(@"※フロア(?<number>[0-9]{1,3})まで有効\z");
    private static readonly Regex SeasonNotice = new(@"\A<color=#F64873>(?:シーズン|시즌) ?(?<number>[0-9]{1,3})</color>を開始しました！(?<newline>\r?\n)フロアの最奥へ挑戦しよう\z");
    private static readonly Regex SeasonSchedule = new(@"\A開催期間：(?<dates>[0-9]{2}/[0-9]{2} [0-9]{2}:[0-9]{2} ~ [0-9]{2}/[0-9]{2} [0-9]{2}:[0-9]{2})\z");

    // Only the ADF score-feed caller may use this. Both fields are supplied by
    // the game; never dictionary-translate the player-owned name.
    internal static bool TryTranslateRaidScoreLine(string original, out string translated)
        => TryTranslateRaidScoreLine(original, null, out translated);

    internal static bool TryTranslateRaidScoreLine(string original, FieldLookup fieldLookup, out string translated)
    {
        translated = null;
        if (string.IsNullOrEmpty(original)) return false;
        int suffixLen = original.EndsWith(" で", StringComparison.Ordinal) ? 2
            : original.EndsWith("で", StringComparison.Ordinal) ? 1
            : 0;
        if (suffixLen == 0) return false;
        int separator = original.LastIndexOf(" が ", StringComparison.Ordinal);
        if (separator <= 0 || separator + 3 >= original.Length - suffixLen) return false;
        string name = original.Substring(0, separator);
        string visibleName = Regex.Replace(name, @"<[^<>]*>", "").TrimEnd();
        string particle = "이(가)";
        if (visibleName.Length > 0)
        {
            char last = visibleName[^1];
            if (last >= '\uac00' && last <= '\ud7a3')
                particle = (last - '\uac00') % 28 == 0 ? "가" : "이";
        }
        string district = original.Substring(separator + 3, original.Length - separator - 3 - suffixLen).Trim();
        if (district.Length == 0) return false;
        if (fieldLookup != null && fieldLookup("mRaidEventBosses", "name", district, out var koDistrict) && !string.IsNullOrEmpty(koDistrict))
            district = koDistrict;
        translated = name + particle + " " + district + "에서";
        return true;
    }

    private static readonly Regex BattleClear = new(@"\A\[BATTLE(?<stage>[0-9]{1,4})\]クリア\z");
    private static readonly Regex BattleAttackUp = new(@"\A攻撃アップ(?<undisp>（消去不可）(?<nl>\r?\n))?<color=#F76C0F>\+(?<pct>[0-9]{1,4}(?:\.[0-9]+)?)%</color>\z");
    private static readonly Regex WeekdayOpen = new(@"\A(?<days>[日月火水木金土](?:[・·][日月火水木金土]){0,6})曜日に開放\z");
    private static readonly Regex AffinityLvUnlock = new(@"\A信愛Lv\.(?<lv>[0-9]{1,3})で解放\z");
    private static readonly Regex AffinityLevelUnlock = new(@"\A信愛レベル(?<lv>[0-9]{1,3})(?<ge> 以上)?で解放\z");
    private static readonly Regex GenericLvUnlock = new(@"\ALv(?<lv>[0-9]{1,3})(?<ge>以上)?で解放\z");
    private static readonly Regex SeasonRule = new(@"\Aシーズン(?<n>[0-9]{1,3})ルール\z");
    private const string GroupedNum = @"(?:[0-9]{1,5}|[1-9][0-9]{0,2},[0-9]{3})";
    private static readonly Regex StyleSpeciesCount = new(@"\Aスタイル[（(](?<n>" + GroupedNum + @")種[）)]\z");
    private static readonly Regex BoxGachaRange = new(@"\A(?<a>" + GroupedNum + @")[〜～~](?<b>" + GroupedNum + @")箱目\z");
    private static readonly Regex BoxGachaCount = new(@"\A(?<prefix>現在|ボックス[：:])?(?<n>" + GroupedNum + @")箱(?<ord>目)?(?<after>以降)?\z");
    private static readonly Regex DungeonUnexplored = new(@"\A未踏破エリアが(?<open><color=#[0-9a-fA-F]{6}>)(?<n>" + GroupedNum + @")(?<close></color>)ありますが、(?<nl>\r?\n)次のフロアへ進みますか？\z", RegexOptions.IgnoreCase);
    private static readonly Regex ShortJpMonthDeadline = new(@"\A(?<prefix>開催期間[：:])?(?<m>[0-9]{1,2})月(?<d>[0-9]{1,2})日[ 　]?(?<t>[0-9]{1,2}:[0-9]{2})[ 　]?まで\z");
    private static readonly Regex StyledFloorOrCount = new(@"\A(?<lead> ?)(?<n>" + GroupedNum + @")<size=20>(?<unit>フロア|回)</size>\z");
    private static readonly Regex MultiUnitLimit = new(@"\A(?<a>" + GroupedNum + @")体まで有効[(（]重複(?<b>" + GroupedNum + @")体まで[)）]\z");
    // Pre-release audit & global placeholder families (anchored full-string only).
    private static readonly Regex UltimateLvNote = new(@"\A※絶技レベル(?<lv>[0-9]{1,3})の値\z");
    private static readonly Regex PercentPerTurn = new(@"\A(?<sign>[+\-−]?)(?<val>[0-9]{1,4}(?:\.[0-9]+)?)[%％]/ターン\z");
    private static readonly Regex StyledPointCount = new(@"\A(?<n>" + Amount + @")<size=(?<sz>[0-9]{1,3})>点</size>\z");
    private static readonly Regex NextRewardPoints = new(@"\A次の報酬まで[：:]\s*(?<n>" + Amount + @")点\z");
    private static readonly Regex RankingThresholdPoints = new(@"\A(?<n>" + Amount + @")点以上(?:にて|で)ランキング対象\z");
    private static readonly Regex RemainingToAffinityUp = new(@"\Aあと(?<n>" + Amount + @")で信愛LvUP\z");
    private static readonly Regex ReductionValue = new(@"\A軽減値[：:]\s*(?<n>" + Amount + @")\z");
    private static readonly Regex ExpireAtTime = new(@"\A(?<hm>(?:[01]?[0-9]|2[0-3]):[0-5][0-9])で(?<n>" + Amount + @")失効\z");
    private static readonly Regex StyledSkillLevel = new(@"\A<size=(?<sz>[0-9]{1,3})>特技Lv\s*</size>(?<n>[0-9]{1,5})\z");
    private static readonly Regex LevelNumber = new(@"\Aレベル(?<n>[0-9]{1,5})\z");
    private static readonly Regex SkillNodeResetConfirm = new(@"\A<color=(?<c1>#[0-9a-fA-F]{6}(?:[0-9a-fA-F]{2})?)>藝晶石</color>\s*を\s*<color=(?<c2>#[0-9a-fA-F]{6}(?:[0-9a-fA-F]{2})?)>(?<n>" + Amount + @")個</color>\s*消費してスキルノードの解放状況をリセットしますか[？?]\z");

    // CommandView.ConvertToUnusableText joins a reviewed heading, Int32 values
    // and Environment.NewLine. Match only its three complete numeric shapes;
    // preserve the suffix verbatim instead of translating arbitrary text lines.
    private static readonly Regex[] BattleUnusable = {
        new Regex(@"\A(?<label>必要熱情)(?<suffix>(?<nl>\r?\n)[0-9]{1,10}\k<nl>\(-[0-9]{1,10}\))\z"),
        new Regex(@"\A(?<label>必要HP)(?<suffix>(?<nl>\r?\n)[0-9]{1,10}%\k<nl>\(-[0-9]{1,10}%\))\z"),
        new Regex(@"\A(?<label>残りCT)(?<suffix>\r?\n[0-9]{1,10})\z"),
    };

    // An already translated slot needs no master lookup.
    private static bool IsKoreanLabel(string text)
    {
        bool hangul = false;
        foreach (char c in text)
        {
            if ((c >= '\u3040' && c <= '\u30ff') || (c >= '\u3400' && c <= '\u9fff')) return false;
            hangul |= c >= '\uac00' && c <= '\ud7a3';
        }
        return hangul;
    }
    // Upstream ui.json contains this date format. Deliberately does not match
    // 更新まで or 開封期限 prefixes absent from the upstream coverage baseline.
    private static readonly Regex DateUntil = new Regex(@"^([0-9]{4}/[0-9]{1,2}/[0-9]{1,2} [0-9]{2}:[0-9]{2})[ 　]*まで$");
    // Two observed Research UI producers; preserve the date verbatim. These
    // formats do not authorize translating arbitrary date prefixes or prose.
    private static readonly (Regex Pattern, string Key, string Token)[] ResetDates = {
        (new Regex(@"^リセット[：:][ 　]*([0-9]{2}/[0-9]{2} [0-9]{2}:[0-9]{2})$"),
            "リセット：{0:MM/dd HH:mm}", "{0:MM/dd HH:mm}"),
        (new Regex(@"^次回リセット[：:][ 　]*([0-9]{4}/[0-9]{2}/[0-9]{2} [0-9]{2}:[0-9]{2})$"),
            "次回リセット：{0:yyyy/MM/dd HH:mm}", "{0:yyyy/MM/dd HH:mm}"),
    };

    private static bool TryGetOuterTagBounds(string text, out int contentStart, out int closingStart)
    {
        contentStart = closingStart = 0;
        int end = text[^1] == '\n' ? text.Length - 1 : text.Length;
        if (end < 8 || text[0] != '<' || text[end - 1] != '>') return false;

        int openingEnd = text.IndexOf('>');
        if (openingEnd < 2) return false;
        contentStart = openingEnd + 1;

        // A closing tag starts after the preceding '>' and leaves a nonempty body.
        int suffixStart = Math.Max(contentStart + 1, text.LastIndexOf('>', end - 2) + 1);
        if (suffixStart > end - 4) return false;
        closingStart = text.IndexOf("</", suffixStart, StringComparison.Ordinal);
        if (closingStart < 0 || closingStart + 3 >= end) return false;
        var tag = text.AsSpan(1, openingEnd - 1);
        int split = tag.IndexOfAny('=', ' ');
        if (split >= 0) tag = tag[..split];
        return tag.Equals(text.AsSpan(closingStart + 2, end - closingStart - 3), StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasSingleToken(string text, string token)
    {
        int i = text?.IndexOf(token, StringComparison.Ordinal) ?? -1;
        return i >= 0 && text.IndexOf(token, i + token.Length, StringComparison.Ordinal) < 0;
    }

    internal delegate bool Lookup(string source, out string target);
    // Choice and TextConfig callers only accept complete UI labels. Screen labels
    // additionally allow formatter hints, scoped names, Master and line splitting.
    internal sealed record LabelSources(Lookup Display, Func<string, bool, string> Shop, FieldLookup Field, Lookup Master);

    private static readonly Regex Calendar = new(@"\A(\d{4})年(\d{1,2})月(\d{1,2})日( \d{1,2}:\d{2}(?::\d{2})?)?[ 　]*(まで)?\z");

    private static bool TryComposite(Dictionary<string, string> dictionary, string source, out string target,
        LabelSources labels, Func<string, bool, string> unlockName)
    {
        target = null;
        if (source.Length > 192) return false;
        if (source.Contains('年') && Calendar.Match(source) is { Success:true } date)
        {
            target = date.Result("$1년 $2월 $3일$4") + (date.Groups[5].Success ? "까지" : "");
            return true;
        }
        const string birthday = "生誕祭プレゼント", login = "ログインボーナス", reward = "]報酬";
        if (source.EndsWith(birthday, StringComparison.Ordinal) &&
            labels.Field("mUnits", "ml_name", source[..^birthday.Length], out var unit))
        {
            target = unit + " 탄생제 선물";
            return true;
        }
        if (source.StartsWith("イベント[", StringComparison.Ordinal) &&
            TextConfigSlots.TryTranslateEventRank(source, labels.Field, out target))
            return true;
        if (!source.EndsWith(reward, StringComparison.Ordinal)) return false;
        bool gacha = source.StartsWith("ガチャ[", StringComparison.Ordinal);
        int offset = gacha ? "ガチャ[".Length : 1;
        if ((!gacha && !source.StartsWith('[')) || source.Length <= reward.Length + offset) return false;
        string title = source[offset..^reward.Length];
        // Resolve the whole title first. A bonus may have no corresponding event,
        // or the event name can contain an extra series prefix such as 【A.S.】.
        if (labels.Field(gacha ? "slim_mGachaGroups" : "slim_mLoginBonuses", "ml_name", title, out var label) ||
            labels.Field(gacha ? "mGachaMileages" : "mEvents", gacha ? "ml_name" : "ml_title", title, out label) ||
            TryTranslate(dictionary, title, out label, depth: 1, unlockName: unlockName) || labels.Master(title, out label))
        {
            target = (gacha ? "가챠 [" : "[") + label + "] 보상";
            return true;
        }
        if (!gacha && title.EndsWith(login, StringComparison.Ordinal) && title.Length > login.Length &&
            labels.Field("mEvents", "ml_title", title[..^login.Length], out label))
        {
            target = "[" + label + " 로그인 보너스] 보상";
            return true;
        }
        return false;
    }

    public static bool TryTranslate(Dictionary<string, string> dictionary, string original, out string translated,
        int depth = 0, Func<string, bool, string> unlockName = null, LabelSources labels = null)
    {
        translated = null;
        if (string.IsNullOrEmpty(original)) return false;
        // Keep the original recursion budgets for label sources and UI-only wrappers.
        if (depth > 5) labels = null;
        if (labels != null && labels.Display(original, out translated)) return true;
        if (dictionary.TryGetValue(original, out translated)) return true;
        if (depth >= 8 || (labels == null && original.Length > 200)) return false;

        if (MatchShop(original, labels?.Shop, out translated, labels?.Field)) return translated != null;
        if (labels != null && TryComposite(dictionary, original, out translated, labels, unlockName)) return true;
        if (labels != null && depth == 0 && TextConfigSlots.TryFallback(original, labels.Field,
                s => TryTranslate(dictionary, s, out var u, depth + 1, unlockName) ? u : null, out translated))
            return true;

        bool episode = original.EndsWith(" の閲覧が必要", StringComparison.Ordinal);
        bool unlockSlot = episode || original.EndsWith("個で解放", StringComparison.Ordinal);
        if (original.Length <= 200 && TryRules(dictionary, original, out translated, depth, unlockName, episode, unlockSlot, labels))
            return true;
        if (original.Length <= 400 && TryExtendedFormatRules(dictionary, original, labels, depth, out translated))
            return true;
        // Unknown unlock slots must not resolve against unrelated master fields.
        if (unlockSlot)
            return labels != null && TextConfigSlots.TryCompactUnlock(original, labels.Field, out translated);
        if (labels != null && labels.Master(original, out translated)) return true;

        var text = original.AsSpan();
        var core = text.Trim();
        if (!core.IsEmpty && core.Length != text.Length &&
            TryTranslate(dictionary, core.ToString(), out var body, depth + 1, unlockName, labels))
        {
            int leading = text.Length - text.TrimStart().Length;
            translated = string.Concat(text[..leading], body.AsSpan(), text[(leading + core.Length)..]);
            return true;
        }

        if (TryGetOuterTagBounds(original, out int contentStart, out int closingStart) &&
            TryTranslate(dictionary, original[contentStart..closingStart], out var tagBody, depth + 1, unlockName, labels))
        {
            translated = string.Concat(text[..contentStart], tagBody.AsSpan(), text[closingStart..]);
            return true;
        }
        if (labels != null && depth == 0 && original.Contains('\n'))
        {
            string newline = original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var lines = original.Replace("\r\n", "\n").Split('\n');
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!TryTranslate(dictionary, lines[i], out var line, depth + 1, unlockName, labels)) continue;
                lines[i] = line;
                changed = true;
            }
            if (changed)
            {
                translated = string.Join("\n", lines).Replace("\n", newline);
                return true;
            }
        }
        return false;
    }

    private static bool TryRules(Dictionary<string, string> dictionary, string original, out string translated,
        int depth, Func<string, bool, string> unlockName, bool episode, bool unlockSlot, LabelSources labels = null)
    {
        translated = null;
        // Only the complete server condition qualifies, before trimming or unwrapping.
        if (depth == 0 && original[0] == '[' && BattleClear.Match(original) is { Success: true } clear)
        {
            translated = $"[BATTLE{clear.Groups["stage"].Value}] 클리어";
            return true;
        }
        if (depth == 0 && original.StartsWith("攻撃アップ", StringComparison.Ordinal) &&
            BattleAttackUp.Match(original) is { Success: true } atkUp)
        {
            string suffix = atkUp.Groups["undisp"].Success ? "(해제 불가)" + atkUp.Groups["nl"].Value : "";
            translated = $"공격 증가{suffix}<color=#F76C0F>+{atkUp.Groups["pct"].Value}%</color>";
            return true;
        }
        if (original.EndsWith("曜日に開放", StringComparison.Ordinal) &&
            WeekdayOpen.Match(original) is { Success: true } wd)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in wd.Groups["days"].Value)
            {
                sb.Append(ch switch
                {
                    '月' => '월', '火' => '화', '水' => '수', '木' => '목',
                    '金' => '금', '土' => '토', '日' => '일', '・' => '·',
                    _ => ch
                });
            }
            translated = sb.Append("요일에 개방").ToString();
            return true;
        }
        if (original.EndsWith("で解放", StringComparison.Ordinal))
        {
            if (AffinityLvUnlock.Match(original) is { Success: true } alv)
            {
                translated = $"신애 Lv.{alv.Groups["lv"].Value} 달성 시 해금";
                return true;
            }
            if (AffinityLevelUnlock.Match(original) is { Success: true } alvl)
            {
                translated = $"신애 레벨{alvl.Groups["lv"].Value}" + (alvl.Groups["ge"].Success ? " 이상에서 해제" : "에서 해제");
                return true;
            }
            if (GenericLvUnlock.Match(original) is { Success: true } glv)
            {
                translated = $"Lv{glv.Groups["lv"].Value}" + (glv.Groups["ge"].Success ? " 이상 달성 시 해금" : " 달성 시 해금");
                return true;
            }
        }
        if (SeasonRule.Match(original) is { Success: true } sr)
        {
            translated = $"시즌 {sr.Groups["n"].Value} 규칙";
            return true;
        }
        if (StyleSpeciesCount.Match(original) is { Success: true } sc)
        {
            translated = $"스타일({sc.Groups["n"].Value}종)";
            return true;
        }
        if (original.Contains('箱'))
        {
            if (BoxGachaRange.Match(original) is { Success: true } br)
            {
                translated = $"{br.Groups["a"].Value}~{br.Groups["b"].Value}번째 박스";
                return true;
            }
            if (BoxGachaCount.Match(original) is { Success: true } bc)
            {
                string pre = bc.Groups["prefix"].Value;
                string num = bc.Groups["n"].Value;
                bool ord = bc.Groups["ord"].Success;
                bool after = bc.Groups["after"].Success;
                if (pre == "現在" && ord && !after) { translated = $"현재 {num}번째 박스"; return true; }
                if (pre.StartsWith("ボックス", StringComparison.Ordinal) && !ord && !after) { translated = $"박스: {num}개"; return true; }
                if (pre.StartsWith("ボックス", StringComparison.Ordinal) && ord && !after && (num.Contains(',') || num.Length > 3)) { translated = $"박스: {num}번째"; return true; }
                if (pre.Length == 0 && ord && after) { translated = $"{num}번째 박스 이후"; return true; }
                if (pre.Length == 0 && ord && !after && (num.Contains(',') || num.Length > 3)) { translated = $"{num}번째 박스"; return true; }
                if (pre.Length == 0 && !ord && !after) { translated = $"{num}개 박스"; return true; }
            }
        }
        if (original.StartsWith("未踏破エリアが", StringComparison.Ordinal) &&
            DungeonUnexplored.Match(original) is { Success: true } du)
        {
            translated = $"미탐색 구역이 {du.Groups["open"].Value}{du.Groups["n"].Value}{du.Groups["close"].Value}개 남아 있습니다.{du.Groups["nl"].Value}다음 층으로 이동하시겠습니까?";
            return true;
        }
        if (original.EndsWith("まで", StringComparison.Ordinal) &&
            ShortJpMonthDeadline.Match(original) is { Success: true } smd &&
            IsShopDate($"{smd.Groups["m"].Value}/{smd.Groups["d"].Value} {smd.Groups["t"].Value}"))
        {
            string pre = smd.Groups["prefix"].Success ? "개최 기간: " : "";
            translated = $"{pre}{smd.Groups["m"].Value}월 {smd.Groups["d"].Value}일 {smd.Groups["t"].Value}까지";
            return true;
        }
        if (original.EndsWith("</size>", StringComparison.Ordinal) &&
            StyledFloorOrCount.Match(original) is { Success: true } sfc)
        {
            string unit = sfc.Groups["unit"].Value == "フロア" ? "층" : "회";
            translated = $"{sfc.Groups["lead"].Value}{sfc.Groups["n"].Value}<size=20>{unit}</size>";
            return true;
        }
        if (original.Contains("体まで有効", StringComparison.Ordinal) &&
            MultiUnitLimit.Match(original) is { Success: true } mul)
        {
            translated = $"{mul.Groups["a"].Value}체까지 적용(중복 {mul.Groups["b"].Value}체까지)";
            return true;
        }
        if (original.StartsWith("※絶技レベル", StringComparison.Ordinal) &&
            UltimateLvNote.Match(original) is { Success: true } uln)
        {
            translated = $"※절기 레벨 {uln.Groups["lv"].Value} 기준";
            return true;
        }
        if (original.EndsWith("/ターン", StringComparison.Ordinal) &&
            PercentPerTurn.Match(original) is { Success: true } ppt)
        {
            translated = $"{ppt.Groups["sign"].Value}{ppt.Groups["val"].Value}%/턴";
            return true;
        }
        if (original.EndsWith("点</size>", StringComparison.Ordinal) &&
            StyledPointCount.Match(original) is { Success: true } spc)
        {
            translated = $"{spc.Groups["n"].Value}<size={spc.Groups["sz"].Value}>점</size>";
            return true;
        }
        if (original.StartsWith("次の報酬まで", StringComparison.Ordinal) &&
            NextRewardPoints.Match(original) is { Success: true } nrp)
        {
            translated = $"다음 보상까지: {nrp.Groups["n"].Value}점";
            return true;
        }
        if (original.EndsWith("ランキング対象", StringComparison.Ordinal) &&
            RankingThresholdPoints.Match(original) is { Success: true } rtp)
        {
            translated = $"{rtp.Groups["n"].Value}점 이상이면 랭킹 대상";
            return true;
        }
        if (original.EndsWith("で信愛LvUP", StringComparison.Ordinal) &&
            RemainingToAffinityUp.Match(original) is { Success: true } rau)
        {
            translated = $"신애 LvUP까지 {rau.Groups["n"].Value}";
            return true;
        }
        if (original.StartsWith("軽減値", StringComparison.Ordinal) &&
            ReductionValue.Match(original) is { Success: true } rv)
        {
            translated = $"경감 수치: {rv.Groups["n"].Value}";
            return true;
        }
        if (original.EndsWith("失効", StringComparison.Ordinal) &&
            ExpireAtTime.Match(original) is { Success: true } eat)
        {
            translated = $"{eat.Groups["hm"].Value}에 {eat.Groups["n"].Value} 소멸";
            return true;
        }
        if (original.Contains("特技Lv", StringComparison.Ordinal) &&
            StyledSkillLevel.Match(original) is { Success: true } ssl)
        {
            translated = $"<size={ssl.Groups["sz"].Value}>특기 Lv </size>{ssl.Groups["n"].Value}";
            return true;
        }
        if (original.StartsWith("レベル", StringComparison.Ordinal) &&
            LevelNumber.Match(original) is { Success: true } lvn)
        {
            translated = $"레벨{lvn.Groups["n"].Value}";
            return true;
        }
        if (original.Contains("スキルノードの解放状況をリセット", StringComparison.Ordinal) &&
            SkillNodeResetConfirm.Match(original) is { Success: true } snr)
        {
            translated = $"<color={snr.Groups["c1"].Value}>예정석</color> <color={snr.Groups["c2"].Value}>{snr.Groups["n"].Value}개</color>를 소비하여 스킬 노드 해금 상태를 초기화하시겠습니까?";
            return true;
        }
        if (depth == 0 && original.Contains("創作", StringComparison.Ordinal))
        {
            foreach (var rule in AtelierTools)
            {
                Match tool = rule.Pattern.Match(original);
                if (!tool.Success) continue;
                translated = tool.Result(rule.Target);
                return true;
            }
        }

        Match support = SupportCount.Match(original);
        if (support.Success && int.Parse(support.Groups["count"].Value) <= int.Parse(support.Groups["total"].Value)
            && dictionary.TryGetValue("応援編成", out string supportLabel))
        {
            translated = supportLabel + support.Groups["separator"].Value + support.Groups["count"].Value + "/" + support.Groups["total"].Value;
            return true;
        }
        Match multiplier = ScoreMultiplier.Match(original);
        if (multiplier.Success && dictionary.TryGetValue("スコア倍率×{0:0.0}", out string multiplierFormat))
        {
            translated = multiplierFormat.Replace("{0:0.0}", multiplier.Groups["value"].Value);
            return true;
        }
        Match power = RecommendedPower.Match(original);
        if (power.Success && dictionary.TryGetValue("推奨戦闘力", out string powerLabel))
        {
            translated = "<color=" + power.Groups["color"].Value + ">" + powerLabel + "</color> " + power.Groups["value"].Value;
            return true;
        }
        Match deadline = ReceiptDeadline.Match(original);
        if (deadline.Success && DateTime.TryParseExact(deadline.Groups["date"].Value, "yyyy/MM/dd HH:mm",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)
            && dictionary.TryGetValue("受け取り期間 2023/12/31 23:59 まで", out string deadlineExample) && HasSingleToken(deadlineExample, "2023/12/31 23:59"))
        {
            translated = deadlineExample.Replace("2023/12/31 23:59", deadline.Groups["date"].Value);
            return true;
        }
        // The same NN suffix occurs in the active list and the reward popup.
        // Bind only a complete dictionary example, never translate a fragment
        // of unknown prose. One native example has a trailing layout space.
        if (original.Contains("※フロア", StringComparison.Ordinal) &&
            FloorLimit.Match(original) is { Success: true } floor)
        {
            var number = floor.Groups["number"];
            string key = (original[..number.Index] + "NN" + original[(number.Index + number.Length)..])
                .Replace("\r\n", "\n");
            if ((dictionary.TryGetValue(key, out var example) || dictionary.TryGetValue(key + " ", out example)) &&
                HasSingleToken(example, "NN"))
            {
                translated = example.TrimEnd(' ').Replace("NN", number.Value)
                    .ReplaceLineEndings(original.Contains("\r\n") ? "\r\n" : "\n");
                return true;
            }
        }
        Match season = SeasonNotice.Match(original);
        if (season.Success && dictionary.TryGetValue("<color=#F64873>シーズンNN</color>を開始しました！\nフロアの最奥へ挑戦しよう", out string seasonExample) && HasSingleToken(seasonExample, "NN"))
        {
            translated = seasonExample.Replace("NN", season.Groups["number"].Value)
                .Replace("\r\n", "\n").Replace("\n", season.Groups["newline"].Value);
            return true;
        }
        Match schedule = SeasonSchedule.Match(original);
        if (schedule.Success && dictionary.TryGetValue("開催期間", out string periodLabel))
        {
            translated = periodLabel + ": " + schedule.Groups["dates"].Value;
            return true;
        }

        // Regex '$' also matches before a final LF. Let the wrapper preserve it.
        if (original.EndsWith('\n')) return false;
        foreach (Regex rule in BattleUnusable)
        {
            Match battle = rule.Match(original);
            if (!battle.Success || !dictionary.TryGetValue(battle.Groups["label"].Value, out string heading)) continue;
            translated = heading + battle.Groups["suffix"].Value;
            return true;
        }
        foreach (var rule in Counters)
        {
            Match match = rule.Pattern.Match(original);
            if (!match.Success || !dictionary.TryGetValue(rule.Key, out string format)) continue;
            translated = format;
            for (int i = 1; i < match.Groups.Count; i++) translated = translated.Replace("{" + (i - 1) + "}", match.Groups[i].Value);
            return true;
        }
        Match deck = DeckCopy.Match(original);
        if (deck.Success && dictionary.TryGetValue("編成の内容を{0}に上書きします", out string deckFormat))
        {
            translated = deckFormat.Replace("{0}", deck.Groups[1].Value);
            return true;
        }
        if (unlockSlot)
        {
            Match unlock = (episode ? EpisodeUnlock : ItemUnlock).Match(original);
            string key = episode ? "{0} の閲覧が必要" : "{0} {1}個で解放";
            if (!unlock.Success || !dictionary.TryGetValue(key, out var format)) return false;
            string name = unlock.Groups[1].Value;
            if (!IsKoreanLabel(name)) name = unlockName?.Invoke(name, episode);
            if (string.IsNullOrEmpty(name)) return false;
            if (!episode) format = format.Replace("{1}", unlock.Groups[2].Value);
            translated = format.Replace("{0}", name);
            return true;
        }
        Match date = DateUntil.Match(original);
        if (date.Success && dictionary.TryGetValue("{0:yyyy/MM/dd HH:mm} まで", out string dateFormat))
        {
            translated = dateFormat.Replace("{0:yyyy/MM/dd HH:mm}", date.Groups[1].Value);
            return true;
        }
        foreach (var rule in ResetDates)
        {
            Match reset = rule.Pattern.Match(original);
            if (!reset.Success || !dictionary.TryGetValue(rule.Key, out string resetFormat)) continue;
            translated = resetFormat.Replace(rule.Token, reset.Groups[1].Value);
            return true;
        }
        return TryTranslateShopPattern(original, out translated);
    }

    // Anchored full-string format rules for verified assembly format templates,
    // multi-fragment native popups, and server-generated Present Box / marquee notices.
    private const string ShortNum = @"(?:[0-9]{1,9}|[1-9][0-9]{0,2}(?:,[0-9]{3}){1,2})";
    private static readonly Regex MissingAmount = new(@"\A(?<n>" + ShortNum + @")不足\z");
    private const string DecimalNum = @"[0-9]{1,6}(?:\.[0-9]{1,3})?";
    private static readonly Regex ErrorCodeParen = new(@"\A\(エラーコード:(?<c>[A-Za-z0-9_\-]{1,32})\)\z");
    private static readonly Regex ErrorCodeBracketMsg = new(@"\A(?<msg>[^\0]{1,220}?)(?<nl>\r?\n)\k<nl>\[エラーコード:(?<c>[A-Za-z0-9_\-]{1,32})\]\z");
    private static readonly Regex ErrorCodeJpParenMsg = new(@"\A(?<msg>[^<>\r\n]{1,200}?)\(コード[：:](?<c>[A-Za-z0-9_\-]{1,32})\)\z");
    private static readonly Regex ErrorCodeDash = new(@"\Aエラーコード\s*-\s*(?<c>[A-Za-z0-9_\-]{1,32})\z");
    private static readonly Regex LoginExpiredNotice = new(@"\Aログインの有効期限が切れました。\((?<c>[A-Za-z0-9_\-]{1,32})\)(?<nl>\r?\n)ゲームを終了しDMM GAMES PLAYERを再起動してください。\z");
    private static readonly Regex PerApBpBoth = new(@"\A1APあたり(?<a>" + DecimalNum + @"(?:pt|Pt|%|％)?)[、,]1BPあたり(?<b>" + DecimalNum + @"(?:pt|Pt|%|％)?)\z");
    private static readonly Regex PerApOnly = new(@"\A1APあたり(?<a>" + DecimalNum + @"(?:pt|Pt|%|％)?)\z");
    private static readonly Regex PerBpOnly = new(@"\A1BPあたり(?<b>" + DecimalNum + @"(?:pt|Pt|%|％)?)\z");
    private static readonly Regex BulkSynthMax = new(@"\A1回の一括合成で選択可能な素材は最大(?<n>" + ShortNum + @")体までです。\z");
    private static readonly Regex SeasonNoticeGeneric = new(@"\A<color=#F64873>(?<name>[^<>\r\n]{1,40})</color>を開始しました！(?<nl>\r?\n)フロアの最奥へ挑戦しよう\z", RegexOptions.IgnoreCase);
    private static readonly Regex ChallengeEquiv = new(@"\ACHALLENGE(?<n>[0-9]{1,4})相当[！!]\z");
    private static readonly Regex RankGradeRange = new(@"\ARank(?<g>[0-9A-Za-z+]{1,6})級:Rank(?<a>" + ShortNum + @")-(?<b>" + ShortNum + @")\z");
    private static readonly Regex RankGradeTop = new(@"\ARank(?<g>[0-9A-Za-z+]{1,6})級/上位(?<top>[0-9.,%％]{1,12})\z");
    private static readonly Regex RankGradeOnly = new(@"\ARank(?<g>[0-9A-Za-z+]{1,6})級\z");
    private static readonly Regex PercentIncrease = new(@"\A(?<n>" + DecimalNum + @")[%％]増加\z");
    private static readonly Regex GenericOpened = new(@"\A(?<name>[^<>\r\n]{1,120})が開放されました\z");
    private static readonly Regex GenericOpenShort = new(@"\A(?<name>[^<>\r\n]{1,80})開放\z");
    private static readonly Regex SchoolStyleAcquire = new(@"\A(?<school>[^<>\r\n]{1,80})に属する藝術家のスタイルを(?<n>" + ShortNum + @")種獲得\z");
    private static readonly Regex GaugeBonusGrant = new(@"\A(?<name>[^<>\r\n]{1,80})のゲージがボーナス(?<grant>として付与)?\z");
    private static readonly Regex LimitBreakCond = new(@"\A(?<name>[^<>\r\n]{1,120})の限界突破が(?<n>[0-9]{1,3})以上\z");
    private static readonly Regex ConfirmTarget = new(@"\A(?<name>[^<>\r\n]{1,120})を確認しますか[?？]\z");
    private static readonly Regex OpenBoxTarget = new(@"\A(?<name>[^<>\r\n]{1,120})を開封\z");
    private static readonly Regex ShieldElemReduce = new(@"\A(?<sh>[^<>\r\n ]{1,24})シールド (?<el>[^<>\r\n ]{1,24})エレメント<color=(?<c>#[0-9a-fA-F]{3,8}|[a-zA-Z]{1,16})>(?<pct>" + DecimalNum + @")%</color>軽減\z");
    private static readonly Regex AgoTime = new(@"\A(?<n>[0-9]{1,4})(?<u>年|ヶ月|か月|日|時間|分)前\z");
    private static readonly Regex SpeedMult = new(@"\A(?<n>[0-9]{1,2}(?:\.[0-9]{1,2})?)倍速\z");
    private static readonly Regex BareDays = new(@"\A(?<n>" + ShortNum + @")日\z");
    private static readonly Regex BareSeconds = new(@"\A(?<n>" + ShortNum + @")秒\z");
    private static readonly Regex BarePoints = new(@"\A(?<n>" + ShortNum + @")点\z");
    private static readonly Regex GetAfterDays = new(@"\A(?<n>[0-9]{1,4})日後にGET\z");
    private static readonly Regex EnhanceStageUnlock = new(@"\A(?<n>[0-9]{1,3})段階強化で解放\z");
    private static readonly Regex ParenDayCount = new(@"\A(?<name>[^<>\r\n]{1,100})[（(](?<n>[0-9]{1,4})日目[）)]\z");
    private static readonly Regex ParenMaxDays = new(@"\A(?<name>[^<>\r\n]{1,100})[（(]最大(?<n>[0-9]{1,4})日分[）)]\z");
    private static readonly Regex GenericLvNote = new(@"\A※(?<kind>[^<>\r\n]{1,24})レベル(?<lv>[0-9]{1,3})の値\z");
    private static readonly Regex RateTableDisclaimer = new(@"\A※(?<kind>[^<>\r\n]{1,40})毎に表示されている提供割合は、表示上小数点第4位にて切り捨てているため全てを合算しても100%にならない場合がございます。\z");
    private static readonly Regex BoxOpenedCount = new(@"\Aアイテムを消費してボックス内を(?<n>" + ShortNum + @")回開封しました\z");
    private static readonly Regex ImajuSpeciesCount = new(@"\Aイマージュ[(（](?<n>" + ShortNum + @")種[)）]\z");
    private static readonly Regex ImajuPartingSilver = new(@"\Aイマージュ(?<n>" + ShortNum + @")体と別離し、銀貨(?<silver>" + ShortNum + @")を獲得しました\z");
    private static readonly Regex SeekersBootsAuto = new(@"\Aシーカーズブーツを<color=#F64873>【(?<n>" + ShortNum + @")】</color>消費して(?<nl>\r?\n)自動で探索を行います\z", RegexOptions.IgnoreCase);
    private static readonly Regex SeekersBootsLack = new(@"\Aシーカーズブーツが不足しています(?<nl>\r?\n)一括探索には<color=#F64873>【(?<n>" + ShortNum + @")】</color>必要です\z", RegexOptions.IgnoreCase);
    private static readonly Regex StepNumber = new(@"\Aステップ(?<n>[0-9]{1,4})\z");
    private static readonly Regex TutorialComplete = new(@"\Aチュートリアル(?<n>[0-9]{1,3})[：:]完了\z");
    private static readonly Regex TeamNumber = new(@"\Aチーム(?<n>[0-9]{1,3})(?<in>(?<nl>\r?\n)に編成中)?\z");
    private static readonly Regex PatternNumber = new(@"\Aパターン(?<n>[0-9]{1,3})\z");
    private static readonly Regex PassiveIndexed = new(@"\Aパッシブ(?<n>[0-9]{1,3})(?<rest>に効果が追加されました|の効果ランクのみ抽選します|の効果内容と効果ランクを抽選します|の新たに抽選された効果を破棄します|を新たに抽選された効果で上書きしますか？|を新たに抽選された効果で上書きします)?\z");
    private static readonly Regex PassiveExtraMaterial = new(@"\A追加素材を使用して一定ランク以上が確定した状態で(?<nl>\r?\n)パッシブ(?<n>[0-9]{1,3})の効果内容と効果ランクを抽選します\z");
    private static readonly Regex FloorColon = new(@"\Aフロア[：:](?<n>[0-9]{1,4})\z");
    private static readonly Regex MuseumLevelOpen = new(@"\Aミュージアムレベル(?<n>[0-9]{1,3})で開放\z");
    private static readonly Regex AffinityDegreeUnlock = new(@"\A信愛度Lv(?<n>[0-9]{1,3})以上で解放\z");
    private static readonly Regex TotalItemsCount = new(@"\A全(?<n>" + ShortNum + @")件\z");
    private static readonly Regex NoneProvided = new(@"\A提供される(?<kind>[^<>\r\n]{1,60})はありません。\z");
    private static readonly Regex ConsumeApBp = new(@"\A消費(?<kind>AP|BP) (?<a>[0-9,]{1,6})/(?<b>[0-9,]{1,6})\z");
    private static readonly Regex ClearRankRange = new(@"\A獲得数は(?<a>[A-Za-z0-9+]{1,4})[〜～~](?<b>[A-Za-z0-9+]{1,4})のクリアランクが対象です\z");
    private static readonly Regex ManifestRate = new(@"\A発現率[：:](?<pct>" + DecimalNum + @")%\z");
    private static readonly Regex AchievementPct = new(@"\A達成度 (?<pct>" + DecimalNum + @")%\z");
    // Assembled composition-fragment patterns & Track 8 live server strings.
    private static readonly Regex RaidSupportUnassign = new(@"\A(?<deploy>出撃時の)?チーム(?<n>[0-9]{1,3})(?<nl>\r?\n)から編成をはずし、\k<nl>応援イマージュに編成しますか？\z");
    private static readonly Regex EquipDisassembleConfirm = new(@"\A(?<item>[^<>\r\n]{1,120})を分解して(?<nl>\r?\n)以下のアイテムを入手しますか？\z");
    private static readonly Regex EquipDisassembleWarn = new(@"\A(?<kind>高レアリティの|スター付きの)(?<item>[^<>\r\n]{1,120})が選択されています\z");
    private static readonly Regex DeckDissolveMsg = new(@"\A【(?<team>[^】\r\n]{1,80})】の編成を解散します\z");
    private static readonly Regex MuseumExhibitMsg = new(@"\A【(?<art>[^】\r\n]{1,120})】を展示しました\z");
    private static readonly Regex AffinityStoryUnlock = new(@"\A(?<unit>[^<>\r\n]{1,100})の(?<nl>\r?\n)新たな信愛ストーリーが解放されました。\z");
    private static readonly Regex StyleAlreadyOwnedConvert = new(@"\A(?<head>スタイル所持済のため|スタイル初獲得後の交換分は自動的に変換され)(?<nl>\r?\n)(?<item>[^<>\r\n]{1,140})を獲得しました\z");
    private static readonly Regex ItemAcquireUnlock = new(@"\A(?<item>[^<>\r\n]{1,120}) を入手で解放\z");
    private static readonly Regex LastUpdatedDate = new(@"\A最終更新日[：:]\s*(?<date>[0-9]{4}/[0-9]{1,2}/[0-9]{1,2}(?:[ 　]+[0-9]{1,2}:[0-9]{2}(?::[0-9]{2})?)?)\z");
    private static readonly Regex ScoreBonusCategory = new(@"\A(?<kind>弱点エレメント攻撃|すれ違いバフ数)\((?<v>[^)\r\n]{1,40})\)\z");
    private static readonly Regex MonthlyResetDay = new(@"\A毎月(?<d>[0-9]{1,2})日にリセット\z");
    private static readonly Regex EquipLimitBreakMsg = new(@"\A同一アクセサリか(?<item>[^<>\r\n]{1,100})を消費してアクセサリの限界突破を行います\z");
    // Track 8: server-generated Present Box titles & maintenance marquee.
    private static readonly Regex PopularityRankingGift = new(@"\A(?<date>(?:[0-9]{4}/)?[0-9]{1,2}/[0-9]{1,2}|[0-9]{1,2}月[0-9]{1,2}日)\s*人気ランキング上位記念\z");
    private static readonly Regex MonthlyScheduleGift = new(@"\A(?:(?<y>[0-9]{4})年)?(?<m>[0-9]{1,2})月(?:の)?予定公開記念プレゼント\z");
    private static readonly Regex MonthlyScheduleApology = new(@"\A(?:(?<y>[0-9]{4})年)?(?<m>[0-9]{1,2})月の予定のお知らせお休みのお詫び\z");
    private static readonly Regex ExpiredItemConverted = new(@"\A期限切れの(?<item>[^<>\r\n]{1,120})が(?<cur>[^<>\r\n]{1,80})に変換されました\z");
    private static readonly Regex MaintenanceApologyDated = new(@"\A(?<date>(?:[0-9]{4}/)?[0-9]{1,2}/[0-9]{1,2}|[0-9]{1,2}月[0-9]{1,2}日)\s*メンテナンスご協力のお礼(?<bug>と不具合のお詫び)?\z");
    private static readonly Regex MaintenanceMarquee = new(@"\A(?<time>(?:[0-9]{1,2}/[0-9]{1,2}\s*)?[0-9]{1,2}(?::[0-9]{2})?)時よりメンテナンスを実施いたします。詳細はお知らせよりご確認ください。\z");
    private static readonly Regex InitialDownloadConfirm = new(
        @"\Aゲームをプレイするために必要なデータの\r?\nダウンロードを開始します。\r?\n【(?<size>[0-9,]{1,12}(?:\.[0-9]{1,2})?\s*(?:KB|MB|GB))】(?:\r?\n)?(?<tail>(?:\r?\n)*<color=(?<c>#[0-9a-fA-F]{6,8})>ご利用の通信環境によってはダウンロード時に\r?\n時間がかかる場合がございます。\r?\nWi-Fi環境など、通信環境の良い場所での\r?\nダウンロードをオススメします。</color>)?\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex BatchDownloadConfirm = new(
        @"\Aゲームデータの一括ダウンロードができます。\r?\nダウンロードを行ってもよろしいですか？\r?\n(?<open>[【（(])(?<size>[0-9,]{1,12}(?:\.[0-9]{1,2})?\s*(?:KB|MB|GB))(?<close>[】）)])(?:\r?\n)?(?<tail>(?:\r?\n)*<color=(?<c>#[0-9a-fA-F]{6,8})>\r?\n?※Wi-?Fi(?:接続)?環境(?:下)?での実行をお勧めします。\r?\n※一括ダウンロードをすることで特定のロードが速くなります。</color>)?\z",
        RegexOptions.CultureInvariant);

    private static string ResolveSlot(Dictionary<string, string> dictionary, LabelSources labels, string raw, int depth)
    {
        if (string.IsNullOrEmpty(raw)) return raw;
        if (dictionary != null && dictionary.TryGetValue(raw, out var d) && !string.IsNullOrEmpty(d)) return d;
        string builtin = raw switch
        {
            "物理" => "물리",
            "魔法" => "마법",
            "火" or "炎" => "불",
            "水" => "물",
            "風" => "바람",
            "雷" => "번개",
            "光" => "빛",
            "闇" => "어둠",
            "特技" => "특기",
            "絶技" => "절기",
            "パッシブ" => "패시브",
            "スキル" => "스킬",
            "ポテンシャル" => "포텐셜",
            "イベント" => "이벤트",
            "デイリー" => "데일리",
            "ログインボーナス" => "로그인 보너스",
            "レアリティ" => "레어리티",
            "スタイル" => "스타일",
            "イマージュ" => "이마쥬",
            "アイテム" => "아이템",
            "通信エラー" => "통신 오류",
            "通信エラーが発生しました。" => "통신 오류가 발생했습니다.",
            "すでに購入済みの商品です。" => "이미 구매한 상품입니다.",
            "システムエラーが発生しました。" => "시스템 오류가 발생했습니다.",
            _ => null
        };
        if (builtin != null) return builtin;
        if (labels != null)
        {
            if (labels.Field("mUnits", "ml_name", raw, out var u) && !string.IsNullOrEmpty(u)) return u;
            if (labels.Field("mLayers", "ml_name", raw, out var l) && !string.IsNullOrEmpty(l)) return l;
            if (labels.Field("mSubunits", "ml_name", raw, out var su) && !string.IsNullOrEmpty(su)) return su;
            if (labels.Field("mItems", "ml_name", raw, out var it) && !string.IsNullOrEmpty(it)) return it;
            if (labels.Field("mCurrencies", "ml_name", raw, out var cur) && !string.IsNullOrEmpty(cur)) return cur;
            if (labels.Field("mArtPieces", "ml_name", raw, out var art) && !string.IsNullOrEmpty(art)) return art;
            if (labels.Field("mEquipments", "ml_name", raw, out var eq) && !string.IsNullOrEmpty(eq)) return eq;
            if (labels.Field("mSchools", "ml_name", raw, out var sc) && !string.IsNullOrEmpty(sc)) return sc;
            if (labels.Field("mTextConfig", "ml_value", raw, out var tc) && !string.IsNullOrEmpty(tc)) return tc;
            if (labels.Master(raw, out var ms) && !string.IsNullOrEmpty(ms)) return ms;
        }
        if (depth < 3 && dictionary != null && TryTranslate(dictionary, raw, out var rec, depth + 1, labels: labels) && !string.IsNullOrEmpty(rec))
            return rec;
        return raw;
    }

    private static bool TryExtendedFormatRules(Dictionary<string, string> dictionary, string original, LabelSources labels, int depth, out string translated)
    {
        translated = null;
        if (string.IsNullOrEmpty(original)) return false;
        Match m;

        if (original.EndsWith("不足", StringComparison.Ordinal) && (m = MissingAmount.Match(original)).Success
            && dictionary.TryGetValue("不足", out string missing))
        {
            translated = m.Groups["n"].Value + " " + missing;
            return true;
        }

        // Error codes & auth notices
        if (original.Contains("エラーコード", StringComparison.Ordinal))
        {
            if ((m = ErrorCodeParen.Match(original)).Success)
            {
                translated = $"(오류 코드:{m.Groups["c"].Value})";
                return true;
            }
            if ((m = ErrorCodeBracketMsg.Match(original)).Success)
            {
                string msg = ResolveSlot(dictionary, labels, m.Groups["msg"].Value, depth);
                string nl = m.Groups["nl"].Value;
                translated = $"{msg}{nl}{nl}[오류 코드:{m.Groups["c"].Value}]";
                return true;
            }
            if ((m = ErrorCodeDash.Match(original)).Success)
            {
                translated = $"오류 코드 - {m.Groups["c"].Value}";
                return true;
            }
        }
        if (original.Contains("(コード", StringComparison.Ordinal) &&
            (m = ErrorCodeJpParenMsg.Match(original)).Success)
        {
            string msg = ResolveSlot(dictionary, labels, m.Groups["msg"].Value, depth);
            translated = $"{msg}(코드: {m.Groups["c"].Value})";
            return true;
        }
        if (original.StartsWith("ログインの有効期限が切れました。", StringComparison.Ordinal) &&
            (m = LoginExpiredNotice.Match(original)).Success)
        {
            string nl = m.Groups["nl"].Value;
            translated = $"로그인 유효 기간이 지났습니다.({m.Groups["c"].Value}){nl}게임을 종료하고 DMM GAMES PLAYER를 재시작해 주세요.";
            return true;
        }

        // AP/BP ratios & consumption
        if (original.StartsWith("1APあたり", StringComparison.Ordinal))
        {
            if ((m = PerApBpBoth.Match(original)).Success)
            {
                translated = $"AP 1당 {m.Groups["a"].Value}, BP 1당 {m.Groups["b"].Value}";
                return true;
            }
            if ((m = PerApOnly.Match(original)).Success)
            {
                translated = $"AP 1당 {m.Groups["a"].Value}";
                return true;
            }
        }
        if (original.StartsWith("1BPあたり", StringComparison.Ordinal) &&
            (m = PerBpOnly.Match(original)).Success)
        {
            translated = $"BP 1당 {m.Groups["b"].Value}";
            return true;
        }
        if (original.StartsWith("消費", StringComparison.Ordinal) &&
            (m = ConsumeApBp.Match(original)).Success)
        {
            translated = $"소모 {m.Groups["kind"].Value} {m.Groups["a"].Value}/{m.Groups["b"].Value}";
            return true;
        }

        // Synthesis, Dungeon boots, Season, Challenge, Rank, Passive, Team, Step, Pattern, Floor
        if (original.StartsWith("1回の一括合成で", StringComparison.Ordinal) &&
            (m = BulkSynthMax.Match(original)).Success)
        {
            translated = $"1회 일괄 합성으로 선택할 수 있는 재료는 최대 {m.Groups["n"].Value}체입니다.";
            return true;
        }
        if (original.StartsWith("<color=#F64873>", StringComparison.OrdinalIgnoreCase) &&
            original.Contains("を開始しました！", StringComparison.Ordinal) &&
            (m = SeasonNoticeGeneric.Match(original)).Success)
        {
            string name = ResolveSlot(dictionary, labels, m.Groups["name"].Value, depth);
            translated = $"<color=#F64873>{name}</color> 시작!{m.Groups["nl"].Value}층의 가장 깊은 곳에 도전하세요";
            return true;
        }
        if (original.StartsWith("CHALLENGE", StringComparison.Ordinal) &&
            (m = ChallengeEquiv.Match(original)).Success)
        {
            translated = $"CHALLENGE{m.Groups["n"].Value}급!";
            return true;
        }
        if (original.StartsWith("Rank", StringComparison.Ordinal) && original.Contains('級'))
        {
            if ((m = RankGradeRange.Match(original)).Success)
            {
                translated = $"Rank{m.Groups["g"].Value}급: Rank{m.Groups["a"].Value}-{m.Groups["b"].Value}";
                return true;
            }
            if ((m = RankGradeTop.Match(original)).Success)
            {
                translated = $"Rank{m.Groups["g"].Value}급/상위 {m.Groups["top"].Value}";
                return true;
            }
            if ((m = RankGradeOnly.Match(original)).Success)
            {
                translated = $"Rank{m.Groups["g"].Value}급";
                return true;
            }
        }
        if (original.EndsWith("増加", StringComparison.Ordinal) &&
            (m = PercentIncrease.Match(original)).Success)
        {
            translated = $"{m.Groups["n"].Value}% 증가";
            return true;
        }
        if (original.EndsWith("前", StringComparison.Ordinal) &&
            (m = AgoTime.Match(original)).Success)
        {
            string unit = m.Groups["u"].Value switch
            {
                "年" => "년", "ヶ月" or "か月" => "개월", "日" => "일", "時間" => "시간", "分" => "분", _ => m.Groups["u"].Value
            };
            translated = $"{m.Groups["n"].Value}{unit} 전";
            return true;
        }
        if (original.EndsWith("倍速", StringComparison.Ordinal) &&
            (m = SpeedMult.Match(original)).Success)
        {
            translated = $"{m.Groups["n"].Value}배속";
            return true;
        }
        if (original.EndsWith("日", StringComparison.Ordinal) &&
            (m = BareDays.Match(original)).Success)
        {
            translated = $"{m.Groups["n"].Value}일";
            return true;
        }
        if (original.EndsWith("秒", StringComparison.Ordinal) &&
            (m = BareSeconds.Match(original)).Success)
        {
            translated = $"{m.Groups["n"].Value}초";
            return true;
        }
        if (original.EndsWith("点", StringComparison.Ordinal) &&
            (m = BarePoints.Match(original)).Success)
        {
            translated = $"{m.Groups["n"].Value}점";
            return true;
        }
        if (original.EndsWith("日後にGET", StringComparison.Ordinal) &&
            (m = GetAfterDays.Match(original)).Success)
        {
            translated = $"{m.Groups["n"].Value}일 후 획득";
            return true;
        }
        if (original.EndsWith("段階強化で解放", StringComparison.Ordinal) &&
            (m = EnhanceStageUnlock.Match(original)).Success)
        {
            translated = $"{m.Groups["n"].Value}단계 강화 시 해금";
            return true;
        }
        if (original.StartsWith("ステップ", StringComparison.Ordinal) &&
            (m = StepNumber.Match(original)).Success)
        {
            translated = $"스텝 {m.Groups["n"].Value}";
            return true;
        }
        if (original.StartsWith("チュートリアル", StringComparison.Ordinal) &&
            (m = TutorialComplete.Match(original)).Success)
        {
            translated = $"튜토리얼 {m.Groups["n"].Value}: 완료";
            return true;
        }
        if (original.StartsWith("チーム", StringComparison.Ordinal) &&
            (m = TeamNumber.Match(original)).Success)
        {
            translated = m.Groups["in"].Success
                ? $"팀 {m.Groups["n"].Value}{m.Groups["nl"].Value}에 편성 중"
                : $"팀 {m.Groups["n"].Value}";
            return true;
        }
        if (original.StartsWith("パターン", StringComparison.Ordinal) &&
            (m = PatternNumber.Match(original)).Success)
        {
            translated = $"패턴 {m.Groups["n"].Value}";
            return true;
        }
        if (original.StartsWith("パッシブ", StringComparison.Ordinal) &&
            (m = PassiveIndexed.Match(original)).Success)
        {
            string n = m.Groups["n"].Value;
            translated = m.Groups["rest"].Value switch
            {
                "" => $"패시브 {n}",
                "に効果が追加されました" => $"패시브 {n}에 효과가 추가되었습니다",
                "の効果ランクのみ抽選します" => $"패시브 {n}의 효과 랭크만 추첨합니다",
                "の効果内容と効果ランクを抽選します" => $"패시브 {n}의 효과 내용과 효과 랭크를 추첨합니다",
                "の新たに抽選された効果を破棄します" => $"패시브 {n}의 새로 추첨된 효과를 폐기합니다",
                "を新たに抽選された効果で上書きします" => $"패시브 {n}에 새로 추첨된 효과를 덮어씁니다",
                "を新たに抽選された効果で上書きしますか？" => $"패시브 {n}에 새로 추첨된 효과를 덮어쓰시겠습니까?",
                _ => null
            };
            if (translated != null) return true;
        }
        if (original.StartsWith("追加素材を使用して一定ランク以上が確定した状態で", StringComparison.Ordinal) &&
            (m = PassiveExtraMaterial.Match(original)).Success)
        {
            translated = $"추가 재료를 사용하여 일정 랭크 이상을 확정한 상태로{m.Groups["nl"].Value}패시브 {m.Groups["n"].Value}의 효과 내용과 효과 랭크를 추첨합니다";
            return true;
        }
        if (original.StartsWith("フロア", StringComparison.Ordinal) &&
            (m = FloorColon.Match(original)).Success)
        {
            translated = $"층: {m.Groups["n"].Value}";
            return true;
        }
        if (original.StartsWith("ミュージアムレベル", StringComparison.Ordinal) &&
            (m = MuseumLevelOpen.Match(original)).Success)
        {
            translated = $"미술관 레벨 {m.Groups["n"].Value} 달성 시 개방";
            return true;
        }
        if (original.StartsWith("信愛度Lv", StringComparison.Ordinal) &&
            (m = AffinityDegreeUnlock.Match(original)).Success)
        {
            translated = $"신애도 Lv{m.Groups["n"].Value} 이상 달성 시 해금";
            return true;
        }
        if (original.StartsWith("全", StringComparison.Ordinal) && original.EndsWith("件", StringComparison.Ordinal) &&
            (m = TotalItemsCount.Match(original)).Success)
        {
            translated = $"전체 {m.Groups["n"].Value}건";
            return true;
        }
        if (original.StartsWith("提供される", StringComparison.Ordinal) &&
            (m = NoneProvided.Match(original)).Success)
        {
            string kind = ResolveSlot(dictionary, labels, m.Groups["kind"].Value, depth);
            translated = $"{kind} 제공 없음";
            return true;
        }
        if (original.StartsWith("獲得数は", StringComparison.Ordinal) &&
            (m = ClearRankRange.Match(original)).Success)
        {
            translated = $"획득 수량은 클리어 랭크 {m.Groups["a"].Value}~{m.Groups["b"].Value}에 적용됩니다";
            return true;
        }
        if (original.StartsWith("発現率", StringComparison.Ordinal) &&
            (m = ManifestRate.Match(original)).Success)
        {
            translated = $"발현 확률: {m.Groups["pct"].Value}%";
            return true;
        }
        if (original.StartsWith("達成度 ", StringComparison.Ordinal) &&
            (m = AchievementPct.Match(original)).Success)
        {
            translated = $"달성도 {m.Groups["pct"].Value}%";
            return true;
        }
        if (original.StartsWith("シーカーズブーツ", StringComparison.Ordinal))
        {
            if ((m = SeekersBootsAuto.Match(original)).Success)
            {
                translated = $"시커즈 부츠를 <color=#F64873>【{m.Groups["n"].Value}】</color>개 소비하여{m.Groups["nl"].Value}자동으로 탐색합니다";
                return true;
            }
            if ((m = SeekersBootsLack.Match(original)).Success)
            {
                translated = $"시커즈 부츠가 부족합니다{m.Groups["nl"].Value}일괄 탐색에는 <color=#F64873>【{m.Groups["n"].Value}】</color>개가 필요합니다";
                return true;
            }
        }
        if (original.StartsWith("アイテムを消費してボックス内を", StringComparison.Ordinal) &&
            (m = BoxOpenedCount.Match(original)).Success)
        {
            translated = $"아이템을 소비하여 박스를 {m.Groups["n"].Value}회 개봉했습니다";
            return true;
        }
        if (original.StartsWith("イマージュ", StringComparison.Ordinal))
        {
            if ((m = ImajuSpeciesCount.Match(original)).Success)
            {
                translated = $"이마쥬({m.Groups["n"].Value}종)";
                return true;
            }
            if ((m = ImajuPartingSilver.Match(original)).Success)
            {
                translated = $"이마쥬 {m.Groups["n"].Value}체와 이별하고 은화 {m.Groups["silver"].Value}을(를) 획득했습니다";
                return true;
            }
        }
        if (original.StartsWith("※", StringComparison.Ordinal))
        {
            if ((m = GenericLvNote.Match(original)).Success)
            {
                string kind = ResolveSlot(dictionary, labels, m.Groups["kind"].Value, depth);
                translated = $"※{kind} 레벨 {m.Groups["lv"].Value} 기준";
                return true;
            }
            if ((m = RateTableDisclaimer.Match(original)).Success)
            {
                string kind = ResolveSlot(dictionary, labels, m.Groups["kind"].Value, depth);
                translated = $"※{kind}별로 표시되는 제공 확률은 표시상 소수점 제4자리에서 버림 처리되므로, 모두 합산해도 100%가 되지 않을 수 있습니다.";
                return true;
            }
        }
        if (original.Contains("シールド ", StringComparison.Ordinal) && original.Contains("エレメント<color=", StringComparison.Ordinal) &&
            (m = ShieldElemReduce.Match(original)).Success)
        {
            static string ElemName(string raw, Dictionary<string, string> dict, LabelSources lbs, int d) => raw switch
            {
                "物理" => "물리", "魔法" => "마법", "火" or "炎" => "불", "水" => "물",
                "風" => "바람", "雷" => "번개", "光" => "빛", "闇" => "어둠",
                _ => ResolveSlot(dict, lbs, raw, d)
            };
            string sh = ElemName(m.Groups["sh"].Value, dictionary, labels, depth);
            string el = ElemName(m.Groups["el"].Value, dictionary, labels, depth);
            translated = $"{sh} 실드 {el} 엘리먼트 <color={m.Groups["c"].Value}>{m.Groups["pct"].Value}%</color> 경감";
            return true;
        }
        if (original.Contains("に属する藝術家のスタイルを", StringComparison.Ordinal) &&
            (m = SchoolStyleAcquire.Match(original)).Success)
        {
            string school = ResolveSlot(dictionary, labels, m.Groups["school"].Value, depth);
            translated = $"{school} 소속 예술가의 스타일 {m.Groups["n"].Value}종 획득";
            return true;
        }
        if (original.Contains("のゲージがボーナス", StringComparison.Ordinal) &&
            (m = GaugeBonusGrant.Match(original)).Success)
        {
            string name = ResolveSlot(dictionary, labels, m.Groups["name"].Value, depth);
            translated = m.Groups["grant"].Success
                ? $"{name}의 게이지가 보너스로 부여"
                : $"{name}의 게이지가 보너스";
            return true;
        }
        if (original.Contains("の限界突破が", StringComparison.Ordinal) &&
            (m = LimitBreakCond.Match(original)).Success)
        {
            string name = ResolveSlot(dictionary, labels, m.Groups["name"].Value, depth);
            translated = $"{name}의 한계 돌파가 {m.Groups["n"].Value} 이상";
            return true;
        }
        if (original.EndsWith("が開放されました", StringComparison.Ordinal) &&
            (m = GenericOpened.Match(original)).Success)
        {
            string name = ResolveSlot(dictionary, labels, m.Groups["name"].Value, depth);
            translated = $"{name} 개방 완료";
            return true;
        }
        if (original.EndsWith("を確認しますか?", StringComparison.Ordinal) || original.EndsWith("を確認しますか？", StringComparison.Ordinal))
        {
            if ((m = ConfirmTarget.Match(original)).Success)
            {
                string name = ResolveSlot(dictionary, labels, m.Groups["name"].Value, depth);
                translated = $"{name}{ParticleEulReul(name)} 확인하시겠습니까?";
                return true;
            }
        }
        if (original.EndsWith("を開封", StringComparison.Ordinal) &&
            (m = OpenBoxTarget.Match(original)).Success)
        {
            string name = ResolveSlot(dictionary, labels, m.Groups["name"].Value, depth);
            translated = $"{name} 개봉";
            return true;
        }
        if (original.EndsWith("日目）", StringComparison.Ordinal) || original.EndsWith("日目)", StringComparison.Ordinal))
        {
            if ((m = ParenDayCount.Match(original)).Success)
            {
                string name = ResolveSlot(dictionary, labels, m.Groups["name"].Value, depth);
                translated = $"{name}({m.Groups["n"].Value}일차)";
                return true;
            }
        }
        if (original.EndsWith("日分）", StringComparison.Ordinal) || original.EndsWith("日分)", StringComparison.Ordinal))
        {
            if ((m = ParenMaxDays.Match(original)).Success)
            {
                string name = ResolveSlot(dictionary, labels, m.Groups["name"].Value, depth);
                translated = $"{name}(최대 {m.Groups["n"].Value}일치)";
                return true;
            }
        }
        if (original.EndsWith("開放", StringComparison.Ordinal) &&
            (m = GenericOpenShort.Match(original)).Success)
        {
            string rawName = m.Groups["name"].Value;
            string name = ResolveSlot(dictionary, labels, rawName, depth);
            if (name != rawName)
            {
                translated = $"{name} 개방";
                return true;
            }
        }

        // Composition-fragment full sentences
        if (original.Contains("応援イマージュに編成しますか？", StringComparison.Ordinal) &&
            (m = RaidSupportUnassign.Match(original)).Success)
        {
            string pre = m.Groups["deploy"].Success ? "출격 시 " : "";
            string nl = m.Groups["nl"].Value;
            translated = $"{pre}팀 {m.Groups["n"].Value}{nl}에서 편성을 해제하고{nl}응원 이마쥬로 편성하시겠습니까?";
            return true;
        }
        if (original.Contains("を分解して", StringComparison.Ordinal) &&
            (m = EquipDisassembleConfirm.Match(original)).Success)
        {
            string item = ResolveSlot(dictionary, labels, m.Groups["item"].Value, depth);
            translated = $"{item}{ParticleEulReul(item)} 분해하여{m.Groups["nl"].Value}다음 아이템을 획득하시겠습니까?";
            return true;
        }
        if (original.EndsWith("が選択されています", StringComparison.Ordinal) &&
            (m = EquipDisassembleWarn.Match(original)).Success)
        {
            string kind = m.Groups["kind"].Value == "スター付きの" ? "스타가 붙은 " : "고레어리티 ";
            string item = ResolveSlot(dictionary, labels, m.Groups["item"].Value, depth);
            translated = $"{kind}{item}이(가) 선택되어 있습니다";
            return true;
        }
        if (original.EndsWith("】の編成を解散します", StringComparison.Ordinal) &&
            (m = DeckDissolveMsg.Match(original)).Success)
        {
            string team = m.Groups["team"].Value;
            if (team.StartsWith("チーム", StringComparison.Ordinal) && team.Length > 3)
            {
                bool allDigits = true;
                for (int i = 3; i < team.Length; i++)
                    if (team[i] is < '0' or > '9') { allDigits = false; break; }
                if (allDigits) team = "팀 " + team.Substring(3);
            }
            translated = $"【{team}】의 편성을 해산합니다";
            return true;
        }
        if (original.EndsWith("】を展示しました", StringComparison.Ordinal) &&
            (m = MuseumExhibitMsg.Match(original)).Success)
        {
            string rawArt = m.Groups["art"].Value;
            string art = labels != null && labels.Field("mArtPieces", "ml_name", rawArt, out var a) && !string.IsNullOrEmpty(a)
                ? a : ResolveSlot(dictionary, labels, rawArt, depth);
            translated = $"【{art}】{ParticleEulReul(art)} 전시했습니다";
            return true;
        }
        if (original.EndsWith("新たな信愛ストーリーが解放されました。", StringComparison.Ordinal) &&
            (m = AffinityStoryUnlock.Match(original)).Success)
        {
            string unit = ResolveSlot(dictionary, labels, m.Groups["unit"].Value, depth);
            translated = $"{unit}의{m.Groups["nl"].Value}새로운 신애 스토리가 해금되었습니다.";
            return true;
        }
        if (original.EndsWith("を獲得しました", StringComparison.Ordinal) &&
            (m = StyleAlreadyOwnedConvert.Match(original)).Success)
        {
            string head = m.Groups["head"].Value == "スタイル所持済のため"
                ? "스타일을 이미 보유 중이므로"
                : "스타일 첫 획득 후 교환분은 자동으로 변환되어";
            string item = ResolveSlot(dictionary, labels, m.Groups["item"].Value, depth);
            translated = $"{head}{m.Groups["nl"].Value}{item}{ParticleEulReul(item)} 획득했습니다";
            return true;
        }
        if (original.EndsWith(" を入手で解放", StringComparison.Ordinal) &&
            (m = ItemAcquireUnlock.Match(original)).Success)
        {
            string item = ResolveSlot(dictionary, labels, m.Groups["item"].Value, depth);
            translated = $"{item} 획득 시 해금";
            return true;
        }
        if (original.StartsWith("最終更新日", StringComparison.Ordinal) &&
            (m = LastUpdatedDate.Match(original)).Success)
        {
            translated = $"최종 갱신일: {m.Groups["date"].Value}";
            return true;
        }
        if ((original.StartsWith("弱点エレメント攻撃(", StringComparison.Ordinal) ||
             original.StartsWith("すれ違いバフ数(", StringComparison.Ordinal)) &&
            (m = ScoreBonusCategory.Match(original)).Success)
        {
            string kind = m.Groups["kind"].Value == "弱点エレメント攻撃" ? "약점 엘리먼트 공격" : "스쳐지나감 버프 수";
            string val = ResolveSlot(dictionary, labels, m.Groups["v"].Value, depth);
            translated = $"{kind}({val})";
            return true;
        }
        if (original.StartsWith("毎月", StringComparison.Ordinal) &&
            (m = MonthlyResetDay.Match(original)).Success)
        {
            translated = $"매월 {m.Groups["d"].Value}일에 초기화";
            return true;
        }
        if (original.StartsWith("同一アクセサリか", StringComparison.Ordinal) &&
            (m = EquipLimitBreakMsg.Match(original)).Success)
        {
            string item = ResolveSlot(dictionary, labels, m.Groups["item"].Value, depth);
            translated = $"동일 액세서리 또는 {item}{ParticleEulReul(item)} 소비하여 액세서리 한계 돌파를 진행합니다";
            return true;
        }

        // Track 8: Live server-generated Present Box & maintenance marquee patterns
        if (original.EndsWith("人気ランキング上位記念", StringComparison.Ordinal) &&
            (m = PopularityRankingGift.Match(original)).Success)
        {
            string d = m.Groups["date"].Value.Replace("月", "월 ").Replace("日", "일");
            translated = $"{d} 인기 랭킹 상위 기념";
            return true;
        }
        if (original.EndsWith("予定公開記念プレゼント", StringComparison.Ordinal) &&
            (m = MonthlyScheduleGift.Match(original)).Success)
        {
            string yr = m.Groups["y"].Success ? $"{m.Groups["y"].Value}년 " : "";
            translated = $"{yr}{m.Groups["m"].Value}월 일정 공개 기념 선물";
            return true;
        }
        if (original.EndsWith("お休みのお詫び", StringComparison.Ordinal) &&
            (m = MonthlyScheduleApology.Match(original)).Success)
        {
            string yr = m.Groups["y"].Success ? $"{m.Groups["y"].Value}년 " : "";
            translated = $"{yr}{m.Groups["m"].Value}월 일정 공지 휴재 사과 보상";
            return true;
        }
        if (original.StartsWith("期限切れの", StringComparison.Ordinal) && original.EndsWith("に変換されました", StringComparison.Ordinal) &&
            (m = ExpiredItemConverted.Match(original)).Success)
        {
            string item = ResolveSlot(dictionary, labels, m.Groups["item"].Value, depth);
            string cur = ResolveSlot(dictionary, labels, m.Groups["cur"].Value, depth);
            translated = $"기한 만료된 {item}이(가) {cur}{ParticleEuroRo(cur)} 변환되었습니다";
            return true;
        }
        if (original.Contains("メンテナンスご協力のお礼", StringComparison.Ordinal) &&
            (m = MaintenanceApologyDated.Match(original)).Success)
        {
            string d = m.Groups["date"].Value.Replace("月", "월 ").Replace("日", "일");
            translated = m.Groups["bug"].Success
                ? $"{d} 점검 협조 감사 및 오류 보상"
                : $"{d} 점검 협조 감사 보상";
            return true;
        }
        if (original.Contains("時よりメンテナンスを実施いたします。", StringComparison.Ordinal))
        {
            // Maintenance marquee may repeat the same notice separated by fullwidth spaces.
            var parts = Regex.Split(original, @"[ 　]{4,}");
            if (parts.Length >= 1 && parts.All(p => MaintenanceMarquee.IsMatch(p)))
            {
                var rendered = parts.Select(p =>
                {
                    var mm = MaintenanceMarquee.Match(p);
                    string t = mm.Groups["time"].Value;
                    string suffix = t.Contains(':') ? "부터" : "시부터";
                    return $"{t}{suffix} 점검을 진행합니다. 자세한 내용은 공지사항에서 확인해 주세요.";
                });
                translated = string.Join("　　　　　　", rendered);
                return true;
            }
        }
        if (original.StartsWith("ゲームをプレイするために必要なデータの", StringComparison.Ordinal) &&
            (m = InitialDownloadConfirm.Match(original)).Success)
        {
            translated = $"게임 플레이에 필요한 데이터의\n다운로드를 시작합니다.\n【{m.Groups["size"].Value}】\n";
            if (m.Groups["tail"].Success)
                translated += $"\n<color={m.Groups["c"].Value}>이용 중인 통신 환경에 따라 다운로드에\n시간이 걸릴 수 있습니다.\nWi-Fi 등 통신 상태가 좋은 환경에서\n다운로드하는 것을 권장합니다.</color>";
            return true;
        }
        if (original.StartsWith("ゲームデータの一括ダウンロードができます。", StringComparison.Ordinal) &&
            (m = BatchDownloadConfirm.Match(original)).Success)
        {
            translated = $"게임 데이터를 일괄 다운로드할 수 있습니다.\n다운로드하시겠습니까?\n{m.Groups["open"].Value}{m.Groups["size"].Value}{m.Groups["close"].Value}\n";
            if (m.Groups["tail"].Success)
                translated += $"\n<color={m.Groups["c"].Value}>※Wi-Fi에 연결된 환경에서 실행하는 것을 권장합니다.\n※일괄 다운로드를 하면 일부 로딩이 빨라집니다.</color>";
            return true;
        }
        return false;
    }
}
