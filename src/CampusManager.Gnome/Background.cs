namespace CampusManager.Gnome;

/// <summary>
/// Synchronisation automatique en arrière-plan + notifications GNOME (mêmes règles que Windows : <see cref="AutoSyncRules"/>).
/// Une synchro automatique n'ouvre jamais la fenêtre de connexion : si la session a expiré, une notification le dit.
/// </summary>
public sealed class Background
{
    readonly GnomeApp _app;
    long? _lastAttempt;
    bool _loginNotified;

    AppServices S => _app.Services;

    public Background(GnomeApp app) => _app = app;

    public int Minutes
    {
        get => int.TryParse(S.Setting("autoSyncMinutes"), out var m) ? m : AutoSyncRules.DefaultMinutes;
        set => S.SetSetting("autoSyncMinutes", value.ToString());
    }

    public NotifySettings Notify
    {
        get => NotifySettings.FromJson(S.Setting("notifications"));
        set => S.SetSetting("notifications", value.ToJson());
    }

    public void Start() => GLib.Functions.TimeoutAddSeconds(GLib.Constants.PRIORITY_DEFAULT, 60, () => { _ = TickAsync(); return true; });

    async Task TickAsync()
    {
        try
        {
            var now = Fmt.Now();
            // Pas plus d'une tentative par intervalle, même hors ligne.
            var last = Math.Max(S.State.LastAt ?? 0, _lastAttempt ?? 0);
            if (!S.State.Running && AutoSyncRules.IsDue(last == 0 ? null : last, Minutes, now))
            {
                _lastAttempt = now;
                await RunAsync(now);
            }
            CheckDeadlines(now);
        }
        catch (Exception e) { S.Log($"arrière-plan : {e.Message}"); }
    }

    async Task RunAsync(long started)
    {
        var st = await S.SyncAsync(relogin: false, interactive: false);
        GnomeApp.TrimMemory();
        var n = Notify;
        if (st.NeedsLogin)
        {
            if (n.Enabled && !_loginNotified)
                Show("login", "Connexion EPREL nécessaire", "La session a expiré : ouvre Campus Manager et synchronise pour te reconnecter.", "settings");
            _loginNotified = true;
            return;
        }
        _loginNotified = false;
        if (!n.Enabled || !n.NewFiles) return;
        var fresh = AutoSyncRules.NewFilesSince(S.Db, started);
        if (fresh.Count > 0) Show("new-files", "Nouveaux documents sur EPREL", AutoSyncRules.NewFilesMessage(fresh), "recent");
    }

    void CheckDeadlines(long now)
    {
        var n = Notify;
        if (!n.Enabled || !n.Deadlines) return;
        var notified = (S.Setting("notifiedDeadlines") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => long.TryParse(x, out var v) ? v : 0).ToHashSet();
        var due = AutoSyncRules.DueSoon(Core.Queries.Queries.ListAssignments(S.Db, now), now, notified);
        if (due.Count == 0) return;
        foreach (var a in due)
        {
            Show($"due-{a.Id}", $"À rendre {Fmt.TimeLeft(a.DueAt).ToLowerInvariant()}", $"{a.Name} · {a.Course}", "assignments");
            notified.Add(a.Id);
        }
        S.SetSetting("notifiedDeadlines", string.Join(',', notified));
    }

    /// <summary>Notification GNOME ; un clic ouvre la page indiquée.</summary>
    public void Show(string id, string title, string body, string page)
    {
        var n = Gio.Notification.New(title);
        n.SetBody(body);
        n.SetDefaultActionAndTarget("app.show-page", GLib.Variant.NewString(page));
        _app.App.SendNotification(id, n);
    }

    /// <summary>Synchronise tout de suite (bouton « Tester »), sans attendre l'intervalle.</summary>
    public Task RunNowAsync() { _lastAttempt = Fmt.Now(); return RunAsync(Fmt.Now()); }
}
