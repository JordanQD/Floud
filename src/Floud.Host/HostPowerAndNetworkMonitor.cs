using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Floud.Host;

/// <summary>
/// Tracks Windows power state (AC vs battery, Energy Saver / Battery Saver),
/// system suspend/resume broadcasts (<c>WM_POWERBROADCAST</c>), and network availability changes.
/// </summary>
internal sealed class HostPowerAndNetworkMonitor : IDisposable
{
    private const uint WmPowerBroadcast = 0x0218;
    private const uint WmTimeChange = 0x001E;
    private const uint WmClose = 0x0010;
    private const uint WmDestroy = 0x0002;
    private const nint PbtApmSuspend = 0x0004;
    private const nint PbtApmResumeSuspend = 0x0007;
    private const nint PbtApmPowerStatusChange = 0x000A;
    private const nint PbtApmResumeAutomatic = 0x0012;
    private static readonly nint HwndMessage = new(-3);

    private readonly object networkDebounceLock = new();
    private readonly Thread? messageThread;
    private readonly WndProcDelegate? wndProcDelegate;
    private CancellationTokenSource? networkDebounceCts;
    private nint messageHwnd;
    private volatile bool isOnBattery;
    private volatile bool isBatterySaver;
    private volatile bool isSuspended;
    private volatile bool disposed;

    public HostPowerAndNetworkMonitor()
    {
        RefreshPowerStatus(raiseEvent: false);

        wndProcDelegate = WindowProc;
        messageThread = new Thread(RunMessageLoop)
        {
            Name = "Floud.Host.PowerMonitor",
            IsBackground = true,
        };
        messageThread.Start();

        try
        {
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        }
        catch
        {
        }
    }

    public bool IsOnBattery => isOnBattery;
    public bool IsBatterySaver => isBatterySaver;
    public bool IsSuspended => isSuspended;

    public event EventHandler? PowerStateChanged;
    public event EventHandler? SystemSuspending;
    public event EventHandler? SystemResumed;
    public event EventHandler? NetworkRestored;
    public event EventHandler? TimeChanged;

    private void RefreshPowerStatus(bool raiseEvent)
    {
        if (!GetSystemPowerStatus(out SystemPowerStatus status))
            return;

        bool nextOnBattery = status.ACLineStatus == 0;
        bool nextBatterySaver = (status.SystemStatusFlag & 1) != 0;
        bool changed = nextOnBattery != isOnBattery || nextBatterySaver != isBatterySaver;
        isOnBattery = nextOnBattery;
        isBatterySaver = nextBatterySaver;

        if (changed && raiseEvent && !disposed)
            PowerStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs args)
    {
        if (args.IsAvailable && !disposed)
            ScheduleNetworkRestored();
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs args)
    {
        if (!disposed && NetworkInterface.GetIsNetworkAvailable())
            ScheduleNetworkRestored();
    }

    private void ScheduleNetworkRestored()
    {
        lock (networkDebounceLock)
        {
            if (disposed)
                return;
            networkDebounceCts?.Cancel();
            networkDebounceCts?.Dispose();
            var cts = new CancellationTokenSource();
            networkDebounceCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(1500), cts.Token).ConfigureAwait(false);
                    if (!cts.IsCancellationRequested && !disposed && !isSuspended && NetworkInterface.GetIsNetworkAvailable())
                        NetworkRestored?.Invoke(this, EventArgs.Empty);
                }
                catch (OperationCanceledException)
                {
                }
            });
        }
    }

    private void RunMessageLoop()
    {
        string className = $"FloudHostPowerMsg_{Environment.ProcessId}_{Guid.NewGuid():N}";
        nint hInstance = GetModuleHandle(null);
        var wndClass = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProcDelegate!),
            hInstance = hInstance,
            lpszClassName = className,
        };

        if (RegisterClassEx(ref wndClass) == 0)
            return;

        nint hwnd = CreateWindowEx(0, className, string.Empty, 0, 0, 0, 0, 0, HwndMessage, 0, hInstance, 0);
        if (hwnd == 0)
        {
            UnregisterClass(className, hInstance);
            return;
        }

        messageHwnd = hwnd;
        if (disposed)
        {
            DestroyWindow(hwnd);
            UnregisterClass(className, hInstance);
            messageHwnd = 0;
            return;
        }

        while (GetMessage(out Msg msg, 0, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        messageHwnd = 0;
        UnregisterClass(className, hInstance);
    }

    private nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmPowerBroadcast && !disposed)
        {
            if (wParam == PbtApmPowerStatusChange)
            {
                RefreshPowerStatus(raiseEvent: true);
            }
            else if (wParam == PbtApmSuspend)
            {
                isSuspended = true;
                SystemSuspending?.Invoke(this, EventArgs.Empty);
            }
            else if (wParam == PbtApmResumeAutomatic || wParam == PbtApmResumeSuspend)
            {
                bool wasSuspended = isSuspended;
                isSuspended = false;
                RefreshPowerStatus(raiseEvent: true);
                if (wasSuspended || wParam == PbtApmResumeAutomatic)
                    SystemResumed?.Invoke(this, EventArgs.Empty);
            }
            return 1;
        }

        if (msg == WmTimeChange && !disposed)
        {
            TimeZoneInfo.ClearCachedData();
            TimeChanged?.Invoke(this, EventArgs.Empty);
            return 0;
        }

        if (msg == WmClose)
        {
            DestroyWindow(hwnd);
            return 0;
        }

        if (msg == WmDestroy)
        {
            PostQuitMessage(0);
            return 0;
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;

        try
        {
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        }
        catch
        {
        }

        lock (networkDebounceLock)
        {
            networkDebounceCts?.Cancel();
            networkDebounceCts?.Dispose();
            networkDebounceCts = null;
        }

        nint hwnd = messageHwnd;
        if (hwnd != 0)
            PostMessage(hwnd, WmClose, 0, 0);
    }

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string className, nint hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg msg, nint hwnd, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg msg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessage(ref Msg msg);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProc(nint hwnd, uint msg, nint wParam, nint lParam);
}
