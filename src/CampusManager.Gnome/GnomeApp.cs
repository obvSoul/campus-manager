using CampusManager.Core.Sync;
using CampusManager.Shared.Platform;

namespace CampusManager.Gnome;

/// <summary>
/// L'application : services partagés, fenêtre (créée à la demande, libérée à la fermeture), actions.
/// Les événements des services peuvent venir d'un thread de fond : ils sont relayés sur le fil GTK.
/// </summary>
public sealed class GnomeApp : IDisposable
{
    public const string Id = "fr.campusmanager.App";

    public static GnomeApp Current { get; private set; } = null!;
    public AppServices Services { get; }
    public Adw.Application App { get; }

    public Background Background { get; }
    public EndTheme Theme { get; }
    public WidgetHost Widget { get; }
    public LinuxAutostart Autostart { get; }

    MainWindow? _window;
    bool _held;
    readonly bool _startHidden;
    readonly string? _startPage;
    bool _activatedOnce;

    public GnomeApp(Adw.Application app, bool startHidden, string? startPage)
    {
        Current = this;
        App = app;
        _startHidden = startHidden;
        _startPage = startPage;

        var dataDir = LinuxPaths.DataDir(Environment.GetEnvironmentVariable);
        var root = Environment.GetEnvironmentVariable("CAMPUS_ROOT")
                   ?? LinuxPaths.DocumentsDir(Environment.GetEnvironmentVariable, LinuxPaths.XdgDocuments);
        Services = new AppServices(dataDir, root, new SecretTokenStore(dataDir),
            login: () => LoginWindow.LoginAsync(AppServices.Eprel, m => Services!.Log($"sso {m}"), _window),
            client: token => new MoodleClient(AppServices.Eprel, token),
            checkToken: async token => { await new MoodleClient(AppServices.Eprel, token).SiteInfoAsync(); return true; });
        Services.Log($"démarrage (GNOME) : données {dataDir}");

        var showPage = Gio.SimpleAction.New("show-page", GLib.VariantType.New("s"));
        showPage.OnActivate += (_, e) => ShowWindow(e.Parameter?.GetString(out nuint _) is { Length: > 0 } p ? p : null);
        app.AddAction(showPage);
        var syncAction = Gio.SimpleAction.New("sync", null);
        syncAction.OnActivate += async (_, _) => { ShowWindow(); if (_window != null) await _window.RunSync(); };
        app.AddAction(syncAction);

        // Déjà enregistrée (Program.cs) : le signal « startup » est passé, l'écran est prêt.
        Ui.LoadCss();
        Theme = new EndTheme(Services);

        // Démarrage avec la session : activé par défaut une fois, comme sous Windows (pas pour un essai CAMPUS_DATA_DIR).
        var exe = File.Exists("/usr/bin/campus-manager") ? "/usr/bin/campus-manager" : Environment.ProcessPath ?? "campus-manager";
        Autostart = new LinuxAutostart(LinuxAutostart.ConfigHome(Environment.GetEnvironmentVariable), exe);
        if (Services.Setting("autostart") == null && Environment.GetEnvironmentVariable("CAMPUS_DATA_DIR") == null) SetAutostart(true);
        else if (Autostart.IsEnabled) KeepRunning(true);

        Background = new Background(this);
        Background.Start();
        Widget = new WidgetHost(this);
        Widget.Init();
        Services.ScheduleIndex();

        app.OnActivate += (_, _) =>
        {
            var first = !_activatedOnce;
            _activatedOnce = true;
            if (first && _startHidden) { KeepRunning(true); return; }
            ShowWindow(first ? _startPage : null);
        };
    }

    /// <summary>Affiche la fenêtre (la crée si besoin) et, si demandé, une page.</summary>
    public void ShowWindow(string? page = null)
    {
        if (_window == null)
        {
            _window = new MainWindow(this);
            _window.OnCloseRequest += (_, _) =>
            {
                _window = null;
                // Fenêtre fermée : on rend sa mémoire (widgets GTK, pages) une fois qu'elle est détruite.
                GLib.Functions.TimeoutAddSeconds(GLib.Constants.PRIORITY_DEFAULT_IDLE, 2, () => { TrimMemory(); return false; });
                return false;
            };
        }
        if (page != null) _window.ShowPage(page);
        _window.Present();
    }

    /// <summary>Démarrage avec la session ; il garde aussi l'appli active fenêtre fermée (synchro en arrière-plan).</summary>
    public void SetAutostart(bool on)
    {
        try { Autostart.Set(on); } catch (Exception e) { Services.Log($"autostart : {e.Message}"); }
        Services.SetSetting("autostart", on ? "1" : "0");
        KeepRunning(on || _startHidden);
    }

    /// <summary>Sans fenêtre, GTK quitte l'appli ; « Hold » la garde active pour la synchro et les notifications.</summary>
    void KeepRunning(bool on)
    {
        if (on == _held) return;
        _held = on;
        if (on) App.Hold(); else App.Release();
    }

    static bool _trimScheduled;

    /// <summary>Après une série de reconstructions (navigation, synchro) : un seul nettoyage, 3 s plus tard.</summary>
    public static void ScheduleTrim()
    {
        if (_trimScheduled) return;
        _trimScheduled = true;
        GLib.Functions.TimeoutAddSeconds(GLib.Constants.PRIORITY_DEFAULT_IDLE, 3, () => { _trimScheduled = false; TrimMemory(); return false; });
    }

    /// <summary>Compacte le tas .NET puis rend au système la mémoire libre du tas C.</summary>
    public static void TrimMemory()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        GC.WaitForPendingFinalizers();
        Native.TrimNativeHeap();
    }

    /// <summary>Quitte l'appli et arrête le widget.</summary>
    public void QuitAll()
    {
        Widget.Stop();
        App.Quit();
    }

    /// <summary>Exécute <paramref name="action"/> sur le fil GTK (depuis n'importe quel thread).</summary>
    public static void OnUi(Action action) => GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () => { action(); return false; });

    public void Dispose()
    {
        Widget?.Stop();
        Services.Dispose();
    }
}
