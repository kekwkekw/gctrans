using GCCanvas;
using GCCanvas.Patches;
using GCCanvas.Services;
using TMPro;
using UnityEngine;

internal static class TextConfigTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static void Run()
    {
        var matcher = new TextConfigMatcher();
        const string source = "本日あと3回";
        void Wins(string expected) =>
            Check(matcher.Match(10, source)?.Key == expected, "Expected winner " + expected);

        matcher.Observe(10, "本日あと{0}回", null, "specific");
        matcher.Observe(10, "本日{0}回", null, "broad");
        Wins("specific");
        matcher.Observe(10, "本日あと{0}{1}回", null, "adjacent");
        Wins("specific");
        matcher.Observe(10, "本日あと{1}回", null, "recent");
        Wins("recent");
        matcher.Observe(10, source, "오늘 3회 남음", "literal");
        matcher.Observe(10, "本日あと{0}回", null, "later");
        Wins("literal");
        Check(matcher.Match(10, "1,000") == null, "Counter hijacked");
        Check(matcher.Match(16, source)?.Key == "literal", "Expired on last valid frame");
        Check(matcher.Match(17, source) == null && matcher.Count == 0, "Expired entries retained");

        foreach (var (template, value) in new[] {
            ("{0}", "任意"), ("{0}{1}", "任意"), ("{0} / {1}", "1 / 3"),
            ("{0}の{1}", "草上の昼食"), ("{0}日{1}", "記念日"), ("{0}人", "芸術家の友人"),
            ("{0}回", "あと4回"), ("{0}位", "順位"), ("残り" + string.Concat(Enumerable.Repeat("{0}", 13)), "残り1") })
        {
            matcher.Clear();
            matcher.Observe(10, template, null, "weak");
            Check(matcher.Match(10, value) == null, "Matched weak template " + template);
        }
        matcher.Clear();
        for (int i = 0; i <= TextConfigMatcher.Capacity; i++)
            matcher.Observe(20, "候補" + i, "후보" + i, i.ToString());
        Check(matcher.Count == 32 && matcher.Match(20, "候補0") == null &&
            matcher.Match(20, "候補1")?.Key == "1" && matcher.Match(20, "候補32")?.Key == "32", "Ring eviction");
        matcher.Observe(27, "新規", null, "only");
        Check(matcher.Count == 1, "Observe did not prune expired entries");
        matcher.Clear();
        Check(matcher.Match(27, "新規") == null, "Clear retained observations");

        const string templateA = "あと{0}回", templateB = "本日あと{0}回";
        static MasterDataTranslator Edition(string prefix) => new(new()
        {
            ["mTextConfig"] = new() { ["ml_value[]"] = new()
            {
                [templateA] = prefix + "{0}회", [templateB] = prefix + "오늘 {0}회", [source] = prefix + "세 번"
            } }
        }, ["mTextConfig"]);
        Plugin.Trans.Mapper = Edition("A");
        TranslationState.IsEnabled = true;
        TextConfigPatch.Initialize();
        TextConfigPatch.Observe(templateA, "A");
        var labels = Enumerable.Range(0, 5).Select(_ => new TMP_Text()).ToArray();
        for (int i = 0; i < labels.Length; i++)
        {
            var label = labels[i];
            label.SetText($"あと{i}回");
            Check(TextConfigPatch.TryGet(label, label.text, out var result) && result == $"A{i}회" &&
                label.Visible == result && label.text == $"あと{i}回", "Repeated assignment " + i);
            Time.frameCount++;
        }
        TextConfigPatch.Observe(source, "literal");
        TextConfigPatch.Observe(templateB, "B");
        TextConfigPatch.Observe("本日{0}回", "broad");
        labels[0].Set(source);
        labels[1].Set("本日あと4回");
        labels[2].Set("1,000");
        Check(labels[0].Visible == "A세 번" && labels[1].Visible == "A오늘 4회" &&
            !TextConfigPatch.TryGet(labels[2], "あと2回", out _), "Precedence or recycled label");
        TextConfigPatch.Forget(labels[3].GetInstanceID());
        Plugin.Trans.Mapper = Edition("B");
        UiPatch.Publish(new());
        UiPatch.RefreshActiveTexts();
        Check(!TextConfigPatch.TryGet(labels[3], "あと3回", out _), "Publish revived a forgotten binding");
        Check(labels[0].Visible == "B세 번" && labels[1].Visible == "B오늘 4회" &&
            labels[2].Visible == "1,000" && labels[4].Visible == "B4회",
            "Publish produced " + string.Join(", ", labels.Select(t => t.Visible)));
        labels[2].Set(source);
        Check(!TextConfigPatch.TryGet(labels[2], source, out _), "Publish retained pending observations");
        TranslationState.IsEnabled = false;
        UiPatch.RefreshActiveTexts();
        Check(labels.All(t => t.Visible == t.text) && labels[0].text == source, "F2 changed native source");
        TranslationState.IsEnabled = true;
        TextConfigPatch.Clear();
        UiPatch.Clear();
        Check(!TextConfigPatch.TryGet(labels[0], source, out _), "Clear retained binding");
        Console.WriteLine("PASS TextConfig ring, specificity, weak anchors, five cells, replacement, Forget, Publish and F2");
    }

    internal static void RunSlotCoverage(
        Dictionary<string, Dictionary<string, Dictionary<string, string>>> master,
        Dictionary<string, string> ui)
    {
        Plugin.Trans.Mapper = new MasterDataTranslator(master, ["*"]);
        UiPatch.Publish(ui);
        TextConfigPatch.Initialize();
        TranslationState.IsEnabled = true;
        var label = new TMP_Text();

        void VerifyCase(string key, string template, string jp, string expectedKo, bool checkExpiredFallback)
        {
            // 1. Within 6-frame TextConfigMatcher window
            TextConfigPatch.Observe(template, key);
            label.Set(jp);
            Check(label.Visible == expectedKo, $"[Active {key}] {jp} -> {label.Visible} (expected {expectedKo})");
            Check(UiPatch.ReadBuffer(label) == jp, $"[Buffer {key}] native buffer mutated");

            // 2. F2 round-trip
            TranslationState.IsEnabled = false;
            UiPatch.RefreshActiveTexts();
            Check(label.Visible == jp, $"[F2 OFF {key}] {label.Visible} != {jp}");
            TranslationState.IsEnabled = true;
            UiPatch.RefreshActiveTexts();
            Check(label.Visible == expectedKo, $"[F2 ON {key}] {label.Visible} != {expectedKo}");

            // 3. After >6-frame async popup expiration
            if (checkExpiredFallback)
            {
                Time.frameCount += TextConfigMatcher.MaxFrameAge + 2;
                label.Set(jp);
                Check(label.Visible == expectedKo, $"[Expired {key}] {jp} -> {label.Visible} (expected {expectedKo})");
            }
        }

        // P0: Present Box incomplete receipt (both overflow & expired reasons)
        VerifyCase(
            "Present_IncompleteReceiptMessage",
            "以下の贈り物を受け取りました。\n<color=#fb293d>一部の贈り物は{0}受け取れませんでした。</color>",
            "以下の贈り物を受け取りました。\n<color=#fb293d>一部の贈り物は所持数が上限に達したため受け取れませんでした。</color>",
            "다음 선물을 수령했습니다.\n<color=#fb293d>일부 선물은 보유 수량이 한도에 도달하여 수령하지 못했습니다.</color>",
            checkExpiredFallback: true);

        VerifyCase(
            "Present_IncompleteReceiptMessage",
            "以下の贈り物を受け取りました。\n<color=#fb293d>一部の贈り物は{0}受け取れませんでした。</color>",
            "以下の贈り物を受け取りました。\n<color=#fb293d>一部の贈り物は有効期限が切れていたため受け取れませんでした。</color>",
            "다음 선물을 수령했습니다.\n<color=#fb293d>일부 선물은 유효 기한이 만료되어 수령하지 못했습니다.</color>",
            checkExpiredFallback: true);

        VerifyCase(
            "Present_IncompleteReceiptMessage_CRLF",
            "以下の贈り物を受け取りました。\r\n<color=#fb293d>一部の贈り物は{0}受け取れませんでした。</color>",
            "以下の贈り物を受け取りました。\r\n<color=#fb293d>一部の贈り物は所持数が上限に達したため受け取れませんでした。</color>",
            "다음 선물을 수령했습니다.\r\n<color=#fb293d>일부 선물은 보유 수량이 한도에 도달하여 수령하지 못했습니다.</color>",
            checkExpiredFallback: true);

        // P0: Present Box converted item (single, separator double, and adjacent numeric-prefix item)
        VerifyCase(
            "Present_ConvertedItem_MessageFormat",
            "{0}×{1:#,0}に変換",
            "銀貨×1,500に変換",
            "은화×1,500(으)로 변환",
            checkExpiredFallback: true);

        VerifyCase(
            "Present_AdditionalConverted_MessageFormat",
            "{0}×{1:#,0}{2}×{3:#,0}に変換",
            "銀貨×500、AP回復薬（小）×2に変換",
            "은화×500、AP 회복약（소）×2(으)로 변환",
            checkExpiredFallback: true);

        string tenPullKo = master["mItems"]["ml_name[]"]["10連プレミアムガチャチケット"];
        VerifyCase(
            "Present_AdditionalConverted_NumericPrefix",
            "{0}×{1:#,0}{2}×{3:#,0}に変換",
            "銀貨×50010連プレミアムガチャチケット×2に変換",
            $"은화×500{tenPullKo}×2(으)로 변환",
            checkExpiredFallback: true);

        // P0: Gacha confirm & lack (both with and without trailing 。)
        VerifyCase(
            "Gacha_Confirmation_Message_Format",
            "<color=#fb293d>{0}</color> を <color=#fb293d>{1}{2}</color> 消費して\n<color=#fb293d>{3}回</color> 引きますか？",
            "<color=#fb293d>藝晶石</color> を <color=#fb293d>3,000個</color> 消費して\n<color=#fb293d>10回</color> 引きますか？",
            "<color=#fb293d>예정석</color>을(를) <color=#fb293d>3,000개</color> 소모하여\n<color=#fb293d>10회</color> 뽑으시겠습니까?",
            checkExpiredFallback: true);

        VerifyCase(
            "Gacha_Lack_Message_Format",
            "<color=#fb293d>{0}</color> が不足しています。\n<color=#fb293d>{1}{2}</color> の <color=#fb293d>{0}</color> が必要です。",
            "<color=#fb293d>プレミアムガチャチケット</color> が不足しています。\n<color=#fb293d>1枚</color> の <color=#fb293d>プレミアムガチャチケット</color> が必要です。",
            "<color=#fb293d>프리미엄 가챠 티켓</color>이(가) 부족합니다.\n<color=#fb293d>1장</color>의 <color=#fb293d>프리미엄 가챠 티켓</color>이(가) 필요합니다.",
            checkExpiredFallback: true);

        VerifyCase(
            "Gacha_Lack_NoPeriod",
            "<color=#fb293d>{0}</color> が不足しています\n<color=#fb293d>{1}{2}</color> の <color=#fb293d>{0}</color> が必要です",
            "<color=#fb293d>藝晶石</color> が不足しています\n<color=#fb293d>3,000個</color> の <color=#fb293d>藝晶石</color> が必要です",
            "<color=#fb293d>예정석</color> 부족\n<color=#fb293d>3,000개</color> 필요: <color=#fb293d>예정석</color>",
            checkExpiredFallback: true);

        // P0: Quest / re-battle shortage (red text)
        VerifyCase(
            "Quest_Shortage_Red",
            "<color=#fb293d>{0} が {1} 不足しています</color>",
            "<color=#fb293d>銀貨 が 500個 不足しています</color>",
            "<color=#fb293d>은화이(가) 500개 부족합니다</color>",
            checkExpiredFallback: true);

        VerifyCase(
            "Quest_Deploy_Shortage",
            "<color=#fb293d>{0}</color> が不足しているため\nこのクエストには出撃できません",
            "<color=#fb293d>AP回復薬（小）</color> が不足しているため\nこのクエストには出撃できません",
            "<color=#fb293d>AP 회복약（소）</color>이(가) 부족하여\n이 퀘스트에는 출격할 수 없습니다",
            checkExpiredFallback: true);

        // P0: Paid stone expiry red warning (Japanese DateTime specifier)
        VerifyCase(
            "PaidStone_Expiry",
            "利用期限の迫った有償藝晶石があります。\n\n<color=#fb293d>{0:MM月dd日 HH時mm分}に消失しますのでご注意ください。</color>",
            "利用期限の迫った有償藝晶石があります。\n\n<color=#fb293d>12月31日 23時59分に消失しますのでご注意ください。</color>",
            "사용 기한이 다가오는 유료 예정석이 있습니다.\n\n<color=#fb293d>12월 31일 23시 59분에 소멸하므로 주의해 주세요.</color>",
            checkExpiredFallback: true);

        // P1: Weekly reset with conflicting weekday 火 (must resolve to 화, NEVER 불!)
        VerifyCase(
            "Quest_LimitedCount_ErrorMessage_WeeklyReset",
            "挑戦回数は 毎週{0}曜日 {1:HH:mm} にリセットされます。",
            "挑戦回数は 毎週火曜日 05:00 にリセットされます。",
            "도전 횟수는 매주 화요일 05:00에 초기화됩니다.",
            checkExpiredFallback: true);

        // P1: Element attribute bonus (カーマイン, 火 -> 불, 水 -> 물 both active & expired!)
        VerifyCase(
            "Equipment_Jukuren_Bonus",
            "{0}属性のボーナス",
            "カーマイン属性のボーナス",
            "카민 속성 보너스",
            checkExpiredFallback: true);

        VerifyCase(
            "Equipment_Jukuren_Bonus_Fire",
            "{0}属性のボーナス",
            "火属性のボーナス",
            "불 속성 보너스",
            checkExpiredFallback: true);

        VerifyCase(
            "Equipment_Jukuren_Bonus_Water",
            "{0}属性のボーナス",
            "水属性のボーナス",
            "물 속성 보너스",
            checkExpiredFallback: true);

        // P1: Material conversion, skill unlock, shop purchase, atelier completion
        VerifyCase(
            "Item_MaterialExchange_Confirm_Message",
            "{0}×{1}を{2}×{3}に変換しますか？",
            "AP回復薬（小）×5をAP回復薬（中）×1に変換しますか？",
            "AP 회복약（소）×5 → AP 회복약（중）×1 변환을 진행하시겠습니까?",
            checkExpiredFallback: true);

        VerifyCase(
            "Unit_Enhance_UpgradePage_Notification_SkillRelease",
            "スキル「{0}」開放",
            "スキル「唯我独尊」開放",
            "스킬 「유아독존」 개방",
            checkExpiredFallback: true);

        VerifyCase(
            "Shop_CompleteFormat",
            "{0}を購入しました。",
            "マンスリーパス1500を購入しました。",
            "월간 패스 1500 구매를 완료했습니다.",
            checkExpiredFallback: true);

        VerifyCase(
            "Atelier_Complete",
            "{0}ができました。藝術家が「調子UP」\n状態だと完成品を2倍獲得できます。",
            "サモトラケのニケができました。藝術家が「調子UP」\n状態だと完成品を2倍獲得できます。",
            "사모트라케의 니케이(가) 완성되었습니다. 예술가가 「컨디션 UP」\n상태라면 완성품을 2배로 획득할 수 있습니다.",
            checkExpiredFallback: true);

        // Atelier artwork priority: クピド must resolve to artwork 큐피드, not subunit 쿠피도
        VerifyCase(
            "Atelier_Complete_Cupid",
            "{0}ができました。藝術家が「調子UP」\n状態だと完成品を2倍獲得できます。",
            "クピドができました。藝術家が「調子UP」\n状態だと完成品を2倍獲得できます。",
            "큐피드이(가) 완성되었습니다. 예술가가 「컨디션 UP」\n상태라면 완성품을 2배로 획득할 수 있습니다.",
            checkExpiredFallback: false);

        // P1: Equipment replace (single & multi-line detail prompt, both-ends slots)
        VerifyCase(
            "Equip_Replace_Detail",
            "{0}の装備品を以下と入れ替えますか？\n\n{1}：{2}",
            "アルテの装備品を以下と入れ替えますか？\n\n装具：鳥籠のイヤリング",
            "아르테의 장비를 다음과 교체하시겠습니까?\n\n장구：새장의 귀걸이",
            checkExpiredFallback: true);

        Time.frameCount += TextConfigMatcher.MaxFrameAge + 2;
        label.Set("アルテの装備品を以下と入れ替えますか？\n\n装具：鳥籠のイヤリング\n装具：朝露のイヤリング");
        Check(label.Visible == "아르테의 장비를 다음과 교체하시겠습니까?\n\n장구：새장의 귀걸이\n장구：아침 이슬의 귀걸이",
            "Multi-line equipment replace fallback: " + label.Visible);

        // P1: Repeat count (active & expired)
        VerifyCase(
            "Repeat_Count",
            "{0}{1}回目",
            "ガチャ3回目",
            "가챠3회째",
            checkExpiredFallback: true);

        // P1: Quest unlock & affinity
        VerifyCase(
            "Quest_NeedClearQuestFormat",
            "{0}をクリアする必要があります。",
            "メインステージ1-1をクリアする必要があります。",
            "메인 스테이지1-1 클리어가 필요합니다.",
            checkExpiredFallback: true);

        VerifyCase(
            "Quest_UnlockCondition_LovePoint",
            "{0}の親密度が{1}以上必要",
            "ゴッホの親密度が5以上必要",
            "고흐의 친밀도가 5 이상 필요",
            checkExpiredFallback: true);

        // P1: Achievement reward (adjacent count+unit)
        VerifyCase(
            "Achievement_Reward",
            "{0} {1:#,0}{2} 達成報酬",
            "メインステージ1-1 100pt 達成報酬",
            "메인 스테이지1-1 100pt 달성 보상",
            checkExpiredFallback: true);

        // P1: Boss quest {NORMAL} / Normal fallback + P2 deadline labels
        label.Set("ボスクエストNormalをクリアする必要があります。");
        Check(label.Visible == "보스 퀘스트 Normal을(를) 클리어해야 합니다.", "Boss quest Normal fallback: " + label.Visible);
        label.Set("ボスクエスト{NORMAL}をクリアする必要があります。");
        Check(label.Visible == "보스 퀘스트 {NORMAL}을 클리어해야 합니다.", "Boss quest literal {NORMAL}: " + label.Visible);
        foreach (var (jp, ko) in new[] { ("受取期限", "수령 기한"), ("受け取り期限", "수령 기한"), ("有効期限", "유효 기한") })
        {
            label.Set(jp);
            Check(label.Visible == ko, $"Deadline label {jp} -> {label.Visible}");
        }

        // Safety guard: Player / Guild names MUST NEVER be dictionary-translated — BOTH active AND expired!
        foreach (var (key, template, jp, expectedKo) in new[]
        {
            ("Friend_Follow", "{0}をフォローしました！", "銀貨をフォローしました！", "銀貨님을 팔로우했습니다!"),
            ("Popup_Guild_Join_MainText", "{0}に加入しますか", "火に加入しますか", "火에 가입하시겠습니까"),
            ("Guild_Kick", "{0}をギルドから追放しますがよろしいですか？\n※追放するとギルドからいなくなります",
                "藝晶石をギルドから追放しますがよろしいですか？\n※追放するとギルドからいなくなります",
                "藝晶石을(를) 길드에서 추방합니다. 계속하시겠습니까?\n※추방하면 길드에서 나가게 됩니다"),
        })
        {
            VerifyCase(key, template, jp, expectedKo, checkExpiredFallback: true);
        }

        // 1.0.6: GCCanvas-only narrow UI overrides (base-up & favorite reset)
        foreach (var (jp, ko) in new[]
        {
            ("必要数", "필요 수"),
            ("※1枠目はリセット対象外", "※1번 슬롯 초기화 제외"),
            ("水・土・日曜日に開放", "수·토·일요일에 개방"),
            ("木・日・月曜日に開放", "목·일·월요일에 개방"),
        })
        {
            label.Set(jp);
            Check(label.Visible == ko, $"[1.0.6 UI] {jp} -> {label.Visible} (expected {ko})");
            TranslationState.IsEnabled = false;
            UiPatch.RefreshActiveTexts();
            Check(label.Visible == jp, $"[1.0.6 F2 OFF] {jp} -> {label.Visible}");
            TranslationState.IsEnabled = true;
            UiPatch.RefreshActiveTexts();
            Check(label.Visible == ko, $"[1.0.6 F2 ON] {jp} -> {label.Visible}");
        }

        // 1.0.6: Bulk download confirmation (both Wi-Fi variants, LF & CRLF, F2 round-trip)
        foreach (string nl in new[] { "\n", "\r\n" })
        {
            string bulk1 = $"ゲームデータの一括ダウンロードができます。{nl}ダウンロードを行ってもよろしいですか？{nl}（29,696 MB）{nl}{nl}<color=#fb293d>※Wi-Fi接続環境下での実行をお勧めします。{nl}※一括ダウンロードをすることで特定のロードが速くなります。</color>";
            string bulk1Ko = $"게임 데이터를 일괄 다운로드할 수 있습니다.{nl}다운로드하시겠습니까?{nl}（29,696 MB）{nl}{nl}<color=#fb293d>※Wi-Fi에 연결된 환경에서 실행하는 것을 권장합니다.{nl}※일괄 다운로드를 하면 일부 로딩이 빨라집니다.</color>";
            label.Set(bulk1);
            Check(label.Visible == bulk1Ko, $"[Bulk1] {label.Visible}");
            TranslationState.IsEnabled = false;
            UiPatch.RefreshActiveTexts();
            Check(label.Visible == bulk1, $"[Bulk1 F2 OFF] {label.Visible}");
            TranslationState.IsEnabled = true;
            UiPatch.RefreshActiveTexts();
            Check(label.Visible == bulk1Ko, $"[Bulk1 F2 ON] {label.Visible}");

            string bulk2 = $"ゲームデータの一括ダウンロードができます。\r\nダウンロードを行ってもよろしいですか？\n（1.5 GB）\n<COLOR=#FB293D>\n※WiFi環境での実行をお勧めします。\n※一括ダウンロードをすることで特定のロードが速くなります。</COLOR>";
            string bulk2Ko = $"게임 데이터를 일괄 다운로드할 수 있습니다.\r\n다운로드하시겠습니까?\r\n（1.5 GB）\r\n<COLOR=#FB293D>\n※WiFi 환경에서 실행할 것을 권장합니다.\r\n※일괄 다운로드를 하면 일부 로딩이 빨라집니다.</COLOR>";
            label.Set(bulk2);
            Check(label.Visible == bulk2Ko, $"[Bulk2] {label.Visible}");
        }

        // 1.0.6: Entrance custom compact unlocks (no-space currency/item + wrapped color + ambiguity guard)
        foreach (var (jp, ko) in new[]
        {
            ("藝晶石500個で解放", "예정석 500개로 해제"),
            ("<color=#FB293D>藝晶石500個で解放</color>", "<color=#FB293D>예정석 500개로 해제</color>"),
            ("銀貨1,000個で解放", "은화 1,000개로 해제"),
            ("AP回復薬（小）5個で解放", "AP 회복약（소） 5개로 해제"),
        })
        {
            label.Set(jp);
            Check(label.Visible == ko, $"[CompactUnlock] {jp} -> {label.Visible}");
            TranslationState.IsEnabled = false;
            UiPatch.RefreshActiveTexts();
            Check(label.Visible == jp, $"[CompactUnlock F2 OFF] {jp} -> {label.Visible}");
            TranslationState.IsEnabled = true;
            UiPatch.RefreshActiveTexts();
            Check(label.Visible == ko, $"[CompactUnlock F2 ON] {jp} -> {label.Visible}");
        }
        foreach (string bad in new[] { "未登録500個で解放", "銀貨 22個で解放", "藝晶石00,000個で解放", "藝晶石1,00個で解放", "スタイル復刻のしおり115個で解放" })
        {
            label.Set(bad);
            Check(label.Visible == bad, $"[CompactUnlock Negative] {bad} -> {label.Visible}");
        }

        // Zero-padded conversion quantity preserved in TrySplitConvertedSecond
        VerifyCase(
            "Present_AdditionalConverted_ZeroPadded",
            "{0}×{1:#,0}{2}×{3:#,0}に変換",
            "銀貨×005、AP回復薬（小）×2に変換",
            "은화×005、AP 회복약（소）×2(으)로 변환",
            checkExpiredFallback: true);

        // Active & expired TextConfig {0}まで with short Japanese month/day/time
        VerifyCase(
            "ShortMonth_Until",
            "{0}まで",
            "12月31日23:59まで",
            "12월 31일 23:59까지",
            checkExpiredFallback: true);

        // 1.0.6: Affinity Lv, Lv unlock, season/style/box/dungeon/deadline/multi-unit patterns
        foreach (var (jp, ko) in new[]
        {
            ("信愛Lv.2で解放", "신애 Lv.2 달성 시 해금"),
            ("信愛Lv.10で解放", "신애 Lv.10 달성 시 해금"),
            ("信愛レベル5で解放", "신애 레벨5에서 해제"),
            ("信愛レベル5 以上で解放", "신애 레벨5 이상에서 해제"),
            ("Lv30で解放", "Lv30 달성 시 해금"),
            ("Lv50以上で解放", "Lv50 이상 달성 시 해금"),
            ("シーズン28ルール", "시즌 28 규칙"),
            ("スタイル（12種）", "스타일(12종)"),
            ("現在3箱目", "현재 3번째 박스"),
            ("現在1,000箱目", "현재 1,000번째 박스"),
            ("5箱目以降", "5번째 박스 이후"),
            ("1,000箱目以降", "1,000번째 박스 이후"),
            ("1〜4箱目", "1~4번째 박스"),
            ("1～4箱目", "1~4번째 박스"),
            ("10箱", "10개 박스"),
            ("ボックス：5箱", "박스: 5개"),
            ("1箱目", "1번째 박스"),
            ("1,000箱目", "1,000번째 박스"),
            ("ボックス：1箱目", "박스: 1번째"),
            ("ボックス：1,000箱目", "박스: 1,000번째"),
            ("未踏破エリアが<COLOR=#FB293D>3</COLOR>ありますが、\n次のフロアへ進みますか？", "미탐색 구역이 <COLOR=#FB293D>3</COLOR>개 남아 있습니다.\n다음 층으로 이동하시겠습니까?"),
            ("開催期間：12月31日23:59まで", "개최 기간: 12월 31일 23:59까지"),
            ("2月29日5:00まで", "2월 29일 5:00까지"),
            (" 12<size=20>フロア</size>", " 12<size=20>층</size>"),
            ("5<size=20>回</size>", "5<size=20>회</size>"),
            ("3体まで有効(重複2体まで)", "3체까지 적용(중복 2체까지)"),
            ("99体まで有効(重複50体まで)", "99체까지 적용(중복 50체까지)"),
        })
        {
            label.Set(jp);
            Check(label.Visible == ko, $"[1.0.6 Pattern] {jp} -> {label.Visible} (expected {ko})");
        }
        foreach (string badDate in new[] { "02月30日12:00まで", "12月31日24:00まで" })
        {
            Check(!UiTextLookup.TryTranslate(ui, badDate, out _), $"[1.0.6 InvalidDate] {badDate} matched UiTextLookup");
            label.Set(badDate);
            Check(!label.Visible.Contains('월'), $"[1.0.6 InvalidDate] {badDate} -> {label.Visible}");
        }
        foreach (string bad in new[] { "現在3箱", "器用アップ", "水・・日曜日に開放", ",箱", "スタイル（,種）" })
        {
            label.Set(bad);
            Check(label.Visible == bad, $"[1.0.6 Negative] {bad} -> {label.Visible}");
        }

        TextConfigPatch.Clear();
        UiPatch.Clear();
        Plugin.Trans.Mapper = null;
        Console.WriteLine("PASS TextConfig P0+P1 typed slot coverage, expired fallbacks, 1.0.6 residuals, F2 round-trip and player/guild name guard");
    }
}
