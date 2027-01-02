# TIA Studio 架构与协作开发指南 (`ARCHITECTURE.md`)

> **版本**：`v0.5.0` | **目标平台**：Windows x64 / `.NET Framework 4.8` / 西门子 TIA Portal V16~V21（主力 V21）+ 独立工控触屏 `HmiRuntime.exe` / 威纶通 / HTML5 / FUXA  
> **技术支持**：**技术支持-联系qiuqi19491001@gmail-齐**

本文档面向后续参与维护的**工程师与各类 AI 编程助手**，用于 1 分钟内理清本项目的五工程分层边界、核心功能、数据流向、扩展方法与防踩坑红线。

---

## 一、已完成的核心功能清单 (`v0.5.0`)

| 领域 | 已完善功能 |
| :--- | :--- |
| **1. 分离式 PLC / HMI 生成工作流** | `生成博途项目 (.ap)` 与 `生成人机面板程序` 彻底解耦独立：先迭代 PLC 架构并在博途编写核心工艺逻辑，定型后再一键生成配套成品人机面板，互不覆盖。 |
| **2. 零配置独立工控触屏 (`TiaPlcGen.HmiRuntime.exe`)** | 新增第 5 工程 `TiaPlcGen.HmiRuntime`，随人机面板包自动拷贝部署（`01_可直接运行_工控触屏程序/` + `hmi_project.json` + `启动人机面板.bat`）；支持 4 套视觉皮肤、8 大工业触屏画面、200ms S7-1200 连续字节块轮询、按住点动 `JOG+/-`、1..10 点位在线示教、256 位报警历史自动记录与 CSV 导出、`F11` 全屏 Kiosk 及免编译修改 IP 重连。 |
| **3. 静态 SCL 符号校验 & 零编译错误保障** | 新增 `SclStaticSymbolVerifier` 静态解析全部 `TYPE` / `DATA_BLOCK` 成员树并逐行核对所有代码块内的 `"DB".Member` 引用，已在 45 项自测中对 7 大 UDT + 8 协议全部验证 **0 错误**；同时彻底修复 `typeSysCtrl.pulse1Hz`、1Hz 软件振荡器、`DB_CentralCtrl.Mode` 脉冲防死锁清零、`DB_Param_Retain.Recipe` 同步、`FB_StXX_Homing` 真实气缸 `atHome` + 伺服 `isHomed` 到位判定及伺服 16 点位在线示教闭环。 |
| **4. 博途 Openness 全自动建项（含物理变量表与 PUT/GET）** | 自动创建多台 S7-1200 PLC、配置 IP、自动开启 **`PermitAccessWithPutGet = True`**、在导入代码前优先导入 `PLC_Tags_Physical.xml`、按拓扑顺序建立 2 层数据类型与 5 层程序块文件夹、固定 DB 号并自动编译保存。 |
| **5. 严格 IO 隔离 + 无损 Excel 双向点表** | 每个工位独立拥有 `DB_IO_StXX` 与独立非优化 `DB_HMI_StXX [DB101+]`；全功能块层 100% 零 `%I/%Q` 硬编码。`ExcelProjectIoService` 新增第 3 页 `工程配置元数据_勿删`，无损往返保留 CPU 订货号、通讯套件、设备参数与 HMI 风格（同时完全兼容手填单页 Excel / CSV）。 |
| **6. 50 套外置分层模板 & LAD 语义防丢** | 9 大工业分层 50 套标准模板全部外置热加载；`TiaFolderLayout.ResolveTemplateUseLad` 自动保护复杂报文/PID/变频/伺服/LGF 块保持完整 SCL 算法核（外层工位调用层仍为原生 LAD 方框），开关气缸/电机原生 LAD 完整生成手动控制与状态回写，全量通过西门子 V21 & V17 官方 XSD Schema 零误差校验。 |
| **7. 容量预警 & Round-Trip 无损合并** | `QuickIoAllocator` 在超 256 DI/DO、32 AI/AO 或高执行器数量时主动预警避免静默截断；`RoundTripCodeMerger` 自动保留全部 `// <USER-CODE-START>` 工程师手写代码区。 |

---

## 二、五工程分层架构与代码目录地图

```text
TiaPlcFrameworkGen/
├── ARCHITECTURE.md                         # 本架构与 AI 协作指南
├── Templates/                              # 外置热加载模板库（BuiltIn 50套 / 9大工业分层 + Custom + categories.json）
├── docs/images/                            # 开源 README 高清界面实拍展示图（含独立工控触屏实拍）
└── src/
    ├── SharedAssemblyInfo.cs               # 统一版本号 (0.5.0.0) 与技术支持标记
    │
    ├── TiaPlcGen.Core/                     # 【第 1 层：纯业务模型、校验与代码生成，零 UI/博途依赖】
    │   ├── Models/
    │   │   ├── AppBranding.cs              # 软件名、版本 (v0.5.0)、技术支持水印常量
    │   │   ├── HmiFrameworkConfig.cs       # 4 套 HMI 风格、分辨率、本地 .emtp 挂载与自定义中间变量模型
    │   │   ├── HmiRuntimeProjectModel.cs   # 独立触屏程序 hmi_project.json 运行清单模型与生成器
    │   │   ├── ProjectConfig.cs            # Solution / PLC / Station / Actuator / IoPoint (含可选 PhysicalAddress)
    │   │   ├── CommSuiteConfig.cs          # 8 大工业通讯协议独立配置模型
    │   │   └── TemplateManifest.cs         # 模板清单、IO槽位、引脚映射模型
    │   ├── Services/
    │   │   ├── SolutionFactory.cs          # 空白模板 / 单设备起步 / 双PLC演示 统一工厂
    │   │   ├── SimpleXlsxCodec.cs          # 零依赖原生 OpenXML .xlsx（支持按 Sheet 名读取）与 CSV 编解码器
    │   │   ├── ExcelProjectIoService.cs    # 整机多 PLC 架构无损 Excel 双向导入导出引擎（含元数据 Sheet3）
    │   │   ├── AlarmCatalogService.cs      # 256 位精细离散报警目录（多端唯一事实源）
    │   │   ├── HmiIntermediateMapService.cs# DB_HMI_Bridge [DB300] 中间变量与 CY/NZ/M/IO 固定槽位分配服务
    │   │   ├── QuickIoAllocator.cs         # 信号规范化、克隆、容量越界预警与全线校验
    │   │   ├── SclStaticSymbolVerifier.cs  # 内置 SCL 静态 TYPE/DATA_BLOCK 成员引用校验器（0 错配防线）
    │   │   ├── S7DbOffsetCalculator.cs     # 非优化 DB_HMI_StXX 绝对字节偏移计算
    │   │   └── TemplateRepository.cs       # 模板扫描、自定义分层管理、外部块解析
    │   └── Generators/
    │       ├── TiaFolderLayout.cs          # 博途 00~04 文件夹规范、DB 号映射、LAD 语义防丢与目录树预览
    │       ├── RoundTripCodeMerger.cs      # 受保护用户代码区无损合并引擎与 ExportDiffSummary
    │       ├── TiaTagTableXmlGenerator.cs  # 博途物理变量表 SW.Tags.PlcTagTable XML 生成器
    │       ├── WeintekHmiExporter.cs       # 威纶通地址标签 CSV + 文字标签库 + 26 列原生报警 + 宏 + 本地母版拷贝
    │       ├── Hmi/
    │       │   ├── HmiFrameworkBundleService.cs  # 独立「生成人机面板程序」统一编排（自动打包 HmiRuntime.exe!）
    │       │   ├── FuxaHmiProjectGenerator.cs    # MIT 开源 FUXA Web SCADA 工程 JSON 生成器
    │       │   ├── Html5HmiPanelGenerator.cs     # 零依赖单文件交互式 HTML5 触摸屏生成器
    │       │   └── WpfHmiRuntimeCodeGenerator.cs # 独立 C# WPF 扩展源码参考生成器
    │       ├── Scl/
    │       │   ├── SclSystemGenerator.cs       # typeSysCtrl(含pulse1Hz)、1Hz振荡器、FB_SysModeManager、OB1_Main
    │       │   ├── SclStationGenerator.cs      # DB_IO、DB_HMI、FB_Devices、FB_Sequence、FC_Interlock、真实到位 FB_Homing、FC_MapIn/Out
    │       │   ├── SclCentralCtrlGenerator.cs  # 固定偏移 DB_CentralCtrl [DB100]、256 位报警与脉冲总控单周期清零
    │       │   ├── SclRetainParamGenerator.cs  # DB_Param_Retain [DB150, RETAIN] + FC_Param_Apply（含伺服参数同步）
    │       │   ├── SclHmiBridgeGenerator.cs    # DB_HMI_Bridge [DB300] + FC_HMI_BridgeSync（含 1..16 点位在线示教回读）
    │       │   └── SclCommunicationGenerator.cs# DB_CommData [DB200]、8 大协议 FB 与 FB_Comm_Manager
    │       ├── SclFrameworkGenerator.cs    # 极简 Facade 外观（仅编排 Scl/*）
    │       ├── SimaticMlBlockLadSynthesizer.cs # 单块 1:1 LAD 梯形图 XML 合成（含手动控制、状态回写与 IEC TON）
    │       ├── SimaticMlLadGenerator.cs    # 原生梯形图 LAD XML 生成器
    │       ├── SimaticMlDowngrader.cs      # V21 -> V16~V20 XML 降版本转换器
    │       └── ExportPackageService.cs     # 多 PLC 分层导出、物理变量表清单挂载与 tia_manifest.json
    │
    ├── TiaPlcGen.Openness/                 # 【第 2 层：跨版本博途 Openness 适配层】
    │   ├── TiaEnvironmentDetector.cs       # V16~V21 环境探测、用户组校验、白名单生成
    │   └── TiaOpennessDynamicService.cs    # 多 PLC 建项/同步、自动开启 PUT/GET、自动导入物理变量表与显式编译
    │
    ├── TiaPlcGen.CommBridge/               # 【第 3 层：上位机通讯与企业级高速 SDK 层】
    │   ├── S1200OnlineMonitorService.cs    # HslCommunication S7-1200 批量字节块读写与 Modbus TCP 测试
    │   └── CSharpSdkCodeGenerator.cs       # 整块 DB 批量轮询 PollAllOnce + 256 位报警边沿 + DB150 配方 SDK 生成
    │
    ├── TiaPlcGen.HmiRuntime/               # 【第 4 层：零配置独立可运行工控触屏程序 (.exe)】
    │   ├── Services/
    │   │   └── HmiS7RuntimeEngine.cs       # 200ms 连续字节块 S7 轮询引擎 + 离线仿真器 + 256 位报警历史 CSV 落盘
    │   ├── RuntimeMainWindow.xaml/.cs      # 4 风格 8 画面工业触摸屏主窗体（含按住点动、10点位示教、F11全屏）
    │   └── App.xaml/.cs                    # 自动加载 hmi_project.json + --smoke-test / --render-preview 验收入口
    │
    └── TiaPlcGen.Desktop/                  # 【第 5 层：WPF 桌面工程台，壳层 + 6 独立视图】
        ├── State/WorkspaceController.cs    # 唯一状态中心（HasActiveProject / Undo-Redo / 全局搜索）
        ├── Services/UserSettingsService.cs # 持久化路径记忆 + 最近工程 + 400ms 防抖写盘
        ├── Rendering/                      # 静态冻结画刷 UiBrushes + 独立拓扑画布渲染器 ArchTreeRenderer
        ├── Views/
        │   ├── WelcomeView.xaml/.cs        # 干净欢迎页
        │   ├── ModelingView.xaml/.cs       # 多 PLC 架构拓扑 + 隔离/可选物理地址 IO 表 + CommitPendingEdits 保护
        │   ├── HmiStudioView.xaml/.cs      # 250ms S7 实时轮询仿真 + 试运行独立触屏 (.exe) + 独立生成人机面板程序
        │   ├── CodePreviewView.xaml/.cs    # 惰性刷新分层代码预览页
        │   ├── TemplateLibraryView.xaml/.cs# 三栏分层模板库管理页
        │   └── ToolboxView.xaml/.cs        # Openness 异步生成 / 降版本 / 威纶通导出 / C# 高速 SDK / 在线联调
        ├── MainWindow.xaml/.cs             # 极简外壳 Shell（分离式 PLC / HMI 主按钮 + 未保存提醒）
        └── SelfTestRunner.cs               # 45 项端到端自动化严测（含 SCL 静态符号校验 + HmiRuntime 冒烟实跑）
```

---

## 三、关键防踩坑红线（务必遵守）

1. **严禁破坏 `SclStaticSymbolVerifier` 零错配防线**：任何修改 `Scl*Generator.cs` 或 `Templates/BuiltIn/*/udt.scl` 后，务必运行 `--self-test` 确认 `SclStaticSymbolVerifier` 报告 `0 处未定义成员错误`。
2. **严禁全局 DB 嵌套 FB**：博途全局 `DATA_BLOCK` 的 `VAR` 区不允许直接以 `"FB_*"` 作为数据类型；所有 FB 必须生成独立单背景 Instance DB。
3. **严禁功能块层与 HMI 层直连物理 `%I/%Q`**：物理地址映射仅允许出现在 `FC_StXX_MapIn/Out` 与 `PLC_Tags_Physical.xml` 中，HMI 层仅允许读写 `DB_HMI_Bridge [DB300]` / `DB_CentralCtrl [DB100]` / `DB_Param_Retain [DB150]`。
4. **严禁改动 `DB_CentralCtrl [DB100]`（0..41B）与 `DB_HMI_Bridge [DB300]`（0..2639B）固定字节布局**：这是 `HmiRuntime.exe`、威纶通、FUXA 与 C# SDK 五端 200ms 整块读取零偏移漂移的基石。
5. **保持 `TiaPlcGen.Desktop` 自动随带 `HmiRuntime/` 目录**：`TiaPlcGen.Desktop.csproj` 的 `StageHmiRuntimeBinaries` 目标会在每次编译后自动同步 `TiaPlcGen.HmiRuntime.exe` 及其依赖至输出目录的 `HmiRuntime/` 子目录，绿色打包时务必连同 `HmiRuntime/` 一起拷贝。

---

## 四、标准编译与自动化验收命令（Windows PowerShell 5.1）

```powershell
# 1. Release 五工程全量编译（始终加 /nr:false /p:UseSharedCompilation=false /m:1）
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" `
  "c:\software\GitHub\TiaPlcFrameworkGen\TiaPlcFrameworkGen.sln" `
  /t:Rebuild /p:Configuration=Release /p:UseSharedCompilation=false /nr:false /m:1 /v:minimal

# 2. 45 项端到端全量自检（含 SCL 静态符号校验 + 50 套模板 V21/V17 XSD + 无损 Excel + HmiRuntime 冒烟实跑）
Start-Process "c:\software\GitHub\TiaPlcFrameworkGen\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe" `
  -ArgumentList "--self-test","selftest_report.txt" -Wait -PassThru

# 3. 无头渲染桌面端与独立工控触屏高清截图走查
Start-Process "c:\software\GitHub\TiaPlcFrameworkGen\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe" `
  -ArgumentList "--render-ui","ui_preview" -Wait -PassThru
```
