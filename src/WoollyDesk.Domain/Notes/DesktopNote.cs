namespace WoollyDesk.Domain.Notes;

public enum NotePaper { Cream, Mint, Lilac, Peach }

public sealed record DesktopNote(string Text, NotePaper Paper)
{
    public const int MaxLength = 8000;
    public static DesktopNote Empty { get; } = new(string.Empty, NotePaper.Cream);
}

public interface IDesktopNoteStore
{
    /// <summary>仅首次使用时返回 null。读取失败不能当成空白便签。</summary>
    DesktopNote? Load();

    /// <summary>若便签自上次读取后已改变，返回 false，不写入。</summary>
    bool Save(DesktopNote? expected, DesktopNote note);
}
