using GCCanvas.Patches;
using System.Text.RegularExpressions;

int count = 0;
void Check(bool ok) { if (!ok) throw new Exception("PanelFlow " + count); count++; }
string Highlight(string s) => "\u200b<material=GameFont_OutLineGachaSkillStrong><gradient=Gradient-Strong-Vertical><size=120%>" + s + "</size></gradient></material>";
foreach (int power in new[]{35,42,49,56,63,70})
{
    string s = "아군 전원에게 공격" + Highlight(power + "%") + " 증가＜6턴＞(해제 불가・중첩 가능)/자신에게 분기・진안 부여";
    Check(PanelFlow.Skill(s,true)==s.Replace("(", "\n("));
    string detail = s.Replace("공격", "<link=\"1,offence\"><color=#0ec477><u>공격</u></color></link>");
    Check(PanelFlow.Skill(detail,false)==detail.Replace("/자신에게", "\n자신에게"));
    Check(PanelFlow.Skill(s+"/다른 효과",true)==s+"/다른 효과");
    Check(PanelFlow.Skill(s.Replace("<gradient", "<unknown"),true)==s.Replace("<gradient", "<unknown"));
}
foreach (int power in new[]{50,60,70,80,90,100})
{
    string s = "계통：예도에 대한 피해 " + Highlight(power+"%") + " 상승/명중 대상의 <link=\"a/b\">물 실드</link> 해제/자신에게 기염 부여/아이보리 아군 전원에게 불변 부여";
    foreach (bool preview in new[]{true,false})
    {
        var result=PanelFlow.Skill(s,preview);
        Check(result==s.Replace("/명중","\n명중").Replace("/아이보리","\n아이보리"));
        Check(PanelFlow.Skill(result,preview)==result);
        Check(result.Replace("\n","/")==s);
    }
}
Check(!PanelFlow.TryTitle("백은의 밤, 서로를 아끼는 인연 픽업 가챠", out _));
Check(PanelFlow.TryTitle("아테네스 예술제 가챠 ～아르테～",out var title) && title.EndsWith("\n～아르테～"));
foreach (string file in args)
foreach (string line in File.ReadLines(file))
{
    var match=Regex.Match(line,@"\[PanelQA\] (slide|detail) (.*)$");
    if (!match.Success) continue;
    string text=match.Groups[2].Value;
    if (!PanelFlow.Candidate(text)) continue;
    string result=PanelFlow.Skill(text,match.Groups[1].Value=="slide");
    Check(result!=text);
    Console.WriteLine(Regex.Replace(result, "<[^>]+>", "").Replace('\n','|'));
}
Console.WriteLine("PanelFlow checks passed: "+count);

string Trial(string source,int lines=3,float width=400)
{
    string plain=Regex.Replace(source,"<[^>]+>","");
    int n=plain.Length;
    return BattleFlow.Plan(source,plain,Enumerable.Repeat(12f,n).ToArray(),
        Enumerable.Range(0,n).Select(i=>Math.Min(lines-1,i/23)).ToArray(),lines,width,out _);
}
const string battle="위력 200%/명중 대상을 1칸 끌어당기기/명중 대상에게 확률로 번개 약점 부여/명중 대상에게 확률로 물리 약점 부여/자신에게 기염 부여";
foreach (string s in new[]{battle,battle.Replace("번개","<link=\"x/y\"><color=#ffc000>번개</color></link>"),battle.Replace("200%","163.9%"),battle.Replace("기염","기염＜3턴＞"),battle.Replace("기염","1/3")})
{
    var value=Trial(s);
    Check(value!=null && value.Split('\n').Length==3);
    Check(value.Replace("/\n","/").Replace('\n',' ')==s);
    Check(!value.Contains("번\n개") && !value.Contains("1/\n3"));
}
var four=Trial(battle,4);
Check(four!=null && four.Split('\n').Length==4);
Check(four.Replace("/\n","/").Replace('\n',' ')==battle);
Check(Trial(battle,6)==null);
Check(Trial(battle,1)==null);
Check(Trial(battle,3,150)==null);
Check(Trial(battle+"\n")==null);
Check(Trial(battle+"<color=red>")==null);
Check(Trial("<sprite=1>"+battle)==null);
Check(Trial("<link=\"A\">"+battle+"</link>")==null);
Console.WriteLine("Including battle checks passed: "+count);

// Layout is sampled on every third frame, independently of text updates.
var bounds = new BattleBounds();
foreach (float stale in new[]{890f,5038f,-16f})
{
    bounds.Begin(0);
    Check(!bounds.Ready(0,0,stale,1920,1,true));
    Check(!bounds.Ready(3,0,1206,1920,1,true));
    Check(bounds.Ready(6,0,1206,1920,1,true));
    Check(!bounds.Due(9) && bounds.Due(21));
    Check(!bounds.Ready(21,0,1206,1920,1,true) && !bounds.Due(24));
}
bounds.Begin(0);
Check(!bounds.Ready(0,0,5038,1920,1,true));
Check(bounds.Ready(3,0,5038,1920,1,true));
Check(!bounds.Ready(18,0,1378,1920,1,true));
Check(bounds.Ready(21,0,1378,1920,1,true));
bounds.Begin(0);
for(int i=0;i<12;i++) bounds.Miss(i*3);
Check(!bounds.Due(45));
Check(BattleFlow.Fits(4,101.7f,101.7f) && BattleFlow.Fits(5,127.6f,127.7f));
Check(!BattleFlow.Fits(4,101.7f,104) && !BattleFlow.Fits(5,127.6f,101.7f));
Check(!BattleFlow.Fits(3,90,90) && !BattleFlow.Fits(6,150,150));
void Scroll(string original,float[] advances,bool want)
{
    string text=original.Replace("|","");
    var lines=original.Split('|');
    var row=lines.SelectMany((x,i)=>Enumerable.Repeat(i,x.Length)).ToArray();
    string rich=text.Replace("피해","<link=\"a/b\">피해</link>");
    var result=BattleFlow.Plan(rich,text,advances,row,lines.Length,640,out int expected);
    Console.WriteLine("Scroll "+result?.Replace('\n','|'));
    if(!want){Check(result==null);return;}
    Check(result!=null && expected==lines.Length);
    Check(result.Replace("/\n","/").Replace("・\n","・").Replace('\n',' ')==rich);
    Check(result.Split('\n').Length==expected);
    Check(!result.Contains("기\n교") && !result.Contains("계\n통") && !result.Contains("1명에\n게"));
    Check(string.Concat(result.Split('\n').Take(3)).Count(c=>c=='/')>=string.Concat(lines.Take(3)).Count(c=>c=='/'));
    Check(BattleFlow.Plan("<nobr>"+rich+"</nobr>",text,advances,row,lines.Length,640,out _)==null);
    Check(BattleFlow.Plan(rich,text,advances,row,lines.Length,300,out _)==null);
}
Scroll("범위 내 적에게 위력 163.9%의 물리 피해（물리엘리먼트）/아군 |전원에게 공격25% 증가＜3턴＞/범위 내 바이올렛 아군 전원에게 |공격35% 증가＜6턴＞(중첩 가능)/출현 중, 적의 방어・정신・기|교・민첩을 감소시키는 「지옥의 문＋」 소환（최대 1）",new float[]{21.72f,21.72f,6.48f,21.72f,6.48f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,14.05f,14.05f,14.05f,5.9f,14.05f,17.69f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,23.64f,21.72f,21.72f,21.72f,21.72f,21.72f,21.72f,23.64f,9.98f,21.72f,22.08f,6.48f,21.72f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,14.05f,14.05f,17.69f,6.48f,21.72f,21.72f,23.64f,14.05f,21.72f,23.64f,9.98f,21.72f,21.72f,6.48f,21.72f,6.48f,21.72f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,21.72f,22.08f,6.48f,21.72f,21.72f,14.05f,14.05f,17.69f,6.48f,21.72f,21.72f,23.64f,14.05f,21.72f,23.64f,9.31f,21.72f,21.72f,6.48f,21.72f,21.72f,9.31f,9.98f,21.72f,21.72f,6.48f,21.72f,6.48f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,23.64f,21.72f,21.72f,23.64f,22.08f,21.72f,23.64f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,21.72f,21.72f,21.72f,6.48f,23.64f,21.72f,21.72f,21.72f,6.48f,21.72f,23.64f,23.64f,6.48f,21.72f,21.72f,23.64f,21.72f,21.72f,6.48f,14.05f,23.64f},true);
Scroll("범위 내 적에게 위력 346.1%의 특수 피해（물엘리먼트）/계|통：조각에 대한 피해 100% 상승/오브젝트 소환을 사용할 때마다 |피해 50% 상승（상한 5회）/자신과 공격이 가장 높은 아군 1명에|게 민첩50% 증가＜6턴＞(중첩 가능)/적 처치 시 입혼 게이지가 |100% 이상이면 입혼 발동",new float[]{21.72f,21.72f,6.48f,21.72f,6.48f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,14.05f,14.05f,14.05f,5.9f,14.05f,17.69f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,23.64f,21.72f,21.72f,21.72f,21.72f,21.72f,23.64f,9.98f,22.08f,21.72f,23.64f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,14.05f,14.05f,14.05f,17.69f,6.48f,21.72f,21.72f,9.98f,21.72f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,22.08f,6.48f,21.72f,21.72f,6.48f,14.05f,14.05f,17.69f,6.48f,21.72f,21.72f,23.64f,21.72f,21.72f,6.48f,14.05f,21.72f,23.64f,9.98f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,14.05f,21.72f,22.08f,21.72f,6.48f,21.72f,21.72f,14.05f,14.05f,17.69f,6.48f,21.72f,21.72f,23.64f,14.05f,21.72f,23.64f,9.31f,21.72f,21.72f,6.48f,21.72f,21.72f,9.31f,9.98f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,21.72f,22.08f,6.48f,14.05f,14.05f,14.05f,17.69f,6.48f,21.72f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f},true);
Scroll("범위 내 적에게 위력 301.9%의 특수 피해（물엘리먼트）/공격 대|상이 적을수록 피해 상승（최대 70%）/「소울（공격 버프）」 |소환（최대 8）/자신에게 이동3 증가＜3턴＞/적 처치 시 |100%의 확률로 재행동（매 턴 1회까지）",new float[]{21.72f,21.72f,6.48f,21.72f,6.48f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,14.05f,14.05f,14.05f,5.9f,14.05f,17.69f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,23.64f,21.72f,21.72f,21.72f,21.72f,21.72f,23.64f,9.98f,21.72f,21.72f,6.48f,22.08f,21.72f,21.72f,6.48f,21.72f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,6.48f,21.72f,21.72f,23.64f,21.72f,21.72f,6.48f,14.05f,14.05f,17.69f,23.64f,9.98f,23.64f,21.72f,21.72f,23.64f,21.72f,21.72f,6.48f,21.72f,21.72f,23.64f,24.0f,6.48f,21.72f,21.72f,23.64f,21.72f,21.72f,6.48f,14.05f,23.64f,9.98f,21.72f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,14.05f,6.48f,21.72f,21.72f,23.64f,14.05f,21.72f,23.64f,9.98f,21.72f,6.48f,21.72f,21.72f,6.48f,22.08f,6.48f,14.05f,14.05f,14.05f,17.69f,21.72f,6.48f,21.72f,21.72f,21.72f,6.48f,21.72f,21.72f,21.72f,23.64f,21.72f,6.48f,21.72f,6.48f,14.05f,21.72f,21.72f,21.72f,23.64f},false);
Console.WriteLine("Including scroll and bounds checks passed: "+count);
