using CampusManager.Shared.Platform;

namespace CampusManager.Tests;

public sealed class PdfThumbTests : IDisposable
{
    readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    string Pdf()
    {
        var p = _t.Combine("cours.pdf");
        File.WriteAllText(p, "%PDF-1.4");
        return p;
    }

    [Fact]
    public void ToolMissing_NullWithoutException() =>
        Assert.Null(PdfThumb.Render(Pdf(), _t.Combine("cache"), run: _ => throw new System.ComponentModel.Win32Exception("pdftoppm absent")));

    [Fact]
    public void ToolFails_Null() =>
        Assert.Null(PdfThumb.Render(Pdf(), _t.Combine("cache"), run: _ => 1));

    [Fact]
    public void Rendered_PngReturned_ThenCached()
    {
        var calls = 0;
        int Fake(string[] args)
        {
            calls++;
            Assert.Contains("-singlefile", args);
            File.WriteAllText(args[^1] + ".png", "PNG");
            return 0;
        }
        var pdf = Pdf();
        var png = PdfThumb.Render(pdf, _t.Combine("cache"), run: Fake);
        Assert.NotNull(png);
        Assert.Equal("PNG", File.ReadAllText(png!));
        Assert.Equal(png, PdfThumb.Render(pdf, _t.Combine("cache"), run: Fake));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void MissingPdf_Null() =>
        Assert.Null(PdfThumb.Render(_t.Combine("absent.pdf"), _t.Combine("cache"), run: _ => 0));
}
