using EFT;
using UnityEngine;

namespace crazee.thirdpersonoverhaul;

internal sealed partial class Controller
{
    private float yaw, pitch, follow, bank, stride;
    private Vector2 velocity;
    private int lastDrive = -1;
    private bool directionalSprint;
    private float sprintGap, walkGap;
    private bool wasWalking;
    private float steeringRate, walkHeading;

    // Integrate a critically damped turn. Carry angular velocity across key changes
    // so reversing the requested heading doesn't instantly reverse the body.
    private float SmoothTurn(float error, float limit, float dt, bool sprint = false)
    {
        if (Mathf.Abs(error) > 165 && Mathf.Abs(steeringRate) > 10 && error * steeringRate < 0)
            error += error < 0 ? 360 : -360;
        float omega = 2f / (sprint ? settings.SprintSmooth.Value : settings.WalkSmooth.Value);
        // Bound the spring's target as well as its speed on large reversals.
        float horizon = 2f * limit / omega;
        error = Mathf.Clamp(error, -horizon, horizon);
        float decay = Mathf.Exp(-omega * dt);
        float prior = steeringRate;
        float impulse = (omega * error - prior) * dt;
        steeringRate = Mathf.Clamp((prior + omega * impulse) * decay, -limit, limit);
        float step = error - (error + impulse) * decay;
        float bound = limit * dt;
        return Mathf.Clamp(step, -bound, bound);
    }
    private readonly BoneOffset neckOffset = new(), spineOffset = new();

    // Remove only offsets which are still present. A fresh animator write takes precedence.
    private sealed class BoneOffset
    {
        private Transform bone;
        private Quaternion before, after;

        public void Apply(Transform target, Vector3 heading, float twist, float roll)
        {
            Restore();
            if (!target || Mathf.Abs(twist) + Mathf.Abs(roll) < .01f) return;
            bone = target;
            before = target.localRotation;
            target.rotation = Quaternion.AngleAxis(twist, Vector3.up) *
                              Quaternion.AngleAxis(roll, heading) * target.rotation;
            after = target.localRotation;
        }

        public void Restore()
        {
            if (bone && Quaternion.Angle(after, bone.localRotation) < .05f) bone.localRotation = before;
            bone = null;
        }
    }

    private static Vector2 RotatePlanar(Vector2 v, float degrees)
    {
        float a = degrees * Mathf.Deg2Rad;
        float c = Mathf.Cos(a), s = Mathf.Sin(a);
        return new Vector2(c * v.x + s * v.y, c * v.y - s * v.x);
    }

    private static float Heading(Vector2 v) => Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;
    private static float Smooth(float rate, float dt) => 1 - Mathf.Exp(-rate * dt);

    private int heldStep;
    private bool AimAlt => ShoulderAds && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt));
    private static int Axis(KeyCode leftKey, KeyCode rightKey) =>
        (Input.GetKey(rightKey) ? 1 : 0) - (Input.GetKey(leftKey) ? 1 : 0);

    private void ReleaseStep()
    {
        int side = heldStep;
        heldStep = 0;
        if (side != 0 && Player && !Player._isDeadAlready) Player.ReturnFromStep(side);
    }

    private void AimLean(ref Vector2 raw, ref float lean)
    {
        bool alt = AimAlt && !Player.IsInPronePose && !Busy;
        int step = alt ? Axis(KeyCode.Q, KeyCode.E) : 0;
        if (step != heldStep)
        {
            ReleaseStep();
            if (step != 0 && Mathf.Abs(Player.MovementContext.GetSidestep()) < .01f)
            {
                heldStep = step;
                Player.ToggleStep(step);
            }
        }
        if (!alt) return;
        int slow = Axis(KeyCode.A, KeyCode.D);
        if (slow == 0 && step == 0) return;
        // A/D controls tilt here. Residual lateral input cancels a stationary peek.
        raw.x = 0;
        if (step == 0 && Mathf.Abs(lean) < .001f) lean = slow;
        if (Mathf.Abs(raw.y) < .001f) velocity = Vector2.zero;
    }

    internal float LeanAmount()
    {
        var context = Player.MovementContext;
        float tilt = context.SmoothedTilt / 5f;
        float step = context.GetSidestep() * .65f;
        return Mathf.Clamp(Mathf.Abs(step) > Mathf.Abs(tilt) ? step : tilt, -1, 1);
    }

    public void Drive(Vector2 raw, Vector2 turn, float lean = 0)
    {
        if (lastDrive == Time.frameCount) return;
        lastDrive = Time.frameCount;
        AimLean(ref raw, ref lean);
        float dt = Mathf.Clamp(Time.deltaTime, .0001f, .08f);
        var delta = Player.CurrentManagedState.ClampRotation(new Vector3(turn.x, turn.y, 0));
        float sensitivity = ShoulderAds ? settings.AimSensitivity.Value : settings.Sensitivity.Value;
        yaw = Mathf.Repeat(yaw + delta.x * sensitivity, 360);
        pitch = Mathf.Clamp(pitch + delta.y * sensitivity, -70, 70);
        var facing = Player.Rotation;
        var intent = RotatePlanar(Vector2.ClampMagnitude(raw, 1), yaw);
        bool hasInput = intent.sqrMagnitude > .001f;
        // Keep Shift intent through a pivot. Native sprint can only start once
        // the requested world direction becomes forward in the PMC's frame.
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        // Bridge a short gap between releasing one direction and pressing the next.
        bool coasting = shift && directionalSprint && Player.IsSprintEnabled && !hasInput && !Ready;
        sprintGap = coasting ? sprintGap + dt : 0;
        if (coasting && sprintGap <= .08f)
        {
            intent = RotatePlanar(new Vector2(0, 1), facing.x);
            hasInput = true;
        }
        if (shift && hasInput && !trigger && !queued)
        {
            lastUnaimedShot = float.NegativeInfinity;
            if (!ShoulderAds) SetWalkSlowdown(false);
        }
        bool requested = shift && hasInput && !Ready && !Player.IsInPronePose &&
            Player.MovementContext.BlindFire == 0;
        if (directionalSprint && !requested && Player.IsSprintEnabled) Player.EnableSprint(false);
        directionalSprint = requested;
        bool sprinting = Player.IsSprintEnabled || requested;
        bool direct = Ready || (!sprinting && (Player.HandsController is Player.BaseGrenadeHandsController || PlacingMarker));
        bool canWalk = settings.DirectionalWalk.Value && !sprinting && !direct &&
            !Player.IsInPronePose && Player.MovementContext.BlindFire == 0;
        // Keep a short key-change gap from resetting the turn, even with fast braking.
        walkGap = canWalk && wasWalking && !hasInput ? walkGap + dt : 0;
        if (walkGap > 0 && walkGap <= .06f && velocity.sqrMagnitude > .0001f)
        {
            intent = RotatePlanar(new Vector2(0, velocity.magnitude), walkHeading);
            hasInput = true;
        }
        bool walking = wasWalking = canWalk && hasInput;
        float targetYaw = facing.x;
        if (hasInput) targetYaw = sprinting || walking ? Heading(intent) : yaw;
        if (walking) walkHeading = targetYaw;
        else if (!sprinting || direct || !hasInput) steeringRate = 0;
        float targetPitch = 0;
        if (direct)
        {
            targetYaw = yaw;
            targetPitch = pitch;
        }
        float error = Mathf.DeltaAngle(facing.x, targetYaw);
        bool running = Player.IsSprintEnabled && hasInput && !Ready;
        bool arc = walking && velocity.sqrMagnitude > .0001f;
        bool plant = (requested || (walking && !arc)) && !running && Mathf.Abs(error) > 40;
        if (Ready && Player.IsSprintEnabled) Player.EnableSprint(false);

        // Brake in world space before changing feet. Camera rotation never rotates stored momentum.
        bool reversing = Vector2.Dot(intent, velocity) < -.01f;
        bool braking = reversing || !hasInput || plant;
        float duration = braking ? settings.Braking.Value : settings.Acceleration.Value;
        float rate = direct ? settings.AimTurn.Value : settings.Turn.Value;
        if (running) rate *= Mathf.Lerp(.68f, .9f, Mathf.Clamp((Mathf.Abs(error) - 90) / 90, 0, 1));
        if (walking) rate *= .8f;
        float desiredTurn = direct ? error : error * Smooth(3 / settings.Blend.Value, dt);
        float yawStep = walking || running || requested
            ? SmoothTurn(error, rate, dt, !walking)
            : Mathf.Clamp(desiredTurn, -rate * dt, rate * dt);
        float pitchStep = Mathf.Clamp(targetPitch - facing.y, -rate * dt, rate * dt);
        // Run forward along the turning body. Lateral or negative local input
        // would force Tarkov out of its sprint state during the turn.
        // Steer speed and heading separately so even a reversal keeps a forward stride.
        bool forward = running || (walking && !plant);
        float speed = running ? 1f : velocity.magnitude;
        if (walking && !plant)
            speed += Mathf.Clamp(intent.magnitude - speed, -dt / settings.Braking.Value, dt / settings.Acceleration.Value);
        velocity = forward
            ? RotatePlanar(new Vector2(0, speed), facing.x + yawStep)
            : Vector2.MoveTowards(velocity, braking ? Vector2.zero : intent, dt / duration);
        if (Player.MovementContext.BlindFire == 0)
        {
            var local = forward ? new Vector2(0, speed) : RotatePlanar(velocity, -facing.x);
            Player.Move(local.sqrMagnitude > .0001f ? local : Vector2.zero);
            if (requested && !plant && !Player.IsSprintEnabled && local.y > .55f &&
                Player.MovementContext.CanSprint)
                Player.EnableSprint(true);
        }
        Player.Rotate(new Vector2(yawStep, pitchStep), true);
        Player.SlowLean(lean);
        float blend = Smooth(1 / settings.Blend.Value, dt);
        float offset = Mathf.DeltaAngle(facing.x, yaw);
        float look = direct ? 0 : Mathf.Sin(offset * Mathf.Deg2Rad);
        // Keep the head close to the travel direction while walking. Slow idle
        // follow settings otherwise leave the torso twisted through the next turn.
        float bodyBlend = walking ? Smooth(2f / settings.WalkSmooth.Value, dt) : blend;
        follow = Mathf.Lerp(follow, walking ? .25f * look : look, bodyBlend);
        float roll = direct ? 0 : -velocity.magnitude * yawStep / (rate * dt);
        bank = Mathf.Lerp(bank, walking ? .65f * roll : roll, bodyBlend);
        stride = Mathf.Lerp(stride, velocity.magnitude, blend);
    }

    public void LimitSpeed(MovementContext context)
    {
        if (context == null || context.Pointer != Player.MovementContext.Pointer ||
            Time.frameCount - lastDrive > 1 || context.IsSprintEnabled || context.IsAxesIgnored) return;
        // The native walk state normalizes input. Limit the animator's actual speed envelope as well.
        float amount = Mathf.Max(velocity.magnitude, stride);
        if (amount >= .995f || amount < .001f) return;
        float ceiling = Mathf.Max(.05f, amount * context.ClampedSpeed);
        if (context.SmoothedCharacterMovementSpeed > ceiling)
            context.SmoothedCharacterMovementSpeed = ceiling;
    }

    private float visualHeading;
    private int visualFrame = -2;

    // Smooth only the animator's yaw relative to the continuous player heading.
    // The camera, movement, and shot direction never wait for the visual blend.
    private float IdleCorrection(float relativeYaw)
    {
        float gap = Mathf.DeltaAngle(relativeYaw, visualHeading);
        if (visualFrame != Time.frameCount - 1 || Mathf.Abs(gap) > 45f) gap = 0;
        visualFrame = Time.frameCount;
        float correction = Mathf.Clamp(gap, -14f, 14f) * (1 - Smooth(2 / settings.Blend.Value, Time.deltaTime));
        visualHeading = relativeYaw + correction;
        return correction;
    }

    public void PoseBody()
    {
        if (visualFrame == Time.frameCount) return;
        neckOffset.Restore();
        spineOffset.Restore();
        if (Player.IsInPronePose || Player.MovementContext.IsAnimatorInteractionOn || Player.IsInventoryOpened) return;
        var bones = Player.PlayerBones;
        if (!bones) return;
        var forward = Quaternion.Euler(0, Player.Rotation.x, 0) * Vector3.forward;
        float twist = follow * settings.Torso.Value;
        if (bones.Spine1 && stride < .06f && !Player.IsSprintEnabled && !Busy)
        {
            // Use whichever bone axis is most horizontal, even on rigs with a vertical forward axis.
            var axis = bones.Spine1.rotation * Vector3.forward;
            if (Mathf.Abs(axis.y) > .85f) axis = bones.Spine1.rotation * Vector3.up;
            float bodyYaw = Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg;
            twist += IdleCorrection(Mathf.DeltaAngle(Player.Rotation.x, bodyYaw));
        }
        spineOffset.Apply(bones.Spine1, forward, twist, bank * settings.Lean.Value);
        neckOffset.Apply(bones.Neck, forward, follow * settings.Head.Value, 0);
    }

    private void ResetVisuals()
    {
        visualFrame = -2;
        neckOffset.Restore();
        spineOffset.Restore();
        RestoreCamera();
    }
}
