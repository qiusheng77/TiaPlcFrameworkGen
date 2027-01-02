using System;
using System.Collections.Generic;

namespace TiaPlcGen.Core.Models
{
    /// <summary>
    /// 内置主流工业 HMI 框架风格模板（均严格采用中间变量隔离绑定，绝不直连物理 IO）
    /// </summary>
    public enum HmiTemplateStyle
    {
        /// <summary>经典非标多页工业框架（参考 HMI框架V2.0：顶栏状态+底栏导航、CY/NZ/M固定槽位、IO矩阵翻页、26列报警、维护保养）</summary>
        ClassicNonStandardMultiPage,
        /// <summary>深色现代中控 SCADA 大屏风（适合 1280x800 / 1920x1080 宽屏 cMT-X 与工控机）</summary>
        DarkModernScada,
        /// <summary>精益紧凑 7/10 寸单机小屏框架（800x480 / 1024x600 大按键防误触布局）</summary>
        CompactLeanPanel,
        /// <summary>多工位产线 OEE 看板框架（分栏工位卡片、产能节拍良率、回原与互锁总览）</summary>
        MultiStationLineDashboard
    }

    /// <summary>
    /// 常见工业触摸屏 / 工控机分辨率预设
    /// </summary>
    public enum HmiResolutionPreset
    {
        Res800x480,
        Res1024x600,
        Res1024x768,
        Res1280x800,
        Res1920x1080
    }

    /// <summary>
    /// 8 大标准工业 HMI 页面启用开关
    /// </summary>
    public class HmiScreenSelection
    {
        public bool HomeOverview { get; set; } = true;
        public bool StationManual { get; set; } = true;
        public bool CylinderNozzle { get; set; } = true;
        public bool MotorServoAxis { get; set; } = true;
        public bool IoMonitorMatrix { get; set; } = true;
        public bool AlarmDiagnostic { get; set; } = true;
        public bool RecipeParameter { get; set; } = true;
        public bool MaintenanceSystem { get; set; } = true;
    }

    /// <summary>
    /// 工程师自定义中间变量条目（编译至 DB_HMI_Bridge [DB300].Custom，与 HMI 控件解耦绑定）
    /// </summary>
    public class HmiCustomIntermediateTag
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Name { get; set; } = "HMI_CustomVar01";
        /// <summary>支持 Bool / Int / Real</summary>
        public string DataType { get; set; } = "Bool";
        /// <summary>PLC→HMI只读 / HMI↔PLC双向 / HMI→PLC命令</summary>
        public string Direction { get; set; } = "HMI↔PLC双向";
        /// <summary>可选：关联的 PLC 内部隔离变量路径（如 "DB_IO_St01".DigIn.xxx，严禁直填物理 %I/%Q）</summary>
        public string LinkedPlcSource { get; set; } = string.Empty;
        public string BoundScreenName { get; set; } = "运行主页";
        public string InitialValue { get; set; } = "0";
        public string Unit { get; set; } = string.Empty;
        public string Comment { get; set; } = "用户自定义中间变量";
    }

    /// <summary>
    /// 单台 PLC 配套的人机面板（HMI）框架与中间变量桥接配置
    /// </summary>
    public class HmiFrameworkConfig
    {
        public HmiTemplateStyle TemplateStyle { get; set; } = HmiTemplateStyle.ClassicNonStandardMultiPage;
        public HmiResolutionPreset Resolution { get; set; } = HmiResolutionPreset.Res1024x600;
        /// <summary>HMI 统一中间变量桥接块编号（默认 DB300，非优化固定偏移，彻底与物理 IO 隔离）</summary>
        public int BridgeDbNumber { get; set; } = 300;
        public string PanelTitle { get; set; } = string.Empty;
        public string WeintekDeviceName { get; set; } = "S7-1200";
        /// <summary>可选：用户本地挂载的威纶通 .emtp / .cmtp 母版工程路径（导出时自动拷贝到输出包中，不进入开源仓库）</summary>
        public string LocalEmtpTemplatePath { get; set; } = string.Empty;
        public HmiScreenSelection Screens { get; set; } = new HmiScreenSelection();
        public List<HmiCustomIntermediateTag> CustomIntermediateTags { get; set; } = new List<HmiCustomIntermediateTag>();

        public static void GetResolutionPixels(HmiResolutionPreset preset, out int width, out int height)
        {
            switch (preset)
            {
                case HmiResolutionPreset.Res800x480: width = 800; height = 480; break;
                case HmiResolutionPreset.Res1024x768: width = 1024; height = 768; break;
                case HmiResolutionPreset.Res1280x800: width = 1280; height = 800; break;
                case HmiResolutionPreset.Res1920x1080: width = 1920; height = 1080; break;
                default: width = 1024; height = 600; break;
            }
        }

        public static string GetStyleDisplayName(HmiTemplateStyle style)
        {
            switch (style)
            {
                case HmiTemplateStyle.DarkModernScada: return "深色现代中控 SCADA 大屏风";
                case HmiTemplateStyle.CompactLeanPanel: return "精益紧凑 7/10 寸单机小屏框架";
                case HmiTemplateStyle.MultiStationLineDashboard: return "多工位产线 OEE 看板框架";
                default: return "经典非标多页工业框架 (CY/NZ/M 槽位)";
            }
        }

        public static string GetStyleDescription(HmiTemplateStyle style)
        {
            switch (style)
            {
                case HmiTemplateStyle.DarkModernScada:
                    return "深空蓝高对比工业视觉，适合 1280×800 / 1920×1080 威纶通 cMT-X 宽屏与工控机，重点突出设备状态与实时报警横幅。";
                case HmiTemplateStyle.CompactLeanPanel:
                    return "专为 800×480 / 1024×600 紧凑型触摸屏优化的大按钮防误触布局，常用操作两步直达，适合单机小型非标设备。";
                case HmiTemplateStyle.MultiStationLineDashboard:
                    return "按工位分栏卡片总览、产能良率 OEE 节拍统计、工位互锁与一键回原全局可视化，适合多工位联动产线。";
                default:
                    return "融合行业成熟非标触屏范式（CY01~50气缸/NZ01~20吸嘴/M01~32轴与10点位/分页IO矩阵/26列报警/保养维护），换机仅需导入标签表。";
            }
        }
    }
}
