using GCCanvas.Patches;
using DMM.OLG.Unity.Extensions.Novel;
var choices=new EventSelect();int invoked=0;
choices.AddSelectMessage("選ぶ",()=>invoked++);
choices.AddSelectMessage("他",()=>invoked+=10);
choices._selectList[1].SetSelect(true);
if(choices._selectList[0].Rendered!="선택"||choices._selectList[0]._text!="選ぶ")throw new Exception("Display changed branch identity");
GCCanvas.Services.TranslationState.IsEnabled=false;ChoicePatch.Refresh(false);
if(choices._selectList[0].Rendered!="選ぶ"||!choices._selectList[1].IsSelect)throw new Exception("JP refresh/selection failed");
GCCanvas.Services.TranslationState.IsEnabled=true;ChoicePatch.Refresh(true);
if(choices._selectList[0].Rendered!="선택"||choices._selectList[0]._text!="選ぶ")throw new Exception("Repeated toggle changed identity");
choices._selectList[1].Click();if(invoked!=10)throw new Exception("Branch callback changed");
choices.Release();choices.AddSelectMessage("未翻訳",()=>{});ChoicePatch.Refresh(false);
if(choices._selectList.Count!=1||choices._selectList[0].Rendered!="未翻訳")throw new Exception("Recycled choice retained previous label");
ChoicePatch.Clear();ChoicePatch.Refresh(true);
if(choices._selectList[0].Rendered!="未翻訳")throw new Exception("Cleared scene refreshed");
foreach(var method in typeof(ChoicePatch).GetMethods())
 foreach(HarmonyLib.HarmonyPatch patch in method.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch),false))
  if(patch.Type==typeof(EventSelectObj))throw new Exception("Shared setter hook returned");
Console.WriteLine("PASS: production choice builder; callback identity/action, KO/JP refresh, selected row, recycled labels, scene cleanup, no shared setter hook; native glyph layout pending.");
namespace HarmonyLib {
 [AttributeUsage(AttributeTargets.Class|AttributeTargets.Method,AllowMultiple=true)]
 public sealed class HarmonyPatch:Attribute {public Type Type;public HarmonyPatch(){} public HarmonyPatch(Type t,string n){Type=t;}public HarmonyPatch(Type t,string n,Type[] a){Type=t;} }
 public sealed class HarmonyPrefix:Attribute{}public sealed class HarmonyPostfix:Attribute{}
}
namespace UnityEngine.Events {public delegate void UnityAction();}
namespace DMM.OLG.Unity.Extensions.Novel {
 public sealed class EventSelectObj {
  public string _text,Rendered;public bool IsSelect;public UnityEngine.Events.UnityAction Action;
  public void SetSelect(bool selected)=>IsSelect=selected;public void Click()=>Action();
 }
 public sealed class EventSelect {
  public List<EventSelectObj> _selectList=new();public bool isActiveAndEnabled=true;public int GetInstanceID()=>1;
  public void AddSelectMessage(string text,UnityEngine.Events.UnityAction action) {
   ChoicePatch.BeforeAdd(this,ref text,action,out var state);
   _selectList.Add(new(){_text=text,Rendered=text,Action=action});ChoicePatch.AfterAdd(this,state);
  }
  public void Release(){_selectList.Clear();ChoicePatch.AfterRelease(this);}public void Open(){}
 }
}
namespace GCCanvas {
 public static class Plugin {public static Translator Trans=new();public static Logger Log=new();}
 public class Logger {public void LogWarning(string s){} }
 public sealed class Translator {
  public int CurrentNovelId=>1;public bool TryGetNovelTranslation(int id,out Dictionary<string,string> value){value=new(){["選ぶ"]="선택",["他"]="다른 선택"};return true;}
 }
}
namespace GCCanvas.Services {public static class TranslationState {public static bool IsEnabled=true;} }
namespace GCCanvas.Patches {public static class UiPatch {public static bool TryTranslate(string text,out string translated){translated=null;return false;}} }
