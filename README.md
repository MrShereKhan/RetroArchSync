# RetroArch Sync

Android TV app for Homatics Box R 4K Plus to launch RetroArch and manage configuration sync over SMB.

## Current features

- Browse the games on the TV by cover and start one directly in RetroArch. Left and Right choose a game, L and R (or Up and Down) change the console. The list comes from the RetroArch playlists.
- Open the RetroArch menu with the config stored on the TV. RetroArch saves its changes to the same file.
- Replace that config with the SMB version on request. The previous file is kept in `backups` (last 5), and a running RetroArch is restarted.
- Open the RetroArch start screen after an install or update, so it can request storage access and unpack its assets.
- Select the local config directory and browse SMB for a `.cfg` file using the TV file browser.
- Edit and test SMB connection settings in the app.
- Sync the selected platforms from SMB's `ROMs` and `Covers` folders (`ROMs/NES`, `Covers/NES`). The app compares SMB with the TV, shows the changes and asks before it removes games that are no longer on SMB. Saves are never touched.
- Write the RetroArch playlist for NES, SNES, MegaDrive and PS1, so no scan is needed. NES games use FCEUmm. The previous playlist is kept as `.lpl.bak`.
- Navigate with a gamepad: D-pad moves, A or Start selects, B goes back, L and R change the background. On 8BitDo M30, C also selects.
- Show the backgrounds as a screensaver after 45 seconds without input. Any button returns to the menu.
- Download box art for the games in RetroArch playlists from [libretro-thumbnails](https://github.com/libretro-thumbnails) on GitHub, and copy the app backgrounds to `RetroArch/wallpapers` for the RetroArch menu. Existing files are skipped.
- Write darkened menu backgrounds to `RetroArch/wallpapers-dark`. With `menu_wallpaper_opacity = "1.0"` a running game does not show through the menu.
- Copying shaders and overlays is planned.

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

Bungee by David Jonathan Ross is included under the SIL Open Font License 1.1. See [the license](Assets/Fonts/LICENSE-Bungee.txt).
