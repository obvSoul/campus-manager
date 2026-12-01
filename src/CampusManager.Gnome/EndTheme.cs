using System.Globalization;
using System.Text;
using CampusManager.Shared.Platform;

namespace CampusManager.Gnome;

/// <summary>
/// Style end4-pC : couleurs Material du fond d'écran (colors.json d'end4), cartes très arrondies, pilules,
/// fond de fenêtre translucide (Hyprland floute ce qu'il y a derrière). Le fichier est surveillé :
/// changer de fond d'écran change les couleurs de l'appli tout de suite.
/// </summary>
public sealed class EndTheme
{
    readonly AppServices _s;
    readonly Gtk.CssProvider _provider = Gtk.CssProvider.New();
    Gio.FileMonitor? _monitor;
    EndPalette _palette = EndPalette.Default;
    bool _hasEnd4;

    /// <summary>Les couleurs viennent bien d'end4 (fichier trouvé et lisible).</summary>
    public bool UsingEnd4 => _hasEnd4;

    public EndPalette Palette => _palette;
    public event Action? Changed;

    public EndTheme(AppServices s)
    {
        _s = s;
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, _provider, 700);
        var file = Gio.FileHelper.NewForPath(EndPalette.FilePath(Environment.GetEnvironmentVariable));
        try
        {
            _monitor = file.MonitorFile(Gio.FileMonitorFlags.None, null);
            _monitor.OnChanged += (_, e) =>
            {
                if (e.EventType is Gio.FileMonitorEvent.ChangesDoneHint or Gio.FileMonitorEvent.Created or Gio.FileMonitorEvent.Changed) Apply();
            };
        }
        catch { _monitor = null; } // pas de surveillance : couleurs relues au démarrage seulement
        Apply();
    }

    public bool FollowEnd4 => _s.Setting("followEnd4") != "0";
    /// <summary>Thème choisi quand on ne suit pas end4 : « dark » ou « light ».</summary>
    public string Theme => _s.Setting("gnomeTheme") is "light" ? "light" : "dark";
    public double Opacity =>
        double.TryParse(_s.Setting("uiOpacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out var o) ? Math.Clamp(o, 0.2, 1) : 0.78;

    /// <summary>Relit la palette et régénère la feuille de style.</summary>
    public void Apply()
    {
        var own = Theme == "light" ? EndPalette.DefaultLight : EndPalette.Default;
        var p = own;
        if (FollowEnd4 && File.Exists(EndPalette.FilePath(Environment.GetEnvironmentVariable)))
        {
            // Fichier illisible (à moitié écrit pendant un changement de fond d'écran) : on garde la palette en cours.
            var end = ReadEnd4();
            if (end != null) p = end;
            else if (_hasEnd4) return;
            _hasEnd4 = end != null;
        }
        else _hasEnd4 = false;
        _palette = p;
        Adw.StyleManager.GetDefault().SetColorScheme(p.Dark ? Adw.ColorScheme.ForceDark : Adw.ColorScheme.ForceLight);
        _provider.LoadFromString(Css(p, Opacity));
        Changed?.Invoke();
    }

    static EndPalette? ReadEnd4()
    {
        try
        {
            var path = EndPalette.FilePath(Environment.GetEnvironmentVariable);
            return File.Exists(path) ? EndPalette.Parse(File.ReadAllText(path)) : null;
        }
        catch { return null; }
    }

    static string Css(EndPalette p, double opacity)
    {
        string C(string k) => p.Get(k);
        string A(string k, double a) => EndPalette.Rgba(p.Get(k), a);
        var css = new StringBuilder();
        // Couleurs nommées de libadwaita : tous les widgets standard prennent la palette d'end4.
        foreach (var (name, value) in new[]
        {
            ("accent_bg_color", C("primary")), ("accent_fg_color", C("on_primary")), ("accent_color", C("primary")),
            ("destructive_bg_color", C("error")), ("destructive_fg_color", C("on_error")), ("destructive_color", C("error")),
            ("error_color", C("error")), ("error_bg_color", C("error")), ("error_fg_color", C("on_error")),
            ("window_bg_color", C("surface")), ("window_fg_color", C("on_surface")),
            ("view_bg_color", C("surface_container_low")), ("view_fg_color", C("on_surface")),
            ("headerbar_bg_color", "transparent"), ("headerbar_fg_color", C("on_surface")), ("headerbar_shade_color", "transparent"),
            ("sidebar_bg_color", "transparent"), ("sidebar_fg_color", C("on_surface")),
            ("card_bg_color", A("surface_container", 0.86)), ("card_fg_color", C("on_surface")), ("card_shade_color", "transparent"),
            ("dialog_bg_color", C("surface_container_low")), ("dialog_fg_color", C("on_surface")),
            ("popover_bg_color", C("surface_container_high")), ("popover_fg_color", C("on_surface")),
            ("thumbnail_bg_color", C("surface_container_high")), ("thumbnail_fg_color", C("on_surface")),
            ("borders", A("outline_variant", 0.6)),
        })
            css.Append($"@define-color {name} {value};\n");

        css.Append($$"""
            window.cm-window { background: transparent; }
            .cm-root { background-color: {{A("surface", opacity)}}; border-radius: 18px; color: {{C("on_surface")}}; }
            .cm-root.maximized { border-radius: 0; }
            .cm-header { padding: 10px 14px 6px 18px; }
            .cm-logo { background-color: {{C("primary")}}; color: {{C("on_primary")}}; border-radius: 12px; min-width: 32px; min-height: 32px; font-weight: 800; font-size: 15pt; }
            .cm-title { font-weight: 800; letter-spacing: 4px; font-size: 12pt; }
            .cm-tab { border-radius: 99px; padding: 6px 16px; font-weight: 600; background: transparent; color: {{C("on_surface_variant")}}; }
            .cm-tab:hover { background-color: {{A("on_surface", 0.08)}}; }
            .cm-tab:checked { background-color: {{C("secondary_container")}}; color: {{C("on_secondary_container")}}; }
            .cm-search { border-radius: 99px; background-color: {{A("surface_container_high", 0.9)}}; min-height: 38px; }
            .cm-icon-btn { border-radius: 99px; min-width: 38px; min-height: 38px; padding: 0; }
            .cm-panel { background-color: {{A("surface_container_low", 0.78)}}; border-radius: 22px; padding: 12px 8px; }
            .cm-panel-title { font-size: 9pt; font-weight: 700; letter-spacing: 1px; color: {{C("on_surface_variant")}}; margin: 0 10px 6px 10px; }
            .cm-tree row { border-radius: 14px; margin: 1px 2px; min-height: 30px; }
            .cm-tree row:selected { background-color: {{C("secondary_container")}}; color: {{C("on_secondary_container")}}; }
            .cm-sem { font-weight: 700; }
            .cm-cat-dot { min-width: 8px; min-height: 8px; border-radius: 99px; }
            .card, .boxed-list, list.boxed-list { border-radius: 22px; box-shadow: none; border: none; }
            .boxed-list > row:first-child { border-top-left-radius: 22px; border-top-right-radius: 22px; }
            .boxed-list > row:last-child { border-bottom-left-radius: 22px; border-bottom-right-radius: 22px; }
            button.pill, button.suggested-action, button.destructive-action { border-radius: 99px; }
            .cm-seg { background-color: {{A("surface_container_high", 0.9)}}; border-radius: 99px; padding: 3px; }
            .cm-seg button { border-radius: 99px; min-height: 28px; min-width: 34px; padding: 0 8px; background: transparent; }
            .cm-seg button:checked { background-color: {{C("secondary_container")}}; color: {{C("on_secondary_container")}}; }
            .cm-tile { border-radius: 20px; padding: 12px; background-color: {{A("surface_container", 0.86)}}; }
            .cm-tile:hover { background-color: {{A("surface_container_high", 0.95)}}; }
            .cm-tile.selected { background-color: {{C("secondary_container")}}; color: {{C("on_secondary_container")}}; }
            .cm-big-kind { font-size: 13pt; min-width: 64px; min-height: 64px; border-radius: 16px; }
            .cm-huge-kind { font-size: 17pt; min-width: 110px; min-height: 120px; border-radius: 18px; }
            """);
        return css.ToString();
    }
}
