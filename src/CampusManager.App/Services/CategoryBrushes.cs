using System.Windows.Media;

namespace CampusManager.App.Services;

/// <summary>Pinceaux WPF tirés des couleurs de catégorie communes (<see cref="Fmt.CategoryColor"/>).</summary>
public static class FmtWpf
{
    static readonly Dictionary<string, (Brush Fg, Brush Bg)> Cache = new(StringComparer.OrdinalIgnoreCase);

    extension(Fmt)
    {
        /// <summary>Texte coloré + fond très léger de la même couleur (étiquettes).</summary>
        public static (Brush Fg, Brush Bg) CategoryBrushes(string category)
        {
            if (Cache.TryGetValue(category, out var b)) return b;
            var c = (Color)ColorConverter.ConvertFromString(Fmt.CategoryColor(category));
            var fg = new SolidColorBrush(c); fg.Freeze();
            var bg = new SolidColorBrush(Color.FromArgb(40, c.R, c.G, c.B)); bg.Freeze();
            return Cache[category] = (fg, bg);
        }
    }
}
