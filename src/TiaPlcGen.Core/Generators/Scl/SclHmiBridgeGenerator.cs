using System;
using System.Collections.Generic;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Scl
{
    /// <summary>
    /// HMI 中间变量桥接层 SCL 代码生成器：
    /// 1. 02_Types_HmiBridge.scl：固定偶数对齐的 UDT（typeHmiCylSlot=12B, typeHmiAxisSlot=40B），保证非优化 DB300 零偏移漂移；
    /// 2. 57_HmiBridge.scl：固定非优化 DATA_BLOCK "DB_HMI_Bridge" [DB300] + "FC_HMI_BridgeSync" 双向同步函数；
    ///    - 将各工位隔离块 DB_IO_StXX 汇总至 DB_HMI_Bridge.IoMonitor（供 HMI IO 监控页读取，绝不碰物理 %I/%Q！）
    ///    - 将 CY01..CY50 / NZ01..NZ20 / M01..M32 槽位双向桥接至各工位 DB_HMI_StXX
    ///    - 保留 // <USER-CODE-START: HMI_Bridge_Custom> 受保护区用于用户自定义中间变量扩展！
    /// </summary>
    public static class SclHmiBridgeGenerator
    {
        public static string BuildHmiBridgeTypesScl()
        {
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader("HMI 中间变量固定槽位数据类型 (typeHmiCylSlot=12B / typeHmiAxisSlot=40B，严禁增删字段破坏偏移)"));
            sb.AppendLine(@"TYPE ""typeHmiCylSlot""
VERSION : 0.1
   STRUCT
      cmdToWork : Bool;      // +0.0 HMI 手动动位/伸出/吸气命令
      cmdToHome : Bool;      // +0.1 HMI 手动原位/缩回/吹气命令
      shieldSensor : Bool;   // +0.2 HMI 传感器/负压屏蔽开关
      rsv03 : Bool;          // +0.3
      rsv04 : Bool;          // +0.4
      rsv05 : Bool;          // +0.5
      rsv06 : Bool;          // +0.6
      rsv07 : Bool;          // +0.7
      atHome : Bool;         // +1.0 原位反馈指示
      atWork : Bool;         // +1.1 动位/吸附到位反馈指示
      hasError : Bool;       // +1.2 动作超时或限位冲突报警
      outToWork : Bool;      // +1.3 动位电磁阀输出指示
      outToHome : Bool;      // +1.4 原位电磁阀输出指示
      rsv15 : Bool;          // +1.5
      rsv16 : Bool;          // +1.6
      rsv17 : Bool;          // +1.7
      errorCode : Int;       // +2   详细故障码 (1=动位超时,2=原位超时,3=双限位冲突)
      delayWorkMs : Int;     // +4   动位/吸气到位延时 (ms)
      delayHomeMs : Int;     // +6   原位/断气到位延时 (ms)
      timeoutSec : Int;      // +8   动作超时设定 (s)
      rsvWord : Int;         // +10  保留对齐 (总长精确 12 字节)
   END_STRUCT;
END_TYPE

TYPE ""typeHmiAxisSlot""
VERSION : 0.1
   STRUCT
      cmdEnable : Bool;       // +0.0 HMI 使能/启停命令
      cmdHome : Bool;         // +0.1 HMI 找原点命令
      cmdJogFwd : Bool;       // +0.2 HMI 正向点动 JOG+
      cmdJogRev : Bool;       // +0.3 HMI 反向点动 JOG-
      cmdMoveAbs : Bool;      // +0.4 HMI 绝对定位触发
      cmdStop : Bool;         // +0.5 HMI 停止命令
      cmdReset : Bool;        // +0.6 HMI 轴故障复位
      cmdBrakeRelease : Bool; // +0.7 HMI 抱闸释放命令
      enabled : Bool;         // +1.0 已使能/运行中指示
      homed : Bool;           // +1.1 原点已建立指示
      busy : Bool;            // +1.2 运动执行中指示
      inPos : Bool;           // +1.3 定位到达指示
      hasError : Bool;        // +1.4 驱动器/过载故障指示
      limitPos : Bool;        // +1.5 正限位触发指示
      limitNeg : Bool;        // +1.6 负限位触发指示
      brakeReleased : Bool;   // +1.7 抱闸释放状态
      errorCode : Int;        // +2   驱动故障码
      selectedPointNo : Int;  // +4   当前选中教导点位号 (1..10)
      cmdTeachPoint : Bool;   // +6.0 示教写入当前位置按钮
      rsv61 : Bool;           // +6.1
      rsv62 : Bool;           // +6.2
      rsv63 : Bool;           // +6.3
      rsv64 : Bool;           // +6.4
      rsv65 : Bool;           // +6.5
      rsv66 : Bool;           // +6.6
      rsv67 : Bool;           // +6.7
      rsvByte7 : Byte;        // +7   字节对齐
      actPos : Real;          // +8   当前实际位置 / 当前速度
      actVel : Real;          // +12  当前实际速度
      actTorque : Real;       // +16  当前实时转矩 (%)
      targetPos : Real;       // +20  手动/自动目标位置
      targetVel : Real;       // +24  目标定位速度
      jogVel : Real;          // +28  手动点动速度
      pointEditPos : Real;    // +32  选中点位编辑坐标
      rsvReal : Real;         // +36  保留对齐 (总长精确 40 字节)
   END_STRUCT;
END_TYPE");
            return sb.ToString();
        }

        public static string BuildHmiBridgeScl(PlcProjectConfig project, IDictionary<string, ActuatorTemplate> templates)
        {
            var map = HmiIntermediateMapService.BuildIntermediateMap(project, templates);
            int bridgeDb = map.BridgeDbNumber;

            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"HMI 统一中间变量桥接块 DB_HMI_Bridge [固定 DB{bridgeDb}] 与同步函数 FC_HMI_BridgeSync（零物理IO直连！）"));

            // ---- 1. DATA_BLOCK "DB_HMI_Bridge" (非优化，精确 2640 字节固定偏移地图!) ----
            sb.AppendLine(@"DATA_BLOCK ""DB_HMI_Bridge""
{ S7_Optimized_Access := 'FALSE' }
VERSION : 0.1
NON_RETAIN
   VAR
      Sys : Struct   // [固定偏移 0..63] 全线系统总控、状态、产能与配方中间区
         cmdAuto : Bool;          // DBX0.0  全线切换自动
         cmdManual : Bool;        // DBX0.1  全线切换手动
         cmdStart : Bool;         // DBX0.2  全线启动
         cmdStop : Bool;          // DBX0.3  全线停止
         cmdPause : Bool;         // DBX0.4  全线暂停
         cmdResetAll : Bool;      // DBX0.5  一键复位报警
         cmdHomeAll : Bool;       // DBX0.6  一键全线回原点
         cmdBuzzerMute : Bool;    // DBX0.7  蜂鸣器消音
         inAuto : Bool;           // DBX1.0  当前自动模式指示
         inManual : Bool;         // DBX1.1  当前手动模式指示
         allReady : Bool;         // DBX1.2  全线无故障就绪
         allHomed : Bool;         // DBX1.3  全线已回原点
         anyAlarm : Bool;         // DBX1.4  全线存在报警
         allRunning : Bool;       // DBX1.5  全线自动运行中
         eStopOk : Bool;          // DBX1.6  急停回路正常
         commHeartbeat : Bool;    // DBX1.7  1Hz 通讯心跳
         activeAlarmCount : Int;  // DBW2    当前活动报警数
         currentRecipeId : Int := 1;   // DBW4    当前配方号 (1..16)
         globalSpeedPct : Int := 100;  // DBW6    全局速度倍率 (%)
         machineStateCode : Int;       // DBW8    状态码 (0待机/1回原/2运行/3暂停/4报警)
         activeStationCount : Int;     // DBW10   工位总数
         prodTotalCount : DInt;        // DBD12   累计生产总数
         prodOkCount : DInt;           // DBD16   良品计数
         prodNgCount : DInt;           // DBD20   不良品计数
         cycleTimeSec : Real;          // DBD24   单件节拍 (s)
         plcScanHeartCnt : DInt;       // DBD28   PLC 心跳累加器
         rsvSys : Array[0..15] of Word;// DBW32..62 预留对齐 (Sys总计64字节)
      END_STRUCT;
      IoMonitor : Struct   // [固定偏移 64..319] 全机 IO 监控中间区 (从 DB_IO_StXX 映射，HMI 绝不直读物理 %I/%Q!)
         diBits : Array[0..255] of Bool;        // DBX64.0..95.7   256路 DI 监控中间位
         doBits : Array[0..255] of Bool;        // DBX96.0..127.7  256路 DO 监控中间位
         aiRaw : Array[0..31] of Int;           // DBW128..190     32路 AI 监控中间字
         aoRaw : Array[0..31] of Int;           // DBW192..254     32路 AO 监控中间字
         diForceShield : Array[0..255] of Bool; // DBX256.0..287.7 256路 DI 屏蔽中间位
         rsvIo : Array[0..15] of Word;          // DBW288..318     预留对齐 (IoMonitor总计256字节)
      END_STRUCT;
      CylSlots : Array[1..50] of ""typeHmiCylSlot"";     // [固定偏移 320..919]   CY01..CY50 气缸固定槽位 (50×12B)
      NozzleSlots : Array[1..20] of ""typeHmiCylSlot"";  // [固定偏移 920..1159]  NZ01..NZ20 吸嘴固定槽位 (20×12B)
      AxisSlots : Array[1..32] of ""typeHmiAxisSlot"";   // [固定偏移 1160..2439] M01..M32 马达/伺服固定槽位 (32×40B)
      Custom : Struct   // [固定偏移 2440..2639] 工程师自定义中间变量扩展区
         customBool : Array[0..63] of Bool;  // DBX2440.0..2447.7
         customInt : Array[0..31] of Int;    // DBW2448..2510
         customReal : Array[0..31] of Real;  // DBD2512..2636
      END_STRUCT;
   END_VAR
BEGIN
END_DATA_BLOCK
");

            // ---- 2. FUNCTION "FC_HMI_BridgeSync" ----
            sb.AppendLine(@"FUNCTION ""FC_HMI_BridgeSync"" : Void
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_TEMP
      tempPtIdx : Int;
   END_VAR
BEGIN
   // =============================================================================
   // 1. 系统总控中间区双向桥接 (DB_HMI_Bridge.Sys <-> DB_CentralCtrl / DB_Param_Retain)
   // =============================================================================
   IF ""DB_HMI_Bridge"".Sys.cmdAuto THEN
      ""DB_CentralCtrl"".Mode.cmdAuto := TRUE;
      ""DB_HMI_Bridge"".Sys.cmdAuto := FALSE;
   END_IF;
   IF ""DB_HMI_Bridge"".Sys.cmdManual THEN
      ""DB_CentralCtrl"".Mode.cmdManual := TRUE;
      ""DB_HMI_Bridge"".Sys.cmdManual := FALSE;
   END_IF;
   IF ""DB_HMI_Bridge"".Sys.cmdStart THEN
      ""DB_CentralCtrl"".Mode.cmdStart := TRUE;
      ""DB_HMI_Bridge"".Sys.cmdStart := FALSE;
   END_IF;
   IF ""DB_HMI_Bridge"".Sys.cmdStop THEN
      ""DB_CentralCtrl"".Mode.cmdStop := TRUE;
      ""DB_HMI_Bridge"".Sys.cmdStop := FALSE;
   END_IF;
   ""DB_CentralCtrl"".Mode.cmdPause := ""DB_HMI_Bridge"".Sys.cmdPause;
   IF ""DB_HMI_Bridge"".Sys.cmdResetAll THEN
      ""DB_CentralCtrl"".Mode.cmdResetAll := TRUE;
      ""DB_HMI_Bridge"".Sys.cmdResetAll := FALSE;
   END_IF;
   IF ""DB_HMI_Bridge"".Sys.cmdHomeAll THEN
      ""DB_CentralCtrl"".Mode.cmdHomeAll := TRUE;
      ""DB_HMI_Bridge"".Sys.cmdHomeAll := FALSE;
   END_IF;

   // 状态反馈同步至 HMI 中间区
   ""DB_HMI_Bridge"".Sys.inAuto := ""DB_CentralCtrl"".Mode.inAuto;
   ""DB_HMI_Bridge"".Sys.inManual := ""DB_CentralCtrl"".Mode.inManual;
   ""DB_HMI_Bridge"".Sys.allReady := ""DB_CentralCtrl"".Mode.allReady;
   ""DB_HMI_Bridge"".Sys.allHomed := ""DB_CentralCtrl"".Mode.allHomed;
   ""DB_HMI_Bridge"".Sys.anyAlarm := ""DB_CentralCtrl"".Mode.anyAlarm;
   ""DB_HMI_Bridge"".Sys.allRunning := ""DB_CentralCtrl"".Mode.allRunning;
   ""DB_HMI_Bridge"".Sys.eStopOk := ""DB_CentralCtrl"".Mode.eStopOk;
   ""DB_HMI_Bridge"".Sys.commHeartbeat := ""DB_Sys"".sys.pulse1Hz;
   ""DB_HMI_Bridge"".Sys.activeAlarmCount := ""DB_CentralCtrl"".Mode.activeAlarmCount;
   ""DB_HMI_Bridge"".Sys.activeStationCount := " + project.SubDevices.Count + @";
   ""DB_HMI_Bridge"".Sys.plcScanHeartCnt := ""DB_HMI_Bridge"".Sys.plcScanHeartCnt + 1;

   IF ""DB_CentralCtrl"".Mode.anyAlarm THEN
      ""DB_HMI_Bridge"".Sys.machineStateCode := 4;
   ELSIF ""DB_CentralCtrl"".Mode.cmdPause THEN
      ""DB_HMI_Bridge"".Sys.machineStateCode := 3;
   ELSIF ""DB_CentralCtrl"".Mode.allRunning THEN
      ""DB_HMI_Bridge"".Sys.machineStateCode := 2;
   ELSE
      ""DB_HMI_Bridge"".Sys.machineStateCode := 0;
   END_IF;

   // 配方号与全局速度倍率双向同步至断电保持块 DB_Param_Retain [DB150]
   IF ""DB_HMI_Bridge"".Sys.currentRecipeId >= 1 AND ""DB_HMI_Bridge"".Sys.currentRecipeId <= 16 THEN
      ""DB_Param_Retain"".Recipe.currentRecipeId := ""DB_HMI_Bridge"".Sys.currentRecipeId;
   END_IF;
   IF ""DB_HMI_Bridge"".Sys.globalSpeedPct >= 10 AND ""DB_HMI_Bridge"".Sys.globalSpeedPct <= 100 THEN
      ""DB_Param_Retain"".Recipe.globalSpeedPct := ""DB_HMI_Bridge"".Sys.globalSpeedPct;
   END_IF;
");

            // ---- 2. IO 监控中间区单向汇总 (DB_IO_StXX -> DB_HMI_Bridge.IoMonitor，严格零物理 IO!) ----
            sb.AppendLine("   // =============================================================================");
            sb.AppendLine("   // 2. 全机隔离 IO 监控汇总 (DB_IO_StXX -> DB_HMI_Bridge.IoMonitor，严禁直连物理 %I/%Q!)");
            sb.AppendLine("   // =============================================================================");
            foreach (var di in map.DiBindings)
                sb.AppendLine($"   \"DB_HMI_Bridge\".IoMonitor.diBits[{di.SlotIndex}] := {di.IsolatedDbPath};   // [{di.SlotCode}] {di.Station.Name}-{di.Point.Comment}");
            foreach (var dq in map.DoBindings)
                sb.AppendLine($"   \"DB_HMI_Bridge\".IoMonitor.doBits[{dq.SlotIndex}] := {dq.IsolatedDbPath};   // [{dq.SlotCode}] {dq.Station.Name}-{dq.Point.Comment}");
            foreach (var ai in map.AiBindings)
                sb.AppendLine($"   \"DB_HMI_Bridge\".IoMonitor.aiRaw[{ai.SlotIndex}] := {ai.IsolatedDbPath};   // [{ai.SlotCode}] {ai.Station.Name}-{ai.Point.Comment}");
            foreach (var ao in map.AoBindings)
                sb.AppendLine($"   \"DB_HMI_Bridge\".IoMonitor.aoRaw[{ao.SlotIndex}] := {ao.IsolatedDbPath};   // [{ao.SlotCode}] {ao.Station.Name}-{ao.Point.Comment}");
            sb.AppendLine();

            // ---- 3. 气缸槽位 CY01..CY50 双向桥接 ----
            if (map.CylSlots.Count > 0)
            {
                sb.AppendLine("   // =============================================================================");
                sb.AppendLine("   // 3. 气缸固定槽位双向桥接 (DB_HMI_Bridge.CylSlots[k] <-> DB_HMI_StXX)");
                sb.AppendLine("   // =============================================================================");
                foreach (var c in map.CylSlots)
                {
                    sb.AppendLine($"   // [{c.SlotCode}] {c.Station.Name} - {c.Actuator.Name}");
                    sb.AppendLine($"   IF \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].cmdToWork THEN {c.HmiDbPath}.cmdManualWork := TRUE; \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].cmdToWork := FALSE; END_IF;");
                    sb.AppendLine($"   IF \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].cmdToHome THEN {c.HmiDbPath}.cmdManualHome := TRUE; \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].cmdToHome := FALSE; END_IF;");
                    sb.AppendLine($"   {c.HmiDbPath}.bypassSensor := \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].shieldSensor;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].atHome := {c.HmiDbPath}.atHome;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].atWork := {c.HmiDbPath}.atWork;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].hasError := {c.HmiDbPath}.error;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].outToWork := {c.HmiDbPath}.outWorkState;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].outToHome := {c.HmiDbPath}.outHomeState;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].errorCode := {c.HmiDbPath}.errorCode;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".CylSlots[{c.SlotIndex}].timeoutSec := {c.HmiDbPath}.timeoutSec;");
                }
                sb.AppendLine();
            }

            // ---- 4. 吸嘴槽位 NZ01..NZ20 双向桥接 ----
            if (map.NozzleSlots.Count > 0)
            {
                sb.AppendLine("   // =============================================================================");
                sb.AppendLine("   // 4. 真空吸嘴固定槽位双向桥接 (DB_HMI_Bridge.NozzleSlots[k] <-> DB_HMI_StXX)");
                sb.AppendLine("   // =============================================================================");
                foreach (var n in map.NozzleSlots)
                {
                    sb.AppendLine($"   // [{n.SlotCode}] {n.Station.Name} - {n.Actuator.Name}");
                    sb.AppendLine($"   IF \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].cmdToWork THEN {n.HmiDbPath}.cmdManualWork := TRUE; \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].cmdToWork := FALSE; END_IF;");
                    sb.AppendLine($"   IF \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].cmdToHome THEN {n.HmiDbPath}.cmdManualHome := TRUE; \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].cmdToHome := FALSE; END_IF;");
                    sb.AppendLine($"   {n.HmiDbPath}.bypassSensor := \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].shieldSensor;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].atHome := {n.HmiDbPath}.atHome;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].atWork := {n.HmiDbPath}.atWork;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].hasError := {n.HmiDbPath}.error;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].outToWork := {n.HmiDbPath}.outWorkState;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].outToHome := {n.HmiDbPath}.outHomeState;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].errorCode := {n.HmiDbPath}.errorCode;");
                    sb.AppendLine($"   \"DB_HMI_Bridge\".NozzleSlots[{n.SlotIndex}].timeoutSec := {n.HmiDbPath}.timeoutSec;");
                }
                sb.AppendLine();
            }

            // ---- 5. 马达/伺服轴槽位 M01..M32 双向桥接 (严格对齐真实 UDT 成员 + 16点位在线示教回读!) ----
            if (map.AxisSlots.Count > 0)
            {
                sb.AppendLine("   // =============================================================================");
                sb.AppendLine("   // 5. 马达/变频/伺服轴固定槽位双向桥接 (DB_HMI_Bridge.AxisSlots[k] <-> DB_HMI_StXX / DB_Param_Retain)");
                sb.AppendLine("   // =============================================================================");
                foreach (var a in map.AxisSlots)
                {
                    string udt = (a.Template?.UdtName ?? string.Empty).Trim('"');
                    string stP = a.StationPrefix;
                    string sym = QuickIoAllocator.SanitizeIdentifier(a.Actuator.SymbolName);
                    string slotRef = $"\"DB_HMI_Bridge\".AxisSlots[{a.SlotIndex}]";

                    sb.AppendLine($"   // [{a.SlotCode}] {a.Station.Name} - {a.Actuator.Name} ({udt})");
                    if (udt.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   IF {slotRef}.cmdEnable THEN {a.HmiDbPath}.cmdManualStart := TRUE; {a.HmiDbPath}.cmdManualStop := FALSE; {slotRef}.cmdEnable := FALSE; END_IF;");
                        sb.AppendLine($"   IF {slotRef}.cmdStop THEN {a.HmiDbPath}.cmdManualStop := TRUE; {a.HmiDbPath}.cmdManualStart := FALSE; {slotRef}.cmdStop := FALSE; END_IF;");
                        sb.AppendLine($"   IF {slotRef}.cmdReset THEN \"DB_CentralCtrl\".Mode.cmdResetAll := TRUE; {slotRef}.cmdReset := FALSE; END_IF;");
                        sb.AppendLine($"   {a.HmiDbPath}.cmdManualJogFwd := {slotRef}.cmdJogFwd;");
                        sb.AppendLine($"   {a.HmiDbPath}.cmdManualJogRev := {slotRef}.cmdJogRev;");
                        sb.AppendLine($"   {slotRef}.enabled := {a.HmiDbPath}.isRunning;");
                        sb.AppendLine($"   {slotRef}.busy := {a.HmiDbPath}.isRunning;");
                        sb.AppendLine($"   {slotRef}.limitPos := {a.HmiDbPath}.atFwdLimit;");
                        sb.AppendLine($"   {slotRef}.limitNeg := {a.HmiDbPath}.atRevLimit;");
                        sb.AppendLine($"   {slotRef}.hasError := {a.HmiDbPath}.error;");
                        sb.AppendLine($"   {slotRef}.errorCode := {a.HmiDbPath}.errorCode;");
                        sb.AppendLine($"   {slotRef}.actPos := {a.HmiDbPath}.actSpeedReal;");
                        sb.AppendLine($"   {slotRef}.actVel := {a.HmiDbPath}.actSpeedReal;");
                    }
                    else if (udt.Equals("typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   {a.HmiDbPath}.cmdPowerOn := {slotRef}.cmdEnable;");
                        sb.AppendLine($"   IF {slotRef}.cmdHome THEN {a.HmiDbPath}.cmdHome := TRUE; {slotRef}.cmdHome := FALSE; END_IF;");
                        sb.AppendLine($"   IF {slotRef}.cmdStop THEN {a.HmiDbPath}.cmdStop := TRUE; {slotRef}.cmdStop := FALSE; END_IF;");
                        sb.AppendLine($"   IF {slotRef}.cmdReset THEN \"DB_CentralCtrl\".Mode.cmdResetAll := TRUE; {slotRef}.cmdReset := FALSE; END_IF;");
                        sb.AppendLine($"   {a.HmiDbPath}.cmdJogFwd := {slotRef}.cmdJogFwd;");
                        sb.AppendLine($"   {a.HmiDbPath}.cmdJogRev := {slotRef}.cmdJogRev;");
                        sb.AppendLine($"   IF {slotRef}.cmdMoveAbs THEN {a.HmiDbPath}.targetPos := {slotRef}.targetPos; IF {slotRef}.targetVel > 0.0 THEN {a.HmiDbPath}.targetVel := {slotRef}.targetVel; END_IF; {a.HmiDbPath}.cmdMoveAbs := TRUE; {slotRef}.cmdMoveAbs := FALSE; END_IF;");
                        sb.AppendLine($"   {slotRef}.enabled := {a.HmiDbPath}.isEnabled;");
                        sb.AppendLine($"   {slotRef}.homed := {a.HmiDbPath}.isHomed;");
                        sb.AppendLine($"   {slotRef}.busy := {a.HmiDbPath}.isBusy;");
                        sb.AppendLine($"   {slotRef}.inPos := {a.HmiDbPath}.inPosition;");
                        sb.AppendLine($"   {slotRef}.hasError := {a.HmiDbPath}.error;");
                        sb.AppendLine($"   {slotRef}.errorCode := {a.HmiDbPath}.errorCode;");
                        sb.AppendLine($"   {slotRef}.actPos := {a.HmiDbPath}.actPos;");
                        sb.AppendLine($"   {slotRef}.actVel := {a.HmiDbPath}.actVel;");
                        sb.AppendLine($"   {slotRef}.actTorque := {a.HmiDbPath}.actTorqueOrCur;");
                        sb.AppendLine($"   // 在线 1..16 点位示教写入与实时回读 (联动断电保持块 DB_Param_Retain)");
                        sb.AppendLine($"   #tempPtIdx := {slotRef}.selectedPointNo;");
                        sb.AppendLine("   IF #tempPtIdx >= 1 AND #tempPtIdx <= 16 THEN");
                        sb.AppendLine($"      IF {slotRef}.cmdTeachPoint THEN");
                        sb.AppendLine($"         \"DB_Param_Retain\".{stP}.{sym}.posTable[#tempPtIdx] := {a.HmiDbPath}.actPos;");
                        sb.AppendLine($"         {slotRef}.pointEditPos := {a.HmiDbPath}.actPos;");
                        sb.AppendLine($"         {slotRef}.cmdTeachPoint := FALSE;");
                        sb.AppendLine("      ELSE");
                        sb.AppendLine($"         {slotRef}.pointEditPos := \"DB_Param_Retain\".{stP}.{sym}.posTable[#tempPtIdx];");
                        sb.AppendLine("      END_IF;");
                        sb.AppendLine("   END_IF;");
                    }
                    else if (udt.Equals("typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   {a.HmiDbPath}.cmdPowerOn := {slotRef}.cmdEnable;");
                        sb.AppendLine($"   IF {slotRef}.cmdHome THEN {a.HmiDbPath}.cmdHome := TRUE; {slotRef}.cmdHome := FALSE; END_IF;");
                        sb.AppendLine($"   IF {slotRef}.cmdStop THEN {a.HmiDbPath}.cmdStopHalt := TRUE; {slotRef}.cmdStop := FALSE; END_IF;");
                        sb.AppendLine($"   IF {slotRef}.cmdReset THEN \"DB_CentralCtrl\".Mode.cmdResetAll := TRUE; {slotRef}.cmdReset := FALSE; END_IF;");
                        sb.AppendLine($"   {a.HmiDbPath}.cmdJogFwd := {slotRef}.cmdJogFwd;");
                        sb.AppendLine($"   {a.HmiDbPath}.cmdJogRev := {slotRef}.cmdJogRev;");
                        sb.AppendLine($"   IF {slotRef}.cmdMoveAbs THEN {a.HmiDbPath}.targetPos := {slotRef}.targetPos; IF {slotRef}.targetVel > 0.0 THEN {a.HmiDbPath}.targetVel := {slotRef}.targetVel; END_IF; {a.HmiDbPath}.cmdMoveAbs := TRUE; {slotRef}.cmdMoveAbs := FALSE; END_IF;");
                        sb.AppendLine($"   {slotRef}.enabled := {a.HmiDbPath}.isEnabled;");
                        sb.AppendLine($"   {slotRef}.homed := {a.HmiDbPath}.isHomed;");
                        sb.AppendLine($"   {slotRef}.busy := {a.HmiDbPath}.isMoving;");
                        sb.AppendLine($"   {slotRef}.inPos := {a.HmiDbPath}.inPosition;");
                        sb.AppendLine($"   {slotRef}.limitPos := {a.HmiDbPath}.atPosLimit;");
                        sb.AppendLine($"   {slotRef}.limitNeg := {a.HmiDbPath}.atNegLimit;");
                        sb.AppendLine($"   {slotRef}.brakeReleased := {a.HmiDbPath}.brakeReleased;");
                        sb.AppendLine($"   {slotRef}.hasError := {a.HmiDbPath}.error;");
                        sb.AppendLine($"   {slotRef}.errorCode := {a.HmiDbPath}.errorCode;");
                        sb.AppendLine($"   {slotRef}.actPos := {a.HmiDbPath}.actualPos;");
                        sb.AppendLine($"   {slotRef}.actVel := {a.HmiDbPath}.actualVel;");
                        sb.AppendLine($"   // 在线 1..16 点位示教写入与实时回读 (联动断电保持块 DB_Param_Retain)");
                        sb.AppendLine($"   #tempPtIdx := {slotRef}.selectedPointNo;");
                        sb.AppendLine("   IF #tempPtIdx >= 1 AND #tempPtIdx <= 16 THEN");
                        sb.AppendLine($"      IF {slotRef}.cmdTeachPoint THEN");
                        sb.AppendLine($"         \"DB_Param_Retain\".{stP}.{sym}.posTable[#tempPtIdx] := {a.HmiDbPath}.actualPos;");
                        sb.AppendLine($"         {slotRef}.pointEditPos := {a.HmiDbPath}.actualPos;");
                        sb.AppendLine($"         {slotRef}.cmdTeachPoint := FALSE;");
                        sb.AppendLine("      ELSE");
                        sb.AppendLine($"         {slotRef}.pointEditPos := \"DB_Param_Retain\".{stP}.{sym}.posTable[#tempPtIdx];");
                        sb.AppendLine("      END_IF;");
                        sb.AppendLine("   END_IF;");
                    }
                    else if (udt.Equals("typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   {a.HmiDbPath}.cmdEnable := {slotRef}.cmdEnable;");
                        sb.AppendLine($"   IF {slotRef}.cmdHome THEN {a.HmiDbPath}.cmdGoSafeHome := TRUE; {slotRef}.cmdHome := FALSE; END_IF;");
                        sb.AppendLine($"   {a.HmiDbPath}.cmdPause := {slotRef}.cmdStop;");
                        sb.AppendLine($"   IF {slotRef}.cmdReset THEN {a.HmiDbPath}.cmdClearFault := TRUE; {slotRef}.cmdReset := FALSE; END_IF;");
                        sb.AppendLine($"   {slotRef}.enabled := {a.HmiDbPath}.isReady;");
                        sb.AppendLine($"   {slotRef}.homed := {a.HmiDbPath}.atSafeHome;");
                        sb.AppendLine($"   {slotRef}.busy := {a.HmiDbPath}.isRunning;");
                        sb.AppendLine($"   {slotRef}.inPos := {a.HmiDbPath}.taskDone;");
                        sb.AppendLine($"   {slotRef}.hasError := {a.HmiDbPath}.error;");
                        sb.AppendLine($"   {slotRef}.errorCode := {a.HmiDbPath}.errorCode;");
                        sb.AppendLine($"   {slotRef}.actPos := INT_TO_REAL({a.HmiDbPath}.ackTaskId);");
                    }
                    else
                    {
                        sb.AppendLine($"   {slotRef}.hasError := {a.HmiDbPath}.error;");
                        sb.AppendLine($"   {slotRef}.errorCode := {a.HmiDbPath}.errorCode;");
                    }
                }
                sb.AppendLine();
            }

            // ---- 6. 用户自定义中间变量受保护映射区 (Round-Trip 无损合并!) ----
            sb.AppendLine("   // =============================================================================");
            sb.AppendLine("   // 6. 工程师自定义中间变量映射区 (Round-Trip 二次重新生成 100% 保留手写代码！)");
            sb.AppendLine("   // =============================================================================");
            foreach (var cb in map.CustomBindings)
            {
                string target = $"\"DB_HMI_Bridge\".Custom.{cb.ArrayFieldName}[{cb.ArrayIndex}]";
                string src = cb.Tag.LinkedPlcSource?.Trim();
                if (!string.IsNullOrWhiteSpace(src) && !src.Contains("%I") && !src.Contains("%Q"))
                    sb.AppendLine($"   {target} := {src};   // [{cb.Tag.Name}] {cb.Tag.Comment}");
                else
                    sb.AppendLine($"   // [{cb.Tag.Name}] ({cb.S7Address}) {cb.Tag.Comment} -> 请在下方用户区关联隔离内部变量");
            }
            sb.AppendLine("   // <USER-CODE-START: HMI_Bridge_Custom>");
            sb.AppendLine("   // 在此编写自定义中间变量与内部逻辑的联动（严禁直接写物理 %I/%Q）：");
            sb.AppendLine("   // <USER-CODE-END: HMI_Bridge_Custom>");
            sb.AppendLine("END_FUNCTION");
            return sb.ToString();
        }
    }
}
