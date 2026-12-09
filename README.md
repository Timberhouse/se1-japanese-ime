# Japanese IME for Space Engineers

A Windows x64 client plugin for Space Engineers 1 and PveTeam SE Launcher. It enables Microsoft Japanese IME in focused game text fields, including single-line and multiline editors. The input field shows a small **日** marker while Japanese input is active.

[日本語の導入・検証手順](README.ja.md)

The Windows .NET 10 release DLL also passed a standalone load and initialization check with Pulsar 2.4.3 Interim. See the Japanese guide for local installation, runtime selection, and the separate Plugin Hub submission paths. Version 0.1.11 routes composition and candidate UI messages from the game window to the default Windows IME UI. Local loading and initialization were checked on Pulsar 2.4.3 Interim and Legacy. The in-game UI fix awaits verification.

## Behavior

- Japanese input follows the focused text field. Outside the field, the game returns to alphanumeric input. Re-entering an editable field restores the last mode used in the current game session.
- An IME confirmation key is withheld from the game's keyboard state. Press Enter again to submit chat or insert a newline as appropriate.
- If a Windows overlay takes focus, unfinished composition is canceled. The previous input mode is restored when the game returns to the foreground and a text field has focus.
- Two thread-local Win32 hooks observe input messages for the game window in the current process. Both forward the original messages unchanged. The plugin reads committed composition results through IMM, removes duplicate character notifications in its own queue, and delivers the ordered text through the game editor input buffer. Typed text stays in memory and is neither logged nor transmitted.

## Compatibility

Version 0.1.6 was tested with Steam Space Engineers 1.211.019, PveTeam SE Launcher 0.4.9 and Microsoft Japanese IME. Version 0.1.8 was tested in-game for candidate positioning and input delivery. Version 0.1.9 fixes a duplicated suffix by treating the full composition result as authoritative over subsequent individual character notifications. The fix passed a standalone regression check and is pending in-game retesting. A game font capable of displaying Japanese glyphs is required. Font and localization files are installed separately.

## Build

Use a Windows x64 machine with the .NET 10 SDK, the Steam game and SE Launcher installed. From this repository:

```powershell
dotnet build .\src\JapaneseIme.csproj -c Release -f net10.0-windows `
  "-p:GameBin=$gameBin" "-p:LauncherBin=$launcherBin"
```

Set `$gameBin` to the game's `Bin64` directory and `$launcherBin` to the launcher's `current` directory. The game, launcher, Harmony and NLog assemblies are build references supplied by these installations.

For a Pulsar Legacy build, use `-f net48` and set `-p:PulsarLegacyBin` to the `Libraries/Legacy` directory in Pulsar. Both builds use the same Windows-specific sources and explicit using directives.

For local testing, place `Plugin.SE1JapaneseIme.dll` and `Plugin.SE1JapaneseIme.deps.json` from `src/bin/Release/net10.0-windows` into `%APPDATA%\CringeLauncher\plugins\Plugin.SE1JapaneseIme\` and start the game through SE Launcher.


For a source-only compilation against the official launcher SDK:

```powershell
dotnet build .\src\JapaneseIme.csproj -c Release -p:UseLauncherSdk=true `
  --source https://ng.zznty.net/v3/index.json `
  --source https://api.nuget.org/v3/index.json
```

This uses the pinned CringePlugins 0.4.9 SDK. The dependency graph produces legacy framework compatibility warnings from the SDK packages. Use the installed-DLL build above for local installation.

## Plugin Hub

Version 0.1.7 removes the launcher window subclass and launcher-specific key interception. Harmony patches target Space Engineers game assemblies. The Windows IME context of the game window is used for composition position and input mode. The [PveTeam PluginHub](https://github.com/PveTeam/PluginHub) documents its submission process. It requires a GitHub source repository and a separate pull request containing an XML entry in its `Plugins` directory.
