using CampusManager.Core.Queries;
using CampusManager.Shared.Platform;

namespace CampusManager.Gnome.Pages;

/// <summary>Panneau de détails du fichier sélectionné : aperçu de la 1ʳᵉ page (PDF), infos, provenance EPREL, actions.</summary>
public sealed class DetailsPane
{
    readonly GnomeApp _app;
    readonly MainWindow _w;
    readonly Gtk.Box _box = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
    long _shown;
    readonly Tracker _tracked = new();

    public Gtk.Widget Root { get; }

    public DetailsPane(GnomeApp app, MainWindow w)
    {
        _app = app; _w = w;
        _box.SetMarginTop(12); _box.SetMarginBottom(18); _box.SetMarginStart(14); _box.SetMarginEnd(14);
        Root = Ui.Scroll(_box);
        Root.AddCssClass("background");
    }

    public void Show(long id)
    {
        _shown = id;
        Ui.Clear(_box);
        _tracked.DisposeAll();
        FileDetails d;
        try { d = Queries.Details(_app.Services.Db, _app.Services.Lib, id); }
        catch { return; }
        var f = d.Item;

        // Aperçu : rendu en arrière-plan, affiché s'il arrive avant qu'on change de fichier.
        if (f.Ext == "pdf" && File.Exists(d.AbsPath))
        {
            var holder = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
            holder.SetSizeRequest(-1, 200);
            _box.Append(holder);
            var cache = Path.Combine(_app.Services.DataDir, "cache", "apercus");
            Task.Run(() => PdfThumb.Render(d.AbsPath, cache)).ContinueWith(t => GnomeApp.OnUi(() =>
            {
                if (_shown != id || t.Result is not { } png) { holder.SetSizeRequest(-1, -1); return; }
                var pic = Gtk.Picture.NewForFilename(png);
                pic.SetContentFit(Gtk.ContentFit.Contain);
                pic.SetCanShrink(true);
                pic.SetSizeRequest(-1, 260);
                pic.AddCssClass("card");
                holder.Append(pic);
            }));
        }

        var name = Ui.Label(f.Name, "title-4");
        name.SetWrap(true);
        name.SetEllipsize(Pango.EllipsizeMode.None);
        name.SetSelectable(true);
        _box.Append(name);
        var tags = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        tags.Append(Ui.CategoryTag(f.Category));
        tags.Append(Ui.Label(f.Ext.ToUpperInvariant(), "caption", "dim-label"));
        _box.Append(tags);

        var actions = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        var open = _tracked.Add(Gtk.Button.NewWithLabel("Ouvrir"));
        open.AddCssClass("suggested-action");
        open.OnClicked += (_, _) => Ui.Open(d.AbsPath, _w);
        open.SetSensitive(File.Exists(d.AbsPath));
        actions.Append(open);
        var folder = _tracked.Add(Gtk.Button.NewFromIconName("folder-open-symbolic"));
        folder.SetTooltipText("Ouvrir le dossier");
        folder.OnClicked += (_, _) => Ui.ShowInFolder(d.AbsPath, _w);
        actions.Append(folder);
        var fav = _tracked.Add(Gtk.Button.NewFromIconName(f.Favorite ? "starred-symbolic" : "non-starred-symbolic"));
        fav.SetTooltipText(f.Favorite ? "Retirer des favoris" : "Ajouter aux favoris");
        fav.OnClicked += (_, _) => { _app.Services.Lib.SetFavorite(f.Id, !f.Favorite); _app.Services.NotifyChanged(); Show(f.Id); };
        actions.Append(fav);
        _box.Append(actions);

        var info = Adw.PreferencesGroup.New();
        void Line(string title, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var r = Adw.ActionRow.New();
            r.SetTitle(title);
            r.SetSubtitle(GLib.Markup.EscapeText(value));
            r.AddCssClass("property");
            r.SetSubtitleSelectable(true);
            info.Add(r);
        }
        Line("Matière", f.Course.Length > 0 ? f.Course : "Personnel");
        Line("Taille", Fmt.Size(f.Size));
        Line("Ajouté", Fmt.Date(f.AddedAt, true));
        Line("Modifié", d.ModifiedAt is { } m ? Fmt.Date(m, true) : null);
        Line("Provenance", d.FromEprel ? "EPREL" : "Fichier personnel");
        Line("Ressource EPREL", d.ResourceName);
        Line("Section", d.Section);
        Line("Emplacement", f.Path);
        _box.Append(info);

        if (d.LocallyModified) _box.Append(Note("Tu as modifié ce fichier : une mise à jour EPREL ne l'écrasera pas."));
        if (f.RemoteDeleted) _box.Append(Note("Retiré d'EPREL : ta copie est gardée."));
        if (f.Missing) _box.Append(Note("Introuvable sur le disque (déplacé ou supprimé hors de l'appli)."));
        if (d.Description is { Length: > 0 } desc)
        {
            var l = Ui.Label(desc, "caption");
            l.SetWrap(true);
            l.SetEllipsize(Pango.EllipsizeMode.None);
            _box.Append(l);
        }
    }

    static Gtk.Widget Note(string text)
    {
        var l = Ui.Label(text, "caption", "warning");
        l.SetWrap(true);
        l.SetEllipsize(Pango.EllipsizeMode.None);
        return l;
    }
}
