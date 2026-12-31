using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Services
{
    public class ValidationIssue
    {
        public bool IsError { get; set; }
        public string Location { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// 模块隔离映射信号命名规范化、Excel 批量解析与多 PLC 架构校验器（完全脱离物理 %I/%Q 硬编码约束！）
    /// </summary>
    public static class QuickIoAllocator
    {
        private static readonly Regex IdentifierRegex = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);
        private static readonly Regex NonIdentCharRegex = new Regex(@"[^A-Za-z0-9_]", RegexOptions.Compiled);

        /// <summary>
        /// 自动规范化当前 PLC 下所有工位模块隔离 DB_IO_StXX 中的信号字段名（保证唯一且语义清晰，不涉及实际物理 %I/%Q 地址）
        /// </summary>
        public static int NormalizeModuleSignalNames(PlcProjectConfig plc, bool overwriteAllNames = false)
        {
            if (plc == null) return 0;
            int updatedCount = 0;

            foreach (var sub in plc.SubDevices)
            {
                foreach (var dir in new[] { IoDirection.DI, IoDirection.DO, IoDirection.AI, IoDirection.AO })
                {
                    var usedInSection = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var act in sub.Actuators)
                    {
                        string sym = SanitizeIdentifier(string.IsNullOrWhiteSpace(act.SymbolName) ? "Dev" : act.SymbolName);
                        var list = GetPointListByDirection(act, dir);
                        int idx = 1;

                        foreach (var pt in list)
                        {
                            pt.Direction = dir;
                            if (dir == IoDirection.AI || dir == IoDirection.AO)
                            {
                                if (string.IsNullOrWhiteSpace(pt.DataType) || pt.DataType == "Bool")
                                    pt.DataType = "Int";
                            }
                            else if (string.IsNullOrWhiteSpace(pt.DataType))
                            {
                                pt.DataType = "Bool";
                            }

                            if (overwriteAllNames || string.IsNullOrWhiteSpace(pt.FieldName) || !IdentifierRegex.IsMatch(pt.FieldName))
                            {
                                string roleSuffix = SanitizeIdentifier(string.IsNullOrWhiteSpace(pt.Role) ? $"{dir}{idx}" : pt.Role);
                                string baseCandidate = $"{sym}_{roleSuffix}";
                                string candidate = baseCandidate;
                                int dup = 2;
                                while (usedInSection.Contains(candidate))
                                {
                                    candidate = $"{baseCandidate}_{dup++}";
                                }
                                pt.FieldName = candidate;
                                updatedCount++;
                            }

                            usedInSection.Add(pt.FieldName);
                            idx++;
                        }
                    }
                }
            }

            return updatedCount;
        }

        /// <summary>
        /// 当切换控制方法/模板时，自动按模板为该设备生成模块隔离映射信号槽位
        /// </summary>
        public static void ApplyTemplateSlotsToActuator(SubDeviceConfig sub, ActuatorConfig actuator, ActuatorTemplate template)
        {
            if (actuator == null) return;
            if (template == null)
            {
                actuator.TemplateId = string.Empty;
                return;
            }

            actuator.TemplateId = template.Id;
            string sym = SanitizeIdentifier(actuator.SymbolName);

            SyncSlotList(actuator.DiPoints, template.DiSlots, IoDirection.DI, sym, actuator.Name);
            SyncSlotList(actuator.DoPoints, template.DoSlots, IoDirection.DO, sym, actuator.Name);
            SyncSlotList(actuator.AiPoints, template.AiSlots, IoDirection.AI, sym, actuator.Name);
            SyncSlotList(actuator.AoPoints, template.AoSlots, IoDirection.AO, sym, actuator.Name);
        }

        private static void SyncSlotList(
            List<IoPointConfig> targetList,
            List<TemplateIoSlot> slots,
            IoDirection dir,
            string actSym,
            string actDisplayName)
        {
            if (slots == null) return;
            foreach (var slot in slots)
            {
                var existing = targetList.FirstOrDefault(p => string.Equals(p.Role, slot.Role, StringComparison.OrdinalIgnoreCase));
                string suffix = string.IsNullOrWhiteSpace(slot.Suffix) ? SanitizeIdentifier(slot.Role) : SanitizeIdentifier(slot.Suffix);
                if (existing == null)
                {
                    targetList.Add(new IoPointConfig
                    {
                        Direction = dir,
                        Role = slot.Role,
                        DataType = string.IsNullOrWhiteSpace(slot.DataType)
                            ? (dir == IoDirection.DI || dir == IoDirection.DO ? "Bool" : "Int")
                            : slot.DataType,
                        FieldName = $"{actSym}_{suffix}",
                        Comment = $"{actDisplayName}-{slot.DisplayName}"
                    });
                }
                else
                {
                    existing.DataType = slot.DataType;
                    if (string.IsNullOrWhiteSpace(existing.FieldName))
                        existing.FieldName = $"{actSym}_{suffix}";
                    if (string.IsNullOrWhiteSpace(existing.Comment))
                        existing.Comment = $"{actDisplayName}-{slot.DisplayName}";
                }
            }
        }

        /// <summary>
        /// 批量解析从 Excel 粘贴的逻辑映射信号列表（每行格式：信号字段名 [Tab或逗号] 中文注释）
        /// </summary>
        public static List<IoPointConfig> ParseBatchPasteLines(string rawText, IoDirection direction, string actSym = "Dev")
        {
            var result = new List<IoPointConfig>();
            if (string.IsNullOrWhiteSpace(rawText)) return result;

            var lines = rawText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int idx = 1;
            string cleanSym = SanitizeIdentifier(actSym);
            foreach (var line in lines)
            {
                var cols = line.Split(new[] { '\t', ',', '，', ';' });
                if (cols.Length == 0) continue;

                string col0 = cols[0].Trim();
                if (string.IsNullOrEmpty(col0)) continue;

                string fieldName = IdentifierRegex.IsMatch(col0) ? col0 : $"{cleanSym}_{direction}{idx}";
                string comment = cols.Length > 1 ? cols[cols.Length - 1].Trim() : col0;

                result.Add(new IoPointConfig
                {
                    Direction = direction,
                    Role = $"custom_{idx}",
                    FieldName = fieldName,
                    DataType = (direction == IoDirection.DI || direction == IoDirection.DO) ? "Bool" : "Int",
                    Comment = comment
                });
                idx++;
            }
            return result;
        }

        /// <summary>
        /// 校验整线多 PLC 工程或单台 PLC 的模块命名与隔离 DB 信号合法性
        /// </summary>
        public static List<ValidationIssue> ValidateSolution(PlcSolutionConfig solution)
        {
            var issues = new List<ValidationIssue>();
            if (solution == null) return issues;

            var plcNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var plc in solution.Plcs)
            {
                if (string.IsNullOrWhiteSpace(plc.ProjectName))
                {
                    issues.Add(new ValidationIssue { IsError = true, Location = "PLC站点", Message = "PLC 站点名称不能为空。" });
                }
                else if (!plcNames.Add(plc.ProjectName))
                {
                    issues.Add(new ValidationIssue { IsError = true, Location = plc.ProjectName, Message = $"PLC 站点名称 '{plc.ProjectName}' 重复。" });
                }

                foreach (var subIssue in ValidateProject(plc))
                {
                    subIssue.Location = $"{plc.ProjectName} > {subIssue.Location}";
                    issues.Add(subIssue);
                }
            }
            return issues;
        }

        public static List<ValidationIssue> ValidateProject(PlcProjectConfig project)
        {
            var issues = new List<ValidationIssue>();
            if (project == null) return issues;

            var prefixSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var sub in project.SubDevices)
            {
                if (string.IsNullOrWhiteSpace(sub.CodePrefix) || !IdentifierRegex.IsMatch(sub.CodePrefix))
                {
                    issues.Add(new ValidationIssue
                    {
                        IsError = true,
                        Location = sub.Name,
                        Message = $"工位模块前缀 '{sub.CodePrefix}' 必须是合法的英文/数字标识符（字母或下划线开头）。"
                    });
                }
                else if (!prefixSet.Add(sub.CodePrefix))
                {
                    issues.Add(new ValidationIssue
                    {
                        IsError = true,
                        Location = sub.Name,
                        Message = $"工位模块前缀 '{sub.CodePrefix}' 重复，会导致隔离块 DB_IO_{sub.CodePrefix} 重名。"
                    });
                }

                // 在同一工位的独立隔离 DB_IO_StXX.<DI/DO/AI/AO> 内部检查字段名不重名（不同工位之间已完全隔离，允许同名！）
                var sectionFieldMaps = new Dictionary<IoDirection, Dictionary<string, string>>
                {
                    [IoDirection.DI] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    [IoDirection.DO] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    [IoDirection.AI] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    [IoDirection.AO] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                };

                var actSymSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var act in sub.Actuators)
                {
                    string loc = $"{sub.Name} -> {act.Name}";
                    if (string.IsNullOrWhiteSpace(act.SymbolName) || !IdentifierRegex.IsMatch(act.SymbolName))
                    {
                        issues.Add(new ValidationIssue
                        {
                            IsError = true,
                            Location = loc,
                            Message = $"设备符号名 '{act.SymbolName}' 不合法，请使用英文字母、数字与下划线。"
                        });
                    }
                    else if (!actSymSet.Add(act.SymbolName))
                    {
                        issues.Add(new ValidationIssue
                        {
                            IsError = true,
                            Location = loc,
                            Message = $"同一工位模块内设备符号名 '{act.SymbolName}' 重复。"
                        });
                    }

                    foreach (var pt in act.DiPoints.Concat(act.DoPoints).Concat(act.AiPoints).Concat(act.AoPoints))
                    {
                        if (string.IsNullOrWhiteSpace(pt.FieldName) || !IdentifierRegex.IsMatch(pt.FieldName))
                        {
                            issues.Add(new ValidationIssue
                            {
                                IsError = true,
                                Location = loc,
                                Message = $"映射信号字段名 '{pt.FieldName}' 不合法（需为合法标识符，可点击「规范信号名」一键整理）。"
                            });
                            continue;
                        }

                        var dirMap = sectionFieldMaps[pt.Direction];
                        if (dirMap.TryGetValue(pt.FieldName, out string prevOwner))
                        {
                            issues.Add(new ValidationIssue
                            {
                                IsError = true,
                                Location = loc,
                                Message = $"本模块隔离块 DB_IO_{sub.CodePrefix}.{pt.Direction} 中字段名 '{pt.FieldName}' 与 [{prevOwner}] 重复。"
                            });
                        }
                        else
                        {
                            dirMap[pt.FieldName] = act.Name;
                        }
                    }
                }
            }

            return issues;
        }

        public static List<IoPointConfig> GetPointListByDirection(ActuatorConfig act, IoDirection dir)
        {
            switch (dir)
            {
                case IoDirection.DI: return act.DiPoints;
                case IoDirection.DO: return act.DoPoints;
                case IoDirection.AI: return act.AiPoints;
                case IoDirection.AO: return act.AoPoints;
                default: return act.DiPoints;
            }
        }

        public static IEnumerable<IoPointConfig> EnumerateAllPoints(PlcProjectConfig project)
        {
            foreach (var sub in project.SubDevices)
            {
                foreach (var act in sub.Actuators)
                {
                    foreach (var p in act.DiPoints) yield return p;
                    foreach (var p in act.DoPoints) yield return p;
                    foreach (var p in act.AiPoints) yield return p;
                    foreach (var p in act.AoPoints) yield return p;
                }
            }
        }

        public static string SanitizeIdentifier(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Item";
            var clean = NonIdentCharRegex.Replace(raw.Trim(), "_");
            if (string.IsNullOrEmpty(clean) || char.IsDigit(clean[0]))
                clean = "S_" + clean;
            return clean;
        }
    }
}
