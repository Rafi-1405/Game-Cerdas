using UnityEngine;
using DeadDepths.Core;

namespace DeadDepths.Player
{
    /// <summary>
    /// Renders a dynamic Project Zomboid-style ground reticle (shrinking as Pistol aim stabilizes,
    /// blooming on recoil/movement), weapon-range-clamped sightline, and Aim Outline target lock ring.
    /// </summary>
    public class DeadDepthsAimReticle : MonoBehaviour
    {
        [SerializeField] private Shader bundledLineShader;
        private DeadDepthsPlayerController player;
        private LineRenderer ringRenderer;
        private LineRenderer lineRenderer;
        private LineRenderer targetRingRenderer;
        private Material reticleMat;
        private const int RingSegments = 28;

        private void Awake()
        {
            player = GetComponent<DeadDepthsPlayerController>();
            CreateRenderers();
        }

        private void OnDestroy()
        {
            if (reticleMat != null)
            {
                if (Application.isPlaying) Destroy(reticleMat);
                else DestroyImmediate(reticleMat);
                reticleMat = null;
            }
        }

        private void CreateRenderers()
        {
            if (ringRenderer != null && lineRenderer != null && targetRingRenderer != null) return;

            Shader s = bundledLineShader != null
                ? bundledLineShader
                : (Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Lit"));
            if (reticleMat == null && s != null)
            {
                reticleMat = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
            }

            ringRenderer = EnsureLineRenderer("AimReticleRing", true, RingSegments, 0.055f, 0.055f);
            lineRenderer = EnsureLineRenderer("AimSightLine", false, 2, 0.03f, 0.015f);
            targetRingRenderer = EnsureLineRenderer("AimTargetRing", true, RingSegments, 0.065f, 0.065f);
        }

        private LineRenderer EnsureLineRenderer(string childName, bool loop, int count, float startW, float endW)
        {
            Transform existing = transform.Find(childName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null) go.transform.SetParent(transform, false);
            var lr = go.GetComponent<LineRenderer>();
            if (lr == null) lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = loop;
            lr.positionCount = count;
            lr.startWidth = startW;
            lr.endWidth = endW;
            lr.sharedMaterial = reticleMat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.enabled = false;
            return lr;
        }

        private void LateUpdate()
        {
            if (player == null) player = GetComponent<DeadDepthsPlayerController>();
            if (ringRenderer == null || lineRenderer == null || targetRingRenderer == null) return;

            bool show = player != null &&
                        player.IsAiming &&
                        !player.IsDead &&
                        Time.timeScale > 0f &&
                        (GameManager.Instance == null || !GameManager.Instance.IsInMainMenu);

            ringRenderer.enabled = show;
            lineRenderer.enabled = show;
            if (!show)
            {
                targetRingRenderer.enabled = false;
                return;
            }

            Vector3 playerPos = player.transform.position;
            Vector3 aimFlat = new Vector3(player.LastValidAimPoint.x, playerPos.y + 0.06f, player.LastValidAimPoint.z);
            Vector3 playerFlat = new Vector3(playerPos.x, playerPos.y + 0.06f, playerPos.z);
            Vector3 toAim = aimFlat - playerFlat;
            float cursorDist = toAim.magnitude;
            Vector3 aimDir = cursorDist > 0.001f ? toAim / cursorDist : player.transform.forward;

            bool isPistol = player.ActiveWeapon == WeaponType.Pistol;
            float maxWeaponRange = isPistol ? player.PlayerConfig.PistolRange : player.PlayerConfig.MacheteRange;
            float clampedDist = Mathf.Min(cursorDist, maxWeaponRange);
            Vector3 clampedAimGround = playerFlat + aimDir * clampedDist;

            float radius;
            Color reticleCol;
            if (isPistol)
            {
                float spreadNorm = Mathf.Clamp01(player.CurrentPistolSpreadDeg / 6.0f);
                radius = Mathf.Lerp(0.18f, 0.68f, spreadNorm);

                bool noAmmo = GameManager.Instance != null && GameManager.Instance.PistolMagAmmo <= 0;
                if (noAmmo)
                    reticleCol = new Color(0.95f, 0.25f, 0.22f, 0.88f);
                else if (player.AimStabilizeRatio > 0.85f)
                    reticleCol = new Color(0.32f, 0.96f, 0.58f, 0.92f);
                else
                    reticleCol = new Color(0.95f, 0.82f, 0.35f, 0.85f);
            }
            else
            {
                radius = 0.40f + Mathf.Sin(Time.unscaledTime * 5f) * 0.03f;
                reticleCol = new Color(0.95f, 0.82f, 0.35f, 0.85f);
            }

            ringRenderer.startColor = reticleCol;
            ringRenderer.endColor = reticleCol;
            for (int i = 0; i < RingSegments; i++)
            {
                float a = (i / (float)RingSegments) * Mathf.PI * 2f;
                ringRenderer.SetPosition(i, clampedAimGround + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }

            Vector3 startPos = playerPos + Vector3.up * 0.9f + aimDir * 0.45f;
            lineRenderer.startColor = new Color(reticleCol.r, reticleCol.g, reticleCol.b, 0.55f);
            lineRenderer.endColor = new Color(reticleCol.r, reticleCol.g, reticleCol.b, 0.15f);
            lineRenderer.SetPosition(0, startPos);
            lineRenderer.SetPosition(1, clampedAimGround);

            var targetZombie = player.CurrentAimedZombie;
            bool showTargetRing = targetZombie != null && !targetZombie.IsDead;
            targetRingRenderer.enabled = showTargetRing;
            if (showTargetRing)
            {
                Vector3 zPos = new Vector3(targetZombie.transform.position.x, targetZombie.transform.position.y + 0.08f, targetZombie.transform.position.z);
                float zRad = (targetZombie.Archetype == AI.ZombieArchetype.Charger ? 0.82f : 0.58f) + Mathf.Sin(Time.unscaledTime * 8f) * 0.04f;
                Color lockCol = new Color(1.0f, 0.55f, 0.16f, 0.95f);
                targetRingRenderer.startColor = lockCol;
                targetRingRenderer.endColor = lockCol;
                for (int i = 0; i < RingSegments; i++)
                {
                    float a = (i / (float)RingSegments) * Mathf.PI * 2f;
                    targetRingRenderer.SetPosition(i, zPos + new Vector3(Mathf.Cos(a) * zRad, 0f, Mathf.Sin(a) * zRad));
                }
            }
        }
    }
}
