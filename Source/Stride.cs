using UnityEngine;

namespace crazee.thirdpersonoverhaul;

internal sealed partial class Controller
{
    private Transform chest;
    private Vector3 rawPosition, appliedChestPosition, filteredOffset;
    private Quaternion rawRotation, appliedChestRotation, filteredRotation;
    private int strideFrame = -1;
    private float lastLevel, lastTilt;
    private bool strideApplied;

    private void RestoreStride()
    {
        if (strideApplied && chest)
        {
            if ((chest.localPosition - appliedChestPosition).sqrMagnitude < .000001f)
                chest.localPosition = rawPosition;
            if (Quaternion.Angle(chest.localRotation, appliedChestRotation) < .05f)
                chest.localRotation = rawRotation;
        }
        strideApplied = false;
    }

    private void ResetStride()
    {
        RestoreStride();
        chest = null;
        strideFrame = -1;
    }

    // Filter the walking animation relative to the moving PMC before arm IK.
    // Leave the weapon transform and muzzle direction to the game.
    internal void SmoothStride()
    {
        if (strideFrame == Time.frameCount || Busy || Player.IsInPronePose || AimAlt || Mathf.Abs(LeanAmount()) > .01f ||
            Player.CustomAnimationsAreProcessing || Player.ProceduralWeaponAnimation.TurnAway.OverlapDepth > .001f)
            return;
        var bone = Player.PlayerBones.Ribcage?.Original;
        if (!bone) return;
        var heading = Quaternion.Euler(0, Player.Rotation.x, 0);
        var inverse = Quaternion.Inverse(heading);
        var offset = inverse * (bone.position - Player.Position);
        var rotation = inverse * bone.rotation;
        float level = Player.MovementContext.SmoothedPoseLevel;
        float tilt = Player.MovementContext.SmoothedTilt;
        bool reset = chest != bone || strideFrame != Time.frameCount - 1 ||
            Mathf.Abs(level - lastLevel) > .003f || Mathf.Abs(tilt - lastTilt) > .01f ||
            (offset - filteredOffset).sqrMagnitude > .04f || Quaternion.Angle(rotation, filteredRotation) > 20;
        chest = bone;
        strideFrame = Time.frameCount;
        lastLevel = level;
        lastTilt = tilt;
        float response = reset ? 1 : Smooth(1.45f, Time.deltaTime);
        filteredOffset = Vector3.Lerp(filteredOffset, offset, response);
        filteredRotation = reset ? rotation : Quaternion.Slerp(filteredRotation, rotation, response);
        float weight = Mathf.Clamp(stride * 3, 0, 1) * (1 - Noise);
        if (reset || weight < .01f) return;
        rawPosition = bone.localPosition;
        rawRotation = bone.localRotation;
        var shift = Vector3.ClampMagnitude(filteredOffset - offset, .095f);
        var target = Quaternion.RotateTowards(bone.rotation, heading * filteredRotation, 10f);
        bone.SetPositionAndRotation(bone.position + heading * shift * weight,
            Quaternion.Slerp(bone.rotation, target, weight));
        appliedChestPosition = bone.localPosition;
        appliedChestRotation = bone.localRotation;
        strideApplied = true;
    }
}
