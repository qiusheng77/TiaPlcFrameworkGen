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
        public string AlarmCsvPath { get; set; } = string.Empty;
        public int TagCount { get; set; }
        public int AlarmCount { get; set; }
    }

    /// <summary>
    /// 威纶通（Weintek EasyBuilder Pro）一键联产导出器：
    /// 适配威纶通最稳高效的「Siemens S7-1200/S7-1500 (Absolute Addressing)」绝对地址驱动，
    /// 一次性输出地址标签库 CSV（DB100 总控 + 各工位 DB_HMI_StXX + DB_Param_Retain 保持参数）与事件登录离散报警 Excel/CSV！
    /// </summary>
    public static class WeintekHmiExporter
    {
        public static WeintekExportResult ExportWeintekPackage(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates,
            string weintekOutputDir,
            string weintekDeviceName = "S7-1200")
        {
            Directory.CreateDirectory(weintekOutputDir);
            string dev = string.IsNullOrWhiteSpace(weintekDeviceName) ? "S7-1200" : weintekDeviceName.Trim();
            int centralDb = TiaFolderLayout.CentralDbNumber(project);
            int retainDb = TiaFolderLayout.ParamRetainDbNumber(project);

            var hmiEntries = S7DbOffsetCalculator.CalculateHmiDbOffsets(project, templates);
            var alarms = AlarmCatalogService.BuildAlarmCatalog(project, templates);

            // ---- 1. 威纶通标准地址标签库 CSV (Project » Address Tag Library » Import CSV, UTF-8) ----
            var tagRows = new List<List<string>>
            {
                new List<string> { "Name", "Device", "Address mode", "Address type", "Address", "Address format", "Comment" }
            };

            void AddBitTag(string name, int dbNo, int byteOff, int bitOff, string comment)
            {
                tagRows.Add(new List<string>
                {
                    name, dev, "Bit", "DBnBit", $"{dbNo}{byteOff:D4}{bitOff}", "", $"[DB{dbNo}.DBX{byteOff}.{bitOff}] {comment}"
                });
            }

            void AddWordTag(string name, int dbNo, int byteOff, string dataType, string comment)
            {
                bool isReal = string.Equals(dataType, "Real", StringComparison.OrdinalIgnoreCase);
                bool isDInt = string.Equals(dataType, "DInt", StringComparison.OrdinalIgnoreCase);
                string addrType = (isReal || isDInt) ? "DBD" : "DBW";
                string fmt = isReal ? "32-bit Float" : (isDInt ? "32-bit Signed" : "16-bit Signed");
                tagRows.Add(new List<string>
                {
                    name, dev, "Word", addrType, $"{dbNo}{byteOff:D4}", fmt, $"[DB{dbNo}.{addrType}{byteOff}] {comment}"
                });
            }

            // (A) 集中总控 DB100 固定偏移核心标签 (偏移 0..41 永远不变!)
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

            // (B) 断电保持配方头 DB_Param_Retain [DB150] (偏移 0..6 永远固定!)
            AddWordTag("RECIPE_CurrentId", retainDb, 0, "Int", "当前生效产品配方号 (1..16, 断电保持)");
            AddWordTag("RECIPE_GlobalSpeedPct", retainDb, 2, "Int", "全线全局速度倍率 (10..100%, 断电保持)");
            AddWordTag("RECIPE_AutoTimeoutSec", retainDb, 4, "Int", "自动单步防卡滞超时时间(秒, 断电保持)");

            // (C) 各工位独立隔离控制块 DB_HMI_StXX [DB101+] 手动按钮与实时状态标签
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

            // ---- 2. 威纶通事件登录（Event Log）精细离散报警导入表 (.xlsx + .csv) ----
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
                    (a.BitIndex + 1).ToString(),
                    a.StationName,
                    a.Severity,
                    dev,
                    "DBnBit",
                    $"{a.CentralDbNumber}{a.S7ByteOffset:D4}{a.S7BitOffset}",
                    a.S7AbsoluteBitAddress,
                    "OFF->ON",
                    a.AlarmCode,
                    a.Message
                });
            }

            string alarmCsvPath = Path.Combine(weintekOutputDir, "Weintek_EventLog_Alarms.csv");
            SimpleXlsxCodec.WriteCsv(alarmCsvPath, alarmRows, emitUtf8Bom: true);

            string alarmXlsxPath = Path.Combine(weintekOutputDir, "Weintek_EventLog_Alarms.xlsx");
            var sheets = new List<KeyValuePair<string, List<List<string>>>>
            {
                new KeyValuePair<string, List<List<string>>>("威纶通事件报警表_EventLog", alarmRows),
                new KeyValuePair<string, List<List<string>>>("威纶通地址标签总表_Tags", tagRows)
            };
            SimpleXlsxCodec.WriteWorkbook(alarmXlsxPath, sheets);

            // ---- 3. 写出威纶通三步导入操作说明 ----
            string guidePath = Path.Combine(weintekOutputDir, "README_威纶通EasyBuilderPro导入指南.md");
            var guide = new StringBuilder();
            guide.AppendLine($"# {project.ProjectName} - 威纶通 EasyBuilder Pro 一键联产导入指南");
            guide.AppendLine();
            guide.AppendLine($"> 由 {AppBranding.ProductName} {AppBranding.Version} 自动生成 | **{AppBranding.SupportTag}**");
            guide.AppendLine();
            guide.AppendLine("## 一、在 EasyBuilder Pro 中添加 PLC 驱动");
            guide.AppendLine($"1. 打开 **系统参数设置 (System Parameter Settings)** -> **新增设备**，选择 **`Siemens S7-1200/S7-1500 (Absolute Addressing)`**；");
            guide.AppendLine($"2. 将设备名称设为 **`{dev}`**，IP 设为 **`{project.PlcIpAddress}`**；");
            guide.AppendLine("3. 确认博途 CPU 属性中已勾选 **允许来自远程对象的 PUT/GET 通信访问**（本工具生成的 `DB100`、`DB101+`、`DB150` 均为非优化固定偏移块，开箱即连！）。");
            guide.AppendLine();
            guide.AppendLine("## 二、一键导入地址标签库（共 " + (tagRows.Count - 1) + " 个标签）");
            guide.AppendLine("1. 点击菜单 **工程 (Project) » 地址标签库 (Address Tag Library)**；");
            guide.AppendLine("2. 点击 **导入 CSV (Import CSV)**，勾选 **UTF-8 编码**，选择 **`Weintek_AddressTags_S7Abs.csv`** 即可一次性导入全部总控、手动按钮与保持参数标签！");
            guide.AppendLine();
            guide.AppendLine("## 三、批量导入精细事件报警（共 " + alarms.Count + " 条精细中文报警）");
            guide.AppendLine($"- 报警全部固定映射在 **`DB{centralDb}.DBW10 ~ DB{centralDb}.DBW40`（256 位连续离散报警区）**；");
            guide.AppendLine("- 打开 **`Weintek_EventLog_Alarms.xlsx`**（或 CSV），在 EasyBuilder Pro **事件登录 (Event Log)** 中导入或对照 `Weintek Address` / `S7 Standard Address` 批量贴入即可，PLC 改工位逻辑永不漂移！");
            File.WriteAllText(guidePath, guide.ToString(), new UTF8Encoding(false));

            return new WeintekExportResult
            {
                OutputDirectory = weintekOutputDir,
                TagCsvPath = tagCsvPath,
                AlarmXlsxPath = alarmXlsxPath,
                AlarmCsvPath = alarmCsvPath,
                TagCount = tagRows.Count - 1,
                AlarmCount = alarms.Count
            };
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
