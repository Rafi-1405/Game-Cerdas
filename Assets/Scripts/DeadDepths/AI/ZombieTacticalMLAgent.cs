using System;
using System.Collections.Generic;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;
using UnityEngine.AI;
using DeadDepths.Player;

namespace DeadDepths.AI
{
    public enum ZombieTacticalAction
    {
        DirectApproach = 0,
        FlankLeft = 1,
        FlankRight = 2,
        RetreatKite = 3,
        StrafeEvade = 4
    }

    /// <summary>
    /// Normalized 10-feature combat observation payload shared verbatim between
    /// live DeadDepths gameplay and the headless PPO training arena (zero train-serve skew).
    /// </summary>
    public struct TacticalObservationInput
    {
        public float NormDistToPlayer;       // 1. [0, 1] planar distance / 16m
        public float PlayerAimDot;           // 2. [-1, +1] dot(playerAimDir, dirPlayerToZombie)
        public float PlayerAimSide;          // 3. [-1, +1] cross(playerAimDir, dirPlayerToZombie).y
        public float PlayerIsAiming;         // 4. {0, 1}
        public float PlayerWeaponIsPistol;   // 5. {0, 1}
        public float ArchetypeId;            // 6. 0.0 Walker, 0.5 Spitter, 1.0 Charger
        public float ZombieHealthRatio;      // 7. [0, 1]
        public float IsInCooldownOrRecovery; // 8. {0, 1}
        public float NearestAllySide;        // 9. [-1, +1] nearest ally within 6m projected onto zombie right axis
        public float NavClearanceBias;       // 10. [-1, +1] right vs left NavMesh raycast clearance (3.5m)
    }

    /// <summary>
    /// Lightweight ML-Agents PPO Tactical Combat Brain attached to DeadDepths zombies.
    /// Operates strictly as a discrete tactical advisor (5 actions) over NavMesh.SamplePosition
    /// so zombies never get stuck on PCG obstacles and fall back seamlessly to FSM when disabled.
    /// </summary>
    [RequireComponent(typeof(BehaviorParameters))]
    public class ZombieTacticalMLAgent : Agent
    {
        public const string TacticalBehaviorName = "ZombieTactical";
        public const string TacticalModelAssetPath = "Assets/MLAgents/Models/ZombieTacticalBrain.onnx";
        public const int ObservationSize = 10;
        public const int DiscreteActionCount = 5;
        public const float DefaultDecisionInterval = 0.25f;
        public const float NormalizationDistance = 16.0f;
        public const float AllyScanRadius = 6.0f;
        public const float NavProbeDistance = 3.5f;

        /// <summary>
        /// Global runtime toggle (exposed in [F1] Debug Mode) for live ML ON vs FSM-Only comparison.
        /// Default ON per user-approved design.
        /// </summary>
        public static bool GlobalMlTacticsEnabled { get; set; } = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            GlobalMlTacticsEnabled = true;
        }

        [SerializeField] private float decisionInterval = DefaultDecisionInterval;

        private BehaviorParameters behaviorParameters;
        private TacticalObservationInput cachedObs;
        private float decisionCooldownTimer;
        private bool hasPendingDecision;
        private bool hasUnappliedAction;
        private bool isTrainingMode;

        public ZombieTacticalAction CurrentAction { get; private set; } = ZombieTacticalAction.DirectApproach;
        public bool HasReceivedAction { get; private set; }
        public TacticalObservationInput LastObservation => cachedObs;
        public float DecisionInterval => Mathf.Max(0.05f, decisionInterval);

        public BehaviorParameters BehaviorParams
        {
            get
            {
                if (behaviorParameters == null) behaviorParameters = GetComponent<BehaviorParameters>();
                return behaviorParameters;
            }
        }

        public bool HasValidModel
        {
            get
            {
                var bp = BehaviorParams;
                return bp != null && bp.Model != null;
            }
        }

        public string CurrentActionShortLabel => GetShortLabel(CurrentAction);

        public event Action<ZombieTacticalAction> OnTacticalActionSelected;

        public static string GetShortLabel(ZombieTacticalAction action)
        {
            switch (action)
            {
                case ZombieTacticalAction.DirectApproach: return "APPROACH";
                case ZombieTacticalAction.FlankLeft: return "FLANK_L";
                case ZombieTacticalAction.FlankRight: return "FLANK_R";
                case ZombieTacticalAction.RetreatKite: return "KITE";
                case ZombieTacticalAction.StrafeEvade: return "EVADE";
                default: return "FSM";
            }
        }

        public static float EncodeArchetype(ZombieArchetype archetype)
        {
            switch (archetype)
            {
                case ZombieArchetype.Spitter: return 0.5f;
                case ZombieArchetype.Charger: return 1.0f;
                case ZombieArchetype.Walker:
                default: return 0.0f;
            }
        }

        protected override void Awake()
        {
            behaviorParameters = GetComponent<BehaviorParameters>();
            // Guard against InferenceOnly without a ModelAsset (prevents ML-Agents startup exception)
            if (behaviorParameters != null &&
                behaviorParameters.BehaviorType == BehaviorType.InferenceOnly &&
                behaviorParameters.Model == null)
            {
                behaviorParameters.BehaviorType = BehaviorType.HeuristicOnly;
            }
            base.Awake();
        }

        public override void Initialize()
        {
            behaviorParameters = GetComponent<BehaviorParameters>();
            CurrentAction = ZombieTacticalAction.DirectApproach;
            HasReceivedAction = false;
            decisionCooldownTimer = 0f;
            hasPendingDecision = false;
            hasUnappliedAction = false;
        }

        public void SetTrainingMode(bool training)
        {
            isTrainingMode = training;
        }

        public void ResetCombatDecisionState()
        {
            CurrentAction = ZombieTacticalAction.DirectApproach;
            HasReceivedAction = false;
            decisionCooldownTimer = 0f;
            hasPendingDecision = false;
            hasUnappliedAction = false;
        }

        /// <summary>
        /// Returns true once when a newly inferred action has arrived via OnActionReceived
        /// (or EditMode heuristic) so ZombieController can immediately repath with zero stale lag.
        /// </summary>
        public bool ConsumeActionUpdated()
        {
            if (!hasUnappliedAction) return false;
            hasUnappliedAction = false;
            return true;
        }

        public void SetObservationInput(in TacticalObservationInput input)
        {
            cachedObs = input;
        }

        /// <summary>
        /// Builds the exact 10 normalized vector observations from world-space actor data.
        /// Used identically by both live gameplay (ZombieController) and headless PPO training.
        /// </summary>
        public static TacticalObservationInput BuildObservationInput(
            Vector3 selfPos,
            Vector3 playerPos,
            Vector3 playerAimDir,
            bool playerIsAiming,
            bool playerWeaponIsPistol,
            ZombieArchetype archetype,
            float currentHealth,
            float maxHealth,
            bool isInCooldownOrRecovery,
            Vector3? nearestAllyPos,
            bool sampleNavMeshClearance = true)
        {
            Vector3 toPlayer = playerPos - selfPos;
            toPlayer.y = 0f;
            float dist = toPlayer.magnitude;
            Vector3 dirZombieToPlayer = dist > 0.001f ? toPlayer / dist : Vector3.forward;
            Vector3 dirPlayerToZombie = -dirZombieToPlayer;

            Vector3 flatAim = new Vector3(playerAimDir.x, 0f, playerAimDir.z);
            if (flatAim.sqrMagnitude < 0.0001f)
            {
                flatAim = dirPlayerToZombie;
            }
            else
            {
                flatAim.Normalize();
            }

            float normDist = Mathf.Clamp01(dist / NormalizationDistance);
            float aimDot = Mathf.Clamp(Vector3.Dot(flatAim, dirPlayerToZombie), -1f, 1f);
            float aimSide = Mathf.Clamp(Vector3.Cross(flatAim, dirPlayerToZombie).y, -1f, 1f);

            // Zombie's right axis when facing the player
            Vector3 rightAxis = Vector3.Cross(Vector3.up, dirZombieToPlayer);
            if (rightAxis.sqrMagnitude < 0.0001f) rightAxis = Vector3.right;
            else rightAxis.Normalize();

            float allySide = 0f;
            if (nearestAllyPos.HasValue)
            {
                Vector3 toAlly = nearestAllyPos.Value - selfPos;
                toAlly.y = 0f;
                float allyDist = toAlly.magnitude;
                if (allyDist > 0.01f && allyDist <= AllyScanRadius)
                {
                    float proximityWeight = Mathf.Clamp01(1f - (allyDist / AllyScanRadius) * 0.35f);
                    allySide = Mathf.Clamp(Vector3.Dot(rightAxis, toAlly / allyDist) * proximityWeight, -1f, 1f);
                }
            }

            float navBias = sampleNavMeshClearance ? ComputeNavClearanceBias(selfPos, rightAxis) : 0f;

            return new TacticalObservationInput
            {
                NormDistToPlayer = Sanitize(normDist, 0f, 1f),
                PlayerAimDot = Sanitize(aimDot, -1f, 1f),
                PlayerAimSide = Sanitize(aimSide, -1f, 1f),
                PlayerIsAiming = playerIsAiming ? 1f : 0f,
                PlayerWeaponIsPistol = playerWeaponIsPistol ? 1f : 0f,
                ArchetypeId = EncodeArchetype(archetype),
                ZombieHealthRatio = Sanitize(maxHealth > 0.001f ? currentHealth / maxHealth : 0f, 0f, 1f),
                IsInCooldownOrRecovery = isInCooldownOrRecovery ? 1f : 0f,
                NearestAllySide = Sanitize(allySide, -1f, 1f),
                NavClearanceBias = Sanitize(navBias, -1f, 1f)
            };
        }

        public static float ComputeNavClearanceBias(Vector3 selfPos, Vector3 rightAxis)
        {
            Vector3 origin = selfPos;
            if (NavMesh.SamplePosition(selfPos, out NavMeshHit startHit, 1.5f, NavMesh.AllAreas))
            {
                origin = startHit.position;
            }
            else
            {
                return 0f;
            }

            float rightClear = 1f;
            if (NavMesh.Raycast(origin, origin + rightAxis * NavProbeDistance, out NavMeshHit hitR, NavMesh.AllAreas))
            {
                rightClear = Mathf.Clamp01(hitR.distance / NavProbeDistance);
            }

            float leftClear = 1f;
            if (NavMesh.Raycast(origin, origin - rightAxis * NavProbeDistance, out NavMeshHit hitL, NavMesh.AllAreas))
            {
                leftClear = Mathf.Clamp01(hitL.distance / NavProbeDistance);
            }

            return Mathf.Clamp(rightClear - leftClear, -1f, 1f);
        }

        public static Vector3? FindNearestActiveAllyPosition(ZombieController self)
        {
            if (self == null) return null;
            IReadOnlyList<ZombieController> all = ZombieController.ActiveZombies;
            if (all == null || all.Count <= 1) return null;

            Vector3 selfPos = self.transform.position;
            float maxSqr = AllyScanRadius * AllyScanRadius;
            float bestSqr = maxSqr;
            Vector3? bestPos = null;

            for (int i = 0; i < all.Count; i++)
            {
                var other = all[i];
                if (other == null || other == self || other.IsDead) continue;
                Vector3 delta = other.transform.position - selfPos;
                delta.y = 0f;
                float sqr = delta.sqrMagnitude;
                if (sqr > 0.0001f && sqr < bestSqr)
                {
                    bestSqr = sqr;
                    bestPos = other.transform.position;
                }
            }

            return bestPos;
        }

        /// <summary>
        /// Called by ZombieController during Chase / SpitterPhase.Recovery to update observations
        /// and request a PPO decision at a bounded cadence (0.25s).
        /// </summary>
        public bool TickCombatDecision(
            ZombieController owner,
            Transform playerTransform,
            DeadDepthsPlayerController playerCtrl,
            bool isInCooldownOrRecovery,
            float deltaTime)
        {
            if (owner == null || playerTransform == null) return false;

            decisionCooldownTimer -= Mathf.Max(0f, deltaTime);
            if (hasPendingDecision)
            {
                // Avoid spamming RequestDecision() across multiple Update() frames before FixedUpdate() steps Academy
                if (decisionCooldownTimer > -0.10f)
                {
                    return false;
                }
                hasPendingDecision = false;
            }
            if (decisionCooldownTimer > 0f)
            {
                return false;
            }

            decisionCooldownTimer = DecisionInterval;

            Vector3 playerAimDir = playerCtrl != null ? playerCtrl.LastValidAimDir : playerTransform.forward;
            if (playerAimDir.sqrMagnitude < 0.001f) playerAimDir = playerTransform.forward;

            bool isAiming = playerCtrl != null && (playerCtrl.IsAiming || playerCtrl.CurrentAimedZombie == owner);
            bool isPistol = playerCtrl != null && playerCtrl.ActiveWeapon == WeaponType.Pistol;
            Vector3? nearestAlly = FindNearestActiveAllyPosition(owner);

            cachedObs = BuildObservationInput(
                owner.transform.position,
                playerTransform.position,
                playerAimDir,
                isAiming,
                isPistol,
                owner.Archetype,
                owner.CurrentHealth,
                owner.AiConfig.MaxHealth,
                isInCooldownOrRecovery,
                nearestAlly,
                true);

            if (Application.isPlaying)
            {
                hasPendingDecision = true;
                RequestDecision();
            }
            else
            {
                // Deterministic fallback when invoked directly in EditMode tests
                CurrentAction = ComputeHeuristicAction(cachedObs);
                HasReceivedAction = true;
                hasUnappliedAction = true;
            }

            return true;
        }

        public override void OnEpisodeBegin()
        {
            if (isTrainingMode)
            {
                CurrentAction = ZombieTacticalAction.DirectApproach;
                HasReceivedAction = false;
            }
        }

        public override void CollectObservations(VectorSensor sensor)
        {
            WriteObservations(sensor, cachedObs);
        }

        public static void WriteObservations(VectorSensor sensor, in TacticalObservationInput obs)
        {
            sensor.AddObservation(Sanitize(obs.NormDistToPlayer, 0f, 1f));
            sensor.AddObservation(Sanitize(obs.PlayerAimDot, -1f, 1f));
            sensor.AddObservation(Sanitize(obs.PlayerAimSide, -1f, 1f));
            sensor.AddObservation(Sanitize(obs.PlayerIsAiming, 0f, 1f));
            sensor.AddObservation(Sanitize(obs.PlayerWeaponIsPistol, 0f, 1f));
            sensor.AddObservation(Sanitize(obs.ArchetypeId, 0f, 1f));
            sensor.AddObservation(Sanitize(obs.ZombieHealthRatio, 0f, 1f));
            sensor.AddObservation(Sanitize(obs.IsInCooldownOrRecovery, 0f, 1f));
            sensor.AddObservation(Sanitize(obs.NearestAllySide, -1f, 1f));
            sensor.AddObservation(Sanitize(obs.NavClearanceBias, -1f, 1f));
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            if (actions.DiscreteActions.Length < 1) return;
            int raw = Mathf.Clamp(actions.DiscreteActions[0], 0, DiscreteActionCount - 1);
            hasPendingDecision = false;
            CurrentAction = (ZombieTacticalAction)raw;
            HasReceivedAction = true;
            hasUnappliedAction = true;
            OnTacticalActionSelected?.Invoke(CurrentAction);
        }

        public override void Heuristic(in ActionBuffers actionsOut)
        {
            var discrete = actionsOut.DiscreteActions;
            if (discrete.Length < 1) return;
            discrete[0] = (int)ComputeHeuristicAction(cachedObs);
        }

        public static ZombieTacticalAction ComputeHeuristicAction(in TacticalObservationInput obs)
        {
            bool isSpitter = obs.ArchetypeId >= 0.25f && obs.ArchetypeId < 0.75f;
            float dist = obs.NormDistToPlayer * NormalizationDistance;

            if (obs.PlayerWeaponIsPistol > 0.5f && obs.PlayerIsAiming > 0.5f && obs.PlayerAimDot > 0.85f)
            {
                return ZombieTacticalAction.StrafeEvade;
            }

            if (isSpitter)
            {
                if (dist < 5.5f || (obs.IsInCooldownOrRecovery > 0.5f && dist < 8.0f))
                {
                    return ZombieTacticalAction.RetreatKite;
                }
                if (dist > 10.5f)
                {
                    return ZombieTacticalAction.DirectApproach;
                }
                return obs.NavClearanceBias >= 0f ? ZombieTacticalAction.FlankRight : ZombieTacticalAction.FlankLeft;
            }

            // Walker heuristic: spread away from nearby ally or flank outside frontal arc
            if (Mathf.Abs(obs.NearestAllySide) > 0.25f)
            {
                return obs.NearestAllySide > 0f ? ZombieTacticalAction.FlankLeft : ZombieTacticalAction.FlankRight;
            }
            if (dist > 2.5f && dist < 8.5f && obs.PlayerAimDot > 0.65f)
            {
                return obs.NavClearanceBias >= 0f ? ZombieTacticalAction.FlankRight : ZombieTacticalAction.FlankLeft;
            }
            return ZombieTacticalAction.DirectApproach;
        }

        /// <summary>
        /// Projects the current discrete tactical action onto a guaranteed valid NavMesh destination.
        /// Never returns NaN or an off-NavMesh coordinate.
        /// </summary>
        public Vector3 ResolveTacticalDestination(Vector3 playerPos, Vector3 playerAimDir, ZombieArchetype archetype)
        {
            return ResolveTacticalDestination(transform.position, playerPos, playerAimDir, CurrentAction, archetype, cachedObs.NavClearanceBias);
        }

        public static Vector3 ResolveTacticalDestination(
            Vector3 selfPos,
            Vector3 playerPos,
            Vector3 playerAimDir,
            ZombieTacticalAction action,
            ZombieArchetype archetype,
            float navClearanceBias = 0f)
        {
            if (IsInvalidVector(selfPos)) selfPos = Vector3.zero;
            if (IsInvalidVector(playerPos)) playerPos = selfPos;

            Vector3 toPlayer = playerPos - selfPos;
            toPlayer.y = 0f;
            float dist = toPlayer.magnitude;
            Vector3 dirToPlayer = dist > 0.001f ? toPlayer / dist : Vector3.forward;

            Vector3 rightAxis = Vector3.Cross(Vector3.up, dirToPlayer);
            if (rightAxis.sqrMagnitude < 0.0001f) rightAxis = Vector3.right;
            else rightAxis.Normalize();

            Vector3 flatAim = new Vector3(playerAimDir.x, 0f, playerAimDir.z);
            if (flatAim.sqrMagnitude < 0.0001f) flatAim = -dirToPlayer;
            else flatAim.Normalize();

            Vector3 candidate = playerPos;
            bool isSpitter = archetype == ZombieArchetype.Spitter;

            switch (action)
            {
                case ZombieTacticalAction.DirectApproach:
                    candidate = playerPos;
                    break;

                case ZombieTacticalAction.FlankLeft:
                case ZombieTacticalAction.FlankRight:
                {
                    // Distinct lateral flanking arc:
                    // - Walker: wide curving approach at mid-range that swoops into the player's side/back (<2.2m) up close
                    // - Spitter: pure lateral orbit (0 radial advance/retreat), so RetreatKite & DirectApproach own range control
                    float sideSign = action == ZombieTacticalAction.FlankRight ? 1f : -1f;
                    float lateralOffset = isSpitter
                        ? Mathf.Clamp(dist * 0.55f, 2.6f, 4.5f)
                        : Mathf.Clamp(dist * 0.48f, 1.3f, 3.8f);
                    float forwardAdvance = isSpitter
                        ? 0f
                        : Mathf.Clamp(dist * 0.72f, 1.6f, 4.2f);
                    candidate = selfPos + dirToPlayer * forwardAdvance + rightAxis * (sideSign * lateralOffset);
                    break;
                }

                case ZombieTacticalAction.RetreatKite:
                {
                    // Pure rapid radial disengagement with subtle clearance bias to avoid backing into corners
                    float retreatDist = isSpitter ? 5.5f : 4.5f;
                    float lateralNudge = Mathf.Clamp(navClearanceBias, -1f, 1f) * 1.2f;
                    candidate = selfPos - dirToPlayer * retreatDist + rightAxis * lateralNudge;
                    break;
                }

                case ZombieTacticalAction.StrafeEvade:
                {
                    // Crisp perpendicular dodge directly out of player's aim ray (shortest escape from Pistol lock)
                    Vector3 aimRight = Vector3.Cross(Vector3.up, flatAim);
                    if (aimRight.sqrMagnitude < 0.0001f) aimRight = rightAxis;
                    else aimRight.Normalize();

                    Vector3 dirPlayerToSelf = -dirToPlayer;
                    float aimSide = Vector3.Cross(flatAim, dirPlayerToSelf).y;
                    // When facing player, rightAxis ~= -aimRight, so positive navClearanceBias maps to -aimRight
                    float evadeSign = Mathf.Abs(aimSide) >= 0.08f
                        ? Mathf.Sign(aimSide)
                        : (navClearanceBias >= 0f ? -1f : 1f);

                    Vector3 spacingOffset = isSpitter
                        ? (dist < 5.5f ? -dirToPlayer * 1.4f : Vector3.zero)
                        : (dist > 2.4f ? dirToPlayer * 0.8f : Vector3.zero);

                    candidate = selfPos + aimRight * (evadeSign * 4.5f) + spacingOffset;
                    break;
                }
            }

            candidate.y = selfPos.y;

            if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
            {
                return hit.position;
            }

            // Secondary fallback: midpoint between self and candidate
            Vector3 midpoint = Vector3.Lerp(selfPos, candidate, 0.5f);
            if (NavMesh.SamplePosition(midpoint, out NavMeshHit midHit, 2.5f, NavMesh.AllAreas))
            {
                return midHit.position;
            }

            // Tertiary fallback: direct player position on NavMesh
            if (NavMesh.SamplePosition(playerPos, out NavMeshHit playerHit, 2.5f, NavMesh.AllAreas))
            {
                return playerHit.position;
            }

            return selfPos;
        }

        private static float Sanitize(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            return Mathf.Clamp(value, min, max);
        }

        private static bool IsInvalidVector(Vector3 v)
        {
            return float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
                   float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z);
        }
    }
}
