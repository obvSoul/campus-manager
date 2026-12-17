using System.Security.Cryptography;

namespace CampusManager.Core.Cloud;

/// <summary>Un fichier du dossier « Campus Manager » du Drive. RelPath utilise « / ».</summary>
public sealed record RemoteFile(string Id, string RelPath, string? Md5, long ModifiedTicks, long Size);

/// <summary>Accès au dossier « Campus Manager » du Drive (vraie API Google ou faux pour les tests).</summary>
public interface IDriveApi
{
    /// <summary>Tous les fichiers (pas les dossiers) sous le dossier de l'appli, chemins relatifs à ce dossier.</summary>
    Task<List<RemoteFile>> ListAsync(CancellationToken ct = default);
    /// <summary>Crée (existingId null) ou remplace le contenu d'un fichier ; crée les dossiers manquants.</summary>
    Task<RemoteFile> UploadAsync(string relPath, string localPath, string? existingId, CancellationToken ct = default);
    Task DownloadAsync(string id, string destPath, CancellationToken ct = default);
    /// <summary>Met le fichier à la corbeille du Drive (récupérable 30 jours).</summary>
    Task TrashAsync(string id, CancellationToken ct = default);
}

public sealed record DriveReport(int Uploaded, int Downloaded, int TrashedRemote, int TrashedLocal, int Conflicts, List<string> Errors)
{
    public bool Changed => Downloaded + TrashedLocal + Conflicts > 0;
}

/// <summary>
/// Synchronisation dans les deux sens entre la bibliothèque (dossier racine) et le dossier « Campus Manager » du Drive,
/// pour retrouver les mêmes dossiers sur plusieurs PC.
/// Règles : on compare l'empreinte MD5 de chaque côté avec celle du dernier passage (table drive_state) ;
/// le côté qui a changé gagne ; si les deux ont changé, on garde les deux versions (copie « (conflit Drive) »).
/// Une suppression ne se propage que si l'autre côté n'a pas changé depuis, et toujours vers une corbeille.
/// </summary>
public static class DriveSync
{
    public const string ConflictTag = " (conflit Drive)";

    sealed record State(string RelPath, string Md5, long Size, long Mtime);
    sealed record Local(string RelPath, string Abs, long Size, long Mtime);

    /// <param name="trashLocal">Met un fichier local à la corbeille ; retourne faux en cas d'échec.</param>
    public static async Task<DriveReport> RunAsync(IDriveApi api, Db.Db db, Library.Library lib, Func<string, bool> trashLocal, CancellationToken ct = default)
    {
        var errors = new List<string>();
        int up = 0, down = 0, trR = 0, trL = 0, conf = 0;

        var states = db.All<State>("SELECT rel_path, md5, size, mtime FROM drive_state")
            .ToDictionary(s => s.RelPath, StringComparer.OrdinalIgnoreCase);
        var remote = new Dictionary<string, RemoteFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in await api.ListAsync(ct))
            if (!Ignored(r.RelPath)) remote.TryAdd(r.RelPath, r); // doublon de nom côté Drive : le premier compte
        var local = ScanLocal(lib.Root).ToDictionary(l => l.RelPath, StringComparer.OrdinalIgnoreCase);

        // Garde-fou : une racine vide ou déplacée ne doit jamais vider le Drive (et inversement).
        int known = states.Count;
        int goneLocal = states.Keys.Count(k => !local.ContainsKey(k) && remote.ContainsKey(k));
        int goneRemote = states.Keys.Count(k => !remote.ContainsKey(k) && local.ContainsKey(k));
        bool allowDeletes = known < 10 || Math.Max(goneLocal, goneRemote) <= known / 2;
        if (!allowDeletes) errors.Add($"Plus de la moitié des fichiers ont disparu d'un côté ({Math.Max(goneLocal, goneRemote)}/{known}) : aucune suppression propagée par prudence.");

        var all = new HashSet<string>(states.Keys, StringComparer.OrdinalIgnoreCase);
        all.UnionWith(local.Keys); all.UnionWith(remote.Keys);

        foreach (var rel in all.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            states.TryGetValue(rel, out var st);
            local.TryGetValue(rel, out var l);
            remote.TryGetValue(rel, out var r);
            try
            {
                if (l == null && r == null) { Forget(db, rel); continue; }
                string? lmd5 = l == null ? null : (st != null && st.Size == l.Size && st.Mtime == l.Mtime ? st.Md5 : Md5File(l.Abs));
                if (l != null && lmd5 == null) continue; // fichier ouvert ailleurs : au prochain passage

                if (l != null && r != null)
                {
                    if (lmd5 == r.Md5) Remember(db, rel, lmd5!, l.Abs);
                    else if (st != null && lmd5 == st.Md5) { await Download(api, r, l.Abs, lib, ct); Remember(db, rel, r.Md5 ?? "", l.Abs); down++; }
                    else if (st != null && r.Md5 == st.Md5) { var u = await api.UploadAsync(rel, l.Abs, r.Id, ct); Remember(db, rel, u.Md5 ?? lmd5!, l.Abs); up++; }
                    else
                    {
                        // Les deux ont changé (ou premier passage avec deux contenus différents) : on garde les deux.
                        var copyRel = ConflictName(rel, p => local.ContainsKey(p) || remote.ContainsKey(p));
                        var copyAbs = lib.Abs(copyRel.Replace('/', Path.DirectorySeparatorChar));
                        await Download(api, r, copyAbs, lib, ct);
                        var c = await api.UploadAsync(copyRel, copyAbs, null, ct);
                        Remember(db, copyRel, c.Md5 ?? r.Md5 ?? "", copyAbs);
                        var u = await api.UploadAsync(rel, l.Abs, r.Id, ct);
                        Remember(db, rel, u.Md5 ?? lmd5!, l.Abs);
                        conf++;
                    }
                }
                else if (l != null) // seulement en local
                {
                    if (st != null && lmd5 == st.Md5 && allowDeletes)
                    {
                        // Supprimé du Drive (par l'autre PC) et inchangé ici : à la corbeille.
                        bool ok;
                        lock (lib.Gate) ok = trashLocal(l.Abs);
                        if (ok) { Forget(db, rel); trL++; } else errors.Add($"{rel} : mise à la corbeille impossible");
                    }
                    else { var u = await api.UploadAsync(rel, l.Abs, null, ct); Remember(db, rel, u.Md5 ?? lmd5!, l.Abs); up++; }
                }
                else // seulement sur le Drive
                {
                    if (st != null && r!.Md5 == st.Md5 && allowDeletes) { await api.TrashAsync(r.Id, ct); Forget(db, rel); trR++; }
                    else
                    {
                        var abs = lib.Abs(rel.Replace('/', Path.DirectorySeparatorChar));
                        await Download(api, r!, abs, lib, ct);
                        Remember(db, rel, r!.Md5 ?? "", abs); down++;
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) when (e is not DriveAuthException) { errors.Add($"{rel} : {e.Message}"); }
        }
        return new(up, down, trR, trL, conf, errors);
    }

    static async Task Download(IDriveApi api, RemoteFile r, string dest, Library.Library lib, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var tmp = dest + ".part"; // ignoré par la bibliothèque tant qu'il n'est pas renommé
        await api.DownloadAsync(r.Id, tmp, ct);
        if (r.ModifiedTicks > 0) File.SetLastWriteTimeUtc(tmp, new DateTime(r.ModifiedTicks, DateTimeKind.Utc));
        lock (lib.Gate) File.Move(tmp, dest, overwrite: true);
    }

    static void Remember(Db.Db db, string rel, string md5, string abs)
    {
        var fi = new FileInfo(abs);
        db.Execute("INSERT OR REPLACE INTO drive_state(rel_path, md5, size, mtime) VALUES(@rel, @md5, @size, @mtime)",
            new { rel, md5, size = fi.Length, mtime = fi.LastWriteTimeUtc.Ticks });
    }

    static void Forget(Db.Db db, string rel) => db.Execute("DELETE FROM drive_state WHERE rel_path=@rel", new { rel });

    /// <summary>« dossier/nom (conflit Drive).ext », numéroté si ce nom existe déjà.</summary>
    public static string ConflictName(string rel, Func<string, bool> exists)
    {
        var slash = rel.LastIndexOf('/');
        var dir = slash < 0 ? "" : rel[..(slash + 1)];
        var file = rel[(slash + 1)..];
        var ext = Path.GetExtension(file);
        var stem = file[..^ext.Length];
        for (int i = 1; ; i++)
        {
            var cand = $"{dir}{stem}{ConflictTag}{(i > 1 ? $" {i}" : "")}{ext}";
            if (!exists(cand)) return cand;
        }
    }

    /// <summary>Chemins jamais synchronisés : mêmes règles que la bibliothèque (téléchargements en cours, verrous Office, .git…).</summary>
    public static bool Ignored(string rel)
    {
        var parts = rel.Split('/');
        for (int i = 0; i < parts.Length - 1; i++) if (Library.Library.IsIgnoredDir(parts[i])) return true;
        return Library.Library.IsIgnoredFile(parts[^1]);
    }

    static IEnumerable<Local> ScanLocal(string root)
    {
        var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, RecurseSubdirectories = false };
        var stack = new Stack<string>([root]);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var d in Directory.EnumerateDirectories(dir, "*", opts))
                if (!Library.Library.IsIgnoredDir(Path.GetFileName(d))) stack.Push(d);
            foreach (var f in Directory.EnumerateFiles(dir, "*", opts))
            {
                if (Library.Library.IsIgnoredFile(Path.GetFileName(f))) continue;
                var fi = new FileInfo(f);
                yield return new(Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'), f, fi.Length, fi.LastWriteTimeUtc.Ticks);
            }
        }
    }

    public static string? Md5File(string path)
    {
        try { using var s = File.OpenRead(path); return Convert.ToHexStringLower(MD5.HashData(s)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>Connexion Google refusée ou expirée : il faut se reconnecter.</summary>
public sealed class DriveAuthException(string message) : Exception(message);
