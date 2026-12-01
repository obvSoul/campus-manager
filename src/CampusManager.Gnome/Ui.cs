using CampusManager.Core.Queries;

namespace CampusManager.Gnome;

/// <summary>
/// Widgets reconstruits à chaque rafraîchissement et portant des gestionnaires C# : la liaison Gir.Core forme alors un
/// cycle (widget natif → fermeture → délégué → objet C# → widget natif) que le GC ne casse jamais. On les libère
/// explicitement (Dispose) une fois retirés de l'écran : sans cela, chaque rafraîchissement garde sa mémoire.
/// </summary>
public sealed class Tracker
{
    readonly List<GObject.Object> _objs = [];
    public T Add<T>(T o) where T : GObject.Object { _objs.Add(o); return o; }
    public void DisposeAll()
    {
        foreach (var o in _objs) try { o.Dispose(); } catch { /* déjà libéré */ }
        _objs.Clear();
        GnomeApp.ScheduleTrim();
    }
}

/// <summary>Petits constructeurs de widgets GTK partagés par les pages.</summary>
public static class Ui
{
    /// <summary>Feuille de style de l'appli : couleurs de catégorie et de type de fichier, cartes, pastilles.</summary>
    public static void LoadCss()
    {
        var css = new System.Text.StringBuilder("""
            .cm-card { padding: 16px 18px; }
            .cm-card-title { font-weight: bold; margin-bottom: 8px; }
            .cm-big { font-size: 22pt; font-weight: 800; }
            .cm-tag { font-weight: 600; font-size: 9pt; border-radius: 6px; padding: 1px 7px; }
            .cm-kind { font-weight: 800; font-size: 7pt; border-radius: 4px; padding: 7px 3px; min-width: 26px; }
            .cm-pill { font-weight: 700; font-size: 8pt; border-radius: 99px; padding: 1px 8px; color: white; }
            .cm-pill.late, .cm-pill.h24 { background-color: @error_bg_color; }
            .cm-pill.h48 { background-color: @warning_bg_color; color: @warning_fg_color; }
            .cm-pill.d7 { background-color: alpha(@accent_bg_color, 0.85); }
            .cm-dot { min-width: 8px; min-height: 8px; border-radius: 99px; background-color: alpha(@window_fg_color, 0.3); }
            .cm-dot.late, .cm-dot.h24 { background-color: @error_color; }
            .cm-dot.h48 { background-color: @warning_color; }
            .cm-dot.d7 { background-color: @accent_color; }
            .cm-snippet { font-size: 9pt; }
            """);
        for (var i = 0; i < Fmt.Categories.Length; i++)
            css.Append(Tag($".cm-cat-{i}", Fmt.CategoryColor(Fmt.Categories[i])));
        css.Append(Tag(".cm-cat-other", Fmt.CategoryColor("?")));
        foreach (var col in Fmt.Categories.Select(Fmt.CategoryColor).Append(Fmt.CategoryColor("?")).Distinct())
            css.Append($".{CategoryFgClass(col)} {{ color: {col}; font-size: 8pt; }}\n");
        foreach (var ext in new[] { "pdf", "docx", "pptx", "xlsx", "zip", "png", "py", "txt" })
            css.Append($".cm-kind-{ext} {{ color: {Fmt.KindColor(ext)}; background-color: alpha({Fmt.KindColor(ext)}, 0.18); }}\n");
        css.Append($".cm-kind-other {{ color: {Fmt.KindColor("?")}; background-color: alpha({Fmt.KindColor("?")}, 0.18); }}\n");
        var provider = Gtk.CssProvider.New();
        provider.LoadFromString(css.ToString());
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, provider, 600);
    }

    /// <summary>Classe CSS « texte de cette couleur » (pastilles de catégorie dans la liste des matières).</summary>
    public static string CategoryFgClass(string color) => "cm-fg-" + color.TrimStart('#');

    static string Tag(string cls, string color) => $"{cls} {{ color: {color}; background-color: alpha({color}, 0.16); }}\n";

    public static Gtk.Label Label(string text, params string[] classes)
    {
        var l = Gtk.Label.New(text);
        l.SetXalign(0);
        l.SetEllipsize(Pango.EllipsizeMode.End);
        foreach (var c in classes) l.AddCssClass(c);
        return l;
    }

    /// <summary>Étiquette colorée d'une catégorie (Cours, TD, TP…), même couleur que sous Windows.</summary>
    public static Gtk.Label CategoryTag(string category)
    {
        var l = Gtk.Label.New(category);
        l.AddCssClass("cm-tag");
        var i = Array.FindIndex(Fmt.Categories, c => string.Equals(c, category, StringComparison.OrdinalIgnoreCase));
        l.AddCssClass(i >= 0 ? $"cm-cat-{i}" : "cm-cat-other");
        l.SetValign(Gtk.Align.Center);
        return l;
    }

    /// <summary>Pastille du type de fichier (PDF, DOC…).</summary>
    public static Gtk.Widget KindBadge(string ext)
    {
        var shown = ext.Length == 0 ? "?" : ext.Length > 4 ? ext[..4] : ext;
        var l = Gtk.Label.New(shown.ToUpperInvariant());
        l.AddCssClass("cm-kind");
        var known = new[] { "pdf", "docx", "pptx", "xlsx", "zip", "png", "py", "txt" };
        var family = Fmt.KindColor(ext);
        var cls = known.FirstOrDefault(k => Fmt.KindColor(k) == family);
        l.AddCssClass(cls != null && family != Fmt.KindColor("?") ? $"cm-kind-{cls}" : "cm-kind-other");
        l.SetValign(Gtk.Align.Center);
        return l;
    }

    public static string UrgencyClass(string u) => u switch { "late" => "late", "24h" => "h24", "48h" => "h48", "7d" => "d7", _ => "none" };

    /// <summary>Carte (fond et bordure arrondie de libadwaita) avec un titre.</summary>
    public static (Gtk.Box Card, Gtk.Box Body) Card(string title)
    {
        var card = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        card.AddCssClass("card");
        card.AddCssClass("cm-card");
        card.Append(Label(title, "cm-card-title"));
        var body = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        card.Append(body);
        return (card, body);
    }

    /// <summary>Ouvre un fichier avec l'application par défaut de GNOME.</summary>
    public static void Open(string path, Gtk.Window? parent)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        Gtk.FileLauncher.New(Gio.FileHelper.NewForPath(path)).LaunchAsync(parent).ContinueWith(_ => { });
    }

    /// <summary>Ouvre le dossier qui contient ce fichier (Fichiers / Nautilus), fichier sélectionné.</summary>
    public static void ShowInFolder(string path, Gtk.Window? parent)
    {
        if (!File.Exists(path)) { Open(Path.GetDirectoryName(path)!, parent); return; }
        Gtk.FileLauncher.New(Gio.FileHelper.NewForPath(path)).OpenContainingFolderAsync(parent).ContinueWith(_ => { });
    }

    public static Gtk.ScrolledWindow Scroll(Gtk.Widget child)
    {
        var s = Gtk.ScrolledWindow.New();
        s.SetChild(child);
        s.SetVexpand(true);
        s.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        return s;
    }

    public static void Clear(Gtk.Box box)
    {
        while (box.GetFirstChild() is { } c) box.Remove(c);
    }
}
