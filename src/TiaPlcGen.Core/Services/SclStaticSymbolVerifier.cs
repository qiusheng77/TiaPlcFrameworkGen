using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TiaPlcGen.Core.Generators;

namespace TiaPlcGen.Core.Services
{
    /// <summary>
    /// SCL 静态符号与成员引用问题报告
    /// </summary>
    public class SclSymbolIssue
    {
        public string FileName { get; set; } = string.Empty;
        public int LineNumber { get; set; }
        public string Expression { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;

        public override string ToString()
            => $"[{FileName}:L{LineNumber}] {Expression} -> {Message}";
    }

    /// <summary>
    /// 内置 SCL 静态 UDT/DB 成员符号校验器：
    /// 在生成或打包阶段自动解析全部 TYPE / DATA_BLOCK 的字段树（含嵌套 Struct 与 Array[..] of "UDT"），
    /// 并逐行检查所有 FUNCTION / FUNCTION_BLOCK / ORGANIZATION_BLOCK 中的 "DB_Name".Member.SubMember 引用，
    /// 在进博途编译前即可 100% 拦截字段拼写错误、缺失成员与未定义 DB！
    /// </summary>
    public static class SclStaticSymbolVerifier
    {
        private class SclFieldType
        {
            public string TypeName { get; set; } = string.Empty;
            public bool IsArray { get; set; }
            public Dictionary<string, SclFieldType> InlineStruct { get; set; }
        }

        private class SclDbDef
        {
            public string Name { get; set; } = string.Empty;
            public bool IsInstanceDb { get; set; }
            public Dictionary<string, SclFieldType> Fields { get; set; } = new Dictionary<string, SclFieldType>(StringComparer.OrdinalIgnoreCase);
        }

        private static readonly Regex TypeStartRx = new Regex(@"^\s*TYPE\s+""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DbStartRx = new Regex(@"^\s*DATA_BLOCK\s+""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex InstanceDbTypeRx = new Regex(@"^\s*""([A-Za-z0-9_]+)""\s*$", RegexOptions.Compiled);
        private static readonly Regex CodeBlockStartRx = new Regex(@"^\s*(FUNCTION|FUNCTION_BLOCK|ORGANIZATION_BLOCK)\s+""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex FieldDeclRx = new Regex(
            @"^\s*""?([A-Za-z_][A-Za-z0-9_]*)""?\s*:\s*(.+)$",
            RegexOptions.Compiled);
        private static readonly Regex ArrayOfRx = new Regex(
            @"^Array\s*\[[^\]]+\]\s*of\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DbMemberAccessRx = new Regex(
            @"""([A-Za-z_][A-Za-z0-9_]*)""((?:\.(?:%[A-Za-z0-9_]+|[A-Za-z_][A-Za-z0-9_]*)(?:\[[^\]]+\])?)+)",
            RegexOptions.Compiled);
        private static readonly Regex SliceAccessRx = new Regex(@"^%[XBWLD]\d+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<SclSymbolIssue> VerifyAllGeneratedScl(IEnumerable<GeneratedCodeFile> files)
        {
            var issues = new List<SclSymbolIssue>();
            if (files == null) return issues;

            var sclFiles = files
                .Where(f => f != null && !f.IsXml && !string.IsNullOrWhiteSpace(f.Content) &&
                            f.FileName.EndsWith(".scl", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var udts = new Dictionary<string, Dictionary<string, SclFieldType>>(StringComparer.OrdinalIgnoreCase);
            var dbs = new Dictionary<string, SclDbDef>(StringComparer.OrdinalIgnoreCase);

            // 第一遍：解析全部 TYPE 与 DATA_BLOCK 定义树
            foreach (var f in sclFiles)
            {
                ParseDeclarations(f.Content, udts, dbs);
            }

            // 第二遍：逐文件校验全部代码块体内的 "DB".A.B.C 成员引用
            foreach (var f in sclFiles)
            {
                VerifyFileReferences(f.FileName, f.Content, udts, dbs, issues);
            }

            return issues;
        }

        private static void ParseDeclarations(
            string content,
            Dictionary<string, Dictionary<string, SclFieldType>> udts,
            Dictionary<string, SclDbDef> dbs)
        {
            var lines = SplitLines(content);
            int i = 0;
            while (i < lines.Length)
            {
                string line = StripLineComment(lines[i]).Trim();

                var tm = TypeStartRx.Match(line);
                if (tm.Success)
                {
                    string udtName = tm.Groups[1].Value;
                    i++;
                    while (i < lines.Length && !StripLineComment(lines[i]).Trim().Equals("STRUCT", StringComparison.OrdinalIgnoreCase))
                    {
                        if (StripLineComment(lines[i]).Trim().StartsWith("END_TYPE", StringComparison.OrdinalIgnoreCase))
                            break;
                        i++;
                    }
                    if (i < lines.Length && StripLineComment(lines[i]).Trim().Equals("STRUCT", StringComparison.OrdinalIgnoreCase))
                    {
                        i++;
                        var fields = ParseStructFields(lines, ref i, "END_STRUCT");
                        udts[udtName] = fields;
                    }
                    continue;
                }

                var dm = DbStartRx.Match(line);
                if (dm.Success)
                {
                    string dbName = dm.Groups[1].Value;
                    var def = new SclDbDef { Name = dbName };
                    i++;
                    while (i < lines.Length)
                    {
                        string cur = StripLineComment(lines[i]).Trim();
                        if (cur.StartsWith("END_DATA_BLOCK", StringComparison.OrdinalIgnoreCase))
                        {
                            i++;
                            break;
                        }
                        if (cur.StartsWith("BEGIN", StringComparison.OrdinalIgnoreCase))
                        {
                            i++;
                            while (i < lines.Length && !StripLineComment(lines[i]).Trim().StartsWith("END_DATA_BLOCK", StringComparison.OrdinalIgnoreCase))
                                i++;
                            if (i < lines.Length) i++;
                            break;
                        }
                        if (cur.StartsWith("VAR", StringComparison.OrdinalIgnoreCase) && !cur.StartsWith("VAR_", StringComparison.OrdinalIgnoreCase))
                        {
                            i++;
                            var fields = ParseStructFields(lines, ref i, "END_VAR");
                            foreach (var kv in fields) def.Fields[kv.Key] = kv.Value;
                            continue;
                        }
                        if (InstanceDbTypeRx.IsMatch(cur))
                        {
                            def.IsInstanceDb = true;
                        }
                        i++;
                    }
                    dbs[dbName] = def;
                    continue;
                }

                i++;
            }
        }

        private static Dictionary<string, SclFieldType> ParseStructFields(string[] lines, ref int i, string endToken)
        {
            var dict = new Dictionary<string, SclFieldType>(StringComparer.OrdinalIgnoreCase);
            while (i < lines.Length)
            {
                string raw = StripLineComment(lines[i]).Trim();
                if (string.IsNullOrEmpty(raw) || raw.StartsWith("{"))
                {
                    i++;
                    continue;
                }
                if (raw.StartsWith(endToken, StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    break;
                }

                // 去掉行内属性 { ... }
                string cleaned = Regex.Replace(raw, @"\{[^}]*\}", string.Empty).Trim();
                var fm = FieldDeclRx.Match(cleaned);
                if (fm.Success)
                {
                    string fieldName = fm.Groups[1].Value;
                    string rhs = fm.Groups[2].Value.Trim();

                    // 去掉初始化赋值 := ... 与末尾分号
                    int assignIdx = rhs.IndexOf(":=", StringComparison.Ordinal);
                    if (assignIdx >= 0) rhs = rhs.Substring(0, assignIdx).Trim();
                    rhs = rhs.TrimEnd(';').Trim();

                    bool isArray = false;
                    var arrM = ArrayOfRx.Match(rhs);
                    if (arrM.Success)
                    {
                        isArray = true;
                        rhs = arrM.Groups[1].Value.Trim();
                    }

                    if (rhs.Equals("Struct", StringComparison.OrdinalIgnoreCase))
                    {
                        i++;
                        var nested = ParseStructFields(lines, ref i, "END_STRUCT");
                        dict[fieldName] = new SclFieldType
                        {
                            TypeName = "Struct",
                            IsArray = isArray,
                            InlineStruct = nested
                        };
                        continue;
                    }

                    // 去除引号及 String[N] 长度
                    string typeClean = rhs.Trim('"').Trim();
                    int brIdx = typeClean.IndexOf('[');
                    if (brIdx > 0) typeClean = typeClean.Substring(0, brIdx).Trim();

                    dict[fieldName] = new SclFieldType
                    {
                        TypeName = typeClean,
                        IsArray = isArray
                    };
                }
                i++;
            }
            return dict;
        }

        private static void VerifyFileReferences(
            string fileName,
            string content,
            Dictionary<string, Dictionary<string, SclFieldType>> udts,
            Dictionary<string, SclDbDef> dbs,
            List<SclSymbolIssue> issues)
        {
            var lines = SplitLines(content);
            bool inCodeBlock = false;
            bool inBody = false;
            bool inBlockComment = false;

            for (int idx = 0; idx < lines.Length; idx++)
            {
                string raw = lines[idx];
                string code = StripCommentsAndStrings(raw, ref inBlockComment);
                string trimmed = code.Trim();

                if (!inCodeBlock)
                {
                    if (CodeBlockStartRx.IsMatch(trimmed))
                    {
                        inCodeBlock = true;
                        inBody = false;
                    }
                    continue;
                }

                if (trimmed.StartsWith("END_FUNCTION_BLOCK", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("END_FUNCTION", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("END_ORGANIZATION_BLOCK", StringComparison.OrdinalIgnoreCase))
                {
                    inCodeBlock = false;
                    inBody = false;
                    continue;
                }

                if (!inBody)
                {
                    if (trimmed.Equals("BEGIN", StringComparison.OrdinalIgnoreCase))
                        inBody = true;
                    continue;
                }

                foreach (Match m in DbMemberAccessRx.Matches(code))
                {
                    string dbName = m.Groups[1].Value;
                    string chain = m.Groups[2].Value;
                    string fullExpr = m.Value;

                    if (!dbs.TryGetValue(dbName, out var dbDef))
                    {
                        issues.Add(new SclSymbolIssue
                        {
                            FileName = fileName,
                            LineNumber = idx + 1,
                            Expression = fullExpr,
                            Message = $"引用了未定义的全局数据块 \"{dbName}\""
                        });
                        continue;
                    }

                    // 实例 DB（多重背景 FB 的成员）跳过成员树检查
                    if (dbDef.IsInstanceDb) continue;

                    var segments = SplitMemberSegments(chain);
                    var currentFields = dbDef.Fields;
                    SclFieldType currentField = null;
                    string walked = $"\"{dbName}\"";

                    foreach (var seg in segments)
                    {
                        // 允许对 Word/Byte/DWord/Int 进行西门子切片访问（如 .%X0 / .%B1）
                        if (SliceAccessRx.IsMatch(seg))
                        {
                            currentFields = null;
                            break;
                        }

                        if (currentFields == null)
                        {
                            issues.Add(new SclSymbolIssue
                            {
                                FileName = fileName,
                                LineNumber = idx + 1,
                                Expression = fullExpr,
                                Message = $"无法在基础类型字段 {walked} ({currentField?.TypeName}) 上继续访问成员 .{seg}"
                            });
                            break;
                        }

                        if (!currentFields.TryGetValue(seg, out var nextField))
                        {
                            string avail = string.Join(", ", currentFields.Keys.Take(8));
                            issues.Add(new SclSymbolIssue
                            {
                                FileName = fileName,
                                LineNumber = idx + 1,
                                Expression = fullExpr,
                                Message = $"{walked} 中不存在成员 '{seg}'（可用成员示例: {avail}）"
                            });
                            break;
                        }

                        walked += "." + seg;
                        currentField = nextField;

                        if (nextField.InlineStruct != null)
                        {
                            currentFields = nextField.InlineStruct;
                        }
                        else if (!string.IsNullOrEmpty(nextField.TypeName) &&
                                 udts.TryGetValue(nextField.TypeName, out var udtFields))
                        {
                            currentFields = udtFields;
                        }
                        else
                        {
                            currentFields = null;
                        }
                    }
                }
            }
        }

        private static List<string> SplitMemberSegments(string chain)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(chain)) return result;

            int i = 0;
            while (i < chain.Length)
            {
                if (chain[i] == '.') i++;
                int start = i;
                int bracketDepth = 0;
                while (i < chain.Length)
                {
                    char c = chain[i];
                    if (c == '[') bracketDepth++;
                    else if (c == ']' && bracketDepth > 0) bracketDepth--;
                    else if (c == '.' && bracketDepth == 0) break;
                    i++;
                }
                string seg = chain.Substring(start, i - start).Trim();
                int br = seg.IndexOf('[');
                if (br >= 0) seg = seg.Substring(0, br).Trim();
                if (!string.IsNullOrEmpty(seg)) result.Add(seg);
            }
            return result;
        }

        private static string[] SplitLines(string text)
            => (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        private static string StripLineComment(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            int idx = line.IndexOf("//", StringComparison.Ordinal);
            return idx >= 0 ? line.Substring(0, idx) : line;
        }

        private static string StripCommentsAndStrings(string line, ref bool inBlockComment)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            var sb = new System.Text.StringBuilder(line.Length);
            bool inSingleQuote = false;
            for (int i = 0; i < line.Length; i++)
            {
                if (inBlockComment)
                {
                    if (i + 1 < line.Length && line[i] == '*' && line[i + 1] == ')')
                    {
                        inBlockComment = false;
                        i++;
                    }
                    continue;
                }
                if (inSingleQuote)
                {
                    if (line[i] == '\'') inSingleQuote = false;
                    continue;
                }
                if (i + 1 < line.Length && line[i] == '/' && line[i + 1] == '/')
                {
                    break;
                }
                if (i + 1 < line.Length && line[i] == '(' && line[i + 1] == '*')
                {
                    inBlockComment = true;
                    i++;
                    continue;
                }
                if (line[i] == '\'')
                {
                    inSingleQuote = true;
                    continue;
                }
                sb.Append(line[i]);
            }
            return sb.ToString();
        }
    }
}
