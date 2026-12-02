using CampusManager.Core.Db;
using CampusManager.Core.Library;
using CampusManager.Core.Workspaces;

namespace CampusManager.Tests;

public sealed class WorkspacesTests : IDisposable
{
    readonly TempDir _t = new();
    readonly Db _db = Db.Open(":memory:");
    readonly Library _lib;
    readonly Workspaces _ws;
    readonly long _course;

    public WorkspacesTests()
    {
        _lib = new Library(_db, _t.Combine("Campus Manager"));
        _ws = new Workspaces(_db, _lib);
        _course = _db.Insert("INSERT INTO courses(remote_id,name,semester,folder) VALUES(1,'Programmation C','Semestre 1','Programmation C')");
    }
    public void Dispose() { _db.Dispose(); _t.Dispose(); }

    long Subject(string name)
    {
        var dir = _lib.CourseDir(_course, "TD");
        File.WriteAllText(Path.Combine(dir, name), "x");
        _lib.AdoptUntracked();
        return _db.Scalar<long>("SELECT id FROM files WHERE original_name=@name", new { name });
    }

    [Theory]
    [InlineData("r101_td9_conditionsBoucles.pdf", "TD09")]
    [InlineData("info-r106_td3.pdf", "TD03")]
    [InlineData("r105_tp5_groupementDeDonnees.pdf", "TP05")]
    [InlineData("Sujet SAE1.04.pdf", "SAE1.04")]
    [InlineData("enonce_final.pdf", "enonce_final")]
    public void SuggestName_FromSubject(string file, string expected) => Assert.Equal(expected, Workspaces.SuggestName(file));

    [Fact]
    public void Create_MakesFolderUnderMonTravail()
    {
        var w = _ws.Create(_course, "TD09");
        Assert.True(Directory.Exists(Path.Combine(_lib.Root, "Semestre 1", "Programmation C", "Mon travail", "TD09")));
        Assert.Equal(_ws.Dir(w), _lib.Abs(w.RelDir));
        Assert.Equal(w, _ws.Get(w.Id));
    }

    [Fact]
    public void Create_ForSameSubject_ReturnsExisting()
    {
        var f = Subject("td9.pdf");
        var a = _ws.Create(_course, "TD09", f);
        var b = _ws.Create(_course, "autre", f);
        Assert.Equal(a.Id, b.Id);
        Assert.Equal(a.Id, _ws.ForSubject(f)!.Id);
        Assert.Null(_ws.ForSubject(9999));
    }

    [Fact]
    public void Create_SameNameTwice_GetsSuffix()
    {
        _ws.Create(_course, "TD09");
        var b = _ws.Create(_course, "TD09");
        Assert.Equal("TD09 (2)", b.Name);
        Assert.True(Directory.Exists(_ws.Dir(b)));
    }

    [Fact]
    public void NewFile_TemplatesAndEmpty()
    {
        var dir = _ws.Dir(_ws.Create(_course, "TD09"));
        var c = File.ReadAllText(_ws.NewFile(dir, "main", ".c"));
        Assert.Contains("#include <stdio.h>", c);
        Assert.Contains("int main", c);
        Assert.Contains("<!DOCTYPE html>", File.ReadAllText(_ws.NewFile(dir, "page", "html")));
        Assert.Equal("", File.ReadAllText(_ws.NewFile(dir, "script", ".py")));
        Assert.Equal(3, _db.Scalar<long>("SELECT count(*) FROM files WHERE category='Mon travail'"));
    }

    [Fact]
    public void NewFile_RefusesExistingName()
    {
        var dir = _ws.Dir(_ws.Create(_course, "TD09"));
        _ws.NewFile(dir, "main", ".c");
        var e = Assert.Throws<IOException>(() => _ws.NewFile(dir, "main", ".c"));
        Assert.Equal("Un élément porte déjà ce nom", e.Message);
    }

    [Fact]
    public void NewFile_SanitizesName()
    {
        var dir = _ws.Dir(_ws.Create(_course, "TD09"));
        var p = _ws.NewFile(dir, "a:b?", ".py");
        Assert.Equal(Names.Sanitize("a:b?") + ".py", Path.GetFileName(p));
        Assert.True(File.Exists(p));
    }

    [Fact]
    public void NewFolder_CreatesAndRefusesExisting()
    {
        var dir = _ws.Dir(_ws.Create(_course, "TD09"));
        var p = _ws.NewFolder(dir, "src");
        Assert.True(Directory.Exists(p));
        Assert.Throws<IOException>(() => _ws.NewFolder(dir, "src"));
    }

    [Fact]
    public void Rename_Folder_UpdatesIndexedPaths()
    {
        var w = _ws.Create(_course, "TD09");
        var dir = _ws.Dir(w);
        var sub = _ws.NewFolder(dir, "src");
        _ws.NewFile(sub, "a", ".c");
        var np = _ws.Rename(sub, "code");
        Assert.True(Directory.Exists(np));
        Assert.Equal(Path.Combine("Semestre 1", "Programmation C", "Mon travail", "TD09", "code", "a.c"),
            _db.Scalar<string>("SELECT local_path FROM files"));
        var wp = _ws.Rename(dir, "TD9 final");
        var w2 = _ws.Get(w.Id);
        Assert.Equal("TD9 final", w2.Name);
        Assert.Equal(_lib.Abs(w2.RelDir), wp);
        Assert.Equal(Path.Combine("Semestre 1", "Programmation C", "Mon travail", "TD9 final", "code", "a.c"),
            _db.Scalar<string>("SELECT local_path FROM files"));
        Assert.Throws<IOException>(() => _ws.Rename(Path.Combine(wp, "code"), "code"));
    }

    [Fact]
    public void Forget_Folder_MarksAllBelowDeleted()
    {
        var w = _ws.Create(_course, "TD09");
        var sub = _ws.NewFolder(_ws.Dir(w), "src");
        _ws.NewFile(sub, "a", ".c");
        var other = _ws.NewFile(_ws.Dir(w), "b", ".c");
        _ws.Forget(sub);
        Assert.Equal(1, _db.Scalar<long>("SELECT count(*) FROM files WHERE user_deleted=1"));
        _ws.Forget(other);
        Assert.Equal(2, _db.Scalar<long>("SELECT count(*) FROM files WHERE user_deleted=1"));
        _ws.Remove(w.Id);
        Assert.Empty(_ws.List());
    }

    [Fact]
    public void List_RecentFirst_WithSubjectName()
    {
        var f = Subject("td9.pdf");
        var a = _ws.Create(_course, "TD09", f);
        var b = _ws.Create(_course, "TP01");
        _db.Execute("UPDATE workspaces SET created_at=created_at+10 WHERE id=@id", new { id = b.Id });
        var l = _ws.List();
        Assert.Equal([b.Id, a.Id], l.Select(i => i.W.Id));
        Assert.Null(l[0].SubjectName);
        Assert.Equal("td9.pdf", l[1].SubjectName);
        Assert.Equal("Programmation C", l[1].Course);
        Assert.Equal("Semestre 1", l[1].Semester);
    }

    [Fact]
    public void NewFile_ExtensionCannotEscapeDir()
    {
        var dir = _ws.Dir(_ws.Create(_course, "TD09"));
        _ws.NewFolder(dir, "x");
        string? p = null;
        try { p = _ws.NewFile(dir, "x", @"./../../evil"); } catch (Exception e) when (e is IOException or ArgumentException) { }
        if (p != null) Assert.Equal(Path.GetFullPath(dir), Path.GetDirectoryName(Path.GetFullPath(p)));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(dir)!));
        Assert.Empty(Directory.GetFiles(dir, "*evil*", SearchOption.AllDirectories).Where(f => Path.GetDirectoryName(f) != dir));
    }

    [Fact]
    public void Create_DottedNameTwice_GetsSuffixAtEnd()
    {
        _ws.Create(_course, "SAE1.04");
        Assert.Equal("SAE1.04 (2)", _ws.Create(_course, "SAE1.04").Name);
    }

    [Fact]
    public void Rename_OntoExistingName_Throws()
    {
        var dir = _ws.Dir(_ws.Create(_course, "TD09"));
        var a = _ws.NewFile(dir, "a", ".c");
        _ws.NewFile(dir, "b", ".c");
        Assert.Equal("Un élément porte déjà ce nom", Assert.Throws<IOException>(() => _ws.Rename(a, "b.c")).Message);
        Assert.Equal("Un élément porte déjà ce nom", Assert.Throws<IOException>(() => _ws.Rename(a, "a.c")).Message);
    }
}
