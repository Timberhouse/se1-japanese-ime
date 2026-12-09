# Space Engineers 日本語 IME プラグイン

[English](README.md)

Windows 版 Space Engineers 1 のチャット欄、インベントリ検索欄など、編集可能なテキスト欄で Microsoft 日本語 IME を使えるようにします。

## 初回公開版

初回公開版は **0.1.11** です。Windows x64、Microsoft 日本語 IME、日本語の文字を表示できるゲーム用フォントが必要です。

| ランチャー | 使用するビルド |
| --- | --- |
| SE Launcher（Cringe Launcher）0.4.9 | .NET 10 |
| Pulsar 2.4.3 Interim | .NET 10 |
| Pulsar 2.4.3 Legacy | .NET Framework 4.8 |

Steam 版 Space Engineers 1.211.019 の DLL を使い、両ランタイム向けのビルドを確認しました。Pulsar Legacy／Interim では、0.1.11 のローカル版についてゲーム内の動作確認報告があります。Hub 経由の導入確認は公開後に行います。

## 使い方

1. テキスト欄にフォーカスを置き、日本語入力に切り替えます。欄の右上に **日** が表示されます。
2. 入力して候補を選び、Enter で確定します。チャットでは次の Enter で送信します。
3. 欄を離れると半角英数に戻り、再び入力欄にフォーカスを置くと、同じゲーム起動中に最後に使った入力モードへ戻ります。

<a id="local-install"></a>

## ローカル導入とビルド

手動導入はゲームを終了してから行います。

| ランチャー | 配置 |
| --- | --- |
| SE Launcher | .NET 10 版の ZIP を展開し、 Plugin.SE1JapaneseIme フォルダー を %APPDATA%\CringeLauncher\plugins\ に配置 |
| Pulsar Interim | .NET 10 版の ZIP を展開し、 Plugin.SE1JapaneseIme フォルダー を %APPDATA%\Pulsar\Interim\Local\ に配置 |
| Pulsar Legacy | Legacy 用 ZIP を展開し、 Plugin.SE1JapaneseIme フォルダーを %APPDATA%\Pulsar\Legacy\Local\ に配置 |

Pulsar は使用するランタイムの実行ファイルで起動し、プラグイン画面でローカル項目を有効にします。Interim が Legacy のデータフォルダーを使う構成では、実際に読み込まれる Local フォルダーに Interim 版を配置します。

ビルドには Windows x64、.NET 10 SDK、Steam 版 SE1 と対象ランチャーが必要です。リポジトリのルートで実行します。

```powershell
dotnet build .\src\JapaneseIme.csproj -c Release -f net10.0-windows `
  "-p:GameBin=$gameBin" "-p:LauncherBin=$launcherBin"

dotnet build .\src\JapaneseIme.csproj -c Release -f net48 `
  "-p:GameBin=$gameBin" "-p:PulsarLegacyBin=$pulsarLegacyBin"
```

$gameBin はゲームの Bin64、$launcherBin は SE Launcher の current、$pulsarLegacyBin は Pulsar の Libraries\Legacy を指します。

## 実装とプライバシー

Windows の IME メッセージをゲームウィンドウで観測し、確定文字をフォーカス中の欄へゲーム標準の編集処理を通して渡します。Harmony のパッチ対象はゲーム本体です。入力した文字列の記録や送信は行いません。
