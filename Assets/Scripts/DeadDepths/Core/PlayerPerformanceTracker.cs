using System;
using UnityEngine;

namespace DeadDepths.Core
{
    /// <summary>
    /// Tracks player performance indicators during a level, pausing elapsed time during Main Menu and Pause.
    /// ASD-STE100: This module records health, kills, damage, and time.
    /// </summary>
    public class PlayerPerformanceTracker : MonoBehaviour
    {
        #region CONFIG
        [Serializable]
        public class Config
        {
            [Tooltip("Base target time to complete Sector 1 before per-sector scaling (seconds).")]
            public float BaseTargetCompletionTime = 75f;

            [Tooltip("Additional target time allowance per sector (seconds).")]
            public float TargetTimePerSector = 15f;

            [Tooltip("Base expected damage threshold before per-sector scaling.")]
            public float BaseDamageThreshold = 80f;

            [Tooltip("Additional damage threshold allowance per sector.")]
            public float DamageThresholdPerSector = 10f;

            [Tooltip("Budget of consumed healing resources for normalization.")]
            public float ResourceBudget = 3.0f;
        }
        #endregion

        [SerializeField] private Config trackerConfig = new Config();
        public Config TrackerConfig => trackerConfig;

        public static PlayerPerformanceTracker Instance { get; private set; }

        public float StartingHealth { get; private set; } = 100f;
        public float CurrentHealth { get; private set; } = 100f;
        public float MaxHealth { get; private set; } = 100f;

        public int TotalZombiesSpawnedInLevel { get; private set; } = 0;
        public int ZombiesEncountered { get; private set; } = 0;
        public int ZombiesKilled { get; private set; } = 0;

        public float DamageReceived { get; private set; } = 0f;
        public float TotalHpHealed { get; private set; } = 0f;
        public float ResourcesConsumed { get; private set; } = 0f;
        public float LevelStartTime { get; private set; } = 0f;
        public int ActiveLevelNumber { get; private set; } = 1;
        public bool CheatOrDebugUsedThisLevel { get; private set; } = false;

        private float activeElapsedTime = 0f;
        private bool isTimePaused = false;

        public float ElapsedLevelTime => activeElapsedTime;
        public bool IsTimePaused => isTimePaused;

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
            if (trackerConfig == null) trackerConfig = new Config();
            if (trackerConfig.BaseTargetCompletionTime <= 0f) trackerConfig.BaseTargetCompletionTime = 75f;
            if (trackerConfig.TargetTimePerSector < 0f) trackerConfig.TargetTimePerSector = 15f;
            if (trackerConfig.BaseDamageThreshold <= 0f) trackerConfig.BaseDamageThreshold = 80f;
            if (trackerConfig.DamageThresholdPerSector < 0f) trackerConfig.DamageThresholdPerSector = 10f;
            if (trackerConfig.ResourceBudget <= 0f) trackerConfig.ResourceBudget = 3.0f;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (isTimePaused || Time.timeScale <= 0f) return;

            var gm = GameManager.Instance;
            if (gm != null && (gm.IsInMainMenu || gm.IsPaused || !gm.IsLevelActive))
            {
                return;
            }

            if (DeadDepths.Player.DeadDepthsPlayerController.Instance != null &&
                DeadDepths.Player.DeadDepthsPlayerController.Instance.IsDead)
            {
                return;
            }

            activeElapsedTime += Time.deltaTime;
        }

        public void SetTimePaused(bool paused)
        {
            isTimePaused = paused;
        }

        /// <summary>
        /// Resets all tracking metrics for a new level.
        /// </summary>
        public void StartNewLevel(float playerHealth, float playerMaxHealth, int totalZombiesSpawned, int levelNumber = 1)
        {
            ApplyFallbackDefaults();
            StartingHealth = playerHealth;
            CurrentHealth = playerHealth;
            MaxHealth = Mathf.Max(1f, playerMaxHealth);
            TotalZombiesSpawnedInLevel = Mathf.Max(0, totalZombiesSpawned);
            ZombiesEncountered = 0;
            ZombiesKilled = 0;
            DamageReceived = 0f;
            TotalHpHealed = 0f;
            ResourcesConsumed = 0f;
            CheatOrDebugUsedThisLevel = false;
            ActiveLevelNumber = Mathf.Max(1, levelNumber);
            LevelStartTime = Time.time;
            activeElapsedTime = 0f;
            isTimePaused = GameManager.Instance != null && GameManager.Instance.IsInMainMenu;
        }

        public void UpdatePlayerHealth(float currentHealth, float maxHealth)
        {
            CurrentHealth = currentHealth;
            MaxHealth = Mathf.Max(1f, maxHealth);
        }

        public void RecordDamageReceived(float amount)
        {
            DamageReceived += Mathf.Max(0f, amount);
        }

        public void RecordHeal(float actualHealAmount)
        {
            TotalHpHealed += Mathf.Max(0f, actualHealAmount);
        }

        public void RecordZombieKill()
        {
            ZombiesKilled++;
        }

        public void RecordResourceConsumed(float amount = 1f)
        {
            ResourcesConsumed += Mathf.Max(0f, amount);
        }

        public void RegisterEncounteredZombie()
        {
            ZombiesEncountered++;
        }

        public void MarkCheatOrDebugUsed()
        {
            CheatOrDebugUsedThisLevel = true;
        }
    }
}
