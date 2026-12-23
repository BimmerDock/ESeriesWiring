using BimmerDock.Ista;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Library;

namespace ESeriesWiring.Tests;

public sealed class PinListTests
{
    static PinList ListOf(string code, params (string Name, WireTests.Pencil Drawn)[] diagrams)
    {
        using var wds = new MadeUpWds(diagrams.Select((d, i) => ($"SP_L{i}", d.Name, d.Drawn.ToString())).ToArray());
        var library = wds.Build();
        return PinList.Of(library, new CarCatalog(library, library.Models[0], null), new VehicleFilter(), code, CancellationToken.None);
    }

    [Fact]
    public void A_pin_has_its_wire_and_where_that_goes()
    {
        var list = ListOf("K1", ("Relay", WireTests.FuseToRelay), ("Lamp", WireTests.PlugToLamp));
        var row = Assert.Single(list.Rows);
        Assert.Equal(("X30", "1", "RT/GN", "2.5", "30<1"), (row.Connector, row.Pin, row.Colours, Assert.Single(row.Squares), Assert.Single(row.Signals)));
        Assert.Equal(new PinTarget(WireStopKind.Component, "F1", "X10", "3"), Assert.Single(row.Targets));
        Assert.Equal(new PinTarget(WireStopKind.Connector, null, "X20", "7"), Assert.Single(row.Through));
        Assert.Equal(["F1"], row.Fuses);
        Assert.Equal(["Relay"], list.Diagrams.Select(d => d.Name));
    }

    [Fact]
    public void Behind_a_splice_is_only_what_is_connected_to_it()
    {
        var drawn = new WireTests.Pencil().Component("A5", 100, 100).Pin(200, 190, "8", "X60").Wire(200, 200, 900).Text("BR", 220, 360).Splice(200, 550, "X900", more: false)
            .Pin(200, 910, "2", "X2").Component("E1", 100, 922);
        var row = Assert.Single(ListOf("A5", ("Light", drawn)).Rows);
        Assert.Equal(new PinTarget(WireStopKind.Splice, "X900", null, null), Assert.Single(row.Targets));
        Assert.Equal(new PinTarget(WireStopKind.Component, "E1", "X2", "2"), Assert.Single(row.Beyond));
        Assert.Empty(row.Fuses);
    }

    static WireTests.Pencil Plug(string? colour, string to) => new WireTests.Pencil().Component("A5", 100, 100).Pin(200, 190, "7", "X20").Wire(200, 200, 490).Text(colour ?? "", 220, 360)
        .Pin(200, 500, "1", "X30").Component(to, 100, 512);

    [Fact]
    public void Diagrams_that_say_the_same_give_one_line_and_another_colour_a_second_one()
    {
        var rows = ListOf("A5", ("One", Plug("RT", "K1")), ("Two", Plug("RT", "K1")), ("Three", Plug("GE", "K2")), ("Four", Plug(null, "K1"))).Rows;
        Assert.Equal(["RT", "GE"], rows.Select(r => r.Colours));
        Assert.Equal([2, 1], rows.Select(r => r.Diagrams.Count));
        Assert.Equal(["K1", "K2"], rows.Select(r => Assert.Single(r.Targets).Code));

        // With one colour only, the diagram without it belongs to it
        Assert.Equal(2, Assert.Single(ListOf("A5", ("One", Plug("RT", "K1")), ("Four", Plug(null, "K1"))).Rows).Diagrams.Count);
    }

    [Fact]
    public void The_ground_is_no_fuse()
    {
        var drawn = new WireTests.Pencil().Component("A5", 100, 100).Pin(200, 190, "7", "X20").Wire(200, 200, 490).Text("31E<1", 220, 280).Text("BR/SW", 220, 360)
            .Pin(200, 500, "1", "X30").Component("K1", 100, 512);
        var row = Assert.Single(ListOf("A5", ("Ground", drawn)).Rows);
        Assert.Equal("31E<1", Assert.Single(row.Signals));
        Assert.Empty(row.Fuses);
    }

    static DocRow Row(bool header, params string[] cells) => new(cells.Select(c => new DocCell([new DocParagraph([new DocInline(c)])], header, 1, 1)).ToList());

    [Fact]
    public void The_pin_assignment_tells_what_a_pin_is_for()
    {
        var page = new WdsDocument
        {
            Blocks =
            [
                new DocHeading(1, "A5 Unit"),
                new DocTable([], [Row(true, "Number", "X-pin, colour", "Description"), Row(false, "X12", "54-pin, black", "Unit")]),
                new DocHeading(2, "Pin assignments at plug connector X12"),
                new DocTable([], [Row(true, "Pin", "Type", "Description /\nSignal type", "Connection /\nMeasuring notes"), Row(false, "1", "A", "Left  light", "Fuse F7"), Row(false, "2", "", "Not used", "")]),
            ],
        };
        var (pins, connectors) = (new List<PinList.Described>(), new Dictionary<string, string>());
        PinList.ReadPinout(page, pins, connectors);
        Assert.Equal([new PinList.Described("X12", "1", "Left light", "Fuse F7")], pins);
        Assert.Equal("54-pin, black", connectors["X12"]);
    }

    [Fact]
    public void Numbers_are_in_their_natural_order() =>
        Assert.Equal(["X9", "X12", "X12a", "X100"], new[] { "X100", "X12a", "X12", "X9" }.Order(PinList.NaturalOrder.Instance));
}
