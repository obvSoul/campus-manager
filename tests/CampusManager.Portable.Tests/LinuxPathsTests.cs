using CampusManager.Shared.Platform;

namespace CampusManager.Tests;

public class LinuxPathsTests
{
    static Func<string, string?> Env(params (string K, string V)[] vars) =>
        k => vars.FirstOrDefault(v => v.K == k).V;

    [Fact]
    public void DataDir_ExplicitVariableWins() =>
        Assert.Equal("/x", LinuxPaths.DataDir(Env(("CAMPUS_DATA_DIR", "/x"), ("HOME", "/home/a"))));

    [Fact]
    public void DataDir_FollowsXdgDataHome() =>
        Assert.Equal("/d/campus-manager", LinuxPaths.DataDir(Env(("XDG_DATA_HOME", "/d"), ("HOME", "/home/a"))));

    [Fact]
    public void DataDir_DefaultsToLocalShare() =>
        Assert.Equal("/home/a/.local/share/campus-manager", LinuxPaths.DataDir(Env(("HOME", "/home/a"))));

    [Fact]
    public void DocumentsDir_UsesXdgDocumentsFolder() =>
        Assert.Equal("/home/a/Documents/Campus Manager",
            LinuxPaths.DocumentsDir(Env(("HOME", "/home/a")), () => "/home/a/Documents"));

    [Fact]
    public void DocumentsDir_LocalizedXdgFolderKept() =>
        Assert.Equal("/home/a/Mes documents/Campus Manager",
            LinuxPaths.DocumentsDir(Env(("HOME", "/home/a")), () => "/home/a/Mes documents"));

    [Fact]
    public void DocumentsDir_NoXdgTool_FallsBackToHomeDocuments() =>
        Assert.Equal("/home/a/Documents/Campus Manager", LinuxPaths.DocumentsDir(Env(("HOME", "/home/a")), () => null));

    [Fact]
    public void DocumentsDir_XdgAnswersHome_FallsBackToHomeDocuments() =>
        // xdg-user-dir renvoie $HOME quand le dossier Documents n'est pas configuré.
        Assert.Equal("/home/a/Documents/Campus Manager", LinuxPaths.DocumentsDir(Env(("HOME", "/home/a")), () => "/home/a/"));
}
