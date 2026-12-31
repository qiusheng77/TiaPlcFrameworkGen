using System.Collections.Generic;
using System.Linq;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.CommBridge
{
    /// <summary>
    /// 一键生成配套 C# 上位机强类型通讯 SDK 源码（直接基于用户本地 HslCommunication 通讯库）
    /// 按工位独立隔离的非优化块 DB_HMI_St01 (DB101), DB_HMI_St02 (DB102)... 精确生成读写方法
    /// </summary>
    public static class CSharpSdkCodeGenerator
    {
        public static string GenerateS1200HslClientCode(
            PlcProjectConfig project,
            List<ActuatorS7AddressEntry> hmiAddresses)
        {
            string className = QuickIoAllocator.SanitizeIdentifier(project.ProjectName) + "_Client";
            var dbSummary = hmiAddresses
                .GroupBy(a => new { a.IsolatedHmiDbName, a.DbNumber })
                .Select(g => $"{g.Key.IsolatedHmiDbName}=DB{g.Key.DbNumber}")
                .ToList();
            string dbSummaryText = dbSummary.Count > 0 ? string.Join(", ", dbSummary) : $"基址 DB{project.HmiDbBaseNumber + 1}+";

            var sb = new StringBuilder();
            sb.AppendLine("// =============================================================================");
            sb.AppendLine("// 自动生成的 C# 上位机 S7-1200 通讯服务类 (基于 HslCommunication)");
            sb.AppendLine($"// {AppBranding.ProductName} {AppBranding.Version} | {AppBranding.SupportTag}");
            sb.AppendLine($"// 对应 PLC 站点: {project.ProjectName} | IP: {project.PlcIpAddress}");
            sb.AppendLine($"// 集中总控与报警块: DB_CentralCtrl=DB{project.HmiDbBaseNumber} | 各工位独立非优化块: {dbSummaryText}");
            sb.AppendLine("// =============================================================================");
            sb.AppendLine("using System;");
            sb.AppendLine("using HslCommunication;");
            sb.AppendLine("using HslCommunication.Profinet.Siemens;");
            sb.AppendLine();
            sb.AppendLine("namespace GeneratedPlcSdk");
            sb.AppendLine("{");
            sb.AppendLine($"    public class {className} : IDisposable");
            sb.AppendLine("    {");
            sb.AppendLine("        public SiemensS7Net Plc { get; }");
            sb.AppendLine();
            sb.AppendLine($"        public {className}(string ipAddress = \"{project.PlcIpAddress}\")");
            sb.AppendLine("        {");
            sb.AppendLine("            Plc = new SiemensS7Net(SiemensPLCS.S1200, ipAddress)");
            sb.AppendLine("            {");
            sb.AppendLine("                Rack = 0,");
            sb.AppendLine("                Slot = 1,");
            sb.AppendLine("                ConnectTimeOut = 3000");
            sb.AppendLine("            };");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        public OperateResult Connect() => Plc.ConnectServer();");
            sb.AppendLine("        public OperateResult Disconnect() => Plc.ConnectClose();");
            sb.AppendLine("        public void Dispose() => Plc.ConnectClose();");
            sb.AppendLine();

            foreach (var item in hmiAddresses)
            {
                string propPrefix = $"{QuickIoAllocator.SanitizeIdentifier(item.SubDevicePrefix)}_{QuickIoAllocator.SanitizeIdentifier(item.SymbolName)}";
                sb.AppendLine($"        #region [{item.SubDeviceName}] {item.ActuatorName} ({item.TemplateName} @ {item.TiaStartAddress})");
                if (!string.IsNullOrEmpty(item.HslCmdManualWorkAddr))
                    sb.AppendLine($"        public OperateResult Trigger_{propPrefix}_ManualWork() => Plc.Write(\"{item.HslCmdManualWorkAddr}\", true);");
                if (!string.IsNullOrEmpty(item.HslCmdManualHomeAddr))
                    sb.AppendLine($"        public OperateResult Trigger_{propPrefix}_ManualHome() => Plc.Write(\"{item.HslCmdManualHomeAddr}\", true);");
                if (!string.IsNullOrEmpty(item.HslStatusHomeAddr))
                    sb.AppendLine($"        public OperateResult<bool> Read_{propPrefix}_AtHome() => Plc.ReadBool(\"{item.HslStatusHomeAddr}\");");
                if (!string.IsNullOrEmpty(item.HslStatusWorkAddr))
                    sb.AppendLine($"        public OperateResult<bool> Read_{propPrefix}_AtWork() => Plc.ReadBool(\"{item.HslStatusWorkAddr}\");");
                if (!string.IsNullOrEmpty(item.HslStatusErrorAddr))
                    sb.AppendLine($"        public OperateResult<bool> Read_{propPrefix}_HasError() => Plc.ReadBool(\"{item.HslStatusErrorAddr}\");");
                if (!string.IsNullOrEmpty(item.HslValueAddr))
                {
                    if (item.ValueDataType == "Real")
                        sb.AppendLine($"        public OperateResult<float> Read_{propPrefix}_Value() => Plc.ReadFloat(\"{item.HslValueAddr}\");");
                    else
                        sb.AppendLine($"        public OperateResult<short> Read_{propPrefix}_Value() => Plc.ReadInt16(\"{item.HslValueAddr}\");");
                }
                sb.AppendLine("        #endregion");
                sb.AppendLine();
            }

            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }
}
