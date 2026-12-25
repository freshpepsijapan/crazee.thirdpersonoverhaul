using EFT;
using EFT.InputSystem;
using UnityEngine;
using Firearm = EFT.Player.FirearmController;

namespace crazee.thirdpersonoverhaul;

internal sealed partial class Controller
{
    private readonly Settings settings;
    public readonly Player Player;
    public bool Third { get; private set; }
    private Firearm gun;
    private bool sightsDirty, refreshAds;
    private readonly bool initialLeft;
    private bool left, aiming, rmbDown, adsPressHeld, trigger, queued, aimPose;
    private bool savedCollider;
    internal bool ShoulderAds { get; private set; }
    private bool walkSlowed;
    private float aimSpeed;
    private Collider collider;
    private float pressedAt, shotDeadline, adsSince;
    private Vector3 carryOffset;
    private float carryLevel, carryTilt, carryYaw;
    private bool carryValid;

    // Keep the pre-shot framing relative to the moving player, including the raise and ready timer.
    private Vector3 CarryAnchor(Vector3 head, float level, float tilt)
    {
        if (ShoulderAds) { carryValid = false; return head; }
        if (!carryValid || !Ready || Mathf.Abs(level - carryLevel) > .005f ||
            Mathf.Abs(tilt - carryTilt) > .01f || Mathf.Abs(head.y - carryOffset.y) > .3f)
        {
            carryYaw = Player.Rotation.x;
            carryOffset = head;
            carryLevel = level;
            carryTilt = tilt;
            carryValid = true;
        }
        // Rotate the original horizontal offset with the PMC, never with recoil or free look.
        var horizontal = RotatePlanar(new Vector2(carryOffset.x, carryOffset.z),
            Mathf.DeltaAngle(carryYaw, Player.Rotation.x));
        return new Vector3(horizontal.x, carryOffset.y, horizontal.y);
    }

    private float lastUnaimedShot = float.NegativeInfinity;
    private static float reservedUntil = -1;
    private float Now => Time.unscaledTime;
    private bool PostShotReady => Now - lastUnaimedShot < settings.ReadySeconds.Value;
    private bool Ready => aiming || trigger || queued || PostShotReady;
    internal bool CenteredFire => Third && aimPose && Ready && lowerPhase <= 0;
    private bool AlignLaser => CenteredFire && (ShoulderAds || PostShotReady);
    private bool ShowCrosshair => CenteredFire && settings.CrosshairVisibility.Value switch
    {
        Settings.HideAlways => false,
        Settings.HideDuringRmb => !ShoulderAds,
        _ => true
    };
    private bool CameraRecoil => ShoulderAds || (CenteredFire && PostShotReady);
    private const float ShakeScale = .01f;
    internal float Noise => ShoulderAds ? ShakeScale : 1f;
    private bool PlacingMarker => Player._beaconPlacer && Player._beaconPlacer.isActiveAndEnabled;
    private bool HandsBlocked => !gun || PlacingMarker || Player.MovementContext.IsAnimatorInteractionOn || Player.MovementContext.BlindFire != 0;
    private float inventoryUntil = float.NegativeInfinity;
    private bool CarryBlocked
    {
        get
        {
            if (!gun || PlacingMarker || Player.MovementContext.BlindFire != 0) return true;
            // The inventory flag and hand-input lock can change on different frames.
            if (Player.IsInventoryOpened || !MouseCaptured) return false;
            return Player.MovementContext.IsAnimatorInteractionOn ||
                (!Player.StateIsSuitableForHandInput && Now > inventoryUntil && !gun.IsInReloadOperation());
        }
    }
    private bool Busy => HandsBlocked || !Player.StateIsSuitableForHandInput || gun.IsInReloadOperation();

    internal Controller(Player player, Settings config)
    {
        Player = player;
        settings = config;
        initialLeft = player.MovementContext.LeftStanceEnabled;
    }

    internal static bool MouseCaptured => !Cursor.visible || Cursor.lockState == CursorLockMode.Locked;
    internal static bool CanControl(Player player) => Application.isFocused && MouseCaptured &&
        !player.IsInventoryOpened && player.MovementContext != null && !player.MovementContext.IsAxesIgnored &&
        !player.MovementContext.IsInMountedState && !player.MovementContext.StationaryWeapon &&
        (int)player.BtrState == 0 && !player.IsInBufferZone && Time.timeScale > 0;

    internal static bool ReservedCommand(ECommand command)
    {
        if (command == ECommand.ResetLookDirection) return true;
        if (command == ECommand.ToggleSprinting && Plugin.Active?.ShoulderAds == true &&
            Plugin.Options.ShiftZoom.Value) return true;
        if (command == ECommand.ChangeScopeMagnification && Plugin.Active?.ShoulderAds == true &&
            (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))) return true;
        // Drive owns these two presses while aiming. Avoid toggling twice when
        // Tarkov also recognizes the chord. Native release commands still pass.
        if (Plugin.Active?.AimAlt == true &&
            ((command == ECommand.ToggleStepRight && Input.GetKey(KeyCode.E)) ||
             (command == ECommand.ToggleStepLeft && Input.GetKey(KeyCode.Q)))) return true;
        if ((Plugin.Options.View.Value == KeyCode.V || Plugin.Options.Shoulder.Value == KeyCode.V) &&
            (Input.GetKey(KeyCode.V) || Input.GetKeyUp(KeyCode.V)))
            reservedUntil = Time.unscaledTime + .32f;
        if (command is ECommand.SelectKnife or ECommand.QuickKnifeKick or ECommand.ChangePointOfView)
            return Time.unscaledTime < reservedUntil;
        return Plugin.Active?.Third == true && command is ECommand.LeftStanceToggle or ECommand.SetLeftStance;
    }

    private void Trace(string message)
    {
        if (settings.Diagnostics.Value) Plugin.Logger.LogInfo(message);
    }

    private bool spawnLaserPending;

    internal void Enter(bool firstThirdView = false)
    {
        TrackWeapon();
        spawnLaserPending = firstThirdView;
        if (gun && gun.IsAiming) gun.SetAim(false);
        SwitchView(true);
        if (left) SwapShoulder();
    }

    private void TrackWeapon()
    {
        var current = Player.HandsController as Firearm;
        if (gun == current) return;
        if (gun) spawnLaserPending = false; // A real swap supersedes the visual reset.
        CancelInput();
        gun = current;
        sightsDirty = true;
        pistol = gun && gun.Weapon?.WeapClass == "pistol";
        carryTemplate = gun && !pistol ? gun.Weapon?.TemplateId.ToString() : null;
        if (!Third && adsSince > 0)
            SwitchView(true);
    }

    private void SwitchView(bool third)
    {
        ClearStowed();
        RestoreVisibility();
        ResetVisuals();
        CancelInput();
        Third = third;
        // Camera cleanup is independent of the NVG override. Never re-enable
        // the green pass between the shoulder camera and the sight camera.
        if (Plugin.Active == this) UpdateGoggles();
        velocity = Vector2.zero;
        follow = bank = stride = 0;
        lastDrive = -1;
        if (third)
        {
            if (gun && gun.IsTriggerPressed) gun.SetTriggerPressed(false);
            yaw = Player.Rotation.x;
            pitch = Mathf.Clamp(Player.Rotation.y, -70, 70);
            Player.ResetLookDirection(true);
            collider = Player.POM ? Player.POM.CameraCollider : null;
            savedCollider = collider && collider.enabled;
            Player.PointOfView = EPointOfView.ThirdPerson;
            if (collider) collider.enabled = false;
            ConfigureHands();
            left = Player.MovementContext.LeftStanceEnabled;
            cameraSide = left ? -1 : 1;
            cameraInitialized = false;
            Trace("Third person");
        }
        else
        {
            if (collider) collider.enabled = savedCollider;
            collider = null;
            Player.PointOfView = EPointOfView.FirstPerson;
            if (Player.ProceduralWeaponAnimation)
            {
                Player.ProceduralWeaponAnimation.PointOfView = EPointOfView.FirstPerson;
                Player.ProceduralWeaponAnimation.TurnAway.PointOfView = EPointOfView.FirstPerson;
                RestoreSights();
            }
        }
    }

    // A firearm equipped while the PMC was in third person can have stale sight
    // references. Recollect only after a hands change, once back in first person.
    private void RestoreSights()
    {
        var animation = Player.ProceduralWeaponAnimation;
        if (!gun || !animation || gun != Player.HandsController || Busy) return;
        if (sightsDirty)
        {
            animation.FindAimTransforms();
            gun.ValidateCurrentScopeIndex();
            sightsDirty = false;
        }
        animation.UpdateOptics(true);
    }

    private void ConfigureHands()
    {
        // Keep the procedural hand transforms on the player. Only the render camera rotates.
        var animation = Player.ProceduralWeaponAnimation;
        if (!animation) return;
        // Only firearms need crazee.thirdpersonoverhaul's procedural first-person strategy.
        var view = gun && !PlacingMarker ? EPointOfView.FirstPerson : EPointOfView.ThirdPerson;
        if (animation.PointOfView != view) animation.PointOfView = view;
        animation.TurnAway.PointOfView = EPointOfView.ThirdPerson;
    }

    private void SwapShoulder()
    {
        if (!gun || Busy || Player.IsSprintEnabled) return;
        gun.ChangeLeftStance();
        left = Player.MovementContext.LeftStanceEnabled;
        Trace("Requested weapon and camera shoulder change");
    }

    internal bool Consume(ECommand command)
    {
        if (!gun || gun != Player.HandsController || PlacingMarker || Player.MovementContext.IsAnimatorInteractionOn)
            return false;
        if (command is ECommand.ToggleAlternativeShooting or ECommand.EndAlternativeShooting or ECommand.PressAlternativeShooting) return true;
        if (!Third || !gun) return false;
        if (command is ECommand.NextTacticalDevice or ECommand.ToggleTacticalDevice)
            return HandleTacticalChord();
        if (command == ECommand.EndShooting)
        {
            Release();
            // Let the game also release a shot begun in normal first person.
            return false;
        }
        if (command != ECommand.ToggleShooting) return false;
        if (!CanControl(Player) || Busy || trigger || queued) return true;
        queued = true;
        shotDeadline = Now + 1.05f;
        if (Player.IsSprintEnabled) Player.EnableSprint(false);
        return true;
    }

    private void Release()
    {
        if (trigger && gun) gun.SetTriggerPressed(false);
        trigger = false;
    }

    private void CancelInput(bool keepCarry = false)
    {
        ReleaseStep();
        refreshAds = false;
        carryValid = false;
        if (!keepCarry) lowerPhase = 0;
        focusPhase = 0;
        sprintTime = 0;
        if (directionalSprint && Player && !Player._isDeadAlready && Player.IsSprintEnabled)
            Player.EnableSprint(false);
        directionalSprint = false;
        wasWalking = false;
        steeringRate = 0;
        walkGap = 0;
        sprintGap = 0;
        SetShoulderAds(false);
        SetWalkSlowdown(false);
        Release();
        SetAimPose(false);
        queued = adsPressHeld = rmbDown = aiming = false;
        lastUnaimedShot = float.NegativeInfinity;
    }

    internal void RecordUnaimedShot()
    {
        if (!Third || aiming) return;
        lastUnaimedShot = Now;
        if (settings.LimitHipFireSpeed.Value && gun) SetWalkSlowdown(true);
    }

    private void SetShoulderAds(bool enabled)
    {
        if (ShoulderAds == enabled) return;
        ShoulderAds = enabled;
        if (!enabled) ResetStride();
    }

    // Both modes share one native movement limit, even when switching directly
    // from point shooting to shoulder aim. Keep camera and pose state separate.
    private void SetWalkSlowdown(bool enabled)
    {
        if (walkSlowed == enabled) return;
        if (enabled) aimSpeed = .33f + (gun.BuffInfo?.AimMovementSpeed ?? 0f);
        walkSlowed = enabled;
        if (Player && !Player._isDeadAlready)
            Player.MovementContext?.SetAimingSlowdown(enabled, aimSpeed);
    }

    private void SetAimPose(bool value)
    {
        if (value == aimPose) return;
        aimPose = value;
        // This is the body animator only. Optics and the FP aiming plane are driven by SetAim.
        if (Player && !Player._isDeadAlready) Player.PlayerAnimator?.SetAiming(value);
    }

    private void AimDownSights(bool fromPress = false)
    {
        if (!gun || Busy) return;
        if (Player.IsSprintEnabled) Player.EnableSprint(false);
        Player.Rotate(new Vector2(Mathf.DeltaAngle(Player.Rotation.x, yaw), pitch - Player.Rotation.y), true);
        SwitchView(false);
        adsSince = Now;
        adsPressHeld = fromPress && Input.GetMouseButton(1) && !Input.GetMouseButtonUp(1);
        gun.SetAim(true);
        refreshAds = true;
        Trace("First person ADS");
    }

    private void ReadAim()
    {
        if (Input.GetMouseButtonDown(1) && gun)
        {
            if (settings.FirstPersonRmb.Value)
            {
                AimDownSights(true);
                return;
            }
            rmbDown = true;
            pressedAt = Now;
        }
        if (!rmbDown) return;
        if (Input.GetMouseButtonUp(1))
        {
            bool tap = !aiming && Now - pressedAt < settings.Hold.Value;
            rmbDown = aiming = false;
            if (tap) AimDownSights();
            else Trace("Released shoulder aim");
        }
        else if (!Input.GetMouseButton(1)) rmbDown = aiming = false;
        else if (!aiming && Now - pressedAt >= settings.Hold.Value)
        {
            aiming = true;
            lastUnaimedShot = float.NegativeInfinity;
            if (Player.IsSprintEnabled) Player.EnableSprint(false);
            Trace("Shoulder aim");
        }
    }

    private void UpdateFire()
    {
        if (trigger && (!Input.GetMouseButton(0) || Busy)) Release();
        if (!queued) return;
        if (Busy || Now > shotDeadline || Player.MovementContext.BlockFirearms)
        {
            queued = false;
            return;
        }
        if (lowerPhase > 0 || Player.IsSprintEnabled || !gun.CanPressTrigger() || gun.CurrentFireport == null ||
            !gun.CurrentFireport.Original || gun.WeaponDirection.sqrMagnitude < .01f) return;
        // Wait for the PMC to turn, independently of animated barrel sway.
        if (!aiming && (Mathf.Abs(Mathf.DeltaAngle(Player.Rotation.x, yaw)) > 6f ||
            Mathf.Abs(Player.Rotation.y - pitch) > 6f)) return;
        queued = false;
        trigger = true;
        gun.SetTriggerPressed(true);
    }

    internal void Update(bool swapShoulder = false)
    {
        RestoreLaserLights();
        ReleaseFocus();
        RestoreStride();
        RestoreEye();
        neckOffset.Restore();
        spineOffset.Restore();
        if (Player.MovementContext.IsInMountedState || Player.MovementContext.StationaryWeapon ||
            (int)Player.BtrState != 0 || Player.IsInBufferZone)
        {
            Dispose();
            return;
        }
        TrackWeapon();
        if (Third) UpdateStowed();
        else UpdateGoggles();
        if (Player.IsInventoryOpened) inventoryUntil = Now + .2f;
        if (!CanControl(Player))
        {
            if (adsPressHeld)
            {
                if (gun) gun.SetAim(false);
                SwitchView(true);
            }
            else CancelInput(keepCarry: Third);
            if (Third && gun && !PlacingMarker)
            {
                ConfigureHands();
                UpdateLowReady();
            }
            velocity = Vector2.zero;
            return;
        }
        if (!Third)
        {
            bool released = adsPressHeld && (Input.GetMouseButtonUp(1) || !Input.GetMouseButton(1));
            if (released) adsPressHeld = false;
            bool endHold = released && (!Input.GetMouseButtonUp(1) || Now - adsSince >= settings.Hold.Value);
            if (endHold || Input.GetMouseButtonDown(1) || !gun || (!gun.IsAiming && Now - adsSince > .35f))
            {
                if (gun) gun.SetAim(false);
                SwitchView(true);
            }
            else if (refreshAds && gun.IsAiming && Player.ProceduralWeaponAnimation && !Busy)
            {
                RestoreSights();
                refreshAds = false;
            }
            return;
        }
        ConfigureHands();
        if (gun && gun.IsAiming) gun.SetAim(false);
        if (swapShoulder) SwapShoulder();
        left = Player.MovementContext.LeftStanceEnabled;
        if (PlacingMarker || Player.MovementContext.IsAnimatorInteractionOn)
        {
            rmbDown = aiming = queued = false;
            Release();
        }
        else ReadAim();
        if (!Third) return;
        bool available = !Busy && !Player.IsSprintEnabled;
        if (!available) lastUnaimedShot = float.NegativeInfinity;
        SetShoulderAds(aiming && rmbDown && available);
        SetWalkSlowdown(ShoulderAds || (settings.LimitHipFireSpeed.Value && PostShotReady));
        if (ShoulderAds) HandleTacticalChord();
        UpdateFocus();
        if (!ShoulderAds) ReleaseStep();
        SetAimPose(Ready && available);
        UpdateLowReady();
        UpdateFire();
        if (spawnLaserPending && available && !Ready && lowerPhase >= .99f)
            RefreshSpawnLasers();
    }

    internal void Dispose()
    {
        Plugin.Active = null;
        RestoreLaserLights();
        RestoreGoggles();
        ClearStowed();
        RestoreVisibility();
        ResetVisuals();
        CancelInput();
        if (!Player || Player._isDeadAlready) return;
        if (!Third && gun && gun.IsAiming) gun.SetAim(false);
        if (Third) SwitchView(false);
        if (gun && Player.MovementContext.LeftStanceEnabled != initialLeft) gun.ChangeLeftStance();
        Trace("Returned to normal first person");
    }
}
