using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Newtonsoft.Json;
using Path = System.IO.Path;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Generators.Hmi;
using TiaPlcGen.Core.Generators.Scl;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;
using TiaPlcGen.Desktop.Services;
using TiaPlcGen.Desktop.State;

namespace TiaPlcGen.Desktop.Views
{
    public class HmiStyleOption
    {
        public HmiTemplateStyle Value { get; set; }
        public string DisplayName { get; set; }
    }

    public class HmiResolutionOption
    {
        public HmiResolutionPreset Value { get; set; }
        public string DisplayName { get; set; }
    }

    /// <summary>
    /// 人机面板 (HMI) 框架与中间变量设计台：
    /// 1. 实时渲染 4 大工业风格交互式 HMI 触屏效果图（可点击切换 7 大画面、模拟操作或直连 S7-1200 在线读取 DB300）；
    /// 2. 集中管理中间变量表（DB_HMI_Bridge [DB300] / DB100 / DB150，绝不直连真实物理 %I/%Q），支持自由增删自定义中间变量；
    /// 3. 独立「生成人机面板框架」主按钮，一键输出 PLC 桥接块 + 威纶通全套导入包 + FUXA JSON + HTML5 面板 + C# WPF 源码！
    /// </summary>
    public partial class HmiStudioView : UserControl
    {
        private WorkspaceController _ws;
        private bool _suppress;
        private HmiIntermediateMap _currentMap;

        // 交互式面板仿真状态
        private bool _simAuto;
        private bool _simRunning;
        private bool _simPaused;
        private bool _simHomed;
        private bool _s7LiveMode;
        private DispatcherTimer _livePollTimer;
        private int _simTotalCount = 1280;
        private int _simOkCount = 1269;
        private int _simRecipeId = 1;
        private int _simSpeedPct = 85;
        private readonly Dictionary<string, bool> _simCylWork = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _simIoStates = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _simActiveAlarms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public HmiStudioView()
        {
            InitializeComponent();
            CmbHmiStyle.ItemsSource = Enum.GetValues(typeof(HmiTemplateStyle)).Cast<HmiTemplateStyle>()
                .Select(s => new HmiStyleOption { Value = s, DisplayName = HmiFrameworkConfig.GetStyleDisplayName(s) }).ToList();
            CmbHmiResolution.ItemsSource = new List<HmiResolutionOption>
            {
                new HmiResolutionOption { Value = HmiResolutionPreset.Res800x480, DisplayName = "800×480" },
                new HmiResolutionOption { Value = HmiResolutionPreset.Res1024x600, DisplayName = "1024×600" },
                new HmiResolutionOption { Value = HmiResolutionPreset.Res1024x768, DisplayName = "1024×768" },
                new HmiResolutionOption { Value = HmiResolutionPreset.Res1280x800, DisplayName = "1280×800" },
                new HmiResolutionOption { Value = HmiResolutionPreset.Res1920x1080, DisplayName = "1920×1080" }
            };
            _livePollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _livePollTimer.Tick += LivePollTimer_Tick;
            Unloaded += (s, e) => _livePollTimer?.Stop();
        }

        public void Initialize(WorkspaceController workspace)
        {
            _ws = workspace;
            _ws.ActivePlcChanged += () => { if (Visibility == Visibility.Visible) RefreshOnActivated(); };
        }

        public void SelectSubTab(int index)
        {
            if (index == 0) TabHmiLivePreview.IsChecked = true;
            else if (index == 1) TabHmiIntermediateMap.IsChecked = true;
            else TabHmiConfigAndCode.IsChecked = true;
        }

        public void SelectPreviewScreen(string key)
        {
            switch (key)
            {
                case "io": HmiNavIo.IsChecked = true; break;
                case "cyl": HmiNavCyl.IsChecked = true; break;
                case "axis": HmiNavAxis.IsChecked = true; break;
                case "alarm": HmiNavAlarm.IsChecked = true; break;
                case "recipe": HmiNavRecipe.IsChecked = true; break;
                case "manual": HmiNavManual.IsChecked = true; break;
                default: HmiNavHome.IsChecked = true; break;
            }
        }

        public void RefreshOnActivated()
        {
            if (_ws == null || !_ws.HasActiveProject || _ws.CurrentPlc == null) return;
            var plc = _ws.CurrentPlc;
            if (plc.HmiFramework == null) plc.HmiFramework = new HmiFrameworkConfig();
            if (string.IsNullOrWhiteSpace(plc.HmiFramework.LocalEmtpTemplatePath) &&
                !string.IsNullOrWhiteSpace(_ws.Settings.LastLocalEmtpPath) &&
                File.Exists(_ws.Settings.LastLocalEmtpPath))
            {
                plc.HmiFramework.LocalEmtpTemplatePath = _ws.Settings.LastLocalEmtpPath;
            }

            _suppress = true;
            CmbHmiPlc.ItemsSource = null;
            CmbHmiPlc.ItemsSource = _ws.Solution.Plcs;
            CmbHmiPlc.SelectedItem = plc;

            CmbHmiStyle.SelectedItem = (CmbHmiStyle.ItemsSource as List<HmiStyleOption>)?.FirstOrDefault(x => x.Value == plc.HmiFramework.TemplateStyle);
            CmbHmiResolution.SelectedItem = (CmbHmiResolution.ItemsSource as List<HmiResolutionOption>)?.FirstOrDefault(x => x.Value == plc.HmiFramework.Resolution);

            TxtHmiPanelTitle.Text = string.IsNullOrWhiteSpace(plc.HmiFramework.PanelTitle) ? $"{plc.ProjectName} 人机监控系统" : plc.HmiFramework.PanelTitle;
            TxtBridgeDbNum.Text = TiaFolderLayout.HmiBridgeDbNumber(plc).ToString();
            TxtWeintekDevName.Text = string.IsNullOrWhiteSpace(plc.HmiFramework.WeintekDeviceName) ? "S7-1200" : plc.HmiFramework.WeintekDeviceName;
            TxtLocalEmtpPath.Text = plc.HmiFramework.LocalEmtpTemplatePath ?? string.Empty;
            _suppress = false;

            RebuildIntermediateMapAndViews();
        }

        private void RebuildIntermediateMapAndViews()
        {
            if (_ws?.CurrentPlc == null) return;
            var plc = _ws.CurrentPlc;
            var cfg = plc.HmiFramework ?? (plc.HmiFramework = new HmiFrameworkConfig());
            _currentMap = HmiIntermediateMapService.BuildIntermediateMap(plc, _ws.TemplateRepo.GetTemplateDictionary());

            LblHmiIsolationSummary.Text =
                $"隔离桥接 DB_HMI_Bridge [DB{_currentMap.BridgeDbNumber}] · 中间变量 {_currentMap.AllEntries.Count} 条 · DI:{_currentMap.DiBindings.Count} DO:{_currentMap.DoBindings.Count} CY:{_currentMap.CylSlots.Count} 轴:{_currentMap.AxisSlots.Count} (零物理IO直连)";
            LblStyleDesc.Text = $"当前风格：{HmiFrameworkConfig.GetStyleDisplayName(cfg.TemplateStyle)} —— {HmiFrameworkConfig.GetStyleDescription(cfg.TemplateStyle)}";

            RenderLiveHmiBezel();
            ApplyIntermediateTagFilter();
            RefreshBridgeCodePreviewIfVisible();
        }

        // ==================== 实时工业人机面板渲染器 (所见即所得交互) ====================

        private void RenderLiveHmiBezel()
        {
            if (_ws?.CurrentPlc == null || _currentMap == null || PnlHmiScreenBody == null) return;
            var plc = _ws.CurrentPlc;
            var cfg = plc.HmiFramework;
            HmiFrameworkConfig.GetResolutionPixels(cfg.Resolution, out int rw, out int rh);

            bool isDark = cfg.TemplateStyle == HmiTemplateStyle.DarkModernScada;
            bool isCompact = cfg.TemplateStyle == HmiTemplateStyle.CompactLeanPanel;
            bool isOee = cfg.TemplateStyle == HmiTemplateStyle.MultiStationLineDashboard;

            HmiScreenSurface.Background = BrushOf(isDark ? "#0B1120" : (isOee ? "#EEF2F6" : "#F1F5F9"));
            HmiTopBar.Background = BrushOf(isDark ? "#0F172A" : (isCompact ? "#1D4ED8" : (isOee ? "#0F766E" : "#1E3A8A")));
            HmiBottomNav.Background = BrushOf(isDark ? "#CBD5E1" : "#E2E8F0");

            LblHmiPanelTitle.Text = string.IsNullOrWhiteSpace(cfg.PanelTitle) ? $"{plc.ProjectName} 人机监控系统" : cfg.PanelTitle;
            LblHmiResBadge.Text = $"{rw}×{rh} · DB{_currentMap.BridgeDbNumber}";
            LblHmiClock.Text = DateTime.Now.ToString("HH:mm:ss");

            LblHmiModePill.Text = _simAuto ? "自动模式" : "手动模式";
            BdgHmiMode.Background = BrushOf(_simAuto ? "#16A34A" : "#D97706");

            if (_simActiveAlarms.Count > 0)
            {
                LblHmiStatePill.Text = $"报警停机 ({_simActiveAlarms.Count})";
                BdgHmiState.Background = BrushOf("#DC2626");
                HmiAlarmTickerBar.Background = BrushOf("#7F1D1D");
                var first = _currentMap.AlarmCatalog.FirstOrDefault(a => _simActiveAlarms.Contains(a.AlarmCode));
                LblHmiAlarmTicker.Text = first != null
                    ? $"⚠ [{first.AlarmCode} · {first.S7AbsoluteBitAddress}] {first.Message}"
                    : "⚠ 存在活动报警，请排查后一键复位";
                LblHmiAlarmTicker.Foreground = BrushOf("#FEE2E2");
            }
            else
            {
                LblHmiStatePill.Text = _simPaused ? "暂停保持" : (_simRunning ? "自动运行中" : (_simHomed ? "已回原就绪" : "待机 (待回原)"));
                BdgHmiState.Background = BrushOf(_simRunning ? "#10B981" : (_simPaused ? "#D97706" : "#2563EB"));
                HmiAlarmTickerBar.Background = BrushOf("#14532D");
                LblHmiAlarmTicker.Text = $"✔ 当前无活动报警 · HMI 中间变量桥接 DB{_currentMap.BridgeDbNumber} 零物理 IO 直连 · 点击「256位报警」可模拟触发";
                LblHmiAlarmTicker.Foreground = BrushOf("#DCFCE7");
            }

            PnlHmiScreenBody.Children.Clear();
            Brush cardBg = BrushOf(isDark ? "#1E293B" : "#FFFFFF");
            Brush cardBorder = BrushOf(isDark ? "#334155" : "#CBD5E1");
            Brush fgPrimary = BrushOf(isDark ? "#F8FAFC" : "#0F172A");
            Brush fgMuted = BrushOf(isDark ? "#94A3B8" : "#64748B");
            Brush fgAddr = BrushOf(isDark ? "#38BDF8" : "#0284C7");

            if (HmiNavHome.IsChecked == true)
                BuildHomeScreen(plc, cardBg, cardBorder, fgPrimary, fgMuted, fgAddr, isCompact);
            else if (HmiNavManual.IsChecked == true)
                BuildStationManualScreen(plc, cardBg, cardBorder, fgPrimary, fgMuted, fgAddr);
            else if (HmiNavCyl.IsChecked == true)
                BuildCylNozzleScreen(cardBg, cardBorder, fgPrimary, fgMuted, fgAddr);
            else if (HmiNavAxis.IsChecked == true)
                BuildAxisScreen(cardBg, cardBorder, fgPrimary, fgMuted, fgAddr);
            else if (HmiNavIo.IsChecked == true)
                BuildIoMatrixScreen(cardBg, cardBorder, fgPrimary, fgMuted, fgAddr);
            else if (HmiNavAlarm.IsChecked == true)
                BuildAlarmScreen(cardBg, cardBorder, fgPrimary, fgMuted, fgAddr);
            else
                BuildRecipeMaintScreen(plc, cardBg, cardBorder, fgPrimary, fgMuted, fgAddr);
        }

        private void BuildHomeScreen(PlcProjectConfig plc, Brush cardBg, Brush cardBorder, Brush fgPrimary, Brush fgMuted, Brush fgAddr, bool isCompact)
        {
            // 1. 集中主控按键条
            var cmdPanel = new WrapPanel { Orientation = Orientation.Horizontal };
            double btnH = isCompact ? 38 : 32;
            cmdPanel.Children.Add(MakeTouchBtn("切换自动", "#2563EB", btnH, () => { _simAuto = true; SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.0.0", true); RenderLiveHmiBezel(); }));
            cmdPanel.Children.Add(MakeTouchBtn("切换手动", "#475569", btnH, () => { _simAuto = false; _simRunning = false; SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.0.1", true); RenderLiveHmiBezel(); }));
            cmdPanel.Children.Add(MakeTouchBtn("集中启动", "#16A34A", btnH, () => { if (_simActiveAlarms.Count == 0) { _simAuto = true; _simRunning = true; _simPaused = false; _simTotalCount++; _simOkCount++; SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.0.2", true); } RenderLiveHmiBezel(); }));
            cmdPanel.Children.Add(MakeTouchBtn(_simPaused ? "继续运行" : "暂停保持", "#D97706", btnH, () => { _simPaused = !_simPaused; SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.0.4", _simPaused); RenderLiveHmiBezel(); }));
            cmdPanel.Children.Add(MakeTouchBtn("集中停止", "#DC2626", btnH, () => { _simRunning = false; _simPaused = false; SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.0.3", true); RenderLiveHmiBezel(); }));
            cmdPanel.Children.Add(MakeTouchBtn("一键全线回原", "#0284C7", btnH, () => { _simHomed = true; SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.0.6", true); RenderLiveHmiBezel(); }));

            var topGrid = new DockPanel();
            var addrHint = new TextBlock { Text = $"主控桥接: DB{_currentMap.BridgeDbNumber}.Sys (0..63)", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(addrHint, Dock.Right);
            topGrid.Children.Add(addrHint);
            topGrid.Children.Add(cmdPanel);
            PnlHmiScreenBody.Children.Add(MakeCard(cardBg, cardBorder, topGrid));

            // 2. 4 个工业 KPI 统计卡
            var kpiGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 10) };
            kpiGrid.Children.Add(MakeKpiCard("累计生产总数", _simTotalCount.ToString(), $"DB{_currentMap.BridgeDbNumber}.DBD12", "#2563EB", cardBg, cardBorder, fgMuted, fgAddr));
            double yield = _simOkCount * 100.0 / Math.Max(1, _simTotalCount);
            kpiGrid.Children.Add(MakeKpiCard("良品 OK / 良率", $"{_simOkCount} ({yield:0.0}%)", $"DB{_currentMap.BridgeDbNumber}.DBD16", "#16A34A", cardBg, cardBorder, fgMuted, fgAddr));
            kpiGrid.Children.Add(MakeKpiCard("当前配方 / 全局速度", $"#{_simRecipeId} · {_simSpeedPct}%", $"DB{_currentMap.BridgeDbNumber}.DBW4 / DBW6", "#0284C7", cardBg, cardBorder, fgMuted, fgAddr));
            kpiGrid.Children.Add(MakeKpiCard("中间变量隔离总数", $"{_currentMap.AllEntries.Count} 条", $"DI:{_currentMap.DiBindings.Count} DO:{_currentMap.DoBindings.Count} CY:{_currentMap.CylSlots.Count} 轴:{_currentMap.AxisSlots.Count}", "#7C3AED", cardBg, cardBorder, fgMuted, fgAddr));
            PnlHmiScreenBody.Children.Add(kpiGrid);

            // 3. 各隔离工位运行看板卡片
            var stWrap = new System.Windows.Controls.Primitives.UniformGrid { Columns = Math.Max(1, Math.Min(3, plc.SubDevices.Count)) };
            foreach (var st in plc.SubDevices)
            {
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = $"{st.Name}  ({TiaFolderLayout.Prefix(st)})", Foreground = fgPrimary, FontWeight = FontWeights.Bold, FontSize = 13.5 });
                sp.Children.Add(new TextBlock
                {
                    Text = $"设备 {st.Actuators.Count} 台 · 回原: {(_simHomed ? "✔ 已完成" : "⏳ 待回原")} · 状态: {(_simRunning ? "自动循环中" : "就绪")}",
                    Foreground = fgMuted, FontSize = 11.5, Margin = new Thickness(0, 4, 0, 4)
                });
                sp.Children.Add(new TextBlock
                {
                    Text = $"隔离源: {TiaFolderLayout.IoDbName(st)} / {TiaFolderLayout.HmiDbName(st)} → DB{_currentMap.BridgeDbNumber}",
                    Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 10.8
                });
                var card = MakeCard(cardBg, cardBorder, sp);
                card.Margin = new Thickness(0, 0, 8, 8);
                stWrap.Children.Add(card);
            }
            PnlHmiScreenBody.Children.Add(stWrap);
        }

        private void BuildStationManualScreen(PlcProjectConfig plc, Brush cardBg, Brush cardBorder, Brush fgPrimary, Brush fgMuted, Brush fgAddr)
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (var st in plc.SubDevices)
            {
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = $"{st.Name} ({TiaFolderLayout.Prefix(st)}) · 工站单动与防撞互锁", Foreground = fgPrimary, FontWeight = FontWeights.Bold, FontSize = 13.5 });
                sp.Children.Add(new TextBlock
                {
                    Text = $"隔离资源: {TiaFolderLayout.IoDbName(st)} | {TiaFolderLayout.InterlockFcName(st)} | {TiaFolderLayout.HomingFbName(st)}",
                    Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 10.8, Margin = new Thickness(0, 4, 0, 8)
                });
                var btns = new WrapPanel();
                btns.Children.Add(MakeTouchBtn("本工位一键回原", "#2563EB", 30, () => { _simHomed = true; RenderLiveHmiBezel(); }));
                btns.Children.Add(MakeTouchBtn("气缸调试", "#0F766E", 30, () => HmiNavCyl.IsChecked = true));
                btns.Children.Add(MakeTouchBtn("马达/伺服", "#475569", 30, () => HmiNavAxis.IsChecked = true));
                sp.Children.Add(btns);
                var c = MakeCard(cardBg, cardBorder, sp);
                c.Margin = new Thickness(0, 0, 8, 8);
                grid.Children.Add(c);
            }
            PnlHmiScreenBody.Children.Add(grid);
        }

        private void BuildCylNozzleScreen(Brush cardBg, Brush cardBorder, Brush fgPrimary, Brush fgMuted, Brush fgAddr)
        {
            var all = _currentMap.CylSlots.Concat(_currentMap.NozzleSlots).ToList();
            if (all.Count == 0)
            {
                PnlHmiScreenBody.Children.Add(MakeCard(cardBg, cardBorder, new TextBlock { Text = "当前 PLC 尚未配置气缸或真空吸嘴设备（在「架构与隔离 IO」中添加气缸/吸嘴后自动分配 CY01..CY50 / NZ01..NZ20 固定槽位）", Foreground = fgMuted, FontSize = 12.5 }));
                return;
            }
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (var slot in all)
            {
                bool atWork = _simCylWork.TryGetValue(slot.SlotCode, out bool w) && w;
                var sp = new StackPanel();
                var header = new DockPanel();
                var addrTxt = new TextBlock { Text = $"DB{_currentMap.BridgeDbNumber}.DBB{slot.BaseByteOffset}", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11 };
                DockPanel.SetDock(addrTxt, Dock.Right);
                header.Children.Add(addrTxt);
                header.Children.Add(new TextBlock { Text = $"{slot.SlotCode} · {slot.Station.Name}-{slot.Actuator.Name}", Foreground = fgPrimary, FontWeight = FontWeights.Bold, FontSize = 13 });
                sp.Children.Add(header);

                var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 8) };
                statusRow.Children.Add(MakeLamp(!atWork, slot.IsNozzle ? "释放" : "原位到位", fgMuted));
                statusRow.Children.Add(MakeLamp(atWork, slot.IsNozzle ? "真空吸附" : "动位到位", fgMuted));
                statusRow.Children.Add(new TextBlock { Text = $"  源: {slot.HmiDbPath}", Foreground = fgMuted, FontFamily = new FontFamily("Consolas"), FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(statusRow);

                var btns = new StackPanel { Orientation = Orientation.Horizontal };
                string capturedCode = slot.SlotCode;
                int capturedOff = slot.BaseByteOffset;
                btns.Children.Add(MakeTouchBtn(slot.IsNozzle ? "吸气 ON" : "伸出 / 动位", "#2563EB", 29, () =>
                {
                    _simCylWork[capturedCode] = true;
                    SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.{capturedOff}.0", true);
                    RenderLiveHmiBezel();
                }));
                btns.Children.Add(MakeTouchBtn(slot.IsNozzle ? "破真空吹气" : "缩回 / 原位", "#475569", 29, () =>
                {
                    _simCylWork[capturedCode] = false;
                    SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.{capturedOff}.1", true);
                    RenderLiveHmiBezel();
                }));
                sp.Children.Add(btns);

                var c = MakeCard(cardBg, cardBorder, sp);
                c.Margin = new Thickness(0, 0, 8, 8);
                grid.Children.Add(c);
            }
            PnlHmiScreenBody.Children.Add(grid);
        }

        private void BuildAxisScreen(Brush cardBg, Brush cardBorder, Brush fgPrimary, Brush fgMuted, Brush fgAddr)
        {
            if (_currentMap.AxisSlots.Count == 0)
            {
                PnlHmiScreenBody.Children.Add(MakeCard(cardBg, cardBorder, new TextBlock { Text = "当前 PLC 尚未配置电机、变频器或伺服轴（添加后自动分配 M01..M32 固定步距 40B 槽位与 10 点位教导标签）", Foreground = fgMuted, FontSize = 12.5 }));
                return;
            }
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (var ax in _currentMap.AxisSlots)
            {
                var sp = new StackPanel();
                var header = new DockPanel();
                var addrTxt = new TextBlock { Text = $"DB{_currentMap.BridgeDbNumber}.DBB{ax.BaseByteOffset} (40B)", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11 };
                DockPanel.SetDock(addrTxt, Dock.Right);
                header.Children.Add(addrTxt);
                header.Children.Add(new TextBlock { Text = $"{ax.SlotCode} · {ax.Station.Name}-{ax.Actuator.Name}", Foreground = fgPrimary, FontWeight = FontWeights.Bold, FontSize = 13 });
                sp.Children.Add(header);

                sp.Children.Add(new TextBlock
                {
                    Text = $"类型: {(ax.IsServoOrMotion ? "伺服/运动报文轴 (含10点位教导 M..P1..P10)" : "通用电机/变频器")} · 源: {ax.HmiDbPath}",
                    Foreground = fgMuted, FontSize = 11, Margin = new Thickness(0, 4, 0, 8)
                });
                var btns = new WrapPanel();
                int off = ax.BaseByteOffset;
                btns.Children.Add(MakeTouchBtn("使能", "#16A34A", 28, () => SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.{off}.0", true)));
                btns.Children.Add(MakeTouchBtn("找原点", "#2563EB", 28, () => SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.{off}.1", true)));
                btns.Children.Add(MakeTouchBtn("JOG +", "#475569", 28, () => SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.{off}.2", true)));
                btns.Children.Add(MakeTouchBtn("JOG -", "#475569", 28, () => SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.{off}.3", true)));
                btns.Children.Add(MakeTouchBtn("停止", "#DC2626", 28, () => SendS7BitIfLive($"DB{_currentMap.BridgeDbNumber}.{off}.5", true)));
                sp.Children.Add(btns);

                var c = MakeCard(cardBg, cardBorder, sp);
                c.Margin = new Thickness(0, 0, 8, 8);
                grid.Children.Add(c);
            }
            PnlHmiScreenBody.Children.Add(grid);
        }

        private void BuildIoMatrixScreen(Brush cardBg, Brush cardBorder, Brush fgPrimary, Brush fgMuted, Brush fgAddr)
        {
            void AddMatrixSection(string title, List<HmiIoMonitorBinding> list)
            {
                var sec = new StackPanel();
                sec.Children.Add(new TextBlock { Text = $"{title}（全部绑定 DB{_currentMap.BridgeDbNumber}.IoMonitor 中间位，绝不直读物理 %I/%Q · 点击可仿真点亮）", Foreground = fgPrimary, FontWeight = FontWeights.Bold, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 8) });
                var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
                foreach (var item in list.Take(24))
                {
                    bool isOn = _simIoStates.TryGetValue(item.SlotCode, out bool v) && v;
                    var cellSp = new StackPanel();
                    var line1 = new StackPanel { Orientation = Orientation.Horizontal };
                    line1.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = BrushOf(isOn ? "#22C55E" : "#94A3B8"), Margin = new Thickness(0, 0, 6, 0) });
                    line1.Children.Add(new TextBlock { Text = $"{item.SlotCode} ", Foreground = fgPrimary, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Consolas"), FontSize = 11.5 });
                    line1.Children.Add(new TextBlock { Text = item.S7Address, Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 10.5 });
                    cellSp.Children.Add(line1);
                    cellSp.Children.Add(new TextBlock { Text = item.Point.Comment, Foreground = fgMuted, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
                    cellSp.Children.Add(new TextBlock { Text = "← " + item.IsolatedDbPath, Foreground = fgMuted, FontFamily = new FontFamily("Consolas"), FontSize = 9.8, TextTrimming = TextTrimming.CharacterEllipsis });

                    var cell = new Border
                    {
                        Background = cardBg, BorderBrush = BrushOf(isOn ? "#22C55E" : "#CBD5E1"), BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 6, 6),
                        Cursor = Cursors.Hand, Child = cellSp, ToolTip = $"中间地址: {item.S7Address} (威纶通 {item.WeintekAddress})\nPLC 隔离源: {item.IsolatedDbPath}"
                    };
                    string key = item.SlotCode;
                    cell.MouseLeftButtonUp += (s, e) => { _simIoStates[key] = !isOn; RenderLiveHmiBezel(); };
                    grid.Children.Add(cell);
                }
                sec.Children.Add(grid);
                PnlHmiScreenBody.Children.Add(MakeCard(cardBg, cardBorder, sec));
            }

            AddMatrixSection($"输入信号监控矩阵 DI ({_currentMap.DiBindings.Count})", _currentMap.DiBindings);
            AddMatrixSection($"输出信号监控矩阵 DO ({_currentMap.DoBindings.Count})", _currentMap.DoBindings);
        }

        private void BuildAlarmScreen(Brush cardBg, Brush cardBorder, Brush fgPrimary, Brush fgMuted, Brush fgAddr)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"256 位精细离散报警诊断（固定 DB{_currentMap.CentralDbNumber}.DBW10..40 · 点击任意条可模拟触发/消除报警）", Foreground = fgPrimary, FontWeight = FontWeights.Bold, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 8) });
            foreach (var alm in _currentMap.AlarmCatalog.Take(20))
            {
                bool active = _simActiveAlarms.Contains(alm.AlarmCode);
                var row = new Border
                {
                    Background = active ? BrushOf("#FEE2E2") : cardBg,
                    BorderBrush = active ? BrushOf("#EF4444") : cardBorder,
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 5), Cursor = Cursors.Hand
                };
                var dp = new DockPanel();
                var addr = new TextBlock { Text = alm.S7AbsoluteBitAddress, Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(addr, Dock.Right);
                dp.Children.Add(addr);
                dp.Children.Add(new TextBlock
                {
                    Text = $"{(active ? "🔴 [触发中]" : "⚪ [正常]")}  {alm.AlarmCode}  |  {alm.Message}",
                    Foreground = active ? BrushOf("#991B1B") : fgPrimary, FontSize = 11.8, TextTrimming = TextTrimming.CharacterEllipsis
                });
                row.Child = dp;
                string code = alm.AlarmCode;
                row.MouseLeftButtonUp += (s, e) =>
                {
                    if (_simActiveAlarms.Contains(code)) _simActiveAlarms.Remove(code);
                    else _simActiveAlarms.Add(code);
                    RenderLiveHmiBezel();
                };
                sp.Children.Add(row);
            }
            PnlHmiScreenBody.Children.Add(MakeCard(cardBg, cardBorder, sp));
        }

        private void BuildRecipeMaintScreen(PlcProjectConfig plc, Brush cardBg, Brush cardBorder, Brush fgPrimary, Brush fgMuted, Brush fgAddr)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"断电保持配方参数 (DB_Param_Retain [DB{_currentMap.RetainDbNumber}] ↔ DB{_currentMap.BridgeDbNumber}.Sys)", Foreground = fgPrimary, FontWeight = FontWeights.Bold, FontSize = 13, Margin = new Thickness(0, 0, 0, 8) });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(MakeTouchBtn($"配方号 - ({_simRecipeId})", "#475569", 30, () => { _simRecipeId = Math.Max(1, _simRecipeId - 1); RenderLiveHmiBezel(); }));
            row.Children.Add(MakeTouchBtn($"配方号 + ({_simRecipeId})", "#2563EB", 30, () => { _simRecipeId = Math.Min(16, _simRecipeId + 1); RenderLiveHmiBezel(); }));
            row.Children.Add(MakeTouchBtn($"全局速度 -10% ({_simSpeedPct}%)", "#475569", 30, () => { _simSpeedPct = Math.Max(10, _simSpeedPct - 10); RenderLiveHmiBezel(); }));
            row.Children.Add(MakeTouchBtn($"全局速度 +10% ({_simSpeedPct}%)", "#16A34A", 30, () => { _simSpeedPct = Math.Min(100, _simSpeedPct + 10); RenderLiveHmiBezel(); }));
            sp.Children.Add(row);
            sp.Children.Add(new TextBlock { Text = "设备保养点检提示（融合行业 HMI 维护页标准）：气缸润滑检查 · 伺服丝杆保养 · 线路点检 · 防锈清洁 · 权限分级", Foreground = fgMuted, FontSize = 11.5 });
            PnlHmiScreenBody.Children.Add(MakeCard(cardBg, cardBorder, sp));
        }

        // ==================== 中间变量筛选与自定义增删 ====================

        private void ApplyIntermediateTagFilter()
        {
            if (_currentMap == null || GridIntermediateTags == null) return;
            IEnumerable<HmiIntermediateTagEntry> q = _currentMap.AllEntries;
            if (TagFilterSys.IsChecked == true) q = q.Where(x => x.Group == "系统总控" || x.Group == "保持配方");
            else if (TagFilterIo.IsChecked == true) q = q.Where(x => x.Group.StartsWith("IO监控"));
            else if (TagFilterCyl.IsChecked == true) q = q.Where(x => x.Group.Contains("气缸") || x.Group.Contains("吸嘴"));
            else if (TagFilterAxis.IsChecked == true) q = q.Where(x => x.Group.Contains("马达"));
            else if (TagFilterAlarm.IsChecked == true) q = q.Where(x => x.Group == "精细报警");
            else if (TagFilterCustom.IsChecked == true) q = q.Where(x => x.Group == "自定义中间变量");
            GridIntermediateTags.ItemsSource = q.ToList();
        }

        private void TagFilter_Checked(object sender, RoutedEventArgs e) => ApplyIntermediateTagFilter();

        private void BtnAddCustomTag_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            var cfg = _ws.CurrentPlc.HmiFramework ?? (_ws.CurrentPlc.HmiFramework = new HmiFrameworkConfig());
            string name = SimpleInputDialog.Show(Window.GetWindow(this), "新增自定义中间变量", "请输入中间变量名称（例如 HMI_LightCurtainBypass，将自动映射至 DB300.Custom）：", $"HMI_CustomVar{cfg.CustomIntermediateTags.Count + 1:D2}");
            if (string.IsNullOrWhiteSpace(name)) return;
            string dtype = SimpleInputDialog.Show(Window.GetWindow(this), "数据类型", "请输入数据类型（Bool / Int / Real）：", "Bool");
            if (string.IsNullOrWhiteSpace(dtype)) dtype = "Bool";
            string comment = SimpleInputDialog.Show(Window.GetWindow(this), "中文说明", "请输入该中间变量的用途说明：", "自定义人机交互中间变量");

            _ws.PushUndoSnapshot();
            cfg.CustomIntermediateTags.Add(new HmiCustomIntermediateTag
            {
                Name = QuickIoAllocator.SanitizeIdentifier(name),
                DataType = dtype.Trim(),
                Comment = string.IsNullOrWhiteSpace(comment) ? name : comment.Trim()
            });
            _ws.NotifySummaryChanged();
            RebuildIntermediateMapAndViews();
            TagFilterCustom.IsChecked = true;
            _ws.ReportStatus($"已新增自定义中间变量 [{name}]（自动分配至 DB{TiaFolderLayout.HmiBridgeDbNumber(_ws.CurrentPlc)}.Custom）");
        }

        private void BtnDeleteCustomTag_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc?.HmiFramework == null) return;
            if (!(GridIntermediateTags.SelectedItem is HmiIntermediateTagEntry sel) || sel.Group != "自定义中间变量")
            {
                MessageBox.Show(Window.GetWindow(this), "请先在表格中选中一条「自定义中间变量」行再删除。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _ws.PushUndoSnapshot();
            _ws.CurrentPlc.HmiFramework.CustomIntermediateTags.RemoveAll(t =>
                string.Equals(QuickIoAllocator.SanitizeIdentifier(t.Name), sel.TagName, StringComparison.OrdinalIgnoreCase));
            _ws.NotifySummaryChanged();
            RebuildIntermediateMapAndViews();
        }

        private void BtnExportIntermediateXlsx_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null || _currentMap == null) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "导出 HMI 中间变量与 IO 隔离映射总表 (.xlsx)",
                FileName = $"{TiaFolderLayout.SafeFolder(_ws.CurrentPlc.ProjectName)}_中间变量与IO隔离映射总表.xlsx",
                Filter = "Excel 工作簿 (*.xlsx)|*.xlsx"
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            HmiIntermediateMapService.ExportIntermediateMapWorkbook(_ws.CurrentPlc, _currentMap, dlg.FileName);
            MessageBox.Show(Window.GetWindow(this), $"已导出 {_currentMap.AllEntries.Count} 条中间变量映射记录至：\n{dlg.FileName}", "导出成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ==================== 专属主按钮：「生成人机面板框架」+ HTML5 预览 + EBPro 启动 ====================

        public void TriggerGenerateHmiFramework() => BtnGenerateHmiFramework_Click(this, new RoutedEventArgs());

        private void BtnGenerateHmiFramework_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            var plc = _ws.CurrentPlc;
            QuickIoAllocator.NormalizeModuleSignalNames(plc, overwriteAllNames: false);

            string baseDir = _ws.Settings.LastHmiExportDir;
            if (string.IsNullOrWhiteSpace(baseDir) || !Directory.Exists(baseDir))
            {
                baseDir = UserSettingsService.PickFolder($"选择 [{plc.ProjectName}] 人机面板框架全套输出目录（将自动记住）", _ws.Settings.LastExportBundleDir);
                if (string.IsNullOrWhiteSpace(baseDir)) return;
                _ws.Settings.LastHmiExportDir = baseDir;
                UserSettingsService.Save(_ws.Settings);
                _ws.NotifySettingsChanged();
            }

            string outDir = Path.Combine(baseDir, $"HMI_Program_{TiaFolderLayout.SafeFolder(plc.ProjectName)}_{plc.HmiFramework.TemplateStyle}");
            var res = HmiFrameworkBundleService.ExportHmiFrameworkBundle(plc, _ws.TemplateRepo.GetTemplateDictionary(), outDir);
            _ws.ReportStatus($"已独立生成 [{plc.ProjectName}] 人机面板程序与全套框架（{res.IntermediateTagCount} 条中间变量）至 {outDir}");

            string emtpNote = !string.IsNullOrEmpty(res.Weintek.CopiedEmtpPath)
                ? $"\n• 已随包拷贝本地母版：{Path.GetFileName(res.Weintek.CopiedEmtpPath)}"
                : string.Empty;
            string exeNote = res.HasExecutableRuntime
                ? $"• 01_可直接运行_工控触屏程序：已打包 TiaPlcGen.HmiRuntime.exe + hmi_project.json（双击零配置即用！）\n"
                : $"• 01_可直接运行_工控触屏程序：已生成 hmi_project.json（请确认已编译 TiaPlcGen.HmiRuntime.exe）\n";

            var choice = MessageBox.Show(Window.GetWindow(this),
                $"独立人机面板程序包已生成完成（与博途 PLC 生成解耦，全量走 DB{TiaFolderLayout.HmiBridgeDbNumber(plc)} 中间变量隔离）！\n\n" +
                exeNote +
                $"• 02_威纶通_EasyBuilderPro导入包：{res.Weintek.TagCount} 个地址标签 + {res.Weintek.LabelCount} 个文字标签 + {res.Weintek.AlarmCount} 条 26 列原生报警 + 宏指令{emtpNote}\n" +
                $"• 03_PLC桥接块与中间变量总表：DB_HMI_Bridge [DB{TiaFolderLayout.HmiBridgeDbNumber(plc)}] + FC_HMI_BridgeSync + {res.IntermediateTagCount} 条映射表\n" +
                $"• 04_扩展Web与FUXA导出：单文件 HTML5 触屏 + FUXA JSON + C# 源码参考\n\n" +
                $"输出目录:\n{outDir}\n\n" +
                (res.HasExecutableRuntime ? "点击「是」立即试运行独立工控触屏 (.exe)，点击「否」打开输出文件夹。" : "是否立即打开输出文件夹？"),
                "人机面板程序生成成功",
                res.HasExecutableRuntime ? MessageBoxButton.YesNoCancel : MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (res.HasExecutableRuntime)
            {
                if (choice == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(res.RuntimeExePath, $"\"{res.RuntimeManifestPath}\"")
                    {
                        WorkingDirectory = res.RuntimeAppDir,
                        UseShellExecute = true
                    });
                }
                else if (choice == MessageBoxResult.No)
                {
                    Process.Start("explorer.exe", outDir);
                }
            }
            else if (choice == MessageBoxResult.Yes)
            {
                Process.Start("explorer.exe", outDir);
            }
        }

        private void BtnLaunchStandaloneHmi_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            string runtimeSrc = HmiFrameworkBundleService.LocateRuntimeSourceDirectory();
            string exePath = string.IsNullOrEmpty(runtimeSrc) ? string.Empty : Path.Combine(runtimeSrc, "TiaPlcGen.HmiRuntime.exe");
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                MessageBox.Show(Window.GetWindow(this), "未找到已编译的 TiaPlcGen.HmiRuntime.exe，请先生成完整工程包或重新编译解决方案。", "未检测到独立触屏程序", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var model = HmiRuntimeProjectBuilder.Build(_ws.CurrentPlc, _ws.TemplateRepo.GetTemplateDictionary(), _currentMap);
            string tempJson = Path.Combine(Path.GetTempPath(), $"TiaStudio_HmiPreview_{TiaFolderLayout.SafeFolder(_ws.CurrentPlc.ProjectName)}.json");
            File.WriteAllText(tempJson, JsonConvert.SerializeObject(model, Formatting.Indented), new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo(exePath, $"\"{tempJson}\"")
            {
                WorkingDirectory = runtimeSrc,
                UseShellExecute = true
            });
            _ws.ReportStatus($"已启动独立可运行工控触屏程序：{Path.GetFileName(exePath)}");
        }

        private void BtnOpenHtml5Preview_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            string htmlPath = Path.Combine(Path.GetTempPath(), $"TiaStudio_HMI_{TiaFolderLayout.SafeFolder(_ws.CurrentPlc.ProjectName)}.html");
            string html = Html5HmiPanelGenerator.GenerateStandaloneHtml5Panel(_ws.CurrentPlc, _ws.TemplateRepo.GetTemplateDictionary());
            File.WriteAllText(htmlPath, html, new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo(htmlPath) { UseShellExecute = true });
            _ws.ReportStatus($"已在浏览器打开交互式 HTML5 触屏面板：{htmlPath}");
        }

        private void BtnLaunchEbPro_Click(object sender, RoutedEventArgs e)
        {
            string[] candidates =
            {
                @"C:\software\EBPro\EB\EasyBuilder Pro.exe",
                @"C:\EBpro\EasyBuilder Pro.exe",
                @"C:\Program Files (x86)\EBpro\EasyBuilder Pro.exe",
                @"D:\EBpro\EasyBuilder Pro.exe"
            };
            string ebExe = candidates.FirstOrDefault(File.Exists);
            if (string.IsNullOrEmpty(ebExe))
            {
                MessageBox.Show(Window.GetWindow(this), "未在常见路径检测到 EasyBuilder Pro.exe，请先手动打开威纶通软件并导入 01_Weintek_EBPro 中的文件。", "未检测到本机 EBPro", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string emtp = _ws?.CurrentPlc?.HmiFramework?.LocalEmtpTemplatePath;
            if (!string.IsNullOrWhiteSpace(emtp) && File.Exists(emtp))
                Process.Start(ebExe, $"\"{emtp}\"");
            else
                Process.Start(ebExe);
        }

        // ==================== 配置项 & 代码预览 & S7 实时切换 ====================

        private void HmiSubNav_Checked(object sender, RoutedEventArgs e)
        {
            if (SubPanelLivePreview == null) return;
            SubPanelLivePreview.Visibility = TabHmiLivePreview.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SubPanelIntermediateMap.Visibility = TabHmiIntermediateMap.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SubPanelConfigAndCode.Visibility = TabHmiConfigAndCode.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            RefreshBridgeCodePreviewIfVisible();
        }

        private void HmiScreenNav_Checked(object sender, RoutedEventArgs e) => RenderLiveHmiBezel();
        private void HmiCmdResetAll_Click(object sender, RoutedEventArgs e) { _simActiveAlarms.Clear(); SendS7BitIfLive($"DB{_currentMap?.BridgeDbNumber ?? 300}.0.5", true); RenderLiveHmiBezel(); }

        private void CmbHmiPlc_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress || _ws == null) return;
            if (CmbHmiPlc.SelectedItem is PlcProjectConfig p && p != _ws.CurrentPlc)
            {
                _ws.SwitchActivePlc(p);
                RefreshOnActivated();
            }
        }

        private void CmbHmiStyle_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress || _ws?.CurrentPlc == null) return;
            if (CmbHmiStyle.SelectedItem is HmiStyleOption opt)
            {
                _ws.CurrentPlc.HmiFramework.TemplateStyle = opt.Value;
                _ws.NotifySummaryChanged();
                RebuildIntermediateMapAndViews();
            }
        }

        private void CmbHmiResolution_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress || _ws?.CurrentPlc == null) return;
            if (CmbHmiResolution.SelectedItem is HmiResolutionOption opt)
            {
                _ws.CurrentPlc.HmiFramework.Resolution = opt.Value;
                _ws.NotifySummaryChanged();
                RebuildIntermediateMapAndViews();
            }
        }

        private void HmiConfigField_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppress || _ws?.CurrentPlc == null) return;
            var cfg = _ws.CurrentPlc.HmiFramework;
            cfg.PanelTitle = TxtHmiPanelTitle.Text.Trim();
            cfg.WeintekDeviceName = TxtWeintekDevName.Text.Trim();
            if (int.TryParse(TxtBridgeDbNum.Text.Trim(), out int db) && db >= 100) cfg.BridgeDbNumber = db;
            RebuildIntermediateMapAndViews();
        }

        private void BtnBrowseLocalEmtp_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择本机威纶通母版工程文件 (.emtp / .cmtp)",
                Filter = "威纶通工程母版 (*.emtp;*.cmtp)|*.emtp;*.cmtp|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            _ws.CurrentPlc.HmiFramework.LocalEmtpTemplatePath = dlg.FileName;
            _ws.Settings.LastLocalEmtpPath = dlg.FileName;
            UserSettingsService.Save(_ws.Settings);
            TxtLocalEmtpPath.Text = dlg.FileName;
            _ws.ReportStatus($"已挂载本地威纶通母版：{Path.GetFileName(dlg.FileName)}（导出时自动随包拷贝）");
        }

        private void BtnClearLocalEmtp_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            _ws.CurrentPlc.HmiFramework.LocalEmtpTemplatePath = string.Empty;
            TxtLocalEmtpPath.Text = string.Empty;
        }

        private void HmiCodePreviewTab_Checked(object sender, RoutedEventArgs e) => RefreshBridgeCodePreviewIfVisible();

        private void RefreshBridgeCodePreviewIfVisible()
        {
            if (SubPanelConfigAndCode?.Visibility != Visibility.Visible || _ws?.CurrentPlc == null || _currentMap == null) return;
            var plc = _ws.CurrentPlc;
            var tpls = _ws.TemplateRepo.GetTemplateDictionary();
            if (CodeTabWeintekMacro.IsChecked == true)
                TxtHmiCodePreview.Text = WeintekHmiExporter.BuildWeintekMacroScript(plc, plc.HmiFramework.WeintekDeviceName ?? "S7-1200", _currentMap.BridgeDbNumber, _currentMap);
            else if (CodeTabFuxaJson.IsChecked == true)
                TxtHmiCodePreview.Text = FuxaHmiProjectGenerator.GenerateFuxaProjectJson(plc, tpls);
            else
                TxtHmiCodePreview.Text = SclHmiBridgeGenerator.BuildHmiBridgeScl(plc, tpls);
        }

        private void BtnToggleS7Live_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            if (!_s7LiveMode)
            {
                var res = _ws.OnlineService.ConnectS1200(_ws.CurrentPlc.PlcIpAddress);
                if (!res.IsSuccess)
                {
                    MessageBox.Show(Window.GetWindow(this), $"连接 S7-1200 ({_ws.CurrentPlc.PlcIpAddress}) 失败，将继续保持离线交互仿真模式：\n{res.Message}", "在线实操提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                _s7LiveMode = true;
                _livePollTimer.Start();
                LblSimModeStatus.Text = $"● 已直连 S7-1200 ({_ws.CurrentPlc.PlcIpAddress}) · 250ms 实时轮询 DB{_currentMap?.BridgeDbNumber ?? 300}";
                LblSimModeStatus.Foreground = BrushOf("#15803D");
                BdgSimMode.Background = BrushOf("#DCFCE7");
                BtnToggleS7Live.Content = "切回离线仿真模式";
            }
            else
            {
                _livePollTimer.Stop();
                _ws.OnlineService.Disconnect();
                _s7LiveMode = false;
                LblSimModeStatus.Text = "● 离线交互仿真模式（可点击下方按钮体验画面联动）";
                LblSimModeStatus.Foreground = BrushOf("#1D4ED8");
                BdgSimMode.Background = BrushOf("#EFF6FF");
                BtnToggleS7Live.Content = "切换直连 S7-1200 实操";
            }
        }

        private void LivePollTimer_Tick(object sender, EventArgs e)
        {
            if (!_s7LiveMode || _ws == null || _currentMap == null || Visibility != Visibility.Visible) return;
            int dbB = _currentMap.BridgeDbNumber;
            int dbC = _currentMap.CentralDbNumber;

            var rHead = _ws.OnlineService.ReadRawBytes($"DB{dbB}.0", 128);
            if (!rHead.IsSuccess || rHead.Content == null || rHead.Content.Length < 128)
            {
                LblSimModeStatus.Text = $"● S7 轮询中断 ({_ws.CurrentPlc?.PlcIpAddress}): {rHead.Message}";
                LblSimModeStatus.Foreground = BrushOf("#DC2626");
                BdgSimMode.Background = BrushOf("#FEE2E2");
                return;
            }

            byte[] b = rHead.Content;
            _simPaused = (b[0] & (1 << 4)) != 0;
            _simAuto = (b[1] & (1 << 0)) != 0;
            _simHomed = (b[1] & (1 << 3)) != 0;
            _simRunning = (b[1] & (1 << 5)) != 0;
            _simRecipeId = (short)((b[4] << 8) | b[5]);
            _simSpeedPct = (short)((b[6] << 8) | b[7]);
            _simTotalCount = (b[12] << 24) | (b[13] << 16) | (b[14] << 8) | b[15];
            _simOkCount = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];

            foreach (var di in _currentMap.DiBindings)
                _simIoStates[di.SlotCode] = (b[64 + di.SlotIndex / 8] & (1 << (di.SlotIndex % 8))) != 0;
            foreach (var dq in _currentMap.DoBindings)
                _simIoStates[dq.SlotCode] = (b[96 + dq.SlotIndex / 8] & (1 << (dq.SlotIndex % 8))) != 0;

            var rAlm = _ws.OnlineService.ReadRawBytes($"DB{dbC}.{AlarmCatalogService.AlarmWordsStartByteOffset}", 32);
            if (rAlm.IsSuccess && rAlm.Content != null && rAlm.Content.Length >= 32)
            {
                _simActiveAlarms.Clear();
                foreach (var alm in _currentMap.AlarmCatalog)
                {
                    int off = alm.S7ByteOffset - AlarmCatalogService.AlarmWordsStartByteOffset;
                    if (off >= 0 && off < rAlm.Content.Length && (rAlm.Content[off] & (1 << alm.S7BitOffset)) != 0)
                        _simActiveAlarms.Add(alm.AlarmCode);
                }
            }

            if (_currentMap.CylSlots.Count > 0)
            {
                int maxIdx = _currentMap.CylSlots.Max(c => c.SlotIndex);
                var rCyl = _ws.OnlineService.ReadRawBytes($"DB{dbB}.{HmiIntermediateMapService.OffsetCylSlots}", (ushort)(maxIdx * 12));
                if (rCyl.IsSuccess && rCyl.Content != null)
                {
                    foreach (var c in _currentMap.CylSlots)
                    {
                        int off = (c.SlotIndex - 1) * 12 + 1;
                        if (off < rCyl.Content.Length) _simCylWork[c.SlotCode] = (rCyl.Content[off] & (1 << 1)) != 0;
                    }
                }
            }

            RenderLiveHmiBezel();
        }

        private void SendS7BitIfLive(string hslAddr, bool value)
        {
            if (_s7LiveMode && _ws != null)
                _ws.OnlineService.WriteBitCommand(hslAddr, value);
        }

        // ==================== 轻量 UI 构建辅助 ====================

        private static SolidColorBrush BrushOf(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        private static Border MakeCard(Brush bg, Brush border, UIElement content) => new Border
        {
            Background = bg, BorderBrush = border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 10), Child = content
        };

        private static Border MakeKpiCard(string title, string val, string sub, string valColor, Brush bg, Brush border, Brush fgMuted, Brush fgAddr)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title, Foreground = fgMuted, FontSize = 11 });
            sp.Children.Add(new TextBlock { Text = val, Foreground = BrushOf(valColor), FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 3, 0, 2) });
            sp.Children.Add(new TextBlock { Text = sub, Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 10.2, TextTrimming = TextTrimming.CharacterEllipsis });
            var c = MakeCard(bg, border, sp);
            c.Margin = new Thickness(0, 0, 8, 0);
            return c;
        }

        private static Button MakeTouchBtn(string text, string hexBg, double height, Action onClick)
        {
            var btn = new Button
            {
                Content = text, Background = BrushOf(hexBg), Foreground = Brushes.White,
                BorderThickness = new Thickness(0), Height = height, Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(0, 0, 6, 4), FontSize = 12, FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand
            };
            btn.Click += (s, e) => onClick?.Invoke();
            return btn;
        }

        private static StackPanel MakeLamp(bool on, string label, Brush fg)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = BrushOf(on ? "#22C55E" : "#94A3B8"), Margin = new Thickness(0, 0, 5, 0) });
            sp.Children.Add(new TextBlock { Text = label, Foreground = fg, FontSize = 11.5 });
            return sp;
        }
    }
}
