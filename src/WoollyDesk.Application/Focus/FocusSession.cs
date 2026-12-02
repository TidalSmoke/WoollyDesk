namespace WoollyDesk.Application.Focus;

public enum FocusState { Ready, Running, Paused, Finished }

/// <summary>按单调时钟计时。每段结束后等待用户开始下一段。</summary>
public sealed class FocusSession(TimeProvider clock)
{
    private TimeSpan _focus = TimeSpan.FromMinutes(25);
    private TimeSpan _rest = TimeSpan.FromMinutes(5);
    private TimeSpan _remainingAtStart;
    private long _startedAt;

    public FocusState State { get; private set; }
    public bool IsRest { get; private set; }
    public TimeSpan Duration => IsRest ? _rest : _focus;
    public TimeSpan Remaining { get; private set; } = TimeSpan.FromMinutes(25);

    public bool Configure(int focusMinutes, int restMinutes)
    {
        if (State != FocusState.Ready || focusMinutes is < 1 or > 99 || restMinutes is < 1 or > 99)
        {
            return false;
        }

        _focus = TimeSpan.FromMinutes(focusMinutes);
        _rest = TimeSpan.FromMinutes(restMinutes);
        Remaining = _focus;
        return true;
    }

    public void Toggle()
    {
        if (State == FocusState.Running)
        {
            Update();
            if (State == FocusState.Running)
            {
                State = FocusState.Paused;
            }
            return;
        }

        if (State == FocusState.Finished)
        {
            IsRest = !IsRest;
            Remaining = Duration;
        }

        _remainingAtStart = Remaining;
        _startedAt = clock.GetTimestamp();
        State = FocusState.Running;
    }

    public void Update()
    {
        if (State != FocusState.Running)
        {
            return;
        }

        Remaining = _remainingAtStart - clock.GetElapsedTime(_startedAt);
        if (Remaining <= TimeSpan.Zero)
        {
            Remaining = TimeSpan.Zero;
            State = FocusState.Finished;
        }
    }

    public void Reset()
    {
        State = FocusState.Ready;
        IsRest = false;
        Remaining = _focus;
    }
}
