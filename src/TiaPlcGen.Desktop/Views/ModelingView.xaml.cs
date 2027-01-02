using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;
using TiaPlcGen.Desktop.Rendering;
using TiaPlcGen.Desktop.State;

namespace TiaPlcGen.Desktop.Views
{
    /// <summary>
    /// 高性能架构建模与隔离 IO 配置视图：
    /// 采用静态冻结画刷 + ObservableCollection 增量更新 + 帧合并/防抖重绘 + 惰性预览构建，确保添加/编辑 0 卡顿！
    /// </summary>
    public partial class ModelingView : UserControl
    {
        private WorkspaceController _ws;
        private bool _suppressUiEvents;
        private bool _treeRenderQueued;
        private bool _isRenderingArchTree;
        private DispatcherTimer _textDebounceTimer;

        private readonly ObservableCollection<UnifiedIoRowVm> _ioRows = new ObservableCollection<UnifiedIoRowVm>();
        private readonly ObservableCollection<DeviceParamRowVm> _paramRows = new ObservableCollection<DeviceParamRowVm>();
        private List<ProgramTypeOptionVm> _allProgramOptions = new List<ProgramTypeOptionVm>();
        private bool _blockPreviewExpanded = true;

        public ModelingView()
        {
            InitializeComponent();
            GridUnifiedIo.ItemsSource = _ioRows;
            GridDeviceParams.ItemsSource = _paramRows;
            CmbTiaVersion.ItemsSource = Enum.GetValues(typeof(TiaVersion)).Cast<TiaVersion>().ToList();
        }

        public void Initialize(WorkspaceController workspace)
        {
            _ws = workspace;
            _ws.ActivePlcChanged += OnActivePlcChanged;
            _ws.TemplatesChanged += RefreshProgramTypeDropdown;

            _textDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _textDebounceTimer.Tick += (s, e) =>
            {
                _textDebounceTimer.Stop();
                RenderTreeNow();
                RefreshPlcRootPreviewIfVisible();
                RefreshActuatorBlockPreviewIfVisible();
                _ws?.NotifySummaryChanged();
            };

            RefreshProgramTypeDropdown();
        }

        private void OnActivePlcChanged()
        {
            if (_ws == null || !_ws.HasActiveProject) return;
            RefreshPlcSwitcherPills();
            BindSelectedNodeToBottomPanel();
            ScheduleTreeRender();
            RefreshUndoRedoButtons();
        }

        public void RefreshUndoRedoButtons()
        {
            if (BtnUndo != null) BtnUndo.IsEnabled = _ws?.CanUndo == true;
            if (BtnRedo != null) BtnRedo.IsEnabled = _ws?.CanRedo == true;
        }

        /// <summary>在保存/导出/生成博途或人机程序前强制提交 DataGrid 尚未失焦的单元格编辑，防止末尾编辑丢失</summary>
        public void CommitPendingEdits()
        {
            try
            {
                GridUnifiedIo?.CommitEdit(DataGridEditingUnit.Cell, true);
                GridUnifiedIo?.CommitEdit(DataGridEditingUnit.Row, true);
                GridDeviceParams?.CommitEdit(DataGridEditingUnit.Cell, true);
                GridDeviceParams?.CommitEdit(DataGridEditingUnit.Row, true);
            }
            catch { }
        }

        private void BtnUndo_Click(object sender, RoutedEventArgs e) => _ws?.Undo();
        private void BtnRedo_Click(object sender, RoutedEventArgs e) => _ws?.Redo();

        private void TxtGlobalSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) ExecuteGlobalSearch();
        }

        private void BtnGlobalSearch_Click(object sender, RoutedEventArgs e) => ExecuteGlobalSearch();

        private void ExecuteGlobalSearch()
        {
            if (_ws == null || !_ws.HasActiveProject) return;
            string kw = TxtGlobalSearch?.Text?.Trim();
            if (string.IsNullOrWhiteSpace(kw)) return;

            var matches = _ws.SearchNodes(kw);
            if (matches.Count == 0)
            {
                _ws.ReportStatus($"未找到包含「{kw}」的工位、设备或隔离信号");
                return;
            }
            _ws.JumpToSearchMatch(matches[0]);
            if (matches.Count > 1)
                _ws.ReportStatus($"已定位第 1 / {matches.Count} 条匹配项：{matches[0].DisplayText}");
        }

        public void RefreshProgramTypeDropdown()
        {
            if (_ws == null || CmbProgramType == null || CmbTemplateCategory == null) return;
            var allActTemplates = _ws.TemplateRepo.GetActuatorTemplates();

            _allProgramOptions = new List<ProgramTypeOptionVm>
            {
                new ProgramTypeOptionVm { Id = string.Empty, Category = "__NONE__", DisplayTitle = "未绑定 (仅生成隔离映射信号)", Template = null }
            };

            foreach (var tpl in allActTemplates)
            {
                string title = tpl.IsBuiltIn ? tpl.Name : $"[自定义] {tpl.Name}";
                _allProgramOptions.Add(new ProgramTypeOptionVm
                {
                    Id = tpl.Id,
                    Category = tpl.Category ?? "其他",
                    DisplayTitle = title,
                    Template = tpl
                });
            }

            var catOptions = new List<CategoryFilterOptionVm>
            {
                new CategoryFilterOptionVm { Key = "__ALL__", DisplayTitle = $"全部分类 ({allActTemplates.Count})" }
            };
            foreach (var cat in _ws.TemplateRepo.GetAllCategories())
            {
                int cnt = allActTemplates.Count(t => string.Equals(t.Category, cat, StringComparison.OrdinalIgnoreCase));
                if (cnt > 0)
                    catOptions.Add(new CategoryFilterOptionVm { Key = cat, DisplayTitle = $"{cat} ({cnt})" });
            }

            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            CmbTemplateCategory.ItemsSource = catOptions;
            if (CmbTemplateCategory.SelectedIndex < 0 && catOptions.Count > 0)
                CmbTemplateCategory.SelectedIndex = 0;
            ApplyCategoryFilterToProgramDropdown("__ALL__", _ws.CurrentActuator?.TemplateId);
            _suppressUiEvents = prev;
        }

        private void ApplyCategoryFilterToProgramDropdown(string categoryKey, string keepTemplateId)
        {
            if (CmbProgramType == null) return;
            IEnumerable<ProgramTypeOptionVm> filtered;
            if (string.IsNullOrWhiteSpace(categoryKey) || categoryKey == "__ALL__")
            {
                filtered = _allProgramOptions;
            }
            else
            {
                filtered = _allProgramOptions.Where(o =>
                    string.IsNullOrEmpty(o.Id) ||
                    string.Equals(o.Category, categoryKey, StringComparison.OrdinalIgnoreCase));
            }

            var list = filtered.ToList();
            CmbProgramType.ItemsSource = list;
            if (!string.IsNullOrEmpty(keepTemplateId))
            {
                var found = list.FirstOrDefault(o => string.Equals(o.Id, keepTemplateId, StringComparison.OrdinalIgnoreCase));
                CmbProgramType.SelectedItem = found;
            }
            else if (keepTemplateId == string.Empty)
            {
                CmbProgramType.SelectedItem = list.FirstOrDefault(o => string.IsNullOrEmpty(o.Id));
            }
        }

        private void CmbTemplateCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws == null) return;
            if (!(CmbTemplateCategory.SelectedItem is CategoryFilterOptionVm cat)) return;

            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            ApplyCategoryFilterToProgramDropdown(cat.Key, _ws.CurrentActuator?.TemplateId);
            _suppressUiEvents = prev;
            _ws.ReportStatus($"已筛选分类「{cat.DisplayTitle}」，请在右侧下拉框中选择具体功能块模板");
        }

        // ==================== 高性能帧合并 & 防抖重绘调度 ====================

        public void RenderTreeNow()
        {
            if (ArchTreeCanvas == null || _ws?.CurrentPlc == null || _isRenderingArchTree) return;
            _isRenderingArchTree = true;
            try
            {
                ArchTreeRenderer.Render(
                    ArchTreeCanvas,
                    ArchScrollViewer,
                    _ws.CurrentPlc,
                    _ws.TemplateRepo.GetTemplateDictionary(),
                    _ws.SelectedNodeKind,
                    _ws.CurrentStation,
                    _ws.CurrentActuator,
                    onSelectPlcRoot: () =>
                    {
                        _ws.SelectPlcRoot();
                        BindSelectedNodeToBottomPanel();
                        ScheduleTreeRender();
                    },
                    onSelectStation: st =>
                    {
                        _ws.SelectStation(st);
                        BindSelectedNodeToBottomPanel();
                        ScheduleTreeRender();
                    },
                    onQuickAddDeviceToStation: st =>
                    {
                        _ws.SelectStation(st);
                        BtnAddActuator_Click(this, new RoutedEventArgs());
                    },
                    onSelectActuator: (st, act) =>
                    {
                        _ws.SelectActuator(st, act);
                        BindSelectedNodeToBottomPanel();
                        ScheduleTreeRender();
                    });
            }
            finally
            {
                _isRenderingArchTree = false;
            }
        }

        private void ScheduleTreeRender()
        {
            if (_treeRenderQueued) return;
            _treeRenderQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                _treeRenderQueued = false;
                RenderTreeNow();
            }));
        }

        private void ScheduleDebouncedTextSync()
        {
            if (_textDebounceTimer == null) return;
            _textDebounceTimer.Stop();
            _textDebounceTimer.Start();
        }

        private void ArchScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_isRenderingArchTree || _ws?.CurrentPlc == null) return;
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) < 2) return;
            ScheduleTreeRender();
        }

        // ==================== 多 PLC 切换胶囊栏 ====================

        public void RefreshPlcSwitcherPills()
        {
            if (PnlPlcPills == null || _ws?.Solution == null) return;
            PnlPlcPills.Children.Clear();
            LblPlcCountBadge.Text = $"{_ws.Solution.Plcs.Count} 台";

            foreach (var plc in _ws.Solution.Plcs)
            {
                bool active = plc == _ws.CurrentPlc;
                string cpuShort = (plc.CpuModel ?? "CPU 1214C").Split('(')[0].Trim();
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(11, 5, 11, 5),
                    Margin = new Thickness(0, 0, 8, 0),
                    Cursor = Cursors.Hand,
                    Background = active ? UiBrushes.Accent : UiBrushes.SurfaceOffWhite,
                    BorderBrush = active ? UiBrushes.Accent : UiBrushes.BorderInput,
                    BorderThickness = new Thickness(1),
                    ToolTip = $"{plc.ProjectName} | {plc.CpuModel} | {plc.PlcIpAddress} | {plc.SubDevices.Count} 工位"
                };

                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = active ? Brushes.White : UiBrushes.BlueDot,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                });
                sp.Children.Add(new TextBlock
                {
                    Text = plc.ProjectName,
                    Foreground = active ? Brushes.White : UiBrushes.TextDark,
                    FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                });
                sp.Children.Add(new TextBlock
                {
                    Text = $" · {cpuShort.Replace("CPU ", "")} ({plc.SubDevices.Count}工位)",
                    Foreground = active ? UiBrushes.AccentPillSub : UiBrushes.TextMuted,
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                });

                pill.Child = sp;
                var captured = plc;
                pill.MouseLeftButtonUp += (s, e) => _ws.SwitchActivePlc(captured);
                PnlPlcPills.Children.Add(pill);
            }
        }

        private void BtnAddPlc_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.Solution == null) return;
            int nextNum = _ws.Solution.Plcs.Count + 1;
            string plcName = $"PLC_{nextNum:D2}";
            int suffix = nextNum;
            while (_ws.Solution.Plcs.Any(p => string.Equals(p.ProjectName, plcName, StringComparison.OrdinalIgnoreCase)))
            {
                suffix++;
                plcName = $"PLC_{suffix:D2}";
            }

            var newPlc = new PlcProjectConfig
            {
                ProjectName = plcName,
                TargetTiaVersion = _ws.Solution.TargetTiaVersion,
                GenerationMode = _ws.Solution.GenerationMode,
                CpuModel = "CPU 1214C DC/DC/DC",
                CpuOrderNumber = "6ES7 214-1AG40-0XB0/V4.4",
                PlcIpAddress = $"192.168.0.{10 * nextNum}",
                HmiDbBaseNumber = 100
            };
            newPlc.SubDevices.Add(new SubDeviceConfig
            {
                Name = "工位1",
                Description = "空白工位模块",
                CodePrefix = "St01",
                GenerateSequenceBlock = true
            });

            _ws.PushUndoSnapshot();
            _ws.Solution.Plcs.Add(newPlc);
            _ws.SwitchActivePlc(newPlc, ArchSelectedNodeKind.PlcRoot);
            _ws.NotifySummaryChanged();
            _ws.ReportStatus($"已新增控制器 [{newPlc.ProjectName}]，当前共 {_ws.Solution.Plcs.Count} 台 PLC");
        }

        private void BtnDeletePlc_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.Solution == null || _ws.CurrentPlc == null) return;
            if (_ws.Solution.Plcs.Count <= 1)
            {
                MessageBox.Show(Window.GetWindow(this), "工程中至少需要保留 1 台 PLC 控制器。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(Window.GetWindow(this), $"确定删除 PLC [{_ws.CurrentPlc.ProjectName}] 吗？",
                "确认删除 PLC", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            _ws.PushUndoSnapshot();
            _ws.Solution.Plcs.Remove(_ws.CurrentPlc);
            _ws.SwitchActivePlc(_ws.Solution.Plcs[0]);
            _ws.NotifySummaryChanged();
        }

        // ==================== 下半框节点联动绑定 ====================

        public void BindSelectedNodeToBottomPanel()
        {
            if (BottomPanelActuator == null || _ws?.CurrentPlc == null) return;
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;

            BottomPanelActuator.Visibility = _ws.SelectedNodeKind == ArchSelectedNodeKind.Actuator ? Visibility.Visible : Visibility.Collapsed;
            BottomPanelStation.Visibility = _ws.SelectedNodeKind == ArchSelectedNodeKind.Station ? Visibility.Visible : Visibility.Collapsed;
            BottomPanelPlcRoot.Visibility = _ws.SelectedNodeKind == ArchSelectedNodeKind.PlcRoot ? Visibility.Visible : Visibility.Collapsed;

            if (_ws.SelectedNodeKind == ArchSelectedNodeKind.Actuator)
            {
                BindCurrentActuatorToUi();
            }
            else if (_ws.SelectedNodeKind == ArchSelectedNodeKind.Station && _ws.CurrentStation != null)
            {
                BindCurrentStationToUi();
            }
            else
            {
                SyncPlcGlobalFieldsFromProject();
                RefreshPlcRootPreviewIfVisible();
            }

            _suppressUiEvents = prev;
        }

        private void BindCurrentStationToUi()
        {
            var plc = _ws.CurrentPlc;
            var st = _ws.CurrentStation;
            string ioDb = TiaFolderLayout.IoDbName(st);
            string hmiDb = TiaFolderLayout.HmiDbName(st);
            int hmiNum = TiaFolderLayout.HmiDbNumber(plc, st);
            int centralNum = TiaFolderLayout.CentralDbNumber(plc);

            LblStationBreadcrumb.Text = $"{plc.ProjectName} > {st.Name}";
            TxtSubName.Text = st.Name;
            TxtSubPrefix.Text = st.CodePrefix;
            TxtSubDesc.Text = st.Description;
            RadStationLangInherit.IsChecked = st.StationBlockLanguage == BlockLanguageMode.Inherit;
            RadStationLangScl.IsChecked = st.StationBlockLanguage == BlockLanguageMode.Scl;
            RadStationLangLad.IsChecked = st.StationBlockLanguage == BlockLanguageMode.Lad;
            LblStationIsolationBanner.Text =
                $"隔离资源：{ioDb} · {hmiDb} [DB{hmiNum}] · 三件套 {TiaFolderLayout.InterlockFcName(st)} / {TiaFolderLayout.HomingFbName(st)} / {TiaFolderLayout.SequenceFbName(st)} · 映射 {TiaFolderLayout.MapInFcName(st)}/Out";

            var summaryRows = new List<UnifiedIoRowVm>();
            foreach (var a in st.Actuators)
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
            PnlEmptyStationHint.Visibility = st.Actuators.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BindCurrentActuatorToUi()
        {
            var act = _ws.CurrentActuator;
            var st = _ws.CurrentStation;
            if (act == null)
            {
                if (st != null) _ws.SelectStation(st);
                else _ws.SelectPlcRoot();
                BindSelectedNodeToBottomPanel();
                return;
            }

            LblActuatorIoDbBadge.Text = st != null ? TiaFolderLayout.IoDbName(st) : "DB_IO_St01";
            LblSelectedBreadcrumb.Text = $"{st?.Name} > {act.Name}";
            TxtActuatorName.Text = act.Name;
            TxtActuatorSymbol.Text = act.SymbolName;

            // 同步当前设备的块级语言选择（跟随 / SCL / LAD 梯形图）
            RadBlockLangInherit.IsChecked = act.BlockLanguage == BlockLanguageMode.Inherit;
            RadBlockLangScl.IsChecked = act.BlockLanguage == BlockLanguageMode.Scl;
            RadBlockLangLad.IsChecked = act.BlockLanguage == BlockLanguageMode.Lad;

            // 级联定位到当前模板所属分类并过滤右侧功能块下拉框
            var matchedGlobal = _allProgramOptions.FirstOrDefault(o => string.Equals(o.Id, act.TemplateId ?? "", StringComparison.OrdinalIgnoreCase));
            string targetCatKey = matchedGlobal?.Template != null ? matchedGlobal.Template.Category : "__ALL__";
            var catList = CmbTemplateCategory.ItemsSource as List<CategoryFilterOptionVm>;
            var matchedCat = catList?.FirstOrDefault(c => string.Equals(c.Key, targetCatKey, StringComparison.OrdinalIgnoreCase))
                             ?? catList?.FirstOrDefault();
            if (matchedCat != null) CmbTemplateCategory.SelectedItem = matchedCat;
            ApplyCategoryFilterToProgramDropdown(matchedCat?.Key ?? "__ALL__", act.TemplateId ?? string.Empty);

            CmbProgramType.ToolTip = matchedGlobal?.Template?.SupportedMethods?.Count > 0
                ? "已封装控制方法：\n• " + string.Join("\n• ", matchedGlobal.Template.SupportedMethods)
                : null;

            // 按有效语言智能默认右侧预览视图（LAD 模式自动展示梯形图逻辑，SCL 模式自动展示 SCL 代码）
            var effLang = TiaFolderLayout.ResolveActuatorEffectiveLanguage(_ws.CurrentPlc, act);
            if (TabActPreviewXml.IsChecked != true)
            {
                TabActPreviewLad.IsChecked = effLang == BlockLanguageMode.Lad;
                TabActPreviewScl.IsChecked = effLang != BlockLanguageMode.Lad;
            }

            ChkEthernet.IsChecked = act.UseEthernet;
            ChkRs485.IsChecked = act.UseRs485;

            TxtEthIp.Text = act.Ethernet.RemoteIp;
            TxtEthPort.Text = act.Ethernet.RemotePort.ToString();
            TxtEthAddr.Text = act.Ethernet.DataAddress.ToString();
            TxtEthLen.Text = act.Ethernet.DataLength.ToString();
            TxtEthConnId.Text = act.Ethernet.ConnectionId.ToString();

            Txt485Slave.Text = act.Rs485.SlaveAddress.ToString();
            Txt485Mode.Text = act.Rs485.Mode.ToString();
            Txt485Addr.Text = act.Rs485.DataAddress.ToString();
            Txt485Len.Text = act.Rs485.DataLength.ToString();

            ReloadUnifiedIoRows();
            RefreshActuatorBlockPreviewIfVisible();
        }

        private void RefreshPlcRootPreviewIfVisible()
        {
            if (_ws?.CurrentPlc == null || BottomPanelPlcRoot.Visibility != Visibility.Visible) return;
            var plc = _ws.CurrentPlc;
            LblPlcArchSummaryText.Text =
                $"当前 PLC：{plc.SubDevices.Count} 个工位 · {plc.SubDevices.Sum(s => s.Actuators.Count)} 台设备  |  " +
                $"DI:{plc.TotalDiCount}  DO:{plc.TotalDoCount}  AI:{plc.TotalAiCount}  AO:{plc.TotalAoCount}";
            TxtFolderTreePreview.Text = TiaFolderLayout.BuildTreePreview(plc, _ws.TemplateRepo.GetTemplateDictionary());
        }

        private void SyncPlcGlobalFieldsFromProject()
        {
            var sol = _ws?.Solution;
            var plc = _ws?.CurrentPlc;
            if (sol == null || plc == null) return;
            if (plc.CommSuite == null) plc.CommSuite = new PlcCommSuiteConfig();

            TxtSolutionName.Text = sol.SolutionName;
            TxtProjectName.Text = plc.ProjectName;
            CmbTiaVersion.SelectedItem = plc.TargetTiaVersion;
            CmbGenMode.SelectedIndex = plc.GenerationMode == CodeGenMode.AllScl ? 0
                                     : (plc.GenerationMode == CodeGenMode.HybridSclLad ? 1 : 2);
            TxtOverviewPlcIp.Text = plc.PlcIpAddress;
            TxtHmiBaseDb.Text = plc.HmiDbBaseNumber.ToString();

            foreach (ComboBoxItem item in CmbCpuOrder.Items)
            {
                string tag = item.Tag?.ToString() ?? string.Empty;
                if (!string.IsNullOrEmpty(tag) && !string.IsNullOrEmpty(plc.CpuOrderNumber) &&
                    tag.Split('/')[0].Equals(plc.CpuOrderNumber.Split('/')[0], StringComparison.OrdinalIgnoreCase))
                {
                    CmbCpuOrder.SelectedItem = item;
                    break;
                }
            }

            var port = plc.Rs485Ports.FirstOrDefault();
            if (port != null)
            {
                TxtHwId485.Text = port.HwIdentifier.ToString();
                TxtBaud485.Text = port.BaudRate.ToString();
            }

            var cs = plc.CommSuite;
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

        // ==================== IO 信号增量表操作（零重载、极速响应） ====================

        private void UpdateFilterPillCounts()
        {
            var act = _ws?.CurrentActuator;
            int di = act?.DiPoints.Count ?? 0;
            int dq = act?.DoPoints.Count ?? 0;
            int ai = act?.AiPoints.Count ?? 0;
            int ao = act?.AoPoints.Count ?? 0;

            FilterAll.Content = $"全部 ({di + dq + ai + ao})";
            FilterDi.Content = $"DI ({di})";
            FilterDo.Content = $"DO ({dq})";
            FilterAi.Content = $"AI ({ai})";
            FilterAo.Content = $"AO ({ao})";
            bool hasComm = act != null && (act.UseRs485 || act.UseEthernet);
            FilterComm.Content = hasComm ? "通讯 ●" : "通讯";
        }

        private void ReloadUnifiedIoRows()
        {
            UpdateFilterPillCounts();

            bool showComm = FilterComm.IsChecked == true;
            bool showParams = FilterParams != null && FilterParams.IsChecked == true;
            PnlCommCards.Visibility = showComm ? Visibility.Visible : Visibility.Collapsed;
            if (PnlRetainParams != null) PnlRetainParams.Visibility = showParams ? Visibility.Visible : Visibility.Collapsed;
            PnlUnifiedIoTable.Visibility = (!showComm && !showParams) ? Visibility.Visible : Visibility.Collapsed;
            PnlAddIoButtons.Visibility = (!showComm && !showParams) ? Visibility.Visible : Visibility.Collapsed;

            if (showParams)
            {
                ReloadDeviceRetainParams();
                return;
            }
            if (showComm || _ws?.CurrentActuator == null) return;

            var act = _ws.CurrentActuator;
            IEnumerable<IoPointConfig> pts;
            if (FilterDi.IsChecked == true) pts = act.DiPoints;
            else if (FilterDo.IsChecked == true) pts = act.DoPoints;
            else if (FilterAi.IsChecked == true) pts = act.AiPoints;
            else if (FilterAo.IsChecked == true) pts = act.AoPoints;
            else pts = act.DiPoints.Concat(act.DoPoints).Concat(act.AiPoints).Concat(act.AoPoints);

            string ioDb = _ws.CurrentStation != null ? TiaFolderLayout.IoDbName(_ws.CurrentStation) : "DB_IO_St01";
            _ioRows.Clear();
            foreach (var p in pts)
                _ioRows.Add(new UnifiedIoRowVm { IsolatedDbName = ioDb, Point = p });

            // 仅当存在模拟量 AI/AO 时显示下限/上限列，让开关量设备的 IO 映射表保持极致紧凑！
            bool hasAnalog = _ioRows.Any(r => r.Point != null && (r.Point.Direction == IoDirection.AI || r.Point.Direction == IoDirection.AO));
            if (ColScaleMin != null) ColScaleMin.Visibility = hasAnalog ? Visibility.Visible : Visibility.Collapsed;
            if (ColScaleMax != null) ColScaleMax.Visibility = hasAnalog ? Visibility.Visible : Visibility.Collapsed;

            PnlEmptyIoHint.Visibility = _ioRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void IoFilter_Checked(object sender, RoutedEventArgs e)
        {
            if (GridUnifiedIo == null || _ws == null) return;
            ReloadUnifiedIoRows();
        }

        private void BtnAddDi_Click(object sender, RoutedEventArgs e) => AddCustomIoRow(IoDirection.DI);
        private void BtnAddDo_Click(object sender, RoutedEventArgs e) => AddCustomIoRow(IoDirection.DO);
        private void BtnAddAi_Click(object sender, RoutedEventArgs e) => AddCustomIoRow(IoDirection.AI);
        private void BtnAddAo_Click(object sender, RoutedEventArgs e) => AddCustomIoRow(IoDirection.AO);

        private void AddCustomIoRow(IoDirection dir)
        {
            var act = _ws?.CurrentActuator;
            var st = _ws?.CurrentStation;
            if (act == null || st == null) return;

            var targetList = QuickIoAllocator.GetPointListByDirection(act, dir);
            int idx = targetList.Count + 1;
            string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
            string fieldName = $"{sym}_{dir}{idx}";
            while (targetList.Any(p => string.Equals(p.FieldName, fieldName, StringComparison.OrdinalIgnoreCase)))
                fieldName = $"{sym}_{dir}{++idx}";

            var newPt = new IoPointConfig
            {
                Direction = dir,
                Role = $"custom_{dir}_{idx}",
                DataType = (dir == IoDirection.DI || dir == IoDirection.DO) ? "Bool" : "Int",
                FieldName = fieldName,
                Comment = $"{act.Name}-{dir}信号{idx}"
            };
            targetList.Add(newPt);

            // 增量追加至 ObservableCollection，无需重建整个 DataGrid！
            bool matchesFilter = FilterAll.IsChecked == true
                || (FilterDi.IsChecked == true && dir == IoDirection.DI)
                || (FilterDo.IsChecked == true && dir == IoDirection.DO)
                || (FilterAi.IsChecked == true && dir == IoDirection.AI)
                || (FilterAo.IsChecked == true && dir == IoDirection.AO);

            if (matchesFilter)
            {
                _ioRows.Add(new UnifiedIoRowVm { IsolatedDbName = TiaFolderLayout.IoDbName(st), Point = newPt });
                PnlEmptyIoHint.Visibility = Visibility.Collapsed;
                if (dir == IoDirection.AI || dir == IoDirection.AO)
                {
                    if (ColScaleMin != null) ColScaleMin.Visibility = Visibility.Visible;
                    if (ColScaleMax != null) ColScaleMax.Visibility = Visibility.Visible;
                }
            }
            UpdateFilterPillCounts();
            ScheduleTreeRender();
            RefreshActuatorBlockPreviewIfVisible();
            _ws.NotifySummaryChanged();
        }

        private void BtnRemoveUnifiedIoRow_Click(object sender, RoutedEventArgs e)
        {
            var act = _ws?.CurrentActuator;
            if (act == null) return;
            if (!((sender as FrameworkElement)?.DataContext is UnifiedIoRowVm row) || row.Point == null) return;

            act.DiPoints.Remove(row.Point);
            act.DoPoints.Remove(row.Point);
            act.AiPoints.Remove(row.Point);
            act.AoPoints.Remove(row.Point);

            _ioRows.Remove(row);
            PnlEmptyIoHint.Visibility = _ioRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateFilterPillCounts();
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
        }

        private void IoGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            _ws?.NotifySummaryChanged();
            ScheduleDebouncedTextSync();
        }

        private void ReloadDeviceRetainParams()
        {
            _paramRows.Clear();
            var act = _ws?.CurrentActuator;
            if (act == null) return;
            if (act.Parameters == null) act.Parameters = new Dictionary<string, string>();
            var tpl = !string.IsNullOrWhiteSpace(act.TemplateId) ? _ws.TemplateRepo.GetById(act.TemplateId) : null;
            string udt = (tpl?.UdtName ?? string.Empty).Trim('"');

            void AddParam(string key, string label, string defVal, string hint)
            {
                string cur = act.Parameters.TryGetValue(key, out string v) && !string.IsNullOrWhiteSpace(v) ? v : defVal;
                _paramRows.Add(new DeviceParamRowVm { Key = key, DisplayName = label, Value = cur, UnitOrHint = hint });
            }

            if (udt.Equals("typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
            {
                AddParam("timeoutSec", "动作超时报警时间", "5", "单位: 秒 (写入 DB_Param_Retain)");
                AddParam("delayHomeMs", "原位到位防抖延时", "100", "单位: ms");
                AddParam("delayWorkMs", "动位到位防抖延时", "100", "单位: ms");
            }
            else if (udt.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase))
            {
                AddParam("setSpeedInt", "自动目标频率(0.1Hz)", "250", "例: 250 = 25.0Hz, 500 = 50.0Hz");
                AddParam("fbkTimeoutSec", "吸合运行反馈超时", "3", "单位: 秒");
            }
            else if (udt.Equals("typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase) ||
                     udt.Equals("typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase))
            {
                AddParam("jogVel", "手动点动默认速度", "30.0", "单位: mm/s 或 RPM");
                AddParam("targetVel", "自动默认定位速度", "100.0", "配套 1..16 点位表未填速度时生效");
                AddParam("torqueLimitPct", "转矩/推力限幅百分比", "100.0", "单位: % (5..300)");
            }
            else if (udt.Equals("typeAnalogCtrl", StringComparison.OrdinalIgnoreCase))
            {
                AddParam("highAlarmLimit", "工程量高限预警值", "90.0", "与工程量程单位一致");
                AddParam("lowAlarmLimit", "工程量低限预警值", "10.0", "与工程量程单位一致");
            }
            else if (udt.Equals("typeProcessCtrl", StringComparison.OrdinalIgnoreCase))
            {
                AddParam("setPoint", "目标控制设定值", "100.0", "温度℃ / 目标长度mm / 力矩%");
                AddParam("paramInt", "过程整定辅助参数", "10", "整定周期或系数");
            }
            else if (udt.Equals("typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
            {
                AddParam("overridePct", "机器人默认速度倍率", "80", "范围: 1..100 %");
                AddParam("cmdTaskId", "默认执行任务号", "1", "CMD_ID 初值");
            }
            else
            {
                AddParam("timeoutMs", "默认超时时间", "3000", "单位: ms");
            }
        }

        private void GridDeviceParams_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            var act = _ws?.CurrentActuator;
            if (act == null) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (act.Parameters == null) act.Parameters = new Dictionary<string, string>();
                foreach (var row in _paramRows)
                {
                    if (!string.IsNullOrWhiteSpace(row.Key))
                        act.Parameters[row.Key] = (row.Value ?? string.Empty).Trim();
                }
                _ws.NotifySummaryChanged();
            }));
        }

        // ==================== 单块 / 工位级 SCL & LAD 梯形图切换与右栏实时预览 ====================

        private void ActBlockLang_Checked(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentActuator == null) return;
            var act = _ws.CurrentActuator;
            if (RadBlockLangScl.IsChecked == true) act.BlockLanguage = BlockLanguageMode.Scl;
            else if (RadBlockLangLad.IsChecked == true) act.BlockLanguage = BlockLanguageMode.Lad;
            else act.BlockLanguage = BlockLanguageMode.Inherit;

            var eff = TiaFolderLayout.ResolveActuatorEffectiveLanguage(_ws.CurrentPlc, act);
            _suppressUiEvents = true;
            TabActPreviewLad.IsChecked = eff == BlockLanguageMode.Lad;
            TabActPreviewScl.IsChecked = eff != BlockLanguageMode.Lad;
            _suppressUiEvents = false;

            RefreshActuatorBlockPreviewIfVisible();
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
            _ws.ReportStatus($"设备 [{act.Name}] 已设为：{(eff == BlockLanguageMode.Lad ? "LAD 梯形图 (.xml)" : "SCL 纯代码 (.scl)")}");
        }

        private void StationBlockLang_Checked(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentStation == null) return;
            var st = _ws.CurrentStation;
            if (RadStationLangScl.IsChecked == true) st.StationBlockLanguage = BlockLanguageMode.Scl;
            else if (RadStationLangLad.IsChecked == true) st.StationBlockLanguage = BlockLanguageMode.Lad;
            else st.StationBlockLanguage = BlockLanguageMode.Inherit;

            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
            bool useLad = TiaFolderLayout.ResolveStationDevicesUseLad(_ws.CurrentPlc, st);
            _ws.ReportStatus($"工位 [{st.Name}] 设备驱动块 FB_{TiaFolderLayout.Prefix(st)}_Devices 已设为：{(useLad ? "LAD 梯形图" : "SCL 代码")}");
        }

        private void ActBlockPreviewTab_Checked(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents || TxtActBlockPreview == null) return;
            RefreshActuatorBlockPreviewIfVisible();
        }

        private void BtnToggleBlockPreview_Click(object sender, RoutedEventArgs e)
        {
            _blockPreviewExpanded = !_blockPreviewExpanded;
            if (_blockPreviewExpanded)
            {
                ColActuatorSplit.Width = new GridLength(10);
                ColActuatorRight.MinWidth = 290;
                ColActuatorRight.Width = new GridLength(0.78, GridUnitType.Star);
                ActuatorVertSplitter.Visibility = Visibility.Visible;
                PnlActuatorBlockPreview.Visibility = Visibility.Visible;
                BtnToggleBlockPreview.Content = "收起块视图";
                RefreshActuatorBlockPreviewIfVisible();
            }
            else
            {
                ColActuatorSplit.Width = new GridLength(0);
                ColActuatorRight.MinWidth = 0;
                ColActuatorRight.Width = new GridLength(0);
                ActuatorVertSplitter.Visibility = Visibility.Collapsed;
                PnlActuatorBlockPreview.Visibility = Visibility.Collapsed;
                BtnToggleBlockPreview.Content = "展开块视图";
            }
        }

        public void RefreshActuatorBlockPreviewIfVisible()
        {
            if (!_blockPreviewExpanded || BottomPanelActuator?.Visibility != Visibility.Visible || TxtActBlockPreview == null) return;
            var act = _ws?.CurrentActuator;
            var st = _ws?.CurrentStation;
            var plc = _ws?.CurrentPlc;
            if (act == null || plc == null) return;

            var tpl = !string.IsNullOrWhiteSpace(act.TemplateId) ? _ws.TemplateRepo.GetById(act.TemplateId) : null;
            var eff = TiaFolderLayout.ResolveActuatorEffectiveLanguage(plc, act);
            bool isLad = eff == BlockLanguageMode.Lad;

            LblActBlockTitle.Text = tpl != null ? tpl.FbName : "未绑定功能块";
            LblActEffectiveLang.Text = isLad ? "生成: LAD 梯形图" : "生成: SCL 代码";
            BdgActEffectiveLang.Background = isLad ? UiBrushes.AmberSoft : UiBrushes.AccentDark;
            LblActEffectiveLang.Foreground = isLad ? UiBrushes.AmberText : UiBrushes.AccentLightText;

            if (tpl == null)
            {
                LblActTemplateMethods.Text = "当前设备仅生成隔离映射信号，可在左侧「模块分类 + 功能块模板」中绑定标准块";
                TxtActBlockPreview.Text = "// 未绑定标准功能块模板，仅在 " + (st != null ? TiaFolderLayout.IoDbName(st) : "DB_IO_St01") + " 中生成隔离 IO 字段。";
                return;
            }

            LblActTemplateMethods.Text = tpl.SupportedMethods != null && tpl.SupportedMethods.Count > 0
                ? string.Join(" · ", tpl.SupportedMethods)
                : (tpl.Description ?? string.Empty);

            string stPrefix = st != null ? TiaFolderLayout.Prefix(st) : "St01";
            if (TabActPreviewLad.IsChecked == true)
            {
                TxtActBlockPreview.Text = SimaticMlBlockLadSynthesizer.BuildReadableLadderDiagram(tpl, act, stPrefix);
            }
            else if (TabActPreviewXml.IsChecked == true)
            {
                TxtActBlockPreview.Text = SimaticMlBlockLadSynthesizer.GetOrSynthesizeBlockLadXml(tpl, plc.TargetTiaVersion);
            }
            else
            {
                // SCL 代码视图：顶部先展示该设备在工位中的实际隔离调用片段，再展示完整标准块源码
                var callLines = SclFrameworkGenerator.BuildPinAssignmentExpressions(stPrefix, act, tpl);
                string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"// ---- [工位调用实参] FB_{stPrefix}_Devices ----");
                sb.AppendLine($"#inst{sym}(");
                for (int i = 0; i < callLines.Count; i++)
                    sb.AppendLine($"   {callLines[i]}{(i < callLines.Count - 1 ? "," : "")}");
                sb.AppendLine(");");
                sb.AppendLine();
                sb.AppendLine($"// ---- [标准功能块源码] {tpl.FbName} ----");
                sb.Append(tpl.FbSclContent);
                TxtActBlockPreview.Text = sb.ToString();
            }
        }

        // ==================== 工位 / 设备 增删与属性编辑 ====================

        private void BtnAddSubDevice_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            int nextNum = _ws.CurrentPlc.SubDevices.Count + 1;
            string prefix = $"St{nextNum:D2}";
            while (_ws.CurrentPlc.SubDevices.Any(s => string.Equals(s.CodePrefix, prefix, StringComparison.OrdinalIgnoreCase)))
            {
                nextNum++;
                prefix = $"St{nextNum:D2}";
            }

            var sub = new SubDeviceConfig
            {
                Name = $"工位{nextNum}",
                Description = $"工位{nextNum}独立隔离模块",
                CodePrefix = prefix,
                GenerateSequenceBlock = true
            };
            _ws.PushUndoSnapshot();
            _ws.CurrentPlc.SubDevices.Add(sub);
            _ws.SelectStation(sub);

            RefreshPlcSwitcherPills();
            BindSelectedNodeToBottomPanel();
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
            _ws.ReportStatus($"已新增隔离工位 [{sub.Name}] ({sub.IsolatedIoDbName})");
        }

        private void BtnCloneSubDevice_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null || _ws.CurrentStation == null) return;
            _ws.PushUndoSnapshot();
            var cloned = QuickIoAllocator.CloneStation(_ws.CurrentPlc, _ws.CurrentStation);
            if (cloned == null) return;

            int idx = _ws.CurrentPlc.SubDevices.IndexOf(_ws.CurrentStation);
            if (idx >= 0 && idx < _ws.CurrentPlc.SubDevices.Count - 1)
                _ws.CurrentPlc.SubDevices.Insert(idx + 1, cloned);
            else
                _ws.CurrentPlc.SubDevices.Add(cloned);

            _ws.SelectStation(cloned);
            RefreshPlcSwitcherPills();
            BindSelectedNodeToBottomPanel();
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
            _ws.ReportStatus($"已一键克隆工位 [{cloned.Name}]（隔离块 {cloned.IsolatedIoDbName}，含 {cloned.Actuators.Count} 台设备）");
        }

        private void BtnDeleteSubDevice_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null || _ws.CurrentStation == null) return;
            if (MessageBox.Show(Window.GetWindow(this), $"确定删除工位 [{_ws.CurrentStation.Name}] 及其下属 {_ws.CurrentStation.Actuators.Count} 台设备吗？",
                "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            _ws.PushUndoSnapshot();
            _ws.CurrentPlc.SubDevices.Remove(_ws.CurrentStation);
            var firstSt = _ws.CurrentPlc.SubDevices.FirstOrDefault();
            var firstAct = firstSt?.Actuators.FirstOrDefault();
            if (firstAct != null) _ws.SelectActuator(firstSt, firstAct);
            else if (firstSt != null) _ws.SelectStation(firstSt);
            else _ws.SelectPlcRoot();

            RefreshPlcSwitcherPills();
            BindSelectedNodeToBottomPanel();
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
        }

        private void TxtSubMeta_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentStation == null) return;
            var st = _ws.CurrentStation;
            st.Name = TxtSubName.Text.Trim();
            st.CodePrefix = TxtSubPrefix.Text.Trim();
            st.Description = TxtSubDesc.Text.Trim();
            LblStationBreadcrumb.Text = $"{_ws.CurrentPlc.ProjectName} > {st.Name}";
            LblStationIsolationBanner.Text =
                $"隔离资源：{TiaFolderLayout.IoDbName(st)} · {TiaFolderLayout.HmiDbName(st)} [DB{TiaFolderLayout.HmiDbNumber(_ws.CurrentPlc, st)}] · 三件套 {TiaFolderLayout.InterlockFcName(st)} / {TiaFolderLayout.HomingFbName(st)} / {TiaFolderLayout.SequenceFbName(st)} · 映射 {TiaFolderLayout.MapInFcName(st)}/Out";
            ScheduleDebouncedTextSync();
        }

        public void BtnAddActuator_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            if (_ws.CurrentStation == null)
            {
                if (_ws.CurrentPlc.SubDevices.Count > 0)
                    _ws.SelectStation(_ws.CurrentPlc.SubDevices[0]);
                else
                    BtnAddSubDevice_Click(sender, e);
            }

            var st = _ws.CurrentStation;
            int nextIdx = st.Actuators.Count + 1;
            string sym = $"Dev_{nextIdx:D2}";
            while (st.Actuators.Any(a => string.Equals(a.SymbolName, sym, StringComparison.OrdinalIgnoreCase)))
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
            _ws.PushUndoSnapshot();
            QuickIoAllocator.ApplyTemplateSlotsToActuator(st, act, _ws.TemplateRepo.GetById("MotorSimple"));
            st.Actuators.Add(act);

            _ws.SelectActuator(st, act);
            BindSelectedNodeToBottomPanel();
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
            TxtActuatorName.Focus();
            TxtActuatorName.SelectAll();
            _ws.ReportStatus($"已在 [{st.Name}] 下新增设备 [{act.Name}]（隔离映射至 {st.IsolatedIoDbName}）");
        }

        private void BtnCloneActuator_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentStation == null || _ws.CurrentActuator == null) return;
            _ws.PushUndoSnapshot();
            var cloned = QuickIoAllocator.CloneActuator(_ws.CurrentStation, _ws.CurrentActuator);
            if (cloned == null) return;

            int idx = _ws.CurrentStation.Actuators.IndexOf(_ws.CurrentActuator);
            if (idx >= 0 && idx < _ws.CurrentStation.Actuators.Count - 1)
                _ws.CurrentStation.Actuators.Insert(idx + 1, cloned);
            else
                _ws.CurrentStation.Actuators.Add(cloned);

            _ws.SelectActuator(_ws.CurrentStation, cloned);
            BindSelectedNodeToBottomPanel();
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
            _ws.ReportStatus($"已零冲突复制设备 [{cloned.Name}]（符号名 {cloned.SymbolName}）");
        }

        private void BtnDeleteActuator_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentStation == null || _ws.CurrentActuator == null) return;
            _ws.PushUndoSnapshot();
            _ws.CurrentStation.Actuators.Remove(_ws.CurrentActuator);
            var next = _ws.CurrentStation.Actuators.FirstOrDefault();
            if (next != null) _ws.SelectActuator(_ws.CurrentStation, next);
            else _ws.SelectStation(_ws.CurrentStation);

            BindSelectedNodeToBottomPanel();
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
        }

        private void TxtActuatorHeader_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentActuator == null) return;
            _ws.CurrentActuator.Name = TxtActuatorName.Text.Trim();
            _ws.CurrentActuator.SymbolName = TxtActuatorSymbol.Text.Trim();
            LblSelectedBreadcrumb.Text = $"{_ws.CurrentPlc.ProjectName} > {_ws.CurrentStation?.Name} > {_ws.CurrentActuator.Name}";
            ScheduleDebouncedTextSync();
        }

        private void CmbProgramType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentActuator == null) return;
            if (!(CmbProgramType.SelectedItem is ProgramTypeOptionVm opt)) return;

            _ws.PushUndoSnapshot();
            var act = _ws.CurrentActuator;
            act.DiPoints.Clear();
            act.DoPoints.Clear();
            act.AiPoints.Clear();
            act.AoPoints.Clear();

            QuickIoAllocator.ApplyTemplateSlotsToActuator(_ws.CurrentStation, act, opt.Template);
            if (opt.Template != null && opt.Template.Id.Equals("MotorVfdModbus", StringComparison.OrdinalIgnoreCase))
                act.UseRs485 = true;

            if (FilterComm.IsChecked == true)
                FilterAll.IsChecked = true;

            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            BindCurrentActuatorToUi();
            _suppressUiEvents = prev;
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
            _ws.ReportStatus(opt.Template != null
                ? $"已切换为 [{opt.Template.Category} / {opt.Template.Name}]"
                : $"已将 [{act.Name}] 设为未绑定纯信号模式");
        }

        private void ChkComm_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentActuator == null) return;
            _ws.CurrentActuator.UseEthernet = ChkEthernet.IsChecked == true;
            _ws.CurrentActuator.UseRs485 = ChkRs485.IsChecked == true;
            UpdateFilterPillCounts();
            _ws.NotifySummaryChanged();
        }

        private void CommParam_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentActuator == null) return;
            var act = _ws.CurrentActuator;
            act.Ethernet.RemoteIp = TxtEthIp.Text.Trim();
            if (int.TryParse(TxtEthPort.Text, out int ep)) act.Ethernet.RemotePort = ep;
            if (int.TryParse(TxtEthAddr.Text, out int ea)) act.Ethernet.DataAddress = ea;
            if (int.TryParse(TxtEthLen.Text, out int el)) act.Ethernet.DataLength = el;
            if (int.TryParse(TxtEthConnId.Text, out int ec)) act.Ethernet.ConnectionId = ec;
            if (int.TryParse(Txt485Slave.Text, out int rs)) act.Rs485.SlaveAddress = rs;
            if (int.TryParse(Txt485Mode.Text, out int rm)) act.Rs485.Mode = rm;
            if (int.TryParse(Txt485Addr.Text, out int ra)) act.Rs485.DataAddress = ra;
            if (int.TryParse(Txt485Len.Text, out int rl)) act.Rs485.DataLength = rl;
        }

        private void BtnExportExcel_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.Solution == null) return;
            foreach (var plc in _ws.Solution.Plcs)
                QuickIoAllocator.NormalizeModuleSignalNames(plc, overwriteAllNames: false);

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "导出整机多 PLC 架构与 IO 点表 (Excel / CSV)",
                FileName = $"{TiaFolderLayout.SafeFolder(_ws.Solution.SolutionName)}_整机架构与IO点表.xlsx",
                Filter = "Excel 工作簿 (*.xlsx)|*.xlsx|UTF-8 CSV 点表 (*.csv)|*.csv"
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            try
            {
                ExcelProjectIoService.ExportSolutionToExcel(_ws.Solution, _ws.TemplateRepo.GetTemplateDictionary(), dlg.FileName);
                _ws.ReportStatus($"已导出整机架构与 IO 点表：{dlg.FileName}");
                if (MessageBox.Show(Window.GetWindow(this),
                    $"整机《架构与 IO 点表》已导出完成（含 50 套标准功能块模板速查 Sheet2，支持填写可选物理地址后导回）！\n\n文件路径:\n{dlg.FileName}\n\n是否立即打开文件所在目录？",
                    "Excel 点表导出成功", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\"");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this), "导出 Excel 点表失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnImportExcel_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "从 Excel / CSV 整机点表导入并重建架构拓扑",
                Filter = "Excel / CSV 点表 (*.xlsx;*.csv)|*.xlsx;*.csv|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            try
            {
                var imported = ExcelProjectIoService.ImportSolutionFromExcelOrCsv(dlg.FileName, _ws.TemplateRepo.GetTemplateDictionary(), out string summary);
                if (_ws.HasActiveProject) _ws.PushUndoSnapshot();
                _ws.LoadSolution(imported, ArchSelectedNodeKind.Actuator, summary);
                MessageBox.Show(Window.GetWindow(this), summary + "\n\n（若表格中填写了物理地址列如 %I0.0 / %Q0.1，导出时将自动生成博途变量表 XML 与编译即用映射代码）", "Excel 导入成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this), "导入 Excel/CSV 点表失败：\n" + ex.Message, "导入提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnQuickIo_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            var win = new QuickIoWindow(_ws.CurrentPlc, _ws.CurrentStation, _ws.CurrentActuator) { Owner = Window.GetWindow(this) };
            win.ShowDialog();
            if (win.HasModified)
            {
                BindSelectedNodeToBottomPanel();
                ScheduleTreeRender();
                _ws.NotifySummaryChanged();
                _ws.ReportStatus("已完成模块隔离信号规范化/批量导入");
            }
        }

        private void BtnValidateFinish_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.Solution == null) return;
            var issues = QuickIoAllocator.ValidateSolution(_ws.Solution);
            if (issues.Count == 0)
            {
                int totalSt = _ws.Solution.Plcs.Sum(p => p.SubDevices.Count);
                int totalAct = _ws.Solution.Plcs.Sum(p => p.SubDevices.Sum(s => s.Actuators.Count));
                MessageBox.Show(Window.GetWindow(this),
                    $"全线多 PLC 架构校验通过！\n\n• PLC 控制器数：{_ws.Solution.Plcs.Count} 台\n• 隔离工位总数：{totalSt} 个\n• 设备总数：{totalAct} 台",
                    "校验通过", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                string msg = string.Join("\n", issues.Take(12).Select(i => $"• [{i.Location}] {i.Message}"));
                MessageBox.Show(Window.GetWindow(this), $"发现 {issues.Count} 项配置问题：\n\n{msg}", "校验报告", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // ==================== PLC 根参数 & 8 大通讯协议事件 ====================

        public void ShowPlcCommSuiteTab()
        {
            TabPlcComm.IsChecked = true;
            PlcRootTab_Checked(this, new RoutedEventArgs());
        }

        private void PlcRootTab_Checked(object sender, RoutedEventArgs e)
        {
            if (PnlPlcBasicParams == null || PnlPlcCommSuite == null) return;
            PnlPlcBasicParams.Visibility = TabPlcBasic.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PnlPlcCommSuite.Visibility = TabPlcComm.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TxtSolutionName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.Solution == null) return;
            _ws.Solution.SolutionName = TxtSolutionName.Text.Trim();
            ScheduleDebouncedTextSync();
        }

        private void TxtProjectName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentPlc == null) return;
            _ws.CurrentPlc.ProjectName = TxtProjectName.Text.Trim();
            RefreshPlcSwitcherPills();
            ScheduleDebouncedTextSync();
        }

        private void CmbCpuOrder_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentPlc == null) return;
            if (CmbCpuOrder.SelectedItem is ComboBoxItem item)
            {
                _ws.CurrentPlc.CpuModel = item.Content?.ToString() ?? "CPU 1214C DC/DC/DC";
                _ws.CurrentPlc.CpuOrderNumber = item.Tag?.ToString() ?? "6ES7 214-1AG40-0XB0/V4.4";
                RefreshPlcSwitcherPills();
                ScheduleTreeRender();
                RefreshPlcRootPreviewIfVisible();
                _ws.NotifySummaryChanged();
            }
        }

        private void CmbTiaVersion_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentPlc == null || CmbTiaVersion.SelectedItem == null) return;
            var ver = (TiaVersion)CmbTiaVersion.SelectedItem;
            _ws.CurrentPlc.TargetTiaVersion = ver;
            _ws.Solution.TargetTiaVersion = ver;
            ScheduleTreeRender();
            _ws.NotifySummaryChanged();
        }

        private void CmbGenMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentPlc == null) return;
            var item = CmbGenMode.SelectedItem as ComboBoxItem;
            string tag = item?.Tag?.ToString() ?? "AllScl";
            if (Enum.TryParse(tag, out CodeGenMode mode))
            {
                _ws.CurrentPlc.GenerationMode = mode;
                _ws.Solution.GenerationMode = mode;
                _ws.NotifySummaryChanged();
            }
        }

        private void TxtOverviewPlcIp_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentPlc == null) return;
            _ws.CurrentPlc.PlcIpAddress = TxtOverviewPlcIp.Text.Trim();
        }

        private void TxtHmiBaseDb_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentPlc == null) return;
            if (int.TryParse(TxtHmiBaseDb.Text.Trim(), out int baseNum) && baseNum >= 1)
            {
                _ws.CurrentPlc.HmiDbBaseNumber = baseNum;
                ScheduleDebouncedTextSync();
            }
        }

        private void TxtRs485PortGlobal_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentPlc == null) return;
            var port = _ws.CurrentPlc.Rs485Ports.FirstOrDefault();
            if (port == null) return;
            if (int.TryParse(TxtHwId485.Text, out int hw)) port.HwIdentifier = hw;
            if (int.TryParse(TxtBaud485.Text, out int baud)) port.BaudRate = baud;
        }

        private void PlcCommSuite_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentPlc == null) return;
            if (_ws.CurrentPlc.CommSuite == null) _ws.CurrentPlc.CommSuite = new PlcCommSuiteConfig();
            var cs = _ws.CurrentPlc.CommSuite;
            cs.EnableModbusRtuMaster = ChkSuiteRtuMaster.IsChecked == true;
            cs.EnableModbusRtuSlave = ChkSuiteRtuSlave.IsChecked == true;
            cs.EnableModbusTcpClient = ChkSuiteTcpClient.IsChecked == true;
            cs.EnableModbusTcpServer = ChkSuiteTcpServer.IsChecked == true;
            cs.EnableS7PutGet = ChkSuiteS7PutGet.IsChecked == true;
            cs.EnableTcpSocket = ChkSuiteTcpSocket.IsChecked == true;
            cs.EnableSerialPtp = ChkSuiteSerialPtp.IsChecked == true;
            cs.EnableProfinetIo = ChkSuiteProfinetIo.IsChecked == true;
            RefreshPlcRootPreviewIfVisible();
        }

        private void PlcCommSuiteParam_Changed(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || _ws?.CurrentPlc == null) return;
            if (_ws.CurrentPlc.CommSuite == null) _ws.CurrentPlc.CommSuite = new PlcCommSuiteConfig();
            var cs = _ws.CurrentPlc.CommSuite;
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
    }
}
