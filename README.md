# Japanese IME for Space Engineers

[日本語](README.ja.md)

A Windows client plugin that enables Microsoft Japanese IME in Space Engineers 1 chat, inventory search, and other editable game text fields.

## First public release

Version **0.1.11** supports Microsoft Japanese IME on Windows x64. A game font that includes Japanese glyphs is required.

| Launcher | Local build |
| --- | --- |
| SE Launcher (Cringe Launcher) 0.4.9 | .NET 10 |
| Pulsar 2.4.3 Interim | .NET 10 |
| Pulsar 2.4.3 Legacy | .NET Framework 4.8 |

Both builds were compiled against Steam Space Engineers 1.211.019. In-game testing of the local 0.1.11 build was reported successful on Pulsar Legacy and Interim. Installation through the Plugin Hubs is pending.

## Usage

1. Focus an editable field and switch Microsoft IME to Japanese input. A small **日** appears at the upper right of the field.
2. Type and select a conversion candidate. Enter commits the conversion. In chat, press Enter again to send.
3. Leaving the field returns the game to alphanumeric input. Focusing an editable field restores the last input mode used in the session.

See the [local installation and build guide](README.ja.md#local-install) for manual testing.
