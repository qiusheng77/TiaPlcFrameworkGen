using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;
using TiaPlcGen.Desktop.Services;
using TiaPlcGen.Desktop.State;
using TiaPlcGen.Openness;

namespace TiaPlcGen.Desktop
{
    /// <summary>
    /// 主窗口极简壳层（Shell）：只负责侧边栏导航、文件打开/保存/导出编排与状态栏更新；
    /// 具体业务视图已完全拆分至 Views/ 下的 5 个独立 UserControl，任何开发者或 AI 均可快速定位与维护！
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly WorkspaceController _ws = new WorkspaceController();

        public MainWindow()
        {
            InitializeComponent();
            InitializeShell();
        }

        public static string LocateTemplatesDirectory() => WorkspaceController.LocateTemplatesDirectory();

        private void InitializeShell()
        {
            // 初始化 6 个独立解耦视图（含 v0.4.0 人机面板与中间变量设计台）
            ViewWelcome.Initialize(_ws);
            ViewModeling.Initialize(_ws);
            ViewHmiStudio.Initialize(_ws);
            ViewCodePreview.Initialize(_ws);
            ViewTemplates.Initialize(_ws);
            ViewToolbox.Initialize(_ws);

            ViewWelcome.RequestOpenConfigDialog += () => BtnOpenProject_Click(this, new RoutedEventArgs());
            ViewWelcome.RequestShowTemplateLibrary += () => NavTemplates.IsChecked = true;
            ViewToolbox.OpennessBusyChanged += busy => BtnSidebarCreateTia.IsEnabled = !busy;

            _ws.ProjectSessionChanged += OnProjectSessionChanged;
            _ws.ProjectSummaryChanged += UpdateSidebarSummary;
            _ws.SettingsChanged += UpdateSavedPathIndicator;
            _ws.TemplatesChanged += UpdateTemplateCountBadge;
            _ws.StatusMessage += msg => { if (LblStatusBar != null) LblStatusBar.Text = msg; };

            // 启动默认处于干净无工程的欢迎页（点击「创建工程模板」后才会呈现主工作区）
            UpdateTemplateCountBadge();
            UpdateSavedPathIndicator();
            OnProjectSessionChanged();
        }

        private void OnProjectSessionChanged()
        {
            bool active = _ws.HasActiveProject;
            NavModeling.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            NavHmiStudio.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            NavCodePreview.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            PnlSidebarActiveProject.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

            if (active)
            {
                NavModeling.IsChecked = true;
                UpdateSidebarSummary();
                if (_ws.Solution != null && LblStatusBar != null)
                    LblStatusBar.Text = $"当前工程「{_ws.Solution.SolutionName}」（{_ws.Solution.Plcs.Count} 台 PLC）已就绪 · 点击架构树节点可配置隔离 IO 与通讯协议";
            }
            else
            {
                NavWelcome.IsChecked = true;
                if (LblStatusBar != null)
                    LblStatusBar.Text = "欢迎使用 TIA Studio · 请点击「创建空白工程模板」开始";
            }
        }

        private void MainNav_Checked(object sender, RoutedEventArgs e)
        {
            if (ViewWelcome == null) return;

            ViewWelcome.Visibility = NavWelcome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewModeling.Visibility = NavModeling.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewHmiStudio.Visibility = NavHmiStudio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewCodePreview.Visibility = NavCodePreview.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewTemplates.Visibility = NavTemplates.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ViewToolbox.Visibility = NavToolbox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

            if (NavWelcome.IsChecked == true)
                ViewWelcome.RefreshRecentList();
            else if (NavModeling.IsChecked == true && _ws.HasActiveProject)
                ViewModeling.RenderTreeNow();
            else if (NavHmiStudio.IsChecked == true && _ws.HasActiveProject)
                ViewHmiStudio.RefreshOnActivated();
            else if (NavCodePreview.IsChecked == true)
                ViewCodePreview.RefreshOnActivated();
            else if (NavToolbox.IsChecked == true)
                ViewToolbox.RefreshOnActivated();
        }

        private void UpdateTemplateCountBadge()
        {
            if (LblTemplateCount != null)
                LblTemplateCount.Text = $"模板库 {_ws.TemplateRepo.GetAllTemplates().Count} 套  |  {AppBranding.SupportTag}";
        }

        private void UpdateSidebarSummary()
        {
            if (!_ws.HasActiveProject || _ws.CurrentPlc == null) return;
            var plc = _ws.CurrentPlc;
            string modeShort = plc.GenerationMode == CodeGenMode.AllScl ? "全套 SCL"
                             : plc.GenerationMode == CodeGenMode.HybridSclLad ? "混合 SCL+LAD" : "全套 LAD";

            string dirtyMark = _ws.HasUnsavedChanges ? " *" : string.Empty;
            LblSidebarProjName.Text = _ws.Solution.SolutionName + dirtyMark;
            LblSidebarTargetBadge.Text = $"TIA {plc.TargetTiaVersion} · {modeShort} · {_ws.Solution.Plcs.Count} 台 PLC";
            LblSidebarIoSummary.Text = $"当前: {plc.ProjectName} · {plc.SubDevices.Count}工位 · {plc.SubDevices.Sum(s => s.Actuators.Count)}设备";
            Title = $"{_ws.Solution.SolutionName}{dirtyMark} - {AppBranding.WindowTitle}";
            ViewModeling?.RefreshUndoRedoButtons();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_ws.HasActiveProject) return;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            if (!ctrl) return;

            if (e.Key == Key.S)
            {
                e.Handled = true;
                BtnSaveProject_Click(this, new RoutedEventArgs());
                return;
            }

            // 焦点不在输入框内时，Ctrl+Z / Ctrl+Y 执行全局架构多步撤销与重做
            if (!(Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase))
            {
                if (e.Key == Key.Z && _ws.CanUndo)
                {
                    e.Handled = true;
                    _ws.Undo();
                }
                else if (e.Key == Key.Y && _ws.CanRedo)
                {
                    e.Handled = true;
                    _ws.Redo();
                }
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_ws.HasActiveProject && _ws.HasUnsavedChanges)
            {
                var res = MessageBox.Show(this,
                    $"工程「{_ws.Solution.SolutionName}」尚有未保存的修改，是否在退出前保存？",
                    "未保存更改提醒",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);
                if (res == MessageBoxResult.Cancel)
                {
                    e.Cancel = true;
                    return;
                }
                if (res == MessageBoxResult.Yes)
                {
                    BtnSaveProject_Click(this, new RoutedEventArgs());
                }
            }
        }

        private void UpdateSavedPathIndicator()
        {
            if (LblSidebarSavedPath == null) return;
            string preferred = !string.IsNullOrWhiteSpace(_ws.Settings.LastTiaProjectDir)
                ? _ws.Settings.LastTiaProjectDir
                : (!string.IsNullOrWhiteSpace(_ws.Settings.LastConfigFilePath)
                    ? Path.GetDirectoryName(_ws.Settings.LastConfigFilePath)
                    : string.Empty);

            if (string.IsNullOrWhiteSpace(preferred))
            {
                LblSidebarSavedPath.Text = "输出: 尚未设置目录";
                LblSidebarSavedPath.ToolTip = "点击右侧「改路径」可提前固定并永久记住输出目录";
            }
            else
            {
                string leaf = Path.GetFileName(preferred.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                LblSidebarSavedPath.Text = $"目录: {(string.IsNullOrEmpty(leaf) ? preferred : leaf)}";
                LblSidebarSavedPath.ToolTip =
                    $"博途输出目录: {_ws.Settings.LastTiaProjectDir}\n" +
                    $"配置文件路径: {_ws.Settings.LastConfigFilePath}\n" +
                    $"源码导出目录: {_ws.Settings.LastExportBundleDir}";
            }
        }

        // ==================== 侧边栏全局文件操作（持久化记住路径） ====================

        private void BtnChangeDefaultDir_Click(object sender, RoutedEventArgs e)
        {
            string picked = UserSettingsService.PickFolder("选择并永久记住博途工程 / 源码包默认输出目录", _ws.Settings.LastTiaProjectDir);
            if (string.IsNullOrWhiteSpace(picked)) return;
            _ws.Settings.LastTiaProjectDir = picked;
            if (string.IsNullOrWhiteSpace(_ws.Settings.LastExportBundleDir))
                _ws.Settings.LastExportBundleDir = picked;
            if (string.IsNullOrWhiteSpace(_ws.Settings.LastConfigDir))
                _ws.Settings.LastConfigDir = picked;
            UserSettingsService.Save(_ws.Settings);
            _ws.NotifySettingsChanged();
            _ws.ReportStatus($"已永久记住默认输出目录: {picked}");
        }

        private void BtnOpenProject_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "打开多 PLC / 单 PLC 架构工程配置文件",
                Filter = "PLC 框架配置 (*.json)|*.json|所有文件 (*.*)|*.*"
            };
            if (!string.IsNullOrWhiteSpace(_ws.Settings.LastConfigDir) && Directory.Exists(_ws.Settings.LastConfigDir))
                dlg.InitialDirectory = _ws.Settings.LastConfigDir;

            if (dlg.ShowDialog(this) != true) return;

            if (!_ws.TryLoadSolutionFromFile(dlg.FileName, out string err))
            {
                MessageBox.Show(this, "读取配置文件失败：" + err, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnSaveProject_Click(object sender, RoutedEventArgs e)
        {
            if (!_ws.HasActiveProject) return;
            ViewModeling?.CommitPendingEdits();
            if (!string.IsNullOrWhiteSpace(_ws.Settings.LastConfigFilePath))
            {
                string dir = Path.GetDirectoryName(_ws.Settings.LastConfigFilePath);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    _ws.SaveSolutionToFile(_ws.Settings.LastConfigFilePath);
                    return;
                }
            }
            BtnSaveProjectAs_Click(sender, e);
        }

        private void BtnSaveProjectAs_Click(object sender, RoutedEventArgs e)
        {
            if (!_ws.HasActiveProject) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "另存多 PLC 架构工程配置（自动记住路径）",
                FileName = $"{TiaFolderLayout.SafeFolder(_ws.Solution.SolutionName)}.tiaframework.json",
                Filter = "PLC 框架配置 (*.json)|*.json"
            };
            if (!string.IsNullOrWhiteSpace(_ws.Settings.LastConfigDir) && Directory.Exists(_ws.Settings.LastConfigDir))
                dlg.InitialDirectory = _ws.Settings.LastConfigDir;

            if (dlg.ShowDialog(this) != true) return;
            _ws.SaveSolutionToFile(dlg.FileName);
        }

        private void BtnQuickCreateAndOpenTia_Click(object sender, RoutedEventArgs e)
        {
            if (!_ws.HasActiveProject) return;
            ViewModeling?.CommitPendingEdits();
            if (!TiaEnvironmentDetector.IsCurrentUserInOpennessGroup())
            {
                NavToolbox.IsChecked = true;
                ViewToolbox.SelectOpennessTab();
                if (MessageBox.Show(this,
                    "检测到当前 Windows 账户尚未加入「Siemens TIA Openness」本地安全组。\n\n是否现在弹出管理员授权一键配置组权限与白名单？",
                    "首次使用博途直连需配置 Openness 权限", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    ViewToolbox.BtnAutoSetupOpennessPerm_Click(sender, e);
                }
                return;
            }

            NavToolbox.IsChecked = true;
            ViewToolbox.SelectOpennessTab();
            ViewToolbox.TriggerCreateNewTiaApProject();
        }

        private void BtnSidebarGenerateHmi_Click(object sender, RoutedEventArgs e)
        {
            if (!_ws.HasActiveProject) return;
            ViewModeling?.CommitPendingEdits();
            NavHmiStudio.IsChecked = true;
            ViewHmiStudio.RefreshOnActivated();
            ViewHmiStudio.TriggerGenerateHmiFramework();
        }

        private void BtnExportBundle_Click(object sender, RoutedEventArgs e)
        {
            if (!_ws.HasActiveProject) return;
            ViewModeling?.CommitPendingEdits();
            foreach (var plc in _ws.Solution.Plcs)
                QuickIoAllocator.NormalizeModuleSignalNames(plc, overwriteAllNames: false);

            string targetParent = _ws.Settings.LastExportBundleDir;
            if (string.IsNullOrWhiteSpace(targetParent) || !Directory.Exists(targetParent))
            {
                targetParent = UserSettingsService.PickFolder("选择导出多 PLC 分层源码包的保存目录（自动记住）", _ws.Settings.LastTiaProjectDir);
                if (string.IsNullOrWhiteSpace(targetParent)) return;
                _ws.Settings.LastExportBundleDir = targetParent;
                UserSettingsService.Save(_ws.Settings);
                _ws.NotifySettingsChanged();
            }

            string outDir = Path.Combine(targetParent, $"{TiaFolderLayout.SafeFolder(_ws.Solution.SolutionName)}_{_ws.Solution.TargetTiaVersion}");
            var res = ExportPackageService.ExportSolutionBundle(_ws.Solution, _ws.TemplateRepo.GetTemplateDictionary(), outDir);

            int created = res.PlcBundles.Sum(b => b.DiffSummary.CreatedCount);
            int merged = res.PlcBundles.Sum(b => b.DiffSummary.SmartMergedCount);
            int preserved = res.PlcBundles.Sum(b => b.DiffSummary.TotalPreservedRegions);
            int updated = res.PlcBundles.Sum(b => b.DiffSummary.UpdatedCount);
            int unchanged = res.PlcBundles.Sum(b => b.DiffSummary.UnchangedCount);
            int wtTags = res.PlcBundles.Sum(b => b.WeintekPackage?.TagCount ?? 0);
            int wtAlarms = res.PlcBundles.Sum(b => b.WeintekPackage?.AlarmCount ?? 0);

            string diffLine = $"新增 {created} · 无损合并 {merged}（保留 {preserved} 处用户代码区）· 更新 {updated} · 未变 {unchanged}";
            _ws.ReportStatus($"已导出 {_ws.Solution.Plcs.Count} 台 PLC（{diffLine}）至 {outDir}");

            if (MessageBox.Show(this,
                $"多 PLC 分层工程与威纶通联产包已导出完成！\n\n" +
                $"• Round-Trip 增量统计：{diffLine}\n" +
                $"• 威纶通联产 (04_HMI_Weintek)：{wtTags} 个绝对地址标签 + {wtAlarms} 条精细离散报警\n" +
                $"• 整机架构点表：已同步导出《整机架构与IO点表.xlsx》（支持后续改表导入）\n\n" +
                $"输出路径:\n{outDir}\n\n是否立即打开输出文件夹？",
                "导出成功 (Round-Trip 无损合并)", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                Process.Start("explorer.exe", outDir);
            }
        }

        // ==================== 无头高清截图渲染验收（覆盖欢迎页 + 空白创建 + 8协议 + 分层模板库 + 集中总控代码） ====================

        public void RenderAllViewsToDirectory(string outDir)
        {
            Directory.CreateDirectory(outDir);
            const double w = 1380;
            const double h = 860;

            if (!(Content is FrameworkElement root)) return;

            void CaptureCurrent(string fileName)
            {
                root.Measure(new Size(w, h));
                root.Arrange(new Rect(0, 0, w, h));
                root.UpdateLayout();
                if (NavModeling.IsChecked == true && _ws.HasActiveProject)
                {
                    ViewModeling.RenderTreeNow();
                    root.Measure(new Size(w, h));
                    root.Arrange(new Rect(0, 0, w, h));
                    root.UpdateLayout();
                }

                var rtb = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(root);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(Path.Combine(outDir, fileName)))
                    encoder.Save(fs);
            }

            // 1. 初始干净欢迎页（未创建模板前干干净净）
            CaptureCurrent("01_welcome_clean_start.png");

            // 2. 点击「创建空白工程模板」后进入干净主工作区（PLC_01 -> 空白工位1）
            _ws.LoadSolution(SolutionFactory.CreateBlankTemplate(), ArchSelectedNodeKind.Station);
            CaptureCurrent("02_blank_template_created.png");

            // 2b. 选中具体设备节点：验收两级分类级联选择 + 紧凑 IO 表（含可选物理地址列）+ 右侧单块 LAD 梯形图实时切换
            var demoSol = SolutionFactory.CreateMinimalStarter();
            var demoAct = demoSol.Plcs[0].SubDevices[0].Actuators[0];
            demoAct.BlockLanguage = BlockLanguageMode.Lad;
            if (demoAct.DiPoints.Count >= 2)
            {
                demoAct.DiPoints[0].PhysicalAddress = "%I0.0";
                demoAct.DiPoints[1].PhysicalAddress = "%I0.1";
            }
            if (demoAct.DoPoints.Count >= 2)
            {
                demoAct.DoPoints[0].PhysicalAddress = "%Q0.0";
                demoAct.DoPoints[1].PhysicalAddress = "%Q0.1";
            }
            _ws.LoadSolution(demoSol, ArchSelectedNodeKind.Actuator);
            CaptureCurrent("02b_actuator_compact_lad.png");

            // 3. 载入起步模板并查看 PLC 根节点的 8 大工业通讯协议与分层目录预览（含回原/互锁三件套）
            _ws.LoadSolution(SolutionFactory.CreateMinimalStarter(), ArchSelectedNodeKind.PlcRoot);
            _ws.CurrentPlc.CommSuite.EnableModbusRtuMaster = true;
            _ws.CurrentPlc.CommSuite.EnableModbusTcpServer = true;
            _ws.CurrentPlc.CommSuite.EnableS7PutGet = true;
            _ws.CurrentPlc.CommSuite.EnableTcpSocket = true;
            _ws.CurrentPlc.CommSuite.EnableProfinetIo = true;
            ViewModeling.BindSelectedNodeToBottomPanel();
            ViewModeling.ShowPlcCommSuiteTab();
            CaptureCurrent("03_plc_comm_suite.png");

            // 4. 三栏分层模板库视图（9 大工业分层、50 套标准块含运动控制报文与机器人）
            NavTemplates.IsChecked = true;
            ViewTemplates.SelectCategory("运动控制报文与机器人");
            CaptureCurrent("04_layered_templates.png");

            // 5. 分层代码预览（256位精细报警集中总控 DB100 + 回原/互锁三件套 + 断电保持 DB150）
            NavCodePreview.IsChecked = true;
            ViewCodePreview.RefreshOnActivated("55_CentralCtrl.scl");
            CaptureCurrent("05_central_db_code.png");

            ViewCodePreview.RefreshOnActivated("23b_St01_HomingAndInterlock.scl");
            CaptureCurrent("06_homing_interlock_code.png");

            // 6. 威纶通联产 + C# 高速批量 SDK + 在线联调台
            NavToolbox.IsChecked = true;
            ViewToolbox.SelectOnlineTab();
            ViewToolbox.RefreshOnActivated();
            CaptureCurrent("07_weintek_online_sdk.png");

            // 7. v0.4.0 人机面板实时交互效果仿真（双 PLC 产线演示，深色现代 SCADA / 经典非标工业风 + 中间变量隔离表）
            var hmiDemoSol = SolutionFactory.CreateMultiPlcDemo();
            hmiDemoSol.Plcs[0].HmiFramework.TemplateStyle = HmiTemplateStyle.ClassicNonStandardMultiPage;
            _ws.LoadSolution(hmiDemoSol, ArchSelectedNodeKind.Actuator);
            NavHmiStudio.IsChecked = true;
            ViewHmiStudio.RefreshOnActivated();
            ViewHmiStudio.SelectSubTab(0);
            ViewHmiStudio.SelectPreviewScreen("home");
            CaptureCurrent("08_hmi_panel_preview.png");

            ViewHmiStudio.SelectPreviewScreen("io");
            CaptureCurrent("08b_hmi_io_matrix.png");

            ViewHmiStudio.SelectSubTab(1);
            CaptureCurrent("09_hmi_intermediate_map.png");
        }

        protected override void OnClosed(EventArgs e)
        {
            _ws.Dispose();
            base.OnClosed(e);
        }
    }
}
