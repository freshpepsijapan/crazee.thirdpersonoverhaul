using System;
using System.Collections.Generic;
using EFT.CameraControl;
using RenderStackStructure.Core;
using RenderStackStructure.ImageEffects.BloomStructure;
using RenderStackStructure.ImageEffects.FastBloomStructure;

namespace crazee.thirdpersonoverhaul;

internal sealed partial class Controller
{
    private readonly List<(IImageEffect effect, bool enabled)> bloomPasses = new();
    private bool bloomCaptured;

    private void SetLarpBloom(bool hide)
    {
        if (!hide)
        {
            foreach (var (effect, enabled) in bloomPasses)
                if (effect.IsEnabled != enabled) effect.IsEnabled = enabled;
            bloomPasses.Clear();
            bloomCaptured = false;
            return;
        }
        if (!bloomCaptured)
        {
            var stack = CameraManager.Instance?.TryCast<CameraManagerRs>()?._renderStack;
            if (stack == null || !goggles._cameraType) return;
            bloomCaptured = true;
            // Only request the main NVG camera's scene passes. UI and optics
            // have their own render targets and must keep their settings.
            foreach (var type in new[] { typeof(Bloom), typeof(FastBloom),
                typeof(RenderStackStructure.ImageEffects.UltimateBloomStructure.UltimateBloom) })
            {
                try
                {
                    var effect = stack.GetImageEffect(goggles._cameraType, type);
                    if (effect != null) bloomPasses.Add((effect, effect.IsEnabled));
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"NVG {type.Name}: {e.Message}"); }
            }
            Plugin.Logger.LogInfo($"LARP camera bloom passes: {bloomPasses.Count}");
        }
        foreach (var (effect, _) in bloomPasses)
            if (effect.IsEnabled) effect.IsEnabled = false;
    }
}
