using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TiaPlcGen.Core.Generators.Scl;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Hmi
{
    public class HmiFrameworkBundleResult
    {
        public string OutputDirectory { get; set; } = string.Empty;
        public string BridgeSclPath { get; set; } = string.Empty;
        public string IntermediateExcelPath { get; set; } = string.Empty;
        public WeintekExportResult Weintek { get; set; }
        public string FuxaJsonPath { get; set; } = string.Empty;
        public string Html5PanelPath { get; set; } = string.Empty;
        public string WpfSourceDir { get; set; } = string.Empty;
        public int IntermediateTagCount { get; set; }
    }

    /// <summary>
    /// 专属「一键生成人机面板框架」统一编排服务：
    /// 一次性输出：
    ///   00_PLC_Bridge/       (DB_HMI_Bridge [DB300] + FC_HMI_BridgeSync + 中间变量与IO映射总表.xlsx)
    ///   01_Weintek_EBPro/    (威纶通标签库 CSV、文字标签库 .xlsx、原生 26 列报警 .xlsx、宏指令 .mcr、可选本地 .emtp 母版)
    ///   02_FUXA_WebSCADA/    (MIT 开源 FUXA Web HMI 可导入工程 .json)
    ///   03_HTML5_Panel/      (零依赖单文件交互式 HTML5 触摸屏效果图 .html)
    ///   04_CSharp_WpfHmi/    (独立 C# WPF 工控机触屏源码 .xaml / .cs)
    /// </summary>
    public static class HmiFrameworkBundleService
    {
        public static HmiFrameworkBundleResult ExportHmiFrameworkBundle(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates,
            string outputDir)
        {
            Directory.CreateDirectory(outputDir);
            var map = HmiIntermediateMapService.BuildIntermediateMap(project, templates);
            var utf8 = new UTF8Encoding(false);
            string safePlc = TiaFolderLayout.SafeFolder(project.ProjectName);

            // 1. PLC 侧中间变量桥接块与核对总表
            string plcDir = Path.Combine(outputDir, "00_PLC_Bridge");
            Directory.CreateDirectory(plcDir);
            File.WriteAllText(Path.Combine(plcDir, "02_Types_HmiBridge.scl"), SclHmiBridgeGenerator.BuildHmiBridgeTypesScl(), utf8);
            string bridgeSclPath = Path.Combine(plcDir, "57_HmiBridge.scl");
            File.WriteAllText(bridgeSclPath, SclHmiBridgeGenerator.BuildHmiBridgeScl(project, templates), utf8);
            string interXlsx = Path.Combine(plcDir, $"{safePlc}_中间变量与IO隔离映射总表.xlsx");
            HmiIntermediateMapService.ExportIntermediateMapWorkbook(project, map, interXlsx);

            // 2. 威纶通 EasyBuilder Pro 整套导入包 (+ 可选本地母版)
            string wtDir = Path.Combine(outputDir, "01_Weintek_EBPro");
            var wtRes = WeintekHmiExporter.ExportWeintekPackage(project, templates, wtDir);

            // 3. 开源 Web SCADA FUXA JSON 工程
            string fuxaDir = Path.Combine(outputDir, "02_FUXA_WebSCADA");
            Directory.CreateDirectory(fuxaDir);
            string fuxaPath = Path.Combine(fuxaDir, $"{safePlc}_FUXA_Project.json");
            File.WriteAllText(fuxaPath, FuxaHmiProjectGenerator.GenerateFuxaProjectJson(project, templates), utf8);

            // 4. 独立单文件交互式 HTML5 人机面板效果图
            string htmlDir = Path.Combine(outputDir, "03_HTML5_Panel");
            Directory.CreateDirectory(htmlDir);
            string htmlPath = Path.Combine(htmlDir, $"{safePlc}_HMI_Panel.html");
            File.WriteAllText(htmlPath, Html5HmiPanelGenerator.GenerateStandaloneHtml5Panel(project, templates), utf8);

            // 5. C# WPF 工控机触屏源码
            string wpfDir = Path.Combine(outputDir, "04_CSharp_WpfHmi");
            WpfHmiRuntimeCodeGenerator.ExportWpfHmiSource(project, templates, wpfDir);

            return new HmiFrameworkBundleResult
            {
                OutputDirectory = outputDir,
                BridgeSclPath = bridgeSclPath,
                IntermediateExcelPath = interXlsx,
                Weintek = wtRes,
                FuxaJsonPath = fuxaPath,
                Html5PanelPath = htmlPath,
                WpfSourceDir = wpfDir,
                IntermediateTagCount = map.AllEntries.Count
            };
        }
    }
}
