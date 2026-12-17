using System.Net;
using CampusManager.Core.Cloud;

namespace CampusManager.Tests;

public sealed class GoogleDriveApiTests
{
    /// <summary>Faux serveurs Google : répond selon l'URL et garde les requêtes.</summary>
    sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public readonly List<string> Calls = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls.Add($"{r.Method} {Uri.UnescapeDataString(r.RequestUri!.ToString())}");
            return Task.FromResult(f(r));
        }
    }
    static HttpResponseMessage Json(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s) };

    [Fact]
    public async Task ListBuildsPathsUnderTheAppFolder()
    {
        var stub = new Stub(r =>
        {
            var u = Uri.UnescapeDataString(r.RequestUri!.ToString());
            if (u.Contains("oauth2")) return Json("""{"access_token":"A","expires_in":3600}""");
            if (u.Contains("'root' in parents")) return Json("""{"files":[{"id":"ROOT"}]}""");
            return Json("""
            {"files":[
              {"id":"ROOT","name":"Campus Manager","mimeType":"application/vnd.google-apps.folder","parents":["MYDRIVE"]},
              {"id":"S1","name":"Semestre 1","mimeType":"application/vnd.google-apps.folder","parents":["ROOT"]},
              {"id":"F1","name":"tp.sh","mimeType":"text/plain","parents":["S1"],"md5Checksum":"abc","modifiedTime":"2026-12-04T10:00:00.000Z","size":"12"},
              {"id":"X","name":"ailleurs.txt","mimeType":"text/plain","parents":["AUTRE"],"md5Checksum":"zz"},
              {"id":"G","name":"doc","mimeType":"application/vnd.google-apps.document","parents":["ROOT"]}
            ]}
            """);
        });
        var api = new GoogleDriveApi(new HttpClient(stub), "id", "secret", "refresh");
        var files = await api.ListAsync();
        var f = Assert.Single(files);
        Assert.Equal(("F1", "Semestre 1/tp.sh", "abc", 12L), (f.Id, f.RelPath, f.Md5, f.Size));
        Assert.Equal(new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc).Ticks, f.ModifiedTicks);
        Assert.Equal(1, stub.Calls.Count(c => c.Contains("oauth2"))); // jeton d'accès demandé une seule fois
    }

    [Fact]
    public async Task UploadCreatesMissingFoldersThenSendsContent()
    {
        var tmp = Path.GetTempFileName();
        File.WriteAllText(tmp, "echo");
        try
        {
            var stub = new Stub(r =>
            {
                var u = Uri.UnescapeDataString(r.RequestUri!.ToString());
                if (u.Contains("oauth2")) return Json("""{"access_token":"A","expires_in":3600}""");
                if (r.Method == HttpMethod.Get) return Json(u.Contains("'root' in parents") ? """{"files":[{"id":"ROOT"}]}""" : """{"files":[]}""");
                if (u.Contains("uploadType=resumable"))
                {
                    var res = Json("{}"); res.Headers.Location = new Uri("https://upload.example/session"); return res;
                }
                if (r.Method == HttpMethod.Put) return Json("""{"id":"NEW","md5Checksum":"m","size":"4"}""");
                return Json("""{"id":"DIR"}"""); // création de dossier
            });
            var api = new GoogleDriveApi(new HttpClient(stub), "id", "secret", "refresh");
            var r = await api.UploadAsync("Semestre 1/TP/tp.sh", tmp, null);
            Assert.Equal(("NEW", "m"), (r.Id, r.Md5));
            Assert.Contains(stub.Calls, c => c.StartsWith("PUT https://upload.example/session"));
            Assert.Equal(2, stub.Calls.Count(c => c.StartsWith("POST https://www.googleapis.com/drive/v3/files?fields=id"))); // « Semestre 1 » puis « TP »
        }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public async Task RejectedRefreshTokenAsksToReconnect()
    {
        var stub = new Stub(_ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":"invalid_grant"}""") });
        var api = new GoogleDriveApi(new HttpClient(stub), "id", "secret", "refresh");
        var e = await Assert.ThrowsAsync<DriveAuthException>(() => api.ListAsync());
        Assert.Contains("reconnecte", e.Message);
    }
}
