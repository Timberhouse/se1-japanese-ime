#nullable enable

using System;
using System.Runtime.InteropServices;

namespace JapaneseIme;

// Both hooks are thread-local, observe messages without editing them, and
// always continue the Windows hook chain.
internal sealed class WindowObserver : IDisposable
{
    private readonly nint window;
    private readonly Action<Native.WindowMessage> dispatched;
    private readonly Action<Native.WindowMessage> dequeued;
    private readonly Native.KeyboardProc dispatchCallback;
    private readonly Native.KeyboardProc queueCallback;
    private nint dispatchHook;
    private nint queueHook;

    internal WindowObserver(nint window, Action<Native.WindowMessage> dispatched, Action<Native.WindowMessage> dequeued)
    {
        this.window = window;
        this.dispatched = dispatched;
        this.dequeued = dequeued;
        dispatchCallback = ObserveDispatch;
        queueCallback = ObserveQueue;
        uint thread = Native.GetWindowThreadProcessId(window, out uint process);
        if (thread == 0 || process != Native.GetCurrentProcessId())
            throw new InvalidOperationException("The game window must belong to the current process.");

        dispatchHook = Native.SetWindowsHookExW(4, dispatchCallback, 0, thread); // WH_CALLWNDPROC
        queueHook = Native.SetWindowsHookExW(3, queueCallback, 0, thread); // WH_GETMESSAGE
        if (dispatchHook == 0 || queueHook == 0)
        {
            int error = Marshal.GetLastWin32Error();
            Dispose();
            throw new System.ComponentModel.Win32Exception(error);
        }
    }

    private nint ObserveDispatch(int code, nint parameter, nint data)
    {
        if (code >= 0)
        {
            var message = Marshal.PtrToStructure<Native.CallWindowMessage>(data);
            if (Owns(message.Window, message.Id))
                Observe(dispatched, new(message.Id, message.WParam, message.LParam, message.Window));
        }
        return Native.CallNextHookEx(0, code, parameter, data);
    }

    private nint ObserveQueue(int code, nint parameter, nint data)
    {
        if (code >= 0 && parameter == 1) // PM_REMOVE
        {
            var message = Marshal.PtrToStructure<Native.QueuedWindowMessage>(data);
            if (Owns(message.Window, message.Id))
                Observe(dequeued, new(message.Id, message.WParam, message.LParam, message.Window));
        }
        return Native.CallNextHookEx(0, code, parameter, data);
    }

    private bool Owns(nint handle, int id) => handle == window ||
        (handle != 0 && id is (Native.Char or Native.ImeChar or Native.Start or Native.End or
            Native.Composition or Native.Notify or Native.KeyDown or Native.KeyUp or
            Native.SysKeyDown or Native.SysKeyUp or Native.ImeKeyDown) &&
            Native.GetAncestor(handle, 2) == window);

    private static void Observe(Action<Native.WindowMessage> handler, Native.WindowMessage message)
    {
        try { handler(message); }
        catch (Exception error)
        {
            NLog.LogManager.GetCurrentClassLogger().Error(error, "Japanese IME observation failed.");
        }
    }

    public void Dispose()
    {
        if (dispatchHook != 0)
            Native.UnhookWindowsHookEx(dispatchHook);
        if (queueHook != 0)
            Native.UnhookWindowsHookEx(queueHook);
        dispatchHook = queueHook = 0;
        GC.KeepAlive(dispatchCallback);
        GC.KeepAlive(queueCallback);
    }
}
