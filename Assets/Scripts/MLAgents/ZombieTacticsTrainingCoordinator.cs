using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using DeadDepths.AI;
using Unity.AI.Navigation;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEngine;

namespace DeadDepths.MLAgentsLab
{
    /// <summary>
    /// Scene coordinator for MLAgents_ZombieTacticsTraining.unity.
    /// Supports both headless PPO training (9 parallel arenas = 18 agents) and
    /// paired 100-episode quantitative evaluation (--tactics-eval) comparing Hybrid ML ON vs FSM-Only.
    /// Lives in its own matching .cs file so Unity's scene serializer always resolves MonoScript cleanly.
    /// </summary>
    public class ZombieTacticsTrainingCoordinator : MonoBehaviour
    {
        [SerializeField] private ModelAsset trainedModel;
        [SerializeField] private ZombieTacticsTrainingArena[] arenas = Array.Empty<ZombieTacticsTrainingArena>();

        private bool isEvalSession;
        private int evalTargetEpisodes;
        private int evalNextSeedIndex;
        private int evalCompletedCount;
        private TacticsEpisodeMetrics evalAggregate;

        private void Awake()
        {
            Time.timeScale = 1f;

            // Build fresh NavMesh across all 9 arenas before any NavMeshAgent enables (zero startup errors)
            var surface = FindAnyObjectByType<NavMeshSurface>();
            if (surface != null)
            {
                Physics.SyncTransforms();
                surface.BuildNavMesh();
            }

            if (arenas == null || arenas.Length == 0)
            {
                arenas = FindObjectsByType<ZombieTacticsTrainingArena>(FindObjectsInactive.Include);
            }

            isEvalSession = MLAgentsLabController.HasCommandLineFlag("--tactics-eval");

            foreach (var arena in arenas)
            {
                if (arena == null) continue;
                arena.gameObject.SetActive(true);
            }

            if (!isEvalSession)
            {
                ConfigureAgentsForTraining();
            }
        }

        private void Start()
        {
            if (isEvalSession)
            {
                StartCoroutine(RunPairedBenchmarkRoutine());
                return;
            }

            for (int i = 0; i < arenas.Length; i++)
            {
                if (arenas[i] != null)
                {
                    arenas[i].SetupArena(false, false, 4200 + i * 97);
                }
            }
        }

        private void ConfigureAgentsForTraining()
        {
            foreach (var arena in arenas)
            {
                if (arena == null) continue;
                ConfigureSingleAgent(arena.WalkerAgent, null, BehaviorType.Default);
                ConfigureSingleAgent(arena.SpitterAgent, null, BehaviorType.Default);
            }
        }

        private static void ConfigureSingleAgent(ZombieTacticalMLAgent agent, ModelAsset model, BehaviorType bType)
        {
            if (agent == null) return;
            var bp = agent.GetComponent<BehaviorParameters>();
            if (bp == null) return;

            bool wasEnabled = agent.enabled;
            if (wasEnabled) agent.enabled = false;

            bp.BehaviorName = ZombieTacticalMLAgent.TacticalBehaviorName;
            bp.Model = model;
            bp.BehaviorType = bType;

            if (wasEnabled) agent.enabled = true;
            if (bType == BehaviorType.InferenceOnly && model != null && agent.gameObject.activeInHierarchy)
            {
                agent.SetModel(ZombieTacticalMLAgent.TacticalBehaviorName, model);
            }
        }

        private IEnumerator RunPairedBenchmarkRoutine()
        {
            evalTargetEpisodes = 100;
            string epArg = GetCliArg("--eval-episodes=", "100");
            if (int.TryParse(epArg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                evalTargetEpisodes = Mathf.Max(10, parsed);
            }
            string outPath = GetCliArg("--eval-out=", "Logs/zombie_tactics_benchmark.txt");

            Time.timeScale = 20f;
            var sb = new StringBuilder();
            sb.AppendLine($"=== DEADDEPTHS ZOMBIE TACTICAL ML BENCHMARK ({evalTargetEpisodes} paired episodes/mode) ===");

            // 1. Evaluate Hybrid ML ON (ZombieTacticalBrain.onnx)
            if (trainedModel != null)
            {
                yield return EvaluateModeRoutine("Hybrid_ML_ON", false, trainedModel, sb);
            }
            else
            {
                sb.AppendLine("Hybrid_ML_ON: MISSING trainedModel reference");
            }

            // 2. Evaluate Classic FSM-Only Baseline
            yield return EvaluateModeRoutine("Classic_FSM_OFF", true, null, sb);

            Time.timeScale = 1f;

            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, sb.ToString());
            Debug.Log($"[ZombieTacticsEval] Saved benchmark to {outPath}\n{sb}");

            Application.Quit(0);
        }

        private IEnumerator EvaluateModeRoutine(string label, bool fsmBaseline, ModelAsset model, StringBuilder sb)
        {
            evalAggregate = TacticsEpisodeMetrics.CreateEmpty();
            evalCompletedCount = 0;
            evalNextSeedIndex = 0;

            for (int i = 0; i < arenas.Length; i++)
            {
                var arena = arenas[i];
                if (arena == null) continue;
                arena.OnArenaEpisodeFinished -= HandleEvalEpisodeFinished;
                arena.OnArenaEpisodeFinished += HandleEvalEpisodeFinished;

                if (fsmBaseline)
                {
                    ConfigureSingleAgent(arena.WalkerAgent, null, BehaviorType.HeuristicOnly);
                    ConfigureSingleAgent(arena.SpitterAgent, null, BehaviorType.HeuristicOnly);
                }
                else
                {
                    ConfigureSingleAgent(arena.WalkerAgent, model, BehaviorType.InferenceOnly);
                    ConfigureSingleAgent(arena.SpitterAgent, model, BehaviorType.InferenceOnly);
                }

                int seed = 10000 + evalNextSeedIndex++;
                arena.SetupArena(fsmBaseline, true, seed);
            }

            float timeout = 180f;
            float elapsed = 0f;
            while (evalCompletedCount < evalTargetEpisodes && elapsed < timeout)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            foreach (var arena in arenas)
            {
                if (arena != null) arena.OnArenaEpisodeFinished -= HandleEvalEpisodeFinished;
            }

            int n = Mathf.Max(1, evalCompletedCount);
            float avgWalkerRew = evalAggregate.WalkerReward / n;
            float avgSpitterRew = evalAggregate.SpitterReward / n;
            float avgCombinedRew = (avgWalkerRew + avgSpitterRew) * 0.5f;
            float spitterSafePct = evalAggregate.SpitterDecisions > 0
                ? (evalAggregate.SpitterSafeDistDecisions * 100f) / evalAggregate.SpitterDecisions : 0f;
            float spitterAvgDist = evalAggregate.SpitterDecisions > 0
                ? evalAggregate.SpitterDistanceSum / evalAggregate.SpitterDecisions : 0f;
            float spitterRecAvgDist = evalAggregate.SpitterRecoveryDecisions > 0
                ? evalAggregate.SpitterRecoveryDistSum / evalAggregate.SpitterRecoveryDecisions : 0f;
            float pistolAvoidPct = evalAggregate.PistolAimChecks > 0
                ? (evalAggregate.PistolAimAvoidedChecks * 100f) / evalAggregate.PistolAimChecks : 0f;
            float walkerFlankPct = evalAggregate.WalkerMeleeHits > 0
                ? (evalAggregate.WalkerFlankHits * 100f) / evalAggregate.WalkerMeleeHits : 0f;

            sb.AppendLine($"[{label}] Episodes={evalCompletedCount}");
            sb.AppendLine($"  AvgReward: Combined={avgCombinedRew:F3} | Walker={avgWalkerRew:F3} | Spitter={avgSpitterRew:F3}");
            sb.AppendLine($"  Spitter: AvgDist={spitterAvgDist:F2}m | RecoveryAvgDist={spitterRecAvgDist:F2}m | SafeRange(>=5.5m)={spitterSafePct:F1}% | Spits={evalAggregate.SpitterSpitShots} (Safe={evalAggregate.SpitterSafeSpitShots}) | Deaths={evalAggregate.SpitterDeaths}");
            sb.AppendLine($"  Walker:  MeleeHits={evalAggregate.WalkerMeleeHits} | FlankHits={evalAggregate.WalkerFlankHits} ({walkerFlankPct:F1}%) | Deaths={evalAggregate.WalkerDeaths}");
            sb.AppendLine($"  Evasion: PistolAimLineAvoidance={pistolAvoidPct:F1}% | PistolHitsTaken={evalAggregate.PistolHitsTaken} | MacheteHitsTaken={evalAggregate.MacheteHitsTaken}");
            sb.AppendLine($"  WalkerActions:  {FormatActionDist(evalAggregate.WalkerActionCounts)}");
            sb.AppendLine($"  SpitterActions: {FormatActionDist(evalAggregate.SpitterActionCounts)}");
        }

        private void HandleEvalEpisodeFinished(ZombieTacticsTrainingArena arena, TacticsEpisodeMetrics m)
        {
            if (evalCompletedCount < evalTargetEpisodes)
            {
                evalCompletedCount++;
                evalAggregate.WalkerReward += m.WalkerReward;
                evalAggregate.SpitterReward += m.SpitterReward;
                evalAggregate.WalkerDeaths += m.WalkerDeaths;
                evalAggregate.SpitterDeaths += m.SpitterDeaths;
                evalAggregate.WalkerMeleeHits += m.WalkerMeleeHits;
                evalAggregate.WalkerFlankHits += m.WalkerFlankHits;
                evalAggregate.SpitterSpitShots += m.SpitterSpitShots;
                evalAggregate.SpitterSafeSpitShots += m.SpitterSafeSpitShots;
                evalAggregate.SpitterDecisions += m.SpitterDecisions;
                evalAggregate.SpitterSafeDistDecisions += m.SpitterSafeDistDecisions;
                evalAggregate.SpitterRecoveryDecisions += m.SpitterRecoveryDecisions;
                evalAggregate.SpitterDistanceSum += m.SpitterDistanceSum;
                evalAggregate.SpitterRecoveryDistSum += m.SpitterRecoveryDistSum;
                evalAggregate.PistolAimChecks += m.PistolAimChecks;
                evalAggregate.PistolAimAvoidedChecks += m.PistolAimAvoidedChecks;
                evalAggregate.PistolHitsTaken += m.PistolHitsTaken;
                evalAggregate.MacheteHitsTaken += m.MacheteHitsTaken;

                for (int i = 0; i < ZombieTacticalMLAgent.DiscreteActionCount; i++)
                {
                    evalAggregate.WalkerActionCounts[i] += m.WalkerActionCounts[i];
                    evalAggregate.SpitterActionCounts[i] += m.SpitterActionCounts[i];
                }
            }

            if (evalCompletedCount < evalTargetEpisodes && arena != null)
            {
                int nextSeed = 10000 + evalNextSeedIndex++;
                arena.ResetArena(nextSeed);
            }
        }

        private static string FormatActionDist(int[] counts)
        {
            int total = 0;
            for (int i = 0; i < counts.Length; i++) total += counts[i];
            if (total == 0) return "none";

            var sb = new StringBuilder();
            for (int i = 0; i < counts.Length; i++)
            {
                if (i > 0) sb.Append(" | ");
                string name = ZombieTacticalMLAgent.GetShortLabel((ZombieTacticalAction)i);
                float pct = (counts[i] * 100f) / total;
                sb.Append($"{name}={pct:F1}%");
            }
            return sb.ToString();
        }

        private static string GetCliArg(string prefix, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(prefix.Length);
            }
            return fallback;
        }
    }
}
