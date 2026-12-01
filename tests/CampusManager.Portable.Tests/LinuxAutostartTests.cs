using CampusManager.Shared.Platform;

namespace CampusManager.Tests;

public sealed class LinuxAutostartTests : IDisposable
{
    readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    string DesktopFile => _t.Combine("autostart", "campus-manager.desktop");

    [Fact]
    public void Enable_WritesDesktopEntryStartingHidden()
    {
        var a = new LinuxAutostart(_t.Path, "/usr/bin/campus-manager");
        a.Set(true);
        var text = File.ReadAllText(DesktopFile);
        Assert.Contains("Exec=/usr/bin/campus-manager --hidden", text);
        Assert.Contains("X-GNOME-Autostart-enabled=true", text);
        Assert.Contains("[Desktop Entry]", text);
        Assert.True(a.IsEnabled);
    }

    [Fact]
    public void Disable_RemovesDesktopEntry()
    {
        var a = new LinuxAutostart(_t.Path, "/usr/bin/campus-manager");
        a.Set(true);
        a.Set(false);
        Assert.False(File.Exists(DesktopFile));
        Assert.False(a.IsEnabled);
    }

    [Fact]
    public void PathWithSpaces_Quoted()
    {
        new LinuxAutostart(_t.Path, "/opt/Campus Manager/campus-manager").Set(true);
        Assert.Contains("Exec=\"/opt/Campus Manager/campus-manager\" --hidden", File.ReadAllText(DesktopFile));
    }
}
