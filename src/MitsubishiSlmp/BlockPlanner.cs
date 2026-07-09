using System;
using System.Collections.Generic;
using System.Linq;

namespace MitsubishiSlmp
{
    /// <summary>
    /// 區塊讀取規劃器：把散落的標籤依「元件別」分組、排序後，
    /// 將位址相近者合併成連續區塊，用一次成批讀(0401)抓回整塊，再切片給各標籤。
    /// 相鄰標籤間距在 maxGap 內即合併(多讀幾個字換取少一次通訊)，單塊長度受 maxLen 限制。
    /// 字串型別不納入(另行個別讀取)。
    /// </summary>
    public static class BlockPlanner
    {
        public sealed class Slot
        {
            public PlcTag Tag;
            public int Offset; // 於區塊內的單位偏移(字或位元)
            public int BitIndex = -1; // 字元件 Bool 使用；-1 代表整個 word 當 0/1
        }

        public sealed class Block
        {
            public DeviceInfo Device;
            public bool IsBit;
            public int Start;   // 起始編號
            public int Length;  // 讀取單位數(字或位元)
            public List<Slot> Slots = new List<Slot>();
        }

        private sealed class Item
        {
            public PlcTag Tag;
            public DeviceInfo Dev;
            public int Num;
            public int Width; // 單位寬度：位元=1；Int16/UInt16=1；Int32/Real=2
            public int BitIndex = -1;
        }

        public static List<Block> Plan(IEnumerable<PlcTag> tags, SlmpClient client,
            int maxGapWord, int maxLenWord, int maxGapBit, int maxLenBit)
        {
            var items = new List<Item>();
            foreach (var t in tags)
            {
                if (t.Type == DataType.Str) continue; // 字串個別處理
                if (t.Type == DataType.Bool)
                {
                    var b = client.ParseBoolAddress(t.Address);
                    items.Add(new Item { Tag = t, Dev = b.Device, Num = b.Number, Width = 1, BitIndex = b.BitIndex });
                }
                else
                {
                    client.ValidateAddressForType(t.Address, t.Type, t.StringWords);
                    int num; var dev = client.ParseAddress(t.Address, out num);
                    int width = (t.Type == DataType.Int32 || t.Type == DataType.Real) ? 2 : 1;
                    items.Add(new Item { Tag = t, Dev = dev, Num = num, Width = width });
                }
            }

            var blocks = new List<Block>();
            // 依元件名分組
            foreach (var grp in items.GroupBy(i => i.Dev.Name))
            {
                var sorted = grp.OrderBy(i => i.Num).ThenByDescending(i => i.Width).ToList();
                bool isBit = sorted[0].Dev.IsBit;
                int maxGap = isBit ? maxGapBit : maxGapWord;
                int maxLen = isBit ? maxLenBit : maxLenWord;

                Block cur = null;
                int curEnd = 0;
                foreach (var it in sorted)
                {
                    int itEnd = it.Num + it.Width;
                    if (cur != null &&
                        it.Num <= curEnd + maxGap &&
                        (itEnd - cur.Start) <= maxLen)
                    {
                        if (itEnd > curEnd) curEnd = itEnd;
                    }
                    else
                    {
                        if (cur != null) { cur.Length = curEnd - cur.Start; blocks.Add(cur); }
                        cur = new Block { Device = it.Dev, IsBit = isBit, Start = it.Num };
                        curEnd = itEnd;
                    }
                    cur.Slots.Add(new Slot { Tag = it.Tag, Offset = it.Num - cur.Start, BitIndex = it.BitIndex });
                }
                if (cur != null) { cur.Length = curEnd - cur.Start; blocks.Add(cur); }
            }
            return blocks;
        }
    }
}
