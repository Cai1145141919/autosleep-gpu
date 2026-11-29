// ============================================================
//  dGPU AutoSleep 独显自动休眠
//  版权所有 (c) 2026 高楼探险者（B站：高楼探险者 ｜ 酷安：神123456）
//  原始来源：https://github.com/Cai1145141919/autosleep-gpu
//  本文件受「署名许可」保护：使用/修改/再分发必须保留上述署名与来源，不得移除。
// ============================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace AutosleepGpu
{
    internal sealed class GpuInfo
    {
        public string Name = "";
        public string InstanceId = "";
        public long Memory;
        public string Vendor = "";
        public bool IsVirtual;

        public override string ToString()
        {
            return Name + " [" + Vendor + (Memory > 0 ? ", " + (Memory / (1024 * 1024)) + "MB" : "") + "]  " + InstanceId;
        }
    }

    internal sealed class GpuRole
    {
        public GpuInfo Dgpu;
        public GpuInfo Igpu;
        public string Reason = "";
    }

    internal static class GpuManager
    {
        private static readonly Guid GUID_DEVCLASS_DISPLAY = new Guid("4d36e968-e325-11ce-bfc1-08002be10318");

        // ---------------- 枚举 ----------------
        public static List<GpuInfo> Enumerate()
        {
            List<GpuInfo> list = new List<GpuInfo>();
            try
            {
                using (ManagementObjectSearcher searcher =
                       new ManagementObjectSearcher("SELECT Name, PNPDeviceID, AdapterRAM FROM Win32_VideoController"))
                using (ManagementObjectCollection rows = searcher.Get())
                {
                    foreach (ManagementBaseObject row in rows)
                    {
                        GpuInfo g = new GpuInfo();
                        g.Name = Str(row["Name"]);
                        g.InstanceId = Str(row["PNPDeviceID"]);
                        object ram = row["AdapterRAM"];
                        if (ram != null) g.Memory = Convert.ToInt64(ram, CultureInfo.InvariantCulture);
                        Fill(list, g);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("WMI 枚举显卡失败: " + ex.Message);
            }

            if (list.Count == 0) list = EnumerateBySetupApi();
            return list;
        }

        private static string Str(object o)
        {
            return o == null ? "" : Convert.ToString(o).Trim();
        }

        private static void Fill(List<GpuInfo> list, GpuInfo g)
        {
            if (string.IsNullOrEmpty(g.InstanceId)) return;
            foreach (GpuInfo e in list)
                if (string.Equals(e.InstanceId, g.InstanceId, StringComparison.OrdinalIgnoreCase)) return;

            string id = g.InstanceId.ToUpperInvariant();
            if (id.Contains("VEN_8086")) g.Vendor = "INTEL";
            else if (id.Contains("VEN_10DE")) g.Vendor = "NVIDIA";
            else if (id.Contains("VEN_1002")) g.Vendor = "AMD";
            else g.Vendor = "OTHER";

            g.IsVirtual = LooksVirtual(g.Name, g.InstanceId);
            list.Add(g);
        }

        private static bool IsVirtual(GpuInfo g)
        {
            return LooksVirtual(g.Name, g.InstanceId);
        }

        /// <summary>判定虚拟/软件显示适配器（远程桌面、串流虚拟屏、基本显示适配器等）。</summary>
        public static bool LooksVirtual(string gpuName, string instanceId)
        {
            string id = (instanceId ?? "").ToUpperInvariant();
            string name = (gpuName ?? "").ToUpperInvariant();

            if (id.StartsWith("ROOT\\")) return true;
            if (id.StartsWith("SWD\\")) return true;

            string[] keys = new string[]
            {
                "VIRTUAL", "BASIC DISPLAY", "BASIC RENDER", "REMOTE DISPLAY", "INDIRECT DISPLAY",
                "PARSEC", "SPACEDESK", "TODESK", "TO DESK", "GAMEVIEWER", "SUNLOGIN", "ORAY",
                "RDPUDD", "MIRAGE", "DUMMY", "HYPER-V", "VMWARE", "VIRTUALBOX", "CITRIX"
            };
            foreach (string k in keys)
                if (name.Contains(k)) return true;
            return false;
        }

        private static List<GpuInfo> EnumerateBySetupApi()
        {
            List<GpuInfo> list = new List<GpuInfo>();
            Guid cls = GUID_DEVCLASS_DISPLAY;
            IntPtr set = Native.SetupDiGetClassDevs(ref cls, IntPtr.Zero, IntPtr.Zero,
                                                    (uint)Native.DIGCF_PRESENT);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return list;
            try
            {
                for (uint i = 0; ; i++)
                {
                    Native.SP_DEVINFO_DATA did = new Native.SP_DEVINFO_DATA();
                    did.cbSize = (uint)Marshal.SizeOf(typeof(Native.SP_DEVINFO_DATA));
                    if (!Native.SetupDiEnumDeviceInfo(set, i, ref did)) break;

                    GpuInfo g = new GpuInfo();
                    g.Name = GetPropertyString(set, ref did, Native.SPDRP_DEVICEDESC);
                    StringBuilder sb = new StringBuilder(1024);
                    uint need;
                    if (Native.SetupDiGetDeviceInstanceId(set, ref did, sb, (uint)sb.Capacity, out need))
                        g.InstanceId = sb.ToString();
                    Fill(list, g);
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            return list;
        }

        private static string GetPropertyString(IntPtr set, ref Native.SP_DEVINFO_DATA did, uint prop)
        {
            byte[] buf = new byte[2048];
            uint type, need;
            if (!Native.SetupDiGetDeviceRegistryProperty(set, ref did, prop, out type, buf, (uint)buf.Length, out need))
                return "";
            string s = Encoding.Unicode.GetString(buf, 0, (int)Math.Min(need, (uint)buf.Length));
            int z = s.IndexOf('\0');
            if (z >= 0) s = s.Substring(0, z);
            return s.Trim();
        }

        // ---------------- 识别独显 / 核显 ----------------
        /// <summary>物理显卡不足两张时返回 null。</summary>
        public static GpuRole Pick(List<GpuInfo> all)
        {
            List<GpuInfo> phys = new List<GpuInfo>();
            foreach (GpuInfo g in all) if (!g.IsVirtual) phys.Add(g);
            if (phys.Count < 2) return null;

            GpuInfo nvidia = FirstOf(phys, "NVIDIA");
            GpuInfo intel = FirstOf(phys, "INTEL");
            GpuInfo amd = FirstOf(phys, "AMD");
            GpuRole role = new GpuRole();

            // 1) NVIDIA 独显 + Intel 核显（Optimus 混合模式最常见）
            if (nvidia != null && intel != null)
            {
                role.Dgpu = nvidia; role.Igpu = intel;
                role.Reason = "NVIDIA 独显 + Intel 核显";
                return role;
            }
            // 2) NVIDIA 独显 + 其它核显（如 AMD APU）
            if (nvidia != null)
            {
                foreach (GpuInfo g in phys)
                {
                    if (g == nvidia) continue;
                    role.Dgpu = nvidia; role.Igpu = g;
                    role.Reason = "NVIDIA 独显 + " + g.Vendor + " 核显";
                    return role;
                }
            }
            // 3) Intel 核显 + 其它独显（含 AMD 独显）
            if (intel != null)
            {
                GpuInfo best = null;
                foreach (GpuInfo g in phys)
                    if (g != intel && (best == null || g.Memory > best.Memory)) best = g;
                if (best != null)
                {
                    role.Dgpu = best; role.Igpu = intel;
                    role.Reason = "Intel 核显 + " + best.Vendor + " 独显";
                    return role;
                }
            }
            // 4) 双 AMD：按名称关键字
            if (amd != null)
            {
                GpuInfo disc = null;
                foreach (GpuInfo g in phys)
                    if (LooksDiscreteByName(g.Name)) { disc = g; break; }
                if (disc != null)
                {
                    foreach (GpuInfo g in phys)
                    {
                        if (g == disc) continue;
                        role.Dgpu = disc; role.Igpu = g;
                        role.Reason = "AMD 名称判定（" + disc.Name + "）";
                        return role;
                    }
                }
            }
            // 5) 兜底：显存大的当独显
            GpuInfo hi = phys[0];
            GpuInfo lo = phys[0];
            foreach (GpuInfo g in phys)
            {
                if (g.Memory > hi.Memory) hi = g;
                if (g.Memory < lo.Memory) lo = g;
            }
            if (hi != lo)
            {
                role.Dgpu = hi; role.Igpu = lo;
                role.Reason = "按下显存大小判定（独显 " + (hi.Memory / (1024 * 1024)) + "MB）";
                return role;
            }
            return null;
        }

        private static bool LooksDiscreteByName(string name)
        {
            // AMD APU 常见名："AMD Radeon(TM) Graphics" / "Radeon Vega 8 Graphics"（核显）
            // AMD 独显常见名："AMD Radeon RX 7600M XT" / "Radeon Pro W6800" / "FirePro W7100"
            string n = (name ?? "").ToUpperInvariant();
            if (n.Contains("RX ") || n.Contains("RX-")) return true;
            if (n.Contains("PRO W") || n.Contains("FIREPRO")) return true;
            return false;
        }

        private static GpuInfo FirstOf(List<GpuInfo> list, string vendor)
        {
            foreach (GpuInfo g in list)
                if (string.Equals(g.Vendor, vendor, StringComparison.OrdinalIgnoreCase)) return g;
            return null;
        }

        // ---------------- 启停 ----------------
        public static bool SetEnabled(string instanceId, bool enable, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(instanceId)) { error = "设备实例 ID 为空"; return false; }

            Guid cls = GUID_DEVCLASS_DISPLAY;
            IntPtr set = Native.SetupDiCreateDeviceInfoList(ref cls, IntPtr.Zero);
            if (set == IntPtr.Zero || set == new IntPtr(-1))
            {
                error = "SetupDiCreateDeviceInfoList 失败，错误码 " + Marshal.GetLastWin32Error();
                return false;
            }
            try
            {
                Native.SP_DEVINFO_DATA did = new Native.SP_DEVINFO_DATA();
                did.cbSize = (uint)Marshal.SizeOf(typeof(Native.SP_DEVINFO_DATA));
                if (!Native.SetupDiOpenDeviceInfo(set, instanceId, IntPtr.Zero, 0, ref did))
                {
                    error = "打开设备失败（该设备可能不存在），错误码 " + Marshal.GetLastWin32Error();
                    return false;
                }

                // 已知行为：启用需要连续两次属性变更，第一次只是标记。
                int passes = enable ? 2 : 1;
                for (int i = 0; i < passes; i++)
                {
                    Native.SP_PROPCHANGE_PARAMS pp = new Native.SP_PROPCHANGE_PARAMS();
                    pp.ClassInstallHeader.cbSize = (uint)Marshal.SizeOf(typeof(Native.SP_CLASSINSTALL_HEADER));
                    pp.ClassInstallHeader.InstallFunction = Native.DIF_PROPERTYCHANGE;
                    pp.StateChange = enable ? Native.DICS_ENABLE : Native.DICS_DISABLE;
                    pp.Scope = Native.DICS_FLAG_GLOBAL;
                    pp.HwProfile = 0;

                    if (!Native.SetupDiSetClassInstallParams(set, ref did, ref pp,
                                                             (uint)Marshal.SizeOf(typeof(Native.SP_PROPCHANGE_PARAMS))))
                    {
                        error = "SetupDiSetClassInstallParams 失败，错误码 " + Marshal.GetLastWin32Error();
                        return false;
                    }
                    if (!Native.SetupDiCallClassInstaller(Native.DIF_PROPERTYCHANGE, set, ref did))
                    {
                        error = (enable ? "启用" : "禁用") + "调用失败，错误码 " + Marshal.GetLastWin32Error()
                                + "（常见原因：非管理员权限 / 设备正被占用）";
                        return false;
                    }
                }

                bool disabled;
                string stErr;
                if (IsDisabled(instanceId, out stErr, out disabled) && disabled == !enable)
                    Log.Write("设备状态已切换：" + (enable ? "启用" : "禁用"));
                return true;
            }
            finally
            {
                Native.SetupDiDestroyDeviceInfoList(set);
            }
        }

        /// <summary>查询是否已禁用（返回 false 表示查询失败）。</summary>
        public static bool IsDisabled(string instanceId, out string error)
        {
            bool disabled;
            return IsDisabled(instanceId, out error, out disabled) && disabled;
        }

        /// <summary>查询启停状态；返回 false 表示查询失败。</summary>
        public static bool IsDisabled(string instanceId, out string error, out bool disabled)
        {
            error = null;
            disabled = false;
            Guid cls = GUID_DEVCLASS_DISPLAY;
            IntPtr set = Native.SetupDiCreateDeviceInfoList(ref cls, IntPtr.Zero);
            if (set == IntPtr.Zero || set == new IntPtr(-1))
            {
                error = "创建设备信息集失败";
                return false;
            }
            try
            {
                Native.SP_DEVINFO_DATA did = new Native.SP_DEVINFO_DATA();
                did.cbSize = (uint)Marshal.SizeOf(typeof(Native.SP_DEVINFO_DATA));
                if (!Native.SetupDiOpenDeviceInfo(set, instanceId, IntPtr.Zero, 0, ref did))
                {
                    error = "设备不存在，错误码 " + Marshal.GetLastWin32Error();
                    return false;
                }

                byte[] buf = new byte[4];
                uint type, need;
                if (Native.SetupDiGetDeviceRegistryProperty(set, ref did, Native.SPDRP_CONFIGFLAGS, out type,
                                                            buf, (uint)buf.Length, out need) && need >= 4)
                {
                    uint flags = BitConverter.ToUInt32(buf, 0);
                    if ((flags & Native.CONFIGFLAG_DISABLED) != 0) { disabled = true; return true; }
                }

                uint status, problem;
                int cr = Native.CM_Get_DevNode_Status(out status, out problem, did.DevInst, 0);
                if (cr == 0)
                {
                    if (problem == Native.CM_PROB_DISABLED) disabled = true;
                    else if ((status & Native.DN_STARTED) == 0 && problem != 0) disabled = true;
                }
                return true;
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
        }
    }
}
