using WoollyDesk.Domain.Folders;
using WoollyDesk.Testing;
using WoollyDesk.Windows.Icons;
using Xunit;

namespace WoollyDesk.Windows.Tests;

public sealed class IniDocumentTests
{
    [Fact]
    public void RoundTrip_PreservesUtf16BytesExactly()
    {
        var text = "; 顶部注释\r\n[.ShellClassInfo]\r\nInfoTip=我的资料\r\nIconResource=C:\\old\\a.ico,0\r\n";
        var bytes = IniTestData.Utf16LeBom(text);

        var document = IniDocument.Parse(bytes);

        Assert.Equal("UTF-16LE (BOM)", document.EncodingName);
        Assert.Equal(bytes, document.ToBytes());
    }

    [Fact]
    public void RoundTrip_PreservesUtf8BomBytesExactly()
    {
        var text = "[.ShellClassInfo]\r\nIconResource=C:\\旧\\图标.ico,1\r\n";
        var bytes = IniTestData.Utf8Bom(text);

        var document = IniDocument.Parse(bytes);

        Assert.Equal("UTF-8 (BOM)", document.EncodingName);
        Assert.Equal(bytes, document.ToBytes());
    }

    [Fact]
    public void RoundTrip_PreservesSystemAnsiEncodingWhenGbK()
    {
        if (IniEncoding.SystemAnsiCodePage != 936)
        {
            // 当前系统 ANSI 代码页不是 GBK 时，本用例无法确定性地构造无 BOM 的 ANSI 样本。
            return;
        }

        var text = "[.ShellClassInfo]\r\nInfoTip=中文说明\r\n";
        var bytes = IniTestData.AnsiGbk(text);

        var document = IniDocument.Parse(bytes);

        Assert.Equal("中文说明", document.GetValue(".ShellClassInfo", "InfoTip"));
        Assert.Equal(bytes, document.ToBytes());
    }

    [Fact]
    public void SetIcon_PreservesUnrelatedSectionsCommentsAndEncoding()
    {
        const string original =
            "; 这是用户自己的注释\r\n" +
            "[.ShellClassInfo]\r\n" +
            "InfoTip=旧提示\r\n" +
            "IconResource=C:\\old\\a.ico,0\r\n" +
            "\r\n" +
            "[CustomSection]\r\n" +
            "Keep=Yes\r\n";

        var bytes = IniTestData.Utf8Bom(original);
        var document = IniDocument.Parse(bytes);

        DesktopIniIconCodec.SetIcon(document, @"C:\new\folder_study.ico", 0);
        var rewritten = document.ToBytes();
        var reparsed = IniDocument.Parse(rewritten);

        Assert.Equal("UTF-8 (BOM)", reparsed.EncodingName);
        Assert.Equal("旧提示", reparsed.GetValue(".ShellClassInfo", "InfoTip"));
        Assert.Equal("Yes", reparsed.GetValue("CustomSection", "Keep"));
        Assert.Equal(@"C:\new\folder_study.ico,0", reparsed.GetValue(".ShellClassInfo", "IconResource"));

        var text = System.Text.Encoding.UTF8.GetString(rewritten, 3, rewritten.Length - 3);
        Assert.Contains("; 这是用户自己的注释", text);
        Assert.Contains("[CustomSection]", text);
    }

    [Fact]
    public void SetIcon_UpdatesLegacyIconFileAndIconIndex()
    {
        const string original =
            "[.ShellClassInfo]\r\n" +
            "InfoTip=旧版\r\n" +
            "IconFile=C:\\old.ico\r\n" +
            "IconIndex=2\r\n";

        var document = IniDocument.Parse(IniTestData.Utf16LeBom(original));
        DesktopIniIconCodec.SetIcon(document, @"C:\new.ico", 5);

        Assert.Equal(@"C:\new.ico,5", document.GetValue(".ShellClassInfo", "IconResource"));
        Assert.Equal(@"C:\new.ico", document.GetValue(".ShellClassInfo", "IconFile"));
        Assert.Equal("5", document.GetValue(".ShellClassInfo", "IconIndex"));
        Assert.Equal("旧版", document.GetValue(".ShellClassInfo", "InfoTip"));
    }

    [Fact]
    public void ReadIcon_PrefersIconResourceOverLegacy()
    {
        const string text =
            "[.ShellClassInfo]\r\n" +
            "IconResource=C:\\modern.ico,1\r\n" +
            "IconFile=C:\\legacy.ico\r\n" +
            "IconIndex=7\r\n";

        var document = IniDocument.Parse(IniTestData.Utf16LeBom(text));
        var icon = DesktopIniIconCodec.ReadIcon(document);

        Assert.NotNull(icon);
        Assert.Equal(@"C:\modern.ico", icon!.IconPath);
        Assert.Equal(1, icon.IconIndex);
        Assert.Equal(IconConfigFormat.Resource, icon.Format);
    }

    [Fact]
    public void ParseResource_HandlesQuotedPathContainingComma()
    {
        var (path, index) = DesktopIniIconCodec.ParseResource("\"C:\\My, Folder\\a.ico\",3");

        Assert.Equal(@"C:\My, Folder\a.ico", path);
        Assert.Equal(3, index);
    }

    [Fact]
    public void RemoveIcon_KeepsOtherSettings()
    {
        const string text =
            "[.ShellClassInfo]\r\n" +
            "InfoTip=保留\r\n" +
            "IconResource=C:\\a.ico,0\r\n" +
            "[Other]\r\n" +
            "X=1\r\n";

        var document = IniDocument.Parse(IniTestData.Utf16LeBom(text));
        Assert.True(DesktopIniIconCodec.RemoveIcon(document));

        Assert.Null(document.GetValue(".ShellClassInfo", "IconResource"));
        Assert.Equal("保留", document.GetValue(".ShellClassInfo", "InfoTip"));
        Assert.Equal("1", document.GetValue("Other", "X"));
    }

    [Fact]
    public void CreateEmpty_ProducesReadableUtf16Document()
    {
        var document = IniDocument.CreateEmpty();
        DesktopIniIconCodec.SetIcon(document, @"C:\icons\folder_study.ico", 0);

        var bytes = document.ToBytes();
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xFE, bytes[1]);

        var reparsed = IniDocument.Parse(bytes);
        Assert.Equal(@"C:\icons\folder_study.ico,0", reparsed.GetValue(".ShellClassInfo", "IconResource"));
    }

    [Fact]
    public void Parse_RefusesUtf32()
    {
        var bytes = IniTestData.Utf32LeBom("[.ShellClassInfo]\r\n");

        var exception = Assert.Throws<UnsupportedIniEncodingException>(() => IniDocument.Parse(bytes));
        Assert.Contains("UTF-32", exception.Message);
    }

    [Fact]
    public void SetValue_InsertsKeyIntoExistingSectionBeforeNextSection()
    {
        const string text =
            "[.ShellClassInfo]\r\n" +
            "InfoTip=保留\r\n" +
            "\r\n" +
            "[Other]\r\n" +
            "X=1\r\n";

        var document = IniDocument.Parse(IniTestData.Utf16LeBom(text));
        document.SetValue(".ShellClassInfo", "IconResource", "C:\\a.ico,0");

        var reparsed = IniDocument.Parse(document.ToBytes());
        Assert.Equal(@"C:\a.ico,0", reparsed.GetValue(".ShellClassInfo", "IconResource"));
        Assert.Equal("保留", reparsed.GetValue(".ShellClassInfo", "InfoTip"));
        Assert.Equal("1", reparsed.GetValue("Other", "X"));
    }
}