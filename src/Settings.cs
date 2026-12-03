// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 127salva

using System;
using System.IO;
using System.Text;

namespace SalvaOPM
{
    /// <summary>
    /// Everything the app keeps on disk: %ProgramData%\SalvaOPM\state.txt (key=value lines), validated on load,
    /// written atomically (temp file, then replace). Unknown keys (the fan choices and curve of older versions) are ignored
    /// and dropped at the next save.
    ///  savedMode       Eco or Balanced (Performance is saved as Balanced)
    ///  baselineTdp     concurrent TDP read before the first Performance write, restored when leaving Performance
    ///  factoryGpu      GPU record read before the app's first GPU write, put back by uninstall
    ///  oghServiceStart the HP service's start mode before the first install (Auto, Manual, Disabled), put back by uninstall
    /// </summary>
    public sealed class Settings
    {
        public Mode SavedMode = Mode.Balanced;
        public int BaselineTdp = -1;
        public byte[] FactoryGpu;
        public string OghServiceStart;

        private readonly string _path;

        public Settings(string directory) { _path = Path.Combine(directory, "state.txt"); }

        public static string DefaultDirectory()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SalvaOPM");
        }

        public static Settings Load(string directory)
        {
            Settings s = new Settings(directory);
            try
            {
                if (!File.Exists(s._path)) return s;
                foreach (string raw in File.ReadAllLines(s._path))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = raw.Substring(0, eq).Trim();
                    string val = raw.Substring(eq + 1).Trim();
                    int v;
                    if (key == "savedMode") s.SavedMode = val == "Eco" ? Mode.Eco : Mode.Balanced;
                    else if (key == "baselineTdp") { if (int.TryParse(val, out v) && v >= HpBios.TdpMin && v <= HpBios.TdpMax) s.BaselineTdp = v; }
                    else if (key == "factoryGpu") s.FactoryGpu = ParseRecord(val);
                    else if (key == "oghServiceStart") { if (val == "Auto" || val == "Manual" || val == "Disabled") s.OghServiceStart = val; }
                }
            }
            catch (Exception) { /* unreadable file: defaults */ }
            return s;
        }

        /// <summary>A GPU record the app could legally write back, or null.</summary>
        public static byte[] ParseRecord(string val)
        {
            string[] parts = val.Split('-');
            if (parts.Length != 4) return null;
            byte[] b = new byte[4];
            for (int i = 0; i < 4; i++) { if (!byte.TryParse(parts[i], System.Globalization.NumberStyles.HexNumber, null, out b[i])) return null; }
            return HpBios.IsLegalGpu(b) ? b : null;
        }

        public bool Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                StringBuilder sb = new StringBuilder();
                sb.Append("savedMode=").Append(SavedMode == Mode.Eco ? "Eco" : "Balanced").Append("\r\n");
                if (BaselineTdp >= 0) sb.Append("baselineTdp=").Append(BaselineTdp).Append("\r\n");
                if (FactoryGpu != null) sb.Append("factoryGpu=").Append(BitConverter.ToString(FactoryGpu)).Append("\r\n");
                if (OghServiceStart != null) sb.Append("oghServiceStart=").Append(OghServiceStart).Append("\r\n");
                string tmp = _path + ".tmp";
                byte[] data = Encoding.ASCII.GetBytes(sb.ToString());
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                {
                    fs.Write(data, 0, data.Length);
                    fs.Flush(true);   // on the disk before it replaces state.txt: a power cut cannot leave an empty file
                }
                if (File.Exists(_path)) File.Replace(tmp, _path, null);
                else File.Move(tmp, _path);
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
