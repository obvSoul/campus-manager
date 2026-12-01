namespace CampusManager.Gnome;

/// <summary>Provisoire (remplacé par le trousseau GNOME à l'étape 4) : jeton dans un fichier lisible par l'utilisateur seul.</summary>
public sealed class FileTokenStore(string dataDir) : ITokenStore
{
    string File_ => Path.Combine(dataDir, "token");
    public string? Load() => File.Exists(File_) ? File.ReadAllText(File_).Trim() : null;
    public void Save(string token)
    {
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(File_, token);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(File_, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
    public void Clear() { try { File.Delete(File_); } catch { } }
}
