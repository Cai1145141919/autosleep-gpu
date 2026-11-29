// ============================================================
//  dGPU AutoSleep 独显自动休眠
//  版权所有 (c) 2026 高楼探险者（B站：高楼探险者 ｜ 酷安：神123456）
//  原始来源：https://github.com/Cai1145141919/autosleep-gpu
//  本文件受「署名许可」保护：使用/修改/再分发必须保留上述署名与来源，不得移除。
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AutosleepGpu
{
    internal static class Program
    {
        public const string TaskName = "AutosleepGpu";
        public const string SingleGpuMessage = "当前只有1张显卡，请确保电脑有独显和核显且切换至混合模式";

        // ---- 作者与版本（同时写入程序集属性，见 src/AssemblyInfo.cs）----
        public const string ProductName = "dGPU AutoSleep 独显自动休眠";
        public const string VersionText = "1.0.0";
        public const string AuthorName = "b站高楼探险者 ｜ 酷安：神123456";
        public const string AuthorLink = "bilibili: 高楼探险者    coolapk: 神123456";

        private static Mutex _mutex;

        [STAThread]
        private static void Main()
        {
            string[] argv = Environment.GetCommandLineArgs();
            bool selftest = HasArg(argv, "--selftest");
            bool dryrun = HasArg(argv, "--dryrun");
            bool startup = HasArg(argv, "--startup");
            bool preview = HasArg(argv, "--preview");

            int trIdx = ArgIndex(argv, "--test-refresh");
            if (trIdx > 0)
            {
                string hzArg = (trIdx + 1 < argv.Length) ? argv[trIdx + 1] : "";
                Environment.Exit(TestRefresh(hzArg));
                return;
            }

            int tdIdx = ArgIndex(argv, "--test-device");
            if (tdIdx > 0)
            {
                string mode = (tdIdx + 1 < argv.Length) ? argv[tdIdx + 1] : "";
                if (!IsAdmin())
                {
                    RelaunchElevated("--test-device " + mode);
                    return;
                }
                Environment.Exit(TestDevice(mode));
                return;
            }

            int simIdx = ArgIndex(argv, "--simulate");
            if (simIdx > 0)
            {
                string simMode = (simIdx + 1 < argv.Length) ? argv[simIdx + 1] : "";
                if (!IsAdmin())
                {
                    RelaunchElevated("--simulate " + simMode);
                    return;
                }
                Environment.Exit(Simulate(simMode));
                return;
            }

            if (selftest)
            {
                Environment.Exit(SelfTest.Run());
                return;
            }

            if (dryrun)
            {
                Environment.Exit(DryRun());
                return;
            }

            if (!IsAdmin() && !preview)
            {
                Log.Write("当前非管理员，尝试请求管理员权限重启");
                RelaunchElevated(startup);
                return;
            }

            // 自安装：从桌面/下载/临时目录双击运行时，先复制到固定目录再从副本启动，
            // 这样用户之后移动或删除手里的那个 exe，开机自启也不会失效。
            if (!preview && EnsureStableHome(startup)) return;

            bool created;
            _mutex = new Mutex(true, "Global\\AutosleepGpu_Instance", out created);
            if (!created)
            {
                Log.Write("已有实例在运行，本次启动直接退出");
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            TrayApp app = null;
            try
            {
                app = new TrayApp(startup, preview);
            }
            catch (Exception ex)
            {
                Log.Write("启动失败: " + ex);
                MessageBox.Show("独显Autosleep 启动失败：" + Environment.NewLine + ex.Message,
                                "独显Autosleep", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (app.Aborted)
            {
                app.Cleanup();
                return;
            }
            Application.Run(app);
        }

        public static string InstallDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AutosleepGpu");
        }

        private static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'),
                                     StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>是否处于“易失”位置（桌面 / 下载 / 临时目录 / 用户根目录）。</summary>
        private static bool IsTransientLocation(string exePath)
        {
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(exePath));
                if (string.IsNullOrEmpty(dir)) return false;
                dir = dir.TrimEnd('\\');
                string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string[] transient = new string[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Path.Combine(user, "Downloads"),
                    Path.Combine(user, "OneDrive\\Desktop"),
                    Path.Combine(user, "OneDrive\\Downloads"),
                    Path.GetTempPath(),
                    user
                };
                foreach (string t in transient)
                {
                    if (string.IsNullOrEmpty(t)) continue;
                    string tt = Path.GetFullPath(t).TrimEnd('\\');
                    if (string.Equals(dir, tt, StringComparison.OrdinalIgnoreCase)) return true;
                }
                string lower = dir.ToLowerInvariant();
                if (lower.Contains("\\downloads") || lower.Contains("\\temp") || lower.Contains("\\桌面")) return true;
                return false;
            }
            catch { return false; }
        }

        /// <summary>需要时把自身复制到 Program Files 并从副本启动；返回 true 表示已转交副本。</summary>
        private static bool EnsureStableHome(bool startup)
        {
            string exe = Application.ExecutablePath;
            string dest = Path.Combine(InstallDir(), "AutosleepGpu.exe");
            if (SamePath(exe, dest)) return false;
            if (!IsTransientLocation(exe)) return false;

            try
            {
                Directory.CreateDirectory(InstallDir());
                if (File.Exists(dest))
                {
                    try { File.Delete(dest); }
                    catch
                    {
                        Log.Write("固定目录已有副本在被占用，直接移交 " + dest);
                        Process.Start(dest, startup ? "--startup" : "");
                        return true;
                    }
                }
                File.Copy(exe, dest, true);
                Log.Write("检测到从易失位置运行（" + exe + "），已安装到 " + dest + " 并转交副本启动");
                Process.Start(dest, startup ? "--startup" : "");
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("自安装失败（改为就地运行）: " + ex.Message);
                return false;
            }
        }

        private static int ArgIndex(string[] argv, string name)
        {
            for (int i = 0; i < argv.Length; i++)
                if (string.Equals(argv[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>--test-refresh N：只改刷新率并回读，用于手动验证（不需管理员）。</summary>
        private static int TestRefresh(string hzText)
        {
            int hz;
            if (!int.TryParse(hzText, out hz) || hz < 30 || hz > 500)
            {
                Log.Write("用法: AutosleepGpu.exe --test-refresh 120");
                return 2;
            }
            int w, h, before;
            DisplayManager.GetCurrentMode(out w, out h, out before);
            Log.Write("[测试刷新率] 改前: " + w + "x" + h + " @" + before + "Hz，目标 " + hz + "Hz");
            string msg;
            bool ok = DisplayManager.SetRefresh(hz, out msg);
            int after = DisplayManager.GetCurrentRefresh();
            Log.Write("[测试刷新率] " + msg + "；改后回读: " + after + "Hz → " + (ok && after == hz ? "成功" : "未生效"));
            return ok && after == hz ? 0 : 1;
        }

        /// <summary>--test-device disable|enable：只对识别出的独显做启停，验证驱动层是否配合。</summary>
        private static int TestDevice(string mode)
        {
            bool enable;
            if (string.Equals(mode, "enable", StringComparison.OrdinalIgnoreCase)) enable = true;
            else if (string.Equals(mode, "disable", StringComparison.OrdinalIgnoreCase)) enable = false;
            else { Log.Write("用法: AutosleepGpu.exe --test-device disable|enable"); return 2; }

            AppConfig cfg = AppConfig.Load();
            List<GpuInfo> all = GpuManager.Enumerate();
            GpuRole role = GpuManager.Pick(all);
            string target = cfg.DgpuId;
            if (role != null) target = role.Dgpu.InstanceId;
            if (string.IsNullOrEmpty(target)) { Log.Write("[测试设备] 没有识别到独显"); return 2; }

            Log.Write("[测试设备] 目标独显: " + target + "，动作: " + (enable ? "启用" : "禁用"));
            string err;
            bool ok = GpuManager.SetEnabled(target, enable, out err);
            bool disabled;
            string qerr;
            bool q = GpuManager.IsDisabled(target, out qerr, out disabled);
            Log.Write("[测试设备] " + (ok ? "调用成功" : "调用失败: " + err)
                      + "；回读状态: " + (q ? (disabled ? "已禁用" : "已启用") : "查询失败 " + qerr));
            return ok ? 0 : 1;
        }

        /// <summary>--simulate ac|battery：按指定电源状态真实执行一次切换（不拔电也能验证电池分支）。</summary>
        private static int Simulate(string mode)
        {
            bool onAc;
            if (string.Equals(mode, "ac", StringComparison.OrdinalIgnoreCase)) onAc = true;
            else if (string.Equals(mode, "battery", StringComparison.OrdinalIgnoreCase)) onAc = false;
            else { Log.Write("用法: AutosleepGpu.exe --simulate ac|battery"); return 2; }

            AppConfig cfg = AppConfig.Load();
            List<GpuInfo> all = GpuManager.Enumerate();
            GpuRole role = GpuManager.Pick(all);
            if (role != null)
            {
                cfg.DgpuId = role.Dgpu.InstanceId;
                cfg.DgpuName = role.Dgpu.Name;
                cfg.IgpuId = role.Igpu.InstanceId;
                cfg.IgpuName = role.Igpu.Name;
            }
            if (string.IsNullOrEmpty(cfg.DgpuId)) { Log.Write("没有识别到可用独显，无法模拟"); return 2; }

            Log.Write("===== 模拟 " + (onAc ? "插电" : "电池") + " 状态（会真实修改显卡与刷新率）=====");
            Log.Write("实际电源: " + (PowerState.IsOnAc() == true ? "插电" : "电池")
                      + "，当前刷新率 " + DisplayManager.GetCurrentRefresh() + "Hz");
            Switcher.Apply(cfg, onAc, false);
            Log.Write("===== 模拟结束 → 独显 " + DisabledText(cfg.DgpuId)
                      + "，刷新率 " + DisplayManager.GetCurrentRefresh() + "Hz =====");
            return 0;
        }

        private static string DisabledText(string id)
        {
            string err;
            bool d;
            if (!GpuManager.IsDisabled(id, out err, out d)) return "状态未知";
            return d ? "已禁用" : "已启用";
        }

        private static bool HasArg(string[] argv, string name)
        {
            foreach (string a in argv)
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static bool IsAdmin()
        {
            try
            {
                WindowsPrincipal p = new WindowsPrincipal(WindowsIdentity.GetCurrent());
                return p.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private static void RelaunchElevated(bool startup)
        {
            RelaunchElevated(startup ? "--startup" : "");
        }

        private static void RelaunchElevated(string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                psi.Arguments = arguments ?? "";
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                Log.Write("请求管理员权限失败（可能被 UAC 取消）: " + ex.Message);
            }
        }

        private static int CountPhysical(List<GpuInfo> all)
        {
            int n = 0;
            foreach (GpuInfo g in all) if (!g.IsVirtual) n++;
            return n;
        }

        private static string JoinInts(List<int> list)
        {
            StringBuilder sb = new StringBuilder();
            foreach (int i in list)
            {
                if (sb.Length > 0) sb.Append('/');
                sb.Append(i.ToString(CultureInfo.InvariantCulture));
            }
            return sb.Length == 0 ? "无" : sb.ToString() + " Hz";
        }

        // ---------------- 试运行：只读，不改任何设置 ----------------
        private static int DryRun()
        {
            try
            {
                Log.Write("===== 试运行开始（不禁用显卡、不改刷新率、不建计划任务）=====");
                Log.Write("管理员: " + IsAdmin());
                bool? ac = PowerState.IsOnAc();
                Log.Write("电源: " + (ac == null ? "读取失败" : (ac.Value ? "已插电" : "使用电池"))
                          + "，电量 " + PowerState.BatteryPercent() + "%");

                int w, h, hz;
                if (DisplayManager.GetCurrentMode(out w, out h, out hz))
                    Log.Write("当前显示: " + w + "x" + h + " @" + hz + "Hz");
                Log.Write("可用刷新率: " + JoinInts(DisplayManager.GetRefreshList()));
                Log.Write("该分辨率最高刷新率: " + DisplayManager.GetMaxRefresh() + " Hz");
                Log.Write("DEVMODE 结构大小: " + Marshal.SizeOf(typeof(Native.DEVMODE)) + " 字节（应为 220）");

                List<GpuInfo> all = GpuManager.Enumerate();
                Log.Write("枚举到 " + all.Count + " 个显示适配器：");
                foreach (GpuInfo g in all)
                    Log.Write("  - " + g + (g.IsVirtual ? "   [虚拟/软件适配器，已忽略]" : ""));

                GpuRole role = GpuManager.Pick(all);
                if (role == null)
                {
                    Log.Write("结论: 物理显卡只有 " + CountPhysical(all) + " 张 → 正常运行时将弹窗提示并退出");
                }
                else
                {
                    Log.Write("独显: " + role.Dgpu.Name + "  「" + role.Dgpu.InstanceId + "」");
                    Log.Write("核显: " + role.Igpu.Name + "  「" + role.Igpu.InstanceId + "」");
                    Log.Write("判定依据: " + role.Reason);
                    string err;
                    bool disabled;
                    if (GpuManager.IsDisabled(role.Dgpu.InstanceId, out err, out disabled))
                        Log.Write("独显当前状态: " + (disabled ? "已禁用" : "已启用"));
                    else
                        Log.Write("独显状态读取失败: " + err);
                }
                Log.Write("配置文件: " + AppPaths.ConfigFile);
                Log.Write("日志文件: " + AppPaths.LogFile);
                Log.Write("===== 试运行结束 =====");
                return 0;
            }
            catch (Exception ex)
            {
                Log.Write("试运行异常: " + ex);
                return 1;
            }
        }
    }

    // =====================================================================
    //  托盘程序主体（无窗口）
    // =====================================================================
    internal sealed class TrayApp : ApplicationContext
    {
        private readonly Form _sync = new Form();   // 仅用于线程封送，从不显示
        private NotifyIcon _icon;
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _statusItem;
        private ToolStripMenuItem _autoItem;
        private System.Windows.Forms.Timer _timer;

        private AppConfig _cfg;
        private List<GpuInfo> _all = new List<GpuInfo>();
        private GpuRole _role;
        private bool _abort;
        private bool _exiting;
        private bool _autoStart;
        private string _lastTarget = "";
        private int _busy;
        private int _tick;

        public bool Aborted { get { return _abort; } }

        private readonly bool _preview;

        public TrayApp(bool startup, bool preview)
        {
            IntPtr force = _sync.Handle;   // 提前创建消息句柄，供 BeginInvoke 使用
            _preview = preview;

            _cfg = AppConfig.Load();
            Log.Write("===== " + Program.ProductName + " v" + Program.VersionText
                      + (startup ? "（开机自启）" : "") + "  作者：" + Program.AuthorName + " =====");
            Log.Write("数据目录: " + AppPaths.Root);

            if (!DetectDevices(true))
            {
                Log.Write("显卡识别失败，弹窗后退出");
                MessageBox.Show(Program.SingleGpuMessage, "独显Autosleep",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _abort = true;
                return;
            }

            if (PowerState.IsOnAc() == true && _cfg.OriginalRefresh <= 0)
            {
                int cur = DisplayManager.GetCurrentRefresh();
                if (cur > 0)
                {
                    _cfg.OriginalRefresh = cur;
                    _cfg.Save();
                    Log.Write("已记录原始刷新率: " + cur + "Hz");
                }
            }

            if (_preview) Log.Write("预览模式：只显示托盘与状态，不修改任何系统设置");

            _autoStart = IsAutoStartEnabled();
            if (_preview)
            {
                Log.Write("预览模式：不动计划任务");
            }
            else if (_autoStart)
            {
                // 任务已存在：校正指向路径，防止 exe 被移动/改名后开机自启失效
                _autoStart = CreateAutoStart();
            }
            else if (!_cfg.AutoStartConfigured)
            {
                _autoStart = CreateAutoStart();
                if (_autoStart) { _cfg.AutoStartConfigured = true; _cfg.Save(); }
            }

            BuildTray();

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 3000;
            _timer.Tick += OnTick;
            _timer.Start();

            ApplyNow(true);
        }

        // ---------------- 设备识别 ----------------
        private bool DetectDevices(bool save)
        {
            _all = GpuManager.Enumerate();
            Log.Write("枚举到 " + _all.Count + " 个显示适配器：");
            foreach (GpuInfo g in _all)
                Log.Write("  - " + g + (g.IsVirtual ? "   [虚拟，已忽略]" : ""));

            if (_cfg.Configured)
            {
                GpuInfo d = Find(_all, _cfg.DgpuId);
                GpuInfo i = Find(_all, _cfg.IgpuId);
                if (d != null && i != null && d.InstanceId != i.InstanceId)
                {
                    _role = new GpuRole();
                    _role.Dgpu = d;
                    _role.Igpu = i;
                    _role.Reason = "沿用配置文件记录";
                    Log.Write("独显 = " + d.Name + "  「" + d.InstanceId + "」（配置记录）");
                    Log.Write("核显 = " + i.Name + "  「" + i.InstanceId + "」（配置记录）");
                    return true;
                }
            }

            _role = GpuManager.Pick(_all);
            if (_role == null)
            {
                Log.Write("识别失败：物理显卡只有 " + CountPhysical(_all) + " 张");
                return false;
            }

            _cfg.DgpuId = _role.Dgpu.InstanceId;
            _cfg.DgpuName = _role.Dgpu.Name;
            _cfg.IgpuId = _role.Igpu.InstanceId;
            _cfg.IgpuName = _role.Igpu.Name;
            if (save) _cfg.Save();

            Log.Write("独显 = " + _role.Dgpu.Name + "  「" + _role.Dgpu.InstanceId + "」");
            Log.Write("核显 = " + _role.Igpu.Name + "  「" + _role.Igpu.InstanceId + "」");
            Log.Write("判定依据: " + _role.Reason);
            return true;
        }

        private static GpuInfo Find(List<GpuInfo> list, string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return null;
            foreach (GpuInfo g in list)
                if (!g.IsVirtual && string.Equals(g.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase)) return g;
            return null;
        }

        private static int CountPhysical(List<GpuInfo> all)
        {
            int n = 0;
            foreach (GpuInfo g in all) if (!g.IsVirtual) n++;
            return n;
        }

        // ---------------- 按电源状态切换 ----------------
        private void ApplyNow(bool force)
        {
            if (_abort || _exiting) return;
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { DoApply(force); }
                catch (Exception ex) { Log.Write("应用状态异常: " + ex); }
                finally { Interlocked.Exchange(ref _busy, 0); }
            });
        }

        private void DoApply(bool force)
        {
            bool? ac = PowerState.IsOnAc();
            if (ac == null)
            {
                Log.Write("读取电源状态失败，本次跳过");
                return;
            }
            string target = ac.Value ? "AC" : "Battery";
            if (!force && target == _lastTarget) return;

            Switcher.Apply(_cfg, ac.Value, _preview);

            _lastTarget = target;
            bool flag = ac.Value;
            SafeUi(delegate { UpdateTray(flag); });
        }
        private void OnTick(object sender, EventArgs e)
        {
            if (_exiting || _abort) return;
            _tick++;

            bool? ac = PowerState.IsOnAc();
            if (ac == null) return;
            string target = ac.Value ? "AC" : "Battery";

            if (target != _lastTarget)
            {
                ApplyNow(false);
                return;
            }

            // 每约 60 秒校正一次，防止驱动更新或手动改动造成状态漂移
            if (_tick % 20 != 0 || _busy != 0) return;

            string err;
            bool disabled;
            if (!GpuManager.IsDisabled(_cfg.DgpuId, out err, out disabled)) return;

            if (!ac.Value && !disabled)
            {
                Log.Write("独显被重新启用，按电池状态再次禁用");
                ApplyNow(true);
            }
            else if (ac.Value && disabled)
            {
                Log.Write("独显仍为禁用，按插电状态再次启用");
                ApplyNow(true);
            }
        }

        // ---------------- 托盘 ----------------
        private void BuildTray()
        {
            _menu = new ContextMenuStrip();

            _statusItem = new ToolStripMenuItem("状态：初始化…");
            _statusItem.Enabled = false;
            _menu.Items.Add(_statusItem);
            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem apply = new ToolStripMenuItem("立即应用当前状态");
            apply.Click += delegate { ApplyNow(true); };
            _menu.Items.Add(apply);

            ToolStripMenuItem redetect = new ToolStripMenuItem("重新检测显卡");
            redetect.Click += delegate
            {
                if (DetectDevices(true))
                {
                    ShowBalloon("显卡识别完成", "独显：" + _cfg.DgpuName + "\r\n核显：" + _cfg.IgpuName);
                    ApplyNow(true);
                }
                else ShowBalloon("显卡识别失败", Program.SingleGpuMessage);
            };
            _menu.Items.Add(redetect);

            _autoItem = new ToolStripMenuItem("开机自启");
            _autoItem.Click += delegate { ToggleAutoStart(); };
            _menu.Items.Add(_autoItem);

            ToolStripMenuItem openLog = new ToolStripMenuItem("查看日志");
            openLog.Click += delegate
            {
                try { Process.Start("notepad.exe", "\"" + AppPaths.LogFile + "\""); }
                catch (Exception ex) { Log.Write("打开日志失败: " + ex.Message); }
            };
            _menu.Items.Add(openLog);

            ToolStripMenuItem openCfg = new ToolStripMenuItem("打开数据目录");
            openCfg.Click += delegate
            {
                try { Process.Start("explorer.exe", "\"" + AppPaths.Root + "\""); }
                catch (Exception ex) { Log.Write("打开目录失败: " + ex.Message); }
            };
            _menu.Items.Add(openCfg);

            ToolStripMenuItem setBase = new ToolStripMenuItem("以当前刷新率作为插电基准");
            setBase.Click += delegate
            {
                int cur = DisplayManager.GetCurrentRefresh();
                if (cur <= 0) { ShowBalloon("记录失败", "无法读取当前刷新率"); return; }
                _cfg.OriginalRefresh = cur;
                _cfg.Save();
                Log.Write("插电基准刷新率已设为 " + cur + "Hz");
                ShowBalloon("插电基准刷新率", "已记录 " + cur + "Hz；插电时将恢复到此刷新率");
            };
            _menu.Items.Add(setBase);

            ToolStripMenuItem about = new ToolStripMenuItem("关于");
            about.Click += delegate
            {
                ShowBalloon(Program.ProductName + "  v" + Program.VersionText,
                    "作者：" + Program.AuthorName + "\r\n" + Program.AuthorLink +
                    "\r\n\r\n插电：启用独显 + 恢复插电基准刷新率" +
                    "\r\n电池：禁用独显 + (当前>60Hz 时) 降到 60Hz");
            };
            _menu.Items.Add(about);

            ToolStripMenuItem restoreExit = new ToolStripMenuItem("恢复独显并退出");
            restoreExit.Click += delegate { ExitApp(true); };
            _menu.Items.Add(restoreExit);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem quit = new ToolStripMenuItem("退出");
            quit.Click += delegate { ExitApp(false); };
            _menu.Items.Add(quit);

            _icon = new NotifyIcon();
            _icon.ContextMenuStrip = _menu;
            _icon.Visible = true;
            _icon.DoubleClick += delegate
            {
                bool? ac = PowerState.IsOnAc();
                ShowBalloon("独显Autosleep",
                    "电源：" + (ac == null ? "未知" : (ac.Value ? "已插电" : "使用电池")) +
                    "\r\n独显：" + (_cfg.DgpuName ?? "") +
                    "\r\n核显：" + (_cfg.IgpuName ?? ""));
            };
            UpdateTray(PowerState.IsOnAc() == true);
        }

        private void UpdateTray(bool onAc)
        {
            if (_icon == null) return;

            string err;
            bool disabled;
            bool known = GpuManager.IsDisabled(_cfg.DgpuId, out err, out disabled);

            try
            {
                Icon old = _icon.Icon;
                _icon.Icon = BuildTrayIcon(onAc);
                if (old != null) old.Dispose();
                _icon.Text = "独显Autosleep ｜ " + (onAc ? "插电" : "电池");
            }
            catch { }

            if (_statusItem != null)
            {
                _statusItem.Text = "状态：" + (onAc ? "已插电" : "使用电池")
                                   + " ｜ 独显：" + (!known ? "未知" : (disabled ? "已禁用" : "已启用"))
                                   + " ｜ 电量 " + PowerState.BatteryPercent() + "%";
            }
            if (_autoItem != null)
                _autoItem.Text = "开机自启：" + (_autoStart ? "已开启（点击关闭）" : "未开启（点击开启）");
        }

        private void ShowBalloon(string title, string text)
        {
            try
            {
                if (_icon == null) return;
                _icon.Visible = true;
                _icon.ShowBalloonTip(4000, title, text, ToolTipIcon.Info);
            }
            catch { }
        }

        private void SafeUi(MethodInvoker action)
        {
            if (_exiting) return;
            try
            {
                if (_sync != null && _sync.IsHandleCreated) _sync.BeginInvoke(action);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // ---------------- 托盘图标（运行时绘制，随电源变色） ----------------
        private static Icon BuildTrayIcon(bool onAc)
        {
            const int S = 32;
            using (Bitmap bmp = new Bitmap(S, S))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    using (GraphicsPath path = RoundRect(new Rectangle(1, 1, S - 3, S - 3), 8f))
                    using (LinearGradientBrush lg = new LinearGradientBrush(
                        new Point(0, 0), new Point(0, S),
                        Color.FromArgb(255, 28, 32, 46), Color.FromArgb(255, 10, 48, 86)))
                    {
                        g.FillPath(lg, path);
                    }

                    Color accent = onAc ? Color.FromArgb(255, 74, 222, 128) : Color.FromArgb(255, 250, 204, 21);
                    using (Pen pen = new Pen(accent, 2.6f))
                        g.DrawEllipse(pen, 6.5f, 6.5f, S - 14f, S - 14f);

                    using (Font f = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (Brush br = new SolidBrush(Color.White))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString("AS", f, br, new RectangleF(0, 0.5f, S, S), sf);
                    }
                }

                IntPtr h = bmp.GetHicon();
                try { return (Icon)Icon.FromHandle(h).Clone(); }
                finally { Native.DestroyIcon(h); }
            }
        }

        private static GraphicsPath RoundRect(Rectangle r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------------- 开机自启（计划任务，登录时免 UAC 运行） ----------------
        private static int RunSchTasks(string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe", args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string so = p.StandardOutput.ReadToEnd();
                    string se = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(20000))
                    {
                        try { p.Kill(); } catch { }
                        return -1;
                    }
                    string all = (so + " " + se).Replace("\r", " ").Replace("\n", " ").Trim();
                    if (all.Length > 0) Log.Write("schtasks(" + args + "): " + all);
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                Log.Write("调用 schtasks 失败: " + ex.Message);
                return -1;
            }
        }

        public static bool IsAutoStartEnabled()
        {
            return RunSchTasks("/Query /TN \"" + Program.TaskName + "\"") == 0;
        }

        private static bool CreateAutoStart()
        {
            string exe = Application.ExecutablePath;
            string trValue = "\"" + exe + "\" --startup";
            string quoted = trValue.Replace("\"", "\\\"");
            string args = "/Create /TN \"" + Program.TaskName + "\" /TR \"" + quoted
                          + "\" /SC ONLOGON /RL HIGHEST /F";
            bool ok = RunSchTasks(args) == 0;
            Log.Write(ok ? "已创建开机自启计划任务: " + Program.TaskName : "创建开机自启计划任务失败");
            return ok;
        }

        private void ToggleAutoStart()
        {
            if (_autoStart)
            {
                RunSchTasks("/Delete /TN \"" + Program.TaskName + "\" /F");
                _autoStart = false;
                _cfg.AutoStartConfigured = false;
                _cfg.Save();
                ShowBalloon("开机自启", "已关闭");
            }
            else
            {
                _autoStart = CreateAutoStart();
                _cfg.AutoStartConfigured = _autoStart;
                _cfg.Save();
                ShowBalloon("开机自启", _autoStart ? "已开启（登录后自动运行）" : "开启失败，详见日志");
            }
            UpdateTray(PowerState.IsOnAc() == true);
        }

        // ---------------- 退出 ----------------
        private void ExitApp(bool restore)
        {
            if (_exiting) return;
            _exiting = true;

            try { if (_timer != null) _timer.Stop(); } catch { }

            if (restore)
            {
                Log.Write("退出前恢复：启用独显 + 恢复刷新率");
                try
                {
                    string err;
                    bool disabled;
                    if (GpuManager.IsDisabled(_cfg.DgpuId, out err, out disabled) && disabled)
                        GpuManager.SetEnabled(_cfg.DgpuId, true, out err);

                    int hz = _cfg.OriginalRefresh > 0 ? _cfg.OriginalRefresh : DisplayManager.GetMaxRefresh();
                    string msg;
                    if (hz > 0) DisplayManager.SetRefresh(hz, out msg);
                }
                catch (Exception ex) { Log.Write("恢复失败: " + ex.Message); }
            }

            Log.Write("程序退出（" + (restore ? "已恢复独显" : "保持当前状态") + "）");
            Cleanup();
            ExitThread();
        }

        public void Cleanup()
        {
            try { if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; } } catch { }
            try
            {
                if (_icon != null)
                {
                    _icon.Visible = false;
                    _icon.Dispose();
                    _icon = null;
                }
            }
            catch { }
            try { _sync.Dispose(); } catch { }
        }
    }

    /// <summary>电源状态切换的实际执行者（托盘自动切换与命令行模拟共用同一套逻辑）。</summary>
    internal static class Switcher
    {
        public static void Apply(AppConfig cfg, bool onAc, bool preview)
        {
            string msg;
            string err;
            bool disabled;

            if (preview)
            {
                int cur = DisplayManager.GetCurrentRefresh();
                Log.Write("预览模式：本应" + (onAc
                    ? "启用独显" + (cfg.RefreshLowered ? "并恢复 " + cfg.OriginalRefresh + "Hz" : "（刷新率不变）")
                    : "禁用独显" + (DisplayManager.ShouldLower(cur)
                        ? "并把刷新率从 " + cur + "Hz 降到 " + DisplayManager.BatteryTargetHz + "Hz"
                        : "（当前 " + cur + "Hz，刷新率不变）"))
                    + "，但不执行");
                return;
            }

            Log.Write("电源: " + (onAc ? "已插电" : "使用电池") + "，执行切换…");

            if (!onAc)
            {
                // 1) 禁用独显
                if (GpuManager.IsDisabled(cfg.DgpuId, out err, out disabled))
                {
                    if (disabled) Log.Write("独显已处于禁用状态，跳过");
                    else if (GpuManager.SetEnabled(cfg.DgpuId, false, out err))
                        Log.Write("已禁用独显: " + cfg.DgpuName);
                    else Log.Write("禁用独显失败: " + err);
                }
                else Log.Write("读取独显状态失败: " + err);

                // 2) 刷新率：仅当当前 > 60Hz 才降到 60Hz；本就 ≤60Hz 保持不变
                Thread.Sleep(800);
                int before = DisplayManager.GetCurrentRefresh();
                if (before <= 0)
                {
                    cfg.RefreshLowered = false;
                    Log.Write("无法读取当前刷新率，跳过刷新率调整");
                }
                else if (!DisplayManager.ShouldLower(before))
                {
                    cfg.RefreshLowered = false;
                    Log.Write("当前 " + before + "Hz（≤" + DisplayManager.BatteryTargetHz + "Hz），按规则不调整刷新率");
                }
                else if (DisplayManager.SetRefresh(DisplayManager.BatteryTargetHz, out msg))
                {
                    int after = DisplayManager.GetCurrentRefresh();
                    bool ok = after > 0 && after <= DisplayManager.BatteryTargetHz;
                    cfg.RefreshLowered = ok;
                    Log.Write("刷新率: " + before + "Hz → " + msg + (ok ? "" : "（回读 " + after + "Hz，视为未降低）"));
                }
                else
                {
                    cfg.RefreshLowered = false;
                    Log.Write("刷新率设置失败: " + msg);
                }
            }
            else
            {
                // 1) 启用独显
                if (GpuManager.IsDisabled(cfg.DgpuId, out err, out disabled) && disabled)
                {
                    if (GpuManager.SetEnabled(cfg.DgpuId, true, out err))
                        Log.Write("已启用独显: " + cfg.DgpuName);
                    else Log.Write("启用独显失败: " + err);
                }
                else Log.Write("独显已启用，跳过");

                // 2) 刷新率：只有电池模式下真的降过，插电才恢复；否则保持不动
                Thread.Sleep(1200);
                if (!cfg.RefreshLowered)
                {
                    Log.Write("电池模式下未降低刷新率，插电不做恢复（刷新率保持不变）");
                }
                else
                {
                    int hz = cfg.OriginalRefresh;
                    if (hz <= DisplayManager.BatteryTargetHz)
                    {
                        int max = DisplayManager.GetMaxRefresh();
                        if (max > DisplayManager.BatteryTargetHz) hz = max;
                    }
                    if (hz <= DisplayManager.BatteryTargetHz)
                    {
                        Log.Write("未找到高于 " + DisplayManager.BatteryTargetHz + "Hz 的基准刷新率，保持当前设置");
                    }
                    else if (DisplayManager.SetRefresh(hz, out msg))
                    {
                        Log.Write("刷新率恢复: " + msg);
                        cfg.RefreshLowered = false;
                    }
                    else
                    {
                        Log.Write("刷新率恢复失败: " + msg);
                    }
                }
            }

            cfg.LastState = onAc ? "AC" : "Battery";
            cfg.Save();
        }
    }
    // =====================================================================
    //  自检（--selftest；不需要管理员，不修改系统设置）
    // =====================================================================
    internal static class SelfTest
    {
        private static int Fail;
        private static readonly StringBuilder Out = new StringBuilder();

        private static void Check(string name, bool ok, string detail)
        {
            if (!ok) Fail++;
            Out.AppendLine((ok ? "[PASS] " : "[FAIL] ") + name + (detail == null ? "" : "  => " + detail));
        }

        private static void Eq(string name, object expect, object actual)
        {
            string e = expect == null ? "" : expect.ToString();
            string a = actual == null ? "" : actual.ToString();
            bool ok = string.Equals(e, a, StringComparison.Ordinal);
            Check(name, ok, a + (ok ? "" : "   (expect " + e + ")"));
        }

        public static int Run()
        {
            try
            {
                Out.AppendLine("独显Autosleep 自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                Out.AppendLine("管理员: " + Program.IsAdmin());
                Out.AppendLine();

                // 1. 结构体尺寸
                Eq("DEVMODE 结构大小", 220, Marshal.SizeOf(typeof(Native.DEVMODE)));

                Eq("SP_DEVINFO_DATA 大小", IntPtr.Size == 8 ? 32 : 28, Marshal.SizeOf(typeof(Native.SP_DEVINFO_DATA)));
                Eq("SP_PROPCHANGE_PARAMS 大小", 20, Marshal.SizeOf(typeof(Native.SP_PROPCHANGE_PARAMS)));
                Eq("SYSTEM_POWER_STATUS 大小", 12, Marshal.SizeOf(typeof(Native.SYSTEM_POWER_STATUS)));

                // 2. 显示模式
                int w, h, hz;
                bool got = DisplayManager.GetCurrentMode(out w, out h, out hz);
                Check("读取当前显示模式", got, w + "x" + h + " @" + hz + "Hz");
                List<int> list = DisplayManager.GetRefreshList();
                Check("枚举可用刷新率", list.Count > 0, Join(list));
                Check("最高刷新率 > 0", DisplayManager.GetMaxRefresh() > 0, DisplayManager.GetMaxRefresh() + "Hz");

                // 3. 电源
                bool? ac = PowerState.IsOnAc();
                Check("读取电源状态", ac != null,
                      ac == null ? "失败" : (ac.Value ? "已插电" : "使用电池") + " / " + PowerState.BatteryPercent() + "%");

                // 4. 虚拟显卡过滤
                Check("过滤 ROOT\\ 虚拟适配器", GpuManager.LooksVirtual("GameViewer Virtual Display Adapter", "ROOT\\DISPLAY\\0000"), "true");
                Check("过滤 Parsec 虚拟适配器", GpuManager.LooksVirtual("Parsec Virtual Display Adapter", "PCI\\VEN_1AD8&DEV_0001"), "true");
                Check("不误伤真实独显", !GpuManager.LooksVirtual("NVIDIA GeForce RTX 5080 Laptop GPU", "PCI\\VEN_10DE&DEV_2C19"), "false");
                Check("不误伤真实核显", !GpuManager.LooksVirtual("Intel(R) UHD Graphics", "PCI\\VEN_8086&DEV_A788"), "false");

                // 5. 真实硬件
                List<GpuInfo> all = GpuManager.Enumerate();
                Out.AppendLine("  枚举结果：");
                foreach (GpuInfo g in all) Out.AppendLine("    " + g + (g.IsVirtual ? "  [虚拟]" : ""));
                GpuRole role = GpuManager.Pick(all);
                int phys = 0;
                foreach (GpuInfo g in all) if (!g.IsVirtual) phys++;
                Out.AppendLine("  物理显卡数量: " + phys);
                if (phys >= 2) Check("识别独显/核显", role != null, role == null ? "null" : role.Reason);
                else Out.AppendLine("[SKIP] 本机物理显卡不足 2 张，跳过识别断言");

                // 6. 识别规则合成用例
                Eq("规则1 NVIDIA独显+Intel核显", "4090 / UHD", Sample("Intel(R) UHD Graphics", "PCI\\VEN_8086&DEV_A788", 0,
                                                                      "NVIDIA GeForce RTX 4090", "PCI\\VEN_10DE&DEV_2684", 4293918720));
                Eq("规则3 Intel核显+AMD独显", "RX 7600M / UHD", Sample("Intel(R) UHD Graphics", "PCI\\VEN_8086&DEV_A788", 0,
                                                                       "AMD Radeon RX 7600M XT", "PCI\\VEN_1002&DEV_7480", 8589934592));
                Eq("规则5 显存兜底", "大卡 / 小卡", Sample2(2000000000L, 100000000L));
                Eq("虚拟卡不参与识别", "", SampleOnlyVirtual());

                // 7. 配置读写往返
                string tmp = Path.Combine(Path.GetTempPath(), "asg_cfg_" + Guid.NewGuid().ToString("N") + ".ini");
                try
                {
                    AppConfig c = new AppConfig();
                    c.DgpuId = "PCI\\VEN_10DE&DEV_2C19";
                    c.IgpuId = "PCI\\VEN_8086&DEV_A788";
                    c.DgpuName = "NVIDIA GeForce RTX 5080 Laptop GPU";
                    c.IgpuName = "Intel(R) UHD Graphics";
                    c.OriginalRefresh = 165;
                    c.LastState = "AC";
                    c.AutoStartConfigured = true;
                    c.Save(tmp);
                    AppConfig back = AppConfig.Load(tmp);
                    Eq("配置回读 dgpu", c.DgpuId, back.DgpuId);
                    Eq("配置回读 igpu", c.IgpuId, back.IgpuId);
                    Eq("配置回读 刷新率", 165, back.OriginalRefresh);
                    Eq("配置回读 自启", true, back.AutoStartConfigured);
                }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }

                // 7.5 刷新率调整规则：仅 >60Hz 才降
                Eq("120Hz 需要降低", true, DisplayManager.ShouldLower(120));
                Eq("60Hz 不需要降低", false, DisplayManager.ShouldLower(60));
                Eq("48Hz 不需要降低", false, DisplayManager.ShouldLower(48));
                Eq("电池目标刷新率", 60, DisplayManager.BatteryTargetHz);

                // 8. 提示文案按需求原文
                Eq("单显卡提示文案", "当前只有1张显卡，请确保电脑有独显和核显且切换至混合模式", Program.SingleGpuMessage);

                // 9. SetupAPI 只读状态查询
                if (role != null)
                {
                    string err;
                    bool disabled;
                    bool ok = GpuManager.IsDisabled(role.Dgpu.InstanceId, out err, out disabled);
                    Check("读取独显启停状态", ok, ok ? (disabled ? "已禁用" : "已启用") : err);
                }
            }
            catch (Exception ex)
            {
                Fail++;
                Out.AppendLine("EXCEPTION: " + ex);
            }

            Out.AppendLine();
            Out.AppendLine(Fail == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + Fail + ")");

            try { File.WriteAllText(Path.Combine(AppPaths.Root, "selftest.txt"), Out.ToString(), new UTF8Encoding(false)); }
            catch { }
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "autosleep_selftest.txt"), Out.ToString(), new UTF8Encoding(false)); }
            catch { }
            return Fail == 0 ? 0 : 1;
        }

        private static string Join(List<int> list)
        {
            StringBuilder sb = new StringBuilder();
            foreach (int i in list)
            {
                if (sb.Length > 0) sb.Append('/');
                sb.Append(i.ToString(CultureInfo.InvariantCulture));
            }
            return sb.Length == 0 ? "无" : sb.ToString() + " Hz";
        }

        private static GpuInfo G(string name, string id, long mem)
        {
            GpuInfo g = new GpuInfo();
            g.Name = name;
            g.InstanceId = id;
            g.Memory = mem;
            g.IsVirtual = GpuManager.LooksVirtual(name, id);
            return g;
        }

        private static string Sample(string igpuName, string igpuId, long igpuMem,
                                     string dgpuName, string dgpuId, long dgpuMem)
        {
            List<GpuInfo> list = new List<GpuInfo>();
            list.Add(G(igpuName, igpuId, igpuMem));
            list.Add(G(dgpuName, dgpuId, dgpuMem));
            GpuRole r = GpuManager.Pick(list);
            return r == null ? "" : Short(r.Dgpu.Name) + " / " + Short(r.Igpu.Name);
        }

        private static string Sample2(long big, long small)
        {
            List<GpuInfo> list = new List<GpuInfo>();
            list.Add(G("大卡", "PCI\\VEN_9999&DEV_0001", big));
            list.Add(G("小卡", "PCI\\VEN_9998&DEV_0002", small));
            GpuRole r = GpuManager.Pick(list);
            return r == null ? "" : Short(r.Dgpu.Name) + " / " + Short(r.Igpu.Name);
        }

        private static string SampleOnlyVirtual()
        {
            List<GpuInfo> list = new List<GpuInfo>();
            list.Add(G("Intel(R) UHD Graphics", "PCI\\VEN_8086&DEV_A788", 0));
            list.Add(G("GameViewer Virtual Display Adapter", "ROOT\\DISPLAY\\0000", 0));
            GpuRole r = GpuManager.Pick(list);
            return r == null ? "" : Short(r.Dgpu.Name) + " / " + Short(r.Igpu.Name);
        }

        private static string Short(string name)
        {
            if (name.Contains("RTX 4090")) return "4090";
            if (name.Contains("UHD")) return "UHD";
            if (name.Contains("RX 7600M")) return "RX 7600M";
            return name;
        }
    }
}
