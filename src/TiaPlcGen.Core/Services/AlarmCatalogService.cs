using System;
using System.Collections.Generic;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Services
{
    /// <summary>
    /// 全线精细位报警条目（PLC FC_Central_PostSync、威纶通事件登录 Excel、C# 上位机字典 三端唯一事实源！）
    /// </summary>
    public class PlcAlarmEntry
    {
        public int BitIndex { get; set; }           // 0..255 (alarmWords[0..15])
        public int WordIndex => BitIndex / 16;      // 0..15
        public int BitInWord => BitIndex % 16;      // 0..15
        public int WordMask => 1 << BitInWord;      // 16#0001 .. 16#8000

        public int CentralDbNumber { get; set; } = 100;
        /// <summary>西门子非优化 DB 大端序精确位字节偏移（alarmWords 固定从 DB100.DBB10 起连续 32 字节）</summary>
        public int S7ByteOffset => AlarmCatalogService.AlarmWordsStartByteOffset + WordIndex * 2 + (BitInWord < 8 ? 1 : 0);
        public int S7BitOffset => BitInWord % 8;

        /// <summary>标准西门子/威纶通绝对地址（如 DB100.DBX11.0）</summary>
        public string S7AbsoluteBitAddress => $"DB{CentralDbNumber}.DBX{S7ByteOffset}.{S7BitOffset}";
        /// <summary>HslCommunication 地址（如 DB100.11.0）</summary>
        public string HslBitAddress => $"DB{CentralDbNumber}.{S7ByteOffset}.{S7BitOffset}";

        public string StationName { get; set; } = "全线系统";
        public string DeviceName { get; set; } = "急停安全回路";
        public string Severity { get; set; } = "高(停机)";
        public string AlarmCode { get; set; } = "ALM_000";
        public string Message { get; set; } = string.Empty;

        /// <summary>在 FC_Central_PostSync 中生成报警置位的 SCL 布尔触发条件表达式</summary>
        public string SclTriggerCondition { get; set; } = string.Empty;
    }

    /// <summary>
    /// 全线 256 位精细故障原因报警目录生成器：
    /// 自动把全线急停、工位回原超时、步序卡滞超时以及每台设备按模板 UDT 故障码展开为精确离散报警位。
    /// </summary>
    public static class AlarmCatalogService
    {
        /// <summary>DB_CentralCtrl [DB100] 中 Alarm.alarmWords[0..15] 的固定起始字节偏移（永远恒定为 10！）</summary>
        public const int AlarmWordsStartByteOffset = 10;
        public const int AlarmWordCount = 16;
        public const int MaxAlarmBits = AlarmWordCount * 16; // 256 位

        public static List<PlcAlarmEntry> BuildAlarmCatalog(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates)
        {
            var list = new List<PlcAlarmEntry>();
            if (project == null) return list;

            int dbNum = TiaFolderLayout.CentralDbNumber(project);
            int bit = 0;

            void Add(string stName, string devName, string severity, string msg, string sclCond)
            {
                if (bit >= MaxAlarmBits) return;
                list.Add(new PlcAlarmEntry
                {
                    BitIndex = bit,
                    CentralDbNumber = dbNum,
                    StationName = stName,
                    DeviceName = devName,
                    Severity = severity,
                    AlarmCode = $"ALM_{bit:D3}",
                    Message = msg,
                    SclTriggerCondition = sclCond
                });
                bit++;
            }

            // Bit 0: 全线急停安全回路
            Add("全线系统", "急停回路", "紧急", "[全线系统] 急停安全回路触发，请检查现场急停按钮与安全继电器后复位", "NOT \"DB_Sys\".sys.eStopOk");

            // 逐工位展开工位级报警 + 逐设备精细故障原因报警
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                string hmiDb = TiaFolderLayout.HmiDbName(sub);
                string homeDb = TiaFolderLayout.HomingInstDbName(sub);
                string seqDb = TiaFolderLayout.SequenceInstDbName(sub);

                Add(sub.Name, "一键回原", "高(停机)", $"[{sub.Name}] 工位一键回原点动作超时，请检查回原安全条件", $"\"{homeDb}\".o_homeError");
                if (sub.GenerateSequenceBlock)
                    Add(sub.Name, "自动步序", "高(停机)", $"[{sub.Name}] 自动工艺步序单步卡滞超时，请检查当前工步传感器到位信号", $"\"{seqDb}\".o_stepError");

                foreach (var act in sub.Actuators)
                {
                    if (string.IsNullOrWhiteSpace(act.TemplateId) || templates == null ||
                        !templates.TryGetValue(act.TemplateId, out var tpl) || string.IsNullOrWhiteSpace(tpl.UdtName))
                        continue;

                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    string udt = tpl.UdtName.Trim('"');
                    string errExpr = $"\"{hmiDb}\".{sym}.{(string.IsNullOrWhiteSpace(tpl.ErrorStatusField) ? "error" : tpl.ErrorStatusField)}";
                    string codeExpr = $"\"{hmiDb}\".{sym}.errorCode";

                    if (udt.Equals("typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 伸出/动位/夹紧动作超时 (E1)", $"{errExpr} AND ({codeExpr} = 1)");
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 缩回/原位/松开动作超时 (E2)", $"{errExpr} AND ({codeExpr} = 2)");
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 原动双限位传感器同时亮冲突 (E3)", $"{errExpr} AND ({codeExpr} = 3)");
                    }
                    else if (udt.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 热继过载或变频器硬件故障 (E1)", $"{errExpr} AND ({codeExpr} = 1)");
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 接触器吸合运行反馈超时 (E2)", $"{errExpr} AND ({codeExpr} = 2)");
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 堵料/转位/换向保护超时 (E3)", $"{errExpr} AND ({codeExpr} >= 3)");
                    }
                    else if (udt.Equals("typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase) ||
                             udt.Equals("typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 伺服/驱动器硬件故障报警", $"{errExpr} AND ({codeExpr} <> 901)");
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 轴定位或回原点执行超时 (E901)", $"{errExpr} AND ({codeExpr} = 901)");
                    }
                    else if (udt.Equals("typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(sub.Name, act.Name, "紧急", $"[{sub.Name}] {act.Name} - 工业机器人本体报警停机", $"{errExpr} AND ({codeExpr} <> 999)");
                        Add(sub.Name, act.Name, "紧急", $"[{sub.Name}] {act.Name} - 机器人双向心跳通讯断线超时 (E999)", $"{errExpr} AND ({codeExpr} = 999)");
                    }
                    else if (udt.Equals("typeAnalogCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 模拟量通道断线/超量程或阀位偏差异常", errExpr);
                        Add(sub.Name, act.Name, "中(预警)", $"[{sub.Name}] {act.Name} - 工程量数值超过高限报警阈值", $"\"{hmiDb}\".{sym}.warnHigh");
                    }
                    else if (udt.Equals("typeProcessCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(sub.Name, act.Name, "紧急", $"[{sub.Name}] {act.Name} - 过程超温/超限安全保护切断 (E1)", $"{errExpr} AND ({codeExpr} = 1)");
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 测温/编码器传感器断线故障 (E2)", $"{errExpr} AND ({codeExpr} <> 1)");
                    }
                    else
                    {
                        Add(sub.Name, act.Name, "高(停机)", $"[{sub.Name}] {act.Name} - 设备超时/堵料/安全回路异常 (E1)", $"{errExpr} AND ({codeExpr} <= 1)");
                        Add(sub.Name, act.Name, "中(预警)", $"[{sub.Name}] {act.Name} - 连续NG超限或外设状态异常 (E2+)", $"{errExpr} AND ({codeExpr} >= 2)");
                    }
                }
            }

            return list;
        }
    }
}
