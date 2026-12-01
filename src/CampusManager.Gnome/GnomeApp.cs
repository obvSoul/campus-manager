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

    MainWindow? _window;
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

        app.OnStartup += (_, _) => Ui.LoadCss();
        app.OnActivate += (_, _) =>
        {
            var first = !_activatedOnce;
            _activatedOnce = true;
            if (first && _startHidden) { app.Hold(); return; }
            ShowWindow(first ? _startPage : null);
        };
    }

    /// <summary>Affiche la fenêtre (la crée si besoin) et, si demandé, une page.</summary>
    public void ShowWindow(string? page = null)
    {
        if (_window == null)
        {
            _window = new MainWindow(this);
            _window.OnCloseRequest += (_, _) => { _window = null; return false; };
        }
        if (page != null) _window.ShowPage(page);
        _window.Present();
    }

    /// <summary>Exécute <paramref name="action"/> sur le fil GTK (depuis n'importe quel thread).</summary>
    public static void OnUi(Action action) => GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () => { action(); return false; });

    public void Dispose() => Services.Dispose();
}
