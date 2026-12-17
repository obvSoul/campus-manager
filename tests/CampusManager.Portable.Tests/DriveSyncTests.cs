using System.Security.Cryptography;
using CampusManager.Core.Cloud;
using CampusManager.Core.Db;
using CampusManager.Core.Library;

namespace CampusManager.Tests;

/// <summary>Faux Drive en mémoire, partagé par deux « PC ».</summary>
sealed class FakeDrive : IDriveApi
{
    public readonly Dictionary<string, (string Id, byte[] Data)> Files = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<string> Trashed = [];
    int _next;

    static string Md5(byte[] d) => Convert.ToHexStringLower(MD5.HashData(d));
    RemoteFile R(string rel) => new(Files[rel].Id, rel, Md5(Files[rel].Data), DateTime.UtcNow.Ticks, Files[rel].Data.Length);

    public Task<List<RemoteFile>> ListAsync(CancellationToken ct = default) => Task.FromResult(Files.Keys.Select(R).ToList());
    public Task<RemoteFile> UploadAsync(string relPath, string localPath, string? existingId, CancellationToken ct = default)
    {
        var id = existingId ?? $"f{++_next}";
        if (existingId != null) { var k = Files.First(x => x.Value.Id == existingId).Key; Files.Remove(k); }
        Files[relPath] = (id, File.ReadAllBytes(localPath));
        return Task.FromResult(R(relPath));
    }
    public Task DownloadAsync(string id, string destPath, CancellationToken ct = default)
    {
        File.WriteAllBytes(destPath, Files.Values.First(v => v.Id == id).Data);
        return Task.CompletedTask;
    }
    public Task TrashAsync(string id, CancellationToken ct = default)
    {
        var k = Files.First(x => x.Value.Id == id).Key; Files.Remove(k); Trashed.Add(k);
        return Task.CompletedTask;
    }
    public string Text(string rel) => System.Text.Encoding.UTF8.GetString(Files[rel].Data);
}

public sealed class DriveSyncTests : IDisposable
{
    sealed class Pc : IDisposable
    {
        public readonly Db Db = Db.Open(":memory:");
        public readonly Library Lib;
        public Pc(TempDir t, string name) => Lib = new(Db, t.Combine(name));
        public readonly List<string> Trashed = [];
        public string P(string rel) => Path.Combine(Lib.Root, rel.Replace('/', Path.DirectorySeparatorChar));
        public void Write(string rel, string text) { Directory.CreateDirectory(Path.GetDirectoryName(P(rel))!); File.WriteAllText(P(rel), text); }
        public string Read(string rel) => File.ReadAllText(P(rel));
        public Task<DriveReport> Sync(FakeDrive d) => DriveSync.RunAsync(d, Db, Lib, p => { Trashed.Add(p); File.Delete(p); return true; });
        public void Dispose() => Db.Dispose();
    }

    readonly TempDir _t = new();
    readonly FakeDrive _drive = new();
    readonly Pc _a, _b;

    public DriveSyncTests() { _a = new(_t, "pcA"); _b = new(_t, "pcB"); }
    public void Dispose() { _a.Dispose(); _b.Dispose(); _t.Dispose(); }

    const string Work = "Semestre 1/R1.04/Mon travail/TP1/script.sh";

    [Fact]
    public async Task FilesTravelFromOnePcToTheOther()
    {
        _a.Write(Work, "echo a");
        _a.Write("Semestre 1/R1.04/Cours/memo.pdf", "PDF");
        var r = await _a.Sync(_drive);
        Assert.Equal(2, r.Uploaded);
        Assert.Equal("echo a", _drive.Text(Work));

        var r2 = await _b.Sync(_drive);
        Assert.Equal(2, r2.Downloaded);
        Assert.Equal("echo a", _b.Read(Work));
        Assert.Empty(r2.Errors);

        // Rien n'a changé : un second passage ne transfère rien.
        var r3 = await _a.Sync(_drive);
        Assert.Equal((0, 0), (r3.Uploaded, r3.Downloaded));
    }

    [Fact]
    public async Task ModificationOnOnePcReachesTheOther()
    {
        _a.Write(Work, "v1");
        await _a.Sync(_drive); await _b.Sync(_drive);
        _b.Write(Work, "v2 depuis B");
        Assert.Equal(1, (await _b.Sync(_drive)).Uploaded);
        Assert.Equal(1, (await _a.Sync(_drive)).Downloaded);
        Assert.Equal("v2 depuis B", _a.Read(Work));
    }

    [Fact]
    public async Task BothChangedKeepsBothVersions()
    {
        _a.Write(Work, "v1");
        await _a.Sync(_drive); await _b.Sync(_drive);
        _a.Write(Work, "version A"); await _a.Sync(_drive);
        _b.Write(Work, "version B");
        var r = await _b.Sync(_drive);
        Assert.Equal(1, r.Conflicts);
        var copy = "Semestre 1/R1.04/Mon travail/TP1/script (conflit Drive).sh";
        Assert.Equal("version A", _b.Read(copy));
        Assert.Equal("version B", _b.Read(Work));
        Assert.Equal("version B", _drive.Text(Work));
        Assert.Equal("version A", _drive.Text(copy));
    }

    [Fact]
    public async Task DeletionGoesToTheTrashOnTheOtherSide()
    {
        _a.Write(Work, "x");
        await _a.Sync(_drive); await _b.Sync(_drive);
        File.Delete(_a.P(Work));
        Assert.Equal(1, (await _a.Sync(_drive)).TrashedRemote);
        Assert.Contains(Work, _drive.Trashed);
        Assert.Equal(1, (await _b.Sync(_drive)).TrashedLocal);
        Assert.False(File.Exists(_b.P(Work)));
        Assert.Single(_b.Trashed);
    }

    [Fact]
    public async Task FileChangedAfterRemoteDeletionIsKept()
    {
        _a.Write(Work, "x");
        await _a.Sync(_drive); await _b.Sync(_drive);
        File.Delete(_a.P(Work)); await _a.Sync(_drive);
        _b.Write(Work, "modifié sur B");
        var r = await _b.Sync(_drive);
        Assert.Equal((0, 1), (r.TrashedLocal, r.Uploaded));
        Assert.Equal("modifié sur B", _drive.Text(Work));
    }

    [Fact]
    public async Task EmptiedRootNeverWipesTheDrive()
    {
        for (int i = 0; i < 12; i++) _a.Write($"Semestre 1/R1.04/TP/f{i}.txt", $"{i}");
        await _a.Sync(_drive);
        foreach (var f in Directory.GetFiles(_a.Lib.Root, "*", SearchOption.AllDirectories)) File.Delete(f);
        var r = await _a.Sync(_drive);
        Assert.Equal(0, r.TrashedRemote);
        Assert.Equal(12, r.Downloaded); // tout revient du Drive
        Assert.NotEmpty(r.Errors);
    }

    [Fact]
    public async Task IgnoredFilesStayLocal()
    {
        _a.Write("Semestre 1/R1.04/TP/~$rapport.docx", "verrou");
        _a.Write("Semestre 1/R1.04/Mon travail/p/.git/config", "git");
        _a.Write("Semestre 1/R1.04/TP/cours.pdf.part", "en cours");
        Assert.Equal(0, (await _a.Sync(_drive)).Uploaded);
    }

    [Theory]
    [InlineData("a/b.txt", "a/b (conflit Drive).txt")]
    [InlineData("Makefile", "Makefile (conflit Drive)")]
    public void ConflictNames(string rel, string expected) => Assert.Equal(expected, DriveSync.ConflictName(rel, _ => false));
}
