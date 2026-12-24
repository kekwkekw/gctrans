using GCCanvas.Setup;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
var game=Directory.CreateTempSubdirectory("canvas-설정 시험-").FullName;
var template=File.ReadAllBytes("candidate/GCCanvas.cfg");
int count=0;
void Check(bool ok,string name) { if (!ok) throw new Exception(name); count++; }
string ConvertConfig(string input,bool offline=false)
{
    var original=Encoding.UTF8.GetBytes("\uFEFF"+input.Replace("\n","\r\n"));
    return Encoding.UTF8.GetString(Preferences.Convert(template,original,game,offline,out _,out _));
}
void Has(string input,string expected,bool offline=false) =>
    Check(ConvertConfig(input,offline).Split('\n').Any(line=>line.TrimEnd()==expected),expected);
void Reject(string input)
{
    try { ConvertConfig(input); throw new Exception("Expected refusal"); }
    catch(InvalidDataException) { count++; }
}
try
{
    foreach(var n in new[]{240,144,0,-1})Has("[General]\nFrameRate="+n,"FrameRate = "+Math.Max(0,n));
    Has("","ShowFpsInTitle = true");
    Has("[General]\nShowFpsInTitle=false","ShowFpsInTitle = false");
    Reject("[General]\nShowFpsInTitle=2");
    foreach(var a in new[]{"0","0.84","1"})Has("[Message.Window]\nCgModeAlpha="+a,"CgModeAlpha = "+a);
    foreach(var key in new[]{"ToggleHotkeyEnabled","Enabled"})Has("[Translation]\n"+key+"=false",key+" = false");
    foreach(var key in new[]{"CgZoomEnabled","ScreenshotHotkeyEnabled"})Has("[QoL]\n"+key+"=false",key+" = false");
    Has("[Translation.MasterData]\nEnabledTables=","EnabledTables =");
    Has("[Translation.MasterData]\nEnabledTables=mKeys, Items,Items","EnabledTables = mKeys, Items, Items");
    Has("","EnabledTables = *");
    Has("","LogUntranslated = false");
    Has("[Diagnostics]\nLogUntranslated=true","LogUntranslated = true");
    Reject("[Diagnostics]\nLogUntranslated=1");
    Has("[Message.Text]\nMessageColor=#bb19de","MessageColor = BB19DEFF");
    Has("[Translation]\nCDN=https://raw.githubusercontent.com/kekwkekw/gctrans/main/","Mode = stable");
    foreach(var k in new[]{"","none","offline","https://raw.githubusercontent.com/anosu/girlscreation-translation/main"})
        Has("[Translation]\nCDN="+k,"Mode = offline");
    Reject("[Translation]\nCDN=https://example.invalid/test");
    Has("[Translation]\nCDN=https://example.invalid/test","Mode = offline",true);
    Directory.CreateDirectory(Path.Combine(game,"ko"));
    Has("[Translation]\nCustomPath="+game,"Mode = offline");
    Has("[Translation]\nCustomPath="+game,"CustomPath = "+game);
    var path="GCMod/fonts/"+Product.Font;
    var full=Path.Combine(game,"BepInEx","plugins",path);
    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
    File.WriteAllText(full,"modified font");
    Has("[Translation.Font]\nAssetBundlePath="+path,"AssetBundlePath = "+path);
    Check(File.ReadAllText(full)=="modified font","Font changed");
    foreach(var invalid in new[]{"[General]\nFrameRate=3\nFrameRate=4","[Message.Text]\nFaceDilate=NaN",
            "[Translation]\nCustomPath=relative","[Message.Text]\nNameColor=zzzzzz","[Translation]\nEnabled=3",
            "[Translation.Font]\nAssetBundlePath=missing"})Reject(invalid);
    Check(!ConvertConfig("[QoL]\nNovelHotkeysEnabled=true").Contains("NovelHotkeysEnabled"),"Retired keys");
    Console.WriteLine($"PASS {count} migration settings cases");
}
finally { Directory.Delete(game,true); }

namespace GCCanvas.Setup
{
    static class Product
    {
        internal static readonly string Font=JsonDocument.Parse(File.ReadAllBytes("source/GCCanvas/product.json")).RootElement.GetProperty("font").GetString();
        internal static readonly string[] Fonts=JsonDocument.Parse(File.ReadAllBytes("tools/canvas/baselines.json")).RootElement.GetProperty("fonts").Deserialize<string[]>();
    }
    static class Install
    {
        internal static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    }
}
