# Espace de travail (onglet « Mon travail ») Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Un onglet « Mon travail » avec un dossier par TD/TP/SAÉ, à part des sujets (fichiers, dossiers, VS Code, copier le chemin), et une barre d'onglets réduite.

**Architecture:** Logique disque + base dans le cœur (`CampusManager.Core.Workspaces`, testée sur fichiers temporaires). Interface WPF construite en code comme `AssignmentsPage`. Les fichiers de travail sont indexés par `Library.AdoptUntracked` (catégorie « Mon travail »), masqués partout sauf dans l'onglet et la recherche.

**Tech Stack:** .NET 10, C#, WPF, SQLite via `Db` (Dapper), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-02-espace-de-travail-design.md`

## Global Constraints

- Appli Windows seulement (`src/CampusManager.App`) ; ne pas toucher `src/CampusManager.Gnome`.
- Version **0.2.3** : livrer avec `installer\build.ps1 -Version 0.2.3`, jamais un autre numéro.
- Pas de commit sans demande de l'utilisateur.
- Jamais de suppression définitive (corbeille Windows) ; ne jamais toucher un sujet EPREL (`resource_id` non nul).
- Emplacement `<racine>/<Semestre>/<Matière>/Mon travail/<Espace>/…` ; catégorie en base `Mon travail`.
- VS Code uniquement, libellé « Ouvrir dans VS Code » : `%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe`, puis `%ProgramFiles%\Microsoft VS Code\Code.exe`, puis `code` dans le PATH ; absent → action masquée.
- Onglets : `Accueil, Fichiers, Devoirs, Mon travail` ; filtres Fichiers : `[Tous] [TD / TP] [Récents] [Favoris]`.

## Review Focus

- Fichier supprimé puis recréé au même nom → réapparaît (Task 1 `AdoptUntracked_RevivesFileRecreatedAfterDelete`).
- Nom déjà pris ou invalide (`a:b?`) → refus clair ou nom nettoyé, jamais d'écrasement (Task 2 `NewFile_RefusesExistingName`, `NewFile_SanitizesName`).
- Renommer un dossier avec des fichiers indexés → chemins en base suivis (Task 2 `Rename_Folder_UpdatesIndexedPaths`).
- Deux « Commencer ce travail » sur le même sujet → même espace (Task 2 `Create_ForSameSubject_ReturnsExisting`).
- « Mon travail » absent de l'arbre et de Tous/Récents/TD-TP, présent dans la recherche (Task 1 `Queries_HideWorkCategory_ExceptSearch`).

---

### Task 1: Cœur — catégorie masquée, fichiers recréés repris

**Files:** Modify `src/CampusManager.Core/Library/Library.cs`, `src/CampusManager.Core/Queries/Queries.cs` ; Create `src/CampusManager.Core/Workspaces/Workspaces.cs` ; Test `tests/CampusManager.Portable.Tests/LibraryTests.cs`, `tests/CampusManager.Portable.Tests/QueriesWorkTests.cs`

**Interfaces:** Produces `public static class WorkCategory { public const string Name = "Mon travail"; }` (namespace `CampusManager.Core.Workspaces`).

- [ ] **Step 1: Tests qui échouent**
  - `AdoptUntracked_RevivesFileRecreatedAfterDelete` : fichier adopté → `MarkDeleted` → réécrit → `AdoptUntracked() == 1`, ligne `user_deleted=0` avec nouvelles taille/empreinte, une seule ligne pour ce chemin.
  - `Queries_HideWorkCategory_ExceptSearch` : un fichier « TD » + un « Mon travail » `exo3.py` → `Tree` sans « Mon travail » ; `ListFiles` (vide, `Recent`, `CourseId`) = le TD seul ; `Search="exo3"` et `Category="Mon travail"` contiennent `exo3.py`.
- [ ] **Step 2:** `dotnet test tests/CampusManager.Portable.Tests` → ces tests FAIL.
- [ ] **Step 3: Implémenter.** `AdoptUntracked` : si le chemin trouvé correspond à une ligne `user_deleted=1`, la remettre à jour au lieu de l'ignorer. `ListFiles` : exclure la catégorie sauf `Search` non vide ou `Category == WorkCategory.Name`. `Tree` : exclure des compteurs. Même exclusion dans les fichiers récents de `Dashboard`/`WidgetData`.
- [ ] **Step 4:** `dotnet test tests/CampusManager.Portable.Tests` → tout PASS.

### Task 2: Cœur — classe `Workspaces`

**Files:** Modify `src/CampusManager.Core/Db/Schema.cs`, `src/CampusManager.Core/Workspaces/Workspaces.cs` ; Test `tests/CampusManager.Portable.Tests/WorkspacesTests.cs`

**Interfaces:**
- Table `workspaces(id INTEGER PRIMARY KEY, course_id INTEGER NOT NULL, name TEXT NOT NULL, rel_dir TEXT NOT NULL, subject_file_id INTEGER, created_at INTEGER NOT NULL)` (`CREATE TABLE IF NOT EXISTS`).
- `record Workspace(long Id, long CourseId, string Name, string RelDir, long? SubjectFileId, long CreatedAt)` ; `record WorkspaceItem(Workspace W, string Course, string Semester, string? SubjectName)`.
- `sealed class Workspaces(Db.Db db, Library.Library lib)` : `static string SuggestName(string subjectFileName)` · `Workspace Create(long courseId, string name, long? subjectFileId = null)` · `Workspace? ForSubject(long fileId)` · `Workspace Get(long id)` · `List<WorkspaceItem> List()` (récents d'abord) · `string Dir(Workspace w)` · `string NewFile(string dir, string name, string ext)` · `string NewFolder(string dir, string name)` · `string Rename(string absPath, string newName)` · `void Forget(string absPath)` · `void Remove(long id)`. Nom pris → `IOException("Un élément porte déjà ce nom")`.

- [ ] **Step 1: Tests qui échouent** (`WorkspacesTests`)
  - `SuggestName_FromSubject` : `r101_td9_conditionsBoucles.pdf`→`TD09`, `info-r106_td3.pdf`→`TD03`, `r105_tp5_groupementDeDonnees.pdf`→`TP05`, `Sujet SAE1.04.pdf`→`SAE1.04`, `enonce_final.pdf`→`enonce_final`.
  - `Create_MakesFolderUnderMonTravail` (`…/Programmation C/Mon travail/TD09` existe) · `Create_ForSameSubject_ReturnsExisting` · `Create_SameNameTwice_GetsSuffix` (`TD09 (2)`).
  - `NewFile_TemplatesAndEmpty` (`.c` contient `#include <stdio.h>` et `int main` ; `.html` contient `<!DOCTYPE html>` ; `.py` vide) · `NewFile_RefusesExistingName` · `NewFile_SanitizesName` (`a:b?`+`.py` → nom passé par `Names.Sanitize`) · `NewFolder_CreatesAndRefusesExisting`.
  - `Rename_Folder_UpdatesIndexedPaths` · `Forget_Folder_MarksAllBelowDeleted` · `List_RecentFirst_WithSubjectName`.
- [ ] **Step 2:** tests FAIL.
- [ ] **Step 3: Implémenter.** Après chaque création, `lib.AdoptUntracked()`. Modèle `.c` : `#include <stdio.h>` + `int main(void) { return 0; }` ; `.html` : squelette HTML5 (`<meta charset="utf-8">`, `<title>` = nom).
- [ ] **Step 4:** `dotnet test tests/CampusManager.Portable.Tests` → tout PASS.

### Task 3: Appli — onglets réduits et filtres de Fichiers

**Files:** Modify `src/CampusManager.App/Views/MainWindow.xaml.cs` (`NavItems`, activation des onglets, fil d'Ariane), `src/CampusManager.App/Views/FileBrowser.xaml(.cs)` (barre de filtres)

- [ ] **Step 1:** `NavItems` = `home/Accueil, all/Fichiers, assignments/Devoirs, mywork/Mon travail`. Pour les vues `all`, `work`, `recent`, `favorites` : l'onglet Fichiers est actif, et une barre `[Tous] [TD / TP] [Récents] [Favoris]` en haut de la page Fichiers active le bon filtre (clic = `Vm.Go("all"|"work"|"recent"|"favorites")`). `View.Parse` inchangé pour ces vues (les liens existants marchent).
- [ ] **Step 2:** `dotnet build CampusManager.sln -c Release` → réussi.

### Task 4: Appli — page « Mon travail » et actions Windows

**Files:** Create `src/CampusManager.App/Views/WorkspacePage.cs` ; Modify `src/CampusManager.App/Services/Shell.cs`, `src/CampusManager.App/ViewModels/MainViewModel.cs`, `src/CampusManager.App/Views/MainWindow.xaml.cs` (`ShowView`, fil d'Ariane), `src/CampusManager.Shared/AppServices.cs` (`public Workspaces Work { get; }`)

**Interfaces:**
- `Shell.VsCodePath()` (en cache) · `Shell.OpenInVsCode(string path)` → erreur ou null · `Shell.TrashFolder(string dir)`.
- `View` : vue `"mywork"` avec `long WorkspaceId = 0` (Parse `mywork` et `mywork/<id>`).
- `WorkspacePage(MainWindow w, long workspaceId) : UserControl, IReloadable` ; `0` = liste.

- [ ] **Step 1: Liste** des espaces par matière (récents d'abord, nom du sujet dessous) ; « Nouvel espace » (`PromptDialog.Choose` matière, `PromptDialog.Ask` nom) ; clic droit : VS Code, Explorateur, Copier le chemin, Supprimer l'espace… (`ConfirmDialog` → `TrashFolder` + `Remove`).
- [ ] **Step 2: Espace ouvert** : en-tête (nom, matière, « Sujet : … [Ouvrir] ») ; fil d'Ariane ; barre `+ Fichier` (nom + extension `.py .c .h .sql .html .css .js .md .txt` ou libre), `+ Dossier`, `Ouvrir dans VS Code`, `Explorateur`, `Copier le chemin` (toast « Chemin copié ») ; liste dossiers puis fichiers (nom, date, taille) ; double-clic dossier = entrer, fichier = `Shell.Open` ; clic droit : Ouvrir, Ouvrir dans VS Code, Ouvrir avec…, Copier le chemin, Renommer, Mettre à la corbeille… ; `IOException` → toast.
- [ ] **Step 3: Suivi en direct** : `FileSystemWatcher` (sous-dossiers) + `DispatcherTimer` 300 ms → `AdoptUntracked()` puis recharger ; libéré à `Unloaded`.
- [ ] **Step 4:** build Release réussi ; `dotnet test` tout PASS.

### Task 5: « Commencer ce travail » depuis un sujet, livraison

**Files:** Modify `src/CampusManager.App/Views/FileBrowser.xaml.cs` (`List_ContextMenuOpening`), `src/CampusManager.App/Views/DetailsPane.cs`

- [ ] **Step 1:** entrée « Commencer ce travail » (« Ouvrir mon travail » si `ForSubject` existe) pour un fichier d'une matière hors « Mon travail » ; nom `SuggestName` modifiable ; navigation vers l'espace. Même bouton `BtnGhost` dans `DetailsPane`.
- [ ] **Step 2:** `installer\build.ps1 -Version 0.2.3` ; fermer l'appli ; installer en silencieux (attendre seulement l'installateur) ; `ProductVersion` = 0.2.3.
- [ ] **Step 3: Vérification manuelle** : 4 onglets ; filtres de Fichiers ; espace TD09 depuis `r101_td9_conditionsBoucles.pdf` ; `exo1.py` + dossier `data` ; VS Code s'ouvre ; fichier créé dans VS Code apparaît ; supprimer/recréer `exo1.py` → réapparaît ; arbre sans « Mon travail » ; recherche « exo1 » le trouve.
