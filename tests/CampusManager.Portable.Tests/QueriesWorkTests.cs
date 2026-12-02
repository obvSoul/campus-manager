using System.Text;
using CampusManager.Core.Db;
using CampusManager.Core.Library;
using CampusManager.Core.Queries;
using CampusManager.Core.Workspaces;

namespace CampusManager.Tests;

public sealed class QueriesWorkTests : IDisposable
{
    readonly TempDir _t = new();
    readonly Db _db = Db.Open(":memory:");
    readonly Library _lib;
    readonly long _course;

    public QueriesWorkTests()
    {
        _lib = new Library(_db, _t.Combine("Campus Manager"));
        _course = _db.Insert("INSERT INTO courses(remote_id,name,semester,folder) VALUES(1,'Programmation C','Semestre 1','Programmation C')");
    }
    public void Dispose() { _db.Dispose(); _t.Dispose(); }

    Task Add(string category, string name) =>
        _lib.ImportFileAsync(new(_course, null, category, name, name, 1, 1, () => Task.FromResult(Encoding.UTF8.GetBytes("x"))));

    [Fact]
    public async Task Queries_HideWorkCategory_ExceptSearch()
    {
        await Add("TD", "td1.pdf");
        await Add(WorkCategory.Name, "exo3.py");

        var cats = Queries.Tree(_db).Single().Courses.Single().Categories.Select(c => c.Name).ToList();
        Assert.Equal(["TD"], cats);
        Assert.Equal(["td1.pdf"], Queries.ListFiles(_db, new()).Select(f => f.Name).ToList());
        Assert.Equal(["td1.pdf"], Queries.ListFiles(_db, new() { Recent = true }).Select(f => f.Name).ToList());
        Assert.Equal(["td1.pdf"], Queries.ListFiles(_db, new() { CourseId = _course }).Select(f => f.Name).ToList());
        Assert.Contains("exo3.py", Queries.ListFiles(_db, new() { Search = "exo3" }).Select(f => f.Name));
        Assert.Contains("exo3.py", Queries.ListFiles(_db, new() { Category = WorkCategory.Name }).Select(f => f.Name));
        Assert.DoesNotContain("exo3.py", Queries.Dashboard(_db, 0).RecentFiles.Select(f => f.Name));
    }

    [Fact]
    public async Task Dashboard_FileCount_ExcludesWorkCategory()
    {
        await Add("TD", "td1.pdf");
        await Add(WorkCategory.Name, "exo3.py");
        Assert.Equal(1L, Queries.Dashboard(_db, 0).Counts.Files);
    }
}
