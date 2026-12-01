using CampusManager.Core.Queries;
using CampusManager.Shared;

namespace CampusManager.Tests;

public class FileSortTests
{
    static FileItem F(long id, string name, long size = 1, long added = 0, string cat = "TD", string course = "R1.01") =>
        new(id, name, Path.GetExtension(name).TrimStart('.'), cat, 1, course, "Semestre 1", size, added, false, false, false, name);

    static readonly List<FileItem> Files = [F(1, "td10.pdf", 30, 300), F(2, "td2.pdf", 10, 100), F(3, "td1.py", 20, 200, "TP")];

    static string[] Names(IEnumerable<FileItem> s) => s.Select(f => f.Name).ToArray();

    [Fact]
    public void Name_IsNatural() =>
        Assert.Equal(["td1.py", "td2.pdf", "td10.pdf"], Names(FileSort.Apply(Files, "name", asc: true, _ => DateTime.MinValue)));

    [Fact]
    public void Size_Descending() =>
        Assert.Equal(["td10.pdf", "td1.py", "td2.pdf"], Names(FileSort.Apply(Files, "size", asc: false, _ => DateTime.MinValue)));

    [Fact]
    public void AddedAt_Ascending() =>
        Assert.Equal(["td2.pdf", "td1.py", "td10.pdf"], Names(FileSort.Apply(Files, "addedAt", asc: true, _ => DateTime.MinValue)));

    [Fact]
    public void Category_ThenNameOnTies() =>
        Assert.Equal(["td2.pdf", "td10.pdf", "td1.py"], Names(FileSort.Apply(Files, "category", asc: true, _ => DateTime.MinValue)));

    [Fact]
    public void Modified_UsesGivenDates() =>
        Assert.Equal(["td2.pdf", "td10.pdf", "td1.py"],
            Names(FileSort.Apply(Files, "modified", asc: false, f => f.Id == 2 ? DateTime.MaxValue : f.Id == 1 ? new DateTime(2026, 1, 1) : DateTime.MinValue)));

    [Fact]
    public void DatesAndSizeStartWithBiggest_TextStartsAtA()
    {
        Assert.False(FileSort.DefaultAsc("addedAt"));
        Assert.False(FileSort.DefaultAsc("size"));
        Assert.True(FileSort.DefaultAsc("name"));
        Assert.Equal(7, FileSort.Keys.Length);
    }

    [Fact]
    public void SavedSetting_ParsedOrDefault()
    {
        Assert.Equal(("size", false), FileSort.Parse("size:desc"));
        Assert.Equal(("name", true), FileSort.Parse("inconnu:desc"));
        Assert.Equal(("name", true), FileSort.Parse(null));
        Assert.Equal("addedAt:asc", FileSort.Format("addedAt", true));
    }
}
