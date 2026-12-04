// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 127salva

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace SalvaOPM
{
    /// <summary>Entry point of out\selftest.exe (build.cmd selftest). The app runs the same checks with --selftest.</summary>
    public static class SelfCheckMain
    {
        public static int Main() { return SelfCheck.Run(); }
    }

    /// <summary>Assert-based self-check: pure rules, the allow-list, the simulator and end-to-end scenarios of the Engine
    /// against the simulator. No hardware is touched. Returns the number of failures.</summary>
    public static class SelfCheck
    {
        private static int _pass, _fail, _dirN;

        private static void Check(bool ok, string name)
        {
            if (ok) _pass++;
            else { _fail++; Console.WriteLine("FAIL  " + name); }
        }

        private static bool Throws(Action a)
        {
            try { a(); return false; }
            catch (Exception) { return true; }
        }

        private static GovernorInput Inp(bool ac, bool drain, double batt, int gpu, int ir, bool thr)
        {
            GovernorInput i = new GovernorInput();
            i.OnAc = ac; i.BatteryDrain = drain; i.BatteryPercent = batt; i.GpuUsage = gpu; i.IrTemp = ir; i.Throttling = thr;
            return i;
        }

        private static GovernorOutput Run(GovernorConfig c, GovernorState s, GovernorInput i, int steps)
        {
            GovernorOutput o = new GovernorOutput();
            for (int k = 0; k < steps; k++) o = Governor.Step(c, s, i);
            return o;
        }

        /// <summary>A left or right press at one point and release at another, as a window gets them from Windows.</summary>
        private static void Press(System.Windows.Forms.Control c, System.Windows.Forms.MouseButtons b, System.Drawing.Point down, System.Drawing.Point up)
        {
            System.Reflection.BindingFlags f = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(System.Windows.Forms.Control).GetMethod("OnMouseMove", f).Invoke(c, new object[] { new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.None, 0, down.X, down.Y, 0) });
            typeof(System.Windows.Forms.Control).GetMethod("OnMouseDown", f).Invoke(c, new object[] { new System.Windows.Forms.MouseEventArgs(b, 1, down.X, down.Y, 0) });
            typeof(System.Windows.Forms.Control).GetMethod("OnMouseMove", f).Invoke(c, new object[] { new System.Windows.Forms.MouseEventArgs(b, 0, up.X, up.Y, 0) });
            typeof(System.Windows.Forms.Control).GetMethod("OnMouseUp", f).Invoke(c, new object[] { new System.Windows.Forms.MouseEventArgs(b, 1, up.X, up.Y, 0) });
        }

        private static string NewDir()
        {
            // the user's TEMP, not beside the exe: --selftest also runs from Program Files, which is read-only
            string d = Path.Combine(Path.Combine(Path.GetTempPath(), "SalvaOPM-selftest"), (++_dirN).ToString());
            if (Directory.Exists(d)) Directory.Delete(d, true);
            Directory.CreateDirectory(d);
            return d;
        }

        // ---- the panel and setup checks: drawn without showing them (OnPaint and the other WinForms handlers by reflection)
        private static readonly System.Reflection.BindingFlags NonPublic = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

        /// <summary>The whole app as --demo runs it (simulator, its own folder), driven by reflection without a message loop:
        /// once the session's end has made the exit writes, a mode click, a power event and a tick send nothing more. The
        /// tray icon shows for a moment.</summary>
        private static void AppExitCheck()
        {
            SimFirmware sim = new SimFirmware();
            string dir = NewDir();
            Engine e = new Engine(new HpBios(sim), Settings.Load(dir), new NullPowerMode(), new SimSensors(), new GovernorConfig(), null);
            App app = new App(e, new SimPowerSource(), true, new Logger(dir));
            try
            {
                System.Reflection.FieldInfo booted = typeof(App).GetField("_booted", NonPublic);
                for (int i = 0; i < 100 && !(bool)booted.GetValue(app); i++) System.Threading.Thread.Sleep(50);
                app.Hw.RunAndWait(delegate { }, 5000);   // the start-up job has run
                int before = sim.Log.Count;
                typeof(App).GetMethod("OnSessionEnding", NonPublic).Invoke(app, new object[] { null, null });
                int mark = sim.Log.Count;
                app.Choose(Mode.Eco);
                typeof(App).GetMethod("OnPower", NonPublic).Invoke(app, new object[] { true });   // a resume applies the mode again
                app.Hw.RunAndWait(delegate { }, 5000);   // every job posted above has run
                bool ticking = ((System.Windows.Forms.Timer)typeof(App).GetField("_tick", NonPublic).GetValue(app)).Enabled;
                Check((bool)booted.GetValue(app) && Writes(sim.Log, before) > 0 && Writes(sim.Log, mark) == 0 && !ticking,
                    "app: after the session's end made the exit writes, a mode click and a power event send nothing, and the tick is stopped");
            }
            finally { app.Exit(); }
        }

        /// <summary>A control as it paints itself at w x h (its OnPaint, without a window). The caller disposes the picture.</summary>
        private static System.Drawing.Bitmap Painted(System.Windows.Forms.Control c, int w, int h)
        {
            System.Drawing.Bitmap b = new System.Drawing.Bitmap(w, h);
            c.Size = new System.Drawing.Size(w, h);
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
                typeof(System.Windows.Forms.Control).GetMethod("OnPaint", NonPublic).Invoke(c, new object[] { new System.Windows.Forms.PaintEventArgs(g, new System.Drawing.Rectangle(0, 0, w, h)) });
            return b;
        }

        // ---- colour maths for the theme checks: linear light, OKLab
        private static double Lin(int c) { double v = c / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }

        /// <summary>OKLab distance x100 between two colours.</summary>
        private static double Oklab(System.Drawing.Color a, System.Drawing.Color b)
        {
            double[] la = Lab(a), lb = Lab(b);
            return 100 * Math.Sqrt((la[0] - lb[0]) * (la[0] - lb[0]) + (la[1] - lb[1]) * (la[1] - lb[1]) + (la[2] - lb[2]) * (la[2] - lb[2]));
        }

        private static double[] Lab(System.Drawing.Color c)
        {
            double[] v = { Lin(c.R), Lin(c.G), Lin(c.B) };
            double l = Math.Pow(0.4122214708 * v[0] + 0.5363325363 * v[1] + 0.0514459929 * v[2], 1 / 3.0);
            double m = Math.Pow(0.2119034982 * v[0] + 0.6806995451 * v[1] + 0.1073969566 * v[2], 1 / 3.0);
            double s = Math.Pow(0.0883024619 * v[0] + 0.2817188376 * v[1] + 0.6299787005 * v[2], 1 / 3.0);
            return new double[] { 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s };
        }

        private static int Find(List<string> log, string needle, int from)
        {
            for (int i = from; i < log.Count; i++) if (log[i].IndexOf(needle, StringComparison.Ordinal) >= 0) return i;
            return -1;
        }

        private static int Count(List<string> log, string needle, int from)
        {
            int n = 0;
            for (int i = from; i < log.Count; i++) if (log[i].IndexOf(needle, StringComparison.Ordinal) >= 0) n++;
            return n;
        }

        /// <summary>Firmware writes in the simulator log from 'from' on (profile, GPU, power).</summary>
        private static int Writes(List<string> log, int from)
        {
            return Count(log, "type 26 ", from) + Count(log, "type 34 ", from) + Count(log, "type 41 ", from);
        }

        /// <summary>Advances simulator and engine together in 5 s steps.</summary>
        private static long RunFor(Rig r, long now, long ms)
        {
            for (long t = 0; t < ms; t += 5000) { r.Sim.Advance(5000); now += 5000; r.Core.Tick(now); }
            return now;
        }

        private sealed class Rig
        {
            public SimFirmware Sim;
            public NullPowerMode Win = new NullPowerMode();
            public SimSensors Sens = new SimSensors();
            public string Dir;
            public Settings St;
            public Engine Core;
            public int Kills;
            public readonly List<string> Logged = new List<string>();
            public Rig() : this(new SimFirmware(), NewDir()) { }
            public Rig(SimFirmware sim, string dir)
            {
                Sim = sim; Dir = dir; St = Settings.Load(dir);
                Core = new Engine(new HpBios(Sim), St, Win, Sens, new GovernorConfig(), Logged.Add);
                Core.KillOgh = delegate { Kills++; };
            }
            public void Unplug(long now) { Core.SetPowerInputs(false, false, 80); Core.PowerChanged(false, now); }
            public void Plug(long now) { Core.SetPowerInputs(true, false, 80); Core.PowerChanged(true, now); }
        }

        public static int Run()
        {
            _pass = 0; _fail = 0;
            ModeTests();
            GovernorTests();
            PowerRuleTests();
            IdentityTests();
            FirmwareTests();
            CoreTests();
            SettingsTests();
            PanelTests();
            EnduranceTests();
            Console.WriteLine("self-check: " + _pass + " passed, " + _fail + " failed");
            return _fail;
        }

        // ---------------------------------------------------------------- pure rules

        private static void ModeTests()
        {
            Outcome o;
            ModeController c;

            c = new ModeController(); o = c.Boot(Mode.Performance, true);
            Check(o.Effective == Mode.Balanced && o.SavedMode == Mode.Balanced, "boot: a saved Performance becomes Balanced");
            c = new ModeController(); o = c.Boot(Mode.Balanced, true);
            Check(o.Effective == Mode.Balanced && !o.Auto && o.Apply, "boot Balanced on AC stays Balanced");
            c = new ModeController(); o = c.Boot(Mode.Eco, true);
            Check(o.Effective == Mode.Eco && !o.Auto, "boot Eco on AC stays Eco");
            c = new ModeController(); o = c.Boot(Mode.Balanced, false);
            Check(o.Effective == Mode.Eco && o.Auto, "boot Balanced on battery -> automatic Eco");
            c = new ModeController(); c.Boot(Mode.Eco, false); o = c.PowerChanged(true);
            Check(c.Effective == Mode.Eco && !o.Apply && !c.AutoEco, "boot manual Eco on battery: replug leaves Eco");

            c = new ModeController(); c.Boot(Mode.Balanced, true);
            o = c.PowerChanged(false);
            Check(o.Effective == Mode.Eco && o.Auto && o.Apply, "Balanced: unplug -> automatic Eco");
            o = c.PowerChanged(true);
            Check(o.Effective == Mode.Balanced && !o.Auto && o.Apply, "automatic Eco: replug -> Balanced");

            c = new ModeController(); c.Boot(Mode.Balanced, true); c.Select(Mode.Performance);
            Check(c.Effective == Mode.Performance, "Performance selectable with power");
            o = c.PowerChanged(false);
            Check(o.Effective == Mode.Eco && o.Apply, "Performance: unplug -> Eco");
            o = c.PowerChanged(true);
            Check(o.Effective == Mode.Balanced, "Performance -> unplug -> replug gives Balanced, never Performance");

            c = new ModeController(); c.Boot(Mode.Balanced, true); c.Select(Mode.Eco);
            o = c.PowerChanged(false);
            Check(!o.Apply && c.Effective == Mode.Eco && !c.AutoEco, "manual Eco: unplug changes nothing");
            o = c.PowerChanged(true);
            Check(!o.Apply && c.Effective == Mode.Eco, "manual Eco: replug stays Eco");

            c = new ModeController(); c.Boot(Mode.Balanced, false);
            o = c.Select(Mode.Performance);
            Check(o.Rejected && !o.Apply && c.Effective == Mode.Eco && c.AutoEco && !c.PerformanceAllowed, "Performance rejected on battery");
            c = new ModeController(); c.Boot(Mode.Balanced, false);
            o = c.Select(Mode.Balanced);
            Check(c.Effective == Mode.Balanced && !c.AutoEco && o.Apply, "battery: manual Balanced overrides automatic Eco");
            o = c.PowerChanged(true);
            Check(!o.Apply && c.Effective == Mode.Balanced, "manual Balanced on battery: replug changes nothing");
            c = new ModeController(); c.Boot(Mode.Balanced, false);
            o = c.Select(Mode.Eco);
            Check(!o.Apply && !c.AutoEco && o.SaveChanged && o.SavedMode == Mode.Eco, "battery: manual Eco makes Eco manual (saved)");
            o = c.PowerChanged(true);
            Check(c.Effective == Mode.Eco && !o.Apply, "manual Eco chosen on battery stays Eco after replug");

            c = new ModeController(); c.Boot(Mode.Eco, true); o = c.Select(Mode.Performance);
            Check(o.SaveChanged && o.SavedMode == Mode.Balanced, "choosing Performance saves Balanced");
            c = new ModeController(); c.Boot(Mode.Balanced, true); o = c.Select(Mode.Eco);
            Check(o.SaveChanged && o.SavedMode == Mode.Eco, "choosing Eco saves Eco");
            c = new ModeController(); c.Boot(Mode.Balanced, true);
            Check(!c.PowerChanged(false).SaveChanged && !c.PowerChanged(true).SaveChanged && c.SavedMode == Mode.Balanced, "unplug/replug never changes the saved mode");
            ModeController before = new ModeController(); before.Boot(Mode.Balanced, true); before.PowerChanged(false);
            ModeController after = new ModeController(); o = after.Boot(before.SavedMode, true);
            Check(o.Effective == Mode.Balanced && !o.Auto, "shutdown during automatic Eco, boot on AC -> Balanced");
            before = new ModeController(); before.Boot(Mode.Balanced, true); before.Select(Mode.Performance);
            after = new ModeController(); o = after.Boot(before.SavedMode, true);
            Check(o.Effective == Mode.Balanced, "shutdown as Performance, boot -> Balanced");
            before = new ModeController(); before.Boot(Mode.Balanced, true); before.Select(Mode.Eco);
            after = new ModeController(); o = after.Boot(before.SavedMode, true);
            Check(o.Effective == Mode.Eco && !o.Auto, "shutdown as manual Eco, boot -> Eco");

            c = new ModeController(); c.Boot(Mode.Balanced, true);
            o = c.Resume(true);
            Check(o.Apply && c.Effective == Mode.Balanced, "resume always re-applies");
            o = c.Resume(false);
            Check(o.Apply && o.Effective == Mode.Eco && o.Auto, "resume with a missed unplug -> automatic Eco");
            c = new ModeController(); c.Boot(Mode.Balanced, true);
            Check(!c.PowerChanged(true).Apply, "same power state is a no-op");
            Check(!c.Select(Mode.Balanced).Apply, "selecting the current mode writes nothing");
        }

        private static void GovernorTests()
        {
            GovernorConfig cfg = new GovernorConfig();
            GovernorState s;
            GovernorOutput o;

            s = Governor.NewState(cfg, 87, true);
            o = Run(cfg, s, Inp(true, false, 1.0, 5, 35, false), 12);
            Check(o.Pl1 == 80 && o.Gps == 87 && o.PpabOn && !s.IrCut, "governor idle: nothing changes");
            s = Governor.NewState(cfg, 87, true);
            o = Run(cfg, s, Inp(true, true, 0.55, 50, 35, false), 10);
            Check(o.Pl1 == 70, "battery 40 %: draining below 60 % with a busy GPU: -1 W per tick");
            bool floorOk = true;
            for (int k = 0; k < 100; k++) { o = Governor.Step(cfg, s, Inp(true, true, 0.55, 50, 35, false)); if (o.Pl1 < 45) floorOk = false; }
            Check(floorOk && o.Pl1 == 45, "battery: PL1 stops at the 45 W floor");
            s = Governor.NewState(cfg, 87, true); s.Pl1 = 60;
            o = Run(cfg, s, Inp(true, true, 0.61, 50, 35, false), 10);
            Check(o.Pl1 == 60, "battery: inside the 3 % band PL1 holds");
            o = Run(cfg, s, Inp(true, true, 0.70, 50, 35, false), 5);
            Check(o.Pl1 == 65, "battery: above the band PL1 recovers +1 W per tick");
            s = Governor.NewState(cfg, 87, true); s.Pl1 = 60;
            o = Run(cfg, s, Inp(true, true, 0.50, 10, 35, false), 1);
            Check(o.Pl1 == 61, "battery rule only acts while the GPU is busy (OGH behaviour)");
            s = Governor.NewState(cfg, 87, true);
            o = Run(cfg, s, Inp(true, false, 1.0, 5, 55, false), 1);
            Check(s.IrCut && o.Gps == 75 && !o.PpabOn && o.Pl1 == 75, "chassis >= 54: GPU target 75, PPAB off, PL1 -5 W");
            o = Run(cfg, s, Inp(true, false, 1.0, 5, 55, false), 6);
            Check(o.Pl1 == 70, "chassis: the next 30 s cycle cuts another 5 W");
            o = Run(cfg, s, Inp(true, false, 1.0, 5, 50, false), 6);
            Check(s.IrCut && o.Gps == 75, "chassis between 49 and 54: hold the reduction");
            o = Run(cfg, s, Inp(true, false, 1.0, 5, 49, false), 6);
            Check(!s.IrCut && o.Gps == 87 && o.PpabOn, "chassis <= 49: release restores the GPU record");
            s = Governor.NewState(cfg, 87, true); s.Pl1 = 60;
            o = Run(cfg, s, Inp(true, false, 1.0, 5, 35, true), 5);
            Check(o.Pl1 == 60, "throttling (the BIOS flag) blocks increases");
            s = Governor.NewState(cfg, 87, true);
            uint seed = 12345; bool inRange = true;
            for (int k = 0; k < 3000; k++)
            {
                seed = seed * 1664525u + 1013904223u;
                int r = (int)(seed >> 8);
                o = Governor.Step(cfg, s, Inp((r & 1) == 0, (r & 2) == 0, ((r >> 2) % 101) / 100.0, (r >> 9) % 101, 20 + ((r >> 16) % 45), (r & 4) == 0));
                if (o.Pl1 < cfg.Pl1Floor || o.Pl1 > cfg.Pl1Max || (o.Gps != 87 && o.Gps != cfg.GpsMin)) inRange = false;
            }
            Check(inRange, "3000 random steps: PL1 stays in 45..80 and the GPU target is only 87 or 75");
        }

        private static void PowerRuleTests()
        {
            DrainTracker d = new DrainTracker();
            Check(!d.Update(true, false, 100), "drain: first sample is never draining");
            Check(d.Update(true, false, 99), "drain: percentage fell on AC -> draining");
            Check(!d.Update(true, false, 100), "drain: percentage rose -> not draining");
            d.Update(true, false, 98);
            Check(!d.Update(true, true, 97), "drain: a power-source change resets it");
            Check(!ChargerRule.IsWeak(new byte[] { 1, 0xAE, 0, 9 }), "charger: this laptop's reply (MeetsRequirement) is normal");
            Check(ChargerRule.IsWeak(new byte[] { 2, 0, 0, 0 }), "charger: BelowRequirement is weak");
            Check(ChargerRule.IsWeak(new byte[] { 5, 0, 20, 12 }), "charger: USB-C 60 W below a 100 W design is weak");
            Check(!ChargerRule.IsWeak(null) && !ChargerRule.IsWeak(new byte[] { 0, 0, 0, 0 }), "charger: unreadable / NotSupported fail open");
            FlapGuard f = new FlapGuard();
            Check(f.Allow(0) && f.Allow(1000) && f.Allow(2000) && !f.Allow(3000) && f.Allow(40000), "flap guard: a 4th change within 30 s waits");
        }

        private static void IdentityTests()
        {
            Check(Identity.WritesAllowed("OMEN Gaming Laptop 16-ap0xxx", "8E35"), "identity: this laptop (16-ap0xxx, 8E35) may write");
            Check(!Identity.WritesAllowed("OMEN Gaming Laptop 16-ap0xxx", "8D2F") && !Identity.WritesAllowed("OMEN Transcend 14", "8E35"), "identity: other board or other model is blocked");
            Check(!Identity.WritesAllowed(null, "8E35") && !Identity.WritesAllowed("", "") && !Identity.WritesAllowed("OMEN Gaming Laptop 16-ap0xxx", null), "identity: unknown values are blocked");
            Check(Identity.BiosWarning("F.13") == null && Identity.BiosWarning("F.14") != null && Identity.BiosWarning("") != null, "identity: only BIOS F.13 is without a warning");
        }

        // ---------------------------------------------------------------- firmware layer

        private static void FirmwareTests()
        {
            bool exact = true;
            int[] ins = { 0, 1, 4, 128 }, outs = { 0, 4, 128, 1024 };
            for (int t = 0; t < 256; t++)
                foreach (int i in ins) foreach (int o in outs)
                    {
                        bool omen = (t == 26 || t == 33 || t == 34 || t == 35 || t == 41) ? i == 4 && o == 4
                            : t == 53 ? i == 4 && o == 128 : t == 42 ? i == 0 && o == 128 : false;
                        if (FirmwareRules.IsAllowed(0x20008, t, i, o) != omen) exact = false;
                        if (FirmwareRules.IsAllowed(1, t, i, o) != (t == 15 && i == 4 && o == 4)) exact = false;
                        if (FirmwareRules.IsAllowed(2, t, i, o) || FirmwareRules.IsAllowed(3, t, i, o) || FirmwareRules.IsAllowed(0x20009, t, i, o)) exact = false;
                    }
            Check(exact, "allow-list: exactly the pairs the app uses, with exact sizes; nothing else for any type, size or command");
            bool noFanControl = true;
            foreach (int t in new int[] { 16, 39, 45, 46 }) foreach (int i in ins) foreach (int o in outs) if (FirmwareRules.IsAllowed(0x20008, t, i, o)) noFanControl = false;
            Check(noFanControl && !FirmwareRules.ChangesState(0x20008, 16) && !FirmwareRules.ChangesState(0x20008, 46),
                "allow-list: nothing about the fans at any size: fan levels (46), their trigger (16), max fan (39) and fan speed (45) are refused before sending");
            Check(!FirmwareRules.IsAllowed(1, 0x52, 4, 4) && !FirmwareRules.IsAllowed(2, 0x52, 4, 4) && !FirmwareRules.IsAllowed(0x20008, 40, 4, 128),
                "allow-list: graphics mode (0x52) and system data (40) are not used");

            SimFirmware sim = new SimFirmware();
            HpBios b = new HpBios(sim);
            Check(Throws(() => b.WritePowerLimits(81)) && Throws(() => b.WriteTdp(83)), "range: PL above 80 or TDP above 82 throw");
            Check(Throws(() => b.WriteGpu(new byte[] { 2, 1, 1, 87 })) && Throws(() => b.WriteGpu(new byte[] { 1, 1, 1, 88 })) && Throws(() => b.WriteGpu(new byte[] { 0, 0, 1, 74 })), "range: GPU record outside the presets' ranges throws");
            Check(b.WriteGpu(HpBios.GpuBase) && b.WriteGpu(HpBios.GpuBoost) && b.WriteGpu(HpBios.GpuMax), "range: all three Ohman presets are writable");
            Check(Throws(() => b.SetProfile(0x31)) && Throws(() => b.ReadSensor(4)), "range: unknown profile or sensor throws");
            Check(Throws(() => sim.Execute(0x20008, 39, new byte[1], 4)) && Throws(() => sim.Execute(0x20008, 46, new byte[128], 4)) && Throws(() => sim.Execute(2, 0x52, new byte[4], 4)),
                "simulator enforces the same allow-list");

            int mark = sim.Log.Count;
            Check(b.SetProfile(HpBios.ProfileBalanced) && b.SetProfile(HpBios.ProfilePerformance) && Find(sim.Log, "type 26 in FF-30-01-00", mark) >= 0
                && Find(sim.Log, "type 26 in FF-04-01-00", mark) >= 0, "profile write: byte 2 is always 1 (the firmware drives the fans)");
            Check(b.SetProfile(HpBios.ProfileBalanced) && b.WriteTdp(55) && b.ReadPower().Tdp == 30, "sim: concurrent TDP is ignored outside 0x04");
            Check(b.SetProfile(HpBios.ProfilePerformance) && b.WriteTdp(82) && b.ReadPower().Tdp == 82, "sim: concurrent TDP applies under 0x04");
            b.WritePowerLimits(70);
            sim.Advance(100000);
            bool held = sim.HostPl1 == 70;
            sim.Advance(20000);
            Check(held && sim.HostPl1 == 0 && sim.Profile == HpBios.ProfileBalanced, "sim: a host limit is held 100 s and dropped ~110 s after the last refresh");

            SimFirmware quiet = new SimFirmware { KeepLog = false };   // as --demo uses it
            HpBios qb = new HpBios(quiet);
            qb.WritePowerLimits(70);
            bool heldQuiet = quiet.HostPl1 == 70;
            quiet.Advance(200000);
            Check(heldQuiet && quiet.HostPl1 == 0 && quiet.Log.Count == 0,
                "sim without its call log (--demo): same behaviour, and the log stays empty instead of growing");

            long wall = 0;
            SimFirmware clocked = new SimFirmware { KeepLog = false, Clock = delegate { return wall; } };   // as --demo uses it
            HpBios cb = new HpBios(clocked);
            cb.WritePowerLimits(70);
            wall = 100000; bool heldClocked = cb.ReadPower().Pl1 == 70;
            wall = 120000;
            Check(heldClocked && cb.ReadPower().Pl1 == 0, "sim on the real clock (--demo): a host limit lapses ~110 s later with no one calling Advance");

            FwReply ro = new WmiFirmware(true).Execute(FirmwareRules.Omen, 41, new byte[] { 70, 70, 0xFF, 0xFF }, 4);
            Check(!ro.Ok && ro.Error != null && ro.Error.StartsWith("read-only", StringComparison.Ordinal),
                "read-only mode (--read, --dry-run) refuses a write (type 41) before anything is sent");

            // the governor's inputs as the app reads them: no CPU temperature, so throttling is the firmware's flag alone
            GovernorInput gi = Engine.GovernorInputs(true, true, 0.5, double.NaN, 40, 0), gt = Engine.GovernorInputs(true, true, 0.5, 20, 40, 1),
                gu = Engine.GovernorInputs(true, true, 0.5, 20, 40, -1);
            Check(!gi.Throttling && gi.GpuUsage == 100 && gt.Throttling && gt.GpuUsage == 20 && gu.Throttling,
                "governor inputs: throttling is the BIOS flag alone (no CPU temperature); an unknown GPU load counts as busy, a failed throttling read as throttling");
        }

        // ---------------------------------------------------------------- end-to-end (Engine + simulator)

        private static void CoreTests()
        {
            Rig r = new Rig();
            Check(r.Core.Boot(true, 0) && r.Sim.Profile == 0x30 && Find(r.Sim.Log, "type 26 in FF-30-01-00", 0) >= 0 && r.Core.Effective == Mode.Balanced
                && r.Win.Last == Mode.Balanced && r.Core.Fault == null, "boot Balanced on AC: profile 0x30 with the firmware's fans; no fault shown");
            Check(Engine.Same(r.Sim.Gpu, HpBios.GpuBoost) && Engine.Same(r.St.FactoryGpu, new byte[] { 0, 1, 0, 87 }) && Engine.Same(Settings.Load(r.Dir).FactoryGpu, new byte[] { 0, 1, 0, 87 }),
                "Balanced = GPU Boost; the record read first is kept for uninstall");
            Rig odd0 = new Rig(); odd0.Sim.Gpu = new byte[] { 0, 1, 2, 87 };   // a record no write may give back (dState 2)
            odd0.Core.Boot(true, 0); odd0.Core.Select(Mode.Eco, 0);
            Check(HpBios.IsLegalGpu(odd0.St.FactoryGpu) && Engine.Same(Settings.Load(odd0.Dir).FactoryGpu, odd0.St.FactoryGpu),
                "an out-of-range first GPU record is not kept for uninstall; the first one it can write back is");
            int a = Find(r.Sim.Log, "type 26 in FF-30-01-00", 0), gw = Find(r.Sim.Log, "type 34", 0);
            Check(a >= 0 && gw > a, "apply order is Ohman's: profile -> GPU");

            Check(r.Core.Select(Mode.Eco, 0) && Engine.Same(r.Sim.Gpu, HpBios.GpuBase) && r.Sim.Profile == 0x30 && r.Win.Last == Mode.Eco, "Eco: profile 0x30, GPU Base, Windows efficiency");

            int mark = r.Sim.Log.Count;
            Check(r.Core.Select(Mode.Performance, 0) && r.Core.InPerformance && r.Sim.Profile == 0x04 && r.Sim.HostPl1 == 80 && r.Sim.HostPl2 == 80 && r.Sim.Tdp == 82
                && Engine.Same(r.Sim.Gpu, HpBios.GpuMax) && r.St.BaselineTdp == 30 && r.Win.Last == Mode.Performance,
                "Performance: 0x04, PL 80/80, TDP 82 verified, GPU Max, Windows best performance, baseline TDP 30 saved");
            int p26 = Find(r.Sim.Log, "type 26 in FF-04-01-00", mark), pPl = Find(r.Sim.Log, "type 41 in 50-50-FF-FF", mark),
                pTdp = Find(r.Sim.Log, "type 41 in FF-FF-FF-52", mark), p34 = Find(r.Sim.Log, "type 34", mark);
            Check(p26 >= 0 && pPl > p26 && pTdp > pPl && p34 > pTdp, "Performance order: profile -> PL -> TDP -> GPU");
            Check(r.St.SavedMode == Mode.Balanced, "Performance is saved as Balanced");

            mark = r.Sim.Log.Count;
            long now = RunFor(r, 0, 600000);
            Check(r.Sim.HostPl1 == 80 && r.Sim.Tdp == 82 && r.Sim.Profile == 0x04 && r.Core.InPerformance && !r.Core.Failed,
                "Performance held for 10 min by the heartbeat alone (no fan writes keep it alive)");
            Check(Count(r.Sim.Log, "type 26 in FF-04-01-00", mark) >= 13, "heartbeat re-sends the profile every 45 s");

            mark = r.Sim.Log.Count;
            Check(r.Core.Select(Mode.Balanced, now) && !r.Core.InPerformance && r.Sim.Tdp == 30 && r.Sim.HostPl1 == 55 && r.Sim.Profile == 0x30 && Engine.Same(r.Sim.Gpu, HpBios.GpuBoost),
                "leave Performance: TDP 30, PL 55, profile 0x30, GPU Boost");
            int tdp = Find(r.Sim.Log, "type 41 in FF-FF-FF-1E", mark);
            Check(tdp >= 0 && r.Sim.Log[tdp].IndexOf("(profile 0x04)", StringComparison.Ordinal) >= 0, "TDP is restored while 0x04 is still active");

            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0);
            r.Unplug(0);
            Check(r.Core.Effective == Mode.Eco && r.Core.Controller.AutoEco && Engine.Same(r.Sim.Gpu, HpBios.GpuBase) && r.Sim.Tdp == 30,
                "unplug in Performance: automatic Eco, GPU Base, TDP back");
            now = RunFor(r, 0, 120000);
            r.Plug(now);
            now = RunFor(r, now, 10000);   // the lapse after Performance ends first
            Check(r.Core.Effective == Mode.Balanced && r.Sim.Profile == 0x30 && Engine.Same(r.Sim.Gpu, HpBios.GpuBoost), "replug: Balanced");

            // ---- after Performance the old host limit is left to lapse
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0);
            now = RunFor(r, 0, 60000);
            r.Core.Select(Mode.Balanced, now);
            Check(r.Core.Lapsing && r.Sim.HostPl1 == 55, "leaving Performance: PL 55 written, lapse started");
            int after = r.Sim.Log.Count;
            long t0 = now;
            now = RunFor(r, now, 120000);
            Check(r.Core.Lapsing && Count(r.Sim.Log, "type 26 ", after) == 0 && Count(r.Sim.Log, "type 41 ", after) == 0,
                "for two minutes nothing is sent that would keep the old limit alive");
            now = RunFor(r, now, 10000);
            Check(!r.Core.Lapsing && r.Sim.HostPl1 == 0 && r.Sim.HostPl2 == 0 && now - t0 <= 130000,
                "then the 55 W limit is gone, as after a fresh start");
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0); r.Core.Select(Mode.Balanced, 0);
            r.Core.Select(Mode.Performance, 5000);
            Check(!r.Core.Lapsing && r.Sim.HostPl1 == 80, "back to Performance during the lapse: lapse cancelled, Performance applied");

            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Eco, 0);
            r.Unplug(0);
            Check(r.Core.Effective == Mode.Eco && !r.Core.Controller.AutoEco, "manual Eco unplugged: stays Eco");
            r.Plug(0);
            Check(r.Core.Effective == Mode.Eco, "manual Eco replugged: stays Eco");
            r.Unplug(0);
            Check(!r.Core.Select(Mode.Performance, 0) && r.Core.Failed && r.Core.Effective == Mode.Eco, "Performance refused on battery");

            // Windows keeps one power mode for the charger and one for battery; plugging in or out must not leave a stale one
            r = new Rig(); r.Core.Boot(true, 0);
            r.Core.Select(Mode.Eco, 0);          // charger slot: Best power efficiency
            r.Unplug(0);                         // manual Eco stays Eco
            r.Core.Select(Mode.Balanced, 0);     // battery slot: Balanced
            r.Plug(0);                           // manual Balanced stays Balanced: no mode change
            Check(r.Core.Effective == Mode.Balanced && r.Win.Ac == Mode.Balanced && r.Win.Dc == Mode.Balanced,
                "Windows power mode: Eco on the charger, Balanced on battery, plugged in again: the charger slot says Balanced too");

            // ---- the BIOS does not answer for a moment (e.g. right after sleep)
            r = new Rig(); r.Core.Boot(true, 0); now = RunFor(r, 0, 10000);
            r.Sim.FailAll = true;
            Check(!r.Core.Resume(true, now) && r.Core.Failed && r.Core.Fault != null, "resume while the BIOS does not answer: failure shown");
            r.Sim.FailAll = false;
            now = RunFor(r, now, 50000);
            Check(!r.Core.Failed && r.Core.Fault == null && r.Sim.Profile == 0x30, "the next heartbeat applies the mode again by itself");

            // ---- a BIOS that stops answering for good: logged once, not at every 45 s retry (the log keeps only 2 x 256 KB)
            SimFirmware gone = new SimFirmware();
            List<string> logged = new List<string>();
            Engine ge = new Engine(new HpBios(gone), Settings.Load(NewDir()), new NullPowerMode(), new SimSensors(), new GovernorConfig(), delegate(string s) { logged.Add(s); });
            ge.Boot(true, 0);
            gone.FailAll = true;
            ge.Select(Mode.Eco, 0);
            for (long t = 5000; t <= 200000; t += 5000) { gone.Advance(5000); ge.Tick(t); }   // four heartbeats retry the apply
            int failures = 0, unanswered = 0;
            foreach (string l in logged) { if (l.StartsWith("FAILURE", StringComparison.Ordinal)) failures++; if (l.IndexOf("did not answer", StringComparison.Ordinal) >= 0) unanswered++; }
            Check(ge.Failed && ge.Fault == "Eco not applied yet" && failures == 1 && unanswered == 1,
                "a lasting BIOS failure: the warning stays, and the log says it once, not at every retry (" + failures + " lines)");

            // ---- no GPU load (nvml.dll missing or failing): the modes still work; the battery rule counts the GPU as busy
            r = new Rig(); r.Sens.Load = double.NaN;
            Check(r.Core.Boot(true, 0) && r.Core.Fault == null && r.Core.Select(Mode.Performance, 0) && r.Core.InPerformance,
                "no GPU load: Balanced and Performance apply, no warning");
            r.Core.SetPowerInputs(true, true, 40);   // on the charger but draining, below 60 %
            RunFor(r, 0, 60000);
            Check(r.Core.InPerformance && !r.Core.Failed && r.Sim.HostPl1 < Engine.PerfPl,
                "no GPU load: the Performance governor keeps running and the battery rule acts, as for a busy GPU");

            // ---- the app gone (crash, kill): the firmware drops the host state by itself
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0); RunFor(r, 0, 30000);
            r.Sim.Advance(120000);
            Check(r.Sim.HostPl1 == 0 && r.Sim.HostPl2 == 0 && r.Sim.Profile == 0x30, "crash: without the app the host limit and profile lapse within ~2 min");

            // ---- leaving
            r = new Rig(); r.Core.Boot(true, 0);
            mark = r.Sim.Log.Count;
            r.Core.Exit();
            Check(r.Sim.Profile == 0x30 && Find(r.Sim.Log, "type 26 in FF-30-01-00", mark) >= 0 && Writes(r.Sim.Log, mark) == 1, "exit from Balanced: one profile write (0x30), nothing else");
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Eco, 0);
            r.Core.Exit();
            Check(r.Sim.Profile == 0x30 && Engine.Same(new byte[] { r.Sim.Gpu[0], r.Sim.Gpu[1], r.Sim.Gpu[3] }, new byte[] { HpBios.GpuBoost[0], HpBios.GpuBoost[1], HpBios.GpuBoost[3] })
                && r.Win.Ac == Mode.Balanced && r.Win.Dc == Mode.Balanced,
                "exit from Eco: GPU back to Boost (Eco's record would stay after the app is gone), Windows power mode Balanced on both power sources");

            // the uninstall's firmware restore (after the app was ended in Performance, without its exit writes)
            SimFirmware ended = new SimFirmware(); ended.Profile = HpBios.ProfilePerformance; ended.Tdp = 82; ended.Gpu = (byte[])HpBios.GpuMax.Clone();
            Settings saved = new Settings(NewDir()); saved.BaselineTdp = 30; saved.FactoryGpu = new byte[] { 0, 1, 0, 87 };
            Setup.Restore(new HpBios(ended), saved, delegate(string s) { });
            Check(ended.Tdp == 30 && ended.Profile == HpBios.ProfileBalanced && Engine.Same(ended.Gpu, saved.FactoryGpu),
                "uninstall: concurrent TDP back to its baseline, profile 0x30 with the fans by the firmware, the GPU record read at the first start");
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0); r.Core.Exit();
            Check(r.Sim.Tdp == 30 && r.Sim.HostPl1 == 55 && r.Sim.Profile == 0x30, "exit in Performance: TDP back, PL 55, profile 0x30");
            Check(r.Sim.Gpu[0] == HpBios.GpuBoost[0] && r.Sim.Gpu[1] == HpBios.GpuBoost[1] && r.Sim.Gpu[3] == HpBios.GpuBoost[3], "exit in Performance: GPU record back to Boost (it does not lapse by itself)");
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0);
            r.Core.FailSafe("test");
            mark = r.Sim.Log.Count;
            r.Core.Exit();
            Check(r.Win.Ac == Mode.Balanced && r.Win.Dc == Mode.Balanced && Writes(r.Sim.Log, mark) == 0,
                "exit after a fail safe: the Windows power mode back to Balanced on both power sources, still no firmware write");
            r = new Rig(); r.Core.Boot(true, 0); r.Sim.ErrorType = 26; r.Core.Exit();
            Check(Count(r.Logged, "profile 0x30 write failed", 0) == 1 && Count(r.Logged, "firmware back to profile", 0) == 0,
                "exit: a refused profile write is logged as failed, not as done");
            SimFirmware refusing = new SimFirmware(); refusing.ErrorType = 26;
            List<string> uninstallLog = new List<string>();
            Setup.Restore(new HpBios(refusing), new Settings(NewDir()), uninstallLog.Add);
            Check(uninstallLog.Count == 1 && uninstallLog[0].EndsWith("(a write failed)", StringComparison.Ordinal), "uninstall: a refused write is logged as failed");
            AppExitCheck();

            // ---- Performance safety rules and conflicts
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0);
            r.Sim.IrTemp = 56;
            now = RunFor(r, 0, 5000);
            Check(Engine.Same(r.Sim.Gpu, new byte[] { 1, 0, 1, 75 }) && r.Sim.HostPl1 == 75, "governor (chassis 54): from GPU Max to GPS 75 + PPAB off, PL -5 W");
            r.Sim.IrTemp = 45;
            now = RunFor(r, now, 30000);
            Check(Engine.Same(r.Sim.Gpu, HpBios.GpuMax), "governor: below 49 the GPU goes back to Max");
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0);
            r.Sim.ErrorType = 35;   // the chassis read fails
            now = RunFor(r, 0, 5000);
            Check(Engine.Same(r.Sim.Gpu, new byte[] { 1, 0, 1, 75 }) && r.Sim.HostPl1 == 75, "governor: a failed chassis read counts as hot (fail safe, like a failed throttle read)");
            GovernorConfig gc = new GovernorConfig();
            Check(Engine.ChassisOrHot(-1, gc) == gc.IrOverheat && Engine.ChassisOrHot(40, gc) == 40,
                "chassis rule shared with --dry-run: a failed read counts as hot, a good one is used as read");
            RunFor(r, now, 120000);
            Check(Count(r.Logged, "chassis read failed", 0) == 1, "governor: a chassis read that keeps failing is logged once");
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0);
            r.Sim.IgnoreType = 41; r.Sim.IrTemp = 56;   // the firmware answers but ignores the governor's PL
            RunFor(r, 0, 20000);
            Check(Count(r.Logged, "not confirmed by the read-back", 0) == 1, "governor: a PL the firmware ignores is logged once, not at every 5 s retry");

            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0); now = 0;
            for (int k = 0; k < 6; k++) { r.Sim.HostPl1 = 55; now = RunFor(r, now, 45000); }
            Check(r.Core.Failed && r.Core.Effective == Mode.Balanced && !r.Core.InPerformance && r.Core.LastError.IndexOf("Another app took over", StringComparison.Ordinal) >= 0,
                "conflict: another tool keeps overriding -> bounded, then Balanced with a message");
            // entry, the two re-checks after the GPU write, then one per conflicting heartbeat
            Check(Count(r.Sim.Log, "type 41 in 50-50-FF-FF", 0) <= 4 + Engine.MaxConflicts, "conflict: bounded number of re-applies");

            r = new Rig(); r.Core.Boot(true, 0);
            RunFor(r, 0, 100000);
            Check(r.Kills >= 2, "OGH's background is ended again on every heartbeat");

            r = new Rig(); r.Sim.EchoDState = false; r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0);
            mark = r.Sim.Log.Count;
            RunFor(r, 0, 60000);
            Check(!r.Core.Failed && Count(r.Sim.Log, "type 34", mark) == 0 && r.Core.Fault == null, "a firmware that keeps dState 0 is accepted: no rewrite loop, no warning");

            r = new Rig(); r.Core.Boot(true, 0); r.Sim.IgnoreType = 34; r.Core.Select(Mode.Performance, 0);
            mark = r.Sim.Log.Count;
            RunFor(r, 0, 60000);
            Check(r.Core.Fault != null && r.Core.Fault.IndexOf("GPU setting not accepted", StringComparison.Ordinal) >= 0 && Count(r.Sim.Log, "type 34", mark) == 0, "a GPU preset the firmware does not take: fault shown, not retried in a loop");

            r = new Rig(); r.Core.Boot(true, 0); r.Sim.ErrorType = 33; r.Core.Select(Mode.Performance, 0);   // the GPU read-back fails once
            bool warned = r.Core.Fault != null;
            r.Sim.ErrorType = -1;
            RunFor(r, 0, 10000);
            Check(warned && r.Core.Fault == null && Engine.Same(r.Sim.Gpu, HpBios.GpuMax), "a failed GPU read-back: once a later read shows the record set, the warning goes");

            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0);
            now = RunFor(r, 0, 10000);
            r.Sim.ErrorType = 42;   // the power reads fail; the writes still go through
            RunFor(r, now, 150000);
            Check(r.Sim.HostPl1 == 80 && r.Sim.Profile == 0x04 && r.Core.InPerformance && r.Core.Fault == "Couldn't check the power",
                "heartbeat whose power read fails: the warning shows and Performance is still re-sent (not dropped by the firmware)");
            r.Sim.ErrorType = -1;   // the reads work again
            RunFor(r, now + 150000, 60000);
            Check(r.Core.InPerformance && r.Core.Fault == null, "the power warning goes by itself once a heartbeat reads the power again");

            SimFirmware crashed = new SimFirmware(); crashed.Tdp = 82;
            r = new Rig(crashed, NewDir()); r.St.BaselineTdp = 30;
            Check(r.Core.Boot(true, 0) && crashed.Tdp == 30, "boot after a crash in Performance: concurrent TDP repaired to 30");
            // one rule for putting concurrent TDP back (HpBios.RestoreTdp): written when it differs or cannot be read
            SimFirmware unread = new SimFirmware(); unread.Tdp = 82; unread.ErrorType = 42;   // the power read fails
            r = new Rig(unread, NewDir()); r.St.BaselineTdp = 30; r.Core.Boot(true, 0);
            SimFirmware unreadGone = new SimFirmware(); unreadGone.Profile = HpBios.ProfilePerformance; unreadGone.Tdp = 82; unreadGone.ErrorType = 42;
            Settings unreadSaved = new Settings(NewDir()); unreadSaved.BaselineTdp = 30;
            Setup.Restore(new HpBios(unreadGone), unreadSaved, delegate(string s) { });
            Check(unread.Tdp == 30 && unread.Profile == HpBios.ProfileBalanced && unreadGone.Tdp == 30 && unreadGone.Profile == HpBios.ProfileBalanced,
                "concurrent TDP is put back even when the power read fails, at start-up and at uninstall (as when leaving Performance)");
            SimFirmware dead = new SimFirmware(); dead.Tdp = 82; dead.FailAll = true;   // WMI not ready at logon: nothing goes through
            Settings deadSaved = new Settings(NewDir()); deadSaved.BaselineTdp = 30;
            System.Collections.Generic.List<string> deadLog = new System.Collections.Generic.List<string>();
            new Engine(new HpBios(dead), deadSaved, new NullPowerMode(), new SimSensors(), new GovernorConfig(), deadLog.Add).Boot(true, 0);
            Check(dead.Tdp == 82 && !deadLog.Exists(delegate(string l) { return l.StartsWith("start-up: concurrent TDP restored", StringComparison.Ordinal); })
                && deadLog.Exists(delegate(string l) { return l.StartsWith("start-up: concurrent TDP not restored", StringComparison.Ordinal); }),
                "a start-up TDP repair the firmware did not take is logged as not restored (the log is the evidence)");

            r = new Rig(); r.Sim.Tdp = 0; r.Core.Boot(true, 0);
            Rig odd = r;
            Check(!Throws(() => { odd.Core.Select(Mode.Performance, 0); odd.Core.Select(Mode.Balanced, 0); }) && odd.St.BaselineTdp == -1 && !odd.Core.Halted,
                "a concurrent TDP outside 20..82 is never kept as the baseline (leaving Performance would throw)");

            r = new Rig(); r.Sim.FailAll = true;
            Check(!r.Core.Boot(true, 0) && r.Core.Failed, "WMI not ready at logon -> failure, no crash");
            r.Sim.FailAll = false;
            Check(r.Core.Boot(true, 0) && !r.Core.Failed, "the retry succeeds once WMI answers");

            r = new Rig(); r.Core.Boot(true, 0); r.Sim.IgnoreType = 41;
            Check(!r.Core.Select(Mode.Performance, 0) && r.Core.Failed && r.Core.Effective == Mode.Balanced && !r.Core.InPerformance && r.Sim.Profile == 0x30,
                "Performance read-back mismatch -> message, back to Balanced");

            // ---- start-up with a host limit left by a session that ended moments ago (update, crash, kill)
            SimFirmware stale = new SimFirmware(); stale.HostPl1 = 80; stale.HostPl2 = 80; stale.KeepAliveMs = 0;
            r = new Rig(stale, NewDir());
            Check(r.Core.Boot(true, 0) && r.Core.Lapsing, "boot with a host limit still set: it is left to lapse first");
            now = RunFor(r, 0, 120000);
            Check(Count(r.Sim.Log, "type 26 ", 0) == 1 && Find(r.Sim.Log, "type 26 in FF-30-01-00", 0) >= 0 && Count(r.Sim.Log, "type 41 ", 0) == 0,
                "boot lapse: exactly one profile write (it hands the fans back if an older version held them), then nothing until the limit is gone");
            now = RunFor(r, now, 15000);
            Check(!r.Core.Lapsing && r.Sim.HostPl1 == 0 && r.Sim.HostPl2 == 0, "then the limit is gone");

            // ---- the firmware changes concurrent TDP right after a GPU write (seen once on the laptop)
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Eco, 0);
            r.Sim.TdpAfterGpuWrite = 45;
            Check(r.Core.Select(Mode.Performance, 0) && r.Core.InPerformance && r.Sim.Tdp == 82 && r.Sim.HostPl1 == 80, "TDP changed after the GPU write: written again at once");
            now = RunFor(r, 0, 200000);
            Check(r.Core.InPerformance && !r.Core.Failed && r.Sim.Tdp == 82, "and Performance holds, no conflict counted");

            // ... and on the laptop it happens about a second later (entering Performance from Eco): caught on the next tick
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Eco, 0);
            r.Sim.TdpAfterGpuWrite = 45; r.Sim.TdpResetDelayMs = 1000;
            r.Core.Select(Mode.Performance, 0);
            now = RunFor(r, 0, 10000);
            Check(r.Core.InPerformance && r.Sim.Tdp == 82, "TDP changed a second after the GPU write: written again within 5 s, not at the next heartbeat");

            // ... and when Performance is left within that second, the 45 stays behind: it must not become the baseline
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Eco, 0);
            r.Sim.TdpAfterGpuWrite = 45; r.Sim.TdpResetDelayMs = 1000;
            r.Core.Select(Mode.Performance, 0); r.Core.Select(Mode.Balanced, 0);
            now = RunFor(r, 0, 200000);
            bool leftBehind = r.Sim.Tdp == 45;
            r.Core.Select(Mode.Performance, now); r.Core.Select(Mode.Balanced, now);
            Check(leftBehind && r.St.BaselineTdp == 30 && Settings.Load(r.Dir).BaselineTdp == 30 && r.Sim.Tdp == 30,
                "Performance left within a second of the GPU write: the firmware's later TDP 45 is never saved as the baseline (30 stays, and is put back)");

            // ---- a mode change while the old limit lapses is not sent (on the laptop a profile write kept PL 55 alive)
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0);
            now = RunFor(r, 0, 60000);
            r.Core.Select(Mode.Balanced, now);
            mark = r.Sim.Log.Count;
            long left = now;
            now = RunFor(r, now, 30000);
            Check(r.Core.Select(Mode.Eco, now) && r.Win.Last == Mode.Eco && r.Core.Effective == Mode.Eco && r.Core.Lapsing,
                "Eco during the lapse: chosen at once (Windows power mode too), the lapse goes on");
            now = RunFor(r, now, 30000);
            r.Core.Select(Mode.Balanced, now);
            now = RunFor(r, now, 50000);
            Check(Writes(r.Sim.Log, mark) == 0, "mode changes during the lapse send nothing to the firmware");
            now = RunFor(r, now, Engine.LapseMaxMs - (now - left) + 10000);
            Check(!r.Core.Lapsing && r.Sim.HostPl1 == 0 && r.Sim.Profile == 0x30 && Engine.Same(r.Sim.Gpu, HpBios.GpuBoost),
                "the limit lapses anyway, then the last choice (Balanced) is applied");

            // ---- fail safe after an unexpected error
            r = new Rig(); r.Core.Boot(true, 0); r.Core.Select(Mode.Performance, 0); now = RunFor(r, 0, 30000);
            r.Core.FailSafe("test");
            Check(r.Core.Halted && r.Sim.Profile == 0x30 && r.Sim.Tdp == 30 && r.Sim.HostPl1 == 55 && Engine.Same(r.Sim.Gpu, HpBios.GpuBoost)
                && r.Core.Fault != null && r.Core.Fault.IndexOf("Stopped after an error", StringComparison.Ordinal) >= 0, "fail safe: Performance left, profile 0x30, GPU Boost, message shown");
            mark = r.Sim.Log.Count;
            now = RunFor(r, now, 600000);
            bool refused = !r.Core.Select(Mode.Eco, now);
            r.Unplug(now); r.Plug(now); r.Core.Resume(true, now); r.Core.Exit();
            Check(refused && Writes(r.Sim.Log, mark) == 0 && r.Sim.HostPl1 == 0, "fail safe: 10 min and every later event without one write; the old limit lapsed");
        }

        // ---------------------------------------------------------------- endurance (E1)

        /// <summary>Fourteen simulated days: one app session per day (sometimes restarted within seconds, as an update does),
        /// random load, unplugging, sleep, mode changes, a GPU load that cannot be read and BIOS calls that fail. Checked every 5 s.</summary>
        private static void EnduranceTests()
        {
            Random rnd = new Random(20261113);
            SimFirmware sim = new SimFirmware();
            string dir = NewDir();
            int bad = 0; string firstBad = null;
            long lapseSince = -1, perf04Since = -1, ticks = 0;
            long mem0 = -1, mem1 = 0;
            List<string> trail = new List<string>();
            long[] seen = new long[4];   // ticks in Performance, lapsing, on battery, failure shown
            try
            {
                for (int day = 0; day < 14; day++)
                {
                    Rig r = new Rig(sim, dir);
                    bool ac = true;
                    double target = 50;
                    long now = 0;
                    r.Core.SetPowerInputs(true, false, 80);
                    r.Core.Boot(true, now);
                    for (int k = 0; k < 17280; k++, ticks++)   // 24 h of 5 s ticks
                    {
                        if (rnd.NextDouble() < 0.003) target = target > 70 ? 50 : 82 + rnd.Next(16);   // load starts or stops
                        rnd.NextDouble();                           // (kept: the same random series as before, so the run covers the same cases)
                        bool unknown = rnd.NextDouble() < 0.01;     // the GPU load cannot be read
                        r.Sens.Asleep = target < 70 && rnd.NextDouble() < 0.5;
                        r.Sens.Load = unknown ? double.NaN : target > 70 ? 95 : 3;
                        sim.FailAll = rnd.NextDouble() < 0.01;
                        double ev = rnd.NextDouble();
                        if (ev < 0.002) r.Core.Select((Mode)rnd.Next(3), now);
                        else if (ev < 0.003) { ac = !ac; r.Core.SetPowerInputs(ac, false, 80); r.Core.PowerChanged(ac, now); }
                        else if (ev < 0.0033) { long slept = 60000L * rnd.Next(1, 120); sim.Advance(slept); now += slept; r.Core.Resume(ac, now); }
                        sim.Advance(5000); now += 5000;
                        r.Core.Tick(now);
                        trail.Add(now / 1000 + " fail " + sim.FailAll + " load " + r.Sens.GpuLoad.ToString("0") + " calls " + sim.Log.Count
                            + " ka " + sim.KeepAliveMs / 1000 + " lapsing " + r.Core.Lapsing + " ev " + ev.ToString("0.0000"));
                        if (trail.Count > 30) trail.RemoveAt(0);

                        string why = null;
                        foreach (string line in sim.Log)   // the firmware always drives the fans: every profile write says so
                            if (line.IndexOf("type 26 in ", StringComparison.Ordinal) >= 0 && line.IndexOf("-01-00 (", StringComparison.Ordinal) < 0) why = "a profile write without fans by BIOS: " + line;
                        sim.Log.Clear();
                        if (sim.HostPl1 > 80 || sim.HostPl2 > 80 || (sim.HostPl1 != 0 && sim.HostPl1 < 45)) why = "PL outside 45..80";
                        else if (r.Core.InPerformance && !ac) why = "Performance on battery";
                        else if (r.St.SavedMode == Mode.Performance) why = "Performance saved";
                        lapseSince = r.Core.Lapsing ? (lapseSince < 0 ? now : lapseSince) : -1;
                        if (lapseSince >= 0 && now - lapseSince > Engine.LapseMaxMs + Engine.TickMs) why = "lapse longer than 180 s";
                        perf04Since = sim.Profile == HpBios.ProfilePerformance && !r.Core.InPerformance ? (perf04Since < 0 ? now : perf04Since) : -1;
                        if (perf04Since >= 0 && now - perf04Since > Engine.LapseMaxMs) why = "profile 0x04 without Performance for 3 minutes";
                        if (r.Core.InPerformance) seen[0]++;
                        if (r.Core.Lapsing) seen[1]++;
                        if (!ac) seen[2]++;
                        if (r.Core.Failed) seen[3]++;
                        if (why != null) { bad++; if (firstBad == null) { firstBad = "day " + day + " t " + now + ": " + why; foreach (string s in trail) Console.WriteLine(s); } }
                    }
                    r.Core.Exit();
                    if (Settings.Load(dir).SavedMode == Mode.Performance) { bad++; if (firstBad == null) firstBad = "Performance saved on disk"; }
                    sim.Advance(rnd.NextDouble() < 0.3 ? 20000 : 8 * 3600000L);   // an update restarts within seconds; otherwise the night
                    GC.Collect();
                    if (day == 0) mem0 = GC.GetTotalMemory(true); else mem1 = GC.GetTotalMemory(true);
                }
            }
            catch (Exception e) { bad++; firstBad = "exception: " + e.Message; }
            Check(bad == 0, "endurance: 14 simulated days (" + ticks + " ticks) keep every invariant, every profile write with fans by BIOS" + (firstBad == null ? "" : "; first: " + firstBad));
            bool all = true; foreach (long n in seen) if (n < 100) all = false;
            Check(all, "endurance: the run covered Performance, lapses, battery and failures ("
                + string.Join("/", Array.ConvertAll(seen, x => x.ToString())) + " ticks)");
            Check(mem1 - mem0 < 1024 * 1024,"endurance: memory does not grow from day 1 to day 14 (" + (mem1 - mem0) / 1024 + " KB)");
        }

        private static void SettingsTests()
        {
            string dir = NewDir();
            Settings s = Settings.Load(dir);
            Check(s.SavedMode == Mode.Balanced && s.BaselineTdp == -1 && s.FactoryGpu == null, "settings: defaults without a file");
            s.SavedMode = Mode.Eco; s.BaselineTdp = 30; s.FactoryGpu = new byte[] { 0, 1, 0, 87 }; s.OghServiceStart = "Manual";
            Check(s.Save(), "settings: save");
            Settings t = Settings.Load(dir);
            Check(t.SavedMode == Mode.Eco && t.BaselineTdp == 30 && Engine.Same(t.FactoryGpu, new byte[] { 0, 1, 0, 87 }) && t.OghServiceStart == "Manual", "settings: round trip");
            Check(Ogh.RestoreMode("Manual") == "Manual" && Ogh.RestoreMode("Disabled") == "Disabled" && Ogh.RestoreMode("Auto") == "Automatic" && Ogh.RestoreMode(null) == "Automatic",
                "uninstall: the HP service gets back the start mode found at the first install (unknown: Automatic)");
            string file = Path.Combine(dir, "state.txt");
            File.WriteAllText(file, "savedMode=Performance\r\nbaselineTdp=200\r\nfactoryGpu=00-01-00-FF\r\noghServiceStart=Boot\r\ncurve=20,19,20,20,20,20,20\r\nfanPerformance=custom\r\nfanEco=firmware\r\n");
            t = Settings.Load(dir);
            Check(t.SavedMode == Mode.Balanced && t.BaselineTdp == -1 && t.FactoryGpu == null && t.OghServiceStart == null, "settings: out-of-range or unknown values are ignored");
            t.Save();
            string saved = File.ReadAllText(file);
            Check(saved.IndexOf("fan", StringComparison.Ordinal) < 0 && saved.IndexOf("curve", StringComparison.Ordinal) < 0,
                "settings: the fan choices and curve of an older version are dropped at the next save");
        }

        // ---------------------------------------------------------------- the tray panel and the setup window

        private static void PanelTests()
        {
            bool hinted = true;
            // every warning the engine can raise, taken from a run of the simulator where it can, so a reworded message fails here
            Rig hr = new Rig(); hr.Core.Boot(false, 0); hr.Core.Select(Mode.Performance, 0); string charger = hr.Core.Fault;
            hr = new Rig(); hr.Core.Boot(true, 0); hr.Sim.FailAll = true; hr.Core.Select(Mode.Eco, 0); string notApplied = hr.Core.Fault;
            hr = new Rig(); hr.Core.Boot(true, 0); hr.Sim.IgnoreType = 41; hr.Core.Select(Mode.Performance, 0); string noPerf = hr.Core.Fault;
            hr = new Rig(); hr.Core.Boot(true, 0); hr.Core.FailSafe("test"); string stopped = hr.Core.Fault;
            string[] warnings = { charger, notApplied, noPerf, "Couldn't check the power", "Another app took over",
                "GPU setting not accepted", Identity.BiosWarning("F.14"), Identity.BiosWarning(""), stopped };
            foreach (string w in warnings)
                if (Hints.For(w) == null) { hinted = false; Console.WriteLine("  no hint for: " + w); }
            Check(hinted && Hints.For(null) == null && charger == "Performance needs the charger" && notApplied == "Eco not applied yet"
                && noPerf == "Performance didn't start" && stopped == "Stopped after an error" && Identity.BiosWarning("F.14") == "New BIOS, not tested yet",
                "every warning the panel can show is in plain words and has a 'what to do' line");
            // there is no support to send a log to; the doc's "What to do" column is the panel's text (checked when the
            // self-checks run from the repository, as build.cmd and CI do)
            bool noLog = true, docSame = true;
            foreach (string w in warnings) if ((Hints.For(w) ?? "").IndexOf("log", StringComparison.OrdinalIgnoreCase) >= 0) noLog = false;
            string doc = Path.Combine("docs", "troubleshooting.md");
            if (File.Exists(doc))
            {
                int rows = 0;
                foreach (string line in File.ReadAllLines(doc))
                {
                    if (!line.StartsWith("| `", StringComparison.Ordinal)) continue;
                    string[] cells = line.Split('|');
                    string message = cells[1].Trim(); message = message.Substring(1, message.IndexOf('`', 1) - 1);
                    rows++;
                    if (Hints.For(message) != cells[3].Trim()) { docSame = false; Console.WriteLine("  doc differs for: " + message); }
                }
                docSame &= rows == Hints.Count;
            }
            else Console.WriteLine("  (docs\\troubleshooting.md not here: the doc comparison is skipped)");
            Check(noLog && docSame, "warning hints: none asks for the log, and docs/troubleshooting.md shows the same 'what to do' text");
            Check(App.RefusalText(App.Unreadable) == "The laptop's identity could not be read.\r\n\r\nSalva OPM only runs on the HP OMEN 16-ap0 with board 8E35 and will close now."
                && App.RefusalText("This is not the HP OMEN 16-ap0 with board 8E35 (X, Y).").EndsWith("only runs on that laptop and will close now."),
                "refusal box: an unreadable identity names the laptop it runs on; another laptop's box keeps 'that laptop'");
            Check(App.MayWrite(null, false, true) && App.MayWrite(null, true, false) && !App.MayWrite(null, false, false)
                && !App.MayWrite("This is not the HP OMEN 16-ap0 with board 8E35 (X, Y).", false, true) && !App.MayWrite(App.Unreadable, true, true),
                "firmware gate (start-up and exit): only once the laptop is known to be this one; never on another laptop or with an unknown identity");

            bool fonts = Th.LoadFonts();
            Th.Init(1f);
            Check(fonts && Th.Title.FontFamily.Name == "Plus Jakarta Sans ExtraBold" && Th.Small.FontFamily.Name == "Plus Jakarta Sans SemiBold"
                && Th.Button.FontFamily.Name == "Plus Jakarta Sans ExtraBold" && Th.Card.FontFamily.Name == "Plus Jakarta Sans" && Th.Card.Bold,
                "theme fonts: the embedded Plus Jakarta Sans (SemiBold for the panel's lines and text, ExtraBold for the headers and the setup's buttons, Bold for the mode cards)");
            using (System.Drawing.Font segoe = new System.Drawing.Font("Segoe UI", 12f))
                Check(Th.Sp("a b", Th.Small) == "a  b" && Th.Sp("a b", segoe) == "a b",
                    "theme spaces: the hair space goes before the space, so a wrapped line never starts with it; other fonts keep plain spaces");

            // ---- the tray panel: the header with the status circle, the three mode cards, Exit
            Rig pr = new Rig(); pr.Core.Boot(true, 0);
            PanelState starting = App.StateOf(pr.Core, false, null), good = App.StateOf(pr.Core, true, null), clicked = App.StateOf(pr.Core, true, Mode.Performance);
            pr.Unplug(0);
            PanelState unplugged = App.StateOf(pr.Core, true, null);
            pr.Core.Select(Mode.Performance, 0);
            PanelState warned = App.StateOf(pr.Core, true, null);
            Rig back = new Rig(); back.Core.Boot(true, 0); back.Unplug(0); back.Plug(0);
            bool pluggedQuiet = App.StateOf(back.Core, true, null).Fault == null;
            pr.Core.FailSafe("test");
            PanelState halted = App.StateOf(pr.Core, true, null);
            Check(TrayPanel.StatusColor(starting) == Th.Sub && !TrayPanel.HasMessage(starting) && starting.Fault == null
                && TrayPanel.StatusColor(good) == Th.Ok && !TrayPanel.HasMessage(good) && good.Shown == Mode.Balanced && clicked.Shown == Mode.Performance
                && unplugged.Shown == Mode.Eco && unplugged.AutoEco && unplugged.Fault == Engine.NeedsCharger && TrayPanel.StatusColor(unplugged) == Th.Warn && TrayPanel.HasMessage(unplugged) && TrayPanel.CardName(unplugged, 0) == "Eco (auto)" && TrayPanel.CardName(good, 0) == "Eco"
                && !TrayPanel.Choosable(unplugged, 2) && TrayPanel.Choosable(unplugged, 0) && TrayPanel.Choosable(good, 2)
                && warned.Fault == charger && TrayPanel.StatusColor(warned) == Th.Warn && TrayPanel.HasMessage(warned)
                && halted.Fault == stopped && TrayPanel.StatusColor(halted) == Th.Danger && TrayPanel.HasMessage(halted) && pluggedQuiet
                && !TrayPanel.Choosable(halted, 0) && !TrayPanel.Choosable(halted, 1) && !TrayPanel.Choosable(halted, 2),
                "tray panel: the status circle grey while starting, green when all is well, amber with a warning, red after the fail safe (every card dimmed then), a message only when there is something to say; the clicked mode shows at once; 'Eco (auto)' when the app chose Eco; Performance only on the charger, and while it cannot run the circle says why (gone again once plugged in)");

            // the mouse: only the left button acts; a mode pressed and released on its card is chosen, Exit exits
            Th.Init(TrayPanel.Shrink);
            Mode panelChosen = (Mode)(-1); int panelExits = 0;
            using (TrayPanel panel = new TrayPanel())
            {
                panel.Choose = delegate(Mode m) { panelChosen = m; };
                panel.ExitApp = delegate { panelExits++; };
                panel.State = good;
                Func<int, System.Windows.Forms.MouseButtons, int, bool> click = delegate(int target, System.Windows.Forms.MouseButtons b, int releaseOn)
                {
                    panelChosen = (Mode)(-1);
                    int before = panelExits;
                    System.Drawing.Rectangle down = target == TrayPanel.ExitTarget ? TrayPanel.ExitRow() : TrayPanel.Card(target);
                    System.Drawing.Rectangle up = releaseOn == TrayPanel.ExitTarget ? TrayPanel.ExitRow() : TrayPanel.Card(releaseOn);
                    Press(panel, b, new System.Drawing.Point(down.X + down.Width / 2, down.Y + down.Height / 2), new System.Drawing.Point(up.X + up.Width / 2, up.Y + up.Height / 2));
                    return panelChosen != (Mode)(-1) || panelExits != before;
                };
                bool leftMode = click(0, System.Windows.Forms.MouseButtons.Left, 0) && panelChosen == Mode.Eco;
                bool rightMode = click(1, System.Windows.Forms.MouseButtons.Right, 1);
                bool slid = click(0, System.Windows.Forms.MouseButtons.Left, 1);
                bool rightExit = click(TrayPanel.ExitTarget, System.Windows.Forms.MouseButtons.Right, TrayPanel.ExitTarget);
                bool leftExit = click(TrayPanel.ExitTarget, System.Windows.Forms.MouseButtons.Left, TrayPanel.ExitTarget) && panelExits == 1;
                panel.State = unplugged;
                bool greyed = click(2, System.Windows.Forms.MouseButtons.Left, 2);
                Check(leftMode && !rightMode && !slid && !rightExit && leftExit && !greyed,
                    "tray panel: a left click on a mode chooses it, on Exit exits; a right click does nothing, nor a press on one card released on another, nor a click on Performance when it cannot run");
            }

            // drawn as the panel shows it, at 100 % and 125 %: the chosen card with the selected fill and the lavender ring; the
            // others grey; the status circle the same size and place with or without its "i", centred on the header's line
            bool look = true, circle = true, msg = true;
            foreach (float k in new float[] { 1f, 1.25f })
            {
                Th.Init(k * TrayPanel.Shrink);   // as the panel opens on a screen at that scale
                Func<PanelState, int, System.Drawing.Bitmap> draw = delegate(PanelState s, int hover)
                {
                    System.Drawing.Bitmap b = new System.Drawing.Bitmap(Th.D(TrayPanel.W), Th.D(TrayPanel.H));
                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b)) TrayPanel.Draw(g, s, hover, TrayPanel.Nothing, false);
                    return b;
                };
                Func<System.Drawing.Bitmap, System.Drawing.Rectangle> circleBox = delegate(System.Drawing.Bitmap b)
                {
                    System.Drawing.Point c = TrayPanel.StatusCentre;
                    int r = TrayPanel.StatusPx, x0 = 9999, y0 = 9999, x1 = -1, y1 = -1;
                    for (int y = c.Y - r; y <= c.Y + r; y++) for (int x = c.X - r; x <= c.X + r; x++)
                        if (b.GetPixel(x, y).ToArgb() != Th.Bg.ToArgb()) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
                    return x1 < 0 ? System.Drawing.Rectangle.Empty : new System.Drawing.Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
                };
                Func<System.Drawing.Color, System.Drawing.Color, bool> near = delegate(System.Drawing.Color p, System.Drawing.Color c)
                { return Math.Abs(p.R - c.R) + Math.Abs(p.G - c.G) + Math.Abs(p.B - c.B) < 40; };
                using (System.Drawing.Bitmap gb = draw(good, TrayPanel.Nothing))
                using (System.Drawing.Bitmap wb = draw(warned, TrayPanel.Nothing))
                using (System.Drawing.Bitmap hb = draw(warned, TrayPanel.StatusTarget))
                using (System.Drawing.Bitmap gh = draw(good, TrayPanel.StatusTarget))
                {
                    System.Drawing.Rectangle chosenCard = TrayPanel.Card(1), otherCard = TrayPanel.Card(0);
                    System.Drawing.Color fill = gb.GetPixel(chosenCard.X + Th.D(8), chosenCard.Y + chosenCard.Height / 2);
                    System.Drawing.Color ring = gb.GetPixel(chosenCard.X + chosenCard.Width / 2, chosenCard.Y);
                    System.Drawing.Color otherFill = gb.GetPixel(otherCard.X + Th.D(8), otherCard.Y + otherCard.Height / 2);
                    bool otherGrey = false, chosenWhite = false;
                    for (int y = otherCard.Y; y < otherCard.Bottom; y++) for (int x = otherCard.X; x < otherCard.Right; x++)
                    {
                        if (near(gb.GetPixel(x, y), Th.Sub)) otherGrey = true;
                        if (near(gb.GetPixel(x + chosenCard.X - otherCard.X, y), Th.TextHi)) chosenWhite = true;
                    }
                    if (fill.ToArgb() != Th.Selected.ToArgb() || !near(ring, Th.Accent) || otherFill.ToArgb() != Th.Surface.ToArgb() || !otherGrey || !chosenWhite)
                    { look = false; Console.WriteLine("  panel at " + k + ": chosen fill " + fill + ", ring " + ring + ", other fill " + otherFill + ", grey " + otherGrey + ", white " + chosenWhite); }

                    System.Drawing.Point c = TrayPanel.StatusCentre;
                    System.Drawing.Rectangle plain = circleBox(gb), info = circleBox(wb);
                    bool onLine = plain.Width == TrayPanel.StatusPx && plain.Height == TrayPanel.StatusPx && plain.X + plain.Width / 2 == c.X && plain.Y + plain.Height / 2 == c.Y;
                    if (plain != info || !onLine || gb.GetPixel(c.X, c.Y).ToArgb() != Th.Ok.ToArgb() || wb.GetPixel(c.X, c.Y).ToArgb() != Th.Bg.ToArgb()
                        || wb.GetPixel(c.X - TrayPanel.StatusPx / 2 + 1, c.Y).ToArgb() != Th.Warn.ToArgb())
                    { circle = false; Console.WriteLine("  status circle at " + k + ": plain " + plain + ", with i " + info + ", centre " + c + ", size " + TrayPanel.StatusPx); }

                    // the message only on the mouse over a circle with something to say, inside the panel
                    System.Drawing.Rectangle msgBox = TrayPanel.MessageBox(warned);
                    bool quiet = true;   // the mouse on a circle with nothing to say changes nothing
                    for (int y = msgBox.Y; y < msgBox.Bottom; y++) for (int x = msgBox.X; x < msgBox.Right; x++) if (gh.GetPixel(x, y) != gb.GetPixel(x, y)) quiet = false;
                    if (!near(hb.GetPixel(msgBox.X + msgBox.Width / 2, msgBox.Y), Th.Border) || gb.GetPixel(msgBox.X + msgBox.Width / 2, msgBox.Y).ToArgb() != Th.Bg.ToArgb() || !quiet)
                    { msg = false; Console.WriteLine("  status message at " + k + ": msgBox " + msgBox + ", quiet " + quiet); }
                }
                foreach (string w in warnings)
                {
                    PanelState s = good; s.Fault = w;
                    System.Drawing.Rectangle msgBox = TrayPanel.MessageBox(s);
                    if (msgBox.X < TrayPanel.EdgeL || msgBox.Right > TrayPanel.EdgeR || msgBox.Bottom > Th.D(TrayPanel.H) - Th.D(4)) { msg = false; Console.WriteLine("  message too big at " + k + ": " + w + " " + msgBox); }
                }
                foreach (int i in new int[] { 0, 1, 2 })
                    if (Th.Measure(TrayPanel.CardName(unplugged, i), Th.Card).Width > TrayPanel.Card(i).Width - Th.D(16)) { look = false; Console.WriteLine("  card name too wide at " + k); }
            }
            // alignment, by the drawn ink: the logo, the cards, the lines and the door start on the left edge line; the status
            // circle, the cards and the lines end on the right one; the logo and the circle are centred on the header's middle
            // line, the door on Exit's; each card's icon and name are centred in it, across and from top to bottom
            bool lined = true;
            foreach (float k in new float[] { 1f, 1.25f })
            {
                Th.Init(k * TrayPanel.Shrink);
                using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(Th.D(TrayPanel.W), Th.D(TrayPanel.H)))
                {
                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b)) TrayPanel.Draw(g, good, TrayPanel.Nothing, TrayPanel.Nothing, true);
                    Func<System.Drawing.Rectangle, Func<System.Drawing.Color, bool>, System.Drawing.Rectangle> inkIn = delegate(System.Drawing.Rectangle area, Func<System.Drawing.Color, bool> inked)
                    {
                        int x0 = 99999, y0 = 99999, x1 = -1, y1 = -1;
                        for (int y = Math.Max(0, area.Top); y < Math.Min(b.Height, area.Bottom); y++)
                            for (int x = Math.Max(0, area.Left); x < Math.Min(b.Width, area.Right); x++)
                                if (inked(b.GetPixel(x, y))) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
                        return x1 < 0 ? System.Drawing.Rectangle.Empty : new System.Drawing.Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
                    };
                    Func<System.Drawing.Color, bool> notBg = delegate(System.Drawing.Color p) { return p.ToArgb() != Th.Bg.ToArgb(); };
                    int left = TrayPanel.EdgeL, right = TrayPanel.EdgeR, hm = Th.D(TrayPanel.HeaderMid), em = Th.D(TrayPanel.ExitMid), l1 = Th.D(TrayPanel.Line1), l2 = Th.D(TrayPanel.Line2);
                    System.Drawing.Rectangle logo = inkIn(new System.Drawing.Rectangle(0, 0, TrayPanel.NameX - 2, l1), notBg);
                    System.Drawing.Rectangle dot = inkIn(new System.Drawing.Rectangle(right - TrayPanel.StatusPx - Th.D(6), 0, TrayPanel.StatusPx + Th.D(12), l1), notBg);
                    System.Drawing.Rectangle door = inkIn(new System.Drawing.Rectangle(0, l2 + 1, TrayPanel.ExitTextX - 2, b.Height - l2 - 1), notBg);
                    System.Drawing.Rectangle line = inkIn(new System.Drawing.Rectangle(0, l1, b.Width, 1), notBg);
                    bool ok = logo.Left == left && logo.Top + logo.Bottom - 1 == 2 * hm
                        && dot.Right == right && dot.Top + dot.Bottom - 1 == 2 * hm
                        && door.Left == left && Math.Abs(door.Top + door.Bottom - 1 - 2 * em) <= 1
                        && line.Left == left && line.Right == right && TrayPanel.Card(0).Left == left && TrayPanel.Card(2).Right == right
                        && 2 * TrayPanel.HeaderMid == TrayPanel.Line1 && TrayPanel.ExitMid - TrayPanel.Line2 == TrayPanel.H - TrayPanel.ExitMid;
                    if (!ok) Console.WriteLine("  panel edges at " + k + ": left " + left + ", right " + right + ", logo " + logo + ", circle " + dot + ", door " + door + ", line " + line + ", header line " + hm + ", exit line " + em);
                    for (int i = 0; i < 3; i++)
                    {
                        System.Drawing.Rectangle cell = TrayPanel.Card(i), inner = System.Drawing.Rectangle.Inflate(cell, -Th.D(4), -Th.D(4));
                        System.Drawing.Color fill = b.GetPixel(inner.Left, inner.Top);
                        // ink as Th.TextInk counts it: over 38 % of the way from the fill to the full colour
                        int full = 0;
                        for (int y = inner.Top; y < inner.Bottom; y++) for (int x = inner.Left; x < inner.Right; x++)
                        { System.Drawing.Color p = b.GetPixel(x, y); full = Math.Max(full, Math.Abs(p.R - fill.R) + Math.Abs(p.G - fill.G) + Math.Abs(p.B - fill.B)); }
                        Func<System.Drawing.Color, bool> drawn = delegate(System.Drawing.Color p) { return Math.Abs(p.R - fill.R) + Math.Abs(p.G - fill.G) + Math.Abs(p.B - fill.B) > full * 0.38; };
                        System.Drawing.Rectangle group = inkIn(inner, drawn);
                        int m = Th.D(TrayPanel.IconSize);
                        System.Drawing.Rectangle icon = inkIn(new System.Drawing.Rectangle(inner.Left, group.Top, inner.Width, m), drawn);
                        int top = group.Top - cell.Top, bottom = cell.Bottom - group.Bottom, gl = group.Left - cell.Left, gr = cell.Right - group.Right,
                            il = icon.Left - cell.Left, ir = cell.Right - icon.Right;
                        if (group.IsEmpty || Math.Abs(top - bottom) > 1 || Math.Abs(gl - gr) > 1 || Math.Abs(il - ir) > 1)
                        { ok = false; Console.WriteLine("  card " + i + " at " + k + ": " + cell + ", icon and name " + group + " (top " + top + ", bottom " + bottom + ", left " + gl + ", right " + gr + "), icon " + icon + " (left " + il + ", right " + ir + ")"); }
                    }
                    if (!ok) lined = false;
                }
            }
            Check(lined, "tray panel alignment: the logo, cards, lines and door on the left edge line, the status circle, cards and lines on the right one; the logo and the circle centred on the header's middle line (as much room above it as below), the door on Exit's; each card's icon and name centred in it across and from top to bottom (100 % and 125 %)");
            Th.Init(1f);
            bool icons = true;
            foreach (string kind in TrayPanel.Icons)
                using (System.IO.Stream st = typeof(Th).Assembly.GetManifestResourceStream("SalvaOPM.icon-" + kind + ".png")) if (st == null) icons = false;
            Check(look && icons, "tray panel: the old window's cards (leaf, scales, bolt above the name; grey, white when chosen; the chosen one in the selected fill with the lavender ring), every name inside its card (100 % and 125 %)");
            Check(circle, "tray panel: the status circle is the same size and place with or without its 'i' (odd, centred on the header's line), green when all is well, amber with the 'i' cut out of it (100 % and 125 %)");
            Check(msg, "tray panel: the message shows only with the mouse on a circle that has something to say, and every warning's message fits inside the panel (100 % and 125 %)");

            System.Drawing.Size ps = new System.Drawing.Size(490, 228);
            System.Drawing.Rectangle work = new System.Drawing.Rectangle(0, 0, 1920, 1032);
            Check(TrayPanel.Place(new System.Drawing.Point(1800, 1050), ps, work, 12) == new System.Drawing.Point(1418, 792)
                && TrayPanel.Place(new System.Drawing.Point(900, 1050), ps, work, 12) == new System.Drawing.Point(655, 792)
                && TrayPanel.Place(new System.Drawing.Point(1800, 10), ps, new System.Drawing.Rectangle(0, 48, 1920, 1032), 12) == new System.Drawing.Point(1418, 60),
                "tray panel: it opens above the tray icon, 12 px inside the screen (under a taskbar at the top), never off the screen");
            using (System.Windows.Forms.NotifyIcon icon = new System.Windows.Forms.NotifyIcon())
                Check(App.AllowTaskbarCreated(icon),
                    "tray icon: Explorer's 'taskbar created' message may reach the elevated app, so an icon added before the taskbar was ready (logon) comes back");

            bool centred = true;
            foreach (System.Drawing.Font f in new System.Drawing.Font[] { Th.Title, Th.Small, Th.Button })
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(120, 100))
                {
                    using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(bmp))
                    {
                        gr.Clear(System.Drawing.Color.Black);
                        Th.TextMid(gr, "H", f, System.Drawing.Color.White, 10, 50);
                    }
                    int top = -1, bottom = -1;
                    for (int y = 0; y < bmp.Height; y++)
                        for (int x = 0; x < bmp.Width; x++)
                            if (bmp.GetPixel(x, y).G > 128) { if (top < 0) top = y; bottom = y; break; }
                    if (top < 0 || Math.Abs((top + bottom + 1) / 2.0 - 50) > 1) { centred = false; Console.WriteLine("  off centre: " + f.Name + " " + top + ".." + bottom); }
                }
            Check(centred, "one centre line: the capitals of every theme font are centred within 1 px of the line they are placed on (a panel line and its mark)");
            bool measured = true;
            foreach (System.Drawing.Font f in new System.Drawing.Font[] { Th.Title, Th.Small, Th.Button })
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(300, 100))
                {
                    using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(bmp))
                    {
                        gr.Clear(System.Drawing.Color.Black);
                        Th.Text(gr, "All good", f, System.Drawing.Color.White, 10, 10);
                    }
                    int right = -1;
                    for (int x = 0; x < bmp.Width; x++) for (int y = 0; y < bmp.Height; y++) if (bmp.GetPixel(x, y).G > 100) { right = x; break; }
                    int w = Th.Measure("All good", f).Width;
                    if (right < 0 || 10 + w < right || 10 + w > right + Th.D(6)) { measured = false; Console.WriteLine("  measure " + f.Name + ": " + w + ", ink to " + (right - 10)); }
                }
            Check(measured, "text width: Measure matches the drawn text (the panel's text and the setup's centred text)");

            double worstNormal = Math.Min(Oklab(Th.Ok, Th.Warn), Oklab(Th.Warn, Th.Danger));
            Check(worstNormal >= 15, "status colours: green, amber and red stay apart (OKLab distance " + worstNormal.ToString("0.0") + ")");
            // one colour per job: no near-twins in the theme
            double closest = double.MaxValue; string twins = "";
            System.Reflection.FieldInfo[] themed = typeof(Th).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            for (int i = 0; i < themed.Length; i++)
                for (int j = i + 1; j < themed.Length; j++)
                    if (themed[i].FieldType == typeof(System.Drawing.Color) && themed[j].FieldType == typeof(System.Drawing.Color))
                    {
                        double d = Oklab((System.Drawing.Color)themed[i].GetValue(null), (System.Drawing.Color)themed[j].GetValue(null));
                        if (d < closest) { closest = d; twins = themed[i].Name + " and " + themed[j].Name; }
                    }
            Check(closest >= 4.5, "theme colours: no near-twins, one colour per job (closest: " + twins + ", OKLab " + closest.ToString("0.0") + ")");
            Th.Init(1.25f);
            bool pixels = Th.Small.Unit == System.Drawing.GraphicsUnit.Pixel && Math.Abs(Th.Small.Size - 9.75f * 96f / 72f * 1.25f) < 0.01f
                && Th.Title.Unit == System.Drawing.GraphicsUnit.Pixel && Th.D(100) == 125;
            Th.Init(1f);   // the setup checks below use the 96 DPI layout
            Check(pixels, "screen scale: fonts in pixels for the screen's own scale (125 %: 9.75 pt -> 16.25 px), layout scaled with them");

            System.Reflection.AssemblyFileVersionAttribute fileVersion = (System.Reflection.AssemblyFileVersionAttribute)Attribute.GetCustomAttribute(typeof(Setup).Assembly, typeof(System.Reflection.AssemblyFileVersionAttribute));
            System.Reflection.AssemblyTitleAttribute title = (System.Reflection.AssemblyTitleAttribute)Attribute.GetCustomAttribute(typeof(Setup).Assembly, typeof(System.Reflection.AssemblyTitleAttribute));
            System.Reflection.AssemblyCopyrightAttribute copyright = (System.Reflection.AssemblyCopyrightAttribute)Attribute.GetCustomAttribute(typeof(Setup).Assembly, typeof(System.Reflection.AssemblyCopyrightAttribute));
            Check(fileVersion != null && fileVersion.Version == Setup.Version && typeof(Setup).Assembly.GetName().Version.ToString(3) == Setup.Version
                && title != null && title.Title == "Salva OPM"
                && copyright != null && copyright.Copyright == "Copyright (C) 2026 127salva",
                "the exe's Properties show its name, version (Setup.Version) and copyright");

            // the setup window: the name's capitals on the logo's centre line, 10 px after it, and nothing after the name (no
            // version); every result in the list's place
            double titleMid, afterName;
            int setupGap, nameX = Th.HeaderNameX(SetupForm.Edge);
            using (SetupForm sf = new SetupForm())
            using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(sf.ClientSize.Width, sf.ClientSize.Height))
            {
                using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(bmp))
                    typeof(SetupForm).GetMethod("OnPaint", NonPublic).Invoke(sf, new object[] { new System.Windows.Forms.PaintEventArgs(gr, new System.Drawing.Rectangle(System.Drawing.Point.Empty, bmp.Size)) });
                Func<int, int, double> inkMid = delegate(int left, int right)
                {
                    int top = -1, bottom = -1;
                    for (int y = 0; y < Th.D(80); y++)
                        for (int x = left; x < right; x++)
                            if (bmp.GetPixel(x, y).G > 60) { if (top < 0) top = y; bottom = y; break; }
                    return top < 0 ? -100 : (top + bottom + 1) / 2.0;
                };
                titleMid = inkMid(nameX, nameX + Th.Measure("S", Th.Title).Width);                         // a capital: "S"
                afterName = inkMid(nameX + Th.Measure("Salva OPM", Th.Title).Width + Th.D(4), bmp.Width);    // -100: no ink at all
                // the blank columns between the logo and the name, on the header's centre line
                int mid = Th.D(SetupForm.HeaderMid);
                Func<int, bool> inked = delegate(int x)
                {
                    for (int y = mid - Th.D(3); y <= mid + Th.D(3); y++) { System.Drawing.Color p = bmp.GetPixel(x, y); if (Math.Max(p.R, Math.Max(p.G, p.B)) > 60) return true; }
                    return false;
                };
                int x0 = 0;
                while (x0 < bmp.Width && !inked(x0)) x0++;   // the logo
                while (x0 < bmp.Width && inked(x0)) x0++;
                int x1 = x0;
                while (x1 < bmp.Width && !inked(x1)) x1++;   // the name
                setupGap = x1 - x0;
            }
            Check(Math.Abs(titleMid - Th.D(SetupForm.HeaderMid)) <= 1 && afterName == -100 && Math.Abs(setupGap - Th.D(10)) <= 2,
                "setup window: the name sits on the logo's centre line, about 10 px after it (" + setupGap + " px), with no version after it");
            Check(SetupForm.Edge == 20 && SetupForm.HalfW * 2 + SetupForm.Gap == SetupForm.ContentW && SetupForm.ListTop - (SetupForm.HeaderMid + 16) == 24,
                "setup window spacing: a 20 px edge, 24 px under its header, its buttons 16 px apart");
            string report = "OK       64-bit Windows\r\nOK       WMI service (Winmgmt) running\r\nOK       Task Scheduler service (Schedule) running\r\n"
                + "MISSING  OMEN 16-ap0 with board 8E35 (found: OMEN by HP Gaming Laptop 16-xx0xxx, 8C78)\r\nOK       Windows ACPI-WMI mapper device (ACPI\\PNP0C14)\r\n"
                + "MISSING  HP BIOS WMI interface (root\\wmi hpqBIntM)\r\n";
            string notInstalled = Setup.NotInstalledMessage(report);
            Check(notInstalled == "Not installed. Missing:\r\nOMEN 16-ap0 with board 8E35 (found: OMEN by HP Gaming Laptop 16-xx0xxx, 8C78)\r\nHP BIOS WMI interface (root\\wmi hpqBIntM)",
                "setup: 'Not installed' lists only what is missing");
            List<string> results = new List<string> { Setup.RemovedMessage, notInstalled, "Installing… (approve the admin prompt)", Setup.ResultMessage(true), Setup.ResultMessage(false) };
            System.Drawing.Rectangle box = SetupForm.StatusBox;
            bool fit = box.Bottom <= Th.D(SetupForm.ButtonsTop);
            using (System.Drawing.Bitmap one = new System.Drawing.Bitmap(1, 1))
            using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(one))   // a 96-DPI surface, as the theme measures
                foreach (string r in results)
                {
                    int tall = System.Windows.Forms.TextRenderer.MeasureText(gr, Th.Sp(r, Th.Small), Th.Small, new System.Drawing.Size(box.Width, int.MaxValue),
                        System.Windows.Forms.TextFormatFlags.WordBreak | System.Windows.Forms.TextFormatFlags.NoPrefix).Height;
                    if (tall > box.Height) { fit = false; Console.WriteLine("  setup result too tall (" + tall + " > " + box.Height + "): " + r); }
                }
            Check(fit, "setup window: every progress and result message fits the list's place, above the buttons");
            // the setup's buttons: the main one with the chosen look (its fill, a lavender ring), the other plain, rounded;
            // while working both dimmed, without the ring
            bool cardButtons = true;
            foreach (int state in new int[] { 0, 1, 2 })   // main, other, main while working
            {
                CardButton made = new CardButton();
                made.Primary = state != 1; made.Enabled = state != 2; made.Text = "Update";
                using (CardButton cb = made)
                using (System.Drawing.Bitmap bmp = Painted(cb, Th.D(216), Th.D(44)))
                {
                    System.Drawing.Color top = bmp.GetPixel(bmp.Width / 2, 0), inside = bmp.GetPixel(Th.D(10), bmp.Height / 2), corner = bmp.GetPixel(0, 0);
                    System.Drawing.Color wantTop = state == 0 ? Th.Accent : Th.Border, wantInside = state == 0 ? Th.Selected : Th.Surface;
                    if (top.ToArgb() != wantTop.ToArgb() || inside.ToArgb() != wantInside.ToArgb() || corner.ToArgb() != Th.Bg.ToArgb())
                    { cardButtons = false; Console.WriteLine("  setup button " + state + ": edge " + top + ", fill " + inside + ", corner " + corner); }
                }
            }
            Check(cardButtons && CardButton.TextFor(true, true, false) == Th.TextHi && CardButton.TextFor(false, true, false) == Th.Sub && CardButton.TextFor(false, false, true) == Th.Section,
                "setup window: the main button with a lavender ring, the other plain, both rounded; dimmed while working");

            // the hardware thread: jobs with the same key collapse into the last one, in order; an exception reaches the callback
            List<string> ran = new List<string>();
            Exception seen = null;
            bool waited;
            using (HardwareThread hw = new HardwareThread(new object(), delegate(Exception e) { seen = e; }))
            {
                ManualResetEvent hold = new ManualResetEvent(false);
                hw.Post("gate", delegate { hold.WaitOne(5000); });
                hw.Post("mode", delegate { ran.Add("mode1"); });
                hw.Post("mode", delegate { ran.Add("mode2"); });
                hw.Post("tick", delegate { ran.Add("tick"); });
                hw.Post("mode", delegate { ran.Add("mode3"); });
                hold.Set();
                hw.Post("boom", delegate { throw new InvalidOperationException("test"); });
                waited = hw.RunAndWait(delegate { ran.Add("last"); }, 5000);
            }
            Check(waited && string.Join(",", ran.ToArray()) == "mode3,tick,last" && seen != null,
                "hardware thread: fast clicks collapse into the last choice, in order; a failing job reaches the fail safe and the thread goes on");
            // the tray's late update (a fail safe's Changed can reach the tray while its job still holds the engine)
            object gate = new object();
            int afters = 0;
            bool gateHeld = false;
            using (HardwareThread hw = new HardwareThread(gate, delegate(Exception e) { }))
            {
                hw.AfterJob = delegate { Interlocked.Increment(ref afters); if (Monitor.IsEntered(gate)) gateHeld = true; };
                hw.Post("boom", delegate { throw new InvalidOperationException("test"); });
                hw.RunAndWait(delegate { }, 5000);
                hw.RunAndWait(delegate { }, 5000);   // the jobs before it and their AfterJob have run
            }
            Check(afters >= 2 && !gateHeld, "hardware thread: after every job, a failed one too, AfterJob runs with the engine free (the tray's skipped update comes again)");
            Exception late = null;
            bool timedOut, after;
            using (HardwareThread hw = new HardwareThread(new object(), delegate(Exception e) { late = e; }))
            {
                timedOut = !hw.RunAndWait(delegate { Thread.Sleep(300); }, 50);   // an exit job slower than its wait (a WMI hang)
                after = hw.RunAndWait(delegate { }, 5000);                         // ... which has ended by now
            }
            Check(timedOut && after && late == null, "hardware thread: a job that outlives its wait (a slow exit) ends without an error, so no fail safe");
        }
    }
}
