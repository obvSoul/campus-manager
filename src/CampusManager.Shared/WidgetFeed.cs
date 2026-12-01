using System.Text.Json;
using CampusManager.Core.Queries;

namespace CampusManager.Shared;

/// <summary>
/// Données du widget de bureau Linux (Quickshell), écrites dans <c>&lt;données&gt;/widget.json</c> :
/// textes déjà mis en forme (le widget n'a rien à calculer) et réglages.
/// Écriture atomique : le widget ne lit jamais un fichier à moitié écrit.
/// </summary>
public static class WidgetFeed
{
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string FilePath(string dataDir) => Path.Combine(dataDir, "widget.json");

    public static void Write(string dataDir, WidgetData d, WidgetSettings s, long now)
    {
        object File(FileItem f) => new { id = f.Id, name = f.Name, ext = f.Ext, category = f.Category, color = Fmt.CategoryColor(f.Category), course = f.Course, path = f.Path };
        var feed = new
        {
            generatedAt = now,
            settings = new
            {
                enabled = s.Enabled, opacity = s.Opacity, theme = s.Theme, corner = s.Corner, margin = s.Margin,
                sections = new { assignments = s.Sections.Assignments, work = s.Sections.Work, recent = s.Sections.Recent, progress = s.Sections.Progress },
            },
            assignments = s.Sections.Assignments
                ? d.Assignments.Select(a => (object)new { id = a.Id, name = a.Name, course = a.Course, dueAt = a.DueAt, urgency = Fmt.Urgency(a), left = Fmt.TimeLeft(a.DueAt), status = a.Status }).ToList()
                : [],
            work = s.Sections.Work ? d.Work.Select(File).ToList() : [],
            recent = s.Sections.Recent ? d.Recent.Select(File).ToList() : [],
            progress = s.Sections.Progress ? (object)new { done = d.Progress.Done, open = d.Progress.Open, late = d.Progress.Late } : null,
            lastSync = d.LastSync is { } ls ? Fmt.Date(ls, true) : null,
        };
        Directory.CreateDirectory(dataDir);
        var target = FilePath(dataDir);
        var tmp = target + ".tmp";
        System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(feed, Json));
        System.IO.File.Move(tmp, target, overwrite: true);
    }
}
