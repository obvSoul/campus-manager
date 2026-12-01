using CampusManager.Gnome;

// Campus Manager pour GNOME. Une seule instance (D-Bus) :
//   campus-manager                 ouvre la fenêtre
//   campus-manager --hidden        démarre sans fenêtre (synchro en arrière-plan)
//   campus-manager --page devoirs  ouvre une page (home, files, tdtp, assignments, recent, favorites, settings)
//   campus-manager --sync          ouvre la fenêtre et synchronise (connexion UPEC si besoin)
// Rendu sans OpenGL : charger le pilote graphique coûte 50 à 70 Mo pour une appli de listes qui n'en a pas besoin.
// CAMPUS_GL=1 pour garder le rendu OpenGL.
if (Environment.GetEnvironmentVariable("CAMPUS_GL") != "1") Native.SetDefaultEnv("GDK_DISABLE", "gl");
Adw.Module.Initialize(); // WebKit n'est chargé qu'à l'ouverture de la connexion UPEC (mémoire).

var hidden = args.Contains("--hidden");
var pageIndex = Array.IndexOf(args, "--page");
var page = pageIndex >= 0 && pageIndex + 1 < args.Length ? args[pageIndex + 1] : null;
var sync = args.Contains("--sync");

var app = Adw.Application.New(GnomeApp.Id, Gio.ApplicationFlags.DefaultFlags);
app.Register(null);
if (app.GetIsRemote())
{
    // Déjà lancée : on lui demande d'afficher la page (ou la fenêtre) et on s'arrête.
    app.ActivateAction(sync ? "sync" : "show-page", sync ? null : GLib.Variant.NewString(page ?? ""));
    return 0;
}

using var gnome = new GnomeApp(app, startHidden: hidden, startPage: page);
if (sync) GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () => { app.ActivateAction("sync", null); return false; });
return app.RunWithSynchronizationContext(null);
