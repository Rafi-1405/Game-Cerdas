using System;
using UnityEngine;

namespace DeadDepths.Core
{
    /// <summary>
    /// Configures procedural difficulty parameters for level generation.
    /// ASD-STE100: This module provides generation settings based on player difficulty.
    /// </summary>
    public class DifficultyController : MonoBehaviour
    {
        #region CONFIG
        [Serializable]
        public class LevelDifficultyProfile
        {
            public int TotalZombies = 9;
            public float ZombieCountMultiplier = 1.0f;
            public float WalkerProportion = 0.87f;
            public float SpitterProportion = 0.13f;
            public float ChargerProportion = 0.00f;

            [Range(0f, 1f)]
            public float LootQualityFactor = 0.69f;

            public int HealingSuppliesCount = 3;
            public int BlockingObjectsCount = 20;

            [Range(0f, 1f)]
            public float ObjectiveGuardRatio = 0.28f;

            public int MudPatchCount = 4;
        }

        [Serializable]
        public class DdaPresetConfig
        {
            [Header("Continuous DDA & EMA Smoothing")]
            [Tooltip("Friendly warm-up Difficulty Index D in [0, 1] at game start (~9 zombies, 0 Chargers).")]
            [Range(0f, 1f)]
            public float InitialDifficultyIndex = 0.20f;

            [Tooltip("Exponential Moving Average smoothing factor alpha for sector-to-sector adaptation.")]
            [Range(0.05f, 1f)]
            public float EmaSmoothingAlpha = 0.45f;

            [Tooltip("Maximum upward change in DifficultyIndex per cleared sector.")]
            [Range(0.05f, 1f)]
            public float MaxStepUpPerSector = 0.25f;

            [Tooltip("Maximum downward change in DifficultyIndex per cleared sector.")]
            [Range(0.05f, 1f)]
            public float MaxStepDownPerSector = 0.25f;

            [Tooltip("DifficultyIndex reduction applied each time the player dies and retries.")]
            [Range(0.01f, 0.5f)]
            public float DeathDecayAmount = 0.15f;

            [Tooltip("Minimum zombie count at D = 0.00 (emergency floor after repeated deaths).")]
            public int MinZombiesContinuous = 5;

            [Tooltip("DifficultyIndex threshold required before Chargers begin spawning.")]
            [Range(0f, 1f)]
            public float ChargerUnlockThreshold = 0.30f;

            [Tooltip("Hysteresis band width preventing rapid tier label oscillation around boundaries.")]
            [Range(0f, 0.2f)]
            public float HysteresisBand = 0.06f;

            [Header("Sector Zombie Scaling")]
            [Tooltip("Reference warm-up zombie count at InitialDifficultyIndex.")]
            public int BaseSectorOneZombies = 9;

            [Tooltip("Optional flat sector increment (0 = 100% performance-driven by DifficultyIndex).")]
            public int ZombiesPerSectorIncrement = 0;

            [Tooltip("Upper cap for procedural zombie spawning at D = 1.00.")]
            public int MaxZombiesCap = 26;

            public LevelDifficultyProfile Struggling = new LevelDifficultyProfile
            {
                TotalZombies = 8,
                ZombieCountMultiplier = 0.75f,
                WalkerProportion = 0.88f,
                SpitterProportion = 0.12f,
                ChargerProportion = 0.00f,
                LootQualityFactor = 0.75f,
                HealingSuppliesCount = 4,
                BlockingObjectsCount = 20,
                ObjectiveGuardRatio = 0.20f,
                MudPatchCount = 3
            };

            public LevelDifficultyProfile Balanced = new LevelDifficultyProfile
            {
                TotalZombies = 15,
                ZombieCountMultiplier = 1.00f,
                WalkerProportion = 0.68f,
                SpitterProportion = 0.19f,
                ChargerProportion = 0.13f,
                LootQualityFactor = 0.50f,
                HealingSuppliesCount = 2,
                BlockingObjectsCount = 20,
                ObjectiveGuardRatio = 0.35f,
                MudPatchCount = 5
            };

            public LevelDifficultyProfile PerformingWell = new LevelDifficultyProfile
            {
                TotalZombies = 23,
                ZombieCountMultiplier = 1.35f,
                WalkerProportion = 0.45f,
                SpitterProportion = 0.30f,
                ChargerProportion = 0.25f,
                LootQualityFactor = 0.25f,
                HealingSuppliesCount = 1,
                BlockingObjectsCount = 20,
                ObjectiveGuardRatio = 0.60f,
                MudPatchCount = 8
            };
        }
        #endregion

        [SerializeField] private DdaPresetConfig ddaConfig = new DdaPresetConfig();
        public DdaPresetConfig DdaConfig => ddaConfig;

        public static DifficultyController Instance { get; private set; }

        public float DifficultyIndex { get; private set; } = 0.20f;
        public DifficultyTier CurrentTier { get; private set; } = DifficultyTier.Struggling;
        public LevelDifficultyProfile CurrentProfile { get; private set; }
        public int ActiveLevelZombieCount { get; private set; } = 9;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
        }

        private void Awake()
        {
            ApplyFallbackDefaults();
            if (Instance == null)
            {
                Instance = this;
                ResetToInitialDifficulty();
            }
            else
            {
                Destroy(gameObject);
            }
        }

        private void OnValidate()
        {
            ApplyFallbackDefaults();
        }

        private void ApplyFallbackDefaults()
        {
            if (ddaConfig == null) ddaConfig = new DdaPresetConfig();
            if (ddaConfig.InitialDifficultyIndex < 0f || ddaConfig.InitialDifficultyIndex > 1f)
                ddaConfig.InitialDifficultyIndex = 0.20f;
            if (ddaConfig.EmaSmoothingAlpha <= 0f || ddaConfig.EmaSmoothingAlpha > 1f)
                ddaConfig.EmaSmoothingAlpha = 0.45f;
            if (ddaConfig.MaxStepUpPerSector <= 0f || ddaConfig.MaxStepUpPerSector > 1f)
                ddaConfig.MaxStepUpPerSector = 0.25f;
            if (ddaConfig.MaxStepDownPerSector <= 0f || ddaConfig.MaxStepDownPerSector > 1f)
                ddaConfig.MaxStepDownPerSector = 0.25f;
            if (ddaConfig.DeathDecayAmount <= 0f || ddaConfig.DeathDecayAmount > 1f)
                ddaConfig.DeathDecayAmount = 0.15f;
            if (ddaConfig.MinZombiesContinuous < 3)
                ddaConfig.MinZombiesContinuous = 5;
            if (ddaConfig.MaxZombiesCap < ddaConfig.MinZombiesContinuous)
                ddaConfig.MaxZombiesCap = 26;
            ddaConfig.ChargerUnlockThreshold = Mathf.Clamp01(ddaConfig.ChargerUnlockThreshold);
            if (ddaConfig.HysteresisBand < 0f || ddaConfig.HysteresisBand > 0.20f)
                ddaConfig.HysteresisBand = 0.06f;
            if (ddaConfig.BaseSectorOneZombies <= 0)
                ddaConfig.BaseSectorOneZombies = 9;
            if (ddaConfig.ZombiesPerSectorIncrement < 0)
                ddaConfig.ZombiesPerSectorIncrement = 0;

            EnsureProfileDefaults(ddaConfig.Struggling, 8, 0.75f, 4, 20, 0.20f, 3);
            EnsureProfileDefaults(ddaConfig.Balanced, 15, 1.00f, 2, 20, 0.35f, 5);
            EnsureProfileDefaults(ddaConfig.PerformingWell, 23, 1.35f, 1, 20, 0.60f, 8);
        }

        private static void EnsureProfileDefaults(LevelDifficultyProfile profile, int defaultZombies, float defaultMult, int defaultHeal, int defaultBlockers, float defaultGuardRatio, int defaultMud)
        {
            if (profile == null) return;
            if (profile.TotalZombies <= 0) profile.TotalZombies = defaultZombies;
            if (profile.ZombieCountMultiplier <= 0f) profile.ZombieCountMultiplier = defaultMult;
            if (profile.HealingSuppliesCount <= 0) profile.HealingSuppliesCount = defaultHeal;
            if (profile.BlockingObjectsCount <= 0) profile.BlockingObjectsCount = defaultBlockers;
            if (profile.ObjectiveGuardRatio <= 0f) profile.ObjectiveGuardRatio = defaultGuardRatio;
            if (profile.MudPatchCount <= 0) profile.MudPatchCount = defaultMud;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Resets DifficultyIndex to the friendly warm-up baseline (0.20f) and builds its interpolated profile.
        /// </summary>
        public LevelDifficultyProfile ResetToInitialDifficulty()
        {
            ApplyFallbackDefaults();
            DifficultyIndex = Mathf.Clamp01(ddaConfig.InitialDifficultyIndex);
            CurrentTier = DifficultyIndex < 0.34f
                ? DifficultyTier.Struggling
                : (DifficultyIndex >= 0.68f ? DifficultyTier.PerformingWell : DifficultyTier.Balanced);
            CurrentProfile = BuildInterpolatedProfile(DifficultyIndex);
            ActiveLevelZombieCount = CurrentProfile.TotalZombies;
            return CurrentProfile;
        }

        /// <summary>
        /// Smoothly adapts DifficultyIndex toward performanceScore using EMA smoothing and per-sector step clamping,
        /// updates CurrentTier with hysteresis, and builds a continuous interpolated profile.
        /// </summary>
        public LevelDifficultyProfile ApplyPerformanceEvaluation(float performanceScore)
        {
            ApplyFallbackDefaults();
            float clampedPerf = Mathf.Clamp01(performanceScore);
            float rawDelta = (clampedPerf - DifficultyIndex) * ddaConfig.EmaSmoothingAlpha;
            float clampedDelta = Mathf.Clamp(rawDelta, -ddaConfig.MaxStepDownPerSector, ddaConfig.MaxStepUpPerSector);
            DifficultyIndex = Mathf.Clamp01(DifficultyIndex + clampedDelta);
            CurrentTier = EvaluateTierWithHysteresis(DifficultyIndex, CurrentTier);
            CurrentProfile = BuildInterpolatedProfile(DifficultyIndex);
            ActiveLevelZombieCount = CurrentProfile.TotalZombies;
            return CurrentProfile;
        }

        /// <summary>
        /// Reduces DifficultyIndex by DeathDecayAmount upon player defeat + retry, updating CurrentTier with hysteresis.
        /// </summary>
        public LevelDifficultyProfile ApplyDeathDecay()
        {
            ApplyFallbackDefaults();
            DifficultyIndex = Mathf.Max(0f, DifficultyIndex - ddaConfig.DeathDecayAmount);
            CurrentTier = EvaluateTierWithHysteresis(DifficultyIndex, CurrentTier);
            CurrentProfile = BuildInterpolatedProfile(DifficultyIndex);
            ActiveLevelZombieCount = CurrentProfile.TotalZombies;
            return CurrentProfile;
        }

        /// <summary>
        /// Evaluates DifficultyTier from a continuous DifficultyIndex using asymmetric hysteresis bands
        /// (Struggling &lt; 0.34..0.40, Balanced, PerformingWell &gt;= 0.62..0.68) to prevent label flicker.
        /// </summary>
        public DifficultyTier EvaluateTierWithHysteresis(float d, DifficultyTier prevTier)
        {
            ApplyFallbackDefaults();
            float band = Mathf.Clamp(ddaConfig.HysteresisBand, 0f, 0.20f);
            float strugglingToBalanced = 0.40f;
            float balancedToStruggling = Mathf.Max(0.05f, strugglingToBalanced - band);
            float balancedToPerforming = 0.68f;
            float performingToBalanced = Mathf.Max(strugglingToBalanced + 0.02f, balancedToPerforming - band);

            switch (prevTier)
            {
                case DifficultyTier.Struggling:
                    if (d >= balancedToPerforming) return DifficultyTier.PerformingWell;
                    if (d >= strugglingToBalanced) return DifficultyTier.Balanced;
                    return DifficultyTier.Struggling;

                case DifficultyTier.PerformingWell:
                    if (d < balancedToStruggling) return DifficultyTier.Struggling;
                    if (d < performingToBalanced) return DifficultyTier.Balanced;
                    return DifficultyTier.PerformingWell;

                case DifficultyTier.Balanced:
                default:
                    if (d < balancedToStruggling) return DifficultyTier.Struggling;
                    if (d >= balancedToPerforming) return DifficultyTier.PerformingWell;
                    return DifficultyTier.Balanced;
            }
        }

        /// <summary>
        /// Builds a continuous LevelDifficultyProfile interpolated across d in [0, 1].
        /// </summary>
        public LevelDifficultyProfile BuildInterpolatedProfile(float d)
        {
            ApplyFallbackDefaults();
            d = Mathf.Clamp01(d);

            int minZ = Mathf.Max(3, ddaConfig.MinZombiesContinuous);
            int maxZ = Mathf.Max(minZ, ddaConfig.MaxZombiesCap);
            int totalZ = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(minZ, maxZ, d)), minZ, maxZ);

            float spitterProp = Mathf.Lerp(0.08f, 0.32f, d);
            float chargerProp = d < ddaConfig.ChargerUnlockThreshold
                ? 0f
                : Mathf.Lerp(0.08f, 0.26f, Mathf.InverseLerp(ddaConfig.ChargerUnlockThreshold, 1.0f, d));
            float walkerProp = Mathf.Max(0.35f, 1.0f - spitterProp - chargerProp);

            return new LevelDifficultyProfile
            {
                TotalZombies = totalZ,
                ZombieCountMultiplier = Mathf.Lerp(0.75f, 1.35f, d),
                WalkerProportion = walkerProp,
                SpitterProportion = spitterProp,
                ChargerProportion = chargerProp,
                HealingSuppliesCount = Mathf.RoundToInt(Mathf.Lerp(4f, 1f, d)),
                LootQualityFactor = Mathf.Lerp(0.80f, 0.25f, d),
                ObjectiveGuardRatio = Mathf.Lerp(0.20f, 0.60f, d),
                MudPatchCount = Mathf.RoundToInt(Mathf.Lerp(3f, 8f, d)),
                BlockingObjectsCount = 20
            };
        }

        /// <summary>
        /// Returns the target zombie count for a given sector using the continuous DifficultyIndex profile
        /// (or explicit profile.TotalZombies when provided).
        /// </summary>
        public int GetZombieCountForLevel(int levelNumber, LevelDifficultyProfile profile = null)
        {
            ApplyFallbackDefaults();
            int lvl = Mathf.Max(1, levelNumber);
            int minZ = Mathf.Max(3, ddaConfig.MinZombiesContinuous);
            int maxZ = Mathf.Max(minZ, ddaConfig.MaxZombiesCap);

            var activeProfile = profile ?? CurrentProfile ?? ddaConfig.Balanced;
            int baseCount = (activeProfile != null && activeProfile.TotalZombies > 0)
                ? activeProfile.TotalZombies
                : Mathf.RoundToInt(Mathf.Lerp(minZ, maxZ, DifficultyIndex));

            int sectorFloorBonus = Mathf.Max(0, ddaConfig.ZombiesPerSectorIncrement) * (lvl - 1);
            return Mathf.Clamp(baseCount + sectorFloorBonus, minZ, maxZ);
        }

        /// <summary>
        /// Maps a discrete DifficultyTier onto its deterministic continuous DifficultyIndex anchor
        /// (Struggling=0.15f, Balanced=0.48f, PerformingWell=0.85f) and updates CurrentProfile.
        /// </summary>
        public LevelDifficultyProfile UpdateProfile(DifficultyTier tier)
        {
            ApplyFallbackDefaults();
            CurrentTier = tier;
            switch (tier)
            {
                case DifficultyTier.Struggling:
                    DifficultyIndex = 0.15f;
                    break;
                case DifficultyTier.PerformingWell:
                    DifficultyIndex = 0.85f;
                    break;
                case DifficultyTier.Balanced:
                default:
                    DifficultyIndex = 0.48f;
                    break;
            }
            CurrentProfile = BuildInterpolatedProfile(DifficultyIndex);
            ActiveLevelZombieCount = CurrentProfile.TotalZombies;
            return CurrentProfile;
        }

        /// <summary>
        /// Calculates integer enemy counts for a specific sector using DDA-scaled zombie budget
        /// and archetype proportions without mutating the source profile.
        /// </summary>
        public void CalculateEnemyCountsForLevel(LevelDifficultyProfile profile, int levelNumber, out int walkers, out int spitters, out int chargers)
        {
            int total = GetZombieCountForLevel(levelNumber, profile);
            ActiveLevelZombieCount = total;
            CalculateEnemyCountsInternal(profile, total, out walkers, out spitters, out chargers);
        }

        /// <summary>
        /// Calculates integer enemy counts from proportions while respecting total budget.
        /// </summary>
        public void CalculateEnemyCounts(LevelDifficultyProfile profile, out int walkers, out int spitters, out int chargers)
        {
            int total = Mathf.Max(3, profile != null ? profile.TotalZombies : GetZombieCountForLevel(1));
            ActiveLevelZombieCount = total;
            CalculateEnemyCountsInternal(profile, total, out walkers, out spitters, out chargers);
        }

        private static void CalculateEnemyCountsInternal(LevelDifficultyProfile profile, int total, out int walkers, out int spitters, out int chargers)
        {
            total = Mathf.Max(3, total);
            float wProp = profile != null ? profile.WalkerProportion : 0.65f;
            float sProp = profile != null ? profile.SpitterProportion : 0.20f;
            float cProp = profile != null ? profile.ChargerProportion : 0.15f;

            float sum = wProp + sProp + cProp;
            if (sum <= 0f) sum = 1f;

            float normS = sProp / sum;
            float normC = cProp / sum;

            spitters = Mathf.RoundToInt(total * normS);
            chargers = Mathf.RoundToInt(total * normC);
            walkers = total - spitters - chargers;

            while (walkers < 1)
            {
                walkers++;
                if (spitters >= chargers && spitters > 0) spitters--;
                else if (chargers > 0) chargers--;
                else break;
            }
        }
    }
}
