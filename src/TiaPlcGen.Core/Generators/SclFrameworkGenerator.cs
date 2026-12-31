using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators
{
    /// <summary>
    /// 生成的单个代码文件（携带博途中的目标文件夹分层信息）
    /// </summary>
    public class GeneratedCodeFile
    {
        public string RelativePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public bool PreserveIfExists { get; set; }

        /// <summary>在博途中的目标分组路径，如 "03_工位模块/St01_工位1_上料移载"</summary>
        public string TiaGroupPath { get; set; } = string.Empty;
        /// <summary>true = 生成到「PLC 数据类型」下；false = 生成到「程序块」下</summary>
        public bool IsTypeSource { get; set; }
        public bool IsXml { get; set; }

        public string DisplayGroup => (IsTypeSource ? "PLC数据类型/" : "程序块/") + TiaGroupPath;
    }

    /// <summary>
    /// 博途工程文件夹分层规范（程序块 / PLC 数据类型 均按功能分层建文件夹）
    /// </summary>
    public static class TiaFolderLayout
    {
        public const string SclRoot = "01_SCL";
        public const string XmlRoot = "02_XML";
        public const string BlocksDir = "ProgramBlocks";
        public const string TypesDir = "PlcDataTypes";

        public const string TypesSystem = "00_系统数据类型";
        public const string TypesDevice = "01_设备控制类型";

        public const string BlkSystem = "00_系统组织与模式";
        public const string BlkStdLib = "01_标准功能块库";
        public const string BlkIoMap = "02_IO映射_用户填写";
        public const string BlkStations = "03_工位模块";
        public const string BlkComm = "04_通信驱动";

        public static string Prefix(SubDeviceConfig sub) => QuickIoAllocator.SanitizeIdentifier(sub.CodePrefix);
        public static string IoDbName(SubDeviceConfig sub) => "DB_IO_" + Prefix(sub);
        public static string HmiDbName(SubDeviceConfig sub) => "DB_HMI_" + Prefix(sub);
        public static string DevicesInstDbName(SubDeviceConfig sub) => $"DB_Inst_{Prefix(sub)}_Devices";
        public static string SequenceInstDbName(SubDeviceConfig sub) => $"DB_Inst_{Prefix(sub)}_Sequence";
        public static string MapInFcName(SubDeviceConfig sub) => $"FC_{Prefix(sub)}_MapIn";
        public static string MapOutFcName(SubDeviceConfig sub) => $"FC_{Prefix(sub)}_MapOut";
        public static string StationGroup(SubDeviceConfig sub) => $"{BlkStations}/{Prefix(sub)}_{SafeFolder(sub.Name)}";

        public static int HmiDbNumber(PlcProjectConfig plc, SubDeviceConfig sub)
        {
            int baseNum = plc.HmiDbBaseNumber > 0 ? plc.HmiDbBaseNumber : 100;
            return baseNum + plc.SubDevices.IndexOf(sub) + 1;
        }

        public static string SafeFolder(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Group";
            string s = Regex.Replace(raw.Trim(), @"[\\/:*?""<>|.]", "_");
            return string.IsNullOrWhiteSpace(s) ? "Group" : s;
        }

        /// <summary>隔离映射块内的分区名（避开 SCL 保留字 DO）</summary>
        public static string SectionName(IoDirection d)
        {
            switch (d)
            {
                case IoDirection.DI: return "DigIn";
                case IoDirection.DO: return "DigOut";
                case IoDirection.AI: return "AnaIn";
                case IoDirection.AO: return "AnaOut";
                default: return "DigIn";
            }
        }

        public static string AccessPath(SubDeviceConfig sub, IoPointConfig pt)
            => $"\"{IoDbName(sub)}\".{SectionName(pt.Direction)}.{QuickIoAllocator.SanitizeIdentifier(pt.FieldName)}";

        public static GeneratedCodeFile Make(string category, string fileName, string group, bool isType, bool isXml, string content, bool preserve = false)
        {
            string root = isXml ? XmlRoot : SclRoot;
            string kind = isType ? TypesDir : BlocksDir;
            return new GeneratedCodeFile
            {
                Category = category,
                FileName = fileName,
                TiaGroupPath = group,
                IsTypeSource = isType,
                IsXml = isXml,
                Content = content,
                PreserveIfExists = preserve,
                RelativePath = $"{root}/{kind}/{group}/{fileName}"
            };
        }

        /// <summary>仅返回本 PLC 实际用到的模板（按需生成标准块与数据类型）</summary>
        public static List<ActuatorTemplate> GetUsedTemplates(PlcProjectConfig plc, IDictionary<string, ActuatorTemplate> templates)
        {
            var list = new List<ActuatorTemplate>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var act in plc.SubDevices.SelectMany(s => s.Actuators))
            {
                if (!string.IsNullOrWhiteSpace(act.TemplateId) &&
                    templates.TryGetValue(act.TemplateId, out var tpl) &&
                    seen.Add(tpl.Id))
                {
                    list.Add(tpl);
                }
            }
            return list;
        }

        /// <summary>需在博途中固定编号的块（OB1 主循环 + 各工位独立非优化 HMI 块）</summary>
        public static Dictionary<string, int> BuildBlockNumberMap(PlcProjectConfig plc)
        {
            var map = new Dictionary<string, int> { ["OB1_Main"] = 1 };
            foreach (var sub in plc.SubDevices)
                map[HmiDbName(sub)] = HmiDbNumber(plc, sub);
            return map;
        }

        /// <summary>生成博途项目树文件夹分层预览</summary>
        public static string BuildTreePreview(PlcProjectConfig plc, IDictionary<string, ActuatorTemplate> templates)
        {
            var used = GetUsedTemplates(plc, templates);
            var sb = new StringBuilder();
            sb.AppendLine($"{plc.ProjectName}  [{plc.CpuModel.Split('(')[0].Trim()}]");
            sb.AppendLine("├─ 程序块");
            sb.AppendLine($"│  ├─ {BlkSystem}");
            sb.AppendLine("│  │  ├─ OB1_Main (输入映射→模式→工位→通信→输出)");
            sb.AppendLine("│  │  ├─ FB_SysModeManager / DB_Inst_SysMode");
            sb.AppendLine("│  │  └─ DB_Sys (全局模式控制数据)");
            sb.AppendLine($"│  ├─ {BlkStdLib}");
            if (used.Count == 0) sb.AppendLine("│  │  └─ (尚未绑定任何标准块)");
            for (int i = 0; i < used.Count; i++)
                sb.AppendLine($"│  │  {(i == used.Count - 1 ? "└─" : "├─")} {used[i].FbName}");
            sb.AppendLine($"│  ├─ {BlkIoMap}  ← 实际IO仅在此处映射");
            for (int i = 0; i < plc.SubDevices.Count; i++)
            {
                var s = plc.SubDevices[i];
                sb.AppendLine($"│  │  {(i == plc.SubDevices.Count - 1 ? "└─" : "├─")} {MapInFcName(s)} / {MapOutFcName(s)} → {IoDbName(s)}");
            }
            sb.AppendLine($"│  ├─ {BlkStations}");
            for (int i = 0; i < plc.SubDevices.Count; i++)
            {
                var s = plc.SubDevices[i];
                bool last = i == plc.SubDevices.Count - 1;
                string bar = last ? "   " : "│  ";
                var pts = s.Actuators.SelectMany(a => a.DiPoints.Concat(a.DoPoints).Concat(a.AiPoints).Concat(a.AoPoints)).ToList();
                sb.AppendLine($"│  │  {(last ? "└─" : "├─")} {Prefix(s)}_{SafeFolder(s.Name)}");
                sb.AppendLine($"│  │  {bar}├─ {IoDbName(s)} (DI:{pts.Count(p => p.Direction == IoDirection.DI)} DO:{pts.Count(p => p.Direction == IoDirection.DO)} AI:{pts.Count(p => p.Direction == IoDirection.AI)} AO:{pts.Count(p => p.Direction == IoDirection.AO)})");
                sb.AppendLine($"│  │  {bar}├─ {HmiDbName(s)} [DB{HmiDbNumber(plc, s)}] 非优化控制块");
                sb.AppendLine($"│  │  {bar}├─ FB_{Prefix(s)}_Devices / {DevicesInstDbName(s)} ({s.Actuators.Count} 台设备)");
                sb.AppendLine($"│  │  {bar}└─ FB_{Prefix(s)}_Sequence / {SequenceInstDbName(s)} (工艺步序)");
            }
            sb.AppendLine($"│  └─ {BlkComm}");
            sb.AppendLine("│     ├─ DB_CommData");
            sb.AppendLine("│     ├─ FB_Comm_RS485 / DB_Inst_CommRs485");
            sb.AppendLine("│     └─ FB_Comm_Ethernet / DB_Inst_CommEthernet");
            sb.AppendLine("└─ PLC 数据类型");
            sb.AppendLine($"   ├─ {TypesSystem} : typeSysCtrl, typeModbusJob");
            var udts = used.Where(t => !string.IsNullOrWhiteSpace(t.UdtName)).Select(t => t.UdtName).Distinct().ToList();
            sb.AppendLine($"   └─ {TypesDevice} : {(udts.Count == 0 ? "(无)" : string.Join(", ", udts))}");
            return sb.ToString();
        }
    }

    /// <summary>
    /// 西门子博途 S7-1200 标准化 SCL 框架生成引擎：
    /// 程序块按功能分层建文件夹；各工位模块拥有独立隔离的 DB_IO_StXX 映射块，框架逻辑不直接访问任何实际 IO。
    /// </summary>
    public static class SclFrameworkGenerator
    {
        public static List<GeneratedCodeFile> GenerateAllSclFiles(PlcProjectConfig project, IDictionary<string, ActuatorTemplate> templates)
        {
            var files = new List<GeneratedCodeFile>();
            var used = TiaFolderLayout.GetUsedTemplates(project, templates);

            files.Add(TiaFolderLayout.Make("PLC数据类型·系统", "00_Types_System.scl", TiaFolderLayout.TypesSystem, true, false, BuildTypesSystem(project)));

            string devTypes = BuildTypesDevices(used);
            if (!string.IsNullOrWhiteSpace(devTypes))
                files.Add(TiaFolderLayout.Make("PLC数据类型·设备", "01_Types_Devices.scl", TiaFolderLayout.TypesDevice, true, false, devTypes));

            string stdLib = BuildStandardLib(project, used);
            if (!string.IsNullOrWhiteSpace(stdLib))
                files.Add(TiaFolderLayout.Make("标准功能块库", "10_StandardLib.scl", TiaFolderLayout.BlkStdLib, false, false, stdLib));

            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                string grp = TiaFolderLayout.StationGroup(sub);
                files.Add(TiaFolderLayout.Make("工位模块·隔离映射块", $"20_{p}_DB_IO.scl", grp, false, false, BuildStationIoDb(sub)));
                files.Add(TiaFolderLayout.Make("工位模块·控制状态块", $"21_{p}_DB_HMI.scl", grp, false, false, BuildStationHmiDb(project, sub, templates)));
                files.Add(TiaFolderLayout.Make("工位模块·设备驱动", $"22_{p}_FB_Devices.scl", grp, false, false, BuildSubDeviceActuatorsScl(sub, templates)));
                if (sub.GenerateSequenceBlock)
                    files.Add(TiaFolderLayout.Make("工位模块·工艺步序(用户区)", $"23_{p}_FB_Sequence.scl", grp, false, false, BuildSubDeviceSequenceScl(sub, templates), project.PreserveExistingSequenceBlocks));
                files.Add(TiaFolderLayout.Make("工位模块·单背景数据块", $"24_{p}_DB_Inst.scl", grp, false, false, BuildStationInstanceDbsScl(sub)));
                files.Add(TiaFolderLayout.Make("IO映射(用户填写)", $"30_{p}_IoMap.scl", TiaFolderLayout.BlkIoMap, false, false, BuildStationIoMapScl(sub), true));
            }

            files.Add(TiaFolderLayout.Make("通信驱动", "40_Communication.scl", TiaFolderLayout.BlkComm, false, false, BuildCommunicationScl(project)));
            files.Add(TiaFolderLayout.Make("系统·模式管理", "50_SysMode.scl", TiaFolderLayout.BlkSystem, false, false, BuildSysModeScl()));
            files.Add(TiaFolderLayout.Make("系统·主循环 OB1", "95_OB1_Main.scl", TiaFolderLayout.BlkSystem, false, false, BuildOb1Scl(project)));

            return files;
        }

        private static string Header(string title)
        {
            return "// =============================================================================\r\n" +
                   $"// {title}\r\n" +
                   "// 由 TIA Studio 框架生成器自动生成\r\n" +
                   "// =============================================================================\r\n";
        }

        private static string BuildTypesSystem(PlcProjectConfig project)
        {
            var sb = new StringBuilder();
            sb.Append(Header($"系统数据类型 | {project.ProjectName} | TIA Portal {project.TargetTiaVersion}"));
            sb.AppendLine(@"TYPE ""typeSysCtrl""
VERSION : 0.1
   STRUCT
      cmdAutoMode : Bool;            // 切换自动模式请求
      cmdManualMode : Bool := TRUE;  // 切换手动模式请求
      cmdStart : Bool;               // 自动启动
      cmdStop : Bool;                // 停止
      cmdReset : Bool;               // 全局故障复位
      eStopOk : Bool := TRUE;        // 急停回路正常
      firstScan : Bool;              // 首次扫描标志 (由 FB_SysModeManager 维护)
      initDone : Bool;               // 启动初始化完成 (NON_RETAIN, CPU 启动时复位)
      inAutoMode : Bool;             // 当前自动模式
      inManualMode : Bool;           // 当前手动模式
      globalError : Bool;            // 全线综合报警
   END_STRUCT;
END_TYPE
");
            sb.AppendLine(@"TYPE ""typeModbusJob""
VERSION : 0.1
   STRUCT
      enable : Bool := TRUE;
      slaveAddr : UInt := 1;
      mode : USInt := 0;
      dataAddr : UDInt := 40001;
      dataLen : UInt := 2;
      doneCount : UDInt;
      errCount : UDInt;
      lastError : Word;
      rxTxBuffer : Array[0..15] of Word;
   END_STRUCT;
END_TYPE");
            return sb.ToString();
        }

        private static string BuildTypesDevices(List<ActuatorTemplate> used)
        {
            var sb = new StringBuilder();
            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tpl in used)
            {
                if (!string.IsNullOrWhiteSpace(tpl.UdtName) && !string.IsNullOrWhiteSpace(tpl.UdtSclContent) && emitted.Add(tpl.UdtName))
                {
                    sb.AppendLine(tpl.UdtSclContent.Trim());
                    sb.AppendLine();
                }
            }
            if (sb.Length == 0) return string.Empty;
            return Header("设备控制数据类型 (按需生成)") + sb;
        }

        private static string BuildStandardLib(PlcProjectConfig project, List<ActuatorTemplate> used)
        {
            var sb = new StringBuilder();
            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tpl in used)
            {
                bool ladReplaces = project.GenerationMode == CodeGenMode.AllLad && !string.IsNullOrWhiteSpace(tpl.FbLadXmlContent);
                if (ladReplaces) continue;
                if (!string.IsNullOrWhiteSpace(tpl.FbName) && !string.IsNullOrWhiteSpace(tpl.FbSclContent) && emitted.Add(tpl.FbName))
                {
                    sb.AppendLine(tpl.FbSclContent.Trim());
                    sb.AppendLine();
                }
            }
            if (sb.Length == 0) return string.Empty;
            return Header("标准设备功能块库 (按需生成)") + sb;
        }

        /// <summary>工位模块独立隔离映射块：框架逻辑只读写本块，现场 IO 由用户在 FC_StXX_MapIn/MapOut 中映射</summary>
        private static string BuildStationIoDb(SubDeviceConfig sub)
        {
            var sb = new StringBuilder();
            sb.Append(Header($"工位模块隔离映射块 {TiaFolderLayout.IoDbName(sub)} | {sub.Name} | 不关联任何实际 IO"));
            sb.AppendLine($"DATA_BLOCK \"{TiaFolderLayout.IoDbName(sub)}\"");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine("NON_RETAIN");
            sb.AppendLine("   VAR ");

            var allActs = sub.Actuators;
            foreach (var dir in new[] { IoDirection.DI, IoDirection.DO, IoDirection.AI, IoDirection.AO })
            {
                string sec = TiaFolderLayout.SectionName(dir);
                string secComment = dir == IoDirection.DI ? "数字量输入映射 (FC_MapIn 写入)"
                                  : dir == IoDirection.DO ? "数字量输出映射 (FC_MapOut 读出)"
                                  : dir == IoDirection.AI ? "模拟量输入映射 (FC_MapIn 写入)"
                                  : "模拟量输出映射 (FC_MapOut 读出)";
                sb.AppendLine($"      {sec} : Struct   // {secComment}");
                int count = 0;
                foreach (var act in allActs)
                {
                    foreach (var pt in QuickIoAllocator.GetPointListByDirection(act, dir))
                    {
                        string dt = string.IsNullOrWhiteSpace(pt.DataType) ? (dir == IoDirection.DI || dir == IoDirection.DO ? "Bool" : "Int") : pt.DataType;
                        sb.AppendLine($"         {QuickIoAllocator.SanitizeIdentifier(pt.FieldName)} : {dt};   // [{act.Name}] {pt.Comment}");
                        count++;
                    }
                }
                if (count == 0)
                    sb.AppendLine(dir == IoDirection.AI || dir == IoDirection.AO ? "         reserved : Int;" : "         reserved : Bool;");
                sb.AppendLine("      END_STRUCT;");
            }

            sb.AppendLine("   END_VAR");
            sb.AppendLine("BEGIN");
            sb.AppendLine("END_DATA_BLOCK");
            return sb.ToString();
        }

        /// <summary>工位模块独立非优化控制/状态块（HMI 与 HslCommunication 按绝对偏移访问）</summary>
        private static string BuildStationHmiDb(PlcProjectConfig plc, SubDeviceConfig sub, IDictionary<string, ActuatorTemplate> templates)
        {
            var sb = new StringBuilder();
            sb.Append(Header($"工位模块控制状态块 {TiaFolderLayout.HmiDbName(sub)} [固定 DB{TiaFolderLayout.HmiDbNumber(plc, sub)}] | {sub.Name}"));
            sb.AppendLine($"DATA_BLOCK \"{TiaFolderLayout.HmiDbName(sub)}\"");
            sb.AppendLine("{ S7_Optimized_Access := 'FALSE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine("NON_RETAIN");
            sb.AppendLine("   VAR ");
            int count = 0;
            foreach (var act in sub.Actuators)
            {
                if (!string.IsNullOrWhiteSpace(act.TemplateId) &&
                    templates.TryGetValue(act.TemplateId, out var tpl) &&
                    !string.IsNullOrWhiteSpace(tpl.UdtName))
                {
                    sb.AppendLine($"      {QuickIoAllocator.SanitizeIdentifier(act.SymbolName)} : \"{tpl.UdtName}\";   // {act.Name} ({tpl.Name})");
                    count++;
                }
            }
            if (count == 0) sb.AppendLine("      reserved : Word;");
            sb.AppendLine("   END_VAR");
            sb.AppendLine("BEGIN");
            sb.AppendLine("END_DATA_BLOCK");
            return sb.ToString();
        }

        /// <summary>用户填写的 IO 映射骨架（只含注释模板，不直接引用任何实际 IO）</summary>
        private static string BuildStationIoMapScl(SubDeviceConfig sub)
        {
            string db = TiaFolderLayout.IoDbName(sub);
            var sb = new StringBuilder();

            sb.AppendLine($"FUNCTION \"{TiaFolderLayout.MapInFcName(sub)}\" : Void");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine("BEGIN");
            sb.AppendLine("   // =============================================================================");
            sb.AppendLine($"   // [{sub.Name}] 输入映射：现场实际输入  →  隔离映射块 \"{db}\"");
            sb.AppendLine($"   // 框架中所有设备逻辑只读写 \"{db}\"，不直接访问任何实际 IO。");
            sb.AppendLine("   // 现场接线确定后，取消注释并把右侧「实际输入」替换为实际变量或地址即可。");
            sb.AppendLine("   // 本块在重新生成时会保留，不会覆盖您填写的映射。");
            sb.AppendLine("   // =============================================================================");
            bool anyIn = false;
            foreach (var act in sub.Actuators)
            {
                var pts = act.DiPoints.Concat(act.AiPoints).ToList();
                if (pts.Count == 0) continue;
                anyIn = true;
                sb.AppendLine($"   // ---- {act.Name} ({act.SymbolName}) ----");
                foreach (var pt in pts)
                    sb.AppendLine($"   // {TiaFolderLayout.AccessPath(sub, pt)} := \"实际输入\";   // {pt.Comment}");
            }
            if (!anyIn) sb.AppendLine("   // 本工位模块暂无输入信号");
            sb.AppendLine("END_FUNCTION");
            sb.AppendLine();

            sb.AppendLine($"FUNCTION \"{TiaFolderLayout.MapOutFcName(sub)}\" : Void");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine("BEGIN");
            sb.AppendLine("   // =============================================================================");
            sb.AppendLine($"   // [{sub.Name}] 输出映射：隔离映射块 \"{db}\"  →  现场实际输出");
            sb.AppendLine("   // 取消注释并把左侧「实际输出」替换为实际变量或地址即可。");
            sb.AppendLine("   // =============================================================================");
            bool anyOut = false;
            foreach (var act in sub.Actuators)
            {
                var pts = act.DoPoints.Concat(act.AoPoints).ToList();
                if (pts.Count == 0) continue;
                anyOut = true;
                sb.AppendLine($"   // ---- {act.Name} ({act.SymbolName}) ----");
                foreach (var pt in pts)
                    sb.AppendLine($"   // \"实际输出\" := {TiaFolderLayout.AccessPath(sub, pt)};   // {pt.Comment}");
            }
            if (!anyOut) sb.AppendLine("   // 本工位模块暂无输出信号");
            sb.AppendLine("END_FUNCTION");
            return sb.ToString();
        }

        private static string BuildSubDeviceActuatorsScl(SubDeviceConfig sub, IDictionary<string, ActuatorTemplate> templates)
        {
            string prefix = TiaFolderLayout.Prefix(sub);
            var sb = new StringBuilder();
            sb.Append(Header($"工位模块设备驱动块 FB_{prefix}_Devices | {sub.Name} | 仅访问本模块 {TiaFolderLayout.IoDbName(sub)} / {TiaFolderLayout.HmiDbName(sub)}"));
            sb.AppendLine($"FUNCTION_BLOCK \"FB_{prefix}_Devices\"");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine(@"   VAR_INPUT 
      i_autoMode : Bool;      // 自动模式
      i_manualMode : Bool;    // 手动模式
      i_reset : Bool;         // 故障复位
      i_eStopOk : Bool;       // 急停正常
   END_VAR
   VAR_OUTPUT 
      o_stationError : Bool;  // 本工位综合故障
   END_VAR
   VAR ");

            foreach (var act in sub.Actuators)
            {
                if (!string.IsNullOrWhiteSpace(act.TemplateId) &&
                    templates.TryGetValue(act.TemplateId, out var tpl) &&
                    !string.IsNullOrWhiteSpace(tpl.FbName))
                {
                    sb.AppendLine($"      inst{QuickIoAllocator.SanitizeIdentifier(act.SymbolName)} : \"{tpl.FbName}\";   // {act.Name}");
                }
            }

            sb.AppendLine(@"   END_VAR
BEGIN
   REGION 00_初始化故障汇总
      #o_stationError := FALSE;
   END_REGION
");

            int idx = 1;
            foreach (var act in sub.Actuators)
            {
                string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                sb.AppendLine($"   REGION {idx:D2}_{act.Name}");
                if (string.IsNullOrWhiteSpace(act.TemplateId) || !templates.TryGetValue(act.TemplateId, out var tpl) || string.IsNullOrWhiteSpace(tpl.FbName))
                {
                    sb.AppendLine($"      // [{act.Name}] 未绑定标准功能块，仅在 {TiaFolderLayout.IoDbName(sub)} 中生成映射信号");
                }
                else
                {
                    var callLines = BuildPinAssignmentExpressions(prefix, act, tpl);
                    sb.AppendLine($"      #inst{sym}(");
                    for (int i = 0; i < callLines.Count; i++)
                        sb.AppendLine($"         {callLines[i]}{(i < callLines.Count - 1 ? "," : "")}");
                    sb.AppendLine("      );");
                    if (!string.IsNullOrWhiteSpace(tpl.UdtName) && !string.IsNullOrWhiteSpace(tpl.ErrorStatusField))
                        sb.AppendLine($"      #o_stationError := #o_stationError OR \"DB_HMI_{prefix}\".{sym}.{tpl.ErrorStatusField};");
                }
                sb.AppendLine("   END_REGION");
                sb.AppendLine();
                idx++;
            }

            sb.AppendLine("END_FUNCTION_BLOCK");
            return sb.ToString();
        }

        public static List<string> BuildPinAssignmentExpressions(string stationPrefix, ActuatorConfig act, ActuatorTemplate tpl)
        {
            return ResolvePinArguments(stationPrefix, act, tpl)
                .Select(item => $"{item.PinName} {(item.Section == FbPinSection.Output ? "=>" : ":=")} {item.ArgumentExpr}")
                .ToList();
        }

        public class ResolvedPinArg
        {
            public string PinName { get; set; } = string.Empty;
            public FbPinSection Section { get; set; }
            public string DataType { get; set; } = "Bool";
            public string ArgumentExpr { get; set; } = string.Empty;
        }

        /// <summary>
        /// 解析模板引脚实参：IO 槽位一律连接到本工位隔离映射块 "DB_IO_StXX".DigIn/DigOut/AnaIn/AnaOut.字段
        /// </summary>
        public static List<ResolvedPinArg> ResolvePinArguments(string stationPrefix, ActuatorConfig act, ActuatorTemplate tpl)
        {
            var list = new List<ResolvedPinArg>();
            if (tpl.PinMappings == null) return list;

            string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
            string ioDb = $"DB_IO_{stationPrefix}";
            var allPoints = act.DiPoints.Concat(act.DoPoints).Concat(act.AiPoints).Concat(act.AoPoints).ToList();

            foreach (var pm in tpl.PinMappings)
            {
                string expr = null;
                switch (pm.BindKind)
                {
                    case PinBindKind.SystemSignal:
                        switch ((pm.SourceKey ?? "").ToLowerInvariant())
                        {
                            case "automode": expr = "#i_autoMode"; break;
                            case "manualmode": expr = "#i_manualMode"; break;
                            case "reset": expr = "#i_reset"; break;
                            case "estopok": expr = "#i_eStopOk"; break;
                            default: expr = "TRUE"; break;
                        }
                        break;

                    case PinBindKind.IoSlot:
                        var matched = allPoints.FirstOrDefault(p => string.Equals(p.Role, pm.SourceKey, StringComparison.OrdinalIgnoreCase));
                        if (matched != null)
                            expr = $"\"{ioDb}\".{TiaFolderLayout.SectionName(matched.Direction)}.{QuickIoAllocator.SanitizeIdentifier(matched.FieldName)}";
                        else if (pm.Section != FbPinSection.Output)
                            expr = TemplateRepository.GetDefaultLiteralForType(pm.DataType);
                        break;

                    case PinBindKind.IoScaleLimit:
                        var parts = (pm.SourceKey ?? "").Split(':');
                        bool isMax = parts.Length > 1 && parts[1].Equals("Max", StringComparison.OrdinalIgnoreCase);
                        var scalePt = allPoints.FirstOrDefault(p => string.Equals(p.Role, parts[0], StringComparison.OrdinalIgnoreCase))
                                      ?? act.AiPoints.FirstOrDefault() ?? act.AoPoints.FirstOrDefault();
                        double val = scalePt != null ? (isMax ? scalePt.ScaleMax : scalePt.ScaleMin) : (isMax ? 100.0 : 0.0);
                        expr = val.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture);
                        break;

                    case PinBindKind.HmiStruct:
                        if (!string.IsNullOrWhiteSpace(tpl.UdtName))
                            expr = $"\"DB_HMI_{stationPrefix}\".{sym}";
                        break;

                    case PinBindKind.Constant:
                        if (act.Parameters != null && act.Parameters.TryGetValue(pm.PinName, out string customVal) && !string.IsNullOrWhiteSpace(customVal))
                            expr = customVal;
                        else
                            expr = string.IsNullOrWhiteSpace(pm.SourceKey) ? TemplateRepository.GetDefaultLiteralForType(pm.DataType) : pm.SourceKey;
                        break;
                }

                if (!string.IsNullOrWhiteSpace(expr))
                {
                    list.Add(new ResolvedPinArg { PinName = pm.PinName, Section = pm.Section, DataType = pm.DataType, ArgumentExpr = expr });
                }
            }

            return list;
        }

        private static string BuildSubDeviceSequenceScl(SubDeviceConfig sub, IDictionary<string, ActuatorTemplate> templates)
        {
            string prefix = TiaFolderLayout.Prefix(sub);
            var sb = new StringBuilder();
            sb.Append(Header($"工位模块工艺步序块 FB_{prefix}_Sequence | {sub.Name} | 用户微调区 (重新生成时保留)"));
            sb.AppendLine($"FUNCTION_BLOCK \"FB_{prefix}_Sequence\"");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine(@"   VAR_INPUT 
      i_autoMode : Bool;
      i_start : Bool;
      i_stop : Bool;
      i_reset : Bool;
      i_stationError : Bool;
   END_VAR
   VAR_OUTPUT 
      o_stepNumber : Int;
      o_running : Bool;
   END_VAR
   VAR 
      statStep : Int := 0;
      instStepTimer {InstructionName := 'TON_TIME'; LibVersion := '1.0'} : TON_TIME;
   END_VAR
BEGIN
   REGION 01_故障或退出自动时复位步序
      IF NOT #i_autoMode OR #i_stationError THEN
         #statStep := 0;
         #o_running := FALSE;
      END_IF;
   END_REGION

   REGION 02_工艺步序状态机
      CASE #statStep OF
         0: // 待机
            #o_running := FALSE;
            IF #i_autoMode AND #i_start AND NOT #i_stationError THEN
               #statStep := 10;
            END_IF;

         10: // 示例步");

            var firstAct = sub.Actuators.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a.TemplateId) && templates.ContainsKey(a.TemplateId));
            if (firstAct != null)
            {
                string sym = QuickIoAllocator.SanitizeIdentifier(firstAct.SymbolName);
                sb.AppendLine($"            // 例: \"DB_HMI_{prefix}\".{sym}.cmdAutoWork := TRUE;   // 操作 [{firstAct.Name}]");
            }

            sb.AppendLine(@"            #o_running := TRUE;
            IF #i_stop THEN
               #statStep := 0;
            END_IF;

         20:
            IF #i_stop THEN
               #statStep := 0;
            ELSE
               #statStep := 10;
            END_IF;

         ELSE
            #statStep := 0;
      END_CASE;

      #o_stepNumber := #statStep;
   END_REGION
END_FUNCTION_BLOCK");
            return sb.ToString();
        }

        private static string BuildCommunicationScl(PlcProjectConfig project)
        {
            var sb = new StringBuilder();
            sb.Append(Header("通信驱动: DB_CommData + RS485 Modbus RTU 轮询 (MODE:=4) + 网口 Modbus TCP"));

            var rs485Acts = project.SubDevices.SelectMany(s => s.Actuators.Where(a => a.UseRs485).Select(a => (Sub: s, Act: a))).ToList();
            var ethActs = project.SubDevices.SelectMany(s => s.Actuators.Where(a => a.UseEthernet).Select(a => (Sub: s, Act: a))).ToList();
            var port = project.Rs485Ports.FirstOrDefault() ?? new Rs485PortConfig();
            int jobUpper = Math.Max(0, rs485Acts.Count - 1);

            // ---- DB_CommData ----
            sb.AppendLine(@"DATA_BLOCK ""DB_CommData""
{ S7_Optimized_Access := 'FALSE' }
VERSION : 0.1
NON_RETAIN
   VAR ");
            sb.AppendLine($"      rs485Jobs : Array[0..{jobUpper}] of \"typeModbusJob\";   // RS485 从站轮询队列");
            foreach (var item in ethActs)
            {
                string field = $"{TiaFolderLayout.Prefix(item.Sub)}_{QuickIoAllocator.SanitizeIdentifier(item.Act.SymbolName)}_EthBuf";
                int len = Math.Max(2, item.Act.Ethernet.DataLength);
                sb.AppendLine($"      {field} : Array[0..{len - 1}] of Word;   // {item.Sub.Name}-{item.Act.Name} ({item.Act.Ethernet.RemoteIp})");
            }
            sb.AppendLine("   END_VAR");
            sb.AppendLine("BEGIN");
            for (int i = 0; i < rs485Acts.Count; i++)
            {
                var r = rs485Acts[i].Act.Rs485;
                sb.AppendLine($"   rs485Jobs[{i}].enable := TRUE;");
                sb.AppendLine($"   rs485Jobs[{i}].slaveAddr := {r.SlaveAddress};");
                sb.AppendLine($"   rs485Jobs[{i}].mode := {r.Mode};");
                sb.AppendLine($"   rs485Jobs[{i}].dataAddr := {r.DataAddress};");
                sb.AppendLine($"   rs485Jobs[{i}].dataLen := {Math.Min(16, Math.Max(1, r.DataLength))};");
            }
            sb.AppendLine("END_DATA_BLOCK");
            sb.AppendLine();

            // ---- FB_Comm_RS485 ----
            sb.AppendLine(@"FUNCTION_BLOCK ""FB_Comm_RS485""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_INPUT 
      i_firstScan : Bool;
   END_VAR
   VAR_OUTPUT 
      o_portReady : Bool;
      o_activeIdx : Int;
   END_VAR
   VAR 
      statState : Int := 0;
      statJobIdx : Int := 0;
      statReq : Bool := FALSE;
      statInitReq : Bool := FALSE;
      statLoadDone : Bool;
      statLoadErr : Bool;
      statLoadStatus : Word;
      statMasterDone : Bool;
      statMasterBusy : Bool;
      statMasterErr : Bool;
      statMasterStatus : Word;
      instCommLoad {InstructionName := 'Modbus_Comm_Load'; LibVersion := '3.0'} : Modbus_Comm_Load;
      instModbusMaster {InstructionName := 'Modbus_Master'; LibVersion := '2.4'} : Modbus_Master;
      instWatchdog {InstructionName := 'TON_TIME'; LibVersion := '1.0'} : TON_TIME;
   END_VAR
BEGIN");

            if (rs485Acts.Count == 0)
            {
                sb.AppendLine("   // 当前 PLC 未勾选任何 485 设备，本块待命");
                sb.AppendLine("   #o_portReady := FALSE;");
                sb.AppendLine("   #o_activeIdx := 0;");
            }
            else
            {
                sb.AppendLine($@"   REGION 01_RS485两线制半双工初始化 (MODE := 4)
      IF #i_firstScan THEN
         #statState := 0;
         #o_portReady := FALSE;
      END_IF;

      #instCommLoad.MODE := 4;
      #statInitReq := (#statState = 0);

      #instCommLoad(
         REQ       := #statInitReq,
         ""PORT""    := {port.HwIdentifier},
         BAUD      := {port.BaudRate},
         PARITY    := {port.Parity},
         MB_DB     := #instModbusMaster.MB_DB,
         DONE      => #statLoadDone,
         ERROR     => #statLoadErr,
         STATUS    => #statLoadStatus
      );

      IF #statState = 0 AND #statLoadDone THEN
         #o_portReady := TRUE;
         #statState := 10;
      END_IF;
   END_REGION

   REGION 02_多从站队列轮询 ({rs485Acts.Count} 个从站)
      CASE #statState OF
         10:
            #statReq := FALSE;
            IF ""DB_CommData"".rs485Jobs[#statJobIdx].enable THEN
               #statReq := TRUE;
               #statState := 20;
            ELSE
               #statJobIdx := (#statJobIdx + 1) MOD {rs485Acts.Count};
            END_IF;

         20:
            IF #statMasterDone THEN
               ""DB_CommData"".rs485Jobs[#statJobIdx].doneCount := ""DB_CommData"".rs485Jobs[#statJobIdx].doneCount + 1;
               #statReq := FALSE;
               #statState := 30;
            ELSIF #statMasterErr OR #instWatchdog.Q THEN
               ""DB_CommData"".rs485Jobs[#statJobIdx].errCount := ""DB_CommData"".rs485Jobs[#statJobIdx].errCount + 1;
               ""DB_CommData"".rs485Jobs[#statJobIdx].lastError := #statMasterStatus;
               #statReq := FALSE;
               #statState := 30;
            END_IF;

         30:
            #statJobIdx := (#statJobIdx + 1) MOD {rs485Acts.Count};
            #statState := 10;
      END_CASE;

      #instWatchdog(IN := (#statState = 20), PT := T#1S);

      #instModbusMaster(
         REQ       := #statReq,
         MB_ADDR   := ""DB_CommData"".rs485Jobs[#statJobIdx].slaveAddr,
         MODE      := ""DB_CommData"".rs485Jobs[#statJobIdx].mode,
         DATA_ADDR := ""DB_CommData"".rs485Jobs[#statJobIdx].dataAddr,
         DATA_LEN  := ""DB_CommData"".rs485Jobs[#statJobIdx].dataLen,
         DATA_PTR  := ""DB_CommData"".rs485Jobs[#statJobIdx].rxTxBuffer,
         DONE      => #statMasterDone,
         BUSY      => #statMasterBusy,
         ERROR     => #statMasterErr,
         STATUS    => #statMasterStatus
      );

      #o_activeIdx := #statJobIdx;
   END_REGION");
            }
            sb.AppendLine("END_FUNCTION_BLOCK");
            sb.AppendLine();

            // ---- FB_Comm_Ethernet ----
            sb.AppendLine(@"FUNCTION_BLOCK ""FB_Comm_Ethernet""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR ");
            for (int i = 0; i < ethActs.Count; i++)
            {
                var item = ethActs[i];
                sb.AppendLine($"      instMbClient_{i + 1} {{InstructionName := 'MB_CLIENT'; LibVersion := '6.0'}} : MB_CLIENT;   // {item.Sub.Name}-{item.Act.Name}");
                sb.AppendLine($"      statConn_{i + 1} {{InstructionName := 'TCON_IP_v4'; LibVersion := '1.0'}} : TCON_IP_v4;");
                sb.AppendLine($"      statDone_{i + 1} : Bool;");
                sb.AppendLine($"      statBusy_{i + 1} : Bool;");
                sb.AppendLine($"      statErr_{i + 1} : Bool;");
                sb.AppendLine($"      statStatus_{i + 1} : Word;");
            }
            sb.AppendLine("   END_VAR");
            sb.AppendLine("BEGIN");
            if (ethActs.Count == 0)
            {
                sb.AppendLine("   // 当前 PLC 未勾选任何网口设备");
            }
            else
            {
                for (int i = 0; i < ethActs.Count; i++)
                {
                    var item = ethActs[i];
                    var eth = item.Act.Ethernet;
                    var ip = ParseIpv4Octets(eth.RemoteIp);
                    string buf = $"{TiaFolderLayout.Prefix(item.Sub)}_{QuickIoAllocator.SanitizeIdentifier(item.Act.SymbolName)}_EthBuf";
                    int connId = eth.ConnectionId > 0 ? eth.ConnectionId : (i + 1);
                    int n = i + 1;
                    sb.AppendLine($@"   REGION 网口节点{n}_{item.Act.Name} ({eth.RemoteIp})
      #statConn_{n}.InterfaceId := 64;
      #statConn_{n}.ID := {connId};
      #statConn_{n}.ConnectionType := 11;
      #statConn_{n}.ActiveEstablished := TRUE;
      #statConn_{n}.RemoteAddress.ADDR[1] := {ip[0]};
      #statConn_{n}.RemoteAddress.ADDR[2] := {ip[1]};
      #statConn_{n}.RemoteAddress.ADDR[3] := {ip[2]};
      #statConn_{n}.RemoteAddress.ADDR[4] := {ip[3]};
      #statConn_{n}.RemotePort := {eth.RemotePort};

      #instMbClient_{n}.MB_Unit_ID := {eth.UnitId};
      #instMbClient_{n}(
         REQ          := #i_enable AND NOT #statBusy_{n},
         DISCONNECT   := NOT #i_enable,
         MB_MODE      := {eth.MbMode},
         MB_DATA_ADDR := {eth.DataAddress},
         MB_DATA_LEN  := {Math.Max(1, eth.DataLength)},
         MB_DATA_PTR  := ""DB_CommData"".{buf},
         CONNECT      := #statConn_{n},
         DONE         => #statDone_{n},
         BUSY         => #statBusy_{n},
         ERROR        => #statErr_{n},
         STATUS       => #statStatus_{n}
      );
   END_REGION
");
                }
            }
            sb.AppendLine("END_FUNCTION_BLOCK");
            sb.AppendLine();
            sb.AppendLine(@"DATA_BLOCK ""DB_Inst_CommRs485""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
NON_RETAIN
""FB_Comm_RS485""
BEGIN
END_DATA_BLOCK

DATA_BLOCK ""DB_Inst_CommEthernet""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
NON_RETAIN
""FB_Comm_Ethernet""
BEGIN
END_DATA_BLOCK");
            return sb.ToString();
        }

        private static string BuildSysModeScl()
        {
            var sb = new StringBuilder();
            sb.Append(Header("系统模式: DB_Sys + FB_SysModeManager + 单背景 DB_Inst_SysMode"));
            sb.AppendLine(@"DATA_BLOCK ""DB_Sys""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
NON_RETAIN
   VAR 
      sys : ""typeSysCtrl"";
   END_VAR
BEGIN
   sys.cmdManualMode := TRUE;
   sys.eStopOk := TRUE;
END_DATA_BLOCK

FUNCTION_BLOCK ""FB_SysModeManager""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_IN_OUT 
      iq_sys : ""typeSysCtrl"";
   END_VAR
BEGIN
   REGION 00_首次扫描标志 (DB_Sys 为 NON_RETAIN, CPU 每次启动 initDone 复位为 FALSE)
      #iq_sys.firstScan := NOT #iq_sys.initDone;
      #iq_sys.initDone := TRUE;
   END_REGION

   REGION 01_急停联锁与手自动切换
      IF NOT #iq_sys.eStopOk THEN
         #iq_sys.inAutoMode := FALSE;
         #iq_sys.inManualMode := FALSE;
      ELSE
         IF #iq_sys.cmdAutoMode AND NOT #iq_sys.globalError THEN
            #iq_sys.inAutoMode := TRUE;
            #iq_sys.inManualMode := FALSE;
         ELSIF #iq_sys.cmdManualMode OR #iq_sys.cmdStop THEN
            #iq_sys.inAutoMode := FALSE;
            #iq_sys.inManualMode := TRUE;
         END_IF;
      END_IF;
   END_REGION
END_FUNCTION_BLOCK

DATA_BLOCK ""DB_Inst_SysMode""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
NON_RETAIN
""FB_SysModeManager""
BEGIN
END_DATA_BLOCK");
            return sb.ToString();
        }

        /// <summary>
        /// 为每个工位模块在各自文件夹内生成标准西门子单背景数据块（Instance DB），实现工位彻底隔离与复用
        /// </summary>
        private static string BuildStationInstanceDbsScl(SubDeviceConfig sub)
        {
            string p = TiaFolderLayout.Prefix(sub);
            var sb = new StringBuilder();
            sb.Append(Header($"工位模块单背景数据块 (Instance DB) | {sub.Name}"));
            sb.AppendLine($@"DATA_BLOCK ""{TiaFolderLayout.DevicesInstDbName(sub)}""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
NON_RETAIN
""FB_{p}_Devices""
BEGIN
END_DATA_BLOCK");

            if (sub.GenerateSequenceBlock)
            {
                sb.AppendLine();
                sb.AppendLine($@"DATA_BLOCK ""{TiaFolderLayout.SequenceInstDbName(sub)}""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
NON_RETAIN
""FB_{p}_Sequence""
BEGIN
END_DATA_BLOCK");
            }
            return sb.ToString();
        }

        private static string BuildOb1Scl(PlcProjectConfig project)
        {
            var sb = new StringBuilder();
            sb.Append(Header("主循环 OB1_Main | 调用顺序: 输入映射 → 模式 → 工位模块 → 通信 → 输出映射"));
            sb.AppendLine(@"ORGANIZATION_BLOCK ""OB1_Main""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_TEMP 
      tempGlobalErr : Bool;
      tempStErr : Bool;
   END_VAR
BEGIN
   REGION 01_各工位模块输入映射 (02_IO映射_用户填写)");
            foreach (var sub in project.SubDevices)
                sb.AppendLine($"      \"{TiaFolderLayout.MapInFcName(sub)}\"();");
            sb.AppendLine(@"   END_REGION

   REGION 02_系统模式与首次扫描
      ""DB_Inst_SysMode""(iq_sys := ""DB_Sys"".sys);
      #tempGlobalErr := FALSE;
   END_REGION

   REGION 03_工位模块");
            foreach (var sub in project.SubDevices)
            {
                string devInstDb = TiaFolderLayout.DevicesInstDbName(sub);
                string seqInstDb = TiaFolderLayout.SequenceInstDbName(sub);
                if (sub.GenerateSequenceBlock)
                {
                    sb.AppendLine($@"      ""{seqInstDb}""(
         i_autoMode     := ""DB_Sys"".sys.inAutoMode,
         i_start        := ""DB_Sys"".sys.cmdStart,
         i_stop         := ""DB_Sys"".sys.cmdStop,
         i_reset        := ""DB_Sys"".sys.cmdReset,
         i_stationError := ""{devInstDb}"".o_stationError
      );");
                }
                sb.AppendLine($@"      ""{devInstDb}""(
         i_autoMode     := ""DB_Sys"".sys.inAutoMode,
         i_manualMode   := ""DB_Sys"".sys.inManualMode,
         i_reset        := ""DB_Sys"".sys.cmdReset,
         i_eStopOk      := ""DB_Sys"".sys.eStopOk,
         o_stationError => #tempStErr
      );
      #tempGlobalErr := #tempGlobalErr OR #tempStErr;
");
            }
            sb.AppendLine(@"      ""DB_Sys"".sys.globalError := #tempGlobalErr;
   END_REGION

   REGION 04_通信驱动
      ""DB_Inst_CommRs485""(i_firstScan := ""DB_Sys"".sys.firstScan);
      ""DB_Inst_CommEthernet""(i_enable := TRUE);
   END_REGION

   REGION 05_各工位模块输出映射 (02_IO映射_用户填写)");
            foreach (var sub in project.SubDevices)
                sb.AppendLine($"      \"{TiaFolderLayout.MapOutFcName(sub)}\"();");
            sb.AppendLine(@"   END_REGION
END_ORGANIZATION_BLOCK");
            return sb.ToString();
        }

        private static int[] ParseIpv4Octets(string ip)
        {
            var res = new[] { 192, 168, 0, 50 };
            if (string.IsNullOrWhiteSpace(ip)) return res;
            var parts = ip.Trim().Split('.');
            if (parts.Length != 4) return res;
            for (int i = 0; i < 4; i++)
                if (int.TryParse(parts[i], out int b) && b >= 0 && b <= 255) res[i] = b;
            return res;
        }
    }
}
