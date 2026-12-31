using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Openness
{
    public class InstalledTiaPortalInfo
    {
        public TiaVersion Version { get; set; }
        public string VersionNumberString { get; set; } = string.Empty;
        public string InstallRootDir { get; set; } = string.Empty;
        public string ApiDirectory { get; set; } = string.Empty;
        public string SchemaDirectory { get; set; } = string.Empty;
        public bool IsModularV21Architecture { get; set; }
        public List<string> CoreDllPaths { get; set; } = new List<string>();

        public string DisplayText => $"TIA Portal {Version} ({(IsModularV21Architecture ? "V21 模块化 net48 API" : "经典 Openness API")})";
    }

    /// <summary>
    /// 本机博途安装环境、Openness 用户组权限探测与免弹窗注册表白名单生成器
    /// </summary>
    public static class TiaEnvironmentDetector
    {
        private const string DefaultSiemensRoot = @"C:\Program Files\Siemens\Automation";

        /// <summary>
        /// 扫描本机已安装的博途版本（完美支持 V16~V20 单体 DLL 及 V21 net48 模块化 DLL）
        /// </summary>
        public static List<InstalledTiaPortalInfo> DetectInstalledPortals()
        {
            var list = new List<InstalledTiaPortalInfo>();
            if (!Directory.Exists(DefaultSiemensRoot)) return list;

            var versionMapping = new[]
            {
                (Ver: TiaVersion.V21, Folder: "Portal V21", Num: "21.0", ShortVer: "V21"),
                (Ver: TiaVersion.V20, Folder: "Portal V20", Num: "20.0", ShortVer: "V20"),
                (Ver: TiaVersion.V19, Folder: "Portal V19", Num: "19.0", ShortVer: "V19"),
                (Ver: TiaVersion.V18, Folder: "Portal V18", Num: "18.0", ShortVer: "V18"),
                (Ver: TiaVersion.V17, Folder: "Portal V17", Num: "17.0", ShortVer: "V17"),
                (Ver: TiaVersion.V16, Folder: "Portal V16", Num: "16.0", ShortVer: "V16")
            };

            foreach (var item in versionMapping)
            {
                string portalDir = Path.Combine(DefaultSiemensRoot, item.Folder);
                if (!Directory.Exists(portalDir)) continue;

                // 检查 V21+ 模块化 net48 目录
                string v21Net48Dir = Path.Combine(portalDir, "PublicAPI", item.ShortVer, "net48");
                string classicDir = Path.Combine(portalDir, "PublicAPI", item.ShortVer);
                string schemaDir = Path.Combine(portalDir, "PublicAPI", item.ShortVer, "Schemas");

                if (Directory.Exists(v21Net48Dir))
                {
                    string baseDll = Path.Combine(v21Net48Dir, "Siemens.Engineering.Base.dll");
                    string step7Dll = Path.Combine(v21Net48Dir, "Siemens.Engineering.Step7.dll");
                    if (File.Exists(baseDll))
                    {
                        var dlls = new List<string> { baseDll };
                        if (File.Exists(step7Dll)) dlls.Add(step7Dll);
                        list.Add(new InstalledTiaPortalInfo
                        {
                            Version = item.Ver,
                            VersionNumberString = item.Num,
                            InstallRootDir = portalDir,
                            ApiDirectory = v21Net48Dir,
                            SchemaDirectory = schemaDir,
                            IsModularV21Architecture = true,
                            CoreDllPaths = dlls
                        });
                    }
                }
                else if (Directory.Exists(classicDir))
                {
                    string monoDll = Path.Combine(classicDir, "Siemens.Engineering.dll");
                    if (File.Exists(monoDll))
                    {
                        list.Add(new InstalledTiaPortalInfo
                        {
                            Version = item.Ver,
                            VersionNumberString = item.Num,
                            InstallRootDir = portalDir,
                            ApiDirectory = classicDir,
                            SchemaDirectory = schemaDir,
                            IsModularV21Architecture = false,
                            CoreDllPaths = new List<string> { monoDll }
                        });
                    }
                }
            }

            return list;
        }

        /// <summary>
        /// 检测当前 Windows 登录用户是否已加入 "Siemens TIA Openness" 本地安全组
        /// </summary>
        public static bool IsCurrentUserInOpennessGroup()
        {
            try
            {
                var identity = WindowsIdentity.GetCurrent();
                if (identity?.Groups == null) return false;

                foreach (var sid in identity.Groups)
                {
                    try
                    {
                        var ntAccount = sid.Translate(typeof(NTAccount)) as NTAccount;
                        if (ntAccount != null &&
                            ntAccount.Value.IndexOf("Siemens TIA Openness", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        // 某些域 SID 无法本地解析，跳过
                    }
                }
            }
            catch
            {
                // 忽略权限异常
            }
            return false;
        }

        /// <summary>
        /// 为当前桌面 EXE 生成博途 Openness 免防火墙确认弹窗的注册表白名单 .reg 文件内容
        /// </summary>
        public static string BuildWhitelistRegFileContent(string executablePath, IEnumerable<InstalledTiaPortalInfo> portals)
        {
            if (!File.Exists(executablePath))
                throw new FileNotFoundException("找不到目标可执行文件", executablePath);

            string exeName = Path.GetFileName(executablePath);
            string escapedPath = executablePath.Replace(@"\", @"\\");
            string dateModified = File.GetLastWriteTimeUtc(executablePath)
                .ToString("yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

            string base64Sha256;
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(executablePath))
            {
                base64Sha256 = Convert.ToBase64String(sha.ComputeHash(stream));
            }

            var sb = new StringBuilder();
            sb.AppendLine("Windows Registry Editor Version 5.00");
            sb.AppendLine();
            sb.AppendLine($"; 博途 TIA Openness 免弹窗白名单自动注册文件 ({exeName})");
            sb.AppendLine();

            foreach (var p in portals)
            {
                sb.AppendLine($@"[HKEY_LOCAL_MACHINE\SOFTWARE\Siemens\Automation\Openness\{p.VersionNumberString}\Whitelist\{exeName}\Entry]");
                sb.AppendLine($"\"Path\"=\"{escapedPath}\"");
                sb.AppendLine($"\"DateModified\"=\"{dateModified}\"");
                sb.AppendLine($"\"FileHash\"=\"{base64Sha256}\"");
                sb.AppendLine();
            }

            return sb.ToString();
        }
    }
}
