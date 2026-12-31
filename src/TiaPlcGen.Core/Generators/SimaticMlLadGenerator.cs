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

            // 1. 生成各工位模块的原生 LAD 梯形图版设备驱动块 FB_StXX_Devices.xml（落入 03_工位模块/{Prefix}_{Name}）
            foreach (var sub in project.SubDevices)
            {
                string prefix = TiaFolderLayout.Prefix(sub);
                files.Add(TiaFolderLayout.Make(
                    category: "工位模块·设备驱动(LAD)",
                    fileName: $"FB_{prefix}_Devices.xml",
                    group: TiaFolderLayout.StationGroup(sub),
                    isType: false,
                    isXml: true,
                    content: BuildSubDeviceLadFbXml(sub, templates, profile)));
            }

            // 2. 生成原生 LAD 梯形图版主组织块 OB1_Main.xml（落入 00_系统组织与模式）
            files.Add(TiaFolderLayout.Make(
                category: "系统·主循环 OB1(LAD)",
                fileName: "OB1_Main.xml",
                group: TiaFolderLayout.BlkSystem,
                isType: false,
                isXml: true,
                content: BuildOb1MainLadXml(project, profile)));

            // 3. 在 AllLad 全梯形图模式下，仅按需输出本 PLC 实际用到的、带 fb_lad.xml 的标准库块（落入 01_标准功能块库）
            if (project.GenerationMode == CodeGenMode.AllLad)
            {
                var used = TiaFolderLayout.GetUsedTemplates(project, templates);
                var emittedLadFbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var tpl in used)
                {
                    if (!string.IsNullOrWhiteSpace(tpl.FbLadXmlContent) && emittedLadFbs.Add(tpl.FbName))
                    {
                        string adapted = SimaticMlDowngrader.ConvertXmlContentToVersion(tpl.FbLadXmlContent, project.TargetTiaVersion, out _);
                        files.Add(TiaFolderLayout.Make(
                            category: "标准功能块库(LAD)",
                            fileName: $"{tpl.FbName}.xml",
                            group: TiaFolderLayout.BlkStdLib,
                            isType: false,
                            isXml: true,
                            content: adapted));
                    }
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
            string blockTitle = $"{sub.Name} ({sub.Description}) 设备驱动块 (LAD · 隔离块 {TiaFolderLayout.IoDbName(sub)})";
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
            AppendMultilingualText(sb, ref objId, "Comment", "主循环组织块 (LAD): 输入映射 → 系统模式 → 工位模块 → 通信 → 输出映射", "      ");

            // 1. 逐工位调用用户填写的输入映射块 FC_StXX_MapIn（不直接引用物理 IO）
            foreach (var sub in project.SubDevices)
            {
                string mapIn = TiaFolderLayout.MapInFcName(sub);
                AppendCompileUnitNetwork(sb, ref objId, $"输入映射: {sub.Name}", $"调用 {mapIn} (用户在此将实际输入映射到 {TiaFolderLayout.IoDbName(sub)})",
                    BuildFcNoArgCallFlgNet(profile.FlgNetNs, mapIn));
            }

            // 2. 调用全局系统手自动模式管理 FB_SysModeManager（标准单背景 DB_Inst_SysMode）
            var sysPins = new List<CallPinSpec>
            {
                new CallPinSpec { Name = "iq_sys", Section = "InOut", TypeName = "\"typeSysCtrl\"", ArgExpr = "\"DB_Sys\".sys" }
            };
            AppendCompileUnitNetwork(sb, ref objId, "系统模式与首次扫描管理", "调用 FB_SysModeManager (单背景 DB_Inst_SysMode)",
                BuildFbCallFlgNet(profile.FlgNetNs, "FB_SysModeManager", "FB", false, new[] { "DB_Inst_SysMode" }, sysPins));

            // 3. 逐工位调用工艺步序块 FB_StXX_Sequence 与设备驱动块 FB_StXX_Devices（各自独立单背景 DB）
            foreach (var sub in project.SubDevices)
            {
                string prefix = TiaFolderLayout.Prefix(sub);
                string devInstDb = TiaFolderLayout.DevicesInstDbName(sub);
                string seqInstDb = TiaFolderLayout.SequenceInstDbName(sub);
                if (sub.GenerateSequenceBlock)
                {
                    var seqPins = new List<CallPinSpec>
                    {
                        new CallPinSpec { Name = "i_autoMode", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.inAutoMode" },
                        new CallPinSpec { Name = "i_start", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.cmdStart" },
                        new CallPinSpec { Name = "i_stop", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.cmdStop" },
                        new CallPinSpec { Name = "i_reset", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.cmdReset" },
                        new CallPinSpec { Name = "i_stationError", Section = "Input", TypeName = "Bool", ArgExpr = $"\"{devInstDb}\".o_stationError" },
                        new CallPinSpec { Name = "o_stepNumber", Section = "Output", TypeName = "Int", ArgExpr = null },
                        new CallPinSpec { Name = "o_running", Section = "Output", TypeName = "Bool", ArgExpr = null }
                    };
                    AppendCompileUnitNetwork(sb, ref objId, $"工位工艺步序: {sub.Name}", $"调用 FB_{prefix}_Sequence (单背景 {seqInstDb})",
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
                AppendCompileUnitNetwork(sb, ref objId, $"工位设备驱动: {sub.Name}", $"调用 FB_{prefix}_Devices (单背景 {devInstDb})",
                    BuildFbCallFlgNet(profile.FlgNetNs, $"FB_{prefix}_Devices", "FB", false, new[] { devInstDb }, devPins));
            }

            // 4. 通信驱动调用（RS485 Modbus RTU + 网口 Modbus TCP，各自独立单背景 DB）
            var rs485Pins = new List<CallPinSpec>
            {
                new CallPinSpec { Name = "i_firstScan", Section = "Input", TypeName = "Bool", ArgExpr = "\"DB_Sys\".sys.firstScan" },
                new CallPinSpec { Name = "o_portReady", Section = "Output", TypeName = "Bool", ArgExpr = null },
                new CallPinSpec { Name = "o_activeIdx", Section = "Output", TypeName = "Int", ArgExpr = null }
            };
            AppendCompileUnitNetwork(sb, ref objId, "RS485 Modbus RTU 多从站轮询", "调用 FB_Comm_RS485 (单背景 DB_Inst_CommRs485)",
                BuildFbCallFlgNet(profile.FlgNetNs, "FB_Comm_RS485", "FB", false, new[] { "DB_Inst_CommRs485" }, rs485Pins));

            var ethPins = new List<CallPinSpec>
            {
                new CallPinSpec { Name = "i_enable", Section = "Input", TypeName = "Bool", ArgExpr = "TRUE" }
            };
            AppendCompileUnitNetwork(sb, ref objId, "网口 Modbus TCP 通信管理", "调用 FB_Comm_Ethernet (单背景 DB_Inst_CommEthernet)",
                BuildFbCallFlgNet(profile.FlgNetNs, "FB_Comm_Ethernet", "FB", false, new[] { "DB_Inst_CommEthernet" }, ethPins));

            // 5. 逐工位调用用户填写的输出映射块 FC_StXX_MapOut
            foreach (var sub in project.SubDevices)
            {
                string mapOut = TiaFolderLayout.MapOutFcName(sub);
                AppendCompileUnitNetwork(sb, ref objId, $"输出映射: {sub.Name}", $"调用 {mapOut} (用户在此将 {TiaFolderLayout.IoDbName(sub)} 输出写往现场实际输出)",
                    BuildFcNoArgCallFlgNet(profile.FlgNetNs, mapOut));
            }

            AppendMultilingualText(sb, ref objId, "Title", "主程序循环调度 (OB1_Main)", "      ");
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

        private static List<CallPinSpec> BuildCompletePinListForCall(ActuatorTemplate tpl, List<SclFrameworkGenerator.ResolvedPinArg> resolved)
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
