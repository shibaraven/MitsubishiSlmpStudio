using System;

namespace MitsubishiSlmp
{
    public enum ScenarioLogicOperator { And, Or }
    public enum ScenarioEdgeMode { None, Rising, Falling, AnyChange }
    public enum ScenarioActionKind
    {
        Write,
        Pulse,
        SetVariable,
        Calculate,
        ApplyRecipe,
        DbRecord,
        RaiseAlarm,
        MqttPublish,
        OpcUaWrite,
        HttpRequest
    }

    public sealed class ScenarioCondition
    {
        public string PlcName { get; set; }
        public string Address { get; set; }
        public DataType Type { get; set; }
        public ScenarioTriggerMode Mode { get; set; }
        public string Value { get; set; }
        public int StringWords { get; set; }

        public ScenarioCondition()
        {
            PlcName = "PLC1";
            Type = DataType.Bool;
            Mode = ScenarioTriggerMode.On;
            Value = "ON";
            StringWords = 8;
        }

        public ScenarioCondition Clone()
        {
            return new ScenarioCondition
            {
                PlcName = PlcName,
                Address = Address,
                Type = Type,
                Mode = Mode,
                Value = Value,
                StringWords = StringWords
            };
        }
    }

    public sealed class ScenarioActionStep
    {
        public ScenarioActionKind Kind { get; set; }
        public string PlcName { get; set; }
        public string Address { get; set; }
        public DataType Type { get; set; }
        public string Value { get; set; }
        public int StringWords { get; set; }
        public int PulseWidthMs { get; set; }
        public string PulseOffValue { get; set; }
        public string Options { get; set; }

        public ScenarioActionStep()
        {
            Kind = ScenarioActionKind.Write;
            PlcName = "PLC1";
            Type = DataType.Bool;
            Value = "ON";
            StringWords = 8;
            PulseWidthMs = 300;
            PulseOffValue = "OFF";
            Options = "";
        }

        public ScenarioActionStep Clone()
        {
            return new ScenarioActionStep
            {
                Kind = Kind,
                PlcName = PlcName,
                Address = Address,
                Type = Type,
                Value = Value,
                StringWords = StringWords,
                PulseWidthMs = PulseWidthMs,
                PulseOffValue = PulseOffValue,
                Options = Options
            };
        }
    }

    public sealed class ScenarioRule
    {
        internal bool LastMatched;

        public string Name { get; set; }
        public bool Enabled { get; set; }
        public string TriggerPlcName { get; set; }
        public string TriggerAddress { get; set; }
        public DataType TriggerType { get; set; }
        public ScenarioTriggerMode TriggerMode { get; set; }
        public string TriggerValue { get; set; }
        public int TriggerStringWords { get; set; }
        public string ActionPlcName { get; set; }
        public string ActionAddress { get; set; }
        public DataType ActionType { get; set; }
        public string ActionValue { get; set; }
        public int ActionStringWords { get; set; }
        public int DelayMs { get; set; }
        public ScenarioLogicOperator LogicOperator { get; set; }
        public ScenarioEdgeMode EdgeMode { get; set; }
        public int WaitTimeoutMs { get; set; }
        public int ExecutionTimeoutMs { get; set; }
        public int RetryCount { get; set; }
        public int RetryDelayMs { get; set; }
        public bool RaiseAlarmOnError { get; set; }
        public string ErrorAlarmMessage { get; set; }
        public ScenarioCondition WaitCondition { get; set; }
        public System.Collections.Generic.List<ScenarioCondition> Conditions { get; private set; }
        public System.Collections.Generic.List<ScenarioActionStep> Actions { get; private set; }

        public ScenarioRule()
        {
            Enabled = true;
            TriggerPlcName = "PLC1";
            TriggerType = DataType.Bool;
            TriggerMode = ScenarioTriggerMode.On;
            TriggerValue = "ON";
            TriggerStringWords = 8;
            ActionPlcName = "PLC1";
            ActionType = DataType.Bool;
            ActionValue = "ON";
            ActionStringWords = 8;
            LogicOperator = ScenarioLogicOperator.And;
            EdgeMode = ScenarioEdgeMode.None;
            WaitTimeoutMs = 0;
            ExecutionTimeoutMs = 0;
            RetryCount = 0;
            RetryDelayMs = 500;
            RaiseAlarmOnError = false;
            ErrorAlarmMessage = "";
            Conditions = new System.Collections.Generic.List<ScenarioCondition>();
            Actions = new System.Collections.Generic.List<ScenarioActionStep>();
        }

        public ScenarioRule Clone()
        {
            var copy = new ScenarioRule
            {
                Name = Name,
                Enabled = Enabled,
                TriggerPlcName = TriggerPlcName,
                TriggerAddress = TriggerAddress,
                TriggerType = TriggerType,
                TriggerMode = TriggerMode,
                TriggerValue = TriggerValue,
                TriggerStringWords = TriggerStringWords,
                ActionPlcName = ActionPlcName,
                ActionAddress = ActionAddress,
                ActionType = ActionType,
                ActionValue = ActionValue,
                ActionStringWords = ActionStringWords,
                DelayMs = DelayMs,
                LogicOperator = LogicOperator,
                EdgeMode = EdgeMode,
                WaitTimeoutMs = WaitTimeoutMs,
                ExecutionTimeoutMs = ExecutionTimeoutMs,
                RetryCount = RetryCount,
                RetryDelayMs = RetryDelayMs,
                RaiseAlarmOnError = RaiseAlarmOnError,
                ErrorAlarmMessage = ErrorAlarmMessage,
                WaitCondition = WaitCondition == null ? null : WaitCondition.Clone()
            };
            foreach (var c in Conditions)
                if (c != null) copy.Conditions.Add(c.Clone());
            foreach (var a in Actions)
                if (a != null) copy.Actions.Add(a.Clone());
            return copy;
        }

        public bool IsTriggerFor(PlcTag tag)
        {
            return tag != null
                && Enabled
                && string.Equals(Norm(TriggerPlcName), Norm(tag.PlcName), StringComparison.OrdinalIgnoreCase)
                && TriggerType == tag.Type
                && string.Equals((TriggerAddress ?? "").Trim(), (tag.Address ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static string Norm(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }
    }
}
