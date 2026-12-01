using CampusManager.Core.Queries;

namespace CampusManager.Shared;

/// <summary>Formatage commun (dates, tailles, échéances), repris de l'interface Electron (util.ts).</summary>
public static class Fmt
{
    static readonly System.Globalization.CultureInfo Fr = new("fr-FR");

    public static string Size(long b) =>
        b < 1024 ? $"{b} o" : b < 1048576 ? $"{Math.Round(b / 1024.0):0} Ko" : $"{b / 1048576.0:0.0} Mo".Replace('.', ',');

    static DateTime Local(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
    public static string Date(long? t, bool withTime = false) =>
        t == null ? "—" : Local(t.Value).ToString(withTime ? "d MMM, HH:mm" : "d MMM yyyy", Fr);

    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Temps restant calculé depuis la vraie date limite.</summary>
    public static string TimeLeft(long? due)
    {
        if (due == null) return "Pas de date limite";
        var s = due.Value - Now();
        var abs = Math.Abs(s);
        var txt = abs < 3600 ? $"{Math.Max(1, Math.Round(abs / 60.0))} min" : abs < 86400 ? $"{Math.Round(abs / 3600.0)} h" : $"{Math.Round(abs / 86400.0)} j";
        return s < 0 ? $"En retard de {txt}" : $"Dans {txt}";
    }

    /// <summary>late | 24h | 48h | 7d | later | none</summary>
    public static string Urgency(AssignmentItem a)
    {
        if (a.Status == "done" || a.DueAt == null) return "none";
        if (a.Late) return "late";
        var h = (a.DueAt.Value - Now()) / 3600.0;
        return h <= 24 ? "24h" : h <= 48 ? "48h" : h <= 168 ? "7d" : "later";
    }
    public static string UrgencyLabel(string u) => u switch { "late" => "En retard", "24h" => "< 24 h", "48h" => "< 48 h", "7d" => "< 7 jours", _ => "" };
    public static string StatusLabel(string s) => s switch { "doing" => "En cours", "done" => "Terminé", _ => "À faire" };

    static readonly (string Kind, string[] Exts, string Color)[] Kinds =
    [
        ("pdf", ["pdf"], "#ef5b5b"),
        ("doc", ["doc", "docx", "odt", "rtf"], "#4c8dff"),
        ("ppt", ["ppt", "pptx", "odp"], "#f08a3c"),
        ("xls", ["xls", "xlsx", "ods", "csv"], "#3fb37f"),
        ("zip", ["zip", "rar", "7z", "gz", "tar"], "#d9a93f"),
        ("img", ["png", "jpg", "jpeg", "gif", "svg", "webp", "bmp"], "#2bb3c0"),
        ("code", ["c", "h", "cpp", "py", "js", "ts", "html", "css", "sql", "java", "json", "xml"], "#a274f0"),
        ("txt", ["txt", "md"], "#9aa3b2"),
    ];
    public static string KindColor(string ext) => Kinds.FirstOrDefault(k => k.Exts.Contains(ext)).Color ?? "#7d8597";

    /// <summary>Couleur propre à chaque catégorie, pour distinguer d'un coup d'œil cours, TD, TP…</summary>
    static readonly Dictionary<string, string> CategoryColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Cours"] = "#4c8dff",                     // bleu
        ["TD"] = "#a274f0",                        // violet
        ["TP"] = "#3fb37f",                        // vert
        ["Exercices"] = "#2bb3c0",                 // cyan
        ["Devoirs"] = "#f08a3c",                   // orange
        ["Projets"] = "#e45f9c",                   // rose
        ["Corrections"] = "#d9a93f",               // jaune
        ["Documents complémentaires"] = "#8a93a6", // gris bleuté
        ["À classer"] = "#f2545b",                 // rouge : à traiter
    };
    const string NeutralColor = "#7d8597";
    public static string CategoryColor(string category) => CategoryColors.GetValueOrDefault(category, NeutralColor);

    public static readonly string[] Categories = ["Cours", "TD", "TP", "Exercices", "Devoirs", "Projets", "Corrections", "Documents complémentaires", "À classer"];

    /// <summary>Bilan d'un dépôt de fichiers sur une matière (« 2 fichier(s) ajouté(s) · 1 déjà présent(s) »).</summary>
    public static string DescribeDrop(Core.Library.DropResult r)
    {
        var parts = new List<string>();
        if (r.Imported > 0) parts.Add($"{r.Imported} fichier(s) ajouté(s)");
        if (r.Moved > 0) parts.Add($"{r.Moved} déplacé(s)");
        if (r.Duplicates > 0) parts.Add($"{r.Duplicates} déjà présent(s)");
        if (r.Skipped.Count > 0) parts.Add($"ignorés : {string.Join(", ", r.Skipped)}");
        return parts.Count > 0 ? string.Join(" · ", parts) : "Rien à faire : déjà au bon endroit";
    }
}
