using System.Windows;
using CampusManager.App.Services;
using CampusManager.App.ViewModels;
using CampusManager.Core.Queries;
using CampusManager.Core.Workspaces;

namespace CampusManager.App.Views;

/// <summary>« Commencer ce travail » / « Ouvrir mon travail » depuis un sujet (menu contextuel et panneau de détails).</summary>
public static class SubjectWork
{
    static CampusManager.Shared.AppServices S => App.Services;

    /// <summary>Seulement pour un fichier rangé dans une matière, hors du dossier « Mon travail ».</summary>
    public static bool Applies(FileItem f) => f.CourseId != null && f.Category != WorkCategory.Name;

    public static string Label(FileItem f)
    {
        try { return S.Work.ForSubject(f.Id) != null ? "Ouvrir mon travail" : "Commencer ce travail"; }
        catch { return "Commencer ce travail"; }
    }

    public static void Run(Window? owner, FileItem f)
    {
        if (owner is not MainWindow w || f.CourseId is not { } courseId) return;
        try
        {
            var ws = S.Work.ForSubject(f.Id);
            if (ws == null)
            {
                if (PromptDialog.Ask(owner, "Commencer ce travail", "Nom de l'espace (modifiable)", Workspaces.SuggestName(f.Name)) is not { } name
                    || string.IsNullOrWhiteSpace(name)) return;
                ws = S.Work.Create(courseId, name, f.Id);
                S.NotifyChanged();
            }
            w.Vm.Go(new View("mywork", WorkspaceId: ws.Id));
        }
        catch (Exception ex) { w.ShowToast($"Erreur : {ex.Message}"); }
    }
}
