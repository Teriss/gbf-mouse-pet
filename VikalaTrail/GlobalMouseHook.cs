using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VikalaTrail;

/// <summary>
/// Lightweight Win32 WH_MOUSE_LL global mouse listener that never blocks cursor responsiveness.
/// </summary>
public sealed class GlobalMouseHook : IDisposable
{
    private IntPtr _hookId = IntPtr.Zero;
    private readonly NativeMethods.LowLevelMouseProc _proc;

    public event Action<int, int>? MouseMove;
    public event Action<int, int>? LeftDown;
    public event Action<int, int>? LeftUp;
    public event Action<int, int>? RightDown;
    public event Action<int>? MouseWheel;

    public GlobalMouseHook()
    {
        _proc = HookCallback;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr hMod = NativeMethods.GetModuleHandle(curModule?.ModuleName);
        _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _proc, hMod, 0);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);

            switch (msg)
            {
                case NativeMethods.WM_MOUSEMOVE:
                    MouseMove?.Invoke(info.pt.X, info.pt.Y);
                    break;
                case NativeMethods.WM_LBUTTONDOWN:
                    LeftDown?.Invoke(info.pt.X, info.pt.Y);
                    break;
                case NativeMethods.WM_LBUTTONUP:
                    LeftUp?.Invoke(info.pt.X, info.pt.Y);
                    break;
                case NativeMethods.WM_RBUTTONDOWN:
                    RightDown?.Invoke(info.pt.X, info.pt.Y);
                    break;
                case NativeMethods.WM_MOUSEWHEEL:
                    short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                    MouseWheel?.Invoke(delta);
                    break;
            }
        }
        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
