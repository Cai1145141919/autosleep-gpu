// ============================================================
//  dGPU AutoSleep 独显自动休眠
//  版权所有 (c) 2026 高楼探险者（B站：高楼探险者 ｜ 酷安：神123456）
//  原始来源：https://github.com/Cai1145141919/autosleep-gpu
//  本文件受「署名许可」保护：使用/修改/再分发必须保留上述署名与来源，不得移除。
// ============================================================
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AutosleepGpu
{
    internal static class DisplayManager
    {
        /// <summary>电池模式的目标刷新率</summary>
        public const int BatteryTargetHz = 60;

        /// <summary>规则：只有当前刷新率高于 60Hz 才需要降低，≤60Hz 保持不变。</summary>
        public static bool ShouldLower(int currentHz)
        {
            return currentHz > BatteryTargetHz;
        }

        private static Native.DEVMODE NewDevMode()
        {
            Native.DEVMODE dm = new Native.DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(Native.DEVMODE));
            return dm;
        }

        public static bool GetCurrentMode(out int width, out int height, out int hz)
        {
            width = 0; height = 0; hz = 0;
            Native.DEVMODE dm = NewDevMode();
            if (!Native.EnumDisplaySettings(null, Native.ENUM_CURRENT_SETTINGS, ref dm)) return false;
            width = dm.dmPelsWidth;
            height = dm.dmPelsHeight;
            hz = dm.dmDisplayFrequency;
            return true;
        }

        public static int GetCurrentRefresh()
        {
            int w, h, hz;
            return GetCurrentMode(out w, out h, out hz) ? hz : 0;
        }

        /// <summary>当前分辨率下支持的最高刷新率。</summary>
        public static int GetMaxRefresh()
        {
            int cw, ch, chz;
            if (!GetCurrentMode(out cw, out ch, out chz)) return 0;
            int best = 0;
            Native.DEVMODE dm = NewDevMode();
            for (int i = 0; i < 400; i++)
            {
                dm.dmSize = (short)Marshal.SizeOf(typeof(Native.DEVMODE));
                if (!Native.EnumDisplaySettings(null, i, ref dm)) break;
                if (dm.dmPelsWidth != cw || dm.dmPelsHeight != ch) continue;
                int f = dm.dmDisplayFrequency;
                if (f >= 40 && f <= 1000 && f > best) best = f;
            }
            return best;
        }

        public static List<int> GetRefreshList()
        {
            List<int> list = new List<int>();
            int cw, ch, chz;
            if (!GetCurrentMode(out cw, out ch, out chz)) return list;
            Native.DEVMODE dm = NewDevMode();
            for (int i = 0; i < 400; i++)
            {
                dm.dmSize = (short)Marshal.SizeOf(typeof(Native.DEVMODE));
                if (!Native.EnumDisplaySettings(null, i, ref dm)) break;
                if (dm.dmPelsWidth != cw || dm.dmPelsHeight != ch) continue;
                int f = dm.dmDisplayFrequency;
                if (f >= 40 && f <= 1000 && !list.Contains(f)) list.Add(f);
            }
            list.Sort();
            return list;
        }

        /// <summary>把主显示器刷新率设置为 hz。</summary>
        public static bool SetRefresh(int hz, out string message)
        {
            message = null;
            if (hz <= 0) { message = "目标刷新率无效"; return false; }

            Native.DEVMODE dm = NewDevMode();
            if (!Native.EnumDisplaySettings(null, Native.ENUM_CURRENT_SETTINGS, ref dm))
            {
                message = "读取当前显示模式失败，错误码 " + Marshal.GetLastWin32Error();
                return false;
            }
            if (dm.dmDisplayFrequency == hz)
            {
                message = "当前已是 " + hz + "Hz，无需更改";
                return true;
            }

            dm.dmFields = Native.DM_DISPLAYFREQUENCY;
            dm.dmDisplayFrequency = hz;

            int r = Native.ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, Native.CDS_UPDATEREGISTRY, IntPtr.Zero);
            if (r == 0) { message = "已设置为 " + hz + "Hz"; return true; }

            // 退回“仅本次生效”，避免注册表写入失败导致完全不生效
            r = Native.ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, 0, IntPtr.Zero);
            if (r == 0) { message = "已临时设置为 " + hz + "Hz（未写入注册表）"; return true; }

            message = "设置 " + hz + "Hz 失败：" + Text(r);
            return false;
        }

        private static string Text(int code)
        {
            switch (code)
            {
                case -1: return "DISP_CHANGE_FAILED";
                case -2: return "DISP_CHANGE_BADMODE（该分辨率不支持此刷新率）";
                case -3: return "DISP_CHANGE_NOTUPDATED（无法写入注册表）";
                case -4: return "DISP_CHANGE_BADPARAM";
                case -5: return "DISP_CHANGE_BADFLAGS";
                case -6: return "DISP_CHANGE_BADVALUE";
                case 1: return "DISP_CHANGE_RESTART（需重启生效）";
                default: return "返回码 " + code;
            }
        }
    }
}
