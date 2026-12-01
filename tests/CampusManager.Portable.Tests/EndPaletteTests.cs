using CampusManager.Shared.Platform;

namespace CampusManager.Tests;

public class EndPaletteTests
{
    [Fact]
    public void FullFile_ColorsRead()
    {
        var p = EndPalette.Parse("""{ "primary": "#ffb4a8", "background": "#1a1110", "surface_container": "#271d1c", "on_surface": "#f1dfdc" }""");
        Assert.NotNull(p);
        Assert.Equal("#ffb4a8", p!.Get("primary"));
        Assert.Equal("#271d1c", p.Get("surface_container"));
        Assert.True(p.Dark);
    }

    [Fact]
    public void MissingKey_FallsBackToDefault() =>
        Assert.Equal(EndPalette.Default.Get("outline_variant"), EndPalette.Parse("""{ "primary": "#ffb4a8" }""")!.Get("outline_variant"));

    [Fact]
    public void BrokenFile_Null()
    {
        Assert.Null(EndPalette.Parse("{ \"primary\": \"#ff"));   // fichier à moitié écrit
        Assert.Null(EndPalette.Parse(""));
        Assert.Null(EndPalette.Parse("[1,2]"));
    }

    [Fact]
    public void LightBackground_NotDark() =>
        Assert.False(EndPalette.Parse("""{ "background": "#f8f9fb" }""")!.Dark);

    [Fact]
    public void NonColorValues_Ignored() =>
        Assert.Equal(EndPalette.Default.Get("primary"), EndPalette.Parse("""{ "primary": "rouge", "darkmode": true }""")!.Get("primary"));

    [Fact]
    public void FilePath_FollowsXdgState()
    {
        Assert.Equal("/s/quickshell/user/generated/colors.json", EndPalette.FilePath(k => k == "XDG_STATE_HOME" ? "/s" : null));
        Assert.Equal("/home/a/.local/state/quickshell/user/generated/colors.json", EndPalette.FilePath(k => k == "HOME" ? "/home/a" : null));
    }

    [Fact]
    public void Rgba_FromHexAndAlpha() =>
        Assert.Equal("rgba(26,17,16,0.72)", EndPalette.Rgba("#1a1110", 0.72));
}
