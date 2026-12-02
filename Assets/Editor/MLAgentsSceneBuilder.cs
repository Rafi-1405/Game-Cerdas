using System.Collections.Generic;
using System.IO;
using DeadDepths.MLAgentsLab;
using DeadDepths.UI;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DeadDepths.Editor
{
    /// <summary>
    /// Reproducible Editor builder for the Praktikum 14 ML-Agents scene (MLAgents_MoveToTarget.unity)
    /// and the lightweight Windows headless trainer executable (Builds/MLAgentsTrainer/MLAgentsTrainer.exe).
    /// </summary>
    public static class MLAgentsSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/MLAgents_MoveToTarget.unity";
        public const string BaselineModelPath = "Assets/MLAgents/Models/MoveToTarget_Baseline.onnx";
        public const string ModifiedModelPath = "Assets/MLAgents/Models/MoveToTarget_Modified.onnx";
        private const string MaterialsDir = "Assets/MLAgents/Materials";
        private const string ModelsDir = "Assets/MLAgents/Models";

        private static readonly Vector3[] AreaPositions =
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(22f, 0f, 0f),
            new Vector3(0f, 0f, 22f),
            new Vector3(22f, 0f, 22f),
            new Vector3(44f, 0f, 0f),
            new Vector3(44f, 0f, 22f),
            new Vector3(0f, 0f, 44f),
            new Vector3(22f, 0f, 44f),
            new Vector3(44f, 0f, 44f)
        };

        [MenuItem("DeadDepths/Build ML-Agents Scene")]
        public static void BuildScene()
        {
            EnsureDirectories();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. Lighting & Skybox (high clarity for demo video)
            GameObject lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(0.95f, 0.96f, 1.0f);
            light.intensity = 1.25f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(50f, -32f, 0f);

            var nightSkyMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/SurvivalUpgrade/Sky/NightSky.mat");
            if (nightSkyMat != null)
            {
                RenderSettings.skybox = nightSkyMat;
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.32f, 0.36f, 0.46f);
            RenderSettings.ambientEquatorColor = new Color(0.20f, 0.24f, 0.30f);
            RenderSettings.ambientGroundColor = new Color(0.10f, 0.12f, 0.15f);
            RenderSettings.fog = false;

            var volumeProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/DeadDepthsVolumeProfile.asset");
            if (volumeProfile != null)
            {
                GameObject volumeGo = new GameObject("Global Volume");
                var volume = volumeGo.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 1f;
                volume.sharedProfile = volumeProfile;
            }

            // 2. Elevated Perspective Camera (Yaw = 0 so W/A/S/D matches screen directions 1:1)
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.05f, 0.07f, 0.11f);
            cam.fieldOfView = 50f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 500f;
            camGo.AddComponent<AudioListener>();

            var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;
            camData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            camData.antialiasingQuality = AntialiasingQuality.High;

            camGo.transform.position = new Vector3(0f, 13.5f, -13.5f);
            camGo.transform.rotation = Quaternion.Euler(45f, 0f, 0f);

            // 3. Shared Materials
            Material floorMat = CreateHelipadMaterial();
            Material borderMat = CreateLitMaterial(
                $"{MaterialsDir}/HazardBorderMat.mat",
                new Color(0.92f, 0.72f, 0.12f),
                0.2f, 0.4f,
                new Color(0.35f, 0.25f, 0.02f));
            Material beaconMat = CreateLitMaterial(
                $"{MaterialsDir}/TargetBeaconMat.mat",
                new Color(0.18f, 0.95f, 0.45f),
                0.1f, 0.7f,
                new Color(0.22f, 1.45f, 0.45f));
            Material trailMat = CreateTrailMaterial();

            GameObject zombieModelFbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CharacterUpgrade/Models/ZombieChar.fbx");
            RuntimeAnimatorController zombieAnimCtrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/CharacterUpgrade/Controllers/Zombie.controller");
            GameObject firstAidPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/SurvivalUpgrade/Items/Prefabs/FirstAidKit.prefab");

            ModelAsset baselineModel = AssetDatabase.LoadAssetAtPath<ModelAsset>(BaselineModelPath);
            ModelAsset modifiedModel = AssetDatabase.LoadAssetAtPath<ModelAsset>(ModifiedModelPath);

            // 4. Create 9 Parallel Training Areas (3x3 grid; only Area 0 active by default for interactive demo)
            var areasParent = new GameObject("TrainingAreas");
            var areas = new GameObject[AreaPositions.Length];
            var agents = new MoveToTargetAgent[AreaPositions.Length];

            for (int i = 0; i < AreaPositions.Length; i++)
            {
                areas[i] = BuildTrainingArea(
                    i,
                    AreaPositions[i],
                    areasParent.transform,
                    floorMat,
                    borderMat,
                    beaconMat,
                    trailMat,
                    zombieModelFbx,
                    zombieAnimCtrl,
                    firstAidPrefab,
                    baselineModel,
                    out agents[i]);

                areas[i].SetActive(i == 0);
            }

            // 5. Lab Controller & HUD
            GameObject ctrlGo = new GameObject("MLAgentsLabController");
            var ctrl = ctrlGo.AddComponent<MLAgentsLabController>();
            var ctrlSo = new SerializedObject(ctrl);
            ctrlSo.FindProperty("baselineModel").objectReferenceValue = baselineModel;
            ctrlSo.FindProperty("modifiedModel").objectReferenceValue = modifiedModel;
            ctrlSo.FindProperty("labCamera").objectReferenceValue = cam;

            var areasProp = ctrlSo.FindProperty("trainingAreas");
            areasProp.arraySize = areas.Length;
            for (int i = 0; i < areas.Length; i++)
            {
                areasProp.GetArrayElementAtIndex(i).objectReferenceValue = areas[i];
            }

            var agentsProp = ctrlSo.FindProperty("agents");
            agentsProp.arraySize = agents.Length;
            for (int i = 0; i < agents.Length; i++)
            {
                agentsProp.GetArrayElementAtIndex(i).objectReferenceValue = agents[i];
            }
            ctrlSo.ApplyModifiedPropertiesWithoutUndo();

            GameObject uiGo = new GameObject("MLAgentsLabUI");
            var ui = uiGo.AddComponent<MLAgentsLabUI>();
            var uiSo = new SerializedObject(ui);
            uiSo.FindProperty("controller").objectReferenceValue = ctrl;
            uiSo.ApplyModifiedPropertiesWithoutUndo();

            DeadDepthsUIRoot.EnsureInputSystemEventSystem();

            // 6. Save Scene & Sync Build Settings
            EditorSceneManager.SaveScene(scene, ScenePath);
            SyncEditorBuildSettings();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[MLAgentsSceneBuilder] Built scene at {ScenePath} with {areas.Length} parallel training areas.");
        }

        [MenuItem("DeadDepths/Build ML-Agents Headless Trainer")]
        public static void BuildHeadlessTrainer()
        {
            if (!File.Exists(ScenePath))
            {
                BuildScene();
            }

            // Keep trainer inside Project/Builds/MLAgentsTrainer so relative paths match DeadDepths.exe
            string localTrainerDir = Path.Combine("Builds", "MLAgentsTrainer");
            if (!Directory.Exists(localTrainerDir)) Directory.CreateDirectory(localTrainerDir);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = Path.Combine(localTrainerDir, "MLAgentsTrainer.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[MLAgentsSceneBuilder] Headless Trainer build result: {report.summary.result} | Errors: {report.summary.totalErrors}");
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                EditorApplication.Exit(1);
            }
        }

        private static GameObject BuildTrainingArea(
            int index,
            Vector3 worldPos,
            Transform parent,
            Material floorMat,
            Material borderMat,
            Material beaconMat,
            Material trailMat,
            GameObject zombieFbx,
            RuntimeAnimatorController zombieAnimCtrl,
            GameObject firstAidPrefab,
            ModelAsset defaultModel,
            out MoveToTargetAgent agentComp)
        {
            GameObject area = new GameObject($"TrainingArea_{index}");
            area.transform.SetParent(parent, false);
            area.transform.position = worldPos;

            // 1. Open 14m x 14m Platform (Top surface at local Y = 0.0)
            GameObject platform = GameObject.CreatePrimitive(PrimitiveType.Cube);
            platform.name = "Platform";
            platform.transform.SetParent(area.transform, false);
            platform.transform.localPosition = new Vector3(0f, -0.25f, 0f);
            platform.transform.localScale = new Vector3(14f, 0.5f, 14f);
            var floorRenderer = platform.GetComponent<MeshRenderer>();
            if (floorRenderer != null && floorMat != null) floorRenderer.sharedMaterial = floorMat;

            // Visual hazard strips along edges (NO colliders — platform remains open edge)
            CreateHazardStrip(area.transform, "HazardEdge_N", new Vector3(0f, 0.008f, 6.86f), new Vector3(14f, 0.016f, 0.28f), borderMat);
            CreateHazardStrip(area.transform, "HazardEdge_S", new Vector3(0f, 0.008f, -6.86f), new Vector3(14f, 0.016f, 0.28f), borderMat);
            CreateHazardStrip(area.transform, "HazardEdge_E", new Vector3(6.86f, 0.008f, 0f), new Vector3(0.28f, 0.016f, 13.44f), borderMat);
            CreateHazardStrip(area.transform, "HazardEdge_W", new Vector3(-6.86f, 0.008f, 0f), new Vector3(0.28f, 0.016f, 13.44f), borderMat);

            // 2. Target Supply Beacon
            GameObject target = new GameObject("Target");
            target.transform.SetParent(area.transform, false);
            target.transform.localPosition = new Vector3(0f, 0.05f, 3.5f);

            var targetCol = target.AddComponent<SphereCollider>();
            targetCol.isTrigger = true;
            targetCol.radius = 0.95f;
            targetCol.center = new Vector3(0f, 0.5f, 0f);

            GameObject beaconDisc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beaconDisc.name = "BeaconRing";
            beaconDisc.transform.SetParent(target.transform, false);
            beaconDisc.transform.localPosition = new Vector3(0f, -0.02f, 0f);
            beaconDisc.transform.localScale = new Vector3(1.55f, 0.02f, 1.55f);
            var beaconCol = beaconDisc.GetComponent<Collider>();
            if (beaconCol != null) Object.DestroyImmediate(beaconCol);
            var beaconRend = beaconDisc.GetComponent<MeshRenderer>();
            if (beaconRend != null && beaconMat != null) beaconRend.sharedMaterial = beaconMat;

            if (firstAidPrefab != null)
            {
                var crateVis = (GameObject)PrefabUtility.InstantiatePrefab(firstAidPrefab, target.transform);
                crateVis.name = "SupplyVisual";
                crateVis.transform.localPosition = new Vector3(0f, 0.05f, 0f);
                crateVis.transform.localScale = Vector3.one * 2.1f;

                foreach (var pickup in crateVis.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (pickup != null) Object.DestroyImmediate(pickup);
                }
                foreach (var c in crateVis.GetComponentsInChildren<Collider>(true))
                {
                    if (c != null) Object.DestroyImmediate(c);
                }
            }
            else
            {
                GameObject cubeVis = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cubeVis.name = "SupplyVisual";
                cubeVis.transform.SetParent(target.transform, false);
                cubeVis.transform.localPosition = new Vector3(0f, 0.45f, 0f);
                cubeVis.transform.localScale = new Vector3(0.9f, 0.9f, 0.9f);
                Object.DestroyImmediate(cubeVis.GetComponent<Collider>());
                if (beaconMat != null) cubeVis.GetComponent<MeshRenderer>().sharedMaterial = beaconMat;
            }

            // 3. Agent (Zombie Visual + Rigidbody + CapsuleCollider + ML-Agents)
            // Add MoveToTargetAgent FIRST so DecisionRequester's [RequireComponent(typeof(Agent))]
            // reuses MoveToTargetAgent instead of adding a bare base Agent component.
            GameObject agentGo = new GameObject("Agent");
            agentGo.transform.SetParent(area.transform, false);
            agentGo.transform.localPosition = new Vector3(0f, 0.05f, -3.5f);

            agentComp = agentGo.AddComponent<MoveToTargetAgent>();
            agentComp.MaxStep = 500;

            var rb = agentGo.GetComponent<Rigidbody>() ?? agentGo.AddComponent<Rigidbody>();
            rb.mass = 1f;
            rb.linearDamping = 2.5f;
            rb.angularDamping = 0.5f;
            rb.useGravity = true;
            rb.constraints = RigidbodyConstraints.FreezeRotation;

            var cap = agentGo.GetComponent<CapsuleCollider>() ?? agentGo.AddComponent<CapsuleCollider>();
            cap.radius = 0.42f;
            cap.height = 1.8f;
            cap.center = new Vector3(0f, 0.9f, 0f);

            var bp = agentGo.GetComponent<BehaviorParameters>() ?? agentGo.AddComponent<BehaviorParameters>();
            bp.BehaviorName = "MoveToTarget";
            bp.BrainParameters.VectorObservationSize = 5;
            bp.BrainParameters.NumStackedVectorObservations = 1;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(2);
            bp.BehaviorType = BehaviorType.Default;
            if (defaultModel != null) bp.Model = defaultModel;

            var dr = agentGo.GetComponent<DecisionRequester>() ?? agentGo.AddComponent<DecisionRequester>();
            dr.DecisionPeriod = 5;
            dr.TakeActionsBetweenDecisions = true;

            GameObject modelRoot = null;
            Animator zombieAnim = null;
            if (zombieFbx != null)
            {
                modelRoot = (GameObject)PrefabUtility.InstantiatePrefab(zombieFbx, agentGo.transform);
                modelRoot.name = "ZombieModel";
                modelRoot.transform.localPosition = Vector3.zero;
                modelRoot.transform.localRotation = Quaternion.identity;

                zombieAnim = modelRoot.GetComponent<Animator>();
                if (zombieAnim == null) zombieAnim = modelRoot.AddComponent<Animator>();
                if (zombieAnimCtrl != null) zombieAnim.runtimeAnimatorController = zombieAnimCtrl;
                zombieAnim.applyRootMotion = false;
                zombieAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            GameObject trailGo = new GameObject("PathTrail");
            trailGo.transform.SetParent(agentGo.transform, false);
            trailGo.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            var trail = trailGo.AddComponent<TrailRenderer>();
            trail.time = 1.8f;
            trail.minVertexDistance = 0.12f;
            trail.startWidth = 0.24f;
            trail.endWidth = 0.03f;
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.receiveShadows = false;
            if (trailMat != null) trail.sharedMaterial = trailMat;

            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.20f, 0.95f, 0.65f), 0f),
                    new GradientColorKey(new Color(0.10f, 0.55f, 0.90f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.85f, 0f),
                    new GradientAlphaKey(0.0f, 1f)
                });
            trail.colorGradient = grad;

            var agentSo = new SerializedObject(agentComp);
            agentSo.FindProperty("targetTransform").objectReferenceValue = target.transform;
            agentSo.FindProperty("arenaHalfExtent").floatValue = 6.0f;
            agentSo.FindProperty("spawnMargin").floatValue = 0.8f;
            agentSo.FindProperty("minTargetSpawnDistance").floatValue = 3.0f;
            agentSo.FindProperty("fallThresholdY").floatValue = -1.2f;
            agentSo.FindProperty("targetReachDistance").floatValue = 1.25f;
            agentSo.FindProperty("moveForce").floatValue = 24f;
            agentSo.FindProperty("maxHorizontalSpeed").floatValue = 6.5f;
            agentSo.FindProperty("stepPenalty").floatValue = -0.001f;
            if (modelRoot != null) agentSo.FindProperty("visualRoot").objectReferenceValue = modelRoot.transform;
            if (zombieAnim != null) agentSo.FindProperty("zombieAnimator").objectReferenceValue = zombieAnim;
            agentSo.FindProperty("pathTrail").objectReferenceValue = trail;
            if (floorRenderer != null) agentSo.FindProperty("platformFloorRenderer").objectReferenceValue = floorRenderer;
            agentSo.ApplyModifiedPropertiesWithoutUndo();

            return area;
        }

        private static void CreateHazardStrip(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            GameObject strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            strip.name = name;
            strip.transform.SetParent(parent, false);
            strip.transform.localPosition = localPos;
            strip.transform.localScale = localScale;
            var col = strip.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
            var mr = strip.GetComponent<MeshRenderer>();
            if (mr != null && mat != null) mr.sharedMaterial = mat;
        }

        private static void EnsureDirectories()
        {
            if (!Directory.Exists("Assets/Scenes")) Directory.CreateDirectory("Assets/Scenes");
            if (!Directory.Exists(MaterialsDir)) Directory.CreateDirectory(MaterialsDir);
            if (!Directory.Exists(ModelsDir)) Directory.CreateDirectory(ModelsDir);
        }

        private static Material CreateHelipadMaterial()
        {
            var baseHelipad = AssetDatabase.LoadAssetAtPath<Material>("Assets/YughuesFreeArchitecturalMaterials/Materials/M_YFAM_TilesConcave.mat");
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            string matPath = $"{MaterialsDir}/HelipadFloorMat.mat";

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(litShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = litShader;
            }

            if (baseHelipad != null && baseHelipad.mainTexture != null)
            {
                mat.mainTexture = baseHelipad.mainTexture;
                mat.mainTextureScale = new Vector2(4f, 4f);
            }
            Color darkSlate = new Color(0.32f, 0.36f, 0.42f, 1f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", darkSlate);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", darkSlate);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.35f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateLitMaterial(string path, Color baseColor, float metallic, float smoothness, Color emission)
        {
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(litShader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = litShader;
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            mat.EnableKeyword("_EMISSION");
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emission);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateTrailMaterial()
        {
            string path = $"{MaterialsDir}/TrailMat.mat";
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = sh;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SyncEditorBuildSettings()
        {
            var list = new List<EditorBuildSettingsScene>();
            const string mainScene = "Assets/Scenes/DeadDepths.unity";
            if (File.Exists(mainScene)) list.Add(new EditorBuildSettingsScene(mainScene, true));
            if (File.Exists(ScenePath)) list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }
    }
}
