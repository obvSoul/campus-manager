using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using CampusManager.Core.Library;

namespace CampusManager.Core.Workspaces;

/// <summary>Catégorie réservée à l'espace « Mon travail » : masquée des listes, visible par la recherche.</summary>
public static class WorkCategory
{
    public const string Name = "Mon travail";
}

public record Workspace(long Id, long CourseId, string Name, string RelDir, long? SubjectFileId, long CreatedAt);
public record WorkspaceItem(Workspace W, string Course, string Semester, string? SubjectName);

/// <summary>Espaces « Mon travail » : un dossier par TD/TP/SAÉ sous &lt;Semestre&gt;/&lt;Matière&gt;/Mon travail/&lt;Espace&gt;.</summary>
public sealed partial class Workspaces(Db.Db db, Library.Library lib)
{
    [GeneratedRegex(@"(?<![a-z])(td|tp)[\s_-]*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TdTp();
    [GeneratedRegex(@"sae[\s_-]*(\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sae();

    const string Taken = "Un élément porte déjà ce nom";

    /// <summary>Nom proposé d'après le sujet : « r101_td9_x.pdf » → TD09, « SAE1.04 » → SAE1.04, sinon le nom sans extension.</summary>
    public static string SuggestName(string subjectFileName)
    {
        var stem = Path.GetFileNameWithoutExtension(subjectFileName);
        if (Sae().Match(stem) is { Success: true } s) return "SAE" + s.Groups[1].Value;
        if (TdTp().Match(stem) is { Success: true } m) return m.Groups[1].Value.ToUpperInvariant() + int.Parse(m.Groups[2].Value).ToString("00");
        return stem;
    }

    static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    string Rel(string abs) => Path.GetRelativePath(lib.Root, abs);

    public Workspace Get(long id) => db.One<Workspace>("SELECT id AS Id, course_id AS CourseId, name AS Name, rel_dir AS RelDir, subject_file_id AS SubjectFileId, created_at AS CreatedAt FROM workspaces WHERE id=@id", new { id })
        ?? throw new InvalidOperationException($"Espace inconnu ({id})");

    public Workspace? ForSubject(long fileId) => db.One<long?>("SELECT id FROM workspaces WHERE subject_file_id=@fileId", new { fileId }) is { } id ? Get(id) : null;

    public string Dir(Workspace w) => lib.Abs(w.RelDir);

    public Workspace Create(long courseId, string name, long? subjectFileId = null)
    {
        if (subjectFileId is { } sf && ForSubject(sf) is { } existing) return existing;
        lock (lib.Gate)
        {
            var baseDir = lib.CourseDir(courseId, WorkCategory.Name);
            // Ni un dossier existant, ni le dossier (même disparu) d'un autre espace : deux lignes ne partagent jamais un dossier.
            var used = db.All<string>("SELECT rel_dir FROM workspaces").ToHashSet(Library.Library.PathComparer);
            var path = Names.UniqueDirPath(baseDir, Names.Sanitize(name), p => used.Contains(Rel(p)));
            Directory.CreateDirectory(path);
            var id = db.Insert("INSERT INTO workspaces(course_id,name,rel_dir,subject_file_id,created_at) VALUES(@courseId,@n,@rel,@sf,@now)",
                new { courseId, n = Path.GetFileName(path), rel = Rel(path), sf = subjectFileId, now = Now() });
            return Get(id);
        }
    }

    /// <summary>
    /// Le disque fait foi : tout dossier directement sous &lt;Semestre&gt;/&lt;Matière&gt;/Mon travail/ est un espace.
    /// Un dossier sans ligne (restauré depuis la Corbeille, renommé dans l'Explorateur…) reçoit la sienne, sans sujet.
    /// Retourne le nombre d'espaces repris.
    /// </summary>
    public int AdoptFolders()
    {
        lock (lib.Gate)
        {
            var have = db.All<string>("SELECT rel_dir FROM workspaces").ToHashSet(Library.Library.PathComparer);
            var seen = new HashSet<string>(Library.Library.PathComparer);
            var n = 0;
            foreach (var (courseId, sem, folder) in db.All<(long, string, string)>("SELECT id, semester, folder FROM courses ORDER BY id"))
            {
                var work = Path.Combine(lib.Root, Names.Sanitize(sem), Names.Sanitize(folder), WorkCategory.Name);
                if (!seen.Add(work) || !Directory.Exists(work)) continue; // deux matières sur un même dossier : la première
                DirectoryInfo[] dirs;
                try { dirs = new DirectoryInfo(work).GetDirectories(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var d in dirs.OrderBy(d => d.CreationTimeUtc))
                {
                    if (d.Attributes.HasFlag(FileAttributes.Hidden) || Library.Library.IsIgnoredDir(d.Name)) continue;
                    var rel = Rel(d.FullName);
                    if (!have.Add(rel)) continue;
                    db.Insert("INSERT INTO workspaces(course_id,name,rel_dir,subject_file_id,created_at) VALUES(@courseId,@n,@rel,NULL,@at)",
                        new { courseId, n = d.Name, rel, at = new DateTimeOffset(d.CreationTimeUtc).ToUnixTimeSeconds() });
                    n++;
                }
            }
            return n;
        }
    }

    /// <summary>
    /// Espaces, les plus récents d'abord. Les dossiers d'espace sans ligne sont d'abord repris (<see cref="AdoptFolders"/>),
    /// sauf si un passage sur le disque tient le verrou : il les reprend lui-même, et l'interface n'attend jamais.
    /// </summary>
    public List<WorkspaceItem> List()
    {
        if (Monitor.TryEnter(lib.Gate))
            try { AdoptFolders(); }
            finally { Monitor.Exit(lib.Gate); }
        return db.All<(long Id, long CourseId, string Name, string RelDir, long? Sf, long At, string Course, string Sem, string? Subj)>(
            """
            SELECT w.id, w.course_id, w.name, w.rel_dir, w.subject_file_id, w.created_at, c.name, c.semester, f.original_name
            FROM workspaces w JOIN courses c ON c.id=w.course_id LEFT JOIN files f ON f.id=w.subject_file_id
            ORDER BY w.created_at DESC, w.id DESC
            """)
        .Select(r => new WorkspaceItem(new Workspace(r.Id, r.CourseId, r.Name, r.RelDir, r.Sf, r.At), r.Course, r.Sem, r.Subj)).ToList();
    }

    /// <summary>Crée un fichier (modèle pour .c et .html, vide sinon) et l'indexe. Nom pris → IOException.</summary>
    public string NewFile(string dir, string name, string ext)
    {
        if (ext.Length > 0 && !ext.StartsWith('.')) ext = "." + ext;
        // « exo.py » saisi avec « .py » choisi : pas de « exo.py.py ».
        if (ext.Length > 1 && name.Length > ext.Length && name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) ext = "";
        var fileName = Names.Sanitize(Names.Sanitize(name) + ext); // l'extension est nettoyée aussi : pas de séparateur
        var path = Path.Combine(dir, fileName);
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)), Library.Library.PathComparison))
            throw new IOException(Taken);
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException(Taken);
        var text = Names.Extension(fileName).ToLowerInvariant() switch
        {
            ".c" => "#include <stdio.h>\n\nint main(void) { return 0; }\n",
            ".html" => $"<!DOCTYPE html>\n<html lang=\"fr\">\n<head>\n<meta charset=\"utf-8\">\n<title>{WebUtility.HtmlEncode(Path.GetFileNameWithoutExtension(fileName))}</title>\n</head>\n<body>\n\n</body>\n</html>\n",
            _ => "",
        };
        lock (lib.Gate)
        {
            // CreateNew : un fichier apparu entre-temps n'est jamais écrasé.
            try { using var fs = new FileStream(path, FileMode.CreateNew); fs.Write(new UTF8Encoding(false).GetBytes(text)); }
            catch (IOException) when (File.Exists(path)) { throw new IOException(Taken); }
            lib.AdoptFile(path); // ce fichier seulement : pas de parcours de toute la bibliothèque
        }
        return path;
    }

    public string NewFolder(string dir, string name)
    {
        var path = Path.Combine(dir, Names.Sanitize(name));
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException(Taken);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Renomme un fichier ou un dossier de l'espace ; les chemins indexés (et l'espace si c'est sa racine) suivent.</summary>
    public string Rename(string absPath, string newName)
    {
        var dest = Path.Combine(Path.GetDirectoryName(absPath)!, Names.Sanitize(newName));
        // Changer seulement la casse (Windows) : même élément, pas un doublon.
        if ((File.Exists(dest) || Directory.Exists(dest)) && (string.Equals(dest, absPath, StringComparison.Ordinal) || !string.Equals(dest, absPath, Library.Library.PathComparison)))
            throw new IOException(Taken);
        lock (lib.Gate) // disque puis base d'un seul tenant : un passage sur le disque ne voit jamais l'un sans l'autre
        {
            var isDir = Directory.Exists(absPath);
            if (isDir) Directory.Move(absPath, dest); else File.Move(absPath, dest);
            var (oldRel, newRel) = (Rel(absPath), Rel(dest));
            foreach (var (id, p) in Under(oldRel))
                db.Execute("UPDATE files SET local_path=@p, original_name=CASE WHEN @self=1 THEN @n ELSE original_name END WHERE id=@id",
                    new { p = newRel + p[oldRel.Length..], self = p.Length == oldRel.Length ? 1 : 0, n = Path.GetFileName(dest), id });
            foreach (var w in db.All<(long Id, string Rel)>("SELECT id, rel_dir FROM workspaces").Where(w => w.Rel.Equals(oldRel, Library.Library.PathComparison)))
                db.Execute("UPDATE workspaces SET rel_dir=@newRel, name=@n WHERE id=@id", new { newRel, n = Path.GetFileName(dest), id = w.Id });
        }
        return dest;
    }

    /// <summary>Le fichier (ou dossier) est déjà à la corbeille : ses lignes sont seulement marquées supprimées.</summary>
    public void Forget(string absPath)
    {
        foreach (var (id, _) in Under(Rel(absPath))) db.Execute("UPDATE files SET user_deleted=1 WHERE id=@id", new { id });
    }

    /// <summary>Après une mise à la corbeille peut-être partielle : seuls les fichiers vraiment partis sont marqués supprimés.</summary>
    public int ForgetGone(string absPath)
    {
        lock (lib.Gate)
        {
            var n = 0;
            foreach (var (id, p) in Under(Rel(absPath)))
                if (!File.Exists(lib.Abs(p))) n += db.Execute("UPDATE files SET user_deleted=1 WHERE id=@id AND user_deleted=0", new { id });
            return n;
        }
    }

    /// <summary>Vrai si une autre ligne désigne le même dossier (bases antérieures) : son dossier ne doit pas partir à la corbeille.</summary>
    public bool DirShared(Workspace w) =>
        db.All<(long Id, string Rel)>("SELECT id, rel_dir FROM workspaces").Any(o => o.Id != w.Id && o.Rel.Equals(w.RelDir, Library.Library.PathComparison));

    /// <summary>Supprime la ligne de l'espace (le dossier est déjà à la corbeille, sauf s'il est partagé avec une autre ligne).</summary>
    public void Remove(long id)
    {
        lock (lib.Gate)
        {
            var w = Get(id);
            var shared = DirShared(w);
            db.Execute("DELETE FROM workspaces WHERE id=@id", new { id });
            if (!shared) Forget(Dir(w));
        }
    }

    /// <summary>Lignes indexées égales à <paramref name="rel"/> ou situées dessous (comparaison comme le système de fichiers).</summary>
    List<(long Id, string Path)> Under(string rel) =>
        db.All<(long, string)>("SELECT id, local_path FROM files").Where(f =>
            f.Item2.Equals(rel, Library.Library.PathComparison)
            || f.Item2.StartsWith(rel + Path.DirectorySeparatorChar, Library.Library.PathComparison)).ToList();
}
