// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 127salva

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SalvaOPM
{
    /// <summary>Which laptop the firmware writes are validated for. On anything else the setup refuses to install and the
    /// app refuses to run.</summary>
    public static class Identity
    {
        public const string Board = "8E35", ModelPart = "16-ap0", ValidatedBios = "F.13";

        public static bool WritesAllowed(string model, string board)
        {
            return board == Board && model != null && model.IndexOf(ModelPart, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>This PC's model and board as Windows reports them (trimmed; null when unread). False when either cannot be
        /// read (WMI not ready at early logon). The app, --check and uninstall all ask this way.</summary>
        public static bool Read(out string model, out string board)
        {
            model = Preflight.Query(@"root\cimv2", "SELECT Model FROM Win32_ComputerSystem", "Model");
            board = Preflight.Query(@"root\cimv2", "SELECT Product FROM Win32_BaseBoard", "Product");
            if (model != null) model = model.Trim();
            if (board != null) board = board.Trim();
            return model != null && board != null;
        }

        public static string BiosWarning(string bios)
        {
            return bios == ValidatedBios ? null : string.IsNullOrEmpty(bios) ? "Unknown BIOS, not tested yet" : "New BIOS, not tested yet";   // the version is in the log ("identity: …, BIOS F.xx")
        }
    }

    /// <summary>What to do about each warning the panel can show (under its status circle): the "What to do" column of
    /// docs/troubleshooting.md, word for word (a self-check compares them). Null when there is no warning.</summary>
    public static class Hints
    {
        private static readonly string[][] Table = {
            new string[] { "Performance needs the charger", "Use the original charger, or one strong enough for this laptop." },
            new string[] { "not applied yet", "The laptop didn't answer; it tries again within a minute. If this stays, restart the PC." },
            new string[] { "Performance didn't start", "Back to Balanced. Try Performance again. If it keeps happening, close other tuning apps." },
            new string[] { "Couldn't check the power", "Performance keeps running. If it stays, restart the PC." },
            new string[] { "Another app took over", "Back to Balanced. Close other tuning apps. If OMEN Gaming Hub came back, run the setup → Update." },
            new string[] { "GPU setting not accepted", "Switch mode once." },
            new string[] { "not tested yet", "Salva OPM was tested on BIOS F.13 only. If a mode misbehaves, choose Balanced or uninstall." },
            new string[] { "Stopped after an error", "The laptop's own settings are in charge. Exit from the panel, then open Salva OPM again from the Start menu." } };

        public static int Count { get { return Table.Length; } }

        public static string For(string warning)
        {
            if (warning == null) return null;
            foreach (string[] row in Table) if (warning.IndexOf(row[0], StringComparison.Ordinal) >= 0) return row[1];
            return null;
        }
    }

    /// <summary>
    /// The one thread that does all hardware work (every WMI call takes 30–100 ms; on the UI thread a mode change froze the UI for
    /// about a second). Jobs run one at a time, in order, inside lock (gate); a job posted with the key of a
    /// job still waiting replaces it, so fast clicks collapse into the last choice and timer ticks never pile up.
    /// </summary>
    public sealed class HardwareThread : IDisposable
    {
        private readonly object _gate, _q = new object();
        private readonly Action<Exception> _onError;
        private readonly List<string> _order = new List<string>();
        private readonly Dictionary<string, Action> _jobs = new Dictionary<string, Action>();
        private readonly Thread _thread;
        private bool _stop;
        private int _waitKeys;

        /// <summary>onError runs on this thread, inside the gate (the fail safe).</summary>
        public HardwareThread(object gate, Action<Exception> onError)
        {
            _gate = gate;
            _onError = onError;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "SalvaOPM hardware";
            _thread.Start();
        }

        public void Post(string key, Action job)
        {
            lock (_q)
            {
                if (_stop) return;
                if (!_jobs.ContainsKey(key)) _order.Add(key);
                _jobs[key] = job;
                Monitor.Pulse(_q);
            }
        }

        /// <summary>Runs job after the waiting ones and blocks until it is done or timeoutMs passed (exit, log-off).</summary>
        public bool RunAndWait(Action job, int timeoutMs)
        {
            using (ManualResetEvent done = new ManualResetEvent(false))
            {
                // after a timeout the event is gone when the job ends: that is not an error (it would start the fail safe)
                Post("wait" + Interlocked.Increment(ref _waitKeys), delegate { try { job(); } finally { try { done.Set(); } catch (ObjectDisposedException) { } } });
                return done.WaitOne(timeoutMs);
            }
        }

        private void Loop()
        {
            while (true)
            {
                Action job;
                lock (_q)
                {
                    while (_order.Count == 0 && !_stop) Monitor.Wait(_q);
                    if (_order.Count == 0) return;
                    string key = _order[0];
                    _order.RemoveAt(0);
                    job = _jobs[key];
                    _jobs.Remove(key);
                }
                lock (_gate)
                {
                    try { job(); }
                    catch (Exception e) { try { if (_onError != null) _onError(e); } catch (Exception) { } }
                }
                Action after = AfterJob;
                if (after != null) try { after(); } catch (Exception) { }
            }
        }

        /// <summary>Runs on this thread after each job, outside the gate: a tray update that found the gate taken comes
        /// again here (after the fail safe no later job would bring it).</summary>
        public Action AfterJob;

        public void Dispose()
        {
            lock (_q) { _stop = true; Monitor.Pulse(_q); }
            _thread.Join(3000);
        }
    }

    /// <summary>
    /// The running app: tray icon and its panel (the app's only UI), the 5 s engine timer and power events.
    /// --demo runs all of it against the simulator (no hardware, no Windows setting, OGH left alone).
    /// </summary>
    public sealed class App : ApplicationContext
    {
        public readonly Engine Engine;
        /// <summary>All hardware work runs here; the tray's thread only posts jobs and reads what it can without waiting.</summary>
        public readonly HardwareThread Hw;
        /// <summary>A choice clicked but not applied yet: the panel shows it at once (null: none waiting).</summary>
        public Mode? PendingMode;
        private readonly IPowerSource _power;
        private readonly bool _demo;
        private readonly Logger _log;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private readonly TrayPanel _panel = new TrayPanel();
        private readonly System.Windows.Forms.Timer _tick = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _retry = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _goOn = new System.Windows.Forms.Timer { Interval = 60000 };
        private readonly PowerWatcher _watcher;
        private readonly FlapGuard _flap = new FlapGuard();
        private readonly SynchronizationContext _ui;
        private readonly string _flag;
        private int _bootDelay = 5000, _ticks;
        private DateTime _lastTickWall = DateTime.MinValue;
        private volatile bool _booted, _trayStale;   // _trayStale: a tray update found a job running (Hw.AfterJob repeats it)
        private bool _exiting, _idDone, _haltShown;
        private string _refused;   // set when this is not the validated laptop: the app shows why and exits

        public App(Engine engine, IPowerSource power, bool demo, Logger log)
        {
            Engine = engine;
            _power = power;
            _demo = demo;
            _log = log;
            _ui = new WindowsFormsSynchronizationContext();
            if (!_demo) Engine.KillOgh = delegate { Ogh.KillBackground(_log.Write); };
            // the engine changes on the hardware thread; the tray follows on its own thread
            Engine.Changed += delegate { OnUi(UpdateTray); };
            Hw = new HardwareThread(Engine, delegate(Exception e)
            {
                _log.Write("unhandled on the hardware thread: " + e);
                Engine.FailSafe(e.GetType().Name + ": " + e.Message);
                OnUi(delegate { PendingMode = null; UpdateTray(); });   // the failed job never cleared its clicked choice
            });
            Hw.AfterJob = delegate { if (_trayStale) { _trayStale = false; OnUi(UpdateTray); } };

            _tray.Icon = MakeIcon();
            _tray.Text = "Salva OPM";
            AllowTaskbarCreated(_tray);   // before the icon is added: at logon the taskbar may not be there yet
            _tray.Visible = true;
            // a left or right click on the icon opens the panel above it, or closes it
            _tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (_exiting || (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right)) return;
                UpdateTray();
                _panel.Toggle(Cursor.Position);
            };
            _panel.Choose = delegate(Mode m) { Choose(m); };
            _panel.ExitApp = delegate { Exit(); };

            _watcher = new PowerWatcher();
            _watcher.StatusChanged += delegate { OnPower(false); };
            _watcher.Resumed += delegate { OnPower(true); };
            SystemEvents.SessionEnding += OnSessionEnding;
            _goOn.Tick += delegate { _goOn.Stop(); GoOn(); };

            _tick.Interval = (int)Engine.TickMs;
            _tick.Tick += delegate
            {
                // Modern Standby sends no resume event to the app: a long gap between ticks means the PC was asleep
                DateTime wall = DateTime.UtcNow;
                if (_booted && _lastTickWall != DateTime.MinValue && (wall - _lastTickWall).TotalSeconds > 30)
                {
                    _log.Write("woke from standby (" + (int)(wall - _lastTickWall).TotalSeconds + " s without a tick)");
                    OnPower(true);
                }
                _lastTickWall = wall;
                if (_booted) Hw.Post("tick", delegate { Engine.Tick(Now()); });
                // WMI leaves a few handles per BIOS call until .NET cleans up; with so little allocation that can take long
                if (++_ticks % 60 == 0) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            };
            _retry.Tick += delegate { _retry.Stop(); if (!_booted) Boot(); else OnPower(false); };

            if (!_demo)
            {
                // a flag file that only a clean exit removes: finding it means the last session was killed or crashed
                _flag = Path.Combine(Settings.DefaultDirectory(), "running.flag");
                try { if (File.Exists(_flag)) _log.Write("previous session ended unexpectedly"); else File.WriteAllText(_flag, ""); } catch (Exception) { }
            }
            Boot();
            _tick.Start();
        }

        public long Now() { return _clock.ElapsedMilliseconds; }

        private void OnUi(Action a) { _ui.Post(delegate { a(); }, null); }

        /// <summary>False when the identity could not be read yet (WMI not ready at early logon). Another laptop sets _refused.</summary>
        private bool CheckIdentity()
        {
            string model, board;
            if (!Identity.Read(out model, out board)) return false;
            string bios = Preflight.Query(@"root\cimv2", "SELECT SMBIOSBIOSVersion FROM Win32_BIOS", "SMBIOSBIOSVersion");
            bios = bios == null ? "" : bios.Trim();
            _log.Write("identity: " + model + ", board " + board + ", BIOS " + bios);
            if (!Identity.WritesAllowed(model, board)) _refused = "This is not the HP OMEN 16-ap0 with board 8E35 (" + model + ", " + board + ").";
            Engine.BiosWarning = Identity.BiosWarning(bios);
            return true;
        }

        /// <summary>Start-up on the hardware thread; a failure is retried from the tray's thread with a growing delay. The
        /// identity comes first: until it is known to be this laptop, no firmware call is made.</summary>
        private void Boot()
        {
            bool last = _bootDelay > 80000;   // after this try, give up retrying
            Hw.Post("boot", delegate
            {
                if (!_demo && !_idDone) _idDone = CheckIdentity();
                if (!_demo && _refused == null && !_idDone && last) _refused = Unreadable;
                if (_refused != null) { OnUi(Refuse); return; }
                bool ok = MayWrite(_refused, _demo, _idDone);
                if (ok)
                {
                    if (!_demo) Ogh.KillBackground(_log.Write);   // only on this laptop, like every change the app makes
                    PowerSnapshot p = _power.Read();
                    Engine.SetPowerInputs(p.OnAc, p.BatteryDrain, p.BatteryPercent);
                    ok = Engine.Boot(p.PowerOk, Now());
                }
                if (ok || last) _booted = true;
                OnUi(delegate
                {
                    UpdateTray();
                    if (_booted) return;
                    _retry.Interval = _bootDelay;
                    _bootDelay *= 2;
                    _retry.Start();
                });
            });
        }

        /// <summary>Not the validated laptop: say why and end, without one firmware call (the setup refuses to install there).</summary>
        private void Refuse()
        {
            if (_exiting) return;
            _exiting = true;
            _tick.Stop();
            _retry.Stop();
            _log.Write("refused to run: " + _refused);
            MessageBox.Show(RefusalText(_refused), "Salva OPM", MessageBoxButtons.OK, MessageBoxIcon.Stop);
            ExitThread();
        }

        public const string Unreadable = "The laptop's identity could not be read.";

        /// <summary>The refusal box's text. "That laptop" only when the first line named it (another laptop).</summary>
        public static string RefusalText(string why)
        {
            return why + "\r\n\r\nSalva OPM only runs on " + (why == Unreadable ? "the HP OMEN 16-ap0 with board 8E35" : "that laptop")
                + " and will close now.";
        }

        private void OnPower(bool resumed)
        {
            if (!_booted || _exiting) return;   // after the exit writes nothing more is sent (GoOn applies the mode again)
            long now = Now();
            if (!resumed && !_flap.Allow(now)) { _retry.Interval = 30000; _retry.Start(); return; }
            Hw.Post(resumed ? "resume" : "power", delegate
            {
                PowerSnapshot p = _power.Read();   // the charger is read through WMI too
                Engine.SetPowerInputs(p.OnAc, p.BatteryDrain, p.BatteryPercent);
                if (resumed) Engine.Resume(p.PowerOk, Now()); else Engine.PowerChanged(p.PowerOk, Now());
                OnUi(UpdateTray);
            });
        }

        /// <summary>False (with a balloon) until start-up is done: the identity is not known yet, so nothing may be written.</summary>
        private bool ReadyForChoices()
        {
            if (_booted) return true;
            _tray.ShowBalloonTip(3000, "Salva OPM", "Starting up; try again in a moment.", ToolTipIcon.Info);
            return false;
        }

        public void Choose(Mode m)
        {
            if (_exiting || !ReadyForChoices()) return;   // signing out: the exit writes stay
            // shown at once; applied on the hardware thread, where fast clicks collapse into the last one
            PendingMode = m;
            UpdateTray();
            Hw.Post("mode", delegate
            {
                string error = Engine.Select(m, Now()) ? null : Engine.LastError;
                OnUi(delegate
                {
                    if (PendingMode == m) PendingMode = null;
                    if (error != null) _tray.ShowBalloonTip(4000, "Salva OPM", error, ToolTipIcon.Warning);
                    UpdateTray();
                });
            });
        }

        /// <summary>The tray panel follows the engine (on the tray's thread).</summary>
        private void UpdateTray()
        {
            if (_exiting) return;   // a late update from the exit job must not touch the disposed panel
            _trayStale = true;   // set before trying: the running job's AfterJob then sees it
            if (!Monitor.TryEnter(Engine))   // a job is running: AfterJob brings the update again; a clicked mode shows now
            {
                if (PendingMode.HasValue) { PanelState s = _panel.State; s.Shown = PendingMode.Value; _panel.State = s; }
                return;
            }
            _trayStale = false;
            try { UpdateTrayLocked(); }
            finally { Monitor.Exit(Engine); }
        }

        private void UpdateTrayLocked()
        {
            if (Engine.Halted && !_haltShown)
            {
                _haltShown = true;
                _tray.ShowBalloonTip(8000, "Salva OPM stopped", Engine.LastError, ToolTipIcon.Error);
            }
            _panel.State = StateOf(Engine, _booted, PendingMode);
        }

        /// <summary>What the panel shows: the chosen mode (or the one just clicked), the warning once start-up is done, "Eco
        /// (auto)" when the app chose Eco, Performance only on the charger.</summary>
        public static PanelState StateOf(Engine e, bool booted, Mode? pending)
        {
            PanelState s = new PanelState();
            s.Booted = booted;
            s.Fault = booted ? e.Fault : null;
            s.Halted = e.Halted;
            s.Shown = pending ?? e.Effective;
            s.AutoEco = e.Controller.AutoEco;
            s.PerformanceAllowed = e.Controller.PerformanceAllowed;
            return s;
        }

        private static readonly System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

        /// <summary>The hidden window behind a NotifyIcon: it receives the icon's messages and names the icon to the shell.</summary>
        private static NativeWindow TrayWindow(NotifyIcon icon) { return (NativeWindow)typeof(NotifyIcon).GetField("window", Hidden).GetValue(icon); }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr info);

        /// <summary>Lets Explorer's "TaskbarCreated" message reach the tray icon's window. When the taskbar starts (or starts
        /// again), it asks every app to add its icon again, and WinForms does; but the app runs elevated, and Windows blocks
        /// that message from the (non-elevated) taskbar. An icon added at logon before the taskbar was ready then never came
        /// back. True when allowed.</summary>
        public static bool AllowTaskbarCreated(NotifyIcon icon)
        {
            try
            {
                NativeWindow window = TrayWindow(icon);
                if (window.Handle == IntPtr.Zero) window.CreateHandle(new CreateParams());   // as WinForms would when the icon is shown
                return ChangeWindowMessageFilterEx(window.Handle, RegisterWindowMessage("TaskbarCreated"), 1, IntPtr.Zero);   // 1 = MSGFLT_ALLOW
            }
            catch (Exception) { return false; }
        }

        // ---------------- leaving ----------------

        private void CleanExitFlag()
        {
            try { if (_flag != null && File.Exists(_flag)) File.Delete(_flag); } catch (Exception) { }
        }

        /// <summary>Tray Exit and the session's end: the exit writes, once. Like every firmware call, only on a laptop known to be
        /// this one (an Exit during start-up, before the identity is read, writes nothing).</summary>
        private void Leave()
        {
            if (_exiting) return;
            _exiting = true;
            _tick.Stop();   // after the exit writes, no heartbeat may send anything
            _retry.Stop();
            Hw.RunAndWait(delegate { if (MayWrite(_refused, _demo, _idDone)) { try { Engine.Exit(); } catch (Exception) { } } }, 10000);
        }

        /// <summary>The one gate for the firmware (start-up and exit alike): only once the laptop is known to be this one,
        /// never on another (refused) or while its identity is unknown. The demo has no real firmware.</summary>
        public static bool MayWrite(string refused, bool demo, bool identityKnown)
        {
            return refused == null && (demo || identityKnown);
        }

        // On Windows' question whether the session may end (SessionEnding), not on SessionEnded: at a plain sign-out Windows
        // ends a tray app before its SessionEnded handler can do anything (seen 2026-11-24 21:18), while the exit on the
        // question ran at every shutdown tried. If the session is still there a minute later, it was cancelled: GoOn.
        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            if (_exiting) return;   // already leaving (tray Exit, another laptop): nothing to go back to
            Leave();
            CleanExitFlag();
            _goOn.Start();
        }

        /// <summary>The sign-out or shutdown was cancelled after the exit writes: back to work, the mode applied again.</summary>
        private void GoOn()
        {
            if (!_exiting) return;
            _log.Write("the session went on (sign-out or shutdown cancelled): back to work");
            _exiting = false;
            try { if (_flag != null) File.WriteAllText(_flag, ""); } catch (Exception) { }
            _tick.Start();
            if (_booted) OnPower(true); else Boot();   // the resume path applies the mode again
            UpdateTray();
        }

        public void Exit()
        {
            Leave();
            ExitThread();
        }

        protected override void ExitThreadCore()
        {
            SystemEvents.SessionEnding -= OnSessionEnding;
            _goOn.Stop();
            _goOn.Dispose();
            _tick.Stop();
            _retry.Stop();
            _tray.Visible = false;
            _tray.Dispose();
            _panel.Dispose();
            _watcher.Dispose();
            Hw.Dispose();   // after the exit job; nothing touches the hardware from here on
            Engine.Sensors.Dispose();
            CleanExitFlag();
            base.ExitThreadCore();
        }

        /// <summary>The logo: a lavender diamond, drawn at run time for the setup window and the tray (res\app.ico is only the exe's icon).</summary>
        public static Icon MakeIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    Th.Diamond(g, 16, 16, 14);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }
}
