using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using TiaPlcGen.CommBridge;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;
using TiaPlcGen.Openness;

namespace TiaPlcGen.Desktop
{
    /// <summary>
    /// 自动化端到端自测运行器：
    /// 验证多 PLC 架构、分层文件夹导出清单、模块 IO 隔离（零物理 %I/%Q 绑定）、
    /// 外部模板热加载、独立 DB_HMI_StXX 偏移计算、降版本清洗、西门子官方 V21/V17 XSD Schema 校验及 V21 Openness 分层生成 API。
    /// </summary>
    public static class SelfTestRunner
    {
        public static int RunAllTests(string optionalReportPath)
        {
            var sb = new StringBuilder();
            int failures = 0;

            void Assert(bool cond, string stepName)
            {
                if (cond)
                    sb.AppendLine($"[PASS] {stepName}");
                else
                {
                    sb.AppendLine($"[FAIL] {stepName}");
                    failures++;
                }
            }

            try
            {
                // 1. 验证外置模板库加载
                string tplDir = MainWindow.LocateTemplatesDirectory();
                var repo = new TemplateRepository(tplDir);
                int count = repo.Reload();
                Assert(count >= 11, $"外置标准模板库加载含 8 大专业电机控制方法 (实际加载={count})");

                // 2. 验证外部博途 .scl 文件解析与自定义模板热入库/清理
                string tempScl = Path.Combine(Path.GetTempPath(), "FB_TestServo_External.scl");
                File.WriteAllText(tempScl, @"FUNCTION_BLOCK ""FB_TestServo""
VAR_INPUT
   i_autoMode : Bool; // 自动模式
   i_originSensor : Bool; // 原点光电传感器
   i_targetPos : Real; // 目标位置
END_VAR
VAR_OUTPUT
   o_servoPulseOut : Bool; // 伺服启动输出
END_VAR
BEGIN
END_FUNCTION_BLOCK", Encoding.UTF8);

                var parsed = TemplateRepository.ParseExternalTiaBlockFile(tempScl);
                Assert(parsed.FbName == "FB_TestServo" && parsed.Pins.Count == 4, "外部博途 .scl 功能块自动识别块名与引脚列表");

                var customTpl = new ActuatorTemplate
                {
                    Id = "TempUnitTestServo",
                    Name = "测试外部导入伺服",
                    FbName = parsed.FbName
                };
                repo.SaveCustomTemplate(customTpl, null, parsed.RawContent);
                Assert(repo.GetById("TempUnitTestServo") != null, "外部自定义模板热保存入库");
                repo.DeleteCustomTemplate("TempUnitTestServo");
                Assert(repo.GetById("TempUnitTestServo") == null, "外部自定义模板清理");

                // 3. 验证多 PLC 解决方案示例模型、信号规范化与全线校验
                var sol = PlcSolutionConfig.CreateSampleSolution();
                Assert(sol.Plcs.Count == 2 && sol.Plcs[0].SubDevices.Count == 2 && sol.Plcs[1].SubDevices.Count == 1,
                    $"多 PLC 解决方案建模 (PLC数={sol.Plcs.Count}, 工位总数={sol.Plcs.Sum(p => p.SubDevices.Count)}, 设备总数={sol.Plcs.Sum(p => p.SubDevices.Sum(s => s.Actuators.Count))})");

                foreach (var p in sol.Plcs)
                    QuickIoAllocator.NormalizeModuleSignalNames(p, overwriteAllNames: false);

                var solIssues = QuickIoAllocator.ValidateSolution(sol);
                Assert(solIssues.Count == 0, $"多 PLC 解决方案与模块隔离字段唯一性校验通过 (问题数={solIssues.Count})");

                // 4. 验证每工位独立非优化 DB_HMI_St01 (DB101), DB_HMI_St02 (DB102) 偏移独立归零计算
                var plc1 = sol.Plcs[0];
                var offsets1 = S7DbOffsetCalculator.CalculateHmiDbOffsets(plc1, repo.GetTemplateDictionary());
                bool st1Ok = offsets1.Count == 5 &&
                             offsets1[0].DbNumber == 101 && offsets1[0].StartByteOffset == 0 &&
                             offsets1[3].DbNumber == 102 && offsets1[3].StartByteOffset == 0;
                Assert(st1Ok, $"工位独立隔离非优化 DB_HMI_StXX 偏移计算精确 ({string.Join(", ", offsets1.Select(o => o.TiaStartAddress))})");

                // 5. 验证基于本地 HslCommunication 的 C# 上位机通讯代码生成
                string sdkCode = CSharpSdkCodeGenerator.GenerateS1200HslClientCode(plc1, offsets1);
                Assert(sdkCode.Contains("SiemensS7Net") && sdkCode.Contains("DB101.0.0") && sdkCode.Contains("DB102.0.0"),
                    "基于本地 HslCommunication 的多工位独立 DB_HMI_StXX C# 上位机 SDK 生成");

                // 6. 验证多 PLC 解决方案混合模式（SCL + 原生梯形图 LAD XML）分层导出与 tia_manifest.json
                sol.TargetTiaVersion = TiaVersion.V21;
                sol.GenerationMode = CodeGenMode.HybridSclLad;
                foreach (var p in sol.Plcs)
                {
                    p.TargetTiaVersion = TiaVersion.V21;
                    p.GenerationMode = CodeGenMode.HybridSclLad;
                }

                string outSolDir = Path.Combine(Path.GetTempPath(), "TiaPlcGen_SelfTest_MultiPlc_V21");
                if (Directory.Exists(outSolDir)) Directory.Delete(outSolDir, true);

                var solExport = ExportPackageService.ExportSolutionBundle(sol, repo.GetTemplateDictionary(), outSolDir);
                Assert(solExport.PlcBundles.Count == 2 && solExport.TotalGeneratedFiles >= 20,
                    $"多 PLC 解决方案混合模式分层导出 (PLC包={solExport.PlcBundles.Count}, 总文件={solExport.TotalGeneratedFiles})");

                // 验证每台 PLC 的 tia_manifest.json 分层路径与严格依赖顺序
                var plc1BundleDir = solExport.PlcBundleDirsById[plc1.Id];
                var manifest1 = ExportPackageService.LoadImportManifest(plc1BundleDir);
                var groupSet = new HashSet<string>(manifest1.Items.Select(i => i.TiaGroupPath));
                bool hasAllLayers = groupSet.Contains(TiaFolderLayout.TypesSystem) &&
                                    groupSet.Contains(TiaFolderLayout.TypesDevice) &&
                                    groupSet.Contains(TiaFolderLayout.BlkSystem) &&
                                    groupSet.Contains(TiaFolderLayout.BlkStdLib) &&
                                    groupSet.Contains(TiaFolderLayout.BlkIoMap) &&
                                    groupSet.Contains(TiaFolderLayout.BlkComm) &&
                                    groupSet.Any(g => g.StartsWith(TiaFolderLayout.BlkStations + "/St01_")) &&
                                    groupSet.Any(g => g.StartsWith(TiaFolderLayout.BlkStations + "/St02_"));
                Assert(hasAllLayers, $"博途程序块与数据类型全套分层文件夹清单校验通过 (分组数={groupSet.Count})");

                // 验证顺序：FB_St01_Devices.xml 必须在工位单背景 24_St01_DB_Inst.scl 之前，OB1_Main.xml 必须在单背景之后
                int idxDevXml = manifest1.Items.FindIndex(i => i.FileName == "FB_St01_Devices.xml");
                int idxStInst = manifest1.Items.FindIndex(i => i.FileName == "24_St01_DB_Inst.scl");
                int idxOb1Xml = manifest1.Items.FindIndex(i => i.FileName == "OB1_Main.xml");
                Assert(idxDevXml >= 0 && idxStInst > idxDevXml && idxOb1Xml > idxStInst,
                    $"Openness 跨 SCL/LAD 拓扑依赖导入顺序正确 (FB_Devices@{idxDevXml} < StationInstDB@{idxStInst} < OB1@{idxOb1Xml})");

                // 严格校验绝不生成非法的全局 DB 嵌套 FB 语法（全局 DATA_BLOCK VAR 中严禁以 FB 作为变量类型）
                var illegalGlobalInstRegex = new Regex(@"DATA_BLOCK\s+""[^""]+""[\s\S]*?VAR\b[\s\S]*?:\s*""FB_", RegexOptions.IgnoreCase);
                var illegalGlobalInstFiles = new List<string>();
                foreach (var sclFile in Directory.GetFiles(outSolDir, "*.scl", SearchOption.AllDirectories))
                {
                    string txt = File.ReadAllText(sclFile, Encoding.UTF8);
                    if (txt.Contains("DB_FrameworkInstances") || illegalGlobalInstRegex.IsMatch(txt))
                        illegalGlobalInstFiles.Add(Path.GetFileName(sclFile));
                }
                Assert(illegalGlobalInstFiles.Count == 0,
                    illegalGlobalInstFiles.Count == 0
                        ? "全部单背景 DB 均采用西门子标准 Instance DB 语法并归属对应分层文件夹（零全局 DB 嵌 FB 非法语法）！"
                        : "发现非法全局 DB 嵌套 FB 语法: " + string.Join(", ", illegalGlobalInstFiles));

                // 7. 严格验证零物理 IO 耦合 (%I / %Q) 以及工位模块隔离性
                var physicalIoRegex = new Regex(@"%[IQ][BWDMX]?\d", RegexOptions.IgnoreCase);
                var leakedFiles = new List<string>();
                foreach (var codeFile in Directory.GetFiles(outSolDir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".scl", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                {
                    string txt = File.ReadAllText(codeFile, Encoding.UTF8);
                    if (physicalIoRegex.IsMatch(txt))
                    {
                        leakedFiles.Add(Path.GetFileName(codeFile));
                    }
                }
                Assert(leakedFiles.Count == 0,
                    leakedFiles.Count == 0
                        ? "全部生成 .scl 与 .xml 文件严格做到零物理 %I/%Q 绑定，完全通过隔离 DB_IO_StXX 解耦！"
                        : "发现物理 IO 泄露文件: " + string.Join(", ", leakedFiles));

                // 验证 St01 设备驱动块不跨模块访问 St02 隔离块
                string st01XmlPath = Directory.GetFiles(plc1BundleDir, "FB_St01_Devices.xml", SearchOption.AllDirectories).First();
                string st01Xml = File.ReadAllText(st01XmlPath, Encoding.UTF8);
                Assert(st01Xml.Contains("DB_IO_St01") && st01Xml.Contains("DB_HMI_St01") && !st01Xml.Contains("DB_IO_St02") && !st01Xml.Contains("DB_HMI_St02"),
                    "工位 St01 设备驱动块严格仅访问自身隔离块 DB_IO_St01 / DB_HMI_St01，与 St02 完全隔离");

                // 验证通信块含 RS485 半双工 MODE := 4
                string commSclPath = Directory.GetFiles(plc1BundleDir, "40_Communication.scl", SearchOption.AllDirectories).First();
                Assert(File.ReadAllText(commSclPath, Encoding.UTF8).Contains("#instCommLoad.MODE := 4;"),
                    "S7-1200 专属 RS485 两线制半双工 MODE:=4 自动注入验证");

                // 8. 验证博途降版本转换器 (V21 -> V17)
                string xmlV21Dir = Path.Combine(plc1BundleDir, TiaFolderLayout.XmlRoot);
                string xmlV17Dir = Path.Combine(Path.GetTempPath(), "TiaPlcGen_SelfTest_Downgraded_V17");
                if (Directory.Exists(xmlV17Dir)) Directory.Delete(xmlV17Dir, true);

                var dgReport = SimaticMlDowngrader.DowngradeDirectory(xmlV21Dir, xmlV17Dir, TiaVersion.V17);
                Assert(dgReport.ProcessedFiles >= 3 && dgReport.ModifiedNodesCount > 0,
                    $"博途分层 LAD 块跨版本降级清洗 V21 -> V17 (处理文件={dgReport.ProcessedFiles}, 替换节点={dgReport.ModifiedNodesCount})");

                // 9. 使用本机真实的西门子博途 V21 与 V17 官方 XSD Schema 严格校验生成的全部 LAD 梯形图 XML
                string v21SchemaDir = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\Schemas";
                string v17SchemaDir = @"C:\Program Files\Siemens\Automation\Portal V17\PublicAPI\V17\Schemas";

                if (Directory.Exists(v21SchemaDir))
                {
                    var v21LadErrors = ValidateLadXmlFilesAgainstOfficialXsd(
                        xmlV21Dir,
                        Path.Combine(v21SchemaDir, "SW.PlcBlocks.LADFBD_v5.xsd"),
                        Path.Combine(v21SchemaDir, "SW.InterfaceSections_v5.xsd"));
                    Assert(v21LadErrors.Count == 0,
                        v21LadErrors.Count == 0
                            ? "西门子 Portal V21 官方 XSD Schema 严格校验全部隔离 LAD 梯形图 XML 零误差通过！"
                            : "V21 官方 XSD 校验失败: " + string.Join("; ", v21LadErrors));
                }

                if (Directory.Exists(v17SchemaDir))
                {
                    var v17LadErrors = ValidateLadXmlFilesAgainstOfficialXsd(
                        xmlV17Dir,
                        Path.Combine(v17SchemaDir, "SW.PlcBlocks.LADFBD_v4.xsd"),
                        Path.Combine(v17SchemaDir, "SW.InterfaceSections_v4.xsd"));
                    Assert(v17LadErrors.Count == 0,
                        v17LadErrors.Count == 0
                            ? "西门子 Portal V17 官方 XSD Schema 严格校验降版本后的全部 LAD 梯形图 XML 零误差通过！"
                            : "V17 官方 XSD 校验失败: " + string.Join("; ", v17LadErrors));
                }

                // 10. 验证本机多版本博途环境探测及 V21 Openness 分层生成块重载 API
                var portals = TiaEnvironmentDetector.DetectInstalledPortals();
                var v21Portal = portals.FirstOrDefault(p => p.Version == TiaVersion.V21 && p.IsModularV21Architecture);
                Assert(v21Portal != null,
                    $"本机博途 Openness 环境自动探测 (识别到: {string.Join(", ", portals.Select(p => p.DisplayText))})");

                if (v21Portal != null)
                {
                    var dynSvc = new TiaOpennessDynamicService();
                    dynSvc.BindPortalVersion(v21Portal);
                    bool layeredOk = dynSvc.VerifyLayeredGenerateApiAvailable(out string apiDetail);
                    Assert(layeredOk, $"Portal V21 模块化 Openness 分层文件夹生成 API 反射验证: {apiDetail}");
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine($"[EXCEPTION] {ex}");
                failures++;
            }

            sb.AppendLine($"=== 自测汇总: 失败数 = {failures} ===");
            string report = sb.ToString();
            if (!string.IsNullOrWhiteSpace(optionalReportPath))
            {
                File.WriteAllText(optionalReportPath, report, Encoding.UTF8);
            }
            Console.WriteLine(report);
            return failures == 0 ? 0 : 1;
        }

        /// <summary>
        /// 调用本机真实 TIA Portal V21 Openness（无界面模式）实测 AllScl 与 HybridSclLad 两种模式多 PLC 编译零报错！
        /// </summary>
        public static int RunHeadlessTiaCompileVerification(string optionalReportPath = null)
        {
            var sb = new StringBuilder();
            int totalErrors = 0;

            try
            {
                string templatesDir = MainWindow.LocateTemplatesDirectory();
                var repo = new TemplateRepository(templatesDir);
                repo.Reload();

                var portals = TiaEnvironmentDetector.DetectInstalledPortals();
                var v21Portal = portals.FirstOrDefault(p => p.Version == TiaVersion.V21);
                if (v21Portal == null)
                {
                    sb.AppendLine("[FAIL] 未检测到本机 TIA Portal V21");
                    totalErrors = 1;
                }
                else
                {
                    var dynSvc = new TiaOpennessDynamicService();
                    dynSvc.BindPortalVersion(v21Portal);

                    foreach (var mode in new[] { CodeGenMode.AllScl, CodeGenMode.HybridSclLad })
                    {
                        var sol = PlcSolutionConfig.CreateSampleSolution();
                        sol.TargetTiaVersion = TiaVersion.V21;
                        sol.GenerationMode = mode;
                        foreach (var p in sol.Plcs)
                        {
                            p.TargetTiaVersion = TiaVersion.V21;
                            p.GenerationMode = mode;
                        }

                        string bundleDir = Path.Combine(Path.GetTempPath(), $"TiaPlcGen_V21Verify_{mode}");
                        if (Directory.Exists(bundleDir)) Directory.Delete(bundleDir, true);
                        var exported = ExportPackageService.ExportSolutionBundle(sol, repo.GetTemplateDictionary(), bundleDir);

                        string tempTiaDir = Path.Combine(Path.GetTempPath(), "TiaPlcGen_V21VerifyProjects");
                        var logs = dynSvc.VerifySolutionCompileHeadless(sol, exported.PlcBundleDirsById, tempTiaDir, out int errs, out int warns);
                        totalErrors += errs;
                        sb.AppendLine($"================ 模式: {mode} | 编译错误={errs} | 编译警告={warns} ================");
                        foreach (var line in logs) sb.AppendLine(line);
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("[EXCEPTION] " + ex);
                totalErrors++;
            }

            sb.AppendLine($"=== 真实 TIA Portal V21 编译器汇总: 总错误数 = {totalErrors} ===");
            string report = sb.ToString();
            if (!string.IsNullOrWhiteSpace(optionalReportPath))
            {
                File.WriteAllText(optionalReportPath, report, Encoding.UTF8);
            }
            Console.WriteLine(report);
            return totalErrors == 0 ? 0 : 1;
        }

        private static List<string> ValidateLadXmlFilesAgainstOfficialXsd(string blocksDir, string ladXsdPath, string interfaceXsdPath)
        {
            var errors = new List<string>();
            if (!File.Exists(ladXsdPath) || !File.Exists(interfaceXsdPath)) return errors;

            var ladSchemaSet = LoadNoNamespaceSchemaSet(ladXsdPath);
            var ifaceSchemaSet = LoadNoNamespaceSchemaSet(interfaceXsdPath);

            foreach (var xmlPath in Directory.GetFiles(blocksDir, "*.xml", SearchOption.AllDirectories))
            {
                var doc = XDocument.Load(xmlPath);
                string fileName = Path.GetFileName(xmlPath);

                foreach (var sec in doc.Descendants().Where(e => e.Name.LocalName == "Sections"))
                {
                    var stripped = StripNamespaces(sec);
                    ValidateElement(stripped, ifaceSchemaSet, $"{fileName}:Sections", errors);
                }

                int netIdx = 1;
                foreach (var flg in doc.Descendants().Where(e => e.Name.LocalName == "FlgNet"))
                {
                    var stripped = StripNamespaces(flg);
                    ValidateElement(stripped, ladSchemaSet, $"{fileName}:FlgNet#{netIdx}", errors);
                    netIdx++;
                }
            }

            return errors;
        }

        private static XmlSchemaSet LoadNoNamespaceSchemaSet(string xsdPath)
        {
            var set = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
            set.Add(null, xsdPath);
            set.Compile();
            return set;
        }

        private static XElement StripNamespaces(XElement el)
        {
            return new XElement(
                el.Name.LocalName,
                el.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => new XAttribute(a.Name.LocalName, a.Value)),
                el.Nodes().Select(n => n is XElement child ? StripNamespaces(child) : n));
        }

        private static void ValidateElement(XElement element, XmlSchemaSet schemas, string context, List<string> errors)
        {
            var xdoc = new XDocument(element);
            xdoc.Validate(schemas, (o, e) =>
            {
                if (e.Severity == XmlSeverityType.Error)
                {
                    errors.Add($"[{context}] {e.Message}");
                }
            });
        }
    }
}
