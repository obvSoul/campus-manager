using CampusManager.Core.Queries;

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
        look.SetDescription("Style d'end4-pC : couleurs Material tirées de ton fond d'écran, fond translucide flouté par Hyprland.");
        var theme = Adw.ComboRow.New();
        theme.SetTitle("Thème de l'appli");
        theme.SetSubtitle("Utilisé quand l'appli ne suit pas les couleurs d'end4");
        theme.SetModel(Gtk.StringList.New(["Sombre", "Clair"]));
        theme.SetSelected(app.Theme.Theme == "light" ? 1u : 0u);
        theme.SetSensitive(!app.Theme.FollowEnd4);
        theme.OnNotify += (_, e) =>
        {
            if (e.Pspec.GetName() != "selected") return;
            S.SetSetting("gnomeTheme", theme.GetSelected() == 1 ? "light" : "dark");
            app.Theme.Apply();
        };
        look.Add(Switch("Suivre les couleurs d'end4", app.Theme.UsingEnd4 ? "Couleurs du fond d'écran actuel" : "Palette d'end4 introuvable : couleurs par défaut",
            app.Theme.FollowEnd4, v => { S.SetSetting("followEnd4", v ? "1" : "0"); theme.SetSensitive(!v); app.Theme.Apply(); }));
        look.Add(theme);
        var opacity = Adw.ActionRow.New();
        opacity.SetTitle("Opacité du fond de la fenêtre");
        opacity.SetSubtitle("Plus bas : on voit davantage ce qu'il y a derrière (flouté par Hyprland)");
        var scale = Gtk.Scale.NewWithRange(Gtk.Orientation.Horizontal, 20, 100, 1);
        scale.SetValue(Math.Round(app.Theme.Opacity * 100));
        scale.SetSizeRequest(180, -1);
        scale.SetDrawValue(true);
        scale.SetValuePos(Gtk.PositionType.Left);
        scale.SetValign(Gtk.Align.Center);
        scale.OnValueChanged += (_, _) =>
        {
            S.SetSetting("uiOpacity", (scale.GetValue() / 100).ToString(System.Globalization.CultureInfo.InvariantCulture));
            app.Theme.Apply();
        };
        opacity.AddSuffix(scale);
        look.Add(opacity);
        var mode = Adw.ComboRow.New();
        mode.SetTitle("Affichage des fichiers");
        mode.SetModel(Gtk.StringList.New(Pages.FilesPage.Modes.Select(m => m.Label).ToArray()));
        mode.SetSelected((uint)Math.Max(0, Array.FindIndex(Pages.FilesPage.Modes, m => m.Id == S.Setting("uiMode"))));
        mode.OnNotify += (_, e) =>
        {
            if (e.Pspec.GetName() != "selected") return;
            S.SetSetting("uiMode", Pages.FilesPage.Modes[(int)mode.GetSelected()].Id);
            S.NotifyChanged();
        };
        look.Add(mode);
        page.Add(look);

        // ----- Widget de bureau -----
        var wh = app.Widget;
        var ws = wh.Settings;
        var widget = Adw.PreferencesGroup.New();
        widget.SetTitle("Widget de bureau");
        widget.SetDescription(wh.Available
            ? "Cartes au style d'end4-pC posées sur le bureau (sous les fenêtres). Un clic ouvre la page correspondante."
            : "Quickshell est introuvable : installe-le (il est fourni avec end4-pC) pour afficher le widget.");
        void SetW(Action<WidgetSettings> change) => wh.Update(change);
        widget.Add(Switch("Afficher le widget", null, ws.Enabled, v => SetW(x => x.Enabled = v)));
        widget.Add(Switch("Devoirs à venir", null, ws.Sections.Assignments, v => SetW(x => x.Sections.Assignments = v)));
        widget.Add(Switch("TD / TP récents", null, ws.Sections.Work, v => SetW(x => x.Sections.Work = v)));
        widget.Add(Switch("Dernières publications", null, ws.Sections.Recent, v => SetW(x => x.Sections.Recent = v)));
        widget.Add(Switch("Progression", null, ws.Sections.Progress, v => SetW(x => x.Sections.Progress = v)));
        var corner = Adw.ComboRow.New();
        corner.SetTitle("Position");
        string[] corners = ["top-left", "top-right", "bottom-left", "bottom-right"];
        corner.SetModel(Gtk.StringList.New(["En haut à gauche", "En haut à droite", "En bas à gauche", "En bas à droite"]));
        corner.SetSelected((uint)Math.Max(0, Array.IndexOf(corners, ws.Corner)));
        corner.OnNotify += (_, e) => { if (e.Pspec.GetName() == "selected") SetW(x => x.Corner = corners[(int)corner.GetSelected()]); };
        widget.Add(corner);
        var margin = Adw.SpinRow.NewWithRange(0, 400, 4);
        margin.SetTitle("Marge au bord de l'écran (px)");
        margin.SetValue(ws.Margin);
        margin.OnNotify += (_, e) => { if (e.Pspec.GetName() == "value") SetW(x => x.Margin = (int)margin.GetValue()); };
        widget.Add(margin);
        var wop = Adw.ActionRow.New();
        wop.SetTitle("Opacité du fond des cartes");
        var wscale = Gtk.Scale.NewWithRange(Gtk.Orientation.Horizontal, 0, 100, 1);
        wscale.SetValue(Math.Round(ws.Opacity * 100));
        wscale.SetSizeRequest(180, -1);
        wscale.SetDrawValue(true);
        wscale.SetValuePos(Gtk.PositionType.Left);
        wscale.SetValign(Gtk.Align.Center);
        wscale.OnValueChanged += (_, _) => SetW(x => x.Opacity = wscale.GetValue() / 100);
        wop.AddSuffix(wscale);
        widget.Add(wop);
        var showNow = Adw.ButtonRow.New();
        showNow.SetTitle("Afficher maintenant");
        showNow.OnActivated += (_, _) => { SetW(x => x.Enabled = true); wh.Restart(); };
        widget.Add(showNow);
        page.Add(widget);

        // ----- Démarrage -----
        var start = Adw.PreferencesGroup.New();
        start.SetTitle("Démarrage");
        start.Add(Switch("Lancer à l'ouverture de session", "Sans fenêtre : synchronisation et notifications en arrière-plan. Fermer la fenêtre laisse alors Campus Manager tourner.",
            app.Autostart.IsEnabled, app.SetAutostart));
        var quit = Adw.ButtonRow.New();
        quit.SetTitle("Quitter complètement (arrête aussi le widget)");
        quit.AddCssClass("destructive-action");
        quit.OnActivated += (_, _) => app.QuitAll();
        start.Add(quit);
        page.Add(start);

        dlg.Present(w);
    }
}
