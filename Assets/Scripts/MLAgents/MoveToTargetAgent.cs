using System;
using System.Globalization;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace DeadDepths.MLAgentsLab
{
    /// <summary>
    /// Unity ML-Agents PPO Agent ("MoveToTarget") for Praktikum 14.
    /// Uses 5 continuous observations (dirX, dirZ, normalizedDist, velX, velZ),
    /// 2 continuous actions (MoveX, MoveZ in [-1, +1]), Rigidbody physics on an open 3D platform,
    /// Zombie visual locomotion + TrailRenderer, and configurable Step Penalty (-0.001 vs -0.005).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(CapsuleCollider))]
    [RequireComponent(typeof(BehaviorParameters))]
    [RequireComponent(typeof(DecisionRequester))]
    public class MoveToTargetAgent : Agent
    {
        public enum EpisodeOutcome
        {
            None = 0,
            ReachedTarget = 1,
            FellOff = 2,
            MaxStepTimeout = 3
        }

        [Header("Arena & Spawn")]
        [SerializeField] private Transform targetTransform;
        [SerializeField] private float arenaHalfExtent = 6.0f;
        [SerializeField] private float spawnMargin = 0.8f;
        [SerializeField] private float minTargetSpawnDistance = 3.0f;
        [SerializeField] private float fallThresholdY = -1.2f;
        [SerializeField] private float targetReachDistance = 1.25f;

        [Header("Locomotion & Rewards")]
        [SerializeField] private float moveForce = 24f;
        [SerializeField] private float maxHorizontalSpeed = 6.5f;
        [SerializeField] private float stepPenalty = -0.001f;

        [Header("Visuals (Zombie & Trail)")]
        [SerializeField] private Transform visualRoot;
        [SerializeField] private Animator zombieAnimator;
        [SerializeField] private TrailRenderer pathTrail;
        [SerializeField] private Renderer platformFloorRenderer;

        private static readonly int HashSpeed = Animator.StringToHash("Speed");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private Rigidbody rb;
        private BehaviorParameters behaviorParameters;
        private DecisionRequester decisionRequester;
        private MaterialPropertyBlock floorMpb;
        private Color baseFloorColor = new Color(0.18f, 0.20f, 0.23f, 1f);
        private float floorFlashTimer;
        private Color floorFlashColor;

        private bool episodeEndedExplicitly;
        private int trackedStepCount;
        private float trackedCumulativeReward;

        public Transform TargetTransform => targetTransform;
        public float ArenaHalfExtent => arenaHalfExtent;
        public float MaxHorizontalSpeed => maxHorizontalSpeed;
        public float StepPenalty => stepPenalty;
        public BehaviorParameters BehaviorParams => behaviorParameters;
        public DecisionRequester Requester => decisionRequester;

        // Live telemetry for HUD
        public float CurrentDirX { get; private set; }
        public float CurrentDirZ { get; private set; }
        public float CurrentNormalizedDist { get; private set; }
        public float CurrentVelX { get; private set; }
        public float CurrentVelZ { get; private set; }
        public float LastActionX { get; private set; }
        public float LastActionZ { get; private set; }
        public float LiveCumulativeReward => trackedCumulativeReward;
        public int LiveStepCount => trackedStepCount;

        // Episode statistics
        public EpisodeOutcome LastOutcome { get; private set; } = EpisodeOutcome.None;
        public float LastCompletedReward { get; private set; }
        public int LastCompletedSteps { get; private set; }
        public int TotalEpisodesCompleted { get; private set; }
        public int TotalSuccesses { get; private set; }
        public int TotalFalls { get; private set; }
        public int TotalTimeouts { get; private set; }

        public event Action<MoveToTargetAgent, EpisodeOutcome, float, int> OnEpisodeCompleted;

        public override void Initialize()
        {
            rb = GetComponent<Rigidbody>();
            behaviorParameters = GetComponent<BehaviorParameters>();
            decisionRequester = GetComponent<DecisionRequester>();

            if (rb != null)
            {
                rb.constraints = RigidbodyConstraints.FreezeRotation;
                if (rb.linearDamping < 1.0f)
                {
                    rb.linearDamping = 2.5f;
                }
            }

            if (visualRoot == null)
            {
                var modelTr = transform.Find("ZombieModel");
                if (modelTr != null) visualRoot = modelTr;
            }

            if (zombieAnimator == null && visualRoot != null)
            {
                zombieAnimator = visualRoot.GetComponentInChildren<Animator>();
            }

            if (pathTrail == null)
            {
                pathTrail = GetComponentInChildren<TrailRenderer>();
            }

            if (platformFloorRenderer != null)
            {
                floorMpb = new MaterialPropertyBlock();
                if (platformFloorRenderer.sharedMaterial != null)
                {
                    if (platformFloorRenderer.sharedMaterial.HasProperty(BaseColorId))
                        baseFloorColor = platformFloorRenderer.sharedMaterial.GetColor(BaseColorId);
                    else if (platformFloorRenderer.sharedMaterial.HasProperty(ColorId))
                        baseFloorColor = platformFloorRenderer.sharedMaterial.GetColor(ColorId);
                }
            }

            ApplyCommandLineOverrides();
        }

        private void ApplyCommandLineOverrides()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.StartsWith("--step-penalty=", StringComparison.OrdinalIgnoreCase))
                {
                    string valStr = arg.Substring("--step-penalty=".Length);
                    if (float.TryParse(valStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                    {
                        stepPenalty = parsed;
                    }
                }
                else if (string.Equals(arg, "--step-penalty", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                    {
                        stepPenalty = parsed;
                    }
                }
            }
        }

        public void SetStepPenalty(float value)
        {
            stepPenalty = value;
        }

        public void SetTrailVisible(bool visible)
        {
            if (pathTrail != null)
            {
                pathTrail.emitting = visible;
                pathTrail.enabled = visible;
                if (!visible) pathTrail.Clear();
            }
        }

        public void ResetStats()
        {
            LastOutcome = EpisodeOutcome.None;
            LastCompletedReward = 0f;
            LastCompletedSteps = 0;
            TotalEpisodesCompleted = 0;
            TotalSuccesses = 0;
            TotalFalls = 0;
            TotalTimeouts = 0;
        }

        public void ForceManualReset()
        {
            // Prevent OnEpisodeBegin from attributing an aborted manual reset as MaxStepTimeout
            episodeEndedExplicitly = true;
            EndEpisode();
        }

        public override void OnEpisodeBegin()
        {
            // If MaxStep expired without explicit EndEpisode(), record timeout outcome here
            if (!episodeEndedExplicitly && trackedStepCount > 0)
            {
                RecordOutcome(EpisodeOutcome.MaxStepTimeout, trackedCumulativeReward, trackedStepCount);
            }

            episodeEndedExplicitly = false;
            trackedStepCount = 0;
            trackedCumulativeReward = 0f;
            LastActionX = 0f;
            LastActionZ = 0f;

            if (rb == null) rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            float safeExtent = Mathf.Max(1.5f, arenaHalfExtent - spawnMargin);
            Vector3 agentLocalPos = new Vector3(
                UnityEngine.Random.Range(-safeExtent, safeExtent),
                0.05f,
                UnityEngine.Random.Range(-safeExtent, safeExtent));
            transform.localPosition = agentLocalPos;

            if (targetTransform != null)
            {
                Vector3 targetLocalPos = agentLocalPos;
                for (int attempt = 0; attempt < 32; attempt++)
                {
                    Vector3 candidate = new Vector3(
                        UnityEngine.Random.Range(-safeExtent, safeExtent),
                        0.05f,
                        UnityEngine.Random.Range(-safeExtent, safeExtent));
                    float dist = Vector2.Distance(
                        new Vector2(candidate.x, candidate.z),
                        new Vector2(agentLocalPos.x, agentLocalPos.z));
                    targetLocalPos = candidate;
                    if (dist >= minTargetSpawnDistance) break;
                }
                targetTransform.localPosition = targetLocalPos;
            }

            if (visualRoot != null)
            {
                Vector3 toTarget = targetTransform != null
                    ? targetTransform.localPosition - transform.localPosition
                    : Vector3.forward;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 0.001f)
                {
                    // Start facing neutral random angle or away slightly so turning looks natural
                    float randomYaw = UnityEngine.Random.Range(0f, 360f);
                    visualRoot.localRotation = Quaternion.Euler(0f, randomYaw, 0f);
                }
            }

            if (zombieAnimator != null)
            {
                zombieAnimator.SetFloat(HashSpeed, 0f);
            }

            if (pathTrail != null)
            {
                pathTrail.Clear();
            }

            Physics.SyncTransforms();
        }

        public override void CollectObservations(VectorSensor sensor)
        {
            Vector3 flatDelta = Vector3.zero;
            if (targetTransform != null)
            {
                Vector3 delta = targetTransform.localPosition - transform.localPosition;
                flatDelta = new Vector3(delta.x, 0f, delta.z);
            }

            float distance = flatDelta.magnitude;
            Vector3 dirToTarget = distance > 0.0001f ? flatDelta / distance : Vector3.zero;
            float normDist = distance / Mathf.Max(0.1f, arenaHalfExtent * 2f);

            Vector3 vel = rb != null ? rb.linearVelocity : Vector3.zero;
            float normVelX = Mathf.Clamp(vel.x / Mathf.Max(0.1f, maxHorizontalSpeed), -1f, 1f);
            float normVelZ = Mathf.Clamp(vel.z / Mathf.Max(0.1f, maxHorizontalSpeed), -1f, 1f);

            // Exact 5 Vector Values required by specification
            sensor.AddObservation(dirToTarget.x); // 1. Arah relatif target X
            sensor.AddObservation(dirToTarget.z); // 2. Arah relatif target Z
            sensor.AddObservation(normDist);      // 3. Jarak menuju target (ternormalisasi)
            sensor.AddObservation(normVelX);      // 4. Velocity agent X
            sensor.AddObservation(normVelZ);      // 5. Velocity agent Z

            CurrentDirX = dirToTarget.x;
            CurrentDirZ = dirToTarget.z;
            CurrentNormalizedDist = normDist;
            CurrentVelX = normVelX;
            CurrentVelZ = normVelZ;
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            if (episodeEndedExplicitly) return;
            if (actions.ContinuousActions.Length < 2) return;

            trackedStepCount++;

            float moveX = Mathf.Clamp(actions.ContinuousActions[0], -1f, 1f);
            float moveZ = Mathf.Clamp(actions.ContinuousActions[1], -1f, 1f);
            LastActionX = moveX;
            LastActionZ = moveZ;

            if (rb != null)
            {
                Vector3 desiredForce = new Vector3(moveX, 0f, moveZ) * moveForce;
                rb.AddForce(desiredForce, ForceMode.Acceleration);

                Vector3 horizVel = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
                if (horizVel.magnitude > maxHorizontalSpeed)
                {
                    horizVel = horizVel.normalized * maxHorizontalSpeed;
                    rb.linearVelocity = new Vector3(horizVel.x, rb.linearVelocity.y, horizVel.z);
                }
            }

            // Step penalty encourages fast, direct trajectories
            AddReward(stepPenalty);
            trackedCumulativeReward = GetCumulativeReward();

            // Fall detection (open 3D platform without walls)
            if (transform.localPosition.y < fallThresholdY)
            {
                CompleteEpisode(EpisodeOutcome.FellOff, -1.0f);
                return;
            }

            // Distance-based reach check complements Trigger collider
            if (targetTransform != null && transform.localPosition.y > -0.5f)
            {
                Vector3 delta = targetTransform.localPosition - transform.localPosition;
                float flatDist = new Vector2(delta.x, delta.z).magnitude;
                if (flatDist <= targetReachDistance)
                {
                    CompleteEpisode(EpisodeOutcome.ReachedTarget, 1.0f);
                }
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (episodeEndedExplicitly || targetTransform == null) return;
            if (transform.localPosition.y <= -0.5f) return;

            if (other.transform == targetTransform || other.transform.IsChildOf(targetTransform))
            {
                CompleteEpisode(EpisodeOutcome.ReachedTarget, 1.0f);
            }
        }

        private void CompleteEpisode(EpisodeOutcome outcome, float terminalReward)
        {
            if (episodeEndedExplicitly) return;
            episodeEndedExplicitly = true;

            SetReward(terminalReward);
            trackedCumulativeReward = GetCumulativeReward();

            if (outcome == EpisodeOutcome.ReachedTarget)
            {
                TriggerFloorFlash(new Color(0.18f, 0.78f, 0.42f, 1f));
            }
            else if (outcome == EpisodeOutcome.FellOff)
            {
                TriggerFloorFlash(new Color(0.85f, 0.22f, 0.22f, 1f));
            }

            RecordOutcome(outcome, trackedCumulativeReward, trackedStepCount);
            EndEpisode();
        }

        private void RecordOutcome(EpisodeOutcome outcome, float finalReward, int steps)
        {
            LastOutcome = outcome;
            LastCompletedReward = finalReward;
            LastCompletedSteps = steps;
            TotalEpisodesCompleted++;

            switch (outcome)
            {
                case EpisodeOutcome.ReachedTarget:
                    TotalSuccesses++;
                    break;
                case EpisodeOutcome.FellOff:
                    TotalFalls++;
                    break;
                case EpisodeOutcome.MaxStepTimeout:
                    TotalTimeouts++;
                    break;
            }

            OnEpisodeCompleted?.Invoke(this, outcome, finalReward, steps);
        }

        public override void Heuristic(in ActionBuffers actionsOut)
        {
            var cont = actionsOut.ContinuousActions;
            if (cont.Length < 2) return;
            float x = 0f;
            float z = 0f;

#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) x -= 1f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) z += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) z -= 1f;
            }
#else
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) x += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) x -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) z += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) z -= 1f;
#endif

            Vector2 dir = new Vector2(x, z);
            if (dir.sqrMagnitude > 1f) dir.Normalize();

            cont[0] = Mathf.Clamp(dir.x, -1f, 1f);
            cont[1] = Mathf.Clamp(dir.y, -1f, 1f);
        }

        private void Update()
        {
            UpdateZombieVisuals();
            UpdateFloorFlash();
        }

        private void UpdateZombieVisuals()
        {
            if (rb == null) return;

            Vector3 horizVel = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            float speed = horizVel.magnitude;

            if (visualRoot != null && speed > 0.15f)
            {
                Quaternion targetRot = Quaternion.LookRotation(horizVel.normalized, Vector3.up);
                visualRoot.rotation = Quaternion.Slerp(visualRoot.rotation, targetRot, Mathf.Clamp01(Time.deltaTime * 14f));
            }

            if (zombieAnimator != null)
            {
                // Zombie.controller BlendTree: 0 = Idle, 0.9 = Walk, 2.3 = Run
                float animSpeed = speed > 0.1f ? Mathf.Clamp(speed * 0.45f, 0.4f, 2.5f) : 0f;
                zombieAnimator.SetFloat(HashSpeed, animSpeed);
            }

            if (pathTrail != null && pathTrail.enabled)
            {
                pathTrail.emitting = transform.localPosition.y > -0.35f;
            }
        }

        private void TriggerFloorFlash(Color color)
        {
            if (platformFloorRenderer == null || floorMpb == null) return;
            floorFlashColor = color;
            floorFlashTimer = 0.28f;
        }

        private void UpdateFloorFlash()
        {
            if (platformFloorRenderer == null || floorMpb == null || floorFlashTimer <= 0f) return;

            floorFlashTimer = Mathf.Max(0f, floorFlashTimer - Time.deltaTime);
            float t = floorFlashTimer / 0.28f;
            Color c = Color.Lerp(baseFloorColor, floorFlashColor, t * 0.65f);
            platformFloorRenderer.GetPropertyBlock(floorMpb);
            floorMpb.SetColor(BaseColorId, c);
            floorMpb.SetColor(ColorId, c);
            platformFloorRenderer.SetPropertyBlock(floorMpb);
        }
    }
}
