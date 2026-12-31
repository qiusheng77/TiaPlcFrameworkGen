using System.Collections.Generic;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Services
{
    /// <summary>
    /// 统一工程模板工厂：提供空白框架、单设备起步模板与双 PLC 完整演示工程
    /// </summary>
    public static class SolutionFactory
    {
        /// <summary>
        /// 极简空白工程模板（1 台 PLC + 1 个空白工位框架，用户点击「创建模板」后即可自由添加设备与工位）
        /// </summary>
        public static PlcSolutionConfig CreateBlankTemplate(string solutionName = "S71200_新建程序框架", TiaVersion tiaVersion = TiaVersion.V21)
        {
            var sol = new PlcSolutionConfig
            {
                SolutionName = string.IsNullOrWhiteSpace(solutionName) ? "S71200_新建程序框架" : solutionName.Trim(),
                TargetTiaVersion = tiaVersion,
                GenerationMode = CodeGenMode.AllScl
            };

            var plc = new PlcProjectConfig
            {
                Id = "plc_01",
                ProjectName = "PLC_01",
                TargetTiaVersion = tiaVersion,
                GenerationMode = sol.GenerationMode,
                CpuModel = "CPU 1214C DC/DC/DC",
                CpuOrderNumber = "6ES7 214-1AG40-0XB0/V4.4",
                PlcIpAddress = "192.168.0.10",
                HmiDbBaseNumber = 100
            };

            plc.SubDevices.Add(new SubDeviceConfig
            {
                Id = "sub_01",
                Name = "工位1",
                Description = "空白工位模块（可点击 + 新增设备）",
                CodePrefix = "St01",
                GenerateSequenceBlock = true
            });

            sol.Plcs.Add(plc);
            return sol;
        }

        /// <summary>
        /// 单设备快速起步模板（1 台 PLC -> 1 个工位 -> 1 台示例气缸，直观演示隔离 DB_IO 结构）
        /// </summary>
        public static PlcSolutionConfig CreateMinimalStarter(string solutionName = "S71200_标准程序框架")
        {
            var sol = CreateBlankTemplate(solutionName);
            var st1 = sol.Plcs[0].SubDevices[0];
            st1.Description = "默认起步工位模块";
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
            return sol;
        }

        /// <summary>
        /// 双 PLC 完整产线演示方案（2 台 PLC、3 个隔离工位、7 台典型设备）
        /// </summary>
        public static PlcSolutionConfig CreateMultiPlcDemo()
        {
            var sol = new PlcSolutionConfig
            {
                SolutionName = "S71200_双PLC产线标准框架",
                TargetTiaVersion = TiaVersion.V21,
                GenerationMode = CodeGenMode.AllScl
            };

            var plc1 = PlcProjectConfig.CreateSamplePlc1();
            plc1.TargetTiaVersion = sol.TargetTiaVersion;
            plc1.GenerationMode = sol.GenerationMode;

            var plc2 = PlcProjectConfig.CreateSamplePlc2();
            plc2.TargetTiaVersion = sol.TargetTiaVersion;
            plc2.GenerationMode = sol.GenerationMode;

            sol.Plcs.Add(plc1);
            sol.Plcs.Add(plc2);
            return sol;
        }
    }
}
