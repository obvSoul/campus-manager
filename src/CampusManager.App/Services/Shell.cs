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
}
