using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Desktop.State;

namespace TiaPlcGen.Desktop.Views
{
    public partial class TemplateLibraryView : UserControl
    {
        private WorkspaceController _ws;
        private string _selectedCategoryKey = "__ALL__";
        private bool _suppress;

        public TemplateLibraryView()
        {
            InitializeComponent();
        }

        public void Initialize(WorkspaceController workspace)
        {
            _ws = workspace;
            RefreshLibrary();
        }

        public void SelectCategory(string categoryKey)
        {
            _selectedCategoryKey = string.IsNullOrWhiteSpace(categoryKey) ? "__ALL__" : categoryKey;
            RefreshLibrary();
        }

        public void RefreshLibrary()
        {
            if (_ws == null || LstTemplateCategories == null) return;

            var all = _ws.TemplateRepo.GetAllTemplates();
            var cats = _ws.TemplateRepo.GetAllCategories();

            var catItems = new List<TemplateCategoryItemVm>
            {
                new TemplateCategoryItemVm { Key = "__ALL__", DisplayLabel = "全部模板", Count = all.Count, IsAllNode = true }
            };
            foreach (var c in cats)
            {
                int cnt = all.Count(t => string.Equals(t.Category, c, StringComparison.OrdinalIgnoreCase));
                catItems.Add(new TemplateCategoryItemVm { Key = c, DisplayLabel = c, Count = cnt, IsAllNode = false });
            }

            _suppress = true;
            LstTemplateCategories.ItemsSource = catItems;
            var matchCat = catItems.FirstOrDefault(x => string.Equals(x.Key, _selectedCategoryKey, StringComparison.OrdinalIgnoreCase))
                           ?? catItems.First();
            _selectedCategoryKey = matchCat.Key;
            LstTemplateCategories.SelectedItem = matchCat;

            CmbMoveTargetCategory.ItemsSource = cats;
            if (cats.Count > 0 && CmbMoveTargetCategory.SelectedIndex < 0)
                CmbMoveTargetCategory.SelectedIndex = 0;
            _suppress = false;

            BindTemplatesForSelectedCategory();
        }

        private void BindTemplatesForSelectedCategory()
        {
            var all = _ws.TemplateRepo.GetAllTemplates();
            List<ActuatorTemplate> filtered;
            if (_selectedCategoryKey == "__ALL__")
            {
                filtered = all.ToList();
                LblCurrentCategoryTitle.Text = $"全部模板 ({filtered.Count})";
            }
            else
            {
                filtered = all.Where(t => string.Equals(t.Category, _selectedCategoryKey, StringComparison.OrdinalIgnoreCase)).ToList();
                LblCurrentCategoryTitle.Text = $"{_selectedCategoryKey} ({filtered.Count})";
            }

            LstTemplatesInCategory.ItemsSource = filtered;
            if (filtered.Count > 0)
            {
                LstTemplatesInCategory.SelectedIndex = 0;
            }
            else
            {
                LblSelectedTemplateHeader.Text = "当前分层暂无模板";
                LblSelectedTemplateMethods.Text = "可点击右上角「+ 导入博途块」将外部块导入本分层，或从其他分层移入。";
                TxtTemplateDetail.Text = string.Empty;
            }
        }

        private void LstTemplateCategories_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress) return;
            if (LstTemplateCategories.SelectedItem is TemplateCategoryItemVm cat)
            {
                _selectedCategoryKey = cat.Key;
                BindTemplatesForSelectedCategory();
            }
        }

        private void LstTemplatesInCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RenderSelectedTemplateDetail();
        }

        private void TplViewTab_Checked(object sender, RoutedEventArgs e)
        {
            if (TxtTemplateDetail == null) return;
            RenderSelectedTemplateDetail();
        }

        private void RenderSelectedTemplateDetail()
        {
            if (!(LstTemplatesInCategory?.SelectedItem is ActuatorTemplate tpl)) return;

            LblSelectedTemplateHeader.Text = (!string.IsNullOrWhiteSpace(tpl.FbName) && tpl.Name.IndexOf(tpl.FbName, StringComparison.OrdinalIgnoreCase) >= 0)
                ? tpl.Name
                : $"{tpl.Name}   [{tpl.FbName}]";
            LblSelectedTemplateMethods.Text = tpl.SupportedMethods != null && tpl.SupportedMethods.Count > 0
                ? "已封装方法：" + string.Join("  ·  ", tpl.SupportedMethods)
                : (tpl.Description ?? string.Empty);

            CmbMoveTargetCategory.SelectedItem = tpl.Category;

            var targetVer = _ws?.Solution?.TargetTiaVersion ?? TiaVersion.V21;
            if (TabTplLadDiagram?.IsChecked == true)
            {
                TxtTemplateDetail.Text = SimaticMlBlockLadSynthesizer.BuildReadableLadderDiagram(tpl);
                return;
            }
            if (TabTplLadXml?.IsChecked == true)
            {
                TxtTemplateDetail.Text = SimaticMlBlockLadSynthesizer.GetOrSynthesizeBlockLadXml(tpl, targetVer);
                return;
            }
            if (TabTplManifest?.IsChecked == true)
            {
                TxtTemplateDetail.Text = JsonConvert.SerializeObject(tpl, Formatting.Indented);
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"// 所属分层: {tpl.Category} | 类型: {(tpl.IsBuiltIn ? "内置标准模板" : "用户自定义模板")} | 支持 SCL / LAD 双语言生成");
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
            TxtTemplateDetail.Text = sb.ToString();
        }

        private void BtnCopyTemplateDetail_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtTemplateDetail?.Text)) return;
            Clipboard.SetText(TxtTemplateDetail.Text);
            _ws?.ReportStatus("已复制当前模板内容到剪贴板");
        }

        private void BtnAddCategory_Click(object sender, RoutedEventArgs e)
        {
            string name = SimpleInputDialog.Show(Window.GetWindow(this), "新增功能块分层", "请输入新分层名称（如：视觉通讯、机器人、温控模块）：", "");
            if (string.IsNullOrWhiteSpace(name)) return;
            if (_ws.TemplateRepo.AddCategory(name))
            {
                _selectedCategoryKey = name;
                RefreshLibrary();
                _ws.ReportStatus($"已新增模板分层 [{name}]");
            }
            else
            {
                MessageBox.Show(Window.GetWindow(this), $"分层 [{name}] 已存在或名称无效。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnRenameCategory_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedCategoryKey == "__ALL__")
            {
                MessageBox.Show(Window.GetWindow(this), "请先在左侧选中一个具体分层再重命名。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string newName = SimpleInputDialog.Show(Window.GetWindow(this), "重命名分层", $"将分层「{_selectedCategoryKey}」重命名为：", _selectedCategoryKey);
            if (string.IsNullOrWhiteSpace(newName) || newName == _selectedCategoryKey) return;

            if (_ws.TemplateRepo.RenameCategory(_selectedCategoryKey, newName))
            {
                _selectedCategoryKey = newName;
                RefreshLibrary();
                _ws.NotifyTemplatesChanged();
                _ws.ReportStatus($"已重命名分层为 [{newName}]");
            }
            else
            {
                MessageBox.Show(Window.GetWindow(this), $"重命名失败：分层名 [{newName}] 可能已存在。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnDeleteCategory_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedCategoryKey == "__ALL__")
            {
                MessageBox.Show(Window.GetWindow(this), "请选择一个自定义分层进行删除。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(Window.GetWindow(this), $"确定删除分层 [{_selectedCategoryKey}] 吗？\n（该分层下的模板将自动保留并回迁至默认分层）",
                "删除分层", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            if (_ws.TemplateRepo.DeleteCategory(_selectedCategoryKey, out string err))
            {
                _selectedCategoryKey = "__ALL__";
                RefreshLibrary();
                _ws.NotifyTemplatesChanged();
                _ws.ReportStatus("已删除自定义分层");
            }
            else
            {
                MessageBox.Show(Window.GetWindow(this), err, "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void BtnMoveTemplateCategory_Click(object sender, RoutedEventArgs e)
        {
            if (!(LstTemplatesInCategory.SelectedItem is ActuatorTemplate tpl)) return;
            string targetCat = CmbMoveTargetCategory.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(targetCat)) return;

            if (_ws.TemplateRepo.MoveTemplateToCategory(tpl.Id, targetCat))
            {
                RefreshLibrary();
                _ws.NotifyTemplatesChanged();
                _ws.ReportStatus($"已将 [{tpl.Name}] 移入分层 [{targetCat}]");
            }
        }

        private void BtnImportExternalBlock_Click(object sender, RoutedEventArgs e)
        {
            string targetCat = _selectedCategoryKey == "__ALL__" ? null : _selectedCategoryKey;
            var win = new ImportTemplateWindow(_ws.TemplateRepo, targetCat) { Owner = Window.GetWindow(this) };
            win.ShowDialog();
            if (win.TemplateSaved)
            {
                _ws.TemplateRepo.Reload();
                RefreshLibrary();
                _ws.NotifyTemplatesChanged();
            }
        }

        private void BtnReloadTemplates_Click(object sender, RoutedEventArgs e)
        {
            int count = _ws.TemplateRepo.Reload();
            RefreshLibrary();
            _ws.NotifyTemplatesChanged();
            _ws.ReportStatus($"已刷新外部 Templates 目录，共加载 {count} 套模板");
        }

        private void BtnOpenTemplatesFolder_Click(object sender, RoutedEventArgs e)
        {
            Process.Start("explorer.exe", _ws.TemplateRepo.RootTemplatesDir);
        }

        private void BtnDeleteCustomTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (!(LstTemplatesInCategory.SelectedItem is ActuatorTemplate tpl)) return;
            if (tpl.IsBuiltIn)
            {
                MessageBox.Show(Window.GetWindow(this), "内置标准模板建议保留；如需定制可将其复制到 Templates/Custom 目录后修改。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(Window.GetWindow(this), $"确定删除自定义模板 [{tpl.Name}] 吗？", "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _ws.TemplateRepo.DeleteCustomTemplate(tpl.Id);
                RefreshLibrary();
                _ws.NotifyTemplatesChanged();
            }
        }
    }
}
