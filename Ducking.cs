namespace Hush;

// Monotonic time, in milliseconds. A continuous quiet interval is needed for release.
internal sealed class Ducking
{
    private long? since;
    private double startLevel = 1, target = 1;
    private long start;
    private double duration;
    public bool Active { get; private set; }
    public double Level { get; private set; } = 1;
    public bool Fading => Level != target;

    public void Detect(long now, bool enabled, bool signal, double attackDelay, double releaseDelay)
    {
        if (!enabled) Active = false;
        if (!enabled || signal == Active) { since = null; return; }
        since ??= now;
        if (now - since.Value >= 1000 * (signal ? attackDelay : releaseDelay))
        {
            Active = signal;
            since = null;
        }
    }

    public double Fade(long now, double goal, double down, double up)
    {
        if (goal != target)
        {
            start = now;
            startLevel = Level;
            target = goal;
            duration = (goal < Level ? down : up) * 1000;
        }
        double t = duration <= 0 ? 1 : Math.Clamp((now - start) / duration, 0, 1);
        Level = t == 1 ? target : startLevel + (target - startLevel) * t * t * (3 - 2 * t);
        return Level;
    }
}
