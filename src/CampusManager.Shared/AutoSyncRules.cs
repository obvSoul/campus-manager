using System.Text.Json;
using CampusManager.Core.Queries;

namespace CampusManager.Shared;

/// <summary>Réglages des notifications (clé <c>settings.notifications</c>).</summary>
public sealed class NotifySettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Nouveaux fichiers trouvés par une synchro automatique.</summary>
    public bool NewFiles { get; set; } = true;
    /// <summary>Rappel 24 h avant la date limite d'un devoir non terminé.</summary>
    public bool Deadlines { get; set; } = true;

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    public static NotifySettings FromJson(string? s) { try { return s == null ? new() : JsonSerializer.Deserialize<NotifySettings>(s, Json) ?? new(); } catch { return new(); } }
    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>Règles de la synchronisation automatique et des notifications (sans minuterie ni affichage).</summary>
public static class AutoSyncRules
{
    public static readonly (int Minutes, string Label)[] Intervals =
    [
        (0, "Jamais"), (30, "Toutes les 30 minutes"), (60, "Toutes les heures"), (120, "Toutes les 2 heures"),
        (240, "Toutes les 4 heures"), (720, "Toutes les 12 heures"), (1440, "Une fois par jour"),
    ];
    public const int DefaultMinutes = 120;
    const int DeadlineHours = 24;

    // ---------- Logique pure (testée) ----------

    /// <summary>Faut-il synchroniser ? (dernière synchro ou tentative plus vieille que l'intervalle ; 0 = jamais)</summary>
    public static bool IsDue(long? last, int intervalMinutes, long now) =>
        intervalMinutes > 0 && (last == null || now - last.Value >= intervalMinutes * 60L);

    /// <summary>Devoirs non terminés dont la date limite tombe dans les 24 h, pas encore signalés.</summary>
    public static List<AssignmentItem> DueSoon(IEnumerable<AssignmentItem> list, long now, ISet<long> notified, int hours = DeadlineHours) =>
        list.Where(a => !a.Old && a.Status != "done" && a.DueAt is { } d && d > now && d - now <= hours * 3600L && !notified.Contains(a.Id)).ToList();

    /// <summary>« 3 nouveaux fichiers : R1.01 (2), R1.02 (1) » (matière abrégée à son code).</summary>
    public static string NewFilesMessage(IReadOnlyList<(string Course, int Count)> perCourse)
    {
        var total = perCourse.Sum(p => p.Count);
        static string Code(string c) => c.Split(" - ")[0];
        var detail = perCourse.Count == 1 && total == 1 ? Code(perCourse[0].Course) : string.Join(", ", perCourse.Select(p => $"{Code(p.Course)} ({p.Count})"));
        return $"{total} {(total > 1 ? "nouveaux fichiers" : "nouveau fichier")} : {detail}";
    }

    /// <summary>Nouveaux fichiers EPREL ajoutés depuis <paramref name="started"/>, par matière (la plus fournie d'abord).</summary>
    public static List<(string Course, int Count)> NewFilesSince(Core.Db.Db db, long started) =>
        db.All<(string Course, long N)>("""
            SELECT COALESCE(c.folder, 'Personnel') course, COUNT(*) n FROM files f LEFT JOIN courses c ON c.id = f.course_id
            WHERE f.added_at >= @started AND f.remote_key IS NOT NULL AND f.user_deleted = 0 GROUP BY course ORDER BY n DESC
            """, new { started })
          .Select(f => (f.Course, (int)f.N)).ToList();
}
