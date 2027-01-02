using System;
using System.Collections.Generic;
using System.Linq;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Models
{
    /// <summary>
    /// 独立可运行工控触屏程序（TiaPlcGen.HmiRuntime.exe）的标准工程清单模型（保存为 hmi_project.json）。
    /// 严格遵循「中间变量隔离」原则：全部读写地址均指向 DB_HMI_Bridge [DB300]、DB_CentralCtrl [DB100] 与 DB_Param_Retain [DB150]，
    /// 绝不直接触碰任何真实物理 %I / %Q！
    /// </summary>
    public class HmiRuntimeProjectModel
    {
        public string SchemaVersion { get; set; } = "1.0";
        public string GeneratorVersion { get; set; } = AppBranding.Version;
        public string SupportTag { get; set; } = AppBranding.SupportTag;
        public string GeneratedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        public string PlcName { get; set; } = "PLC_01";
        public string CpuModel { get; set; } = "CPU 1214C DC/DC/DC";
        public string PlcIpAddress { get; set; } = "192.168.0.10";
        public byte Rack { get; set; } = 0;
        public byte Slot { get; set; } = 1;

        public int BridgeDbNumber { get; set; } = 300;
        public int CentralDbNumber { get; set; } = 100;
        public int RetainDbNumber { get; set; } = 150;

        public string PanelTitle { get; set; } = "S7-1200 工业人机监控系统";
        public HmiTemplateStyle TemplateStyle { get; set; } = HmiTemplateStyle.ClassicNonStandardMultiPage;
        public HmiResolutionPreset Resolution { get; set; } = HmiResolutionPreset.Res1024x600;
        public int WindowWidth { get; set; } = 1024;
        public int WindowHeight { get; set; } = 600;

        public List<HmiRuntimeStationItem> Stations { get; set; } = new List<HmiRuntimeStationItem>();
        public List<HmiRuntimeCylSlotItem> CylSlots { get; set; } = new List<HmiRuntimeCylSlotItem>();
        public List<HmiRuntimeCylSlotItem> NozzleSlots { get; set; } = new List<HmiRuntimeCylSlotItem>();
        public List<HmiRuntimeAxisSlotItem> AxisSlots { get; set; } = new List<HmiRuntimeAxisSlotItem>();
        public List<HmiRuntimeIoItem> DiPoints { get; set; } = new List<HmiRuntimeIoItem>();
        public List<HmiRuntimeIoItem> DoPoints { get; set; } = new List<HmiRuntimeIoItem>();
        public List<HmiRuntimeIoItem> AiPoints { get; set; } = new List<HmiRuntimeIoItem>();
        public List<HmiRuntimeIoItem> AoPoints { get; set; } = new List<HmiRuntimeIoItem>();
        public List<HmiRuntimeAlarmItem> Alarms { get; set; } = new List<HmiRuntimeAlarmItem>();
        public List<HmiRuntimeCustomTagItem> CustomTags { get; set; } = new List<HmiRuntimeCustomTagItem>();
    }

    public class HmiRuntimeStationItem
    {
        public string Prefix { get; set; } = "St01";
        public string Name { get; set; } = "工位1";
        public string IoDbName { get; set; } = "DB_IO_St01";
        public string HmiDbName { get; set; } = "DB_HMI_St01";
        public string HomingFbName { get; set; } = "FB_St01_Homing";
        public string InterlockFcName { get; set; } = "FC_St01_Interlock";
        public int ActuatorCount { get; set; }
    }

    public class HmiRuntimeCylSlotItem
    {
        public int SlotIndex { get; set; }
        public string SlotCode { get; set; } = "CY01";
        public bool IsNozzle { get; set; }
        public int BaseByteOffset { get; set; }
        public string StationName { get; set; } = string.Empty;
        public string ActuatorName { get; set; } = string.Empty;
        public string HmiDbPath { get; set; } = string.Empty;
    }

    public class HmiRuntimeAxisSlotItem
    {
        public int SlotIndex { get; set; }
        public string SlotCode { get; set; } = "M01";
        public int BaseByteOffset { get; set; }
        public string StationName { get; set; } = string.Empty;
        public string ActuatorName { get; set; } = string.Empty;
        public string HmiDbPath { get; set; } = string.Empty;
        public string UdtName { get; set; } = string.Empty;
        public bool IsServoOrMotion { get; set; }
        public List<string> PointLabels { get; set; } = new List<string>();
    }

    public class HmiRuntimeIoItem
    {
        public int SlotIndex { get; set; }
        public string SlotCode { get; set; } = string.Empty;
        public string Direction { get; set; } = "DI";
        public int ByteOffset { get; set; }
        public int BitOffset { get; set; } = -1;
        public string S7Address { get; set; } = string.Empty;
        public string IsolatedDbPath { get; set; } = string.Empty;
        public string StationName { get; set; } = string.Empty;
        public string ActuatorName { get; set; } = string.Empty;
        public string Comment { get; set; } = string.Empty;
    }

    public class HmiRuntimeAlarmItem
    {
        public int BitIndex { get; set; }
        public string AlarmCode { get; set; } = "ALM_000";
        public int S7ByteOffset { get; set; }
        public int S7BitOffset { get; set; }
        public string S7Address { get; set; } = string.Empty;
        public string StationName { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string Severity { get; set; } = "高(停机)";
        public string Message { get; set; } = string.Empty;
    }

    public class HmiRuntimeCustomTagItem
    {
        public string SlotCode { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string DataType { get; set; } = "Bool";
        public string Direction { get; set; } = "HMI↔PLC双向";
        public int ByteOffset { get; set; }
        public int BitOffset { get; set; } = -1;
        public string S7Address { get; set; } = string.Empty;
        public string HslAddress { get; set; } = string.Empty;
        public string LinkedPlcSource { get; set; } = string.Empty;
        public string Comment { get; set; } = string.Empty;
    }

    /// <summary>
    /// 从 PLC 配置与中间变量映射表一键编译生成独立触屏运行清单 hmi_project.json
    /// </summary>
    public static class HmiRuntimeProjectBuilder
    {
        private static readonly string[] DefaultPointNames =
        {
            "P01 待机位", "P02 取料位", "P03 放料位", "P04 视觉拍照位", "P05 装配压合位",
            "P06 复检位", "P07 良品下料位", "P08 不良品排料位", "P09 维护安全位", "P10 备用点位"
        };

        public static HmiRuntimeProjectModel Build(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates,
            HmiIntermediateMap prebuiltMap = null)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            var cfg = project.HmiFramework ?? (project.HmiFramework = new HmiFrameworkConfig());
            var map = prebuiltMap ?? HmiIntermediateMapService.BuildIntermediateMap(project, templates);
            HmiFrameworkConfig.GetResolutionPixels(cfg.Resolution, out int w, out int h);

            var model = new HmiRuntimeProjectModel
            {
                GeneratorVersion = AppBranding.Version,
                SupportTag = AppBranding.SupportTag,
                GeneratedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                PlcName = project.ProjectName,
                CpuModel = project.CpuModel,
                PlcIpAddress = string.IsNullOrWhiteSpace(project.PlcIpAddress) ? "192.168.0.10" : project.PlcIpAddress.Trim(),
                Rack = 0,
                Slot = 1,
                BridgeDbNumber = map.BridgeDbNumber,
                CentralDbNumber = map.CentralDbNumber,
                RetainDbNumber = map.RetainDbNumber,
                PanelTitle = string.IsNullOrWhiteSpace(cfg.PanelTitle) ? $"{project.ProjectName} 人机监控系统" : cfg.PanelTitle.Trim(),
                TemplateStyle = cfg.TemplateStyle,
                Resolution = cfg.Resolution,
                WindowWidth = w,
                WindowHeight = h
            };

            foreach (var st in project.SubDevices)
            {
                model.Stations.Add(new HmiRuntimeStationItem
                {
                    Prefix = TiaFolderLayout.Prefix(st),
                    Name = st.Name,
                    IoDbName = TiaFolderLayout.IoDbName(st),
                    HmiDbName = TiaFolderLayout.HmiDbName(st),
                    HomingFbName = TiaFolderLayout.HomingFbName(st),
                    InterlockFcName = TiaFolderLayout.InterlockFcName(st),
                    ActuatorCount = st.Actuators.Count
                });
            }

            foreach (var c in map.CylSlots)
            {
                model.CylSlots.Add(new HmiRuntimeCylSlotItem
                {
                    SlotIndex = c.SlotIndex,
                    SlotCode = c.SlotCode,
                    IsNozzle = false,
                    BaseByteOffset = c.BaseByteOffset,
                    StationName = c.Station?.Name ?? string.Empty,
                    ActuatorName = c.Actuator?.Name ?? string.Empty,
                    HmiDbPath = c.HmiDbPath
                });
            }

            foreach (var n in map.NozzleSlots)
            {
                model.NozzleSlots.Add(new HmiRuntimeCylSlotItem
                {
                    SlotIndex = n.SlotIndex,
                    SlotCode = n.SlotCode,
                    IsNozzle = true,
                    BaseByteOffset = n.BaseByteOffset,
                    StationName = n.Station?.Name ?? string.Empty,
                    ActuatorName = n.Actuator?.Name ?? string.Empty,
                    HmiDbPath = n.HmiDbPath
                });
            }

            foreach (var a in map.AxisSlots)
            {
                model.AxisSlots.Add(new HmiRuntimeAxisSlotItem
                {
                    SlotIndex = a.SlotIndex,
                    SlotCode = a.SlotCode,
                    BaseByteOffset = a.BaseByteOffset,
                    StationName = a.Station?.Name ?? string.Empty,
                    ActuatorName = a.Actuator?.Name ?? string.Empty,
                    HmiDbPath = a.HmiDbPath,
                    UdtName = (a.Template?.UdtName ?? string.Empty).Trim('"'),
                    IsServoOrMotion = a.IsServoOrMotion,
                    PointLabels = DefaultPointNames.ToList()
                });
            }

            void CopyIo(List<HmiIoMonitorBinding> src, List<HmiRuntimeIoItem> dst)
            {
                foreach (var b in src)
                {
                    dst.Add(new HmiRuntimeIoItem
                    {
                        SlotIndex = b.SlotIndex,
                        SlotCode = b.SlotCode,
                        Direction = b.Direction.ToString(),
                        ByteOffset = b.ByteOffset,
                        BitOffset = b.BitOffset,
                        S7Address = b.S7Address,
                        IsolatedDbPath = b.IsolatedDbPath,
                        StationName = b.Station?.Name ?? string.Empty,
                        ActuatorName = b.Actuator?.Name ?? string.Empty,
                        Comment = b.Point?.Comment ?? string.Empty
                    });
                }
            }
            CopyIo(map.DiBindings, model.DiPoints);
            CopyIo(map.DoBindings, model.DoPoints);
            CopyIo(map.AiBindings, model.AiPoints);
            CopyIo(map.AoBindings, model.AoPoints);

            foreach (var alm in map.AlarmCatalog)
            {
                model.Alarms.Add(new HmiRuntimeAlarmItem
                {
                    BitIndex = alm.BitIndex,
                    AlarmCode = alm.AlarmCode,
                    S7ByteOffset = alm.S7ByteOffset,
                    S7BitOffset = alm.S7BitOffset,
                    S7Address = alm.S7AbsoluteBitAddress,
                    StationName = alm.StationName,
                    DeviceName = alm.DeviceName,
                    Severity = alm.Severity,
                    Message = alm.Message
                });
            }

            int seq = 1;
            foreach (var cb in map.CustomBindings)
            {
                model.CustomTags.Add(new HmiRuntimeCustomTagItem
                {
                    SlotCode = $"USR{seq++:D2}",
                    Name = cb.Tag.Name,
                    DataType = cb.Tag.DataType,
                    Direction = cb.Tag.Direction,
                    ByteOffset = cb.ByteOffset,
                    BitOffset = cb.BitOffset,
                    S7Address = cb.S7Address,
                    HslAddress = cb.HslAddress,
                    LinkedPlcSource = cb.Tag.LinkedPlcSource,
                    Comment = cb.Tag.Comment
                });
            }

            return model;
        }
    }
}
