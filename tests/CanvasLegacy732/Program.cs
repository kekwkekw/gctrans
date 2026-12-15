using GCMod.Services;
using GCMod;
using System.IO.Compression;
using System.Text.Json;

static void Check(bool ok, string key)
{
    if (!ok) throw new InvalidDataException("7.3.2 mismatch: " + key);
}

var source = Path.GetFullPath(args[1]);
bool live = args.Contains("--live");
const string cdn = "https://raw.githubusercontent.com/kekwkekw/gctrans/main";
var scratch = Directory.CreateTempSubdirectory("canvas-732-");
try
{
    var local = Path.Combine(scratch.FullName, "ko");
    using (var archive = ZipFile.OpenRead(args[0]))
    {
        const string prefix = "BepInEx/plugins/GCMod/translations/ko/";
        using var config = new StreamReader(archive.GetEntry("BepInEx/config/GCMod.cfg").Open());
        Check(config.ReadToEnd().Split('\n').Any(x => x.Trim() == "CDN = " + cdn), "default CDN");
        foreach (var entry in archive.Entries.Where(x => x.FullName.StartsWith(prefix, StringComparison.Ordinal)))
        {
            if (entry.Name.Length == 0) continue;
            var path = Path.GetFullPath(Path.Combine(local, entry.FullName[prefix.Length..]));
            Check(path.StartsWith(local + Path.DirectorySeparatorChar, StringComparison.Ordinal), "archive path");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            entry.ExtractToFile(path);
        }
    }
    string Read(string key) => File.ReadAllText(Path.Combine(local, key + ".json"));
    var old = JsonSerializer.Deserialize<Manifest>(Read("manifest"));
    var expected = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(source, "manifest.json")));
    var counter = new Requests(cdn, source, live);
    using var http = new HttpClient(counter) { Timeout = TimeSpan.FromSeconds(40) };
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
    var token = timeout.Token;
    var cache = new TranslationCache(cdn, scratch.FullName, "ko", http);
    await cache.PrepareStartupAsync(token);
    Check(cache.Manifest?.Hash == expected.Hash, "remote manifest");
    Check(TranslationHash.Compute(Read("names")) == expected.Names, "names");
    Check(TranslationHash.Compute(Read("master")) == expected.Master, "master");
    string ui = Read("ui");
    Check(TranslationHash.Compute(ui) == expected.Ui, "ui");
    var actualUi = JsonSerializer.Deserialize<Dictionary<string, string>>(ui);
    var expectedUi = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(Path.Combine(source, "ui.json")));
    Check(actualUi.Count == expectedUi.Count && expectedUi.All(pair =>
        actualUi.TryGetValue(pair.Key, out var value) && value == pair.Value), "UI entries");
    string images = Read("images");
    Check(ImageCatalog.Hash(images) == expected.Images, "image hash");
    var targets = ImageCatalog.Parse(images).Entries;
    foreach (var e in targets)
        Check(e.Matches(File.ReadAllBytes(Path.Combine(local, e.File))), e.Name);
    Console.WriteLine($"PASS 7.3.2 startup ({(live ? "live" : "local")}) {expected.Hash}, names, master, {actualUi.Count} UI, {targets.Count} image targets");
    var changed = expected.Novels.Where(x => old.Novels.GetValueOrDefault(x.Key) != x.Value).ToArray();
    await Parallel.ForEachAsync(changed, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token },
        async (pair, t) => Check(await cache.LoadAsync("novels", pair.Key, t) != null, pair.Key));
    foreach (var (id, hash) in expected.Novels)
        Check(TranslationHash.Compute(Read("novels/" + id)) == hash, id);
    int added = changed.Count(x => !old.Novels.ContainsKey(x.Key));
    Console.WriteLine($"PASS {expected.Novels.Count} novels, {added} new, {changed.Length - added} modified, {counter.Count} GETs");
}
finally
{
    scratch.Delete(true);
}

sealed class Requests(string cdn, string source, bool live) : DelegatingHandler(new HttpClientHandler())
{
    public int Count;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
    {
        var prefix = cdn + "/translations/ko/";
        string url = req.RequestUri.AbsoluteUri;
        if (req.Method != HttpMethod.Get || !url.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected route");
        var key = url[prefix.Length..];
        if (key.Contains("..") || key.Contains('\\') || key.Contains(':') || key.StartsWith('/') ||
            key.StartsWith("image-indexes/")) throw new InvalidOperationException(key);
        Interlocked.Increment(ref Count);
        if (live) return base.SendAsync(req, token);
        return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(source, key))) });
    }
}
