using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.HmiRuntime
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            try
            {
                if (e.Args != null && e.Args.Length >= 3 &&
                    string.Equals(e.Args[0], "--smoke-test", StringComparison.OrdinalIgnoreCase))
                {
                    int code = RunSmokeTest(e.Args[1], e.Args[2]);
                    Shutdown(code);
                    return;
                }

                if (e.Args != null && e.Args.Length >= 3 &&
                    string.Equals(e.Args[0], "--render-preview", StringComparison.OrdinalIgnoreCase))
                {
                    int code = RunRenderPreview(e.Args[1], e.Args[2]);
                    Shutdown(code);
                    return;
                }

                string projectPath = ResolveProjectJsonPath(e.Args);
                HmiRuntimeProjectModel model = LoadProjectOrDefault(projectPath);
                var win = new RuntimeMainWindow(model, projectPath);
                MainWindow = win;
                win.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"工控人机触屏程序启动失败：\n{ex.Message}", "TIA Studio HMI Runtime", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        private static string ResolveProjectJsonPath(string[] args)
        {
            if (args != null && args.Length > 0 && !args[0].StartsWith("--") && File.Exists(args[0]))
                return Path.GetFullPath(args[0]);

            string defaultLocal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hmi_project.json");
            if (File.Exists(defaultLocal))
                return defaultLocal;

            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择 TIA Studio 生成的人机面板工程清单 (hmi_project.json)",
                Filter = "HMI 工程清单 (*.json)|*.json|所有文件 (*.*)|*.*"
            };
            return dlg.ShowDialog() == true ? dlg.FileName : defaultLocal;
        }

        private static HmiRuntimeProjectModel LoadProjectOrDefault(string jsonPath)
        {
            if (!string.IsNullOrWhiteSpace(jsonPath) && File.Exists(jsonPath))
            {
                string json = File.ReadAllText(jsonPath, Encoding.UTF8);
                var loaded = JsonConvert.DeserializeObject<HmiRuntimeProjectModel>(json);
                if (loaded != null) return loaded;
            }
            return new HmiRuntimeProjectModel();
        }

        private int RunSmokeTest(string jsonPath, string reportPath)
        {
            var sb = new StringBuilder();
            try
            {
                var model = LoadProjectOrDefault(jsonPath);
                var win = new RuntimeMainWindow(model, jsonPath);
                win.Left = -32000;
                win.Top = -32000;
                win.ShowInTaskbar = false;
                win.Show();
                FlushUi();

                string[] screens = { "home", "manual", "cyl", "axis", "io", "alarm", "recipe", "system" };
                foreach (var scr in screens)
                {
                    win.SwitchScreenByKey(scr);
                    FlushUi();
                }

                // 验证离线仿真动作与 10 点位示教、报警日志写入
                bool simOk = win.RunInternalSelfCheck(out string detail);
                win.Close();

                sb.AppendLine($"HmiRuntime Smoke Test: {(simOk ? "PASS" : "FAIL")}");
                sb.AppendLine($"Project: {model.PlcName} | BridgeDB=DB{model.BridgeDbNumber} | Screens={screens.Length}");
                sb.AppendLine(detail);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath)));
                File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));
                return simOk ? 0 : 1;
            }
            catch (Exception ex)
            {
                sb.AppendLine("HmiRuntime Smoke Test: FAIL");
                sb.AppendLine(ex.ToString());
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath)));
                    File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));
                }
                catch { }
                return 1;
            }
        }

        private int RunRenderPreview(string jsonPath, string outDir)
        {
            try
            {
                Directory.CreateDirectory(outDir);
                var model = LoadProjectOrDefault(jsonPath);
                var win = new RuntimeMainWindow(model, jsonPath);
                win.WindowStartupLocation = WindowStartupLocation.Manual;
                win.Left = 60;
                win.Top = 60;
                win.Width = Math.Max(1100, Math.Min(1280, model.WindowWidth + 80));
                win.Height = Math.Max(700, Math.Min(800, model.WindowHeight + 100));
                win.Show();
                FlushUi();

                void Capture(string key, string fileName)
                {
                    win.SwitchScreenByKey(key);
                    FlushUi();
                    var root = win.Content as FrameworkElement;
                    if (root == null) return;
                    int w = Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
                    int h = Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
                    var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(root);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    using (var fs = File.Create(Path.Combine(outDir, fileName)))
                        enc.Save(fs);
                }

                Capture("home", "runtime_01_home.png");
                Capture("cyl", "runtime_02_cyl.png");
                Capture("axis", "runtime_03_axis_teach.png");
                Capture("io", "runtime_04_io_matrix.png");
                Capture("alarm", "runtime_05_alarms.png");

                win.Close();
                return 0;
            }
            catch
            {
                return 1;
            }
        }

        private static void FlushUi()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new DispatcherOperationCallback(f => { ((DispatcherFrame)f).Continue = false; return null; }), frame);
            Dispatcher.PushFrame(frame);
        }
    }
}
