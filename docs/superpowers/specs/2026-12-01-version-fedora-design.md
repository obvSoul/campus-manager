# Campus Manager pour Fedora (GNOME) — conception

## Intention
Un ami de l'utilisateur, étudiant UPEC, est sous Fedora. Il veut Campus Manager sur son PC : ses cours EPREL
rangés dans un dossier, ses devoirs, la recherche dans ses fichiers. La version Windows (WPF) ne tourne pas sous Linux.
On fait donc une **version Linux propre à Fedora**, à part de la version Windows, qui ne change pas.

## Objectifs
- Appli GNOME native : GTK4 + libadwaita, thème clair/sombre du système, look des applis Fedora.
- Légère : viser 50–80 Mo de RAM fenêtre ouverte, démarrage en moins d'une seconde.
- Mêmes fonctions que la 0.2 Windows :
  - connexion UPEC ;
  - synchro manuelle et automatique ;
  - accueil ;
  - explorateur avec tri, tri naturel et couleurs par catégorie ;
  - recherche dans le texte des fichiers ;
  - devoirs avec statut ;
  - TD/TP, récents, favoris ;
  - fichiers personnels ;
  - paramètres ;
  - notifications.
- Livrée en un seul `.rpm` installable avec `sudo dnf install ./campus-manager-0.2.0-1.x86_64.rpm`, sans installer .NET à part.

## Non-objectifs
- Pas de Flatpak ni de publication sur Flathub (un seul utilisateur).
- Pas de widget de bureau : GNOME n'en a pas. Les devoirs proches passent par les notifications.
- Pas de raccourcis clavier globaux (peu fiables sous GNOME Wayland).
- Pas de version Ubuntu/Arch testée (ça marchera peut-être, mais on ne vise que Fedora récent, 42+).
- Pas de passage de la version Windows à GTK.

## Anti-objectifs (raté même si ça « marche »)
- Le moteur de synchro copié et modifié de son côté : deux moteurs qui divergent.
- Ton pote obligé de taper des commandes pour s'en servir au quotidien.
- Un mot de passe UPEC lu ou stocké par l'appli (comme sous Windows : seul le jeton, protégé).

## Contraintes
- Le code commun **est** `CampusManager.Core` (net10.0, déjà portable) : il est référencé, jamais copié.
- Développement sous Windows ; test sous **WSL + Fedora** sur ce PC (WSLg affiche les fenêtres Linux), puis un essai final chez le pote.
- Système de fichiers Linux sensible à la casse : la suite de tests du Core doit passer sous Fedora.
- Ne jamais mettre de nom ou d'e-mail personnel dans les fichiers publics.

## Approches envisagées
1. **C# + GTK4 via Gir.Core, Core réutilisé** — *choisie*. Le moteur et ses tests sont partagés avec Windows, et seule l'interface est neuve (~2 500 lignes estimées). RAM ~50–80 Mo.
2. Rust + gtk-rs. C'est la plus légère (~30–50 Mo), mais le moteur est à réécrire et deux moteurs divergeraient. Écartée.
3. Python + PyGObject. Simple, mais plus lourde, et le moteur est à réécrire. Écartée.

Décisions de l'utilisateur : GTK4 natif ; pour le PC d'un ami ; option 1 ; tests via WSL + Fedora.

## Conception

### Projets
- `src/CampusManager.Core` : inchangé, sauf corrections de portabilité (casse, séparateurs) couvertes par des tests.
- `src/CampusManager.Shared` *(nouveau, net10.0)* : ce qui n'est ni Core ni interface. On déplace `AppServices`, `NaturalComparer`, la partie logique d'`AutoSync` (quand synchroniser, quoi notifier), les formats et les couleurs de catégorie en texte hex. Les deux applis le référencent. La minuterie et l'affichage restent dans chaque appli.
- `src/CampusManager.Gnome` *(nouveau, net10.0, linux-x64)* : l'appli GTK.
- `packaging/fedora/` : fichier `.spec`, `.desktop`, icône, metainfo, script `build-rpm.sh`.

### Interface (GNOME HIG, libadwaita)
```
┌──────────────────────────┬─────────────────────────────────────────────┐
│ Campus Manager      [⟳]  │ Accueil            [🔍 Rechercher…]   [≡]    │
│ ──────────────────────── │                                             │
│  Accueil                 │  Prochains devoirs        │ Travail         │
│  Fichiers                │  • Rendu du TD#4  …       │ 4 non terminés  │
│  Devoirs                 │                           │                 │
│  TD / TP                 │  Dernières publications   │ Progression     │
│  Récents                 │  [PDF] r101_td8…  TD      │ ███████░ 14/18  │
│  Favoris                 │                                             │
│ MES MATIÈRES             │  Synchronisation · À classer                │
│  ▸ Semestre 1            │                                             │
│  ▸ Autres matières       │                                             │
└──────────────────────────┴─────────────────────────────────────────────┘
```
- `AdwApplicationWindow` + `AdwNavigationSplitView` : la barre latérale contient les pages puis les matières par semestre ; le contenu est à droite. Sur une fenêtre étroite, la barre latérale se replie.
- Barre d'en-tête : synchroniser, recherche, menu (Paramètres, À propos).
- Explorateur : `Gtk.ColumnView` avec tri par colonne et le même tri naturel ; une pastille de couleur par catégorie ; un panneau de détails avec aperçu de la 1ʳᵉ page des PDF ; un clic droit pour ouvrir, ouvrir le dossier, changer de catégorie, mettre en favori, statut fait/à faire.
- Paramètres : `AdwPreferencesWindow` avec dossier des cours, fréquence de synchro, notifications, démarrage avec la session, thème (système/clair/sombre) et déconnexion.

### Remplacements des parties Windows
| Windows | Fedora |
|---|---|
| WebView2 (connexion UPEC) | WebKitGTK 6 dans une fenêtre ; on intercepte `moodlemobile://token=…` (décision de navigation / schéma enregistré), même logique que `LoginWindow` |
| DPAPI (`TokenStore`) | Trousseau GNOME via libsecret (`secret-tool`/API) ; à défaut, fichier `0600` |
| Toasts Windows | `GNotification` (`Gio.Application.SendNotification`) |
| Aperçu PDF Windows.Data.Pdf | rendu de la 1ʳᵉ page via Poppler (`pdftoppm`, présent sur Fedora) mis en cache |
| Clé Run | `~/.config/autostart/campus-manager.desktop` avec `--hidden` |
| Mutex + pipe nommé (instance unique) | instance unique de `Gtk.Application` (D-Bus), ouverture d'une page via action |
| `%APPDATA%\Campus Manager` | `~/.local/share/campus-manager` (XDG), variable `CAMPUS_DATA_DIR` conservée |
| `Documents\Campus Manager` | dossier Documents XDG (`xdg-user-dir DOCUMENTS`) + `/Campus Manager` |
| Explorateur Windows | `Gtk.FileLauncher` / `xdg-open` |
| Widget | retiré (non-objectif) |

### Arrière-plan
Avec « démarrage avec la session », l'appli démarre cachée (`--hidden`) et synchronise à la fréquence choisie. Une notification signale les nouveaux documents, un devoir dû sous 24 h ou une session expirée. Fermer la fenêtre laisse tourner la synchro si l'option est active. Cliquer la notification rouvre la fenêtre. GNOME n'a pas d'icône de barre système, donc on ne s'en sert pas.

### Livraison
- `dotnet publish` autonome linux-x64, ReadyToRun. Pas de NativeAOT : Dapper génère du code à l'exécution, ce qui est incompatible.
- RPM installant dans `/opt/campus-manager`, lien `/usr/bin/campus-manager`, `.desktop` et icône.
- Dépendances RPM : `gtk4`, `libadwaita`, `webkitgtk6.0`, `libsecret`, `poppler-utils`.
- Construit dans WSL Fedora par `packaging/fedora/build-rpm.sh`.
- Mêmes numéros de version que Windows (0.2.0).
- Publication (demandée par l'utilisateur) : dépôt GitHub public à part `campus-manager-fedora`, avec une Release qui contient le .rpm. C'est un lien « non répertorié » à donner au pote.

### Vérification
- Tests xUnit du Core + Shared lancés **sous Fedora (WSL)** en plus de Windows.
- Lancement réel sous WSLg :
  - connexion UPEC ;
  - synchro réelle ;
  - chaque page ;
  - recherche ;
  - notification ;
  - autostart ;
  - mesure de la RAM (`ps -o rss`) et du temps de démarrage.
- La version Windows est re-testée (tests + `build.ps1`) après le déplacement vers `Shared`.

## Laissé au constructeur
- Découpage exact de `Shared` et des pages GTK.
- Interception du jeton dans WebKitGTK (décision de politique ou enregistrement du schéma `moodlemobile`).
- Version précise des paquets Gir.Core compatible .NET 10.
- Icônes (symboliques GNOME existantes de préférence).
