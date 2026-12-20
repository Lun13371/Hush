using Hush;

namespace Smoke;

// Deterministic tests for the Ducking state machine.
// Time is a plain virtual clock: no Thread.Sleep, no wall-clock dependencies.
internal static class Program
{
    private static int passed;

    private static void Main()
    {
        Run("zero delays activate and release immediately", ZeroDelays);
        Run("attack and release delay boundaries, no stale timers", DelayBoundaries);
        Run("pending attack is cancelled by signal loss", CancelPendingAttack);
        Run("pending release is cancelled by signal return", CancelPendingRelease);
        Run("disabling clears ducking and pending timers", Disable);
        Run("fade curve is smoothstep and exact at boundaries", FadeCurve);
        Run("reversal mid fade uses current level and fade-up duration", FadeReversal);
        Run("zero durations and zero goal", ZeroValues);
        Run("full duck/release/recovery cycle", Recovery);
        Console.WriteLine($"PASS: {passed} deterministic ducking tests");
    }

    private static void Run(string name, Action test)
    {
        test();
        ++passed;
        Console.WriteLine($"ok  {passed}: {name}");
    }

    private static void ZeroDelays()
    {
        var d = new Ducking();
        d.Detect(1_000, true, true, 0, 0);
        True(d.Active, "zero attack delay must activate immediately");
        d.Detect(1_000, true, false, 0, 0);
        True(!d.Active, "zero release delay must deactivate immediately");
        // after immediate release the signal can re-engage right away
        d.Detect(1_000, true, true, 0, 0);
        True(d.Active, "immediate re-engage after zero-delay release");
        // release without a prior active state is a no-op
        var idle = new Ducking();
        idle.Detect(0, true, false, 0, 0);
        True(!idle.Active, "idle stays idle");
    }

    private static void DelayBoundaries()
    {
        var d = new Ducking();
        long t = 5_000;
        d.Detect(t, true, true, .25, .4);
        True(!d.Active, "attack must not start before delay");
        d.Detect(t + 249, true, true, .25, .4);
        True(!d.Active, "attack just before 250 ms boundary");
        d.Detect(t + 250, true, true, .25, .4);
        True(d.Active, "attack exactly at 250 ms boundary");

        // repeated signal while active keeps the state and does not start release
        d.Detect(t + 300, true, true, .25, .4);
        True(d.Active, "held signal keeps ducking active");

        d.Detect(t + 400, true, false, .25, .4);
        d.Detect(t + 799, true, false, .25, .4);
        True(d.Active, "release just before 400 ms boundary");
        d.Detect(t + 800, true, false, .25, .4);
        True(!d.Active, "release exactly at 400 ms boundary");

        // a fresh attack after release must measure its own full delay
        d.Detect(t + 1_000, true, true, .25, .4);
        d.Detect(t + 1_249, true, true, .25, .4);
        True(!d.Active, "new attack must not reuse an old timestamp");
        d.Detect(t + 1_250, true, true, .25, .4);
        True(d.Active, "new attack fires after its own full delay");
    }

    private static void CancelPendingAttack()
    {
        var d = new Ducking();
        d.Detect(0, true, true, .5, .5);
        d.Detect(400, true, true, .5, .5);
        True(!d.Active, "still waiting for 500 ms attack delay");
        d.Detect(400, true, false, .5, .5);
        True(!d.Active, "signal loss while pending must not activate");
        d.Detect(450, true, true, .5, .5);
        d.Detect(899, true, true, .5, .5);
        True(!d.Active, "cancelled attack must restart its delay from the new signal");
        d.Detect(950, true, true, .5, .5);
        True(d.Active, "fresh 500 ms attack delay elapses at 950 ms");

        // oscillation faster than the delay never engages ducking
        var quick = new Ducking();
        long now = 0;
        for (int i = 0; i < 20; ++i)
        {
            now += 200;
            quick.Detect(now, true, true, .5, .5);
            True(!quick.Active, "short bursts must not accumulate into ducking");
            now += 100;
            quick.Detect(now, true, false, .5, .5);
            True(!quick.Active, "burst ended before threshold");
        }
    }

    private static void CancelPendingRelease()
    {
        var d = new Ducking();
        d.Detect(0, true, true, 0, .4);
        True(d.Active, "zero-delay attack active");
        d.Detect(100, true, false, 0, .4);
        d.Detect(300, true, false, 0, .4);
        True(d.Active, "release pending keeps ducking active");
        d.Detect(300, true, true, 0, .4);
        True(d.Active, "signal return cancels the pending release");
        // release must restart its full delay, not continue from 100
        d.Detect(400, true, false, 0, .4);
        d.Detect(699, true, false, 0, .4);
        True(d.Active, "release delay must restart from the first false sample");
        d.Detect(799, true, false, 0, .4);
        True(d.Active, "still active just before full restarted delay");
        d.Detect(800, true, false, 0, .4);
        True(!d.Active, "released after full 400 ms from 400 ms");
    }

    private static void Disable()
    {
        var d = new Ducking();
        d.Detect(0, true, true, 0, .5);
        True(d.Active, "ducking active before disable");
        d.Detect(10, false, false, 0, .5);
        True(!d.Active, "disable drops ducking immediately");
        d.Detect(20, true, true, .25, .5);
        d.Detect(269, true, true, .25, .5);
        True(!d.Active, "re-enable must not inherit an old attack timestamp");
        d.Detect(270, true, true, .25, .5);
        True(d.Active, "re-enabled attack completes after its own delay");

        // disable during a pending attack clears the timer
        var e = new Ducking();
        e.Detect(0, true, true, .5, .5);
        e.Detect(100, false, true, .5, .5);
        True(!e.Active, "disabled ducking never activates");
        e.Detect(120, true, true, .5, .5);
        e.Detect(500, true, true, .5, .5);
        True(!e.Active, "disable cleared the pending attack timestamp");
        e.Detect(620, true, true, .5, .5);
        True(e.Active, "attack counted from re-enable moment");

        // disable during active ducking, then release path
        var f = new Ducking();
        f.Detect(0, true, true, 0, .3);
        f.Detect(100, false, true, 0, .3);
        True(!f.Active, "disable while active clears state");
        f.Detect(100, true, true, .3, .3);
        f.Detect(399, true, true, .3, .3);
        True(!f.Active, "attack still pending after re-enable");
        f.Detect(400, true, true, .3, .3);
        True(f.Active, "attack activates after full delay");
    }

    private static void FadeCurve()
    {
        var d = new Ducking();
        d.Detect(0, true, true, 0, 0);
        True(!d.Fading, "initially at target");
        Near(d.Level, 1, "initial level");
        Near(d.Fade(0, .2, .2, .1), 1, "fade begins at unity");
        True(d.Fading, "fading down");
        Near(d.Fade(100, .2, .2, .1), .6, "half way smoothstep");
        Near(d.Fade(150, .2, .2, .1), 1 + (.2 - 1) * Sm(.75), "quarter remaining smoothstep");
        Near(d.Fade(199, .2, .2, .1), 1 + (.2 - 1) * Sm(.995), "just before end");
        Near(d.Fade(200, .2, .2, .1), .2, "exact target at end");
        True(!d.Fading, "settled at target");
        Near(d.Fade(10_000, .2, .2, .1), .2, "clamped after end");
        True(!d.Fading, "stays settled");

        // repeating the same goal mid-fade does not restart the ramp
        var e = new Ducking();
        e.Fade(0, .2, .2, .1);
        Near(e.Fade(100, .2, .2, .1), .6, "repeated goal mid fade");
        Near(e.Fade(150, .2, .2, .1), 1 + (.2 - 1) * Sm(.75), "ramp continues, not restarted");
        True(e.Fading, "still fading");
    }

    private static void FadeReversal()
    {
        var d = new Ducking();
        Near(d.Fade(0, .5, .2, .1), 1, "fade down starts");
        Near(d.Fade(100, .5, .2, .1), .75, "mid fade down");
        Near(d.Fade(100, 1, .2, .1), .75, "reversal keeps current level");
        True(d.Fading, "reversal is fading up");
        Near(d.Fade(150, 1, .2, .1), .875, "reversal uses fade-up duration");
        Near(d.Fade(200, 1, .2, .1), 1, "reversal reaches unity");
        True(!d.Fading, "reversal settled");

        // up -> down reversal keeps the current level and uses the down duration
        var e = new Ducking();
        e.Fade(0, 0, .1, .1);
        Near(e.Fade(50, 0, .1, .1), .5, "half way down");
        Near(e.Fade(50, .2, .1, .1), .5, "reverse to a higher goal keeps current level");
        Near(e.Fade(100, .2, .1, .1), .35, "reverse down uses down duration from midpoint");
        Near(e.Fade(150, .2, .1, .1), .2, "reverse down reaches its target");
        True(!e.Fading, "reverse down settled");

        // reversal when level equals target is not a fade
        var f = new Ducking();
        f.Fade(0, 0, 0, 0);
        True(!f.Fading, "zero duration settles immediately");
        Near(f.Fade(0, 0, .1, .1), 0, "same goal at target keeps level");
        True(!f.Fading, "no fade when goal equals current target");
    }

    private static void ZeroValues()
    {
        var d = new Ducking();
        Near(d.Fade(0, 0, 0, 0), 0, "zero duration snaps to zero goal");
        True(d.Level == 0, "level is exactly zero");
        True(!d.Fading, "zero duration not fading");
        Near(d.Fade(0, 1, 0, 0), 1, "zero duration restores at once");
        True(!d.Fading, "restored immediately");

        // zero-length up duration snaps on the reversing call itself
        var e = new Ducking();
        e.Fade(0, .2, .2, .1);
        Near(e.Fade(100, .2, .2, .1), .6, "advanced before zero-duration reversal");
        Near(e.Fade(100, 1, .2, 0), 1, "zero up duration snaps to unity");
        True(!e.Fading, "zero up duration settled");

        // zero goal is a full mute fade and can recover
        var f = new Ducking();
        f.Fade(0, 0, .25, .25);
        Near(f.Fade(125, 0, .25, .25), .5, "half way to zero");
        Near(f.Fade(250, 0, .25, .25), 0, "reaches exact zero");
        True(!f.Fading, "muted fade settled");
        Near(f.Fade(250, 1, .25, .25), 0, "recovery starts from zero");
        Near(f.Fade(375, 1, .25, .25), .5, "half way back from zero");
        Near(f.Fade(500, 1, .25, .25), 1, "fully recovered from zero");
        True(!f.Fading, "recovered");
    }

    private static void Recovery()
    {
        var d = new Ducking();
        long t = 10_000;
        d.Detect(t, true, true, .15, .3);
        d.Detect(t + 150, true, true, .15, .3);
        True(d.Active, "ducking engaged after attack delay");
        Near(d.Fade(t + 150, .25, .15, .2), 1, "fade starts at unity");
        Near(d.Fade(t + 225, .25, .15, .2), .625, "mid attack");
        Near(d.Fade(t + 300, .25, .15, .2), .25, "ducked level reached");
        True(!d.Fading, "settled at ducked level");

        // signal ends; release delay runs while still ducked
        d.Detect(t + 400, true, false, .15, .3);
        Near(d.Fade(t + 400, .25, .15, .2), .25, "still ducked during release delay");
        d.Detect(t + 699, true, false, .15, .3);
        True(d.Active, "still active before release delay elapses");
        d.Detect(t + 700, true, false, .15, .3);
        True(!d.Active, "released after delay");
        Near(d.Fade(t + 700, 1, .15, .2), .25, "recovery starts from ducked level");
        Near(d.Fade(t + 800, 1, .15, .2), .625, "mid recovery");
        Near(d.Fade(t + 900, 1, .15, .2), 1, "fully restored");
        True(!d.Fading, "recovery settled");

        // recovery is idempotent afterwards
        Near(d.Fade(t + 5_000, 1, .15, .2), 1, "stays restored");
        d.Detect(t + 5_000, true, false, .15, .3);
        True(!d.Active, "idle after recovery");
    }

    // smoothstep used by Ducking.Fade
    private static double Sm(double t) => t * t * (3 - 2 * t);

    private static void True(bool value, string what)
    {
        if (!value) throw new InvalidOperationException(what);
    }

    private static void Near(double actual, double expected, string what)
    {
        if (Math.Abs(actual - expected) > 1e-9)
            throw new InvalidOperationException($"{what}: expected {expected:R}, got {actual:R}");
    }
}
