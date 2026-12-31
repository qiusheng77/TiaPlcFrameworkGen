using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json;
using TiaPlcGen.CommBridge;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;
using TiaPlcGen.Desktop.Rendering;
using TiaPlcGen.Desktop.Services;
using TiaPlcGen.Desktop.State;
using TiaPlcGen.Openness;

namespace TiaPlcGen.Desktop.Views
{
    public partial class ToolboxView : UserControl
    {
        private WorkspaceController _ws;
        private bool _suppress;
        private bool _isOpennessBusy;

        public event Action<bool> OpennessBusyChanged;

        public ToolboxView()
        {
            InitializeComponent();
        }

        public void Initialize(WorkspaceController workspace)
        {
            _ws = workspace;
            _ws.SettingsChanged += SyncPathsFromSettings;
            RefreshEnvironmentInfo();
            SyncPathsFromSettings();
        }

        public void SelectOpennessTab() => ToolTabOpenness.IsChecked = true;
        public void SelectDowngradeTab() => ToolTabDowngrade.IsChecked = true;
        public void SelectOnlineTab() => ToolTabOnline.IsChecked = true;

        public void RefreshOnActivated()
        {
            SyncPathsFromSettings();
            if (ToolTabOnline.IsChecked == true)
                RefreshOnlineDebugTable();
        }

        private void SyncPathsFromSettings()
        {
            if (_ws == null) return;
            _suppress = true;
            if (TxtTiaOutputDir != null && TxtTiaOutputDir.Text != (_ws.Settings.LastTiaProjectDir ?? string.Empty))
                TxtTiaOutputDir.Text = _ws.Settings.LastTiaProjectDir ?? string.Empty;
            if (TxtDowngradeSrcDir != null && string.IsNullOrWhiteSpace(TxtDowngradeSrcDir.Text) && !string.IsNullOrWhiteSpace(_ws.Settings.LastDowngradeSrcDir))
                TxtDowngradeSrcDir.Text = _ws.Settings.LastDowngradeSrcDir;
            _suppress = false;
        }

        private void RefreshEnvironmentInfo()
        {
            if (_ws == null) return;
            CmbInstalledPortals.ItemsSource = _ws.InstalledPortals;
            if (_ws.InstalledPortals.Count > 0)
                CmbInstalledPortals.SelectedIndex = 0;

            bool inGroup = TiaEnvironmentDetector.IsCurrentUserInOpennessGroup();
            string portalsStr = _ws.InstalledPortals.Count > 0
                ? string.Join(" / ", _ws.InstalledPortals.Select(p => p.Version.ToString()))
                : "未检测到";
            LblOpennessGroupStatus.Text = $"本机已安装博途: {portalsStr}   |   Openness 组权限状态: {(inGroup ? "✔ 已授权生效" : "⚠ 尚未加入 (请点击右侧按钮一键授权)")}";
        }

        private void ToolSubNav_Checked(object sender, RoutedEventArgs e)
        {
            if (SubPanelOnline == null) return;
            SubPanelOpenness.Visibility = ToolTabOpenness.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SubPanelDowngrade.Visibility = ToolTabDowngrade.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SubPanelOnline.Visibility = ToolTabOnline.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            if (ToolTabOnline.IsChecked == true) RefreshOnlineDebugTable();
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

        private void SetBusy(bool busy)
        {
            _isOpennessBusy = busy;
            BtnCreateTiaAp.IsEnabled = !busy;
            BtnInjectTia.IsEnabled = !busy;
            OpennessBusyChanged?.Invoke(busy);
        }

        private void TxtTiaOutputDir_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppress || _ws == null) return;
            _ws.Settings.LastTiaProjectDir = TxtTiaOutputDir.Text.Trim();
            UserSettingsService.SaveDeferred(_ws.Settings);
            _ws.NotifySettingsChanged();
        }

        private void BtnBrowseTiaOutputDir_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null) return;
            string picked = UserSettingsService.PickFolder("选择博途多 PLC 项目 (.ap) 持久化输出目录", _ws.Settings.LastTiaProjectDir);
            if (string.IsNullOrWhiteSpace(picked)) return;
            _ws.Settings.LastTiaProjectDir = picked;
            UserSettingsService.Save(_ws.Settings);
            _ws.NotifySettingsChanged();
        }

        private void BtnOpenTiaOutputDir_Click(object sender, RoutedEventArgs e)
        {
            string dir = _ws?.Settings.LastTiaProjectDir;
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                Process.Start("explorer.exe", dir);
            else
                MessageBox.Show(Window.GetWindow(this), "尚未设置有效的输出目录，请先点击「选择目录...」。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void BtnAutoSetupOpennessPerm_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null || _ws.InstalledPortals.Count == 0)
            {
                MessageBox.Show(Window.GetWindow(this), "本机未检测到已安装的博途 Openness 环境。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                TiaOpennessDynamicService.RunElevatedOpennessPermissionSetup(exePath, _ws.InstalledPortals);
                AppendOpennessLog("已执行管理员权限配置：当前用户已加入 Siemens TIA Openness 组，免弹窗白名单已写入注册表！");
                MessageBox.Show(Window.GetWindow(this),
                    "权限与免弹窗白名单配置已完成！\n\n重要提示：若账户此前从未加入该组，请注销并重新登录一次 Windows 后生效。",
                    "Openness 授权配置完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppendOpennessLog("权限配置取消或失败: " + ex.Message);
            }
        }

        public async void TriggerCreateNewTiaApProject()
        {
            await RunCreateNewTiaApAsync();
        }

        private async void BtnCreateNewTiaApProject_Click(object sender, RoutedEventArgs e)
        {
            await RunCreateNewTiaApAsync();
        }

        private async Task RunCreateNewTiaApAsync()
        {
            if (_ws == null || !_ws.HasActiveProject)
            {
                MessageBox.Show(Window.GetWindow(this), "请先在开始页点击「创建工程模板」或打开已有配置。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_isOpennessBusy)
            {
                MessageBox.Show(Window.GetWindow(this), "当前正在执行博途项目创建任务，请等待日志显示完成后再操作。", "任务进行中", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!(CmbInstalledPortals.SelectedItem is InstalledTiaPortalInfo portal))
            {
                MessageBox.Show(Window.GetWindow(this), "请先选择本机已安装的博途版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string targetDir = _ws.Settings.LastTiaProjectDir;
            if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
            {
                targetDir = UserSettingsService.PickFolder($"选择新建博途 {portal.Version} 多 PLC 项目 (.ap) 的存放目录（将永久记住）", targetDir);
                if (string.IsNullOrWhiteSpace(targetDir)) return;
                _ws.Settings.LastTiaProjectDir = targetDir;
                UserSettingsService.Save(_ws.Settings);
                _ws.NotifySettingsChanged();
            }

            _ws.Solution.TargetTiaVersion = portal.Version;
            foreach (var plc in _ws.Solution.Plcs)
            {
                QuickIoAllocator.NormalizeModuleSignalNames(plc, overwriteAllNames: false);
                plc.TargetTiaVersion = portal.Version;
            }
            _ws.NotifySummaryChanged();

            var solutionSnapshot = JsonConvert.DeserializeObject<PlcSolutionConfig>(JsonConvert.SerializeObject(_ws.Solution));
            var templatesDict = new Dictionary<string, ActuatorTemplate>(_ws.TemplateRepo.GetTemplateDictionary(), StringComparer.OrdinalIgnoreCase);

            SetBusy(true);
            TxtOpennessLog?.Clear();
            AppendOpennessLog($"开始在 [{targetDir}] 创建博途 {portal.Version} 工程（共 {solutionSnapshot.Plcs.Count} 台 PLC：{string.Join("、", solutionSnapshot.Plcs.Select(p => p.ProjectName))}）...");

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

                MessageBox.Show(Window.GetWindow(this),
                    $"博途原生多 PLC 分层工程（共 {solutionSnapshot.Plcs.Count} 台控制器）已创建、分层导入、编译并在博途中打开！\n\n项目路径:\n{apPath}",
                    "博途工程创建成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppendOpennessLog("创建博途工程失败: " + ex.Message);
                MessageBox.Show(Window.GetWindow(this), ex.Message, "博途 Openness 提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void BtnInjectToTia_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null || !_ws.HasActiveProject || _isOpennessBusy) return;
            if (!(CmbInstalledPortals.SelectedItem is InstalledTiaPortalInfo portal)) return;

            foreach (var plc in _ws.Solution.Plcs)
            {
                QuickIoAllocator.NormalizeModuleSignalNames(plc, overwriteAllNames: false);
                plc.TargetTiaVersion = portal.Version;
            }
            _ws.Solution.TargetTiaVersion = portal.Version;
            _ws.NotifySummaryChanged();

            var solutionSnapshot = JsonConvert.DeserializeObject<PlcSolutionConfig>(JsonConvert.SerializeObject(_ws.Solution));
            var templatesDict = new Dictionary<string, ActuatorTemplate>(_ws.TemplateRepo.GetTemplateDictionary(), StringComparer.OrdinalIgnoreCase);

            SetBusy(true);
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

                MessageBox.Show(Window.GetWindow(this), $"已将全部 {solutionSnapshot.Plcs.Count} 台 PLC 同步写入当前已打开的博途工程并编译保存！", "同步写入成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppendOpennessLog("写入失败: " + ex.Message);
                MessageBox.Show(Window.GetWindow(this), ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void BtnExportFromRunningTia_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null || !(CmbInstalledPortals.SelectedItem is InstalledTiaPortalInfo portal)) return;
            string picked = UserSettingsService.PickFolder("选择从运行中的博途批量导出程序块 XML 的保存目录", _ws.Settings.LastDowngradeSrcDir);
            if (string.IsNullOrWhiteSpace(picked)) return;

            try
            {
                var svc = new TiaOpennessDynamicService();
                svc.BindPortalVersion(portal);
                var logs = svc.ExportAllBlocksFromRunningTia(picked, _ws.CurrentPlc?.ProjectName);
                foreach (var l in logs) AppendOpennessLog(l);
                TxtDowngradeSrcDir.Text = picked;
                _ws.Settings.LastDowngradeSrcDir = picked;
                UserSettingsService.Save(_ws.Settings);
            }
            catch (Exception ex)
            {
                AppendOpennessLog("导出失败: " + ex.Message);
                MessageBox.Show(Window.GetWindow(this), "导出失败：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnBrowseDowngradeSrc_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null) return;
            string picked = UserSettingsService.PickFolder("选择高版本博途导出的 SimaticML XML 目录", _ws.Settings.LastDowngradeSrcDir);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                TxtDowngradeSrcDir.Text = picked;
                _ws.Settings.LastDowngradeSrcDir = picked;
                UserSettingsService.Save(_ws.Settings);
            }
        }

        private void BtnRunDowngrade_Click(object sender, RoutedEventArgs e)
        {
            string srcDir = TxtDowngradeSrcDir.Text.Trim();
            if (string.IsNullOrEmpty(srcDir) || !Directory.Exists(srcDir))
            {
                MessageBox.Show(Window.GetWindow(this), "请先选择有效的高版本 XML 源目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string targetStr = (CmbDowngradeTargetVer.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "V17";
            if (!Enum.TryParse(targetStr, out TiaVersion targetVer)) targetVer = TiaVersion.V17;

            string outDir = srcDir.TrimEnd(Path.DirectorySeparatorChar) + "_Downgraded_" + targetVer;
            try
            {
                var report = SimaticMlDowngrader.DowngradeDirectory(srcDir, outDir, targetVer);
                AppendDowngradeLog($"=== 跨版本降级至 {targetVer} 完成：处理 {report.ProcessedFiles} 个文件，转换 {report.ModifiedNodesCount} 处节点 ===");
                foreach (var l in report.Logs.Take(40)) AppendDowngradeLog(l);
                if (MessageBox.Show(Window.GetWindow(this), $"已完成向 TIA Portal {targetVer} 的批量降版本转换！\n是否打开输出目录？", "降版本完成", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                    Process.Start("explorer.exe", outDir);
            }
            catch (Exception ex)
            {
                AppendDowngradeLog("降版本异常: " + ex.Message);
                MessageBox.Show(Window.GetWindow(this), "降版本转换出错：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==================== HslCommunication S7-1200 在线联调 ====================

        private void CmbOnlinePlc_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress || _ws == null) return;
            if (CmbOnlinePlc.SelectedItem is PlcProjectConfig selected && selected != _ws.CurrentPlc)
            {
                _ws.SwitchActivePlc(selected);
                RefreshOnlineDebugTable();
            }
        }

        public void RefreshOnlineDebugTable()
        {
            if (_ws == null || !_ws.HasActiveProject)
            {
                GridOnlineActuators.ItemsSource = null;
                return;
            }
            _suppress = true;
            CmbOnlinePlc.ItemsSource = null;
            CmbOnlinePlc.ItemsSource = _ws.Solution.Plcs;
            CmbOnlinePlc.SelectedItem = _ws.CurrentPlc;
            TxtPlcIp.Text = _ws.CurrentPlc.PlcIpAddress;
            _suppress = false;

            var offsets = S7DbOffsetCalculator.CalculateHmiDbOffsets(_ws.CurrentPlc, _ws.TemplateRepo.GetTemplateDictionary());
            GridOnlineActuators.ItemsSource = _ws.OnlineService.ReadAllActuatorStates(offsets);
        }

        private void BtnConnectPlc_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            string ip = TxtPlcIp.Text.Trim();
            _ws.CurrentPlc.PlcIpAddress = ip;
            var res = _ws.OnlineService.ConnectS1200(ip);
            if (res.IsSuccess)
            {
                LblPlcConnState.Text = $"● 已连接 ({ip})";
                LblPlcConnState.Foreground = UiBrushes.GreenSuccess;
                RefreshOnlineDebugTable();
            }
            else
            {
                LblPlcConnState.Text = "● 连接失败";
                LblPlcConnState.Foreground = UiBrushes.DangerRed;
                MessageBox.Show(Window.GetWindow(this), $"连接 S7-1200 ({ip}) 失败：\n{res.Message}", "连接提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnDisconnectPlc_Click(object sender, RoutedEventArgs e)
        {
            _ws?.OnlineService.Disconnect();
            LblPlcConnState.Text = "● 已断开";
            LblPlcConnState.Foreground = UiBrushes.TextMuted;
            RefreshOnlineDebugTable();
        }

        private void BtnRefreshLiveState_Click(object sender, RoutedEventArgs e) => RefreshOnlineDebugTable();

        private void BtnOnlineWork_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is ActuatorLiveState st)) return;
            var res = _ws.OnlineService.WriteBitCommand(st.AddressInfo.HslCmdManualWorkAddr, true);
            if (!res.IsSuccess)
                MessageBox.Show(Window.GetWindow(this), $"写入 [{st.AddressInfo.HslCmdManualWorkAddr}] 失败: {res.Message}", "在线点动提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                RefreshOnlineDebugTable();
        }

        private void BtnOnlineHome_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is ActuatorLiveState st)) return;
            var res = _ws.OnlineService.WriteBitCommand(st.AddressInfo.HslCmdManualHomeAddr, true);
            if (!res.IsSuccess)
                MessageBox.Show(Window.GetWindow(this), $"写入 [{st.AddressInfo.HslCmdManualHomeAddr}] 失败: {res.Message}", "在线点动提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                RefreshOnlineDebugTable();
        }

        private void BtnExportWeintek_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            string baseDir = UserSettingsService.PickFolder($"选择 [{_ws.CurrentPlc.ProjectName}] 威纶通 EasyBuilder Pro 联产包输出目录", _ws.Settings.LastExportBundleDir);
            if (string.IsNullOrWhiteSpace(baseDir)) return;

            try
            {
                string outDir = Path.Combine(baseDir, $"Weintek_{TiaFolderLayout.SafeFolder(_ws.CurrentPlc.ProjectName)}");
                var wt = WeintekHmiExporter.ExportWeintekPackage(_ws.CurrentPlc, _ws.TemplateRepo.GetTemplateDictionary(), outDir);
                _ws.ReportStatus($"已导出威纶通联产包（{wt.TagCount} 个标签 / {wt.AlarmCount} 条精细报警）至 {outDir}");
                if (MessageBox.Show(Window.GetWindow(this),
                    $"威纶通 EasyBuilder Pro 联产包已导出完成！\n\n" +
                    $"• 地址标签库 CSV：{wt.TagCount} 个绝对地址标签（含 DB100 总控 + DB150 配方 + 各工位 DB_HMI_StXX）\n" +
                    $"• 精细事件报警表：{wt.AlarmCount} 条中文离散报警（.xlsx + .csv）\n\n" +
                    $"输出目录:\n{outDir}\n\n是否立即打开输出文件夹？",
                    "威纶通联产导出成功", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    Process.Start("explorer.exe", outDir);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this), "导出威纶通联产包失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnExportCSharpSdk_Click(object sender, RoutedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = $"导出 [{_ws.CurrentPlc.ProjectName}] 的企业级 HslCommunication C# 高速批量通讯 SDK",
                FileName = $"{QuickIoAllocator.SanitizeIdentifier(_ws.CurrentPlc.ProjectName)}_Client.Generated.cs",
                Filter = "C# 源代码 (*.cs)|*.cs"
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            var templates = _ws.TemplateRepo.GetTemplateDictionary();
            var offsets = S7DbOffsetCalculator.CalculateHmiDbOffsets(_ws.CurrentPlc, templates);
            var alarms = AlarmCatalogService.BuildAlarmCatalog(_ws.CurrentPlc, templates);
            string code = CSharpSdkCodeGenerator.GenerateS1200HslClientCode(_ws.CurrentPlc, offsets, templates);
            File.WriteAllText(dlg.FileName, code, new UTF8Encoding(false));
            MessageBox.Show(Window.GetWindow(this),
                $"已导出企业级 C# 高速批量通讯 SDK（整块 DB 单次读取 PollAllOnce + {alarms.Count} 条 256 位精细报警边沿事件 + DB150 配方读写）至：\n{dlg.FileName}",
                "C# 高速 SDK 导出成功", MessageBoxButton.OK, MessageBoxImage.Information);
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
    }
}
