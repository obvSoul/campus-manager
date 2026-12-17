using System.Windows.Threading;
using CampusManager.Core.Queries;

namespace CampusManager.App.Services;

/// <summary>
/// Synchronisation automatique en arrière-plan + notifications Windows.
/// Une synchro automatique n'ouvre jamais la fenêtre de connexion : si la session a expiré, une notification le dit.
/// </summary>
public sealed class AutoSync
{
    readonly AppServices _s;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    long? _lastAttempt;
    bool _loginNotified;

    public AutoSync(AppServices s)
    {
        _s = s;
        _timer.Tick += async (_, _) => await TickAsync();
    }

    public int Minutes
    {
        get => int.TryParse(_s.Setting("autoSyncMinutes"), out var m) ? m : AutoSyncRules.DefaultMinutes;
        set => _s.SetSetting("autoSyncMinutes", value.ToString());
    }

    public NotifySettings Notify
    {
        get => NotifySettings.FromJson(_s.Setting("notifications"));
        set => _s.SetSetting("notifications", value.ToJson());
    }

    public void Start() => _timer.Start();

    async Task TickAsync()
    {
        var now = Fmt.Now();
        // Pas plus d'une tentative par intervalle, même hors ligne.
        var last = Math.Max(_s.State.LastAt ?? 0, _lastAttempt ?? 0);
        if (!_s.State.Running && AutoSyncRules.IsDue(last == 0 ? null : last, Minutes, now))
        {
            _lastAttempt = now;
            await RunAsync(now);
        }
        CheckDeadlines(now);
    }

    async Task RunAsync(long started)
    {
        var st = await _s.SyncAsync(relogin: false, interactive: false);
        // Les fichiers EPREL et ceux de « Mon travail » partent ensuite sur Google Drive (si connecté), même sans EPREL.
        await App.Cloud.SyncAsync();
        var n = Notify;
        if (st.NeedsLogin)
        {
            if (n.Enabled && !_loginNotified)
                Notifier.Show("Connexion EPREL nécessaire", "La session a expiré : ouvre Campus Manager et synchronise pour te reconnecter.", "settings");
            _loginNotified = true;
            return;
        }
        _loginNotified = false;
        if (!n.Enabled || !n.NewFiles) return;
        var fresh = AutoSyncRules.NewFilesSince(_s.Db, started);
        if (fresh.Count > 0) Notifier.Show("Nouveaux documents sur EPREL", AutoSyncRules.NewFilesMessage(fresh), "recent");
    }

    void CheckDeadlines(long now)
    {
        var n = Notify;
        if (!n.Enabled || !n.Deadlines) return;
        var notified = (_s.Setting("notifiedDeadlines") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => long.TryParse(x, out var v) ? v : 0).ToHashSet();
        var due = AutoSyncRules.DueSoon(Queries.ListAssignments(_s.Db, now), now, notified);
        if (due.Count == 0) return;
        foreach (var a in due)
        {
            Notifier.Show($"À rendre {Fmt.TimeLeft(a.DueAt).ToLowerInvariant()}", $"{a.Name} · {a.Course}", "assignments");
            notified.Add(a.Id);
        }
        _s.SetSetting("notifiedDeadlines", string.Join(',', notified));
    }

    /// <summary>Synchronise tout de suite (bouton « Tester »), sans attendre l'intervalle.</summary>
    public Task RunNowAsync() { _lastAttempt = Fmt.Now(); return RunAsync(Fmt.Now()); }
}
