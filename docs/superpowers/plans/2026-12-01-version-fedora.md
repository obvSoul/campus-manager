# Campus Manager pour Fedora — plan d'implémentation

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal :** une appli GNOME (GTK4 + libadwaita) livrée en `.rpm` pour Fedora 42+. Elle réutilise le moteur C# existant.

**Architecture :** `CampusManager.Core` (inchangé) + nouveau `CampusManager.Shared` (services sans interface, partagés avec Windows) + nouveau `CampusManager.Gnome` (interface Gir.Core). Les tests portables tournent sous Windows et sous Fedora (WSL).

**Tech Stack :** .NET 10, Gir.Core (`GirCore.Adw-1`, `GirCore.WebKit-6.0`), Microsoft.Data.Sqlite, Dapper, PdfPig, libsecret (`secret-tool`), `pdftoppm`, rpmbuild.

**Spec :** `docs/superpowers/specs/2026-12-01-version-fedora-design.md`

## Global Constraints
- Le Core est référencé, jamais copié ; toute correction de portabilité du Core vient avec un test.
- La version Windows doit rester verte : `dotnet test` + `installer\build.ps1 -Version 0.2.0` (smoke test) après chaque tâche qui touche Core/Shared/App.
- Cible : Fedora 42+, x86_64, GNOME. Pas de Flatpak, pas de widget, pas de raccourcis globaux.
- Données : `$CAMPUS_DATA_DIR` sinon `~/.local/share/campus-manager` ; cours : dossier Documents XDG + `/Campus Manager`.
- Jamais de jeton ni de mot de passe dans un journal ; jamais de nom/e-mail personnel dans un fichier du dépôt.
- Textes de l'interface en français, mêmes libellés que la version Windows.
- Paquet : `campus-manager-0.2.0-1.x86_64.rpm`, installé dans `/opt/campus-manager`, lien `/usr/bin/campus-manager`.
- Commits sur une branche `fedora`, avec l'e-mail noreply GitHub déjà réglé dans le dépôt, et terminés par la ligne Co-Authored-By de la session.

## Review Focus
1. **Pas de trousseau disponible** (WSL, session sans GNOME Keyring) : le jeton est quand même gardé dans le fichier `token` en mode `0600`, et rien ne plante. → test dans la tâche 4.
2. **`xdg-user-dir` absent ou Documents non configuré** : on se rabat sur `~/Documents/Campus Manager`. → test dans la tâche 2.
3. **Casse des noms sous Linux** : deux fichiers `TD1.pdf` et `td1.pdf` d'une même matière ne s'écrasent pas, et `Reconcile` ne les confond pas. → test dans la tâche 2.
4. **Fenêtre de connexion fermée sans se connecter** : la synchro affiche « Connexion annulée », le jeton n'est pas effacé et l'appli reste utilisable. → test dans la tâche 4 (`LoginFlow`).
5. **Appli lancée deux fois** (menu, puis autostart `--hidden`) : une seule instance, et la 2ᵉ commande montre la fenêtre. → vérification manuelle dans la tâche 3, puis de nouveau dans la tâche 8.

---

### Task 1 : Projet `CampusManager.Shared` et tests portables

**Files :**
- Create `src/CampusManager.Shared/CampusManager.Shared.csproj` (net10.0, référence Core).
- Move from App/Services to Shared, with namespace `CampusManager.Shared` :
  - `AppServices.cs` ;
  - `NaturalComparer.cs` ;
  - `ITokenStore` (sorti de `TokenStore.cs`) ;
  - `NotifySettings` + la logique pure d'`AutoSync`, dans `AutoSyncRules.cs` : `Intervals`, `DefaultMinutes`, `IsDue`, `DueSoon`, `NewFilesMessage`, et `NewFilesSince(Db, long started) -> List<(string Course,int Count)>`, extrait de `RunAsync` ;
  - `Fmt`, sans la partie WPF.
- Modify :
  - `App/Services/Log.cs` : ne garde que `CategoryBrushes`, comme extension WPF sur `Fmt.CategoryColor` ;
  - `App/Services/AutoSync.cs` : garde la minuterie et `Notifier`, et appelle `AutoSyncRules` ;
  - `App.csproj` et `CampusManager.sln`.
- Create `tests/CampusManager.Portable.Tests/` (net10.0, référence Core + Shared). Y déplacer tous les tests sauf `WidgetBoundsTests.cs`, ainsi que `TempDir.cs` et `FakeMoodle.cs`. `CategoryColorTests` reste s'il ne teste que la couleur hex ; sinon, sa partie pinceaux reste dans l'ancien projet.

**Interfaces — Produces :**
- `CampusManager.Shared.AppServices` (même API qu'aujourd'hui) ;
- `ITokenStore { string? Load(); void Save(string); void Clear(); }` ;
- `Fmt.*` ;
- `AutoSyncRules.*` ;
- `NotifySettings` ;
- `NaturalComparer`.

- [ ] Créer le projet, déplacer les fichiers. Les `using` de l'App pointent vers `CampusManager.Shared`.
- [ ] `dotnet test` à la racine : tous les tests passent dans les deux projets (même total qu'avant).
- [ ] `installer\build.ps1 -Version 0.2.0` : publication et smoke test OK.
- [ ] Commit : `refactor: services sans interface dans CampusManager.Shared (partagés Windows/Fedora)`.

### Task 2 : Tests sous Fedora (WSL) et chemins Linux

**Prérequis :** l'utilisateur a lancé `wsl --install -d FedoraLinux-42` en administrateur et redémarré.
**Files :**
- Create `packaging/fedora/setup-wsl.sh` : `dnf install` de dotnet-sdk-10.0, gtk4, libadwaita, webkitgtk6.0, libsecret, poppler-utils, rpm-build et xdg-user-dirs.
- Create `src/CampusManager.Shared/Platform/LinuxPaths.cs`.
- Test : `tests/CampusManager.Portable.Tests/LinuxPathsTests.cs` et `LibraryTests.cs`.

**Interfaces — Produces :**
- `LinuxPaths.DataDir(Func<string,string?> env) -> string` ;
- `LinuxPaths.DocumentsDir(Func<string,string?> env, Func<string?> xdgUserDir) -> string`.

- [ ] Tests :
  - `DataDir` : `CAMPUS_DATA_DIR=/x` → `/x` ; avec `XDG_DATA_HOME=/d` → `/d/campus-manager` ; sinon `$HOME/.local/share/campus-manager`.
  - `DocumentsDir` : `xdgUserDir` renvoie `/home/a/Documents` → `/home/a/Documents/Campus Manager` ; `xdgUserDir` renvoie `null` ou `$HOME` → `$HOME/Documents/Campus Manager`.
- [ ] Test Review Focus 3 (`LibraryTests.CaseDifferentNames_BothKept`) : importer `TD1.pdf` puis `td1.pdf` dans la même matière et catégorie. Les deux fichiers existent sur disque avec des `local_path` distincts. `Reconcile()` renvoie `(0, 0)`.
- [ ] Implémenter `LinuxPaths`. `xdgUserDir` lance `xdg-user-dir DOCUMENTS` et renvoie `null` en cas d'échec.
- [ ] Sous WSL : `dotnet test tests/CampusManager.Portable.Tests`. Corriger dans le Core les échecs liés à la casse ou aux séparateurs (`OrdinalIgnoreCase` sur des chemins → `StringComparison` selon l'OS via `Library.PathComparison`). La version Windows reste identique.
- [ ] `dotnet test` sous Windows : vert.
- [ ] Commit : `feat(linux): chemins XDG et Core vérifié sous Fedora`.

### Task 3 : Squelette GNOME (fenêtre, navigation, instance unique)

**Files :**
- Create `src/CampusManager.Gnome/CampusManager.Gnome.csproj` : net10.0, `RuntimeIdentifier=linux-x64`, références Core et Shared, `GirCore.Adw-1` et `GirCore.WebKit-6.0` en dernière version compatible net10.
- Create `Program.cs` : `Adw.Application`, id `fr.campusmanager.App`. Options `--hidden` et `--page <home|files|assignments|recent|favorites|tdtp|settings>`.
- Create `MainWindow.cs` :
  - `Adw.ApplicationWindow` + `Adw.NavigationSplitView` ;
  - barre latérale : pages, puis matières par semestre via `Queries.Tree` ;
  - en-tête : bouton synchro (`view-refresh-symbolic`), `Gtk.SearchEntry`, menu (Paramètres, À propos).
- Create `Pages/IPage.cs` : `interface IPage { Gtk.Widget Root { get; } void Refresh(); }`, et des pages vides pour chaque entrée.
- Create `GnomeServices.cs` : construit `AppServices` avec `LinuxPaths`. `DataChanged`/`StateChanged` sont relayés sur le fil GTK via `GLib.Functions.IdleAdd`.

**Interfaces — Produces :**
- `MainWindow.ShowPage(string page, long? courseId = null)` ;
- `IPage` ;
- `GnomeServices.Services : AppServices`.

- [ ] `dotnet run --project src/CampusManager.Gnome` sous WSLg : la fenêtre s'ouvre, les matières de la base de test s'affichent. Utiliser `CAMPUS_DATA_DIR` sur une copie de `library.db`.
- [ ] Lancer une 2ᵉ fois avec `--page assignments` : pas de 2ᵉ fenêtre, la page Devoirs s'affiche (Review Focus 5).
- [ ] Mesurer la RAM fenêtre ouverte (`ps -o rss= -p <pid>`) et la noter dans le commit.
- [ ] Commit : `feat(gnome): fenêtre libadwaita, navigation et instance unique`.

### Task 4 : Connexion UPEC et jeton

**Files :**
- Create `src/CampusManager.Gnome/LoginWindow.cs` : `WebKit.WebView` dans un `Adw.Window`. Interception de `moodlemobile://token=…` par le signal `decide-policy` (navigation) et par l'enregistrement du schéma `moodlemobile` sur le `WebContext`. Même logique que la version Windows : relance du jeton (2 fois au plus) et recherche du lien dans la page. On utilise `Sso.*` du Core.
- Create `src/CampusManager.Shared/Platform/SecretTokenStore.cs` : `ITokenStore` qui utilise `secret-tool store/lookup/clear` (attribut `app=campus-manager`). Repli sur `DataDir/token`, en mode `0600`, si `secret-tool` échoue.
- Create `src/CampusManager.Shared/LoginFlow.cs`, si nécessaire pour tester l'annulation. Sinon, test direct sur `AppServices` avec un `login` qui lève `Exception("Connexion annulée")`.
- Test : `tests/CampusManager.Portable.Tests/SecretTokenStoreTests.cs`.

**Interfaces — Produces :**
- `SecretTokenStore(string dataDir, Func<string[], string?, (int Exit, string Out)> run)`, où `run` exécute `secret-tool` et peut être remplacé dans les tests ;
- `LoginWindow.LoginAsync(string baseUrl, Action<string> log) -> Task<string>`.

- [ ] Tests :
  - `run` renvoie toujours `Exit=1` → `Save("abc")`, puis `Load() == "abc"`, le fichier `token` existe en mode `0600` (vérifié seulement sous Linux) ;
  - `Clear()` → `Load() == null` ;
  - `run` qui réussit → aucun fichier écrit.
- [ ] Test Review Focus 4 : `AppServices` avec un `login` qui lève « Connexion annulée » → `State.NeedsLogin == true`, `State.Running == false`, le jeton du store est inchangé.
- [ ] Implémenter, puis faire une vraie connexion sous WSLg avec le compte UPEC de l'utilisateur, **saisi par lui**, et une vraie synchro. Le journal ne contient aucun jeton.
- [ ] Commit : `feat(gnome): connexion UPEC (WebKitGTK) et jeton dans le trousseau GNOME`.

### Task 5 : Accueil

**Files :** `src/CampusManager.Gnome/Pages/HomePage.cs` et `Widgets/CategoryTag.cs`. `CategoryTag` est un `Gtk.Label` coloré par CSS, généré depuis `Fmt.CategoryColor`, avec un fond à 16 % d'opacité.
**Consumes :** `Queries.Dashboard(db, Fmt.Now())`.
- [ ] La page reprend les cartes de la version Windows :
  - prochains devoirs (`Fmt.TimeLeft`, `Fmt.UrgencyLabel`) ;
  - compteurs ;
  - dernières publications (8) ;
  - progression par matière (`Gtk.LevelBar`) ;
  - synchro ;
  - « À classer ».
  
  La mise en page en grille passe sur une colonne sous 900 px (`Adw.BreakpointBin` ou `Adw.Breakpoint`).
- [ ] Vérifier sous WSLg avec la vraie base : mêmes chiffres que la version Windows sur la même base.
- [ ] Commit : `feat(gnome): page d'accueil`.

### Task 6 : Fichiers, recherche et détails

**Files :**
- `Pages/FilesPage.cs` : `Gtk.ColumnView` avec les colonnes Nom, Catégorie, Matière, Taille, Ajouté ;
- `Pages/DetailsPane.cs` ;
- `Platform/PdfThumb.cs` dans Gnome.

**Consumes :**
- `Queries.ListFiles` ;
- `ContentIndex.Snippets` ;
- `Queries.Details` ;
- `Library.MoveFile`, `Library.RenameFile`, `Library.SetFavorite`, `Library.MarkDeleted`, `Library.ImportLocal` ;
- `NaturalComparer`.

**Produces :** `PdfThumb.Render(string pdfPath, string cacheDir, int width = 360) -> string?`, qui donne le chemin d'un PNG. Il lance `pdftoppm -png -f 1 -l 1 -scale-to-x <w> -scale-to-y -1` et renvoie `null` si l'outil manque.

- [ ] Les mêmes pages servent Fichiers, TD/TP, Récents, Favoris et la vue par matière, chacune avec son `FileQuery`.
- [ ] Les 7 tris de la version Windows sont disponibles, et le choix est mémorisé dans `settings.fileSort`.
- [ ] La recherche de l'en-tête filtre et affiche l'extrait.
- [ ] Double-clic : ouverture avec `Gtk.FileLauncher`.
- [ ] Menu contextuel :
  - ouvrir le dossier (`Gtk.FileLauncher.OpenContainingFolder`) ;
  - changer de catégorie ;
  - favori ;
  - renommer ;
  - supprimer, avec confirmation `Adw.AlertDialog` ;
  - glisser-déposer de fichiers depuis Fichiers (Nautilus) vers une matière.
- [ ] Test : `PdfThumbTests` (portable). Si `pdftoppm` est absent, `Render` renvoie `null` sans lever d'exception (faire échouer l'exécutable injecté).
- [ ] Vérifier sous WSLg sur la vraie base :
  - tri naturel td1…td10 ;
  - recherche d'un mot présent dans un PDF ;
  - aperçu ;
  - ouverture.
- [ ] Commit : `feat(gnome): explorateur, recherche dans le texte et aperçu PDF`.

### Task 7 : Devoirs

**Files :** `Pages/AssignmentsPage.cs`.
**Consumes :** `Queries.ListAssignments` et `Queries.SetAssignment`.
- [ ] Les filtres et regroupements reprennent ceux de la version Windows (`AssignmentsPage.cs`).
- [ ] Le statut à faire / en cours / terminé se règle dans un `Gtk.DropDown`, avec les notes. Le choix manuel est conservé après une synchro, comme dans le test existant.
- [ ] Vérifier sous WSLg.
- [ ] Commit : `feat(gnome): page devoirs`.

### Task 8 : Paramètres, arrière-plan, notifications, démarrage avec la session

**Files :**
- `SettingsWindow.cs` (`Adw.PreferencesDialog`) ;
- `Background.cs` : minuterie `GLib.Functions.TimeoutAddSeconds(60)`, qui appelle `AutoSyncRules` et envoie les notifications via `Gio.Notification` ;
- `src/CampusManager.Shared/Platform/LinuxAutostart.cs`.

**Produces :** `LinuxAutostart(string configHome, string exec)` avec `bool IsEnabled`, `void Set(bool on)`. `Set` écrit `<configHome>/autostart/campus-manager.desktop` avec `Exec=<exec> --hidden`.

- [ ] Tests `LinuxAutostartTests` :
  - `Set(true)` → le fichier existe et contient `Exec=/usr/bin/campus-manager --hidden` et `X-GNOME-Autostart-enabled=true` ;
  - `Set(false)` → le fichier n'existe plus.
- [ ] Les réglages comprennent :
  - le dossier des cours (`Gtk.FileDialog.SelectFolder`, qui déplace la racine comme sous Windows) ;
  - la fréquence (`AutoSyncRules.Intervals`) ;
  - les notifications (3 interrupteurs) ;
  - le démarrage avec la session ;
  - le thème (`Adw.StyleManager` : système, clair ou sombre) ;
  - la déconnexion (`ITokenStore.Clear`).
- [ ] `--hidden` ne montre aucune fenêtre ; `Application.Hold()` garde le processus en vie. Fermer la fenêtre laisse le processus tourner si le démarrage avec la session est actif, et le quitte sinon.
- [ ] Cliquer sur une notification lance l'action `app.show-page` avec la page cible (`recent`, `assignments` ou `settings`).
- [ ] Vérifier sous WSLg :
  - la notification apparaît (bouton « Tester », qui reprend `RunNowAsync`) ;
  - le fichier autostart est créé ;
  - `--hidden` puis un 2ᵉ lancement ouvre la fenêtre.
- [ ] Commit : `feat(gnome): paramètres, synchro en arrière-plan, notifications et démarrage avec la session`.

### Task 9 : Paquet RPM et mesures

**Files :**
- `packaging/fedora/campus-manager.spec` ;
- `packaging/fedora/fr.campusmanager.App.desktop` ;
- `packaging/fedora/fr.campusmanager.App.metainfo.xml` ;
- icône SVG/PNG 256 tirée de `build/` ;
- `packaging/fedora/build-rpm.sh`.

- [ ] `build-rpm.sh` :
  1. `dotnet test` (portable) ;
  2. `dotnet publish src/CampusManager.Gnome -c Release -r linux-x64 --self-contained -p:PublishReadyToRun=true -p:DebugType=none` ;
  3. smoke test : 5 s avec `CAMPUS_DATA_DIR` temporaire et `--hidden`, le processus doit être encore vivant ;
  4. `rpmbuild -bb` vers `packaging/fedora/out/campus-manager-0.2.0-1.x86_64.rpm`.
- [ ] Le `.spec` contient :
  - `Requires: gtk4 libadwaita webkitgtk6.0 libsecret poppler-utils xdg-user-dirs` ;
  - les fichiers dans `/opt/campus-manager` ;
  - le lien `/usr/bin/campus-manager` ;
  - le `.desktop` dans `/usr/share/applications` ;
  - l'icône dans `/usr/share/icons/hicolor/256x256/apps`.
- [ ] Sous WSL :
  - `sudo dnf install ./…rpm` ;
  - lancement depuis `campus-manager` ;
  - `sudo dnf remove campus-manager` : les données et les cours sont conservés.
- [ ] Mesurer, en notant les valeurs pour l'utilisateur :
  - RAM : en arrière-plan (`--hidden`) et fenêtre ouverte sur l'accueil et l'explorateur ;
  - temps jusqu'à l'affichage de la fenêtre.
- [ ] Ajouter `packaging/fedora/out/` au `.gitignore`.
- [ ] Ajouter au README une section « Fedora » : installation et première connexion.
- [ ] Commit : `feat(fedora): paquet RPM`.

### Task 10 : Publication « non répertoriée » du .rpm

Demande de l'utilisateur : le .rpm doit aller sur GitHub dans un **dépôt public à part**, que personne ne trouve sans le lien.
- [ ] Créer le dépôt public `obvSoul/campus-manager-fedora`, sans description qui le mette en avant et sans topics. Son README contient l'installation (`sudo dnf install ./…rpm`), la première connexion et un lien vers le dépôt principal. Aucun nom ni e-mail personnel.
- [ ] Release `v0.2.0` avec `campus-manager-0.2.0-1.x86_64.rpm` et son SHA-256 dans les notes.
- [ ] Vérifier que le lien de téléchargement direct marche sans être connecté (`curl -sIL <url>` doit répondre 200).
- [ ] Donner le lien à l'utilisateur.
