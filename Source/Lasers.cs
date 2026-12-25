using System;
using System.Collections.Generic;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace crazee.thirdpersonoverhaul;

internal sealed class LaserFovPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(LaserBeam).GetMethod(nameof(LaserBeam.TryGetFovCompensation));

    [PatchPostfix]
    private static void Postfix(LaserBeam __instance, ref bool __result)
    {
        if (__result && Plugin.Active?.SkipLaserCompensation(__instance) == true)
            __result = false;
    }
}

internal sealed partial class Controller
{
    internal IntPtr RenderingLaser { get; private set; }
    private Transform laserRoot;
    private Transform laserMuzzle;
    private Il2CppArrayBase<LaserBeam> lasers;
    private float scanLasersAt;
    private int laserFrame = -1;
    private readonly List<(Light light, float intensity)> hiddenLaserLights = new();

    // Replay the visual part of a re-equip in Update, before the native
    // LateUpdate and render passes. Never switch hands or change LightMod.
    private void RefreshSpawnLasers()
    {
        try
        {
            if (lasers == null || lasers.Length == 0 || !Third || !gun || gun != Player.HandsController ||
                !laserMuzzle || !laserRoot || laserMuzzle != gun.CurrentFireport?.Original ||
                laserRoot != HeldLaserRoot(laserMuzzle)) return;

            foreach (var laser in lasers)
            {
                if (!laser || !laser.isActiveAndEnabled || !laser.transform.IsChildOf(laserRoot)) continue;
                spawnLaserPending = false;
                var device = laser.GetComponentInParent<TacticalComboVisualController>();
                bool localBefore = laser._isYourPlayer;
                if (device && device.transform.IsChildOf(laserRoot))
                    device.SetPointOfView(EFT.EPointOfView.ThirdPerson);
                if (!laser || !laser.isActiveAndEnabled) continue;

                // Re-register the same beam with RenderStack via Unity's
                // disable/enable callbacks, without activating any other mode.
                try { laser.enabled = false; }
                finally { if (laser) laser.enabled = true; }
                Plugin.Logger.LogInfo($"Spawn laser re-equipped at low ready. Local owner {localBefore} -> {laser._isYourPlayer}, active={laser.isActiveAndEnabled}, beam={laser._beamInfo != null}");
            }
            if (!spawnLaserPending) scanLasersAt = 0;
        }
        catch (Exception error)
        {
            spawnLaserPending = false;
            Plugin.Logger.LogWarning("Starting laser re-equip skipped. " + error);
        }
    }

    private Transform HeldLaserRoot(Transform muzzle)
    {
        var root = gun._weaponPrefab ? gun._weaponPrefab.transform : gun.WeaponRoot;
        // The held model and its muzzle can finish assembling on different
        // frames. Follow the hierarchy containing the live fireport.
        if (muzzle && root && !muzzle.IsChildOf(root) && gun.WeaponRoot && muzzle.IsChildOf(gun.WeaponRoot))
            root = gun.WeaponRoot;
        return root;
    }

    internal bool SkipLaserCompensation(LaserBeam laser)
    {
        if (RenderingLaser == laser.Pointer) return true;
        // The spawn weapon can still run its first-person update before the
        // camera pass. Only suppress that correction on the held low-ready gun.
        return Third && lowerPhase > 0 && gun && gun == Player.HandsController &&
            laserRoot && laser && laser.transform.IsChildOf(laserRoot);
    }

    private void RestoreLaserLights()
    {
        foreach (var (light, intensity) in hiddenLaserLights)
            if (light && light.intensity == 0f) light.intensity = intensity;
        hiddenLaserLights.Clear();
    }

    // Run after both the procedural hands pose and the final shoulder camera.
    // Let Tarkov calculate beam length, surface hit, dot and lighting together.
    internal void RenderLasers()
    {
        if (laserFrame == Time.frameCount || !gun || gun != Player.HandsController || !Third) return;
        laserFrame = Time.frameCount;
        try
        {
            var muzzle = gun.CurrentFireport?.Original;
            var root = HeldLaserRoot(muzzle);
            if (!root) return;
            if (root != laserRoot || muzzle != laserMuzzle || Now >= scanLasersAt)
            {
                laserRoot = root;
                laserMuzzle = muzzle;
                lasers = root.GetComponentsInChildren<LaserBeam>(true);
                scanLasersAt = Now + .5f;
            }
            if (lasers == null || lasers.Length == 0) return;
            Vector3? target = null;
            foreach (var laser in lasers)
            {
                if (!laser || !laser.isActiveAndEnabled || !laser.transform.IsChildOf(root)) continue;
                if (AlignLaser && MouseCaptured && !Player.IsInventoryOpened)
                    target ??= CenterTarget();
                RenderLaser(laser, muzzle, target);
            }
        }
        catch (Exception error)
        {
            lasers = null;
            scanLasersAt = Now + 3f;
            Plugin.Logger.LogWarning("Third-person laser refresh: " + error);
        }
    }

    private void RenderLaser(LaserBeam laser, Transform muzzle, Vector3? target)
    {
        var emitter = laser.transform;
        var origin = emitter.position;
        var localRotation = emitter.localRotation;
        var rayStart = laser.RayStart;
        var bore = gun.WeaponDirection.normalized;
        var aim = target.GetValueOrDefault() - origin;
        bool converge = target.HasValue && muzzle && Vector3.Dot(aim, bore) > .01f;
        bool rotateEmitter = converge || (!target.HasValue && lowerPhase > 0 && muzzle && bore.sqrMagnitude > .5f);
        var light = laser._light;
        Vector3? lightPosition = null;
        RenderingLaser = laser.Pointer;
        try
        {
            if (rotateEmitter)
            {
                // Use the animated muzzle axis at low ready, keeping the laser's
                // physical offset. Only a centered shot or shoulder aim converges.
                var desired = converge ? aim.normalized : ClosestAxis(muzzle, bore);
                var axis = ClosestAxis(emitter, bore);
                emitter.rotation = Quaternion.FromToRotation(axis, desired) * emitter.rotation;
                if (converge) laser.RayStart = 0f;
            }
            laser.LateUpdate();
            if (rotateEmitter && light && light.transform.IsChildOf(emitter))
                lightPosition = light.transform.position;
        }
        finally
        {
            RenderingLaser = IntPtr.Zero;
            if (rotateEmitter && emitter)
            {
                emitter.localRotation = localRotation;
                if (converge) laser.RayStart = rayStart;
                if (lightPosition.HasValue && light) light.transform.position = lightPosition.Value;
            }
        }
        var beam = laser._beamInfo;
        if (!converge || beam == null) return;
        // Keep one impact marker when Tarkov supplies both a projected light
        // and a RenderStack point for the same converged laser.
        if (beam.DrawPoint && light && light.enabled && light.intensity > 0f)
        {
            hiddenLaserLights.Add((light, light.intensity));
            light.intensity = 0f;
        }

        // Trim only the visible segment, after the ray has tested the entire
        // path from the real emitter. Near cover still receives the laser dot.
        var direction = aim.normalized;
        float skip = LaserClearance(muzzle.position - origin, bore, direction);
        if (skip <= 0) return;
        skip = Mathf.Min(skip, beam.Distance);
        beam.BeamTransform = Matrix4x4.Translate(direction * skip) * beam.BeamTransform;
        beam.Distance = Mathf.Max(0, beam.Distance - skip);
    }

    private static Vector3 ClosestAxis(Transform transform, Vector3 bore)
    {
        var axis = transform.forward;
        var up = transform.up;
        var right = transform.right;
        if (Mathf.Abs(Vector3.Dot(up, bore)) > Mathf.Abs(Vector3.Dot(axis, bore))) axis = up;
        if (Mathf.Abs(Vector3.Dot(right, bore)) > Mathf.Abs(Vector3.Dot(axis, bore))) axis = right;
        return Vector3.Dot(axis, bore) < 0 ? -axis : axis;
    }

    internal static float LaserClearance(Vector3 toMuzzle, Vector3 bore, Vector3 direction)
    {
        // Held attachments don't reliably have physics colliders. Approximate
        // the barrel and suppressor with a 3 cm radius cylinder to the fireport.
        const float radius = .03f;
        float depth = Vector3.Dot(toMuzzle, bore);
        float forward = Vector3.Dot(direction, bore);
        if (depth <= 0 || forward <= .01f) return 0;
        float exit = depth / forward;
        var offset = toMuzzle - bore * depth;
        var lateral = direction - bore * forward;
        float closest = lateral.sqrMagnitude > .00000001f
            ? Mathf.Clamp(Vector3.Dot(offset, lateral) / lateral.sqrMagnitude, 0, exit)
            : 0;
        return (offset - lateral * closest).sqrMagnitude <= radius * radius ? exit + .005f : 0;
    }
}
