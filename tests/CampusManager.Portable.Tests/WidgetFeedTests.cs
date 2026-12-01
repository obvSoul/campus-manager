using System.Text.Json;
using CampusManager.Core.Queries;
using CampusManager.Shared;

namespace CampusManager.Tests;

public sealed class WidgetFeedTests : IDisposable
{
    readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    static WidgetData Data() => new(
        [new(1, "Rendu du TD n°3", "R1.01 - Dev", 1, null, Now + 3600 * 5, null, "todo", false, 0, null, false, false)],
        [new(2, "td1.pdf", "pdf", "TD", 1, "R1.01 - Dev", "Semestre 1", 10, Now, false, false, false, "a/td1.pdf")],
        [new(3, "cm1.pdf", "pdf", "Cours", 1, "R1.01 - Dev", "Semestre 1", 10, Now, false, false, false, "a/cm1.pdf")],
        new(3, 4, 1), Now - 60);

    JsonElement Read() => JsonDocument.Parse(File.ReadAllText(_t.Combine("widget.json"))).RootElement;

    [Fact]
    public void Written_ReadableJson_NoTempLeft()
    {
        WidgetFeed.Write(_t.Path, Data(), new WidgetSettings(), Now);
        var j = Read();
        Assert.Equal("Rendu du TD n°3", j.GetProperty("assignments")[0].GetProperty("name").GetString());
        Assert.Equal("24h", j.GetProperty("assignments")[0].GetProperty("urgency").GetString());
        Assert.Equal("Dans 5 h", j.GetProperty("assignments")[0].GetProperty("left").GetString());
        Assert.Equal("TD", j.GetProperty("work")[0].GetProperty("category").GetString());
        Assert.Equal(Fmt.CategoryColor("TD"), j.GetProperty("work")[0].GetProperty("color").GetString());
        Assert.Equal(3, j.GetProperty("progress").GetProperty("done").GetInt32());
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp"));
    }

    [Fact]
    public void DisabledSection_Empty()
    {
        var s = new WidgetSettings();
        s.Sections.Recent = false;
        WidgetFeed.Write(_t.Path, Data(), s, Now);
        Assert.Equal(0, Read().GetProperty("recent").GetArrayLength());
        Assert.False(Read().GetProperty("settings").GetProperty("sections").GetProperty("recent").GetBoolean());
    }

    [Fact]
    public void Settings_CornerAndMarginExported()
    {
        var s = new WidgetSettings { Corner = "bottom-left", Margin = 40, Opacity = 0.6 };
        WidgetFeed.Write(_t.Path, Data(), s, Now);
        var j = Read().GetProperty("settings");
        Assert.Equal("bottom-left", j.GetProperty("corner").GetString());
        Assert.Equal(40, j.GetProperty("margin").GetInt32());
        Assert.Equal(0.6, j.GetProperty("opacity").GetDouble());
    }

    [Fact]
    public void WidgetSettings_NewFieldsRoundTrip_OldJsonGetsDefaults()
    {
        var s = WidgetSettings.FromJson(new WidgetSettings { Corner = "top-left", Margin = 12 }.ToJson());
        Assert.Equal(("top-left", 12), (s.Corner, s.Margin));
        var old = WidgetSettings.FromJson("""{"enabled":true,"opacity":0.5}""");
        Assert.Equal(("top-right", 24), (old.Corner, old.Margin));
        Assert.Equal(("top-right", 0), (WidgetSettings.FromJson("""{"corner":"milieu","margin":-5}""").Corner, WidgetSettings.FromJson("""{"margin":-5}""").Margin));
    }
}
