<div align="center">

# TIA Studio (`v0.4.0`)

**西门子博途（TIA Portal V16 ~ V21）多 PLC 模块化框架 · 人机面板 (HMI) 全栈联产台**

[![Version](https://img.shields.io/badge/Version-v0.4.0-2563EB?style=flat-square)](https://github.com/qiusheng77/TiaPlcFrameworkGen/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows%20x64%20%7C%20.NET%204.8-0F172A?style=flat-square)](#)
[![TIA Portal](https://img.shields.io/badge/TIA%20Portal-V16%20~%20V21-10B981?style=flat-square)](#)
[![Templates](https://img.shields.io/badge/Standard%20Blocks-50%20Templates%20%2F%209%20Layers-7C3AED?style=flat-square)](#)
[![HMI Studio](https://img.shields.io/badge/HMI%204--Target-Weintek%20%7C%20FUXA%20%7C%20HTML5%20%7C%20WPF-0F766E?style=flat-square)](#)
[![License](https://img.shields.io/badge/License-MIT-F59E0B?style=flat-square)](LICENSE)

> **技术支持与定制交流**：**`技术支持-联系qiuqi19491001@gmail-齐`**

</div>

---

## 一、这个项目是用来干什么的？

在非标自动化与产线设备开发中，工程师接手一台新机器时，80% 的时间都耗在重复搭建 PLC 骨架和触摸屏画面、核对成百上千条 IO/报警地址上。

**TIA Studio 的核心理念：一次建模，同步生成「PLC 隔离框架 + 中间变量桥接层 + 四端人机面板 (HMI) 框架」，同时把最后 20% 核心工艺顺滑交回博途与组态软件精雕细琢！**

```text
[现场真实 IO]        [PLC 业务隔离层]             [HMI 统一中间变量桥接层 (零物理IO直连!)]            [多形态人机面板载体]
%I0.0 / %Q0.0  ──▶  DB_IO_St01 / DB_IO_St02  ──▶  DB_HMI_Bridge [DB300, 固定非优化布局]              ├─ 1. 软件内置实时可交互 HMI 触屏预览 (支持直连S7)
(可选填写)          FC_StXX_MapIn/Out             ├─ SysZone    (0..63B)    模式/启停/回原/产能/心跳  ├─ 2. 威纶通 EasyBuilder Pro 整套导入包 (+本地母版)
                                                  ├─ IoMonitor  (64..319B)  256DI / 256DO / 32AI/AO  ├─ 3. MIT 开源 FUXA Web SCADA 工程 (.json)
                    DB_HMI_St01..StXX  ────────▶  ├─ Cyl/Nozzle (CY01..50 / NZ01..20 固定步距槽位)   ├─ 4. 独立单文件交互式 HTML5 触摸屏效果图 (.html)
                    DB_Param_Retain    ────────▶  ├─ AxisSlots  (M01..32 轴与10点位教导固定槽位)      └─ 5. 独立 C# WPF 工控机触屏源码 + HslCommunication SDK
                    FC_HMI_BridgeSync             └─ Custom     (自定义 Bool / Int / Real 中间变量)
```

---

## 二、实机界面展示 (`v0.4.0`)

### 1. 干净极简的欢迎起步页（支持直接从整机 Excel 点表建项）
![欢迎起步页](docs/images/01_welcome_clean_start.png)

### 2. 全新「人机面板框架」实时交互预览台 & 独立「生成人机面板框架」按钮
- 内置 **4 套主流工业 HMI 框架风格**（经典非标多页工业风 CY/NZ/M 槽位、深色现代 SCADA 大屏风、精益紧凑 7/10 寸小屏风、多工位产线 OEE 看板风）与 **5 档工业分辨率**；
- 软件内直接呈现 **高保真可交互工业触屏效果**（7 大页面自由切换、点击按钮体验手自动/回原/IO 点亮/256 位报警触发，还可一键切换 **直连真实 S7-1200 在线实操**！）；
- 点击独立 **「生成人机面板框架」** 按钮，一次性输出 PLC 桥接块 + 威纶通官方导入包 + 开源 FUXA JSON + 单文件 HTML5 触屏 + C# WPF 工控触屏源码！

| 实时交互式 HMI 触屏主页 (`DB300` 中间变量桥接) | IO 隔离监控矩阵页（严格绑定 `DB300.IoMonitor`，零物理 `%I/%Q`） |
| :---: | :---: |
| ![人机面板实时预览](docs/images/08_hmi_panel_preview.png) | ![IO监控矩阵页](docs/images/08b_hmi_io_matrix.png) |

### 3. 中间变量与 IO 隔离映射管理台（完整溯源 + 自由增删自定义中间变量）
清晰列出全部系统总控、DI/DO/AI/AO 监控、气缸 `CY01~50`、吸嘴 `NZ01~20`、马达/伺服轴 `M01~32`、256 位报警与自定义中间变量的 **`PLC 隔离源 ↔ S7 中间地址 (DB300/DB100) ↔ 威纶通地址 ↔ 绑定画面`** 对应关系，支持自由增删自定义中间变量并一键导出 Excel 核对表。

![中间变量与IO隔离映射表](docs/images/09_hmi_intermediate_map.png)

### 4. 可视化多 PLC 拓扑 + Excel 双向点表 + 可选物理地址 + 单块 SCL/LAD 实时切换
![架构建模与单块LAD切换](docs/images/02b_actuator_compact_lad.png)

### 5. 9 大工业分层 · 50 套外置标准功能块库（含主流运动控制报文与机器人全集）
![分层模板库与运动控制报文](docs/images/04_layered_templates.png)

### 6. 256 位固定偏移总控 `DB100` & 工位开机三件套（防撞互锁 + 一键回原 + Round-Trip 保护区）
| 256 位精细报警与固定偏移总控 (`55_CentralCtrl.scl`) | 防撞互锁与一键回原三件套 (`23b_St01_HomingAndInterlock.scl`) |
| :---: | :---: |
| ![集中总控DB100](docs/images/05_central_db_code.png) | ![防撞互锁与一键回原](docs/images/06_homing_interlock_code.png) |

---

## 三、`v0.4.0` 全量核心能力一览

| 模块 | 核心特性（均已通过 40 / 40 项端到端自动化校验） |
| :--- | :--- |
| **HMI 中间变量隔离层 (`DB300`)** | 新增固定非优化 `DB_HMI_Bridge [DB300]`（2640 字节固定布局）与 `FC_HMI_BridgeSync`；自动把各工位 `DB_IO_StXX` 汇总至 `IoMonitor`、把设备自动分配至 `CY01..50` / `NZ01..20` / `M01..32` 固定槽位，并支持自定义 `Bool/Int/Real` 中间变量与 Round-Trip 保护区；**HMI 永远不直连真实物理 `%I/%Q`**！ |
| **四端 HMI 框架一键直生** | 独立「生成人机面板框架」主按钮一次输出：① **软件内实时可交互预览（支持直连 S7-1200）**；② **威纶通 EasyBuilder Pro 官方全套导入包**（地址标签 CSV + 完整 `CY/NZ/M/M..P1..10/DI/DO` **文字标签库 `.xlsx`** + 官方 **26 列原生事件报警 `.xlsx`** + 索引寄存器宏 `.mcr` + 可选本地 `.emtp/.cmtp` 母版自动拷贝与一键启动本机 EBPro）；③ **MIT 开源 FUXA Web SCADA 工程 `.json`**（4 画面 SVG + SiemensS7 驱动）；④ **零依赖单文件交互式 HTML5 触摸屏 `.html`**；⑤ **独立 C# WPF 工控机触屏源码**。 |
| **整机 Excel 双向点表 + 可选物理映射** | 零依赖 OpenXML `.xlsx` / `.csv` 双向导入导出（附 50 套模板速查 Sheet2）；选填 `%I0.0 / %Q0.1 / %IW64` 后自动输出博途 `PLC_Tags_Physical.xml` 与编译即用 `FC_StXX_MapIn/Out`，同时功能块层严格零物理 IO 耦合。 |
| **工位开机三件套 + Round-Trip 无损合并** | 每工位自动生成 `FC_StXX_Interlock`（防撞互锁）+ `FB_StXX_Homing`（一键回原）+ `FB_StXX_Sequence`（暂停与 30s 防卡滞看门狗）；二次增删设备重导自动保留所有 `// <USER-CODE-START>` 用户手写区。 |
| **256 位精细报警 + C# 高速批量 SDK** | `DB_CentralCtrl [DB100]` 固定 0..41 字节永不漂移；`CSharpSdkCodeGenerator` 生成单次批量读取 `PollAllOnce()` + 256 位报警边沿事件 `OnAlarmRaised/OnAlarmCleared` + `DB150` 保持配方读写。 |
| **50 套外置模板 & 单块 SCL/LAD 混编** | 9 大工业分层（含 12 套 PROFIdrive / CiA 402 / 电缸 / 机器人报文与 8 大通讯协议）；任意单块/单工位支持 SCL 与原生 1:1 LAD（含 IEC `TON` 定时器）自由混编；全部 50 套模板与 `OB1_Main.xml` 均通过 **西门子 Portal V21 & V17 官方 XSD Schema 零误差校验**。 |

---

## 四、快速上手

### 方式 1：直接下载绿色免安装版（推荐）
1. 前往右侧 **[Releases](https://github.com/qiusheng77/TiaPlcFrameworkGen/releases)** 页面下载最新版 **`TIA_Studio_v0.4.0_Win64.zip`**，或直接下载仓库内置包 **[`release/TIA_Studio_v0.4.0_Win64.zip`](release/TIA_Studio_v0.4.0_Win64.zip)**；
2. 解压至任意目录（无需安装），双击运行 **`TiaPlcGen.Desktop.exe`**；
3. 点击 **「双 PLC 产线演示」** 或 **「从 Excel 点表导入」** -> 切换到左侧 **「人机面板与中间变量」** -> 切换 4 套工业风格实时体验触屏效果，点击 **「生成人机面板框架」** 一键产出全套交付物！

### 方式 2：从源码编译与运行 40 项端到端自动化自测
```powershell
git clone https://github.com/qiusheng77/TiaPlcFrameworkGen.git
cd TiaPlcFrameworkGen
msbuild TiaPlcFrameworkGen.sln /t:Build /p:Configuration=Release /p:UseSharedCompilation=false /nr:false
.\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe --self-test
```

详细分层代码地图与 AI/工程师协作开发食谱请参阅 [ARCHITECTURE.md](ARCHITECTURE.md)。

---

## 五、版本演进记录与远期路线图

- **`v0.1.0`**：50 套标准块（含 12 套主流运动报文与机器人）、`DB_Param_Retain [DB150]` 断电保持配方、1:1 原生 LAD 定时器升级、克隆/撤销/搜索。
- **`v0.2.0` + `v0.3.0`**：整机 Excel 双向点表、可选物理映射、工位回原/互锁/步序三件套、Round-Trip 无损合并、256 位精细报警、威纶通与 C# 高速 SDK 联产。
- **`v0.4.0`（当前已发布）**：**HMI 人机面板全栈引擎与中间变量隔离体系**——`DB_HMI_Bridge [DB300]` + `FC_HMI_BridgeSync`、内置 4 套工业 HMI 皮肤实时交互预览（支持直连 S7-1200）、中间变量与槽位管理台、独立「生成人机面板框架」按钮（威纶通 26 列报警/文字标签库/宏/本地母版 + MIT 开源 FUXA JSON + 单文件 HTML5 面板 + C# WPF 源码）。
- **`v1.0.0`（远期规划）**：解耦多 PLC 平台导出适配器（向 CODESYS / 汇川 InoProShop / 倍福 TwinCAT 3 扩展 `PLCopen TC6 XML`）、博途 WinCC Openness 画面直生、团队模板资产包（`.tiapkg`）。

---

## 六、技术支持与开源许可

- **开源协议**：本项目基于 [MIT License](LICENSE) 开源，欢迎工业自动化同行 Star、Fork、提交 Issue 与共享自定义功能块与 HMI 模板！
- **技术支持 / 工业框架定制 / 交流反馈**：**`技术支持-联系qiuqi19491001@gmail-齐`**
