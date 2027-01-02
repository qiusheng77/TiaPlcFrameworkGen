using System;
using System.Collections.Generic;
using HslCommunication;
using HslCommunication.ModBus;
using HslCommunication.Profinet.Siemens;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.CommBridge
{
    public class ActuatorLiveState
    {
        public ActuatorS7AddressEntry AddressInfo { get; set; }
        public bool AtHome { get; set; }
        public bool AtWork { get; set; }
        public bool HasError { get; set; }
        public string CurrentValueText { get; set; } = "--";
        public string LastCommMessage { get; set; } = "未读取";
    }

    /// <summary>
    /// 基于本地 HslCommunication 库的 S7-1200 在线执行器监控点动与 Modbus 外设预测试服务
    /// </summary>
    public class S1200OnlineMonitorService : IDisposable
    {
        private SiemensS7Net _s7Client;
        public bool IsConnected { get; private set; }
        public string ConnectedIp { get; private set; } = string.Empty;

        public OperateResult ConnectS1200(string ipAddress, int timeoutMs = 2500)
        {
            Disconnect();
            _s7Client = new SiemensS7Net(SiemensPLCS.S1200, ipAddress)
            {
                Rack = 0,
                Slot = 1,
                ConnectTimeOut = timeoutMs,
                ReceiveTimeOut = timeoutMs
            };

            var res = _s7Client.ConnectServer();
            IsConnected = res.IsSuccess;
            ConnectedIp = res.IsSuccess ? ipAddress : string.Empty;
            return res;
        }

        public void Disconnect()
        {
            if (_s7Client != null)
            {
                try { _s7Client.ConnectClose(); } catch { }
                _s7Client = null;
            }
            IsConnected = false;
        }

        /// <summary>
        /// 批量刷新所有绑定了 UDT 的执行器在线实时状态
        /// </summary>
        public List<ActuatorLiveState> ReadAllActuatorStates(IEnumerable<ActuatorS7AddressEntry> entries)
        {
            var list = new List<ActuatorLiveState>();
            foreach (var e in entries)
            {
                var st = new ActuatorLiveState { AddressInfo = e };
                if (!IsConnected || _s7Client == null)
                {
                    st.LastCommMessage = "未连接 PLC";
                    list.Add(st);
                    continue;
                }

                var rHome = !string.IsNullOrEmpty(e.HslStatusHomeAddr) ? _s7Client.ReadBool(e.HslStatusHomeAddr) : OperateResult.CreateSuccessResult(false);
                var rWork = !string.IsNullOrEmpty(e.HslStatusWorkAddr) ? _s7Client.ReadBool(e.HslStatusWorkAddr) : OperateResult.CreateSuccessResult(false);
                var rErr = !string.IsNullOrEmpty(e.HslStatusErrorAddr) ? _s7Client.ReadBool(e.HslStatusErrorAddr) : OperateResult.CreateSuccessResult(false);

                if (!rHome.IsSuccess)
                {
                    st.LastCommMessage = "读取失败: " + rHome.Message;
                }
                else
                {
                    st.AtHome = rHome.Content;
                    st.AtWork = rWork.IsSuccess && rWork.Content;
                    st.HasError = rErr.IsSuccess && rErr.Content;

                    if (!string.IsNullOrEmpty(e.HslValueAddr))
                    {
                        if (e.ValueDataType == "Real")
                        {
                            var rf = _s7Client.ReadFloat(e.HslValueAddr);
                            st.CurrentValueText = rf.IsSuccess ? rf.Content.ToString("0.00") : "ERR";
                        }
                        else
                        {
                            var ri = _s7Client.ReadInt16(e.HslValueAddr);
                            st.CurrentValueText = ri.IsSuccess ? ri.Content.ToString() : "ERR";
                        }
                    }
                    st.LastCommMessage = "在线正常";
                }

                list.Add(st);
            }
            return list;
        }

        /// <summary>
        /// 触发单个位命令（如手动伸出、手动缩回、全局复位）
        /// </summary>
        public OperateResult WriteBitCommand(string hslBitAddress, bool value = true)
        {
            if (!IsConnected || _s7Client == null)
                return new OperateResult("尚未连接 S7-1200 PLC。");
            return _s7Client.Write(hslBitAddress, value);
        }

        /// <summary>
        /// 连续字节块高速批量读取（供 HMI 实时监控 250ms 单包轮询 DB300/DB100，大幅降低 PLC 通讯负荷）
        /// </summary>
        public OperateResult<byte[]> ReadRawBytes(string hslStartAddress, ushort length)
        {
            if (!IsConnected || _s7Client == null)
                return new OperateResult<byte[]>("尚未连接 S7-1200 PLC。");
            return _s7Client.Read(hslStartAddress, length);
        }

        public OperateResult WriteInt16(string hslAddress, short value)
        {
            if (!IsConnected || _s7Client == null)
                return new OperateResult("尚未连接 S7-1200 PLC。");
            return _s7Client.Write(hslAddress, value);
        }

        public OperateResult WriteFloat(string hslAddress, float value)
        {
            if (!IsConnected || _s7Client == null)
                return new OperateResult("尚未连接 S7-1200 PLC。");
            return _s7Client.Write(hslAddress, value);
        }

        /// <summary>
        /// 使用 HslCommunication 快速预测试网口 Modbus TCP 从站寄存器连通性
        /// </summary>
        public static OperateResult<short[]> TestModbusTcpRead(string ip, int port, byte station, string startAddr, ushort length)
        {
            var client = new ModbusTcpNet(ip, port, station)
            {
                ConnectTimeOut = 2000,
                ReceiveTimeOut = 2000
            };
            try
            {
                var conn = client.ConnectServer();
                if (!conn.IsSuccess)
                    return OperateResult.CreateFailedResult<short[]>(conn);
                return client.ReadInt16(startAddr, length);
            }
            finally
            {
                try { client.ConnectClose(); } catch { }
            }
        }

        public void Dispose() => Disconnect();
    }
}
