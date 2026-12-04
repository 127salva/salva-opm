// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 127salva

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SalvaOPM
{
    /// <summary>
    /// Install and uninstall, all from this one exe (SalvaOPM-Setup.exe). Install: copies itself to
    /// Program Files\Salva OPM, registers the logon task, a Start-menu shortcut and an Apps entry, removes OMEN Gaming Hub
    /// and starts the app; no network. Uninstall puts the firmware back (profile 0x30 with fans by BIOS, concurrent TDP
    /// baseline, the GPU record read at first start), gives the HP service back its start mode and removes every file, key and task.
    /// </summary>
    public static class Setup
    {
        public const string TaskName = "SalvaOPM";
        public const string Version = "3.0.1";
        public const string Home = "https://github.com/127salva/salva-opm";
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SalvaOPM";

        /// <summary>HKLM in its 64-bit view, where the Apps entry lives.</summary>
        private static RegistryKey Hklm() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }

        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Salva OPM"); } }
        public static string InstalledExe { get { return Path.Combine(InstallDir, "SalvaOPM.exe"); } }
        private static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Salva OPM.lnk"); } }

        public static bool RunningInstalled()
        {
            return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The Apps entry goes during uninstall; the program folder only ~6 s after it (the running exe cannot delete
        /// itself), so the file alone said "installed" if the setup was reopened at once.</summary>
        public static bool IsInstalled()
        {
            return File.Exists(InstalledExe) && UninstallEntryExists();
        }

        /// <summary>The Apps entry (written at install, removed by uninstall); true when it cannot be read.</summary>
        private static bool UninstallEntryExists()
        {
            try
            {
                using (RegistryKey k = Hklm().OpenSubKey(UninstallKey))
                    return k != null;
            }
            catch (Exception) { return true; }
        }

        private static int Elevate(string arg)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, arg);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                using (Process p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
            }
            catch (Win32Exception) { return 1223; }   // the admin prompt was declined
        }

        /// <summary>The settings folder: administrators and SYSTEM write, ordinary users only read. Keeps an unprivileged
        /// process from editing what the elevated app loads (values are validated on load as well). A folder planted before
        /// install (a link, or one owned by a user, who could change its permissions back) is replaced.</summary>
        public static bool SecureDataDir()
        {
            try
            {
                string dir = Settings.DefaultDirectory();
                SecurityIdentifier admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                SecurityIdentifier system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                if (Directory.Exists(dir))
                {
                    DirectoryInfo di = new DirectoryInfo(dir);
                    IdentityReference owner = di.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
                    bool link = (di.Attributes & FileAttributes.ReparsePoint) != 0;
                    if (link) Directory.Delete(dir);   // removes the link itself, never its target
                    else if (!admins.Equals(owner) && !system.Equals(owner)) Directory.Delete(dir, true);
                }
                DirectorySecurity sec = new DirectorySecurity();
                sec.SetOwner(admins);
                sec.SetAccessRuleProtection(true, false);
                InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                sec.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, inh, PropagationFlags.None, AccessControlType.Allow));
                // created with its permissions in one call; a folder or link planted since the check above is refused, and
                // never given new permissions (on a link they would land on whatever it points to)
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir, sec);
                DirectoryInfo d = new DirectoryInfo(dir);
                IdentityReference o = d.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0 || (!admins.Equals(o) && !system.Equals(o))) return false;
                Directory.SetAccessControl(dir, sec);
                return true;
            }
            catch (Exception) { return false; }
        }

        public const int InsecureDataDir = 8;
        public const string InsecureMessage = "Not installed: C:\\ProgramData\\SalvaOPM could not be made administrators-only. Delete that folder and run the setup again.";

        // ---------------- install ----------------

        /// <summary>Returns 0 or an error code. quiet: no message boxes (the setup window reports).</summary>
        public static int Install(bool quiet)
        {
            if (!Program.IsAdmin())
            {
                // another laptop (or a missing part): say so before the admin prompt, and leave nothing on that PC. The
                // checks need no admin rights; the elevated run checks again, with the BIOS read too.
                string missing = Missing();
                if (missing != null) { LastResult = missing; if (!quiet) MessageBox.Show(missing, "Salva OPM"); return NotInstalled; }
                return Elevate(quiet ? "--install --quiet" : "--install");
            }
            // the elevated app loads its settings from this folder: never go on with one a user could still write to
            if (!SecureDataDir())
            {
                if (!quiet) MessageBox.Show(InsecureMessage, "Salva OPM");
                return InsecureDataDir;
            }
            Logger log = new Logger(Settings.DefaultDirectory());
            string notReady = Missing();
            if (notReady != null)
            {
                if (!quiet) MessageBox.Show(notReady, "Salva OPM");
                File.WriteAllText(ResultFile(), notReady);
                return NotInstalled;
            }
            try
            {
                StopRunning();
                bool fresh = !UninstallEntryExists();   // an update would find the HP service disabled by the first install
                // an uninstall that just ran deletes this folder ~6 s after it ended: let it finish, or it removes the new copy
                if (Directory.Exists(InstallDir) && !UninstallEntryExists() && !RunningInstalled())
                {
                    int waited = 0;
                    while (Directory.Exists(InstallDir) && waited < 10000) { Thread.Sleep(500); waited += 500; }
                    log.Write("install: waited " + waited / 1000.0 + " s for the previous uninstall to remove the old folder");
                }
                Directory.CreateDirectory(InstallDir);
                if (!RunningInstalled()) CopyWithRetry(Application.ExecutablePath, InstalledExe);
                RegisterTask();
                CreateShortcut();
                WriteUninstallEntry();
                Settings st = Settings.Load(Settings.DefaultDirectory());
                string serviceStart;
                bool oghGone = Ogh.Remove(log.Write, out serviceStart);
                if (fresh) st.OghServiceStart = serviceStart;   // what uninstall puts back
                if (!st.Save()) log.Write("install: state.txt could not be saved");
                Tasks.Run(TaskName);
                log.Write("installed " + Version);
                RefreshShellIcons();   // a new icon in the exe: the taskbar pin and the shortcut showed the old one from Windows' cache
                string msg = ResultMessage(oghGone);
                File.WriteAllText(ResultFile(), msg);
                if (!quiet) MessageBox.Show(msg, "Salva OPM");
                return 0;
            }
            catch (Exception e)
            {
                log.Write("install failed: " + e);
                File.WriteAllText(ResultFile(), "Install failed: " + e.Message);
                if (!quiet) MessageBox.Show("Install failed: " + e.Message, "Salva OPM");
                return 1;
            }
        }

        /// <summary>The install's result, for the setup window (in the list's place: a self-check keeps every variant inside it).</summary>
        public static string ResultMessage(bool oghGone)
        {
            return "Installed and running: click the diamond in the tray for the modes."
                + (oghGone ? " OMEN Gaming Hub is removed." : " OMEN Gaming Hub could not be removed completely: uninstall it in Settings > Apps.");
        }

        public const int NotInstalled = 2;

        /// <summary>The result of a check made without admin rights (the setup window shows it); null when there is none.</summary>
        public static string LastResult;

        /// <summary>The "Not installed" message when a prerequisite is missing (--check's rules), or null.</summary>
        private static string Missing()
        {
            StringWriter check = new StringWriter();
            return Preflight.Run(check, false) != 0 ? NotInstalledMessage(check.ToString()) : null;
        }

        /// <summary>"Not installed" with only what is missing (the --check report lists every item, the ones present too).</summary>
        public static string NotInstalledMessage(string report)
        {
            string msg = "Not installed. Missing:";
            foreach (string line in report.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (line.StartsWith("MISSING", StringComparison.Ordinal)) msg += "\r\n" + line.Substring(7).Trim();
            return msg;
        }

        /// <summary>Where an elevated install leaves its one-line result for the setup window: the administrators-only data
        /// folder (users read it), never the user's TEMP, where a planted link could redirect an elevated write.</summary>
        public static string ResultFile() { return Path.Combine(Settings.DefaultDirectory(), "setup-result.txt"); }

        /// <summary>Ends the running app (its task, then any other SalvaOPM process but this one). Ended on purpose, so its
        /// "still running" flag goes too.</summary>
        private static void StopRunning()
        {
            Tasks.Stop(TaskName);
            int me = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcessesByName("SalvaOPM"))
                using (p) { if (p.Id != me) { try { p.Kill(); p.WaitForExit(3000); } catch (Exception) { } } }
            try { File.Delete(Path.Combine(Settings.DefaultDirectory(), "running.flag")); } catch (Exception) { }
        }

        private static void CopyWithRetry(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Copy(from, to, true); return; }
                catch (IOException) { if (i >= 10) throw; Thread.Sleep(500); }
            }
        }

        private static void RegisterTask()
        {
            string user = WindowsIdentity.GetCurrent().Name;
            object svc = Tasks.Service();
            object folder = Tasks.Root(svc);
            object def = Tasks.Call(svc, "NewTask", 0);
            object reg = Tasks.Get(def, "RegistrationInfo");
            Tasks.Set(reg, "Description", "Salva OPM: Eco / Balanced / Performance for HP OMEN board 8E35.");
            Tasks.Set(reg, "Author", "Salva OPM");
            object principal = Tasks.Get(def, "Principal");
            Tasks.Set(principal, "UserId", user);
            Tasks.Set(principal, "LogonType", 3);   // interactive token
            Tasks.Set(principal, "RunLevel", 1);    // highest: the BIOS WMI calls need it
            object settings = Tasks.Get(def, "Settings");
            Tasks.Set(settings, "DisallowStartIfOnBatteries", false);
            Tasks.Set(settings, "StopIfGoingOnBatteries", false);
            Tasks.Set(settings, "ExecutionTimeLimit", "PT0S");
            Tasks.Set(settings, "MultipleInstances", 0);   // parallel: a second start sees the running one and ends
            Tasks.Set(settings, "Priority", 4);            // normal priority (without it 7: below normal CPU, I/O and memory)
            Tasks.Set(settings, "Enabled", true);
            object trigger = Tasks.Call(Tasks.Get(def, "Triggers"), "Create", 9);   // at logon
            Tasks.Set(trigger, "UserId", user);
            object action = Tasks.Call(Tasks.Get(def, "Actions"), "Create", 0);     // start a program
            Tasks.Set(action, "Path", InstalledExe);
            Tasks.Call(folder, "RegisterTaskDefinition", TaskName, def, 6, user, null, 3, null);   // create or update
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        /// <summary>Tells Windows that icons changed (SHCNE_ASSOCCHANGED), the usual installer step, so the shortcut and a taskbar
        /// pin pick up the exe's icon again instead of the cached one.</summary>
        private static void RefreshShellIcons()
        {
            try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch (Exception) { }
        }

        private static void CreateShortcut()
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            object lnk = Tasks.Call(shell, "CreateShortcut", Shortcut);
            Tasks.Set(lnk, "TargetPath", InstalledExe);
            Tasks.Set(lnk, "Arguments", "--show");
            Tasks.Set(lnk, "WorkingDirectory", InstallDir);
            Tasks.Set(lnk, "IconLocation", InstalledExe + ",0");
            Tasks.Set(lnk, "Description", "Salva OPM");
            Tasks.Call(lnk, "Save");
        }

        private static void WriteUninstallEntry()
        {
            using (RegistryKey k = Hklm().CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "Salva OPM");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "127salva");
                k.SetValue("URLInfoAbout", Home);                              // Settings > Apps: the app's page and where to get help
                k.SetValue("HelpLink", Home);   // the repo's page, not a doc inside it: docs may move
                k.SetValue("DisplayIcon", InstalledExe + ",0");
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + InstalledExe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + InstalledExe + "\" --uninstall --quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
            }
        }

        // ---------------- uninstall ----------------

        public const string UninstallQuestion = "Uninstall Salva OPM?\r\n\r\nThe firmware profile, the GPU and the Windows power mode go back to their defaults, and the app's files are removed.";
        public const string RemovedMessage = "Salva OPM was removed and everything it changed was put back. OMEN Gaming Hub is the one exception: install it from the Microsoft Store if you want it.";

        public static int Uninstall(bool quiet)
        {
            if (!Program.IsAdmin()) return Elevate(quiet ? "--uninstall --quiet" : "--uninstall");
            if (!quiet && MessageBox.Show(UninstallQuestion, "Salva OPM", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 1223;
            StopRunning();
            Settings saved = Settings.Load(Settings.DefaultDirectory());   // read before the folder may be replaced below
            // the log goes to the folder only when it is administrators-only; RemoveAll deletes the folder at the end
            Logger log = new Logger(SecureDataDir() ? Settings.DefaultDirectory() : InstallDir);
            RestoreFirmware(saved, log);
            PowerModes.SetBoth(new WindowsPowerMode(), Mode.Balanced);   // on both power sources
            RemoveAll(saved, log);
            if (!quiet) MessageBox.Show(RemovedMessage, "Salva OPM");
            DeleteInstallDirLater();   // last: the box above keeps this exe open (Settings > Apps runs it from the install folder)
            return 0;
        }

        /// <summary>Profile 0x30 with the firmware's own fan control, concurrent TDP baseline, the GPU record read at first start.
        /// Skipped only on a laptop positively identified as another one; when WMI cannot tell, the saved values (written by
        /// the app, which writes only on the validated laptop) are put back, since the GPU record never lapses by itself.</summary>
        private static void RestoreFirmware(Settings s, Logger log)
        {
            try
            {
                string model, board;
                if (Identity.Read(out model, out board) && !Identity.WritesAllowed(model, board))
                {
                    log.Write("uninstall: not the validated laptop (" + model + ", " + board + "); firmware left alone");
                    return;
                }
                Restore(new HpBios(new WmiFirmware(false)), s, log.Write);
            }
            catch (Exception e) { log.Write("uninstall restore: " + e.Message); }
        }

        /// <summary>The uninstall's writes: concurrent TDP back to its baseline (only under 0x04 does the firmware take it),
        /// then profile 0x30 with the firmware's own fan control, then the GPU record read at the app's first start.</summary>
        public static void Restore(HpBios b, Settings s, Action<string> log)
        {
            if (s.BaselineTdp >= 0) b.RestoreTdp(s.BaselineTdp);   // false = nothing to write, not a failure
            // & instead of &&: the GPU record is written even when the profile write failed
            bool ok = b.SetProfile(HpBios.ProfileBalanced) & (s.FactoryGpu == null || b.WriteGpu(s.FactoryGpu));
            log("uninstall: firmware back to profile 0x30 / fans by BIOS" + (s.FactoryGpu != null ? ", GPU " + BitConverter.ToString(s.FactoryGpu) : "")
                + (ok ? "" : " (a write failed)"));
        }

        private static void RemoveAll(Settings saved, Logger log)
        {
            Ogh.Restore(log.Write, saved.OghServiceStart);
            Tasks.Delete(TaskName);
            try { if (File.Exists(Shortcut)) File.Delete(Shortcut); } catch (Exception) { }
            try { Hklm().DeleteSubKeyTree(UninstallKey, false); } catch (Exception) { }
            try { Directory.Delete(Settings.DefaultDirectory(), true); } catch (Exception) { }
        }

        private static void DeleteInstallDirLater()
        {
            // a running exe cannot delete its own folder: a hidden cmd does it a few seconds after this process ends
            // full paths: an elevated process must never pick up a cmd.exe or ping.exe planted next to the setup
            string sys = Environment.SystemDirectory;
            // cmd /c drops the first and the last quote of a line that starts with one, so the whole line gets one more
            // pair (without it the folder stayed behind)
            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(sys, "cmd.exe"),
                "/d /c \"\"" + Path.Combine(sys, "PING.EXE") + "\" -n 6 127.0.0.1 >nul & rmdir /s /q \"" + InstallDir + "\"\"");
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.WorkingDirectory = sys;
            try { Process.Start(psi); } catch (Exception) { }
        }
    }

    /// <summary>The window of SalvaOPM-Setup.exe: what will happen, then Install, or Update and Uninstall when already installed.</summary>
    public sealed class SetupForm : Form
    {
        private readonly CardButton _go = new CardButton { Primary = true };   // the main button, like the panel's chosen mode
        private readonly CardButton _remove = new CardButton();
        private string _status = "";
        private bool _done;

        // the layout (96-DPI units): a 20 px edge, 24 px under the header, the buttons 16 px apart; the list of what the setup
        // does (once a button was clicked, its progress and then its result in the list's place); the buttons
        public const int Edge = 20, Gap = 16, WindowW = 500, ContentW = WindowW - 2 * Edge, HalfW = (ContentW - Gap) / 2;
        private const int Row = 26, ButtonH = 44;
        public const int HeaderMid = Edge + 16, ListTop = HeaderMid + 16 + 24, ButtonsTop = ListTop + 4 * Row + 20;

        /// <summary>Where the progress and the result are written: the list's place, above the buttons.</summary>
        public static Rectangle StatusBox { get { return new Rectangle(Th.D(Edge), Th.D(ListTop), Th.D(ContentW), Th.D(4 * Row)); } }

        public SetupForm()
        {
            Text = "Salva OPM setup";
            Icon = App.MakeIcon();
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Th.Bg;
            ClientSize = new Size(Th.D(WindowW), Th.D(ButtonsTop + ButtonH + Edge));
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            bool installed = Setup.IsInstalled();
            _go.Text = installed ? "Update" : "Install";
            _remove.Text = "Uninstall";
            _go.SetBounds(Th.D(Edge), Th.D(ButtonsTop), Th.D(installed ? HalfW : ContentW), Th.D(ButtonH));
            _remove.SetBounds(Th.D(Edge + HalfW + Gap), Th.D(ButtonsTop), Th.D(HalfW), Th.D(ButtonH));
            _remove.Visible = installed;
            _go.Click += delegate { if (_done) Close(); else Work(true); };
            _remove.Click += delegate
            {
                if (MessageBox.Show(Setup.UninstallQuestion, "Salva OPM", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) Work(false);
            };
            Controls.Add(_go);
            Controls.Add(_remove);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Th.DarkTitleBar(Handle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Th.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Th.Header(g, Edge, HeaderMid);   // the window's header: the logo and the name on one centre line
            if (_status.Length > 0)
            {
                // once a button was clicked, its progress and then its result take the list's place
                TextRenderer.DrawText(g, Th.Sp(_status, Th.Small), Th.Small, StatusBox, _done ? Th.Ok : Th.Sub, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                return;
            }
            int y = Th.D(ListTop);
            foreach (string line in new string[] {
                "Installs to C:\\Program Files\\Salva OPM and starts at logon",
                "Removes OMEN Gaming Hub; keyboard RGB stays as it is now",
                "Lives in the tray: click the diamond for the modes",
                "Open this setup again to update or uninstall" })
            {
                using (SolidBrush b = new SolidBrush(Th.Accent)) g.FillEllipse(b, Th.D(Edge + 2), y + Th.D(7), Th.D(6), Th.D(6));
                Th.Text(g, line, Th.Small, Th.TextHi, Th.D(Edge + 18), y);
                y += Th.D(Row);
            }
        }

        /// <summary>Runs the install or the uninstall elevated (one admin prompt) and shows its result.</summary>
        private void Work(bool install)
        {
            _go.Enabled = _remove.Enabled = false;
            _status = (install ? "Installing" : "Uninstalling") + "… (approve the admin prompt)";
            Invalidate();
            DateTime started = DateTime.UtcNow.AddSeconds(-2);
            Thread t = new Thread(delegate()
            {
                int rc = install ? Setup.Install(true) : Setup.Uninstall(true);
                string msg = rc == 1223 ? "The admin prompt was declined; nothing was changed."
                    : install && rc == Setup.InsecureDataDir ? Setup.InsecureMessage
                    : install ? "Install finished with code " + rc + "." : rc == 0 ? Setup.RemovedMessage : "Uninstall finished with code " + rc + ".";
                try
                {
                    string f = Setup.ResultFile();   // only this run's result (the file is not ours to delete: administrators-only folder)
                    if (install && rc != 1223 && File.Exists(f) && File.GetLastWriteTimeUtc(f) >= started) msg = File.ReadAllText(f);
                    else if (install && rc == Setup.NotInstalled && Setup.LastResult != null) msg = Setup.LastResult;   // refused before the admin prompt
                }
                catch (Exception) { }
                BeginInvoke((MethodInvoker)delegate
                {
                    _status = msg;
                    _done = rc == 0;
                    _go.Text = _done ? "Close" : install ? "Try again" : "Update";
                    _go.Width = Th.D(_done || !_remove.Visible ? ContentW : HalfW);
                    if (_done) _remove.Visible = false;
                    _go.Enabled = _remove.Enabled = true;
                    Invalidate();
                });
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
