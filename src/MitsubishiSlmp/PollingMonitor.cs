using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace MitsubishiSlmp
{
    public class TagChangedEventArgs : EventArgs
    {
        public PlcTag Tag { get; private set; }
        public TagChangedEventArgs(PlcTag tag) { Tag = tag; }
    }

    /// <summary>
    /// 背景輪詢監控引擎。
    /// 智能之處：把「位元/字/雙字」標籤合併成連續區塊一次抓回，
    /// 字串各自讀取；值有變化才觸發 TagChanged，降低 UI 負擔。
    /// 斷線自動重連，並回報連線狀態。所有事件在背景執行緒觸發，UI 端請自行 Invoke。
    /// </summary>
    public class PollingMonitor
    {
        private readonly SlmpClient _client;
        private readonly List<PlcTag> _tags = new List<PlcTag>();
        private readonly object _lock = new object();
        private Thread _thread;
        private volatile bool _running;
        private bool _lastConnected;

        /// <summary>輪詢週期 (ms)</summary>
        public int IntervalMs { get; set; }

        /// <summary>區塊合併：字元件相鄰間距門檻(字)。間距內即合併成同一塊。</summary>
        public int MergeGapWord { get; set; }
        /// <summary>區塊合併：單一字區塊最大長度(字)。</summary>
        public int MaxBlockWord { get; set; }
        /// <summary>區塊合併：位元元件相鄰間距門檻(點)。</summary>
        public int MergeGapBit { get; set; }
        /// <summary>區塊合併：單一位元區塊最大長度(點)。</summary>
        public int MaxBlockBit { get; set; }

        public event EventHandler<TagChangedEventArgs> TagChanged;
        public event EventHandler<bool> ConnectionChanged;
        public event EventHandler<Exception> Error;

        public PollingMonitor(SlmpClient client)
        {
            _client = client;
            IntervalMs = 500;
            MergeGapWord = 16;
            MaxBlockWord = 480;
            MergeGapBit = 32;
            MaxBlockBit = 1024;
        }

        public bool Running { get { return _running; } }

        public void SetTags(IEnumerable<PlcTag> tags)
        {
            lock (_lock)
            {
                _tags.Clear();
                if (tags != null) _tags.AddRange(tags);
            }
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _lastConnected = false;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            var t = _thread;
            if (t != null && t.IsAlive)
            {
                try { t.Join(1000); } catch { }
            }
            _thread = null;
        }

        private void Loop()
        {
            while (_running)
            {
                int start = Environment.TickCount;
                try
                {
                    bool conn = _client.KeepAlive();
                    if (conn != _lastConnected)
                    {
                        _lastConnected = conn;
                        RaiseConnection(conn);
                    }
                    if (conn) PollOnce();
                }
                catch (Exception ex)
                {
                    RaiseError(ex);
                }

                int elapsed = Environment.TickCount - start;
                int wait = IntervalMs - elapsed;
                if (wait < 1) wait = 1;
                // 分段睡眠以便快速回應 Stop
                int slept = 0;
                while (_running && slept < wait) { Thread.Sleep(Math.Min(50, wait - slept)); slept += 50; }
            }
        }

        private void PollOnce()
        {
            PlcTag[] snapshot;
            lock (_lock) { snapshot = _tags.ToArray(); }
            if (snapshot.Length == 0) return;

            // 1) 位元/字/雙字 → 規劃成連續區塊，各以一次成批讀抓回
            List<BlockPlanner.Block> blocks;
            try
            {
                blocks = BlockPlanner.Plan(snapshot, _client,
                    MergeGapWord, MaxBlockWord, MergeGapBit, MaxBlockBit);
            }
            catch (Exception ex)
            {
                foreach (var t in snapshot) if (t.Type != DataType.Str) Apply(t, null, false, ex.Message);
                blocks = new List<BlockPlanner.Block>();
            }

            foreach (var blk in blocks) ReadBlock(blk);

            // 2) 字串 → 各自讀取
            foreach (var t in snapshot)
                if (t.Type == DataType.Str)
                    TryRead(t, delegate { return _client.ReadString(t.Address, t.StringWords); });
        }

        private void ReadBlock(BlockPlanner.Block blk)
        {
            try
            {
                if (blk.IsBit)
                {
                    bool[] bits = _client.ReadBoolArray(blk.Device, blk.Start, blk.Length);
                    foreach (var s in blk.Slots) Apply(s.Tag, bits[s.Offset], true, null);
                }
                else
                {
                    ushort[] w = _client.ReadUInt16Array(blk.Device, blk.Start, blk.Length);
                    foreach (var s in blk.Slots)
                    {
                        int o = s.Offset;
                        object v;
                        switch (s.Tag.Type)
                        {
                            case DataType.Bool:
                                v = s.BitIndex >= 0 ? ((w[o] & (1 << s.BitIndex)) != 0) : (w[o] != 0);
                                break;
                            case DataType.Int16: v = (short)w[o]; break;
                            case DataType.UInt16: v = w[o]; break;
                            case DataType.Int32: v = (int)(w[o] | (w[o + 1] << 16)); break;
                            case DataType.Real:
                                byte[] tmp = new byte[4];
                                tmp[0] = (byte)(w[o] & 0xFF); tmp[1] = (byte)(w[o] >> 8);
                                tmp[2] = (byte)(w[o + 1] & 0xFF); tmp[3] = (byte)(w[o + 1] >> 8);
                                v = BitConverter.ToSingle(tmp, 0);
                                break;
                            default: v = w[o]; break;
                        }
                        Apply(s.Tag, v, true, null);
                    }
                }
            }
            catch (Exception ex)
            {
                foreach (var s in blk.Slots) Apply(s.Tag, null, false, ex.Message);
            }
        }

        private void TryRead(PlcTag t, Func<object> reader)
        {
            try { Apply(t, reader(), true, null); }
            catch (Exception ex) { Apply(t, null, false, ex.Message); }
        }

        private void Apply(PlcTag t, object value, bool ok, string error)
        {
            bool changed;
            if (ok)
            {
                changed = t.Value == null || !t.Value.Equals(value) || !t.Ok;
                t.Value = value;
                t.Ok = true;
                t.Error = null;
            }
            else
            {
                changed = t.Ok || t.Error != error;
                t.Ok = false;
                t.Error = error;
            }
            t.Timestamp = DateTime.Now;
            if (changed) RaiseTag(t);
        }

        private void RaiseTag(PlcTag t) { var h = TagChanged; if (h != null) h(this, new TagChangedEventArgs(t)); }
        private void RaiseConnection(bool c) { var h = ConnectionChanged; if (h != null) h(this, c); }
        private void RaiseError(Exception e) { var h = Error; if (h != null) h(this, e); }
    }
}
