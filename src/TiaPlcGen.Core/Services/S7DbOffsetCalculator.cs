using System;
using System.Collections.Generic;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Services
{
    public class ActuatorS7AddressEntry
    {
        public string PlcName { get; set; } = string.Empty;
        public string SubDeviceName { get; set; } = string.Empty;
        public string SubDevicePrefix { get; set; } = string.Empty;
        public string IsolatedHmiDbName { get; set; } = string.Empty;
        public string ActuatorId { get; set; } = string.Empty;
        public string ActuatorName { get; set; } = string.Empty;
        public string SymbolName { get; set; } = string.Empty;
        public string TemplateName { get; set; } = string.Empty;
        public string UdtName { get; set; } = string.Empty;

        public int DbNumber { get; set; }
        public int StartByteOffset { get; set; }
        public int ByteLength { get; set; }

        public string HslCmdManualWorkAddr { get; set; } = string.Empty;
        public string HslCmdManualHomeAddr { get; set; } = string.Empty;
        public string HslStatusHomeAddr { get; set; } = string.Empty;
        public string HslStatusWorkAddr { get; set; } = string.Empty;
        public string HslStatusErrorAddr { get; set; } = string.Empty;
        public string HslValueAddr { get; set; } = string.Empty;
        public string ValueDataType { get; set; } = "Int";

        public string TiaStartAddress => $"{IsolatedHmiDbName} (%DB{DbNumber}.DBB{StartByteOffset})";
    }

    /// <summary>
    /// 按工位模块各自独立隔离的非优化块 DB_HMI_St01 (DB101), DB_HMI_St02 (DB102)... 计算精确字节偏移
    /// </summary>
    public static class S7DbOffsetCalculator
    {
        public static List<ActuatorS7AddressEntry> CalculateHmiDbOffsets(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates)
        {
            var list = new List<ActuatorS7AddressEntry>();
            if (project == null) return list;

            int baseDbNum = project.HmiDbBaseNumber > 0 ? project.HmiDbBaseNumber : 100;
            int stationIdx = 1;

            foreach (var sub in project.SubDevices)
            {
                // 每个工位模块拥有自己独立隔离的数据块编号 (例如 DB101, DB102...)，从偏移 0 重新开始！
                int stationDbNum = baseDbNum + stationIdx;
                string prefix = QuickIoAllocator.SanitizeIdentifier(sub.CodePrefix);
                string hmiDbName = $"DB_HMI_{prefix}";
                int currentOffset = 0;

                foreach (var act in sub.Actuators)
                {
                    if (string.IsNullOrWhiteSpace(act.TemplateId) ||
                        !templates.TryGetValue(act.TemplateId, out var tpl) ||
                        string.IsNullOrWhiteSpace(tpl.UdtName))
                    {
                        continue;
                    }

                    if (currentOffset % 2 != 0) currentOffset++;

                    int size = Math.Max(2, tpl.NonOptimizedByteSize);
                    if (size % 2 != 0) size++;

                    var map = tpl.DebugOffsets ?? new HmiDebugOffsetMap();
                    list.Add(new ActuatorS7AddressEntry
                    {
                        PlcName = project.ProjectName,
                        SubDeviceName = sub.Name,
                        SubDevicePrefix = prefix,
                        IsolatedHmiDbName = hmiDbName,
                        ActuatorId = act.Id,
                        ActuatorName = act.Name,
                        SymbolName = act.SymbolName,
                        TemplateName = tpl.Name,
                        UdtName = tpl.UdtName,
                        DbNumber = stationDbNum,
                        StartByteOffset = currentOffset,
                        ByteLength = size,
                        HslCmdManualWorkAddr = BuildHslBitAddress(stationDbNum, currentOffset, map.CmdManualWorkBit),
                        HslCmdManualHomeAddr = BuildHslBitAddress(stationDbNum, currentOffset, map.CmdManualHomeBit),
                        HslStatusHomeAddr = BuildHslBitAddress(stationDbNum, currentOffset, map.StatusHomeBit),
                        HslStatusWorkAddr = BuildHslBitAddress(stationDbNum, currentOffset, map.StatusWorkBit),
                        HslStatusErrorAddr = BuildHslBitAddress(stationDbNum, currentOffset, map.StatusErrorBit),
                        HslValueAddr = map.ValueByteOffset >= 0 ? $"DB{stationDbNum}.{currentOffset + map.ValueByteOffset}" : string.Empty,
                        ValueDataType = map.ValueDataType ?? "Int"
                    });

                    currentOffset += size;
                }

                stationIdx++;
            }

            return list;
        }

        private static string BuildHslBitAddress(int dbNum, int baseByte, string relBitExpr)
        {
            if (string.IsNullOrWhiteSpace(relBitExpr)) return string.Empty;
            var parts = relBitExpr.Trim().Split('.');
            if (parts.Length != 2) return string.Empty;
            if (!int.TryParse(parts[0], out int relByte)) return string.Empty;
            if (!int.TryParse(parts[1], out int bit)) return string.Empty;
            return $"DB{dbNum}.{baseByte + relByte}.{bit}";
        }
    }
}
