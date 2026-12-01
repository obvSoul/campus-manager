using System.Text;
using CampusManager.Core.Db;
using CampusManager.Core.Library;
using CampusManager.Core.Sync;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

// Base de DÉMONSTRATION (faux cours, aucune donnée personnelle) pour les captures et les essais.
// Usage : dotnet run --project tools/CampusManager.DemoSeed -- <dossier de données> <dossier des cours>
if (args.Length != 2) { Console.Error.WriteLine("usage : DemoSeed <données> <cours>"); return 2; }
Directory.CreateDirectory(args[0]);
using var db = Db.Open(Path.Combine(args[0], "library.db"));
var lib = new Library(db, args[1]);
db.Execute("INSERT OR REPLACE INTO settings(key,value) VALUES('root',@r)", new { r = args[1] });
var rep = await SyncEngine.SyncAllAsync(new DemoMoodle(), db, lib, retryMs: 1);
Console.WriteLine($"démo : {rep.Courses} matières, {rep.Added} fichiers, {rep.Errors.Count} erreurs");
foreach (var e in rep.Errors) Console.WriteLine($"  erreur : {e}");
CampusManager.Core.Search.ContentIndex.IndexPending(db, lib);
return rep.Errors.Count == 0 ? 0 : 1;

/// <summary>Faux EPREL avec des matières de BUT informatique génériques.</summary>
sealed class DemoMoodle : IMoodleApi
{
    static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    readonly Dictionary<string, byte[]> _files = new();

    static readonly (long Id, string Name, string Code, (string Section, string[] Files)[] Content)[] Courses =
    [
        (1, "BUT INFO : R1.01 - Initiation au développement", "R1.01",
        [
            ("Cours magistraux", ["r101_cm1_introduction.pdf", "r101_cm2_variables.pdf", "r101_cm3_fonctions.pdf"]),
            ("Travaux dirigés", ["r101_td1_conditions.pdf", "r101_td2_boucles.pdf", "r101_td3_fonctions.pdf", "r101_td9_listes.pdf", "r101_td10_dictionnaires.pdf"]),
            ("Travaux pratiques", ["r101_tp1_premiers_pas.py", "r101_tp2_jeu_du_nombre.py"]),
            ("Corrections", ["r101_td1_corrige.pdf"]),
        ]),
        (2, "BUT INFO : R1.02 - Développement d'interfaces web", "R1.02",
        [
            ("Cours", ["r102_cm_html_css.pdf"]),
            ("TD", ["r102_td1_html.pdf", "r102_td2_flexbox.pdf"]),
            ("TP", ["r102_tp_portfolio.html"]),
        ]),
        (3, "BUT INFO : R1.03 - Introduction à l'architecture des ordinateurs", "R1.03",
        [
            ("Cours", ["r103_cm1_numeration.pdf", "r103_cm2_portes_logiques.pdf"]),
            ("Exercices", ["r103_exercices_binaire.pdf"]),
        ]),
        (4, "BUT INFO : R1.05 - Introduction aux bases de données", "R1.05",
        [
            ("Cours", ["r105_cm_modele_relationnel.pdf"]),
            ("TP", ["r105_tp1_requetes.sql", "northwind.sqlite3"]),
        ]),
        (5, "BUT INFO : Informations générales", "INFO",
        [
            ("Documents", ["emploi_du_temps.pdf", "reglement_des_etudes.pdf"]),
        ]),
    ];

    public Task<List<MoodleCourse>> CoursesAsync() =>
        Task.FromResult(Courses.Select(c => new MoodleCourse(c.Id, c.Name, c.Code)).ToList());

    public Task<List<CourseSection>> ContentsAsync(long courseId)
    {
        var c = Courses.First(x => x.Id == courseId);
        long mod = courseId * 100;
        var sections = c.Content.Select((s, i) => new CourseSection(courseId * 10 + i, s.Section,
            s.Files.Select(f =>
            {
                var bytes = Make(f, c.Name);
                _files[f] = bytes;
                return new CourseModule(++mod, Path.GetFileNameWithoutExtension(f).Replace('_', ' '), "resource",
                    Contents: [new("file", f, bytes.Length, $"https://demo/pluginfile.php/{mod}/{f}?forcedownload=1", Now - mod * 3600)],
                    Added: Now - (500 - mod % 100) * 3600);
            }).ToList())).ToList();
        return Task.FromResult(sections);
    }

    public Task<List<Assignment>> AssignmentsAsync(IReadOnlyList<long> courseIds) => Task.FromResult(new List<Assignment>
    {
        new(1, 901, 1, "Rendu du TD n°3", "<p>Déposer le fichier <b>td3.py</b>.</p>", Now + 20 * 3600, Now - 7 * 86400, Now),
        new(2, 902, 1, "Rendu du TP « jeu du nombre »", null, Now + 4 * 86400, Now - 3 * 86400, Now),
        new(3, 903, 2, "Portfolio : page d'accueil", null, Now + 12 * 86400, Now - 86400, Now),
        new(4, 904, 4, "TP requêtes SQL", null, Now - 2 * 86400, Now - 14 * 86400, Now),
        new(5, 905, 3, "Exercices de numération", null, 0, Now - 20 * 86400, Now),
    });

    public Task<byte[]> DownloadAsync(string fileurl) => Task.FromResult(_files[fileurl.Split('?')[0].Split('/')[^1]]);
    public Task<string?> SubmissionStatusAsync(long assignId) => Task.FromResult<string?>(assignId == 4 ? "submitted" : "new");
    public Task<List<ActionEvent>> ActionEventsAsync(long fromTime) => Task.FromResult(new List<ActionEvent>());

    static byte[] Make(string file, string course)
    {
        var title = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
        if (!file.EndsWith(".pdf")) return Encoding.UTF8.GetBytes($"-- {title}\n-- {course}\n");
        var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(Standard14Font.Helvetica);
        var bold = b.AddStandard14Font(Standard14Font.HelveticaBold);
        var p = b.AddPage(595, 842);
        p.AddText(Ascii(course), 11, new(56, 790), font);
        p.AddText(title.ToUpperInvariant(), 22, new(56, 740), bold);
        var lines = new[] { "Objectifs de la séance", "Exercice 1 : lire l'énoncé et proposer un algorithme.",
            "Exercice 2 : écrire la fonction puis la tester.", "Exercice 3 : comparer les deux boucles." };
        for (var i = 0; i < lines.Length; i++) p.AddText(Ascii(lines[i]), 12, new(56, 690 - i * 26), font);
        return b.Build();
    }

    // Les polices standard des PDF n'ont pas toutes les lettres accentuées.
    static string Ascii(string s) => new(s.Normalize(NormalizationForm.FormD)
        .Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
}
