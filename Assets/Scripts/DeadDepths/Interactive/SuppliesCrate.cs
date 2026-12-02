using System;
using System.Collections.Generic;
using UnityEngine;
using DeadDepths.Audio;
using DeadDepths.Core;
using DeadDepths.PCG;
using DeadDepths.Player;
using DeadDepths.UI;
using UTS.Audio;

namespace DeadDepths.Interactive
{
    [Serializable]
    public struct CrateLootItem
    {
        public string ItemName;
        public int Quantity;
        public bool IsHealing;

        public CrateLootItem(string name, int qty, bool isHealing = false)
        {
            ItemName = name;
            Quantity = qty;
            IsHealing = isHealing;
        }
    }

    /// <summary>
    /// Represents an interactable supplies crate placed inside structures or clusters.
    /// Grants Supply Intel (for 3/3 extraction), heals injured players or stocks the Quick-Belt,
    /// animates a hinged Lid child, and spawns a transient 3D loot preview mesh.
    /// ASD-STE100: This container gives items to the player after opening progress finishes.
    /// </summary>
    public class SuppliesCrate : MonoBehaviour
    {
        #region CONFIG
        [Serializable]
        public class Config
        {
            [Tooltip("Time in seconds to open the crate.")]
            public float OpenDuration = 2.0f;

            [Tooltip("Maximum interaction distance from the player.")]
            public float InteractionDistance = 2.4f;

            [Tooltip("Color of the crate indicator glow.")]
            public Color OutlineColor = new Color(1f, 0.85f, 0.2f, 1f);

            [Tooltip("Heal amount granted per Medkit.")]
            public float MedkitHealAmount = 50f;

            [Tooltip("Heal amount granted per Bandage.")]
            public float BandageHealAmount = 20f;
        }
        #endregion

        [SerializeField] private Config crateConfig = new Config();
        public Config CrateConfig => crateConfig;

        [SerializeField] private GameObject medkitPreviewPrefab;
        [SerializeField] private GameObject bandagePreviewPrefab;
        [SerializeField] private GameObject firstAidKitPreviewPrefab;

        public bool IsOpened { get; private set; } = false;
        public float CurrentProgress { get; private set; } = 0f;
        public bool IsInteracting { get; private set; } = false;

        private List<CrateLootItem> lootContents = new List<CrateLootItem>();
        public IReadOnlyList<CrateLootItem> LootContents => lootContents;
        private Transform interactingPlayer;

        private Transform lidTransform;
        private bool animateLidOpen = false;
        private float lidAnimT = 0f;

        private Transform lootPopupTransform;
        private float lootPopupTimer = 0f;

        public event Action<float> OnProgressUpdated;
        public event Action OnInteractionStarted;
        public event Action OnInteractionCancelled;
        public event Action OnCrateOpened;

        private void Awake()
        {
            ApplyFallbackDefaults();
            lidTransform = transform.Find("Lid");
        }

        private void OnValidate()
        {
            ApplyFallbackDefaults();
        }

        private void ApplyFallbackDefaults()
        {
            if (crateConfig == null) crateConfig = new Config();
            if (crateConfig.OpenDuration <= 0f) crateConfig.OpenDuration = 2.0f;
            if (crateConfig.InteractionDistance <= 0f) crateConfig.InteractionDistance = 2.4f;
            if (crateConfig.MedkitHealAmount <= 0f) crateConfig.MedkitHealAmount = 50f;
            if (crateConfig.BandageHealAmount <= 0f) crateConfig.BandageHealAmount = 20f;
        }

        public void SetLootPreviewPrefabs(GameObject medkit, GameObject bandage, GameObject firstAidKit)
        {
            medkitPreviewPrefab = medkit;
            bandagePreviewPrefab = bandage;
            firstAidKitPreviewPrefab = firstAidKit;
        }

        public void ConfigureLoot(List<CrateLootItem> items)
        {
            lootContents = items ?? new List<CrateLootItem>();
        }

        public void StartInteraction(Transform player)
        {
            if (IsOpened) return;

            interactingPlayer = player;
            IsInteracting = true;
            CurrentProgress = 0f;

            OnInteractionStarted?.Invoke();
        }

        public void UpdateInteraction(float deltaTime)
        {
            if (!IsInteracting || IsOpened) return;

            // Distance check
            if (interactingPlayer == null ||
                Vector3.Distance(transform.position, interactingPlayer.position) > crateConfig.InteractionDistance)
            {
                CancelInteraction();
                return;
            }

            CurrentProgress += deltaTime;
            float ratio = Mathf.Clamp01(CurrentProgress / Mathf.Max(0.1f, crateConfig.OpenDuration));
            OnProgressUpdated?.Invoke(ratio);

            if (CurrentProgress >= crateConfig.OpenDuration)
            {
                CompleteOpen();
            }
        }

        public void CancelInteraction()
        {
            if (!IsInteracting || IsOpened) return;

            IsInteracting = false;
            CurrentProgress = 0f;
            interactingPlayer = null;
            OnInteractionCancelled?.Invoke();
        }

        private void Update()
        {
            if (animateLidOpen && lidTransform != null && lidAnimT < 1f)
            {
                lidAnimT = Mathf.Clamp01(lidAnimT + Time.deltaTime * 4.5f);
                float angle = Mathf.SmoothStep(0f, -65f, lidAnimT);
                lidTransform.localRotation = Quaternion.Euler(angle, 0f, 0f);
            }

            if (lootPopupTransform != null)
            {
                lootPopupTimer += Time.deltaTime;
                lootPopupTransform.position += Vector3.up * (Time.deltaTime * 0.65f);
                lootPopupTransform.Rotate(Vector3.up, 150f * Time.deltaTime, Space.World);
                float scaleFactor = lootPopupTimer < 1.2f ? 1f : Mathf.Clamp01(1f - (lootPopupTimer - 1.2f) / 0.5f);
                lootPopupTransform.localScale = Vector3.one * (0.85f * scaleFactor);
                if (lootPopupTimer >= 1.7f)
                {
                    Destroy(lootPopupTransform.gameObject);
                    lootPopupTransform = null;
                }
            }
        }

        private void CompleteOpen()
        {
            IsInteracting = false;
            IsOpened = true;

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayCue(SfxCue.Creak, transform.position);
                AudioManager.Instance.PlayCue(SfxCue.Pickup, transform.position);
            }

            if (lidTransform == null) lidTransform = transform.Find("Lid");
            if (lidTransform != null)
            {
                if (Application.isPlaying)
                {
                    animateLidOpen = true;
                    lidAnimT = 0f;
                }
                else
                {
                    lidTransform.localRotation = Quaternion.Euler(-65f, 0f, 0f);
                }
            }

            Spawn3DLootPopup();

            // Visually dim opened crate (body + hinged lid)
            var rends = GetComponentsInChildren<Renderer>();
            if (rends != null && rends.Length > 0)
            {
                var pb = new MaterialPropertyBlock();
                foreach (var rend in rends)
                {
                    if (rend == null) continue;
                    rend.GetPropertyBlock(pb);
                    pb.SetColor("_BaseColor", new Color(0.25f, 0.22f, 0.18f));
                    pb.SetColor("_Color", new Color(0.25f, 0.22f, 0.18f));
                    rend.SetPropertyBlock(pb);
                }
            }

            OnCrateOpened?.Invoke();

            DeadDepthsPlayerController playerCtrl = interactingPlayer != null
                ? interactingPlayer.GetComponentInParent<DeadDepthsPlayerController>()
                : DeadDepthsPlayerController.Instance;

            var gm = GameManager.Instance ?? FindAnyObjectByType<GameManager>();
            var notificationMgr = ItemNotificationManager.Instance ?? FindAnyObjectByType<ItemNotificationManager>();

            // Every crate yields 1 Supply Intel toward the 3/3 evacuation requirement
            if (gm != null)
            {
                gm.AddSupplyIntel(1);
            }
            if (notificationMgr != null)
            {
                notificationMgr.PostNotification("Supply Intel", 1);
            }

            // Grant items to Quick-Belt by default; only auto-heal directly when HP is critical (< 50%) or belt stack is full
            if (lootContents != null && lootContents.Count > 0)
            {
                float maxHp = playerCtrl != null ? playerCtrl.MaxHealth : 100f;
                float simulatedHp = playerCtrl != null ? playerCtrl.CurrentHealth : maxHp;
                int maxStack = gm != null && gm.ManagerConfig != null
                    ? Mathf.Max(1, gm.ManagerConfig.MaxBeltStack)
                    : 9;

                float totalAutoHeal = 0f;
                float healResourceUnits = 0f;

                foreach (var item in lootContents)
                {
                    int qty = Mathf.Max(1, item.Quantity);
                    if (notificationMgr != null)
                    {
                        notificationMgr.PostNotification(item.ItemName, qty);
                    }

                    if (item.IsHealing)
                    {
                        bool isMedkit = item.ItemName.IndexOf("Medkit", StringComparison.OrdinalIgnoreCase) >= 0;
                        BeltItemType beltType = isMedkit ? BeltItemType.Medkit : BeltItemType.Bandage;
                        float perUnitHeal = isMedkit ? crateConfig.MedkitHealAmount : crateConfig.BandageHealAmount;
                        float perUnitRes = isMedkit ? 1.0f : 0.5f;

                        bool criticalHp = playerCtrl != null && !playerCtrl.IsDead &&
                                          simulatedHp < maxHp * 0.5f;
                        int currentBelt = gm != null ? gm.GetBeltCount(beltType) : maxStack;
                        bool stackFull = gm == null || currentBelt >= maxStack;

                        if (criticalHp || stackFull)
                        {
                            totalAutoHeal += perUnitHeal * qty;
                            healResourceUnits += perUnitRes * qty;
                            simulatedHp = Mathf.Min(maxHp, simulatedHp + perUnitHeal * qty);
                        }
                        else
                        {
                            int spaceLeft = Mathf.Max(0, maxStack - currentBelt);
                            int toBelt = Mathf.Min(qty, spaceLeft);
                            int overflow = qty - toBelt;

                            if (toBelt > 0)
                            {
                                gm.AddBeltItem(beltType, toBelt);
                            }
                            if (overflow > 0 && playerCtrl != null && !playerCtrl.IsDead && simulatedHp < maxHp - 0.1f)
                            {
                                totalAutoHeal += perUnitHeal * overflow;
                                healResourceUnits += perUnitRes * overflow;
                                simulatedHp = Mathf.Min(maxHp, simulatedHp + perUnitHeal * overflow);
                            }
                        }
                    }
                    else if (gm != null && item.ItemName.IndexOf("Adrenaline", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        gm.AddBeltItem(BeltItemType.Adrenaline, qty);
                    }
                    else if (gm != null && item.ItemName.IndexOf("Ammo", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        gm.AddPistolAmmo(qty);
                    }
                }

                if (totalAutoHeal > 0f && playerCtrl != null && !playerCtrl.IsDead &&
                    playerCtrl.CurrentHealth < playerCtrl.MaxHealth - 0.1f)
                {
                    playerCtrl.Heal(totalAutoHeal);
                    CombatVfxManager.Instance?.PlayHealBurst(playerCtrl.transform.position);
                    DamagePopupManager.Instance?.ShowHeal(playerCtrl.transform.position + Vector3.up * 1.9f, Mathf.RoundToInt(totalAutoHeal));
                    var tracker = PlayerPerformanceTracker.Instance ?? FindAnyObjectByType<PlayerPerformanceTracker>();
                    if (tracker != null && healResourceUnits > 0f)
                    {
                        tracker.RecordResourceConsumed(healResourceUnits);
                    }
                }
            }

            if (gm != null)
            {
                gm.RecordCrateOpened();
            }
        }

        private void Spawn3DLootPopup()
        {
            if (!Application.isPlaying) return;

            GameObject prefab = null;
            if (lootContents != null)
            {
                foreach (var item in lootContents)
                {
                    if (item.ItemName.IndexOf("Medkit", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        prefab = medkitPreviewPrefab != null ? medkitPreviewPrefab : firstAidKitPreviewPrefab;
                        break;
                    }
                    if (item.ItemName.IndexOf("Bandage", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        prefab = bandagePreviewPrefab;
                        break;
                    }
                }
            }

            if (prefab == null)
            {
                if (firstAidKitPreviewPrefab != null) prefab = firstAidKitPreviewPrefab;
                else if (medkitPreviewPrefab != null) prefab = medkitPreviewPrefab;
                else prefab = bandagePreviewPrefab;
            }
            if (prefab == null) return;

            GameObject popup = Instantiate(prefab, transform.position + Vector3.up * 0.85f, Quaternion.identity);
            popup.name = "CrateLootPopup";
            if (WorldGenerator.Instance != null && WorldGenerator.Instance.WorldRoot != null)
            {
                popup.transform.SetParent(WorldGenerator.Instance.WorldRoot, true);
            }
            foreach (var pickup in popup.GetComponentsInChildren<UTS.Inventory.ScavengeItemPickup>(true))
            {
                DestroyImmediate(pickup);
            }
            foreach (var c in popup.GetComponentsInChildren<Collider>(true))
            {
                Destroy(c);
            }
            lootPopupTransform = popup.transform;
            lootPopupTimer = 0f;
        }

        private void OnDestroy()
        {
            if (lootPopupTransform != null)
            {
                if (Application.isPlaying) Destroy(lootPopupTransform.gameObject);
                else DestroyImmediate(lootPopupTransform.gameObject);
                lootPopupTransform = null;
            }
        }
    }
}
