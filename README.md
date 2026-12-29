# RetroArch Sync

Android TV app for Homatics Box R 4K Plus to launch RetroArch and manage configuration sync over SMB.

## Current features

- Launch RetroArch with the config stored on the TV. RetroArch saves its changes to the same file.
- Replace that config with the SMB version on request. The previous file is kept in `backups` (last 5), and a running RetroArch is restarted.
- Open the RetroArch start screen after an install or update, so it can request storage access and unpack its assets.
- Set the SMB folder with configs and the RetroArch folder on the TV once, using the TV file browser. "Оновити конфіг" then lists the configs from SMB and marks the installed one and those with a setup.
- Edit and test SMB connection settings in the app.
- Sync the selected platforms from SMB's `ROMs` and `Covers` folders (`ROMs/NES`, `Covers/NES`). The app compares SMB with the TV, shows the changes and asks before it removes games that are no longer on SMB. Saves are never touched.
- Write the RetroArch playlist for NES, SNES, MegaDrive and PS1, so no scan is needed. NES games use FCEUmm. The previous playlist is kept as `.lpl.bak`.
- Navigate with a gamepad: D-pad moves, A or Start selects, B goes back, L and R change the background. On 8BitDo M30, C also selects.
- Show the backgrounds as a screensaver after 45 seconds without input. Any button returns to the menu.
- Download box art for the games in RetroArch playlists from [libretro-thumbnails](https://github.com/libretro-thumbnails) on GitHub. Existing files are skipped.
- Keep personal settings when the config changes: RetroAchievements, nickname and passwords, language, volume and gamepad order come from the config installed on the TV.
- Install a setup together with the config: `Configs/Purple.cfg` uses the folder `Setups/Purple` on SMB, if it exists. Its `setup.txt` lists the files to copy. The app shows the changes and asks first, saves the old files to `config/backups` (last 5), removes files of the previous setup that the new one does not use, and adds a record to `RetroArch/setup-log.txt`.

## Setups

```text
Назва: Purple ribbon
fonts\menu.ttf -> fonts\  # menu font
nes\FCEUmm.opt -> config\FCEUmm\  # core options
```

The left side is a file in the setup folder, the right side is a path inside the `RetroArch` folder on the TV. A path that ends with a slash keeps the file name. Text after `#` is a note shown in the app. Configs, saves, states, games and playlists cannot be a target.

## Project structure

- `Activities/` contains the Android activity, home navigation, SMB settings UI and RetroArch integration.
- `Services/` contains persistent settings, SMB connection data and the SMB client.
- `UI/` contains reusable pixel controls and background rendering.
- `Assets/` contains the backgrounds and font used at runtime.
- `Resources/` contains Android launcher and menu icons and string resources.

## Build

Requires the .NET 10 Android workload, Android SDK, and a supported JDK.

```powershell
dotnet publish .\RetroArchSync.csproj -f net10.0-android -c Release -p:RuntimeIdentifier=android-arm
```

The APK is produced under `bin/Release/net10.0-android/android-arm/`.

## Local secrets and generated files

Do not commit signing keystores, local credentials, build outputs, or device screenshots. Configure SMB credentials on the device.

## Contributions

See [CONTRIBUTING.md](CONTRIBUTING.md) for branch names and commit messages.

## Font credit

BoldPixels by Yūki (@yukipixels) is included under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The font file is unmodified. See [the license](Assets/Fonts/LICENSE-BoldPixels.txt).
