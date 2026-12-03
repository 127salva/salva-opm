// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 127salva
// Portions adapted from Ohman (https://github.com/P4R1H/Ohman), GPL-3.0-or-later.

using System;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;

namespace SalvaOPM
{
    /// <summary>The one reading the app takes: the GPU load, an input of the Performance governor's battery-drain rule.
    /// Poll() is called from the engine's tick in Performance only.</summary>
    public interface ISensors : IDisposable
    {
        void Poll();
        double GpuLoad { get; }       // percent; NaN unknown (counts as busy)
        string GpuStatus { get; }
    }

    public sealed class SimSensors : ISensors
    {
        public double Load = 3;
        public bool Asleep;
        public void Poll() { }
        public double GpuLoad { get { return Asleep ? 0 : Load; } }
        public string GpuStatus { get { return "simulated"; } }
        public void Dispose() { }
    }

    /// <summary>The NVIDIA GPU's load through the driver's own nvml.dll, skipped while the GPU sleeps in D3 (reading it would
    /// wake it; asleep means idle).</summary>
    public sealed class SystemSensors : ISensors
    {
        private string _gpuStatus = "not started";
        private double _gpuLoad = double.NaN;
        private string _nvDevice;   // null until WMI names the NVIDIA GPU (looked up again once a minute in Poll)
        private long _nextLookupMs;
        private int _quiet;
        private long _nextGpuMs;

        public double GpuLoad { get { return _gpuLoad; } }
        public string GpuStatus { get { return _gpuStatus; } }

        public SystemSensors()
        {
            _nvDevice = FindNvidiaDevice();
            if (_nvDevice == null) _gpuStatus = "no NVIDIA GPU found";
            _nextLookupMs = DateTime.UtcNow.Ticks / 10000 + 60000;
        }

        public void Poll()
        {
            long now = DateTime.UtcNow.Ticks / 10000;
            if (_nvDevice == null && now >= _nextLookupMs)   // WMI may not answer yet at logon
            {
                _nextLookupMs = now + 60000;
                _nvDevice = FindNvidiaDevice();
            }
            if (_nvDevice == null || _nvmlGone) { _gpuLoad = double.NaN; return; }
            if (Asleep())
            {
                CloseNvml();
                _asleep = true; _gpuLoad = 0;
                _gpuStatus = "NVIDIA GPU asleep";
                return;
            }
            if (_asleep) { _asleep = false; _nextGpuMs = 0; }   // just woke up: read it now
            if (now < _nextGpuMs) return;                      // an idle GPU is read every 30 s, a busy one every tick
            try
            {
                if (!_nvmlLoaded)
                {
                    string dll = Path.Combine(Environment.SystemDirectory, "nvml.dll");   // full path first: never a dll planted next to the exe
                    if (!File.Exists(dll) || LoadLibraryW(dll) == IntPtr.Zero) { _nvmlGone = true; _gpuStatus = "nvml.dll not found"; return; }
                    _nvmlLoaded = true;
                }
                if (!_nvmlOpen)
                {
                    if (nvmlInit_v2() != 0) throw new InvalidOperationException("NVML init failed");
                    _nvmlOpen = true;
                    if (nvmlDeviceGetHandleByIndex_v2(0, out _dev) != 0) throw new InvalidOperationException("NVML device not found");
                }
                NvmlUtil u;
                _gpuLoad = nvmlDeviceGetUtilizationRates(_dev, out u) == 0 && u.Gpu <= 100 ? u.Gpu : double.NaN;
                _gpuStatus = "NVML";
                bool busy = double.IsNaN(_gpuLoad) || _gpuLoad > 1;
                _quiet = busy ? 0 : Math.Min(_quiet + 1, 100);
                if (_quiet >= 3) { CloseNvml(); _nextGpuMs = now + 30000; }   // let an idle GPU go back to sleep
                else _nextGpuMs = 0;
            }
            catch (Exception e)
            {
                CloseNvml();
                _gpuLoad = double.NaN;   // unknown counts as busy for the Performance rules, never a stale idle reading
                _gpuStatus = e.Message;
                _nextGpuMs = now + 30000;
            }
        }

        /// <summary>The NVIDIA GPU's device id (for the asleep check); null when none answers.</summary>
        private static string FindNvidiaDevice()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(new ManagementScope(@"root\cimv2"), new ObjectQuery("SELECT PNPDeviceID FROM Win32_VideoController"), WmiFirmware.Bounded()))
                    foreach (ManagementObject m in s.Get())
                    {
                        string id = m["PNPDeviceID"] as string;
                        if (id != null && id.IndexOf("VEN_10DE", StringComparison.OrdinalIgnoreCase) >= 0) return id;
                    }
            }
            catch (Exception) { }
            return null;
        }

        [StructLayout(LayoutKind.Sequential)] private struct DevPropKey { public Guid Fmtid; public uint Pid; }
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out uint inst, string id, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_PropertyW(uint inst, ref DevPropKey key, out uint type, byte[] buf, ref uint size, uint flags);

        private bool _asleep;

        /// <summary>Windows' own device record, which does not wake the GPU: DEVPKEY_Device_PowerData, PD_MostRecentPowerState 4 = D3.</summary>
        private bool Asleep()
        {
            try
            {
                uint inst;
                if (CM_Locate_DevNodeW(out inst, _nvDevice, 0) != 0) return false;
                DevPropKey key = new DevPropKey();
                key.Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
                key.Pid = 32;
                byte[] buf = new byte[64];
                uint type, size = (uint)buf.Length;
                if (CM_Get_DevNode_PropertyW(inst, ref key, out type, buf, ref size, 0) != 0 || size < 8) return false;
                return BitConverter.ToInt32(buf, 4) == 4;
            }
            catch (Exception) { return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryW(string path);
        [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] private static extern int nvmlShutdown();
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [StructLayout(LayoutKind.Sequential)] private struct NvmlUtil { public uint Gpu, Memory; }
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtil util);

        private bool _nvmlLoaded, _nvmlGone, _nvmlOpen;
        private IntPtr _dev;

        private void CloseNvml()
        {
            if (!_nvmlOpen) return;
            try { nvmlShutdown(); } catch (Exception) { }
            _nvmlOpen = false;
        }

        public void Dispose() { CloseNvml(); }
    }
}
