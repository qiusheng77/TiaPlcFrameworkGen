using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using HslCommunication;
using HslCommunication.Profinet.Siemens;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.HmiRuntime.Services
{
    public class CylLiveState
    {
        public bool ShieldSensor { get; set; }
        public bool AtHome { get; set; } = true;
        public bool AtWork { get; set; }
        public bool HasError { get; set; }
        public bool OutToWork { get; set; }
        public bool OutToHome { get; set; }
        public short ErrorCode { get; set; }
        public short TimeoutSec { get; set; } = 5;
    }

    public class AxisLiveState
    {
        public bool CmdEnable { get; set; }
        public bool Enabled { get; set; }
        public bool Homed { get; set; }
        public bool Busy { get; set; }
        public bool InPos { get; set; }
        public bool HasError { get; set; }
        public bool LimitPos { get; set; }
        public bool LimitNeg { get; set; }
        public bool BrakeReleased { get; set; }
        public short ErrorCode { get; set; }
        public short SelectedPointNo { get; set; } = 1;
        public float ActPos { get; set; }
        public float ActVel { get; set; }
        public float ActTorque { get; set; }
        public float TargetPos { get; set; }
        public float TargetVel { get; set; } = 100f;
        public float PointEditPos { get; set; }
        public float[] LocalSimPoints { get; set; } = new float[17];
    }

    public class AlarmHistoryRecord
    {
        public string Timestamp { get; set; } = string.Empty;
        public string EventType { get; set; } = "触发";
        public string AlarmCode { get; set; } = string.Empty;
        public string Severity { get; set; } = string.Empty;
        public string StationName { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string S7Address { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// 一帧完整的 PLC 状态快照（由后台 200ms 批量轮询线程或离线仿真器原子刷新）
    /// </summary>
    public class HmiRuntimeSnapshot
    {
        public bool IsOnlineS7 { get; set; }
        public bool CommHealthy { get; set; }
        public string CommStatusText { get; set; } = "离线交互仿真模式";

        public bool InAuto { get; set; }
        public bool InManual { get; set; } = true;
        public bool AllReady { get; set; } = true;
        public bool AllHomed { get; set; }
        public bool AnyAlarm { get; set; }
        public bool AllRunning { get; set; }
        public bool CmdPause { get; set; }
        public bool EStopOk { get; set; } = true;
        public bool CommHeartbeat { get; set; }

        public short ActiveAlarmCount { get; set; }
        public short CurrentRecipeId { get; set; } = 1;
        public short GlobalSpeedPct { get; set; } = 85;
        public short MachineStateCode { get; set; }
        public int ProdTotalCount { get; set; } = 1280;
        public int ProdOkCount { get; set; } = 1269;
        public int ProdNgCount { get; set; } = 11;
        public float CycleTimeSec { get; set; } = 3.2f;
        public int PlcScanHeartCnt { get; set; }

        public bool[] DiBits { get; set; } = new bool[256];
        public bool[] DoBits { get; set; } = new bool[256];
        public short[] AiRaw { get; set; } = new short[32];
        public short[] AoRaw { get; set; } = new short[32];

        public Dictionary<int, CylLiveState> CylStates { get; set; } = new Dictionary<int, CylLiveState>();
        public Dictionary<int, CylLiveState> NozzleStates { get; set; } = new Dictionary<int, CylLiveState>();
        public Dictionary<int, AxisLiveState> AxisStates { get; set; } = new Dictionary<int, AxisLiveState>();
        public HashSet<int> ActiveAlarmBits { get; set; } = new HashSet<int>();
        public Dictionary<string, string> CustomTagValues { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 工业级 S7-1200/1500 高频批量轮询与离线无缝仿真引擎：
    /// - 在线态：每 200ms 仅发 3~5 个连续块读报文（DB300.0[320B] + DB100.10[32B] + 活动槽位段），零卡顿、低负载、绝不直连物理 IO！
    /// - 离线态：内置气缸/伺服运动/10点位示教/256位报警历史仿真，随时可在无 PLC 环境下演示验收！
    /// </summary>
    public class HmiS7RuntimeEngine : IDisposable
    {
        private readonly HmiRuntimeProjectModel _project;
        private readonly object _sync = new object();
        private readonly string _alarmHistoryCsvPath;

        private SiemensS7Net _s7;
        private Timer _pollTimer;
        private int _pollingBusy;
        private bool _isOnlineS7;
        private bool _disposed;

        private readonly HmiRuntimeSnapshot _state = new HmiRuntimeSnapshot();
        private readonly HashSet<int> _prevAlarmBits = new HashSet<int>();
        private readonly List<AlarmHistoryRecord> _alarmHistory = new List<AlarmHistoryRecord>();

        public event Action<HmiRuntimeSnapshot> SnapshotUpdated;

        public HmiS7RuntimeEngine(HmiRuntimeProjectModel project, string workDir)
        {
            _project = project ?? throw new ArgumentNullException(nameof(project));
            string dir = string.IsNullOrWhiteSpace(workDir) ? AppDomain.CurrentDomain.BaseDirectory : workDir;
            _alarmHistoryCsvPath = Path.Combine(dir, "alarm_history.csv");

            InitSlotDictionaries();
            _pollTimer = new Timer(OnPollTick, null, 200, 200);
        }

        private void InitSlotDictionaries()
        {
            lock (_sync)
            {
                foreach (var c in _project.CylSlots)
                    _state.CylStates[c.SlotIndex] = new CylLiveState { AtHome = true, OutToHome = true };
                foreach (var n in _project.NozzleSlots)
                    _state.NozzleStates[n.SlotIndex] = new CylLiveState { AtHome = true };
                foreach (var a in _project.AxisSlots)
                {
                    var st = new AxisLiveState { SelectedPointNo = 1, TargetVel = 100f };
                    for (int p = 1; p <= 10; p++) st.LocalSimPoints[p] = (p - 1) * 25.0f;
                    st.PointEditPos = st.LocalSimPoints[1];
                    _state.AxisStates[a.SlotIndex] = st;
                }
                foreach (var ct in _project.CustomTags)
                    _state.CustomTagValues[ct.Name] = ct.DataType.Equals("Bool", StringComparison.OrdinalIgnoreCase) ? "False" : "0";
            }
        }

        public bool IsOnlineS7
        {
            get { lock (_sync) return _isOnlineS7; }
        }

        public HmiRuntimeSnapshot GetSnapshotCopy()
        {
            lock (_sync)
            {
                return CloneSnapshotLocked();
            }
        }

        public List<AlarmHistoryRecord> GetAlarmHistory()
        {
            lock (_sync) return _alarmHistory.ToList();
        }

        public OperateResult ConnectOnline(string ip, byte rack, byte slot, int timeoutMs = 2000)
        {
            DisconnectOnline();
            try
            {
                var client = new SiemensS7Net(SiemensPLCS.S1200, ip)
                {
                    Rack = rack,
                    Slot = slot,
                    ConnectTimeOut = timeoutMs,
                    ReceiveTimeOut = timeoutMs
                };
                var res = client.ConnectServer();
                if (!res.IsSuccess)
                {
                    try { client.ConnectClose(); } catch { }
                    lock (_sync)
                    {
                        _isOnlineS7 = false;
                        _state.IsOnlineS7 = false;
                        _state.CommHealthy = false;
                        _state.CommStatusText = $"连接失败 ({ip}): {res.Message}";
                    }
                    return res;
                }

                lock (_sync)
                {
                    _s7 = client;
                    _isOnlineS7 = true;
                    _project.PlcIpAddress = ip;
                    _project.Rack = rack;
                    _project.Slot = slot;
                    _state.IsOnlineS7 = true;
                    _state.CommHealthy = true;
                    _state.CommStatusText = $"S7-1200 在线 ({ip} · DB{_project.BridgeDbNumber})";
                }
                return OperateResult.CreateSuccessResult();
            }
            catch (Exception ex)
            {
                return new OperateResult(ex.Message);
            }
        }

        public void DisconnectOnline()
        {
            lock (_sync)
            {
                if (_s7 != null)
                {
                    try { _s7.ConnectClose(); } catch { }
                    _s7 = null;
                }
                _isOnlineS7 = false;
                _state.IsOnlineS7 = false;
                _state.CommHealthy = true;
                _state.CommStatusText = $"离线交互仿真模式 (DB{_project.BridgeDbNumber})";
            }
        }

        private void OnPollTick(object _)
        {
            if (_disposed || Interlocked.Exchange(ref _pollingBusy, 1) == 1) return;
            try
            {
                HmiRuntimeSnapshot snap;
                if (IsOnlineS7)
                    snap = PollS7Once();
                else
                    snap = StepOfflineSimulation();

                SnapshotUpdated?.Invoke(snap);
            }
            catch
            {
                // 保持轮询线程健壮不退出
            }
            finally
            {
                Interlocked.Exchange(ref _pollingBusy, 0);
            }
        }

        private HmiRuntimeSnapshot PollS7Once()
        {
            SiemensS7Net client;
            lock (_sync) client = _s7;
            if (client == null) return StepOfflineSimulation();

            int dbB = _project.BridgeDbNumber;
            int dbC = _project.CentralDbNumber;

            // 1. 批量读取 DB300.0..319 (Sys 64B + IoMonitor 256B = 320 字节单包)
            var rHead = client.Read($"DB{dbB}.0", 320);
            if (!rHead.IsSuccess || rHead.Content == null || rHead.Content.Length < 320)
            {
                lock (_sync)
                {
                    _state.CommHealthy = false;
                    _state.CommStatusText = $"通讯中断 ({_project.PlcIpAddress}): {rHead.Message}";
                    return CloneSnapshotLocked();
                }
            }

            // 2. 批量读取 DB100.10..41 (256 位离散报警字 32 字节单包)
            var rAlm = client.Read($"DB{dbC}.{AlarmCatalogService.AlarmWordsStartByteOffset}", 32);

            // 3. 按需批量读取气缸、吸嘴、伺服轴槽位连续内存
            byte[] cylBuf = null;
            if (_project.CylSlots.Count > 0)
            {
                int maxIdx = _project.CylSlots.Max(c => c.SlotIndex);
                var rc = client.Read($"DB{dbB}.{HmiIntermediateMapService.OffsetCylSlots}", (ushort)(maxIdx * HmiIntermediateMapService.CylSlotStride));
                if (rc.IsSuccess) cylBuf = rc.Content;
            }

            byte[] nzBuf = null;
            if (_project.NozzleSlots.Count > 0)
            {
                int maxIdx = _project.NozzleSlots.Max(n => n.SlotIndex);
                var rn = client.Read($"DB{dbB}.{HmiIntermediateMapService.OffsetNozzleSlots}", (ushort)(maxIdx * HmiIntermediateMapService.NozzleSlotStride));
                if (rn.IsSuccess) nzBuf = rn.Content;
            }

            byte[] axisBuf = null;
            if (_project.AxisSlots.Count > 0)
            {
                int maxIdx = _project.AxisSlots.Max(a => a.SlotIndex);
                var ra = client.Read($"DB{dbB}.{HmiIntermediateMapService.OffsetAxisSlots}", (ushort)(maxIdx * HmiIntermediateMapService.AxisSlotStride));
                if (ra.IsSuccess) axisBuf = ra.Content;
            }

            byte[] customBuf = null;
            if (_project.CustomTags.Count > 0)
            {
                var ru = client.Read($"DB{dbB}.{HmiIntermediateMapService.OffsetCustomBool}", 200);
                if (ru.IsSuccess) customBuf = ru.Content;
            }

            lock (_sync)
            {
                byte[] b = rHead.Content;
                _state.CommHealthy = true;
                _state.CommStatusText = $"S7-1200 在线 ({_project.PlcIpAddress} · DB{dbB})";

                _state.CmdPause = ReadBit(b, 0, 4);
                _state.InAuto = ReadBit(b, 1, 0);
                _state.InManual = ReadBit(b, 1, 1);
                _state.AllReady = ReadBit(b, 1, 2);
                _state.AllHomed = ReadBit(b, 1, 3);
                _state.AnyAlarm = ReadBit(b, 1, 4);
                _state.AllRunning = ReadBit(b, 1, 5);
                _state.EStopOk = ReadBit(b, 1, 6);
                _state.CommHeartbeat = ReadBit(b, 1, 7);

                _state.ActiveAlarmCount = ReadInt16BE(b, 2);
                _state.CurrentRecipeId = ReadInt16BE(b, 4);
                _state.GlobalSpeedPct = ReadInt16BE(b, 6);
                _state.MachineStateCode = ReadInt16BE(b, 8);
                _state.ProdTotalCount = ReadInt32BE(b, 12);
                _state.ProdOkCount = ReadInt32BE(b, 16);
                _state.ProdNgCount = ReadInt32BE(b, 20);
                _state.CycleTimeSec = ReadFloatBE(b, 24);
                _state.PlcScanHeartCnt = ReadInt32BE(b, 28);

                for (int i = 0; i < 256; i++)
                {
                    _state.DiBits[i] = ReadBit(b, 64 + i / 8, i % 8);
                    _state.DoBits[i] = ReadBit(b, 96 + i / 8, i % 8);
                }
                for (int i = 0; i < 32; i++)
                {
                    _state.AiRaw[i] = ReadInt16BE(b, 128 + i * 2);
                    _state.AoRaw[i] = ReadInt16BE(b, 192 + i * 2);
                }

                if (cylBuf != null)
                {
                    foreach (var c in _project.CylSlots)
                        DecodeCylSlot(cylBuf, (c.SlotIndex - 1) * 12, _state.CylStates[c.SlotIndex]);
                }
                if (nzBuf != null)
                {
                    foreach (var n in _project.NozzleSlots)
                        DecodeCylSlot(nzBuf, (n.SlotIndex - 1) * 12, _state.NozzleStates[n.SlotIndex]);
                }
                if (axisBuf != null)
                {
                    foreach (var a in _project.AxisSlots)
                        DecodeAxisSlot(axisBuf, (a.SlotIndex - 1) * 40, _state.AxisStates[a.SlotIndex]);
                }
                if (customBuf != null)
                {
                    foreach (var ct in _project.CustomTags)
                    {
                        int rel = ct.ByteOffset - HmiIntermediateMapService.OffsetCustomBool;
                        if (rel < 0 || rel >= customBuf.Length) continue;
                        if (ct.DataType.Equals("Bool", StringComparison.OrdinalIgnoreCase) && ct.BitOffset >= 0)
                            _state.CustomTagValues[ct.Name] = ReadBit(customBuf, rel, ct.BitOffset).ToString();
                        else if (ct.DataType.Equals("Real", StringComparison.OrdinalIgnoreCase) && rel + 3 < customBuf.Length)
                            _state.CustomTagValues[ct.Name] = ReadFloatBE(customBuf, rel).ToString("0.00");
                        else if (rel + 1 < customBuf.Length)
                            _state.CustomTagValues[ct.Name] = ReadInt16BE(customBuf, rel).ToString();
                    }
                }

                if (rAlm.IsSuccess && rAlm.Content != null && rAlm.Content.Length >= 32)
                {
                    var curBits = new HashSet<int>();
                    foreach (var alm in _project.Alarms)
                    {
                        int byteIdx = alm.S7ByteOffset - AlarmCatalogService.AlarmWordsStartByteOffset;
                        if (byteIdx >= 0 && byteIdx < rAlm.Content.Length && ReadBit(rAlm.Content, byteIdx, alm.S7BitOffset))
                            curBits.Add(alm.BitIndex);
                    }
                    UpdateAlarmEdgesLocked(curBits);
                }

                return CloneSnapshotLocked();
            }
        }

        private HmiRuntimeSnapshot StepOfflineSimulation()
        {
            lock (_sync)
            {
                _state.IsOnlineS7 = false;
                _state.CommHealthy = true;
                _state.PlcScanHeartCnt++;
                if (_state.PlcScanHeartCnt % 3 == 0) _state.CommHeartbeat = !_state.CommHeartbeat;

                if (_state.AllRunning && !_state.CmdPause && !_state.AnyAlarm && _state.PlcScanHeartCnt % 12 == 0)
                {
                    _state.ProdTotalCount++;
                    _state.ProdOkCount++;
                }

                _state.ActiveAlarmCount = (short)_state.ActiveAlarmBits.Count;
                _state.AnyAlarm = _state.ActiveAlarmBits.Count > 0;
                _state.AllReady = !_state.AnyAlarm && _state.EStopOk;
                if (_state.AnyAlarm) { _state.AllRunning = false; _state.MachineStateCode = 4; }
                else if (_state.CmdPause) _state.MachineStateCode = 3;
                else if (_state.AllRunning) _state.MachineStateCode = 2;
                else _state.MachineStateCode = 0;

                return CloneSnapshotLocked();
            }
        }

        // ==================== 统一命令下发接口（在线写 DB300 / 离线更新仿真态） ====================

        public void CmdSysAuto() => DispatchSysCmd(0, s => { s.InAuto = true; s.InManual = false; });
        public void CmdSysManual() => DispatchSysCmd(1, s => { s.InAuto = false; s.InManual = true; s.AllRunning = false; s.CmdPause = false; });
        public void CmdSysStart() => DispatchSysCmd(2, s => { if (!s.AnyAlarm) { s.InAuto = true; s.InManual = false; s.AllRunning = true; s.CmdPause = false; } });
        public void CmdSysStop() => DispatchSysCmd(3, s => { s.AllRunning = false; s.CmdPause = false; });
        public void CmdSysPauseToggle()
        {
            bool next;
            lock (_sync) { next = !_state.CmdPause; _state.CmdPause = next; }
            WriteBitIfOnline(_project.BridgeDbNumber, 0, 4, next);
            EmitSnapshotNow();
        }
        public void CmdSysResetAll()
        {
            WriteBitIfOnline(_project.BridgeDbNumber, 0, 5, true);
            lock (_sync)
            {
                UpdateAlarmEdgesLocked(new HashSet<int>());
                foreach (var c in _state.CylStates.Values) { c.HasError = false; c.ErrorCode = 0; }
                foreach (var n in _state.NozzleStates.Values) { n.HasError = false; n.ErrorCode = 0; }
                foreach (var a in _state.AxisStates.Values) { a.HasError = false; a.ErrorCode = 0; }
            }
            EmitSnapshotNow();
        }
        public void CmdSysHomeAll()
        {
            DispatchSysCmd(6, s =>
            {
                s.AllHomed = true;
                foreach (var c in s.CylStates.Values) { c.AtHome = true; c.AtWork = false; c.OutToHome = true; c.OutToWork = false; }
                foreach (var a in s.AxisStates.Values) { a.Enabled = true; a.Homed = true; a.ActPos = 0f; a.InPos = true; }
            });
        }
        public void CmdSysBuzzerMute() => WriteBitIfOnline(_project.BridgeDbNumber, 0, 7, true);

        public void CmdSetRecipeAndSpeed(short recipeId, short speedPct)
        {
            recipeId = Math.Max((short)1, Math.Min((short)16, recipeId));
            speedPct = Math.Max((short)10, Math.Min((short)100, speedPct));
            lock (_sync)
            {
                _state.CurrentRecipeId = recipeId;
                _state.GlobalSpeedPct = speedPct;
            }
            WriteInt16IfOnline(_project.BridgeDbNumber, 4, recipeId);
            WriteInt16IfOnline(_project.BridgeDbNumber, 6, speedPct);
            EmitSnapshotNow();
        }

        public void CmdCylAction(HmiRuntimeCylSlotItem slot, bool toWork)
        {
            WriteBitIfOnline(_project.BridgeDbNumber, slot.BaseByteOffset, toWork ? 0 : 1, true);
            if (!IsOnlineS7)
            {
                lock (_sync)
                {
                    var dict = slot.IsNozzle ? _state.NozzleStates : _state.CylStates;
                    if (dict.TryGetValue(slot.SlotIndex, out var st))
                    {
                        st.AtWork = toWork;
                        st.AtHome = !toWork;
                        st.OutToWork = toWork;
                        st.OutToHome = !toWork;
                    }
                }
                EmitSnapshotNow();
            }
        }

        public void CmdCylShieldToggle(HmiRuntimeCylSlotItem slot)
        {
            bool next;
            lock (_sync)
            {
                var dict = slot.IsNozzle ? _state.NozzleStates : _state.CylStates;
                var st = dict[slot.SlotIndex];
                next = !st.ShieldSensor;
                st.ShieldSensor = next;
            }
            WriteBitIfOnline(_project.BridgeDbNumber, slot.BaseByteOffset, 2, next);
            EmitSnapshotNow();
        }

        public void CmdAxisEnableToggle(HmiRuntimeAxisSlotItem axis)
        {
            bool next;
            lock (_sync)
            {
                var st = _state.AxisStates[axis.SlotIndex];
                next = !st.Enabled;
                st.CmdEnable = next;
                if (!_isOnlineS7) st.Enabled = next;
            }
            WriteBitIfOnline(_project.BridgeDbNumber, axis.BaseByteOffset, 0, next);
            EmitSnapshotNow();
        }

        public void CmdAxisHome(HmiRuntimeAxisSlotItem axis)
        {
            WriteBitIfOnline(_project.BridgeDbNumber, axis.BaseByteOffset, 1, true);
            if (!IsOnlineS7)
            {
                lock (_sync)
                {
                    var st = _state.AxisStates[axis.SlotIndex];
                    st.Enabled = true;
                    st.Homed = true;
                    st.ActPos = 0f;
                    st.InPos = true;
                }
                EmitSnapshotNow();
            }
        }

        public void CmdAxisJog(HmiRuntimeAxisSlotItem axis, bool forward, bool pressed)
        {
            WriteBitIfOnline(_project.BridgeDbNumber, axis.BaseByteOffset, forward ? 2 : 3, pressed);
            if (!IsOnlineS7)
            {
                lock (_sync)
                {
                    var st = _state.AxisStates[axis.SlotIndex];
                    st.Busy = pressed;
                    if (pressed)
                    {
                        st.Enabled = true;
                        st.ActPos += forward ? 5.0f : -5.0f;
                        st.ActVel = forward ? 30.0f : -30.0f;
                    }
                    else
                    {
                        st.ActVel = 0f;
                    }
                }
                EmitSnapshotNow();
            }
        }

        public void CmdAxisMoveAbs(HmiRuntimeAxisSlotItem axis, float targetPos, float targetVel)
        {
            WriteFloatIfOnline(_project.BridgeDbNumber, axis.BaseByteOffset + 20, targetPos);
            WriteFloatIfOnline(_project.BridgeDbNumber, axis.BaseByteOffset + 24, targetVel);
            WriteBitIfOnline(_project.BridgeDbNumber, axis.BaseByteOffset, 4, true);
            if (!IsOnlineS7)
            {
                lock (_sync)
                {
                    var st = _state.AxisStates[axis.SlotIndex];
                    st.Enabled = true;
                    st.TargetPos = targetPos;
                    st.TargetVel = targetVel;
                    st.ActPos = targetPos;
                    st.InPos = true;
                    st.Busy = false;
                }
                EmitSnapshotNow();
            }
        }

        public void CmdAxisStop(HmiRuntimeAxisSlotItem axis)
        {
            WriteBitIfOnline(_project.BridgeDbNumber, axis.BaseByteOffset, 5, true);
            if (!IsOnlineS7)
            {
                lock (_sync)
                {
                    var st = _state.AxisStates[axis.SlotIndex];
                    st.Busy = false;
                    st.ActVel = 0f;
                }
                EmitSnapshotNow();
            }
        }

        public void CmdAxisSelectPoint(HmiRuntimeAxisSlotItem axis, short pointNo)
        {
            pointNo = Math.Max((short)1, Math.Min((short)16, pointNo));
            WriteInt16IfOnline(_project.BridgeDbNumber, axis.BaseByteOffset + 4, pointNo);
            lock (_sync)
            {
                var st = _state.AxisStates[axis.SlotIndex];
                st.SelectedPointNo = pointNo;
                if (!_isOnlineS7 && pointNo >= 1 && pointNo < st.LocalSimPoints.Length)
                    st.PointEditPos = st.LocalSimPoints[pointNo];
            }
            EmitSnapshotNow();
        }

        public void CmdAxisTeachCurrentPoint(HmiRuntimeAxisSlotItem axis, short pointNo)
        {
            pointNo = Math.Max((short)1, Math.Min((short)16, pointNo));
            WriteInt16IfOnline(_project.BridgeDbNumber, axis.BaseByteOffset + 4, pointNo);
            WriteBitIfOnline(_project.BridgeDbNumber, axis.BaseByteOffset + 6, 0, true);
            if (!IsOnlineS7)
            {
                lock (_sync)
                {
                    var st = _state.AxisStates[axis.SlotIndex];
                    st.SelectedPointNo = pointNo;
                    st.LocalSimPoints[pointNo] = st.ActPos;
                    st.PointEditPos = st.ActPos;
                }
                EmitSnapshotNow();
            }
        }

        public void CmdToggleSimIoBit(string direction, int slotIndex)
        {
            if (IsOnlineS7) return;
            lock (_sync)
            {
                if (direction == "DI" && slotIndex >= 0 && slotIndex < 256)
                    _state.DiBits[slotIndex] = !_state.DiBits[slotIndex];
                else if (direction == "DO" && slotIndex >= 0 && slotIndex < 256)
                    _state.DoBits[slotIndex] = !_state.DoBits[slotIndex];
            }
            EmitSnapshotNow();
        }

        public void CmdToggleSimAlarm(int bitIndex)
        {
            if (IsOnlineS7) return;
            lock (_sync)
            {
                var next = new HashSet<int>(_state.ActiveAlarmBits);
                if (!next.Add(bitIndex)) next.Remove(bitIndex);
                UpdateAlarmEdgesLocked(next);
            }
            EmitSnapshotNow();
        }

        public void CmdWriteCustomTag(HmiRuntimeCustomTagItem tag, string rawValue)
        {
            if (tag == null) return;
            if (tag.DataType.Equals("Bool", StringComparison.OrdinalIgnoreCase))
            {
                bool b = rawValue == "1" || rawValue.Equals("true", StringComparison.OrdinalIgnoreCase);
                WriteBitIfOnline(_project.BridgeDbNumber, tag.ByteOffset, Math.Max(0, tag.BitOffset), b);
                lock (_sync) _state.CustomTagValues[tag.Name] = b.ToString();
            }
            else if (tag.DataType.Equals("Real", StringComparison.OrdinalIgnoreCase) && float.TryParse(rawValue, out float fv))
            {
                WriteFloatIfOnline(_project.BridgeDbNumber, tag.ByteOffset, fv);
                lock (_sync) _state.CustomTagValues[tag.Name] = fv.ToString("0.00");
            }
            else if (short.TryParse(rawValue, out short sv))
            {
                WriteInt16IfOnline(_project.BridgeDbNumber, tag.ByteOffset, sv);
                lock (_sync) _state.CustomTagValues[tag.Name] = sv.ToString();
            }
            EmitSnapshotNow();
        }

        public string ExportAlarmHistoryCsv(string targetPath = null)
        {
            string outPath = string.IsNullOrWhiteSpace(targetPath) ? _alarmHistoryCsvPath : targetPath;
            var rows = new List<List<string>>
            {
                new List<string> { "时间", "事件类型", "报警代码", "级别", "所属工位", "所属设备", "S7地址", "报警内容说明" }
            };
            lock (_sync)
            {
                foreach (var h in _alarmHistory)
                    rows.Add(new List<string> { h.Timestamp, h.EventType, h.AlarmCode, h.Severity, h.StationName, h.DeviceName, h.S7Address, h.Message });
            }
            SimpleXlsxCodec.WriteCsv(outPath, rows, emitUtf8Bom: true);
            return outPath;
        }

        private void DispatchSysCmd(int bit, Action<HmiRuntimeSnapshot> offlineEffect)
        {
            WriteBitIfOnline(_project.BridgeDbNumber, 0, bit, true);
            if (!IsOnlineS7)
            {
                lock (_sync) offlineEffect(_state);
                EmitSnapshotNow();
            }
        }

        private void WriteBitIfOnline(int db, int byteOff, int bitOff, bool val)
        {
            SiemensS7Net client;
            lock (_sync) client = _isOnlineS7 ? _s7 : null;
            if (client == null) return;
            try { client.Write($"DB{db}.{byteOff}.{bitOff}", val); } catch { }
        }

        private void WriteInt16IfOnline(int db, int byteOff, short val)
        {
            SiemensS7Net client;
            lock (_sync) client = _isOnlineS7 ? _s7 : null;
            if (client == null) return;
            try { client.Write($"DB{db}.{byteOff}", val); } catch { }
        }

        private void WriteFloatIfOnline(int db, int byteOff, float val)
        {
            SiemensS7Net client;
            lock (_sync) client = _isOnlineS7 ? _s7 : null;
            if (client == null) return;
            try { client.Write($"DB{db}.{byteOff}", val); } catch { }
        }

        private void UpdateAlarmEdgesLocked(HashSet<int> currentBits)
        {
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            bool anyEdge = false;

            foreach (int b in currentBits)
            {
                if (!_prevAlarmBits.Contains(b))
                {
                    AppendHistoryLocked(now, "触发", b);
                    anyEdge = true;
                }
            }
            foreach (int b in _prevAlarmBits)
            {
                if (!currentBits.Contains(b))
                {
                    AppendHistoryLocked(now, "恢复", b);
                    anyEdge = true;
                }
            }

            _prevAlarmBits.Clear();
            foreach (int b in currentBits) _prevAlarmBits.Add(b);
            _state.ActiveAlarmBits = new HashSet<int>(currentBits);
            _state.ActiveAlarmCount = (short)currentBits.Count;
            _state.AnyAlarm = currentBits.Count > 0;

            if (anyEdge)
            {
                try { ExportAlarmHistoryCsv(_alarmHistoryCsvPath); } catch { }
            }
        }

        private void AppendHistoryLocked(string ts, string evt, int bitIndex)
        {
            var meta = _project.Alarms.FirstOrDefault(a => a.BitIndex == bitIndex);
            _alarmHistory.Insert(0, new AlarmHistoryRecord
            {
                Timestamp = ts,
                EventType = evt,
                AlarmCode = meta?.AlarmCode ?? $"ALM_{bitIndex:D3}",
                Severity = meta?.Severity ?? "高(停机)",
                StationName = meta?.StationName ?? "全线系统",
                DeviceName = meta?.DeviceName ?? "PLC",
                S7Address = meta?.S7Address ?? $"DB{_project.CentralDbNumber}",
                Message = meta?.Message ?? $"报警位 #{bitIndex}"
            });
            if (_alarmHistory.Count > 500)
                _alarmHistory.RemoveRange(500, _alarmHistory.Count - 500);
        }

        private void EmitSnapshotNow()
        {
            HmiRuntimeSnapshot snap;
            lock (_sync) snap = CloneSnapshotLocked();
            SnapshotUpdated?.Invoke(snap);
        }

        private HmiRuntimeSnapshot CloneSnapshotLocked()
        {
            var copy = new HmiRuntimeSnapshot
            {
                IsOnlineS7 = _state.IsOnlineS7,
                CommHealthy = _state.CommHealthy,
                CommStatusText = _state.CommStatusText,
                InAuto = _state.InAuto,
                InManual = _state.InManual,
                AllReady = _state.AllReady,
                AllHomed = _state.AllHomed,
                AnyAlarm = _state.AnyAlarm,
                AllRunning = _state.AllRunning,
                CmdPause = _state.CmdPause,
                EStopOk = _state.EStopOk,
                CommHeartbeat = _state.CommHeartbeat,
                ActiveAlarmCount = _state.ActiveAlarmCount,
                CurrentRecipeId = _state.CurrentRecipeId,
                GlobalSpeedPct = _state.GlobalSpeedPct,
                MachineStateCode = _state.MachineStateCode,
                ProdTotalCount = _state.ProdTotalCount,
                ProdOkCount = _state.ProdOkCount,
                ProdNgCount = _state.ProdNgCount,
                CycleTimeSec = _state.CycleTimeSec,
                PlcScanHeartCnt = _state.PlcScanHeartCnt,
                DiBits = (bool[])_state.DiBits.Clone(),
                DoBits = (bool[])_state.DoBits.Clone(),
                AiRaw = (short[])_state.AiRaw.Clone(),
                AoRaw = (short[])_state.AoRaw.Clone(),
                ActiveAlarmBits = new HashSet<int>(_state.ActiveAlarmBits),
                CustomTagValues = new Dictionary<string, string>(_state.CustomTagValues, StringComparer.OrdinalIgnoreCase)
            };

            foreach (var kv in _state.CylStates)
                copy.CylStates[kv.Key] = new CylLiveState
                {
                    ShieldSensor = kv.Value.ShieldSensor, AtHome = kv.Value.AtHome, AtWork = kv.Value.AtWork,
                    HasError = kv.Value.HasError, OutToWork = kv.Value.OutToWork, OutToHome = kv.Value.OutToHome,
                    ErrorCode = kv.Value.ErrorCode, TimeoutSec = kv.Value.TimeoutSec
                };
            foreach (var kv in _state.NozzleStates)
                copy.NozzleStates[kv.Key] = new CylLiveState
                {
                    ShieldSensor = kv.Value.ShieldSensor, AtHome = kv.Value.AtHome, AtWork = kv.Value.AtWork,
                    HasError = kv.Value.HasError, OutToWork = kv.Value.OutToWork, OutToHome = kv.Value.OutToHome,
                    ErrorCode = kv.Value.ErrorCode, TimeoutSec = kv.Value.TimeoutSec
                };
            foreach (var kv in _state.AxisStates)
                copy.AxisStates[kv.Key] = new AxisLiveState
                {
                    CmdEnable = kv.Value.CmdEnable, Enabled = kv.Value.Enabled, Homed = kv.Value.Homed,
                    Busy = kv.Value.Busy, InPos = kv.Value.InPos, HasError = kv.Value.HasError,
                    LimitPos = kv.Value.LimitPos, LimitNeg = kv.Value.LimitNeg, BrakeReleased = kv.Value.BrakeReleased,
                    ErrorCode = kv.Value.ErrorCode, SelectedPointNo = kv.Value.SelectedPointNo,
                    ActPos = kv.Value.ActPos, ActVel = kv.Value.ActVel, ActTorque = kv.Value.ActTorque,
                    TargetPos = kv.Value.TargetPos, TargetVel = kv.Value.TargetVel, PointEditPos = kv.Value.PointEditPos,
                    LocalSimPoints = (float[])kv.Value.LocalSimPoints.Clone()
                };
            return copy;
        }

        private static void DecodeCylSlot(byte[] buf, int off, CylLiveState st)
        {
            if (off < 0 || off + 11 >= buf.Length) return;
            st.ShieldSensor = ReadBit(buf, off, 2);
            st.AtHome = ReadBit(buf, off + 1, 0);
            st.AtWork = ReadBit(buf, off + 1, 1);
            st.HasError = ReadBit(buf, off + 1, 2);
            st.OutToWork = ReadBit(buf, off + 1, 3);
            st.OutToHome = ReadBit(buf, off + 1, 4);
            st.ErrorCode = ReadInt16BE(buf, off + 2);
            st.TimeoutSec = ReadInt16BE(buf, off + 8);
        }

        private static void DecodeAxisSlot(byte[] buf, int off, AxisLiveState st)
        {
            if (off < 0 || off + 39 >= buf.Length) return;
            st.CmdEnable = ReadBit(buf, off, 0);
            st.Enabled = ReadBit(buf, off + 1, 0);
            st.Homed = ReadBit(buf, off + 1, 1);
            st.Busy = ReadBit(buf, off + 1, 2);
            st.InPos = ReadBit(buf, off + 1, 3);
            st.HasError = ReadBit(buf, off + 1, 4);
            st.LimitPos = ReadBit(buf, off + 1, 5);
            st.LimitNeg = ReadBit(buf, off + 1, 6);
            st.BrakeReleased = ReadBit(buf, off + 1, 7);
            st.ErrorCode = ReadInt16BE(buf, off + 2);
            st.SelectedPointNo = ReadInt16BE(buf, off + 4);
            st.ActPos = ReadFloatBE(buf, off + 8);
            st.ActVel = ReadFloatBE(buf, off + 12);
            st.ActTorque = ReadFloatBE(buf, off + 16);
            st.TargetPos = ReadFloatBE(buf, off + 20);
            st.TargetVel = ReadFloatBE(buf, off + 24);
            st.PointEditPos = ReadFloatBE(buf, off + 32);
        }

        private static bool ReadBit(byte[] buf, int byteIdx, int bitIdx)
            => byteIdx >= 0 && byteIdx < buf.Length && (buf[byteIdx] & (1 << bitIdx)) != 0;

        private static short ReadInt16BE(byte[] buf, int off)
            => (short)((buf[off] << 8) | buf[off + 1]);

        private static int ReadInt32BE(byte[] buf, int off)
            => (buf[off] << 24) | (buf[off + 1] << 16) | (buf[off + 2] << 8) | buf[off + 3];

        private static float ReadFloatBE(byte[] buf, int off)
        {
            byte[] tmp = { buf[off + 3], buf[off + 2], buf[off + 1], buf[off] };
            return BitConverter.ToSingle(tmp, 0);
        }

        public void Dispose()
        {
            _disposed = true;
            try { _pollTimer?.Dispose(); } catch { }
            DisconnectOnline();
        }
    }
}
