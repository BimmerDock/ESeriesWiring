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
    [InlineData("Fuel pump (N52 engine) (as of 2005_09)", "Fuel pump", "N52 engine · as of 09/2005")]
    [InlineData("Fuel pump", "Fuel pump", "")]
    [InlineData("Pump (EKP) relay", "Pump (EKP) relay", "")]
    [InlineData("(all)", "(all)", "")]
    public void Splits_name_and_condition(string text, string name, string condition) =>
        Assert.Equal(new LeafName(name, condition), LeafName.Split(text));
}
