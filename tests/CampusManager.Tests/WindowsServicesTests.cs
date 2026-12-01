using CampusManager.App.Services;

namespace CampusManager.Tests;

/// <summary>Services propres à Windows (DPAPI, clé Run).</summary>
public sealed class WindowsServicesTests : IDisposable
{
    readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void TokenRoundTrip_FileIsNotPlainText()
    {
        var s = new TokenStore(_t.Path);
        s.Save("SECRET123");
        Assert.Equal("SECRET123", new TokenStore(_t.Path).Load());
        Assert.DoesNotContain("SECRET123", File.ReadAllText(_t.Combine("token.bin")));
        s.Clear();
        Assert.Null(s.Load());
    }

    [Fact]
    public void AutostartCommandQuotesPathAndAddsHidden() =>
        Assert.Equal("\"C:\\Program Files\\Campus Manager\\Campus Manager.exe\" --hidden",
            Autostart.Command(@"C:\Program Files\Campus Manager\Campus Manager.exe"));

    [Fact]
    public void OpenWith_MissingFile_ReportsErrorWithoutDialog() =>
        Assert.Equal("fichier introuvable", Shell.OpenWith(_t.Combine("absent.sql")));
}
