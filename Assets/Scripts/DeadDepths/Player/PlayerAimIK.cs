using UnityEngine;

namespace DeadDepths.Player
{
    /// <summary>
    /// Drives Project Zomboid-inspired procedural IK for:
    /// - Pistol: 2-handed aim pose, recoil kickback + pitch, and reload dip to hip mag pouch
    /// - Machete: 3-combo procedural slash arcs (forehand, backhand, diagonal cleave) + upper-chest torso twist + slash trail
    /// Attached to PlayerModel (Animator with m_IKPass = 1). Never triggers Punching.fbx.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class PlayerAimIK : MonoBehaviour
    {
        private Animator animator;
        private DeadDepthsPlayerController player;
        private DeadDepthsWeaponVisuals weaponVisuals;

        private float lookAtWeight = 0f;
        private float pistolIkWeight = 0f;
        private float macheteIkWeight = 0f;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            if (animator != null)
            {
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
            player = GetComponentInParent<DeadDepthsPlayerController>();
            weaponVisuals = GetComponentInParent<DeadDepthsWeaponVisuals>();
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (animator == null) animator = GetComponent<Animator>();
            if (player == null) player = GetComponentInParent<DeadDepthsPlayerController>();
            if (weaponVisuals == null) weaponVisuals = GetComponentInParent<DeadDepthsWeaponVisuals>();
            if (animator == null || player == null) return;

            if (player.IsDead || player.IsDodging || Time.timeScale <= 0f)
            {
                lookAtWeight = 0f;
                pistolIkWeight = 0f;
                macheteIkWeight = 0f;
                ZeroAllIK();
                weaponVisuals?.SetSlashTrailActive(false);
                return;
            }

            // 1. Upper-body & head look-at toward cursor aim point
            bool wantsLookAt = player.IsAiming ||
                               (player.ActiveWeapon == WeaponType.Pistol && (player.IsPistolHipFirePoseActive || player.IsReloadingPistol)) ||
                               (player.ActiveWeapon == WeaponType.Machete && player.IsMacheteSlashing);

            lookAtWeight = Mathf.MoveTowards(lookAtWeight, wantsLookAt ? 1f : 0f, Time.deltaTime * 14f);
            if (lookAtWeight > 0.001f)
            {
                animator.SetLookAtWeight(lookAtWeight, lookAtWeight * 0.45f, lookAtWeight * 0.85f, 0.25f, 0.55f);
                animator.SetLookAtPosition(player.LastValidAimPoint);
            }
            else
            {
                animator.SetLookAtWeight(0f);
            }

            if (player.ActiveWeapon == WeaponType.Pistol)
            {
                macheteIkWeight = Mathf.MoveTowards(macheteIkWeight, 0f, Time.deltaTime * 18f);
                weaponVisuals?.SetSlashTrailActive(false);
                ApplyPistolIK();
            }
            else
            {
                pistolIkWeight = Mathf.MoveTowards(pistolIkWeight, 0f, Time.deltaTime * 18f);
                ApplyMacheteIK();
            }
        }

        private void ZeroAllIK()
        {
            animator.SetLookAtWeight(0f);
            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
            animator.SetIKRotationWeight(AvatarIKGoal.RightHand, 0f);
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 0f);
            animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, 0f);
            animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, 0f);
        }

        private void ApplyPistolIK()
        {
            bool activePose = player.IsAiming || player.IsPistolHipFirePoseActive || player.IsReloadingPistol;
            pistolIkWeight = Mathf.MoveTowards(pistolIkWeight, activePose ? 1f : 0f, Time.deltaTime * 16f);

            if (pistolIkWeight <= 0.001f)
            {
                animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
                animator.SetIKRotationWeight(AvatarIKGoal.RightHand, 0f);
                animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
                animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 0f);
                animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, 0f);
                animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, 0f);
                return;
            }

            Transform pTr = player.transform;
            Vector3 pPos = pTr.position;
            float crouchDrop = player.IsCrouching ? 0.36f : 0f;

            Transform rightUpperArm = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.RightUpperArm) : null;
            Transform leftUpperArm = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null;
            Vector3 rightShoulder = rightUpperArm != null
                ? rightUpperArm.position
                : (pPos + Vector3.up * (1.42f - crouchDrop) + pTr.right * 0.16f);
            Vector3 leftShoulder = leftUpperArm != null
                ? leftUpperArm.position
                : (pPos + Vector3.up * (1.42f - crouchDrop) - pTr.right * 0.16f);

            Vector3 rightHandPos;
            Quaternion rightHandRot;
            Vector3 leftHandPos;
            Quaternion leftHandRot;

            if (player.IsReloadingPistol)
            {
                float t = player.PistolReloadProgress;
                float dip = Mathf.Sin(t * Mathf.PI);

                Vector3 readyPos = rightShoulder + pTr.forward * 0.42f - Vector3.up * 0.12f - pTr.right * 0.06f;
                Vector3 pouchPos = pPos + Vector3.up * (0.94f - crouchDrop * 0.5f) - pTr.right * 0.10f + pTr.forward * 0.28f;
                rightHandPos = Vector3.Lerp(readyPos, pouchPos, dip);

                Vector3 tiltForward = (pTr.forward * 0.85f - pTr.right * 0.45f - Vector3.up * 0.25f).normalized;
                Quaternion reloadWeaponRot = Quaternion.LookRotation(tiltForward, Vector3.up) * Quaternion.Euler(0f, 0f, 35f * dip);
                rightHandRot = reloadWeaponRot;

                // Left hand drops to mag pouch and inserts magazine upward into grip
                Vector3 magStart = pPos + Vector3.up * (0.78f - crouchDrop * 0.5f) - pTr.right * 0.18f + pTr.forward * 0.18f;
                Vector3 magInsert = rightHandPos - Vector3.up * 0.07f;
                leftHandPos = t < 0.5f ? Vector3.Lerp(magStart, magInsert, t * 2f) : Vector3.Lerp(magInsert, rightHandPos - pTr.forward * 0.04f, (t - 0.5f) * 2f);
                leftHandRot = Quaternion.LookRotation(pTr.forward, Vector3.up);
            }
            else
            {
                Vector3 aimDir = player.LastValidAimPoint - rightShoulder;
                aimDir.y = Mathf.Clamp(aimDir.y, -0.35f, 0.22f);
                if (aimDir.sqrMagnitude < 0.001f) aimDir = pTr.forward;
                aimDir.Normalize();

                Vector3 recoiledDir = Quaternion.AngleAxis(-player.PistolRecoilPitchDeg, pTr.right) * aimDir;
                float reach = Mathf.Max(0.32f, 0.48f - player.PistolRecoilOffset);
                rightHandPos = rightShoulder + aimDir * reach - pTr.right * 0.05f;
                rightHandRot = Quaternion.LookRotation(recoiledDir.normalized, Vector3.up);

                // PZ 2-handed pistol support grip under trigger/grip
                leftHandPos = rightHandPos - recoiledDir * 0.03f - Vector3.up * 0.045f - pTr.right * 0.02f;
                leftHandRot = Quaternion.LookRotation(recoiledDir.normalized, Vector3.up) * Quaternion.Euler(0f, 18f, 0f);
            }

            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, pistolIkWeight);
            animator.SetIKRotationWeight(AvatarIKGoal.RightHand, pistolIkWeight);
            animator.SetIKPosition(AvatarIKGoal.RightHand, rightHandPos);
            animator.SetIKRotation(AvatarIKGoal.RightHand, rightHandRot);

            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, pistolIkWeight * 0.92f);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, pistolIkWeight * 0.85f);
            animator.SetIKPosition(AvatarIKGoal.LeftHand, leftHandPos);
            animator.SetIKRotation(AvatarIKGoal.LeftHand, leftHandRot);

            animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, pistolIkWeight * 0.65f);
            animator.SetIKHintPosition(AvatarIKHint.RightElbow, rightShoulder + pTr.right * 0.25f - Vector3.up * 0.28f - pTr.forward * 0.12f);

            animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, pistolIkWeight * 0.65f);
            animator.SetIKHintPosition(AvatarIKHint.LeftElbow, leftShoulder - pTr.right * 0.25f - Vector3.up * 0.28f - pTr.forward * 0.12f);
        }

        private void ApplyMacheteIK()
        {
            bool isSlashing = player.IsMacheteSlashing;
            bool isGuard = !isSlashing && player.IsAiming;

            float targetW = isSlashing ? 1f : (isGuard ? 0.80f : 0f);
            macheteIkWeight = Mathf.MoveTowards(macheteIkWeight, targetW, Time.deltaTime * (isSlashing ? 28f : 14f));

            // Keep LeftHand free for flashlight / balance
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 0f);
            animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, 0f);

            if (macheteIkWeight <= 0.001f)
            {
                animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
                animator.SetIKRotationWeight(AvatarIKGoal.RightHand, 0f);
                animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, 0f);
                weaponVisuals?.SetSlashTrailActive(false);
                return;
            }

            Transform pTr = player.transform;
            Vector3 pPos = pTr.position;
            float crouchDrop = player.IsCrouching ? 0.36f : 0f;
            Transform rightUpperArm = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.RightUpperArm) : null;
            Vector3 shoulder = rightUpperArm != null
                ? rightUpperArm.position
                : (pPos + Vector3.up * (1.38f - crouchDrop) + pTr.right * 0.18f);

            Vector3 forward = pTr.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
            forward.Normalize();

            if (isSlashing)
            {
                float progress = player.MacheteSlashProgress;
                int combo = player.CurrentMacheteComboStep;

                // Windup (0.00-0.22) -> Snap Slash (0.22-0.65) -> Follow-Through (0.65-1.00)
                float swingPhase;
                if (progress < 0.22f)
                {
                    float wt = progress / 0.22f;
                    swingPhase = -0.10f * Mathf.Sin(wt * Mathf.PI * 0.5f);
                }
                else if (progress <= 0.65f)
                {
                    float st = (progress - 0.22f) / 0.43f;
                    swingPhase = Mathf.SmoothStep(-0.10f, 1.0f, st);
                }
                else
                {
                    float ft = (progress - 0.65f) / 0.35f;
                    swingPhase = 1.0f + 0.08f * Mathf.Sin(ft * Mathf.PI * 0.5f);
                }

                float startYaw, endYaw, startY, endY, rollDeg;
                if (combo == 0)
                {
                    // Combo 0: Forehand wide sweep right (+75 deg) -> left (-70 deg)
                    startYaw = 75f;
                    endYaw = -70f;
                    startY = 0.05f;
                    endY = -0.05f;
                    rollDeg = -82f;
                }
                else if (combo == 1)
                {
                    // Combo 1: Backhand return sweep left (-65 deg) -> right (+75 deg)
                    startYaw = -65f;
                    endYaw = 75f;
                    startY = -0.06f;
                    endY = 0.06f;
                    rollDeg = 82f;
                }
                else
                {
                    // Combo 2: Heavy Diagonal Cleave Finisher high right (+50 deg) -> low left (-60 deg)
                    startYaw = 50f;
                    endYaw = -60f;
                    startY = 0.34f;
                    endY = -0.26f;
                    rollDeg = -48f;
                }

                float yaw = Mathf.Lerp(startYaw, endYaw, swingPhase);
                float vertOffset = Mathf.Lerp(startY, endY, swingPhase);
                Vector3 arcDir = (Quaternion.Euler(0f, yaw, 0f) * forward + Vector3.up * vertOffset).normalized;
                Vector3 handPos = shoulder + arcDir * 0.54f;

                // Orient cutting edge (-Y of weapon) along the sweep direction
                Vector3 bladeDir = (Quaternion.Euler(0f, yaw + (combo == 1 ? 18f : -18f), 0f) * forward + Vector3.up * vertOffset * 1.15f).normalized;
                Quaternion weaponWorldRot = Quaternion.LookRotation(bladeDir, Vector3.up) * Quaternion.Euler(0f, 0f, rollDeg);
                Quaternion handRot = weaponWorldRot;

                // Smoothly blend weight at tail of follow-through
                float endFade = progress > 0.78f ? Mathf.Clamp01(1f - (progress - 0.78f) / 0.22f) : 1f;
                float w = macheteIkWeight * endFade;

                animator.SetIKPositionWeight(AvatarIKGoal.RightHand, w);
                animator.SetIKRotationWeight(AvatarIKGoal.RightHand, w);
                animator.SetIKPosition(AvatarIKGoal.RightHand, handPos);
                animator.SetIKRotation(AvatarIKGoal.RightHand, handRot);

                animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, w * 0.7f);
                animator.SetIKHintPosition(AvatarIKHint.RightElbow, shoulder + pTr.right * 0.30f - Vector3.up * 0.18f);

                // UpperChest torso twist following slash vector
                if (animator.isHuman)
                {
                    HumanBodyBones chestId = animator.GetBoneTransform(HumanBodyBones.UpperChest) != null
                        ? HumanBodyBones.UpperChest
                        : HumanBodyBones.Chest;
                    Transform chestTr = animator.GetBoneTransform(chestId);
                    if (chestTr != null)
                    {
                        float torsoYaw = Mathf.Clamp(yaw * 0.30f, -24f, 24f) * endFade;
                        animator.SetBoneLocalRotation(chestId, chestTr.localRotation * Quaternion.Euler(0f, torsoYaw, 0f));
                    }
                }

                bool emitTrail = progress >= 0.18f && progress <= 0.72f;
                weaponVisuals?.SetSlashTrailActive(emitTrail, combo == 2);
            }
            else
            {
                // Ready combat guard pose when holding RMB with Machete
                weaponVisuals?.SetSlashTrailActive(false);
                Vector3 guardDir = (Quaternion.Euler(0f, 36f, 0f) * forward + Vector3.up * 0.08f).normalized;
                Vector3 handPos = shoulder + guardDir * 0.48f;
                Quaternion weaponWorldRot = Quaternion.LookRotation((forward + Vector3.up * 0.35f).normalized, Vector3.up) * Quaternion.Euler(0f, 0f, 22f);
                Quaternion handRot = weaponWorldRot;

                animator.SetIKPositionWeight(AvatarIKGoal.RightHand, macheteIkWeight);
                animator.SetIKRotationWeight(AvatarIKGoal.RightHand, macheteIkWeight);
                animator.SetIKPosition(AvatarIKGoal.RightHand, handPos);
                animator.SetIKRotation(AvatarIKGoal.RightHand, handRot);

                animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, macheteIkWeight * 0.6f);
                animator.SetIKHintPosition(AvatarIKHint.RightElbow, shoulder + pTr.right * 0.28f - Vector3.up * 0.24f);
            }
        }
    }
}
