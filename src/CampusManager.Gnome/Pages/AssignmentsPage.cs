using CampusManager.Core.Queries;

namespace CampusManager.Gnome.Pages;

/// <summary>Devoirs EPREL avec statut PERSONNEL (stocké localement, jamais envoyé à EPREL).</summary>
public sealed class AssignmentsPage : IPage
{
    static readonly string[] Statuses = ["todo", "doing", "done"];

    readonly GnomeApp _app;
    readonly Gtk.Box _box = Gtk.Box.New(Gtk.Orientation.Vertical, 18);
    readonly Gtk.DropDown _course = Gtk.DropDown.NewFromStrings(["Toutes les matières"]);
    List<string> _courses = [];
    List<AssignmentItem> _list = [];
    bool _showOld;
    bool _loading;
    readonly Tracker _tracked = new();

    public Gtk.Widget Root { get; }

    public AssignmentsPage(GnomeApp app)
    {
        _app = app;
        _course.OnNotify += (_, e) => { if (!_loading && e.Pspec.GetName() == "selected") Render(); };
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(1000);
        clamp.SetChild(_box);
        _box.SetMarginTop(6); _box.SetMarginBottom(24); _box.SetMarginStart(18); _box.SetMarginEnd(18);
        Root = Ui.Scroll(clamp);
        Refresh();
    }

    public void Refresh()
    {
        _list = Queries.ListAssignments(_app.Services.Db, Fmt.Now());
        var selected = _course.GetSelected() is var i && i > 0 && i <= _courses.Count ? _courses[(int)i - 1] : null;
        _courses = _list.Select(a => a.Course).Distinct().Order(StringComparer.CurrentCulture).ToList();
        _loading = true;
        _course.SetModel(Gtk.StringList.New(["Toutes les matières", .. _courses]));
        _course.SetSelected(selected != null && _courses.IndexOf(selected) is var idx and >= 0 ? (uint)(idx + 1) : 0);
        _loading = false;
        Render();
    }

    void Set(long id, string status)
    {
        Queries.SetAssignment(_app.Services.Db, id, status: status);
        _app.Services.NotifyChanged();
    }

    void Render()
    {
        if (_course.GetParent() is Gtk.Box p0) p0.Remove(_course);
        Ui.Clear(_box);
        _tracked.DisposeAll();
        var sel = _course.GetSelected();
        var course = sel > 0 && sel <= _courses.Count ? _courses[(int)sel - 1] : null;
        var shown = _list.Where(a => course == null || a.Course == course).ToList();
        var todo = shown.Where(a => !a.Old && a.Status != "done").ToList();
        var done = shown.Where(a => !a.Old && a.Status == "done").ToList();
        var old = shown.Where(a => a.Old).ToList();

        var tools = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        if (_course.GetParent() is Gtk.Box p) p.Remove(_course);
        tools.Append(_course);
        var hint = Ui.Label("Trié par date limite · « En retard » est calculé depuis la vraie date EPREL", "caption", "dim-label");
        hint.SetWrap(true);
        tools.Append(hint);
        _box.Append(tools);

        _box.Append(Group($"À faire ({todo.Count})", todo, todo.Count == 0 ? "Rien à faire." : null));
        if (done.Count > 0) _box.Append(Group($"Terminés ({done.Count})", done, null));
        if (old.Count > 0)
        {
            var g = Group($"Anciens devoirs ({old.Count})", _showOld ? old : [], null);
            var toggle = _tracked.Add(Gtk.Button.NewWithLabel(_showOld ? "Masquer" : "Afficher"));
            toggle.AddCssClass("flat");
            toggle.OnClicked += (_, _) => { _showOld = !_showOld; Render(); };
            g.SetHeaderSuffix(toggle);
            g.SetDescription("Échéance d'une année universitaire précédente");
            _box.Append(g);
        }
    }

    Adw.PreferencesGroup Group(string title, List<AssignmentItem> items, string? empty)
    {
        var g = Adw.PreferencesGroup.New();
        g.SetTitle(title);
        if (empty != null)
        {
            var r = Adw.ActionRow.New();
            r.SetTitle(empty);
            r.AddCssClass("dim-label");
            g.Add(r);
        }
        foreach (var a in items) g.Add(Row(a));
        return g;
    }

    Gtk.Widget Row(AssignmentItem a)
    {
        var u = Fmt.Urgency(a);
        var isDone = a.Status == "done";
        var row = Adw.ExpanderRow.New();
        row.SetTitle(GLib.Markup.EscapeText(a.Name));
        row.SetSubtitle(GLib.Markup.EscapeText(a.Course));
        if (isDone) row.SetOpacity(0.6);

        var check = _tracked.Add(Gtk.CheckButton.New());
        check.SetActive(isDone);
        check.SetTooltipText("Marquer comme terminé");
        check.SetValign(Gtk.Align.Center);
        check.OnToggled += (_, _) => Set(a.Id, check.GetActive() ? "done" : "todo");
        row.AddPrefix(check);

        if (a.Submitted)
        {
            var sub = Gtk.Label.New("Rendu sur EPREL");
            sub.AddCssClass("cm-tag"); sub.AddCssClass("success");
            sub.SetValign(Gtk.Align.Center);
            sub.SetTooltipText("Information récupérée depuis EPREL");
            row.AddSuffix(sub);
        }
        if (Fmt.UrgencyLabel(u) is { Length: > 0 } lbl)
        {
            var pill = Gtk.Label.New(lbl);
            pill.AddCssClass("cm-pill"); pill.AddCssClass(Ui.UrgencyClass(u));
            pill.SetValign(Gtk.Align.Center);
            row.AddSuffix(pill);
        }
        var when = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        when.SetValign(Gtk.Align.Center);
        var left = Ui.Label(isDone ? "Terminé" : Fmt.TimeLeft(a.DueAt), "caption");
        left.SetXalign(1);
        if (!isDone && u is "late" or "24h") left.AddCssClass("error"); else if (!isDone && u == "48h") left.AddCssClass("warning"); else left.AddCssClass("dim-label");
        when.Append(left);
        var due = Ui.Label(a.DueAt != null ? Fmt.Date(a.DueAt, true) : "—", "caption", "dim-label");
        due.SetXalign(1);
        when.Append(due);
        row.AddSuffix(when);

        var status = _tracked.Add(Gtk.DropDown.NewFromStrings(Statuses.Select(Fmt.StatusLabel).ToArray()));
        status.SetSelected((uint)Math.Max(0, Array.IndexOf(Statuses, a.Status)));
        status.SetValign(Gtk.Align.Center);
        status.OnNotify += (_, e) =>
        {
            if (e.Pspec.GetName() != "selected") return;
            var s = Statuses[(int)status.GetSelected()];
            if (s != a.Status) Set(a.Id, s);
        };
        row.AddSuffix(status);

        var desc = Ui.Label(a.Description is { Length: > 0 } d ? d : "Pas de consigne fournie par EPREL.", a.Description is { Length: > 0 } ? "body" : "dim-label");
        desc.SetWrap(true);
        desc.SetEllipsize(Pango.EllipsizeMode.None);
        desc.SetSelectable(true);
        desc.SetMarginTop(10); desc.SetMarginBottom(10); desc.SetMarginStart(12); desc.SetMarginEnd(12);
        row.AddRow(desc);
        return row;
    }
}
