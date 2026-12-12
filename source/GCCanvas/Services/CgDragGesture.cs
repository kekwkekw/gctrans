namespace GCCanvas.Services;

// Pointer callbacks and Update have no fixed relative order. Keep a release
// suppression window and sample the final pointer position in either path.
internal sealed class CgDragGesture
{
    private const float ThresholdSquared = 36f;
    private float startX, startY;
    private int suppressThrough = -1;
    public bool Active { get; private set; }
    public bool Moved { get; private set; }
    public static bool IsDrag(float fromX, float fromY, float toX, float toY)
    {
        float dx = toX - fromX, dy = toY - fromY;
        return dx * dx + dy * dy >= ThresholdSquared;
    }
    public void Begin(float x, float y)
    { suppressThrough = -1; startX = x; startY = y; Active = true; Moved = false; }
    public bool Observe(float x, float y)
    {
        if (!Active) return false;
        if (IsDrag(startX, startY, x, y)) Moved = true;
        return Moved;
    }
    public void Release(float x, float y, int frame)
    {
        if (Observe(x, y)) suppressThrough = System.Math.Max(suppressThrough, frame + 2);
        Active = false;
    }
    public bool BlockRelease(float x, float y, int frame)
    {
        if (Observe(x, y))
        {
            suppressThrough = System.Math.Max(suppressThrough, frame + 2);
            return true;
        }
        return frame <= suppressThrough;
    }
    public void Cancel() { Active = false; Moved = false; }
    public void Reset() { Cancel(); suppressThrough = -1; }
}


// Native code can reach the same handler twice per frame. Both reads are
// consumed; the second must not apply a second step or open the log.
internal sealed class WheelGesture
{
    private int last = -1;
    internal void Reset() => last = -1;
    internal float Consume(int frame, ref float axis)
    {
        float value = axis;
        axis = 0f;
        if (frame == last || value == 0f) return 0f;
        last = frame;
        return value;
    }
}
