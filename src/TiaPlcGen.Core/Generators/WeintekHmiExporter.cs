using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators
{
    public class WeintekExportResult
    {
        public string OutputDirectory { get; set; } = string.Empty;
        public string TagCsvPath { get; set; } = string.Empty;
        public string AlarmXlsxPath { get; set; } = string.Empty;
        public string Alarm26ColXlsxPath { get; set; } = string.Empty;
        public string AlarmCsvPath { get; set; } = string.Empty;
        public string LabelLibraryXlsxPath { get; set; } = string.Empty;
        public string MacroMcrPath { get; set; } = string.Empty;
        public string CopiedEmtpPath { get; set; } = string.Empty;
        public int TagCount { get; set; }
        public int AlarmCount { get; set; }
        public int LabelCount { get; set; }
    }

    /// <summary>
    /// 威纶通（Weintek EasyBuilder Pro）全栈一键联产导出器（v0.4.0 升级版）：
    /// 严格基于中间变量桥接块 DB_HMI_Bridge [DB300] + DB_CentralCtrl [DB100] + DB_Param_Retain [DB150]，绝不直连真实物理 %I/%Q！
    /// 一次性输出：
    ///   1. Weintek_AddressTags_S7Abs.csv       (地址标签库 CSV，含 DB300/DB100/DB150 全部中间变量)
    ///   2. Weintek_LabelLibrary_文字标签库.xlsx (完全对齐 EasyBuilder Pro 官方文字标签库，含 CY01..50 / NZ01..20 / M01..32 / M01P1..10 / DI / DO)
    ///   3. Weintek_EventLog_EBPro26Col.xlsx    (完全对齐 EasyBuilder Pro 官方 26 列事件登录导入格式，支持一键导入)
    ///   4. Weintek_EventLog_Alarms.xlsx / .csv (人类可读报警核对表 + 地址标签双 Sheet)
    ///   5. Weintek_BridgeSync_Macro.mcr        (EasyBuilder Pro 本地缓存 LW/LB 与索引寄存器 LW-9200 同步宏指令)
    ///   6. 若用户挂载了本地 .emtp / .cmtp 母版，自动随包拷贝并附带三步快速套用指南！
    /// </summary>
    public static class WeintekHmiExporter
    {
        public static WeintekExportResult ExportWeintekPackage(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates,
            string weintekOutputDir,
            string weintekDeviceName = null)
        {
            Directory.CreateDirectory(weintekOutputDir);
            if (project.HmiFramework == null) project.HmiFramework = new HmiFrameworkConfig();

            string dev = !string.IsNullOrWhiteSpace(weintekDeviceName)
                ? weintekDeviceName.Trim()
                : (string.IsNullOrWhiteSpace(project.HmiFramework.WeintekDeviceName) ? "S7-1200" : project.HmiFramework.WeintekDeviceName.Trim());

            int centralDb = TiaFolderLayout.CentralDbNumber(project);
            int retainDb = TiaFolderLayout.ParamRetainDbNumber(project);
            int bridgeDb = TiaFolderLayout.HmiBridgeDbNumber(project);

            var interMap = HmiIntermediateMapService.BuildIntermediateMap(project, templates);
            var hmiEntries = S7DbOffsetCalculator.CalculateHmiDbOffsets(project, templates);
            var alarms = interMap.AlarmCatalog;

            // ---- 1. 威纶通标准地址标签库 CSV (Project » Address Tag Library » Import CSV, UTF-8) ----
            var tagRows = new List<List<string>>
            {
                new List<string> { "Name", "Device", "Address mode", "Address type", "Address", "Address format", "Comment" }
            };
            var emittedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddBitTag(string name, int dbNo, int byteOff, int bitOff, string comment)
            {
                if (!emittedTags.Add(name)) return;
                tagRows.Add(new List<string>
                {
                    name, dev, "Bit", "DBnBit", $"{dbNo}{byteOff:D4}{bitOff}", "", $"[DB{dbNo}.DBX{byteOff}.{bitOff}] {comment}"
                });
            }

            void AddWordTag(string name, int dbNo, int byteOff, string dataType, string comment)
            {
                if (!emittedTags.Add(name)) return;
                bool isReal = string.Equals(dataType, "Real", StringComparison.OrdinalIgnoreCase);
                bool isDInt = string.Equals(dataType, "DInt", StringComparison.OrdinalIgnoreCase);
                string addrType = (isReal || isDInt) ? "DBD" : "DBW";
                string fmt = isReal ? "32-bit Float" : (isDInt ? "32-bit Signed" : "16-bit Signed");
                tagRows.Add(new List<string>
                {
                    name, dev, "Word", addrType, $"{dbNo}{byteOff:D4}", fmt, $"[DB{dbNo}.{addrType}{byteOff}] {comment}"
                });
            }

            // (A) 集中总控 DB100 兼容固定偏移标签
            AddBitTag("SYS_CmdAuto", centralDb, 0, 0, "全线切换自动模式");
            AddBitTag("SYS_CmdManual", centralDb, 0, 1, "全线切换手动模式");
            AddBitTag("SYS_CmdStart", centralDb, 0, 2, "全线集中自动启动");
            AddBitTag("SYS_CmdStop", centralDb, 0, 3, "全线集中停止");
            AddBitTag("SYS_CmdPause", centralDb, 0, 4, "全线集中暂停保持");
            AddBitTag("SYS_CmdResetAll", centralDb, 0, 5, "全线一键报警复位");
            AddBitTag("SYS_CmdHomeAll", centralDb, 0, 6, "全线一键回原点");
            AddBitTag("SYS_EStopOk", centralDb, 0, 7, "全线急停正常信号");
            AddBitTag("SYS_InAuto", centralDb, 1, 0, "当前自动模式指示");
            AddBitTag("SYS_InManual", centralDb, 1, 1, "当前手动模式指示");
            AddBitTag("SYS_AllReady", centralDb, 1, 2, "全线无故障就绪指示");
            AddBitTag("SYS_AllHomed", centralDb, 1, 3, "全线回原点完成指示");
            AddBitTag("SYS_AnyAlarm", centralDb, 1, 4, "全线综合报警指示");
            AddBitTag("SYS_AllRunning", centralDb, 1, 5, "全线自动运行中指示");
            AddWordTag("SYS_ActiveAlarmCount", centralDb, 2, "Int", "当前活动报警总数");

            // (B) 断电保持配方头 DB_Param_Retain [DB150]
            AddWordTag("RECIPE_CurrentId", retainDb, 0, "Int", "当前生效产品配方号 (1..16, 断电保持)");
            AddWordTag("RECIPE_GlobalSpeedPct", retainDb, 2, "Int", "全线全局速度倍率 (10..100%, 断电保持)");
            AddWordTag("RECIPE_AutoTimeoutSec", retainDb, 4, "Int", "自动单步防卡滞超时时间(秒, 断电保持)");

            // (C) 统一中间变量桥接块 DB_HMI_Bridge [DB300] 全量标签（IO 监控、CY/NZ/M 固定槽位与自定义中间变量，绝不碰物理 IO!）
            foreach (var entry in interMap.AllEntries)
            {
                if (entry.Group == "精细报警") continue;
                if (entry.BitOffset >= 0)
                    AddBitTag(entry.TagName, entry.DbNumber, entry.ByteOffset, entry.BitOffset, $"{entry.BoundScreenName} | {entry.Comment}");
                else
                    AddWordTag(entry.TagName, entry.DbNumber, entry.ByteOffset, entry.DataType, $"{entry.BoundScreenName} | {entry.Comment}");
            }

            // (D) 各工位独立隔离控制块 DB_HMI_StXX [DB101+] 兼容标签
            foreach (var e in hmiEntries)
            {
                string tagPrefix = $"{QuickIoAllocator.SanitizeIdentifier(e.SubDevicePrefix)}_{QuickIoAllocator.SanitizeIdentifier(e.SymbolName)}";
                if (TryParseHslBit(e.HslCmdManualWorkAddr, out int db1, out int b1, out int bit1))
                    AddBitTag($"{tagPrefix}_CmdWork", db1, b1, bit1, $"{e.SubDeviceName}-{e.ActuatorName} 手动动位/启动");
                if (TryParseHslBit(e.HslCmdManualHomeAddr, out int db2, out int b2, out int bit2))
                    AddBitTag($"{tagPrefix}_CmdHome", db2, b2, bit2, $"{e.SubDeviceName}-{e.ActuatorName} 手动原位/停止");
                if (TryParseHslBit(e.HslStatusHomeAddr, out int db3, out int b3, out int bit3))
                    AddBitTag($"{tagPrefix}_AtHome", db3, b3, bit3, $"{e.SubDeviceName}-{e.ActuatorName} 原位/就绪状态");
                if (TryParseHslBit(e.HslStatusWorkAddr, out int db4, out int b4, out int bit4))
                    AddBitTag($"{tagPrefix}_AtWork", db4, b4, bit4, $"{e.SubDeviceName}-{e.ActuatorName} 动位/运行状态");
                if (TryParseHslBit(e.HslStatusErrorAddr, out int db5, out int b5, out int bit5))
                    AddBitTag($"{tagPrefix}_Error", db5, b5, bit5, $"{e.SubDeviceName}-{e.ActuatorName} 故障报警标志");
                if (TryParseHslWord(e.HslValueAddr, out int db6, out int b6))
                    AddWordTag($"{tagPrefix}_Value", db6, b6, e.ValueDataType, $"{e.SubDeviceName}-{e.ActuatorName} 实时数值/故障码");
            }

            string tagCsvPath = Path.Combine(weintekOutputDir, "Weintek_AddressTags_S7Abs.csv");
            SimpleXlsxCodec.WriteCsv(tagCsvPath, tagRows, emitUtf8Bom: true);

            // ---- 2. 威纶通原生文字标签库 Excel (对齐 HMI框架V2.0 文字标签.xls 格式，换机 1 秒改全部按钮文字！) ----
            var labelRows = new List<List<string>>
            {
                new List<string> { "文字标签名称", "Language 1, 状态 0", "Language 2, 状态 0", "Language 3, 状态 0" }
            };
            // CY01..CY50
            for (int i = 1; i <= HmiIntermediateMapService.MaxCylSlots; i++)
            {
                var c = interMap.CylSlots.FirstOrDefault(x => x.SlotIndex == i);
                string zh = c != null ? $"CY{i:D2} {c.Station.Name}-{c.Actuator.Name}" : $"CY{i:D2} 预留气缸";
                string en = c != null ? $"CY{i:D2} {c.Actuator.SymbolName}" : $"CY{i:D2} Spare Cyl";
                labelRows.Add(new List<string> { $"CY{i:D2}", zh, en, "" });
            }
            // NZ01..NZ20
            for (int i = 1; i <= HmiIntermediateMapService.MaxNozzleSlots; i++)
            {
                var n = interMap.NozzleSlots.FirstOrDefault(x => x.SlotIndex == i);
                string zh = n != null ? $"NZ{i:D2} {n.Station.Name}-{n.Actuator.Name}" : $"NZ{i:D2} 预留吸嘴";
                string en = n != null ? $"NZ{i:D2} {n.Actuator.SymbolName}" : $"NZ{i:D2} Spare Vac";
                labelRows.Add(new List<string> { $"NZ{i:D2}", zh, en, "" });
            }
            // M01..M32 及每轴 10 点位标签 M01P1..M01P10
            for (int i = 1; i <= HmiIntermediateMapService.MaxAxisSlots; i++)
            {
                var a = interMap.AxisSlots.FirstOrDefault(x => x.SlotIndex == i);
                string zh = a != null ? $"M{i:D2} {a.Station.Name}-{a.Actuator.Name}" : $"M{i:D2} 预留马达/轴";
                string en = a != null ? $"M{i:D2} {a.Actuator.SymbolName}" : $"M{i:D2} Spare Axis";
                labelRows.Add(new List<string> { $"M{i:D2}", zh, en, "" });
            }
            foreach (var a in interMap.AxisSlots)
            {
                for (int pIdx = 1; pIdx <= 10; pIdx++)
                    labelRows.Add(new List<string> { $"M{a.SlotIndex:D2}P{pIdx}", $"{a.Actuator.Name}·位置{pIdx:D2}", $"{a.Actuator.SymbolName}_P{pIdx:D2}", "" });
            }
            // IO 监控矩阵 DI / DO / AI / AO 文字标签（严格指向中间变量槽位！）
            int diDisplayCount = Math.Max(32, ((interMap.DiBindings.Count + 15) / 16) * 16);
            for (int i = 0; i < diDisplayCount; i++)
            {
                var b = interMap.DiBindings.FirstOrDefault(x => x.SlotIndex == i);
                string zh = b != null ? $"DI{i:D3} {b.Station.Name}-{b.Point.Comment}" : $"DI{i:D3} 备用输入";
                string en = b != null ? $"DI{i:D3} {b.Point.FieldName}" : $"DI{i:D3} Spare";
                labelRows.Add(new List<string> { $"DI{i:D3}", zh, en, "" });
            }
            int doDisplayCount = Math.Max(32, ((interMap.DoBindings.Count + 15) / 16) * 16);
            for (int i = 0; i < doDisplayCount; i++)
            {
                var b = interMap.DoBindings.FirstOrDefault(x => x.SlotIndex == i);
                string zh = b != null ? $"DO{i:D3} {b.Station.Name}-{b.Point.Comment}" : $"DO{i:D3} 备用输出";
                string en = b != null ? $"DO{i:D3} {b.Point.FieldName}" : $"DO{i:D3} Spare";
                labelRows.Add(new List<string> { $"DO{i:D3}", zh, en, "" });
            }

            string labelLibPath = Path.Combine(weintekOutputDir, "Weintek_LabelLibrary_文字标签库.xlsx");
            SimpleXlsxCodec.WriteWorkbook(labelLibPath, new List<KeyValuePair<string, List<List<string>>>>
            {
                new KeyValuePair<string, List<List<string>>>("标签", labelRows)
            });

            // ---- 3. 威纶通 EasyBuilder Pro 官方原生 26 列事件登录导入表 (.xlsx) ----
            var eb26Rows = new List<List<string>>
            {
                new List<string>
                {
                    "类别", "等级", "地址类型", "设备名称 (读取地址)", "设备类型 (读取地址)",
                    "系统寄存器 (读取地址)", "用户定义标签 (读取地址)", "地址 (读取地址)", "索引寄存器 (读取地址)", "数据格式 (读取地址)",
                    "启用通知", "设 ON (通知)", "设备名称 (通知)", "设备类型 (通知)", "系统寄存器 (通知)",
                    "用户定义标签 (通知)", "地址 (通知)", "索引寄存器 (通知)", "触发条件", "触发数值",
                    "内容", "使用文字标签库", "标签名称", "字体", "颜色", "确认值"
                }
            };
            foreach (var a in alarms)
            {
                string prio = a.Severity.Contains("紧急") ? "Emergency" : (a.Severity.Contains("高") ? "High" : "Low");
                string rgb = a.Severity.Contains("紧急") || a.Severity.Contains("高") ? "255:0:0" : "0:0:255";
                eb26Rows.Add(new List<string>
                {
                    "0", prio, "Bit", dev, "DBnBit",
                    "False", "False", $"{a.CentralDbNumber}{a.S7ByteOffset:D4}{a.S7BitOffset}", "null", "",
                    "False", "False", "Local HMI", "LB", "False",
                    "False", "0", "null", "bt: 1", "0",
                    $"[{a.AlarmCode}] {a.Message}", "False", "", "微软雅黑", rgb, "11"
                });
            }
            string alarm26Path = Path.Combine(weintekOutputDir, "Weintek_EventLog_EBPro26Col.xlsx");
            SimpleXlsxCodec.WriteWorkbook(alarm26Path, new List<KeyValuePair<string, List<List<string>>>>
            {
                new KeyValuePair<string, List<List<string>>>("Event", eb26Rows)
            });

            // ---- 4. 人类可读精细报警核对表 (.xlsx + .csv) ----
            var alarmRows = new List<List<string>>
            {
                new List<string>
                {
                    "Index", "Category(工位分组)", "Priority(报警等级)", "Device",
                    "Address type", "Weintek Address", "S7 Standard Address",
                    "Condition", "Alarm Code", "Message(报警中文内容)"
                }
            };
            foreach (var a in alarms)
            {
                alarmRows.Add(new List<string>
                {
                    (a.BitIndex + 1).ToString(), a.StationName, a.Severity, dev,
                    "DBnBit", $"{a.CentralDbNumber}{a.S7ByteOffset:D4}{a.S7BitOffset}",
                    a.S7AbsoluteBitAddress, "OFF->ON", a.AlarmCode, a.Message
                });
            }

            string alarmCsvPath = Path.Combine(weintekOutputDir, "Weintek_EventLog_Alarms.csv");
            SimpleXlsxCodec.WriteCsv(alarmCsvPath, alarmRows, emitUtf8Bom: true);

            string alarmXlsxPath = Path.Combine(weintekOutputDir, "Weintek_EventLog_Alarms.xlsx");
            SimpleXlsxCodec.WriteWorkbook(alarmXlsxPath, new List<KeyValuePair<string, List<List<string>>>>
            {
                new KeyValuePair<string, List<List<string>>>("威纶通事件报警表_EventLog", alarmRows),
                new KeyValuePair<string, List<List<string>>>("威纶通地址标签总表_Tags", tagRows)
            });

            // ---- 5. 威纶通中间变量块传输宏指令 (.mcr) ----
            string macroPath = Path.Combine(weintekOutputDir, "Weintek_BridgeSync_Macro.mcr");
            File.WriteAllText(macroPath, BuildWeintekMacroScript(project, dev, bridgeDb, interMap), new UTF8Encoding(false));

            // ---- 6. 若用户挂载了本地 .emtp / .cmtp 母版，自动随包拷贝 ----
            string copiedEmtp = string.Empty;
            string localTpl = project.HmiFramework.LocalEmtpTemplatePath;
            if (!string.IsNullOrWhiteSpace(localTpl) && File.Exists(localTpl))
            {
                string ext = Path.GetExtension(localTpl);
                copiedEmtp = Path.Combine(weintekOutputDir, $"{TiaFolderLayout.SafeFolder(project.ProjectName)}_HMI_Framework{ext}");
                File.Copy(localTpl, copiedEmtp, overwrite: true);
            }

            // ---- 7. 威纶通导入操作指南 ----
            string guidePath = Path.Combine(weintekOutputDir, "README_威纶通EasyBuilderPro导入指南.md");
            var guide = new StringBuilder();
            guide.AppendLine($"# {project.ProjectName} - 威纶通 EasyBuilder Pro 整套中间变量框架导入指南");
            guide.AppendLine();
            guide.AppendLine($"> 由 {AppBranding.ProductName} {AppBranding.Version} 自动生成 | **{AppBranding.SupportTag}**");
            guide.AppendLine($"> 所选 HMI 风格：**{HmiFrameworkConfig.GetStyleDisplayName(project.HmiFramework.TemplateStyle)}** | 分辨率：**{project.HmiFramework.Resolution}**");
            guide.AppendLine();
            guide.AppendLine("## 核心隔离设计说明（HMI 绝不直连真实物理 IO）");
            guide.AppendLine($"- 所有画面按钮、指示灯与 IO 监控页统一绑定至非优化桥接块 **`DB_HMI_Bridge [DB{bridgeDb}]`**、总控 **`DB{centralDb}`** 与保持配方 **`DB{retainDb}`**；");
            guide.AppendLine($"- PLC 侧由 `FC_HMI_BridgeSync` 自动完成各工位 `DB_IO_StXX` / `DB_HMI_StXX` ↔ `DB{bridgeDb}` 同步，现场改 IO 端子或换槽位时**触摸屏无需改任何地址**！");
            guide.AppendLine();
            guide.AppendLine("## 三步完成威纶通工程配置");
            guide.AppendLine($"1. **添加 PLC 驱动**：系统参数设置 -> 新增设备 `Siemens S7-1200/S7-1500 (Absolute Addressing)`，设备名 **`{dev}`**，IP **`{project.PlcIpAddress}`**。");
            guide.AppendLine($"2. **一键导入三件套**：");
            guide.AppendLine($"   - **地址标签库** (`{tagRows.Count - 1}` 个标签)：工程 » 地址标签库 » 导入 CSV -> 选择 **`Weintek_AddressTags_S7Abs.csv`**（勾选 UTF-8）；");
            guide.AppendLine($"   - **文字标签库** (`{labelRows.Count - 1}` 个槽位文字)：常用 » 文字标签库 » 导入 Excel -> 选择 **`Weintek_LabelLibrary_文字标签库.xlsx`**（一键替换 CY01~50 / NZ01~20 / M01~32 / DI / DO 全部名称！）；");
            guide.AppendLine($"   - **事件报警表** (`{alarms.Count}` 条 26 列原生格式)：资料/历史 » 事件(报警)登录 » 导入 Excel -> 选择 **`Weintek_EventLog_EBPro26Col.xlsx`**。");
            guide.AppendLine($"3. **可选周期同步宏**：如需使用 HMI 本地 `LW/LB` 二级缓存与索引寄存器 `LW-9200` 换页，直接复制 **`Weintek_BridgeSync_Macro.mcr`** 粘贴到 EBPro 宏指令管理器即可。");
            if (!string.IsNullOrEmpty(copiedEmtp))
                guide.AppendLine($"\n> ✔ 已随包自动拷贝您挂载的本地母版工程：**`{Path.GetFileName(copiedEmtp)}`**，可直接用 EasyBuilder Pro 打开并执行上述 3 步导入！");
            File.WriteAllText(guidePath, guide.ToString(), new UTF8Encoding(false));

            return new WeintekExportResult
            {
                OutputDirectory = weintekOutputDir,
                TagCsvPath = tagCsvPath,
                AlarmXlsxPath = alarmXlsxPath,
                Alarm26ColXlsxPath = alarm26Path,
                AlarmCsvPath = alarmCsvPath,
                LabelLibraryXlsxPath = labelLibPath,
                MacroMcrPath = macroPath,
                CopiedEmtpPath = copiedEmtp,
                TagCount = tagRows.Count - 1,
                AlarmCount = alarms.Count,
                LabelCount = labelRows.Count - 1
            };
        }

        public static string BuildWeintekMacroScript(PlcProjectConfig project, string devName, int bridgeDb, HmiIntermediateMap map)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// =============================================================================");
            sb.AppendLine($"// 威纶通 EasyBuilder Pro 中间变量块同步宏指令 ({project.ProjectName})");
            sb.AppendLine($"// 由 {AppBranding.ProductName} {AppBranding.Version} 自动生成 | {AppBranding.SupportTag}");
            sb.AppendLine($"// 说明：将 PLC 统一桥接块 DB_HMI_Bridge [DB{bridgeDb}] 批量缓存至 HMI 内部 LW/LB，");
            sb.AppendLine("//       并配合索引寄存器 LW-9200 (IDX0) 实现多气缸/多轴/多页 IO 极速零卡顿翻页！");
            sb.AppendLine("// =============================================================================");
            sb.AppendLine("macro_command main()");
            sb.AppendLine("    short sysBuf[16]");
            sb.AppendLine("    short ioDiWords[16]");
            sb.AppendLine("    short ioDoWords[16]");
            sb.AppendLine("    short pageIdx = 0");
            sb.AppendLine("    short idxOffset = 0");
            sb.AppendLine();
            sb.AppendLine($"    // 1. 批量读取 DB{bridgeDb}.Sys 系统总控与状态区 (16 Words = 32 Bytes) -> 本地 LW-1000..1015");
            sb.AppendLine($"    GetData(sysBuf[0], \"{devName}\", DBW, {bridgeDb}0000, 16)");
            sb.AppendLine("    SetData(sysBuf[0], \"Local HMI\", LW, 1000, 16)");
            sb.AppendLine();
            sb.AppendLine($"    // 2. 批量读取 256 路 DI / 256 路 DO 隔离监控字 (DB{bridgeDb}.DBW64 / DBW96) -> 本地 LW-1100 / LW-1120");
            sb.AppendLine($"    GetData(ioDiWords[0], \"{devName}\", DBW, {bridgeDb}0064, 16)");
            sb.AppendLine("    SetData(ioDiWords[0], \"Local HMI\", LW, 1100, 16)");
            sb.AppendLine($"    GetData(ioDoWords[0], \"{devName}\", DBW, {bridgeDb}0096, 16)");
            sb.AppendLine("    SetData(ioDoWords[0], \"Local HMI\", LW, 1120, 16)");
            sb.AppendLine();
            sb.AppendLine("    // 3. 按当前选中轴号 LW-500 (1..32) 动态更新索引寄存器 LW-9200 (IDX0 = (axisNo-1) * 20 Words)");
            sb.AppendLine("    GetData(pageIdx, \"Local HMI\", LW, 500, 1)");
            sb.AppendLine("    if pageIdx < 1 then");
            sb.AppendLine("        pageIdx = 1");
            sb.AppendLine("    end if");
            sb.AppendLine("    idxOffset = (pageIdx - 1) * 20");
            sb.AppendLine("    SetData(idxOffset, \"Local HMI\", LW, 9200, 1)");
            sb.AppendLine("end macro_command");
            return sb.ToString();
        }

        private static bool TryParseHslBit(string hslAddr, out int dbNo, out int byteOff, out int bitOff)
        {
            dbNo = byteOff = bitOff = 0;
            if (string.IsNullOrWhiteSpace(hslAddr)) return false;
            var parts = hslAddr.Trim().Split('.');
            if (parts.Length != 3 || !parts[0].StartsWith("DB", StringComparison.OrdinalIgnoreCase)) return false;
            return int.TryParse(parts[0].Substring(2), out dbNo) &&
                   int.TryParse(parts[1], out byteOff) &&
                   int.TryParse(parts[2], out bitOff);
        }

        private static bool TryParseHslWord(string hslAddr, out int dbNo, out int byteOff)
        {
            dbNo = byteOff = 0;
            if (string.IsNullOrWhiteSpace(hslAddr)) return false;
            var parts = hslAddr.Trim().Split('.');
            if (parts.Length < 2 || !parts[0].StartsWith("DB", StringComparison.OrdinalIgnoreCase)) return false;
            return int.TryParse(parts[0].Substring(2), out dbNo) &&
                   int.TryParse(parts[1], out byteOff);
        }
    }
}
