using Hermes.Server.Sandbox;

namespace Hermes.Server.Tests;

public sealed class ItemDispatchingPolicyTests
{
    [Fact]
    public void ComputePriority_DeadlineSooner_ShouldBeHigher()
    {
        const long sim = 1730000000000;

        var near = ItemDispatchingPolicy.ComputePriority(
            simTimeMs: sim,
            deadlineAtMs: sim + 30 * 60_000L,
            weightKg: 10,
            declaredValue: 1000,
            category: "relief");

        var far = ItemDispatchingPolicy.ComputePriority(
            simTimeMs: sim,
            deadlineAtMs: sim + 180 * 60_000L,
            weightKg: 10,
            declaredValue: 1000,
            category: "relief");

        Assert.True(near > far);
    }

    [Fact]
    public void ComputePriority_HigherValue_ShouldBeHigher()
    {
        const long sim = 1730000000000;
        const long deadline = sim + 120 * 60_000L;

        var low = ItemDispatchingPolicy.ComputePriority(sim, deadline, weightKg: 5, declaredValue: 300, category: "venue");
        var high = ItemDispatchingPolicy.ComputePriority(sim, deadline, weightKg: 5, declaredValue: 8000, category: "venue");

        Assert.True(high > low);
    }

    [Fact]
    public void ComputePriority_Result_ShouldBeClampedToRange()
    {
        const long sim = 1730000000000;

        var p1 = ItemDispatchingPolicy.ComputePriority(sim, sim - 1, weightKg: 9999, declaredValue: 9999999, category: "medical");
        Assert.InRange(p1, 1.0, 100.0);

        var p2 = ItemDispatchingPolicy.ComputePriority(sim, sim + 365L * 24 * 60 * 60_000, weightKg: 0, declaredValue: 0, category: "");
        Assert.InRange(p2, 1.0, 100.0);
    }

    [Fact]
    public void ChoosePlanType_AirOnly_WhenAllowed_Light_AndHighValueAndUrgent()
    {
        const long sim = 1730000000000;
        var plan = ItemDispatchingPolicy.ChoosePlanType(
            simTimeMs: sim,
            deadlineAtMs: sim + 40 * 60_000L,
            weightKg: 1.2,
            declaredValue: 8000,
            category: "medical",
            allowAir: true);

        Assert.Equal("AIR_ONLY", plan);
    }

    [Fact]
    public void ChoosePlanType_ShouldNotReturnAirOnly_WhenHighValueButNotUrgent()
    {
        const long sim = 1730000000000;
        var plan = ItemDispatchingPolicy.ChoosePlanType(
            simTimeMs: sim,
            deadlineAtMs: sim + 300 * 60_000L,
            weightKg: 1.2,
            declaredValue: 9000,
            category: "medical",
            allowAir: true);

        Assert.NotEqual("AIR_ONLY", plan);
    }

    [Fact]
    public void ChoosePlanType_ShouldNotReturnAirOnly_WhenTooHeavy()
    {
        const long sim = 1730000000000;
        var plan = ItemDispatchingPolicy.ChoosePlanType(
            simTimeMs: sim,
            deadlineAtMs: sim + 20 * 60_000L,
            weightKg: ItemDispatchingSettings.Default.MaxAirWeightKg + 0.1,
            declaredValue: 9000,
            category: "medical",
            allowAir: true);

        Assert.NotEqual("AIR_ONLY", plan);
    }

    [Fact]
    public void ChoosePlanType_Settings_ShouldAffectAirOnlyDecision()
    {
        const long sim = 1730000000000;
        var settings = new ItemDispatchingSettings(MaxAirWeightKg: 0.9, AirOnlyMinDeclaredValue: 8000, AirOnlyMinValueDensity: 2500);

        var plan = ItemDispatchingPolicy.ChoosePlanType(
            simTimeMs: sim,
            deadlineAtMs: sim + 20 * 60_000L,
            weightKg: 1.2,
            declaredValue: 9000,
            category: "medical",
            allowAir: true,
            settings: settings);

        Assert.NotEqual("AIR_ONLY", plan);
    }

    [Fact]
    public void ChoosePlanType_ShouldNotReturnAirOnly_WhenNotAllowed()
    {
        const long sim = 1730000000000;
        var plan = ItemDispatchingPolicy.ChoosePlanType(
            simTimeMs: sim,
            deadlineAtMs: sim + 40 * 60_000L,
            weightKg: 1.2,
            declaredValue: 8000,
            category: "medical",
            allowAir: false);

        Assert.NotEqual("AIR_ONLY", plan);
    }

    [Fact]
    public void ChoosePlanType_Fastest_WhenVeryUrgent()
    {
        const long sim = 1730000000000;
        var plan = ItemDispatchingPolicy.ChoosePlanType(
            simTimeMs: sim,
            deadlineAtMs: sim + 20 * 60_000L,
            weightKg: 12,
            declaredValue: 500,
            category: "relief",
            allowAir: false);

        Assert.Equal("FASTEST", plan);
    }

    [Fact]
    public void ChoosePlanType_Cheapest_WhenReliefBulkyLowValueAndNotUrgent()
    {
        const long sim = 1730000000000;
        var plan = ItemDispatchingPolicy.ChoosePlanType(
            simTimeMs: sim,
            deadlineAtMs: sim + 180 * 60_000L,
            weightKg: 25,
            declaredValue: 300,
            category: "relief",
            allowAir: false);

        Assert.Equal("CHEAPEST", plan);
    }

    [Fact]
    public void ChoosePlanType_Best_ForVenueByDefault()
    {
        const long sim = 1730000000000;
        var plan = ItemDispatchingPolicy.ChoosePlanType(
            simTimeMs: sim,
            deadlineAtMs: sim + 150 * 60_000L,
            weightKg: 12,
            declaredValue: 1500,
            category: "venue",
            allowAir: false);

        Assert.Equal("BEST", plan);
    }
}
