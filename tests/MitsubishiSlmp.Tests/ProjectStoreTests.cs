using System;
using System.IO;
using MitsubishiSlmp;

namespace MitsubishiSlmp.Tests;

[TestClass]
public sealed class ProjectStoreTests
{
    [TestMethod]
    public void SaveAndLoad_RoundTripsProject()
    {
        string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "cell.slmpproj");

        try
        {
            var project = new StudioProject
            {
                ProjectName = "Cell A",
                ProfileId = "FX5U"
            };
            project.Connection.Ip = "192.168.0.10";
            project.Connection.Port = 2050;
            project.Connection.Series = PlcSeries.Fx5u;
            project.Connection.Frame = FrameType.Binary;
            project.Connections.Clear();
            project.Connections.Add(new PlcConnectionSettings
            {
                Name = "PLC_A",
                Ip = "192.168.0.10",
                Port = 2050,
                Series = PlcSeries.Fx5u,
                Frame = FrameType.Binary,
                Enabled = true
            });
            project.Connections.Add(new PlcConnectionSettings
            {
                Name = "PLC_B",
                Ip = "192.168.0.11",
                Port = 2051,
                Series = PlcSeries.QrL,
                Frame = FrameType.Ascii,
                Enabled = true
            });
            project.MySql.Database = "slmp_studio_test";
            project.MySql.Enabled = true;
            project.Security.Enabled = true;
            project.Security.Users.Add(new UserAccount
            {
                UserName = "engineer",
                DisplayName = "Engineer",
                Role = "Engineer",
                ApiToken = "eng-token",
                Enabled = true
            });
            project.Gateways.MqttSparkplug.Enabled = true;
            project.Gateways.MqttSparkplug.Host = "mqtt.local";
            project.Gateways.MqttSparkplug.Port = 1883;
            project.Gateways.MqttSparkplug.GroupId = "CELL";
            project.Gateways.MqttSparkplug.EdgeNodeId = "EDGE_A";
            project.Gateways.MqttSparkplug.AcceptCommands = true;
            project.Gateways.OpcUa.Enabled = true;
            project.Gateways.OpcUa.EndpointUrl = "opc.tcp://localhost:4840/CellA";
            project.StoreForward.Enabled = true;
            project.StoreForward.Directory = "runtime-data\\sf-cell-a";
            project.StoreForward.RetryIntervalMs = 2500;
            project.StoreForward.MaxDrainBatch = 50;
            project.Tags.Add(new PlcTag("StartSignal", "X0", DataType.Bool)
            {
                PlcName = "PLC_A",
                Category = "DIO",
                Writable = false,
                Description = "Start input"
            });
            project.Tags.Add(new PlcTag("CylinderOut", "Y0", DataType.Bool)
            {
                PlcName = "PLC_B",
                Category = "DIO",
                Writable = true
            });
            var scenario = new ScenarioRule
            {
                Name = "EchoStart",
                TriggerPlcName = "PLC_A",
                TriggerAddress = "StartSignal",
                TriggerType = DataType.Bool,
                TriggerMode = ScenarioTriggerMode.On,
                ActionPlcName = "PLC_B",
                ActionAddress = "CylinderOut",
                ActionType = DataType.Bool,
                ActionValue = "ON"
            };
            scenario.LogicOperator = ScenarioLogicOperator.And;
            scenario.EdgeMode = ScenarioEdgeMode.Rising;
            scenario.ExecutionTimeoutMs = 9000;
            scenario.RetryCount = 2;
            scenario.RetryDelayMs = 300;
            scenario.RaiseAlarmOnError = true;
            scenario.ErrorAlarmMessage = "EchoStart failed";
            scenario.Conditions.Add(new ScenarioCondition
            {
                PlcName = "PLC_A",
                Address = "D10",
                Type = DataType.Int16,
                Mode = ScenarioTriggerMode.Equals,
                Value = "1"
            });
            scenario.WaitCondition = new ScenarioCondition
            {
                PlcName = "PLC_B",
                Address = "X10",
                Type = DataType.Bool,
                Mode = ScenarioTriggerMode.On,
                Value = "ON"
            };
            scenario.WaitTimeoutMs = 4000;
            scenario.Actions.Add(new ScenarioActionStep
            {
                PlcName = "PLC_B",
                Address = "CylinderOut",
                Type = DataType.Bool,
                Value = "ON",
                Kind = ScenarioActionKind.Pulse,
                PulseWidthMs = 250,
                PulseOffValue = "OFF"
            });
            scenario.Actions.Add(new ScenarioActionStep
            {
                Kind = ScenarioActionKind.HttpRequest,
                Address = "http://localhost:8080/api/cell",
                Value = "{\"cell\":\"A\"}",
                Options = "POST"
            });
            project.ScenarioRules.Add(scenario);
            project.AlarmRules.Add(new AlarmRule
            {
                Name = "MotorOverTemp",
                PlcName = "PLC_B",
                TagName = "MotorTemp",
                Address = "D200",
                Type = DataType.Int16,
                Condition = AlarmConditionMode.GreaterOrEqual,
                ThresholdValue = "80",
                Severity = AlarmSeverity.Critical,
                Message = "Motor temperature high",
                RequireAck = true
            });
            project.ManualPoints.Add(new ManualPoint
            {
                PlcName = "PLC_B",
                Device = "D",
                Number = "100",
                Bit = "0",
                Type = DataType.Bool,
                Value = "ON"
            });
            project.IoListBlocks.Add(new IoListBlockSetting
            {
                Enabled = true,
                PlcName = "PLC_A",
                Device = "X",
                Start = "1000",
                Count = 32,
                Title = "Remote Input"
            });
            project.IoListBlocks.Add(new IoListBlockSetting
            {
                Enabled = true,
                PlcName = "PLC_B",
                Device = "W",
                Start = "20",
                Count = 16,
                Title = "Remote Register"
            });

            ProjectStore.Save(path, project);
            var loaded = ProjectStore.Load(path);

            Assert.AreEqual("Cell A", loaded.ProjectName);
            Assert.AreEqual("192.168.0.10", loaded.Connection.Ip);
            Assert.HasCount(2, loaded.Connections);
            Assert.AreEqual("PLC_B", loaded.Connections[1].Name);
            Assert.AreEqual(PlcSeries.QrL, loaded.Connections[1].Series);
            Assert.IsTrue(loaded.MySql.Enabled);
            Assert.IsTrue(loaded.Security.Enabled);
            Assert.HasCount(1, loaded.Security.Users);
            Assert.AreEqual("Engineer", loaded.Security.Users[0].Role);
            Assert.IsTrue(loaded.Gateways.MqttSparkplug.Enabled);
            Assert.AreEqual("mqtt.local", loaded.Gateways.MqttSparkplug.Host);
            Assert.AreEqual("CELL", loaded.Gateways.MqttSparkplug.GroupId);
            Assert.IsTrue(loaded.Gateways.MqttSparkplug.AcceptCommands);
            Assert.IsTrue(loaded.Gateways.OpcUa.Enabled);
            Assert.AreEqual("opc.tcp://localhost:4840/CellA", loaded.Gateways.OpcUa.EndpointUrl);
            Assert.IsTrue(loaded.StoreForward.Enabled);
            Assert.AreEqual("runtime-data\\sf-cell-a", loaded.StoreForward.Directory);
            Assert.AreEqual(2500, loaded.StoreForward.RetryIntervalMs);
            Assert.AreEqual(50, loaded.StoreForward.MaxDrainBatch);
            Assert.HasCount(2, loaded.Tags);
            Assert.AreEqual("StartSignal", loaded.Tags[0].Name);
            Assert.AreEqual("PLC_A", loaded.Tags[0].PlcName);
            Assert.IsFalse(loaded.Tags[0].Writable);
            Assert.HasCount(1, loaded.ScenarioRules);
            Assert.AreEqual("PLC_A", loaded.ScenarioRules[0].TriggerPlcName);
            Assert.AreEqual("PLC_B", loaded.ScenarioRules[0].ActionPlcName);
            Assert.AreEqual("CylinderOut", loaded.ScenarioRules[0].ActionAddress);
            Assert.AreEqual(ScenarioEdgeMode.Rising, loaded.ScenarioRules[0].EdgeMode);
            Assert.AreEqual(9000, loaded.ScenarioRules[0].ExecutionTimeoutMs);
            Assert.AreEqual(2, loaded.ScenarioRules[0].RetryCount);
            Assert.AreEqual(300, loaded.ScenarioRules[0].RetryDelayMs);
            Assert.IsTrue(loaded.ScenarioRules[0].RaiseAlarmOnError);
            Assert.AreEqual("EchoStart failed", loaded.ScenarioRules[0].ErrorAlarmMessage);
            Assert.HasCount(1, loaded.ScenarioRules[0].Conditions);
            Assert.AreEqual("D10", loaded.ScenarioRules[0].Conditions[0].Address);
            Assert.IsNotNull(loaded.ScenarioRules[0].WaitCondition);
            Assert.AreEqual(4000, loaded.ScenarioRules[0].WaitTimeoutMs);
            Assert.HasCount(2, loaded.ScenarioRules[0].Actions);
            Assert.AreEqual(ScenarioActionKind.Pulse, loaded.ScenarioRules[0].Actions[0].Kind);
            Assert.AreEqual(ScenarioActionKind.HttpRequest, loaded.ScenarioRules[0].Actions[1].Kind);
            Assert.HasCount(1, loaded.AlarmRules);
            Assert.AreEqual("MotorOverTemp", loaded.AlarmRules[0].Name);
            Assert.AreEqual("PLC_B", loaded.AlarmRules[0].PlcName);
            Assert.AreEqual(AlarmConditionMode.GreaterOrEqual, loaded.AlarmRules[0].Condition);
            Assert.AreEqual(AlarmSeverity.Critical, loaded.AlarmRules[0].Severity);
            Assert.HasCount(1, loaded.ManualPoints);
            Assert.AreEqual("PLC_B", loaded.ManualPoints[0].PlcName);
            Assert.AreEqual("100", loaded.ManualPoints[0].Number);
            Assert.HasCount(2, loaded.IoListBlocks);
            Assert.AreEqual("PLC_A", loaded.IoListBlocks[0].PlcName);
            Assert.AreEqual("X", loaded.IoListBlocks[0].Device);
            Assert.AreEqual("1000", loaded.IoListBlocks[0].Start);
            Assert.AreEqual(32, loaded.IoListBlocks[0].Count);
            Assert.AreEqual("Remote Register", loaded.IoListBlocks[1].Title);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
