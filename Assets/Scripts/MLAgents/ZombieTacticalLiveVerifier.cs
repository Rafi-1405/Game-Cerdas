using System;
using System.Collections;
using System.IO;
using System.Text;
using DeadDepths.AI;
using DeadDepths.Core;
using DeadDepths.PCG;
using DeadDepths.Player;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace DeadDepths.MLAgentsLab
{
    /// <summary>
    /// Opt-in standalone PlayMode verifier invoked strictly when --verify-live-ml is passed to DeadDepths.exe.
    /// Zero overhead during normal gameplay (returns immediately if flag is absent).
    /// Exercises real Unity.InferenceEngine ONNX inference inside DeadDepths.unity with live Walker, Spitter,
    /// and Charger zombies on the baked PCG NavMesh, verifies mid-Recovery ON/OFF toggle, and tests scene reload.
    /// </summary>
    public class ZombieTacticalLiveVerifier : MonoBehaviour
    {
        private static bool started;
        private int runtimeExceptions;
        private string firstException = string.Empty;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void TryStartLiveVerification()
        {
            if (started) return;
            if (!MLAgentsLabController.HasCommandLineFlag("--verify-live-ml")) return;
            started = true;

            var go = new GameObject("ZombieTacticalLiveVerifier");
            DontDestroyOnLoad(go);
            go.AddComponent<ZombieTacticalLiveVerifier>();
        }

        private void OnEnable()
        {
            Application.logMessageReceived += HandleLogMessage;
        }

        private void OnDisable()
        {
            Application.logMessageReceived -= HandleLogMessage;
        }

        private void HandleLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error)
            {
                if (condition != null && condition.Contains("Curl error", StringComparison.OrdinalIgnoreCase))
                    return;
                runtimeExceptions++;
                if (string.IsNullOrEmpty(firstException)) firstException = $"{type}: {condition}";
            }
        }

        private IEnumerator Start()
        {
            int passed = 0;
            int failed = 0;
            var sb = new StringBuilder();
            sb.AppendLine("=== DEADDEPTHS LIVE PLAYMODE ONNX VERIFICATION ===");

            void Check(bool cond, string msg)
            {
                if (cond) { passed++; sb.AppendLine($"[PASS] {msg}"); }
                else { failed++; sb.AppendLine($"[FAIL] {msg}"); }
            }

            float wait = 0f;
            while ((GameManager.Instance == null || WorldGenerator.Instance == null) && wait < 10f)
            {
                wait += Time.unscaledDeltaTime;
                yield return null;
            }
            Check(GameManager.Instance != null && WorldGenerator.Instance != null, "GameManager & WorldGenerator booted in DeadDepths.unity");

            if (GameManager.Instance != null)
            {
                GameManager.Instance.StartPlayFromMainMenu();
                yield return new WaitForSeconds(0.5f);
                Check(!GameManager.Instance.IsInMainMenu && GameManager.Instance.IsLevelActive, "Exited Main Menu into active Level 1 gameplay");

                var player = DeadDepthsPlayerController.Instance;
                if (player != null && !player.IsGodMode) player.ToggleGodMode();
                Check(player != null, "Live DeadDepthsPlayerController active");

                var zombies = FindObjectsByType<ZombieController>(FindObjectsInactive.Exclude);
                Check(zombies.Length >= 3, $"Spawned >=3 live zombies on baked PCG NavMesh (count={zombies.Length})");

                if (player != null && zombies.Length >= 3)
                {
                    var walker = zombies[0];
                    var spitter = zombies[1];
                    var charger = zombies[2];

                    walker.InitializeArchetype(ZombieArchetype.Walker);
                    spitter.InitializeArchetype(ZombieArchetype.Spitter);
                    charger.InitializeArchetype(ZombieArchetype.Charger);

                    Vector3 pPos = player.transform.position;
                    if (NavMesh.SamplePosition(pPos + Vector3.forward * 5.0f, out NavMeshHit hitW, 6.0f, NavMesh.AllAreas))
                        walker.Agent.Warp(hitW.position);
                    if (NavMesh.SamplePosition(pPos + Vector3.right * 4.0f, out NavMeshHit hitS, 6.0f, NavMesh.AllAreas))
                        spitter.Agent.Warp(hitS.position);
                    if (NavMesh.SamplePosition(pPos - Vector3.forward * 6.0f, out NavMeshHit hitC, 6.0f, NavMesh.AllAreas))
                        charger.Agent.Warp(hitC.position);

                    int walkerActions = 0;
                    int spitterActions = 0;
                    walker.TacticalAgent.OnTacticalActionSelected += _ => walkerActions++;
                    spitter.TacticalAgent.OnTacticalActionSelected += _ => spitterActions++;

                    walker.TransitionToState(ZombieState.Chase, "LiveVerify Walker");
                    spitter.TransitionToState(ZombieState.Chase, "LiveVerify Spitter");
                    charger.TransitionToState(ZombieState.Chase, "LiveVerify Charger");

                    // Let real PlayMode Update + FixedUpdate + Sentis ONNX inference run for 1.2s
                    yield return new WaitForSeconds(1.2f);

                    Check(walker.IsUsingMlTactics && walker.TacticalAgent.HasReceivedAction && walkerActions > 0,
                        $"Walker executed real ONNX inference in PlayMode (actions={walkerActions}, label={walker.CurrentMlTacticLabel})");
                    Check(spitter.IsUsingMlTactics && spitter.TacticalAgent.HasReceivedAction && spitterActions > 0,
                        $"Spitter executed real ONNX inference in PlayMode (actions={spitterActions}, label={spitter.CurrentMlTacticLabel})");
                    Check(!charger.IsMlEligibleArchetype && !charger.IsUsingMlTactics && !charger.TacticalAgent.enabled,
                        "Charger strictly isolated from ML (IsMlEligible=false, tacticalAgent.enabled=false)");

                    // Force Spitter into Recovery phase and verify live NavMesh kiting + ON/OFF toggle
                    spitter.SetTerrainSpeedMultiplier(1.0f);
                    spitter.TransitionToState(ZombieState.Attack, "LiveVerify Spitter Attack");
                    var spitterPhaseField = typeof(ZombieController).GetField("spitterPhase", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var spitterPhaseEnum = typeof(ZombieController).GetNestedType("SpitterPhase", System.Reflection.BindingFlags.NonPublic);
                    var subTimerField = typeof(ZombieController).GetField("subPhaseTimer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    spitterPhaseField?.SetValue(spitter, Enum.Parse(spitterPhaseEnum, "Recovery"));
                    subTimerField?.SetValue(spitter, 0.2f);

                    Vector3 posBeforeRec = spitter.transform.position;
                    yield return new WaitForSeconds(0.75f);
                    float movedDuringRec = Vector3.Distance(posBeforeRec, spitter.transform.position);
                    bool recSpeedOk = Mathf.Approximately(spitter.Agent.speed, spitter.AiConfig.BaseMoveSpeed * 0.75f);
                    Check(spitter.IsMlTacticActiveNow && spitter.Agent.isOnNavMesh && !spitter.Agent.isStopped && recSpeedOk && movedDuringRec > 0.25f,
                        $"Spitter actively kited on PCG NavMesh during Recovery (moved={movedDuringRec:F2}m, speed={spitter.Agent.speed:F2}, isStopped={spitter.Agent.isStopped}, label={spitter.CurrentMlTacticLabel})");

                    // Toggle ML AI OFF mid-Recovery -> immediately halts Spitter and restores classic FSM
                    ZombieTacticalMLAgent.GlobalMlTacticsEnabled = false;
                    yield return new WaitForSeconds(0.15f);
                    Check(!spitter.IsUsingMlTactics && spitter.Agent.isStopped && Mathf.Approximately(spitter.Agent.speed, spitter.AiConfig.BaseMoveSpeed),
                        $"Mid-Recovery toggle ML OFF immediately halted Spitter to FSM (isStopped={spitter.Agent.isStopped}, speed={spitter.Agent.speed:F2})");

                    // Toggle ML AI back ON -> resumes active kiting
                    ZombieTacticalMLAgent.GlobalMlTacticsEnabled = true;
                    yield return new WaitForSeconds(0.20f);
                    Check(spitter.IsUsingMlTactics && !spitter.Agent.isStopped,
                        $"Mid-Recovery toggle ML ON resumed active kiting (isStopped={spitter.Agent.isStopped})");
                }

                // Verify scene transition DeadDepths -> MLAgents_MoveToTarget -> DeadDepths with no Academy errors
                SceneManager.LoadScene("MLAgents_MoveToTarget");
                yield return new WaitForSeconds(0.8f);
                var labCtrl = FindAnyObjectByType<MLAgentsLabController>();
                Check(labCtrl != null && SceneManager.GetActiveScene().name == "MLAgents_MoveToTarget",
                    "Scene transition DeadDepths -> MLAgents_MoveToTarget succeeded cleanly");

                SceneManager.LoadScene("DeadDepths");
                yield return new WaitForSeconds(0.8f);
                Check(SceneManager.GetActiveScene().name == "DeadDepths" && GameManager.Instance != null && ZombieTacticalMLAgent.GlobalMlTacticsEnabled,
                    "Scene transition MLAgents_MoveToTarget -> DeadDepths succeeded cleanly with GlobalMlTacticsEnabled=true");
            }

            Check(runtimeExceptions == 0, $"Zero runtime errors/exceptions during live PlayMode ONNX run (count={runtimeExceptions}, first='{firstException}')");
            sb.AppendLine($"LIVE PLAYMODE SUMMARY: PASSED={passed}, FAILED={failed}");

            string outPath = "Logs/deaddepths_live_ml_verify.txt";
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("--verify-out=", StringComparison.OrdinalIgnoreCase))
                {
                    outPath = args[i].Substring("--verify-out=".Length);
                    break;
                }
            }
            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, sb.ToString());
            Debug.Log(sb.ToString());

            Application.Quit(failed > 0 ? 1 : 0);
        }
    }
}
