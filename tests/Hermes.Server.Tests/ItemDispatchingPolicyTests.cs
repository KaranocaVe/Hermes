using Hermes.Server.Sandbox;

namespace Hermes.Server.Tests
{
    /// <summary>
    /// Item 调度策略（优先级与 planType 选择）的单元测试。
    /// </summary>
    public sealed class ItemDispatchingPolicyTests
    {
        [Fact]
        public void ComputePriority_DeadlineSooner_ShouldBeHigher()
        {
            const long sim = 1730000000000;

            double near = ItemDispatchingPolicy.ComputePriority(
                sim,
                sim + 30 * 60_000L,
                10,
                1000,
                "relief");

            double far = ItemDispatchingPolicy.ComputePriority(
                sim,
                sim + 180 * 60_000L,
                10,
                1000,
                "relief");

            Assert.True(near > far);
        }

        [Fact]
        public void ComputePriority_HigherValue_ShouldBeHigher()
        {
            const long sim = 1730000000000;
            const long deadline = sim + 120 * 60_000L;

            double low = ItemDispatchingPolicy.ComputePriority(sim, deadline, 5, 300, "venue");
            double high = ItemDispatchingPolicy.ComputePriority(sim, deadline, 5, 8000, "venue");

            Assert.True(high > low);
        }

        [Fact]
        public void ComputePriority_Result_ShouldBeClampedToRange()
        {
            const long sim = 1730000000000;

            double p1 = ItemDispatchingPolicy.ComputePriority(sim, sim - 1, 9999, 9999999, "medical");
            Assert.InRange(p1, 1.0, 100.0);

            double p2 = ItemDispatchingPolicy.ComputePriority(sim, sim + 365L * 24 * 60 * 60_000, 0, 0, "");
            Assert.InRange(p2, 1.0, 100.0);
        }

        [Fact]
        public void ChoosePlanType_AirOnly_WhenAllowed_Light_AndHighValueAndUrgent()
        {
            const long sim = 1730000000000;
            string plan = ItemDispatchingPolicy.ChoosePlanType(
                sim,
                sim + 40 * 60_000L,
                1.2,
                8000,
                "medical",
                true);

            Assert.Equal("AIR_ONLY", plan);
        }

        [Fact]
        public void ChoosePlanType_ShouldNotReturnAirOnly_WhenHighValueButNotUrgent()
        {
            const long sim = 1730000000000;
            string plan = ItemDispatchingPolicy.ChoosePlanType(
                sim,
                sim + 300 * 60_000L,
                1.2,
                9000,
                "medical",
                true);

            Assert.NotEqual("AIR_ONLY", plan);
        }

        [Fact]
        public void ChoosePlanType_ShouldNotReturnAirOnly_WhenTooHeavy()
        {
            const long sim = 1730000000000;
            string plan = ItemDispatchingPolicy.ChoosePlanType(
                sim,
                sim + 20 * 60_000L,
                ItemDispatchingSettings.Default.MaxAirWeightKg + 0.1,
                9000,
                "medical",
                true);

            Assert.NotEqual("AIR_ONLY", plan);
        }

        [Fact]
        public void ChoosePlanType_Settings_ShouldAffectAirOnlyDecision()
        {
            const long sim = 1730000000000;
            ItemDispatchingSettings settings = new(0.9, 8000, 2500);

            string plan = ItemDispatchingPolicy.ChoosePlanType(
                sim,
                sim + 20 * 60_000L,
                1.2,
                9000,
                "medical",
                true,
                settings);

            Assert.NotEqual("AIR_ONLY", plan);
        }

        [Fact]
        public void ChoosePlanType_ShouldNotReturnAirOnly_WhenNotAllowed()
        {
            const long sim = 1730000000000;
            string plan = ItemDispatchingPolicy.ChoosePlanType(
                sim,
                sim + 40 * 60_000L,
                1.2,
                8000,
                "medical",
                false);

            Assert.NotEqual("AIR_ONLY", plan);
        }

        [Fact]
        public void ChoosePlanType_Fastest_WhenVeryUrgent()
        {
            const long sim = 1730000000000;
            string plan = ItemDispatchingPolicy.ChoosePlanType(
                sim,
                sim + 20 * 60_000L,
                12,
                500,
                "relief",
                false);

            Assert.Equal("FASTEST", plan);
        }

        [Fact]
        public void ChoosePlanType_Cheapest_WhenReliefBulkyLowValueAndNotUrgent()
        {
            const long sim = 1730000000000;
            string plan = ItemDispatchingPolicy.ChoosePlanType(
                sim,
                sim + 180 * 60_000L,
                25,
                300,
                "relief",
                false);

            Assert.Equal("CHEAPEST", plan);
        }

        [Fact]
        public void ChoosePlanType_Best_ForVenueByDefault()
        {
            const long sim = 1730000000000;
            string plan = ItemDispatchingPolicy.ChoosePlanType(
                sim,
                sim + 150 * 60_000L,
                12,
                1500,
                "venue",
                false);

            Assert.Equal("BEST", plan);
        }
    }
}
