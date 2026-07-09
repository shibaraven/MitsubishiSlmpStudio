using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MitsubishiSlmp
{
    public sealed class PlcDeviceRange
    {
        public string Device { get; private set; }
        public int Min { get; private set; }
        public int Max { get; private set; }
        public bool CanWrite { get; private set; }

        public PlcDeviceRange(string device, int min, int max, bool canWrite)
        {
            Device = (device ?? "").Trim().ToUpperInvariant();
            Min = min;
            Max = max;
            CanWrite = canWrite;
        }
    }

    public sealed class PlcProfile
    {
        private readonly Dictionary<string, PlcDeviceRange> _ranges;

        public string Id { get; private set; }
        public string DisplayName { get; private set; }
        public PlcSeries Series { get; private set; }

        public PlcProfile(string id, string displayName, PlcSeries series, IEnumerable<PlcDeviceRange> ranges)
        {
            Id = id;
            DisplayName = displayName;
            Series = series;
            _ranges = new Dictionary<string, PlcDeviceRange>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in ranges) _ranges[r.Device] = r;
        }

        public IEnumerable<string> SupportedDevices
        {
            get { return _ranges.Keys.OrderBy(k => k); }
        }

        public PlcDeviceRange GetRange(string device)
        {
            PlcDeviceRange range;
            return _ranges.TryGetValue((device ?? "").Trim(), out range) ? range : null;
        }

        public void ValidateAddress(string address, DataType type, int stringWords)
        {
            var client = new SlmpClient("127.0.0.1", 1, Series);
            client.ValidateAddressForType(address, type, stringWords);

            int number;
            DeviceInfo device;
            if (type == DataType.Bool)
            {
                var b = client.ParseBoolAddress(address);
                device = b.Device;
                number = b.Number;
            }
            else
            {
                device = client.ParseAddress(address, out number);
            }

            var range = GetRange(device.Name);
            if (range == null)
                throw new SlmpException(DisplayName + " 不支援軟元件 " + device.Name);

            int span = device.IsBit ? 1 : WordSpan(type, stringWords);
            int end = number + span - 1;
            if (number < range.Min || end > range.Max)
            {
                throw new SlmpException(string.Format(CultureInfo.InvariantCulture,
                    "{0} 超出 {1} 的 {2} 範圍: {3}，允許 {4}..{5}",
                    address, DisplayName, device.Name, FormatNumber(number, device.Radix), FormatNumber(range.Min, device.Radix), FormatNumber(range.Max, device.Radix)));
            }
        }

        public void ValidateWriteAddress(string address, DataType type, int stringWords)
        {
            ValidateAddress(address, type, stringWords);

            var client = new SlmpClient("127.0.0.1", 1, Series);
            DeviceInfo device = type == DataType.Bool
                ? client.ParseBoolAddress(address).Device
                : client.ParseAddress(address, out _);
            var range = GetRange(device.Name);
            if (range != null && !range.CanWrite)
                throw new SlmpException("軟元件 " + device.Name + " 在 " + DisplayName + " Profile 中標記為不可寫入");
        }

        private static int WordSpan(DataType type, int stringWords)
        {
            switch (type)
            {
                case DataType.Int32:
                case DataType.Real:
                    return 2;
                case DataType.Str:
                    return Math.Max(1, stringWords);
                default:
                    return 1;
            }
        }

        private static string FormatNumber(int value, int radix)
        {
            if (radix == 16) return "0x" + value.ToString("X", CultureInfo.InvariantCulture);
            if (radix == 8) return Convert.ToString(value, 8);
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }

    public static class PlcProfileCatalog
    {
        public static PlcProfile Get(string id)
        {
            string key = (id ?? "").Trim();
            if (key.Equals("QRL", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Q/R/L", StringComparison.OrdinalIgnoreCase)
                || key.Equals("QrL", StringComparison.OrdinalIgnoreCase))
                return QrL();
            return Fx5u();
        }

        public static PlcProfile Get(PlcSeries series)
        {
            return series == PlcSeries.QrL ? QrL() : Fx5u();
        }

        public static PlcProfile[] All()
        {
            return new[] { Fx5u(), QrL() };
        }

        private static PlcProfile Fx5u()
        {
            return new PlcProfile("FX5U", "MELSEC iQ-F / FX5U", PlcSeries.Fx5u, new[]
            {
                R("X", 0, Convert.ToInt32("777", 8), false),
                R("Y", 0, Convert.ToInt32("777", 8), true),
                R("M", 0, 7999, true),
                R("L", 0, 7999, true),
                R("F", 0, 7999, true),
                R("V", 0, 7999, true),
                R("B", 0, 0x1FFF, true),
                R("S", 0, 4095, true),
                R("SM", 0, 9999, false),
                R("SB", 0, 0x1FFF, false),
                R("DX", 0, 0x1FFF, false),
                R("DY", 0, 0x1FFF, true),
                R("D", 0, 7999, true),
                R("W", 0, 0x1FFF, true),
                R("R", 0, 32767, true),
                R("ZR", 0, 32767, true),
                R("SD", 0, 9999, false),
                R("SW", 0, 0x1FFF, false),
                R("Z", 0, 15, true),
                R("TN", 0, 1023, true),
                R("SN", 0, 1023, true),
                R("CN", 0, 1023, true),
                R("TS", 0, 1023, true),
                R("TC", 0, 1023, true),
                R("SS", 0, 1023, true),
                R("SC", 0, 1023, true),
                R("CS", 0, 1023, true),
                R("CC", 0, 1023, true),
            });
        }

        private static PlcProfile QrL()
        {
            return new PlcProfile("QRL", "MELSEC Q / L / iQ-R", PlcSeries.QrL, new[]
            {
                R("X", 0, 0x1FFF, false),
                R("Y", 0, 0x1FFF, true),
                R("M", 0, 32767, true),
                R("L", 0, 32767, true),
                R("F", 0, 32767, true),
                R("V", 0, 32767, true),
                R("B", 0, 0x7FFF, true),
                R("S", 0, 32767, true),
                R("SM", 0, 9999, false),
                R("SB", 0, 0x7FFF, false),
                R("DX", 0, 0x1FFF, false),
                R("DY", 0, 0x1FFF, true),
                R("D", 0, 12287, true),
                R("W", 0, 0x7FFF, true),
                R("R", 0, 32767, true),
                R("ZR", 0, 0xFFFFF, true),
                R("SD", 0, 9999, false),
                R("SW", 0, 0x7FFF, false),
                R("Z", 0, 31, true),
                R("TN", 0, 2047, true),
                R("SN", 0, 2047, true),
                R("CN", 0, 2047, true),
                R("TS", 0, 2047, true),
                R("TC", 0, 2047, true),
                R("SS", 0, 2047, true),
                R("SC", 0, 2047, true),
                R("CS", 0, 2047, true),
                R("CC", 0, 2047, true),
            });
        }

        private static PlcDeviceRange R(string device, int min, int max, bool canWrite)
        {
            return new PlcDeviceRange(device, min, max, canWrite);
        }
    }
}
