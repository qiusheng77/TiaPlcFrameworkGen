<div align="center">

# TIA Studio (`v0.3.0`)

**西门子博途（TIA Portal V16 ~ V21）多 PLC 模块化框架 · 威纶通 HMI · C# 上位机全栈联产台**

[![Version](https://img.shields.io/badge/Version-v0.3.0-2563EB?style=flat-square)](https://github.com/qiusheng77/TiaPlcFrameworkGen/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows%20x64%20%7C%20.NET%204.8-0F172A?style=flat-square)](#)
[![TIA Portal](https://img.shields.io/badge/TIA%20Portal-V16%20~%20V21-10B981?style=flat-square)](#)
[![Templates](https://img.shields.io/badge/Standard%20Blocks-50%20Templates%20%2F%209%20Layers-7C3AED?style=flat-square)](#)
[![Weintek & C#](https://img.shields.io/badge/HMI%20%26%20SDK-Weintek%20%2B%20Hsl%20C%23-0284C7?style=flat-square)](#)
[![License](https://img.shields.io/badge/License-MIT-F59E0B?style=flat-square)](LICENSE)

> **技术支持与定制交流**：**`技术支持-联系qiuqi19491001@gmail-齐`**

</div>

---

## 一、这个项目是用来干什么的？

在非标自动化与产线设备开发中，PLC 工程师接手一台新机器时，往往要把 **80% 的时间耗在高度重复、极易出错的基础架子搭建与 HMI/上位机对点表上**：
- 在博途里手动建立几十个分层文件夹、数据块、背景 DB、手自动切换、回原点与互锁保护框架；
- 每次换台机器都要重新找老项目复制气缸、电机、变频器、**PROFIdrive 报文 1/111/352、CiA 402 伺服、电缸、工业机器人 GI/GO 握手**及 **Modbus/S7/Socket 通讯代码**；
- 物理 IO 与逻辑耦合在一起导致无法跨工位复用，或者后期加设备重新生成时担心覆盖已经手写好的工艺步序；
- PLC 写完还要手工给 **威纶通触摸屏（EasyBuilder Pro）** 和 **C# 上位机** 一条条录入绝对地址与上百条中文报警表，改一次工位偏移全漂移！

**TIA Studio 的核心定位不是取代博途 IDE，而是成为工程师极速造机的全栈提效利器**：
1. **用 5 分钟搭好前 80% 的标准骨架（支持 Excel 整机点表导入）**：在轻量流畅的桌面端中可视化搭好（或直接从 Excel 点表导入）多 PLC -> 隔离工位 -> 50 套标准功能块与运动报文/通讯协议；
2. **一次建模，三端零误差联产**：
   - **博途 PLC 端（V16~V21）**：自动建立规范 00~04 分层目录、全隔离 `DB_IO_StXX`、可选物理地址自动映射与变量表 XML、工位开机三件套（`FC_StXX_Interlock` 防撞互锁 + `FB_StXX_Homing` 一键回原 + `FB_StXX_Sequence` 暂停/防卡滞步序）、集中总控 `DB_CentralCtrl [DB100]`（固定偏移 256 位精细离散报警）与断电保持配方 `DB_Param_Retain [DB150]`；
   - **威纶通 HMI 端**：自动输出 `04_HMI_Weintek/` 联产包，含 EasyBuilder Pro 绝对地址标签库 CSV 与 256 位事件登录精细报警 `.xlsx`/`.csv`；
   - **C# 上位机端（基于 `HslCommunication`）**：一键生成**整块 DB 单次批量轮询（`PollAllOnce()`）+ 本地大端序零延迟解包 + 256 位精细报警上升/下降沿事件 + DB150 配方读写**的企业级 SDK！
3. **Round-Trip 受保护用户代码区无损增量二次生成**：后期现场加气缸、加伺服、加传感器重新导出时，自动识别 `// <USER-CODE-START: ...>` 区块，**100% 保留工程师在博途里手写的现场映射、防撞互锁与工艺步序代码**，把最后 20% 顺滑留给博途精雕细琢！

---

## 二、实机界面展示 (`v0.3.0`)

### 1. 干净极简的欢迎起步页（支持直接从 Excel 点表建项）
启动软件默认不加载冗余数据，保持清爽整洁；支持一键创建空白工程模板、打开历史 `.json` 配置、**直接从整机 Excel 点表导入**、单设备起步或载入双 PLC 演示。

![欢迎起步页](docs/images/01_welcome_clean_start.png)

### 2. 可视化多 PLC 拓扑 + Excel 双向点表 + 可选物理地址 + 单块 SCL/LAD 实时切换
- 顶部支持多 PLC 管理、**Excel 整机双向导入/导出**、工位一键克隆、设备零冲突复制、`Ctrl+Z/Y` 多步撤销重做与全局搜索秒定位；
- 下方 IO 映射表新增可选 **`物理地址` 列（如 `%I0.0 / %Q0.1 / %IW64`）**：留空时保持 100% 纯隔离占位，填写后自动生成博途标准变量表 XML 与编译即用 `FC_StXX_MapIn/Out`，同时设备功能块始终 100% 物理 IO 解耦；
- 右侧实时预览当前块的 **原生 1:1 LAD 梯形图逻辑（含真实 IEC `TON` 超时定时器）/ SCL 代码 / 博途 XML**，支持任意单块/单工位独立切换语言！

![架构建模与单块LAD切换](docs/images/02b_actuator_compact_lad.png)

### 3. 9 大工业分层 · 50 套外置标准功能块库（含主流运动控制报文全集）
所有功能块全部外置于 `./Templates/` 目录，支持界面内新建/改名/删除分层、调整归属、一键导入外部博途 `.scl`/`.xml` 块，并支持 **SCL 纯代码 / LAD 梯形图逻辑 / LAD 博途 XML / 接口清单** 四态实时切换对比。

![分层模板库与运动控制报文](docs/images/04_layered_templates.png)

### 4. 256 位固定偏移集中总控 `DB100` & 工位开机三件套（防撞互锁 + 一键回原 + 受保护代码区）
- `DB_CentralCtrl [DB100]` 顶部固定字节偏移 `0..41` 永不漂移（`Mode 0..5` + `Alarm 6..41`，`alarmWords[0..15]` 精确映射 256 位精细中文故障原因），PLC、威纶通、C# 上位机三端由同一份 `AlarmCatalogService` 驱动；
- 每个工位自动生成防撞互锁 `FC_StXX_Interlock` 与一键回原 `FB_StXX_Homing`（先缩气缸后回伺服，内置 20s 回原超时）及受保护用户代码区 `<USER-CODE-START>`，二次加设备重导零覆盖！

| 256 位精细报警与固定偏移总控 (`55_CentralCtrl.scl`) | 防撞互锁与一键回原三件套 (`23b_St01_HomingAndInterlock.scl`) |
| :---: | :---: |
| ![集中总控DB100](docs/images/05_central_db_code.png) | ![防撞互锁与一键回原](docs/images/06_homing_interlock_code.png) |

### 5. 威纶通 EasyBuilder Pro 一键联产 + C# 高速批量 SDK + 在线联调台
一键导出威纶通绝对地址标签库 CSV 与 256 位精细事件报警 `.xlsx`/`.csv`，一键生成基于 `HslCommunication` 的整块 DB 批量轮询 C# 上位机 SDK，并支持直连 S7-1200 在线监控与点动测试。

![威纶通联产与C#高速SDK](docs/images/07_weintek_online_sdk.png)

### 6. 8 大工业通讯协议套件 + 博途分层项目树实时预览
支持按 PLC 一键勾选启用 8 大主流通讯协议，全部统一收口至 `FB_Comm_Manager` 与 `DB_CommData [DB200]`，右侧实时展示博途目录分层结构。

![工业通讯协议与目录预览](docs/images/03_plc_comm_suite.png)

---

## 三、`v0.3.0` 全量核心能力一览

| 模块 | 核心特性（均已通过 36 项端到端自动化校验） |
| :--- | :--- |
| **整机 Excel 双向点表** | 零外部依赖原生 OpenXML `.xlsx` / UTF-8 BOM `.csv` 双向导入导出（附带 Sheet2 全部 50 套标准功能块模板速查字典），支持电气工程师在 Excel 批量填完多 PLC、工位、设备与物理地址后一键生成整棵拓扑树。 |
| **可选物理地址自动映射** | IO 点表支持选填 `%I0.0 / %Q0.1 / %IW64`；留空保持 100% 物理 IO 隔离占位，填写后自动输出博途标准 `SW.Tags.PlcTagTable` XML (`PLC_Tags_Physical.xml`) 及编译即用的 `FC_StXX_MapIn/Out`（含取反 `NOT` 支持），功能块层始终零物理 IO 耦合。 |
| **工位开机工艺三件套** | 每工位自动生成防撞安全互锁 `FC_StXX_Interlock`、一键回原 `FB_StXX_Homing`（先气缸缩回再伺服回原 + 20s 超时）与增强型步序 `FB_StXX_Sequence`（支持集中暂停保持 `i_pause`、已回原联锁 `i_homed` 与 30s 单步防卡滞看门狗），自动接线至 SCL/LAD `OB1_Main`。 |
| **Round-Trip 无损增量合并** | 关键用户区植入 `// <USER-CODE-START: id>` ... `// <USER-CODE-END: id>` 保护锚点；二次增删设备重导出至同一目录时，自动合并新接口/新设备槽位并 **100% 保留手写工艺代码**，导出弹窗实时汇报新增/智能合并/保留区域/未变化统计。 |
| **256 位精细离散报警目录** | `DB_CentralCtrl [DB100]` 固定 0..41 字节头永不漂移，`alarmWords[0..15]` 位于 `DB100.DBW10..DBW40`；自动展开急停、回原超时、步序卡滞及各设备 UDT 故障码（如气缸 E1/E2/E3、电机过载/吸合/堵料、伺服 E901 等），严格遵循西门子大端序位映射（Bit0 = `DB100.DBX11.0`）。 |
| **威纶通 EasyBuilder Pro 联产** | 自动在 `04_HMI_Weintek/` 输出 `Weintek_AddressTags_S7Abs.csv`（涵盖 DB100 总控 + DB150 保持配方 + 各工位 DB101+ 按钮/状态）、`Weintek_EventLog_Alarms.xlsx/.csv`（256 位精细中文报警）与三步导入指南，开箱直连 S7-1200/1500 绝对地址驱动。 |
| **C# 高速批量 SDK (`HslCommunication`)** | `PollAllOnce()` 单周期仅需 1 次 `Plc.Read("DB100.0", 42)` + 每工位 1 次整块读 `DB_HMI_StXX`，本地大端序零延迟内存解包，内置 `AlarmCatalog` 256 位中文报警字典、`OnAlarmRaised` / `OnAlarmCleared` 边沿事件及 `DB150` 配方读写方法。 |
| **50 套分层模板 & 单块 SCL/LAD 混编** | 9 大工业分层外置热加载；任意单块/单工位支持 SCL 与 1:1 原生 LAD 梯形图（含 IEC `TON` 定时器）自由混编；全部 50 套模板 LAD XML 均通过 **西门子 Portal V21 & V17 官方 XSD Schema 零误差校验**，支持 V21 → V16~V20 一键降版本与博途 Openness 异步多 PLC 建项。 |

---

## 四、内置 50 套标准可复用功能块全景（9 大工业分层）

| 分层分类 | 数量 | 内置可复用标准功能块（外置于 `Templates/BuiltIn/`，支持热扩展） |
| :--- | :---: | :--- |
| **1. 电机与运动控制** | **10** | 单向启保停+点动 (`FB_MotorSimple`)、正反转互锁+限位 (`FB_MotorDirectRev`)、星三角降压启动 (`FB_MotorStarDelta`)、变频端子+模拟量 (`FB_MotorVfd`)、变频 RS485 (`FB_MotorVfdModbus`)、变频 7 段速 (`FB_MotorVfdMultiSpeed`)、电动滚筒积放 (`FB_MotorRollerConv`)、凸轮分割器/转盘 (`FB_RotaryTable`)、PTO 脉冲伺服 (`FB_ServoAxisPto`)、PROFINET 总线伺服 (`FB_ServoAxisPN`) |
| **2. 运动控制报文与机器人** | **12** | PROFIdrive **报文 1** (`FB_Drive_Tel1`)、**报文 2** (`FB_Drive_Tel2`)、**报文 20** (`FB_Drive_Tel20`)、**报文 352** (`FB_Drive_Tel352`)、**西门子报文 111 EPos 定位** (`FB_Drive_Tel111_EPos`)、**报文 110** (`FB_Drive_Tel110_EPos`)、**PLCopen 工艺轴封装(兼容报文 3/5/102/105)** (`FB_Axis_ToWrapper`)、**编码器报文 81/83** (`FB_Encoder_Tel81_83`)、**非周期动态转矩限幅** (`FB_Drive_AcyclicParam`)、**CiA 402 总线伺服全模式** (`FB_Motion_CiA402`)、**电缸坐标/推力定位** (`FB_ElecCylinder_Pos`)、**工业机器人 32/64B GI/GO 握手与视觉坐标** (`FB_Robot_StdHandshake`) |
| **3. 气动执行器** | **4** | 单电控气缸 (`FB_CylinderSingle`)、双电控气缸 (`FB_CylinderDouble`)、真空吸盘+破真空吹气 (`FB_VacuumGripper`)、气动夹爪+工件在位检测 (`FB_PneumaticClamp`) |
| **4. 阀门与过程控制** | **4** | 两通开关阀/角座阀 (`FB_ValveOnOff`)、比例调节阀模拟量闭环 (`FB_ValveAnalog`)、PID 温控+SSR PWM 占空比 (`FB_PidTempPwm`)、双泵主备自动轮换 (`FB_DualPumpAlt`) |
| **5. 传感器与模拟量** | **4** | 模拟量采集标定 (`FB_AnalogScale`)、模拟量输出反标定限幅 (`FB_AnalogOutput`)、光电/开关防抖与堵料检测 (`FB_SensorDebounce`)、高速计数测速/计米 (`FB_HighSpeedCounter`) |
| **6. 安全与声光信号** | **2** | 安全门/光栅/急停双通道监控 (`FB_SafetyZone`)、三色警示灯与蜂鸣器消音 (`FB_StackLight`) |
| **7. 视觉扫码与外设** | **2** | 工业视觉相机触发与 OK/NG 握手 (`FB_VisionTrigger`)、扫码枪/RFID 触发重试握手 (`FB_BarcodeReader`) |
| **8. 通用算法与统计 (LGF)** | **4** | 一阶低通平滑滤波 (`FB_LgfFilter`)、线性斜坡限速 (`FB_LgfRamp`)、滞环区间比较开关 (`FB_LgfHysteresis`)、产能节拍与良率统计 (`FB_LgfProductionOee`) |
| **9. 工业通讯协议** | **8** | RS485 Modbus RTU 主站（自动 `MODE:=4`）/ 从站、Modbus TCP 客户端 / 服务器、西门子 S7 `PUT/GET`、开放式 TCP Socket (`TSEND_C/TRCV_C`)、串口自由口 PtP、PROFINET IO 心跳看门狗 |

---

## 五、快速上手

### 方式 1：直接下载绿色免安装版（推荐）
1. 前往本仓库右侧 **[Releases](https://github.com/qiusheng77/TiaPlcFrameworkGen/releases)** 页面下载最新版 **`TIA_Studio_v0.3.0_Win64.zip`**，或直接下载仓库内置包 **[`release/TIA_Studio_v0.3.0_Win64.zip`](release/TIA_Studio_v0.3.0_Win64.zip)**；
2. 解压至任意目录（无需安装），双击运行 **`TiaPlcGen.Desktop.exe`**；
3. 点击 **「+ 创建空白工程模板」**、**「从 Excel 点表导入」** 或 **「双 PLC 产线演示」**，即可一键生成博途分层框架、威纶通标签/报警包与 C# 高速上位机 SDK！

> **系统环境要求**：Windows 10 / 11 (64 位)、.NET Framework 4.8（系统自带）。如需使用「生成博途项目 (`.ap`)」，需本机已安装西门子 TIA Portal V16~V21 及对应 Openness 组件（软件内「博途工程与联调」页提供一键管理员提权配置 Openness 用户组与免弹窗白名单）。

### 方式 2：从源码编译与运行 36 项端到端自动化自测
```powershell
# 1. 克隆仓库
git clone https://github.com/qiusheng77/TiaPlcFrameworkGen.git
cd TiaPlcFrameworkGen

# 2. 使用 MSBuild 编译（需准备 HslCommunication.dll 与 Newtonsoft.Json.dll，参见 ARCHITECTURE.md）
msbuild TiaPlcFrameworkGen.sln /t:Build /p:Configuration=Release /p:UseSharedCompilation=false /nr:false

# 3. 运行 36 项端到端自动化自检（含 50 套模板 V21/V17 XSD、Excel 闭环、Round-Trip 合并、256 位报警与威纶通/C# 联产）
.\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe --self-test
```

详细分层代码地图与开发者/AI 协作规范请参阅 [ARCHITECTURE.md](ARCHITECTURE.md)。

---

## 六、版本演进记录与远期路线图

- **`v0.1.0`**：50 套标准块（含 12 套主流运动控制报文与机器人块）、`DB_Param_Retain [DB150]` 断电保持体系、1:1 原生 LAD 定时器升级、克隆/撤销/搜索四件套。
- **`v0.2.0` + `v0.3.0`（当前已发布）**：
  - 整机多 PLC Excel (`.xlsx`/`.csv`) 双向导入导出（零依赖 OpenXML 编解码器）；
  - 可选物理地址自动映射（`PLC_Tags_Physical.xml` + 编译即用 `FC_MapIn/Out` + 功能块零物理 IO 隔离）；
  - 工位开机三件套（`FC_StXX_Interlock` 防撞互锁 + `FB_StXX_Homing` 一键回原 + `FB_StXX_Sequence` 暂停与 30s 看门狗）；
  - Round-Trip 受保护用户代码区无损增量二次合并与 Diff 汇报；
  - `DB_CentralCtrl [DB100]` 固定 0..41 字节头 + 256 位精细离散报警目录（三端唯一事实源）；
  - **威纶通 EasyBuilder Pro 联产包（CSV + Excel）** 与 **C# `HslCommunication` 整块批量轮询企业级 SDK**。
- **`v1.0.0`（远期规划）**：解耦多 PLC 平台导出适配器（向 CODESYS / 汇川 InoProShop / 倍福 TwinCAT 3 扩展 `PLCopen TC6 XML`）、团队模板资产包（`.tiapkg`）。

---

## 七、技术支持与开源许可

- **开源协议**：本项目基于 [MIT License](LICENSE) 开源，欢迎工业自动化同行 Star、Fork、提交 Issue 与共享自定义功能块模板！
- **技术支持 / 工业框架定制 / 交流反馈**：**`技术支持-联系qiuqi19491001@gmail-齐`**
