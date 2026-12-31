using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Services
{
    /// <summary>
    /// 整机多 PLC 架构建模与 IO 点表 Excel (.xlsx / .csv) 双向导入导出引擎：
    /// 1. 一键导出标准《整机架构与IO点表.xlsx》（附带 50 套标准功能块模板速查表 Sheet2）；
    /// 2. 工程师在 Excel 批量填完多台 PLC、工位、设备、模板ID及可选物理地址（如 %I0.0 / %IW64）后一键导入重建整棵拓扑树！
    /// </summary>
    public static class ExcelProjectIoService
    {
        public static readonly string[] HeaderColumns =
        {
            "PLC名称",
            "CPU型号",
            "PLC_IP",
            "工位名称",
            "工位前缀(St01)",
            "设备名称",
            "设备符号名(Symbol)",
            "功能块模板ID",
            "块语言(Inherit/Scl/Lad)",
            "信号方向(DI/DO/AI/AO)",
            "隔离映射字段名",
            "数据类型",
            "信号中文注释",
            "物理地址(可选,如%I0.0)",
            "物理变量名(可选)",
            "取反(是/否)",
            "下限",
            "上限"
        };

        public static void ExportSolutionToExcel(
            PlcSolutionConfig solution,
            IDictionary<string, ActuatorTemplate> templates,
            string outputPath)
        {
            var mainRows = new List<List<string>> { HeaderColumns.ToList() };

            foreach (var plc in solution.Plcs)
            {
                if (plc.SubDevices.Count == 0)
                {
                    mainRows.Add(BuildRow(plc, null, null, null));
                    continue;
                }
                foreach (var st in plc.SubDevices)
                {
                    if (st.Actuators.Count == 0)
                    {
                        mainRows.Add(BuildRow(plc, st, null, null));
                        continue;
                    }
                    foreach (var act in st.Actuators)
                    {
                        var pts = act.DiPoints.Concat(act.DoPoints).Concat(act.AiPoints).Concat(act.AoPoints).ToList();
                        if (pts.Count == 0)
                        {
                            mainRows.Add(BuildRow(plc, st, act, null));
                        }
                        else
                        {
                            foreach (var pt in pts)
                                mainRows.Add(BuildRow(plc, st, act, pt));
                        }
                    }
                }
            }

            if (outputPath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                SimpleXlsxCodec.WriteCsv(outputPath, mainRows, emitUtf8Bom: true);
                return;
            }

            // Sheet 2: 全部可用标准模板速查字典，方便填表复制 TemplateId
            var tplRows = new List<List<string>>
            {
                new List<string> { "功能块模板ID (填至Sheet1)", "所属工业分层", "模板名称", "对应博途FB块", "配套UDT", "封装控制方法说明" }
            };
            if (templates != null)
            {
                foreach (var t in templates.Values.Where(x => !x.IsCommProtocol).OrderBy(x => x.Category).ThenBy(x => x.Id))
                {
                    tplRows.Add(new List<string>
                    {
                        t.Id,
                        t.Category ?? string.Empty,
                        t.Name ?? string.Empty,
                        t.FbName ?? string.Empty,
                        t.UdtName ?? string.Empty,
                        t.SupportedMethods != null ? string.Join(" / ", t.SupportedMethods) : (t.Description ?? string.Empty)
                    });
                }
            }

            var sheets = new List<KeyValuePair<string, List<List<string>>>>
            {
                new KeyValuePair<string, List<List<string>>>("整机架构与IO点表", mainRows),
                new KeyValuePair<string, List<List<string>>>("标准功能块模板速查", tplRows)
            };

            SimpleXlsxCodec.WriteWorkbook(outputPath, sheets);
        }

        public static PlcSolutionConfig ImportSolutionFromExcelOrCsv(
            string filePath,
            IDictionary<string, ActuatorTemplate> templates,
            out string summary)
        {
            var rows = SimpleXlsxCodec.ReadFirstSheetRows(filePath);
            if (rows.Count <= 1)
                throw new InvalidOperationException("导入表格为空或仅有表头，未检测到有效设备/信号行。");

            var sol = new PlcSolutionConfig
            {
                SolutionName = Path.GetFileNameWithoutExtension(filePath),
                TargetTiaVersion = TiaVersion.V21,
                GenerationMode = CodeGenMode.AllScl
            };

            var plcMap = new Dictionary<string, PlcProjectConfig>(StringComparer.OrdinalIgnoreCase);
            var stMap = new Dictionary<string, SubDeviceConfig>(StringComparer.OrdinalIgnoreCase);
            var actMap = new Dictionary<string, ActuatorConfig>(StringComparer.OrdinalIgnoreCase);
            var actHasExplicitIo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int rowImported = 0;
            int physMappedCount = 0;

            for (int r = 1; r < rows.Count; r++)
            {
                var row = rows[r];
                if (row.All(string.IsNullOrWhiteSpace)) continue;

                string plcName = Cell(row, 0, "PLC_01");
                string cpuModel = Cell(row, 1, "CPU 1214C DC/DC/DC");
                string plcIp = Cell(row, 2, "192.168.0.10");
                string stName = Cell(row, 3, "工位1");
                string stPrefix = Cell(row, 4, "St01");
                string actName = Cell(row, 5, string.Empty);
                string actSym = Cell(row, 6, string.Empty);
                string tplId = Cell(row, 7, string.Empty);
                string langStr = Cell(row, 8, "Inherit");
                string dirStr = Cell(row, 9, string.Empty);
                string fieldName = Cell(row, 10, string.Empty);
                string dataType = Cell(row, 11, string.Empty);
                string comment = Cell(row, 12, string.Empty);
                string physAddr = Cell(row, 13, string.Empty);
                string physTag = Cell(row, 14, string.Empty);
                string invStr = Cell(row, 15, string.Empty);
                string minStr = Cell(row, 16, "0");
                string maxStr = Cell(row, 17, "100");

                if (!plcMap.TryGetValue(plcName, out var plc))
                {
                    plc = new PlcProjectConfig
                    {
                        ProjectName = plcName,
                        CpuModel = cpuModel,
                        PlcIpAddress = plcIp,
                        TargetTiaVersion = sol.TargetTiaVersion,
                        GenerationMode = sol.GenerationMode,
                        HmiDbBaseNumber = 100
                    };
                    plcMap[plcName] = plc;
                    sol.Plcs.Add(plc);
                }

                string stKey = $"{plcName}||{stPrefix}";
                if (!stMap.TryGetValue(stKey, out var st))
                {
                    st = new SubDeviceConfig
                    {
                        Name = string.IsNullOrWhiteSpace(stName) ? stPrefix : stName,
                        CodePrefix = QuickIoAllocator.SanitizeIdentifier(string.IsNullOrWhiteSpace(stPrefix) ? $"St{plc.SubDevices.Count + 1:D2}" : stPrefix),
                        Description = $"{stName} 隔离模块",
                        GenerateSequenceBlock = true
                    };
                    stMap[stKey] = st;
                    plc.SubDevices.Add(st);
                }

                if (string.IsNullOrWhiteSpace(actName) && string.IsNullOrWhiteSpace(actSym))
                    continue;

                string safeSym = QuickIoAllocator.SanitizeIdentifier(string.IsNullOrWhiteSpace(actSym) ? actName : actSym);
                string actKey = $"{stKey}||{safeSym}";
                if (!actMap.TryGetValue(actKey, out var act))
                {
                    Enum.TryParse(langStr, true, out BlockLanguageMode blkLang);
                    act = new ActuatorConfig
                    {
                        Name = string.IsNullOrWhiteSpace(actName) ? safeSym : actName,
                        SymbolName = safeSym,
                        TemplateId = tplId,
                        BlockLanguage = blkLang
                    };
                    actMap[actKey] = act;
                    st.Actuators.Add(act);
                }

                if (Enum.TryParse(dirStr, true, out IoDirection dir))
                {
                    var ptList = QuickIoAllocator.GetPointListByDirection(act, dir);
                    string role = InferSlotRole(templates, act.TemplateId, dir, fieldName, comment, ptList.Count);
                    bool invert = invStr == "是" || invStr.Equals("true", StringComparison.OrdinalIgnoreCase) || invStr == "1";
                    double.TryParse(minStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double sMin);
                    if (!double.TryParse(maxStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double sMax)) sMax = 100.0;

                    ptList.Add(new IoPointConfig
                    {
                        Direction = dir,
                        Role = role,
                        FieldName = string.IsNullOrWhiteSpace(fieldName) ? $"{safeSym}_{dir}{ptList.Count + 1}" : QuickIoAllocator.SanitizeIdentifier(fieldName),
                        DataType = string.IsNullOrWhiteSpace(dataType) ? (dir == IoDirection.DI || dir == IoDirection.DO ? "Bool" : "Int") : dataType,
                        Comment = string.IsNullOrWhiteSpace(comment) ? $"{act.Name}-{dir}{ptList.Count + 1}" : comment,
                        PhysicalAddress = physAddr,
                        PhysicalTagName = physTag,
                        InvertSignal = invert,
                        ScaleMin = sMin,
                        ScaleMax = sMax
                    });
                    actHasExplicitIo.Add(actKey);
                    if (!string.IsNullOrWhiteSpace(physAddr)) physMappedCount++;
                }
                rowImported++;
            }

            // 对 Excel 中只填了设备名和模板 ID、未逐条展开信号行的设备，自动按模板生成标准 IO 槽位！
            foreach (var kv in actMap)
            {
                if (actHasExplicitIo.Contains(kv.Key)) continue;
                var act = kv.Value;
                if (!string.IsNullOrWhiteSpace(act.TemplateId) && templates != null && templates.TryGetValue(act.TemplateId, out var tpl))
                {
                    var ownerSt = sol.Plcs.SelectMany(p => p.SubDevices).FirstOrDefault(s => s.Actuators.Contains(act));
                    QuickIoAllocator.ApplyTemplateSlotsToActuator(ownerSt, act, tpl);
                }
            }

            foreach (var plc in sol.Plcs)
                QuickIoAllocator.NormalizeModuleSignalNames(plc, overwriteAllNames: false);

            int totalSt = sol.Plcs.Sum(p => p.SubDevices.Count);
            int totalAct = sol.Plcs.Sum(p => p.SubDevices.Sum(s => s.Actuators.Count));
            summary = $"已从点表导入 {sol.Plcs.Count} 台 PLC、{totalSt} 个工位、{totalAct} 台设备（解析 {rowImported} 行，含 {physMappedCount} 个已绑定物理地址点位）";
            return sol;
        }

        private static string InferSlotRole(
            IDictionary<string, ActuatorTemplate> templates,
            string templateId,
            IoDirection dir,
            string fieldName,
            string comment,
            int indexInDir)
        {
            if (!string.IsNullOrWhiteSpace(templateId) && templates != null && templates.TryGetValue(templateId, out var tpl))
            {
                List<TemplateIoSlot> slots = dir == IoDirection.DI ? tpl.DiSlots
                                           : dir == IoDirection.DO ? tpl.DoSlots
                                           : dir == IoDirection.AI ? tpl.AiSlots : tpl.AoSlots;
                if (slots != null && slots.Count > 0)
                {
                    var bySuffix = slots.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Suffix) &&
                        fieldName.EndsWith("_" + s.Suffix, StringComparison.OrdinalIgnoreCase));
                    if (bySuffix != null) return bySuffix.Role;

                    var byName = slots.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.DisplayName) &&
                        comment.IndexOf(s.DisplayName, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (byName != null) return byName.Role;

                    if (indexInDir < slots.Count) return slots[indexInDir].Role;
                }
            }
            return $"custom_{dir}_{indexInDir + 1}";
        }

        private static List<string> BuildRow(PlcProjectConfig plc, SubDeviceConfig st, ActuatorConfig act, IoPointConfig pt)
        {
            return new List<string>
            {
                plc?.ProjectName ?? string.Empty,
                plc?.CpuModel ?? string.Empty,
                plc?.PlcIpAddress ?? string.Empty,
                st?.Name ?? string.Empty,
                st?.CodePrefix ?? string.Empty,
                act?.Name ?? string.Empty,
                act?.SymbolName ?? string.Empty,
                act?.TemplateId ?? string.Empty,
                act != null ? act.BlockLanguage.ToString() : "Inherit",
                pt != null ? pt.Direction.ToString() : string.Empty,
                pt?.FieldName ?? string.Empty,
                pt?.DataType ?? string.Empty,
                pt?.Comment ?? string.Empty,
                pt?.PhysicalAddress ?? string.Empty,
                pt?.PhysicalTagName ?? string.Empty,
                pt != null && pt.InvertSignal ? "是" : "否",
                pt != null ? pt.ScaleMin.ToString("0.####", CultureInfo.InvariantCulture) : "0",
                pt != null ? pt.ScaleMax.ToString("0.####", CultureInfo.InvariantCulture) : "100"
            };
        }

        private static string Cell(List<string> row, int idx, string fallback)
        {
            if (row == null || idx >= row.Count) return fallback;
            string s = (row[idx] ?? string.Empty).Trim();
            return string.IsNullOrEmpty(s) ? fallback : s;
        }
    }
}
