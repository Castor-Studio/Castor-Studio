namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// Time a timer has run, read from the monotonic clock: what is shown is always computed from
/// when the run started, never added up tick after tick, so a late tick delays a redraw but never
/// shifts the time. A change of the computer's clock does not move it either.
/// </summary>
internal sealed class TimerClock(TimeProvider time)
{
    // Time run before the current run, plus every adjustment. May be negative: time added to a
    // countdown that had not run yet.
    private TimeSpan _banked;

    // When the current run started, on the monotonic clock. Null while stopped.
    private long? _runStart;

    public bool IsRunning => _runStart != null;

    public TimeSpan Elapsed => _banked + (_runStart is { } start ? time.GetElapsedTime(start) : TimeSpan.Zero);

    public void Start()
    {
        _runStart ??= time.GetTimestamp();
    }

    public void Stop()
    {
        _banked = Elapsed;
        _runStart = null;
    }

    /// <summary>Puts the clock at this time, running from now on or stopped.</summary>
    public void Set(TimeSpan elapsed, bool running)
    {
        _banked = elapsed;
        _runStart = running ? time.GetTimestamp() : null;
    }

    public void Shift(TimeSpan delta) => _banked += delta;
}

/// <summary>Turns a time into what a timer shows.</summary>
internal static class TimerText
{
    private static readonly TimeSpan Tenth = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// A countdown rounds up and a stopwatch rounds down, to the unit shown: a countdown reads
    /// 00:01 until its very last instant and 00:00 exactly when it ends, a stopwatch reads 00:01
    /// once a full second went by. Below zero, the time past the end counts up like a stopwatch.
    /// </summary>
    public static string Format(TimeSpan value, TimerFormat format, bool tenths, bool roundUp)
    {
        var negative = value < TimeSpan.Zero;
        var magnitude = negative ? value.Negate() : value;
        if (negative) roundUp = false;

        var unit = tenths ? Tenth : TimeSpan.FromSeconds(1);
        var units = magnitude.Ticks / unit.Ticks;
        if (roundUp && magnitude.Ticks % unit.Ticks != 0) units++;

        var shown = TimeSpan.FromTicks(units * unit.Ticks);
        // Rounding up never shows a minus sign on a time that is not below zero.
        if (shown == TimeSpan.Zero) negative = false;

        var seconds = $"{shown.Seconds:00}";
        var text = format == TimerFormat.HoursMinutesSeconds
            ? $"{(long)shown.TotalHours:00}:{shown.Minutes:00}:{seconds}"
            : $"{(long)shown.TotalMinutes:00}:{seconds}";
        if (tenths) text += $".{shown.Milliseconds / 100}";

        return negative ? "-" + text : text;
    }
}
