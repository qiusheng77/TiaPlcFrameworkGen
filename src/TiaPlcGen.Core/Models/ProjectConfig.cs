using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace TiaPlcGen.Core.Models
{
    [JsonConverter(typeof(StringEnumConverter))]
    public enum TiaVersion
    {
        V16,
        V17,
        V18,
        V19,
        V20,
        V21
    }

    [JsonConverter(typeof(StringEnumConverter))]
    public enum CodeGenMode
    {
        /// <summary>全套标准 SCL 源码</summary>
        AllScl,
        /// <summary>混合模式：底层标准 FB 用 SCL，IO 映射与顶层工位调用块生成原生 LAD 梯形图</summary>
        HybridSclLad,
        /// <summary>全套梯形图 LAD</summary>
        AllLad
    }

    [JsonConverter(typeof(StringEnumConverter))]
    public enum IoDirection
    {
        DI,
        DO,
        AI,
        AO
    }

    /// <summary>
    /// 顶层多 PLC 产线工程配置（一个博途 .ap 项目内可创建并管理多台 PLC 控制器！）
    /// </summary>
    public class PlcSolutionConfig
    {
        public string SolutionName { get; set; } = "S71200_模块化产线标准工程";
        public TiaVersion TargetTiaVersion { get; set; } = TiaVersion.V21;
        public CodeGenMode GenerationMode { get; set; } = CodeGenMode.AllScl;
        public bool PreserveExistingSequenceBlocks { get; set; } = true;

        /// <summary>工程中包含的多台 PLC 站点列表</summary>
        public List<PlcProjectConfig> Plcs { get; set; } = new List<PlcProjectConfig>();

        /// <summary>
        /// 极简默认起步模板（1 台 PLC -> 1 个工位 -> 1 台示例设备，界面干净清爽，其余按需自由添加）
        /// </summary>
        public static PlcSolutionConfig CreateMinimalStarterSolution()
        {
            var sol = new PlcSolutionConfig
            {
                SolutionName = "S71200_标准程序框架",
                TargetTiaVersion = TiaVersion.V21,
                GenerationMode = CodeGenMode.AllScl
            };

            var plc = new PlcProjectConfig
            {
                Id = "plc_01",
                ProjectName = "PLC_01",
                TargetTiaVersion = sol.TargetTiaVersion,
                GenerationMode = sol.GenerationMode,
                CpuModel = "CPU 1214C DC/DC/DC",
                CpuOrderNumber = "6ES7 214-1AG40-0XB0/V4.4",
                PlcIpAddress = "192.168.0.10",
                HmiDbBaseNumber = 100
            };

            var st1 = new SubDeviceConfig
            {
                Id = "sub_01",
                Name = "工位1",
                Description = "默认起步工位模块",
                CodePrefix = "St01",
                GenerateSequenceBlock = true
            };

            st1.Actuators.Add(new ActuatorConfig
            {
                Id = "act_01",
                Name = "示例气缸",
                SymbolName = "Cyl_01",
                TemplateId = "CylinderDouble",
                DiPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DI, Role = "homeSensor", FieldName = "Cyl_01_Home", DataType = "Bool", Comment = "示例气缸-原位开关" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "workSensor", FieldName = "Cyl_01_Work", DataType = "Bool", Comment = "示例气缸-动位开关" }
                },
                DoPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DO, Role = "homeValve", FieldName = "Cyl_01_ToHome", DataType = "Bool", Comment = "示例气缸-原位电磁阀" },
                    new IoPointConfig { Direction = IoDirection.DO, Role = "workValve", FieldName = "Cyl_01_ToWork", DataType = "Bool", Comment = "示例气缸-动位电磁阀" }
                }
            });

            plc.SubDevices.Add(st1);
            sol.Plcs.Add(plc);
            return sol;
        }

        public static PlcSolutionConfig CreateSampleSolution()
        {
            var sol = new PlcSolutionConfig
            {
                SolutionName = "S71200_双PLC产线标准框架",
                TargetTiaVersion = TiaVersion.V21,
                GenerationMode = CodeGenMode.AllScl
            };

            // 第 1 台 PLC：主控站（含 2 个隔离工位模块）
            var plc1 = PlcProjectConfig.CreateSamplePlc1();
            plc1.TargetTiaVersion = sol.TargetTiaVersion;
            plc1.GenerationMode = sol.GenerationMode;

            // 第 2 台 PLC：下料分拣站（含 1 个隔离工位模块）
            var plc2 = PlcProjectConfig.CreateSamplePlc2();
            plc2.TargetTiaVersion = sol.TargetTiaVersion;
            plc2.GenerationMode = sol.GenerationMode;

            sol.Plcs.Add(plc1);
            sol.Plcs.Add(plc2);
            return sol;
        }
    }

    /// <summary>
    /// 单台 PLC 控制器站点配置模型
    /// </summary>
    public class PlcProjectConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string ProjectName { get; set; } = "PLC_01_上料主控站";
        public TiaVersion TargetTiaVersion { get; set; } = TiaVersion.V21;
        public string CpuModel { get; set; } = "CPU 1214C DC/DC/DC";
        public string CpuOrderNumber { get; set; } = "6ES7 214-1AG40-0XB0/V4.4";
        public CodeGenMode GenerationMode { get; set; } = CodeGenMode.AllScl;

        public string PlcIpAddress { get; set; } = "192.168.0.10";
        /// <summary>各工位独立非优化 HMI 数据块的起始编号（如 100 -> 集中总控 DB100, 工位1=DB101, 工位2=DB102）</summary>
        public int HmiDbBaseNumber { get; set; } = 100;
        public bool PreserveExistingSequenceBlocks { get; set; } = true;

        /// <summary>本台 PLC 启用的工业通讯协议套件配置（支持 8 大主流协议）</summary>
        public PlcCommSuiteConfig CommSuite { get; set; } = new PlcCommSuiteConfig();

        public List<SubDeviceConfig> SubDevices { get; set; } = new List<SubDeviceConfig>();
        public List<Rs485PortConfig> Rs485Ports { get; set; } = new List<Rs485PortConfig>
        {
            new Rs485PortConfig { PortId = "Port1", Name = "CB1241_RS485端口1", HwIdentifier = 269, BaudRate = 9600, Parity = 0 }
        };

        [JsonIgnore]
        public int TotalDiCount => SubDevices.Sum(s => s.Actuators.Sum(a => a.DiPoints.Count));
        [JsonIgnore]
        public int TotalDoCount => SubDevices.Sum(s => s.Actuators.Sum(a => a.DoPoints.Count));
        [JsonIgnore]
        public int TotalAiCount => SubDevices.Sum(s => s.Actuators.Sum(a => a.AiPoints.Count));
        [JsonIgnore]
        public int TotalAoCount => SubDevices.Sum(s => s.Actuators.Sum(a => a.AoPoints.Count));

        public static PlcProjectConfig CreateSampleProject() => CreateSamplePlc1();

        public static PlcProjectConfig CreateSamplePlc1()
        {
            var plc = new PlcProjectConfig
            {
                Id = "plc_01",
                ProjectName = "PLC_01_上料主控",
                CpuModel = "CPU 1214C DC/DC/DC",
                CpuOrderNumber = "6ES7 214-1AG40-0XB0/V4.4",
                PlcIpAddress = "192.168.0.10",
                HmiDbBaseNumber = 100
            };

            var st1 = new SubDeviceConfig
            {
                Id = "sub_01",
                Name = "工位1_上料移载",
                Description = "上料顶升与伺服横移模块",
                CodePrefix = "St01",
                GenerateSequenceBlock = true
            };

            st1.Actuators.Add(new ActuatorConfig
            {
                Id = "act_01",
                Name = "顶升气缸",
                SymbolName = "Cyl_Lift",
                TemplateId = "CylinderDouble",
                DiPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DI, Role = "homeSensor", FieldName = "Cyl_Lift_Home", DataType = "Bool", Comment = "顶升气缸-原位磁性开关" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "workSensor", FieldName = "Cyl_Lift_Work", DataType = "Bool", Comment = "顶升气缸-动位磁性开关" }
                },
                DoPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DO, Role = "homeValve", FieldName = "Cyl_Lift_ToHome", DataType = "Bool", Comment = "顶升气缸-缩回原位电磁阀" },
                    new IoPointConfig { Direction = IoDirection.DO, Role = "workValve", FieldName = "Cyl_Lift_ToWork", DataType = "Bool", Comment = "顶升气缸-伸出动位电磁阀" }
                }
            });

            st1.Actuators.Add(new ActuatorConfig
            {
                Id = "act_02",
                Name = "横移定位伺服轴",
                SymbolName = "Axis_MoveX",
                TemplateId = "MotorServoPto",
                DiPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DI, Role = "homeSwitch", FieldName = "Axis_MoveX_Home", DataType = "Bool", Comment = "横移伺服轴-原点传感器" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "limitPos", FieldName = "Axis_MoveX_LimP", DataType = "Bool", Comment = "横移伺服轴-正硬限位" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "limitNeg", FieldName = "Axis_MoveX_LimN", DataType = "Bool", Comment = "横移伺服轴-负硬限位" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "servoAlarm", FieldName = "Axis_MoveX_Alm", DataType = "Bool", Comment = "横移伺服轴-驱动器报警" }
                },
                DoPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DO, Role = "servoEnable", FieldName = "Axis_MoveX_Son", DataType = "Bool", Comment = "横移伺服轴-使能输出" },
                    new IoPointConfig { Direction = IoDirection.DO, Role = "brakeRelease", FieldName = "Axis_MoveX_Brake", DataType = "Bool", Comment = "横移伺服轴-抱闸松开" },
                    new IoPointConfig { Direction = IoDirection.DO, Role = "alarmReset", FieldName = "Axis_MoveX_AlmRst", DataType = "Bool", Comment = "横移伺服轴-报警清除" }
                }
            });

            st1.Actuators.Add(new ActuatorConfig
            {
                Id = "act_03",
                Name = "升降正反转电机",
                SymbolName = "Motor_Hoist",
                TemplateId = "MotorDirectReversible",
                DiPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DI, Role = "fwdLimit", FieldName = "Motor_Hoist_FwdLim", DataType = "Bool", Comment = "升降电机-上限位开关" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "revLimit", FieldName = "Motor_Hoist_RevLim", DataType = "Bool", Comment = "升降电机-下限位开关" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "faultInput", FieldName = "Motor_Hoist_Fault", DataType = "Bool", Comment = "升降电机-热继过载故障" }
                },
                DoPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DO, Role = "fwdContactor", FieldName = "Motor_Hoist_KM_Fwd", DataType = "Bool", Comment = "升降电机-正转接触器" },
                    new IoPointConfig { Direction = IoDirection.DO, Role = "revContactor", FieldName = "Motor_Hoist_KM_Rev", DataType = "Bool", Comment = "升降电机-反转接触器" }
                }
            });

            var st2 = new SubDeviceConfig
            {
                Id = "sub_02",
                Name = "工位2_调速输送",
                Description = "变频输送与气压采集模块",
                CodePrefix = "St02",
                GenerateSequenceBlock = true
            };

            st2.Actuators.Add(new ActuatorConfig
            {
                Id = "act_04",
                Name = "主输送变频电机",
                SymbolName = "Motor_Belt",
                TemplateId = "MotorVfd",
                UseRs485 = true,
                DiPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DI, Role = "runFeedback", FieldName = "Motor_Belt_Run", DataType = "Bool", Comment = "主输送变频-运行反馈" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "faultInput", FieldName = "Motor_Belt_Fault", DataType = "Bool", Comment = "主输送变频-故障输入" }
                },
                DoPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DO, Role = "fwdOutput", FieldName = "Motor_Belt_Fwd", DataType = "Bool", Comment = "主输送变频-正转端子" },
                    new IoPointConfig { Direction = IoDirection.DO, Role = "revOutput", FieldName = "Motor_Belt_Rev", DataType = "Bool", Comment = "主输送变频-反转端子" },
                    new IoPointConfig { Direction = IoDirection.DO, Role = "resetOutput", FieldName = "Motor_Belt_Rst", DataType = "Bool", Comment = "主输送变频-故障复位" }
                },
                AoPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.AO, Role = "speedOut", FieldName = "Motor_Belt_FreqAo", DataType = "Int", ScaleMin = 0, ScaleMax = 50, Unit = "Hz", Comment = "主输送变频-模拟量频率给定" }
                },
                Rs485 = new ActuatorRs485Binding { PortId = "Port1", SlaveAddress = 1, Mode = 0, DataAddress = 40001, DataLength = 4 }
            });

            st2.Actuators.Add(new ActuatorConfig
            {
                Id = "act_05",
                Name = "主管路气压检测",
                SymbolName = "AI_AirPress",
                TemplateId = "AnalogInputScale",
                UseEthernet = true,
                AiPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.AI, Role = "rawInput", FieldName = "AI_AirPress_RawAi", DataType = "Int", ScaleMin = 0.0, ScaleMax = 1.0, Unit = "MPa", Comment = "总气源压力原始模拟量" }
                },
                Ethernet = new ActuatorEthernetBinding { RemoteIp = "192.168.0.50", RemotePort = 502, DataAddress = 40001, DataLength = 6, ConnectionId = 1 }
            });

            plc.SubDevices.Add(st1);
            plc.SubDevices.Add(st2);
            return plc;
        }

        public static PlcProjectConfig CreateSamplePlc2()
        {
            var plc = new PlcProjectConfig
            {
                Id = "plc_02",
                ProjectName = "PLC_02_下料分拣",
                CpuModel = "CPU 1212C DC/DC/DC",
                CpuOrderNumber = "6ES7 212-1AE40-0XB0/V4.4",
                PlcIpAddress = "192.168.0.20",
                HmiDbBaseNumber = 100
            };

            var st1 = new SubDeviceConfig
            {
                Id = "sub_201",
                Name = "工位1_滚筒积放分拣",
                Description = "出料电动滚筒与分拣推缸模块",
                CodePrefix = "St01",
                GenerateSequenceBlock = true
            };

            st1.Actuators.Add(new ActuatorConfig
            {
                Id = "act_201",
                Name = "出料积放滚筒",
                SymbolName = "Roller_Out",
                TemplateId = "MotorRollerConv",
                DiPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DI, Role = "entrySensor", FieldName = "Roller_Out_InPh", DataType = "Bool", Comment = "出料滚筒-入口光电" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "arriveSensor", FieldName = "Roller_Out_ArrPh", DataType = "Bool", Comment = "出料滚筒-末端满料光电" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "driverError", FieldName = "Roller_Out_Err", DataType = "Bool", Comment = "出料滚筒-驱动卡故障" }
                },
                DoPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DO, Role = "runOut", FieldName = "Roller_Out_Run", DataType = "Bool", Comment = "出料滚筒-启动输出" },
                    new IoPointConfig { Direction = IoDirection.DO, Role = "dirRevOut", FieldName = "Roller_Out_DirRev", DataType = "Bool", Comment = "出料滚筒-反转方向" }
                }
            });

            st1.Actuators.Add(new ActuatorConfig
            {
                Id = "act_202",
                Name = "不良品推料气缸",
                SymbolName = "Cyl_Reject",
                TemplateId = "CylinderSingle",
                DiPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DI, Role = "homeSensor", FieldName = "Cyl_Reject_Home", DataType = "Bool", Comment = "推料气缸-原位开关" },
                    new IoPointConfig { Direction = IoDirection.DI, Role = "workSensor", FieldName = "Cyl_Reject_Work", DataType = "Bool", Comment = "推料气缸-动位开关" }
                },
                DoPoints = new List<IoPointConfig>
                {
                    new IoPointConfig { Direction = IoDirection.DO, Role = "workValve", FieldName = "Cyl_Reject_Work", DataType = "Bool", Comment = "推料气缸-动作电磁阀" }
                }
            });

            plc.SubDevices.Add(st1);
            return plc;
        }
    }

    public class SubDeviceConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Name { get; set; } = "工位1";
        public string Description { get; set; } = "独立功能工位模块";
        public string CodePrefix { get; set; } = "St01";
        public bool GenerateSequenceBlock { get; set; } = true;
        public List<ActuatorConfig> Actuators { get; set; } = new List<ActuatorConfig>();

        /// <summary>本模块专属独立隔离的 IO 映射数据块名称，如 DB_IO_St01</summary>
        [JsonIgnore]
        public string IsolatedIoDbName => $"DB_IO_{CodePrefix}";

        /// <summary>本模块专属独立隔离的 HMI/控制数据块名称，如 DB_HMI_St01</summary>
        [JsonIgnore]
        public string IsolatedHmiDbName => $"DB_HMI_{CodePrefix}";
    }

    public class ActuatorConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Name { get; set; } = "设备1";
        public string SymbolName { get; set; } = "Dev_01";
        public string TemplateId { get; set; } = string.Empty;

        public List<IoPointConfig> DiPoints { get; set; } = new List<IoPointConfig>();
        public List<IoPointConfig> DoPoints { get; set; } = new List<IoPointConfig>();
        public List<IoPointConfig> AiPoints { get; set; } = new List<IoPointConfig>();
        public List<IoPointConfig> AoPoints { get; set; } = new List<IoPointConfig>();

        public bool UseEthernet { get; set; }
        public bool UseRs485 { get; set; }

        public ActuatorEthernetBinding Ethernet { get; set; } = new ActuatorEthernetBinding();
        public ActuatorRs485Binding Rs485 { get; set; } = new ActuatorRs485Binding();
        public Dictionary<string, string> Parameters { get; set; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// 模块隔离映射 DB 中的虚拟 IO 信号点定义（不直接关联 %I/%Q 实际硬件 IO！）
    /// </summary>
    public class IoPointConfig
    {
        public IoDirection Direction { get; set; } = IoDirection.DI;
        public string Role { get; set; } = "custom";

        /// <summary>在模块隔离映射块 DB_IO_StXX.<Direction>.<FieldName> 中的信号字段名（如 Cyl_Lift_Home）</summary>
        public string FieldName { get; set; } = string.Empty;

        /// <summary>兼容旧版 JSON 字段读取</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string TagName
        {
            get => FieldName;
            set
            {
                if (string.IsNullOrWhiteSpace(FieldName) && !string.IsNullOrWhiteSpace(value))
                    FieldName = value;
            }
        }

        public string DataType { get; set; } = "Bool";
        public string Comment { get; set; } = string.Empty;
        public bool InvertSignal { get; set; }
        public double ScaleMin { get; set; } = 0.0;
        public double ScaleMax { get; set; } = 100.0;
        public string Unit { get; set; } = string.Empty;
    }

    public class Rs485PortConfig
    {
        public string PortId { get; set; } = "Port1";
        public string Name { get; set; } = "CB1241_RS485";
        public int HwIdentifier { get; set; } = 269;
        public int BaudRate { get; set; } = 9600;
        public int Parity { get; set; } = 0;
    }

    public class ActuatorRs485Binding
    {
        public string PortId { get; set; } = "Port1";
        public int SlaveAddress { get; set; } = 1;
        public int Mode { get; set; } = 0;
        public int DataAddress { get; set; } = 40001;
        public int DataLength { get; set; } = 4;
        public int PollIntervalMs { get; set; } = 100;
        public string Remark { get; set; } = string.Empty;
    }

    public class ActuatorEthernetBinding
    {
        public string Protocol { get; set; } = "ModbusTCP";
        public string RemoteIp { get; set; } = "192.168.0.50";
        public int RemotePort { get; set; } = 502;
        public byte UnitId { get; set; } = 1;
        public int MbMode { get; set; } = 0;
        public int DataAddress { get; set; } = 40001;
        public int DataLength { get; set; } = 6;
        public int ConnectionId { get; set; } = 1;
        public string Remark { get; set; } = string.Empty;
    }

    /// <summary>
    /// 单台 S7-1200 PLC 的全套工业通讯协议配置（Modbus RTU主/从、Modbus TCP客/服、S7 PUT/GET、TCP Socket、自由口PtP、PROFINET IO）
    /// </summary>
    public class PlcCommSuiteConfig
    {
        // 1. RS485 Modbus RTU 主站（若设备勾选 UseRs485 也会自动启用）
        public bool EnableModbusRtuMaster { get; set; } = false;

        // 2. RS485 Modbus RTU 从站
        public bool EnableModbusRtuSlave { get; set; } = false;
        public int RtuSlaveHwId { get; set; } = 269;
        public int RtuSlaveBaudRate { get; set; } = 9600;
        public int RtuSlaveAddress { get; set; } = 2;

        // 3. 以太网 Modbus TCP 客户端（若设备勾选 UseEthernet 也会自动启用）
        public bool EnableModbusTcpClient { get; set; } = false;

        // 4. 以太网 Modbus TCP 服务器（供 MES / 上位机 / 第三方 PLC 读写）
        public bool EnableModbusTcpServer { get; set; } = false;
        public int TcpServerConnId { get; set; } = 10;
        public int TcpServerPort { get; set; } = 502;

        // 5. 西门子 S7 通讯 PUT / GET（多 PLC 跨站点数据交互）
        public bool EnableS7PutGet { get; set; } = false;
        public int S7ConnectionId { get; set; } = 256; // 16#0100 (在博途网络视图建立 S7 连接的本地 ID)
        public int S7PartnerDbNumber { get; set; } = 200;
        public int S7ExchangeBytes { get; set; } = 16;

        // 6. 开放式以太网 TCP Socket（TSEND_C / TRCV_C：对接扫码枪、视觉相机、机械手、MES）
        public bool EnableTcpSocket { get; set; } = false;
        public int SocketConnId { get; set; } = 20;
        public string SocketRemoteIp { get; set; } = "192.168.0.80";
        public int SocketRemotePort { get; set; } = 2000;
        public int SocketLocalPort { get; set; } = 2000;
        public bool SocketActiveConnect { get; set; } = true;

        // 7. 自由口串口 PtP（Send_P2P / Receive_P2P：称重仪表、条码枪、打标机）
        public bool EnableSerialPtp { get; set; } = false;
        public int PtpPortHwId { get; set; } = 269;

        // 8. PROFINET IO / 智能设备 I-Device 报文握手与看门狗监控
        public bool EnableProfinetIo { get; set; } = false;
        public string ProfinetPartnerName { get; set; } = "PN_Partner_01";
        public int ProfinetWatchdogMs { get; set; } = 2000;

        /// <summary>返回当前 PLC 启用的通讯协议中文摘要</summary>
        public List<string> GetEnabledProtocolLabels(PlcProjectConfig ownerPlc)
        {
            var list = new List<string>();
            bool hasRs485Dev = ownerPlc != null && ownerPlc.SubDevices.Any(s => s.Actuators.Any(a => a.UseRs485));
            bool hasEthDev = ownerPlc != null && ownerPlc.SubDevices.Any(s => s.Actuators.Any(a => a.UseEthernet));
            if (EnableModbusRtuMaster || hasRs485Dev) list.Add("Modbus RTU主站");
            if (EnableModbusRtuSlave) list.Add("Modbus RTU从站");
            if (EnableModbusTcpClient || hasEthDev) list.Add("Modbus TCP客户端");
            if (EnableModbusTcpServer) list.Add("Modbus TCP服务器");
            if (EnableS7PutGet) list.Add("S7 PUT/GET");
            if (EnableTcpSocket) list.Add("TCP Socket");
            if (EnableSerialPtp) list.Add("自由口 PtP");
            if (EnableProfinetIo) list.Add("PROFINET IO报文");
            return list;
        }
    }
}
