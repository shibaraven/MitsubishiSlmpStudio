using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using MitsubishiSlmp;

namespace SlmpStudio.Runtime
{
    internal static class SparkplugPayloadEncoder
    {
        public static byte[] Encode(IEnumerable<PlcTag> tags, ulong sequence)
        {
            using (var ms = new MemoryStream())
            {
                WriteVarintField(ms, 1, UnixMillis(DateTime.UtcNow));
                foreach (var tag in tags ?? new PlcTag[0])
                {
                    byte[] metric = EncodeMetric(tag);
                    WriteBytesField(ms, 2, metric);
                }
                WriteVarintField(ms, 3, sequence);
                return ms.ToArray();
            }
        }

        private static byte[] EncodeMetric(PlcTag tag)
        {
            using (var ms = new MemoryStream())
            {
                WriteStringField(ms, 1, MetricName(tag));
                WriteVarintField(ms, 3, UnixMillis((tag.Timestamp == default(DateTime) ? DateTime.Now : tag.Timestamp).ToUniversalTime()));
                WriteVarintField(ms, 4, SparkplugDataType(tag.Type));

                object value = tag.Ok ? tag.Value : null;
                if (value == null)
                {
                    WriteVarintField(ms, 7, 1);
                }
                else
                {
                    switch (tag.Type)
                    {
                        case DataType.Bool:
                            WriteVarintField(ms, 14, ToBool(value) ? 1UL : 0UL);
                            break;
                        case DataType.Int16:
                            WriteVarintField(ms, 10, unchecked((ulong)(long)Convert.ToInt16(value, CultureInfo.InvariantCulture)));
                            break;
                        case DataType.UInt16:
                            WriteVarintField(ms, 10, Convert.ToUInt16(value, CultureInfo.InvariantCulture));
                            break;
                        case DataType.Int32:
                            WriteVarintField(ms, 10, unchecked((ulong)(long)Convert.ToInt32(value, CultureInfo.InvariantCulture)));
                            break;
                        case DataType.Real:
                            WriteFloatField(ms, 12, Convert.ToSingle(value, CultureInfo.InvariantCulture));
                            break;
                        default:
                            WriteStringField(ms, 15, Convert.ToString(value, CultureInfo.InvariantCulture));
                            break;
                    }
                }

                return ms.ToArray();
            }
        }

        private static string MetricName(PlcTag tag)
        {
            string plc = string.IsNullOrWhiteSpace(tag.PlcName) ? "PLC1" : tag.PlcName.Trim();
            string name = string.IsNullOrWhiteSpace(tag.Name) ? (tag.Address ?? "").Trim() : tag.Name.Trim();
            return plc + "/" + name;
        }

        private static ulong SparkplugDataType(DataType type)
        {
            switch (type)
            {
                case DataType.Bool: return 11;
                case DataType.Int16: return 2;
                case DataType.UInt16: return 6;
                case DataType.Int32: return 3;
                case DataType.Real: return 9;
                case DataType.Str: return 12;
                default: return 0;
            }
        }

        private static bool ToBool(object value)
        {
            if (value is bool) return (bool)value;
            string v = Convert.ToString(value, CultureInfo.InvariantCulture).Trim();
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase);
        }

        private static ulong UnixMillis(DateTime utc)
        {
            var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            return (ulong)Math.Max(0, (utc - epoch).TotalMilliseconds);
        }

        private static void WriteStringField(Stream stream, int fieldNumber, string value)
        {
            WriteBytesField(stream, fieldNumber, Encoding.UTF8.GetBytes(value ?? ""));
        }

        private static void WriteBytesField(Stream stream, int fieldNumber, byte[] value)
        {
            WriteVarint(stream, (ulong)((fieldNumber << 3) | 2));
            WriteVarint(stream, (ulong)(value == null ? 0 : value.Length));
            if (value != null && value.Length > 0) stream.Write(value, 0, value.Length);
        }

        private static void WriteVarintField(Stream stream, int fieldNumber, ulong value)
        {
            WriteVarint(stream, (ulong)(fieldNumber << 3));
            WriteVarint(stream, value);
        }

        private static void WriteFloatField(Stream stream, int fieldNumber, float value)
        {
            WriteVarint(stream, (ulong)((fieldNumber << 3) | 5));
            byte[] bytes = BitConverter.GetBytes(value);
            stream.Write(bytes, 0, 4);
        }

        private static void WriteVarint(Stream stream, ulong value)
        {
            while (value >= 0x80)
            {
                stream.WriteByte((byte)(value | 0x80));
                value >>= 7;
            }
            stream.WriteByte((byte)value);
        }

        public static SparkplugMetric[] DecodeMetrics(byte[] payload)
        {
            var metrics = new List<SparkplugMetric>();
            if (payload == null) return metrics.ToArray();
            int offset = 0;
            while (offset < payload.Length)
            {
                ulong key = ReadVarint(payload, ref offset);
                int field = (int)(key >> 3);
                int wire = (int)(key & 7);
                if (field == 2 && wire == 2)
                {
                    int len = (int)ReadVarint(payload, ref offset);
                    if (len < 0 || offset + len > payload.Length) break;
                    var body = new byte[len];
                    Array.Copy(payload, offset, body, 0, len);
                    offset += len;
                    metrics.Add(DecodeMetric(body));
                }
                else
                {
                    Skip(payload, ref offset, wire);
                }
            }
            return metrics.ToArray();
        }

        private static SparkplugMetric DecodeMetric(byte[] body)
        {
            var metric = new SparkplugMetric();
            int offset = 0;
            ulong dataType = 0;
            while (offset < body.Length)
            {
                ulong key = ReadVarint(body, ref offset);
                int field = (int)(key >> 3);
                int wire = (int)(key & 7);
                switch (field)
                {
                    case 1:
                        metric.Name = ReadString(body, ref offset);
                        break;
                    case 4:
                        dataType = ReadVarint(body, ref offset);
                        metric.Type = FromSparkplugDataType(dataType);
                        break;
                    case 10:
                        metric.ValueText = unchecked((long)ReadVarint(body, ref offset)).ToString(CultureInfo.InvariantCulture);
                        break;
                    case 11:
                        metric.ValueText = unchecked((long)ReadVarint(body, ref offset)).ToString(CultureInfo.InvariantCulture);
                        break;
                    case 12:
                        metric.ValueText = ReadFloat(body, ref offset).ToString(CultureInfo.InvariantCulture);
                        break;
                    case 13:
                        metric.ValueText = ReadDouble(body, ref offset).ToString(CultureInfo.InvariantCulture);
                        break;
                    case 14:
                        metric.ValueText = ReadVarint(body, ref offset) == 0 ? "OFF" : "ON";
                        break;
                    case 15:
                        metric.ValueText = ReadString(body, ref offset);
                        break;
                    default:
                        Skip(body, ref offset, wire);
                        break;
                }
            }
            return metric;
        }

        private static DataType FromSparkplugDataType(ulong dataType)
        {
            switch (dataType)
            {
                case 11: return DataType.Bool;
                case 2: return DataType.Int16;
                case 6: return DataType.UInt16;
                case 3: return DataType.Int32;
                case 9:
                case 10:
                    return DataType.Real;
                case 12: return DataType.Str;
                default: return DataType.Str;
            }
        }

        private static string ReadString(byte[] data, ref int offset)
        {
            int len = (int)ReadVarint(data, ref offset);
            if (len < 0 || offset + len > data.Length) throw new FormatException("Sparkplug string length invalid");
            string text = Encoding.UTF8.GetString(data, offset, len);
            offset += len;
            return text;
        }

        private static float ReadFloat(byte[] data, ref int offset)
        {
            if (offset + 4 > data.Length) throw new FormatException("Sparkplug float length invalid");
            float value = BitConverter.ToSingle(data, offset);
            offset += 4;
            return value;
        }

        private static double ReadDouble(byte[] data, ref int offset)
        {
            if (offset + 8 > data.Length) throw new FormatException("Sparkplug double length invalid");
            double value = BitConverter.ToDouble(data, offset);
            offset += 8;
            return value;
        }

        private static ulong ReadVarint(byte[] data, ref int offset)
        {
            ulong result = 0;
            int shift = 0;
            while (offset < data.Length)
            {
                byte b = data[offset++];
                result |= ((ulong)(b & 0x7F)) << shift;
                if ((b & 0x80) == 0) return result;
                shift += 7;
                if (shift > 63) throw new FormatException("Sparkplug varint invalid");
            }
            throw new FormatException("Sparkplug varint truncated");
        }

        private static void Skip(byte[] data, ref int offset, int wire)
        {
            switch (wire)
            {
                case 0:
                    ReadVarint(data, ref offset);
                    break;
                case 1:
                    offset += 8;
                    break;
                case 2:
                    int len = (int)ReadVarint(data, ref offset);
                    offset += len;
                    break;
                case 5:
                    offset += 4;
                    break;
                default:
                    throw new FormatException("Sparkplug wire type unsupported: " + wire);
            }
            if (offset > data.Length) throw new FormatException("Sparkplug payload truncated");
        }
    }

    internal sealed class SparkplugMetric
    {
        public string Name { get; set; }
        public DataType Type { get; set; }
        public string ValueText { get; set; }
    }
}
