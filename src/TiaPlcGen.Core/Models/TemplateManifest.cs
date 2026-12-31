using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace TiaPlcGen.Core.Models
{
    /// <summary>
    /// FB 引脚绑定来源类型
    /// </summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public enum PinBindKind
    {
        /// <summary>绑定系统级公共信号（如 sysAutoMode, sysManualMode, sysReset, eStopOk）</summary>
        SystemSignal,
        /// <summary>绑定本执行器的某个 IO 槽位（按 Role 匹配 DB_IO 镜像变量）</summary>
        IoSlot,
        /// <summary>绑定 DB_HMI_Actuators 中对应的 HMI 控制/状态结构体实例</summary>
        HmiStruct,
        /// <summary>绑定固定常量或参数字面量（如 T#3S, 0.0, 100.0）</summary>
        Constant,
        /// <summary>绑定本执行器点位的工程量下限或上限（ScaleMin / ScaleMax）</summary>
        IoScaleLimit
    }

    /// <summary>
    /// FB 引脚方向
    /// </summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public enum FbPinSection
    {
        Input,
        Output,
        InOut
    }

    /// <summary>
    /// 开放式外部执行器模板清单（对应 ./Templates/***/manifest.json）
    /// 用户可直接在外部文件夹新增或通过界面从博途导出的 .scl / .xml 自动生成
    /// </summary>
    public class ActuatorTemplate
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = "通用执行器";
        public string Description { get; set; } = string.Empty;
        public bool IsBuiltIn { get; set; }
        /// <summary>是否为工业通讯协议类标准模板（归类在模板库「工业通讯协议」分层）</summary>
        public bool IsCommProtocol { get; set; }

        /// <summary>该标准模板内置支持的控制方法标签列表（如：正反点动、绝对定位、回原点、多段速等）</summary>
        public List<string> SupportedMethods { get; set; } = new List<string>();

        /// <summary>博途中的标准功能块名称，如 FB_CylinderDouble</summary>
        public string FbName { get; set; } = string.Empty;

        /// <summary>配套在 DB_HMI_Actuators 中实例化的 UDT 名称，如 typeCylinderCtrl（为空则不生成 HMI 结构体）</summary>
        public string UdtName { get; set; } = string.Empty;

        /// <summary>该 UDT 在非优化 DB（S7_Optimized_Access = FALSE）中占用的固定字节大小（偶数字节对齐），用于计算 HslCommunication S7 绝对偏移</summary>
        public int NonOptimizedByteSize { get; set; } = 12;

        /// <summary>非优化 DB 内部关键调试字段相对本执行器起始地址的偏移说明（供 HslCommunication 在线联调面板自动读写）</summary>
        public HmiDebugOffsetMap DebugOffsets { get; set; } = new HmiDebugOffsetMap();

        /// <summary>选择该模板时自动创建的标准 DI 槽位</summary>
        public List<TemplateIoSlot> DiSlots { get; set; } = new List<TemplateIoSlot>();
        /// <summary>选择该模板时自动创建的标准 DO 槽位</summary>
        public List<TemplateIoSlot> DoSlots { get; set; } = new List<TemplateIoSlot>();
        /// <summary>选择该模板时自动创建的标准 AI 槽位</summary>
        public List<TemplateIoSlot> AiSlots { get; set; } = new List<TemplateIoSlot>();
        /// <summary>选择该模板时自动创建的标准 AO 槽位</summary>
        public List<TemplateIoSlot> AoSlots { get; set; } = new List<TemplateIoSlot>();

        /// <summary>功能块调用时的引脚连接规则列表</summary>
        public List<TemplatePinMapping> PinMappings { get; set; } = new List<TemplatePinMapping>();

        /// <summary>工站综合报警汇总表达式（相对于 DB_HMI_Actuators 中该实例的字段路径，如 "error"）</summary>
        public string ErrorStatusField { get; set; } = "error";

        /// <summary>模板所在目录路径（运行时填充）</summary>
        [JsonIgnore]
        public string DirectoryPath { get; set; } = string.Empty;

        /// <summary>配套 UDT 的 SCL 源码（从模板目录下的 udt.scl 读取）</summary>
        [JsonIgnore]
        public string UdtSclContent { get; set; } = string.Empty;

        /// <summary>标准 FB 的 SCL 源码（从模板目录下的 fb.scl 读取）</summary>
        [JsonIgnore]
        public string FbSclContent { get; set; } = string.Empty;

        /// <summary>可选：标准 FB 的梯形图 SimaticML XML 源码（从模板目录下的 fb_lad.xml 读取）</summary>
        [JsonIgnore]
        public string FbLadXmlContent { get; set; } = string.Empty;
    }

    /// <summary>
    /// 模板预定义的 IO 槽位
    /// </summary>
    public class TemplateIoSlot
    {
        public string Role { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Suffix { get; set; } = string.Empty;
        public string DataType { get; set; } = "Bool";
    }

    /// <summary>
    /// 功能块单个引脚的自动连线规则
    /// </summary>
    public class TemplatePinMapping
    {
        public string PinName { get; set; } = string.Empty;
        public FbPinSection Section { get; set; } = FbPinSection.Input;
        public string DataType { get; set; } = "Bool";
        public PinBindKind BindKind { get; set; } = PinBindKind.Constant;

        /// <summary>
        /// 当 BindKind = SystemSignal 时：autoMode / manualMode / reset / eStopOk；
        /// 当 BindKind = IoSlot 时：对应槽位的 Role 名（如 homeSensor）；
        /// 当 BindKind = IoScaleLimit 时：Role:Min 或 Role:Max；
        /// 当 BindKind = Constant 时：字面量常量（如 FALSE, 0, T#5S）
        /// </summary>
        public string SourceKey { get; set; } = string.Empty;

        public string Comment { get; set; } = string.Empty;
    }

    /// <summary>
    /// 供 HslCommunication 在线调试台使用的 UDT 内部相对位/字节偏移映射
    /// </summary>
    public class HmiDebugOffsetMap
    {
        /// <summary>手动正向/动位/启动命令位偏移（如 "0.0" 表示 +0字节 第0位）</summary>
        public string CmdManualWorkBit { get; set; } = "0.0";
        /// <summary>手动反向/原位/停止命令位偏移（如 "0.1"）</summary>
        public string CmdManualHomeBit { get; set; } = "0.1";
        /// <summary>原位到位/就绪状态位偏移（如 "2.0"）</summary>
        public string StatusHomeBit { get; set; } = "2.0";
        /// <summary>动位到位/运行状态位偏移（如 "2.1"）</summary>
        public string StatusWorkBit { get; set; } = "2.1";
        /// <summary>故障报警状态位偏移（如 "2.2"）</summary>
        public string StatusErrorBit { get; set; } = "2.2";
        /// <summary>故障代码或实时数值字节偏移（如 4 表示 +4字节 Int/Real），-1 表示无</summary>
        public int ValueByteOffset { get; set; } = 4;
        public string ValueDataType { get; set; } = "Int";
    }
}
