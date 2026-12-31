# PLC 框架工具 · 西门子博途（TIA Portal）S7-1200 一键程序生成器

一套面向 **西门子 S7-1200（TIA Portal V16 ~ V21）** 的标准化配置驱动框架生成桌面工具（C# WPF `.NET Framework 4.8`），深度整合本地 **[HslCommunication](file:///c:/software/GitHub/通讯库/HslCommunication/HslCommunication.csproj)** 通讯库。

## 一、核心功能特性

1. **1:1 可视化点位与执行器配置**：
   - 采用 ISA-88 分层（`子设备/工站 EM` → `执行器/控制模块 CM` → `DI / DO / AI / AO 点位`）；
   - 选择 **程序类型** 后自动补齐标准点位槽与中文注释；
   - 支持 **⚡ 快捷 IO** 一键自动顺延补齐/重排 `%I / %Q / %IW / %QW` 地址，以及从 Excel 批量粘贴追加点位；
   - 勾选 **🌐 网口** 或 **🔌 485** 自动挂载 S7-1200 `MB_CLIENT` 网口通信与 `Modbus_Comm_Load (MODE:=4 两线制半双工) + Modbus_Master` 多从站轮询队列。
2. **标准 SCL 与原生梯形图（LAD）自由切换**：
   - **全套标准 SCL 模式**：零环境依赖，生成的 `.scl` 源文件拖入任意版本博途“从源生成块”即可编译；
   - **混合模式 / 全套梯形图 LAD 模式**：根据所选博途版本（`V16 ~ V21`）动态匹配官方 SimaticML Schema（`FlgNet/v4` 或 `FlgNet/v5`、`Interface/v4` 或 `v5`），直接输出原生梯形图程序块 `.xml` 与分类变量表 `.xml`。
3. **开放式外部模板扩展接口（`./Templates/`）**：
   - 所有执行器模板均外置于 `Templates/BuiltIn/` 与 `Templates/Custom/` 文件夹，不硬编码在程序内部；
   - 支持在软件内点击 **「从外部博途块 (.scl / .xml) 导入创建新模板」**，自动解析 `VAR_INPUT / VAR_OUTPUT / VAR_IN_OUT` 引脚并可视化绑定 DI/DO/AI/AO 槽位；
   - 也可直接复制任意模板文件夹到 `Templates/Custom/<自定义名称>/` 编辑 `manifest.json` 与 `fb.scl`，点击「重新扫描」即刻热生效。
4. **多版本博途 Openness 直连与跨版本降级工具箱**：
   - 自动识别本机安装的 `Portal V21`（`net48` 模块化程序集）及 `Portal V16 ~ V20`（经典单体程序集）；
   - 支持一键生成免弹窗防火墙白名单 `.reg`、一键将生成的框架注入当前打开的博途项目并自动编译；
   - 内置 **SimaticML 跨版本降级转换器**，支持将高版本（如 V21）导出的梯形图/程序块与变量表 XML 一键清洗转换为低版本（如 V17 / V20）格式。
5. **基于 `HslCommunication` 的免画 HMI 在线联调与上位机 SDK 生成**：
   - 生成器自动按西门子 S7 非优化数据块偶数字节对齐规则，精确计算 `DB_HMI_Actuators (DB10)` 中每台执行器的控制位与状态偏移；
   - 在线输入 S7-1200 IP 即可点动测试气缸伸出/缩回、电机启停并监控到位/故障状态；
   - 支持一键导出配套的 C# 上位机强类型读写客户端源码 `S1200AutoLineClient.Generated.cs`。

## 二、快速启动与编译

- **直接运行已编译桌面端**：
  `src\TiaPlcGen.Desktop\bin\Release\TiaPlcGen.Desktop.exe`
- **使用 Visual Studio 打开二次开发**：
  双击打开根目录下的 `TiaPlcFrameworkGen.sln`（目标框架 `.NET Framework 4.8`，平台 `x64`）。
