using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Desktop.State;

namespace TiaPlcGen.Desktop.Views
{
    public partial class CodePreviewView : UserControl
    {
        private WorkspaceController _ws;
        private bool _suppress;

        public CodePreviewView()
        {
            InitializeComponent();
        }

        public void Initialize(WorkspaceController workspace)
        {
            _ws = workspace;
        }

        /// <summary>仅当切换到代码预览页时按需生成，彻底避免在编辑拓扑时白白做字符串拼接！</summary>
        public void RefreshOnActivated(string preferFileName = null)
        {
            if (_ws == null || !_ws.HasActiveProject)
            {
                LstPreviewFiles.ItemsSource = null;
                TxtCodePreview.Text = "请先在开始页「创建工程模板」或打开配置。";
                LblPreviewFilePath.Text = "尚未加载工程";
                return;
            }

            _suppress = true;
            CmbPreviewPlc.ItemsSource = null;
            CmbPreviewPlc.ItemsSource = _ws.Solution.Plcs;
            CmbPreviewPlc.SelectedItem = _ws.CurrentPlc;
            _suppress = false;

            var list = ExportPackageService.BuildPreviewFilesForPlc(_ws.CurrentPlc, _ws.TemplateRepo.GetTemplateDictionary());
            LstPreviewFiles.ItemsSource = list;
            if (list.Count > 0)
            {
                var match = !string.IsNullOrWhiteSpace(preferFileName)
                    ? list.FirstOrDefault(f => f.FileName == preferFileName)
                    : null;
                LstPreviewFiles.SelectedItem = match ?? list[0];
            }
        }

        private void CmbPreviewPlc_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress || _ws == null) return;
            if (CmbPreviewPlc.SelectedItem is PlcProjectConfig selected && selected != _ws.CurrentPlc)
            {
                _ws.SwitchActivePlc(selected);
                RefreshOnActivated();
            }
        }

        private void BtnRefreshPreview_Click(object sender, RoutedEventArgs e) => RefreshOnActivated();

        private void LstPreviewFiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_ws?.CurrentPlc == null) return;
            if (LstPreviewFiles.SelectedItem is GeneratedCodeFile file)
            {
                LblPreviewFilePath.Text = $"[{_ws.CurrentPlc.ProjectName}]  博途目录: {file.DisplayGroup}  |  文件: {file.FileName}  [TIA {_ws.CurrentPlc.TargetTiaVersion} · {_ws.CurrentPlc.GenerationMode}]";
                TxtCodePreview.Text = file.Content;
            }
        }

        private void BtnCopyPreviewCode_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(TxtCodePreview.Text))
            {
                Clipboard.SetText(TxtCodePreview.Text);
                _ws?.ReportStatus("已复制当前代码到剪贴板");
            }
        }
    }
}
