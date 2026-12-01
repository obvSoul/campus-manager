using CampusManager.Core.Queries;
using CampusManager.Gnome.Pages;

namespace CampusManager.Gnome;

/// <summary>
/// Fenêtre principale : barre latérale (pages puis matières par semestre) et contenu à droite,
/// avec la synchro, la recherche et le menu dans la barre d'en-tête.
/// </summary>
public sealed class MainWindow : Adw.ApplicationWindow
{
    public static readonly (string Id, string Label, string Icon)[] Pages =
    [
        ("home", "Accueil", "go-home-symbolic"),
        ("files", "Fichiers", "folder-documents-symbolic"),
        ("assignments", "Devoirs", "object-select-symbolic"),
        ("tdtp", "TD / TP", "applications-science-symbolic"),
        ("recent", "Récents", "document-open-recent-symbolic"),
        ("favorites", "Favoris", "starred-symbolic"),
    ];

    readonly GnomeApp _app;
    readonly Gtk.ListBox _nav = Gtk.ListBox.New();
    readonly Adw.NavigationSplitView _split = Adw.NavigationSplitView.New();
    readonly Adw.NavigationPage _contentPage;
    readonly Adw.WindowTitle _title = Adw.WindowTitle.New("Accueil", "");
    readonly Gtk.SearchEntry _search = Gtk.SearchEntry.New();
    readonly Gtk.Button _syncButton = Gtk.Button.NewFromIconName("view-refresh-symbolic");
    readonly Adw.ToolbarView _contentToolbar = Adw.ToolbarView.New();
    readonly Dictionary<Gtk.ListBoxRow, (string Page, long? CourseId)> _rows = new();
    IPage? _current;
    string _currentId = "home";
    long? _currentCourse;

    public string Search => _search.GetText();

    public MainWindow(GnomeApp app)
    {
        _app = app;
        SetApplication(app.App);
        SetTitle("Campus Manager");
        SetDefaultSize(1180, 760);
        SetSizeRequest(360, 480);

        // ----- Barre latérale -----
        _nav.AddCssClass("navigation-sidebar");
        _nav.OnRowActivated += (_, e) => { if (_rows.TryGetValue(e.Row, out var r)) Navigate(r.Page, r.CourseId); };
        var sideScroll = Gtk.ScrolledWindow.New();
        sideScroll.SetChild(_nav);
        sideScroll.SetVexpand(true);
        var sideHeader = Adw.HeaderBar.New();
        sideHeader.SetTitleWidget(Adw.WindowTitle.New("Campus Manager", ""));
        _syncButton.SetTooltipText("Synchroniser avec EPREL");
        _syncButton.OnClicked += async (_, _) => await RunSync();
        sideHeader.PackStart(_syncButton);
        var sideToolbar = Adw.ToolbarView.New();
        sideToolbar.AddTopBar(sideHeader);
        sideToolbar.SetContent(sideScroll);
        var sidebar = Adw.NavigationPage.New(sideToolbar, "Campus Manager");
        _split.SetSidebar(sidebar);

        // ----- Contenu -----
        var header = Adw.HeaderBar.New();
        header.SetTitleWidget(_title);
        _search.SetPlaceholderText("Rechercher…");
        _search.SetHexpand(false);
        _search.SetWidthChars(24);
        _search.OnSearchChanged += (_, _) => { if (_search.GetText().Length > 0 && _currentId == "home") Navigate("files", null); else _current?.Refresh(); };
        header.PackEnd(MakeMenuButton());
        header.PackEnd(_search);
        _contentToolbar.AddTopBar(header);
        _contentPage = Adw.NavigationPage.New(_contentToolbar, "Accueil");
        _split.SetContent(_contentPage);
        _split.SetMinSidebarWidth(240);
        _split.SetMaxSidebarWidth(300);

        // Fenêtre étroite : la barre latérale se replie.
        var bp = Adw.Breakpoint.New(Adw.BreakpointCondition.Parse("max-width: 640sp"));
        bp.AddSetter(_split, "collapsed", new GObject.Value(true));
        AddBreakpoint(bp);
        _toasts.SetChild(_split);
        SetContent(_toasts);

        BuildNav();
        Navigate("home", null);

        // Rafraîchissements venant des services (thread de fond possible).
        _app.Services.DataChanged += OnDataChanged;
        _app.Services.StateChanged += OnStateChanged;
        OnCloseRequest += (_, _) =>
        {
            _app.Services.DataChanged -= OnDataChanged;
            _app.Services.StateChanged -= OnStateChanged;
            return false;
        };
    }

    void OnDataChanged() => GnomeApp.OnUi(() => { BuildNav(); _current?.Refresh(); });
    void OnStateChanged(SyncState s) => GnomeApp.OnUi(() =>
    {
        _syncButton.SetSensitive(!s.Running);
        _title.SetSubtitle(s.Running ? s.Message : "");
    });

    /// <summary>Synchronisation demandée à la main : la fenêtre de connexion UPEC peut s'ouvrir.</summary>
    public async Task RunSync()
    {
        var st = await _app.Services.SyncAsync(relogin: false);
        if (st.Message.Length > 0) ShowToast(st.Message);
    }

    /// <summary>Fichiers déposés sur une matière (copiés, ou déplacés s'ils sont déjà dans la bibliothèque).</summary>
    public void HandleDrop(string[] paths, long courseId, string? category)
    {
        try
        {
            var r = _app.Services.Lib.Drop(paths, courseId, category);
            _app.Services.Log($"dépôt : {r.Imported} importés, {r.Moved} déplacés, {r.Duplicates} doublons, {r.Skipped.Count} ignorés");
            ShowToast(Fmt.DescribeDrop(r));
            _app.Services.NotifyChanged();
        }
        catch (Exception ex) { ShowToast($"Dépôt impossible : {ex.Message}"); }
    }

    readonly Adw.ToastOverlay _toasts = Adw.ToastOverlay.New();
    public void ShowToast(string message) => _toasts.AddToast(Adw.Toast.New(GLib.Markup.EscapeText(message)));

    Gtk.MenuButton MakeMenuButton()
    {
        var menu = Gio.Menu.New();
        menu.Append("Paramètres", "win.settings");
        menu.Append("À propos de Campus Manager", "win.about");
        var settings = Gio.SimpleAction.New("settings", null);
        settings.OnActivate += (_, _) => ShowPage("settings");
        AddAction(settings);
        var about = Gio.SimpleAction.New("about", null);
        about.OnActivate += (_, _) => ShowAbout();
        AddAction(about);
        var b = Gtk.MenuButton.New();
        b.SetIconName("open-menu-symbolic");
        b.SetMenuModel(menu);
        b.SetTooltipText("Menu");
        return b;
    }

    void ShowAbout()
    {
        var d = Adw.AboutDialog.New();
        d.SetApplicationName("Campus Manager");
        d.SetApplicationIcon(GnomeApp.Id);
        d.SetVersion("0.2.0");
        d.SetComments("Tes cours EPREL (UPEC) rangés sur ton PC, tes devoirs et la recherche dans tes fichiers.");
        d.SetWebsite("https://github.com/obvSoul/campus-manager");
        d.SetLicenseType(Gtk.License.MitX11);
        d.Present(this);
    }

    /// <summary>Barre latérale : pages, puis « Mes matières » groupées par semestre.</summary>
    void BuildNav()
    {
        _nav.RemoveAll();
        _rows.Clear();
        Gtk.ListBoxRow? selected = null;
        foreach (var (id, label, icon) in Pages)
        {
            var row = NavRow(label, icon);
            _rows[row] = (id, null);
            if (_currentCourse == null && id == _currentId) selected = row;
        }
        foreach (var sem in Queries.Tree(_app.Services.Db))
        {
            var head = Gtk.ListBoxRow.New();
            head.SetActivatable(false);
            head.SetSelectable(false);
            var l = Gtk.Label.New(sem.Name.ToUpperInvariant());
            l.SetXalign(0);
            l.AddCssClass("caption-heading");
            l.AddCssClass("dim-label");
            l.SetMarginTop(14);
            l.SetMarginStart(6);
            head.SetChild(l);
            _nav.Append(head);
            foreach (var c in sem.Courses)
            {
                var row = NavRow(c.Folder, "folder-symbolic");
                _rows[row] = ("course", c.Id);
                if (_currentCourse == c.Id) selected = row;
            }
        }
        if (selected != null) _nav.SelectRow(selected);
    }

    Gtk.ListBoxRow NavRow(string label, string icon)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        box.Append(Gtk.Image.NewFromIconName(icon));
        var l = Gtk.Label.New(label);
        l.SetXalign(0);
        l.SetEllipsize(Pango.EllipsizeMode.End);
        l.SetTooltipText(label);
        box.Append(l);
        var row = Gtk.ListBoxRow.New();
        row.SetChild(box);
        _nav.Append(row);
        return row;
    }

    /// <summary>Page demandée de l'extérieur (ligne de commande, notification, menu).</summary>
    public void ShowPage(string page)
    {
        if (page == "settings") { SettingsDialog.Show(_app, this); return; }
        Navigate(Pages.Any(p => p.Id == page) ? page : "home", null);
        BuildNav();
    }

    public void Navigate(string page, long? courseId)
    {
        _currentId = page;
        _currentCourse = courseId;
        _current = PageFactory.Create(_app, this, page, courseId);
        var title = page == "course"
            ? Queries.Tree(_app.Services.Db).SelectMany(s => s.Courses).FirstOrDefault(c => c.Id == courseId)?.Folder ?? "Matière"
            : Pages.First(p => p.Id == page).Label;
        _title.SetTitle(title);
        _contentPage.SetTitle(title);
        _contentToolbar.SetContent(_current.Root);
        _split.SetShowContent(true);
    }
}
