using System.Text;
using GCCanvas.Patches;
using GCCanvas.Services;
using GCCanvas;
using DMM.OLG.Unity.Extensions.Novel;
using UnityEngine;
using System.Text.Json;

var dictionary = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(args[0]))!;
string Render(Component text, string value) => !UiTextScope.IsProtected(text) && UiTextLookup.TryTranslate(dictionary,value,out var translated) ? translated : value;
var ordinary = new Component();
foreach (var pair in dictionary.Where(p=>p.Key.Length==1))
    if (Render(ordinary,pair.Key)!=pair.Value) throw new Exception("Single-character UI blocked: "+pair.Key);
foreach (var owner in new Component[] {new TMPro.TMP_InputField(),new UnityEngine.UI.InputField(),new EventText(),new EventMessageWindow(),new EventSelectObj()})
{
    var nested = new Component { Parent=new Component { Parent=owner } };
    foreach (var text in new[]{"月","日","雷","前","スキップ","전(前)관장","寝正月",
        "必要熱情\r\n115\r\n(-14)","必要HP\n30%\n(-10%)","残りCT\n2",
        "応援編成\n0/10","スコア倍率×7.0","受け取り期間 2026/11/26 12:59 まで"})
        if(Render(nested,text)!=text)throw new Exception("Protected display altered: "+text);
}
if(Render(new Component {Parent=new Component()},"閉じる")!="닫기")throw new Exception("Menu button blocked");
if(Render(new Component {Parent=new Component()},"必要熱情\r\n115\r\n(-14)")!="필요 열정\r\n115\r\n(-14)")
    throw new Exception("Battle command outside protected ancestry blocked");
var originalOption = new Component { transform = new Transform { name = "Label", parent = new Transform { name = "OriginalSettings", parent = new Transform { name = "GCCanvasOptionsViewport" } } } };
if (UiTextScope.IsProtected(originalOption)) throw new Exception("Native options under mod viewport must remain translatable");
foreach (var panel in new[] { "GCCanvasBackgroundSettings", "GCCanvasTranslationSettings", "GCCanvasFrameRateSettings", "GCCanvasToastError" })
    if (!UiTextScope.IsProtected(new Component { transform = new Transform { parent = new Transform { name = panel } } })) throw new Exception("Mod controls must stay protected");
Console.WriteLine("PASS: 21 single-character keys; input, Novel/choice/ruby ancestry; unrelated menu controls");

// Exercise production buffer hooks around a simulated TMP parse, including F2
// on the same controls after the source data has been loaded asynchronously.
var label = new TMPro.TMP_Text { transform = originalOption.transform };
var tip = new Gc.LoadingTipsPageParts();
var heading = tip.title = new TMPro.TMP_Text { Parent = tip };
var body = tip.desc = new TMPro.TMP_Text { Parent = tip };
var other = new TMPro.TMP_Text { Parent = tip };
var equipment = new TMPro.TMP_Text();
var legacy = new UnityEngine.UI.Text();
void Equal(string actual,string expected)
{
    if (actual!=expected) throw new Exception($"{actual} != {expected}");
}
label.Set("閉じる");
equipment.Set("<color=#FFFFFF>体力15%増加</color>");
string value = "閉じる";
UiPatch.SetLegacyTextPrefix(legacy,ref value);
legacy.text=value;
Equal(label.Visible,"閉じる");
UiPatch.Publish(dictionary); heading.Set("同文");body.Set("同文");other.Set("同文");
DisplayForms.Remember("体力15%増加","체력15% 증가");
for (int i=0; i<12; i++)
{
    bool enabled = TranslationState.IsEnabled = i%2==0;
    UiPatch.RefreshActiveTexts();
    Equal(heading.Visible,enabled?"ml_title":"同文");
    Equal(body.Visible,enabled?"ml_desc":"同文");
    Equal(other.Visible,"同文");
    Equal(UiPatch.ReadBuffer(body),"同文");
    Equal(label.Visible,enabled?"닫기":"閉じる");
    Equal(legacy.text,enabled?"닫기":"閉じる");
    Equal(equipment.Visible,enabled?"<color=#FFFFFF>체력15% 증가</color>":"<color=#FFFFFF>体力15%増加</color>");
    Equal(UiPatch.ReadBuffer(equipment),"<color=#FFFFFF>体力15%増加</color>");
    Equal(UiPatch.ReadBuffer(label),"閉じる");
}
TranslationState.IsEnabled=true;
label.Set("닫기");
equipment.Set("別の文字😀");
TranslationState.IsEnabled=false;
UiPatch.RefreshActiveTexts();
Equal(label.Visible,"닫기");
Equal(equipment.Visible,"別の文字😀");
var element = new Gc.ElementTypeView();
var damage = element._text = new TMPro.TMP_Text { Parent = element };
var weekday = new TMPro.TMP_Text();
TranslationState.IsEnabled=true;
damage.Set("火");
weekday.Set("火");
Equal(damage.Visible,"불");
Equal(weekday.Visible,"화");
TranslationState.IsEnabled=false;
UiPatch.RefreshActiveTexts();
Equal(damage.Visible,"火");
Equal(weekday.Visible,"火");
UiPatch.Clear();
Console.WriteLine("PASS: late publication, TMP buffer, wrapped skill, native settings, legacy Text, 12 language switches, recycled KO and Unicode");

{
// Drive the actual TextConfig and UI patches with the published field, not a
// reconstructed UI dictionary. Japanese backing buffers must survive toggles.
var master = JsonSerializer.Deserialize<Dictionary<string,Dictionary<string,Dictionary<string,string>>>>(
    File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(args[0])!, "master.json")))!;
{
    var cell = new TMPro.TMP_Text();
    TranslationState.IsEnabled = true;
    Plugin.Trans.Mapper = new MasterDataTranslator(master, ["*"]);
    UiPatch.Publish(dictionary);
    foreach (var stat in new[]{"体力","攻撃","精神","防御","器用","敏捷","幸運"})
    {
        string jp = stat + "アップ";
        string effect = master["mSkillEffectVisualConfigs"]["ml_name[]"][jp];
        string passive = master["mPassiveSkills"]["ml_name[]"][jp];
        cell.Parent = new Gc.Battle.Object.BattleSkillEffectText();
        cell.Set(jp);
        Equal(cell.Visible, effect);
        cell.Set("<sprite=1> " + jp);
        Equal(cell.Visible, "<sprite=1> " + effect);
        TranslationState.IsEnabled=false;
        UiPatch.RefreshActiveTexts();
        Equal(cell.Visible,"<sprite=1> " + jp);
        TranslationState.IsEnabled=true;
        cell.Parent = new Gc.LayerPassiveSkillCellView { _skillNameText = cell };
        cell.Set(jp);
        Equal(cell.Visible, passive);
        cell.Parent = null;
        cell.Set(jp);
        Equal(cell.Visible, jp);
    }
    string style(string value) => "\u200b<material=GameFont_OutLineGachaSkillStrong><gradient=Gradient-Strong-Vertical><size=120%>" + value + "</size></gradient></material>";
    string power = style("192.8%"), debuff = style("40%");
    foreach (var (source, expected) in new (string,string)[]{
        ("藝晶石 ×500","예정석 ×500"),
        ("★5×1体確定10連ガチャチケット ×1","★5×1명 확정 10연속 가챠 티켓 ×1"),
        ("ガチャ[アテネス藝術祭ガチャ ～ルノワール～]報酬","가챠 [아테네스 예술제 가챠 ～르누아르～] 보상"),
        ("[虚飾を乗り越える純真な想いログインボーナス]報酬","[허식을 뛰어넘는 순수한 마음 로그인 보너스] 보상"),
        ("[スキッピオ祭ログインボーナス]報酬","[스키피오 축제 로그인 보너스] 보상"),
        ("フェルメールの命鏡・大 ×1","페르메르의 명경・대 ×1"),
        ("フェルメール生誕祭プレゼント","페르메르 탄생제 선물"),
        ("[奇跡の出会いは聖なる日にログインボーナス]報酬","[기적의 만남은 성스러운 날에 로그인 보너스] 보상"),
        ("2026年12月20日 12:59:59　まで","2026년 12월 20일 12:59:59까지"),
        ("<cspace=-0.3em>ミッション</cspace>","미션"),
        ("未登録 ×500","未登録 ×500"),
        ($"範囲内の敵に威力{power}の特殊ダメージ（炎エレメント）/命中対象に精神{debuff}減少＜3ターン＞",
         $"범위 내 적에게 위력 {power}의 특수 피해（불엘리먼트）/명중 대상에게 정신{debuff} 감소＜3턴＞")
    }) {
        cell.Set(source);
        Equal(cell.Visible,expected);
        TranslationState.IsEnabled=false;
        UiPatch.RefreshActiveTexts();
        Equal(cell.Visible,source);
        TranslationState.IsEnabled=true;
        UiPatch.RefreshActiveTexts();
        Equal(cell.Visible,expected);
    }
    UiPatch.Clear();
    Plugin.Trans.Mapper = null;
    Console.WriteLine("PASS: compound rewards, calendar, Korean spacing, styled skill and pooled F2 round trips");
}
var fields = master["mTextConfig"]["ml_value[]"];
var scope = new MasterDataTranslator(master, ["mTextConfig"]);
TextConfigPatch.Initialize();
var text = new TMPro.TMP_Text();
TranslationState.IsEnabled = true;
TextConfigPatch.Observe("あと{0}回", "Fixture");
text.Set("あと3回");
Equal(text.Visible, "あと3回");
Plugin.Trans.Mapper = scope;
UiPatch.Publish(new());
UiPatch.RefreshActiveTexts();
Equal(text.Visible, "남은 횟수 3회");
foreach (string point in new[] { "Ap", "Bp" })
{
    var kind = point.ToUpperInvariant();
    var template = "「{0}」{1:#,0}個につき、" + kind + "を{2:#,0}回復できます。";
    var item = kind + "回復薬（小）";
    var jp = string.Format(template, item, 1, 30);
    var raw = string.Format(fields[template], item, 1, 30);
    var ko = string.Format(fields[template], kind + " 회복약（소）", 1, 30);
    Plugin.Trans.Mapper = scope;
    TextConfigPatch.Observe(template, "Recovery_" + point + "_ItemCount_MessageFormat");
    text.Set(jp);
    Equal(text.Visible, raw);
    Plugin.Trans.Mapper = new MasterDataTranslator(master, ["mTextConfig","mItems"]);
    UiPatch.Publish(new());
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, ko);
    Equal(UiPatch.ReadBuffer(text), jp);
    TranslationState.IsEnabled = false;
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, jp);
    TranslationState.IsEnabled = true;
    TextConfigPatch.Observe(template, "Unknown");
    text.Set(jp);
    Equal(text.Visible, raw);
}
Plugin.Trans.Mapper = scope;
// An inlined popup can assign every label without calling Setup or OnCreated.
var detail = new Gc.NovelKeyWordDetailParts();
detail.titleText = new() { Parent=detail };
detail.titleRubyText = new() { Parent=new Component { Parent=detail } };
var sibling = new TMPro.TMP_Text { Parent=detail };
UiPatch.Publish(new() { ["アテネス"]=master["mNovelKeyWords"]["ml_keyword[]"]["アテネス"] });
detail.titleText.SetText("アテネス");
detail.titleRubyText.SetText("あてねす");
sibling.Set("あてねす");
foreach (bool enabled in new[] {true,false,true,false,true})
{
    TranslationState.IsEnabled = enabled;
    UiPatch.RefreshActiveTexts();
    Equal(detail.titleText.Visible, enabled ? "아테네스" : "アテネス");
    Equal(detail.titleRubyText.Visible ?? "", enabled ? "" : "あてねす");
    Equal(UiPatch.ReadBuffer(detail.titleRubyText), "あてねす");
    Equal(sibling.Visible, "あてねす");
}
detail.titleText.Set("未訳");
detail.titleRubyText.Set("みやく");
Equal(detail.titleRubyText.Visible,"みやく");
UiPatch.Publish(new());
Console.WriteLine("PASS glossary title, reading, F2, shared source, recycled untranslated detail");
var examples=new (string template,object[] args)[]{
 ("あと{0}回",[3]),("あと{0}/{1}回",[1,3]),("本日あと{0}回",[2]),("1日{0}回限定",[1]),
 ("出撃済み {0}人",[2]),("装具を選択してください（装備数：{0}/{1}）",[1,3]),
 ("{0}日{1}",[2,""]),("{1}{0}時間",[3,""]),("{0}{1}時間{2}分",["",2,35]),
 ("{0:yyyy/MM/dd HH:mm} まで",[new DateTime(2026,12,20,12,59,0)]),
 ("開催期間：{0}年{1}月{2}日 {3:00}:{4:00}まで",[2026,12,20,12,59]),
 ("「{0}」{1:#,0}個につき、APを{2:#,0}回復できます。",["A",1,50]),
 ("★{0}以上メンバー{1}人確定",[4,1]),("★{0}以上装備{1}枠確定",[4,1]),
 ("<color=#{0}>本日最終日</color>",["FB293D"])
};
foreach (var (template, values) in examples)
{
    var culture = System.Globalization.CultureInfo.InvariantCulture;
    TextConfigPatch.Observe(template, "Fixture");
    var jp = string.Format(culture, template, values);
    var ko = string.Format(culture, fields[template], values);
    TranslationState.IsEnabled = false;
    text.Set(jp);
    Equal(text.Visible, jp);
    TranslationState.IsEnabled = true;
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, ko);
    Equal(UiPatch.ReadBuffer(text), jp);
    TranslationState.IsEnabled = false;
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, jp);
}
TranslationState.IsEnabled = true;
const string key = "あと{0}回";
TextConfigPatch.Observe(key, "Fixture");
text.SetText("あと4回");
Equal(text.Visible, "남은 횟수 4회");
var unrelated = new TMPro.TMP_Text();
unrelated.Set("あと4回");
Equal(unrelated.Visible, "あと4回");
text.Set("再使用");
text.Set("あと4回");
Equal(text.Visible, "あと4回");
TextConfigPatch.Observe(key, "Fixture");
Time.frameCount++;
text.Set("あと4回");
Equal(text.Visible, "あと4回");
TextConfigPatch.Observe(key, "Fixture");
var protectedText = new TMPro.TMP_Text { Parent = new EventMessageWindow() };
protectedText.Set("あと4回");
Equal(protectedText.Visible, "あと4回");
TextConfigPatch.Observe(key, "Fixture");
string line = "あと7回";
UiPatch.SetLegacyTextPrefix(legacy, ref line);
Equal(line,"남은 횟수 7회");
TranslationState.IsEnabled = false;
UiPatch.RefreshActiveTexts();
Equal(legacy.text,"あと7回");
TranslationState.IsEnabled = true;
Plugin.Trans.Mapper = new MasterDataTranslator(master, []);
UiPatch.Publish(new());
UiPatch.RefreshActiveTexts();
Equal(legacy.text,"あと7回");
Plugin.Trans.Mapper = scope;
UiPatch.Publish(new());
UiPatch.RefreshActiveTexts();
Equal(legacy.text,"남은 횟수 7회");
if (TextConfigForm.Bind("残{0}/{1}個","残1/2/3個") != null ||
    TextConfigForm.Bind("残{0}と{0}個","残1と2個") != null ||
    TextConfigForm.Bind("残{0}{1}個","残123個")!.TryRender("{1}개 {0}",out _))
    throw new Exception("Ambiguous or inconsistent argument assignment");
foreach (string bad in new[]{"{", "}", "{0", "{:X}", "{0:}", "{0,}", "{0,-}", "{0:X\n}", "{{0}}", "{0}}", "{0:{1}}", new string('{', 1019)})
    if (TextConfigForm.Bind("残" + bad, "残7") != null) throw new Exception("Invalid format accepted");
var padded = TextConfigForm.Bind("残{0,-4:N0}個", "残7   個");
if (padded == null || !padded.TryRender("남은 수량 {0,-4:N0}개", out var countText) ||
    countText != "남은 수량 7   개" || padded.TryRender("{0,-4:N0}개}",out _))
    throw new Exception("Native padding lost or malformed target accepted");
if (TextConfigForm.Bind("残{0}/{0}/{1}個", "残1/1/2個")!.TryRender("{0}/{1}/{1}개", out _))
    throw new Exception("Duplicate token count changed");
var swapped = TextConfigForm.Bind("残{0}と{1}個","残3と4個")!;
if (!swapped.TryRender("{1}개 {0}",out var pair) || pair!="4개 3") throw new Exception("Argument order");
int tested = 0, passed = 0;
foreach (var (jp,ko) in fields.Where(kv=>System.Text.RegularExpressions.Regex.IsMatch(kv.Key,@"\{\d")))
{
    object[] values = Enumerable.Range(1,12).Cast<object>().ToArray();
    string source = string.Format(System.Globalization.CultureInfo.InvariantCulture,jp,values);
    string expected = string.Format(System.Globalization.CultureInfo.InvariantCulture,ko,values);
    TextConfigPatch.Observe(jp, "Fixture");
    text.Set(source);
    Equal(UiPatch.ReadBuffer(text),source);
    tested++;
    if (text.Visible == expected) passed++;
    else Console.WriteLine("Unbound template: " + jp);
}
if (passed != tested || tested == 0) throw new Exception($"TextConfig coverage {passed}/{tested}");
Console.WriteLine($"PASS {examples.Length} dynamic labels, F2, late publication, scope, pooling and legacy. Synthetic projections {passed}/{tested}.");
TextConfigPatch.Clear();
UiPatch.Clear();

}
namespace Gc.Battle.Object { public class BattleSkillEffectText:Component { } }
namespace Gc.Master { public static class TextConfigCache { public static string GetValue(string key) => key; } }
namespace UnityEngine { public static class Time { public static int frameCount; } }

namespace GCCanvas
{
    public static class MyPluginInfo { public const string Build = "rc", PLUGIN_VERSION = "test"; }
    public static class Plugin { public static Adapter Trans = new(), Log = new(); }
    public class Adapter
    {
        public Dictionary<string,string> Names = new();
        public void LogInfo(string msg) { }
        public void LogWarning(string msg) => throw new Exception(msg);
        public bool TryForwardLookupMaster(string s,out string text) { text=null;return Mapper != null && Mapper.TryForwardLookup(s,out text); }
        public MasterDataTranslator Mapper;
        public bool TryField(string t,string f,string s,out string text) {
            if (Mapper != null && t!="slim_mLoadingTips") return Mapper.TryField(t,f,s,out text);
            text=t=="slim_mLoadingTips" && s=="同文" ? f : null;return text!=null; }
    }
}
namespace GCCanvas.Services { public static class TranslationState { public static bool IsEnabled=true; } }
namespace Gc
{
    public class NovelKeyWordDetailParts:Component { public TMPro.TMP_Text titleText, titleRubyText; }
    public class ElementTypeView:Component { public TMPro.TMP_Text _text; }
    public class RewardEquipmentParameterView:Component { public TMPro.TMP_Text _reduceType; }
    public class CheckBoxFilterGroup:Component { }
    public class ToggleFilterGroup:Component { }
    public class LoadingTipsPageParts:Component { public TMPro.TMP_Text title,desc; } public class LayerPassiveSkillCellView:Component { public TMPro.TMP_Text _skillNameText; }
    public class EventMessageParentFrame:Component { public TMPro.TMP_Text MessageName; }
}
namespace Gc.EventRaid { public class EventRaidLiveMessageLog:Component { } }
namespace TMPro
{
    public class TMP_Text : Component
    {
        public enum TextInputSources { TextString, TextInputBox }
        public TextInputSources m_inputSource;
        public bool havePropertiesChanged;
        public (int m_Index,uint[] m_Array) m_TextBackingArray;
        public string text => UiPatch.ReadBuffer(this);
        public string Visible;
        public void PopulateTextBackingArray(string source)
        {
            var cps=source.EnumerateRunes().Select(cp=>(uint)cp.Value).ToArray();
            m_TextBackingArray=(cps.Length,cps);
        }
        public void SetText(string value) { TextConfigPatch.SetText(this,value); PopulateTextBackingArray(value); ParseInputText(); }
        public void Set(string value) { TextConfigPatch.Assign(this,value); PopulateTextBackingArray(value); ParseInputText(); }
        public void GetPreferredValues(string s) { }
        public void ParseInputText() => PopulateTextProcessingArray();
        public void PopulateTextProcessingArray()
        {
            UiPatch.PopulatePrefix(this,out var source);
            Visible=UiPatch.ReadBuffer(this);
            UiPatch.PopulateFinalizer(this,source,null);
        }
        public void SetVerticesDirty() { }
        public void SetLayoutDirty() { }
    }
}
namespace HarmonyLib
{
    public enum MethodType { Setter }
    public class HarmonyPatch:Attribute { public HarmonyPatch(params object[] data) { } }
    public class HarmonyPostfix:Attribute { }
    public class HarmonyPrefix:Attribute { }
    public class HarmonyFinalizer:Attribute { }
}
namespace UnityEngine.UI { public class Text:Component { public string text; } }

namespace UnityEngine
{
    // CPU scene-tree adapter. The production policy above is compiled unchanged;
    // Native smoke checks the game's actual component ancestry separately.
    public class Transform { public string name = ""; public Transform parent; }
    public class Component
    {
        public int GetInstanceID()=>GetHashCode();
        public Transform transform = new();
        public Component Parent;
        public T GetComponentInParent<T>(bool includeInactive) where T:Component
        { for(Component current=this;current!=null;current=current.Parent)if(current is T found)return found;return null; }
    }
}
namespace TMPro { public class TMP_InputField:Component{} }
namespace UnityEngine.UI { public class InputField:Component{} }
namespace DMM.OLG.Unity.Extensions.Novel
{
    public class EventText:Component{}
    public class EventMessageWindow:Component{}
    public class EventSelectObj:Component{}
}
