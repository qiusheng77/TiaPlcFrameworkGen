using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using TiaPlcGen.Core.Generators.Scl;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Hmi
{
    public class HmiFrameworkBundleResult
    {
        public string OutputDirectory { get; set; } = string.Empty;
        public string RuntimeAppDir { get; set; } = string.Empty;
        public string RuntimeExePath { get; set; } = string.Empty;
        public string RuntimeManifestPath { get; set; } = string.Empty;
        public bool HasExecutableRuntime { get; set; }
        public string BridgeSclPath { get; set; } = string.Empty;
        public string IntermediateExcelPath { get; set; } = string.Empty;
        public WeintekExportResult Weintek { get; set; }
        public string FuxaJsonPath { get; set; } = string.Empty;
        public string Html5PanelPath { get; set; } = string.Empty;
        public string WpfSourceDir { get; set; } = string.Empty;
        public int IntermediateTagCount { get; set; }
    }

    /// <summary>
    /// 独立「生成人机面板程序」统一编排服务（与博途 PLC 框架生成严格解耦）：
    /// 一键输出 4 大成品目录：
    ///   01_可直接运行_工控触屏程序/     (零配置双击即用的 TiaPlcGen.HmiRuntime.exe + hmi_project.json + 通讯库 + 启动脚本)
    ///   02_威纶通_EasyBuilderPro导入包/ (威纶通标签库 CSV、文字标签库 .xlsx、原生 26 列报警 .xlsx、宏指令 .mcr、可选本地 .emtp 母版)
    ///   03_PLC桥接块与中间变量总表/     (DB_HMI_Bridge [DB300] + FC_HMI_BridgeSync + 中间变量与IO映射总表.xlsx)
    ///   04_扩展Web与FUXA导出/          (独立交互式 HTML5 触屏 + MIT 开源 FUXA JSON + C# WPF 扩展源码参考)
    /// </summary>
    public static class HmiFrameworkBundleService
    {
        private static readonly string[] RuntimeFileNames =
        {
            "TiaPlcGen.HmiRuntime.exe",
            "TiaPlcGen.HmiRuntime.exe.config",
            "TiaPlcGen.Core.dll",
            "HslCommunication.dll",
            "Newtonsoft.Json.dll"
        };

        public static HmiFrameworkBundleResult ExportHmiFrameworkBundle(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates,
            string outputDir)
        {
            Directory.CreateDirectory(outputDir);
            var map = HmiIntermediateMapService.BuildIntermediateMap(project, templates);
            var utf8 = new UTF8Encoding(false);
            var utf8Bom = new UTF8Encoding(true);
            string safePlc = TiaFolderLayout.SafeFolder(project.ProjectName);

            // 1. 01_可直接运行_工控触屏程序（真正零配置、双击直接运行的完整工业触屏 .exe + hmi_project.json！）
            string runtimeDir = Path.Combine(outputDir, "01_可直接运行_工控触屏程序");
            Directory.CreateDirectory(runtimeDir);

            var runtimeModel = HmiRuntimeProjectBuilder.Build(project, templates, map);
            string manifestPath = Path.Combine(runtimeDir, "hmi_project.json");
            File.WriteAllText(manifestPath, JsonConvert.SerializeObject(runtimeModel, Formatting.Indented), utf8);

            string stagedExePath = StageRuntimeBinaries(runtimeDir);
            bool hasExe = !string.IsNullOrEmpty(stagedExePath) && File.Exists(stagedExePath);

            string batPath = Path.Combine(runtimeDir, "启动人机面板.bat");
            File.WriteAllText(batPath,
                "@echo off\r\n" +
                "cd /d \"%~dp0\"\r\n" +
                "start \"\" \"%~dp0TiaPlcGen.HmiRuntime.exe\" \"%~dp0hmi_project.json\"\r\n",
                Encoding.Default);

            File.WriteAllText(Path.Combine(runtimeDir, "使用说明_零配置直接运行.txt"),
                $"===================================================================\r\n" +
                $"  {runtimeModel.PanelTitle} — 零配置工控人机触屏程序\r\n" +
                $"  由 {AppBranding.ProductName} {AppBranding.Version} 生成 | {AppBranding.SupportTag}\r\n" +
                $"===================================================================\r\n\r\n" +
                $"【使用步骤（零额外配置，开箱即用）】\r\n" +
                $"1. 双击「启动人机面板.bat」或「TiaPlcGen.HmiRuntime.exe」即可直接启动完整 8 画面工业触摸屏。\r\n" +
                $"2. 启动后默认进入离线交互仿真模式，可直接演练启停、气缸点动、伺服 10 点位示教与报警记录。\r\n" +
                $"3. 接上真实 S7-1200 ({runtimeModel.PlcIpAddress}) 后，点击顶栏「连接 PLC」即开始 200ms 批量 S7 实时轮询。\r\n" +
                $"4. 全部读写均通过 DB_HMI_Bridge [DB{runtimeModel.BridgeDbNumber}] 与 DB_CentralCtrl [DB{runtimeModel.CentralDbNumber}] 中间变量隔离，绝不直连真实物理 %I/%Q。\r\n" +
                $"5. 按 F11 可一键切换工控机全屏 Kiosk 模式；现场更换 PLC IP 可直接在「系统/连接」页面修改并保存。\r\n",
                utf8Bom);

            // 2. 02_威纶通_EasyBuilderPro导入包 (+ 可选本地母版)
            string wtDir = Path.Combine(outputDir, "02_威纶通_EasyBuilderPro导入包");
            var wtRes = WeintekHmiExporter.ExportWeintekPackage(project, templates, wtDir);

            // 3. 03_PLC桥接块与中间变量总表
            string plcDir = Path.Combine(outputDir, "03_PLC桥接块与中间变量总表");
            Directory.CreateDirectory(plcDir);
            File.WriteAllText(Path.Combine(plcDir, "02_Types_HmiBridge.scl"), SclHmiBridgeGenerator.BuildHmiBridgeTypesScl(), utf8Bom);
            string bridgeSclPath = Path.Combine(plcDir, "57_HmiBridge.scl");
            File.WriteAllText(bridgeSclPath, SclHmiBridgeGenerator.BuildHmiBridgeScl(project, templates), utf8Bom);
            string interXlsx = Path.Combine(plcDir, $"{safePlc}_中间变量与IO隔离映射总表.xlsx");
            HmiIntermediateMapService.ExportIntermediateMapWorkbook(project, map, interXlsx);

            // 4. 04_扩展Web与FUXA导出 (HTML5 单文件 + FUXA Web SCADA + C# 源码参考)
            string extDir = Path.Combine(outputDir, "04_扩展Web与FUXA导出");
            Directory.CreateDirectory(extDir);
            string htmlPath = Path.Combine(extDir, $"{safePlc}_HMI_Panel.html");
            File.WriteAllText(htmlPath, Html5HmiPanelGenerator.GenerateStandaloneHtml5Panel(project, templates), utf8);
            string fuxaPath = Path.Combine(extDir, $"{safePlc}_FUXA_Project.json");
            File.WriteAllText(fuxaPath, FuxaHmiProjectGenerator.GenerateFuxaProjectJson(project, templates), utf8);
            string wpfDir = Path.Combine(extDir, "CSharp_WpfSourceRef");
            WpfHmiRuntimeCodeGenerator.ExportWpfHmiSource(project, templates, wpfDir);

            return new HmiFrameworkBundleResult
            {
                OutputDirectory = outputDir,
                RuntimeAppDir = runtimeDir,
                RuntimeExePath = stagedExePath,
                RuntimeManifestPath = manifestPath,
                HasExecutableRuntime = hasExe,
                BridgeSclPath = bridgeSclPath,
                IntermediateExcelPath = interXlsx,
                Weintek = wtRes,
                FuxaJsonPath = fuxaPath,
                Html5PanelPath = htmlPath,
                WpfSourceDir = wpfDir,
                IntermediateTagCount = map.AllEntries.Count
            };
        }

        /// <summary>
        /// 定位已编译好的 TiaPlcGen.HmiRuntime.exe 及其全部依赖 DLL 并拷贝至目标输出文件夹
        /// </summary>
        public static string LocateRuntimeSourceDirectory()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var candidates = new List<string>
            {
                Path.Combine(baseDir, "HmiRuntime"),
                baseDir
            };

            // 兼容源码开发调试路径（向上查找 src\TiaPlcGen.HmiRuntime\bin\Release|Debug）
            var dir = new DirectoryInfo(baseDir);
            for (int depth = 0; depth < 6 && dir != null; depth++)
            {
                candidates.Add(Path.Combine(dir.FullName, "src", "TiaPlcGen.HmiRuntime", "bin", "Release"));
                candidates.Add(Path.Combine(dir.FullName, "src", "TiaPlcGen.HmiRuntime", "bin", "Debug"));
                candidates.Add(Path.Combine(dir.FullName, "TiaPlcGen.HmiRuntime", "bin", "Release"));
                candidates.Add(Path.Combine(dir.FullName, "TiaPlcGen.HmiRuntime", "bin", "Debug"));
                dir = dir.Parent;
            }

            foreach (var cand in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Directory.Exists(cand) && File.Exists(Path.Combine(cand, "TiaPlcGen.HmiRuntime.exe")))
                    return cand;
            }
            return string.Empty;
        }

        private static string StageRuntimeBinaries(string targetRuntimeDir)
        {
            string srcDir = LocateRuntimeSourceDirectory();
            if (string.IsNullOrEmpty(srcDir)) return string.Empty;

            foreach (var fileName in RuntimeFileNames)
            {
                string src = Path.Combine(srcDir, fileName);
                if (File.Exists(src))
                {
                    File.Copy(src, Path.Combine(targetRuntimeDir, fileName), overwrite: true);
                }
            }

            string dstExe = Path.Combine(targetRuntimeDir, "TiaPlcGen.HmiRuntime.exe");
            return File.Exists(dstExe) ? dstExe : string.Empty;
        }
    }
}
