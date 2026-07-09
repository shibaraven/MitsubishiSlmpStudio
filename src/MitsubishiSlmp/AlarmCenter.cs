using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MitsubishiSlmp
{
    public sealed class AlarmEventArgs : EventArgs
    {
        public AlarmEvent Event { get; private set; }

        public AlarmEventArgs(AlarmEvent alarmEvent)
        {
            Event = alarmEvent;
        }
    }

    public sealed class AlarmCenter
    {
        private readonly object _lock = new object();
        private readonly List<AlarmRule> _rules = new List<AlarmRule>();
        private readonly Dictionary<string, AlarmEvent> _active = new Dictionary<string, AlarmEvent>(StringComparer.OrdinalIgnoreCase);
        private readonly List<AlarmEvent> _history = new List<AlarmEvent>();
        private int _maxHistory = 500;

        public event EventHandler<AlarmEventArgs> AlarmChanged;

        public int MaxHistory
        {
            get { return _maxHistory; }
            set { _maxHistory = Math.Max(10, value); }
        }

        public void SetRules(IEnumerable<AlarmRule> rules)
        {
            lock (_lock)
            {
                _rules.Clear();
                if (rules == null) return;
                foreach (var rule in rules)
                    if (rule != null) _rules.Add(rule.Clone());
            }
        }

        public AlarmRule[] RulesSnapshot()
        {
            lock (_lock) return _rules.Select(r => r.Clone()).ToArray();
        }

        public AlarmEvent[] ActiveSnapshot()
        {
            lock (_lock) return _active.Values.OrderByDescending(e => e.RaisedAt).Select(e => e.Clone()).ToArray();
        }

        public AlarmEvent[] HistorySnapshot()
        {
            lock (_lock) return _history.OrderByDescending(e => e.RaisedAt).Select(e => e.Clone()).ToArray();
        }

        public AlarmEvent[] Evaluate(PlcTag tag)
        {
            var changed = new List<AlarmEvent>();
            lock (_lock)
            {
                foreach (var rule in _rules)
                {
                    if (!rule.IsFor(tag)) continue;
                    string key = Key(rule);
                    AlarmEvent current;
                    bool active = rule.Evaluate(tag);

                    if (active)
                    {
                        if (_active.TryGetValue(key, out current))
                        {
                            current.ValueText = ValueText(tag);
                            continue;
                        }

                        current = CreateEvent(rule, tag);
                        _active[key] = current;
                        AddHistory(current);
                        changed.Add(current.Clone());
                    }
                    else if (_active.TryGetValue(key, out current))
                    {
                        current.Active = false;
                        current.State = AlarmEventState.Cleared;
                        current.ClearedAt = DateTime.Now;
                        current.ValueText = ValueText(tag);
                        _active.Remove(key);
                        changed.Add(current.Clone());
                    }
                }
            }

            foreach (var alarmEvent in changed) RaiseChanged(alarmEvent);
            return changed.ToArray();
        }

        public AlarmEvent RaiseManual(string ruleName, string message, AlarmSeverity severity, string plcName, string address, string valueText)
        {
            var alarmEvent = new AlarmEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                RuleName = string.IsNullOrWhiteSpace(ruleName) ? "ManualAlarm" : ruleName.Trim(),
                PlcName = Norm(plcName),
                TagName = "",
                Address = address ?? "",
                Type = DataType.Str,
                Severity = severity,
                State = AlarmEventState.Active,
                Message = string.IsNullOrWhiteSpace(message) ? "Manual alarm" : message.Trim(),
                ValueText = valueText ?? "",
                RaisedAt = DateTime.Now,
                Active = true,
                Acknowledged = false
            };

            lock (_lock)
            {
                _active[Norm(alarmEvent.PlcName) + "|" + alarmEvent.RuleName] = alarmEvent;
                AddHistory(alarmEvent);
            }
            RaiseChanged(alarmEvent.Clone());
            return alarmEvent.Clone();
        }

        public AlarmEvent Acknowledge(string id, string user)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            AlarmEvent result = null;
            lock (_lock)
            {
                foreach (var evt in _active.Values.Concat(_history))
                {
                    if (!string.Equals(evt.Id, id.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                    evt.Acknowledged = true;
                    evt.State = AlarmEventState.Acknowledged;
                    evt.AcknowledgedAt = DateTime.Now;
                    evt.AckUser = string.IsNullOrWhiteSpace(user) ? "operator" : user.Trim();
                    result = evt.Clone();
                    break;
                }
            }
            if (result != null) RaiseChanged(result);
            return result;
        }

        private static AlarmEvent CreateEvent(AlarmRule rule, PlcTag tag)
        {
            string message = string.IsNullOrWhiteSpace(rule.Message)
                ? rule.Name + " active"
                : rule.Message.Trim();

            return new AlarmEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                RuleName = rule.Name ?? "",
                PlcName = Norm(rule.PlcName),
                TagName = string.IsNullOrWhiteSpace(rule.TagName) ? (tag.Name ?? "") : rule.TagName.Trim(),
                Address = string.IsNullOrWhiteSpace(rule.Address) ? (tag.Address ?? "") : rule.Address.Trim(),
                Type = rule.Type,
                Severity = rule.Severity,
                State = AlarmEventState.Active,
                Message = message,
                ValueText = ValueText(tag),
                RaisedAt = DateTime.Now,
                Active = true,
                Acknowledged = false
            };
        }

        private void AddHistory(AlarmEvent evt)
        {
            _history.Add(evt);
            if (_history.Count <= _maxHistory) return;
            _history.RemoveRange(0, _history.Count - _maxHistory);
        }

        private static string Key(AlarmRule rule)
        {
            return Norm(rule.PlcName) + "|" + (rule.Name ?? "").Trim();
        }

        private static string ValueText(PlcTag tag)
        {
            if (tag == null) return "";
            if (!tag.Ok) return "ERR: " + (tag.Error ?? "");
            return tag.Value == null ? "" : Convert.ToString(tag.Value, CultureInfo.InvariantCulture);
        }

        private static string Norm(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }

        private void RaiseChanged(AlarmEvent alarmEvent)
        {
            var h = AlarmChanged;
            if (h != null) h(this, new AlarmEventArgs(alarmEvent));
        }
    }
}
