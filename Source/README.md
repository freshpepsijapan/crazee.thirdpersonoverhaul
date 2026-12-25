# crazee.thirdpersonoverhaul 0.1.41

Changing or checking a firearm's firing mode in third person now displays the selected mode in Tarkov's HUD. The compass heading panel follows the compass as you take it out and put it away.

F12 → 7. Movement → Limit hip-fire walking speed is off by default. Enable it to walk at held-RMB speed from your first hip-fire shot until the ready timer expires. Each shot restarts the timer. Adjust the duration with Ready time after firing.

F12 → 6. Crosshair → Crosshair visibility controls the dot and cross. Always visible shows the marker during hip fire, the ready timer and shoulder aim. Hide during RMB shows it during hip fire and the ready timer. Hide always turns the marker off. All three modes hide it at low ready.

Ctrl+T cycles tactical attachment modes during shoulder aim when assigned to Next Tactical Device.

The stowed pistol follows the equipped clothing's holster flag. Third-person lasers use native strength, range and falloff. The beam follows the attachment at low ready and tracks the crosshair during shoulder aim or from the first unzoomed shot until the ready timer expires. The visible beam starts beyond the muzzle if the line crosses the estimated barrel or suppressor clearance.

F12 → 7. Movement → Sprint turn smoothing adjusts sprint steering independently of walking. The range is 0.06–0.35 seconds with a default of 0.24. Higher values produce wider arcs. This applies with either walking mode.

LARP suppresses scene bloom on the main camera in third person and during first-person ADS from crazee.thirdpersonoverhaul while the goggles are down, including ordinary scene bloom. Raising the goggles, leaving LARP or switching fully out of crazee.thirdpersonoverhaul restores the captured settings. The BepInEx log reports how many bloom passes were found.

The RSASS and M1A use a fixed 8 cm pullback in third-person low ready on either shoulder. The offset fades out as the weapon rises.

F12 → 7. Movement → 360 walk turn smoothing controls how quickly the PMC turns into a new walking direction. The default is 0.24 seconds. Try 0.12 for a quicker response. Walking uses up to 80% of Patrol turn rate. The setting applies only when 360 degree walking is enabled, outside sprint and combat-ready movement.

The temporary stowed model stays visible until the game supplies replacement meshes. crazee.thirdpersonoverhaul checks for that handoff before camera culling and hides the temporary copy before releasing it. LARP blocks activation of the main camera's green effect during the goggles animation. First-person optics and Vanilla mode keep their original controls.

The NVG options now address the main camera's RenderStack controller. Look for “NVG display” in the BepInEx log when testing Reduce and LARP. Extra loot reach changes the distance limit while the aiming search stays fixed. crazee.thirdpersonoverhaul prepares one hidden long-gun model while the weapon is held to shorten swaps. Shoulder aim retains the same height when looking down without changing stance.

F12 → crazee.thirdpersonoverhaul → 1. General

- Extra loot reach adds 1.2 m by default. Adjustable from 0 to 2 m. Check a backpack from standing and set zero to return to the original range.
- NVG display defaults to Vanilla. Reduce retains the normal NVG image without the goggle mask. LARP leaves the physical goggles down with normal camera vision. Use the usual goggles key. LARP stays active during first-person ADS from crazee.thirdpersonoverhaul. Reduce applies in third person only. Switching fully to first person restores normal night vision.
- When swapping weapons, crazee.thirdpersonoverhaul requests the outgoing weapon's display model immediately if the game has no pending load. The game's own model assembly can still take time.

The BepInEx log reports each weapon slot under “Stowed” on state changes. It distinguishes missing bones, pending loads, native and fallback models, and reports the mesh count. The camera pass reapplies visibility for stowed weapon meshes only.

crazee.thirdpersonoverhaul checks the holster and both primary slots in third person. It uses the character's normal equipment attachment points and skips the item in hand. If the game has no model for an equipped weapon, a temporary slot view loads it after a short delay. Switching to first person releases these views. Check both shoulders, weapon swaps, a grenade throw, and returning from ADS with a pistol and two long guns equipped.

F12 → 3. Camera → Camera lean controls extra roll and side movement. The default is 12 degrees. Zero disables both. During third-person shoulder aim, hold Alt+A/D to lean or Alt+Q/E to sidestep. Adding Alt to held shoulder aim takes priority over magnification. First-person controls are unchanged.

crazee.thirdpersonoverhaul refreshes optics on first-person entry and again when ADS engages. After a hands change it also recollects the firearm's sight transforms. Check the lens and reticle after a throw, healing, a weapon swap, a reload and marker placement. Test both RMB modes and perspective switching with a magnified optic.

While already walking in 360 mode, the PMC follows a turning arc through direction changes, including reversals. Patrol turn rate controls the arc. A gap of up to 60 ms between movement keys preserves the stride. Release movement to brake.

crazee.thirdpersonoverhaul leaves meds, grenade controls and interaction commands to the game. With grenades equipped or marker placement active, the PMC follows camera yaw and pitch outside sprint. In a raid, check healing from a quick slot and inventory, both throw types, and placing a quest marker at a valid objective. Verify the firearm returns to low ready afterward.

F12 → crazee.thirdpersonoverhaul → 7. Movement → 360 degree walking is off by default. Enable it to turn into camera-relative WASD movement. Aiming and the post-shot ready period retain strafing. Reloads keep the lowered carry overlay while the native magazine animation plays.

## Default camera position

Open F12 → crazee.thirdpersonoverhaul → 3. Camera in third person. Default X moves sideways (0.35 m), Default Y raises or lowers the view (0 m), and Default Z sets the distance behind the PMC (1.30 m by default, adjustable from 0.45 to 3 m). Increase Z to move farther back. Swapping shoulders mirrors the horizontal position. Aim distance, Shoulder offset and Pivot height adjust the RMB view separately. Walls can shorten the selected distance.

Test build for Single Player Tushonka 5.0.0, game build 1.3.5.1.48982. The release archive expands into the game folder under BepInEx\plugins\crazee.thirdpersonoverhaul. Keep crazee.thirdpersonoverhaul.dll and Credits.txt together. The game generates BepInEx\config\crazee.thirdpersonoverhaul.cfg on first load.

## Controls

crazee.thirdpersonoverhaul disables occlusion culling for the third-person camera and restores its previous settings on exit or tap ADS. Third-person shoulder aim uses a fixed 1% aim noise setting. Held RMB uses the aiming slowdown with the weapon skill bonus, ADS breathing, hand shake and movement sway. Walking in shoulder aim dampens chest bounce and hand movement from footsteps. Successful third-person magazine checks use the game’s ammo panel. The shoulder marker stays centered. Recoil is applied separately.

- F12 → 1. General → Default view sets the starting view for the next raid. FirstPerson is the default. ThirdPerson enters crazee.thirdpersonoverhaul when movement controls become available.
- Hold the middle mouse button (Mouse2) for 0.30 seconds to switch views once. Tap it in third person to swap shoulders. Perspective hold time accepts 0.15–0.80 seconds. Change perspective and Swap shoulders can share any button. Separate bindings respond immediately on press. None disables that action. crazee.thirdpersonoverhaul suppresses native freelook in both views during raids and leaves the game's saved keybinds intact.
- Hold either Shift during third-person RMB aim to zoom. F12 → 5. Shift zoom → Shift zoom turns this feature on or off. Distance moves the camera forward by 0.20 m (range 0–2.15 m, with at least 0.05 m remaining before collision handling). Magnification defaults to 1.5× (range 1–3×). Time defaults to 0.25 seconds each way (range 0.05–1.5 seconds). Release Shift to return to shoulder aim. First-person scopes retain vanilla zoom.
- Opening inventory cancels pending shots and shoulder aim. A lowered pistol or rifle stays lowered. A raised weapon eases down using Lower time.
- In third person, rotate with the mouse. Walking turns the PMC toward the camera heading. A and D strafe, S backpedals, and holding Shift with any WASD direction turns the PMC to sprint that way. During a sprint the PMC follows a turning arc. The head and torso track on either side and ease back to neutral at the front.
- Center the camera on a door, container or loose item and move within normal interaction reach. Use your usual interact key.
- A middle click requests a weapon shoulder swap. The camera follows the game's accepted shoulder. Try this while standing with a rifle, clear of walls and outside a reload or sprint.
- Enable **Always use first-person ADS** under F12 → crazee.thirdpersonoverhaul → 2. Controls to enter first-person sights immediately on RMB press. Release after a hold to return to third person. A quick tap keeps sights up until the next press. RMB hold threshold sets the cutoff (default 190 ms).
- With that option off (default), hold RMB for shoulder aim. Select Dot or Cross under F12 → 6. Crosshair → Crosshair style. Shoulder shots travel from the muzzle toward the center of the camera view with a small hidden spread. Nearby cover, pellet dispersion and bullet drop can affect impacts. Release to leave shoulder aim. A press shorter than 190 ms enters first-person ADS. Press RMB again to return to crazee.thirdpersonoverhaul.
- LMB raises the weapon and fires once aligned at normal camera distance. Each unzoomed shot restarts the ready timer. F12 → 4. Shoulder aim → Ready time after firing defaults to 5 seconds and accepts 1–30 seconds. Sprinting, reloading or aiming interrupts the timer. A quick click can fire after release. The request expires after 1.05 seconds. Opening inventory or changing weapons cancels it. Both firing modes share the centered marker and small spread. Shoulder aim and unzoomed shots both apply camera recoil and shake. Unzoomed fire retains the previous camera anchor relative to the PMC as the body turns throughout the ready timer. Unzoomed camera shake affects rotation only. Idle torso turns use the animation blend setting. Bullet drop, spread and recoil can change actual impacts.
- F12 opens the installed configuration menu. Look for crazee.thirdpersonoverhaul. Controls, camera distances, shoulder offset, hold time, animation blending, acceleration, braking and turn rates are adjustable.

## First raid check

Start with a rifle in open space. Hold the middle button and rotate through front and back while idle. Strafe left and right, backpedal, sprint, reverse, and release movement. Check shoulder swaps on both sides, then approach a wall to test camera collision. Compare hold and tap while using an optic. Test single clicks, a held burst, reload, pistol swap, and another hold to exit. If a transition fails, enable Log transitions under Diagnostics and note the action and current weapon with the BepInEx log.

Idle and walking use one low-ready pose per weapon type on either shoulder. The muzzle stays lowered until you aim or fire. Low ready blends into the game’s sprint animation. Pistols lower around the grip on either shoulder. F12 → 8. Animation controls Lower time and Raise time. Mounted weapons, vehicles and buffer zones exit crazee.thirdpersonoverhaul. No additional camera or stance mods are required. See Credits.txt for references and attribution.

## Build and removal

With the .NET 10 SDK and NuGet access, run `dotnet build crazee.thirdpersonoverhaul.csproj -c Release` from this directory. Take crazee.thirdpersonoverhaul.dll and Credits.txt from bin\Release\net10.0. The installed test build was compiled with Roslyn against SPT's 48982.8 references, the installed BepInEx and SPT assemblies, and the matching SPT IL2CPP analyzer.

To disable, close the game and move BepInEx\plugins\crazee.thirdpersonoverhaul outside BepInEx. The generated configuration file can be kept for later. The pre-install backup contains the prior plugins and configuration.
