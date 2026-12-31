using System.Collections.Generic;
using System.Linq;

namespace TiaPlcGen.Core.Models
{
    /// <summary>
    /// 单台 S7-1200 PLC 的全套工业通讯协议配置（8 大主流协议独立模型，便于扩展新协议）
    /// </summary>
    public class PlcCommSuiteConfig
    {
        // 1. RS485 Modbus RTU 主站（若设备勾选 UseRs485 也会自动启用）
        public bool EnableModbusRtuMaster { get; set; }

        // 2. RS485 Modbus RTU 从站
        public bool EnableModbusRtuSlave { get; set; }
        public int RtuSlaveHwId { get; set; } = 269;
        public int RtuSlaveBaudRate { get; set; } = 9600;
        public int RtuSlaveAddress { get; set; } = 2;

        // 3. 以太网 Modbus TCP 客户端（若设备勾选 UseEthernet 也会自动启用）
        public bool EnableModbusTcpClient { get; set; }

        // 4. 以太网 Modbus TCP 服务器（供 MES / 上位机 / 第三方 PLC 读写）
        public bool EnableModbusTcpServer { get; set; }
        public int TcpServerConnId { get; set; } = 10;
        public int TcpServerPort { get; set; } = 502;

        // 5. 西门子 S7 通讯 PUT / GET（多 PLC 跨站点数据交互）
        public bool EnableS7PutGet { get; set; }
        public int S7ConnectionId { get; set; } = 256; // 16#0100
        public int S7PartnerDbNumber { get; set; } = 200;
        public int S7ExchangeBytes { get; set; } = 16;

        // 6. 开放式以太网 TCP Socket（TSEND_C / TRCV_C：对接扫码枪、视觉相机、机械手、MES）
        public bool EnableTcpSocket { get; set; }
        public int SocketConnId { get; set; } = 20;
        public string SocketRemoteIp { get; set; } = "192.168.0.80";
        public int SocketRemotePort { get; set; } = 2000;
        public int SocketLocalPort { get; set; } = 2000;
        public bool SocketActiveConnect { get; set; } = true;

        // 7. 自由口串口 PtP（Send_P2P / Receive_P2P：称重仪表、条码枪、打标机）
        public bool EnableSerialPtp { get; set; }
        public int PtpPortHwId { get; set; } = 269;

        // 8. PROFINET IO / 智能设备 I-Device 报文握手与看门狗监控
        public bool EnableProfinetIo { get; set; }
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
