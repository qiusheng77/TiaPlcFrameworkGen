using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Hmi
{
    /// <summary>
    /// 开源 Web SCADA / HMI 标杆项目 FUXA (MIT License, frangoteam/FUXA) 工程 JSON 一键生成器：
    /// 1. 自动配置 Siemens S7-1200/1500 通讯设备驱动 (address / rack=0 / slot=1)；
    /// 2. 全部 Tags 严格绑定至 DB_HMI_Bridge [DB300] / DB_CentralCtrl [DB100] / DB_Param_Retain [DB150] 中间变量（零物理 %I/%Q）；
    /// 3. 自动生成 4 张标准 SVG 监控画面（运行主页、气缸与轴手动页、IO 监控矩阵页、报警与配方页）与精细报警规则，导入 FUXA 即可直连运行！
    /// </summary>
    public static class FuxaHmiProjectGenerator
    {
        public static string GenerateFuxaProjectJson(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates)
        {
            var map = HmiIntermediateMapService.BuildIntermediateMap(project, templates);
            var cfg = project.HmiFramework ?? new HmiFrameworkConfig();
            HmiFrameworkConfig.GetResolutionPixels(cfg.Resolution, out int w, out int h);

            string devId = "s7_" + QuickIoAllocator.SanitizeIdentifier(project.ProjectName);
            var tagsObj = new Dictionary<string, object>();
            var tagIdByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            int seq = 1;
            foreach (var e in map.AllEntries)
            {
                string tid = $"t_{seq:D4}";
                seq++;
                tagIdByName[e.TagName] = tid;
                tagsObj[tid] = new
                {
                    id = tid,
                    name = e.TagName,
                    label = e.Comment,
                    type = MapFuxaType(e.DataType),
                    memaddress = e.S7AbsoluteAddress,
                    address = e.S7AbsoluteAddress,
                    init = "0",
                    daq = new { enabled = false, changed = true, interval = 60 }
                };
            }

            var views = new List<object>
            {
                BuildSvgView("v_home", "01_运行主页", w, h, cfg.TemplateStyle, BuildHomeSvg(project, map, w, h, cfg.TemplateStyle)),
                BuildSvgView("v_manual", "02_气缸与轴手动", w, h, cfg.TemplateStyle, BuildManualSvg(project, map, w, h, cfg.TemplateStyle)),
                BuildSvgView("v_io", "03_IO隔离监控矩阵", w, h, cfg.TemplateStyle, BuildIoSvg(project, map, w, h, cfg.TemplateStyle)),
                BuildSvgView("v_alarm", "04_报警与配方", w, h, cfg.TemplateStyle, BuildAlarmSvg(project, map, w, h, cfg.TemplateStyle))
            };

            var alarms = map.AlarmCatalog.Select((a, idx) => new
            {
                name = a.AlarmCode,
                property = new { variableId = tagIdByName.TryGetValue($"HMI_{a.AlarmCode}", out string id) ? id : string.Empty, variableSrc = devId },
                highhigh = new { enabled = true, min = 1, max = 1, text = a.Message, group = a.StationName, bkcolor = "#DC2626", color = "#FFFFFF", ackmode = "float" }
            }).ToList();

            var doc = new
            {
                version = "1.00",
                generator = $"{AppBranding.ProductName} {AppBranding.Version} | {AppBranding.SupportTag}",
                server = new { id = "0", name = "FUXA Server", type = "FuxaServer" },
                hmi = new
                {
                    views,
                    layout = new
                    {
                        start = "v_home",
                        navigation = new
                        {
                            mode = "over",
                            type = "block",
                            bkcolor = cfg.TemplateStyle == HmiTemplateStyle.DarkModernScada ? "#0F172A" : "#1E293B",
                            fgcolor = "#F8FAFC",
                            items = views.Select((v, i) => new
                            {
                                text = i == 0 ? "运行主页" : (i == 1 ? "气缸与轴手动" : (i == 2 ? "IO监控矩阵" : "报警与配方")),
                                view = i == 0 ? "v_home" : (i == 1 ? "v_manual" : (i == 2 ? "v_io" : "v_alarm"))
                            }).ToList()
                        }
                    }
                },
                devices = new Dictionary<string, object>
                {
                    [devId] = new
                    {
                        id = devId,
                        name = project.ProjectName,
                        type = "SiemensS7",
                        enabled = true,
                        polling = 200,
                        property = new
                        {
                            address = project.PlcIpAddress,
                            port = 102,
                            rack = 0,
                            slot = 1
                        },
                        tags = tagsObj
                    }
                },
                alarms
            };

            return JsonConvert.SerializeObject(doc, Formatting.Indented);
        }

        private static object BuildSvgView(string id, string name, int w, int h, HmiTemplateStyle style, string svg)
        {
            return new
            {
                id,
                name,
                profile = new { width = w, height = h, bkcolor = style == HmiTemplateStyle.DarkModernScada ? "#0B1220" : "#F1F5F9" },
                items = new Dictionary<string, object>(),
                svgcontent = svg
            };
        }

        private static string BuildHomeSvg(PlcProjectConfig plc, HmiIntermediateMap map, int w, int h, HmiTemplateStyle style)
        {
            bool dark = style == HmiTemplateStyle.DarkModernScada;
            string bg = dark ? "#0B1220" : "#F1F5F9";
            string card = dark ? "#1E293B" : "#FFFFFF";
            string txt = dark ? "#F8FAFC" : "#0F172A";
            var sb = new StringBuilder();
            sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\">");
            sb.Append($"<rect width=\"{w}\" height=\"{h}\" fill=\"{bg}\"/>");
            sb.Append($"<rect width=\"{w}\" height=\"52\" fill=\"#1E3A8A\"/>");
            sb.Append($"<text x=\"20\" y=\"33\" fill=\"#FFFFFF\" font-size=\"20\" font-weight=\"bold\">{EscXml(plc.ProjectName)} · 运行总览 (DB{map.BridgeDbNumber} 中间变量隔离)</text>");
            int y = 76;
            foreach (var st in plc.SubDevices.Take(6))
            {
                sb.Append($"<rect x=\"24\" y=\"{y}\" width=\"{w - 48}\" height=\"62\" rx=\"8\" fill=\"{card}\" stroke=\"#CBD5E1\"/>");
                sb.Append($"<text x=\"42\" y=\"{y + 28}\" fill=\"{txt}\" font-size=\"16\" font-weight=\"bold\">{EscXml(st.Name)} ({EscXml(st.CodePrefix)})</text>");
                sb.Append($"<text x=\"42\" y=\"{y + 49}\" fill=\"#64748B\" font-size=\"12\">设备数: {st.Actuators.Count} | 隔离块: {EscXml(TiaFolderLayout.IoDbName(st))} → 桥接 DB{map.BridgeDbNumber}</text>");
                y += 74;
            }
            sb.Append("</svg>");
            return sb.ToString();
        }

        private static string BuildManualSvg(PlcProjectConfig plc, HmiIntermediateMap map, int w, int h, HmiTemplateStyle style)
        {
            string bg = style == HmiTemplateStyle.DarkModernScada ? "#0B1220" : "#F1F5F9";
            var sb = new StringBuilder();
            sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\">");
            sb.Append($"<rect width=\"{w}\" height=\"{h}\" fill=\"{bg}\"/>");
            sb.Append($"<rect width=\"{w}\" height=\"52\" fill=\"#0F766E\"/>");
            sb.Append($"<text x=\"20\" y=\"33\" fill=\"#FFFFFF\" font-size=\"20\" font-weight=\"bold\">气缸 ({map.CylSlots.Count}) / 吸嘴 ({map.NozzleSlots.Count}) / 轴 ({map.AxisSlots.Count}) 手动调试</text>");
            int y = 76;
            foreach (var c in map.CylSlots.Take(8))
            {
                sb.Append($"<rect x=\"24\" y=\"{y}\" width=\"{w - 48}\" height=\"42\" rx=\"6\" fill=\"#FFFFFF\" stroke=\"#CBD5E1\"/>");
                sb.Append($"<text x=\"40\" y=\"{y + 26}\" fill=\"#0F172A\" font-size=\"14\">{EscXml(c.DisplayLabel)} [DB{map.BridgeDbNumber}.DBB{c.BaseByteOffset}]</text>");
                y += 50;
            }
            sb.Append("</svg>");
            return sb.ToString();
        }

        private static string BuildIoSvg(PlcProjectConfig plc, HmiIntermediateMap map, int w, int h, HmiTemplateStyle style)
        {
            string bg = style == HmiTemplateStyle.DarkModernScada ? "#0B1220" : "#F1F5F9";
            var sb = new StringBuilder();
            sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\">");
            sb.Append($"<rect width=\"{w}\" height=\"{h}\" fill=\"{bg}\"/>");
            sb.Append($"<rect width=\"{w}\" height=\"52\" fill=\"#1D4ED8\"/>");
            sb.Append($"<text x=\"20\" y=\"33\" fill=\"#FFFFFF\" font-size=\"20\" font-weight=\"bold\">IO 隔离监控矩阵 (DI:{map.DiBindings.Count} / DO:{map.DoBindings.Count} → DB{map.BridgeDbNumber}.IoMonitor)</text>");
            int y = 76;
            foreach (var d in map.DiBindings.Take(10))
            {
                sb.Append($"<text x=\"28\" y=\"{y}\" fill=\"#334155\" font-size=\"13\">[{d.SlotCode}] {EscXml(d.S7Address)} ← {EscXml(d.IsolatedDbPath)} ({EscXml(d.Point.Comment)})</text>");
                y += 28;
            }
            sb.Append("</svg>");
            return sb.ToString();
        }

        private static string BuildAlarmSvg(PlcProjectConfig plc, HmiIntermediateMap map, int w, int h, HmiTemplateStyle style)
        {
            string bg = style == HmiTemplateStyle.DarkModernScada ? "#0B1220" : "#F1F5F9";
            var sb = new StringBuilder();
            sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\">");
            sb.Append($"<rect width=\"{w}\" height=\"{h}\" fill=\"{bg}\"/>");
            sb.Append($"<rect width=\"{w}\" height=\"52\" fill=\"#B91C1C\"/>");
            sb.Append($"<text x=\"20\" y=\"33\" fill=\"#FFFFFF\" font-size=\"20\" font-weight=\"bold\">256 位精细离散报警与配方 (DB{map.CentralDbNumber} / DB{map.RetainDbNumber})</text>");
            int y = 76;
            foreach (var a in map.AlarmCatalog.Take(12))
            {
                sb.Append($"<text x=\"28\" y=\"{y}\" fill=\"#991B1B\" font-size=\"13\">[{a.AlarmCode}] {EscXml(a.S7AbsoluteBitAddress)} - {EscXml(a.Message)}</text>");
                y += 26;
            }
            sb.Append("</svg>");
            return sb.ToString();
        }

        private static string MapFuxaType(string dt)
        {
            if (string.Equals(dt, "Real", StringComparison.OrdinalIgnoreCase)) return "number";
            if (string.Equals(dt, "Int", StringComparison.OrdinalIgnoreCase) || string.Equals(dt, "DInt", StringComparison.OrdinalIgnoreCase) || string.Equals(dt, "Word", StringComparison.OrdinalIgnoreCase))
                return "number";
            return "boolean";
        }

        private static string EscXml(string s)
            => (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
    }
}
