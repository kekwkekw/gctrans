using System;

namespace GCCanvas.Services;

/// <summary>
/// Pure C# state machine governing Android runtime receipt delivery,
/// timeout handling, retry accounting, and CDN state transitions.
/// Owned by <see cref="ReceiptBridge"/> and directly tested offline.
/// </summary>
internal sealed class ReceiptQueue(string version, string moduleId)
{
    internal const int MaxRetries = 3;
    internal const int RetryCooldownFrames = 180;
    internal const long QueueTimeoutMs = 15_000;

    private readonly string _version = version ?? throw new ArgumentNullException(nameof(version));
    private readonly string _moduleId = moduleId ?? throw new ArgumentNullException(nameof(moduleId));

    private volatile string _cdnState = "pending";
    private string _initState;
    private string _desiredPayload;
    private string _desiredCdn;
    private string _desiredInit;
    private string _queuedPayload;
    private long _queuedSinceMs;
    private string _acknowledgedPayload;
    private int _failures;
    private int _cooldown;

    internal string DesiredPayload => _desiredPayload;
    internal string QueuedPayload => _queuedPayload;
    internal string AcknowledgedPayload => _acknowledgedPayload;
    internal int Failures => _failures;
    internal int Cooldown => _cooldown;

    internal void SetCdnState(string cdnState) => _cdnState = cdnState ?? "pending";

    internal void Initialized(
        bool success,
        long nowMs,
        Func<string, bool> invokeReport,
        Func<string, string> pollStatus)
    {
        _initState = success ? "ready" : "failed";
        _cooldown = 0;
        Tick(nowMs, invokeReport, pollStatus);
    }

    internal void Tick(
        long nowMs,
        Func<string, bool> invokeReport,
        Func<string, string> pollStatus)
    {
        string init = _initState;
        if (init == null)
            return;

        string cdn = _cdnState;
        if (_desiredPayload == null || _desiredInit != init || _desiredCdn != cdn)
        {
            _desiredInit = init;
            _desiredCdn = cdn;
            _desiredPayload = $"{_version}|{_moduleId}|{init}|{cdn}";
            // Reset retry budget whenever the desired state transitions.
            _failures = 0;
            _cooldown = 0;
        }

        string desired = _desiredPayload;
        // Java keeps a single lastState. Finish the outstanding report before
        // sending an updated CDN state, even if desired has changed twice.
        if (_queuedPayload != null)
        {
            PollStatus(_queuedPayload, nowMs, pollStatus);
            return;
        }
        if (desired == _acknowledgedPayload)
            return;

        if (_failures >= MaxRetries)
            return;
        if (_cooldown > 0)
        {
            _cooldown--;
            return;
        }

        if (invokeReport(desired))
        {
            _queuedPayload = desired;
            _queuedSinceMs = nowMs;
        }
        else
        {
            RecordRetryableFailure(desired, "invoke-failed");
        }
    }

    internal void Shutdown()
    {
        _cdnState = "pending";
        _initState = null;
        _desiredPayload = null;
        _desiredCdn = null;
        _desiredInit = null;
        _queuedPayload = null;
        _queuedSinceMs = 0;
        _acknowledgedPayload = null;
        _failures = 0;
        _cooldown = 0;
    }

    private void RecordRetryableFailure(string failedPayload, string detail)
    {
        _queuedPayload = null;
        _queuedSinceMs = 0;
        // Only charge retries and cooldown to the payload that actually failed.
        // If CDN state already advanced while an older payload was in flight,
        // the replacement payload keeps its full retry budget without delay.
        if (failedPayload == _desiredPayload)
        {
            _failures++;
            _cooldown = RetryCooldownFrames;
            Logger.Warn($"[GCCanvas] RuntimeReceipt retryable failure ({_failures}/{MaxRetries}): {detail}");
        }
        else
        {
            Logger.Warn($"[GCCanvas] Superseded RuntimeReceipt failure ignored ({detail}); advancing to latest state");
        }
    }

    private void PollStatus(string queued, long nowMs, Func<string, string> pollStatus)
    {
        string state = pollStatus(queued);
        if (state == null)
        {
            if (nowMs - _queuedSinceMs >= QueueTimeoutMs)
                RecordRetryableFailure(queued, "jni-frame-unavailable-timeout");
            return;
        }

        if (state == "acknowledged|" + queued)
        {
            _acknowledgedPayload = queued;
            _queuedPayload = null;
            _queuedSinceMs = 0;
            if (queued == _desiredPayload)
                _failures = 0;
            Logger.Info($"[GCCanvas] RuntimeReceipt acknowledged ({queued})");
        }
        else if (state.StartsWith("retryable_failure|" + queued + "|", StringComparison.Ordinal))
        {
            RecordRetryableFailure(queued, state);
        }
        else if (state == "queued|" + queued ||
                 state.StartsWith("acknowledged|", StringComparison.Ordinal) ||
                 state.StartsWith("retryable_failure|", StringComparison.Ordinal))
        {
            // Either our queued request is still in flight or a stale completion for
            // an older payload appeared; keep waiting until our payload completes or times out.
            if (nowMs - _queuedSinceMs >= QueueTimeoutMs)
                RecordRetryableFailure(queued, "queue-timeout");
        }
        else
        {
            RecordRetryableFailure(queued, "unexpected-state:" + state);
        }
    }
}
