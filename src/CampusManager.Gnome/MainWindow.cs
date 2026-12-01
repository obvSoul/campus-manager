using CampusManager.Core.Queries;
using CampusManager.Gnome.Pages;

namespace CampusManager.Gnome;

/// <summary>
/// Fenêtre principale, même disposition que la version Windows, au style end4-pC :
/// en-tête (logo, onglets en pilule, recherche, synchro, thème, paramètres, boutons de fenêtre),
/// carte « MES MATIÈRES » à gauche (semestres, matières, catégories), contenu à droite.
/// Fond translucide : Hyprland floute ce qu'il y a derrière.
/// </summary>
public sealed class MainWindow : Adw.ApplicationWindow
{
    public static readonly (string Id, string Label)[] Pages =
    [
        ("home", "Accueil"), ("files", "Fichiers"), ("assignments", "Devoirs"),
        ("tdtp", "TD / TP"), ("recent", "Récents"), ("favorites", "Favoris"),
    ];

    readonly GnomeApp _app;
    readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    readonly Dictionary<string, Gtk.ToggleButton> _tabs = new();
    readonly Gtk.SearchEntry _search = Gtk.SearchEntry.New();
    readonly Gtk.Button _syncButton = Gtk.Button.NewFromIconName("view-refresh-symbolic");
    readonly Gtk.Button _themeButton = Gtk.Button.New();
    readonly Gtk.ListBox _tree = Gtk.ListBox.New();
    readonly Gtk.Box _content = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    readonly Gtk.Label _pageTitle = Gtk.Label.New("");
    readonly Gtk.Label _syncMsg = Gtk.Label.New("");
    readonly Adw.ToastOverlay _toasts = Adw.ToastOverlay.New();
    readonly Gtk.Widget _leftPanel;
    readonly Dictionary<Gtk.ListBoxRow, Action> _treeActions = new();
    readonly Dictionary<Gtk.ListBoxRow, (long CourseId, string? Category)> _dropTargets = new();
    // Pages gardées et réutilisées : en recréer une à chaque clic garderait l'ancienne en mémoire (liaison Gir.Core).
    readonly Dictionary<string, IPage> _pages = new();
    readonly HashSet<string> _open = ["sem:Semestre 1"];
    IPage? _current;
    string _currentId = "home";
    long? _currentCourse;
    string? _currentCategory;
    bool _switching;
    Gtk.Label? _titleLabel;

    public string Search => _search.GetText();

    public MainWindow(GnomeApp app)
    {
        _app = app;
        SetApplication(app.App);
        SetTitle("Campus Manager");
        SetDefaultSize(1240, 800);
        SetSizeRequest(420, 480);
        AddCssClass("cm-window");
        _root.AddCssClass("cm-root");

        _root.Append(BuildHeader());

        // ----- Corps : matières à gauche, contenu à droite -----
        var body = Gtk.Box.New(Gtk.Orientation.Horizontal, 14);
        body.SetMarginStart(14); body.SetMarginEnd(14); body.SetMarginBottom(14);
        body.SetVexpand(true);
        _leftPanel = BuildTreePanel();
        body.Append(_leftPanel);

        var right = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        right.SetHexpand(true);
        var titleRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        _pageTitle.AddCssClass("title-2");
        _pageTitle.SetXalign(0);
        titleRow.Append(_pageTitle);
        _syncMsg.AddCssClass("dim-label"); _syncMsg.AddCssClass("caption");
        _syncMsg.SetEllipsize(Pango.EllipsizeMode.End);
        _syncMsg.SetHexpand(true); _syncMsg.SetXalign(1);
        titleRow.Append(_syncMsg);
        titleRow.SetMarginStart(4); titleRow.SetMarginEnd(4);
        right.Append(titleRow);
        _content.SetVexpand(true);
        right.Append(_content);
        body.Append(right);
        _root.Append(body);

        _toasts.SetChild(_root);
        SetContent(_toasts);

        // Fenêtre étroite : la carte des matières disparaît (les onglets restent).
        var bp = Adw.Breakpoint.New(Adw.BreakpointCondition.Parse("max-width: 820sp"));
        bp.AddSetter(_leftPanel, "visible", new GObject.Value(false));
        bp.AddSetter(_titleLabel!, "visible", new GObject.Value(false));
        AddBreakpoint(bp);
        OnNotify += (_, e) =>
        {
            if (e.Pspec.GetName() is "maximized" or "fullscreened")
            {
                if (IsMaximized() || IsFullscreen()) _root.AddCssClass("maximized"); else _root.RemoveCssClass("maximized");
            }
        };

        // Ctrl+F : rechercher ; Échap : effacer la recherche.
        var shortcuts = Gtk.ShortcutController.New();
        shortcuts.SetScope(Gtk.ShortcutScope.Managed);
        shortcuts.AddShortcut(Gtk.Shortcut.New(Gtk.ShortcutTrigger.ParseString("<Control>f"),
            Gtk.CallbackAction.New((_, _) => { _search.GrabFocus(); return true; })));
        AddController(shortcuts);
        _search.OnStopSearch += (_, _) => _search.SetText("");

        BuildTree();
        Navigate("home", null);
        UpdateThemeButton();

        _app.Services.DataChanged += OnDataChanged;
        _app.Services.StateChanged += OnStateChanged;
        _app.Theme.Changed += UpdateThemeButton;
        OnCloseRequest += (_, _) =>
        {
            _app.Services.DataChanged -= OnDataChanged;
            _app.Services.StateChanged -= OnStateChanged;
            _app.Theme.Changed -= UpdateThemeButton;
            return false;
        };
    }

    Gtk.Widget BuildHeader()
    {
        var bar = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        bar.AddCssClass("cm-header");
        var logo = Gtk.Label.New("C");
        logo.AddCssClass("cm-logo");
        bar.Append(logo);
        var title = Gtk.Label.New("CAMPUS MANAGER");
        title.AddCssClass("cm-title");
        title.SetMarginStart(6); title.SetMarginEnd(14);
        _titleLabel = title;
        bar.Append(title);

        var tabs = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
        Gtk.ToggleButton? group = null;
        foreach (var (id, label) in Pages)
        {
            var t = Gtk.ToggleButton.NewWithLabel(label);
            t.AddCssClass("cm-tab");
            if (group == null) group = t; else t.SetGroup(group);
            var page = id;
            t.OnToggled += (_, _) => { if (t.GetActive() && !_switching) Navigate(page, null); };
            _tabs[id] = t;
            tabs.Append(t);
        }
        bar.Append(tabs);

        var spacer = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        spacer.SetHexpand(true);
        bar.Append(spacer);

        _search.SetPlaceholderText("Rechercher…");
        _search.AddCssClass("cm-search");
        _search.SetWidthChars(14);
        _search.SetValign(Gtk.Align.Center);
        _search.OnSearchChanged += (_, _) =>
        {
            if (_search.GetText().Length > 0 && _currentId is "home" or "assignments") Navigate("files", null);
            else _current?.Refresh();
        };
        bar.Append(_search);

        Gtk.Button Icon(Gtk.Button b, string tip, Action click)
        {
            b.AddCssClass("flat"); b.AddCssClass("cm-icon-btn");
            b.SetTooltipText(tip);
            b.SetValign(Gtk.Align.Center);
            b.OnClicked += (_, _) => click();
            bar.Append(b);
            return b;
        }
        Icon(_syncButton, "Synchroniser avec EPREL", () => _ = RunSync());
        Icon(_themeButton, "Thème clair / sombre", ToggleTheme);
        Icon(Gtk.Button.NewFromIconName("emblem-system-symbolic"), "Paramètres", () => ShowPage("settings"));

        var controls = Gtk.WindowControls.New(Gtk.PackType.End);
        controls.SetMarginStart(6);
        bar.Append(controls);

        var handle = Gtk.WindowHandle.New();
        handle.SetChild(bar);
        return handle;
    }

    Gtk.Widget BuildTreePanel()
    {
        var panel = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        panel.AddCssClass("cm-panel");
        panel.SetSizeRequest(270, -1);
        var t = Gtk.Label.New("MES MATIÈRES");
        t.AddCssClass("cm-panel-title");
        t.SetXalign(0);
        panel.Append(t);
        _tree.AddCssClass("cm-tree");
        _tree.AddCssClass("navigation-sidebar");
        _tree.SetSelectionMode(Gtk.SelectionMode.Single);
        _tree.OnRowActivated += (_, e) => { if (_treeActions.TryGetValue(e.Row, out var a)) a(); };
        var scroll = Ui.Scroll(_tree);
        panel.Append(scroll);
        // Fichiers glissés depuis Fichiers (Nautilus) sur une matière ou une catégorie : un seul gestionnaire pour la liste.
        var drop = Gtk.DropTarget.New(Gdk.FileList.GetGType(), Gdk.DragAction.Copy);
        drop.OnDrop += (_, e) =>
        {
            if (_tree.GetRowAtY((int)e.Y) is not { } row || !_dropTargets.TryGetValue(row, out var target)) return false;
            if (e.Value.GetBoxed(Gdk.FileList.GetGType()) is not IntPtr ptr || ptr == IntPtr.Zero) return false;
            var paths = Native.FileListPaths(ptr).ToArray();
            if (paths.Length == 0) return false;
            HandleDrop(paths, target.CourseId, target.Category);
            return true;
        };
        _tree.AddController(drop);
        return panel;
    }

    /// <summary>Semestres (dépliables), matières, et sous la matière ouverte ses catégories avec leur couleur.</summary>
    void BuildTree()
    {
        _tree.RemoveAll();
        _treeActions.Clear();
        _dropTargets.Clear();
        Gtk.ListBoxRow? selected = null;
        foreach (var sem in Queries.Tree(_app.Services.Db))
        {
            var key = $"sem:{sem.Name}";
            var open = _open.Contains(key) || sem.Courses.Any(c => c.Id == _currentCourse);
            var head = Row(12, open ? "pan-down-symbolic" : "pan-end-symbolic", sem.Name, null, null);
            head.GetChild()!.AddCssClass("cm-sem");
            _treeActions[head] = () => { if (!_open.Remove(key)) _open.Add(key); BuildTree(); };
            if (!open) continue;
            foreach (var c in sem.Courses)
            {
                var row = Row(24, "folder-symbolic", c.Folder, null, null);
                row.SetTooltipText(c.Name);
                var id = c.Id;
                _treeActions[row] = () => Navigate("course", id);
                _dropTargets[row] = (c.Id, null);
                if (_currentCourse == c.Id && _currentCategory == null) selected = row;
                if (_currentCourse != c.Id) continue;
                foreach (var cat in c.Categories)
                {
                    var cr = Row(46, null, cat.Name, Fmt.CategoryColor(cat.Name), cat.Count.ToString());
                    var name = cat.Name;
                    _treeActions[cr] = () => Navigate("course", id, name);
                    _dropTargets[cr] = (c.Id, cat.Name);
                    if (_currentCategory == cat.Name) selected = cr;
                }
            }
        }
        if (selected != null) _tree.SelectRow(selected); else _tree.UnselectAll();
    }

    Gtk.ListBoxRow Row(int indent, string? icon, string label, string? dotColor, string? count)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        box.SetMarginStart(indent - 6);
        if (icon != null) box.Append(Gtk.Image.NewFromIconName(icon));
        if (dotColor != null)
        {
            var dot = Gtk.Label.New("●");
            dot.AddCssClass(Ui.CategoryFgClass(dotColor));
            box.Append(dot);
        }
        var l = Ui.Label(label);
        l.SetHexpand(true);
        if (dotColor != null) l.AddCssClass("caption");
        box.Append(l);
        if (count != null) box.Append(Ui.Label(count, "caption", "dim-label"));
        var row = Gtk.ListBoxRow.New();
        row.SetChild(box);
        _tree.Append(row);
        return row;
    }

    void OnDataChanged() => GnomeApp.OnUi(() => { BuildTree(); _current?.Refresh(); });
    void OnStateChanged(SyncState s) => GnomeApp.OnUi(() =>
    {
        _syncButton.SetSensitive(!s.Running);
        _syncMsg.SetLabel(s.Running ? s.Message : "");
    });

    void UpdateThemeButton()
    {
        var t = _app.Theme;
        _themeButton.SetIconName(t.Palette.Dark ? "weather-clear-night-symbolic" : "weather-clear-symbolic");
        _themeButton.SetTooltipText(t.UsingEnd4 ? "Thème : couleurs d'end4 (clic : thème de l'appli)" : "Thème clair / sombre");
    }

    /// <summary>Comme sous Windows : bascule clair / sombre. Si l'appli suivait end4, elle reprend son propre thème.</summary>
    void ToggleTheme()
    {
        var s = _app.Services;
        var dark = _app.Theme.Palette.Dark;
        s.SetSetting("followEnd4", "0");
        s.SetSetting("gnomeTheme", dark ? "light" : "dark");
        _app.Theme.Apply();
    }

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

    public void ShowToast(string message) => _toasts.AddToast(Adw.Toast.New(GLib.Markup.EscapeText(message)));

    /// <summary>Page demandée de l'extérieur (ligne de commande, notification, widget).</summary>
    public void ShowPage(string page)
    {
        if (page == "settings") { SettingsDialog.Show(_app, this); return; }
        if (page.StartsWith("course/") && long.TryParse(page[7..], out var cid)) { Navigate("course", cid); return; }
        Navigate(Pages.Any(p => p.Id == page) ? page : "home", null);
    }

    public void Navigate(string page, long? courseId, string? category = null)
    {
        _currentId = page;
        _currentCourse = courseId;
        _currentCategory = category;
        _switching = true;
        foreach (var (id, tab) in _tabs) tab.SetActive(id == page);
        if (page == "course") foreach (var tab in _tabs.Values) tab.SetActive(false);
        _switching = false;

        var key = page == "course" ? "course" : page;
        if (!_pages.TryGetValue(key, out var p))
            _pages[key] = p = PageFactory.Create(_app, this, page, courseId, category);
        else if (p is FilesPage fp && page == "course") fp.ShowCourse(courseId, category);
        else p.Refresh();
        _current = p;
        var course = page == "course" ? Queries.Tree(_app.Services.Db).SelectMany(s => s.Courses).FirstOrDefault(c => c.Id == courseId) : null;
        _pageTitle.SetLabel(page == "course" ? (course?.Folder ?? "Matière") + (category != null ? $" · {category}" : "") : Pages.First(p => p.Id == page).Label);
        if (_current.Root.GetParent() != _content)
        {
            Ui.Clear(_content);
            _content.Append(_current.Root);
        }
        BuildTree();
    }
}
