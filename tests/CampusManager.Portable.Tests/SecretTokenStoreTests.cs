using CampusManager.Shared.Platform;

namespace CampusManager.Tests;

public sealed class SecretTokenStoreTests : IDisposable
{
    readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>Faux secret-tool : trousseau en mémoire.</summary>
    sealed class FakeKeyring
    {
        public string? Secret;
        public List<string> Calls = [];
        public (int, string) Run(string[] args, string? stdin)
        {
            Calls.Add(args[0]);
            switch (args[0])
            {
                case "store": Secret = stdin; return (0, "");
                case "lookup": return Secret == null ? (1, "") : (0, Secret);
                case "clear": Secret = null; return (0, "");
                default: return (2, "");
            }
        }
    }

    static (int, string) NoKeyring(string[] args, string? stdin) => (1, "");

    [Fact]
    public void NoKeyring_TokenKeptInPrivateFile()
    {
        var s = new SecretTokenStore(_t.Path, NoKeyring);
        s.Save("abc");
        Assert.Equal("abc", new SecretTokenStore(_t.Path, NoKeyring).Load());
        Assert.True(File.Exists(_t.Combine("token")));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_t.Combine("token")));
    }

    [Fact]
    public void NoKeyring_ClearForgetsToken()
    {
        var s = new SecretTokenStore(_t.Path, NoKeyring);
        s.Save("abc");
        s.Clear();
        Assert.Null(s.Load());
        Assert.False(File.Exists(_t.Combine("token")));
    }

    [Fact]
    public void Keyring_TokenNeverWrittenToDisk()
    {
        var k = new FakeKeyring();
        var s = new SecretTokenStore(_t.Path, k.Run);
        s.Save("abc");
        Assert.Equal("abc", k.Secret);
        Assert.False(File.Exists(_t.Combine("token")));
        Assert.Equal("abc", s.Load());
        s.Clear();
        Assert.Null(s.Load());
    }

    [Fact]
    public void Keyring_OldFileTokenRemovedOnSave()
    {
        new SecretTokenStore(_t.Path, NoKeyring).Save("ancien");
        var k = new FakeKeyring();
        new SecretTokenStore(_t.Path, k.Run).Save("nouveau");
        Assert.False(File.Exists(_t.Combine("token")));
        Assert.Equal("nouveau", new SecretTokenStore(_t.Path, k.Run).Load());
    }

    [Fact]
    public void ToolMissing_NoCrash() =>
        // secret-tool absent : Process.Start lève une exception, traitée comme « pas de trousseau ».
        Assert.Null(new SecretTokenStore(_t.Path, (_, _) => throw new System.ComponentModel.Win32Exception("absent")).Load());
}
