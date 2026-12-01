using WoollyDesk.Domain.Folders;

namespace WoollyDesk.Windows.Icons;

public sealed record DesktopIniState(
    bool Exists,
    byte[]? Bytes,
    string? Hash,
    FileAttributes Attributes,
    IconResourceSpec? Icon)
{
    public static readonly DesktopIniState Missing = new(false, null, null, FileAttributes.Normal, null);
}

/// <summary>
/// 只读读取文件夹的 desktop.ini 状态。扫描阶段绝不写入。
/// </summary>
public static class DesktopIniReader
{
    public const string FileName = "desktop.ini";
    public const int MaxDesktopIniBytes = 256 * 1024;

    public static string GetDesktopIniPath(string folderPath) => Path.Combine(folderPath, FileName);

    public static DesktopIniState Read(string folderPath)
    {
        var iniPath = GetDesktopIniPath(folderPath);
        if (!File.Exists(iniPath))
        {
            return DesktopIniState.Missing;
        }

        var info = new FileInfo(iniPath);
        if (info.Length > MaxDesktopIniBytes)
        {
            throw new UnsupportedIniEncodingException("desktop.ini 体积异常，已安全终止读取。");
        }

        var bytes = File.ReadAllBytes(iniPath);
        var attributes = File.GetAttributes(iniPath);
        var document = IniDocument.Parse(bytes);
        var icon = DesktopIniIconCodec.ReadIcon(document);

        return new DesktopIniState(true, bytes, HashUtil.Sha256Hex(bytes), attributes, icon);
    }

    public static bool TryRead(string folderPath, out DesktopIniState state, out string? error)
    {
        try
        {
            state = Read(folderPath);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnsupportedIniEncodingException)
        {
            state = DesktopIniState.Missing;
            error = ex.Message;
            return false;
        }
    }
}