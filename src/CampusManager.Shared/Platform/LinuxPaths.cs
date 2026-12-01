using System.Diagnostics;

namespace CampusManager.Shared.Platform;

/// <summary>Dossiers de l'appli sous Linux, selon les conventions XDG (Fedora/GNOME).</summary>
public static class LinuxPaths
{
    /// <summary>Base, journaux, cache : <c>$CAMPUS_DATA_DIR</c>, sinon <c>$XDG_DATA_HOME/campus-manager</c>, sinon <c>~/.local/share/campus-manager</c>.</summary>
    public static string DataDir(Func<string, string?> env)
    {
        if (env("CAMPUS_DATA_DIR") is { Length: > 0 } explicitDir) return explicitDir;
        var dataHome = env("XDG_DATA_HOME") is { Length: > 0 } x ? x : Join(Home(env), ".local/share");
        return Join(dataHome, "campus-manager");
    }

    /// <summary>
    /// Dossier des cours : « Campus Manager » dans le dossier Documents de l'utilisateur (nom traduit compris).
    /// <paramref name="xdgUserDir"/> donne la réponse de <c>xdg-user-dir DOCUMENTS</c>, ou null s'il n'est pas disponible.
    /// </summary>
    public static string DocumentsDir(Func<string, string?> env, Func<string?> xdgUserDir)
    {
        var home = Home(env);
        var docs = xdgUserDir()?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(docs) || docs == home.TrimEnd('/')) docs = Join(home, "Documents");
        return Join(docs, "Campus Manager");
    }

    /// <summary>Réponse de <c>xdg-user-dir DOCUMENTS</c>, ou null si l'outil manque ou échoue.</summary>
    public static string? XdgDocuments()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("xdg-user-dir", "DOCUMENTS") { RedirectStandardOutput = true, UseShellExecute = false });
            if (p == null) return null;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            return p.ExitCode == 0 ? output : null;
        }
        catch { return null; }
    }

    static string Home(Func<string, string?> env) => env("HOME") is { Length: > 0 } h ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // Toujours « / » : ces chemins sont des chemins Linux, même quand les tests tournent sous Windows.
    static string Join(string a, string b) => a.TrimEnd('/') + "/" + b;
}
