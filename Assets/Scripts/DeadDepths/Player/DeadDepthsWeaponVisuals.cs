using System.Collections.Generic;
using UnityEngine;
using DeadDepths.PCG;

namespace DeadDepths.Player
{
    public enum WeaponType
    {
        Machete = 0,
        Pistol = 1
    }

    /// <summary>
    /// Builds and manages procedural 3D Machete and Tactical Pistol meshes,
    /// RightHand / Hip Holster mounting, slide blowback recoil, muzzle flash light, and slash trail.
    /// </summary>
    [DisallowMultipleComponent]
    public class DeadDepthsWeaponVisuals : MonoBehaviour
    {
        [SerializeField] private Shader bundledLitShader;
        [SerializeField] private Shader bundledUnlitShader;

        public WeaponType ActiveWeapon { get; private set; } = WeaponType.Machete;
        public Transform MacheteTransform => macheteRoot;
        public Transform PistolTransform => pistolRoot;
        public Transform MuzzlePoint => muzzlePoint;
        public bool IsBuilt => isBuilt;

        public bool IsMacheteHolstered => macheteRoot != null && hipsBone != null && macheteRoot.parent == hipsBone;
        public bool IsPistolHolstered => pistolRoot != null && hipsBone != null && pistolRoot.parent == hipsBone;

        private Animator animator;
        private Transform rightHandBone;
        private Transform hipsBone;

        private Transform macheteRoot;
        private Transform pistolRoot;
        private Transform pistolSlide;
        private Transform muzzlePoint;
        private Light muzzleFlashLight;
        private TrailRenderer slashTrail;

        private bool isBuilt = false;
        private float slideRecoilZ = 0f;
        private float muzzleFlashTimer = 0f;
        private Vector3 slideBaseLocalPos;

        private readonly List<Object> createdAssets = new List<Object>();
        private Material bladeMat, gripMat, guardMat, polymerMat, slideMat, sightMat, trailMat;

        private void Awake()
        {
            EnsureBuilt();
            SetActiveWeapon(ActiveWeapon);
        }

        private void OnDestroy()
        {
            for (int i = 0; i < createdAssets.Count; i++)
            {
                if (createdAssets[i] != null)
                {
                    if (Application.isPlaying) Destroy(createdAssets[i]);
                    else DestroyImmediate(createdAssets[i]);
                }
            }
            createdAssets.Clear();
        }

        public void EnsureBuilt()
        {
            if (isBuilt && macheteRoot != null && pistolRoot != null) return;

            animator = GetComponentInChildren<Animator>();
            if (animator != null && animator.isHuman)
            {
                rightHandBone = animator.GetBoneTransform(HumanBodyBones.RightHand);
                hipsBone = animator.GetBoneTransform(HumanBodyBones.Hips);
            }

            if (rightHandBone == null) rightHandBone = transform;
            if (hipsBone == null) hipsBone = transform;

            CreateMaterials();
            BuildMacheteModel();
            BuildPistolModel();

            isBuilt = true;
            SetActiveWeapon(ActiveWeapon);
        }

        private void CreateMaterials()
        {
            Shader lit = bundledLitShader != null
                ? bundledLitShader
                : (Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            Shader unlit = bundledUnlitShader != null
                ? bundledUnlitShader
                : (Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? lit);

            bladeMat = MakeLitMat(lit, new Color(0.76f, 0.80f, 0.85f), 0.85f, 0.72f);
            gripMat = MakeLitMat(lit, new Color(0.18f, 0.11f, 0.08f), 0.08f, 0.25f);
            guardMat = MakeLitMat(lit, new Color(0.24f, 0.26f, 0.30f), 0.75f, 0.55f);

            polymerMat = MakeLitMat(lit, new Color(0.10f, 0.11f, 0.13f), 0.12f, 0.32f);
            slideMat = MakeLitMat(lit, new Color(0.24f, 0.27f, 0.32f), 0.80f, 0.65f);
            sightMat = MakeLitMat(lit, new Color(0.25f, 0.98f, 0.45f), 0.1f, 0.4f);
            if (sightMat != null && sightMat.HasProperty("_EmissionColor"))
            {
                sightMat.EnableKeyword("_EMISSION");
                sightMat.SetColor("_EmissionColor", new Color(0.20f, 0.95f, 0.40f) * 1.4f);
            }

            if (unlit != null)
            {
                trailMat = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                trailMat.color = new Color(0.92f, 0.96f, 1f, 0.85f);
                createdAssets.Add(trailMat);
            }
        }

        private Material MakeLitMat(Shader shader, Color col, float metallic, float smoothness)
        {
            if (shader == null) return null;
            Material m = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            m.color = col;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            createdAssets.Add(m);
            return m;
        }

        private void BuildMacheteModel()
        {
            if (macheteRoot != null) return;

            GameObject root = new GameObject("Weapon_Machete");
            macheteRoot = root.transform;

            // Ergonomic handle centered at grip origin
            CreatePartPrimitive(PrimitiveType.Cube, "Handle", macheteRoot,
                new Vector3(0f, -0.002f, -0.01f), Vector3.zero, new Vector3(0.028f, 0.036f, 0.14f), gripMat);

            // Steel pommel cap
            CreatePartPrimitive(PrimitiveType.Cube, "Pommel", macheteRoot,
                new Vector3(0f, -0.004f, -0.082f), Vector3.zero, new Vector3(0.032f, 0.042f, 0.022f), guardMat);

            // Handguard
            CreatePartPrimitive(PrimitiveType.Cube, "Handguard", macheteRoot,
                new Vector3(0f, -0.005f, 0.068f), Vector3.zero, new Vector3(0.038f, 0.065f, 0.018f), guardMat);

            // Procedural clip-point blade (~0.52m, total machete ~0.68m)
            GameObject bladeGo = new GameObject("MacheteBlade");
            bladeGo.transform.SetParent(macheteRoot, false);
            bladeGo.transform.localPosition = new Vector3(0f, 0f, 0.075f);
            bladeGo.transform.localRotation = Quaternion.identity;

            Mesh bladeMesh = ProceduralGeometry.CreateMacheteBladeMesh(0.52f);
            bladeMesh.hideFlags = HideFlags.HideAndDontSave;
            createdAssets.Add(bladeMesh);

            var mf = bladeGo.AddComponent<MeshFilter>();
            mf.sharedMesh = bladeMesh;
            var mr = bladeGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = bladeMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

            // Slash Trail attached near blade belly tip
            GameObject trailGo = new GameObject("MacheteSlashTrail");
            trailGo.transform.SetParent(macheteRoot, false);
            trailGo.transform.localPosition = new Vector3(0f, -0.01f, 0.56f);
            slashTrail = trailGo.AddComponent<TrailRenderer>();
            slashTrail.time = 0.14f;
            slashTrail.minVertexDistance = 0.04f;
            slashTrail.startWidth = 0.16f;
            slashTrail.endWidth = 0.01f;
            slashTrail.sharedMaterial = trailMat;
            slashTrail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            slashTrail.receiveShadows = false;
            slashTrail.emitting = false;
            SetSlashTrailColors(false);
        }

        private void BuildPistolModel()
        {
            if (pistolRoot != null) return;

            GameObject root = new GameObject("Weapon_Pistol");
            pistolRoot = root.transform;

            // Polymer grip angled -14 deg
            CreatePartPrimitive(PrimitiveType.Cube, "PistolGrip", pistolRoot,
                new Vector3(0f, -0.042f, -0.018f), new Vector3(-14f, 0f, 0f), new Vector3(0.028f, 0.095f, 0.042f), polymerMat);

            // Lower frame + underbarrel rail
            CreatePartPrimitive(PrimitiveType.Cube, "PistolFrame", pistolRoot,
                new Vector3(0f, 0.008f, 0.068f), Vector3.zero, new Vector3(0.026f, 0.022f, 0.185f), polymerMat);

            // Trigger guard
            CreatePartPrimitive(PrimitiveType.Cube, "TriggerGuardBottom", pistolRoot,
                new Vector3(0f, -0.018f, 0.032f), Vector3.zero, new Vector3(0.014f, 0.008f, 0.048f), polymerMat);
            CreatePartPrimitive(PrimitiveType.Cube, "TriggerGuardFront", pistolRoot,
                new Vector3(0f, -0.004f, 0.055f), new Vector3(-12f, 0f, 0f), new Vector3(0.014f, 0.032f, 0.008f), polymerMat);

            // Gunmetal upper slide (moves backward on shot)
            GameObject slideGo = CreatePartPrimitive(PrimitiveType.Cube, "PistolSlide", pistolRoot,
                new Vector3(0f, 0.030f, 0.072f), Vector3.zero, new Vector3(0.028f, 0.028f, 0.205f), slideMat);
            pistolSlide = slideGo.transform;
            slideBaseLocalPos = pistolSlide.localPosition;

            // Green tactical front sight dot on top of slide
            CreatePartPrimitive(PrimitiveType.Cube, "FrontSight", pistolSlide,
                new Vector3(0f, 0.58f, 0.45f), Vector3.zero, new Vector3(0.22f, 0.25f, 0.06f), sightMat);

            // Muzzle point + brief flash PointLight
            GameObject muzzleGo = new GameObject("MuzzlePoint");
            muzzleGo.transform.SetParent(pistolRoot, false);
            muzzleGo.transform.localPosition = new Vector3(0f, 0.030f, 0.185f);
            muzzlePoint = muzzleGo.transform;

            muzzleFlashLight = muzzleGo.AddComponent<Light>();
            muzzleFlashLight.type = LightType.Point;
            muzzleFlashLight.color = new Color(1.0f, 0.78f, 0.38f);
            muzzleFlashLight.range = 6.5f;
            muzzleFlashLight.intensity = 0f;
            muzzleFlashLight.enabled = false;
            muzzleFlashLight.shadows = LightShadows.None;
        }

        private static GameObject CreatePartPrimitive(PrimitiveType type, string partName, Transform parent,
            Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = partName;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;

            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }

            var rend = go.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
            }
            return go;
        }

        public void SetActiveWeapon(WeaponType weapon)
        {
            ActiveWeapon = weapon;
            EnsureBuilt();

            bool usingCustomBones = (animator != null && animator.isHuman && rightHandBone != transform && hipsBone != transform);

            if (macheteRoot != null)
            {
                if (weapon == WeaponType.Machete)
                {
                    macheteRoot.SetParent(rightHandBone, false);
                    if (usingCustomBones)
                    {
                        macheteRoot.localPosition = new Vector3(0.01f, 0.08f, 0.02f);
                        macheteRoot.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                    }
                    else
                    {
                        macheteRoot.localPosition = new Vector3(0.28f, 1.05f, 0.35f);
                        macheteRoot.localRotation = Quaternion.identity;
                    }
                }
                else
                {
                    macheteRoot.SetParent(hipsBone, false);
                    if (usingCustomBones)
                    {
                        macheteRoot.localPosition = new Vector3(-0.19f, -0.02f, -0.05f);
                        macheteRoot.localRotation = Quaternion.Euler(115f, 18f, 8f);
                    }
                    else
                    {
                        macheteRoot.localPosition = new Vector3(-0.22f, 0.88f, -0.05f);
                        macheteRoot.localRotation = Quaternion.Euler(115f, 18f, 8f);
                    }
                }
            }

            if (pistolRoot != null)
            {
                if (weapon == WeaponType.Pistol)
                {
                    pistolRoot.SetParent(rightHandBone, false);
                    if (usingCustomBones)
                    {
                        pistolRoot.localPosition = new Vector3(0.01f, 0.08f, 0.025f);
                        pistolRoot.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                    }
                    else
                    {
                        pistolRoot.localPosition = new Vector3(0.22f, 1.32f, 0.38f);
                        pistolRoot.localRotation = Quaternion.identity;
                    }
                }
                else
                {
                    pistolRoot.SetParent(hipsBone, false);
                    if (usingCustomBones)
                    {
                        pistolRoot.localPosition = new Vector3(0.18f, -0.01f, 0.02f);
                        pistolRoot.localRotation = Quaternion.Euler(85f, -6f, 0f);
                    }
                    else
                    {
                        pistolRoot.localPosition = new Vector3(0.20f, 0.90f, 0.02f);
                        pistolRoot.localRotation = Quaternion.Euler(85f, -6f, 0f);
                    }
                }
            }

            SetSlashTrailActive(false);
        }

        public void TriggerPistolShotVisuals()
        {
            EnsureBuilt();
            slideRecoilZ = -0.045f;
            muzzleFlashTimer = 0.045f;
            if (muzzleFlashLight != null)
            {
                muzzleFlashLight.enabled = true;
                muzzleFlashLight.intensity = 7.5f;
            }
        }

        public void SetSlashTrailActive(bool active, bool isCritOrFinisher = false)
        {
            if (slashTrail == null) return;
            if (active) SetSlashTrailColors(isCritOrFinisher);
            slashTrail.emitting = active;
        }

        private void SetSlashTrailColors(bool isCritOrFinisher)
        {
            if (slashTrail == null) return;
            if (isCritOrFinisher)
            {
                slashTrail.startColor = new Color(1.0f, 0.78f, 0.25f, 0.92f);
                slashTrail.endColor = new Color(1.0f, 0.25f, 0.15f, 0.0f);
            }
            else
            {
                slashTrail.startColor = new Color(0.92f, 0.96f, 1.0f, 0.85f);
                slashTrail.endColor = new Color(0.55f, 0.72f, 0.95f, 0.0f);
            }
        }

        private void Update()
        {
            if (pistolSlide != null)
            {
                if (Mathf.Abs(slideRecoilZ) > 0.0002f)
                {
                    slideRecoilZ = Mathf.MoveTowards(slideRecoilZ, 0f, Time.deltaTime * 0.45f);
                }
                pistolSlide.localPosition = slideBaseLocalPos + new Vector3(0f, 0f, slideRecoilZ);
            }

            if (muzzleFlashLight != null && muzzleFlashTimer > 0f)
            {
                muzzleFlashTimer -= Time.deltaTime;
                if (muzzleFlashTimer <= 0f)
                {
                    muzzleFlashLight.intensity = 0f;
                    muzzleFlashLight.enabled = false;
                }
            }
        }
    }
}
