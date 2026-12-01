namespace CampusManager.Gnome;

/// <summary>Paramètres (fenêtre de préférences GNOME).</summary>
public static class SettingsDialog
{
    public static void Show(GnomeApp app, MainWindow w)
    {
        var S = app.Services;
        var dlg = Adw.PreferencesDialog.New();
        dlg.SetTitle("Paramètres");
        var page = Adw.PreferencesPage.New();
        dlg.Add(page);

        // ----- Bibliothèque -----
        var lib = Adw.PreferencesGroup.New();
        lib.SetTitle("Bibliothèque");
        lib.SetDescription("Tes cours sont de vrais fichiers dans ce dossier.");
        var root = Adw.ActionRow.New();
        root.SetTitle("Dossier des cours");
        root.SetSubtitle(GLib.Markup.EscapeText(S.Lib.Root));
        root.SetSubtitleSelectable(true);
        var openRoot = Gtk.Button.NewFromIconName("folder-open-symbolic");
        openRoot.SetValign(Gtk.Align.Center);
        openRoot.AddCssClass("flat");
        openRoot.SetTooltipText("Ouvrir le dossier");
        openRoot.OnClicked += (_, _) => Ui.Open(S.Lib.Root, w);
        root.AddSuffix(openRoot);
        lib.Add(root);
        var data = Adw.ActionRow.New();
        data.SetTitle("Base de données et journaux");
        data.SetSubtitle(GLib.Markup.EscapeText(S.DataDir));
        data.SetSubtitleSelectable(true);
        lib.Add(data);
        var idx = Adw.ActionRow.New();
        idx.SetTitle("Recherche dans le texte");
        idx.SetSubtitle($"{S.Db.Scalar<long>("SELECT COUNT(*) FROM content_index WHERE chars > 0")} fichier(s) indexé(s) (PDF, Word, PowerPoint, texte, code), mis à jour après chaque synchronisation.");
        lib.Add(idx);
        page.Add(lib);

        // ----- Connexion EPREL -----
        var eprel = Adw.PreferencesGroup.New();
        eprel.SetTitle("Connexion EPREL");
        eprel.SetDescription("Le jeton de connexion est gardé dans le trousseau GNOME. Ton mot de passe n'est jamais enregistré.");
        var syncRow = Adw.ActionRow.New();
        syncRow.SetTitle("Synchroniser maintenant");
        syncRow.SetSubtitle(S.State.Message.Length > 0 ? GLib.Markup.EscapeText(S.State.Message) : S.State.LastAt is { } at ? $"Dernière synchro : {Fmt.Date(at, true)}" : "Jamais synchronisé.");
        var syncBtn = Gtk.Button.NewWithLabel("Synchroniser");
        syncBtn.SetValign(Gtk.Align.Center);
        syncBtn.AddCssClass("suggested-action");
        syncBtn.OnClicked += async (_, _) => { dlg.Close(); await w.RunSync(); };
        syncRow.AddSuffix(syncBtn);
        eprel.Add(syncRow);
        var relogin = Adw.ActionRow.New();
        relogin.SetTitle("Se reconnecter");
        relogin.SetSubtitle("Oublie le jeton actuel et rouvre la page de connexion UPEC.");
        var reloginBtn = Gtk.Button.NewWithLabel("Se reconnecter");
        reloginBtn.SetValign(Gtk.Align.Center);
        reloginBtn.OnClicked += async (_, _) => { dlg.Close(); await S.SyncAsync(relogin: true); };
        relogin.AddSuffix(reloginBtn);
        eprel.Add(relogin);
        page.Add(eprel);

        // ----- Synchronisation automatique et notifications -----
        var bg = app.Background;
        var auto = Adw.PreferencesGroup.New();
        auto.SetTitle("Synchronisation automatique");
        auto.SetDescription("Campus Manager synchronise tout seul en arrière-plan, même fenêtre fermée. Une synchro automatique n'ouvre jamais la page de connexion : si la session expire, une notification te prévient.");
        var freq = Adw.ComboRow.New();
        freq.SetTitle("Fréquence");
        freq.SetModel(Gtk.StringList.New(AutoSyncRules.Intervals.Select(i => i.Label).ToArray()));
        var cur = Array.FindIndex(AutoSyncRules.Intervals, i => i.Minutes == bg.Minutes);
        freq.SetSelected((uint)(cur >= 0 ? cur : Array.FindIndex(AutoSyncRules.Intervals, i => i.Minutes == AutoSyncRules.DefaultMinutes)));
        freq.OnNotify += (_, e) => { if (e.Pspec.GetName() == "selected") bg.Minutes = AutoSyncRules.Intervals[(int)freq.GetSelected()].Minutes; };
        auto.Add(freq);
        var n = bg.Notify;
        Adw.SwitchRow Switch(string title, string? subtitle, bool value, Action<bool> set)
        {
            var r = Adw.SwitchRow.New();
            r.SetTitle(title);
            if (subtitle != null) r.SetSubtitle(subtitle);
            r.SetActive(value);
            r.OnNotify += (_, e) => { if (e.Pspec.GetName() == "active") set(r.GetActive()); };
            return r;
        }
        var newFiles = Switch("Nouveaux documents publiés sur EPREL", "Après une synchro automatique", n.NewFiles, v => { var x = bg.Notify; x.NewFiles = v; bg.Notify = x; });
        var deadlines = Switch("Devoir à rendre dans moins de 24 h", "Un rappel par devoir", n.Deadlines, v => { var x = bg.Notify; x.Deadlines = v; bg.Notify = x; });
        newFiles.SetSensitive(n.Enabled);
        deadlines.SetSensitive(n.Enabled);
        auto.Add(Switch("Notifications", null, n.Enabled, v =>
        {
            var x = bg.Notify; x.Enabled = v; bg.Notify = x;
            newFiles.SetSensitive(v); deadlines.SetSensitive(v);
        }));
        auto.Add(newFiles);
        auto.Add(deadlines);
        var test = Adw.ButtonRow.New();
        test.SetTitle("Tester une notification");
        test.OnActivated += (_, _) => bg.Show("test", "Campus Manager", "Les notifications fonctionnent : un clic ouvre les devoirs.", "assignments");
        auto.Add(test);
        page.Add(auto);

        // ----- Apparence -----
        var look = Adw.PreferencesGroup.New();
        look.SetTitle("Apparence");
        var theme = Adw.ComboRow.New();
        theme.SetTitle("Thème");
        string[] themes = ["system", "light", "dark"];
        theme.SetModel(Gtk.StringList.New(["Comme le système", "Clair", "Sombre"]));
        theme.SetSelected((uint)Math.Max(0, Array.IndexOf(themes, S.Setting("gnomeTheme") ?? "system")));
        theme.OnNotify += (_, e) =>
        {
            if (e.Pspec.GetName() != "selected") return;
            S.SetSetting("gnomeTheme", themes[(int)theme.GetSelected()]);
            GnomeApp.ApplyTheme(themes[(int)theme.GetSelected()]);
        };
        look.Add(theme);
        page.Add(look);

        // ----- Démarrage -----
        var start = Adw.PreferencesGroup.New();
        start.SetTitle("Démarrage");
        start.Add(Switch("Lancer à l'ouverture de session", "Sans fenêtre : synchronisation et notifications en arrière-plan. Fermer la fenêtre laisse alors Campus Manager tourner.",
            app.Autostart.IsEnabled, app.SetAutostart));
        var quit = Adw.ButtonRow.New();
        quit.SetTitle("Quitter complètement");
        quit.AddCssClass("destructive-action");
        quit.OnActivated += (_, _) => app.App.Quit();
        start.Add(quit);
        page.Add(start);

        dlg.Present(w);
    }
}
