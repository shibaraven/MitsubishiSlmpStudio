using System;
using System.IO;
using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class ScenarioStoreTests
{
    [TestMethod]
    public void SaveAndLoad_RoundTripsScenarioRules()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "scenario.json");

        try
        {
            var rules = new[]
            {
                new ScenarioRule
                {
                    Name = "Reply",
                    Enabled = true,
                    TriggerAddress = "D100.0",
                    TriggerType = DataType.Bool,
                    TriggerMode = ScenarioTriggerMode.On,
                    TriggerValue = "ON",
                    ActionAddress = "D101",
                    ActionType = DataType.Bool,
                    ActionValue = "ON",
                    DelayMs = 250
                }
            };

            ScenarioStore.Save(path, rules);
            var loaded = ScenarioStore.Load(path);

            Assert.HasCount(1, loaded);
            Assert.AreEqual("Reply", loaded[0].Name);
            Assert.AreEqual("D100.0", loaded[0].TriggerAddress);
            Assert.AreEqual(ScenarioTriggerMode.On, loaded[0].TriggerMode);
            Assert.AreEqual("D101", loaded[0].ActionAddress);
            Assert.AreEqual(250, loaded[0].DelayMs);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    public void SaveAndLoad_RoundTripsAdvancedScenarioNodes()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "advanced-scenario.json");

        try
        {
            var rule = new ScenarioRule
            {
                Name = "Advanced",
                TriggerPlcName = "PLC_A",
                TriggerAddress = "M0",
                TriggerType = DataType.Bool,
                TriggerMode = ScenarioTriggerMode.On,
                LogicOperator = ScenarioLogicOperator.Or,
                EdgeMode = ScenarioEdgeMode.Rising,
                WaitTimeoutMs = 5000,
                ExecutionTimeoutMs = 8000,
                RetryCount = 2,
                RetryDelayMs = 250,
                RaiseAlarmOnError = true,
                ErrorAlarmMessage = "advanced failed"
            };
            rule.Conditions.Add(new ScenarioCondition
            {
                PlcName = "PLC_B",
                Address = "D100",
                Type = DataType.Int16,
                Mode = ScenarioTriggerMode.Equals,
                Value = "7"
            });
            rule.WaitCondition = new ScenarioCondition
            {
                PlcName = "PLC_C",
                Address = "X10",
                Type = DataType.Bool,
                Mode = ScenarioTriggerMode.On,
                Value = "ON"
            };
            rule.Actions.Add(new ScenarioActionStep
            {
                PlcName = "PLC_A",
                Address = "Y0",
                Type = DataType.Bool,
                Value = "ON",
                Kind = ScenarioActionKind.Pulse,
                PulseWidthMs = 300,
                PulseOffValue = "OFF"
            });
            rule.Actions.Add(new ScenarioActionStep
            {
                PlcName = "PLC_B",
                Address = "D200",
                Type = DataType.Int16,
                Value = "12",
                Kind = ScenarioActionKind.Write
            });
            rule.Actions.Add(new ScenarioActionStep
            {
                Kind = ScenarioActionKind.Calculate,
                Address = "total",
                Value = "$count + 1"
            });
            rule.Actions.Add(new ScenarioActionStep
            {
                Kind = ScenarioActionKind.HttpRequest,
                Address = "http://localhost:8080/api/event",
                Value = "{\"ok\":true}",
                Options = "POST"
            });
            rule.Actions.Add(new ScenarioActionStep
            {
                Kind = ScenarioActionKind.MqttPublish,
                Address = "slmp/test",
                Value = "hello"
            });

            ScenarioStore.Save(path, new[] { rule });
            var loaded = ScenarioStore.Load(path);

            Assert.HasCount(1, loaded);
            Assert.AreEqual(ScenarioLogicOperator.Or, loaded[0].LogicOperator);
            Assert.AreEqual(ScenarioEdgeMode.Rising, loaded[0].EdgeMode);
            Assert.AreEqual(5000, loaded[0].WaitTimeoutMs);
            Assert.AreEqual(8000, loaded[0].ExecutionTimeoutMs);
            Assert.AreEqual(2, loaded[0].RetryCount);
            Assert.AreEqual(250, loaded[0].RetryDelayMs);
            Assert.IsTrue(loaded[0].RaiseAlarmOnError);
            Assert.AreEqual("advanced failed", loaded[0].ErrorAlarmMessage);
            Assert.HasCount(1, loaded[0].Conditions);
            Assert.AreEqual("PLC_B", loaded[0].Conditions[0].PlcName);
            Assert.AreEqual("7", loaded[0].Conditions[0].Value);
            Assert.IsNotNull(loaded[0].WaitCondition);
            Assert.AreEqual("PLC_C", loaded[0].WaitCondition.PlcName);
            Assert.HasCount(5, loaded[0].Actions);
            Assert.AreEqual(ScenarioActionKind.Pulse, loaded[0].Actions[0].Kind);
            Assert.AreEqual(300, loaded[0].Actions[0].PulseWidthMs);
            Assert.AreEqual("D200", loaded[0].Actions[1].Address);
            Assert.AreEqual(ScenarioActionKind.Calculate, loaded[0].Actions[2].Kind);
            Assert.AreEqual(ScenarioActionKind.HttpRequest, loaded[0].Actions[3].Kind);
            Assert.AreEqual("POST", loaded[0].Actions[3].Options);
            Assert.AreEqual(ScenarioActionKind.MqttPublish, loaded[0].Actions[4].Kind);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
