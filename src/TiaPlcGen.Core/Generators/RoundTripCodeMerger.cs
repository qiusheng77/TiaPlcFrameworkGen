using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TiaPlcGen.Core.Generators
{
    public enum FileWriteOutcome
    {
        Created,
        Updated,
        SmartMerged,
        PreservedSkipped,
        Unchanged
    }

    public class ExportDiffEntry
    {
        public string RelativePath { get; set; } = string.Empty;
        public FileWriteOutcome Outcome { get; set; }
        public int PreservedRegionCount { get; set; }
    }

    public class ExportDiffSummary
    {
        public List<ExportDiffEntry> Entries { get; set; } = new List<ExportDiffEntry>();
        public int CreatedCount { get; set; }
        public int UpdatedCount { get; set; }
        public int SmartMergedCount { get; set; }
        public int PreservedSkippedCount { get; set; }
        public int UnchangedCount { get; set; }
        public int TotalPreservedRegions { get; set; }

        public string BuildConciseReport()
        {
            return $"新增 {CreatedCount} 个 · 无损智能合并 {SmartMergedCount} 个（完整保留 {TotalPreservedRegions} 处用户手写代码区）· 更新 {UpdatedCount} 个 · 未变化 {UnchangedCount} 个";
        }
    }

    /// <summary>
    /// Round-Trip 受保护用户代码区无损增量合并引擎：
    /// 识别 // &lt;USER-CODE-START: RegionId&gt; ... // &lt;USER-CODE-END: RegionId&gt; 区块；
    /// 二次增删设备重生成框架时，自动刷新接口/DB/新增设备槽位，同时 100% 保留工程师手写的现场映射与工艺步序！
    /// </summary>
    public static class RoundTripCodeMerger
    {
        private static readonly Regex ProtectedRegionRegex = new Regex(
            @"(?<open>//\s*<USER-CODE-START:\s*(?<id>[A-Za-z0-9_\-]+)>\r?\n)(?<body>[\s\S]*?)(?<close>[ \t]*//\s*<USER-CODE-END:\s*\k<id>>)",
            RegexOptions.Compiled);

        public static bool HasProtectedRegions(string content)
            => !string.IsNullOrEmpty(content) && ProtectedRegionRegex.IsMatch(content);

        public static string MergeWithExisting(string existingContent, string newlyGeneratedContent, out int preservedRegionsCount)
        {
            preservedRegionsCount = 0;
            if (string.IsNullOrEmpty(existingContent) || string.IsNullOrEmpty(newlyGeneratedContent))
                return newlyGeneratedContent;

            var oldBodies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in ProtectedRegionRegex.Matches(existingContent))
            {
                string id = m.Groups["id"].Value;
                if (!oldBodies.ContainsKey(id))
                    oldBodies[id] = m.Groups["body"].Value;
            }

            if (oldBodies.Count == 0)
                return newlyGeneratedContent;

            int mergedCount = 0;
            string merged = ProtectedRegionRegex.Replace(newlyGeneratedContent, m =>
            {
                string id = m.Groups["id"].Value;
                if (oldBodies.TryGetValue(id, out string savedBody))
                {
                    mergedCount++;
                    return m.Groups["open"].Value + savedBody + m.Groups["close"].Value;
                }
                return m.Value;
            });

            preservedRegionsCount = mergedCount;
            return merged;
        }
    }
}
