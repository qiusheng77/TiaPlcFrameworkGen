using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace TiaPlcGen.Desktop.Services
{
    /// <summary>
    /// 持久化用户路径与偏好设置（自动保存到程序同级 user_settings.json，若目录只读则回退至 AppData）
    /// 彻底解决“每次保存配置或生成博途工程都要重选路径、记不住路径”的问题！
    /// </summary>
    public class UserSettings
    {
        public string LastConfigFilePath { get; set; } = string.Empty;
        public string LastConfigDir { get; set; } = string.Empty;
        public string LastTiaProjectDir { get; set; } = string.Empty;
        public string LastExportBundleDir { get; set; } = string.Empty;
        public string LastDowngradeSrcDir { get; set; } = string.Empty;
    }

    public static class UserSettingsService
    {
        private static string _resolvedFilePath;

        public static string SettingsFilePath
        {
            get
            {
                if (!string.IsNullOrEmpty(_resolvedFilePath)) return _resolvedFilePath;
                string portablePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "user_settings.json");
                try
                {
                    // 检测程序目录是否可写（绿色免安装版优先同级目录便携保存）
                    string probe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".write_probe");
                    File.WriteAllText(probe, "ok");
                    File.Delete(probe);
                    _resolvedFilePath = portablePath;
                }
                catch
                {
                    string appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TiaStudio");
                    Directory.CreateDirectory(appDir);
                    _resolvedFilePath = Path.Combine(appDir, "user_settings.json");
                }
                return _resolvedFilePath;
            }
        }

        public static UserSettings Load()
        {
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    var obj = JsonConvert.DeserializeObject<UserSettings>(File.ReadAllText(SettingsFilePath, Encoding.UTF8));
                    if (obj != null) return obj;
                }
            }
            catch
            {
                // 损坏配置时使用默认空设置
            }
            return new UserSettings();
        }

        public static void Save(UserSettings settings)
        {
            if (settings == null) return;
            try
            {
                string dir = Path.GetDirectoryName(SettingsFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(SettingsFilePath, JsonConvert.SerializeObject(settings, Formatting.Indented), new UTF8Encoding(false));
            }
            catch
            {
                // 忽略极端磁盘写入异常
            }
        }

        /// <summary>
        /// 弹出带默认记忆路径的目录选择框，确认后立即持久化保存路径
        /// </summary>
        public static string PickFolder(string description, string currentPath)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = description;
                dlg.ShowNewFolderButton = true;
                if (!string.IsNullOrWhiteSpace(currentPath) && Directory.Exists(currentPath))
                {
                    dlg.SelectedPath = currentPath;
                }
                return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
            }
        }
    }
}
