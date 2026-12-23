using BimmerDock.Ista;
using ESeriesWiring.Core.Vehicles;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Tests;

public class VehicleTests
{
    static readonly VehicleFilter M54 = new() { Engine = "M54" };
    static readonly VehicleFilter March2001 = new() { BuildMonth = new DateOnly(2001, 3, 1) };
    static readonly VehicleFilter Lhd = new() { Steering = Steering.Left };
    static readonly VehicleFilter E90 = new() { Chassis = ["E90", "E91"] };

    public static TheoryData<string, VehicleFilter, bool> Conditions => new()
    {
        { "Fuel pump", M54, true },
        { "Fuel pump (M54 engine)", M54, true },
        { "Fuel pump (M47 engine)", M54, false },
        { "Fuel pump (M47 engine or M54 engine)", M54, true },
        { "Fuel pump (without M54 engine)", M54, false },
        { "Fuel pump (Diesel engine)", M54, false },
        { "Fuel pump (Petrol engine)", M54, true },
        // Both sides of the month of the change fit
        { "Lamp (up to 2001_03)", March2001, true },
        { "Lamp (as of 2001_03)", March2001, true },
        { "Lamp (up to 2001_02)", March2001, false },
        { "Lamp (as of 1998_09 up to 1999_09)", March2001, false },
        { "Lamp (Coupe as of 2001_09 or Saloon)", March2001, true },
        { "Wiper (left-hand drive)", Lhd, true },
        { "Wiper (right-hand drive)", Lhd, false },
        { "Wiper (without left-hand drive)", Lhd, false },
        { "Horn (3 Series_E90/E91/E92/E93)", E90, true },
        { "Horn (Z-Reihe_Z4-E89)", E90, false },
        // Not understood: never hidden
        { "Radio (with Harman/Kardon or something (else)", M54, true },
        { "Radio (S10 telephone)", M54, true },
    };

    [Theory, MemberData(nameof(Conditions))]
    public void Hides_only_what_is_surely_for_another_car(string name, VehicleFilter filter, bool shown) =>
        Assert.Equal(shown, LeafCondition.Applies(name, filter));

    [Fact]
    public void Finds_the_engines_in_a_name() =>
        Assert.Equal(["M57", "N52"], LeafCondition.EnginesIn("X (M57/TU2TOP engine or N52 engine) (S10)"));

    [Theory]
    [InlineData("S522")]
    [InlineData("!S522")]
    [InlineData("&(!S522,|(Ccicmr,Ccicr))")]
    [InlineData("|(&(Cses,S677),Eahm3p)")]
    public void A_need_survives_being_stored(string text) => Assert.Equal(text, Need.Parse(text).ToString());

    [Fact]
    public void Needs_are_simplified()
    {
        Need a = Need.Parse("S522"), not = Need.Parse("!S522"), b = Need.Parse("S536");
        Assert.Equal("&(S522,S536)", Need.AllOf([b, a, Need.None, a]).ToString());
        Assert.Same(Need.Impossible, Need.AllOf([a, b, Need.Impossible]));
        Assert.Same(Need.Impossible, Need.AllOf([a, b, not]));
        Assert.Same(Need.None, Need.AnyOf([a, b, not]));
        Assert.Same(Need.None, Need.AllOf([]));
        Assert.Same(Need.Impossible, Need.AnyOf([]));
        // With xenon light, or with xenon light and a heater
        Assert.Equal("S522", Need.AnyOf([a, Need.AllOf([a, b])]).ToString());
        foreach (string damaged in new[] { "", "!", "X1", "S", "S522)" })
            Assert.Throws<FormatException>(() => Need.Parse(damaged));
    }

    [Theory]
    [InlineData("522", false, null)]
    [InlineData("536", null, null)]
    [InlineData("", false, false)]
    public void A_need_is_met_or_not_or_unknown(string equipment, bool? halogen, bool? heater)
    {
        var has = OptionCodes.Parse(equipment);
        // The control units are never known; of the equipment in the middle case only that there is a heater
        bool? Ask(Need.One n) => n.Kind != NeedKind.Option || equipment == "536" && n.Code != "536" ? null : has.Contains(n.Code);
        Assert.Equal(equipment.Length == 0 ? true : halogen, Need.Parse("!S522").Evaluate(Ask));
        Assert.Equal(equipment == "522" ? false : heater, Need.Parse("&(S536,|(Cihka,Cihkr))").Evaluate(Ask));
    }

    [Fact]
    public void Option_codes_are_read_the_way_others_write_them() =>
        Assert.Equal(["205", "522", "6FL", "609", "XE3"], OptionCodes.Parse("S205A, $522; 6fl 0609 and the XE3, 522 pcs 12345"));

    [Theory]
    [InlineData("Fuel pump (N52 engine) (as of 2005_09)", "Fuel pump", "N52 engine · as of 09/2005")]
    [InlineData("Fuel pump", "Fuel pump", "")]
    [InlineData("Pump (EKP) relay", "Pump (EKP) relay", "")]
    [InlineData("(all)", "(all)", "")]
    public void Splits_name_and_condition(string text, string name, string condition) =>
        Assert.Equal(new LeafName(name, condition), LeafName.Split(text));
}
