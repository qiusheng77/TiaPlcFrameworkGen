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

        /// <summary>在博途中的目标分组路径，如 "03_工位模块/St01_工位1"</summary>
        public string TiaGroupPath { get; set; } = string.Empty;
        /// <summary>true = 生成到「PLC 数据类型」下；false = 生成到「程序块」下</summary>
        public bool IsTypeSource { get; set; }
        public bool IsXml { get; set; }

        public string DisplayGroup => (IsTypeSource ? "PLC数据类型/" : "程序块/") + TiaGroupPath;
    }

    /// <summary>
    /// 博途工程文件夹分层规范（程序块 00~04 五层 + PLC 数据类型 00~01 两层）
    /// 所有生成器共享本单一事实来源（Single Source of Truth），避免路径命名漂移。
    /// </summary>
    public static class TiaFolderLayout
    {
        private static readonly Regex SafeFolderRegex = new Regex(@"[\\/:*?""<>|.]", RegexOptions.Compiled);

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
        public static string SequenceFbName(SubDeviceConfig sub) => $"FB_{Prefix(sub)}_Sequence";
        public static string HomingInstDbName(SubDeviceConfig sub) => $"DB_Inst_{Prefix(sub)}_Homing";
        public static string HomingFbName(SubDeviceConfig sub) => $"FB_{Prefix(sub)}_Homing";
        public static string InterlockFcName(SubDeviceConfig sub) => $"FC_{Prefix(sub)}_Interlock";
        public static string MapInFcName(SubDeviceConfig sub) => $"FC_{Prefix(sub)}_MapIn";
        public static string MapOutFcName(SubDeviceConfig sub) => $"FC_{Prefix(sub)}_MapOut";
        public static string StationGroup(SubDeviceConfig sub) => $"{BlkStations}/{Prefix(sub)}_{SafeFolder(sub.Name)}";

        public static int CentralDbNumber(PlcProjectConfig plc)
            => plc.HmiDbBaseNumber > 0 ? plc.HmiDbBaseNumber : 100;

        public static int ParamRetainDbNumber(PlcProjectConfig plc)
            => CentralDbNumber(plc) + 50;

        public static int CommDbNumber(PlcProjectConfig plc)
            => CentralDbNumber(plc) + 100;

        public static int HmiBridgeDbNumber(PlcProjectConfig plc)
            => plc?.HmiFramework != null && plc.HmiFramework.BridgeDbNumber > 0 ? plc.HmiFramework.BridgeDbNumber : 300;

        public static int HmiDbNumber(PlcProjectConfig plc, SubDeviceConfig sub)
            => CentralDbNumber(plc) + plc.SubDevices.IndexOf(sub) + 1;

        public static string SafeFolder(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Group";
            string s = SafeFolderRegex.Replace(raw.Trim(), "_");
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

        public static string BuildSclHeader(string title)
        {
            return "// =============================================================================\r\n" +
                   $"// {title}\r\n" +
                   $"// 由 {AppBranding.ProductName} {AppBranding.Version} 自动生成 | {AppBranding.SupportTag}\r\n" +
                   "// =============================================================================\r\n";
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

        /// <summary>判断单个设备实例当前实际生效的语言（SCL 或 LAD）</summary>
        public static BlockLanguageMode ResolveActuatorEffectiveLanguage(PlcProjectConfig plc, ActuatorConfig act)
        {
            if (act != null && act.BlockLanguage != BlockLanguageMode.Inherit)
                return act.BlockLanguage;
            return plc != null && plc.GenerationMode == CodeGenMode.AllLad ? BlockLanguageMode.Lad : BlockLanguageMode.Scl;
        }

        /// <summary>判断某标准模板在本 PLC 中是否以原生 LAD 梯形图 XML 形式输出（支持单块自由切换，并自动保护复杂算法/报文/PID 块不被精简梯形图覆盖）</summary>
        public static bool ResolveTemplateUseLad(PlcProjectConfig plc, ActuatorTemplate tpl)
        {
            if (plc == null || tpl == null) return false;
            // 复杂多字报文/PID/变频/伺服/通讯/LGF 算法块保持完整 SCL 内核，外部工位调用层仍为原生 LAD 调用方框，杜绝语义丢失！
            if (!SimaticMlBlockLadSynthesizer.IsFullNativeLadEligible(tpl))
                return false;

            var users = plc.SubDevices.SelectMany(s => s.Actuators)
                .Where(a => string.Equals(a.TemplateId, tpl.Id, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (users.Any(a => a.BlockLanguage == BlockLanguageMode.Lad))
                return true;
            if (users.Count > 0 && users.All(a => a.BlockLanguage == BlockLanguageMode.Scl))
                return false;
            return plc.GenerationMode == CodeGenMode.AllLad;
        }

        /// <summary>判断某工位设备驱动块 FB_StXX_Devices 是否输出为原生 LAD 梯形图 XML</summary>
        public static bool ResolveStationDevicesUseLad(PlcProjectConfig plc, SubDeviceConfig sub)
        {
            if (sub != null && sub.StationBlockLanguage != BlockLanguageMode.Inherit)
                return sub.StationBlockLanguage == BlockLanguageMode.Lad;
            return plc != null && plc.GenerationMode != CodeGenMode.AllScl;
        }

        /// <summary>判断主循环 OB1_Main 是否输出为原生 LAD 梯形图 XML</summary>
        public static bool ResolveOb1UseLad(PlcProjectConfig plc)
            => plc != null && plc.GenerationMode != CodeGenMode.AllScl;

        /// <summary>需在博途中固定编号的块（OB1 + 集中总控 DB100 + 断电保持 DB150 + 通讯缓冲 DB200 + 各工位独立 HMI DB101+）</summary>
        public static Dictionary<string, int> BuildBlockNumberMap(PlcProjectConfig plc)
        {
            var map = new Dictionary<string, int>
            {
                ["OB1_Main"] = 1,
                ["DB_CentralCtrl"] = CentralDbNumber(plc),
                ["DB_Param_Retain"] = ParamRetainDbNumber(plc),
                ["DB_CommData"] = CommDbNumber(plc),
                ["DB_HMI_Bridge"] = HmiBridgeDbNumber(plc)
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
            sb.AppendLine($"│  │  ├─ DB_Param_Retain [DB{ParamRetainDbNumber(plc)}] 断电保持参数与点位配方");
            sb.AppendLine($"│  │  ├─ DB_HMI_Bridge [DB{HmiBridgeDbNumber(plc)}] HMI统一中间变量桥接 (零物理IO)");
            sb.AppendLine("│  │  ├─ FC_Central_PreSync / FC_Central_PostSync / FC_Param_Apply / FC_HMI_BridgeSync");
            sb.AppendLine("│  │  └─ FB_SysModeManager / DB_Inst_SysMode / DB_Sys");
            sb.AppendLine($"│  ├─ {BlkStdLib}");
            if (used.Count == 0) sb.AppendLine("│  │  └─ (按需生成标准块)");
            for (int i = 0; i < used.Count; i++)
            {
                string langTag = ResolveTemplateUseLad(plc, used[i]) ? "[LAD]" : "[SCL]";
                sb.AppendLine($"│  │  {(i == used.Count - 1 ? "└─" : "├─")} {used[i].FbName} {langTag}");
            }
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
                sb.AppendLine($"│  │  {bar}├─ FB_{Prefix(s)}_Homing / {InterlockFcName(s)} (一键回原与防撞互锁)");
                sb.AppendLine($"│  │  {bar}└─ FB_{Prefix(s)}_Sequence / {SequenceInstDbName(s)} (工艺自动步序)");
            }
            sb.AppendLine($"│  └─ {BlkComm}");
            sb.AppendLine($"│     ├─ DB_CommData [DB{CommDbNumber(plc)}] 通讯缓冲");
            sb.AppendLine("│     ├─ FB_Comm_Manager / DB_Inst_CommMgr (统一调度入口)");
            sb.AppendLine($"│     └─ 协议: {(enabledProtocols.Count == 0 ? "待按需勾选" : string.Join(" · ", enabledProtocols))}");
            sb.AppendLine("└─ PLC 数据类型");
            sb.AppendLine($"   ├─ {TypesSystem} : typeSysCtrl, typeModbusJob, typeHmiCylSlot, typeHmiAxisSlot");
            var udts = used.Where(t => !string.IsNullOrWhiteSpace(t.UdtName)).Select(t => t.UdtName).Distinct().ToList();
            sb.AppendLine($"   └─ {TypesDevice} : {(udts.Count == 0 ? "(无)" : string.Join(", ", udts))}");
            return sb.ToString();
        }
    }
}
