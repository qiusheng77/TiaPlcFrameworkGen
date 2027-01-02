using System;
using System.Collections.Generic;
using System.Text;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Generators.Scl
{
    /// <summary>
    /// 系统级 SCL 生成器：负责系统 UDT、标准功能块库、DB_Sys / FB_SysModeManager 及极简 6 步 OB1_Main
    /// </summary>
    public static class SclSystemGenerator
    {
        public static string BuildTypesSystem(PlcProjectConfig project)
        {
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"系统数据类型 | {project.ProjectName} | TIA Portal {project.TargetTiaVersion}"));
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
      pulse1Hz : Bool;               // 内部软件 1Hz 通讯心跳秒脉冲 (零硬件时钟字节依赖)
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

        public static string BuildTypesDevices(List<ActuatorTemplate> used)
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
            return TiaFolderLayout.BuildSclHeader("设备控制数据类型 (按需生成)") + sb;
        }

        public static string BuildStandardLib(PlcProjectConfig project, List<ActuatorTemplate> used)
        {
            var sb = new StringBuilder();
            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tpl in used)
            {
                if (TiaFolderLayout.ResolveTemplateUseLad(project, tpl)) continue;
                if (!string.IsNullOrWhiteSpace(tpl.FbName) && !string.IsNullOrWhiteSpace(tpl.FbSclContent) && emitted.Add(tpl.FbName))
                {
                    sb.AppendLine(tpl.FbSclContent.Trim());
                    sb.AppendLine();
                }
            }
            if (sb.Length == 0) return string.Empty;
            return TiaFolderLayout.BuildSclHeader("标准设备功能块库 (按需生成)") + sb;
        }

        public static string BuildSysModeScl()
        {
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader("系统模式: DB_Sys + FB_SysModeManager + 单背景 DB_Inst_SysMode"));
            sb.AppendLine(@"DATA_BLOCK ""DB_Sys""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
NON_RETAIN
   VAR 
      sys : ""typeSysCtrl"";
   END_VAR
BEGIN
   sys.eStopOk := TRUE;
END_DATA_BLOCK

FUNCTION_BLOCK ""FB_SysModeManager""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_IN_OUT 
      iq_sys : ""typeSysCtrl"";
   END_VAR
   VAR
      statPulse1Hz : Bool := FALSE;
      instPulseTimer {InstructionName := 'TON_TIME'; LibVersion := '1.0'} : TON_TIME;
   END_VAR
BEGIN
   REGION 00_首次扫描初始化与 1Hz 软件心跳脉冲 (零硬件时钟依赖)
      #iq_sys.firstScan := NOT #iq_sys.initDone;
      IF #iq_sys.firstScan THEN
         #iq_sys.inAutoMode := FALSE;
         #iq_sys.inManualMode := TRUE;
      END_IF;
      #iq_sys.initDone := TRUE;

      #instPulseTimer(IN := NOT #instPulseTimer.Q, PT := T#500MS);
      IF #instPulseTimer.Q THEN
         #statPulse1Hz := NOT #statPulse1Hz;
      END_IF;
      #iq_sys.pulse1Hz := #statPulse1Hz;
   END_REGION

   REGION 01_急停联锁与手自动切换 (脉冲安全切换，绝不锁死)
      IF NOT #iq_sys.eStopOk THEN
         #iq_sys.inAutoMode := FALSE;
         #iq_sys.inManualMode := FALSE;
      ELSE
         IF #iq_sys.cmdManualMode OR #iq_sys.cmdStop THEN
            #iq_sys.inAutoMode := FALSE;
            #iq_sys.inManualMode := TRUE;
         ELSIF #iq_sys.cmdAutoMode AND NOT #iq_sys.globalError THEN
            #iq_sys.inAutoMode := TRUE;
            #iq_sys.inManualMode := FALSE;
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

        public static string BuildOb1Scl(PlcProjectConfig project)
        {
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader("主循环 OB1_Main (6步极简调度): 输入映射 → 集中控与模式 → 工位模块 → 通讯调度 → 集中报警 → 输出映射"));
            sb.AppendLine(@"ORGANIZATION_BLOCK ""OB1_Main""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
BEGIN
   REGION 01_输入映射 (实际IO -> 隔离映射块 DB_IO_StXX)");
            foreach (var sub in project.SubDevices)
                sb.AppendLine($"      \"{TiaFolderLayout.MapInFcName(sub)}\"();");
            sb.AppendLine(@"   END_REGION

   REGION 02_集中控制同步、断电保持参数应用与系统模式
      ""FC_Param_Apply""();
      ""FC_Central_PreSync""();
      ""DB_Inst_SysMode""(iq_sys := ""DB_Sys"".sys);
   END_REGION

   REGION 03_工位模块调度 (互锁 -> 一键回原 -> 自动步序 -> 设备驱动)");
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                string devInstDb = TiaFolderLayout.DevicesInstDbName(sub);
                string homeInstDb = TiaFolderLayout.HomingInstDbName(sub);
                string seqInstDb = TiaFolderLayout.SequenceInstDbName(sub);
                sb.AppendLine($@"      ""{homeInstDb}""(
         i_cmdHome      := ""DB_CentralCtrl"".Mode.cmdHomeAll,
         i_eStopOk      := ""{TiaFolderLayout.InterlockFcName(sub)}""(i_eStopOk := ""DB_Sys"".sys.eStopOk),
         i_reset        := ""DB_Sys"".sys.cmdReset,
         i_stationError := ""{devInstDb}"".o_stationError
      );");
                if (sub.GenerateSequenceBlock)
                {
                    sb.AppendLine($@"      ""{seqInstDb}""(
         i_autoMode     := ""DB_CentralCtrl"".Auto.{p}.effAuto,
         i_start        := ""DB_CentralCtrl"".Auto.{p}.effStart,
         i_stop         := ""DB_CentralCtrl"".Auto.{p}.effStop,
         i_pause        := ""DB_CentralCtrl"".Mode.cmdPause,
         i_reset        := ""DB_Sys"".sys.cmdReset,
         i_homed        := ""{homeInstDb}"".o_homed,
         i_stationError := ""{devInstDb}"".o_stationError
      );");
                }
                sb.AppendLine($@"      ""{devInstDb}""(
         i_autoMode     := ""DB_Sys"".sys.inAutoMode,
         i_manualMode   := ""DB_Sys"".sys.inManualMode,
         i_reset        := ""DB_Sys"".sys.cmdReset,
         i_eStopOk      := ""{TiaFolderLayout.InterlockFcName(sub)}""(i_eStopOk := ""DB_Sys"".sys.eStopOk)
      );");
            }
            sb.AppendLine(@"   END_REGION

   REGION 04_通讯模块统一调度
      ""DB_Inst_CommMgr""(i_firstScan := ""DB_Sys"".sys.firstScan, i_enable := TRUE);
   END_REGION

   REGION 05_集中报警汇总与HMI中间变量桥接 (DB100 + DB_HMI_Bridge)
      ""FC_Central_PostSync""();
      ""FC_HMI_BridgeSync""();
   END_REGION

   REGION 06_输出映射 (隔离映射块 DB_IO_StXX -> 实际IO)");
            foreach (var sub in project.SubDevices)
                sb.AppendLine($"      \"{TiaFolderLayout.MapOutFcName(sub)}\"();");
            sb.AppendLine(@"   END_REGION
END_ORGANIZATION_BLOCK");
            return sb.ToString();
        }
    }
}
