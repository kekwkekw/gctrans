using GCCanvas;
using GCCanvas.Services;
using GCCanvas.Patches;
using DMM.OLG.Unity.Extensions.Novel;
using System.Text.Json;

TranslationPatch.SetupTranslation("Novel", "1");
var win = new EventMessageWindow();
var text = new EventText { Parent=win };
string message="原文二";
TranslationPatch.SetMessageText(text, ref message);
if(message!="같은 번역")throw new Exception("Story was not translated");
win.eventText=text;
win.messageCache="原文二";
string shadow=message;
TranslationPatch.SetMessageText(text,ref shadow);
string choice="別の本文";
TranslationPatch.SetMessageText(new EventText{Parent=win},ref choice);
// Backlog must preserve exact source even when two JP lines have the same KO value.
var log = new LogText { Pointer=new IntPtr(1), MessageText=message, RawText=message };
var controller = new AdvLogController { currentlog=log, logtext=new(){log} };
AdvLogController.Instance=controller;
TranslationPatch.BeforeLogCommit(controller);
controller.IsVisibleLog=true;
var popup=new Gc.Adv.MessageLogPopup();
var uncommitted=new LogText {Pointer=new IntPtr(2),MessageText="別の本文",RawText="別の本文"};
popup._data=new(){new(){LogText=log}};
var currentCell=new Gc.Adv.MessageLogScrollViewCell{_cellData=new(){LogText=uncommitted,IsSelected=true}};
popup.Cells=new[]{new Gc.Adv.MessageLogScrollViewCell{_cellData=popup._data[0]},currentCell};
UnityEngine.Object.Popup=popup;
var inactive=new EventMessageWindow {isActiveAndEnabled=false};
string other="別の本文";
TranslationPatch.SetMessageText(new EventText{Parent=inactive},ref other);
TranslationState.IsEnabled=false;
TranslationPatch.RefreshActiveNovel(false);
if(popup.Cells[0].Rendered!="原文二"||popup._scroll.Position!=23f)throw new Exception("Open backlog snapshot/position not refreshed");
if(popup._data.Count!=1||!currentCell._cellData.IsSelected||currentCell._cellData.LogText!=uncommitted||currentCell.Rendered!="別の本文")throw new Exception("Current native-only backlog line/selection lost");
if(win.Rendered!="原文二"||log.MessageText!="原文二"||log.RawText!="原文二")throw new Exception("F2 lost exact story/backlog source");
TranslationState.IsEnabled=true;
TranslationPatch.RefreshActiveNovel(true);
if(win.Rendered!="같은 번역"||log.MessageText!="같은 번역")throw new Exception("Story/backlog reenable failed");
if(currentCell.Rendered!="다른 본문")throw new Exception("Current uncommitted backlog line not translated");
// A non-story EventText must not replace the captured active story.
string unrelated="別の本文";
TranslationPatch.SetMessageText(new EventText(), ref unrelated);
TranslationPatch.RefreshActiveNovel(false);
if(win.Rendered!="原文二")throw new Exception("Non-story parser contaminated current story");
// Translation and styling failures must not suppress the native parser's input.
Plugin.Trans.Fail=true;
string fallback="読み続ける";
TranslationPatch.SetMessageText(text,ref fallback);
if(fallback!="読み続ける")throw new Exception("Lookup error destroyed story text");
Plugin.Trans.Fail=false;
TextStylePatch.Fail=true;
fallback="未翻訳の本文";
TranslationPatch.SetMessageText(text,ref fallback);
if(fallback!="未翻訳の本文")throw new Exception("Style error destroyed story text");
TextStylePatch.Fail=false;
// Newly downloaded translation is picked up on the next language refresh.
Plugin.Trans.Dict["未翻訳の本文"]="나중에 받은 번역";
TranslationPatch.RefreshActiveNovel(true);
if(win.Rendered!="나중에 받은 번역")throw new Exception("Late dictionary was ignored");
// No trampoline may be installed for the problematic Nullable<int> SetText signature.
foreach(var method in typeof(TranslationPatch).GetMethods())
 foreach(HarmonyLib.HarmonyPatch patch in method.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch),false))
  if(patch.Type==typeof(EventMessageWindow)&&patch.Name=="SetText")throw new Exception("Unsafe SetText hook returned");
var speaker=new EventMessage();
string speakerText="遅延人物";
TranslationPatch.SetMessageName(speaker,ref speakerText);
Plugin.Trans.Names["遅延人物"]="새 인물";
TranslationPatch.RefreshActiveNovel(true);
if(speaker.MessageName.text!="새 인물")throw new Exception("Late speaker missed");
speakerText="";
TranslationPatch.SetMessageName(speaker,ref speakerText);
speaker.MessageName.text="";
TranslationPatch.RefreshActiveNovel(false);
if(speaker.MessageName.text!="")throw new Exception("Empty speaker resurrected");
var late=new LogText {Pointer=new IntPtr(12),MessageText="遅延本文"};
controller.currentlog=late;
controller.logtext.Add(late);
TranslationPatch.BeforeLogCommit(controller);
Plugin.Trans.Dict["遅延本文"]="새 본문";
TranslationPatch.RefreshActiveNovel(true);
if(late.MessageText!="새 본문")throw new Exception("Backlog did not use current dictionary");
TranslationPatch.Clear();
win.Rendered="unchanged";
TranslationPatch.RefreshActiveNovel(false);
if(win.Rendered!="unchanged")throw new Exception("Cleared scene was refreshed");

// 1.0.9 IL2CPP fresh-wrapper regression for TranslationPatch (Bodies/Speakers/Titles keyed by InstanceID):
{
    var w1 = new EventMessageWindow();
    var w2 = w1.CloneWrapper(); // distinct CLR wrapper, identical Unity InstanceID!
    var s1 = new EventMessage { Message = w1 };
    var s2 = s1.CloneWrapper();
    s2.Message = w2;
    var et = new EventText { Parent = w1 };
    w1.eventText = et; w2.eventText = et;
    BaseEventControl._Instance_k__BackingField = new BaseEventControl { basicObject = new BasicObject { eventMessage = s2 } };
    TranslationState.IsEnabled = true;
    Plugin.Trans.Dict["本文A"] = "본문 A";
    Plugin.Trans.Names["キャラA"] = "캐릭터 A";
    string spName = "キャラA";
    TranslationPatch.SetMessageName(s1, ref spName);
    s1.MessageName.text = spName;
    string bodyMsg = "本文A";
    TranslationPatch.SetMessageText(et, ref bodyMsg);
    if (bodyMsg != "본문 A") throw new Exception("Fresh-wrapper body did not translate");
    // Backlog commit reads CurrentWindow()/CurrentSpeaker() returning fresh wrappers w2/s2!
    var lg = new LogText { Pointer = new IntPtr(99), CharacterName = "캐릭터 A", MessageText = "본문 A", RawText = "본문 A" };
    controller.currentlog = lg;
    controller.logtext = new List<LogText> { lg };
    TranslationPatch.BeforeLogCommit(controller);
    // Clear speaker via fresh wrapper s2, then toggle F2 OFF:
    string cleared = "";
    TranslationPatch.SetMessageName(s2, ref cleared);
    s1.MessageName.text = "";
    TranslationPatch.RefreshActiveNovel(false);
    if (lg.MessageText != "本文A") throw new Exception("1.0.9 IL2CPP fresh wrapper leaked KO backlog on F2 OFF: " + lg.MessageText);
    if (s1.MessageName.text != "") throw new Exception("1.0.9 IL2CPP fresh wrapper resurrected cleared speaker: " + s1.MessageName.text);
    TranslationPatch.Clear();
    BaseEventControl._Instance_k__BackingField = null;
}
using var review = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "battle-review.json")));
int checkedRows = 0;
foreach (int id in new[] { 11, 21, 22, 31, 41, 42, 43, 44, 45, 46 })
{
    TranslationPatch.SetupTranslation("btl_10011109", id.ToString());
    if (Plugin.Trans.CurrentNovelId != id) throw new Exception($"Wrong battle script ID {id}");
    var path = Path.Combine(AppContext.BaseDirectory, "novels", $"{id}.json");
    Plugin.Trans.Dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(path))!;
    var rows = review.RootElement.GetProperty("rows").EnumerateArray()
        .Where(row => row.GetProperty("source_id").GetString() == id.ToString()).ToArray();
    if (rows.Length == 0 || rows.Length != Plugin.Trans.Dict.Count) throw new Exception($"Battle row count {id}");
    foreach (var row in rows)
    {
        string line = row.GetProperty("jp").GetString();
        TranslationPatch.SetMessageText(text, ref line);
        if (line != row.GetProperty("ko").GetString() || Plugin.Trans.LookupId != id)
            throw new Exception($"Battle translation mismatch {row.GetProperty("row_id")}");
        checkedRows++;
    }
}
if (checkedRows != 19) throw new Exception("Battle review incomplete");
Console.WriteLine("PASS btl_10011109 short IDs, 10 files, 19 reviewed lines");
Console.WriteLine("PASS: production novel hooks; exact collision-safe source/backlog, F2 round trip, non-story isolation, lookup/style fail-open, late translation, unsafe-hook absence and cleanup. Native ABI/layout NOT tested.");

namespace HarmonyLib {
 [AttributeUsage(AttributeTargets.Class|AttributeTargets.Method,AllowMultiple=true)]
 public sealed class HarmonyPatch:Attribute { public Type Type;public string Name;public HarmonyPatch(){} public HarmonyPatch(Type t,string n){Type=t;Name=n;} }
 public sealed class HarmonyPrefix:Attribute{} public sealed class HarmonyPostfix:Attribute{}
}
namespace TMPro { public class TMP_Text { public string text; } }
namespace Il2CppSystem { public struct Nullable<T> where T:struct {} }
namespace DMM.OLG.Unity.Extensions.Novel {
 public class EventMessageWindow { private static int _next; private readonly int _id; public EventMessageWindow(){_id=System.Threading.Interlocked.Increment(ref _next);} private EventMessageWindow(int id){_id=id;} public int GetInstanceID()=>_id; public EventMessageWindow CloneWrapper()=>new(_id){eventText=eventText,messageCache=messageCache,activeInHierarchy=activeInHierarchy,isActiveAndEnabled=isActiveAndEnabled,Rendered=Rendered}; public EventText eventText; public string messageCache; public EventMessageWindow gameObject=>this; public bool activeInHierarchy=true; public bool isActiveAndEnabled=true; public string Rendered; public void SetText(string t,Il2CppSystem.Nullable<int> size){if(messageCache==t)return; messageCache=t;Rendered=t;}public void Skip(){} }
 public class EventText { public EventMessageWindow Parent; public T GetComponentInParent<T>(bool inactive) where T:class=>Parent as T; }
 public class EventMessage { private static int _next; private readonly int _id; public EventMessage(){_id=System.Threading.Interlocked.Increment(ref _next);} private EventMessage(int id){_id=id;} public int GetInstanceID()=>_id; public EventMessage CloneWrapper()=>new(_id){MessageName=MessageName,Message=Message}; public TMPro.TMP_Text MessageName=new(); public EventMessageWindow Message;}
 public class EventTitle { private static int _next; private readonly int _id; public EventTitle(){_id=System.Threading.Interlocked.Increment(ref _next);} private EventTitle(int id){_id=id;} public int GetInstanceID()=>_id; public TMPro.TMP_Text _TitleMain=new();public bool isActiveAndEnabled=true;}
 public class ScriptObjectManager{}
 public class LogText { public IntPtr Pointer;public string CharacterName,MessageText,RawText; }
 public class AdvLogController { public static AdvLogController Instance;public bool IsVisibleLog;public LogText currentlog;public List<LogText> logtext;
 public List<string> CreateCellData()=>logtext.Select(x=>x.MessageText).ToList();public void Commit(){}public void OpenLogPopup(){}public void ReleaseLog(){} }
 public class BaseEventControl {public static BaseEventControl _Instance_k__BackingField;public BasicObject basicObject;}
 public class BasicObject {public EventMessage eventMessage;}
}
namespace GCCanvas {
 public static class Plugin {public static Translator Trans=new();public static Logger Log=new();}
 public class Logger {public void LogInfo(string s){}public void LogWarning(string s){} }
 public class Translator {
  public int CurrentNovelId, LookupId;public bool Fail;
  public Dictionary<string,string> Dict=new(){["原文一"]="같은 번역",["原文二"]="같은 번역",["別の本文"]="다른 본문"};
  public Dictionary<string,string> Names=new();
  public void PrepareNovel(int id)=>CurrentNovelId=id;
  public bool TryGetNovelTranslation(int id,out Dictionary<string,string> dict){LookupId=id;if(Fail)throw new Exception("simulated lookup failure");dict=Dict;return true;}
  public bool TryReverseLookupName(string s,out string jp){jp=null;return false;}
 }
}
namespace GCCanvas.Services {public static class TranslationState {public static bool IsEnabled=true;} }
namespace GCCanvas.Patches {
 public static class UiPatch {public static bool TryTranslate(string s,out string ko){ko=null;return false;}}
 public static class TextStylePatch {public static bool Fail;public static void Clear(){}public static void PrepareText(EventText t){if(Fail)throw new Exception("simulated style failure");}}
 public static class ChoicePatch {public static void Clear(){}public static void Refresh(bool ko){} }
}

namespace UnityEngine {public class Object {public static Gc.Adv.MessageLogPopup Popup;public static T[] FindObjectsOfType<T>() where T:class=>Popup is T t ? new[]{t} : Array.Empty<T>();} }
namespace Gc.Adv {
 public class MessageScrollViewCellData {public LogText LogText;public bool IsSelected;}
 public class MessageLogPopup {public bool isActiveAndEnabled=true;public Scroll _scroll=new();public List<MessageScrollViewCellData> _data;public MessageLogScrollViewCell[] Cells;public T[] GetComponentsInChildren<T>(bool all) where T:class=>Cells.Cast<T>().ToArray();}
 public class MessageLogScrollViewCell {public MessageScrollViewCellData _cellData;public string Rendered;public void Setup(MessageScrollViewCellData data){_cellData=data;Rendered=data.LogText.MessageText;}}
 public class Scroll {public float Position=23f;public string Rendered;public float GetPosition()=>Position;public void SetPosition(float p)=>Position=p;public void Reload(List<MessageScrollViewCellData> data){Rendered=data[0].LogText.MessageText;Position=0;}}
}
