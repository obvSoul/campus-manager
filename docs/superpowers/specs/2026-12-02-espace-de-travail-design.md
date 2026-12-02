# Espace de travail (TD / TP / SAÉ) — design

Date : 2026-12-02 · Appli : Campus Manager Windows (WPF, `src/CampusManager.App`) · Version : reste 0.2.3 (pas de changement de version sans demande).

## Pourquoi

Pour un TD, un TP ou une SAÉ, l'utilisateur crée des fichiers et des dossiers (code C/Python, SQL, HTML…) et doit souvent donner leur emplacement à un logiciel : ouvrir le dossier dans VS Code, indiquer à DBeaver où est une base `.sqlite`. Aujourd'hui il fait tout à la main dans l'Explorateur, et son travail finit mélangé aux sujets EPREL (ex. `R1.01…\TD\TD09\exo1.py` à côté des PDF).

## Objectifs

- Un **espace par TD/TP/SAÉ**, rangé à part des sujets, créé en un clic.
- Le **sujet à côté** du travail.
- Dans l'appli : **créer fichiers et dossiers, renommer, supprimer, ouvrir dans VS Code, copier le chemin**.
- Ce qui est créé **ailleurs** (dans VS Code, DBeaver…) apparaît tout seul.

## Non-objectifs

- Pas d'éditeur de code ni d'exécution dans l'appli (VS Code fait ça).
- Pas de dépôt sur EPREL, pas de Git.
- Pas de version Fedora.

## Anti-objectifs (échec même si « ça marche »)

- Toucher ou déplacer un sujet EPREL.
- Supprimer définitivement quoi que ce soit (toujours la corbeille Windows).
- Remélanger le travail et les sujets.

## Approches envisagées

- **A. Dossier « Mon travail » dans chaque matière + page dédiée** — retenue. Sujet et travail côte à côte, fichiers indexés (recherche, reprise automatique).
- B. Dossier séparé hors bibliothèque — écartée : pas de recherche, pas de lien sujet ↔ travail.
- C. Seulement des boutons en plus dans l'explorateur actuel — écartée : ne range rien, c'est le mélange actuel.

## Ce qui est décidé

**Emplacement.** `<racine>/<Semestre>/<Matière>/Mon travail/<Espace>/…` (ex. `R1.01 - Initiation au développement/Mon travail/TD09/`). Les fichiers sont indexés par `Library.AdoptUntracked` avec la catégorie « Mon travail » (sous-dossiers compris), donc trouvables par la recherche. Décision de l'utilisateur : le travail vit dans **son propre onglet** ; la catégorie « Mon travail » n'apparaît **pas** dans l'arbre des matières à gauche, ni dans les listes de fichiers des matières, de « Tous », « Récents » et « TD / TP » (seulement dans l'onglet « Mon travail » et dans les résultats de recherche). La synchro EPREL ne touche jamais ces fichiers (ils n'ont pas de ressource).

**Base.** Nouvelle table `workspaces(id, course_id, name, rel_dir, subject_file_id NULL, created_at)` (`CREATE TABLE IF NOT EXISTS`, aucune migration risquée). `subject_file_id` relie l'espace à son sujet ; NULL pour un espace créé sans sujet (SAÉ, projet perso).

**Créer un espace.**
- Depuis un sujet (menu clic droit d'un fichier et panneau de détails) : « Commencer ce travail ». Nom proposé tiré du sujet (`r101_td9_conditionsBoucles.pdf` → `TD09` si un numéro de TD/TP/SAÉ se reconnaît, sinon le nom du fichier sans extension), modifiable. Si un espace existe déjà pour ce sujet, on l'ouvre au lieu d'en créer un.
- Depuis la page « Mon travail » : « Nouvel espace » (choix de la matière + nom), sans sujet.

**Onglet « Mon travail ».** Nouvel onglet en haut (demandé par l'utilisateur). C'est le seul endroit où l'on voit et gère son travail.

**Onglets réduits (décision de l'utilisateur).** Barre du haut : **Accueil, Fichiers, Devoirs, Mon travail**. « TD / TP », « Récents » et « Favoris » ne sont plus des onglets : ce sont des filtres en haut de la page Fichiers (`[Tous] [TD / TP] [Récents] [Favoris]`), qui gardent exactement le contenu des anciens onglets. Les liens existants vers ces vues (accueil, widget, `--page=work|recent|favorites`) continuent de marcher et affichent Fichiers avec le bon filtre actif.
- Liste des espaces (récents d'abord), regroupés par matière, avec le nom du sujet lié.
- Un espace ouvert : en-tête (nom, matière, sujet avec bouton « Ouvrir le sujet »), barre d'actions du dossier courant, puis la liste des fichiers/dossiers avec fil d'Ariane (double-clic sur un dossier = y entrer).

```
Mon travail › R1.01 › TD09 › exo3
[+ Fichier] [+ Dossier] [Ouvrir dans VS Code] [Explorateur] [Copier le chemin]
  📁 data
  📄 exo3.py                 12 déc. 2026   2 Ko
Sujet : r101_td9_conditionsBoucles.pdf   [Ouvrir]
```

**Actions.**
- Dossier courant : nouveau fichier, nouveau dossier, ouvrir dans VS Code, ouvrir dans l'Explorateur, copier le chemin.
- Clic droit sur un élément : ouvrir, ouvrir dans VS Code, ouvrir avec…, copier le chemin, renommer, supprimer (corbeille). Dossier : mêmes actions.
- **Nouveau fichier** : nom + extension choisie (.py, .c, .h, .sql, .html, .css, .js, .md, .txt, ou libre). Fichier vide, sauf `.html` (squelette HTML5 minimal) et `.c` (`#include <stdio.h>` + `main`). Nom déjà pris → refus avec message (pas d'écrasement).
- **Éditeur** : VS Code uniquement (l'utilisateur n'utilise pas VSCodium, même s'il est installé). Cherché dans `%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe` (installé là chez l'utilisateur), puis `%ProgramFiles%\Microsoft VS Code\Code.exe`, puis `code` dans le PATH. Si absent, l'action est masquée. Libellé : « Ouvrir dans VS Code ».
- **Copier le chemin** : chemin Windows complet dans le presse-papiers + toast « Chemin copié ».
- Noms invalides pour Windows : nettoyés comme ailleurs dans l'appli (`Names.Sanitize`).

**Suivi en direct.** Un `FileSystemWatcher` sur l'espace ouvert (sous-dossiers compris) rafraîchit la liste (regroupement des événements ~300 ms) et lance `AdoptUntracked` : un fichier créé dans VS Code apparaît sans recharger.

**Correction liée.** `AdoptUntracked` doit reprendre un fichier recréé à un chemin marqué supprimé (`user_deleted=1`) : on remet la ligne à jour (`user_deleted=0`, taille, empreinte) au lieu de l'ignorer.

**Suppression.** Fichier : corbeille + `MarkDeleted`. Dossier : corbeille du dossier entier + `MarkDeleted` de tous les fichiers dessous. Supprimer un espace entier : confirmation, corbeille du dossier, ligne `workspaces` supprimée.

**Code.** Logique (création, liste, opérations, nom proposé) dans le cœur (`CampusManager.Core`, nouvelle classe `Workspaces`), testée dans `CampusManager.Portable.Tests` sur de vrais fichiers temporaires comme `LibraryTests`. L'interface dans `CampusManager.App` (nouvelle page, entrées de menu), en réutilisant `Shell`, `Dialogs`, les styles existants.

## Laissé au builder

- Mise en page exacte et icônes (rester dans le style actuel : panneaux en verre, `Row`, `Tab`).
- Tri de la liste (dossiers d'abord, puis nom) et colonnes affichées.
- Reconnaissance du numéro dans le nom du sujet (TD/TP/SAÉ + nombre).
