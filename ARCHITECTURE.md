# TIA Studio 架构与协作开发指南 (`ARCHITECTURE.md`)

> **版本**：`v0.4.0` | **目标平台**：Windows x64 / `.NET Framework 4.8` / 西门子 TIA Portal V16~V21（主力 V21）+ 威纶通 / FUXA / HTML5 / WPF  
> **技术支持**：**技术支持-联系qiuqi19491001@gmail-齐**

本文档面向后续参与维护的**工程师与各类 AI 编程助手**，用于 1 分钟内理清本项目的分层边界、核心功能、数据流向、扩展方法与防踩坑规范。

---

## 一、已完成的核心功能清单 (`v0.4.0`)

| 领域 | 已完善功能 |
| :--- | :--- |
| **1. 起步体验与整机 Excel 双向点表** | 启动默认进入干净的 **欢迎起步页（WelcomeView）**；内置零外部依赖 OpenXML `.xlsx` / UTF-8 BOM `.csv` 编解码器（`SimpleXlsxCodec` + `ExcelProjectIoService`），支持一键导出含 50 套模板速查 Sheet2 的《整机架构与 IO 点表.xlsx》，也支持改表后一键导入重建多 PLC 拓扑树。 |
| **2. 多 PLC 管理与博途全自动分层** | 单工程管理多台 S7-1200/1500 控制器；自动在博途项目树建立 **PLC 数据类型 2 层**与 **程序块 5 层**（`00_系统组织与模式`、`01_标准功能块库`、`02_IO映射_用户填写`、`03_工位模块/{Prefix}_{名}`、`04_通信驱动`）。 |
| **3. 严格 IO 隔离 + 可选物理地址自动映射** | 每个工位独立拥有 `DB_IO_StXX` 与独立非优化 `DB_HMI_StXX [DB101+]`；全功能块层 100% 零 `%I/%Q` 硬编码。用户在 IO 点表或 Excel 中可选填 `物理地址`（如 `%I0.0 / %Q0.1 / %IW64`）：留空时保留注释占位，填写后自动生成 `02_XML/PlcTags/PLC_Tags_Physical.xml`（`SW.Tags.PlcTagTable`）与编译即用的 `FC_StXX_MapIn/Out`。 |
| **4. 工位开机工艺三件套与 6 步极简 OB1** | 每工位自动生成防撞安全互锁 `FC_StXX_Interlock`、一键回原 `FB_StXX_Homing`（先气缸缩回再伺服回原，内置 20s 超时）及增强步序 `FB_StXX_Sequence`（支持 `i_pause` 暂停、`i_homed` 联锁与 30s 单步防卡滞看门狗），统一挂载至 6 步极简 `OB1_Main`（SCL & LAD 双版本）。 |
| **5. Round-Trip 受保护用户代码区无损合并** | 在 `FC_MapIn/Out`、`FC_Interlock`、`FB_Homing`、`FB_Sequence` 植入 `// <USER-CODE-START: id>` ... `// <USER-CODE-END: id>` 区块；二次增删设备重导出至同一目录时由 `RoundTripCodeMerger` 自动刷新框架接口并 **100% 保留手写工艺代码**，返回 `ExportDiffSummary` 增量报告。 |
| **6. 固定偏移 256 位精细报警 `DB100` + 保持配方 `DB150`** | `DB_CentralCtrl [DB100]` 固定前 42 字节永不漂移（`Mode 0..5` + `Alarm 6..41`，`alarmWords[0..15]` 位于 `DB100.DBW10..40`）；由 `AlarmCatalogService` 作为唯一事实源展开急停、回原超时、步序卡滞及全部 UDT 细分故障码，与 `DB_Param_Retain [DB150, RETAIN]` 配套生效。 |
| **7. 威纶通 HMI + FUXA + HTML5 + C# WPF 四端联产 & DB300 中间变量隔离** | 新增固定非优化 `DB_HMI_Bridge [DB300]`（2640B 固定布局：`Sys`/`IoMonitor`/`CylSlots[1..50]`/`NozzleSlots[1..20]`/`AxisSlots[1..32]`/`Custom`）与 `FC_HMI_BridgeSync`；`HmiIntermediateMapService` 作为五端唯一事实源确保 HMI 零物理 `%I/%Q` 直连；独立 `HmiStudioView` 提供 4 套工业风格实时交互预览（支持直连 S7-1200）、中间变量表管理与一键生成全套 HMI 交付包（威纶通 26 列事件表/文字标签库/宏/本地 `.emtp` 母版拷贝 + 开源 FUXA JSON + 单文件 HTML5 + C# WPF 源码）。 |
| **8. 8 大工业通讯协议与 50 套外置分层模板** | 8 大通讯协议统一收口至 `FB_Comm_Manager` / `DB_CommData [DB200]`；9 大工业分层 50 套标准模板（含 12 套主流运动控制报文与机器人块）全部外置热加载；支持单块/工位级 SCL/LAD 自由混编与 V21 → V16 降版本，全量通过西门子 V21 & V17 官方 XSD Schema 零误差校验。 |

---

## 二、分层架构与代码目录地图（单一职责，杜绝巨型文件）

```text
TiaPlcFrameworkGen/
├── ARCHITECTURE.md                         # 本架构与 AI 协作指南
├── Templates/                              # 外置热加载模板库（BuiltIn 50套 / 9大工业分层 + Custom + categories.json）
├── docs/images/                            # 开源 README 高清界面实拍展示图
└── src/
    ├── SharedAssemblyInfo.cs               # 统一版本号 (0.3.0.0) 与技术支持标记
    │
    ├── TiaPlcGen.Core/                     # 【第 1 层：纯业务模型与代码生成，零 UI/博途依赖】
    │   ├── Models/
    │   │   ├── AppBranding.cs              # 软件名、版本 (v0.4.0)、技术支持水印常量
    │   │   ├── HmiFrameworkConfig.cs       # 4 套 HMI 风格、分辨率、本地 .emtp 挂载与自定义中间变量模型
    │   │   ├── ProjectConfig.cs            # Solution / PLC / Station / Actuator / IoPoint (含可选 PhysicalAddress)
    │   │   ├── CommSuiteConfig.cs          # 8 大工业通讯协议独立配置模型
    │   │   └── TemplateManifest.cs         # 模板清单、IO槽位、引脚映射模型
    │   ├── Services/
    │   │   ├── SolutionFactory.cs          # 空白模板 / 单设备起步 / 双PLC演示 统一工厂
    │   │   ├── SimpleXlsxCodec.cs          # 零依赖原生 OpenXML .xlsx 读写与 RFC-4180 CSV 编解码器
    │   │   ├── ExcelProjectIoService.cs    # 整机多 PLC 架构与 IO 点表 Excel 双向导入导出引擎
    │   │   ├── AlarmCatalogService.cs      # 256 位精细离散报警目录（PLC / 威纶通 / C# 三端唯一事实源）
    │   │   ├── HmiIntermediateMapService.cs# DB_HMI_Bridge [DB300] 中间变量与 CY/NZ/M/IO 固定槽位分配服务
    │   │   ├── QuickIoAllocator.cs         # 信号规范化、工位/设备零冲突克隆、批量解析与全线校验
    │   │   ├── S7DbOffsetCalculator.cs     # 非优化 DB_HMI_StXX 绝对字节偏移计算
    │   │   └── TemplateRepository.cs       # 模板扫描、自定义分层增删改移、外部块解析
    │   └── Generators/
    │       ├── TiaFolderLayout.cs          # 博途 00~04 文件夹规范、DB 号映射与目录树预览（单一事实源）
    │       ├── RoundTripCodeMerger.cs      # 受保护用户代码区无损合并引擎与 ExportDiffSummary
    │       ├── TiaTagTableXmlGenerator.cs  # 博途物理变量表 SW.Tags.PlcTagTable XML 生成器
    │       ├── WeintekHmiExporter.cs       # 威纶通地址标签 CSV + 文字标签库 + 26 列原生报警 + 宏 + 本地母版拷贝
    │       ├── Hmi/
    │       │   ├── FuxaHmiProjectGenerator.cs  # MIT 开源 FUXA Web SCADA 工程 JSON 生成器
    │       │   ├── Html5HmiPanelGenerator.cs   # 零依赖单文件交互式 HTML5 触摸屏效果图生成器
    │       │   ├── WpfHmiRuntimeCodeGenerator.cs # 独立可运行 C# WPF 工控机触屏源码生成器
    │       │   └── HmiFrameworkBundleService.cs  # 独立「生成人机面板框架」统一编排服务
    │       ├── Scl/
    │       │   ├── SclSystemGenerator.cs       # 系统 UDT、标准库、DB_Sys、FB_SysModeManager、OB1_Main
    │       │   ├── SclStationGenerator.cs      # DB_IO、DB_HMI、FB_Devices、FB_Sequence、FC_Interlock、FB_Homing、FC_MapIn/Out
    │       │   ├── SclCentralCtrlGenerator.cs  # 固定偏移 0..41 DB_CentralCtrl [DB100] 与 256 位报警同步
    │       │   ├── SclRetainParamGenerator.cs  # DB_Param_Retain [DB150, RETAIN] 断电保持与 16 点位配方 + FC_Param_Apply
    │       │   ├── SclHmiBridgeGenerator.cs    # DB_HMI_Bridge [DB300] 与 FC_HMI_BridgeSync 中间变量桥接块
    │       │   └── SclCommunicationGenerator.cs# DB_CommData [DB200]、8 大协议 FB 与 FB_Comm_Manager
    │       ├── SclFrameworkGenerator.cs    # 极简 Facade 外观（仅编排 Scl/*）
    │       ├── SimaticMlBlockLadSynthesizer.cs # 通用单块 1:1 LAD 梯形图 XML 合成（含真实 IEC TON 定时器）
    │       ├── SimaticMlLadGenerator.cs    # 原生梯形图 LAD XML 生成器（支持工位/单块自由混编）
    │       ├── SimaticMlDowngrader.cs      # V21 -> V16~V20 XML 降版本转换器
    │       └── ExportPackageService.cs     # 多 PLC 分层导出、Round-Trip 合并、Excel/威纶通联产与 tia_manifest.json
    │
    ├── TiaPlcGen.Openness/                 # 【第 2 层：跨版本博途 Openness 适配层】
    │   ├── TiaEnvironmentDetector.cs       # V16~V21 环境探测、用户组校验、白名单生成
    │   └── TiaOpennessDynamicService.cs    # 动态反射加载、多 PLC 建项/同步、显式接口编译与无头测试
    │
    ├── TiaPlcGen.CommBridge/               # 【第 3 层：上位机通讯与企业级高速 SDK 层】
    │   ├── S1200OnlineMonitorService.cs    # HslCommunication S7-1200 在线读写与 Modbus TCP 测试
    │   └── CSharpSdkCodeGenerator.cs       # 整块 DB 批量轮询 PollAllOnce + 256 位报警边沿事件 + DB150 配方 SDK 生成
    │
    └── TiaPlcGen.Desktop/                  # 【第 4 层：WPF 桌面表现层，壳层 + 5 独立视图】
        ├── State/
        │   └── WorkspaceController.cs      # 唯一状态中心（HasActiveProject / Undo-Redo / 全局搜索 / 事件总线）
        ├── Services/
        │   └── UserSettingsService.cs      # 持久化路径记忆 + 最近工程 + 400ms 防抖写盘
        ├── Rendering/
        │   ├── UiBrushes.cs                # 全部静态冻结（Frozen）画刷缓存，零 GC 分配
        │   └── ArchTreeRenderer.cs         # 独立拓扑画布渲染器
        ├── Views/
        │   ├── WelcomeView.xaml/.cs        # 干净欢迎页（新建空白 / 打开配置 / Excel 导入 / 双PLC演示）
        │   ├── ModelingView.xaml/.cs       # 架构拓扑 + Excel 导入导出 + 隔离/可选物理地址 IO 表 + 右侧单块 LAD 预览
        │   ├── HmiStudioView.xaml/.cs      # 4 风格实时交互式 HMI 触屏预览 + 中间变量管理台 + 本地 .emtp 挂载与一键生成
        │   ├── CodePreviewView.xaml/.cs    # 按需惰性刷新的分层代码预览页
        │   ├── TemplateLibraryView.xaml/.cs# 三栏分层模板库管理页
        │   └── ToolboxView.xaml/.cs        # Openness 异步生成 / 降版本 / 威纶通包导出 / C# 高速 SDK / 在线联调
        ├── MainWindow.xaml/.cs             # 极简外壳 Shell（导航、快捷键、未保存提醒、Round-Trip 导出汇总）
        ├── Themes/ModernStyles.xaml        # 全部 Brush 冻结 + DataGrid 行虚拟化回收
        └── SelfTestRunner.cs               # 36 项端到端自动化自检 + 性能基准 + 真机 V21 无头编译入口
```

---

## 三、给后续开发者 / AI 的快速扩展食谱

1. **新增一种电机 / 气缸 / 运动报文控制模板**：
   - 无需改任何 C# 代码！直接在 `Templates/BuiltIn/<模板Id>/`（或 `Templates/Custom/`）放入 `manifest.json` + `udt.scl` + `fb.scl`（可选 `fb_lad.xml`），重启或点刷新即生效。
2. **调整 256 位精细报警规则（PLC + 威纶通 + C# 三端同步生效）**：
   - 仅需编辑单一事实源 `src/TiaPlcGen.Core/Services/AlarmCatalogService.cs`，PLC `FC_Central_PostSync`、威纶通 `Weintek_EventLog_Alarms.xlsx` 与 C# SDK `AlarmCatalog` 自动保持 100% 地址对齐！
3. **扩展新的 HMI 品牌或 PLC 导出适配器**：
   - 参照 `WeintekHmiExporter.cs` 读取 `S7DbOffsetCalculator` 与 `AlarmCatalogService` 即可零耦合新增昆仑通态 / 汇川 / WinCC 导出器。
4. **新增受保护用户代码区**：
   - 在生成的 `.scl` 中包裹 `// <USER-CODE-START: UniqueRegionId>` ... `// <USER-CODE-END: UniqueRegionId>`，`RoundTripCodeMerger` 自动无损保留。

---

## 四、关键防踩坑红线（务必遵守）

1. **严禁全局 DB 嵌套 FB**：博途全局 `DATA_BLOCK` 的 `VAR` 区不允许直接以 `"FB_*"` 作为数据类型；所有 FB 必须生成独立单背景 Instance DB。
2. **严禁功能块层直连物理 `%I/%Q`**：物理地址映射仅允许出现在 `FC_StXX_MapIn/Out` 与 `PLC_Tags_Physical.xml` 中，所有 `FB_StXX_Devices` / `FB_StXX_Sequence` / `FB_StXX_Homing` 必须严格通过 `DB_IO_StXX` 隔离解耦。
3. **严禁改动 `DB_CentralCtrl [DB100]` 字节 0..41 固定头偏移**：`Mode` 恒占 `0..5`、`Alarm` 恒占 `6..41`（`alarmWords[0..15]` 恒占 `10..41`），西门子大端序下 `BitIndex = 0` 对应 `DB100.DBX11.0`，这是威纶通与 C# 高速整块读零误差对齐的基石！
4. **Openness `ICompilable.Compile()`**：在 Portal V21 动态反射中必须通过接口 `MethodInfo.Invoke` 调用，不可用 `dynamic` 直接调用。
5. **WPF 性能规范**：`ModelingView` 中禁止在 `TextChanged` 里同步重建 `Canvas` 或同步写盘；务必使用 `UiBrushes` 静态冻结画刷、`ObservableCollection` 增量更新与帧合并防抖。

---

## 五、标准编译与自动化验收命令（Windows PowerShell 5.1）

```powershell
# 1. Release 编译（需 VS 2022/2026 MSBuild，始终加 /nr:false /p:UseSharedCompilation=false）
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" `
  "c:\software\GitHub\TiaPlcFrameworkGen\TiaPlcFrameworkGen.sln" `
  /t:Build /p:Configuration=Release /p:UseSharedCompilation=false /nr:false /m:1 /v:minimal

# 2. 36 项端到端全量自检（含 50 套模板 V21/V17 XSD、Excel 双向闭环、Round-Trip 合并、256 位报警与隐私审计）
Start-Process "c:\software\GitHub\TiaPlcFrameworkGen\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe" `
  -ArgumentList "--self-test","selftest_report.txt" -Wait -PassThru

# 3. 无头渲染全部核心界面高清截图走查
Start-Process "c:\software\GitHub\TiaPlcFrameworkGen\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe" `
  -ArgumentList "--render-ui","ui_preview" -Wait -PassThru

# 4. 本机真实 TIA Portal V21 无界面编译器零报错实测（首次需点一次 Openness 确认框）
Start-Process "c:\software\GitHub\TiaPlcFrameworkGen\src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe" `
  -ArgumentList "--verify-tia-compile","tia_v21_report.txt" -Wait -PassThru
```
