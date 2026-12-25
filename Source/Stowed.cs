using System;
using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;
using UnityEngine.Rendering;

namespace crazee.thirdpersonoverhaul;

internal sealed partial class Controller
{
    private readonly CarrySlot[] carried = {
        new(EquipmentSlot.Holster), new(EquipmentSlot.FirstPrimaryWeapon), new(EquipmentSlot.SecondPrimaryWeapon)
    };
    private float nextCarryCheck;
    private IntPtr lastHands;
    private bool carryFailed;

    private void ClearStowed()
    {
        foreach (var slot in carried) slot.Clear();
        nextCarryCheck = 0;
    }

    private void UpdateStowed()
    {
        if (carryFailed) return;
        try
        {
            var hands = Player.HandsController;
            var key = hands ? hands.Pointer : IntPtr.Zero;
            if (key == lastHands && Now < nextCarryCheck) return;
            lastHands = key;
            nextCarryCheck = Now + .05f;
            var body = Player.PlayerBody;
            if (!body || (Player.Equipment == null && body.Equipment == null))
            {
                ClearStowed();
                return;
            }
            var held = hands ? hands.Item : null;
            foreach (var slot in carried) slot.TrySync(Player, body, held, Now);
        }
        catch (Exception error)
        {
            nextCarryCheck = Now + 3;
            Plugin.Logger.LogWarning("crazee.thirdpersonoverhaul stowed weapon display retry: " + error);
        }
    }

    private sealed class CarrySlot
    {
        private readonly EquipmentSlot name;
        private PlayerBody.SlotView extra, displayedView;
        private PlayerBody.SlotView prepared;
        private IntPtr preparedFor, preparedOwner;
        private void DropPrepared()
        {
            var old = prepared;
            prepared = null;
            preparedFor = preparedOwner = IntPtr.Zero;
            old?.Dispose();
        }
        private IntPtr owner, itemKey;
        private IntPtr legSkin;
        private bool rightLeg;
        private IntPtr lastHeld;
        private bool fastSwap;
        private float waitUntil;
        private GameObject shown;
        private bool activated;
        private readonly List<(Renderer mesh, bool hidden, ShadowCastingMode shadows, int layer, bool enabled)> changes = new();
        private bool requested;
        private string status;
        private void Report(string message)
        {
            if (status == message) return;
            status = message;
            Plugin.Logger.LogInfo($"Stowed {name}: {message}");
        }

        internal CarrySlot(EquipmentSlot name) => this.name = name;

        private void Restore()
        {
            // Pooled objects can already have been returned to Tarkov.
            if (shown && displayedView?.Model == shown)
            {
                foreach (var (mesh, hidden, shadows, layer, enabled) in changes)
                {
                    if (!mesh || !mesh.transform.IsChildOf(shown.transform)) continue;
                    mesh.forceRenderingOff = hidden;
                    mesh.shadowCastingMode = shadows;
                    mesh.gameObject.layer = layer;
                    mesh.enabled = enabled;
                }
                if (activated) shown.SetActive(false);
            }
            changes.Clear();
            activated = false;
            shown = null;
            displayedView = null;
        }

        internal void Clear()
        {
            DropPrepared();
            ClearDisplay();
        }

        private void ClearDisplay()
        {
            Restore();
            var old = extra;
            extra = null;
            requested = false;
            owner = itemKey = IntPtr.Zero;
            if (name == EquipmentSlot.Holster && old?.Model) old.Model.SetActive(false);
            old?.Dispose();
        }

        private float retryAfter;
        internal void TrySync(Player player, PlayerBody body, Item held, float now)
        {
            if (now < retryAfter) return;
            try { Sync(player, body, held, now); }
            catch (Exception e)
            {
                retryAfter = now + 3;
                Report("slot retry: " + e);
            }
        }

        private void Sync(Player player, PlayerBody body, Item held, float now)
        {
            var equipment = player.Equipment ?? body.Equipment;
            var slot = equipment.GetSlot(name);
            var item = slot?.ContainedItem;
            if (item == null) { Clear(); lastHeld = IntPtr.Zero; Report("empty"); return; }
            if (preparedFor != item.Pointer || preparedOwner != body.Pointer) DropPrepared();
            if (held != null && (held.Pointer == item.Pointer || held.Id == item.Id))
            {
                ClearDisplay();
                lastHeld = item.Pointer;
                // Assemble one private long-gun view while the real gun is held.
                // Only this private view is hidden. Native models remain game-owned.
                if (name != EquipmentSlot.Holster && prepared == null)
                {
                    var attachment = body.GetSlotBone(name);
                    if (attachment)
                    {
                        prepared = new PlayerBody.SlotView(body, slot, attachment, name,
                            equipment.GetSlot(EquipmentSlot.Backpack), body.GetAlternativeHolsterBone(name), true);
                        preparedFor = item.Pointer;
                        preparedOwner = body.Pointer;
                        if (!prepared.Model && prepared.LoadingJob?.IsCompleted != false)
                            prepared.LoadingJob = prepared.CreateItemAsync(item);
                    }
                }
                HidePrepared();
                Report(prepared?.Model ? "in hands, spare ready" : "in hands");
                return;
            }
            if (name == EquipmentSlot.Holster)
            {
                // Skeleton attachment bones also exist on outfits without a holster.
                // Recheck the live skin as clothing can load after the equipment.
                if (!body.HaveHolster)
                {
                    if (owner != IntPtr.Zero) ClearDisplay();
                    Report("clothing has no holster");
                    return;
                }
                var skins = body.BodySkins;
                var feet = skins != null && skins.TryGetValue(EBodyModelPart.Feet, out var skin) && skin
                    ? skin.Pointer : IntPtr.Zero;
                bool right = body.IsRightLegPistolHolster;
                if (legSkin != feet || rightLeg != right)
                {
                    ClearDisplay();
                    legSkin = feet;
                    rightLeg = right;
                }
            }
            if (owner != body.Pointer || itemKey != item.Pointer)
            {
                ClearDisplay();
                if (prepared != null)
                {
                    extra = prepared;
                    prepared = null;
                    if (extra.Model) extra.Model.SetActive(true);
                }
                owner = body.Pointer;
                itemKey = item.Pointer;
                fastSwap = lastHeld == itemKey;
                lastHeld = IntPtr.Zero;
                waitUntil = fastSwap ? now : now + .35f;
            }
            PlayerBody.SlotView native = null;
            body.SlotViews?.TryGetByKey(name, out native);
            var view = native;
            bool replacing = extra?.Model && native?.Model && extra.Model != native.Model;
            if (!native?.Model || (replacing && !HasGeometry(native.Model)))
            {
                if (extra == null && shown) Restore();
                // Give the game's asynchronous load priority. Keep fallback views
                // outside its dictionary so only crazee.thirdpersonoverhaul owns their subscriptions.
                if (extra == null)
                {
                    if (now < waitUntil) return;
                    if (native?.LoadingJob?.IsCompleted == false && now < waitUntil + (fastSwap ? .1f : 3f)) { Report("waiting for game model"); return; }
                    var bone = body.GetSlotBone(name);
                    var bones = player.PlayerBones;
                    if (!bone && bones) bone = name switch {
                        EquipmentSlot.Holster => body.IsRightLegPistolHolster || !bones.LeftLegHolsterPistol
                            ? bones.HolsterPistol : bones.LeftLegHolsterPistol,
                        EquipmentSlot.FirstPrimaryWeapon => bones.HolsterPrimary,
                        _ => bones.HolsterSecondary
                    };
                    if (!bone) { Report("missing attachment bone"); return; }
                    extra = new PlayerBody.SlotView(body, slot, bone, name,
                        equipment.GetSlot(EquipmentSlot.Backpack), body.GetAlternativeHolsterBone(name), true);
                    waitUntil = fastSwap ? now : now + .45f;
                }
                view = extra;
                if (!view.Model && !requested && now >= waitUntil && view.LoadingJob?.IsCompleted != false)
                {
                    requested = true;
                    view.LoadingJob = view.CreateItemAsync(item);
                }
            }
            var model = view.Model;
            if (model != shown) Restore();
            if (!model) { Report(requested ? "explicit load " + view.LoadingJob?.Status : "waiting for fallback"); return; }
            if (shown == model && changes.Count > 0) { Reveal(-1); return; }
            shown = model;
            displayedView = view;
            if (!model.activeSelf) { activated = true; model.SetActive(true); }
            foreach (var mesh in model.GetComponentsInChildren<MeshRenderer>(true)) Remember(mesh);
            foreach (var mesh in model.GetComponentsInChildren<SkinnedMeshRenderer>(true)) Remember(mesh);
            void Remember(Renderer mesh)
            {
                if (!mesh) return;
                changes.Add((mesh, mesh.forceRenderingOff, mesh.shadowCastingMode, mesh.gameObject.layer, mesh.enabled));
            }
            Reveal(-1);
            if (view == native && extra != null)
            {
                // Disposal alone may defer hiding until frame end.
                var previous = extra;
                extra = null;
                requested = false;
                if (previous.Model && previous.Model != model) previous.Model.SetActive(false);
                previous.Dispose();
            }
            Report((extra == null ? "native" : "fallback") + $" {model.name}, active={model.activeInHierarchy}, meshes={changes.Count}");
        }

        private static bool HasGeometry(GameObject model)
        {
            foreach (var mesh in model.GetComponentsInChildren<MeshRenderer>(true))
                if (mesh && mesh.gameObject.activeSelf) return true;
            foreach (var mesh in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (mesh && mesh.gameObject.activeSelf) return true;
            return false;
        }

        internal void BeforeCull(Controller controller, int mask)
        {
            // Both async loads can complete between the 50 ms inventory checks.
            if (extra != null || (name == EquipmentSlot.Holster && shown))
            {
                var player = controller.Player;
                var body = player.PlayerBody;
                var hands = player.HandsController;
                if (!body || body.Pointer != owner) { Clear(); return; }
                if (extra != null || !body.HaveHolster)
                    TrySync(player, body, hands ? hands.Item : null, controller.Now);
            }
            Reveal(mask);
        }

        private void HidePrepared()
        {
            var model = prepared?.Model;
            if (model && model.activeSelf) model.SetActive(false);
        }

        internal void Reveal(int mask)
        {
            HidePrepared();
            if (!shown || displayedView?.Model != shown || changes.Count == 0) return;
            if (!shown.activeSelf) { activated = true; shown.SetActive(true); }
            bool anyEnabled = false;
            foreach (var entry in changes)
                if (entry.enabled && entry.mesh && entry.mesh.gameObject.activeInHierarchy) { anyEnabled = true; break; }
            foreach (var (mesh, _, _, _, enabled) in changes)
            {
                if (!mesh || !mesh.gameObject.activeInHierarchy) continue;
                if (!anyEnabled || enabled) mesh.enabled = true;
                if ((mask & (1 << mesh.gameObject.layer)) == 0 && (mask & 1) != 0) mesh.gameObject.layer = 0;
                mesh.forceRenderingOff = false;
                if (mesh.shadowCastingMode == ShadowCastingMode.ShadowsOnly) mesh.shadowCastingMode = ShadowCastingMode.On;
            }
        }
    }

    internal void RevealStowed(int mask)
    {
        if (carryFailed) return;
        try { foreach (var slot in carried) slot.BeforeCull(this, mask); }
        catch (Exception e) { carryFailed = true; Plugin.Logger.LogWarning("Stowed camera pass: " + e); }
    }
}
