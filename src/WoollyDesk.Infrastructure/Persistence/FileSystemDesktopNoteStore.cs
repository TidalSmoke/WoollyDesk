using System.Text.Json;
using System.Text.Json.Serialization;
using WoollyDesk.Domain.Notes;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Persistence;

/// <summary>只读写应用私有目录中的一张便签，不依赖可重建的 SQLite 索引。</summary>
public sealed class FileSystemDesktopNoteStore(AppPaths paths) : IDesktopNoteStore
{
    private static readonly JsonSerializerOptions Options = new(WoollyJson.Journal)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private readonly string _path = Path.Combine(paths.DataDirectory, "desktop-note.json");

    public DesktopNote? Load()
    {
        RejectLink(paths.Root);
        RejectLink(paths.DataDirectory);
        try
        {
            RejectLink(_path);
            using var stream = File.OpenRead(_path);
            if (stream.Length > 64 * 1024)
            {
                throw new InvalidDataException("便签文件过大。");
            }

            var note = JsonSerializer.Deserialize<DesktopNote>(stream, Options);
            Validate(note);
            return note;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("便签格式无效。", ex);
        }
    }

    public bool Save(DesktopNote? expected, DesktopNote note)
    {
        Validate(note);
        if (Load() != expected)
        {
            return false;
        }

        AtomicFile.WriteAllBytes(_path, JsonSerializer.SerializeToUtf8Bytes(note, Options));
        return true;
    }

    private static void Validate(DesktopNote? note)
    {
        if (note?.Text is null || note.Text.Length > DesktopNote.MaxLength || !Enum.IsDefined(note.Paper))
        {
            throw new InvalidDataException("便签内容无效。");
        }
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("便签存储位置不能是链接。");
        }
    }
}
