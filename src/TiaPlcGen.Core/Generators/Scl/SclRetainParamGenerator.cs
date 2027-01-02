using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Scl
{
    /// <summary>
    /// 断电保持设定参数与伺服多点位配方块生成器：
    /// 生成固定非优化保持块 DB_Param_Retain [默认 DB150, RETAIN] + 参数同步函数 FC_Param_Apply，
    /// 彻底解决车间断电重启后气缸超时时间、工作频率、量程报警限及伺服 16 点位坐标丢失的现场痛点！
    /// </summary>
    public static class SclRetainParamGenerator
    {
        public static string BuildRetainParamScl(PlcProjectConfig project, IDictionary<string, ActuatorTemplate> templates)
        {
            int retainDbNum = TiaFolderLayout.ParamRetainDbNumber(project);
            var sb = new StringBuilder();
            sb.Append(TiaFolderLayout.BuildSclHeader($"断电保持参数与多点位配方块 DB_Param_Retain [固定 DB{retainDbNum}, RETAIN] + 同步块 FC_Param_Apply"));

            // 非优化全局 DB 整块开启 RETAIN 断电保持（TIA Portal V16~V21 编译器标准块级保持语法）
            sb.AppendLine(@"DATA_BLOCK ""DB_Param_Retain""
{ S7_Optimized_Access := 'FALSE' }
VERSION : 0.1
RETAIN
   VAR 
      Recipe : Struct   // [整机断电保持配方头]
         currentRecipeId : Int := 1;     // 当前生效产品配方号 (1..16)
         globalSpeedPct : Int := 100;    // 全线全局速度倍率 (10..100%)
         autoTimeoutSec : Int := 30;     // 自动步序默认防卡滞超时(秒)
         reserved : Int := 0;            // 4字节自然对齐填充
      END_STRUCT;");

            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                sb.AppendLine($"      {p} : Struct   // {sub.Name} 断电保持设定参数");
                int cnt = 0;
                foreach (var act in sub.Actuators)
                {
                    if (string.IsNullOrWhiteSpace(act.TemplateId) || !templates.TryGetValue(act.TemplateId, out var tpl) || string.IsNullOrWhiteSpace(tpl.UdtName))
                        continue;

                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    string udt = tpl.UdtName.Trim('"');
                    cnt++;

                    if (udt.Equals("typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        int tSec = GetIntParam(act, "timeoutSec", 5);
                        int dHome = GetIntParam(act, "delayHomeMs", 100);
                        int dWork = GetIntParam(act, "delayWorkMs", 100);
                        sb.AppendLine($@"         {sym} : Struct   // [{act.Name}] 气缸/阀门保持参数
            timeoutSec : Int := {tSec};       // 动作超时报警时间(秒)
            delayHomeMs : Int := {dHome};     // 原位到位防抖延时(ms)
            delayWorkMs : Int := {dWork};     // 动位到位防抖延时(ms)
            reserved : Int := 0;
         END_STRUCT;");
                    }
                    else if (udt.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        int spdInt = GetIntParam(act, "setSpeedInt", 250);
                        int fbkSec = GetIntParam(act, "fbkTimeoutSec", 3);
                        sb.AppendLine($@"         {sym} : Struct   // [{act.Name}] 电机/变频保持参数
            setSpeedInt : Int := {spdInt};    // 自动目标频率(0.1Hz, 250=25.0Hz)
            fbkTimeoutSec : Int := {fbkSec};  // 运行反馈超时(秒)
         END_STRUCT;");
                    }
                    else if (udt.Equals("typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase) ||
                             udt.Equals("typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        string jogVel = GetRealParam(act, "jogVel", 30.0);
                        string autoVel = GetRealParam(act, "targetVel", 100.0);
                        string trqLim = GetRealParam(act, "torqueLimitPct", 100.0);
                        sb.AppendLine($@"         {sym} : Struct   // [{act.Name}] 伺服/运动报文保持参数与 16 点位配方表
            jogVel : Real := {jogVel};          // 手动点动速度
            defaultVel : Real := {autoVel};     // 默认定位速度
            torqueLimitPct : Real := {trqLim};  // 推力/转矩限幅(%)
            posTable : Array[1..16] of Real;    // 1..16号教导目标位置配方(断电保持)
            velTable : Array[1..16] of Real;    // 1..16号教导速度配方(断电保持)
         END_STRUCT;");
                    }
                    else if (udt.Equals("typeAnalogCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        string hiLim = GetRealParam(act, "highAlarmLimit", 90.0);
                        string loLim = GetRealParam(act, "lowAlarmLimit", 10.0);
                        sb.AppendLine($@"         {sym} : Struct   // [{act.Name}] 模拟量保持参数
            highAlarmLimit : Real := {hiLim};   // 高限报警阈值
            lowAlarmLimit : Real := {loLim};    // 低限报警阈值
         END_STRUCT;");
                    }
                    else if (udt.Equals("typeProcessCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        string sp = GetRealParam(act, "setPoint", 100.0);
                        int paramInt = GetIntParam(act, "paramInt", 10);
                        sb.AppendLine($@"         {sym} : Struct   // [{act.Name}] 过程/PID/编码器保持参数
            setPoint : Real := {sp};            // 目标设定值(温度/压力/定长)
            paramInt : Int := {paramInt};       // 整定辅助参数
            reserved : Int := 0;
         END_STRUCT;");
                    }
                    else if (udt.Equals("typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        int ovr = GetIntParam(act, "overridePct", 80);
                        int task = GetIntParam(act, "cmdTaskId", 1);
                        sb.AppendLine($@"         {sym} : Struct   // [{act.Name}] 机器人保持参数
            overridePct : Int := {ovr};         // 默认速度倍率(1..100%)
            defaultTaskId : Int := {task};      // 默认任务号
         END_STRUCT;");
                    }
                    else
                    {
                        int tMs = GetIntParam(act, "timeoutMs", 3000);
                        sb.AppendLine($@"         {sym} : Struct   // [{act.Name}] 辅助设备保持参数
            timeoutMs : Int := {tMs};           // 超时设定(ms)
            reserved : Int := 0;
            savedTotalCount : DInt := 0;        // 断电保持累计计数
         END_STRUCT;");
                    }
                }

                if (cnt == 0)
                    sb.AppendLine("         reserved : Int := 0;");
                sb.AppendLine("      END_STRUCT;");
            }

            sb.AppendLine(@"   END_VAR
BEGIN
END_DATA_BLOCK
");

            // ---- 配套参数自动生效同步函数 FC_Param_Apply ----
            sb.AppendLine(@"FUNCTION ""FC_Param_Apply"" : Void
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_TEMP 
      tempIdx : Int;
   END_VAR
BEGIN
   // =============================================================================
   // 将断电保持块 DB_Param_Retain 中的设定参数与选定伺服点位配方实时同步至各工位 DB_HMI_StXX
   // =============================================================================");
            bool anySync = false;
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
                        sb.AppendLine($"   \"{hmiDb}\".{sym}.timeoutSec := \"DB_Param_Retain\".{p}.{sym}.timeoutSec;");
                        anySync = true;
                    }
                    else if (udt.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   \"{hmiDb}\".{sym}.setSpeedInt := \"DB_Param_Retain\".{p}.{sym}.setSpeedInt;");
                        anySync = true;
                    }
                    else if (udt.Equals("typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   // [{act.Name}] 按点位号 (1..16) 自动加载断电保持教导坐标与速度");
                        sb.AppendLine($"   #tempIdx := \"{hmiDb}\".{sym}.targetPosIndex;");
                        sb.AppendLine("   IF #tempIdx >= 1 AND #tempIdx <= 16 THEN");
                        sb.AppendLine($"      \"{hmiDb}\".{sym}.targetPos := \"DB_Param_Retain\".{p}.{sym}.posTable[#tempIdx];");
                        sb.AppendLine($"      IF \"DB_Param_Retain\".{p}.{sym}.velTable[#tempIdx] > 0.0 THEN");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.targetVel := \"DB_Param_Retain\".{p}.{sym}.velTable[#tempIdx];");
                        sb.AppendLine("      ELSE");
                        sb.AppendLine($"         \"{hmiDb}\".{sym}.targetVel := \"DB_Param_Retain\".{p}.{sym}.defaultVel;");
                        sb.AppendLine("      END_IF;");
                        sb.AppendLine("   END_IF;");
                        sb.AppendLine($"   \"{hmiDb}\".{sym}.torqueLimitPct := \"DB_Param_Retain\".{p}.{sym}.torqueLimitPct;");
                        anySync = true;
                    }
                    else if (udt.Equals("typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   // [{act.Name}] 同步断电保持点动/默认速度参数至独立伺服控制块");
                        sb.AppendLine($"   \"{hmiDb}\".{sym}.jogSpeedInt := REAL_TO_INT(\"DB_Param_Retain\".{p}.{sym}.jogVel);");
                        sb.AppendLine($"   IF \"{hmiDb}\".{sym}.targetVel <= 0.0 THEN");
                        sb.AppendLine($"      \"{hmiDb}\".{sym}.targetVel := \"DB_Param_Retain\".{p}.{sym}.defaultVel;");
                        sb.AppendLine("   END_IF;");
                        anySync = true;
                    }
                    else if (udt.Equals("typeAnalogCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   \"{hmiDb}\".{sym}.highAlarmLimit := \"DB_Param_Retain\".{p}.{sym}.highAlarmLimit;");
                        anySync = true;
                    }
                    else if (udt.Equals("typeProcessCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   \"{hmiDb}\".{sym}.setPoint := \"DB_Param_Retain\".{p}.{sym}.setPoint;");
                        sb.AppendLine($"   \"{hmiDb}\".{sym}.paramInt := \"DB_Param_Retain\".{p}.{sym}.paramInt;");
                        anySync = true;
                    }
                    else if (udt.Equals("typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine($"   \"{hmiDb}\".{sym}.overridePct := \"DB_Param_Retain\".{p}.{sym}.overridePct;");
                        anySync = true;
                    }
                }
            }
            if (!anySync) sb.AppendLine("   ;");
            sb.AppendLine("END_FUNCTION");

            return sb.ToString();
        }

        private static int GetIntParam(ActuatorConfig act, string key, int fallback)
        {
            if (act?.Parameters != null && act.Parameters.TryGetValue(key, out string raw) && int.TryParse(raw, out int v))
                return v;
            return fallback;
        }

        private static string GetRealParam(ActuatorConfig act, string key, double fallback)
        {
            if (act?.Parameters != null && act.Parameters.TryGetValue(key, out string raw) &&
                double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                return v.ToString("0.0###", CultureInfo.InvariantCulture);
            return fallback.ToString("0.0###", CultureInfo.InvariantCulture);
        }
    }
}
