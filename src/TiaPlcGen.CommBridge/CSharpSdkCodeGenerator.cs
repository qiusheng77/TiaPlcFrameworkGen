using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.CommBridge
{
    /// <summary>
    /// 企业级 C# 上位机高性能全栈通讯 SDK 生成器（基于用户本地 HslCommunication）：
    /// 1. 整块 DB 单次批量读取（Read DB100 一次 + 每工位 DB_HMI_StXX 一次）+ 本地大端序零延迟内存解包，彻底杜绝逐点轮询卡死通讯口；
    /// 2. 完整涵盖 DB_CentralCtrl [DB100] 总控、各工位强类型设备状态/手动点动、DB_Param_Retain [DB150] 断电保持配方读写；
    /// 3. 内置 256 位精细中文报警字典 + 自动边沿对比事件（OnAlarmRaised / OnAlarmCleared），直接对接上位机弹窗与数据库！
    /// </summary>
    public static class CSharpSdkCodeGenerator
    {
        public static string GenerateS1200HslClientCode(
            PlcProjectConfig project,
            List<ActuatorS7AddressEntry> hmiAddresses,
            IDictionary<string, ActuatorTemplate> templates = null)
        {
            string className = QuickIoAllocator.SanitizeIdentifier(project.ProjectName) + "_Client";
            int centralDb = TiaFolderLayout.CentralDbNumber(project);
            int retainDb = TiaFolderLayout.ParamRetainDbNumber(project);
            var alarms = AlarmCatalogService.BuildAlarmCatalog(project, templates);

            var dbGroups = hmiAddresses
                .GroupBy(a => new { a.SubDevicePrefix, a.SubDeviceName, a.IsolatedHmiDbName, a.DbNumber })
                .ToList();

            var sb = new StringBuilder();
            sb.AppendLine("// =============================================================================");
            sb.AppendLine("// 自动生成的企业级 C# 上位机 S7 高速批量通讯 SDK (基于 HslCommunication)");
            sb.AppendLine($"// {AppBranding.ProductName} {AppBranding.Version} | {AppBranding.SupportTag}");
            sb.AppendLine($"// 对应 PLC: {project.ProjectName} | IP: {project.PlcIpAddress}");
            sb.AppendLine($"// 集中总控: DB{centralDb} (固定0..41字节) | 断电保持配方: DB{retainDb} | 工位独立HMI块: {dbGroups.Count} 个");
            sb.AppendLine("// =============================================================================");
            sb.AppendLine("using System;");
            sb.AppendLine("using System.Collections.Generic;");
            sb.AppendLine("using System.Linq;");
            sb.AppendLine("using HslCommunication;");
            sb.AppendLine("using HslCommunication.Profinet.Siemens;");
            sb.AppendLine();
            sb.AppendLine("namespace GeneratedPlcSdk");
            sb.AppendLine("{");
            sb.AppendLine("    public class PlcAlarmDefinition");
            sb.AppendLine("    {");
            sb.AppendLine("        public int BitIndex { get; set; }");
            sb.AppendLine("        public int WordIndex { get; set; }");
            sb.AppendLine("        public int BitInWord { get; set; }");
            sb.AppendLine("        public string AlarmCode { get; set; }");
            sb.AppendLine("        public string S7Address { get; set; }");
            sb.AppendLine("        public string StationName { get; set; }");
            sb.AppendLine("        public string DeviceName { get; set; }");
            sb.AppendLine("        public string Severity { get; set; }");
            sb.AppendLine("        public string Message { get; set; }");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    public class CentralCtrlSnapshot");
            sb.AppendLine("    {");
            sb.AppendLine("        public bool EStopOk { get; set; }");
            sb.AppendLine("        public bool InAuto { get; set; }");
            sb.AppendLine("        public bool InManual { get; set; }");
            sb.AppendLine("        public bool AllReady { get; set; }");
            sb.AppendLine("        public bool AllHomed { get; set; }");
            sb.AppendLine("        public bool AnyAlarm { get; set; }");
            sb.AppendLine("        public bool AllRunning { get; set; }");
            sb.AppendLine("        public short ActiveAlarmCount { get; set; }");
            sb.AppendLine("        public ushort[] AlarmWords { get; } = new ushort[16];");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    public class ActuatorLiveSnapshot");
            sb.AppendLine("    {");
            sb.AppendLine("        public bool AtHome { get; set; }");
            sb.AppendLine("        public bool AtWork { get; set; }");
            sb.AppendLine("        public bool HasError { get; set; }");
            sb.AppendLine("        public float NumericValue { get; set; }");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine($"    public class {className} : IDisposable");
            sb.AppendLine("    {");
            sb.AppendLine("        public SiemensS7Net Plc { get; }");
            sb.AppendLine("        public CentralCtrlSnapshot Central { get; } = new CentralCtrlSnapshot();");
            sb.AppendLine("        public IReadOnlyList<PlcAlarmDefinition> ActiveAlarms => _activeAlarms;");
            sb.AppendLine();
            sb.AppendLine("        /// <summary>精细报警触发上升沿事件（可直接接入上位机弹窗与数据库日志）</summary>");
            sb.AppendLine("        public event Action<PlcAlarmDefinition> OnAlarmRaised;");
            sb.AppendLine("        /// <summary>精细报警消除下降沿事件</summary>");
            sb.AppendLine("        public event Action<PlcAlarmDefinition> OnAlarmCleared;");
            sb.AppendLine();
            sb.AppendLine("        private readonly bool[] _prevAlarmBits = new bool[256];");
            sb.AppendLine("        private readonly List<PlcAlarmDefinition> _activeAlarms = new List<PlcAlarmDefinition>();");
            sb.AppendLine();
            sb.AppendLine("        public static readonly IReadOnlyList<PlcAlarmDefinition> AlarmCatalog = new List<PlcAlarmDefinition>");
            sb.AppendLine("        {");
            foreach (var a in alarms)
            {
                sb.AppendLine($"            new PlcAlarmDefinition {{ BitIndex = {a.BitIndex}, WordIndex = {a.WordIndex}, BitInWord = {a.BitInWord}, AlarmCode = \"{Esc(a.AlarmCode)}\", S7Address = \"{Esc(a.S7AbsoluteBitAddress)}\", StationName = \"{Esc(a.StationName)}\", DeviceName = \"{Esc(a.DeviceName)}\", Severity = \"{Esc(a.Severity)}\", Message = \"{Esc(a.Message)}\" }},");
            }
            sb.AppendLine("        };");
            sb.AppendLine();

            // 各设备强类型快照属性
            foreach (var item in hmiAddresses)
            {
                string prop = $"{QuickIoAllocator.SanitizeIdentifier(item.SubDevicePrefix)}_{QuickIoAllocator.SanitizeIdentifier(item.SymbolName)}";
                sb.AppendLine($"        public ActuatorLiveSnapshot State_{prop} {{ get; }} = new ActuatorLiveSnapshot();");
            }
            sb.AppendLine();

            sb.AppendLine($"        public {className}(string ipAddress = \"{project.PlcIpAddress}\", SiemensPLCS plcType = SiemensPLCS.S1200)");
            sb.AppendLine("        {");
            sb.AppendLine("            Plc = new SiemensS7Net(plcType, ipAddress)");
            sb.AppendLine("            {");
            sb.AppendLine("                Rack = 0,");
            sb.AppendLine("                Slot = 1,");
            sb.AppendLine("                ConnectTimeOut = 3000,");
            sb.AppendLine("                ReceiveTimeOut = 3000");
            sb.AppendLine("            };");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        public OperateResult Connect() => Plc.ConnectServer();");
            sb.AppendLine("        public OperateResult Disconnect() => Plc.ConnectClose();");
            sb.AppendLine("        public void Dispose() => Plc.ConnectClose();");
            sb.AppendLine();

            // ---- 高性能整块 DB 批量轮询方法 ----
            sb.AppendLine("        /// <summary>");
            sb.AppendLine("        /// 高速整块批量轮询（单周期仅需 1 次读 DB100 + 每工位 1 次读 DB_HMI_StXX，本地零延迟解包并触发报警边沿事件）");
            sb.AppendLine("        /// </summary>");
            sb.AppendLine("        public OperateResult PollAllOnce()");
            sb.AppendLine("        {");
            sb.AppendLine($"            var rCentral = Plc.Read(\"DB{centralDb}.0\", 42);");
            sb.AppendLine("            if (!rCentral.IsSuccess) return rCentral;");
            sb.AppendLine("            byte[] cb = rCentral.Content;");
            sb.AppendLine("            Central.EStopOk = GetBit(cb, 0, 7);");
            sb.AppendLine("            Central.InAuto = GetBit(cb, 1, 0);");
            sb.AppendLine("            Central.InManual = GetBit(cb, 1, 1);");
            sb.AppendLine("            Central.AllReady = GetBit(cb, 1, 2);");
            sb.AppendLine("            Central.AllHomed = GetBit(cb, 1, 3);");
            sb.AppendLine("            Central.AnyAlarm = GetBit(cb, 1, 4);");
            sb.AppendLine("            Central.AllRunning = GetBit(cb, 1, 5);");
            sb.AppendLine("            Central.ActiveAlarmCount = Plc.ByteTransform.TransInt16(cb, 2);");
            sb.AppendLine("            for (int w = 0; w < 16; w++)");
            sb.AppendLine("                Central.AlarmWords[w] = Plc.ByteTransform.TransUInt16(cb, 10 + w * 2);");
            sb.AppendLine("            DispatchAlarmEdgeEvents();");
            sb.AppendLine();

            foreach (var grp in dbGroups)
            {
                int totalLen = grp.Max(x => x.StartByteOffset + x.ByteLength);
                if (totalLen <= 0) continue;
                string varName = "buf_" + QuickIoAllocator.SanitizeIdentifier(grp.Key.SubDevicePrefix);
                sb.AppendLine($"            // 一次性整块读取 [{grp.Key.SubDeviceName}] {grp.Key.IsolatedHmiDbName} (DB{grp.Key.DbNumber}, 共 {totalLen} 字节)");
                sb.AppendLine($"            var r_{varName} = Plc.Read(\"DB{grp.Key.DbNumber}.0\", {totalLen});");
                sb.AppendLine($"            if (!r_{varName}.IsSuccess) return r_{varName};");
                sb.AppendLine($"            byte[] {varName} = r_{varName}.Content;");
                foreach (var item in grp)
                {
                    string prop = $"{QuickIoAllocator.SanitizeIdentifier(item.SubDevicePrefix)}_{QuickIoAllocator.SanitizeIdentifier(item.SymbolName)}";
                    if (TryExtractOffset(item.HslStatusHomeAddr, out int hb, out int hbit))
                        sb.AppendLine($"            State_{prop}.AtHome = GetBit({varName}, {hb}, {hbit});");
                    if (TryExtractOffset(item.HslStatusWorkAddr, out int wb, out int wbit))
                        sb.AppendLine($"            State_{prop}.AtWork = GetBit({varName}, {wb}, {wbit});");
                    if (TryExtractOffset(item.HslStatusErrorAddr, out int eb, out int ebit))
                        sb.AppendLine($"            State_{prop}.HasError = GetBit({varName}, {eb}, {ebit});");
                    if (TryExtractWordOffset(item.HslValueAddr, out int vb))
                    {
                        if (string.Equals(item.ValueDataType, "Real", StringComparison.OrdinalIgnoreCase))
                            sb.AppendLine($"            State_{prop}.NumericValue = Plc.ByteTransform.TransSingle({varName}, {vb});");
                        else
                            sb.AppendLine($"            State_{prop}.NumericValue = Plc.ByteTransform.TransInt16({varName}, {vb});");
                    }
                }
                sb.AppendLine();
            }

            sb.AppendLine("            return OperateResult.CreateSuccessResult();");
            sb.AppendLine("        }");
            sb.AppendLine();

            // ---- 集中总控与断电保持配方写入 ----
            sb.AppendLine("        #region 集中总控 DB_CentralCtrl 与断电保持配方 DB_Param_Retain 操作");
            sb.AppendLine($"        public OperateResult CmdSwitchAuto() => Plc.Write(\"DB{centralDb}.0.0\", true);");
            sb.AppendLine($"        public OperateResult CmdSwitchManual() => Plc.Write(\"DB{centralDb}.0.1\", true);");
            sb.AppendLine($"        public OperateResult CmdStartAll() => Plc.Write(\"DB{centralDb}.0.2\", true);");
            sb.AppendLine($"        public OperateResult CmdStopAll() => Plc.Write(\"DB{centralDb}.0.3\", true);");
            sb.AppendLine($"        public OperateResult CmdPause(bool pause) => Plc.Write(\"DB{centralDb}.0.4\", pause);");
            sb.AppendLine($"        public OperateResult CmdResetAllAlarms() => Plc.Write(\"DB{centralDb}.0.5\", true);");
            sb.AppendLine($"        public OperateResult CmdHomeAllStations() => Plc.Write(\"DB{centralDb}.0.6\", true);");
            sb.AppendLine($"        public OperateResult WriteRecipeId(short recipeId) => Plc.Write(\"DB{retainDb}.0\", recipeId);");
            sb.AppendLine($"        public OperateResult WriteGlobalSpeedPct(short pct) => Plc.Write(\"DB{retainDb}.2\", pct);");
            sb.AppendLine("        #endregion");
            sb.AppendLine();

            // ---- 各设备强类型手动控制与兼容读取方法 ----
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

            sb.AppendLine("        private void DispatchAlarmEdgeEvents()");
            sb.AppendLine("        {");
            sb.AppendLine("            _activeAlarms.Clear();");
            sb.AppendLine("            foreach (var def in AlarmCatalog)");
            sb.AppendLine("            {");
            sb.AppendLine("                bool now = (Central.AlarmWords[def.WordIndex] & (1 << def.BitInWord)) != 0;");
            sb.AppendLine("                if (now) _activeAlarms.Add(def);");
            sb.AppendLine("                if (now && !_prevAlarmBits[def.BitIndex]) OnAlarmRaised?.Invoke(def);");
            sb.AppendLine("                else if (!now && _prevAlarmBits[def.BitIndex]) OnAlarmCleared?.Invoke(def);");
            sb.AppendLine("                _prevAlarmBits[def.BitIndex] = now;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        private static bool GetBit(byte[] buf, int byteOffset, int bitOffset)");
            sb.AppendLine("            => buf != null && byteOffset >= 0 && byteOffset < buf.Length && ((buf[byteOffset] & (1 << bitOffset)) != 0);");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static bool TryExtractOffset(string hslAddr, out int byteOff, out int bitOff)
        {
            byteOff = bitOff = 0;
            if (string.IsNullOrWhiteSpace(hslAddr)) return false;
            var parts = hslAddr.Trim().Split('.');
            return parts.Length == 3 && int.TryParse(parts[1], out byteOff) && int.TryParse(parts[2], out bitOff);
        }

        private static bool TryExtractWordOffset(string hslAddr, out int byteOff)
        {
            byteOff = 0;
            if (string.IsNullOrWhiteSpace(hslAddr)) return false;
            var parts = hslAddr.Trim().Split('.');
            return parts.Length >= 2 && int.TryParse(parts[1], out byteOff);
        }

        private static string Esc(string s) => (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
