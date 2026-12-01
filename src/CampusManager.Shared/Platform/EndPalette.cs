using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CampusManager.Shared.Platform;

/// <summary>
/// Palette Material 3 générée par end4 / illogical-impulse depuis le fond d'écran
/// (<c>~/.local/state/quickshell/user/generated/colors.json</c>, clés en snake_case).
/// </summary>
public sealed partial class EndPalette
{
    readonly Dictionary<string, string> _colors;
    public bool Dark { get; }

    EndPalette(Dictionary<string, string> colors)
    {
        _colors = colors;
        Dark = Luminance(Get("background")) < 0.5;
    }

    /// <summary>Sans end4 : palette sombre à l'accent ocre, proche de celle d'end4-pC.</summary>
    public static EndPalette Default { get; } = new(new()
    {
        ["primary"] = "#e6c07b", ["on_primary"] = "#3f2e00", ["primary_container"] = "#5b4300", ["on_primary_container"] = "#ffdea6",
        ["secondary_container"] = "#4f4532", ["on_secondary_container"] = "#efe0c6",
        ["background"] = "#17130b", ["surface"] = "#17130b", ["surface_container_lowest"] = "#110e07",
        ["surface_container_low"] = "#1f1b13", ["surface_container"] = "#231f17", ["surface_container_high"] = "#2e2921",
        ["surface_container_highest"] = "#39342b", ["on_surface"] = "#ebe1d4", ["on_surface_variant"] = "#d0c5b4",
        ["outline"] = "#998f80", ["outline_variant"] = "#4d4639", ["error"] = "#ffb4ab", ["on_error"] = "#690005",
    });

    /// <summary>Variante claire de la palette par défaut.</summary>
    public static EndPalette DefaultLight { get; } = new(new()
    {
        ["primary"] = "#795900", ["on_primary"] = "#ffffff", ["primary_container"] = "#ffdea6", ["on_primary_container"] = "#261900",
        ["secondary_container"] = "#f6e0bb", ["on_secondary_container"] = "#251a04",
        ["background"] = "#fff8f2", ["surface"] = "#fff8f2", ["surface_container_lowest"] = "#ffffff",
        ["surface_container_low"] = "#fbf2e7", ["surface_container"] = "#f5ece1", ["surface_container_high"] = "#efe6dc",
        ["surface_container_highest"] = "#e9e1d6", ["on_surface"] = "#1f1b13", ["on_surface_variant"] = "#4d4639",
        ["outline"] = "#7f7667", ["outline_variant"] = "#d0c5b4", ["error"] = "#ba1a1a", ["on_error"] = "#ffffff",
    });

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();

    /// <summary>Couleur de ce rôle, ou celle de la palette par défaut s'il manque.</summary>
    public string Get(string key) =>
        _colors.TryGetValue(key, out var c) ? c : Default._colors.GetValueOrDefault(key, "#888888");

    /// <returns>null si le fichier est illisible (par exemple à moitié écrit pendant un changement de fond d'écran).</returns>
    public static EndPalette? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var colors = new Dictionary<string, string>();
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { } v && HexColor().IsMatch(v))
                    colors[p.Name] = v.ToLowerInvariant();
            return new EndPalette(colors);
        }
        catch (JsonException) { return null; }
    }

    public static string FilePath(Func<string, string?> env)
    {
        var state = env("XDG_STATE_HOME") is { Length: > 0 } s ? s
            : (env("HOME") is { Length: > 0 } h ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) + "/.local/state";
        return state.TrimEnd('/') + "/quickshell/user/generated/colors.json";
    }

    /// <summary>« rgba(r,g,b,a) » pour le CSS GTK.</summary>
    public static string Rgba(string hex, double alpha)
    {
        var (r, g, b) = Rgb(hex);
        return $"rgba({r},{g},{b},{alpha.ToString("0.##", CultureInfo.InvariantCulture)})";
    }

    static (int R, int G, int B) Rgb(string hex) =>
        (Convert.ToInt32(hex[1..3], 16), Convert.ToInt32(hex[3..5], 16), Convert.ToInt32(hex[5..7], 16));

    static double Luminance(string hex)
    {
        var (r, g, b) = Rgb(hex);
        return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;
    }
}
