using MitsubishiSlmp;

namespace SlmpStudio.Runtime
{
    internal static class DemoProjectFactory
    {
        public static StudioProject Create()
        {
            var project = new StudioProject
            {
                ProjectName = "SLMP Runtime Demo",
                ProfileId = "FX5U"
            };
            project.Connections.Clear();
            project.Connections.Add(new PlcConnectionSettings
            {
                Name = "PLC_DEMO",
                Ip = "127.0.0.1",
                Port = 2050,
                Series = PlcSeries.Fx5u,
                Frame = FrameType.Binary,
                Enabled = false
            });
            project.Connection = project.Connections[0];

            project.Tags.Add(new PlcTag("StartSignal", "M0", DataType.Bool) { PlcName = "PLC_DEMO", Category = "DIO" });
            project.Tags.Add(new PlcTag("ReadySignal", "M1", DataType.Bool) { PlcName = "PLC_DEMO", Category = "DIO" });
            project.Tags.Add(new PlcTag("MotorSpeed", "D100", DataType.Int16) { PlcName = "PLC_DEMO", Category = "Process" });
            project.Tags.Add(new PlcTag("MotorTemp", "D110", DataType.Real) { PlcName = "PLC_DEMO", Category = "Process" });
            project.Tags.Add(new PlcTag("PartCount", "D120", DataType.Int32) { PlcName = "PLC_DEMO", Category = "Production" });

            project.ScenarioRules.Add(new ScenarioRule
            {
                Name = "StartEcho",
                TriggerPlcName = "PLC_DEMO",
                TriggerAddress = "StartSignal",
                TriggerType = DataType.Bool,
                TriggerMode = ScenarioTriggerMode.On,
                ActionPlcName = "PLC_DEMO",
                ActionAddress = "ReadySignal",
                ActionType = DataType.Bool,
                ActionValue = "ON",
                DelayMs = 100
            });

            project.AlarmRules.Add(new AlarmRule
            {
                Name = "MotorTempHigh",
                PlcName = "PLC_DEMO",
                TagName = "MotorTemp",
                Address = "D110",
                Type = DataType.Real,
                Condition = AlarmConditionMode.GreaterOrEqual,
                ThresholdValue = "72",
                Severity = AlarmSeverity.Warning,
                Message = "Motor temperature high"
            });
            project.AlarmRules.Add(new AlarmRule
            {
                Name = "MotorTempCritical",
                PlcName = "PLC_DEMO",
                TagName = "MotorTemp",
                Address = "D110",
                Type = DataType.Real,
                Condition = AlarmConditionMode.GreaterOrEqual,
                ThresholdValue = "82",
                Severity = AlarmSeverity.Critical,
                Message = "Motor temperature critical"
            });

            return project;
        }
    }
}
