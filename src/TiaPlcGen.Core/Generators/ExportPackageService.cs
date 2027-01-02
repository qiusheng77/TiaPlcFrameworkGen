using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using TiaPlcGen.Core.Generators.Hmi;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators
{
    /// <summary>
    /// 博途 Openness 分层导入清单中的单个文件条目（包含文件夹路径、是否数据类型以及严格拓扑依赖顺序）
    /// </summary>
    public class TiaImportManifestEntry
    {
        public string RelativePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string TiaGroupPath { get; set; } = string.Empty;
        public bool IsTypeSource { get; set; }
        public bool IsXml { get; set; }
        public int Order { get; set; }
    }

    /// <summary>
    /// 单台 PLC 导出包的 Openness 自动分层导入清单（保存为 tia_manifest.json）
    /// </summary>
    public class TiaImportManifest
    {
        public string PlcId { get; set; } = string.Empty;
        public string PlcName { get; set; } = string.Empty;
        public string CpuModel { get; set; } = string.Empty;
        public string CpuOrderNumber { get; set; } = string.Empty;
        public TiaVersion TargetTiaVersion { get; set; } = TiaVersion.V21;
        public CodeGenMode GenerationMode { get; set; } = CodeGenMode.AllScl;
        public List<TiaImportManifestEntry> Items { get; set; } = new List<TiaImportManifestEntry>();
        public Dictionary<string, int> BlockNumbers { get; set; } = new Dictionary<string, int>();
        /// <summary>当用户选填了现场物理地址时，指向自动生成的 PLC_Tags_Physical.xml，供 Openness 在导入代码前先导入变量表</summary>
        public string PhysicalTagTableRelativePath { get; set; } = string.Empty;
    }

    public class ExportBundleResult
    {
        public string PlcId { get; set; } = string.Empty;
        public string PlcName { get; set; } = string.Empty;
        public string OutputDirectory { get; set; } = string.Empty;
        public TiaImportManifest Manifest { get; set; } = new TiaImportManifest();
        public List<GeneratedCodeFile> GeneratedFiles { get; set; } = new List<GeneratedCodeFile>();
        public List<ActuatorS7AddressEntry> HmiS7Addresses { get; set; } = new List<ActuatorS7AddressEntry>();
        public ExportDiffSummary DiffSummary { get; set; } = new ExportDiffSummary();
        public WeintekExportResult WeintekPackage { get; set; }
        public HmiFrameworkBundleResult HmiFrameworkBundle { get; set; }
    }

    public class SolutionExportResult
    {
        public string OutputRootDirectory { get; set; } = string.Empty;
        public List<ExportBundleResult> PlcBundles { get; set; } = new List<ExportBundleResult>();
        public Dictionary<string, string> PlcBundleDirsById { get; set; } = new Dictionary<string, string>();
        public int TotalGeneratedFiles => PlcBundles.Sum(b => b.GeneratedFiles.Count);
    }

    /// <summary>
    /// 统一编排导出服务：支持单台 PLC 导出及多 PLC 产线解决方案打包导出，生成分层文件夹与 tia_manifest.json 导入清单
    /// </summary>
    public static class ExportPackageService
    {
        public const string ManifestFileName = "tia_manifest.json";

        /// <summary>
        /// 导出多 PLC 解决方案包（每台 PLC 独立子文件夹，互不干扰，含根级 solution.tiaframework.json）
        /// </summary>
        public static SolutionExportResult ExportSolutionBundle(
            PlcSolutionConfig solution,
            IDictionary<string, ActuatorTemplate> templates,
            string outputRootDirectory)
        {
            if (solution == null) throw new ArgumentNullException(nameof(solution));
            Directory.CreateDirectory(outputRootDirectory);

            var solResult = new SolutionExportResult
            {
                OutputRootDirectory = outputRootDirectory
            };

            int idx = 1;
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var plc in solution.Plcs)
            {
                if (string.IsNullOrWhiteSpace(plc.Id) || !usedIds.Add(plc.Id))
                {
                    plc.Id = $"plc_{idx:D2}_{Guid.NewGuid().ToString("N").Substring(0, 4)}";
                    usedIds.Add(plc.Id);
                }
                string folderName = $"{idx:D2}_{TiaFolderLayout.SafeFolder(plc.ProjectName)}";
                string plcOutDir = Path.Combine(outputRootDirectory, folderName);
                var bundle = ExportProjectBundle(plc, templates, plcOutDir);
                solResult.PlcBundles.Add(bundle);
                solResult.PlcBundleDirsById[plc.Id] = plcOutDir;
                idx++;
            }

            // 导出整机多 PLC 架构 Excel 点表（支持后续 Excel 修改后一键导回）
            string xlsxPath = Path.Combine(outputRootDirectory, "整机架构与IO点表.xlsx");
            ExcelProjectIoService.ExportSolutionToExcel(solution, templates, xlsxPath);

            // 保存多 PLC 解决方案配置快照
            string solJsonPath = Path.Combine(outputRootDirectory, "solution.tiaframework.json");
            File.WriteAllText(solJsonPath, JsonConvert.SerializeObject(solution, Formatting.Indented), new UTF8Encoding(false));

            // 写出多 PLC 架构总览说明
            string overviewPath = Path.Combine(outputRootDirectory, "README_多PLC产线架构总览.md");
            File.WriteAllText(overviewPath, BuildSolutionOverviewMarkdown(solution, solResult, templates), new UTF8Encoding(false));

            return solResult;
        }

        /// <summary>
        /// 导出单台 PLC 的分层框架代码包与 tia_manifest.json
        /// </summary>
        public static ExportBundleResult ExportProjectBundle(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates,
            string outputRootDirectory)
        {
            Directory.CreateDirectory(outputRootDirectory);

            var manifest = new TiaImportManifest
            {
                PlcId = project.Id,
                PlcName = project.ProjectName,
                CpuModel = project.CpuModel,
                CpuOrderNumber = project.CpuOrderNumber,
                TargetTiaVersion = project.TargetTiaVersion,
                GenerationMode = project.GenerationMode,
                BlockNumbers = TiaFolderLayout.BuildBlockNumberMap(project)
            };

            var result = new ExportBundleResult
            {
                PlcId = project.Id,
                PlcName = project.ProjectName,
                OutputDirectory = outputRootDirectory,
                Manifest = manifest,
                HmiS7Addresses = S7DbOffsetCalculator.CalculateHmiDbOffsets(project, templates)
            };

            var sclFiles = SclFrameworkGenerator.GenerateAllSclFiles(project, templates);
            var xmlFiles = SimaticMlLadGenerator.GenerateSimaticMlFiles(project, templates);
            var ladStationFiles = new HashSet<string>(
                project.SubDevices
                    .Where(s => TiaFolderLayout.ResolveStationDevicesUseLad(project, s))
                    .Select(s => $"22_{TiaFolderLayout.Prefix(s)}_FB_Devices.scl"),
                StringComparer.OrdinalIgnoreCase);
            bool ob1UseLad = TiaFolderLayout.ResolveOb1UseLad(project);

            // 1. 筛选并写入 SCL 文件（已被单块/工位级 LAD XML 替代的文件自动跳过，零冲突；含受保护区智能无损合并！）
            foreach (var f in sclFiles)
            {
                bool replacedByLad = ladStationFiles.Contains(f.FileName) ||
                                     (ob1UseLad && f.FileName.Equals("95_OB1_Main.scl", StringComparison.OrdinalIgnoreCase));
                if (replacedByLad) continue;

                WriteGeneratedFile(outputRootDirectory, f, result.DiffSummary);
                result.GeneratedFiles.Add(f);
                manifest.Items.Add(CreateManifestEntry(f));
            }

            // 2. 写入全部激活的原生梯形图 LAD XML 文件（支持全局或任意单个设备/工位独立切为 LAD！）
            foreach (var xf in xmlFiles)
            {
                WriteGeneratedFile(outputRootDirectory, xf, result.DiffSummary);
                result.GeneratedFiles.Add(xf);
                manifest.Items.Add(CreateManifestEntry(xf));
            }

            // 2b. 若用户在点表中选填了现场物理地址（如 %I0.0），自动生成博途标准 PLC 物理变量表 XML
            if (TiaTagTableXmlGenerator.HasAnyPhysicalMapping(project))
            {
                var tagTableFile = new GeneratedCodeFile
                {
                    Category = "博途物理变量表(可选地址映射)",
                    FileName = "PLC_Tags_Physical.xml",
                    RelativePath = "02_XML/PlcTags/PLC_Tags_Physical.xml",
                    IsXml = true,
                    Content = TiaTagTableXmlGenerator.BuildPhysicalTagTableXml(project)
                };
                WriteGeneratedFile(outputRootDirectory, tagTableFile, result.DiffSummary);
                result.GeneratedFiles.Add(tagTableFile);
                manifest.PhysicalTagTableRelativePath = tagTableFile.RelativePath;
            }

            // 按严格拓扑依赖顺序排序（确保 UDT -> 标准库 -> 隔离DB -> 设备驱动FB(SCL或LAD) -> 步序/回原 -> 映射 -> 通信/模式 -> 实例DB -> OB1）
            manifest.Items = manifest.Items
                .OrderBy(i => i.Order)
                .ThenBy(i => i.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 3. 写入 Openness 分层导入清单 tia_manifest.json
            var manifestFile = new GeneratedCodeFile
            {
                Category = "Openness分层导入清单",
                FileName = ManifestFileName,
                RelativePath = ManifestFileName,
                Content = JsonConvert.SerializeObject(manifest, Formatting.Indented)
            };
            WriteGeneratedFile(outputRootDirectory, manifestFile, result.DiffSummary);
            result.GeneratedFiles.Add(manifestFile);

            // 4. 保存本台 PLC 配置快照
            var jsonFile = new GeneratedCodeFile
            {
                Category = "PLC配置快照",
                FileName = "plc.tiaframework.json",
                RelativePath = "plc.tiaframework.json",
                Content = JsonConvert.SerializeObject(project, Formatting.Indented)
            };
            WriteGeneratedFile(outputRootDirectory, jsonFile, result.DiffSummary);
            result.GeneratedFiles.Add(jsonFile);

            // 5. 生成模块隔离映射信号清单 CSV（UTF-8 with BOM，Excel 打开无乱码）
            string csvPath = Path.Combine(outputRootDirectory, "03_Docs", "模块隔离映射信号清单.csv");
            Directory.CreateDirectory(Path.GetDirectoryName(csvPath));
            File.WriteAllText(csvPath, BuildIsolatedMappingCsv(project), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            // 6. 生成分层架构与上位机联调说明 Markdown
            var docFile = new GeneratedCodeFile
            {
                Category = "工程说明与联调地址表",
                FileName = "README_博途分层架构与联调说明.md",
                RelativePath = "03_Docs/README_博途分层架构与联调说明.md",
                Content = BuildEngineeringGuideMarkdown(project, templates, result.HmiS7Addresses)
            };
            WriteGeneratedFile(outputRootDirectory, docFile, result.DiffSummary);
            result.GeneratedFiles.Add(docFile);

            // 7. 一键联产威纶通 EasyBuilder Pro + FUXA Web HMI + HTML5 交互面板 + C# WPF 触屏 + 中间变量核对表
            result.WeintekPackage = WeintekHmiExporter.ExportWeintekPackage(
                project, templates, Path.Combine(outputRootDirectory, "04_HMI_Weintek"));
            result.HmiFrameworkBundle = HmiFrameworkBundleService.ExportHmiFrameworkBundle(
                project, templates, Path.Combine(outputRootDirectory, "05_HMI_FullFramework"));

            return result;
        }

        /// <summary>
        /// 从单台 PLC 导出目录读取 tia_manifest.json（供 Openness 分层导入服务使用）
        /// </summary>
        public static TiaImportManifest LoadImportManifest(string exportedBundleDir)
        {
            if (string.IsNullOrWhiteSpace(exportedBundleDir)) return null;
            string path = Path.Combine(exportedBundleDir, ManifestFileName);
            if (!File.Exists(path)) return null;
            string json = File.ReadAllText(path, Encoding.UTF8);
            return JsonConvert.DeserializeObject<TiaImportManifest>(json);
        }

        /// <summary>
        /// 返回某台 PLC 在预览界面应展示的代码文件列表（与导出过滤及顺序保持一致）
        /// </summary>
        public static List<GeneratedCodeFile> BuildPreviewFilesForPlc(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates)
        {
            var list = new List<GeneratedCodeFile>();
            var sclFiles = SclFrameworkGenerator.GenerateAllSclFiles(project, templates);
            var xmlFiles = SimaticMlLadGenerator.GenerateSimaticMlFiles(project, templates);
            var ladStationFiles = new HashSet<string>(
                project.SubDevices
                    .Where(s => TiaFolderLayout.ResolveStationDevicesUseLad(project, s))
                    .Select(s => $"22_{TiaFolderLayout.Prefix(s)}_FB_Devices.scl"),
                StringComparer.OrdinalIgnoreCase);
            bool ob1UseLad = TiaFolderLayout.ResolveOb1UseLad(project);

            foreach (var f in sclFiles)
            {
                bool replacedByLad = ladStationFiles.Contains(f.FileName) ||
                                     (ob1UseLad && f.FileName.Equals("95_OB1_Main.scl", StringComparison.OrdinalIgnoreCase));
                if (!replacedByLad) list.Add(f);
            }

            list.AddRange(xmlFiles);

            if (TiaTagTableXmlGenerator.HasAnyPhysicalMapping(project))
            {
                list.Add(new GeneratedCodeFile
                {
                    Category = "博途物理变量表(可选地址映射)",
                    FileName = "PLC_Tags_Physical.xml",
                    TiaGroupPath = "PLC变量表",
                    RelativePath = "02_XML/PlcTags/PLC_Tags_Physical.xml",
                    IsXml = true,
                    Content = TiaTagTableXmlGenerator.BuildPhysicalTagTableXml(project)
                });
            }

            return list.OrderBy(ComputeImportOrder).ThenBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static TiaImportManifestEntry CreateManifestEntry(GeneratedCodeFile f)
        {
            return new TiaImportManifestEntry
            {
                RelativePath = f.RelativePath,
                FileName = f.FileName,
                TiaGroupPath = f.TiaGroupPath,
                IsTypeSource = f.IsTypeSource,
                IsXml = f.IsXml,
                Order = ComputeImportOrder(f)
            };
        }

        private static int ComputeImportOrder(GeneratedCodeFile f)
        {
            string fn = f.FileName ?? string.Empty;
            if (f.IsTypeSource)
            {
                if (fn.StartsWith("00_", StringComparison.OrdinalIgnoreCase)) return 10;
                return 20;
            }
            if (string.Equals(f.TiaGroupPath, TiaFolderLayout.BlkStdLib, StringComparison.OrdinalIgnoreCase))
                return f.IsXml ? 31 : 30;
            if (fn.Contains("_DB_IO")) return 40;
            if (fn.Contains("_DB_HMI")) return 45;
            if (fn.Contains("_FB_Devices") || fn.EndsWith("_Devices.xml", StringComparison.OrdinalIgnoreCase)) return 50;
            if (fn.Contains("_FB_Sequence")) return 55;
            if (fn.Contains("_HomingAndInterlock")) return 56;
            if (fn.Contains("_DB_Inst")) return 58;
            if (string.Equals(f.TiaGroupPath, TiaFolderLayout.BlkIoMap, StringComparison.OrdinalIgnoreCase)) return 60;
            if (string.Equals(f.TiaGroupPath, TiaFolderLayout.BlkComm, StringComparison.OrdinalIgnoreCase)) return 70;
            if (fn.StartsWith("50_", StringComparison.OrdinalIgnoreCase)) return 80;
            if (fn.StartsWith("55_", StringComparison.OrdinalIgnoreCase)) return 85;
            if (fn.StartsWith("56_", StringComparison.OrdinalIgnoreCase)) return 86;
            if (fn.StartsWith("57_", StringComparison.OrdinalIgnoreCase)) return 87;
            if (fn.Contains("OB1_Main")) return 100;
            return 88;
        }

        private static void WriteGeneratedFile(string rootDir, GeneratedCodeFile file, ExportDiffSummary diffSummary = null)
        {
            string fullPath = Path.Combine(rootDir, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));

            string finalContent = file.Content ?? string.Empty;
            FileWriteOutcome outcome = FileWriteOutcome.Created;
            int preservedRegions = 0;

            if (File.Exists(fullPath))
            {
                string existing = File.ReadAllText(fullPath, Encoding.UTF8);
                if (RoundTripCodeMerger.HasProtectedRegions(finalContent))
                {
                    finalContent = RoundTripCodeMerger.MergeWithExisting(existing, finalContent, out preservedRegions);
                    if (string.Equals(existing, finalContent, StringComparison.Ordinal))
                        outcome = FileWriteOutcome.Unchanged;
                    else
                        outcome = preservedRegions > 0 ? FileWriteOutcome.SmartMerged : FileWriteOutcome.Updated;
                }
                else if (file.PreserveIfExists)
                {
                    outcome = FileWriteOutcome.PreservedSkipped;
                    RecordDiff(diffSummary, file.RelativePath, outcome, 0);
                    return;
                }
                else
                {
                    outcome = string.Equals(existing, finalContent, StringComparison.Ordinal)
                        ? FileWriteOutcome.Unchanged
                        : FileWriteOutcome.Updated;
                }
            }

            if (outcome != FileWriteOutcome.Unchanged)
            {
                // 博途导入含中文注释的 .scl 外部源文件强制要求 UTF-8 with BOM，而 .xml/.json/.md 使用标准 UTF-8
                bool emitBom = fullPath.EndsWith(".scl", StringComparison.OrdinalIgnoreCase);
                File.WriteAllText(fullPath, finalContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: emitBom));
            }
            RecordDiff(diffSummary, file.RelativePath, outcome, preservedRegions);
        }

        private static void RecordDiff(ExportDiffSummary summary, string relPath, FileWriteOutcome outcome, int preserved)
        {
            if (summary == null) return;
            summary.Entries.Add(new ExportDiffEntry { RelativePath = relPath, Outcome = outcome, PreservedRegionCount = preserved });
            summary.TotalPreservedRegions += preserved;
            switch (outcome)
            {
                case FileWriteOutcome.Created: summary.CreatedCount++; break;
                case FileWriteOutcome.Updated: summary.UpdatedCount++; break;
                case FileWriteOutcome.SmartMerged: summary.SmartMergedCount++; break;
                case FileWriteOutcome.PreservedSkipped: summary.PreservedSkippedCount++; break;
                case FileWriteOutcome.Unchanged: summary.UnchangedCount++; break;
            }
        }

        private static string BuildIsolatedMappingCsv(PlcProjectConfig project)
        {
            var sb = new StringBuilder();
            sb.AppendLine("PLC站点,工位模块,隔离映射块,块内分区,信号字段名,程序完整引用路径,数据类型,所属设备,中文注释,现场实际IO(待用户在FC_Map中映射)");
            foreach (var sub in project.SubDevices)
            {
                string ioDb = TiaFolderLayout.IoDbName(sub);
                foreach (var act in sub.Actuators)
                {
                    foreach (var pt in act.DiPoints.Concat(act.DoPoints).Concat(act.AiPoints).Concat(act.AoPoints))
                    {
                        string sec = TiaFolderLayout.SectionName(pt.Direction);
                        string fullPath = TiaFolderLayout.AccessPath(sub, pt);
                        sb.AppendLine($"\"{project.ProjectName}\",\"{sub.Name}\",\"{ioDb}\",\"{sec}\",\"{pt.FieldName}\",\"{fullPath.Replace("\"", "\"\"")}\",\"{pt.DataType}\",\"{act.Name}\",\"{pt.Comment}\",\"\"");
                    }
                }
            }
            return sb.ToString();
        }

        private static string BuildEngineeringGuideMarkdown(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates,
            List<ActuatorS7AddressEntry> offsets)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# {project.ProjectName} - 博途分层架构与模块隔离 IO 映射说明");
            sb.AppendLine();
            sb.AppendLine($"> {AppBranding.ProductName} {AppBranding.Version} | **{AppBranding.SupportTag}**");
            sb.AppendLine();
            sb.AppendLine($"- **目标博途版本**: `TIA Portal {project.TargetTiaVersion}`");
            sb.AppendLine($"- **控制器型号**: `{project.CpuModel}` (`{project.CpuOrderNumber}`)");
            sb.AppendLine($"- **生成语言模式**: `{project.GenerationMode}`");
            sb.AppendLine($"- **集中控制/报警总块**: `DB_CentralCtrl` (`DB{TiaFolderLayout.CentralDbNumber(project)}`) | **通讯缓冲块**: `DB_CommData` (`DB{TiaFolderLayout.CommDbNumber(project)}`)");
            sb.AppendLine($"- **隔离信号统计**: `DI: {project.TotalDiCount}` | `DO: {project.TotalDoCount}` | `AI: {project.TotalAiCount}` | `AO: {project.TotalAoCount}`");
            sb.AppendLine();
            sb.AppendLine("## 一、博途项目树文件夹分层结构");
            sb.AppendLine("```text");
            sb.Append(TiaFolderLayout.BuildTreePreview(project, templates));
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("## 二、模块隔离 IO 映射规范（不直接关联实际硬件 IO）");
            sb.AppendLine("1. 每个工位模块均拥有独立隔离的映射数据块 `DB_IO_StXX`（含 `DigIn`、`DigOut`、`AnaIn`、`AnaOut` 四个分区），不同模块之间完全隔离。");
            sb.AppendLine("2. 框架内全部标准功能块、设备驱动块与工艺步序块 **严禁直接访问任何 `%I` / `%Q` 实际物理 IO**，仅读写本工位 `DB_IO_StXX`。");
            sb.AppendLine("3. 现场电气接线确定后，请打开博途 `程序块 / 02_IO映射_用户填写` 文件夹下的 `FC_StXX_MapIn` 与 `FC_StXX_MapOut`，取消注释并将占位符替换为现场实际变量/地址即可；二次重新生成框架时将保留您的映射代码。");
            sb.AppendLine();
            sb.AppendLine("## 三、各工位独立非优化控制块 `DB_HMI_StXX` 上位机绝对偏移表");
            sb.AppendLine();
            sb.AppendLine("| 工位模块 | 隔离 HMI 块 | 执行器 | 模板类型 | S7 起始偏移 | 手动动位/启动 | 手动原位/停止 | 原位反馈 | 动位/运行反馈 | 故障报警 | 数值/状态字 |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |");
            foreach (var e in offsets)
            {
                sb.AppendLine($"| {e.SubDeviceName} | `{e.IsolatedHmiDbName}` (DB{e.DbNumber}) | {e.ActuatorName} (`{e.SymbolName}`) | {e.TemplateName} | `{e.TiaStartAddress}` | `{e.HslCmdManualWorkAddr}` | `{e.HslCmdManualHomeAddr}` | `{e.HslStatusHomeAddr}` | `{e.HslStatusWorkAddr}` | `{e.HslStatusErrorAddr}` | `{e.HslValueAddr}` ({e.ValueDataType}) |");
            }
            return sb.ToString();
        }

        private static string BuildSolutionOverviewMarkdown(
            PlcSolutionConfig solution,
            SolutionExportResult result,
            IDictionary<string, ActuatorTemplate> templates)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# {solution.SolutionName} - 多 PLC 产线工程总览");
            sb.AppendLine();
            sb.AppendLine($"> {AppBranding.ProductName} {AppBranding.Version} | **{AppBranding.SupportTag}**");
            sb.AppendLine();
            sb.AppendLine($"- **PLC 站点总数**: {solution.Plcs.Count} 台");
            sb.AppendLine($"- **默认博途版本**: `TIA Portal {solution.TargetTiaVersion}`");
            sb.AppendLine($"- **默认语言模式**: `{solution.GenerationMode}`");
            sb.AppendLine();
            sb.AppendLine("| 序号 | PLC 站点名称 | CPU 型号 | IP 地址 | 工位模块数 | 设备数 | 导出子目录 |");
            sb.AppendLine("| :---: | :--- | :--- | :--- | :---: | :---: | :--- |");
            for (int i = 0; i < solution.Plcs.Count; i++)
            {
                var plc = solution.Plcs[i];
                string subFolder = Path.GetFileName(result.PlcBundleDirsById[plc.Id]);
                sb.AppendLine($"| {i + 1} | **{plc.ProjectName}** | `{plc.CpuModel}` | `{plc.PlcIpAddress}` | {plc.SubDevices.Count} | {plc.SubDevices.Sum(s => s.Actuators.Count)} | `{subFolder}/` |");
            }
            sb.AppendLine();
            foreach (var plc in solution.Plcs)
            {
                sb.AppendLine($"## {plc.ProjectName}");
                sb.AppendLine("```text");
                sb.Append(TiaFolderLayout.BuildTreePreview(plc, templates));
                sb.AppendLine("```");
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }
}
