using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class AlarmCenterTests
{
    [TestMethod]
    public void Evaluate_RaisesAndClearsBoolAlarm()
    {
        var center = new AlarmCenter();
        center.SetRules(new[]
        {
            new AlarmRule
            {
                Name = "DoorOpen",
                PlcName = "PLC_A",
                TagName = "Door",
                Address = "M0",
                Type = DataType.Bool,
                Condition = AlarmConditionMode.On,
                Severity = AlarmSeverity.Warning
            }
        });

        var tag = new PlcTag("Door", "M0", DataType.Bool) { PlcName = "PLC_A", Ok = true, Value = true };
        var raised = center.Evaluate(tag);

        Assert.HasCount(1, raised);
        Assert.AreEqual(AlarmEventState.Active, raised[0].State);
        Assert.HasCount(1, center.ActiveSnapshot());

        tag.Value = false;
        var cleared = center.Evaluate(tag);

        Assert.HasCount(1, cleared);
        Assert.AreEqual(AlarmEventState.Cleared, cleared[0].State);
        Assert.HasCount(0, center.ActiveSnapshot());
        Assert.HasCount(1, center.HistorySnapshot());
    }

    [TestMethod]
    public void Acknowledge_MarksActiveAlarmWithOperator()
    {
        var center = new AlarmCenter();
        center.SetRules(new[]
        {
            new AlarmRule
            {
                Name = "PressureHigh",
                PlcName = "PLC1",
                Address = "D10",
                Type = DataType.Int16,
                Condition = AlarmConditionMode.GreaterThan,
                ThresholdValue = "100",
                Severity = AlarmSeverity.Critical
            }
        });

        var tag = new PlcTag("Pressure", "D10", DataType.Int16) { PlcName = "PLC1", Ok = true, Value = 120 };
        var alarm = center.Evaluate(tag)[0];

        var acked = center.Acknowledge(alarm.Id, "qa");

        Assert.IsNotNull(acked);
        Assert.IsTrue(acked.Acknowledged);
        Assert.AreEqual("qa", acked.AckUser);
        Assert.AreEqual(AlarmEventState.Acknowledged, center.ActiveSnapshot()[0].State);
    }
}
