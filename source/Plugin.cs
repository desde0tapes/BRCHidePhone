using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Reptile;
using Reptile.Phone;
using UnityEngine;

namespace BRCHidePhone
{
    [BepInPlugin("com.desdezerotapes.brchidephone", "BRC Hide Phone", "1.0.2")]
    public class Plugin : BaseUnityPlugin
    {
        public static ConfigEntry<bool> HidePhoneEnabled;
        public static ConfigEntry<bool> DisableLookAtPhone;
        public static ConfigEntry<bool> DisableIKPhoneArmLift;
        public static ConfigEntry<bool> AimingArmEnabled;
        public static ConfigEntry<bool> AimingWristEnabled;
        public static ConfigEntry<bool> ArmModeEnabled;
        public static ConfigEntry<Vector3> HandLookOffset;
        public static ConfigEntry<float> AimAngleLimit;

        private void Awake()
        {
            HidePhoneEnabled = Config.Bind(
                "General",
                "Enable Hide Phone",
                true,
                "If true, the 3D phone model in the player's hand will be hidden."
            );

            DisableLookAtPhone = Config.Bind(
                "Phone Behavior",
                "Disable Look At Phone",
                false,
                "If true, prevents the character from looking at/tracking the phone when it is out, keeping the head reset."
            );

            DisableIKPhoneArmLift = Config.Bind(
                "Phone Behavior",
                "Disable IK Phone Arm Lift",
                false,
                "If true, disables the phone arm lift and hand IK when the phone is out so the arm/hand stays in a neutral/reset state."
            );

            AimingArmEnabled = Config.Bind(
                "Aiming",
                "Aiming Arm (Lift Arm)",
                false,
                "If true, forces the character's arm into the raised phone position (Animator Layer 3) at all times."
            );

            AimingWristEnabled = Config.Bind(
                "Aiming",
                "Aiming Wrist (Wrist x Camera Control)",
                false,
                "If true, overrides the Animator in LateUpdate to force the wrist to aim in the camera's direction."
            );

            ArmModeEnabled = Config.Bind(
                "Aiming",
                "Arm Mode",
                false,
                "If true, bypasses the hand rotation override and rotates the bone directly before the hand (forearm) instead, keeping hand-to-arm alignment for larger weapons."
            );

            HandLookOffset = Config.Bind(
                "Aiming",
                "Hand Look Offset",
                new Vector3(260, 0, 0),
                "Euler angles to offset the hand rotation. Default X=260 mimics a natural gun-holding wrist."
            );

            AimAngleLimit = Config.Bind(
                "Aiming Limit",
                "Aim Angle Limit",
                60f,
                "How far from the character's forward direction the camera can look before the arm stops aiming (in degrees). 90 = 180 degree frontal cone."
            );

            var harmony = new Harmony("com.desdezerotapes.brchidephone");
            harmony.PatchAll();

            Logger.LogInfo($"Plugin com.desdezerotapes.brchidephone is loaded!");
        }
    }

    internal static class GameFieldRefs
    {
        public static readonly AccessTools.FieldRef<Player, Phone> PlayerPhone =
            AccessTools.FieldRefAccess<Player, Phone>("phone");

        public static readonly AccessTools.FieldRef<Player, float> PhoneLayerWeight =
            AccessTools.FieldRefAccess<Player, float>("phoneLayerWeight");

        public static readonly AccessTools.FieldRef<Player, Vector2> CustomPhoneHandValue =
            AccessTools.FieldRefAccess<Player, Vector2>("customPhoneHandValue");

        public static readonly AccessTools.FieldRef<Player, bool> PhoneLocked =
            AccessTools.FieldRefAccess<Player, bool>("phoneLocked");

        public static readonly AccessTools.FieldRef<Player, Transform> HeadTf =
            AccessTools.FieldRefAccess<Player, Transform>("headTf");

        public static readonly AccessTools.FieldRef<CharacterVisual, float> LookAtWeight =
            AccessTools.FieldRefAccess<CharacterVisual, float>("lookAtWeight");

        public static readonly AccessTools.FieldRef<CharacterVisual, GameObject> LookAtSubject =
            AccessTools.FieldRefAccess<CharacterVisual, GameObject>("lookAtSubject");

        public static readonly AccessTools.FieldRef<CharacterVisual, Vector3> LookAtPos =
            AccessTools.FieldRefAccess<CharacterVisual, Vector3>("lookAtPos");

        public static readonly AccessTools.FieldRef<CharacterVisual, Vector3> LookAtVel =
            AccessTools.FieldRefAccess<CharacterVisual, Vector3>("lookAtVel");

        public static bool IsPhoneOut(Player player)
        {
            if (player == null) return false;
            try
            {
                Phone phone = PlayerPhone(player);
                if (phone != null && (phone.IsOn || phone.IsBeingCalled))
                    return true;
            }
            catch
            {
                // Ignore field mismatches across game versions
            }

            try
            {
                return PhoneLayerWeight(player) > 0.01f;
            }
            catch
            {
                return false;
            }
        }
    }

    // Hide phone mesh for local player only
    [HarmonyPatch(typeof(CharacterVisual), nameof(CharacterVisual.SetPhone))]
    public class CharacterVisualPatch
    {
        [HarmonyPostfix]
        public static void Postfix(CharacterVisual __instance, bool set)
        {
            if (!set || !Plugin.HidePhoneEnabled.Value) return;

            // Local player only, skip multiplayer and NPCs
            if (WorldHandler.instance == null) return;
            Player localPlayer = WorldHandler.instance.GetCurrentPlayer();
            if (localPlayer == null) return;

            Player ownerPlayer = __instance.GetComponentInParent<Player>();
            if (ownerPlayer == null || ownerPlayer != localPlayer) return;

            Transform phoneInHand = FindChildRecursive(__instance.transform, "phoneInHand");

            if (phoneInHand != null)
            {
                Renderer[] renderers = phoneInHand.GetComponentsInChildren<Renderer>(true);
                foreach (var rend in renderers)
                {
                    rend.enabled = false;
                }
            }
        }

        private static Transform FindChildRecursive(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name.Contains(name))
                    return child;

                Transform found = FindChildRecursive(child, name);
                if (found != null)
                    return found;
            }
            return null;
        }
    }

    // Attach aim behavior on player spawn
    [HarmonyPatch(typeof(Player), "Awake")]
    public class PlayerAwakePatch
    {
        [HarmonyPostfix]
        public static void Postfix(Player __instance)
        {
            if (__instance.gameObject.GetComponent<CustomAimBehavior>() == null)
            {
                __instance.gameObject.AddComponent<CustomAimBehavior>();
            }
        }
    }

    // Refresh animator reference on character swap
    [HarmonyPatch(typeof(Player), "SetCharacter")]
    public class PlayerSetCharacterPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Player __instance)
        {
            var behavior = __instance.gameObject.GetComponent<CustomAimBehavior>();
            if (behavior != null)
            {
                behavior.RefreshAnimator();
            }
        }
    }

    // Runs after Animator and before SwagSpawn bone copying
    [DefaultExecutionOrder(-50)]
    public class CustomAimBehavior : MonoBehaviour
    {
        private Player player;
        private Animator anim;

        void Start()
        {
            player = GetComponent<Player>();
            RefreshAnimator();
        }

        public void RefreshAnimator()
        {
            anim = GetComponentInChildren<Animator>(false);
        }

        void LateUpdate()
        {
            // Local player only
            if (WorldHandler.instance == null || WorldHandler.instance.GetCurrentPlayer() != player)
            {
                return;
            }

            if (anim == null || !anim.isActiveAndEnabled)
            {
                RefreshAnimator();
            }

            if (anim == null || Camera.main == null) return;

            bool phoneIsOut = GameFieldRefs.IsPhoneOut(player);
            CharacterVisual visual = GetComponentInChildren<CharacterVisual>(false);

            // Disable phone out IK arm lift
            if (phoneIsOut && Plugin.DisableIKPhoneArmLift.Value && !Plugin.AimingArmEnabled.Value)
            {
                try
                {
                    GameFieldRefs.PhoneLayerWeight(player) = 0f;
                    GameFieldRefs.CustomPhoneHandValue(player) = Vector2.zero;
                }
                catch { }

                if (anim.layerCount > 3)
                {
                    anim.SetLayerWeight(3, 0f);
                }

                if (visual != null)
                {
                    visual.handIKActiveL = false;
                }
            }

            // Disable phone look-at tracking
            if (phoneIsOut && Plugin.DisableLookAtPhone.Value)
            {
                if (visual != null)
                {
                    try
                    {
                        GameFieldRefs.LookAtSubject(visual) = null;
                        GameFieldRefs.LookAtWeight(visual) = 0f;
                        GameFieldRefs.LookAtVel(visual) = Vector3.zero;
                    }
                    catch { }
                }

                try
                {
                    Transform headTf = GameFieldRefs.HeadTf(player);
                    if (headTf != null)
                    {
                        headTf.localRotation = Quaternion.identity;
                    }
                }
                catch { }

                Transform headBone = anim.GetBoneTransform(HumanBodyBones.Head);
                if (headBone != null)
                {
                    headBone.localRotation = Quaternion.identity;
                }
            }

            // Force raised phone arm state on layer 3
            if (Plugin.AimingArmEnabled.Value && anim.layerCount > 3)
            {
                anim.SetLayerWeight(3, 1f);

                AnimatorStateInfo stateInfo = anim.GetCurrentAnimatorStateInfo(3);
                if (!stateInfo.IsName("phoneIdleDL"))
                {
                    anim.Play("phoneIdleDL", 3);
                }
            }

            // Aim hand or forearm bone toward camera within angle limit
            if (Plugin.AimingWristEnabled.Value)
            {
                Transform leftHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);

                if (leftHand != null)
                {
                    // Target forearm when Arm Mode is active
                    Transform targetBone = (Plugin.ArmModeEnabled.Value && leftHand.parent != null) ? leftHand.parent : leftHand;

                    Vector3 characterForward = anim.transform.forward;
                    Vector3 cameraToPlayer = (player.transform.position - Camera.main.transform.position);

                    characterForward.y = 0f;
                    cameraToPlayer.y = 0f;

                    if (characterForward.sqrMagnitude > 0.001f && cameraToPlayer.sqrMagnitude > 0.001f)
                    {
                        characterForward.Normalize();
                        cameraToPlayer.Normalize();

                        // 0 deg = camera behind character, 180 deg = facing character
                        float angleFromBehind = Vector3.Angle(characterForward, cameraToPlayer);

                        if (angleFromBehind <= Plugin.AimAngleLimit.Value)
                        {
                            Quaternion camRot = Camera.main.transform.rotation;
                            Quaternion offsetRot = Quaternion.Euler(Plugin.HandLookOffset.Value);

                            targetBone.rotation = camRot * offsetRot;
                        }
                    }
                }
            }
        }
    }

    // Lock layer 3 weight against game overrides
    [HarmonyPatch(typeof(Animator), nameof(Animator.SetLayerWeight))]
    public class AnimatorSetLayerWeightPatch
    {
        [HarmonyPrefix]
        public static void Prefix(Animator __instance, int layerIndex, ref float weight)
        {
            if (layerIndex != 3) return;

            if (WorldHandler.instance == null) return;
            Player localPlayer = WorldHandler.instance.GetCurrentPlayer();
            if (localPlayer == null) return;

            Animator localAnimator = localPlayer.GetComponentInChildren<Animator>();
            if (localAnimator == null || localAnimator != __instance) return;

            if (Plugin.AimingArmEnabled.Value)
            {
                weight = 1f;
            }
            else if (Plugin.DisableIKPhoneArmLift.Value && GameFieldRefs.IsPhoneOut(localPlayer))
            {
                weight = 0f;
            }
        }
    }
}