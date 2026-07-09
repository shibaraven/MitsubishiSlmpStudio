using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace MitsubishiSlmp
{
    /// <summary>
    /// 三菱 PLC SLMP/MC 3E 通訊客戶端。每個實例對應一台 PLC。
    /// 支援二進位/ASCII 幀、多種軟元件、成批與隨機(混合)讀寫、結束碼檢查、
    /// 依宣告長度精準接收(解 TCP 分包)、每交易加鎖(執行緒安全)。
    /// </summary>
    public class SlmpClient
    {
        // ---- 指令常數 ----
        private const int CMD_READ = 0x0401;
        private const int CMD_WRITE = 0x1401;
        private const int CMD_RANDOM_READ = 0x0403;
        private const int CMD_RANDOM_WRITE = 0x1402;
        private const int SUB_WORD = 0x0000;
        private const int SUB_BIT = 0x0001;

        private readonly IPAddress _ipAddress;
        private readonly int _port;
        private readonly object _sync = new object();
        private Socket _socket;
        private volatile bool _connected;
        private string[] _namesByLenDesc;

        public string Ip { get; private set; }
        public int Port { get { return _port; } }
        public FrameType Frame { get; set; }
        public int TimeoutMs { get; set; }
        /// <summary>
        /// true 時連線前先 Ping PLC。現場網路若封鎖 ICMP，建議保持 false，直接用 TCP connect 判斷。
        /// </summary>
        public bool UsePingBeforeConnect { get; set; }
        public Dictionary<string, DeviceInfo> Devices { get; set; }
        public bool Connected { get { return _connected; } }

        public SlmpClient(string ip, int port) : this(ip, port, PlcSeries.Fx5u) { }

        public SlmpClient(string ip, int port, PlcSeries series)
        {
            Ip = ip;
            _port = port;
            _ipAddress = IPAddress.Parse(ip);
            Frame = FrameType.Binary;
            TimeoutMs = 1000;
            UsePingBeforeConnect = false;
            Devices = DeviceTables.Create(series);
            RebuildNameIndex();
        }

        /// <summary>更換/增修 Devices 後呼叫，重建最長前綴索引。</summary>
        public void RebuildNameIndex()
        {
            _namesByLenDesc = Devices.Keys.OrderByDescending(k => k.Length).ToArray();
        }

        // ============================================================
        //  連線
        // ============================================================
        public bool Connect()
        {
            lock (_sync)
            {
                try
                {
                    if (_connected && IsSocketUsable()) return true;

                    CloseInternal();
                    if (UsePingBeforeConnect && !PingHost()) return false;

                    _socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    _socket.ReceiveTimeout = TimeoutMs;
                    _socket.SendTimeout = TimeoutMs;
                    _socket.Connect(new IPEndPoint(_ipAddress, _port));
                    _connected = _socket.Connected;
                    return _connected;
                }
                catch
                {
                    CloseInternal();
                    return false;
                }
            }
        }

        /// <summary>供輪詢引擎定期呼叫：斷線自動重連並回報狀態。</summary>
        public bool KeepAlive()
        {
            lock (_sync)
            {
                if (_connected && IsSocketUsable()) return true;
                CloseInternal();
            }
            return Connect();
        }

        public void Close() { lock (_sync) { CloseInternal(); } }

        private void CloseInternal()
        {
            _connected = false;
            if (_socket != null)
            {
                try { _socket.Close(); } catch { }
                _socket = null;
            }
        }

        private bool PingHost()
        {
            try
            {
                using (var ping = new Ping())
                {
                    var reply = ping.Send(_ipAddress, 50);
                    return reply != null && reply.Status == IPStatus.Success;
                }
            }
            catch { return false; }
        }

        private bool IsSocketUsable()
        {
            try
            {
                if (_socket == null || !_socket.Connected) return false;
                if (_socket.Poll(0, SelectMode.SelectRead) && _socket.Available == 0) return false;
                return true;
            }
            catch { return false; }
        }

        // ============================================================
        //  位址解析
        // ============================================================
        public DeviceInfo ParseAddress(string addr, out int number)
        {
            if (string.IsNullOrEmpty(addr)) throw new SlmpException("位址為空");
            addr = addr.Trim().ToUpperInvariant();
            for (int i = 0; i < _namesByLenDesc.Length; i++)
            {
                string name = _namesByLenDesc[i];
                if (addr.StartsWith(name, StringComparison.Ordinal))
                {
                    var dev = Devices[name];
                    string numStr = addr.Substring(name.Length);
                    try { number = Convert.ToInt32(numStr, dev.Radix); }
                    catch { throw new SlmpException("位址編號非法(基數 " + dev.Radix + "): " + addr); }
                    return dev;
                }
            }
            throw new SlmpException("不支援的軟元件: " + addr);
        }

        /// <summary>
        /// 解析 Bool/DIO 位址。支援 X10/M0/Y20、D100.3/W1A.0，以及 D100 這種整個 word 當 0/1。
        /// </summary>
        public BoolAddressInfo ParseBoolAddress(string addr)
        {
            if (string.IsNullOrEmpty(addr)) throw new SlmpException("位址為空");

            string text = addr.Trim().ToUpperInvariant();
            int bitIndex = -1;
            string baseAddr = text;
            int sep = text.IndexOfAny(new[] { '.', '/' });
            if (sep >= 0)
            {
                baseAddr = text.Substring(0, sep);
                string bitText = text.Substring(sep + 1);
                if (bitText.Length == 0) throw new SlmpException("位址 bit 編號不可為空: " + addr);
                if (!int.TryParse(bitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out bitIndex))
                    throw new SlmpException("位址 bit 編號非法: " + addr);
                if (bitIndex < 0 || bitIndex > 15)
                    throw new SlmpException("字元件 bit 編號需介於 0..15: " + addr);
            }

            int number;
            var dev = ParseAddress(baseAddr, out number);
            if (dev.IsBit && bitIndex >= 0)
                throw new SlmpException("位元元件不可再指定 bit 編號: " + addr);
            return new BoolAddressInfo(dev, number, bitIndex);
        }

        /// <summary>驗證位址與資料型別是否相容。Bool 可使用位元元件、字元件 bit，或字元件 0/1。</summary>
        public DeviceInfo ValidateAddressForType(string addr, DataType type, int stringWords)
        {
            if (type == DataType.Bool)
            {
                return ParseBoolAddress(addr).Device;
            }
            else
            {
                int number;
                var dev = ParseAddress(addr, out number);
                if (dev.IsBit)
                    throw new SlmpException(type + " 型別需使用字元件，例如 D/W/R/ZR；目前位址為位元元件: " + addr);
                if (type == DataType.Str && stringWords <= 0)
                    throw new SlmpException("字串字數必須大於 0");
                return dev;
            }
        }

        private DeviceInfo ParseWordAddress(string addr, out int number, string operation)
        {
            var dev = ParseAddress(addr, out number);
            if (dev.IsBit) throw new SlmpException(operation + "需使用字元件: " + addr);
            return dev;
        }

        private DeviceInfo ParseBitAddress(string addr, out int number, string operation)
        {
            var dev = ParseAddress(addr, out number);
            if (!dev.IsBit) throw new SlmpException(operation + "需使用位元元件: " + addr);
            return dev;
        }

        private static void EnsureCount(string name, int count, int max)
        {
            if (count <= 0) throw new SlmpException(name + "必須大於 0");
            if (count > max) throw new SlmpException(name + "超出上限 " + max + ": " + count);
        }

        private static void EnsureValues<T>(string name, T[] values, int width)
        {
            if (values == null) throw new SlmpException(name + "不可為空");
            EnsureCount(name + "數量", values.Length, 0xFFFF / width);
        }

        private static void EnsureRandomCount(string name, int count)
        {
            if (count > 0xFF) throw new SlmpException(name + "數量超出上限 255: " + count);
        }

        // ============================================================
        //  幀組裝
        // ============================================================
        private sealed class FrameBuilder
        {
            private readonly FrameType _ft;
            private readonly List<byte> _bin = new List<byte>(64);
            private readonly StringBuilder _asc = new StringBuilder(128);

            public FrameBuilder(FrameType ft) { _ft = ft; }
            public int Length { get { return _ft == FrameType.Binary ? _bin.Count : _asc.Length; } }

            public void Num(long value, int bytes)
            {
                if (_ft == FrameType.Binary)
                    for (int i = 0; i < bytes; i++) _bin.Add((byte)((value >> (8 * i)) & 0xFF));
                else
                {
                    long mask = (bytes >= 8) ? -1L : ((1L << (bytes * 8)) - 1);
                    _asc.Append((value & mask).ToString("X" + (bytes * 2), CultureInfo.InvariantCulture));
                }
            }

            public void Raw(byte[] binBytes, string asciiText)
            {
                if (_ft == FrameType.Binary) { if (binBytes != null) _bin.AddRange(binBytes); }
                else { if (asciiText != null) _asc.Append(asciiText); }
            }

            public void DeviceSpec(DeviceInfo dev, int number)
            {
                if (_ft == FrameType.Binary) { Num(number, 3); _bin.Add(dev.BinCode); }
                else { _asc.Append(dev.AsciiName); Num(number, 3); }
            }

            public void Append(FrameBuilder other)
            {
                if (_ft == FrameType.Binary) _bin.AddRange(other._bin);
                else _asc.Append(other._asc.ToString());
            }

            public byte[] ToBytes()
            {
                return _ft == FrameType.Binary ? _bin.ToArray()
                                               : Encoding.ASCII.GetBytes(_asc.ToString());
            }
        }

        private byte[] BuildRequest(FrameBuilder body)
        {
            var f = new FrameBuilder(Frame);
            f.Raw(new byte[] { 0x50, 0x00 }, "5000");
            f.Num(0x00, 1);
            f.Num(0xFF, 1);
            f.Num(0x03FF, 2);
            f.Num(0x00, 1);
            f.Num(body.Length, 2);
            f.Append(body);
            return f.ToBytes();
        }

        private FrameBuilder NewBody(int command, int subCommand)
        {
            var b = new FrameBuilder(Frame);
            b.Num(0x0000, 2);
            b.Num(command, 2);
            b.Num(subCommand, 2);
            return b;
        }

        // ============================================================
        //  收送核心
        // ============================================================
        private byte[] Transact(byte[] request)
        {
            lock (_sync)
            {
                if (!_connected || _socket == null) throw new SlmpException("未連線");
                try
                {
                    _socket.Send(request, 0, request.Length, SocketFlags.None);
                    if (Frame == FrameType.Binary)
                    {
                        byte[] head = ReceiveExact(9);
                        int dataLen = head[7] | (head[8] << 8);
                        if (dataLen < 2) throw new SlmpException("回應長度異常");
                        byte[] rest = ReceiveExact(dataLen);
                        int endCode = rest[0] | (rest[1] << 8);
                        if (endCode != 0) throw new SlmpException(endCode);
                        byte[] data = new byte[dataLen - 2];
                        Array.Copy(rest, 2, data, 0, data.Length);
                        return data;
                    }
                    else
                    {
                        byte[] head = ReceiveExact(18);
                        int dataLen = Convert.ToInt32(Encoding.ASCII.GetString(head, 14, 4), 16);
                        if (dataLen < 4) throw new SlmpException("回應長度異常");
                        byte[] rest = ReceiveExact(dataLen);
                        int endCode = Convert.ToInt32(Encoding.ASCII.GetString(rest, 0, 4), 16);
                        if (endCode != 0) throw new SlmpException(endCode);
                        byte[] data = new byte[dataLen - 4];
                        Array.Copy(rest, 4, data, 0, data.Length);
                        return data;
                    }
                }
                catch (SocketException ex)
                {
                    CloseInternal();
                    throw new SlmpException("Socket 錯誤: " + ex.Message);
                }
                catch (ObjectDisposedException ex)
                {
                    CloseInternal();
                    throw new SlmpException("Socket 已關閉: " + ex.Message);
                }
                catch (SlmpException ex)
                {
                    if (ex.EndCode < 0) CloseInternal();
                    throw;
                }
            }
        }

        private byte[] ReceiveExact(int count)
        {
            byte[] buf = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = _socket.Receive(buf, got, count - got, SocketFlags.None);
                if (n <= 0) throw new SlmpException("連線已關閉");
                got += n;
            }
            return buf;
        }

        // ============================================================
        //  解碼
        // ============================================================
        private ushort[] DecodeWords(byte[] data, int count)
        {
            var w = new ushort[count];
            if (Frame == FrameType.Binary)
                for (int i = 0; i < count; i++) w[i] = (ushort)(data[i * 2] | (data[i * 2 + 1] << 8));
            else
                for (int i = 0; i < count; i++)
                    w[i] = (ushort)Convert.ToInt32(Encoding.ASCII.GetString(data, i * 4, 4), 16);
            return w;
        }

        private static byte[] WordsToLeBytes(ushort[] w)
        {
            byte[] b = new byte[w.Length * 2];
            for (int i = 0; i < w.Length; i++)
            {
                b[i * 2] = (byte)(w[i] & 0xFF);
                b[i * 2 + 1] = (byte)(w[i] >> 8);
            }
            return b;
        }

        private bool[] DecodeBits(byte[] data, int count)
        {
            var r = new bool[count];
            if (Frame == FrameType.Binary)
                for (int i = 0; i < count; i++)
                {
                    byte bb = data[i / 2];
                    int nib = (i % 2 == 0) ? (bb >> 4) : (bb & 0x0F);
                    r[i] = nib != 0;
                }
            else
                for (int i = 0; i < count; i++) r[i] = data[i] == (byte)'1';
            return r;
        }

        // ============================================================
        //  成批讀取
        // ============================================================
        public short[] ReadInt16Array(string addr, int count)
        {
            EnsureCount("讀取點數", count, 0xFFFF);
            int num; var dev = ParseWordAddress(addr, out num, "字讀取");
            var body = NewBody(CMD_READ, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(count, 2);
            ushort[] w = DecodeWords(Transact(BuildRequest(body)), count);
            var r = new short[count];
            for (int i = 0; i < count; i++) r[i] = (short)w[i];
            return r;
        }
        public short ReadInt16(string addr) { return ReadInt16Array(addr, 1)[0]; }

        public ushort[] ReadUInt16Array(string addr, int count)
        {
            int num; var dev = ParseWordAddress(addr, out num, "字讀取");
            return ReadUInt16Array(dev, num, count);
        }

        /// <summary>以「元件 + 編號」直接成批讀字（供區塊批次讀取使用，免字串往返）。</summary>
        public ushort[] ReadUInt16Array(DeviceInfo dev, int num, int count)
        {
            EnsureCount("讀取點數", count, 0xFFFF);
            if (dev.IsBit) throw new SlmpException("字讀取需字元件: " + dev.Name);
            var body = NewBody(CMD_READ, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(count, 2);
            return DecodeWords(Transact(BuildRequest(body)), count);
        }
        public ushort ReadUInt16(string addr) { return ReadUInt16Array(addr, 1)[0]; }

        public SlmpDiagnosticResult DiagnosticReadUInt16(string addr)
        {
            var result = new SlmpDiagnosticResult { Frame = Frame };
            var watch = Stopwatch.StartNew();
            try
            {
                int num;
                var dev = ParseWordAddress(addr, out num, "診斷字讀取");
                var body = NewBody(CMD_READ, SUB_WORD);
                body.DeviceSpec(dev, num);
                body.Num(1, 2);
                byte[] request = BuildRequest(body);
                result.RequestHex = ToHex(request);

                lock (_sync)
                {
                    if (!_connected || _socket == null) throw new SlmpException("未連線");
                    _socket.Send(request, 0, request.Length, SocketFlags.None);

                    byte[] data;
                    if (Frame == FrameType.Binary)
                    {
                        byte[] head = ReceiveExact(9);
                        int dataLen = head[7] | (head[8] << 8);
                        if (dataLen < 2) throw new SlmpException("回應長度異常");
                        byte[] rest = ReceiveExact(dataLen);
                        result.ResponseHex = ToHex(Concat(head, rest));
                        result.EndCode = rest[0] | (rest[1] << 8);
                        result.EndCodeDescription = SlmpException.DescribeEndCode(result.EndCode);
                        if (result.EndCode != 0) throw new SlmpException(result.EndCode);
                        data = new byte[dataLen - 2];
                        Array.Copy(rest, 2, data, 0, data.Length);
                    }
                    else
                    {
                        byte[] head = ReceiveExact(18);
                        int dataLen = Convert.ToInt32(Encoding.ASCII.GetString(head, 14, 4), 16);
                        if (dataLen < 4) throw new SlmpException("回應長度異常");
                        byte[] rest = ReceiveExact(dataLen);
                        result.ResponseHex = ToHex(Concat(head, rest));
                        result.EndCode = Convert.ToInt32(Encoding.ASCII.GetString(rest, 0, 4), 16);
                        result.EndCodeDescription = SlmpException.DescribeEndCode(result.EndCode);
                        if (result.EndCode != 0) throw new SlmpException(result.EndCode);
                        data = new byte[dataLen - 4];
                        Array.Copy(rest, 4, data, 0, data.Length);
                    }

                    ushort value = DecodeWords(data, 1)[0];
                    result.Connected = true;
                    result.Success = true;
                    result.ValueText = value.ToString(CultureInfo.InvariantCulture);
                    result.ErrorMessage = "";
                }
            }
            catch (SocketException ex)
            {
                CloseInternal();
                result.ErrorMessage = "Socket 錯誤: " + ex.Message;
                if (result.EndCode < 0) result.EndCodeDescription = "本地 Socket/網路錯誤";
            }
            catch (ObjectDisposedException ex)
            {
                CloseInternal();
                result.ErrorMessage = "Socket 已關閉: " + ex.Message;
                if (result.EndCode < 0) result.EndCodeDescription = "本地 Socket 已關閉";
            }
            catch (SlmpException ex)
            {
                if (ex.EndCode < 0) CloseInternal();
                result.ErrorMessage = ex.Message;
                if (result.EndCode < 0 && ex.EndCode >= 0)
                {
                    result.EndCode = ex.EndCode;
                    result.EndCodeDescription = SlmpException.DescribeEndCode(ex.EndCode);
                }
                else if (result.EndCode < 0)
                {
                    result.EndCodeDescription = "本地/通訊錯誤";
                }
            }
            catch (Exception ex)
            {
                CloseInternal();
                result.ErrorMessage = ex.Message;
                if (result.EndCode < 0) result.EndCodeDescription = "本地例外";
            }
            finally
            {
                watch.Stop();
                result.ElapsedMs = (int)Math.Min(int.MaxValue, watch.ElapsedMilliseconds);
            }
            return result;
        }

        public int[] ReadInt32Array(string addr, int count)
        {
            EnsureCount("讀取點數", count, 0xFFFF / 2);
            int num; var dev = ParseWordAddress(addr, out num, "字讀取");
            var body = NewBody(CMD_READ, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(count * 2, 2);
            byte[] le = WordsToLeBytes(DecodeWords(Transact(BuildRequest(body)), count * 2));
            var r = new int[count];
            for (int i = 0; i < count; i++) r[i] = BitConverter.ToInt32(le, i * 4);
            return r;
        }
        public int ReadInt32(string addr) { return ReadInt32Array(addr, 1)[0]; }

        public float[] ReadRealArray(string addr, int count)
        {
            EnsureCount("讀取點數", count, 0xFFFF / 2);
            int num; var dev = ParseWordAddress(addr, out num, "字讀取");
            var body = NewBody(CMD_READ, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(count * 2, 2);
            byte[] le = WordsToLeBytes(DecodeWords(Transact(BuildRequest(body)), count * 2));
            var r = new float[count];
            for (int i = 0; i < count; i++) r[i] = BitConverter.ToSingle(le, i * 4);
            return r;
        }
        public float ReadReal(string addr) { return ReadRealArray(addr, 1)[0]; }

        public string ReadString(string addr, int wordCount)
        {
            EnsureCount("字串字數", wordCount, 0xFFFF);
            int num; var dev = ParseWordAddress(addr, out num, "字讀取");
            var body = NewBody(CMD_READ, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(wordCount, 2);
            byte[] le = WordsToLeBytes(DecodeWords(Transact(BuildRequest(body)), wordCount));
            string s = Encoding.ASCII.GetString(le);
            int z = s.IndexOf('\0');
            return z >= 0 ? s.Substring(0, z) : s;
        }

        public bool ReadBool(string addr)
        {
            var info = ParseBoolAddress(addr);
            if (info.IsBitDevice) return ReadBoolArray(info.Device, info.Number, 1)[0];

            ushort word = ReadUInt16Array(info.Device, info.Number, 1)[0];
            if (info.IsWordBit) return (word & (1 << info.BitIndex)) != 0;
            return word != 0;
        }

        public bool[] ReadBoolArray(string addr, int count)
        {
            int num; var dev = ParseBitAddress(addr, out num, "位元讀取");
            return ReadBoolArray(dev, num, count);
        }

        /// <summary>以「元件 + 編號」直接成批讀位元（供區塊批次讀取使用）。</summary>
        public bool[] ReadBoolArray(DeviceInfo dev, int num, int count)
        {
            EnsureCount("讀取點數", count, 0xFFFF);
            if (!dev.IsBit) throw new SlmpException("位元讀取需位元元件: " + dev.Name);
            var body = NewBody(CMD_READ, SUB_BIT);
            body.DeviceSpec(dev, num);
            body.Num(count, 2);
            return DecodeBits(Transact(BuildRequest(body)), count);
        }

        // ============================================================
        //  成批寫入
        // ============================================================
        public void WriteInt16Array(string addr, short[] values)
        {
            EnsureValues("寫入值", values, 1);
            int num; var dev = ParseWordAddress(addr, out num, "字寫入");
            var body = NewBody(CMD_WRITE, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(values.Length, 2);
            for (int i = 0; i < values.Length; i++) body.Num((ushort)values[i], 2);
            Transact(BuildRequest(body));
        }
        public void WriteInt16(string addr, int value) { WriteInt16Array(addr, new short[] { (short)value }); }

        private void WriteUInt16Array(DeviceInfo dev, int num, ushort[] values)
        {
            EnsureValues("寫入值", values, 1);
            if (dev.IsBit) throw new SlmpException("字寫入需字元件: " + dev.Name);
            var body = NewBody(CMD_WRITE, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(values.Length, 2);
            for (int i = 0; i < values.Length; i++) body.Num(values[i], 2);
            Transact(BuildRequest(body));
        }

        public void WriteInt32Array(string addr, int[] values)
        {
            EnsureValues("寫入值", values, 2);
            int num; var dev = ParseWordAddress(addr, out num, "字寫入");
            var body = NewBody(CMD_WRITE, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(values.Length * 2, 2);
            foreach (int v in values)
            {
                body.Num((ushort)(v & 0xFFFF), 2);
                body.Num((ushort)((v >> 16) & 0xFFFF), 2);
            }
            Transact(BuildRequest(body));
        }
        public void WriteInt32(string addr, int value) { WriteInt32Array(addr, new int[] { value }); }

        public void WriteRealArray(string addr, float[] values)
        {
            EnsureValues("寫入值", values, 2);
            int num; var dev = ParseWordAddress(addr, out num, "字寫入");
            var body = NewBody(CMD_WRITE, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(values.Length * 2, 2);
            foreach (float f in values)
            {
                byte[] b = BitConverter.GetBytes(f);
                body.Num((ushort)(b[0] | (b[1] << 8)), 2);
                body.Num((ushort)(b[2] | (b[3] << 8)), 2);
            }
            Transact(BuildRequest(body));
        }
        public void WriteReal(string addr, float value) { WriteRealArray(addr, new float[] { value }); }

        public void WriteString(string addr, string text)
        {
            byte[] raw = Encoding.ASCII.GetBytes(text ?? "");
            int wordCount = Math.Max(1, (raw.Length + 2) / 2);
            WriteString(addr, text, wordCount);
        }

        /// <summary>
        /// 以固定字數寫入字串。資料會以 NUL 結束，不足的位元組補 0；過長時會保留最後一個位元組給 NUL。
        /// </summary>
        public void WriteString(string addr, string text, int wordCount)
        {
            EnsureCount("字串字數", wordCount, 0xFFFF);
            int num; var dev = ParseWordAddress(addr, out num, "字寫入");
            byte[] raw = Encoding.ASCII.GetBytes(text ?? "");
            int capacityBytes = wordCount * 2;
            int copyBytes = Math.Min(raw.Length, capacityBytes - 1);
            byte[] payload = new byte[capacityBytes];
            Array.Copy(raw, payload, copyBytes);
            var body = NewBody(CMD_WRITE, SUB_WORD);
            body.DeviceSpec(dev, num);
            body.Num(wordCount, 2);
            for (int i = 0; i < wordCount; i++)
            {
                byte lo = payload[i * 2];
                byte hi = payload[i * 2 + 1];
                body.Num((ushort)(lo | (hi << 8)), 2);
            }
            Transact(BuildRequest(body));
        }

        public void WriteBool(string addr, bool value)
        {
            var info = ParseBoolAddress(addr);
            if (info.IsBitDevice)
            {
                WriteBoolArray(info.Device, info.Number, new bool[] { value });
                return;
            }

            lock (_sync)
            {
                ushort next;
                if (info.IsWordBit)
                {
                    ushort current = ReadUInt16Array(info.Device, info.Number, 1)[0];
                    ushort mask = (ushort)(1 << info.BitIndex);
                    next = value ? (ushort)(current | mask) : (ushort)(current & ~mask);
                }
                else
                {
                    next = value ? (ushort)1 : (ushort)0;
                }
                WriteUInt16Array(info.Device, info.Number, new ushort[] { next });
            }
        }

        public void WriteBoolArray(string addr, bool[] values)
        {
            EnsureValues("寫入值", values, 1);
            int num; var dev = ParseBitAddress(addr, out num, "位元寫入");
            WriteBoolArray(dev, num, values);
        }

        public void WriteBoolArray(DeviceInfo dev, int num, bool[] values)
        {
            EnsureValues("寫入值", values, 1);
            if (!dev.IsBit) throw new SlmpException("位元寫入需位元元件: " + dev.Name);
            var body = NewBody(CMD_WRITE, SUB_BIT);
            body.DeviceSpec(dev, num);
            body.Num(values.Length, 2);
            if (Frame == FrameType.Binary)
                for (int i = 0; i < values.Length; i += 2)
                {
                    int hi = values[i] ? 1 : 0;
                    int lo = (i + 1 < values.Length && values[i + 1]) ? 1 : 0;
                    body.Num((hi << 4) | lo, 1);
                }
            else
            {
                var sb = new StringBuilder();
                foreach (bool v in values) sb.Append(v ? '1' : '0');
                body.Raw(null, sb.ToString());
            }
            Transact(BuildRequest(body));
        }

        // ============================================================
        //  批次混合(隨機)讀寫 —— 字/雙字
        // ============================================================
        public RandomReadResult RandomRead(string[] wordAddrs, string[] dwordAddrs)
        {
            wordAddrs = wordAddrs ?? new string[0];
            dwordAddrs = dwordAddrs ?? new string[0];
            EnsureRandomCount("字讀取位址", wordAddrs.Length);
            EnsureRandomCount("雙字讀取位址", dwordAddrs.Length);
            var body = NewBody(CMD_RANDOM_READ, SUB_WORD);
            body.Num(wordAddrs.Length, 1);
            body.Num(dwordAddrs.Length, 1);
            foreach (var a in wordAddrs) { int n; var d = ParseWordAddress(a, out n, "隨機讀取"); body.DeviceSpec(d, n); }
            foreach (var a in dwordAddrs) { int n; var d = ParseWordAddress(a, out n, "隨機讀取"); body.DeviceSpec(d, n); }

            int totalWords = wordAddrs.Length + dwordAddrs.Length * 2;
            byte[] le = WordsToLeBytes(DecodeWords(Transact(BuildRequest(body)), totalWords));

            var result = new RandomReadResult();
            int off = 0;
            for (int i = 0; i < wordAddrs.Length; i++) { result.Words[wordAddrs[i]] = BitConverter.ToInt16(le, off); off += 2; }
            for (int i = 0; i < dwordAddrs.Length; i++) { result.DWords[dwordAddrs[i]] = BitConverter.ToInt32(le, off); off += 4; }
            return result;
        }

        public void RandomWrite(IEnumerable<KeyValuePair<string, short>> words,
                                IEnumerable<KeyValuePair<string, int>> dwords)
        {
            var wl = (words != null) ? words.ToList() : new List<KeyValuePair<string, short>>();
            var dl = (dwords != null) ? dwords.ToList() : new List<KeyValuePair<string, int>>();
            EnsureRandomCount("字寫入位址", wl.Count);
            EnsureRandomCount("雙字寫入位址", dl.Count);
            var body = NewBody(CMD_RANDOM_WRITE, SUB_WORD);
            body.Num(wl.Count, 1);
            body.Num(dl.Count, 1);
            foreach (var kv in wl) { int n; var d = ParseWordAddress(kv.Key, out n, "隨機寫入"); body.DeviceSpec(d, n); body.Num((ushort)kv.Value, 2); }
            foreach (var kv in dl) { int n; var d = ParseWordAddress(kv.Key, out n, "隨機寫入"); body.DeviceSpec(d, n); body.Num((uint)kv.Value, 4); }
            Transact(BuildRequest(body));
        }

        // ============================================================
        //  型別驅動 (給標籤/UI 用)
        // ============================================================
        public object ReadValue(string addr, DataType type, int strWords)
        {
            ValidateAddressForType(addr, type, strWords);
            switch (type)
            {
                case DataType.Bool: return ReadBool(addr);
                case DataType.Int16: return ReadInt16(addr);
                case DataType.UInt16: return ReadUInt16(addr);
                case DataType.Int32: return ReadInt32(addr);
                case DataType.Real: return ReadReal(addr);
                case DataType.Str: return ReadString(addr, strWords <= 0 ? 8 : strWords);
                default: throw new SlmpException("未知型別");
            }
        }

        public void WriteValue(string addr, DataType type, string text)
        {
            WriteValue(addr, type, text, 0);
        }

        public void WriteValue(string addr, DataType type, string text, int strWords)
        {
            text = text ?? "";
            ValidateAddressForType(addr, type, type == DataType.Str ? Math.Max(1, strWords) : 0);
            switch (type)
            {
                case DataType.Bool:
                    bool b = ParseBoolText(text);
                    WriteBool(addr, b); break;
                case DataType.Int16: WriteInt16(addr, short.Parse(text, CultureInfo.InvariantCulture)); break;
                case DataType.UInt16: WriteInt16Array(addr, new short[] { unchecked((short)ushort.Parse(text, CultureInfo.InvariantCulture)) }); break;
                case DataType.Int32: WriteInt32(addr, int.Parse(text, CultureInfo.InvariantCulture)); break;
                case DataType.Real: WriteReal(addr, float.Parse(text, CultureInfo.InvariantCulture)); break;
                case DataType.Str:
                    if (strWords > 0) WriteString(addr, text, strWords);
                    else WriteString(addr, text);
                    break;
            }
        }

        private static bool ParseBoolText(string text)
        {
            string v = (text ?? "").Trim();
            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)
                || v.Equals("on", StringComparison.OrdinalIgnoreCase)
                || v.Equals("yes", StringComparison.OrdinalIgnoreCase)
                || v == "開")
                return true;
            if (v == "0" || v.Length == 0 || v.Equals("false", StringComparison.OrdinalIgnoreCase)
                || v.Equals("off", StringComparison.OrdinalIgnoreCase)
                || v.Equals("no", StringComparison.OrdinalIgnoreCase)
                || v == "關")
                return false;
            throw new SlmpException("Bool 值需為 1/0、true/false、ON/OFF");
        }

        /// <summary>手動送出原始十六進位報文，回傳回應的十六進位字串(學習/除錯用)。</summary>
        public string SendRawHex(string hex, int expectBytes)
        {
            byte[] req = ParseHexBytes(hex);
            lock (_sync)
            {
                if (!_connected || _socket == null) throw new SlmpException("未連線");
                _socket.Send(req, 0, req.Length, SocketFlags.None);
                if (expectBytes <= 0) expectBytes = 11;
                byte[] resp = ReceiveExact(expectBytes);
                return BitConverter.ToString(resp).Replace("-", " ");
            }
        }

        private static byte[] ParseHexBytes(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) throw new SlmpException("十六進位報文不可為空");

            var sb = new StringBuilder(hex.Length);
            foreach (char c in hex)
            {
                if (char.IsWhiteSpace(c) || c == '-') continue;
                if (!Uri.IsHexDigit(c)) throw new SlmpException("十六進位報文含非法字元: " + c);
                sb.Append(c);
            }

            if (sb.Length == 0) throw new SlmpException("十六進位報文不可為空");
            if ((sb.Length % 2) != 0) throw new SlmpException("十六進位報文長度必須為偶數");

            string compact = sb.ToString();
            byte[] bytes = new byte[compact.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(compact.Substring(i * 2, 2), 16);
            return bytes;
        }

        private static string ToHex(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            return BitConverter.ToString(bytes).Replace("-", " ");
        }

        private static byte[] Concat(byte[] a, byte[] b)
        {
            if (a == null || a.Length == 0) return b ?? new byte[0];
            if (b == null || b.Length == 0) return a;
            byte[] result = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, result, 0, a.Length);
            Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
            return result;
        }
    }
}
