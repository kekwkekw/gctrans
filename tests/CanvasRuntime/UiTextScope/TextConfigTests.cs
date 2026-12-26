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
            Check(matcher.Match(1000, source)?.Key == expected, "Expected winner " + expected);

        matcher.Observe(1000, "本日あと{0}回", null, "specific");
        matcher.Observe(1000, "本日{0}回", null, "broad");
        Wins("specific");
        matcher.Observe(1000, "本日あと{0}{1}回", null, "adjacent");
        Wins("specific");
        matcher.Observe(1000, "本日あと{1}回", null, "recent");
        Wins("recent");
        matcher.Observe(1000, source, "오늘 3회 남음", "literal");
        matcher.Observe(1000, "本日あと{0}回", null, "later");
        Wins("literal");
        Check(matcher.Match(1000, "1,000") == null, "Counter hijacked");
        Check(matcher.Match(1000 + TextConfigMatcher.MaxAgeMs, source)?.Key == "literal", "Expired on last valid ms");
        Check(matcher.Match(1000 + TextConfigMatcher.MaxAgeMs + 1, source) == null && matcher.Count == 0, "Expired entries retained");

        foreach (var (template, value) in new[] {
            ("{0}", "任意"), ("{0}{1}", "任意"), ("{0} / {1}", "1 / 3"),
            ("{0}の{1}", "草上の昼食"), ("{0}日{1}", "記念日"), ("{0}人", "芸術家の友人"),
            ("{0}回", "あと4回"), ("{0}位", "順位"), ("残り" + string.Concat(Enumerable.Repeat("{0}", 13)), "残り1") })
        {
            matcher.Clear();
            matcher.Observe(1000, template, null, "weak");
            Check(matcher.Match(1000, value) == null, "Matched weak template " + template);
        }
        matcher.Clear();
        for (int i = 0; i <= TextConfigMatcher.Capacity; i++)
            matcher.Observe(2000, "候補" + i, "후보" + i, i.ToString());
        Check(matcher.Count == 32 && matcher.Match(2000, "候補0") == null &&
            matcher.Match(2000, "候補1")?.Key == "1" && matcher.Match(2000, "候補32")?.Key == "32", "Ring eviction");
        matcher.Observe(2000 + TextConfigMatcher.MaxAgeMs + 1, "新規", null, "only");
        Check(matcher.Count == 1, "Observe did not prune expired entries");
        matcher.Clear();
        Check(matcher.Match(2000 + TextConfigMatcher.MaxAgeMs + 1, "新規") == null, "Clear retained observations");

        long nowMs = 5000;
        TextConfigPatch.Now = () => nowMs;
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
            Time.frameCount += 6; // Simulate 240 FPS high frame advance (24 frames in 100ms)
            nowMs += 20;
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
        TextConfigPatch.Now = static () => Environment.TickCount64;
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
        long slotNowMs = 10000;
        TextConfigPatch.Now = () => slotNowMs;
        var label = new TMP_Text();

        void VerifyCase(string key, string template, string jp, string expectedKo, bool checkExpiredFallback)
        {
            // 1. Within 150ms TextConfigMatcher window (FPS-independent)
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

            // 3. After >150ms async popup expiration
            if (checkExpiredFallback)
            {
                slotNowMs += TextConfigMatcher.MaxAgeMs + 20;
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

        // Atelier artwork priority: クピド must resolve to artwork 큐피드, not subunit 쿠피도 (both active AND expired!)
        VerifyCase(
            "Atelier_Complete_Cupid",
            "{0}ができました。藝術家が「調子UP」\n状態だと完成品を2倍獲得できます。",
            "クピドができました。藝術家が「調子UP」\n状態だと完成品を2倍獲得できます。",
            "큐피드이(가) 완성되었습니다. 예술가가 「컨디션 UP」\n상태라면 완성품을 2배로 획득할 수 있습니다.",
            checkExpiredFallback: true);

        // P1: Equipment replace (single & multi-line detail prompt, both-ends slots)
        VerifyCase(
            "Equip_Replace_Detail",
            "{0}の装備品を以下と入れ替えますか？\n\n{1}：{2}",
            "アルテの装備品を以下と入れ替えますか？\n\n装具：鳥籠のイヤリング",
            "아르테의 장비를 다음과 교체하시겠습니까?\n\n장구：새장의 귀걸이",
            checkExpiredFallback: true);

        slotNowMs += TextConfigMatcher.MaxAgeMs + 20;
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

        // 1.0.8 Track 7 permanent regressions (including all Astra P1-03..P1-08 & P2 probes):
        // (1) P1-03: TMP nested overwrite, unhooked buffer write, no-op same-value setter,
        //     8,200-write pruning survival, and unallocated empty-buffer measurement.
        var reentrant = new TMP_Text();
        reentrant.Set("夢幻美術館");
        UiPatch.PopulatePrefix(reentrant, out var outerState);
        reentrant.Set("native2");
        UiPatch.PopulateFinalizer(reentrant, outerState, null);
        Check(UiPatch.ReadBuffer(reentrant) == "native2", "[1.0.8 P1-03a] Outer finalizer clobbered newer Set(): " + UiPatch.ReadBuffer(reentrant));

        var unhooked = new TMP_Text();
        unhooked.Set("夢幻美術館");
        UiPatch.PopulatePrefix(unhooked, out var unhookedState);
        unhooked.PopulateTextBackingArray("direct_buffer_write");
        UiPatch.PopulateFinalizer(unhooked, unhookedState, null);
        Check(UiPatch.ReadBuffer(unhooked) == "direct_buffer_write", "[1.0.8 P1-03a] Unhooked buffer write clobbered: " + UiPatch.ReadBuffer(unhooked));

        var noopLabel = new TMP_Text();
        noopLabel.Set("夢幻美術館");
        UiPatch.PopulatePrefix(noopLabel, out var noopState);
        noopLabel.SetNoOp("夢幻美術館");
        UiPatch.PopulateFinalizer(noopLabel, noopState, null);
        Check(UiPatch.ReadBuffer(noopLabel) == "夢幻美術館", "[1.0.8 P1-03b] No-op setter leaked translated buffer: " + UiPatch.ReadBuffer(noopLabel));

        var flushLabel = new TMP_Text();
        flushLabel.Set("夢幻美術館");
        UiPatch.PopulatePrefix(flushLabel, out var flushState);
        for (int i = 0; i < 8200; i++) UiPatch.NotifyExternalWrite(new TMP_Text());
        UiPatch.PopulateFinalizer(flushLabel, flushState, null);
        Check(UiPatch.ReadBuffer(flushLabel) == "夢幻美術館", "[1.0.8 P1-03c] 8192 generation pruning broke active snapshot: " + UiPatch.ReadBuffer(flushLabel));

        var emptyLabel = new TMP_Text();
        emptyLabel.m_TextBackingArray = (0, null);
        UiPatch.MeasureSizedPrefix(emptyLabel, "trial", out var emptyState);
        emptyLabel.PopulateTextBackingArray("trial");
        UiPatch.MeasureSizedFinalizer(emptyLabel, emptyState);
        Check(UiPatch.ReadBuffer(emptyLabel) == "", "[1.0.8 P1-03d] Unallocated empty buffer leaked trial: " + UiPatch.ReadBuffer(emptyLabel));

        var noopMeasure = new TMP_Text();
        noopMeasure.Set("夢幻美術館");
        UiPatch.MeasureSinglePrefix(noopMeasure, "trial", out var nmState);
        noopMeasure.PopulateTextBackingArray("trial");
        noopMeasure.SetNoOp("夢幻美術館");
        UiPatch.MeasureSingleFinalizer(noopMeasure, nmState);
        Check(UiPatch.ReadBuffer(noopMeasure) == "夢幻美術館", "[1.0.8 P1-03b] No-op setter during measure leaked trial: " + UiPatch.ReadBuffer(noopMeasure));

        // P1-03 (6001-char oversized measurement + nested sized measurement + oversized original buffer):
        // must restore exact backing buffer even when outer or original exceeds the 6000-char translation cap.
        var bigMeasure = new TMP_Text();
        bigMeasure.Set("夢幻美術館");
        string bigTrial = new string('x', 6001);
        UiPatch.MeasureSinglePrefix(bigMeasure, bigTrial, out var bigState);
        bigMeasure.PopulateTextBackingArray(bigTrial);
        UiPatch.MeasureSizedPrefix(bigMeasure, "inner", out var innerState);
        bigMeasure.PopulateTextBackingArray("inner");
        UiPatch.MeasureSizedFinalizer(bigMeasure, innerState);
        UiPatch.MeasureSingleFinalizer(bigMeasure, bigState);
        Check(UiPatch.ReadBuffer(bigMeasure) == "夢幻美術館", "[1.0.8 P1-03e] Nested measurement inside 6001-char outer leaked inner buffer: " + UiPatch.ReadBuffer(bigMeasure));

        var bigOrig = new TMP_Text();
        string orig6001 = new string('y', 6001);
        bigOrig.PopulateTextBackingArray(orig6001);
        UiPatch.MeasureSinglePrefix(bigOrig, "trial", out var boState);
        bigOrig.PopulateTextBackingArray("trial");
        UiPatch.MeasureSingleFinalizer(bigOrig, boState);
        Check(bigOrig.m_TextBackingArray.m_Index == 6001 && bigOrig.m_TextBackingArray.m_Array[0] == 'y',
            "[1.0.8 P1-03f] 6001-char original buffer clobbered by measurement");

        // (2) P1-07: ElementLabelPatch vs MasterBindings.FilterOption disambiguation for BOTH 火 and 水.
        var elemTitled = new Gc.CheckBoxFilterGroup { _setting = new Gc.TestFilterSettings { Title = "エレメント", NameAndValues = new[] { new Gc.TestFilterOption { Name = "火" }, new Gc.TestFilterOption { Name = "水" } } } };
        var elemTitledToggle = new UnityEngine.UI.InertToggle { Parent = elemTitled };
        var elemFire = new TMP_Text { Parent = elemTitledToggle };
        var elemWater = new TMP_Text { Parent = elemTitledToggle };
        elemFire.Set("火");
        elemWater.Set("水");
        Check(elemFire.Visible == "불" && elemWater.Visible == "물", $"[1.0.8 P1-07 Titled] {elemFire.Visible}/{elemWater.Visible}");

        var elemTri = new Gc.CheckBoxFilterGroup { _setting = new Gc.TestFilterSettings { NameAndValues = new[] { new Gc.TestFilterOption { Name = "火" }, new Gc.TestFilterOption { Name = "水" }, new Gc.TestFilterOption { Name = "雷" } } } };
        var elemTriToggle = new UnityEngine.UI.InertToggle { Parent = elemTri };
        var triFire = new TMP_Text { Parent = elemTriToggle };
        var triWater = new TMP_Text { Parent = elemTriToggle };
        var triThunder = new TMP_Text { Parent = elemTriToggle };
        triFire.Set("火"); triWater.Set("水"); triThunder.Set("雷");
        Check(triFire.Visible == "불" && triWater.Visible == "물" && triThunder.Visible == "번개",
            $"[1.0.8 P1-07 Tri] {triFire.Visible}/{triWater.Visible}/{triThunder.Visible}");

        var ambigTwo = new Gc.CheckBoxFilterGroup { _setting = new Gc.TestFilterSettings { NameAndValues = new[] { new Gc.TestFilterOption { Name = "火" }, new Gc.TestFilterOption { Name = "水" } } } };
        var ambigToggle = new UnityEngine.UI.InertToggle { Parent = ambigTwo };
        var ambigFire = new TMP_Text { Parent = ambigToggle };
        var ambigWater = new TMP_Text { Parent = ambigToggle };
        ambigFire.Set("火"); ambigWater.Set("水");
        Check(ambigFire.Visible == "화" && ambigWater.Visible == "수", $"[1.0.8 P1-07 AmbigTwo] {ambigFire.Visible}/{ambigWater.Visible}");

        var dayGroup = new Gc.CheckBoxFilterGroup { _setting = new Gc.TestFilterSettings { NameAndValues = new[] { new Gc.TestFilterOption { Name = "月" }, new Gc.TestFilterOption { Name = "火" }, new Gc.TestFilterOption { Name = "水" }, new Gc.TestFilterOption { Name = "木" } } } };
        var dayToggle = new UnityEngine.UI.InertToggle { Parent = dayGroup };
        var dayFire = new TMP_Text { Parent = dayToggle };
        var dayWater = new TMP_Text { Parent = dayToggle };
        dayFire.Set("火"); dayWater.Set("水");
        Check(dayFire.Visible == "화" && dayWater.Visible == "수", $"[1.0.8 P1-07 Weekday] {dayFire.Visible}/{dayWater.Visible}");

        var nullSettingGroup = new Gc.CheckBoxFilterGroup { _setting = null };
        var nullSettingToggle = new UnityEngine.UI.InertToggle { Parent = nullSettingGroup };
        var nullSettingFire = new TMP_Text { Parent = nullSettingToggle };
        nullSettingFire.Set("火");
        Check(nullSettingFire.Visible == "화", "[1.0.8 P1-07 NullSetting] Expected 화, got " + nullSettingFire.Visible);

        // P1-07: Recycled/missing option membership, non-toggle title, and mixed-option group rejection.
        var windThunderGroup = new Gc.CheckBoxFilterGroup { _setting = new Gc.TestFilterSettings { NameAndValues = new[] { new Gc.TestFilterOption { Name = "風" }, new Gc.TestFilterOption { Name = "雷" } } } };
        var wtToggle = new UnityEngine.UI.InertToggle { Parent = windThunderGroup };
        var staleFire = new TMP_Text { Parent = wtToggle };
        staleFire.Set("火");
        Check(staleFire.Visible == "화", "[1.0.8 P1-07 StaleOption] Expected 화 when 火 not in options, got " + staleFire.Visible);

        var mixedAttrGroup = new Gc.CheckBoxFilterGroup { _setting = new Gc.TestFilterSettings { Title = "属性", NameAndValues = new[] { new Gc.TestFilterOption { Name = "カーマイン" }, new Gc.TestFilterOption { Name = "セルリアン" } } } };
        var mixedToggle = new UnityEngine.UI.InertToggle { Parent = mixedAttrGroup };
        var mixedWater = new TMP_Text { Parent = mixedToggle };
        mixedWater.Set("水");
        Check(mixedWater.Visible == "물", "[1.0.8 P1-07 MixedGroupFallback] Expected global ui.json 물, got " + mixedWater.Visible);
        var mixedFire = new TMP_Text { Parent = mixedToggle };
        mixedFire.Set("火");
        Check(mixedFire.Visible == "화", "[1.0.8 P1-07 MixedGroupFire] Expected 화, got " + mixedFire.Visible);
        var nonToggleFire = new TMP_Text { Parent = elemTitled };
        nonToggleFire.Set("火");
        Check(nonToggleFire.Visible == "화", "[1.0.8 P1-07 NonToggle] Expected 화 outside InertToggle, got " + nonToggleFire.Visible);

        // (3) Section 7.1 & 7.2 presenters, H35 ExchangeLayerPieceConfirmPopup, P1-04 recycled history deferred parse, P2-1 shop factor.
        var exchPiece = new Gc.ExchangeLayerPieceConfirmPopup
        {
            _exchangeInfoView = new Gc.ExchangeInfoView { _nameText = new TMP_Text() },
            _data = new Gc.ExchangeLayerPieceConfirmPopupData { ExchangedData = new Gc.ElementData { ItemType = 301, ItemName = "クピド" } }
        };
        exchPiece._exchangeInfoView.Parent = exchPiece;
        exchPiece._exchangeInfoView._nameText.Parent = exchPiece._exchangeInfoView;
        exchPiece.Setup();
        exchPiece._exchangeInfoView._nameText.Set("クピド");
        Check(exchPiece._exchangeInfoView._nameText.Visible == "쿠피도", "[1.0.8 H35 ExchangePiece] " + exchPiece._exchangeInfoView._nameText.Visible);

        var artPopup = new Gc.Museum.MuseumOpenConditionPopup { _itemNameText = new TMP_Text() };
        artPopup._itemNameText.Parent = artPopup;
        artPopup._itemNameText.Set("クピド");
        Check(artPopup._itemNameText.Visible == "큐피드", "[1.0.8 MuseumOpenCond] " + artPopup._itemNameText.Visible);

        var curator = new Gc.Museum.MuseumCuratorScrollCell { _curatorNameText = new TMP_Text() };
        curator._curatorNameText.Parent = curator;
        curator._curatorNameText.Set("クピド");
        Check(curator._curatorNameText.Visible == "쿠피도", "[1.0.8 MuseumCurator] " + curator._curatorNameText.Visible);

        var fav = new Gc.FavoriteCharacterContentView
        {
            _firstName = new TMP_Text(),
            _secondName = new TMP_Text(),
            Data = new Gc.FavoriteCharacterContentViewData { UserSubUnit = new object() }
        };
        fav._firstName.Parent = fav;
        fav._secondName.Parent = fav;
        fav._firstName.Set("クピド");
        fav._secondName.Set("火");
        Check(fav._firstName.Visible == "쿠피도" && fav._secondName.Visible == "불",
            $"[1.0.8 FavoriteSubUnit] {fav._firstName.Visible} / {fav._secondName.Visible}");

        var rateRow = new Gc.Gacha.GachaRateTableUnit { _unitName = new TMP_Text(), _layerName = new TMP_Text() };
        rateRow._unitName.Parent = rateRow;
        rateRow._layerName.Parent = rateRow;
        rateRow.Setup(new Gc.Gacha.GachaRateRarityUnitData { ItemType = 301, Name = "クピド", SubName = "火" }, default, 0, 1);
        rateRow._unitName.Set("クピド");
        rateRow._layerName.Set("火");
        Check(rateRow._unitName.Visible == "쿠피도" && rateRow._layerName.Visible == "불",
            $"[1.0.8 GachaRateTable301] {rateRow._unitName.Visible} / {rateRow._layerName.Visible}");

        // P1-04: Recycled GachaHistoryScrollCellPartUnitInfo where m_TextBackingArray still holds
        // the previous row's string while virtual set_text already updated label.text (deferred parse).
        var histUnit = new Gc.Gacha.GachaHistoryScrollCellPartUnitInfo { _mainName = new TMP_Text(), _subName = new TMP_Text() };
        histUnit._mainName.Parent = histUnit;
        histUnit._subName.Parent = histUnit;
        histUnit._mainName.Set("夢幻美術館");
        histUnit._subName.Set("月");
        histUnit._mainName.SetDeferred("クピド");
        histUnit._subName.SetDeferred("火");
        histUnit.Setup(new Gc.ResponseData.GachaHistoryResponseData.ReceivedItem { ItemType = 301 });
        histUnit._mainName.ParseInputText();
        histUnit._subName.ParseInputText();
        Check(histUnit._mainName.Visible == "쿠피도" && histUnit._subName.Visible == "불",
            $"[1.0.8 P1-04 RecycledHistory301] {histUnit._mainName.Visible} / {histUnit._subName.Visible}");

        var questSym = new Gc.Quest.QuestSymbol { symbolNameText = new TMP_Text() };
        questSym.symbolNameText.Parent = questSym;
        questSym.symbolNameText.Set("夢幻美術館");
        Check(questSym.symbolNameText.Visible == "몽환 미술관", "[1.0.8 QuestSymbol] " + questSym.symbolNameText.Visible);

        var kwCell = new Gc.Database.NovelKeyWordCell { keywordText = new TMP_Text() };
        kwCell.keywordText.Parent = kwCell;
        kwCell.keywordText.Set("夢幻美術館");
        Check(kwCell.keywordText.Visible == "몽환 미술관", "[1.0.8 NovelKeyWordCell] " + kwCell.keywordText.Visible);

        // P2-1: ShopExchangeCharacterScrollCell secondary subunit slot binds to mFactors.ml_name (FactorMaster.get_Name).
        var shopAnim = new Gc.ExchangeCharacterNameAnimation { _text = new TMP_Text() };
        var shopCell = new Gc.Shop.ShopExchangeCharacterScrollCell
        {
            _nameAnimation = shopAnim,
            _data = new Gc.Shop.ShopExchangeCharacterScrollCellData
            {
                ProductData = new Gc.ElementData { ItemType = 301 },
                FirstProductName = "クピド",
                SecondProductName = "体力アップ小"
            }
        };
        shopAnim.Parent = shopCell;
        shopAnim._text.Parent = shopAnim;
        shopAnim._text.Set("クピド");
        Check(shopAnim._text.Visible == "쿠피도", "[1.0.8 ShopAnimName] " + shopAnim._text.Visible);
        shopAnim._text.Set("体力アップ小");
        Check(shopAnim._text.Visible == "체력 증가(소)", "[1.0.8 P2-1 ShopAnimFactor] " + shopAnim._text.Visible);

        // P2-3: Strict AtelierCompleteFallback rejects unresolved placeholders and non-product generic UI tokens
        // using the exact production sentence ("状態だと完成品を2倍獲得できます。").
        Check(!TextConfigSlots.TryFallback("{0}ができました。藝術家が「調子UP」\n状態だと完成品を2倍獲得できます。",
            Plugin.Trans.TryField, s => UiPatch.TryTranslate(s, out var u) ? u : null, out _),
            "[1.0.8 P2-3] Atelier fallback accepted literal {0}");
        Check(!TextConfigSlots.TryFallback("チーム4ができました。藝術家が「調子UP」\n状態だと完成品を2倍獲得できます。",
            Plugin.Trans.TryField, s => UiPatch.TryTranslate(s, out var u) ? u : null, out _),
            "[1.0.8 P2-3] Atelier fallback accepted non-product チーム4");

        // P1-08: Verified against live master.dmm mPassiveSkills (73130019 Carmine/Red, 73130021 & 73130026 Cerulean/Blue).
        Check(Plugin.Trans.TryField("mPassiveSkills", "ml_description", "エネミーのアイボリー(赤)の防御+[[effects_power]%]", out var psRed) &&
            psRed == "적 카민(빨강)의 방어+[[effects_power]%]", "[1.0.8 P1-08 PassiveRed] " + psRed);
        Check(Plugin.Trans.TryField("mPassiveSkills", "ml_description", "エネミーのビリジアン(青)の防御+[[effects_power]%]", out var psBlue) &&
            psBlue == "적 세룰리안(파랑)의 방어+[[effects_power]%]", "[1.0.8 P1-08 PassiveBlue] " + psBlue);

        // 1.0.9: Event ranking reward (caught live on Present Box row 3 — both {0}報酬 TextConfig & direct fallback).
        var evRankCell = new TMP_Text();
        TextConfigPatch.Observe("{0}報酬", "Fixture");
        evRankCell.Set("イベント[奇跡の出会いは聖なる日に]の全体順位Tier4報酬");
        Check(evRankCell.Visible == "이벤트 [기적의 만남은 성스러운 날에] 전체 순위 Tier4 보상",
            "[1.0.9 EventRank TextConfig] " + evRankCell.Visible);
        TextConfigPatch.Clear();
        TextConfigPatch.Initialize();
        evRankCell.Set("イベント[奇跡の出会いは聖なる日に]の全体順位Tier4報酬");
        Check(evRankCell.Visible == "이벤트 [기적의 만남은 성스러운 날에] 전체 순위 Tier4 보상",
            "[1.0.9 EventRank Fallback] " + evRankCell.Visible);
        evRankCell.Set("イベント[奇跡の出会いは聖なる日に]の個人順位1,000位報酬");
        Check(evRankCell.Visible == "이벤트 [기적의 만남은 성스러운 날에] 개인 순위 1,000위 보상",
            "[1.0.9 EventRank Personal] " + evRankCell.Visible);
        Check(!TextConfigSlots.TryTranslateEventRank("イベント[未登録のイベント]の全体順位Tier4報酬", Plugin.Trans.TryField, out _),
            "[1.0.9 EventRank Unknown] Must reject unknown event title");
        foreach (string badRank in new[] {
            "イベント[奇跡の出会いは聖なる日に]の全体順位1,,2位報酬",
            "イベント[奇跡の出会いは聖なる日に]の全体順位Tier0報酬",
            "イベント[奇跡の出会いは聖なる日に]の全体順位Tier04報酬",
            "イベント[奇跡の出会いは聖なる日に]の全体順位0位報酬",
            "イベント[奇跡の出会いは聖なる日に]の全体順位01位報酬",
            "イベント[奇跡の出会いは聖なる日に]の全体順位Tier4報酬報酬" })
            Check(!TextConfigSlots.TryTranslateEventRank(badRank, Plugin.Trans.TryField, out _),
                "[1.0.9 EventRank Bad] Must reject: " + badRank);
        TextConfigPatch.Observe("{0}報酬", "Fixture");
        evRankCell.Set("イベント[奇跡の出会いは聖なる日に]の全体順位Tier4報酬報酬");
        Check(!evRankCell.Visible.Contains("보상 보상", StringComparison.Ordinal),
            "[1.0.9 EventRank DoubleReward] Must not duplicate 보상: " + evRankCell.Visible);
        TextConfigPatch.Clear();
        TextConfigPatch.Initialize();
        evRankCell.Set("イベント[未登録のイベント]の全体順位Tier4報酬");
        Check(evRankCell.Visible.StartsWith("イベント[未登録のイベント]の全体順位Tier4", StringComparison.Ordinal),
            "[1.0.9 EventRank Unknown Prefix] " + evRankCell.Visible);

        // P1-06: Protected legacy Text reuse, nested legacy callback reassignment during Refresh/Clear,
        // and TMP display restore on Clear() without prior F2.
        var recycledLegacy = new UnityEngine.UI.Text();
        string lv1 = "夢幻美術館";
        UiPatch.SetLegacyTextPrefix(recycledLegacy, ref lv1);
        recycledLegacy.text = lv1;
        recycledLegacy.Parent = new UnityEngine.UI.InputField();
        string lvProtected = "my input";
        UiPatch.SetLegacyTextPrefix(recycledLegacy, ref lvProtected);
        recycledLegacy.text = lvProtected;

        var legA = new UnityEngine.UI.Text();
        var legB = new UnityEngine.UI.Text();
        string la = "閉じる"; UiPatch.SetLegacyTextPrefix(legA, ref la); legA.text = la;
        string lb = "閉じる"; UiPatch.SetLegacyTextPrefix(legB, ref lb); legB.text = lb;
        bool firedA = false, firedB = false;
        legA.OnSet = _ =>
        {
            if (firedA) return;
            firedA = true;
            string freshB = "new B";
            UiPatch.SetLegacyTextPrefix(legB, ref freshB);
            legB.text = freshB;
        };
        legB.OnSet = _ =>
        {
            if (firedB) return;
            firedB = true;
            string freshA = "new A";
            UiPatch.SetLegacyTextPrefix(legA, ref freshA);
            legA.text = freshA;
        };
        TranslationState.IsEnabled = false;
        UiPatch.RefreshActiveTexts();
        Check(legB.text == "new B", "[1.0.8 P1-06 RefreshNested] Refresh overwrote nested callback text on B: " + legB.text);
        Check(legA.text == "new A", "[1.0.8 P1-06 RefreshMutual] Refresh lost mutual callback text on A: " + legA.text);
        legA.OnSet = null;
        legB.OnSet = null;
        TranslationState.IsEnabled = true;
        UiPatch.RefreshActiveTexts();
        Check(legA.text == "new A" && legB.text == "new B",
            $"[1.0.8 P1-06 RefreshMutual F2-ON] Reverted reentrant write: A={legA.text}, B={legB.text}");

        // P1-06 (1.0.8 Round 4): Register B before A; during F2 OFF, A writes "new B" via unhooked setter
        // triggering B to write "new A" via hooked setter. Must survive BOTH F2 ON and Clear() regardless of order.
        var ordB = new UnityEngine.UI.Text();
        var ordA = new UnityEngine.UI.Text();
        string ob = "閉じる"; UiPatch.SetLegacyTextPrefix(ordB, ref ob); ordB.text = ob;
        string oa = "閉じる"; UiPatch.SetLegacyTextPrefix(ordA, ref oa); ordA.text = oa;
        bool firedOrdA = false, firedOrdB = false;
        ordA.OnSet = _ =>
        {
            if (firedOrdA) return;
            firedOrdA = true;
            ordB.text = "new B"; // intentionally unhooked setter
        };
        ordB.OnSet = _ =>
        {
            if (!firedOrdA || firedOrdB) return;
            firedOrdB = true;
            string freshA = "new A";
            UiPatch.SetLegacyTextPrefix(ordA, ref freshA);
            ordA.text = freshA;
        };
        TranslationState.IsEnabled = false;
        UiPatch.RefreshActiveTexts();
        Check(ordA.text == "new A" && ordB.text == "new B",
            $"[1.0.8 P1-06 Order F2-OFF] A={ordA.text}, B={ordB.text}");
        ordA.OnSet = null;
        ordB.OnSet = null;
        TranslationState.IsEnabled = true;
        UiPatch.RefreshActiveTexts();
        Check(ordA.text == "new A" && ordB.text == "new B",
            $"[1.0.8 P1-06 Order F2-ON] Stale ownership survived on B: A={ordA.text}, B={ordB.text}");

        // P1-06 (1.0.8 Round 5): Newly registered generation followed immediately by an unhooked write
        // must be protected BEFORE its first refresh (in both registration orders + simpler pre-refresh case).
        var preUnhook = new UnityEngine.UI.Text();
        string pu = "閉じる"; UiPatch.SetLegacyTextPrefix(preUnhook, ref pu); preUnhook.text = pu;
        preUnhook.text = "external_before_first_refresh"; // unhooked before any RefreshActiveTexts()
        foreach (bool bFirst in new[] { false, true })
        {
            var r5A = new UnityEngine.UI.Text();
            var r5B = new UnityEngine.UI.Text();
            if (bFirst)
            {
                string sb = "閉じる"; UiPatch.SetLegacyTextPrefix(r5B, ref sb); r5B.text = sb;
                string sa = "閉じる"; UiPatch.SetLegacyTextPrefix(r5A, ref sa); r5A.text = sa;
            }
            else
            {
                string sa = "閉じる"; UiPatch.SetLegacyTextPrefix(r5A, ref sa); r5A.text = sa;
                string sb = "閉じる"; UiPatch.SetLegacyTextPrefix(r5B, ref sb); r5B.text = sb;
            }
            bool fA = false, fB = false;
            r5A.OnSet = _ => { if (fA) return; fA = true; r5B.text = "new B"; };
            r5B.OnSet = _ =>
            {
                if (!fA || fB) return;
                fB = true;
                string na = "new A";
                UiPatch.SetLegacyTextPrefix(r5A, ref na);
                r5A.text = na;
                r5A.text = "final A"; // unhooked write right after new generation registration!
            };
            TranslationState.IsEnabled = false;
            UiPatch.RefreshActiveTexts();
            r5A.OnSet = null;
            r5B.OnSet = null;
            Check(r5A.text == "final A" && r5B.text == "new B", $"[1.0.8 P1-06 R5 F2-OFF bFirst={bFirst}] A={r5A.text}, B={r5B.text}");
            TranslationState.IsEnabled = true;
            UiPatch.RefreshActiveTexts();
            Check(r5A.text == "final A" && r5B.text == "new B", $"[1.0.8 P1-06 R5 F2-ON bFirst={bFirst}] A={r5A.text}, B={r5B.text}");
        }
        Check(preUnhook.text == "external_before_first_refresh", "[1.0.8 P1-06 R5 PreRefresh] " + preUnhook.text);

        var legC = new UnityEngine.UI.Text();
        var legD = new UnityEngine.UI.Text();
        TranslationState.IsEnabled = true;
        string lc = "閉じる"; UiPatch.SetLegacyTextPrefix(legC, ref lc); legC.text = lc;
        string ld = "閉じる"; UiPatch.SetLegacyTextPrefix(legD, ref ld); legD.text = ld;
        legC.OnSet = _ =>
        {
            string fresh = "clear_recycled";
            UiPatch.SetLegacyTextPrefix(legD, ref fresh);
            legD.text = fresh;
        };

        var clearTmp = new TMP_Text();
        clearTmp.Set("夢幻美術館");
        Check(clearTmp.Visible == "몽환 미술관", "[1.0.8 P1-06] TMP did not translate before Clear()");
        var preClearUnhook = new UnityEngine.UI.Text();
        string pcu = "閉じる"; UiPatch.SetLegacyTextPrefix(preClearUnhook, ref pcu); preClearUnhook.text = pcu;
        preClearUnhook.text = "pre_clear_unhook"; // unhooked external write with zero prior refreshes
        TranslationState.IsEnabled = false;
        TextConfigPatch.Now = static () => Environment.TickCount64;
        TextConfigPatch.Clear();
        UiPatch.Clear();
        TranslationState.IsEnabled = true;
        legC.OnSet = null;
        Check(recycledLegacy.text == "my input", "[1.0.8 P1-06] Clear() overwrote protected legacy input: " + recycledLegacy.text);
        Check(legD.text == "clear_recycled", "[1.0.8 P1-06 ClearNested] Clear() overwrote nested callback text on D: " + legD.text);
        Check(ordA.text == "new A" && ordB.text == "new B",
            $"[1.0.8 P1-06 Order Clear] Clear() reverted order-dependent unhooked write: A={ordA.text}, B={ordB.text}");
        Check(preUnhook.text == "external_before_first_refresh", "[1.0.8 P1-06 R5 PreRefresh Clear] " + preUnhook.text);
        Check(preClearUnhook.text == "pre_clear_unhook", "[1.0.8 P1-06 R5 PreClear] " + preClearUnhook.text);
        Check(clearTmp.Visible == "夢幻美術館", "[1.0.8 P1-06] Clear() did not rebuild tracked TMP display: " + clearTmp.Visible);

        Plugin.Trans.Mapper = null;
        Console.WriteLine("PASS TextConfig P0+P1 typed slot coverage, expired fallbacks, 1.0.6+1.0.8 residuals, TMP reentrancy/empty-measure, presenters, P1-03..P1-08 probes, F2 round-trip and player/guild name guard");
    }
}
