using System.IO;
using DeadDepths.AI;
using DeadDepths.MLAgentsLab;
using Unity.AI.Navigation;
using Unity.InferenceEngine;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

namespace DeadDepths.Editor
{
    /// <summary>
    /// Reproducible Editor builder for the headless Zombie Tactical PPO training scene
    /// (Assets/Scenes/MLAgents_ZombieTacticsTraining.unity) and trainer executable
    /// (Builds/ZombieTacticsTrainer/ZombieTacticsTrainer.exe).
    /// </summary>
    public static class ZombieTacticsTrainingBuilder
    {
        public const string TrainingScenePath = "Assets/Scenes/MLAgents_ZombieTacticsTraining.unity";
        private const float ArenaSpacing = 32f;

        [MenuItem("DeadDepths/Build Zombie Tactics ML Training Scene")]
        public static void BuildTrainingScene()
        {
            if (!Directory.Exists("Assets/Scenes")) Directory.CreateDirectory("Assets/Scenes");
            if (!Directory.Exists("Assets/MLAgents/Models")) Directory.CreateDirectory("Assets/MLAgents/Models");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Simple lighting & overview camera for optional visual inspection
            GameObject lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            lightGo.transform.rotation = Quaternion.Euler(55f, -35f, 0f);

            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.10f, 0.14f);
            camGo.transform.position = new Vector3(0f, 22f, -18f);
            camGo.transform.rotation = Quaternion.Euler(50f, 0f, 0f);

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material floorMat = CreateSimpleMaterial(litShader, new Color(0.20f, 0.23f, 0.26f));
            Material obstacleMat = CreateSimpleMaterial(litShader, new Color(0.38f, 0.36f, 0.34f));
            Material playerMat = CreateSimpleMaterial(litShader, new Color(0.20f, 0.72f, 1.0f));
            Material walkerMat = CreateSimpleMaterial(litShader, new Color(0.90f, 0.38f, 0.35f));
            Material spitterMat = CreateSimpleMaterial(litShader, new Color(0.28f, 0.92f, 0.42f));

            GameObject arenasRoot = new GameObject("TrainingArenasRoot");
            var arenas = new ZombieTacticsTrainingArena[9];

            int idx = 0;
            for (int gx = 0; gx < 3; gx++)
            {
                for (int gz = 0; gz < 3; gz++)
                {
                    Vector3 origin = new Vector3(gx * ArenaSpacing, 0f, gz * ArenaSpacing);
                    arenas[idx] = BuildSingleArena(
                        idx,
                        origin,
                        arenasRoot.transform,
                        floorMat,
                        obstacleMat,
                        playerMat,
                        walkerMat,
                        spitterMat);
                    idx++;
                }
            }

            // Configure NavMeshSurface (baked cleanly at runtime in Coordinator.Awake before NavMeshAgents enable)
            var navSurface = arenasRoot.AddComponent<NavMeshSurface>();
            navSurface.collectObjects = CollectObjects.All;
            navSurface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;

            // Coordinator
            GameObject coordGo = new GameObject("ZombieTacticsTrainingCoordinator");
            var coord = coordGo.AddComponent<ZombieTacticsTrainingCoordinator>();
            AssetDatabase.ImportAsset(ZombieTacticalMLAgent.TacticalModelAssetPath, ImportAssetOptions.ForceSynchronousImport);
            ModelAsset trainedModel = AssetDatabase.LoadAssetAtPath<ModelAsset>(ZombieTacticalMLAgent.TacticalModelAssetPath);

            var coordSo = new SerializedObject(coord);
            coordSo.FindProperty("trainedModel").objectReferenceValue = trainedModel;
            var arenasProp = coordSo.FindProperty("arenas");
            arenasProp.arraySize = arenas.Length;
            for (int i = 0; i < arenas.Length; i++)
            {
                arenasProp.GetArrayElementAtIndex(i).objectReferenceValue = arenas[i];
            }
            coordSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, TrainingScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[ZombieTacticsTrainingBuilder] Built 9-arena (18-agent) NavMesh training scene at {TrainingScenePath} (ModelLoaded={trainedModel != null})");
        }

        [MenuItem("DeadDepths/Build Zombie Tactics Headless Trainer")]
        public static void BuildHeadlessTrainer()
        {
            BuildTrainingScene();

            string trainerDir = Path.Combine("Builds", "ZombieTacticsTrainer");
            string trainerDataDir = Path.Combine(trainerDir, "ZombieTacticsTrainer_Data");
            if (Directory.Exists(trainerDataDir))
            {
                Directory.Delete(trainerDataDir, true);
            }
            if (!Directory.Exists(trainerDir)) Directory.CreateDirectory(trainerDir);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { TrainingScenePath },
                locationPathName = Path.Combine(trainerDir, "ZombieTacticsTrainer.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[ZombieTacticsTrainingBuilder] Headless Trainer build: {report.summary.result} | Errors: {report.summary.totalErrors}");
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                EditorApplication.Exit(1);
            }
        }

        private static ZombieTacticsTrainingArena BuildSingleArena(
            int index,
            Vector3 worldOrigin,
            Transform parent,
            Material floorMat,
            Material obstacleMat,
            Material playerMat,
            Material walkerMat,
            Material spitterMat)
        {
            GameObject arenaGo = new GameObject($"TacticsArena_{index}");
            arenaGo.transform.SetParent(parent, false);
            arenaGo.transform.position = worldOrigin;

            var arena = arenaGo.AddComponent<ZombieTacticsTrainingArena>();

            // Floor (22m x 22m, top surface at Y = 0)
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "ArenaFloor";
            floor.transform.SetParent(arenaGo.transform, false);
            floor.transform.localPosition = new Vector3(0f, -0.25f, 0f);
            floor.transform.localScale = new Vector3(22f, 0.5f, 22f);
            floor.GetComponent<MeshRenderer>().sharedMaterial = floorMat;

            // Perimeter Walls
            CreateStaticBox(arenaGo.transform, "Wall_N", new Vector3(0f, 1.25f, 11.0f), new Vector3(22.8f, 2.5f, 0.8f), obstacleMat);
            CreateStaticBox(arenaGo.transform, "Wall_S", new Vector3(0f, 1.25f, -11.0f), new Vector3(22.8f, 2.5f, 0.8f), obstacleMat);
            CreateStaticBox(arenaGo.transform, "Wall_E", new Vector3(11.0f, 1.25f, 0f), new Vector3(0.8f, 2.5f, 22.8f), obstacleMat);
            CreateStaticBox(arenaGo.transform, "Wall_W", new Vector3(-11.0f, 1.25f, 0f), new Vector3(0.8f, 2.5f, 22.8f), obstacleMat);

            // 4 Pillar Obstacles (creates flanking lanes, LOS cover, and real NavMesh clearance variation)
            CreateStaticBox(arenaGo.transform, "Pillar_NE", new Vector3(4.6f, 1.25f, 4.6f), new Vector3(1.8f, 2.5f, 1.8f), obstacleMat);
            CreateStaticBox(arenaGo.transform, "Pillar_NW", new Vector3(-4.6f, 1.25f, 4.6f), new Vector3(1.8f, 2.5f, 1.8f), obstacleMat);
            CreateStaticBox(arenaGo.transform, "Pillar_SE", new Vector3(4.6f, 1.25f, -4.6f), new Vector3(1.8f, 2.5f, 1.8f), obstacleMat);
            CreateStaticBox(arenaGo.transform, "Pillar_SW", new Vector3(-4.6f, 1.25f, -4.6f), new Vector3(1.8f, 2.5f, 1.8f), obstacleMat);

            // Add varied side cover walls on odd arenas so agents encounter real left/right NavMesh clearance asymmetry
            if (index % 3 == 1)
            {
                CreateStaticBox(arenaGo.transform, "Pillar_SideW", new Vector3(-7.4f, 1.25f, 0f), new Vector3(1.4f, 2.5f, 5.2f), obstacleMat);
                CreateStaticBox(arenaGo.transform, "Pillar_SideE", new Vector3(7.4f, 1.25f, 0f), new Vector3(1.4f, 2.5f, 5.2f), obstacleMat);
            }
            else if (index % 3 == 2)
            {
                CreateStaticBox(arenaGo.transform, "Pillar_SideN", new Vector3(0f, 1.25f, 7.4f), new Vector3(5.2f, 2.5f, 1.4f), obstacleMat);
                CreateStaticBox(arenaGo.transform, "Pillar_SideS", new Vector3(0f, 1.25f, -7.4f), new Vector3(5.2f, 2.5f, 1.4f), obstacleMat);
            }

            // Simulated Player Bot
            GameObject botGo = new GameObject("SimulatedPlayerBot");
            botGo.transform.SetParent(arenaGo.transform, false);
            botGo.transform.localPosition = new Vector3(0f, 0.05f, 0f);

            var botNav = botGo.AddComponent<NavMeshAgent>();
            botNav.radius = 0.40f;
            botNav.height = 1.8f;
            botNav.speed = 4.5f;
            botNav.acceleration = 24f;
            botNav.angularSpeed = 720f;
            botNav.stoppingDistance = 0.2f;
            botNav.autoBraking = false;
            // Enabled in Coordinator.Awake() after NavMeshSurface guarantees active NavMeshData (zero startup errors)
            botNav.enabled = false;

            CreateVisualMarker(botGo.transform, "BotBody", new Vector3(0f, 0.9f, 0f), new Vector3(0.7f, 1.8f, 0.7f), playerMat);
            GameObject aimInd = CreateVisualMarker(botGo.transform, "AimIndicator", new Vector3(0f, 1.0f, 0.85f), new Vector3(0.15f, 0.15f, 1.2f), playerMat);

            // Walker Training Agent
            CreateTrainingZombieAgent(
                arenaGo.transform,
                "Walker_Agent",
                new Vector3(-6.5f, 0.05f, 0f),
                3.5f,
                18f,
                walkerMat,
                out ZombieTacticalMLAgent walkerMl,
                out NavMeshAgent walkerNav);

            // Spitter Training Agent
            CreateTrainingZombieAgent(
                arenaGo.transform,
                "Spitter_Agent",
                new Vector3(6.5f, 0.05f, 0f),
                6.2f,
                22f,
                spitterMat,
                out ZombieTacticalMLAgent spitterMl,
                out NavMeshAgent spitterNav);

            var arenaSo = new SerializedObject(arena);
            arenaSo.FindProperty("playerBotAgent").objectReferenceValue = botNav;
            arenaSo.FindProperty("playerAimIndicator").objectReferenceValue = aimInd.transform;
            arenaSo.FindProperty("walkerAgent").objectReferenceValue = walkerMl;
            arenaSo.FindProperty("walkerNavAgent").objectReferenceValue = walkerNav;
            arenaSo.FindProperty("spitterAgent").objectReferenceValue = spitterMl;
            arenaSo.FindProperty("spitterNavAgent").objectReferenceValue = spitterNav;
            arenaSo.ApplyModifiedPropertiesWithoutUndo();

            return arena;
        }

        private static void CreateTrainingZombieAgent(
            Transform parent,
            string name,
            Vector3 localPos,
            float speed,
            float acceleration,
            Material mat,
            out ZombieTacticalMLAgent mlAgent,
            out NavMeshAgent navAgent)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;

            navAgent = go.AddComponent<NavMeshAgent>();
            navAgent.radius = 0.45f;
            navAgent.height = 1.8f;
            navAgent.speed = speed;
            navAgent.acceleration = acceleration;
            navAgent.angularSpeed = 540f;
            navAgent.stoppingDistance = 0.25f;
            navAgent.autoBraking = false;
            navAgent.enabled = false;

            mlAgent = go.AddComponent<ZombieTacticalMLAgent>();
            mlAgent.MaxStep = 0;

            var bp = go.GetComponent<BehaviorParameters>() ?? go.AddComponent<BehaviorParameters>();
            bp.BehaviorName = ZombieTacticalMLAgent.TacticalBehaviorName;
            bp.BrainParameters.VectorObservationSize = ZombieTacticalMLAgent.ObservationSize;
            bp.BrainParameters.NumStackedVectorObservations = 1;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(ZombieTacticalMLAgent.DiscreteActionCount);
            bp.BehaviorType = BehaviorType.Default;
            bp.Model = null;

            CreateVisualMarker(go.transform, "BodyVisual", new Vector3(0f, 0.9f, 0f), new Vector3(0.75f, 1.8f, 0.75f), mat);
        }

        private static GameObject CreateStaticBox(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private static GameObject CreateVisualMarker(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var col = go.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
            if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private static Material CreateSimpleMaterial(Shader shader, Color color)
        {
            Material mat = new Material(shader);
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            return mat;
        }
    }
}
