using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MitsubishiSlmp
{
    public sealed class ScenarioRuleEventArgs : EventArgs
    {
        public ScenarioRule Rule { get; private set; }
        public string Message { get; private set; }

        public ScenarioRuleEventArgs(ScenarioRule rule, string message)
        {
            Rule = rule;
            Message = message;
        }
    }

    public sealed class ScenarioEngine
    {
        private readonly SlmpClient _client;
        private readonly Func<string, SlmpClient> _clientResolver;
        private readonly List<ScenarioRule> _rules = new List<ScenarioRule>();
        private readonly Dictionary<string, string> _variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new object();

        public event EventHandler<ScenarioRuleEventArgs> RuleFired;
        public event EventHandler<Exception> Error;
        public Func<ScenarioRule, ScenarioActionStep, string> ExternalActionHandler { get; set; }
        public bool SimulationMode { get; set; }

        public ScenarioEngine(SlmpClient client)
        {
            _client = client;
        }

        public ScenarioEngine(Func<string, SlmpClient> clientResolver)
        {
            _clientResolver = clientResolver;
        }

        public void SetRules(IEnumerable<ScenarioRule> rules)
        {
            lock (_lock)
            {
                _rules.Clear();
                if (rules == null) return;
                foreach (var r in rules)
                    if (r != null) _rules.Add(r.Clone());
            }
        }

        public void Evaluate(PlcTag tag)
        {
            ScenarioRule[] snapshot;
            lock (_lock) snapshot = _rules.ToArray();

            foreach (var rule in snapshot)
            {
                if (!rule.IsTriggerFor(tag)) continue;

                bool matched = tag.Ok && IsMatched(rule.TriggerMode, rule.TriggerType, tag.Value, rule.TriggerValue);
                if (tag.Ok && rule.Conditions.Count > 0)
                    matched = ApplyLogic(rule, matched);

                bool fire = ShouldFire(rule, tag.Ok, matched);
                rule.LastMatched = matched;

                if (fire) FireAsync(rule);
            }
        }

        private void FireAsync(ScenarioRule rule)
        {
            Task.Run(delegate
            {
                try
                {
                    if (SimulationMode)
                    {
                        RaiseRuleFired(rule, "模擬: " + FormatAction(rule));
                    }
                    else
                    {
                        string message = ExecuteWithRetry(rule);
                        RaiseRuleFired(rule, message);
                    }
                }
                catch (Exception ex)
                {
                    TryRaiseErrorAlarm(rule, ex);
                    RaiseError(new SlmpException("劇本「" + rule.Name + "」執行失敗: " + ex.Message));
                }
            });
        }

        public void Simulate(ScenarioRule rule)
        {
            if (rule == null) return;
            var copy = rule.Clone();
            Task.Run(delegate
            {
                if (copy.DelayMs > 0) Thread.Sleep(copy.DelayMs);
                RaiseRuleFired(copy, "模擬: " + FormatAction(copy));
            });
        }

        private string ExecuteWithRetry(ScenarioRule rule)
        {
            int maxAttempts = Math.Max(1, rule.RetryCount + 1);
            Exception last = null;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try { return ExecuteOnce(rule, attempt); }
                catch (Exception ex)
                {
                    last = ex;
                    if (attempt >= maxAttempts) break;
                    Thread.Sleep(Math.Max(0, rule.RetryDelayMs));
                }
            }
            throw last ?? new SlmpException("劇本執行失敗");
        }

        private string ExecuteOnce(ScenarioRule rule, int attempt)
        {
            var sw = Stopwatch.StartNew();
            if (rule.DelayMs > 0) Thread.Sleep(rule.DelayMs);
            CheckTimeout(rule, sw);

            if (rule.WaitCondition != null && !string.IsNullOrWhiteSpace(rule.WaitCondition.Address))
            {
                WaitForCondition(rule.WaitCondition, rule.WaitTimeoutMs);
                CheckTimeout(rule, sw);
            }

            var messages = new List<string>();
            foreach (var action in EffectiveActions(rule))
            {
                string message = ExecuteAction(rule, action);
                if (!string.IsNullOrWhiteSpace(message)) messages.Add(message);
                CheckTimeout(rule, sw);
            }

            string text = messages.Count == 0 ? FormatAction(rule) : string.Join("; ", messages.ToArray());
            if (attempt > 1) text += " (retry attempt " + attempt + ")";
            return text;
        }

        private bool ApplyLogic(ScenarioRule rule, bool primaryMatched)
        {
            if (rule.LogicOperator == ScenarioLogicOperator.Or)
            {
                if (primaryMatched) return true;
                foreach (var condition in rule.Conditions)
                    if (ReadConditionMatched(condition)) return true;
                return false;
            }

            if (!primaryMatched) return false;
            foreach (var condition in rule.Conditions)
                if (!ReadConditionMatched(condition)) return false;
            return true;
        }

        private static bool ShouldFire(ScenarioRule rule, bool ok, bool matched)
        {
            if (!ok) return false;
            ScenarioEdgeMode edge = rule.EdgeMode;
            if (edge == ScenarioEdgeMode.None && rule.TriggerMode == ScenarioTriggerMode.AnyChange)
                edge = ScenarioEdgeMode.AnyChange;

            switch (edge)
            {
                case ScenarioEdgeMode.Rising:
                    return matched && !rule.LastMatched;
                case ScenarioEdgeMode.Falling:
                    return !matched && rule.LastMatched;
                case ScenarioEdgeMode.AnyChange:
                    return matched != rule.LastMatched;
                default:
                    return matched && !rule.LastMatched;
            }
        }

        private bool ReadConditionMatched(ScenarioCondition condition)
        {
            if (condition == null || string.IsNullOrWhiteSpace(condition.Address)) return true;
            var client = ResolveClient(condition.PlcName);
            object value = client.ReadValue(condition.Address, condition.Type, condition.StringWords);
            return IsMatched(condition.Mode, condition.Type, value, ResolveText(condition.Value));
        }

        private void WaitForCondition(ScenarioCondition condition, int timeoutMs)
        {
            int timeout = timeoutMs <= 0 ? 30000 : timeoutMs;
            DateTime deadline = DateTime.Now.AddMilliseconds(timeout);
            while (DateTime.Now <= deadline)
            {
                if (ReadConditionMatched(condition)) return;
                Thread.Sleep(100);
            }
            throw new TimeoutException("等待條件逾時: " + Norm(condition.PlcName) + "." + condition.Address);
        }

        private string ExecuteAction(ScenarioRule rule, ScenarioActionStep action)
        {
            if (action == null) return "";
            if (action.Kind == ScenarioActionKind.SetVariable)
            {
                string name = CleanVariableName(action.Address);
                if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("變數名稱不可空白");
                string value = ResolveText(action.Value);
                lock (_lock) _variables[name] = value;
                return "$" + name + " = " + value;
            }
            if (action.Kind == ScenarioActionKind.Calculate)
            {
                string name = CleanVariableName(action.Address);
                if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("計算結果變數不可空白");
                string value = Calculate(action.Value);
                lock (_lock) _variables[name] = value;
                return "$" + name + " = " + value;
            }
            if (action.Kind == ScenarioActionKind.HttpRequest)
                return ExecuteHttp(action);

            if (IsExternalAction(action.Kind))
                return ExecuteExternal(rule, action);

            if (string.IsNullOrWhiteSpace(action.Address)) return "";
            SlmpClient client = ResolveClient(action.PlcName);
            int words = action.StringWords <= 0 ? 8 : action.StringWords;
            if (action.Kind == ScenarioActionKind.Pulse)
            {
                client.WriteValue(action.Address, action.Type, ResolveText(action.Value), words);
                Thread.Sleep(Math.Max(1, action.PulseWidthMs));
                client.WriteValue(action.Address, action.Type, ResolveText(string.IsNullOrWhiteSpace(action.PulseOffValue) ? DefaultOffValue(action.Type) : action.PulseOffValue), words);
                return Norm(action.PlcName) + "." + action.Address + " pulse " + action.PulseWidthMs + "ms";
            }
            string writeValue = ResolveText(action.Value);
            client.WriteValue(action.Address, action.Type, writeValue, words);
            return Norm(action.PlcName) + "." + action.Address + " = " + writeValue;
        }

        private static ScenarioActionStep[] EffectiveActions(ScenarioRule rule)
        {
            if (rule.Actions.Count > 0) return rule.Actions.Select(a => a == null ? null : a.Clone()).Where(a => a != null).ToArray();
            return new[]
            {
                new ScenarioActionStep
                {
                    Kind = ScenarioActionKind.Write,
                    PlcName = rule.ActionPlcName,
                    Address = rule.ActionAddress,
                    Type = rule.ActionType,
                    Value = rule.ActionValue,
                    StringWords = rule.ActionStringWords
                }
            };
        }

        private static string DefaultOffValue(DataType type)
        {
            return type == DataType.Bool ? "OFF" : "0";
        }

        private static bool IsExternalAction(ScenarioActionKind kind)
        {
            return kind == ScenarioActionKind.ApplyRecipe
                || kind == ScenarioActionKind.DbRecord
                || kind == ScenarioActionKind.RaiseAlarm
                || kind == ScenarioActionKind.MqttPublish
                || kind == ScenarioActionKind.OpcUaWrite;
        }

        private string ExecuteExternal(ScenarioRule rule, ScenarioActionStep action)
        {
            if (ExternalActionHandler == null)
                throw new NotSupportedException(action.Kind + " requires a runtime external action handler");
            var copy = action.Clone();
            copy.Address = ResolveText(copy.Address);
            copy.Value = ResolveText(copy.Value);
            copy.Options = ResolveText(copy.Options);
            copy.PulseOffValue = ResolveText(copy.PulseOffValue);
            return ExternalActionHandler(rule, copy);
        }

        private string ExecuteHttp(ScenarioActionStep action)
        {
            string url = ResolveText(action.Address);
            if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("HTTP URL 不可空白");
            string method = string.IsNullOrWhiteSpace(action.Options) ? "POST" : action.Options.Trim().ToUpperInvariant();
            string body = ResolveText(action.Value);

            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = method;
            request.Timeout = 5000;
            request.ContentType = "application/json; charset=utf-8";
            if (method != "GET")
            {
                byte[] bytes = Encoding.UTF8.GetBytes(body ?? "");
                request.ContentLength = bytes.Length;
                using (var stream = request.GetRequestStream())
                    stream.Write(bytes, 0, bytes.Length);
            }

            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream() ?? Stream.Null))
            {
                string text = reader.ReadToEnd();
                return "HTTP " + (int)response.StatusCode + " " + url + (string.IsNullOrWhiteSpace(text) ? "" : " " + TrimMessage(text, 80));
            }
        }

        private void CheckTimeout(ScenarioRule rule, Stopwatch sw)
        {
            if (rule.ExecutionTimeoutMs > 0 && sw.ElapsedMilliseconds > rule.ExecutionTimeoutMs)
                throw new TimeoutException("劇本超時 " + rule.ExecutionTimeoutMs + " ms");
        }

        private void TryRaiseErrorAlarm(ScenarioRule rule, Exception ex)
        {
            if (rule == null || !rule.RaiseAlarmOnError || ExternalActionHandler == null) return;
            try
            {
                ExternalActionHandler(rule, new ScenarioActionStep
                {
                    Kind = ScenarioActionKind.RaiseAlarm,
                    Address = rule.Name,
                    Value = string.IsNullOrWhiteSpace(rule.ErrorAlarmMessage) ? ex.Message : rule.ErrorAlarmMessage + ": " + ex.Message,
                    Options = "Critical"
                });
            }
            catch { }
        }

        private static bool IsMatched(ScenarioTriggerMode mode, DataType type, object value, string compareText)
        {
            switch (mode)
            {
                case ScenarioTriggerMode.AnyChange:
                    return true;
                case ScenarioTriggerMode.On:
                    return ToBool(value);
                case ScenarioTriggerMode.Off:
                    return !ToBool(value);
                case ScenarioTriggerMode.Equals:
                    return CompareValue(type, value, compareText);
                case ScenarioTriggerMode.NotEquals:
                    return !CompareValue(type, value, compareText);
                default:
                    return false;
            }
        }

        private static bool CompareValue(DataType type, object value, string text)
        {
            if (value == null) return string.IsNullOrEmpty(text);
            switch (type)
            {
                case DataType.Bool:
                    return ToBool(value) == ParseBool(text);
                case DataType.Int16:
                case DataType.UInt16:
                case DataType.Int32:
                    return Convert.ToInt64(value, CultureInfo.InvariantCulture)
                        == long.Parse((text ?? "").Trim(), CultureInfo.InvariantCulture);
                case DataType.Real:
                    return Math.Abs(Convert.ToDouble(value, CultureInfo.InvariantCulture)
                        - double.Parse((text ?? "").Trim(), CultureInfo.InvariantCulture)) < 0.000001;
                default:
                    return string.Equals(Convert.ToString(value, CultureInfo.InvariantCulture),
                        text ?? "", StringComparison.Ordinal);
            }
        }

        private static bool ToBool(object value)
        {
            if (value == null) return false;
            if (value is bool) return (bool)value;
            if (value is string) return ParseBool((string)value);
            return Math.Abs(Convert.ToDouble(value, CultureInfo.InvariantCulture)) > 0.000001;
        }

        private static bool ParseBool(string text)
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
            throw new FormatException("Bool 條件需為 1/0、true/false、ON/OFF");
        }

        private static string FormatAction(ScenarioRule rule)
        {
            var actions = EffectiveActions(rule);
            if (actions.Length == 1)
            {
                var a = actions[0];
                if (a.Kind == ScenarioActionKind.SetVariable) return "$" + a.Address + " = " + a.Value;
                if (a.Kind == ScenarioActionKind.Calculate) return "$" + a.Address + " = " + a.Value;
                if (a.Kind == ScenarioActionKind.ApplyRecipe) return "Apply recipe " + (a.Address ?? a.Value);
                if (a.Kind == ScenarioActionKind.DbRecord) return "DB record " + (a.Address ?? "");
                if (a.Kind == ScenarioActionKind.RaiseAlarm) return "Alarm " + (a.Address ?? "");
                if (a.Kind == ScenarioActionKind.MqttPublish) return "MQTT " + (a.Address ?? "");
                if (a.Kind == ScenarioActionKind.OpcUaWrite) return "OPC UA " + (a.Address ?? "");
                if (a.Kind == ScenarioActionKind.HttpRequest) return "HTTP " + (a.Address ?? "");
                string text = Norm(a.PlcName) + "." + a.Address + " = " + a.Value;
                if (a.Kind == ScenarioActionKind.Pulse) text += " pulse " + a.PulseWidthMs + "ms";
                return text;
            }
            return actions.Length + " 筆 PLC 動作";
        }

        private string ResolveText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            string output = Regex.Replace(text, "\\$\\{(?<name>[A-Za-z_][A-Za-z0-9_]*)\\}", m => VariableValue(m.Groups["name"].Value));
            output = Regex.Replace(output, "\\$(?<name>[A-Za-z_][A-Za-z0-9_]*)", m => VariableValue(m.Groups["name"].Value));
            output = output.Replace("{now}", DateTime.Now.ToString("o", CultureInfo.InvariantCulture));
            return output;
        }

        private string VariableValue(string name)
        {
            lock (_lock)
            {
                string value;
                return _variables.TryGetValue(name ?? "", out value) ? value : "";
            }
        }

        private string Calculate(string expression)
        {
            string resolved = ResolveText(expression ?? "0");
            object value = new DataTable().Compute(resolved, "");
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static string CleanVariableName(string name)
        {
            return (name ?? "").Trim().TrimStart('$');
        }

        private static string TrimMessage(string text, int max)
        {
            text = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return text.Length <= max ? text : text.Substring(0, max) + "...";
        }

        private SlmpClient ResolveClient(string plcName)
        {
            if (_clientResolver != null)
            {
                var client = _clientResolver(Norm(plcName));
                if (client != null) return client;
            }
            if (_client != null) return _client;
            throw new SlmpException("找不到 PLC 連線: " + Norm(plcName));
        }

        private static string Norm(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }

        private void RaiseRuleFired(ScenarioRule rule, string message)
        {
            var h = RuleFired;
            if (h != null) h(this, new ScenarioRuleEventArgs(rule, message));
        }

        private void RaiseError(Exception ex)
        {
            var h = Error;
            if (h != null) h(this, ex);
        }
    }
}
