using System;
using System.Linq;
using System.Windows;

namespace TiaPlcGen.Desktop
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // 支持无头渲染界面视觉走查截图: TiaPlcGen.Desktop.exe --render-ui <outDir>
            if (e.Args != null && e.Args.Length >= 2 && string.Equals(e.Args[0], "--render-ui", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var previewWin = new MainWindow();
                    previewWin.RenderAllViewsToDirectory(e.Args[1]);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    System.IO.Directory.CreateDirectory(e.Args[1]);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(e.Args[1], "render_error.txt"), ex.ToString());
                    Shutdown(1);
                }
                return;
            }

            // 支持本机真实 TIA Portal V21 无头编译零报错验证: TiaPlcGen.Desktop.exe --verify-tia-compile [outReportPath]
            if (e.Args != null && e.Args.Any(a => string.Equals(a, "--verify-tia-compile", StringComparison.OrdinalIgnoreCase)))
            {
                string reportPath = e.Args.Length > 1 ? e.Args[1] : null;
                int code = SelfTestRunner.RunHeadlessTiaCompileVerification(reportPath);
                Shutdown(code);
                return;
            }

            // 支持命令行自动化无头自测模式: TiaPlcGen.Desktop.exe --self-test [outReportPath]
            if (e.Args != null && e.Args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)))
            {
                string reportPath = e.Args.Length > 1 ? e.Args[1] : null;
                int code = SelfTestRunner.RunAllTests(reportPath);
                Shutdown(code);
                return;
            }

            var win = new MainWindow();
            MainWindow = win;
            win.Show();
        }
    }
}
