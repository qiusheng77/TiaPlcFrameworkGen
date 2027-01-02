using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace TiaPlcGen.Core.Services
{
    /// <summary>
    /// 零第三方依赖轻量级 Office OpenXML (.xlsx) 与 RFC-4180 CSV 双向读写引擎：
    /// 纯基于 .NET 4.8 原生 System.IO.Compression + System.Xml.Linq 实现，
    /// 导出的 .xlsx 可被 Microsoft Excel、WPS 及威纶通 EasyBuilder Pro 100% 原生直接打开导入！
    /// </summary>
    public static class SimpleXlsxCodec
    {
        public static void WriteWorkbook(string xlsxPath, List<KeyValuePair<string, List<List<string>>>> sheets)
        {
            if (sheets == null || sheets.Count == 0)
                throw new ArgumentException("至少需要一个工作表");

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(xlsxPath)));
            if (File.Exists(xlsxPath)) File.Delete(xlsxPath);

            using (var fs = new FileStream(xlsxPath, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "[Content_Types].xml", BuildContentTypesXml(sheets.Count));
                WriteEntry(zip, "_rels/.rels", BuildRootRelsXml());
                WriteEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheets));
                WriteEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml(sheets.Count));
                WriteEntry(zip, "xl/styles.xml", BuildMinimalStylesXml());

                for (int i = 0; i < sheets.Count; i++)
                {
                    WriteEntry(zip, $"xl/worksheets/sheet{i + 1}.xml", BuildWorksheetXml(sheets[i].Value));
                }
            }
        }

        public static List<List<string>> ReadFirstSheetRows(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException("找不到导入文件", filePath);

            if (filePath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                return ReadCsvRows(filePath);

            var rows = new List<List<string>>();
            using (var zip = ZipFile.OpenRead(filePath))
            {
                var sharedStrings = ReadSharedStrings(zip);
                var sheetEntry = zip.Entries
                    .Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();

                if (sheetEntry == null) return rows;

                return ParseWorksheetXml(sheetEntry, sharedStrings);
            }
        }

        /// <summary>
        /// 按工作表名称读取指定 Sheet（找不到或输入为 CSV 时返回 null，兼容无元数据工作表的手填 Excel）
        /// </summary>
        public static List<List<string>> ReadSheetRowsByName(string filePath, string targetSheetName)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) ||
                filePath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                return null;

            using (var zip = ZipFile.OpenRead(filePath))
            {
                var wbEntry = zip.GetEntry("xl/workbook.xml");
                var relsEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
                if (wbEntry == null || relsEntry == null) return null;

                XDocument wbDoc, relsDoc;
                using (var s = wbEntry.Open()) wbDoc = XDocument.Load(s);
                using (var s = relsEntry.Open()) relsDoc = XDocument.Load(s);

                XNamespace wbNs = wbDoc.Root?.Name.Namespace ?? XNamespace.None;
                XNamespace relAttrNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                string matchedRelId = null;
                foreach (var sh in wbDoc.Descendants(wbNs + "sheet"))
                {
                    string name = sh.Attribute("name")?.Value ?? string.Empty;
                    if (string.Equals(name, targetSheetName, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedRelId = sh.Attribute(relAttrNs + "id")?.Value;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(matchedRelId)) return null;

                XNamespace relsNs = relsDoc.Root?.Name.Namespace ?? XNamespace.None;
                string target = relsDoc.Descendants(relsNs + "Relationship")
                    .FirstOrDefault(r => string.Equals(r.Attribute("Id")?.Value, matchedRelId, StringComparison.OrdinalIgnoreCase))
                    ?.Attribute("Target")?.Value;
                if (string.IsNullOrEmpty(target)) return null;

                string entryPath = target.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)
                    ? target
                    : "xl/" + target.TrimStart('/');
                var sheetEntry = zip.GetEntry(entryPath);
                if (sheetEntry == null) return null;

                var sharedStrings = ReadSharedStrings(zip);
                return ParseWorksheetXml(sheetEntry, sharedStrings);
            }
        }

        private static List<List<string>> ParseWorksheetXml(ZipArchiveEntry sheetEntry, List<string> sharedStrings)
        {
            var rows = new List<List<string>>();
            XDocument doc;
            using (var s = sheetEntry.Open())
                doc = XDocument.Load(s);

            XNamespace ns = doc.Root?.Name.Namespace ?? XNamespace.None;
            foreach (var rowEl in doc.Descendants(ns + "row"))
            {
                var rowCells = new List<string>();
                foreach (var cellEl in rowEl.Elements(ns + "c"))
                {
                    string cellRef = cellEl.Attribute("r")?.Value ?? string.Empty;
                    int colIdx = ParseColumnIndexFromCellRef(cellRef);
                    if (colIdx < 0) colIdx = rowCells.Count;
                    while (rowCells.Count <= colIdx) rowCells.Add(string.Empty);

                    string t = cellEl.Attribute("t")?.Value ?? string.Empty;
                    string val = string.Empty;
                    if (t == "s")
                    {
                        string idxStr = cellEl.Element(ns + "v")?.Value;
                        if (int.TryParse(idxStr, out int sIdx) && sIdx >= 0 && sIdx < sharedStrings.Count)
                            val = sharedStrings[sIdx];
                    }
                    else if (t == "inlineStr")
                    {
                        val = string.Concat(cellEl.Descendants(ns + "t").Select(x => x.Value));
                    }
                    else
                    {
                        val = cellEl.Element(ns + "v")?.Value ?? string.Empty;
                    }
                    rowCells[colIdx] = val;
                }
                rows.Add(rowCells);
            }
            return rows;
        }

        public static void WriteCsv(string csvPath, List<List<string>> rows, bool emitUtf8Bom = true)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(csvPath)));
            var sb = new StringBuilder();
            foreach (var row in rows)
            {
                for (int i = 0; i < row.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(CsvEscape(row[i]));
                }
                sb.AppendLine();
            }
            File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: emitUtf8Bom));
        }

        public static List<List<string>> ReadCsvRows(string csvPath)
        {
            var rows = new List<List<string>>();
            string text = File.ReadAllText(csvPath, Encoding.UTF8);
            var curRow = new List<string>();
            var curField = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { curField.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else curField.Append(ch);
                }
                else
                {
                    if (ch == '"') inQuotes = true;
                    else if (ch == ',') { curRow.Add(curField.ToString()); curField.Clear(); }
                    else if (ch == '\r')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                        curRow.Add(curField.ToString()); curField.Clear();
                        rows.Add(curRow); curRow = new List<string>();
                    }
                    else if (ch == '\n')
                    {
                        curRow.Add(curField.ToString()); curField.Clear();
                        rows.Add(curRow); curRow = new List<string>();
                    }
                    else curField.Append(ch);
                }
            }
            if (curField.Length > 0 || curRow.Count > 0)
            {
                curRow.Add(curField.ToString());
                rows.Add(curRow);
            }
            return rows;
        }

        private static string CsvEscape(string raw)
        {
            string s = raw ?? string.Empty;
            if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var list = new List<string>();
            var entry = zip.GetEntry("xl/sharedStrings.xml");
            if (entry == null) return list;

            XDocument doc;
            using (var s = entry.Open())
                doc = XDocument.Load(s);
            XNamespace ns = doc.Root?.Name.Namespace ?? XNamespace.None;
            foreach (var si in doc.Descendants(ns + "si"))
            {
                list.Add(string.Concat(si.Descendants(ns + "t").Select(t => t.Value)));
            }
            return list;
        }

        private static int ParseColumnIndexFromCellRef(string cellRef)
        {
            if (string.IsNullOrWhiteSpace(cellRef)) return -1;
            int col = 0;
            bool anyLetter = false;
            foreach (char c in cellRef)
            {
                if (c >= 'A' && c <= 'Z') { col = col * 26 + (c - 'A' + 1); anyLetter = true; }
                else if (c >= 'a' && c <= 'z') { col = col * 26 + (c - 'a' + 1); anyLetter = true; }
                else break;
            }
            return anyLetter ? col - 1 : -1;
        }

        private static string ColumnIndexToName(int index0)
        {
            int n = index0 + 1;
            var sb = new StringBuilder();
            while (n > 0)
            {
                int rem = (n - 1) % 26;
                sb.Insert(0, (char)('A' + rem));
                n = (n - 1) / 26;
            }
            return sb.ToString();
        }

        private static void WriteEntry(ZipArchive zip, string entryName, string content)
        {
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                sw.Write(content);
        }

        private static string BuildContentTypesXml(int sheetCount)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.AppendLine("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.AppendLine("  <Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.AppendLine("  <Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.AppendLine("  <Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            sb.AppendLine("  <Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (int i = 1; i <= sheetCount; i++)
                sb.AppendLine($"  <Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            sb.AppendLine("</Types>");
            return sb.ToString();
        }

        private static string BuildRootRelsXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n" +
                   "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\r\n" +
                   "  <Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>\r\n" +
                   "</Relationships>";
        }

        private static string BuildWorkbookXml(List<KeyValuePair<string, List<List<string>>>> sheets)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.AppendLine("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            sb.AppendLine("  <sheets>");
            for (int i = 0; i < sheets.Count; i++)
            {
                string safeName = SanitizeSheetName(sheets[i].Key, i + 1);
                sb.AppendLine($"    <sheet name=\"{Esc(safeName)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
            }
            sb.AppendLine("  </sheets>");
            sb.AppendLine("</workbook>");
            return sb.ToString();
        }

        private static string BuildWorkbookRelsXml(int sheetCount)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.AppendLine("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 1; i <= sheetCount; i++)
                sb.AppendLine($"  <Relationship Id=\"rId{i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>");
            sb.AppendLine($"  <Relationship Id=\"rId{sheetCount + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
            sb.AppendLine("</Relationships>");
            return sb.ToString();
        }

        private static string BuildMinimalStylesXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n" +
                   "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">\r\n" +
                   "  <fonts count=\"2\">\r\n" +
                   "    <font><sz val=\"10\"/><name val=\"Microsoft YaHei UI\"/></font>\r\n" +
                   "    <font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Microsoft YaHei UI\"/></font>\r\n" +
                   "  </fonts>\r\n" +
                   "  <fills count=\"3\">\r\n" +
                   "    <fill><patternFill patternType=\"none\"/></fill>\r\n" +
                   "    <fill><patternFill patternType=\"gray125\"/></fill>\r\n" +
                   "    <fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF1E3A8A\"/><bgColor indexed=\"64\"/></patternFill></fill>\r\n" +
                   "  </fills>\r\n" +
                   "  <borders count=\"2\">\r\n" +
                   "    <border><left/><right/><top/><bottom/><diagonal/></border>\r\n" +
                   "    <border><left style=\"thin\"><color rgb=\"FFD1D5DB\"/></left><right style=\"thin\"><color rgb=\"FFD1D5DB\"/></right><top style=\"thin\"><color rgb=\"FFD1D5DB\"/></top><bottom style=\"thin\"><color rgb=\"FFD1D5DB\"/></bottom><diagonal/></border>\r\n" +
                   "  </borders>\r\n" +
                   "  <cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>\r\n" +
                   "  <cellXfs count=\"2\">\r\n" +
                   "    <xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\"/>\r\n" +
                   "    <xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"/>\r\n" +
                   "  </cellXfs>\r\n" +
                   "</styleSheet>";
        }

        private static string BuildWorksheetXml(List<List<string>> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.AppendLine("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            int maxCols = rows.Count > 0 ? rows.Max(r => r.Count) : 1;
            sb.AppendLine("  <cols>");
            for (int c = 1; c <= maxCols; c++)
                sb.AppendLine($"    <col min=\"{c}\" max=\"{c}\" width=\"18\" customWidth=\"1\"/>");
            sb.AppendLine("  </cols>");
            sb.AppendLine("  <sheetData>");
            for (int r = 0; r < rows.Count; r++)
            {
                int rowNum = r + 1;
                string styleIdx = r == 0 ? "1" : "0";
                sb.Append($"    <row r=\"{rowNum}\">");
                var row = rows[r];
                for (int c = 0; c < row.Count; c++)
                {
                    string cellRef = ColumnIndexToName(c) + rowNum;
                    string val = StripInvalidXmlChars(row[c] ?? string.Empty);
                    sb.Append($"<c r=\"{cellRef}\" t=\"inlineStr\" s=\"{styleIdx}\"><is><t xml:space=\"preserve\">{Esc(val)}</t></is></c>");
                }
                sb.AppendLine("</row>");
            }
            sb.AppendLine("  </sheetData>");
            sb.AppendLine("</worksheet>");
            return sb.ToString();
        }

        private static string SanitizeSheetName(string name, int idx)
        {
            string s = (name ?? $"Sheet{idx}").Trim();
            foreach (char ch in new[] { '\\', '/', '?', '*', '[', ']', ':' })
                s = s.Replace(ch, '_');
            if (s.Length > 31) s = s.Substring(0, 31);
            return string.IsNullOrWhiteSpace(s) ? $"Sheet{idx}" : s;
        }

        private static string StripInvalidXmlChars(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c == '\t' || c == '\n' || c == '\r' || (c >= 0x20 && c <= 0xD7FF) || (c >= 0xE000 && c <= 0xFFFD))
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static string Esc(string raw) => SecurityElement.Escape(raw ?? string.Empty) ?? string.Empty;
    }
}
