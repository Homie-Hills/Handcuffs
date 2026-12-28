# GawdAwful's Handcuffs

A standalone multiplayer mod for Vintage Story 1.22.8. Install the same `gahandcuffs-0.1.6.zip` in the server's Mods folder and each player's Mods folder. Leave it zipped. The mod uses the game's rope, elk gear and passenger seat system. No separate library or new crafting recipe is required.

## Taking a captive

| Default control | Action |
| --- | --- |
| **Ctrl+K** or `/surrender` | Raise your hands to allow someone to bind you. Repeat to lower them before you are tied. |
| Right-click with rope | Bind a nearby player whose hands are raised or who is unconscious with the KO mod. Uses one loose rope. |
| Empty hand + right-click or **K** | Shoulder a bound player on foot. |
| **K** while carrying | Aim at an equipped mount to transfer the captive to the rear seat. Aim at open ground to set the captive down, still tied. |
| **K** after dismounting | Aim at the mount to lift the captive back onto your shoulders. |
| **U** | Untie the person you are carrying, or aim at a bound player or their mount to untie them. The rope goes to whoever unties it, or drops if their inventory is full. |
| **Ctrl+K** or `/struggle` while tied | Start working free. After 30 seconds you are released and the rope drops. Repeating the action does not restart the timer. |

With GawdAwful's KO installed, reviving a bound player keeps the rope on. An unconscious player can start struggling once they wake up.

The three keys are rebindable in Controls. Keep the active hotbar slot empty for **K** and **U**. Stay within 3.5 blocks with a clear view of the target.

Fit a tame elk with a saddle, bridle and **leather pillion**. The pillion provides the rear passenger seat. After loading a captive, mount the saddle and ride as usual. Dismount before unloading. Other rideable animals need an available passenger seat and must permit you to use them.

## Server behavior and limits

- Raised hands and bindings prevent ordinary attacks, block use and block changes. Bound players can still walk slowly, use chat and manage inventory. Carrying someone slows the carrier.
- Another player can rescue a captive. Death or disconnect of the captive, original binder or current shoulder carrier clears the binding. Restraints are session-only. An abrupt server shutdown can lose a rope.
- During a shoulder carry, the captive lies face down over the right shoulder, legs in front and head behind. The carrier keeps their right elbow outside the legs and reaches inward across the thighs. The client attaches the captive to the animated upper torso each frame so they follow the carrier's stride and turns. The server still treats them as a passenger. On the elk, the captive lies belly-down across the pillion, with their head and legs hanging on opposite sides. The captive follows the animated leather pad on the elk's rear. Other mounts keep their usual seat transforms. There is no separate rope mesh on the wrists. Character skins, gear and first-person settings can affect clipping.
- The mod is intended for cooperative roleplay. It does not police other mods' commands, inventory interfaces or modified clients.

## Build

On Windows, install PowerShell 7.4 or later, the .NET SDK 8 or later, and the .NET runtime used by your Vintage Story installation. Run this command from the repository root.

```powershell
.\BuildHandcuffs.ps1
```

The script reads the game libraries from `%APPDATA%\Vintagestory` by default. For another location, pass `-Game 'D:\Games\Vintagestory'`. The elk attachment uses the Harmony library bundled with Vintage Story 1.22.8.

The build writes `dist\gahandcuffs-0.1.6.zip` with just the mod DLL, manifest and assets. Install the same ZIP on both sides of the connection.

## Multiplayer testing

The [handcuffs scenario](scenarios/handcuffs.json) uses a separate VS Lab checkout with the handcuffs bridge extensions, including partner surrender, elk equipment, forearm measurement and carry tracing. With that checkout available, run the following from this repository after building. Adjust the lab path as needed.

```powershell
$lab = '..\VS-Lab'
$mod = (Resolve-Path '.\dist\gahandcuffs-0.1.6.zip').Path
$scenario = (Resolve-Path '.\scenarios\handcuffs.json').Path
& "$lab\Pair.ps1" test $scenario -Profile cuffs -Mod $mod -RequireMod gahandcuffs
```

VS Lab supplies rope, stages the partner and equips an elk. The real client binds, carries, transfers, rides, unloads and releases. The scenario measures drift against the animated shoulder and pillion. The default partner runs on the server with simulated return interactions. This covers restraint and escape on the real client. Verifying a second player's UI and network input requires two clients.

The watched value `gahandcuffs-state` is absent or 0 when free, 1 when surrendered, 2 when tied on foot, 3 on a shoulder and 4 on a mount.
