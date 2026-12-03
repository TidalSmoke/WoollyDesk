using WoollyDesk.Application.Focus;
using Xunit;

namespace WoollyDesk.Application.Tests;

public sealed class FocusSessionTests
{
    [Theory]
    [InlineData(0, 5)]
    [InlineData(100, 5)]
    [InlineData(25, -1)]
    [InlineData(25, 100)]
    public void InvalidDurationsLeaveBothValuesUnchanged(int focus, int rest)
    {
        var clock = new ManualClock();
        var session = new FocusSession(clock);
        Assert.False(session.Configure(focus, rest));
        Assert.Equal(TimeSpan.FromMinutes(25), session.Remaining);
        session.Toggle();
        clock.Advance(25 * 60);
        session.Update();
        session.Toggle();
        Assert.Equal(TimeSpan.FromMinutes(5), session.Remaining);
    }

    [Fact]
    public void PauseKeepsFractionalSecondsAndResumeExcludesTimeSpentPaused()
    {
        var clock = new ManualClock();
        var session = new FocusSession(clock);
        Assert.True(session.Configure(1, 99));
        session.Toggle();
        Assert.False(session.Configure(2, 3));
        clock.Advance(11.75);
        session.Toggle();
        Assert.Equal(FocusState.Paused, session.State);
        clock.Advance(120);
        session.Update();
        Assert.Equal(TimeSpan.FromSeconds(48.25), session.Remaining);
        session.Toggle();
        clock.Advance(48);
        session.Update();
        Assert.Equal(TimeSpan.FromMilliseconds(250), session.Remaining);
        clock.Advance(0.25);
        session.Toggle(); // 到点时按暂停，仍应完成本段。
        Assert.Equal(FocusState.Finished, session.State);
    }

    [Fact]
    public void DelayedUpdateCompletesOnlyCurrentPhaseAndWaitsForInput()
    {
        var clock = new ManualClock();
        var session = new FocusSession(clock);
        session.Configure(2, 1);
        session.Toggle();
        clock.Advance(86400);
        session.Update();
        session.Update();
        Assert.Equal(TimeSpan.Zero, session.Remaining);
        Assert.Equal(FocusState.Finished, session.State);
        Assert.False(session.IsRest);

        session.Toggle();
        Assert.True(session.IsRest);
        Assert.Equal(TimeSpan.FromMinutes(1), session.Remaining);
        clock.Advance(60);
        session.Update();
        Assert.Equal(FocusState.Finished, session.State);
        session.Toggle();
        Assert.False(session.IsRest);
        Assert.Equal(TimeSpan.FromMinutes(2), session.Remaining);
    }

    [Fact]
    public void ResetDuringBreakRestoresConfiguredFocusDuration()
    {
        var clock = new ManualClock();
        var session = new FocusSession(clock);
        session.Configure(99, 1);
        session.Toggle();
        clock.Advance(99 * 60);
        session.Update();
        session.Toggle();
        session.Reset();
        clock.Advance(60);
        session.Update();
        Assert.False(session.IsRest);
        Assert.Equal(FocusState.Ready, session.State);
        Assert.Equal(TimeSpan.FromMinutes(99), session.Remaining);
        Assert.True(session.Configure(45, 10));
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(double seconds) => _ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }
}
