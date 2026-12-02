using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace DeadDepths.MLAgentsLab
{
    /// <summary>
    /// Scene coordinator for MLAgents_MoveToTarget: manages 9 parallel training arenas,
    /// switches cleanly between Heuristic Only, Inference Baseline (Model A), and Inference Modified (Model B),
    /// toggles 1 vs 4 showcase arenas, and aggregates live episode statistics for HUD / batch evaluation.
    /// </summary>
    public class MLAgentsLabController : MonoBehaviour
    {
        public enum LabMode
        {
            Heuristic = 0,
            InferenceBaseline = 1,
            InferenceModified = 2
        }

        public const float BaselineStepPenalty = -0.001f;
        public const float ModifiedStepPenalty = -0.005f;

        [Header("Models & References")]
        [SerializeField] private ModelAsset baselineModel;
        [SerializeField] private ModelAsset modifiedModel;
        [SerializeField] private Camera labCamera;
        [SerializeField] private GameObject[] trainingAreas = Array.Empty<GameObject>();
        [SerializeField] private MoveToTargetAgent[] agents = Array.Empty<MoveToTargetAgent>();

        [Header("Camera Framing")]
        [SerializeField] private Vector3 singleArenaCamPos = new Vector3(0f, 13.5f, -13.5f);
        [SerializeField] private Vector3 singleArenaCamEuler = new Vector3(45f, 0f, 0f);
        [SerializeField] private Vector3 fourArenasCamPos = new Vector3(11f, 36f, -22f);
        [SerializeField] private Vector3 fourArenasCamEuler = new Vector3(47f, 0f, 0f);

        public LabMode CurrentMode { get; private set; } = LabMode.Heuristic;
        public bool IsFourArenaView { get; private set; }
        public bool IsTrainingSession { get; private set; }
        public bool IsEvaluationSession { get; private set; }
        public bool HasBaselineModel => baselineModel != null;
        public bool HasModifiedModel => modifiedModel != null;
        public MoveToTargetAgent PrimaryAgent => agents != null && agents.Length > 0 ? agents[0] : null;
        public IReadOnlyList<MoveToTargetAgent> Agents => agents;

        public int TotalEpisodes { get; private set; }
        public int SuccessCount { get; private set; }
        public int FallCount { get; private set; }
        public int TimeoutCount { get; private set; }
        public float SuccessRatePercent => TotalEpisodes > 0 ? (SuccessCount * 100f) / TotalEpisodes : 0f;
        public float AverageReward => TotalEpisodes > 0 ? rewardSum / TotalEpisodes : 0f;
        public float AverageSuccessSteps => SuccessCount > 0 ? (float)successStepsSum / SuccessCount : 0f;
        public MoveToTargetAgent.EpisodeOutcome LastOutcome { get; private set; } = MoveToTargetAgent.EpisodeOutcome.None;
        public float LastReward { get; private set; }
        public int LastSteps { get; private set; }

        private float rewardSum;
        private long successStepsSum;
        private bool subscribed;

        public static bool HasCommandLineFlag(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void Awake()
        {
            Time.timeScale = 1f;
            if (labCamera == null) labCamera = Camera.main;

            // Detect headless RL training session (mlagents-learn communicator or CLI flag)
            IsEvaluationSession = HasCommandLineFlag("--mlagents-eval");
            IsTrainingSession = !IsEvaluationSession && (HasCommandLineFlag("--mlagents-train") || Academy.Instance.IsCommunicatorOn);

            CacheAgentsIfNeeded();
            SubscribeAgentEvents();

            if (IsTrainingSession)
            {
                ActivateTrainingModeAllAreas();
            }
        }

        private void Start()
        {
            // Re-check communicator in Start in case Academy connected after Awake
            if (!IsEvaluationSession && !IsTrainingSession && Academy.Instance.IsCommunicatorOn)
            {
                IsTrainingSession = true;
                ActivateTrainingModeAllAreas();
            }

            if (IsEvaluationSession)
            {
                StartCoroutine(RunBatchEvaluationRoutine());
                return;
            }

            if (!IsTrainingSession)
            {
                if (baselineModel != null)
                {
                    SetMode(LabMode.InferenceBaseline);
                }
                else
                {
                    SetMode(LabMode.Heuristic);
                }
                SetFourArenaView(false);
            }
        }

        private void OnDestroy()
        {
            UnsubscribeAgentEvents();
        }

        private void Update()
        {
            if (IsTrainingSession || IsEvaluationSession) return;

            UpdateCameraSmooth();

#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.digit1Key.wasPressedThisFrame) SetMode(LabMode.Heuristic);
                else if (kb.digit2Key.wasPressedThisFrame) SetMode(LabMode.InferenceBaseline);
                else if (kb.digit3Key.wasPressedThisFrame) SetMode(LabMode.InferenceModified);
                else if (kb.rKey.wasPressedThisFrame) ForceResetEpisodes();
                else if (kb.vKey.wasPressedThisFrame) ToggleArenaView();
            }
#endif
        }

        private void CacheAgentsIfNeeded()
        {
            if (agents != null && agents.Length > 0) return;

            var list = new List<MoveToTargetAgent>();
            if (trainingAreas != null)
            {
                foreach (var area in trainingAreas)
                {
                    if (area == null) continue;
                    var a = area.GetComponentInChildren<MoveToTargetAgent>(true);
                    if (a != null) list.Add(a);
                }
            }
            if (list.Count == 0)
            {
                list.AddRange(FindObjectsByType<MoveToTargetAgent>(FindObjectsInactive.Include));
            }
            agents = list.ToArray();
        }

        private void SubscribeAgentEvents()
        {
            if (subscribed || agents == null) return;
            foreach (var a in agents)
            {
                if (a != null) a.OnEpisodeCompleted += HandleAgentEpisodeCompleted;
            }
            subscribed = true;
        }

        private void UnsubscribeAgentEvents()
        {
            if (!subscribed || agents == null) return;
            foreach (var a in agents)
            {
                if (a != null) a.OnEpisodeCompleted -= HandleAgentEpisodeCompleted;
            }
            subscribed = false;
        }

        private void HandleAgentEpisodeCompleted(MoveToTargetAgent agent, MoveToTargetAgent.EpisodeOutcome outcome, float reward, int steps)
        {
            TotalEpisodes++;
            rewardSum += reward;
            LastOutcome = outcome;
            LastReward = reward;
            LastSteps = steps;

            switch (outcome)
            {
                case MoveToTargetAgent.EpisodeOutcome.ReachedTarget:
                    SuccessCount++;
                    successStepsSum += steps;
                    break;
                case MoveToTargetAgent.EpisodeOutcome.FellOff:
                    FallCount++;
                    break;
                case MoveToTargetAgent.EpisodeOutcome.MaxStepTimeout:
                    TimeoutCount++;
                    break;
            }
        }

        private void ActivateTrainingModeAllAreas()
        {
            if (trainingAreas != null)
            {
                for (int i = 0; i < trainingAreas.Length; i++)
                {
                    if (trainingAreas[i] != null) trainingAreas[i].SetActive(true);
                }
            }

            if (agents != null)
            {
                foreach (var a in agents)
                {
                    if (a == null) continue;
                    var bp = a.GetComponent<BehaviorParameters>();
                    if (bp != null)
                    {
                        bp.BehaviorName = "MoveToTarget";
                        bp.Model = null;
                        bp.BehaviorType = BehaviorType.Default;
                    }
                }
            }
        }

        public void SetMode(LabMode mode)
        {
            if (mode == LabMode.InferenceBaseline && baselineModel == null)
            {
                Debug.LogWarning("[MLAgentsLab] Baseline model (.onnx) is not assigned yet; falling back to Heuristic.");
                mode = LabMode.Heuristic;
            }
            else if (mode == LabMode.InferenceModified && modifiedModel == null)
            {
                Debug.LogWarning("[MLAgentsLab] Modified model (.onnx) is not assigned yet; falling back to Heuristic.");
                mode = LabMode.Heuristic;
            }

            CurrentMode = mode;
            ResetStatistics();

            if (mode == LabMode.Heuristic)
            {
                SetFourArenaView(false);
            }

            float penalty = mode == LabMode.InferenceModified ? ModifiedStepPenalty : BaselineStepPenalty;
            ModelAsset targetModel = mode switch
            {
                LabMode.InferenceBaseline => baselineModel,
                LabMode.InferenceModified => modifiedModel,
                _ => null
            };

            if (agents != null)
            {
                foreach (var a in agents)
                {
                    if (a == null) continue;
                    a.SetStepPenalty(penalty);
                    a.ResetStats();

                    var bp = a.GetComponent<BehaviorParameters>();
                    if (bp != null)
                    {
                        if (mode == LabMode.Heuristic)
                        {
                            bp.BehaviorType = BehaviorType.HeuristicOnly;
                        }
                        else if (targetModel != null)
                        {
                            if (bp.BehaviorType == BehaviorType.InferenceOnly)
                            {
                                if (a.gameObject.activeInHierarchy)
                                {
                                    a.SetModel("MoveToTarget", targetModel);
                                }
                                else
                                {
                                    bp.Model = targetModel;
                                }
                            }
                            else
                            {
                                bp.Model = targetModel;
                                bp.BehaviorType = BehaviorType.InferenceOnly;
                            }
                        }
                    }

                    if (a.gameObject.activeInHierarchy)
                    {
                        a.ForceManualReset();
                    }
                }
            }

            ResetStatistics();
        }

        public void ToggleArenaView()
        {
            if (CurrentMode == LabMode.Heuristic)
            {
                SetFourArenaView(false);
                return;
            }
            SetFourArenaView(!IsFourArenaView);
        }

        public void SetFourArenaView(bool fourArenas)
        {
            IsFourArenaView = fourArenas && trainingAreas != null && trainingAreas.Length >= 4;
            int activeCount = IsFourArenaView ? 4 : 1;

            if (trainingAreas != null)
            {
                for (int i = 0; i < trainingAreas.Length; i++)
                {
                    if (trainingAreas[i] == null) continue;
                    bool shouldActive = i < activeCount;
                    if (trainingAreas[i].activeSelf != shouldActive)
                    {
                        trainingAreas[i].SetActive(shouldActive);
                    }
                }
            }
        }

        public void ForceResetEpisodes()
        {
            if (agents == null) return;
            foreach (var a in agents)
            {
                if (a != null && a.gameObject.activeInHierarchy)
                {
                    a.ForceManualReset();
                }
            }
        }

        public void ResetStatistics()
        {
            TotalEpisodes = 0;
            SuccessCount = 0;
            FallCount = 0;
            TimeoutCount = 0;
            rewardSum = 0f;
            successStepsSum = 0;
            LastOutcome = MoveToTargetAgent.EpisodeOutcome.None;
            LastReward = 0f;
            LastSteps = 0;
        }

        private void UpdateCameraSmooth()
        {
            if (labCamera == null) return;

            Vector3 targetPos = IsFourArenaView ? fourArenasCamPos : singleArenaCamPos;
            Quaternion targetRot = Quaternion.Euler(IsFourArenaView ? fourArenasCamEuler : singleArenaCamEuler);

            float t = Mathf.Clamp01(Time.unscaledDeltaTime * 6f);
            labCamera.transform.position = Vector3.Lerp(labCamera.transform.position, targetPos, t);
            labCamera.transform.rotation = Quaternion.Slerp(labCamera.transform.rotation, targetRot, t);
        }

        public void ReturnToMainMenu()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene("DeadDepths");
        }

        private static string GetCommandLineArgValue(string prefix, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(prefix.Length);
            }
            return fallback;
        }

        private IEnumerator RunBatchEvaluationRoutine()
        {
            int targetEpisodes = 100;
            if (int.TryParse(GetCommandLineArgValue("--eval-episodes=", "100"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedEps))
            {
                targetEpisodes = Mathf.Max(10, parsedEps);
            }
            string outPath = GetCommandLineArgValue("--eval-out=", "Logs/mlagents_eval_results.txt");

            Time.timeScale = 20f;
            SetFourArenaView(false);

            var sb = new StringBuilder();
            sb.AppendLine($"=== ML-AGENTS INFERENCE EVALUATION ({targetEpisodes} episodes/model) ===");

            if (HasBaselineModel)
            {
                yield return EvaluateSingleModelRoutine("ModelA_Baseline", LabMode.InferenceBaseline, targetEpisodes, sb);
            }
            else
            {
                sb.AppendLine("ModelA_Baseline: MISSING");
            }

            if (HasModifiedModel)
            {
                yield return EvaluateSingleModelRoutine("ModelB_Modified", LabMode.InferenceModified, targetEpisodes, sb);
            }
            else
            {
                sb.AppendLine("ModelB_Modified: MISSING");
            }

            Time.timeScale = 1f;

            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, sb.ToString());
            Debug.Log($"[MLAgentsEval] Wrote evaluation summary to {outPath}\n{sb}");

            Application.Quit(0);
        }

        private IEnumerator EvaluateSingleModelRoutine(string label, LabMode mode, int targetEpisodes, StringBuilder sb)
        {
            SetMode(mode);
            SetFourArenaView(false);
            ResetStatistics();

            float timeoutSeconds = 120f;
            float elapsedRealtime = 0f;
            while (TotalEpisodes < targetEpisodes && elapsedRealtime < timeoutSeconds)
            {
                elapsedRealtime += Time.unscaledDeltaTime;
                yield return null;
            }

            float fallRate = TotalEpisodes > 0 ? (FallCount * 100f) / TotalEpisodes : 0f;
            float timeoutRate = TotalEpisodes > 0 ? (TimeoutCount * 100f) / TotalEpisodes : 0f;
            sb.AppendLine(
                $"{label} | Episodes={TotalEpisodes} | Success={SuccessCount} ({SuccessRatePercent:F1}%) | " +
                $"Fall={FallCount} ({fallRate:F1}%) | Timeout={TimeoutCount} ({timeoutRate:F1}%) | " +
                $"AvgReward={AverageReward:F4} | AvgSuccessSteps={AverageSuccessSteps:F2}");
        }
    }
}
