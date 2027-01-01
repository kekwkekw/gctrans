using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace GCCanvas.Services;

// No Unity calls. UI callbacks only consult memory and enqueue bounded work.
public sealed class ImagePayloadStore : IDisposable
{
    private sealed class Payload { public byte[] Bytes; public long Used; }
    private sealed class Work
    {
        public ImageEntry Entry;
        public CancellationTokenSource Cancellation;
        public TaskCompletionSource<byte[]> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private readonly object _gate = new();
    private readonly Dictionary<string, ImageEntry> _entries;
    private readonly Dictionary<string, Payload> _memory = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Work> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _offlineMissing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _retryAfter = new(StringComparer.Ordinal);
    internal Func<long> TickMilliseconds { get; init; } = () => Environment.TickCount64;
    private readonly Channel<Work> _queue = Channel.CreateBounded<Work>(new BoundedChannelOptions(128)
    { FullMode = BoundedChannelFullMode.Wait, SingleReader = false, SingleWriter = false });
    private readonly SemaphoreSlim _diskGate = new(1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly HttpClient _client;
    private readonly string _remote, _bundled, _cache;
    private readonly long _memoryLimit, _diskLimit;
    private readonly Task[] _workers;
    private long _memoryBytes, _clock;
    private int _active, _peak, _disposed, _enabled = 1;
    public ImageCatalog Catalog { get; }
    public long BufferedBytes { get { lock (_gate) return _memoryBytes; } }
    public int PendingCount { get { lock (_gate) return _pending.Count; } }
    public int PeakDownloads => Volatile.Read(ref _peak);
    public IReadOnlyDictionary<string, ImageEntry> Entries => _entries;

    public ImagePayloadStore(ImageCatalog catalog, HttpClient client, string remoteRoot, string bundledRoot,
        string cacheRoot, long memoryLimit = 16 * 1024 * 1024, long diskLimit = (1024L - 8) * 1024 * 1024)
    {
        Catalog = catalog; _client = client; _remote = remoteRoot; _bundled = bundledRoot; _cache = cacheRoot;
        _memoryLimit = memoryLimit; _diskLimit = diskLimit;
        _entries = catalog.Entries.ToDictionary(e => e.Key, StringComparer.Ordinal);
        _workers = Enumerable.Range(0, 4).Select(_ => Task.Run(WorkerAsync)).ToArray();
    }

    // Presentation thread only. Never log arbitrary native names or URL components.
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);
    internal static bool Numbered(string name, string prefix)
    {
        if (string.IsNullOrEmpty(name) || !name.StartsWith(prefix, StringComparison.Ordinal) ||
            name.Length <= prefix.Length || name.Length > prefix.Length + 12) return false;
        foreach (char c in name.AsSpan(prefix.Length)) if (c < '0' || c > '9') return false;
        return true;
    }

    internal bool Registered(string key, string name)
    {
        if (_entries.ContainsKey(key)) return true;
        if (Numbered(name, "mpb") || Numbered(name, "apl") ||
            Numbered(name, "ebs") || Numbered(name, "gacha_step_up_top"))
            ReportOnce("Unregistered " + key);
        return false;
    }

    internal void ReportOnce(string reason)
    {
        if (_reported.Count < 64 && _reported.Add(reason))
            Logger.Info("[ImagePatch] " + reason);
    }

    public bool TryGet(string key, out byte[] bytes)
    {
        bytes = null;
        if (!_entries.TryGetValue(key, out var entry)) return false;
        lock (_gate)
        {
            if (!_memory.TryGetValue(entry.File, out var payload)) return false;
            payload.Used = ++_clock; bytes = payload.Bytes; return true;
        }
    }

    public bool Request(string key) => Queue(key) != null;

    private Work Queue(string key)
    {
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _enabled) == 0 || !_entries.TryGetValue(key, out var entry)) return null;
        lock (_gate)
        {
            if (_pending.TryGetValue(entry.File, out var work)) return work;
            if (_memory.ContainsKey(entry.File) || (_retryAfter.TryGetValue(entry.File, out var retry) && retry > TickMilliseconds())) return null;
            work = new Work { Entry = entry, Cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token) };
            _pending.Add(entry.File, work);
            if (_queue.Writer.TryWrite(work)) return work;
            _pending.Remove(entry.File); work.Cancellation.Dispose(); return null;
        }
    }

    public async Task<byte[]> GetAsync(string key, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (TryGet(key, out var bytes)) return bytes;
        var work = Queue(key);
        if (work == null) return TryGet(key, out bytes) ? bytes : null;
        return await work.Completion.Task.WaitAsync(token).ConfigureAwait(false);
    }

    public async Task PrefetchAsync(CancellationToken token)
    {
        await Task.WhenAll((Catalog.Prefetch ?? new List<string>()).Select(k => GetAsync(k, token))).ConfigureAwait(false);
    }

    public void SetEnabled(bool enabled)
    {
        if (Interlocked.Exchange(ref _enabled, enabled ? 1 : 0) == (enabled ? 1 : 0) || enabled) return;
        Work[] pending; lock (_gate) pending = _pending.Values.ToArray();
        foreach (var work in pending)
            try { work.Cancellation.Cancel(); } catch (ObjectDisposedException) { }
    }

    private async Task WorkerAsync()
    {
        try
        {
            await foreach (var work in _queue.Reader.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
            {
                byte[] bytes = null;
                var token = work.Cancellation.Token;
                try
                {
                    token.ThrowIfCancellationRequested();
                    var e = work.Entry;
                    bytes = await ReadPayloadAsync(Path.Combine(_bundled, e.File.Replace('/', Path.DirectorySeparatorChar)), e, token).ConfigureAwait(false);
                    string path = Path.Combine(_cache, "png", e.Sha256 + ".png");
                    if (bytes == null) bytes = await ReadPayloadAsync(path, e, token).ConfigureAwait(false);
                    if (bytes == null && _remote != null)
                    {
                        int active = Interlocked.Increment(ref _active); int previous;
                        do { previous = _peak; } while (active > previous && Interlocked.CompareExchange(ref _peak, active, previous) != previous);
                        try { bytes = await ImageCache.Download(_client, _remote + "/" + e.File, e.Bytes, token).ConfigureAwait(false); }
                        finally { Interlocked.Decrement(ref _active); }
                        if (!e.Matches(bytes)) throw new FormatException("Image payload mismatch: " + e.Key);
                        try { await SavePayloadAsync(path, e, bytes, token).ConfigureAwait(false); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        { Logger.Warn("Using verified image in memory: " + ex.Message); }
                    }
                    if (bytes != null)
                    {
                        lock (_gate)
                        {
                            if (Volatile.Read(ref _disposed) == 0 && !token.IsCancellationRequested && bytes.Length <= _memoryLimit)
                            {
                                while (_memoryBytes + bytes.Length > _memoryLimit && _memory.Count > 0)
                                {
                                    var old = _memory.OrderBy(p => p.Value.Used).First();
                                    _memoryBytes -= old.Value.Bytes.Length; _memory.Remove(old.Key);
                                }
                                _memory[e.File] = new Payload { Bytes = bytes, Used = ++_clock }; _memoryBytes += bytes.Length;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { bytes = null; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is HttpRequestException ||
                    ex is FormatException || ex is OperationCanceledException || ex is ObjectDisposedException)
                { bytes = null; Logger.Warn("Image stays original: " + work.Entry.Key + ": " + ex.Message); }
                finally
                {
                    bool missing = false;
                    lock (_gate)
                    {
                        _pending.Remove(work.Entry.File);
                        if (bytes == null && !token.IsCancellationRequested)
                        {
                            _retryAfter[work.Entry.File] = TickMilliseconds() + 30_000;
                            missing = _remote == null && _offlineMissing.Count < 64 && _offlineMissing.Add(work.Entry.File);
                        }
                    }
                    if (missing) Logger.Info("[ImagePatch] Offline payload unavailable " + work.Entry.Sha256);
                    if (token.IsCancellationRequested) bytes = null;
                    work.Completion.TrySetResult(bytes);
                    work.Cancellation.Dispose();
                }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        finally
        {
            lock (_gate) foreach (var work in _pending.Values) work.Completion.TrySetResult(null);
        }
    }

    private async Task<byte[]> ReadPayloadAsync(string path, ImageEntry entry, CancellationToken token)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != entry.Bytes) return null;
        byte[] raw = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
        if (!entry.Matches(raw)) return null;
        // Bundled files are never touched; only managed cache timestamps are LRU metadata.
        if (path.StartsWith(Path.Combine(_cache, "png") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Logger.Warn("Image cache timestamp unavailable: " + ex.Message); }
        }
        return raw;
    }

    private async Task SavePayloadAsync(string path, ImageEntry entry, byte[] raw, CancellationToken token)
    {
        await _diskGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            string folder = Path.Combine(_cache, "png"); Directory.CreateDirectory(folder);
            var files = new DirectoryInfo(folder).GetFiles("*.png").Where(f =>
                f.Name.Length == 68 && EditionFormat.IsHash(Path.GetFileNameWithoutExtension(f.Name))).OrderBy(f => f.LastWriteTimeUtc).ToArray();
            long total = files.Sum(f => f.Length) - (File.Exists(path) ? new FileInfo(path).Length : 0); HashSet<string> protectedHashes;
            lock (_gate) protectedHashes = _pending.Values.Select(w => w.Entry.Sha256).ToHashSet(StringComparer.Ordinal);
            foreach (var old in files)
            {
                if (total + raw.Length <= _diskLimit) break;
                if (protectedHashes.Contains(Path.GetFileNameWithoutExtension(old.Name))) continue;
                long size = old.Length; old.Delete(); total -= size;
            }
            if (total + raw.Length > _diskLimit) throw new IOException("Managed image cache budget is full");
            await ImageCache.Save(path, raw, token).ConfigureAwait(false);
        }
        finally { _diskGate.Release(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _queue.Writer.TryComplete(); _lifetime.Cancel();
        lock (_gate)
        {
            while (_queue.Reader.TryRead(out var queued))
            {
                _pending.Remove(queued.Entry.File); queued.Completion.TrySetResult(null); queued.Cancellation.Dispose();
            }
            foreach (var work in _pending.Values) work.Completion.TrySetResult(null);
            _memory.Clear(); _memoryBytes = 0;
        }
        // Workers observe cancellation before the shared HttpClient is disposed.
    }
}
