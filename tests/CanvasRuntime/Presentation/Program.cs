using System.Text.Json;
using GCCanvas;
using GCCanvas.Services;
using GCCanvas.Patches;
using Gc;

static void Check(bool condition,string label)
{
    if (!condition) throw new Exception(label);
}

var map=new Dictionary<string,Dictionary<string,Dictionary<string,string>>> {
    ["mRegions"]=new() { ["ml_name|"]=new(){["東京"]="도쿄"} },
    ["mPassiveSkills"]=new() {
        ["ml_name[]"]=new() {["敏捷アップ"]="민첩 증가"},
        ["ml_description[]"]=new() {["体力[[effects_power]%]増加"]="체력[[effects_power]%] 증가"}
    },
    ["mSkillEffectVisualConfigs"]=new() { ["ml_name[]"]=new(){["敏捷アップ"]="민첩 상승"} },
    ["mTextConfig"]=new() { ["ml_value[]"]=new() {
        ["取得済"]="수령 완료", ["受取完了"]="수령 완료",
        ["第{0}章 {1}"]="제{0}장 {1}", ["交換{0}回"]="교환{1}회" } }
};
var all=new MasterDataTranslator(map,new[]{"*"});
Check(!all.TryForwardLookup("敏捷アップ", out _),"Ambiguous global name");
Check(all.TryField("mPassiveSkills","ml_name","敏捷アップ",out var ko)&&ko=="민첩 증가","Scoped field");
Check(all.TryField("mRegions","ml_name","東京|10|a",out ko)&&ko=="도쿄|10|a","Preserve metadata in scoped field");
Check(!all.TryField("mPassiveSkills","ml_name","敏捷アップ|10",out _),"Delimiter limited to approved fields");
Check(!all.TryField("mPassiveSkills","ml_description","敏捷アップ",out _),"Wrong field");
Check(!new MasterDataTranslator(map,Array.Empty<string>()).TryForwardLookup("取得済",out _),"Disabled tables leaked");
Check(new MasterDataTranslator(map,new[]{"mPassiveSkills"}).TryForwardLookup("敏捷アップ",out ko)&&ko=="민첩 증가","Filtered domain");
Check(all.TryForwardLookup("第2章 取得済",out ko)&&ko=="제2장 수령 완료","Format slots");
Check(!all.TryForwardLookup("交換9回",out _),"Invalid slot");
Check(all.TryForwardLookup("体力15%増加",out ko)&&ko=="체력15% 증가","Cold skill display");
Check(!all.TryForwardLookup("수령 완료",out _),"Original KO cannot be rewritten to JP");
var fullPath="translations/ko/master.json";
var json=File.ReadAllText(fullPath);
var data=JsonSerializer.Deserialize<Dictionary<string,Dictionary<string,Dictionary<string,string>>>>(json);
var before=JsonSerializer.Serialize(data);
var approved=Plugin.Trans.Source=new MasterDataTranslator(data,new[]{"*"});
int entries=0;
foreach(var (table,fields) in data)
foreach(var (raw,rows) in fields)
foreach(var (jp,value) in rows) {
    if (string.IsNullOrEmpty(value)||string.IsNullOrEmpty(jp)) continue;
    string field=raw.EndsWith("[]")?raw[..^2]:raw.TrimEnd('|');
    Check(approved.TryField(table,field,jp,out var result) && result.Replace("\r\n","\n")==value.Replace("\r\n","\n"),table+"/"+field);
    entries++;
}
var settings=new SkillDescriptionHelper.DescriptionSettings{Description="体力[[effects_power]%]増加",Level=15};
var source=SkillDescriptionHelper.ReplaceDescriptionWithParameter(settings);
SkillDescriptionPatch.AfterReplaceDescription(settings,source);
Check(settings.Description=="体力[[effects_power]%]増加" && source=="体力15%増加" && settings.Level==15,"Game input mutated");
var skill=data["mActiveSkills"]["ml_description[]"].Single(pair=>pair.Key.StartsWith("威力[[") && pair.Key.Contains("攻撃対象が少ないほどダメージ上昇") && pair.Key.Contains("バイオレット"));
var example=new SkillDescriptionHelper.DescriptionSettings{Description=skill.Key,Level=1};
SkillDescriptionPatch.AfterReplaceDescription(example, "formatted skill");
Check(example.Description==skill.Key && DisplayForms.TryGet("formatted skill",out var skillKo) && skillKo==skill.Value,"Skill with TinyHelp and turn counter");
Check(DisplayForms.TryGet(source,out var rendered) && rendered=="체력15% 증가","Skill capture");
for(int i=0;i<8300;i++) approved.TryForwardLookup(i.ToString(),out _);
Check(DisplayForms.TryGet(source,out var still)&&still==rendered,"Static lookups displaced dynamic label");
DisplayForms.Clear();
Check(approved.TryForwardLookup(source,out still) && still==rendered,"Cold skill lookup with actual dictionary");
Check(JsonSerializer.Serialize(data)==before,"Shared dictionary mutated");
Console.WriteLine($"PASS: {entries} scoped entries, table filter, templates, identity, isolated native formatter and cold display.");
namespace GCCanvas
{
    public static class Plugin { public static Lookup Trans=new(); }
    public class Lookup {
        public MasterDataTranslator Source;
        public bool TryForwardLookupMaster(string jp,out string ko)=>Source.TryForwardLookup(jp,out ko);
    }
    public static class Logger { public static void Warn(string s)=>Console.WriteLine(s); }
}
namespace Gc
{
    public static class SkillDescriptionHelper {
        public class DescriptionSettings
        {
            public string Description;
            public int Level;
            public int? PrevLevel => throw new Exception("Nullable boxing must not be used");
            public new DescriptionSettings MemberwiseClone() => (DescriptionSettings)base.MemberwiseClone();
            public T Cast<T>() where T:class => this as T;
        }
        public static string ReplaceDescriptionWithParameter(DescriptionSettings s)=>s.Description.Replace("[[effects_power]%]",s.Level+"%");
    }
    public static class TinyHelpHelper {
        public static string GetConvertedDescription(string s)=>s;
        public static string GetDeletedDescription(string s)=>s;
    }
}
namespace HarmonyLib
{
    public class HarmonyPatch:Attribute { public HarmonyPatch(){}public HarmonyPatch(Type type,string method){} }
    public class HarmonyPostfix:Attribute { }
}
