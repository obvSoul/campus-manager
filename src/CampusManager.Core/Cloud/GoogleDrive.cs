using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CampusManager.Core.Cloud;

/// <summary>
/// Connexion Google (OAuth « appli de bureau » : navigateur + adresse de retour 127.0.0.1, PKCE).
/// Portée drive.file : l'appli ne voit QUE les fichiers qu'elle a créés elle-même, jamais le reste du Drive.
/// </summary>
public static class GoogleAuth
{
    public const string Scope = "https://www.googleapis.com/auth/drive.file";
    const string AuthUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    const string TokenUrl = "https://oauth2.googleapis.com/token";

    /// <summary>Ouvre la page Google dans le navigateur et retourne le jeton de renouvellement (refresh token).</summary>
    public static async Task<string> AuthorizeAsync(HttpClient http, string clientId, string clientSecret, Action<string> openBrowser, CancellationToken ct = default)
    {
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop(); }
        var redirect = $"http://127.0.0.1:{port}/";
        var verifier = B64(RandomNumberGenerator.GetBytes(32));
        var challenge = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = B64(RandomNumberGenerator.GetBytes(16));

        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();
        openBrowser($"{AuthUrl}?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirect)}&response_type=code"
            + $"&scope={Uri.EscapeDataString(Scope)}&code_challenge={challenge}&code_challenge_method=S256&state={state}&access_type=offline&prompt=consent");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        using var reg = timeout.Token.Register(() => { try { listener.Stop(); } catch { } });
        HttpListenerContext ctx;
        try { ctx = await listener.GetContextAsync(); }
        catch (Exception) when (timeout.IsCancellationRequested) { throw new DriveAuthException("Connexion Google annulée (délai dépassé)."); }

        var q = ctx.Request.QueryString;
        var ok = q["state"] == state && q["code"] is { Length: > 0 };
        var html = ok ? "Campus Manager est connecté à Google Drive. Tu peux fermer cet onglet." : "Connexion refusée ou annulée. Tu peux fermer cet onglet.";
        var bytes = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><body style=\"font-family:sans-serif;padding:40px\">{html}</body>");
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.OutputStream.WriteAsync(bytes, ct);
        ctx.Response.Close();
        if (!ok) throw new DriveAuthException(q["error"] is { } err ? $"Connexion Google refusée ({err})." : "Connexion Google refusée.");

        var json = await PostToken(http, new()
        {
            ["code"] = q["code"]!, ["client_id"] = clientId, ["client_secret"] = clientSecret,
            ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code", ["code_verifier"] = verifier,
        }, ct);
        return json["refresh_token"]?.GetValue<string>() ?? throw new DriveAuthException("Google n'a pas donné de jeton de renouvellement.");
    }

    /// <summary>Jeton d'accès (valable ~1 h) et sa durée en secondes.</summary>
    public static async Task<(string Access, int ExpiresIn)> RefreshAsync(HttpClient http, string clientId, string clientSecret, string refreshToken, CancellationToken ct = default)
    {
        var json = await PostToken(http, new()
        {
            ["client_id"] = clientId, ["client_secret"] = clientSecret, ["refresh_token"] = refreshToken, ["grant_type"] = "refresh_token",
        }, ct);
        return (json["access_token"]!.GetValue<string>(), json["expires_in"]?.GetValue<int>() ?? 3600);
    }

    static async Task<JsonNode> PostToken(HttpClient http, Dictionary<string, string> form, CancellationToken ct)
    {
        using var res = await http.PostAsync(TokenUrl, new FormUrlEncodedContent(form), ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            // invalid_grant = accès retiré ou jeton expiré ; invalid_client = identifiants de l'appli faux.
            var err = JsonNode.Parse(body)?["error"]?.GetValue<string>() ?? res.StatusCode.ToString();
            throw new DriveAuthException(err switch
            {
                "invalid_grant" => "Accès Google expiré ou retiré : reconnecte-toi.",
                "invalid_client" or "unauthorized_client" => "ID client ou code secret Google incorrect.",
                _ => $"Connexion Google impossible ({err}).",
            });
        }
        return JsonNode.Parse(body)!;
    }

    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>API Google Drive v3 (REST), limitée au dossier « Campus Manager » à la racine du Drive.</summary>
public sealed class GoogleDriveApi(HttpClient http, string clientId, string clientSecret, string refreshToken) : IDriveApi
{
    public const string FolderName = "Campus Manager";
    const string Api = "https://www.googleapis.com/drive/v3/files";
    const string Upload = "https://www.googleapis.com/upload/drive/v3/files";
    const string FolderMime = "application/vnd.google-apps.folder";
    const string Fields = "id,name,mimeType,parents,md5Checksum,modifiedTime,size";

    string? _access;
    DateTime _expires;
    readonly Dictionary<string, string> _folders = new(StringComparer.OrdinalIgnoreCase); // "" = dossier de l'appli

    async Task<HttpResponseMessage> Send(Func<HttpRequestMessage> make, CancellationToken ct, HttpCompletionOption opt = HttpCompletionOption.ResponseContentRead)
    {
        if (_access == null || DateTime.UtcNow > _expires)
        {
            var (a, sec) = await GoogleAuth.RefreshAsync(http, clientId, clientSecret, refreshToken, ct);
            _access = a; _expires = DateTime.UtcNow.AddSeconds(sec - 60);
        }
        var req = make();
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _access);
        var res = await http.SendAsync(req, opt, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized) { res.Dispose(); throw new DriveAuthException("Accès Google refusé : reconnecte-toi."); }
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            res.Dispose();
            throw new HttpRequestException($"Google Drive : {(int)res.StatusCode} {Short(body)}");
        }
        return res;
    }

    static string Short(string s) { try { return JsonNode.Parse(s)?["error"]?["message"]?.GetValue<string>() ?? ""; } catch { return ""; } }

    async Task<JsonNode> Json(Func<HttpRequestMessage> make, CancellationToken ct)
    {
        using var res = await Send(make, ct);
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!;
    }

    static StringContent JsonBody(object o) => new(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json");
    static string Q(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'");

    async Task<string> RootId(CancellationToken ct)
    {
        if (_folders.TryGetValue("", out var id)) return id;
        var q = Uri.EscapeDataString($"name='{FolderName}' and mimeType='{FolderMime}' and 'root' in parents and trashed=false");
        var found = await Json(() => new(HttpMethod.Get, $"{Api}?q={q}&fields=files(id)&spaces=drive"), ct);
        id = found["files"]!.AsArray().FirstOrDefault()?["id"]?.GetValue<string>()
            ?? (await Json(() => new(HttpMethod.Post, $"{Api}?fields=id") { Content = JsonBody(new { name = FolderName, mimeType = FolderMime, parents = new[] { "root" } }) }, ct))["id"]!.GetValue<string>();
        return _folders[""] = id;
    }

    public async Task<List<RemoteFile>> ListAsync(CancellationToken ct = default)
    {
        var root = await RootId(ct);
        // drive.file : la liste ne contient que les fichiers de l'appli → une seule requête paginée pour tout l'arbre.
        var items = new List<JsonNode>();
        string? page = null;
        do
        {
            var url = $"{Api}?q={Uri.EscapeDataString("trashed=false")}&pageSize=1000&spaces=drive&fields=nextPageToken,files({Fields})" + (page != null ? $"&pageToken={Uri.EscapeDataString(page)}" : "");
            var j = await Json(() => new(HttpMethod.Get, url), ct);
            items.AddRange(j["files"]!.AsArray().Where(x => x != null)!);
            page = j["nextPageToken"]?.GetValue<string>();
        } while (page != null);

        var byId = items.ToDictionary(x => x["id"]!.GetValue<string>());
        var paths = new Dictionary<string, string?> { [root] = "" };
        string? PathOf(string id, int depth = 0)
        {
            if (paths.TryGetValue(id, out var p)) return p;
            if (depth > 64 || !byId.TryGetValue(id, out var n)) return paths[id] = null; // hors du dossier de l'appli
            var parent = n["parents"]?.AsArray().FirstOrDefault()?.GetValue<string>();
            var pp = parent == null ? null : PathOf(parent, depth + 1);
            return paths[id] = pp == null ? null : (pp.Length == 0 ? "" : pp + "/") + n["name"]!.GetValue<string>();
        }

        var files = new List<RemoteFile>();
        foreach (var n in items)
        {
            var id = n["id"]!.GetValue<string>();
            var path = PathOf(id);
            if (path == null) continue;
            if (n["mimeType"]?.GetValue<string>() == FolderMime) { _folders.TryAdd(path, id); continue; }
            if (n["md5Checksum"] == null) continue; // Google Docs natifs : pas de contenu binaire
            files.Add(ToRemote(n, path));
        }
        return files;
    }

    static RemoteFile ToRemote(JsonNode n, string path) => new(
        n["id"]!.GetValue<string>(), path, n["md5Checksum"]?.GetValue<string>(),
        DateTime.TryParse(n["modifiedTime"]?.GetValue<string>(), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? d.Ticks : 0,
        long.TryParse(n["size"]?.GetValue<string>(), out var s) ? s : 0);

    async Task<string> FolderId(string relDir, CancellationToken ct)
    {
        if (relDir.Length == 0) return await RootId(ct);
        if (_folders.TryGetValue(relDir, out var id)) return id;
        var slash = relDir.LastIndexOf('/');
        var parent = await FolderId(slash < 0 ? "" : relDir[..slash], ct);
        var name = relDir[(slash + 1)..];
        var q = Uri.EscapeDataString($"name='{Q(name)}' and mimeType='{FolderMime}' and '{parent}' in parents and trashed=false");
        var found = await Json(() => new(HttpMethod.Get, $"{Api}?q={q}&fields=files(id)&spaces=drive"), ct);
        id = found["files"]!.AsArray().FirstOrDefault()?["id"]?.GetValue<string>()
            ?? (await Json(() => new(HttpMethod.Post, $"{Api}?fields=id") { Content = JsonBody(new { name, mimeType = FolderMime, parents = new[] { parent } }) }, ct))["id"]!.GetValue<string>();
        return _folders[relDir] = id;
    }

    public async Task<RemoteFile> UploadAsync(string relPath, string localPath, string? existingId, CancellationToken ct = default)
    {
        var modified = File.GetLastWriteTimeUtc(localPath).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        // Envoi « reprenable » : une requête pour ouvrir la session (métadonnées), une pour le contenu ; marche pour toutes les tailles.
        string location;
        if (existingId == null)
        {
            var slash = relPath.LastIndexOf('/');
            var parent = await FolderId(slash < 0 ? "" : relPath[..slash], ct);
            using var start = await Send(() => new(HttpMethod.Post, $"{Upload}?uploadType=resumable&fields={Fields}")
                { Content = JsonBody(new { name = relPath[(slash + 1)..], parents = new[] { parent }, modifiedTime = modified }) }, ct);
            location = start.Headers.Location!.ToString();
        }
        else
        {
            using var start = await Send(() => new(HttpMethod.Patch, $"{Upload}/{existingId}?uploadType=resumable&fields={Fields}")
                { Content = JsonBody(new { modifiedTime = modified }) }, ct);
            location = start.Headers.Location!.ToString();
        }
        await using var fs = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var j = await Json(() => new(HttpMethod.Put, location) { Content = new StreamContent(fs) }, ct);
        return ToRemote(j, relPath);
    }

    public async Task DownloadAsync(string id, string destPath, CancellationToken ct = default)
    {
        using var res = await Send(() => new(HttpMethod.Get, $"{Api}/{id}?alt=media"), ct, HttpCompletionOption.ResponseHeadersRead);
        await using var outp = File.Create(destPath);
        await res.Content.CopyToAsync(outp, ct);
    }

    public async Task TrashAsync(string id, CancellationToken ct = default)
    {
        using var _ = await Send(() => new(HttpMethod.Patch, $"{Api}/{id}") { Content = JsonBody(new { trashed = true }) }, ct);
    }
}
