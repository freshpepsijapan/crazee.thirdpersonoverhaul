using Comfort.Common;
using EFT;
using EFT.InputSystem;
using EFT.Settings;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace crazee.thirdpersonoverhaul;

public enum StartingView { FirstPerson, ThirdPerson }
internal enum ViewAction { None, Toggle, Swap }

internal sealed class ViewControls
{
    private readonly Player player;
    private float startupDeadline = -1;
    private int readyFrames;
    private KeyCode pending;
    private float pressed;
    private bool started;

    internal ViewControls(Player player) => this.player = player;

    // Let the local hands and their audio initialize in the native spawn view.
    // Bound the wait for empty hands and weapons with custom sound components.
    private bool StartupAudioReady()
    {
        if (startupDeadline < 0) startupDeadline = Time.unscaledTime + 1.5f;
        var gun = player.HandsController as Player.FirearmController;
        var sound = gun ? gun.WeaponSoundPlayer : null;
        bool ready = player.HasGamePlayerOwner && player.StateIsSuitableForHandInput &&
            player.HandsController && (!gun || (sound && sound._initialized && sound.playersBridge != null));
        readyFrames = ready ? readyFrames + 1 : 0;
        if (readyFrames < 3 && Time.unscaledTime < startupDeadline) return false;
        if (sound && sound._initialized && sound.playersBridge != null)
        {
            try { sound.UpdateMixerGroup(); }
            catch (System.Exception error) { Plugin.Logger.LogWarning("Starting weapon audio: " + error); }
        }
        Plugin.Logger.LogInfo($"Third-person startup audio ready={ready}, firearm={(bool)gun}, frames={readyFrames}");
        return true;
    }

    internal ViewAction Poll(Settings config, bool available)
    {
        KeyCode view = config.View.Value, shoulder = config.Shoulder.Value;
        if (!available || pending != view || view != shoulder) pending = KeyCode.None;
        if (!available) return ViewAction.None;
        if (!started)
        {
            bool startThird = config.DefaultView.Value == StartingView.ThirdPerson;
            if (startThird && !StartupAudioReady()) return ViewAction.None;
            started = true;
            if (startThird) return ViewAction.Toggle;
        }
        if (view == KeyCode.None || view != shoulder)
        {
            if (view != KeyCode.None && Input.GetKeyDown(view)) return ViewAction.Toggle;
            return shoulder != KeyCode.None && Input.GetKeyDown(shoulder) ? ViewAction.Swap : ViewAction.None;
        }

        if (Input.GetKeyDown(view))
        {
            pending = view;
            pressed = Time.unscaledTime;
        }
        if (pending == KeyCode.None) return ViewAction.None;
        bool released = Input.GetKeyUp(view);
        bool held = Time.unscaledTime - pressed >= config.ViewHold.Value;
        if (!released && Input.GetKey(view) && !held) return ViewAction.None;
        pending = KeyCode.None;
        if (!released && !Input.GetKey(view)) return ViewAction.None;
        return held ? ViewAction.Toggle : ViewAction.Swap;
    }
}

internal sealed partial class Controller
{
    private int tacticalFrame = -1;
    private bool tacticalHandled;

    // Both Update and the native translator can see the same key press.
    // RMB can also prevent the translator from receiving it altogether.
    private bool HandleTacticalChord()
    {
        if (tacticalFrame == Time.frameCount) return tacticalHandled;
        if (!ShoulderAds || !Input.GetKeyDown(KeyCode.T) || !Input.GetMouseButton(1) ||
            !(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) ||
            !CanControl(Player) || Busy || gun != Player.HandsController) return false;

        tacticalFrame = Time.frameCount;
        tacticalHandled = false;
        try
        {
            if (!HasTacticalBinding()) return false;
            var lights = gun.GetAllLightMods();
            if (lights == null || lights.Count == 0) return false;
            var states = new Il2CppReferenceArray<LightsState>(lights.Count);
            for (int i = 0; i < lights.Count; i++)
                states[i] = lights[i].GetLightState(toggleActive: false, switchMod: true);
            tacticalHandled = gun.SetLightsState(states, force: false, animated: false);
            if (tacticalHandled) Player.PlayTacticalSound();
        }
        catch (System.Exception error)
        {
            Plugin.Logger.LogWarning("Shoulder aim tactical mode: " + error);
        }
        return tacticalHandled;
    }

    private static bool HasTacticalBinding()
    {
        var controls = Singleton<SettingsManager>.Instance?.Control?.Settings;
        if (controls == null) return true;
        foreach (var group in controls.GetAllKeyBindings())
        {
            if (group.keyName != EGameKey.NextTacticalDevice || group.pressType != EPressType.Press) continue;
            foreach (var variant in group.variants)
            {
                var keys = variant.keyCode;
                if (keys == null || keys.Count != 2 || !keys.Contains(KeyCode.T)) continue;
                if ((keys.Contains(KeyCode.LeftControl) && Input.GetKey(KeyCode.LeftControl)) ||
                    (keys.Contains(KeyCode.RightControl) && Input.GetKey(KeyCode.RightControl))) return true;
            }
        }
        return false;
    }

    private float baseFov, appliedFov;
    private bool ownsFov;
    private void ReleaseFocus()
    {
        if (ownsFov && mainViewCamera && Mathf.Abs(mainViewCamera.fieldOfView - appliedFov) < .001f)
            mainViewCamera.fieldOfView = baseFov;
        ownsFov = false;
    }

    private void ApplyFocus(Camera camera)
    {
        if (focusPhase <= 0 || settings.ZoomPower.Value <= 1f)
        {
            ReleaseFocus();
            return;
        }
        // LateUpdate and pre-cull can both run in the same frame. Never
        // magnify the previous pass, and yield to an external FOV change.
        float current = camera.fieldOfView;
        if (!ownsFov || Mathf.Abs(current - appliedFov) >= .001f) baseFov = current;
        appliedFov = FocusFov(baseFov);
        camera.fieldOfView = appliedFov;
        ownsFov = true;
    }

    private float focusPhase;
    private float Focus => focusPhase * focusPhase * (3f - 2f * focusPhase);
    private bool ShiftZoomRequested => settings.ShiftZoom.Value && ShoulderAds &&
        (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));

    private void UpdateFocus()
    {
        float delta = Time.unscaledDeltaTime / settings.ZoomTime.Value;
        focusPhase = Mathf.Clamp(focusPhase + (ShiftZoomRequested ? delta : -delta), 0, 1);
    }

    private float FocusDistance(float distance) =>
        distance - Focus * Mathf.Min(settings.ZoomDistance.Value, Mathf.Max(0, distance - .05f));

    private float FocusFov(float degrees)
    {
        float scale = Mathf.Lerp(1f, settings.ZoomPower.Value, Focus);
        return 2f * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(.5f * degrees * Mathf.Deg2Rad) / scale);
    }
}
