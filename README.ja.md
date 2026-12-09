# Space Engineers 日本語 IME プラグイン

対象は Windows x64 の Steam 版 Space Engineers 1.211.019（Steam Build ID 26815036）と PveTeam SE Launcher 0.4.9（6e2b55f）。プラグインは 0.1.11 です。以前の版から更新するときは、ゲームを終了してから 使用しているランチャーの配布ファイルを置き換えてください。

## 導入

1. SE Launcher 経由のゲームが終了している状態で、配布 ZIP を `%APPDATA%\CringeLauncher\plugins` に展開します。
2. `plugins\Plugin.SE1JapaneseIme\` に `Plugin.SE1JapaneseIme.dll` と `Plugin.SE1JapaneseIme.deps.json` が並んでいることを確認します。
3. 普段どおり SE Launcher 経由で起動します。0.4.9 はサブフォルダー内の依存関係マニフェストからローカルプラグインを読み込みます。
4. ランチャーの **Plugin List → Installed Plugins** に **Japanese IME for Space Engineers** が表示されます。ログにも `Plugin.SE1JapaneseIme` が記録されます。

アンインストールするには、ゲーム終了後に `Plugin.SE1JapaneseIme` フォルダーを削除します。プラグインは日本語表示用のフォント MOD とローカライズ設定を利用するため、既存の設定を有効にした状態で試してください。

## Pulsar でのローカル検証と公開方針

0.1.11 は Pulsar Legacy と Interim で共通するゲーム側のウィンドウ処理から、未確定文字と候補の表示に必要なメッセージを Windows の標準 IME UI に渡します。両ランタイムでローカル読み込みと初期化・解除を確認しました。ゲーム内での表示は確認待ちです。Interim で既に読み込めている場合は、同じ場所の DLL を .NET 10 版で上書きしてください。Legacy では Legacy 用 ZIP の plugin.dll を上書きします。

| 起動方法 | ランタイム | 0.1.10 の確認状況 |
| --- | --- | --- |
| PveTeam SE Launcher（Cringe Launcher） | .NET 10 | 0.1.9 のゲーム内動作と 0.1.10 の単体検証を確認 |
| Pulsar 2.4.3 の `Interim.exe` | .NET 10 / CoreCLR | 同じ配布 DLL を Pulsar のローカルローダーで読み込み、別プロセスで初期化と解除を確認。ゲーム内の IME 操作は未確認 |
| Pulsar 2.4.3 の `Legacy.exe` | .NET Framework 4.8 / CLR | Legacy 専用の `net48` ZIP を使用。単体プロセスで読み込み・初期化・解除を確認。ゲーム内入力は未確認 |

Pulsar Interim で試すには、ゲーム終了後、配布 ZIP 内の `Plugin.SE1JapaneseIme.dll` を Pulsar のデータディレクトリの `Interim\Local\` **直下**に置きます。`Interim` データフォルダーが存在しない構成では Interim が `Legacy` にフォールバックするため、`Legacy\Local\` を使用します。Pulsar のデータを AppData に置く構成では、ベースは `%APPDATA%\Pulsar` です。フォルダーが `Legacy` でも、実際の起動は `Interim.exe` を使用します。Pulsar のプラグイン画面でローカル項目を有効にして再起動します。現行 DLL はホストの依存 DLL を使い、Pulsar への直接配置には `.deps.json` は不要です。確認する場合はログの `Flavour: Interim` と `Runtime: CoreCLR` を参照してください。 [Pulsar の起動案内](https://github.com/SpaceGT/Pulsar/blob/main/README.md) · [Pulsar 向けテンプレートの配置仕様](https://github.com/CometWorks/client-plugin-template#deployment)

ゲーム内の確認では、チャットと複数行欄で候補位置、重複のない確定、確定 Enter と送信 Enter、欄外クリック、Win+Shift+S 後の復帰を確認します。既報の `Legacy\Local` 配置での動作は、起動フレーバーと DLL の版が確認できるまで、Legacy ランタイムの動作実績に含めません。

同じ GitHub の公開ソースを使い、Hub ごとに XML と PR を用意します。Pulsar Legacy で手動検証する場合は、Legacy 用 ZIP のフォルダーを `%APPDATA%\Pulsar\Legacy\Local\` に展開し、`Legacy.exe` で起動して一覧から有効にします。

- **PveTeam SE Launcher** は `PveTeam/PluginHub` の `Plugins` へ投稿します。XML の `Id` に `OWNER/REPO` を指定し、公開コミットを固定します。0.1.7 でランチャーのウィンドウのサブクラス化とランチャー固有のキー処理を削除しました。審査では、同一プロセス内での Win32 メッセージ観測、OS 標準の IMM API、ゲーム DLL の Harmony パッチを明記します。 [投稿先](https://github.com/PveTeam/PluginHub) · [公開規約](https://wiki.zznty.net/en/se-launcher/development/publishing/guidelines)
- **Pulsar** は SE1 用の `StarCpt/PluginHub` の `Plugins` へ投稿します。XML の `Id` は固定 GUID、`RepoId` は `OWNER/REPO` です。`SourceDirectories` に `src`、`Platforms` に `Windows` を指定し、`Runtimes` は検証済みの値に合わせます。公開 Wiki は .NET Framework 4.8 と明示的な `using` を求めています。公式テンプレートは `net48` と `net10.0` の双方を扱うため、Interim 専用で申請する場合はメンテナーに可否を確認します。 [投稿先](https://github.com/StarCpt/PluginHub) · [公開規約](https://github.com/StarCpt/PluginHub/wiki/Plugins) · [XML サンプル](https://github.com/StarCpt/PluginHub/blob/main/SamplePlugin.xml)

0.1.10 は同じソースを .NET 10 と `net48` 向けにビルドできます。明示的な `using` を使用する共通ソースは、Pulsar 2.4.3 付属のコンパイラでも .NET Framework 4.8 の参照アセンブリでコンパイルを確認しました。Pulsar のゲーム内検証では、ローカル DLL に加えて `Sources` の開発フォルダーからのソースビルドも確認できます。 [Pulsar 向け開発テンプレート](https://github.com/CometWorks/client-plugin-template)

## ビルド

Windows で .NET 10 以降の SDK を使います。ターゲットは `net10.0-windows`（x64）です。ゲームの `Bin64` とランチャーの `current` を指定してください。

```powershell
dotnet build .\src\JapaneseIme.csproj -c Release -f net10.0-windows `
  '-p:GameBin=C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineers\Bin64' `
  "-p:LauncherBin=$env:LOCALAPPDATA\CringeLauncher\current"
```

Legacy 向けは `-f net48` と `-p:PulsarLegacyBin=<Pulsar の Libraries\Legacy>` を指定します。各出力は `src\bin\Release\net10.0-windows\` と `src\bin\Release\net48\` です。導入に使うファイルは DLL と同名の `.deps.json` です。ゲームの Sandbox／VRage DLL とランチャーの `0Harmony.dll`、`NLog.dll` をビルド時に参照し、実行時はホストにある同じアセンブリを使用します。

.NET 10 のターゲティングパックを取得できない環境では、同梱のオフライン用スクリプトでビルドできます。SE Launcher 0.4.9 の `Basic.Reference.Assemblies.Net100.dll` に収録された .NET 10 の参照アセンブリと、ローカルの .NET 10 Windows Desktop ランタイムを使います。配布 DLL はこの構成でビルドしました。

```powershell
.\src\Build-Offline.ps1 `
  -GameBin 'C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineers\Bin64' `
  -LauncherBin "$env:LOCALAPPDATA\CringeLauncher\current" `
  -DesktopRuntime 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\10.0.15'
```

## 入力経路

- ゲームの公開ウィンドウ API と現在のプロセス ID で対象を特定し、同じプロセス内の対象ウィンドウのスレッドに限定して Windows メッセージを観測します。キューに投稿された IME メッセージと、ウィンドウに直接送られた IME メッセージの両方を処理し、元の処理へそのまま渡します。Harmony パッチの対象は Space Engineers 本体のアセンブリです。ゲーム標準の IME 処理が既に稼働している場合は、標準経路に委ねます。
- `WM_IME_COMPOSITION` の確定文字と通常の `WM_CHAR` を入力順にゲーム側の文字バッファへ渡します。確定結果から生じる重複文字はプラグインのキューで除外します。カーソル、選択範囲、最大長、編集通知は標準の入力欄が処理し、Windows の変換表示と候補ウィンドウは、フォーカス中の欄のキャレット位置に合わせます。
- 対象は、ゲームの `IMyImeActiveControl` を実装し、現在フォーカスされている編集欄です。ゲーム標準の単行欄と編集可能な複数行欄に対応し、画面名、欄の名前、描画座標による対象の絞り込みはありません。欄の外をクリックして元の欄にフォーカスが残る場合も、そのフォーカスを解除します。チャットでは `EnterPressed` が `MyGuiScreenChat.OnInputFieldActivated(MyGuiControlTextbox)` に接続されています。変換中に押された Enter や Esc は、IME に届くようにしつつ、ゲームのキーボード状態から除外します。Enter は変換が終わっても押し続けている間は遮断し、次の押下で送信できます。日本語 IME のスペースと半角／全角キーもゲーム操作への伝播を抑え、対象欄とゲームウィンドウのフォーカスに応じて Windows IME の開閉状態を制御します。欄を離れると、直前の IME モードを記憶して変換を取り消し、欄の外では半角英数に戻します。次に対象欄に入ると、同じ起動中に最後に使ったモードを復元します。欄を離れる直前が半角英数なら半角英数のままです。日本語入力中はフォーカス中の入力欄の右上に「日」を描画します。Windows の別ウィンドウにより中断された変換は取り消し、ゲームが前面に戻るとフォーカス中の入力欄で IME コンテキストを再確認して入力モードを復元します。インベントリの左右の検索欄では `TextChanged` が検索コントローラーまで伝わります。欄やウィンドウのフォーカスが変わったときは、保留中の確定文字を破棄して変換を取り消します。
- 入口は `JapaneseIme.Plugin`（`VRage.Plugins.IPlugin`）です。公開ミラーの `TestPlugin` でターゲットと入口を確認し、インストール済み 0.4.9 の DLL でローカル読み込みを確認しました。`CringePlugins.Templates` のディレクトリは公開ミラーで確認できましたが、テンプレート本体と案内 Wiki は取得できませんでした。

## 確認状況

インストール済み DLL を使う Release ビルドに成功しました。.NET 10.0.15 の別プロセスで、ローカル DLL の検出、ゲーム DLL へのパッチの適用と解除、Win32 メッセージの観測と元のウィンドウへのマウスイベントの伝達を確認しました。模擬入力で確定文字の重複除去と通常文字との順序、変換確定 Enter と押し直した Enter の区別、ウィンドウ中断時の保留文字列の破棄を確認しました。

ゲーム内で日本語入力を確認済みなのは 0.1.6 です。0.1.8 では 0.1.7 で報告された確定文字の欠落と候補位置を修正しました。別プロセスでキュー経由の IME メッセージの受信と二重処理防止を確認しました。0.1.8 では候補位置と入力欄への反映をゲーム内で確認しました。0.1.9 では、確定結果の後に個別の文字通知が届いても変換結果の末尾が重複しないよう修正しました。模擬入力で「テストスト」の再発防止を確認し、ゲーム内での再確認を待っています。

1. ローカルのワールドでチャットを開き、Microsoft IME のひらがなモードで `kouzouzai` と入力します。変換候補から **構造材** を選びます。最初の Enter で欄に一度だけ入り、次の Enter で送信されることを確認します。
2. インベントリで検索欄が表示される状態に切り替え、同じ語を確定して検索結果が更新されることを確認します。
3. 変換中に Esc を押し、欄を開いたまま変換が取り消されることを確認します。変換中に別の欄へ移った場合、前の文字が新しい欄へ入らないことも確認します。
4. 日本語入力が有効なときだけ欄の右上に「日」が表示されることを確認します。欄を閉じた後は通常操作に戻り、メニュー・ポーズ画面でクリックできること、およびチャットを開き直すと離れる直前の入力モードに戻ることを確認します。

5. 日本語の変換中に Win+Shift+S で撮影し、ゲームに戻ります。同じ欄を開いたまま日本語入力が再開できることと、中断された変換が後から挿入されないことを確認します。

ログは `%APPDATA%\CringeLauncher\logs` と `%APPDATA%\SpaceEngineers` にあります。症状の切り分けには、`Plugin.SE1JapaneseIme` と `Japanese IME` を含む行、および問題が発生した欄とキー操作が役立ちます。

[PveTeam の公開ミラー](https://github.com/PveTeam/se-launcher) | [TestPlugin のビルド設定](https://raw.githubusercontent.com/PveTeam/se-launcher/master/TestPlugin/TestPlugin.csproj) | [TestPlugin の入口](https://raw.githubusercontent.com/PveTeam/se-launcher/master/TestPlugin/Plugin.cs)
