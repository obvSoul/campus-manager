using System.Diagnostics;

namespace CampusManager.Shared.Platform;

/// <summary>
/// Jeton EPREL dans le trousseau GNOME (libsecret, via <c>secret-tool</c>). Sans trousseau disponible
/// (session sans GNOME Keyring), repli sur un fichier lisible par l'utilisateur seul (mode 0600).
/// </summary>
/// <param name="run">Lance <c>secret-tool</c> avec ces arguments et cette entrée ; renvoie le code de sortie et la sortie.</param>
public sealed class SecretTokenStore(string dataDir, Func<string[], string?, (int Exit, string Out)> run) : ITokenStore
{
    static readonly string[] Attributes = ["app", "campus-manager"];

    public SecretTokenStore(string dataDir) : this(dataDir, RunSecretTool) { }

    string FilePath => Path.Combine(dataDir, "token");

    (int Exit, string Out) Tool(string[] args, string? stdin = null)
    {
        try { return run(args, stdin); }
        catch { return (127, ""); } // secret-tool absent
    }

    public string? Load()
    {
        var (exit, output) = Tool(["lookup", .. Attributes]);
        if (exit == 0 && output.Trim() is { Length: > 0 } token) return token;
        try { return File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim() is { Length: > 0 } t ? t : null : null; }
        catch { return null; }
    }

    public void Save(string token)
    {
        if (Tool(["store", "--label=Campus Manager (EPREL)", .. Attributes], token).Exit == 0)
        {
            DeleteFile();
            return;
        }
        Directory.CreateDirectory(dataDir);
        // Créé directement en 0600 : le jeton n'est jamais lisible par les autres, même un instant.
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var w = new StreamWriter(new FileStream(FilePath, options))) w.Write(token);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public void Clear()
    {
        Tool(["clear", .. Attributes]);
        DeleteFile();
    }

    void DeleteFile() { try { File.Delete(FilePath); } catch { /* déjà absent */ } }

    static (int, string) RunSecretTool(string[] args, string? stdin)
    {
        var psi = new ProcessStartInfo("secret-tool") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("secret-tool");
        if (stdin != null) p.StandardInput.Write(stdin);
        p.StandardInput.Close();
        var output = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(10_000)) { p.Kill(); return (124, ""); }
        return (p.ExitCode, output);
    }
}
