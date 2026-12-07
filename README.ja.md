# Space Engineers 日本語 IME プラグイン

対象は Windows x64 の Steam 版 Space Engineers 1.211.019（Steam Build ID 26815036）と PveTeam SE Launcher 0.4.9（6e2b55f）。プラグインは 0.1.6 です。以前の版から更新するときは、ゲームを終了してから DLL と .deps.json の両方を置き換えてください。

## 導入

1. SE Launcher 経由のゲームが終了している状態で、配布 ZIP を `%APPDATA%\CringeLauncher\plugins` に展開します。
2. `plugins\Plugin.SE1JapaneseIme\` に `Plugin.SE1JapaneseIme.dll` と `Plugin.SE1JapaneseIme.deps.json` が並んでいることを確認します。
3. 普段どおり SE Launcher 経由で起動します。0.4.9 はサブフォルダー内の依存関係マニフェストからローカルプラグインを読み込みます。
4. ランチャーの **Plugin List → Installed Plugins** に **Japanese IME for Space Engineers** が表示されます。ログにも `Plugin.SE1JapaneseIme` が記録されます。

アンインストールするには、ゲーム終了後に `Plugin.SE1JapaneseIme` フォルダーを削除します。プラグインは日本語表示用のフォント MOD とローカライズ設定を利用するため、既存の設定を有効にした状態で試してください。

## ビルド

Windows で .NET 10 以降の SDK を使います。ターゲットは `net10.0-windows`（x64）です。ゲームの `Bin64` とランチャーの `current` を指定してください。

```powershell
dotnet build .\src\JapaneseIme.csproj -c Release `
  '-p:GameBin=C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineers\Bin64' `
  "-p:LauncherBin=$env:LOCALAPPDATA\CringeLauncher\current"
```

出力は `src\bin\Release\net10.0-windows\` です。導入に使うファイルは DLL と同名の `.deps.json` です。ゲームの Sandbox／VRage DLL とランチャーの `0Harmony.dll`、`NLog.dll` をビルド時に参照し、実行時はホストにある同じアセンブリを使用します。

.NET 10 のターゲティングパックを取得できない環境では、同梱のオフライン用スクリプトでビルドできます。SE Launcher 0.4.9 の `Basic.Reference.Assemblies.Net100.dll` に収録された .NET 10 の参照アセンブリと、ローカルの .NET 10 Windows Desktop ランタイムを使います。配布 DLL はこの構成でビルドしました。

```powershell
.\src\Build-Offline.ps1 `
  -GameBin 'C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineers\Bin64' `
  -LauncherBin "$env:LOCALAPPDATA\CringeLauncher\current" `
  -DesktopRuntime 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\10.0.15'
```

## 入力経路

- ランチャーはゲームのウィンドウを `VRageWindowSurrogate` に差し替えます。`MyScreenManager.HandleInput()` を起点に、UI スレッド上で `CringeLauncher.Render.EarlyWindow` の HWND に WinForms の `NativeWindow` を取り付けて日本語 IME メッセージを受け取ります。ゲームの `MyImeProcessor` が初期化済みの場合は、既存の IME コントロールの経路を利用します。ゲーム側のキー状態は `MyVRageInput` にあり、SDL はこの構成の入力経路に含まれません。
- `WM_IME_COMPOSITION` の `GCS_RESULTSTR` から UTF-16 の結果を取得し、IME 由来の重複文字を抑止します。フォーカス中の欄にゲームスレッドから `MyGuiControlTextbox.InsertCharMultiple(bool, string)` を呼び、既存のカーソル・選択範囲・最大長・変更通知を使います。変換中のプレビューと候補は Windows の IME UI が担当します。
- 対象は、ゲームの `IMyImeActiveControl` を実装し、現在フォーカスされている編集欄です。ゲーム標準の単行欄と編集可能な複数行欄に対応し、画面名、欄の名前、描画座標による対象の絞り込みはありません。欄の外をクリックして元の欄にフォーカスが残る場合も、そのフォーカスを解除します。チャットでは `EnterPressed` が `MyGuiScreenChat.OnInputFieldActivated(MyGuiControlTextbox)` に接続されています。変換中に押された Enter や Esc は、IME に届くようにしつつ、ゲームのキーボード状態から除外します。Enter は変換が終わっても押し続けている間は遮断し、次の押下で送信できます。日本語 IME のスペースと半角／全角キーもゲーム操作への伝播を抑え、対象欄にフォーカスした間だけゲームウィンドウの IMM コンテキストを関連付けます。欄を離れると、直前の IME モードを記憶して変換を取り消し、欄の外では半角英数に戻します。次に対象欄に入ると、同じ起動中に最後に使ったモードを復元します。欄を離れる直前が半角英数なら半角英数のままです。日本語入力中はフォーカス中の入力欄の右上に「日」を描画します。Windows の別ウィンドウにより中断された変換は取り消し、ゲームが前面に戻るとフォーカス中の入力欄で IME コンテキストを再確認して入力モードを復元します。インベントリの左右の検索欄では `TextChanged` が検索コントローラーまで伝わります。欄やウィンドウのフォーカスが変わったときは、保留中の確定文字を破棄して変換を取り消します。
- 入口は `JapaneseIme.Plugin`（`VRage.Plugins.IPlugin`）です。公開ミラーの `TestPlugin` でターゲットと入口を確認し、インストール済み 0.4.9 の DLL でローカル読み込みを確認しました。`CringePlugins.Templates` のディレクトリは公開ミラーで確認できましたが、テンプレート本体と案内 Wiki は取得できませんでした。

## 確認状況

Release ビルドは警告 0 件、エラー 0 件です。ゲームを起動しない .NET 10.0.15 の別プロセスで、依存関係マニフェストからの DLL 解決、ランチャー 0.4.9 のメタデータ検出、実 DLL への 9 メソッドの Harmony パッチの適用と解除、テスト用 WinForms ウィンドウへの受信処理の取り付けと解除、Win32 キーボードフックの登録を確認しました。模擬キー入力で、変換スペース、確定 Enter とキーリピートの抑止、次の Enter、IME 切り替えキー、通常の文字キー、欄を離れた後のスペースを確認しました。テスト用ウィンドウでマウスボタンの押下と解放が受信処理を通過することも確認しました。このテスト用ウィンドウでは IMM コンテキストを利用できず、日本語入力の切り替えと「日」の描画はゲーム内で確認が必要です。

実際のゲームウィンドウでのプラグイン読み込み、Microsoft IME の候補表示と切り替え、および次の入力操作は確認待ちです。0.1.0 の実機ログではプラグインの初期化を確認でき、入力ウィンドウへの接続完了の記録はありませんでした。0.1.1 ではウィンドウ接続、対象欄のフォーカス、最初の変換開始・結果を、入力文字を含めずログに記録します。

まずチャットと検索に加え、名前欄などの単行欄と、説明文などの複数行編集欄で試します。欄外の余白をクリックした場合と、別の欄へフォーカスを移した場合の両方で、モードと「日」の表示を確認します。
1. ローカルのワールドでチャットを開き、Microsoft IME のひらがなモードで `kouzouzai` と入力します。変換候補から **構造材** を選びます。最初の Enter で欄に一度だけ入り、次の Enter で送信されることを確認します。
2. インベントリで検索欄が表示される状態に切り替え、同じ語を確定して検索結果が更新されることを確認します。
3. 変換中に Esc を押し、欄を開いたまま変換が取り消されることを確認します。変換中に別の欄へ移った場合、前の文字が新しい欄へ入らないことも確認します。
4. 日本語入力が有効なときだけ欄の右上に「日」が表示されることを確認します。欄を閉じた後は通常操作に戻り、メニュー・ポーズ画面でクリックできること、およびチャットを開き直すと離れる直前の入力モードに戻ることを確認します。

5. 日本語の変換中に Win+Shift+S で撮影し、ゲームに戻ります。同じ欄を開いたまま日本語入力が再開できることと、中断された変換が後から挿入されないことを確認します。

ログは `%APPDATA%\CringeLauncher\logs` と `%APPDATA%\SpaceEngineers` にあります。症状の切り分けには、`Plugin.SE1JapaneseIme` と `Japanese IME` を含む行、および問題が発生した欄とキー操作が役立ちます。

[PveTeam の公開ミラー](https://github.com/PveTeam/se-launcher) | [TestPlugin のビルド設定](https://raw.githubusercontent.com/PveTeam/se-launcher/master/TestPlugin/TestPlugin.csproj) | [TestPlugin の入口](https://raw.githubusercontent.com/PveTeam/se-launcher/master/TestPlugin/Plugin.cs)
