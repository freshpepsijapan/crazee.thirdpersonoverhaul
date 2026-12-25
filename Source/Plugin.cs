using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using EFT;
using UnityEngine;

[assembly: System.Reflection.AssemblyVersion("0.1.41.0")]

namespace crazee.thirdpersonoverhaul;

[BepInPlugin("crazee.thirdpersonoverhaul", "crazee.thirdpersonoverhaul", "0.1.41")]
[BepInDependency("com.sptushonka.core")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource Logger;
    internal static Controller Active;
    internal static Settings Options;
    internal static bool Loaded;

    public override void Load()
    {
        Logger = Log;
        bool autoSave = Config.SaveOnConfigSet;
        Config.SaveOnConfigSet = false;
        try { Options = new Settings(Config); }
        finally { Config.SaveOnConfigSet = autoSave; }
        if (autoSave) Config.Save();
        new CommandPatch().Enable();
        new FirearmPatch().Enable();
        new ShoulderShotPatch().Enable();
        new AxesPatch().Enable();
        new MovementPatch().Enable();
        new CameraPatch().Enable();
        new InteractionRayPatch().Enable();
        new LootReachPatch().Enable();
        new GreenVisionPatch().Enable();
        new LowReadyPatch().Enable();
        new ShoulderEffectsPatch().Enable();
        new ShoulderWalkPatch().Enable();
        new MagazineCheckPatch().Enable();
        new FireModeChangePatch().Enable();
        new FireModeCheckPatch().Enable();
        new CompassVisibilityPatch().Enable();
        new CompassClosePatch().Enable();
        new BodyPatch().Enable();
        try { new LaserFovPatch().Enable(); }
        catch (Exception error) { Log.LogWarning($"Laser FOV override unavailable. {error.Message}"); }
        try { new MainCameraPreCullPatch().Enable(); }
        catch (Exception error) { Log.LogWarning($"Using LateUpdate camera only. {error.Message}"); }
        AddComponent<Driver>();
        Loaded = true;
        Log.LogInfo("crazee.thirdpersonoverhaul 0.1.41 loaded. Default middle mouse controls use hold for view and tap for shoulder.");
    }

    internal static void Fail(Exception error)
    {
        var old = Active;
        Active = null;
        Logger.LogError(error);
        try { old?.Dispose(); }
        catch (Exception restoreError) { Logger.LogError(restoreError); }
    }
}

public sealed class Driver : MonoBehaviour
{
    private static Player owner;
    private static ViewControls controls;
    private static bool firstThirdView;
    public Driver(IntPtr pointer) : base(pointer) { }

    public void Update()
    {
        try
        {
            var active = Plugin.Active;
            var world = InGameStatus.InRaid ? Singleton<GameWorld>.Instance : null;
            var player = world ? world.MainPlayer : null;
            bool valid = player && !player._isDeadAlready && player.IsYourPlayer;
            if (!valid || player != owner)
            {
                owner = null;
                controls = null;
                Plugin.Active = null;
                active?.Dispose();
                active = null;
                if (!valid) return;
                owner = player;
                controls = new ViewControls(player);
                firstThirdView = true;
            }
            var action = controls.Poll(Plugin.Options, Controller.CanControl(player) &&
                (active != null || player.PointOfView == EPointOfView.FirstPerson));
            if (action == ViewAction.Toggle)
            {
                if (active != null) { active.Dispose(); return; }
                Plugin.Active = active = new Controller(player, Plugin.Options);
                active.Enter(firstThirdView);
                firstThirdView = false;
                return;
            }
            active?.Update(action == ViewAction.Swap);
        }
        catch (Exception error) { Plugin.Fail(error); }
    }

    public void OnGUI()
    {
        try { Plugin.Active?.DrawDot(); }
        catch (Exception error) { Plugin.Fail(error); }
    }

    public void OnDisable()
    {
        owner = null;
        controls = null;
        var active = Plugin.Active;
        Plugin.Active = null;
        active?.Dispose();
    }
}

public enum CrosshairStyle { Dot, Cross }
public enum NvgMode { Vanilla, Reduce, LARP }

internal sealed class Settings
{
    public readonly ConfigEntry<KeyCode> View, Shoulder;
    public readonly ConfigEntry<StartingView> DefaultView;
    public readonly ConfigEntry<float> ViewHold, ZoomDistance, ZoomTime, ZoomPower;
    public readonly ConfigEntry<bool> ShiftZoom;
    public readonly ConfigEntry<bool> FirstPersonRmb, DirectionalWalk, LimitHipFireSpeed;
    public readonly ConfigEntry<float> Hold, PatrolX, PatrolY, PatrolZ, AimDistance, Offset, Height, Follow, CameraLean, Sensitivity,
        AimSensitivity, Head, Torso, Lean, Acceleration, Braking, Turn, WalkSmooth, SprintSmooth, AimTurn, Blend, Dot, Lower, Raise;
    public readonly ConfigEntry<CrosshairStyle> Shape;
    internal const string AlwaysVisible = "Always visible";
    internal const string HideDuringRmb = "Hide during RMB";
    internal const string HideAlways = "Hide always";
    public readonly ConfigEntry<string> CrosshairVisibility;
    public readonly ConfigEntry<NvgMode> NightVisionMode;
    public readonly ConfigEntry<float> ExtraReach;
    public readonly ConfigEntry<int> ReadySeconds;
    public readonly ConfigEntry<bool> Diagnostics;

    // Configuration Manager reads these fields by name. Keep the saved
    // section/key pairs stable and group the controls only in the F12 menu.
    private sealed class ConfigurationManagerAttributes
    {
        public string Category;
        public int Order;
    }

    public Settings(ConfigFile file)
    {
        string category = "1. General";
        int order = 0;
        ConfigEntry<T> Option<T>(string section, string name, T value, string text, AcceptableValueBase range = null)
            => file.Bind(section, name, value, new ConfigDescription(text, range,
                new ConfigurationManagerAttributes { Category = category, Order = --order }));

        ConfigEntry<float> Slider(string section, string name, float value, float min, float max, string text)
            => Option(section, name, value, text, new AcceptableValueRange<float>(min, max));

        const string keys = "1. Controls", cam = "2. Camera", motion = "3. Locomotion", pose = "4. Animation";
        const string aim = "2a. Shoulder aim", reticle = "2b. Crosshair";
        // Move saved sliders once while retaining factory defaults for Reset.
        var saved = File.Exists(file.ConfigFilePath) ? File.ReadAllText(file.ConfigFilePath) : null;
        bool upgrade = saved != null && !saved.Contains("[" + reticle + "]");
        ConfigEntry<float> CameraSlider(string section, string name, float value, float min, float max, string text)
        {
            var entry = Slider(section, name, value, min, max, text);
            if (upgrade)
            {
                var legacy = file.Bind(cam, name, value, text);
                entry.Value = legacy.Value;
                file.Remove(legacy.Definition);
            }
            return entry;
        }

        DefaultView = Option(keys, "Default view", StartingView.FirstPerson, "Starting view for the next raid.");
        NightVisionMode = Option(cam, "NVG display", NvgMode.Vanilla,
            "Vanilla keeps normal night vision. Reduce hides the third-person mask. LARP keeps goggles down without night vision, including first-person ADS from crazee.thirdpersonoverhaul.");
        ExtraReach = Slider(cam, "Extra loot reach", 1.2f, 0, 2, "Additional metres for third-person loot interaction. Zero restores normal reach.");

        category = "2. Controls";
        View = Option(keys, "Change perspective", KeyCode.Mouse2, "Hold when shared with Swap shoulders. Separate keys work on press.");
        Shoulder = Option(keys, "Swap shoulders", KeyCode.Mouse2, "Tap to switch camera and weapon together in third person.");
        ViewHold = Slider(keys, "Perspective hold time", .3f, .15f, .8f, "Seconds to hold the shared button to switch views.");
        FirstPersonRmb = Option(keys, "Always use first-person ADS", false, "Enter first-person sights on RMB press. Hold and release to return, or tap to toggle.");
        Hold = Slider(keys, "RMB hold threshold", .19f, .08f, .45f, "Seconds distinguishing a hold from a tap. Holds end on release, taps toggle first-person sights.");

        category = "3. Camera";
        PatrolX = Slider(cam, "Default X - Side", .35f, -1.5f, 1.5f, "Metres to the right in third person. Swapping shoulders mirrors this value. Zero centres the view.");
        PatrolY = Slider(cam, "Default Y - Height", 0f, -1.2f, 1.5f, "Metres above the head in third person. Negative values lower the camera.");
        PatrolZ = Slider(cam, "Default Z - Distance", 1.30f, .45f, 3f, "Metres behind the character in third person. Increase to pull the camera back.");
        Sensitivity = Slider(cam, "Camera sensitivity", 1, .2f, 3, "Multiplier on the game's rotation input.");
        Follow = Slider(cam, "Camera response", 20, 4, 36, "Higher values reduce follow lag and shorten shoulder transitions.");
        CameraLean = Slider(cam, "Camera lean", 12f, 0f, 12f, "Degrees of camera roll at full lean. Set to zero to disable the extra roll and side offset.");

        category = "4. Shoulder aim";
        AimDistance = CameraSlider(aim, "Aim distance", .35f, .35f, 2.2f, "Metres behind the raised weapon.");
        Offset = CameraSlider(aim, "Shoulder offset", .50f, .18f, .95f, "Horizontal offset in metres for shoulder aim.");
        Height = CameraSlider(aim, "Pivot height", .08f, -.3f, .45f, "Pivot height in metres for shoulder aim.");
        AimSensitivity = CameraSlider(aim, "Shoulder sensitivity", .7f, .1f, 2, "Rotation multiplier while aiming over the shoulder.");
        ReadySeconds = Option(aim, "Ready time after firing", 5,
            "Seconds to keep the weapon raised after the last unzoomed shot.", new AcceptableValueRange<int>(1, 30));

        category = "5. Shift zoom";
        ShiftZoom = Option(aim, "Shift zoom", true, "Hold either Shift key during third-person RMB aim to zoom in.");
        ZoomDistance = Slider(aim, "Shift zoom distance", .2f, 0, 2.15f, "Extra metres forward, stopping at 0.05 m behind the pivot. Zero keeps the camera in place.");
        ZoomPower = Slider(aim, "Shift zoom magnification", 1.5f, 1, 3, "Optical zoom multiplier. Set to 1 for camera movement only.");
        ZoomTime = Slider(aim, "Shift zoom time", .25f, .05f, 1.5f, "Seconds to ease fully in or out.");

        category = "6. Crosshair";
        Shape = Option(reticle, "Crosshair style", CrosshairStyle.Dot, "Fixed center marker for unzoomed fire and shoulder aim.");
        Dot = CameraSlider(reticle, "Muzzle dot diameter", 4, 2, 14, "Dot diameter in pixels.");
        const string visibilityKey = "Crosshair visibility";
        const string previousKey = "Hide crosshair while holding RMB";
        CrosshairVisibility = Option(reticle, visibilityKey, AlwaysVisible,
            "Always visible shows the marker during hip fire, the ready timer and shoulder aim. Hide during RMB shows it only for hip fire and the ready timer. Low ready always hides it.",
            new AcceptableValueList<string>(AlwaysVisible, HideDuringRmb, HideAlways));
        if (saved != null && saved.Contains(previousKey))
        {
            var legacy = file.Bind(reticle, previousKey, false, "");
            if (legacy.Value && !saved.Contains(visibilityKey)) CrosshairVisibility.Value = HideDuringRmb;
            file.Remove(legacy.Definition);
        }

        category = "7. Movement";
        DirectionalWalk = Option(motion, "360 degree walking", false,
            "Turn toward camera-relative WASD movement while walking. Aiming and firing keep camera-facing strafing.");
        LimitHipFireSpeed = Option(motion, "Limit hip-fire walking speed", false,
            "Use the same walking speed as holding RMB from the first hip-fire shot until Ready time after firing expires. Each shot restarts the timer.");
        Acceleration = Slider(motion, "Acceleration time", .28f, .03f, .85f, "Seconds to build movement input.");
        Braking = Slider(motion, "Braking time", .19f, .02f, .6f, "Seconds to brake or plant before a reversal.");
        Turn = Slider(motion, "Patrol turn rate", 600, 100, 800, "Maximum turn in degrees per second.");
        WalkSmooth = Slider(motion, "360 walk turn smoothing", .24f, .06f, .35f,
            "Steering response time in seconds for 360 walking. Higher values give wider, softer turns.");
        SprintSmooth = Slider(motion, "Sprint turn smoothing", .24f, .06f, .35f,
            "Steering response time in seconds for sprinting. Higher values give wider turns. Works with either walking mode.");
        AimTurn = Slider(motion, "Aim turn rate", 650, 200, 1250, "Maximum turn toward the camera while raising the gun.");

        category = "8. Animation";
        Head = Slider(pose, "Head follow", 45, 0, 45, "Maximum added yaw in degrees.");
        Torso = Slider(pose, "Torso follow", 13, 0, 18, "Maximum added spine yaw in degrees.");
        Lean = Slider(pose, "Turn lean", 12, 0, 12, "Bank into a moving turn in degrees.");
        Blend = Slider(pose, "Body blend time", .4f, .025f, .4f, "Seconds of body and step smoothing.");
        Lower = Slider(pose, "Lower time", .44f, .1f, 1, "Seconds to settle into low ready.");
        Raise = Slider(pose, "Raise time", .23f, .06f, .65f, "Seconds to raise the weapon from low ready.");

        category = "9. Diagnostics";
        Diagnostics = Option("5. Diagnostics", "Log transitions", false, "Log view changes and input states to the BepInEx log.");
    }
}
