using System;

namespace MitsubishiSlmp
{
    /// <summary>一個 PLC 標籤(監控點)。</summary>
    public class PlcTag
    {
        public string Name { get; set; }
        public string PlcName { get; set; }
        public string Address { get; set; }
        public DataType Type { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public bool Writable { get; set; }
        /// <summary>字串型別時的字組長度(每組 2 位元組)。</summary>
        public int StringWords { get; set; }

        public object Value { get; set; }
        /// <summary>最近一次讀取是否成功。</summary>
        public bool Ok { get; set; }
        public string Error { get; set; }
        public DateTime Timestamp { get; set; }

        public PlcTag()
        {
            Category = "DIO";
            Description = "";
            Writable = true;
            StringWords = 8;
            PlcName = "PLC1";
        }

        public PlcTag(string name, string address, DataType type)
        {
            Name = name;
            PlcName = "PLC1";
            Address = address;
            Type = type;
            Category = type == DataType.Bool ? "DIO" : "資料";
            Description = "";
            Writable = true;
            StringWords = 8;
        }

        public string ValueText
        {
            get { return Ok ? (Value == null ? "" : Value.ToString()) : ("ERR: " + Error); }
        }

        public bool IsBit { get { return Type == DataType.Bool; } }
        public bool IsDWord { get { return Type == DataType.Int32 || Type == DataType.Real; } }
        public bool IsWord { get { return Type == DataType.Int16 || Type == DataType.UInt16; } }
    }
}
