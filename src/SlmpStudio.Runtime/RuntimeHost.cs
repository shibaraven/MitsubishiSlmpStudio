using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using MitsubishiSlmp;

namespace SlmpStudio.Runtime
{
    internal sealed class RuntimeHost : IDisposable
    {
        private readonly RuntimeOptions _options;
        private readonly object _stateLock = new object();
        private readonly Dictionary<string, SlmpClient> _clients = new Dictionary<string, SlmpClient>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PollingMonitor> _monitors = new Dictionary<string, PollingMonitor>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PlcTag> _tagState = new Dictionary<string, PlcTag>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PlcRuntimeStatus> _plcStatus = new Dictionary<string, PlcRuntimeStatus>(StringComparer.OrdinalIgnoreCase);
        private readonly List<RuntimeLogEntry> _audit = new List<RuntimeLogEntry>();
        private readonly List<RuntimeScenarioRun> _scenarioRuns = new List<RuntimeScenarioRun>();
        private readonly List<RuntimeScenarioDebugSession> _debugSessions = new List<RuntimeScenarioDebugSession>();
        private readonly List<RuntimeHistoryPoint> _tagHistory = new List<RuntimeHistoryPoint>();
        private readonly HashSet<string> _escalatedAlarmIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly AlarmCenter _alarmCenter = new AlarmCenter();
        private readonly Random _random = new Random();

        private StudioProject _project;
        private AccessControl _access;
        private ScenarioEngine _scenarioEngine;
        private RuntimeMySqlRecorder _db;
        private DashboardServer _dashboard;
        private MqttSparkplugGateway _mqttGateway;
        private OpcUaGateway _opcUaGateway;
        private StoreForwardQueue _storeForward;
        private Thread _storeForwardThread;
        private Thread _alarmEscalationThread;
        private Thread _demoThread;
        private volatile bool _running;
        private int _demoCounter;
        private DateTime _startedAt;
        private DateTime _lastBackupAt;
        private string _lastBackupPath;

        public RuntimeHost(RuntimeOptions options)
        {
            _options = options ?? new RuntimeOptions();
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _startedAt = DateTime.Now;

            _project = LoadProject();
            _access = new AccessControl(_project.Security);
            if (_project.StoreForward != null && _project.StoreForward.Enabled)
                _storeForward = new StoreForwardQueue(_project.StoreForward.Directory);
            _db = new RuntimeMySqlRecorder(_project.MySql);
            TryDb(delegate { _db.EnsureDatabaseAndSchema(); });

            SeedPlcStatuses();
            SeedTagState();

            _alarmCenter.SetRules(ResolveAlarmRules());
            _alarmCenter.AlarmChanged += AlarmCenter_AlarmChanged;

            _scenarioEngine = new ScenarioEngine(ResolveClient);
            _scenarioEngine.ExternalActionHandler = HandleScenarioExternalAction;
            _scenarioEngine.SimulationMode = _options.DemoMode;
            _scenarioEngine.SetRules(ResolveScenarioRules());
            _scenarioEngine.RuleFired += ScenarioEngine_RuleFired;
            _scenarioEngine.Error += ScenarioEngine_Error;

            _mqttGateway = new MqttSparkplugGateway(_project.Gateways.MqttSparkplug, SnapshotTags, HandleSparkplugCommand, _storeForward, Log);
            _opcUaGateway = new OpcUaGateway(_project.Gateways.OpcUa, SnapshotTags, Log);
            _mqttGateway.Start();
            _opcUaGateway.Start();
            StartStoreForwardLoop();
            StartAlarmEscalationLoop();

            _dashboard = new DashboardServer(_options.WebPrefix, GetState, _access, AcknowledgeAlarm, WriteValue, DebugScenario, SimulateScenario, RestartGateway,
                ListRecipes, ApplyRecipe, QueryHistory, BuildReportSummary, BuildSystemInfo, BuildDiagnostics, BuildMaintenanceItems, BuildDeploymentCheck, ExportBackup);
            _dashboard.Start();

            if (_options.DemoMode)
            {
                Log("Info", "Runtime started in demo mode");
                StartDemoLoop();
            }
            else
            {
                StartPlcMonitors();
                Log("Info", "Runtime started with project " + _options.ProjectPath);
            }
        }

        public void Dispose()
        {
            Stop();
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;

            if (_dashboard != null)
            {
                _dashboard.Dispose();
                _dashboard = null;
            }

            var demo = _demoThread;
            if (demo != null && demo.IsAlive)
            {
                try { demo.Join(1000); } catch { }
            }
            _demoThread = null;

            foreach (var monitor in _monitors.Values)
            {
                try { monitor.Stop(); } catch { }
            }
            _monitors.Clear();

            foreach (var client in _clients.Values)
            {
                try { client.Close(); } catch { }
            }
            _clients.Clear();

            if (_mqttGateway != null)
            {
                _mqttGateway.Dispose();
                _mqttGateway = null;
            }
            if (_opcUaGateway != null)
            {
                _opcUaGateway.Dispose();
                _opcUaGateway = null;
            }

            var sf = _storeForwardThread;
            if (sf != null && sf.IsAlive)
            {
                try { sf.Join(1200); } catch { }
            }
            _storeForwardThread = null;

            var escalation = _alarmEscalationThread;
            if (escalation != null && escalation.IsAlive)
            {
                try { escalation.Join(1200); } catch { }
            }
            _alarmEscalationThread = null;

            Log("Info", "Runtime stopped");
        }

        private StudioProject LoadProject()
        {
            if (!_options.DemoMode && !string.IsNullOrWhiteSpace(_options.ProjectPath))
            {
                string path = Path.GetFullPath(_options.ProjectPath);
                if (!File.Exists(path)) throw new FileNotFoundException("Project file not found", path);
                return ProjectStore.Load(path);
            }
            return DemoProjectFactory.Create();
        }

        private void StartPlcMonitors()
        {
            foreach (var conn in _project.Connections)
            {
                if (conn == null || !conn.Enabled) continue;
                string plcName = NormPlc(conn.Name);
                var client = new SlmpClient(conn.Ip, conn.Port, conn.Series)
                {
                    Frame = conn.Frame,
                    UsePingBeforeConnect = conn.UsePingBeforeConnect
                };
                _clients[plcName] = client;

                var monitor = new PollingMonitor(client);
                monitor.SetTags(BuildPollingTags(plcName));
                monitor.TagChanged += Monitor_TagChanged;
                monitor.ConnectionChanged += delegate(object sender, bool connected) { UpdateConnection(plcName, connected, connected ? "Connected" : "Disconnected"); };
                monitor.Error += delegate(object sender, Exception ex) { Log("Error", plcName + ": " + ex.Message); };
                _monitors[plcName] = monitor;
                monitor.Start();
            }
        }

        private void StartDemoLoop()
        {
            foreach (var plc in _plcStatus.Values.ToArray())
                UpdateConnection(plc.Name, true, "Demo");

            _demoThread = new Thread(DemoLoop);
            _demoThread.IsBackground = true;
            _demoThread.Start();
        }

        private void DemoLoop()
        {
            while (_running)
            {
                PlcTag[] tags;
                lock (_stateLock) tags = _tagState.Values.Select(CloneTag).ToArray();
                _demoCounter++;

                foreach (var tag in tags)
                {
                    tag.Ok = true;
                    tag.Error = null;
                    tag.Timestamp = DateTime.Now;
                    tag.Value = NextDemoValue(tag);
                    OnTagChanged(tag);
                }

                Thread.Sleep(750);
            }
        }

        private object NextDemoValue(PlcTag tag)
        {
            switch (tag.Type)
            {
                case DataType.Bool:
                    return ((_demoCounter / 4) % 2) == 0;
                case DataType.Int16:
                    return (short)(900 + _random.Next(0, 420));
                case DataType.UInt16:
                    return (ushort)(1000 + _random.Next(0, 600));
                case DataType.Int32:
                    return _demoCounter * 12;
                case DataType.Real:
                    double wave = Math.Sin(_demoCounter / 5.0) * 9.5;
                    double spike = (_demoCounter % 31 == 0) ? 18.0 : 0.0;
                    return (float)Math.Round(67.5 + wave + spike + _random.NextDouble() * 2.5, 2);
                case DataType.Str:
                    return "RUN";
                default:
                    return "";
            }
        }

        private void Monitor_TagChanged(object sender, TagChangedEventArgs e)
        {
            OnTagChanged(e.Tag);
        }

        private void OnTagChanged(PlcTag tag)
        {
            var copy = CloneTag(tag);
            lock (_stateLock)
            {
                _tagState[TagKey(copy)] = copy;
                PlcRuntimeStatus status;
                if (_plcStatus.TryGetValue(NormPlc(copy.PlcName), out status))
                {
                    status.LastUpdate = DateTime.Now;
                    status.TagCount = _tagState.Values.Count(t => string.Equals(NormPlc(t.PlcName), status.Name, StringComparison.OrdinalIgnoreCase));
                }
            }
            AddTagHistory(copy);

            if (_scenarioEngine != null) _scenarioEngine.Evaluate(copy);
            _alarmCenter.Evaluate(copy);
            QueueDb(StoreForwardRecord.DbTagValue(copy));
        }

        private void ScenarioEngine_RuleFired(object sender, ScenarioRuleEventArgs e)
        {
            var run = new RuntimeScenarioRun
            {
                Time = DateTime.Now,
                RuleName = e.Rule == null ? "" : e.Rule.Name,
                Message = e.Message ?? "",
                TriggerPlc = e.Rule == null ? "" : NormPlc(e.Rule.TriggerPlcName),
                ActionPlc = e.Rule == null ? "" : NormPlc(e.Rule.ActionPlcName)
            };
            lock (_stateLock)
            {
                _scenarioRuns.Add(run);
                Trim(_scenarioRuns, 100);
            }
            QueueDb(StoreForwardRecord.DbScenarioRun(e.Rule, e.Message));
            Log("Scenario", run.RuleName + ": " + run.Message);
        }

        private void ScenarioEngine_Error(object sender, Exception e)
        {
            Log("Error", e.Message);
        }

        private string HandleScenarioExternalAction(ScenarioRule rule, ScenarioActionStep action)
        {
            if (action == null) return "";
            switch (action.Kind)
            {
                case ScenarioActionKind.ApplyRecipe:
                    return ApplyRecipeFromScenario(rule, action);
                case ScenarioActionKind.DbRecord:
                    return RecordScenarioData(rule, action);
                case ScenarioActionKind.RaiseAlarm:
                    return RaiseScenarioAlarm(rule, action);
                case ScenarioActionKind.MqttPublish:
                    return PublishScenarioMqtt(action);
                case ScenarioActionKind.OpcUaWrite:
                    return WriteOpcUaMappedTag(action);
                default:
                    throw new NotSupportedException("Unsupported scenario external action: " + action.Kind);
            }
        }

        private string ApplyRecipeFromScenario(ScenarioRule rule, ScenarioActionStep action)
        {
            string recipeName = string.IsNullOrWhiteSpace(action.Address) ? action.Value : action.Address;
            var user = new RuntimeUser { UserName = "scenario", DisplayName = "Scenario Engine", Role = "Engineer", Authenticated = true };
            var result = ApplyRecipe(recipeName, user);
            if (!result.Success) throw new InvalidOperationException(result.Message);
            return "Recipe " + recipeName + " applied " + result.Steps.Count + " items";
        }

        private string RecordScenarioData(ScenarioRule rule, ScenarioActionStep action)
        {
            if (_db == null || !_db.Enabled) throw new InvalidOperationException("MySQL is not enabled");
            string key = string.IsNullOrWhiteSpace(action.Address) ? "data" : action.Address;
            string value = action.Value ?? "";
            QueueDb(StoreForwardRecord.DbScenarioData(rule == null ? "" : rule.Name, key, value));
            Log("ScenarioData", (rule == null ? "" : rule.Name) + " " + key + "=" + value);
            return "DB record " + key;
        }

        private string RaiseScenarioAlarm(ScenarioRule rule, ScenarioActionStep action)
        {
            AlarmSeverity severity;
            if (!Enum.TryParse(action.Options ?? "", true, out severity)) severity = AlarmSeverity.Critical;
            string name = string.IsNullOrWhiteSpace(action.Address) ? (rule == null ? "ScenarioAlarm" : rule.Name) : action.Address;
            string message = string.IsNullOrWhiteSpace(action.Value) ? "Scenario alarm" : action.Value;
            _alarmCenter.RaiseManual(name, message, severity, rule == null ? "" : rule.TriggerPlcName, rule == null ? "" : rule.TriggerAddress, action.Value);
            return "Alarm " + name + " " + severity;
        }

        private string PublishScenarioMqtt(ScenarioActionStep action)
        {
            var settings = _project == null || _project.Gateways == null ? null : _project.Gateways.MqttSparkplug;
            settings = settings ?? new MqttSparkplugSettings();
            if (string.IsNullOrWhiteSpace(action.Address)) throw new InvalidOperationException("MQTT topic is required");
            byte[] payload = Encoding.UTF8.GetBytes(action.Value ?? "");
            try
            {
                using (var client = new SimpleMqttClient())
                {
                    client.Connect(settings.Host, settings.Port, string.IsNullOrWhiteSpace(settings.ClientId) ? "SlmpStudioScenario" : settings.ClientId + "-scenario", settings.UserName, settings.Password, null, null);
                    client.Publish(action.Address, payload);
                }
                return "MQTT " + action.Address;
            }
            catch
            {
                if (_storeForward != null)
                {
                    _storeForward.Enqueue(StoreForwardRecord.MqttPublish(action.Address, payload, "SCENARIO"));
                    return "MQTT queued " + action.Address;
                }
                throw;
            }
        }

        private string WriteOpcUaMappedTag(ScenarioActionStep action)
        {
            string plc;
            string target;
            ParseOpcUaTarget(action.Address, out plc, out target);
            var user = new RuntimeUser { UserName = "opcua-scenario", DisplayName = "Scenario OPC UA", Role = "Gateway", Authenticated = true };
            var result = WriteValue(plc, target, action.Type, action.Value, action.StringWords <= 0 ? 8 : action.StringWords, user);
            if (!result.Success) throw new InvalidOperationException(result.Message);
            return "OPC UA mapped write " + NormPlc(plc) + "." + target;
        }

        private static void ParseOpcUaTarget(string node, out string plc, out string target)
        {
            string text = (node ?? "").Trim();
            plc = "PLC1";
            target = text;
            int s = text.IndexOf("s=", StringComparison.OrdinalIgnoreCase);
            if (s >= 0) text = text.Substring(s + 2);
            text = text.Replace("\\", "/");
            string[] parts = text.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && parts[0].Equals("SLMP", StringComparison.OrdinalIgnoreCase))
            {
                plc = parts[1];
                target = parts[2];
                return;
            }
            if (parts.Length >= 2)
            {
                plc = parts[0];
                target = parts[1];
            }
        }

        private void AlarmCenter_AlarmChanged(object sender, AlarmEventArgs e)
        {
            if (e.Event == null) return;
            QueueDb(StoreForwardRecord.DbAlarmEvent(e.Event));
            Log("Alarm", e.Event.State + " " + e.Event.Severity + " " + e.Event.RuleName + ": " + e.Event.ValueText);
        }

        private bool AcknowledgeAlarm(string id, RuntimeUser user)
        {
            user = user ?? RuntimeUser.Anonymous();
            var ack = _alarmCenter.Acknowledge(id, user.UserName);
            if (ack == null)
            {
                AuditOperation(user, "AlarmAck", id, false, "Alarm not found");
                return false;
            }
            AuditOperation(user, "AlarmAck", ack.RuleName, true, ack.Id);
            return true;
        }

        private RuntimeWriteResult WriteValue(string plcName, string addressOrTag, DataType type, string value, int stringWords, RuntimeUser user)
        {
            user = user ?? RuntimeUser.Anonymous();
            plcName = NormPlc(plcName);
            PlcTag matched;
            string address = TagResolver.ResolveAddress(addressOrTag, plcName, _project.Tags, out matched);
            if (matched != null)
            {
                plcName = NormPlc(matched.PlcName);
                type = matched.Type;
                stringWords = matched.StringWords;
            }

            if (_options.DemoMode)
            {
                var tag = matched != null
                    ? CloneTag(matched)
                    : new PlcTag(addressOrTag, address, type) { PlcName = plcName, StringWords = stringWords <= 0 ? 8 : stringWords };
                tag.Ok = true;
                tag.Value = ParseValue(type, value);
                tag.Timestamp = DateTime.Now;
                OnTagChanged(tag);
                AuditOperation(user, "Write", plcName + "." + address, true, "Demo value=" + value);
                return RuntimeWriteResult.Ok("Demo value updated");
            }

            var client = ResolveClient(plcName);
            if (client == null)
            {
                AuditOperation(user, "Write", plcName + "." + address, false, "PLC not connected");
                return RuntimeWriteResult.Fail("PLC not connected: " + plcName);
            }
            client.WriteValue(address, type, value, stringWords);
            AuditOperation(user, "Write", plcName + "." + address, true, "value=" + value);
            return RuntimeWriteResult.Ok("Write completed");
        }

        private RuntimeScenarioDebugSession DebugScenario(string ruleName, string triggerValue, RuntimeUser user)
        {
            user = user ?? RuntimeUser.Anonymous();
            var session = BuildDebugSession(ruleName, triggerValue, false);
            lock (_stateLock)
            {
                _debugSessions.Add(session);
                Trim(_debugSessions, 50);
            }
            AuditOperation(user, "ScenarioDebug", session.RuleName, session.Success, session.Message);
            return session;
        }

        private RuntimeScenarioDebugSession SimulateScenario(string ruleName, string triggerValue, RuntimeUser user)
        {
            user = user ?? RuntimeUser.Anonymous();
            var session = BuildDebugSession(ruleName, triggerValue, true);
            if (session.Success)
            {
                var rule = ResolveScenarioRules().FirstOrDefault(r => string.Equals(r.Name, session.RuleName, StringComparison.OrdinalIgnoreCase));
                if (rule != null) _scenarioEngine.Simulate(rule);
            }
            lock (_stateLock)
            {
                _debugSessions.Add(session);
                Trim(_debugSessions, 50);
            }
            AuditOperation(user, "ScenarioSimulate", session.RuleName, session.Success, session.Message);
            return session;
        }

        private RuntimeWriteResult RestartGateway(string gatewayName, RuntimeUser user)
        {
            user = user ?? RuntimeUser.Anonymous();
            gatewayName = (gatewayName ?? "").Trim();
            if (gatewayName.Equals("mqtt", StringComparison.OrdinalIgnoreCase) || gatewayName.Equals("sparkplug", StringComparison.OrdinalIgnoreCase))
            {
                if (_mqttGateway != null) _mqttGateway.Dispose();
                _mqttGateway = new MqttSparkplugGateway(_project.Gateways.MqttSparkplug, SnapshotTags, HandleSparkplugCommand, _storeForward, Log);
                _mqttGateway.Start();
                AuditOperation(user, "GatewayRestart", "MQTT Sparkplug", true, "");
                return RuntimeWriteResult.Ok("MQTT Sparkplug gateway restarted");
            }
            if (gatewayName.Equals("opcua", StringComparison.OrdinalIgnoreCase) || gatewayName.Equals("opc", StringComparison.OrdinalIgnoreCase))
            {
                if (_opcUaGateway != null) _opcUaGateway.Dispose();
                _opcUaGateway = new OpcUaGateway(_project.Gateways.OpcUa, SnapshotTags, Log);
                _opcUaGateway.Start();
                AuditOperation(user, "GatewayRestart", "OPC UA", true, "");
                return RuntimeWriteResult.Ok("OPC UA gateway restarted");
            }
            AuditOperation(user, "GatewayRestart", gatewayName, false, "Unknown gateway");
            return RuntimeWriteResult.Fail("Unknown gateway");
        }

        private string[] ListRecipes()
        {
            if (_db == null || !_db.Enabled) return new string[0];
            try { return _db.ListRecipeNames(); }
            catch (Exception ex)
            {
                AddLocalDbError("Recipe list failed: " + ex.Message);
                return new string[0];
            }
        }

        private RuntimeRecipeApplyResult ApplyRecipe(string recipeName, RuntimeUser user)
        {
            user = user ?? RuntimeUser.Anonymous();
            var result = new RuntimeRecipeApplyResult
            {
                RecipeName = recipeName ?? "",
                Success = false,
                Message = ""
            };

            if (_db == null || !_db.Enabled)
            {
                result.Message = "MySQL is not enabled";
                AuditOperation(user, "RecipeApply", recipeName, false, result.Message);
                return result;
            }

            List<RuntimeRecipeItem> items;
            try { items = _db.LoadRecipe(recipeName); }
            catch (Exception ex)
            {
                result.Message = "Load recipe failed: " + ex.Message;
                AuditOperation(user, "RecipeApply", recipeName, false, result.Message);
                return result;
            }

            if (items.Count == 0)
            {
                result.Message = "Recipe not found or empty";
                AuditOperation(user, "RecipeApply", recipeName, false, result.Message);
                QueueDb(StoreForwardRecord.DbRecipeRun(recipeName, user.UserName, false, 0, result.Message));
                return result;
            }

            bool allOk = true;
            foreach (var item in items)
            {
                string target = string.IsNullOrWhiteSpace(item.TagName) ? item.Address : item.TagName;
                var write = WriteValue(item.PlcName, target, item.Type, item.Value, item.StringWords <= 0 ? 8 : item.StringWords, user);
                result.Steps.Add(new RuntimeRecipeApplyStep
                {
                    PlcName = NormPlc(item.PlcName),
                    Target = target ?? "",
                    Type = item.Type.ToString(),
                    Value = item.Value ?? "",
                    Success = write.Success,
                    Message = write.Message
                });
                if (!write.Success) allOk = false;
            }

            result.Success = allOk;
            result.Message = allOk ? "Recipe applied: " + items.Count + " items" : "Recipe applied with errors";
            AuditOperation(user, "RecipeApply", recipeName, result.Success, result.Message);
            QueueDb(StoreForwardRecord.DbRecipeRun(recipeName, user.UserName, result.Success, items.Count, result.Message));
            return result;
        }

        private RuntimeHistoryResult QueryHistory(string plcName, string target, int minutes, int limit)
        {
            minutes = Math.Max(1, Math.Min(1440, minutes));
            limit = Math.Max(1, Math.Min(2000, limit));
            var result = new RuntimeHistoryResult
            {
                PlcName = string.IsNullOrWhiteSpace(plcName) ? "" : NormPlc(plcName),
                Target = (target ?? "").Trim(),
                Minutes = minutes
            };

            try
            {
                if (_db != null && _db.Enabled)
                {
                    var dbPoints = _db.QueryTagHistory(plcName, target, minutes, limit);
                    if (dbPoints.Count > 0)
                    {
                        result.Points.AddRange(dbPoints);
                        return result;
                    }
                }
            }
            catch (Exception ex)
            {
                AddLocalDbError("History query failed: " + ex.Message);
            }

            DateTime since = DateTime.Now.AddMinutes(-minutes);
            string plc = string.IsNullOrWhiteSpace(plcName) ? "" : NormPlc(plcName);
            string text = (target ?? "").Trim();
            lock (_stateLock)
            {
                foreach (var point in _tagHistory)
                {
                    if (point.Time < since) continue;
                    if (!string.IsNullOrWhiteSpace(plc) && !string.Equals(point.PlcName, plc, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrWhiteSpace(text)
                        && !string.Equals(point.TagName, text, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(point.Address, text, StringComparison.OrdinalIgnoreCase))
                        continue;
                    result.Points.Add(point);
                }
            }
            if (result.Points.Count > limit)
                result.Points.RemoveRange(0, result.Points.Count - limit);
            return result;
        }

        private RuntimeScenarioDebugSession BuildDebugSession(string ruleName, string triggerValue, bool simulate)
        {
            var session = new RuntimeScenarioDebugSession
            {
                Id = Guid.NewGuid().ToString("N"),
                Time = DateTime.Now,
                RuleName = ruleName ?? "",
                Mode = simulate ? "Simulate" : "Debug"
            };

            var rule = ResolveScenarioRules().FirstOrDefault(r =>
                string.IsNullOrWhiteSpace(ruleName) || string.Equals(r.Name, ruleName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (rule == null)
            {
                session.Success = false;
                session.Message = "Rule not found";
                session.Steps.Add(RuntimeScenarioDebugStep.Failure("Resolve rule", "找不到劇本: " + ruleName));
                return session;
            }

            session.RuleName = rule.Name ?? "";
            session.Steps.Add(RuntimeScenarioDebugStep.Success("Resolve rule", rule.TriggerPlcName + "." + rule.TriggerAddress + " -> " + rule.ActionPlcName + "." + rule.ActionAddress));

            var tag = FindTagState(rule.TriggerPlcName, rule.TriggerAddress, rule.TriggerType);
            if (tag == null)
            {
                tag = new PlcTag(rule.Name + ".Trigger", rule.TriggerAddress, rule.TriggerType)
                {
                    PlcName = rule.TriggerPlcName,
                    StringWords = rule.TriggerStringWords,
                    Ok = false,
                    Error = "No runtime value",
                    Timestamp = DateTime.Now
                };
            }

            if (!string.IsNullOrWhiteSpace(triggerValue))
            {
                try
                {
                    tag.Ok = true;
                    tag.Error = null;
                    tag.Value = ParseValue(rule.TriggerType, triggerValue);
                    tag.Timestamp = DateTime.Now;
                    session.Steps.Add(RuntimeScenarioDebugStep.Success("Override trigger", "使用輸入值 " + triggerValue));
                }
                catch (Exception ex)
                {
                    session.Success = false;
                    session.Message = ex.Message;
                    session.Steps.Add(RuntimeScenarioDebugStep.Failure("Override trigger", ex.Message));
                    return session;
                }
            }
            else
            {
                session.Steps.Add(tag.Ok
                    ? RuntimeScenarioDebugStep.Success("Read trigger", tag.ValueText)
                    : RuntimeScenarioDebugStep.Failure("Read trigger", tag.ValueText));
            }

            bool matched = tag.Ok && RuleMatched(rule, tag.Value);
            session.Steps.Add(matched
                ? RuntimeScenarioDebugStep.Success("Evaluate condition", rule.TriggerMode + " matched")
                : RuntimeScenarioDebugStep.Failure("Evaluate condition", rule.TriggerMode + " not matched"));

            if (rule.DelayMs > 0)
                session.Steps.Add(RuntimeScenarioDebugStep.Success("Delay", rule.DelayMs + " ms"));
            session.Steps.Add(RuntimeScenarioDebugStep.Success("Action", rule.ActionPlcName + "." + rule.ActionAddress + " = " + rule.ActionValue));
            session.Success = matched;
            session.Message = matched
                ? (simulate ? "Simulation queued" : "Condition matched")
                : "Condition not matched";
            return session;
        }

        private PlcTag FindTagState(string plcName, string address, DataType type)
        {
            string key = NormPlc(plcName) + "|" + (address ?? "").Trim().ToUpperInvariant() + "|" + type;
            lock (_stateLock)
            {
                PlcTag tag;
                return _tagState.TryGetValue(key, out tag) ? CloneTag(tag) : null;
            }
        }

        private static bool RuleMatched(ScenarioRule rule, object value)
        {
            switch (rule.TriggerMode)
            {
                case ScenarioTriggerMode.AnyChange:
                    return true;
                case ScenarioTriggerMode.On:
                    return ToBool(value);
                case ScenarioTriggerMode.Off:
                    return !ToBool(value);
                case ScenarioTriggerMode.Equals:
                    return Compare(rule.TriggerType, value, rule.TriggerValue);
                case ScenarioTriggerMode.NotEquals:
                    return !Compare(rule.TriggerType, value, rule.TriggerValue);
                default:
                    return false;
            }
        }

        private static bool Compare(DataType type, object value, string expected)
        {
            if (type == DataType.Bool) return ToBool(value) == ToBool(expected);
            if (type == DataType.Str) return string.Equals(Convert.ToString(value, CultureInfo.InvariantCulture), expected ?? "", StringComparison.Ordinal);
            return Math.Abs(Convert.ToDouble(value, CultureInfo.InvariantCulture) - Convert.ToDouble(expected, CultureInfo.InvariantCulture)) < 0.000001;
        }

        private static bool ToBool(object value)
        {
            if (value == null) return false;
            if (value is bool) return (bool)value;
            string v = Convert.ToString(value, CultureInfo.InvariantCulture).Trim();
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase) || v == "開";
        }

        private object ParseValue(DataType type, string value)
        {
            switch (type)
            {
                case DataType.Bool:
                    string v = (value ?? "").Trim();
                    return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase) || v == "開";
                case DataType.Int16:
                    return short.Parse(value, CultureInfo.InvariantCulture);
                case DataType.UInt16:
                    return ushort.Parse(value, CultureInfo.InvariantCulture);
                case DataType.Int32:
                    return int.Parse(value, CultureInfo.InvariantCulture);
                case DataType.Real:
                    return float.Parse(value, CultureInfo.InvariantCulture);
                default:
                    return value ?? "";
            }
        }

        private void SeedPlcStatuses()
        {
            foreach (var conn in _project.Connections)
            {
                if (conn == null) continue;
                string name = NormPlc(conn.Name);
                _plcStatus[name] = new PlcRuntimeStatus
                {
                    Name = name,
                    Ip = conn.Ip,
                    Port = conn.Port,
                    Enabled = conn.Enabled,
                    Connected = false,
                    Message = conn.Enabled ? "Starting" : "Disabled",
                    LastChange = DateTime.Now
                };
            }
        }

        private void SeedTagState()
        {
            var all = new List<PlcTag>();
            foreach (var conn in _project.Connections)
            {
                if (conn == null) continue;
                all.AddRange(BuildPollingTags(NormPlc(conn.Name)));
            }

            if (all.Count == 0)
                all.AddRange(_project.Tags.Select(CloneTag));

            lock (_stateLock)
            {
                foreach (var tag in all)
                {
                    tag.Ok = false;
                    tag.Error = "Waiting";
                    tag.Timestamp = DateTime.Now;
                    _tagState[TagKey(tag)] = tag;
                }
            }
        }

        private List<PlcTag> BuildPollingTags(string plcName)
        {
            plcName = NormPlc(plcName);
            var list = new List<PlcTag>();
            foreach (var tag in _project.Tags)
                if (string.Equals(NormPlc(tag.PlcName), plcName, StringComparison.OrdinalIgnoreCase))
                    AddPollingTag(list, CloneTag(tag));

            foreach (var rule in ResolveScenarioRules())
            {
                if (!string.Equals(NormPlc(rule.TriggerPlcName), plcName, StringComparison.OrdinalIgnoreCase)) continue;
                AddPollingTag(list, new PlcTag(rule.Name + ".Trigger", rule.TriggerAddress, rule.TriggerType)
                {
                    PlcName = plcName,
                    StringWords = rule.TriggerStringWords,
                    Category = "Scenario",
                    Writable = false
                });
            }

            foreach (var rule in ResolveAlarmRules())
            {
                if (!string.Equals(NormPlc(rule.PlcName), plcName, StringComparison.OrdinalIgnoreCase)) continue;
                AddPollingTag(list, new PlcTag(string.IsNullOrWhiteSpace(rule.TagName) ? rule.Name + ".Alarm" : rule.TagName, rule.Address, rule.Type)
                {
                    PlcName = plcName,
                    StringWords = rule.StringWords,
                    Category = "Alarm",
                    Writable = false
                });
            }
            return list;
        }

        private static void AddPollingTag(List<PlcTag> list, PlcTag tag)
        {
            if (tag == null || string.IsNullOrWhiteSpace(tag.Address)) return;
            string key = TagKey(tag);
            if (list.Any(t => string.Equals(TagKey(t), key, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(tag);
        }

        private ScenarioRule[] ResolveScenarioRules()
        {
            return _project.ScenarioRules
                .Where(r => r != null && r.Enabled)
                .Select(r => TagResolver.ResolveRule(r, _project.Tags))
                .Where(r => r != null)
                .ToArray();
        }

        private AlarmRule[] ResolveAlarmRules()
        {
            var rules = new List<AlarmRule>();
            foreach (var rule in _project.AlarmRules)
            {
                if (rule == null || !rule.Enabled) continue;
                var copy = rule.Clone();
                copy.PlcName = NormPlc(copy.PlcName);

                PlcTag matched = null;
                if (!string.IsNullOrWhiteSpace(copy.TagName))
                    TagResolver.ResolveAddress(copy.TagName, copy.PlcName, _project.Tags, out matched);
                if (matched == null && !string.IsNullOrWhiteSpace(copy.Address))
                    matched = _project.Tags.FirstOrDefault(t =>
                        string.Equals(NormPlc(t.PlcName), copy.PlcName, StringComparison.OrdinalIgnoreCase)
                        && string.Equals((t.Address ?? "").Trim(), copy.Address.Trim(), StringComparison.OrdinalIgnoreCase));

                if (matched != null)
                {
                    copy.PlcName = NormPlc(matched.PlcName);
                    copy.TagName = matched.Name;
                    copy.Address = matched.Address;
                    copy.Type = matched.Type;
                    copy.StringWords = matched.StringWords;
                }
                rules.Add(copy);
            }
            return rules.ToArray();
        }

        private SlmpClient ResolveClient(string plcName)
        {
            plcName = NormPlc(plcName);
            SlmpClient client;
            return _clients.TryGetValue(plcName, out client) ? client : null;
        }

        private void UpdateConnection(string plcName, bool connected, string message)
        {
            plcName = NormPlc(plcName);
            lock (_stateLock)
            {
                PlcRuntimeStatus status;
                if (!_plcStatus.TryGetValue(plcName, out status))
                {
                    status = new PlcRuntimeStatus { Name = plcName };
                    _plcStatus[plcName] = status;
                }
                status.Connected = connected;
                status.Message = message ?? "";
                status.LastChange = DateTime.Now;
            }
        }

        private Dictionary<string, object> GetState()
        {
            lock (_stateLock)
            {
                return new Dictionary<string, object>
                {
                    { "projectName", _project.ProjectName ?? "" },
                    { "mode", _options.DemoMode ? "Demo" : "Runtime" },
                    { "time", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) },
                    { "plcs", _plcStatus.Values.OrderBy(p => p.Name).Select(PlcToJson).ToList<object>() },
                    { "tags", _tagState.Values.OrderBy(t => NormPlc(t.PlcName)).ThenBy(t => t.Name).Select(TagToJson).ToList<object>() },
                    { "activeAlarms", _alarmCenter.ActiveSnapshot().Select(AlarmToJson).ToList<object>() },
                    { "alarmHistory", _alarmCenter.HistorySnapshot().Take(100).Select(AlarmToJson).ToList<object>() },
                    { "scenarioRules", ResolveScenarioRules().Select(ScenarioRuleToJson).ToList<object>() },
                    { "scenarioRuns", _scenarioRuns.OrderByDescending(r => r.Time).Take(50).Select(ScenarioRunToJson).ToList<object>() },
                    { "scenarioDebug", _debugSessions.OrderByDescending(r => r.Time).Take(20).Select(DebugSessionToJson).ToList<object>() },
                    { "gateways", GatewayStatuses().Select(GatewayToJson).ToList<object>() },
                    { "storeForward", StoreForwardToJson() },
                    { "alarmEscalations", AlarmEscalationsToJson() },
                    { "reportSummary", BuildReportSummary() },
                    { "diagnostics", BuildDiagnostics() },
                    { "maintenance", BuildMaintenanceItems() },
                    { "systemInfo", BuildSystemInfo() },
                    { "deployment", BuildDeploymentCheck() },
                    { "lastBackup", LastBackupToJson() },
                    { "security", new Dictionary<string, object> { { "enabled", _access != null && _access.Enabled } } },
                    { "audit", _audit.OrderByDescending(a => a.Time).Take(80).Select(LogToJson).ToList<object>() }
                };
            }
        }

        private PlcTag[] SnapshotTags()
        {
            lock (_stateLock) return _tagState.Values.Select(CloneTag).Where(t => t != null).ToArray();
        }

        private GatewayStatus[] GatewayStatuses()
        {
            var list = new List<GatewayStatus>();
            if (_mqttGateway != null) list.Add(_mqttGateway.Snapshot());
            if (_opcUaGateway != null) list.Add(_opcUaGateway.Snapshot());
            return list.ToArray();
        }

        private Dictionary<string, object> StoreForwardToJson()
        {
            return new Dictionary<string, object>
            {
                { "enabled", _storeForward != null },
                { "path", _storeForward == null ? "" : _storeForward.PathText },
                { "dbPending", _storeForward == null ? 0 : _storeForward.Count("db") },
                { "mqttPending", _storeForward == null ? 0 : _storeForward.Count("mqtt") },
                { "lastError", _storeForward == null ? "" : (_storeForward.LastError ?? "") }
            };
        }

        private List<object> AlarmEscalationsToJson()
        {
            var list = new List<object>();
            foreach (var alarm in _alarmCenter.ActiveSnapshot())
            {
                int age = (int)Math.Max(0, (DateTime.Now - alarm.RaisedAt).TotalSeconds);
                string level = EscalationLevel(alarm, age);
                list.Add(new Dictionary<string, object>
                {
                    { "id", alarm.Id ?? "" },
                    { "rule", alarm.RuleName ?? "" },
                    { "plc", NormPlc(alarm.PlcName) },
                    { "severity", alarm.Severity.ToString() },
                    { "ageSeconds", age },
                    { "level", level },
                    { "acknowledged", alarm.Acknowledged },
                    { "message", alarm.Message ?? "" }
                });
            }
            return list;
        }

        private Dictionary<string, object> BuildSystemInfo()
        {
            int processId = 0;
            string processName = "";
            long privateMemory = 0;
            try
            {
                using (var process = Process.GetCurrentProcess())
                {
                    processId = process.Id;
                    processName = process.ProcessName;
                    privateMemory = process.PrivateMemorySize64;
                }
            }
            catch { }

            DateTime started = _startedAt == default(DateTime) ? DateTime.Now : _startedAt;
            return new Dictionary<string, object>
            {
                { "machineName", Environment.MachineName },
                { "processId", processId },
                { "processName", processName },
                { "mode", _options.DemoMode ? "Demo" : "Runtime" },
                { "projectPath", _options.ProjectPath ?? "" },
                { "webPrefix", _options.WebPrefix ?? "" },
                { "baseDirectory", AppDomain.CurrentDomain.BaseDirectory },
                { "currentDirectory", Environment.CurrentDirectory },
                { "osVersion", Environment.OSVersion.ToString() },
                { "clrVersion", Environment.Version.ToString() },
                { "assemblyVersion", typeof(RuntimeHost).Assembly.GetName().Version.ToString() },
                { "startedAt", FormatTime(started) },
                { "uptimeSeconds", (int)Math.Max(0, (DateTime.Now - started).TotalSeconds) },
                { "privateMemoryBytes", privateMemory }
            };
        }

        private List<object> BuildDiagnostics()
        {
            var checks = new List<object>();
            DateTime now = DateTime.Now;
            int plcTotal;
            int plcEnabled;
            int plcConnected;
            int tagTotal;
            int tagGood;
            int tagBad;
            int staleTags;
            bool recentDbIssue;
            lock (_stateLock)
            {
                plcTotal = _plcStatus.Count;
                plcEnabled = _plcStatus.Values.Count(p => p.Enabled);
                plcConnected = _plcStatus.Values.Count(p => p.Enabled && p.Connected);
                tagTotal = _tagState.Count;
                tagGood = _tagState.Values.Count(t => t.Ok);
                tagBad = tagTotal - tagGood;
                int staleSeconds = _options.DemoMode ? 10 : 30;
                staleTags = _tagState.Values.Count(t => t.Timestamp != default(DateTime) && (now - t.Timestamp).TotalSeconds > staleSeconds);
                recentDbIssue = _audit.Any(a => string.Equals(a.Level, "DB", StringComparison.OrdinalIgnoreCase)
                    && (now - a.Time).TotalSeconds < 120
                    && (a.Message ?? "").IndexOf("drained", StringComparison.OrdinalIgnoreCase) < 0);
            }

            AddCheck(checks, "PLC Connections",
                plcEnabled == 0 ? "Warning" : (plcConnected == plcEnabled ? "Good" : (plcConnected > 0 ? "Warning" : "Bad")),
                plcConnected + "/" + plcEnabled + " enabled PLC connected",
                "Configured PLC: " + plcTotal);

            AddCheck(checks, "Tag Quality",
                tagTotal == 0 ? "Warning" : (tagBad > 0 ? "Bad" : (staleTags > 0 ? "Warning" : "Good")),
                tagGood + "/" + tagTotal + " tags good",
                staleTags > 0 ? staleTags + " stale tag values" : "Sampling freshness is normal");

            var alarms = _alarmCenter.ActiveSnapshot();
            int critical = alarms.Count(a => a.Severity == AlarmSeverity.Critical);
            AddCheck(checks, "Alarm Center",
                critical > 0 ? "Bad" : (alarms.Length > 0 ? "Warning" : "Good"),
                alarms.Length + " active alarms",
                critical + " critical alarms");

            bool mysqlEnabled = _db != null && _db.Enabled;
            int dbPending = _storeForward == null ? 0 : _storeForward.Count("db");
            AddCheck(checks, "MySQL Recorder",
                !mysqlEnabled ? "Info" : (recentDbIssue ? "Warning" : (dbPending > 0 ? "Warning" : "Good")),
                mysqlEnabled ? "Enabled" : "Disabled",
                dbPending + " pending DB records");

            int mqttPending = _storeForward == null ? 0 : _storeForward.Count("mqtt");
            string sfError = _storeForward == null ? "" : (_storeForward.LastError ?? "");
            AddCheck(checks, "Store Forward",
                _storeForward == null ? "Info" : (!string.IsNullOrWhiteSpace(sfError) ? "Bad" : (dbPending + mqttPending > 0 ? "Warning" : "Good")),
                _storeForward == null ? "Disabled" : (dbPending + mqttPending) + " queued records",
                sfError);

            var gateways = GatewayStatuses();
            foreach (var gateway in gateways)
            {
                if (!gateway.Enabled)
                {
                    AddCheck(checks, gateway.Name, "Info", "Disabled", gateway.Endpoint ?? "");
                    continue;
                }

                AddCheck(checks, gateway.Name,
                    gateway.Running ? "Good" : "Bad",
                    gateway.Running ? "Running" : "Stopped",
                    string.IsNullOrWhiteSpace(gateway.LastError) ? (gateway.Endpoint ?? "") : gateway.LastError);
            }

            string diskPath = _storeForward == null ? AppDomain.CurrentDomain.BaseDirectory : _storeForward.PathText;
            long freeBytes = FreeDiskBytes(diskPath);
            AddCheck(checks, "Disk Space",
                freeBytes <= 0 ? "Info" : (freeBytes < 256L * 1024L * 1024L ? "Bad" : (freeBytes < 1024L * 1024L * 1024L ? "Warning" : "Good")),
                freeBytes <= 0 ? "Unknown" : FormatBytes(freeBytes) + " available",
                diskPath);

            AddCheck(checks, "Security",
                _access != null && _access.Enabled ? "Good" : "Warning",
                _access != null && _access.Enabled ? "API token protection enabled" : "Security disabled",
                "Enable Security before exposing the dashboard outside the machine");

            return checks;
        }

        private List<object> BuildMaintenanceItems()
        {
            var items = new List<object>();
            DateTime now = DateTime.Now;

            foreach (var alarm in _alarmCenter.ActiveSnapshot().OrderByDescending(a => a.Severity).ThenBy(a => a.RaisedAt).Take(20))
            {
                AddMaintenanceItem(items, "Alarm: " + (alarm.RuleName ?? alarm.Id ?? ""),
                    alarm.Severity == AlarmSeverity.Critical ? "Critical" : "Warning",
                    alarm.Message ?? "",
                    now,
                    NormPlc(alarm.PlcName) + "." + (alarm.TagName ?? alarm.Address ?? ""));
            }

            lock (_stateLock)
            {
                foreach (var plc in _plcStatus.Values.Where(p => p.Enabled && !p.Connected).OrderBy(p => p.Name).Take(20))
                {
                    AddMaintenanceItem(items, "PLC disconnected", "Critical",
                        plc.Name + " is not connected: " + (plc.Message ?? ""),
                        now,
                        plc.Ip + ":" + plc.Port);
                }

                foreach (var tag in _tagState.Values.Where(t => !t.Ok).OrderBy(t => NormPlc(t.PlcName)).ThenBy(t => t.Name).Take(20))
                {
                    AddMaintenanceItem(items, "Bad tag quality", "Warning",
                        (tag.Name ?? tag.Address ?? "") + " quality is bad: " + (tag.Error ?? ""),
                        now,
                        NormPlc(tag.PlcName) + "." + (tag.Address ?? ""));
                }

                int staleSeconds = _options.DemoMode ? 10 : 30;
                foreach (var tag in _tagState.Values.Where(t => t.Timestamp != default(DateTime) && (now - t.Timestamp).TotalSeconds > staleSeconds)
                    .OrderBy(t => t.Timestamp).Take(10))
                {
                    AddMaintenanceItem(items, "Stale tag value", "Warning",
                        (tag.Name ?? tag.Address ?? "") + " has not updated for " + (int)(now - tag.Timestamp).TotalSeconds + " seconds",
                        now,
                        NormPlc(tag.PlcName));
                }
            }

            if (_storeForward != null)
            {
                int dbPending = _storeForward.Count("db");
                int mqttPending = _storeForward.Count("mqtt");
                if (dbPending > 0)
                    AddMaintenanceItem(items, "Database queue pending", "Warning", dbPending + " records waiting for MySQL", now, _storeForward.PathText);
                if (mqttPending > 0)
                    AddMaintenanceItem(items, "MQTT queue pending", "Warning", mqttPending + " records waiting for broker", now, _storeForward.PathText);
                if (!string.IsNullOrWhiteSpace(_storeForward.LastError))
                    AddMaintenanceItem(items, "Store-forward error", "Critical", _storeForward.LastError, now, _storeForward.PathText);
            }

            foreach (var gateway in GatewayStatuses().Where(g => g.Enabled && !g.Running))
            {
                AddMaintenanceItem(items, "Gateway stopped", "Warning",
                    gateway.Name + " is enabled but not running",
                    now,
                    gateway.Endpoint ?? "");
            }

            DateTime lastBackup;
            lock (_stateLock) lastBackup = _lastBackupAt;
            if (lastBackup == default(DateTime))
            {
                AddMaintenanceItem(items, "Backup not created", "Warning", "Export a runtime backup before commissioning", now, "runtime-data\\backups");
            }
            else if ((now - lastBackup).TotalHours > 24)
            {
                AddMaintenanceItem(items, "Backup is older than 24h", "Info", "Last backup: " + FormatTime(lastBackup), now, _lastBackupPath ?? "");
            }

            if (items.Count == 0)
                AddMaintenanceItem(items, "No maintenance required", "Info", "Runtime checks are clean", now, "Runtime");

            return items.Take(80).ToList();
        }

        private List<object> BuildDeploymentCheck()
        {
            var checks = new List<object>();
            var project = _project ?? new StudioProject();
            int plcCount = project.Connections == null ? 0 : project.Connections.Count;
            int enabledPlc = project.Connections == null ? 0 : project.Connections.Count(c => c != null && c.Enabled);
            int tagCount = project.Tags == null ? 0 : project.Tags.Count;
            int scenarioCount = project.ScenarioRules == null ? 0 : project.ScenarioRules.Count(r => r != null && r.Enabled);
            int alarmCount = project.AlarmRules == null ? 0 : project.AlarmRules.Count(r => r != null && r.Enabled);

            AddCheck(checks, "Project File",
                _options.DemoMode ? "Warning" : (File.Exists(_options.ProjectPath ?? "") ? "Good" : "Bad"),
                _options.DemoMode ? "Demo mode" : (_options.ProjectPath ?? ""),
                "Use a persisted .slmpproj for production");

            AddCheck(checks, "PLC Configuration",
                enabledPlc > 0 ? "Good" : "Bad",
                enabledPlc + "/" + plcCount + " PLC enabled",
                "Each production line should use a named PLC entry");

            AddCheck(checks, "Tag/DIO Mapping",
                tagCount > 0 ? "Good" : "Bad",
                tagCount + " tags configured",
                "Tags should include PLC, address, type and writable flag");

            AddCheck(checks, "Scenario Rules",
                scenarioCount > 0 ? "Good" : "Warning",
                scenarioCount + " enabled scenarios",
                "Cross-PLC scenario rules should be tested with Debugger/Simulator");

            AddCheck(checks, "Alarm Rules",
                alarmCount > 0 ? "Good" : "Warning",
                alarmCount + " enabled alarms",
                "Configure warning/critical alarms before go-live");

            AddCheck(checks, "MySQL",
                project.MySql != null && project.MySql.Enabled ? "Good" : "Warning",
                project.MySql != null && project.MySql.Enabled ? project.MySql.Host + ":" + project.MySql.Port + "/" + project.MySql.Database : "Disabled",
                "Enable MySQL for audit, tag history, recipes and reports");

            AddCheck(checks, "Store Forward",
                project.StoreForward != null && project.StoreForward.Enabled ? "Good" : "Warning",
                project.StoreForward != null && project.StoreForward.Enabled ? "Enabled" : "Disabled",
                "Enable store-forward to survive DB or MQTT outage");

            AddCheck(checks, "Security",
                project.Security != null && project.Security.Enabled ? "Good" : "Warning",
                project.Security != null && project.Security.Enabled ? (project.Security.Users == null ? 0 : project.Security.Users.Count) + " users configured" : "Disabled",
                "Use Viewer/Operator/Engineer/Admin API tokens in production");

            string webPrefix = _options.WebPrefix ?? "";
            bool localOnly = webPrefix.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0 || webPrefix.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0;
            AddCheck(checks, "Dashboard Endpoint",
                string.IsNullOrWhiteSpace(webPrefix) ? "Warning" : (localOnly ? "Info" : "Good"),
                string.IsNullOrWhiteSpace(webPrefix) ? "Default endpoint" : webPrefix,
                localOnly ? "Localhost is suitable for panel PC use; bind explicitly for remote clients" : "Remote-capable endpoint");

            bool mqttEnabled = project.Gateways != null && project.Gateways.MqttSparkplug != null && project.Gateways.MqttSparkplug.Enabled;
            bool opcEnabled = project.Gateways != null && project.Gateways.OpcUa != null && project.Gateways.OpcUa.Enabled;
            AddCheck(checks, "Gateway Configuration",
                mqttEnabled || opcEnabled ? "Good" : "Info",
                "MQTT=" + (mqttEnabled ? "On" : "Off") + ", OPC UA=" + (opcEnabled ? "On" : "Off"),
                "Enable at least one gateway when integrating SCADA/MES/IIoT");

            DateTime backupAt;
            lock (_stateLock) backupAt = _lastBackupAt;
            AddCheck(checks, "Backup",
                backupAt == default(DateTime) ? "Warning" : "Good",
                backupAt == default(DateTime) ? "No runtime backup exported" : "Last backup " + FormatTime(backupAt),
                _lastBackupPath ?? "");

            return checks;
        }

        private RuntimeBackupResult ExportBackup(RuntimeUser user)
        {
            user = user ?? RuntimeUser.Anonymous();
            var result = new RuntimeBackupResult { Success = false, Path = "", Message = "" };
            try
            {
                string backupDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runtime-data", "backups");
                Directory.CreateDirectory(backupDir);
                string path = Path.Combine(backupDir, "slmp-runtime-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json");

                var payload = new Dictionary<string, object>
                {
                    { "format", "slmp-runtime-backup-v1" },
                    { "exportedAt", DateTime.Now.ToString("o", CultureInfo.InvariantCulture) },
                    { "exportedBy", user.UserName ?? "" },
                    { "project", ProjectSnapshotToJson(_project) },
                    { "state", GetState() },
                    { "diagnostics", BuildDiagnostics() },
                    { "maintenance", BuildMaintenanceItems() },
                    { "deployment", BuildDeploymentCheck() },
                    { "reportSummary", BuildReportSummary() }
                };

                string json = MiniJson.Serialize(payload);
                File.WriteAllText(path, json, Encoding.UTF8);
                long bytes = new FileInfo(path).Length;
                lock (_stateLock)
                {
                    _lastBackupAt = DateTime.Now;
                    _lastBackupPath = path;
                }

                result.Success = true;
                result.Path = path;
                result.Bytes = bytes;
                result.Message = "Backup exported";
                AuditOperation(user, "BackupExport", path, true, bytes + " bytes");
                return result;
            }
            catch (Exception ex)
            {
                result.Message = ex.Message;
                AuditOperation(user, "BackupExport", "", false, ex.Message);
                return result;
            }
        }

        private Dictionary<string, object> BuildReportSummary()
        {
            int totalTags;
            int goodTags;
            int badTags;
            int connected;
            int plcCount;
            int activeAlarms;
            int critical;
            int warning;
            int scenarioRuns;
            lock (_stateLock)
            {
                totalTags = _tagState.Count;
                goodTags = _tagState.Values.Count(t => t.Ok);
                badTags = totalTags - goodTags;
                connected = _plcStatus.Values.Count(p => p.Connected);
                plcCount = _plcStatus.Count;
                scenarioRuns = _scenarioRuns.Count(r => r.Time >= DateTime.Now.AddHours(-1));
            }

            var alarms = _alarmCenter.ActiveSnapshot();
            activeAlarms = alarms.Length;
            critical = alarms.Count(a => a.Severity == AlarmSeverity.Critical);
            warning = alarms.Count(a => a.Severity == AlarmSeverity.Warning);

            return new Dictionary<string, object>
            {
                { "plcConnected", connected },
                { "plcTotal", plcCount },
                { "tagTotal", totalTags },
                { "tagGood", goodTags },
                { "tagBad", badTags },
                { "activeAlarms", activeAlarms },
                { "criticalAlarms", critical },
                { "warningAlarms", warning },
                { "scenarioRunsLastHour", scenarioRuns },
                { "dbQueue", _storeForward == null ? 0 : _storeForward.Count("db") },
                { "mqttQueue", _storeForward == null ? 0 : _storeForward.Count("mqtt") }
            };
        }

        private Dictionary<string, object> LastBackupToJson()
        {
            DateTime at;
            string path;
            lock (_stateLock)
            {
                at = _lastBackupAt;
                path = _lastBackupPath;
            }

            return new Dictionary<string, object>
            {
                { "at", FormatTime(at) },
                { "path", path ?? "" },
                { "ageMinutes", at == default(DateTime) ? -1 : (int)Math.Max(0, (DateTime.Now - at).TotalMinutes) }
            };
        }

        private static void AddCheck(List<object> checks, string name, string status, string message, string detail)
        {
            checks.Add(new Dictionary<string, object>
            {
                { "name", name ?? "" },
                { "status", string.IsNullOrWhiteSpace(status) ? "Info" : status },
                { "message", message ?? "" },
                { "detail", detail ?? "" }
            });
        }

        private static void AddMaintenanceItem(List<object> items, string name, string severity, string message, DateTime dueAt, string source)
        {
            items.Add(new Dictionary<string, object>
            {
                { "name", name ?? "" },
                { "severity", string.IsNullOrWhiteSpace(severity) ? "Info" : severity },
                { "message", message ?? "" },
                { "dueAt", FormatTime(dueAt) },
                { "source", source ?? "" }
            });
        }

        private static Dictionary<string, object> ProjectSnapshotToJson(StudioProject project)
        {
            project = project ?? new StudioProject();
            return new Dictionary<string, object>
            {
                { "formatVersion", project.FormatVersion },
                { "projectName", project.ProjectName ?? "" },
                { "profileId", project.ProfileId ?? "" },
                { "mysql", MySqlToJson(project.MySql) },
                { "security", SecurityToJson(project.Security) },
                { "storeForward", StoreForwardSettingsToJson(project.StoreForward) },
                { "gateways", GatewaySettingsToJson(project.Gateways) },
                { "connections", (project.Connections ?? new List<PlcConnectionSettings>()).Select(c => (object)ConnectionToJson(c)).ToList() },
                { "tags", (project.Tags ?? new List<PlcTag>()).Select(t => (object)ProjectTagToJson(t)).ToList() },
                { "scenarioRules", (project.ScenarioRules ?? new List<ScenarioRule>()).Select(r => (object)ProjectScenarioToJson(r)).ToList() },
                { "alarmRules", (project.AlarmRules ?? new List<AlarmRule>()).Select(r => (object)ProjectAlarmToJson(r)).ToList() },
                { "manualPoints", (project.ManualPoints ?? new List<ManualPoint>()).Select(p => (object)ManualPointToJson(p)).ToList() }
            };
        }

        private static Dictionary<string, object> MySqlToJson(MySqlSettings settings)
        {
            settings = settings ?? new MySqlSettings();
            return new Dictionary<string, object>
            {
                { "enabled", settings.Enabled },
                { "host", settings.Host ?? "" },
                { "port", settings.Port },
                { "user", settings.User ?? "" },
                { "password", MaskSecret(settings.Password) },
                { "database", settings.Database ?? "" }
            };
        }

        private static Dictionary<string, object> SecurityToJson(SecuritySettings settings)
        {
            settings = settings ?? new SecuritySettings();
            return new Dictionary<string, object>
            {
                { "enabled", settings.Enabled },
                { "users", (settings.Users ?? new List<UserAccount>()).Select(u => (object)new Dictionary<string, object>
                    {
                        { "userName", u == null ? "" : (u.UserName ?? "") },
                        { "displayName", u == null ? "" : (u.DisplayName ?? "") },
                        { "role", u == null ? "" : (u.Role ?? "") },
                        { "apiToken", u == null ? "" : MaskSecret(u.ApiToken) },
                        { "enabled", u != null && u.Enabled }
                    }).ToList() }
            };
        }

        private static Dictionary<string, object> StoreForwardSettingsToJson(StoreForwardSettings settings)
        {
            settings = settings ?? new StoreForwardSettings();
            return new Dictionary<string, object>
            {
                { "enabled", settings.Enabled },
                { "directory", settings.Directory ?? "" },
                { "retryIntervalMs", settings.RetryIntervalMs },
                { "maxDrainBatch", settings.MaxDrainBatch }
            };
        }

        private static Dictionary<string, object> GatewaySettingsToJson(GatewaySettings settings)
        {
            settings = settings ?? new GatewaySettings();
            var mqtt = settings.MqttSparkplug ?? new MqttSparkplugSettings();
            var opc = settings.OpcUa ?? new OpcUaGatewaySettings();
            return new Dictionary<string, object>
            {
                { "mqttSparkplug", new Dictionary<string, object>
                    {
                        { "enabled", mqtt.Enabled },
                        { "host", mqtt.Host ?? "" },
                        { "port", mqtt.Port },
                        { "clientId", mqtt.ClientId ?? "" },
                        { "groupId", mqtt.GroupId ?? "" },
                        { "edgeNodeId", mqtt.EdgeNodeId ?? "" },
                        { "deviceId", mqtt.DeviceId ?? "" },
                        { "userName", mqtt.UserName ?? "" },
                        { "password", MaskSecret(mqtt.Password) },
                        { "acceptCommands", mqtt.AcceptCommands },
                        { "publishIntervalMs", mqtt.PublishIntervalMs }
                    } },
                { "opcUa", new Dictionary<string, object>
                    {
                        { "enabled", opc.Enabled },
                        { "endpointUrl", opc.EndpointUrl ?? "" },
                        { "namespaceUri", opc.NamespaceUri ?? "" }
                    } }
            };
        }

        private static Dictionary<string, object> ConnectionToJson(PlcConnectionSettings connection)
        {
            connection = connection ?? new PlcConnectionSettings();
            return new Dictionary<string, object>
            {
                { "name", NormPlc(connection.Name) },
                { "ip", connection.Ip ?? "" },
                { "port", connection.Port },
                { "series", connection.Series.ToString() },
                { "frame", connection.Frame.ToString() },
                { "usePingBeforeConnect", connection.UsePingBeforeConnect },
                { "enabled", connection.Enabled }
            };
        }

        private static Dictionary<string, object> ProjectTagToJson(PlcTag tag)
        {
            tag = tag ?? new PlcTag();
            return new Dictionary<string, object>
            {
                { "name", tag.Name ?? "" },
                { "plcName", NormPlc(tag.PlcName) },
                { "address", tag.Address ?? "" },
                { "type", tag.Type.ToString() },
                { "stringWords", tag.StringWords },
                { "category", tag.Category ?? "" },
                { "description", tag.Description ?? "" },
                { "writable", tag.Writable }
            };
        }

        private static Dictionary<string, object> ProjectScenarioToJson(ScenarioRule rule)
        {
            rule = rule ?? new ScenarioRule();
            return new Dictionary<string, object>
            {
                { "name", rule.Name ?? "" },
                { "enabled", rule.Enabled },
                { "triggerPlcName", NormPlc(rule.TriggerPlcName) },
                { "triggerAddress", rule.TriggerAddress ?? "" },
                { "triggerType", rule.TriggerType.ToString() },
                { "triggerMode", rule.TriggerMode.ToString() },
                { "triggerValue", rule.TriggerValue ?? "" },
                { "triggerStringWords", rule.TriggerStringWords },
                { "actionPlcName", NormPlc(rule.ActionPlcName) },
                { "actionAddress", rule.ActionAddress ?? "" },
                { "actionType", rule.ActionType.ToString() },
                { "actionValue", rule.ActionValue ?? "" },
                { "actionStringWords", rule.ActionStringWords },
                { "delayMs", rule.DelayMs },
                { "logicOperator", rule.LogicOperator.ToString() },
                { "edgeMode", rule.EdgeMode.ToString() },
                { "conditionCount", rule.Conditions.Count },
                { "waitCondition", rule.WaitCondition == null ? "" : NormPlc(rule.WaitCondition.PlcName) + "." + (rule.WaitCondition.Address ?? "") },
                { "waitTimeoutMs", rule.WaitTimeoutMs },
                { "executionTimeoutMs", rule.ExecutionTimeoutMs },
                { "retryCount", rule.RetryCount },
                { "retryDelayMs", rule.RetryDelayMs },
                { "raiseAlarmOnError", rule.RaiseAlarmOnError },
                { "errorAlarmMessage", rule.ErrorAlarmMessage ?? "" },
                { "actionCount", rule.Actions.Count > 0 ? rule.Actions.Count : 1 },
                { "externalActionCount", rule.Actions.Count(a => a != null && IsExternalScenarioAction(a.Kind)) }
            };
        }

        private static Dictionary<string, object> ProjectAlarmToJson(AlarmRule rule)
        {
            rule = rule ?? new AlarmRule();
            return new Dictionary<string, object>
            {
                { "name", rule.Name ?? "" },
                { "enabled", rule.Enabled },
                { "plcName", NormPlc(rule.PlcName) },
                { "tagName", rule.TagName ?? "" },
                { "address", rule.Address ?? "" },
                { "type", rule.Type.ToString() },
                { "stringWords", rule.StringWords },
                { "condition", rule.Condition.ToString() },
                { "thresholdValue", rule.ThresholdValue ?? "" },
                { "severity", rule.Severity.ToString() },
                { "message", rule.Message ?? "" },
                { "requireAck", rule.RequireAck }
            };
        }

        private static Dictionary<string, object> ManualPointToJson(ManualPoint point)
        {
            point = point ?? new ManualPoint();
            return new Dictionary<string, object>
            {
                { "plcName", NormPlc(point.PlcName) },
                { "device", point.Device ?? "" },
                { "number", point.Number ?? "" },
                { "bit", point.Bit ?? "" },
                { "type", point.Type.ToString() },
                { "value", point.Value ?? "" }
            };
        }

        private static string MaskSecret(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "" : "********";
        }

        private static long FreeDiskBytes(string path)
        {
            try
            {
                string full = Path.GetFullPath(string.IsNullOrWhiteSpace(path) ? AppDomain.CurrentDomain.BaseDirectory : path);
                string root = Path.GetPathRoot(full);
                if (string.IsNullOrWhiteSpace(root)) return 0;
                return new DriveInfo(root).AvailableFreeSpace;
            }
            catch
            {
                return 0;
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
                return (bytes / 1024d / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
            if (bytes >= 1024L * 1024L)
                return (bytes / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            if (bytes >= 1024L)
                return (bytes / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        private static Dictionary<string, object> PlcToJson(PlcRuntimeStatus plc)
        {
            return new Dictionary<string, object>
            {
                { "name", plc.Name },
                { "ip", plc.Ip ?? "" },
                { "port", plc.Port },
                { "enabled", plc.Enabled },
                { "connected", plc.Connected },
                { "message", plc.Message ?? "" },
                { "tagCount", plc.TagCount },
                { "lastChange", FormatTime(plc.LastChange) },
                { "lastUpdate", FormatTime(plc.LastUpdate) }
            };
        }

        private static Dictionary<string, object> TagToJson(PlcTag tag)
        {
            return new Dictionary<string, object>
            {
                { "plc", NormPlc(tag.PlcName) },
                { "name", tag.Name ?? "" },
                { "address", tag.Address ?? "" },
                { "type", tag.Type.ToString() },
                { "category", tag.Category ?? "" },
                { "writable", tag.Writable },
                { "ok", tag.Ok },
                { "value", tag.Ok ? (tag.Value == null ? "" : Convert.ToString(tag.Value, CultureInfo.InvariantCulture)) : "" },
                { "error", tag.Error ?? "" },
                { "timestamp", FormatTime(tag.Timestamp) }
            };
        }

        private static Dictionary<string, object> AlarmToJson(AlarmEvent alarm)
        {
            return new Dictionary<string, object>
            {
                { "id", alarm.Id ?? "" },
                { "rule", alarm.RuleName ?? "" },
                { "plc", NormPlc(alarm.PlcName) },
                { "tag", alarm.TagName ?? "" },
                { "address", alarm.Address ?? "" },
                { "severity", alarm.Severity.ToString() },
                { "state", alarm.State.ToString() },
                { "message", alarm.Message ?? "" },
                { "value", alarm.ValueText ?? "" },
                { "raisedAt", FormatTime(alarm.RaisedAt) },
                { "clearedAt", alarm.ClearedAt.HasValue ? FormatTime(alarm.ClearedAt.Value) : "" },
                { "acknowledged", alarm.Acknowledged },
                { "ackUser", alarm.AckUser ?? "" },
                { "ackAt", alarm.AcknowledgedAt.HasValue ? FormatTime(alarm.AcknowledgedAt.Value) : "" }
            };
        }

        private static Dictionary<string, object> ScenarioRunToJson(RuntimeScenarioRun run)
        {
            return new Dictionary<string, object>
            {
                { "time", FormatTime(run.Time) },
                { "rule", run.RuleName ?? "" },
                { "triggerPlc", run.TriggerPlc ?? "" },
                { "actionPlc", run.ActionPlc ?? "" },
                { "message", run.Message ?? "" }
            };
        }

        private static Dictionary<string, object> ScenarioRuleToJson(ScenarioRule rule)
        {
            return new Dictionary<string, object>
            {
                { "name", rule.Name ?? "" },
                { "enabled", rule.Enabled },
                { "trigger", NormPlc(rule.TriggerPlcName) + "." + (rule.TriggerAddress ?? "") },
                { "triggerType", rule.TriggerType.ToString() },
                { "triggerMode", rule.TriggerMode.ToString() },
                { "triggerValue", rule.TriggerValue ?? "" },
                { "action", NormPlc(rule.ActionPlcName) + "." + (rule.ActionAddress ?? "") },
                { "actionType", rule.ActionType.ToString() },
                { "actionValue", rule.ActionValue ?? "" },
                { "delayMs", rule.DelayMs },
                { "logic", rule.LogicOperator.ToString() },
                { "edge", rule.EdgeMode.ToString() },
                { "conditionCount", rule.Conditions.Count },
                { "wait", rule.WaitCondition == null ? "" : NormPlc(rule.WaitCondition.PlcName) + "." + (rule.WaitCondition.Address ?? "") },
                { "waitTimeoutMs", rule.WaitTimeoutMs },
                { "executionTimeoutMs", rule.ExecutionTimeoutMs },
                { "retryCount", rule.RetryCount },
                { "retryDelayMs", rule.RetryDelayMs },
                { "raiseAlarmOnError", rule.RaiseAlarmOnError },
                { "errorAlarmMessage", rule.ErrorAlarmMessage ?? "" },
                { "actionCount", rule.Actions.Count > 0 ? rule.Actions.Count : 1 },
                { "hasPulse", rule.Actions.Any(a => a != null && a.Kind == ScenarioActionKind.Pulse) },
                { "externalActionCount", rule.Actions.Count(a => a != null && IsExternalScenarioAction(a.Kind)) }
            };
        }

        private static bool IsExternalScenarioAction(ScenarioActionKind kind)
        {
            return kind == ScenarioActionKind.ApplyRecipe
                || kind == ScenarioActionKind.DbRecord
                || kind == ScenarioActionKind.RaiseAlarm
                || kind == ScenarioActionKind.MqttPublish
                || kind == ScenarioActionKind.OpcUaWrite
                || kind == ScenarioActionKind.HttpRequest;
        }

        private static Dictionary<string, object> DebugSessionToJson(RuntimeScenarioDebugSession session)
        {
            return new Dictionary<string, object>
            {
                { "id", session.Id ?? "" },
                { "time", FormatTime(session.Time) },
                { "rule", session.RuleName ?? "" },
                { "mode", session.Mode ?? "" },
                { "success", session.Success },
                { "message", session.Message ?? "" },
                { "steps", session.Steps.Select(s => new Dictionary<string, object>
                    {
                        { "name", s.Name ?? "" },
                        { "ok", s.Ok },
                        { "message", s.Message ?? "" }
                    }).ToList<object>() }
            };
        }

        private static Dictionary<string, object> GatewayToJson(GatewayStatus gateway)
        {
            return new Dictionary<string, object>
            {
                { "name", gateway.Name ?? "" },
                { "enabled", gateway.Enabled },
                { "running", gateway.Running },
                { "endpoint", gateway.Endpoint ?? "" },
                { "message", gateway.Message ?? "" },
                { "lastPublish", FormatTime(gateway.LastPublish) },
                { "publishCount", gateway.PublishCount },
                { "commandCount", gateway.CommandCount },
                { "lastError", gateway.LastError ?? "" }
            };
        }

        private static Dictionary<string, object> LogToJson(RuntimeLogEntry log)
        {
            return new Dictionary<string, object>
            {
                { "time", FormatTime(log.Time) },
                { "level", log.Level ?? "" },
                { "message", log.Message ?? "" }
            };
        }

        private void Log(string level, string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            lock (_stateLock)
            {
                _audit.Add(new RuntimeLogEntry { Time = DateTime.Now, Level = level ?? "Info", Message = message });
                Trim(_audit, 200);
            }
            QueueDb(StoreForwardRecord.DbAudit(level, message));
            try { Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + level + " " + message); } catch { }
        }

        private void AuditOperation(RuntimeUser user, string action, string target, bool success, string detail)
        {
            user = user ?? RuntimeUser.Anonymous();
            string text = user.UserName + " [" + user.Role + "] " + action + " " + target
                + " => " + (success ? "OK" : "FAIL");
            if (!string.IsNullOrWhiteSpace(detail)) text += " (" + detail + ")";
            Log("Audit", text);
        }

        private void QueueDb(StoreForwardRecord record)
        {
            if (_db == null || !_db.Enabled || record == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { _db.InsertQueuedRecord(record); }
                catch (Exception ex)
                {
                    if (_storeForward != null) _storeForward.Enqueue(record);
                    AddLocalDbError(ex.Message);
                }
            });
        }

        private void AddTagHistory(PlcTag tag)
        {
            if (tag == null) return;
            lock (_stateLock)
            {
                _tagHistory.Add(new RuntimeHistoryPoint
                {
                    Time = tag.Timestamp == default(DateTime) ? DateTime.Now : tag.Timestamp,
                    PlcName = NormPlc(tag.PlcName),
                    TagName = tag.Name ?? "",
                    Address = tag.Address ?? "",
                    Type = tag.Type.ToString(),
                    Value = tag.Value == null ? "" : Convert.ToString(tag.Value, CultureInfo.InvariantCulture),
                    Quality = tag.Ok ? "Good" : "Bad"
                });
                Trim(_tagHistory, 5000);
            }
        }

        private void StartStoreForwardLoop()
        {
            if (_storeForward == null) return;
            _storeForwardThread = new Thread(StoreForwardLoop);
            _storeForwardThread.IsBackground = true;
            _storeForwardThread.Start();
        }

        private void StartAlarmEscalationLoop()
        {
            _alarmEscalationThread = new Thread(AlarmEscalationLoop);
            _alarmEscalationThread.IsBackground = true;
            _alarmEscalationThread.Start();
        }

        private void AlarmEscalationLoop()
        {
            while (_running)
            {
                foreach (var alarm in _alarmCenter.ActiveSnapshot())
                {
                    int age = (int)Math.Max(0, (DateTime.Now - alarm.RaisedAt).TotalSeconds);
                    string level = EscalationLevel(alarm, age);
                    if (level != "Escalated") continue;
                    lock (_stateLock)
                    {
                        if (_escalatedAlarmIds.Contains(alarm.Id ?? "")) continue;
                        _escalatedAlarmIds.Add(alarm.Id ?? "");
                    }
                    Log("AlarmEscalation", alarm.Severity + " " + alarm.RuleName + " unacknowledged for " + age + "s");
                }

                int slept = 0;
                while (_running && slept < 5000)
                {
                    Thread.Sleep(250);
                    slept += 250;
                }
            }
        }

        private void StoreForwardLoop()
        {
            while (_running)
            {
                try
                {
                    if (_db != null && _db.Enabled)
                    {
                        int batch = _project.StoreForward == null ? 200 : Math.Max(1, _project.StoreForward.MaxDrainBatch);
                        int sent = _storeForward.Drain("db", delegate(StoreForwardRecord record)
                        {
                            _db.InsertQueuedRecord(record);
                            return true;
                        }, batch);
                        if (sent > 0) AddLocalDbError("Store-forward DB drained: " + sent);
                    }
                }
                catch (Exception ex)
                {
                    AddLocalDbError("Store-forward drain failed: " + ex.Message);
                }

                int interval = _project.StoreForward == null ? 5000 : Math.Max(1000, _project.StoreForward.RetryIntervalMs);
                int slept = 0;
                while (_running && slept < interval)
                {
                    Thread.Sleep(Math.Min(250, interval - slept));
                    slept += 250;
                }
            }
        }

        private void HandleSparkplugCommand(string plcName, string tagOrAddress, DataType type, string value)
        {
            var user = new RuntimeUser
            {
                UserName = "sparkplug",
                DisplayName = "MQTT Sparkplug",
                Role = "Gateway",
                Authenticated = true
            };
            var result = WriteValue(plcName, tagOrAddress, type, value, 8, user);
            AuditOperation(user, "SparkplugCommand", NormPlc(plcName) + "." + tagOrAddress, result.Success, result.Message);
        }

        private static string EscalationLevel(AlarmEvent alarm, int ageSeconds)
        {
            if (alarm == null || alarm.Acknowledged) return "Acknowledged";
            if (alarm.Severity == AlarmSeverity.Critical && ageSeconds >= 60) return "Escalated";
            if (alarm.Severity == AlarmSeverity.Warning && ageSeconds >= 300) return "Escalated";
            if (alarm.Severity == AlarmSeverity.Info && ageSeconds >= 600) return "Escalated";
            return "Pending";
        }

        private void TryDb(Action action)
        {
            if (_db == null || !_db.Enabled || action == null) return;
            try { action(); }
            catch (Exception ex) { AddLocalDbError(ex.Message); }
        }

        private void AddLocalDbError(string message)
        {
            lock (_stateLock)
            {
                _audit.Add(new RuntimeLogEntry { Time = DateTime.Now, Level = "DB", Message = message ?? "" });
                Trim(_audit, 200);
            }
        }

        private static PlcTag CloneTag(PlcTag tag)
        {
            if (tag == null) return null;
            return new PlcTag
            {
                Name = tag.Name,
                PlcName = NormPlc(tag.PlcName),
                Address = tag.Address,
                Type = tag.Type,
                Category = tag.Category,
                Description = tag.Description,
                Writable = tag.Writable,
                StringWords = tag.StringWords,
                Value = tag.Value,
                Ok = tag.Ok,
                Error = tag.Error,
                Timestamp = tag.Timestamp
            };
        }

        private static string TagKey(PlcTag tag)
        {
            return NormPlc(tag.PlcName) + "|" + (tag.Address ?? "").Trim().ToUpperInvariant() + "|" + tag.Type;
        }

        private static void Trim<T>(List<T> list, int max)
        {
            if (list.Count <= max) return;
            list.RemoveRange(0, list.Count - max);
        }

        private static string FormatTime(DateTime value)
        {
            if (value == default(DateTime)) return "";
            return value.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }
    }

    internal sealed class PlcRuntimeStatus
    {
        public string Name { get; set; }
        public string Ip { get; set; }
        public int Port { get; set; }
        public bool Enabled { get; set; }
        public bool Connected { get; set; }
        public string Message { get; set; }
        public int TagCount { get; set; }
        public DateTime LastChange { get; set; }
        public DateTime LastUpdate { get; set; }
    }

    internal sealed class RuntimeLogEntry
    {
        public DateTime Time { get; set; }
        public string Level { get; set; }
        public string Message { get; set; }
    }

    internal sealed class RuntimeScenarioRun
    {
        public DateTime Time { get; set; }
        public string RuleName { get; set; }
        public string TriggerPlc { get; set; }
        public string ActionPlc { get; set; }
        public string Message { get; set; }
    }

    internal sealed class RuntimeScenarioDebugSession
    {
        public string Id { get; set; }
        public DateTime Time { get; set; }
        public string RuleName { get; set; }
        public string Mode { get; set; }
        public bool Success { get; set; }
        public string Message { get; set; }
        public List<RuntimeScenarioDebugStep> Steps { get; private set; }

        public RuntimeScenarioDebugSession()
        {
            Steps = new List<RuntimeScenarioDebugStep>();
        }
    }

    internal sealed class RuntimeScenarioDebugStep
    {
        public string Name { get; set; }
        public bool Ok { get; set; }
        public string Message { get; set; }

        public static RuntimeScenarioDebugStep Success(string name, string message)
        {
            return new RuntimeScenarioDebugStep { Name = name, Ok = true, Message = message ?? "" };
        }

        public static RuntimeScenarioDebugStep Failure(string name, string message)
        {
            return new RuntimeScenarioDebugStep { Name = name, Ok = false, Message = message ?? "" };
        }
    }

    internal sealed class RuntimeWriteResult
    {
        public bool Success { get; private set; }
        public string Message { get; private set; }

        public static RuntimeWriteResult Ok(string message)
        {
            return new RuntimeWriteResult { Success = true, Message = message ?? "" };
        }

        public static RuntimeWriteResult Fail(string message)
        {
            return new RuntimeWriteResult { Success = false, Message = message ?? "" };
        }
    }
}
