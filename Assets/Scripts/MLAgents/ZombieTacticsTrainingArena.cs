using System;
using DeadDepths.AI;
using UnityEngine;
using UnityEngine.AI;

namespace DeadDepths.MLAgentsLab
{
    public struct TacticsEpisodeMetrics
    {
        public float WalkerReward;
        public float SpitterReward;
        public int WalkerDeaths;
        public int SpitterDeaths;
        public int WalkerMeleeHits;
        public int WalkerFlankHits;
        public int SpitterSpitShots;
        public int SpitterSafeSpitShots;
        public int SpitterDecisions;
        public int SpitterSafeDistDecisions;
        public int SpitterRecoveryDecisions;
        public float SpitterDistanceSum;
        public float SpitterRecoveryDistSum;
        public int PistolAimChecks;
        public int PistolAimAvoidedChecks;
        public int PistolHitsTaken;
        public int MacheteHitsTaken;
        public int[] WalkerActionCounts;
        public int[] SpitterActionCounts;

        public static TacticsEpisodeMetrics CreateEmpty()
        {
            return new TacticsEpisodeMetrics
            {
                WalkerActionCounts = new int[ZombieTacticalMLAgent.DiscreteActionCount],
                SpitterActionCounts = new int[ZombieTacticalMLAgent.DiscreteActionCount]
            };
        }
    }

    /// <summary>
    /// Self-contained 22m x 22m tactical combat training arena with 4 pillar obstacles,
    /// a Simulated Player Bot (Machete Rusher + Pistol Aimer), and 2 parallel zombie agents
    /// (1 Walker + 1 Spitter) sharing exact observations & waypoint logic with DeadDepths.unity.
    /// </summary>
    public class ZombieTacticsTrainingArena : MonoBehaviour
    {
        public const int MaxDecisionsPerEpisode = 100; // 25s simulated combat at 0.25s cadence
        public const float ArenaWalkHalfExtent = 9.4f;

        [SerializeField] private NavMeshAgent playerBotAgent;
        [SerializeField] private Transform playerAimIndicator;
        [SerializeField] private ZombieTacticalMLAgent walkerAgent;
        [SerializeField] private NavMeshAgent walkerNavAgent;
        [SerializeField] private ZombieTacticalMLAgent spitterAgent;
        [SerializeField] private NavMeshAgent spitterNavAgent;

        private class ZombieSlot
        {
            public ZombieArchetype Archetype;
            public ZombieTacticalMLAgent MlAgent;
            public NavMeshAgent NavAgent;
            public float MaxHealth;
            public float CurrentHealth;
            public float BaseSpeed;
            public float AttackCooldown;
            public float SpitterPrepTimer;
            public float SpitterRecoveryTimer;
            public float SpitterKiteTimer;
            public float PistolAimLockTimer;
            public float PrevDistToPlayer;
            public float PrevAimDot;
            public Vector3 PrevDecisionPos;
            public TacticalObservationInput LastObs;
            public bool WasAimedByPistol;
            public float EpisodeReward;
        }

        private ZombieSlot walkerSlot;
        private ZombieSlot spitterSlot;
        private bool isFsmBaselineMode;
        private bool isEvaluationMode;
        private bool initialized;

        // Simulated Player Bot state
        private bool botUsesPistol;
        private bool botIsAiming;
        private float botAimStanceTimer;
        private Vector3 botAimDir = Vector3.forward;
        private float botWeaponSwitchTimer;
        private float botAttackCooldown;
        private float botTargetLockTimer;
        private float botStrafeSign = 1f;
        private ZombieSlot botCurrentTarget;

        private float decisionAccum;
        private int episodeDecisionCount;
        private System.Random arenaRng;
        private TacticsEpisodeMetrics currentMetrics;

        public ZombieTacticalMLAgent WalkerAgent => walkerAgent;
        public ZombieTacticalMLAgent SpitterAgent => spitterAgent;

        public event Action<ZombieTacticsTrainingArena, TacticsEpisodeMetrics> OnArenaEpisodeFinished;

        public void SetupArena(bool fsmBaseline, bool evaluationMode, int seed)
        {
            isFsmBaselineMode = fsmBaseline;
            isEvaluationMode = evaluationMode;
            arenaRng = new System.Random(seed);

            EnsureSlotsInitialized();
            ResetArena(seed);
        }

        private void Start()
        {
            if (!initialized)
            {
                SetupArena(false, false, Environment.TickCount ^ GetHashCode());
            }
        }

        private void EnsureSlotsInitialized()
        {
            if (initialized) return;

            walkerSlot = new ZombieSlot
            {
                Archetype = ZombieArchetype.Walker,
                MlAgent = walkerAgent,
                NavAgent = walkerNavAgent,
                MaxHealth = 80f,
                BaseSpeed = 3.5f
            };

            spitterSlot = new ZombieSlot
            {
                Archetype = ZombieArchetype.Spitter,
                MlAgent = spitterAgent,
                NavAgent = spitterNavAgent,
                MaxHealth = 60f,
                BaseSpeed = 6.2f
            };

            if (walkerAgent != null)
            {
                walkerAgent.SetTrainingMode(true);
                walkerAgent.OnTacticalActionSelected += HandleWalkerAction;
            }
            if (spitterAgent != null)
            {
                spitterAgent.SetTrainingMode(true);
                spitterAgent.OnTacticalActionSelected += HandleSpitterAction;
            }

            initialized = true;
        }

        private void OnDestroy()
        {
            if (walkerAgent != null) walkerAgent.OnTacticalActionSelected -= HandleWalkerAction;
            if (spitterAgent != null) spitterAgent.OnTacticalActionSelected -= HandleSpitterAction;
        }

        public void ResetArena(int seed)
        {
            EnsureSlotsInitialized();
            arenaRng = new System.Random(seed);
            currentMetrics = TacticsEpisodeMetrics.CreateEmpty();
            decisionAccum = 0f;
            episodeDecisionCount = 0;

            // Place Player Bot near center with slight randomization
            Vector3 botSpawn = SampleSafeArenaPoint(0f, 3.2f);
            WarpAgentSafe(playerBotAgent, botSpawn);

            botUsesPistol = NextFloat() < 0.5f;
            botIsAiming = botUsesPistol ? (NextFloat() < 0.78f) : (NextFloat() < 0.25f);
            botAimStanceTimer = NextRange(1.8f, 3.8f);
            botWeaponSwitchTimer = NextRange(6.0f, 9.5f);
            botAttackCooldown = 0.35f;
            botTargetLockTimer = 0f;
            botStrafeSign = NextFloat() < 0.5f ? 1f : -1f;
            float initYaw = NextRange(0f, 360f);
            botAimDir = Quaternion.Euler(0f, initYaw, 0f) * Vector3.forward;
            botCurrentTarget = NextFloat() < 0.5f ? walkerSlot : spitterSlot;

            ResetSlot(walkerSlot, botSpawn, 5.5f, 9.0f);
            ResetSlot(spitterSlot, botSpawn, 5.5f, 9.0f);

            PushObservations(walkerSlot, spitterSlot);
            PushObservations(spitterSlot, walkerSlot);
        }

        private void ResetSlot(ZombieSlot slot, Vector3 botPos, float minDist, float maxDist)
        {
            if (slot == null) return;
            Vector3 spawn = SamplePointRingAround(botPos, minDist, maxDist);
            WarpAgentSafe(slot.NavAgent, spawn);

            slot.CurrentHealth = slot.MaxHealth;
            slot.AttackCooldown = 0.25f;
            slot.SpitterPrepTimer = 0f;
            slot.SpitterRecoveryTimer = 0f;
            slot.SpitterKiteTimer = 0f;
            slot.PistolAimLockTimer = 0f;
            slot.PrevDistToPlayer = PlanarDistance(spawn, botPos);
            Vector3 toZ = spawn - botPos;
            toZ.y = 0f;
            slot.PrevAimDot = toZ.sqrMagnitude > 0.001f ? Vector3.Dot(botAimDir, toZ.normalized) : 0f;
            slot.PrevDecisionPos = spawn;
            slot.WasAimedByPistol = false;
            slot.EpisodeReward = 0f;

            if (slot.NavAgent != null && slot.NavAgent.isOnNavMesh)
            {
                slot.NavAgent.isStopped = false;
                slot.NavAgent.speed = slot.BaseSpeed;
                slot.NavAgent.SetDestination(botPos);
            }
            slot.MlAgent?.ResetCombatDecisionState();
        }

        private void FixedUpdate()
        {
            if (!initialized || playerBotAgent == null || walkerSlot == null || spitterSlot == null) return;

            float dt = Time.fixedDeltaTime;
            UpdateSimulatedPlayerBot(dt);
            UpdateZombieCombatTimers(walkerSlot, dt);
            UpdateZombieCombatTimers(spitterSlot, dt);

            decisionAccum += dt;
            if (decisionAccum >= ZombieTacticalMLAgent.DefaultDecisionInterval)
            {
                decisionAccum -= ZombieTacticalMLAgent.DefaultDecisionInterval;
                StepTacticalDecision();
            }
        }

        private void UpdateSimulatedPlayerBot(float dt)
        {
            Vector3 botPos = playerBotAgent.transform.position;

            // Dynamic weapon swap mid-episode so agents react to [Q] weapon changes
            botWeaponSwitchTimer -= dt;
            if (botWeaponSwitchTimer <= 0f)
            {
                botUsesPistol = !botUsesPistol;
                botIsAiming = botUsesPistol ? (NextFloat() < 0.80f) : (NextFloat() < 0.25f);
                botAimStanceTimer = NextRange(1.8f, 3.8f);
                botWeaponSwitchTimer = NextRange(6.0f, 9.5f);
                botStrafeSign = -botStrafeSign;
                walkerSlot.PistolAimLockTimer = 0f;
                spitterSlot.PistolAimLockTimer = 0f;
            }

            // Decoupled RMB aiming cadence so the policy sees all 4 (isAiming, isPistol) states
            botAimStanceTimer -= dt;
            if (botAimStanceTimer <= 0f)
            {
                botIsAiming = botUsesPistol ? (NextFloat() < 0.78f) : (NextFloat() < 0.25f);
                botAimStanceTimer = NextRange(1.5f, 3.6f);
                if (!botIsAiming)
                {
                    walkerSlot.PistolAimLockTimer = 0f;
                    spitterSlot.PistolAimLockTimer = 0f;
                }
            }

            botAttackCooldown = Mathf.Max(0f, botAttackCooldown - dt);
            botTargetLockTimer -= dt;

            float dWalker = PlanarDistance(botPos, walkerSlot.NavAgent.transform.position);
            float dSpitter = PlanarDistance(botPos, spitterSlot.NavAgent.transform.position);
            bool losWalker = HasArenaLOS(botPos, walkerSlot.NavAgent.transform.position);
            bool losSpitter = HasArenaLOS(botPos, spitterSlot.NavAgent.transform.position);

            if (botTargetLockTimer <= 0f || botCurrentTarget == null)
            {
                if (botUsesPistol)
                {
                    if (losWalker && !losSpitter) botCurrentTarget = walkerSlot;
                    else if (losSpitter && !losWalker) botCurrentTarget = spitterSlot;
                    else botCurrentTarget = dWalker <= dSpitter ? walkerSlot : spitterSlot;
                }
                else
                {
                    botCurrentTarget = dWalker <= dSpitter ? walkerSlot : spitterSlot;
                }
                botTargetLockTimer = NextRange(1.6f, 2.8f);
            }

            Vector3 targetPos = botCurrentTarget.NavAgent.transform.position;
            Vector3 toTarget = targetPos - botPos;
            toTarget.y = 0f;
            float targetDist = toTarget.magnitude;
            Vector3 dirToTarget = targetDist > 0.001f ? toTarget / targetDist : botAimDir;

            // Realistic angular aim tracking speed (faster pistol aim tracking rewards crisp StrafeEvade)
            float turnSpeedDeg = botUsesPistol ? (botIsAiming ? 165f : 120f) : 155f;
            Quaternion currRot = Quaternion.LookRotation(botAimDir);
            Quaternion desiredRot = Quaternion.LookRotation(dirToTarget);
            Quaternion nextRot = Quaternion.RotateTowards(currRot, desiredRot, turnSpeedDeg * dt);
            botAimDir = nextRot * Vector3.forward;
            botAimDir.y = 0f;
            if (botAimDir.sqrMagnitude > 0.0001f) botAimDir.Normalize();
            playerBotAgent.transform.rotation = Quaternion.LookRotation(botAimDir);

            if (playerAimIndicator != null)
            {
                playerAimIndicator.localRotation = Quaternion.identity;
            }

            // Bot movement
            if (playerBotAgent.isOnNavMesh)
            {
                if (!botUsesPistol)
                {
                    // Machete Rusher: aggressively closes in on nearest zombie
                    playerBotAgent.speed = 4.8f;
                    playerBotAgent.SetDestination(targetPos);
                }
                else
                {
                    // Pistol Aimer: holds AimWalkSpeed (3.1 m/s), kites back if zombie < 4.5m, else gentle strafe
                    playerBotAgent.speed = 3.1f;
                    Vector3 desiredBotPos = botPos;
                    float closestDist = Mathf.Min(dWalker, dSpitter);
                    Vector3 closestPos = dWalker <= dSpitter ? walkerSlot.NavAgent.transform.position : spitterSlot.NavAgent.transform.position;
                    Vector3 away = botPos - closestPos;
                    away.y = 0f;
                    if (closestDist < 4.5f && away.sqrMagnitude > 0.001f)
                    {
                        desiredBotPos = botPos + away.normalized * 4.5f;
                    }
                    else
                    {
                        Vector3 strafeDir = Vector3.Cross(Vector3.up, botAimDir).normalized * botStrafeSign;
                        desiredBotPos = botPos + strafeDir * 3.0f;
                    }

                    Vector3 clamped = ClampToArena(desiredBotPos);
                    if (NavMesh.SamplePosition(clamped, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                    {
                        playerBotAgent.SetDestination(hit.position);
                    }
                }
            }

            // Bot Attacks
            if (!botUsesPistol)
            {
                // Machete 135-deg cleave (2.45m, 35 dmg, max 2 hits)
                if (botAttackCooldown <= 0f)
                {
                    bool hitAny = false;
                    hitAny |= TryBotMacheteHit(walkerSlot, botPos);
                    hitAny |= TryBotMacheteHit(spitterSlot, botPos);
                    if (hitAny)
                    {
                        botAttackCooldown = 0.55f;
                    }
                }
            }
            else
            {
                // Pistol aimed shot: tracks aim lock > 0.38s inside aim cone (dot > 0.90) while actively aiming
                UpdatePistolAimLock(walkerSlot, botPos, losWalker, dt);
                UpdatePistolAimLock(spitterSlot, botPos, losSpitter, dt);

                if (botIsAiming && botAttackCooldown <= 0f)
                {
                    ZombieSlot locked = null;
                    if (walkerSlot.PistolAimLockTimer >= 0.38f) locked = walkerSlot;
                    else if (spitterSlot.PistolAimLockTimer >= 0.38f) locked = spitterSlot;

                    if (locked != null)
                    {
                        ApplyPlayerHitToZombie(locked, 42f, true);
                        locked.PistolAimLockTimer = 0f;
                        botAttackCooldown = 0.62f;
                    }
                }
            }
        }

        private bool TryBotMacheteHit(ZombieSlot slot, Vector3 botPos)
        {
            Vector3 toZ = slot.NavAgent.transform.position - botPos;
            toZ.y = 0f;
            float dist = toZ.magnitude;
            if (dist > 2.45f) return false;
            if (dist > 0.1f && Vector3.Dot(botAimDir, toZ / dist) < 0.383f) return false;
            if (!HasArenaLOS(botPos, slot.NavAgent.transform.position)) return false;

            ApplyPlayerHitToZombie(slot, 35f, false);
            return true;
        }

        private void UpdatePistolAimLock(ZombieSlot slot, Vector3 botPos, bool hasLos, float dt)
        {
            Vector3 toZ = slot.NavAgent.transform.position - botPos;
            toZ.y = 0f;
            float dist = toZ.magnitude;
            float dot = dist > 0.001f ? Vector3.Dot(botAimDir, toZ / dist) : 1f;

            if (botIsAiming && hasLos && dist <= 16.0f && dot > 0.90f)
            {
                slot.PistolAimLockTimer += dt;
            }
            else
            {
                slot.PistolAimLockTimer = Mathf.Max(0f, slot.PistolAimLockTimer - dt * 2.5f);
            }
        }

        private void ApplyPlayerHitToZombie(ZombieSlot slot, float damage, bool fromPistol)
        {
            slot.CurrentHealth -= damage;
            AddSlotReward(slot, fromPistol ? -0.60f : -0.50f);

            if (fromPistol) currentMetrics.PistolHitsTaken++;
            else currentMetrics.MacheteHitsTaken++;

            if (slot.CurrentHealth <= 0f)
            {
                AddSlotReward(slot, -0.50f);
                if (slot.Archetype == ZombieArchetype.Walker) currentMetrics.WalkerDeaths++;
                else currentMetrics.SpitterDeaths++;

                if (!isEvaluationMode && !isFsmBaselineMode)
                {
                    slot.MlAgent.EndEpisode();
                }

                // Respawn immediately on safe perimeter so both agents keep learning continuously
                ResetSlot(slot, playerBotAgent.transform.position, 7.0f, 9.5f);
            }
        }

        private void UpdateZombieCombatTimers(ZombieSlot slot, float dt)
        {
            Vector3 botPos = playerBotAgent.transform.position;
            Vector3 zPos = slot.NavAgent.transform.position;
            float dist = PlanarDistance(zPos, botPos);
            bool hasLos = HasArenaLOS(zPos, botPos);

            slot.AttackCooldown = Mathf.Max(0f, slot.AttackCooldown - dt);

            if (slot.Archetype == ZombieArchetype.Walker)
            {
                if (slot.NavAgent.isOnNavMesh)
                {
                    slot.NavAgent.isStopped = false;
                    slot.NavAgent.speed = slot.BaseSpeed;
                }

                if (dist <= 2.2f && slot.AttackCooldown <= 0f && hasLos)
                {
                    slot.AttackCooldown = 1.4f;
                    AddSlotReward(slot, 1.00f);
                    currentMetrics.WalkerMeleeHits++;

                    Vector3 dirPlayerToZ = (zPos - botPos);
                    dirPlayerToZ.y = 0f;
                    float aimDot = dirPlayerToZ.sqrMagnitude > 0.001f
                        ? Vector3.Dot(botAimDir, dirPlayerToZ.normalized)
                        : 1f;
                    if (aimDot < 0.50f)
                    {
                        // Flanking melee strike outside player's narrow frontal arc
                        AddSlotReward(slot, 0.35f);
                        currentMetrics.WalkerFlankHits++;
                    }
                }
            }
            else if (slot.Archetype == ZombieArchetype.Spitter)
            {
                if (slot.SpitterPrepTimer > 0f)
                {
                    if (slot.NavAgent.isOnNavMesh) slot.NavAgent.isStopped = true;
                    slot.SpitterPrepTimer -= dt;
                    if (slot.SpitterPrepTimer <= 0f)
                    {
                        slot.SpitterPrepTimer = 0f;
                        slot.SpitterRecoveryTimer = 3.0f;
                        currentMetrics.SpitterSpitShots++;
                        if (dist >= 5.0f)
                        {
                            AddSlotReward(slot, 0.75f);
                            currentMetrics.SpitterSafeSpitShots++;
                        }
                        else
                        {
                            AddSlotReward(slot, 0.15f);
                        }
                    }
                }
                else if (slot.SpitterRecoveryTimer > 0f)
                {
                    slot.SpitterRecoveryTimer -= dt;
                    if (slot.NavAgent.isOnNavMesh)
                    {
                        if (isFsmBaselineMode)
                        {
                            // Classic FSM: Spitter stands still during 3.0s recovery
                            slot.NavAgent.isStopped = true;
                        }
                        else
                        {
                            // Hybrid ML: Spitter kites/evades at 0.75x speed during recovery
                            slot.NavAgent.isStopped = false;
                            slot.NavAgent.speed = slot.BaseSpeed * 0.75f;
                        }
                    }
                    if (slot.SpitterRecoveryTimer <= 0f)
                    {
                        slot.SpitterRecoveryTimer = 0f;
                    }
                }
                else
                {
                    // Chase phase
                    if (slot.NavAgent.isOnNavMesh)
                    {
                        slot.NavAgent.isStopped = false;
                        slot.NavAgent.speed = slot.BaseSpeed;
                    }

                    bool allowKiteDelay = !isFsmBaselineMode &&
                                          dist < 4.5f &&
                                          (slot.MlAgent.CurrentAction == ZombieTacticalAction.RetreatKite ||
                                           slot.MlAgent.CurrentAction == ZombieTacticalAction.StrafeEvade) &&
                                          slot.SpitterKiteTimer < 1.8f;

                    if (allowKiteDelay)
                    {
                        slot.SpitterKiteTimer += dt;
                    }
                    else
                    {
                        if (dist >= 4.5f) slot.SpitterKiteTimer = 0f;
                        if (dist <= 10.0f && hasLos)
                        {
                            slot.SpitterPrepTimer = 1.0f;
                            slot.SpitterKiteTimer = 0f;
                            if (slot.NavAgent.isOnNavMesh) slot.NavAgent.isStopped = true;
                        }
                    }
                }
            }
        }

        private void StepTacticalDecision()
        {
            episodeDecisionCount++;

            ScoreStepAndUpdateMetrics(walkerSlot, spitterSlot);
            ScoreStepAndUpdateMetrics(spitterSlot, walkerSlot);

            PushObservations(walkerSlot, spitterSlot);
            PushObservations(spitterSlot, walkerSlot);

            if (isFsmBaselineMode)
            {
                ApplyFsmBaselineDestination(walkerSlot);
                ApplyFsmBaselineDestination(spitterSlot);
            }
            else
            {
                walkerSlot.MlAgent.RequestDecision();
                spitterSlot.MlAgent.RequestDecision();
            }

            if (episodeDecisionCount >= MaxDecisionsPerEpisode)
            {
                currentMetrics.WalkerReward = walkerSlot.EpisodeReward;
                currentMetrics.SpitterReward = spitterSlot.EpisodeReward;

                var finishedMetrics = currentMetrics;
                OnArenaEpisodeFinished?.Invoke(this, finishedMetrics);

                if (!isEvaluationMode)
                {
                    walkerSlot.MlAgent.EndEpisode();
                    spitterSlot.MlAgent.EndEpisode();
                    ResetArena(arenaRng.Next());
                }
            }
        }

        private void ScoreStepAndUpdateMetrics(ZombieSlot slot, ZombieSlot ally)
        {
            Vector3 botPos = playerBotAgent.transform.position;
            Vector3 zPos = slot.NavAgent.transform.position;
            float dist = PlanarDistance(zPos, botPos);
            float allyDist = PlanarDistance(zPos, ally.NavAgent.transform.position);
            bool hasLos = HasArenaLOS(zPos, botPos);

            Vector3 dirPlayerToZ = zPos - botPos;
            dirPlayerToZ.y = 0f;
            float aimDot = dirPlayerToZ.sqrMagnitude > 0.001f
                ? Vector3.Dot(botAimDir, dirPlayerToZ.normalized)
                : 1f;

            // Shared step penalty
            AddSlotReward(slot, -0.002f);

            // Stuck/wall-bump penalty when expected to move
            bool isStationaryPhase = slot.Archetype == ZombieArchetype.Spitter &&
                                     (slot.SpitterPrepTimer > 0f || (isFsmBaselineMode && slot.SpitterRecoveryTimer > 0f));
            float moved = PlanarDistance(zPos, slot.PrevDecisionPos);
            if (!isStationaryPhase && moved < 0.14f && dist > 2.2f)
            {
                AddSlotReward(slot, -0.02f);
            }

            // Pistol aim evasion metric & shaping
            bool pistolAimActive = botUsesPistol && botIsAiming && hasLos && dist <= 15.5f;
            if (pistolAimActive)
            {
                currentMetrics.PistolAimChecks++;
                if (aimDot <= 0.90f)
                {
                    currentMetrics.PistolAimAvoidedChecks++;
                }

                if (slot.WasAimedByPistol && aimDot < 0.85f)
                {
                    float evadeBonus = slot.Archetype == ZombieArchetype.Spitter ? 0.07f : 0.06f;
                    if (!isFsmBaselineMode && slot.MlAgent.CurrentAction == ZombieTacticalAction.StrafeEvade)
                    {
                        evadeBonus += 0.025f;
                    }
                    AddSlotReward(slot, evadeBonus);
                }
            }
            slot.WasAimedByPistol = pistolAimActive && aimDot > 0.88f;

            // Symmetric NavMesh clearance & ally pincer alignment (prevents single-side FlankLeft collapse)
            if (!isFsmBaselineMode && !isStationaryPhase)
            {
                var act = slot.MlAgent.CurrentAction;
                float navBias = slot.LastObs.NavClearanceBias;
                float allySide = slot.LastObs.NearestAllySide;

                if (act == ZombieTacticalAction.FlankRight)
                {
                    if (navBias > 0.30f) AddSlotReward(slot, 0.022f);
                    else if (navBias < -0.30f) AddSlotReward(slot, -0.032f);

                    if (allySide < -0.25f) AddSlotReward(slot, 0.022f);
                    else if (allySide > 0.25f) AddSlotReward(slot, -0.022f);
                }
                else if (act == ZombieTacticalAction.FlankLeft)
                {
                    if (navBias < -0.30f) AddSlotReward(slot, 0.022f);
                    else if (navBias > 0.30f) AddSlotReward(slot, -0.032f);

                    if (allySide > 0.25f) AddSlotReward(slot, 0.022f);
                    else if (allySide < -0.25f) AddSlotReward(slot, -0.022f);
                }
            }

            if (slot.Archetype == ZombieArchetype.Walker)
            {
                // Progress toward player (DirectApproach shines when far, behind player, or finishing close)
                if (dist > 2.0f)
                {
                    float progress = Mathf.Clamp((slot.PrevDistToPlayer - dist) * 0.035f, -0.035f, 0.065f);
                    AddSlotReward(slot, progress);
                }

                // Outward angular flanking progress (symmetric physics: aimSide<0 -> FlankRight, aimSide>0 -> FlankLeft)
                if (dist >= 2.4f && dist <= 9.5f && slot.PrevAimDot > 0.35f)
                {
                    float angleGain = Mathf.Clamp((slot.PrevAimDot - aimDot) * 0.045f, -0.025f, 0.045f);
                    AddSlotReward(slot, angleGain);
                }

                // Flanking positioning while closing in
                if (dist >= 2.2f && dist <= 9.0f && aimDot < 0.60f)
                {
                    AddSlotReward(slot, 0.015f);
                }

                // Penalize clumping with ally
                if (allyDist < 2.8f)
                {
                    AddSlotReward(slot, -0.02f);
                }

                // Discourage Walker from cowardly kiting when healthy and not under Pistol lock
                if (!isFsmBaselineMode &&
                    slot.MlAgent.CurrentAction == ZombieTacticalAction.RetreatKite &&
                    (slot.CurrentHealth / slot.MaxHealth) > 0.35f &&
                    !(pistolAimActive && aimDot > 0.85f))
                {
                    AddSlotReward(slot, -0.025f);
                }
            }
            else if (slot.Archetype == ZombieArchetype.Spitter)
            {
                currentMetrics.SpitterDecisions++;
                currentMetrics.SpitterDistanceSum += dist;
                if (dist >= 5.5f) currentMetrics.SpitterSafeDistDecisions++;

                bool inRecovery = slot.SpitterRecoveryTimer > 0f;
                if (inRecovery)
                {
                    currentMetrics.SpitterRecoveryDecisions++;
                    currentMetrics.SpitterRecoveryDistSum += dist;
                }

                bool inAimDanger = pistolAimActive && aimDot > 0.90f;
                if (inRecovery)
                {
                    if (dist >= 6.5f && dist <= 11.5f && !inAimDanger)
                    {
                        AddSlotReward(slot, 0.05f);
                    }
                    // Actively reward opening radial distance during Recovery when player is close (< 8.0m)
                    if (dist < 8.0f)
                    {
                        float kiteGain = Mathf.Clamp((dist - slot.PrevDistToPlayer) * 0.085f, -0.05f, 0.08f);
                        AddSlotReward(slot, kiteGain);
                    }
                }
                else
                {
                    if (dist >= 6.0f && dist <= 10.5f && hasLos && !inAimDanger)
                    {
                        AddSlotReward(slot, 0.045f);
                    }
                    if (dist < 5.5f)
                    {
                        float escapeGain = Mathf.Clamp((dist - slot.PrevDistToPlayer) * 0.085f, -0.05f, 0.08f);
                        AddSlotReward(slot, escapeGain);
                    }
                }

                if (dist < 4.5f)
                {
                    AddSlotReward(slot, botUsesPistol ? -0.04f : -0.06f);
                }
                else if (dist > 10.8f)
                {
                    // Reward closing back into spit range via DirectApproach
                    float approachGain = Mathf.Clamp((slot.PrevDistToPlayer - dist) * 0.065f, -0.04f, 0.06f);
                    AddSlotReward(slot, approachGain - 0.025f);
                }
            }

            slot.PrevDistToPlayer = dist;
            slot.PrevAimDot = aimDot;
            slot.PrevDecisionPos = zPos;
        }

        private void PushObservations(ZombieSlot slot, ZombieSlot ally)
        {
            bool inCooldown = slot.Archetype == ZombieArchetype.Spitter
                ? slot.SpitterRecoveryTimer > 0f
                : slot.AttackCooldown > 0f;

            var obs = ZombieTacticalMLAgent.BuildObservationInput(
                slot.NavAgent.transform.position,
                playerBotAgent.transform.position,
                botAimDir,
                botIsAiming,
                botUsesPistol,
                slot.Archetype,
                slot.CurrentHealth,
                slot.MaxHealth,
                inCooldown,
                ally != null ? (Vector3?)ally.NavAgent.transform.position : null,
                true);

            slot.LastObs = obs;
            slot.MlAgent.SetObservationInput(obs);
        }

        private void HandleWalkerAction(ZombieTacticalAction action)
        {
            if (isFsmBaselineMode || walkerSlot == null) return;
            currentMetrics.WalkerActionCounts[(int)action]++;
            ApplyMlDestination(walkerSlot, action);
        }

        private void HandleSpitterAction(ZombieTacticalAction action)
        {
            if (isFsmBaselineMode || spitterSlot == null) return;
            currentMetrics.SpitterActionCounts[(int)action]++;
            ApplyMlDestination(spitterSlot, action);
        }

        private void ApplyMlDestination(ZombieSlot slot, ZombieTacticalAction action)
        {
            if (slot.NavAgent == null || !slot.NavAgent.enabled || !slot.NavAgent.isOnNavMesh) return;
            if (slot.Archetype == ZombieArchetype.Spitter && slot.SpitterPrepTimer > 0f) return;

            Vector3 dest = slot.MlAgent.ResolveTacticalDestination(
                playerBotAgent.transform.position,
                botAimDir,
                slot.Archetype);
            slot.NavAgent.SetDestination(dest);
        }

        private void ApplyFsmBaselineDestination(ZombieSlot slot)
        {
            if (slot.NavAgent == null || !slot.NavAgent.enabled || !slot.NavAgent.isOnNavMesh) return;
            if (slot.Archetype == ZombieArchetype.Walker)
            {
                currentMetrics.WalkerActionCounts[(int)ZombieTacticalAction.DirectApproach]++;
                slot.NavAgent.isStopped = false;
                slot.NavAgent.SetDestination(playerBotAgent.transform.position);
            }
            else
            {
                currentMetrics.SpitterActionCounts[(int)ZombieTacticalAction.DirectApproach]++;
                if (slot.SpitterPrepTimer > 0f || slot.SpitterRecoveryTimer > 0f)
                {
                    slot.NavAgent.isStopped = true;
                }
                else
                {
                    slot.NavAgent.isStopped = false;
                    slot.NavAgent.SetDestination(playerBotAgent.transform.position);
                }
            }
        }

        private void AddSlotReward(ZombieSlot slot, float reward)
        {
            slot.EpisodeReward += reward;
            if (!isFsmBaselineMode && !isEvaluationMode)
            {
                slot.MlAgent.AddReward(reward);
            }
        }

        private bool HasArenaLOS(Vector3 fromPos, Vector3 toPos)
        {
            Vector3 a = fromPos + Vector3.up * 1.0f;
            Vector3 b = toPos + Vector3.up * 1.0f;
            Vector3 delta = b - a;
            float dist = delta.magnitude;
            if (dist <= 0.1f) return true;

            if (Physics.Raycast(a, delta / dist, out RaycastHit hit, dist, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null && hit.collider.gameObject.name.StartsWith("Pillar", StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }

        private Vector3 SampleSafeArenaPoint(float minRadiusFromCenter, float maxRadiusFromCenter)
        {
            Vector3 center = transform.position;
            for (int i = 0; i < 24; i++)
            {
                float angle = NextRange(0f, Mathf.PI * 2f);
                float r = NextRange(minRadiusFromCenter, maxRadiusFromCenter);
                Vector3 candidate = center + new Vector3(Mathf.Cos(angle) * r, 0.05f, Mathf.Sin(angle) * r);
                candidate = ClampToArena(candidate);
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 1.8f, NavMesh.AllAreas))
                {
                    return hit.position;
                }
            }
            return center;
        }

        private Vector3 SamplePointRingAround(Vector3 pivot, float minDist, float maxDist)
        {
            for (int i = 0; i < 32; i++)
            {
                float angle = NextRange(0f, Mathf.PI * 2f);
                float r = NextRange(minDist, maxDist);
                Vector3 candidate = pivot + new Vector3(Mathf.Cos(angle) * r, 0.05f, Mathf.Sin(angle) * r);
                candidate = ClampToArena(candidate);
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2.0f, NavMesh.AllAreas))
                {
                    if (PlanarDistance(hit.position, pivot) >= minDist * 0.75f)
                    {
                        return hit.position;
                    }
                }
            }
            return SampleSafeArenaPoint(5.0f, ArenaWalkHalfExtent);
        }

        private Vector3 ClampToArena(Vector3 worldPos)
        {
            Vector3 c = transform.position;
            return new Vector3(
                Mathf.Clamp(worldPos.x, c.x - ArenaWalkHalfExtent, c.x + ArenaWalkHalfExtent),
                c.y + 0.05f,
                Mathf.Clamp(worldPos.z, c.z - ArenaWalkHalfExtent, c.z + ArenaWalkHalfExtent));
        }

        private static void WarpAgentSafe(NavMeshAgent nav, Vector3 pos)
        {
            if (nav == null) return;
            if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 3.0f, NavMesh.AllAreas))
            {
                pos = hit.position;
            }
            if (!nav.enabled || !nav.isOnNavMesh)
            {
                nav.enabled = false;
                nav.transform.position = pos;
                nav.enabled = true;
            }
            if (nav.isOnNavMesh) nav.Warp(pos);
            else nav.transform.position = pos;
        }

        private static float PlanarDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private float NextFloat() => (float)arenaRng.NextDouble();
        private float NextRange(float min, float max) => min + (float)arenaRng.NextDouble() * (max - min);
    }
}
