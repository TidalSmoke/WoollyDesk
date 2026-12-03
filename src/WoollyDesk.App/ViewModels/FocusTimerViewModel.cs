using System.Globalization;
using System.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.Application.Focus;

namespace WoollyDesk.App.ViewModels;

public sealed partial class FocusTimerViewModel : ObservableObject, IDisposable
{
    private readonly FocusSession _session = new(TimeProvider.System);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    [ObservableProperty]
    private string _focusMinutes = "25";

    [ObservableProperty]
    private string _restMinutes = "5";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleCommand))]
    private bool _isValid = true;

    public FocusTimerViewModel() => _timer.Tick += OnTick;

    public bool SoundEnabled { get; set; }
    public bool IsReady => _session.State == FocusState.Ready;
    public bool IsRest => _session.IsRest;
    public double Progress => 1 - _session.Remaining / _session.Duration;

    public string TimeText
    {
        get
        {
            var seconds = (int)Math.Ceiling(_session.Remaining.TotalSeconds);
            return IsValid ? $"{seconds / 60:00}:{seconds % 60:00}" : "--:--";
        }
    }

    public string Status => _session.State switch
    {
        FocusState.Running => IsRest ? "休息中" : "专注中",
        FocusState.Paused => IsRest ? "休息暂停" : "专注暂停",
        FocusState.Finished => IsRest ? "休息结束" : "专注完成",
        _ => "准备专注",
    };

    public string ActionText => _session.State switch
    {
        FocusState.Running => "暂停",
        FocusState.Paused => "继续",
        FocusState.Finished when !IsRest => "开始休息",
        _ => "开始专注",
    };

    partial void OnFocusMinutesChanged(string value) => Configure();
    partial void OnRestMinutesChanged(string value) => Configure();

    private void Configure()
    {
        if (IsReady)
        {
            IsValid = int.TryParse(FocusMinutes, NumberStyles.None, CultureInfo.InvariantCulture, out var focus)
                && int.TryParse(RestMinutes, NumberStyles.None, CultureInfo.InvariantCulture, out var rest)
                && _session.Configure(focus, rest);
            OnPropertyChanged(nameof(TimeText));
        }
    }

    [RelayCommand(CanExecute = nameof(IsValid))]
    private void Toggle()
    {
        _session.Toggle();
        Refresh();
    }

    [RelayCommand]
    private void Reset()
    {
        _session.Reset();
        Configure();
        Refresh();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _session.Update();
        if (_session.State == FocusState.Finished)
        {
            Refresh();
            return;
        }

        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(Progress));
    }

    private void Refresh()
    {
        if (_timer.IsEnabled && _session.State == FocusState.Finished && SoundEnabled)
        {
            SystemSounds.Asterisk.Play();
        }

        _timer.IsEnabled = _session.State == FocusState.Running;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(ActionText));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(IsRest));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(Progress));
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTick;
    }
}
