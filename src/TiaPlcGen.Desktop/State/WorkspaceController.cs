using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TiaPlcGen.CommBridge;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;
using TiaPlcGen.Desktop.Rendering;
using TiaPlcGen.Desktop.Services;
using TiaPlcGen.Openness;

namespace TiaPlcGen.Desktop.State
{
    public enum ArchSelectedNodeKind
    {
        PlcRoot,
        Station,
        Actuator
    }

    public class ProgramTypeOptionVm
    {
        public string Id { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string DisplayTitle { get; set; } = "未绑定 (仅生成隔离映射信号)";
        public ActuatorTemplate Template { get; set; }
    }

    public class CategoryFilterOptionVm
    {
        public string Key { get; set; } = "__ALL__";
        public string DisplayTitle { get; set; } = "全部分类";
    }

    public class DeviceParamRowVm
    {
        public string Key { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public string UnitOrHint { get; set; } = string.Empty;
    }

    public class NodeSearchMatch
    {
        public PlcProjectConfig Plc { get; set; }
        public SubDeviceConfig Station { get; set; }
        public ActuatorConfig Actuator { get; set; }
        public string DisplayText { get; set; } = string.Empty;
    }

    public class TemplateCategoryItemVm
    {
        public string Key { get; set; } = string.Empty;
        public string DisplayLabel { get; set; } = string.Empty;
        public int Count { get; set; }
        public bool IsAllNode { get; set; }
    }

    public class UnifiedIoRowVm
    {
        public string OwnerActuatorName { get; set; } = string.Empty;
        public string IsolatedDbName { get; set; } = "DB_IO_St01";
        public IoPointConfig Point { get; set; }
        public string DirectionText => Point?.Direction.ToString() ?? "DI";
        public string SectionName => TiaFolderLayout.SectionName(Point?.Direction ?? IoDirection.DI);
        public string IsolatedSectionPath => $"{IsolatedDbName}.{SectionName}";
        public string FullAccessPath => $"\"{IsolatedDbName}\".{SectionName}.{QuickIoAllocator.SanitizeIdentifier(Point?.FieldName)}";

        public System.Windows.Media.Brush BadgeBg
        {
            get
            {
                switch (Point?.Direction)
                {
                    case IoDirection.DI: return UiBrushes.GreenBadgeBg;
                    case IoDirection.DO: return UiBrushes.BlueBadgeBg;
                    case IoDirection.AI: return UiBrushes.PurpleBadgeBg;
                    case IoDirection.AO: return UiBrushes.OrangeBadgeBg;
                    default: return UiBrushes.BorderLight;
                }
            }
        }

        public System.Windows.Media.Brush BadgeFg
        {
            get
            {
                switch (Point?.Direction)
                {
                    case IoDirection.DI: return UiBrushes.GreenText;
                    case IoDirection.DO: return UiBrushes.BlueBadgeFg;
                    case IoDirection.AI: return UiBrushes.PurpleBadgeFg;
                    case IoDirection.AO: return UiBrushes.OrangeBadgeFg;
                    default: return UiBrushes.TextDark;
                }
            }
        }
    }

    /// <summary>
    /// 桌面端唯一状态中心（WorkspaceController）：
    /// 集中管理「是否已进入工程（HasActiveProject）」、「多 PLC 方案」、「选中节点」、「外置模板库」与「持久化路径」，
    /// 所有独立视图（Welcome / Modeling / CodePreview / TemplateLibrary / Toolbox）只依赖本控制器，彼此完全解耦！
    /// </summary>
    public class WorkspaceController : IDisposable
    {
        public TemplateRepository TemplateRepo { get; }
        public UserSettings Settings { get; }
        public S1200OnlineMonitorService OnlineService { get; } = new S1200OnlineMonitorService();
        public List<InstalledTiaPortalInfo> InstalledPortals { get; private set; } = new List<InstalledTiaPortalInfo>();

        /// <summary>是否已创建或打开了工程：软件启动时默认为 false（呈现干净欢迎页，点击创建模板后才进入主工作区）</summary>
        public bool HasActiveProject => Solution != null && Solution.Plcs != null && Solution.Plcs.Count > 0;

        public PlcSolutionConfig Solution { get; private set; }
        public PlcProjectConfig CurrentPlc { get; private set; }
        public SubDeviceConfig CurrentStation { get; private set; }
        public ActuatorConfig CurrentActuator { get; private set; }
        public ArchSelectedNodeKind SelectedNodeKind { get; set; } = ArchSelectedNodeKind.PlcRoot;

        /// <summary>是否存在尚未保存的工程修改（用于标题栏 * 提示与关闭窗口防丢提醒）</summary>
        public bool HasUnsavedChanges { get; private set; }

        private readonly Stack<string> _undoStack = new Stack<string>();
        private readonly Stack<string> _redoStack = new Stack<string>();
        private const int MaxUndoSteps = 40;

        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;

        public event Action ProjectSessionChanged;
        public event Action ActivePlcChanged;
        public event Action ProjectSummaryChanged;
        public event Action TemplatesChanged;
        public event Action SettingsChanged;
        public event Action<string> StatusMessage;

        public WorkspaceController()
        {
            Settings = UserSettingsService.Load();
            string templatesDir = LocateTemplatesDirectory();
            TemplateRepo = new TemplateRepository(templatesDir);
            TemplateRepo.Reload();
            InstalledPortals = TiaEnvironmentDetector.DetectInstalledPortals();
        }

        public static string LocateTemplatesDirectory()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string cur = baseDir;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(cur); i++)
            {
                string candidate = Path.Combine(cur, "Templates");
                if (Directory.Exists(candidate))
                    return candidate;
                cur = Directory.GetParent(cur)?.FullName;
            }
            string fallback = Path.Combine(baseDir, "Templates");
            Directory.CreateDirectory(fallback);
            return fallback;
        }

        public void ReportStatus(string msg) => StatusMessage?.Invoke(msg);
        public void NotifySummaryChanged(bool markDirty = true)
        {
            if (markDirty && HasActiveProject) HasUnsavedChanges = true;
            ProjectSummaryChanged?.Invoke();
        }
        public void NotifySettingsChanged() => SettingsChanged?.Invoke();

        /// <summary>在执行结构性增删改之前记录一次轻量 JSON 快照，支持 Ctrl+Z / Ctrl+Y 多步撤销重做</summary>
        public void PushUndoSnapshot()
        {
            if (!HasActiveProject) return;
            try
            {
                string snap = JsonConvert.SerializeObject(Solution);
                if (_undoStack.Count > 0 && _undoStack.Peek() == snap) return;
                _undoStack.Push(snap);
                _redoStack.Clear();

                if (_undoStack.Count > MaxUndoSteps)
                {
                    var keep = _undoStack.Take(MaxUndoSteps).Reverse().ToList();
                    _undoStack.Clear();
                    foreach (var s in keep) _undoStack.Push(s);
                }
            }
            catch { }
        }

        public bool Undo()
        {
            if (!CanUndo || !HasActiveProject) return false;
            try
            {
                string currentSnap = JsonConvert.SerializeObject(Solution);
                string prevSnap = _undoStack.Pop();
                _redoStack.Push(currentSnap);
                RestoreSolutionFromSnapshot(prevSnap, "已撤销上一步操作 (Ctrl+Z)");
                return true;
            }
            catch { return false; }
        }

        public bool Redo()
        {
            if (!CanRedo || !HasActiveProject) return false;
            try
            {
                string currentSnap = JsonConvert.SerializeObject(Solution);
                string nextSnap = _redoStack.Pop();
                _undoStack.Push(currentSnap);
                RestoreSolutionFromSnapshot(nextSnap, "已重做操作 (Ctrl+Y)");
                return true;
            }
            catch { return false; }
        }

        private void RestoreSolutionFromSnapshot(string json, string statusMsg)
        {
            string prevPlcId = CurrentPlc?.Id;
            string prevStId = CurrentStation?.Id;
            string prevActId = CurrentActuator?.Id;

            var restored = JsonConvert.DeserializeObject<PlcSolutionConfig>(json);
            if (restored == null || restored.Plcs.Count == 0) return;

            Solution = restored;
            CurrentPlc = Solution.Plcs.FirstOrDefault(p => p.Id == prevPlcId) ?? Solution.Plcs[0];
            CurrentStation = CurrentPlc.SubDevices.FirstOrDefault(s => s.Id == prevStId) ?? CurrentPlc.SubDevices.FirstOrDefault();
            CurrentActuator = CurrentStation?.Actuators.FirstOrDefault(a => a.Id == prevActId) ?? CurrentStation?.Actuators.FirstOrDefault();
            SelectedNodeKind = CurrentActuator != null ? ArchSelectedNodeKind.Actuator
                             : (CurrentStation != null ? ArchSelectedNodeKind.Station : ArchSelectedNodeKind.PlcRoot);

            HasUnsavedChanges = true;
            ActivePlcChanged?.Invoke();
            ProjectSummaryChanged?.Invoke();
            ReportStatus(statusMsg);
        }

        /// <summary>在全部 PLC / 工位 / 设备 / 隔离信号中秒搜匹配项</summary>
        public List<NodeSearchMatch> SearchNodes(string keyword)
        {
            var matches = new List<NodeSearchMatch>();
            if (!HasActiveProject || string.IsNullOrWhiteSpace(keyword)) return matches;
            string kw = keyword.Trim();

            foreach (var plc in Solution.Plcs)
            {
                foreach (var st in plc.SubDevices)
                {
                    if ((st.Name?.IndexOf(kw, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                        (st.CodePrefix?.IndexOf(kw, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0)
                    {
                        matches.Add(new NodeSearchMatch
                        {
                            Plc = plc,
                            Station = st,
                            DisplayText = $"[工位] {plc.ProjectName} > {st.Name} ({st.CodePrefix})"
                        });
                    }

                    foreach (var act in st.Actuators)
                    {
                        bool hitAct = (act.Name?.IndexOf(kw, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0
                                   || (act.SymbolName?.IndexOf(kw, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0
                                   || (act.TemplateId?.IndexOf(kw, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0
                                   || act.DiPoints.Concat(act.DoPoints).Concat(act.AiPoints).Concat(act.AoPoints)
                                         .Any(p => (p.FieldName?.IndexOf(kw, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0
                                                || (p.Comment?.IndexOf(kw, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);
                        if (hitAct)
                        {
                            matches.Add(new NodeSearchMatch
                            {
                                Plc = plc,
                                Station = st,
                                Actuator = act,
                                DisplayText = $"[设备] {plc.ProjectName} > {st.Name} > {act.Name} ({act.SymbolName})"
                            });
                        }
                    }
                }
            }
            return matches;
        }

        public void JumpToSearchMatch(NodeSearchMatch match)
        {
            if (match == null || match.Plc == null) return;
            CurrentPlc = match.Plc;
            CurrentStation = match.Station ?? CurrentPlc.SubDevices.FirstOrDefault();
            CurrentActuator = match.Actuator;
            SelectedNodeKind = match.Actuator != null ? ArchSelectedNodeKind.Actuator
                             : (match.Station != null ? ArchSelectedNodeKind.Station : ArchSelectedNodeKind.PlcRoot);
            ActivePlcChanged?.Invoke();
            ProjectSummaryChanged?.Invoke();
            ReportStatus("已定位至：" + match.DisplayText);
        }

        public void NotifyTemplatesChanged()
        {
            TemplatesChanged?.Invoke();
        }

        /// <summary>进入某个新建或已加载的工程解决方案</summary>
        public void LoadSolution(PlcSolutionConfig solution, ArchSelectedNodeKind? preferKind = null, string statusMsg = null)
        {
            Solution = solution;
            if (Solution != null && Solution.Plcs != null && Solution.Plcs.Count > 0)
            {
                foreach (var p in Solution.Plcs)
                {
                    if (p.CommSuite == null) p.CommSuite = new PlcCommSuiteConfig();
                }
                CurrentPlc = Solution.Plcs[0];
                CurrentStation = CurrentPlc.SubDevices.FirstOrDefault();
                CurrentActuator = CurrentStation?.Actuators.FirstOrDefault();
                SelectedNodeKind = preferKind ?? (CurrentActuator != null
                    ? ArchSelectedNodeKind.Actuator
                    : (CurrentStation != null ? ArchSelectedNodeKind.Station : ArchSelectedNodeKind.PlcRoot));
            }
            else
            {
                CurrentPlc = null;
                CurrentStation = null;
                CurrentActuator = null;
                SelectedNodeKind = ArchSelectedNodeKind.PlcRoot;
            }

            _undoStack.Clear();
            _redoStack.Clear();
            HasUnsavedChanges = false;
            ProjectSessionChanged?.Invoke();
            ActivePlcChanged?.Invoke();
            ProjectSummaryChanged?.Invoke();
            if (!string.IsNullOrWhiteSpace(statusMsg)) ReportStatus(statusMsg);
        }

        /// <summary>返回干净的初始欢迎页（清空当前工程会话）</summary>
        public void CloseProjectToWelcome()
        {
            Solution = null;
            CurrentPlc = null;
            CurrentStation = null;
            CurrentActuator = null;
            SelectedNodeKind = ArchSelectedNodeKind.PlcRoot;
            ProjectSessionChanged?.Invoke();
            ProjectSummaryChanged?.Invoke();
            ReportStatus("已返回欢迎页，点击「创建工程模板」或「打开配置」即可开始");
        }

        public void SwitchActivePlc(PlcProjectConfig targetPlc, ArchSelectedNodeKind? preferKind = null)
        {
            if (targetPlc == null) return;
            CurrentPlc = targetPlc;
            CurrentStation = CurrentPlc.SubDevices.FirstOrDefault();
            CurrentActuator = CurrentStation?.Actuators.FirstOrDefault();
            SelectedNodeKind = preferKind ?? (CurrentActuator != null
                ? ArchSelectedNodeKind.Actuator
                : (CurrentStation != null ? ArchSelectedNodeKind.Station : ArchSelectedNodeKind.PlcRoot));

            ActivePlcChanged?.Invoke();
            ProjectSummaryChanged?.Invoke();
            ReportStatus($"已切换控制器: {CurrentPlc.ProjectName} ({CurrentPlc.CpuModel})");
        }

        public void SelectPlcRoot()
        {
            SelectedNodeKind = ArchSelectedNodeKind.PlcRoot;
        }

        public void SelectStation(SubDeviceConfig station)
        {
            CurrentStation = station;
            SelectedNodeKind = ArchSelectedNodeKind.Station;
        }

        public void SelectActuator(SubDeviceConfig station, ActuatorConfig actuator)
        {
            CurrentStation = station;
            CurrentActuator = actuator;
            SelectedNodeKind = ArchSelectedNodeKind.Actuator;
        }

        public void RefreshPortals()
        {
            InstalledPortals = TiaEnvironmentDetector.DetectInstalledPortals();
        }

        /// <summary>从指定 JSON 文件加载多 PLC 或旧版单 PLC 配置</summary>
        public bool TryLoadSolutionFromFile(string filePath, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                errorMessage = "找不到指定的配置文件。";
                return false;
            }

            try
            {
                string json = File.ReadAllText(filePath, Encoding.UTF8);
                var jObj = JObject.Parse(json);
                PlcSolutionConfig loaded;
                if (jObj["Plcs"] != null)
                {
                    loaded = jObj.ToObject<PlcSolutionConfig>();
                }
                else
                {
                    var single = jObj.ToObject<PlcProjectConfig>();
                    loaded = new PlcSolutionConfig
                    {
                        SolutionName = single?.ProjectName ?? "S71200_框架工程",
                        TargetTiaVersion = single?.TargetTiaVersion ?? TiaVersion.V21,
                        GenerationMode = single?.GenerationMode ?? CodeGenMode.AllScl,
                        Plcs = single != null ? new List<PlcProjectConfig> { single } : new List<PlcProjectConfig>()
                    };
                }

                if (loaded == null || loaded.Plcs.Count == 0)
                    loaded = SolutionFactory.CreateBlankTemplate();

                Settings.LastConfigFilePath = filePath;
                Settings.LastConfigDir = Path.GetDirectoryName(filePath);
                UserSettingsService.RecordRecentProject(Settings, filePath);
                UserSettingsService.Save(Settings);
                NotifySettingsChanged();

                LoadSolution(loaded, null, $"已打开工程 ({loaded.Plcs.Count} 台 PLC): {filePath}");
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        /// <summary>保存当前工程配置至指定路径并持久化记忆</summary>
        public void SaveSolutionToFile(string filePath)
        {
            if (!HasActiveProject || string.IsNullOrWhiteSpace(filePath)) return;
            File.WriteAllText(filePath, JsonConvert.SerializeObject(Solution, Formatting.Indented), new UTF8Encoding(false));
            Settings.LastConfigFilePath = filePath;
            Settings.LastConfigDir = Path.GetDirectoryName(filePath);
            UserSettingsService.RecordRecentProject(Settings, filePath);
            UserSettingsService.Save(Settings);
            HasUnsavedChanges = false;
            NotifySettingsChanged();
            ProjectSummaryChanged?.Invoke();
            ReportStatus($"配置已保存并记住路径: {filePath}");
        }

        public void Dispose()
        {
            UserSettingsService.FlushPendingSave();
            OnlineService.Dispose();
        }
    }
}
