using System;
using UnityEngine;

namespace DeadDepths.Core
{
    public enum DifficultyTier
    {
        Struggling,
        Balanced,
        PerformingWell
    }

    /// <summary>
    /// Calculates normalized player performance scores and difficulty classifications.
    /// ASD-STE100: This module evaluates player statistics into a normalized score.
    /// </summary>
    public static class PerformanceEvaluator
    {
        #region CONFIG
        public static class Config
        {
            public const float WeightHealth = 0.30f;
            public const float WeightKills = 0.20f;
            public const float WeightTime = 0.15f;
            public const float WeightDamage = 0.20f;
            public const float WeightResources = 0.15f;

            public const float ThresholdStrugglingExclusive = 0.40f;
            public const float ThresholdBalancedExclusive = 0.70f;
        }
        #endregion

        /// <summary>
        /// Calculates the final performance score between 0.0 and 1.0.
        /// </summary>
        public static float EvaluatePerformance(PlayerPerformanceTracker tracker, out DifficultyTier classification)
        {
            if (tracker == null)
            {
                classification = DifficultyTier.Balanced;
                return 0.5f;
            }

            var cfg = tracker.TrackerConfig;
            int lvl = Mathf.Max(1, tracker.ActiveLevelNumber);
            float targetTime = cfg.BaseTargetCompletionTime + lvl * cfg.TargetTimePerSector;
            float dmgThreshold = cfg.BaseDamageThreshold + lvl * cfg.DamageThresholdPerSector;

            // Unassisted health retention (30%): healing does NOT artificially inflate performance score
            float unassistedHp = Mathf.Clamp(tracker.CurrentHealth - tracker.TotalHpHealed, 0f, tracker.MaxHealth);
            float healthScore = tracker.MaxHealth > 0f
                ? Mathf.Clamp01(unassistedHp / tracker.MaxHealth)
                : 0.5f;

            // Combat / Stealth efficiency (20%): 0 zombies encountered = clean stealth (1.0)
            float killScore = tracker.ZombiesEncountered > 0
                ? Mathf.Clamp01((float)tracker.ZombiesKilled / tracker.ZombiesEncountered)
                : 1.0f;

            // Time efficiency score (15%)
            float actualTime = Mathf.Max(1f, tracker.ElapsedLevelTime);
            float timeScore = targetTime > 0f
                ? Mathf.Clamp01(targetTime / actualTime)
                : 1.0f;

            // Damage avoidance score (20%)
            float damageScore = dmgThreshold > 0f
                ? Mathf.Clamp01(1f - (tracker.DamageReceived / dmgThreshold))
                : 1.0f;

            // Resource efficiency score (15%)
            float resourceScore = cfg.ResourceBudget > 0f
                ? Mathf.Clamp01(1f - (tracker.ResourcesConsumed / cfg.ResourceBudget))
                : 1.0f;

            float performanceScore =
                (Config.WeightHealth * healthScore) +
                (Config.WeightKills * killScore) +
                (Config.WeightTime * timeScore) +
                (Config.WeightDamage * damageScore) +
                (Config.WeightResources * resourceScore);

            performanceScore = Mathf.Clamp01(performanceScore);
            classification = ClassifyScore(performanceScore);
            return performanceScore;
        }

        /// <summary>
        /// Calculates the final score directly from normalized factor values (0.0 to 1.0).
        /// </summary>
        public static float CalculateDirectScore(float healthScore, float killScore, float timeScore, float damageScore, float resourceScore, out DifficultyTier classification)
        {
            float performanceScore =
                (Config.WeightHealth * Mathf.Clamp01(healthScore)) +
                (Config.WeightKills * Mathf.Clamp01(killScore)) +
                (Config.WeightTime * Mathf.Clamp01(timeScore)) +
                (Config.WeightDamage * Mathf.Clamp01(damageScore)) +
                (Config.WeightResources * Mathf.Clamp01(resourceScore));

            performanceScore = Mathf.Clamp01(performanceScore);
            classification = ClassifyScore(performanceScore);
            return performanceScore;
        }

        public static DifficultyTier ClassifyScore(float performanceScore)
        {
            if (performanceScore < Config.ThresholdStrugglingExclusive)
            {
                return DifficultyTier.Struggling;
            }
            if (performanceScore < Config.ThresholdBalancedExclusive)
            {
                return DifficultyTier.Balanced;
            }
            return DifficultyTier.PerformingWell;
        }
    }
}
