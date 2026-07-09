using System;
using System.Collections.Generic;
using System.Linq;

namespace MitsubishiSlmp
{
    /// <summary>幀格式：二進位 / ASCII</summary>
    public enum FrameType { Binary, Ascii }

    /// <summary>PLC 系列（決定 X/Y 位址基數等差異）</summary>
    public enum PlcSeries { Fx5u, QrL }

    /// <summary>標籤資料型別</summary>
    public enum DataType { Bool, Int16, UInt16, Int32, Real, Str }

    /// <summary>Bool 條件模式，用於劇本控制。</summary>
    public enum ScenarioTriggerMode { On, Off, Equals, NotEquals, AnyChange }

    /// <summary>告警嚴重度。</summary>
    public enum AlarmSeverity { Info, Warning, Critical }

    /// <summary>告警條件模式。</summary>
    public enum AlarmConditionMode
    {
        On,
        Off,
        Equals,
        NotEquals,
        GreaterThan,
        GreaterOrEqual,
        LessThan,
        LessOrEqual,
        BadQuality
    }

    /// <summary>告警事件狀態。</summary>
    public enum AlarmEventState { Active, Cleared, Acknowledged }

    /// <summary>PLC 回應非零結束碼、或本地解析錯誤時拋出</summary>
    public class SlmpException : Exception
    {
        /// <summary>PLC 結束碼（0 正常）；本地錯誤為 -1。</summary>
        public int EndCode { get; private set; }

        public SlmpException(int endCode)
            : base(string.Format("PLC 回應錯誤，結束碼 0x{0:X4}（{1}）", endCode, Describe(endCode)))
        {
            EndCode = endCode;
        }

        public SlmpException(string message) : base(message) { EndCode = -1; }

        public static string DescribeEndCode(int code)
        {
            return Describe(code);
        }

        private static string Describe(int code)
        {
            if (code == 0) return "正常完成";
            switch (code)
            {
                case 0xC059: return "指令/子指令錯誤";
                case 0xC05C: return "請求內容錯誤";
                case 0xC061: return "請求資料長不符";
                case 0xC050: return "ASCII/BIN 設定不符";
                case 0xC051:
                case 0xC052:
                case 0xC053:
                case 0xC054: return "讀寫點數超出範圍";
                case 0xC056: return "超出元件範圍";
                default: return "詳見三菱 SLMP 手冊";
            }
        }
    }

    public sealed class SlmpDiagnosticResult
    {
        public FrameType Frame { get; set; }
        public bool Connected { get; set; }
        public bool Success { get; set; }
        public int ElapsedMs { get; set; }
        public int EndCode { get; set; }
        public string EndCodeDescription { get; set; }
        public string RequestHex { get; set; }
        public string ResponseHex { get; set; }
        public string ValueText { get; set; }
        public string ErrorMessage { get; set; }

        public SlmpDiagnosticResult()
        {
            EndCode = -1;
            EndCodeDescription = "";
            RequestHex = "";
            ResponseHex = "";
            ValueText = "";
            ErrorMessage = "";
        }
    }

    /// <summary>軟元件定義（元件代碼 + ASCII 名稱 + 位元/字 + 位址基數）</summary>
    public sealed class DeviceInfo
    {
        public string Name;      // 助記名（大寫），如 "D" "SM" "ZR"
        public byte BinCode;     // 二進位幀元件代碼
        public string AsciiName; // ASCII 幀元件名（固定 2 字元，不足以 '*' 補齊）
        public bool IsBit;       // true=位元；false=字
        public int Radix;        // 位址基數：8 / 10 / 16

        public DeviceInfo(string name, byte binCode, string asciiName, bool isBit, int radix)
        {
            Name = name; BinCode = binCode; AsciiName = asciiName; IsBit = isBit; Radix = radix;
        }
    }

    /// <summary>Bool/DIO 位址解析結果。支援位元元件、字元件 bit，以及整個字元件當 0/1。</summary>
    public sealed class BoolAddressInfo
    {
        public DeviceInfo Device { get; private set; }
        public int Number { get; private set; }
        public int BitIndex { get; private set; }
        public bool IsBitDevice { get { return Device.IsBit; } }
        public bool IsWordBit { get { return !Device.IsBit && BitIndex >= 0; } }
        public bool IsWordValue { get { return !Device.IsBit && BitIndex < 0; } }

        public BoolAddressInfo(DeviceInfo device, int number, int bitIndex)
        {
            Device = device;
            Number = number;
            BitIndex = bitIndex;
        }
    }

    /// <summary>內建軟元件表。FX 與 Q/R 差別在 X/Y 位址基數（8 vs 16）。</summary>
    public static class DeviceTables
    {
        public static Dictionary<string, DeviceInfo> Create(PlcSeries series)
        {
            return Build(series == PlcSeries.Fx5u ? 8 : 16);
        }

        private static Dictionary<string, DeviceInfo> Build(int xyRadix)
        {
            var list = new List<DeviceInfo>
            {
                // ---- 位元元件 ----
                new DeviceInfo("SM", 0x91, "SM", true, 10),
                new DeviceInfo("X",  0x9C, "X*", true, xyRadix),
                new DeviceInfo("Y",  0x9D, "Y*", true, xyRadix),
                new DeviceInfo("M",  0x90, "M*", true, 10),
                new DeviceInfo("L",  0x92, "L*", true, 10),
                new DeviceInfo("F",  0x93, "F*", true, 10),
                new DeviceInfo("V",  0x94, "V*", true, 10),
                new DeviceInfo("B",  0xA0, "B*", true, 16),
                new DeviceInfo("SB", 0xA1, "SB", true, 16),
                new DeviceInfo("S",  0x98, "S*", true, 10),
                new DeviceInfo("DX", 0xA2, "DX", true, 16),
                new DeviceInfo("DY", 0xA3, "DY", true, 16),
                new DeviceInfo("TS", 0xC1, "TS", true, 10),
                new DeviceInfo("TC", 0xC0, "TC", true, 10),
                new DeviceInfo("SS", 0xC7, "SS", true, 10),
                new DeviceInfo("SC", 0xC6, "SC", true, 10),
                new DeviceInfo("CS", 0xC4, "CS", true, 10),
                new DeviceInfo("CC", 0xC3, "CC", true, 10),
                // ---- 字元件 ----
                new DeviceInfo("SD", 0xA9, "SD", false, 10),
                new DeviceInfo("D",  0xA8, "D*", false, 10),
                new DeviceInfo("W",  0xB4, "W*", false, 16),
                new DeviceInfo("SW", 0xB5, "SW", false, 16),
                new DeviceInfo("R",  0xAF, "R*", false, 10),
                new DeviceInfo("ZR", 0xB0, "ZR", false, 16),
                new DeviceInfo("Z",  0xCC, "Z*", false, 10),
                new DeviceInfo("TN", 0xC2, "TN", false, 10),
                new DeviceInfo("SN", 0xC8, "SN", false, 10),
                new DeviceInfo("CN", 0xC5, "CN", false, 10),
            };
            var dict = new Dictionary<string, DeviceInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in list) dict[d.Name] = d;
            return dict;
        }
    }

    /// <summary>批次混合讀取結果</summary>
    public sealed class RandomReadResult
    {
        public Dictionary<string, short> Words =
            new Dictionary<string, short>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> DWords =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }
}
