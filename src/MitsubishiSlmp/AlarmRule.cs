using System;
using System.Globalization;

namespace MitsubishiSlmp
{
    public sealed class AlarmRule
    {
        public string Name { get; set; }
        public bool Enabled { get; set; }
        public string PlcName { get; set; }
        public string TagName { get; set; }
        public string Address { get; set; }
        public DataType Type { get; set; }
        public int StringWords { get; set; }
        public AlarmConditionMode Condition { get; set; }
        public string ThresholdValue { get; set; }
        public AlarmSeverity Severity { get; set; }
        public string Message { get; set; }
        public bool RequireAck { get; set; }

        public AlarmRule()
        {
            Enabled = true;
            PlcName = "PLC1";
            Type = DataType.Bool;
            StringWords = 8;
            Condition = AlarmConditionMode.On;
            ThresholdValue = "ON";
            Severity = AlarmSeverity.Warning;
            RequireAck = true;
        }

        public AlarmRule Clone()
        {
            return new AlarmRule
            {
                Name = Name,
                Enabled = Enabled,
                PlcName = PlcName,
                TagName = TagName,
                Address = Address,
                Type = Type,
                StringWords = StringWords,
                Condition = Condition,
                ThresholdValue = ThresholdValue,
                Severity = Severity,
                Message = Message,
                RequireAck = RequireAck
            };
        }

        public bool IsFor(PlcTag tag)
        {
            if (tag == null || !Enabled) return false;
            if (!string.Equals(Norm(PlcName), Norm(tag.PlcName), StringComparison.OrdinalIgnoreCase)) return false;

            string tagName = (TagName ?? "").Trim();
            if (tagName.Length > 0 && string.Equals(tagName, (tag.Name ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                return true;

            string address = (Address ?? "").Trim();
            return address.Length > 0
                && string.Equals(address, (tag.Address ?? "").Trim(), StringComparison.OrdinalIgnoreCase)
                && Type == tag.Type;
        }

        public bool Evaluate(PlcTag tag)
        {
            if (!IsFor(tag)) return false;
            if (Condition == AlarmConditionMode.BadQuality) return !tag.Ok;
            if (!tag.Ok) return false;

            switch (Condition)
            {
                case AlarmConditionMode.On:
                    return ToBool(tag.Value);
                case AlarmConditionMode.Off:
                    return !ToBool(tag.Value);
                case AlarmConditionMode.Equals:
                    return CompareValue(Type, tag.Value, ThresholdValue);
                case AlarmConditionMode.NotEquals:
                    return !CompareValue(Type, tag.Value, ThresholdValue);
                case AlarmConditionMode.GreaterThan:
                    return ToDouble(tag.Value) > ToDouble(ThresholdValue);
                case AlarmConditionMode.GreaterOrEqual:
                    return ToDouble(tag.Value) >= ToDouble(ThresholdValue);
                case AlarmConditionMode.LessThan:
                    return ToDouble(tag.Value) < ToDouble(ThresholdValue);
                case AlarmConditionMode.LessOrEqual:
                    return ToDouble(tag.Value) <= ToDouble(ThresholdValue);
                default:
                    return false;
            }
        }

        public string TargetText
        {
            get
            {
                string tag = (TagName ?? "").Trim();
                if (tag.Length > 0) return Norm(PlcName) + "." + tag;
                return Norm(PlcName) + "." + (Address ?? "").Trim();
            }
        }

        private static bool CompareValue(DataType type, object value, string text)
        {
            if (value == null) return string.IsNullOrEmpty(text);
            if (type == DataType.Bool) return ToBool(value) == ToBool(text);
            if (type == DataType.Str)
                return string.Equals(Convert.ToString(value, CultureInfo.InvariantCulture),
                    text ?? "", StringComparison.Ordinal);
            return Math.Abs(ToDouble(value) - ToDouble(text)) < 0.000001;
        }

        private static double ToDouble(object value)
        {
            if (value == null) return 0;
            if (value is string) return double.Parse(((string)value).Trim(), CultureInfo.InvariantCulture);
            return Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }

        private static bool ToBool(object value)
        {
            if (value == null) return false;
            if (value is bool) return (bool)value;
            if (!(value is string)) return Math.Abs(Convert.ToDouble(value, CultureInfo.InvariantCulture)) > 0.000001;

            string v = ((string)value).Trim();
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
            throw new FormatException("Bool 告警值需為 1/0、true/false、ON/OFF");
        }

        private static string Norm(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }
    }
}
