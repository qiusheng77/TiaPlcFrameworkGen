<div align="center">

# TIA Studio (`v0.5.0`)

**西门子博途（TIA Portal V16 ~ V21）多 PLC 模块化框架 · 零配置独立人机面板 (HMI) 全栈台**

[![Version](https://img.shields.io/badge/Version-v0.5.0-2563EB?style=flat-square)](https://github.com/qiusheng77/TiaPlcFrameworkGen/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows%20x64%20%7C%20.NET%204.8-0F172A?style=flat-square)](#)
[![TIA Portal](https://img.shields.io/badge/TIA%20Portal-V16%20~%20V21-10B981?style=flat-square)](#)
[![Templates](https://img.shields.io/badge/Standard%20Blocks-50%20Templates%20%2F%209%20Layers-7C3AED?style=flat-square)](#)
[![HMI Runtime](https://img.shields.io/badge/Zero--Config%20HMI-Standalone%20EXE%20%7C%20Weintek%20%7C%20HTML5%20%7C%20FUXA-0F766E?style=flat-square)](#)
[![Self Tests](https://img.shields.io/badge/Self--Tests-45%2F45%20PASS%20%7C%200%20SCL%20Symbol%20Errors-16A34A?style=flat-square)](#)
[![License](https://img.shields.io/badge/License-MIT-F59E0B?style=flat-square)](LICENSE)

> **技术支持与定制交流**：**`技术支持-联系qiuqi19491001@gmail-齐`**

</div>

---

## 一、这个项目是用来干什么的？

在非标自动化与产线设备开发中，工程师接手一台新机器时，80% 的时间都耗在重复搭建 PLC 骨架和触摸屏画面、核对成百上千条 IO/报警地址上。

**TIA Studio 的核心工作流：先搭 PLC 框架、只写工艺逻辑；全部改完后再独立一键生成零配置、双击即可直接上线运行的人机面板程序！**

- **博途 PLC 生成**与**人机面板程序生成**采用 **分离式独立按钮**（`生成博途项目 (.ap)` / `生成人机面板程序`），便于在开发阶段反复增删工位/设备后再生成最终触摸屏，互不掣肘！
- 内置 **SCL 静态 UDT/DB 成员符号校验器**（`SclStaticSymbolVerifier`），在进入博途编译前即可 100% 拦截未定义成员与字段拼写错误，保证全套生成代码进博途零编译报错。

```text
[现场真实 IO]        [PLC 业务隔离层]             [HMI 统一中间变量桥接层 (零物理IO直连!)]            [独立生成的多形态人机面板成品]
%I0.0 / %Q0.0  ──▶  DB_IO_St01 / DB_IO_St02  ──▶  DB_HMI_Bridge [DB300, 固定非优化布局]              ├─ 1. 零配置独立工控触屏程序 TiaPlcGen.HmiRuntime.exe (双击即跑!)
(自动入博途变量表)   FC_StXX_MapIn/Out             ├─ SysZone    (0..63B)    模式/启停/回原/产能/心跳  ├─ 2. 威纶通 EasyBuilder Pro 整套导入包 (+可选本地母版)
                                                  ├─ IoMonitor  (64..319B)  256DI / 256DO / 32AI/AO  ├─ 3. 软件内实时可交互 HMI 仿真台 (支持 250ms 直连 S7 轮询)
                    DB_HMI_St01..StXX  ────────▶  ├─ Cyl/Nozzle (CY01..50 / NZ01..20 固定步距槽位)   ├─ 4. 独立单文件交互式 HTML5 触摸屏 (.html)
                    DB_Param_Retain    ────────▶  ├─ AxisSlots  (M01..32 轴 + 1..16点位在线示教回读) └─ 5. MIT 开源 FUXA Web SCADA (.json) + C# 高速 SDK
                    FC_HMI_BridgeSync             └─ Custom     (自定义 Bool / Int / Real 中间变量)
```

---

## 二、实机界面展示 (`v0.5.0`)

### 1. 全新独立可运行工控触屏程序 (`TiaPlcGen.HmiRuntime.exe` · 零配置双击即用)
点击 **「生成人机面板程序」** 后自动在 `01_可直接运行_工控触屏程序/` 目录中产出独立可执行程序 `TiaPlcGen.HmiRuntime.exe` 与 `hmi_project.json`：
- **开箱即用**：双击 `启动人机面板.bat` 即刻进入完整 **8 大工业标准画面**（运行主页 / 工站手动 / 分页气缸与吸嘴 / 马达与伺服 10 点位在线示教 / 16 点分页 IO 监控矩阵 / 256 位实时与历史报警 CSV / 配方与自定义变量 / 系统 IP 改配与保养），支持 **`F11` 全屏工控 Kiosk 模式**；
- **在线 200ms 批量轮询 & 无缝离线仿真**：未接 PLC 时可离线演练全套逻辑，接上真实 S7-1200 后点顶栏 **「连接 PLC」** 立即以连续字节包高速读写 `DB300` / `DB100` / `DB150`（绝不直连物理 `%I/%Q`），报警边沿自动记录至本地 `alarm_history.csv`！

| 独立工控触屏 · 运行主页（8 画面导航 + 心跳 + `F11` 全屏） | 独立工控触屏 · 伺服轴调试与 1~10 点位在线示教 (`DB150` 断电保持) |
| :---: | :---: |
| ![独立工控触屏主页](docs/images/10_hmi_runtime_home.png) | ![独立工控触屏伺服示教](docs/images/11_hmi_runtime_axis_teach.png) |

| 独立工控触屏 · 16 点分页 IO 监控矩阵（严守 `DB300` 零物理 IO） | TIA Studio 桌面端 · 分离式 PLC/HMI 生成与 250ms 实时仿真台 |
| :---: | :---: |
| ![独立工控触屏IO矩阵](docs/images/12_hmi_runtime_io_matrix.png) | ![桌面端人机设计台](docs/images/08_hmi_panel_preview.png) |

### 2. 干净极简的欢迎起步页 & 可视化多 PLC 拓扑建模
| 干净欢迎起步页（支持无损 Excel 双向点表） | 多 PLC 拓扑 + 可选物理地址 + 单块 SCL/LAD 实时切换 |
| :---: | :---: |
| ![欢迎起步页](docs/images/01_welcome_clean_start.png) | ![架构建模与单块LAD切换](docs/images/02b_actuator_compact_lad.png) |

### 3. 9 大工业分层 · 50 套外置标准块 & 中间变量隔离映射总表
| 9 大工业分层 · 50 套标准功能块（含主流运动报文与机器人） | 中间变量与 IO 隔离映射管理台（零物理 `%I/%Q` 直连） |
| :---: | :---: |
| ![分层模板库](docs/images/04_layered_templates.png) | ![中间变量与IO隔离映射表](docs/images/09_hmi_intermediate_map.png) |

---

## 三、`v0.5.0` 全量升级与核心能力一览（45 / 45 项自动化严测通过）

| 模块 | `v0.5.0` 核心升级与工业特性 |
| :--- | :--- |
| **零编译错误与运行态闭环修复** | ① 修复 `typeSysCtrl.pulse1Hz` + 新增真实 1Hz 软件振荡器 (`instPulseTimer`)；② 修复 `DB_CentralCtrl.Mode` 脉冲死锁（`FC_Central_PostSync` 末尾单周期自动清零）；③ 全量校正 `FC_HMI_BridgeSync` 中 7 大 UDT / `DB_Param_Retain.Recipe` 真实字段名并接通 **1..16 点位在线示教回读**；④ 升级 `FB_StXX_Homing` 等待全部气缸真实 `atHome` 到位后再回伺服原点 (`isHomed`)；⑤ 新增内置 **`SclStaticSymbolVerifier`** 静态符号校验器，全量 7 大 UDT + 8 协议 **0 处未定义成员错误**！ |
| **博途 Openness 开箱即联** | ① 自动将 `PLC_Tags_Physical.xml` 注册至导入清单，在导入 `FC_MapIn/Out` 前先行导入博途 PLC 变量表；② 新建 S7-1200 CPU 时自动开启 **`PermitAccessWithPutGet = True`**，免去现场手工勾选 PUT/GET 的繁琐步骤。 |
| **独立零配置工控触屏 (`HmiRuntime.exe`)** | 新增独立项目 `TiaPlcGen.HmiRuntime.exe`，随 **「生成人机面板程序」** 一键随包拷贝并产出 `hmi_project.json` + `启动人机面板.bat`；支持 4 套视觉皮肤、200ms S7-1200 连续块轮询、按住点动 `JOG+/-`、1..10 点位在线示教、256 位报警历史 CSV 导出、现场免编译改 IP 重连与 `F11` 全屏 Kiosk！ |
| **分离式生成 & 桌面端增强** | 保持 **`生成博途项目 (.ap)`** 与 **`生成人机面板程序`** 严格解耦独立；桌面端 `HmiStudioView` 新增 250ms 真实 S7 轮询定时器与 **「试运行触屏 (.exe)」** 一键启动；保存/导出前自动强制提交 `DataGrid` 未失焦单元格编辑；新增 `DB300` / `DB100` 容量越界预警（拒绝静默截断）。 |
| **LAD 语义防丢 & 无损 Excel 双向** | 复杂报文/PID/变频/伺服块在 LAD 模式下自动保留完整 SCL 算法核（外层工位调用块仍为原生 LAD 调用方框），开关气缸/电机原生 LAD 完整包含手动点动与到位状态回写；Excel `.xlsx` 新增第 3 页隐藏元数据 `工程配置元数据_勿删`，实现 CPU 订货号、通讯套件、工艺参数与 HMI 配置的 **100% 无损双向往返**。 |

---

## 四、快速上手

### 方式 1：直接下载绿色免安装版（推荐）
1. 前往右侧 **[Releases](https://github.com/qiusheng77/TiaPlcFrameworkGen/releases)** 页面下载最新版 **`TIA_Studio_v0.5.0_Win64.zip`**，或直接下载仓库内置包 **[`release/TIA_Studio_v0.5.0_Win64.zip`](release/TIA_Studio_v0.5.0_Win64.zip)**；
2. 解压至任意目录（无需安装，内置完整 `TiaPlcGen.HmiRuntime.exe` 与 50 套标准模板库），双击运行 **`TiaPlcGen.Desktop.exe`**；
3. **第 1 步（搭 PLC 框架）**：新建或从 Excel 导入多 PLC 与工位设备 -> 点击 **`生成博途项目 (.ap)`** -> 在博途中只专注编写核心工艺步序；
4. **第 2 步（出成品人机面板）**：全部设备定型后切换到 **「人机面板与中间变量」** -> 点击 **`生成人机面板程序`** -> 双击输出目录中的 **`启动人机面板.bat`** 或将威纶通导入包直接导入 EasyBuilder Pro 即可上线运行！

### 方式 2：从源码编译与运行 45 项端到端自动化自测
```powershell
git clone https://github.com/qiusheng77/TiaPlcFrameworkGen.git
cd TiaPlcFrameworkGen
msbuild TiaPlcFrameworkGen.sln /t:Rebuild /p:Configuration=Release /p:UseSharedCompilation=false /nr:false /m:1
Start-Process .\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe -ArgumentList "--self-test","selftest.txt" -Wait -PassThru
```

详细五工程分层代码地图与 AI/工程师协作开发食谱请参阅 [ARCHITECTURE.md](ARCHITECTURE.md)。

---

## 五、版本演进记录与远期路线图

- **`v0.1.0`**：50 套标准块（含 12 套主流运动报文与机器人）、`DB_Param_Retain [DB150]` 断电保持配方、1:1 原生 LAD 定时器升级、克隆/撤销/搜索。
- **`v0.2.0` + `v0.3.0`**：整机 Excel 双向点表、可选物理映射、工位回原/互锁/步序三件套、Round-Trip 无损合并、256 位精细报警、威纶通与 C# 高速 SDK 联产。
- **`v0.4.0`**：`DB_HMI_Bridge [DB300]` 中间变量桥接层、4 套工业 HMI 皮肤实时交互预览、威纶通 26 列原生事件表/文字标签库/宏、FUXA JSON & HTML5 触屏导出。
- **`v0.5.0`（当前已发布）**：**全量代码审查缺陷清零 + 零配置独立可运行工控触屏 (`TiaPlcGen.HmiRuntime.exe`)**——彻底修复 UDT 字段错配与脉冲总控死锁、新增 SCL 静态符号校验器、自动导入物理变量表与开启 PUT/GET、实现 1..16 点位在线示教、无损 Excel 双向元数据、分离式 PLC/HMI 生成与双击直跑 8 画面工控触摸屏程序（45/45 项自动化严测通过）。
- **`v1.0.0`（远期规划）**：解耦多 PLC 平台导出适配器（向 CODESYS / 汇川 InoProShop / 倍福 TwinCAT 3 扩展 `PLCopen TC6 XML`）、博途 WinCC Openness 画面直生、团队模板资产包（`.tiapkg`）。

---

## 六、技术支持与开源许可

- **开源协议**：本项目基于 [MIT License](LICENSE) 开源，欢迎工业自动化同行 Star、Fork、提交 Issue 与共享自定义功能块与 HMI 模板！
- **技术支持 / 工业框架定制 / 交流反馈**：**`技术支持-联系qiuqi19491001@gmail-齐`**
