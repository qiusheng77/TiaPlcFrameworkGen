using System;
using System.Collections.Generic;
using System.Linq;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Services
{
    /// <summary>
    /// 单条 HMI 中间变量映射记录（PLC DB_HMI_Bridge [DB300]、威纶通、FUXA、HTML5 与 C# WPF 五端唯一事实源）
    /// 严守架构底线：PlcSourcePath 始终指向隔离 DB（DB_IO_StXX / DB_HMI_StXX / DB_CentralCtrl / DB_Param_Retain），绝不直连真实物理 %I/%Q！
    /// </summary>
    public class HmiIntermediateTagEntry
    {
        public string SlotCode { get; set; } = string.Empty;           // 例: CY01, NZ01, M01, DI000, DO000, AI00, CUSTOM01
        public string TagName { get; set; } = string.Empty;            // 例: HMI_DI_000_CylLiftHome
        public string Group { get; set; } = string.Empty;              // 系统总控 / IO监控-DI / IO监控-DO / IO监控-AI / IO监控-AO / 气缸槽位(CY) / 吸嘴槽位(NZ) / 马达与轴槽位(M) / 精细报警 / 保持配方 / 自定义中间变量
        public string DataType { get; set; } = "Bool";                 // Bool / Int / DInt / Real / Word
        public string Direction { get; set; } = "PLC→HMI只读";          // PLC→HMI只读 / HMI↔PLC双向 / HMI→PLC命令
        public string PlcSourcePath { get; set; } = string.Empty;      // PLC 业务隔离源路径（绝不含 %I/%Q）
        public string IntermediateDbPath { get; set; } = string.Empty; // DB_HMI_Bridge.IoMonitor.diBits[0]
        public int DbNumber { get; set; } = 300;
        public int ByteOffset { get; set; }
        public int BitOffset { get; set; } = -1;                       // >= 0 表示位变量，-1 表示字/双字/浮点变量
        public string S7AbsoluteAddress { get; set; } = string.Empty;  // DB300.DBX64.0 / DB300.DBW128 / DB300.DBD24
        public string HslAddress { get; set; } = string.Empty;         // DB300.64.0 / DB300.128
        public string WeintekAddressType { get; set; } = "DBnBit";     // DBnBit / DBW / DBD
        public string WeintekAddress { get; set; } = string.Empty;     // 30000640 / 3000128
        public string BoundScreenName { get; set; } = string.Empty;    // 所属人机画面名
        public string StationName { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string Comment { get; set; } = string.Empty;
    }

    /// <summary>
    /// 气缸 / 吸嘴槽位绑定元数据（对应 DB_HMI_Bridge.CylSlots[1..50] 与 NozzleSlots[1..20]）
    /// </summary>
    public class HmiCylSlotBinding
    {
        public int SlotIndex { get; set; }         // 1..50 (CY) 或 1..20 (NZ)
        public bool IsNozzle { get; set; }
        public string SlotCode => IsNozzle ? $"NZ{SlotIndex:D2}" : $"CY{SlotIndex:D2}";
        public int BaseByteOffset { get; set; }
        public SubDeviceConfig Station { get; set; }
        public ActuatorConfig Actuator { get; set; }
        public ActuatorTemplate Template { get; set; }
        public string StationPrefix => Station != null ? TiaFolderLayout.Prefix(Station) : "St01";
        public string HmiDbPath => $"\"{TiaFolderLayout.HmiDbName(Station)}\".{QuickIoAllocator.SanitizeIdentifier(Actuator.SymbolName)}";
        public string DisplayLabel => $"{SlotCode} {Station?.Name}-{Actuator?.Name}";
    }

    /// <summary>
    /// 马达 / 变频 / 伺服轴 / 机器人槽位绑定元数据（对应 DB_HMI_Bridge.AxisSlots[1..32]）
    /// </summary>
    public class HmiAxisSlotBinding
    {
        public int SlotIndex { get; set; }         // 1..32 (M01..M32)
        public string SlotCode => $"M{SlotIndex:D2}";
        public int BaseByteOffset { get; set; }
        public SubDeviceConfig Station { get; set; }
        public ActuatorConfig Actuator { get; set; }
        public ActuatorTemplate Template { get; set; }
        public bool IsServoOrMotion { get; set; }
        public string StationPrefix => Station != null ? TiaFolderLayout.Prefix(Station) : "St01";
        public string HmiDbPath => $"\"{TiaFolderLayout.HmiDbName(Station)}\".{QuickIoAllocator.SanitizeIdentifier(Actuator.SymbolName)}";
        public string DisplayLabel => $"{SlotCode} {Station?.Name}-{Actuator?.Name}";
    }

    /// <summary>
    /// IO 监控矩阵中间位映射记录（确保 HMI IO 监控页永远只读 DB_HMI_Bridge.IoMonitor，不直连物理 IO）
    /// </summary>
    public class HmiIoMonitorBinding
    {
        public int SlotIndex { get; set; }         // 0..255 (DI/DO) 或 0..31 (AI/AO)
        public IoDirection Direction { get; set; }
        public string SlotCode => Direction == IoDirection.DI ? $"DI{SlotIndex:D3}"
                                : Direction == IoDirection.DO ? $"DO{SlotIndex:D3}"
                                : Direction == IoDirection.AI ? $"AI{SlotIndex:D2}" : $"AO{SlotIndex:D2}";
        public SubDeviceConfig Station { get; set; }
        public ActuatorConfig Actuator { get; set; }
        public IoPointConfig Point { get; set; }
        public string IsolatedDbPath => TiaFolderLayout.AccessPath(Station, Point);
        public int ByteOffset { get; set; }
        public int BitOffset { get; set; } = -1;
        public string S7Address { get; set; } = string.Empty;
        public string HslAddress { get; set; } = string.Empty;
        public string WeintekAddress { get; set; } = string.Empty;
    }

    /// <summary>
    /// 自定义中间变量槽位绑定
    /// </summary>
    public class HmiCustomTagBinding
    {
        public HmiCustomIntermediateTag Tag { get; set; }
        public int ArrayIndex { get; set; }
        public string ArrayFieldName { get; set; } = "customBool";
        public int ByteOffset { get; set; }
        public int BitOffset { get; set; } = -1;
        public string S7Address { get; set; } = string.Empty;
        public string HslAddress { get; set; } = string.Empty;
        public string WeintekAddressType { get; set; } = "DBnBit";
        public string WeintekAddress { get; set; } = string.Empty;
    }

    /// <summary>
    /// 单台 PLC 的完整 HMI 中间变量映射表与槽位分配快照
    /// </summary>
    public class HmiIntermediateMap
    {
        public int BridgeDbNumber { get; set; } = 300;
        public int CentralDbNumber { get; set; } = 100;
        public int RetainDbNumber { get; set; } = 150;
        public List<HmiIntermediateTagEntry> AllEntries { get; set; } = new List<HmiIntermediateTagEntry>();
        public List<HmiIoMonitorBinding> DiBindings { get; set; } = new List<HmiIoMonitorBinding>();
        public List<HmiIoMonitorBinding> DoBindings { get; set; } = new List<HmiIoMonitorBinding>();
        public List<HmiIoMonitorBinding> AiBindings { get; set; } = new List<HmiIoMonitorBinding>();
        public List<HmiIoMonitorBinding> AoBindings { get; set; } = new List<HmiIoMonitorBinding>();
        public List<HmiCylSlotBinding> CylSlots { get; set; } = new List<HmiCylSlotBinding>();
        public List<HmiCylSlotBinding> NozzleSlots { get; set; } = new List<HmiCylSlotBinding>();
        public List<HmiAxisSlotBinding> AxisSlots { get; set; } = new List<HmiAxisSlotBinding>();
        public List<HmiCustomTagBinding> CustomBindings { get; set; } = new List<HmiCustomTagBinding>();
        public List<PlcAlarmEntry> AlarmCatalog { get; set; } = new List<PlcAlarmEntry>();
    }

    /// <summary>
    /// HMI 中间变量与固定槽位分配服务（DB_HMI_Bridge [DB300] 非优化绝对偏移规范，全端零漂移！）
    /// 固定字节内存地图：
    ///   0..63      Sys           (64B)  系统总控、模式、急停、回原、产能节拍与心跳
    ///   64..95     IoMonitor.di  (32B)  256 路 DI 中间监控位 (DB300.DBX64.0..95.7)
    ///   96..127    IoMonitor.do  (32B)  256 路 DO 中间监控位 (DB300.DBX96.0..127.7)
    ///   128..191   IoMonitor.ai  (64B)  32 路 AI 中间监控字 (DB300.DBW128..190)
    ///   192..255   IoMonitor.ao  (64B)  32 路 AO 中间监控字 (DB300.DBW192..254)
    ///   256..287   IoMonitor.shd (32B)  256 路传感器屏蔽中间位
    ///   288..319   IoMonitor.rsv (32B)  IO 区预留对齐
    ///   320..919   CylSlots[1..50]   (50 × 12B = 600B)  气缸/夹爪/阀门固定槽位 CY01..CY50
    ///   920..1159  NozzleSlots[1..20](20 × 12B = 240B)  真空吸嘴固定槽位 NZ01..NZ20
    ///   1160..2439 AxisSlots[1..32]  (32 × 40B = 1280B) 电机/变频/伺服轴/机器人固定槽位 M01..M32
    ///   2440..2447 Custom.customBool (8B)   64 路用户自定义 Bool 中间变量
    ///   2448..2511 Custom.customInt  (64B)  32 路用户自定义 Int 中间变量
    ///   2512..2639 Custom.customReal (128B) 32 路用户自定义 Real 中间变量
    /// </summary>
    public static class HmiIntermediateMapService
    {
        public const int MaxCylSlots = 50;
        public const int MaxNozzleSlots = 20;
        public const int MaxAxisSlots = 32;
        public const int MaxDiSlots = 256;
        public const int MaxDoSlots = 256;
        public const int MaxAiSlots = 32;
        public const int MaxAoSlots = 32;

        public const int OffsetSys = 0;
        public const int OffsetDiBits = 64;
        public const int OffsetDoBits = 96;
        public const int OffsetAiRaw = 128;
        public const int OffsetAoRaw = 192;
        public const int OffsetDiShield = 256;
        public const int OffsetCylSlots = 320;
        public const int CylSlotStride = 12;
        public const int OffsetNozzleSlots = 920;
        public const int NozzleSlotStride = 12;
        public const int OffsetAxisSlots = 1160;
        public const int AxisSlotStride = 40;
        public const int OffsetCustomBool = 2440;
        public const int OffsetCustomInt = 2448;
        public const int OffsetCustomReal = 2512;
        public const int TotalBridgeBytes = 2640;

        public static HmiIntermediateMap BuildIntermediateMap(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (project.HmiFramework == null) project.HmiFramework = new HmiFrameworkConfig();

            int bridgeDb = TiaFolderLayout.HmiBridgeDbNumber(project);
            int centralDb = TiaFolderLayout.CentralDbNumber(project);
            int retainDb = TiaFolderLayout.ParamRetainDbNumber(project);

            var map = new HmiIntermediateMap
            {
                BridgeDbNumber = bridgeDb,
                CentralDbNumber = centralDb,
                RetainDbNumber = retainDb,
                AlarmCatalog = AlarmCatalogService.BuildAlarmCatalog(project, templates)
            };

            void AddBit(string slot, string name, string grp, string dir, string src, string interPath, int db, int b, int bit, string scr, string st, string dev, string cmt)
            {
                map.AllEntries.Add(new HmiIntermediateTagEntry
                {
                    SlotCode = slot,
                    TagName = name,
                    Group = grp,
                    DataType = "Bool",
                    Direction = dir,
                    PlcSourcePath = src,
                    IntermediateDbPath = interPath,
                    DbNumber = db,
                    ByteOffset = b,
                    BitOffset = bit,
                    S7AbsoluteAddress = $"DB{db}.DBX{b}.{bit}",
                    HslAddress = $"DB{db}.{b}.{bit}",
                    WeintekAddressType = "DBnBit",
                    WeintekAddress = $"{db}{b:D4}{bit}",
                    BoundScreenName = scr,
                    StationName = st,
                    DeviceName = dev,
                    Comment = cmt
                });
            }

            void AddWord(string slot, string name, string grp, string dtype, string dir, string src, string interPath, int db, int b, string scr, string st, string dev, string cmt)
            {
                bool is32 = string.Equals(dtype, "Real", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(dtype, "DInt", StringComparison.OrdinalIgnoreCase);
                string s7Prefix = is32 ? "DBD" : "DBW";
                map.AllEntries.Add(new HmiIntermediateTagEntry
                {
                    SlotCode = slot,
                    TagName = name,
                    Group = grp,
                    DataType = dtype,
                    Direction = dir,
                    PlcSourcePath = src,
                    IntermediateDbPath = interPath,
                    DbNumber = db,
                    ByteOffset = b,
                    BitOffset = -1,
                    S7AbsoluteAddress = $"DB{db}.{s7Prefix}{b}",
                    HslAddress = $"DB{db}.{b}",
                    WeintekAddressType = s7Prefix,
                    WeintekAddress = $"{db}{b:D4}",
                    BoundScreenName = scr,
                    StationName = st,
                    DeviceName = dev,
                    Comment = cmt
                });
            }

            // ---- 1. 系统总控中间区 (DB300 字节 0..31，严格桥接 DB100/DB_Sys/DB150) ----
            AddBit("SYS00", "HMI_Sys_CmdAuto", "系统总控", "HMI→PLC命令", "\"DB_CentralCtrl\".Mode.cmdAuto", "\"DB_HMI_Bridge\".Sys.cmdAuto", bridgeDb, 0, 0, "运行主页", "全线系统", "模式控制", "全线切换自动模式命令");
            AddBit("SYS01", "HMI_Sys_CmdManual", "系统总控", "HMI→PLC命令", "\"DB_CentralCtrl\".Mode.cmdManual", "\"DB_HMI_Bridge\".Sys.cmdManual", bridgeDb, 0, 1, "运行主页", "全线系统", "模式控制", "全线切换手动模式命令");
            AddBit("SYS02", "HMI_Sys_CmdStart", "系统总控", "HMI→PLC命令", "\"DB_CentralCtrl\".Mode.cmdStart", "\"DB_HMI_Bridge\".Sys.cmdStart", bridgeDb, 0, 2, "运行主页", "全线系统", "运行控制", "全线集中自动启动");
            AddBit("SYS03", "HMI_Sys_CmdStop", "系统总控", "HMI→PLC命令", "\"DB_CentralCtrl\".Mode.cmdStop", "\"DB_HMI_Bridge\".Sys.cmdStop", bridgeDb, 0, 3, "运行主页", "全线系统", "运行控制", "全线集中停止");
            AddBit("SYS04", "HMI_Sys_CmdPause", "系统总控", "HMI↔PLC双向", "\"DB_CentralCtrl\".Mode.cmdPause", "\"DB_HMI_Bridge\".Sys.cmdPause", bridgeDb, 0, 4, "运行主页", "全线系统", "运行控制", "全线暂停保持");
            AddBit("SYS05", "HMI_Sys_CmdResetAll", "系统总控", "HMI→PLC命令", "\"DB_CentralCtrl\".Mode.cmdResetAll", "\"DB_HMI_Bridge\".Sys.cmdResetAll", bridgeDb, 0, 5, "运行主页", "全线系统", "报警控制", "全线一键报警复位");
            AddBit("SYS06", "HMI_Sys_CmdHomeAll", "系统总控", "HMI→PLC命令", "\"DB_CentralCtrl\".Mode.cmdHomeAll", "\"DB_HMI_Bridge\".Sys.cmdHomeAll", bridgeDb, 0, 6, "运行主页", "全线系统", "回原控制", "全线一键回原点初始化");
            AddBit("SYS07", "HMI_Sys_CmdBuzzerMute", "系统总控", "HMI→PLC命令", "\"DB_Sys\".sys.cmdReset", "\"DB_HMI_Bridge\".Sys.cmdBuzzerMute", bridgeDb, 0, 7, "顶栏公共区", "全线系统", "声光报警", "蜂鸣器消音命令");
            AddBit("SYS08", "HMI_Sys_InAuto", "系统总控", "PLC→HMI只读", "\"DB_CentralCtrl\".Mode.inAuto", "\"DB_HMI_Bridge\".Sys.inAuto", bridgeDb, 1, 0, "运行主页", "全线系统", "状态指示", "当前处于自动模式");
            AddBit("SYS09", "HMI_Sys_InManual", "系统总控", "PLC→HMI只读", "\"DB_CentralCtrl\".Mode.inManual", "\"DB_HMI_Bridge\".Sys.inManual", bridgeDb, 1, 1, "运行主页", "全线系统", "状态指示", "当前处于手动模式");
            AddBit("SYS10", "HMI_Sys_AllReady", "系统总控", "PLC→HMI只读", "\"DB_CentralCtrl\".Mode.allReady", "\"DB_HMI_Bridge\".Sys.allReady", bridgeDb, 1, 2, "运行主页", "全线系统", "状态指示", "全线无故障就绪");
            AddBit("SYS11", "HMI_Sys_AllHomed", "系统总控", "PLC→HMI只读", "\"DB_CentralCtrl\".Mode.allHomed", "\"DB_HMI_Bridge\".Sys.allHomed", bridgeDb, 1, 3, "运行主页", "全线系统", "状态指示", "全线回原点已完成");
            AddBit("SYS12", "HMI_Sys_AnyAlarm", "系统总控", "PLC→HMI只读", "\"DB_CentralCtrl\".Mode.anyAlarm", "\"DB_HMI_Bridge\".Sys.anyAlarm", bridgeDb, 1, 4, "顶栏公共区", "全线系统", "状态指示", "全线综合报警闪烁标志");
            AddBit("SYS13", "HMI_Sys_AllRunning", "系统总控", "PLC→HMI只读", "\"DB_CentralCtrl\".Mode.allRunning", "\"DB_HMI_Bridge\".Sys.allRunning", bridgeDb, 1, 5, "运行主页", "全线系统", "状态指示", "全线自动运行中");
            AddBit("SYS14", "HMI_Sys_EStopOk", "系统总控", "PLC→HMI只读", "\"DB_CentralCtrl\".Mode.eStopOk", "\"DB_HMI_Bridge\".Sys.eStopOk", bridgeDb, 1, 6, "顶栏公共区", "全线系统", "安全回路", "急停安全回路正常");
            AddBit("SYS15", "HMI_Sys_CommHeart", "系统总控", "PLC→HMI只读", "\"DB_Sys\".sys.pulse1Hz", "\"DB_HMI_Bridge\".Sys.commHeartbeat", bridgeDb, 1, 7, "顶栏公共区", "全线系统", "通讯诊断", "PLC 1Hz 通讯心跳指示");
            AddWord("SYS_W0", "HMI_Sys_AlarmCount", "系统总控", "Int", "PLC→HMI只读", "\"DB_CentralCtrl\".Mode.activeAlarmCount", "\"DB_HMI_Bridge\".Sys.activeAlarmCount", bridgeDb, 2, "顶栏公共区", "全线系统", "报警统计", "当前活动报警总数");
            AddWord("SYS_W1", "HMI_Sys_RecipeId", "保持配方", "Int", "HMI↔PLC双向", "\"DB_Param_Retain\".Recipe.currentRecipeId", "\"DB_HMI_Bridge\".Sys.currentRecipeId", bridgeDb, 4, "参数配方页", "全线系统", "配方管理", "当前生效产品配方号 (1..16)");
            AddWord("SYS_W2", "HMI_Sys_GlobalSpeedPct", "保持配方", "Int", "HMI↔PLC双向", "\"DB_Param_Retain\".Recipe.globalSpeedPct", "\"DB_HMI_Bridge\".Sys.globalSpeedPct", bridgeDb, 6, "参数配方页", "全线系统", "速度倍率", "全线全局速度倍率 (10..100%)");
            AddWord("SYS_W3", "HMI_Sys_MachineState", "系统总控", "Int", "PLC→HMI只读", "\"DB_CentralCtrl\".Mode", "\"DB_HMI_Bridge\".Sys.machineStateCode", bridgeDb, 8, "运行主页", "全线系统", "状态码", "设备运行状态码 (0待机/1回原/2运行/3暂停/4报警)");
            AddWord("SYS_D0", "HMI_Sys_ProdTotal", "系统总控", "DInt", "PLC→HMI只读", "\"DB_HMI_Bridge\".Sys.prodTotalCount", "\"DB_HMI_Bridge\".Sys.prodTotalCount", bridgeDb, 12, "运行主页", "全线系统", "产能统计", "累计生产总数");
            AddWord("SYS_D1", "HMI_Sys_ProdOk", "系统总控", "DInt", "PLC→HMI只读", "\"DB_HMI_Bridge\".Sys.prodOkCount", "\"DB_HMI_Bridge\".Sys.prodOkCount", bridgeDb, 16, "运行主页", "全线系统", "产能统计", "良品计数 (OK)");
            AddWord("SYS_D2", "HMI_Sys_ProdNg", "系统总控", "DInt", "PLC→HMI只读", "\"DB_HMI_Bridge\".Sys.prodNgCount", "\"DB_HMI_Bridge\".Sys.prodNgCount", bridgeDb, 20, "运行主页", "全线系统", "产能统计", "不良品计数 (NG)");
            AddWord("SYS_R0", "HMI_Sys_CycleTime", "系统总控", "Real", "PLC→HMI只读", "\"DB_HMI_Bridge\".Sys.cycleTimeSec", "\"DB_HMI_Bridge\".Sys.cycleTimeSec", bridgeDb, 24, "运行主页", "全线系统", "产能统计", "当前单件节拍时间 (秒)");

            // ---- 2. IO 监控中间变量映射区 (严格从 DB_IO_StXX 映射至 DB300.IoMonitor，HMI 绝不碰物理 %I/%Q!) ----
            int diIdx = 0, doIdx = 0, aiIdx = 0, aoIdx = 0;
            foreach (var st in project.SubDevices)
            {
                string stP = TiaFolderLayout.Prefix(st);
                foreach (var act in st.Actuators)
                {
                    foreach (var pt in act.DiPoints)
                    {
                        if (diIdx >= MaxDiSlots) break;
                        int byteOff = OffsetDiBits + diIdx / 8;
                        int bitOff = diIdx % 8;
                        var b = new HmiIoMonitorBinding
                        {
                            SlotIndex = diIdx, Direction = IoDirection.DI, Station = st, Actuator = act, Point = pt,
                            ByteOffset = byteOff, BitOffset = bitOff,
                            S7Address = $"DB{bridgeDb}.DBX{byteOff}.{bitOff}",
                            HslAddress = $"DB{bridgeDb}.{byteOff}.{bitOff}",
                            WeintekAddress = $"{bridgeDb}{byteOff:D4}{bitOff}"
                        };
                        map.DiBindings.Add(b);
                        AddBit(b.SlotCode, $"HMI_{b.SlotCode}_{QuickIoAllocator.SanitizeIdentifier(pt.FieldName)}", "IO监控-DI", "PLC→HMI只读",
                            b.IsolatedDbPath, $"\"DB_HMI_Bridge\".IoMonitor.diBits[{diIdx}]", bridgeDb, byteOff, bitOff,
                            $"IO监控-输入页{(diIdx / 16) + 1}", st.Name, act.Name, $"{stP}:{pt.Comment}");
                        diIdx++;
                    }
                    foreach (var pt in act.DoPoints)
                    {
                        if (doIdx >= MaxDoSlots) break;
                        int byteOff = OffsetDoBits + doIdx / 8;
                        int bitOff = doIdx % 8;
                        var b = new HmiIoMonitorBinding
                        {
                            SlotIndex = doIdx, Direction = IoDirection.DO, Station = st, Actuator = act, Point = pt,
                            ByteOffset = byteOff, BitOffset = bitOff,
                            S7Address = $"DB{bridgeDb}.DBX{byteOff}.{bitOff}",
                            HslAddress = $"DB{bridgeDb}.{byteOff}.{bitOff}",
                            WeintekAddress = $"{bridgeDb}{byteOff:D4}{bitOff}"
                        };
                        map.DoBindings.Add(b);
                        AddBit(b.SlotCode, $"HMI_{b.SlotCode}_{QuickIoAllocator.SanitizeIdentifier(pt.FieldName)}", "IO监控-DO", "PLC→HMI只读",
                            b.IsolatedDbPath, $"\"DB_HMI_Bridge\".IoMonitor.doBits[{doIdx}]", bridgeDb, byteOff, bitOff,
                            $"IO监控-输出页{(doIdx / 16) + 1}", st.Name, act.Name, $"{stP}:{pt.Comment}");
                        doIdx++;
                    }
                    foreach (var pt in act.AiPoints)
                    {
                        if (aiIdx >= MaxAiSlots) break;
                        int byteOff = OffsetAiRaw + aiIdx * 2;
                        var b = new HmiIoMonitorBinding
                        {
                            SlotIndex = aiIdx, Direction = IoDirection.AI, Station = st, Actuator = act, Point = pt,
                            ByteOffset = byteOff, BitOffset = -1,
                            S7Address = $"DB{bridgeDb}.DBW{byteOff}",
                            HslAddress = $"DB{bridgeDb}.{byteOff}",
                            WeintekAddress = $"{bridgeDb}{byteOff:D4}"
                        };
                        map.AiBindings.Add(b);
                        AddWord(b.SlotCode, $"HMI_{b.SlotCode}_{QuickIoAllocator.SanitizeIdentifier(pt.FieldName)}", "IO监控-AI", "Int", "PLC→HMI只读",
                            b.IsolatedDbPath, $"\"DB_HMI_Bridge\".IoMonitor.aiRaw[{aiIdx}]", bridgeDb, byteOff,
                            "IO监控-模拟量页", st.Name, act.Name, $"{stP}:{pt.Comment}");
                        aiIdx++;
                    }
                    foreach (var pt in act.AoPoints)
                    {
                        if (aoIdx >= MaxAoSlots) break;
                        int byteOff = OffsetAoRaw + aoIdx * 2;
                        var b = new HmiIoMonitorBinding
                        {
                            SlotIndex = aoIdx, Direction = IoDirection.AO, Station = st, Actuator = act, Point = pt,
                            ByteOffset = byteOff, BitOffset = -1,
                            S7Address = $"DB{bridgeDb}.DBW{byteOff}",
                            HslAddress = $"DB{bridgeDb}.{byteOff}",
                            WeintekAddress = $"{bridgeDb}{byteOff:D4}"
                        };
                        map.AoBindings.Add(b);
                        AddWord(b.SlotCode, $"HMI_{b.SlotCode}_{QuickIoAllocator.SanitizeIdentifier(pt.FieldName)}", "IO监控-AO", "Int", "PLC→HMI只读",
                            b.IsolatedDbPath, $"\"DB_HMI_Bridge\".IoMonitor.aoRaw[{aoIdx}]", bridgeDb, byteOff,
                            "IO监控-模拟量页", st.Name, act.Name, $"{stP}:{pt.Comment}");
                        aoIdx++;
                    }
                }
            }

            // ---- 3. 气缸(CY01..50)、真空吸嘴(NZ01..20)、马达与伺服轴(M01..32) 固定步距槽位分配 ----
            int cylNo = 1, nzNo = 1, axisNo = 1;
            foreach (var st in project.SubDevices)
            {
                foreach (var act in st.Actuators)
                {
                    if (string.IsNullOrWhiteSpace(act.TemplateId) || templates == null ||
                        !templates.TryGetValue(act.TemplateId, out var tpl) || string.IsNullOrWhiteSpace(tpl.UdtName))
                        continue;

                    string udt = tpl.UdtName.Trim('"');
                    string tplId = tpl.Id ?? string.Empty;
                    string sym = QuickIoAllocator.SanitizeIdentifier(act.SymbolName);
                    string hmiSrc = $"\"{TiaFolderLayout.HmiDbName(st)}\".{sym}";

                    if (tplId.IndexOf("Vacuum", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (nzNo > MaxNozzleSlots) continue;
                        int baseOff = OffsetNozzleSlots + (nzNo - 1) * NozzleSlotStride;
                        var slot = new HmiCylSlotBinding { SlotIndex = nzNo, IsNozzle = true, BaseByteOffset = baseOff, Station = st, Actuator = act, Template = tpl };
                        map.NozzleSlots.Add(slot);
                        string prefix = slot.SlotCode;
                        AddBit(prefix, $"HMI_{prefix}_CmdVacOn", "吸嘴槽位(NZ)", "HMI→PLC命令", $"{hmiSrc}.cmdManualWork", $"\"DB_HMI_Bridge\".NozzleSlots[{nzNo}].cmdToWork", bridgeDb, baseOff, 0, "气缸与吸嘴页", st.Name, act.Name, $"{act.Name} 手动吸气");
                        AddBit(prefix, $"HMI_{prefix}_CmdBlow", "吸嘴槽位(NZ)", "HMI→PLC命令", $"{hmiSrc}.cmdManualHome", $"\"DB_HMI_Bridge\".NozzleSlots[{nzNo}].cmdToHome", bridgeDb, baseOff, 1, "气缸与吸嘴页", st.Name, act.Name, $"{act.Name} 手动破真空吹气");
                        AddBit(prefix, $"HMI_{prefix}_Shield", "吸嘴槽位(NZ)", "HMI↔PLC双向", $"{hmiSrc}.bypassSensor", $"\"DB_HMI_Bridge\".NozzleSlots[{nzNo}].shieldSensor", bridgeDb, baseOff, 2, "气缸与吸嘴页", st.Name, act.Name, $"{act.Name} 负压检测屏蔽");
                        AddBit(prefix, $"HMI_{prefix}_VacOk", "吸嘴槽位(NZ)", "PLC→HMI只读", $"{hmiSrc}.atWork", $"\"DB_HMI_Bridge\".NozzleSlots[{nzNo}].atWork", bridgeDb, baseOff + 1, 1, "气缸与吸嘴页", st.Name, act.Name, $"{act.Name} 负压吸附到位状态");
                        AddBit(prefix, $"HMI_{prefix}_Error", "吸嘴槽位(NZ)", "PLC→HMI只读", $"{hmiSrc}.error", $"\"DB_HMI_Bridge\".NozzleSlots[{nzNo}].hasError", bridgeDb, baseOff + 1, 2, "气缸与吸嘴页", st.Name, act.Name, $"{act.Name} 吸附超时故障");
                        nzNo++;
                    }
                    else if (udt.Equals("typeCylinderCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        if (cylNo > MaxCylSlots) continue;
                        int baseOff = OffsetCylSlots + (cylNo - 1) * CylSlotStride;
                        var slot = new HmiCylSlotBinding { SlotIndex = cylNo, IsNozzle = false, BaseByteOffset = baseOff, Station = st, Actuator = act, Template = tpl };
                        map.CylSlots.Add(slot);
                        string prefix = slot.SlotCode;
                        AddBit(prefix, $"HMI_{prefix}_CmdWork", "气缸槽位(CY)", "HMI→PLC命令", $"{hmiSrc}.cmdManualWork", $"\"DB_HMI_Bridge\".CylSlots[{cylNo}].cmdToWork", bridgeDb, baseOff, 0, $"气缸手动页{((cylNo - 1) / 8) + 1}", st.Name, act.Name, $"{act.Name} 手动动位/伸出");
                        AddBit(prefix, $"HMI_{prefix}_CmdHome", "气缸槽位(CY)", "HMI→PLC命令", $"{hmiSrc}.cmdManualHome", $"\"DB_HMI_Bridge\".CylSlots[{cylNo}].cmdToHome", bridgeDb, baseOff, 1, $"气缸手动页{((cylNo - 1) / 8) + 1}", st.Name, act.Name, $"{act.Name} 手动原位/缩回");
                        AddBit(prefix, $"HMI_{prefix}_Shield", "气缸槽位(CY)", "HMI↔PLC双向", $"{hmiSrc}.bypassSensor", $"\"DB_HMI_Bridge\".CylSlots[{cylNo}].shieldSensor", bridgeDb, baseOff, 2, $"气缸手动页{((cylNo - 1) / 8) + 1}", st.Name, act.Name, $"{act.Name} 磁性开关屏蔽");
                        AddBit(prefix, $"HMI_{prefix}_AtHome", "气缸槽位(CY)", "PLC→HMI只读", $"{hmiSrc}.atHome", $"\"DB_HMI_Bridge\".CylSlots[{cylNo}].atHome", bridgeDb, baseOff + 1, 0, $"气缸手动页{((cylNo - 1) / 8) + 1}", st.Name, act.Name, $"{act.Name} 原位到位指示");
                        AddBit(prefix, $"HMI_{prefix}_AtWork", "气缸槽位(CY)", "PLC→HMI只读", $"{hmiSrc}.atWork", $"\"DB_HMI_Bridge\".CylSlots[{cylNo}].atWork", bridgeDb, baseOff + 1, 1, $"气缸手动页{((cylNo - 1) / 8) + 1}", st.Name, act.Name, $"{act.Name} 动位到位指示");
                        AddBit(prefix, $"HMI_{prefix}_Error", "气缸槽位(CY)", "PLC→HMI只读", $"{hmiSrc}.error", $"\"DB_HMI_Bridge\".CylSlots[{cylNo}].hasError", bridgeDb, baseOff + 1, 2, $"气缸手动页{((cylNo - 1) / 8) + 1}", st.Name, act.Name, $"{act.Name} 动作超时/冲突故障");
                        cylNo++;
                    }
                    else if (udt.Equals("typeMotorCtrl", StringComparison.OrdinalIgnoreCase) ||
                             udt.Equals("typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase) ||
                             udt.Equals("typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase) ||
                             udt.Equals("typeRobotCtrl", StringComparison.OrdinalIgnoreCase))
                    {
                        if (axisNo > MaxAxisSlots) continue;
                        int baseOff = OffsetAxisSlots + (axisNo - 1) * AxisSlotStride;
                        bool isMotion = udt.Equals("typeServoAxisCtrl", StringComparison.OrdinalIgnoreCase) ||
                                        udt.Equals("typeMotionTelCtrl", StringComparison.OrdinalIgnoreCase);
                        var slot = new HmiAxisSlotBinding { SlotIndex = axisNo, BaseByteOffset = baseOff, Station = st, Actuator = act, Template = tpl, IsServoOrMotion = isMotion };
                        map.AxisSlots.Add(slot);
                        string prefix = slot.SlotCode;
                        string page = isMotion ? $"伺服轴调试页 ({prefix})" : "马达与变频控制页";
                        AddBit(prefix, $"HMI_{prefix}_CmdEnable", "马达与轴槽位(M)", "HMI↔PLC双向", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].cmdEnable", bridgeDb, baseOff, 0, page, st.Name, act.Name, $"{act.Name} 使能/启动");
                        AddBit(prefix, $"HMI_{prefix}_CmdHome", "马达与轴槽位(M)", "HMI→PLC命令", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].cmdHome", bridgeDb, baseOff, 1, page, st.Name, act.Name, $"{act.Name} 找原/回零");
                        AddBit(prefix, $"HMI_{prefix}_CmdJogFwd", "马达与轴槽位(M)", "HMI→PLC命令", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].cmdJogFwd", bridgeDb, baseOff, 2, page, st.Name, act.Name, $"{act.Name} 正向点动 JOG+");
                        AddBit(prefix, $"HMI_{prefix}_CmdJogRev", "马达与轴槽位(M)", "HMI→PLC命令", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].cmdJogRev", bridgeDb, baseOff, 3, page, st.Name, act.Name, $"{act.Name} 反向点动 JOG-");
                        AddBit(prefix, $"HMI_{prefix}_CmdMoveAbs", "马达与轴槽位(M)", "HMI→PLC命令", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].cmdMoveAbs", bridgeDb, baseOff, 4, page, st.Name, act.Name, $"{act.Name} 绝对定位触发");
                        AddBit(prefix, $"HMI_{prefix}_CmdStop", "马达与轴槽位(M)", "HMI→PLC命令", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].cmdStop", bridgeDb, baseOff, 5, page, st.Name, act.Name, $"{act.Name} 停止命令");
                        AddBit(prefix, $"HMI_{prefix}_Enabled", "马达与轴槽位(M)", "PLC→HMI只读", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].enabled", bridgeDb, baseOff + 1, 0, page, st.Name, act.Name, $"{act.Name} 运行中/已使能状态");
                        AddBit(prefix, $"HMI_{prefix}_Homed", "马达与轴槽位(M)", "PLC→HMI只读", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].homed", bridgeDb, baseOff + 1, 1, page, st.Name, act.Name, $"{act.Name} 原点建立完成");
                        AddBit(prefix, $"HMI_{prefix}_Error", "马达与轴槽位(M)", "PLC→HMI只读", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].hasError", bridgeDb, baseOff + 1, 4, page, st.Name, act.Name, $"{act.Name} 驱动/过载报警");
                        AddWord(prefix, $"HMI_{prefix}_ActPos", "马达与轴槽位(M)", "Real", "PLC→HMI只读", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].actPos", bridgeDb, baseOff + 8, page, st.Name, act.Name, $"{act.Name} 当前实时位置/频率");
                        AddWord(prefix, $"HMI_{prefix}_ActVel", "马达与轴槽位(M)", "Real", "PLC→HMI只读", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].actVel", bridgeDb, baseOff + 12, page, st.Name, act.Name, $"{act.Name} 当前实际速度");
                        AddWord(prefix, $"HMI_{prefix}_TargetPos", "马达与轴槽位(M)", "Real", "HMI↔PLC双向", hmiSrc, $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].targetPos", bridgeDb, baseOff + 20, page, st.Name, act.Name, $"{act.Name} 目标位置/设定速度");
                        if (isMotion)
                        {
                            AddWord(prefix, $"HMI_{prefix}_PointNo", "马达与轴槽位(M)", "Int", "HMI↔PLC双向", $"\"DB_Param_Retain\".{slot.StationPrefix}.{sym}.posTable", $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].selectedPointNo", bridgeDb, baseOff + 4, page, st.Name, act.Name, $"{act.Name} 当前示教点位号(1..16)");
                            AddBit(prefix, $"HMI_{prefix}_CmdTeach", "马达与轴槽位(M)", "HMI→PLC命令", $"\"DB_Param_Retain\".{slot.StationPrefix}.{sym}.posTable", $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].cmdTeachPoint", bridgeDb, baseOff + 6, 0, page, st.Name, act.Name, $"{act.Name} 一键示教写入当前位置");
                            AddWord(prefix, $"HMI_{prefix}_PointEditPos", "马达与轴槽位(M)", "Real", "PLC→HMI只读", $"\"DB_Param_Retain\".{slot.StationPrefix}.{sym}.posTable", $"\"DB_HMI_Bridge\".AxisSlots[{axisNo}].pointEditPos", bridgeDb, baseOff + 32, page, st.Name, act.Name, $"{act.Name} 当前选中点位已存坐标");
                        }
                        axisNo++;
                    }
                }
            }

            // ---- 4. 256 位精细离散报警区 (固定偏移 DB100.DBW10..DBW40) ----
            foreach (var alm in map.AlarmCatalog)
            {
                AddBit(alm.AlarmCode, $"HMI_{alm.AlarmCode}", "精细报警", "PLC→HMI只读",
                    $"\"DB_CentralCtrl\".Alarm.alarmWords[{alm.WordIndex}].%X{alm.BitInWord}",
                    $"\"DB_CentralCtrl\".Alarm.alarmWords[{alm.WordIndex}] (Bit{alm.BitInWord})",
                    centralDb, alm.S7ByteOffset, alm.S7BitOffset, "实时报警诊断页", alm.StationName, alm.DeviceName, alm.Message);
            }

            // ---- 5. 工程师自定义中间变量区 (DB300.Custom.customBool / customInt / customReal) ----
            int cBool = 0, cInt = 0, cReal = 0;
            if (project.HmiFramework.CustomIntermediateTags != null)
            {
                int customSeq = 1;
                foreach (var ct in project.HmiFramework.CustomIntermediateTags)
                {
                    if (ct == null || string.IsNullOrWhiteSpace(ct.Name)) continue;
                    string safeName = QuickIoAllocator.SanitizeIdentifier(ct.Name);
                    string dt = (ct.DataType ?? "Bool").Trim();
                    string src = string.IsNullOrWhiteSpace(ct.LinkedPlcSource) ? "(用户保护区自定义映射)" : ct.LinkedPlcSource.Trim();
                    string slotCode = $"USR{customSeq:D2}";
                    customSeq++;

                    if (dt.Equals("Real", StringComparison.OrdinalIgnoreCase))
                    {
                        if (cReal >= 32) continue;
                        int off = OffsetCustomReal + cReal * 4;
                        map.CustomBindings.Add(new HmiCustomTagBinding
                        {
                            Tag = ct, ArrayIndex = cReal, ArrayFieldName = "customReal", ByteOffset = off, BitOffset = -1,
                            S7Address = $"DB{bridgeDb}.DBD{off}", HslAddress = $"DB{bridgeDb}.{off}",
                            WeintekAddressType = "DBD", WeintekAddress = $"{bridgeDb}{off:D4}"
                        });
                        AddWord(slotCode, safeName, "自定义中间变量", "Real", ct.Direction, src,
                            $"\"DB_HMI_Bridge\".Custom.customReal[{cReal}]", bridgeDb, off, ct.BoundScreenName, "自定义", safeName, ct.Comment);
                        cReal++;
                    }
                    else if (dt.Equals("Int", StringComparison.OrdinalIgnoreCase))
                    {
                        if (cInt >= 32) continue;
                        int off = OffsetCustomInt + cInt * 2;
                        map.CustomBindings.Add(new HmiCustomTagBinding
                        {
                            Tag = ct, ArrayIndex = cInt, ArrayFieldName = "customInt", ByteOffset = off, BitOffset = -1,
                            S7Address = $"DB{bridgeDb}.DBW{off}", HslAddress = $"DB{bridgeDb}.{off}",
                            WeintekAddressType = "DBW", WeintekAddress = $"{bridgeDb}{off:D4}"
                        });
                        AddWord(slotCode, safeName, "自定义中间变量", "Int", ct.Direction, src,
                            $"\"DB_HMI_Bridge\".Custom.customInt[{cInt}]", bridgeDb, off, ct.BoundScreenName, "自定义", safeName, ct.Comment);
                        cInt++;
                    }
                    else
                    {
                        if (cBool >= 64) continue;
                        int off = OffsetCustomBool + cBool / 8;
                        int bit = cBool % 8;
                        map.CustomBindings.Add(new HmiCustomTagBinding
                        {
                            Tag = ct, ArrayIndex = cBool, ArrayFieldName = "customBool", ByteOffset = off, BitOffset = bit,
                            S7Address = $"DB{bridgeDb}.DBX{off}.{bit}", HslAddress = $"DB{bridgeDb}.{off}.{bit}",
                            WeintekAddressType = "DBnBit", WeintekAddress = $"{bridgeDb}{off:D4}{bit}"
                        });
                        AddBit(slotCode, safeName, "自定义中间变量", ct.Direction, src,
                            $"\"DB_HMI_Bridge\".Custom.customBool[{cBool}]", bridgeDb, off, bit, ct.BoundScreenName, "自定义", safeName, ct.Comment);
                        cBool++;
                    }
                }
            }

            return map;
        }

        /// <summary>
        /// 导出《中间变量与IO隔离映射总表.xlsx》供 PLC 工程师与 HMI 工程师共同核对
        /// </summary>
        public static void ExportIntermediateMapWorkbook(
            PlcProjectConfig project,
            HmiIntermediateMap map,
            string xlsxOutputPath)
        {
            var rows = new List<List<string>>
            {
                new List<string>
                {
                    "槽位编号", "中间变量名", "分组", "数据类型", "交互方向",
                    "PLC 隔离源路径 (零物理IO)", "HMI 中间桥接路径 (DB300/DB100)",
                    "S7 绝对地址", "Hsl 地址", "威纶通类型", "威纶通地址",
                    "绑定 HMI 页面", "所属工位", "所属设备", "中文说明"
                }
            };
            foreach (var e in map.AllEntries)
            {
                rows.Add(new List<string>
                {
                    e.SlotCode, e.TagName, e.Group, e.DataType, e.Direction,
                    e.PlcSourcePath, e.IntermediateDbPath,
                    e.S7AbsoluteAddress, e.HslAddress, e.WeintekAddressType, e.WeintekAddress,
                    e.BoundScreenName, e.StationName, e.DeviceName, e.Comment
                });
            }

            var sheets = new List<KeyValuePair<string, List<List<string>>>>
            {
                new KeyValuePair<string, List<List<string>>>("HMI中间变量总表", rows)
            };
            SimpleXlsxCodec.WriteWorkbook(xlsxOutputPath, sheets);
        }
    }
}
