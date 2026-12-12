# Second Crucible Mod | Quick install

[简体中文](INSTALL-QUICK.zh-CN.md)

## 1 · Check your Steam Build ID before downloading

Only **Steam public Build 22928553** of **No Rest for the Wicked** is supported. Other builds are not guaranteed to work. If your Build ID differs, stop here and wait for a compatible release.

In Steam Library, right-click the game → **Properties → Installed Files** and look for **Build ID**. If Steam doesn't show it, find `steamapps/appmanifest_1371980.acf` in the Steam library where the game is installed, open it in a text editor, and read the `buildid` value. To find `steamapps`, use **Manage → Browse local files** and go up two folders from the game folder. Don't edit the manifest.

## 2 · Install MelonLoader

[MelonLoader 0.7.3](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3) is the verified loader version. Open its official Windows installer, select **No Rest for the Wicked** and version **0.7.3**, then click **Install**. If the game is missing from the list, use **Add Game Manually** and select `NoRestForTheWicked.exe` in the game's installation folder.

## 3 · Choose what to download

Open [GitHub Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases) and expand **Assets** on the latest published release (currently `v0.11.0`). Download the files you want from that release:

| File | What it's for |
|---|---|
| `CrucibleUnlock.dll` | Core: unlocks and fixes the Crucible trials. |
| `NRFWBowgunAudioSync.dll` | Separate bowgun audio/input component. Add it to the core for the full reinforced bowgun setup. |
| `NRFWNecromancy.dll` | Standalone Necromancer plugin; it can be installed without either of the other DLLs. |
| `NRFWNecromancyBossRunes-icons.zip` | Optional Necromancer rune and Codex icons; without it the plugin uses stock icons. |
| `NRFWArsenal.dll` *(unreleased trunk)* | Optional Arsenal (82 unreleased items, 15 rune icons, shield polish) + Plague Whip. **If installed with `NRFWNecromancy.dll`, both must be the paired release (`NRFWNecromancy > 0.27.6` with `NativeDetourCoordinator`); pairing with an older Necromancy DLL (`<= 0.27.6`) can trigger a `0xc00000fd` stack overflow.** |

## 4 · Put the files in place and launch

1. With the game closed, right-click it in Steam Library → **Manage → Browse local files**. Open `Mods` in the folder that contains the game executable, or create it if missing.
2. Copy your chosen DLLs directly into `Mods`. If you downloaded the icon ZIP, extract it into `UserData` (create it if needed) so that `UserData/NRFWNecromancyBossRunes/` contains the images. Don't put the ZIP in `Mods`.
3. If you installed Necromancy, [back up your saves](#remove-or-roll-back) before the first launch. Then launch from Steam. With the core installed, go to the second offering bowl in the Crucible hub. If you installed Necromancy, give the main menu a few seconds before you enter a world (see the [Necromancy guide](docs/necromancy.md#before-you-play)).

## Settings and multiplayer

No config edits are required to install. To change settings, launch once, quit, and edit the existing sections in `UserData/MelonPreferences.cfg`. Don't overwrite the shared file or copy in a section from an older guide.

- `[CrucibleUnlock]`: `boss_trace_drop_amount` defaults to `300` (integer `0`–`1000`; `0` disables the eligible Boss trace drops). On the unreleased mainline core (**0.11.8**), this override applies only offline. The reinforced bowgun LB special-combo override also applies only to the local hero offline; online uses the game's original drop amounts and special combos. The downloadable `v0.11.0` does not include these safeguards. See [core settings](README.md#core-settings) for the version label.
- `[NRFWNecromancy]`: see the [Necromancy guide](docs/necromancy.md) for settings and how to get the runes and Codex. Solo play is recommended; `coop_sync` safe mode is available but hasn't been play-tested.
- `[NRFWArsenal]` *(unreleased trunk)*: disabled in online rooms by default (`allow_online_coop = false`) so online sessions stay vanilla unless explicitly opted in with matching peers. When paired with `NRFWNecromancy.dll`, always keep both DLLs from the same release (`NRFWNecromancy > 0.27.6`).
- Everyone in a modded multiplayer session must use the same mod versions and, for Necromancy, the same configuration. The Third and Fourth Crucibles have not been play-tested in multiplayer.

## Remove or roll back

1. **Quit the game.** In File Explorer, open `%USERPROFILE%\AppData\LocalLow\Moon Studios\NoRestForTheWicked` and copy the entire `DataStore` folder somewhere safe outside the game and save folders. Back up before first using Necromancy too, so you have a copy from before any custom items entered the save.
2. Delete the ones you installed from `Mods`: `CrucibleUnlock.dll`, `NRFWBowgunAudioSync.dll`, `NRFWNecromancy.dll`, `NRFWArsenal.dll`. For a rollback, put the matching DLLs from the older release in their place; don't leave both versions installed. You can remove the optional icon folder separately. Leave other mods' files alone.
3. **If Eleanor stocked custom Boss runes, removing or downgrading Necromancy can cause save-loading errors.** Custom runes and the Codex may be missing when you load without the plugin. If loading fails, quit and restore the compatible plugin and rune configuration before trying again, or restore a backup from before the custom items were added. A DLL rollback doesn't roll back your save.

[Back to the project](README.md)
