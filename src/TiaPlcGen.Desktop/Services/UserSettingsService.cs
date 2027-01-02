using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Threading;
using Newtonsoft.Json;

namespace TiaPlcGen.Desktop.Services
{
    /// <summary>
    /// 持久化用户路径、最近工程列表与偏好设置（自动保存到程序同级 user_settings.json，支持防抖写盘避免输入卡顿）
    /// </summary>
    public class UserSettings
    {
        public string LastConfigFilePath { get; set; } = string.Empty;
        public string LastConfigDir { get; set; } = string.Empty;
        public string LastTiaProjectDir { get; set; } = string.Empty;
        public string LastExportBundleDir { get; set; } = string.Empty;
        public string LastHmiExportDir { get; set; } = string.Empty;
        public string LastLocalEmtpPath { get; set; } = string.Empty;
        public string LastDowngradeSrcDir { get; set; } = string.Empty;
        public List<string> RecentProjectFiles { get; set; } = new List<string>();
    }

    public static class UserSettingsService
    {
        private static string _resolvedFilePath;
        private static DispatcherTimer _debounceTimer;
        private static UserSettings _pendingSettings;

        public static string SettingsFilePath
        {
            get
            {
                if (!string.IsNullOrEmpty(_resolvedFilePath)) return _resolvedFilePath;
                string portablePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "user_settings.json");
                try
                {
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
                    if (obj != null)
                    {
                        if (obj.RecentProjectFiles == null) obj.RecentProjectFiles = new List<string>();
                        return obj;
                    }
                }
            }
            catch { }
            return new UserSettings();
        }

        public static void RecordRecentProject(UserSettings settings, string filePath)
        {
            if (settings == null || string.IsNullOrWhiteSpace(filePath)) return;
            if (settings.RecentProjectFiles == null) settings.RecentProjectFiles = new List<string>();
            settings.RecentProjectFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
            settings.RecentProjectFiles.Insert(0, filePath);
            if (settings.RecentProjectFiles.Count > 6)
                settings.RecentProjectFiles = settings.RecentProjectFiles.Take(6).ToList();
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
            catch { }
        }

        /// <summary>防抖延迟保存（400ms 合并高频输入框修改，彻底消除打字同步写硬盘卡顿）</summary>
        public static void SaveDeferred(UserSettings settings)
        {
            _pendingSettings = settings;
            if (_debounceTimer == null)
            {
                _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _debounceTimer.Tick += (s, e) =>
                {
                    _debounceTimer.Stop();
                    if (_pendingSettings != null) Save(_pendingSettings);
                };
            }
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        public static void FlushPendingSave()
        {
            if (_debounceTimer != null && _debounceTimer.IsEnabled)
            {
                _debounceTimer.Stop();
                if (_pendingSettings != null) Save(_pendingSettings);
            }
        }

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
