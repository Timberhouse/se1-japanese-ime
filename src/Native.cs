#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Text;

namespace JapaneseIme;

internal static class Native
{
    internal const int Start = 0x10D, End = 0x10E, Composition = 0x10F;
    internal const int SetContext = 0x281, Notify = 0x282, ImeChar = 0x286;
    internal const int Char = 0x102, SetFocus = 0x007, KillFocus = 0x008, LanguageChange = 0x051;
    internal const int ActivateApp = 0x01C;
    internal const int ResultString = 0x800;
    internal const long ShowImeUi = 0xC000000F;
    internal const int KeyDown = 0x100, KeyUp = 0x101, SysKeyDown = 0x104, SysKeyUp = 0x105;
    internal const int ImeKeyDown = 0x290;
    internal const int NullMessage = 0;

    internal readonly struct WindowMessage(int id, nint wParam, nint lParam, nint window)
    {
        public int Id { get; } = id;
        public nint WParam { get; } = wParam;
        public nint LParam { get; } = lParam;
        public nint Window { get; } = window;

        internal bool Matches(WindowMessage other) =>
            Id == other.Id && WParam == other.WParam && LParam == other.LParam && Window == other.Window;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CallWindowMessage
    {
        internal nint LParam;
        internal nint WParam;
        internal int Id;
        internal nint Window;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct QueuedWindowMessage
    {
        internal nint Window;
        internal int Id;
        internal nint WParam;
        internal nint LParam;
        internal uint Time;
        internal Point Cursor;
        internal uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point
    {
        internal int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionForm
    {
        internal int Style;
        internal Point Position;
        internal int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CandidateForm
    {
        internal int Index, Style;
        internal Point Position;
        internal int Left, Top, Right, Bottom;
    }

    internal delegate nint KeyboardProc(int code, nint message, nint data);

    internal static bool IsJapanese => ((long)GetKeyboardLayout(0) & 0x3FF) == 0x11;

    internal readonly struct InputMode(bool open, int? conversion, int sentence)
    {
        internal bool Open { get; } = open;
        internal int? Conversion { get; } = conversion;
        internal int Sentence { get; } = sentence;
    }

    internal static InputMode? ReadInputMode(nint window)
    {
        if (window == 0 || !IsJapanese)
            return null;
        nint context = ImmGetContext(window);
        if (context == 0)
            return null;
        try
        {
            bool open = ImmGetOpenStatus(context);
            bool hasConversion = ImmGetConversionStatus(context, out int conversion, out int sentence);
            return new InputMode(open, hasConversion ? conversion : null, sentence);
        }
        finally
        {
            ImmReleaseContext(window, context);
        }
    }

    internal static void RestoreInputMode(nint window, InputMode mode)
    {
        if (window == 0 || !IsJapanese)
            return;
        nint context = ImmGetContext(window);
        if (context == 0)
            return;
        try
        {
            ImmSetOpenStatus(context, mode.Open);
            if (mode.Open && mode.Conversion is int conversion)
                ImmSetConversionStatus(context, conversion, mode.Sentence);
        }
        finally
        {
            ImmReleaseContext(window, context);
        }
    }

    internal static bool EnsureContext(nint window)
    {
        nint context = ImmGetContext(window);
        if (context == 0)
        {
            if (!ImmAssociateContextEx(window, 0, 0x10))
                return false;
            context = ImmGetContext(window);
            if (context == 0)
                return false;
        }
        ImmReleaseContext(window, context);
        return true;
    }

    internal static bool HasContext(nint window)
    {
        nint context = ImmGetContext(window);
        if (context == 0)
            return false;
        ImmReleaseContext(window, context);
        return true;
    }

    internal static string? ReadResult(nint window)
    {
        nint context = ImmGetContext(window);
        if (context == 0)
            return null;
        try
        {
            int length = ImmGetCompositionStringW(context, ResultString, null, 0);
            if (length <= 0 || length > 65536 || (length & 1) != 0)
                return null;
            byte[] bytes = new byte[length];
            int read = ImmGetCompositionStringW(context, ResultString, bytes, bytes.Length);
            return read > 0 && read <= bytes.Length && (read & 1) == 0
                ? Encoding.Unicode.GetString(bytes, 0, read)
                : null;
        }
        finally
        {
            ImmReleaseContext(window, context);
        }
    }

    internal static void PositionUi(nint window, nint root, Point point)
    {
        if (window != root)
            MapWindowPoints(root, window, ref point, 1);

        nint context = ImmGetContext(window);
        if (context == 0)
            return;
        try
        {
            var composition = new CompositionForm { Style = 0x2, Position = point };
            var candidate = new CandidateForm { Style = 0x40, Position = point };
            ImmSetCompositionWindow(context, ref composition);
            ImmSetCandidateWindow(context, ref candidate);
        }
        finally
        {
            ImmReleaseContext(window, context);
        }
    }

    internal static void Cancel(nint window)
    {
        nint context = ImmGetContext(window);
        if (context == 0)
            return;
        try
        {
            ImmNotifyIME(context, 0x15, 0x4, 0);
        }
        finally
        {
            ImmReleaseContext(window, context);
        }
    }

    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("kernel32.dll")] internal static extern uint GetCurrentProcessId();
    [DllImport("kernel32.dll")] internal static extern long GetTickCount64();
    [DllImport("user32.dll")] internal static extern nint GetFocus();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] internal static extern bool PostMessageW(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint DefWindowProcW(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern int MapWindowPoints(nint from, nint to, ref Point point, uint count);
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint SetWindowsHookExW(int kind, KeyboardProc callback, nint module, uint thread);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] internal static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("imm32.dll")] private static extern nint ImmGetContext(nint window);
    [DllImport("imm32.dll")] private static extern bool ImmAssociateContextEx(nint window, nint context, int flags);
    [DllImport("imm32.dll")] private static extern bool ImmGetOpenStatus(nint context);
    [DllImport("imm32.dll")] private static extern bool ImmSetOpenStatus(nint context, bool open);
    [DllImport("imm32.dll")] private static extern bool ImmGetConversionStatus(nint context, out int conversion, out int sentence);
    [DllImport("imm32.dll")] private static extern bool ImmSetConversionStatus(nint context, int conversion, int sentence);
    [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(nint window, nint context);
    [DllImport("imm32.dll")] private static extern int ImmGetCompositionStringW(nint context, int index, [Out] byte[]? bytes, int length);
    [DllImport("imm32.dll")] private static extern bool ImmSetCompositionWindow(nint context, ref CompositionForm form);
    [DllImport("imm32.dll")] private static extern bool ImmSetCandidateWindow(nint context, ref CandidateForm form);
    [DllImport("imm32.dll")] private static extern bool ImmNotifyIME(nint context, int action, int index, int value);
}
