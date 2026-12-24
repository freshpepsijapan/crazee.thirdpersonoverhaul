using EFT.CameraControl;
using RenderStackStructure.ImageEffects.TextureMaskStructure;
using UnityEngine;

namespace crazee.thirdpersonoverhaul;

internal sealed partial class Controller
{
    private NightVisionController goggles;
    private bool suppressed, unmasked, restoringVision;
    internal bool BlockGreen(System.IntPtr effect)
    {
        // The controller remains active in temporary first-person ADS.
        if (restoringVision || settings.NightVisionMode.Value != NvgMode.LARP) return false;
        var current = CameraManager.Instance?.EffectsController?.NightVision?.TryCast<NightVisionController>();
        if (current?._nightVisionEffect?.Pointer != effect) return false;
        goggles = current;
        suppressed = true;
        return true;
    }
    private string visionStatus;

    private void VisionStatus(string value)
    {
        if (visionStatus == value) return;
        visionStatus = value;
        Plugin.Logger.LogInfo("NVG display " + value);
    }

    private void RestoreGoggles()
    {
        SetLarpBloom(false);
        var controller = goggles;
        goggles = null;
        if (controller != null && (controller.On || (Player && !Player._isDeadAlready &&
            Player.NightVisionObserver?.Component?.Togglable?.On == true)))
        {
            if (suppressed && controller._nightVisionEffect != null)
            {
                restoringVision = true;
                try { controller._nightVisionEffect.IsEnabled = true; }
                finally { restoringVision = false; }
            }
            if (unmasked && controller._textureMaskEffect != null)
                controller._textureMaskEffect.TryToEnable(controller.Cast<ITextureMaskHolder>(), true);
        }
        suppressed = unmasked = false;
        visionStatus = null;
    }

    internal void UpdateGoggles()
    {
        var mode = settings.NightVisionMode.Value;
        if (mode == NvgMode.Vanilla || (!Third && mode != NvgMode.LARP))
        {
            if (goggles != null) RestoreGoggles();
            return;
        }
        var active = CameraManager.Instance?.EffectsController?.NightVision;
        if (active == null) { SetLarpBloom(false); VisionStatus("waiting for effects controller"); return; }
        if (goggles == null || goggles.Pointer != active.Pointer)
        {
            RestoreGoggles();
            goggles = active.TryCast<NightVisionController>();
        }
        if (goggles == null) { VisionStatus("unsupported effects controller"); return; }
        bool switching = goggles.InProcessSwitching;
        SetLarpBloom(mode == NvgMode.LARP && (switching || goggles.On ||
            Player.NightVisionObserver?.Component?.Togglable?.On == true));
        if (switching && mode != NvgMode.LARP) return;
        var effect = goggles._nightVisionEffect;
        var mask = goggles._textureMaskEffect;
        if (!switching && !goggles.On && Player.NightVisionObserver?.Component?.Togglable?.On != true)
        {
            suppressed = unmasked = false;
            VisionStatus("raised");
            return;
        }
        if (mask != null && (!unmasked || mask.IsEnabled))
        {
            mask.TryToEnable(goggles.Cast<ITextureMaskHolder>(), false);
            unmasked = true;
        }
        if (effect == null) { VisionStatus("waiting for RenderStack"); return; }
        bool larp = mode == NvgMode.LARP;
        if (larp && effect.IsEnabled) { effect.IsEnabled = false; suppressed = true; }
        if (!larp && suppressed) { effect.IsEnabled = true; suppressed = false; }
        string label = larp ? "LARP" : "Reduce";
        if (visionStatus != label)
        {
            VisionStatus(label);
            Plugin.Logger.LogInfo($"RenderStack NVG enabled={effect.IsEnabled}, mask={mask?.IsEnabled}");
        }
    }
}
