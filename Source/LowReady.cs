using EFT.Animations;
using UnityEngine;

namespace crazee.thirdpersonoverhaul;

internal sealed partial class Controller
{
    private bool pistol;
    private string carryTemplate;

    // Match the receiver, so a suppressor or an extended barrel on another
    // rifle cannot accidentally change its carry pose.
    private float PullbackCm => carryTemplate switch
    {
        "5a367e5dc4a282000e49738f" => 8f, // RSASS
        "5aafa857e5b5b00018480968" => 8f, // M1A
        _ => 0f
    };
    private float lowerPhase;
    private float sprintTime;

    private void UpdateLowReady()
    {
        if (Player.IsSprintEnabled)
        {
            // The input flag leads the hands animation. Keep the existing pose
            // during that gap, then hand the weapon over to the sprint clip.
            float delay = pistol ? .09f : .16f;
            float blend = pistol ? .18f : .22f;
            float previous = sprintTime;
            sprintTime += Time.deltaTime;
            float elapsed = sprintTime - Mathf.Max(delay, previous);
            if (elapsed > 0) lowerPhase = Mathf.Max(0, lowerPhase - elapsed / blend);
            return;
        }
        sprintTime = 0;
        if (CarryBlocked || Player.IsInPronePose)
        {
            lowerPhase = 0;
            return;
        }

        // Reverse along the same path when input changes mid-transition.
        float rate = Ready && !gun.IsInReloadOperation() ? -1f / settings.Raise.Value : 1f / settings.Lower.Value;
        lowerPhase = Mathf.Clamp(lowerPhase + Time.deltaTime * rate, 0, 1);
    }

    internal void ApplyLowReady(ProceduralWeaponAnimation animation)
    {
        if (lowerPhase <= 0 || !gun || animation.IsAiming || animation.IsMountedState ||
            Player.IsInPronePose || (CarryBlocked && !Player.IsSprintEnabled)) return;
        var hands = animation.HandsContainer;
        if (!hands || !hands.WeaponRootAnim) return;

        float t = lowerPhase;
        float drop = t * t * t * (10 + t * (6 * t - 15));
        float cant = drop * drop;
        float tuck = 4 * drop * (1 - drop);
        var root = hands.WeaponRootAnim;
        var pivot = hands.RotationCenter;
        Vector3 position, angles;
        if (pistol)
        {
            // Rotate close to the wrists. The native shoulder animation already
            // places both hands laterally. Local +Y draws the grip toward the PMC.
            pivot = default;
            var muzzle = gun.CurrentFireport?.Original;
            if (muzzle && muzzle.IsChildOf(root))
            {
                var grip = muzzle.position - gun.WeaponDirection * .16f - Vector3.up * .045f;
                pivot = Vector3.ClampMagnitude(root.InverseTransformPoint(grip), .15f);
            }
            position = new Vector3(0, .075f * drop, -.115f * drop - .012f * tuck);
            angles = new Vector3(29f * drop, 0, 0);
        }
        else
        {
            float side = cameraSide;
            float pull = PullbackCm * .01f;
            position = new Vector3(.024f * cant * side, (pull - .06f) * drop, -.032f * drop - .018f * tuck);
            angles = new Vector3(29f * drop, -7f * cant * side, -14f * cant * side);
        }

        // Keep the pivot fixed while rotating in the procedural hands frame.
        var offset = Quaternion.Euler(angles.x, 0, angles.z) * Quaternion.Euler(0, angles.y, 0);
        var previous = root.localRotation;
        var next = offset * previous;
        root.localPosition += position + previous * pivot - next * pivot;
        root.localRotation = next;
    }
}
