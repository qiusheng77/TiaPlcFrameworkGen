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

        public static int CentralDbNumber(PlcProjectConfig plc)
            => plc.HmiDbBaseNumber > 0 ? plc.HmiDbBaseNumber : 100;

        public static int CommDbNumber(PlcProjectConfig plc)
            => CentralDbNumber(plc) + 100;

        public static int HmiDbNumber(PlcProjectConfig plc, SubDeviceConfig sub)
            => CentralDbNumber(plc) + plc.SubDevices.IndexOf(sub) + 1;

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

        /// <summary>需在博途中固定编号的块（OB1 主循环 + 集中总控 DB100 + 通讯缓冲 DB200 + 各工位独立 HMI DB101+）</summary>
        public static Dictionary<string, int> BuildBlockNumberMap(PlcProjectConfig plc)
        {
            var map = new Dictionary<string, int>
            {
                ["OB1_Main"] = 1,
                ["DB_CentralCtrl"] = CentralDbNumber(plc),
                ["DB_CommData"] = CommDbNumber(plc)
            };
            foreach (var sub in plc.SubDevices)
                map[HmiDbName(sub)] = HmiDbNumber(plc, sub);
            return map;
        }

        /// <summary>生成博途项目树文件夹分层预览</summary>
        public static string BuildTreePreview(PlcProjectConfig plc, IDictionary<string, ActuatorTemplate> templates)
        {
            var used = GetUsedTemplates(plc, templates);
            var comm = plc.CommSuite ?? new PlcCommSuiteConfig();
            var enabledProtocols = comm.GetEnabledProtocolLabels(plc);

            var sb = new StringBuilder();
            sb.AppendLine($"{plc.ProjectName}  [{plc.CpuModel.Split('(')[0].Trim()}]");
            sb.AppendLine("├─ 程序块");
            sb.AppendLine($"│  ├─ {BlkSystem}");
            sb.AppendLine("│  │  ├─ OB1_Main (6步极简主调度)");
            sb.AppendLine($"│  │  ├─ DB_CentralCtrl [DB{CentralDbNumber(plc)}] 集中报警/手动/自动");
            sb.AppendLine("│  │  ├─ FC_Central_PreSync / FC_Central_PostSync");
            sb.AppendLine("│  │  └─ FB_SysModeManager / DB_Inst_SysMode / DB_Sys");
            sb.AppendLine($"│  ├─ {BlkStdLib}");
            if (used.Count == 0) sb.AppendLine("│  │  └─ (按需生成标准块)");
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
                sb.AppendLine($"│  │  {bar}├─ {HmiDbName(s)} [DB{HmiDbNumber(plc, s)}] 独立非优化控制块");
                sb.AppendLine($"│  │  {bar}├─ FB_{Prefix(s)}_Devices / {DevicesInstDbName(s)} ({s.Actuators.Count} 台)");
                sb.AppendLine($"│  │  {bar}└─ FB_{Prefix(s)}_Sequence / {SequenceInstDbName(s)}");
            }
            sb.AppendLine($"│  └─ {BlkComm}");
            sb.AppendLine($"│     ├─ DB_CommData [DB{CommDbNumber(plc)}] 通讯缓冲");
            sb.AppendLine($"│     ├─ FB_Comm_Manager / DB_Inst_CommMgr (统一调度入口)");
            sb.AppendLine($"│     └─ 协议: {(enabledProtocols.Count == 0 ? "待按需勾选" : string.Join(" · ", enabledProtocols))}");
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
            files.Add(TiaFolderLayout.Make("系统·集中报警与手自动总控", "55_CentralCtrl.scl", TiaFolderLayout.BlkSystem, false, false, BuildCentralCtrlScl(project, templates)));
            files.Add(TiaFolderLayout.Make("系统·主循环 OB1", "95_OB1_Main.scl", TiaFolderLayout.BlkSystem, false, false, BuildOb1Scl(project)));

            return files;
        }

        private static string Header(string title)
        {
            return "// =============================================================================\r\n" +
                   $"// {title}\r\n" +
                   $"// 由 {AppBranding.ProductName} {AppBranding.Version} 自动生成 | {AppBranding.SupportTag}\r\n" +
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
            var comm = project.CommSuite ?? new PlcCommSuiteConfig();
            var rs485Acts = project.SubDevices.SelectMany(s => s.Actuators.Where(a => a.UseRs485).Select(a => (Sub: s, Act: a))).ToList();
            var ethActs = project.SubDevices.SelectMany(s => s.Actuators.Where(a => a.UseEthernet).Select(a => (Sub: s, Act: a))).ToList();
            var port = project.Rs485Ports.FirstOrDefault() ?? new Rs485PortConfig();

            bool useRtuMaster = comm.EnableModbusRtuMaster || rs485Acts.Count > 0;
            bool useRtuSlave = comm.EnableModbusRtuSlave;
            bool useTcpClient = comm.EnableModbusTcpClient || ethActs.Count > 0;
            bool useTcpServer = comm.EnableModbusTcpServer;
            bool useS7 = comm.EnableS7PutGet;
            bool useSocket = comm.EnableTcpSocket;
            bool usePtp = comm.EnableSerialPtp;
            bool usePn = comm.EnableProfinetIo;
            int commDbNum = TiaFolderLayout.CommDbNumber(project);

            var enabledNames = comm.GetEnabledProtocolLabels(project);
            sb.Append(Header($"通信驱动汇总 [DB_CommData=DB{commDbNum}] | 启用协议: {(enabledNames.Count == 0 ? "基础框架待命" : string.Join(" / ", enabledNames))}"));

            // ---- DB_CommData（非优化固定 DB200，供全部协议与 S7 PUT/GET 指针访问）----
            sb.AppendLine(@"DATA_BLOCK ""DB_CommData""
{ S7_Optimized_Access := 'FALSE' }
VERSION : 0.1
NON_RETAIN
   VAR ");
            bool anyField = false;
            if (useS7)
            {
                int s7Bytes = Math.Max(4, Math.Min(64, comm.S7ExchangeBytes));
                sb.AppendLine($"      s7PutBuf : Array[0..{s7Bytes - 1}] of Byte;   // S7 PUT 发送缓冲 (偏移 DB{commDbNum}.DBX0.0)");
                sb.AppendLine($"      s7GetBuf : Array[0..{s7Bytes - 1}] of Byte;   // S7 GET 接收缓冲 (偏移 DB{commDbNum}.DBX{s7Bytes}.0)");
                anyField = true;
            }
            if (useRtuMaster)
            {
                int jobUpper = Math.Max(0, rs485Acts.Count - 1);
                sb.AppendLine($"      rs485Jobs : Array[0..{jobUpper}] of \"typeModbusJob\";   // RS485 Modbus RTU 主站轮询队列");
                anyField = true;
            }
            if (useRtuSlave)
            {
                sb.AppendLine("      rtuSlaveHoldReg : Array[0..31] of Word;   // RS485 Modbus RTU 从站保持寄存器区 (40001..40032)");
                anyField = true;
            }
            if (useTcpClient)
            {
                if (ethActs.Count > 0)
                {
                    foreach (var item in ethActs)
                    {
                        string field = $"{TiaFolderLayout.Prefix(item.Sub)}_{QuickIoAllocator.SanitizeIdentifier(item.Act.SymbolName)}_EthBuf";
                        int len = Math.Max(2, item.Act.Ethernet.DataLength);
                        sb.AppendLine($"      {field} : Array[0..{len - 1}] of Word;   // {item.Sub.Name}-{item.Act.Name} ({item.Act.Ethernet.RemoteIp})");
                    }
                }
                else
                {
                    sb.AppendLine("      defaultTcpClientBuf : Array[0..7] of Word;   // Modbus TCP 客户端默认缓冲");
                }
                anyField = true;
            }
            if (useTcpServer)
            {
                sb.AppendLine("      tcpServerHoldReg : Array[0..63] of Word;   // Modbus TCP 服务器保持寄存器区 (40001..40064)");
                anyField = true;
            }
            if (useSocket)
            {
                sb.AppendLine("      socketSendReq : Bool;                      // TCP Socket 发送触发");
                sb.AppendLine("      socketSendLen : UDInt := 16;               // TCP Socket 发送字节数");
                sb.AppendLine("      socketSendBuf : Array[0..63] of Byte;      // TCP Socket 发送缓冲");
                sb.AppendLine("      socketRecvBuf : Array[0..63] of Byte;      // TCP Socket 接收缓冲");
                anyField = true;
            }
            if (usePtp)
            {
                sb.AppendLine("      ptpSendReq : Bool;                         // 自由口串口发送触发");
                sb.AppendLine("      ptpSendLen : UInt := 8;                    // 自由口串口发送字节数");
                sb.AppendLine("      ptpSendBuf : Array[0..63] of Byte;         // 自由口串口发送缓冲");
                sb.AppendLine("      ptpRecvBuf : Array[0..63] of Byte;         // 自由口串口接收缓冲");
                anyField = true;
            }
            if (usePn)
            {
                sb.AppendLine($"      pnTxBuf : Array[0..31] of Byte;            // PROFINET IO ({comm.ProfinetPartnerName}) 发送数据区");
                sb.AppendLine($"      pnRxBuf : Array[0..31] of Byte;            // PROFINET IO ({comm.ProfinetPartnerName}) 接收数据区");
                anyField = true;
            }
            if (!anyField)
                sb.AppendLine("      reserved : Word;   // 预留通讯缓冲字");

            sb.AppendLine("   END_VAR");
            sb.AppendLine("BEGIN");
            if (useRtuMaster && rs485Acts.Count > 0)
            {
                for (int i = 0; i < rs485Acts.Count; i++)
                {
                    var r = rs485Acts[i].Act.Rs485;
                    sb.AppendLine($"   rs485Jobs[{i}].enable := TRUE;");
                    sb.AppendLine($"   rs485Jobs[{i}].slaveAddr := {r.SlaveAddress};");
                    sb.AppendLine($"   rs485Jobs[{i}].mode := {r.Mode};");
                    sb.AppendLine($"   rs485Jobs[{i}].dataAddr := {r.DataAddress};");
                    sb.AppendLine($"   rs485Jobs[{i}].dataLen := {Math.Min(16, Math.Max(1, r.DataLength))};");
                }
            }
            sb.AppendLine("END_DATA_BLOCK");
            sb.AppendLine();

            // 1. RS485 Modbus RTU 主站
            if (useRtuMaster)
            {
                int jobCount = Math.Max(1, rs485Acts.Count);
                sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_RS485""
{{ S7_Optimized_Access := 'TRUE' }}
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
      instCommLoad {{InstructionName := 'Modbus_Comm_Load'; LibVersion := '3.0'}} : Modbus_Comm_Load;
      instModbusMaster {{InstructionName := 'Modbus_Master'; LibVersion := '2.4'}} : Modbus_Master;
      instWatchdog {{InstructionName := 'TON_TIME'; LibVersion := '1.0'}} : TON_TIME;
   END_VAR
BEGIN
   REGION 01_RS485两线制半双工初始化 (MODE := 4)
      IF #i_firstScan THEN
         #statState := 0;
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
         #statState := 10;
      END_IF;
   END_REGION

   REGION 02_多从站队列轮询 ({jobCount} 个从站)
      CASE #statState OF
         10:
            #statReq := FALSE;
            IF ""DB_CommData"".rs485Jobs[#statJobIdx].enable THEN
               #statReq := TRUE;
               #statState := 20;
            ELSE
               #statJobIdx := (#statJobIdx + 1) MOD {jobCount};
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
            #statJobIdx := (#statJobIdx + 1) MOD {jobCount};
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

      #o_portReady := (#statState >= 10);
      #o_activeIdx := #statJobIdx;
   END_REGION
END_FUNCTION_BLOCK
");
            }

            // 2. RS485 Modbus RTU 从站
            if (useRtuSlave)
            {
                sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_ModbusRtuSlave""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_firstScan : Bool;
   END_VAR
   VAR_OUTPUT 
      o_portReady : Bool;
      o_commError : Bool;
      o_lastStatus : Word;
   END_VAR
   VAR 
      statInitDone : Bool := FALSE;
      statLoadDone : Bool;
      statLoadErr : Bool;
      statLoadStatus : Word;
      statSlaveNdr : Bool;
      statSlaveDr : Bool;
      statSlaveErr : Bool;
      statSlaveStatus : Word;
      instCommLoad {{InstructionName := 'Modbus_Comm_Load'; LibVersion := '3.0'}} : Modbus_Comm_Load;
      instModbusSlave {{InstructionName := 'Modbus_Slave'; LibVersion := '3.0'}} : Modbus_Slave;
   END_VAR
BEGIN
   IF #i_firstScan THEN
      #statInitDone := FALSE;
   END_IF;

   #instCommLoad.MODE := 4;
   #instCommLoad(
      REQ    := NOT #statInitDone,
      ""PORT"" := {comm.RtuSlaveHwId},
      BAUD   := {comm.RtuSlaveBaudRate},
      PARITY := 0,
      MB_DB  := #instModbusSlave.MB_DB,
      DONE   => #statLoadDone,
      ERROR  => #statLoadErr,
      STATUS => #statLoadStatus
   );
   IF #statLoadDone THEN
      #statInitDone := TRUE;
   END_IF;

   #instModbusSlave(
      MB_ADDR     := {Math.Max(1, comm.RtuSlaveAddress)},
      MB_HOLD_REG := ""DB_CommData"".rtuSlaveHoldReg,
      NDR         => #statSlaveNdr,
      DR          => #statSlaveDr,
      ERROR       => #statSlaveErr,
      STATUS      => #statSlaveStatus
   );

   #o_portReady := #statInitDone;
   #o_commError := #statLoadErr OR #statSlaveErr;
   IF #statSlaveErr THEN
      #o_lastStatus := #statSlaveStatus;
   ELSIF #statLoadErr THEN
      #o_lastStatus := #statLoadStatus;
   ELSE
      #o_lastStatus := 16#0000;
   END_IF;
END_FUNCTION_BLOCK
");
            }

            // 3. 以太网 Modbus TCP 客户端
            if (useTcpClient)
            {
                sb.AppendLine(@"FUNCTION_BLOCK ""FB_Comm_Ethernet""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR ");
                int clientCnt = Math.Max(1, ethActs.Count);
                for (int i = 0; i < clientCnt; i++)
                {
                    string comment = i < ethActs.Count ? $"{ethActs[i].Sub.Name}-{ethActs[i].Act.Name}" : "默认Modbus TCP节点";
                    sb.AppendLine($"      instMbClient_{i + 1} {{InstructionName := 'MB_CLIENT'; LibVersion := '6.0'}} : MB_CLIENT;   // {comment}");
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
                    sb.AppendLine(@"   REGION 默认网口节点1 (192.168.0.50)
      #statConn_1.InterfaceId := 64;
      #statConn_1.ID := 1;
      #statConn_1.ConnectionType := 11;
      #statConn_1.ActiveEstablished := TRUE;
      #statConn_1.RemoteAddress.ADDR[1] := 192;
      #statConn_1.RemoteAddress.ADDR[2] := 168;
      #statConn_1.RemoteAddress.ADDR[3] := 0;
      #statConn_1.RemoteAddress.ADDR[4] := 50;
      #statConn_1.RemotePort := 502;

      #instMbClient_1.MB_Unit_ID := 1;
      #instMbClient_1(
         REQ          := #i_enable AND NOT #statBusy_1,
         DISCONNECT   := NOT #i_enable,
         MB_MODE      := 0,
         MB_DATA_ADDR := 40001,
         MB_DATA_LEN  := 8,
         MB_DATA_PTR  := ""DB_CommData"".defaultTcpClientBuf,
         CONNECT      := #statConn_1,
         DONE         => #statDone_1,
         BUSY         => #statBusy_1,
         ERROR        => #statErr_1,
         STATUS       => #statStatus_1
      );
   END_REGION");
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
   END_REGION");
                    }
                }
                sb.AppendLine("END_FUNCTION_BLOCK");
                sb.AppendLine();
            }

            // 4. 以太网 Modbus TCP 服务器
            if (useTcpServer)
            {
                sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_ModbusTcpServer""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_newData : Bool;
      o_error : Bool;
      o_status : Word;
   END_VAR
   VAR 
      statConn {{InstructionName := 'TCON_IP_v4'; LibVersion := '1.0'}} : TCON_IP_v4;
      instMbServer {{InstructionName := 'MB_SERVER'; LibVersion := '5.2'}} : MB_SERVER;
      statNdr : Bool;
      statDr : Bool;
      statErr : Bool;
      statStatus : Word;
   END_VAR
BEGIN
   #statConn.InterfaceId := 64;
   #statConn.ID := {Math.Max(1, comm.TcpServerConnId)};
   #statConn.ConnectionType := 11;
   #statConn.ActiveEstablished := FALSE;
   #statConn.LocalPort := {Math.Max(1, comm.TcpServerPort)};

   #instMbServer(
      DISCONNECT  := NOT #i_enable,
      MB_HOLD_REG := ""DB_CommData"".tcpServerHoldReg,
      CONNECT     := #statConn,
      NDR         => #statNdr,
      DR          => #statDr,
      ERROR       => #statErr,
      STATUS      => #statStatus
   );

   #o_newData := #statNdr;
   #o_error := #statErr;
   #o_status := #statStatus;
END_FUNCTION_BLOCK
");
            }

            // 5. 西门子 S7 通讯 PUT / GET
            if (useS7)
            {
                int s7Bytes = Math.Max(4, Math.Min(64, comm.S7ExchangeBytes));
                int partnerDb = comm.S7PartnerDbNumber > 0 ? comm.S7PartnerDbNumber : commDbNum;
                string connIdHex = $"16#{Math.Max(1, comm.S7ConnectionId):X4}";
                sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_S7PutGet""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_commOk : Bool;
      o_error : Bool;
      o_lastStatus : Word;
   END_VAR
   VAR 
      statStep : Int := 0;
      statPutReq : Bool := FALSE;
      statGetReq : Bool := FALSE;
      statPutDone : Bool;
      statPutErr : Bool;
      statPutStatus : Word;
      statGetNdr : Bool;
      statGetErr : Bool;
      statGetStatus : Word;
      instPut {{InstructionName := 'PUT'; LibVersion := '1.3'}} : PUT;
      instGet {{InstructionName := 'GET'; LibVersion := '1.3'}} : GET;
      instCycleTimer {{InstructionName := 'TON_TIME'; LibVersion := '1.0'}} : TON_TIME;
   END_VAR
BEGIN
   #instCycleTimer(IN := #i_enable AND (#statStep = 0), PT := T#200MS);

   IF NOT #i_enable THEN
      #statStep := 0;
      #statPutReq := FALSE;
      #statGetReq := FALSE;
   ELSE
      CASE #statStep OF
         0:
            #statPutReq := FALSE;
            #statGetReq := FALSE;
            IF #instCycleTimer.Q THEN
               #statPutReq := TRUE;
               #statStep := 10;
            END_IF;
         10:
            IF #statPutDone OR #statPutErr THEN
               #statPutReq := FALSE;
               #statGetReq := TRUE;
               #statStep := 20;
            END_IF;
         20:
            IF #statGetNdr OR #statGetErr THEN
               #statGetReq := FALSE;
               #statStep := 0;
            END_IF;
         ELSE
            #statStep := 0;
      END_CASE;
   END_IF;

   #instPut(
      REQ    := #statPutReq,
      ID     := {connIdHex},
      DONE   => #statPutDone,
      ERROR  => #statPutErr,
      STATUS => #statPutStatus,
      ADDR_1 := P#DB{partnerDb}.DBX0.0 BYTE {s7Bytes},
      SD_1   := ""DB_CommData"".s7PutBuf
   );

   #instGet(
      REQ    := #statGetReq,
      ID     := {connIdHex},
      NDR    => #statGetNdr,
      ERROR  => #statGetErr,
      STATUS => #statGetStatus,
      ADDR_1 := P#DB{partnerDb}.DBX{s7Bytes}.0 BYTE {s7Bytes},
      RD_1   := ""DB_CommData"".s7GetBuf
   );

   #o_error := #statPutErr OR #statGetErr;
   #o_commOk := #i_enable AND NOT #o_error;
   IF #statPutErr THEN
      #o_lastStatus := #statPutStatus;
   ELSIF #statGetErr THEN
      #o_lastStatus := #statGetStatus;
   ELSE
      #o_lastStatus := 16#0000;
   END_IF;
END_FUNCTION_BLOCK
");
            }

            // 6. 开放式以太网 TCP Socket (TSEND_C / TRCV_C)
            if (useSocket)
            {
                var sip = ParseIpv4Octets(comm.SocketRemoteIp);
                string activeLit = comm.SocketActiveConnect ? "TRUE" : "FALSE";
                sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_TcpSocket""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_recvNew : Bool;
      o_recvLen : UDInt;
      o_error : Bool;
      o_status : Word;
   END_VAR
   VAR 
      statConn {{InstructionName := 'TCON_IP_v4'; LibVersion := '1.0'}} : TCON_IP_v4;
      instSend {{InstructionName := 'TSEND_C'; LibVersion := '3.2'}} : TSEND_C;
      instRecv {{InstructionName := 'TRCV_C'; LibVersion := '3.2'}} : TRCV_C;
      statSendDone : Bool;
      statSendBusy : Bool;
      statSendErr : Bool;
      statSendStatus : Word;
      statRecvDone : Bool;
      statRecvBusy : Bool;
      statRecvErr : Bool;
      statRecvStatus : Word;
      statRecvLen : UDInt;
   END_VAR
BEGIN
   #statConn.InterfaceId := 64;
   #statConn.ID := {Math.Max(1, comm.SocketConnId)};
   #statConn.ConnectionType := 11;
   #statConn.ActiveEstablished := {activeLit};
   #statConn.RemoteAddress.ADDR[1] := {sip[0]};
   #statConn.RemoteAddress.ADDR[2] := {sip[1]};
   #statConn.RemoteAddress.ADDR[3] := {sip[2]};
   #statConn.RemoteAddress.ADDR[4] := {sip[3]};
   #statConn.RemotePort := {Math.Max(1, comm.SocketRemotePort)};
   #statConn.LocalPort := {Math.Max(0, comm.SocketLocalPort)};

   #instSend(
      REQ     := #i_enable AND ""DB_CommData"".socketSendReq,
      CONT    := #i_enable,
      LEN     := ""DB_CommData"".socketSendLen,
      CONNECT := #statConn,
      DATA    := ""DB_CommData"".socketSendBuf,
      DONE    => #statSendDone,
      BUSY    => #statSendBusy,
      ERROR   => #statSendErr,
      STATUS  => #statSendStatus
   );

   #instRecv(
      EN_R     := #i_enable,
      CONT     := #i_enable,
      LEN      := 0,
      CONNECT  := #statConn,
      DATA     := ""DB_CommData"".socketRecvBuf,
      ADHOC    := TRUE,
      DONE     => #statRecvDone,
      BUSY     => #statRecvBusy,
      ERROR    => #statRecvErr,
      STATUS   => #statRecvStatus,
      RCVD_LEN => #statRecvLen
   );

   #o_recvNew := #statRecvDone;
   #o_recvLen := #statRecvLen;
   #o_error := #statSendErr OR #statRecvErr;
   IF #statSendErr THEN
      #o_status := #statSendStatus;
   ELSIF #statRecvErr THEN
      #o_status := #statRecvStatus;
   ELSE
      #o_status := 16#0000;
   END_IF;
END_FUNCTION_BLOCK
");
            }

            // 7. 自由口串口 PtP (Send_P2P / Receive_P2P)
            if (usePtp)
            {
                sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_SerialPtp""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_recvNew : Bool;
      o_recvLen : UInt;
      o_error : Bool;
      o_status : Word;
   END_VAR
   VAR 
      instSendP2P {{InstructionName := 'Send_P2P'; LibVersion := '4.0'}} : Send_P2P;
      instRecvP2P {{InstructionName := 'Receive_P2P'; LibVersion := '4.0'}} : Receive_P2P;
      statSendDone : Bool;
      statSendErr : Bool;
      statSendStatus : Word;
      statRecvNdr : Bool;
      statRecvErr : Bool;
      statRecvStatus : Word;
      statRecvLen : UInt;
   END_VAR
BEGIN
   #instSendP2P(
      REQ    := #i_enable AND ""DB_CommData"".ptpSendReq,
      ""PORT"" := {comm.PtpPortHwId},
      BUFFER := ""DB_CommData"".ptpSendBuf,
      LENGTH := ""DB_CommData"".ptpSendLen,
      DONE   => #statSendDone,
      ERROR  => #statSendErr,
      STATUS => #statSendStatus
   );

   #instRecvP2P(
      ""PORT"" := {comm.PtpPortHwId},
      BUFFER := ""DB_CommData"".ptpRecvBuf,
      NDR    => #statRecvNdr,
      ERROR  => #statRecvErr,
      STATUS => #statRecvStatus,
      LENGTH => #statRecvLen
   );

   #o_recvNew := #statRecvNdr;
   #o_recvLen := #statRecvLen;
   #o_error := #statSendErr OR #statRecvErr;
   IF #statSendErr THEN
      #o_status := #statSendStatus;
   ELSIF #statRecvErr THEN
      #o_status := #statRecvStatus;
   ELSE
      #o_status := 16#0000;
   END_IF;
END_FUNCTION_BLOCK
");
            }

            // 8. PROFINET IO / 智能设备报文握手与看门狗
            if (usePn)
            {
                int wdMs = Math.Max(500, comm.ProfinetWatchdogMs);
                sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_ProfinetIo""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_online : Bool;
      o_timeoutErr : Bool;
   END_VAR
   VAR 
      statLastRxHeart : Byte := 0;
      statTxHeart : Byte := 0;
      instHeartPulse {{InstructionName := 'TON_TIME'; LibVersion := '1.0'}} : TON_TIME;
      instWatchdog {{InstructionName := 'TON_TIME'; LibVersion := '1.0'}} : TON_TIME;
   END_VAR
BEGIN
   #instHeartPulse(IN := #i_enable AND NOT #instHeartPulse.Q, PT := T#500MS);
   IF #instHeartPulse.Q THEN
      IF #statTxHeart >= 250 THEN
         #statTxHeart := 1;
      ELSE
         #statTxHeart := #statTxHeart + 1;
      END_IF;
   END_IF;
   ""DB_CommData"".pnTxBuf[0] := #statTxHeart;

   #instWatchdog(
      IN := #i_enable AND (""DB_CommData"".pnRxBuf[0] = #statLastRxHeart),
      PT := T#{wdMs}MS
   );
   #statLastRxHeart := ""DB_CommData"".pnRxBuf[0];

   #o_timeoutErr := #instWatchdog.Q;
   #o_online := #i_enable AND NOT #o_timeoutErr;
END_FUNCTION_BLOCK
");
            }

            // ---- 统一通讯调度入口 FB_Comm_Manager + 单背景 DB_Inst_CommMgr（让 OB1 保持 1 行简洁调用！）----
            sb.AppendLine(@"FUNCTION_BLOCK ""FB_Comm_Manager""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_INPUT 
      i_firstScan : Bool;
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_commError : Bool;
   END_VAR
   VAR ");
            if (useRtuMaster) sb.AppendLine("      instRtuMaster : \"FB_Comm_RS485\";");
            if (useRtuSlave) sb.AppendLine("      instRtuSlave : \"FB_Comm_ModbusRtuSlave\";");
            if (useTcpClient) sb.AppendLine("      instTcpClient : \"FB_Comm_Ethernet\";");
            if (useTcpServer) sb.AppendLine("      instTcpServer : \"FB_Comm_ModbusTcpServer\";");
            if (useS7) sb.AppendLine("      instS7PutGet : \"FB_Comm_S7PutGet\";");
            if (useSocket) sb.AppendLine("      instTcpSocket : \"FB_Comm_TcpSocket\";");
            if (usePtp) sb.AppendLine("      instSerialPtp : \"FB_Comm_SerialPtp\";");
            if (usePn) sb.AppendLine("      instProfinetIo : \"FB_Comm_ProfinetIo\";");
            sb.AppendLine(@"   END_VAR
   VAR_TEMP 
      tempErr : Bool;
   END_VAR
BEGIN
   #tempErr := FALSE;");
            if (useRtuMaster)
                sb.AppendLine("   #instRtuMaster(i_firstScan := #i_firstScan);");
            if (useRtuSlave)
            {
                sb.AppendLine("   #instRtuSlave(i_firstScan := #i_firstScan);");
                sb.AppendLine("   #tempErr := #tempErr OR #instRtuSlave.o_commError;");
            }
            if (useTcpClient)
                sb.AppendLine("   #instTcpClient(i_enable := #i_enable);");
            if (useTcpServer)
            {
                sb.AppendLine("   #instTcpServer(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instTcpServer.o_error;");
            }
            if (useS7)
            {
                sb.AppendLine("   #instS7PutGet(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instS7PutGet.o_error;");
            }
            if (useSocket)
            {
                sb.AppendLine("   #instTcpSocket(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instTcpSocket.o_error;");
            }
            if (usePtp)
            {
                sb.AppendLine("   #instSerialPtp(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instSerialPtp.o_error;");
            }
            if (usePn)
            {
                sb.AppendLine("   #instProfinetIo(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instProfinetIo.o_timeoutErr;");
            }
            if (!useRtuMaster && !useRtuSlave && !useTcpClient && !useTcpServer && !useS7 && !useSocket && !usePtp && !usePn)
                sb.AppendLine("   // 当前未启用外部通讯协议，如需启用可在 PLC 根参数「工业通讯协议」中勾选");

            sb.AppendLine(@"   #o_commError := #tempErr;
END_FUNCTION_BLOCK

DATA_BLOCK ""DB_Inst_CommMgr""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
NON_RETAIN
""FB_Comm_Manager""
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
        /// 集中报警 / 手动 / 自动总控数据块 DB_CentralCtrl [固定 DB100] 及前后双向同步块：
        /// 各工位仍保留独立 DB_IO_StXX / DB_HMI_StXX，但可通过本集中块一处影响全线手自动、复位及汇总全部报警！
        /// </summary>
        private static string BuildCentralCtrlScl(PlcProjectConfig project, IDictionary<string, ActuatorTemplate> templates)
        {
            int centralDbNum = TiaFolderLayout.CentralDbNumber(project);
            var sb = new StringBuilder();
            sb.Append(Header($"集中报警 / 手动 / 自动总控数据块 DB_CentralCtrl [固定 DB{centralDbNum}] + 同步块 FC_Central_PreSync / PostSync"));

            // ---- 1. DB_CentralCtrl (非优化固定 DB100，HMI/SCADA 一块统管全局) ----
            sb.AppendLine(@"DATA_BLOCK ""DB_CentralCtrl""
{ S7_Optimized_Access := 'FALSE' }
VERSION : 0.1
NON_RETAIN
   VAR 
      Mode : Struct   // [集中模式总控] 统一影响全线手自动、启停、急停与一键复位
         cmdAuto : Bool;                // 集中切换自动模式
         cmdManual : Bool := TRUE;      // 集中切换手动模式
         cmdStart : Bool;               // 集中自动启动
         cmdStop : Bool;                // 集中停止
         cmdResetAll : Bool;            // 集中一键复位全部工位报警
         eStopOk : Bool := TRUE;        // 全线急停正常信号
         inAuto : Bool;                 // 当前处于自动模式
         inManual : Bool;               // 当前处于手动模式
         allReady : Bool;               // 全线设备无报警就绪
         anyAlarm : Bool;               // 全线综合报警标志
         activeAlarmCount : Int;        // 当前活动报警总数
      END_STRUCT;
      Auto : Struct   // [集中自动控制区] 按工位统一启停与步序状态汇总
         cmdAllStart : Bool;            // 全部允许工位集中启动
         cmdAllStop : Bool;             // 全部工位集中停止
         allRunning : Bool;             // 全线运行中状态");
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                sb.AppendLine($@"         {p} : Struct   // {sub.Name}
            enable : Bool := TRUE;      // 本工位允许参与自动
            cmdStart : Bool;            // 本工位集中自动启动
            cmdStop : Bool;             // 本工位集中自动停止
            effAuto : Bool;             // (内部合成) 有效自动使能
            effStart : Bool;            // (内部合成) 有效启动信号
            effStop : Bool;             // (内部合成) 有效停止信号
            stepNumber : Int;           // 当前工艺步号
            running : Bool;             // 工位自动运行中
            hasError : Bool;            // 工位综合报警
         END_STRUCT;");
            }
            sb.AppendLine("      END_STRUCT;");

            sb.AppendLine("      Manual : Struct   // [集中手动控制区] 集中操作即可同步影响各工位独立 DB_HMI_StXX");
            sb.AppendLine("         allowAll : Bool := TRUE;       // 允许集中手动控制下发");
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                sb.AppendLine($"         {p} : Struct   // {sub.Name} 集中手动命令");
                int mCnt = 0;
                foreach (var act in sub.Actuators)
                {
                    if (string.IsNullOrWhiteSpace(act.TemplateId) || !templates.TryGetValue(act.TemplateId, out var tpl) || string.IsNullOrWhiteSpace(tpl.UdtName))
                        continue;
                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    string udt = tpl.UdtName;
                    if (string.Equals(udt, "typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_Home : Bool;   // [{act.Name}] 手动缩回原位");
                        sb.AppendLine($"            {sym}_Work : Bool;   // [{act.Name}] 手动伸出动位");
                        mCnt += 2;
                    }
                    else if (string.Equals(udt, "typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_Start : Bool;  // [{act.Name}] 手动启动");
                        sb.AppendLine($"            {sym}_Stop : Bool;   // [{act.Name}] 手动停止");
                        sb.AppendLine($"            {sym}_JogFwd : Bool; // [{act.Name}] 手动正向点动");
                        sb.AppendLine($"            {sym}_JogRev : Bool; // [{act.Name}] 手动反向点动");
                        mCnt += 4;
                    }
                    else if (string.Equals(udt, "typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_PowerOn : Bool; // [{act.Name}] 伺服使能");
                        sb.AppendLine($"            {sym}_Home : Bool;    // [{act.Name}] 回原点");
                        sb.AppendLine($"            {sym}_JogFwd : Bool;  // [{act.Name}] 正向点动");
                        sb.AppendLine($"            {sym}_JogRev : Bool;  // [{act.Name}] 反向点动");
                        sb.AppendLine($"            {sym}_MoveAbs : Bool; // [{act.Name}] 绝对定位触发");
                        mCnt += 5;
                    }
                    else if (string.Equals(udt, "typeAnalogCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_SimEn : Bool;  // [{act.Name}] 软件仿真模式开关");
                        mCnt += 1;
                    }
                }
                if (mCnt == 0) sb.AppendLine("            reserved : Bool;");
                sb.AppendLine("         END_STRUCT;");
            }
            sb.AppendLine("      END_STRUCT;");

            sb.AppendLine("      Alarm : Struct   // [集中报警汇总区] 128位报警字(供HMI直接绑定) + 全线逐设备故障明细");
            sb.AppendLine("         anyAlarm : Bool;                        // 全线存在活动报警");
            sb.AppendLine("         alarmCount : Int;                       // 当前活动报警条数");
            sb.AppendLine("         alarmWords : Array[0..7] of Word;       // HMI 离散报警字 (Bit0=急停, Bit1..N=逐设备报警)");
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                sb.AppendLine($"         {p} : Struct   // {sub.Name} 报警明细");
                int aCnt = 0;
                foreach (var act in sub.Actuators)
                {
                    if (string.IsNullOrWhiteSpace(act.TemplateId) || !templates.TryGetValue(act.TemplateId, out var tpl) || string.IsNullOrWhiteSpace(tpl.UdtName))
                        continue;
                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    sb.AppendLine($"            {sym}_Err : Bool;    // [{act.Name}] 故障报警标志");
                    sb.AppendLine($"            {sym}_Code : Int;    // [{act.Name}] 故障代码");
                    aCnt++;
                }
                if (aCnt == 0) sb.AppendLine("            reserved : Bool;");
                sb.AppendLine("         END_STRUCT;");
            }
            sb.AppendLine("      END_STRUCT;");
            sb.AppendLine(@"   END_VAR
BEGIN
   Mode.cmdManual := TRUE;
   Mode.eStopOk := TRUE;
   Manual.allowAll := TRUE;
END_DATA_BLOCK
");

            // ---- 2. FC_Central_PreSync（周期前段：把集中总控命令同步下发至系统模式与各工位独立 DB_HMI_StXX）----
            sb.AppendLine(@"FUNCTION ""FC_Central_PreSync"" : Void
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
BEGIN
   REGION 01_同步集中模式与一键复位至系统控制块 DB_Sys
      ""DB_Sys"".sys.cmdAutoMode   := ""DB_CentralCtrl"".Mode.cmdAuto;
      ""DB_Sys"".sys.cmdManualMode := ""DB_CentralCtrl"".Mode.cmdManual;
      ""DB_Sys"".sys.cmdStart      := ""DB_CentralCtrl"".Mode.cmdStart OR ""DB_CentralCtrl"".Auto.cmdAllStart;
      ""DB_Sys"".sys.cmdStop       := ""DB_CentralCtrl"".Mode.cmdStop OR ""DB_CentralCtrl"".Auto.cmdAllStop;
      ""DB_Sys"".sys.cmdReset      := ""DB_CentralCtrl"".Mode.cmdResetAll;
      ""DB_Sys"".sys.eStopOk       := ""DB_CentralCtrl"".Mode.eStopOk;
   END_REGION

   REGION 02_合成各工位集中自动启停信号");
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.effAuto  := \"DB_Sys\".sys.inAutoMode AND \"DB_CentralCtrl\".Auto.{p}.enable;");
                sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.effStart := \"DB_Sys\".sys.cmdStart OR \"DB_CentralCtrl\".Auto.{p}.cmdStart;");
                sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.effStop  := \"DB_Sys\".sys.cmdStop OR \"DB_CentralCtrl\".Auto.{p}.cmdStop;");
            }
            sb.AppendLine(@"   END_REGION

   REGION 03_集中手动指令分发至各工位独立 DB_HMI_StXX (支持脉冲触发与点动联动)
      IF ""DB_CentralCtrl"".Manual.allowAll AND ""DB_Sys"".sys.inManualMode THEN");
            bool anyManualLine = false;
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                string hmiDb = TiaFolderLayout.HmiDbName(sub);
                foreach (var act in sub.Actuators)
                {
                    if (string.IsNullOrWhiteSpace(act.TemplateId) || !templates.TryGetValue(act.TemplateId, out var tpl) || string.IsNullOrWhiteSpace(tpl.UdtName))
                        continue;
                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    string udt = tpl.UdtName;
                    if (string.Equals(udt, "typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Home THEN \"{hmiDb}\".{sym}.cmdManualHome := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Home := FALSE; END_IF;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Work THEN \"{hmiDb}\".{sym}.cmdManualWork := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Work := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                    else if (string.Equals(udt, "typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Start THEN \"{hmiDb}\".{sym}.cmdManualStart := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Start := FALSE; END_IF;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Stop THEN \"{hmiDb}\".{sym}.cmdManualStop := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Stop := FALSE; END_IF;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdManualJogFwd := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogFwd;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdManualJogRev := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogRev;");
                        anyManualLine = true;
                    }
                    else if (string.Equals(udt, "typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdPowerOn := \"DB_CentralCtrl\".Manual.{p}.{sym}_PowerOn;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Home THEN \"{hmiDb}\".{sym}.cmdHome := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Home := FALSE; END_IF;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdJogFwd := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogFwd;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdJogRev := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogRev;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_MoveAbs THEN \"{hmiDb}\".{sym}.cmdMoveAbs := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_MoveAbs := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                    else if (string.Equals(udt, "typeAnalogCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.simEnable := \"DB_CentralCtrl\".Manual.{p}.{sym}_SimEn;");
                        anyManualLine = true;
                    }
                }
            }
            if (!anyManualLine) sb.AppendLine("         ;");
            sb.AppendLine(@"      END_IF;
   END_REGION
END_FUNCTION
");

            // ---- 3. FC_Central_PostSync（周期后段：集中汇总全线报警明细、128位HMI报警字与工位运行状态）----
            sb.AppendLine(@"FUNCTION ""FC_Central_PostSync"" : Void
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_TEMP 
      tempAlarmCnt : Int;
      tempAnyRun : Bool;
      tempIdx : Int;
   END_VAR
BEGIN
   REGION 01_初始化集中报警字与计数器
      #tempAlarmCnt := 0;
      #tempAnyRun := FALSE;
      FOR #tempIdx := 0 TO 7 DO
         ""DB_CentralCtrl"".Alarm.alarmWords[#tempIdx] := 16#0000;
      END_FOR;

      // Bit 0: 全线急停回路触发
      IF NOT ""DB_Sys"".sys.eStopOk THEN
         ""DB_CentralCtrl"".Alarm.alarmWords[0] := ""DB_CentralCtrl"".Alarm.alarmWords[0] OR 16#0001;
         #tempAlarmCnt := #tempAlarmCnt + 1;
      END_IF;
   END_REGION

   REGION 02_汇总各工位独立报警与步序运行状态");
            int bitPos = 1;
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                string hmiDb = TiaFolderLayout.HmiDbName(sub);
                string devInstDb = TiaFolderLayout.DevicesInstDbName(sub);
                string seqInstDb = TiaFolderLayout.SequenceInstDbName(sub);

                sb.AppendLine($"      // ---- {sub.Name} ({p}) ----");
                sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.hasError := \"{devInstDb}\".o_stationError;");
                if (sub.GenerateSequenceBlock)
                {
                    sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.stepNumber := \"{seqInstDb}\".o_stepNumber;");
                    sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.running := \"{seqInstDb}\".o_running;");
                    sb.AppendLine($"      #tempAnyRun := #tempAnyRun OR \"{seqInstDb}\".o_running;");
                }

                foreach (var act in sub.Actuators)
                {
                    if (string.IsNullOrWhiteSpace(act.TemplateId) || !templates.TryGetValue(act.TemplateId, out var tpl) || string.IsNullOrWhiteSpace(tpl.UdtName))
                        continue;
                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    string errField = string.IsNullOrWhiteSpace(tpl.ErrorStatusField) ? "error" : tpl.ErrorStatusField;
                    bool hasErrCode = !string.IsNullOrWhiteSpace(tpl.UdtSclContent) && tpl.UdtSclContent.IndexOf("errorCode", StringComparison.OrdinalIgnoreCase) >= 0;

                    sb.AppendLine($"      \"DB_CentralCtrl\".Alarm.{p}.{sym}_Err := \"{hmiDb}\".{sym}.{errField};");
                    if (hasErrCode)
                        sb.AppendLine($"      \"DB_CentralCtrl\".Alarm.{p}.{sym}_Code := \"{hmiDb}\".{sym}.errorCode;");

                    int wordIdx = bitPos / 16;
                    int bitInWord = bitPos % 16;
                    if (wordIdx < 8)
                    {
                        int mask = 1 << bitInWord;
                        sb.AppendLine($"      IF \"{hmiDb}\".{sym}.{errField} THEN");
                        sb.AppendLine($"         \"DB_CentralCtrl\".Alarm.alarmWords[{wordIdx}] := \"DB_CentralCtrl\".Alarm.alarmWords[{wordIdx}] OR 16#{mask:X4};");
                        sb.AppendLine("         #tempAlarmCnt := #tempAlarmCnt + 1;");
                        sb.AppendLine("      END_IF;");
                        bitPos++;
                    }
                }
            }

            sb.AppendLine(@"   END_REGION

   REGION 03_刷新全线总控综合状态
      ""DB_Sys"".sys.globalError                := (#tempAlarmCnt > 0);
      ""DB_CentralCtrl"".Alarm.alarmCount       := #tempAlarmCnt;
      ""DB_CentralCtrl"".Alarm.anyAlarm         := (#tempAlarmCnt > 0);
      ""DB_CentralCtrl"".Mode.activeAlarmCount  := #tempAlarmCnt;
      ""DB_CentralCtrl"".Mode.anyAlarm          := (#tempAlarmCnt > 0);
      ""DB_CentralCtrl"".Mode.inAuto            := ""DB_Sys"".sys.inAutoMode;
      ""DB_CentralCtrl"".Mode.inManual          := ""DB_Sys"".sys.inManualMode;
      ""DB_CentralCtrl"".Mode.allReady          := ""DB_Sys"".sys.eStopOk AND (#tempAlarmCnt = 0);
      ""DB_CentralCtrl"".Auto.allRunning        := #tempAnyRun;
   END_REGION
END_FUNCTION");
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
            sb.Append(Header("主循环 OB1_Main (6步极简调度): 输入映射 → 集中控与模式 → 工位模块 → 通讯调度 → 集中报警 → 输出映射"));
            sb.AppendLine(@"ORGANIZATION_BLOCK ""OB1_Main""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
BEGIN
   REGION 01_输入映射 (实际IO -> 隔离映射块 DB_IO_StXX)");
            foreach (var sub in project.SubDevices)
                sb.AppendLine($"      \"{TiaFolderLayout.MapInFcName(sub)}\"();");
            sb.AppendLine(@"   END_REGION

   REGION 02_集中控制同步与系统模式
      ""FC_Central_PreSync""();
      ""DB_Inst_SysMode""(iq_sys := ""DB_Sys"".sys);
   END_REGION

   REGION 03_工位模块调度");
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                string devInstDb = TiaFolderLayout.DevicesInstDbName(sub);
                string seqInstDb = TiaFolderLayout.SequenceInstDbName(sub);
                if (sub.GenerateSequenceBlock)
                {
                    sb.AppendLine($@"      ""{seqInstDb}""(
         i_autoMode     := ""DB_CentralCtrl"".Auto.{p}.effAuto,
         i_start        := ""DB_CentralCtrl"".Auto.{p}.effStart,
         i_stop         := ""DB_CentralCtrl"".Auto.{p}.effStop,
         i_reset        := ""DB_Sys"".sys.cmdReset,
         i_stationError := ""{devInstDb}"".o_stationError
      );");
                }
                sb.AppendLine($@"      ""{devInstDb}""(
         i_autoMode     := ""DB_Sys"".sys.inAutoMode,
         i_manualMode   := ""DB_Sys"".sys.inManualMode,
         i_reset        := ""DB_Sys"".sys.cmdReset,
         i_eStopOk      := ""DB_Sys"".sys.eStopOk
      );");
            }
            sb.AppendLine(@"   END_REGION

   REGION 04_通讯模块统一调度
      ""DB_Inst_CommMgr""(i_firstScan := ""DB_Sys"".sys.firstScan, i_enable := TRUE);
   END_REGION

   REGION 05_集中报警与状态汇总 (更新 DB_CentralCtrl)
      ""FC_Central_PostSync""();
   END_REGION

   REGION 06_输出映射 (隔离映射块 DB_IO_StXX -> 实际IO)");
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
