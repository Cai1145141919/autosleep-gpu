// ============================================================
//  dGPU AutoSleep 独显自动休眠
//  版权所有 (c) 2026 高楼探险者（B站：高楼探险者 ｜ 酷安：神123456）
//  原始来源：https://github.com/Cai1145141919/autosleep-gpu
//  本文件受「署名许可」保护：使用/修改/再分发必须保留上述署名与来源，不得移除。
// ============================================================
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AutosleepGpu
{
    /// <summary>配置 / 日志 / 电源状态。</summary>
    internal static class AppPaths
    {
        private static string _root;

        public static string Root
        {
            get
            {
                if (_root == null) _root = Resolve();
                return _root;
            }
        }

        public static string ConfigFile { get { return Path.Combine(Root, "config.ini"); } }
        public static string LogFile { get { return Path.Combine(Root, "autosleep.log"); } }

        private static string Resolve()
        {
            string[] candidates = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AutosleepGpu"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutosleepGpu"),
                Path.Combine(Path.GetTempPath(), "AutosleepGpu")
            };
            foreach (string c in candidates)
            {
                try
                {
                    Directory.CreateDirectory(c);
                    string probe = Path.Combine(c, ".probe");
                    File.WriteAllText(probe, "ok");
                    File.Delete(probe);
                    return c;
                }
                catch { }
            }
            return Path.GetTempPath();
        }
    }

    internal static class Log
    {
        private const long MaxBytes = 512 * 1024;
        private static readonly object Gate = new object();

        public static void Write(string message)
        {
            lock (Gate)
            {
                try
                {
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                                  + "  " + message + Environment.NewLine;
                    FileInfo fi = new FileInfo(AppPaths.LogFile);
                    if (fi.Exists && fi.Length > MaxBytes)
                    {
                        string bak = AppPaths.LogFile + ".1";
                        try
                        {
                            if (File.Exists(bak)) File.Delete(bak);
                            File.Move(AppPaths.LogFile, bak);
                        }
                        catch { }
                    }
                    File.AppendAllText(AppPaths.LogFile, line, new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }

    internal static class PowerState
    {
        /// <summary>true=插电(交流)；false=电池；null=读取失败</summary>
        public static bool? IsOnAc()
        {
            Native.SYSTEM_POWER_STATUS s;
            if (!Native.GetSystemPowerStatus(out s)) return null;
            if (s.ACLineStatus == 1) return true;
            if (s.ACLineStatus == 0) return false;
            return null;
        }

        public static int BatteryPercent()
        {
            Native.SYSTEM_POWER_STATUS s;
            if (!Native.GetSystemPowerStatus(out s)) return -1;
            return s.BatteryLifePercent == 255 ? -1 : s.BatteryLifePercent;
        }
    }

    internal sealed class AppConfig
    {
        public string DgpuId;
        public string IgpuId;
        public string DgpuName;
        public string IgpuName;
        public int OriginalRefresh;
        public string LastState = "";
        public bool AutoStartConfigured;
        /// <summary>电池模式下是否真的把刷新率降过（用于决定插电时要不要恢复）</summary>
        public bool RefreshLowered;

        public bool Configured
        {
            get { return !string.IsNullOrEmpty(DgpuId) && !string.IsNullOrEmpty(IgpuId); }
        }

        public static AppConfig Load()
        {
            return Load(AppPaths.ConfigFile);
        }

        public static AppConfig Load(string path)
        {
            AppConfig c = new AppConfig();
            try
            {
                if (!File.Exists(path)) return c;
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("[")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "dgpu": c.DgpuId = v; break;
                        case "igpu": c.IgpuId = v; break;
                        case "dgpu_name": c.DgpuName = v; break;
                        case "igpu_name": c.IgpuName = v; break;
                        case "original_refresh":
                            int hz;
                            if (int.TryParse(v, out hz)) c.OriginalRefresh = hz;
                            break;
                        case "last_state": c.LastState = v; break;
                        case "autostart": c.AutoStartConfigured = (v == "1"); break;
                        case "refresh_lowered": c.RefreshLowered = (v == "1"); break;
                    }
                }
            }
            catch (Exception ex) { Log.Write("读取配置失败: " + ex.Message); }
            return c;
        }

        public void Save()
        {
            Save(AppPaths.ConfigFile);
        }

        public void Save(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# 独显Autosleep 配置文件（自动生成，可手动编辑）");
            sb.AppendLine("[devices]");
            sb.AppendLine("dgpu=" + (DgpuId ?? ""));
            sb.AppendLine("igpu=" + (IgpuId ?? ""));
            sb.AppendLine("dgpu_name=" + (DgpuName ?? ""));
            sb.AppendLine("igpu_name=" + (IgpuName ?? ""));
            sb.AppendLine("[display]");
            sb.AppendLine("original_refresh=" + OriginalRefresh.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("[state]");
            sb.AppendLine("last_state=" + (LastState ?? ""));
            sb.AppendLine("autostart=" + (AutoStartConfigured ? "1" : "0"));
            sb.AppendLine("refresh_lowered=" + (RefreshLowered ? "1" : "0"));
            try
            {
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Write("写入配置失败: " + ex.Message); }
        }
    }
}
