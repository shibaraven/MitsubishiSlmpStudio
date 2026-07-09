using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class ScenarioValidatorTests
{
    [TestMethod]
    public void ValidateRules_ResolvesTagNamesAndAcceptsWritableActionTag()
    {
        var tags = new[]
        {
            new PlcTag("StartSignal", "X0", DataType.Bool) { PlcName = "PLC_A", Writable = false },
            new PlcTag("ReplySignal", "Y0", DataType.Bool) { PlcName = "PLC_B", Writable = true },
        };
        var rule = new ScenarioRule
        {
            Name = "Echo",
            TriggerPlcName = "PLC_A",
            TriggerAddress = "StartSignal",
            TriggerType = DataType.Bool,
            TriggerMode = ScenarioTriggerMode.On,
            ActionPlcName = "PLC_B",
            ActionAddress = "ReplySignal",
            ActionType = DataType.Bool,
            ActionValue = "ON"
        };

        var resolved = TagResolver.ResolveRule(rule, tags);
        var result = ScenarioValidator.ValidateRules(new[] { rule }, tags, PlcProfileCatalog.Get(PlcSeries.Fx5u));

        Assert.AreEqual("X0", resolved.TriggerAddress);
        Assert.AreEqual("PLC_A", resolved.TriggerPlcName);
        Assert.AreEqual("Y0", resolved.ActionAddress);
        Assert.AreEqual("PLC_B", resolved.ActionPlcName);
        Assert.IsTrue(result.IsValid);
    }

    [TestMethod]
    public void ResolveRule_UsesPlcNameWhenTagNamesRepeat()
    {
        var tags = new[]
        {
            new PlcTag("Ready", "M0", DataType.Bool) { PlcName = "PLC_A" },
            new PlcTag("Ready", "M100", DataType.Bool) { PlcName = "PLC_B" },
            new PlcTag("Reply", "Y0", DataType.Bool) { PlcName = "PLC_B", Writable = true },
        };
        var rule = new ScenarioRule
        {
            Name = "Cross",
            TriggerPlcName = "PLC_B",
            TriggerAddress = "Ready",
            ActionPlcName = "PLC_B",
            ActionAddress = "Reply",
            ActionValue = "ON"
        };

        var resolved = TagResolver.ResolveRule(rule, tags);

        Assert.AreEqual("M100", resolved.TriggerAddress);
        Assert.AreEqual("Y0", resolved.ActionAddress);
    }

    [TestMethod]
    public void ValidateRules_RejectsReadonlyActionTagAndBadValues()
    {
        var tags = new[]
        {
            new PlcTag("StartSignal", "X0", DataType.Bool) { Writable = false },
            new PlcTag("InputOnly", "X1", DataType.Bool) { Writable = false },
        };
        var rule = new ScenarioRule
        {
            Name = "Bad",
            TriggerAddress = "StartSignal",
            TriggerType = DataType.Bool,
            TriggerMode = ScenarioTriggerMode.On,
            ActionAddress = "InputOnly",
            ActionType = DataType.Bool,
            ActionValue = "maybe"
        };

        var result = ScenarioValidator.ValidateRule(rule, tags, PlcProfileCatalog.Get(PlcSeries.Fx5u));

        Assert.IsFalse(result.IsValid);
        Assert.IsTrue(result.Issues.Any(i => i.Message.Contains("未開啟可寫入")));
        Assert.IsTrue(result.Issues.Any(i => i.Message.Contains("格式不符合")));
    }
}
