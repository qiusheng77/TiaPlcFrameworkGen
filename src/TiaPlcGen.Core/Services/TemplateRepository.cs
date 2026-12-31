using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Newtonsoft.Json;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Services
{
    /// <summary>
    /// 从外部博途 .scl 或 .xml 解析出的原始功能块引脚定义（用于可视化导入外部模板向导）
    /// </summary>
    public class ParsedExternalBlockInfo
    {
        public string SourceFilePath { get; set; } = string.Empty;
        public bool IsLadXml { get; set; }
        public string FbName { get; set; } = string.Empty;
        public string RawContent { get; set; } = string.Empty;
        public List<ParsedBlockPin> Pins { get; set; } = new List<ParsedBlockPin>();
    }

    public class ParsedBlockPin
    {
        public string Name { get; set; } = string.Empty;
        public FbPinSection Section { get; set; } = FbPinSection.Input;
        public string DataType { get; set; } = "Bool";
        public string Comment { get; set; } = string.Empty;

        /// <summary>导入向导中用户选择的映射方式：DI / DO / AI / AO / SystemAuto / SystemManual / SystemReset / SystemEStop / Constant</summary>
        public string SuggestedRoleMapping { get; set; } = "Constant";
        public string DefaultValueOrRoleName { get; set; } = "FALSE";
    }

    /// <summary>
    /// 外置模板库分层分类配置文件（保存于 Templates/categories.json）
    /// </summary>
    public class TemplateCategoryStore
    {
        public List<string> Categories { get; set; } = new List<string>
        {
            "电机与运动控制",
            "运动控制报文与机器人",
            "气动执行器",
            "阀门与过程控制",
            "传感器与模拟量",
            "安全与声光信号",
            "视觉扫码与外设",
            "通用算法与统计 (LGF)",
            "工业通讯协议"
        };

        /// <summary>用户手动调整的模板所属分层映射（模板ID -> 分层名称）</summary>
        public Dictionary<string, string> CategoryOverrides { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 开放式外部模板仓库管理器（支持热扫描 ./Templates/BuiltIn 与 ./Templates/Custom，支持分层分类增删改移与外部博途块入库）
    /// </summary>
    public class TemplateRepository
    {
        public static readonly string[] DefaultCategories =
        {
            "电机与运动控制",
            "运动控制报文与机器人",
            "气动执行器",
            "阀门与过程控制",
            "传感器与模拟量",
            "安全与声光信号",
            "视觉扫码与外设",
            "通用算法与统计 (LGF)",
            "工业通讯协议"
        };

        public string RootTemplatesDir { get; }
        public string BuiltInDir => Path.Combine(RootTemplatesDir, "BuiltIn");
        public string CustomDir => Path.Combine(RootTemplatesDir, "Custom");
        public string CategoryStorePath => Path.Combine(RootTemplatesDir, "categories.json");

        private readonly Dictionary<string, ActuatorTemplate> _templates = new Dictionary<string, ActuatorTemplate>(StringComparer.OrdinalIgnoreCase);
        private TemplateCategoryStore _categoryStore = new TemplateCategoryStore();

        public TemplateRepository(string rootTemplatesDir)
        {
            RootTemplatesDir = rootTemplatesDir;
            Directory.CreateDirectory(BuiltInDir);
            Directory.CreateDirectory(CustomDir);
            LoadCategoryStore();
        }

        private void LoadCategoryStore()
        {
            try
            {
                if (File.Exists(CategoryStorePath))
                {
                    var loaded = JsonConvert.DeserializeObject<TemplateCategoryStore>(File.ReadAllText(CategoryStorePath, Encoding.UTF8));
                    if (loaded != null) _categoryStore = loaded;
                }
            }
            catch
            {
                _categoryStore = new TemplateCategoryStore();
            }

            if (_categoryStore.Categories == null) _categoryStore.Categories = new List<string>();
            if (_categoryStore.CategoryOverrides == null) _categoryStore.CategoryOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 严格去重并清理空白分类，防止手工修改或多次合并产生重复条目
            var dedup = new List<string>();
            foreach (var c in _categoryStore.Categories)
            {
                string clean = (c ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(clean) && !dedup.Contains(clean, StringComparer.OrdinalIgnoreCase))
                    dedup.Add(clean);
            }
            foreach (var def in DefaultCategories)
            {
                if (!dedup.Contains(def, StringComparer.OrdinalIgnoreCase))
                    dedup.Add(def);
            }
            _categoryStore.Categories = dedup;
        }

        private void SaveCategoryStore()
        {
            try
            {
                Directory.CreateDirectory(RootTemplatesDir);
                File.WriteAllText(CategoryStorePath, JsonConvert.SerializeObject(_categoryStore, Formatting.Indented), new UTF8Encoding(false));
            }
            catch
            {
                // 只读目录保护
            }
        }

        public List<string> GetAllCategories()
        {
            var list = new List<string>();
            foreach (var c in _categoryStore.Categories)
            {
                if (!string.IsNullOrWhiteSpace(c) && !list.Contains(c, StringComparer.OrdinalIgnoreCase))
                    list.Add(c);
            }
            foreach (var tpl in _templates.Values)
            {
                if (!string.IsNullOrWhiteSpace(tpl.Category) && !list.Contains(tpl.Category, StringComparer.OrdinalIgnoreCase))
                    list.Add(tpl.Category);
            }
            return list;
        }

        public bool AddCategory(string name)
        {
            string clean = (name ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return false;
            if (_categoryStore.Categories.Contains(clean, StringComparer.OrdinalIgnoreCase)) return false;
            _categoryStore.Categories.Add(clean);
            SaveCategoryStore();
            return true;
        }

        public bool RenameCategory(string oldName, string newName)
        {
            string oldClean = (oldName ?? string.Empty).Trim();
            string newClean = (newName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(oldClean) || string.IsNullOrEmpty(newClean)) return false;
            if (string.Equals(oldClean, newClean, StringComparison.OrdinalIgnoreCase)) return false;
            if (_categoryStore.Categories.Contains(newClean, StringComparer.OrdinalIgnoreCase)) return false;

            int idx = _categoryStore.Categories.FindIndex(c => string.Equals(c, oldClean, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _categoryStore.Categories[idx] = newClean;
            else _categoryStore.Categories.Add(newClean);

            foreach (var tpl in _templates.Values.Where(t => string.Equals(t.Category, oldClean, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                MoveTemplateToCategory(tpl.Id, newClean, persistStore: false);
            }

            SaveCategoryStore();
            return true;
        }

        public bool DeleteCategory(string name, out string errorMsg)
        {
            errorMsg = string.Empty;
            string clean = (name ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) { errorMsg = "分层名称无效。"; return false; }
            if (DefaultCategories.Contains(clean, StringComparer.OrdinalIgnoreCase))
            {
                errorMsg = $"「{clean}」为系统核心分层，不可删除（可新建或删除自定义分层）。";
                return false;
            }

            // 将该分层下的模板回迁至默认分层
            foreach (var tpl in _templates.Values.Where(t => string.Equals(t.Category, clean, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                string fallback = tpl.IsCommProtocol ? "工业通讯协议" : "电机与运动控制";
                MoveTemplateToCategory(tpl.Id, fallback, persistStore: false);
            }

            _categoryStore.Categories.RemoveAll(c => string.Equals(c, clean, StringComparison.OrdinalIgnoreCase));
            SaveCategoryStore();
            return true;
        }

        public bool MoveTemplateToCategory(string templateId, string targetCategory, bool persistStore = true)
        {
            string cat = (targetCategory ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(cat) || !_templates.TryGetValue(templateId, out var tpl)) return false;

            if (!_categoryStore.Categories.Contains(cat, StringComparer.OrdinalIgnoreCase))
                _categoryStore.Categories.Add(cat);

            tpl.Category = cat;
            _categoryStore.CategoryOverrides[tpl.Id] = cat;

            if (!tpl.IsBuiltIn && !string.IsNullOrWhiteSpace(tpl.DirectoryPath))
            {
                string manifestPath = Path.Combine(tpl.DirectoryPath, "manifest.json");
                if (File.Exists(manifestPath))
                    File.WriteAllText(manifestPath, JsonConvert.SerializeObject(tpl, Formatting.Indented), new UTF8Encoding(false));
            }

            if (persistStore) SaveCategoryStore();
            return true;
        }

        public IReadOnlyList<ActuatorTemplate> GetAllTemplates()
        {
            return _templates.Values
                .OrderBy(t => GetCategorySortRank(t.Category))
                .ThenBy(t => t.Category)
                .ThenByDescending(t => t.IsBuiltIn)
                .ThenBy(t => t.Name)
                .ToList();
        }

        public IReadOnlyList<ActuatorTemplate> GetActuatorTemplates()
        {
            return GetAllTemplates().Where(t => !t.IsCommProtocol).ToList();
        }

        private int GetCategorySortRank(string cat)
        {
            int idx = _categoryStore.Categories.FindIndex(c => string.Equals(c, cat, StringComparison.OrdinalIgnoreCase));
            return idx >= 0 ? idx : 999;
        }

        public IDictionary<string, ActuatorTemplate> GetTemplateDictionary() => _templates;

        public ActuatorTemplate GetById(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            return _templates.TryGetValue(id, out var tpl) ? tpl : null;
        }

        /// <summary>
        /// 重新扫描外部 Templates 目录下的所有 manifest.json 及关联源码文件（支持运行期热刷新）
        /// </summary>
        public int Reload()
        {
            LoadCategoryStore();
            _templates.Clear();
            LoadCategoryDirectory(BuiltInDir, isBuiltIn: true);
            LoadCategoryDirectory(CustomDir, isBuiltIn: false);
            return _templates.Count;
        }

        private void LoadCategoryDirectory(string parentDir, bool isBuiltIn)
        {
            if (!Directory.Exists(parentDir)) return;

            foreach (var dir in Directory.GetDirectories(parentDir))
            {
                string manifestPath = Path.Combine(dir, "manifest.json");
                if (!File.Exists(manifestPath)) continue;

                try
                {
                    string json = File.ReadAllText(manifestPath, Encoding.UTF8);
                    var tpl = JsonConvert.DeserializeObject<ActuatorTemplate>(json);
                    if (tpl == null || string.IsNullOrWhiteSpace(tpl.Id)) continue;

                    tpl.IsBuiltIn = isBuiltIn;
                    tpl.DirectoryPath = dir;

                    if (_categoryStore.CategoryOverrides.TryGetValue(tpl.Id, out string overrideCat) && !string.IsNullOrWhiteSpace(overrideCat))
                        tpl.Category = overrideCat;
                    else if (!string.IsNullOrWhiteSpace(tpl.Category) && !_categoryStore.Categories.Contains(tpl.Category, StringComparer.OrdinalIgnoreCase))
                        _categoryStore.Categories.Add(tpl.Category);

                    string udtPath = Path.Combine(dir, "udt.scl");
                    if (File.Exists(udtPath))
                        tpl.UdtSclContent = File.ReadAllText(udtPath, Encoding.UTF8);

                    string fbSclPath = Path.Combine(dir, "fb.scl");
                    if (File.Exists(fbSclPath))
                        tpl.FbSclContent = File.ReadAllText(fbSclPath, Encoding.UTF8);

                    string fbLadPath = Path.Combine(dir, "fb_lad.xml");
                    if (File.Exists(fbLadPath))
                        tpl.FbLadXmlContent = File.ReadAllText(fbLadPath, Encoding.UTF8);

                    _templates[tpl.Id] = tpl;
                }
                catch
                {
                    // 忽略损坏的单个外部模板，防止阻塞主程序启动
                }
            }
        }

        /// <summary>
        /// 保存或更新一个自定义外部模板到 Templates/Custom/{template.Id}/
        /// </summary>
        public string SaveCustomTemplate(ActuatorTemplate template, string udtScl, string fbScl, string fbLadXml = null)
        {
            if (template == null || string.IsNullOrWhiteSpace(template.Id))
                throw new ArgumentException("模板 ID 不能为空。");

            string safeFolder = QuickIoAllocator.SanitizeIdentifier(template.Id);
            string targetDir = Path.Combine(CustomDir, safeFolder);
            Directory.CreateDirectory(targetDir);

            template.IsBuiltIn = false;
            template.DirectoryPath = targetDir;

            string manifestPath = Path.Combine(targetDir, "manifest.json");
            File.WriteAllText(manifestPath, JsonConvert.SerializeObject(template, Formatting.Indented), new UTF8Encoding(false));

            if (!string.IsNullOrWhiteSpace(udtScl))
            {
                File.WriteAllText(Path.Combine(targetDir, "udt.scl"), udtScl, new UTF8Encoding(false));
                template.UdtSclContent = udtScl;
            }

            if (!string.IsNullOrWhiteSpace(fbScl))
            {
                File.WriteAllText(Path.Combine(targetDir, "fb.scl"), fbScl, new UTF8Encoding(false));
                template.FbSclContent = fbScl;
            }

            if (!string.IsNullOrWhiteSpace(fbLadXml))
            {
                File.WriteAllText(Path.Combine(targetDir, "fb_lad.xml"), fbLadXml, new UTF8Encoding(false));
                template.FbLadXmlContent = fbLadXml;
            }

            _templates[template.Id] = template;
            return targetDir;
        }

        public bool DeleteCustomTemplate(string templateId)
        {
            if (!_templates.TryGetValue(templateId, out var tpl) || tpl.IsBuiltIn)
                return false;

            if (Directory.Exists(tpl.DirectoryPath))
                Directory.Delete(tpl.DirectoryPath, recursive: true);

            return _templates.Remove(templateId);
        }

        /// <summary>
        /// 解析用户从博途导出的 .scl 外部源文件或 SimaticML .xml 功能块文件，自动提取块名与全部引脚并智能推荐映射槽位！
        /// </summary>
        public static ParsedExternalBlockInfo ParseExternalTiaBlockFile(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException("找不到指定的博途块文件", filePath);

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            string content = File.ReadAllText(filePath, Encoding.UTF8);

            if (ext == ".xml")
                return ParseSimaticMlBlockXml(filePath, content);

            return ParseSclFunctionBlock(filePath, content);
        }

        private static ParsedExternalBlockInfo ParseSclFunctionBlock(string filePath, string sclText)
        {
            var info = new ParsedExternalBlockInfo
            {
                SourceFilePath = filePath,
                IsLadXml = false,
                RawContent = sclText
            };

            var headerMatch = Regex.Match(sclText, @"FUNCTION_BLOCK\s+""?([A-Za-z0-9_]+)""?", RegexOptions.IgnoreCase);
            info.FbName = headerMatch.Success ? headerMatch.Groups[1].Value : Path.GetFileNameWithoutExtension(filePath);

            ExtractSclSectionPins(sclText, "VAR_INPUT", FbPinSection.Input, info.Pins);
            ExtractSclSectionPins(sclText, "VAR_OUTPUT", FbPinSection.Output, info.Pins);
            ExtractSclSectionPins(sclText, "VAR_IN_OUT", FbPinSection.InOut, info.Pins);

            foreach (var pin in info.Pins)
                ApplySmartPinSuggestion(pin);

            return info;
        }

        private static void ExtractSclSectionPins(string scl, string sectionKeyword, FbPinSection section, List<ParsedBlockPin> target)
        {
            var pattern = new Regex($@"\b{sectionKeyword}\b(.*?)\bEND_VAR\b", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match m in pattern.Matches(scl))
            {
                var lines = m.Groups[1].Value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("//") || line.StartsWith("(*"))
                        continue;

                    string comment = string.Empty;
                    int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                    if (commentIdx >= 0)
                    {
                        comment = line.Substring(commentIdx + 2).Trim();
                        line = line.Substring(0, commentIdx).Trim();
                    }

                    // 去除类似 { ExternalAccessible := 'False' } 的属性花括号
                    line = Regex.Replace(line, @"\{.*?\}", string.Empty).Trim();
                    var declMatch = Regex.Match(line, @"^""?([A-Za-z0-9_]+)""?\s*:\s*""?([A-Za-z0-9_]+)""?");
                    if (declMatch.Success)
                    {
                        target.Add(new ParsedBlockPin
                        {
                            Name = declMatch.Groups[1].Value,
                            Section = section,
                            DataType = declMatch.Groups[2].Value,
                            Comment = comment
                        });
                    }
                }
            }
        }

        private static ParsedExternalBlockInfo ParseSimaticMlBlockXml(string filePath, string xmlText)
        {
            var info = new ParsedExternalBlockInfo
            {
                SourceFilePath = filePath,
                IsLadXml = true,
                RawContent = xmlText
            };

            var doc = XDocument.Parse(xmlText);
            var fbNode = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "SW.Blocks.FB" || e.Name.LocalName == "SW.Blocks.FC");
            var nameNode = fbNode?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Name");
            info.FbName = nameNode?.Value ?? Path.GetFileNameWithoutExtension(filePath);

            var sections = doc.Descendants().Where(e => e.Name.LocalName == "Section");
            foreach (var sec in sections)
            {
                string secName = sec.Attribute("Name")?.Value ?? string.Empty;
                FbPinSection? pinSec = null;
                if (secName.Equals("Input", StringComparison.OrdinalIgnoreCase)) pinSec = FbPinSection.Input;
                else if (secName.Equals("Output", StringComparison.OrdinalIgnoreCase)) pinSec = FbPinSection.Output;
                else if (secName.Equals("InOut", StringComparison.OrdinalIgnoreCase)) pinSec = FbPinSection.InOut;

                if (pinSec == null) continue;

                foreach (var member in sec.Elements().Where(e => e.Name.LocalName == "Member"))
                {
                    string mName = member.Attribute("Name")?.Value ?? string.Empty;
                    string mType = (member.Attribute("Datatype")?.Value ?? "Bool").Trim('"');
                    string mComment = member.Descendants().FirstOrDefault(e => e.Name.LocalName == "MultiLanguageText")?.Value ?? string.Empty;

                    var pin = new ParsedBlockPin
                    {
                        Name = mName,
                        Section = pinSec.Value,
                        DataType = mType,
                        Comment = mComment
                    };
                    ApplySmartPinSuggestion(pin);
                    info.Pins.Add(pin);
                }
            }

            return info;
        }

        private static void ApplySmartPinSuggestion(ParsedBlockPin pin)
        {
            string lower = (pin.Name + " " + pin.Comment).ToLowerInvariant();
            bool isBool = pin.DataType.Equals("Bool", StringComparison.OrdinalIgnoreCase);

            if (pin.Section == FbPinSection.Input)
            {
                if (lower.Contains("auto") || lower.Contains("自动"))
                {
                    pin.SuggestedRoleMapping = "SystemSignal";
                    pin.DefaultValueOrRoleName = "autoMode";
                }
                else if (lower.Contains("man") || lower.Contains("手动"))
                {
                    pin.SuggestedRoleMapping = "SystemSignal";
                    pin.DefaultValueOrRoleName = "manualMode";
                }
                else if (lower.Contains("reset") || lower.Contains("rst") || lower.Contains("复位"))
                {
                    pin.SuggestedRoleMapping = "SystemSignal";
                    pin.DefaultValueOrRoleName = "reset";
                }
                else if (lower.Contains("estop") || lower.Contains("interlock") || lower.Contains("急停") || lower.Contains("联锁"))
                {
                    pin.SuggestedRoleMapping = "SystemSignal";
                    pin.DefaultValueOrRoleName = "eStopOk";
                }
                else if (isBool && (lower.Contains("sensor") || lower.Contains("home") || lower.Contains("work") || lower.Contains("fbk") || lower.Contains("fault") || lower.Contains("传感器") || lower.Contains("反馈") || lower.Contains("到位")))
                {
                    pin.SuggestedRoleMapping = "DI";
                    pin.DefaultValueOrRoleName = QuickIoAllocator.SanitizeIdentifier(pin.Name);
                }
                else if (!isBool && (pin.DataType.Equals("Int", StringComparison.OrdinalIgnoreCase) || pin.DataType.Equals("Word", StringComparison.OrdinalIgnoreCase)))
                {
                    pin.SuggestedRoleMapping = "AI";
                    pin.DefaultValueOrRoleName = QuickIoAllocator.SanitizeIdentifier(pin.Name);
                }
                else
                {
                    pin.SuggestedRoleMapping = "Constant";
                    pin.DefaultValueOrRoleName = GetDefaultLiteralForType(pin.DataType);
                }
            }
            else if (pin.Section == FbPinSection.Output)
            {
                if (isBool && (lower.Contains("valve") || lower.Contains("out") || lower.Contains("cmd") || lower.Contains("fwd") || lower.Contains("rev") || lower.Contains("阀") || lower.Contains("输出") || lower.Contains("启动")))
                {
                    pin.SuggestedRoleMapping = "DO";
                    pin.DefaultValueOrRoleName = QuickIoAllocator.SanitizeIdentifier(pin.Name);
                }
                else if (!isBool && pin.DataType.Equals("Int", StringComparison.OrdinalIgnoreCase))
                {
                    pin.SuggestedRoleMapping = "AO";
                    pin.DefaultValueOrRoleName = QuickIoAllocator.SanitizeIdentifier(pin.Name);
                }
                else
                {
                    pin.SuggestedRoleMapping = "Unconnected";
                    pin.DefaultValueOrRoleName = string.Empty;
                }
            }
            else
            {
                pin.SuggestedRoleMapping = "HmiStruct";
                pin.DefaultValueOrRoleName = pin.DataType;
            }
        }

        public static string GetDefaultLiteralForType(string dataType)
        {
            if (string.IsNullOrWhiteSpace(dataType)) return "FALSE";
            switch (dataType.ToLowerInvariant())
            {
                case "bool": return "FALSE";
                case "int":
                case "dint":
                case "uint":
                case "usint":
                case "sint": return "0";
                case "word":
                case "dword": return "16#0";
                case "real":
                case "lreal": return "0.0";
                case "time": return "T#3S";
                default: return "0";
            }
        }
    }
}
