namespace CampusManager.Gnome.Pages;

/// <summary>Une page du contenu (à droite de la barre latérale).</summary>
public interface IPage
{
    Gtk.Widget Root { get; }
    /// <summary>Relit la base (après une synchro, un déplacement, une recherche…).</summary>
    void Refresh();
}

/// <summary>Crée la page demandée.</summary>
public static class PageFactory
{
    public static IPage Create(GnomeApp app, MainWindow window, string page, long? courseId) => page switch
    {
        "home" => new HomePage(app, window),
        "assignments" => new AssignmentsPage(app),
        "files" or "tdtp" or "recent" or "favorites" or "course" => new FilesPage(app, window, page, courseId),
        _ => new Placeholder(page),
    };
}

/// <summary>Page pas encore faite (étapes suivantes du plan).</summary>
public sealed class Placeholder(string page) : IPage
{
    public Gtk.Widget Root { get; } = MakeStatus(page);
    public void Refresh() { }

    static Gtk.Widget MakeStatus(string page)
    {
        var s = Adw.StatusPage.New();
        s.SetIconName("applications-engineering-symbolic");
        s.SetTitle(page);
        s.SetDescription("Page en construction.");
        return s;
    }

    public static void ShowSettings(Gtk.Window parent) { }
}
