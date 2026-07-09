using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MitsubishiSlmp
{
    public static class ProjectStore
    {
        public static void Save(string path, StudioProject project)
        {
            if (project == null) throw new ArgumentNullException("project");
            File.WriteAllText(path, MiniJson.Serialize(ToJson(project)), Encoding.UTF8);
        }

        public static StudioProject Load(string path)
        {
            object root = MiniJson.Parse(File.ReadAllText(path, Encoding.UTF8));
            var o = root as Dictionary<string, object>;
            if (o == null) throw new FormatException("專案檔格式錯誤");

            var project = new StudioProject();
            project.FormatVersion = SafeInt(Get(o, "FormatVersion"), 1);
            project.ProjectName = Get(o, "ProjectName", project.ProjectName);
            project.ProfileId = Get(o, "ProfileId", project.ProfileId);

            var mysql = GetObject(o, "MySql");
            if (mysql != null)
            {
                project.MySql.Host = Get(mysql, "Host", project.MySql.Host);
                project.MySql.Port = SafeInt(Get(mysql, "Port"), project.MySql.Port);
                project.MySql.User = Get(mysql, "User", project.MySql.User);
                project.MySql.Password = Get(mysql, "Password", project.MySql.Password);
                project.MySql.Database = Get(mysql, "Database", project.MySql.Database);
                project.MySql.Enabled = SafeBool(Get(mysql, "Enabled"), false);
            }

            var security = GetObject(o, "Security");
            if (security != null)
            {
                project.Security.Enabled = SafeBool(Get(security, "Enabled"), false);
                var users = GetArray(security, "Users");
                foreach (var item in users)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    project.Security.Users.Add(new UserAccount
                    {
                        UserName = Get(d, "UserName"),
                        DisplayName = Get(d, "DisplayName"),
                        Role = Get(d, "Role", "Viewer"),
                        ApiToken = Get(d, "ApiToken"),
                        Enabled = SafeBool(Get(d, "Enabled"), true)
                    });
                }
            }

            var gateways = GetObject(o, "Gateways");
            if (gateways != null)
            {
                var mqtt = GetObject(gateways, "MqttSparkplug");
                if (mqtt != null)
                {
                    project.Gateways.MqttSparkplug.Enabled = SafeBool(Get(mqtt, "Enabled"), false);
                    project.Gateways.MqttSparkplug.Host = Get(mqtt, "Host", project.Gateways.MqttSparkplug.Host);
                    project.Gateways.MqttSparkplug.Port = SafeInt(Get(mqtt, "Port"), project.Gateways.MqttSparkplug.Port);
                    project.Gateways.MqttSparkplug.ClientId = Get(mqtt, "ClientId", project.Gateways.MqttSparkplug.ClientId);
                    project.Gateways.MqttSparkplug.GroupId = Get(mqtt, "GroupId", project.Gateways.MqttSparkplug.GroupId);
                    project.Gateways.MqttSparkplug.EdgeNodeId = Get(mqtt, "EdgeNodeId", project.Gateways.MqttSparkplug.EdgeNodeId);
                    project.Gateways.MqttSparkplug.DeviceId = Get(mqtt, "DeviceId", project.Gateways.MqttSparkplug.DeviceId);
                    project.Gateways.MqttSparkplug.UserName = Get(mqtt, "UserName", project.Gateways.MqttSparkplug.UserName);
                    project.Gateways.MqttSparkplug.Password = Get(mqtt, "Password", project.Gateways.MqttSparkplug.Password);
                    project.Gateways.MqttSparkplug.AcceptCommands = SafeBool(Get(mqtt, "AcceptCommands"), project.Gateways.MqttSparkplug.AcceptCommands);
                    project.Gateways.MqttSparkplug.PublishIntervalMs = SafeInt(Get(mqtt, "PublishIntervalMs"), project.Gateways.MqttSparkplug.PublishIntervalMs);
                }

                var opcua = GetObject(gateways, "OpcUa");
                if (opcua != null)
                {
                    project.Gateways.OpcUa.Enabled = SafeBool(Get(opcua, "Enabled"), false);
                    project.Gateways.OpcUa.EndpointUrl = Get(opcua, "EndpointUrl", project.Gateways.OpcUa.EndpointUrl);
                    project.Gateways.OpcUa.NamespaceUri = Get(opcua, "NamespaceUri", project.Gateways.OpcUa.NamespaceUri);
                }
            }

            var storeForward = GetObject(o, "StoreForward");
            if (storeForward != null)
            {
                project.StoreForward.Enabled = SafeBool(Get(storeForward, "Enabled"), true);
                project.StoreForward.Directory = Get(storeForward, "Directory", project.StoreForward.Directory);
                project.StoreForward.RetryIntervalMs = SafeInt(Get(storeForward, "RetryIntervalMs"), project.StoreForward.RetryIntervalMs);
                project.StoreForward.MaxDrainBatch = SafeInt(Get(storeForward, "MaxDrainBatch"), project.StoreForward.MaxDrainBatch);
            }

            var conn = GetObject(o, "Connection");
            if (conn != null)
            {
                project.Connection.Name = Get(conn, "Name", "PLC1");
                project.Connection.Ip = Get(conn, "Ip", project.Connection.Ip);
                project.Connection.Port = SafeInt(Get(conn, "Port"), project.Connection.Port);
                project.Connection.Series = ParseSeries(Get(conn, "Series"), project.Connection.Series);
                project.Connection.Frame = ParseFrame(Get(conn, "Frame"), project.Connection.Frame);
                project.Connection.UsePingBeforeConnect = SafeBool(Get(conn, "UsePingBeforeConnect"), false);
                project.Connection.Enabled = SafeBool(Get(conn, "Enabled"), true);
            }

            var conns = GetArray(o, "Connections");
            foreach (var item in conns)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                project.Connections.Add(new PlcConnectionSettings
                {
                    Name = NormPlc(Get(d, "Name", "PLC" + (project.Connections.Count + 1))),
                    Ip = Get(d, "Ip", "192.168.1.4"),
                    Port = SafeInt(Get(d, "Port"), 2050),
                    Series = ParseSeries(Get(d, "Series"), PlcSeries.Fx5u),
                    Frame = ParseFrame(Get(d, "Frame"), FrameType.Binary),
                    UsePingBeforeConnect = SafeBool(Get(d, "UsePingBeforeConnect"), false),
                    Enabled = SafeBool(Get(d, "Enabled"), true)
                });
            }
            if (project.Connections.Count == 0)
                project.Connections.Add(CloneConnection(project.Connection));
            project.Connection = CloneConnection(project.Connections[0]);

            var tags = GetArray(o, "Tags");
            foreach (var item in tags)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                project.Tags.Add(new PlcTag
                {
                    Name = Get(d, "Name"),
                    PlcName = NormPlc(Get(d, "PlcName")),
                    Address = Get(d, "Address"),
                    Type = ParseType(Get(d, "Type")),
                    StringWords = SafeInt(Get(d, "StringWords"), 8),
                    Category = Get(d, "Category", "DIO"),
                    Description = Get(d, "Description"),
                    Writable = SafeBool(Get(d, "Writable"), true)
                });
            }

            var rules = GetArray(o, "ScenarioRules");
            foreach (var item in rules)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                var rule = new ScenarioRule
                {
                    Name = Get(d, "Name"),
                    Enabled = SafeBool(Get(d, "Enabled"), true),
                    TriggerPlcName = NormPlc(Get(d, "TriggerPlcName")),
                    TriggerAddress = Get(d, "TriggerAddress"),
                    TriggerType = ParseType(Get(d, "TriggerType")),
                    TriggerMode = ParseMode(Get(d, "TriggerMode")),
                    TriggerValue = Get(d, "TriggerValue"),
                    TriggerStringWords = SafeInt(Get(d, "TriggerStringWords"), 8),
                    ActionPlcName = NormPlc(Get(d, "ActionPlcName")),
                    ActionAddress = Get(d, "ActionAddress"),
                    ActionType = ParseType(Get(d, "ActionType")),
                    ActionValue = Get(d, "ActionValue"),
                    ActionStringWords = SafeInt(Get(d, "ActionStringWords"), 8),
                    DelayMs = SafeInt(Get(d, "DelayMs"), 0),
                    LogicOperator = ParseLogic(Get(d, "LogicOperator")),
                    EdgeMode = ParseEdge(Get(d, "EdgeMode")),
                    WaitTimeoutMs = SafeInt(Get(d, "WaitTimeoutMs"), 0),
                    ExecutionTimeoutMs = SafeInt(Get(d, "ExecutionTimeoutMs"), 0),
                    RetryCount = SafeInt(Get(d, "RetryCount"), 0),
                    RetryDelayMs = SafeInt(Get(d, "RetryDelayMs"), 500),
                    RaiseAlarmOnError = SafeBool(Get(d, "RaiseAlarmOnError"), false),
                    ErrorAlarmMessage = Get(d, "ErrorAlarmMessage")
                };
                var wait = GetObject(d, "WaitCondition");
                if (wait != null) rule.WaitCondition = ParseScenarioCondition(wait);
                foreach (var conditionItem in GetArray(d, "Conditions"))
                {
                    var condition = conditionItem as Dictionary<string, object>;
                    if (condition != null) rule.Conditions.Add(ParseScenarioCondition(condition));
                }
                foreach (var actionItem in GetArray(d, "Actions"))
                {
                    var action = actionItem as Dictionary<string, object>;
                    if (action != null) rule.Actions.Add(ParseScenarioAction(action));
                }
                project.ScenarioRules.Add(rule);
            }

            var alarmRules = GetArray(o, "AlarmRules");
            foreach (var item in alarmRules)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                project.AlarmRules.Add(new AlarmRule
                {
                    Name = Get(d, "Name"),
                    Enabled = SafeBool(Get(d, "Enabled"), true),
                    PlcName = NormPlc(Get(d, "PlcName")),
                    TagName = Get(d, "TagName"),
                    Address = Get(d, "Address"),
                    Type = ParseType(Get(d, "Type")),
                    StringWords = SafeInt(Get(d, "StringWords"), 8),
                    Condition = ParseAlarmCondition(Get(d, "Condition")),
                    ThresholdValue = Get(d, "ThresholdValue"),
                    Severity = ParseAlarmSeverity(Get(d, "Severity")),
                    Message = Get(d, "Message"),
                    RequireAck = SafeBool(Get(d, "RequireAck"), true)
                });
            }

            var manual = GetArray(o, "ManualPoints");
            foreach (var item in manual)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                project.ManualPoints.Add(new ManualPoint
                {
                    PlcName = NormPlc(Get(d, "PlcName")),
                    Device = Get(d, "Device", "D"),
                    Number = Get(d, "Number", "0"),
                    Bit = Get(d, "Bit"),
                    Type = ParseType(Get(d, "Type")),
                    Value = Get(d, "Value")
                });
            }

            var ioBlocks = GetArray(o, "IoListBlocks");
            foreach (var item in ioBlocks)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                project.IoListBlocks.Add(new IoListBlockSetting
                {
                    Enabled = SafeBool(Get(d, "Enabled"), true),
                    PlcName = NormPlc(Get(d, "PlcName")),
                    Device = Get(d, "Device", "X"),
                    Start = Get(d, "Start", "0"),
                    Count = Math.Max(1, SafeInt(Get(d, "Count"), 32)),
                    Title = Get(d, "Title")
                });
            }

            return project;
        }

        private static Dictionary<string, object> ToJson(StudioProject project)
        {
            var root = new Dictionary<string, object>();
            root["FormatVersion"] = project.FormatVersion;
            root["ProjectName"] = project.ProjectName;
            root["ProfileId"] = project.ProfileId;

            var settings = project.MySql ?? new MySqlSettings();
            var mysql = new Dictionary<string, object>();
            mysql["Host"] = settings.Host;
            mysql["Port"] = settings.Port;
            mysql["User"] = settings.User;
            mysql["Password"] = settings.Password;
            mysql["Database"] = settings.Database;
            mysql["Enabled"] = settings.Enabled;
            root["MySql"] = mysql;

            var security = new Dictionary<string, object>();
            var sec = project.Security ?? new SecuritySettings();
            security["Enabled"] = sec.Enabled;
            var users = new List<object>();
            foreach (var user in sec.Users)
            {
                var d = new Dictionary<string, object>();
                d["UserName"] = user.UserName;
                d["DisplayName"] = user.DisplayName;
                d["Role"] = user.Role;
                d["ApiToken"] = user.ApiToken;
                d["Enabled"] = user.Enabled;
                users.Add(d);
            }
            security["Users"] = users;
            root["Security"] = security;

            var gateways = new Dictionary<string, object>();
            var gw = project.Gateways ?? new GatewaySettings();
            var mqttSettings = gw.MqttSparkplug ?? new MqttSparkplugSettings();
            var mqtt = new Dictionary<string, object>();
            mqtt["Enabled"] = mqttSettings.Enabled;
            mqtt["Host"] = mqttSettings.Host;
            mqtt["Port"] = mqttSettings.Port;
            mqtt["ClientId"] = mqttSettings.ClientId;
            mqtt["GroupId"] = mqttSettings.GroupId;
            mqtt["EdgeNodeId"] = mqttSettings.EdgeNodeId;
            mqtt["DeviceId"] = mqttSettings.DeviceId;
            mqtt["UserName"] = mqttSettings.UserName;
            mqtt["Password"] = mqttSettings.Password;
            mqtt["AcceptCommands"] = mqttSettings.AcceptCommands;
            mqtt["PublishIntervalMs"] = mqttSettings.PublishIntervalMs;
            gateways["MqttSparkplug"] = mqtt;

            var opcUaSettings = gw.OpcUa ?? new OpcUaGatewaySettings();
            var opcUa = new Dictionary<string, object>();
            opcUa["Enabled"] = opcUaSettings.Enabled;
            opcUa["EndpointUrl"] = opcUaSettings.EndpointUrl;
            opcUa["NamespaceUri"] = opcUaSettings.NamespaceUri;
            gateways["OpcUa"] = opcUa;
            root["Gateways"] = gateways;

            var sfSettings = project.StoreForward ?? new StoreForwardSettings();
            var storeForward = new Dictionary<string, object>();
            storeForward["Enabled"] = sfSettings.Enabled;
            storeForward["Directory"] = sfSettings.Directory;
            storeForward["RetryIntervalMs"] = sfSettings.RetryIntervalMs;
            storeForward["MaxDrainBatch"] = sfSettings.MaxDrainBatch;
            root["StoreForward"] = storeForward;

            var conn = new Dictionary<string, object>();
            var legacy = project.Connections.Count > 0 ? project.Connections[0] : project.Connection;
            conn["Name"] = NormPlc(legacy.Name);
            conn["Ip"] = legacy.Ip;
            conn["Port"] = legacy.Port;
            conn["Series"] = legacy.Series.ToString();
            conn["Frame"] = legacy.Frame.ToString();
            conn["UsePingBeforeConnect"] = legacy.UsePingBeforeConnect;
            conn["Enabled"] = legacy.Enabled;
            root["Connection"] = conn;

            var conns = new List<object>();
            foreach (var c in project.Connections)
            {
                var d = new Dictionary<string, object>();
                d["Name"] = NormPlc(c.Name);
                d["Ip"] = c.Ip;
                d["Port"] = c.Port;
                d["Series"] = c.Series.ToString();
                d["Frame"] = c.Frame.ToString();
                d["UsePingBeforeConnect"] = c.UsePingBeforeConnect;
                d["Enabled"] = c.Enabled;
                conns.Add(d);
            }
            if (conns.Count == 0) conns.Add(conn);
            root["Connections"] = conns;

            var tags = new List<object>();
            foreach (var t in project.Tags)
            {
                var d = new Dictionary<string, object>();
                d["PlcName"] = NormPlc(t.PlcName);
                d["Name"] = t.Name;
                d["Address"] = t.Address;
                d["Type"] = t.Type.ToString();
                d["StringWords"] = t.StringWords;
                d["Category"] = t.Category;
                d["Description"] = t.Description;
                d["Writable"] = t.Writable;
                tags.Add(d);
            }
            root["Tags"] = tags;

            var rules = new List<object>();
            foreach (var r in project.ScenarioRules)
            {
                var d = new Dictionary<string, object>();
                d["Name"] = r.Name;
                d["Enabled"] = r.Enabled;
                d["TriggerPlcName"] = NormPlc(r.TriggerPlcName);
                d["TriggerAddress"] = r.TriggerAddress;
                d["TriggerType"] = r.TriggerType.ToString();
                d["TriggerMode"] = r.TriggerMode.ToString();
                d["TriggerValue"] = r.TriggerValue;
                d["TriggerStringWords"] = r.TriggerStringWords;
                d["ActionPlcName"] = NormPlc(r.ActionPlcName);
                d["ActionAddress"] = r.ActionAddress;
                d["ActionType"] = r.ActionType.ToString();
                d["ActionValue"] = r.ActionValue;
                d["ActionStringWords"] = r.ActionStringWords;
                d["DelayMs"] = r.DelayMs;
                d["LogicOperator"] = r.LogicOperator.ToString();
                d["EdgeMode"] = r.EdgeMode.ToString();
                d["WaitTimeoutMs"] = r.WaitTimeoutMs;
                d["ExecutionTimeoutMs"] = r.ExecutionTimeoutMs;
                d["RetryCount"] = r.RetryCount;
                d["RetryDelayMs"] = r.RetryDelayMs;
                d["RaiseAlarmOnError"] = r.RaiseAlarmOnError;
                d["ErrorAlarmMessage"] = r.ErrorAlarmMessage;
                if (r.WaitCondition != null) d["WaitCondition"] = ScenarioConditionToJson(r.WaitCondition);
                var conditions = new List<object>();
                foreach (var c in r.Conditions)
                    if (c != null) conditions.Add(ScenarioConditionToJson(c));
                d["Conditions"] = conditions;
                var actions = new List<object>();
                foreach (var a in r.Actions)
                    if (a != null) actions.Add(ScenarioActionToJson(a));
                d["Actions"] = actions;
                rules.Add(d);
            }
            root["ScenarioRules"] = rules;

            var alarmRules = new List<object>();
            foreach (var r in project.AlarmRules)
            {
                var d = new Dictionary<string, object>();
                d["Name"] = r.Name;
                d["Enabled"] = r.Enabled;
                d["PlcName"] = NormPlc(r.PlcName);
                d["TagName"] = r.TagName;
                d["Address"] = r.Address;
                d["Type"] = r.Type.ToString();
                d["StringWords"] = r.StringWords;
                d["Condition"] = r.Condition.ToString();
                d["ThresholdValue"] = r.ThresholdValue;
                d["Severity"] = r.Severity.ToString();
                d["Message"] = r.Message;
                d["RequireAck"] = r.RequireAck;
                alarmRules.Add(d);
            }
            root["AlarmRules"] = alarmRules;

            var manual = new List<object>();
            foreach (var p in project.ManualPoints)
            {
                var d = new Dictionary<string, object>();
                d["PlcName"] = NormPlc(p.PlcName);
                d["Device"] = p.Device;
                d["Number"] = p.Number;
                d["Bit"] = p.Bit;
                d["Type"] = p.Type.ToString();
                d["Value"] = p.Value;
                manual.Add(d);
            }
            root["ManualPoints"] = manual;

            var ioBlocks = new List<object>();
            foreach (var b in project.IoListBlocks)
            {
                var d = new Dictionary<string, object>();
                d["Enabled"] = b.Enabled;
                d["PlcName"] = NormPlc(b.PlcName);
                d["Device"] = b.Device;
                d["Start"] = b.Start;
                d["Count"] = b.Count;
                d["Title"] = b.Title;
                ioBlocks.Add(d);
            }
            root["IoListBlocks"] = ioBlocks;
            return root;
        }

        private static Dictionary<string, object> ScenarioConditionToJson(ScenarioCondition condition)
        {
            return new Dictionary<string, object>
            {
                { "PlcName", NormPlc(condition.PlcName) },
                { "Address", condition.Address },
                { "Type", condition.Type.ToString() },
                { "Mode", condition.Mode.ToString() },
                { "Value", condition.Value },
                { "StringWords", condition.StringWords }
            };
        }

        private static Dictionary<string, object> ScenarioActionToJson(ScenarioActionStep action)
        {
            return new Dictionary<string, object>
            {
                { "Kind", action.Kind.ToString() },
                { "PlcName", NormPlc(action.PlcName) },
                { "Address", action.Address },
                { "Type", action.Type.ToString() },
                { "Value", action.Value },
                { "StringWords", action.StringWords },
                { "PulseWidthMs", action.PulseWidthMs },
                { "PulseOffValue", action.PulseOffValue },
                { "Options", action.Options }
            };
        }

        private static ScenarioCondition ParseScenarioCondition(Dictionary<string, object> d)
        {
            return new ScenarioCondition
            {
                PlcName = NormPlc(Get(d, "PlcName")),
                Address = Get(d, "Address"),
                Type = ParseType(Get(d, "Type")),
                Mode = ParseMode(Get(d, "Mode")),
                Value = Get(d, "Value"),
                StringWords = SafeInt(Get(d, "StringWords"), 8)
            };
        }

        private static ScenarioActionStep ParseScenarioAction(Dictionary<string, object> d)
        {
            return new ScenarioActionStep
            {
                Kind = ParseActionKind(Get(d, "Kind")),
                PlcName = NormPlc(Get(d, "PlcName")),
                Address = Get(d, "Address"),
                Type = ParseType(Get(d, "Type")),
                Value = Get(d, "Value"),
                StringWords = SafeInt(Get(d, "StringWords"), 8),
                PulseWidthMs = Math.Max(0, SafeInt(Get(d, "PulseWidthMs"), 300)),
                PulseOffValue = Get(d, "PulseOffValue"),
                Options = Get(d, "Options")
            };
        }

        private static Dictionary<string, object> GetObject(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        private static List<object> GetArray(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) && v is List<object> ? (List<object>)v : new List<object>();
        }

        private static string Get(Dictionary<string, object> o, string key)
        {
            return Get(o, key, "");
        }

        private static string Get(Dictionary<string, object> o, string key, string def)
        {
            object v;
            return o.TryGetValue(key, out v) && v != null ? v.ToString() : def;
        }

        private static DataType ParseType(string text)
        {
            DataType type;
            return Enum.TryParse((text ?? "").Trim(), true, out type) ? type : DataType.Int16;
        }

        private static ScenarioTriggerMode ParseMode(string text)
        {
            ScenarioTriggerMode mode;
            return Enum.TryParse((text ?? "").Trim(), true, out mode) ? mode : ScenarioTriggerMode.On;
        }

        private static ScenarioLogicOperator ParseLogic(string text)
        {
            ScenarioLogicOperator mode;
            return Enum.TryParse((text ?? "").Trim(), true, out mode) ? mode : ScenarioLogicOperator.And;
        }

        private static ScenarioEdgeMode ParseEdge(string text)
        {
            ScenarioEdgeMode mode;
            return Enum.TryParse((text ?? "").Trim(), true, out mode) ? mode : ScenarioEdgeMode.None;
        }

        private static ScenarioActionKind ParseActionKind(string text)
        {
            ScenarioActionKind kind;
            return Enum.TryParse((text ?? "").Trim(), true, out kind) ? kind : ScenarioActionKind.Write;
        }

        private static PlcSeries ParseSeries(string text, PlcSeries def)
        {
            PlcSeries series;
            return Enum.TryParse((text ?? "").Trim(), true, out series) ? series : def;
        }

        private static AlarmConditionMode ParseAlarmCondition(string text)
        {
            AlarmConditionMode mode;
            return Enum.TryParse((text ?? "").Trim(), true, out mode) ? mode : AlarmConditionMode.On;
        }

        private static AlarmSeverity ParseAlarmSeverity(string text)
        {
            AlarmSeverity severity;
            return Enum.TryParse((text ?? "").Trim(), true, out severity) ? severity : AlarmSeverity.Warning;
        }

        private static FrameType ParseFrame(string text, FrameType def)
        {
            FrameType frame;
            return Enum.TryParse((text ?? "").Trim(), true, out frame) ? frame : def;
        }

        private static int SafeInt(string text, int def)
        {
            int value;
            if (int.TryParse((text ?? "").Trim(), out value)) return value;
            double d;
            return double.TryParse((text ?? "").Trim(), out d) ? (int)d : def;
        }

        private static bool SafeBool(string text, bool def)
        {
            bool value;
            if (bool.TryParse((text ?? "").Trim(), out value)) return value;
            string v = (text ?? "").Trim();
            if (v == "1" || v.Equals("yes", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || v.Equals("no", StringComparison.OrdinalIgnoreCase) || v.Equals("off", StringComparison.OrdinalIgnoreCase)) return false;
            return def;
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }

        private static PlcConnectionSettings CloneConnection(PlcConnectionSettings source)
        {
            if (source == null) source = new PlcConnectionSettings();
            return new PlcConnectionSettings
            {
                Name = NormPlc(source.Name),
                Ip = source.Ip,
                Port = source.Port,
                Series = source.Series,
                Frame = source.Frame,
                UsePingBeforeConnect = source.UsePingBeforeConnect,
                Enabled = source.Enabled
            };
        }
    }
}
