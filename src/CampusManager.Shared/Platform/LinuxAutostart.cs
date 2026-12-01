namespace CampusManager.Shared.Platform;

/// <summary>Démarrage avec la session GNOME : fichier <c>~/.config/autostart/campus-manager.desktop</c> (lancé caché).</summary>
/// <param name="configHome"><c>$XDG_CONFIG_HOME</c>, ou <c>~/.config</c>.</param>
/// <param name="exec">Chemin de l'exécutable (<c>/usr/bin/campus-manager</c> une fois installé).</param>
public sealed class LinuxAutostart(string configHome, string exec)
{
    string FilePath => Path.Combine(configHome, "autostart", "campus-manager.desktop");

    public bool IsEnabled => File.Exists(FilePath);

    public void Set(bool on)
    {
        if (!on) { try { File.Delete(FilePath); } catch { /* déjà absent */ } return; }
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var cmd = exec.Contains(' ') ? $"\"{exec}\"" : exec;
        File.WriteAllText(FilePath, $"""
            [Desktop Entry]
            Type=Application
            Name=Campus Manager
            Comment=Synchronisation EPREL en arrière-plan
            Exec={cmd} --hidden
            Icon=fr.campusmanager.App
            Terminal=false
            NoDisplay=true
            X-GNOME-Autostart-enabled=true

            """);
    }

    /// <summary><c>$XDG_CONFIG_HOME</c>, sinon <c>~/.config</c>.</summary>
    public static string ConfigHome(Func<string, string?> env) =>
        env("XDG_CONFIG_HOME") is { Length: > 0 } x ? x
        : Path.Combine(env("HOME") is { Length: > 0 } h ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
}
