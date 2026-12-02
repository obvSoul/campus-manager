using System.Diagnostics;
using System.Runtime.InteropServices;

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

    // SHFileOperation : la structure est compactée sur 1 octet en 32 bits, alignée normalement en 64 bits (shellapi.h).
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileOp64 { public IntPtr Hwnd; public uint Func; public string From; public string? To; public ushort Flags; public int Aborted; public IntPtr NameMappings; public string? Title; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct FileOp32 { public IntPtr Hwnd; public uint Func; public string From; public string? To; public ushort Flags; public int Aborted; public IntPtr NameMappings; public string? Title; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    static extern int SHFileOperation64(ref FileOp64 op);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    static extern int SHFileOperation32(ref FileOp32 op);

    const uint FoDelete = 0x3;
    // Corbeille ; pas de 2ᵉ « Voulez-vous… » (déjà demandé) ; MAIS avertissement Windows si l'élément ne peut pas
    // aller à la corbeille (trop gros, clé USB, réseau) : jamais de suppression définitive silencieuse.
    const ushort FofAllowUndo = 0x40, FofNoConfirmation = 0x10, FofWantNukeWarning = 0x4000;

    /// <summary>
    /// Met un fichier ou un dossier à la corbeille Windows. Retourne vrai seulement s'il n'existe plus ensuite ;
    /// faux si l'utilisateur a annulé (par exemple à l'avertissement de suppression définitive) ou en cas d'échec,
    /// éventuellement partiel pour un dossier : l'appelant ne doit alors oublier que ce qui est vraiment parti.
    /// </summary>
    public static bool Trash(string path, IntPtr owner = default)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Path.Exists(full)) return true;
        var from = full + "\0"; // liste terminée par deux \0 (le second est ajouté par le marshalling)
        const ushort flags = FofAllowUndo | FofNoConfirmation | FofWantNukeWarning;
        if (IntPtr.Size == 8)
        {
            var op = new FileOp64 { Hwnd = owner, Func = FoDelete, From = from, Flags = flags };
            SHFileOperation64(ref op);
        }
        else
        {
            var op = new FileOp32 { Hwnd = owner, Func = FoDelete, From = from, Flags = flags };
            SHFileOperation32(ref op);
        }
        return !Path.Exists(full);
    }

    public static bool TrashFolder(string dir, IntPtr owner = default) => Trash(dir, owner);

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
