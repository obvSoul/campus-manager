using CampusManager.Core.Sync;

namespace CampusManager.Gnome;

/// <summary>
/// Connexion SSO UPEC (WebKitGTK). Elle ne sert QU'À obtenir un jeton : on charge la page de connexion UPEC,
/// on n'injecte rien et on ne lit pas la saisie, on intercepte seulement la redirection finale moodlemobile://token=…
/// Même logique que la fenêtre de connexion Windows.
/// </summary>
public sealed class LoginWindow : Adw.Window
{
    readonly string _base;
    readonly string _passport = Sso.NewPassport();
    readonly Action<string> _log;
    readonly TaskCompletionSource<string> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly WebKit.WebView _web;
    int _relaunches;

    LoginWindow(string baseUrl, Action<string> log, Gtk.Window? parent)
    {
        _base = baseUrl;
        _log = log;
        _web = WebKit.WebView.New();
        SetTitle("Connexion EPREL (UPEC)");
        SetDefaultSize(520, 740);
        SetModal(parent != null);
        if (parent != null) SetTransientFor(parent);

        var header = Adw.HeaderBar.New();
        header.SetTitleWidget(Adw.WindowTitle.New("Connexion EPREL", "Ton mot de passe est saisi sur la page de l'UPEC"));
        var view = Adw.ToolbarView.New();
        view.AddTopBar(header);
        _web.SetVexpand(true);
        view.SetContent(_web);
        SetContent(view);

        _web.OnDecidePolicy += (_, e) =>
        {
            if (e.DecisionType is not (WebKit.PolicyDecisionType.NavigationAction or WebKit.PolicyDecisionType.NewWindowAction)) return false;
            var uri = ((WebKit.NavigationPolicyDecision)e.Decision).GetNavigationAction().GetRequest().GetUri() ?? "";
            if (Sso.IsTokenRedirect(uri)) { e.Decision.Ignore(); OnToken(uri); return true; }
            if (uri.StartsWith("http")) _log($"  → {PathOf(uri)}");
            return false;
        };
        _web.OnLoadChanged += (_, e) => { if (e.LoadEvent == WebKit.LoadEvent.Finished) OnLoaded(); };
        OnCloseRequest += (_, _) =>
        {
            _done.TrySetException(new Exception("Connexion annulée"));
            return false;
        };
    }

    static bool _webkitLoaded;

    public static Task<string> LoginAsync(string baseUrl, Action<string> log, Gtk.Window? parent)
    {
        // Le moteur web pèse lourd : chargé seulement quand on en a besoin.
        if (!_webkitLoaded) { WebKit.Module.Initialize(); _webkitLoaded = true; }
        var w = new LoginWindow(baseUrl, log, parent);
        w.Present();
        w._web.LoadUri(Sso.BuildLaunchUrl(baseUrl, w._passport));
        return w._done.Task;
    }

    /// <summary>Journal : seulement origine + chemin des pages web. Une URL d'application contient le jeton : jamais écrite.</summary>
    static string PathOf(string url)
    {
        try
        {
            var u = new Uri(url);
            return u.Scheme is "https" or "http" ? $"{u.GetLeftPart(UriPartial.Authority)}{u.AbsolutePath[..Math.Min(60, u.AbsolutePath.Length)]}" : "(redirection vers l'application)";
        }
        catch { return "?"; }
    }

    void OnLoaded()
    {
        if (_done.Task.IsCompleted) return;
        Uri u;
        try { u = new Uri(_web.GetUri() ?? ""); } catch { return; }
        _log($"  page : {u.GetLeftPart(UriPartial.Authority)}{u.AbsolutePath}");
        var origin = new Uri(_base).GetLeftPart(UriPartial.Authority);
        if (u.GetLeftPart(UriPartial.Authority) == origin && !u.AbsolutePath.StartsWith("/login") && !u.AbsolutePath.Contains("/mobile/launch") && _relaunches < 2)
        {
            // Connecté mais resté sur le tableau de bord : on réclame le jeton.
            _relaunches++;
            _log("  connecté : demande du jeton…");
            _web.LoadUri(Sso.BuildLaunchUrl(_base, _passport));
        }
    }

    void OnToken(string url)
    {
        try
        {
            var (token, _) = Sso.ParseTokenUrl(url, _base, _passport);
            _done.TrySetResult(token);
        }
        catch (Exception e) { _done.TrySetException(e); }
        GnomeApp.OnUi(Close);
    }
}
