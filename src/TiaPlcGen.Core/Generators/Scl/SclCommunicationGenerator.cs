using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Scl
{
    /// <summary>
    /// 工业通讯 SCL 生成器：按需生成 8 大主流协议 FB + 非优化缓冲块 DB_CommData [DB200] + 统一调度入口 FB_Comm_Manager
    /// 新增协议只需在本文件追加一个私有方法并在 FB_Comm_Manager 中挂载调用即可。
    /// </summary>
    public static class SclCommunicationGenerator
    {
        public static string BuildCommunicationScl(PlcProjectConfig project)
        {
            var sb = new StringBuilder();
            var comm = project.CommSuite ?? new PlcCommSuiteConfig();
            var rs485Acts = project.SubDevices.SelectMany(s => s.Actuators.Where(a => a.UseRs485).Select(a => (Sub: s, Act: a))).ToList();
            var ethActs = project.SubDevices.SelectMany(s => s.Actuators.Where(a => a.UseEthernet).Select(a => (Sub: s, Act: a))).ToList();
            var port = project.Rs485Ports.FirstOrDefault() ?? new Rs485PortConfig();

            bool useRtuMaster = comm.EnableModbusRtuMaster || rs485Acts.Count > 0;
            bool useRtuSlave = comm.EnableModbusRtuSlave;
            bool useTcpClient = comm.EnableModbusTcpClient || ethActs.Count > 0;
            bool useTcpServer = comm.EnableModbusTcpServer;
            bool useS7 = comm.EnableS7PutGet;
            bool useSocket = comm.EnableTcpSocket;
            bool usePtp = comm.EnableSerialPtp;
            bool usePn = comm.EnableProfinetIo;
            int commDbNum = TiaFolderLayout.CommDbNumber(project);

            var enabledNames = comm.GetEnabledProtocolLabels(project);
            sb.Append(TiaFolderLayout.BuildSclHeader($"通信驱动汇总 [DB_CommData=DB{commDbNum}] | 启用协议: {(enabledNames.Count == 0 ? "基础框架待命" : string.Join(" / ", enabledNames))}"));

            AppendCommDataDb(sb, comm, commDbNum, rs485Acts, ethActs, useRtuMaster, useRtuSlave, useTcpClient, useTcpServer, useS7, useSocket, usePtp, usePn);
            if (useRtuMaster) AppendRtuMasterFb(sb, port, rs485Acts);
            if (useRtuSlave) AppendRtuSlaveFb(sb, comm);
            if (useTcpClient) AppendTcpClientFb(sb, ethActs);
            if (useTcpServer) AppendTcpServerFb(sb, comm);
            if (useS7) AppendS7PutGetFb(sb, comm, commDbNum);
            if (useSocket) AppendTcpSocketFb(sb, comm);
            if (usePtp) AppendSerialPtpFb(sb, comm);
            if (usePn) AppendProfinetIoFb(sb, comm);
            AppendCommManagerFb(sb, useRtuMaster, useRtuSlave, useTcpClient, useTcpServer, useS7, useSocket, usePtp, usePn);

            return sb.ToString();
        }

        private static void AppendCommDataDb(
            StringBuilder sb, PlcCommSuiteConfig comm, int commDbNum,
            List<(SubDeviceConfig Sub, ActuatorConfig Act)> rs485Acts,
            List<(SubDeviceConfig Sub, ActuatorConfig Act)> ethActs,
            bool useRtuMaster, bool useRtuSlave, bool useTcpClient, bool useTcpServer,
            bool useS7, bool useSocket, bool usePtp, bool usePn)
        {
            sb.AppendLine(@"DATA_BLOCK ""DB_CommData""
{ S7_Optimized_Access := 'FALSE' }
VERSION : 0.1
NON_RETAIN
   VAR ");
            bool anyField = false;
            if (useS7)
            {
                int s7Bytes = Math.Max(4, Math.Min(64, comm.S7ExchangeBytes));
                sb.AppendLine($"      s7PutBuf : Array[0..{s7Bytes - 1}] of Byte;   // S7 PUT 发送缓冲 (偏移 DB{commDbNum}.DBX0.0)");
                sb.AppendLine($"      s7GetBuf : Array[0..{s7Bytes - 1}] of Byte;   // S7 GET 接收缓冲 (偏移 DB{commDbNum}.DBX{s7Bytes}.0)");
                anyField = true;
            }
            if (useRtuMaster)
            {
                int jobUpper = Math.Max(0, rs485Acts.Count - 1);
                sb.AppendLine($"      rs485Jobs : Array[0..{jobUpper}] of \"typeModbusJob\";   // RS485 Modbus RTU 主站轮询队列");
                anyField = true;
            }
            if (useRtuSlave)
            {
                sb.AppendLine("      rtuSlaveHoldReg : Array[0..31] of Word;   // RS485 Modbus RTU 从站保持寄存器区 (40001..40032)");
                anyField = true;
            }
            if (useTcpClient)
            {
                if (ethActs.Count > 0)
                {
                    foreach (var item in ethActs)
                    {
                        string field = $"{TiaFolderLayout.Prefix(item.Sub)}_{QuickIoAllocator.SanitizeIdentifier(item.Act.SymbolName)}_EthBuf";
                        int len = Math.Max(2, item.Act.Ethernet.DataLength);
                        sb.AppendLine($"      {field} : Array[0..{len - 1}] of Word;   // {item.Sub.Name}-{item.Act.Name} ({item.Act.Ethernet.RemoteIp})");
                    }
                }
                else
                {
                    sb.AppendLine("      defaultTcpClientBuf : Array[0..7] of Word;   // Modbus TCP 客户端默认缓冲");
                }
                anyField = true;
            }
            if (useTcpServer)
            {
                sb.AppendLine("      tcpServerHoldReg : Array[0..63] of Word;   // Modbus TCP 服务器保持寄存器区 (40001..40064)");
                anyField = true;
            }
            if (useSocket)
            {
                sb.AppendLine("      socketSendReq : Bool;                      // TCP Socket 发送触发");
                sb.AppendLine("      socketSendLen : UDInt := 16;               // TCP Socket 发送字节数");
                sb.AppendLine("      socketSendBuf : Array[0..63] of Byte;      // TCP Socket 发送缓冲");
                sb.AppendLine("      socketRecvBuf : Array[0..63] of Byte;      // TCP Socket 接收缓冲");
                anyField = true;
            }
            if (usePtp)
            {
                sb.AppendLine("      ptpSendReq : Bool;                         // 自由口串口发送触发");
                sb.AppendLine("      ptpSendLen : UInt := 8;                    // 自由口串口发送字节数");
                sb.AppendLine("      ptpSendBuf : Array[0..63] of Byte;         // 自由口串口发送缓冲");
                sb.AppendLine("      ptpRecvBuf : Array[0..63] of Byte;         // 自由口串口接收缓冲");
                anyField = true;
            }
            if (usePn)
            {
                sb.AppendLine($"      pnTxBuf : Array[0..31] of Byte;            // PROFINET IO ({comm.ProfinetPartnerName}) 发送数据区");
                sb.AppendLine($"      pnRxBuf : Array[0..31] of Byte;            // PROFINET IO ({comm.ProfinetPartnerName}) 接收数据区");
                anyField = true;
            }
            if (!anyField)
                sb.AppendLine("      reserved : Word;   // 预留通讯缓冲字");

            sb.AppendLine("   END_VAR");
            sb.AppendLine("BEGIN");
            if (useRtuMaster && rs485Acts.Count > 0)
            {
                for (int i = 0; i < rs485Acts.Count; i++)
                {
                    var r = rs485Acts[i].Act.Rs485;
                    sb.AppendLine($"   rs485Jobs[{i}].enable := TRUE;");
                    sb.AppendLine($"   rs485Jobs[{i}].slaveAddr := {r.SlaveAddress};");
                    sb.AppendLine($"   rs485Jobs[{i}].mode := {r.Mode};");
                    sb.AppendLine($"   rs485Jobs[{i}].dataAddr := {r.DataAddress};");
                    sb.AppendLine($"   rs485Jobs[{i}].dataLen := {Math.Min(16, Math.Max(1, r.DataLength))};");
                }
            }
            sb.AppendLine("END_DATA_BLOCK");
            sb.AppendLine();
        }

        private static void AppendRtuMasterFb(StringBuilder sb, Rs485PortConfig port, List<(SubDeviceConfig Sub, ActuatorConfig Act)> rs485Acts)
        {
            int jobCount = Math.Max(1, rs485Acts.Count);
            sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_RS485""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_firstScan : Bool;
   END_VAR
   VAR_OUTPUT 
      o_portReady : Bool;
      o_activeIdx : Int;
   END_VAR
   VAR 
      statState : Int := 0;
      statJobIdx : Int := 0;
      statReq : Bool := FALSE;
      statInitReq : Bool := FALSE;
      statLoadDone : Bool;
      statLoadErr : Bool;
      statLoadStatus : Word;
      statMasterDone : Bool;
      statMasterBusy : Bool;
      statMasterErr : Bool;
      statMasterStatus : Word;
      instCommLoad {{InstructionName := 'Modbus_Comm_Load'; LibVersion := '3.0'}} : Modbus_Comm_Load;
      instModbusMaster {{InstructionName := 'Modbus_Master'; LibVersion := '2.4'}} : Modbus_Master;
      instWatchdog {{InstructionName := 'TON_TIME'; LibVersion := '1.0'}} : TON_TIME;
   END_VAR
BEGIN
   REGION 01_RS485两线制半双工初始化 (MODE := 4)
      IF #i_firstScan THEN
         #statState := 0;
      END_IF;

      #instCommLoad.MODE := 4;
      #statInitReq := (#statState = 0);

      #instCommLoad(
         REQ       := #statInitReq,
         ""PORT""    := {port.HwIdentifier},
         BAUD      := {port.BaudRate},
         PARITY    := {port.Parity},
         MB_DB     := #instModbusMaster.MB_DB,
         DONE      => #statLoadDone,
         ERROR     => #statLoadErr,
         STATUS    => #statLoadStatus
      );

      IF #statState = 0 AND #statLoadDone THEN
         #statState := 10;
      END_IF;
   END_REGION

   REGION 02_多从站队列轮询 ({jobCount} 个从站)
      CASE #statState OF
         10:
            #statReq := FALSE;
            IF ""DB_CommData"".rs485Jobs[#statJobIdx].enable THEN
               #statReq := TRUE;
               #statState := 20;
            ELSE
               #statJobIdx := (#statJobIdx + 1) MOD {jobCount};
            END_IF;

         20:
            IF #statMasterDone THEN
               ""DB_CommData"".rs485Jobs[#statJobIdx].doneCount := ""DB_CommData"".rs485Jobs[#statJobIdx].doneCount + 1;
               #statReq := FALSE;
               #statState := 30;
            ELSIF #statMasterErr OR #instWatchdog.Q THEN
               ""DB_CommData"".rs485Jobs[#statJobIdx].errCount := ""DB_CommData"".rs485Jobs[#statJobIdx].errCount + 1;
               ""DB_CommData"".rs485Jobs[#statJobIdx].lastError := #statMasterStatus;
               #statReq := FALSE;
               #statState := 30;
            END_IF;

         30:
            #statJobIdx := (#statJobIdx + 1) MOD {jobCount};
            #statState := 10;
      END_CASE;

      #instWatchdog(IN := (#statState = 20), PT := T#1S);

      #instModbusMaster(
         REQ       := #statReq,
         MB_ADDR   := ""DB_CommData"".rs485Jobs[#statJobIdx].slaveAddr,
         MODE      := ""DB_CommData"".rs485Jobs[#statJobIdx].mode,
         DATA_ADDR := ""DB_CommData"".rs485Jobs[#statJobIdx].dataAddr,
         DATA_LEN  := ""DB_CommData"".rs485Jobs[#statJobIdx].dataLen,
         DATA_PTR  := ""DB_CommData"".rs485Jobs[#statJobIdx].rxTxBuffer,
         DONE      => #statMasterDone,
         BUSY      => #statMasterBusy,
         ERROR     => #statMasterErr,
         STATUS    => #statMasterStatus
      );

      #o_portReady := (#statState >= 10);
      #o_activeIdx := #statJobIdx;
   END_REGION
END_FUNCTION_BLOCK
");
        }

        private static void AppendRtuSlaveFb(StringBuilder sb, PlcCommSuiteConfig comm)
        {
            sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_ModbusRtuSlave""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_firstScan : Bool;
   END_VAR
   VAR_OUTPUT 
      o_portReady : Bool;
      o_commError : Bool;
      o_lastStatus : Word;
   END_VAR
   VAR 
      statInitDone : Bool := FALSE;
      statLoadDone : Bool;
      statLoadErr : Bool;
      statLoadStatus : Word;
      statSlaveNdr : Bool;
      statSlaveDr : Bool;
      statSlaveErr : Bool;
      statSlaveStatus : Word;
      instCommLoad {{InstructionName := 'Modbus_Comm_Load'; LibVersion := '3.0'}} : Modbus_Comm_Load;
      instModbusSlave {{InstructionName := 'Modbus_Slave'; LibVersion := '3.0'}} : Modbus_Slave;
   END_VAR
BEGIN
   IF #i_firstScan THEN
      #statInitDone := FALSE;
   END_IF;

   #instCommLoad.MODE := 4;
   #instCommLoad(
      REQ    := NOT #statInitDone,
      ""PORT"" := {comm.RtuSlaveHwId},
      BAUD   := {comm.RtuSlaveBaudRate},
      PARITY := 0,
      MB_DB  := #instModbusSlave.MB_DB,
      DONE   => #statLoadDone,
      ERROR  => #statLoadErr,
      STATUS => #statLoadStatus
   );
   IF #statLoadDone THEN
      #statInitDone := TRUE;
   END_IF;

   #instModbusSlave(
      MB_ADDR     := {Math.Max(1, comm.RtuSlaveAddress)},
      MB_HOLD_REG := ""DB_CommData"".rtuSlaveHoldReg,
      NDR         => #statSlaveNdr,
      DR          => #statSlaveDr,
      ERROR       => #statSlaveErr,
      STATUS      => #statSlaveStatus
   );

   #o_portReady := #statInitDone;
   #o_commError := #statLoadErr OR #statSlaveErr;
   IF #statSlaveErr THEN
      #o_lastStatus := #statSlaveStatus;
   ELSIF #statLoadErr THEN
      #o_lastStatus := #statLoadStatus;
   ELSE
      #o_lastStatus := 16#0000;
   END_IF;
END_FUNCTION_BLOCK
");
        }

        private static void AppendTcpClientFb(StringBuilder sb, List<(SubDeviceConfig Sub, ActuatorConfig Act)> ethActs)
        {
            sb.AppendLine(@"FUNCTION_BLOCK ""FB_Comm_Ethernet""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR ");
            int clientCnt = Math.Max(1, ethActs.Count);
            for (int i = 0; i < clientCnt; i++)
            {
                string comment = i < ethActs.Count ? $"{ethActs[i].Sub.Name}-{ethActs[i].Act.Name}" : "默认Modbus TCP节点";
                sb.AppendLine($"      instMbClient_{i + 1} {{InstructionName := 'MB_CLIENT'; LibVersion := '6.0'}} : MB_CLIENT;   // {comment}");
                sb.AppendLine($"      statConn_{i + 1} {{InstructionName := 'TCON_IP_v4'; LibVersion := '1.0'}} : TCON_IP_v4;");
                sb.AppendLine($"      statDone_{i + 1} : Bool;");
                sb.AppendLine($"      statBusy_{i + 1} : Bool;");
                sb.AppendLine($"      statErr_{i + 1} : Bool;");
                sb.AppendLine($"      statStatus_{i + 1} : Word;");
            }
            sb.AppendLine("   END_VAR");
            sb.AppendLine("BEGIN");

            if (ethActs.Count == 0)
            {
                sb.AppendLine(@"   REGION 默认网口节点1 (192.168.0.50)
      #statConn_1.InterfaceId := 64;
      #statConn_1.ID := 1;
      #statConn_1.ConnectionType := 11;
      #statConn_1.ActiveEstablished := TRUE;
      #statConn_1.RemoteAddress.ADDR[1] := 192;
      #statConn_1.RemoteAddress.ADDR[2] := 168;
      #statConn_1.RemoteAddress.ADDR[3] := 0;
      #statConn_1.RemoteAddress.ADDR[4] := 50;
      #statConn_1.RemotePort := 502;

      #instMbClient_1.MB_Unit_ID := 1;
      #instMbClient_1(
         REQ          := #i_enable AND NOT #statBusy_1,
         DISCONNECT   := NOT #i_enable,
         MB_MODE      := 0,
         MB_DATA_ADDR := 40001,
         MB_DATA_LEN  := 8,
         MB_DATA_PTR  := ""DB_CommData"".defaultTcpClientBuf,
         CONNECT      := #statConn_1,
         DONE         => #statDone_1,
         BUSY         => #statBusy_1,
         ERROR        => #statErr_1,
         STATUS       => #statStatus_1
      );
   END_REGION");
            }
            else
            {
                for (int i = 0; i < ethActs.Count; i++)
                {
                    var item = ethActs[i];
                    var eth = item.Act.Ethernet;
                    var ip = ParseIpv4Octets(eth.RemoteIp);
                    string buf = $"{TiaFolderLayout.Prefix(item.Sub)}_{QuickIoAllocator.SanitizeIdentifier(item.Act.SymbolName)}_EthBuf";
                    int connId = eth.ConnectionId > 0 ? eth.ConnectionId : (i + 1);
                    int n = i + 1;
                    sb.AppendLine($@"   REGION 网口节点{n}_{item.Act.Name} ({eth.RemoteIp})
      #statConn_{n}.InterfaceId := 64;
      #statConn_{n}.ID := {connId};
      #statConn_{n}.ConnectionType := 11;
      #statConn_{n}.ActiveEstablished := TRUE;
      #statConn_{n}.RemoteAddress.ADDR[1] := {ip[0]};
      #statConn_{n}.RemoteAddress.ADDR[2] := {ip[1]};
      #statConn_{n}.RemoteAddress.ADDR[3] := {ip[2]};
      #statConn_{n}.RemoteAddress.ADDR[4] := {ip[3]};
      #statConn_{n}.RemotePort := {eth.RemotePort};

      #instMbClient_{n}.MB_Unit_ID := {eth.UnitId};
      #instMbClient_{n}(
         REQ          := #i_enable AND NOT #statBusy_{n},
         DISCONNECT   := NOT #i_enable,
         MB_MODE      := {eth.MbMode},
         MB_DATA_ADDR := {eth.DataAddress},
         MB_DATA_LEN  := {Math.Max(1, eth.DataLength)},
         MB_DATA_PTR  := ""DB_CommData"".{buf},
         CONNECT      := #statConn_{n},
         DONE         => #statDone_{n},
         BUSY         => #statBusy_{n},
         ERROR        => #statErr_{n},
         STATUS       => #statStatus_{n}
      );
   END_REGION");
                }
            }
            sb.AppendLine("END_FUNCTION_BLOCK");
            sb.AppendLine();
        }

        private static void AppendTcpServerFb(StringBuilder sb, PlcCommSuiteConfig comm)
        {
            sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_ModbusTcpServer""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_newData : Bool;
      o_error : Bool;
      o_status : Word;
   END_VAR
   VAR 
      statConn {{InstructionName := 'TCON_IP_v4'; LibVersion := '1.0'}} : TCON_IP_v4;
      instMbServer {{InstructionName := 'MB_SERVER'; LibVersion := '5.2'}} : MB_SERVER;
      statNdr : Bool;
      statDr : Bool;
      statErr : Bool;
      statStatus : Word;
   END_VAR
BEGIN
   #statConn.InterfaceId := 64;
   #statConn.ID := {Math.Max(1, comm.TcpServerConnId)};
   #statConn.ConnectionType := 11;
   #statConn.ActiveEstablished := FALSE;
   #statConn.LocalPort := {Math.Max(1, comm.TcpServerPort)};

   #instMbServer(
      DISCONNECT  := NOT #i_enable,
      MB_HOLD_REG := ""DB_CommData"".tcpServerHoldReg,
      CONNECT     := #statConn,
      NDR         => #statNdr,
      DR          => #statDr,
      ERROR       => #statErr,
      STATUS      => #statStatus
   );

   #o_newData := #statNdr;
   #o_error := #statErr;
   #o_status := #statStatus;
END_FUNCTION_BLOCK
");
        }

        private static void AppendS7PutGetFb(StringBuilder sb, PlcCommSuiteConfig comm, int commDbNum)
        {
            int s7Bytes = Math.Max(4, Math.Min(64, comm.S7ExchangeBytes));
            int partnerDb = comm.S7PartnerDbNumber > 0 ? comm.S7PartnerDbNumber : commDbNum;
            string connIdHex = $"16#{Math.Max(1, comm.S7ConnectionId):X4}";
            sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_S7PutGet""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_commOk : Bool;
      o_error : Bool;
      o_lastStatus : Word;
   END_VAR
   VAR 
      statStep : Int := 0;
      statPutReq : Bool := FALSE;
      statGetReq : Bool := FALSE;
      statPutDone : Bool;
      statPutErr : Bool;
      statPutStatus : Word;
      statGetNdr : Bool;
      statGetErr : Bool;
      statGetStatus : Word;
      instPut {{InstructionName := 'PUT'; LibVersion := '1.3'}} : PUT;
      instGet {{InstructionName := 'GET'; LibVersion := '1.3'}} : GET;
      instCycleTimer {{InstructionName := 'TON_TIME'; LibVersion := '1.0'}} : TON_TIME;
   END_VAR
BEGIN
   #instCycleTimer(IN := #i_enable AND (#statStep = 0), PT := T#200MS);

   IF NOT #i_enable THEN
      #statStep := 0;
      #statPutReq := FALSE;
      #statGetReq := FALSE;
   ELSE
      CASE #statStep OF
         0:
            #statPutReq := FALSE;
            #statGetReq := FALSE;
            IF #instCycleTimer.Q THEN
               #statPutReq := TRUE;
               #statStep := 10;
            END_IF;
         10:
            IF #statPutDone OR #statPutErr THEN
               #statPutReq := FALSE;
               #statGetReq := TRUE;
               #statStep := 20;
            END_IF;
         20:
            IF #statGetNdr OR #statGetErr THEN
               #statGetReq := FALSE;
               #statStep := 0;
            END_IF;
         ELSE
            #statStep := 0;
      END_CASE;
   END_IF;

   #instPut(
      REQ    := #statPutReq,
      ID     := {connIdHex},
      DONE   => #statPutDone,
      ERROR  => #statPutErr,
      STATUS => #statPutStatus,
      ADDR_1 := P#DB{partnerDb}.DBX0.0 BYTE {s7Bytes},
      SD_1   := ""DB_CommData"".s7PutBuf
   );

   #instGet(
      REQ    := #statGetReq,
      ID     := {connIdHex},
      NDR    => #statGetNdr,
      ERROR  => #statGetErr,
      STATUS => #statGetStatus,
      ADDR_1 := P#DB{partnerDb}.DBX{s7Bytes}.0 BYTE {s7Bytes},
      RD_1   := ""DB_CommData"".s7GetBuf
   );

   #o_error := #statPutErr OR #statGetErr;
   #o_commOk := #i_enable AND NOT #o_error;
   IF #statPutErr THEN
      #o_lastStatus := #statPutStatus;
   ELSIF #statGetErr THEN
      #o_lastStatus := #statGetStatus;
   ELSE
      #o_lastStatus := 16#0000;
   END_IF;
END_FUNCTION_BLOCK
");
        }

        private static void AppendTcpSocketFb(StringBuilder sb, PlcCommSuiteConfig comm)
        {
            var sip = ParseIpv4Octets(comm.SocketRemoteIp);
            string activeLit = comm.SocketActiveConnect ? "TRUE" : "FALSE";
            sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_TcpSocket""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_recvNew : Bool;
      o_recvLen : UDInt;
      o_error : Bool;
      o_status : Word;
   END_VAR
   VAR 
      statConn {{InstructionName := 'TCON_IP_v4'; LibVersion := '1.0'}} : TCON_IP_v4;
      instSend {{InstructionName := 'TSEND_C'; LibVersion := '3.2'}} : TSEND_C;
      instRecv {{InstructionName := 'TRCV_C'; LibVersion := '3.2'}} : TRCV_C;
      statSendDone : Bool;
      statSendBusy : Bool;
      statSendErr : Bool;
      statSendStatus : Word;
      statRecvDone : Bool;
      statRecvBusy : Bool;
      statRecvErr : Bool;
      statRecvStatus : Word;
      statRecvLen : UDInt;
   END_VAR
BEGIN
   #statConn.InterfaceId := 64;
   #statConn.ID := {Math.Max(1, comm.SocketConnId)};
   #statConn.ConnectionType := 11;
   #statConn.ActiveEstablished := {activeLit};
   #statConn.RemoteAddress.ADDR[1] := {sip[0]};
   #statConn.RemoteAddress.ADDR[2] := {sip[1]};
   #statConn.RemoteAddress.ADDR[3] := {sip[2]};
   #statConn.RemoteAddress.ADDR[4] := {sip[3]};
   #statConn.RemotePort := {Math.Max(1, comm.SocketRemotePort)};
   #statConn.LocalPort := {Math.Max(0, comm.SocketLocalPort)};

   #instSend(
      REQ     := #i_enable AND ""DB_CommData"".socketSendReq,
      CONT    := #i_enable,
      LEN     := ""DB_CommData"".socketSendLen,
      CONNECT := #statConn,
      DATA    := ""DB_CommData"".socketSendBuf,
      DONE    => #statSendDone,
      BUSY    => #statSendBusy,
      ERROR   => #statSendErr,
      STATUS  => #statSendStatus
   );

   #instRecv(
      EN_R     := #i_enable,
      CONT     := #i_enable,
      LEN      := 0,
      CONNECT  := #statConn,
      DATA     := ""DB_CommData"".socketRecvBuf,
      ADHOC    := TRUE,
      DONE     => #statRecvDone,
      BUSY     => #statRecvBusy,
      ERROR    => #statRecvErr,
      STATUS   => #statRecvStatus,
      RCVD_LEN => #statRecvLen
   );

   #o_recvNew := #statRecvDone;
   #o_recvLen := #statRecvLen;
   #o_error := #statSendErr OR #statRecvErr;
   IF #statSendErr THEN
      #o_status := #statSendStatus;
   ELSIF #statRecvErr THEN
      #o_status := #statRecvStatus;
   ELSE
      #o_status := 16#0000;
   END_IF;
END_FUNCTION_BLOCK
");
        }

        private static void AppendSerialPtpFb(StringBuilder sb, PlcCommSuiteConfig comm)
        {
            sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_SerialPtp""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_recvNew : Bool;
      o_recvLen : UInt;
      o_error : Bool;
      o_status : Word;
   END_VAR
   VAR 
      instSendP2P {{InstructionName := 'Send_P2P'; LibVersion := '4.0'}} : Send_P2P;
      instRecvP2P {{InstructionName := 'Receive_P2P'; LibVersion := '4.0'}} : Receive_P2P;
      statSendDone : Bool;
      statSendErr : Bool;
      statSendStatus : Word;
      statRecvNdr : Bool;
      statRecvErr : Bool;
      statRecvStatus : Word;
      statRecvLen : UInt;
   END_VAR
BEGIN
   #instSendP2P(
      REQ    := #i_enable AND ""DB_CommData"".ptpSendReq,
      ""PORT"" := {comm.PtpPortHwId},
      BUFFER := ""DB_CommData"".ptpSendBuf,
      LENGTH := ""DB_CommData"".ptpSendLen,
      DONE   => #statSendDone,
      ERROR  => #statSendErr,
      STATUS => #statSendStatus
   );

   #instRecvP2P(
      ""PORT"" := {comm.PtpPortHwId},
      BUFFER := ""DB_CommData"".ptpRecvBuf,
      NDR    => #statRecvNdr,
      ERROR  => #statRecvErr,
      STATUS => #statRecvStatus,
      LENGTH => #statRecvLen
   );

   #o_recvNew := #statRecvNdr;
   #o_recvLen := #statRecvLen;
   #o_error := #statSendErr OR #statRecvErr;
   IF #statSendErr THEN
      #o_status := #statSendStatus;
   ELSIF #statRecvErr THEN
      #o_status := #statRecvStatus;
   ELSE
      #o_status := 16#0000;
   END_IF;
END_FUNCTION_BLOCK
");
        }

        private static void AppendProfinetIoFb(StringBuilder sb, PlcCommSuiteConfig comm)
        {
            int wdMs = Math.Max(500, comm.ProfinetWatchdogMs);
            sb.AppendLine($@"FUNCTION_BLOCK ""FB_Comm_ProfinetIo""
{{ S7_Optimized_Access := 'TRUE' }}
VERSION : 0.1
   VAR_INPUT 
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_online : Bool;
      o_timeoutErr : Bool;
   END_VAR
   VAR 
      statLastRxHeart : Byte := 0;
      statTxHeart : Byte := 0;
      instHeartPulse {{InstructionName := 'TON_TIME'; LibVersion := '1.0'}} : TON_TIME;
      instWatchdog {{InstructionName := 'TON_TIME'; LibVersion := '1.0'}} : TON_TIME;
   END_VAR
BEGIN
   #instHeartPulse(IN := #i_enable AND NOT #instHeartPulse.Q, PT := T#500MS);
   IF #instHeartPulse.Q THEN
      IF #statTxHeart >= 250 THEN
         #statTxHeart := 1;
      ELSE
         #statTxHeart := #statTxHeart + 1;
      END_IF;
   END_IF;
   ""DB_CommData"".pnTxBuf[0] := #statTxHeart;

   #instWatchdog(
      IN := #i_enable AND (""DB_CommData"".pnRxBuf[0] = #statLastRxHeart),
      PT := T#{wdMs}MS
   );
   #statLastRxHeart := ""DB_CommData"".pnRxBuf[0];

   #o_timeoutErr := #instWatchdog.Q;
   #o_online := #i_enable AND NOT #o_timeoutErr;
END_FUNCTION_BLOCK
");
        }

        private static void AppendCommManagerFb(
            StringBuilder sb, bool useRtuMaster, bool useRtuSlave, bool useTcpClient,
            bool useTcpServer, bool useS7, bool useSocket, bool usePtp, bool usePn)
        {
            sb.AppendLine(@"FUNCTION_BLOCK ""FB_Comm_Manager""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
   VAR_INPUT 
      i_firstScan : Bool;
      i_enable : Bool := TRUE;
   END_VAR
   VAR_OUTPUT 
      o_commError : Bool;
   END_VAR
   VAR ");
            if (useRtuMaster) sb.AppendLine("      instRtuMaster : \"FB_Comm_RS485\";");
            if (useRtuSlave) sb.AppendLine("      instRtuSlave : \"FB_Comm_ModbusRtuSlave\";");
            if (useTcpClient) sb.AppendLine("      instTcpClient : \"FB_Comm_Ethernet\";");
            if (useTcpServer) sb.AppendLine("      instTcpServer : \"FB_Comm_ModbusTcpServer\";");
            if (useS7) sb.AppendLine("      instS7PutGet : \"FB_Comm_S7PutGet\";");
            if (useSocket) sb.AppendLine("      instTcpSocket : \"FB_Comm_TcpSocket\";");
            if (usePtp) sb.AppendLine("      instSerialPtp : \"FB_Comm_SerialPtp\";");
            if (usePn) sb.AppendLine("      instProfinetIo : \"FB_Comm_ProfinetIo\";");
            sb.AppendLine(@"   END_VAR
   VAR_TEMP 
      tempErr : Bool;
   END_VAR
BEGIN
   #tempErr := FALSE;");
            if (useRtuMaster) sb.AppendLine("   #instRtuMaster(i_firstScan := #i_firstScan);");
            if (useRtuSlave)
            {
                sb.AppendLine("   #instRtuSlave(i_firstScan := #i_firstScan);");
                sb.AppendLine("   #tempErr := #tempErr OR #instRtuSlave.o_commError;");
            }
            if (useTcpClient) sb.AppendLine("   #instTcpClient(i_enable := #i_enable);");
            if (useTcpServer)
            {
                sb.AppendLine("   #instTcpServer(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instTcpServer.o_error;");
            }
            if (useS7)
            {
                sb.AppendLine("   #instS7PutGet(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instS7PutGet.o_error;");
            }
            if (useSocket)
            {
                sb.AppendLine("   #instTcpSocket(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instTcpSocket.o_error;");
            }
            if (usePtp)
            {
                sb.AppendLine("   #instSerialPtp(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instSerialPtp.o_error;");
            }
            if (usePn)
            {
                sb.AppendLine("   #instProfinetIo(i_enable := #i_enable);");
                sb.AppendLine("   #tempErr := #tempErr OR #instProfinetIo.o_timeoutErr;");
            }
            if (!useRtuMaster && !useRtuSlave && !useTcpClient && !useTcpServer && !useS7 && !useSocket && !usePtp && !usePn)
                sb.AppendLine("   // 当前未启用外部通讯协议，如需启用可在 PLC 根参数「工业通讯协议」中勾选");

            sb.AppendLine(@"   #o_commError := #tempErr;
END_FUNCTION_BLOCK

DATA_BLOCK ""DB_Inst_CommMgr""
{ S7_Optimized_Access := 'TRUE' }
VERSION : 0.1
NON_RETAIN
""FB_Comm_Manager""
BEGIN
END_DATA_BLOCK");
        }

        private static int[] ParseIpv4Octets(string ip)
        {
            var res = new[] { 192, 168, 0, 50 };
            if (string.IsNullOrWhiteSpace(ip)) return res;
            var parts = ip.Trim().Split('.');
            if (parts.Length != 4) return res;
            for (int i = 0; i < 4; i++)
                if (int.TryParse(parts[i], out int b) && b >= 0 && b <= 255) res[i] = b;
            return res;
        }
    }
}
