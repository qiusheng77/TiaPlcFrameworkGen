using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Scl
{
    public class ResolvedPinArg
    {
        public string PinName { get; set; } = string.Empty;
        public FbPinSection Section { get; set; }
        public string DataType { get; set; } = "Bool";
        public string ArgumentExpr { get; set; } = string.Empty;
    }

    /// <summary>
    /// 工位模块 SCL 生成器：负责各工位独立 DB_IO_StXX、DB_HMI_StXX、FB_Devices、FB_Sequence、单背景 DB_Inst 及用户手填 FC_MapIn/Out
    /// 严禁引用任何直接物理 %I/%Q 地址，所有信号完全通过 DB_IO_StXX 隔离解耦。
    /// </summary>
    public static class SclStationGenerator
    {
        public static string BuildStationIoDb(SubDeviceConfig sub)
        {
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"工位模块隔离映射块 {TiaFolderLayout.IoDbName(sub)} | {sub.Name} | 不关联任何实际 IO"));
            sb.AppendLine($"DATA_BLOCK \"{TiaFolderLayout.IoDbName(sub)}\"");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine("NON_RETAIN");
            sb.AppendLine("   VAR ");

            foreach (var dir in new[] { IoDirection.DI, IoDirection.DO, IoDirection.AI, IoDirection.AO })
            {
                string sec = TiaFolderLayout.SectionName(dir);
                string secComment = dir == IoDirection.DI ? "数字量输入映射 (FC_MapIn 写入)"
                                  : dir == IoDirection.DO ? "数字量输出映射 (FC_MapOut 读出)"
                                  : dir == IoDirection.AI ? "模拟量输入映射 (FC_MapIn 写入)"
                                  : "模拟量输出映射 (FC_MapOut 读出)";
                sb.AppendLine($"      {sec} : Struct   // {secComment}");
                int count = 0;
                foreach (var act in sub.Actuators)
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

        public static string BuildStationHmiDb(PlcProjectConfig plc, SubDeviceConfig sub, IDictionary<string, ActuatorTemplate> templates)
        {
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"工位模块独立控制状态块 {TiaFolderLayout.HmiDbName(sub)} [固定 DB{TiaFolderLayout.HmiDbNumber(plc, sub)}] | {sub.Name}"));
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

        public static string BuildStationIoMapScl(SubDeviceConfig sub)
        {
            string db = TiaFolderLayout.IoDbName(sub);
            var sb = new StringBuilder();

            sb.AppendLine($"FUNCTION \"{TiaFolderLayout.MapInFcName(sub)}\" : Void");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine("BEGIN");
            sb.AppendLine("   // =============================================================================");
            sb.AppendLine($"   // [{sub.Name}] 输入映射：现场实际输入 → 隔离映射块 \"{db}\" | {AppBranding.SupportTag}");
            sb.AppendLine("   // 现场接线确定后取消注释，将右侧替换为实际硬件变量或地址即可（二次生成不覆盖）");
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
            sb.AppendLine($"   // [{sub.Name}] 输出映射：隔离映射块 \"{db}\" → 现场实际输出 | {AppBranding.SupportTag}");
            sb.AppendLine("   // 取消注释并将左侧替换为现场实际硬件变量或地址即可");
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

        public static string BuildSubDeviceActuatorsScl(SubDeviceConfig sub, IDictionary<string, ActuatorTemplate> templates)
        {
            string prefix = TiaFolderLayout.Prefix(sub);
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"工位模块设备驱动块 FB_{prefix}_Devices | {sub.Name} | 仅访问本模块 {TiaFolderLayout.IoDbName(sub)} / {TiaFolderLayout.HmiDbName(sub)}"));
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

        public static string BuildSubDeviceSequenceScl(SubDeviceConfig sub, IDictionary<string, ActuatorTemplate> templates)
        {
            string prefix = TiaFolderLayout.Prefix(sub);
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"工位模块工艺步序块 FB_{prefix}_Sequence | {sub.Name} | 用户工艺区 (重新生成时保留)"));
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

        public static string BuildStationInstanceDbsScl(SubDeviceConfig sub)
        {
            string p = TiaFolderLayout.Prefix(sub);
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"工位模块单背景数据块 (Instance DB) | {sub.Name}"));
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

        public static List<string> BuildPinAssignmentExpressions(string stationPrefix, ActuatorConfig act, ActuatorTemplate tpl)
        {
            return ResolvePinArguments(stationPrefix, act, tpl)
                .Select(item => $"{item.PinName} {(item.Section == FbPinSection.Output ? "=>" : ":=")} {item.ArgumentExpr}")
                .ToList();
        }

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
                        expr = val.ToString("0.0###", CultureInfo.InvariantCulture);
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
    }
}
