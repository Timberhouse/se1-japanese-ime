# Japanese IME for Space Engineers

A Windows x64 client plugin for Space Engineers 1 and PveTeam SE Launcher. It enables Microsoft Japanese IME in focused game text fields, including single-line and multiline editors. The input field shows a small **日** marker while Japanese input is active.

[日本語の導入・検証手順](README.ja.md)

## Behavior

- Japanese input follows the focused text field. Outside the field, the game returns to alphanumeric input. Re-entering an editable field restores the last mode used in the current game session.
- An IME confirmation key is withheld from the game's keyboard state. Press Enter again to submit chat or insert a newline as appropriate.
- If a Windows overlay takes focus, unfinished composition is canceled. The previous input mode is restored when the game returns to the foreground and a text field has focus.
- The Win32 low-level keyboard hook observes key transitions for IME handling and always passes them down the Windows hook chain. The plugin reads committed composition text through IMM and hands it to the game editor. It does not log typed text or transmit input.

## Compatibility

Tested with Steam Space Engineers 1.211.019, PveTeam SE Launcher 0.4.9 and Microsoft Japanese IME. A game font capable of displaying Japanese glyphs is required. Font and localization files are installed separately.

## Build

Use a Windows x64 machine with the .NET 10 SDK, the Steam game and SE Launcher installed. From this repository:

```powershell
dotnet build .\src\JapaneseIme.csproj -c Release `
  "-p:GameBin=$gameBin" "-p:LauncherBin=$launcherBin"
```

Set `$gameBin` to the game's `Bin64` directory and `$launcherBin` to the launcher's `current` directory. The game, launcher, Harmony and NLog assemblies are build references supplied by these installations.

For local testing, place `Plugin.SE1JapaneseIme.dll` and `Plugin.SE1JapaneseIme.deps.json` from `src/bin/Release/net10.0-windows` into `%APPDATA%\CringeLauncher\plugins\Plugin.SE1JapaneseIme\` and start the game through SE Launcher.


For a source-only compilation against the official launcher SDK:

```powershell
dotnet build .\src\JapaneseIme.csproj -c Release -p:UseLauncherSdk=true `
  --source https://ng.zznty.net/v3/index.json `
  --source https://api.nuget.org/v3/index.json
```

This uses the pinned CringePlugins 0.4.9 SDK. The dependency graph produces legacy framework compatibility warnings from the SDK packages. Use the installed-DLL build above for local installation.

## Plugin Hub

The [PveTeam PluginHub](https://github.com/PveTeam/PluginHub) documents its submission process. It requires a GitHub source repository and a separate pull request containing an XML entry in its `Plugins` directory.
