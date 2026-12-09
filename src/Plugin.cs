#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading;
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
    private nint rootWindow;
    private WindowObserver? observer;
    private AccessTools.FieldRef<MyVRageInput, List<char>>? gameTextInput;
    private long nextWindowCheck;
    private long nextAttachAttempt;
    private int windowWorkPending;
    private bool discardedGameText;
    private readonly Queue<char> fallbackEcho = new();
    private readonly StringBuilder pendingFallback = new();
    private bool resultReceivedForKey;
    private Native.WindowMessage? queuedInputMessage;
    private Native.InputMode? lastTextboxMode;
    private Native.InputMode? observedTextboxMode;
    private bool scopedImeEnabled;
    private bool windowSuspended;
    private bool? lastContextAvailability;
    private volatile bool showJapaneseMarker;
    private bool reportedStart;
    private bool reportedResult;
    private volatile bool active;
    private MethodInfo? stopStockComposition;
    private IMyImeActiveControl? markedBox;
    private MyGuiControlBase? target;
    private MyGuiScreenBase? targetScreen;
    private Native.Point caret;
    private Native.Point? positionedCaret;
    private nint positionedWindow;
    private nint nativeImeUiWindow;
    private bool reportedGameImeUi;
    private bool rejectLateResult;
    private nint compositionWindow;
    private nint cancelWindow;

    public void Init(object gameInstance)
    {
        try
        {
            Type processor = RequireType("VRage.Platform.Windows.IME.MyImeProcessor");
            stopStockComposition = AccessTools.DeclaredMethod(processor, "StopComposing", []);
            Type gameWindow = processor.Assembly.GetType("VRage.Platform.Windows.Forms.MyGameWindow", throwOnError: true)!;
            MethodInfo windowProcedure = AccessTools.DeclaredMethod(gameWindow, "WndProc", [typeof(Message).MakeByRefType()])
                ?? throw new MissingMethodException(gameWindow.FullName, "WndProc");
            harmony.Patch(windowProcedure, postfix: new HarmonyMethod(typeof(Plugin), nameof(RestoreGameImeUi)));
            Type keyboardState = RequireType("VRage.Input.Keyboard.MyGuiLocalizedKeyboardState");
            gameTextInput = AccessTools.FieldRefAccess<MyVRageInput, List<char>>("m_currentTextInput");

            Patch(typeof(MyScreenManager), "HandleInput", [], nameof(ScreenInputPrefix), nameof(ScreenInputPostfix));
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

    public void Update()
    {
        long now = Native.GetTickCount64();
        if (!active || observer is null || now < nextWindowCheck)
            return;
        nextWindowCheck = now + 350;
        QueueWindowWork();
    }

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
        if (observer is not null || MyVRage.Platform?.ImeProcessor is not null ||
            MyVRage.Platform?.Windows?.Window?.IsActive != true ||
            Native.GetTickCount64() < nextAttachAttempt)
            return;

        nint window = Native.GetForegroundWindow();
        if (window == 0 ||
            Native.GetWindowThreadProcessId(window, out uint process) == 0 ||
            process != Native.GetCurrentProcessId())
            return;

        rootWindow = window;
        nextAttachAttempt = Native.GetTickCount64() + 1000;
        try
        {
            observer = new WindowObserver(window, ObserveWindow, ObserveQueue);
            QueueWindowWork();
            Log.Info("Japanese IME is observing the game window thread.");
        }
        catch (Exception error)
        {
            rootWindow = 0;
            Log.Warn(error, "Japanese IME could not observe the game window thread.");
        }
    }

    private void QueueWindowWork()
    {
        if (rootWindow == 0 || Interlocked.Exchange(ref windowWorkPending, 1) != 0)
            return;
        if (!Native.PostMessageW(rootWindow, Native.NullMessage, 0, 0))
            Interlocked.Exchange(ref windowWorkPending, 0);
    }

    private void HandleInput(bool clicked)
    {
        if (!active)
            return;

        EnsureWindow();
        RefreshFocus();
        if (observer is null || MyInput.Static is not MyVRageInput input || gameTextInput is null)
            return;

        MyGuiControlBase? focused = target;
        if (focused is null)
        {
            lock (gate)
            {
                if (discardedGameText)
                {
                    gameTextInput(input).Clear();
                    discardedGameText = false;
                }
            }
            return;
        }

        // Rebuild only the game-side text buffer. Every original window message
        // remains available to its normal recipient.
        bool clickedOutside = clicked && !focused.CheckMouseOver();
        List<char> buffer = gameTextInput(input);
        buffer.Clear();
        bool composing;
        lock (gate)
        {
            discardedGameText = true;
            composing = compositionWindow != 0;
            if (windowSuspended || Native.GetForegroundWindow() != rootWindow || clickedOutside)
            {
                commits.Clear();
                return;
            }
            while (commits.Count != 0)
            {
                foreach (char character in commits.Dequeue())
                    buffer.Add(character);
            }
        }
        if (focused is IMyImeActiveControl editor)
        {
            if (composing)
            {
                editor.IsImeActive = true;
                markedBox = editor;
            }
            else if (ReferenceEquals(markedBox, editor))
            {
                editor.IsImeActive = false;
                markedBox = null;
            }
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
        if (next is not IMyImeActiveControl editor)
        {
            SetTarget(null, null);
            return;
        }

        int shift = next is MyGuiControlTextbox singleLine
            ? editor.GetTextLength() - singleLine.CarriagePositionIndex
            : 0;
        var position = MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(
            editor.GetCornerPosition() + editor.GetCarriagePosition(shift));
        lock (gate)
            caret = new Native.Point { X = (int)position.X, Y = (int)position.Y };
        SetTarget(next, screen);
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
        QueueWindowWork();
    }

    // Caller holds gate. All queued text belongs to the focus that received it.
    private bool InvalidateComposition()
    {
        commits.Clear();
        pendingFallback.Clear();
        if (compositionWindow == 0)
            return false;
        rejectLateResult = true;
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
        VRageMath.Color color = new(0.65f, 0.89f, 1f, Math.Min(__0, 1f));
        string font = __instance is MyGuiControlTextbox singleLine ? singleLine.TextFont
            : ((MyGuiControlMultilineText)__instance).Font;
        MyGuiManager.DrawString(font, "日", position, 0.52f, color,
            MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP);
    }

    private static void RestoreGameImeUi(ref Message __0)
    {
        Plugin? plugin = current;
        int id = __0.Msg;
        if (id is not (Native.SetContext or Native.Start or Native.Composition or Native.End or Native.Notify) ||
            plugin is null || !plugin.active || MyVRage.Platform?.ImeProcessor is not null)
            return;

        nint window = __0.HWnd;
        if (plugin.rootWindow != window || !Native.IsJapanese)
            return;

        // Stock MyGameWindow queues these messages internally but skips the
        // base window procedure, which is what displays Windows' IME UI.
        if (id == Native.SetContext)
        {
            plugin.nativeImeUiWindow = __0.WParam == IntPtr.Zero ? 0 : window;
            __0.Result = Native.DefWindowProcW(window, id, __0.WParam, __0.LParam);
            return;
        }

        if (id != Native.End && (Volatile.Read(ref plugin.target) is null || plugin.windowSuspended ||
            Native.GetForegroundWindow() != window))
            return;

        if (id is Native.Start or Native.Composition)
        {
            if (plugin.nativeImeUiWindow != window)
            {
                plugin.nativeImeUiWindow = window;
                Native.DefWindowProcW(window, Native.SetContext, 1, new IntPtr(Native.ShowImeUi));
            }
            if (id == Native.Start)
            {
                Native.Point point;
                lock (plugin.gate)
                    point = plugin.caret;
                Native.PositionUi(window, window, point);
            }
            if (!plugin.reportedGameImeUi)
            {
                plugin.reportedGameImeUi = true;
                Log.Info("Japanese IME enabled Windows composition display for the stock game window.");
            }
        }

        // The observer already queues committed text. Forward only the UI
        // portion so Windows does not turn the result into a second input.
        long flags = (long)__0.LParam;
        if (id == Native.Composition && (flags & Native.ResultString) != 0)
        {
            flags &= ~Native.ResultString;
            if (flags == 0)
                return;
        }
        __0.Result = Native.DefWindowProcW(window, id, __0.WParam, (nint)flags);
    }

    private void ObserveQueue(Native.WindowMessage message)
    {
        if (!active)
            return;
        queuedInputMessage = null;
        if (message.Id is Native.Char or Native.ImeChar or Native.Start or Native.End or Native.Composition or Native.Notify)
        {
            // IME input can be queued or sent directly to the window procedure.
            ObserveWindow(message);
            queuedInputMessage = message;
            return;
        }
        if (message.Id == Native.NullMessage && Interlocked.Exchange(ref windowWorkPending, 0) != 0)
        {
            CheckWindowRecovery(reapplyScope: true);
            return;
        }

        if (message.Id is not (Native.KeyDown or Native.KeyUp or Native.SysKeyDown or Native.SysKeyUp or Native.ImeKeyDown))
            return;
        int scanCode = (int)((long)message.LParam >> 16) & 0xFF;
        var key = (MyKeys)(int)message.WParam;
        if ((int)key == 0xE5) // VK_PROCESSKEY
            key = scanCode switch
            {
                0x1C => MyKeys.Enter,
                0x01 => MyKeys.Escape,
                0x39 => MyKeys.Space,
                0x29 => MyKeys.OemTilde,
                _ => MyKeys.None
            };
        if (key == MyKeys.None)
            return;
        bool released = message.Id is Native.KeyUp or Native.SysKeyUp;
        bool focused = Volatile.Read(ref target) is not null && Native.GetForegroundWindow() == rootWindow;
        if (!released && focused && windowSuspended)
            CheckWindowRecovery();
        if (!released && message.Id != Native.ImeKeyDown &&
            ((long)message.LParam & (1L << 30)) == 0)
        {
            lock (gate)
            {
                BeginPhysicalPress();
                down.Remove(key);
                if (focused && compositionWindow == 0 && cancelWindow == 0)
                    rejectLateResult = false;
            }
        }
        RecordKey(key, scanCode, released, Native.IsJapanese, focused);
    }

    private void ObserveWindow(Native.WindowMessage message)
    {
        if (!active)
            return;
        int id = message.Id;
        if (queuedInputMessage is { } queued && queued.Matches(message))
        {
            queuedInputMessage = null;
            return;
        }
        if ((id == Native.ActivateApp && message.WParam == 0) ||
            (id == Native.KillFocus && Native.GetAncestor(message.WParam, 2) != rootWindow))
        {
            SuspendWindow();
            return;
        }

        if (id == Native.LanguageChange)
        {
            lock (gate)
            {
                InvalidateComposition();
                down.Clear();
            }
            QueueWindowWork();
            return;
        }
        if ((id == Native.ActivateApp && message.WParam != 0) || id is Native.SetFocus or Native.Notify)
        {
            if (id == Native.Notify && (int)message.WParam is 3 or 5)
                positionedCaret = null;
            QueueWindowWork();
            return;
        }
        if (id is not (Native.Start or Native.End or Native.Composition or Native.Char or Native.ImeChar))
            return;

        lock (gate)
        {
            if (target is null || windowSuspended || Native.GetForegroundWindow() != rootWindow)
                return;
            if (id == Native.Char)
            {
                QueueCharacter((char)(int)message.WParam);
                return;
            }

            if (!Native.IsJapanese)
                return;
            if (id == Native.ImeChar)
            {
                if (cancelWindow == 0 && !rejectLateResult)
                    QueueImeCharacter((char)(int)message.WParam);
                return;
            }
            if (id == Native.End)
            {
                FinishComposition();
                compositionWindow = 0;
                cancelWindow = 0;
                return;
            }

            if (cancelWindow != 0 || (rejectLateResult && id != Native.Start))
                return;

            if (id == Native.Start || (id == Native.Composition && compositionWindow == 0))
            {
                rejectLateResult = false;
                compositionWindow = message.Window;
                positionedCaret = null;
                showJapaneseMarker = true;
                if (!reportedStart)
                    Log.Info("Japanese IME received its first composition start.");
                reportedStart = true;
                QueueWindowWork();
            }

            if (id != Native.Composition ||
                ((long)message.LParam & Native.ResultString) == 0)
                return;

            string? text = Native.ReadResult(message.Window);
            if (text is { Length: > 0 })
            {
                QueueResult(text);
                if (!reportedResult)
                    Log.Info("Japanese IME received its first composition result.");
                reportedResult = true;
            }
        }
    }

    // The caller holds gate, so plain characters and results retain their order.
    private void QueueResult(string text)
    {
        pendingFallback.Clear();
        fallbackEcho.Clear();
        commits.Enqueue(text);
        resultReceivedForKey = true;
    }

    private void QueueImeCharacter(char value)
    {
        if (resultReceivedForKey || char.IsControl(value))
            return;

        // Use the character path only when the IME supplies no result string.
        // Buffer it until END so a later result can supersede it.
        fallbackEcho.Enqueue(value);
        if (compositionWindow != 0)
            pendingFallback.Append(value);
        else
            commits.Enqueue(value.ToString());
    }

    private void FinishComposition()
    {
        if (pendingFallback.Length != 0)
            commits.Enqueue(pendingFallback.ToString());
        pendingFallback.Clear();
    }

    private void BeginPhysicalPress()
    {
        resultReceivedForKey = false;
        fallbackEcho.Clear();
    }

    private void QueueCharacter(char value)
    {
        // The default handler may generate interleaved WM_IME_CHAR and
        // WM_CHAR, or echo only a suffix. Once a result was accepted, neither
        // message is authoritative for printable text from this key.
        if (resultReceivedForKey && !char.IsControl(value))
            return;
        if (fallbackEcho.Count != 0 && value == fallbackEcho.Peek())
        {
            fallbackEcho.Dequeue();
            return;
        }
        bool consumedCharacter = (value is '\r' or '\u001b' or '\b' or '\t' or ' ') &&
            consumedCharacters.Contains((MyKeys)value);
        if (compositionWindow == 0 && !consumedCharacter)
            commits.Enqueue(value.ToString());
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
    }

    private void ApplyImeScope()
    {
        if (!active || Volatile.Read(ref target) is null)
        {
            if (Native.ReadInputMode(rootWindow) is { Open: true })
                Native.RestoreInputMode(rootWindow, new Native.InputMode(false, null, 0));
            scopedImeEnabled = false;
            showJapaneseMarker = false;
            return;
        }

        if (!scopedImeEnabled)
        {
            scopedImeEnabled = Native.EnsureContext(rootWindow);
            if (scopedImeEnabled && lastTextboxMode is { } mode)
                Native.RestoreInputMode(rootWindow, mode);
            if (lastContextAvailability != scopedImeEnabled)
                Log.Info("Japanese IME focused a supported textbox. IMM context available: {0}.", scopedImeEnabled);
            lastContextAvailability = scopedImeEnabled;
        }

        Native.Point point;
        nint editorWindow;
        lock (gate)
        {
            point = caret;
            editorWindow = compositionWindow;
        }
        if (editorWindow == 0)
        {
            nint focused = Native.GetFocus();
            editorWindow = focused != 0 && Native.GetAncestor(focused, 2) == rootWindow ? focused : rootWindow;
        }
        if (positionedWindow != editorWindow || positionedCaret is not { } previous || previous.X != point.X || previous.Y != point.Y)
        {
            positionedCaret = point;
            positionedWindow = editorWindow;
            Native.PositionUi(editorWindow, rootWindow, point);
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
            fallbackEcho.Clear();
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
        else if (reapplyScope)
            RunWindowWork();
        else
            RefreshMarker(rootWindow);
    }

    private static bool IsImeModeKey(MyKeys key, int scanCode) =>
        scanCode == 0x29 || (int)key is 0x15 or 0x19 or 0x1C or 0x1D or 0xC0 or >= 0xF0 and <= 0xF5;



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
        active = false;
        SetTarget(null, null);
        observer?.Dispose();
        observer = null;
        if (ReferenceEquals(current, this))
            current = null;
        harmony.UnpatchAll(PatchId);
    }
}
