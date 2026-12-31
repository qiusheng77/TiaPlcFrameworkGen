using System;
using System.Collections.Generic;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Scl
{
    /// <summary>
    /// 集中式报警 / 手动 / 自动总控 SCL 生成器：
    /// 生成 DB_CentralCtrl [固定 DB100] 及双向同步块 FC_Central_PreSync / FC_Central_PostSync。
    /// 各工位仍保留独立 DB_IO_StXX / DB_HMI_StXX，但可通过本集中总控块一处影响全线手自动、一键复位及集中汇总全部报警！
    /// </summary>
    public static class SclCentralCtrlGenerator
    {
        public static string BuildCentralCtrlScl(PlcProjectConfig project, IDictionary<string, ActuatorTemplate> templates)
        {
            int centralDbNum = TiaFolderLayout.CentralDbNumber(project);
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"集中报警 / 手动 / 自动总控数据块 DB_CentralCtrl [固定 DB{centralDbNum}] + 同步块 FC_Central_PreSync / PostSync"));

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
                    else if (string.Equals(udt, "typeProcessCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_Enable : Bool; // [{act.Name}] 使能控制回路/计数");
                        sb.AppendLine($"            {sym}_Reset : Bool;  // [{act.Name}] 数值/积分清零");
                        mCnt += 2;
                    }
                    else if (string.Equals(udt, "typeDeviceAuxCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_Trig : Bool;   // [{act.Name}] 手动触发/测试");
                        sb.AppendLine($"            {sym}_Clear : Bool;  // [{act.Name}] 消音/统计清零");
                        mCnt += 2;
                    }
                    else if (string.Equals(udt, "typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_PowerOn : Bool; // [{act.Name}] 驱动上使能");
                        sb.AppendLine($"            {sym}_Home : Bool;    // [{act.Name}] 主动回原点");
                        sb.AppendLine($"            {sym}_JogFwd : Bool;  // [{act.Name}] 正向点动");
                        sb.AppendLine($"            {sym}_JogRev : Bool;  // [{act.Name}] 反向点动");
                        sb.AppendLine($"            {sym}_MoveAbs : Bool; // [{act.Name}] 绝对定位触发");
                        mCnt += 5;
                    }
                    else if (string.Equals(udt, "typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_Enable : Bool;  // [{act.Name}] 机器人远程使能");
                        sb.AppendLine($"            {sym}_Start : Bool;   // [{act.Name}] 下发当前任务");
                        sb.AppendLine($"            {sym}_SafeHome : Bool;// [{act.Name}] 回安全原点");
                        mCnt += 3;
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

            // ---- 2. FC_Central_PreSync ----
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
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdSimEnable := \"DB_CentralCtrl\".Manual.{p}.{sym}_SimEn;");
                        anyManualLine = true;
                    }
                    else if (string.Equals(udt, "typeProcessCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdEnable := \"DB_CentralCtrl\".Manual.{p}.{sym}_Enable;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Reset THEN \"{hmiDb}\".{sym}.cmdResetValue := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Reset := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                    else if (string.Equals(udt, "typeDeviceAuxCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Trig THEN \"{hmiDb}\".{sym}.cmdTrigger := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Trig := FALSE; END_IF;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Clear THEN \"{hmiDb}\".{sym}.cmdMuteOrClear := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Clear := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                    else if (string.Equals(udt, "typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdPowerOn := \"DB_CentralCtrl\".Manual.{p}.{sym}_PowerOn;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdHome := \"DB_CentralCtrl\".Manual.{p}.{sym}_Home;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdJogFwd := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogFwd;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdJogRev := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogRev;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_MoveAbs THEN \"{hmiDb}\".{sym}.cmdMoveAbs := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_MoveAbs := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                    else if (string.Equals(udt, "typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdEnable := \"DB_CentralCtrl\".Manual.{p}.{sym}_Enable;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Start THEN \"{hmiDb}\".{sym}.cmdStartTask := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Start := FALSE; END_IF;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_SafeHome THEN \"{hmiDb}\".{sym}.cmdGoSafeHome := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_SafeHome := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                }
            }
            if (!anyManualLine) sb.AppendLine("         ;");
            sb.AppendLine(@"      END_IF;
   END_REGION
END_FUNCTION
");

            // ---- 3. FC_Central_PostSync ----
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
    }
}
