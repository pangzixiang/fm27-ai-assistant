// .NET Framework 4.8. One view belongs to one Steam process and one window.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

public static class FmLive
{
    const int NoFrames = 3;
    const string GamePath = @"C:\games\Steam\steamapps\common\Football Manager 27\fm.exe";
    const string EncoderHash = "ED8F66CB877087A96F5BBB40A2944F0E764F2AD8870D5CB647360D912E62BC07";
    static readonly string Root = Path.GetDirectoryName(typeof(FmLive).Assembly.Location);
    static readonly string Encoder = Path.Combine(Root, "ffmpeg.exe");
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
    [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr attr, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, byte[] info, int length);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static bool IsProfile(string action)
    {
        return action=="low" || action=="hd" || action=="full" || action=="smooth";
    }

    static bool Valid(string action, string instance, string view, long until)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return now <= until && until <= now + 30 &&
            Regex.IsMatch(instance, @"\A[1-9][0-9]{0,9}-[1-9][0-9]{0,18}\z") &&
            Regex.IsMatch(view, @"\A[0-9a-f]{32}\z") &&
            (IsProfile(action) || action=="keep" || action=="stop" || action=="check");
    }

    static string Prefix(string instance, string view)
    {
        return @"Local\FmLive-" + instance + "-" + view + "-";
    }

    // Only the Windows-MCP host can call this over the network. A keep never starts a process.
    public static string Request(string action, string instance, string view, long until)
    {
        if (!Valid(action,instance,view,until)) return "invalid";
        if (action=="check") {
            try {
                using (var game = Process.GetProcessById(int.Parse(instance.Split('-')[0])))
                    return Target(game,instance) ? WindowStatus(game,game.MainWindowHandle) : "gone";
            } catch { return "unavailable"; }
        }
        string prefix = Prefix(instance,view);
        if (action == "keep" || action == "stop") {
            EventWaitHandle signal;
            if (!EventWaitHandle.TryOpenExisting(prefix + action, out signal)) return "gone";
            using (signal) { return signal.Set() ? "ok" : "gone"; }
        }
        bool own;
        using (var ready = new EventWaitHandle(false,EventResetMode.ManualReset,prefix+"ready",out own)) {
            if (!own) return "busy";
            var info = new ProcessStartInfo(typeof(FmLive).Assembly.Location,
                action+" "+instance+" "+view+" "+until) {UseShellExecute=false,CreateNoWindow=true};
            using (var process = Process.Start(info)) {
                for (int i = 0; i < 90; ++i) {
                    if (ready.WaitOne(100)) return "ok";
                    if (process.HasExited) {
                        if (process.ExitCode==NoFrames) return "no-frames";
                        return process.ExitCode==2 ? "busy" : "unavailable";
                    }
                }
                Request("stop",instance,view,DateTimeOffset.UtcNow.ToUnixTimeSeconds()+5);
                return "no-frames";
            }
        }
    }

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

    [DllImport("wtsapi32.dll")]
    static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass,
        out IntPtr data, out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr data);

    // An inaccessible input desktop can also be UAC or a session transition.
    // Only tell the viewer to unlock when Windows confirms this session is locked.
    static string DesktopReason(int sessionId)
    {
        const int WTSSessionInfoEx = 25;
        IntPtr buffer;
        int bytes;
        if (!WTSQuerySessionInformationW(IntPtr.Zero,sessionId,WTSSessionInfoEx,out buffer,out bytes))
            return "desktop";
        try {
            // x64 WTSINFOEXW: Level at 0, aligned Level1 starts at 8.
            // Level1 contains SessionId, SessionState, then SessionFlags.
            if (IntPtr.Size==8 && bytes>=20 && Marshal.ReadInt32(buffer,0)==1 &&
                Marshal.ReadInt32(buffer,8)==sessionId && Marshal.ReadInt32(buffer,16)==0)
                return "locked";
            return "desktop";
        } finally { WTSFreeMemory(buffer); }
    }

    static string WindowStatus(Process game, IntPtr window)
    {
        if (game.HasExited) return "gone";
        IntPtr front = GetForegroundWindow();
        if (front==IntPtr.Zero) return DesktopReason(game.SessionId);
        IntPtr desktop = OpenInputDesktop(0,false,1);
        if (desktop==IntPtr.Zero) return DesktopReason(game.SessionId);
        CloseDesktop(desktop);
        int owner;
        if (window==IntPtr.Zero || GetWindowThreadProcessId(window,out owner)==0 ||
            owner!=game.Id) return "unavailable";
        if (IsIconic(window)) return "minimized";
        if (!IsWindowVisible(window) || (front!=window && front!=GetShellWindow() &&
            front!=FindWindow("Shell_TrayWnd",null) &&
            (GetWindowThreadProcessId(front,out owner)==0 || owner!=game.Id))) return "background";
        return "ok";
    }

    static bool Matches(Process game, IntPtr window)
    {
        return WindowStatus(game,window)=="ok";
    }

    static string Arguments(string action, IntPtr window, string view)
    {
        bool smooth = action == "smooth";
        bool full = action == "full";
        int width = (full || smooth) ? 1728 : action == "low" ? 960 : 1280;
        int height = width*5/8;
        int fps = smooth ? 60 : full ? 20 : action == "low" ? 15 : 24;
        int rate = smooth ? 8500 : full ? 5200 : action == "low" ? 1600 : 3200;
        // WGC can deliver adjacent game frames just under 16.7 ms apart.
        // Give capture headroom, then keep at most one frame per 1/60 s
        // timestamp. VFR drops collisions without filling gaps with repeats.
        int captureRate = smooth ? 2*fps : fps;
        string timing = smooth ? "vfr -enc_time_base 1:"+fps : "passthrough";
        var ip = Dns.GetHostAddresses("orangepi5-plus").Single(a=>a.AddressFamily==AddressFamily.InterNetwork);
        if (!ip.ToString().StartsWith("192.168.1.",StringComparison.Ordinal)) throw new InvalidOperationException();
        string secret = File.ReadAllText(Path.Combine(Root,"publish.key")).Trim();
        if (!Regex.IsMatch(secret,@"\A[0-9a-f]{40}\z")) throw new InvalidOperationException();
        // WGC delivers fewer frames on quiet screens. Limit the IDR interval
        // by elapsed time too, so joining a stream never depends on a full GOP of changes.
        return "-nostdin -loglevel quiet -nostats -stats_period 0.5 -progress pipe:1 -filter_complex "+
            "gfxcapture=hwnd="+window.ToInt64()+":capture_cursor=0:display_border=0:width="+width+
            ":height="+height+":resize_mode=scale_aspect:max_framerate="+captureRate+
            ",hwmap=derive_device=qsv,vpp_qsv=format=nv12"+
            // The 60 fps profile sends the whole 16:10 picture; object-fit
            // centers it on the web player without a GPU stack per frame.
            // Preserve the 1920x1080 padded stream for the original full profile.
            (full ? ",split[game][edge];[edge]vpp_qsv=w=96:h=1080:procamp=1:brightness=-100:contrast=0:saturation=0,"+
                    "split[l][r];[l][game][r]hstack_qsv=inputs=3" : "")+
            ",setpts=PTS-STARTPTS"+
            " -an -fps_mode "+timing+" -flush_packets 1 -c:v h264_qsv -preset veryfast -bf 0 -async_depth 1 -g "+fps+
            " -forced_idr 1 -force_key_frames expr:if(isnan(prev_forced_t),1,gte(t,prev_forced_t+1))"+
            " -b:v "+rate+"k -maxrate "+rate+"k -bufsize "+rate/2+"k -muxdelay 0 -muxpreload 0 -f mpegts "+
            "srt://"+ip+":18890?mode=caller&streamid=publish:fm_"+view+"&passphrase="+secret+
            "&pbkeylen=16&pkt_size=1316&latency=40000";
    }

    static bool Target(Process game, string instance)
    {
        return game.SessionId!=0 && game.SessionId==Process.GetCurrentProcess().SessionId &&
            String.Equals(game.MainModule.FileName,GamePath,StringComparison.OrdinalIgnoreCase) &&
            instance==game.Id+"-"+game.StartTime.ToUniversalTime().Ticks;
    }

    static int Watch(Process game, string action, string instance, string view, long until)
    {
        if (!Target(game,instance)) return 1;
        using (var sha = SHA256.Create())
        using (var file = File.OpenRead(Encoder))
            if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-","") != EncoderHash) return 1;
        var window = game.MainWindowHandle;
        if (!Matches(game,window)) return 1;
        var info = new ProcessStartInfo(Encoder,Arguments(action,window,view)) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,WorkingDirectory=Root
        };
        info.EnvironmentVariables.Remove("FFREPORT");
        string prefix = Prefix(instance,view);
        using (var stop = new EventWaitHandle(false,EventResetMode.ManualReset,prefix+"stop"))
        using (var keep = new EventWaitHandle(false,EventResetMode.AutoReset,prefix+"keep"))
        using (var ready = EventWaitHandle.OpenExisting(prefix+"ready"))
        using (var encoder = new Process { StartInfo=info }) {
            // KILL_ON_JOB_CLOSE on our own x64 child. The game is never assigned to this job.
            var job = CreateJobObject(IntPtr.Zero,null);
            if (job==IntPtr.Zero) return 1;
            try {
                var limits = new byte[144];
                BitConverter.GetBytes(0x2000).CopyTo(limits,16);
                if (!SetInformationJobObject(job,9,limits,limits.Length)) return 1;
                var elapsed = Stopwatch.StartNew();
                long frameTime=0,frames=0;
                encoder.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                    long n;
                    if (e.Data!=null && e.Data.StartsWith("frame=",StringComparison.Ordinal) &&
                        long.TryParse(e.Data.Substring(6),out n) && n>frames) {
                        frames=n;
                        if (n>1) Interlocked.Exchange(ref frameTime,elapsed.ElapsedMilliseconds);
                    }
                };
                if (!Valid(action,instance,view,until) || !Matches(game,window)) return 1;
                if (!encoder.Start()) return 1;
                if (!AssignProcessToJobObject(job,encoder.Handle)) {encoder.Kill();return 1;}
                encoder.BeginOutputReadLine();
                bool started=false;
                var lease=Stopwatch.StartNew();
                while (!encoder.HasExited && Matches(game,window) && !stop.WaitOne(250)) {
                    if (keep.WaitOne(0)) lease.Restart();
                    long last=Interlocked.Read(ref frameTime);
                    if (lease.ElapsedMilliseconds>20000) return 1;
                    if (elapsed.ElapsedMilliseconds-last>8000) return started ? 1 : NoFrames;
                    if (!started && last>0) {
                        // Only this viewer thread holds the request. A manual sleep or lock still wins.
                        SetThreadExecutionState(0x80000003);
                        ready.Set();
                        started=true;
                    }
                }
                return started ? 0 : 1;
            } finally { CloseHandle(job); SetThreadExecutionState(0x80000000); }
        }
    }

    static int Main(string[] args)
    {
        try {
            long until;
            if (args.Length!=4 || !long.TryParse(args[3],out until) ||
                !Valid(args[0],args[1],args[2],until) || !IsProfile(args[0])) return 1;
            bool own;
            using (var single = new Mutex(true,@"Local\FM27-Live",out own)) {
                if (!own) return 2;
                using (var game = Process.GetProcessById(int.Parse(args[1].Split('-')[0])))
                    return Watch(game,args[0],args[1],args[2],until);
            }
        } catch (Exception) {return 1;}
    }
}
