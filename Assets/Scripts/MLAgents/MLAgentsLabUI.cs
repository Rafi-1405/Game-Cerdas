using DeadDepths.Audio;
using DeadDepths.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UTS.Audio;

namespace DeadDepths.MLAgentsLab
{
    /// <summary>
    /// Interactive uGUI HUD for the MLAgents_MoveToTarget scene.
    /// Provides 1-click mode switching (Heuristic / Model A Baseline / Model B Modified),
    /// 1 vs 4 arena toggle, live 5-observation & 2-action telemetry, episode outcome badge,
    /// and a clean Back to Main Menu button.
    /// </summary>
    public class MLAgentsLabUI : MonoBehaviour
    {
        [SerializeField] private MLAgentsLabController controller;

        private Canvas canvas;
        private TMP_FontAsset defaultFont;

        private Image heuristicBtnBg;
        private Image baselineBtnBg;
        private Image modifiedBtnBg;
        private TMP_Text arenaToggleLabel;

        private TMP_Text configText;
        private TMP_Text observationsText;
        private TMP_Text actionsText;
        private TMP_Text statsText;
        private Image outcomeBadgeBg;
        private TMP_Text outcomeBadgeText;
        private TMP_Text controlsHintText;

        private readonly Color btnNormal = new Color(0.12f, 0.16f, 0.22f, 0.95f);
        private readonly Color btnActive = new Color(0.16f, 0.50f, 0.34f, 1f);
        private readonly Color btnDisabled = new Color(0.10f, 0.11f, 0.14f, 0.65f);

        private void Awake()
        {
            if (controller == null)
            {
                controller = FindAnyObjectByType<MLAgentsLabController>();
            }
        }

        private void Start()
        {
            if (controller != null && (controller.IsTrainingSession || controller.IsEvaluationSession))
            {
                gameObject.SetActive(false);
                return;
            }

            BuildUI();
        }

        private void OnDestroy()
        {
            if (DeadDepthsUIRoot.Instance == null)
            {
                DeadDepthsUIArtFactory.DisposeAll();
            }
        }

        private void Update()
        {
            if (controller == null || canvas == null) return;
            RefreshHUD();
        }

        private void BuildUI()
        {
            DeadDepthsUIArtFactory.EnsureInitialized();
            DeadDepthsUIRoot.EnsureInputSystemEventSystem();

            defaultFont = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            if (defaultFont == null && TMP_Settings.instance != null)
            {
                defaultFont = TMP_Settings.defaultFontAsset;
            }

            GameObject canvasGo = new GameObject("MLAgentsLab_Canvas");
            canvasGo.transform.SetParent(transform, false);
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();
            var rootRt = canvasGo.GetComponent<RectTransform>();

            // Left Control Panel
            var leftCard = CreatePanel(rootRt, "LeftControlPanel",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(28f, -28f), new Vector2(390f, 520f),
                new Color(0.06f, 0.08f, 0.12f, 0.88f));

            CreateText(leftCard, "HeaderTag", "PRAKTIKUM 14 // REINFORCEMENT LEARNING", 13f, FontStyles.Bold,
                new Color(0.36f, 0.88f, 0.58f), TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -18f), new Vector2(-36f, 22f));

            CreateText(leftCard, "HeaderTitle", "ML-AGENTS LAB (PPO)", 26f, FontStyles.Bold,
                new Color(0.95f, 0.97f, 1f), TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -44f), new Vector2(-36f, 36f));

            float y = -98f;
            var b1 = CreateButton(leftCard, "BtnHeuristic", "[1] HEURISTIC ONLY (WASD)", 15f,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(346f, 46f), btnNormal,
                () => controller?.SetMode(MLAgentsLabController.LabMode.Heuristic), out _);
            heuristicBtnBg = b1.GetComponent<Image>();
            y -= 56f;

            var b2 = CreateButton(leftCard, "BtnBaseline", "[2] INFERENCE: MODEL A (-0.001)", 15f,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(346f, 46f), btnNormal,
                () => controller?.SetMode(MLAgentsLabController.LabMode.InferenceBaseline), out _);
            baselineBtnBg = b2.GetComponent<Image>();
            y -= 56f;

            var b3 = CreateButton(leftCard, "BtnModified", "[3] INFERENCE: MODEL B (-0.005)", 15f,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(346f, 46f), btnNormal,
                () => controller?.SetMode(MLAgentsLabController.LabMode.InferenceModified), out _);
            modifiedBtnBg = b3.GetComponent<Image>();
            y -= 66f;

            CreateButton(leftCard, "BtnReset", "[R] RESET EPISODE", 14.5f,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(346f, 42f),
                new Color(0.18f, 0.24f, 0.34f, 0.95f),
                () => controller?.ForceResetEpisodes(), out _);
            y -= 52f;

            CreateButton(leftCard, "BtnToggleArena", "[V] VIEW: 1 ARENA", 14.5f,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(346f, 42f),
                new Color(0.18f, 0.24f, 0.34f, 0.95f),
                () => controller?.ToggleArenaView(), out arenaToggleLabel);
            y -= 64f;

            CreateButton(leftCard, "BtnBackToMenu", "BACK TO MAIN MENU", 16f,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(346f, 48f),
                new Color(0.36f, 0.14f, 0.16f, 0.96f),
                () => controller?.ReturnToMainMenu(), out _);

            controlsHintText = CreateText(leftCard, "HintText",
                "Controls: [W/A/S/D] or Arrows in Heuristic | [1/2/3] Mode | [R] Reset | [V] 1/4 Arenas",
                12.5f, FontStyles.Normal, new Color(0.68f, 0.74f, 0.82f), TextAlignmentOptions.TopLeft,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 14f), new Vector2(-36f, 42f));

            // Right Telemetry Panel
            var rightCard = CreatePanel(rootRt, "RightTelemetryPanel",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-28f, -28f), new Vector2(430f, 468f),
                new Color(0.06f, 0.08f, 0.12f, 0.88f));

            CreateText(rightCard, "InspTitle", "LIVE RL AGENT INSPECTOR", 20f, FontStyles.Bold,
                new Color(0.36f, 0.88f, 0.58f), TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -18f), new Vector2(-36f, 28f));

            configText = CreateText(rightCard, "ConfigText",
                "Behavior: MoveToTarget | MaxStep: 500 | Period: 5",
                13.5f, FontStyles.Normal, new Color(0.76f, 0.82f, 0.90f), TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -50f), new Vector2(-36f, 40f));

            observationsText = CreateText(rightCard, "ObsText", "", 14.5f, FontStyles.Normal,
                new Color(0.90f, 0.94f, 1f), TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -96f), new Vector2(-36f, 128f));

            actionsText = CreateText(rightCard, "ActText", "", 14.5f, FontStyles.Normal,
                new Color(1f, 0.88f, 0.45f), TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -228f), new Vector2(-36f, 64f));

            statsText = CreateText(rightCard, "StatsText", "", 14.5f, FontStyles.Normal,
                new Color(0.84f, 0.90f, 0.96f), TextAlignmentOptions.TopLeft,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -298f), new Vector2(-36f, 102f));

            outcomeBadgeBg = CreatePanel(rightCard, "OutcomeBadge",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 16f), new Vector2(394f, 40f),
                new Color(0.14f, 0.18f, 0.24f, 0.95f)).GetComponent<Image>();

            outcomeBadgeText = CreateText(outcomeBadgeBg.rectTransform, "BadgeLabel", "WAITING FOR EPISODE...",
                14.5f, FontStyles.Bold, Color.white, TextAlignmentOptions.Center,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        }

        private void RefreshHUD()
        {
            if (heuristicBtnBg != null)
                heuristicBtnBg.color = controller.CurrentMode == MLAgentsLabController.LabMode.Heuristic ? btnActive : btnNormal;
            if (baselineBtnBg != null)
            {
                baselineBtnBg.color = !controller.HasBaselineModel
                    ? btnDisabled
                    : (controller.CurrentMode == MLAgentsLabController.LabMode.InferenceBaseline ? btnActive : btnNormal);
            }
            if (modifiedBtnBg != null)
            {
                modifiedBtnBg.color = !controller.HasModifiedModel
                    ? btnDisabled
                    : (controller.CurrentMode == MLAgentsLabController.LabMode.InferenceModified ? btnActive : btnNormal);
            }

            if (arenaToggleLabel != null)
            {
                arenaToggleLabel.text = controller.IsFourArenaView ? "[V] VIEW: 4 ARENAS (2x2)" : "[V] VIEW: 1 ARENA";
            }

            var primary = controller.PrimaryAgent;
            if (primary == null) return;

            string modeName = controller.CurrentMode switch
            {
                MLAgentsLabController.LabMode.Heuristic => "HeuristicOnly (Keyboard)",
                MLAgentsLabController.LabMode.InferenceBaseline => "InferenceOnly (Model A)",
                MLAgentsLabController.LabMode.InferenceModified => "InferenceOnly (Model B)",
                _ => "Default"
            };

            if (configText != null)
            {
                configText.text = $"Mode: <b>{modeName}</b>\nBehavior: MoveToTarget | MaxStep: {primary.MaxStep} | Penalty: {primary.StepPenalty:F3}";
            }

            if (observationsText != null)
            {
                observationsText.text =
                    "<b>5 OBSERVATIONS (VectorSensor)</b>\n" +
                    $"  [0] Dir Target X : {primary.CurrentDirX:+0.000;-0.000; 0.000}\n" +
                    $"  [1] Dir Target Z : {primary.CurrentDirZ:+0.000;-0.000; 0.000}\n" +
                    $"  [2] Norm Dist    : {primary.CurrentNormalizedDist:0.000}\n" +
                    $"  [3] Agent Vel X  : {primary.CurrentVelX:+0.000;-0.000; 0.000}\n" +
                    $"  [4] Agent Vel Z  : {primary.CurrentVelZ:+0.000;-0.000; 0.000}";
            }

            if (actionsText != null)
            {
                actionsText.text =
                    "<b>2 CONTINUOUS ACTIONS [-1..+1]</b>\n" +
                    $"  Move X: {primary.LastActionX:+0.000;-0.000; 0.000}   |   Move Z: {primary.LastActionZ:+0.000;-0.000; 0.000}";
            }

            if (statsText != null)
            {
                statsText.text =
                    "<b>SESSION METRICS</b>\n" +
                    $"  Step: {primary.LiveStepCount}/{primary.MaxStep}   |   Live Reward: {primary.LiveCumulativeReward:+0.000;-0.000; 0.000}\n" +
                    $"  Episodes: {controller.TotalEpisodes} (Win: {controller.SuccessCount} / Fall: {controller.FallCount} / T/O: {controller.TimeoutCount})\n" +
                    $"  Success Rate: <b>{controller.SuccessRatePercent:F1}%</b>   |   Avg Steps: {controller.AverageSuccessSteps:F1}";
            }

            if (outcomeBadgeBg != null && outcomeBadgeText != null)
            {
                switch (controller.LastOutcome)
                {
                    case MoveToTargetAgent.EpisodeOutcome.ReachedTarget:
                        outcomeBadgeBg.color = new Color(0.14f, 0.56f, 0.30f, 0.96f);
                        outcomeBadgeText.text = $"LAST: +1.0 TARGET REACHED ({controller.LastSteps} steps, R={controller.LastReward:F3})";
                        break;
                    case MoveToTargetAgent.EpisodeOutcome.FellOff:
                        outcomeBadgeBg.color = new Color(0.68f, 0.16f, 0.18f, 0.96f);
                        outcomeBadgeText.text = $"LAST: -1.0 FELL OFF PLATFORM ({controller.LastSteps} steps)";
                        break;
                    case MoveToTargetAgent.EpisodeOutcome.MaxStepTimeout:
                        outcomeBadgeBg.color = new Color(0.58f, 0.42f, 0.12f, 0.96f);
                        outcomeBadgeText.text = $"LAST: MAX STEP TIMEOUT (R={controller.LastReward:F3})";
                        break;
                    default:
                        outcomeBadgeBg.color = new Color(0.14f, 0.18f, 0.24f, 0.95f);
                        outcomeBadgeText.text = "ACTIVE EPISODE IN PROGRESS...";
                        break;
                }
            }
        }

        private RectTransform CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 pivot, Vector2 anchoredPos, Vector2 size, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            var img = go.AddComponent<Image>();
            img.sprite = DeadDepthsUIArtFactory.ChamferedCardSprite;
            img.type = DeadDepthsUIArtFactory.ChamferedCardSprite != null ? Image.Type.Sliced : Image.Type.Simple;
            img.color = color;
            img.raycastTarget = false;
            return rt;
        }

        private TMP_Text CreateText(Transform parent, string name, string text, float fontSize, FontStyles style,
            Color color, TextAlignmentOptions align, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 anchoredPos, Vector2 size)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            var tmp = go.AddComponent<TextMeshProUGUI>();
            if (defaultFont != null) tmp.font = defaultFont;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            return tmp;
        }

        private Button CreateButton(Transform parent, string name, string label, float fontSize,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 size,
            Color normalColor, UnityEngine.Events.UnityAction onClick, out TMP_Text labelTmp)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            var img = go.AddComponent<Image>();
            img.sprite = DeadDepthsUIArtFactory.ChamferedCardSprite;
            img.type = DeadDepthsUIArtFactory.ChamferedCardSprite != null ? Image.Type.Sliced : Image.Type.Simple;
            img.color = normalColor;
            img.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.targetGraphic = img;
            btn.onClick.AddListener(() =>
            {
                if (UnityEngine.EventSystems.EventSystem.current != null)
                {
                    UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
                }
                AudioManager.Instance?.PlayCue(SfxCue.UI);
                onClick?.Invoke();
            });

            labelTmp = CreateText(rt, "Label", label, fontSize, FontStyles.Bold,
                new Color(0.95f, 0.97f, 1f), TextAlignmentOptions.Center,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            return btn;
        }
    }
}
