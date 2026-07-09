using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MitsubishiSlmp;

namespace SlmpStudio.Runtime
{
    internal sealed class StoreForwardRecord
    {
        public string Id { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Channel { get; set; }
        public string Type { get; set; }
        public Dictionary<string, string> Fields { get; private set; }

        public StoreForwardRecord()
        {
            Id = Guid.NewGuid().ToString("N");
            CreatedAt = DateTime.Now;
            Fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public string ToJson()
        {
            var fields = new Dictionary<string, object>();
            foreach (var kv in Fields) fields[kv.Key] = kv.Value;
            return MiniJson.Serialize(new Dictionary<string, object>
            {
                { "Id", Id },
                { "CreatedAt", CreatedAt.ToString("o", CultureInfo.InvariantCulture) },
                { "Channel", Channel },
                { "Type", Type },
                { "Fields", fields }
            });
        }

        public static StoreForwardRecord FromJson(string json)
        {
            var root = MiniJson.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new FormatException("Store-forward record format invalid");

            var record = new StoreForwardRecord
            {
                Id = Text(root, "Id"),
                Channel = Text(root, "Channel"),
                Type = Text(root, "Type")
            };
            DateTime created;
            if (DateTime.TryParse(Text(root, "CreatedAt"), null, DateTimeStyles.RoundtripKind, out created))
                record.CreatedAt = created;

            object fieldsObj;
            var fields = root.TryGetValue("Fields", out fieldsObj) ? fieldsObj as Dictionary<string, object> : null;
            if (fields != null)
            {
                foreach (var kv in fields)
                    record.Fields[kv.Key] = kv.Value == null ? "" : kv.Value.ToString();
            }
            return record;
        }

        public static StoreForwardRecord DbTagValue(PlcTag tag)
        {
            var r = New("db", "tag_values");
            r.Fields["ts"] = Date(tag.Timestamp == default(DateTime) ? DateTime.Now : tag.Timestamp);
            r.Fields["plc_name"] = NormPlc(tag.PlcName);
            r.Fields["tag_name"] = tag.Name ?? "";
            r.Fields["address"] = tag.Address ?? "";
            r.Fields["data_type"] = tag.Type.ToString();
            r.Fields["value_text"] = tag.Value == null ? "" : Convert.ToString(tag.Value, CultureInfo.InvariantCulture);
            r.Fields["quality"] = tag.Ok ? "Good" : "Bad";
            r.Fields["error_text"] = tag.Error ?? "";
            return r;
        }

        public static StoreForwardRecord DbScenarioRun(ScenarioRule rule, string message)
        {
            var r = New("db", "scenario_runs");
            r.Fields["ts"] = Date(DateTime.Now);
            r.Fields["rule_name"] = rule == null ? "" : (rule.Name ?? "");
            r.Fields["trigger_plc"] = rule == null ? "" : NormPlc(rule.TriggerPlcName);
            r.Fields["trigger_address"] = rule == null ? "" : (rule.TriggerAddress ?? "");
            r.Fields["action_plc"] = rule == null ? "" : NormPlc(rule.ActionPlcName);
            r.Fields["action_address"] = rule == null ? "" : (rule.ActionAddress ?? "");
            r.Fields["action_value"] = rule == null ? "" : (rule.ActionValue ?? "");
            r.Fields["message"] = message ?? "";
            return r;
        }

        public static StoreForwardRecord DbAlarmEvent(AlarmEvent alarmEvent)
        {
            var r = New("db", "alarm_events");
            r.Fields["event_uid"] = alarmEvent.Id ?? "";
            r.Fields["ts"] = Date(DateTime.Now);
            r.Fields["state"] = alarmEvent.State.ToString();
            r.Fields["severity"] = alarmEvent.Severity.ToString();
            r.Fields["rule_name"] = alarmEvent.RuleName ?? "";
            r.Fields["plc_name"] = NormPlc(alarmEvent.PlcName);
            r.Fields["tag_name"] = alarmEvent.TagName ?? "";
            r.Fields["address"] = alarmEvent.Address ?? "";
            r.Fields["value_text"] = alarmEvent.ValueText ?? "";
            r.Fields["message"] = alarmEvent.Message ?? "";
            r.Fields["acknowledged"] = alarmEvent.Acknowledged ? "1" : "0";
            r.Fields["ack_user"] = alarmEvent.AckUser ?? "";
            r.Fields["ack_ts"] = alarmEvent.AcknowledgedAt.HasValue ? Date(alarmEvent.AcknowledgedAt.Value) : "";
            r.Fields["clear_ts"] = alarmEvent.ClearedAt.HasValue ? Date(alarmEvent.ClearedAt.Value) : "";
            return r;
        }

        public static StoreForwardRecord DbAudit(string level, string message)
        {
            var r = New("db", "audit_logs");
            r.Fields["ts"] = Date(DateTime.Now);
            r.Fields["level"] = level ?? "Info";
            r.Fields["message"] = message ?? "";
            return r;
        }

        public static StoreForwardRecord DbRecipeRun(string recipeName, string userName, bool success, int itemCount, string message)
        {
            var r = New("db", "recipe_runs");
            r.Fields["ts"] = Date(DateTime.Now);
            r.Fields["recipe_name"] = recipeName ?? "";
            r.Fields["user_name"] = userName ?? "";
            r.Fields["success"] = success ? "1" : "0";
            r.Fields["item_count"] = itemCount.ToString(CultureInfo.InvariantCulture);
            r.Fields["message"] = message ?? "";
            return r;
        }

        public static StoreForwardRecord DbScenarioData(string ruleName, string dataKey, string dataValue)
        {
            var r = New("db", "scenario_data_logs");
            r.Fields["ts"] = Date(DateTime.Now);
            r.Fields["rule_name"] = ruleName ?? "";
            r.Fields["data_key"] = dataKey ?? "";
            r.Fields["data_value"] = dataValue ?? "";
            return r;
        }

        public static StoreForwardRecord MqttPublish(string topic, byte[] payload, string verb)
        {
            var r = New("mqtt", "publish");
            r.Fields["topic"] = topic ?? "";
            r.Fields["payload"] = Convert.ToBase64String(payload ?? new byte[0]);
            r.Fields["verb"] = verb ?? "";
            return r;
        }

        private static StoreForwardRecord New(string channel, string type)
        {
            return new StoreForwardRecord { Channel = channel, Type = type };
        }

        private static string Text(Dictionary<string, object> root, string key)
        {
            object value;
            return root.TryGetValue(key, out value) && value != null ? value.ToString() : "";
        }

        private static string Date(DateTime value)
        {
            return value.ToString("o", CultureInfo.InvariantCulture);
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }
    }

    internal sealed class StoreForwardQueue
    {
        private readonly object _lock = new object();
        private readonly string _path;
        private string _lastError;

        public StoreForwardQueue(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) directory = "runtime-data\\store-forward";
            if (!Path.IsPathRooted(directory))
                directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, directory);
            Directory.CreateDirectory(directory);
            _path = Path.Combine(directory, "queue.jsonl");
        }

        public string PathText { get { return _path; } }
        public string LastError { get { lock (_lock) return _lastError; } }

        public void Enqueue(StoreForwardRecord record)
        {
            if (record == null) return;
            lock (_lock)
            {
                try
                {
                    File.AppendAllText(_path, record.ToJson() + Environment.NewLine);
                    _lastError = null;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                }
            }
        }

        public int Drain(string channel, Func<StoreForwardRecord, bool> sender, int maxBatch)
        {
            if (sender == null) return 0;
            channel = channel ?? "";
            maxBatch = maxBatch <= 0 ? 100 : maxBatch;

            lock (_lock)
            {
                if (!File.Exists(_path)) return 0;
                string[] lines = File.ReadAllLines(_path);
                var keep = new List<string>();
                int sent = 0;
                int attempted = 0;

                foreach (var line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    StoreForwardRecord record = null;
                    try { record = StoreForwardRecord.FromJson(line); }
                    catch
                    {
                        keep.Add(line);
                        continue;
                    }

                    bool channelMatch = string.Equals(record.Channel, channel, StringComparison.OrdinalIgnoreCase);
                    if (!channelMatch || attempted >= maxBatch)
                    {
                        keep.Add(line);
                        continue;
                    }

                    attempted++;
                    bool ok = false;
                    try { ok = sender(record); }
                    catch (Exception ex) { _lastError = ex.Message; }

                    if (ok)
                    {
                        sent++;
                        _lastError = null;
                    }
                    else
                    {
                        keep.Add(line);
                    }
                }

                Rewrite(keep);
                return sent;
            }
        }

        public int Count(string channel)
        {
            lock (_lock)
            {
                if (!File.Exists(_path)) return 0;
                int count = 0;
                foreach (var line in File.ReadAllLines(_path))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        var record = StoreForwardRecord.FromJson(line);
                        if (string.IsNullOrWhiteSpace(channel) || string.Equals(record.Channel, channel, StringComparison.OrdinalIgnoreCase))
                            count++;
                    }
                    catch { }
                }
                return count;
            }
        }

        private void Rewrite(List<string> lines)
        {
            string temp = _path + ".tmp";
            if (lines.Count == 0)
            {
                if (File.Exists(_path)) File.Delete(_path);
                if (File.Exists(temp)) File.Delete(temp);
                return;
            }

            File.WriteAllLines(temp, lines.ToArray());
            if (File.Exists(_path)) File.Delete(_path);
            File.Move(temp, _path);
        }
    }
}
