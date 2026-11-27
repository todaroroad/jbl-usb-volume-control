// ZgmicroSoftVol.cs (v1.0.0)
// 专为 JBL Flip 6 USB 有线模式（Zgmicro AUDIO, VID_0AC8&PID_9628）及同类固件锁死满音量的 USB 声卡设计：
//   1. CoreAudio 会话层软件音量控制（-24/-18/-12/-6 dB 底盘预衰减 + 0~100% 细腻曲线），无需虚拟声卡，根治破音与满音量炸耳；
//   2. 低级鼠标滚轮 & 键盘多媒体键钩子运行于独立 Highest 优先级线程，内部纯整数坐标比对，零阻塞防 Windows 300ms 静默掉钩；
//   3. 锁屏解锁、睡眠唤醒、显示变更及每 45 秒自动重挂钩守护，睡眠唤醒后自动触发 USB 声卡软重置自愈；
//   4. 便携即用：内置托盘「开机静默自启」、右键自重启（保持压低音量防重启瞬间炸耳）及 --stop / --match / --device 命令行参数。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("JBL USB Volume Control (ZgmicroSoftVol)")]
[assembly: AssemblyDescription("Windows software volume controller & USB sleep auto-heal tray app for JBL Flip 6 / Zgmicro AUDIO USB speakers.")]
[assembly: AssemblyProduct("JBL USB Volume Control")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace ZgmicroSoftVol
{
    #region CoreAudio & PolicyConfig & WinMM Interop
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out int pdwState);
    }

    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr AudioSessionGuid, uint StreamFlags, out IntPtr SessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr AudioSessionGuid, uint StreamFlags, out IntPtr AudioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        [PreserveSig] int RegisterSessionNotification(IAudioSessionNotification SessionNotification);
        [PreserveSig] int UnregisterSessionNotification(IAudioSessionNotification SessionNotification);
    }

    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int SessionCount);
        [PreserveSig] int GetSession(int SessionCount, out IAudioSessionControl Session);
    }

    [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out int pRetVal);
    }

    [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float fLevel, ref Guid EventContext);
        [PreserveSig] int GetMasterVolume(out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid EventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionNotification
    {
        [PreserveSig] int OnSessionCreated(IAudioSessionControl NewSession);
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    internal class PolicyConfigClientComObject { }

    [Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr MixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out long pmftDefaultPeriod, out long pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref long pmftPeriod);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out int pMode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, out IntPtr pv);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.Bool)] bool bVisible);
    }

    internal static class AutostartHelper
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "ZgmicroSoftVol";

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    string val = key.GetValue(ValueName) as string;
                    return !string.IsNullOrWhiteSpace(val);
                }
            }
            catch { return false; }
        }

        public static bool SetEnabled(bool enable, string matchKeyword)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return false;
                    if (enable)
                    {
                        string exe = Application.ExecutablePath;
                        string cmd = "\"" + exe + "\"";
                        if (!string.IsNullOrWhiteSpace(matchKeyword) &&
                            !string.Equals(matchKeyword, "Zgmicro", StringComparison.OrdinalIgnoreCase))
                        {
                            cmd += " --match \"" + matchKeyword.Replace("\"", "") + "\"";
                        }
                        key.SetValue(ValueName, cmd, RegistryValueKind.String);
                    }
                    else
                    {
                        key.DeleteValue(ValueName, false);
                    }
                    return true;
                }
            }
            catch { return false; }
        }
    }

    internal static class UsbHealthHelper
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct WAVEOUTCAPS
        {
            public ushort wMid; public ushort wPid; public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwFormats; public ushort wChannels; public ushort wReserved1; public uint dwSupport;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag; public ushort nChannels; public uint nSamplesPerSec;
            public uint nAvgBytesPerSec; public ushort nBlockAlign; public ushort wBitsPerSample; public ushort cbSize;
        }

        [DllImport("winmm.dll")] private static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Auto)] private static extern uint waveOutGetDevCaps(IntPtr uDeviceID, out WAVEOUTCAPS pwoc, uint cbwoc);
        [DllImport("winmm.dll")] private static extern uint waveOutOpen(out IntPtr phwo, uint uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
        [DllImport("winmm.dll")] private static extern uint waveOutClose(IntPtr hwo);

        public static bool IsDeviceStreamHealthy(string matchKeyword)
        {
            string kw = string.IsNullOrWhiteSpace(matchKeyword) ? "Zgmicro" : matchKeyword;
            try
            {
                uint n = waveOutGetNumDevs();
                for (uint i = 0; i < n; i++)
                {
                    WAVEOUTCAPS c;
                    if (waveOutGetDevCaps((IntPtr)i, out c, (uint)Marshal.SizeOf(typeof(WAVEOUTCAPS))) == 0)
                    {
                        if (c.szPname != null && c.szPname.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            var wfx = new WAVEFORMATEX
                            {
                                wFormatTag = 1,
                                nChannels = 2,
                                nSamplesPerSec = 48000,
                                wBitsPerSample = 16,
                                nBlockAlign = 4,
                                nAvgBytesPerSec = 192000,
                                cbSize = 0
                            };
                            IntPtr h;
                            uint rc = waveOutOpen(out h, i, ref wfx, IntPtr.Zero, IntPtr.Zero, 0);
                            if (rc == 0 && h != IntPtr.Zero) waveOutClose(h);
                            return rc != 6;
                        }
                    }
                }
            }
            catch { }
            return true;
        }

        public static bool TriggerUsbAutoResetTask()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = "/Run /TN \"Zgmicro-USB-AutoReset\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit(2500);
                        return p.ExitCode == 0;
                    }
                }
            }
            catch { }
            return false;
        }
    }
    #endregion

    internal sealed class AudioSessionEngine : IAudioSessionNotification
    {
        private readonly string _explicitDeviceId;
        private readonly string _matchKeyword;
        private readonly Action<string> _onStatusMessage;
        private string _deviceId;
        private Guid _ctx = new Guid("9A51D4B2-71C4-4E83-B892-4410D19E7706");
        private IMMDevice _device;
        private IAudioSessionManager2 _sessMgr;
        private volatile float _targetLinear = 0.02f;
        private volatile bool _muted = false;
        private volatile bool _forceReattach = false;
        private volatile bool _manualForceReset = false;
        private readonly object _lock = new object();
        private readonly ManualResetEvent _wakeEvent = new ManualResetEvent(false);
        private volatile bool _running = true;
        private Thread _worker;
        private DateTime _lastAutoResetUtc = DateTime.MinValue;

        public AudioSessionEngine(string explicitDeviceId, string matchKeyword, int initialPercent, bool initialMuted, double initialPreampDb, Action<string> onStatusMessage)
        {
            _explicitDeviceId = explicitDeviceId ?? "";
            _matchKeyword = string.IsNullOrWhiteSpace(matchKeyword) ? "Zgmicro" : matchKeyword;
            _deviceId = _explicitDeviceId;
            _onStatusMessage = onStatusMessage;
            UpdateTarget(initialPercent, initialMuted, initialPreampDb, false);
        }

        public static float PercentToLinear(int percent, bool muted, double preampDb)
        {
            if (muted || percent <= 0) return 0f;
            double s = Math.Max(0.0, Math.Min(1.0, percent / 100.0));
            double ceiling = Math.Pow(10.0, preampDb / 20.0);
            double amp = (s * s) * ceiling;
            return (float)Math.Max(0.0, Math.Min(1.0, amp));
        }

        public void Start()
        {
            _worker = new Thread(WorkerLoop);
            _worker.IsBackground = true;
            _worker.SetApartmentState(ApartmentState.MTA);
            _worker.Start();
        }

        public void RequestReattachAndHeal(bool manualForce = false)
        {
            if (manualForce)
            {
                _lastAutoResetUtc = DateTime.MinValue;
                _manualForceReset = true;
            }
            _forceReattach = true;
            _wakeEvent.Set();
        }

        public void UpdateTarget(int percent, bool muted, double preampDb, bool triggerImmediate = true)
        {
            _muted = muted || (percent <= 0);
            _targetLinear = PercentToLinear(percent, muted, preampDb);
            if (triggerImmediate) _wakeEvent.Set();
        }

        public void StopAndRestore()
        {
            _running = false;
            _wakeEvent.Set();
            if (_worker != null && _worker.IsAlive) _worker.Join(1200);
        }

        private void WorkerLoop()
        {
            bool attached = Attach();
            int tick = 0;
            while (_running)
            {
                _wakeEvent.WaitOne(1500);
                _wakeEvent.Reset();
                if (!_running) break;

                tick++;
                if (_forceReattach || tick % 6 == 1)
                {
                    bool force = _forceReattach;
                    bool manual = _manualForceReset;
                    _forceReattach = false;
                    _manualForceReset = false;

                    if (force || !UsbHealthHelper.IsDeviceStreamHealthy(_matchKeyword))
                    {
                        if ((DateTime.UtcNow - _lastAutoResetUtc).TotalSeconds >= 15)
                        {
                            _lastAutoResetUtc = DateTime.UtcNow;
                            if (!UsbHealthHelper.IsDeviceStreamHealthy(_matchKeyword) || force)
                            {
                                bool ok = UsbHealthHelper.TriggerUsbAutoResetTask();
                                if (ok)
                                {
                                    Thread.Sleep(2500);
                                    if (manual && _onStatusMessage != null)
                                        _onStatusMessage("JBL USB 声卡重置完成");
                                }
                                else if (manual && _onStatusMessage != null)
                                {
                                    _onStatusMessage("未注册 USB 自愈任务，请管理员运行 Install 脚本");
                                }
                            }
                        }
                        attached = Attach();
                        EnsureDefaultEndpoint();
                        continue;
                    }
                }

                if (!attached || !IsEndpointActive())
                {
                    attached = Attach();
                }
                else
                {
                    ApplyAll();
                }
            }
            RestoreUnityAndDetach();
        }

        private bool IsEndpointActive()
        {
            try
            {
                if (_device == null) return false;
                int st = 0;
                if (_device.GetState(out st) != 0) return false;
                return st == 1;
            }
            catch { return false; }
        }

        private void EnsureDefaultEndpoint()
        {
            if (string.IsNullOrEmpty(_deviceId)) return;
            try
            {
                var pc = (IPolicyConfig)(new PolicyConfigClientComObject());
                pc.SetEndpointVisibility(_deviceId, true);
                pc.SetDefaultEndpoint(_deviceId, 0);
                pc.SetDefaultEndpoint(_deviceId, 1);
                pc.SetDefaultEndpoint(_deviceId, 2);
            }
            catch { }
        }

        private string FindActiveTargetDeviceId()
        {
            try
            {
                using (var rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render"))
                {
                    if (rk != null)
                    {
                        foreach (string sub in rk.GetSubKeyNames())
                        {
                            using (var dk = rk.OpenSubKey(sub))
                            {
                                if (dk == null) continue;
                                object dsObj = dk.GetValue("DeviceState");
                                if (dsObj is int && (((int)dsObj) & 0x0F) == 1)
                                {
                                    using (var pk = dk.OpenSubKey("Properties"))
                                    {
                                        if (pk == null) continue;
                                        string devDesc = pk.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string;
                                        string friendly = pk.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string;
                                        string combined = (devDesc ?? "") + " " + (friendly ?? "");
                                        if (combined.IndexOf(_matchKeyword, StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            return "{0.0.0.00000000}." + sub;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return _explicitDeviceId;
        }

        private bool Attach()
        {
            lock (_lock)
            {
                DetachUnsafe();
                try
                {
                    _deviceId = FindActiveTargetDeviceId();
                    if (string.IsNullOrEmpty(_deviceId)) return false;

                    var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                    if (enumerator.GetDevice(_deviceId, out _device) != 0 || _device == null) return false;
                    int st = 0;
                    if (_device.GetState(out st) != 0 || st != 1) { DetachUnsafe(); return false; }

                    Guid iidMgr = typeof(IAudioSessionManager2).GUID;
                    object oMgr;
                    if (_device.Activate(ref iidMgr, 1, IntPtr.Zero, out oMgr) != 0 || oMgr == null) return false;
                    _sessMgr = (IAudioSessionManager2)oMgr;
                    _sessMgr.RegisterSessionNotification(this);
                    ApplyAll();
                    return true;
                }
                catch
                {
                    DetachUnsafe();
                    return false;
                }
            }
        }

        private void DetachUnsafe()
        {
            try { if (_sessMgr != null) _sessMgr.UnregisterSessionNotification(this); } catch { }
            _sessMgr = null;
            _device = null;
        }

        private void RestoreUnityAndDetach()
        {
            lock (_lock)
            {
                try
                {
                    if (_sessMgr != null)
                    {
                        IAudioSessionEnumerator se;
                        if (_sessMgr.GetSessionEnumerator(out se) == 0 && se != null)
                        {
                            int count = 0;
                            se.GetCount(out count);
                            for (int i = 0; i < count; i++)
                            {
                                IAudioSessionControl sc;
                                if (se.GetSession(i, out sc) == 0 && sc != null)
                                {
                                    var sv = sc as ISimpleAudioVolume;
                                    if (sv != null)
                                    {
                                        sv.SetMasterVolume(1.0f, ref _ctx);
                                        sv.SetMute(false, ref _ctx);
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
                DetachUnsafe();
            }
        }

        private void ApplyAll()
        {
            lock (_lock)
            {
                if (_sessMgr == null) return;
                try
                {
                    IAudioSessionEnumerator se;
                    if (_sessMgr.GetSessionEnumerator(out se) != 0 || se == null) return;
                    int count = 0;
                    se.GetCount(out count);
                    float target = _targetLinear;
                    bool mute = _muted;

                    for (int i = 0; i < count; i++)
                    {
                        IAudioSessionControl sc;
                        if (se.GetSession(i, out sc) == 0 && sc != null)
                        {
                            var sv = sc as ISimpleAudioVolume;
                            if (sv != null)
                            {
                                float cur = 0f;
                                bool curMute = false;
                                sv.GetMasterVolume(out cur);
                                sv.GetMute(out curMute);
                                if (Math.Abs(cur - target) > 0.0002f)
                                    sv.SetMasterVolume(target, ref _ctx);
                                if (curMute != mute)
                                    sv.SetMute(mute, ref _ctx);
                            }
                        }
                    }
                }
                catch { }
            }
        }

        public int OnSessionCreated(IAudioSessionControl NewSession)
        {
            try
            {
                var sv = NewSession as ISimpleAudioVolume;
                if (sv != null)
                {
                    sv.SetMasterVolume(_targetLinear, ref _ctx);
                    sv.SetMute(_muted, ref _ctx);
                }
            }
            catch { }
            return 0;
        }
    }

    #region 独立高优先级低级钩子守护线程（零阻塞纯整数矩形命中，彻底防静默掉钩）
    internal sealed class DedicatedInputHook : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const uint WM_QUIT = 0x0012;
        private const uint WM_APP_REHOOK = 0x8001;

        private const int VK_VOLUME_MUTE = 0xAD;
        private const int VK_VOLUME_DOWN = 0xAE;
        private const int VK_VOLUME_UP = 0xAF;
        private const int VK_UP = 0x26;
        private const int VK_DOWN = 0x28;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int L, T, R, B; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        private delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")]
        private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);
        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        private readonly Action<int, bool> _onVolumeDelta;
        private volatile RECT[] _taskbarRects = new RECT[0];
        private volatile bool _taskbarWheelEnabled = true;

        private Thread _hookThread;
        private volatile uint _hookThreadId;
        private LowLevelHookProc _mouseProc;
        private LowLevelHookProc _kbdProc;
        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _kbdHook = IntPtr.Zero;
        private IntPtr _hMod = IntPtr.Zero;

        public bool TaskbarWheelEnabled
        {
            get { return _taskbarWheelEnabled; }
            set { _taskbarWheelEnabled = value; }
        }

        public DedicatedInputHook(Action<int, bool> onVolumeDelta, bool initialWheelEnabled)
        {
            _onVolumeDelta = onVolumeDelta;
            _taskbarWheelEnabled = initialWheelEnabled;
            RefreshTaskbarRects();

            _hookThread = new Thread(HookThreadMain)
            {
                Name = "ZgmicroLowLevelHookThread",
                IsBackground = true,
                Priority = ThreadPriority.Highest
            };
            _hookThread.Start();
        }

        public void RequestRehook()
        {
            uint tid = _hookThreadId;
            if (tid != 0) PostThreadMessage(tid, WM_APP_REHOOK, IntPtr.Zero, IntPtr.Zero);
        }

        public void RefreshTaskbarRects()
        {
            try
            {
                var list = new List<RECT>(4);
                string[] classes = new string[]
                {
                    "Shell_TrayWnd",
                    "Shell_SecondaryTrayWnd",
                    "NotifyIconOverflowWindow",
                    "TopLevelWindowForOverflowXamlIsland"
                };

                RECT fgRect = new RECT();
                bool hasFullscreenApp = false;
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero && GetWindowRect(fg, out fgRect))
                {
                    var sb = new StringBuilder(64);
                    GetClassName(fg, sb, sb.Capacity);
                    string fgCls = sb.ToString();
                    if (fgCls != "Progman" && fgCls != "WorkerW" && fgCls != "Shell_TrayWnd" && fgCls != "Shell_SecondaryTrayWnd")
                    {
                        foreach (var scr in Screen.AllScreens)
                        {
                            var b = scr.Bounds;
                            if (fgRect.L <= b.Left && fgRect.T <= b.Top && fgRect.R >= b.Right && fgRect.B >= b.Bottom)
                            {
                                hasFullscreenApp = true;
                                break;
                            }
                        }
                    }
                }

                foreach (string cls in classes)
                {
                    IntPtr cur = IntPtr.Zero;
                    while (true)
                    {
                        cur = FindWindowEx(IntPtr.Zero, cur, cls, null);
                        if (cur == IntPtr.Zero) break;
                        if (!IsWindowVisible(cur)) continue;
                        RECT rc;
                        if (GetWindowRect(cur, out rc) && rc.R > rc.L && rc.B > rc.T)
                        {
                            if (hasFullscreenApp && fgRect.L <= rc.L && fgRect.T <= rc.T && fgRect.R >= rc.R && fgRect.B >= rc.B)
                                continue;
                            list.Add(rc);
                        }
                    }
                }
                _taskbarRects = list.ToArray();
            }
            catch { }
        }

        private void HookThreadMain()
        {
            _hookThreadId = GetCurrentThreadId();
            _mouseProc = MouseCallback;
            _kbdProc = KbdCallback;

            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                _hMod = GetModuleHandle(curModule.ModuleName);
            }

            InstallHooks();

            MSG msg;
            while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == WM_APP_REHOOK)
                {
                    UninstallHooks();
                    InstallHooks();
                    continue;
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            UninstallHooks();
        }

        private void InstallHooks()
        {
            if (_kbdHook == IntPtr.Zero)
                _kbdHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbdProc, _hMod, 0);
            if (_mouseHook == IntPtr.Zero)
                _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, _hMod, 0);
        }

        private void UninstallHooks()
        {
            if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
            if (_kbdHook != IntPtr.Zero) { UnhookWindowsHookEx(_kbdHook); _kbdHook = IntPtr.Zero; }
        }

        private IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && wParam == (IntPtr)WM_MOUSEWHEEL && _taskbarWheelEnabled)
            {
                var ms = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                var rects = _taskbarRects;
                int x = ms.pt.X, y = ms.pt.Y;
                for (int i = 0; i < rects.Length; i++)
                {
                    var r = rects[i];
                    if (x >= r.L && x < r.R && y >= r.T && y < r.B)
                    {
                        short wheelDelta = (short)((ms.mouseData >> 16) & 0xFFFF);
                        if (wheelDelta != 0)
                        {
                            int step = wheelDelta > 0 ? 2 : -2;
                            _onVolumeDelta(step, false);
                            return (IntPtr)1;
                        }
                        break;
                    }
                }
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr KbdCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
            {
                int vkCode = Marshal.ReadInt32(lParam);
                if (vkCode == VK_VOLUME_UP)
                {
                    _onVolumeDelta(2, false);
                    return (IntPtr)1;
                }
                if (vkCode == VK_VOLUME_DOWN)
                {
                    _onVolumeDelta(-2, false);
                    return (IntPtr)1;
                }
                if (vkCode == VK_VOLUME_MUTE)
                {
                    _onVolumeDelta(0, true);
                    return (IntPtr)1;
                }
                bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
                bool alt = (GetAsyncKeyState(0x12) & 0x8000) != 0;
                if (ctrl && alt && (vkCode == VK_UP || vkCode == VK_DOWN))
                {
                    _onVolumeDelta(vkCode == VK_UP ? 3 : -3, false);
                    return (IntPtr)1;
                }
            }
            return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            uint tid = _hookThreadId;
            if (tid != 0)
            {
                PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                if (_hookThread != null && _hookThread.IsAlive) _hookThread.Join(800);
                _hookThreadId = 0;
            }
        }
    }
    #endregion

    #region 矢量扬声器图标绘制
    internal static class VectorIconPainter
    {
        public static void DrawSpeaker(Graphics g, float x, float y, float size, Color color, bool muted)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, Math.Max(1.4f, size * 0.11f)))
            using (var brush = new SolidBrush(color))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                // 扬声器主体
                PointF[] body = new PointF[]
                {
                    new PointF(x + size * 0.10f, y + size * 0.36f),
                    new PointF(x + size * 0.32f, y + size * 0.36f),
                    new PointF(x + size * 0.54f, y + size * 0.16f),
                    new PointF(x + size * 0.54f, y + size * 0.84f),
                    new PointF(x + size * 0.32f, y + size * 0.64f),
                    new PointF(x + size * 0.10f, y + size * 0.64f)
                };
                g.FillPolygon(brush, body);

                if (muted)
                {
                    g.DrawLine(pen, x + size * 0.68f, y + size * 0.32f, x + size * 0.94f, y + size * 0.68f);
                    g.DrawLine(pen, x + size * 0.94f, y + size * 0.32f, x + size * 0.68f, y + size * 0.68f);
                }
                else
                {
                    g.DrawArc(pen, x + size * 0.44f, y + size * 0.28f, size * 0.30f, size * 0.44f, -55, 110);
                    g.DrawArc(pen, x + size * 0.54f, y + size * 0.15f, size * 0.40f, size * 0.70f, -55, 110);
                }
            }
        }
    }
    #endregion

    #region 无焦点 OSD 悬浮提示窗
    internal sealed class OsdForm : Form
    {
        private int _percent = 40;
        private bool _muted = false;
        private double _preampDb = -18.0;
        private string _overrideMsg = null;
        private readonly float _scale;
        private readonly System.Windows.Forms.Timer _hideTimer;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000008 | 0x00000080 | 0x08000000;
                return cp;
            }
        }

        public OsdForm()
        {
            using (var g = CreateGraphics())
            {
                _scale = Math.Max(1f, g.DpiX / 96f);
            }
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Size = new Size((int)Math.Round(300 * _scale), (int)Math.Round(52 * _scale));
            BackColor = Color.FromArgb(26, 28, 34);
            DoubleBuffered = true;
            ShowInTaskbar = false;

            _hideTimer = new System.Windows.Forms.Timer { Interval = 1350 };
            _hideTimer.Tick += (s, e) => { _hideTimer.Stop(); _overrideMsg = null; Hide(); };
        }

        public void ShowMessage(string msg)
        {
            _overrideMsg = msg;
            var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(
                screen.Left + (screen.Width - Width) / 2,
                screen.Bottom - Height - (int)Math.Round(28 * _scale));
            if (!Visible) Show();
            Invalidate();
            _hideTimer.Stop();
            _hideTimer.Interval = 2200;
            _hideTimer.Start();
        }

        public void ShowVolume(int percent, bool muted, double preampDb)
        {
            _overrideMsg = null;
            _percent = percent;
            _muted = muted;
            _preampDb = preampDb;
            var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(
                screen.Left + (screen.Width - Width) / 2,
                screen.Bottom - Height - (int)Math.Round(28 * _scale));
            if (!Visible) Show();
            Invalidate();
            _hideTimer.Stop();
            _hideTimer.Interval = 1350;
            _hideTimer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (var pen = new Pen(Color.FromArgb(68, 74, 90), 1f))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            using (var f = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold))
            using (var br = new SolidBrush(Color.FromArgb(242, 245, 252)))
            {
                if (!string.IsNullOrEmpty(_overrideMsg))
                {
                    var sz = g.MeasureString(_overrideMsg, f);
                    g.DrawString(_overrideMsg, f, br, (Width - sz.Width) / 2f, (Height - sz.Height) / 2f);
                    return;
                }

                bool isMuted = _muted || _percent == 0;
                int padX = (int)Math.Round(14 * _scale);
                float iconSize = 18f * _scale;
                VectorIconPainter.DrawSpeaker(g, padX, (Height - iconSize) / 2f, iconSize,
                    isMuted ? Color.FromArgb(255, 105, 97) : Color.FromArgb(10, 132, 255), isMuted);

                string title = string.Format("JBL ({0:0}dB)", _preampDb);
                string label = isMuted ? "静音" : (_percent + "%");
                float textY = (Height - f.GetHeight(g)) / 2f;
                float titleX = padX + iconSize + (int)Math.Round(8 * _scale);
                var titleSz = g.MeasureString(title, f);
                var valSz = g.MeasureString(label, f);
                g.DrawString(title, f, br, titleX, textY);
                g.DrawString(label, f, br, Width - valSz.Width - padX, textY);

                int barX = (int)Math.Ceiling(titleX + titleSz.Width) + (int)Math.Round(10 * _scale);
                int barRight = Width - (int)Math.Ceiling(valSz.Width) - padX - (int)Math.Round(10 * _scale);
                int barW = Math.Max(40, barRight - barX);
                int barH = (int)Math.Round(7 * _scale);
                int barY = (Height - barH) / 2;

                using (var bg = new SolidBrush(Color.FromArgb(56, 60, 72)))
                    g.FillRectangle(bg, barX, barY, barW, barH);

                int fillW = isMuted ? 0 : (int)Math.Round(barW * (_percent / 100.0));
                if (fillW > 0)
                {
                    using (var fg = new SolidBrush(Color.FromArgb(10, 132, 255)))
                        g.FillRectangle(fg, barX, barY, fillW, barH);
                }
            }
        }
    }
    #endregion

    #region 任务栏弹出音量控制面板
    internal sealed class SliderPopupForm : Form
    {
        private readonly Action<int, bool, double> _onChange;
        private readonly TrackBar _track;
        private readonly Label _valLabel;
        private readonly Button _muteBtn;
        private readonly Button[] _preampBtns;
        private readonly double[] _preampValues = new double[] { -24.0, -18.0, -12.0, -6.0 };
        private readonly float _scale;
        private bool _updatingUi = false;
        private bool _muted = false;
        private double _preampDb = -18.0;

        private int S(int px) { return (int)Math.Round(px * _scale); }

        public SliderPopupForm(Action<int, bool, double> onChange)
        {
            _onChange = onChange;
            using (var g = CreateGraphics())
            {
                _scale = Math.Max(1f, g.DpiX / 96f);
            }

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(S(336), S(132));
            BackColor = Color.FromArgb(28, 30, 36);
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;

            var title = new Label
            {
                Text = "JBL USB 音量控制（悬停底部任务栏可直接滚轮调音）",
                ForeColor = Color.FromArgb(205, 212, 224),
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(S(14), S(10))
            };

            _muteBtn = new Button
            {
                Text = "",
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = Color.FromArgb(44, 48, 58),
                Size = new Size(S(38), S(32)),
                Location = new Point(S(14), S(38)),
                TabStop = false
            };
            _muteBtn.FlatAppearance.BorderSize = 0;
            _muteBtn.Paint += (s, e) =>
            {
                bool isMuted = _muted || _track.Value == 0;
                float iconSize = 18f * _scale;
                VectorIconPainter.DrawSpeaker(
                    e.Graphics,
                    (_muteBtn.Width - iconSize) / 2f,
                    (_muteBtn.Height - iconSize) / 2f,
                    iconSize,
                    isMuted ? Color.FromArgb(255, 105, 97) : Color.FromArgb(236, 240, 248),
                    isMuted);
            };
            _muteBtn.Click += (s, e) =>
            {
                _muted = !_muted;
                UpdateMuteButton();
                _onChange(_track.Value, _muted, _preampDb);
            };

            _track = new TrackBar
            {
                Minimum = 0,
                Maximum = 100,
                TickStyle = TickStyle.None,
                SmallChange = 2,
                LargeChange = 8,
                AutoSize = false,
                Size = new Size(S(210), S(34)),
                Location = new Point(S(58), S(40)),
                BackColor = Color.FromArgb(28, 30, 36)
            };
            _track.ValueChanged += (s, e) =>
            {
                if (_updatingUi) return;
                if (_track.Value > 0 && _muted) { _muted = false; UpdateMuteButton(); }
                _valLabel.Text = _muted ? "静音" : (_track.Value + "%");
                _muteBtn.Invalidate();
                _onChange(_track.Value, _muted, _preampDb);
            };

            _valLabel = new Label
            {
                Text = "40%",
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                Size = new Size(S(52), S(28)),
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(S(270), S(40))
            };

            var preLabel = new Label
            {
                Text = "底盘压低:",
                ForeColor = Color.FromArgb(165, 172, 186),
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(S(14), S(92))
            };
            Controls.Add(preLabel);

            string[] names = new string[] { "-24dB 极轻", "-18dB 默认", "-12dB 适中", "-6dB 偏响" };
            _preampBtns = new Button[4];
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var b = new Button
                {
                    Text = names[i],
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Regular),
                    Size = new Size(S(58), S(26)),
                    Location = new Point(S(80 + i * 61), S(88)),
                    TabStop = false
                };
                b.FlatAppearance.BorderSize = 0;
                b.Click += (s, e) =>
                {
                    _preampDb = _preampValues[idx];
                    UpdatePreampButtons();
                    _onChange(_track.Value, _muted, _preampDb);
                };
                _preampBtns[i] = b;
                Controls.Add(b);
            }

            Controls.Add(title);
            Controls.Add(_muteBtn);
            Controls.Add(_track);
            Controls.Add(_valLabel);

            UpdatePreampButtons();
            Deactivate += (s, e) => Hide();
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Hide(); };
        }

        private void UpdateMuteButton()
        {
            _valLabel.Text = (_muted || _track.Value == 0) ? "静音" : (_track.Value + "%");
            _muteBtn.Invalidate();
        }

        private void UpdatePreampButtons()
        {
            for (int i = 0; i < _preampBtns.Length; i++)
            {
                bool active = Math.Abs(_preampDb - _preampValues[i]) < 0.5;
                _preampBtns[i].BackColor = active ? Color.FromArgb(10, 132, 255) : Color.FromArgb(46, 50, 60);
                _preampBtns[i].ForeColor = active ? Color.White : Color.FromArgb(190, 196, 208);
            }
        }

        public void SyncState(int percent, bool muted, double preampDb)
        {
            _updatingUi = true;
            _track.Value = Math.Max(0, Math.Min(100, percent));
            _muted = muted;
            _preampDb = preampDb;
            UpdateMuteButton();
            UpdatePreampButtons();
            _updatingUi = false;
        }

        public void ShowNearCursor()
        {
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int x = Math.Max(wa.Left + S(8), Math.Min(wa.Right - Width - S(8), Cursor.Position.X - Width / 2));
            int y = wa.Bottom - Height - S(8);
            Location = new Point(x, y);
            Show();
            Activate();
            _track.Focus();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int delta = e.Delta > 0 ? 2 : -2;
            int next = Math.Max(0, Math.Min(100, _track.Value + delta));
            _track.Value = next;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Color.FromArgb(68, 74, 90), 1f))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }
    #endregion

    #region 托盘主上下文（自动守护刷新 + 开机自启 + 防炸耳自重启）
    internal sealed class TrayAppContext : ApplicationContext
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static volatile bool RestartRequested = false;

        private readonly string _stateFile;
        private readonly string _matchKeyword;
        private readonly AudioSessionEngine _engine;
        private readonly DedicatedInputHook _inputHook;
        private readonly NotifyIcon _tray;
        private readonly OsdForm _osd;
        private readonly SliderPopupForm _popup;
        private IntPtr _lastIconHandle = IntPtr.Zero;
        private readonly System.Windows.Forms.Timer _stopCheckTimer;
        private readonly System.Windows.Forms.Timer _rectRefreshTimer;
        private readonly System.Windows.Forms.Timer _rehookWatchdogTimer;
        private readonly EventWaitHandle _stopEvent;
        private readonly ToolStripMenuItem _wheelMenuItem;
        private readonly ToolStripMenuItem _autostartMenuItem;

        private int _percent = 40;
        private bool _muted = false;
        private double _preampDb = -18.0;
        private bool _taskbarWheelEnabled = true;

        public TrayAppContext(string explicitDeviceId, string matchKeyword, EventWaitHandle stopEvent, bool showRestartBanner)
        {
            _stopEvent = stopEvent;
            _matchKeyword = string.IsNullOrWhiteSpace(matchKeyword) ? "Zgmicro" : matchKeyword;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZgmicroSoftVol");
            Directory.CreateDirectory(dir);
            _stateFile = Path.Combine(dir, "volume.txt");
            LoadSavedVolume();

            _osd = new OsdForm();
            var forceHandle = _osd.Handle;
            _popup = new SliderPopupForm((p, m, db) => SetVolume(p, m, db, false));

            _engine = new AudioSessionEngine(
                explicitDeviceId,
                _matchKeyword,
                _percent,
                _muted,
                _preampDb,
                msg => BeginInvokeAction(() => _osd.ShowMessage(msg)));
            _engine.Start();

            _inputHook = new DedicatedInputHook((delta, toggleMute) =>
            {
                BeginInvokeAction(() =>
                {
                    if (toggleMute) SetVolume(_percent, !_muted, _preampDb, true);
                    else SetVolume(_percent + delta, delta > 0 ? false : _muted, _preampDb, true);
                });
            }, _taskbarWheelEnabled);

            var menu = new ContextMenuStrip();
            menu.Items.Add("打开音量控制面板", null, (s, e) => OpenPopup());
            _wheelMenuItem = new ToolStripMenuItem("任务栏滚轮调音", null, (s, e) =>
            {
                _taskbarWheelEnabled = !_taskbarWheelEnabled;
                _wheelMenuItem.Checked = _taskbarWheelEnabled;
                _inputHook.TaskbarWheelEnabled = _taskbarWheelEnabled;
                SaveVolume();
            })
            { Checked = _taskbarWheelEnabled };
            menu.Items.Add(_wheelMenuItem);
            menu.Items.Add("静音 / 取消静音", null, (s, e) => SetVolume(_percent, !_muted, _preampDb, true));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("底盘压低: -24 dB (深夜极轻)", null, (s, e) => SetVolume(_percent, _muted, -24.0, true));
            menu.Items.Add("底盘压低: -18 dB (桌面默认)", null, (s, e) => SetVolume(_percent, _muted, -18.0, true));
            menu.Items.Add("底盘压低: -12 dB (适中)", null, (s, e) => SetVolume(_percent, _muted, -12.0, true));
            menu.Items.Add("底盘压低: -6 dB (偏响)", null, (s, e) => SetVolume(_percent, _muted, -6.0, true));
            menu.Items.Add(new ToolStripSeparator());
            _autostartMenuItem = new ToolStripMenuItem("开机后台静默自启", null, (s, e) =>
            {
                bool next = !_autostartMenuItem.Checked;
                if (AutostartHelper.SetEnabled(next, _matchKeyword))
                {
                    _autostartMenuItem.Checked = next;
                    _osd.ShowMessage(next ? "已开启开机静默自启" : "已关闭开机静默自启");
                }
            })
            { Checked = AutostartHelper.IsEnabled() };
            menu.Items.Add(_autostartMenuItem);
            menu.Items.Add("一键重置 USB 声卡 (修复无声)", null, (s, e) =>
            {
                _osd.ShowMessage("正在重置 JBL USB 声卡...");
                _engine.RequestReattachAndHeal(true);
            });
            menu.Items.Add("重新启动音量控制器", null, (s, e) =>
            {
                RestartRequested = true;
                CleanExit(false);
            });
            menu.Items.Add("退出音量控制器", null, (s, e) => CleanExit(true));

            _tray = new NotifyIcon
            {
                ContextMenuStrip = menu,
                Visible = true
            };
            UpdateTrayVisuals();

            _tray.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) OpenPopup();
                else if (e.Button == MouseButtons.Middle) SetVolume(_percent, !_muted, _preampDb, true);
            };

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            _rectRefreshTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            _rectRefreshTimer.Tick += (s, e) => _inputHook.RefreshTaskbarRects();
            _rectRefreshTimer.Start();

            _rehookWatchdogTimer = new System.Windows.Forms.Timer { Interval = 45000 };
            _rehookWatchdogTimer.Tick += (s, e) => _inputHook.RequestRehook();
            _rehookWatchdogTimer.Start();

            _stopCheckTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _stopCheckTimer.Tick += (s, e) =>
            {
                if (_stopEvent.WaitOne(0)) CleanExit(true);
            };
            _stopCheckTimer.Start();

            if (showRestartBanner)
            {
                BeginInvokeAction(() => _osd.ShowMessage("音量控制器已重新启动"));
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                _inputHook.RequestRehook();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(2000);
                    _engine.RequestReattachAndHeal(false);
                });
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            _inputHook.RefreshTaskbarRects();
            _inputHook.RequestRehook();
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            _inputHook.RefreshTaskbarRects();
            _inputHook.RequestRehook();
        }

        private void OpenPopup()
        {
            _popup.SyncState(_percent, _muted, _preampDb);
            _popup.ShowNearCursor();
        }

        private void LoadSavedVolume()
        {
            try
            {
                if (File.Exists(_stateFile))
                {
                    string[] parts = File.ReadAllText(_stateFile).Trim().Split(',');
                    int p;
                    if (parts.Length >= 1 && int.TryParse(parts[0], out p))
                        _percent = Math.Max(0, Math.Min(100, p));
                    bool m;
                    if (parts.Length >= 2 && bool.TryParse(parts[1], out m))
                        _muted = m;
                    double db;
                    if (parts.Length >= 3 && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out db))
                        _preampDb = Math.Max(-40.0, Math.Min(0.0, db));
                    bool tw;
                    if (parts.Length >= 4 && bool.TryParse(parts[3], out tw))
                        _taskbarWheelEnabled = tw;
                }
            }
            catch { }
        }

        private void SaveVolume()
        {
            try
            {
                File.WriteAllText(_stateFile, string.Format(CultureInfo.InvariantCulture, "{0},{1},{2:0.##},{3}", _percent, _muted, _preampDb, _taskbarWheelEnabled));
            }
            catch { }
        }

        private void SetVolume(int percent, bool muted, double preampDb, bool showOsd)
        {
            _percent = Math.Max(0, Math.Min(100, percent));
            _muted = muted;
            _preampDb = preampDb;
            _engine.UpdateTarget(_percent, _muted, _preampDb, true);
            SaveVolume();
            UpdateTrayVisuals();
            if (_popup.Visible) _popup.SyncState(_percent, _muted, _preampDb);
            if (showOsd) _osd.ShowVolume(_percent, _muted, _preampDb);
        }

        private void UpdateTrayVisuals()
        {
            string tip = (_muted || _percent == 0)
                ? string.Format("JBL 音量: 静音 ({0:0}dB | 任务栏滚轮可调)", _preampDb)
                : string.Format("JBL 音量: {0}% ({1:0}dB | 任务栏滚轮可调)", _percent, _preampDb);
            _tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;

            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                Color bg = (_muted || _percent == 0) ? Color.FromArgb(180, 58, 58) : Color.FromArgb(10, 132, 255);
                using (var br = new SolidBrush(bg))
                    g.FillEllipse(br, 1, 1, 30, 30);

                string txt = (_muted || _percent == 0) ? "M" : (_percent == 100 ? "MAX" : _percent.ToString());
                float fontSize = txt.Length >= 3 ? 8.5f : 11f;
                using (var f = new Font("Segoe UI", fontSize, FontStyle.Bold))
                using (var fg = new SolidBrush(Color.White))
                {
                    var sz = g.MeasureString(txt, f);
                    g.DrawString(txt, f, fg, (32 - sz.Width) / 2f, (32 - sz.Height) / 2f);
                }

                IntPtr hNew = bmp.GetHicon();
                _tray.Icon = Icon.FromHandle(hNew);
                if (_lastIconHandle != IntPtr.Zero) DestroyIcon(_lastIconHandle);
                _lastIconHandle = hNew;
            }
        }

        private void BeginInvokeAction(Action act)
        {
            if (_osd.IsHandleCreated) _osd.BeginInvoke(act);
            else act();
        }

        public void CleanExit(bool restoreUnityVolume)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

            _stopCheckTimer.Stop();
            _rectRefreshTimer.Stop();
            _rehookWatchdogTimer.Stop();
            _inputHook.Dispose();

            _tray.Visible = false;
            _tray.Dispose();
            if (_lastIconHandle != IntPtr.Zero) { DestroyIcon(_lastIconHandle); _lastIconHandle = IntPtr.Zero; }

            if (restoreUnityVolume)
            {
                _engine.StopAndRestore();
            }
            ExitThread();
        }
    }
    #endregion

    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string devId = "";
            string matchKeyword = "Zgmicro";
            bool restarted = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--stop")
                {
                    try
                    {
                        using (var ev = EventWaitHandle.OpenExisting(@"Local\ZgmicroSoftVol_StopEvent"))
                        {
                            ev.Set();
                        }
                    }
                    catch { }
                    return;
                }
                if (a == "--enable-autostart")
                {
                    AutostartHelper.SetEnabled(true, matchKeyword);
                    return;
                }
                if (a == "--disable-autostart")
                {
                    AutostartHelper.SetEnabled(false, matchKeyword);
                    return;
                }
                if (a == "--device" && i + 1 < args.Length) devId = args[++i];
                else if (a == "--match" && i + 1 < args.Length) matchKeyword = args[++i];
                else if (a == "--restarted") restarted = true;
            }

            bool shouldRelaunch = false;
            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\ZgmicroSoftVol_SingleInstance", out createdNew))
            {
                if (!createdNew) return;
                using (var stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\ZgmicroSoftVol_StopEvent"))
                {
                    Application.Run(new TrayAppContext(devId, matchKeyword, stopEvent, restarted));
                    shouldRelaunch = TrayAppContext.RestartRequested;
                }
                if (createdNew) mutex.ReleaseMutex();
            }

            if (shouldRelaunch)
            {
                var relaunchArgs = new List<string> { "--restarted" };
                if (!string.IsNullOrEmpty(devId))
                {
                    relaunchArgs.Add("--device");
                    relaunchArgs.Add("\"" + devId + "\"");
                }
                if (!string.IsNullOrWhiteSpace(matchKeyword) &&
                    !string.Equals(matchKeyword, "Zgmicro", StringComparison.OrdinalIgnoreCase))
                {
                    relaunchArgs.Add("--match");
                    relaunchArgs.Add("\"" + matchKeyword.Replace("\"", "") + "\"");
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    Arguments = string.Join(" ", relaunchArgs.ToArray()),
                    WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath),
                    UseShellExecute = false
                });
            }
        }
    }
}
