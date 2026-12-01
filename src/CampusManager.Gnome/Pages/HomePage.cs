using CampusManager.Core.Queries;

namespace CampusManager.Gnome.Pages;

/// <summary>Accueil : prochains devoirs, compteurs, dernières publications, progression, synchro, fichiers à classer.</summary>
public sealed class HomePage : IPage
{
    readonly GnomeApp _app;
    readonly MainWindow _w;
    readonly Gtk.Box _left = Gtk.Box.New(Gtk.Orientation.Vertical, 14);
    readonly Gtk.Box _right = Gtk.Box.New(Gtk.Orientation.Vertical, 14);
    readonly Gtk.Box _columns = Gtk.Box.New(Gtk.Orientation.Horizontal, 14);

    readonly Tracker _tracked = new();

    public Gtk.Widget Root { get; }

    public HomePage(GnomeApp app, MainWindow w)
    {
        _app = app;
        _w = w;
        _left.SetHexpand(true);
        _right.SetSizeRequest(300, -1);
        _columns.Append(_left);
        _columns.Append(_right);
        _columns.SetMarginTop(6); _columns.SetMarginBottom(24); _columns.SetMarginStart(18); _columns.SetMarginEnd(18);
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(1200);
        clamp.SetChild(_columns);

        // Fenêtre étroite : une seule colonne.
        var bin = Adw.BreakpointBin.New();
        bin.SetSizeRequest(320, 300);
        bin.SetChild(Ui.Scroll(clamp));
        var bp = Adw.Breakpoint.New(Adw.BreakpointCondition.Parse("max-width: 760sp"));
        bp.AddSetter(_columns, "orientation", new GObject.Value((int)Gtk.Orientation.Vertical));
        bp.OnApply += (_, _) => _right.SetSizeRequest(-1, -1);
        bp.OnUnapply += (_, _) => _right.SetSizeRequest(300, -1);
        bin.AddBreakpoint(bp);
        Root = bin;
        Refresh();
    }

    public void Refresh()
    {
        Ui.Clear(_left);
        Ui.Clear(_right);
        _tracked.DisposeAll();
        var d = Queries.Dashboard(_app.Services.Db, Fmt.Now());
        var c = d.Counts;

        // ----- Prochains devoirs -----
        var (upcoming, ub) = Ui.Card("Prochains devoirs");
        var list = _tracked.Add(Gtk.ListBox.New());
        list.AddCssClass("boxed-list");
        list.SetSelectionMode(Gtk.SelectionMode.None);
        list.OnRowActivated += (_, _) => _w.ShowPage("assignments");
        if (d.Upcoming.Count == 0) ub.Append(Ui.Label("Aucun devoir en attente.", "dim-label"));
        foreach (var a in d.Upcoming)
        {
            var u = Fmt.Urgency(a);
            var row = Adw.ActionRow.New();
            row.SetTitle(GLib.Markup.EscapeText(a.Name));
            row.SetSubtitle(GLib.Markup.EscapeText(a.Course));
            row.SetActivatable(true);
            var dot = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
            dot.AddCssClass("cm-dot"); dot.AddCssClass(Ui.UrgencyClass(u));
            dot.SetValign(Gtk.Align.Center);
            row.AddPrefix(dot);
            var when = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
            when.SetValign(Gtk.Align.Center);
            var left = Ui.Label(Fmt.TimeLeft(a.DueAt), "caption");
            left.SetXalign(1);
            if (u is "late" or "24h") left.AddCssClass("error"); else if (u == "48h") left.AddCssClass("warning"); else left.AddCssClass("dim-label");
            when.Append(left);
            var due = Ui.Label($"{(a.DueAt != null ? Fmt.Date(a.DueAt, true) : "")} · {Fmt.StatusLabel(a.Status)}", "caption", "dim-label");
            due.SetXalign(1);
            when.Append(due);
            row.AddSuffix(when);
            if (Fmt.UrgencyLabel(u) is { Length: > 0 } lbl)
            {
                var pill = Gtk.Label.New(lbl);
                pill.AddCssClass("cm-pill"); pill.AddCssClass(Ui.UrgencyClass(u));
                pill.SetValign(Gtk.Align.Center);
                row.AddSuffix(pill);
            }
            list.Append(row);
        }
        if (d.Upcoming.Count > 0) ub.Append(list);
        _left.Append(upcoming);

        // ----- Dernières publications -----
        var (recent, rb) = Ui.Card("Dernières publications");
        var flow = Gtk.FlowBox.New();
        flow.SetSelectionMode(Gtk.SelectionMode.None);
        flow.SetMaxChildrenPerLine(2);
        flow.SetMinChildrenPerLine(1);
        flow.SetColumnSpacing(6);
        flow.SetRowSpacing(2);
        flow.SetHomogeneous(true);
        foreach (var f in d.RecentFiles)
        {
            var b = _tracked.Add(Gtk.Button.New());
            b.AddCssClass("flat");
            var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
            box.Append(Ui.KindBadge(f.Ext));
            var t = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
            t.Append(Ui.Label(f.Name));
            var sub = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            sub.Append(Ui.CategoryTag(f.Category));
            sub.Append(Ui.Label(f.Course, "caption", "dim-label"));
            t.Append(sub);
            box.Append(t);
            b.SetChild(box);
            b.SetTooltipText($"{f.Name}\nDouble-clic : ouvrir");
            var file = f;
            b.OnClicked += (_, _) => { if (file.CourseId is { } cid) _w.Navigate("course", cid); };
            var dbl = _tracked.Add(Gtk.GestureClick.New());
            dbl.OnPressed += (_, e) => { if (e.NPress == 2) Ui.Open(_app.Services.Lib.Abs(file.Path), _w); };
            b.AddController(dbl);
            flow.Append(b);
        }
        rb.Append(flow);
        _left.Append(recent);

        // ----- Synchronisation + à classer -----
        var bottom = Gtk.Box.New(Gtk.Orientation.Horizontal, 14);
        bottom.SetHomogeneous(true);
        var (sync, sb) = Ui.Card("Synchronisation EPREL");
        sb.Append(Ui.Label(d.LastSync is { } ls ? $"Dernière : {Fmt.Date(ls.At, true)} {(ls.Ok ? "· réussie" : "· avec erreurs")}" : "Jamais synchronisé."));
        sb.Append(Ui.Label($"{c.Files} fichiers locaux · {c.Courses} matières" + (c.Unsorted > 0 ? $" · {c.Unsorted} à classer" : ""), "caption", "dim-label"));
        var st = _app.Services.State;
        if (st.Message.Length > 0) { var m = Ui.Label(st.Message, "caption"); m.SetWrap(true); m.SetEllipsize(Pango.EllipsizeMode.None); sb.Append(m); }
        var now = _tracked.Add(Gtk.Button.NewWithLabel(st.Running ? "Synchronisation…" : "Synchroniser maintenant"));
        now.AddCssClass("suggested-action");
        now.AddCssClass("pill");
        now.SetHalign(Gtk.Align.Start);
        now.SetMarginTop(10);
        now.SetSensitive(!st.Running);
        now.OnClicked += async (_, _) => await _w.RunSync();
        sb.Append(now);
        bottom.Append(sync);
        if (c.Unsorted > 0)
        {
            var (uns, unb) = Ui.Card("À classer");
            unb.Append(Ui.Label($"{c.Unsorted} fichiers dont la catégorie est incertaine."));
            var hint = Ui.Label("Clic droit sur un fichier > « Changer de catégorie ». Ton choix est retenu.", "caption", "dim-label");
            hint.SetWrap(true); hint.SetEllipsize(Pango.EllipsizeMode.None);
            unb.Append(hint);
            bottom.Append(uns);
        }
        _left.Append(bottom);

        // ----- Travail -----
        var (work, wb) = Ui.Card("Travail");
        var grid = Gtk.Grid.New();
        grid.SetColumnSpacing(8); grid.SetRowSpacing(8); grid.SetColumnHomogeneous(true);
        void Stat(int col, int row, string value, string label, bool bad = false)
        {
            var box = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
            box.AddCssClass("card");
            box.AddCssClass("cm-card");
            var v = Ui.Label(value, "cm-big");
            if (bad) v.AddCssClass("error");
            box.Append(v);
            box.Append(Ui.Label(label, "caption", "dim-label"));
            grid.Attach(box, col, row, 1, 1);
        }
        Stat(0, 0, c.AssignmentsOpen.ToString(), "devoirs non terminés");
        Stat(1, 0, c.AssignmentsLate.ToString(), "en retard", c.AssignmentsLate > 0);
        Stat(0, 1, c.Td.ToString(), "fichiers de TD");
        Stat(1, 1, c.Tp.ToString(), "fichiers de TP");
        wb.Append(grid);
        _right.Append(work);

        // ----- Progression -----
        var (prog, pb) = Ui.Card("Progression des devoirs");
        var total = c.AssignmentsDone + c.AssignmentsOpen;
        var head = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
        head.Append(Ui.Label(c.AssignmentsDone.ToString(), "cm-big"));
        var tot = Ui.Label($"/ {total} terminés", "dim-label");
        tot.SetValign(Gtk.Align.End); tot.SetMarginBottom(6);
        head.Append(tot);
        pb.Append(head);
        var big = Gtk.LevelBar.NewForInterval(0, 1);
        big.SetValue(total > 0 ? (double)c.AssignmentsDone / total : 0);
        big.SetMarginBottom(10);
        pb.Append(big);
        foreach (var pc in d.PerCourse)
        {
            var r = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
            var n = Ui.Label(pc.Course, "caption");
            n.SetHexpand(true); n.SetTooltipText(pc.Course);
            r.Append(n);
            var bar = Gtk.LevelBar.NewForInterval(0, 1);
            bar.SetValue((double)pc.Done / pc.Total);
            bar.SetSizeRequest(70, -1); bar.SetValign(Gtk.Align.Center);
            r.Append(bar);
            var cnt = Ui.Label($"{pc.Done}/{pc.Total}", "caption", "dim-label");
            cnt.SetSizeRequest(34, -1);
            r.Append(cnt);
            r.SetMarginBottom(6);
            pb.Append(r);
        }
        _right.Append(prog);
    }
}
