using GCCanvas.Patches;

internal static class PipelineTests
{
    internal static void Run()
    {
        var dict = new Dictionary<string, string>
        {
            ["重複"] = "사전", ["銀貨 ×1"] = "정확", ["第{0}章"] = "제{0}장",
            ["{0} の閲覧が必要"] = "{0} 열람 필요", ["{0} {1}個で解放"] = "{0} {1}개",
            ["祝祭"] = "사전 축제", ["単独"] = "단독",
            ["あと{0}回"] = "남은 횟수 {0}회", ["あと{0}/{1}回"] = "{0}/{1}회 남음", ["本日あと{0}回"] = "오늘 앞으로 {0}회"
        };
        static bool Display(string input, out string output)
        {
            output = input == "重複" ? "표시" : null;
            return output != null;
        }
        static bool Field(string table, string field, string name, out string result)
        {
            result = (table, field, name) switch
            {
                ("mUnits", "ml_name", "アルテ") => "아르테",
                ("mEvents", "ml_title", "祝祭") => "축제",
                ("slim_mGachaGroups", "ml_name", "祝祭") => "기념",
                _ => null
            };
            return result != null;
        }
        static bool Master(string input, out string result)
        {
            result = input switch
            {
                "銀貨 ×2" or "未登録を購入しますか？" or "第3章" or "2026年1月2日" or
                "不明 の閲覧が必要" or "不明 3個で解放" => "잘못된 대체",
                " <b>単独</b> " => "전체", "原文" => "마스터", _ => null
            };
            return result != null;
        }
        var labels = new UiTextLookup.LabelSources(Display, (s, _) => s == "銀貨" ? "은화" : null, Field, Master);
        void Check(string source, string expected)
        {
            bool found = UiTextLookup.TryTranslate(dict, source, out var value,
                unlockName: (s, episode) => s == "既知" && episode ? "제목" : null, labels: labels);
            if (found != (expected != null) || value != expected) throw new Exception($"Pipeline {source} -> {value}");
        }
        Check("重複", "표시");
        Check("銀貨 ×1", "정확");
        Check("銀貨 ×2", "은화 ×2");
        Check("未登録を購入しますか？", null);
        Check("第3章", "제3장");
        Check("第3章\n", "제3장\n");
        Check("第3章\r\n", "제3장\r\n");
        Check("<b><b><b><b><b><b>単独</b></b></b></b></b></b>", "<b><b><b><b><b><b>단독</b></b></b></b></b></b>");
        Check("2026年1月2日", "2026년 1월 2일");
        Check("2026年1月2日 3:45 まで", "2026년 1월 2일 3:45까지");
        Check("アルテ生誕祭プレゼント", "아르테 탄생제 선물");
        Check("[祝祭]報酬", "[축제] 보상");
        Check("[祝祭ログインボーナス]報酬", "[축제 로그인 보너스] 보상");
        Check("ガチャ[祝祭]報酬", "가챠 [기념] 보상");
        Check(" <b>単独</b> ", "전체");
        Check("  <color=red><b> 重複 </b></color>　", "  <color=red><b> 표시 </b></color>　");
        Check("不明 の閲覧が必要", null);
        Check("不明 3個で解放", null);
        Check("[BATTLE1]クリア", "[BATTLE1] 클리어");
        Check("[BATTLE6]クリア", "[BATTLE6] 클리어");
        Check("[BATTLE12]クリア", "[BATTLE12] 클리어");
        Check("[BATTLE0006]クリア", "[BATTLE0006] 클리어");
        foreach (string input in new[] { "[BATTLE]クリア", "[BATTLE6]クリア記念", "[BATTLE12345]クリア",
            "[BATTLE６]クリア", "[battle6]クリア", "[BATTLE 6]クリア", " [BATTLE6]クリア",
            "[BATTLE6]クリア\n", "<b>[BATTLE6]クリア</b>", "条件\n[BATTLE6]クリア", "[[BATTLE6]クリア]報酬" })
            Check(input, null);
        dict["[BATTLE6]クリア"] = "사전 우선";
        Check("[BATTLE6]クリア", "사전 우선");
        Check("<b>既知 の閲覧が必要</b>", "<b>제목 열람 필요</b>");
        Check("重複\r\n未登録\r\n原文\r\n第3章", "표시\r\n未登録\r\n마스터\r\n제3장");
        Check("あと1回", "남은 횟수 1회");
        Check("あと2/5回", "2/5회 남음");
        Check("本日あと3回", "오늘 앞으로 3회");
        Check("攻撃アップ<color=#F76C0F>+25%</color>", "공격 증가<color=#F76C0F>+25%</color>");
        Check("攻撃アップ（消去不可）\n<color=#F76C0F>+30.5%</color>", "공격 증가(해제 불가)\n<color=#F76C0F>+30.5%</color>");
        Check("攻撃アップ（消去不可）\r\n<color=#F76C0F>+10%</color>", "공격 증가(해제 불가)\r\n<color=#F76C0F>+10%</color>");
        Check("攻撃アップ<color=#F76C0F>+25%</color> extra", null);
        Check("AP が 10 不足しています", "AP이(가) 10 부족합니다");
        Check("未登録XYZ が 10 不足しています", null);
        Check("水・土・日曜日に開放", "수·토·일요일에 개방");
        Check("月曜日に開放", "월요일에 개방");
        Check("水・・日曜日に開放", null);
        Check("信愛Lv.2で解放", "신애 Lv.2 달성 시 해금");
        Check("Lv10以上で解放", "Lv10 이상 달성 시 해금");
        Check("シーズン12ルール", "시즌 12 규칙");
        Check("スタイル（8種）", "스타일(8종)");
        Check("現在2箱目", "현재 2번째 박스");
        Check("4箱目以降", "4번째 박스 이후");
        Check("1〜3箱目", "1~3번째 박스");
        Check("1～3箱目", "1~3번째 박스");
        Check("1,000箱目", "1,000번째 박스");
        Check("ボックス：1,000箱目", "박스: 1,000번째");
        Check(",箱", null);
        Check("スタイル（,種）", null);
        Check("5箱", "5개 박스");
        Check("ボックス：5箱", "박스: 5개");
        Check("未踏破エリアが<COLOR=#fb293d>2</COLOR>ありますが、\r\n次のフロアへ進みますか？",
            "미탐색 구역이 <COLOR=#fb293d>2</COLOR>개 남아 있습니다.\r\n다음 층으로 이동하시겠습니까?");
        Check("開催期間：12月31日23:59まで", "개최 기간: 12월 31일 23:59까지");
        Check("02月30日12:00まで", null);
        Check("12月31日24:00まで", null);
        Check(" 10<size=20>フロア</size>", " 10<size=20>층</size>");
        Check("3<size=20>回</size>", "3<size=20>회</size>");
        Check("3体まで有効(重複2体まで)", "3체까지 적용(중복 2체까지)");
        Console.WriteLine("PASS label precedence, shop and unlock guards, composites, nested wrappers and multiline");
    }
}
