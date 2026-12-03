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
        Directory.Delete(_ws.Dir(w), true); // l'appelant a mis le dossier à la corbeille (sinon le disque fait foi : il serait repris)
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
        Assert.DoesNotContain(Directory.GetFiles(dir, "*evil*", SearchOption.AllDirectories), f => Path.GetDirectoryName(f) != dir);
    }

    string WorkRoot => Path.Combine(_lib.Root, "Semestre 1", "Programmation C", "Mon travail");

    [Fact]
    public void RelocateCourse_CarriesWorkspaceRelDirAndEmptyFolders()
    {
        var w = _ws.Create(_course, "TD09");
        var dir = _ws.Dir(w);
        _ws.NewFile(dir, "main", ".c");
        Directory.CreateDirectory(Path.Combine(dir, "vide", "encore plus vide"));
        _lib.RelocateCourse(_course, "Semestre 2", "Prog C");
        var w2 = _ws.Get(w.Id);
        Assert.Equal(Path.Combine("Semestre 2", "Prog C", "Mon travail", "TD09"), w2.RelDir);
        Assert.True(File.Exists(Path.Combine(_ws.Dir(w2), "main.c")));
        Assert.True(Directory.Exists(Path.Combine(_ws.Dir(w2), "vide", "encore plus vide")));
        Assert.Equal(Path.Combine(w2.RelDir, "main.c"), _db.Scalar<string>("SELECT local_path FROM files"));
        Assert.False(Directory.Exists(Path.Combine(_lib.Root, "Semestre 1")));
        Assert.Single(_ws.List());
    }

    [Fact]
    public void List_AdoptsFolderWithoutRow()
    {
        Directory.CreateDirectory(Path.Combine(WorkRoot, "TP02"));
        File.WriteAllText(Path.Combine(WorkRoot, "TP02", "exo.py"), "x");
        File.WriteAllText(Path.Combine(WorkRoot, "perdu.txt"), "pas un espace"); // un fichier n'est pas un espace
        var it = Assert.Single(_ws.List());
        Assert.Equal("TP02", it.W.Name);
        Assert.Equal(_course, it.W.CourseId);
        Assert.Null(it.W.SubjectFileId);
        Assert.Equal(Path.Combine("Semestre 1", "Programmation C", "Mon travail", "TP02"), it.W.RelDir);
        Assert.Single(_ws.List()); // pas de doublon au passage suivant
    }

    [Fact]
    public void List_RestoredFolderReappears()
    {
        var w = _ws.Create(_course, "TD09", Subject("td9.pdf"));
        var dir = _ws.Dir(w);
        _ws.NewFile(dir, "main", ".c");
        var bin = Path.Combine(_t.Path, "corbeille");
        Directory.Move(dir, bin);   // « Supprimer l'espace » : le dossier part à la corbeille…
        _ws.Remove(w.Id);
        Assert.Empty(_ws.List());
        Directory.Move(bin, dir);   // …puis il est restauré depuis la Corbeille
        var it = Assert.Single(_ws.List());
        Assert.Equal("TD09", it.W.Name);
        Assert.Equal(w.RelDir, it.W.RelDir);
    }

    [Fact]
    public void Create_NeverReusesAnotherRowsRelDir()
    {
        var a = _ws.Create(_course, "TD09");
        Directory.Delete(_ws.Dir(a)); // dossier disparu : la ligne reste (« dossier disparu »)
        var b = _ws.Create(_course, "TD09");
        Assert.NotEqual(a.RelDir, b.RelDir, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("TD09 (2)", b.Name);
        Assert.Equal(2, _ws.List().Count);
    }

    [Fact]
    public void Remove_RowSharingFolder_LeavesOtherRowsFiles()
    {
        var a = _ws.Create(_course, "TD09");
        _ws.NewFile(_ws.Dir(a), "main", ".c");
        // Ancienne base : deux lignes sur le même dossier.
        var dup = _db.Insert("INSERT INTO workspaces(course_id,name,rel_dir,created_at) VALUES(@c,'TD09',@r,0)", new { c = _course, r = a.RelDir });
        Assert.True(_ws.DirShared(_ws.Get(dup)));
        _ws.Remove(dup);
        Assert.Equal(0L, _db.Scalar<long>("SELECT COUNT(*) FROM files WHERE user_deleted=1"));
        Assert.False(_ws.DirShared(a));
    }

    [Fact]
    public async Task List_DoesNotBlockWhileAPassHoldsTheGate()
    {
        _ws.Create(_course, "TD09");
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var pass = Task.Run(() => { lock (_lib.Gate) { held.Set(); release.Wait(10_000); } }); // passage sur le disque en cours
        Assert.True(held.Wait(5_000));
        var list = Task.Run(_ws.List);
        var done = await Task.WhenAny(list, Task.Delay(1_000)) == list;
        release.Set();
        await pass;
        Assert.True(done, "List() a attendu le verrou de la bibliothèque");
        Assert.Single(await list);
    }

    [Fact]
    public void RelocateCourse_NeverTakesAnotherRowsRelDir()
    {
        var w = _ws.Create(_course, "TD09");
        // Ligne périmée dont le dossier (disparu) est exactement la destination du déplacement.
        _db.Execute("INSERT INTO workspaces(course_id,name,rel_dir,created_at) VALUES(@c,'TD09',@r,0)",
            new { c = _course, r = Path.Combine("Semestre 2", "Prog C", "Mon travail", "TD09") });
        _lib.RelocateCourse(_course, "Semestre 2", "Prog C");
        var w2 = _ws.Get(w.Id);
        Assert.Equal(Path.Combine("Semestre 2", "Prog C", "Mon travail", "TD09 (2)"), w2.RelDir);
        Assert.Equal("TD09 (2)", w2.Name);
        Assert.True(Directory.Exists(_ws.Dir(w2)));
    }

    [Fact]
    public void NewFile_NameAlreadyEndingWithExtension_NotDoubled()
    {
        var dir = _ws.Dir(_ws.Create(_course, "TD09"));
        Assert.Equal("exo.py", Path.GetFileName(_ws.NewFile(dir, "exo.py", ".py")));
        Assert.Equal("main.C", Path.GetFileName(_ws.NewFile(dir, "main.C", "c")));
        Assert.Equal("notes.txt.py", Path.GetFileName(_ws.NewFile(dir, "notes.txt", ".py")));
    }

    [Fact]
    public void ForgetGone_PartialTrash_OnlyMarksFilesReallyGone()
    {
        var dir = _ws.Dir(_ws.Create(_course, "TD09"));
        var sub = _ws.NewFolder(dir, "src");
        var a = _ws.NewFile(sub, "a", ".c");
        _ws.NewFile(sub, "b", ".c"); // resté sur le disque (ouvert dans un éditeur, par exemple)
        File.Delete(a);               // parti à la corbeille
        Assert.Equal(1, _ws.ForgetGone(sub));
        Assert.Equal(["a.c"], _db.All<string>("SELECT original_name FROM files WHERE user_deleted=1"));
    }

    [Fact]
    public void JunkFilesInsideWorkspace_AreNotAdopted()
    {
        var dir = _ws.Dir(_ws.Create(_course, "TD09"));
        void Put(string rel) { var p = Path.Combine(dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, "x"); }
        Put("main.py");
        Put(Path.Combine("bin", "prog.exe"));       // bin/obj restent des dossiers ordinaires
        Put(Path.Combine(".git", "HEAD"));
        Put(Path.Combine(".venv", "lib", "site.py"));
        Put(Path.Combine("venv", "pyvenv.cfg"));
        Put(Path.Combine("node_modules", "a", "index.js"));
        Put(Path.Combine("__pycache__", "main.cpython-312.pyc"));
        Put(Path.Combine(".vscode", "settings.json"));
        Put(Path.Combine(".idea", "workspace.xml"));
        Put("module.pyc");
        Put("base.sqlite-journal");
        Put("~$rapport.docx");
        Put("gros.zip.part");
        Put("desktop.ini");
        Put("Thumbs.db");
        _lib.Rescan();
        Assert.Equal(["main.py", "prog.exe"], _db.All<string>("SELECT original_name FROM files ORDER BY original_name"));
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
