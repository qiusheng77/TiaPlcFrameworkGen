# TIA Studio 架构与协作开发指南 (`ARCHITECTURE.md`)

> **版本**：`v0.1.0` | **目标平台**：Windows x64 / `.NET Framework 4.8` / 西门子 TIA Portal V16~V21（主力 V21）S7-1200/1500  
> **技术支持**：**技术支持-联系QQ:1569491335-齐**

本文档面向后续参与维护的**工程师与各类 AI 编程助手**，用于 1 分钟内理清本项目的分层边界、核心功能、数据流向、扩展方法与防踩坑规范。

---

## 一、已完成的核心功能清单

| 领域 | 已完善功能 |
| :--- | :--- |
| **1. 起步体验与界面交互** | 启动默认进入干净无冗余的 **欢迎起步页（WelcomeView）**，点击「+ 创建空白工程模板」或「打开配置」后才展开主工作区；支持最近打开工程列表、单设备起步模板及双 PLC 演示方案。 |
| **2. 多 PLC 产线架构管理** | 单工程支持新增、切换、编辑、删除多台 S7-1200 控制器；一键在同一个 `.apXX` 项目中批量建站、独立导入、自动配置 PROFINET IP，单台异常不中断其余站点。 |
| **3. 博途全自动分层文件夹** | 自动在博途项目树建立 **PLC 数据类型 2 层**（`00_系统数据类型`、`01_设备控制类型`）与 **程序块 5 层**（`00_系统组织与模式`、`01_标准功能块库`、`02_IO映射_用户填写`、`03_工位模块/{Prefix}_{名}`、`04_通信驱动`）。 |
| **4. 工位模块 IO 严格隔离** | 每个工位独立拥有 `DB_IO_StXX`（`DigIn/DigOut/AnaIn/AnaOut`）与独立非优化 `DB_HMI_StXX [DB101+]`；全框架零 `%I/%Q` 物理地址直连，仅通过用户区 `FC_StXX_MapIn/Out`（二次生成不覆盖）映射。 |
| **5. 集中式总控 + 断电保持配方** | 保留各模块独立 DB 的同时，生成固定非优化总控块 **`DB_CentralCtrl [DB100]`** 与 `FC_Central_PreSync / PostSync`，并新增 **`DB_Param_Retain [DB150, RETAIN]`** 与 `FC_Param_Apply` 保存气缸超时、变频频率、模拟量高限、PID 参数及伺服 16 点位教导配方，断电不丢失。 |
| **6. 6 步极简模块调度** | `OB1_Main`（SCL 与 LAD 双版本）统一收口为 6 步清晰流水线：`输入映射 → 集中控与模式 → 工位模块 → 通讯统一调度 → 集中报警汇总 → 输出映射`；全部采用西门子标准单背景 Instance DB。 |
| **7. 8 大工业通讯协议套件** | 支持按 PLC 勾选并统一收口于 `FB_Comm_Manager` / `DB_CommData [DB200]`：RS485 Modbus RTU 主站（`MODE:=4`）、RTU 从站、Modbus TCP 客户端、TCP 服务器、S7 PUT/GET 跨 PLC、开放式 TCP Socket（`TSEND_C/TRCV_C`）、串口自由口 PtP（`Send/Receive_P2P`）、PROFINET IO 报文心跳看门狗。 |
| **8. 单块级 SCL / LAD 梯形图双语言自由切换 + 降版本** | 支持全套 SCL、SCL+LAD 混合、全套 LAD，并支持在任意方案下**对单个设备块或单个工位块独立切换 `SCL` / `LAD 梯形图`**；内置通用 LAD 梯形图合成引擎（`SimaticMlBlockLadSynthesizer`）与 V21 → V16 降版本清洗引擎，全部 38 套模板的 LAD XML 均通过西门子 V21/V17 官方 XSD 零误差校验。 |
| **9. 9 大分层标准模板库（50 套内置 + 主流运动控制报文全集）** | 拆解西门子官方 **LGF / LBC / LBP**、**PROFIdrive 标准报文（1/2/20/352/110/111/3/5/102/105/81/83）**、**CiA 402 伺服**、**电缸** 及 **工业机器人 32/64B GI/GO 握手**，全部外置于 `Templates/`；建模区采用「模块分类 + 功能块模板」级联筛选，支持一键克隆工位/复制设备、`Ctrl+Z/Y` 多步撤销重做、全局搜索与未保存防丢提醒。 |
| **10. 持久化路径记忆** | `user_settings.json` 自动防抖记住配置文件路径、博途 `.ap` 输出目录、源码导出目录与降版本目录，保存/生成不再重复选路径。 |
| **11. HslCommunication 在线联调与 SDK** | 基于本地 `通讯库/DLL/HslCommunication.dll` 实现 S7-1200 在线状态读取、手动点动、Modbus TCP 快测及一键生成 C# 上位机通讯类。 |

---

## 二、分层架构与代码目录地图（单一职责，杜绝巨型文件）

```text
TiaPlcFrameworkGen/
├── ARCHITECTURE.md                         # 本架构与 AI 协作指南
├── Templates/                              # 外置热加载模板库（BuiltIn 50套 / 9大工业分层 + Custom + categories.json）
├── docs/images/                            # 开源 README 高清界面实拍展示图
└── src/
    ├── SharedAssemblyInfo.cs               # 统一版本号与技术支持标记
    │
    ├── TiaPlcGen.Core/                     # 【第 1 层：纯业务模型与代码生成，零 UI/博途依赖】
    │   ├── Models/
    │   │   ├── AppBranding.cs              # 软件名、版本、技术支持水印常量
    │   │   ├── ProjectConfig.cs            # Solution / PLC / Station / Actuator / IoPoint 数据模型
    │   │   ├── CommSuiteConfig.cs          # 8 大工业通讯协议独立配置模型
    │   │   └── TemplateManifest.cs         # 模板清单、IO槽位、引脚映射模型
    │   ├── Services/
    │   │   ├── SolutionFactory.cs          # 空白模板 / 单设备起步 / 双PLC演示 统一工厂
    │   │   ├── QuickIoAllocator.cs         # 预编译 Regex 信号规范化、批量解析与全线校验
    │   │   ├── S7DbOffsetCalculator.cs     # 非优化 DB_HMI_StXX 绝对字节偏移计算
    │   │   └── TemplateRepository.cs       # 模板扫描、自定义分层增删改移、外部块解析
    │   └── Generators/
    │       ├── TiaFolderLayout.cs          # 博途 00~04 文件夹规范、DB 号映射与目录树预览（单一事实源）
    │       ├── Scl/
    │       │   ├── SclSystemGenerator.cs       # 系统 UDT、标准库、DB_Sys、FB_SysModeManager、OB1_Main
    │       │   ├── SclStationGenerator.cs      # DB_IO、DB_HMI、FB_Devices、FB_Sequence、DB_Inst、FC_MapIn/Out
    │       │   ├── SclCentralCtrlGenerator.cs  # DB_CentralCtrl [DB100] 与 FC_Central_PreSync / PostSync
    │       │   ├── SclRetainParamGenerator.cs  # DB_Param_Retain [DB150, RETAIN] 断电保持与 16 点位配方 + FC_Param_Apply
    │       │   └── SclCommunicationGenerator.cs# DB_CommData [DB200]、8 大协议 FB 与 FB_Comm_Manager
    │       ├── SclFrameworkGenerator.cs    # 极简 Facade 外观（仅编排 Scl/*）
    │       ├── SimaticMlBlockLadSynthesizer.cs # 通用单块 LAD 梯形图 XML 合成 + 可视化梯形图逻辑预览
    │       ├── SimaticMlLadGenerator.cs    # 原生梯形图 LAD XML 生成器（支持工位/单块自由混编）
    │       ├── SimaticMlDowngrader.cs      # V21 -> V16~V20 XML 降版本转换器
    │       └── ExportPackageService.cs     # 多 PLC 分层导出与 tia_manifest.json 拓扑排序
    │
    ├── TiaPlcGen.Openness/                 # 【第 2 层：跨版本博途 Openness 适配层】
    │   ├── TiaEnvironmentDetector.cs       # V16~V21 环境探测、用户组校验、白名单生成
    │   └── TiaOpennessDynamicService.cs    # 动态反射加载、多 PLC 建项/同步、显式接口编译与无头测试
    │
    ├── TiaPlcGen.CommBridge/               # 【第 3 层：上位机通讯与联调层】
    │   ├── S1200OnlineMonitorService.cs    # HslCommunication S7-1200 在线读写与 Modbus TCP 测试
    │   └── CSharpSdkCodeGenerator.cs       # C# 上位机强类型 SDK 源码生成
    │
    └── TiaPlcGen.Desktop/                  # 【第 4 层：WPF 桌面表现层，壳层 + 5 独立视图】
        ├── State/
        │   └── WorkspaceController.cs      # 唯一状态中心（HasActiveProject / Solution / 选中节点 / 事件总线）
        ├── Services/
        │   └── UserSettingsService.cs      # 持久化路径记忆 + 最近工程 + 400ms 防抖写盘
        ├── Rendering/
        │   ├── UiBrushes.cs                # 全部静态冻结（Frozen）画刷缓存，零 GC 分配
        │   └── ArchTreeRenderer.cs         # 独立拓扑画布渲染器
        ├── Views/
        │   ├── WelcomeView.xaml/.cs        # 干净初始欢迎页（点「创建模板」进入主工作区）
        │   ├── ModelingView.xaml/.cs       # 架构拓扑 + 隔离 IO（ObservableCollection 增量 + 防抖重绘）
        │   ├── CodePreviewView.xaml/.cs    # 按需惰性刷新的分层代码预览页
        │   ├── TemplateLibraryView.xaml/.cs# 三栏分层模板库管理页
        │   └── ToolboxView.xaml/.cs        # Openness 异步生成 / 降版本 / Hsl 联调页
        ├── MainWindow.xaml/.cs             # 极简外壳 Shell（仅负责导航、全局文件保存与状态栏）
        ├── Themes/ModernStyles.xaml        # 全部 Brush 冻结 + DataGrid 行虚拟化回收
        └── SelfTestRunner.cs               # 端到端自动化自检 + 性能基准 + 真机 V21 无头编译入口
```

---

## 三、给后续开发者 / AI 的快速扩展食谱

1. **新增一种电机 / 气缸 / 传感器控制模板**：
   - 无需改任何 C# 代码！直接在 `Templates/BuiltIn/<模板Id>/`（或 `Templates/Custom/`）放入 `manifest.json` + `udt.scl` + `fb.scl`（可选 `fb_lad.xml`），重启或点刷新即生效。
2. **新增一种工业通讯协议**：
   - ① 在 `src/TiaPlcGen.Core/Models/CommSuiteConfig.cs` 添加启用开关与参数；
   - ② 在 `src/TiaPlcGen.Core/Generators/Scl/SclCommunicationGenerator.cs` 添加 `AppendXxxFb` 并在 `DB_CommData` / `FB_Comm_Manager` 挂载；
   - ③ 在 `Templates/BuiltIn/CommXxx/` 添加对应标准模板；
   - ④ 在 `Views/ModelingView.xaml/.cs` 的 `PnlPlcCommSuite` 增加勾选卡片。
3. **修改集中报警 / 手自动总控 DB (`DB_CentralCtrl`)**：
   - 仅需编辑 `src/TiaPlcGen.Core/Generators/Scl/SclCentralCtrlGenerator.cs` 一处即可。
4. **新增一个桌面功能页面**：
   - 在 `Views/` 下新建 `XxxView.xaml/.cs`（通过 `Initialize(WorkspaceController ws)` 获取全部状态），在 `MainWindow.xaml` 注册 `RadioButton` 与视图占位即可，无需改动其他视图。

---

## 四、关键防踩坑红线（务必遵守）

1. **严禁全局 DB 嵌套 FB**：博途全局 `DATA_BLOCK` 的 `VAR` 区不允许直接以 `"FB_*"` 作为数据类型；所有 FB 必须生成独立单背景 Instance DB（`DATA_BLOCK "DB_Inst_..." ... "FB_..." BEGIN END_DATA_BLOCK`）。
2. **严禁框架直连物理 `%I/%Q`**：所有设备驱动块仅读写 `"DB_IO_StXX"` 与 `"DB_HMI_StXX"`，自检正则会严格拦截任何物理 IO 泄漏。
3. **Openness `ICompilable.Compile()`**：在 Portal V21 动态反射中必须通过接口 `MethodInfo.Invoke` 调用，不可用 `dynamic` 直接调用。
4. **V20/V21 SimaticML XML 规范**：块级 `<AttributeList>` 必须含 `<Namespace />`（降级至 V16~V19 时必须剥离），`OB1_Main` 的系统输入 `Initial_Call`/`Remanence` 必须带 `Informative="true"`。
5. **WPF 性能规范**：`ModelingView` 中禁止在 `TextChanged` 里同步重建 `Canvas` 或同步写盘；务必使用 `UiBrushes` 静态冻结画刷、`ObservableCollection` 增量更新与 `ScheduleTreeRender` / `ScheduleDebouncedTextSync` 帧合并防抖。

---

## 五、标准编译与自动化验收命令（Windows PowerShell 5.1）

```powershell
# 1. Release 编译（需 VS 2022/2026 MSBuild，始终加 /nr:false /p:UseSharedCompilation=false）
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" `
  "c:\software\GitHub\TiaPlcFrameworkGen\TiaPlcFrameworkGen.sln" `
  /t:Build /p:Configuration=Release /p:UseSharedCompilation=false /nr:false /m:1 /v:minimal

# 2. 端到端全量自检（模板、隔离、集中DB、8大通讯、XSD校验、性能基准）
Start-Process "c:\software\GitHub\TiaPlcFrameworkGen\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe" `
  -ArgumentList "--self-test","selftest_report.txt" -Wait -PassThru

# 3. 无头渲染 5 张核心界面截图走查
Start-Process "c:\software\GitHub\TiaPlcFrameworkGen\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe" `
  -ArgumentList "--render-ui","ui_preview" -Wait -PassThru

# 4. 本机真实 TIA Portal V21 无界面编译器零报错实测（首次需点一次 Openness 确认框）
Start-Process "c:\software\GitHub\TiaPlcFrameworkGen\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe" `
  -ArgumentList "--verify-tia-compile","tia_v21_report.txt" -Wait -PassThru
```
