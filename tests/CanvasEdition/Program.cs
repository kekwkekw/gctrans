using GCCanvas;
using GCCanvas.Services;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Net;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

static void Check(bool success, string reason)
{
    if (!success) throw new Exception(reason);
}
var root=Path.GetFullPath(args[0]);
if (args.Length == 2 && args[1] == "--live") { await LiveChannel.Verify(root); return; }
var cache=Directory.CreateTempSubdirectory("canvas-test-").FullName;
var folder=Path.Combine(root,"ko");
var server=new Mock();
using var http=new HttpClient(server);
var active=new List<TranslationCache>();
try
{
    using var pe=new PEReader(File.OpenRead("candidate/GCCanvas.dll"));
    var md=pe.GetMetadataReader();
    Check(md.GetString(md.GetAssemblyDefinition().Name)=="GCCanvas","Identity");
    Check(!md.AssemblyReferences.Any(x=>md.GetString(md.GetAssemblyReference(x).Name) is "Utility" or "GCMod"),"Forbidden assembly");
    var raw=File.ReadAllBytes(Path.Combine(folder,"inventory.json"));
    var inv=EditionFormat.Inventory(raw,out string index);
    var entries=JsonNode.Parse(raw)!;
    var pointer=JsonNode.Parse(File.ReadAllBytes(Path.Combine(folder,"edition.json")))!;
    string channel=MyPluginInfo.Channel+"/v1/ko.json";
    string hash=EditionFormat.Hash(raw);
    async Task<TranslationCache> Open(string mode="stable",bool local=false,bool personal=false)
    {
        var t=new TranslationCache(mode,root,"ko",http,cache,personal);
        await t.PrepareStartupAsync(default,local);
        active.Add(t);
        return t;
    }
    var initial=await Open("offline");
    Check(initial.Identity==hash && server.Requests.Count==0,"Offline origin");
    var master=new MasterDataTranslator(initial.Master,["*"]);
    var disabled=new MasterDataTranslator(initial.Master,[]);
    int scoped=0,ambiguous=0;
    foreach (var field in new[]{"ml_desc","ml_title"})
    {
        foreach (var (jp,ko) in initial.Master["slim_mLoadingTips"][field+"[]"])
        {
            Check(master.TryField("slim_mLoadingTips",field,jp,out var localized) &&
                  MasterDataTranslator.Normalize(localized)==MasterDataTranslator.Normalize(ko),"Loading tip "+field);
            Check(!disabled.TryField("slim_mLoadingTips",field,jp,out _),"Table mask");
            scoped++;
            if(!master.TryForwardLookup(jp,out _))ambiguous++;
        }
    }
    Console.WriteLine($"PASS {scoped} loading fields including {ambiguous} unavailable in plain lookup");
    int stories=0;
    foreach(var path in inv.Keys.Where(x=>x.StartsWith("novels/")))
    {
        Check(initial.ReadBundledStory(Path.GetFileNameWithoutExtension(path))!=null,path);
        stories++;
    }
    Check(initial.ReadBundledStory("../names")==null,"Story escape");
    initial.ImageStore.SetEnabled(true);
    foreach(var row in initial.ImageStore.Entries)
        Check(row.Value.Matches(await initial.ImageStore.GetAsync(row.Key)),row.Key);
    Console.WriteLine($"PASS plugin references; {stories} novels, {initial.ImageStore.Entries.Count} targets, {initial.Ui.Count} UI, {initial.Names.Count} names, {initial.Master.Count} tables");
    Check((await Open("stable",true)).Identity==hash && server.Requests.Count==0,"Local-first");
    var offline=await Open();
    Check(offline.RetryUpdate && offline.Identity==hash,"404 did not preserve bundle");
    byte[] Bytes(JsonNode node)=>JsonSerializer.SerializeToUtf8Bytes(node);
    void Publish(int n,string digest,string commit="a",string version="1.0.0")
    {
        pointer["sequence"]=n;pointer["sourceCommit"]=new string(commit[0],40);
        pointer["minRuntime"]=version;pointer["inventorySha256"]=digest;
        server.Map[channel]=Bytes(pointer);
    }
    var ui=JsonNode.Parse(File.ReadAllBytes(Path.Combine(folder,"ui.json")))!;
    ui["새 판본 확인"]="성공";
    byte[] updated=Bytes(ui);
    entries["files"]!["ui.json"]=JsonSerializer.SerializeToNode(new{bytes=updated.Length,sha256=EditionFormat.Hash(updated)});
    var listed=Bytes(entries);
    var next=EditionFormat.Hash(listed);
    Publish(2,next);
    server.Map[MyPluginInfo.Channel+"/inventories/"+next+".json"]=listed;
    var url=MyPluginInfo.Origin+"/"+new string('a',40)+"/content/ko/ui.json";
    server.Map[url]=[1,2,3];
    Check((await Open()).Identity==hash,"Corrupt update");
    server.Map[url]=updated;
    var fresh=await Open();
    Check(fresh.Sequence==2 && fresh.Ui["새 판본 확인"]=="성공","Repaired upgrade");
    server.Requests.Clear();
    Check((await Open("offline")).Sequence==2 && server.Requests.Count==0,"Last good cache");
    Publish(1,hash);
    Check((await Open()).Sequence==2,"Stale pointer");
    Publish(2,hash);
    Check((await Open()).Identity==next,"Conflicting sequence");
    Publish(3,hash,"b","99.0.0");
    Check((await Open()).Identity==next,"Incompatible runtime");
    entries["files"]!["../GC.exe"]=entries["files"]!["ui.json"]!.DeepClone();
    var evil=Bytes(entries);
    var bad=EditionFormat.Hash(evil);
    server.Map[MyPluginInfo.Channel+"/inventories/"+bad+".json"]=evil;
    Publish(3,bad);
    Check((await Open()).Sequence==2,"Traversal accepted");
    Publish(4,hash,"c");
    var back=await Open();
    Check(back.Sequence==4 && back.Identity==hash,"Higher sequence rollback");
    server.Requests.Clear();
    Check((await Open("stable",false,true)).Identity==hash && server.Requests.Count==0,"Personal path made network request");
    string personalRoot=Path.Combine(cache,"사용자 자료");
    var personalDir=Path.Combine(personalRoot,"ko");
    Directory.CreateDirectory(Path.Combine(personalDir,"novels"));
    File.WriteAllText(Path.Combine(personalDir,"novels","123.json"),"{\"本文\":\"본문\"}",System.Text.Encoding.UTF8);
    File.WriteAllText(Path.Combine(personalDir,"names.json"),"{\"名前\":\"이름\"}");
    var loose=new TranslationCache("stable",personalRoot,"ko",http,cache,true);
    await loose.PrepareStartupAsync(default);
    Check(loose.ReadBundledStory("123")["本文"]=="본문" && loose.Names["名前"]=="이름" && loose.Ui.Count==0,"Personal files");
    Check((await loose.LoadAsync("novels","123",default))["本文"]=="본문" && loose.ReadBundledStory("../names")==null,"Personal story scope");
    Check(server.Requests.Count==0 && Directory.GetFiles(personalDir,"*",SearchOption.AllDirectories).Length==2,"Personal writes");
    Console.WriteLine("PASS loose user folder, BOM, missing optional files, no network");
    Console.WriteLine("PASS 404, verified repair, stale/conflict, unsupported runtime, bad path, explicit rollback, custom isolation");
}
finally
{
    foreach(var t in active)t.ImageStore?.Dispose();
    Directory.Delete(cache,true);
}
sealed class Mock: HttpMessageHandler
{
    public Dictionary<string,byte[]> Map=new();
    public List<string> Requests=new();
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg,CancellationToken ct)
    {
        var path=msg.RequestUri!.AbsoluteUri;
        Requests.Add(path);
        return Task.FromResult(Map.TryGetValue(path,out var data)
            ?new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(data)}
            :new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
namespace GCCanvas
{
    public static class Logger
    {
        public static void Warn(string value) => Console.WriteLine(value);
        public static void Info(string value) { }
    }
}
