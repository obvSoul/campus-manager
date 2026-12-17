using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CampusManager.App.Services;
using CampusManager.App.ViewModels;
using CampusManager.Core.Workspaces;
using IconCtl = CampusManager.App.Controls.Icon;

namespace CampusManager.App.Views;

/// <summary>Onglet « Mon travail » : liste des espaces (un dossier par TD/TP/SAÉ), puis contenu d'un espace.</summary>
public sealed class WorkspacePage : UserControl, IReloadable
{
    static AppServices S => App.Services;
    static readonly StringComparison PathCmp = Core.Library.Library.PathComparison;
    static readonly string[] Exts = [".py", ".c", ".h", ".sql", ".html", ".css", ".js", ".md", ".txt"];

    readonly MainWindow _w;
    readonly StackPanel _root = new() { Margin = new Thickness(0, 0, 6, 8), MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Left };
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    FileSystemWatcher? _watcher;
    Workspace? _ws;
    bool _active; // vrai entre Loaded et Unloaded : seul moment où le suivi du dossier tourne
    string _cur = "";

    public long WorkspaceId { get; }

    public WorkspacePage(MainWindow w, long workspaceId)
    {
        _w = w;
        WorkspaceId = workspaceId;
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _root };
        _debounce.Tick += (_, _) => { _debounce.Stop(); if (_active) Rescan(); };
        Unloaded += (_, _) => { _active = false; StopWatching(); _debounce.Stop(); };
        Loaded += (_, _) => { _active = true; if (_ws != null && _watcher == null) StartWatching(); };
        Reload();
    }

    public void Reload()
    {
        if (WorkspaceId == 0) { _ws = null; StopWatching(); RenderList(); return; }
        string rootDir;
        try
        {
            _ws = S.Work.Get(WorkspaceId);
            rootDir = S.Work.Dir(_ws);
            if (_cur.Length == 0 || !Inside(_cur) || !Directory.Exists(_cur)) _cur = rootDir;
        }
        catch (Exception e) { S.Log($"mon travail : {e.Message}"); _ws = null; StopWatching(); Go("mywork"); RenderList(); return; }
        if (_active && (_watcher == null || !string.Equals(_watcher.Path, rootDir, PathCmp))) StartWatching();
        RenderOpen();
    }

    // ---------- Suivi en direct ----------

    bool _scanning, _scanAgain;

    /// <summary>
    /// Après une rafale de changements dans le dossier (VS Code, Explorateur) : passage complet sur le disque
    /// (fichiers déplacés, ajoutés, modifiés) en arrière-plan, puis rechargement sur le thread de l'interface.
    /// </summary>
    void Rescan()
    {
        if (_scanning) { _scanAgain = true; return; }
        _scanning = true;
        Task.Run(S.RescanDisk).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            _scanning = false;
            var again = _scanAgain;
            _scanAgain = false;
            if (t.IsCompletedSuccessfully && t.Result) S.NotifyChanged();
            if (!_active) return;
            if (again) Rescan(); // changements arrivés pendant le passage
            Reload();
        }), TaskScheduler.Default);
    }

    void StartWatching()
    {
        StopWatching();
        if (_ws == null) return;
        var dir = S.Work.Dir(_ws);
        if (!Directory.Exists(dir)) return;
        try
        {
            var fw = new FileSystemWatcher(dir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            FileSystemEventHandler h = (_, _) => Poke();
            fw.Created += h; fw.Deleted += h; fw.Changed += h;
            fw.Renamed += (_, _) => Poke();
            fw.EnableRaisingEvents = true;
            _watcher = fw;
        }
        catch (Exception e) { S.Log($"mon travail : suivi impossible : {e.Message}"); }
    }

    void StopWatching() { _watcher?.Dispose(); _watcher = null; }

    // Évènements sur un thread de fond : on revient sur le thread de l'interface et on regroupe les rafales.
    void Poke() => Dispatcher.BeginInvoke(() => { if (!_active) return; _debounce.Stop(); _debounce.Start(); });

    bool Inside(string path)
    {
        if (_ws == null) return false;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(S.Work.Dir(_ws)));
        var p = Path.GetFullPath(path);
        return p.Equals(root, PathCmp) || p.StartsWith(root + Path.DirectorySeparatorChar, PathCmp);
    }

    // ---------- Aides ----------

    void Toast(string msg) => _w.ShowToast(msg);
    void Guard(Action a) { try { a(); } catch (Exception e) { S.Log($"mon travail : {e}"); Toast(e.Message); } }
    IntPtr Owner() => new System.Windows.Interop.WindowInteropHelper(Window.GetWindow(this)).Handle;
    void Go(string target) => Dispatcher.BeginInvoke(() => _w.Vm.Go(target));
    void CopyPath(string path) { try { Clipboard.SetText(path); Toast("Chemin copié"); } catch (Exception e) { Toast(e.Message); } }
    void Open(string path) { if (Shell.Open(path) is { } err) Toast($"Impossible d'ouvrir : {err}"); }
    void Code(string path) { if (Shell.OpenInVsCode(path) is { } err) Toast($"VS Code : {err}"); }

    static MenuItem Item(ContextMenu m, string label, Action a, bool danger = false)
    {
        var mi = new MenuItem { Header = label };
        if (danger) mi.SetResourceReference(ForegroundProperty, "Bad");
        mi.Click += (_, _) => a();
        m.Items.Add(mi);
        return mi;
    }

    Button Btn(string label, Action a, bool primary = false)
    {
        var b = new Button { Content = label, Style = (Style)FindResource(primary ? "BtnPrimary" : "BtnGhost"), Margin = new Thickness(0, 0, 8, 6) };
        b.Click += (_, _) => a();
        return b;
    }

    Button RowBtn(FrameworkElement content, Action single, Action? dbl = null)
    {
        var b = new Button { Style = (Style)FindResource("Row"), Padding = new Thickness(10, 7, 10, 7), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = content };
        if (dbl == null) b.Click += (_, _) => single();
        else b.PreviewMouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { e.Handled = true; dbl(); } };
        return b;
    }

    static DockPanel Line(string icon, string name, string? sub, string right)
    {
        var d = new DockPanel();
        var ic = new IconCtl { Kind = icon, Size = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        ic.SetResourceReference(IconCtl.ForegroundProperty, icon == "folder" ? "Accent" : "Muted");
        d.Children.Add(ic);
        var r = W.Text(right, "Small"); r.VerticalAlignment = VerticalAlignment.Center; r.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(r, Dock.Right);
        d.Children.Add(r);
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        t.Children.Add(W.Text(name, weight: FontWeights.SemiBold));
        if (sub != null) t.Children.Add(W.Text(sub, "Small"));
        d.Children.Add(t);
        return d;
    }

    static string When(DateTime d) => d.ToString("dd/MM/yyyy HH:mm");

    // ---------- Liste des espaces ----------

    void RenderList()
    {
        _root.Children.Clear();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        bar.Children.Add(Btn("Nouvel espace", NewSpace, primary: true));
        var hint = W.Text("Un dossier par TD, TP ou SAÉ, rangé sous la matière", "Small");
        hint.VerticalAlignment = VerticalAlignment.Center; hint.Margin = new Thickness(4, 0, 0, 6);
        bar.Children.Add(hint);
        _root.Children.Add(bar);

        List<WorkspaceItem> items;
        try { items = S.Work.List(); } catch (Exception e) { _root.Children.Add(W.Text($"Liste indisponible : {e.Message}", "TMuted")); return; }
        if (items.Count == 0) { _root.Children.Add(W.Text("Aucun espace pour l'instant : crée-en un avec « Nouvel espace ».", "TMuted")); return; }
        // Rangé par nom (tri naturel : TD1, TD7… TD10), matières comme espaces.
        var nat = Shared.NaturalComparer.Instance;
        foreach (var g in items.GroupBy(i => (i.W.CourseId, i.Course, i.Semester)).OrderBy(g => g.Key.Semester, nat).ThenBy(g => g.Key.Course, nat))
        {
            var title = W.Text($"{g.Key.Course.ToUpperInvariant()}  ·  {g.Key.Semester}", "SectionTitle");
            _root.Children.Add(title);
            foreach (var it in g.OrderBy(i => i.W.Name, nat))
            {
                var id = it.W.Id;
                var row = RowBtn(Line("folder", it.W.Name, it.SubjectName, When(DateTimeOffset.FromUnixTimeSeconds(it.W.CreatedAt).LocalDateTime)), () => Go($"mywork/{id}"));
                var m = new ContextMenu();
                var dir = S.Work.Dir(it.W);
                Item(m, "Ouvrir", () => Go($"mywork/{id}"));
                if (Shell.VsCodePath() != null) Item(m, "Ouvrir dans VS Code", () => Code(dir));
                Item(m, "Ouvrir dans l'Explorateur", () => Open(dir));
                Item(m, "Copier le chemin", () => CopyPath(dir));
                m.Items.Add(new Separator());
                Item(m, "Supprimer l'espace…", () => DeleteSpace(it.W), danger: true);
                row.ContextMenu = m;
                _root.Children.Add(row);
            }
        }
    }

    void NewSpace()
    {
        var courses = _w.Vm.Tree.SelectMany(s => s.Courses.Select(c => (c.Id.ToString(), $"{s.Name} · {c.Folder}"))).ToList();
        if (courses.Count == 0) { Toast("Aucune matière : synchronise d'abord avec EPREL."); return; }
        var owner = Window.GetWindow(this);
        if (PromptDialog.Choose(owner, "Nouvel espace", "Matière de l'espace", courses, null) is not { } cid) return;
        if (PromptDialog.Ask(owner, "Nouvel espace", "Nom de l'espace (ex. TD09, SAE1.04)", "") is not { } name) return;
        if (string.IsNullOrWhiteSpace(name)) { Toast("Donne un nom à l'espace."); return; }
        Guard(() =>
        {
            var ws = S.Work.Create(long.Parse(cid), name);
            S.NotifyChanged();
            Go($"mywork/{ws.Id}");
        });
    }

    void DeleteSpace(Workspace ws)
    {
        var dir = S.Work.Dir(ws);
        if (!ConfirmDialog.Ask(Window.GetWindow(this), $"Supprimer l'espace « {ws.Name} » ?",
                "Le dossier et tout son contenu iront à la corbeille Windows : tu pourras les restaurer depuis la Corbeille.", "Mettre à la corbeille")) return;
        Guard(() =>
        {
            if (ws.Id == WorkspaceId) StopWatching();
            if (S.Work.DirShared(ws))
                Toast("Son dossier sert aussi à un autre espace : il reste en place.");
            else if (!Shell.TrashFolder(dir, Owner()))
            {
                // Annulé, ou en partie seulement : rien n'est oublié de ce qui est encore sur le disque.
                S.Work.ForgetGone(dir);
                S.NotifyChanged();
                Toast("Le dossier n'a pas été (entièrement) mis à la corbeille.");
                Reload();
                return;
            }
            S.Work.Remove(ws.Id);
            S.NotifyChanged();
            if (ws.Id == WorkspaceId) Go("mywork"); else Reload();
        });
    }

    // ---------- Espace ouvert ----------

    void RenderOpen()
    {
        _root.Children.Clear();
        var ws = _ws!;
        var rootDir = S.Work.Dir(ws);
        WorkspaceItem? item = null;
        try { item = S.Work.List().FirstOrDefault(i => i.W.Id == ws.Id); } catch (Exception e) { S.Log($"mon travail : {e.Message}"); }

        // Retour : dossier parent dans l'espace, sinon la liste des espaces.
        var atRoot = string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(_cur)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir)), PathCmp);
        var back = Btn("←  Retour", () =>
        {
            if (atRoot || Path.GetDirectoryName(_cur) is not { } up || !Inside(up)) Go("mywork");
            else { _cur = up; RenderOpen(); }
        });
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = new Thickness(0, 0, 0, 10);
        _root.Children.Add(back);

        _root.Children.Add(W.Text(ws.Name, size: 20, weight: FontWeights.SemiBold));
        var meta = W.Text(item == null ? "" : $"{item.Course} · {item.Semester}", "TMuted");
        meta.Margin = new Thickness(0, 2, 0, 6);
        _root.Children.Add(meta);
        if (ws.SubjectFileId is { } sid)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            // Sujet mis à la corbeille ou disparu du disque : pas de bouton qui ne mènerait nulle part.
            string? subjectPath = null;
            try { var sf = S.Lib.GetFile(sid); var p = S.Lib.Abs(sf.LocalPath); if (!sf.UserDeleted && !sf.Missing && File.Exists(p)) subjectPath = p; }
            catch (Exception e) { S.Log($"mon travail : {e.Message}"); }
            var sub = W.Text(item?.SubjectName == null ? "Sujet : fichier introuvable"
                : $"Sujet : {item.SubjectName}{(subjectPath == null ? " (introuvable)" : "")}", "TMuted");
            sub.VerticalAlignment = VerticalAlignment.Center; sub.Margin = new Thickness(0, 0, 10, 0);
            sp.Children.Add(sub);
            if (subjectPath != null)
            {
                var b = Btn("Ouvrir le sujet", () => Open(subjectPath));
                b.Margin = new Thickness(0);
                sp.Children.Add(b);
            }
            _root.Children.Add(sp);
        }

        // Fil d'Ariane de l'espace : « Mes espaces › TD09 › sous-dossier »
        var crumbs = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        void Crumb(string text, string? path, bool last)
        {
            var t = W.Text(text, last ? null : "TMuted");
            if (!last) { t.Cursor = Cursors.Hand; t.MouseLeftButtonUp += (_, _) => { if (path == null) Go("mywork"); else { _cur = path; RenderOpen(); } }; }
            crumbs.Children.Add(t);
            if (!last) crumbs.Children.Add(W.Text("  ›  ", "TMuted"));
        }
        var rel = Path.GetRelativePath(rootDir, _cur);
        var segs = rel == "." ? [] : rel.Split(Path.DirectorySeparatorChar);
        Crumb("Mes espaces", null, false);
        var acc = rootDir;
        Crumb(ws.Name, rootDir, segs.Length == 0);
        for (var i = 0; i < segs.Length; i++) { acc = Path.Combine(acc, segs[i]); Crumb(segs[i], acc, i == segs.Length - 1); }
        _root.Children.Add(crumbs);

        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        bar.Children.Add(Btn("+ Fichier", NewFile, primary: true));
        bar.Children.Add(Btn("+ Dossier", NewFolder));
        if (Shell.VsCodePath() != null) bar.Children.Add(Btn("Ouvrir dans VS Code", () => Code(_cur)));
        bar.Children.Add(Btn("Explorateur", () => Open(_cur)));
        bar.Children.Add(Btn("Copier le chemin", () => CopyPath(_cur)));
        _root.Children.Add(bar);

        if (!Directory.Exists(_cur))
        {
            _root.Children.Add(W.Text("Le dossier de cet espace a disparu du disque.", "TMuted"));
            var again = Btn("Recréer le dossier", () => Guard(() => { Directory.CreateDirectory(rootDir); _cur = rootDir; Reload(); }));
            again.HorizontalAlignment = HorizontalAlignment.Left; again.Margin = new Thickness(0, 8, 0, 0);
            _root.Children.Add(again);
            return;
        }
        List<DirectoryInfo> dirs;
        List<FileInfo> files;
        try
        {
            dirs = new DirectoryInfo(_cur).GetDirectories().Where(d => !d.Attributes.HasFlag(FileAttributes.Hidden)).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            files = new DirectoryInfo(_cur).GetFiles().Where(f => !f.Attributes.HasFlag(FileAttributes.Hidden) && !f.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception e)
        {
            S.Log($"mon travail : {e.Message}");
            _root.Children.Add(W.Text($"Contenu illisible : {e.Message}", "TMuted"));
            return;
        }
        if (dirs.Count + files.Count == 0) _root.Children.Add(W.Text("Dossier vide : ajoute un fichier avec « + Fichier », ou ouvre le dossier dans VS Code ou l'Explorateur.", "TMuted"));
        foreach (var d in dirs)
        {
            var path = d.FullName;
            var row = RowBtn(Line("folder", d.Name, null, When(d.LastWriteTime)), () => { }, () => Dispatcher.BeginInvoke(() => { _cur = path; RenderOpen(); }));
            var m = new ContextMenu();
            Item(m, "Ouvrir", () => { _cur = path; RenderOpen(); });
            if (Shell.VsCodePath() != null) Item(m, "Ouvrir dans VS Code", () => Code(path));
            Item(m, "Copier le chemin", () => CopyPath(path));
            Item(m, "Renommer", () => Rename(path));
            m.Items.Add(new Separator());
            Item(m, "Mettre à la corbeille…", () => Trash(path, true), danger: true);
            row.ContextMenu = m;
            _root.Children.Add(row);
        }
        foreach (var f in files)
        {
            var path = f.FullName;
            var row = RowBtn(Line("files", f.Name, null, $"{When(f.LastWriteTime)}  ·  {Fmt.Size(f.Length)}"), () => { }, () => Open(path));
            var m = new ContextMenu();
            Item(m, "Ouvrir", () => Open(path));
            if (Shell.VsCodePath() != null) Item(m, "Ouvrir dans VS Code", () => Code(path));
            Item(m, "Ouvrir avec…", () =>
            {
                var owner = new System.Windows.Interop.WindowInteropHelper(Window.GetWindow(this)).Handle;
                if (Shell.OpenWith(path, owner) is { } err) Toast($"Impossible d'ouvrir : {err}");
            });
            Item(m, "Copier le chemin", () => CopyPath(path));
            Item(m, "Renommer", () => Rename(path));
            m.Items.Add(new Separator());
            Item(m, "Mettre à la corbeille…", () => Trash(path, false), danger: true);
            row.ContextMenu = m;
            _root.Children.Add(row);
        }
    }

    // ---------- Actions ----------

    void NewFile()
    {
        var owner = Window.GetWindow(this);
        var opts = Exts.Select(e => (e, e)).Append(("", "(autre : saisir l'extension dans le nom)")).ToList();
        if (PromptDialog.Choose(owner, "Nouveau fichier", "Type de fichier", opts, ".py") is not { } ext) return;
        if (PromptDialog.Ask(owner, "Nouveau fichier", "Nom du fichier (sans l'extension)", "") is not { } name) return;
        Guard(() =>
        {
            var path = S.Work.NewFile(_cur, name, ext);
            S.NotifyChanged();
            Reload();
        });
    }

    void NewFolder()
    {
        if (PromptDialog.Ask(Window.GetWindow(this), "Nouveau dossier", "Nom du dossier", "") is not { } name) return;
        Guard(() => { S.Work.NewFolder(_cur, name); Reload(); });
    }

    void Rename(string path)
    {
        if (!Inside(path)) return;
        if (PromptDialog.Ask(Window.GetWindow(this), "Renommer", "Nouveau nom", Path.GetFileName(path)) is not { } name) return;
        Guard(() =>
        {
            S.Work.Rename(path, name);
            S.NotifyChanged();
            Reload();
        });
    }

    void Trash(string path, bool folder)
    {
        if (!Inside(path)) return;
        if (!ConfirmDialog.Ask(Window.GetWindow(this), $"Mettre « {Path.GetFileName(path)} » à la corbeille Windows ?",
                "Tu pourras le restaurer depuis la Corbeille.", "Mettre à la corbeille")) return;
        Guard(() =>
        {
            var gone = folder ? Shell.TrashFolder(path, Owner()) : Shell.Trash(path, Owner());
            // Seul ce qui est vraiment parti est oublié : jamais de ligne vivante pour un fichier à la corbeille, ni l'inverse.
            S.Work.ForgetGone(path);
            S.NotifyChanged();
            if (!gone) Toast(folder ? "Le dossier n'a pas été (entièrement) mis à la corbeille." : "Le fichier n'a pas été mis à la corbeille.");
            Reload();
        });
    }
}
