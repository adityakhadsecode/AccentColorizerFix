# AccentColorizerFix

Keeps the Windows 11 File Explorer icons (context menu, command bar, search filters) in your accent color, and keeps them in sync every time the accent changes.

It's a drop-in replacement for [AccentColorizer-E11](https://github.com/krlvm/AccentColorizer-E11). It was written because E11 left icons in mixed colors when the accent changed often, for example when the accent follows the wallpaper.

![Icons switching from a broken half-teal, half-pink state to the accent, then following every accent change](docs/demo.gif)

| Before: AccentColorizer-E11 | After: AccentColorizerFix |
|---|---|
| ![Before: half the icons teal, half pink, none in the accent](docs/before.png) | ![After: every icon in the accent color](docs/after.png) |

The "before" icons are the real files E11 left behind after it crashed partway through. The "after" icons are the same files rebuilt by AccentColorizerFix.

**[Download the latest release](https://github.com/adityakhadsecode/AccentColorizerFix/releases/latest)**

## The problem it fixes

AccentColorizer-E11 recolors the SVG glyphs under
`C:\Windows\SystemApps\MicrosoftWindows.Client.FileExp_cw5n1h2txyewy\FileExplorerExtensions\Assets\images\contrast-standard`
by searching for the *last* accent color it remembers and replacing it with the new one.

Windows keeps many of those files open. When E11 reaches a locked file, it throws an `IOException` and exits partway through. Then:

- icons it already processed have the new color, and the rest keep the old one;
- its saved "last accent" no longer matches those leftover icons, so later runs never fix them;
- with automatic (wallpaper-based) accent colors, this happens again with every wallpaper change.

## How AccentColorizerFix works

| | AccentColorizer-E11 | AccentColorizerFix |
|---|---|---|
| Recolor method | replace *last* accent → new accent | rebuild **every** icon from a clean template in the new accent |
| Locked file | crashes, stops halfway | moves the locked file aside and writes the new one |
| Missed icons | stay wrong forever | rechecked every 30 s and repaired |
| Windows update replaces icons | colors drift | new stock icons are adopted as templates automatically |
| Errors | process dies | caught, logged to `log.txt`, keeps running |

- Watches `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent` and applies changes within about 2 seconds.
- Light-theme glyphs use `ImmersiveSystemAccent`, and dark-theme glyphs use `ImmersiveSystemAccentLight2`, read from `AccentPalette`.
- Runs as a single small background process with no window and no tray icon.

## Requirements

- Windows 11 with the new File Explorer
- .NET Framework 4.x (already part of Windows)
- Write access to the glyph folder. If it doesn't have access, the app asks once for admin rights (UAC) and runs `takeown` + `icacls` on that folder only.

## Install

1. **Start from stock icons.** If you used AccentColorizer-E11 before, run `AccentColorizer-E11.exe -Revert`, or set your accent to the default blue `#0078D4` and let E11 finish once. Templates are taken from the icons as they are now, so they must be the original blue ones.
2. Build:
   ```powershell
   .\build.ps1
   ```
3. Install. This takes E11 out of startup, saves the templates, adds AccentColorizerFix to startup and starts it:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```

## Usage

```text
AccentColorizerFix.exe                 run in the background (single instance)
AccentColorizerFix.exe -once           recolor once and exit
AccentColorizerFix.exe -snapshot       rebuild templates from the current icons (stock icons only)
AccentColorizerFix.exe -takeownership  (admin) grant write access to the glyph folder
```

Everything it does is written to `log.txt` next to the exe.

## Uninstall

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

This stops the app, removes it from startup and restores the E11 startup shortcut if `install.ps1` moved it.

## Project layout

```text
src/AccentColorizerFix.cs   the whole app (C# 5, no dependencies)
build.ps1                   builds AccentColorizerFix.exe with the csc.exe that ships with Windows
install.ps1                 snapshot templates + set up autostart
uninstall.ps1               undo install.ps1
```

`templates/`, `log.txt` and the exe are created per machine and are not in the repo.

## Credits

The idea and the glyph locations come from [AccentColorizer-E11](https://github.com/krlvm/AccentColorizer-E11) by krlvm. This project is independent and contains none of its code.

## License

[MIT](LICENSE)
