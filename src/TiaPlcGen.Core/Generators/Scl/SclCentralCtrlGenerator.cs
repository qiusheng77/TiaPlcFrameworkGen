using System;
using System.Collections.Generic;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Scl
{
    /// <summary>
    /// 集中式报警 / 手动 / 自动 / 一键回原总控 SCL 生成器：
    /// 生成 DB_CentralCtrl [固定 DB100] 及双向同步块 FC_Central_PreSync / FC_Central_PostSync。
    /// 头部偏移严格恒定（Mode 偏移 0..5，Alarm.alarmWords[0..15] 256位精细报警字固定在偏移 10..41），
    /// 增删工位与设备绝不挪动威纶通和 C# 上位机的总控/报警地址！
    /// </summary>
    public static class SclCentralCtrlGenerator
    {
        public static string BuildCentralCtrlScl(PlcProjectConfig project, IDictionary<string, ActuatorTemplate> templates)
        {
            int centralDbNum = TiaFolderLayout.CentralDbNumber(project);
            var alarmCatalog = AlarmCatalogService.BuildAlarmCatalog(project, templates);
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"集中报警 / 手动 / 自动 / 回原总控 DB_CentralCtrl [固定 DB{centralDbNum}] + 256位精细报警同步"));

            // ---- 1. DB_CentralCtrl (非优化固定 DB100，头部 Mode 0..5 + Alarm 核心 6..41 绝对固定偏移!) ----
            sb.AppendLine(@"DATA_BLOCK ""DB_CentralCtrl""
{ S7_Optimized_Access := 'FALSE' }
VERSION : 0.1
NON_RETAIN
   VAR 
      Mode : Struct   // [固定偏移 0..5] 集中模式总控（统一影响全线手自动、启停、暂停、回原与一键复位）
         cmdAuto : Bool;                // DBX0.0 集中切换自动模式 (单周期自复位脉冲)
         cmdManual : Bool;              // DBX0.1 集中切换手动模式 (单周期自复位脉冲)
         cmdStart : Bool;               // DBX0.2 集中自动启动
         cmdStop : Bool;                // DBX0.3 集中停止
         cmdPause : Bool;               // DBX0.4 集中暂停保持
         cmdResetAll : Bool;            // DBX0.5 集中一键复位全部工位报警
         cmdHomeAll : Bool;             // DBX0.6 集中一键全线回原点
         eStopOk : Bool := TRUE;        // DBX0.7 全线急停正常信号
         inAuto : Bool;                 // DBX1.0 当前处于自动模式
         inManual : Bool;               // DBX1.1 当前处于手动模式
         allReady : Bool;               // DBX1.2 全线设备无报警就绪
         allHomed : Bool;               // DBX1.3 全线工位回原点完成
         anyAlarm : Bool;               // DBX1.4 全线综合报警标志
         allRunning : Bool;             // DBX1.5 全线自动运行中
         rsv1_6 : Bool;                 // DBX1.6
         rsv1_7 : Bool;                 // DBX1.7
         activeAlarmCount : Int;        // DBW2   当前活动报警总条数
         rsvModeWord : Int;             // DBW4   保留对齐字 (Mode 固定占用 6 字节: 0..5)
      END_STRUCT;
      Alarm : Struct   // [固定偏移 6..41] 256位精细离散报警字 (供威纶通/C#上位机零误差直接绑定!)
         anyAlarm : Bool;                        // DBX6.0 全线存在活动报警
         rsv6_1 : Bool;
         rsv6_2 : Bool;
         rsv6_3 : Bool;
         rsv6_4 : Bool;
         rsv6_5 : Bool;
         rsv6_6 : Bool;
         rsv6_7 : Bool;
         rsvByte7 : Byte;                        // DBB7   偶字节对齐
         alarmCount : Int;                       // DBW8   当前活动报警条数
         alarmWords : Array[0..15] of Word;      // DBW10..DBW40 连续 256 位精细离散报警字 (Bit0=急停, Bit1..N=精细故障原因)
      END_STRUCT;
      Auto : Struct   // [集中自动控制区] 按工位统一启停、回原与步序状态汇总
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
            homed : Bool;               // 工位回原点完成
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
                    string udt = tpl.UdtName.Trim('"');
                    if (udt.Equals("typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_Home : Bool;   // [{act.Name}] 手动缩回原位");
                        sb.AppendLine($"            {sym}_Work : Bool;   // [{act.Name}] 手动伸出动位");
                        mCnt += 2;
                    }
                    else if (udt.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_Start : Bool;  // [{act.Name}] 手动启动");
                        sb.AppendLine($"            {sym}_Stop : Bool;   // [{act.Name}] 手动停止");
                        sb.AppendLine($"            {sym}_JogFwd : Bool; // [{act.Name}] 手动正向点动");
                        sb.AppendLine($"            {sym}_JogRev : Bool; // [{act.Name}] 手动反向点动");
                        mCnt += 4;
                    }
                    else if (udt.Equals("typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase) ||
                             udt.Equals("typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_PowerOn : Bool; // [{act.Name}] 伺服/驱动上使能");
                        sb.AppendLine($"            {sym}_Home : Bool;    // [{act.Name}] 回原点");
                        sb.AppendLine($"            {sym}_JogFwd : Bool;  // [{act.Name}] 正向点动");
                        sb.AppendLine($"            {sym}_JogRev : Bool;  // [{act.Name}] 反向点动");
                        sb.AppendLine($"            {sym}_MoveAbs : Bool; // [{act.Name}] 绝对定位触发");
                        mCnt += 5;
                    }
                    else if (udt.Equals("typeAnalogCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_SimEn : Bool;  // [{act.Name}] 软件仿真模式开关");
                        mCnt += 1;
                    }
                    else if (udt.Equals("typeProcessCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_Enable : Bool; // [{act.Name}] 使能控制回路/计数");
                        sb.AppendLine($"            {sym}_Reset : Bool;  // [{act.Name}] 数值/积分清零");
                        mCnt += 2;
                    }
                    else if (udt.Equals("typeDeviceAuxCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"            {sym}_Trig : Bool;   // [{act.Name}] 手动触发/测试");
                        sb.AppendLine($"            {sym}_Clear : Bool;  // [{act.Name}] 消音/统计清零");
                        mCnt += 2;
                    }
                    else if (udt.Equals("typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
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

            sb.AppendLine("      AlarmDetail : Struct   // [逐设备故障码明细监视区]");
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

   REGION 03_集中手动指令分发至各工位独立 DB_HMI_StXX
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
                    string udt = tpl.UdtName.Trim('"');
                    if (udt.Equals("typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Home THEN \"{hmiDb}\".{sym}.cmdManualHome := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Home := FALSE; END_IF;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Work THEN \"{hmiDb}\".{sym}.cmdManualWork := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Work := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                    else if (udt.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Start THEN \"{hmiDb}\".{sym}.cmdManualStart := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Start := FALSE; END_IF;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Stop THEN \"{hmiDb}\".{sym}.cmdManualStop := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Stop := FALSE; END_IF;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdManualJogFwd := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogFwd;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdManualJogRev := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogRev;");
                        anyManualLine = true;
                    }
                    else if (udt.Equals("typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase) ||
                             udt.Equals("typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdPowerOn := \"DB_CentralCtrl\".Manual.{p}.{sym}_PowerOn;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdHome := \"DB_CentralCtrl\".Manual.{p}.{sym}_Home;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdJogFwd := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogFwd;");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdJogRev := \"DB_CentralCtrl\".Manual.{p}.{sym}_JogRev;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_MoveAbs THEN \"{hmiDb}\".{sym}.cmdMoveAbs := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_MoveAbs := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                    else if (udt.Equals("typeAnalogCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdSimEnable := \"DB_CentralCtrl\".Manual.{p}.{sym}_SimEn;");
                        anyManualLine = true;
                    }
                    else if (udt.Equals("typeProcessCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.cmdEnable := \"DB_CentralCtrl\".Manual.{p}.{sym}_Enable;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Reset THEN \"{hmiDb}\".{sym}.cmdResetValue := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Reset := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                    else if (udt.Equals("typeDeviceAuxCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Trig THEN \"{hmiDb}\".{sym}.cmdTrigger := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Trig := FALSE; END_IF;");
                        sb.AppendLine($"         IF \"DB_CentralCtrl\".Manual.{p}.{sym}_Clear THEN \"{hmiDb}\".{sym}.cmdMuteOrClear := TRUE; \"DB_CentralCtrl\".Manual.{p}.{sym}_Clear := FALSE; END_IF;");
                        anyManualLine = true;
                    }
                    else if (udt.Equals("typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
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

            // ---- 3. FC_Central_PostSync (严格按 AlarmCatalogService 逐条精细位报警汇总!) ----
            sb.AppendLine(@"FUNCTION ""FC_Central_PostSync"" : Void
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_TEMP 
      tempAlarmCnt : Int;
      tempAnyRun : Bool;
      tempAllHomed : Bool;
      tempIdx : Int;
   END_VAR
BEGIN
   REGION 01_初始化 256 位精细报警字与状态汇总变量
      #tempAlarmCnt := 0;
      #tempAnyRun := FALSE;
      #tempAllHomed := TRUE;
      FOR #tempIdx := 0 TO 15 DO
         ""DB_CentralCtrl"".Alarm.alarmWords[#tempIdx] := 16#0000;
      END_FOR;
   END_REGION

   REGION 02_刷新各工位步序、回原与设备故障码明细");
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                string hmiDb = TiaFolderLayout.HmiDbName(sub);
                string devInstDb = TiaFolderLayout.DevicesInstDbName(sub);
                string homeInstDb = TiaFolderLayout.HomingInstDbName(sub);
                string seqInstDb = TiaFolderLayout.SequenceInstDbName(sub);

                sb.AppendLine($"      // ---- {sub.Name} ({p}) ----");
                sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.homed := \"{homeInstDb}\".o_homed;");
                sb.AppendLine($"      #tempAllHomed := #tempAllHomed AND \"{homeInstDb}\".o_homed;");
                if (sub.GenerateSequenceBlock)
                {
                    sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.stepNumber := \"{seqInstDb}\".o_stepNumber;");
                    sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.running := \"{seqInstDb}\".o_running;");
                    sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.hasError := \"{devInstDb}\".o_stationError OR \"{homeInstDb}\".o_homeError OR \"{seqInstDb}\".o_stepError;");
                    sb.AppendLine($"      #tempAnyRun := #tempAnyRun OR \"{seqInstDb}\".o_running;");
                }
                else
                {
                    sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.hasError := \"{devInstDb}\".o_stationError OR \"{homeInstDb}\".o_homeError;");
                }

                foreach (var act in sub.Actuators)
                {
                    if (string.IsNullOrWhiteSpace(act.TemplateId) || !templates.TryGetValue(act.TemplateId, out var tpl) || string.IsNullOrWhiteSpace(tpl.UdtName))
                        continue;
                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    string errField = string.IsNullOrWhiteSpace(tpl.ErrorStatusField) ? "error" : tpl.ErrorStatusField;
                    bool hasErrCode = !string.IsNullOrWhiteSpace(tpl.UdtSclContent) && tpl.UdtSclContent.IndexOf("errorCode", StringComparison.OrdinalIgnoreCase) >= 0;
                    sb.AppendLine($"      \"DB_CentralCtrl\".AlarmDetail.{p}.{sym}_Err := \"{hmiDb}\".{sym}.{errField};");
                    if (hasErrCode)
                        sb.AppendLine($"      \"DB_CentralCtrl\".AlarmDetail.{p}.{sym}_Code := \"{hmiDb}\".{sym}.errorCode;");
                }
            }

            sb.AppendLine(@"   END_REGION

   REGION 03_逐条置位 256 位精细离散报警字 (与威纶通事件表 / C# 上位机字典 100% 严格一致!)");
            foreach (var alm in alarmCatalog)
            {
                sb.AppendLine($"      // {alm.AlarmCode} [{alm.S7AbsoluteBitAddress}] {alm.Message}");
                sb.AppendLine($"      IF {alm.SclTriggerCondition} THEN");
                sb.AppendLine($"         \"DB_CentralCtrl\".Alarm.alarmWords[{alm.WordIndex}] := \"DB_CentralCtrl\".Alarm.alarmWords[{alm.WordIndex}] OR 16#{alm.WordMask:X4};");
                sb.AppendLine("         #tempAlarmCnt := #tempAlarmCnt + 1;");
                sb.AppendLine("      END_IF;");
            }

            sb.AppendLine(@"   END_REGION

   REGION 04_刷新全线总控综合状态
      ""DB_Sys"".sys.globalError                := (#tempAlarmCnt > 0);
      ""DB_CentralCtrl"".Alarm.alarmCount       := #tempAlarmCnt;
      ""DB_CentralCtrl"".Alarm.anyAlarm         := (#tempAlarmCnt > 0);
      ""DB_CentralCtrl"".Mode.activeAlarmCount  := #tempAlarmCnt;
      ""DB_CentralCtrl"".Mode.anyAlarm          := (#tempAlarmCnt > 0);
      ""DB_CentralCtrl"".Mode.inAuto            := ""DB_Sys"".sys.inAutoMode;
      ""DB_CentralCtrl"".Mode.inManual          := ""DB_Sys"".sys.inManualMode;
      ""DB_CentralCtrl"".Mode.allHomed          := #tempAllHomed;
      ""DB_CentralCtrl"".Mode.allReady          := ""DB_Sys"".sys.eStopOk AND (#tempAlarmCnt = 0);
      ""DB_CentralCtrl"".Mode.allRunning        := #tempAnyRun;
      ""DB_CentralCtrl"".Auto.allRunning        := #tempAnyRun;
   END_REGION

   REGION 05_脉冲型总控指令单周期消费后自动清零 (彻底杜绝切换模式与停机死锁!)
      ""DB_CentralCtrl"".Mode.cmdAuto           := FALSE;
      ""DB_CentralCtrl"".Mode.cmdManual         := FALSE;
      ""DB_CentralCtrl"".Mode.cmdStart          := FALSE;
      ""DB_CentralCtrl"".Mode.cmdStop           := FALSE;
      ""DB_CentralCtrl"".Mode.cmdResetAll       := FALSE;
      ""DB_CentralCtrl"".Mode.cmdHomeAll        := FALSE;
      ""DB_CentralCtrl"".Auto.cmdAllStart       := FALSE;
      ""DB_CentralCtrl"".Auto.cmdAllStop        := FALSE;");
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.cmdStart := FALSE;");
                sb.AppendLine($"      \"DB_CentralCtrl\".Auto.{p}.cmdStop := FALSE;");
            }
            sb.AppendLine(@"   END_REGION
END_FUNCTION");
            return sb.ToString();
        }
    }
}
