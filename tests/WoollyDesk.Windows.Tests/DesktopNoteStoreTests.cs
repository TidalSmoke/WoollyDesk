using WoollyDesk.Domain.Notes;
using WoollyDesk.Infrastructure.Persistence;
using WoollyDesk.Infrastructure.Storage;
using WoollyDesk.Testing;
using Xunit;

namespace WoollyDesk.Windows.Tests;

public sealed class DesktopNoteStoreTests : IDisposable
{
    private readonly TemporaryDirectory _temp = new("notes");
    private readonly AppPaths _paths;
    private readonly FileSystemDesktopNoteStore _store;
    private string NoteFile => Path.Combine(_paths.DataDirectory, "desktop-note.json");

    public DesktopNoteStoreTests()
    {
        _paths = new AppPaths(_temp.Path);
        _paths.EnsureCreated();
        _store = new FileSystemDesktopNoteStore(_paths);
    }

    [Fact]
    public void FirstReadDoesNotWriteAndNewStoreRecoversExactTextAndColor()
    {
        Assert.Null(_store.Load());
        Assert.Empty(Directory.GetFiles(_paths.DataDirectory));
        var note = new DesktopNote("  手账 🐑\r\n第二行\t\n ", NotePaper.Lilac);
        Assert.True(_store.Save(null, note));

        var reopened = new FileSystemDesktopNoteStore(_paths);
        Assert.Equal(note, reopened.Load());
        Assert.True(reopened.Save(note, DesktopNote.Empty));
        Assert.Equal(DesktopNote.Empty, _store.Load());
        Assert.Equal(NoteFile, Assert.Single(Directory.GetFiles(_paths.Root, "*", SearchOption.AllDirectories)));
    }

    [Fact]
    public void RefusesStaleEditAndUnexpectedDeletion()
    {
        var first = new DesktopNote("初稿", NotePaper.Cream);
        var second = new DesktopNote("修改", NotePaper.Mint);
        Assert.True(_store.Save(null, first));
        Assert.False(_store.Save(null, second));
        Assert.True(_store.Save(first, second));
        Assert.False(_store.Save(first, DesktopNote.Empty));
        Assert.Equal(second, _store.Load());
        File.Delete(NoteFile);
        Assert.False(_store.Save(second, first));
        Assert.False(File.Exists(NoteFile));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"paper":"Cream"}""")]
    [InlineData("""{"text":null,"paper":"Mint"}""")]
    [InlineData("""{"text":"old","paper":30}""")]
    [InlineData("""{"text":"old","paper":"Peach","extra":true}""")]
    public void InvalidDataIsNeverTreatedAsEmptyOrOverwritten(string json)
    {
        File.WriteAllText(NoteFile, json);
        Assert.Throws<InvalidDataException>(() => _store.Load());
        Assert.Throws<InvalidDataException>(() => _store.Save(null, DesktopNote.Empty));
        Assert.Equal(json, File.ReadAllText(NoteFile));
    }

    [Fact]
    public void RejectsExcessInputWithoutTruncatingPreviousText()
    {
        var note = new DesktopNote(new string('绒', DesktopNote.MaxLength), NotePaper.Peach);
        Assert.True(_store.Save(null, note));
        Assert.Throws<InvalidDataException>(() => _store.Save(note, note with { Text = note.Text + "绒" }));
        Assert.Equal(note, _store.Load());
    }

    [Fact]
    public void FailedReplacementPreservesPreviousTextAndAllowsRetry()
    {
        var first = new DesktopNote("之前", NotePaper.Cream);
        var second = new DesktopNote("之后", NotePaper.Cream);
        Assert.True(_store.Save(null, first));
        using (File.OpenRead(NoteFile)) // 允许读取，阻止替换。
        {
            Assert.ThrowsAny<IOException>(() => _store.Save(first, second));
        }
        Assert.Equal(first, _store.Load());
        Assert.Single(Directory.GetFiles(_paths.DataDirectory));
        Assert.True(_store.Save(first, second));
        Assert.Equal(second, _store.Load());
    }

    public void Dispose() => _temp.Dispose();
}
