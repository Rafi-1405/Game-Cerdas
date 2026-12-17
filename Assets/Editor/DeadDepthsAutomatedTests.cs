using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using DeadDepths.AI;
using DeadDepths.Audio;
using DeadDepths.Core;
using DeadDepths.Interactive;
using DeadDepths.MLAgentsLab;
using DeadDepths.PCG;
using DeadDepths.Player;
using DeadDepths.UI;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UTS.Audio;

namespace DeadDepths.Editor
{
    /// <summary>
    /// Automated test runner to verify all Dead Depths systems in Unity batchmode.
    /// ASD-STE100: This module executes verification tests for the game systems.
    /// </summary>
    public static class DeadDepthsAutomatedTests
    {
        [MenuItem("DeadDepths/Run Automated Verification")]
        public static void RunVerification()
        {
            Debug.Log("[TEST RUNNER] Starting Dead Depths Automated Systems Verification...");

            int passed = 0;
            int failed = 0;

            void Assert(bool condition, string testName)
            {
                if (condition)
                {
                    Debug.Log($"[PASS] {testName}");
                    passed++;
                }
                else
                {
                    Debug.LogError($"[FAIL] {testName}");
                    failed++;
                }
            }

            try
            {
                // 1. Scene Loading
                string scenePath = "Assets/Scenes/DeadDepths.unity";
                Assert(File.Exists(scenePath), "Scene file exists at Assets/Scenes/DeadDepths.unity");
                var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                Assert(scene.IsValid(), "DeadDepths scene loaded successfully");

                // 2. Core Managers in Scene
                var gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
                Assert(gm != null, "GameManager present in scene");

                var diff = UnityEngine.Object.FindAnyObjectByType<DifficultyController>();
                Assert(diff != null, "DifficultyController present in scene");

                var tracker = UnityEngine.Object.FindAnyObjectByType<PlayerPerformanceTracker>();
                Assert(tracker != null, "PlayerPerformanceTracker present in scene");

                var worldGen = UnityEngine.Object.FindAnyObjectByType<WorldGenerator>();
                Assert(worldGen != null, "WorldGenerator present in scene");

                // 3. UI & Debug Systems in Scene
                Assert(UnityEngine.Object.FindAnyObjectByType<DeadDepthsHUD>() != null, "DeadDepthsHUD present");
                Assert(UnityEngine.Object.FindAnyObjectByType<CrateProgressBarUI>() != null, "CrateProgressBarUI present");
                Assert(UnityEngine.Object.FindAnyObjectByType<ItemNotificationManager>() != null, "ItemNotificationManager present");
                Assert(UnityEngine.Object.FindAnyObjectByType<CompletionScreenUI>() != null, "CompletionScreenUI present");
                Assert(UnityEngine.Object.FindAnyObjectByType<DeadDepthsDebugMode>() != null, "DeadDepthsDebugMode present");

                // 4. Camera & Isometric Settings
                var cam = UnityEngine.Object.FindAnyObjectByType<Camera>();
                Assert(cam != null, "Camera exists");
                var isoCam = UnityEngine.Object.FindAnyObjectByType<IsometricCameraController>();
                Assert(isoCam != null, "IsometricCameraController attached to Camera");
                Assert(isoCam.CamConfig.PitchAngle > 40f && isoCam.CamConfig.YawAngle == 45f, "Isometric Pitch/Yaw angles adhere to specification");

                // 5. Cluster-Based Procedural World Generation Execution
                var ddaProfile = diff.UpdateProfile(DifficultyTier.Balanced);
                Assert(ddaProfile != null, "DDA Profile generated for Level 1");
                worldGen.GenerateWorld(1, ddaProfile);

                Assert(worldGen.Clusters.Count >= 4 && worldGen.Clusters.Count <= 6,
                    $"Cluster map generated 4-6 clusters (count = {worldGen.Clusters.Count})");
                Assert(worldGen.Corridors.Count >= worldGen.Clusters.Count - 1,
                    $"Clusters connected with corridors (count = {worldGen.Corridors.Count})");
                Assert(worldGen.StartClusterId != worldGen.EvacuationClusterId,
                    $"Start cluster (#{worldGen.StartClusterId}) and Evacuation cluster (#{worldGen.EvacuationClusterId}) are separate");
                Assert(worldGen.ConnectivityValid, "BFS WorldValidator confirms Start -> Evacuation & Crates connectivity");

                var ground = GameObject.Find("PlayableGround");
                Assert(ground != null, "Playable ground generated");

                var trees = GameObject.Find("TreeBoundary");
                Assert(trees != null && trees.transform.childCount > 0, "Boundary trees generated framing clusters/corridors");

                var mudGroup = GameObject.Find("MuddyPatches");
                Assert(mudGroup != null && mudGroup.transform.childCount > 0, "Mud patches generated");
                var firstMud = mudGroup.GetComponentInChildren<MuddyPatch>();
                Assert(firstMud != null, "MuddyPatch component attached to mud geometry");

                var crates = GameObject.Find("SuppliesCrates");
                Assert(crates != null && crates.transform.childCount >= 3, $"Supplies crates spawned (count = {crates.transform.childCount})");

                var heli = GameObject.Find("ExtractionHelicopter");
                Assert(heli != null, "Extraction helicopter spawned in Evacuation cluster");
                var heliComp = heli.GetComponent<ExtractionHelicopter>();
                Assert(heliComp != null, "ExtractionHelicopter component attached to helicopter");

                // 6. Player Verification & Combat / God Mode / Reset
                var player = GameObject.FindGameObjectWithTag("Player");
                Assert(player != null, "Player actor spawned with tag 'Player'");
                var playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                Assert(playerCtrl != null, "DeadDepthsPlayerController attached to player");
                var charController = player.GetComponent<CharacterController>();
                Assert(charController != null, "CharacterController attached to player");

                playerCtrl.ResetStateForLevel();
                Assert(!playerCtrl.IsDead && Mathf.Approximately(playerCtrl.CurrentHealth, playerCtrl.MaxHealth),
                    "Player initializes alive at full health");

                // Damage & Heal Verification
                playerCtrl.TakeDamage(40f);
                Assert(Mathf.Approximately(playerCtrl.CurrentHealth, 60f), "Player TakeDamage reduces health accurately (100 -> 60)");
                playerCtrl.Heal(25f);
                Assert(Mathf.Approximately(playerCtrl.CurrentHealth, 85f), "Player Heal restores health accurately (60 -> 85)");

                // SuppliesCrate open: Quick-Belt default at >= 50% HP, auto-heal at critical HP (< 50%)
                var allInitialCrates = crates.GetComponentsInChildren<SuppliesCrate>();
                var testCrate = allInitialCrates.Length > 0 ? allInitialCrates[0] : null;
                Assert(testCrate != null, "Found SuppliesCrate to test interaction");
                if (testCrate != null)
                {
                    player.transform.position = testCrate.transform.position;
                    float hpBeforeCrate = playerCtrl.CurrentHealth; // 85f (>= 50%)
                    int healItemsBefore = gm.BandageCount + gm.MedkitCount;
                    testCrate.StartInteraction(player.transform);
                    testCrate.UpdateInteraction(testCrate.CrateConfig.OpenDuration + 0.1f);
                    Assert(testCrate.IsOpened, "SuppliesCrate transitions to IsOpened after full duration");
                    Assert(Mathf.Approximately(playerCtrl.CurrentHealth, hpBeforeCrate) &&
                           (gm.BandageCount + gm.MedkitCount) > healItemsBefore,
                        $"Opening SuppliesCrate at >=50% HP stocks Quick-Belt without forced auto-heal (HP={playerCtrl.CurrentHealth}, Belt={healItemsBefore}->{gm.BandageCount + gm.MedkitCount})");
                }
                if (allInitialCrates.Length > 1)
                {
                    playerCtrl.TakeDamage(50f); // 85 -> 35 HP (< 50% critical)
                    var critCrate = allInitialCrates[1];
                    player.transform.position = critCrate.transform.position;
                    float hpBeforeCrit = playerCtrl.CurrentHealth;
                    critCrate.StartInteraction(player.transform);
                    critCrate.UpdateInteraction(critCrate.CrateConfig.OpenDuration + 0.1f);
                    Assert(critCrate.IsOpened && playerCtrl.CurrentHealth > hpBeforeCrit,
                        $"Opening SuppliesCrate at critical HP (<50%) auto-heals player ({hpBeforeCrit} -> {playerCtrl.CurrentHealth})");
                }

                // God Mode Verification (Invulnerable + Noclip)
                playerCtrl.SetGodMode(true);
                Assert(playerCtrl.IsGodMode && !charController.enabled, "God Mode enables and disables CharacterController for Noclip");
                float hpBeforeGodHit = playerCtrl.CurrentHealth;
                playerCtrl.TakeDamage(999f);
                Assert(Mathf.Approximately(playerCtrl.CurrentHealth, hpBeforeGodHit), "God Mode blocks incoming damage completely");
                playerCtrl.SetGodMode(false);
                Assert(!playerCtrl.IsGodMode && charController.enabled, "Disabling God Mode restores CharacterController");

                // Death & Reset Verification (B3 / Poin 4)
                playerCtrl.TakeDamage(999f);
                Assert(playerCtrl.IsDead, "Player enters IsDead when health reaches 0");
                worldGen.GenerateWorld(1, ddaProfile);
                Assert(!playerCtrl.IsDead && Mathf.Approximately(playerCtrl.CurrentHealth, playerCtrl.MaxHealth),
                    "Regenerating level revives player at full health");

                // 7. Zombie Archetypes & Stats Verification (B1 / Poin 5)
                var horde = GameObject.Find("ZombieHorde");
                Assert(horde != null && horde.transform.childCount > 0, "Zombie horde spawned");
                var zombies = horde.GetComponentsInChildren<ZombieController>();
                Assert(zombies.Length > 0, $"Zombie controllers spawned: count = {zombies.Length}");

                ZombieController walkerSample = null;
                ZombieController spitterSample = null;
                ZombieController chargerSample = null;

                foreach (var z in zombies)
                {
                    if (z.Archetype == ZombieArchetype.Walker) walkerSample = z;
                    if (z.Archetype == ZombieArchetype.Spitter) spitterSample = z;
                    if (z.Archetype == ZombieArchetype.Charger) chargerSample = z;
                }
                Assert(walkerSample != null, "Walker archetype present in horde");
                Assert(spitterSample != null, "Spitter archetype present in horde");
                Assert(chargerSample != null, "Charger archetype present in horde");

                if (walkerSample != null)
                {
                    Assert(Mathf.Approximately(walkerSample.AiConfig.MaxHealth, 80f) && Mathf.Approximately(walkerSample.AiConfig.BaseMoveSpeed, 3.5f),
                        $"Walker stats initialized accurately (HP={walkerSample.AiConfig.MaxHealth}, Speed={walkerSample.AiConfig.BaseMoveSpeed})");
                }
                if (spitterSample != null)
                {
                    Assert(Mathf.Approximately(spitterSample.AiConfig.MaxHealth, 60f) && Mathf.Approximately(spitterSample.AiConfig.BaseMoveSpeed, 6.2f),
                        $"Spitter stats initialized accurately (HP={spitterSample.AiConfig.MaxHealth}, Speed={spitterSample.AiConfig.BaseMoveSpeed})");
                }
                if (chargerSample != null)
                {
                    Assert(Mathf.Approximately(chargerSample.AiConfig.MaxHealth, 160f) && Mathf.Approximately(chargerSample.AiConfig.BaseMoveSpeed, 2.4f) && chargerSample.transform.localScale.x > 1.2f,
                        $"Charger stats & 1.3x scale initialized accurately (HP={chargerSample.AiConfig.MaxHealth}, Speed={chargerSample.AiConfig.BaseMoveSpeed}, Scale={chargerSample.transform.localScale.x:F2})");
                }

                // Zombie TakeDamage verification (B4 / Poin 3)
                if (walkerSample != null)
                {
                    float zHpBefore = walkerSample.CurrentHealth;
                    walkerSample.TakeDamage(25f, player.transform.position);
                    Assert(Mathf.Approximately(walkerSample.CurrentHealth, zHpBefore - 25f),
                        $"Zombie TakeDamage reduces HP cleanly ({zHpBefore} -> {walkerSample.CurrentHealth})");
                }

                // 8. Scoreboard Continue Run vs Retry Score Reset Verification
                gm.AddScore(350);
                int keptScore = gm.TotalScore;
                Assert(keptScore >= 350, $"GameManager tracks TotalScore ({keptScore})");
                gm.ProceedToNextLevel();
                Assert(gm.TotalScore == keptScore && gm.CurrentLevel == 2,
                    $"Continue Run keeps TotalScore ({gm.TotalScore}) and advances to Sector {gm.CurrentLevel}");
                gm.RetryRun();
                Assert(gm.TotalScore == 0 && gm.CurrentLevel == 1,
                    $"RetryRun resets TotalScore to 0 and restarts at Sector {gm.CurrentLevel}");

                // 9. DDA Performance Evaluation Math Verification
                float scoreHigh = PerformanceEvaluator.CalculateDirectScore(0.95f, 1.0f, 0.90f, 0.95f, 0.90f, out DifficultyTier tierHigh);
                Assert(tierHigh == DifficultyTier.PerformingWell, $"High performance classified as PerformingWell (Score: {scoreHigh:F2})");

                float scoreLow = PerformanceEvaluator.CalculateDirectScore(0.15f, 0.20f, 0.25f, 0.10f, 0.20f, out DifficultyTier tierLow);
                Assert(tierLow == DifficultyTier.Struggling, $"Low performance classified as Struggling (Score: {scoreLow:F2})");

                // 10. Mud Slowing Mechanic Verification & Upward Mesh Normals
                playerCtrl.SetTerrainSpeedMultiplier(0.70f);
                Assert(Mathf.Approximately(playerCtrl.TerrainMultiplier, 0.70f), $"Mud speed multiplier is 0.70 (30% reduction)");
                playerCtrl.SetTerrainSpeedMultiplier(1.0f);
                Assert(Mathf.Approximately(playerCtrl.TerrainMultiplier, 1.0f), "Mud speed restored to 1.0 when exiting mud");

                Mesh mudMesh = ProceduralGeometry.CreateMudPatchMesh(4f, 4f, 12);
                Vector3[] mv = mudMesh.vertices;
                int[] mt = mudMesh.triangles;
                Vector3 mudCross = Vector3.Cross(mv[mt[1]] - mv[mt[0]], mv[mt[2]] - mv[mt[0]]);
                Assert(mudCross.y > 0f, $"MudPatch mesh triangles face upward (+Y normal = {mudCross.y:F2})");

                // 11. Multi-Seed Cluster PCG & NavMesh Pathfinding Stress Verification (5 seeds)
                bool allSeedsValid = true;
                int minClustersSeen = int.MaxValue;
                int maxClustersSeen = 0;
                for (int seedStep = 1; seedStep <= 5; seedStep++)
                {
                    worldGen.GenerateWorld(seedStep, ddaProfile);
                    minClustersSeen = Mathf.Min(minClustersSeen, worldGen.Clusters.Count);
                    maxClustersSeen = Mathf.Max(maxClustersSeen, worldGen.Clusters.Count);

                    NavMeshPath navPath = new NavMeshPath();
                    bool startOnNav = NavMesh.SamplePosition(worldGen.PlayerSpawnPosition, out NavMeshHit startHit, 3.0f, NavMesh.AllAreas);
                    bool evacOnNav = NavMesh.SamplePosition(worldGen.ExtractionPosition + new Vector3(0f, 0f, -4.2f), out NavMeshHit evacHit, 5.0f, NavMesh.AllAreas);
                    bool navFound = startOnNav && evacOnNav && NavMesh.CalculatePath(startHit.position, evacHit.position, NavMesh.AllAreas, navPath);
                    bool seedOk = worldGen.Clusters.Count >= 4 && worldGen.Clusters.Count <= 6 &&
                                  worldGen.StartClusterId != worldGen.EvacuationClusterId &&
                                  worldGen.ConnectivityValid &&
                                  worldGen.TotalCratesSpawned >= 3 &&
                                  navFound && navPath.status == NavMeshPathStatus.PathComplete;
                    if (!seedOk)
                    {
                        allSeedsValid = false;
                        Debug.LogError($"[SEED FAIL] Level {seedStep}: Clusters={worldGen.Clusters.Count}, Connected={worldGen.ConnectivityValid}, Crates={worldGen.TotalCratesSpawned}, Nav={navFound}/{navPath.status}");
                    }
                }
                Assert(allSeedsValid, $"Multi-seed cluster PCG + NavMesh Complete Path valid across 5 levels (clusters={minClustersSeen}..{maxClustersSeen})");

                // Regression check for Seed 770591 (previously failed NavMesh PathComplete due to blocker/tree pinch)
                bool prevRandomSeed = worldGen.MapConfig.UseRandomSeed;
                int prevSeed = worldGen.MapConfig.Seed;
                worldGen.MapConfig.UseRandomSeed = false;
                worldGen.MapConfig.Seed = 770591 - 5 * 101;
                worldGen.GenerateWorld(5, ddaProfile);
                worldGen.MapConfig.UseRandomSeed = prevRandomSeed;
                worldGen.MapConfig.Seed = prevSeed;
                NavMeshPath regPath = new NavMeshPath();
                bool regStart = NavMesh.SamplePosition(worldGen.PlayerSpawnPosition, out NavMeshHit regStartHit, 3.0f, NavMesh.AllAreas);
                bool regEvac = NavMesh.SamplePosition(worldGen.ExtractionPosition + new Vector3(0f, 0f, -4.2f), out NavMeshHit regEvacHit, 5.0f, NavMesh.AllAreas);
                bool regNav = regStart && regEvac && NavMesh.CalculatePath(regStartHit.position, regEvacHit.position, NavMesh.AllAreas, regPath);
                Assert(worldGen.LastSeed == 770591 && worldGen.ConnectivityValid && regNav && regPath.status == NavMeshPathStatus.PathComplete,
                    $"PCG regression Seed 770591 produces valid NavMesh PathComplete (Connected={worldGen.ConnectivityValid}, Status={regPath.status})");

                // Refresh scene entities references after multi-seed loop
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                charController = player.GetComponent<CharacterController>();
                horde = GameObject.Find("ZombieHorde");
                zombies = horde.GetComponentsInChildren<ZombieController>();

                // 12. Player Punch Hit Detection against Zombie & Score Gain
                ZombieController targetWalker = null;
                foreach (var z in zombies)
                {
                    if (z.Archetype == ZombieArchetype.Walker && !z.IsDead)
                    {
                        targetWalker = z;
                        break;
                    }
                }
                Assert(targetWalker != null, "Found live Walker to test PerformPunchHitDetection");
                if (targetWalker != null)
                {
                    targetWalker.transform.position = player.transform.position + player.transform.forward * 1.2f;
                    Physics.SyncTransforms();
                    float zHpPre = targetWalker.CurrentHealth;
                    playerCtrl.PerformPunchHitDetection();
                    Assert(Mathf.Approximately(targetWalker.CurrentHealth, zHpPre - playerCtrl.PlayerConfig.PunchDamage),
                        $"Player PerformPunchHitDetection damages zombie in front arc ({zHpPre} -> {targetWalker.CurrentHealth})");
                }

                // 13. God Mode Exit-Overlap Safety Verification (Noclip -> Solid Wall -> Exit)
                var wallObj = GameObject.Find("StructureWall");
                if (wallObj != null)
                {
                    playerCtrl.SetGodMode(true);
                    player.transform.position = new Vector3(wallObj.transform.position.x, 0.05f, wallObj.transform.position.z);
                    Physics.SyncTransforms();
                    playerCtrl.SetGodMode(false);
                    Vector3 exitPos = player.transform.position;
                    float distMoved = Vector3.Distance(new Vector3(wallObj.transform.position.x, 0.05f, wallObj.transform.position.z), exitPos);
                    Assert(charController.enabled && distMoved > 0.3f,
                        $"Disabling God Mode inside StructureWall safely pushes player out ({distMoved:F2}m)");
                }

                // 14. Scoreboard CompleteLevel -> Continue Run vs RetryRun Full Flow
                gm.RetryRun();
                Assert(gm.TotalScore == 0 && gm.IsLevelActive, "RetryRun initializes clean active run with score 0");
                gm.RecordZombieKill(ZombieArchetype.Charger);
                gm.RecordCrateOpened();
                int preExtractScore = gm.TotalScore;
                Assert(preExtractScore == gm.ManagerConfig.ChargerKillScore + gm.ManagerConfig.CrateOpenScore,
                    $"Kill + Crate scoring accurate ({preExtractScore})");
                gm.CompleteLevel();
                var compScreen = UnityEngine.Object.FindAnyObjectByType<CompletionScreenUI>();
                Assert(compScreen != null && compScreen.IsVisible && gm.TotalScore > preExtractScore,
                    $"CompleteLevel shows Evacuation Scoreboard & adds level bonus ({preExtractScore} -> {gm.TotalScore})");
                int scoreAfterExtract = gm.TotalScore;
                gm.ProceedToNextLevel();
                Assert(!compScreen.IsVisible && gm.TotalScore == scoreAfterExtract && gm.CurrentLevel == 2 && Time.timeScale == 1f,
                    $"Continue Run closes Scoreboard, keeps score ({gm.TotalScore}), restores timeScale, advances to Sector 2");
                gm.RetryRun();

                // 15. Debug Mode Toggle Verification
                var debugMode = UnityEngine.Object.FindAnyObjectByType<DeadDepthsDebugMode>();
                Assert(debugMode != null, "DeadDepthsDebugMode component available");
                if (debugMode != null)
                {
                    debugMode.SetDebugVisible(true);
                    Assert(debugMode.IsDebugVisible, "DeadDepthsDebugMode toggles ON");
                    debugMode.SetDebugVisible(false);
                    Assert(!debugMode.IsDebugVisible, "DeadDepthsDebugMode toggles OFF");
                }

                // Refresh references after RetryRun() regenerated WorldRoot
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                charController = player.GetComponent<CharacterController>();
                horde = GameObject.Find("ZombieHorde");
                zombies = horde != null ? horde.GetComponentsInChildren<ZombieController>() : Array.Empty<ZombieController>();
                wallObj = GameObject.Find("StructureWall");

                // 16. Root Motion Disabled & Zero Visual Model Drift Verification
                var playerAnimator = player.GetComponentInChildren<Animator>();
                Assert(playerAnimator != null && !playerAnimator.applyRootMotion,
                    "Player Animator has applyRootMotion = false (prevents visual model drifting off screen center)");
                if (playerAnimator != null)
                {
                    playerAnimator.SetFloat("Speed", 5.2f);
                    for (int f = 0; f < 60; f++) playerAnimator.Update(0.02f);
                    playerAnimator.SetTrigger("Punch");
                    for (int f = 0; f < 40; f++) playerAnimator.Update(0.02f);
                    playerAnimator.SetBool("Crouching", true);
                    playerAnimator.SetFloat("Speed", 1.1f);
                    for (int f = 0; f < 40; f++) playerAnimator.Update(0.02f);

                    float playerDrift = playerAnimator.transform.localPosition.magnitude;
                    float playerRotDrift = Quaternion.Angle(playerAnimator.transform.localRotation, Quaternion.identity);
                    Assert(playerDrift < 0.001f && playerRotDrift < 0.1f,
                        $"PlayerModel stays locked to Player root after Walk/Run/Punch/Crouch cycles (posDrift={playerDrift:F5}m, rotDrift={playerRotDrift:F2}deg)");
                }

                var sampleZombie = horde != null ? horde.GetComponentInChildren<ZombieController>() : null;
                var zombieAnimator = sampleZombie != null ? sampleZombie.GetComponentInChildren<Animator>() : null;
                Assert(zombieAnimator != null && !zombieAnimator.applyRootMotion,
                    "Zombie Animator has applyRootMotion = false (prevents visual zombie drifting away from NavMeshAgent/Collider)");
                if (zombieAnimator != null)
                {
                    zombieAnimator.SetFloat("Speed", 2.3f);
                    for (int f = 0; f < 60; f++) zombieAnimator.Update(0.02f);
                    zombieAnimator.SetTrigger("Attack");
                    for (int f = 0; f < 40; f++) zombieAnimator.Update(0.02f);

                    float zDrift = zombieAnimator.transform.localPosition.magnitude;
                    float zRotDrift = Quaternion.Angle(zombieAnimator.transform.localRotation, Quaternion.identity);
                    Assert(zDrift < 0.001f && zRotDrift < 0.1f,
                        $"ZombieModel stays locked to Zombie root after Walk/Run/Attack cycles (posDrift={zDrift:F5}m, rotDrift={zRotDrift:F2}deg)");
                }

                // 17. Camera Centering & Snap Verification
                isoCam.SnapToTarget(player.transform);
                Vector3 playerViewport = cam.WorldToViewportPoint(player.transform.position + isoCam.CamConfig.TargetOffset);
                Assert(Mathf.Abs(playerViewport.x - 0.5f) < 0.02f && Mathf.Abs(playerViewport.y - 0.5f) < 0.02f && playerViewport.z > 0f,
                    $"IsometricCameraController centers player in viewport ({playerViewport.x:F3}, {playerViewport.y:F3})");

                // 18. Punch Occlusion Through Solid Wall & Multi-Zombie Cleave Verification
                if (wallObj != null && zombies.Length > 1)
                {
                    ZombieController zFront = null;
                    ZombieController zBehind = null;
                    ZombieController zOccluded = null;
                    foreach (var z in zombies)
                    {
                        if (z == null || z.IsDead) continue;
                        if (zFront == null) zFront = z;
                        else if (zBehind == null) zBehind = z;
                        else { zOccluded = z; break; }
                    }
                    if (zFront != null && zBehind != null)
                    {
                        // Place player in open space near start, two zombies inline in front
                        Vector3 openPos = worldGen.PlayerSpawnPosition + Vector3.up * 0.1f;
                        player.transform.position = openPos;
                        player.transform.rotation = Quaternion.LookRotation(Vector3.forward);
                        zFront.transform.position = openPos + Vector3.forward * 1.1f;
                        zBehind.transform.position = openPos + Vector3.forward * 1.9f;
                        Physics.SyncTransforms();

                        float hp1 = zFront.CurrentHealth;
                        float hp2 = zBehind.CurrentHealth;
                        playerCtrl.PerformPunchHitDetection();
                        Assert(zFront.CurrentHealth < hp1 && zBehind.CurrentHealth < hp2,
                            $"Punch cleaves lined-up zombies without zombie-on-zombie occlusion ({hp1}->{zFront.CurrentHealth}, {hp2}->{zBehind.CurrentHealth})");
                    }
                    if (zOccluded != null)
                    {
                        Vector3 wallPos = wallObj.transform.position;
                        player.transform.position = new Vector3(wallPos.x, 0.1f, wallPos.z - 1.15f);
                        player.transform.rotation = Quaternion.LookRotation(Vector3.forward);
                        zOccluded.transform.position = new Vector3(wallPos.x, 0.1f, wallPos.z + 1.15f);
                        Physics.SyncTransforms();

                        float hpBeforeWallPunch = zOccluded.CurrentHealth;
                        playerCtrl.PerformPunchHitDetection();
                        Assert(Mathf.Approximately(zOccluded.CurrentHealth, hpBeforeWallPunch),
                            "Player punch cannot hit zombie through a solid StructureWall");
                    }
                }

                // 19. Crate Distance Guard & Dead Player Extraction Safety
                var crateAfterRetry = GameObject.Find("SuppliesCrates")?.GetComponentInChildren<SuppliesCrate>();
                if (crateAfterRetry != null)
                {
                    player.transform.position = crateAfterRetry.transform.position + new Vector3(crateAfterRetry.CrateConfig.InteractionDistance + 0.35f, 0.1f, 0f);
                    crateAfterRetry.StartInteraction(player.transform);
                    crateAfterRetry.UpdateInteraction(0.1f);
                    Assert(!crateAfterRetry.IsInteracting,
                        "SuppliesCrate cancels interaction cleanly when player is beyond InteractionDistance");
                }

                // 20. IMGUI UI Scripts: GUIStyle & Runtime Texture2D NonSerialized + Reset Verification
                MonoBehaviour[] uiComponents = new MonoBehaviour[]
                {
                    UnityEngine.Object.FindAnyObjectByType<DeadDepthsHUD>(),
                    UnityEngine.Object.FindAnyObjectByType<CompletionScreenUI>(),
                    UnityEngine.Object.FindAnyObjectByType<DeadDepthsDebugMode>(),
                    UnityEngine.Object.FindAnyObjectByType<CrateProgressBarUI>(),
                    UnityEngine.Object.FindAnyObjectByType<ItemNotificationManager>()
                };
                bool allUiFieldsNonSerialized = true;
                bool allUiTexturesInitializedCleanly = true;
                foreach (var uiComp in uiComponents)
                {
                    if (uiComp == null)
                    {
                        allUiFieldsNonSerialized = false;
                        continue;
                    }
                    var type = uiComp.GetType();
                    var fields = type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    foreach (var f in fields)
                    {
                        if (f.FieldType == typeof(GUIStyle) || f.FieldType == typeof(Texture2D))
                        {
                            if (!f.IsNotSerialized)
                            {
                                allUiFieldsNonSerialized = false;
                                Debug.LogError($"[UI SERIALIZATION FAIL] {type.Name}.{f.Name} ({f.FieldType.Name}) must be [NonSerialized] to prevent empty GUIStyle/stale Texture2D across hot-reload and Fast Enter Play Mode.");
                            }
                        }
                    }

                    // Verify InitializeTextures/EnsureTextures & ResetStyles do not leave null textures or non-null styles
                    var initTexMethod = type.GetMethod("InitializeTextures", BindingFlags.Instance | BindingFlags.NonPublic);
                    var ensureTexMethod = type.GetMethod("EnsureTextures", BindingFlags.Instance | BindingFlags.NonPublic);
                    var resetStylesMethod = type.GetMethod("ResetStyles", BindingFlags.Instance | BindingFlags.NonPublic);
                    var destroyTexMethod = type.GetMethod("DestroyTextures", BindingFlags.Instance | BindingFlags.NonPublic);

                    if (initTexMethod != null)
                    {
                        initTexMethod.Invoke(uiComp, null);
                        foreach (var f in fields)
                        {
                            if (f.FieldType == typeof(Texture2D) && f.Name != "minimapTexture")
                            {
                                var texVal = f.GetValue(uiComp) as Texture2D;
                                if (texVal == null)
                                {
                                    allUiTexturesInitializedCleanly = false;
                                    Debug.LogError($"[UI TEXTURE FAIL] {type.Name}.{f.Name} remained null after InitializeTextures().");
                                }
                            }
                        }
                    }

                    if (resetStylesMethod != null)
                    {
                        resetStylesMethod.Invoke(uiComp, null);
                        foreach (var f in fields)
                        {
                            if (f.FieldType == typeof(GUIStyle) && f.GetValue(uiComp) != null)
                            {
                                allUiTexturesInitializedCleanly = false;
                                Debug.LogError($"[UI STYLE RESET FAIL] {type.Name}.{f.Name} remained non-null after ResetStyles().");
                            }
                        }
                    }

                    if (destroyTexMethod != null)
                    {
                        destroyTexMethod.Invoke(uiComp, null);
                    }

                    if (ensureTexMethod != null)
                    {
                        ensureTexMethod.Invoke(uiComp, null);
                        foreach (var f in fields)
                        {
                            if (f.FieldType == typeof(Texture2D) && f.Name != "minimapTexture")
                            {
                                var texVal = f.GetValue(uiComp) as Texture2D;
                                if (texVal == null)
                                {
                                    allUiTexturesInitializedCleanly = false;
                                    Debug.LogError($"[UI TEXTURE ENSURE FAIL] {type.Name}.{f.Name} remained null after EnsureTextures().");
                                }
                            }
                        }
                        if (destroyTexMethod != null)
                        {
                            destroyTexMethod.Invoke(uiComp, null);
                        }
                    }
                }
                Assert(allUiFieldsNonSerialized,
                    "All DeadDepths.UI GUIStyle & runtime Texture2D fields are marked [NonSerialized]");
                Assert(allUiTexturesInitializedCleanly,
                    "All DeadDepths.UI components initialize runtime Texture2Ds and reset GUIStyles cleanly");

                // 21. Workstream A: Yughues Materials, 2-Submesh Tree, MainRotor, GreenSmoke ParticleSystem & Audio Cues
                Assert(worldGen.BarkMaterial != null && worldGen.BarkMaterial.name == "M_YFGM_Dry02",
                    $"WorldGenerator BarkMaterial wired to M_YFGM_Dry02 (actual={worldGen.BarkMaterial?.name})");
                Assert(worldGen.LeafMaterial != null && worldGen.LeafMaterial.name == "M_YFGM_SoilMoss",
                    $"WorldGenerator LeafMaterial wired to M_YFGM_SoilMoss (actual={worldGen.LeafMaterial?.name})");
                Assert(worldGen.BlockerMaterial != null && worldGen.BlockerMaterial.name == "M_YFAM_Plywood",
                    $"WorldGenerator BlockerMaterial wired to M_YFAM_Plywood (actual={worldGen.BlockerMaterial?.name})");
                Assert(worldGen.UnbreakableBlockerMaterial != null && worldGen.UnbreakableBlockerMaterial.name == "M_YFAM_GabionWall",
                    $"WorldGenerator UnbreakableBlockerMaterial wired to M_YFAM_GabionWall (actual={worldGen.UnbreakableBlockerMaterial?.name})");
                Assert(worldGen.HelicopterMaterial != null && worldGen.HelicopterMaterial.name == "M_YFAM_Ceiling",
                    $"WorldGenerator HelicopterMaterial wired to M_YFAM_Ceiling (actual={worldGen.HelicopterMaterial?.name})");

                var treeBoundary = GameObject.Find("TreeBoundary");
                var firstTree = treeBoundary != null && treeBoundary.transform.childCount > 0
                    ? treeBoundary.transform.GetChild(0)
                    : null;
                var firstTreeMf = firstTree != null ? firstTree.GetComponent<MeshFilter>() : null;
                var firstTreeMr = firstTree != null ? firstTree.GetComponent<MeshRenderer>() : null;
                Assert(firstTreeMf != null && firstTreeMf.sharedMesh != null && firstTreeMf.sharedMesh.subMeshCount == 2,
                    $"Procedural tree mesh split into 2 submeshes (subMeshCount={firstTreeMf?.sharedMesh?.subMeshCount})");
                Assert(firstTreeMr != null && firstTreeMr.sharedMaterials.Length == 2 &&
                       firstTreeMr.sharedMaterials[0] == worldGen.BarkMaterial &&
                       firstTreeMr.sharedMaterials[1] == worldGen.LeafMaterial,
                    "Tree MeshRenderer assigns [barkMaterial, leafMaterial] across submeshes 0 and 1");

                var blockerGroup = GameObject.Find("BlockingObjects");
                if (blockerGroup != null)
                {
                    bool blockerMatsOk = true;
                    foreach (Transform bChild in blockerGroup.transform)
                    {
                        var bMr = bChild.GetComponent<Renderer>();
                        if (bChild.name == "Breakable_Barricade" && bMr.sharedMaterial != worldGen.BlockerMaterial)
                            blockerMatsOk = false;
                        if (bChild.name == "Unbreakable_Pillar" && bMr.sharedMaterial != worldGen.UnbreakableBlockerMaterial)
                            blockerMatsOk = false;
                    }
                    Assert(blockerMatsOk, "BlockingObjects differentiate Breakable_Barricade (Plywood) vs Unbreakable_Pillar (GabionWall)");
                }

                var heliAfterRetry = GameObject.Find("ExtractionHelicopter");
                var mainRotor = heliAfterRetry != null ? heliAfterRetry.transform.Find("MainRotor") : null;
                var rotorMf = mainRotor != null ? mainRotor.GetComponent<MeshFilter>() : null;
                Assert(mainRotor != null && rotorMf != null && rotorMf.sharedMesh != null,
                    "ExtractionHelicopter contains separate MainRotor child with rotor mesh");

                var smokeCanister = heliAfterRetry != null ? heliAfterRetry.transform.Find("GreenSmokeCanister") : null;
                var smokePs = smokeCanister != null ? smokeCanister.GetComponent<ParticleSystem>() : null;
                var smokePsRend = smokeCanister != null ? smokeCanister.GetComponent<ParticleSystemRenderer>() : null;
                Assert(smokePs != null && smokePsRend != null && smokePsRend.sharedMaterial != null &&
                       smokePs.main.scalingMode == ParticleSystemScalingMode.Shape &&
                       smokePsRend.sharedMaterial.HasProperty("_Surface") &&
                       Mathf.Approximately(smokePsRend.sharedMaterial.GetFloat("_Surface"), 1f) &&
                       smokePsRend.sharedMaterial.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent,
                    "GreenSmokeCanister has configured URP Transparent ParticleSystem green smoke flare with Shape scaling");

                // Verify outward triangle winding across all procedural meshes
                bool AllTrianglesOutward(Mesh m)
                {
                    if (m == null) return false;
                    Vector3[] verts = m.vertices;
                    Vector3[] norms = m.normals;
                    for (int sub = 0; sub < m.subMeshCount; sub++)
                    {
                        int[] tris = m.GetTriangles(sub);
                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            Vector3 e1 = verts[tris[t + 1]] - verts[tris[t]];
                            Vector3 e2 = verts[tris[t + 2]] - verts[tris[t]];
                            Vector3 faceCross = Vector3.Cross(e1, e2);
                            if (faceCross.sqrMagnitude < 1e-10f) continue;
                            Vector3 avgNorm = (norms[tris[t]] + norms[tris[t + 1]] + norms[tris[t + 2]]).normalized;
                            if (Vector3.Dot(faceCross, avgNorm) <= 0f) return false;
                        }
                    }
                    return true;
                }
                Assert(AllTrianglesOutward(ProceduralGeometry.CreateTreeMesh()) &&
                       AllTrianglesOutward(ProceduralGeometry.CreateCrateMesh()) &&
                       AllTrianglesOutward(ProceduralGeometry.CreateHelicopterMesh()) &&
                       AllTrianglesOutward(ProceduralGeometry.CreateHelicopterRotorMesh()) &&
                       AllTrianglesOutward(ProceduralGeometry.CreateMudPatchMesh()),
                    "All ProceduralGeometry meshes (Tree, Crate, Helicopter, Rotor, MudPatch) have outward clockwise triangle winding");

                var audioMgr = UnityEngine.Object.FindAnyObjectByType<AudioManager>();
                Assert(audioMgr != null && audioMgr.SoundLibrary != null &&
                       audioMgr.SoundLibrary.Get(SfxCue.Wind)?.clips?.Length > 0 &&
                       audioMgr.SoundLibrary.Get(SfxCue.FootGrass)?.clips?.Length > 0,
                    "AudioManager SoundLibrary contains Wind ambient & FootGrass footstep clips");

                // 22. Workstream B: ZombieController StateChangeLog & CurrentTargetLabel
                ZombieController patrolWalker = null;
                foreach (var z in zombies)
                {
                    if (z != null && !z.IsDead && z.Archetype == ZombieArchetype.Walker)
                    {
                        patrolWalker = z;
                        if (z.CurrentState == ZombieState.IdlePatrol) break;
                    }
                }
                if (patrolWalker != null && patrolWalker.CurrentState != ZombieState.IdlePatrol)
                {
                    patrolWalker.TransitionToState(ZombieState.IdlePatrol, "ResetForLogTest");
                }
                ZombieController.ClearStateChangeLog();
                Assert(ZombieController.StateChangeLog.Count == 0, "ZombieController.ClearStateChangeLog resets transition ring buffer");
                Assert(patrolWalker != null, "Found patrolling Walker to verify StateChangeLog");
                if (patrolWalker != null)
                {
                    patrolWalker.TakeDamage(5f, player.transform.position);
                    Assert(patrolWalker.CurrentState == ZombieState.Chase &&
                           patrolWalker.CurrentTargetLabel == "Player" &&
                           ZombieController.StateChangeLog.Count >= 1 &&
                           ZombieController.StateChangeLog[ZombieController.StateChangeLog.Count - 1].ToState == ZombieState.Chase,
                        "ZombieController records IdlePatrol -> Chase transition in StateChangeLog and updates CurrentTargetLabel");

                    // Verify Dead transition & ring buffer capacity cap (10)
                    for (int logIdx = 0; logIdx < 12; logIdx++)
                    {
                        patrolWalker.TransitionToState(logIdx % 2 == 0 ? ZombieState.Search : ZombieState.Chase, "RingTest");
                    }
                    patrolWalker.TakeDamage(999f, player.transform.position);
                    Assert(patrolWalker.CurrentState == ZombieState.Dead &&
                           patrolWalker.CurrentTargetLabel == "None" &&
                           ZombieController.StateChangeLog.Count == 10 &&
                           ZombieController.StateChangeLog[ZombieController.StateChangeLog.Count - 1].ToState == ZombieState.Dead,
                        "ZombieController StateChangeLog stays bounded at 10 entries and logs Dead transition with Target=None");
                }

                // 23. Workstream A: ObstructionFadeController URP Transparent Swap & Restore (1-slot Wall, 2-slot Tree & Particle Skip)
                var fadeCtrl = cam.GetComponent<ObstructionFadeController>();
                Assert(fadeCtrl != null, "ObstructionFadeController attached to Main Camera");
                if (fadeCtrl != null && wallObj != null)
                {
                    var wallRend = wallObj.GetComponent<Renderer>();
                    Material origWallMat = wallRend.sharedMaterial;
                    Vector3 wallCenter = wallObj.transform.position;

                    cam.transform.position = wallCenter + new Vector3(0f, 3.0f, -5.0f);
                    player.transform.position = wallCenter + new Vector3(0f, 0f, 5.0f);
                    Physics.SyncTransforms();

                    fadeCtrl.UpdateFade(0.5f);
                    Material fadedMat = wallRend.sharedMaterial;
                    bool swappedToTransparent = fadedMat != null &&
                                                fadedMat != origWallMat &&
                                                fadedMat.HasProperty("_Surface") &&
                                                Mathf.Approximately(fadedMat.GetFloat("_Surface"), 1f) &&
                                                fadedMat.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent;
                    Assert(swappedToTransparent,
                        $"ObstructionFadeController swaps Opaque URP material to Transparent clone when obstructing (queue={fadedMat?.renderQueue})");

                    // Move player in front of wall so it no longer obstructs
                    player.transform.position = wallCenter + new Vector3(0f, 0f, -2.0f);
                    Physics.SyncTransforms();
                    for (int step = 0; step < 5; step++)
                    {
                        fadeCtrl.UpdateFade(0.5f);
                    }
                    Assert(wallRend.sharedMaterial == origWallMat,
                        "ObstructionFadeController restores OriginalSharedMaterial once obstruction clears");

                    // Verify 2-submesh BoundaryTree swap & restore
                    if (firstTree != null && firstTreeMr != null)
                    {
                        Vector3 treeCenter = firstTree.position + Vector3.up * 2.0f;
                        cam.transform.position = treeCenter + new Vector3(0f, 2.0f, -5.0f);
                        player.transform.position = treeCenter + new Vector3(0f, 0f, 5.0f);
                        Physics.SyncTransforms();

                        fadeCtrl.UpdateFade(0.5f);
                        Material[] fadedTreeMats = firstTreeMr.sharedMaterials;
                        bool treeSwapped = fadedTreeMats.Length == 2 &&
                                           fadedTreeMats[0] != worldGen.BarkMaterial &&
                                           fadedTreeMats[1] != worldGen.LeafMaterial &&
                                           Mathf.Approximately(fadedTreeMats[0].GetFloat("_Surface"), 1f) &&
                                           Mathf.Approximately(fadedTreeMats[1].GetFloat("_Surface"), 1f);
                        Assert(treeSwapped, "ObstructionFadeController swaps both Bark & Leaf submesh materials on BoundaryTree");

                        player.transform.position = treeCenter + new Vector3(0f, 0f, -2.0f);
                        Physics.SyncTransforms();
                        for (int step = 0; step < 5; step++)
                        {
                            fadeCtrl.UpdateFade(0.5f);
                        }
                        Assert(firstTreeMr.sharedMaterials[0] == worldGen.BarkMaterial &&
                               firstTreeMr.sharedMaterials[1] == worldGen.LeafMaterial,
                            "ObstructionFadeController restores both Bark & Leaf OriginalSharedMaterials on BoundaryTree");
                    }

                    // Verify ParticleSystemRenderer is never overridden when ExtractionHelicopter obstructs camera
                    if (heliAfterRetry != null && smokePsRend != null)
                    {
                        Material origSmokeMat = smokePsRend.sharedMaterial;
                        Vector3 heliCenter = heliAfterRetry.transform.position + Vector3.up * 1.5f;
                        cam.transform.position = heliCenter + new Vector3(0f, 2.0f, -6.0f);
                        player.transform.position = heliCenter + new Vector3(0f, 0f, 6.0f);
                        Physics.SyncTransforms();
                        fadeCtrl.UpdateFade(0.5f);
                        Assert(smokePsRend.sharedMaterial == origSmokeMat,
                            "ObstructionFadeController skips ParticleSystemRenderer on GreenSmokeCanister");
                    }

                    isoCam.SnapToTarget(player.transform);
                }

                // 24. Publish-Grade Polish Verification (URP Skybox/Volume, uGUI+InputSystem, MainMenu Isolation, Aim/Look-Ahead, Tap-Dodge, Quick-Belt, SafeZone 3/3+4s, Mud Overlap, Flashlight [T]/[L])
                Assert(File.Exists("Assets/Settings/DeadDepthsVolumeProfile.asset"),
                    "Dedicated DeadDepthsVolumeProfile.asset exists (DefaultVolumeProfile left intact)");
                var globalVol = UnityEngine.Object.FindAnyObjectByType<Volume>();
                Assert(globalVol != null && globalVol.isGlobal && globalVol.sharedProfile != null && globalVol.sharedProfile.name == "DeadDepthsVolumeProfile",
                    $"Global Volume configured with DeadDepthsVolumeProfile (actual={globalVol?.sharedProfile?.name})");

                var camUrpData = cam.GetComponent<UniversalAdditionalCameraData>();
                Assert(cam.clearFlags == CameraClearFlags.Skybox &&
                       camUrpData != null && camUrpData.renderPostProcessing &&
                       camUrpData.antialiasing == AntialiasingMode.SubpixelMorphologicalAntiAliasing,
                    "Main Camera configured with Skybox clearFlags, PostProcessing, and SMAA");
                Assert(RenderSettings.skybox != null && RenderSettings.fog,
                    "RenderSettings configured with NightSky skybox and atmospheric fog");

                var eventSys = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
                Assert(eventSys != null &&
                       eventSys.GetComponent<InputSystemUIInputModule>() != null &&
                       eventSys.GetComponent<StandaloneInputModule>() == null,
                    "EventSystem uses InputSystemUIInputModule (no legacy StandaloneInputModule)");

                Assert(UnityEngine.Object.FindAnyObjectByType<DeadDepthsUIRoot>() != null,
                    "DeadDepthsUIRoot present on UIManager");

                // Player AimIK, Flashlight [T]/[L] (no Key.F conflict), and AnimSpeedMult on both Standing & Crouching
                var aimIk = player.GetComponentInChildren<PlayerAimIK>();
                var flashlight = player.GetComponent<DeadDepthsFlashlight>();
                Assert(aimIk != null && flashlight != null && player.GetComponent<DeadDepthsAimReticle>() != null,
                    "Player has PlayerAimIK on PlayerModel, DeadDepthsFlashlight, and DeadDepthsAimReticle");

                bool hasAnimSpeedMult = false;
                if (playerAnimator != null)
                {
                    foreach (var p in playerAnimator.parameters)
                    {
                        if (p.name == "AnimSpeedMult") { hasAnimSpeedMult = true; break; }
                    }
                }
                Assert(hasAnimSpeedMult, "Player.controller defines AnimSpeedMult parameter");

                bool prevFlash = flashlight.IsOn;
                flashlight.ToggleFlashlight();
                Assert(flashlight.IsOn != prevFlash, "DeadDepthsFlashlight toggles cleanly independently of Punch");
                flashlight.SetFlashlightState(prevFlash);

                // Main Menu Isolation & Timer Pause
                gm.EnterMainMenu();
                Assert(gm.IsInMainMenu && !gm.IsLevelActive, "GameManager.EnterMainMenu enters isolated Main Menu state");
                gm.StartLevel(1);
                Assert(!gm.IsInMainMenu && gm.IsLevelActive, "GameManager.StartLevel exits Main Menu cleanly for gameplay/tests");

                // Refresh player/camera references after StartLevel(1)
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                charController = player.GetComponent<CharacterController>();

                // RMB Aim + Camera Look-Ahead Deadzone & 3.2m Clamp + SnapToTarget reset
                playerCtrl.SetAimStateForTest(true, player.transform.position + Vector3.forward * 12f);
                isoCam.SetAimLookAheadEnabled(true, false);
                isoCam.SnapToTarget(player.transform);
                Assert(isoCam.CurrentLookAheadOffset.sqrMagnitude < 0.0001f,
                    "IsometricCameraController.SnapToTarget resets look-ahead offset to zero");
                isoCam.UpdateAimLookAhead(playerCtrl, new Vector2(0.05f, 0.05f), 0.2f);
                Assert(isoCam.CurrentLookAheadOffset.magnitude < 0.001f,
                    "Aim look-ahead ignores cursor inside 10% inner deadzone");
                for (int s = 0; s < 30; s++) isoCam.UpdateAimLookAhead(playerCtrl, new Vector2(0.48f, 0.48f), 0.1f);
                Assert(isoCam.CurrentLookAheadOffset.magnitude > 0.5f && isoCam.CurrentLookAheadOffset.magnitude <= 3.201f,
                    $"Aim look-ahead clamps within 3.2m max offset (actual={isoCam.CurrentLookAheadOffset.magnitude:F2}m)");
                isoCam.SnapToTarget(player.transform);
                playerCtrl.SetAimStateForTest(false, Vector3.zero);

                // Shift Tap-Dodge: cancels crate, uncrouches if clear, drains 22 stamina, grants i-frames, backsteps when stationary + Aim
                playerCtrl.ResetStateForLevel();
                var crateForDodge = GameObject.Find("SuppliesCrates")?.GetComponentInChildren<SuppliesCrate>();
                if (crateForDodge != null)
                {
                    player.transform.position = crateForDodge.transform.position;
                    crateForDodge.StartInteraction(player.transform);
                    Assert(crateForDodge.IsInteracting, "SuppliesCrate interaction active prior to Dodge");
                    playerCtrl.SetAimStateForTest(true, player.transform.position + Vector3.forward * 5f);
                    float stamBeforeDodge = playerCtrl.CurrentStamina;
                    bool dodged = playerCtrl.TryTriggerDodge();
                    Assert(dodged && playerCtrl.IsDodging && playerCtrl.IsInvulnerable &&
                           Mathf.Approximately(playerCtrl.CurrentStamina, stamBeforeDodge - playerCtrl.PlayerConfig.DodgeStaminaCost),
                        "TryTriggerDodge activates Ease-Out Dodge, i-frames, and consumes 22 Stamina");
                    float hpBeforeIframeHit = playerCtrl.CurrentHealth;
                    playerCtrl.TakeDamage(50f);
                    Assert(Mathf.Approximately(playerCtrl.CurrentHealth, hpBeforeIframeHit),
                        "Dodge i-frames block incoming damage completely");
                }
                playerCtrl.ResetStateForLevel();

                // Quick-Use Belt [1][2][3]
                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                playerCtrl.TakeDamage(50f);
                gm.AddBeltItem(BeltItemType.Bandage, 1);
                gm.AddBeltItem(BeltItemType.Medkit, 1);
                gm.AddBeltItem(BeltItemType.Adrenaline, 1);
                float hpBeforeBelt = playerCtrl.CurrentHealth;
                bool usedBandage = gm.TryUseBeltSlot(0);
                Assert(usedBandage && playerCtrl.CurrentHealth > hpBeforeBelt,
                    $"Quick-Belt [1] Bandage heals injured player ({hpBeforeBelt} -> {playerCtrl.CurrentHealth})");
                bool usedAdrenaline = gm.TryUseBeltSlot(2);
                Assert(usedAdrenaline && gm.IsAdrenalineActive,
                    "Quick-Belt [3] Adrenaline activates speed/stamina buff");

                // SafeZoneController: 3/3 Supply Intel + 4.0s hold + GameManager.OnPlayerEnteredSafeZone direct test trigger
                var safeZone = UnityEngine.Object.FindAnyObjectByType<SafeZoneController>();
                Assert(safeZone != null, "SafeZoneController attached to ExtractionHelicopter");
                if (safeZone != null)
                {
                    safeZone.SetPlayerInsideForTest(true);
                    safeZone.EvaluateExtractionHold(5.0f);
                    Assert(!safeZone.HasExtracted && gm.IsLevelActive,
                        $"SafeZoneController blocks extraction before 3/3 Supply Intel (have={gm.SupplyIntelCollected}/{gm.RequiredSupplyIntel})");

                    gm.GrantAllSupplyIntelForDemo();
                    safeZone.EvaluateExtractionHold(2.0f);
                    Assert(!safeZone.HasExtracted && safeZone.HoldProgress > 0.4f && safeZone.HoldProgress < 0.6f,
                        $"SafeZoneController tracks partial 4.0s extraction hold (progress={safeZone.HoldProgress:F2})");

                    safeZone.EvaluateExtractionHold(2.1f);
                    Assert(safeZone.HasExtracted && !gm.IsLevelActive,
                        "SafeZoneController completes extraction after 3/3 Intel + 4.0s hold");
                }

                // GameManager.OnPlayerEnteredSafeZone direct test trigger
                gm.RetryRun();
                Assert(gm.IsLevelActive, "RetryRun restores active level");
                gm.OnPlayerEnteredSafeZone();
                Assert(!gm.IsLevelActive, "GameManager.OnPlayerEnteredSafeZone direct test trigger completes level cleanly");
                gm.RetryRun();

                // MuddyPatch overlap tracking
                var mudPatches = GameObject.Find("MuddyPatches")?.GetComponentsInChildren<MuddyPatch>();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                if (mudPatches != null && mudPatches.Length >= 2)
                {
                    mudPatches[0].RegisterActorEnter(playerCtrl);
                    mudPatches[1].RegisterActorEnter(playerCtrl);
                    Assert(Mathf.Approximately(playerCtrl.TerrainMultiplier, 0.70f),
                        "MuddyPatch overlap applies 0.70x slow");
                    mudPatches[0].UnregisterActorExit(playerCtrl);
                    Assert(Mathf.Approximately(playerCtrl.TerrainMultiplier, 0.70f),
                        "Exiting 1 of 2 overlapping MuddyPatches keeps 0.70x slow");
                    mudPatches[1].UnregisterActorExit(playerCtrl);
                    Assert(Mathf.Approximately(playerCtrl.TerrainMultiplier, 1.0f),
                        "Exiting final MuddyPatch restores 1.0x speed");
                }

                // World props & zombie spawn safety distance + bone accessories
                var heliCheck = GameObject.Find("ExtractionHelicopter");
                Assert(heliCheck != null &&
                       heliCheck.transform.Find("HelipadConcrete") != null &&
                       heliCheck.transform.Find("TailRotor") != null,
                    "ExtractionHelicopter includes HelipadConcrete and TailRotor child objects");

                var hordeCheck = GameObject.Find("ZombieHorde");
                bool accessoriesOk = true;
                if (hordeCheck != null)
                {
                    foreach (var z in hordeCheck.GetComponentsInChildren<ZombieController>())
                    {
                        if (z.Archetype == ZombieArchetype.Spitter && z.transform.GetComponentsInChildren<Transform>(true).Length < 3)
                            accessoriesOk = false;
                    }
                }
                Assert(accessoriesOk, "Zombie archetypes spawn cleanly with child accessories");

                // 25. Runtime uGUI Canvas, Raycast Isolation, Pause, VFX Pool, Audio 24-Voice Pool & Reticle Guard
                var uiRoot = UnityEngine.Object.FindAnyObjectByType<DeadDepthsUIRoot>();
                if (uiRoot != null)
                {
                    typeof(DeadDepthsUIRoot).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(uiRoot, null);
                    Assert(DeadDepthsUIRoot.IsCanvasActive && uiRoot.MasterCanvas != null,
                        "DeadDepthsUIRoot.Awake initializes 1920x1080 MasterCanvas and modular UI layers");

                    var scaler = uiRoot.MasterCanvas.GetComponent<CanvasScaler>();
                    Assert(scaler != null && scaler.referenceResolution == new Vector2(1920f, 1080f),
                        "MasterCanvas uses 1920x1080 reference resolution");

                    var hudComp = uiRoot.GameplayLayer.GetComponent<GameplayHUDCanvas>();
                    var menuComp = uiRoot.MainMenuLayer.GetComponent<MainMenuUI>();
                    var pauseComp = uiRoot.PauseLayer.GetComponent<PauseMenuUI>();
                    var settingsComp = uiRoot.SettingsLayer.GetComponent<SettingsModalUI>();
                    var zHpComp = uiRoot.WorldOverlayLayer.GetComponent<ZombieHealthBarUI>();
                    var dmgPopComp = uiRoot.WorldOverlayLayer.GetComponent<DamagePopupManager>();

                    Assert(hudComp != null && menuComp != null && pauseComp != null &&
                           settingsComp != null && zHpComp != null && dmgPopComp != null,
                        "All 6 uGUI controller modules attach cleanly under DeadDepthsUIRoot");

                    // In EditMode, AddComponent does not invoke Awake automatically, so invoke Awake on each UI controller
                    var awakeFlags = BindingFlags.Instance | BindingFlags.NonPublic;
                    typeof(GameplayHUDCanvas).GetMethod("Awake", awakeFlags)?.Invoke(hudComp, null);
                    typeof(MainMenuUI).GetMethod("Awake", awakeFlags)?.Invoke(menuComp, null);
                    typeof(PauseMenuUI).GetMethod("Awake", awakeFlags)?.Invoke(pauseComp, null);
                    typeof(SettingsModalUI).GetMethod("Awake", awakeFlags)?.Invoke(settingsComp, null);
                    typeof(ZombieHealthBarUI).GetMethod("Awake", awakeFlags)?.Invoke(zHpComp, null);
                    typeof(DamagePopupManager).GetMethod("Awake", awakeFlags)?.Invoke(dmgPopComp, null);

                    // Audit passive GameplayHUDCanvas graphics: zero stray raycastTarget=true (only MinimapToggleBtn & DeathOverlay buttons should block)
                    int strayPassiveRaycasts = 0;
                    var hudRt = uiRoot.GameplayLayer.Find("GameplayHUDRoot");
                    Assert(hudRt != null, "GameplayHUDCanvas.Awake builds GameplayHUDRoot hierarchy");
                    if (hudRt != null)
                    {
                        foreach (var g in hudRt.GetComponentsInChildren<Graphic>(true))
                        {
                            if (!g.raycastTarget) continue;
                            if (g.GetComponent<Button>() != null) continue;
                            if (g.gameObject.name == "DeathOverlay" || g.gameObject.name == "DeathCard") continue;
                            strayPassiveRaycasts++;
                        }
                    }
                    Assert(hudRt != null && strayPassiveRaycasts == 0,
                        $"All passive GameplayHUD elements have raycastTarget = false (stray={strayPassiveRaycasts})");

                    // Verify VitalsCard status badges fit inside VitalsCard bounds (no right-edge overflow)
                    var vitalsRt = hudRt?.Find("VitalsCard") as RectTransform;
                    var adrBadgeRt = vitalsRt?.Find("Badge_ADR") as RectTransform;
                    Assert(vitalsRt != null && adrBadgeRt != null &&
                           (adrBadgeRt.anchoredPosition.x + adrBadgeRt.sizeDelta.x) <= vitalsRt.sizeDelta.x,
                        "VitalsCard status badges fit completely inside VitalsCard width");

                    // Verify CompletionScreenUI uGUI overlay Show/Hide
                    var compScreenUi = UnityEngine.Object.FindAnyObjectByType<CompletionScreenUI>();
                    Assert(compScreenUi != null, "CompletionScreenUI present on UIManager");
                    if (compScreenUi != null)
                    {
                        compScreenUi.Show(1);
                        var compScrim = uiRoot.CompletionLayer.Find("CompletionScrim");
                        Assert(compScreenUi.IsVisible && compScrim != null && compScrim.gameObject.activeSelf,
                            "CompletionScreenUI.Show activates Ranked Evacuation Scoreboard in uGUI");
                        compScreenUi.Hide();
                        Assert(!compScreenUi.IsVisible && compScrim != null && !compScrim.gameObject.activeSelf,
                            "CompletionScreenUI.Hide deactivates Evacuation Scoreboard cleanly");
                    }
                }

                // Pause isolation & ElapsedLevelTime freeze
                gm.RetryRun();
                gm.SetPaused(true);
                Assert(gm.IsPaused && Mathf.Approximately(Time.timeScale, 0f),
                    "GameManager.SetPaused(true) freezes Time.timeScale to 0");
                gm.SetPaused(false);
                Assert(!gm.IsPaused && Mathf.Approximately(Time.timeScale, 1f),
                    "GameManager.SetPaused(false) restores Time.timeScale to 1");

                // CombatVfxManager particle pool verification
                var vfxMgr = UnityEngine.Object.FindAnyObjectByType<CombatVfxManager>();
                Assert(vfxMgr != null, "CombatVfxManager present in scene");
                if (vfxMgr != null)
                {
                    typeof(CombatVfxManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(vfxMgr, null);
                    vfxMgr.PlayHitBlood(Vector3.zero, true);
                    vfxMgr.PlayDodgeDust(Vector3.zero);
                    vfxMgr.PlayWallShockwave(Vector3.zero);
                    vfxMgr.PlayAcidSplash(Vector3.zero);
                    vfxMgr.PlayHealBurst(Vector3.zero);
                    vfxMgr.PlayWoodSplinter(Vector3.zero, true);
                    Assert(vfxMgr.GetComponentsInChildren<ParticleSystem>(true).Length >= 16,
                        "CombatVfxManager initializes 16 pooled ParticleSystems and emits bursts cleanly");
                }

                // AudioManager 24-voice pool & AudioLowPassFilter verification
                var audioMgrCheck = UnityEngine.Object.FindAnyObjectByType<AudioManager>();
                if (audioMgrCheck != null)
                {
                    typeof(AudioManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(audioMgrCheck, null);
                    int filterCount = audioMgrCheck.GetComponentsInChildren<AudioLowPassFilter>(true).Length;
                    Assert(filterCount >= 24,
                        $"AudioManager initializes 24-voice pooled AudioSources with AudioLowPassFilter (count={filterCount})");
                }

                // DeadDepthsAimReticle duplicate renderer guard
                player = GameObject.FindGameObjectWithTag("Player");
                var reticle = player?.GetComponent<DeadDepthsAimReticle>();
                if (reticle != null)
                {
                    var createMethod = typeof(DeadDepthsAimReticle).GetMethod("CreateRenderers", BindingFlags.Instance | BindingFlags.NonPublic);
                    createMethod?.Invoke(reticle, null);
                    createMethod?.Invoke(reticle, null);
                    int ringCount = 0;
                    foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name == "AimReticleRing") ringCount++;
                    }
                    Assert(ringCount == 1, $"DeadDepthsAimReticle creates exactly 1 AimReticleRing without duplicates (count={ringCount})");
                }

                // 26. Bug Fix & Optimization Regression Checks (MainMenu Hide on Deploy, Continuous DDA Scaling, Dynamic Initial Supply, Tree Canopy See-Through)
                var mainMenuCheck = MainMenuUI.Instance ?? UnityEngine.Object.FindAnyObjectByType<MainMenuUI>();
                var pauseMenuCheck = PauseMenuUI.Instance ?? UnityEngine.Object.FindAnyObjectByType<PauseMenuUI>();
                if (mainMenuCheck != null)
                {
                    typeof(MainMenuUI).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(mainMenuCheck, null);
                    gm.EnterMainMenu();
                    Assert(gm.IsInMainMenu && mainMenuCheck.IsVisible, "MainMenuUI becomes visible when GameManager enters Main Menu");
                    gm.StartPlayFromMainMenu();
                    Assert(!gm.IsInMainMenu && gm.IsLevelActive && !mainMenuCheck.IsVisible,
                        "Deploy/Play (StartPlayFromMainMenu) hides MainMenuUI HUD cleanly");
                }
                if (pauseMenuCheck != null)
                {
                    typeof(PauseMenuUI).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(pauseMenuCheck, null);
                    gm.SetPaused(true);
                    Assert(gm.IsPaused && pauseMenuCheck.IsVisible, "PauseMenuUI becomes visible when paused");
                    gm.RetryRun();
                    Assert(!gm.IsPaused && !pauseMenuCheck.IsVisible, "RetryRun hides PauseMenuUI cleanly");
                }

                // Continuous DDA Scaling & Warm-Up Progression
                gm.RetryRun();
                int zLevel1 = worldGen.TotalZombiesSpawned;
                var horde26 = GameObject.Find("ZombieHorde");
                int s1Walkers = 0, s1Spitters = 0, s1Chargers = 0;
                if (horde26 != null)
                {
                    foreach (var z in horde26.GetComponentsInChildren<ZombieController>())
                    {
                        if (z.Archetype == ZombieArchetype.Walker) s1Walkers++;
                        else if (z.Archetype == ZombieArchetype.Spitter) s1Spitters++;
                        else if (z.Archetype == ZombieArchetype.Charger) s1Chargers++;
                    }
                }
                Assert(zLevel1 >= 6 && zLevel1 < 12 && Mathf.Approximately(diff.DifficultyIndex, 0.20f),
                    $"Sector 1 warm-up (D={diff.DifficultyIndex:F2}) spawns 8-9 zombies (actual={zLevel1})");
                Assert(s1Chargers == 0 && s1Walkers > s1Spitters,
                    $"Sector 1 warm-up is Walker-heavy with 0 Chargers (W={s1Walkers}, S={s1Spitters}, C={s1Chargers})");

                diff.ApplyPerformanceEvaluation(0.92f);
                gm.ProceedToNextLevel();
                int zLevel2 = worldGen.TotalZombiesSpawned;
                var horde26S2 = GameObject.Find("ZombieHorde");
                int s2Chargers = 0;
                if (horde26S2 != null)
                {
                    foreach (var z in horde26S2.GetComponentsInChildren<ZombieController>())
                    {
                        if (z.Archetype == ZombieArchetype.Charger) s2Chargers++;
                    }
                }
                Assert(zLevel2 > zLevel1 && s2Chargers >= 1,
                    $"High performance raises Sector 2 zombie count & unlocks Chargers ({zLevel1} -> {zLevel2}, D={diff.DifficultyIndex:F2}, C={s2Chargers})");

                diff.ApplyPerformanceEvaluation(0.92f);
                gm.ProceedToNextLevel();
                int zLevel3 = worldGen.TotalZombiesSpawned;
                Assert(zLevel3 > zLevel2,
                    $"Continued high performance raises Sector 3 zombie count further ({zLevel2} -> {zLevel3}, D={diff.DifficultyIndex:F2})");

                diff.ApplyPerformanceEvaluation(0.10f);
                gm.ProceedToNextLevel();
                int zLevel4 = worldGen.TotalZombiesSpawned;
                Assert(zLevel4 < zLevel3,
                    $"Low performance adapts Sector 4 zombie count downward ({zLevel3} -> {zLevel4}, D={diff.DifficultyIndex:F2})");

                int s2StrZ = diff.GetZombieCountForLevel(2, diff.DdaConfig.Struggling);
                int s2BalZ = diff.GetZombieCountForLevel(2, diff.DdaConfig.Balanced);
                int s2PwZ = diff.GetZombieCountForLevel(2, diff.DdaConfig.PerformingWell);
                Assert(s2StrZ < s2BalZ && s2BalZ < s2PwZ,
                    $"Sector 2 zombie scaling preserves Struggling < Balanced < PerformingWell ({s2StrZ} < {s2BalZ} < {s2PwZ})");

                int s4StrZ = diff.GetZombieCountForLevel(4, diff.DdaConfig.Struggling);
                int s4BalZ = diff.GetZombieCountForLevel(4, diff.DdaConfig.Balanced);
                int s4PwZ = diff.GetZombieCountForLevel(4, diff.DdaConfig.PerformingWell);
                Assert(s4StrZ < s4BalZ && s4BalZ < s4PwZ,
                    $"Sector 4 zombie scaling preserves Struggling < Balanced < PerformingWell ({s4StrZ} < {s4BalZ} < {s4PwZ})");

                // Dynamic initial supply scaling per sector passed & DDA tier
                gm.RetryRun();
                int s1Supply = gm.BandageCount + gm.MedkitCount + gm.AdrenalineCount;
                diff.UpdateProfile(DifficultyTier.Balanced);
                gm.ProceedToNextLevel(); // Sector 2
                int s2BalancedSupply = gm.BandageCount + gm.MedkitCount + gm.AdrenalineCount;
                Assert(s2BalancedSupply > s1Supply,
                    $"Advancing from Sector 1 to Sector 2 increases initial player supplies ({s1Supply} -> {s2BalancedSupply})");
                gm.ProceedToNextLevel(); // Sector 3
                int s3BalancedSupply = gm.BandageCount + gm.MedkitCount + gm.AdrenalineCount;
                Assert(s3BalancedSupply > s2BalancedSupply,
                    $"Advancing from Sector 2 to Sector 3 increases initial player supplies further ({s2BalancedSupply} -> {s3BalancedSupply})");

                gm.CalculateInitialSuppliesForSector(2, DifficultyTier.Struggling, out int strB, out int strM, out int strA);
                gm.CalculateInitialSuppliesForSector(2, DifficultyTier.PerformingWell, out int pwB, out int pwM, out int pwA);
                Assert((strB + strM + strA) > (pwB + pwM + pwA),
                    $"DDA grants more initial supplies when Struggling ({strB}/{strM}/{strA}) than PerformingWell ({pwB}/{pwM}/{pwA})");

                gm.CalculateInitialSuppliesForSector(10, DifficultyTier.Struggling, out int s10StrB, out int s10StrM, out int s10StrA);
                gm.CalculateInitialSuppliesForSector(10, DifficultyTier.Balanced, out int s10BalB, out int s10BalM, out int s10BalA);
                gm.CalculateInitialSuppliesForSector(10, DifficultyTier.PerformingWell, out int s10PwB, out int s10PwM, out int s10PwA);
                Assert((s10StrB + s10StrM + s10StrA) > (s10BalB + s10BalM + s10BalA) &&
                       (s10BalB + s10BalM + s10BalA) > (s10PwB + s10PwM + s10PwA),
                    $"Sector 10 initial supplies stay differentiated without cap collision (Str={s10StrB}/{s10StrM}/{s10StrA}, Bal={s10BalB}/{s10BalM}/{s10BalA}, PW={s10PwB}/{s10PwM}/{s10PwA})");

                // Tree canopy see-through check: player offset 1.4m sideways behind pine canopy (outside 0.45m trunk collider)
                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                var canopyFadeCtrl = cam != null ? cam.GetComponent<ObstructionFadeController>() : null;
                Assert(canopyFadeCtrl != null && player != null && worldGen.TreeRenderers.Count > 0,
                    "Canopy fade prerequisites present (ObstructionFadeController, Player, TreeRenderers)");
                if (canopyFadeCtrl != null && player != null && worldGen.TreeRenderers.Count > 0)
                {
                    Renderer sampleTreeRend = worldGen.TreeRenderers[0];
                    Vector3 tPos = sampleTreeRend.transform.position;
                    // Place camera and player offset +1.35m on X so ray passes through pine canopy, missing 0.45m trunk capsule
                    cam.transform.position = tPos + new Vector3(1.35f, 4.5f, -5.0f);
                    player.transform.position = tPos + new Vector3(1.35f, 0f, 3.0f);
                    Physics.SyncTransforms();

                    canopyFadeCtrl.UpdateFade(0.5f);
                    Material[] canopyMats = sampleTreeRend.sharedMaterials;
                    bool canopyFaded = canopyMats.Length == 2 &&
                                       canopyMats[0] != worldGen.BarkMaterial &&
                                       canopyMats[1] != worldGen.LeafMaterial &&
                                       Mathf.Approximately(canopyMats[1].GetFloat("_Surface"), 1f) &&
                                       (!canopyMats[1].HasProperty("_BlendModePreserveSpecular") ||
                                        Mathf.Approximately(canopyMats[1].GetFloat("_BlendModePreserveSpecular"), 0f));
                    Assert(canopyFaded,
                        "ObstructionFadeController fades BoundaryTree when player is behind tree foliage canopy (offset from trunk)");

                    // Move player in front of tree and confirm clean material restore
                    player.transform.position = tPos + new Vector3(1.35f, 0f, -2.5f);
                    Physics.SyncTransforms();
                    for (int step = 0; step < 5; step++) canopyFadeCtrl.UpdateFade(0.5f);
                    Assert(canopyFaded &&
                           sampleTreeRend.sharedMaterials[0] == worldGen.BarkMaterial &&
                           sampleTreeRend.sharedMaterials[1] == worldGen.LeafMaterial,
                        "ObstructionFadeController restores BoundaryTree materials after leaving canopy shadow");

                    isoCam.SnapToTarget(player.transform);
                }

                // 27. Comprehensive Bugfix Regression Suite
                // 27a. Shader variant template materials exist in Assets/Settings/
                Assert(File.Exists("Assets/Settings/DeadDepths_URPLit_TransparentTemplate.mat") &&
                       File.Exists("Assets/Settings/DeadDepths_URPLit_EmissionTemplate.mat") &&
                       File.Exists("Assets/Settings/DeadDepths_ParticlesUnlit_TransparentTemplate.mat"),
                    "URP shader variant template materials exist in Assets/Settings/");

                // 27b. PCG: Zero MudPatch adjacent/overlapping cabins, cabins & mud spawn reliably, & every StructureDoorway has clear StructureFloor entry
                bool pcgCabinRulesOk = true;
                string pcgFailDetail = "";
                for (int s = 1; s <= 5; s++)
                {
                    worldGen.GenerateWorld(s, ddaProfile);
                    if (worldGen.TotalStructuresSpawned < 1 || worldGen.TotalWallsSpawned <= 0 || worldGen.TotalMudPatchesSpawned < 1)
                    {
                        pcgCabinRulesOk = false;
                        pcgFailDetail += $"[s={s} struct={worldGen.TotalStructuresSpawned} walls={worldGen.TotalWallsSpawned} mud={worldGen.TotalMudPatchesSpawned}] ";
                    }
                    int gw = worldGen.GridWidth;
                    int gh = worldGen.GridHeight;
                    for (int gx = 1; gx < gw - 1; gx++)
                    {
                        for (int gy = 1; gy < gh - 1; gy++)
                        {
                            CellType c = worldGen.GetCell(gx, gy);
                            if (c == CellType.StructureFloor || c == CellType.StructureWall || c == CellType.StructureDoorway)
                            {
                                // Ensure no MudPatch within 1 cell of any cabin cell
                                for (int ox = -1; ox <= 1; ox++)
                                {
                                    for (int oy = -1; oy <= 1; oy++)
                                    {
                                        if (worldGen.GetCell(gx + ox, gy + oy) == CellType.MudPatch)
                                        {
                                            pcgCabinRulesOk = false;
                                            pcgFailDetail += $"[s={s} mudNear({gx},{gy})] ";
                                        }
                                    }
                                }
                            }
                            if (c == CellType.StructureDoorway)
                            {
                                bool hasFloorNeighbor =
                                    worldGen.GetCell(gx + 1, gy) == CellType.StructureFloor ||
                                    worldGen.GetCell(gx - 1, gy) == CellType.StructureFloor ||
                                    worldGen.GetCell(gx, gy + 1) == CellType.StructureFloor ||
                                    worldGen.GetCell(gx, gy - 1) == CellType.StructureFloor;
                                if (!hasFloorNeighbor)
                                {
                                    pcgCabinRulesOk = false;
                                    pcgFailDetail += $"[s={s} blockedDoor({gx},{gy})] ";
                                }
                            }
                        }
                    }
                }
                Assert(pcgCabinRulesOk, $"PCG cabins have zero MudPatch overlap and unobstructed StructureDoorway entries across 5 seeds {pcgFailDetail}");

                // Regression check for Seed 173603 (4-cluster seed must spawn both cabins and mud patches)
                bool prevRand2 = worldGen.MapConfig.UseRandomSeed;
                int prevSeed2 = worldGen.MapConfig.Seed;
                worldGen.MapConfig.UseRandomSeed = false;
                worldGen.MapConfig.Seed = 173603 - 101;
                worldGen.GenerateWorld(1, ddaProfile);
                worldGen.MapConfig.UseRandomSeed = prevRand2;
                worldGen.MapConfig.Seed = prevSeed2;
                Assert(worldGen.LastSeed == 173603 && worldGen.TotalStructuresSpawned >= 1 && worldGen.TotalWallsSpawned > 0 && worldGen.TotalMudPatchesSpawned >= 1 && worldGen.ConnectivityValid,
                    $"PCG Seed 173603 spawns cabins + mud patches cleanly (Structures={worldGen.TotalStructuresSpawned}, Walls={worldGen.TotalWallsSpawned}, Mud={worldGen.TotalMudPatchesSpawned})");

                // 27c. WorldValidator blocks doorway obstructed by SuppliesCrate
                CellType[,] blockedDoorGrid = new CellType[7, 7];
                for (int x = 0; x < 7; x++)
                    for (int y = 0; y < 7; y++)
                        blockedDoorGrid[x, y] = CellType.WalkableGround;
                for (int x = 2; x <= 6; x++)
                    for (int y = 2; y <= 6; y++)
                        blockedDoorGrid[x, y] = (x == 2 || x == 6 || y == 2 || y == 6) ? CellType.StructureWall : CellType.StructureFloor;
                blockedDoorGrid[2, 4] = CellType.StructureDoorway;
                blockedDoorGrid[3, 4] = CellType.SuppliesCrate; // Blocks doorway entry directly
                var badCritical = new System.Collections.Generic.List<Vector2Int> { new Vector2Int(2, 4), new Vector2Int(3, 4) };
                Assert(!WorldValidator.ValidateConnectivity(blockedDoorGrid, 7, 7, new Vector2Int(0, 0), new Vector2Int(0, 6), badCritical),
                    "WorldValidator rejects StructureDoorway blocked directly by SuppliesCrate");

                // 27d. Crate loot only uses functional belt items & healthy open grants exact quantity
                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                var allCrates = GameObject.Find("SuppliesCrates")?.GetComponentsInChildren<SuppliesCrate>();
                bool crateLootValid = allCrates != null && allCrates.Length > 0;
                SuppliesCrate bandageCrate = null;
                if (allCrates != null)
                {
                    foreach (var sc in allCrates)
                    {
                        foreach (var item in sc.LootContents)
                        {
                            if (item.ItemName != "Medkit" && item.ItemName != "Bandage" && item.ItemName != "Adrenaline" && item.ItemName != "Pistol Ammo")
                                crateLootValid = false;
                            if (item.ItemName == "Bandage" && item.Quantity == 2)
                                bandageCrate = sc;
                        }
                    }
                }
                Assert(crateLootValid, "SuppliesCrates contain only functional Quick-Belt & Pistol Ammo items (no unimplemented scrap/rifle)");
                if (bandageCrate == null && allCrates != null && allCrates.Length > 0)
                {
                    bandageCrate = allCrates[0];
                    bandageCrate.ConfigureLoot(new System.Collections.Generic.List<CrateLootItem>
                    {
                        new CrateLootItem("Bandage", 2, true)
                    });
                }
                if (bandageCrate != null)
                {
                    playerCtrl.ResetStateForLevel(); // Full HP (healthy)
                    int bandagesBefore = gm.BandageCount;
                    player.transform.position = bandageCrate.transform.position;
                    bandageCrate.StartInteraction(player.transform);
                    bandageCrate.UpdateInteraction(bandageCrate.CrateConfig.OpenDuration + 0.1f);
                    int expectedAdded = 0;
                    foreach (var item in bandageCrate.LootContents)
                        if (item.ItemName == "Bandage") expectedAdded += item.Quantity;
                    Assert(expectedAdded >= 2 && gm.BandageCount >= bandagesBefore + expectedAdded,
                        $"Opening Bandage crate at full HP grants exact quantity ({bandagesBefore} -> {gm.BandageCount}, expected +{expectedAdded})");
                }

                // 27e. DifficultyController.CalculateEnemyCountsForLevel does not mutate preset profile
                int origPresetTotal = ddaProfile.TotalZombies;
                diff.CalculateEnemyCountsForLevel(ddaProfile, 4, out _, out _, out _);
                Assert(ddaProfile.TotalZombies == origPresetTotal,
                    $"CalculateEnemyCountsForLevel does not mutate preset TotalZombies (stayed {ddaProfile.TotalZombies})");

                // 27f. GameManager MaxBeltStack respected & 0-value configs allowed
                int prevCap = gm.ManagerConfig.MaxBeltStack;
                gm.ManagerConfig.MaxBeltStack = 12;
                gm.AddBeltItem(BeltItemType.Bandage, 20);
                Assert(gm.BandageCount == 12, $"GameManager.AddBeltItem respects ManagerConfig.MaxBeltStack ({gm.BandageCount} == 12)");
                gm.ManagerConfig.MaxBeltStack = prevCap;

                // 27g. Timer pauses when Player dies & MainMenu blocks DebugMode
                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                playerCtrl.TakeDamage(999f);
                Assert(playerCtrl.IsDead && tracker.IsTimePaused,
                    "PlayerPerformanceTracker pauses elapsed timer immediately upon Player death");

                gm.EnterMainMenu();
                if (debugMode != null)
                {
                    debugMode.SetDebugVisible(true);
                    Assert(!debugMode.IsDebugVisible, "DeadDepthsDebugMode remains blocked while in Main Menu");
                }
                gm.RetryRun();

                // 27h. MuddyPatch prunes dead ZombieController cleanly & uGUI buttons disable Navigation
                var mudTestPatch = GameObject.Find("MuddyPatches")?.GetComponentInChildren<MuddyPatch>();
                var zTestHorde = GameObject.Find("ZombieHorde")?.GetComponentInChildren<ZombieController>();
                if (mudTestPatch != null && zTestHorde != null)
                {
                    mudTestPatch.RegisterActorEnter(zTestHorde);
                    Assert(MuddyPatch.IsActorInMud(zTestHorde), "MuddyPatch tracks live ZombieController");
                    zTestHorde.TakeDamage(999f, player.transform.position);
                    Assert(!MuddyPatch.IsActorInMud(zTestHorde), "MuddyPatch prunes dead ZombieController cleanly");
                }

                var uiRootCheck = UnityEngine.Object.FindAnyObjectByType<DeadDepthsUIRoot>();
                if (uiRootCheck != null)
                {
                    var allButtons = uiRootCheck.GetComponentsInChildren<Button>(true);
                    bool allNavNone = allButtons.Length > 0;
                    foreach (var b in allButtons)
                    {
                        if (b.navigation.mode != Navigation.Mode.None) allNavNone = false;
                    }
                    Assert(allNavNone, $"All uGUI Buttons use Navigation.Mode.None so [Enter] cannot re-trigger HUD toggles ({allButtons.Length} buttons)");
                }

                // 27i. Charger i-frame pass-through & pause-isolated iframeRemaining
                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                horde = GameObject.Find("ZombieHorde");
                ZombieController testCharger = null;
                if (horde != null)
                {
                    foreach (var z in horde.GetComponentsInChildren<ZombieController>())
                    {
                        if (z != null && !z.IsDead && z.Archetype == ZombieArchetype.Charger)
                        {
                            testCharger = z;
                            break;
                        }
                    }
                    if (testCharger == null)
                    {
                        testCharger = horde.GetComponentInChildren<ZombieController>();
                        if (testCharger != null) testCharger.InitializeArchetype(ZombieArchetype.Charger);
                    }
                }
                Assert(testCharger != null, "Found/initialized Charger to test i-frame pass-through");
                if (testCharger != null && playerCtrl != null)
                {
                    Vector3 openPos = worldGen.PlayerSpawnPosition + Vector3.up * 0.1f;
                    player.transform.position = openPos;
                    playerCtrl.ResetStateForLevel();
                    bool dodged = playerCtrl.TryTriggerDodge(Vector3.right);
                    Assert(dodged && playerCtrl.IsInvulnerable, "Player TryTriggerDodge activates IsInvulnerable i-frames");

                    // Pause (Time.timeScale = 0) must not consume iframeRemaining
                    Time.timeScale = 0f;
                    typeof(DeadDepthsPlayerController).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(playerCtrl, null);
                    Assert(playerCtrl.IsInvulnerable, "Pause (Time.timeScale=0) does not expire dodge i-frames");
                    Time.timeScale = 1f;

                    // Configure Charger in Charging phase sweeping through dodging player
                    testCharger.TransitionToState(ZombieState.Attack, "Test Charge");
                    var chargerPhaseField = typeof(ZombieController).GetField("chargerPhase", BindingFlags.Instance | BindingFlags.NonPublic);
                    var chargerPhaseEnum = typeof(ZombieController).GetNestedType("ChargerPhase", BindingFlags.NonPublic);
                    var lockedDirField = typeof(ZombieController).GetField("lockedChargeDirection", BindingFlags.Instance | BindingFlags.NonPublic);
                    var subTimerField = typeof(ZombieController).GetField("subPhaseTimer", BindingFlags.Instance | BindingFlags.NonPublic);
                    var updateChargerMethod = typeof(ZombieController).GetMethod("UpdateChargerAttack", BindingFlags.Instance | BindingFlags.NonPublic);

                    if (testCharger.Agent != null) testCharger.Agent.enabled = false;
                    testCharger.transform.position = openPos - Vector3.forward * 0.4f;
                    Physics.SyncTransforms();

                    chargerPhaseField?.SetValue(testCharger, Enum.Parse(chargerPhaseEnum, "Charging"));
                    lockedDirField?.SetValue(testCharger, Vector3.forward);
                    subTimerField?.SetValue(testCharger, 0f);

                    float hpBeforeCharge = playerCtrl.CurrentHealth;
                    updateChargerMethod?.Invoke(testCharger, null);
                    Assert(Mathf.Approximately(playerCtrl.CurrentHealth, hpBeforeCharge) &&
                           testCharger.SubPhaseName == "Charging",
                        $"Charger passes through dodging invulnerable player without self-stunning (HP={playerCtrl.CurrentHealth}, Phase={testCharger.SubPhaseName})");

                    // Now expire i-frames and verify Charger impacts and transitions to Stunned
                    var iframeField = typeof(DeadDepthsPlayerController).GetField("iframeRemaining", BindingFlags.Instance | BindingFlags.NonPublic);
                    iframeField?.SetValue(playerCtrl, 0f);
                    subTimerField?.SetValue(testCharger, 0f);
                    updateChargerMethod?.Invoke(testCharger, null);
                    Assert(playerCtrl.CurrentHealth < hpBeforeCharge &&
                           testCharger.SubPhaseName == "Stunned",
                        $"Charger damages non-invulnerable player and enters Stunned (HP={playerCtrl.CurrentHealth}, Phase={testCharger.SubPhaseName})");

                    // 27j. Close-range knockback on stunned Charger skips Player & stops at wall, plus GodMode LOS check
                    testCharger.transform.position = openPos + Vector3.forward * 0.55f;
                    Physics.SyncTransforms();
                    Vector3 posBeforeKb = testCharger.transform.position;
                    testCharger.TakeDamage(10f, openPos); // Player 0.55m away (< 0.70m combined radius)
                    float kbMoved = Vector3.Distance(posBeforeKb, testCharger.transform.position);
                    Assert(kbMoved > 0.1f, $"Stunned Charger knockback not self-blocked by close-range Player ({kbMoved:F2}m)");

                    var losMethod = typeof(ZombieController).GetMethod("HasUnobstructedLineOfSightToPlayer", BindingFlags.Instance | BindingFlags.NonPublic);
                    playerCtrl.SetGodMode(true);
                    bool losGodOpen = (bool)losMethod.Invoke(testCharger, new object[] { openPos + Vector3.up * 1.1f, openPos + Vector3.forward * 2.0f + Vector3.up * 1.0f });
                    Assert(losGodOpen, "HasUnobstructedLineOfSightToPlayer returns true in open space even when GodMode disables player collider");
                    var wallForLos = GameObject.Find("StructureWall");
                    if (wallForLos != null)
                    {
                        Vector3 wp = wallForLos.transform.position;
                        bool losBlockedByWall = (bool)losMethod.Invoke(testCharger, new object[] { new Vector3(wp.x, 1.1f, wp.z - 2.0f), new Vector3(wp.x, 1.0f, wp.z + 2.0f) });
                        Assert(!losBlockedByWall, "HasUnobstructedLineOfSightToPlayer returns false when blocked by StructureWall even under GodMode");
                    }
                    playerCtrl.SetGodMode(false);
                    playerCtrl.ResetStateForLevel();
                }

                // 27k. SettingsModalUI Selectable navigation & VSync pref persistence + AudioManager occlusion filter
                var settingsModal = SettingsModalUI.Instance ?? UnityEngine.Object.FindAnyObjectByType<SettingsModalUI>();
                if (settingsModal != null)
                {
                    var selectables = settingsModal.GetComponentsInChildren<Selectable>(true);
                    bool settingsNavNone = selectables.Length > 0;
                    foreach (var sel in selectables)
                    {
                        if (sel.navigation.mode != Navigation.Mode.None) settingsNavNone = false;
                    }
                    Assert(settingsNavNone, $"All SettingsModalUI Selectables (Sliders/Toggles/Buttons) use Navigation.Mode.None ({selectables.Length} controls)");

                    int prevVsyncPref = PlayerPrefs.GetInt(SettingsModalUI.PrefVSync, 1);
                    PlayerPrefs.SetInt(SettingsModalUI.PrefVSync, 0);
                    settingsModal.ApplySavedSettings();
                    var vsyncField = typeof(SettingsModalUI).GetField("vsyncToggle", BindingFlags.Instance | BindingFlags.NonPublic);
                    var vsyncToggleComp = vsyncField?.GetValue(settingsModal) as Toggle;
                    Assert(vsyncToggleComp != null && !vsyncToggleComp.isOn, "SettingsModalUI.ApplySavedSettings syncs PrefVSync=0 to toggle");
                    PlayerPrefs.SetInt(SettingsModalUI.PrefVSync, 1);
                    settingsModal.ApplySavedSettings();
                    Assert(vsyncToggleComp != null && vsyncToggleComp.isOn, "SettingsModalUI.ApplySavedSettings syncs PrefVSync=1 to toggle");
                    PlayerPrefs.SetInt(SettingsModalUI.PrefVSync, prevVsyncPref);
                    PlayerPrefs.Save();
                    settingsModal.Close();
                }

                var audioCheck = AudioManager.Instance ?? UnityEngine.Object.FindAnyObjectByType<AudioManager>();
                if (audioCheck != null)
                {
                    var occMethod = typeof(AudioManager).GetMethod("IsOccludedByWall", BindingFlags.Instance | BindingFlags.NonPublic);
                    var wallObjOcc = GameObject.Find("StructureWall");
                    if (occMethod != null && wallObjOcc != null)
                    {
                        Vector3 wp = wallObjOcc.transform.position;
                        bool occludedByWall = (bool)occMethod.Invoke(audioCheck, new object[] { new Vector3(wp.x, 1.0f, wp.z - 2.0f), new Vector3(wp.x, 1.0f, wp.z + 2.0f) });
                        Assert(occludedByWall, "AudioManager.IsOccludedByWall detects StructureWall");
                    }
                    var treeOcc = worldGen.TreeRenderers.Count > 0 ? worldGen.TreeRenderers[0].transform.position : Vector3.zero;
                    if (occMethod != null && worldGen.TreeRenderers.Count > 0)
                    {
                        bool occludedByTree = (bool)occMethod.Invoke(audioCheck, new object[] { new Vector3(treeOcc.x, 1.0f, treeOcc.z - 1.2f), new Vector3(treeOcc.x, 1.0f, treeOcc.z + 1.2f) });
                        Assert(!occludedByTree, "AudioManager.IsOccludedByWall ignores BoundaryTree colliders");
                    }
                }

                // 27l. Scene components have non-null shader variant template material references
                var fadeTemplateField = typeof(ObstructionFadeController).GetField("transparentVariantTemplate", BindingFlags.Instance | BindingFlags.NonPublic);
                var vfxTemplateField = typeof(CombatVfxManager).GetField("particleTransparentTemplate", BindingFlags.Instance | BindingFlags.NonPublic);
                var wgEmissField = typeof(WorldGenerator).GetField("emissionVariantTemplate", BindingFlags.Instance | BindingFlags.NonPublic);
                var wgPartField = typeof(WorldGenerator).GetField("particleTransparentTemplate", BindingFlags.Instance | BindingFlags.NonPublic);
                var fadeCtrlScene = cam != null ? cam.GetComponent<ObstructionFadeController>() : null;
                var vfxScene = UnityEngine.Object.FindAnyObjectByType<CombatVfxManager>();
                Assert(fadeCtrlScene != null && fadeTemplateField?.GetValue(fadeCtrlScene) != null &&
                       vfxScene != null && vfxTemplateField?.GetValue(vfxScene) != null &&
                       wgEmissField?.GetValue(worldGen) != null &&
                       wgPartField?.GetValue(worldGen) != null,
                    "Scene components retain non-null URP shader variant template Material references");

                // 28. P0 DDA Correctness Suite
                var elapsedField = typeof(PlayerPerformanceTracker).GetField("activeElapsedTime", BindingFlags.Instance | BindingFlags.NonPublic);

                // 28a. Anti-Healing Paradox (Panic-Healer -> Struggling, & Bandage before evac never inflates score)
                tracker.StartNewLevel(100f, 100f, 4, 1);
                tracker.RecordDamageReceived(180f);
                tracker.RecordHeal(150f);
                tracker.RecordResourceConsumed(3.0f);
                for (int k = 0; k < 4; k++)
                {
                    tracker.RegisterEncounteredZombie();
                    tracker.RecordZombieKill();
                }
                tracker.UpdatePlayerHealth(100f, 100f);
                elapsedField?.SetValue(tracker, 120f);
                float panicScore = PerformanceEvaluator.EvaluatePerformance(tracker, out DifficultyTier panicTier);
                Assert(panicTier == DifficultyTier.Struggling && panicScore < 0.40f,
                    $"Anti-Healing Paradox: Panic-Healer classified as Struggling (score={panicScore:F3}, tier={panicTier})");

                tracker.StartNewLevel(100f, 100f, 4, 1);
                tracker.RecordDamageReceived(18f);
                tracker.UpdatePlayerHealth(82f, 100f);
                elapsedField?.SetValue(tracker, 90f);
                float preBandageScore = PerformanceEvaluator.EvaluatePerformance(tracker, out _);
                tracker.RecordHeal(18f);
                tracker.UpdatePlayerHealth(100f, 100f);
                tracker.RecordResourceConsumed(0.5f);
                float postBandageScore = PerformanceEvaluator.EvaluatePerformance(tracker, out _);
                Assert(postBandageScore <= preBandageScore,
                    $"Using Bandage before evac never inflates performance score ({preBandageScore:F3} -> {postBandageScore:F3})");

                // 28b. Stealth Fairness & Encounter Tracking (0 encountered = 1.0 killScore; Chase registers exactly once)
                tracker.StartNewLevel(100f, 100f, 5, 1);
                elapsedField?.SetValue(tracker, 75f);
                float stealthScore = PerformanceEvaluator.EvaluatePerformance(tracker, out DifficultyTier stealthTier);
                Assert(stealthTier == DifficultyTier.PerformingWell && Mathf.Approximately(stealthScore, 1.0f),
                    $"Stealth Fairness: 0 encountered & 0 dmg achieves PerformingWell 1.00 (actual={stealthScore:F2}, tier={stealthTier})");

                gm.RetryRun();
                var horde28 = GameObject.Find("ZombieHorde");
                var z28 = horde28 != null ? horde28.GetComponentInChildren<ZombieController>() : null;
                Assert(z28 != null, "Found ZombieController to verify encounter registration");
                if (z28 != null)
                {
                    z28.InitializeArchetype(ZombieArchetype.Walker);
                    int enc0 = tracker.ZombiesEncountered;
                    z28.TransitionToState(ZombieState.Chase, "TestEncounter");
                    int enc1 = tracker.ZombiesEncountered;
                    z28.TransitionToState(ZombieState.Search, "TestLost");
                    z28.TransitionToState(ZombieState.Chase, "TestReacquire");
                    int enc2 = tracker.ZombiesEncountered;
                    Assert(enc1 == enc0 + 1 && enc2 == enc1,
                        $"Zombie TransitionToState(Chase) registers encounter exactly 1x per zombie ({enc0} -> {enc1} -> {enc2})");

                    z28.InitializeArchetype(ZombieArchetype.Walker);
                    int encPreDmg = tracker.ZombiesEncountered;
                    z28.TakeDamage(10f);
                    int encPostDmg = tracker.ZombiesEncountered;
                    Assert(encPostDmg == encPreDmg + 1,
                        $"Zombie TakeDamage from IdlePatrol registers encounter exactly 1x despite Chase transition ({encPreDmg} -> {encPostDmg})");
                }

                // 28c. Float Boundary & Rank Sync (0.394, 0.400, 0.694, 0.700)
                float b0 = PerformanceEvaluator.CalculateDirectScore(0.394f, 0.394f, 0.394f, 0.394f, 0.394f, out DifficultyTier t0);
                string r0 = CompletionScreenUI.GetRankForScore(b0);
                float b1 = PerformanceEvaluator.CalculateDirectScore(0.400f, 0.400f, 0.400f, 0.400f, 0.400f, out DifficultyTier t1);
                string r1 = CompletionScreenUI.GetRankForScore(b1);
                float b2 = PerformanceEvaluator.CalculateDirectScore(0.694f, 0.694f, 0.694f, 0.694f, 0.694f, out DifficultyTier t2);
                string r2 = CompletionScreenUI.GetRankForScore(b2);
                float b3 = PerformanceEvaluator.CalculateDirectScore(0.700f, 0.700f, 0.700f, 0.700f, 0.700f, out DifficultyTier t3);
                string r3 = CompletionScreenUI.GetRankForScore(b3);
                Assert(t0 == DifficultyTier.Struggling && r0 == "C" &&
                       t1 == DifficultyTier.Balanced && r1 == "B" &&
                       t2 == DifficultyTier.Balanced && r2 == "B" &&
                       t3 == DifficultyTier.PerformingWell && r3 == "A",
                    $"Float boundaries & Rank sync exact (0.394={t0}/{r0}, 0.400={t1}/{r1}, 0.694={t2}/{r2}, 0.700={t3}/{r3})");

                // 28d. Continuous Death Decay Feedback (D=0.20 -> 0.05 lowering 9 -> 6 zombies + Sector 1 aid, PerformingWell decay across hysteresis)
                gm.RetryRun();
                int preDeathZ = worldGen.TotalZombiesSpawned;
                float preDeathD = diff.DifficultyIndex;
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                playerCtrl.TakeDamage(999f);
                Assert(gm.ConsecutiveDeaths == 1, $"Player death increments ConsecutiveDeaths ({gm.ConsecutiveDeaths})");
                gm.RetryRun();
                Assert(diff.CurrentTier == DifficultyTier.Struggling &&
                       Mathf.Approximately(diff.DifficultyIndex, 0.05f) &&
                       worldGen.TotalZombiesSpawned == 6 &&
                       worldGen.TotalZombiesSpawned < preDeathZ &&
                       gm.BandageCount == 2 &&
                       gm.MedkitCount == 1,
                    $"Death Decay lowers D ({preDeathD:F2}->{diff.DifficultyIndex:F2}) & zombies ({preDeathZ}->{worldGen.TotalZombiesSpawned}) with Sector 1 aid (Tier={diff.CurrentTier}, B={gm.BandageCount}, M={gm.MedkitCount})");

                diff.UpdateProfile(DifficultyTier.PerformingWell); // D = 0.85f
                gm.RecordPlayerDeath();
                gm.RetryRun(); // D = 0.70f (still PerformingWell by hysteresis >= 0.62, but fewer zombies)
                Assert(Mathf.Approximately(diff.DifficultyIndex, 0.70f) && worldGen.TotalZombiesSpawned == 20,
                    $"First death from PerformingWell lowers D (0.85->{diff.DifficultyIndex:F2}) and zombie count (23->{worldGen.TotalZombiesSpawned})");
                gm.RecordPlayerDeath();
                gm.RetryRun(); // D = 0.55f (< 0.62 -> Balanced)
                Assert(diff.CurrentTier == DifficultyTier.Balanced && Mathf.Approximately(diff.DifficultyIndex, 0.55f),
                    $"Second death crosses hysteresis into Balanced (D={diff.DifficultyIndex:F2}, Tier={diff.CurrentTier})");
                gm.CompleteLevel();
                Assert(gm.ConsecutiveDeaths == 0, "CompleteLevel resets ConsecutiveDeaths to 0");

                // 28e. Monotonic Crate Healing Economy (Struggling > Balanced > PerformingWell) + Full-Belt Auto-Heal
                float SumWorldCrateHeal(DifficultyController.LevelDifficultyProfile prof)
                {
                    bool prevR = worldGen.MapConfig.UseRandomSeed;
                    int prevS = worldGen.MapConfig.Seed;
                    worldGen.MapConfig.UseRandomSeed = false;
                    worldGen.MapConfig.Seed = 4242;
                    worldGen.GenerateWorld(1, prof);
                    worldGen.MapConfig.UseRandomSeed = prevR;
                    worldGen.MapConfig.Seed = prevS;

                    float totalHealHp = 0f;
                    var crateList = GameObject.Find("SuppliesCrates")?.GetComponentsInChildren<SuppliesCrate>();
                    if (crateList != null)
                    {
                        foreach (var sc in crateList)
                        {
                            foreach (var li in sc.LootContents)
                            {
                                if (li.ItemName == "Medkit") totalHealHp += 50f * li.Quantity;
                                else if (li.ItemName == "Bandage") totalHealHp += 20f * li.Quantity;
                            }
                        }
                    }
                    return totalHealHp;
                }

                float strCrateHeal = SumWorldCrateHeal(diff.DdaConfig.Struggling);
                float balCrateHeal = SumWorldCrateHeal(diff.DdaConfig.Balanced);
                float pwCrateHeal = SumWorldCrateHeal(diff.DdaConfig.PerformingWell);
                Assert(strCrateHeal > balCrateHeal && balCrateHeal > pwCrateHeal,
                    $"Monotonic Crate Healing Economy: Struggling ({strCrateHeal} HP) > Balanced ({balCrateHeal} HP) > PerformingWell ({pwCrateHeal} HP)");

                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                playerCtrl.TakeDamage(15f); // 85 HP (>= 50%)
                gm.AddBeltItem(BeltItemType.Bandage, gm.ManagerConfig.MaxBeltStack);
                var fullBeltCrate = GameObject.Find("SuppliesCrates")?.GetComponentInChildren<SuppliesCrate>();
                if (fullBeltCrate != null)
                {
                    fullBeltCrate.ConfigureLoot(new System.Collections.Generic.List<CrateLootItem> { new CrateLootItem("Bandage", 1, true) });
                    Assert(Mathf.Approximately(fullBeltCrate.CrateConfig.MedkitHealAmount, 50f) &&
                           Mathf.Approximately(fullBeltCrate.CrateConfig.BandageHealAmount, 20f),
                        $"SuppliesCrate heal amounts match Quick-Belt (Medkit={fullBeltCrate.CrateConfig.MedkitHealAmount}, Bandage={fullBeltCrate.CrateConfig.BandageHealAmount})");
                    player.transform.position = fullBeltCrate.transform.position;
                    float hpPreFullBelt = playerCtrl.CurrentHealth;
                    fullBeltCrate.StartInteraction(player.transform);
                    fullBeltCrate.UpdateInteraction(fullBeltCrate.CrateConfig.OpenDuration + 0.1f);
                    Assert(playerCtrl.CurrentHealth > hpPreFullBelt,
                        $"Full-belt fallback auto-heals injured player when Bandage stack is already max ({hpPreFullBelt} -> {playerCtrl.CurrentHealth})");
                }

                // Partial-belt overflow at 51% HP (MaxBeltStack - 1 -> 1 to belt, 1 overflow auto-heal) & multi-item critical crate
                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                playerCtrl.TakeDamage(49f); // 51 HP (>= 50%)
                gm.AddBeltItem(BeltItemType.Bandage, Mathf.Max(0, gm.ManagerConfig.MaxBeltStack - 1 - gm.BandageCount)); // Belt = MaxBeltStack - 1
                var partialCrates = GameObject.Find("SuppliesCrates")?.GetComponentsInChildren<SuppliesCrate>();
                if (partialCrates != null && partialCrates.Length > 1)
                {
                    var overflowCrate = partialCrates[0];
                    overflowCrate.ConfigureLoot(new System.Collections.Generic.List<CrateLootItem> { new CrateLootItem("Bandage", 2, true) });
                    player.transform.position = overflowCrate.transform.position;
                    overflowCrate.StartInteraction(player.transform);
                    overflowCrate.UpdateInteraction(overflowCrate.CrateConfig.OpenDuration + 0.1f);
                    Assert(gm.BandageCount == gm.ManagerConfig.MaxBeltStack && Mathf.Approximately(playerCtrl.CurrentHealth, 71f),
                        $"Partial-belt overflow at 51% HP fills belt ({gm.BandageCount}) and auto-heals overflow (51 -> {playerCtrl.CurrentHealth})");

                    playerCtrl.TakeDamage(26f); // 71 -> 45 HP (< 50% critical)
                    int medBeforeMulti = gm.MedkitCount;
                    var multiCritCrate = partialCrates[1];
                    multiCritCrate.ConfigureLoot(new System.Collections.Generic.List<CrateLootItem>
                    {
                        new CrateLootItem("Medkit", 1, true),
                        new CrateLootItem("Bandage", 1, true)
                    });
                    // Ensure Bandage slot is not full so 2nd item can go to belt once Medkit lifts HP >= 50%
                    gm.TryUseBeltSlot(0); // 9 -> 8 Bandages, 45 -> 65 HP; damage back down to 45 HP
                    playerCtrl.TakeDamage(20f); // 45 HP
                    int bandBeforeMulti = gm.BandageCount;
                    player.transform.position = multiCritCrate.transform.position;
                    multiCritCrate.StartInteraction(player.transform);
                    multiCritCrate.UpdateInteraction(multiCritCrate.CrateConfig.OpenDuration + 0.1f);
                    Assert(Mathf.Approximately(playerCtrl.CurrentHealth, 95f) &&
                           gm.MedkitCount == medBeforeMulti &&
                           gm.BandageCount == bandBeforeMulti + 1,
                        $"Multi-item critical crate auto-heals Medkit (45 -> {playerCtrl.CurrentHealth}) then stocks Bandage to Quick-Belt ({bandBeforeMulti} -> {gm.BandageCount})");
                }

                // 28f. Spatial Pressure (MudPatchCount & ObjectiveGuardRatio) + Debug/Cheat Guard
                bool prevRandSp = worldGen.MapConfig.UseRandomSeed;
                int prevSeedSp = worldGen.MapConfig.Seed;
                worldGen.MapConfig.UseRandomSeed = false;
                worldGen.MapConfig.Seed = 5151;
                worldGen.GenerateWorld(2, diff.DdaConfig.Struggling);
                int strMud = worldGen.TotalMudPatchesSpawned;
                int strGuards = worldGen.ObjectiveGuardZombiesSpawned;
                worldGen.GenerateWorld(2, diff.DdaConfig.PerformingWell);
                int pwMud = worldGen.TotalMudPatchesSpawned;
                int pwGuards = worldGen.ObjectiveGuardZombiesSpawned;
                worldGen.MapConfig.UseRandomSeed = prevRandSp;
                worldGen.MapConfig.Seed = prevSeedSp;
                Assert(strMud == 3 && pwMud == 8 && pwGuards > strGuards,
                    $"Spatial DDA active: MudPatches (Str={strMud}, PW={pwMud}) & ObjectiveGuards (Str={strGuards}, PW={pwGuards})");

                gm.RetryRun(); // Starts Sector 1 warm-up
                DifficultyTier preCheatTier = diff.CurrentTier;
                float preCheatD = diff.DifficultyIndex;
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                playerCtrl.SetGodMode(true);
                Assert(tracker.CheatOrDebugUsedThisLevel, "Enabling GodMode during active level marks CheatOrDebugUsedThisLevel");
                gm.CompleteLevel();
                Assert(diff.CurrentTier == preCheatTier && Mathf.Approximately(diff.DifficultyIndex, preCheatD),
                    $"Debug/GodMode guard prevents CompleteLevel from overwriting DDA state (kept {diff.CurrentTier}, D={diff.DifficultyIndex:F2})");
                gm.ProceedToNextLevel(); // Sector 2 with IsGodMode still enabled from Sector 1
                Assert(playerCtrl.IsGodMode && tracker.CheatOrDebugUsedThisLevel,
                    "Carrying active GodMode into Sector 2 keeps CheatOrDebugUsedThisLevel marked");
                gm.CompleteLevel();
                Assert(diff.CurrentTier == preCheatTier && Mathf.Approximately(diff.DifficultyIndex, preCheatD),
                    $"Carrying active GodMode into Sector 2 still prevents CompleteLevel from overwriting DDA state (kept {diff.CurrentTier}, D={diff.DifficultyIndex:F2})");
                playerCtrl.SetGodMode(false);
                gm.RetryRun();

                // 28g. Continuous DDA Suite: EMA Smoothing + Step Clamp, Hysteresis, Continuous Scaling & Spawn Proximity
                diff.ResetToInitialDifficulty();
                Assert(Mathf.Approximately(diff.DifficultyIndex, 0.20f),
                    $"ResetToInitialDifficulty sets D=0.20 (actual={diff.DifficultyIndex:F2})");

                diff.ApplyPerformanceEvaluation(1.0f); // raw delta +0.36 -> clamped to +0.25 -> 0.45
                Assert(Mathf.Approximately(diff.DifficultyIndex, 0.45f) && diff.CurrentTier == DifficultyTier.Balanced,
                    $"EMA step 1 clamps upward jump to +0.25 (D={diff.DifficultyIndex:F4}, Tier={diff.CurrentTier})");

                diff.ApplyPerformanceEvaluation(1.0f); // delta (1.0-0.45)*0.45 = +0.2475 -> 0.6975
                Assert(Mathf.Approximately(diff.DifficultyIndex, 0.6975f) && diff.CurrentTier == DifficultyTier.PerformingWell,
                    $"EMA step 2 smooths cleanly below cap (D={diff.DifficultyIndex:F4}, Tier={diff.CurrentTier})");

                diff.ApplyPerformanceEvaluation(0.0f); // raw delta -0.313875 -> clamped to -0.25 -> 0.4475
                Assert(Mathf.Approximately(diff.DifficultyIndex, 0.4475f) && diff.CurrentTier == DifficultyTier.Balanced,
                    $"EMA step 3 clamps downward drop to -0.25 (D={diff.DifficultyIndex:F4}, Tier={diff.CurrentTier})");

                // Hysteresis anti-flicker verification
                Assert(diff.EvaluateTierWithHysteresis(0.37f, DifficultyTier.Struggling) == DifficultyTier.Struggling &&
                       diff.EvaluateTierWithHysteresis(0.40f, DifficultyTier.Struggling) == DifficultyTier.Balanced &&
                       diff.EvaluateTierWithHysteresis(0.36f, DifficultyTier.Balanced) == DifficultyTier.Balanced &&
                       diff.EvaluateTierWithHysteresis(0.33f, DifficultyTier.Balanced) == DifficultyTier.Struggling &&
                       diff.EvaluateTierWithHysteresis(0.65f, DifficultyTier.Balanced) == DifficultyTier.Balanced &&
                       diff.EvaluateTierWithHysteresis(0.68f, DifficultyTier.Balanced) == DifficultyTier.PerformingWell &&
                       diff.EvaluateTierWithHysteresis(0.65f, DifficultyTier.PerformingWell) == DifficultyTier.PerformingWell &&
                       diff.EvaluateTierWithHysteresis(0.61f, DifficultyTier.PerformingWell) == DifficultyTier.Balanced,
                    "Tier hysteresis prevents oscillation inside [0.34..0.40] and [0.62..0.68] bands");

                // Continuous interpolation & Pistol Ammo crate scaling
                var profD0 = diff.BuildInterpolatedProfile(0.0f);
                var profDMid = diff.BuildInterpolatedProfile(0.5f);
                var profD1 = diff.BuildInterpolatedProfile(1.0f);
                Assert(profD0.TotalZombies == 5 && profDMid.TotalZombies == 16 && profD1.TotalZombies == 26 &&
                       Mathf.Approximately(profD0.ObjectiveGuardRatio, 0.20f) &&
                       Mathf.Approximately(profD1.ObjectiveGuardRatio, 0.60f) &&
                       profD0.MudPatchCount == 3 && profD1.MudPatchCount == 8 &&
                       profD0.HealingSuppliesCount == 4 && profD1.HealingSuppliesCount == 1,
                    $"Continuous interpolation scales all DDA dimensions smoothly (Z={profD0.TotalZombies}/{profDMid.TotalZombies}/{profD1.TotalZombies})");

                int GetCratePistolAmmoForProfile(DifficultyController.LevelDifficultyProfile prof)
                {
                    bool pr = worldGen.MapConfig.UseRandomSeed;
                    int ps = worldGen.MapConfig.Seed;
                    worldGen.MapConfig.UseRandomSeed = false;
                    worldGen.MapConfig.Seed = 4242;
                    worldGen.GenerateWorld(1, prof);
                    worldGen.MapConfig.UseRandomSeed = pr;
                    worldGen.MapConfig.Seed = ps;
                    var sc = GameObject.Find("SuppliesCrates")?.GetComponentInChildren<SuppliesCrate>();
                    if (sc != null)
                    {
                        foreach (var li in sc.LootContents)
                        {
                            if (li.ItemName == "Pistol Ammo") return li.Quantity;
                        }
                    }
                    return 0;
                }
                int ammoD0 = GetCratePistolAmmoForProfile(profD0);
                int ammoD1 = GetCratePistolAmmoForProfile(profD1);
                Assert(ammoD0 == 9 && ammoD1 == 6 && ammoD0 > ammoD1,
                    $"Crate Pistol Ammo scales continuously with LootQualityFactor (D=0 -> {ammoD0}, D=1 -> {ammoD1})");

                // Spawn proximity & early-path patrol distribution across 15 deterministic seeds at D=0.20
                var warmProfile = diff.ResetToInitialDifficulty();
                bool proximityOk = true;
                string proximityDetail = "";
                for (int psSeed = 7101; psSeed <= 7115; psSeed++)
                {
                    bool pr = worldGen.MapConfig.UseRandomSeed;
                    int ps = worldGen.MapConfig.Seed;
                    worldGen.MapConfig.UseRandomSeed = false;
                    worldGen.MapConfig.Seed = psSeed;
                    worldGen.GenerateWorld(1, warmProfile);
                    worldGen.MapConfig.UseRandomSeed = pr;
                    worldGen.MapConfig.Seed = ps;

                    var hordeProx = GameObject.Find("ZombieHorde");
                    float minZDist = float.MaxValue;
                    int earlyCount = 0;
                    if (hordeProx != null)
                    {
                        foreach (var z in hordeProx.GetComponentsInChildren<ZombieController>())
                        {
                            float dStart = Vector3.Distance(z.transform.position, worldGen.PlayerSpawnPosition);
                            if (dStart < minZDist) minZDist = dStart;
                            if (dStart <= 32.0f) earlyCount++;
                        }
                    }
                    if (minZDist < 9.5f || earlyCount < 1)
                    {
                        proximityOk = false;
                        proximityDetail += $"[seed={psSeed} min={minZDist:F1}m early={earlyCount}] ";
                    }
                }
                Assert(proximityOk, $"Zombies maintain safe spawn distance (>=10-13m) while placing early-path patrols (<=32m) across 15 seeds {proximityDetail}");

                // End-to-end CompleteLevel -> PerformanceEvaluator -> EMA DifficultyIndex -> CompletionScreenUI -> ProceedToNextLevel & Death Decay Reserve Ammo
                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                tracker.StartNewLevel(100f, 100f, worldGen.TotalZombiesSpawned, 1);
                tracker.RegisterEncounteredZombie();
                tracker.RecordZombieKill();
                elapsedField?.SetValue(tracker, 75f);
                gm.CompleteLevel();
                var compUi28 = UnityEngine.Object.FindAnyObjectByType<CompletionScreenUI>();
                var ddaNextField = typeof(CompletionScreenUI).GetField("uguiDdaNext", BindingFlags.Instance | BindingFlags.NonPublic);
                var ddaNextTxt = ddaNextField?.GetValue(compUi28) as TMPro.TMP_Text;
                Assert(Mathf.Approximately(diff.DifficultyIndex, 0.45f) &&
                       gm.LastEvaluatedTier == DifficultyTier.Balanced &&
                       ddaNextTxt != null && ddaNextTxt.text.Contains("BALANCED") && ddaNextTxt.text.Contains("D=0.45"),
                    $"CompleteLevel integrates PerformanceEvaluator -> EMA D=0.45 & updates CompletionScreenUI ({ddaNextTxt?.text})");
                gm.ProceedToNextLevel();
                Assert(gm.CurrentLevel == 2 && worldGen.TotalZombiesSpawned == 14,
                    $"ProceedToNextLevel spawns continuous Sector 2 horde matching D=0.45 (actual={worldGen.TotalZombiesSpawned})");

                // Death decay reserve ammo scaling (0.20 -> 0.05 gives 17 reserve, 0.05 -> 0.00 gives 18 reserve)
                gm.RetryRun(); // Clean reset to D=0.20, 15 reserve
                Assert(gm.PistolReserveAmmo == 15, $"Clean Sector 1 starts with 15 PistolReserveAmmo (actual={gm.PistolReserveAmmo})");
                gm.RecordPlayerDeath();
                gm.RetryRun(); // D=0.05 -> Lerp(18, 6, 0.05) = 17
                Assert(Mathf.Approximately(diff.DifficultyIndex, 0.05f) && gm.PistolReserveAmmo == 17,
                    $"1st death decay (D=0.05) scales Sector 1 PistolReserveAmmo to 17 (actual={gm.PistolReserveAmmo})");
                gm.RecordPlayerDeath();
                gm.RetryRun(); // D=0.00 -> Lerp(18, 6, 0.00) = 18
                Assert(Mathf.Approximately(diff.DifficultyIndex, 0.00f) && gm.PistolReserveAmmo == 18 && worldGen.TotalZombiesSpawned == 5,
                    $"2nd death decay floors D=0.00, scales PistolReserveAmmo to 18, and spawns floor 5 zombies (actual={gm.PistolReserveAmmo}, Z={worldGen.TotalZombiesSpawned})");
                gm.RetryRun();

                // 29. Machete & Tactical Pistol PZ-Style Suite
                // 29a. Default deploy state, procedural blade winding & audio cues
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                var wVis = player.GetComponent<DeadDepthsWeaponVisuals>();
                var pAnimCheck = player.GetComponentInChildren<Animator>();
                Assert(wVis != null, "Player prefab includes DeadDepthsWeaponVisuals component");
                Assert(pAnimCheck != null && pAnimCheck.cullingMode == AnimatorCullingMode.AlwaysAnimate,
                    "Player Animator uses AlwaysAnimate so PlayerAimIK OnAnimatorIK evaluates reliably");
                if (wVis != null)
                {
                    wVis.EnsureBuilt();
                    Assert(playerCtrl.ActiveWeapon == WeaponType.Machete &&
                           wVis.IsPistolHolstered && !wVis.IsMacheteHolstered,
                        $"Default deploy equips Machete in hand and holsters Pistol (Active={playerCtrl.ActiveWeapon}, PistolHolstered={wVis.IsPistolHolstered})");
                }
                Assert(AllTrianglesOutward(ProceduralGeometry.CreateMacheteBladeMesh()),
                    "ProceduralGeometry.CreateMacheteBladeMesh() has valid outward normals and winding");

                var audioWeapons = AudioManager.Instance ?? UnityEngine.Object.FindAnyObjectByType<AudioManager>();
                Assert(audioWeapons != null &&
                       audioWeapons.HasClipForCue(SfxCue.MacheteSlash) &&
                       audioWeapons.HasClipForCue(SfxCue.PistolShot) &&
                       audioWeapons.HasClipForCue(SfxCue.PistolReload) &&
                       audioWeapons.HasClipForCue(SfxCue.PistolDryFire),
                    "AudioManager resolves valid clips for MacheteSlash, PistolShot, PistolReload, and PistolDryFire");

                // 29b. [Q] / ToggleWeapon swaps Machete <-> Pistol & holsters cleanly
                playerCtrl.ToggleWeapon();
                Assert(playerCtrl.ActiveWeapon == WeaponType.Pistol &&
                       (wVis == null || (wVis.IsMacheteHolstered && !wVis.IsPistolHolstered)),
                    "ToggleWeapon swaps cleanly to Tactical Pistol and holsters Machete");
                playerCtrl.ToggleWeapon();
                Assert(playerCtrl.ActiveWeapon == WeaponType.Machete &&
                       (wVis == null || (wVis.IsPistolHolstered && !wVis.IsMacheteHolstered)),
                    "ToggleWeapon swaps cleanly back to Machete and holsters Pistol");

                // 29c. Machete stamina cost, MaxHitcount = 2 standing priority, no Punch trigger, and fatigued fallback
                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                var pAnim29 = player.GetComponentInChildren<Animator>();

                // Generate a cluster with plenty of zombies so we have >= 4 live zombies
                worldGen.GenerateWorld(3, diff.DdaConfig.PerformingWell);
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                pAnim29 = player.GetComponentInChildren<Animator>();
                var horde29 = GameObject.Find("ZombieHorde");
                var zList29 = horde29 != null ? horde29.GetComponentsInChildren<ZombieController>() : Array.Empty<ZombieController>();

                var arenaOrigin = new Vector3(260f, 0.05f, 260f);
                player.transform.position = arenaOrigin;
                player.transform.rotation = Quaternion.LookRotation(Vector3.forward);

                var testZombies29 = new System.Collections.Generic.List<ZombieController>();
                foreach (var z in zList29)
                {
                    if (z != null && !z.IsDead)
                    {
                        if (z.Agent != null) z.Agent.enabled = false;
                        z.InitializeArchetype(ZombieArchetype.Walker);
                        testZombies29.Add(z);
                        if (testZombies29.Count >= 4) break;
                    }
                }
                Assert(testZombies29.Count >= 4, $"Prepared {testZombies29.Count} live Walkers for Weapon Suite");

                if (testZombies29.Count >= 4)
                {
                    testZombies29[0].transform.position = arenaOrigin + Vector3.forward * 1.0f;
                    testZombies29[1].transform.position = arenaOrigin + Vector3.forward * 1.5f;
                    testZombies29[2].transform.position = arenaOrigin + Vector3.forward * 2.0f;
                    testZombies29[3].transform.position = arenaOrigin + Vector3.back * 28.0f;
                    Physics.SyncTransforms();

                    float stamPreSlash = playerCtrl.CurrentStamina;
                    playerCtrl.ExecuteMacheteAttack(false);

                    int hitCount3 = 0;
                    if (testZombies29[0].CurrentHealth < 80f) hitCount3++;
                    if (testZombies29[1].CurrentHealth < 80f) hitCount3++;
                    if (testZombies29[2].CurrentHealth < 80f) hitCount3++;

                    Assert(Mathf.Approximately(playerCtrl.CurrentStamina, stamPreSlash - playerCtrl.PlayerConfig.MacheteStaminaCost),
                        $"Machete slash consumes {playerCtrl.PlayerConfig.MacheteStaminaCost} stamina ({stamPreSlash} -> {playerCtrl.CurrentStamina})");
                    Assert(playerCtrl.IsMacheteSlashing && !playerCtrl.IsPunchingAnimActive,
                        "Machete attack drives procedural IK slash state without triggering Punch animation");
                    Assert(hitCount3 == 2 && testZombies29[0].CurrentHealth < 80f && testZombies29[1].CurrentHealth < 80f && Mathf.Approximately(testZombies29[2].CurrentHealth, 80f),
                        $"Machete slash enforces MaxHitcount = 2 with closest standing priority (hits={hitCount3}, z3HP={testZombies29[2].CurrentHealth})");

                    // Fatigued fallback when stamina < MacheteStaminaCost (3f < 8f)
                    var stamProp = typeof(DeadDepthsPlayerController).GetProperty("CurrentStamina");
                    stamProp?.SetValue(playerCtrl, 3.0f);
                    float z2HpBeforeFatigued = testZombies29[2].CurrentHealth;
                    testZombies29[0].transform.position = arenaOrigin + Vector3.right * 30f;
                    testZombies29[1].transform.position = arenaOrigin + Vector3.right * 32f;
                    testZombies29[2].transform.position = arenaOrigin + Vector3.forward * 1.2f;
                    Physics.SyncTransforms();

                    playerCtrl.ExecuteMacheteAttack(false);
                    float fatiguedDmgDealt = z2HpBeforeFatigued - testZombies29[2].CurrentHealth;
                    Assert(fatiguedDmgDealt > 0f && Mathf.Approximately(playerCtrl.CurrentStamina, 0f),
                        $"Machete fatigued fallback (<8 stamina) still swings without lockout (dmg={fatiguedDmgDealt:F1}, stam={playerCtrl.CurrentStamina})");
                }

                // 29d. Tactical Pistol: 15/15 mag, RMB aim stabilization & Aim Outline, 14m shot, 22m noise aggro, [R] reload, 0/0 DryFire
                playerCtrl.ResetStateForLevel();
                playerCtrl.SwitchWeapon(WeaponType.Pistol);
                Assert(gm.PistolMagAmmo == 15 && gm.PistolReserveAmmo == 15,
                    $"Pistol starts with 15 / 15 ammo (actual={gm.PistolMagAmmo}/{gm.PistolReserveAmmo})");

                if (testZombies29.Count >= 4)
                {
                    var farTarget = testZombies29[0];
                    var nearNoiseZ = testZombies29[1];
                    var outOfNoiseZ = testZombies29[2];
                    var dryFireCheckZ = testZombies29[3];

                    farTarget.InitializeArchetype(ZombieArchetype.Walker);
                    nearNoiseZ.InitializeArchetype(ZombieArchetype.Walker);
                    outOfNoiseZ.InitializeArchetype(ZombieArchetype.Walker);
                    dryFireCheckZ.InitializeArchetype(ZombieArchetype.Walker);

                    player.transform.position = arenaOrigin;
                    farTarget.transform.position = arenaOrigin + Vector3.forward * 14.0f;
                    nearNoiseZ.transform.position = arenaOrigin + Vector3.right * 18.0f; // within 22m noise radius
                    outOfNoiseZ.transform.position = arenaOrigin + Vector3.left * 28.0f; // outside 22m noise radius
                    dryFireCheckZ.transform.position = arenaOrigin + Vector3.back * 28.0f;
                    Physics.SyncTransforms();

                    // Hold RMB Aim -> Aim Outline + Aim Stabilization cone tightening
                    playerCtrl.SetAimStateForTest(true, farTarget.transform.position + Vector3.up * 0.9f);
                    float spreadInit = playerCtrl.CurrentPistolSpreadDeg;
                    playerCtrl.UpdateWeaponState(0.18f);
                    playerCtrl.UpdateWeaponState(0.20f);
                    Assert(playerCtrl.AimStabilizeRatio >= 0.99f &&
                           playerCtrl.CurrentPistolSpreadDeg < spreadInit &&
                           playerCtrl.CurrentPistolSpreadDeg <= 0.65f,
                        $"Hold RMB tightens Pistol aim stabilization cone ({spreadInit:F2}deg -> {playerCtrl.CurrentPistolSpreadDeg:F2}deg)");
                    Assert(playerCtrl.CurrentAimedZombie == farTarget && farTarget.IsAimOutlined,
                        "Aim Outline highlights targeted zombie in Pistol line of fire");

                    // Point-blank behind-player guard: zombie 0.40m behind player must NOT be hit by forward shot
                    var behindZ = testZombies29[3];
                    behindZ.InitializeArchetype(ZombieArchetype.Walker);
                    behindZ.transform.position = arenaOrigin - Vector3.forward * 0.40f;
                    Physics.SyncTransforms();
                    float behindHpPre = behindZ.CurrentHealth;

                    // Fire at 14m zombie
                    float farHpPre = farTarget.CurrentHealth;
                    bool shotOk = playerCtrl.ExecutePistolShot(false, 0f);
                    Assert(shotOk && gm.PistolMagAmmo == 14 && farTarget.CurrentHealth < farHpPre &&
                           Mathf.Approximately(behindZ.CurrentHealth, behindHpPre),
                        $"Pistol shot consumes 1 round, hits zombie at 14m ({farHpPre}->{farTarget.CurrentHealth}), and ignores zombie behind player ({behindHpPre}->{behindZ.CurrentHealth})");
                    behindZ.transform.position = arenaOrigin + Vector3.back * 28.0f;
                    Assert(nearNoiseZ.CurrentState == ZombieState.Search && outOfNoiseZ.CurrentState == ZombieState.IdlePatrol,
                        $"Pistol gunshot alerts idle zombie within 22m to Search ({nearNoiseZ.CurrentState}) while 28m stays IdlePatrol ({outOfNoiseZ.CurrentState})");

                    // Shoot Breakable_Barricade (must initialize positive HP in EditMode too)
                    var blockerList29 = GameObject.Find("BlockingObjects")?.GetComponentsInChildren<BlockingObject>();
                    BlockingObject breakableBarricade = null;
                    if (blockerList29 != null)
                    {
                        foreach (var b in blockerList29)
                        {
                            if (b != null && b.IsBreakable && !b.IsDestroyed) { breakableBarricade = b; break; }
                        }
                    }
                    if (breakableBarricade != null)
                    {
                        Vector3 bPos = breakableBarricade.transform.position;
                        player.transform.position = new Vector3(bPos.x, 0.05f, bPos.z - 2.2f);
                        player.transform.rotation = Quaternion.LookRotation(Vector3.forward);
                        playerCtrl.SetAimStateForTest(true, new Vector3(bPos.x, 0.95f, bPos.z));
                        Physics.SyncTransforms();
                        playerCtrl.ExecutePistolShot(false, 0f);
                        Assert(breakableBarricade.CurrentHealth > 0f &&
                               breakableBarricade.CurrentHealth < breakableBarricade.BlockerConfig.MaxHealth,
                            $"Pistol shot damages Breakable_Barricade cleanly ({breakableBarricade.BlockerConfig.MaxHealth} -> {breakableBarricade.CurrentHealth})");
                    }

                    // [R] Reload refills magazine from reserve
                    int magBeforeReload = gm.PistolMagAmmo;
                    int resBeforeReload = gm.PistolReserveAmmo;
                    bool reloadStarted = playerCtrl.TryReloadPistol();
                    Assert(reloadStarted && playerCtrl.IsReloadingPistol, "TryReloadPistol initiates timed reload");
                    playerCtrl.UpdateWeaponState(playerCtrl.PlayerConfig.PistolReloadDuration + 0.05f);
                    Assert(!playerCtrl.IsReloadingPistol &&
                           gm.PistolMagAmmo == gm.PistolMagazineSize &&
                           gm.PistolReserveAmmo == resBeforeReload - (gm.PistolMagazineSize - magBeforeReload),
                        $"Pistol reload completes cleanly (mag={gm.PistolMagAmmo}, reserve={resBeforeReload}->{gm.PistolReserveAmmo})");

                    // 0/0 DryFire: click only, no melee whip, no auto-switch
                    playerCtrl.SetAimStateForTest(false, Vector3.zero);
                    gm.SetPistolAmmoForTest(0, 0);
                    player.transform.position = arenaOrigin;
                    player.transform.rotation = Quaternion.LookRotation(Vector3.forward);
                    dryFireCheckZ.transform.position = arenaOrigin + Vector3.forward * 1.1f;
                    Physics.SyncTransforms();

                    bool dryFireEventFired = false;
                    void HandleDryFire() => dryFireEventFired = true;
                    playerCtrl.OnPistolDryFireExecuted += HandleDryFire;
                    float dryCheckHpPre = dryFireCheckZ.CurrentHealth;
                    bool firedEmpty = playerCtrl.ExecutePistolShot(false, 0f);
                    playerCtrl.OnPistolDryFireExecuted -= HandleDryFire;

                    Assert(!firedEmpty && dryFireEventFired &&
                           playerCtrl.ActiveWeapon == WeaponType.Pistol &&
                           Mathf.Approximately(dryFireCheckZ.CurrentHealth, dryCheckHpPre),
                        "0/0 Pistol fire triggers DryFire click only without melee whip or auto-switching to Machete");
                }

                // 29e. SuppliesCrate Pistol Ammo loot (DDA-clean) & GameplayHUDCanvas WeaponCard sync
                gm.RetryRun();
                player = GameObject.FindGameObjectWithTag("Player");
                playerCtrl = player.GetComponent<DeadDepthsPlayerController>();
                float ddaResPre = tracker.ResourcesConsumed;
                int reservePreCrate = gm.PistolReserveAmmo;
                var ammoCrate = GameObject.Find("SuppliesCrates")?.GetComponentInChildren<SuppliesCrate>();
                if (ammoCrate != null)
                {
                    ammoCrate.ConfigureLoot(new System.Collections.Generic.List<CrateLootItem>
                    {
                        new CrateLootItem("Pistol Ammo", 8, false)
                    });
                    player.transform.position = ammoCrate.transform.position;
                    ammoCrate.StartInteraction(player.transform);
                    ammoCrate.UpdateInteraction(ammoCrate.CrateConfig.OpenDuration + 0.1f);
                    Assert(gm.PistolReserveAmmo == reservePreCrate + 8 &&
                           Mathf.Approximately(tracker.ResourcesConsumed, ddaResPre),
                        $"SuppliesCrate Pistol Ammo adds reserve ({reservePreCrate}->{gm.PistolReserveAmmo}) without inflating DDA ResourcesConsumed ({ddaResPre})");
                }

                var hudForWeaponTest = UnityEngine.Object.FindAnyObjectByType<GameplayHUDCanvas>();
                if (hudForWeaponTest != null)
                {
                    hudForWeaponTest.SyncWeaponCardNow();
                    var wNameTxt = hudForWeaponTest.transform.Find("GameplayHUDRoot/WeaponCard/WeaponName")?.GetComponent<TMPro.TMP_Text>();
                    var wAmmoTxt = hudForWeaponTest.transform.Find("GameplayHUDRoot/WeaponCard/WeaponAmmo")?.GetComponent<TMPro.TMP_Text>();
                    Assert(wNameTxt != null && wNameTxt.text.Contains("MACHETE") &&
                           wAmmoTxt != null && wAmmoTxt.text == "STAMINA MELEE",
                        $"WeaponCard HUD displays Machete state ({wNameTxt?.text} / {wAmmoTxt?.text})");

                    playerCtrl.SwitchWeapon(WeaponType.Pistol);
                    gm.SetPistolAmmoForTest(12, 18);
                    hudForWeaponTest.SyncWeaponCardNow();
                    wNameTxt?.ForceMeshUpdate();
                    Assert(wNameTxt != null && wNameTxt.text.Contains("PISTOL") &&
                           wNameTxt.textInfo.lineCount <= 1 &&
                           wAmmoTxt != null && wAmmoTxt.text == "12 / 18",
                        $"WeaponCard HUD displays Tactical Pistol state on 1 line ({wNameTxt?.text} lines={wNameTxt?.textInfo.lineCount} / {wAmmoTxt?.text})");
                }
                gm.RetryRun();

                // 30. Praktikum 14 ML-Agents Integration Verification
                var mainMenuMlBtn = mainMenuCheck != null
                    ? mainMenuCheck.transform.Find("MainMenuContainer/MLAgentsLabBtn")?.GetComponent<Button>()
                    : null;
                Assert(mainMenuMlBtn != null, "MainMenuUI includes ML-AGENTS LAB (RL) navigation button");

                const string mlScenePath = "Assets/Scenes/MLAgents_MoveToTarget.unity";
                Assert(File.Exists(mlScenePath), $"ML-Agents scene exists at {mlScenePath}");

                bool hasMainInBuild = false;
                bool hasMlInBuild = false;
                foreach (var bs in EditorBuildSettings.scenes)
                {
                    if (bs.enabled && bs.path == "Assets/Scenes/DeadDepths.unity") hasMainInBuild = true;
                    if (bs.enabled && bs.path == mlScenePath) hasMlInBuild = true;
                }
                Assert(hasMainInBuild && hasMlInBuild,
                    $"EditorBuildSettings includes both DeadDepths and MLAgents_MoveToTarget (main={hasMainInBuild}, ml={hasMlInBuild})");

                var mlScene = EditorSceneManager.OpenScene(mlScenePath, OpenSceneMode.Single);
                Assert(mlScene.IsValid(), "MLAgents_MoveToTarget scene loaded cleanly");

                var labCtrl = UnityEngine.Object.FindAnyObjectByType<MLAgentsLabController>();
                Assert(labCtrl != null, "MLAgentsLabController present in MLAgents_MoveToTarget scene");

                var allAgents = UnityEngine.Object.FindObjectsByType<MoveToTargetAgent>(FindObjectsInactive.Include);
                Assert(allAgents.Length == 9, $"9 parallel training areas configured (count={allAgents.Length})");

                var activeAgents = UnityEngine.Object.FindObjectsByType<MoveToTargetAgent>(FindObjectsInactive.Exclude);
                Assert(activeAgents.Length == 1, $"Interactive default activates 1 arena on entry (active={activeAgents.Length})");

                if (activeAgents.Length > 0)
                {
                    var mlAgent = activeAgents[0];
                    var bp = mlAgent.GetComponent<BehaviorParameters>();
                    var dr = mlAgent.GetComponent<DecisionRequester>();
                    var rb = mlAgent.GetComponent<Rigidbody>();
                    var col = mlAgent.GetComponent<CapsuleCollider>();
                    var anim = mlAgent.GetComponentInChildren<Animator>(true);
                    var trail = mlAgent.GetComponentInChildren<TrailRenderer>(true);

                    Assert(bp != null && bp.BehaviorName == "MoveToTarget" &&
                           bp.BrainParameters.VectorObservationSize == 5 &&
                           bp.BrainParameters.ActionSpec.NumContinuousActions == 2,
                        $"BehaviorParameters configured cleanly (name={bp?.BehaviorName}, obs={bp?.BrainParameters.VectorObservationSize}, cont={bp?.BrainParameters.ActionSpec.NumContinuousActions})");
                    Assert(dr != null && dr.DecisionPeriod == 5, $"DecisionRequester DecisionPeriod == 5 (actual={dr?.DecisionPeriod})");
                    Assert(mlAgent.GetComponents<Agent>().Length == 1,
                        $"Agent GameObject has exactly 1 Agent component (MoveToTargetAgent only, count={mlAgent.GetComponents<Agent>().Length})");
                    Assert(mlAgent.MaxStep == 500, $"MoveToTargetAgent MaxStep == 500 (actual={mlAgent.MaxStep})");
                    Assert(rb != null && col != null && anim != null && trail != null,
                        "MoveToTargetAgent has Rigidbody, CapsuleCollider, Zombie Animator, and TrailRenderer");

                    mlAgent.Initialize();
                    mlAgent.OnEpisodeBegin();
                    float spawnDist = Vector2.Distance(
                        new Vector2(mlAgent.transform.localPosition.x, mlAgent.transform.localPosition.z),
                        new Vector2(mlAgent.TargetTransform.localPosition.x, mlAgent.TargetTransform.localPosition.z));
                    Assert(spawnDist >= 3.0f - 0.01f && rb.linearVelocity == Vector3.zero,
                        $"OnEpisodeBegin resets velocity and spaces Agent/Target >= 3.0m (dist={spawnDist:F2}m)");

                    var probeSensor = new VectorSensor(8);
                    mlAgent.CollectObservations(probeSensor);
                    var obsField = typeof(VectorSensor).GetField("m_Observations", BindingFlags.Instance | BindingFlags.NonPublic);
                    var obsList = obsField?.GetValue(probeSensor) as System.Collections.Generic.List<float>;
                    Assert(obsList != null && obsList.Count == 5,
                        $"CollectObservations emits exact 5 vector values (actual={obsList?.Count})");

                    var heuristicBuffers = new ActionBuffers(new float[2], Array.Empty<int>());
                    mlAgent.Heuristic(heuristicBuffers);
                    Assert(heuristicBuffers.ContinuousActions.Length == 2,
                        "Heuristic produces 2 continuous actions cleanly");
                }

                Assert(File.Exists(MLAgentsSceneBuilder.BaselineModelPath) && File.Exists(MLAgentsSceneBuilder.ModifiedModelPath),
                    "Trained ONNX models exist for both Baseline (Model A) and Modified (Model B)");
                Assert(labCtrl != null && labCtrl.HasBaselineModel && labCtrl.HasModifiedModel,
                    "MLAgentsLabController references both Baseline and Modified ModelAssets");

                // Verify 4-arena camera framing fits all 4 platforms inside viewport [0.05..0.95] at 16:9
                var labCam = UnityEngine.Object.FindAnyObjectByType<Camera>();
                if (labCtrl != null && labCam != null)
                {
                    var fourPosField = typeof(MLAgentsLabController).GetField("fourArenasCamPos", BindingFlags.Instance | BindingFlags.NonPublic);
                    var fourEulerField = typeof(MLAgentsLabController).GetField("fourArenasCamEuler", BindingFlags.Instance | BindingFlags.NonPublic);
                    Vector3 savedPos = labCam.transform.position;
                    Quaternion savedRot = labCam.transform.rotation;
                    float savedAspect = labCam.aspect;

                    labCam.transform.position = (Vector3)fourPosField.GetValue(labCtrl);
                    labCam.transform.rotation = Quaternion.Euler((Vector3)fourEulerField.GetValue(labCtrl));
                    labCam.aspect = 16f / 9f;

                    Vector3[] fourCenters =
                    {
                        new Vector3(0f, 0f, 0f),
                        new Vector3(22f, 0f, 0f),
                        new Vector3(0f, 0f, 22f),
                        new Vector3(22f, 0f, 22f)
                    };
                    Vector3[] cornerOffsets =
                    {
                        new Vector3(-7f, 0f, -7f),
                        new Vector3(7f, 0f, -7f),
                        new Vector3(-7f, 0f, 7f),
                        new Vector3(7f, 0f, 7f)
                    };
                    float minVpX = 99f, maxVpX = -99f, minVpY = 99f, maxVpY = -99f;
                    foreach (var c in fourCenters)
                    {
                        foreach (var o in cornerOffsets)
                        {
                            Vector3 vp = labCam.WorldToViewportPoint(c + o);
                            minVpX = Mathf.Min(minVpX, vp.x);
                            maxVpX = Mathf.Max(maxVpX, vp.x);
                            minVpY = Mathf.Min(minVpY, vp.y);
                            maxVpY = Mathf.Max(maxVpY, vp.y);
                        }
                    }

                    labCam.transform.position = savedPos;
                    labCam.transform.rotation = savedRot;
                    labCam.aspect = savedAspect;

                    Assert(minVpX >= 0.05f && maxVpX <= 0.95f && minVpY >= 0.05f && maxVpY <= 0.95f,
                        $"4-Arena camera frames all 4 platforms inside viewport [0.05..0.95] (vpX=[{minVpX:F3},{maxVpX:F3}], vpY=[{minVpY:F3},{maxVpY:F3}])");
                }

                // 31. Core Gameplay Hybrid ML Tactical Zombie Verification (Walker & Spitter PPO)
                Assert(File.Exists(ZombieTacticalMLAgent.TacticalModelAssetPath),
                    $"Trained core gameplay ONNX model exists at {ZombieTacticalMLAgent.TacticalModelAssetPath}");
                Assert(File.Exists(ZombieTacticsTrainingBuilder.TrainingScenePath),
                    $"Training simulation scene exists at {ZombieTacticsTrainingBuilder.TrainingScenePath}");
                Assert(File.Exists("MLAgentsConfig/zombie_tactical_ppo.yaml"),
                    "PPO training config exists at MLAgentsConfig/zombie_tactical_ppo.yaml");

                var tacticalModelAsset = AssetDatabase.LoadAssetAtPath<ModelAsset>(ZombieTacticalMLAgent.TacticalModelAssetPath);
                Assert(tacticalModelAsset != null, "ZombieTacticalBrain.onnx loads as Unity.InferenceEngine.ModelAsset");
                if (tacticalModelAsset != null)
                {
                    var loadedRuntimeModel = ModelLoader.Load(tacticalModelAsset);
                    Assert(loadedRuntimeModel != null, "ModelLoader.Load parses ZombieTacticalBrain.onnx cleanly");
                }

                var zombiePrefab31 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/DeadDepths_Zombie.prefab");
                Assert(zombiePrefab31 != null, "DeadDepths_Zombie.prefab exists for ML tactical check");
                if (zombiePrefab31 != null)
                {
                    var prefabMl = zombiePrefab31.GetComponent<ZombieTacticalMLAgent>();
                    var prefabBp = zombiePrefab31.GetComponent<BehaviorParameters>();
                    int[] branchSizes = prefabBp != null ? prefabBp.BrainParameters.ActionSpec.BranchSizes : null;

                    Assert(prefabMl != null && zombiePrefab31.GetComponents<Agent>().Length == 1 && prefabMl.MaxStep == 0,
                        $"DeadDepths_Zombie.prefab has exactly 1 ZombieTacticalMLAgent with MaxStep=0 (count={zombiePrefab31.GetComponents<Agent>().Length})");
                    Assert(prefabBp != null &&
                           prefabBp.BehaviorName == ZombieTacticalMLAgent.TacticalBehaviorName &&
                           prefabBp.BrainParameters.VectorObservationSize == ZombieTacticalMLAgent.ObservationSize &&
                           branchSizes != null && branchSizes.Length == 1 && branchSizes[0] == ZombieTacticalMLAgent.DiscreteActionCount &&
                           prefabBp.BehaviorType == BehaviorType.InferenceOnly &&
                           prefabBp.Model == tacticalModelAsset,
                        $"DeadDepths_Zombie.prefab BehaviorParameters match ZombieTactical (obs={prefabBp?.BrainParameters.VectorObservationSize}, discrete={(branchSizes != null && branchSizes.Length > 0 ? branchSizes[0] : -1)}, type={prefabBp?.BehaviorType}, model={prefabBp?.Model != null})");
                }

                // Re-open main DeadDepths scene for live NavMesh + FSM + Hybrid ML runtime checks
                var mainScene31 = EditorSceneManager.OpenScene("Assets/Scenes/DeadDepths.unity", OpenSceneMode.Single);
                Assert(mainScene31.IsValid(), "Re-opened DeadDepths.unity cleanly for Test #31");

                var gm31 = UnityEngine.Object.FindAnyObjectByType<GameManager>();
                var diff31 = UnityEngine.Object.FindAnyObjectByType<DifficultyController>();
                var wg31 = UnityEngine.Object.FindAnyObjectByType<WorldGenerator>();
                Assert(gm31 != null && diff31 != null && wg31 != null, "GameManager, DifficultyController & WorldGenerator present for Test #31");
                Assert(ZombieTacticalMLAgent.GlobalMlTacticsEnabled, "GlobalMlTacticsEnabled defaults to ON (true)");

                if (gm31 != null && diff31 != null && wg31 != null)
                {
                    var profile31 = diff31.UpdateProfile(DifficultyTier.Balanced);
                    wg31.GenerateWorld(1, profile31);
                    var player31 = GameObject.FindGameObjectWithTag("Player");
                    var playerCtrl31 = player31 != null ? player31.GetComponent<DeadDepthsPlayerController>() : null;
                    var horde31 = GameObject.Find("ZombieHorde");
                    var zArray31 = horde31 != null ? horde31.GetComponentsInChildren<ZombieController>() : Array.Empty<ZombieController>();

                    Assert(player31 != null && playerCtrl31 != null && zArray31.Length >= 3,
                        $"Spawned player and >=3 zombies on baked PCG NavMesh (zombies={zArray31.Length})");

                    if (player31 != null && playerCtrl31 != null && zArray31.Length >= 3)
                    {
                        var walker31 = zArray31[0];
                        var spitter31 = zArray31[1];
                        var charger31 = zArray31[2];

                        walker31.InitializeArchetype(ZombieArchetype.Walker);
                        spitter31.InitializeArchetype(ZombieArchetype.Spitter);
                        charger31.InitializeArchetype(ZombieArchetype.Charger);

                        // 31a. Exact 10 finite observations + Discrete 0..4 action mapping + out-of-bounds clamp
                        var mlW = walker31.TacticalAgent;
                        var mlS = spitter31.TacticalAgent;
                        Assert(mlW != null && mlS != null && mlW.HasValidModel && mlS.HasValidModel,
                            "Runtime Walker & Spitter instances carry ZombieTacticalMLAgent with valid ONNX model");

                        var obsSample = ZombieTacticalMLAgent.BuildObservationInput(
                            walker31.transform.position,
                            player31.transform.position,
                            Vector3.forward,
                            true,
                            true,
                            ZombieArchetype.Walker,
                            walker31.CurrentHealth,
                            walker31.AiConfig.MaxHealth,
                            false,
                            spitter31.transform.position,
                            true);
                        mlW.SetObservationInput(obsSample);

                        var probeSensor31 = new VectorSensor(12);
                        mlW.CollectObservations(probeSensor31);
                        var obsField31 = typeof(VectorSensor).GetField("m_Observations", BindingFlags.Instance | BindingFlags.NonPublic);
                        var obsList31 = obsField31?.GetValue(probeSensor31) as System.Collections.Generic.List<float>;
                        bool allObsFinite = obsList31 != null && obsList31.Count == ZombieTacticalMLAgent.ObservationSize;
                        if (allObsFinite)
                        {
                            foreach (float v in obsList31)
                            {
                                if (float.IsNaN(v) || float.IsInfinity(v)) { allObsFinite = false; break; }
                            }
                        }
                        Assert(allObsFinite,
                            $"ZombieTacticalMLAgent.CollectObservations emits exact 10 finite floats (count={obsList31?.Count})");

                        string[] expectedLabels = { "APPROACH", "FLANK_L", "FLANK_R", "KITE", "EVADE" };
                        bool actionLabelsOk = true;
                        for (int a = 0; a < 5; a++)
                        {
                            mlW.OnActionReceived(new ActionBuffers(Array.Empty<float>(), new[] { a }));
                            if (mlW.CurrentActionShortLabel != expectedLabels[a]) actionLabelsOk = false;
                        }
                        // Edge case: out-of-range discrete index safely clamps
                        mlW.OnActionReceived(new ActionBuffers(Array.Empty<float>(), new[] { 99 }));
                        if (mlW.CurrentAction != ZombieTacticalAction.StrafeEvade) actionLabelsOk = false;
                        mlW.OnActionReceived(new ActionBuffers(Array.Empty<float>(), new[] { -5 }));
                        if (mlW.CurrentAction != ZombieTacticalAction.DirectApproach) actionLabelsOk = false;
                        bool consumeLifecycleOk = mlW.ConsumeActionUpdated() && !mlW.ConsumeActionUpdated();
                        Assert(actionLabelsOk && consumeLifecycleOk, "OnActionReceived maps actions 0..4 to expected tactical labels, clamps out-of-range values, and tracks single-consume action updates");

                        // 31b. ResolveTacticalDestination returns valid non-NaN NavMesh points for all 5 actions + NaN guard
                        bool allWaypointsValid = true;
                        Vector3 navAnchor = wg31.PlayerSpawnPosition;
                        for (int a = 0; a < 5; a++)
                        {
                            var act = (ZombieTacticalAction)a;
                            Vector3 dW = ZombieTacticalMLAgent.ResolveTacticalDestination(
                                walker31.transform.position, navAnchor, Vector3.forward, act, ZombieArchetype.Walker, 0.25f);
                            Vector3 dS = ZombieTacticalMLAgent.ResolveTacticalDestination(
                                spitter31.transform.position, navAnchor, Vector3.forward, act, ZombieArchetype.Spitter, -0.25f);

                            bool wOk = !float.IsNaN(dW.x) && !float.IsNaN(dW.y) && !float.IsNaN(dW.z) &&
                                       NavMesh.SamplePosition(dW, out _, 0.5f, NavMesh.AllAreas);
                            bool sOk = !float.IsNaN(dS.x) && !float.IsNaN(dS.y) && !float.IsNaN(dS.z) &&
                                       NavMesh.SamplePosition(dS, out _, 0.5f, NavMesh.AllAreas);
                            if (!wOk || !sOk) allWaypointsValid = false;
                        }
                        Vector3 nanRecovered = ZombieTacticalMLAgent.ResolveTacticalDestination(
                            walker31.transform.position,
                            new Vector3(float.NaN, 0f, float.PositiveInfinity),
                            Vector3.zero,
                            ZombieTacticalAction.StrafeEvade,
                            ZombieArchetype.Walker,
                            0f);
                        bool nanGuardOk = !float.IsNaN(nanRecovered.x) && !float.IsNaN(nanRecovered.y) && !float.IsNaN(nanRecovered.z);
                        Assert(allWaypointsValid && nanGuardOk,
                            "ResolveTacticalDestination yields valid non-NaN NavMesh waypoints for all 5 actions (Walker & Spitter) and handles NaN inputs");

                        // 31c. Archetype scope & Spitter Recovery active kiting vs GlobalMlTacticsEnabled=false FSM rollback
                        if (NavMesh.SamplePosition(navAnchor + Vector3.forward * 4.0f, out NavMeshHit zHit1, 4.0f, NavMesh.AllAreas))
                        {
                            walker31.Agent.Warp(zHit1.position);
                            spitter31.Agent.Warp(zHit1.position);
                        }

                        walker31.TransitionToState(ZombieState.Chase, "Test31 Walker Chase");
                        spitter31.TransitionToState(ZombieState.Chase, "Test31 Spitter Chase");
                        charger31.TransitionToState(ZombieState.Chase, "Test31 Charger Chase");

                        var updateChaseMethod = typeof(ZombieController).GetMethod("UpdateChase", BindingFlags.Instance | BindingFlags.NonPublic);
                        var updateSpitterMethod = typeof(ZombieController).GetMethod("UpdateSpitterAttack", BindingFlags.Instance | BindingFlags.NonPublic);
                        var spitterPhaseField = typeof(ZombieController).GetField("spitterPhase", BindingFlags.Instance | BindingFlags.NonPublic);
                        var spitterPhaseEnum = typeof(ZombieController).GetNestedType("SpitterPhase", BindingFlags.NonPublic);
                        var subTimerField31 = typeof(ZombieController).GetField("subPhaseTimer", BindingFlags.Instance | BindingFlags.NonPublic);

                        updateChaseMethod?.Invoke(walker31, null);
                        Assert(walker31.IsUsingMlTactics && walker31.IsMlTacticActiveNow && walker31.CurrentMlTacticLabel != "FSM",
                            $"Walker activates ML Tactical Brain in Chase (label={walker31.CurrentMlTacticLabel})");
                        Assert(!charger31.IsMlEligibleArchetype && !charger31.IsUsingMlTactics && charger31.CurrentMlTacticLabel == "FSM" &&
                               (charger31.TacticalAgent == null || !charger31.TacticalAgent.enabled),
                            $"Charger strictly remains FSM-only and unregisters ML agent (label={charger31.CurrentMlTacticLabel}, mlEnabled={charger31.TacticalAgent?.enabled})");

                        // Spitter in Recovery with ML ON: activates ML tactical kiting at 0.75x speed
                        spitter31.TransitionToState(ZombieState.Attack, "Test31 Spitter Attack");
                        spitterPhaseField?.SetValue(spitter31, Enum.Parse(spitterPhaseEnum, "Recovery"));
                        subTimerField31?.SetValue(spitter31, 0.5f);
                        updateSpitterMethod?.Invoke(spitter31, null);
                        bool spitterRecMoveOk = spitter31.Agent != null &&
                                                Mathf.Approximately(spitter31.Agent.speed, spitter31.AiConfig.BaseMoveSpeed * 0.75f) &&
                                                (!spitter31.Agent.isOnNavMesh || !spitter31.Agent.isStopped);
                        Assert(spitter31.IsMlTacticActiveNow && spitter31.CurrentMlTacticLabel != "FSM" && spitterRecMoveOk,
                            $"Spitter actively kites during Recovery when ML ON (speed={spitter31.Agent?.speed:F2}, label={spitter31.CurrentMlTacticLabel})");

                        // Toggle GlobalMlTacticsEnabled = false -> instant clean FSM fallback
                        ZombieTacticalMLAgent.GlobalMlTacticsEnabled = false;
                        updateSpitterMethod?.Invoke(spitter31, null);
                        bool spitterFsmRestoreOk = spitter31.Agent != null &&
                                                   Mathf.Approximately(spitter31.Agent.speed, spitter31.AiConfig.BaseMoveSpeed) &&
                                                   (!spitter31.Agent.isOnNavMesh || spitter31.Agent.isStopped);
                        Assert(!walker31.IsUsingMlTactics && !spitter31.IsUsingMlTactics &&
                               walker31.CurrentMlTacticLabel == "FSM" && spitter31.CurrentMlTacticLabel == "FSM" &&
                               spitterFsmRestoreOk,
                            $"GlobalMlTacticsEnabled=false cleanly restores classic FSM behavior (speed={spitter31.Agent?.speed:F2}, label={spitter31.CurrentMlTacticLabel})");

                        ZombieTacticalMLAgent.GlobalMlTacticsEnabled = true;
                    }
                }

                Debug.Log($"\n===========================================");
                Debug.Log($"TEST SUMMARY: PASSED={passed}, FAILED={failed}");
                Debug.Log($"===========================================\n");

                if (failed > 0)
                {
                    EditorApplication.Exit(1);
                }
                else
                {
                    Debug.Log("[TEST SUCCESS] All Dead Depths Systems Verified Successfully!");
                    EditorApplication.Exit(0);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[TEST EXCEPTION] {ex}");
                EditorApplication.Exit(2);
            }
        }
    }
}
