using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using HarmonyLib;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage;
using VRage.Input;
using VRage.Input.Keyboard;
using VRage.Plugins;
using VRage.Utils;
using VRageMath;

namespace JapaneseIme;

public sealed class Plugin : IPlugin
{
    private const string PatchId = "Plugin.SE1JapaneseIme";
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    private static Plugin? current;

    private readonly Harmony harmony = new(PatchId);
    private readonly object gate = new();
    private readonly Queue<string> commits = new();
    private readonly HashSet<MyKeys> down = new();
    private readonly HashSet<MyKeys> consumed = new();
    private readonly HashSet<MyKeys> consumedCharacters = new();
    private Native.KeyboardProc? keyboardCallback;
    private nint keyboardHook;
    private nint rootWindow;
    private Control? launcherForm;
    private WindowReceiver? receiver;
    private System.Windows.Forms.Timer? recoveryTimer;
    private nint detachedContext;
    private nint imeWindow;
    private Native.InputMode? lastTextboxMode;
    private Native.InputMode? observedTextboxMode;
    private bool scopedImeEnabled;
    private bool windowSuspended;
    private bool? lastContextAvailability;
    private bool launcherToggleOwned;
    private volatile bool showJapaneseMarker;
    private bool reportedStart;
    private bool reportedResult;
    private bool reportedMissingWindow;
    private volatile bool active;
    private MethodInfo? getLauncherForm;
    private MethodInfo? getLauncherHandle;
    private MethodInfo? stopStockComposition;
    private IMyImeActiveControl? markedBox;
    private MyGuiControlBase? target;
    private MyGuiScreenBase? targetScreen;
    private Native.Point caret;
    private nint compositionWindow;
    private nint cancelWindow;
    private nint lastOwnedWindow;

    public void Init(object gameInstance)
    {
        try
        {
            Type window = RequireType("CringeLauncher.Render.EarlyWindow");
            Type surrogate = RequireType("CringeLauncher.Render.VRageWindowSurrogate");
            Type processor = RequireType("VRage.Platform.Windows.IME.MyImeProcessor");
            stopStockComposition = AccessTools.DeclaredMethod(processor, "StopComposing", []);
            Type keyboardState = RequireType("VRage.Input.Keyboard.MyGuiLocalizedKeyboardState");
            Type messageRef = typeof(Message).MakeByRefType();
            getLauncherForm = AccessTools.DeclaredPropertyGetter(surrogate, "Window")
                ?? throw new MissingMethodException(surrogate.FullName, "get_Window");
            getLauncherHandle = AccessTools.DeclaredPropertyGetter(window, "Handle")
                ?? throw new MissingMethodException(window.FullName, "get_Handle");
            Patch(typeof(MyScreenManager), "HandleInput", [], nameof(ScreenInputPrefix), nameof(ScreenInputPostfix));
            Patch(processor, "WndProc", [messageRef], nameof(ProcessorPrefix));
            Patch(typeof(MyVRageInput), "IsNewKeyPressed", [typeof(MyKeys)], nameof(KeyPrefix));
            Patch(typeof(MyVRageInput), "IsKeyPress", [typeof(MyKeys)], nameof(KeyPrefix));
            MethodInfo snapshot = AccessTools.DeclaredMethod(keyboardState, "GetCurrentState", [])
                ?? throw new MissingMethodException(keyboardState.FullName, "GetCurrentState");
            harmony.Patch(snapshot, postfix: new HarmonyMethod(typeof(Plugin), nameof(FilterSnapshot)));
            Patch(typeof(MyGuiControlTextbox), "OnFocusChanged", [typeof(bool)],
                nameof(FocusPrefix), nameof(FocusPostfix));
            Patch(typeof(MyGuiControlMultilineEditableText), "OnFocusChanged", [typeof(bool)],
                nameof(FocusPrefix), nameof(FocusPostfix));
            foreach (Type control in new[] { typeof(MyGuiControlTextbox), typeof(MyGuiControlMultilineText) })
            {
                MethodInfo draw = AccessTools.DeclaredMethod(control, "Draw", [typeof(float), typeof(float)])
                    ?? throw new MissingMethodException(control.FullName, "Draw");
                harmony.Patch(draw, postfix: new HarmonyMethod(typeof(Plugin), nameof(DrawMarker)));
            }
            current = this;
            active = true;
            Log.Info("Japanese IME input hooks installed.");
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(PatchId);
            Log.Error(ex, "Japanese IME could not install its input hooks.");
            throw;
        }
    }

    private static Type RequireType(string name) =>
        AccessTools.TypeByName(name) ?? throw new TypeLoadException(name);

    private void Patch(Type type, string method, Type[] parameters, string prefix, string? postfix = null)
    {
        MethodInfo original = AccessTools.DeclaredMethod(type, method, parameters)
            ?? throw new MissingMethodException(type.FullName, method);
        harmony.Patch(original, new HarmonyMethod(typeof(Plugin), prefix),
            postfix is null ? null : new HarmonyMethod(typeof(Plugin), postfix));
    }

    public void Update() { }

    private static void ScreenInputPrefix(out MyGuiControlBase? __state)
    {
        __state = null;
        Plugin? plugin = current;
        if (plugin is null)
            return;
        bool clicked = MyInput.Static is { } input && (input.IsNewLeftMousePressed() || input.IsNewRightMousePressed());
        plugin.HandleInput(clicked);
        if (clicked)
            __state = plugin.target;
    }

    private static void ScreenInputPostfix(MyGuiControlBase? __state)
    {
        Plugin? plugin = current;
        if (plugin is null)
            return;
        if (__state is not null && ReferenceEquals(FocusedTarget(out MyGuiScreenBase? screen), __state) &&
            !__state.CheckMouseOver())
        {
            // Blank space and controls without autofocus can leave the editor selected.
            var processor = MyVRage.Platform?.ImeProcessor;
            if (processor?.IsComposing == true)
                plugin.stopStockComposition?.Invoke(processor, null);
            screen!.FocusedControl = null;
        }
        if (!ReferenceEquals(FocusedTarget(out MyGuiScreenBase? focusedScreen), plugin.target) ||
            (plugin.target is not null && !ReferenceEquals(focusedScreen, plugin.targetScreen)))
            plugin.RefreshFocus();
    }

    private void EnsureWindow()
    {
        if (launcherForm is not null)
            return;
        object? surrogate = MyVRage.Platform?.Windows?.Window;
        if (surrogate is null || getLauncherForm?.DeclaringType?.IsInstanceOfType(surrogate) != true ||
            getLauncherForm.Invoke(surrogate, null) is not Control form ||
            getLauncherHandle?.Invoke(form, null) is not nint window || window == 0)
        {
            if (!reportedMissingWindow)
                Log.Warn("Japanese IME waiting for SE Launcher render window ({0}).", surrogate?.GetType().FullName);
            reportedMissingWindow = true;
            return;
        }
        launcherForm = form;
        rootWindow = window;
        form.BeginInvoke((Action)(() =>
        {
            if (!active)
                return;
            AttachWindow(form);
        }));
    }

    private void AttachWindow(Control form)
    {
        receiver = new WindowReceiver(this);
        receiver.AssignHandle(form.Handle);
        RunWindowWork();
        recoveryTimer = new System.Windows.Forms.Timer { Interval = 350 };
        recoveryTimer.Tick += (_, _) => CheckWindowRecovery();
        recoveryTimer.Start();
        Log.Info("Japanese IME window receiver attached.");
    }

    private void RunOnWindowThread(Action action)
    {
        Control? form = launcherForm;
        if (form is { IsDisposed: false, IsHandleCreated: true })
        {
            try { form.BeginInvoke(action); }
            catch (InvalidOperationException) { /* The window closed before the callback could be queued. */ }
        }
    }

    private void HandleInput(bool clicked)
    {
        if (!active)
            return;

        EnsureWindow();
        RefreshFocus();
        if (clicked && target is { } previous && !previous.CheckMouseOver())
            return; // Resolve the new focus before draining a pending result.
        IMyImeActiveControl? box;
        MyGuiControlBase? focused;
        string[] pending;
        bool composing;
        lock (gate)
        {
            focused = target;
            box = target as IMyImeActiveControl;
            composing = compositionWindow != 0;
            pending = commits.ToArray();
            commits.Clear();
        }

        if (box is null)
            return;

        if (composing)
        {
            box.IsImeActive = true;
            markedBox = box;
        }
        else if (ReferenceEquals(markedBox, box))
        {
            box.IsImeActive = false;
            markedBox = null;
        }
        foreach (string text in pending)
        {
            if (Native.GetForegroundWindow() != rootWindow || !ReferenceEquals(FocusedTarget(out _), focused))
                break;

            long available = (long)box.GetMaxLength() - box.GetTextLength() + box.GetSelectionLength();
            int count = (int)Math.Min(text.Length, available);
            if (count <= 0)
                continue;
            if (count < text.Length && char.IsHighSurrogate(text[count - 1]))
                count--;
            if (count > 0)
                box.InsertCharMultiple(true, text[..count]);
        }
    }

    private static MyGuiControlBase? FocusedTarget(out MyGuiScreenBase? screen)
    {
        screen = MyScreenManager.GetScreenWithFocus();
        if (screen is not { IsOpened: true, FocusedControl: { Enabled: true, Visible: true } box } ||
            box is not IMyImeActiveControl)
            return null;
        return box;
    }

    private void RefreshFocus()
    {
        MyGuiControlBase? next = FocusedTarget(out MyGuiScreenBase? screen);
        if (next is null)
            screen = null;
        SetTarget(next, screen);
        if (next is not IMyImeActiveControl editor)
            return;

        int shift = next is MyGuiControlTextbox singleLine
            ? editor.GetTextLength() - singleLine.CarriagePositionIndex
            : 0;
        var position = MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(
            editor.GetCornerPosition() + editor.GetCarriagePosition(shift));
        lock (gate)
            caret = new Native.Point { X = (int)position.X, Y = (int)position.Y };
    }

    private void SetTarget(MyGuiControlBase? next, MyGuiScreenBase? screen)
    {
        MyGuiControlBase? previous;
        lock (gate)
        {
            if (ReferenceEquals(target, next) && ReferenceEquals(targetScreen, screen))
                return;
            previous = target;
            target = next;
            targetScreen = screen;
            InvalidateComposition();
            showJapaneseMarker = false;
        }
        if (previous is IMyImeActiveControl previousEditor && ReferenceEquals(markedBox, previousEditor))
        {
            previousEditor.IsImeActive = false;
            markedBox = null;
        }
        RunOnWindowThread(RunWindowWork);
    }

    // Caller holds gate. All queued text belongs to the focus that received it.
    private bool InvalidateComposition()
    {
        commits.Clear();
        if (compositionWindow == 0)
            return false;
        cancelWindow = compositionWindow;
        compositionWindow = 0;
        return true;
    }

    private static void FocusPrefix(MyGuiControlBase __instance, bool __0)
    {
        Plugin? plugin = current;
        if (!__0 && plugin is not null && ReferenceEquals(plugin.target, __instance))
            plugin.SetTarget(null, null);
    }

    private static void FocusPostfix(bool __0)
    {
        if (__0)
            current?.RefreshFocus();
    }

    private static void DrawMarker(MyGuiControlBase __instance, float __0)
    {
        Plugin? plugin = current;
        if (plugin is null || !plugin.showJapaneseMarker || !ReferenceEquals(plugin.target, __instance) ||
            !__instance.HasFocus || __0 <= 0)
            return;

        Vector2 position = __instance.GetPositionAbsoluteTopRight() + new Vector2(-0.003f, 0.0015f);
        VRageMath.Color color = new(0.65f, 0.89f, 1f, Math.Clamp(__0, 0f, 1f));
        string font = __instance is MyGuiControlTextbox singleLine ? singleLine.TextFont
            : ((MyGuiControlMultilineText)__instance).Font;
        MyGuiManager.DrawString(font, "日", position, 0.52f, color,
            MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP);
    }

    private sealed class WindowReceiver(Plugin plugin) : NativeWindow
    {
        protected override void WndProc(ref Message message)
        {
            if (plugin.active)
            {
                if ((message.Msg == Native.ActivateApp && message.WParam == 0) ||
                    (message.Msg == Native.KillFocus && Native.GetAncestor(message.WParam, 2) != plugin.rootWindow))
                    plugin.SuspendWindow();
                else if (plugin.windowSuspended && message.Msg is Native.KeyDown or Native.SysKeyDown or Native.Start &&
                    Native.GetForegroundWindow() == plugin.rootWindow)
                    plugin.CheckWindowRecovery();
                plugin.ObserveWindowKey(message);
            }
            if (plugin.active && (plugin.IsLauncherToggle(message) ||
                (MyVRage.Platform?.ImeProcessor is null &&
                 plugin.Receive(ref message, stockControl: false) == MessageAction.Swallow)))
            {
                message.Result = 0;
            }
            else
                base.WndProc(ref message);
            if (message.Msg is Native.Notify or Native.LanguageChange or Native.Start or Native.End
                or Native.SetContext or Native.KeyUp or Native.SysKeyUp)
                plugin.RefreshMarker(plugin.imeWindow != 0 ? plugin.imeWindow : plugin.rootWindow);
            if (message.Msg is Native.SetFocus or Native.LanguageChange ||
                (message.Msg == Native.ActivateApp && message.WParam != 0))
                plugin.RunOnWindowThread(() => plugin.CheckWindowRecovery(reapplyScope: true));
        }
    }

    private bool IsLauncherToggle(Message message)
    {
        // SE Launcher intercepts VK_OEM_3 for its overlay before the Form.
        // TranslateMessage/IME processing has already run on this queued key.
        if (message.Msg is not (Native.KeyDown or Native.KeyUp or Native.SysKeyDown or Native.SysKeyUp) ||
            message.WParam != (int)MyKeys.OemTilde)
            return false;
        lock (gate)
        {
            if (message.Msg is Native.KeyUp or Native.SysKeyUp)
            {
                bool owned = launcherToggleOwned;
                launcherToggleOwned = false;
                return owned;
            }

            // Only intercept a release if this receiver intercepted its down event.
            if ((message.LParam.ToInt64() & (1L << 30)) == 0)
                launcherToggleOwned = target is not null && Native.IsJapanese;
            return launcherToggleOwned;
        }
    }

    private void ObserveWindowKey(Message message)
    {
        if (message.Msg is not (Native.KeyDown or Native.SysKeyDown or Native.ImeKeyDown))
            return;
        var key = (MyKeys)(int)message.WParam;
        if ((int)key == 0xE5) // VK_PROCESSKEY
            key = ((message.LParam.ToInt64() >> 16) & 0xFF) switch
            {
                0x1C => MyKeys.Enter,
                0x01 => MyKeys.Escape,
                0x39 => MyKeys.Space,
                _ => MyKeys.None
            };
        if (key is not (MyKeys.Enter or MyKeys.Escape or MyKeys.Space))
            return;
        lock (gate)
        {
            if (target is not null && compositionWindow != 0)
            {
                consumed.Add(key);
                consumedCharacters.Add(key);
            }
        }
    }

    // The game's IME processor returns true when its existing WinForms EDIT should
    // receive the message, and false when it has already been handled.
    private static bool ProcessorPrefix(ref Message __0, ref bool __result)
    {
        Plugin? plugin = current;
        MessageAction action = plugin?.Receive(ref __0, stockControl: true) ?? MessageAction.Game;
        if (__0.Msg is Native.Notify or Native.LanguageChange or Native.Start or Native.End or Native.SetContext)
            plugin?.RefreshMarker(__0.HWnd);
        if (action == MessageAction.Game)
            return true;
        __result = action == MessageAction.Native;
        return false;
    }

    private enum MessageAction { Game, Native, Swallow }

    private MessageAction Receive(ref Message message, bool stockControl)
    {
        int id = message.Msg;
        if (id is Native.LanguageChange or Native.KillFocus)
        {
            bool postCancel;
            lock (gate)
            {
                postCancel = InvalidateComposition();
                down.Clear();
                if (id == Native.LanguageChange)
                    lastOwnedWindow = 0;
            }
            if (postCancel)
                RunOnWindowThread(RunWindowWork);
            return MessageAction.Game;
        }

        if (id is not (Native.Start or Native.End or Native.Composition or
            Native.SetContext or Native.Notify or Native.ImeChar or Native.Char) || !Native.IsJapanese)
            return MessageAction.Game;

        nint window = message.HWnd;
        Native.Point point;
        lock (gate)
        {
            if (!active)
                return MessageAction.Game;

            if (stockControl)
                imeWindow = window;

            // Enable the system composition/candidate UI even if Win32 set the
            // IME context before a game text box received focus.
            if (id == Native.SetContext)
                return !stockControl || target is not null ? MessageAction.Native : MessageAction.Game;

            if (id == Native.ImeChar)
                return lastOwnedWindow == window ? MessageAction.Swallow : MessageAction.Game;

            if (id == Native.Char)
            {
                char value = (char)(int)message.WParam;
                bool consumedCharacter = (value is '\r' or '\u001b' or '\b' or '\t' or ' ') &&
                    consumedCharacters.Contains((MyKeys)value);
                return compositionWindow == window || consumedCharacter
                    ? MessageAction.Swallow : MessageAction.Game;
            }

            if (id == Native.End && (compositionWindow == window || cancelWindow == window))
            {
                compositionWindow = 0;
                cancelWindow = 0;
                return MessageAction.Native;
            }

            if (id == Native.Start)
            {
                if (cancelWindow != 0)
                    return MessageAction.Swallow;
                if (target is null || rootWindow != Native.GetForegroundWindow())
                {
                    lastOwnedWindow = 0;
                    return MessageAction.Game;
                }
                compositionWindow = window;
                lastOwnedWindow = window;
                showJapaneseMarker = true;
                if (!reportedStart)
                    Log.Info("Japanese IME received its first composition start.");
                reportedStart = true;
            }

            if (compositionWindow != window)
                return id == Native.Composition && lastOwnedWindow == window
                    ? MessageAction.Swallow : MessageAction.Game;
            point = caret;
        }

        if (id == Native.Start || (id == Native.Notify && (int)message.WParam is 3 or 5))
            Native.PositionUi(window, rootWindow, point);

        if (id != Native.Composition || (message.LParam.ToInt64() & Native.ResultString) == 0)
            return MessageAction.Native;

        string? text = Native.ReadResult(window);
        lock (gate)
        {
            if (compositionWindow == window && !string.IsNullOrEmpty(text))
            {
                commits.Enqueue(text);
                if (!reportedResult)
                    Log.Info("Japanese IME received its first composition result.");
                reportedResult = true;
            }
        }
        // Forward any simultaneous preedit flags, but prevent the default EDIT
        // or Win32 IME window from turning the result into another WM_CHAR.
        message.LParam = (nint)(message.LParam.ToInt64() & ~Native.ResultString);
        return message.LParam == 0 ? MessageAction.Swallow : MessageAction.Native;
    }

    private void RunWindowWork()
    {
        if (windowSuspended && active)
            return;
        nint pendingCancel;
        bool leavingTextbox;
        lock (gate)
        {
            pendingCancel = cancelWindow;
            leavingTextbox = active && target is null && scopedImeEnabled;
        }
        if (leavingTextbox && MyVRage.Platform?.ImeProcessor is null &&
            Native.ReadInputMode(rootWindow) is { } mode)
            lastTextboxMode = mode;

        if (pendingCancel != 0)
        {
            Native.Cancel(pendingCancel);
            lock (gate)
            {
                if (cancelWindow == pendingCancel)
                    cancelWindow = 0;
            }
        }

        ApplyImeScope();

        lock (gate)
        {
            if (!active || keyboardHook != 0 || keyboardCallback != null)
                return;
            keyboardCallback = Keyboard;
            keyboardHook = Native.SetWindowsHookExW(13, keyboardCallback, Native.GetModuleHandle(null), 0);
            if (keyboardHook == 0)
                Log.Warn("Japanese IME keyboard observation failed (Win32 {0}).", Marshal.GetLastWin32Error());
            else
                Log.Info("Japanese IME attached to the SE Launcher window.");
        }
    }

    private void ApplyImeScope()
    {
        bool focused;
        lock (gate)
            focused = active && target is not null;

        bool stock = MyVRage.Platform?.ImeProcessor is not null;
        if (stock)
        {
            if (detachedContext != 0)
            {
                Native.RestoreContext(rootWindow, detachedContext);
                detachedContext = 0;
            }
            RefreshMarker(imeWindow);
            return;
        }

        if (!focused)
        {
            nint context = Native.DetachContext(rootWindow);
            if (context != 0)
                detachedContext = context;
            scopedImeEnabled = false;
            showJapaneseMarker = false;
            return;
        }

        if (!scopedImeEnabled)
        {
            Native.RestoreContext(rootWindow, detachedContext);
            detachedContext = 0;
            scopedImeEnabled = Native.EnsureContext(rootWindow);
            if (scopedImeEnabled && lastTextboxMode is { } mode)
                Native.RestoreInputMode(rootWindow, mode);
            if (lastContextAvailability != scopedImeEnabled)
                Log.Info("Japanese IME focused a supported textbox. IMM context available: {0}.", scopedImeEnabled);
            lastContextAvailability = scopedImeEnabled;
        }
        RefreshMarker(rootWindow);
    }

    private void RefreshMarker(nint window)
    {
        if (!active || windowSuspended || Volatile.Read(ref target) is null)
        {
            showJapaneseMarker = false;
            return;
        }
        Native.InputMode? mode = Native.ReadInputMode(window);
        if (mode is not null && rootWindow == Native.GetForegroundWindow())
            observedTextboxMode = mode;
        bool japanese = mode is { Open: true } value &&
            (value.Conversion is null || (value.Conversion.Value & 0x9) != 0);
        lock (gate)
            showJapaneseMarker = active && target is not null && (japanese || compositionWindow != 0);
    }

    // Both this and recovery run on the window thread. A game edit control can
    // keep its GUI focus even while a Windows overlay owns the foreground.
    private void SuspendWindow()
    {
        if (windowSuspended)
            return;
        windowSuspended = true;
        lock (gate)
        {
            if (target is not null && observedTextboxMode is { } mode)
                lastTextboxMode = mode;
            InvalidateComposition();
            down.Clear();
            consumed.Clear();
            consumedCharacters.Clear();
            launcherToggleOwned = false;
            showJapaneseMarker = false;
        }
        scopedImeEnabled = false;
    }

    private void CheckWindowRecovery(bool reapplyScope = false)
    {
        if (!active || rootWindow == 0)
            return;
        if (Native.GetForegroundWindow() != rootWindow)
        {
            SuspendWindow();
            return;
        }
        bool returning = windowSuspended;
        windowSuspended = false;
        bool stock = MyVRage.Platform?.ImeProcessor is not null;
        if (Volatile.Read(ref target) is null || stock)
        {
            if (returning || reapplyScope)
                RunWindowWork();
            return;
        }

        if (scopedImeEnabled && !Native.HasContext(rootWindow))
        {
            if (observedTextboxMode is { } mode)
                lastTextboxMode = mode;
            lock (gate)
                InvalidateComposition();
            scopedImeEnabled = false;
        }

        if (returning || !scopedImeEnabled)
        {
            RunWindowWork();
            if (returning)
                Log.Info("Japanese IME resumed after window activation. IMM context available: {0}.", scopedImeEnabled);
        }
        else
            RefreshMarker(rootWindow);
    }

    private static bool IsImeModeKey(MyKeys key, int scanCode) =>
        scanCode == 0x29 || (int)key is 0x15 or 0x19 or 0x1C or 0x1D or 0xC0 or >= 0xF0 and <= 0xF5;

    private nint Keyboard(int code, nint message, nint data)
    {
        if (code >= 0 && message is Native.KeyUp or Native.SysKeyUp or Native.KeyDown or Native.SysKeyDown)
        {
            var key = (MyKeys)Marshal.ReadInt32(data);
            int scanCode = Marshal.ReadInt32(data, sizeof(int));
            RecordKey(key, scanCode, message is Native.KeyUp or Native.SysKeyUp,
                Native.IsJapanese, Volatile.Read(ref target) is not null && rootWindow == Native.GetForegroundWindow());
        }
        return Native.CallNextHookEx(0, code, message, data);
    }

    private void RecordKey(MyKeys key, int scanCode, bool released, bool japanese, bool focused)
    {
        lock (gate)
        {
            if (released)
            {
                down.Remove(key);
                return;
            }
            if (down.Add(key))
            {
                // A new physical press supersedes the previous ownership.
                consumed.Remove(key);
                consumedCharacters.Remove(key);
            }
            if (!active || !focused)
                return;
            if (compositionWindow != 0)
            {
                consumed.Add(key);
                consumedCharacters.Add(key);
            }
            else if (japanese && (key == MyKeys.Space || IsImeModeKey(key, scanCode)))
                consumed.Add(key);
        }
    }

    private static bool KeyPrefix(MyKeys __0, ref bool __result)
    {
        Plugin? plugin = current;
        if (plugin is null)
            return true;
        lock (plugin.gate)
        {
            if (!plugin.consumed.Contains(__0))
                return true;
        }
        __result = false;
        return false;
    }

    private static void FilterSnapshot(ref MyKeyboardState __result)
    {
        Plugin? plugin = current;
        if (plugin is null)
            return;
        lock (plugin.gate)
        {
            foreach (MyKeys key in plugin.consumed)
                __result.SetKey(key, false);
        }
    }

    public void Dispose()
    {
        nint hook;
        lock (gate)
        {
            active = false;
            hook = keyboardHook;
            keyboardHook = 0;
        }
        if (hook != 0)
            Native.UnhookWindowsHookEx(hook);
        SetTarget(null, null);
        RunOnWindowThread(() =>
        {
            recoveryTimer?.Dispose();
            recoveryTimer = null;
            RunWindowWork();
            Native.RestoreContext(rootWindow, detachedContext);
            detachedContext = 0;
            receiver?.ReleaseHandle();
            receiver = null;
        });
        if (ReferenceEquals(current, this))
            current = null;
        harmony.UnpatchAll(PatchId);
        GC.KeepAlive(keyboardCallback);
    }
}
