using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GCCanvas.Services;

public sealed class TranslationCache
{
    private readonly HttpClient _client;
    private readonly string _data, _cache;
    private readonly bool _personal, _preview;
    private readonly long _imageDiskLimit;
    private Edition _edition;
    private Dictionary<string,DataFile> _files;
    private readonly ConcurrentDictionary<string, Dictionary<string,string>> _stories = new();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int MaxInventory = 8 * 1024 * 1024;
    public ImagePayloadStore ImageStore { get; private set; }
    public Dictionary<string, string> Names { get; private set; }
    public Dictionary<string, string> Ui { get; private set; }
    public Dictionary<string, Dictionary<string, Dictionary<string,string>>> Master { get; private set; }
    internal string Root { get; }
    internal string Language => "ko";
    internal string Identity => _edition.Digest;
    internal string Commit => _edition.Commit;
    internal long Sequence => _edition.Sequence;
    // Set only after verification and active.json selection, including manual redirects.
    internal byte[] SelectedRemotePointer { get; private set; }
    internal bool RetryUpdate { get; private set; }
    internal Version RequiredRuntime { get; private set; }
    internal bool Online { get; }
    private string Remote => Online ? _edition.Source : null;

    public TranslationCache(string mode, string root, string language, HttpClient client, string cache, bool personal = false,
        long imageDiskLimit = (1024L - 8) * 1024 * 1024)
    {
        if (language != "ko" || !Path.IsPathFullyQualified(root))
            throw new ArgumentException("Expected Korean data and an absolute root");
        Root = root;
        _data = Path.Combine(root,Language);
        _personal = personal;
        _imageDiskLimit = imageDiskLimit;
        _preview = mode == "preview" && !personal;
        Online = !personal && string.Equals("stable",mode,StringComparison.OrdinalIgnoreCase);
        _client = client;
        _cache = Path.Combine(cache,Language,personal ? "personal" : "stable");
    }

    private static byte[] Read(string path, int max)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > max) return null;
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static T Decode<T>(byte[] raw) where T:class =>
        JsonSerializer.Deserialize<T>(raw.AsSpan(raw.Length >= 3 && raw[0]==0xef && raw[1]==0xbb && raw[2]==0xbf ? 3 : 0)) ?? throw new InvalidDataException("Null JSON");

    private string Blob(string hash) => Path.Combine(_cache,"objects",hash);
    private byte[] Local(string path, DataFile file)
    {
        var bytes = Read(Path.Combine(_data,path),file.Size);
        if (file.Matches(bytes)) return bytes;
        if (_personal) return null;
        bytes = Read(Blob(file.Digest),file.Size);
        return file.Matches(bytes) ? bytes : null;
    }

    private async Task<byte[]> Payload(string path, DataFile file, bool fetch, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var raw = Local(path,file);
        if (raw != null) return raw;
        if (!fetch || Remote == null)
        {
            Logger.Warn($"[Edition] {_edition.Sequence} missing or corrupt: {path}");
            throw new InvalidDataException("Missing verified " + path);
        }
        raw = await ImageCache.Download(_client, Remote + "/" + path, file.Size, ct).ConfigureAwait(false);
        if (!file.Matches(raw))
        {
            Logger.Warn($"[Edition] {_edition.Sequence} payload mismatch: {path}");
            throw new InvalidDataException("Payload mismatch: " + path);
        }
        await ImageCache.Save(Blob(file.Digest),raw,ct).ConfigureAwait(false);
        return raw;
    }

    // Never include arbitrary exception text, absolute paths or request URLs in diagnostics.
    private static string Failure(Exception error)
    {
        if (error is HttpRequestException || error is OperationCanceledException)
            return "network / 네트워크 연결을 확인해 주세요.";
        if (error is UnauthorizedAccessException || error is IOException)
            return "storage / 파일 권한과 저장 공간을 확인해 주세요.";
        if (error is JsonException) return "번역 JSON 형식 오류";
        if (error is InvalidDataException && error.Message.StartsWith("Missing verified ", StringComparison.Ordinal))
            return "검증된 번역 파일 없음 / 파일을 복구해 주세요.";
        if (error is InvalidDataException && error.Message.StartsWith("Payload mismatch: ", StringComparison.Ordinal))
            return "다운로드한 번역 파일 해시 불일치";
        if (error is InvalidDataException && (error.Message == "Inventory hash" ||
            error.Message == "No matching inventory" || error.Message == "Empty or invalid dictionary"))
            return error.Message;
        return error.GetType().Name;
    }

    private async Task Prepare(Edition edition, bool fetch, CancellationToken ct)
    {
        if (edition.Minimum > Version.Parse(MyPluginInfo.PLUGIN_VERSION))
            throw new NotSupportedException("Requires GCCanvas " + edition.Minimum);
        _edition = edition;
        var listing = Read(Path.Combine(_data,"inventory.json"),MaxInventory);
        if (listing == null || EditionFormat.Hash(listing) != edition.Digest)
        {
            listing = _personal ? null : Read(Blob(edition.Digest),MaxInventory);
            if (listing == null || EditionFormat.Hash(listing) != edition.Digest)
            {
                if (!fetch || !Online) throw new InvalidDataException("No matching inventory");
                listing = await ImageCache.Download(_client, MyPluginInfo.Channel + "/inventories/" +
                    edition.Digest + ".json",MaxInventory,ct).ConfigureAwait(false);
                if (EditionFormat.Hash(listing) != edition.Digest) throw new InvalidDataException("Inventory hash");
                await ImageCache.Save(Blob(edition.Digest),listing,ct).ConfigureAwait(false);
            }
        }
        var files = EditionFormat.Inventory(listing, out var index);
        async Task<T> DictionaryFile<T>(string path) where T:class
        {
            try { return Decode<T>(await Payload(path, files[path], fetch, ct).ConfigureAwait(false)); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Logger.Warn($"[Edition] {edition.Sequence} {path}: {Failure(ex)}");
                throw;
            }
        }
        var names = await DictionaryFile<Dictionary<string,string>>("names.json");
        var ui = await DictionaryFile<Dictionary<string,string>>("ui.json");
        var master = await DictionaryFile<Dictionary<string,Dictionary<string,Dictionary<string,string>>>>("master.json");
        if (names.Count == 0 || ui.Count == 0 || master.Count == 0 || master.Values.Any(t=>t == null || t.Values.Any(f=>f == null)))
            throw new InvalidDataException("Empty or invalid dictionary");
        var catalog = ImageCatalog.ParseIndex(Utf8.GetString(await Payload(index,files[index],fetch,ct)));
        EditionFormat.Validate(catalog,files);
        ct.ThrowIfCancellationRequested();
        ImageStore = new ImagePayloadStore(catalog,_client,Remote,_data,Path.Combine(_cache,"images"),diskLimit: _imageDiskLimit);
        Names = names;
        Master = master;
        Ui = ui;
        _files = files;
    }

    // A user's loose 7.x directory is read-only. Never fill gaps with another edition.
    private void LoadPersonal()
    {
        if (!Directory.Exists(_data)) throw new DirectoryNotFoundException("Missing personal ko folder");
        T Optional<T>(string name) where T:class,new()
        {
            string path = Path.Combine(_data,name);
            if (!File.Exists(path)) return new T();
            var bytes = Read(path,32 * 1024 * 1024) ?? throw new InvalidDataException(name);
            return Decode<T>(bytes);
        }
        Names = Optional<Dictionary<string,string>>("names.json");
        Ui = Optional<Dictionary<string,string>>("ui.json");
        Master = Optional<Dictionary<string,Dictionary<string,Dictionary<string,string>>>>("master.json");
        _edition = new Edition(0,new string('0',40),"personal-" + Guid.NewGuid().ToString("N"),new Version(1,0,0));
        try
        {
            var dir = Path.Combine(_data,"image-indexes");
            var indexes = Directory.Exists(dir) ? Directory.GetFiles(dir,"*.json") : Array.Empty<string>();
            var index = indexes.Length == 1 ? indexes[0] : Path.Combine(_data,"images.json");
            if (!File.Exists(index)) return;
            var text = Utf8.GetString(Read(index,ImageCatalog.IndexMaxBytes) ?? throw new InvalidDataException()).TrimStart('\uFEFF');
            var catalog = indexes.Length == 1 ? ImageCatalog.ParseIndex(text) : ImageCatalog.Parse(text);
            ImageStore = new ImagePayloadStore(catalog,_client,null,_data,Path.Combine(_cache,"images"),diskLimit: _imageDiskLimit);
        }
        catch (Exception ex) { Logger.Warn("[Edition] personal images unavailable: " + ex.GetType().Name); }
    }

    public async Task PrepareStartupAsync(CancellationToken token, bool localOnly = false)
    {
        SelectedRemotePointer = null;
        token.ThrowIfCancellationRequested();
        if (_personal && !File.Exists(Path.Combine(_data,"edition.json")))
        {
            LoadPersonal();
            return;
        }
        // Keep previous metadata even if one file in the newest edition later becomes unreadable.
        var selected = Path.Combine(_cache,"active.json");
        var previous = Path.Combine(_cache,"previous.json");
        var candidates = new List<(Edition edition, byte[] raw, bool remote)>();
        var failures = new HashSet<string>();
        void Consider(byte[] raw, bool published)
        {
            if (raw == null) return;
            try
            {
                var parsed = EditionFormat.Parse(raw,published);
                if (candidates.Any(x=>x.edition.Sequence==parsed.Sequence && x.edition!=parsed))
                    throw new InvalidDataException("Conflicting edition number");
                candidates.Add((parsed,raw,false));
            }
            catch (Exception e) { Logger.Warn("[Edition] invalid local pointer: " + e.GetType().Name); }
        }
        Consider(Read(Path.Combine(_data,"edition.json"),4096),false);
        if (!_personal)
        {
            Consider(Read(selected,4096),true);
            Consider(Read(previous,4096),true);
        }
        RetryUpdate = false;
        RequiredRuntime = null;
        if (Online && !localOnly)
        {
            try
            {
                var raw = await ImageCache.Download(_client, MyPluginInfo.Channel + "/v1/ko.json",4096,token);
                var remote = EditionFormat.Parse(raw,true);
                var high = candidates.OrderByDescending(x=>x.edition.Sequence).FirstOrDefault().edition;
                if (high == null || remote.Sequence > high.Sequence || remote == high)
                {
                    if (remote.Minimum > Version.Parse(MyPluginInfo.PLUGIN_VERSION))
                    {
                        RequiredRuntime = remote.Minimum;
                        Logger.Warn("[Edition] newer runtime required: " + remote.Minimum);
                    }
                    else candidates.Insert(0,(remote,raw,true));
                }
                else Logger.Warn("[Edition] stale or conflicting response");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception e) { RetryUpdate = true; Logger.Warn("[Edition] channel unavailable: " + Failure(e)); }
        }
        // An unpublished preview carries a sequence-zero snapshot. Never let an
        // older stable cache mask the bundle being tested or publish its pointer.
        if (RequiredRuntime != null) failures.Add("GCCanvas " + RequiredRuntime + " 이상 필요");
        if (RetryUpdate) failures.Add("온라인 채널 확인 실패");
        foreach (var item in candidates.OrderByDescending(x=>_preview && x.edition.Sequence==0)
            .ThenByDescending(x=>x.edition.Sequence).DistinctBy(x=>x.edition))
        {
            try
            {
                await Prepare(item.edition,item.remote,token).ConfigureAwait(false);
                if (item.remote)
                {
                    var prior = Read(selected,4096);
                    if (prior == null || !prior.SequenceEqual(item.raw))
                    {
                        if (prior != null && candidates.Any(c=>!c.remote && c.raw.SequenceEqual(prior)))
                            await ImageCache.Save(previous,prior,token);
                        await ImageCache.Save(selected,item.raw,token);
                    }
                    SelectedRemotePointer = item.raw;
                }
                if (!localOnly && !_personal && !_preview) PruneUnusedObjects(selected, previous);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                ImageStore?.Dispose();
                ImageStore = null;
                if (item.remote) RetryUpdate = true;
                string reason = item.edition.Minimum > Version.Parse(MyPluginInfo.PLUGIN_VERSION)
                    ? "GCCanvas " + item.edition.Minimum + " 이상 필요"
                    : (item.remote ? "온라인 판 " : "로컬 판 ") + Failure(ex);
                failures.Add(reason);
                Logger.Warn("[Edition] rejected " + item.edition.Sequence + ": " + reason);
            }
        }
        if (candidates.Count == 0) failures.Add("유효한 로컬 판 정보 없음");
        throw new InvalidDataException("No complete GCCanvas edition — " + string.Join(" / ", failures));
    }

    private void PruneUnusedObjects(string selectedPath, string previousPath)
    {
        try
        {
            string objectsDir = Path.Combine(_cache, "objects");
            if (!Directory.Exists(objectsDir)) return;
            var keep = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(_edition?.Digest)) keep.Add(_edition.Digest);
            if (_files != null)
                foreach (var entry in _files.Values) keep.Add(entry.Digest);
            void RetainPointer(string pointerPath)
            {
                var raw = Read(pointerPath, 4096);
                if (raw == null) return;
                try
                {
                    var ed = EditionFormat.Parse(raw, true);
                    keep.Add(ed.Digest);
                    var listing = Read(Path.Combine(_data, "inventory.json"), MaxInventory);
                    if (listing == null || EditionFormat.Hash(listing) != ed.Digest)
                        listing = Read(Blob(ed.Digest), MaxInventory);
                    if (listing == null || EditionFormat.Hash(listing) != ed.Digest) return;
                    foreach (var entry in EditionFormat.Inventory(listing, out _).Values)
                        keep.Add(entry.Digest);
                }
                catch { /* Ignore corrupt pointer during best-effort GC. */ }
            }
            RetainPointer(selectedPath);
            RetainPointer(previousPath);
            if (keep.Count == 0) return;
            foreach (string file in Directory.EnumerateFiles(objectsDir))
            {
                string name = Path.GetFileName(file);
                if (!EditionFormat.IsHash(name) || keep.Contains(name)) continue;
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Logger.Warn("[Edition] object GC skipped: " + ex.Message); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Logger.Warn("[Edition] object GC unavailable: " + ex.Message); }
    }

    internal Dictionary<string,string> ReadBundledStory(string id)
    {
        if (_stories.TryGetValue(id,out var known)) return known;
        string path = "novels/" + id + ".json";
        byte[] bytes;
        if (_personal && _files == null)
        {
            if (id.Length is 0 or > 16 || id.Any(c=>c<'0' || c>'9')) return null;
            bytes = Read(Path.Combine(_data,path),32 * 1024 * 1024);
        }
        else if (_files.TryGetValue(path,out var file)) bytes = Local(path,file);
        else return null;
        if (bytes == null) return null;
        try { return _stories[id] = Decode<Dictionary<string,string>>(bytes); }
        catch (Exception e) when (e is JsonException or InvalidDataException) { return null; }
    }

    // One cache belongs to one edition. Aliases of the same verified payload
    // share one operation, without serializing different stories or editions.
    private sealed class StoryRequest
    {
        internal Task<Dictionary<string,string>> Pending;
        internal long RetryAt;
    }

    private readonly ConcurrentDictionary<string, StoryRequest> _requests = new();
    internal Func<long> Now { get; init; } = () => Environment.TickCount64;
    internal CancellationToken Lifetime { private get; set; }

    internal long RetryAt(string id) =>
        _files != null && _files.TryGetValue("novels/" + id + ".json", out var file)
        && _requests.TryGetValue(file.Digest, out var request)
            ? Volatile.Read(ref request.RetryAt) : 0;

    private async Task<Dictionary<string,string>> ReadStory(string path, DataFile file, StoryRequest request)
    {
        try
        {
            var bytes = await Payload(path, file, true, Lifetime).ConfigureAwait(false);
            return Decode<Dictionary<string,string>>(bytes);
        }
        catch
        {
            // HttpClient timeouts can also surface as cancellation. Only shutdown
            // bypasses the cooldown. Unknown IDs and loose folders never get here.
            if (!Lifetime.IsCancellationRequested && Remote != null)
                Volatile.Write(ref request.RetryAt, Now() + 30000);
            throw;
        }
    }

    internal async Task<Dictionary<string,string>> LoadAsync(string type, string id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (type != "novels") return null;
        if (_personal && _files == null) return ReadBundledStory(id);
        var path = "novels/" + id + ".json";
        if (!_files.TryGetValue(path, out var file)) return null;
        if (_stories.TryGetValue(id, out var story)) return story;

        var request = _requests.GetOrAdd(file.Digest, _ => new StoryRequest());
        Task<Dictionary<string,string>> work;
        lock (request)
        {
            var previous = request.Pending;
            if (previous == null || (previous.IsCompleted && !previous.IsCompletedSuccessfully
                && Now() >= Volatile.Read(ref request.RetryAt)))
            {
                Volatile.Write(ref request.RetryAt, 0);
                request.Pending = ReadStory(path, file, request);
            }
            work = request.Pending;
        }
        // Cancelling a single waiter must not cancel other readers.
        return _stories[id] = await work.WaitAsync(token).ConfigureAwait(false);
    }
}
