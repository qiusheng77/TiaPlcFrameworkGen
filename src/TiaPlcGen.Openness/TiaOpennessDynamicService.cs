using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Openness
{
    /// <summary>
    /// 基于动态反射 + 多路径安全 AssemblyResolve 的跨版本博途 Openness 引擎
    /// 支持：(1) 一键在同一个 .ap21/.ap20/.ap17 项目中创建多台 S7-1200 PLC，并严格按分层文件夹结构生成全部块与数据类型；
    ///       (2) 附着写入已打开的博途项目（支持按 PLC 站点名匹配写入）；
    ///       (3) 一键管理员提权配置 Siemens TIA Openness 用户组与免弹窗白名单！
    /// </summary>
    public class TiaOpennessDynamicService
    {
        private static readonly List<string> _probeDirs = new List<string>();
        private static bool _resolverRegistered;
        [ThreadStatic]
        private static bool _isResolving;

        private readonly List<Assembly> _loadedAssemblies = new List<Assembly>();

        public InstalledTiaPortalInfo BoundPortal { get; private set; }

        public void BindPortalVersion(InstalledTiaPortalInfo portal)
        {
            if (portal == null) throw new ArgumentNullException(nameof(portal));
            BoundPortal = portal;

            _probeDirs.Clear();
            AddProbeDir(portal.ApiDirectory);
            // 关键修复：Portal V21 的 Siemens.Engineering.Base.dll 依赖 InstallRootDir\Bin\PublicAPI 下的 Siemens.Engineering.Contract.dll 等组件
            AddProbeDir(Path.Combine(portal.InstallRootDir, "Bin", "PublicAPI"));
            AddProbeDir(Path.Combine(portal.InstallRootDir, "Bin", "PublicAPI", "Client"));
            AddProbeDir(Path.Combine(portal.InstallRootDir, "Bin"));

            if (!_resolverRegistered)
            {
                AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
                _resolverRegistered = true;
            }

            _loadedAssemblies.Clear();
            foreach (var dll in portal.CoreDllPaths)
            {
                if (File.Exists(dll))
                {
                    _loadedAssemblies.Add(Assembly.LoadFrom(dll));
                }
            }
        }

        private static void AddProbeDir(string dir)
        {
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) && !_probeDirs.Contains(dir, StringComparer.OrdinalIgnoreCase))
            {
                _probeDirs.Add(dir);
            }
        }

        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            // 防重入锁 + 忽略 .resources 语言卫星包，彻底杜绝 StackOverflowException
            if (_isResolving || _probeDirs.Count == 0 || string.IsNullOrWhiteSpace(args?.Name))
                return null;

            string asmName;
            try
            {
                asmName = new AssemblyName(args.Name).Name;
            }
            catch
            {
                return null;
            }

            if (string.IsNullOrEmpty(asmName) || asmName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
                return null;

            _isResolving = true;
            try
            {
                foreach (var dir in _probeDirs)
                {
                    string candidate = Path.Combine(dir, asmName + ".dll");
                    if (File.Exists(candidate))
                    {
                        return Assembly.LoadFrom(candidate);
                    }
                }
                return null;
            }
            finally
            {
                _isResolving = false;
            }
        }

        /// <summary>
        /// 校验已绑定的博途 Openness 程序集是否支持按文件夹分层生成块（PlcBlockUserGroup / PlcTypeUserGroup）
        /// </summary>
        public bool VerifyLayeredGenerateApiAvailable(out string detail)
        {
            EnsureBound();
            var extSrcType = FindOpennessType("Siemens.Engineering.SW.ExternalSources.PlcExternalSource", throwIfMissing: false);
            var blkGrpType = FindOpennessType("Siemens.Engineering.SW.Blocks.PlcBlockUserGroup", throwIfMissing: false);
            var typeGrpType = FindOpennessType("Siemens.Engineering.SW.Types.PlcTypeUserGroup", throwIfMissing: false);
            var genOptType = FindOpennessType("Siemens.Engineering.SW.ExternalSources.GenerateBlockOption", throwIfMissing: false);

            if (extSrcType == null || blkGrpType == null || typeGrpType == null || genOptType == null)
            {
                detail = "未能解析 PlcExternalSource / PlcBlockUserGroup / PlcTypeUserGroup / GenerateBlockOption 类型";
                return false;
            }

            var mBlk = extSrcType.GetMethod("GenerateBlocksFromSource", new[] { blkGrpType, genOptType });
            var mType = extSrcType.GetMethod("GenerateBlocksFromSource", new[] { typeGrpType, genOptType });
            bool ok = mBlk != null && mType != null;
            detail = ok
                ? "已验证 GenerateBlocksFromSource(PlcBlockUserGroup, GenerateBlockOption) 与 (PlcTypeUserGroup, GenerateBlockOption)"
                : $"分层生成方法不完整 (BlockOverload={mBlk != null}, TypeOverload={mType != null})";
            return ok;
        }

        /// <summary>
        /// 一键管理员提权配置本机 Siemens TIA Openness 用户组权限 + 免弹窗注册表白名单
        /// </summary>
        public static void RunElevatedOpennessPermissionSetup(string executablePath, IEnumerable<InstalledTiaPortalInfo> portals)
        {
            string regFile = Path.Combine(Path.GetTempPath(), "TiaStudio_OpennessWhitelist.reg");
            string regContent = TiaEnvironmentDetector.BuildWhitelistRegFileContent(executablePath, portals);
            File.WriteAllText(regFile, regContent, Encoding.Unicode);

            string currentUser = Environment.UserDomainName + @"\" + Environment.UserName;
            string psScript = Path.Combine(Path.GetTempPath(), "TiaStudio_SetupOpenness.ps1");
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Continue'");
            sb.AppendLine($"net localgroup \"Siemens TIA Openness\" \"{currentUser}\" /add");
            sb.AppendLine($"reg import \"{regFile}\"");
            File.WriteAllText(psScript, sb.ToString(), new UTF8Encoding(true));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{psScript}\"",
                Verb = "runas",
                UseShellExecute = true
            };
            using (var proc = Process.Start(psi))
            {
                proc?.WaitForExit(15000);
            }
        }

        /// <summary>
        /// 从零自动启动博途界面（WithUserInterface）、创建原生 .ap21/.ap20/.ap17 工程文件，
        /// 并在同一个博途工程内自动插入所有 PLC 控制器、按分层文件夹结构生成块与数据类型、设置固定 DB 号并编译保存！
        /// </summary>
        public List<string> CreateAndOpenNewTiaSolutionProject(
            PlcSolutionConfig solution,
            IDictionary<string, string> plcBundleDirsById,
            string targetProjectsParentDir,
            out string createdApFilePath)
        {
            EnsureBound();
            if (solution == null || solution.Plcs.Count == 0)
                throw new ArgumentException("解决方案中至少需要包含 1 台 PLC 站点。");

            var logs = new List<string>();
            createdApFilePath = string.Empty;

            if (!TiaEnvironmentDetector.IsCurrentUserInOpennessGroup())
            {
                throw new UnauthorizedAccessException(
                    "当前 Windows 账户尚未生效于「Siemens TIA Openness」本地安全组，博途拒绝外部程序自动建工程。\n\n" +
                    "请先点击界面上的「配置权限与免弹窗白名单」按钮完成授权，然后【注销或重启一次 Windows】使系统组令牌生效！");
            }

            Type tiaPortalType = FindOpennessType("Siemens.Engineering.TiaPortal");
            Type tiaModeType = FindOpennessType("Siemens.Engineering.TiaPortalMode");
            Type softwareContainerType = FindOpennessType("Siemens.Engineering.HW.Features.SoftwareContainer", throwIfMissing: false);
            object withUiMode = Enum.Parse(tiaModeType, "WithUserInterface");

            logs.Add($"正在启动 {BoundPortal.DisplayText} 主窗口 (首次冷启动约需 15~35 秒)...");
            // 注意：此处故意不 Dispose tiaPortal 实例，以便新建打开的博途 UI 窗口继续留给用户操作
            dynamic tiaPortal = Activator.CreateInstance(tiaPortalType, new[] { withUiMode });

            string cleanSolName = TiaFolderLayout.SafeFolder(string.IsNullOrWhiteSpace(solution.SolutionName) ? "S71200_AutoSolution" : solution.SolutionName);
            string parentDir = Path.Combine(targetProjectsParentDir, cleanSolName + "_" + DateTime.Now.ToString("HHmmss"));
            Directory.CreateDirectory(parentDir);

            logs.Add($"正在创建博途原生多 PLC 项目: {cleanSolName} (包含 {solution.Plcs.Count} 台控制器)...");
            dynamic project = tiaPortal.Projects.Create(new DirectoryInfo(parentDir), cleanSolName);

            int plcIdx = 1;
            foreach (var plc in solution.Plcs)
            {
                string stationName = string.IsNullOrWhiteSpace(plc.ProjectName) ? $"PLC_{plcIdx:D2}" : plc.ProjectName.Trim();
                string deviceItemName = $"S71200_Device_{plcIdx:D2}";
                var orderCandidates = BuildCpuOrderNumberCandidates(plc.CpuOrderNumber);
                dynamic createdDevice = null;
                string usedOrder = string.Empty;

                foreach (var order in orderCandidates)
                {
                    try
                    {
                        createdDevice = project.Devices.CreateWithItem($"OrderNumber:{order}", stationName, deviceItemName);
                        usedOrder = order;
                        break;
                    }
                    catch
                    {
                        // 当前博途版本硬件目录不支持该固件版本（如 V17 不支持 V4.6），自动回退下一候选固件
                    }
                }

                if (createdDevice == null)
                {
                    throw new InvalidOperationException($"未能在 {BoundPortal.Version} 硬件目录中自动创建 PLC [{stationName}]，请检查 CPU 订货号。");
                }

                logs.Add($"================ [{plcIdx}/{solution.Plcs.Count}] 已创建控制器: {stationName} ({usedOrder}) ================");

                // 关键：仅在当前新建的 createdDevice 内部获取对应的 PlcSoftware，确保多台 PLC 互不串扰！
                dynamic plcSoftware = SearchDeviceItemsForPlc(createdDevice.DeviceItems, softwareContainerType);
                if (plcSoftware == null)
                    throw new InvalidOperationException($"已创建设备 [{stationName}] 但未能获取其 PlcSoftware 容器。");

                if (plcBundleDirsById != null && plcBundleDirsById.TryGetValue(plc.Id, out string bundleDir) && Directory.Exists(bundleDir))
                {
                    ImportBundleIntoPlcSoftware(plcSoftware, bundleDir, logs, out int _, out int _);
                }
                else
                {
                    logs.Add($"[跳过] 未找到控制器 [{stationName}] 对应的导出源码包。");
                }

                plcIdx++;
            }

            project.Save();
            string projectFolder = Path.Combine(parentDir, cleanSolName);
            if (Directory.Exists(projectFolder))
            {
                createdApFilePath = Directory.GetFiles(projectFolder, "*.ap*").FirstOrDefault() ?? projectFolder;
            }
            logs.Add($"[多 PLC 博途工程已保存并打开] {createdApFilePath}");

            return logs;
        }

        /// <summary>
        /// 兼容单台 PLC 快捷创建入口
        /// </summary>
        public List<string> CreateAndOpenNewTiaProject(
            PlcProjectConfig config,
            string exportedBundleDir,
            string targetProjectsParentDir,
            out string createdApFilePath)
        {
            var singleSol = new PlcSolutionConfig
            {
                SolutionName = config.ProjectName,
                TargetTiaVersion = config.TargetTiaVersion,
                GenerationMode = config.GenerationMode,
                Plcs = new List<PlcProjectConfig> { config }
            };
            var dirMap = new Dictionary<string, string> { [config.Id] = exportedBundleDir };
            return CreateAndOpenNewTiaSolutionProject(singleSol, dirMap, targetProjectsParentDir, out createdApFilePath);
        }

        /// <summary>
        /// 将导出的单台 PLC 分层工程包注入当前已打开的博途工程（支持按 PLC 名称匹配）并触发编译
        /// </summary>
        public List<string> InjectBundleIntoRunningTiaPortal(string exportedBundleDir, string preferredPlcName = null)
        {
            EnsureBound();
            var logs = new List<string>();

            Type tiaPortalType = FindOpennessType("Siemens.Engineering.TiaPortal");
            MethodInfo getProcesses = tiaPortalType.GetMethod("GetProcesses", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            var processList = (getProcesses?.Invoke(null, null) as IEnumerable)?.Cast<object>().ToList();
            if (processList == null || processList.Count == 0)
            {
                throw new InvalidOperationException(
                    $"未检测到正在运行的 {BoundPortal.DisplayText} 窗口。\n您可以直接点击「启动博途并新建完整项目 (.ap)」让工具自动启动博途并建好多 PLC 分层项目！");
            }

            dynamic tiaProcess = processList[0];
            logs.Add($"正在附着到博途进程 PID={tiaProcess.Id} ...");

            using (dynamic tiaPortal = tiaProcess.Attach())
            {
                var projects = ((IEnumerable)tiaPortal.Projects).Cast<dynamic>().ToList();
                if (projects.Count == 0)
                    throw new InvalidOperationException("当前打开的博途窗口中尚未加载项目，请使用「启动博途并新建完整项目」。");

                dynamic project = projects[0];
                logs.Add($"已连接活动项目: {project.Name}");

                dynamic plcSoftware = FindPlcSoftwareByNameOrFirst(project, preferredPlcName, out string matchedDeviceName);
                if (plcSoftware == null)
                    throw new InvalidOperationException("在当前博途项目中未找到 S7-1200/1500 PLC 站点。");

                logs.Add($"目标注入控制器: {matchedDeviceName}");
                ImportBundleIntoPlcSoftware(plcSoftware, exportedBundleDir, logs, out int _, out int _);
                project.Save();
                logs.Add("[项目已自动保存]");
            }

            return logs;
        }

        /// <summary>
        /// 无界面静默启动本机博途 Openness（WithoutUserInterface），导入多 PLC 分层包并调用官方编译器验证 0 错误，结束后自动清理关闭
        /// </summary>
        public List<string> VerifySolutionCompileHeadless(
            PlcSolutionConfig solution,
            IDictionary<string, string> plcBundleDirsById,
            string tempParentDir,
            out int totalErrors,
            out int totalWarnings)
        {
            EnsureBound();
            totalErrors = 0;
            totalWarnings = 0;
            var logs = new List<string>();

            if (!TiaEnvironmentDetector.IsCurrentUserInOpennessGroup())
                throw new UnauthorizedAccessException("当前账户不在 Siemens TIA Openness 安全组内。");

            Type tiaPortalType = FindOpennessType("Siemens.Engineering.TiaPortal");
            Type tiaModeType = FindOpennessType("Siemens.Engineering.TiaPortalMode");
            Type softwareContainerType = FindOpennessType("Siemens.Engineering.HW.Features.SoftwareContainer", throwIfMissing: false);
            object headlessMode = Enum.Parse(tiaModeType, "WithoutUserInterface");

            string projName = "Verify_" + TiaFolderLayout.SafeFolder(solution.SolutionName) + "_" + DateTime.Now.ToString("HHmmss");
            string parentDir = Path.Combine(tempParentDir, projName + "_Root");
            if (Directory.Exists(parentDir)) Directory.Delete(parentDir, true);
            Directory.CreateDirectory(parentDir);

            logs.Add($"[无头实测] 正在后台启动 {BoundPortal.DisplayText} (WithoutUserInterface)...");
            using (dynamic tiaPortal = Activator.CreateInstance(tiaPortalType, new[] { headlessMode }))
            {
                dynamic project = tiaPortal.Projects.Create(new DirectoryInfo(parentDir), projName);
                try
                {
                    int plcIdx = 1;
                    foreach (var plc in solution.Plcs)
                    {
                        string stationName = string.IsNullOrWhiteSpace(plc.ProjectName) ? $"PLC_{plcIdx:D2}" : plc.ProjectName.Trim();
                        dynamic createdDevice = null;
                        string usedOrder = string.Empty;
                        foreach (var order in BuildCpuOrderNumberCandidates(plc.CpuOrderNumber))
                        {
                            try
                            {
                                createdDevice = project.Devices.CreateWithItem($"OrderNumber:{order}", stationName, $"S71200_Verify_{plcIdx:D2}");
                                usedOrder = order;
                                break;
                            }
                            catch { }
                        }
                        if (createdDevice == null)
                            throw new InvalidOperationException($"无法创建验证控制器 [{stationName}]");

                        logs.Add($"--- [{plcIdx}/{solution.Plcs.Count}] {stationName} ({usedOrder}) [{plc.GenerationMode}] ---");
                        dynamic plcSoftware = SearchDeviceItemsForPlc(createdDevice.DeviceItems, softwareContainerType);
                        if (plcBundleDirsById != null && plcBundleDirsById.TryGetValue(plc.Id, out string bundleDir))
                        {
                            ImportBundleIntoPlcSoftware(plcSoftware, bundleDir, logs, out int errs, out int warns);
                            totalErrors += errs;
                            totalWarnings += warns;
                        }
                        plcIdx++;
                    }
                }
                finally
                {
                    try { project.Close(); } catch { }
                }
            }

            try { if (Directory.Exists(parentDir)) Directory.Delete(parentDir, true); } catch { }
            return logs;
        }

        private void ImportBundleIntoPlcSoftware(dynamic plcSoftware, string exportedBundleDir, List<string> logs, out int errorCount, out int warningCount)
        {
            errorCount = 0;
            warningCount = 0;
            Type importOptionsType = FindOpennessType("Siemens.Engineering.ImportOptions");
            object overrideOpt = Enum.Parse(importOptionsType, "Override");
            Type genOptType = FindOpennessType("Siemens.Engineering.SW.ExternalSources.GenerateBlockOption", throwIfMissing: false);
            object keepOnErrorOpt = genOptType != null ? Enum.Parse(genOptType, "KeepOnError") : null;

            var manifest = ExportPackageService.LoadImportManifest(exportedBundleDir);
            if (manifest == null || manifest.Items == null || manifest.Items.Count == 0)
            {
                throw new InvalidOperationException($"未在导出目录中找到有效的 {ExportPackageService.ManifestFileName} 分层导入清单: {exportedBundleDir}");
            }

            // 1. 删除新建 CPU 默认自带的空白 Main [OB1]，确保我们的 OB1_Main 顺利占用 OB1 且位于「00_系统组织与模式」文件夹内
            try
            {
                dynamic defaultMain = plcSoftware.BlockGroup.Blocks.Find("Main");
                if (defaultMain != null)
                {
                    defaultMain.Delete();
                    logs.Add("[已清理默认空块] 根目录 Main [OB1] 已移除，改由 00_系统组织与模式/OB1_Main 接管");
                }
            }
            catch
            {
                // 若当前已有自定义 Main 且无法删除，忽略即可
            }

            dynamic extSources = plcSoftware.ExternalSourceGroup.ExternalSources;

            // 2. 严格按 tia_manifest.json 中的拓扑依赖顺序（Order）逐一分层导入 SCL 与 LAD XML
            foreach (var item in manifest.Items.OrderBy(i => i.Order))
            {
                string fullPath = Path.Combine(exportedBundleDir, item.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(fullPath))
                {
                    logs.Add($"[跳过缺失文件] {item.RelativePath}");
                    continue;
                }

                if (!item.IsXml)
                {
                    // .scl 外部源文件：先导入 ExternalSources，再定向生成到对应的分层文件夹（PlcTypeUserGroup 或 PlcBlockUserGroup）
                    string srcName = Path.GetFileName(fullPath);
                    dynamic existing = extSources.Find(srcName);
                    if (existing != null) existing.Delete();

                    dynamic createdSrc = extSources.CreateFromFile(srcName, fullPath);
                    dynamic targetGroup = item.IsTypeSource
                        ? GetOrCreateNestedUserGroup(plcSoftware.TypeGroup, item.TiaGroupPath)
                        : GetOrCreateNestedUserGroup(plcSoftware.BlockGroup, item.TiaGroupPath);

                    bool usedLayeredOverload = InvokeGenerateBlocksIntoGroup(createdSrc, targetGroup, keepOnErrorOpt);
                    string kindLabel = item.IsTypeSource ? "PLC数据类型" : "程序块";
                    logs.Add(usedLayeredOverload
                        ? $"[分层生成 {kindLabel}] {item.TiaGroupPath}/{srcName}"
                        : $"[生成 {kindLabel}] {srcName} (已回退根目录)");
                }
                else
                {
                    // 原生梯形图 LAD .xml：直接导入到对应的分层 PlcBlockUserGroup
                    dynamic targetGroup = GetOrCreateNestedUserGroup(plcSoftware.BlockGroup, item.TiaGroupPath);
                    InvokeImport(targetGroup.Blocks, new FileInfo(fullPath), overrideOpt);
                    logs.Add($"[分层导入梯形图 LAD] 程序块/{item.TiaGroupPath}/{item.FileName}");
                }
            }

            // 3. 固定关键块编号（OB1_Main -> 1，以及各工位独立非优化控制块 DB_HMI_St01 -> DB101, DB_HMI_St02 -> DB102...）
            if (manifest.BlockNumbers != null && manifest.BlockNumbers.Count > 0)
            {
                ApplyBlockNumbersRecursive(plcSoftware.BlockGroup, manifest.BlockNumbers, logs);
            }

            // 4. 触发 PLC 软件自动编译（注意：ICompilable.Compile 在 Openness 中为显式接口/内部类型实现，必须通过接口 MethodInfo.Invoke 调用！）
            Type compilableType = FindOpennessType("Siemens.Engineering.Compiler.ICompilable", throwIfMissing: false);
            if (compilableType != null)
            {
                MethodInfo getService = ((object)plcSoftware).GetType().GetMethod("GetService")?.MakeGenericMethod(compilableType);
                object compiler = getService?.Invoke(plcSoftware, null);
                MethodInfo compileMethod = compilableType.GetMethod("Compile", Type.EmptyTypes);
                if (compiler != null && compileMethod != null)
                {
                    object compileResult = compileMethod.Invoke(compiler, null);
                    string state = Convert.ToString(GetPropValue(compileResult, "State")) ?? "Unknown";
                    errorCount = Convert.ToInt32(GetPropValue(compileResult, "ErrorCount") ?? 0);
                    warningCount = Convert.ToInt32(GetPropValue(compileResult, "WarningCount") ?? 0);
                    logs.Add($"[博途自动编译完成] 状态={state} | 错误={errorCount} | 警告={warningCount}");
                    try
                    {
                        var msgs = GetPropValue(compileResult, "Messages") as IEnumerable;
                        DumpCompilerMessagesRecursive(msgs, logs, 0);
                    }
                    catch { }
                }
            }
        }

        private static object GetPropValue(object obj, string propName)
        {
            if (obj == null) return null;
            var t = obj.GetType();
            var prop = t.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null) return prop.GetValue(obj, null);
            foreach (var iface in t.GetInterfaces())
            {
                prop = iface.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
                if (prop != null) return prop.GetValue(obj, null);
            }
            return null;
        }

        private static void DumpCompilerMessagesRecursive(IEnumerable messages, List<string> logs, int depth)
        {
            if (messages == null || depth > 8) return;
            foreach (object msg in messages)
            {
                try
                {
                    string state = Convert.ToString(GetPropValue(msg, "State")) ?? "";
                    string path = Convert.ToString(GetPropValue(msg, "Path")) ?? "";
                    string desc = Convert.ToString(GetPropValue(msg, "Description")) ?? "";
                    if (!string.IsNullOrWhiteSpace(desc) &&
                        (state.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         state.IndexOf("Warning", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        string prefix = new string(' ', depth * 2);
                        logs.Add($"{prefix}  [{state}] {path}: {desc}");
                    }
                    DumpCompilerMessagesRecursive(GetPropValue(msg, "Messages") as IEnumerable, logs, depth + 1);
                }
                catch { }
            }
        }

        /// <summary>
        /// 反射调用 PlcExternalSource.GenerateBlocksFromSource(PlcBlockUserGroup/PlcTypeUserGroup, GenerateBlockOption)
        /// </summary>
        private static bool InvokeGenerateBlocksIntoGroup(object externalSource, object targetUserGroup, object generateOption)
        {
            var srcType = externalSource.GetType();
            if (targetUserGroup != null && generateOption != null)
            {
                var methods = srcType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(m => m.Name == "GenerateBlocksFromSource" && m.GetParameters().Length == 2);
                foreach (var m in methods)
                {
                    var pars = m.GetParameters();
                    if (pars[0].ParameterType.IsInstanceOfType(targetUserGroup) &&
                        pars[1].ParameterType.IsInstanceOfType(generateOption))
                    {
                        m.Invoke(externalSource, new[] { targetUserGroup, generateOption });
                        return true;
                    }
                }
            }

            // 安全回退无参版本
            var fallback = srcType.GetMethod("GenerateBlocksFromSource", Type.EmptyTypes);
            fallback?.Invoke(externalSource, null);
            return false;
        }

        /// <summary>
        /// 支持多级路径的嵌套文件夹创建（如 "03_工位模块/St01_工位1_上料移载"），通用于 BlockGroup 与 TypeGroup
        /// </summary>
        private static dynamic GetOrCreateNestedUserGroup(dynamic rootGroup, string slashPath)
        {
            if (string.IsNullOrWhiteSpace(slashPath)) return rootGroup;

            dynamic current = rootGroup;
            var segments = slashPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawSeg in segments)
            {
                string seg = rawSeg.Trim();
                if (string.IsNullOrEmpty(seg)) continue;

                dynamic found = current.Groups.Find(seg);
                current = found != null ? found : current.Groups.Create(seg);
            }
            return current;
        }

        private static void ApplyBlockNumbersRecursive(dynamic group, Dictionary<string, int> targetNumbers, List<string> logs)
        {
            foreach (dynamic blk in group.Blocks)
            {
                string name = (string)blk.Name;
                if (targetNumbers.TryGetValue(name, out int wantedNum))
                {
                    try
                    {
                        if ((int)blk.Number != wantedNum || (bool)blk.AutoNumber)
                        {
                            blk.AutoNumber = false;
                            blk.Number = wantedNum;
                        }
                        logs.Add($"[固定块编号] {name} -> #{wantedNum}");
                    }
                    catch (Exception ex)
                    {
                        logs.Add($"[块编号设置提示] {name} -> #{wantedNum}: {ex.Message}");
                    }
                }
            }

            foreach (dynamic sub in group.Groups)
            {
                ApplyBlockNumbersRecursive(sub, targetNumbers, logs);
            }
        }

        private static List<string> BuildCpuOrderNumberCandidates(string userOrder)
        {
            var list = new List<string>();
            if (!string.IsNullOrWhiteSpace(userOrder))
                list.Add(userOrder.Trim());

            string basePart = "6ES7 214-1AG40-0XB0";
            if (!string.IsNullOrWhiteSpace(userOrder) && userOrder.Contains("/"))
                basePart = userOrder.Split('/')[0].Trim();

            foreach (var fw in new[] { "V4.6", "V4.5", "V4.4", "V4.2" })
            {
                string cand = $"{basePart}/{fw}";
                if (!list.Contains(cand, StringComparer.OrdinalIgnoreCase))
                    list.Add(cand);
            }
            return list;
        }

        /// <summary>
        /// 从正在运行的博途项目中批量导出所有程序块与变量表为 XML
        /// </summary>
        public List<string> ExportAllBlocksFromRunningTia(string exportTargetDir, string preferredPlcName = null)
        {
            EnsureBound();
            var logs = new List<string>();
            Directory.CreateDirectory(exportTargetDir);

            Type tiaPortalType = FindOpennessType("Siemens.Engineering.TiaPortal");
            Type exportOptionsType = FindOpennessType("Siemens.Engineering.ExportOptions");
            object withDefaultsOpt = Enum.Parse(exportOptionsType, "WithDefaults");

            MethodInfo getProcesses = tiaPortalType.GetMethod("GetProcesses", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            var processList = (getProcesses?.Invoke(null, null) as IEnumerable)?.Cast<object>().ToList();
            if (processList == null || processList.Count == 0)
                throw new InvalidOperationException($"未检测到正在运行的 {BoundPortal.DisplayText} 实例。");

            dynamic tiaProcess = processList[0];
            using (dynamic tiaPortal = tiaProcess.Attach())
            {
                var projects = ((IEnumerable)tiaPortal.Projects).Cast<dynamic>().ToList();
                if (projects.Count == 0)
                    throw new InvalidOperationException("当前博途实例未打开任何项目。");

                dynamic plcSoftware = FindPlcSoftwareByNameOrFirst(projects[0], preferredPlcName, out string matchedName);
                if (plcSoftware == null)
                    throw new InvalidOperationException("未找到 PLC 软件对象。");

                logs.Add($"正在从控制器 [{matchedName}] 导出程序块...");
                string tagsOut = Path.Combine(exportTargetDir, "TagTables");
                Directory.CreateDirectory(tagsOut);
                foreach (dynamic tb in plcSoftware.TagTableGroup.TagTables)
                {
                    string file = Path.Combine(tagsOut, $"{tb.Name}.xml");
                    if (File.Exists(file)) File.Delete(file);
                    InvokeExport(tb, new FileInfo(file), exportOptionsType, withDefaultsOpt);
                    logs.Add($"[导出变量表] {tb.Name}.xml");
                }

                string blocksOut = Path.Combine(exportTargetDir, "ProgramBlocks");
                ExportBlockGroupRecursive(plcSoftware.BlockGroup, blocksOut, exportOptionsType, withDefaultsOpt, logs);
            }

            return logs;
        }

        private void ExportBlockGroupRecursive(dynamic group, string targetDir, Type exportOptType, object exportOpt, List<string> logs)
        {
            Directory.CreateDirectory(targetDir);
            foreach (dynamic blk in group.Blocks)
            {
                try
                {
                    string file = Path.Combine(targetDir, $"{blk.Name}.xml");
                    if (File.Exists(file)) File.Delete(file);
                    InvokeExport(blk, new FileInfo(file), exportOptType, exportOpt);
                    logs.Add($"[导出程序块] {blk.Name}.xml");
                }
                catch (Exception ex)
                {
                    logs.Add($"[跳过受保护/未编译块] {blk.Name}: {ex.Message}");
                }
            }

            foreach (dynamic sub in group.Groups)
            {
                ExportBlockGroupRecursive(sub, Path.Combine(targetDir, (string)sub.Name), exportOptType, exportOpt, logs);
            }
        }

        private dynamic FindPlcSoftwareByNameOrFirst(dynamic project, string preferredName, out string matchedDeviceName)
        {
            Type softwareContainerType = FindOpennessType("Siemens.Engineering.HW.Features.SoftwareContainer", throwIfMissing: false);
            dynamic firstFound = null;
            string firstName = string.Empty;

            foreach (dynamic device in project.Devices)
            {
                var found = SearchDeviceItemsForPlc(device.DeviceItems, softwareContainerType);
                if (found != null)
                {
                    string devName = (string)device.Name;
                    if (firstFound == null)
                    {
                        firstFound = found;
                        firstName = devName;
                    }
                    if (!string.IsNullOrWhiteSpace(preferredName) &&
                        string.Equals(devName, preferredName, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedDeviceName = devName;
                        return found;
                    }
                }
            }

            matchedDeviceName = firstName;
            return firstFound;
        }

        private dynamic SearchDeviceItemsForPlc(dynamic deviceItems, Type softwareContainerType)
        {
            foreach (dynamic item in deviceItems)
            {
                if (softwareContainerType != null)
                {
                    MethodInfo getService = ((object)item).GetType().GetMethod("GetService")?.MakeGenericMethod(softwareContainerType);
                    dynamic container = getService?.Invoke(item, null);
                    if (container != null && container.Software != null)
                    {
                        string typeName = ((object)container.Software).GetType().FullName ?? "";
                        if (typeName.IndexOf("PlcSoftware", StringComparison.OrdinalIgnoreCase) >= 0)
                            return container.Software;
                    }
                }
                var childRes = SearchDeviceItemsForPlc(item.DeviceItems, softwareContainerType);
                if (childRes != null) return childRes;
            }
            return null;
        }

        private static void InvokeImport(object collectionTarget, FileInfo xmlFile, object optVal)
        {
            MethodInfo importMethod = collectionTarget.GetType()
                .GetMethods()
                .FirstOrDefault(m => m.Name == "Import" && m.GetParameters().Length >= 2);
            if (importMethod == null)
                throw new MissingMethodException(collectionTarget.GetType().FullName, "Import");

            var pars = importMethod.GetParameters();
            if (pars.Length == 2)
                importMethod.Invoke(collectionTarget, new[] { xmlFile, optVal });
            else
            {
                object swOpt = Enum.ToObject(pars[2].ParameterType, 0);
                importMethod.Invoke(collectionTarget, new[] { xmlFile, optVal, swOpt });
            }
        }

        private static void InvokeExport(object targetObj, FileInfo xmlFile, Type exportOptType, object optVal)
        {
            MethodInfo exportMethod = targetObj.GetType().GetMethod("Export", new[] { typeof(FileInfo), exportOptType });
            exportMethod?.Invoke(targetObj, new[] { xmlFile, optVal });
        }

        public Type FindOpennessType(string fullName, bool throwIfMissing = true)
        {
            foreach (var asm in _loadedAssemblies.Concat(AppDomain.CurrentDomain.GetAssemblies()))
            {
                try
                {
                    var t = asm.GetType(fullName, throwOnError: false);
                    if (t != null) return t;
                }
                catch
                {
                    // 忽略部分动态程序集查询异常
                }
            }
            if (throwIfMissing)
                throw new TypeLoadException($"无法在已加载的 Openness 程序集中找到类型: {fullName}");
            return null;
        }

        private void EnsureBound()
        {
            if (BoundPortal == null || _loadedAssemblies.Count == 0)
                throw new InvalidOperationException("尚未绑定本机博途 Openness 版本。");
        }
    }
}
