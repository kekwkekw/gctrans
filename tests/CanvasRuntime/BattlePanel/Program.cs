using UnityEngine;
using TMPro;
using GCCanvas.Patches;
using System.Reflection;
var flags=BindingFlags.NonPublic|BindingFlags.Static;
var setup=typeof(BattlePanel).GetMethod("Setup",flags);
void Try(string description,bool early,bool displayAfter,string later,bool activate=true) {
 BattlePanel.Clear();
 Time.frameCount=0;
 var label=new TMP_Text();
 var info=new RectTransform();
 var w=new RectTransform{name="SkillInfoWindow"};
 w.children["SkillInfo"]=info;
 info.children["SkillDescription/Viewport/Content/TextContent"]=label.transform;
 var skill=new Gc.Battle.UI.SkillInfo{window=w};skill._detailText._text=label;
 setup.Invoke(null,new object[]{skill});
 if(early) BattlePanel.Display(label,"same");
 int a=GameObject.lookups;
 for (int i=1;i<=60;i++){
  Time.frameCount=i;
  if(i==4 && activate){label.isActiveAndEnabled=true;if(displayAfter)BattlePanel.Display(label,later);}
  BattlePanel.Tick();
 }
 // A new input starts a fresh 12-probe budget after one probe of the old layout.
 int probes=GameObject.lookups-a;
 int expected=displayAfter && (!early || later!="same") ? 13 : 12;
 if (label.forced!=(activate?1:0) || probes!=expected) throw new Exception(description);
 if (activate) {
  Screen.width+=10; Time.frameCount=63; BattlePanel.Tick();
  if(label.forced!=1) throw new Exception("resize reset scroll");
  info.gameObject.activeInHierarchy=false; Time.frameCount=66; BattlePanel.Tick();
  info.gameObject.activeInHierarchy=true; Time.frameCount=69; BattlePanel.Tick();
  GCCanvas.Services.TranslationState.IsEnabled=false; Time.frameCount=72; BattlePanel.Tick();
  GCCanvas.Services.TranslationState.IsEnabled=true; Time.frameCount=75; BattlePanel.Tick();
  if(label.forced!=3) throw new Exception("reopen and toggle");
 }
 Console.WriteLine($"{description} flows={label.forced} initialProbes={probes}");
}
Try("inactive",false,false,"",false);
Try("late first Display",false,true,"same");
Try("same previously displayed",true,true,"same");
Try("changed previously displayed",true,true,"other");
Try("no subsequent Display",false,false,"");
BattlePanel.Clear();
setup.Invoke(null,new object[]{new Gc.Battle.UI.SkillInfo()});
Console.WriteLine("PASS delayed activation, bounded search, resize, reopen, toggle and absent window");
namespace HarmonyLib{class HarmonyPatch:Attribute{public HarmonyPatch(){}public HarmonyPatch(Type typ,string member){}} class HarmonyPostfix:Attribute{}}
namespace GCCanvas.Services{class Logger{public static void Warn(string s)=>throw new Exception(s);} class TranslationState{public static bool IsEnabled=true;}}
namespace Gc.Battle.UI{class Detail{public TMP_Text _text;} class SkillInfo{public Detail _detailText=new(); public RectTransform window; public T GetComponent<T>()where T:class=>window as T;public void Setup(){}}}
namespace UnityEngine{
 class Object{public static T[] FindObjectsOfType<T>()=>Array.Empty<T>();}
 class GameObject{public static int lookups;public bool activeInHierarchy=true,activeSelf=true;public static GameObject Find(string n){lookups++;return null;} public RectTransform transform;}
 record struct Vector2(float x,float y);
 record struct Vector3(float x,float y,float z);
 record struct Rect(float width,Vector2 center);
 class RectTransform{
  public enum Axis{Horizontal}
  public Dictionary<string,RectTransform> children=new();
  public Vector2 anchoredPosition,sizeDelta;public Vector3 localScale,lossyScale;
  public GameObject gameObject=new();public Rect rect; public string name;public int childCount; public RectTransform parent;
  public RectTransform GetChild(int i)=>null;
  public RectTransform Find(string s)=>children.GetValueOrDefault(s);
  public T GetComponent<T>()where T:class=>this as T;
  public T GetComponentInChildren<T>()where T:class=>null;
  public void SetSizeWithCurrentAnchors(Axis a,float b){}
  public Vector2 TransformPoint(Vector2 p)=>p;public Vector2 InverseTransformPoint(Vector2 p)=>p;
 }
 class Screen{public static int width=1920,height=1080;public static Rect safeArea;}
 class Time{public static int frameCount;}
}
namespace TMPro{
 class TMP_Text{
 public RectTransform transform=new(),rectTransform=new();public bool isActiveAndEnabled,havePropertiesChanged;public int forced;public float renderedWidth;
 public void SetVerticesDirty(){} public void ForceMeshUpdate(bool x,bool y){forced++;}
 public Info textInfo=new();}
 class Info{public int characterCount,lineCount; public CharData[] characterInfo; public Line[] lineInfo;}
 class Line{public float ascender,descender;}
 class CharData{public char character;public float xAdvance,origin;public int lineNumber;}
}
