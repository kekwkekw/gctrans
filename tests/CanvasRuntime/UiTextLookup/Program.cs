using System.Text.Json;
using GCCanvas.Patches;
var ui=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(args[0]))!;
if (args.Length == 4 && args[1] == "--probe")
{
    var texts=JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[2]))!;
    var rows=texts.Distinct().Select(jp => new { jp, matched=UiTextLookup.TryTranslate(ui,jp,out var ko), ko }).ToArray();
    File.WriteAllText(args[3],JsonSerializer.Serialize(new {
        schema="gc-ui-lookup-probe-v1",
        ui_sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(args[0]))).ToLowerInvariant(),
        rows },new JsonSerializerOptions { WriteIndented=true }));
    Console.WriteLine($"PROBED: {rows.Length} labels; {rows.Count(r=>r.matched)} matched");
    return;
}
PipelineTests.Run();
// Even a registered prefix must never turn an English word into a quantity.
string QuantityName(string key, bool cost) => key switch
{
    "銀貨" => "은화", "Bo" => "접두어", "E" => "접두어", _ => null
};
foreach (var amount in new[] { " x 1", " x 1,000", " × 1", "×1,000", "　x　12,345,678" })
    if (!UiTextLookup.MatchShop("銀貨" + amount, QuantityName, out var result) || result != "은화" + amount)
        throw new Exception("Quantity changed: " + amount);
foreach (var label in new[] { "Box", "EX", "Box 1", "EX 1", "Box1", "Box x 1", "未登録 x 1",
    "銀貨 x 1,00", "銀貨 x 1000,000", "銀貨 x 1 more", "銀貨 x 1\n" })
    if (UiTextLookup.MatchShop(label, QuantityName, out _)) throw new Exception("Unexpected quantity: " + label);
if (!UiTextLookup.MatchShop("銀貨x1と交換しました", QuantityName, out var exchange) || exchange != "은화 x1 교환 완료")
    throw new Exception("Compact exchange quantity lost");
var cases=new Dictionary<string,string> {
 ["<color=#FFBBBBFF>21不足</color>"]="<color=#FFBBBBFF>21 부족</color>",
 ["1,234不足"]="1,234 부족",
 ["<color=#FFBBBBFF>28不足</color>"]="<color=#FFBBBBFF>28 부족</color>",
 ["<color=#FFBBBBFF>7不足</color>"]="<color=#FFBBBBFF>7 부족</color>",
 ["8不足"]="8 부족", ["2不足"]="2 부족",
 ["炎"]="염", ["雷"]="번개", ["月"]="월", ["日"]="일", ["第9章"]="제9장", ["第10章"]="제10장", ["第11章"]="제11장",
 ["メインクエスト"]="메인 퀘스트",
 ["  メインクエスト\n"]="  메인 퀘스트\n",
 ["<size=20><color=red>スキップ</color></size>"]="<size=20><color=red>건너뛰기</color></size>",
 ["シーズン27"]="시즌27",
 ["以下の効果が付与されています\n※フロア10まで有効"]="다음 효과가 부여되어 있습니다\n※10층까지 유효",
 ["以下の効果を獲得しました。\r\n※フロア8まで有効 "]="다음 효과를 획득했습니다.\r\n※8층까지 유효 ",
 ["※フロア12まで有効"]="※12층까지 유효",
 ["現在：1周目フロア4"]="현재: 1회차 4층",
 ["現在： 2周目フロア10"]="현재: 2회차 10층",
 ["1箱目"]="1번째 박스",["ボックス：1箱目"]="박스: 1번째",
 ["1回 創作完了"]="1회 창작 완료",["3回創作完了"]="3회 창작 완료",
 ["1回  創作完了"]="1회 창작 완료",
 ["★5美術品創作確率100%"]="★5 미술품 창작 확률 100%",
 ["美術品創作確率50%"]="미술품 창작 확률 50%",
 ["★4イマージュ創作確率50%"]="★4 이마쥬 창작 확률 50%",
 ["イマージュ創作確率100%"]="이마쥬 창작 확률 100%",
 ["★5創作確率50%"]="★5 창작 확률 50%",
 ["創作時間100%減"]="창작 시간 100% 감소",
 ["<color=#99928a>好物：</color>イヴェール地区"]="<color=#99928a>선호 선물:</color>이베르 지구",
 ["回開封"]="회 개봉", ["クエスト"]="퀘스트",
 ["1回開封"]="1회 개봉",["10回開封"]="10회 개봉",["あと7日"]="7일 남음",
 ["あと7時間"]="7시간 남음",["あと50分"]="50분 남음",["あと9秒"]="9초 남음",
 ["あと1時間05分"]="1시간 05분 남음",["<size=15>あと7時間</size>"]="<size=15>7시간 남음</size>",
 ["残り7時間"]="7시간 남음",
 ["2026/11/01 03:59 まで"]="2026/11/01 03:59까지",
 ["2026/11/06 12:59まで"]="2026/11/06 12:59까지",
 ["完成まで"]="완성까지",["好物：イヴェール地区"]="선호 선물: 이베르 지구",
 ["あと5,894"]="5,894 남음",["あと123,456,789"]="123,456,789 남음",["あと87"]="87 남음",["あと1:59:59"]="1:59:59 남음",["3ターン"]="3턴",
 ["포토피 22個で解放"]="포토피 22개로 해제",
 ["덴푸라 22個で解放"]="덴푸라 22개로 해제",
 ["당신의 부탁 の閲覧が必要"]="당신의 부탁 열람 필요",
 ["하얗게 흩날리는 솔직한 마음 の閲覧が必要"]="하얗게 흩날리는 솔직한 마음 열람 필요",
 ["<color=#99928a>好物：</color>ヴォルカン地区"]="<color=#99928a>선호 선물:</color>볼칸 지구",
 ["アテネスレコード"]="아테네스 레코드",["装備中"]="장착 중",["イマージュを選択してください"]="이마쥬를 선택해 주세요",
 ["チュートリアル"]="튜토리얼",
 ["すれ違いバフ"]="스쳐가기 버프",
 ["マップレベルアップ"]="맵 레벨 상승",
 ["ログインボーナス確認"]="로그인 보너스 확인",
 ["1日目"]="1일차", ["60日目"]="60일차", ["365日目"]="365일차",
 ["リセット：11/01 04:00"]="초기화: 11/01 04:00",
 ["次回リセット：2026/11/01 04:00"]="다음 초기화: 2026/11/01 04:00",
 ["<color=red>次回リセット：2027/02/01 04:00</color>"]="<color=red>다음 초기화: 2027/02/01 04:00</color>",
 ["1,200/月"]="1,200/월", ["<color=#ABCDEF80>推奨戦闘力</color> 10000"]="<color=#ABCDEF80>권장 전투력</color> 10000",
 ["1/月"]="1/월", ["15/月"]="15/월", ["/月"]="/월",
 ["フロア"]="<size=80%>FLOOR</size>", ["フロアマップ"]="층 지도", ["次のフロアへ"]="다음 층으로",
 ["イマージュの獲得・限界突破により以下のマップレベルがアップしました"]="이마쥬 획득·한계 돌파로 아래 맵의 레벨이 상승했습니다",
 ["更新まで08:47"]="갱신까지08:47", ["更新まで10:26"]="갱신까지10:26",
 ["回数回復まで00:00"]="횟수 회복까지 00:00", ["回数回復まで12:00"]="횟수 회복까지 12:00",
 ["<color=red>回数回復まで10:26</color>"]="<color=red>횟수 회복까지 10:26</color>",
 ["APを0回復しました。"]="AP를 0 회복했습니다.", ["APを150回復しました。"]="AP를 150 회복했습니다.",
 ["応援編成\n0/10"]="응원 편성\n0/10", ["応援編成 9/10"]="응원 편성 9/10",
 ["応援編成\r\n10/10"]="응원 편성\r\n10/10",
 ["スコア倍率×7.0"]="점수 배율 ×7.0",
 ["<color=#a29284>推奨戦闘力</color> 1,203,200"]="<color=#a29284>권장 전투력</color> 1,203,200",
 ["受け取り期間 2026/11/26 12:59 まで"]="수령 기간 2026/11/26 12:59까지",
 ["開催期間：11/01 04:00 ~ 12/01 03:59"]="개최 기간: 11/01 04:00 ~ 12/01 03:59",
 ["<color=#F64873>시즌 28</color>を開始しました！\nフロアの最奥へ挑戦しよう"]="<color=#F64873>시즌 28</color>이 시작되었습니다!\n층의 가장 깊은 곳에 도전해 보세요",
 ["<color=#F64873>シーズン28</color>を開始しました！\nフロアの最奥へ挑戦しよう"]="<color=#F64873>시즌 28</color>이 시작되었습니다!\n층의 가장 깊은 곳에 도전해 보세요",
};
foreach(var c in cases)if(!UiTextLookup.TryTranslate(ui,c.Key,out var ko)||ko!=c.Value)throw new Exception("Lookup mismatch: "+c.Key+" -> "+ko);
string UnlockName(string name, bool episode) => (name, episode) switch {
    ("狙われたデスクランプ", true) => "노려진 데스크 램프",
    ("天ぷら", false) => "덴푸라",
    _ => null
};
foreach (var (jp, expected) in new[] {
    ("狙われたデスクランプ の閲覧が必要", "노려진 데스크 램프 열람 필요"),
    ("天ぷら 22個で解放", "덴푸라 22개로 해제") })
    if (!UiTextLookup.TryTranslate(ui, jp, out var ko, unlockName: UnlockName) || ko != expected)
        throw new Exception("Unlock mismatch: " + jp);
foreach (string jp in new[] { "天ぷら の閲覧が必要", "狙われたデスクランプ 22個で解放",
    "不明 の閲覧が必要", "不明 1個で解放", "天ぷら 100000個で解放", "天ぷら 22個で解放する",
    "★10創作確率50%", "★0創作確率50%", "★5美術品創作確率101%", "創作時間999999%減",
    "★5イマージュ創作確率-1%", "創作時間50.5%減", "美術品創作確率５０%", "創作確率50%",
    "説明★4創作確率50%", "イマージュ創作確率50%増", "創作時間50%減\n", "★5 創作確率50%" })
    if (UiTextLookup.TryTranslate(ui, jp, out _, unlockName: UnlockName))
        throw new Exception("Unexpected unlock or tool translation: " + jp);
var shopCases = new Dictionary<string,string> {
 ["開封期限：2026/11/08 12:59 まで"]="개봉 기한 2026/11/08 12:59까지",
 ["使用期限：2026/12/12 23:59まで"]="사용 기한 2026/12/12 23:59까지",
 ["【期間：12/12 00:00 ~ 12/25 23:59まで】"]="[기간: 12/12 00:00 ~ 12/25 23:59까지]",
 ["2026/12/12 12:00に更新"]="2026/12/12 12:00에 갱신",
 ["12/12 12:00まで"]="12/12 12:00까지",
 ["20%OFF(上限金額1,000pt)"]="20% OFF (최대 1,000pt)",
 ["利用可能なクーポン3件"]="이용 가능한 쿠폰 3장",
 ["상자を購入しますか？"]="상자를 구매하시겠습니까?",
 ["무기を購入しますか？"]="무기를 구매하시겠습니까?"
};
foreach(var c in shopCases)
 if(!UiTextLookup.TryTranslate(ui,c.Key,out var ko)||ko!=c.Value)throw new Exception("Shop mismatch: "+c.Key+" -> "+ko);
foreach(var jp in new[]{"開封期限：2026/02/30 12:00まで", "使用期限：2026/12/12 24:00まで",
 "【期間：いつかまで】", "2026/13/12 12:00に更新", "02/30 12:00まで", "名前を購入しますか？",
 "説明 開封期限：2026/12/12 12:00まで", "開封期限：2026/12/12 12:00までの話"})
 if(UiTextLookup.TryTranslate(ui,jp,out _))throw new Exception("Unexpected shop translation: "+jp);
foreach(var nl in new[]{"\n", "\r\n"}) {
 string jp="<color=#ffffff>・100pt以上ご購入の場合</color>"+nl+"<color=#ffffff>・お一人様1回限り</color>";
 string expected="<color=#ffffff>・100pt 이상 구매 시</color>"+nl+"<color=#ffffff>・1인당 1회 한정</color>";
 if(!UiTextLookup.TryTranslate(ui,jp,out var ko)||ko!=expected)throw new Exception("Coupon newline changed");
}
Console.WriteLine("PASS: shop patterns, dates, rejection boundaries, and coupon newlines");
var negative=new[]{"-1不足","1,23不足","1.5不足","1234567890不足","未登録※フロア10まで有効","※フロア3まで有効です","※フロア1234まで有効","更新まで12:01","文章2026/11/01 03:59まで","シーズン1234","現在：1周目フロア4の話","シーズン27.5","あと7日以内","あと7時間で完成","あと時間","あと-7分","攻略あと7時間",
 "回数回復まで12:01", "回数回復まで00:60", "APを151回復しました。", "APを-1回復しました。", "BPを107回復しました。",
 "1日目の話", "10000日目", "本文 次回リセット：2026/11/01 04:00", "リセット：2026/11/01 04:00",
 "次回リセット：2026/11/01 04:00 まで", "次回リセット：2026/11/01", "15/月の話", "満月", "1,2/月", "<color=red>炎</u>", "FLOOR", "FLOOR 4",
 "日本語 22個で解放","日本語 の閲覧が必要","제목 の閲覧が必要という説明","덴푸라 22個で解放する","あと1000000000","あと5,89","あと1,234,567,890","3ターン終了","덴푸라 <b>22</b>個で解放"};
foreach(var jp in negative)
 if(UiTextLookup.TryTranslate(ui,jp,out _))throw new Exception("Unexpected translation: "+jp);
foreach (var jp in new[]{"応援編成\n11/10", "応援編成\n1/10の話", "スコア倍率×7.05", "スコア倍率×<b>7.0</b>",
    "<color=#a29284>推奨戦闘力</color> 1,20,300", "受け取り期間 2026/02/30 12:59 まで",
    "受け取り期間 2026/11/26 24:59 まで", "受け取り期間 2026/11/26 12:59 までの話",
    "プレイヤー が アテネス近郊 で", "Normal", "Hard", "Very Hard", "VeryHard", "Nightmare",
    "RANK", "RANK7", "2nd", "3rd", "BATTLE3 HARD", "<color=red>Normal</color>"})
    if (UiTextLookup.TryTranslate(ui,jp,out _)) throw new Exception("Unexpected ADF/date/prose translation: "+jp);
foreach (var (name,particle) in new[]{("葛萌","이(가)"), ("生鶏伯伯","이(가)"), ("が","이(가)"),
    ("A が B","이(가)"), ("<color=red>Team</color>","이(가)"), ("관장","이"), ("화가","가"),
    ("<color=red>관장</color>","이"), ("<b>화가</b>","가"), ("화가😀","이(가)")})
{
    if (!UiTextLookup.TryTranslateRaidScoreLine(name+" が 아테네스 근교 で",out var result)
        || result!=name+particle+" 아테네스 근교에서") throw new Exception("Score-feed name or particle changed: "+name);
}
foreach (var original in new[]{"名前 が 場所", " が 場所 で", "名前 が  で", "普通の文章です"})
    if (UiTextLookup.TryTranslateRaidScoreLine(original,out _)) throw new Exception("Unexpected feed translation: "+original);
// ADF live score feed: accept both " で" and "で" suffixes and resolve mRaidEventBosses.name while keeping player name verbatim.
UiTextLookup.FieldLookup raidField = (string table, string field, string src, out string val) =>
{
    val = (table == "mRaidEventBosses" && field == "name") ? src switch
    {
        "プランタン地区" => "프란탄 지구",
        "ヴォルカン地区" => "볼칸 지구",
        _ => null
    } : null;
    return val != null;
};
foreach (var (src, expected) in new[]{
    ("無駄無駄無駄無駄無駄無駄 が プランタン地区で", "無駄無駄無駄無駄無駄無駄이(가) 프란탄 지구에서"),
    ("e が ヴォルカン地区 で", "e이(가) 볼칸 지구에서"),
    ("관장 が プランタン地区で", "관장이 프란탄 지구에서"),
    ("A が B が ヴォルカン地区で", "A が B이(가) 볼칸 지구에서"),
})
{
    if (!UiTextLookup.TryTranslateRaidScoreLine(src, raidField, out var got) || got != expected)
        throw new Exception($"Raid score line mismatch: {src} -> {got} != {expected}");
}
// Pre-release audit & global placeholder families + negative cases.
foreach (var (src, expected) in new[]{
    ("※絶技レベル1の値", "※절기 레벨 1 기준"),
    ("※絶技レベル10の値", "※절기 레벨 10 기준"),
    ("3.75%/ターン", "3.75%/턴"),
    ("+99%/ターン", "+99%/턴"),
    ("-12.5％/ターン", "-12.5%/턴"),
    ("10<size=22>点</size>", "10<size=22>점</size>"),
    ("300<size=22>点</size>", "300<size=22>점</size>"),
    ("次の報酬まで：10点", "다음 보상까지: 10점"),
    ("次の報酬まで: 3点", "다음 보상까지: 3점"),
    ("10,000点以上にてランキング対象", "10,000점 이상이면 랭킹 대상"),
    ("あと125で信愛LvUP", "신애 LvUP까지 125"),
    ("軽減値：1,250", "경감 수치: 1,250"),
    ("12:00で1,500失効", "12:00에 1,500 소멸"),
    ("<size=18>特技Lv </size>12", "<size=18>특기 Lv </size>12"),
    ("レベル120", "레벨120"),
    ("<color=#fb293d>藝晶石</color> を <color=#fb293d>500個</color> 消費してスキルノードの解放状況をリセットしますか？", "<color=#fb293d>예정석</color> <color=#fb293d>500개</color>를 소비하여 스킬 노드 해금 상태를 초기화하시겠습니까?"),
})
{
    if (!UiTextLookup.TryTranslate(ui, src, out var got) || got != expected)
        throw new Exception($"Global placeholder mismatch: {src} -> {got} != {expected}");
}
foreach (var bad in new[]{"※絶技レベル1の値です", "abc%/ターン", "次の報酬まで：十点", "次の報酬まで：,,,点", "軽減値：1,,250", "あと,12で信愛LvUP", "99:99で100失効", "<color=#1234567>藝晶石</color> を <color=#fb293d>500個</color> 消費してスキルノードの解放状況をリセットしますか？", "レベルMAX", "10<size=22>点</size>獲得"})
    if (UiTextLookup.TryTranslate(ui, bad, out _)) throw new Exception("Unexpected placeholder translation: " + bad);

// FrameBudgetPolicy: high-FPS and battle-pause (timeScale == 0) anti-starvation math.
if (GCCanvas.Services.FrameBudgetPolicy.ShouldOverrideIsJumpy(60) || !GCCanvas.Services.FrameBudgetPolicy.ShouldOverrideIsJumpy(240))
    throw new Exception("FrameBudgetPolicy IsJumpy threshold gate mismatch");
if (GCCanvas.Services.FrameBudgetPolicy.ShouldOverrideWait(60, 1f)
    || !GCCanvas.Services.FrameBudgetPolicy.ShouldOverrideWait(60, 0f)
    || !GCCanvas.Services.FrameBudgetPolicy.ShouldOverrideWait(240, 1f))
    throw new Exception("FrameBudgetPolicy ShouldWait gate mismatch");
// At 240 FPS while paused (timeScale == 0), unscaledTime advances across frames so ShouldWait must NOT starve.
float ft = 10.000f;
if (GCCanvas.Services.FrameBudgetPolicy.ShouldWait(false, 240, 10.015f, 10.004f, ref ft) || ft != 10.004f)
    throw new Exception("Next unscaled frame must proceed even when over 8.33ms budget");
if (!GCCanvas.Services.FrameBudgetPolicy.ShouldWait(false, 240, 10.015f, 10.004f, ref ft))
    throw new Exception("Same unscaled frame over 8.33ms budget must still yield");
if (GCCanvas.Services.FrameBudgetPolicy.ShouldWait(true, 240, 10.015f, 10.004f, ref ft))
    throw new Exception("ShouldIgnoreJumpyFrame must bypass wait");
if (GCCanvas.Services.FrameBudgetPolicy.ShouldWait(false, 240, 10.009f, 10.004f, ref ft))
    throw new Exception("5ms elapsed (< 8.33ms 60 FPS budget) must NOT be treated as jumpy at 240 FPS");
// At 30 FPS paused, retain the native 16.67ms budget instead of tightening to 8.33ms.
if (GCCanvas.Services.FrameBudgetPolicy.ShouldWait(false, 30, 10.016f, 10.004f, ref ft))
    throw new Exception("12ms elapsed (< 16.67ms 30 FPS budget) must NOT yield at 30 FPS paused");
// 1.0.8: DefaultJumpyThreshold high-FPS clamp (SmoothScrollFactory<T>.Acquire.MoveNext anti-starvation).
if (Math.Abs(GCCanvas.Services.FrameBudgetPolicy.EffectiveDefaultJumpyThreshold(240) - (0.5f / 60f)) > 1e-6f)
    throw new Exception("DefaultJumpyThreshold @ 240 FPS must clamp to 60 FPS native budget (8.333ms)");
if (Math.Abs(GCCanvas.Services.FrameBudgetPolicy.EffectiveDefaultJumpyThreshold(30) - (0.5f / 30f)) > 1e-6f)
    throw new Exception("DefaultJumpyThreshold @ 30 FPS must preserve 16.667ms budget");
// 1.0.8: Track 2B extended format rules & Track 8 live server-generated Present Box / marquee rules.
var v108Cases = new Dictionary<string, string>
{
    ["(エラーコード:9999)"] = "(오류 코드:9999)",
    ["(エラーコード:100_200)"] = "(오류 코드:100_200)",
    ["1APあたり10"] = "AP 1당 10",
    ["1APあたり10、1BPあたり20"] = "AP 1당 10, BP 1당 20",
    ["1BPあたり10"] = "BP 1당 10",
    ["1回の一括合成で選択可能な素材は最大4体までです。"] = "1회 일괄 합성으로 선택할 수 있는 재료는 최대 4체입니다.",
    ["CHALLENGE4相当！"] = "CHALLENGE4급!",
    ["Rank4級"] = "Rank4급",
    ["Rank3級/上位10%"] = "Rank3급/상위 10%",
    ["Rank3級:Rank1-5"] = "Rank3급: Rank1-5",
    ["4%増加"] = "4% 증가",
    ["物理シールド 炎エレメント<color=#F64873>25.0%</color>軽減"] = "물리 실드 불 엘리먼트 <color=#F64873>25.0%</color> 경감",
    ["4ヶ月前"] = "4개월 전",
    ["4倍速"] = "4배속",
    ["4分前"] = "4분 전",
    ["4年前"] = "4년 전",
    ["4日"] = "4일",
    ["4日前"] = "4일 전",
    ["4日後にGET"] = "4일 후 획득",
    ["4時間前"] = "4시간 전",
    ["4段階強化で解放"] = "4단계 강화 시 해금",
    ["4点"] = "4점",
    ["4秒"] = "4초",
    ["1000点以上でランキング対象"] = "1000점 이상이면 랭킹 대상",
    ["※特技レベル5の値"] = "※특기 레벨 5 기준",
    ["イマージュ(4種)"] = "이마쥬(4종)",
    ["イマージュ4体と別離し、銀貨10を獲得しました"] = "이마쥬 4체와 이별하고 은화 10을(를) 획득했습니다",
    ["シーカーズブーツを<color=#F64873>【4】</color>消費して\n自動で探索を行います"] = "시커즈 부츠를 <color=#F64873>【4】</color>개 소비하여\n자동으로 탐색합니다",
    ["ステップ4"] = "스텝 4",
    ["チュートリアル4：完了"] = "튜토리얼 4: 완료",
    ["チーム4"] = "팀 4",
    ["チーム4\nに編成中"] = "팀 4\n에 편성 중",
    ["パターン4"] = "패턴 4",
    ["パッシブ4"] = "패시브 4",
    ["パッシブ4に効果が追加されました"] = "패시브 4에 효과가 추가되었습니다",
    ["パッシブ4を新たに抽選された効果で上書きしますか？"] = "패시브 4에 새로 추첨된 효과를 덮어쓰시겠습니까?",
    ["フロア：4"] = "층: 4",
    ["ミュージアムレベル4で開放"] = "미술관 레벨 4 달성 시 개방",
    ["信愛度Lv4以上で解放"] = "신애도 Lv4 이상 달성 시 해금",
    ["全4件"] = "전체 4건",
    ["消費AP 4/10"] = "소모 AP 4/10",
    ["消費BP 4/10"] = "소모 BP 4/10",
    ["獲得数はA〜Sのクリアランクが対象です"] = "획득 수량은 클리어 랭크 A~S에 적용됩니다",
    ["発現率：12.5%"] = "발현 확률: 12.5%",
    ["達成度 4%"] = "달성도 4%",
    ["毎月1日にリセット"] = "매월 1일에 초기화",
    // Track 8: live server-generated Present Box & marquee patterns
    ["12/8 人気ランキング上位記念"] = "12/8 인기 랭킹 상위 기념",
    ["11/1 人気ランキング上位記念"] = "11/1 인기 랭킹 상위 기념",
    ["2026年12月予定公開記念プレゼント"] = "2026년 12월 일정 공개 기념 선물",
    ["11月の予定のお知らせお休みのお詫び"] = "11월 일정 공지 휴재 사과 보상",
    ["2026年11月の予定のお知らせお休みのお詫び"] = "2026년 11월 일정 공지 휴재 사과 보상",
    ["12/18 メンテナンスご協力のお礼と不具合のお詫び"] = "12/18 점검 협조 감사 및 오류 보상",
    ["14時よりメンテナンスを実施いたします。詳細はお知らせよりご確認ください。"] = "14시부터 점검을 진행합니다. 자세한 내용은 공지사항에서 확인해 주세요.",
    ["14:30時よりメンテナンスを実施いたします。詳細はお知らせよりご確認ください。"] = "14:30부터 점검을 진행합니다. 자세한 내용은 공지사항에서 확인해 주세요.",
    ["【チーム4】の編成を解散します"] = "【팀 4】의 편성을 해산합니다",
    ["【マイ編成】の編成を解散します"] = "【マイ編成】의 편성을 해산합니다",
};
foreach (var c in v108Cases)
    if (!UiTextLookup.TryTranslate(ui, c.Key, out var vko) || vko != c.Value)
        throw new Exception($"1.0.8 format mismatch: {c.Key} -> {vko} (expected {c.Value})");
foreach (var bad108 in new[] { "4,日", "1,,秒", "4,点" })
    if (UiTextLookup.TryTranslate(ui, bad108, out var badKo))
        throw new Exception($"1.0.8 malformed grouped number matched: {bad108} -> {badKo}");
Console.WriteLine("PASS: 1.0.7+1.0.8 ADF raid score, global placeholders, server patterns, and FrameBudgetPolicy unit tests");
// Native battle buttons contain a heading and numeric lines in one TMP string.
// Check both platform newlines, screenshot values, HP percentages, and CT.
var battleCases = new Dictionary<string,string>();
foreach (var nl in new[]{"\n", "\r\n"})
{
    foreach (var (required, missing) in new[]{(115,14),(130,29),(120,19),(0,0),(int.MaxValue,1)})
        battleCases.Add($"必要熱情{nl}{required}{nl}(-{missing})", $"필요 열정{nl}{required}{nl}(-{missing})");
    battleCases.Add($"必要HP{nl}30%{nl}(-10%)", $"필요 HP{nl}30%{nl}(-10%)");
    battleCases.Add($"残りCT{nl}2", $"남은 CT{nl}2");
}
foreach (var c in battleCases)
{
    foreach (var (before, after) in new[]{("", ""), ("<color=red>", "</color>"), (" ", "\n")})
        if (!UiTextLookup.TryTranslate(ui,before+c.Key+after,out var ko) || ko!=before+c.Value+after)
            throw new Exception("Battle numeric suffix changed: "+c.Key);
    if (UiTextLookup.TryTranslate(new Dictionary<string,string>(),c.Key,out _))
        throw new Exception("Battle heading requires reviewed dictionary entry");
}
var battleExact = new Dictionary<string,string>(ui) { ["必要熱情\n115\n(-14)"] = "exact override" };
if (!UiTextLookup.TryTranslate(battleExact,"必要熱情\n115\n(-14)",out var battleOverride) || battleOverride!="exact override")
    throw new Exception("Battle exact entry must take precedence");
foreach (var jp in new[]{"必要熱情\n115", "必要熱情\n115\n(+14)", "必要熱情\n115\n(-14%)",
    "必要熱情\n115\n(-14)の説明", "説明\n必要熱情\n115\n(-14)", "必要熱情\nスキップ\n(-14)",
    "必要熱情\n<b>115</b>\n(-14)", "必要熱情\r\n115\n(-14)", "必要熱情\n-1\n(-14)",
    "必要熱情\n１１５\n(-14)", "必要熱情\n10000000000\n(-14)", "必要HP\n30\n(-10)",
    "必要HP\n30%\n(-10)", "必要HP\n30.5%\n(-10%)", "残りCT\n2ターン", "残りCT\n2\n3",
    "残りCT\r2", "火傷状態\n1", "回数不足\n1", "メインクエスト\nスキップ"})
    if (UiTextLookup.TryTranslate(ui,jp,out _)) throw new Exception("Unexpected battle/prose translation: "+jp);
Console.WriteLine($"PASS: {battleCases.Count} battle labels with wrappers, dictionary/exact priority, and 20 rejection cases");
// The deck-copy sentence translates around, never inside, the user-owned name.
// Even names present in ui.json (or containing template syntax) stay verbatim.
foreach(var name in new[]{"Example team", "나의 편성", "メインクエスト", "{0}", new string('x',120)})
foreach(var color in new[]{"#fb293d", "#ABCDEF80"})
{
    string span=$"<color={color}>{name}</color>";
    if(!UiTextLookup.TryTranslate(ui,"編成の内容を"+span+"に上書きします",out var ko)
       || ko!=span+"에 이 편성을 덮어씁니다")throw new Exception("Deck name changed: "+name);
}
foreach(var label in new[]{"編成の内容をExample teamに上書きします",
 "編成の内容を<color=red>Team</color>に上書きします",
 "編成の内容を<color=#fb293d><b>Team</b></color>に上書きします",
 "編成の内容を<color=#fb293d>Team\nname</color>に上書きします",
 "編成の内容を<color=#fb293d></color>に上書きします",
 "編成の内容を<color=#fb293d>"+new string('x',121)+"</color>に上書きします",
 "前編成の内容を<color=#fb293d>Team</color>に上書きします",
 "編成の内容を<color=#fb293d>Team</color>に上書きしますか"})
 if(UiTextLookup.TryTranslate(ui,label,out _))throw new Exception("Unexpected deck translation: "+label);
if(UiTextLookup.TryTranslate(new Dictionary<string,string>(),"編成の内容を<color=#fb293d>Team</color>に上書きします",out _))
 throw new Exception("Deck translation requires reviewed format");
foreach(var jp in new[]{"第1000章", "第10章の話", "前第10章", "第十章", "あ"})
 if(UiTextLookup.TryTranslate(ui,jp,out _))throw new Exception("Unexpected chapter/glyph translation: "+jp);
var glossary = GlossaryIndex.Sort(new[]{"아테네스","산소비노","관장","공방","미술관"}, x=>x).ToArray();
var sections = GlossaryIndex.Sections(glossary).ToArray();
if (!glossary.SequenceEqual(new[]{"공방","관장","미술관","산소비노","아테네스"})
    || !sections.SequenceEqual(new[]{("가",0),("마",2),("사",3),("아",4)}))
 throw new Exception("Glossary ordering/index target mismatch");
foreach(var c in ui)if(!UiTextLookup.TryTranslate(ui,c.Key,out var ko)||ko!=c.Value)throw new Exception("Exact regression: "+c.Key);
Console.WriteLine($"PASS: {ui.Count} exact pairs; {cases.Count} wrappers/numeric/date labels; {negative.Length} negative/HOLD boundaries");
