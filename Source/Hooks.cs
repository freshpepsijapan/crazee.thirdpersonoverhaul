using System;
using System.Reflection;
using EFT;
using EFT.Animations;
using EFT.CameraControl;
using EFT.InputSystem;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace crazee.thirdpersonoverhaul;

// Keep the physical switch animation running, but intercept the main camera's
// green effect before RenderStack can attach its first command buffer.
internal sealed class GreenVisionPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(RenderStackStructure.ImageEffects.NightVisionStructure.NightVision)
            .GetProperty("IsEnabled").GetSetMethod();

    [PatchPrefix]
    private static bool Prefix(RenderStackStructure.ImageEffects.NightVisionStructure.NightVision __instance, bool __0)
    {
        if (!__0 || Plugin.Active == null) return true;
        try { return !Plugin.Active.BlockGreen(__instance.Pointer); }
        catch (Exception e) { Plugin.Logger.LogWarning(e); return true; }
    }
}

internal sealed class CommandPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => typeof(GamePlayerOwner).GetMethod(nameof(GamePlayerOwner.TranslateCommand));

    [PatchPrefix]
    private static bool Prefix(GamePlayerOwner __instance, ECommand __0, ref InputNode.ETranslateResult __result)
    {
        try
        {
            if (!Plugin.Loaded || !InGameStatus.InRaid || !__instance.Player || !__instance.Player.IsYourPlayer) return true;
            if (!Controller.ReservedCommand(__0)) return true;
            __result = InputNode.ETranslateResult.Block;
            return false;
        }
        catch (Exception e) { Plugin.Fail(e); return true; }
    }
}

internal sealed class FirearmPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => typeof(FirearmHandsInputTranslator).GetMethod(nameof(FirearmHandsInputTranslator.TranslateCommand));

    [PatchPrefix]
    private static bool Prefix(FirearmHandsInputTranslator __instance, ECommand __0, ref InputNode.ETranslateResult __result)
    {
        try
        {
            var active = Plugin.Active;
            if (active == null || __instance._player != active.Player || !active.Consume(__0)) return true;
            __result = InputNode.ETranslateResult.Block;
            return false;
        }
        catch (Exception e) { Plugin.Fail(e); return true; }
    }
}

internal sealed class AxesPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => typeof(MoveInputTranslator).GetMethod(nameof(MoveInputTranslator.TranslateAxes));

    [PatchPrefix]
    private static bool Prefix(MoveInputTranslator __instance, ref Il2CppStructArray<float> __0)
    {
        try
        {
            var active = Plugin.Active;
            var player = __instance._controller;
            if (!Plugin.Loaded || !InGameStatus.InRaid || !player || !player.IsYourPlayer ||
                __0 == null || __0.Length < 7) return true;
            // Tarkov routes mouse deltas into separate look axes while the
            // freelook binding is pressed. Keep ordinary rotation in either POV.
            __0[2] += __0[4];
            __0[3] += __0[5];
            __0[4] = __0[5] = 0f;
            if (active == null || !active.Third || player != active.Player || !Controller.CanControl(player)) return true;
            var move = new Vector2(__0[0], __0[1]);
            var turn = new Vector2(__instance._xDirection * __0[2], __instance._yDirection * __0[3]);
            active.Drive(move, turn, __0[6]);
            return false;
        }
        catch (Exception e) { Plugin.Fail(e); return true; }
    }
}

internal sealed class MovementPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => typeof(MovePlayerState).GetMethod(nameof(MovePlayerState.UpdateMovementDirection));

    [PatchPostfix]
    private static void Postfix(MovePlayerState __instance)
    {
        try
        {
            var active = Plugin.Active;
            if (active != null && active.Third) active.LimitSpeed(__instance.MovementContext);
        }
        catch (Exception e) { Plugin.Fail(e); }
    }
}

// Only extend the local third-person interaction query. Restore both values even
// if the game aborts the query, without extending door or player distances.
internal sealed class LootReachPatch : ModulePatch
{
    private static float? original;
    internal static float BaseLootRange(EFTHardSettings limits) => original ?? limits.LOOT_RAYCAST_DISTANCE;
    protected override MethodBase GetTargetMethod() => typeof(Player).GetMethod(nameof(Player.InteractionRaycast));
    private struct RangeState
    {
        public EFTHardSettings Limits;
        public float Loot, Length;
    }

    [PatchPrefix]
    private static void Prefix(Player __instance, out RangeState __state)
    {
        __state = default;
        var active = Plugin.Active;
        if (active?.Third != true || active.Player != __instance) return;
        float extra = Plugin.Options.ExtraReach.Value;
        var limits = EFTHardSettings.Instance;
        if (!limits || extra <= 0 || original.HasValue) return;
        __state = new RangeState { Limits = limits, Loot = limits.LOOT_RAYCAST_DISTANCE, Length = __instance.RayLength };
        original = __state.Loot;
        limits.LOOT_RAYCAST_DISTANCE += extra;
        __instance.RayLength = Mathf.Max(__state.Length, limits.LOOT_RAYCAST_DISTANCE + limits.BEHIND_CAST);
    }

    [PatchFinalizer]
    private static void Finalizer(Player __instance, RangeState __state)
    {
        if (!__state.Limits) return;
        original = null;
        __state.Limits.LOOT_RAYCAST_DISTANCE = __state.Loot;
        if (__instance) __instance.RayLength = __state.Length;
    }
}

internal sealed class InteractionRayPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(Player).GetProperty(nameof(Player.InteractionRay)).GetGetMethod();

    [PatchPostfix]
    private static void Postfix(Player __instance, ref Ray __result)
    {
        try
        {
            var active = Plugin.Active;
            if (active?.Third == true && active.Player == __instance)
                __result = active.InteractionRay(__result);
        }
        catch (Exception e) { Plugin.Fail(e); }
    }
}

internal sealed class CameraPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => typeof(PlayerCameraController).GetMethod(nameof(PlayerCameraController.LateUpdate));

    [PatchPrefix]
    private static void Prefix(PlayerCameraController __instance)
    {
        try
        {
            var active = Plugin.Active;
            if (active != null && active.Third && __instance.Player == active.Player && !__instance.IsInSpectatorCamera)
                active.PrepareCamera(__instance.Camera);
        }
        catch (Exception e) { Plugin.Fail(e); }
    }
}

// Reassert the pose after any later camera controllers, before Unity culls the world.
internal sealed class MainCameraPreCullPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => typeof(Camera).GetMethod(nameof(Camera.FireOnPreCull));

    [PatchPrefix]
    private static void Prefix(Camera __0)
    {
        try
        {
            var active = Plugin.Active;
            if (active != null && __0 && __0 == CameraManager.Instance?.Camera)
            {
                if (!active.Third)
                {
                    active.UpdateGoggles();
                    return;
                }
                active.RevealStowed(__0.cullingMask);
                active.RenderCamera(__0);
                active.RenderLasers();
            }
        }
        catch (Exception e) { Plugin.Fail(e); }
    }
}

internal sealed class FireModeChangePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(Player.FirearmController.Idling).GetMethod(nameof(Player.FirearmController.Idling.ChangeFireMode));

    [PatchPostfix]
    private static void Postfix(Player.FirearmController.Idling __instance, Weapon.EFireMode __0)
    {
        ShowSelectedMode(__instance, __0);
    }

    internal static void ShowSelectedMode(Player.FirearmController.Idling operation, Weapon.EFireMode? requested = null)
    {
        try
        {
            var active = Plugin.Active;
            if (active?.Third != true) return;
            var player = active.Player;
            if (!player || player.FirstPersonPointOfView || operation.Player != player ||
                operation.Controller != player.HandsController || operation.Weapon == null) return;

            // A single-mode gun can report no change and still show its mode.
            var selected = operation.Weapon.SelectedFireMode;
            if (requested.HasValue && selected != requested.Value) return;
            player.OnShowFireModeField?.Invoke(selected);
        }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }
}

internal sealed class FireModeCheckPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(Player.FirearmController.Idling).GetMethod(nameof(Player.FirearmController.Idling.CheckFireMode));

    [PatchPrefix]
    private static void Prefix(Player.FirearmController.Idling __instance)
    {
        // The check can transition out of Idling before it returns.
        FireModeChangePatch.ShowSelectedMode(__instance);
    }
}

internal sealed class CompassVisibilityPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(Player).GetMethod(nameof(Player.SetPropVisibility));

    [PatchPostfix]
    private static void Postfix(Player __instance, bool __0)
    {
        try
        {
            var active = Plugin.Active;
            if (active?.Third != true || active.Player != __instance ||
                __instance.FirstPersonPointOfView || !__instance.PlayerBody) return;
            __instance.OnPropVisibilityField?.Invoke(__0);
        }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }
}

internal sealed class CompassClosePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(GamePlayerOwner).GetMethod(nameof(GamePlayerOwner.CompassStateChanged));

    [PatchPostfix]
    private static void Postfix(GamePlayerOwner __instance, bool __0)
    {
        try
        {
            // A hands change can interrupt the animation before its hide event.
            var active = Plugin.Active;
            if (__0 || active?.Third != true || active.Player != __instance.Player ||
                active.Player.FirstPersonPointOfView) return;
            __instance.BattleUIScreenController?.HideAzimuthPanel();
        }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }
}

internal sealed class MagazineCheckPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(Player.FirearmController).GetMethod(nameof(Player.FirearmController.CheckAmmo));

    [PatchPostfix]
    private static void Postfix(Player.FirearmController __instance, bool __result)
    {
        try
        {
            var active = Plugin.Active;
            if (!__result || active?.Third != true || active.Player.HandsController != __instance ||
                active.Player.FirstPersonPointOfView) return;
            var player = active.Player;
            var weapon = __instance.Weapon;
            var magazine = weapon?.GetCurrentMagazine();
            if (magazine == null) return;

            var cylinder = magazine.TryCast<CylinderMagazine>();
            var ammo = cylinder != null
                ? cylinder.GetFirstAmmo(!weapon.CylinderHammerClosed)
                : magazine.Cartridges.Last?.TryCast<Ammo>();
            int skill = Math.Max(player.Profile.MagDrillsMastering, magazine.CheckOverride);
            string name = ammo?.Name.Localized(EStringCase.None);
            player.OnShowAmmoDetailsField?.Invoke(magazine.Count, magazine.MaxCount, skill, name,
                weapon.TryCast<Revolver>() != null || weapon.Chambers.Length > 1);
            player.InventoryController.StrictCheckMagazine(magazine, true, 0, false, true);
        }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }
}

internal sealed class ShoulderShotPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(Player.FirearmController).GetMethod(nameof(Player.FirearmController.InitiateShot));

    [PatchPrefix]
    private static void Prefix(Player.FirearmController __instance, Vector3 __2, ref Vector3 __3)
    {
        try
        {
            var active = Plugin.Active;
            if (active?.Third != true || active.Player.HandsController != __instance) return;
            if (!active.ShoulderAds) active.RecordUnaimedShot();
            if (active.CenteredFire) __3 = active.CenteredDirection(__2, __3);
        }
        catch (Exception e) { Plugin.Fail(e); }
    }
}

internal sealed class ShoulderWalkPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(PlayerBones).GetMethod(nameof(PlayerBones.ShiftWeaponRoot));

    [PatchPostfix]
    private static void Postfix(PlayerBones __instance)
    {
        try
        {
            var active = Plugin.Active;
            if (active?.ShoulderAds == true && active.Player.PlayerBones == __instance)
                active.SmoothStride();
        }
        catch (Exception e) { Plugin.Fail(e); }
    }
}

internal sealed class ShoulderEffectsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(FirstPersonStrategy).GetMethod(nameof(FirstPersonStrategy.ProcessEffectors));

    // Let the game simulate ADS for this hands pass only. The public aim setter
    // also moves the sight to the camera and switches the scope and FOV.
    private struct WalkState
    {
        public bool Active;
        public float Intensity;
        public EProceduralAnimationMask Mask;
    }

    [PatchPrefix]
    private static void Prefix(ProceduralWeaponAnimation __0, out WalkState __state)
    {
        __state = default;
        try
        {
            var active = Plugin.Active;
            if (active == null || !active.ShoulderAds || __0 != active.Player.ProceduralWeaponAnimation ||
                __0._isAiming || !__0.HandsContainer || !__0.enabled) return;
            __state = new WalkState { Active = true, Intensity = __0.Walk.Intensity, Mask = __0.Mask };
            ApplyAim(__0, true);
            if (active.Noise <= 0) __0.Mask &= ~EProceduralAnimationMask.Walking;
            else __0.Walk.Intensity *= active.Noise;
        }
        catch (Exception e) { Plugin.Fail(e); }
    }

    [PatchFinalizer]
    private static void Finalizer(ProceduralWeaponAnimation __0, WalkState __state)
    {
        if (!__state.Active) return;
        __0.Mask = __state.Mask;
        try { ApplyAim(__0, false); }
        catch (Exception e) { Plugin.Fail(e); }
        finally { if (__0.Walk != null) __0.Walk.Intensity = __state.Intensity; }
    }

    private static void ApplyAim(ProceduralWeaponAnimation animation, bool aiming)
    {
        animation._isAiming = aiming;
        float intensity = animation.IntensityByAiming;
        animation.Breath.Intensity = animation.IntensityByPoseLevel * intensity;
        animation.Breath.IsAiming = aiming;
        animation.HandShakeEffector.IsAiming = aiming;
        animation.HandsContainer.HandsRotation.InputIntensity = intensity * intensity;
        animation.HandsContainer.HandsPosition.InputIntensity = intensity * intensity;
        animation.UpdateSwayFactors();
        animation.Walk.AdjustPose();
    }
}

internal sealed class LowReadyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(FirstPersonStrategy).GetMethod(nameof(FirstPersonStrategy.ApplyTransformations));

    [PatchPostfix]
    private static void Postfix(ProceduralWeaponAnimation __0)
    {
        try
        {
            var active = Plugin.Active;
            if (active?.Third == true && __0 == active.Player.ProceduralWeaponAnimation)
                active.ApplyLowReady(__0);
        }
        catch (Exception e) { Plugin.Fail(e); }
    }
}

internal sealed class BodyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => typeof(Player).GetMethod(nameof(Player.VisualPass));

    [PatchPostfix]
    private static void Postfix(Player __instance)
    {
        try
        {
            var active = Plugin.Active;
            if (active != null && active.Third && __instance == active.Player) active.PoseBody();
        }
        catch (Exception e) { Plugin.Fail(e); }
    }
}
