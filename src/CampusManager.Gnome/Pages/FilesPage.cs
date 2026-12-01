using CampusManager.Core.Queries;
using CampusManager.Core.Search;

namespace CampusManager.Gnome.Pages;

/// <summary>
/// Liste de fichiers (Fichiers, TD/TP, Récents, Favoris, une matière, une recherche) avec tri, extraits de recherche,
/// panneau de détails (aperçu PDF), menu clic droit et dépôt de fichiers depuis Fichiers (Nautilus).
/// </summary>
public sealed class FilesPage : IPage
{
    readonly GnomeApp _app;
    readonly MainWindow _w;
    readonly string _kind;
    long? _courseId;
    string? _category;
    readonly Gtk.ListBox _list = Gtk.ListBox.New();
    readonly Gtk.FlowBox _grid = Gtk.FlowBox.New();
    readonly Dictionary<Gtk.FlowBoxChild, FileItem> _tiles = new();
    readonly Dictionary<string, Gtk.ToggleButton> _modeButtons = new();
    string _mode;

    /// <summary>Modes d'affichage, comme sous Windows (réglage <c>settings.uiMode</c>).</summary>
    public static readonly (string Id, string Label, string Icon)[] Modes =
    [
        ("list", "Liste détaillée", "view-list-symbolic"), ("compact", "Vue compacte", "format-justify-fill-symbolic"),
        ("grid", "Grille", "view-grid-symbolic"), ("large", "Grandes icônes", "view-app-grid-symbolic"),
    ];
    readonly Gtk.Stack _stack = Gtk.Stack.New();
    readonly Adw.StatusPage _empty = Adw.StatusPage.New();
    readonly Gtk.Label _count = Ui.Label("", "dim-label", "caption");
    readonly Gtk.Button _dir = Gtk.Button.New();
    readonly Gtk.DropDown _sortBox = Gtk.DropDown.NewFromStrings(FileSort.Keys.Select(k => k.Label).ToArray());
    readonly Adw.OverlaySplitView _split = Adw.OverlaySplitView.New();
    readonly DetailsPane _details;
    readonly Dictionary<Gtk.ListBoxRow, FileItem> _rows = new();
    string _sortKey;
    bool _asc;
    List<FileItem> _files = [];
    FileItem? _selected;

    AppServices S => _app.Services;
    public Gtk.Widget Root => _split;

    public FilesPage(GnomeApp app, MainWindow w, string kind, long? courseId, string? category = null)
    {
        _app = app; _w = w; _kind = kind; _courseId = courseId; _category = category;
        _mode = Modes.Any(m => m.Id == S.Setting("uiMode")) ? S.Setting("uiMode")! : "list";
        (_sortKey, _asc) = FileSort.Parse(S.Setting("uiSort"));
        _details = new DetailsPane(app, w);

        // ----- Barre de tri -----
        var bar = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        bar.SetMarginStart(18); bar.SetMarginEnd(18); bar.SetMarginTop(4); bar.SetMarginBottom(8);
        _count.SetHexpand(true);
        bar.Append(_count);
        bar.Append(Ui.Label("Trier par", "dim-label", "caption"));
        _sortBox.SetSelected((uint)Array.FindIndex(FileSort.Keys, k => k.Key == _sortKey));
        _sortBox.OnNotify += (_, e) =>
        {
            if (e.Pspec.GetName() != "selected") return;
            var key = FileSort.Keys[(int)_sortBox.GetSelected()].Key;
            if (key != _sortKey) SetSort(key, FileSort.DefaultAsc(key));
        };
        bar.Append(_sortBox);
        _dir.AddCssClass("flat");
        _dir.OnClicked += (_, _) => SetSort(_sortKey, !_asc);
        bar.Append(_dir);
        var seg = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
        seg.AddCssClass("cm-seg");
        Gtk.ToggleButton? group = null;
        foreach (var (id, label, icon) in Modes)
        {
            var b = Gtk.ToggleButton.New();
            b.SetIconName(icon);
            b.SetTooltipText(label);
            if (group == null) group = b; else b.SetGroup(group);
            b.SetActive(id == _mode);
            var mode = id;
            b.OnToggled += (_, _) => { if (b.GetActive() && mode != _mode) { _mode = mode; S.SetSetting("uiMode", mode); Refresh(); } };
            _modeButtons[id] = b;
            seg.Append(b);
        }
        seg.SetMarginStart(6);
        bar.Append(seg);

        // ----- Liste -----
        _list.AddCssClass("boxed-list");
        _list.SetSelectionMode(Gtk.SelectionMode.Single);
        _list.SetActivateOnSingleClick(false); // double-clic (ou Entrée) : ouvrir
        _list.SetValign(Gtk.Align.Start);
        _list.OnRowSelected += (_, e) => Select(e.Row != null && _rows.TryGetValue(e.Row, out var f) ? f : null);
        _list.OnRowActivated += (_, e) => { if (_rows.TryGetValue(e.Row, out var f)) Open(f); };
        _list.AddController(KeyController());
        // Clic droit : un seul gestionnaire pour toute la liste (pas un par ligne, qui garderait chaque ligne en mémoire).
        var listRight = Gtk.GestureClick.New();
        listRight.SetButton(3);
        listRight.OnPressed += (_, e) =>
        {
            if (_list.GetRowAtY((int)e.Y) is not { } row) return;
            _list.SelectRow(row);
            ShowMenu(_list, e.X, e.Y);
        };
        _list.AddController(listRight);
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(1400);
        clamp.SetChild(_list);
        clamp.SetMarginStart(18); clamp.SetMarginEnd(18); clamp.SetMarginBottom(24);

        // Grille et grandes icônes.
        _grid.SetSelectionMode(Gtk.SelectionMode.Single);
        _grid.SetActivateOnSingleClick(false);
        _grid.SetHomogeneous(true);
        _grid.SetValign(Gtk.Align.Start);
        _grid.SetColumnSpacing(10); _grid.SetRowSpacing(10);
        _grid.SetMaxChildrenPerLine(12);
        _grid.OnSelectedChildrenChanged += (_, _) =>
        {
            var c = _tiles.Keys.FirstOrDefault(t => t.IsSelected());
            Select(c != null ? _tiles[c] : null);
        };
        _grid.OnChildActivated += (_, e) => { if (_tiles.TryGetValue(e.Child, out var f)) Open(f); };
        _grid.SetMarginStart(18); _grid.SetMarginEnd(18); _grid.SetMarginBottom(24);
        _grid.AddController(KeyController());
        var gridRight = Gtk.GestureClick.New();
        gridRight.SetButton(3);
        gridRight.OnPressed += (_, e) =>
        {
            if (_grid.GetChildAtPos((int)e.X, (int)e.Y) is not { } child) return;
            _grid.SelectChild(child);
            ShowMenu(_grid, e.X, e.Y);
        };
        _grid.AddController(gridRight);

        _empty.SetIconName("folder-documents-symbolic");
        _stack.AddNamed(Ui.Scroll(clamp), "list");
        _stack.AddNamed(Ui.Scroll(_grid), "grid");
        _stack.AddNamed(_empty, "empty");
        _stack.SetVexpand(true);

        var content = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        content.Append(bar);
        content.Append(_stack);

        _split.SetContent(content);
        _split.SetSidebar(_details.Root);
        _split.SetSidebarPosition(Gtk.PackType.End);
        _split.SetMinSidebarWidth(300);
        _split.SetMaxSidebarWidth(360);
        _split.SetShowSidebar(false);

        InstallActions();
        if (_kind == "course") InstallDrop();
        Refresh();
    }

    Gtk.EventControllerKey KeyController()
    {
        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += (_, e) =>
        {
            if (_selected is not { } f) return false;
            if (e.Keyval == Gdk.Constants.KEY_F2) { Rename(f); return true; }
            if (e.Keyval == Gdk.Constants.KEY_Delete) { Trash(f); return true; }
            return false;
        };
        return keys;
    }

    void Select(FileItem? f)
    {
        _selected = f;
        if (f != null) { _details.Show(f.Id); _split.SetShowSidebar(true); }
        else _split.SetShowSidebar(false);
    }

    FileQuery Query()
    {
        var search = _w.Search.Trim();
        if (search.Length > 0) return new FileQuery { Search = search };
        return _kind switch
        {
            "recent" => new FileQuery { Recent = true, Limit = 60 },
            "favorites" => new FileQuery { Favorites = true },
            "tdtp" => new FileQuery { Categories = ["TD", "TP", "Exercices", "Corrections"] },
            "course" => new FileQuery { CourseId = _courseId, Category = _category },
            _ => new FileQuery(),
        };
    }

    public void Refresh()
    {
        var q = Query();
        _files = Queries.ListFiles(S.Db, q);
        var snippets = q.Search is { } s ? ContentIndex.Snippets(S.Db, _files.Select(f => f.Id), s) : [];
        var showCourse = _kind != "course" || q.Search != null;
        var keep = _selected?.Id;

        _list.RemoveAll();
        _grid.RemoveAll();
        foreach (var r in _rows.Keys) r.Dispose();
        foreach (var t in _tiles.Keys) t.Dispose();
        _rows.Clear();
        _tiles.Clear();
        GnomeApp.ScheduleTrim();
        var tiles = _mode is "grid" or "large";
        foreach (var f in FileSort.Apply(_files, _sortKey, _asc, Modified))
        {
            if (tiles)
            {
                var tile = Tile(f, _mode == "large");
                _tiles[tile] = f;
                _grid.Append(tile);
                if (f.Id == keep) _grid.SelectChild(tile);
                continue;
            }
            var row = _mode == "compact" ? CompactRow(f, showCourse) : Row(f, showCourse, snippets.GetValueOrDefault(f.Id));
            _rows[row] = f;
            _list.Append(row);
            if (f.Id == keep) _list.SelectRow(row);
        }
        _count.SetLabel(_files.Count switch { 0 => "", 1 => "1 fichier", var n => $"{n} fichiers" });
        _dir.SetLabel((_asc ? "▴ " : "▾ ") + FileSort.DirectionLabel(_sortKey, _asc));
        _empty.SetTitle(q.Search != null ? "Aucun résultat" : _kind == "favorites" ? "Aucun favori" : "Aucun fichier ici");
        _empty.SetDescription(q.Search != null ? "Essaie un autre mot : la recherche lit aussi le texte des PDF, Word et PowerPoint."
            : _kind == "favorites" ? "Clic droit sur un fichier > Ajouter aux favoris."
            : _courseId != null ? "Glisse des fichiers ici depuis Fichiers pour les ajouter à cette matière." : "");
        _stack.SetVisibleChildName(_files.Count == 0 ? "empty" : tiles ? "grid" : "list");
        if (keep != null && _files.All(f => f.Id != keep)) _split.SetShowSidebar(false);
    }

    DateTime Modified(FileItem f)
    {
        try { return File.GetLastWriteTimeUtc(S.Lib.Abs(f.Path)); } catch { return DateTime.MinValue; }
    }

    void SetSort(string key, bool asc)
    {
        _sortKey = key; _asc = asc;
        S.SetSetting("uiSort", FileSort.Format(key, asc));
        Refresh();
    }

    Gtk.ListBoxRow Row(FileItem f, bool showCourse, string? snippet)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        box.SetMarginTop(8); box.SetMarginBottom(8); box.SetMarginStart(12); box.SetMarginEnd(12);
        box.Append(Ui.KindBadge(f.Ext));
        var mid = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        mid.SetHexpand(true);
        mid.SetValign(Gtk.Align.Center);
        var name = Ui.Label(f.Name);
        if (f.Missing) { name.AddCssClass("dim-label"); name.SetTooltipText("Fichier introuvable sur le disque"); }
        mid.Append(name);
        if (showCourse) mid.Append(Ui.Label(f.Course.Length > 0 ? f.Course : "Personnel", "caption", "dim-label"));
        if (snippet != null)
        {
            var sn = Ui.Label(snippet, "cm-snippet", "dim-label");
            sn.SetEllipsize(Pango.EllipsizeMode.End);
            mid.Append(sn);
        }
        box.Append(mid);
        if (f.Favorite) box.Append(Gtk.Image.NewFromIconName("starred-symbolic"));
        if (f.RemoteDeleted) { var gone = Gtk.Image.NewFromIconName("cloud-disabled-symbolic"); gone.SetTooltipText("Retiré d'EPREL : ta copie est gardée"); box.Append(gone); }
        box.Append(Ui.CategoryTag(f.Category));
        var date = Ui.Label(Fmt.Date(f.AddedAt), "caption", "dim-label");
        date.SetSizeRequest(90, -1);
        date.SetXalign(1);
        box.Append(date);
        var size = Ui.Label(Fmt.Size(f.Size), "caption", "dim-label");
        size.SetSizeRequest(64, -1);
        size.SetXalign(1);
        box.Append(size);

        var row = Gtk.ListBoxRow.New();
        row.SetChild(box);
        return row;
    }

    /// <summary>Vue compacte : une ligne par fichier.</summary>
    Gtk.ListBoxRow CompactRow(FileItem f, bool showCourse)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        box.SetMarginTop(3); box.SetMarginBottom(3); box.SetMarginStart(12); box.SetMarginEnd(12);
        var name = Ui.Label(f.Name);
        name.SetHexpand(true);
        box.Append(name);
        if (showCourse) { var c = Ui.Label(f.Course, "caption", "dim-label"); c.SetMaxWidthChars(28); box.Append(c); }
        box.Append(Ui.CategoryTag(f.Category));
        var size = Ui.Label(Fmt.Size(f.Size), "caption", "dim-label");
        size.SetSizeRequest(60, -1);
        size.SetXalign(1);
        box.Append(size);
        var row = Gtk.ListBoxRow.New();
        row.SetChild(box);
        return row;
    }

    /// <summary>Tuile de la grille (ou des grandes icônes).</summary>
    Gtk.FlowBoxChild Tile(FileItem f, bool large)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        box.AddCssClass("cm-tile");
        box.SetSizeRequest(large ? 190 : 140, large ? 210 : 150);
        var badge = (Gtk.Label)Ui.KindBadge(f.Ext);
        badge.AddCssClass(large ? "cm-huge-kind" : "cm-big-kind");
        badge.SetHalign(Gtk.Align.Center);
        box.Append(badge);
        var name = Gtk.Label.New(f.Name);
        name.SetWrap(true);
        name.SetWrapMode(Pango.WrapMode.WordChar);
        name.SetLines(2);
        name.SetEllipsize(Pango.EllipsizeMode.End);
        name.SetJustify(Gtk.Justification.Center);
        name.SetTooltipText(f.Name);
        box.Append(name);
        var tag = Ui.CategoryTag(f.Category);
        tag.SetHalign(Gtk.Align.Center);
        box.Append(tag);
        var child = Gtk.FlowBoxChild.New();
        child.SetChild(box);
        return child;
    }

    // ---------- Actions sur le fichier sélectionné ----------

    void InstallActions()
    {
        var group = Gio.SimpleActionGroup.New();
        void Add(string name, Action<FileItem> run)
        {
            var a = Gio.SimpleAction.New(name, null);
            a.OnActivate += (_, _) => { if (_selected is { } f) run(f); };
            group.AddAction(a);
        }
        Add("open", Open);
        Add("reveal", f => Ui.ShowInFolder(S.Lib.Abs(f.Path), _w));
        Add("rename", Rename);
        Add("category", ChangeCategory);
        Add("course", ChangeCourse);
        Add("copy-path", f => { _w.GetClipboard().SetText(S.Lib.Abs(f.Path)); _w.ShowToast("Chemin copié"); });
        Add("favorite", f => Act(() => S.Lib.SetFavorite(f.Id, !f.Favorite), f.Favorite ? "Retiré des favoris" : "Ajouté aux favoris"));
        Add("trash", Trash);
        _split.InsertActionGroup("file", group);
    }

    void ShowMenu(Gtk.Widget row, double x, double y)
    {
        if (_selected is not { } f) return;
        var menu = Gio.Menu.New();
        var main = Gio.Menu.New();
        main.Append("Ouvrir", "file.open");
        main.Append("Ouvrir le dossier", "file.reveal");
        menu.AppendSection(null, main);
        var edit = Gio.Menu.New();
        edit.Append("Renommer…", "file.rename");
        edit.Append("Changer de catégorie…", "file.category");
        edit.Append("Changer de matière…", "file.course");
        edit.Append("Copier le chemin", "file.copy-path");
        edit.Append(f.Favorite ? "Retirer des favoris" : "Ajouter aux favoris", "file.favorite");
        menu.AppendSection(null, edit);
        var danger = Gio.Menu.New();
        danger.Append("Mettre à la corbeille…", "file.trash");
        menu.AppendSection(null, danger);
        var pop = Gtk.PopoverMenu.NewFromModel(menu);
        pop.SetParent(row);
        pop.SetHasArrow(false);
        pop.SetPointingTo(new Gdk.Rectangle { X = (int)x, Y = (int)y, Width = 1, Height = 1 });
        pop.OnClosed += (_, _) => GnomeApp.OnUi(pop.Unparent);
        pop.Popup();
    }

    void Open(FileItem f)
    {
        var abs = S.Lib.Abs(f.Path);
        if (!File.Exists(abs)) { _w.ShowToast("Fichier introuvable sur le disque"); return; }
        Ui.Open(abs, _w);
    }

    void Act(Action fn, string ok)
    {
        try { fn(); _w.ShowToast(ok); S.NotifyChanged(); }
        catch (Exception ex) { _w.ShowToast($"Erreur : {ex.Message}"); }
    }

    void Rename(FileItem f)
    {
        var entry = Gtk.Entry.New();
        entry.SetText(f.Name);
        entry.SetActivatesDefault(true);
        Dialogs.Ask(_w, "Renommer", "Le fichier est renommé sur le disque.", entry, "Renommer", false,
            () => Act(() => S.Lib.RenameFile(f.Id, entry.GetText()), "Fichier renommé"));
    }

    void ChangeCategory(FileItem f)
    {
        var names = Fmt.Categories.ToList();
        if (!names.Contains(f.Category)) names.Add(f.Category);
        var dd = Gtk.DropDown.NewFromStrings(names.ToArray());
        dd.SetSelected((uint)names.IndexOf(f.Category));
        Dialogs.Ask(_w, "Changer de catégorie", "Le fichier est déplacé dans ce dossier ; ce choix est retenu pour les prochaines synchronisations.",
            dd, "Déplacer", false, () =>
            {
                var v = names[(int)dd.GetSelected()];
                if (v != f.Category) Act(() => S.Lib.MoveFile(f.Id, category: v), $"Déplacé dans {v}");
            });
    }

    void ChangeCourse(FileItem f)
    {
        var courses = Queries.Tree(S.Db).SelectMany(s => s.Courses.Select(c => (c.Id, Label: $"{s.Name} · {c.Folder}"))).ToList();
        if (courses.Count == 0) return;
        var dd = Gtk.DropDown.NewFromStrings(courses.Select(c => c.Label).ToArray());
        var cur = courses.FindIndex(c => c.Id == f.CourseId);
        if (cur >= 0) dd.SetSelected((uint)cur);
        Dialogs.Ask(_w, "Changer de matière", "Matière de destination", dd, "Déplacer", false, () =>
        {
            var target = courses[(int)dd.GetSelected()].Id;
            if (target != f.CourseId) Act(() => S.Lib.MoveFile(f.Id, courseId: target), "Fichier déplacé");
        });
    }

    void Trash(FileItem f)
    {
        Dialogs.Ask(_w, $"Mettre « {f.Name} » à la corbeille ?",
            "Tu pourras le restaurer depuis la Corbeille. La synchronisation ne le retéléchargera pas.", null, "Mettre à la corbeille", true, () =>
            Act(() =>
            {
                var abs = S.Lib.Abs(f.Path);
                if (File.Exists(abs)) Gio.FileHelper.NewForPath(abs).Trash(null);
                S.Lib.MarkDeleted(f.Id);
                _selected = null;
            }, "Fichier mis à la corbeille"));
    }

    /// <summary>Fichiers glissés depuis Fichiers (Nautilus) sur une matière : copiés (ou déplacés s'ils sont déjà dans la bibliothèque).</summary>
    /// <summary>Page « matière » réutilisée : affiche une autre matière ou catégorie.</summary>
    public void ShowCourse(long? courseId, string? category)
    {
        _courseId = courseId;
        _category = category;
        _selected = null;
        _split.SetShowSidebar(false);
        Refresh();
    }

    void InstallDrop()
    {
        var drop = Gtk.DropTarget.New(Gdk.FileList.GetGType(), Gdk.DragAction.Copy);
        drop.OnDrop += (_, e) =>
        {
            if (e.Value.GetBoxed(Gdk.FileList.GetGType()) is not IntPtr ptr || ptr == IntPtr.Zero) return false;
            var paths = Native.FileListPaths(ptr).ToArray();
            if (paths.Length == 0) return false;
            if (_courseId is not { } courseId) return false;
            _w.HandleDrop(paths, courseId, _category);
            return true;
        };
        _split.AddController(drop);
    }
}
