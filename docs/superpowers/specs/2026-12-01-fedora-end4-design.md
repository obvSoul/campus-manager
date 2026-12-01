# Campus Manager Fedora : style end4-pC, interface Windows, widget — conception

## Intention
Le pote est sous Fedora avec **Hyprland + end4-pC**, un fork Quickshell d'illogical-impulse au style Material 3 Expressive. L'appli GTK actuelle a le look GNOME standard, qui détonne sur ce bureau. On veut :
1. le **style d'end4-pC** : couleurs Material tirées du fond d'écran, cartes très arrondies, pilules, translucidité floutée par Hyprland ;
2. la **même interface que Windows** : onglets en haut, carte « Mes matières » à gauche, contenu et détails à droite ;
3. un **widget de bureau** dans l'esprit des widgets end4-pC ;
4. les **paramètres manquants** par rapport à Windows.

## Décisions de l'utilisateur
- Le bureau cible est Hyprland + end4-pC.
- Le widget est **séparé** : une petite config Quickshell à part, qui survit aux mises à jour d'end4-pC. Il n'est pas intégré dans les fichiers d'end4-pC.

## Approches
- **A. Garder GTK4 et le restyler en CSS** (choisie). C'est la même appli et le même moteur. Une feuille de style est générée depuis `~/.local/state/quickshell/user/generated/colors.json` (palette Material d'end4) et rechargée quand elle change. La disposition copie la fenêtre Windows.
- B. Réécrire l'interface en QML/Quickshell. Ce serait plus « end4 », mais il faudrait tout refaire, et le moteur C# devrait communiquer avec du QML. Écartée.
- C. Garder le look GNOME. C'est contraire à la demande. Écartée.

## Conception
### Fenêtre (comme Windows)
- Fenêtre sans barre GNOME :
  - en-tête maison avec le logo « C » et « C A M P U S   M A N A G E R » ;
  - **onglets en pilule** : Accueil, Fichiers, Devoirs, TD / TP, Récents, Favoris ;
  - recherche ;
  - boutons synchro, thème clair/sombre, paramètres, réduire, agrandir et fermer.
- La barre latérale devient une carte **« MES MATIÈRES »** :
  - semestres dépliables ;
  - matières, avec leurs catégories et leurs pastilles de couleur en dessous, comme sous Windows ;
  - un clic sur une catégorie filtre la matière.
- Contenu en cartes. Fichiers en **4 modes** comme Windows : liste, compacte, grille, grandes icônes. Le panneau de détails reste à droite.
- **Translucidité** : le fond de la fenêtre a une opacité réglable (20–100 %), et Hyprland floute ce qu'il y a derrière.

### Style end4
- `EndTheme` lit `colors.json` (clés Material : `primary`, `on_primary`, `surface`, `surface_container`, `surface_container_high`, `on_surface`, `on_surface_variant`, `outline_variant`, `secondary_container`…) et génère :
  - les couleurs nommées de libadwaita (`window_bg_color`, `accent_bg_color`, `card_bg_color`…) ;
  - les classes de l'appli.
- Le fichier est surveillé : quand on change de fond d'écran sous end4, l'appli change de couleurs tout de suite.
- Sans `colors.json` (pas end4), on garde une palette Material par défaut proche d'end4 (sombre, accent ocre).
- Formes : cartes arrondies à 20 px, pilules (onglets, étiquettes, boutons), police du système. Les couleurs de catégorie (Cours, TD, TP…) sont les mêmes que sous Windows.

### Widget (Quickshell séparé)
- Fichier `widget/shell.qml`, installé dans `/usr/share/campus-manager/widget/` et lancé par l'appli avec `qs -p /usr/share/campus-manager/widget` quand il est activé, puis arrêté quand il est désactivé.
- Fenêtre `PanelWindow` sur la couche *background* (sous les fenêtres, au niveau des widgets d'end4). Le coin et les marges se règlent dans l'appli.
- Contenu, comme le widget Windows, en cartes Material d'end4 :
  - devoirs à venir (urgence en couleur) ;
  - TD/TP récents ;
  - dernières publications ;
  - progression.

  Chaque section peut être activée ou non. Un clic ouvre l'appli sur la bonne page.
- Données : l'appli écrit `~/.local/share/campus-manager/widget.json` (contenu et réglages) après chaque changement et chaque minute. Le widget le surveille. Couleurs : le même `colors.json` d'end4.
- Le paquet .rpm met **Recommends: quickshell**, pas Requires : quickshell vient d'un COPR.

### Paramètres ajoutés (parité Windows)
- **Apparence** :
  - thème sombre ou clair ;
  - **opacité du fond** de la fenêtre ;
  - **couleurs d'end4 suivies** (oui/non).
- **Widget** :
  - activé ;
  - sections affichées ;
  - opacité du fond ;
  - coin et marges ;
  - masquer quand une fenêtre est en plein écran, si Hyprland le permet simplement ;
  - « Afficher maintenant ».
- **Fichiers** : mode d'affichage par défaut.
- Le reste existe déjà : synchro auto, notifications, démarrage avec la session, quitter.

### Vérification
- Tests xUnit :
  - lecture de `colors.json` et génération du CSS (clés manquantes, fichier absent) ;
  - écriture de `widget.json` ;
  - réglages du widget.
- La CI passe sur une **vraie session Wayland headless (sway)**, ce qui permet la couche layer-shell du widget, la translucidité et les captures avec `grim`. On y installe Quickshell depuis le COPR, on lance l'appli et le widget avec un `colors.json` d'exemple d'end4, et on capture.
- La version Windows reste verte.

## Laissé au constructeur
- Le choix exact entre une pilule Material et une couleur libadwaita pour chaque widget GTK.
- La gestion du plein écran pour le widget, s'il n'y a pas de moyen simple via Quickshell/Hyprland : à noter, sans le bricoler.
