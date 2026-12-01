using CampusManager.Core.Queries;

namespace CampusManager.Shared;

/// <summary>Tri des listes de fichiers (7 critères), commun aux versions Windows et GNOME. Réglage <c>settings.uiSort</c>.</summary>
public static class FileSort
{
    public static readonly (string Key, string Label)[] Keys =
    [
        ("name", "Nom"), ("addedAt", "Date d'ajout"), ("modified", "Date de modification"), ("size", "Taille"),
        ("ext", "Type de fichier"), ("category", "Catégorie (TD, TP…)"), ("course", "Matière"),
    ];

    /// <summary>Les dates et la taille commencent par le plus récent / le plus gros, le reste par ordre alphabétique.</summary>
    public static bool DefaultAsc(string key) => key is not ("addedAt" or "modified" or "size");

    /// <summary>Texte du bouton d'ordre, adapté au critère (« Plus récent d'abord », « A → Z »…).</summary>
    public static string DirectionLabel(string key, bool asc) => key switch
    {
        "addedAt" or "modified" => asc ? "Plus ancien d'abord" : "Plus récent d'abord",
        "size" => asc ? "Plus petit d'abord" : "Plus gros d'abord",
        _ => asc ? "A → Z" : "Z → A",
    };

    /// <summary>« clé:asc » ou « clé:desc » ; un réglage absent ou inconnu donne le tri par nom.</summary>
    public static (string Key, bool Asc) Parse(string? setting) =>
        setting?.Split(':') is [var k, var d] && Keys.Any(x => x.Key == k) ? (k, d == "asc") : ("name", true);

    public static string Format(string key, bool asc) => $"{key}:{(asc ? "asc" : "desc")}";

    /// <param name="modified">Date de modification du fichier sur le disque (lue seulement pour ce critère).</param>
    public static IEnumerable<FileItem> Apply(IEnumerable<FileItem> files, string key, bool asc, Func<FileItem, DateTime> modified)
    {
        // Textes : tri naturel (td1, td2… td10).
        var natural = NaturalComparer.Instance;
        Func<FileItem, string>? text = key switch
        {
            "ext" => f => f.Ext, "course" => f => f.Course, "category" => f => f.Category, "name" => f => f.Name, _ => null,
        };
        var cache = new Dictionary<long, DateTime>();
        Func<FileItem, IComparable> value = key switch
        {
            "addedAt" => f => f.AddedAt,
            "modified" => f => cache.TryGetValue(f.Id, out var t) ? t : cache[f.Id] = modified(f),
            _ => f => f.Size,
        };
        var sorted = text != null
            ? (asc ? files.OrderBy(text, natural) : files.OrderByDescending(text, natural))
            : (asc ? files.OrderBy(value) : files.OrderByDescending(value));
        return sorted.ThenBy(f => f.Name, natural); // à égalité : par nom
    }
}
