using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;

namespace CampusManager.App.Services;

/// <summary>Actions Windows sur les vrais fichiers.</summary>
public static class Shell
{
    /// <summary>Ouvre avec le logiciel associé. Retourne un message d'erreur, ou null.</summary>
    public static string? Open(string path)
    {
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return "fichier introuvable";
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OpenAsInfo { public string File; public string? Class; public int Flags; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHOpenWithDialog(IntPtr hwnd, ref OpenAsInfo info);

    const int OaifAllowRegistration = 0x1, OaifExec = 0x4; // case « Toujours utiliser » + ouverture immédiate

    /// <summary>Dialogue Windows « Ouvrir avec » : choisir le logiciel. Retourne un message d'erreur, ou null (aussi si annulé).</summary>
    public static string? OpenWith(string path, IntPtr owner = default)
    {
        if (!File.Exists(path)) return "fichier introuvable";
        var info = new OpenAsInfo { File = path, Flags = OaifAllowRegistration | OaifExec };
        var hr = SHOpenWithDialog(owner, ref info);
        const int Cancelled = unchecked((int)0x800704C7);
        return hr >= 0 || hr == Cancelled ? null : $"erreur Windows 0x{hr:X8}";
    }

    public static void Reveal(string path)
    {
        try { Process.Start("explorer.exe", File.Exists(path) ? $"/select,\"{path}\"" : $"\"{Path.GetDirectoryName(path)}\""); }
        catch { /* Explorateur indisponible */ }
    }

    public static void Trash(string path) =>
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);

    public static void TrashFolder(string dir) =>
        FileSystem.DeleteDirectory(dir, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);

    static string? _vsCode;
    static bool _vsCodeDone;

    /// <summary>Chemin de VS Code (jamais VSCodium), ou null s'il n'est pas installé. Résultat en cache.</summary>
    public static string? VsCodePath()
    {
        if (_vsCodeDone) return _vsCode;
        _vsCodeDone = true;
        string[] known =
        [
            Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? "", "Microsoft VS Code", "Code.exe"),
        ];
        _vsCode = known.FirstOrDefault(File.Exists);
        if (_vsCode != null) return _vsCode;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var name in new[] { "code.cmd", "code.exe" })
                try
                {
                    var p = Path.Combine(dir.Trim().Trim('"'), name);
                    if (!File.Exists(p)) continue;
                    // code.cmd est dans le sous-dossier « bin » de VS Code : Code.exe est un dossier plus haut.
                    var exe = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dir.Trim().Trim('"'))) ?? "", "Code.exe");
                    return _vsCode = File.Exists(exe) ? exe : p;
                }
                catch { /* entrée PATH invalide */ }
        return null;
    }

    /// <summary>Ouvre un fichier ou un dossier dans VS Code. Retourne un message d'erreur, ou null.</summary>
    public static string? OpenInVsCode(string path)
    {
        if (VsCodePath() is not { } exe) return "VS Code n'est pas installé";
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add(path);
            Process.Start(psi);
            return null;
        }
        catch (Exception e) { return e.Message; }
    }
}
