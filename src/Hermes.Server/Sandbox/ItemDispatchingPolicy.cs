using Hermes.Server.Domain;

namespace Hermes.Server.Sandbox
{
    /// <summary>
    /// 统一的“运单决策策略”：由物品信息自动计算 <c>priority</c> 与 <c>plan_type</c>（可复现、可单测）。
    /// </summary>
    public static class ItemDispatchingPolicy
    {
        public static ItemDispatchDecision Decide(
            long simTimeMs,
            long deadlineAtMs,
            double weightKg,
            double declaredValue,
            string category,
            bool allowAir,
            ItemDispatchingSettings? settings = null)
        {
            return new ItemDispatchDecision(
                ComputePriority(simTimeMs, deadlineAtMs, weightKg, declaredValue, category),
                ChoosePlanType(simTimeMs, deadlineAtMs, weightKg, declaredValue, category, allowAir, settings));
        }

        public static double ComputePriority(
            long simTimeMs,
            long deadlineAtMs,
            double weightKg,
            double declaredValue,
            string category)
        {
            double safeWeightKg = SafeNonNegative(weightKg);
            double safeValue = SafeNonNegative(declaredValue);
            string cat = NormalizeCategory(category);

            double minutesLeft = (deadlineAtMs - simTimeMs) / 60_000.0;
            double urgencyPoints = minutesLeft switch
            {
                <= 0 => 60.0,
                <= 30 => 55.0,
                <= 60 => 50.0,
                <= 120 => 42.0,
                <= 240 => 34.0,
                _ => 26.0
            };

            double categoryBonus = cat switch
            {
                ItemCategories.Medical => 30.0,
                ItemCategories.Relief => 12.0,
                ItemCategories.Venue => 8.0,
                _ => 6.0
            };

            double valueBonus = Math.Clamp(Math.Log10(1.0 + safeValue / 500.0) * 8.0, 0.0, 16.0);
            double weightBonus = Math.Clamp(Math.Log10(1.0 + safeWeightKg) * 6.0, 0.0, 12.0);

            double priority = urgencyPoints + categoryBonus + valueBonus + weightBonus;
            return Math.Clamp(priority, 1.0, 100.0);
        }

        public static string ChoosePlanType(
            long simTimeMs,
            long deadlineAtMs,
            double weightKg,
            double declaredValue,
            string category,
            bool allowAir,
            ItemDispatchingSettings? settings = null)
        {
            ItemDispatchingSettings s = settings ?? ItemDispatchingSettings.Default;
            double safeWeightKg = SafeNonNegative(weightKg);
            double safeValue = SafeNonNegative(declaredValue);
            string cat = NormalizeCategory(category);

            double minutesLeft = (deadlineAtMs - simTimeMs) / 60_000.0;
            bool isVeryUrgent = minutesLeft <= 30.0;
            bool isUrgent = minutesLeft <= 60.0;

            double valueDensity = safeValue / Math.Max(0.1, safeWeightKg);
            // 仅用于“是否强制 AIR_ONLY”的保守阈值：避免大量任务被锁死在无人机运力上。
            bool isAirOnlyValueCandidate = safeValue >= s.AirOnlyMinDeclaredValue || valueDensity >= s.AirOnlyMinValueDensity;
            bool isBulky = safeWeightKg >= 18.0;

            // 轻/高价值/急单：优先无人机（禁飞时会自动“落地跑”，解除后会重新起飞）。
            if (allowAir && safeWeightKg <= s.MaxAirWeightKg && (isVeryUrgent || isUrgent && isAirOnlyValueCandidate))
            {
                return RoutePlanTypes.AirOnly;
            }

            // 强时限：最短时间优先。
            if (isVeryUrgent)
            {
                return RoutePlanTypes.Fastest;
            }

            if (cat == ItemCategories.Medical && minutesLeft <= 120.0)
            {
                return RoutePlanTypes.Fastest;
            }

            // 大件/低价值/不紧急：距离优先（更省“成本”）。
            if (cat == ItemCategories.Relief && minutesLeft >= 90.0 && (isBulky || safeValue <= 800.0))
            {
                return RoutePlanTypes.Cheapest;
            }

            // 默认：时间 + 距离折中（可通过 BEST 距离惩罚调参）。
            if (cat == ItemCategories.Venue)
            {
                return RoutePlanTypes.Best;
            }

            if (!isUrgent && safeValue <= 800.0)
            {
                return RoutePlanTypes.Cheapest;
            }

            return RoutePlanTypes.Best;
        }

        private static string NormalizeCategory(string? category)
        {
            return string.IsNullOrWhiteSpace(category) ? string.Empty : category.Trim().ToLowerInvariant();
        }

        private static double SafeNonNegative(double value)
        {
            return double.IsFinite(value) ? Math.Max(0.0, value) : 0.0;
        }
    }

    public sealed record ItemDispatchDecision(double Priority, string PlanType);

    /// <summary>调度策略参数：用于“导演面板可调”，保持可复现（默认值写死）。</summary>
    public sealed record ItemDispatchingSettings(double MaxAirWeightKg, double AirOnlyMinDeclaredValue, double AirOnlyMinValueDensity)
    {
        /// <summary>
        /// 默认策略：
        /// - 空运上限：4.5kg（按 5kg 载重预留 10% 裕量）
        /// - AIR_ONLY 价值阈值：8000
        /// - AIR_ONLY 价值密度阈值：2500
        /// </summary>
        public static ItemDispatchingSettings Default { get; } = new(4.5, 8000.0, 2500.0);
    }
}
