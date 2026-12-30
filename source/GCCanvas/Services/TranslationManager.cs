using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GCCanvas.Services;

public sealed class TranslationManager : IDisposable
{
    private static readonly IReadOnlyDictionary<string, string> EmptyNames = new Dictionary<string, string>();

    private readonly Func<TranslationCache> _createCache;

    private TranslationSession _session;

    private bool _disposed;

    public IReadOnlyDictionary<string, string> Names => _session?.Cache.Names ?? EmptyNames;

    public int CurrentNovelId { get; private set; }

    public TranslationManager(Func<TranslationCache> createCache) => _createCache = createCache;

    public void Initialize() => Start(true);

    private readonly CancellationTokenSource _stop = new();
    private Task<TranslationSession> _opening;
    private bool _local;
    private long _retryAt;
    private Task<Dictionary<string, string>> _story;
    private Dictionary<string, string> _current;
    private long _storyRetry;
    private bool _online;
    private volatile bool _requested;
    private bool _runtimeUpdateNotified;

    private void Start(bool localOnly)
    {
        if (_disposed || _opening != null) return;
        TranslationCache cache;
        try { cache = _createCache(); }
        catch (ArgumentException ex)
        {
            _local = _online = false;
            _retryAt = 0;
            _opening = Task.FromException<TranslationSession>(ex);
            return;
        }
        var enabled = (string[])Config.MasterDataTables.Value.Clone();
        _online = cache.Online;
        _local = localOnly;
        var token = _stop.Token;
        cache.Lifetime = token;
        var current = _session;
        _opening = Task.Run(() => TranslationSession.OpenAsync(cache, enabled, localOnly, token, current), token);
    }

    public void EnsureLoaded()
    {
        if (_session == null) Start(true);
        else if (_current == null && _story == null && _storyRetry == 0 && CurrentNovelId > 0) RequestStory();
    }

    public void Tick()
    {
        if (_disposed) return;
        bool changed = false;
        if (_opening?.IsCompleted == true)
        {
            var done = _opening;
            _opening = null;
            bool next = _local && _online;
            _retryAt = 0;
            if (done.IsCompletedSuccessfully)
            {
                var ready = done.Result;
                var c = ready.Cache;
                if (c.RetryUpdate) _retryAt = Environment.TickCount64 + 60000;
                if (c.RequiredRuntime != null && !_runtimeUpdateNotified)
                {
                    _runtimeUpdateNotified = true;
                    NotificationService.Info("GCCanvas 업데이트 필요", $"최신 번역은 GCCanvas {c.RequiredRuntime} 이상이 필요합니다.");
                }
                if (_session == null || _session.Identity != ready.Identity ||
                    _session.Cache.Sequence != c.Sequence || _session.Cache.Commit != c.Commit ||
                    (_session.Cache.ImageStore == null && c.ImageStore != null))
                {
                    var previous = _session;
                    _session = ready;
                    DisplayForms.Clear();
                    GCCanvas.Patches.UiPatch.Publish(c.Ui);
                    try { GCCanvas.Patches.ImagePatch.Initialize(c.Root, c.Language, c.ImageStore); }
                    catch (Exception ex) { Logger.Warn("Image initialization failed: " + ex.Message); }
                    finally { previous?.Cache.ImageStore?.Dispose(); }
                    Logger.Info($"[Edition] sequence={c.Sequence} inventory={c.Identity} commit={c.Commit} UI={c.Ui.Count} Names={c.Names.Count} Tables={c.Master.Count}");
                    PrepareNovel(CurrentNovelId);
                    changed = true;
                }
                else c.ImageStore?.Dispose();
            }
            else
            {
                Logger.Warn("Translation edition unavailable: " + done.Exception?.GetBaseException().Message);
                if (_session == null && !next) Plugin.NotifyLoadFailure(LoadFailure.Data);
                if (_online) _retryAt = Environment.TickCount64 + 60000;
            }
            if (next) Start(false);
        }
        if (_opening == null && (_requested || (_retryAt != 0 && Environment.TickCount64 >= _retryAt)))
        {
            _requested = false;
            Start(false);
        }
        if (_story?.IsCompleted == true)
        {
            var done = _story;
            _story = null;
            if (done.IsCompletedSuccessfully && done.Result != null)
            {
                _current = done.Result;
                changed = true;
            }
            else
            {
                Logger.Warn($"[Novel] {CurrentNovelId} unavailable, preserving JP. {done.Exception?.GetBaseException().Message}");
                _storyRetry = _session.Cache.RetryAt(CurrentNovelId.ToString());
            }
        }
        if (_storyRetry != 0 && _session.Cache.Now() >= _storyRetry) RequestStory();
        if (changed) TranslationState.ApplyNow(true);
    }

    internal void Refresh() => _requested = true;

    internal string Edition => _session?.Cache.Identity;
    internal bool IsConflict(string original) => _session?.Master.IsConflict(original) == true;

    internal bool TryName(string source, out string result)
    {
        result = null;
        return _session?.Master.TryName(source, out result) == true;
    }

    internal string ResolveSkillArgument(bool activeSkill, string name) =>
        _session?.Master.ResolveSkillArgument(activeSkill, name);

    internal void RememberUltimateTitle(string main, string partner) =>
        _session?.Master.RememberUltimateTitle(main, partner);

    public bool TryForwardLookupMaster(string jp, out string ko)
    {
        ko = null;
        return _session?.Master.TryForwardLookup(jp, out ko) == true;
    }

    public bool TryField(string table, string field, string jp, out string ko)
    {
        ko = null;
        return _session?.Master.TryField(table, field, jp, out ko) == true;
    }

    public bool TryRareGetLine(int lineIndex, string sourceLine, string[] allLines, out string translated)
    {
        translated = null;
        return _session?.Master.TryRareGetLine(lineIndex, sourceLine, allLines, out translated) == true;
    }

    public bool TryGetNovelTranslation(int id, out Dictionary<string, string> dictionary)
    {
        dictionary = id == CurrentNovelId ? _current : null;
        return dictionary != null;
    }

    private void DetachStory()
    {
        // Navigation releases just this view. The cache still owns the request.
        if (_story != null)
            _ = _story.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _story = null;
    }

    public void PrepareNovel(int id)
    {
        CurrentNovelId = id;
        DetachStory();
        _current = null;
        _storyRetry = 0;
        if (id <= 0 || _session == null) return;
        // Synchronous mode only reads a verified local file; it never waits for a CDN.
        if (!Config.AsyncMode.Value) _current = _session.Cache.ReadBundledStory(id.ToString());
        if (_current == null) RequestStory();
    }

    private void RequestStory()
    {
        _storyRetry = 0;
        if (_session == null || CurrentNovelId <= 0 || _disposed) return;
        var c = _session.Cache;
        var id = CurrentNovelId.ToString();
        _storyRetry = c.RetryAt(id);
        if (_storyRetry != 0 && c.Now() < _storyRetry) return;
        _storyRetry = 0;
        var token = _stop.Token;
        _story = Task.Run(() => c.LoadAsync("novels", id, token), token);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            DetachStory();
            _stop.Cancel();
            if (_opening != null) _ = _opening.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) t.Result.Cache.ImageStore?.Dispose();
                else _ = t.Exception;
            }, TaskScheduler.Default);
            _session?.Cache.ImageStore?.Dispose();
            _session = null;
            _stop.Dispose();

        }
    }
}
