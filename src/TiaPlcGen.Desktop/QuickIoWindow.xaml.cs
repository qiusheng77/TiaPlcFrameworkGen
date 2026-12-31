using System.Windows;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Desktop
{
    public partial class QuickIoWindow : Window
    {
        private readonly PlcProjectConfig _project;
        private readonly SubDeviceConfig _currentSubDevice;
        private readonly ActuatorConfig _currentActuator;
        public bool HasModified { get; private set; }

        public QuickIoWindow(PlcProjectConfig project, SubDeviceConfig currentSubDevice, ActuatorConfig currentActuator)
        {
            InitializeComponent();
            _project = project;
            _currentSubDevice = currentSubDevice;
            _currentActuator = currentActuator;

            LblPlcScopeHint.Text =
                $"当前控制器 [{_project.ProjectName}] 下共 {_project.SubDevices.Count} 个隔离工位模块。" +
                "框架不直接关联物理 %I/%Q 地址，所有信号均定义在各工位独立映射块 DB_IO_StXX 中，由用户在 FC_StXX_MapIn / FC_StXX_MapOut 中自行映射。";

            if (_currentActuator != null && _currentSubDevice != null)
            {
                LblBatchTargetTitle.Text = $"从 Excel 批量粘贴映射信号 → {_currentSubDevice.IsolatedIoDbName} [{_currentActuator.Name}]";
            }
        }

        private void BtnNormalizeEmpty_Click(object sender, RoutedEventArgs e)
        {
            int count = QuickIoAllocator.NormalizeModuleSignalNames(_project, overwriteAllNames: false);
            HasModified = true;
            MessageBox.Show(this, $"已检查并规范补齐当前 PLC 中 {count} 个映射信号字段名与数据类型！", "规范化完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnRenameAll_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this, "确定要按「设备符号名_角色」规则统一重命名当前 PLC 下所有隔离映射信号字段名吗？", "确认统一重命名", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            int count = QuickIoAllocator.NormalizeModuleSignalNames(_project, overwriteAllNames: true);
            HasModified = true;
            MessageBox.Show(this, $"已按统一命名规范整理当前 PLC 共 {count} 个模块隔离信号字段！", "重命名完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnParsePaste_Click(object sender, RoutedEventArgs e)
        {
            if (_currentActuator == null)
            {
                MessageBox.Show(this, "请先在主界面架构树中选中一台设备，再使用批量粘贴追加。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            IoDirection dir = IoDirection.DI;
            if (CmbPasteDirection.SelectedIndex == 1) dir = IoDirection.DO;
            else if (CmbPasteDirection.SelectedIndex == 2) dir = IoDirection.AI;
            else if (CmbPasteDirection.SelectedIndex == 3) dir = IoDirection.AO;

            var parsed = QuickIoAllocator.ParseBatchPasteLines(TxtBatchPaste.Text, dir, _currentActuator.SymbolName);
            if (parsed.Count == 0)
            {
                MessageBox.Show(this, "未解析到有效行，请每行输入：字段名 [Tab或逗号] 中文注释。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            QuickIoAllocator.GetPointListByDirection(_currentActuator, dir).AddRange(parsed);
            QuickIoAllocator.NormalizeModuleSignalNames(_project, overwriteAllNames: false);

            HasModified = true;
            TxtBatchPaste.Clear();
            MessageBox.Show(this, $"已向 [{_currentActuator.Name}] 的隔离映射块追加 {parsed.Count} 个 {dir} 信号！", "批量追加成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
    }
}
