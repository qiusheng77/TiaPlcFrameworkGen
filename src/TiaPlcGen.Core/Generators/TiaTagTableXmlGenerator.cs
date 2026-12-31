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
    /// 西门子博途 SimaticML 标准 PLC 物理变量表 XML 生成器：
    /// 仅当用户在界面或 Excel 点表中选填了物理地址（如 %I0.0 / %Q0.1 / %IW64）时生成，
    /// 配合 FC_StXX_MapIn / FC_StXX_MapOut 自动完成隔离块 DB_IO_StXX 与现场物理地址的解耦映射！
    /// </summary>
    public static class TiaTagTableXmlGenerator
    {
        public static string ResolvePhysicalTagName(SubDeviceConfig sub, IoPointConfig pt)
        {
            if (!string.IsNullOrWhiteSpace(pt.PhysicalTagName))
                return QuickIoAllocator.SanitizeIdentifier(pt.PhysicalTagName);
            string dirTag = pt.Direction == IoDirection.DI ? "I"
                          : pt.Direction == IoDirection.DO ? "Q"
                          : pt.Direction == IoDirection.AI ? "IW" : "QW";
            return $"{dirTag}_{TiaFolderLayout.Prefix(sub)}_{QuickIoAllocator.SanitizeIdentifier(pt.FieldName)}";
        }

        public static string NormalizePhysicalAddress(string rawAddr, IoDirection dir)
        {
            string s = (rawAddr ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (!s.StartsWith("%")) s = "%" + s;
            return s;
        }

        public static bool HasAnyPhysicalMapping(PlcProjectConfig project)
        {
            return project != null && project.SubDevices
                .SelectMany(s => s.Actuators)
                .SelectMany(a => a.DiPoints.Concat(a.DoPoints).Concat(a.AiPoints).Concat(a.AoPoints))
                .Any(p => !string.IsNullOrWhiteSpace(p.PhysicalAddress));
        }

        public static string BuildPhysicalTagTableXml(PlcProjectConfig project)
        {
            var profile = SimaticMlVersionProfile.ForVersion(project.TargetTiaVersion);
            int id = 0;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<Document>");
            sb.AppendLine($"  <Engineering version=\"{profile.EngineeringVersionTag}\" />");
            sb.AppendLine($"  <SW.Tags.PlcTagTable ID=\"{id++}\">");
            sb.AppendLine("    <AttributeList>");
            sb.AppendLine("      <Name>TagTable_PhysicalIO_Auto</Name>");
            sb.AppendLine("    </AttributeList>");
            sb.AppendLine("    <ObjectList>");

            var seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sub in project.SubDevices)
            {
                foreach (var act in sub.Actuators)
                {
                    foreach (var pt in act.DiPoints.Concat(act.DoPoints).Concat(act.AiPoints).Concat(act.AoPoints))
                    {
                        if (string.IsNullOrWhiteSpace(pt.PhysicalAddress)) continue;
                        string tagName = ResolvePhysicalTagName(sub, pt);
                        if (!seenTags.Add(tagName)) continue;

                        string addr = NormalizePhysicalAddress(pt.PhysicalAddress, pt.Direction);
                        string dt = string.IsNullOrWhiteSpace(pt.DataType)
                            ? (pt.Direction == IoDirection.DI || pt.Direction == IoDirection.DO ? "Bool" : "Int")
                            : pt.DataType;

                        sb.AppendLine($"      <SW.Tags.PlcTag ID=\"{id++}\" CompositionName=\"Tags\">");
                        sb.AppendLine("        <AttributeList>");
                        sb.AppendLine($"          <DataTypeName>{Esc(dt)}</DataTypeName>");
                        sb.AppendLine("          <ExternalAccessible>true</ExternalAccessible>");
                        sb.AppendLine("          <ExternalVisible>true</ExternalVisible>");
                        sb.AppendLine("          <ExternalWritable>true</ExternalWritable>");
                        sb.AppendLine($"          <LogicalAddress>{Esc(addr)}</LogicalAddress>");
                        sb.AppendLine($"          <Name>{Esc(tagName)}</Name>");
                        sb.AppendLine("        </AttributeList>");
                        sb.AppendLine("        <ObjectList>");
                        sb.AppendLine($"          <MultilingualText ID=\"{id++}\" CompositionName=\"Comment\">");
                        sb.AppendLine("            <ObjectList>");
                        sb.AppendLine($"              <MultilingualTextItem ID=\"{id++}\" CompositionName=\"Items\">");
                        sb.AppendLine("                <AttributeList>");
                        sb.AppendLine("                  <Culture>zh-CN</Culture>");
                        sb.AppendLine($"                  <Text>{Esc($"[{sub.Name}/{act.Name}] {pt.Comment}")}</Text>");
                        sb.AppendLine("                </AttributeList>");
                        sb.AppendLine("              </MultilingualTextItem>");
                        sb.AppendLine("            </ObjectList>");
                        sb.AppendLine("          </MultilingualText>");
                        sb.AppendLine("        </ObjectList>");
                        sb.AppendLine("      </SW.Tags.PlcTag>");
                    }
                }
            }

            sb.AppendLine("    </ObjectList>");
            sb.AppendLine("  </SW.Tags.PlcTagTable>");
            sb.AppendLine("</Document>");
            return sb.ToString();
        }

        private static string Esc(string raw) => SecurityElement.Escape(raw ?? string.Empty) ?? string.Empty;
    }
}
