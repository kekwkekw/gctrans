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
Check(all.IsConflict("敏捷アップ") && !all.IsConflict("取得済") && !all.IsConflict("未登録"), "Conflict probe");
DisplayForms.Remember("原\n文","원\n문","producer","role","edition");
DisplayForms.Remember("原\r\n文","원\r\n문","other","second","edition");
Check(DisplayForms.TryGetMeta("原\r\n文", out var styled, out var producer, out var role, out var edition)
    && (styled, producer, role, edition) == ("원\r\n문","producer","role","edition"), "First formatter provenance and line endings");
DisplayForms.Remember("原\n文","충돌","other","role","edition");
DisplayForms.Remember("原\n文","원\n문");
Check(DisplayForms.TryGetMeta("原\n文", out styled, out producer, out role, out edition)
    && styled == "" && producer == "conflict" && role == null && !DisplayForms.TryGet("原\n文",out _), "Sticky conflict");
DisplayForms.Clear();
Check(!DisplayForms.TryGetMeta("原\n文", out _, out _, out _, out _), "Clear provenance");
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
// A single raw JP source must never be cached as a translated game record.
// Reconstruct only complete typed pairs, including both sides of a join where
// the native assembler supplied no slash and TinyHelp stripped the markup.
var pairData=new Dictionary<string,Dictionary<string,Dictionary<string,string>>> {
    ["mActiveSkills"]=new() {
        ["ml_name1[]"]=new(){["星の"]="별의",["星"]="별",["翼"]="날개"},
        ["ml_name2[]"]=new(){["煌めき"]="반짝임",["の煌めき"]="섬광",["光"]="빛"},
        ["ml_description[]"]=new(){
            ["威力[[power]%]/"]="위력 [[power]%]/",
            ["威力[[power]%]付与"]="위력 [[power]%] 부여",
            ["対象に[[power]%]減少"]="대상에게 [[power]%] 감소",
            ["自身に<help=soul>気炎</help>付与"]="자신에게 <help=soul>기염</help> 부여",
            ["招来「[[ml_name_1]]」"]="소환 「[[ml_name_1]]」",
            ["変化「[[Askill_name_1]]」"]="변화 「[[Askill_name_1]]」"
        }
    },
    ["mQuestObjects"]=new(){["name"]=new(){["ソウル"]="소울"}}
};
var pairs=new MasterDataTranslator(pairData,["*"]);
Check(!pairs.TryForwardLookup("星の煌めき",out _),"Unobserved ambiguous split");
pairs.RememberUltimateTitle("星の","煌めき");
Check(pairs.TryForwardLookup("星の煌めき",out var joined)&&joined=="별의 반짝임","Observed field boundary");
pairs.RememberUltimateTitle("星","の煌めき");
Check(!pairs.TryForwardLookup("星の煌めき",out _),"Conflicting observed splits must be rejected");
foreach(var (jp,expected) in new[]{
    ("星の光","별의 빛"),
    ("威力175%/対象に20%減少","위력 175%/대상에게 20% 감소"),
    ("威力175%付与対象に20%減少","위력 175% 부여대상에게 20% 감소"),
    ("威力175%/自身に気炎付与","위력 175%/자신에게 기염 부여"),
    ("威力175%/招来「ソウル」","위력 175%/소환 「소울」"),
    ("威力175%/変化「翼」","위력 175%/변화 「날개」")})
    Check(pairs.TryForwardLookup(jp,out var resolved)&&resolved==expected,"Cold composition "+jp+" -> "+resolved);
foreach(string negative in new[]{"星の未登録","星の光。","威力175%/招来「未登録」","威力175%/対象に-減少"})
    Check(!pairs.TryForwardLookup(negative,out _),"Partial composition "+negative);
Check(!new MasterDataTranslator(pairData,["mQuestObjects"]).TryForwardLookup("星の光",out _),"Disabled field pair");
// The first cut is valid in both strings. Reject the entire join only above 64 cuts.
string Prefixes(int count) => string.Concat(Enumerable.Repeat("範囲", count));
var bounded = new MasterDataTranslator(new() {
    ["mActiveSkills"] = new() { ["ml_description[]"] = new() {
        ["威力"] = "위력", [Prefixes(64)] = "범위64", [Prefixes(65)] = "범위65"
    } }
}, ["*"]);
Check(bounded.TryForwardLookup("威力"+Prefixes(64),out ko) && ko=="위력범위64","64 Ultimate candidates");
Check(!bounded.TryForwardLookup("威力"+Prefixes(65),out ko) && ko==null,"65 Ultimate candidates");
Console.WriteLine("PASS: field boundaries, cold title and description, scoped slots, disabled and ambiguous joins.");
var fullPath="translations/ko/master.json";
var json=File.ReadAllText(fullPath);
var data=JsonSerializer.Deserialize<Dictionary<string,Dictionary<string,Dictionary<string,string>>>>(json);
var before=JsonSerializer.Serialize(data);
var approved=Plugin.Trans.Source=new MasterDataTranslator(data,new[]{"*"});
string repeated = Prefixes(1000);
Check(!approved.TryForwardLookup(repeated,out ko) && ko==null,"Repeated active prefix");
long allocated = GC.GetAllocatedBytesForCurrentThread();
Check(!approved.TryForwardLookup(repeated,out ko) && ko==null,"Repeated active prefix after warm-up");
Check(GC.GetAllocatedBytesForCurrentThread()-allocated < 4096,"Repeated prefix allocated split strings");
foreach (var (jp, target) in data["mGachaNotes"]["note"])
{
    string shown = jp.Replace("<br>\n", "\n"), expected = target.Replace("<br>\n", "\n");
    Check(approved.TryField("mGachaNotes","note",shown,out ko) && ko==expected,"Native notice field");
    Check(approved.TryForwardLookup(shown,out ko) && ko==expected,"Native notice display");
    Check(approved.TryForwardLookup(jp,out ko) && ko==target,"Original notice after F2");
}
var notices = new MasterDataTranslator(new() {
    ["mGachaNotes"] = new() { ["note"] = new() {
        ["甲<br>\r\n乙<br>丙"] = "갑<br>\r\n을<br>병",
        ["衝突<br>\n例"] = "충돌\n예", ["衝突\n例"] = "다른 값"
    } },
    ["mItems"] = new() { ["note"] = new() { ["別<br>\n例"] = "별도<br>\n예" } }
}, ["*"]);
Check(notices.TryForwardLookup("甲\r\n乙<br>丙",out ko) && ko=="갑\r\n을<br>병","Only remove br before LF");
Check(!notices.TryForwardLookup("甲\n乙丙",out _) && !notices.TryForwardLookup("別\n例",out _),"Notice scope");
Check(!notices.TryField("mGachaNotes","note","衝突\n例",out _) && !notices.TryForwardLookup("衝突\n例",out _),
    "Conflicting notice aliases must stay ambiguous");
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
Check(DisplayForms.TryGetMeta(source, out _, out producer, out role, out edition)
    && (producer, role, edition) == ("SkillDescriptionPatch","ReplaceDescriptionWithParameter","fixture"), "Skill provenance");
SkillDescriptionPatch.AfterTinyHelpConvert(source, "TinyHelp");
SkillDescriptionPatch.AfterTinyHelpDelete(source, "NoHelp");
Check(DisplayForms.TryGetMeta("TinyHelp", out _, out _, out role, out _) && role == "GetConvertedDescription"
    && DisplayForms.TryGetMeta("NoHelp", out _, out _, out role, out _) && role == "GetDeletedDescription", "TinyHelp provenance");
for(int i=0;i<8300;i++) approved.TryForwardLookup(i.ToString(),out _);
Check(DisplayForms.TryGet(source,out var still)&&still==rendered,"Static lookups displaced dynamic label");
DisplayForms.Clear();
Check(approved.TryForwardLookup(source,out still) && still==rendered,"Cold skill lookup with actual dictionary");
Check(JsonSerializer.Serialize(data)==before,"Shared dictionary mutated");
var masterBefore = Plugin.Trans.Source;
Plugin.Trans.Source = new MasterDataTranslator(new() {
    ["mActiveSkills"] = new() { ["ml_name1[]"] = new() { ["飛躍"] = "도약" }, ["ml_description[]"] = new() {
        ["威力[[power]%]/"] = "위력 [[power]%]/",
        ["<help=soul>[[ml_name_1]]</help>[[value]]個"] = "<help=soul>[[ml_name_1]]</help> [[value]]개"
    } },
    ["mQuestObjects"] = new() { ["name"] = new() { ["ソウル"] = "소울", ["同文"] = "객체" } },
    ["mBossEnemies"] = new() { ["ml_name[]"] = new() { ["同文"] = "보스" } }
}, new[]{"*"});
var mainSlots = new[]{"威力[[power]%]/","fallback"};
var subSlots = new[]{"<help=soul>[[ml_name_1]]</help>[[value]]個","other"};
var mainSkill = new Gc.Master.ActiveSkillMaster { Name1="星の", ml_description=mainSlots };
var subSkill = new Gc.Master.ActiveSkillMaster { Name2="煌めき", ml_description=subSlots };
foreach (bool help in new[]{false, true}) {
    string jp = SkillDescriptionHelper.GetUltimateDescription(mainSkill, subSkill, 7, 3, help);
    Check(jp == (help?"威力7%/<help=soul>ソウル</help>3個":"威力7%/ソウル3個"),"Source language was modified");
    Check(DisplayForms.TryGet(jp,out var projected) && projected == (help?"위력 7%/<help=soul>소울</help> 3개":"위력 7%/소울 3개"),"Two-level native formatting lost");
    Check(!SkillDescriptionPatch.InPrivateReplay && Plugin.Trans.Joined==("星の","煌めき"),"Replay or title scope");
    Check(DisplayForms.TryGetMeta(jp, out _, out producer, out role, out edition)
        && (producer, role, edition) == ("UltimateDescriptionPatch","GetUltimateDescription","fixture"), "Ultimate provenance");
    Check(mainSkill.ml_description==mainSlots && subSkill.ml_description==subSlots
          && mainSlots[0]=="威力[[power]%]/" && subSlots[0]=="<help=soul>[[ml_name_1]]</help>[[value]]個","Master array mutated");
}
Check(SkillDescriptionHelper.Calls==4, "Unexpected recursion or duplicate native call");
var missing = new Gc.Master.ActiveSkillMaster { ml_description=new[]{"未知","other"} };
UltimateDescriptionPatch.AfterUltimate(mainSkill,missing,7,3,false,"unknown");
Check(!DisplayForms.TryGet("unknown",out _) && SkillDescriptionHelper.Calls==4,"Partial translation leaked");
string label = "飛躍";
SkillArgumentPatch.AfterActiveSkillName(ref label);
Check(label=="飛躍","Native skill name mutated");
SkillDescriptionPatch.Capture(label, () => {
    string name = label;
    SkillArgumentPatch.AfterActiveSkillName(ref name);
    return name;
});
Check(DisplayForms.TryGet(label,out var inserted) && inserted=="도약","Nested active skill name");
SkillDescriptionPatch.Capture("conflict", () => {
    string unresolved = "同文";
    SkillArgumentPatch.AfterSideEffectName(ref unresolved);
    return unresolved;
});
Check(DisplayForms.TryGet("conflict",out var unchanged) && unchanged=="同文","Ambiguous argument");
Plugin.Trans.Source = masterBefore;
DisplayForms.Clear();
Console.WriteLine("PASS: independent ultimate levels, native help, dynamic names, immutable slots, unavailable and ambiguous arguments.");
Console.WriteLine($"PASS: {entries} scoped entries, table filter, templates, identity, isolated native formatter and cold display.");
namespace GCCanvas
{
    public static class Plugin { public static Lookup Trans=new(); }
    public class Lookup {
        public string Edition => "fixture";
        public MasterDataTranslator Source;
        public (string,string) Joined;
        public string ResolveSkillArgument(bool skill,string value)=>Source.ResolveSkillArgument(skill,value);
        public void RememberUltimateTitle(string a,string b)=>Joined=(a,b);
        public bool TryField(string table,string field,string jp,out string ko)=>Source.TryField(table,field,jp,out ko);
        public bool TryForwardLookupMaster(string jp,out string ko)=>Source.TryForwardLookup(jp,out ko);
    }
    public static class Logger { public static void Warn(string s)=>Console.WriteLine(s); }
}
namespace Gc
{
    public static class SkillDescriptionHelper {
        public static string GetActiveSkillName(int id)=>"飛躍";
        public class ActiveSkillSetting { public string GetSideEffectName(int index)=>"ソウル"; }
        public static int Calls;
        public static string GetUltimateDescription(Master.ActiveSkillMaster a, Master.ActiveSkillMaster b, int first, int second, bool withHelp) {
            if (++Calls > 4 || a.ml_description[1]!="fallback" || b.ml_description[1]!="other") throw new Exception("Recursion or locale slot changed");
            string name = new ActiveSkillSetting().GetSideEffectName(1);
            SkillArgumentPatch.AfterSideEffectName(ref name);
            string result = a.Description.Replace("[[power]%]",first+"%") + b.Description.Replace("[[value]]",second.ToString()).Replace("[[ml_name_1]]",name);
            if(!withHelp) result=result.Replace("<help=soul>","").Replace("</help>","");
            UltimateDescriptionPatch.AfterUltimate(a,b,first,second,withHelp,result);
            return result;
        }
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
namespace Gc.Master
{
    public class ActiveSkillMaster {
        public string Name1, Name2;
        public string[] ml_description;
        public string Description=>ml_description[0];
        public new ActiveSkillMaster MemberwiseClone()=>(ActiveSkillMaster)base.MemberwiseClone();
        public T Cast<T>() where T:class=>this as T;
    }
}
namespace HarmonyLib
{
    public class HarmonyPatch:Attribute { public HarmonyPatch(){}public HarmonyPatch(Type type,string method){} }
    public class HarmonyPostfix:Attribute { }
}
