using System;

namespace MitsubishiSlmp
{
    public sealed class AlarmEvent
    {
        public string Id { get; set; }
        public string RuleName { get; set; }
        public string PlcName { get; set; }
        public string TagName { get; set; }
        public string Address { get; set; }
        public DataType Type { get; set; }
        public AlarmSeverity Severity { get; set; }
        public AlarmEventState State { get; set; }
        public string Message { get; set; }
        public string ValueText { get; set; }
        public DateTime RaisedAt { get; set; }
        public DateTime? ClearedAt { get; set; }
        public DateTime? AcknowledgedAt { get; set; }
        public string AckUser { get; set; }
        public bool Active { get; set; }
        public bool Acknowledged { get; set; }

        public AlarmEvent Clone()
        {
            return new AlarmEvent
            {
                Id = Id,
                RuleName = RuleName,
                PlcName = PlcName,
                TagName = TagName,
                Address = Address,
                Type = Type,
                Severity = Severity,
                State = State,
                Message = Message,
                ValueText = ValueText,
                RaisedAt = RaisedAt,
                ClearedAt = ClearedAt,
                AcknowledgedAt = AcknowledgedAt,
                AckUser = AckUser,
                Active = Active,
                Acknowledged = Acknowledged
            };
        }
    }
}
