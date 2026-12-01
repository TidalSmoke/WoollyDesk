using System.Text;

namespace WoollyDesk.Windows.Icons;

/// <summary>
/// 保留原始格式的 INI 文档模型：只修改目标键，其余内容（注释、未知节、行结束符、
/// 编码与 BOM）全部按原样保留。
/// </summary>
public sealed class IniDocument
{
    public const string ShellClassInfoSection = ".ShellClassInfo";

    private sealed class RawLine(string content, string newLine)
    {
        public string Content { get; set; } = content;
        public string NewLine { get; set; } = newLine;
    }

    private readonly List<RawLine> _lines;
    private readonly IniEncoding _encoding;
    private readonly string _defaultNewLine;
    private readonly bool _endsWithNewLine;

    private IniDocument(IniEncoding encoding, List<RawLine> lines, string defaultNewLine, bool endsWithNewLine)
    {
        _encoding = encoding;
        _lines = lines;
        _defaultNewLine = defaultNewLine;
        _endsWithNewLine = endsWithNewLine;
    }

    public string EncodingName => _encoding.Name;

    public static IniDocument Parse(byte[] bytes)
    {
        var (encoding, text) = IniEncoding.Decode(bytes);
        var lines = new List<RawLine>();
        var defaultNewLine = "\r\n";
        var detectedDefault = false;

        var i = 0;
        while (i < text.Length)
        {
            var start = i;
            while (i < text.Length && text[i] is not ('\r' or '\n'))
            {
                i++;
            }

            var content = text[start..i];
            var newLine = string.Empty;
            if (i < text.Length)
            {
                if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        newLine = "\r\n";
                        i += 2;
                    }
                    else
                    {
                        newLine = "\r";
                        i++;
                    }
                }
                else
                {
                    newLine = "\n";
                    i++;
                }
            }

            if (!detectedDefault && newLine.Length > 0)
            {
                defaultNewLine = newLine;
                detectedDefault = true;
            }

            lines.Add(new RawLine(content, newLine));
        }

        var endsWithNewLine = text.Length > 0 && text[^1] is '\r' or '\n';
        return new IniDocument(encoding, lines, defaultNewLine, endsWithNewLine);
    }

    public static IniDocument CreateEmpty() =>
        new(IniEncoding.Utf16LeBom, [], "\r\n", true);

    public string? GetValue(string section, string key)
    {
        if (!TryFindSection(section, out var header, out var end))
        {
            return null;
        }

        for (var i = header + 1; i < end; i++)
        {
            if (TryParseKey(_lines[i].Content, out var parsedKey, out var value) &&
                string.Equals(parsedKey, key, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return null;
    }

    public bool HasKey(string section, string key) => GetValue(section, key) is not null;

    public bool HasSection(string section) => TryFindSection(section, out _, out _);

    public void SetValue(string section, string key, string value)
    {
        var newContent = $"{key}={value}";

        if (!TryFindSection(section, out var header, out var end))
        {
            AppendAtEnd($"[{section}]");
            AppendAtEnd(newContent);
            return;
        }

        for (var i = header + 1; i < end; i++)
        {
            if (TryParseKey(_lines[i].Content, out var parsedKey, out _) &&
                string.Equals(parsedKey, key, StringComparison.OrdinalIgnoreCase))
            {
                _lines[i].Content = newContent;
                return;
            }
        }

        var insertAt = end;
        while (insertAt > header + 1 && string.IsNullOrWhiteSpace(_lines[insertAt - 1].Content))
        {
            insertAt--;
        }

        if (insertAt >= _lines.Count)
        {
            AppendAtEnd(newContent);
            return;
        }

        _lines.Insert(insertAt, new RawLine(newContent, _defaultNewLine));
    }

    public bool RemoveKey(string section, string key)
    {
        if (!TryFindSection(section, out var header, out var end))
        {
            return false;
        }

        for (var i = header + 1; i < end; i++)
        {
            if (TryParseKey(_lines[i].Content, out var parsedKey, out _) &&
                string.Equals(parsedKey, key, StringComparison.OrdinalIgnoreCase))
            {
                _lines.RemoveAt(i);
                return true;
            }
        }

        return false;
    }

    public byte[] ToBytes()
    {
        var builder = new StringBuilder();
        foreach (var line in _lines)
        {
            builder.Append(line.Content);
            builder.Append(line.NewLine);
        }

        return _encoding.Encode(builder.ToString());
    }

    private void AppendAtEnd(string content)
    {
        if (_lines.Count > 0 && _lines[^1].NewLine.Length == 0)
        {
            _lines[^1].NewLine = _defaultNewLine;
        }

        _lines.Add(new RawLine(content, _endsWithNewLine ? _defaultNewLine : string.Empty));
    }

    private bool TryFindSection(string section, out int headerIndex, out int endIndex)
    {
        headerIndex = -1;
        for (var i = 0; i < _lines.Count; i++)
        {
            var trimmed = _lines[i].Content.Trim();
            if (!IsSectionHeader(trimmed))
            {
                continue;
            }

            if (headerIndex >= 0)
            {
                endIndex = i;
                return true;
            }

            var name = trimmed[1..^1].Trim();
            if (string.Equals(name, section, StringComparison.OrdinalIgnoreCase))
            {
                headerIndex = i;
            }
        }

        endIndex = _lines.Count;
        return headerIndex >= 0;
    }

    private static bool IsSectionHeader(string trimmed) =>
        trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']';

    private static bool TryParseKey(string content, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;

        var trimmed = content.TrimStart();
        if (trimmed.Length == 0 || trimmed[0] is ';' or '#')
        {
            return false;
        }

        var separator = trimmed.IndexOf('=');
        if (separator <= 0)
        {
            return false;
        }

        var candidate = trimmed[..separator].Trim();
        if (candidate.Length == 0 || IsSectionHeader(candidate))
        {
            return false;
        }

        key = candidate;
        value = trimmed[(separator + 1)..].Trim();
        return true;
    }
}