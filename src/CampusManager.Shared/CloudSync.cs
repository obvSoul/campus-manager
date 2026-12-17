using CampusManager.Core.Cloud;

namespace CampusManager.Shared;

/// <summary>
/// Synchro de la bibliothèque avec Google Drive, pour transférer les dossiers entre plusieurs PC.
/// L'ID client OAuth (créé une fois sur console.cloud.google.com) est gardé dans les réglages ;
/// le jeton de renouvellement Google est chiffré comme le jeton EPREL.
/// </summary>
public sealed class CloudSync(AppServices s, ITokenStore tokens, Action<string> openBrowser, Func<string, bool> trashLocal)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    int _running;

    public string ClientId { get => s.Setting("driveClientId") ?? ""; set => s.SetSetting("driveClientId", value.Trim()); }
    public string ClientSecret { get => s.Setting("driveClientSecret") ?? ""; set => s.SetSetting("driveClientSecret", value.Trim()); }
    public bool Configured => ClientId.Length > 0 && ClientSecret.Length > 0;
    public bool Connected => tokens.Load() != null;
    public bool Running => _running == 1;
    public string Status { get => s.Setting("driveStatus") ?? ""; private set => s.SetSetting("driveStatus", value); }

    public event Action? Changed;

    public async Task ConnectAsync()
    {
        var refresh = await GoogleAuth.AuthorizeAsync(Http, ClientId, ClientSecret, openBrowser);
        tokens.Save(refresh);
        s.Db.Execute("DELETE FROM drive_state"); // nouveau compte possible : premier passage sans suppression
        Status = "Connecté à Google Drive.";
        Changed?.Invoke();
    }

    public void Disconnect()
    {
        tokens.Clear();
        s.Db.Execute("DELETE FROM drive_state");
        Status = "";
        Changed?.Invoke();
    }

    /// <summary>Envoie et récupère les fichiers. Ne fait rien si non connecté ou déjà en cours. Retourne le message affiché.</summary>
    public async Task<string> SyncAsync()
    {
        var refresh = tokens.Load();
        if (refresh == null || !Configured) return Status;
        if (Interlocked.Exchange(ref _running, 1) == 1) return Status;
        Status = "Synchronisation Google Drive…"; Changed?.Invoke();
        try
        {
            // D'abord rapprocher la base du disque, pour que les fichiers reçus soient repris ensuite.
            await Task.Run(s.RescanDisk);
            var api = new GoogleDriveApi(Http, ClientId, ClientSecret, refresh);
            var r = await Task.Run(() => DriveSync.RunAsync(api, s.Db, s.Lib, trashLocal));
            s.Log($"drive : {r.Uploaded} envoyés, {r.Downloaded} reçus, {r.TrashedRemote}+{r.TrashedLocal} à la corbeille, {r.Conflicts} conflits, {r.Errors.Count} erreurs");
            foreach (var e in r.Errors) s.Log($"drive erreur : {e}");
            if (r.Changed && await Task.Run(s.RescanDisk)) s.NotifyChanged();
            Status = $"Google Drive : {r.Uploaded} envoyé(s), {r.Downloaded} reçu(s)"
                + (r.TrashedLocal + r.TrashedRemote > 0 ? $", {r.TrashedLocal + r.TrashedRemote} supprimé(s) (corbeille)" : "")
                + (r.Conflicts > 0 ? $", {r.Conflicts} conflit(s) gardé(s) en double" : "")
                + (r.Errors.Count > 0 ? $", {r.Errors.Count} erreur(s) (voir le journal)" : "")
                + $" · {DateTime.Now:dd/MM HH:mm}";
        }
        catch (DriveAuthException e) { Status = e.Message; }
        catch (Exception e) { s.Log($"drive échec : {e.Message}"); Status = e is HttpRequestException or TaskCanceledException ? "Google Drive injoignable : nouvel essai plus tard." : $"Google Drive : {e.Message}"; }
        finally { Interlocked.Exchange(ref _running, 0); Changed?.Invoke(); }
        return Status;
    }
}
