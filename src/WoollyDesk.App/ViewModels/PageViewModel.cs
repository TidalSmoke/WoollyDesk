using CommunityToolkit.Mvvm.ComponentModel;

namespace WoollyDesk.App.ViewModels;

public abstract partial class PageViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = string.Empty;

    public abstract string Key { get; }

    public abstract string Title { get; }

    public abstract string Subtitle { get; }

    public abstract string NavGlyph { get; }

    public virtual Task ActivateAsync() => Task.CompletedTask;

    protected async Task RunAsync(string busyMessage, Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusText = busyMessage;

        try
        {
            await action();
        }
        catch (Exception ex)
        {
            StatusText = "操作失败：" + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}