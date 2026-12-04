// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 127salva

using System;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

// what the file's Properties show (Details): the name and Setup.Version, so the version is written in one place
[assembly: System.Reflection.AssemblyTitle("Salva OPM")]
[assembly: System.Reflection.AssemblyProduct("Salva OPM")]
[assembly: System.Reflection.AssemblyCompany("127salva")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (C) 2026 127salva")]
[assembly: System.Reflection.AssemblyVersion(SalvaOPM.Setup.Version)]
[assembly: System.Reflection.AssemblyFileVersion(SalvaOPM.Setup.Version)]
[assembly: System.Reflection.AssemblyInformationalVersion(SalvaOPM.Setup.Version)]

namespace SalvaOPM
{
    /// <summary>
    /// SalvaOPM.exe is the installer, the app and its tools in one file.
    ///   (no arguments)        from Program Files: the app (started at logon by the "SalvaOPM" task, elevated);
    ///                         from anywhere else: the setup window
    ///   --show                start the app through its task when it is not running (the Start-menu shortcut; the name
    ///                         is kept for shortcuts made by older setups)
    ///   --install / --uninstall   install or remove everything (asks for admin once)
    ///   --check               what this Windows has / lacks (no writes)
    ///   --read                every allow-listed read (admin; writes refused)
    ///   --dry-run [minutes]   live readings and what the app WOULD do; writes refused (admin)
    ///   --selftest            built-in checks (pure logic + simulator scenarios)
    ///   --demo                the app against the simulator: no hardware, no admin, no Windows setting touched
    /// </summary>
    public static class Program
    {
        [DllImport("kernel32.dll")] private static extern bool AttachConsole(int processId);
        [DllImport("kernel32.dll")] private static extern bool SetDefaultDllDirectories(uint flags);
        private const uint LoadLibrarySearchSystem32 = 0x800;

        /// <summary>Exists while the app runs in this Windows session (the Start-menu entry asks it).</summary>
        public const string RunningEventName = @"Local\SalvaOPM.Running";

        public static bool IsAdmin() { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }

        private static void Console_() { AttachConsole(-1); Console.WriteLine(); }

        [STAThread]
        public static int Main(string[] args)
        {
            // the setup runs elevated from Downloads: DLLs loaded from here on come from System32, never from beside the exe
            try { SetDefaultDllDirectories(LoadLibrarySearchSystem32); } catch (Exception) { }
            string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            switch (cmd)
            {
                case "--selftest": Console_(); return SelfCheck.Run();
                case "--check": Console_(); return Preflight.Run(Console.Out, true);
                case "--read": Console_(); return Tools.ReadAll(Console.Out);
                case "--dry-run":
                    {
                        Console_();
                        int minutes, n;
                        minutes = args.Length > 1 && int.TryParse(args[1], out n) && n > 0 ? n : 5;   // a bad value keeps the default
                        return Tools.DryRun(Console.Out, minutes);
                    }
                case "--install": return Setup.Install(args.Length > 1 && args[1] == "--quiet");
                case "--uninstall": return Setup.Uninstall(args.Length > 1 && args[1] == "--quiet");
                case "--show": return Start();
                case "--demo": return RunApp(true);
                case "":
                    if (Setup.RunningInstalled()) return IsAdmin() ? RunApp(false) : Start();
                    UiInit();
                    Application.Run(new SetupForm());
                    return 0;
                default:
                    Console_();
                    Console.WriteLine("usage: SalvaOPM.exe [--show | --install | --uninstall | --check | --read | --dry-run [minutes] | --selftest | --demo]");
                    return 2;
            }
        }

        public static void UiInit()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Th.Init(Th.ScaleAt(Cursor.Position));   // the setup window opens on the screen with the mouse
        }

        /// <summary>Starts the app through its task when it is not running; nothing more (no panel: the owner only wants it
        /// running again).</summary>
        private static int Start()
        {
            if (Running()) return 0;
            if (IsAdmin() && Setup.RunningInstalled()) return RunApp(false);
            Tasks.RunAsUser(Setup.TaskName);
            for (int i = 0; i < 40; i++) { Thread.Sleep(250); if (Running()) return 0; }
            return 1;
        }

        private static bool Running()
        {
            try { using (EventWaitHandle h = EventWaitHandle.OpenExisting(RunningEventName, EventWaitHandleRights.Synchronize)) return true; }
            catch (Exception) { return false; }
        }

        private static EventWaitHandle CreateRunningEvent()
        {
            EventWaitHandleSecurity sec = new EventWaitHandleSecurity();
            sec.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                EventWaitHandleRights.Synchronize, AccessControlType.Allow));
            bool created;
            return new EventWaitHandle(false, EventResetMode.ManualReset, RunningEventName, out created, sec);
        }

        public const string UnsafeDataDir = "Salva OPM did not start: C:\\ProgramData\\SalvaOPM could not be made administrators-only. Delete that folder, then run the setup → Update.";

        private static int RunApp(bool demo)
        {
            bool created;
            Mutex single;
            // one copy per PC: two copies in two Windows sessions would both write to the firmware
            try { single = new Mutex(true, demo ? @"Local\SalvaOPM.Demo" : @"Global\SalvaOPM", out created); }
            catch (UnauthorizedAccessException) { single = null; created = false; }
            using (single)
            {
                if (!created)
                {
                    if (!demo && !Running())
                        MessageBox.Show("Salva OPM is already running for another Windows user. Only one copy can control the power modes.", "Salva OPM");
                    return 0;
                }
                if (!demo && !IsAdmin())
                {
                    MessageBox.Show("Salva OPM needs administrator rights to talk to the BIOS. Install it with SalvaOPM-Setup.exe; it then starts by itself at logon.", "Salva OPM");
                    return 1;
                }
                // at once, before the slow start (the GPU lookup may wait 10 s for WMI): a Start-menu click meanwhile must see
                // this copy running, not start another that finds the lock taken
                EventWaitHandle running = demo ? null : CreateRunningEvent();
                UiInit();
                string dir = demo ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "demo-state") : Settings.DefaultDirectory();
                // the elevated app writes its log and state there: never into a folder a user could point elsewhere
                if (!demo && !Setup.SecureDataDir())
                {
                    if (running != null) running.Dispose();
                    MessageBox.Show(UnsafeDataDir, "Salva OPM");
                    return Setup.InsecureDataDir;
                }
                Logger log = new Logger(dir);
                System.Diagnostics.Stopwatch since = System.Diagnostics.Stopwatch.StartNew();
                IFirmware fw = demo ? (IFirmware)new SimFirmware { KeepLog = false, Clock = delegate { return since.ElapsedMilliseconds; } } : new WmiFirmware(false);
                HpBios bios = new HpBios(fw);
                Settings settings = Settings.Load(dir);
                IPowerModeSetter win = demo ? (IPowerModeSetter)new NullPowerMode() : new WindowsPowerMode();
                IPowerSource power = demo ? (IPowerSource)new SimPowerSource() : new SystemPowerSource(bios);
                ISensors sensors = demo ? (ISensors)new SimSensors() : new SystemSensors();
                Engine engine = new Engine(bios, settings, win, sensors, new GovernorConfig(), log.Write);
                // errors on the tray's thread. The tray never touches the firmware (that is the hardware thread's work, with
                // its own fail safe), so once the app runs, a panel error is logged and the app keeps going: on 2026-11-20 a
                // drawing error stopped all control. Before the app exists: the fail safe.
                int errors = 0;
                App app = null;
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    if (++errors <= 5) log.Write((app != null ? "panel error: " : "unhandled: ") + e.Exception);
                    if (app != null) return;
                    lock (engine) engine.FailSafe(e.Exception.GetType().Name + ": " + e.Exception.Message);
                };
                // other threads: the process ends; the firmware drops the host state by itself within ~2 minutes
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { log.Write("fatal: " + e.ExceptionObject); };
                app = new App(engine, power, demo, log);
                Application.Run(app);
                if (running != null) running.Dispose();
                return 0;
            }
        }
    }

    /// <summary>Append-only log next to state.txt (events only, never per tick); rotated at 256 KB.</summary>
    public sealed class Logger
    {
        public readonly string Path;
        private readonly object _sync = new object();
        public Logger(string dir) { Path = System.IO.Path.Combine(dir, "log.txt"); }
        public void Write(string line)
        {
            lock (_sync)
            {
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
                    FileInfo fi = new FileInfo(Path);
                    if (fi.Exists && fi.Length > 256 * 1024) { string old = Path + ".old"; if (File.Exists(old)) File.Delete(old); File.Move(Path, old); }
                    File.AppendAllText(Path, DateTime.Now.ToString("s") + " " + line + "\r\n");
                }
                catch (Exception) { }
            }
        }
    }

    /// <summary>--check: names exactly what is missing; changes nothing. Its BIOS probe is a type-42 read.</summary>
    public static class Preflight
    {
        private static int _fail;

        private static void Item(TextWriter o, bool ok, string what)
        {
            if (!ok) _fail++;
            o.WriteLine((ok ? "OK       " : "MISSING  ") + what);
        }

        /// <summary>First row's property as text ("" when empty); null when the query failed or found nothing.</summary>
        public static string Query(string ns, string wql, string prop)
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(new ManagementScope(ns), new ObjectQuery(wql), WmiFirmware.Bounded()))
                    foreach (ManagementObject m in s.Get()) { object v = m[prop]; return v == null ? "" : v.ToString(); }
            }
            catch (Exception) { }
            return null;
        }

        public static int Run(TextWriter o, bool verbose)
        {
            _fail = 0;
            Item(o, Environment.Is64BitOperatingSystem, "64-bit Windows");
            string wmi = Query(@"root\cimv2", "SELECT State FROM Win32_Service WHERE Name='Winmgmt'", "State");
            Item(o, wmi == "Running", "WMI service (Winmgmt) running" + (wmi == null ? " - WMI not reachable" : ""));
            string sch = Query(@"root\cimv2", "SELECT State FROM Win32_Service WHERE Name='Schedule'", "State");
            Item(o, sch == "Running", "Task Scheduler service (Schedule) running");
            // the same rule the app uses at start: on another laptop the setup refuses to install and the app refuses to run
            string model, board;
            bool laptop = Identity.Read(out model, out board) && Identity.WritesAllowed(model, board);
            Item(o, laptop, "OMEN 16-ap0 with board 8E35 (found: " + (model ?? "unknown") + ", " + (board ?? "unknown") + ")");
            string mapper = Query(@"root\cimv2", "SELECT Status FROM Win32_PnPEntity WHERE DeviceID LIKE 'ACPI\\\\PNP0C14%'", "Status");
            Item(o, mapper == "OK", "Windows ACPI-WMI mapper device (ACPI\\PNP0C14)");
            bool cls = false;
            try { using (ManagementClass c = new ManagementClass(@"root\wmi:hpqBIntM")) { c.Get(); cls = true; } } catch (Exception) { }
            Item(o, cls, "HP BIOS WMI interface (root\\wmi hpqBIntM)");
            if (Program.IsAdmin() && laptop)   // no firmware call on another laptop, not even a read
                Item(o, cls && new HpBios(new WmiFirmware(true)).ReadPower() != null, "BIOS answers a read-only call (type 42)");
            else if (verbose) o.WriteLine(laptop ? "INFO     not elevated: the BIOS read test is skipped (the installed app runs elevated)"
                : "INFO     not the validated laptop: the BIOS read test is skipped");
            if (verbose)
            {
                o.WriteLine((File.Exists(Path.Combine(Environment.SystemDirectory, "nvml.dll")) ? "OK       NVIDIA nvml.dll (GPU load)" : "INFO     no nvml.dll: the GPU load counts as busy"));
                o.WriteLine(_fail == 0 ? "All prerequisites present." : _fail + " prerequisite(s) missing.");
            }
            return _fail;
        }
    }

    /// <summary>--read and --dry-run: firmware access is read-only (WmiFirmware refuses every write type before sending).</summary>
    public static class Tools
    {
        /// <summary>Like the app and the setup: no firmware call, not even a read, until this is known to be the validated laptop.</summary>
        private static bool Allowed(TextWriter o)
        {
            if (!Program.IsAdmin()) { o.WriteLine("Run from an elevated PowerShell (administrator)."); return false; }
            string model, board;
            if (Identity.Read(out model, out board) && Identity.WritesAllowed(model, board)) return true;
            o.WriteLine("Not the HP OMEN 16-ap0 with board 8E35 (found: " + (model ?? "unknown") + ", " + (board ?? "unknown") + "): nothing was read.");
            return false;
        }

        public static int ReadAll(TextWriter o)
        {
            if (!Allowed(o)) return 1;
            HpBios b = new HpBios(new WmiFirmware(true));
            int bad = 0;
            PowerData p = b.ReadPower(); if (p == null) bad++;
            o.WriteLine("power data (type 42)     : " + (p == null ? "FAILED" : string.Format("PL1 {0}  PL2 {1}  PL4 {2}  concurrent TDP {3}", p.Pl1, p.Pl2, p.Pl4, p.Tdp)));
            byte[] g = b.ReadGpu(); if (g == null) bad++;
            o.WriteLine("GPU record (type 33)     : " + (g == null ? "FAILED" : string.Format("cTGP {0}  PPAB {1}  dState {2}  GPS {3}  ({4})", g[0], g[1], g[2], g[3], Engine.GpuName(g))));
            for (int i = 0; i < 4; i++) { int s = b.ReadSensor(i); if (s < 0) bad++; o.WriteLine("sensor " + i + " (type 35)      : " + (s < 0 ? "FAILED" : s + " C")); }
            int t = b.ReadThrottling(); if (t < 0) bad++;
            o.WriteLine("throttling (type 53)     : " + (t < 0 ? "FAILED" : t == 1 ? "yes" : "no"));
            byte[] c = b.ReadCharger(); if (c == null) bad++;
            o.WriteLine("charger (cmd 1 type 15)  : " + (c == null ? "FAILED" : BitConverter.ToString(c) + (ChargerRule.IsWeak(c) ? "  -> weak (would count as unplugged)" : "  -> normal")));
            using (SystemSensors s = new SystemSensors())
            {
                s.Poll();
                o.WriteLine("GPU load (NVML)          : " + (double.IsNaN(s.GpuLoad) ? "-- (" + s.GpuStatus + ")" : s.GpuLoad + " % (" + s.GpuStatus + ")"));
            }
            o.WriteLine(bad == 0 ? "All reads OK. Nothing was written." : bad + " read(s) failed. Nothing was written.");
            return bad;
        }

        public static int DryRun(TextWriter o, int minutes)
        {
            if (!Allowed(o)) return 1;
            HpBios b = new HpBios(new WmiFirmware(true));
            SystemPowerSource src = new SystemPowerSource(b);
            GovernorConfig cfg = new GovernorConfig();
            GovernorState st = Governor.NewState(cfg, HpBios.GpuMax[3], true);
            int ir = 35;
            bool irOk = true;
            o.WriteLine("Dry run for " + minutes + " min: live readings and the Performance governor; nothing is written. Ctrl+C to stop.");
            using (SystemSensors s = new SystemSensors())
            {
                DateTime end = DateTime.Now.AddMinutes(minutes);
                while (DateTime.Now < end)
                {
                    s.Poll();
                    PowerSnapshot ps = src.Read();
                    if (st.Tick % cfg.IrCycleTicks == 0) { int v = b.ReadSensor(0); irOk = v >= 0; ir = Engine.ChassisOrHot(v, cfg); }
                    PowerData p = b.ReadPower();
                    int thr = b.ReadThrottling();
                    GovernorOutput r = Governor.Step(cfg, st, Engine.GovernorInputs(ps.OnAc, ps.BatteryDrain, Engine.BatteryShare(ps.BatteryPercent), s.GpuLoad, ir, thr));
                    o.WriteLine(string.Format("{0:HH:mm:ss}  GPU load {1}  chassis {2}  throttling {3}  live PL {4} TDP {5}  ->  Performance PL {6} GPS {7}",
                        DateTime.Now, Fmt(s.GpuLoad), irOk ? ir.ToString() : "? (counted as hot)", thr == 1 ? "yes" : thr == 0 ? "no" : "?",
                        p == null ? "?" : p.Pl1 + "/" + p.Pl2, p == null ? "?" : p.Tdp.ToString(), r.Pl1, r.Gps));
                    Thread.Sleep((int)Engine.TickMs);
                }
            }
            return 0;
        }

        private static string Fmt(double v) { return double.IsNaN(v) ? "--" : v.ToString("0"); }
    }
}
