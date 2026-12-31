using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TiaPlcGen.Core.Services;
using TiaPlcGen.Desktop.State;

namespace TiaPlcGen.Desktop.Views
{
    public partial class WelcomeView : UserControl
    {
        private WorkspaceController _ws;

        public event Action RequestOpenConfigDialog;
        public event Action RequestShowTemplateLibrary;

        public WelcomeView()
        {
            InitializeComponent();
        }

        public void Initialize(WorkspaceController workspace)
        {
            _ws = workspace;
            _ws.SettingsChanged += RefreshRecentList;
            _ws.TemplatesChanged += RefreshTemplateCountLabel;
            RefreshRecentList();
            RefreshTemplateCountLabel();
        }

        private void RefreshTemplateCountLabel()
        {
            if (_ws == null || LblWelcomeTplCount == null) return;
            LblWelcomeTplCount.Text = $"浏览分层模板库 ({_ws.TemplateRepo.GetAllTemplates().Count}套)";
        }

        public void RefreshRecentList()
        {
            if (_ws == null || PnlRecentProjects == null) return;
            var existing = (_ws.Settings.RecentProjectFiles ?? new System.Collections.Generic.List<string>())
                .Where(File.Exists)
                .Take(4)
                .ToList();

            PnlRecentProjects.Visibility = existing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ItemsRecentProjects.ItemsSource = existing;
        }

        private void BtnCreateBlankTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null) return;
            var sol = SolutionFactory.CreateBlankTemplate();
            _ws.LoadSolution(sol, ArchSelectedNodeKind.Station, "已创建空白工程模板（PLC_01 / 工位1），请点击「+ 新增设备」自由构建架构");
        }

        private void BtnCreateStarterTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null) return;
            var sol = SolutionFactory.CreateMinimalStarter();
            _ws.LoadSolution(sol, ArchSelectedNodeKind.Actuator, "已创建单设备快速起步模板（PLC_01 / 工位1 / 示例气缸）");
        }

        private void BtnLoadMultiPlcDemo_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null) return;
            var sol = SolutionFactory.CreateMultiPlcDemo();
            _ws.LoadSolution(sol, ArchSelectedNodeKind.Actuator, "已载入双 PLC 产线演示方案（2 台 PLC、3 个隔离工位、7 台设备）");
        }

        private void BtnOpenExisting_Click(object sender, RoutedEventArgs e) => RequestOpenConfigDialog?.Invoke();
        private void BtnOpenTemplateLibrary_Click(object sender, RoutedEventArgs e) => RequestShowTemplateLibrary?.Invoke();

        private void BtnOpenRecentItem_Click(object sender, RoutedEventArgs e)
        {
            if (_ws == null) return;
            string path = (sender as FrameworkElement)?.Tag as string;
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!_ws.TryLoadSolutionFromFile(path, out string err))
            {
                MessageBox.Show(Window.GetWindow(this), "打开工程失败：" + err, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
