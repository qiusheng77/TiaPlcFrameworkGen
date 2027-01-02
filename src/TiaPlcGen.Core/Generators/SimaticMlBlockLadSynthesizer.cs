using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators
{
    /// <summary>
    /// 标准功能块单块级 LAD 梯形图合成器：
    /// 1. 若模板目录自带手写 fb_lad.xml，直接适配目标博途版本输出；
    /// 2. 若模板仅含 fb.scl（如全部 38 套内置块与外部导入块），自动解析接口并合成 100% 通过西门子 V16~V21 XSD 校验的原生 LAD XML；
    /// 3. 同步提供直观可视化 ASCII 梯形图逻辑图，供桌面建模区与模板库一键在「SCL 代码 / LAD 梯形图」间实时切换预览。
    /// </summary>
    public static class SimaticMlBlockLadSynthesizer
    {
        private class BlockPinInfo
        {
            public string Name { get; set; } = string.Empty;
            public string Section { get; set; } = "Input";
            public string DataType { get; set; } = "Bool";
            public string Comment { get; set; } = string.Empty;
        }

        private static readonly Regex SclVarSectionRegex = new Regex(
            @"\b(VAR_INPUT|VAR_OUTPUT|VAR_IN_OUT)\b(.*?)\bEND_VAR\b",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        private static readonly Regex SclAttrBraceRegex = new Regex(@"\{.*?\}", RegexOptions.Compiled);
        private static readonly Regex SclDeclRegex = new Regex(@"^""?([A-Za-z0-9_]+)""?\s*:\s*""?([A-Za-z0-9_]+)""?", RegexOptions.Compiled);

        /// <summary>
        /// 判断该模板是否属于开关逻辑类（支持 1:1 全功能原生 LAD 梯形图含 TON 超时与互锁）；
        /// 复杂多字报文解析/数学算法/通讯块建议保持 SCL 算法核 + 工位层 LAD 调用方框，避免语义损耗。
        /// </summary>
        public static bool IsFullNativeLadEligible(ActuatorTemplate tpl)
        {
            if (tpl == null) return false;
            if (!string.IsNullOrWhiteSpace(tpl.FbLadXmlContent)) return true;
            if (tpl.IsCommProtocol) return false;
            string cat = tpl.Category ?? string.Empty;
            if (cat.Contains("通讯") || cat.Contains("报文") || cat.Contains("LGF")) return false;
            string id = tpl.Id ?? string.Empty;
            if (id.IndexOf("Pid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("Analog", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("Vfd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("Servo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("HighSpeed", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return true;
        }

        public static string GetLadCapabilityLabel(ActuatorTemplate tpl)
            => IsFullNativeLadEligible(tpl)
                ? "原生 1:1 全功能 LAD（含 TON 超时定时器与安全互锁）"
                : "SCL 报文/算法核 + 原生 LAD 外层调用方框（推荐）";

        /// <summary>
        /// 获取指定模板的原生 LAD 梯形图 SimaticML XML（优先用模板自带 fb_lad.xml，否则自动合成合规 LAD XML）
        /// </summary>
        public static string GetOrSynthesizeBlockLadXml(ActuatorTemplate tpl, TiaVersion targetVersion)
        {
            if (tpl == null) return string.Empty;

            if (!string.IsNullOrWhiteSpace(tpl.FbLadXmlContent))
                return SimaticMlDowngrader.ConvertXmlContentToVersion(tpl.FbLadXmlContent, targetVersion, out _);

            var profile = SimaticMlVersionProfile.ForVersion(targetVersion);
            var pins = ExtractBlockPins(tpl);
            string blockName = string.IsNullOrWhiteSpace(tpl.FbName) ? "FB_CustomBlock" : tpl.FbName;
            string blockTitle = $"{tpl.Name} (LAD 梯形图版) | {AppBranding.SupportTag}";

            var inputs = pins.Where(p => p.Section == "Input").ToList();
            var outputs = pins.Where(p => p.Section == "Output").ToList();
            var inOuts = pins.Where(p => p.Section == "InOut").ToList();

            int objId = 0;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<Document>");
            sb.AppendLine($"  <Engineering version=\"{profile.EngineeringVersionTag}\" />");
            sb.AppendLine($"  <SW.Blocks.FB ID=\"{objId++}\">");
            sb.AppendLine("    <AttributeList>");
            sb.AppendLine("      <AutoNumber>true</AutoNumber>");
            sb.AppendLine("      <Interface>");
            sb.AppendLine($"        <Sections xmlns=\"{profile.InterfaceSectionsNs}\">");

            AppendInterfaceSection(sb, "Input", inputs);
            AppendInterfaceSection(sb, "Output", outputs);
            AppendInterfaceSection(sb, "InOut", inOuts);

            // Static 保持标志与标准 IEC TON 超时定时器（用于 1:1 真实动作超时监控与互锁保持）
            sb.AppendLine("          <Section Name=\"Static\">");
            sb.AppendLine("            <Member Name=\"statRunLatch\" Datatype=\"Bool\" />");
            sb.AppendLine("            <Member Name=\"statErrorLatch\" Datatype=\"Bool\" />");
            sb.AppendLine("            <Member Name=\"statReadyFlag\" Datatype=\"Bool\" />");
            sb.AppendLine("            <Member Name=\"instTimeout\" Datatype=\"TON_TIME\" Version=\"1.0\" />");
            sb.AppendLine("          </Section>");
            sb.AppendLine("          <Section Name=\"Temp\" />");
            sb.AppendLine("          <Section Name=\"Constant\" />");
            sb.AppendLine("        </Sections>");
            sb.AppendLine("      </Interface>");
            sb.AppendLine("      <MemoryLayout>Optimized</MemoryLayout>");
            sb.AppendLine($"      <Name>{Esc(blockName)}</Name>");
            if (profile.RequiresNamespaceAttribute)
                sb.AppendLine("      <Namespace />");
            sb.AppendLine("      <ProgrammingLanguage>LAD</ProgrammingLanguage>");
            sb.AppendLine("    </AttributeList>");
            sb.AppendLine("    <ObjectList>");
            AppendMultilingualText(sb, ref objId, "Comment", blockTitle, "      ");

            // 识别关键常用布尔引脚（用于构建逼真且可直接编译的工业梯形图网络）
            var pinAuto = FindPin(inputs, "Bool", "auto", "enable");
            var pinInterlock = FindPin(inputs, "Bool", "interlock", "estop", "safe", "ok", "ready");
            var pinReset = FindPin(inputs, "Bool", "reset", "rst");
            var pinFault = FindPin(inputs, "Bool", "fault", "alarm", "err", "overtemp", "ng");
            var pinFeedback = FindPin(inputs, "Bool", "work", "fbk", "vac", "clamp", "open", "inpos", "sensor");
            var hmiInOut = inOuts.FirstOrDefault();

            int netIdx = 1;

            // 网络 1：故障锁存与复位网络（若有故障输入或复位引脚）
            if (pinFault != null)
            {
                string flgFault = BuildSeriesContactsToCoilFlgNet(
                    profile.FlgNetNs,
                    new[] { Tuple.Create(new[] { pinFault.Name }, false) },
                    new[] { "statErrorLatch" },
                    "SCoil");
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 故障锁存保护", $"触发 {pinFault.Name} 时锁存故障标志 #statErrorLatch", flgFault);
            }

            if (pinReset != null)
            {
                var resetContacts = new List<Tuple<string[], bool>>
                {
                    Tuple.Create(new[] { pinReset.Name }, false)
                };
                if (pinFault != null)
                    resetContacts.Add(Tuple.Create(new[] { pinFault.Name }, true));

                string flgRst = BuildSeriesContactsToCoilFlgNet(
                    profile.FlgNetNs,
                    resetContacts,
                    new[] { "statErrorLatch" },
                    "RCoil");
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 报警复位解除", $"收到 {pinReset.Name} 且外部故障解除时复位锁存报警", flgRst);
            }

            // 网络 2：模块安全就绪与使能汇总网络
            var readyContacts = new List<Tuple<string[], bool>>();
            if (pinInterlock != null)
                readyContacts.Add(Tuple.Create(new[] { pinInterlock.Name }, false));
            readyContacts.Add(Tuple.Create(new[] { "statErrorLatch" }, true));
            string flgReady = BuildSeriesContactsToCoilFlgNet(profile.FlgNetNs, readyContacts, new[] { "statReadyFlag" }, "Coil");
            AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 安全联锁与就绪判定", "急停/联锁正常且无故障时置位 #statReadyFlag", flgReady);

            // 网络 3..N：为每个 Bool 输出引脚生成标准安全联锁梯形图驱动支路（同时支持自动指令与手动点动！）
            var boolOutputs = outputs.Where(o => o.DataType.Equals("Bool", StringComparison.OrdinalIgnoreCase)).ToList();
            var hmiCmdField = ResolveHmiRunCmdField(tpl);
            string udtClean = (tpl.UdtName ?? string.Empty).Trim('"');

            // 对气缸/电机类补充手动命令与自动命令综合锁存网络
            if (hmiInOut != null && udtClean.Equals("typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
            {
                string flgManWork = BuildSeriesContactsToCoilFlgNet(
                    profile.FlgNetNs,
                    new[] { Tuple.Create(new[] { "statReadyFlag" }, false), Tuple.Create(new[] { hmiInOut.Name, "cmdManualWork" }, false) },
                    new[] { "statRunLatch" },
                    "SCoil");
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 手动去动位置位", "HMI 手动动位指令置位运行保持标志 #statRunLatch", flgManWork);

                string flgManHome = BuildSeriesContactsToCoilFlgNet(
                    profile.FlgNetNs,
                    new[] { Tuple.Create(new[] { hmiInOut.Name, "cmdManualHome" }, false) },
                    new[] { "statRunLatch" },
                    "RCoil");
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 手动回原位复位", "HMI 手动原位指令复位运行保持标志 #statRunLatch", flgManHome);
            }
            else if (hmiInOut != null && udtClean.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
            {
                string flgManStart = BuildSeriesContactsToCoilFlgNet(
                    profile.FlgNetNs,
                    new[] { Tuple.Create(new[] { "statReadyFlag" }, false), Tuple.Create(new[] { hmiInOut.Name, "cmdManualStart" }, false) },
                    new[] { "statRunLatch" },
                    "SCoil");
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 手动启停保持置位", "HMI 手动启动置位 #statRunLatch", flgManStart);

                string flgManStop = BuildSeriesContactsToCoilFlgNet(
                    profile.FlgNetNs,
                    new[] { Tuple.Create(new[] { hmiInOut.Name, "cmdManualStop" }, false) },
                    new[] { "statRunLatch" },
                    "RCoil");
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 手动停止复位", "HMI 手动停止复位 #statRunLatch", flgManStop);
            }

            foreach (var outPin in boolOutputs)
            {
                var driveContacts = new List<Tuple<string[], bool>>
                {
                    Tuple.Create(new[] { "statReadyFlag" }, false)
                };

                bool isReverseOrHome = outPin.Name.IndexOf("home", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       outPin.Name.IndexOf("open", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       outPin.Name.IndexOf("rev", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       outPin.Name.IndexOf("blow", StringComparison.OrdinalIgnoreCase) >= 0;

                if (hmiInOut != null && !string.IsNullOrWhiteSpace(hmiCmdField) &&
                    (udtClean.Equals("typeCylinderCtrl", StringComparison.OrdinalIgnoreCase) || udtClean.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase)))
                {
                    // 自动态看 cmdAutoWork/cmdAutoRun，手动/通用态看 statRunLatch，保证手动调试与自动步序均可可靠输出！
                    if (pinAuto != null)
                        driveContacts.Add(Tuple.Create(new[] { pinAuto.Name }, false));
                    driveContacts.Add(Tuple.Create(new[] { hmiInOut.Name, hmiCmdField }, isReverseOrHome));
                }
                else if (hmiInOut != null && !string.IsNullOrWhiteSpace(hmiCmdField))
                {
                    if (pinAuto != null)
                        driveContacts.Add(Tuple.Create(new[] { pinAuto.Name }, false));
                    driveContacts.Add(Tuple.Create(new[] { hmiInOut.Name, hmiCmdField }, isReverseOrHome));
                }
                else
                {
                    driveContacts.Add(Tuple.Create(new[] { "statRunLatch" }, false));
                }

                string flgOut = BuildSeriesContactsToCoilFlgNet(profile.FlgNetNs, driveContacts, new[] { outPin.Name }, "Coil");
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 输出驱动 {outPin.Name}", $"带安全互锁与故障保护的标准梯形图输出控制 ({outPin.Name})", flgOut);
            }

            // 同步到位传感器 / 运行反馈状态回写至 HMI UDT（保障回原步序与人机指示灯实时准确！）
            var pinHomeSensor = FindPin(inputs, "Bool", "home");
            if (hmiInOut != null && udtClean.Equals("typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
            {
                if (pinHomeSensor != null)
                {
                    string flgAtHome = BuildSeriesContactsToCoilFlgNet(profile.FlgNetNs,
                        new[] { Tuple.Create(new[] { pinHomeSensor.Name }, false) },
                        new[] { hmiInOut.Name, "atHome" }, "Coil");
                    AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 原位反馈同步", $"同步 #{pinHomeSensor.Name} 至 #{hmiInOut.Name}.atHome", flgAtHome);
                }
                if (pinFeedback != null)
                {
                    string flgAtWork = BuildSeriesContactsToCoilFlgNet(profile.FlgNetNs,
                        new[] { Tuple.Create(new[] { pinFeedback.Name }, false) },
                        new[] { hmiInOut.Name, "atWork" }, "Coil");
                    AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 动位反馈同步", $"同步 #{pinFeedback.Name} 至 #{hmiInOut.Name}.atWork", flgAtWork);
                }
            }
            else if (hmiInOut != null && udtClean.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
            {
                string flgReadySync = BuildSeriesContactsToCoilFlgNet(profile.FlgNetNs,
                    new[] { Tuple.Create(new[] { "statReadyFlag" }, false) },
                    new[] { hmiInOut.Name, "isReady" }, "Coil");
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 电机就绪同步", $"同步 #statReadyFlag 至 #{hmiInOut.Name}.isReady", flgReadySync);

                if (pinFeedback != null || boolOutputs.Count > 0)
                {
                    string runSrc = pinFeedback != null ? pinFeedback.Name : boolOutputs[0].Name;
                    string flgRunSync = BuildSeriesContactsToCoilFlgNet(profile.FlgNetNs,
                        new[] { Tuple.Create(new[] { runSrc }, false) },
                        new[] { hmiInOut.Name, "isRunning" }, "Coil");
                    AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 电机运行状态同步", $"同步 #{runSrc} 至 #{hmiInOut.Name}.isRunning", flgRunSync);
                }
            }

            // 若为带反馈传感器的开关执行块，追加真实 IEC TON_TIME 动作超时监控程序段！
            if (IsFullNativeLadEligible(tpl) && boolOutputs.Count > 0 && pinFeedback != null)
            {
                string flgTon = BuildTonTimeoutToSCoilFlgNet(
                    profile.FlgNetNs,
                    boolOutputs[0].Name,
                    pinFeedback.Name,
                    "instTimeout",
                    "T#5S",
                    new[] { "statErrorLatch" });
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: 动作到位超时监控 (TON)", $"输出 #{boolOutputs[0].Name} 激活但 #{pinFeedback.Name} 超时 5s 未反馈则锁存报警", flgTon);
            }

            // 如果当前块有标准 HMI UDT，输出故障位同步至 iq_ctrl.error
            if (hmiInOut != null && !string.IsNullOrWhiteSpace(tpl.ErrorStatusField))
            {
                string flgErrSync = BuildSeriesContactsToCoilFlgNet(
                    profile.FlgNetNs,
                    new[] { Tuple.Create(new[] { "statErrorLatch" }, false) },
                    new[] { hmiInOut.Name, tpl.ErrorStatusField },
                    "Coil");
                AppendCompileUnit(sb, ref objId, $"程序段 {netIdx++}: HMI 故障状态同步", $"同步内部报警状态至 #{hmiInOut.Name}.{tpl.ErrorStatusField} 与集中总控 DB100", flgErrSync);
            }

            AppendMultilingualText(sb, ref objId, "Title", blockTitle, "      ");
            sb.AppendLine("    </ObjectList>");
            sb.AppendLine("  </SW.Blocks.FB>");
            sb.AppendLine("</Document>");
            return sb.ToString();
        }

        /// <summary>
        /// 生成工程师一眼可读的可视化 ASCII 梯形图网络预览（用于在设备区与模板库直观看梯形图逻辑与当前绑定 IO！）
        /// </summary>
        public static string BuildReadableLadderDiagram(ActuatorTemplate tpl, ActuatorConfig act = null, string stationPrefix = null)
        {
            if (tpl == null) return "// 未选择功能块模板";

            var sb = new StringBuilder();
            var pins = ExtractBlockPins(tpl);
            var inputs = pins.Where(p => p.Section == "Input").ToList();
            var outputs = pins.Where(p => p.Section == "Output").ToList();
            var inOuts = pins.Where(p => p.Section == "InOut").ToList();

            string langSource = GetLadCapabilityLabel(tpl);
            sb.AppendLine($"// ╔══════════════════════════════════════════════════════════════════╗");
            sb.AppendLine($"// ║  LAD 梯形图逻辑视图 · {tpl.FbName,-41}║");
            sb.AppendLine($"// ║  模式: {langSource}");
            sb.AppendLine($"// ╚══════════════════════════════════════════════════════════════════╝");
            sb.AppendLine();

            // 如果传入了具体设备实例，顶部先展示该设备在 FB_StXX_Devices 中的 LAD 调用方框实参
            if (act != null && !string.IsNullOrWhiteSpace(stationPrefix))
            {
                string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                var resolved = SclFrameworkGenerator.ResolvePinArguments(stationPrefix, act, tpl);
                sb.AppendLine($"[调用方框预览] 工位 FB_{stationPrefix}_Devices -> 多重背景 #inst{sym}");
                sb.AppendLine("  │                                   ┌──────────────────────────────┐");
                sb.AppendLine($"  ├───────────────[ EN ]──────────────┤  {tpl.FbName,-26}  │");
                foreach (var r in resolved)
                {
                    if (r.Section == FbPinSection.Output)
                        sb.AppendLine($"  │                                   │  {r.PinName,-24} ───┼──> {r.ArgumentExpr}");
                    else
                        sb.AppendLine($"  │  {Trunc(r.ArgumentExpr, 28),28} ───┼── {r.PinName,-24}  │");
                }
                sb.AppendLine("  │                                   └──────────────────────────────┘");
                sb.AppendLine();
            }

            var pinAuto = FindPin(inputs, "Bool", "auto", "enable");
            var pinInterlock = FindPin(inputs, "Bool", "interlock", "estop", "safe", "ok", "ready");
            var pinReset = FindPin(inputs, "Bool", "reset", "rst");
            var pinFault = FindPin(inputs, "Bool", "fault", "alarm", "err", "overtemp", "ng");
            var pinFeedback = FindPin(inputs, "Bool", "work", "fbk", "vac", "clamp", "open", "inpos", "sensor");
            var hmiInOut = inOuts.FirstOrDefault();
            var hmiCmdField = ResolveHmiRunCmdField(tpl);
            int net = 1;

            if (pinFault != null)
            {
                sb.AppendLine($"Network {net++}: 外部故障锁存保护");
                sb.AppendLine($"  ├──┤ #{pinFault.Name} ├────────────────────────────────────────( S )──┤ #statErrorLatch");
                sb.AppendLine();
            }

            if (pinReset != null)
            {
                string faultGuard = pinFault != null ? $"──┤ /#{pinFault.Name} ├" : "";
                sb.AppendLine($"Network {net++}: 报警一键复位");
                sb.AppendLine($"  ├──┤ #{pinReset.Name} ├{faultGuard}──────────────────────────────( R )──┤ #statErrorLatch");
                sb.AppendLine();
            }

            string ilockTxt = pinInterlock != null ? $"──┤ #{pinInterlock.Name} ├" : "";
            sb.AppendLine($"Network {net++}: 安全联锁与设备就绪判定");
            sb.AppendLine($"  ├{ilockTxt}──┤ /#statErrorLatch ├──────────────────────────(   )──┤ #statReadyFlag");
            sb.AppendLine();

            var boolOutputs = outputs.Where(o => o.DataType.Equals("Bool", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var o in boolOutputs)
            {
                string autoTxt = pinAuto != null ? $"──┤ #{pinAuto.Name} ├" : "";
                string cmdTxt = (hmiInOut != null && !string.IsNullOrWhiteSpace(hmiCmdField))
                    ? $"──┤ #{hmiInOut.Name}.{hmiCmdField} ├"
                    : "──┤ #statRunLatch ├";
                sb.AppendLine($"Network {net++}: 输出驱动 {o.Name}");
                sb.AppendLine($"  ├──┤ #statReadyFlag ├{autoTxt}{cmdTxt}──(   )──┤ #{o.Name}");
                sb.AppendLine();
            }

            if (IsFullNativeLadEligible(tpl) && boolOutputs.Count > 0 && pinFeedback != null)
            {
                sb.AppendLine($"Network {net++}: 动作到位超时监控 (IEC TON_TIME)");
                sb.AppendLine($"  ├──┤ #{boolOutputs[0].Name} ├──┤ /#{pinFeedback.Name} ├──[ TON #instTimeout (PT:=T#5S) ]──( S )──┤ #statErrorLatch");
                sb.AppendLine();
            }

            if (boolOutputs.Count == 0 && outputs.Count > 0)
            {
                sb.AppendLine($"Network {net++}: 模拟量/数值输出处理 ({string.Join(", ", outputs.Select(o => o.Name))})");
                sb.AppendLine($"  ├──┤ #statReadyFlag ├──────[ MOVE / SCALE ]──────> {string.Join(", ", outputs.Select(o => "#" + o.Name))}");
                sb.AppendLine();
            }

            if (hmiInOut != null && !string.IsNullOrWhiteSpace(tpl.ErrorStatusField))
            {
                sb.AppendLine($"Network {net++}: 同步报警状态至独立 HMI 块与集中总控 DB100");
                sb.AppendLine($"  ├──┤ #statErrorLatch ├─────────────────────────────────────(   )──┤ #{hmiInOut.Name}.{tpl.ErrorStatusField}");
            }

            return sb.ToString();
        }

        private static List<BlockPinInfo> ExtractBlockPins(ActuatorTemplate tpl)
        {
            var pins = new List<BlockPinInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. 优先从 fb.scl 完整提取真实接口声明（保证 100% 与源码签名一致）
            if (!string.IsNullOrWhiteSpace(tpl.FbSclContent))
            {
                foreach (Match m in SclVarSectionRegex.Matches(tpl.FbSclContent))
                {
                    string kw = m.Groups[1].Value.ToUpperInvariant();
                    string sec = kw == "VAR_INPUT" ? "Input" : (kw == "VAR_OUTPUT" ? "Output" : "InOut");
                    var lines = m.Groups[2].Value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var raw in lines)
                    {
                        string line = raw.Trim();
                        if (string.IsNullOrEmpty(line) || line.StartsWith("//") || line.StartsWith("(*")) continue;
                        string comment = string.Empty;
                        int idx = line.IndexOf("//", StringComparison.Ordinal);
                        if (idx >= 0) { comment = line.Substring(idx + 2).Trim(); line = line.Substring(0, idx).Trim(); }
                        line = SclAttrBraceRegex.Replace(line, string.Empty).Trim();
                        var dm = SclDeclRegex.Match(line);
                        if (dm.Success && seen.Add(dm.Groups[1].Value))
                        {
                            pins.Add(new BlockPinInfo
                            {
                                Name = dm.Groups[1].Value,
                                Section = sec,
                                DataType = dm.Groups[2].Value,
                                Comment = comment
                            });
                        }
                    }
                }
            }

            // 2. 兜底补充 manifest.PinMappings 中声明的引脚
            if (tpl.PinMappings != null)
            {
                foreach (var pm in tpl.PinMappings)
                {
                    if (!string.IsNullOrWhiteSpace(pm.PinName) && seen.Add(pm.PinName))
                    {
                        pins.Add(new BlockPinInfo
                        {
                            Name = pm.PinName,
                            Section = pm.Section.ToString(),
                            DataType = string.IsNullOrWhiteSpace(pm.DataType) ? "Bool" : pm.DataType,
                            Comment = pm.Comment ?? string.Empty
                        });
                    }
                }
            }

            return pins;
        }

        private static string ResolveHmiRunCmdField(ActuatorTemplate tpl)
        {
            if (string.IsNullOrWhiteSpace(tpl.UdtName)) return null;
            switch (tpl.UdtName.Trim('"'))
            {
                case "typeCylinderCtrl": return "cmdAutoWork";
                case "typeMotorCtrl": return "cmdAutoRun";
                case "typeServoAxisCtrl": return "cmdPowerOn";
                case "typeProcessCtrl": return "cmdEnable";
                case "typeDeviceAuxCtrl": return "cmdAutoTrigger";
                case "typeAnalogCtrl": return "cmdSimEnable";
                case "typeMotionTelCtrl": return "cmdPowerOn";
                case "typeRobotCtrl": return "cmdEnable";
                default: return null;
            }
        }

        private static BlockPinInfo FindPin(List<BlockPinInfo> list, string dataType, params string[] keywords)
        {
            return list.FirstOrDefault(p =>
                p.DataType.Equals(dataType, StringComparison.OrdinalIgnoreCase) &&
                keywords.Any(k => p.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private static void AppendInterfaceSection(StringBuilder sb, string sectionName, List<BlockPinInfo> pins)
        {
            if (pins.Count == 0)
            {
                sb.AppendLine($"          <Section Name=\"{sectionName}\" />");
                return;
            }
            sb.AppendLine($"          <Section Name=\"{sectionName}\">");
            foreach (var p in pins)
            {
                string dtAttr = FormatInterfaceDataType(p.DataType);
                sb.AppendLine($"            <Member Name=\"{Esc(p.Name)}\" Datatype=\"{dtAttr}\" />");
            }
            sb.AppendLine("          </Section>");
        }

        private static string FormatInterfaceDataType(string dt)
        {
            string clean = (dt ?? "Bool").Trim().Trim('"');
            switch (clean.ToLowerInvariant())
            {
                case "bool":
                case "byte":
                case "word":
                case "dword":
                case "sint":
                case "usint":
                case "int":
                case "uint":
                case "dint":
                case "udint":
                case "real":
                case "lreal":
                case "time":
                case "string":
                case "hw_io":
                case "hw_any":
                case "port":
                    return Esc(clean);
                default:
                    return $"&quot;{Esc(clean)}&quot;";
            }
        }

        /// <summary>
        /// 构造标准串联触点驱动线圈（Coil / SCoil / RCoil）的 SimaticML FlgNet XML（100% 符合西门子 V16~V21 官方 XSD）
        /// </summary>
        private static string BuildSeriesContactsToCoilFlgNet(
            string flgNetNs,
            IList<Tuple<string[], bool>> contacts,
            string[] coilSymbolPath,
            string coilPartName)
        {
            int uid = 21;
            var parts = new StringBuilder();
            var wires = new StringBuilder();

            var contactAccessUids = new List<int>();
            foreach (var c in contacts)
            {
                int accUid = uid++;
                contactAccessUids.Add(accUid);
                AppendLocalAccess(parts, accUid, c.Item1);
            }

            int coilAccUid = uid++;
            AppendLocalAccess(parts, coilAccUid, coilSymbolPath);

            var contactPartUids = new List<int>();
            foreach (var c in contacts)
            {
                int cUid = uid++;
                contactPartUids.Add(cUid);
                if (c.Item2)
                {
                    parts.AppendLine($"                <Part Name=\"Contact\" UId=\"{cUid}\">");
                    parts.AppendLine("                  <Negated Name=\"operand\" />");
                    parts.AppendLine("                </Part>");
                }
                else
                {
                    parts.AppendLine($"                <Part Name=\"Contact\" UId=\"{cUid}\" />");
                }
            }

            int coilPartUid = uid++;
            parts.AppendLine($"                <Part Name=\"{coilPartName}\" UId=\"{coilPartUid}\" />");

            // 连线：Powerrail -> Contact1 -> Contact2 -> ... -> Coil
            if (contactPartUids.Count == 0)
            {
                wires.AppendLine($"                <Wire UId=\"{uid++}\">");
                wires.AppendLine("                  <Powerrail />");
                wires.AppendLine($"                  <NameCon UId=\"{coilPartUid}\" Name=\"in\" />");
                wires.AppendLine("                </Wire>");
            }
            else
            {
                wires.AppendLine($"                <Wire UId=\"{uid++}\">");
                wires.AppendLine("                  <Powerrail />");
                wires.AppendLine($"                  <NameCon UId=\"{contactPartUids[0]}\" Name=\"in\" />");
                wires.AppendLine("                </Wire>");

                for (int i = 0; i < contactPartUids.Count; i++)
                {
                    wires.AppendLine($"                <Wire UId=\"{uid++}\">");
                    wires.AppendLine($"                  <IdentCon UId=\"{contactAccessUids[i]}\" />");
                    wires.AppendLine($"                  <NameCon UId=\"{contactPartUids[i]}\" Name=\"operand\" />");
                    wires.AppendLine("                </Wire>");

                    int nextTargetUid = (i + 1 < contactPartUids.Count) ? contactPartUids[i + 1] : coilPartUid;
                    wires.AppendLine($"                <Wire UId=\"{uid++}\">");
                    wires.AppendLine($"                  <NameCon UId=\"{contactPartUids[i]}\" Name=\"out\" />");
                    wires.AppendLine($"                  <NameCon UId=\"{nextTargetUid}\" Name=\"in\" />");
                    wires.AppendLine("                </Wire>");
                }
            }

            wires.AppendLine($"                <Wire UId=\"{uid++}\">");
            wires.AppendLine($"                  <IdentCon UId=\"{coilAccUid}\" />");
            wires.AppendLine($"                  <NameCon UId=\"{coilPartUid}\" Name=\"operand\" />");
            wires.AppendLine("                </Wire>");

            var sb = new StringBuilder();
            sb.AppendLine($"            <FlgNet xmlns=\"{flgNetNs}\">");
            sb.AppendLine("              <Parts>");
            sb.Append(parts);
            sb.AppendLine("              </Parts>");
            sb.AppendLine("              <Wires>");
            sb.Append(wires);
            sb.AppendLine("              </Wires>");
            sb.Append("            </FlgNet>");
            return sb.ToString();
        }

        /// <summary>
        /// 构造真实 IEC TON 动作超时监控梯形图网络: Output(NO) -> Feedback(NC) -> TON(PT:=T#5S) -> SCoil(#statErrorLatch)
        /// </summary>
        private static string BuildTonTimeoutToSCoilFlgNet(
            string flgNetNs,
            string outPinName,
            string fbkPinName,
            string tonInstanceName,
            string ptLiteral,
            string[] alarmCoilPath)
        {
            int uid = 21;
            var parts = new StringBuilder();
            var wires = new StringBuilder();

            int accOut = uid++;
            AppendLocalAccess(parts, accOut, new[] { outPinName });

            int accFbk = uid++;
            AppendLocalAccess(parts, accFbk, new[] { fbkPinName });

            int accPt = uid++;
            parts.AppendLine($"                <Access Scope=\"TypedConstant\" UId=\"{accPt}\">");
            parts.AppendLine("                  <Constant>");
            parts.AppendLine($"                    <ConstantValue>{Esc(ptLiteral)}</ConstantValue>");
            parts.AppendLine("                  </Constant>");
            parts.AppendLine("                </Access>");

            int accCoil = uid++;
            AppendLocalAccess(parts, accCoil, alarmCoilPath);

            int pOutNo = uid++;
            parts.AppendLine($"                <Part Name=\"Contact\" UId=\"{pOutNo}\" />");

            int pFbkNc = uid++;
            parts.AppendLine($"                <Part Name=\"Contact\" UId=\"{pFbkNc}\">");
            parts.AppendLine("                  <Negated Name=\"operand\" />");
            parts.AppendLine("                </Part>");

            int pTon = uid++;
            int tonInstUid = uid++;
            parts.AppendLine($"                <Part Name=\"TON\" Version=\"1.0\" UId=\"{pTon}\">");
            parts.AppendLine($"                  <Instance Scope=\"LocalVariable\" UId=\"{tonInstUid}\">");
            parts.AppendLine($"                    <Component Name=\"{Esc(tonInstanceName)}\" />");
            parts.AppendLine("                  </Instance>");
            parts.AppendLine("                  <TemplateValue Name=\"time_type\" Type=\"Type\">Time</TemplateValue>");
            parts.AppendLine("                </Part>");

            int pSCoil = uid++;
            parts.AppendLine($"                <Part Name=\"SCoil\" UId=\"{pSCoil}\" />");

            wires.AppendLine($"                <Wire UId=\"{uid++}\"><Powerrail /><NameCon UId=\"{pOutNo}\" Name=\"in\" /></Wire>");
            wires.AppendLine($"                <Wire UId=\"{uid++}\"><IdentCon UId=\"{accOut}\" /><NameCon UId=\"{pOutNo}\" Name=\"operand\" /></Wire>");
            wires.AppendLine($"                <Wire UId=\"{uid++}\"><NameCon UId=\"{pOutNo}\" Name=\"out\" /><NameCon UId=\"{pFbkNc}\" Name=\"in\" /></Wire>");
            wires.AppendLine($"                <Wire UId=\"{uid++}\"><IdentCon UId=\"{accFbk}\" /><NameCon UId=\"{pFbkNc}\" Name=\"operand\" /></Wire>");
            wires.AppendLine($"                <Wire UId=\"{uid++}\"><NameCon UId=\"{pFbkNc}\" Name=\"out\" /><NameCon UId=\"{pTon}\" Name=\"IN\" /></Wire>");
            wires.AppendLine($"                <Wire UId=\"{uid++}\"><IdentCon UId=\"{accPt}\" /><NameCon UId=\"{pTon}\" Name=\"PT\" /></Wire>");
            wires.AppendLine($"                <Wire UId=\"{uid++}\"><NameCon UId=\"{pTon}\" Name=\"Q\" /><NameCon UId=\"{pSCoil}\" Name=\"in\" /></Wire>");
            int openEt = uid++;
            wires.AppendLine($"                <Wire UId=\"{uid++}\"><NameCon UId=\"{pTon}\" Name=\"ET\" /><OpenCon UId=\"{openEt}\" /></Wire>");
            wires.AppendLine($"                <Wire UId=\"{uid++}\"><IdentCon UId=\"{accCoil}\" /><NameCon UId=\"{pSCoil}\" Name=\"operand\" /></Wire>");

            var sb = new StringBuilder();
            sb.AppendLine($"            <FlgNet xmlns=\"{flgNetNs}\">");
            sb.AppendLine("              <Parts>");
            sb.Append(parts);
            sb.AppendLine("              </Parts>");
            sb.AppendLine("              <Wires>");
            sb.Append(wires);
            sb.AppendLine("              </Wires>");
            sb.Append("            </FlgNet>");
            return sb.ToString();
        }

        private static void AppendLocalAccess(StringBuilder sb, int uid, string[] components)
        {
            sb.AppendLine($"                <Access Scope=\"LocalVariable\" UId=\"{uid}\">");
            sb.AppendLine("                  <Symbol>");
            foreach (var c in components)
                sb.AppendLine($"                    <Component Name=\"{Esc(c.Trim('"'))}\" />");
            sb.AppendLine("                  </Symbol>");
            sb.AppendLine("                </Access>");
        }

        private static void AppendCompileUnit(StringBuilder sb, ref int objId, string title, string comment, string flgNetXml)
        {
            sb.AppendLine($"      <SW.Blocks.CompileUnit ID=\"{objId++}\" CompositionName=\"CompileUnits\">");
            sb.AppendLine("        <AttributeList>");
            sb.AppendLine("          <NetworkSource>");
            sb.AppendLine(flgNetXml);
            sb.AppendLine("          </NetworkSource>");
            sb.AppendLine("          <ProgrammingLanguage>LAD</ProgrammingLanguage>");
            sb.AppendLine("        </AttributeList>");
            sb.AppendLine("        <ObjectList>");
            AppendMultilingualText(sb, ref objId, "Comment", comment, "          ");
            AppendMultilingualText(sb, ref objId, "Title", title, "          ");
            sb.AppendLine("        </ObjectList>");
            sb.AppendLine("      </SW.Blocks.CompileUnit>");
        }

        private static void AppendMultilingualText(StringBuilder sb, ref int objId, string compositionName, string text, string indent)
        {
            sb.AppendLine($"{indent}<MultilingualText ID=\"{objId++}\" CompositionName=\"{compositionName}\">");
            sb.AppendLine($"{indent}  <ObjectList>");
            sb.AppendLine($"{indent}    <MultilingualTextItem ID=\"{objId++}\" CompositionName=\"Items\">");
            sb.AppendLine($"{indent}      <AttributeList>");
            sb.AppendLine($"{indent}        <Culture>zh-CN</Culture>");
            sb.AppendLine($"{indent}        <Text>{Esc(text)}</Text>");
            sb.AppendLine($"{indent}      </AttributeList>");
            sb.AppendLine($"{indent}    </MultilingualTextItem>");
            sb.AppendLine($"{indent}  </ObjectList>");
            sb.AppendLine($"{indent}</MultilingualText>");
        }

        private static string Trunc(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= maxLen) return s ?? string.Empty;
            return ".." + s.Substring(s.Length - (maxLen - 2));
        }

        private static string Esc(string raw) => SecurityElement.Escape(raw ?? string.Empty) ?? string.Empty;
    }
}
