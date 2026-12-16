using System.Globalization;
using System.Text;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Vehicles;

namespace ESeriesWiring.Tests;

public sealed class WireTests
{
    /// <summary>Draws made-up diagrams after the rules of the WDS.</summary>
    internal sealed class Pencil
    {
        readonly StringBuilder shapes = new(), texts = new();

        public Pencil Component(string code, double x, double y, double width = 200)
        {
            shapes.Append(Invariant($"""<path style="fill:#DFDFDF;stroke:none" d="M {x},{y} l {width},0 0,80 {-width},0 z"/>"""));
            return Code(code, x + width + 10, y + 30);
        }

        public Pencil Wire(double x, double from, double to) => Line(x, from, x, to, 14);

        public Pencil Line(double x1, double y1, double x2, double y2, double width)
        {
            shapes.Append(Invariant($"""<path style="fill:none;stroke:#000000;stroke-width:{width}" d="M {x1},{y1} L {x2},{y2}"/>"""));
            return this;
        }

        public Pencil Pin(double x, double y, string number, string? connector)
        {
            shapes.Append(Invariant($"""<path style="fill:none;stroke:#000000;stroke-width:5" d="M {x - 12},{y + 6} c 0,-16 24,-16 24,0"/>"""));
            Text(number, x - 50, y + 14);
            return connector == null ? this : Code(connector, x + 30, y + 14);
        }

        public Pencil Splice(double x, double y, string code, bool more)
        {
            shapes.Append(Invariant($"""<path style="fill:#000000;stroke:#000000;stroke-width:1" d="M {x - 7},{y} a 7,7 0 1 0 14,0 a 7,7 0 1 0 -14,0 z"/>"""));
            if (more)
            {
                Line(x, y, x + 60, y, 14);
                shapes.Append(Invariant($"""<path style="fill:#000000;stroke:#000000;stroke-width:1" d="M {x + 60},{y - 16} l 32,16 -32,16 z"/>"""));
            }
            return Code(code, x + 20, y - 20);
        }

        public Pencil Text(string text, double x, double y)
        {
            texts.Append(Invariant($"""<text class="t1"><tspan x="{x}" y="{y}">{System.Security.SecurityElement.Escape(text)}</tspan></text>"""));
            return this;
        }

        Pencil Code(string code, double x, double y)
        {
            texts.Append(Invariant($"""<text class="t1"><tspan x="{x}" y="{y}"><a xlink:href="javascript:locateTree('{code}');">{code}</a></tspan></text>"""));
            return this;
        }

        static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

        public override string ToString() => $"""
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 2000 2000"><style type="text/css">text.t1 {"{font-size:40;fill:#000000}"}</style>{shapes}{texts}</svg>
            """;
    }

    /// <summary>A fuse feeds a relay through a plug connection; beside it there is another wire.</summary>
    internal static Pencil FuseToRelay => new Pencil()
        .Component("F1", 100, 100).Pin(200, 190, "3", "X10")
        .Wire(200, 200, 400).Text("30<1", 220, 280).Text("2.5", 220, 320).Text("RT/GN", 220, 360)
        .Pin(200, 410, "7", "X20").Wire(200, 420, 790)
        .Pin(200, 800, "1", "X30").Component("K1", 100, 812)
        .Component("S1", 900, 100).Pin(1000, 190, "1", "X40").Wire(1000, 200, 500).Text("BR", 1020, 360)
        .Splice(1000, 500, "X900", more: true);

    /// <summary>The same plug connection and the same splice, with other components at them.</summary>
    internal static Pencil PlugToLamp => new Pencil()
        .Pin(300, 190, "7", "X20").Wire(300, 200, 490).Pin(300, 500, "2", "X50").Component("E7", 200, 512)
        .Component("A5", 900, 100).Pin(1000, 190, "8", "X60").Wire(1000, 200, 500).Text("BR", 1020, 360)
        .Splice(1000, 500, "X900", more: true)
        .Component("A6", 1500, 100).Pin(1600, 190, "7", "X70").Wire(1600, 200, 490).Pin(1600, 500, "7", "X71").Component("E8", 1500, 512);

    static WireMap Map(Pencil drawn) => WireMap.Of(SvgDiagramReader.Read(drawn.ToString()));

    static string[] Places(Wire wire) => wire.Stops.Select(s => $"{s.Kind} {s.Code} {s.Connector}/{s.Pin}{(s.Continues ? " >" : "")}").ToArray();

    [Fact]
    public void A_wire_goes_from_component_to_component_through_its_plug_connections()
    {
        var wire = Map(FuseToRelay).Wires[0];
        Assert.Equal(["Component F1 X10/3", "Connector  X20/7", "Component K1 X30/1"], Places(wire));
        Assert.Equal(new WireLabel("RT/GN", "2.5", "30<1"), Assert.Single(wire.Labels));
        Assert.Equal(["X10/3", "X20/7", "X30/1"], wire.Joints.Keys.Select(j => j.ToString()).Order());
    }

    [Fact]
    public void An_arrow_at_a_splice_says_that_there_is_more()
    {
        var wires = Map(FuseToRelay).Wires;
        Assert.Equal(2, wires.Count);
        Assert.Equal(["Component S1 X40/1", "Splice X900 / >"], Places(wires[1]));
        Assert.Equal("BR", Assert.Single(wires[1].Labels).Colours);
    }

    [Theory]
    [InlineData(200, 600, 5, 0)]
    [InlineData(210, 300, 20, 0)]
    [InlineData(985, 300, 20, 1)]
    [InlineData(600, 300, 20, -1)]
    public void The_wire_under_the_mouse(double x, double y, double reach, int expected)
    {
        var map = Map(FuseToRelay);
        Assert.Same(expected < 0 ? null : map.Wires[expected], map.WireAt(x, y, reach));
    }

    static string[] Painted(WireMap map) => map.Pieces.Select(p => $"{p.From.X:0},{p.From.Y:0} {p.To.X:0},{p.To.Y:0} {(p.Colours == null ? "-" : string.Join("/", p.Colours.Select(c => c.Code)))}").ToArray();

    [Fact]
    public void A_wire_has_its_colour_as_far_as_the_next_pin_or_splice() =>
        Assert.Equal(["200,200 200,400 RT/GN", "1000,200 1000,500 BR"], Painted(Map(FuseToRelay)));

    [Fact]
    public void A_wire_has_its_colour_around_corners_too()
    {
        var map = Map(new Pencil().Component("A1", 100, 100).Pin(200, 190, "1", "X1").Wire(200, 200, 600).Text("BL/SW", 220, 400).Line(200, 600, 900, 600, 14)
            .Wire(900, 600, 900).Pin(900, 910, "2", "X2").Component("A2", 800, 922));
        Assert.Equal(["200,200 200,600 BL/SW", "200,600 900,600 BL/SW", "900,600 900,900 BL/SW"], Painted(map));
        Assert.Equal([(false, true), (true, true), (true, false)], map.Pieces.Select(p => (p.CornerFrom, p.CornerTo)));
    }

    [Fact]
    public void One_line_through_a_splice_gets_the_colours_of_both_sides()
    {
        var map = Map(new Pencil().Component("A1", 100, 100).Pin(200, 190, "1", "X1").Wire(200, 200, 900).Text("RT", 220, 400).Splice(200, 550, "X9", more: false)
            .Text("GE", 220, 750).Pin(200, 910, "2", "X2").Component("A2", 100, 922));
        Assert.Equal(["200,200 200,550 RT", "200,550 200,900 GE"], Painted(map));
    }

    [Fact]
    public void Without_a_colour_the_diagram_stays_as_it_is() =>
        Assert.Empty(Map(new Pencil().Component("A1", 100, 100).Pin(200, 190, "1", "X1").Wire(200, 200, 500).Pin(200, 510, "2", "X2").Component("A2", 100, 522)).Pieces);

    [Fact]
    public void A_wire_is_found_again_at_the_same_pin_only()
    {
        var wires = Map(FuseToRelay).Wires;
        var other = Map(PlugToLamp);
        // X70 and X71 have a pin 7 too
        Assert.Equal(["Connector  X20/7", "Component E7 X50/2"], Places(other.Find(wires[0])!));
        Assert.Equal(["Component A5 X60/8", "Splice X900 / >"], Places(other.Find(wires[1])!));
        Assert.Null(Map(FuseToRelay).Find(other.Wires.Single(w => w.Stops.Any(s => s.Code == "E8"))));
    }

    [Fact]
    public void The_same_pin_with_another_colour_is_another_wire()
    {
        static Pencil Plug(string colour) => new Pencil().Component("A1", 100, 100).Pin(200, 190, "7", "X20").Wire(200, 200, 490).Text(colour, 220, 360).Pin(200, 500, "1", "X30").Component("K1", 100, 512);
        var wire = Map(Plug("RT/SW")).Wires.Single();
        Assert.NotNull(Map(Plug("RT/SW")).Find(wire));
        Assert.Null(Map(Plug("RT/BL")).Find(wire));
        Assert.NotNull(Map(Plug("RT/BL")).Find(wire, anyColour: true));
        // Not every wire has its colour written beside it
        Assert.NotNull(Map(Plug("15")).Find(wire));
    }

    [Fact]
    public void The_colour_counts_where_the_diagrams_meet()
    {
        // Behind the splice the wire has another colour, and only one of the diagrams writes the one in front of it
        static Pencil Drawn(string front, string behind) => new Pencil().Component("K1", 100, 100).Pin(200, 190, "7", "X10").Wire(200, 200, 500).Text("15", 220, 320).Text(front, 220, 360)
            .Splice(200, 500, "X900", more: true).Wire(200, 500, 790).Text("15", 220, 660).Text(behind, 220, 700).Pin(200, 800, "1", "X30").Component("E1", 100, 812);
        var wire = Map(Drawn("GN/SW", "GN/BR")).Wires.Single();
        Assert.Equal(["GN/SW"], wire.Joints[new("X10", "7")].Colours);
        Assert.Equal(["GN/BR", "GN/SW"], wire.Joints[new("X900", null)].Colours.Order());
        Assert.Equal(["GN/BR"], wire.Joints[new("X30", "1")].Colours);
        Assert.Equal("X900", string.Join(" ", Map(Drawn("GN/BR", "GE")).Wires.Single().SharedWith(wire)));
        Assert.Equal(3, Map(Drawn("", "GN/BR")).Wires.Single().SharedWith(wire).Count);
    }

    [Fact]
    public void A_diagram_without_wires_has_none()
    {
        var map = Map(new Pencil().Component("A1", 10, 10).Text("Fuel pump", 20, 20));
        Assert.Empty(map.Wires);
        Assert.Null(map.WireAt(10, 10, 1000));
    }

    [Fact]
    public void Follows_a_wire_into_the_other_diagrams_of_the_car()
    {
        using var wds = new MadeUpWds(("SPW1", "Fuse F1", FuseToRelay.ToString()), ("SPW2", "Lamp E7 (as of 2003_01)", PlugToLamp.ToString()));
        var library = wds.Build();
        var car = new CarCatalog(library, library.Models[0], null);
        var wire = Map(FuseToRelay).Wires[0];
        var found = Assert.Single(WireFollower.Follow(library, car, new(), "SPW1", wire));
        Assert.Equal(("SPW2", "X20/7", "E7"), (found.Node.DocKey, string.Join(" ", found.Through), string.Join(" ", found.LeadsTo)));
        // A diagram for later cars does not count for this one
        Assert.Empty(WireFollower.Follow(library, car, new() { BuildMonth = new DateOnly(2001, 5, 1) }, "SPW1", wire));
    }

    [Fact]
    public void Reads_all_kinds_of_path_commands()
    {
        var path = PathReader.Read("M 10,10 l 5,0 v 5 H 10 z m 1 1 L 20-5", null);
        Assert.Equal(2, path.Count);
        Assert.Equal([new(10, 10), new(15, 10), new(15, 15), new(10, 15), new(10, 10)], path[0]);
        Assert.Equal([new(11, 11), new(20, -5)], path[1]);
        var moved = PathReader.Read("M 1,1 c 0,1 1,2 2,2", [2, 0, 0, 2, 100, 0]).Single();
        Assert.Equal((new DiagramPoint(102, 2), new DiagramPoint(106, 6)), (moved[0], moved[^1]));
    }
}
