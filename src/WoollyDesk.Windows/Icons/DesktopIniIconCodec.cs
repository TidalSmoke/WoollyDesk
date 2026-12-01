using System.Globalization;
using WoollyDesk.Domain.Folders;

namespace WoollyDesk.Windows.Icons;

/// <summary>
/// 读取 / 写入 desktop.ini 中的图标配置，兼容 IconResource 与旧版 IconFile + IconIndex。
/// 只触碰图标相关键，其他配置保持不变。
/// </summary>
public static class DesktopIniIconCodec
{
    public const string IconResourceKey = "IconResource";
    public const string IconFileKey = "IconFile";
    public const string IconIndexKey = "IconIndex";

    public static IconResourceSpec? ReadIcon(IniDocument document)
    {
        var section = IniDocument.ShellClassInfoSection;

        var resource = document.GetValue(section, IconResourceKey);
        if (!string.IsNullOrWhiteSpace(resource))
        {
            var (path, index) = ParseResource(resource);
            if (!string.IsNullOrWhiteSpace(path))
            {
                return new IconResourceSpec(path, index, IconConfigFormat.Resource);
            }
        }

        var legacyFile = document.GetValue(section, IconFileKey);
        if (!string.IsNullOrWhiteSpace(legacyFile))
        {
            var index = 0;
            var legacyIndex = document.GetValue(section, IconIndexKey);
            if (!string.IsNullOrWhiteSpace(legacyIndex) &&
                int.TryParse(legacyIndex, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                index = parsed;
            }

            return new IconResourceSpec(Unquote(legacyFile), index, IconConfigFormat.Legacy);
        }

        return null;
    }

    /// <summary>
    /// 写入现代 IconResource；若原文件已有旧版键，同步更新以保持两种写法一致。
    /// </summary>
    public static void SetIcon(IniDocument document, string iconPath, int iconIndex)
    {
        var section = IniDocument.ShellClassInfoSection;
        var indexText = iconIndex.ToString(CultureInfo.InvariantCulture);

        document.SetValue(section, IconResourceKey, $"{iconPath},{indexText}");

        if (document.HasKey(section, IconFileKey) || document.HasKey(section, IconIndexKey))
        {
            document.SetValue(section, IconFileKey, iconPath);
            document.SetValue(section, IconIndexKey, indexText);
        }
    }

    public static bool RemoveIcon(IniDocument document)
    {
        var section = IniDocument.ShellClassInfoSection;
        var removed = document.RemoveKey(section, IconResourceKey);
        removed |= document.RemoveKey(section, IconFileKey);
        removed |= document.RemoveKey(section, IconIndexKey);
        return removed;
    }

    public static (string Path, int Index) ParseResource(string value)
    {
        var text = value.Trim();
        var comma = text.LastIndexOf(',');

        if (comma > 0 &&
            int.TryParse(text[(comma + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return (Unquote(text[..comma]), parsed);
        }

        return (Unquote(text), 0);
    }

    private static string Unquote(string value)
    {
        var text = value.Trim();
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            return text[1..^1].Trim();
        }

        return text;
    }
}