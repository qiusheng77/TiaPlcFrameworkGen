using System.Collections.Generic;
using System.IO;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Hmi
{
    /// <summary>
    /// 独立可运行的 C# WPF 工控机触屏 HMI 源码生成器（基于 HslCommunication 读写 DB_HMI_Bridge [DB300] + DB100 + DB150）
    /// 工程师可直接将生成文件拖入任意 .NET Framework 4.8 WPF 工程编译为真工控机触摸屏程序！
    /// </summary>
    public static class WpfHmiRuntimeCodeGenerator
    {
        public static void ExportWpfHmiSource(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates,
            string outputDir)
        {
            Directory.CreateDirectory(outputDir);
            var cfg = project.HmiFramework ?? new HmiFrameworkConfig();
            var map = HmiIntermediateMapService.BuildIntermediateMap(project, templates);
            HmiFrameworkConfig.GetResolutionPixels(cfg.Resolution, out int w, out int h);
            string cls = QuickIoAllocator.SanitizeIdentifier(project.ProjectName) + "_HmiWindow";
            bool dark = cfg.TemplateStyle == HmiTemplateStyle.DarkModernScada;

            // 1. GeneratedHmiWindow.xaml
            var xaml = new StringBuilder();
            xaml.AppendLine($"<Window x:Class=\"GeneratedWpfHmi.{cls}\"");
            xaml.AppendLine("        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
            xaml.AppendLine("        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"");
            xaml.AppendLine($"        Title=\"{project.ProjectName} 工控机触屏 HMI ({AppBranding.SupportTag})\"");
            xaml.AppendLine($"        Width=\"{w}\" Height=\"{h}\" Background=\"{(dark ? "#0F172A" : "#F1F5F9")}\" WindowStartupLocation=\"CenterScreen\">");
            xaml.AppendLine("    <Grid>");
            xaml.AppendLine("        <Grid.RowDefinitions><RowDefinition Height=\"54\"/><RowDefinition Height=\"*\"/><RowDefinition Height=\"46\"/></Grid.RowDefinitions>");
            xaml.AppendLine("        <Border Grid.Row=\"0\" Background=\"#1E3A8A\" Padding=\"16,0\">");
            xaml.AppendLine("            <DockPanel>");
            xaml.AppendLine($"                <TextBlock Text=\"{project.ProjectName} · DB{map.BridgeDbNumber} 中间变量工控触屏\" Foreground=\"White\" FontSize=\"18\" FontWeight=\"Bold\" VerticalAlignment=\"Center\"/>");
            xaml.AppendLine("                <StackPanel DockPanel.Dock=\"Right\" Orientation=\"Horizontal\" VerticalAlignment=\"Center\">");
            xaml.AppendLine("                    <TextBlock x:Name=\"LblConn\" Text=\"● 未连接\" Foreground=\"#FDE68A\" VerticalAlignment=\"Center\" Margin=\"0,0,12,0\"/>");
            xaml.AppendLine("                    <Button Content=\"连接 PLC\" Padding=\"12,5\" Click=\"BtnConnect_Click\"/>");
            xaml.AppendLine("                </StackPanel>");
            xaml.AppendLine("            </DockPanel>");
            xaml.AppendLine("        </Border>");
            xaml.AppendLine("        <TabControl Grid.Row=\"1\" Margin=\"12\">");
            xaml.AppendLine("            <TabItem Header=\"运行主页\">");
            xaml.AppendLine("                <StackPanel Margin=\"14\" Orientation=\"Horizontal\" VerticalAlignment=\"Top\">");
            xaml.AppendLine("                    <Button Content=\"自动模式\" Width=\"100\" Height=\"40\" Margin=\"0,0,8,0\" Click=\"BtnAuto_Click\"/>");
            xaml.AppendLine("                    <Button Content=\"手动模式\" Width=\"100\" Height=\"40\" Margin=\"0,0,8,0\" Click=\"BtnManual_Click\"/>");
            xaml.AppendLine("                    <Button Content=\"集中启动\" Width=\"100\" Height=\"40\" Margin=\"0,0,8,0\" Click=\"BtnStart_Click\"/>");
            xaml.AppendLine("                    <Button Content=\"集中停止\" Width=\"100\" Height=\"40\" Margin=\"0,0,8,0\" Click=\"BtnStop_Click\"/>");
            xaml.AppendLine("                    <Button Content=\"一键回原\" Width=\"100\" Height=\"40\" Margin=\"0,0,8,0\" Click=\"BtnHome_Click\"/>");
            xaml.AppendLine("                    <Button Content=\"报警复位\" Width=\"100\" Height=\"40\" Click=\"BtnReset_Click\"/>");
            xaml.AppendLine("                </StackPanel>");
            xaml.AppendLine("            </TabItem>");
            xaml.AppendLine("            <TabItem Header=\"中间变量监控 (DB300)\">");
            xaml.AppendLine("                <DataGrid x:Name=\"GridBridgeTags\" AutoGenerateColumns=\"True\" IsReadOnly=\"True\" Margin=\"8\"/>");
            xaml.AppendLine("            </TabItem>");
            xaml.AppendLine("        </TabControl>");
            xaml.AppendLine("        <Border Grid.Row=\"2\" Background=\"#1E293B\" Padding=\"16,0\">");
            xaml.AppendLine($"            <TextBlock Text=\"隔离架构：HMI 仅读写 DB_HMI_Bridge [DB{map.BridgeDbNumber}] / DB{map.CentralDbNumber} / DB{map.RetainDbNumber} | {AppBranding.SupportTag}\" Foreground=\"#CBD5E1\" VerticalAlignment=\"Center\" FontSize=\"12\"/>");
            xaml.AppendLine("        </Border>");
            xaml.AppendLine("    </Grid>");
            xaml.AppendLine("</Window>");
            File.WriteAllText(Path.Combine(outputDir, $"{cls}.xaml"), xaml.ToString(), new UTF8Encoding(false));

            // 2. GeneratedHmiWindow.xaml.cs
            var cs = new StringBuilder();
            cs.AppendLine($"// 自动生成的 C# WPF 工控机触屏 HMI ({project.ProjectName}) | {AppBranding.SupportTag}");
            cs.AppendLine("using System;");
            cs.AppendLine("using System.Collections.Generic;");
            cs.AppendLine("using System.Windows;");
            cs.AppendLine("using System.Windows.Threading;");
            cs.AppendLine("using HslCommunication.Profinet.Siemens;");
            cs.AppendLine();
            cs.AppendLine("namespace GeneratedWpfHmi");
            cs.AppendLine("{");
            cs.AppendLine($"    public partial class {cls} : Window");
            cs.AppendLine("    {");
            cs.AppendLine($"        private readonly SiemensS7Net _plc = new SiemensS7Net(SiemensPLCS.S1200, \"{project.PlcIpAddress}\") {{ Rack = 0, Slot = 1 }};");
            cs.AppendLine("        private readonly DispatcherTimer _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };");
            cs.AppendLine();
            cs.AppendLine($"        public {cls}()");
            cs.AppendLine("        {");
            cs.AppendLine("            InitializeComponent();");
            cs.AppendLine("            _pollTimer.Tick += (s, e) => PollBridgeOnce();");
            cs.AppendLine("        }");
            cs.AppendLine();
            cs.AppendLine("        private void BtnConnect_Click(object sender, RoutedEventArgs e)");
            cs.AppendLine("        {");
            cs.AppendLine("            var res = _plc.ConnectServer();");
            cs.AppendLine("            LblConn.Text = res.IsSuccess ? \"● 已连接 S7-1200\" : \"● 连接失败: \" + res.Message;");
            cs.AppendLine("            if (res.IsSuccess) _pollTimer.Start();");
            cs.AppendLine("        }");
            cs.AppendLine();
            cs.AppendLine("        private void PollBridgeOnce()");
            cs.AppendLine("        {");
            cs.AppendLine($"            var r = _plc.Read(\"DB{map.BridgeDbNumber}.0\", 128); // 单次批量读取 Sys(64B) + DI(32B) + DO(32B)");
            cs.AppendLine("            if (!r.IsSuccess) return;");
            cs.AppendLine("            byte[] b = r.Content;");
            cs.AppendLine("            var rows = new List<object>");
            cs.AppendLine("            {");
            cs.AppendLine($"                new {{ 地址 = \"DB{map.BridgeDbNumber}.DBX1.0\", 名称 = \"自动模式\", 值 = ((b[1] & 1) != 0) }},");
            cs.AppendLine($"                new {{ 地址 = \"DB{map.BridgeDbNumber}.DBX1.3\", 名称 = \"全线已回原\", 值 = ((b[1] & 8) != 0) }},");
            cs.AppendLine($"                new {{ 地址 = \"DB{map.BridgeDbNumber}.DBX1.4\", 名称 = \"综合报警\", 值 = ((b[1] & 16) != 0) }},");
            cs.AppendLine($"                new {{ 地址 = \"DB{map.BridgeDbNumber}.DBW2\", 名称 = \"报警总数\", 值 = _plc.ByteTransform.TransInt16(b, 2) }}");
            cs.AppendLine("            };");
            cs.AppendLine("            GridBridgeTags.ItemsSource = rows;");
            cs.AppendLine("        }");
            cs.AppendLine();
            cs.AppendLine($"        private void BtnAuto_Click(object s, RoutedEventArgs e) => _plc.Write(\"DB{map.BridgeDbNumber}.0.0\", true);");
            cs.AppendLine($"        private void BtnManual_Click(object s, RoutedEventArgs e) => _plc.Write(\"DB{map.BridgeDbNumber}.0.1\", true);");
            cs.AppendLine($"        private void BtnStart_Click(object s, RoutedEventArgs e) => _plc.Write(\"DB{map.BridgeDbNumber}.0.2\", true);");
            cs.AppendLine($"        private void BtnStop_Click(object s, RoutedEventArgs e) => _plc.Write(\"DB{map.BridgeDbNumber}.0.3\", true);");
            cs.AppendLine($"        private void BtnHome_Click(object s, RoutedEventArgs e) => _plc.Write(\"DB{map.BridgeDbNumber}.0.6\", true);");
            cs.AppendLine($"        private void BtnReset_Click(object s, RoutedEventArgs e) => _plc.Write(\"DB{map.BridgeDbNumber}.0.5\", true);");
            cs.AppendLine("    }");
            cs.AppendLine("}");
            File.WriteAllText(Path.Combine(outputDir, $"{cls}.xaml.cs"), cs.ToString(), new UTF8Encoding(false));

            // 3. 部署说明
            string readme = $"# {project.ProjectName} - C# WPF 工控机触屏 HMI 部署说明\r\n\r\n" +
                            $"> {AppBranding.ProductName} {AppBranding.Version} | {AppBranding.SupportTag}\r\n\r\n" +
                            $"1. 新建 .NET Framework 4.8 WPF 项目，引用 `HslCommunication.dll`；\r\n" +
                            $"2. 加入 `{cls}.xaml` 与 `{cls}.xaml.cs`，并将 `App.xaml` 的 `StartupUri` 设为 `{cls}.xaml`；\r\n" +
                            $"3. 本窗口仅通过单次批量读取 `DB_HMI_Bridge [DB{map.BridgeDbNumber}]` 进行高速状态刷新，零物理 IO 直连！\r\n";
            File.WriteAllText(Path.Combine(outputDir, "README_WPF工控机触屏部署指南.md"), readme, new UTF8Encoding(false));
        }
    }
}
