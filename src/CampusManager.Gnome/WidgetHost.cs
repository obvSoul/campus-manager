using System.Diagnostics;
using CampusManager.Core.Queries;

namespace CampusManager.Gnome;

/// <summary>
/// Widget de bureau Linux : un petit widget Quickshell séparé (style end4-pC), lancé par l'appli
/// (<c>qs -p /usr/share/campus-manager/widget</c>). L'appli lui écrit <c>widget.json</c> (contenu + réglages)
/// à chaque changement et chaque minute ; il relit le fichier tout seul.
/// </summary>
public sealed class WidgetHost
{
    readonly GnomeApp _app;
    Process? _qs;

    AppServices S => _app.Services;

    public WidgetHost(GnomeApp app)
    {
        _app = app;
        S.DataChanged += () => GnomeApp.OnUi(Write);
        GLib.Functions.TimeoutAddSeconds(GLib.Constants.PRIORITY_DEFAULT, 60, () => { Write(); return true; });
    }

    public WidgetSettings Settings => WidgetSettings.FromJson(S.Setting("widget"));

    /// <summary>Dossier du widget : installé par le paquet, ou à côté de l'exécutable (développement).</summary>
    public static string? Dir =>
        new[] { Environment.GetEnvironmentVariable("CAMPUS_WIDGET_DIR"), "/usr/share/campus-manager/widget",
                Path.Combine(AppContext.BaseDirectory, "widget") }
            .FirstOrDefault(d => d != null && File.Exists(Path.Combine(d, "shell.qml")));

    static string? Quickshell =>
        new[] { "/usr/bin/qs", "/usr/bin/quickshell", "/usr/local/bin/qs" }.FirstOrDefault(File.Exists)
        ?? (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Select(p => Path.Combine(p, "qs")).FirstOrDefault(File.Exists);

    public bool Available => Quickshell != null && Dir != null;

    public void Update(Action<WidgetSettings> change)
    {
        var s = Settings;
        change(s);
        S.SetSetting("widget", s.ToJson());
        Write();
        if (s.Enabled) Start(); else Stop();
    }

    /// <summary>Au démarrage de l'appli : lance le widget s'il est activé (activé par défaut, comme sous Windows).</summary>
    public void Init()
    {
        Write();
        if (Settings.Enabled) Start();
    }

    public void Write()
    {
        try { WidgetFeed.Write(S.DataDir, Queries.WidgetData(S.Db, Fmt.Now()), Settings, Fmt.Now()); }
        catch (Exception e) { S.Log($"widget : {e.Message}"); }
    }

    public void Start()
    {
        if (_qs is { HasExited: false } || Quickshell is not { } qs || Dir is not { } dir) return;
        try
        {
            var psi = new ProcessStartInfo(qs) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add("-p"); psi.ArgumentList.Add(dir);
            psi.Environment["CAMPUS_WIDGET_DATA"] = WidgetFeed.FilePath(S.DataDir);
            psi.Environment["CAMPUS_EXE"] = File.Exists("/usr/bin/campus-manager") ? "/usr/bin/campus-manager" : Environment.ProcessPath ?? "campus-manager";
            _qs = Process.Start(psi);
            if (_qs != null)
            {
                // Sorties lues et jetées : sinon le tampon plein bloquerait Quickshell.
                _qs.OutputDataReceived += (_, _) => { };
                _qs.ErrorDataReceived += (_, _) => { };
                _qs.BeginOutputReadLine(); _qs.BeginErrorReadLine();
            }
            S.Log("widget : démarré");
        }
        catch (Exception e) { S.Log($"widget : impossible de lancer Quickshell ({e.Message})"); }
    }

    public void Stop()
    {
        try { if (_qs is { HasExited: false }) _qs.Kill(); } catch { /* déjà arrêté */ }
        _qs = null;
    }

    public void Restart() { Stop(); Start(); }
}
