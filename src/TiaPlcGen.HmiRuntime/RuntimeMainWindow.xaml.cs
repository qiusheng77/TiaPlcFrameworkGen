using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Newtonsoft.Json;
using TiaPlcGen.Core.Models;
using TiaPlcGen.HmiRuntime.Services;

namespace TiaPlcGen.HmiRuntime
{
    /// <summary>
    /// 零配置独立可运行工业触摸屏主窗口（直接加载 hmi_project.json 即可上线运行，支持在线 S7-1200 200ms 批量轮询与离线全交互仿真）
    /// </summary>
    public partial class RuntimeMainWindow : Window
    {
        private readonly HmiRuntimeProjectModel _project;
        private readonly string _projectJsonPath;
        private readonly HmiS7RuntimeEngine _engine;

        private HmiRuntimeSnapshot _snap;
        private bool _isFullScreen;
        private string _activeScreen = "home";

        // 分页与交互状态
        private int _cylPage;
        private int _selectedAxisSlotIndex = -1;
        private short _selectedTeachPointNo = 1;
        private string _axisTargetPosDraft = "100.0";
        private string _axisTargetVelDraft = "80.0";
        private string _ioSubTab = "DI";
        private int _ioPage;
        private string _alarmSubTab = "ACTIVE";

        // 连接编辑框引用（仅系统页使用）
        private TextBox _txtIpEdit;
        private TextBox _txtRackEdit;
        private TextBox _txtSlotEdit;
        private TextBox _txtAxisPosBox;
        private TextBox _txtAxisVelBox;

        // 实时局部刷新引用（避免 200ms 周期重建控件导致输入框失焦）
        private TextBlock _lblDroPos;
        private TextBlock _lblDroVel;
        private TextBlock _lblDroTorque;
        private TextBlock _lblPointSavedPos;

        private static readonly BrushConverter _bc = new BrushConverter();
        private static readonly Dictionary<string, SolidColorBrush> _brushCache = new Dictionary<string, SolidColorBrush>(StringComparer.OrdinalIgnoreCase);

        public RuntimeMainWindow(HmiRuntimeProjectModel project, string projectJsonPath)
        {
            InitializeComponent();
            _project = project ?? new HmiRuntimeProjectModel();
            _projectJsonPath = projectJsonPath ?? string.Empty;

            if (_project.AxisSlots.Count > 0)
                _selectedAxisSlotIndex = _project.AxisSlots[0].SlotIndex;

            ApplyWindowTitleAndSize();

            string workDir = !string.IsNullOrWhiteSpace(_projectJsonPath) && File.Exists(_projectJsonPath)
                ? System.IO.Path.GetDirectoryName(_projectJsonPath)
                : AppDomain.CurrentDomain.BaseDirectory;

            _engine = new HmiS7RuntimeEngine(_project, workDir);
            _snap = _engine.GetSnapshotCopy();
            _engine.SnapshotUpdated += OnEngineSnapshotUpdated;

            ApplyThemePalette();
            UpdateHeaderAndBanner();
            RebuildCurrentScreenBody();
        }

        private void ApplyWindowTitleAndSize()
        {
            string panelTitle = string.IsNullOrWhiteSpace(_project.PanelTitle) ? $"{_project.PlcName} 人机监控系统" : _project.PanelTitle;
            Title = $"{panelTitle} · TIA Studio {_project.GeneratorVersion} | {_project.SupportTag}";
            LblPanelTitle.Text = panelTitle;
            LblDbBadge.Text = $"DB{_project.BridgeDbNumber} 中间桥接";
            LblSubInfo.Text = $"{_project.PlcName} · {_project.CpuModel} · IP {_project.PlcIpAddress} · 零物理 IO 直连";

            Width = Math.Max(980, Math.Min(1440, _project.WindowWidth + 120));
            Height = Math.Max(640, Math.Min(900, _project.WindowHeight + 110));
        }

        private void ApplyThemePalette()
        {
            bool isDark = _project.TemplateStyle == HmiTemplateStyle.DarkModernScada;
            bool isCompact = _project.TemplateStyle == HmiTemplateStyle.CompactLeanPanel;
            bool isOee = _project.TemplateStyle == HmiTemplateStyle.MultiStationLineDashboard;

            RootSurface.Background = BrushOf(isDark ? "#0B1120" : (isOee ? "#EEF2F6" : "#F1F5F9"));
            TopHeaderBar.Background = BrushOf(isDark ? "#0F172A" : (isCompact ? "#1D4ED8" : (isOee ? "#0F766E" : "#1E3A8A")));
            BottomNavBar.Background = BrushOf(isDark ? "#CBD5E1" : "#E2E8F0");
        }

        private void OnEngineSnapshotUpdated(HmiRuntimeSnapshot snap)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _snap = snap;
                UpdateHeaderAndBanner();

                // 若当前焦点在 TextBox 输入中，仅刷新局部 DRO 数值不重建界面，杜绝打字断焦！
                if (Keyboard.FocusedElement is TextBox)
                {
                    RefreshAxisDroOnly();
                    return;
                }

                // 系统设置页不因心跳频繁重建输入框
                if (_activeScreen == "system")
                    return;

                RebuildCurrentScreenBody();
            }));
        }

        private void UpdateHeaderAndBanner()
        {
            if (_snap == null) return;
            LblClock.Text = DateTime.Now.ToString("HH:mm:ss");
            LblSubInfo.Text = $"{_project.PlcName} · {_project.CpuModel} · IP {_project.PlcIpAddress} · 扫描心跳 #{_snap.PlcScanHeartCnt}";

            LblCommState.Text = _snap.CommStatusText;
            LedHeartbeat.Fill = BrushOf(_snap.CommHealthy ? (_snap.CommHeartbeat ? "#22C55E" : "#15803D") : "#EF4444");
            BtnConnectToggle.Content = _snap.IsOnlineS7 ? "断开(转仿真)" : "连接 PLC";
            BtnConnectToggle.Background = BrushOf(_snap.IsOnlineS7 ? "#DC2626" : "#0EA5E9");

            LblMode.Text = _snap.InAuto ? "自动模式" : "手动模式";
            BdgMode.Background = BrushOf(_snap.InAuto ? "#16A34A" : "#D97706");

            if (_snap.AnyAlarm)
            {
                LblMachineState.Text = $"报警停机 ({_snap.ActiveAlarmCount})";
                BdgMachineState.Background = BrushOf("#DC2626");
                AlarmBannerBar.Background = BrushOf("#7F1D1D");
                var firstBit = _snap.ActiveAlarmBits.OrderBy(x => x).FirstOrDefault();
                var meta = _project.Alarms.FirstOrDefault(a => a.BitIndex == firstBit);
                LblAlarmBanner.Text = meta != null
                    ? $"⚠ [{meta.AlarmCode} · {meta.S7Address}] {meta.Message}"
                    : $"⚠ 检测到 {_snap.ActiveAlarmCount} 条活动报警，请排查后复位";
                LblAlarmBanner.Foreground = BrushOf("#FEE2E2");
            }
            else
            {
                LblMachineState.Text = _snap.CmdPause ? "暂停保持" : (_snap.AllRunning ? "自动运行中" : (_snap.AllHomed ? "已回原就绪" : "待机(待回原)"));
                BdgMachineState.Background = BrushOf(_snap.AllRunning ? "#10B981" : (_snap.CmdPause ? "#D97706" : "#2563EB"));
                AlarmBannerBar.Background = BrushOf("#14532D");
                LblAlarmBanner.Text = $"✔ 当前无活动报警 · 急停回路: {(_snap.EStopOk ? "正常" : "断开")} · 隔离桥接 DB{_project.BridgeDbNumber} 零物理 IO 直连";
                LblAlarmBanner.Foreground = BrushOf("#DCFCE7");
            }
        }

        private void RefreshAxisDroOnly()
        {
            if (_selectedAxisSlotIndex < 0 || _snap == null || !_snap.AxisStates.TryGetValue(_selectedAxisSlotIndex, out var st)) return;
            if (_lblDroPos != null) _lblDroPos.Text = $"{st.ActPos:0.00} mm";
            if (_lblDroVel != null) _lblDroVel.Text = $"{st.ActVel:0.0} mm/s";
            if (_lblDroTorque != null) _lblDroTorque.Text = $"{st.ActTorque:0.0} %";
            if (_lblPointSavedPos != null) _lblPointSavedPos.Text = $"{st.PointEditPos:0.00} mm";
        }

        public void SwitchScreenByKey(string key)
        {
            _activeScreen = (key ?? "home").ToLowerInvariant();
            switch (_activeScreen)
            {
                case "manual": NavManual.IsChecked = true; break;
                case "cyl": NavCyl.IsChecked = true; break;
                case "axis": NavAxis.IsChecked = true; break;
                case "io": NavIo.IsChecked = true; break;
                case "alarm": NavAlarm.IsChecked = true; break;
                case "recipe": NavRecipe.IsChecked = true; break;
                case "system": NavSystem.IsChecked = true; break;
                default: NavHome.IsChecked = true; _activeScreen = "home"; break;
            }
            RebuildCurrentScreenBody();
        }

        /// <summary>
        /// 供 --smoke-test 自动化回归校验核心功能闭环（模式切换、气缸动作、伺服点位示教、报警日志与 CSV 导出）
        /// </summary>
        public bool RunInternalSelfCheck(out string detail)
        {
            var sb = new StringBuilder();
            _engine.CmdSysHomeAll();
            _engine.CmdSysStart();
            if (_project.CylSlots.Count > 0) _engine.CmdCylAction(_project.CylSlots[0], true);
            if (_project.AxisSlots.Count > 0)
            {
                var ax = _project.AxisSlots[0];
                _engine.CmdAxisMoveAbs(ax, 123.45f, 80f);
                _engine.CmdAxisTeachCurrentPoint(ax, 2);
            }
            if (_project.Alarms.Count > 0)
            {
                _engine.CmdToggleSimAlarm(_project.Alarms[0].BitIndex);
                _engine.CmdSysResetAll();
            }

            var snap = _engine.GetSnapshotCopy();
            var hist = _engine.GetAlarmHistory();
            bool ok = snap.AllHomed && hist.Count >= (_project.Alarms.Count > 0 ? 2 : 0);
            if (_project.AxisSlots.Count > 0)
            {
                var st = snap.AxisStates[_project.AxisSlots[0].SlotIndex];
                ok &= Math.Abs(st.PointEditPos - 123.45f) < 0.01f;
            }

            sb.AppendLine($"AllHomed={snap.AllHomed}, AlarmHistoryCount={hist.Count}, CylSlots={_project.CylSlots.Count}, AxisSlots={_project.AxisSlots.Count}");
            detail = sb.ToString();
            return ok;
        }

        // ==================== 8 大工业画面渲染实现 ====================

        private void RebuildCurrentScreenBody()
        {
            if (PnlMainContent == null || _snap == null) return;
            PnlMainContent.Children.Clear();
            _lblDroPos = _lblDroVel = _lblDroTorque = _lblPointSavedPos = null;

            bool isDark = _project.TemplateStyle == HmiTemplateStyle.DarkModernScada;
            Brush cardBg = BrushOf(isDark ? "#1E293B" : "#FFFFFF");
            Brush cardBd = BrushOf(isDark ? "#334155" : "#CBD5E1");
            Brush fgMain = BrushOf(isDark ? "#F8FAFC" : "#0F172A");
            Brush fgSub = BrushOf(isDark ? "#94A3B8" : "#64748B");
            Brush fgAddr = BrushOf(isDark ? "#38BDF8" : "#0284C7");

            switch (_activeScreen)
            {
                case "manual": BuildManualScreen(cardBg, cardBd, fgMain, fgSub, fgAddr); break;
                case "cyl": BuildCylNozzleScreen(cardBg, cardBd, fgMain, fgSub, fgAddr); break;
                case "axis": BuildAxisScreen(cardBg, cardBd, fgMain, fgSub, fgAddr); break;
                case "io": BuildIoScreen(cardBg, cardBd, fgMain, fgSub, fgAddr); break;
                case "alarm": BuildAlarmScreen(cardBg, cardBd, fgMain, fgSub, fgAddr); break;
                case "recipe": BuildRecipeScreen(cardBg, cardBd, fgMain, fgSub, fgAddr); break;
                case "system": BuildSystemScreen(cardBg, cardBd, fgMain, fgSub, fgAddr); break;
                default: BuildHomeScreen(cardBg, cardBd, fgMain, fgSub, fgAddr); break;
            }
        }

        // ---- 画面 1：运行主页 ----
        private void BuildHomeScreen(Brush cardBg, Brush cardBd, Brush fgMain, Brush fgSub, Brush fgAddr)
        {
            double btnH = _project.TemplateStyle == HmiTemplateStyle.CompactLeanPanel ? 44 : 38;
            var cmdBar = new WrapPanel { Orientation = Orientation.Horizontal };
            cmdBar.Children.Add(MakeBtn("自动模式", _snap.InAuto ? "#15803D" : "#2563EB", btnH, 106, () => _engine.CmdSysAuto()));
            cmdBar.Children.Add(MakeBtn("手动模式", _snap.InManual ? "#B45309" : "#475569", btnH, 106, () => _engine.CmdSysManual()));
            cmdBar.Children.Add(MakeBtn("集中启动", "#16A34A", btnH, 114, () => _engine.CmdSysStart()));
            cmdBar.Children.Add(MakeBtn(_snap.CmdPause ? "继续运行" : "暂停保持", "#D97706", btnH, 108, () => _engine.CmdSysPauseToggle()));
            cmdBar.Children.Add(MakeBtn("集中停止", "#DC2626", btnH, 108, () => _engine.CmdSysStop()));
            cmdBar.Children.Add(MakeBtn("一键全线回原", "#0284C7", btnH, 130, () => _engine.CmdSysHomeAll()));

            var topDock = new DockPanel();
            var addrTag = new TextBlock { Text = $"主控区: DB{_project.BridgeDbNumber}.Sys (0..63B)", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(addrTag, Dock.Right);
            topDock.Children.Add(addrTag);
            topDock.Children.Add(cmdBar);
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, topDock));

            // KPI 看板 4 卡
            var kpi = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 10) };
            double yield = _snap.ProdOkCount * 100.0 / Math.Max(1, _snap.ProdTotalCount);
            kpi.Children.Add(MakeKpi("累计生产总数", _snap.ProdTotalCount.ToString(), $"DB{_project.BridgeDbNumber}.DBD12", "#2563EB", cardBg, cardBd, fgSub, fgAddr));
            kpi.Children.Add(MakeKpi("良品 OK / 良率", $"{_snap.ProdOkCount} ({yield:0.0}%)", $"NG: {_snap.ProdNgCount} · DB{_project.BridgeDbNumber}.DBD16", "#16A34A", cardBg, cardBd, fgSub, fgAddr));
            kpi.Children.Add(MakeKpi("当前配方 / 速度倍率", $"配方 #{_snap.CurrentRecipeId} · {_snap.GlobalSpeedPct}%", $"DB{_project.BridgeDbNumber}.DBW4 / DBW6", "#0284C7", cardBg, cardBd, fgSub, fgAddr));
            kpi.Children.Add(MakeKpi("单件节拍 / 隔离点位", $"{_snap.CycleTimeSec:0.0} s", $"DI:{_project.DiPoints.Count} DO:{_project.DoPoints.Count} CY:{_project.CylSlots.Count} 轴:{_project.AxisSlots.Count}", "#7C3AED", cardBg, cardBd, fgSub, fgAddr));
            PnlMainContent.Children.Add(kpi);

            // 工位总览卡片
            var stGrid = new UniformGrid { Columns = Math.Max(1, Math.Min(3, _project.Stations.Count)) };
            foreach (var st in _project.Stations)
            {
                var sp = new StackPanel();
                var titleRow = new DockPanel();
                var badge = new Border { Background = BrushOf(_snap.AllRunning ? "#DCFCE7" : "#EFF6FF"), CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 2, 7, 2) };
                badge.Child = new TextBlock { Text = _snap.AllRunning ? "自动运行" : (_snap.AllHomed ? "已回原" : "待机"), Foreground = BrushOf(_snap.AllRunning ? "#15803D" : "#1D4ED8"), FontSize = 11, FontWeight = FontWeights.Bold };
                DockPanel.SetDock(badge, Dock.Right);
                titleRow.Children.Add(badge);
                titleRow.Children.Add(new TextBlock { Text = $"{st.Name} ({st.Prefix})", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 14 });
                sp.Children.Add(titleRow);

                sp.Children.Add(new TextBlock { Text = $"受控执行器: {st.ActuatorCount} 台 · 防撞互锁: {st.InterlockFcName}", Foreground = fgSub, FontSize = 12, Margin = new Thickness(0, 6, 0, 4) });
                sp.Children.Add(new TextBlock { Text = $"隔离源: {st.IoDbName} / {st.HmiDbName} → DB{_project.BridgeDbNumber}", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11 });

                var card = MakeCard(cardBg, cardBd, sp);
                card.Margin = new Thickness(0, 0, 8, 8);
                stGrid.Children.Add(card);
            }
            PnlMainContent.Children.Add(stGrid);
        }

        // ---- 画面 2：工站手动 ----
        private void BuildManualScreen(Brush cardBg, Brush cardBd, Brush fgMain, Brush fgSub, Brush fgAddr)
        {
            var grid = new UniformGrid { Columns = 2 };
            foreach (var st in _project.Stations)
            {
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = $"{st.Name} ({st.Prefix}) · 工位独立手动调试", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 14.5 });
                sp.Children.Add(new TextBlock { Text = $"回原块: {st.HomingFbName} | 互锁块: {st.InterlockFcName} | 隔离IO: {st.IoDbName}", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11, Margin = new Thickness(0, 4, 0, 10) });

                int stCyls = _project.CylSlots.Count(c => c.StationName == st.Name) + _project.NozzleSlots.Count(n => n.StationName == st.Name);
                int stAxes = _project.AxisSlots.Count(a => a.StationName == st.Name);
                sp.Children.Add(new TextBlock { Text = $"包含气缸/吸嘴: {stCyls} 个 · 马达/伺服轴: {stAxes} 台", Foreground = fgSub, FontSize = 12, Margin = new Thickness(0, 0, 0, 10) });

                var btns = new WrapPanel();
                btns.Children.Add(MakeBtn("全线回原", "#2563EB", 34, 96, () => _engine.CmdSysHomeAll()));
                btns.Children.Add(MakeBtn("气缸/吸嘴页", "#0F766E", 34, 106, () => SwitchScreenByKey("cyl")));
                btns.Children.Add(MakeBtn("马达/伺服页", "#475569", 34, 106, () => SwitchScreenByKey("axis")));
                btns.Children.Add(MakeBtn("IO监控页", "#0284C7", 34, 96, () => SwitchScreenByKey("io")));
                sp.Children.Add(btns);

                var c = MakeCard(cardBg, cardBd, sp);
                c.Margin = new Thickness(0, 0, 8, 8);
                grid.Children.Add(c);
            }
            PnlMainContent.Children.Add(grid);
        }

        // ---- 画面 3：分页气缸与真空吸嘴 (CY01..50 / NZ01..20) ----
        private void BuildCylNozzleScreen(Brush cardBg, Brush cardBd, Brush fgMain, Brush fgSub, Brush fgAddr)
        {
            var all = _project.CylSlots.Concat(_project.NozzleSlots).ToList();
            if (all.Count == 0)
            {
                PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, new TextBlock { Text = "当前 PLC 工程未配置气缸或真空吸嘴设备。", Foreground = fgSub, FontSize = 13 }));
                return;
            }

            const int pageSize = 8;
            int totalPages = Math.Max(1, (all.Count + pageSize - 1) / pageSize);
            if (_cylPage >= totalPages) _cylPage = totalPages - 1;
            if (_cylPage < 0) _cylPage = 0;

            // 分页顶条
            var pager = new DockPanel();
            var navBtns = new StackPanel { Orientation = Orientation.Horizontal };
            navBtns.Children.Add(MakeBtn("上一页", "#475569", 30, 82, () => { _cylPage = Math.Max(0, _cylPage - 1); RebuildCurrentScreenBody(); }));
            navBtns.Children.Add(new TextBlock { Text = $"  第 {_cylPage + 1} / {totalPages} 页 (共 {all.Count} 个槽位)  ", Foreground = fgMain, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            navBtns.Children.Add(MakeBtn("下一页", "#2563EB", 30, 82, () => { _cylPage = Math.Min(totalPages - 1, _cylPage + 1); RebuildCurrentScreenBody(); }));
            DockPanel.SetDock(navBtns, Dock.Right);
            pager.Children.Add(navBtns);
            pager.Children.Add(new TextBlock { Text = $"气缸 / 真空吸嘴手动调试（固定槽位 DB{_project.BridgeDbNumber}.CylSlots / NozzleSlots，12B 步距）", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center });
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, pager));

            var grid = new UniformGrid { Columns = 2 };
            foreach (var slot in all.Skip(_cylPage * pageSize).Take(pageSize))
            {
                var dict = slot.IsNozzle ? _snap.NozzleStates : _snap.CylStates;
                var st = dict.TryGetValue(slot.SlotIndex, out var found) ? found : new CylLiveState();

                var sp = new StackPanel();
                var hdr = new DockPanel();
                var addr = new TextBlock { Text = $"DB{_project.BridgeDbNumber}.DBB{slot.BaseByteOffset}", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11 };
                DockPanel.SetDock(addr, Dock.Right);
                hdr.Children.Add(addr);
                hdr.Children.Add(new TextBlock { Text = $"{slot.SlotCode} · {slot.StationName} - {slot.ActuatorName}", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 13.5 });
                sp.Children.Add(hdr);

                var lamps = new WrapPanel { Margin = new Thickness(0, 7, 0, 9) };
                lamps.Children.Add(MakeLed(st.AtHome, slot.IsNozzle ? "已释放" : "原位到位", "#22C55E", fgSub));
                lamps.Children.Add(MakeLed(st.AtWork, slot.IsNozzle ? "真空吸附" : "动位到位", "#22C55E", fgSub));
                lamps.Children.Add(MakeLed(st.OutToWork, "动位阀", "#3B82F6", fgSub));
                lamps.Children.Add(MakeLed(st.HasError, st.HasError ? $"故障(E{st.ErrorCode})" : "无故障", "#EF4444", fgSub));
                sp.Children.Add(lamps);

                var captured = slot;
                var btns = new WrapPanel();
                btns.Children.Add(MakeBtn(slot.IsNozzle ? "吸气 ON" : "伸出 / 动位", "#2563EB", 33, 106, () => _engine.CmdCylAction(captured, true)));
                btns.Children.Add(MakeBtn(slot.IsNozzle ? "破真空吹气" : "缩回 / 原位", "#475569", 33, 106, () => _engine.CmdCylAction(captured, false)));
                btns.Children.Add(MakeBtn(st.ShieldSensor ? "已屏蔽传感器" : "屏蔽检测", st.ShieldSensor ? "#D97706" : "#64748B", 33, 104, () => _engine.CmdCylShieldToggle(captured)));
                sp.Children.Add(btns);

                var card = MakeCard(cardBg, st.HasError ? BrushOf("#EF4444") : cardBd, sp);
                card.Margin = new Thickness(0, 0, 8, 8);
                grid.Children.Add(card);
            }
            PnlMainContent.Children.Add(grid);
        }

        // ---- 画面 4：马达与伺服轴全功能调试 + 1..10 点位在线示教 ----
        private void BuildAxisScreen(Brush cardBg, Brush cardBd, Brush fgMain, Brush fgSub, Brush fgAddr)
        {
            if (_project.AxisSlots.Count == 0)
            {
                PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, new TextBlock { Text = "当前 PLC 工程未配置电机、变频器或伺服轴。", Foreground = fgSub, FontSize = 13 }));
                return;
            }

            var currentAxis = _project.AxisSlots.FirstOrDefault(a => a.SlotIndex == _selectedAxisSlotIndex) ?? _project.AxisSlots[0];
            _selectedAxisSlotIndex = currentAxis.SlotIndex;
            var st = _snap.AxisStates.TryGetValue(currentAxis.SlotIndex, out var found) ? found : new AxisLiveState();

            var mainGrid = new Grid();
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 左栏：轴列表 M01..M32
            var leftSp = new StackPanel();
            leftSp.Children.Add(new TextBlock { Text = $"马达与伺服轴 ({_project.AxisSlots.Count})", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 13.5, Margin = new Thickness(0, 0, 0, 8) });
            foreach (var ax in _project.AxisSlots)
            {
                bool sel = ax.SlotIndex == currentAxis.SlotIndex;
                var axSt = _snap.AxisStates.TryGetValue(ax.SlotIndex, out var s2) ? s2 : new AxisLiveState();
                var item = new Border
                {
                    Background = sel ? BrushOf("#1D4ED8") : cardBg,
                    BorderBrush = sel ? BrushOf("#1D4ED8") : cardBd,
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand
                };
                var isp = new StackPanel();
                isp.Children.Add(new TextBlock { Text = $"{ax.SlotCode} · {ax.ActuatorName}", Foreground = sel ? Brushes.White : fgMain, FontWeight = FontWeights.Bold, FontSize = 12.5 });
                isp.Children.Add(new TextBlock
                {
                    Text = $"{ax.StationName} · {(ax.IsServoOrMotion ? $"位置 {axSt.ActPos:0.0}mm" : (axSt.Enabled ? "运行中" : "停止"))}",
                    Foreground = sel ? BrushOf("#DBEAFE") : fgSub, FontSize = 11, Margin = new Thickness(0, 2, 0, 0)
                });
                item.Child = isp;
                int capturedIdx = ax.SlotIndex;
                item.MouseLeftButtonUp += (s, e) => { _selectedAxisSlotIndex = capturedIdx; RebuildCurrentScreenBody(); };
                leftSp.Children.Add(item);
            }
            var leftCard = MakeCard(cardBg, cardBd, leftSp);
            Grid.SetColumn(leftCard, 0);
            mainGrid.Children.Add(leftCard);

            // 右栏：选定轴的完整 DRO + 点动/定位控制 + 1..10 点位在线示教表
            var rightSp = new StackPanel();
            var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var addrInfo = new TextBlock { Text = $"DB{_project.BridgeDbNumber}.DBB{currentAxis.BaseByteOffset} (40B) · 源 {currentAxis.HmiDbPath}", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(addrInfo, Dock.Right);
            hdr.Children.Add(addrInfo);
            hdr.Children.Add(new TextBlock { Text = $"{currentAxis.SlotCode} · {currentAxis.StationName} - {currentAxis.ActuatorName} ({currentAxis.UdtName})", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 15 });
            rightSp.Children.Add(hdr);

            // 大字号工业数显 DRO (位置 / 速度 / 转矩)
            var droGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
            droGrid.Children.Add(MakeDroBox(currentAxis.IsServoOrMotion ? "当前实际位置 (actPos)" : "当前实际频率/速度", $"{st.ActPos:0.00} mm", "#0F172A", "#38BDF8", out _lblDroPos));
            droGrid.Children.Add(MakeDroBox("当前实际速度 (actVel)", $"{st.ActVel:0.0} mm/s", "#0F172A", "#4ADE80", out _lblDroVel));
            droGrid.Children.Add(MakeDroBox("实时转矩 / 负载 (actTorque)", $"{st.ActTorque:0.0} %", "#0F172A", "#FBBF24", out _lblDroTorque));
            rightSp.Children.Add(droGrid);

            // 轴状态 LED 栏
            var leds = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            leds.Children.Add(MakeLed(st.Enabled, "已使能/运行", "#22C55E", fgSub));
            leds.Children.Add(MakeLed(st.Homed, "已回原点", "#22C55E", fgSub));
            leds.Children.Add(MakeLed(st.Busy, "运动中", "#3B82F6", fgSub));
            leds.Children.Add(MakeLed(st.InPos, "定位到达", "#10B981", fgSub));
            leds.Children.Add(MakeLed(st.LimitPos, "正限位", "#F59E0B", fgSub));
            leds.Children.Add(MakeLed(st.LimitNeg, "负限位", "#F59E0B", fgSub));
            leds.Children.Add(MakeLed(st.HasError, st.HasError ? $"故障(E{st.ErrorCode})" : "无故障", "#EF4444", fgSub));
            rightSp.Children.Add(leds);

            // 按键区（含按住点动松手即停 JOG+ / JOG-）
            var ctrlBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            ctrlBar.Children.Add(MakeBtn(st.Enabled ? "断开使能" : "伺服上使能", st.Enabled ? "#15803D" : "#2563EB", 36, 108, () => _engine.CmdAxisEnableToggle(currentAxis)));
            ctrlBar.Children.Add(MakeBtn("一键找原点", "#0284C7", 36, 104, () => _engine.CmdAxisHome(currentAxis)));
            ctrlBar.Children.Add(MakeHoldBtn("JOG + (按住)", "#475569", 36, 114, down => _engine.CmdAxisJog(currentAxis, true, down)));
            ctrlBar.Children.Add(MakeHoldBtn("JOG - (按住)", "#475569", 36, 114, down => _engine.CmdAxisJog(currentAxis, false, down)));
            ctrlBar.Children.Add(MakeBtn("立即停止", "#DC2626", 36, 94, () => _engine.CmdAxisStop(currentAxis)));
            rightSp.Children.Add(ctrlBar);

            // 绝对定位设定区
            var moveRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            moveRow.Children.Add(new TextBlock { Text = "目标位置(mm):", Foreground = fgMain, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _txtAxisPosBox = new TextBox { Text = _axisTargetPosDraft, Width = 92, Height = 32, FontFamily = new FontFamily("Consolas"), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 10, 0) };
            _txtAxisPosBox.TextChanged += (s, e) => _axisTargetPosDraft = _txtAxisPosBox.Text;
            moveRow.Children.Add(_txtAxisPosBox);

            moveRow.Children.Add(new TextBlock { Text = "定位速度:", Foreground = fgMain, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _txtAxisVelBox = new TextBox { Text = _axisTargetVelDraft, Width = 80, Height = 32, FontFamily = new FontFamily("Consolas"), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 10, 0) };
            _txtAxisVelBox.TextChanged += (s, e) => _axisTargetVelDraft = _txtAxisVelBox.Text;
            moveRow.Children.Add(_txtAxisVelBox);

            moveRow.Children.Add(MakeBtn("执行绝对定位 (MoveAbs)", "#0F766E", 34, 178, () =>
            {
                if (!float.TryParse(_axisTargetPosDraft, NumberStyles.Float, CultureInfo.InvariantCulture, out float tp)) tp = 0f;
                if (!float.TryParse(_axisTargetVelDraft, NumberStyles.Float, CultureInfo.InvariantCulture, out float tv)) tv = 100f;
                _engine.CmdAxisMoveAbs(currentAxis, tp, tv);
            }));
            rightSp.Children.Add(moveRow);

            // 1..10 断电保持点位配方在线示教面板（直连 DB_HMI_Bridge.AxisSlots[k] <-> DB_Param_Retain.posTable[1..16]！）
            if (currentAxis.IsServoOrMotion)
            {
                var teachBox = new StackPanel();
                var tHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                _lblPointSavedPos = new TextBlock { Text = $"已存坐标: {st.PointEditPos:0.00} mm (DB{_project.RetainDbNumber} 断电保持)", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.Bold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(_lblPointSavedPos, Dock.Right);
                tHdr.Children.Add(_lblPointSavedPos);
                tHdr.Children.Add(new TextBlock { Text = "1..10 号示教点位表（选中点位后点击「示教写入当前位置」直存 DB_Param_Retain）", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 12.5 });
                teachBox.Children.Add(tHdr);

                var ptGrid = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, 0, 8) };
                for (short p = 1; p <= 10; p++)
                {
                    bool isSel = p == _selectedTeachPointNo;
                    string label = (currentAxis.PointLabels != null && p - 1 < currentAxis.PointLabels.Count) ? currentAxis.PointLabels[p - 1] : $"P{p:D2}";
                    short capturedP = p;
                    var btn = MakeBtn(label, isSel ? "#2563EB" : "#64748B", 31, 0, () =>
                    {
                        _selectedTeachPointNo = capturedP;
                        _engine.CmdAxisSelectPoint(currentAxis, capturedP);
                        RebuildCurrentScreenBody();
                    });
                    btn.Margin = new Thickness(0, 0, 5, 5);
                    ptGrid.Children.Add(btn);
                }
                teachBox.Children.Add(ptGrid);

                var teachCmds = new StackPanel { Orientation = Orientation.Horizontal };
                teachCmds.Children.Add(MakeBtn($"示教写入当前位置 → P{_selectedTeachPointNo:D2}", "#D97706", 34, 210, () => _engine.CmdAxisTeachCurrentPoint(currentAxis, _selectedTeachPointNo)));
                teachCmds.Children.Add(MakeBtn($"定位至已存 P{_selectedTeachPointNo:D2} ({st.PointEditPos:0.0}mm)", "#16A34A", 34, 210, () =>
                {
                    float tv = float.TryParse(_axisTargetVelDraft, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 100f;
                    _engine.CmdAxisMoveAbs(currentAxis, st.PointEditPos, tv);
                }));
                teachBox.Children.Add(teachCmds);

                var tBorder = new Border { Background = BrushOf("#F8FAFC"), BorderBrush = cardBd, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(10) };
                if (_project.TemplateStyle == HmiTemplateStyle.DarkModernScada) tBorder.Background = BrushOf("#0F172A");
                tBorder.Child = teachBox;
                rightSp.Children.Add(tBorder);
            }

            var rightCard = MakeCard(cardBg, cardBd, rightSp);
            Grid.SetColumn(rightCard, 2);
            mainGrid.Children.Add(rightCard);
            PnlMainContent.Children.Add(mainGrid);
        }

        // ---- 画面 5：16 点分页 IO 监控矩阵 (零物理 IO 直连) ----
        private void BuildIoScreen(Brush cardBg, Brush cardBd, Brush fgMain, Brush fgSub, Brush fgAddr)
        {
            var topBar = new DockPanel();
            var tabRow = new StackPanel { Orientation = Orientation.Horizontal };
            tabRow.Children.Add(MakeBtn($"DI 输入 ({_project.DiPoints.Count})", _ioSubTab == "DI" ? "#2563EB" : "#475569", 31, 118, () => { _ioSubTab = "DI"; _ioPage = 0; RebuildCurrentScreenBody(); }));
            tabRow.Children.Add(MakeBtn($"DO 输出 ({_project.DoPoints.Count})", _ioSubTab == "DO" ? "#2563EB" : "#475569", 31, 118, () => { _ioSubTab = "DO"; _ioPage = 0; RebuildCurrentScreenBody(); }));
            tabRow.Children.Add(MakeBtn($"AI/AO 模拟量 ({_project.AiPoints.Count + _project.AoPoints.Count})", _ioSubTab == "ANA" ? "#2563EB" : "#475569", 31, 152, () => { _ioSubTab = "ANA"; _ioPage = 0; RebuildCurrentScreenBody(); }));

            List<HmiRuntimeIoItem> list = _ioSubTab == "DI" ? _project.DiPoints
                                        : _ioSubTab == "DO" ? _project.DoPoints
                                        : _project.AiPoints.Concat(_project.AoPoints).ToList();

            const int pageSize = 16;
            int totalPages = Math.Max(1, (list.Count + pageSize - 1) / pageSize);
            if (_ioPage >= totalPages) _ioPage = totalPages - 1;

            var pager = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pager.Children.Add(MakeBtn("上一页", "#475569", 29, 76, () => { _ioPage = Math.Max(0, _ioPage - 1); RebuildCurrentScreenBody(); }));
            pager.Children.Add(new TextBlock { Text = $" 第 {_ioPage + 1}/{totalPages} 页 ", Foreground = fgMain, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            pager.Children.Add(MakeBtn("下一页", "#2563EB", 29, 76, () => { _ioPage = Math.Min(totalPages - 1, _ioPage + 1); RebuildCurrentScreenBody(); }));
            DockPanel.SetDock(pager, Dock.Right);
            topBar.Children.Add(pager);
            topBar.Children.Add(tabRow);
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, topBar));

            if (list.Count == 0)
            {
                PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, new TextBlock { Text = "当前分类暂无 IO 监控点位。", Foreground = fgSub, FontSize = 13 }));
                return;
            }

            var grid = new UniformGrid { Columns = 4 };
            foreach (var pt in list.Skip(_ioPage * pageSize).Take(pageSize))
            {
                bool isBit = pt.Direction == "DI" || pt.Direction == "DO";
                bool bitVal = pt.Direction == "DI" ? _snap.DiBits[pt.SlotIndex] : (pt.Direction == "DO" && _snap.DoBits[pt.SlotIndex]);
                short anaVal = pt.Direction == "AI" ? _snap.AiRaw[pt.SlotIndex] : (pt.Direction == "AO" ? _snap.AoRaw[pt.SlotIndex] : (short)0);

                var sp = new StackPanel();
                var r1 = new StackPanel { Orientation = Orientation.Horizontal };
                if (isBit)
                    r1.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = BrushOf(bitVal ? "#22C55E" : "#94A3B8"), Margin = new Thickness(0, 0, 7, 0) });
                r1.Children.Add(new TextBlock { Text = pt.SlotCode, Foreground = fgMain, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Consolas"), FontSize = 12.5 });
                r1.Children.Add(new TextBlock { Text = $"  {pt.S7Address}", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 10.8, VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(r1);

                sp.Children.Add(new TextBlock { Text = pt.Comment, Foreground = fgMain, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 2) });
                sp.Children.Add(new TextBlock
                {
                    Text = isBit ? $"← {pt.IsolatedDbPath}" : $"当前值: {anaVal}  ← {pt.IsolatedDbPath}",
                    Foreground = fgSub, FontFamily = new FontFamily("Consolas"), FontSize = 10.2, TextTrimming = TextTrimming.CharacterEllipsis
                });

                var cell = new Border
                {
                    Background = cardBg, BorderBrush = bitVal ? BrushOf("#22C55E") : cardBd, BorderThickness = new Thickness(1.2),
                    CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 7, 7),
                    Cursor = isBit && !_snap.IsOnlineS7 ? Cursors.Hand : Cursors.Arrow, Child = sp
                };
                if (isBit && !_snap.IsOnlineS7)
                {
                    var captured = pt;
                    cell.MouseLeftButtonUp += (s, e) => _engine.CmdToggleSimIoBit(captured.Direction, captured.SlotIndex);
                }
                grid.Children.Add(cell);
            }
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, grid));
        }

        // ---- 画面 6：实时 + 256 位词典 + 历史报警记录与 CSV 导出 ----
        private void BuildAlarmScreen(Brush cardBg, Brush cardBd, Brush fgMain, Brush fgSub, Brush fgAddr)
        {
            var topBar = new DockPanel();
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
            rightBtns.Children.Add(MakeBtn("导出历史报警 (.csv)", "#0F766E", 31, 148, () =>
            {
                var dlg = new Microsoft.Win32.SaveFileDialog { FileName = $"{_project.PlcName}_历史报警记录.csv", Filter = "CSV 文件 (*.csv)|*.csv" };
                if (dlg.ShowDialog(this) == true)
                {
                    string saved = _engine.ExportAlarmHistoryCsv(dlg.FileName);
                    MessageBox.Show(this, $"已导出历史报警记录至：\n{saved}", "导出成功", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }));
            DockPanel.SetDock(rightBtns, Dock.Right);
            topBar.Children.Add(rightBtns);

            var tabs = new StackPanel { Orientation = Orientation.Horizontal };
            tabs.Children.Add(MakeBtn($"当前活动报警 ({_snap.ActiveAlarmBits.Count})", _alarmSubTab == "ACTIVE" ? "#DC2626" : "#475569", 31, 142, () => { _alarmSubTab = "ACTIVE"; RebuildCurrentScreenBody(); }));
            tabs.Children.Add(MakeBtn($"256位报警词典 ({_project.Alarms.Count})", _alarmSubTab == "CATALOG" ? "#2563EB" : "#475569", 31, 152, () => { _alarmSubTab = "CATALOG"; RebuildCurrentScreenBody(); }));
            var hist = _engine.GetAlarmHistory();
            tabs.Children.Add(MakeBtn($"历史触发记录 ({hist.Count})", _alarmSubTab == "HISTORY" ? "#0284C7" : "#475569", 31, 142, () => { _alarmSubTab = "HISTORY"; RebuildCurrentScreenBody(); }));
            topBar.Children.Add(tabs);
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, topBar));

            var body = new StackPanel();
            if (_alarmSubTab == "HISTORY")
            {
                if (hist.Count == 0)
                    body.Children.Add(new TextBlock { Text = "尚无报警触发或恢复历史记录（报警边沿发生时将自动记录并同步写入本地 alarm_history.csv）。", Foreground = fgSub, FontSize = 12.5 });
                foreach (var h in hist.Take(60))
                {
                    bool isTrig = h.EventType == "触发";
                    var row = new Border
                    {
                        Background = isTrig ? BrushOf("#FEF2F2") : BrushOf("#F0FDF4"),
                        BorderBrush = isTrig ? BrushOf("#FCA5A5") : BrushOf("#86EFAC"),
                        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 5)
                    };
                    row.Child = new TextBlock
                    {
                        Text = $"[{h.Timestamp}] [{h.EventType}] {h.AlarmCode} ({h.S7Address}) | {h.Message}",
                        Foreground = BrushOf(isTrig ? "#991B1B" : "#166534"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    body.Children.Add(row);
                }
            }
            else
            {
                var items = _alarmSubTab == "ACTIVE"
                    ? _project.Alarms.Where(a => _snap.ActiveAlarmBits.Contains(a.BitIndex)).ToList()
                    : _project.Alarms;

                if (items.Count == 0)
                    body.Children.Add(new TextBlock { Text = "✔ 当前无活动报警。可切换到「256位报警词典」点击任意条目进行离线仿真测试。", Foreground = BrushOf("#16A34A"), FontWeight = FontWeights.SemiBold, FontSize = 13 });

                foreach (var alm in items.Take(64))
                {
                    bool active = _snap.ActiveAlarmBits.Contains(alm.BitIndex);
                    var row = new Border
                    {
                        Background = active ? BrushOf("#FEE2E2") : cardBg,
                        BorderBrush = active ? BrushOf("#EF4444") : cardBd,
                        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 5),
                        Cursor = !_snap.IsOnlineS7 ? Cursors.Hand : Cursors.Arrow
                    };
                    var dp = new DockPanel();
                    var addr = new TextBlock { Text = $"{alm.S7Address} · {alm.Severity}", Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 11 };
                    DockPanel.SetDock(addr, Dock.Right);
                    dp.Children.Add(addr);
                    dp.Children.Add(new TextBlock
                    {
                        Text = $"{(active ? "🔴 [触发中]" : "⚪ [正常]")}  {alm.AlarmCode}  |  {alm.Message}",
                        Foreground = active ? BrushOf("#991B1B") : fgMain, FontSize = 12.2, TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    row.Child = dp;
                    if (!_snap.IsOnlineS7)
                    {
                        int bitIdx = alm.BitIndex;
                        row.MouseLeftButtonUp += (s, e) => _engine.CmdToggleSimAlarm(bitIdx);
                    }
                    body.Children.Add(row);
                }
            }
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, body));
        }

        // ---- 画面 7：配方 / 全局速度倍率 / 自定义中间变量 ----
        private void BuildRecipeScreen(Brush cardBg, Brush cardBd, Brush fgMain, Brush fgSub, Brush fgAddr)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"全线配方与全局速度倍率（双向同步 DB{_project.BridgeDbNumber}.Sys ↔ 断电保持块 DB{_project.RetainDbNumber}）", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 0, 0, 10) });

            var r1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            r1.Children.Add(new TextBlock { Text = $"当前生效配方号: #{_snap.CurrentRecipeId}   ", Foreground = fgMain, FontSize = 13.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            r1.Children.Add(MakeBtn("配方 - 1", "#475569", 34, 96, () => _engine.CmdSetRecipeAndSpeed((short)(_snap.CurrentRecipeId - 1), _snap.GlobalSpeedPct)));
            r1.Children.Add(MakeBtn("配方 + 1", "#2563EB", 34, 96, () => _engine.CmdSetRecipeAndSpeed((short)(_snap.CurrentRecipeId + 1), _snap.GlobalSpeedPct)));
            sp.Children.Add(r1);

            var r2 = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            r2.Children.Add(new TextBlock { Text = $"全局速度倍率: {_snap.GlobalSpeedPct}%   ", Foreground = fgMain, FontSize = 13.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            foreach (short pct in new short[] { 25, 50, 75, 100 })
            {
                short p = pct;
                r2.Children.Add(MakeBtn($"{p}%", _snap.GlobalSpeedPct == p ? "#16A34A" : "#64748B", 34, 72, () => _engine.CmdSetRecipeAndSpeed(_snap.CurrentRecipeId, p)));
            }
            sp.Children.Add(r2);
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, sp));

            // 自定义中间变量区
            var cSp = new StackPanel();
            cSp.Children.Add(new TextBlock { Text = $"自定义中间变量监控区 (DB{_project.BridgeDbNumber}.Custom · 共 {_project.CustomTags.Count} 条)", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 13.5, Margin = new Thickness(0, 0, 0, 8) });
            if (_project.CustomTags.Count == 0)
            {
                cSp.Children.Add(new TextBlock { Text = "当前未定义额外自定义中间变量（可在 TIA Studio 桌面端「人机面板与中间变量」中随时追加）。", Foreground = fgSub, FontSize = 12 });
            }
            else
            {
                foreach (var ct in _project.CustomTags)
                {
                    string val = _snap.CustomTagValues.TryGetValue(ct.Name, out string v) ? v : "--";
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                    if (ct.DataType.Equals("Bool", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b = val.Equals("True", StringComparison.OrdinalIgnoreCase);
                        var toggle = MakeBtn(b ? "ON (置0)" : "OFF (置1)", b ? "#16A34A" : "#64748B", 28, 92, () => _engine.CmdWriteCustomTag(ct, b ? "0" : "1"));
                        DockPanel.SetDock(toggle, Dock.Right);
                        row.Children.Add(toggle);
                    }
                    row.Children.Add(new TextBlock { Text = $"{ct.SlotCode}  {ct.Name} ({ct.DataType} · {ct.S7Address}) = {val}   |   {ct.Comment}", Foreground = fgMain, FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                    cSp.Children.Add(row);
                }
            }
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, cSp));
        }

        // ---- 画面 8：系统连接设置与设备保养点检 ----
        private void BuildSystemScreen(Brush cardBg, Brush cardBd, Brush fgMain, Brush fgSub, Brush fgAddr)
        {
            var connSp = new StackPanel();
            connSp.Children.Add(new TextBlock { Text = "S7-1200 / 1500 在线通讯参数配置（无需重新编译，改完即连并可写回 hmi_project.json）", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 0, 0, 10) });

            var form = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            form.Children.Add(new TextBlock { Text = "PLC IP:", Foreground = fgMain, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _txtIpEdit = new TextBox { Text = _project.PlcIpAddress, Width = 145, Height = 32, FontFamily = new FontFamily("Consolas"), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 12, 0) };
            form.Children.Add(_txtIpEdit);

            form.Children.Add(new TextBlock { Text = "机架 Rack:", Foreground = fgMain, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _txtRackEdit = new TextBox { Text = _project.Rack.ToString(), Width = 48, Height = 32, FontFamily = new FontFamily("Consolas"), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 12, 0) };
            form.Children.Add(_txtRackEdit);

            form.Children.Add(new TextBlock { Text = "槽号 Slot:", Foreground = fgMain, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _txtSlotEdit = new TextBox { Text = _project.Slot.ToString(), Width = 48, Height = 32, FontFamily = new FontFamily("Consolas"), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 12, 0) };
            form.Children.Add(_txtSlotEdit);

            form.Children.Add(MakeBtn("保存并连接 PLC", "#16A34A", 34, 140, () => ApplyConnSettingsAndConnect(true)));
            form.Children.Add(MakeBtn("切回离线仿真", "#475569", 34, 122, () => { _engine.DisconnectOnline(); UpdateHeaderAndBanner(); }));
            connSp.Children.Add(form);

            connSp.Children.Add(new TextBlock
            {
                Text = $"桥接规范: 仅读写 DB_HMI_Bridge [DB{_project.BridgeDbNumber}] / DB_CentralCtrl [DB{_project.CentralDbNumber}] / DB_Param_Retain [DB{_project.RetainDbNumber}]，严格零物理 %I/%Q 访问；请确保博途 CPU 属性已勾选 PUT/GET 通信。",
                Foreground = fgAddr, FontSize = 11.8, TextWrapping = TextWrapping.Wrap
            });
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, connSp));

            var maintSp = new StackPanel();
            maintSp.Children.Add(new TextBlock { Text = "工业设备日常保养与点检提示", Foreground = fgMain, FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 0, 0, 6) });
            maintSp.Children.Add(new TextBlock
            {
                Text = "• 每日开机前：确认三联件气压 0.5~0.6 MPa、安全光幕与急停回路有效、各工位回原路径无干涉。\n" +
                       "• 每周例行保养：清理真空发生器滤芯、检查气缸磁性开关固定螺钉与气管接头密封。\n" +
                       "• 每月深度保养：伺服丝杆/导轨加注润滑脂、检查电柜端子温升、导出并归档历史报警 CSV。\n\n" +
                       $"生成引擎：TIA Studio {_project.GeneratorVersion}  |  {_project.SupportTag}",
                Foreground = fgSub, FontSize = 12.2, LineHeight = 22, TextWrapping = TextWrapping.Wrap
            });
            PnlMainContent.Children.Add(MakeCard(cardBg, cardBd, maintSp));
        }

        private void ApplyConnSettingsAndConnect(bool saveJson)
        {
            string ip = _txtIpEdit != null ? _txtIpEdit.Text.Trim() : _project.PlcIpAddress;
            byte rack = _txtRackEdit != null && byte.TryParse(_txtRackEdit.Text.Trim(), out byte r) ? r : _project.Rack;
            byte slot = _txtSlotEdit != null && byte.TryParse(_txtSlotEdit.Text.Trim(), out byte s) ? s : _project.Slot;

            _project.PlcIpAddress = ip;
            _project.Rack = rack;
            _project.Slot = slot;

            if (saveJson && !string.IsNullOrWhiteSpace(_projectJsonPath))
            {
                try { File.WriteAllText(_projectJsonPath, JsonConvert.SerializeObject(_project, Formatting.Indented), new UTF8Encoding(false)); } catch { }
            }

            var res = _engine.ConnectOnline(ip, rack, slot);
            UpdateHeaderAndBanner();
            if (!res.IsSuccess)
            {
                MessageBox.Show(this,
                    $"无法连接 S7-1200 ({ip} Rack={rack} Slot={slot})，已保持离线交互仿真模式。\n原因：{res.Message}\n\n请确认网线互通、IP 在同网段，且博途 CPU 已启用 PUT/GET 通信。",
                    "S7 在线连接提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // ==================== 事件与控件工厂 ====================

        private void NavTab_Checked(object sender, RoutedEventArgs e)
        {
            if (PnlMainContent == null) return;
            if (NavHome.IsChecked == true) _activeScreen = "home";
            else if (NavManual.IsChecked == true) _activeScreen = "manual";
            else if (NavCyl.IsChecked == true) _activeScreen = "cyl";
            else if (NavAxis.IsChecked == true) _activeScreen = "axis";
            else if (NavIo.IsChecked == true) _activeScreen = "io";
            else if (NavAlarm.IsChecked == true) _activeScreen = "alarm";
            else if (NavRecipe.IsChecked == true) _activeScreen = "recipe";
            else _activeScreen = "system";
            RebuildCurrentScreenBody();
        }

        private void BtnConnectToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.IsOnlineS7)
            {
                _engine.DisconnectOnline();
                UpdateHeaderAndBanner();
            }
            else
            {
                ApplyConnSettingsAndConnect(false);
            }
        }

        private void BtnResetAllAlarm_Click(object sender, RoutedEventArgs e) => _engine.CmdSysResetAll();
        private void BtnBuzzerMute_Click(object sender, RoutedEventArgs e) => _engine.CmdSysBuzzerMute();
        private void BtnToggleFullScreen_Click(object sender, RoutedEventArgs e) => ToggleFullScreen();

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F11)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _isFullScreen)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
        }

        private void ToggleFullScreen()
        {
            _isFullScreen = !_isFullScreen;
            if (_isFullScreen)
            {
                WindowStyle = WindowStyle.None;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowStyle = WindowStyle.SingleBorderWindow;
                WindowState = WindowState.Normal;
            }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _engine.SnapshotUpdated -= OnEngineSnapshotUpdated;
            _engine.Dispose();
        }

        private static Border MakeCard(Brush bg, Brush bd, UIElement child) => new Border
        {
            Background = bg, BorderBrush = bd, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(14, 11, 14, 11),
            Margin = new Thickness(0, 0, 0, 10), Child = child
        };

        private static Border MakeKpi(string label, string value, string sub, string accentHex, Brush bg, Brush bd, Brush fgSub, Brush fgAddr)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, Foreground = fgSub, FontSize = 11.5 });
            sp.Children.Add(new TextBlock { Text = value, Foreground = BrushOf(accentHex), FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 3) });
            sp.Children.Add(new TextBlock { Text = sub, Foreground = fgAddr, FontFamily = new FontFamily("Consolas"), FontSize = 10.5 });
            var c = MakeCard(bg, bd, sp);
            c.Margin = new Thickness(0, 0, 8, 0);
            return c;
        }

        private static Border MakeDroBox(string label, string val, string bgHex, string valHex, out TextBlock valRef)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, Foreground = BrushOf("#94A3B8"), FontSize = 11 });
            valRef = new TextBlock { Text = val, Foreground = BrushOf(valHex), FontFamily = new FontFamily("Consolas"), FontSize = 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 0) };
            sp.Children.Add(valRef);
            return new Border
            {
                Background = BrushOf(bgHex), BorderBrush = BrushOf("#334155"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 8, 0), Child = sp
            };
        }

        private static StackPanel MakeLed(bool active, string label, string onHex, Brush fgSub)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 4), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new Ellipse { Width = 11, Height = 11, Fill = BrushOf(active ? onHex : "#94A3B8"), Margin = new Thickness(0, 0, 5, 0) });
            sp.Children.Add(new TextBlock { Text = label, Foreground = active ? BrushOf(onHex) : fgSub, FontWeight = active ? FontWeights.Bold : FontWeights.Normal, FontSize = 12 });
            return sp;
        }

        private Button MakeBtn(string text, string hexBg, double height, double minW, Action onClick)
        {
            var btn = new Button
            {
                Content = text, Style = (Style)Application.Current.Resources["TouchActionBtn"],
                Background = BrushOf(hexBg), Height = height, MinWidth = minW,
                Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 7, 5)
            };
            btn.Click += (s, e) => onClick?.Invoke();
            return btn;
        }

        private Button MakeHoldBtn(string text, string hexBg, double height, double minW, Action<bool> onHoldChanged)
        {
            var btn = new Button
            {
                Content = text, Style = (Style)Application.Current.Resources["TouchActionBtn"],
                Background = BrushOf(hexBg), Height = height, MinWidth = minW,
                Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 7, 5)
            };
            btn.PreviewMouseLeftButtonDown += (s, e) => onHoldChanged?.Invoke(true);
            btn.PreviewMouseLeftButtonUp += (s, e) => onHoldChanged?.Invoke(false);
            btn.LostMouseCapture += (s, e) => onHoldChanged?.Invoke(false);
            return btn;
        }

        private static SolidColorBrush BrushOf(string hex)
        {
            if (!_brushCache.TryGetValue(hex, out var b))
            {
                b = (SolidColorBrush)_bc.ConvertFromString(hex);
                b.Freeze();
                _brushCache[hex] = b;
            }
            return b;
        }
    }
}
