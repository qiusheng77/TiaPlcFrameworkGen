<div align="center">

# TIA Studio (`v0.1.0`)

**西门子博途（TIA Portal V16 ~ V21）S7-1200 / S7-1500 多 PLC 模块化程序框架生成器**

[![Version](https://img.shields.io/badge/Version-v0.1.0-2563EB?style=flat-square)](https://github.com/qiusheng77)
[![Platform](https://img.shields.io/badge/Platform-Windows%20x64%20%7C%20.NET%204.8-0F172A?style=flat-square)](#)
[![TIA Portal](https://img.shields.io/badge/TIA%20Portal-V16%20~%20V21-10B981?style=flat-square)](#)
[![Templates](https://img.shields.io/badge/Standard%20Blocks-50%20Templates%20%2F%209%20Layers-7C3AED?style=flat-square)](#)
[![License](https://img.shields.io/badge/License-MIT-F59E0B?style=flat-square)](LICENSE)

> **技术支持与定制交流**：**`技术支持-联系QQ:1569491335-齐`**

</div>

---

## 一、这个项目是用来干什么的？

在非标自动化与产线设备开发中，PLC 工程师接手一台新机器时，往往要把 **80% 的时间耗在高度重复、极易出错的基础架子搭建上**：
- 在博途里手动建立几十个分层文件夹、数据块、背景 DB、手自动切换与急停复位框架；
- 每次换台机器都要重新找老项目复制气缸、电机、变频器、**PROFIdrive 报文 1/111/352、CiA 402 伺服、电缸、工业机器人 GI/GO 握手**及 **Modbus/S7/Socket 通讯代码**；
- 物理 IO 与逻辑耦合在一起导致无法跨工位复用；断电保持参数、集中报警汇总与独立工位控制块散落各处，触摸屏与上位机对地址对到崩溃。

**TIA Studio 的核心定位不是取代博途 IDE，而是成为工程师极速造机的配套提效利器**：
1. **用 5 分钟搭好前 80% 的标准骨架**：在轻量流畅的桌面端中可视化搭好多 PLC -> 隔离工位 -> 标准功能块与运动报文/通讯协议；
2. **一键生成并导入博途（支持 V16~V21）**：自动建立规范的 00~04 分层目录、全隔离 `DB_IO_StXX`、独立控制块 `DB_HMI_StXX`、集中报警/手自动总控 `DB_CentralCtrl [DB100]`、断电保持参数与 16 点位配方块 `DB_Param_Retain [DB150]`、以及 6 步极简主调度 `OB1_Main`；
3. **把最后 20% 顺滑交回博途精雕细琢**：打开博途只需填好 `FC_StXX_MapIn/Out` 物理 IO 映射，即可直接在干净规范的 `FB_StXX_Sequence` 中专心编写机器核心工艺逻辑！

---

## 二、实机界面展示

### 1. 干净极简的欢迎起步页（按需新建空白工程）
启动软件默认不加载冗余数据，保持清爽整洁；支持一键创建空白工程模板、打开历史配置、单设备快速起步或载入双 PLC 产线演示。

![欢迎起步页](docs/images/01_welcome_clean_start.png)

### 2. 可视化多 PLC 拓扑 + 分类级联选型 + 单块 SCL / LAD 梯形图实时切换
- 支持多台 PLC 站点同工程管理、**工位一键克隆 / 设备零冲突复制 / `Ctrl+Z` 多步撤销重做 / 全局搜索秒定位**；
- 下方采用紧凑双栏设计：左侧支持两级分类筛选与精简 IO 表（模拟量上下限按需显隐）+ 断电保持参数配置；右侧实时预览当前块的 **原生 1:1 LAD 梯形图逻辑（含 IEC `TON` 动作超时定时器）/ SCL 代码 / 博途 XML**，每个设备与每个工位均可自由切换生成 SCL 或 LAD！

![架构建模与单块LAD切换](docs/images/02b_actuator_compact_lad.png)

### 3. 9 大工业分层 · 50 套外置标准功能块库（含主流运动控制报文全集）
所有功能块全部外置于 `./Templates/` 目录，支持界面内**新建/改名/删除分层、调整归属、一键导入外部博途 `.scl`/`.xml` 块**，并支持 **SCL 纯代码 / LAD 梯形图逻辑 / LAD 博途 XML / 接口清单** 四态实时切换对比。

![分层模板库与运动控制报文](docs/images/04_layered_templates.png)

### 4. 8 大工业通讯协议套件 + 博途分层项目树实时预览
支持按 PLC 一键勾选启用 8 大主流通讯协议，全部统一收口至 `FB_Comm_Manager` 与 `DB_CommData [DB200]`，右侧实时展示博途目录分层结构。

![工业通讯协议与目录预览](docs/images/03_plc_comm_suite.png)

### 5. 集中总控 `DB_CentralCtrl [DB100]` 与断电保持配方 `DB_Param_Retain [DB150]`
既保留每个工位完全独立的 `DB_IO_StXX` / `DB_HMI_StXX`，又自动生成集中手自动/报警总控 `DB100`（含 128 位连续报警字）与断电保持参数及 16 点位伺服配方 `DB150 [RETAIN]`。

| 集中报警与手自动总控 (`55_CentralCtrl.scl`) | 断电保持参数与 16 点位配方 (`56_ParamRetain.scl`) |
| :---: | :---: |
| ![集中总控DB100](docs/images/05_central_db_code.png) | ![断电保持DB150](docs/images/06_retain_param_code.png) |

---

## 三、核心特性一览 (`v0.1.0`)

- **严格分层与模块 IO 隔离**：自动生成 `00_系统组织与模式`、`01_标准功能块库`、`02_IO映射_用户填写`、`03_工位模块/StXX_*`、`04_通信驱动` 五层程序块及两层数据类型；全线零物理 `%I/%Q` 硬编码，所有单背景 DB 均严格符合西门子标准 `Instance DB` 规范。
- **单块级 & 工位级 SCL / LAD 梯形图自由切换 + 跨版本降级**：
  - 既可全局选择全套 SCL / 混合 SCL+LAD / 全套 LAD，也可对**任意单个设备或单个工位独立切换 SCL 或 LAD 梯形图**；
  - 全部 50 套内置模板合成的原生 LAD XML（含真实 IEC `TON` 动作超时定时器与互锁网络）均通过**西门子 Portal V21 & V17 官方 XSD Schema 零误差校验**；
  - 内置 SimaticML XML 降版本清洗引擎，支持 V21 一键降级至 V20 / V19 / V18 / V17 / V16。
- **集中控制 + 断电保持双重保障**：
  - `DB_CentralCtrl [DB100]` + `FC_Central_PreSync / PostSync`：一处集中控制全线手自动、一键复位、工位启停，并集中汇总 128 位 HMI 离散报警字；
  - `DB_Param_Retain [DB150, RETAIN]` + `FC_Param_Apply`：气缸超时、变频频率、量程报警限、PID 参数、伺服 16 点位教导坐标表全部断电保持，开机自动同步生效。
- **多 PLC 博途 Openness 异步一键建项**：自动探测本机 TIA Portal V16~V21（原生适配 V21 模块化 `net48` Openness API），支持同一 `.ap` 项目内批量创建多台 PLC 并按严格拓扑依赖顺序分层导入。
- **基于 `HslCommunication` 的在线联调与 C# SDK 生成**：自动计算非优化 `DB_HMI_StXX` 精确 S7 字节偏移，一键生成 C# 上位机强类型读写源码并支持在线监控/点动快测。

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
1. 前往本仓库右侧 **[Releases](../../releases)** 页面，或直接下载仓库内置的绿色打包文件 **[`release/TIA_Studio_v0.1.0_Win64.zip`](release/TIA_Studio_v0.1.0_Win64.zip)**；
2. 解压至任意英文或中文目录（无需安装），双击运行 **`TiaPlcGen.Desktop.exe`**；
3. 点击 **「+ 创建空白工程模板」** 或 **「载入双 PLC 产线演示」**，即可体验完整架构建模、代码预览、源码包导出与一键生成博途 `.ap` 项目！

> **系统环境要求**：Windows 10 / 11 (64 位)、.NET Framework 4.8（系统自带）。如需使用「一键生成博途 `.ap` 项目」，需本机已安装西门子 TIA Portal V16~V21 及对应 Openness 组件（软件内「博途工程与联调」页提供一键管理员提权配置 Openness 用户组与免弹窗白名单）。

### 方式 2：从源码编译与运行自动化自测
```powershell
# 1. 克隆仓库
git clone https://github.com/qiusheng77/TiaPlcFrameworkGen.git
cd TiaPlcFrameworkGen

# 2. 使用 MSBuild 编译（需准备 HslCommunication.dll 与 Newtonsoft.Json.dll，参见 ARCHITECTURE.md）
msbuild TiaPlcFrameworkGen.sln /t:Build /p:Configuration=Release

# 3. 运行 30 项端到端自动化自检（含 50 套模板 XSD 校验与 50 台设备 10ms 性能基准）
.\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe --self-test
```

详细模块架构、代码目录说明与开发者/AI 扩展食谱请参阅 [ARCHITECTURE.md](ARCHITECTURE.md)。

---

## 六、后续版本演进路线图

- **`v0.1.0`（当前已发布）**：50 套标准块（含 12 套主流运动控制报文与机器人块）、`DB_Param_Retain [DB150]` 断电保持体系、1:1 原生 LAD 定时器升级、克隆/撤销/搜索四件套。
- **`v0.2.0`（计划中）**：整机 Excel 点表双向导入导出（支持可选物理地址自动生成博途变量表与 `FC_Map`）、工位标准回原/互锁/自动工艺三件套骨架、受保护代码区无损增量二次生成（Round-Trip Diff 合并）。
- **`v0.3.0`（计划中）**：**威纶通 EasyBuilder Pro**（地址标签库 CSV + 事件登录精细离散报警表）与 **C# 上位机（HslCommunication 整块 DB 批量轮询 + 精细报警事件字典）** 黄金双联产。
- **`v1.0.0`（远期）**：解耦多 PLC 平台导出适配器（向 CODESYS / 汇川 InoProShop / 倍福 TwinCAT 3 扩展 `PLCopen TC6 XML`）、团队模板资产包（`.tiapkg`）。

---

## 七、技术支持与开源许可

- **开源协议**：本项目基于 [MIT License](LICENSE) 开源，欢迎工业自动化同行 Star、Fork、提交 Issue 与共享自定义功能块模板！
- **技术支持 / 工业框架定制 / 交流反馈**：**`技术支持-联系QQ:1569491335-齐`**
