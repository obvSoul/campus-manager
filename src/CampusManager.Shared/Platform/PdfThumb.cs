using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace CampusManager.Shared.Platform;

/// <summary>Aperçu de la 1ʳᵉ page d'un PDF sous Linux, rendu par <c>pdftoppm</c> (Poppler) et gardé en cache.</summary>
public static class PdfThumb
{
    /// <returns>Chemin du PNG, ou null (PDF absent, Poppler absent, PDF illisible).</returns>
    /// <param name="run">Lance pdftoppm avec ces arguments et renvoie son code de sortie (remplaçable pour les tests).</param>
    public static string? Render(string pdfPath, string cacheDir, int width = 360, Func<string[], int>? run = null)
    {
        try
        {
            if (!File.Exists(pdfPath)) return null;
            // Une entrée de cache par fichier et par version (date de modification).
            var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{pdfPath}|{File.GetLastWriteTimeUtc(pdfPath).Ticks}|{width}")))[..24];
            var prefix = Path.Combine(cacheDir, key);
            var png = prefix + ".png";
            if (File.Exists(png)) return png;
            Directory.CreateDirectory(cacheDir);
            string[] args = ["-png", "-f", "1", "-l", "1", "-singlefile", "-scale-to-x", width.ToString(), "-scale-to-y", "-1", pdfPath, prefix];
            return (run ?? RunPdftoppm)(args) == 0 && File.Exists(png) ? png : null;
        }
        catch { return null; }
    }

    static int RunPdftoppm(string[] args)
    {
        var psi = new ProcessStartInfo("pdftoppm") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("pdftoppm");
        p.StandardError.ReadToEnd();
        if (!p.WaitForExit(15_000)) { p.Kill(); return 124; }
        return p.ExitCode;
    }
}
