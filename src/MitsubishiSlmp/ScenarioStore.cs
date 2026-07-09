using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MitsubishiSlmp
{
    public static class ScenarioStore
    {
        public static void Save(string path, IEnumerable<ScenarioRule> rules)
        {
            var arr = new List<object>();
            foreach (var r in rules)
            {
                var o = new Dictionary<string, object>();
                o["Name"] = r.Name;
                o["Enabled"] = r.Enabled;
                o["TriggerPlcName"] = NormPlc(r.TriggerPlcName);
                o["TriggerAddress"] = r.TriggerAddress;
                o["TriggerType"] = r.TriggerType.ToString();
                o["TriggerMode"] = r.TriggerMode.ToString();
                o["TriggerValue"] = r.TriggerValue;
                o["TriggerStringWords"] = r.TriggerStringWords;
                o["ActionPlcName"] = NormPlc(r.ActionPlcName);
                o["ActionAddress"] = r.ActionAddress;
                o["ActionType"] = r.ActionType.ToString();
                o["ActionValue"] = r.ActionValue;
                o["ActionStringWords"] = r.ActionStringWords;
                o["DelayMs"] = r.DelayMs;
                o["LogicOperator"] = r.LogicOperator.ToString();
                o["EdgeMode"] = r.EdgeMode.ToString();
                o["WaitTimeoutMs"] = r.WaitTimeoutMs;
                o["ExecutionTimeoutMs"] = r.ExecutionTimeoutMs;
                o["RetryCount"] = r.RetryCount;
                o["RetryDelayMs"] = r.RetryDelayMs;
                o["RaiseAlarmOnError"] = r.RaiseAlarmOnError;
                o["ErrorAlarmMessage"] = r.ErrorAlarmMessage;
                if (r.WaitCondition != null) o["WaitCondition"] = ConditionToJson(r.WaitCondition);
                var conditions = new List<object>();
                foreach (var c in r.Conditions)
                    if (c != null) conditions.Add(ConditionToJson(c));
                o["Conditions"] = conditions;
                var actions = new List<object>();
                foreach (var a in r.Actions)
                    if (a != null) actions.Add(ActionToJson(a));
                o["Actions"] = actions;
                arr.Add(o);
            }
            File.WriteAllText(path, MiniJson.Serialize(arr), Encoding.UTF8);
        }

        public static List<ScenarioRule> Load(string path)
        {
            var list = new List<ScenarioRule>();
            object root = MiniJson.Parse(File.ReadAllText(path, Encoding.UTF8));
            var arr = root as List<object>;
            if (arr == null) return list;

            foreach (var item in arr)
            {
                var o = item as Dictionary<string, object>;
                if (o == null) continue;
                var rule = new ScenarioRule();
                rule.Name = Get(o, "Name");
                rule.Enabled = SafeBool(Get(o, "Enabled"), true);
                rule.TriggerPlcName = NormPlc(Get(o, "TriggerPlcName"));
                rule.TriggerAddress = Get(o, "TriggerAddress");
                rule.TriggerType = ParseDataType(Get(o, "TriggerType"), DataType.Bool);
                rule.TriggerMode = ParseMode(Get(o, "TriggerMode"));
                rule.TriggerValue = Get(o, "TriggerValue");
                rule.TriggerStringWords = SafeInt(Get(o, "TriggerStringWords"), 8);
                rule.ActionPlcName = NormPlc(Get(o, "ActionPlcName"));
                rule.ActionAddress = Get(o, "ActionAddress");
                rule.ActionType = ParseDataType(Get(o, "ActionType"), DataType.Bool);
                rule.ActionValue = Get(o, "ActionValue");
                rule.ActionStringWords = SafeInt(Get(o, "ActionStringWords"), 8);
                rule.DelayMs = Math.Max(0, SafeInt(Get(o, "DelayMs"), 0));
                rule.LogicOperator = ParseLogic(Get(o, "LogicOperator"));
                rule.EdgeMode = ParseEdge(Get(o, "EdgeMode"));
                rule.WaitTimeoutMs = Math.Max(0, SafeInt(Get(o, "WaitTimeoutMs"), 0));
                rule.ExecutionTimeoutMs = Math.Max(0, SafeInt(Get(o, "ExecutionTimeoutMs"), 0));
                rule.RetryCount = Math.Max(0, SafeInt(Get(o, "RetryCount"), 0));
                rule.RetryDelayMs = Math.Max(0, SafeInt(Get(o, "RetryDelayMs"), 500));
                rule.RaiseAlarmOnError = SafeBool(Get(o, "RaiseAlarmOnError"), false);
                rule.ErrorAlarmMessage = Get(o, "ErrorAlarmMessage");
                var wait = GetObject(o, "WaitCondition");
                if (wait != null) rule.WaitCondition = ParseCondition(wait);
                foreach (var itemCondition in GetArray(o, "Conditions"))
                {
                    var d = itemCondition as Dictionary<string, object>;
                    if (d != null) rule.Conditions.Add(ParseCondition(d));
                }
                foreach (var itemAction in GetArray(o, "Actions"))
                {
                    var d = itemAction as Dictionary<string, object>;
                    if (d != null) rule.Actions.Add(ParseAction(d));
                }
                list.Add(rule);
            }
            return list;
        }

        private static Dictionary<string, object> ConditionToJson(ScenarioCondition condition)
        {
            return new Dictionary<string, object>
            {
                { "PlcName", NormPlc(condition.PlcName) },
                { "Address", condition.Address },
                { "Type", condition.Type.ToString() },
                { "Mode", condition.Mode.ToString() },
                { "Value", condition.Value },
                { "StringWords", condition.StringWords }
            };
        }

        private static Dictionary<string, object> ActionToJson(ScenarioActionStep action)
        {
            return new Dictionary<string, object>
            {
                { "Kind", action.Kind.ToString() },
                { "PlcName", NormPlc(action.PlcName) },
                { "Address", action.Address },
                { "Type", action.Type.ToString() },
                { "Value", action.Value },
                { "StringWords", action.StringWords },
                { "PulseWidthMs", action.PulseWidthMs },
                { "PulseOffValue", action.PulseOffValue },
                { "Options", action.Options }
            };
        }

        private static ScenarioCondition ParseCondition(Dictionary<string, object> o)
        {
            return new ScenarioCondition
            {
                PlcName = NormPlc(Get(o, "PlcName")),
                Address = Get(o, "Address"),
                Type = ParseDataType(Get(o, "Type"), DataType.Bool),
                Mode = ParseMode(Get(o, "Mode")),
                Value = Get(o, "Value"),
                StringWords = SafeInt(Get(o, "StringWords"), 8)
            };
        }

        private static ScenarioActionStep ParseAction(Dictionary<string, object> o)
        {
            return new ScenarioActionStep
            {
                Kind = ParseActionKind(Get(o, "Kind")),
                PlcName = NormPlc(Get(o, "PlcName")),
                Address = Get(o, "Address"),
                Type = ParseDataType(Get(o, "Type"), DataType.Bool),
                Value = Get(o, "Value"),
                StringWords = SafeInt(Get(o, "StringWords"), 8),
                PulseWidthMs = Math.Max(0, SafeInt(Get(o, "PulseWidthMs"), 300)),
                PulseOffValue = Get(o, "PulseOffValue"),
                Options = Get(o, "Options")
            };
        }

        private static Dictionary<string, object> GetObject(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        private static List<object> GetArray(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) && v is List<object> ? (List<object>)v : new List<object>();
        }

        private static string Get(Dictionary<string, object> o, string key)
        {
            object v; return o.TryGetValue(key, out v) && v != null ? v.ToString() : "";
        }

        private static DataType ParseDataType(string text, DataType def)
        {
            DataType t;
            return Enum.TryParse(text, true, out t) ? t : def;
        }

        private static ScenarioTriggerMode ParseMode(string text)
        {
            ScenarioTriggerMode mode;
            return Enum.TryParse(text, true, out mode) ? mode : ScenarioTriggerMode.On;
        }

        private static ScenarioLogicOperator ParseLogic(string text)
        {
            ScenarioLogicOperator mode;
            return Enum.TryParse(text, true, out mode) ? mode : ScenarioLogicOperator.And;
        }

        private static ScenarioEdgeMode ParseEdge(string text)
        {
            ScenarioEdgeMode mode;
            return Enum.TryParse(text, true, out mode) ? mode : ScenarioEdgeMode.None;
        }

        private static ScenarioActionKind ParseActionKind(string text)
        {
            ScenarioActionKind kind;
            return Enum.TryParse(text, true, out kind) ? kind : ScenarioActionKind.Write;
        }

        private static int SafeInt(string text, int def)
        {
            int n;
            if (int.TryParse((text ?? "").Trim(), out n)) return n;
            double d;
            if (double.TryParse((text ?? "").Trim(), out d)) return (int)d;
            return def;
        }

        private static bool SafeBool(string text, bool def)
        {
            bool b;
            if (bool.TryParse((text ?? "").Trim(), out b)) return b;
            if (text == "1") return true;
            if (text == "0") return false;
            return def;
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }
    }
}
