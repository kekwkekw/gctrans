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

namespace GCCanvas
{
    public static class Plugin { public static Adapter Trans = new(), Log = new(); }
    public class Adapter
    {
        public Dictionary<string,string> Names = new();
        public void LogInfo(string msg) { }
        public void LogWarning(string msg) => throw new Exception(msg);
        public bool TryForwardLookupMaster(string s,out string text) { text=null;return false; }
        public bool TryField(string t,string f,string s,out string text) { text=t=="slim_mLoadingTips" && s=="同文" ? f : null;return text!=null; }
    }
}
namespace GCCanvas.Services { public static class TranslationState { public static bool IsEnabled=true; } }
namespace Gc
{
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
        public string Visible;
        public void PopulateTextBackingArray(string source)
        {
            var cps=source.EnumerateRunes().Select(cp=>(uint)cp.Value).ToArray();
            m_TextBackingArray=(cps.Length,cps);
        }
        public void Set(string value) { PopulateTextBackingArray(value); ParseInputText(); }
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
