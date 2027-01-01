using GCCanvas;
using GCCanvas.Services;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

static void Check(bool success, string reason)
{
    if (!success) throw new Exception(reason);
}
static async Task CheckRedirects()
{
    const string origin = "https://raw.githubusercontent.com/kekwkekw/gctrans";
    async Task Verify(bool allowed, params (int status, string location)[] replies)
    {
        int step = 0;
        using var handler = new RedirectMock(uri =>
        {
            Check(step < replies.Length, "Unexpected extra HTTP request: " + uri);
            var (status, location) = replies[step++];
            var msg = new HttpResponseMessage((HttpStatusCode)status);
            if (location != null) msg.Headers.TryAddWithoutValidation("Location", location);
            if (status == 200) msg.Content = new ByteArrayContent(System.Text.Encoding.ASCII.GetBytes("ok"));
            return msg;
        });
        using var client = new HttpClient(handler);
        try
        {
            byte[] data = await ImageCache.Download(client, origin + "/start", 16, default);
            Check(allowed && System.Text.Encoding.ASCII.GetString(data) == "ok" && step == replies.Length,
                "Unexpected redirect success");
        }
        catch (HttpRequestException ex) when (!allowed && ex.Message == "Invalid or excessive download redirect")
        {
            Check(step == replies.Length, "Redirect stopped at wrong hop");
        }
    }
    await Verify(true, (301, "/end"), (200, null));
    await Verify(true, (302, "https://objects.githubusercontent.com/next"), (307, "/final"), (200, null));
    await Verify(false, (308, "/one"), (301, "/two"), (302, "/three"));
    await Verify(false, (302, "https://raw.githubusercontent.com.invalid/file"));
    await Verify(false, (307, "http://raw.githubusercontent.com/file"));
    await Verify(false, (308, null));
    Console.WriteLine("PASS ImageCache GitHub-only redirect allowlist and hop limits");
}
var root=Path.GetFullPath(args[0]);
if (args.Length == 2 && args[1] == "--live") { await LiveChannel.Verify(root); return; }
var cache=Directory.CreateTempSubdirectory("canvas-test-").FullName;
var folder=Path.Combine(root,"ko");
var server=new Mock();
using var http=new HttpClient(server);
long now = 1000;
var active=new List<TranslationCache>();
try
{
    using var pe=new PEReader(File.OpenRead("candidate/GCCanvas.dll"));
    var md=pe.GetMetadataReader();
    Check(md.GetString(md.GetAssemblyDefinition().Name)=="GCCanvas","Identity");
    Check(!md.AssemblyReferences.Any(x=>md.GetString(md.GetAssemblyReference(x).Name) is "Utility" or "GCMod"),"Forbidden assembly");
    var resource = md.ManifestResources.Select(h => md.GetManifestResource(h))
        .Single(r => md.GetString(r.Name) == "GCCanvas.TitleBreaks");
    Check(resource.Implementation.IsNil, "TitleBreaks must be embedded");
    var section = pe.GetSectionData(pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress);
    int offset = checked((int)resource.Offset);
    var reader = section.GetReader(offset, section.Length - offset);
    Check(reader.ReadBytes(reader.ReadInt32()).SequenceEqual(File.ReadAllBytes("contracts/gacha-title-breaks.tsv")),
        "PC embedded title breaks differ from contract");
    var raw=File.ReadAllBytes(Path.Combine(folder,"inventory.json"));
    var inv=EditionFormat.Inventory(raw,out string index);
    var entries=JsonNode.Parse(raw)!;
    var pointer=JsonNode.Parse(File.ReadAllBytes(Path.Combine(folder,"edition.json")))!;
    string channel=MyPluginInfo.Channel+"/v1/ko.json";
    string hash=EditionFormat.Hash(raw);
    async Task<TranslationCache> Open(string mode="stable",bool local=false,bool personal=false)
    {
        var t=new TranslationCache(mode,root,"ko",http,cache,personal) { Now = () => now };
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
    Check((await Open("preview")).Sequence==0 && server.Requests.Count==0,"Preview prefers packaged data");
    Check((await Open("offline")).Sequence==2 && server.Requests.Count==0,"Preview changed stable cache");
    Publish(1,hash);
    Check((await Open()).Sequence==2,"Stale pointer");
    Publish(2,hash);
    Check((await Open()).Identity==next,"Conflicting sequence");
    pointer["notes"]="future";
    Publish(3,hash,"b","99.0.0");
    Check(EditionFormat.Parse(server.Map[channel],true).Minimum == new Version(99,0,0),"Future pointer metadata");
    var incompatible = await Open();
    Check(incompatible.Identity==next && incompatible.RequiredRuntime == new Version(99, 0, 0),"Incompatible runtime");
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
    var settings=new DialogueEditSession(1f,0.84f,ReadabilityMode.Off,120);
    try {settings.SetFrameRate(90); throw new Exception("accepted 90");}catch(ArgumentOutOfRangeException){}
    Check(!settings.IsDirty && settings.FrameRate==120,"FPS rejection");
    foreach(int hz in new[]{30,60,120,240}){settings.SetFrameRate(hz);Check(settings.FrameRate==hz,"offered frame rate");}
    Console.WriteLine("PASS FPS four presets and reject 90");
    var blocked=Path.Combine(cache,"blocked");
    File.WriteAllText(blocked,"unchanged");
    var image=initial.ImageStore.Catalog.Entries.First();
    server.Map["https://example.test/"+image.File]=File.ReadAllBytes(Path.Combine(folder,image.File));
    using(var im=new ImagePayloadStore(initial.ImageStore.Catalog,http,"https://example.test",Path.Combine(cache,"empty"),blocked)){
        Check(image.Matches(await im.GetAsync(image.Key)) && File.ReadAllText(blocked)=="unchanged","image read-only");
    }
    Console.WriteLine("PASS read-only image cache returns validated payload");
    long ticks = (long)int.MaxValue - 1;
    var retryServer = new Mock();
    using (var retryHttp = new HttpClient(retryServer))
    using (var im = new ImagePayloadStore(initial.ImageStore.Catalog, retryHttp, "https://example.test",
        Path.Combine(cache, "empty"), Path.Combine(cache, "cooldown")) { TickMilliseconds = () => ticks })
    {
        Check(await im.GetAsync(image.Key) == null && retryServer.Requests.Count == 1, "Missing image");
        retryServer.Map["https://example.test/" + image.File] = File.ReadAllBytes(Path.Combine(folder, image.File));
        ticks += 29_999;
        Check(await im.GetAsync(image.Key) == null && retryServer.Requests.Count == 1, "Early retry");
        ticks++;
        Check(image.Matches(await im.GetAsync(image.Key)) && retryServer.Requests.Count == 2, "Retry deadline");
    }
    Check(LoadFailure.Patches.Message().Contains("게임 버전") && LoadFailure.Font.Message().Contains("글꼴") &&
        LoadFailure.Data.Message().Contains("번역 파일") && LoadFailure.Other.Message().Contains("LogOutput.log"),
        "Failure-specific PC guidance");
    Console.WriteLine("PASS monotonic image cooldown and PC failure guidance");
    entries=JsonNode.Parse(raw)!;
    var updates=new Dictionary<string,byte[]>();
    void Put(string path,byte[] data){
        updates[path]=data;
        entries["files"]![path]=JsonSerializer.SerializeToNode(new{bytes=data.Length,sha256=EditionFormat.Hash(data)});
    }
    Put("novels/10004.json",JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string,string>{{"原文","수정1"}}));
    Put("novels/1234567890.json",JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string,string>{{"原文","신규"}}));
    Put("names.json",JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string,string>{{"名前","새 이름"}}));
    Put("master.json",JsonSerializer.SerializeToUtf8Bytes(new {mItems=new{ml_name=new{test="new"}}}));
    void Push(int seq,string commit){
        var bytes=Bytes(entries);
        var dig=EditionFormat.Hash(bytes);
        Publish(seq,dig,commit);
        server.Map[MyPluginInfo.Channel+"/inventories/"+dig+".json"]=bytes;
        foreach(var kv in updates)server.Map[MyPluginInfo.Origin+"/"+new string(commit[0],40)+"/content/ko/"+kv.Key]=kv.Value;
    }
    Push(5,"d");
    server.Requests.Clear();
    var current=await Open();
    Check(current.Sequence==5 && current.Names["名前"]=="새 이름" && current.Master["mItems"]["ml_name"]["test"]=="new","core upgrade");
    Check(!server.Requests.Any(s=>s.Contains("/novels/")),"Unexpected eager story downloads");
    server.Requests.Clear();
    server.Pause = true;
    var same = Enumerable.Range(0,8).Select(_ => current.LoadAsync("novels","10004",default)).ToArray();
    using var cancel = new CancellationTokenSource();
    var extra = current.LoadAsync("novels","10004",cancel.Token);
    cancel.Cancel();
    server.Resume.SetResult(true);
    server.Pause = false;
    var results = await Task.WhenAll(same);
    try { await extra; throw new Exception("waiter ignored cancellation"); }
    catch (OperationCanceledException) { }
    Check(server.Requests.Count == 1 && results.All(r=>r["原文"]=="수정1"),"8 callers must share 1 request");
    Console.WriteLine("PASS 8 callers, 1 download, 1 independent cancelled waiter");
    server.Requests.Clear();
    string missing = MyPluginInfo.Origin+"/"+new string('d',40)+"/content/ko/novels/1234567890.json";
    server.Map.Remove(missing);
    for(int i=0;i<3;i++)
    {
        try { await current.LoadAsync("novels","1234567890",default); throw new Exception("expected 404"); }
        catch(HttpRequestException) { }
    }
    Check(server.Requests.Count==1,"404 waiting period");
    server.Map[missing]=updates["novels/1234567890.json"];
    now += 30001;
    Check((await current.LoadAsync("novels","1234567890",default))["原文"]=="신규" && server.Requests.Count==2,"repair");
    Check(await current.LoadAsync("novels","9999999999",default)==null && server.Requests.Count==2,"unknown id");
    server.Requests.Clear();
    var saved=await Open("offline");
    Check(saved.ReadBundledStory("10004")["原文"]=="수정1" && server.Requests.Count==0,"offline verified");
    Put("novels/10004.json",JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string,string>{{"原文","수정2"}}));
    Push(6,"e");
    var latest=await Open();
    Check(latest.ReadBundledStory("10004")==null && (await latest.LoadAsync("novels","10004",default))["原文"]=="수정2","edition change");
    Check(current.ReadBundledStory("10004")["原文"]=="수정1","isolation");
    // Verify CAS objects GC: create an unreferenced 64-hex orphan in objects/ and ensure online startup prunes it
    // while preserving active (seq 6) and previous (seq 5) inventory objects.
    string objectsDir = Path.Combine(cache, "ko", "stable", "objects");
    string orphanHash = new string('9', 64);
    string orphanPath = Path.Combine(objectsDir, orphanHash);
    File.WriteAllBytes(orphanPath, [1, 2, 3]);
    string activeInvPath = Path.Combine(objectsDir, latest.Identity);
    string prevInvPath = Path.Combine(objectsDir, current.Identity);
    Check(File.Exists(orphanPath) && File.Exists(activeInvPath) && File.Exists(prevInvPath), "GC preconditions");
    _ = await Open();
    Check(!File.Exists(orphanPath), "Unreferenced CAS object was not pruned");
    Check(File.Exists(activeInvPath) && File.Exists(prevInvPath), "GC deleted active or previous edition object");
    Console.WriteLine("PASS changed names/master, lazy story, cooldown, recovery, offline reuse, edition isolation and CAS GC");
    // Exercise the production manager. Hold A across A -> B -> A and then
    // switch editions while a different story from the old one is pending.
    using var transport = new Mock { Map = server.Map };
    using var client = new HttpClient(transport);
    TranslationCache session = null;
    using var manager = new TranslationManager(() =>
        session = new TranslationCache("stable",root,"ko",client,Path.Combine(cache,"manager")) { Now = () => now });
    async Task Until(Func<bool> ready, string stage)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!timeout.IsCancellationRequested)
        {
            manager.Tick();
            if (ready()) return;
            await Task.Delay(5);
        }
        throw new Exception("Manager timeout: " + stage);
    }
    int Hits(string name)
    {
        lock (transport.Requests) return transport.Requests.Count(x => x.EndsWith("/novels/"+name+".json"));
    }
    manager.Initialize();
    await Until(() => manager.Names.ContainsKey("名前"), "startup");
    transport.Hold = "/novels/10004.json";
    manager.PrepareNovel(10004);
    await Until(() => Hits("10004")==1, "delayed A");
    string missingB = MyPluginInfo.Origin+"/"+new string('e',40)+"/content/ko/novels/1234567890.json";
    transport.Map.Remove(missingB);
    manager.PrepareNovel(1234567890);
    await Until(() => session.RetryAt("1234567890") > now, "404 B");
    manager.PrepareNovel(0);
    for (int i=0;i<3;i++) manager.PrepareNovel(1234567890);
    manager.PrepareNovel(10004);
    Check(!manager.TryGetNovelTranslation(10004,out _),"premature result");
    transport.Resume.SetResult(true);
    await Until(() => manager.TryGetNovelTranslation(10004,out _), "reopened A");
    Check(Hits("10004")==1 && manager.TryGetNovelTranslation(10004,out var a) && a["原文"]=="수정2","A isolation");
    manager.PrepareNovel(1234567890);
    manager.EnsureLoaded();
    now += 29999;
    for (int i=0;i<100;i++) manager.Tick();
    Check(Hits("1234567890")==1 && !manager.TryGetNovelTranslation(1234567890,out _),"re-entry cooldown");
    transport.Map[missingB]=updates["novels/1234567890.json"];
    transport.Resume=new(TaskCreationOptions.RunContinuationsAsynchronously);
    transport.Hold="/"+new string('e',40)+"/content/ko/novels/1234567890.json";
    now += 1;
    await Until(() => Hits("1234567890")==2,"retry at deadline");
    var previous = session;
    Put("names.json",Bytes(JsonNode.Parse("""{"名前":"최신"}""")));
    Put("novels/1234567890.json",Bytes(JsonNode.Parse("""{"原文":"최신"}""")));
    Push(7,"f");
    manager.Refresh();
    await Until(() => manager.Names["名前"]=="최신" && manager.TryGetNovelTranslation(1234567890,out _), "new edition");
    transport.Resume.SetResult(true);
    await previous.LoadAsync("novels","1234567890",default);
    manager.Tick();
    Check(manager.TryGetNovelTranslation(1234567890,out var b) && b["原文"]=="최신","late result leaked");
    // Verify minRuntime required toast triggers exactly once per session.
    NotificationService.Infos.Clear();
    Publish(8, latest.Identity, "a", "99.0.0");
    transport.Map[channel] = server.Map[channel];
    manager.Refresh();
    await Until(() => NotificationService.Infos.Count == 1, "minRuntime toast");
    Check(NotificationService.Infos[0].Message.Contains("99.0.0"), "minRuntime toast version");
    manager.Refresh();
    await Task.Delay(50);
    manager.Tick();
    Check(NotificationService.Infos.Count == 1, "minRuntime toast fired more than once");
    GCCanvas.Patches.ImagePatch.Store?.Dispose();
    Console.WriteLine("PASS manager A-B-A, 404 across re-entry, deadline retry, late previous edition, minRuntime toast");
    await CheckRedirects();
    Console.WriteLine("PASS HTTPS redirect hops, host, downgrade and missing Location");
    // Verify ImageCache.Download HTTP compression (GZip), size-proportional total timeout, idle stall timeout, and decompressed size cap.
    Check(ImageCache.DefaultTotalTimeout(4096) == TimeSpan.FromSeconds(15), "Small timeout");
    Check(ImageCache.DefaultTotalTimeout(8 * 1024 * 1024) == TimeSpan.FromSeconds(45), "Large timeout");
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    var origHeader = ImageCache.HeaderTimeout;
    var origIdle = ImageCache.ReadIdleTimeout;
    var origTotal = ImageCache.TotalTimeout;
    try
    {
        using var realHandler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Brotli | DecompressionMethods.Deflate
        };
        using var realHttp = new HttpClient(realHandler) { Timeout = TimeSpan.FromSeconds(30) };
        byte[] plainPayload = System.Text.Encoding.UTF8.GetBytes(new string('A', 65536));
        byte[] gzipPayload;
        using (var ms = new MemoryStream())
        {
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                gz.Write(plainPayload);
            gzipPayload = ms.ToArray();
        }
        Check(gzipPayload.Length < 1024, "Expected high compression ratio");
        string seenAcceptEncoding = "";
        async Task ServeOne(Func<NetworkStream, string, Task> responder)
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            using var ns = tcp.GetStream();
            var buf = new byte[4096];
            int n = await ns.ReadAsync(buf);
            string req = System.Text.Encoding.ASCII.GetString(buf, 0, n);
            await responder(ns, req);
        }
        // 1. GZip response decompressed & verified
        var srv1 = ServeOne(async (ns, req) =>
        {
            seenAcceptEncoding = req;
            var hdr = $"HTTP/1.1 200 OK\r\nContent-Encoding: gzip\r\nContent-Length: {gzipPayload.Length}\r\nConnection: close\r\n\r\n";
            await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes(hdr));
            await ns.WriteAsync(gzipPayload);
        });
        var dl1 = await ImageCache.Download(realHttp, $"http://127.0.0.1:{port}/gz", plainPayload.Length, default);
        await srv1;
        Check(seenAcceptEncoding.Contains("gzip", StringComparison.OrdinalIgnoreCase), "Accept-Encoding missing gzip");
        Check(dl1.SequenceEqual(plainPayload), "GZip decompressed payload mismatch");
        // 2. Decompressed payload exceeding maxBytes (ZIP-bomb guard) is rejected even when compressed size is tiny
        var srv2 = ServeOne(async (ns, _) =>
        {
            var hdr = $"HTTP/1.1 200 OK\r\nContent-Encoding: gzip\r\nContent-Length: {gzipPayload.Length}\r\nConnection: close\r\n\r\n";
            await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes(hdr));
            await ns.WriteAsync(gzipPayload);
        });
        bool bombRejected = false;
        try { await ImageCache.Download(realHttp, $"http://127.0.0.1:{port}/bomb", 4096, default); }
        catch (IOException) { bombRejected = true; }
        await srv2;
        Check(bombRejected, "Decompressed size cap failed to reject oversized gzip payload");
        // 3. Per-read idle stall timeout cancels stalled body while total ceiling is generous
        ImageCache.HeaderTimeout = TimeSpan.FromSeconds(5);
        ImageCache.ReadIdleTimeout = TimeSpan.FromMilliseconds(150);
        ImageCache.TotalTimeout = _ => TimeSpan.FromSeconds(10);
        var stallDone = new TaskCompletionSource<bool>();
        var srv3 = ServeOne(async (ns, _) =>
        {
            var hdr = "HTTP/1.1 200 OK\r\nContent-Length: 100\r\nConnection: close\r\n\r\nhello";
            await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes(hdr));
            await ns.FlushAsync();
            await Task.WhenAny(stallDone.Task, Task.Delay(5000));
        });
        bool stalled = false;
        try { await ImageCache.Download(realHttp, $"http://127.0.0.1:{port}/stall", 100, default); }
        catch (OperationCanceledException) { stalled = true; }
        finally { stallDone.TrySetResult(true); }
        await srv3;
        Check(stalled, "Idle read stall did not cancel");
        Console.WriteLine("PASS ImageCache GZip decompression, decompressed size cap, and 3-tier timeout");
    }
    finally
    {
        ImageCache.HeaderTimeout = origHeader;
        ImageCache.ReadIdleTimeout = origIdle;
        ImageCache.TotalTimeout = origTotal;
        listener.Stop();
    }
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
    public bool Pause;
    public string Hold;
    public TaskCompletionSource<bool> Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg,CancellationToken ct)
    {
        var path=msg.RequestUri!.AbsoluteUri;
        lock(Requests) Requests.Add(path);
        var present = Map.TryGetValue(path, out var data);
        if (Pause || Hold != null && path.EndsWith(Hold)) await Resume.Task.WaitAsync(ct);
        return (present
            ?new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(data)}
            :new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
sealed class RedirectMock(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg, CancellationToken ct) =>
        Task.FromResult(respond(msg.RequestUri!));
}
namespace GCCanvas
{
    public static class Logger
    {
        public static void Warn(string value) => Console.WriteLine(value);
        public static void Info(string value) { }
    }
}
