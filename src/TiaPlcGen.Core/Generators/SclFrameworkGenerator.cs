using System.Collections.Generic;
using TiaPlcGen.Core.Generators.Scl;
using TiaPlcGen.Core.Models;

namespace TiaPlcGen.Core.Generators
{
    /// <summary>
    /// 西门子博途 S7-1200 SCL 框架统一外观入口（Facade）：
    /// 仅负责编排 4 个单一职责子生成器（SclSystem / SclStation / SclCentralCtrl / SclCommunication），保持极简清晰。
    /// </summary>
    public static class SclFrameworkGenerator
    {
        public static List<GeneratedCodeFile> GenerateAllSclFiles(PlcProjectConfig project, IDictionary<string, ActuatorTemplate> templates)
        {
            var files = new List<GeneratedCodeFile>();
            var used = TiaFolderLayout.GetUsedTemplates(project, templates);

            // 1. PLC 数据类型层
            files.Add(TiaFolderLayout.Make("PLC数据类型·系统", "00_Types_System.scl", TiaFolderLayout.TypesSystem, true, false, SclSystemGenerator.BuildTypesSystem(project)));
            files.Add(TiaFolderLayout.Make("PLC数据类型·HMI桥接槽位", "02_Types_HmiBridge.scl", TiaFolderLayout.TypesSystem, true, false, SclHmiBridgeGenerator.BuildHmiBridgeTypesScl()));

            string devTypes = SclSystemGenerator.BuildTypesDevices(used);
            if (!string.IsNullOrWhiteSpace(devTypes))
                files.Add(TiaFolderLayout.Make("PLC数据类型·设备", "01_Types_Devices.scl", TiaFolderLayout.TypesDevice, true, false, devTypes));

            // 2. 标准功能块库层
            string stdLib = SclSystemGenerator.BuildStandardLib(project, used);
            if (!string.IsNullOrWhiteSpace(stdLib))
                files.Add(TiaFolderLayout.Make("标准功能块库", "10_StandardLib.scl", TiaFolderLayout.BlkStdLib, false, false, stdLib));

            // 3. 工位隔离模块层 + 用户手填 IO 映射层
            foreach (var sub in project.SubDevices)
            {
                string p = TiaFolderLayout.Prefix(sub);
                string grp = TiaFolderLayout.StationGroup(sub);
                files.Add(TiaFolderLayout.Make("工位模块·隔离映射块", $"20_{p}_DB_IO.scl", grp, false, false, SclStationGenerator.BuildStationIoDb(sub)));
                files.Add(TiaFolderLayout.Make("工位模块·控制状态块", $"21_{p}_DB_HMI.scl", grp, false, false, SclStationGenerator.BuildStationHmiDb(project, sub, templates)));
                files.Add(TiaFolderLayout.Make("工位模块·设备驱动", $"22_{p}_FB_Devices.scl", grp, false, false, SclStationGenerator.BuildSubDeviceActuatorsScl(sub, templates)));
                if (sub.GenerateSequenceBlock)
                    files.Add(TiaFolderLayout.Make("工位模块·工艺步序(用户保护区)", $"23_{p}_FB_Sequence.scl", grp, false, false, SclStationGenerator.BuildSubDeviceSequenceScl(sub, templates), project.PreserveExistingSequenceBlocks));
                files.Add(TiaFolderLayout.Make("工位模块·防撞互锁与一键回原", $"23b_{p}_HomingAndInterlock.scl", grp, false, false, SclStationGenerator.BuildStationHomingAndInterlockScl(sub, templates), project.PreserveExistingSequenceBlocks));
                files.Add(TiaFolderLayout.Make("工位模块·单背景数据块", $"24_{p}_DB_Inst.scl", grp, false, false, SclStationGenerator.BuildStationInstanceDbsScl(sub)));
                files.Add(TiaFolderLayout.Make("IO映射(用户保护区)", $"30_{p}_IoMap.scl", TiaFolderLayout.BlkIoMap, false, false, SclStationGenerator.BuildStationIoMapScl(sub), true));
            }

            // 4. 工业通讯驱动层（8 大协议统一收口至 FB_Comm_Manager）
            files.Add(TiaFolderLayout.Make("通信驱动", "40_Communication.scl", TiaFolderLayout.BlkComm, false, false, SclCommunicationGenerator.BuildCommunicationScl(project)));

            // 5. 系统组织、模式、集中总控与断电保持参数配方层
            files.Add(TiaFolderLayout.Make("系统·模式管理", "50_SysMode.scl", TiaFolderLayout.BlkSystem, false, false, SclSystemGenerator.BuildSysModeScl()));
            files.Add(TiaFolderLayout.Make("系统·集中报警与手自动总控", "55_CentralCtrl.scl", TiaFolderLayout.BlkSystem, false, false, SclCentralCtrlGenerator.BuildCentralCtrlScl(project, templates)));
            files.Add(TiaFolderLayout.Make("系统·断电保持参数与点位配方", "56_ParamRetain.scl", TiaFolderLayout.BlkSystem, false, false, SclRetainParamGenerator.BuildRetainParamScl(project, templates)));
            files.Add(TiaFolderLayout.Make("系统·HMI中间变量桥接(DB300)", "57_HmiBridge.scl", TiaFolderLayout.BlkSystem, false, false, SclHmiBridgeGenerator.BuildHmiBridgeScl(project, templates), true));
            files.Add(TiaFolderLayout.Make("系统·主循环 OB1", "95_OB1_Main.scl", TiaFolderLayout.BlkSystem, false, false, SclSystemGenerator.BuildOb1Scl(project)));

            return files;
        }

        public static List<ResolvedPinArg> ResolvePinArguments(string stationPrefix, ActuatorConfig act, ActuatorTemplate tpl)
            => SclStationGenerator.ResolvePinArguments(stationPrefix, act, tpl);

        public static List<string> BuildPinAssignmentExpressions(string stationPrefix, ActuatorConfig act, ActuatorTemplate tpl)
            => SclStationGenerator.BuildPinAssignmentExpressions(stationPrefix, act, tpl);
    }
}
