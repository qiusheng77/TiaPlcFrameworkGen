using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators
{
    /// <summary>
    /// 西门子博途 SimaticML 原生梯形图（LAD）XML 生成引擎（支持 V16~V21 多版本）
    /// 遵循分层文件夹规范与模块 IO 隔离原则：不生成物理变量表，不直接关联任何实际 %I/%Q IO，
    /// 各工位设备驱动块仅访问本模块独立隔离块 "DB_IO_StXX" 与 "DB_HMI_StXX"。
    /// </summary>
    public static class SimaticMlLadGenerator
    {
        public static List<GeneratedCodeFile> GenerateSimaticMlFiles(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates)
        {
            var files = new List<GeneratedCodeFile>();
            var profile = SimaticMlVersionProfile.ForVersion(project.TargetTiaVersion);

            // 1. 按工位独立语言设置（或方案模式）生成原生 LAD 梯形图版设备驱动块 FB_StXX_Devices.xml
            foreach (var sub in project.SubDevices)
            {
                if (!TiaFolderLayout.ResolveStationDevicesUseLad(project, sub)) continue;
                string prefix = TiaFolderLayout.Prefix(sub);
                files.Add(TiaFolderLayout.Make(
                    category: "工位模块·设备驱动(LAD)",
                    fileName: $"FB_{prefix}_Devices.xml",
                    group: TiaFolderLayout.StationGroup(sub),
                    isType: false,
                    isXml: true,
                    content: BuildSubDeviceLadFbXml(sub, templates, profile)));
            }

            // 2. 按方案模式生成原生 LAD 梯形图版主组织块 OB1_Main.xml
            if (TiaFolderLayout.ResolveOb1UseLad(project))
            {
                files.Add(TiaFolderLayout.Make(
                    category: "系统·主循环 OB1(LAD)",
                    fileName: "OB1_Main.xml",
                    group: TiaFolderLayout.BlkSystem,
                    isType: false,
                    isXml: true,
                    content: BuildOb1MainLadXml(project, profile)));
            }

            // 3. 按单块独立语言设置（或 AllLad 全局模式）输出原生 LAD 梯形图标准功能块（自带 fb_lad.xml 或自动合规合成）
            var used = TiaFolderLayout.GetUsedTemplates(project, templates);
            var emittedLadFbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tpl in used)
            {
                if (!TiaFolderLayout.ResolveTemplateUseLad(project, tpl)) continue;
                if (!string.IsNullOrWhiteSpace(tpl.FbName) && emittedLadFbs.Add(tpl.FbName))
                {
                    string ladXml = SimaticMlBlockLadSynthesizer.GetOrSynthesizeBlockLadXml(tpl, project.TargetTiaVersion);
                    files.Add(TiaFolderLayout.Make(
                        category: "标准功能块库(LAD)",
                        fileName: $"{tpl.FbName}.xml",
                        group: TiaFolderLayout.BlkStdLib,
                        isType: false,
                        isXml: true,
                        content: ladXml));
                }
            }

            return files;
        }

        private static string BuildSubDeviceLadFbXml(
            SubDeviceConfig sub,
            IDictionary<string, ActuatorTemplate> templates,
            SimaticMlVersionProfile profile)
        {
            string prefix = TiaFolderLayout.Prefix(sub);
            string blockName = $"FB_{prefix}_Devices";
            string blockTitle = $"{sub.Name} 设备驱动块 (LAD · {TiaFolderLayout.IoDbName(sub)}) | {AppBranding.SupportTag}";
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
            sb.AppendLine("          <Section Name=\"Input\">");
            sb.AppendLine("            <Member Name=\"i_autoMode\" Datatype=\"Bool\" />");
            sb.AppendLine("            <Member Name=\"i_manualMode\" Datatype=\"Bool\" />");
            sb.AppendLine("            <Member Name=\"i_reset\" Datatype=\"Bool\" />");
            sb.AppendLine("            <Member Name=\"i_eStopOk\" Datatype=\"Bool\" />");
            sb.AppendLine("          </Section>");
            sb.AppendLine("          <Section Name=\"Output\">");
            sb.AppendLine("            <Member Name=\"o_stationError\" Datatype=\"Bool\" />");
            sb.AppendLine("          </Section>");
            sb.AppendLine("          <Section Name=\"InOut\" />");
            sb.AppendLine("          <Section Name=\"Static\">");

            foreach (var act in sub.Actuators)
            {
                if (!string.IsNullOrWhiteSpace(act.TemplateId) &&
                    templates.TryGetValue(act.TemplateId, out var tpl) &&
                    !string.IsNullOrWhiteSpace(tpl.FbName))
                {
                    string instName = "inst" + QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    sb.AppendLine($"            <Member Name=\"{Esc(instName)}\" Datatype=\"&quot;{Esc(tpl.FbName)}&quot;\" />");
                }
            }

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

            // 每个绑定了模板的执行器生成一个独立的 LAD 程序段（引脚全部绑定至本模块隔离 DB_IO_StXX 与 DB_HMI_StXX）
            int idx = 1;
            foreach (var act in sub.Actuators)
            {
                if (string.IsNullOrWhiteSpace(act.TemplateId) ||
                    !templates.TryGetValue(act.TemplateId, out var tpl) ||
                    string.IsNullOrWhiteSpace(tpl.FbName))
                {
                    continue;
                }

                string instName = "inst" + QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                var resolvedArgs = SclFrameworkGenerator.ResolvePinArguments(prefix, act, tpl);
                var fullPins = BuildCompletePinListForCall(tpl, resolvedArgs);
                string flgNet = BuildFbCallFlgNet(
                    profile.FlgNetNs,
                    tpl.FbName,
                    "FB",
                    isLocalInstance: true,
                    instancePath: new[] { instName },
                    pins: fullPins);

                AppendCompileUnitNetwork(sb, ref objId, $"程序段 {idx}: {act.Name} ({tpl.Name})", $"多重背景 #{instName} | 隔离块 {TiaFolderLayout.IoDbName(sub)}", flgNet);
                idx++;
            }

            AppendMultilingualText(sb, ref objId, "Title", blockTitle, "      ");
            sb.AppendLine("    </ObjectList>");
            sb.AppendLine("  </SW.Blocks.FB>");
            sb.AppendLine("</Document>");
            return sb.ToString();
        }

        private static string BuildOb1MainLadXml(PlcProjectConfig project, SimaticMlVersionProfile profile)
        {
            int objId = 0;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<Document>");
            sb.AppendLine($"  <Engineering version=\"{profile.EngineeringVersionTag}\" />");
            sb.AppendLine($"  <SW.Blocks.OB ID=\"{objId++}\">");
            sb.AppendLine("    <AttributeList>");
            sb.AppendLine("      <AutoNumber>false</AutoNumber>");
            sb.AppendLine("      <Interface>");
            sb.AppendLine($"        <Sections xmlns=\"{profile.InterfaceSectionsNs}\">");
            sb.AppendLine("          <Section Name=\"Input\">");
            sb.AppendLine("            <Member Name=\"Initial_Call\" Datatype=\"Bool\" Informative=\"true\">");
            sb.AppendLine("              <Comment>");
            sb.AppendLine("                <MultiLanguageText Lang=\"zh-CN\">Initial call of this OB</MultiLanguageText>");
            sb.AppendLine("              </Comment>");
            sb.AppendLine("            </Member>");
            sb.AppendLine("            <Member Name=\"Remanence\" Datatype=\"Bool\" Informative=\"true\">");
            sb.AppendLine("              <Comment>");
            sb.AppendLine("                <MultiLanguageText Lang=\"zh-CN\">=True, if remanent data are available</MultiLanguageText>");
            sb.AppendLine("              </Comment>");
            sb.AppendLine("            </Member>");
            sb.AppendLine("          </Section>");
            sb.AppendLine("          <Section Name=\"Temp\">");
            sb.AppendLine("            <Member Name=\"tempStErr\" Datatype=\"Bool\" />");
            sb.AppendLine("          </Section>");
            sb.AppendLine("          <Section Name=\"Constant\" />");
            sb.AppendLine("        </Sections>");
            sb.AppendLine("      </Interface>");
            sb.AppendLine("      <MemoryLayout>Optimized</MemoryLayout>");
            sb.AppendLine("      <Name>OB1_Main</Name>");
            if (profile.RequiresNamespaceAttribute)
                sb.AppendLine("      <Namespace />");
            sb.AppendLine("      <Number>1</Number>");
            sb.AppendLine("      <ProgrammingLanguage>LAD</ProgrammingLanguage>");
            sb.AppendLine("      <SecondaryType>ProgramCycle</SecondaryType>");
            sb.AppendLine("    </AttributeList>");
            sb.AppendLine("    <ObjectList>");
            AppendMultilingualText(sb, ref objId, "Comment", $"主循环 OB1_Main (6步极简调度) | {AppBranding.SupportTag}", "      ");

            // 1. 逐工位调用输入映射 FC_StXX_MapIn
            foreach (var sub in project.SubDevices)
            {
                string mapIn = TiaFolderLayout.MapInFcName(sub);
                AppendCompileUnitNetwork(sb, ref objId, $"01_输入映射: {sub.Name}", $"用户在此将实际输入映射至 {TiaFolderLayout.IoDbName(sub)}",
                    BuildFcNoArgCallFlgNet(profile.FlgNetNs, mapIn));
            }

            // 2. 断电保持参数同步 + 集中控制前同步 + 系统手自动模式管理
            AppendCompileUnitNetwork(sb, ref objId, "02_断电保持参数与点位加载", "从 DB_Param_Retain 同步设定参数与伺服点位配方",
                BuildFcNoArgCallFlgNet(profile.FlgNetNs, "FC_Param_Apply"));

            AppendCompileUnitNetwork(sb, ref objId, "02_集中控制指令下发", "同步 DB_CentralCtrl 集中手自动/复位指令",
                BuildFcNoArgCallFlgNet(profile.FlgNetNs, "FC_Central_PreSync"));

            var sysPins = new List<CallPinSpec>
            {
                new CallPinSpec { Name = "iq_sys", Section = "InOut", TypeName = "\"typeSysCtrl\"", ArgExpr = "\"DB_Sys\".sys" }
            };
            AppendCompileUnitNetwork(sb, ref objId, "02_系统手自动模式管理", "FB_SysModeManager (单背景 DB_Inst_SysMode)",
                BuildFbCallFlgNet(profile.FlgNetNs, "FB_SysModeManager", "FB", false, new[] { "DB_Inst_SysMode" }, sysPins));

            // 3. 逐工位简洁调用一键回原、工艺步序与设备驱动
            foreach (var sub in project.SubDevices)
            {
                string prefix = TiaFolderLayout.Prefix(sub);
                string devInstDb = TiaFolderLayout.DevicesInstDbName(sub);
                string homeInstDb = TiaFolderLayout.HomingInstDbName(sub);
                string seqInstDb = TiaFolderLayout.SequenceInstDbName(sub);

                var homePins = new List<CallPinSpec>
                {
                    new CallPinSpec { Name = "i_cmdHome", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_CentralCtrl\".Mode.cmdHomeAll" },
                    new CallPinSpec { Name = "i_eStopOk", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.eStopOk" },
                    new CallPinSpec { Name = "i_reset", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.cmdReset" },
                    new CallPinSpec { Name = "i_stationError", Section = "Input", TypeName = "Bool", ArgExpr = $"\"{devInstDb}\".o_stationError" },
                    new CallPinSpec { Name = "o_homed", Section = "Output", TypeName = "Bool", ArgExpr = null },
                    new CallPinSpec { Name = "o_homing", Section = "Output", TypeName = "Bool", ArgExpr = null },
                    new CallPinSpec { Name = "o_homeError", Section = "Output", TypeName = "Bool", ArgExpr = null },
                    new CallPinSpec { Name = "o_homeStep", Section = "Output", TypeName = "Int", ArgExpr = null }
                };
                AppendCompileUnitNetwork(sb, ref objId, $"03_工位回原: {sub.Name}", $"FB_{prefix}_Homing ({homeInstDb})",
                    BuildFbCallFlgNet(profile.FlgNetNs, $"FB_{prefix}_Homing", "FB", false, new[] { homeInstDb }, homePins));

                if (sub.GenerateSequenceBlock)
                {
                    var seqPins = new List<CallPinSpec>
                    {
                        new CallPinSpec { Name = "i_autoMode", Section = "Input", TypeName = "Bool", ArgExpr = $"\"DB_CentralCtrl\".Auto.{prefix}.effAuto" },
                        new CallPinSpec { Name = "i_start", Section = "Input", TypeName = "Bool", ArgExpr = $"\"DB_CentralCtrl\".Auto.{prefix}.effStart" },
                        new CallPinSpec { Name = "i_stop", Section = "Input", TypeName = "Bool", ArgExpr = $"\"DB_CentralCtrl\".Auto.{prefix}.effStop" },
                        new CallPinSpec { Name = "i_pause", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_CentralCtrl\".Mode.cmdPause" },
                        new CallPinSpec { Name = "i_reset", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.cmdReset" },
                        new CallPinSpec { Name = "i_homed", Section = "Input", TypeName = "Bool", ArgExpr = $"\"{homeInstDb}\".o_homed" },
                        new CallPinSpec { Name = "i_stationError", Section = "Input", TypeName = "Bool", ArgExpr = $"\"{devInstDb}\".o_stationError" },
                        new CallPinSpec { Name = "o_stepNumber", Section = "Output", TypeName = "Int", ArgExpr = null },
                        new CallPinSpec { Name = "o_running", Section = "Output", TypeName = "Bool", ArgExpr = null },
                        new CallPinSpec { Name = "o_stepError", Section = "Output", TypeName = "Bool", ArgExpr = null }
                    };
                    AppendCompileUnitNetwork(sb, ref objId, $"03_工位步序: {sub.Name}", $"FB_{prefix}_Sequence ({seqInstDb})",
                        BuildFbCallFlgNet(profile.FlgNetNs, $"FB_{prefix}_Sequence", "FB", false, new[] { seqInstDb }, seqPins));
                }

                var devPins = new List<CallPinSpec>
                {
                    new CallPinSpec { Name = "i_autoMode", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.inAutoMode" },
                    new CallPinSpec { Name = "i_manualMode", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.inManualMode" },
                    new CallPinSpec { Name = "i_reset", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.cmdReset" },
                    new CallPinSpec { Name = "i_eStopOk", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.eStopOk" },
                    new CallPinSpec { Name = "o_stationError", Section = "Output", TypeName = "Bool", ArgExpr = "#tempStErr" }
                };
                AppendCompileUnitNetwork(sb, ref objId, $"03_工位设备: {sub.Name}", $"FB_{prefix}_Devices ({devInstDb})",
                    BuildFbCallFlgNet(profile.FlgNetNs, $"FB_{prefix}_Devices", "FB", false, new[] { devInstDb }, devPins));
            }

            // 4. 通讯模块统一单入口调度
            var commMgrPins = new List<CallPinSpec>
            {
                new CallPinSpec { Name = "i_firstScan", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.firstScan" },
                new CallPinSpec { Name = "i_enable", Section = "Input", TypeName = "Bool", ArgExpr = "TRUE" },
                new CallPinSpec { Name = "o_commError", Section = "Output", TypeName = "Bool", ArgExpr = null }
            };
            AppendCompileUnitNetwork(sb, ref objId, "04_通讯模块统一调度", "FB_Comm_Manager (单背景 DB_Inst_CommMgr)",
                BuildFbCallFlgNet(profile.FlgNetNs, "FB_Comm_Manager", "FB", false, new[] { "DB_Inst_CommMgr" }, commMgrPins));

            // 5. 集中报警与状态汇总 + HMI 中间变量桥接同步
            AppendCompileUnitNetwork(sb, ref objId, "05_集中报警与状态汇总", "汇总全部工位报警与运行状态至 DB_CentralCtrl",
                BuildFcNoArgCallFlgNet(profile.FlgNetNs, "FC_Central_PostSync"));

            AppendCompileUnitNetwork(sb, ref objId, "05_HMI中间变量桥接同步", "隔离汇总 DB_IO_StXX 与 CY/NZ/M 槽位至 DB_HMI_Bridge (零物理IO直连)",
                BuildFcNoArgCallFlgNet(profile.FlgNetNs, "FC_HMI_BridgeSync"));

            // 6. 逐工位调用输出映射 FC_StXX_MapOut
            foreach (var sub in project.SubDevices)
            {
                string mapOut = TiaFolderLayout.MapOutFcName(sub);
                AppendCompileUnitNetwork(sb, ref objId, $"06_输出映射: {sub.Name}", $"用户在此将 {TiaFolderLayout.IoDbName(sub)} 输出写往现场实际输出",
                    BuildFcNoArgCallFlgNet(profile.FlgNetNs, mapOut));
            }

            AppendMultilingualText(sb, ref objId, "Title", $"主程序极简 6 步循环调度 (OB1_Main) | {AppBranding.SupportTag}", "      ");
            sb.AppendLine("    </ObjectList>");
            sb.AppendLine("  </SW.Blocks.OB>");
            sb.AppendLine("</Document>");
            return sb.ToString();
        }

        private class CallPinSpec
        {
            public string Name { get; set; } = string.Empty;
            public string Section { get; set; } = "Input";
            public string TypeName { get; set; } = "Bool";
            public string ArgExpr { get; set; }
        }

        private static List<CallPinSpec> BuildCompletePinListForCall(ActuatorTemplate tpl, List<Scl.ResolvedPinArg> resolved)
        {
            var list = new List<CallPinSpec>();
            foreach (var pm in tpl.PinMappings)
            {
                var found = resolved.FirstOrDefault(r => string.Equals(r.PinName, pm.PinName, StringComparison.OrdinalIgnoreCase));
                string typeAttr = IsStandardElementaryType(pm.DataType) ? pm.DataType : $"\"{pm.DataType.Trim('"')}\"";
                list.Add(new CallPinSpec
                {
                    Name = pm.PinName,
                    Section = pm.Section.ToString(),
                    TypeName = typeAttr,
                    ArgExpr = found?.ArgumentExpr
                });
            }
            return list;
        }

        /// <summary>
        /// 构造无参 FC 调用梯形图程序段
        /// </summary>
        public static string BuildFcNoArgCallFlgNet(string flgNetNs, string fcName)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"            <FlgNet xmlns=\"{flgNetNs}\">");
            sb.AppendLine("              <Parts>");
            sb.AppendLine("                <Call UId=\"21\">");
            sb.AppendLine($"                  <CallInfo Name=\"{Esc(fcName)}\" BlockType=\"FC\" />");
            sb.AppendLine("                </Call>");
            sb.AppendLine("              </Parts>");
            sb.AppendLine("              <Wires>");
            sb.AppendLine("                <Wire UId=\"22\">");
            sb.AppendLine("                  <Powerrail />");
            sb.AppendLine("                  <NameCon UId=\"21\" Name=\"en\" />");
            sb.AppendLine("                </Wire>");
            sb.AppendLine("              </Wires>");
            sb.Append("            </FlgNet>");
            return sb.ToString();
        }

        /// <summary>
        /// 构造符合 SW.PlcBlocks.LADFBD_v4 / v5 XSD 的 FB 调用方框 FlgNet XML
        /// </summary>
        private static string BuildFbCallFlgNet(
            string flgNetNs,
            string blockName,
            string blockType,
            bool isLocalInstance,
            string[] instancePath,
            List<CallPinSpec> pins)
        {
            int nextUid = 21;
            var pinAccessUids = new Dictionary<string, int>();

            var partsSb = new StringBuilder();
            foreach (var pin in pins)
            {
                if (!string.IsNullOrWhiteSpace(pin.ArgExpr))
                {
                    int accessUid = nextUid++;
                    pinAccessUids[pin.Name] = accessUid;
                    AppendArgumentAccessXml(partsSb, accessUid, pin.ArgExpr, pin.TypeName, "                ");
                }
            }

            int callUid = nextUid++;
            int instUid = nextUid++;

            partsSb.AppendLine($"                <Call UId=\"{callUid}\">");
            partsSb.AppendLine($"                  <CallInfo Name=\"{Esc(blockName)}\" BlockType=\"{blockType}\">");
            string instScope = isLocalInstance ? "LocalVariable" : "GlobalVariable";
            partsSb.AppendLine($"                    <Instance Scope=\"{instScope}\" UId=\"{instUid}\">");
            foreach (var comp in instancePath)
            {
                partsSb.AppendLine($"                      <Component Name=\"{Esc(comp.Trim('"'))}\" />");
            }
            partsSb.AppendLine("                    </Instance>");
            foreach (var pin in pins)
            {
                partsSb.AppendLine($"                    <Parameter Name=\"{Esc(pin.Name)}\" Section=\"{pin.Section}\" Type=\"{Esc(pin.TypeName)}\" />");
            }
            partsSb.AppendLine("                  </CallInfo>");
            partsSb.AppendLine("                </Call>");

            var wiresSb = new StringBuilder();
            int enWireUid = nextUid++;
            wiresSb.AppendLine($"                <Wire UId=\"{enWireUid}\">");
            wiresSb.AppendLine("                  <Powerrail />");
            wiresSb.AppendLine($"                  <NameCon UId=\"{callUid}\" Name=\"en\" />");
            wiresSb.AppendLine("                </Wire>");

            foreach (var pin in pins)
            {
                int wireUid = nextUid++;
                if (pinAccessUids.TryGetValue(pin.Name, out int accUid))
                {
                    wiresSb.AppendLine($"                <Wire UId=\"{wireUid}\">");
                    if (pin.Section == "Output")
                    {
                        wiresSb.AppendLine($"                  <NameCon UId=\"{callUid}\" Name=\"{Esc(pin.Name)}\" />");
                        wiresSb.AppendLine($"                  <IdentCon UId=\"{accUid}\" />");
                    }
                    else
                    {
                        wiresSb.AppendLine($"                  <IdentCon UId=\"{accUid}\" />");
                        wiresSb.AppendLine($"                  <NameCon UId=\"{callUid}\" Name=\"{Esc(pin.Name)}\" />");
                    }
                    wiresSb.AppendLine("                </Wire>");
                }
                else
                {
                    int openUid = nextUid++;
                    wiresSb.AppendLine($"                <Wire UId=\"{wireUid}\">");
                    if (pin.Section == "Output")
                    {
                        wiresSb.AppendLine($"                  <NameCon UId=\"{callUid}\" Name=\"{Esc(pin.Name)}\" />");
                        wiresSb.AppendLine($"                  <OpenCon UId=\"{openUid}\" />");
                    }
                    else
                    {
                        wiresSb.AppendLine($"                  <OpenCon UId=\"{openUid}\" />");
                        wiresSb.AppendLine($"                  <NameCon UId=\"{callUid}\" Name=\"{Esc(pin.Name)}\" />");
                    }
                    wiresSb.AppendLine("                </Wire>");
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine($"            <FlgNet xmlns=\"{flgNetNs}\">");
            sb.AppendLine("              <Parts>");
            sb.Append(partsSb.ToString());
            sb.AppendLine("              </Parts>");
            sb.AppendLine("              <Wires>");
            sb.Append(wiresSb.ToString());
            sb.AppendLine("              </Wires>");
            sb.Append("            </FlgNet>");
            return sb.ToString();
        }

        private static void AppendArgumentAccessXml(StringBuilder sb, int uid, string expr, string pinType, string indent)
        {
            string trimmed = expr.Trim();
            if (trimmed.StartsWith("#"))
            {
                var comps = trimmed.Substring(1).Split('.').Select(c => c.Trim('"')).ToArray();
                AppendSymbolAccessXml(sb, uid, "LocalVariable", comps, indent);
            }
            else if (trimmed.StartsWith("\""))
            {
                var comps = SplitDotRespectingQuotes(trimmed);
                AppendSymbolAccessXml(sb, uid, "GlobalVariable", comps, indent);
            }
            else if (trimmed.IndexOf('#') > 0)
            {
                sb.AppendLine($"{indent}<Access Scope=\"TypedConstant\" UId=\"{uid}\">");
                sb.AppendLine($"{indent}  <Constant>");
                sb.AppendLine($"{indent}    <ConstantValue>{Esc(trimmed)}</ConstantValue>");
                sb.AppendLine($"{indent}  </Constant>");
                sb.AppendLine($"{indent}</Access>");
            }
            else
            {
                string cType = IsStandardElementaryType(pinType) ? pinType : "Bool";
                sb.AppendLine($"{indent}<Access Scope=\"LiteralConstant\" UId=\"{uid}\">");
                sb.AppendLine($"{indent}  <Constant>");
                sb.AppendLine($"{indent}    <ConstantType>{Esc(cType)}</ConstantType>");
                sb.AppendLine($"{indent}    <ConstantValue>{Esc(trimmed)}</ConstantValue>");
                sb.AppendLine($"{indent}  </Constant>");
                sb.AppendLine($"{indent}</Access>");
            }
        }

        private static void AppendSymbolAccessXml(StringBuilder sb, int uid, string scope, string[] components, string indent)
        {
            sb.AppendLine($"{indent}<Access Scope=\"{scope}\" UId=\"{uid}\">");
            sb.AppendLine($"{indent}  <Symbol>");
            foreach (var c in components)
            {
                sb.AppendLine($"{indent}    <Component Name=\"{Esc(c.Trim('"'))}\" />");
            }
            sb.AppendLine($"{indent}  </Symbol>");
            sb.AppendLine($"{indent}</Access>");
        }

        private static void AppendCompileUnitNetwork(StringBuilder sb, ref int objId, string title, string comment, string flgNetXml)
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

        private static string[] SplitDotRespectingQuotes(string expr)
        {
            var list = new List<string>();
            var cur = new StringBuilder();
            bool inQuotes = false;
            foreach (char ch in expr)
            {
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (ch == '.' && !inQuotes)
                {
                    if (cur.Length > 0)
                    {
                        list.Add(cur.ToString());
                        cur.Clear();
                    }
                }
                else
                {
                    cur.Append(ch);
                }
            }
            if (cur.Length > 0) list.Add(cur.ToString());
            return list.ToArray();
        }

        private static bool IsStandardElementaryType(string dt)
        {
            if (string.IsNullOrWhiteSpace(dt)) return false;
            switch (dt.Trim('"').ToLowerInvariant())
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
                    return true;
                default:
                    return false;
            }
        }

        private static string Esc(string raw) => SecurityElement.Escape(raw ?? string.Empty) ?? string.Empty;
    }
}
