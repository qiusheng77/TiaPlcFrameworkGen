using System;
using System.Collections.Generic;
using System.Windows;
using Microsoft.Win32;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Desktop
{
    public partial class ImportTemplateWindow : Window
    {
        private readonly TemplateRepository _repository;
        private readonly string _targetCategory;
        private ParsedExternalBlockInfo _parsedInfo;

        public List<string> MappingChoices { get; } = new List<string>
        {
            "DI",
            "DO",
            "AI",
            "AO",
            "SystemSignal",
            "HmiStruct",
            "Constant",
            "Unconnected"
        };

        public bool TemplateSaved { get; private set; }

        public ImportTemplateWindow(TemplateRepository repository, string targetCategory = null)
        {
            InitializeComponent();
            _repository = repository;
            _targetCategory = string.IsNullOrWhiteSpace(targetCategory) || targetCategory == "全部模板"
                ? "自定义功能块"
                : targetCategory.Trim();
            DataContext = this;
        }

        private void BtnBrowseBlockFile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择博途导出的功能块 (.scl 或 SimaticML .xml)",
                Filter = "博途功能块文件 (*.scl;*.xml)|*.scl;*.xml|SCL 源文件 (*.scl)|*.scl|SimaticML XML (*.xml)|*.xml"
            };

            if (dlg.ShowDialog(this) != true) return;

            try
            {
                _parsedInfo = TemplateRepository.ParseExternalTiaBlockFile(dlg.FileName);
                TxtSourceFile.Text = dlg.FileName;
                TxtFbName.Text = _parsedInfo.FbName;
                TxtTplId.Text = QuickIoAllocator.SanitizeIdentifier(_parsedInfo.FbName.Replace("FB_", ""));
                TxtTplName.Text = $"自定义_{_parsedInfo.FbName}";
                GridParsedPins.ItemsSource = _parsedInfo.Pins;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "解析外部块失败：" + ex.Message, "解析错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnSaveTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (_parsedInfo == null || string.IsNullOrWhiteSpace(TxtTplId.Text) || string.IsNullOrWhiteSpace(TxtFbName.Text))
            {
                MessageBox.Show(this, "请先选择有效的博途块文件并填写模板 ID 与名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var tpl = new ActuatorTemplate
            {
                Id = QuickIoAllocator.SanitizeIdentifier(TxtTplId.Text),
                Name = string.IsNullOrWhiteSpace(TxtTplName.Text) ? TxtFbName.Text : TxtTplName.Text.Trim(),
                Category = _targetCategory,
                IsCommProtocol = string.Equals(_targetCategory, "工业通讯协议", StringComparison.OrdinalIgnoreCase),
                Description = $"从外部文件 {System.IO.Path.GetFileName(_parsedInfo.SourceFilePath)} 导入生成 | {AppBranding.SupportTag}",
                FbName = TxtFbName.Text.Trim(),
                ErrorStatusField = ""
            };

            foreach (var pin in _parsedInfo.Pins)
            {
                string key = string.IsNullOrWhiteSpace(pin.DefaultValueOrRoleName)
                    ? QuickIoAllocator.SanitizeIdentifier(pin.Name)
                    : pin.DefaultValueOrRoleName.Trim();

                switch (pin.SuggestedRoleMapping)
                {
                    case "DI":
                        tpl.DiSlots.Add(new TemplateIoSlot { Role = key, DisplayName = string.IsNullOrEmpty(pin.Comment) ? pin.Name : pin.Comment, Suffix = key, DataType = "Bool" });
                        tpl.PinMappings.Add(new TemplatePinMapping { PinName = pin.Name, Section = pin.Section, DataType = pin.DataType, BindKind = PinBindKind.IoSlot, SourceKey = key });
                        break;
                    case "DO":
                        tpl.DoSlots.Add(new TemplateIoSlot { Role = key, DisplayName = string.IsNullOrEmpty(pin.Comment) ? pin.Name : pin.Comment, Suffix = key, DataType = "Bool" });
                        tpl.PinMappings.Add(new TemplatePinMapping { PinName = pin.Name, Section = pin.Section, DataType = pin.DataType, BindKind = PinBindKind.IoSlot, SourceKey = key });
                        break;
                    case "AI":
                        tpl.AiSlots.Add(new TemplateIoSlot { Role = key, DisplayName = string.IsNullOrEmpty(pin.Comment) ? pin.Name : pin.Comment, Suffix = key, DataType = pin.DataType });
                        tpl.PinMappings.Add(new TemplatePinMapping { PinName = pin.Name, Section = pin.Section, DataType = pin.DataType, BindKind = PinBindKind.IoSlot, SourceKey = key });
                        break;
                    case "AO":
                        tpl.AoSlots.Add(new TemplateIoSlot { Role = key, DisplayName = string.IsNullOrEmpty(pin.Comment) ? pin.Name : pin.Comment, Suffix = key, DataType = pin.DataType });
                        tpl.PinMappings.Add(new TemplatePinMapping { PinName = pin.Name, Section = pin.Section, DataType = pin.DataType, BindKind = PinBindKind.IoSlot, SourceKey = key });
                        break;
                    case "SystemSignal":
                        tpl.PinMappings.Add(new TemplatePinMapping { PinName = pin.Name, Section = pin.Section, DataType = pin.DataType, BindKind = PinBindKind.SystemSignal, SourceKey = key });
                        break;
                    case "HmiStruct":
                        tpl.UdtName = pin.DataType.Trim('"');
                        tpl.PinMappings.Add(new TemplatePinMapping { PinName = pin.Name, Section = pin.Section, DataType = tpl.UdtName, BindKind = PinBindKind.HmiStruct });
                        break;
                    case "Constant":
                        tpl.PinMappings.Add(new TemplatePinMapping { PinName = pin.Name, Section = pin.Section, DataType = pin.DataType, BindKind = PinBindKind.Constant, SourceKey = key });
                        break;
                }
            }

            try
            {
                string savedDir = _parsedInfo.IsLadXml
                    ? _repository.SaveCustomTemplate(tpl, null, null, _parsedInfo.RawContent)
                    : _repository.SaveCustomTemplate(tpl, null, _parsedInfo.RawContent, null);

                TemplateSaved = true;
                MessageBox.Show(this, $"外部模板已成功保存至:\n{savedDir}\n\n现在可以直接在主界面「程序类型」下拉框中选择它了！", "导入成功", MessageBoxButton.OK, MessageBoxImage.Information);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存模板失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
