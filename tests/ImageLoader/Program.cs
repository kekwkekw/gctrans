using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GCMod.Services;

static void Check(bool ok,string message) { if(!ok)throw new Exception(message); }
static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
static byte[] Png(int id)
{
    // Payload-store tests exercise identity/IHDR checks, not Unity's PNG codec.
    var b=new byte[40];new byte[]{137,80,78,71,13,10,26,10}.CopyTo(b,0);
    Encoding.ASCII.GetBytes("IHDR").CopyTo(b,12);b[19]=1;b[23]=1;BitConverter.GetBytes(id).CopyTo(b,32);return b;
}
static ImageEntry Entry(string name,byte[] raw)=>new(){Kind="texture",Name=name,Width=1,Height=1,Sha256=Hash(raw),File="images/"+Hash(raw)+".png",Bytes=raw.Length};
static async Task WaitUntil(Func<bool> condition)
{
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
    while(!condition())await Task.Delay(10,timeout.Token);
}
string root=Path.Combine(Path.GetTempPath(),"gc-image-loader-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
try
{
    byte[] seed=Png(1);var catalog=new ImageCatalog{Schema="gc-images-v2",Entries=new(),Prefetch=new()};
    for(int i=0;i<320;i++)catalog.Entries.Add(Entry("guide-"+i+new string('가',120),seed));
    catalog.Prefetch.Add(catalog.Entries[0].Key);catalog.Prefetch.Add(catalog.Entries[1].Key);
    string json=JsonSerializer.Serialize(catalog);Check(Encoding.UTF8.GetByteCount(json)>128*1024,"Fixture must exceed legacy metadata budget");
    ImageCatalog.ParseIndex(json);
    try {ImageCatalog.Parse(json);throw new Exception("v2 entered legacy parser");}catch(FormatException){}
    var invalid=JsonSerializer.Deserialize<ImageCatalog>(json);invalid.Entries[1].Width++;
    try{ImageCatalog.ParseIndex(JsonSerializer.Serialize(invalid));throw new Exception("Inconsistent alias dimensions accepted");}catch(FormatException){}
    invalid=JsonSerializer.Deserialize<ImageCatalog>(json);invalid.Prefetch.Add("texture:missing:1x1");
    try{ImageCatalog.ParseIndex(JsonSerializer.Serialize(invalid));throw new Exception("Unknown prefetch accepted");}catch(FormatException){}
    invalid=JsonSerializer.Deserialize<ImageCatalog>(json);invalid.Entries[0].File="../escape.png";
    try{ImageCatalog.ParseIndex(JsonSerializer.Serialize(invalid));throw new Exception("Path escape accepted");}catch(FormatException){}

    string bundled=Path.Combine(root,"bundle"),cache=Path.Combine(root,"cache");Directory.CreateDirectory(bundled);
    string hash=ImageCatalog.Hash(json),indexUrl="image-indexes/"+hash+".json";
    var handler=new MockHttp();handler.Files[indexUrl]=Encoding.UTF8.GetBytes(json);handler.Files[catalog.Entries[0].File]=seed;
    using var client=new HttpClient(handler);
    var selected=await ImageIndexCache.PrepareAsync(client,"https://example.test/ko",bundled,cache,hash,default);
    Check(selected.Entries.Count==320&&handler.Calls.Count==1,"Index preparation downloaded payloads");
    using(var store=new ImagePayloadStore(selected,client,"https://example.test/ko",bundled,cache))
    {
        await Task.Delay(30);Check(handler.Calls.Count==1,"Store eagerly downloaded all images");
        var a=store.GetAsync(catalog.Entries[0].Key);var b=store.GetAsync(catalog.Entries[1].Key);
        Check((await a).SequenceEqual(seed)&&(await b).SequenceEqual(seed),"Alias payload unavailable");
        Check(handler.Calls[catalog.Entries[0].File]==1,"Two aliases fetched the PNG twice");
        await store.PrefetchAsync(default);Check(handler.Calls[catalog.Entries[0].File]==1,"Prefetch ignored verified memory cache");
    }
    var failed=await ImageIndexCache.PrepareAsync(client,"https://example.test/ko",bundled,cache,new string('a',64),default);
    Check(failed.Entries.Count==320,"Bad new metadata discarded last good index");
    Check(await ImageIndexCache.PrepareAsync(client,null,bundled,cache,null,default)==null,"Removed index pointer reactivated stale index");
    string cachedIndex=Path.Combine(cache,"indexes",hash+".json");File.WriteAllText(cachedIndex,"corrupt");
    Directory.CreateDirectory(Path.Combine(bundled,"image-indexes"));File.WriteAllText(Path.Combine(bundled,indexUrl),json);
    Check(await ImageIndexCache.PrepareAsync(client,null,bundled,cache,hash,default)!=null,"Bundled index did not repair corrupt cache");
    Check(ImageCatalog.Hash(File.ReadAllText(cachedIndex))==hash,"Corrupt cached index not replaced");

    var many=new ImageCatalog{Schema="gc-images-v2",Entries=new(),Prefetch=new()};
    for(int i=0;i<160;i++){byte[] raw=Png(i+10);var e=Entry("parallel-"+i,raw);many.Entries.Add(e);handler.Files[e.File]=raw;}
    handler.Block=true;
    using(var store=new ImagePayloadStore(many,client,"https://example.test/ko",bundled,Path.Combine(root,"parallel")))
    {
        var tasks=many.Entries.Select(e=>store.GetAsync(e.Key)).ToArray();
        await WaitUntil(()=>handler.Active>=4);
        Check(store.PeakDownloads==4&&store.PendingCount<=132,"Concurrency/pending queue unbounded");
        store.Dispose();await Task.WhenAll(tasks);
        Check(store.BufferedBytes==0,"Disposed payload store retained buffers");
    }
    handler.Block=false;
    using(var store=new ImagePayloadStore(many,client,"https://example.test/ko",bundled,Path.Combine(root,"toggle")))
    {
        handler.Block=true;var pending=store.GetAsync(many.Entries[15].Key);
        await WaitUntil(()=>store.PendingCount==1);store.SetEnabled(false);
        Check(await pending==null,"Disabling images did not cancel active work");
        Check(await store.GetAsync(many.Entries[16].Key)==null,"Disabled store queued a new request");
        handler.Block=false;store.SetEnabled(true);
        Check(await store.GetAsync(many.Entries[15].Key)!=null,"Reenabled store inherited cancellation/cooldown");
    }
    string lru=Path.Combine(root,"lru");
    using(var store=new ImagePayloadStore(many,client,"https://example.test/ko",bundled,lru,memoryLimit:80,diskLimit:80))
    {
        for(int i=0;i<3;i++)Check(await store.GetAsync(many.Entries[i].Key)!=null,"Small-budget payload failed");
        Check(store.BufferedBytes<=80&&!store.TryGet(many.Entries[0].Key,out _),"Compressed memory eviction failed");
        Check(Directory.GetFiles(Path.Combine(lru,"png")).Sum(f=>new FileInfo(f).Length)<=80,"Managed disk budget exceeded");
        Check(File.Exists(Path.Combine(bundled,indexUrl)),"Managed eviction changed bundled data");
    }
    var bad=many.Entries[8];handler.Files[bad.File]=Png(9999);
    using(var store=new ImagePayloadStore(many,client,"https://example.test/ko",bundled,Path.Combine(root,"bad")))
    {
        Check(await store.GetAsync(bad.Key)==null,"Corrupt payload accepted");
        int calls=handler.Calls[bad.File];for(int i=0;i<10;i++)store.Request(bad.Key);
        await Task.Delay(50);Check(handler.Calls[bad.File]==calls,"Failure cooldown caused request storm");
        Check(!Directory.Exists(Path.Combine(root,"bad","png"))||Directory.GetFiles(Path.Combine(root,"bad","png")).Length==0,"Corrupt payload published");
    }
    using(var store=new ImagePayloadStore(many,client,"https://example.test/ko",bundled,Path.Combine(root,"caller-cancel")))
    {
        using var stop=new CancellationTokenSource(5);
        Task<byte[]> cancelled=store.GetAsync(many.Entries[12].Key,stop.Token),other=store.GetAsync(many.Entries[12].Key);
        try{await cancelled;throw new Exception("Caller cancellation ignored");}catch(OperationCanceledException){}
        Check(await other!=null,"One cancelled waiter cancelled shared work");
    }
    // A v1 catalog still has its original 256-target boundary.
    var old=new ImageCatalog{Schema="gc-images-v1",Entries=many.Entries.Take(1).ToList()};
    while(old.Entries.Count<257)old.Entries.Add(Entry("old-"+old.Entries.Count,seed));
    try{ImageCatalog.Parse(JsonSerializer.Serialize(old));throw new Exception("Legacy 257-target input accepted");}catch(FormatException){}
    Console.WriteLine("PASS: >256 targets, >128KiB metadata, metadata-only startup, on-demand alias dedup, last-good index, corrupt-cache repair, bounded workers/queue/memory/disk, cancellation, integrity and cooldown; legacy cap retained");
}
finally
{
    // Workers may still be completing cancellation; wait briefly before fixture cleanup.
    await Task.Delay(100);Directory.Delete(root,true);
}

sealed class MockHttp:HttpMessageHandler
{
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte[]> Files=new();
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string,int> Calls=new();
    public volatile bool Block;public int Active;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        string path=request.RequestUri!.AbsolutePath.Replace("/ko/","");Calls.AddOrUpdate(path,1,(_,n)=>n+1);
        Interlocked.Increment(ref Active);
        try
        {
            while(Block)await Task.Delay(10,token);
            await Task.Delay(40,token);
            return Files.TryGetValue(path,out var bytes)?new(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)}:new(HttpStatusCode.NotFound);
        }
        finally{Interlocked.Decrement(ref Active);}
    }
}
namespace GCMod.Services{public static class Logger{public static void Info(string s){}public static void Warn(string s){Console.WriteLine("WARN: "+s);}}}
