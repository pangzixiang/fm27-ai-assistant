// .NET Framework 4.8, compiled as a Windows application (no console).
// A helper exists only for one validated, interactive FM process. No sockets,
// global hooks, simulated input, display power changes or writes to the game.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

public sealed class FmScreen : Form
{
    const string GamePath = @"C:\games\Steam\steamapps\common\Football Manager 27\fm.exe";
    const int RequestMessage = 0x8000 + 27;
    const int Query = 0, Black = 11, Wake = 12, Stop = 13;
    const int Normal = 100, Waiting = 200, Covered = 300, Other = 400;
    const int LeaseMs = 150000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string className, string caption);
    [DllImport("user32.dll")]
    static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr command,
        IntPtr expires, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref Input info);
    [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint index, out Pad pad);

    [StructLayout(LayoutKind.Sequential)]
    struct Input { public uint size, last; }
    [StructLayout(LayoutKind.Sequential)]
    struct Pad
    {
        public uint sequence;
        public ushort buttons;
        public byte lt, rt;
        public short lx, ly, rx, ry;
        public bool Active {
            get {
                return buttons != 0 || lt > 30 || rt > 30 ||
                    Math.Abs((int)lx) > 7849 || Math.Abs((int)ly) > 7849 ||
                    Math.Abs((int)rx) > 8689 || Math.Abs((int)ry) > 8689;
            }
        }
    }

    static bool Fresh(long expires)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return expires >= now && expires <= now + 30;
    }

    static Process Target(string id)
    {
        int pid;
        string[] parts = id.Split('-');
        if (parts.Length != 2 || !int.TryParse(parts[0], out pid)) return null;
        try
        {
            var p = Process.GetProcessById(pid);
            if (p.SessionId != 0 && p.SessionId == Process.GetCurrentProcess().SessionId &&
                String.Equals(p.MainModule.FileName, GamePath, StringComparison.OrdinalIgnoreCase) &&
                id == p.Id + "-" + p.StartTime.ToUniversalTime().Ticks && !p.HasExited) return p;
            p.Dispose();
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        return null;
    }

    static string Title(string id) { return "FM27 OLED " + id; }

    static bool Foreground(Process process, IntPtr cover, out IntPtr window)
    {
        window = GetForegroundWindow();
        int current;
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out current) == 0)
            return false;
        if (current == process.Id) return IsWindowVisible(window) && !IsIconic(window);
        // Steam can leave focus on the Windows taskbar even when FM fills
        // the screen. Only accept the shell in front of a visible FM window.
        if (window != FindWindow("Shell_TrayWnd", null) && window != GetShellWindow())
            return false;
        window = process.MainWindowHandle;
        if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window))
        {
            process.Refresh();
            return false;
        }
        var bounds = Screen.FromHandle(window).Bounds;
        var center = WindowFromPoint(new Point(bounds.X + bounds.Width / 2,
                                                bounds.Y + bounds.Height / 2));
        return center != IntPtr.Zero && (center == cover ||
            (GetWindowThreadProcessId(center, out current) != 0 && current == process.Id));
    }

    // Invoked by the restricted Windows-MCP relay. Queries never launch a helper.
    public static string Request(string action, string id, long expires)
    {
        int cmd;
        switch (action)
        {
            case "status": cmd = Query; break;
            case "black": cmd = Black; break;
            case "wake": cmd = Wake; break;
            case "stop": cmd = Stop; break;
            case "auto1": cmd = 1; break;
            case "auto3": cmd = 3; break;
            case "auto5": cmd = 5; break;
            case "auto10": cmd = 10; break;
            default: throw new ArgumentException();
        }
        if (!Fresh(expires)) throw new TimeoutException();
        using (var p = Target(id))
        {
            if (p == null) return "changed";
            IntPtr handle = FindWindow(null, Title(id)), fg;
            if (handle == IntPtr.Zero)
            {
                if (cmd == Query || cmd == Wake || cmd == Stop)
                    return Foreground(p, IntPtr.Zero, out fg) ? "normal" : "other0";
                if (!Fresh(expires)) throw new TimeoutException();
                using (Process.Start(new ProcessStartInfo(typeof(FmScreen).Assembly.Location,
                    id + " " + expires.ToString(CultureInfo.InvariantCulture)) {
                    UseShellExecute = false, CreateNoWindow = true
                }))
                {
                    for (int n = 0; n < 60 && handle == IntPtr.Zero; n++)
                    {
                        Thread.Sleep(50);
                        handle = FindWindow(null, Title(id));
                    }
                }
            }
            IntPtr reply;
            if (handle == IntPtr.Zero || !Fresh(expires) || p.HasExited ||
                SendMessageTimeout(handle, RequestMessage, new IntPtr(cmd), new IntPtr(expires),
                    2, 1800, out reply) == IntPtr.Zero) throw new TimeoutException();
            int code = reply.ToInt32();
            if (code == Normal) return "normal";
            if (code >= Other && code <= Other + 10) return "other" + (code - Other);
            if (code >= Covered && code <= Covered + 10) return "black" + (code - Covered);
            if (code >= Waiting && code <= Waiting + 10) return "waiting" + (code - Waiting);
            throw new InvalidOperationException();
        }
    }

    readonly Process game;
    readonly Stopwatch idle = Stopwatch.StartNew(), lease = Stopwatch.StartNew();
    readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer();
    int minutes;
    uint lastInput;
    bool requested;
    FmScreen(Process game, string id)
    {
        this.game = game;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        BackColor = Color.Black;
        Text = Title(id);
        poll.Interval = 100;
        poll.Tick += delegate {
            UpdateCover(Query);
            if (!Visible && minutes == 0 && (requested || lease.ElapsedMilliseconds > 8000))
                Application.ExitThread();
        };
        poll.Start();
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return cp;
        }
    }

    // Unity and the MCP use game events. Observe only OS input changes and
    // XInput controls outside the dead zones. Never record keys or coordinates.
    bool Activity()
    {
        var info = new Input { size = 8 };
        if (!GetLastInputInfo(ref info)) return true;
        bool changed = lastInput != info.last;
        lastInput = info.last;
        for (uint i = 0; i < 4; i++)
        {
            Pad pad;
            if (XInputGetState(i, out pad) == 0 && pad.Active) return true;
        }
        return changed;
    }

    // Keep an already black AC-powered panel renderable for an on-demand
    // window capture. No stored power settings, input simulation or unlock.
    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);
    const uint Continuous = 0x80000000, SystemNeeded = 1, DisplayNeeded = 2;
    readonly bool liveInstalled = System.IO.File.Exists(System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FM27-Live", "FmLive.exe"));
    bool holding;
    void AllowViewing(bool covered)
    {
        bool needed = covered && liveInstalled &&
            SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
        if (needed == holding) return;
        if (SetThreadExecutionState(needed ? Continuous | SystemNeeded | DisplayNeeded : Continuous) != 0)
            holding = needed;
    }

    int UpdateCover(int cmd)
    {
        if (game.HasExited) { AllowViewing(false); Application.ExitThread(); return 0; }
        if (cmd == Stop || lease.ElapsedMilliseconds > LeaseMs) minutes = 0;
        if (cmd == 1 || cmd == 3 || cmd == 5 || cmd == 10)
        {
            if (minutes == 0) idle.Restart();
            minutes = cmd;
            lease.Restart();
        }
        IntPtr fg;
        bool foreground = Foreground(game, Handle, out fg);
        bool reset = Activity() || !foreground || cmd == Wake || cmd == Stop;
        if (reset) idle.Restart();
        bool cover = foreground && (cmd == Black || (!reset && (Visible ||
            (minutes > 0 && idle.ElapsedMilliseconds >= minutes * 60000))));
        if (cover)
        {
            var bounds = Screen.FromHandle(fg).Bounds;
            if (Bounds != bounds) Bounds = bounds;
            if (!Visible)
            {
                Show();
                SetCursor(IntPtr.Zero);
                Update();
            }
        }
        else if (Visible)
        {
            Hide();
            SetCursor(Cursors.Default.Handle);
        }
        AllowViewing(Visible && foreground);
        if (!foreground) return Other + minutes;
        if (Visible) return Covered + minutes;
        return minutes > 0 ? Waiting + minutes : Normal;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == RequestMessage)
        {
            if (Fresh(m.LParam.ToInt64())) {
                requested = true;
                m.Result = new IntPtr(UpdateCover(m.WParam.ToInt32()));
            }
            return;
        }
        if (m.Msg == 0x20 && Visible) { SetCursor(IntPtr.Zero); m.Result = new IntPtr(1); return; }
        if (m.Msg == 0x21 && Visible) { m.Result = new IntPtr(4); return; } // eat wake click
        base.WndProc(ref m);
    }

    [STAThread]
    static void Main(string[] args)
    {
        long expires;
        if (args.Length != 2 || !long.TryParse(args[1], out expires) || !Fresh(expires)) return;
        SetProcessDpiAwarenessContext(new IntPtr(-4)); // physical bounds at any desktop scale
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        using (var game = Target(args[0]))
        {
            if (game == null) return;
            bool created;
            using (var single = new Mutex(true, @"Local\FmScreen-" + args[0], out created))
            {
                if (!created) return;
                using (var form = new FmScreen(game, args[0]))
                {
                    var unused = form.Handle; // message target, initially hidden
                    try { Application.Run(); } finally { form.AllowViewing(false); }
                }
            }
        }
    }
}
