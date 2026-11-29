# dGPU AutoSleep · 独显自动休眠

> 插电用独显，拔电自动关独显 + 降刷新率 —— 混合模式笔记本的续航开关。

**作者：b站 高楼探险者 ｜ 酷安 神123456**

📖 **[→ 完整使用说明书（安装 / 使用 / 排错 / 卸载）](docs/使用说明.md)**

> 使用、修改、再分发请保留原作者署名与仓库地址，详见 [LICENSE](LICENSE)。

[![build](https://github.com/Cai1145141919/autosleep-gpu/actions/workflows/build.yml/badge.svg)](https://github.com/Cai1145141919/autosleep-gpu/actions/workflows/build.yml)
![platform](https://img.shields.io/badge/platform-Windows%207%20%7C%2010%20%7C%2011-0078D4)
![runtime](https://img.shields.io/badge/.NET%20Framework-4.x-512BD4)
![license](https://img.shields.io/badge/license-Attribution%20Required-orange)

一块闲置的独立显卡在混合模式（NVIDIA Optimus / AMD 混合）下依然会唤醒、维持显存供电、参与 DWM 合成，实测能让待机功耗多出 5–15W。这个工具做的事很朴素：**一旦拔掉电源，就把独显在设备管理器里禁用掉；插回电源，再原样恢复。**

| 电源 | 独立显卡 | 刷新率 |
|---|---|---|
| 🔋 使用电池 | 禁用（等价于设备管理器「禁用设备」） | 当前 > 60Hz 才降到 60Hz；本就 ≤ 60Hz 不动 |
| 🔌 已插电 | 重新启用 | 只有电池模式下真的降过，才恢复到你设定的插电基准 |

全部操作可逆，不注入进程、不碰内存、不改驱动、不写注册表启动项（用计划任务）。

---

## 它长什么样

没有窗口，只有一个托盘图标（插电绿色 / 电池黄色）：

```
右键托盘图标 →
┌──────────────────────────────────────────┐
│ 状态：使用电池 ｜ 独显：已禁用 ｜ 电量 78%      │
├──────────────────────────────────────────┤
│ 立即应用当前状态                            │
│ 重新检测显卡                                │
│ 开机自启：已开启（点击关闭）                  │
│ 查看日志                                    │
│ 打开数据目录                                │
│ 以当前刷新率作为插电基准                     │
│ 恢复独显并退出                              │
├──────────────────────────────────────────┤
│ 退出                                        │
└──────────────────────────────────────────┘
```

日志（`%ProgramData%\AutosleepGpu\autosleep.log`）：

```
23:38:34  电源: 使用电池，执行切换…
23:38:35  已禁用独显: NVIDIA GeForce RTX XXXX Laptop GPU
23:38:36  刷新率: 120Hz → 已设置为 60Hz
23:40:06  电源: 已插电，执行切换…
23:40:06  已启用独显: NVIDIA GeForce RTX XXXX Laptop GPU
23:40:07  刷新率恢复: 已设置为 120Hz
```

---

## 快速开始

> 第一次用？建议先看 **[使用说明书](docs/使用说明.md)**，从「确认电脑能否使用」开始。

### 方式一：下载 Release（推荐）

1. 到 [Releases](../../releases) 下载 `AutosleepGpu.zip`，解压；
2. 右键 `install.bat` → **以管理员身份运行**（或直接双击，它会自己提权）；
3. 完成。托盘出现电池图标，开机自动运行，不再弹 UAC。

### 方式二：只想要 exe

直接把 `AutosleepGpu.exe` 双击也行：程序会自己请求管理员权限，并把自身复制到 `C:\Program Files\AutosleepGpu\` 后从副本启动（这样你之后删掉下载的那份，开机自启也不会失效）。

### 卸载

双击 `uninstall.bat`：恢复独显与刷新率 → 结束进程 → 删除计划任务 → 删除程序目录 → 询问是否删除配置与日志。

---

## 前提与兼容性

| 项 | 要求 |
|---|---|
| 系统 | Windows 7 SP1 / 10 / 11（x86 & x64） |
| 运行时 | .NET Framework 4.x（Win8 以上系统自带，无需安装） |
| 权限 | **管理员账户**。禁用 PnP 设备必须提权，标准用户无法使用 |
| 显卡形态 | **混合模式**（Optimus / AMD 混合 / 双显卡笔记本），至少 2 张物理显卡 |
| 不支持 | 独显直连（MUX dGPU-only）、台式机单卡、虚拟机 |

首次运行会自动识别独显与核显并写入配置。若只识别到 1 张显卡，会弹窗提示后退出，不写配置，下次开机再测。

识别顺序：NVIDIA 独显 + Intel 核显 → NVIDIA + 其它 → Intel 核显 + 其它独显 → 双 AMD 按名称 → 显存大小兜底。
`ROOT\`、`SWD\` 枚举的软件显示适配器（远程桌面、Parsec、ToDesk、GameViewer、向日葵、VirtualBox…）一律排除。

---

## 它是怎么实现的

| 需求 | 做法 |
|---|---|
| 禁用/启用显卡 | SetupAPI：`SetupDiOpenDeviceInfo` + `SetupDiSetClassInstallParams(DIF_PROPERTYCHANGE)` + `SetupDiCallClassInstaller(DICS_DISABLE / DICS_ENABLE)`，与设备管理器同一套官方接口。启用按 Windows 惯例连调两次 |
| 改刷新率 | `EnumDisplaySettings` 读当前模式 → `ChangeDisplaySettingsEx(DM_DISPLAYFREQUENCY)` 写入并回读校验 |
| 感知电源变化 | 每 3 秒 `GetSystemPowerStatus` 轮询（对插拔、睡眠唤醒、驱动重置都有效），切换后按需执行 |
| 状态漂移自愈 | 每约 60 秒校正一次：电池模式下独显被谁重新启用了 → 再禁一次；插电却仍是禁用 → 再启一次 |
| 免 UAC 开机自启 | 计划任务 `ONLOGON` + `RunLevel=HighestAvailable`，每次启动还会校正任务指向的 exe 路径 |
| 单实例 | `Global\` 互斥体，重复双击不会起两个托盘 |

不做什么：不注入 DLL、不 hook 驱动、不摸 GPU 内存、不写 WinRing/MSR、不联网。

---

## 命令行

| 命令 | 说明 | 需管理员 |
|---|---|---|
| `AutosleepGpu.exe` | 正常运行（托盘常驻） | 是 |
| `--selftest` | 自检并输出报告到 `%TEMP%\autosleep_selftest.txt`，退出码 0=通过 | 否 |
| `--dryrun` | 只读试运行：打印电源/显示/显卡识别结果，不改任何设置 | 否 |
| `--preview` | 只显示托盘与状态，不执行系统更改 | 否 |
| `--simulate battery` / `--simulate ac` | 按指定电源状态真实执行一次切换（不拔电也能验证） | 是 |
| `--test-refresh 120` | 只改刷新率并回读 | 否 |
| `--test-device disable` / `enable` | 只对识别出的独显做启停并回读 | 是 |

---

## 配置

`C:\ProgramData\AutosleepGpu\config.ini`（自动生成，可手改）：

```ini
[devices]
dgpu=PCI\VEN_10DE&DEV_XXXX&SUBSYS_XXXXXXXX&REV_XX\XXXXXXXXXXXXXXXXXX
igpu=PCI\VEN_8086&DEV_XXXX&SUBSYS_XXXXXXXX&REV_XX\XXXXXXXXXXXXXXXXXX
dgpu_name=NVIDIA GeForce RTX XXXX Laptop GPU
igpu_name=Intel(R) UHD Graphics
[display]
original_refresh=120      ; 插电时要恢复到的刷新率
[state]
last_state=AC
autostart=1
refresh_lowered=0         ; 程序维护：电池模式下是否真的降过刷新率
```

想改插电目标刷新率，最省事的办法：把系统刷新率调到你喜欢值 → 右键托盘 → **以当前刷新率作为插电基准**。

---

## 从源码构建

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

用 Windows 自带的 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 直编，**不需要 MSBuild、不需要 NuGet、不需要装 .NET SDK**。产物 `dist\AutosleepGpu.exe`（约 420 KB，含图标）。

一个坑：`src/*.cs` 是 UTF-8 无 BOM，必须带 `/codepage:65001`，否则中文字符串会按 GBK 解析成乱码；而 `build.ps1` 自己存成带 BOM 的 UTF-8（PowerShell 5.1 的硬性要求）。

```
autosleep/
├─ app.manifest               asInvoker + Win7~11 兼容 + DPI
├─ build.ps1                  构建脚本（csc 直编）
├─ install.bat / uninstall.bat 一键安装 / 卸载（GBK 编码）
├─ assets/app.ico             应用图标（由 tools/IconGen.cs 生成）
├─ src/Native.cs              Win32 / SetupAPI / cfgmgr32 P/Invoke
├─ src/Config.cs              配置、日志、电源状态
├─ src/GpuManager.cs          WMI 枚举 + 虚拟卡过滤 + 独显核显判定 + 启停
├─ src/DisplayManager.cs      刷新率读写、>60Hz 判定
├─ src/Program.cs             入口、切换执行器、托盘、自检
└─ tools/IconGen.cs           ICO 生成器（无第三方依赖）
```

---

## 常见问题

**禁用独显后屏幕黑了一下 / 花屏？**
正常。面板由核显驱动时会瞬间重新握手，1–2 秒恢复。若**变全黑不恢复**，说明当前是独显直连（MUX dGPU-only）模式，立刻强制关机重进设备管理器启用独显，并切回混合模式后再用本工具。

**日志显示“禁用独显失败，错误码 31/5”？**
- 5 = 拒绝访问：没跑在管理员权限下；
- 31 = 设备被占用：正在跑游戏/渲染/CUDA 任务，等它退出即可，程序不会强杀。

**日志显示“调用成功”但设备管理器里还是启用？**
部分驱动版本需要重启才真正释放设备节点。重启后再观察一次。

**杀软/Defender 报毒？**
未签名 exe，行为又是“禁用硬件设备 + 创建登录计划任务”，容易被启发式命中。源码全在此仓库，可自行编译核对。想彻底解决需要代码签名证书。

**刷新率没变化？**
按设计，只有当前 > 60Hz 时才降，本就 60（或更低）就不动；插电侧同理，没降过就不会去“恢复”，避免覆盖你手动改的设置。

**外接显示器会受影响吗？**
刷新率只作用于主显示器，外接屏独立设置不受影响。

**换另一个 Windows 账户登录后没反应？**
计划任务归属于执行安装的账户。在那个账户下再运行一次 `install.bat` 即可。

---

## 风险与免责声明

- 本工具会**禁用硬件设备**。请在混合模式下使用，**独显直连（MUX dGPU-only）下禁用独显会导致黑屏**。
- 需要管理员权限，能改设备状态与登录计划任务。请只从本仓库 Release 或自行编译的版本使用。
- 部分机型/驱动在禁用独显后可能出现风扇策略异常、厂商控制中心报错，遇到请用 `uninstall.bat` 卸载并反馈 Issue。
- 软件按 MIT 协议「原样提供」，作者不对硬件损坏、数据丢失或保修问题承担责任。

## 关于作者

| 平台 | 账号 |
|---|---|
| B 站 | 高楼探险者 |
| 酷安 | 神123456 |

一个人折腾出来的小工具，用着有问题欢迎到 [Issues](../../issues) 提，附上日志（记得脱敏）最快。

## 许可

本项目采用**「署名许可」（Attribution Required License，基于 MIT）** © 2026 高楼探险者（B站：高楼探险者 ｜ 酷安：神123456）

一句话总结：**可以免费用、随便改、可以商用，但必须标注原作者与原始仓库地址，且不得移除署名。**

| 允许 | 要求 |
|---|---|
| ✅ 个人/公司/商业使用 | 源码：保留文件头或 README 中的署名与来源 |
| ✅ 修改、二次开发、再发布 | 二进制/安装包：在「关于」界面、文件信息或随附文档中标注 |
| ✅ 打包进你的视频/文章/教程 | 视频/文章：在简介或置顶评论注明来源仓库 |
| ✅ 再许可、销售 | 衍生作品：注明相对本项目做了哪些修改 |

原始来源：https://github.com/Cai1145141919/autosleep-gpu

违反署名条款的，授权自动终止。完整条款见 [LICENSE](LICENSE)。
