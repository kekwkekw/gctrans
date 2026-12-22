internal static class MaterialExchangeCases
{
    internal static IEnumerable<(string, string)> ForNewline(string nl)
    {
        const string source = "【忘却のパレット】のオーブ", target = "【芸術を守る楯】のオーブ";
        const string from = "【망각의 팔레트】의 오브", to = "【예술을 지키는 방패】의 오브";
        string Prompt(string a, string b) => $"{a}で{nl}{b}と交換します。{nl}よろしいですか？";
        string Expected(string a, string b) => $"{a} 소모{nl}{b} 획득{nl}교환하시겠습니까?";
        static string Color(string hex, string value) => $"<color=#{hex}>{value}</color>";

        // The native popup formats the name and quantity independently.
        static string Slot(string name, string hex, int count) =>
            Color("FB293DFF", name) + " " + Color(hex, "×" + count);
        foreach (string a in new[] { source, from })
        foreach (string b in new[] { target, to })
        foreach (var (spent, received) in new[] { (12, 1), (1, 10), (1000, 500) })
            yield return (Prompt(Slot(a, "229AD8FF", spent), Slot(b, "F76C0FFF", received)),
                Expected(Slot(from, "229AD8FF", spent), Slot(to, "F76C0FFF", received)));

        foreach (var (a, b) in new[] { (source, target), (from, to) })
        foreach (var render in new Func<string,string,string,string>[] {
            (name, n, c) => name + "×" + n,
            (name, n, c) => name + Color(c, "×" + n),
            (name, n, c) => Color(c, name) + "×" + n,
            (name, n, c) => Color(c, name) + Color(c, "×" + n),
            (name, n, c) => name + "×" + Color(c, n),
            (name, n, c) => Color(c, name + "×" + n)
        })
            yield return (Prompt(render(a, "12", "229AD8"), render(b, "1", "F76C0F")),
                Expected(render(from, "12", "229AD8"), render(to, "1", "F76C0F")));

        yield return (Prompt(source + "　× 1,200", target + "×1"), Expected(from + "　× 1,200", to + "×1"));
        const string tea = "저택의 찻잔・파랑×1";
        yield return (Prompt(source + "×12", tea), Expected(from + "×12", tea));
        // Neither a partial translation nor a different Master field may fill a missing item.
        foreach (string invalid in new[] { "未登録XYZ×1", "マンスリーパス1500×1", source,
            "찻잔・青×1", source + "×1,00", source + "<color=#229AD8>×1", "<b>" + from + "</b>×1",
            from + "×1</color>", from + "×<color=#229AD8>1</size>" })
        {
            string before = Prompt(invalid, target + "×1"), after = Prompt(source + "×12", invalid);
            yield return (before, before);
            yield return (after, after);
        }
    }
}
