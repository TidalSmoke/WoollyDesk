using System.Globalization;
using System.Text;

namespace WoollyDesk.Windows.Icons;

/// <summary>
/// desktop.ini 编码识别结果。写入时严格沿用原编码与 BOM，
/// 无法识别时拒绝修改，而不是猜测后覆盖。
/// </summary>
public sealed record IniEncoding(string Name, Encoding Encoding, byte[] Preamble)
{
    private static int _ansiCodePage;

    static IniEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var cultureCodePage = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
        _ansiCodePage = cultureCodePage is > 0 ? cultureCodePage : 1252;
    }

    public static IniEncoding Utf16LeBom { get; } = new(
        "UTF-16LE (BOM)", new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true), [0xFF, 0xFE]);

    public static IniEncoding Utf16BeBom { get; } = new(
        "UTF-16BE (BOM)", new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true), [0xFE, 0xFF]);

    public static IniEncoding Utf8Bom { get; } = new(
        "UTF-8 (BOM)", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true), [0xEF, 0xBB, 0xBF]);

    public static IniEncoding Utf8NoBom { get; } = new(
        "UTF-8 (no BOM)", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), []);

    public static IniEncoding Ansi(int? codePage = null)
    {
        var cp = codePage ?? _ansiCodePage;
        var encoding = Encoding.GetEncoding(
            cp,
            EncoderFallback.ExceptionFallback,
            DecoderFallback.ExceptionFallback);
        return new IniEncoding($"ANSI ({cp})", encoding, []);
    }

    public static int SystemAnsiCodePage => _ansiCodePage;

    public byte[] Encode(string text) =>
        Preamble.Length == 0 ? Encoding.GetBytes(text) : [.. Preamble, .. Encoding.GetBytes(text)];

    public static (IniEncoding Encoding, string Text) Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
        {
            throw new UnsupportedIniEncodingException("desktop.ini 使用 UTF-32 编码，暂不支持安全改写。");
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return (Utf8Bom, Utf8Bom.Encoding.GetString(bytes, 3, bytes.Length - 3));
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return (Utf16LeBom, Utf16LeBom.Encoding.GetString(bytes, 2, bytes.Length - 2));
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return (Utf16BeBom, Utf16BeBom.Encoding.GetString(bytes, 2, bytes.Length - 2));
        }

        if (LooksLikeUtf16WithoutBom(bytes))
        {
            throw new UnsupportedIniEncodingException("desktop.ini 疑似无 BOM 的 UTF-16 编码，暂不支持安全改写。");
        }

        try
        {
            var text = Utf8NoBom.Encoding.GetString(bytes);
            EnsureTextSafe(text);
            return (Utf8NoBom, text);
        }
        catch (DecoderFallbackException)
        {
            var ansi = Ansi();
            try
            {
                var text = ansi.Encoding.GetString(bytes);
                EnsureTextSafe(text);
                return (ansi, text);
            }
            catch (DecoderFallbackException)
            {
                throw new UnsupportedIniEncodingException("desktop.ini 编码无法识别，已安全终止修改。");
            }
        }
    }

    private static void EnsureTextSafe(string text)
    {
        if (text.Contains('\0'))
        {
            throw new UnsupportedIniEncodingException("desktop.ini 包含空字符，可能是二进制文件，已安全终止修改。");
        }
    }

    private static bool LooksLikeUtf16WithoutBom(byte[] bytes)
    {
        if (bytes.Length < 4 || bytes.Length % 2 != 0)
        {
            return false;
        }

        var sample = Math.Min(bytes.Length, 256) & ~1;
        var zeroOnEven = 0;
        var zeroOnOdd = 0;
        for (var i = 0; i < sample; i += 2)
        {
            if (bytes[i] == 0)
            {
                zeroOnEven++;
            }

            if (bytes[i + 1] == 0)
            {
                zeroOnOdd++;
            }
        }

        var half = sample / 2;
        return (zeroOnEven > half / 2 && zeroOnOdd == 0) || (zeroOnOdd > half / 2 && zeroOnEven == 0);
    }
}

public sealed class UnsupportedIniEncodingException(string message) : Exception(message);