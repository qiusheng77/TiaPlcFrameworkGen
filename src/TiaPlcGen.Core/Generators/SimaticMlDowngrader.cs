using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Generators
{
    /// <summary>
    /// 博途不同版本（V16 ~ V21）的 SimaticML XML Schema 精确版本号配置表
    /// 数据来源于本机 Portal V17 / V20 / V21 官方 PublicAPI\Schemas 实测核对
    /// </summary>
    public class SimaticMlVersionProfile
    {
        public TiaVersion Version { get; set; }
        public string EngineeringVersionTag { get; set; } = "V21";
        public string InterfaceSectionsNs { get; set; } = "http://www.siemens.com/automation/Openness/SW/Interface/v5";
        public string FlgNetNs { get; set; } = "http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/v5";
        public string StructuredTextNs { get; set; } = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v4";
        public bool SupportsAssignedProDiag { get; set; } = true;
        /// <summary>TIA Portal V20/V21 SimaticML 块导入要求 AttributeList 中包含 Namespace 标识符属性</summary>
        public bool RequiresNamespaceAttribute { get; set; } = true;

        public static SimaticMlVersionProfile ForVersion(TiaVersion version)
        {
            switch (version)
            {
                case TiaVersion.V16:
                    return new SimaticMlVersionProfile
                    {
                        Version = version,
                        EngineeringVersionTag = "V16",
                        InterfaceSectionsNs = "http://www.siemens.com/automation/Openness/SW/Interface/v4",
                        FlgNetNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/v4",
                        StructuredTextNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v3",
                        SupportsAssignedProDiag = false,
                        RequiresNamespaceAttribute = false
                    };
                case TiaVersion.V17:
                    return new SimaticMlVersionProfile
                    {
                        Version = version,
                        EngineeringVersionTag = "V17",
                        InterfaceSectionsNs = "http://www.siemens.com/automation/Openness/SW/Interface/v4",
                        FlgNetNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/v4",
                        StructuredTextNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v3",
                        SupportsAssignedProDiag = false,
                        RequiresNamespaceAttribute = false
                    };
                case TiaVersion.V18:
                    return new SimaticMlVersionProfile
                    {
                        Version = version,
                        EngineeringVersionTag = "V18",
                        InterfaceSectionsNs = "http://www.siemens.com/automation/Openness/SW/Interface/v5",
                        FlgNetNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/v4",
                        StructuredTextNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v3",
                        SupportsAssignedProDiag = true,
                        RequiresNamespaceAttribute = false
                    };
                case TiaVersion.V19:
                    return new SimaticMlVersionProfile
                    {
                        Version = version,
                        EngineeringVersionTag = "V19",
                        InterfaceSectionsNs = "http://www.siemens.com/automation/Openness/SW/Interface/v5",
                        FlgNetNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/v5",
                        StructuredTextNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v4",
                        SupportsAssignedProDiag = true,
                        RequiresNamespaceAttribute = false
                    };
                case TiaVersion.V20:
                    return new SimaticMlVersionProfile
                    {
                        Version = version,
                        EngineeringVersionTag = "V20",
                        InterfaceSectionsNs = "http://www.siemens.com/automation/Openness/SW/Interface/v5",
                        FlgNetNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/v4",
                        StructuredTextNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v3",
                        SupportsAssignedProDiag = true,
                        RequiresNamespaceAttribute = true
                    };
                case TiaVersion.V21:
                default:
                    return new SimaticMlVersionProfile
                    {
                        Version = TiaVersion.V21,
                        EngineeringVersionTag = "V21",
                        InterfaceSectionsNs = "http://www.siemens.com/automation/Openness/SW/Interface/v5",
                        FlgNetNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/v5",
                        StructuredTextNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v4",
                        SupportsAssignedProDiag = true,
                        RequiresNamespaceAttribute = true
                    };
            }
        }
    }

    public class DowngradeReport
    {
        public TiaVersion TargetVersion { get; set; }
        public int ProcessedFiles { get; set; }
        public int ModifiedNodesCount { get; set; }
        public List<string> Logs { get; set; } = new List<string>();
    }

    /// <summary>
    /// 博途 SimaticML XML 跨版本降级转换器（例如将 V21 导出的 LAD/SCL/DB/UDT/变量表 XML 清洗降级为 V20 / V18 / V17 / V16 可导入格式）
    /// </summary>
    public static class SimaticMlDowngrader
    {
        // 低版本不支持的高版本专属附加节点清单
        private static readonly HashSet<string> HighVersionExclusiveElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AssignedProDiagFB",
            "SupervisionFB",
            "PLCDataTypeSupervisions",
            "InstSupervisions"
        };

        /// <summary>
        /// 将单个 SimaticML XML 文本转换（降版本或跨版本适配）到指定的目标博途版本
        /// </summary>
        public static string ConvertXmlContentToVersion(string xmlContent, TiaVersion targetVersion, out int changesCount)
        {
            changesCount = 0;
            if (string.IsNullOrWhiteSpace(xmlContent)) return xmlContent;

            var profile = SimaticMlVersionProfile.ForVersion(targetVersion);
            var doc = XDocument.Parse(xmlContent);

            // 1. 修改 <Engineering version="Vxx" />
            foreach (var eng in doc.Descendants().Where(e => e.Name.LocalName == "Engineering"))
            {
                var verAttr = eng.Attribute("version");
                if (verAttr != null && verAttr.Value != profile.EngineeringVersionTag)
                {
                    verAttr.Value = profile.EngineeringVersionTag;
                    changesCount++;
                }
            }

            // 2. 移除目标低版本 XSD 不认识的高版本专属属性节点，并按目标版本处理 Namespace 节点
            if (!profile.SupportsAssignedProDiag)
            {
                var toRemove = doc.Descendants()
                    .Where(e => HighVersionExclusiveElements.Contains(e.Name.LocalName))
                    .ToList();
                foreach (var node in toRemove)
                {
                    node.Remove();
                    changesCount++;
                }
            }

            if (!profile.RequiresNamespaceAttribute)
            {
                var nsNodes = doc.Descendants()
                    .Where(e => e.Name.LocalName == "Namespace" && e.Parent?.Name.LocalName == "AttributeList")
                    .ToList();
                foreach (var n in nsNodes)
                {
                    n.Remove();
                    changesCount++;
                }
            }
            else
            {
                foreach (var blk in doc.Descendants().Where(e => e.Name.LocalName.StartsWith("SW.Blocks.", StringComparison.OrdinalIgnoreCase) && e.Name.LocalName != "SW.Blocks.CompileUnit"))
                {
                    var attrList = blk.Element("AttributeList");
                    if (attrList != null && attrList.Element("Namespace") == null)
                    {
                        var nameEl = attrList.Element("Name");
                        if (nameEl != null) nameEl.AddAfterSelf(new XElement("Namespace"));
                        else attrList.Add(new XElement("Namespace"));
                        changesCount++;
                    }
                }
            }

            // 3. 递归重映射 Interface/Sections、FlgNet、StructuredText 的 XML Namespace 版本号
            changesCount += RewriteElementNamespaces(doc.Root, profile);

            // 4. 移除 DocumentInfo 中绑定高版本已安装选件的 InstalledProducts 记录（防止低版本校验选件包版本报错）
            var installedProducts = doc.Descendants().Where(e => e.Name.LocalName == "InstalledProducts").ToList();
            foreach (var ip in installedProducts)
            {
                ip.Remove();
                changesCount++;
            }

            var sb = new StringBuilder();
            using (var writer = new Utf8StringWriter(sb))
            {
                doc.Save(writer);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 批量降级转换整个文件夹中的所有博途导出 .xml 文件（并原样复制 .scl 源文件）
        /// </summary>
        public static DowngradeReport DowngradeDirectory(string sourceDir, string outputDir, TiaVersion targetVersion)
        {
            var report = new DowngradeReport { TargetVersion = targetVersion };
            if (!Directory.Exists(sourceDir))
                throw new DirectoryNotFoundException($"源目录不存在: {sourceDir}");

            Directory.CreateDirectory(outputDir);

            foreach (var file in Directory.GetFiles(sourceDir, "*.*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(sourceDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string destPath = Path.Combine(outputDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(destPath));

                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext == ".xml")
                {
                    string raw = File.ReadAllText(file, Encoding.UTF8);
                    string converted = ConvertXmlContentToVersion(raw, targetVersion, out int changes);
                    File.WriteAllText(destPath, converted, new UTF8Encoding(false));
                    report.ProcessedFiles++;
                    report.ModifiedNodesCount += changes;
                    report.Logs.Add($"[已转换 XML -> {targetVersion}] {rel}（修正 {changes} 处版本节点）");
                }
                else if (ext == ".scl" || ext == ".udt" || ext == ".db")
                {
                    File.Copy(file, destPath, overwrite: true);
                    report.ProcessedFiles++;
                    report.Logs.Add($"[已同步纯文本源码] {rel}（跨版本原生兼容）");
                }
            }

            return report;
        }

        private static int RewriteElementNamespaces(XElement element, SimaticMlVersionProfile profile)
        {
            if (element == null) return 0;
            int changed = 0;

            string oldNs = element.Name.NamespaceName ?? string.Empty;
            string newNs = oldNs;

            if (oldNs.StartsWith("http://www.siemens.com/automation/Openness/SW/Interface/", StringComparison.OrdinalIgnoreCase))
            {
                newNs = profile.InterfaceSectionsNs;
            }
            else if (oldNs.StartsWith("http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/", StringComparison.OrdinalIgnoreCase))
            {
                newNs = profile.FlgNetNs;
            }
            else if (oldNs.StartsWith("http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/", StringComparison.OrdinalIgnoreCase))
            {
                newNs = profile.StructuredTextNs;
            }

            if (newNs != oldNs)
            {
                element.Name = XNamespace.Get(newNs) + element.Name.LocalName;
                // 清理旧的默认 xmlns 冗余属性，让 XDocument 自动输出干净的默认命名空间
                var xmlnsAttr = element.Attribute("xmlns");
                if (xmlnsAttr != null && xmlnsAttr.Value == oldNs)
                {
                    xmlnsAttr.Value = newNs;
                }
                changed++;
            }

            foreach (var child in element.Elements())
            {
                changed += RewriteElementNamespaces(child, profile);
            }

            return changed;
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public Utf8StringWriter(StringBuilder sb) : base(sb) { }
            public override Encoding Encoding => Encoding.UTF8;
        }
    }
}
