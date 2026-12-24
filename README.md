# crazee.thirdpersonoverhaul

A client-side mod for **Single Player Tushonka 5.0.0** (game build **1.3.5.1.48982**) that adds an over-the-shoulder third-person camera and configurable movement.

- Switch between first person and third person, swap shoulders, and aim over the shoulder or through the weapon's sights.
- Tune 360° walking, sprint steering, camera position, and animation blending in F12.
- Choose how night vision looks in third person and adjust extra loot reach.

[Download v0.1.39 for SPT 5.0.0](https://github.com/freshpepsijapan/crazee.thirdpersonoverhaul/releases/download/v0.1.39/crazee.thirdpersonoverhaul-0.1.39-SPT-5.0.zip)

## Installation

1. Close the game.
2. Extract the install ZIP into your SPT folder. Keep the DLL and Credits.txt together in `BepInEx/plugins/crazee.thirdpersonoverhaul`.
3. Start SPT and press **F12** to find **crazee.thirdpersonoverhaul**.

## Default controls

| Control | Action |
| --- | --- |
| Hold middle mouse for 0.30 seconds | Switch first-person and third-person views |
| Tap middle mouse in third person | Swap shoulders |
| Hold right mouse in third person | Aim over the shoulder |
| Tap right mouse in third person | Enter first-person ADS. Tap again to return. |
| Hold Shift during shoulder aim | Zoom in |

## F12 settings

The menu groups settings under General, Controls, Camera, Shoulder aim, Shift zoom, Crosshair, Movement, Animation, and Diagnostics. You can change the starting view, remap perspective controls, fine-tune camera offsets, or enable 360° walking.

See the [source documentation](Source/README.md) for detailed settings and build instructions.

## Credits

Camera and fireport references came from HollywoodCam 1.3.0 by JankyTheClown / SleepingPills. The original MIT notice is included in [Credits.txt](Source/Credits.txt) and in the install ZIP.
