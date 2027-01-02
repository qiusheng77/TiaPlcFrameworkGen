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
            string p = TiaFolderLayout.Prefix(sub);
            var sb = new StringBuilder();

            sb.AppendLine($"FUNCTION \"{TiaFolderLayout.MapInFcName(sub)}\" : Void");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine("BEGIN");
            sb.AppendLine("   // =============================================================================");
            sb.AppendLine($"   // [{sub.Name}] 输入映射：现场实际输入 → 隔离映射块 \"{db}\" | {AppBranding.SupportTag}");
            sb.AppendLine("   // 已在点表填写物理地址的信号已自动生成映射代码；未填地址的信号保留注释占位。");
            sb.AppendLine("   // =============================================================================");
            bool anyIn = false;
            foreach (var act in sub.Actuators)
            {
                var pts = act.DiPoints.Concat(act.AiPoints).ToList();
                if (pts.Count == 0) continue;
                anyIn = true;
                sb.AppendLine($"   // ---- {act.Name} ({act.SymbolName}) ----");
                foreach (var pt in pts)
                {
                    if (!string.IsNullOrWhiteSpace(pt.PhysicalAddress))
                    {
                        string tagName = TiaTagTableXmlGenerator.ResolvePhysicalTagName(sub, pt);
                        string addr = TiaTagTableXmlGenerator.NormalizePhysicalAddress(pt.PhysicalAddress, pt.Direction);
                        string rhs = (pt.InvertSignal && pt.Direction == IoDirection.DI) ? $"NOT \"{tagName}\"" : $"\"{tagName}\"";
                        sb.AppendLine($"   {TiaFolderLayout.AccessPath(sub, pt)} := {rhs};   // [{addr}] {pt.Comment}");
                    }
                    else
                    {
                        sb.AppendLine($"   // {TiaFolderLayout.AccessPath(sub, pt)} := \"实际输入\";   // {pt.Comment}");
                    }
                }
            }
            if (!anyIn) sb.AppendLine("   // 本工位模块暂无输入信号");
            sb.AppendLine();
            sb.AppendLine($"   // <USER-CODE-START: {p}_MapIn_Custom>");
            sb.AppendLine("   // 可在此区补充自定义现场输入映射或驱动器报文读入 (DPRD_DAT)，二次重新生成时 100% 自动保留！");
            sb.AppendLine($"   // <USER-CODE-END: {p}_MapIn_Custom>");
            sb.AppendLine("END_FUNCTION");
            sb.AppendLine();

            sb.AppendLine($"FUNCTION \"{TiaFolderLayout.MapOutFcName(sub)}\" : Void");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine("BEGIN");
            sb.AppendLine("   // =============================================================================");
            sb.AppendLine($"   // [{sub.Name}] 输出映射：隔离映射块 \"{db}\" → 现场实际输出 | {AppBranding.SupportTag}");
            sb.AppendLine("   // =============================================================================");
            bool anyOut = false;
            foreach (var act in sub.Actuators)
            {
                var pts = act.DoPoints.Concat(act.AoPoints).ToList();
                if (pts.Count == 0) continue;
                anyOut = true;
                sb.AppendLine($"   // ---- {act.Name} ({act.SymbolName}) ----");
                foreach (var pt in pts)
                {
                    if (!string.IsNullOrWhiteSpace(pt.PhysicalAddress))
                    {
                        string tagName = TiaTagTableXmlGenerator.ResolvePhysicalTagName(sub, pt);
                        string addr = TiaTagTableXmlGenerator.NormalizePhysicalAddress(pt.PhysicalAddress, pt.Direction);
                        string valExpr = (pt.InvertSignal && pt.Direction == IoDirection.DO)
                            ? $"NOT {TiaFolderLayout.AccessPath(sub, pt)}"
                            : TiaFolderLayout.AccessPath(sub, pt);
                        sb.AppendLine($"   \"{tagName}\" := {valExpr};   // [{addr}] {pt.Comment}");
                    }
                    else
                    {
                        sb.AppendLine($"   // \"实际输出\" := {TiaFolderLayout.AccessPath(sub, pt)};   // {pt.Comment}");
                    }
                }
            }
            if (!anyOut) sb.AppendLine("   // 本工位模块暂无输出信号");
            sb.AppendLine();
            sb.AppendLine($"   // <USER-CODE-START: {p}_MapOut_Custom>");
            sb.AppendLine("   // 可在此区补充自定义现场输出映射或驱动器报文写出 (DPWR_DAT)，二次重新生成时 100% 自动保留！");
            sb.AppendLine($"   // <USER-CODE-END: {p}_MapOut_Custom>");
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
            sb.Append(TiaFolderLayout.BuildSclHeader($"工位模块工艺自动步序块 FB_{prefix}_Sequence | {sub.Name} | 含单步/暂停/超时报警与受保护用户区"));
            sb.AppendLine($"FUNCTION_BLOCK \"FB_{prefix}_Sequence\"");
            sb.AppendLine("{ S7_Optimized_Access := 'TRUE' }");
            sb.AppendLine("VERSION : 0.1");
            sb.AppendLine(@"   VAR_INPUT 
      i_autoMode : Bool;      // 本工位有效自动模式
      i_start : Bool;         // 自动启动请求
      i_stop : Bool;          // 自动停止请求
      i_pause : Bool;         // 暂停保持 (TRUE=暂停在当前步)
      i_reset : Bool;         // 故障复位
      i_homed : Bool;         // 本工位已完成回原点 (安全前提)
      i_stationError : Bool;  // 本工位设备综合报警
   END_VAR
   VAR_OUTPUT 
      o_stepNumber : Int;     // 当前工艺步号
      o_running : Bool;       // 自动循环运行中
      o_stepError : Bool;     // 单步卡滞超时报警
   END_VAR
   VAR 
      statStep : Int := 0;
      statLastStep : Int := -1;
      instStepTimer {InstructionName := 'TON_TIME'; LibVersion := '1.0'} : TON_TIME;
      instStepWatchdog {InstructionName := 'TON_TIME'; LibVersion := '1.0'} : TON_TIME;
   END_VAR
BEGIN
   REGION 01_故障复位与退自动安全保护
      IF #i_reset THEN
         #o_stepError := FALSE;
      END_IF;

      IF NOT #i_autoMode OR #i_stationError THEN
         #statStep := 0;
         #o_running := FALSE;
      END_IF;
   END_REGION

   REGION 02_单步防卡滞超时看门狗 (运行态停在同一工艺步超过设定秒数则报警)
      #instStepWatchdog(
         IN := #o_running AND NOT #i_pause AND (#statStep > 0) AND (#statStep = #statLastStep),
         PT := T#30S
      );
      IF #instStepWatchdog.Q THEN
         #o_stepError := TRUE;
      END_IF;
      #statLastStep := #statStep;
   END_REGION

   REGION 03_核心工艺自动步序状态机 (二次生成 100% 保留以下保护区内手写代码)
      IF #i_pause THEN
         RETURN;
      END_IF;

      // <USER-CODE-START: " + prefix + @"_AutoSteps>
      CASE #statStep OF
         0: // 待机等待启动 (要求回原完成且无故障)
            #o_running := FALSE;
            IF #i_autoMode AND #i_start AND #i_homed AND NOT #i_stationError AND NOT #o_stepError THEN
               #statStep := 10;
            END_IF;

         10: // 工艺第 1 步（工程师在此编写工位核心动作）");

            var firstAct = sub.Actuators.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a.TemplateId) && templates.ContainsKey(a.TemplateId));
            if (firstAct != null)
            {
                string sym = QuickIoAllocator.SanitizeIdentifier(firstAct.SymbolName);
                sb.AppendLine($"            // 例: \"DB_HMI_{prefix}\".{sym}.cmdAutoWork := TRUE;   // 操作 [{firstAct.Name}]");
            }

            sb.AppendLine($@"            #o_running := TRUE;
            IF #i_stop THEN
               #statStep := 0;
            END_IF;

         20: // 工艺第 2 步
            IF #i_stop THEN
               #statStep := 0;
            ELSE
               #statStep := 10;
            END_IF;

         ELSE
            #statStep := 0;
      END_CASE;
      // <USER-CODE-END: {prefix}_AutoSteps>

      #o_stepNumber := #statStep;
   END_REGION
END_FUNCTION_BLOCK");
            return sb.ToString();
        }

        /// <summary>
        /// 生成工位工艺起手配套件：FC_StXX_Interlock (防撞互锁入口) + FB_StXX_Homing (标准一键回原状态机)
        /// </summary>
        public static string BuildStationHomingAndInterlockScl(SubDeviceConfig sub, IDictionary<string, ActuatorTemplate> templates)
        {
            string prefix = TiaFolderLayout.Prefix(sub);
            string hmiDb = TiaFolderLayout.HmiDbName(sub);
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"工位防撞互锁 {TiaFolderLayout.InterlockFcName(sub)} + 一键回原步序 FB_{prefix}_Homing | {sub.Name}"));

            // 1. FC_StXX_Interlock
            sb.AppendLine($@"FUNCTION ""{TiaFolderLayout.InterlockFcName(sub)}"" : Bool
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_eStopOk : Bool;       // 全线急停正常
   END_VAR
   VAR_TEMP 
      tempSafeOk : Bool;
   END_VAR
BEGIN
   #tempSafeOk := #i_eStopOk;

   // <USER-CODE-START: {prefix}_Interlock>
   // 在此编写本工位气缸/伺服/机器人之间的防撞安全前提，二次重新生成 100% 保留：
   // 例: IF NOT ""{hmiDb}"".Cyl_01.atHome THEN #tempSafeOk := FALSE; END_IF;
   // <USER-CODE-END: {prefix}_Interlock>

   ""{TiaFolderLayout.InterlockFcName(sub)}"" := #tempSafeOk;
END_FUNCTION
");

            // 2. FB_StXX_Homing
            sb.AppendLine($@"FUNCTION_BLOCK ""FB_{prefix}_Homing""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_cmdHome : Bool;       // 启动回原点脉冲/信号 (集中或单工位触发)
      i_eStopOk : Bool;       // 急停正常
      i_reset : Bool;         // 故障复位
      i_stationError : Bool;  // 本工位设备故障
   END_VAR
   VAR_OUTPUT 
      o_homed : Bool;         // 本工位回原点完成标志
      o_homing : Bool;        // 正在回原点执行中
      o_homeError : Bool;     // 回原点超时报警
      o_homeStep : Int;       // 当前回原步号
   END_VAR
   VAR 
      statStep : Int := 0;
      instHomeTimeout {{InstructionName := 'TON_TIME'; LibVersion := '1.0'}} : TON_TIME;
   END_VAR
BEGIN
   IF #i_reset THEN
      #o_homeError := FALSE;
   END_IF;

   IF NOT #i_eStopOk OR #i_stationError THEN
      #statStep := 0;
      #o_homing := FALSE;
      #o_homed := FALSE;
   END_IF;

   // <USER-CODE-START: {prefix}_HomingSteps>
   CASE #statStep OF
      0: // 待机等待一键回原命令
         #o_homing := FALSE;
         IF #i_cmdHome AND #i_eStopOk AND NOT #i_stationError AND NOT #o_homeError THEN
            #o_homed := FALSE;
            #o_homing := TRUE;
            #statStep := 10;
         END_IF;

      10: // 第 1 阶段：气缸/夹爪先缩回安全原位并确认全部原位到位（严防机械撞机！）");
            var cylConds = new List<string>();
            foreach (var act in sub.Actuators)
            {
                if (!string.IsNullOrWhiteSpace(act.TemplateId) && templates.TryGetValue(act.TemplateId, out var tpl) &&
                    string.Equals(tpl.UdtName, "typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
                {
                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdAutoWork := FALSE;   // [{act.Name}] 命令回原位");
                    cylConds.Add($"\"{hmiDb}\".{sym}.atHome");
                }
            }
            if (cylConds.Count > 0)
            {
                sb.AppendLine($"         IF {string.Join(" AND ", cylConds)} THEN");
                sb.AppendLine("            #statStep := 20;");
                sb.AppendLine("         END_IF;");
            }
            else
            {
                sb.AppendLine("         #statStep := 20;");
            }
            sb.AppendLine($@"

      20: // 第 2 阶段：伺服轴 / 运动报文轴 / 机器人回原点并确认回零完成");
            var axisConds = new List<string>();
            foreach (var act in sub.Actuators)
            {
                if (!string.IsNullOrWhiteSpace(act.TemplateId) && templates.TryGetValue(act.TemplateId, out var tpl) &&
                    (string.Equals(tpl.UdtName, "typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(tpl.UdtName, "typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase)))
                {
                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdPowerOn := TRUE;   // [{act.Name}] 保持使能");
                    sb.AppendLine($"         IF NOT \"{hmiDb}\".{sym}.isHomed THEN \"{hmiDb}\".{sym}.cmdHome := TRUE; END_IF;");
                    axisConds.Add($"\"{hmiDb}\".{sym}.isHomed");
                }
            }
            if (axisConds.Count > 0)
            {
                sb.AppendLine($"         IF {string.Join(" AND ", axisConds)} THEN");
                sb.AppendLine("            #statStep := 99;");
                sb.AppendLine("         END_IF;");
            }
            else
            {
                sb.AppendLine("         #statStep := 99;");
            }
            sb.AppendLine($@"

      99: // 回原点全部完成
         #o_homing := FALSE;
         #o_homed := TRUE;
         #statStep := 0;

      ELSE
         #statStep := 0;
   END_CASE;
   // <USER-CODE-END: {prefix}_HomingSteps>

   #instHomeTimeout(IN := #o_homing, PT := T#20S);
   IF #instHomeTimeout.Q THEN
      #o_homeError := TRUE;
      #o_homing := FALSE;
      #statStep := 0;
   END_IF;

   #o_homeStep := #statStep;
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
END_DATA_BLOCK

DATA_BLOCK ""{TiaFolderLayout.HomingInstDbName(sub)}""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
NON_RETAIN
""FB_{p}_Homing""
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
