using System;

namespace GCCanvas;

internal sealed class LanguageToastMotion
{
    private const float HiddenY = 76f, VisibleY = -16f;
    private const float SlideIn = .22f, Hold = 1.2f, SlideOut = .20f;
    private enum Phase { Hidden, Entering, Holding, Leaving }
    private Phase _phase;
    private float _startY, _elapsed, _duration, _until;
    public float Y { get; private set; } = HiddenY;

    public void Show(float now)
    {
        if (_phase == Phase.Entering) return;
        if (_phase == Phase.Holding || Y == VisibleY)
        {
            _phase = Phase.Holding;
            _until = now + Hold;
            return;
        }
        _startY = Y;
        _duration = SlideIn * ((_startY - VisibleY) / (HiddenY - VisibleY));
        _elapsed = 0;
        _phase = Phase.Entering;
    }

    public bool Tick(float now, float delta)
    {
        if (_phase == Phase.Hidden) return false;
        if (_phase == Phase.Holding)
        {
            if (now < _until) return true;
            _phase = Phase.Leaving;
            _elapsed = 0;
        }
        _elapsed += Math.Clamp(delta, 0f, .05f);
        if (_phase == Phase.Entering)
        {
            float remaining = 1f - Math.Min(1f, _elapsed / _duration);
            Y = VisibleY + (_startY - VisibleY) * remaining * remaining * remaining;
            if (_elapsed >= _duration)
            {
                _phase = Phase.Holding;
                _until = now + Hold;
            }
            return true;
        }
        float t = Math.Min(1f, _elapsed / SlideOut);
        Y = VisibleY + (HiddenY - VisibleY) * t * t * t;
        if (_elapsed < SlideOut) return true;
        _phase = Phase.Hidden;
        return false;
    }
}
