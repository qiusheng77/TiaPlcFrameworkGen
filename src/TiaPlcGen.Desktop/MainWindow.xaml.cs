using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TiaPlcGen.CommBridge;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;
using TiaPlcGen.Desktop.Services;
using TiaPlcGen.Openness;

namespace TiaPlcGen.Desktop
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
        public string DisplayTitle { get; set; } = "未绑定 (仅生成隔离映射信号)";
        public ActuatorTemplate Template { get; set; }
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

        public Brush BadgeBg
        {
            get
            {
                switch (Point?.Direction)
                {
                    case IoDirection.DI: return new SolidColorBrush(Color.FromRgb(220, 252, 231));
                    case IoDirection.DO: return new SolidColorBrush(Color.FromRgb(219, 234, 254));
                    case IoDirection.AI: return new SolidColorBrush(Color.FromRgb(243, 232, 255));
                    case IoDirection.AO: return new SolidColorBrush(Color.FromRgb(255, 237, 213));
                    default: return Brushes.LightGray;
                }
            }
        }

        public Brush BadgeFg
        {
            get
            {
                switch (Point?.Direction)
                {
                    case IoDirection.DI: return new SolidColorBrush(Color.FromRgb(21, 128, 61));
                    case IoDirection.DO: return new SolidColorBrush(Color.FromRgb(29, 78, 216));
                    case IoDirection.AI: return new SolidColorBrush(Color.FromRgb(126, 34, 206));
                    case IoDirection.AO: return new SolidColorBrush(Color.FromRgb(194, 65, 12));
                    default: return Brushes.Black;
                }
            }
        }
    }

    public partial class MainWindow : Window
    {
        private PlcSolutionConfig _solution;
        private PlcProjectConfig _currentPlc;
        private TemplateRepository _templateRepo;
        private SubDeviceConfig _currentSubDevice;
        private ActuatorConfig _currentActuator;
        private ArchSelectedNodeKind _selectedNodeKind = ArchSelectedNodeKind.Actuator;
        private bool _suppressUiEvents;

        private readonly S1200OnlineMonitorService _onlineService = new S1200OnlineMonitorService();
        private List<InstalledTiaPortalInfo> _installedPortals = new List<InstalledTiaPortalInfo>();
        private UserSettings _userSettings = new UserSettings();
        private string _selectedTemplateCategoryKey = "__ALL__";
        private bool _isOpennessBusy;

        public MainWindow()
        {
            InitializeComponent();
            InitializeWorkspace();
        }

        private void InitializeWorkspace()
        {
            _suppressUiEvents = true;

            _userSettings = UserSettingsService.Load();

            string templatesDir = LocateTemplatesDirectory();
            _templateRepo = new TemplateRepository(templatesDir);
            _templateRepo.Reload();

            CmbTiaVersion.ItemsSource = Enum.GetValues(typeof(TiaVersion)).Cast<TiaVersion>().ToList();

            // 默认以极简起步模板启动（1 台 PLC -> 1 个工位 -> 1 台示例设备），保持界面清爽，其余由用户自由添加
            _solution = PlcSolutionConfig.CreateMinimalStarterSolution();
            _currentPlc = _solution.Plcs.First();
            _currentSubDevice = _currentPlc.SubDevices.FirstOrDefault();
            _currentActuator = _currentSubDevice?.Actuators.FirstOrDefault();
            _selectedNodeKind = _currentActuator != null ? ArchSelectedNodeKind.Actuator : ArchSelectedNodeKind.PlcRoot;

            SyncPlcGlobalFieldsFromProject();
            RefreshProgramTypeDropdown();
            RefreshPlcSwitcherUi();
            RefreshOpennessEnvironmentInfo();
            RefreshTemplatesGrid();
            RefreshOnlineDebugTable();
            BindSelectedNodeToBottomPanel();
            UpdateSavedPathIndicators();
            UpdateGlobalSummaryBadges();

            _suppressUiEvents = false;
            Loaded += (s, e) => RenderArchitectureTreeCanvas();
            UpdateStatusBar($"就绪 · 极简起步模板已载入（点击右上角「载入示例」可体验双 PLC 完整产线）");
        }

        private void UpdateSavedPathIndicators()
        {
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;

            if (TxtTiaOutputDir != null)
                TxtTiaOutputDir.Text = _userSettings.LastTiaProjectDir ?? string.Empty;
            if (TxtDowngradeSrcDir != null && string.IsNullOrWhiteSpace(TxtDowngradeSrcDir.Text) && !string.IsNullOrWhiteSpace(_userSettings.LastDowngradeSrcDir))
                TxtDowngradeSrcDir.Text = _userSettings.LastDowngradeSrcDir;

            if (LblSidebarSavedPath != null)
            {
                string preferred = !string.IsNullOrWhiteSpace(_userSettings.LastTiaProjectDir)
                    ? _userSettings.LastTiaProjectDir
                    : (!string.IsNullOrWhiteSpace(_userSettings.LastConfigFilePath)
                        ? Path.GetDirectoryName(_userSettings.LastConfigFilePath)
                        : string.Empty);

                if (string.IsNullOrWhiteSpace(preferred))
                {
                    LblSidebarSavedPath.Text = "输出: 尚未设置目录";
                    LblSidebarSavedPath.ToolTip = "点击右侧「改路径」可提前固定并记住输出目录";
                }
                else
                {
                    string leaf = Path.GetFileName(preferred.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    LblSidebarSavedPath.Text = $"目录: {(string.IsNullOrEmpty(leaf) ? preferred : leaf)}";
                    LblSidebarSavedPath.ToolTip =
                        $"博途输出目录: {_userSettings.LastTiaProjectDir}\n" +
                        $"配置文件路径: {_userSettings.LastConfigFilePath}\n" +
                        $"源码导出目录: {_userSettings.LastExportBundleDir}";
                }
            }

            _suppressUiEvents = prev;
        }

        private void BtnLoadFullDemo_Click(object sender, RoutedEventArgs e)
        {
            _solution = PlcSolutionConfig.CreateSampleSolution();
            SwitchActivePlc(_solution.Plcs[0], ArchSelectedNodeKind.Actuator);
            UpdateStatusBar("已载入双 PLC 完整产线演示方案（2 台 PLC、3 个隔离工位、7 台设备）");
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

        // ==================== 多 PLC 站点切换与管理栏 ====================

        private void RefreshPlcSwitcherUi()
        {
            if (PnlPlcPills == null || _solution == null) return;
            PnlPlcPills.Children.Clear();
            LblPlcCountBadge.Text = $"{_solution.Plcs.Count} 台";

            foreach (var plc in _solution.Plcs)
            {
                bool active = plc == _currentPlc;
                string cpuShort = (plc.CpuModel ?? "CPU 1214C").Split('(')[0].Trim();
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(11, 5, 11, 5),
                    Margin = new Thickness(0, 0, 8, 0),
                    Cursor = Cursors.Hand,
                    Background = active
                        ? new SolidColorBrush(Color.FromRgb(37, 99, 235))
                        : new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                    BorderBrush = active
                        ? new SolidColorBrush(Color.FromRgb(37, 99, 235))
                        : new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                    BorderThickness = new Thickness(1),
                    ToolTip = $"{plc.ProjectName} | {plc.CpuModel} | {plc.PlcIpAddress} | {plc.SubDevices.Count} 工位"
                };

                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(59, 130, 246)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                });
                sp.Children.Add(new TextBlock
                {
                    Text = plc.ProjectName,
                    Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                    FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                });
                sp.Children.Add(new TextBlock
                {
                    Text = $" · {cpuShort.Replace("CPU ", "")} ({plc.SubDevices.Count}工位)",
                    Foreground = active ? new SolidColorBrush(Color.FromRgb(219, 234, 254)) : new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                });

                pill.Child = sp;
                var captured = plc;
                pill.MouseLeftButtonUp += (s, e) => SwitchActivePlc(captured);
                PnlPlcPills.Children.Add(pill);
            }

            // 同步代码预览页与联调页的 PLC 下拉框
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            if (CmbPreviewPlc != null)
            {
                CmbPreviewPlc.ItemsSource = null;
                CmbPreviewPlc.ItemsSource = _solution.Plcs;
                CmbPreviewPlc.SelectedItem = _currentPlc;
            }
            if (CmbOnlinePlc != null)
            {
                CmbOnlinePlc.ItemsSource = null;
                CmbOnlinePlc.ItemsSource = _solution.Plcs;
                CmbOnlinePlc.SelectedItem = _currentPlc;
            }
            _suppressUiEvents = prev;
        }

        private void SwitchActivePlc(PlcProjectConfig targetPlc, ArchSelectedNodeKind? preferKind = null)
        {
            if (targetPlc == null) return;
            _currentPlc = targetPlc;
            _currentSubDevice = _currentPlc.SubDevices.FirstOrDefault();
            _currentActuator = _currentSubDevice?.Actuators.FirstOrDefault();
            _selectedNodeKind = preferKind ?? (_currentActuator != null ? ArchSelectedNodeKind.Actuator : ArchSelectedNodeKind.PlcRoot);

            _suppressUiEvents = true;
            SyncPlcGlobalFieldsFromProject();
            _suppressUiEvents = false;

            RefreshPlcSwitcherUi();
            BindSelectedNodeToBottomPanel();
            RenderArchitectureTreeCanvas();
            UpdateGlobalSummaryBadges();
            if (NavCodePreview.IsChecked == true) RefreshCodePreviewList();
            if (NavToolbox.IsChecked == true) RefreshOnlineDebugTable();
            UpdateStatusBar($"已切换当前控制器: {_currentPlc.ProjectName} ({_currentPlc.CpuModel})");
        }

        private void BtnAddPlc_Click(object sender, RoutedEventArgs e)
        {
            int nextNum = _solution.Plcs.Count + 1;
            string plcName = $"PLC_{nextNum:D2}_新增控制器";
            int suffix = nextNum;
            while (_solution.Plcs.Any(p => string.Equals(p.ProjectName, plcName, StringComparison.OrdinalIgnoreCase)))
            {
                suffix++;
                plcName = $"PLC_{suffix:D2}_新增控制器";
            }

            var newPlc = new PlcProjectConfig
            {
                ProjectName = plcName,
                TargetTiaVersion = _solution.TargetTiaVersion,
                GenerationMode = _solution.GenerationMode,
                CpuModel = "CPU 1214C DC/DC/DC",
                CpuOrderNumber = "6ES7 214-1AG40-0XB0/V4.4",
                PlcIpAddress = $"192.168.0.{10 * nextNum}",
                HmiDbBaseNumber = 100
            };

            var defaultSt = new SubDeviceConfig
            {
                Name = "工位1_默认工站",
                Description = "新建独立工位模块",
                CodePrefix = "St01",
                GenerateSequenceBlock = true
            };
            var defaultAct = new ActuatorConfig
            {
                Name = "示例驱动电机",
                SymbolName = "Motor_01",
                TemplateId = "MotorSimple"
            };
            QuickIoAllocator.ApplyTemplateSlotsToActuator(defaultSt, defaultAct, _templateRepo.GetById("MotorSimple"));
            defaultSt.Actuators.Add(defaultAct);
            newPlc.SubDevices.Add(defaultSt);

            _solution.Plcs.Add(newPlc);
            SwitchActivePlc(newPlc, ArchSelectedNodeKind.PlcRoot);
            UpdateStatusBar($"已新增控制器 [{newPlc.ProjectName}]，当前工程共 {_solution.Plcs.Count} 台 PLC");
        }

        private void BtnDeletePlc_Click(object sender, RoutedEventArgs e)
        {
            if (_solution.Plcs.Count <= 1)
            {
                MessageBox.Show(this, "工程中至少需要保留 1 台 PLC 控制器，无法删除最后一台。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(this, $"确定删除 PLC 控制器 [{_currentPlc.ProjectName}] 及其下属的 {_currentPlc.SubDevices.Count} 个工位模块吗？",
                "确认删除 PLC", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            _solution.Plcs.Remove(_currentPlc);
            SwitchActivePlc(_solution.Plcs[0]);
        }

        // ==================== 可视化三层架构拓扑树绘制引擎 (PLC -> 隔离工位 -> 设备) ====================

        private bool _isRenderingArchTree;

        private void ArchScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_isRenderingArchTree) return;
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) < 2) return;
            RenderArchitectureTreeCanvas();
        }

        public void RenderArchitectureTreeCanvas()
        {
            if (ArchTreeCanvas == null || _currentPlc == null || _isRenderingArchTree) return;
            _isRenderingArchTree = true;
            try
            {
                RenderArchitectureTreeCanvasCore();
            }
            finally
            {
                _isRenderingArchTree = false;
            }
        }

        private void RenderArchitectureTreeCanvasCore()
        {
            ArchTreeCanvas.Children.Clear();

            const double plcW = 286, plcH = 52, topY1 = 12;
            const double stW = 224, stH = 54, topY2 = 90;
            const double actW = 160, actH = 52, topY3 = 172;
            const double leafGap = 12, stationGroupGap = 28;

            var dict = _templateRepo.GetTemplateDictionary();
            var stations = _currentPlc.SubDevices;

            var stSpans = new List<double>();
            foreach (var st in stations)
            {
                int leafCnt = Math.Max(1, st.Actuators.Count);
                double leavesSpan = leafCnt * actW + (leafCnt - 1) * leafGap;
                stSpans.Add(Math.Max(stW, leavesSpan));
            }

            double totalTreeW = stSpans.Count > 0
                ? stSpans.Sum() + (stSpans.Count - 1) * stationGroupGap
                : plcW;
            totalTreeW = Math.Max(totalTreeW, plcW) + 48;

            double viewportW = ArchScrollViewer != null && ArchScrollViewer.ViewportWidth > 100
                ? ArchScrollViewer.ViewportWidth - 4
                : (ArchScrollViewer != null && ArchScrollViewer.ActualWidth > 100 ? ArchScrollViewer.ActualWidth - 24 : 1060);

            double canvasW = Math.Max(viewportW, totalTreeW);
            ArchTreeCanvas.Width = canvasW;
            ArchTreeCanvas.Height = stations.Any(s => s.Actuators.Count > 0) ? 236 : 160;

            double curX = (canvasW - (totalTreeW - 48)) / 2.0;
            var stCenterXs = new List<double>();

            var normalLineBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            var activeLineBrush = new SolidColorBrush(Color.FromRgb(37, 99, 235));

            for (int i = 0; i < stations.Count; i++)
            {
                var st = stations[i];
                double span = stSpans[i];
                double stCenterX = curX + span / 2.0;
                stCenterXs.Add(stCenterX);

                bool isStationInActivePath = (_selectedNodeKind == ArchSelectedNodeKind.Station && _currentSubDevice == st)
                                          || (_selectedNodeKind == ArchSelectedNodeKind.Actuator && _currentSubDevice == st);

                if (st.Actuators.Count > 0)
                {
                    double leavesTotalW = st.Actuators.Count * actW + (st.Actuators.Count - 1) * leafGap;
                    double leafStartX = stCenterX - leavesTotalW / 2.0;

                    for (int j = 0; j < st.Actuators.Count; j++)
                    {
                        var act = st.Actuators[j];
                        double ax = leafStartX + j * (actW + leafGap);
                        double aCenter = ax + actW / 2.0;

                        bool isActSelected = (_selectedNodeKind == ArchSelectedNodeKind.Actuator && _currentActuator == act);
                        DrawOrthogonalBranchLine(stCenterX, topY2 + stH, aCenter, topY3, 158,
                            isActSelected ? activeLineBrush : normalLineBrush,
                            isActSelected ? 2.2 : 1.5);

                        var actCard = BuildActuatorNodeCard(st, act, dict, actW, actH, isActSelected);
                        Canvas.SetLeft(actCard, ax);
                        Canvas.SetTop(actCard, topY3);
                        ArchTreeCanvas.Children.Add(actCard);
                    }
                }

                bool isStExactSelected = (_selectedNodeKind == ArchSelectedNodeKind.Station && _currentSubDevice == st);
                var stCard = BuildStationNodeCard(st, stW, stH, isStExactSelected, isStationInActivePath);
                Canvas.SetLeft(stCard, stCenterX - stW / 2.0);
                Canvas.SetTop(stCard, topY2);
                ArchTreeCanvas.Children.Add(stCard);

                curX += span + stationGroupGap;
            }

            double plcCenterX = stCenterXs.Count > 0
                ? (stCenterXs.First() + stCenterXs.Last()) / 2.0
                : canvasW / 2.0;

            for (int i = 0; i < stations.Count; i++)
            {
                var st = stations[i];
                bool highlight = (_currentSubDevice == st && _selectedNodeKind != ArchSelectedNodeKind.PlcRoot);
                DrawOrthogonalBranchLine(plcCenterX, topY1 + plcH, stCenterXs[i], topY2, 76,
                    highlight ? activeLineBrush : normalLineBrush,
                    highlight ? 2.2 : 1.6);
            }

            bool isPlcSelected = (_selectedNodeKind == ArchSelectedNodeKind.PlcRoot);
            var plcCard = BuildPlcRootNodeCard(plcW, plcH, isPlcSelected);
            Canvas.SetLeft(plcCard, plcCenterX - plcW / 2.0);
            Canvas.SetTop(plcCard, topY1);
            ArchTreeCanvas.Children.Add(plcCard);
        }

        private void DrawOrthogonalBranchLine(double x1, double y1, double x2, double y2, double midY, Brush stroke, double thickness)
        {
            var poly = new Polyline
            {
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeLineJoin = PenLineJoin.Round,
                Points = new PointCollection
                {
                    new Point(x1, y1),
                    new Point(x1, midY),
                    new Point(x2, midY),
                    new Point(x2, y2)
                }
            };
            Panel.SetZIndex(poly, 0);
            ArchTreeCanvas.Children.Add(poly);

            var dot = new Ellipse { Width = 5, Height = 5, Fill = stroke };
            Canvas.SetLeft(dot, x2 - 2.5);
            Canvas.SetTop(dot, y2 - 3);
            Panel.SetZIndex(dot, 1);
            ArchTreeCanvas.Children.Add(dot);
        }

        private FrameworkElement BuildPlcRootNodeCard(double w, double h, bool isSelected)
        {
            var bd = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(8),
                Background = isSelected
                    ? new SolidColorBrush(Color.FromRgb(30, 58, 138))
                    : new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                BorderBrush = isSelected
                    ? new SolidColorBrush(Color.FromRgb(96, 165, 250))
                    : new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                BorderThickness = new Thickness(isSelected ? 2.5 : 1.5),
                Padding = new Thickness(12, 6, 12, 6),
                Cursor = Cursors.Hand,
                ToolTip = "点击配置本台 PLC 控制器参数并查看博途项目树分层文件夹预览"
            };
            Panel.SetZIndex(bd, 5);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 3, 7, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = "PLC", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 11.5 }
            };
            Grid.SetColumn(badge, 0);

            string cpuShort = (_currentPlc.CpuModel ?? "CPU 1214C").Split('(')[0].Trim();
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = _currentPlc.ProjectName,
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 12.8,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            sp.Children.Add(new TextBlock
            {
                Text = $"{cpuShort} · {_currentPlc.TargetTiaVersion} · OB1_Main",
                Foreground = new SolidColorBrush(Color.FromRgb(147, 197, 253)),
                FontSize = 10.8,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(sp, 1);

            grid.Children.Add(badge);
            grid.Children.Add(sp);
            bd.Child = grid;

            bd.MouseLeftButtonUp += (s, e) =>
            {
                _selectedNodeKind = ArchSelectedNodeKind.PlcRoot;
                BindSelectedNodeToBottomPanel();
                RenderArchitectureTreeCanvas();
            };
            return bd;
        }

        private FrameworkElement BuildStationNodeCard(SubDeviceConfig st, double w, double h, bool isExactSelected, bool isInPath)
        {
            var bd = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(8),
                Background = isExactSelected
                    ? new SolidColorBrush(Color.FromRgb(239, 246, 255))
                    : Brushes.White,
                BorderBrush = isExactSelected
                    ? new SolidColorBrush(Color.FromRgb(37, 99, 235))
                    : (isInPath ? new SolidColorBrush(Color.FromRgb(147, 197, 253)) : new SolidColorBrush(Color.FromRgb(203, 213, 225))),
                BorderThickness = new Thickness(isExactSelected ? 2 : 1.2),
                Padding = new Thickness(10, 5, 10, 5),
                Cursor = Cursors.Hand,
                ToolTip = $"点击查看本模块独立隔离映射块 {TiaFolderLayout.IoDbName(st)} 及全部信号总览"
            };
            Panel.SetZIndex(bd, 5);

            var dp = new DockPanel();
            var addBtn = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(239, 246, 255)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(191, 219, 254)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Width = 22,
                Height = 22,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"在 [{st.Name}] 下新增设备节点",
                Child = new TextBlock
                {
                    Text = "+",
                    Foreground = new SolidColorBrush(Color.FromRgb(37, 99, 235)),
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, -1, 0, 0)
                }
            };
            DockPanel.SetDock(addBtn, Dock.Right);
            addBtn.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                _currentSubDevice = st;
                BtnAddActuator_Click(s, new RoutedEventArgs());
            };

            int hmiNum = TiaFolderLayout.HmiDbNumber(_currentPlc, st);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            sp.Children.Add(new TextBlock
            {
                Text = st.Name,
                Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                FontWeight = FontWeights.Bold,
                FontSize = 12.2,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            sp.Children.Add(new TextBlock
            {
                Text = $"{TiaFolderLayout.IoDbName(st)} · DB{hmiNum} · {st.Actuators.Count}设备",
                Foreground = new SolidColorBrush(Color.FromRgb(21, 128, 61)),
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 10.6,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            dp.Children.Add(addBtn);
            dp.Children.Add(sp);
            bd.Child = dp;

            bd.MouseLeftButtonUp += (s, e) =>
            {
                _currentSubDevice = st;
                _selectedNodeKind = ArchSelectedNodeKind.Station;
                BindSelectedNodeToBottomPanel();
                RenderArchitectureTreeCanvas();
            };
            return bd;
        }

        private FrameworkElement BuildActuatorNodeCard(
            SubDeviceConfig st,
            ActuatorConfig act,
            IDictionary<string, ActuatorTemplate> dict,
            double w,
            double h,
            bool isSelected)
        {
            ActuatorTemplate tpl = null;
            if (!string.IsNullOrEmpty(act.TemplateId))
                dict.TryGetValue(act.TemplateId, out tpl);

            Color dotColor = Color.FromRgb(148, 163, 184);
            string shortType = "未绑定";
            if (tpl != null)
            {
                shortType = tpl.FbName.Replace("FB_", "");
                if (tpl.Category.Contains("电机")) dotColor = Color.FromRgb(124, 58, 237);
                else if (tpl.Category.Contains("气")) dotColor = Color.FromRgb(16, 185, 129);
                else dotColor = Color.FromRgb(245, 158, 11);
            }

            int ptCount = act.DiPoints.Count + act.DoPoints.Count + act.AiPoints.Count + act.AoPoints.Count;

            var bd = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(7),
                Background = isSelected
                    ? new SolidColorBrush(Color.FromRgb(239, 246, 255))
                    : Brushes.White,
                BorderBrush = isSelected
                    ? new SolidColorBrush(Color.FromRgb(37, 99, 235))
                    : new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                Padding = new Thickness(9, 6, 9, 6),
                Cursor = Cursors.Hand
            };
            Panel.SetZIndex(bd, 5);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(dotColor),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            });
            titleRow.Children.Add(new TextBlock
            {
                Text = act.Name,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                MaxWidth = w - 28,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            sp.Children.Add(titleRow);
            sp.Children.Add(new TextBlock
            {
                Text = $"{shortType} · {ptCount}信号",
                FontSize = 10.6,
                Foreground = isSelected
                    ? new SolidColorBrush(Color.FromRgb(37, 99, 235))
                    : new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                Margin = new Thickness(12, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            bd.Child = sp;
            bd.MouseLeftButtonUp += (s, e) =>
            {
                _currentSubDevice = st;
                _currentActuator = act;
                _selectedNodeKind = ArchSelectedNodeKind.Actuator;
                BindSelectedNodeToBottomPanel();
                RenderArchitectureTreeCanvas();
            };
            return bd;
        }

        // ==================== 下半部分：根据选中拓扑节点联动绑定 ====================

        private void BindSelectedNodeToBottomPanel()
        {
            if (BottomPanelActuator == null) return;
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;

            BottomPanelActuator.Visibility = _selectedNodeKind == ArchSelectedNodeKind.Actuator ? Visibility.Visible : Visibility.Collapsed;
            BottomPanelStation.Visibility = _selectedNodeKind == ArchSelectedNodeKind.Station ? Visibility.Visible : Visibility.Collapsed;
            BottomPanelPlcRoot.Visibility = _selectedNodeKind == ArchSelectedNodeKind.PlcRoot ? Visibility.Visible : Visibility.Collapsed;

            if (_selectedNodeKind == ArchSelectedNodeKind.Actuator)
            {
                BindCurrentActuatorToUi();
            }
            else if (_selectedNodeKind == ArchSelectedNodeKind.Station && _currentSubDevice != null)
            {
                string ioDb = TiaFolderLayout.IoDbName(_currentSubDevice);
                string hmiDb = TiaFolderLayout.HmiDbName(_currentSubDevice);
                int hmiNum = TiaFolderLayout.HmiDbNumber(_currentPlc, _currentSubDevice);
                LblStationBreadcrumb.Text = $"{_currentPlc.ProjectName} > {_currentSubDevice.Name}";
                TxtSubName.Text = _currentSubDevice.Name;
                TxtSubPrefix.Text = _currentSubDevice.CodePrefix;
                TxtSubDesc.Text = _currentSubDevice.Description;
                LblStationIsolationBanner.Text =
                    $"本模块独立隔离资源：映射块 {ioDb}  ·  非优化控制块 {hmiDb} [DB{hmiNum}]  ·  用户手填映射 {TiaFolderLayout.MapInFcName(_currentSubDevice)} / {TiaFolderLayout.MapOutFcName(_currentSubDevice)}";

                var summaryRows = new List<UnifiedIoRowVm>();
                foreach (var a in _currentSubDevice.Actuators)
                {
                    foreach (var p in a.DiPoints.Concat(a.DoPoints).Concat(a.AiPoints).Concat(a.AoPoints))
                    {
                        summaryRows.Add(new UnifiedIoRowVm
                        {
                            OwnerActuatorName = a.Name,
                            IsolatedDbName = ioDb,
                            Point = p
                        });
                    }
                }
                GridStationSummaryIo.ItemsSource = summaryRows;
            }
            else
            {
                SyncPlcGlobalFieldsFromProject();
                UpdatePlcArchitectureSummaryBox();
            }

            _suppressUiEvents = prev;
        }

        private void UpdatePlcArchitectureSummaryBox()
        {
            if (_currentPlc == null) return;
            if (LblPlcArchSummaryText != null)
            {
                LblPlcArchSummaryText.Text =
                    $"当前 PLC：{_currentPlc.SubDevices.Count} 个隔离工位 · {_currentPlc.SubDevices.Sum(s => s.Actuators.Count)} 台设备  |  " +
                    $"DI:{_currentPlc.TotalDiCount}  DO:{_currentPlc.TotalDoCount}  AI:{_currentPlc.TotalAiCount}  AO:{_currentPlc.TotalAoCount}";
            }
            if (TxtFolderTreePreview != null)
            {
                TxtFolderTreePreview.Text = TiaFolderLayout.BuildTreePreview(_currentPlc, _templateRepo.GetTemplateDictionary());
            }
        }

        private void SyncPlcGlobalFieldsFromProject()
        {
            if (_solution == null || _currentPlc == null) return;
            if (_currentPlc.CommSuite == null) _currentPlc.CommSuite = new PlcCommSuiteConfig();

            TxtSolutionName.Text = _solution.SolutionName;
            TxtProjectName.Text = _currentPlc.ProjectName;
            CmbTiaVersion.SelectedItem = _currentPlc.TargetTiaVersion;
            CmbGenMode.SelectedIndex = _currentPlc.GenerationMode == CodeGenMode.AllScl ? 0
                                     : (_currentPlc.GenerationMode == CodeGenMode.HybridSclLad ? 1 : 2);
            TxtOverviewPlcIp.Text = _currentPlc.PlcIpAddress;
            TxtHmiBaseDb.Text = _currentPlc.HmiDbBaseNumber.ToString();
            if (TxtPlcIp != null) TxtPlcIp.Text = _currentPlc.PlcIpAddress;

            foreach (ComboBoxItem item in CmbCpuOrder.Items)
            {
                string tag = item.Tag?.ToString() ?? string.Empty;
                if (!string.IsNullOrEmpty(tag) &&
                    !string.IsNullOrEmpty(_currentPlc.CpuOrderNumber) &&
                    tag.Split('/')[0].Equals(_currentPlc.CpuOrderNumber.Split('/')[0], StringComparison.OrdinalIgnoreCase))
                {
                    CmbCpuOrder.SelectedItem = item;
                    break;
                }
            }

            var port = _currentPlc.Rs485Ports.FirstOrDefault();
            if (port != null)
            {
                TxtHwId485.Text = port.HwIdentifier.ToString();
                TxtBaud485.Text = port.BaudRate.ToString();
            }

            // 同步 8 大工业通讯协议勾选与参数
            var cs = _currentPlc.CommSuite;
            if (ChkSuiteRtuMaster != null)
            {
                ChkSuiteRtuMaster.IsChecked = cs.EnableModbusRtuMaster;
                ChkSuiteRtuSlave.IsChecked = cs.EnableModbusRtuSlave;
                TxtSuiteRtuSlaveAddr.Text = cs.RtuSlaveAddress.ToString();
                TxtSuiteRtuSlaveHw.Text = cs.RtuSlaveHwId.ToString();

                ChkSuiteTcpClient.IsChecked = cs.EnableModbusTcpClient;
                ChkSuiteTcpServer.IsChecked = cs.EnableModbusTcpServer;
                TxtSuiteTcpSrvPort.Text = cs.TcpServerPort.ToString();
                TxtSuiteTcpSrvConn.Text = cs.TcpServerConnId.ToString();

                ChkSuiteS7PutGet.IsChecked = cs.EnableS7PutGet;
                TxtSuiteS7ConnId.Text = cs.S7ConnectionId.ToString();
                TxtSuiteS7PartnerDb.Text = cs.S7PartnerDbNumber.ToString();

                ChkSuiteTcpSocket.IsChecked = cs.EnableTcpSocket;
                TxtSuiteSocketIp.Text = cs.SocketRemoteIp;
                TxtSuiteSocketPort.Text = cs.SocketRemotePort.ToString();

                ChkSuiteSerialPtp.IsChecked = cs.EnableSerialPtp;
                TxtSuitePtpHw.Text = cs.PtpPortHwId.ToString();

                ChkSuiteProfinetIo.IsChecked = cs.EnableProfinetIo;
                TxtSuitePnWd.Text = cs.ProfinetWatchdogMs.ToString();
            }
        }

        private void PlcRootTab_Checked(object sender, RoutedEventArgs e)
        {
            if (PnlPlcBasicParams == null || PnlPlcCommSuite == null) return;
            PnlPlcBasicParams.Visibility = TabPlcBasic.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PnlPlcCommSuite.Visibility = TabPlcComm.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PlcCommSuite_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents || _currentPlc == null) return;
            if (_currentPlc.CommSuite == null) _currentPlc.CommSuite = new PlcCommSuiteConfig();
            var cs = _currentPlc.CommSuite;
            cs.EnableModbusRtuMaster = ChkSuiteRtuMaster.IsChecked == true;
            cs.EnableModbusRtuSlave = ChkSuiteRtuSlave.IsChecked == true;
            cs.EnableModbusTcpClient = ChkSuiteTcpClient.IsChecked == true;
            cs.EnableModbusTcpServer = ChkSuiteTcpServer.IsChecked == true;
            cs.EnableS7PutGet = ChkSuiteS7PutGet.IsChecked == true;
            cs.EnableTcpSocket = ChkSuiteTcpSocket.IsChecked == true;
            cs.EnableSerialPtp = ChkSuiteSerialPtp.IsChecked == true;
            cs.EnableProfinetIo = ChkSuiteProfinetIo.IsChecked == true;
            UpdatePlcArchitectureSummaryBox();
        }

        private void PlcCommSuiteParam_Changed(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentPlc == null) return;
            if (_currentPlc.CommSuite == null) _currentPlc.CommSuite = new PlcCommSuiteConfig();
            var cs = _currentPlc.CommSuite;
            if (int.TryParse(TxtSuiteRtuSlaveAddr.Text, out int v1)) cs.RtuSlaveAddress = v1;
            if (int.TryParse(TxtSuiteRtuSlaveHw.Text, out int v2)) cs.RtuSlaveHwId = v2;
            if (int.TryParse(TxtSuiteTcpSrvPort.Text, out int v3)) cs.TcpServerPort = v3;
            if (int.TryParse(TxtSuiteTcpSrvConn.Text, out int v4)) cs.TcpServerConnId = v4;
            if (int.TryParse(TxtSuiteS7ConnId.Text, out int v5)) cs.S7ConnectionId = v5;
            if (int.TryParse(TxtSuiteS7PartnerDb.Text, out int v6)) cs.S7PartnerDbNumber = v6;
            cs.SocketRemoteIp = TxtSuiteSocketIp.Text.Trim();
            if (int.TryParse(TxtSuiteSocketPort.Text, out int v7)) cs.SocketRemotePort = v7;
            if (int.TryParse(TxtSuitePtpHw.Text, out int v8)) cs.PtpPortHwId = v8;
            if (int.TryParse(TxtSuitePnWd.Text, out int v9)) cs.ProfinetWatchdogMs = v9;
        }

        private void UpdateGlobalSummaryBadges()
        {
            if (_solution == null || _currentPlc == null) return;

            string modeShort = _currentPlc.GenerationMode == CodeGenMode.AllScl ? "全套 SCL"
                             : _currentPlc.GenerationMode == CodeGenMode.HybridSclLad ? "混合 SCL+LAD" : "全套 LAD";

            LblSidebarProjName.Text = _solution.SolutionName;
            LblSidebarTargetBadge.Text = $"TIA {_currentPlc.TargetTiaVersion} · {modeShort} · {_solution.Plcs.Count} 台 PLC";
            LblSidebarIoSummary.Text = $"当前: {_currentPlc.ProjectName} · {_currentPlc.SubDevices.Count}工位 · {_currentPlc.SubDevices.Sum(s => s.Actuators.Count)}设备";
            UpdatePlcArchitectureSummaryBox();
        }

        // ==================== 左侧主导航切换 ====================

        private void MainNav_Checked(object sender, RoutedEventArgs e)
        {
            if (ViewModeling == null) return;

            ViewModeling.Visibility = NavModeling.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewCodePreview.Visibility = NavCodePreview.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewTemplates.Visibility = NavTemplates.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewToolbox.Visibility = NavToolbox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

            if (NavModeling.IsChecked == true)
                RenderArchitectureTreeCanvas();
            else if (NavCodePreview.IsChecked == true)
                RefreshCodePreviewList();
            else if (NavToolbox.IsChecked == true)
                RefreshOnlineDebugTable();
        }

        private void ToolSubNav_Checked(object sender, RoutedEventArgs e)
        {
            if (SubPanelOnline == null) return;
            SubPanelOpenness.Visibility = ToolTabOpenness.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SubPanelDowngrade.Visibility = ToolTabDowngrade.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SubPanelOnline.Visibility = ToolTabOnline.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        // ==================== 设备与隔离信号编辑逻辑 ====================

        private void RefreshProgramTypeDropdown()
        {
            var options = new List<ProgramTypeOptionVm>
            {
                new ProgramTypeOptionVm { Id = string.Empty, DisplayTitle = "未绑定 (仅生成隔离映射信号)", Template = null }
            };

            foreach (var tpl in _templateRepo.GetActuatorTemplates())
            {
                string prefix = tpl.IsBuiltIn ? $"[{tpl.Category}] " : "[外部扩展] ";
                options.Add(new ProgramTypeOptionVm
                {
                    Id = tpl.Id,
                    DisplayTitle = $"{prefix}{tpl.Name}",
                    Template = tpl
                });
            }

            CmbProgramType.ItemsSource = options;
            LblTemplateCount.Text = $"模板库 {_templateRepo.GetAllTemplates().Count} 套  |  {AppBranding.SupportTag}";
        }

        private void BindCurrentActuatorToUi()
        {
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;

            if (_currentActuator == null)
            {
                _selectedNodeKind = _currentSubDevice != null ? ArchSelectedNodeKind.Station : ArchSelectedNodeKind.PlcRoot;
                _suppressUiEvents = prev;
                BindSelectedNodeToBottomPanel();
                return;
            }

            LblActuatorIoDbBadge.Text = _currentSubDevice != null ? TiaFolderLayout.IoDbName(_currentSubDevice) : "DB_IO_St01";
            LblSelectedBreadcrumb.Text = $"{_currentPlc.ProjectName} > {_currentSubDevice?.Name} > {_currentActuator.Name}";
            TxtActuatorName.Text = _currentActuator.Name;
            TxtActuatorSymbol.Text = _currentActuator.SymbolName;

            var options = CmbProgramType.ItemsSource as List<ProgramTypeOptionVm>;
            var matchedOpt = options?.FirstOrDefault(o => string.Equals(o.Id, _currentActuator.TemplateId ?? "", StringComparison.OrdinalIgnoreCase))
                             ?? options?.FirstOrDefault();
            CmbProgramType.SelectedItem = matchedOpt;
            if (matchedOpt?.Template != null && matchedOpt.Template.SupportedMethods != null && matchedOpt.Template.SupportedMethods.Count > 0)
                CmbProgramType.ToolTip = "已封装控制方法：\n• " + string.Join("\n• ", matchedOpt.Template.SupportedMethods);
            else
                CmbProgramType.ToolTip = null;

            ChkEthernet.IsChecked = _currentActuator.UseEthernet;
            ChkRs485.IsChecked = _currentActuator.UseRs485;

            TxtEthIp.Text = _currentActuator.Ethernet.RemoteIp;
            TxtEthPort.Text = _currentActuator.Ethernet.RemotePort.ToString();
            TxtEthAddr.Text = _currentActuator.Ethernet.DataAddress.ToString();
            TxtEthLen.Text = _currentActuator.Ethernet.DataLength.ToString();
            TxtEthConnId.Text = _currentActuator.Ethernet.ConnectionId.ToString();

            Txt485Slave.Text = _currentActuator.Rs485.SlaveAddress.ToString();
            Txt485Mode.Text = _currentActuator.Rs485.Mode.ToString();
            Txt485Addr.Text = _currentActuator.Rs485.DataAddress.ToString();
            Txt485Len.Text = _currentActuator.Rs485.DataLength.ToString();

            RefreshUnifiedIoView();
            UpdateGlobalSummaryBadges();

            _suppressUiEvents = prev;
        }

        private void UpdateFilterPillCounts()
        {
            int di = _currentActuator?.DiPoints.Count ?? 0;
            int dq = _currentActuator?.DoPoints.Count ?? 0;
            int ai = _currentActuator?.AiPoints.Count ?? 0;
            int ao = _currentActuator?.AoPoints.Count ?? 0;
            int all = di + dq + ai + ao;

            FilterAll.Content = $"全部 ({all})";
            FilterDi.Content = $"DI ({di})";
            FilterDo.Content = $"DO ({dq})";
            FilterAi.Content = $"AI ({ai})";
            FilterAo.Content = $"AO ({ao})";

            bool hasComm = _currentActuator != null && (_currentActuator.UseRs485 || _currentActuator.UseEthernet);
            FilterComm.Content = hasComm ? "设备通讯 ●" : "设备通讯";
        }

        private void RefreshUnifiedIoView()
        {
            UpdateFilterPillCounts();

            bool showComm = FilterComm.IsChecked == true;
            PnlCommCards.Visibility = showComm ? Visibility.Visible : Visibility.Collapsed;
            PnlUnifiedIoTable.Visibility = showComm ? Visibility.Collapsed : Visibility.Visible;
            PnlAddIoButtons.Visibility = showComm ? Visibility.Collapsed : Visibility.Visible;

            if (showComm || _currentActuator == null) return;

            IEnumerable<IoPointConfig> pts;
            if (FilterDi.IsChecked == true) pts = _currentActuator.DiPoints;
            else if (FilterDo.IsChecked == true) pts = _currentActuator.DoPoints;
            else if (FilterAi.IsChecked == true) pts = _currentActuator.AiPoints;
            else if (FilterAo.IsChecked == true) pts = _currentActuator.AoPoints;
            else pts = _currentActuator.DiPoints
                        .Concat(_currentActuator.DoPoints)
                        .Concat(_currentActuator.AiPoints)
                        .Concat(_currentActuator.AoPoints);

            string ioDb = _currentSubDevice != null ? TiaFolderLayout.IoDbName(_currentSubDevice) : "DB_IO_St01";
            var rows = pts.Select(p => new UnifiedIoRowVm { IsolatedDbName = ioDb, Point = p }).ToList();
            GridUnifiedIo.ItemsSource = rows;
            PnlEmptyIoHint.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void IoFilter_Checked(object sender, RoutedEventArgs e)
        {
            if (GridUnifiedIo == null) return;
            RefreshUnifiedIoView();
        }

        private void BtnAddSubDevice_Click(object sender, RoutedEventArgs e)
        {
            int nextNum = _currentPlc.SubDevices.Count + 1;
            string prefix = $"St{nextNum:D2}";
            while (_currentPlc.SubDevices.Any(s => string.Equals(s.CodePrefix, prefix, StringComparison.OrdinalIgnoreCase)))
            {
                nextNum++;
                prefix = $"St{nextNum:D2}";
            }

            var sub = new SubDeviceConfig
            {
                Name = $"工位{nextNum}_独立模块",
                Description = $"工位{nextNum}自动控制与独立隔离映射",
                CodePrefix = prefix,
                GenerateSequenceBlock = true
            };
            _currentPlc.SubDevices.Add(sub);
            _currentSubDevice = sub;
            _currentActuator = null;
            _selectedNodeKind = ArchSelectedNodeKind.Station;

            RefreshPlcSwitcherUi();
            BindSelectedNodeToBottomPanel();
            RenderArchitectureTreeCanvas();
            UpdateGlobalSummaryBadges();
            UpdateStatusBar($"已为 [{_currentPlc.ProjectName}] 新增隔离工位模块 [{sub.Name}] ({sub.IsolatedIoDbName})");
        }

        private void BtnDeleteSubDevice_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSubDevice == null) return;
            if (MessageBox.Show(this, $"确定删除工位模块 [{_currentSubDevice.Name}] 及其下属的 {_currentSubDevice.Actuators.Count} 台设备吗？", "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            _currentPlc.SubDevices.Remove(_currentSubDevice);
            _currentSubDevice = _currentPlc.SubDevices.FirstOrDefault();
            _currentActuator = _currentSubDevice?.Actuators.FirstOrDefault();
            _selectedNodeKind = _currentActuator != null ? ArchSelectedNodeKind.Actuator : ArchSelectedNodeKind.PlcRoot;

            RefreshPlcSwitcherUi();
            BindSelectedNodeToBottomPanel();
            RenderArchitectureTreeCanvas();
            UpdateGlobalSummaryBadges();
        }

        private void TxtSubMeta_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentSubDevice == null) return;
            _currentSubDevice.Name = TxtSubName.Text.Trim();
            _currentSubDevice.CodePrefix = TxtSubPrefix.Text.Trim();
            _currentSubDevice.Description = TxtSubDesc.Text.Trim();
            LblStationBreadcrumb.Text = $"{_currentPlc.ProjectName} > {_currentSubDevice.Name}";
            LblStationIsolationBanner.Text =
                $"本模块独立隔离资源：映射块 {TiaFolderLayout.IoDbName(_currentSubDevice)}  ·  非优化控制块 {TiaFolderLayout.HmiDbName(_currentSubDevice)} [DB{TiaFolderLayout.HmiDbNumber(_currentPlc, _currentSubDevice)}]  ·  用户手填映射 {TiaFolderLayout.MapInFcName(_currentSubDevice)} / {TiaFolderLayout.MapOutFcName(_currentSubDevice)}";
            RenderArchitectureTreeCanvas();
            UpdateGlobalSummaryBadges();
        }

        private void BtnAddActuator_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSubDevice == null)
            {
                if (_currentPlc.SubDevices.Count > 0)
                    _currentSubDevice = _currentPlc.SubDevices[0];
                else
                    BtnAddSubDevice_Click(sender, e);
            }

            int nextIdx = _currentSubDevice.Actuators.Count + 1;
            string sym = $"Dev_{nextIdx:D2}";
            while (_currentSubDevice.Actuators.Any(a => string.Equals(a.SymbolName, sym, StringComparison.OrdinalIgnoreCase)))
            {
                nextIdx++;
                sym = $"Dev_{nextIdx:D2}";
            }

            var act = new ActuatorConfig
            {
                Name = $"新设备{nextIdx}",
                SymbolName = sym,
                TemplateId = "MotorSimple"
            };
            var defaultMotorTpl = _templateRepo.GetById("MotorSimple");
            QuickIoAllocator.ApplyTemplateSlotsToActuator(_currentSubDevice, act, defaultMotorTpl);
            _currentSubDevice.Actuators.Add(act);
            QuickIoAllocator.NormalizeModuleSignalNames(_currentPlc, overwriteAllNames: false);

            _currentActuator = act;
            _selectedNodeKind = ArchSelectedNodeKind.Actuator;

            BindSelectedNodeToBottomPanel();
            RenderArchitectureTreeCanvas();
            TxtActuatorName.Focus();
            TxtActuatorName.SelectAll();
            UpdateStatusBar($"已在 [{_currentSubDevice.Name}] 下新增设备节点 [{act.Name}]，信号自动落入 {_currentSubDevice.IsolatedIoDbName}");
        }

        private void BtnDeleteActuator_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSubDevice == null || _currentActuator == null) return;
            _currentSubDevice.Actuators.Remove(_currentActuator);
            _currentActuator = _currentSubDevice.Actuators.FirstOrDefault();
            _selectedNodeKind = _currentActuator != null ? ArchSelectedNodeKind.Actuator : ArchSelectedNodeKind.Station;

            BindSelectedNodeToBottomPanel();
            RenderArchitectureTreeCanvas();
            UpdateGlobalSummaryBadges();
        }

        private void TxtActuatorHeader_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentActuator == null) return;
            _currentActuator.Name = TxtActuatorName.Text.Trim();
            _currentActuator.SymbolName = TxtActuatorSymbol.Text.Trim();
            LblSelectedBreadcrumb.Text = $"{_currentPlc.ProjectName} > {_currentSubDevice?.Name} > {_currentActuator.Name}";
            RenderArchitectureTreeCanvas();
        }

        private void CmbProgramType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentActuator == null) return;
            if (!(CmbProgramType.SelectedItem is ProgramTypeOptionVm opt)) return;

            _currentActuator.DiPoints.Clear();
            _currentActuator.DoPoints.Clear();
            _currentActuator.AiPoints.Clear();
            _currentActuator.AoPoints.Clear();

            QuickIoAllocator.ApplyTemplateSlotsToActuator(_currentSubDevice, _currentActuator, opt.Template);
            if (opt.Template != null && opt.Template.Id.Equals("MotorVfdModbus", StringComparison.OrdinalIgnoreCase))
            {
                _currentActuator.UseRs485 = true;
            }
            QuickIoAllocator.NormalizeModuleSignalNames(_currentPlc, overwriteAllNames: false);

            if (FilterComm.IsChecked == true)
                FilterAll.IsChecked = true;

            BindCurrentActuatorToUi();
            RenderArchitectureTreeCanvas();
            UpdateStatusBar(opt.Template != null
                ? $"已切换为 [{opt.Template.Name}]，自动生成 {opt.Template.SupportedMethods.Count} 项控制方法与 {_currentSubDevice?.IsolatedIoDbName} 映射信号"
                : $"已将 [{_currentActuator.Name}] 设为未绑定纯信号模式");
        }

        private void BtnAddDi_Click(object sender, RoutedEventArgs e) => AddCustomIoRow(IoDirection.DI);
        private void BtnAddDo_Click(object sender, RoutedEventArgs e) => AddCustomIoRow(IoDirection.DO);
        private void BtnAddAi_Click(object sender, RoutedEventArgs e) => AddCustomIoRow(IoDirection.AI);
        private void BtnAddAo_Click(object sender, RoutedEventArgs e) => AddCustomIoRow(IoDirection.AO);

        private void AddCustomIoRow(IoDirection dir)
        {
            if (_currentActuator == null || _currentSubDevice == null) return;
            var targetList = QuickIoAllocator.GetPointListByDirection(_currentActuator, dir);

            int idx = targetList.Count + 1;
            string sym = QuickIoAllocator.SanitizeIdentifier(_currentActuator.SymbolName);

            targetList.Add(new IoPointConfig
            {
                Direction = dir,
                Role = $"custom_{dir}_{idx}",
                DataType = (dir == IoDirection.DI || dir == IoDirection.DO) ? "Bool" : "Int",
                FieldName = $"{sym}_{dir}{idx}",
                Comment = $"{_currentActuator.Name}-{dir}隔离信号{idx}"
            });

            QuickIoAllocator.NormalizeModuleSignalNames(_currentPlc, overwriteAllNames: false);
            RefreshUnifiedIoView();
            RenderArchitectureTreeCanvas();
            UpdateGlobalSummaryBadges();
        }

        private void BtnRemoveUnifiedIoRow_Click(object sender, RoutedEventArgs e)
        {
            if (_currentActuator == null) return;
            if (!((sender as FrameworkElement)?.DataContext is UnifiedIoRowVm row) || row.Point == null) return;

            _currentActuator.DiPoints.Remove(row.Point);
            _currentActuator.DoPoints.Remove(row.Point);
            _currentActuator.AiPoints.Remove(row.Point);
            _currentActuator.AoPoints.Remove(row.Point);

            RefreshUnifiedIoView();
            RenderArchitectureTreeCanvas();
            UpdateGlobalSummaryBadges();
        }

        private void IoGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e) => UpdateGlobalSummaryBadges();

        private void ChkComm_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents || _currentActuator == null) return;
            _currentActuator.UseEthernet = ChkEthernet.IsChecked == true;
            _currentActuator.UseRs485 = ChkRs485.IsChecked == true;
            UpdateFilterPillCounts();
            RenderArchitectureTreeCanvas();
            UpdateGlobalSummaryBadges();
        }

        private void CommParam_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentActuator == null) return;

            _currentActuator.Ethernet.RemoteIp = TxtEthIp.Text.Trim();
            if (int.TryParse(TxtEthPort.Text, out int ep)) _currentActuator.Ethernet.RemotePort = ep;
            if (int.TryParse(TxtEthAddr.Text, out int ea)) _currentActuator.Ethernet.DataAddress = ea;
            if (int.TryParse(TxtEthLen.Text, out int el)) _currentActuator.Ethernet.DataLength = el;
            if (int.TryParse(TxtEthConnId.Text, out int ec)) _currentActuator.Ethernet.ConnectionId = ec;

            if (int.TryParse(Txt485Slave.Text, out int rs)) _currentActuator.Rs485.SlaveAddress = rs;
            if (int.TryParse(Txt485Mode.Text, out int rm)) _currentActuator.Rs485.Mode = rm;
            if (int.TryParse(Txt485Addr.Text, out int ra)) _currentActuator.Rs485.DataAddress = ra;
            if (int.TryParse(Txt485Len.Text, out int rl)) _currentActuator.Rs485.DataLength = rl;
        }

        private void BtnQuickIo_Click(object sender, RoutedEventArgs e)
        {
            var win = new QuickIoWindow(_currentPlc, _currentSubDevice, _currentActuator) { Owner = this };
            win.ShowDialog();
            if (win.HasModified)
            {
                BindSelectedNodeToBottomPanel();
                RenderArchitectureTreeCanvas();
                UpdateGlobalSummaryBadges();
                UpdateStatusBar("已完成模块隔离映射信号规范化/批量导入");
            }
        }

        private void BtnValidateFinish_Click(object sender, RoutedEventArgs e)
        {
            var issues = QuickIoAllocator.ValidateSolution(_solution);
            if (issues.Count == 0)
            {
                int totalSt = _solution.Plcs.Sum(p => p.SubDevices.Count);
                int totalAct = _solution.Plcs.Sum(p => p.SubDevices.Sum(s => s.Actuators.Count));
                MessageBox.Show(this,
                    $"整线多 PLC 架构与模块隔离映射规则校验全部通过！\n\n• PLC 控制器数：{_solution.Plcs.Count} 台\n• 隔离工位模块总数：{totalSt} 个\n• 设备总数：{totalAct} 台\n• 当前 PLC ({_currentPlc.ProjectName}) 隔离信号：DI={_currentPlc.TotalDiCount}, DO={_currentPlc.TotalDoCount}, AI={_currentPlc.TotalAiCount}, AO={_currentPlc.TotalAoCount}",
                    "全线校验通过", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                string msg = string.Join("\n", issues.Take(12).Select(i => $"• [{i.Location}] {i.Message}"));
                MessageBox.Show(this, $"发现 {issues.Count} 项配置问题：\n\n{msg}", "校验报告", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // ==================== PLC 全局与解决方案参数事件 ====================

        private void TxtSolutionName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _solution == null) return;
            _solution.SolutionName = TxtSolutionName.Text.Trim();
            UpdateGlobalSummaryBadges();
        }

        private void TxtProjectName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentPlc == null) return;
            _currentPlc.ProjectName = TxtProjectName.Text.Trim();
            RefreshPlcSwitcherUi();
            RenderArchitectureTreeCanvas();
            UpdateGlobalSummaryBadges();
        }

        private void CmbCpuOrder_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentPlc == null) return;
            if (CmbCpuOrder.SelectedItem is ComboBoxItem item)
            {
                _currentPlc.CpuModel = item.Content?.ToString() ?? "CPU 1214C DC/DC/DC";
                _currentPlc.CpuOrderNumber = item.Tag?.ToString() ?? "6ES7 214-1AG40-0XB0/V4.4";
                RefreshPlcSwitcherUi();
                RenderArchitectureTreeCanvas();
                UpdateGlobalSummaryBadges();
            }
        }

        private void CmbTiaVersion_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentPlc == null || CmbTiaVersion.SelectedItem == null) return;
            var ver = (TiaVersion)CmbTiaVersion.SelectedItem;
            _currentPlc.TargetTiaVersion = ver;
            _solution.TargetTiaVersion = ver;
            UpdateGlobalSummaryBadges();
            RenderArchitectureTreeCanvas();
        }

        private void CmbGenMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentPlc == null) return;
            var item = CmbGenMode.SelectedItem as ComboBoxItem;
            string tag = item?.Tag?.ToString() ?? "AllScl";
            if (Enum.TryParse(tag, out CodeGenMode mode))
            {
                _currentPlc.GenerationMode = mode;
                _solution.GenerationMode = mode;
                UpdateGlobalSummaryBadges();
            }
        }

        private void TxtOverviewPlcIp_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentPlc == null) return;
            _currentPlc.PlcIpAddress = TxtOverviewPlcIp.Text.Trim();
            if (TxtPlcIp != null) TxtPlcIp.Text = _currentPlc.PlcIpAddress;
        }

        private void TxtHmiBaseDb_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentPlc == null) return;
            if (int.TryParse(TxtHmiBaseDb.Text.Trim(), out int baseNum) && baseNum >= 1)
            {
                _currentPlc.HmiDbBaseNumber = baseNum;
                RenderArchitectureTreeCanvas();
                UpdateGlobalSummaryBadges();
            }
        }

        private void TxtRs485PortGlobal_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _currentPlc == null) return;
            var port = _currentPlc.Rs485Ports.FirstOrDefault();
            if (port == null) return;
            if (int.TryParse(TxtHwId485.Text, out int hw)) port.HwIdentifier = hw;
            if (int.TryParse(TxtBaud485.Text, out int baud)) port.BaudRate = baud;
        }

        // ==================== 持久化路径管理 & 打开 / 保存 / 导出 & 异步新建多 PLC 博途 .ap 工程 ====================

        private void BtnChangeDefaultDir_Click(object sender, RoutedEventArgs e)
        {
            string picked = UserSettingsService.PickFolder("选择并固定博途工程 / 源码包默认保存目录", _userSettings.LastTiaProjectDir);
            if (string.IsNullOrWhiteSpace(picked)) return;

            _userSettings.LastTiaProjectDir = picked;
            if (string.IsNullOrWhiteSpace(_userSettings.LastExportBundleDir))
                _userSettings.LastExportBundleDir = picked;
            if (string.IsNullOrWhiteSpace(_userSettings.LastConfigDir))
                _userSettings.LastConfigDir = picked;
            UserSettingsService.Save(_userSettings);
            UpdateSavedPathIndicators();
            UpdateStatusBar($"已记住默认输出目录: {picked}");
        }

        private void TxtTiaOutputDir_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            _userSettings.LastTiaProjectDir = TxtTiaOutputDir.Text.Trim();
            UserSettingsService.Save(_userSettings);
            UpdateSavedPathIndicators();
        }

        private void BtnBrowseTiaOutputDir_Click(object sender, RoutedEventArgs e)
        {
            string picked = UserSettingsService.PickFolder("选择博途多 PLC 项目 (.ap) 持久化输出目录", _userSettings.LastTiaProjectDir);
            if (string.IsNullOrWhiteSpace(picked)) return;
            _userSettings.LastTiaProjectDir = picked;
            UserSettingsService.Save(_userSettings);
            UpdateSavedPathIndicators();
        }

        private void BtnOpenTiaOutputDir_Click(object sender, RoutedEventArgs e)
        {
            string dir = _userSettings.LastTiaProjectDir;
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                Process.Start("explorer.exe", dir);
            else
                MessageBox.Show(this, "当前尚未设置有效的输出目录，请先点击「选择目录...」。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnOpenProject_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "打开多 PLC / 单 PLC 架构工程配置文件",
                Filter = "PLC 框架配置 (*.json)|*.json|所有文件 (*.*)|*.*"
            };
            if (!string.IsNullOrWhiteSpace(_userSettings.LastConfigDir) && Directory.Exists(_userSettings.LastConfigDir))
                dlg.InitialDirectory = _userSettings.LastConfigDir;

            if (dlg.ShowDialog(this) != true) return;

            try
            {
                string json = File.ReadAllText(dlg.FileName, Encoding.UTF8);
                var jObj = JObject.Parse(json);
                if (jObj["Plcs"] != null)
                {
                    _solution = jObj.ToObject<PlcSolutionConfig>() ?? PlcSolutionConfig.CreateMinimalStarterSolution();
                }
                else
                {
                    var single = jObj.ToObject<PlcProjectConfig>() ?? PlcProjectConfig.CreateSamplePlc1();
                    _solution = new PlcSolutionConfig
                    {
                        SolutionName = single.ProjectName,
                        TargetTiaVersion = single.TargetTiaVersion,
                        GenerationMode = single.GenerationMode,
                        Plcs = new List<PlcProjectConfig> { single }
                    };
                }

                if (_solution.Plcs.Count == 0)
                    _solution = PlcSolutionConfig.CreateMinimalStarterSolution();

                foreach (var p in _solution.Plcs)
                    if (p.CommSuite == null) p.CommSuite = new PlcCommSuiteConfig();

                _userSettings.LastConfigFilePath = dlg.FileName;
                _userSettings.LastConfigDir = Path.GetDirectoryName(dlg.FileName);
                UserSettingsService.Save(_userSettings);
                UpdateSavedPathIndicators();

                SwitchActivePlc(_solution.Plcs[0]);
                UpdateStatusBar($"已加载配置 ({_solution.Plcs.Count} 台 PLC): {dlg.FileName}");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "读取配置文件失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnSaveProject_Click(object sender, RoutedEventArgs e)
        {
            // 若已记忆上次配置文件路径且目录存在，直接一键保存不再反复弹窗！
            if (!string.IsNullOrWhiteSpace(_userSettings.LastConfigFilePath))
            {
                string dir = Path.GetDirectoryName(_userSettings.LastConfigFilePath);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    File.WriteAllText(_userSettings.LastConfigFilePath, JsonConvert.SerializeObject(_solution, Formatting.Indented), new UTF8Encoding(false));
                    UpdateStatusBar($"已直接保存至记忆路径: {_userSettings.LastConfigFilePath}");
                    return;
                }
            }
            BtnSaveProjectAs_Click(sender, e);
        }

        private void BtnSaveProjectAs_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "另存多 PLC 架构工程配置（将自动记住保存路径）",
                FileName = $"{TiaFolderLayout.SafeFolder(_solution.SolutionName)}.tiaframework.json",
                Filter = "PLC 框架配置 (*.json)|*.json"
            };
            if (!string.IsNullOrWhiteSpace(_userSettings.LastConfigDir) && Directory.Exists(_userSettings.LastConfigDir))
                dlg.InitialDirectory = _userSettings.LastConfigDir;

            if (dlg.ShowDialog(this) != true) return;

            File.WriteAllText(dlg.FileName, JsonConvert.SerializeObject(_solution, Formatting.Indented), new UTF8Encoding(false));
            _userSettings.LastConfigFilePath = dlg.FileName;
            _userSettings.LastConfigDir = Path.GetDirectoryName(dlg.FileName);
            UserSettingsService.Save(_userSettings);
            UpdateSavedPathIndicators();
            UpdateStatusBar($"配置已保存并记住路径: {dlg.FileName}");
        }

        private void BtnQuickCreateAndOpenTia_Click(object sender, RoutedEventArgs e)
        {
            if (!TiaEnvironmentDetector.IsCurrentUserInOpennessGroup())
            {
                NavToolbox.IsChecked = true;
                ToolTabOpenness.IsChecked = true;
                var ask = MessageBox.Show(this,
                    "检测到当前 Windows 账户尚未加入西门子「Siemens TIA Openness」本地安全组，直接调用博途建工程会被博途安全机制拦截。\n\n" +
                    "是否现在为您弹出管理员授权，一键将当前账户加入该组并导入免弹窗白名单？\n（配置完成后注销或重启一次 Windows 即可永久生效！）",
                    "首次使用博途直连需配置 Openness 权限", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (ask == MessageBoxResult.Yes)
                {
                    BtnAutoSetupOpennessPerm_Click(sender, e);
                }
                return;
            }

            NavToolbox.IsChecked = true;
            ToolTabOpenness.IsChecked = true;
            BtnCreateNewTiaApProject_Click(sender, e);
        }

        private void BtnExportBundle_Click(object sender, RoutedEventArgs e)
        {
            foreach (var plc in _solution.Plcs)
                QuickIoAllocator.NormalizeModuleSignalNames(plc, overwriteAllNames: false);

            string targetParent = _userSettings.LastExportBundleDir;
            if (string.IsNullOrWhiteSpace(targetParent) || !Directory.Exists(targetParent))
            {
                targetParent = UserSettingsService.PickFolder("选择导出多 PLC 分层源码包的保存目录（选择后永久记忆）", _userSettings.LastTiaProjectDir);
                if (string.IsNullOrWhiteSpace(targetParent)) return;
                _userSettings.LastExportBundleDir = targetParent;
                UserSettingsService.Save(_userSettings);
                UpdateSavedPathIndicators();
            }

            string outDir = Path.Combine(targetParent, $"{TiaFolderLayout.SafeFolder(_solution.SolutionName)}_{_solution.TargetTiaVersion}");
            var res = ExportPackageService.ExportSolutionBundle(_solution, _templateRepo.GetTemplateDictionary(), outDir);
            UpdateStatusBar($"已导出 {_solution.Plcs.Count} 台 PLC 共 {res.TotalGeneratedFiles} 个分层文件至 {outDir}");

            if (MessageBox.Show(this,
                $"多 PLC 分层框架包已导出至记忆目录（含 {_solution.Plcs.Count} 台 PLC、集中总控 DB100、tia_manifest.json 与隔离映射清单 CSV）！\n\n输出路径:\n{outDir}\n\n（如需更换导出目录，可点击左侧卡片右上角「改路径」）\n\n是否立即打开输出文件夹？",
                "导出成功", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                Process.Start("explorer.exe", outDir);
            }
        }

        // ==================== 视图 2：分层代码预览 ====================

        private void CmbPreviewPlc_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if (CmbPreviewPlc.SelectedItem is PlcProjectConfig selected && selected != _currentPlc)
            {
                SwitchActivePlc(selected);
            }
            else
            {
                RefreshCodePreviewList();
            }
        }

        private void BtnRefreshPreview_Click(object sender, RoutedEventArgs e) => RefreshCodePreviewList();

        private void RefreshCodePreviewList()
        {
            if (_currentPlc == null) return;
            var dict = _templateRepo.GetTemplateDictionary();
            var list = ExportPackageService.BuildPreviewFilesForPlc(_currentPlc, dict);

            LstPreviewFiles.ItemsSource = list;
            if (list.Count > 0)
                LstPreviewFiles.SelectedIndex = 0;
        }

        private void LstPreviewFiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LstPreviewFiles.SelectedItem is GeneratedCodeFile file)
            {
                LblPreviewFilePath.Text = $"[{_currentPlc.ProjectName}]  博途目录: {file.DisplayGroup}  |  文件: {file.FileName}  [TIA {_currentPlc.TargetTiaVersion} · {_currentPlc.GenerationMode}]";
                TxtCodePreview.Text = file.Content;
            }
        }

        private void BtnCopyPreviewCode_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(TxtCodePreview.Text))
            {
                Clipboard.SetText(TxtCodePreview.Text);
                UpdateStatusBar("已复制当前代码到剪贴板");
            }
        }

        // ==================== 视图 3：三栏分层模板库管理（电机 / 气缸 / 工业通讯 / 传感器 + 自定义分层） ====================

        private void RefreshTemplatesGrid()
        {
            if (LstTemplateCategories == null || _templateRepo == null) return;

            var all = _templateRepo.GetAllTemplates();
            var cats = _templateRepo.GetAllCategories();

            var catItems = new List<TemplateCategoryItemVm>
            {
                new TemplateCategoryItemVm { Key = "__ALL__", DisplayLabel = "全部模板", Count = all.Count, IsAllNode = true }
            };
            foreach (var c in cats)
            {
                int cnt = all.Count(t => string.Equals(t.Category, c, StringComparison.OrdinalIgnoreCase));
                catItems.Add(new TemplateCategoryItemVm { Key = c, DisplayLabel = c, Count = cnt, IsAllNode = false });
            }

            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;

            LstTemplateCategories.ItemsSource = catItems;
            var matchCat = catItems.FirstOrDefault(x => string.Equals(x.Key, _selectedTemplateCategoryKey, StringComparison.OrdinalIgnoreCase))
                           ?? catItems.First();
            _selectedTemplateCategoryKey = matchCat.Key;
            LstTemplateCategories.SelectedItem = matchCat;

            if (CmbMoveTargetCategory != null)
            {
                CmbMoveTargetCategory.ItemsSource = cats;
                if (cats.Count > 0 && CmbMoveTargetCategory.SelectedIndex < 0)
                    CmbMoveTargetCategory.SelectedIndex = 0;
            }

            _suppressUiEvents = prev;
            BindTemplatesForSelectedCategory();
        }

        private void BindTemplatesForSelectedCategory()
        {
            var all = _templateRepo.GetAllTemplates();
            List<ActuatorTemplate> filtered;
            if (_selectedTemplateCategoryKey == "__ALL__")
            {
                filtered = all.ToList();
                if (LblCurrentCategoryTitle != null) LblCurrentCategoryTitle.Text = $"全部模板 ({filtered.Count})";
            }
            else
            {
                filtered = all.Where(t => string.Equals(t.Category, _selectedTemplateCategoryKey, StringComparison.OrdinalIgnoreCase)).ToList();
                if (LblCurrentCategoryTitle != null) LblCurrentCategoryTitle.Text = $"{_selectedTemplateCategoryKey} ({filtered.Count})";
            }

            LstTemplatesInCategory.ItemsSource = filtered;
            if (filtered.Count > 0)
                LstTemplatesInCategory.SelectedIndex = 0;
            else
            {
                if (LblSelectedTemplateHeader != null) LblSelectedTemplateHeader.Text = "当前分层暂无模板";
                if (LblSelectedTemplateMethods != null) LblSelectedTemplateMethods.Text = "可点击右上角「+ 导入博途块」将外部块导入本分层，或从其他分层移入。";
                if (TxtTemplateDetail != null) TxtTemplateDetail.Text = string.Empty;
            }
        }

        private void LstTemplateCategories_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if (LstTemplateCategories.SelectedItem is TemplateCategoryItemVm cat)
            {
                _selectedTemplateCategoryKey = cat.Key;
                BindTemplatesForSelectedCategory();
            }
        }

        private void LstTemplatesInCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LstTemplatesInCategory.SelectedItem is ActuatorTemplate tpl)
            {
                if (LblSelectedTemplateHeader != null)
                    LblSelectedTemplateHeader.Text = (!string.IsNullOrWhiteSpace(tpl.FbName) && tpl.Name.IndexOf(tpl.FbName, StringComparison.OrdinalIgnoreCase) >= 0)
                        ? tpl.Name
                        : $"{tpl.Name}   [{tpl.FbName}]";
                if (LblSelectedTemplateMethods != null)
                    LblSelectedTemplateMethods.Text = tpl.SupportedMethods != null && tpl.SupportedMethods.Count > 0
                        ? "已封装方法：" + string.Join("  ·  ", tpl.SupportedMethods)
                        : (tpl.Description ?? string.Empty);

                if (CmbMoveTargetCategory != null)
                    CmbMoveTargetCategory.SelectedItem = tpl.Category;

                var sb = new StringBuilder();
                sb.AppendLine($"// 所属分层: {tpl.Category} | 类型: {(tpl.IsBuiltIn ? "内置标准模板" : "用户自定义模板")}");
                sb.AppendLine($"// 模板目录: {tpl.DirectoryPath}");
                sb.AppendLine($"// {AppBranding.SupportTag}");
                if (!string.IsNullOrWhiteSpace(tpl.FbSclContent))
                {
                    sb.AppendLine();
                    sb.AppendLine("// ==================== 标准功能块源码 (fb.scl) ====================");
                    sb.AppendLine(tpl.FbSclContent);
                }
                if (!string.IsNullOrWhiteSpace(tpl.UdtSclContent))
                {
                    sb.AppendLine();
                    sb.AppendLine("// ==================== 配套数据类型 (udt.scl) ====================");
                    sb.AppendLine(tpl.UdtSclContent);
                }
                sb.AppendLine();
                sb.AppendLine("// ==================== 接口清单 (manifest.json) ====================");
                sb.AppendLine(JsonConvert.SerializeObject(tpl, Formatting.Indented));
                TxtTemplateDetail.Text = sb.ToString();
            }
        }

        private void BtnAddCategory_Click(object sender, RoutedEventArgs e)
        {
            string name = SimpleInputDialog.Show(this, "新增功能块分层", "请输入新分层名称（如：视觉通讯、机器人、温控模块）：", "");
            if (string.IsNullOrWhiteSpace(name)) return;
            if (_templateRepo.AddCategory(name))
            {
                _selectedTemplateCategoryKey = name;
                RefreshTemplatesGrid();
                UpdateStatusBar($"已新增模板分层 [{name}]");
            }
            else
            {
                MessageBox.Show(this, $"分层 [{name}] 已存在或名称无效。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnRenameCategory_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedTemplateCategoryKey == "__ALL__")
            {
                MessageBox.Show(this, "请先在左侧选中一个具体分层再重命名。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string newName = SimpleInputDialog.Show(this, "重命名分层", $"将分层「{_selectedTemplateCategoryKey}」重命名为：", _selectedTemplateCategoryKey);
            if (string.IsNullOrWhiteSpace(newName) || newName == _selectedTemplateCategoryKey) return;

            if (_templateRepo.RenameCategory(_selectedTemplateCategoryKey, newName))
            {
                _selectedTemplateCategoryKey = newName;
                RefreshProgramTypeDropdown();
                RefreshTemplatesGrid();
                UpdateStatusBar($"已重命名分层为 [{newName}]");
            }
            else
            {
                MessageBox.Show(this, $"重命名失败：分层名 [{newName}] 可能已存在。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnDeleteCategory_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedTemplateCategoryKey == "__ALL__")
            {
                MessageBox.Show(this, "请选择一个自定义分层进行删除。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(this, $"确定删除分层 [{_selectedTemplateCategoryKey}] 吗？\n（该分层下的模板将自动保留并回迁至默认分层，不会删除源码）",
                "删除分层", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            if (_templateRepo.DeleteCategory(_selectedTemplateCategoryKey, out string err))
            {
                _selectedTemplateCategoryKey = "__ALL__";
                RefreshProgramTypeDropdown();
                RefreshTemplatesGrid();
                UpdateStatusBar("已删除自定义分层");
            }
            else
            {
                MessageBox.Show(this, err, "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnMoveTemplateCategory_Click(object sender, RoutedEventArgs e)
        {
            if (!(LstTemplatesInCategory.SelectedItem is ActuatorTemplate tpl)) return;
            string targetCat = CmbMoveTargetCategory.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(targetCat)) return;

            if (_templateRepo.MoveTemplateToCategory(tpl.Id, targetCat))
            {
                RefreshProgramTypeDropdown();
                RefreshTemplatesGrid();
                UpdateStatusBar($"已将 [{tpl.Name}] 移入分层 [{targetCat}]");
            }
        }

        private void BtnImportExternalBlock_Click(object sender, RoutedEventArgs e)
        {
            string targetCat = _selectedTemplateCategoryKey == "__ALL__" ? null : _selectedTemplateCategoryKey;
            var win = new ImportTemplateWindow(_templateRepo, targetCat) { Owner = this };
            win.ShowDialog();
            if (win.TemplateSaved)
            {
                _templateRepo.Reload();
                RefreshProgramTypeDropdown();
                RefreshTemplatesGrid();
                BindSelectedNodeToBottomPanel();
            }
        }

        private void BtnReloadTemplates_Click(object sender, RoutedEventArgs e)
        {
            int count = _templateRepo.Reload();
            RefreshProgramTypeDropdown();
            RefreshTemplatesGrid();
            BindSelectedNodeToBottomPanel();
            UpdateStatusBar($"已刷新外部 Templates 目录，共加载 {count} 套模板");
        }

        private void BtnOpenTemplatesFolder_Click(object sender, RoutedEventArgs e)
        {
            Process.Start("explorer.exe", _templateRepo.RootTemplatesDir);
        }

        private void BtnDeleteCustomTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (!(LstTemplatesInCategory.SelectedItem is ActuatorTemplate tpl)) return;
            if (tpl.IsBuiltIn)
            {
                MessageBox.Show(this, "内置标准模板建议保留；如需定制可将其复制到 Templates/Custom 目录后修改。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(this, $"确定删除自定义模板 [{tpl.Name}] 吗？", "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _templateRepo.DeleteCustomTemplate(tpl.Id);
                RefreshProgramTypeDropdown();
                RefreshTemplatesGrid();
            }
        }

        // ==================== 视图 4：Openness 新建多 PLC 分层 .ap · 降版本 · Hsl 联调 ====================

        private void RefreshOpennessEnvironmentInfo()
        {
            _installedPortals = TiaEnvironmentDetector.DetectInstalledPortals();
            CmbInstalledPortals.ItemsSource = _installedPortals;
            if (_installedPortals.Count > 0)
                CmbInstalledPortals.SelectedIndex = 0;

            bool inGroup = TiaEnvironmentDetector.IsCurrentUserInOpennessGroup();
            string portalsStr = _installedPortals.Count > 0
                ? string.Join(" / ", _installedPortals.Select(p => p.Version.ToString()))
                : "未检测到";
            LblOpennessGroupStatus.Text = $"本机已安装博途: {portalsStr}   |   Openness 组权限状态: {(inGroup ? "✔ 已授权生效" : "⚠ 尚未加入 (请点击右侧按钮一键授权)")}";
        }

        private void AppendOpennessLog(string line)
        {
            TxtOpennessLog?.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
            TxtOpennessLog?.ScrollToEnd();
        }

        private void AppendDowngradeLog(string line)
        {
            TxtDowngradeLog?.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
            TxtDowngradeLog?.ScrollToEnd();
        }

        private void BtnAutoSetupOpennessPerm_Click(object sender, RoutedEventArgs e)
        {
            if (_installedPortals.Count == 0)
            {
                MessageBox.Show(this, "本机未检测到已安装的博途 Openness 环境。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                TiaOpennessDynamicService.RunElevatedOpennessPermissionSetup(exePath, _installedPortals);
                AppendOpennessLog("已执行管理员权限配置：当前用户已加入 Siemens TIA Openness 组，且 V17/V20/V21 免弹窗白名单已写入注册表！");
                MessageBox.Show(this,
                    "权限与免弹窗白名单配置已完成！\n\n重要提示：Windows 本地用户组变更需要【注销当前账户重新登录（或重启一次电脑）】后，博途才会识别新的组权限。",
                    "Openness 授权配置完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppendOpennessLog("权限配置取消或失败: " + ex.Message);
            }
        }

        private async void BtnCreateNewTiaApProject_Click(object sender, RoutedEventArgs e)
        {
            if (_isOpennessBusy)
            {
                MessageBox.Show(this, "当前正在执行博途项目创建任务，请等待日志显示完成后再操作。", "任务进行中", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!(CmbInstalledPortals.SelectedItem is InstalledTiaPortalInfo portal))
            {
                MessageBox.Show(this, "请先选择本机已安装的博途版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string targetDir = _userSettings.LastTiaProjectDir;
            if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
            {
                targetDir = UserSettingsService.PickFolder($"选择新建博途 {portal.Version} 多 PLC 项目 (.ap) 的存放目录（将自动记住）", targetDir);
                if (string.IsNullOrWhiteSpace(targetDir)) return;
                _userSettings.LastTiaProjectDir = targetDir;
                UserSettingsService.Save(_userSettings);
                UpdateSavedPathIndicators();
            }

            _solution.TargetTiaVersion = portal.Version;
            foreach (var plc in _solution.Plcs)
            {
                QuickIoAllocator.NormalizeModuleSignalNames(plc, overwriteAllNames: false);
                plc.TargetTiaVersion = portal.Version;
            }
            CmbTiaVersion.SelectedItem = portal.Version;
            UpdateGlobalSummaryBadges();

            // 生成快照并准备多 PLC 导出包
            var solutionSnapshot = JsonConvert.DeserializeObject<PlcSolutionConfig>(JsonConvert.SerializeObject(_solution));
            var templatesDict = new Dictionary<string, ActuatorTemplate>(_templateRepo.GetTemplateDictionary(), StringComparer.OrdinalIgnoreCase);

            _isOpennessBusy = true;
            if (BtnCreateTiaAp != null) BtnCreateTiaAp.IsEnabled = false;
            if (BtnSidebarCreateTia != null) BtnSidebarCreateTia.IsEnabled = false;
            if (BtnInjectTia != null) BtnInjectTia.IsEnabled = false;
            TxtOpennessLog?.Clear();
            AppendOpennessLog($"开始在 [{targetDir}] 创建多 PLC 博途 {portal.Version} 工程（共 {solutionSnapshot.Plcs.Count} 台 PLC：{string.Join("、", solutionSnapshot.Plcs.Select(p => p.ProjectName))}）...");

            try
            {
                string apPath = string.Empty;
                await Task.Run(() =>
                {
                    string tempBundle = Path.Combine(Path.GetTempPath(), "TiaStudio_Build_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    var solExport = ExportPackageService.ExportSolutionBundle(solutionSnapshot, templatesDict, tempBundle);
                    Dispatcher.Invoke(() => AppendOpennessLog($"已生成全部 {solutionSnapshot.Plcs.Count} 台 PLC 分层源码与清单 ({solExport.TotalGeneratedFiles} 文件)"));

                    var svc = new TiaOpennessDynamicService();
                    svc.BindPortalVersion(portal);
                    svc.CreateAndOpenNewTiaSolutionProject(
                        solutionSnapshot,
                        solExport.PlcBundleDirsById,
                        targetDir,
                        out apPath,
                        line => Dispatcher.Invoke(() => AppendOpennessLog(line)));
                });

                MessageBox.Show(this,
                    $"博途原生多 PLC 分层工程（共 {solutionSnapshot.Plcs.Count} 台控制器）已创建、分层导入、编译并在博途中打开！\n\n项目路径:\n{apPath}",
                    "博途工程创建成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppendOpennessLog("创建博途工程失败: " + ex.Message);
                MessageBox.Show(this, ex.Message, "博途 Openness 提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _isOpennessBusy = false;
                if (BtnCreateTiaAp != null) BtnCreateTiaAp.IsEnabled = true;
                if (BtnSidebarCreateTia != null) BtnSidebarCreateTia.IsEnabled = true;
                if (BtnInjectTia != null) BtnInjectTia.IsEnabled = true;
            }
        }

        private async void BtnInjectToTia_Click(object sender, RoutedEventArgs e)
        {
            if (_isOpennessBusy) return;
            if (!(CmbInstalledPortals.SelectedItem is InstalledTiaPortalInfo portal)) return;

            foreach (var plc in _solution.Plcs)
            {
                QuickIoAllocator.NormalizeModuleSignalNames(plc, overwriteAllNames: false);
                plc.TargetTiaVersion = portal.Version;
            }
            _solution.TargetTiaVersion = portal.Version;
            CmbTiaVersion.SelectedItem = portal.Version;
            UpdateGlobalSummaryBadges();

            var solutionSnapshot = JsonConvert.DeserializeObject<PlcSolutionConfig>(JsonConvert.SerializeObject(_solution));
            var templatesDict = new Dictionary<string, ActuatorTemplate>(_templateRepo.GetTemplateDictionary(), StringComparer.OrdinalIgnoreCase);

            _isOpennessBusy = true;
            if (BtnCreateTiaAp != null) BtnCreateTiaAp.IsEnabled = false;
            if (BtnSidebarCreateTia != null) BtnSidebarCreateTia.IsEnabled = false;
            if (BtnInjectTia != null) BtnInjectTia.IsEnabled = false;

            try
            {
                await Task.Run(() =>
                {
                    string tempBundle = Path.Combine(Path.GetTempPath(), "TiaStudio_Inject_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    var solExport = ExportPackageService.ExportSolutionBundle(solutionSnapshot, templatesDict, tempBundle);

                    var svc = new TiaOpennessDynamicService();
                    svc.BindPortalVersion(portal);
                    svc.InjectSolutionIntoRunningTiaPortal(
                        solutionSnapshot,
                        solExport.PlcBundleDirsById,
                        line => Dispatcher.Invoke(() => AppendOpennessLog(line)));
                });

                MessageBox.Show(this, $"已将全部 {solutionSnapshot.Plcs.Count} 台 PLC 分层同步写入当前已打开的博途工程并编译保存！", "同步写入成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppendOpennessLog("写入失败: " + ex.Message);
                MessageBox.Show(this, ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _isOpennessBusy = false;
                if (BtnCreateTiaAp != null) BtnCreateTiaAp.IsEnabled = true;
                if (BtnSidebarCreateTia != null) BtnSidebarCreateTia.IsEnabled = true;
                if (BtnInjectTia != null) BtnInjectTia.IsEnabled = true;
            }
        }

        private void BtnExportFromRunningTia_Click(object sender, RoutedEventArgs e)
        {
            if (!(CmbInstalledPortals.SelectedItem is InstalledTiaPortalInfo portal)) return;

            string picked = UserSettingsService.PickFolder("选择从运行中的博途批量导出程序块 XML 的保存目录", _userSettings.LastDowngradeSrcDir);
            if (string.IsNullOrWhiteSpace(picked)) return;

            try
            {
                var svc = new TiaOpennessDynamicService();
                svc.BindPortalVersion(portal);
                var logs = svc.ExportAllBlocksFromRunningTia(picked, _currentPlc?.ProjectName);
                foreach (var l in logs) AppendOpennessLog(l);
                TxtDowngradeSrcDir.Text = picked;
                _userSettings.LastDowngradeSrcDir = picked;
                UserSettingsService.Save(_userSettings);
            }
            catch (Exception ex)
            {
                AppendOpennessLog("导出失败: " + ex.Message);
                MessageBox.Show(this, "导出失败：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnBrowseDowngradeSrc_Click(object sender, RoutedEventArgs e)
        {
            string picked = UserSettingsService.PickFolder("选择高版本博途导出的 SimaticML XML 目录", _userSettings.LastDowngradeSrcDir);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                TxtDowngradeSrcDir.Text = picked;
                _userSettings.LastDowngradeSrcDir = picked;
                UserSettingsService.Save(_userSettings);
            }
        }

        private void BtnRunDowngrade_Click(object sender, RoutedEventArgs e)
        {
            string srcDir = TxtDowngradeSrcDir.Text.Trim();
            if (string.IsNullOrEmpty(srcDir) || !Directory.Exists(srcDir))
            {
                MessageBox.Show(this, "请先选择有效的高版本 XML 源目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string targetStr = (CmbDowngradeTargetVer.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "V17";
            if (!Enum.TryParse(targetStr, out TiaVersion targetVer))
                targetVer = TiaVersion.V17;

            string outDir = srcDir.TrimEnd(Path.DirectorySeparatorChar) + "_Downgraded_" + targetVer;
            try
            {
                var report = SimaticMlDowngrader.DowngradeDirectory(srcDir, outDir, targetVer);
                AppendDowngradeLog($"=== 跨版本降级至 {targetVer} 完成：处理 {report.ProcessedFiles} 个文件，转换 {report.ModifiedNodesCount} 处节点 ===");
                foreach (var l in report.Logs.Take(40)) AppendDowngradeLog(l);
                if (MessageBox.Show(this, $"已完成向 TIA Portal {targetVer} 的批量降版本转换！\n是否打开输出目录？", "降版本完成", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    Process.Start("explorer.exe", outDir);
                }
            }
            catch (Exception ex)
            {
                AppendDowngradeLog("降版本异常: " + ex.Message);
                MessageBox.Show(this, "降版本转换出错：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==================== HslCommunication 在线联调 ====================

        private void CmbOnlinePlc_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if (CmbOnlinePlc.SelectedItem is PlcProjectConfig selected && selected != _currentPlc)
            {
                SwitchActivePlc(selected);
            }
            else
            {
                RefreshOnlineDebugTable();
            }
        }

        private void RefreshOnlineDebugTable()
        {
            if (_currentPlc == null) return;
            if (TxtPlcIp != null) TxtPlcIp.Text = _currentPlc.PlcIpAddress;
            var offsets = S7DbOffsetCalculator.CalculateHmiDbOffsets(_currentPlc, _templateRepo.GetTemplateDictionary());
            var states = _onlineService.ReadAllActuatorStates(offsets);
            GridOnlineActuators.ItemsSource = states;
        }

        private void BtnConnectPlc_Click(object sender, RoutedEventArgs e)
        {
            string ip = TxtPlcIp.Text.Trim();
            _currentPlc.PlcIpAddress = ip;
            var res = _onlineService.ConnectS1200(ip);
            if (res.IsSuccess)
            {
                LblPlcConnState.Text = $"● 已连接 ({ip})";
                LblPlcConnState.Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                RefreshOnlineDebugTable();
            }
            else
            {
                LblPlcConnState.Text = $"● 连接失败";
                LblPlcConnState.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                MessageBox.Show(this, $"连接 S7-1200 ({ip}) 失败：\n{res.Message}", "连接提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnDisconnectPlc_Click(object sender, RoutedEventArgs e)
        {
            _onlineService.Disconnect();
            LblPlcConnState.Text = "● 已断开";
            LblPlcConnState.Foreground = Brushes.Gray;
            RefreshOnlineDebugTable();
        }

        private void BtnRefreshLiveState_Click(object sender, RoutedEventArgs e) => RefreshOnlineDebugTable();

        private void BtnOnlineWork_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is ActuatorLiveState st)) return;
            var res = _onlineService.WriteBitCommand(st.AddressInfo.HslCmdManualWorkAddr, true);
            if (!res.IsSuccess)
                MessageBox.Show(this, $"写入 [{st.AddressInfo.HslCmdManualWorkAddr}] 失败: {res.Message}", "在线点动提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                RefreshOnlineDebugTable();
        }

        private void BtnOnlineHome_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is ActuatorLiveState st)) return;
            var res = _onlineService.WriteBitCommand(st.AddressInfo.HslCmdManualHomeAddr, true);
            if (!res.IsSuccess)
                MessageBox.Show(this, $"写入 [{st.AddressInfo.HslCmdManualHomeAddr}] 失败: {res.Message}", "在线点动提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                RefreshOnlineDebugTable();
        }

        private void BtnExportCSharpSdk_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = $"导出 [{_currentPlc.ProjectName}] 的 HslCommunication C# 上位机通讯类",
                FileName = $"{QuickIoAllocator.SanitizeIdentifier(_currentPlc.ProjectName)}_Client.Generated.cs",
                Filter = "C# 源代码 (*.cs)|*.cs"
            };
            if (dlg.ShowDialog(this) != true) return;

            var offsets = S7DbOffsetCalculator.CalculateHmiDbOffsets(_currentPlc, _templateRepo.GetTemplateDictionary());
            string code = CSharpSdkCodeGenerator.GenerateS1200HslClientCode(_currentPlc, offsets);
            File.WriteAllText(dlg.FileName, code, new UTF8Encoding(false));
            MessageBox.Show(this, $"已导出 [{_currentPlc.ProjectName}] 配套 C# 上位机通讯代码至：\n{dlg.FileName}", "导出成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnTestModbusTcp_Click(object sender, RoutedEventArgs e)
        {
            string ip = TxtMbTestIp.Text.Trim();
            int.TryParse(TxtMbTestPort.Text, out int port);
            if (port <= 0) port = 502;
            string addr = string.IsNullOrWhiteSpace(TxtMbTestAddr.Text) ? "0" : TxtMbTestAddr.Text.Trim();

            var res = S1200OnlineMonitorService.TestModbusTcpRead(ip, port, 1, addr, 4);
            LblMbTestResult.Text = res.IsSuccess
                ? $"   读取成功: [{string.Join(", ", res.Content)}]"
                : $"   {res.Message}";
        }

        private void UpdateStatusBar(string msg)
        {
            if (LblStatusBar != null)
                LblStatusBar.Text = msg;
        }

        public void RenderAllViewsToDirectory(string outDir)
        {
            Directory.CreateDirectory(outDir);
            double w = 1380;
            double h = 860;

            if (Content is FrameworkElement root)
            {
                void CaptureCurrent(string fileName)
                {
                    root.Measure(new Size(w, h));
                    root.Arrange(new Rect(0, 0, w, h));
                    root.UpdateLayout();
                    RenderArchitectureTreeCanvas();
                    root.Measure(new Size(w, h));
                    root.Arrange(new Rect(0, 0, w, h));
                    root.UpdateLayout();

                    var rtb = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
                    var dv = new DrawingVisual();
                    using (var ctx = dv.RenderOpen())
                    {
                        var vb = new VisualBrush(root);
                        ctx.DrawRectangle(vb, null, new Rect(new Point(0, 0), new Size(w, h)));
                    }
                    rtb.Render(dv);

                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(rtb));
                    using (var fs = File.Create(Path.Combine(outDir, fileName)))
                    {
                        encoder.Save(fs);
                    }
                }

                // 1. 默认极简起步视图（1台PLC -> 1个工位 -> 1台示例气缸，清晰无冗余）
                NavModeling.IsChecked = true;
                SwitchActivePlc(_solution.Plcs[0], ArchSelectedNodeKind.Actuator);
                CaptureCurrent("01_minimal_starter.png");

                // 2. PLC 根节点：工业通讯协议 (8大协议) + 右侧分层与集中总控 DB100 预览树
                _currentPlc.CommSuite.EnableModbusRtuMaster = true;
                _currentPlc.CommSuite.EnableModbusTcpServer = true;
                _currentPlc.CommSuite.EnableS7PutGet = true;
                _currentPlc.CommSuite.EnableTcpSocket = true;
                _currentPlc.CommSuite.EnableProfinetIo = true;
                _selectedNodeKind = ArchSelectedNodeKind.PlcRoot;
                TabPlcComm.IsChecked = true;
                BindSelectedNodeToBottomPanel();
                CaptureCurrent("02_plc_comm_suite.png");

                // 3. 三栏分层模板库（电机 / 气缸 / 工业通讯协议 / 传感器 + 自定义分层管理）
                NavTemplates.IsChecked = true;
                _selectedTemplateCategoryKey = "工业通讯协议";
                RefreshTemplatesGrid();
                CaptureCurrent("03_layered_templates.png");

                // 4. 分层代码预览（展示集中报警/手自动总控 55_CentralCtrl.scl）
                NavCodePreview.IsChecked = true;
                RefreshCodePreviewList();
                var centralFile = (LstPreviewFiles.ItemsSource as List<GeneratedCodeFile>)?.FirstOrDefault(f => f.FileName == "55_CentralCtrl.scl");
                if (centralFile != null) LstPreviewFiles.SelectedItem = centralFile;
                CaptureCurrent("04_central_db_code.png");

                // 5. 博途工程与持久化路径记忆面板
                NavToolbox.IsChecked = true;
                ToolTabOpenness.IsChecked = true;
                CaptureCurrent("05_openness_path_panel.png");
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _onlineService.Dispose();
            base.OnClosed(e);
        }
    }
}
