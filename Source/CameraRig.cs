using EFT;
using EFT.Ballistics;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace crazee.thirdpersonoverhaul;

internal sealed partial class Controller
{
    private bool cameraInitialized;
    private Transform rendered;
    private Vector3 previousPosition, appliedPosition, pivot, cameraOrigin;
    private Quaternion previousRotation, appliedRotation;
    private Quaternion viewRotation;
    private Vector2 dot;
    private float cameraSide, zoom, reach, cameraLean;
    private int shotMask, cameraMask;
    private readonly Il2CppStructArray<RaycastHit> obstacles = new(32);
    private int cameraFrame = -1;
    private Camera mainViewCamera;
    private bool savedOcclusion;
    private float savedNearClip;
    private Transform eye;
    private Vector3 eyeLocalPosition;
    private Quaternion eyeLocalRotation;
    private bool stableAim;
    private float aimHeight, aimPoseLevel;

    private void RestoreVisibility()
    {
        ReleaseFocus();

        RestoreEye();
        stableAim = false;
        if (mainViewCamera)
        {
            mainViewCamera.useOcclusionCulling = savedOcclusion;
            mainViewCamera.nearClipPlane = savedNearClip;
        }
        mainViewCamera = null;
    }

    private void SetVisibility(Camera camera)
    {
        if (mainViewCamera != camera)
        {
            RestoreVisibility();
            mainViewCamera = camera;
            savedOcclusion = camera.useOcclusionCulling;
            savedNearClip = camera.nearClipPlane;
        }
        if (camera.useOcclusionCulling) camera.useOcclusionCulling = false;
        if (camera.nearClipPlane > .01f) camera.nearClipPlane = .01f;
    }

    private Quaternion ViewRotation => Quaternion.Euler(pitch, yaw, 0);

    private void RestoreEye()
    {
        if (eye)
        {
            eye.localPosition = eyeLocalPosition;
            eye.localRotation = eyeLocalRotation;
        }
        eye = null;
    }

    public void PrepareCamera(Camera camera)
    {
        if (!camera || !Player || Player._isDeadAlready) return;
        RestoreEye();
        RenderCamera(camera);
        // Feed the same pose to the game camera controller before its visibility pass.
        var target = Player.CameraPosition;
        if (!target || target == camera.transform) return;
        eye = target;
        eyeLocalPosition = target.localPosition;
        eyeLocalRotation = target.localRotation;
        target.SetPositionAndRotation(cameraOrigin, viewRotation);
    }

    private void RestoreCamera()
    {
        if (rendered && (rendered.localPosition - appliedPosition).sqrMagnitude < .000001f &&
            Quaternion.Angle(rendered.localRotation, appliedRotation) < .05f)
        {
            rendered.localPosition = previousPosition;
            rendered.localRotation = previousRotation;
        }
        rendered = null;
    }

    internal Ray InteractionRay(Ray fallback)
    {
        if (!cameraInitialized || !mainViewCamera || Player._isDeadAlready) return fallback;
        var head = Player.PlayerBones?.Head?.Original;
        if (!head) return fallback;

        // Pick from the rendered view. The camera may be several metres behind
        // the player, so the game's short interaction cast starts at eye level.
        var origin = head.position;
        var forward = viewRotation * Vector3.forward;
        var limits = EFTHardSettings.Instance;
        float extra = settings.ExtraReach.Value;
        float normal = LootReachPatch.BaseLootRange(limits);
        float reach = Mathf.Max(limits.DOOR_RAYCAST_DISTANCE, normal + 2f);
        reach = Mathf.Max(reach, limits.PLAYER_RAYCAST_DISTANCE);
        float length = (cameraOrigin - origin).magnitude + reach + .1f;
        var view = new Ray(cameraOrigin, forward);
        var mask = GameWorld.InteractiveLootMask;
        // Keep the search and convergence point independent of the distance slider.
        bool found = Physics.Raycast(view, out var hit, length, mask, QueryTriggerInteraction.Collide) ||
            Physics.SphereCast(view, .065f, out hit, length, mask, QueryTriggerInteraction.Collide);
        Vector3 target = found ? hit.point : view.GetPoint(length);
        var delta = target - origin;
        var direction = delta.sqrMagnitude > .0001f ? delta.normalized : forward;
        if (found && extra > 0 && hit.collider && delta.magnitude > normal - .05f &&
            delta.magnitude <= normal + extra &&
            (hit.collider.GetComponentInParent<EFT.Interactive.LootItem>() ||
             hit.collider.GetComponentInParent<EFT.Interactive.LootableContainer>()))
        {
            // Some interaction checks use their own short cast. Advance only along
            // the verified clear segment, never past nearby loot or through cover.
            float advance = Mathf.Clamp(delta.magnitude - normal + .08f, 0, extra);
            if (!Physics.Raycast(origin, direction, advance, GameWorld.LootMaskObstruction | mask,
                QueryTriggerInteraction.Ignore)) origin += direction * advance;
        }
        return new Ray(origin - direction * limits.BEHIND_CAST, direction);
    }

    private float CastDistance(Vector3 origin, Vector3 direction, float maximum)
    {
        float travelled = 0;
        for (int i = 0; i < 8 && travelled < maximum; i++)
        {
            if (!Physics.Raycast(origin + direction * travelled, direction, out var hit,
                maximum - travelled, shotMask, QueryTriggerInteraction.Ignore)) break;
            travelled += hit.distance;
            var collider = hit.collider;
            if (collider && !collider.transform.IsChildOf(Player.transform)) return travelled;
            travelled += .01f;
        }
        return maximum;
    }

    public void RenderCamera(Camera camera)
    {
        if (!camera || !Player || Player._isDeadAlready) return;
        SetVisibility(camera);
        ApplyFocus(camera);
        UpdateGoggles();
        if (cameraFrame == Time.frameCount && rendered == camera.transform)
        {
            rendered.SetPositionAndRotation(cameraOrigin, viewRotation);
            camera.ResetCullingMatrix();

            return;
        }
        RestoreCamera();
        float dt = Time.unscaledDeltaTime;
        var head = Player.PlayerBones?.Head;
        var anchor = head != null && head.Original ? head.Original.position : Player.CameraPosition.position;
        // Filter head motion relative to the PMC so translation and mouse input stay responsive.
        var root = Player.Position;
        var headOffset = CarryAnchor(anchor - root, Player.MovementContext.SmoothedPoseLevel,
            Player.MovementContext.SmoothedTilt);
        anchor = root + headOffset;
        if (Noise < 1f)
        {
            float level = Player.MovementContext.SmoothedPoseLevel;
            if (!stableAim)
            {
                aimHeight = headOffset.y;
                aimPoseLevel = level;
            }
            else if (Mathf.Abs(level - aimPoseLevel) > .001f || Player.IsInPronePose)
            {
                aimHeight = Mathf.Lerp(aimHeight, headOffset.y, Smooth(16, dt));
                aimPoseLevel = Mathf.Lerp(aimPoseLevel, level, Smooth(12, dt));
            }
            stableAim = true;
            anchor = root + Vector3.Lerp(Vector3.up * aimHeight, headOffset, Noise);
        }
        else stableAim = false;
        float response = settings.Follow.Value;
        if (!cameraInitialized)
        {
            shotMask = BallisticsCalculatorConstants.HitMask.value;
            int playerLayer = LayerMask.NameToLayer("HitCollider");
            cameraMask = playerLayer < 0 ? shotMask : shotMask & ~(1 << playerLayer);
            pivot = anchor;
            zoom = 0;
            cameraLean = 0;
            reach = float.MaxValue;
            cameraInitialized = true;
        }

        zoom = Mathf.Lerp(zoom, ShoulderAds ? 1 : 0, Smooth(response, dt));
        cameraSide = Mathf.Lerp(cameraSide, left ? -1 : 1, Smooth(response, dt));
        var rotation = ViewRotation;
        float distance = Mathf.Lerp(settings.PatrolZ.Value, FocusDistance(settings.AimDistance.Value), zoom);
        float side = cameraSide * Mathf.Lerp(settings.PatrolX.Value, settings.Offset.Value, zoom);
        // Project player-relative lean onto camera right, including front-facing view.
        float lean = LeanAmount() * Mathf.Cos(Mathf.DeltaAngle(Player.Rotation.x, yaw) * Mathf.Deg2Rad);
        cameraLean = Mathf.Lerp(cameraLean, lean * settings.CameraLean.Value, Smooth(14f, dt));
        side += .015f * cameraLean;
        float height = Mathf.Lerp(settings.PatrolY.Value, settings.Height.Value, zoom);
        Vector3 desiredPivot = anchor + Player.Velocity * (Mathf.Lerp(.05f, .01f, zoom) * Noise);
        var filtered = Vector3.Lerp(pivot, desiredPivot, Smooth(response * (1 + zoom), dt));
        if (aiming && rmbDown) filtered = Vector3.Lerp(filtered, anchor, zoom * (1 - Noise));
        pivot = anchor + Vector3.ClampMagnitude(filtered - anchor, .32f);
        Vector3 boom = pivot - anchor + Vector3.up * height + rotation * new Vector3(side, -.09f * zoom, -distance);
        viewRotation = rotation;
        if (CameraRecoil)
        {
            var animation = Player.ProceduralWeaponAnimation;
            var hands = animation?.HandsContainer;
            var recoil = animation?.Shootingg?.CurrentRecoilEffect;
            if (hands)
            {
                if (ShoulderAds)
                    boom += rotation * hands.CameraPosition.GetRelative() * ShakeScale;
                var shake = hands.CameraRotation.GetRelative() * ShakeScale;
                if (recoil != null)
                {
                    if (recoil.HandRotationRecoilEffect != null)
                        shake += recoil.HandRotationRecoilEffect.Current;
                    shake += recoil.GetCameraRotationRecoil();
                    if (recoil.WeaponRecoilEffect != null)
                        shake += recoil.WeaponRecoilEffect.GetCameraRotationRecoil();
                }
                viewRotation = rotation * Quaternion.Euler(shake);
            }
        }
        viewRotation *= Quaternion.Euler(0, 0, -cameraLean);
        float free = boom.magnitude;
        var direction = boom.normalized;
        int count = Physics.SphereCastNonAlloc(anchor, .13f, direction, obstacles, free, cameraMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var hit = obstacles[i];
            var obstacle = hit.collider;
            if (!obstacle || obstacle.transform.IsChildOf(Player.transform)) continue;
            free = Mathf.Min(free, Mathf.Max(.025f, hit.distance - .045f));
        }
        reach = free <= reach ? free : Mathf.Lerp(reach, free, Smooth(response, dt));
        cameraOrigin = anchor + direction * reach;

        // Keep the live render transform and culling frustum aligned.
        rendered = camera.transform;
        cameraFrame = Time.frameCount;
        previousPosition = rendered.localPosition;
        previousRotation = rendered.localRotation;
        rendered.SetPositionAndRotation(cameraOrigin, viewRotation);
        camera.ResetCullingMatrix();
        appliedPosition = rendered.localPosition;
        appliedRotation = rendered.localRotation;

    }

    private Vector3 CenterTarget()
    {
        var view = viewRotation * Vector3.forward;
        return cameraOrigin + view * CastDistance(cameraOrigin, view, 1000f);
    }

    internal Vector3 CenteredDirection(Vector3 muzzle, Vector3 fallback)
    {
        if (!CenteredFire || !cameraInitialized || !mainViewCamera || !MouseCaptured)
            return fallback;

        // Converge from the actual shot origin on the center of the rendered view.
        var view = viewRotation * Vector3.forward;
        var aim = CenterTarget() - muzzle;
        if (Vector3.Dot(aim, view) <= .01f) return fallback;

        var scatter = Random.insideUnitCircle * .0008f;
        var offset = viewRotation * new Vector3(scatter.x, scatter.y, 0);
        return (aim.normalized + offset).normalized;
    }

    public void DrawDot()
    {
        if (!ShowCrosshair || !gun || Player.IsInventoryOpened || !MouseCaptured ||
            Event.current.type != EventType.Repaint) return;
        dot = new Vector2(Screen.width * .5f, Screen.height * .5f);
        var color = GUI.color;
        try
        {
            if (settings.Shape.Value == CrosshairStyle.Cross)
            {
                DrawCross();
                return;
            }
            float radius = settings.Dot.Value / 2;
            GUI.color = new Color(0, 0, 0, .8f);
            DrawCircle(radius + 1);
            GUI.color = Color.white;
            DrawCircle(radius);
        }
        finally { GUI.color = color; }
    }

    private void DrawCross()
    {
        float x = Mathf.Round(dot.x);
        float y = Mathf.Round(dot.y);
        const float gap = 4;
        float length = Mathf.Max(5, Mathf.Round(Screen.height / 160f));
        DrawBar(x - gap - length, y - 1, length, 2);
        DrawBar(x + gap, y - 1, length, 2);
        DrawBar(x - 1, y - gap - length, 2, length);
        DrawBar(x - 1, y + gap, 2, length);
    }

    private static void DrawBar(float x, float y, float width, float height)
    {
        GUI.color = new Color(0, 0, 0, .8f);
        GUI.DrawTexture(new Rect(x - 1, y - 1, width + 2, height + 2), Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);
    }

    private void DrawCircle(float radius)
    {
        int rows = Mathf.RoundToInt(radius * 2);
        for (int i = 0; i < rows; i++)
        {
            float y = i - radius + .5f;
            float width = Mathf.Sqrt(Mathf.Max(0, radius * radius - y * y));
            GUI.DrawTexture(new Rect(dot.x - width, dot.y + y, width * 2, 1), Texture2D.whiteTexture);
        }
    }
}
