using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CampusManager.Core.Db;
using CampusManager.Core.Workspaces;

namespace CampusManager.Core.Library;

/// <summary>
/// Bibliothèque physique : les fichiers existent réellement dans
///   &lt;racine&gt;/&lt;Semestre&gt;/&lt;Matière&gt;/&lt;Catégorie&gt;/&lt;fichier&gt;
/// et la base ne fait que les indexer. Toute opération agit d'abord sur le disque, puis sur la base.
///  - écriture atomique (fichier .part, vérifié, puis renommé) ;
///  - un fichier modifié par l'utilisateur n'est JAMAIS écrasé (la version EPREL est rangée à côté) ;
///  - rien n'est retéléchargé si la taille et la date côté EPREL n'ont pas changé ;
///  - un fichier déplacé hors de l'appli est retrouvé par son empreinte (Reconcile).
/// </summary>
public class Library
{
    readonly Db.Db _db;
    public string Root { get; }

    /// <summary>
    /// Verrou des passages qui comparent le disque à la base (Reconcile, AdoptUntracked, mise à jour des tailles)
    /// et des opérations qui écrivent un fichier puis sa ligne : deux passages simultanés (interface, synchro)
    /// ne créent jamais de doublon. Réentrant.
    /// </summary>
    internal object Gate { get; } = new();

    public Library(Db.Db db, string root)
    {
        _db = db;
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        Directory.CreateDirectory(Root);
    }

    static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public string Abs(string rel) => Path.Combine(Root, rel);
    string Rel(string abs) => Path.GetRelativePath(Root, abs);

    public static string Sha256Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    static string Sha256File(string path) { using var s = File.OpenRead(path); return Convert.ToHexStringLower(SHA256.HashData(s)); }
    static string? TrySha256File(string path)
    {
        try { return Sha256File(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } // ouvert ailleurs : repris au prochain passage
    }
    static long Mtime(FileInfo fi) => fi.LastWriteTimeUtc.Ticks;

    (string Semester, string Folder) Course(long courseId) =>
        _db.One<(string, string)?>("SELECT semester, folder FROM courses WHERE id=@courseId", new { courseId })
        ?? throw new InvalidOperationException($"Matière inconnue ({courseId})");

    /// <summary>Crée (si besoin) et retourne le dossier réel d'une matière/catégorie.</summary>
    public string CourseDir(long courseId, string category, string? subfolder = null)
    {
        var (sem, folder) = Course(courseId);
        var parts = new List<string> { Root, Names.Sanitize(sem), Names.Sanitize(folder), Names.Sanitize(category) };
        if (subfolder != null) parts.AddRange(subfolder.Split('/', '\\', StringSplitOptions.RemoveEmptyEntries).Select(p => Names.Sanitize(p)));
        var dir = Path.Combine([.. parts]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public FileRow GetFile(long id) =>
        _db.One<FileRow>("SELECT * FROM files WHERE id=@id", new { id }) ?? throw new InvalidOperationException($"Fichier inconnu ({id})");

    static void WriteAtomic(string dest, byte[] bytes)
    {
        var tmp = dest + ".part";
        File.WriteAllBytes(tmp, bytes);
        if (new FileInfo(tmp).Length != bytes.Length) { File.Delete(tmp); throw new IOException("Écriture incomplète"); }
        File.Move(tmp, dest, overwrite: true);
    }

    public bool IsLocallyModified(FileRow f)
    {
        var p = Abs(f.LocalPath);
        return f.DownloadedSha256 != null && File.Exists(p) && Sha256File(p) != f.DownloadedSha256;
    }

    const string InsertFile = """
        INSERT INTO files(resource_id,course_id,category,remote_key,local_path,original_name,size,sha256,downloaded_sha256,remote_modified,remote_size,added_at)
        VALUES(@ResourceId,@CourseId,@Category,@RemoteKey,@LocalPath,@OriginalName,@Size,@Sha256,@DownloadedSha256,@RemoteModified,@RemoteSize,@AddedAt)
        """;

    public async Task<ImportResult> ImportFileAsync(ImportRequest req)
    {
        var now = Now();
        if (req.RemoteKey != null)
        {
            var alias = _db.One<(long FileId, long? Mod, long? Size)?>(
                "SELECT file_id, remote_modified, remote_size FROM remote_aliases WHERE remote_key=@k", new { k = req.RemoteKey });
            if (alias is { } al && al.Mod == req.RemoteModified && al.Size == req.RemoteSize)
                return new(ImportStatus.Duplicate, al.FileId, GetFile(al.FileId).LocalPath);
        }
        var existing = req.RemoteKey != null ? _db.One<FileRow>("SELECT * FROM files WHERE remote_key=@k", new { k = req.RemoteKey }) : null;

        // Supprimé volontairement par l'utilisateur : on respecte son choix, pas de nouveau téléchargement.
        if (existing is { UserDeleted: true }) return new(ImportStatus.Unchanged, existing.Id, existing.LocalPath);
        if (existing is { Missing: false } && existing.RemoteModified == req.RemoteModified && existing.RemoteSize == req.RemoteSize)
            return new(ImportStatus.Unchanged, existing.Id, existing.LocalPath);

        var bytes = await req.FetchBytes();
        if (req.RemoteSize != null && bytes.Length != req.RemoteSize)
            throw new IOException($"Téléchargement incomplet : {bytes.Length}/{req.RemoteSize} octets");
        var hash = Sha256Hex(bytes);
        lock (Gate) return Store(req, existing, bytes, hash, now);
    }

    /// <summary>Écrit le fichier téléchargé puis sa ligne, sous le verrou : un passage sur le disque ne le voit jamais sans sa ligne.</summary>
    ImportResult Store(ImportRequest req, FileRow? existing, byte[] bytes, string hash, long now)
    {
        if (existing != null)
        {
            var dest = Abs(existing.LocalPath);
            if (hash == existing.DownloadedSha256 && !existing.Missing)
            {
                _db.Execute("UPDATE files SET remote_modified=@m, remote_size=@s WHERE id=@id", new { m = req.RemoteModified, s = req.RemoteSize, id = existing.Id });
                return new(ImportStatus.Unchanged, existing.Id, existing.LocalPath);
            }
            if (!existing.Missing && IsLocallyModified(existing))
            {
                // Conflit : on garde la version de l'utilisateur et on range l'autre à côté.
                var d = DateTimeOffset.FromUnixTimeSeconds(req.RemoteModified ?? now).UtcDateTime.ToString("yyyy-MM-dd");
                var ext = Names.Extension(existing.OriginalName);
                var stem = existing.OriginalName[..^ext.Length];
                var side = Names.UniquePath(Path.GetDirectoryName(dest)!, $"{stem} (version EPREL {d}){ext}");
                Directory.CreateDirectory(Path.GetDirectoryName(side)!);
                WriteAtomic(side, bytes);
                var id = _db.Insert(InsertFile, new FileRow
                {
                    ResourceId = req.ResourceId, CourseId = existing.CourseId, Category = existing.Category,
                    RemoteKey = $"{req.RemoteKey}#{req.RemoteModified}", LocalPath = Rel(side), OriginalName = Path.GetFileName(side),
                    Size = bytes.Length, Sha256 = hash, DownloadedSha256 = hash, RemoteModified = req.RemoteModified, RemoteSize = req.RemoteSize, AddedAt = now,
                });
                return new(ImportStatus.Conflict, id, Rel(side));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            WriteAtomic(dest, bytes);
            _db.Execute("UPDATE files SET size=@size, sha256=@h, downloaded_sha256=@h, remote_modified=@m, remote_size=@s, missing=0, remote_deleted=0 WHERE id=@id",
                new { size = bytes.Length, h = hash, m = req.RemoteModified, s = req.RemoteSize, id = existing.Id });
            return new(ImportStatus.Updated, existing.Id, existing.LocalPath);
        }

        // Même contenu déjà présent dans cette matière/catégorie : pas de second exemplaire.
        var dup = _db.One<FileRow>("SELECT * FROM files WHERE course_id=@c AND category=@cat AND sha256=@h AND missing=0 LIMIT 1",
            new { c = req.CourseId, cat = req.Category, h = hash });
        if (dup != null)
        {
            if (req.RemoteKey != null)
                _db.Execute("INSERT OR REPLACE INTO remote_aliases(remote_key,file_id,remote_modified,remote_size) VALUES(@k,@id,@m,@s)",
                    new { k = req.RemoteKey, id = dup.Id, m = req.RemoteModified, s = req.RemoteSize });
            return new(ImportStatus.Duplicate, dup.Id, dup.LocalPath);
        }

        var target = Names.UniquePath(CourseDir(req.CourseId, req.Category), Names.Sanitize(req.Name));
        WriteAtomic(target, bytes);
        var newId = _db.Insert(InsertFile, new FileRow
        {
            ResourceId = req.ResourceId, CourseId = req.CourseId, Category = req.Category, RemoteKey = req.RemoteKey,
            LocalPath = Rel(target), OriginalName = req.Name, Size = bytes.Length, Sha256 = hash,
            DownloadedSha256 = req.RemoteKey != null ? hash : null, RemoteModified = req.RemoteModified, RemoteSize = req.RemoteSize, AddedAt = now,
        });
        return new(ImportStatus.Added, newId, Rel(target));
    }

    /// <summary>Déplace un fichier (autre catégorie, matière ou sous-dossier) : disque d'abord, base ensuite.</summary>
    public FileRow MoveFile(long id, long? courseId = null, string? category = null, string? subfolder = null, bool remember = true)
    {
        var f = GetFile(id);
        var c = courseId ?? f.CourseId;
        var cat = category ?? f.Category;
        var dest = Names.UniquePath(CourseDir(c, cat, subfolder), Path.GetFileName(f.LocalPath));
        lock (Gate)
        {
            MoveOnDisk(Abs(f.LocalPath), dest);
            _db.Execute("UPDATE files SET course_id=@c, category=@cat, local_path=@p WHERE id=@id", new { c, cat, p = Rel(dest), id });
        }
        // Correction manuelle de classement : retenue pour les prochaines synchronisations.
        if (category != null && remember)
            _db.Execute("UPDATE resources SET category=@cat, category_source='manual' WHERE id=(SELECT resource_id FROM files WHERE id=@id)", new { cat, id });
        return GetFile(id);
    }

    public FileRow RenameFile(long id, string newName)
    {
        var f = GetFile(id);
        var dest = Names.UniquePath(Path.GetDirectoryName(Abs(f.LocalPath))!, Names.Sanitize(newName));
        lock (Gate)
        {
            MoveOnDisk(Abs(f.LocalPath), dest);
            _db.Execute("UPDATE files SET local_path=@p WHERE id=@id", new { p = Rel(dest), id });
        }
        return GetFile(id);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetLongPathNameW(string shortPath, StringBuilder longPath, uint size);

    /// <summary>Chemin complet en noms longs (« PRENOM~1 » → « Prénom Nom »), même si la fin n'existe plus.</summary>
    static string LongPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows()) return full; // pas de noms courts hors Windows
        var tail = new Stack<string>();
        var head = full;
        while (!string.IsNullOrEmpty(head) && !Path.Exists(head))
        {
            tail.Push(Path.GetFileName(head));
            head = Path.GetDirectoryName(head);
        }
        if (string.IsNullOrEmpty(head)) return full;
        var sb = new StringBuilder(1024);
        var n = GetLongPathNameW(head, sb, (uint)sb.Capacity);
        var resolved = n > 0 && n < sb.Capacity ? sb.ToString() : head;
        return Path.Combine([resolved, .. tail]);
    }

    /// <summary>Comparaison des chemins comme le système de fichiers : insensible à la casse sous Windows, sensible sous Linux.</summary>
    public static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Fichier de la bibliothèque à ce chemin absolu (Windows : insensible à la casse, noms courts acceptés).</summary>
    public FileRow? FindByAbsPath(string abs)
    {
        var rel = Path.GetRelativePath(LongPath(Root), LongPath(abs));
        if (rel.StartsWith("..") || Path.IsPathRooted(rel)) return null;
        // lower() de SQLite ignore les lettres accentuées (« È ») : comparaison faite en C#, comme Windows.
        return _db.One<FileRow>("SELECT * FROM files WHERE local_path=@rel AND user_deleted=0", new { rel })
            ?? _db.All<FileRow>("SELECT * FROM files WHERE user_deleted=0 AND length(local_path)=@n", new { n = rel.Length })
                  .FirstOrDefault(f => string.Equals(f.LocalPath, rel, PathComparison));
    }

    /// <summary>Copie un fichier personnel (glissé depuis Windows) dans la bibliothèque. L'original n'est pas touché.</summary>
    public ImportResult ImportLocal(string src, long courseId, string category)
    {
        var bytes = File.ReadAllBytes(src);
        var hash = Sha256Hex(bytes);
        var dup = _db.One<FileRow>("SELECT * FROM files WHERE course_id=@courseId AND category=@category AND sha256=@hash AND missing=0 AND user_deleted=0 LIMIT 1",
            new { courseId, category, hash });
        if (dup != null) return new(ImportStatus.Duplicate, dup.Id, dup.LocalPath);
        lock (Gate)
        {
            var dest = Names.UniquePath(CourseDir(courseId, category), Names.Sanitize(Path.GetFileName(src)));
            WriteAtomic(dest, bytes);
            var id = _db.Insert("INSERT INTO files(course_id,category,local_path,original_name,size,sha256,added_at) VALUES(@courseId,@category,@p,@n,@s,@hash,@now)",
                new { courseId, category, p = Rel(dest), n = Path.GetFileName(src), s = bytes.Length, hash, now = Now() });
            return new(ImportStatus.Added, id, Rel(dest));
        }
    }

    /// <summary>
    /// Dépôt de fichiers sur une matière (et éventuellement une catégorie) : un fichier de la bibliothèque est
    /// déplacé (garde sa catégorie si aucune n'est visée) ; un fichier extérieur est copié (catégorie visée,
    /// sinon « Personnel »). Les dossiers sont ignorés et signalés.
    /// </summary>
    public DropResult Drop(IEnumerable<string> paths, long courseId, string? category)
    {
        int imported = 0, moved = 0, duplicates = 0;
        var skipped = new List<string>();
        Course(courseId); // vérifie que la matière existe
        foreach (var p in paths)
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(p));
            try
            {
                if (Directory.Exists(p)) { skipped.Add($"{name} (dossier)"); continue; }
                if (!File.Exists(p)) { skipped.Add($"{name} (introuvable)"); continue; }
                var known = FindByAbsPath(p);
                if (known != null)
                {
                    var cat = category ?? known.Category;
                    if (known.CourseId == courseId && known.Category == cat) continue; // déjà au bon endroit
                    MoveFile(known.Id, courseId, cat != known.Category ? cat : null);
                    moved++;
                }
                else if (ImportLocal(p, courseId, category ?? "Personnel").Status == ImportStatus.Duplicate) duplicates++;
                else imported++;
            }
            catch (Exception e) { skipped.Add($"{name} ({e.Message})"); }
        }
        return new(imported, moved, duplicates, skipped);
    }

    /// <summary>Après mise à la corbeille Windows (faite par l'appelant) : l'entrée est conservée mais masquée.</summary>
    public void MarkDeleted(long id) => _db.Execute("UPDATE files SET user_deleted=1 WHERE id=@id", new { id });
    public void SetFavorite(long id, bool on) => _db.Execute("UPDATE files SET favorite=@on WHERE id=@id", new { on = on ? 1 : 0, id });
    public string CreateFolder(long courseId, string category, string subfolder) => Rel(CourseDir(courseId, category, subfolder));

    /// <summary>
    /// Change le semestre et/ou le dossier d'une matière : tous ses fichiers sont déplacés sur le disque.
    /// « Mon travail » est déplacé d'un bloc (sous-dossiers vides compris) et les espaces suivent.
    /// </summary>
    public void RelocateCourse(long courseId, string semester, string folder)
    {
        lock (Gate)
        {
            var old = Course(courseId);
            var oldDir = Path.Combine(Root, Names.Sanitize(old.Semester), Names.Sanitize(old.Folder));
            _db.Execute("UPDATE courses SET semester=@semester, folder=@folder WHERE id=@courseId", new { semester, folder, courseId });
            var newDir = Path.Combine(Root, Names.Sanitize(semester), Names.Sanitize(folder));
            if (string.Equals(oldDir, newDir, PathComparison)) return; // même dossier sur le disque (casse seulement)
            var oldWork = Path.Combine(oldDir, WorkCategory.Name);
            MoveWorkTree(oldWork, Path.Combine(newDir, WorkCategory.Name));
            var files = _db.All<(long Id, string LocalPath)>("SELECT id, local_path FROM files WHERE course_id=@courseId", new { courseId });
            foreach (var (id, localPath) in files)
            {
                var from = Abs(localPath);
                if (!File.Exists(from) || !from.StartsWith(oldDir + Path.DirectorySeparatorChar, PathComparison)) continue; // rangé ailleurs à la main
                if (from.StartsWith(oldWork + Path.DirectorySeparatorChar, PathComparison)) continue; // espace resté en place (fichier ouvert)
                var to = Names.UniquePath(Path.Combine(newDir, Path.GetDirectoryName(Path.GetRelativePath(oldDir, from))!), Path.GetFileName(from));
                MoveOnDisk(from, to);
                _db.Execute("UPDATE files SET local_path=@p WHERE id=@id", new { p = Rel(to), id });
            }
            RemoveEmptyDirs(oldDir);
            RemoveEmptyDirs(Path.GetDirectoryName(oldDir)!);
        }
    }

    /// <summary>
    /// Déplace « Mon travail » élément par élément (chaque espace d'un bloc) ; les lignes des fichiers et des espaces
    /// suivent. Un espace impossible à déplacer (fichier ouvert dans un éditeur) reste en place, ses chemins restent justes.
    /// </summary>
    void MoveWorkTree(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        // Comme Workspaces.Create : jamais le dossier (même disparu) d'une autre ligne.
        var used = _db.All<string>("SELECT rel_dir FROM workspaces").ToHashSet(PathComparer);
        foreach (var entry in new DirectoryInfo(from).GetFileSystemInfos())
        {
            var isDir = entry is DirectoryInfo;
            var dest = isDir ? Names.UniqueDirPath(to, entry.Name, p => used.Contains(Rel(p))) : Names.UniquePath(to, entry.Name);
            try
            {
                if (isDir) Directory.Move(entry.FullName, dest); else File.Move(entry.FullName, dest);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var (oldRel, newRel) = (Rel(entry.FullName), Rel(dest));
            bool Under(string p) => p.Equals(oldRel, PathComparison) || p.StartsWith(oldRel + Path.DirectorySeparatorChar, PathComparison);
            foreach (var (id, p) in _db.All<(long, string)>("SELECT id, local_path FROM files").Where(r => Under(r.Item2)))
                _db.Execute("UPDATE files SET local_path=@p WHERE id=@id", new { p = newRel + p[oldRel.Length..], id });
            foreach (var (id, p) in _db.All<(long, string)>("SELECT id, rel_dir FROM workspaces").Where(r => Under(r.Item2)))
                _db.Execute("UPDATE workspaces SET rel_dir=@p, name=CASE WHEN @self=1 THEN @n ELSE name END WHERE id=@id",
                    new { p = newRel + p[oldRel.Length..], self = p.Length == oldRel.Length ? 1 : 0, n = Path.GetFileName(dest), id });
        }
    }

    void RemoveEmptyDirs(string dir)
    {
        if (!Directory.Exists(dir) || string.Equals(Path.TrimEndingDirectorySeparator(dir), Root, PathComparison)) return;
        foreach (var d in Directory.GetDirectories(dir)) RemoveEmptyDirs(d);
        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); // ne supprime qu'un dossier VIDE
    }

    static void MoveOnDisk(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to); // .NET copie puis supprime si les volumes diffèrent
    }

    /// <summary>
    /// Retrouve les fichiers déplacés/renommés depuis l'Explorateur (taille + empreinte) et marque ceux
    /// qui ont vraiment disparu (seulement ceux qui ne l'étaient pas déjà sont comptés). Ne supprime rien.
    /// Les lignes mises à la corbeille sont ignorées ; un fichier vide n'est jamais « retrouvé » (tous les fichiers
    /// vides se ressemblent) ; un fichier de « Mon travail » n'est retrouvé que dans sa propre matière.
    /// </summary>
    public (int Relinked, int Missing) Reconcile()
    {
        lock (Gate)
        {
            var all = _db.All<FileRow>("SELECT * FROM files");
            var rows = all.Where(f => !f.UserDeleted).ToList();
            var lost = rows.Where(f => !File.Exists(Abs(f.LocalPath))).ToList();
            int relinked = 0, missing = 0;
            if (lost.Count > 0)
            {
                var bySize = new Dictionary<long, List<string>>();
                foreach (var p in ScanFiles())
                {
                    long s;
                    try { s = new FileInfo(p).Length; } catch (IOException) { continue; }
                    if (!bySize.TryGetValue(s, out var l)) bySize[s] = l = [];
                    l.Add(p);
                }
                // Un fichier présent à l'emplacement d'une ligne, même supprimée, n'est jamais pris par une autre.
                var taken = all.Where(f => File.Exists(Abs(f.LocalPath))).Select(f => f.LocalPath).ToHashSet(PathComparer);
                var courseDirs = CourseDirs().ToDictionary(kv => kv.Value, kv => kv.Key + Path.DirectorySeparatorChar);
                foreach (var f in lost)
                {
                    var candidates = f.Size > 0 ? bySize.GetValueOrDefault(f.Size) ?? [] : [];
                    var within = f.Category == WorkCategory.Name ? courseDirs.GetValueOrDefault(f.CourseId) : null;
                    var hit = f.Category == WorkCategory.Name && within == null ? null
                        : candidates.FirstOrDefault(p => !taken.Contains(Rel(p))
                            && (within == null || Rel(p).StartsWith(within, PathComparison))
                            && TrySha256File(p) == f.Sha256);
                    if (hit != null)
                    {
                        taken.Add(Rel(hit));
                        _db.Execute("UPDATE files SET local_path=@p, missing=0 WHERE id=@id", new { p = Rel(hit), id = f.Id });
                        relinked++;
                    }
                    else if (!f.Missing)
                    {
                        _db.Execute("UPDATE files SET missing=1 WHERE id=@id", new { id = f.Id });
                        missing++;
                    }
                }
            }
            foreach (var f in rows)
                if (f.Missing && File.Exists(Abs(f.LocalPath))) _db.Execute("UPDATE files SET missing=0 WHERE id=@id", new { id = f.Id });
            return (relinked, missing);
        }
    }

    /// <summary>
    /// Passage complet sur le disque, d'un seul tenant : fichiers déplacés ou disparus (<see cref="Reconcile"/>),
    /// fichiers posés à la main (<see cref="AdoptUntracked"/>), puis tailles et empreintes des fichiers modifiés
    /// (<see cref="RefreshChanged"/>).
    /// </summary>
    public (int Relinked, int Missing, int Adopted, int Refreshed) Rescan()
    {
        lock (Gate)
        {
            var (relinked, missing) = Reconcile();
            var adopted = AdoptUntracked();
            return (relinked, missing, adopted, RefreshChanged());
        }
    }

    /// <summary>
    /// Met à jour taille et empreinte des fichiers connus modifiés depuis (code de l'étudiant, annotations…), pour
    /// que la recherche dans le contenu et les détails suivent. Comparaison rapide taille + date de modification ;
    /// l'empreinte n'est recalculée que si l'une des deux a changé. Retourne le nombre de fichiers mis à jour.
    /// </summary>
    public int RefreshChanged()
    {
        lock (Gate)
        {
            var n = 0;
            foreach (var (id, localPath, size, sha, mtime) in _db.All<(long, string, long, string, long?)>(
                         "SELECT id, local_path, size, sha256, mtime FROM files WHERE user_deleted=0 AND missing=0"))
            {
                FileInfo fi;
                try { fi = new FileInfo(Abs(localPath)); if (!fi.Exists) continue; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { continue; }
                var now = Mtime(fi);
                if (fi.Length == size && mtime == now) continue;
                if (fi.Length == size && mtime == null)
                {
                    // Base reprise d'une version précédente : date retenue comme référence, sans tout relire.
                    _db.Execute("UPDATE files SET mtime=@now WHERE id=@id", new { now, id });
                    continue;
                }
                if (TrySha256File(fi.FullName) is not { } hash) continue;
                if (hash == sha && fi.Length == size) { _db.Execute("UPDATE files SET mtime=@now WHERE id=@id", new { now, id }); continue; }
                _db.Execute("UPDATE files SET size=@s, sha256=@hash, mtime=@now WHERE id=@id", new { s = fi.Length, hash, now, id });
                n++;
            }
            return n;
        }
    }

    /// <summary>Dossiers jamais indexés : outils, environnements Python, dépendances (bin/obj restent indexés).</summary>
    static readonly HashSet<string> IgnoredDirs = new([".git", ".venv", "venv", "node_modules", "__pycache__", ".vscode", ".idea"], StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> SystemFiles = new(["desktop.ini", "thumbs.db", ".ds_store"], StringComparer.OrdinalIgnoreCase);

    public static bool IsIgnoredDir(string name) => IgnoredDirs.Contains(name);

    /// <summary>Fichiers jamais indexés : téléchargements inachevés, journaux SQLite, Python compilé, verrous Office, fichiers système.</summary>
    public static bool IsIgnoredFile(string name) =>
        name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || name.EndsWith("-journal", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) || name.StartsWith("~$", StringComparison.Ordinal) || SystemFiles.Contains(name);

    /// <summary>Tous les fichiers de la bibliothèque, sans descendre dans les dossiers ignorés ni suivre les liens/jonctions.</summary>
    IEnumerable<string> ScanFiles()
    {
        var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false };
        var stack = new Stack<string>([Root]);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            FileSystemInfo[] entries;
            try { entries = new DirectoryInfo(dir).GetFileSystemInfos("*", opts); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var e in entries)
            {
                if (e is DirectoryInfo)
                {
                    if (!IsIgnoredDir(e.Name) && !e.Attributes.HasFlag(FileAttributes.ReparsePoint)) stack.Push(e.FullName);
                }
                else if (!IsIgnoredFile(e.Name)) yield return e.FullName;
            }
        }
    }

    /// <summary>Dossier relatif de chaque matière (« Semestre 1\Programmation C ») → son identifiant (la première si deux partagent un dossier).</summary>
    Dictionary<string, long> CourseDirs()
    {
        var map = new Dictionary<string, long>(PathComparer);
        foreach (var (id, sem, folder) in _db.All<(long, string, string)>("SELECT id, semester, folder FROM courses ORDER BY id"))
            map.TryAdd(Path.Combine(Names.Sanitize(sem), Names.Sanitize(folder)), id);
        return map;
    }

    /// <summary>
    /// Fichiers posés à la main (Explorateur) dans &lt;Semestre&gt;/&lt;Matière&gt;/&lt;Catégorie&gt;/… : ajoutés à la base,
    /// rangés d'après leur dossier. À appeler après <see cref="Reconcile"/>, pour qu'un fichier simplement déplacé
    /// soit retrouvé plutôt qu'ajouté une 2ᵉ fois. Les fichiers hors d'une matière connue sont ignorés.
    /// </summary>
    public int AdoptUntracked()
    {
        lock (Gate)
        {
            var rows = _db.All<(long Id, string Path, long Deleted)>("SELECT id, local_path, user_deleted FROM files");
            var known = rows.Where(r => r.Deleted == 0).Select(r => r.Path).ToHashSet(PathComparer);
            // Fichiers mis à la corbeille puis recréés au même endroit : la ligne supprimée est remise en service.
            var deleted = new Dictionary<string, long>(PathComparer);
            foreach (var r in rows.Where(r => r.Deleted != 0)) deleted.TryAdd(r.Path, r.Id);
            var courseByDir = CourseDirs();
            var added = 0;
            foreach (var p in ScanFiles())
            {
                var rel = Rel(p);
                if (known.Contains(rel)) continue;
                if (Adopt(p, rel, deleted.TryGetValue(rel, out var oldId) ? oldId : null, courseByDir)) added++;
            }
            return added;
        }
    }

    /// <summary>
    /// Indexe un seul fichier qui vient d'être créé (sans parcourir toute la bibliothèque). Mêmes règles que
    /// <see cref="AdoptUntracked"/>. Retourne vrai si une ligne a été ajoutée ou remise en service.
    /// </summary>
    public bool AdoptFile(string abs)
    {
        lock (Gate)
        {
            var full = Path.GetFullPath(abs);
            var rel = Rel(full);
            if (rel.StartsWith("..") || Path.IsPathRooted(rel) || !File.Exists(full)) return false;
            var rows = _db.All<(long Id, string Path, long Deleted)>("SELECT id, local_path, user_deleted FROM files WHERE length(local_path)=@n", new { n = rel.Length })
                .Where(r => string.Equals(r.Path, rel, PathComparison)).ToList();
            if (rows.Any(r => r.Deleted == 0)) return false;
            if (rel.Split(Path.DirectorySeparatorChar).SkipLast(1).Any(IsIgnoredDir)) return false;
            return Adopt(full, rel, rows.Count > 0 ? rows[0].Id : null, CourseDirs());
        }
    }

    bool Adopt(string p, string rel, long? deletedId, Dictionary<string, long> courseByDir)
    {
        var parts = rel.Split(Path.DirectorySeparatorChar);
        var name = parts[^1];
        if (parts.Length < 4 || IsIgnoredFile(name)) return false; // <Semestre>/<Matière>/<Catégorie>/<fichier> au minimum
        if (!courseByDir.TryGetValue(Path.Combine(parts[0], parts[1]), out var courseId)) return false;
        try
        {
            var fi = new FileInfo(p);
            var (size, mtime, hash, now) = (fi.Length, Mtime(fi), Sha256File(p), Now());
            if (deletedId is { } oldId)
                _db.Execute("UPDATE files SET user_deleted=0, missing=0, size=@size, sha256=@hash, mtime=@mtime, added_at=@now WHERE id=@oldId",
                    new { size, hash, mtime, now, oldId });
            else
                _db.Insert("INSERT INTO files(course_id,category,local_path,original_name,size,sha256,mtime,added_at) VALUES(@courseId,@category,@rel,@name,@size,@hash,@mtime,@now)",
                    new { courseId, category = parts[2], rel, name, size, hash, mtime, now });
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } // ouvert ailleurs : repris au prochain passage
    }
}
