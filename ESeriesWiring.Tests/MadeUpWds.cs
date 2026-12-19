using System.IO.Compression;
using System.Text;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Tests;

/// <summary>
/// Two tiny WDS editions on disk, in the file formats of the real one but with made-up content: no BMW data belongs into
/// the repository.
/// </summary>
public sealed class MadeUpWds : IDisposable
{
    static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    readonly string car;

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "ESeriesWiring.Tests." + Guid.NewGuid().ToString("N"));

    public string LibraryFile => Path.Combine(Folder, "out", "test.wdslib");

    public MadeUpWds() : this([])
    {
    }

    /// <param name="more">Diagrams that only the newer edition has.</param>
    public MadeUpWds(params (string Key, string Name, string Svg)[] more) : this("e99", more)
    {
    }

    /// <param name="car">The folder of the only car: e99.</param>
    public MadeUpWds(string car, params (string Key, string Name, string Svg)[] more)
    {
        this.car = car;
        Write("12", "09/2007", leaves: """
            <leaf name="Fuel pump (M54 engine up to 2002_09)" link="../svg/sp/SP1.htm" image="11"/>
            <leaf name="Fuel pump (M47 engine)" link="../svg/sp/SP2.htm" image="11"/>
            <leaf name="Ashtray lamp" link="../svg/sp/SP_OLD.htm" image="11"/>
            """, diagrams: [("SP1", Svg("A1", "BR/SW")), ("SP2", Svg("M2", "RT")), ("SP_OLD", Svg("A1", "GE"))], pin: "Ground");
        Write("15", "03/2009", leaves: string.Concat(more.Select(d => $"""<leaf name="{d.Name}" link="../svg/sp/wrapper.htm?file={d.Key}.htm" image="11"/>""")) + """
            <leaf name="Fuel pump (M54 engine up to 2002_09)" link="../svg/sp/wrapper.htm?file=SP1.htm" image="11"/>
            <leaf name="Fuel pump (M47 engine)" link="../svg/sp/wrapper.htm?file=SP2.htm" image="11"/>
            <folder name="Night vision"><leaf name="SP_GONE" link="../svg/sp/wrapper.htm?file=SP_GONE.htm" image="11"/></folder>
            """, diagrams: [("SP1", Svg("A1", "BR/GE")), ("SP2", Svg("M2", "RT")), .. more.Select(d => (d.Key, d.Svg))], pin: "Ground");
    }

    public IReadOnlyList<WdsSource> Sources => WdsSource.Find(Folder);

    public WiringLibrary Build()
    {
        LibraryBuilder.Build(LibraryFile, Sources, null, keep: false, null, CancellationToken.None);
        return WiringLibrary.Open(LibraryFile);
    }

    public static string Svg(string code, string wire) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="10 20 400 300">
        <title>Test</title>
        <style type="text/css">text.t1 {"{font-size:31;fill:#000000}"} path.stroke8 {"{fill:none;stroke:#000000;stroke-width:8 }"}</style>
        <g id="gid">
        <path style="fill:#DFDFDF;stroke:none" d="M 50,50 l 100,0 0,-20 z"></path>
        <path class="stroke8" d="M 50,50 l 14,0 m 18,0 l 29,0"></path>
        <text class="t3"><tspan x="60" y="70">.</tspan></text>
        <text class="t2"><tspan x="60" y="90"><a xmlns:xlink="http://www.w3.org/1999/xlink" xlink:href="javascript:locateTree('{code}');">{code}</a></tspan></text>
        <text class="t1"><tspan x="60" y="120">{wire}</tspan></text>
        </g></svg>
        """;

    void Write(string version, string date, string leaves, (string Name, string Svg)[] diagrams, string pin)
    {
        string release = Path.Combine(Folder, "WDS" + version, "release"), us = Path.Combine(release, "us");
        foreach (string folder in new[] { Path.Combine(us, car, "tree"), Path.Combine(us, "svg", "sp"), Path.Combine(us, "zinfo"), Path.Combine(us, "pics"), Path.Combine(release, "zi_images") })
            Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(release, "version.js"), $"var appver = \"{version}.0\";\nvar cdver = \"CD1\";\nvar datever = \"{date}\";\n");
        File.WriteAllText(Path.Combine(us, "us_main.htm"), $"""<a class="select" href="{car}/index.htm" target="_top">3&nbsp;{car.ToUpperInvariant()} 09/98 - 03/05<br><img border="0" src="pics/{car}.png"></a>""");
        File.WriteAllText(Path.Combine(us, car, "index.htm"), "<frame name='navi' src='navi.htm'>");
        File.WriteAllBytes(Path.Combine(us, "pics", car + ".png"), Png);
        File.WriteAllBytes(Path.Combine(release, "zi_images", "pic1.png"), Png);
        Directory.CreateDirectory(Path.Combine(us, "images", "symbols"));
        foreach (string symbol in new[] { "symbol01", "symbol09", "wc_blue" })
            File.WriteAllBytes(Path.Combine(us, "images", "symbols", symbol + ".gif"), [.. Png, (byte)symbol[^1]]);
        File.WriteAllText(Path.Combine(us, car, "symbols.htm"), """
            <html><body><h2>Symbols</h2><hr><table>
            <tr><td><img src="../images/symbols/symbol09.gif" width="1"></td><td><b>(1)</b>&nbsp;One<br><br><b>(2)</b>&nbsp;Two</td></tr>
            <tr><td><img src="../images/symbols/symbol01.gif" width="1"></td><td>&nbsp;<br>A
              box</td></tr><tr><td><hr></td></tr>
            <tr><td><img src="../images/symbols/wc_blue.gif"></td><td>BL</td><td>Blue</td></tr>
            <tr><td><img src="../images/symbols/symbol77.gif"></td><td>Without a picture</td></tr></table><hr>Version</body></html>
            """);
        foreach (var (name, svg) in diagrams)
        {
            using var gzip = new GZipStream(File.Create(Path.Combine(us, "svg", "sp", name + ".svgz")), CompressionLevel.Fastest);
            gzip.Write(Encoding.UTF8.GetBytes(svg));
        }
        File.WriteAllText(Path.Combine(us, "zinfo", "E99_PA1.htm"), $"""
            <html><head><title>x</title><meta name="DiagnosisDocument" content="Pinassignments"></head><body>
            <h1>A1 Test unit</h1>
            <table><tr><th>Pin</th><th>Description</th></tr><tr><td>1</td><td>{pin}</td></tr></table>
            <img src="../../zi_images/pic1.png"></body></html>
            """);
        using var zip = ZipFile.Open(Path.Combine(us, car, "tree", "files.zip"), ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("tree.xml").Open());
        writer.Write($"""
            <root name="E99">
              <folder name="Drive">{leaves}</folder>
              <folder name="Components">
                <folder name="A1 Test unit" id="A1"><leaf name="A1 Test unit" link="../zinfo/E99_PA1.htm" image="17"/></folder>
                <folder name="M2 Fuel pump motor" id="M2"><leaf name="M2 Fuel pump motor" link="../svg/sp/SP2.htm" image="11"/></folder>
              </folder>
            </root>
            """);
    }

    public void Dispose()
    {
        WiringLibrary.ReleaseFiles();
        Directory.Delete(Folder, recursive: true);
    }
}
