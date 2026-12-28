# GawdAwful's Handcuffs

[Download on Vintage Story Mod DB](https://mods.vintagestory.at/gahandcuffs)

A multiplayer roleplay mod for Vintage Story 1.22.8. Install the same `gahandcuffs-0.3.0.zip` in the server's Mods folder and each player's Mods folder. Leave it zipped.

## Taking a captive

| Default control | Action |
| --- | --- |
| **Ctrl+K** or `/surrender` | Raise your hands to allow someone to bind you. Repeat to lower them before you are tied. |
| Hold right-click at the hands with rope or flax twine | Bind the hands of a nearby player who has surrendered. Uses one binding item when the hold completes. |
| Hold right-click at the feet with rope or flax twine | Bind the feet of a nearby player who has surrendered. You can bind the feet first. |
| Right-click a tied limb with a knife | Untie that limb and recover its binding item. |
| Empty hand + right-click or **K** | Shoulder a bound player on foot. |
| **K** while carrying | Aim at an equipped mount to transfer the captive to the rear seat. Aim at open ground to set the captive down, still tied. |
| **K** after dismounting | Aim at the mount to lift the captive back onto your shoulders. |
| **U** | Untie the person you are carrying, or aim at a bound player or their mount to untie them. The binding items go to whoever unties them, or drop when their inventory is full. |
| **Ctrl+K** or `/struggle` while tied | Start wriggling to work free. Taking damage restarts the full countdown. Pressing the key again reports the time remaining. |

The hotkeys are rebindable in Controls. Keep the active hotbar slot empty for **K** and **U**. Stay within 3.5 blocks with a clear view of the target. On a standing player, aim at their upper body for hands and near their ankles for feet. When a captive is lying down, stand beside them to reach the wrists or move toward their feet to reach the ankles. The ring around the crosshair shows where you can bind and fills as you hold right-click. Binding takes three seconds by default. Releasing right-click, moving your aim away, or switching the held item cancels the attempt.

Fit a tame elk with a saddle, bridle and **leather pillion**. The pillion provides the rear passenger seat. After loading a captive, mount the saddle and ride as usual. Dismount before unloading. Other rideable animals need an available passenger seat and must permit you to use them.

## Server behavior and limits

- Raised or bound hands prevent ordinary attacks, block use and block changes. Captives can chat and manage inventory. With only their hands bound, they can walk slowly. With their feet bound, they lie on their side and cannot walk or jump. They can still be picked up and transported on a mount.
- Another player can rescue a captive. Death or disconnect of the captive, either binder or current shoulder carrier clears the bindings. Restraints are session-only.
- During a shoulder carry, the captive lies face down over the right shoulder, legs in front and head behind. The carrier keeps their right elbow outside the legs and reaches inward across the thighs. The client attaches the captive to the animated upper torso each frame so they follow the carrier's stride and turns. The server still treats them as a passenger. On the elk, the captive lies belly-down across the pillion, with their head and legs hanging on opposite sides. The captive follows the animated leather pad on the elk's rear. Other mounts keep their usual seat transforms. There is no separate rope mesh on the wrists. Character skins, gear and first-person settings can affect clipping.
- The mod is intended for cooperative roleplay. It does not police other mods' commands, inventory interfaces or modified clients.

## Binding and escape times

Edit `ModConfig/gahandcuffs.json` in the server's data folder and restart the server. A locally hosted world loads the file from its own game data folder. The mod writes the following defaults on first launch.

```json
{
  "BindHoldSeconds": 3,
  "EscapeSecondsByItem": {
    "game:rope": 30,
    "game:flaxtwine": 15
  }
}
```

Each entry enables one item by its full code and sets its escape time in seconds. The accepted range is 1 to 86,400 seconds per binding. Add codes from other mods to enable their items, or remove an entry to disable it. The hand and foot times add together. With the defaults, rope on the hands and flax twine on the feet take 45 seconds to escape. Taking damage or tying the feet during an escape restarts the countdown. Escaping drops both items.

`BindHoldSeconds` sets the time to apply either binding. It accepts 0.25 to 60 seconds. Add the key to an existing configuration to override the three-second default.

## Build

On Windows, install PowerShell 7.4 or later, the .NET SDK 8 or later, and the .NET runtime used by your Vintage Story installation. Run this command from the repository root.

```powershell
.\BuildHandcuffs.ps1
```

The script reads the game libraries from `%APPDATA%\Vintagestory` by default. For another location, pass `-Game 'D:\Games\Vintagestory'`. The elk attachment uses the Harmony library bundled with Vintage Story 1.22.8.

The build writes `dist\gahandcuffs-0.3.0.zip` with the mod DLL, manifest and assets. Install the same ZIP on both sides of the connection.

## Multiplayer testing

The [handcuffs scenario](scenarios/handcuffs.json) uses a separate VS Lab checkout with the handcuffs bridge extensions, including partner surrender, elk equipment, forearm measurement and carry tracing. With that checkout available, run the following from this repository after building. Adjust the lab path as needed.

```powershell
$lab = '..\VS-Lab'
$mod = (Resolve-Path '.\dist\gahandcuffs-0.3.0.zip').Path
$scenario = (Resolve-Path '.\scenarios\handcuffs.json').Path
& "$lab\Pair.ps1" test $scenario -Profile cuffs -Mod $mod -RequireMod gahandcuffs
```

VS Lab supplies rope, stages the partner and equips an elk. The real client binds, carries, transfers, rides, unloads and releases. The scenario measures drift against the animated shoulder and pillion. The default partner runs on the server with simulated return interactions. This covers restraint and escape on the real client. Verifying a second player's UI and network input requires two clients.

To test both binding orders, movement while tied, configurable timings and damage resets, use the bindings scenario with its short test configuration.

```powershell
$bindings = (Resolve-Path '.\scenarios\bindings.json').Path
$config = (Resolve-Path '.\scenarios\bindings-config\gahandcuffs.json').Path
& "$lab\Pair.ps1" test $bindings -Profile cuffsbindings -Mod $mod -RequireMod gahandcuffs -ModConfig $config
```

The [hold and knife scenario](scenarios/hold-bindings.json) also tests early release, both binding areas and knife interaction on a captive lying on their side. Use it with the same test configuration.

The watched value `gahandcuffs-state` is absent or 0 when free, 1 when surrendered, 2 when tied on foot, 3 on a shoulder and 4 on a mount.
