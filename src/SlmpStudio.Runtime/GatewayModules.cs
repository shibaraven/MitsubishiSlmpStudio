using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using MitsubishiSlmp;
using Opc.Ua;
using Opc.Ua.Configuration;
using Opc.Ua.Server;

namespace SlmpStudio.Runtime
{
    internal sealed class GatewayStatus
    {
        public string Name { get; set; }
        public bool Enabled { get; set; }
        public bool Running { get; set; }
        public string Endpoint { get; set; }
        public string Message { get; set; }
        public DateTime LastPublish { get; set; }
        public long PublishCount { get; set; }
        public long CommandCount { get; set; }
        public string LastError { get; set; }
    }

    internal sealed class MqttSparkplugGateway : IDisposable
    {
        private readonly MqttSparkplugSettings _settings;
        private readonly Func<PlcTag[]> _tags;
        private readonly Action<string, string, DataType, string> _commandHandler;
        private readonly StoreForwardQueue _storeForward;
        private readonly Action<string, string> _log;
        private readonly GatewayStatus _status = new GatewayStatus { Name = "MQTT Sparkplug" };
        private readonly object _lock = new object();
        private Thread _thread;
        private volatile bool _running;
        private ulong _seq;

        public MqttSparkplugGateway(
            MqttSparkplugSettings settings,
            Func<PlcTag[]> tags,
            Action<string, string, DataType, string> commandHandler,
            StoreForwardQueue storeForward,
            Action<string, string> log)
        {
            _settings = settings ?? new MqttSparkplugSettings();
            _tags = tags;
            _commandHandler = commandHandler;
            _storeForward = storeForward;
            _log = log;
            _status.Enabled = _settings.Enabled;
            _status.Endpoint = _settings.Host + ":" + _settings.Port + " " + Topic("NDATA");
            _status.Message = _settings.Enabled ? "Starting" : "Disabled";
        }

        public GatewayStatus Snapshot()
        {
            lock (_lock)
            {
                return new GatewayStatus
                {
                    Name = _status.Name,
                    Enabled = _status.Enabled,
                    Running = _status.Running,
                    Endpoint = _status.Endpoint,
                    Message = _status.Message,
                    LastPublish = _status.LastPublish,
                    PublishCount = _status.PublishCount,
                    CommandCount = _status.CommandCount,
                    LastError = _status.LastError
                };
            }
        }

        public void Start()
        {
            if (!_settings.Enabled || _running) return;
            _running = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        public void Dispose()
        {
            _running = false;
            var thread = _thread;
            if (thread != null && thread.IsAlive)
            {
                try { thread.Join(1500); } catch { }
            }
            _thread = null;
        }

        private void Loop()
        {
            while (_running)
            {
                using (var client = new SimpleMqttClient())
                {
                    try
                    {
                        client.Connect(_settings.Host, _settings.Port, _settings.ClientId, _settings.UserName, _settings.Password,
                            Topic("NDEATH"), SparkplugPayloadEncoder.Encode(new PlcTag[0], _seq++));
                        SetStatus(true, "Connected", null);
                        PublishBirth(client);
                        SubscribeCommands(client);
                        DrainQueuedMqtt(client);

                        while (_running && client.Connected)
                        {
                            ProcessCommands(client);
                            PublishData(client);
                            SleepInterval();
                        }

                        if (!_running && client.Connected)
                            PublishDeath(client);
                    }
                    catch (Exception ex)
                    {
                        QueueSnapshot("NDATA");
                        SetStatus(false, "Reconnect pending", ex.Message);
                        if (_log != null) _log("Gateway", "MQTT Sparkplug: " + ex.Message);
                        SleepRetry();
                    }
                }
            }
        }

        private void PublishBirth(SimpleMqttClient client)
        {
            var tags = _tags();
            Publish(client, "NBIRTH", tags, false);
            if (!string.IsNullOrWhiteSpace(_settings.DeviceId))
                Publish(client, "DBIRTH", tags, false);
        }

        private void PublishData(SimpleMqttClient client)
        {
            var tags = _tags();
            Publish(client, "NDATA", tags, true);
            if (!string.IsNullOrWhiteSpace(_settings.DeviceId))
                Publish(client, "DDATA", tags, true);
        }

        private void PublishDeath(SimpleMqttClient client)
        {
            Publish(client, "NDEATH", new PlcTag[0], false);
            if (!string.IsNullOrWhiteSpace(_settings.DeviceId))
                Publish(client, "DDEATH", new PlcTag[0], false);
        }

        private void Publish(SimpleMqttClient client, string verb, PlcTag[] tags, bool queueOnFail)
        {
            tags = tags ?? new PlcTag[0];
            byte[] payload = SparkplugPayloadEncoder.Encode(tags.Where(t => t != null), _seq++);
            string topic = Topic(verb);
            try
            {
                client.Publish(topic, payload);
                lock (_lock)
                {
                    _status.LastPublish = DateTime.Now;
                    _status.PublishCount++;
                    _status.Message = verb + " published " + tags.Length + " metrics";
                    _status.LastError = null;
                }
            }
            catch
            {
                if (queueOnFail) QueueMqtt(topic, payload, verb);
                throw;
            }
        }

        private void QueueSnapshot(string verb)
        {
            if (_storeForward == null) return;
            var tags = _tags();
            byte[] payload = SparkplugPayloadEncoder.Encode(tags.Where(t => t != null), _seq++);
            QueueMqtt(Topic(verb), payload, verb);
            if (!string.IsNullOrWhiteSpace(_settings.DeviceId))
                QueueMqtt(Topic("DDATA"), payload, "DDATA");
        }

        private void QueueMqtt(string topic, byte[] payload, string verb)
        {
            if (_storeForward == null) return;
            _storeForward.Enqueue(StoreForwardRecord.MqttPublish(topic, payload, verb));
        }

        private void DrainQueuedMqtt(SimpleMqttClient client)
        {
            if (_storeForward == null) return;
            int sent = _storeForward.Drain("mqtt", delegate(StoreForwardRecord record)
            {
                string topic;
                string payloadText;
                if (!record.Fields.TryGetValue("topic", out topic)) return true;
                if (!record.Fields.TryGetValue("payload", out payloadText)) payloadText = "";
                byte[] payload = Convert.FromBase64String(payloadText);
                client.Publish(topic, payload);
                return true;
            }, 200);
            if (sent > 0 && _log != null) _log("Gateway", "MQTT store-forward drained: " + sent);
        }

        private void SubscribeCommands(SimpleMqttClient client)
        {
            if (!_settings.AcceptCommands) return;
            client.Subscribe(Topic("NCMD"));
            if (!string.IsNullOrWhiteSpace(_settings.DeviceId))
                client.Subscribe(Topic("DCMD"));
            lock (_lock) _status.Message = "Subscribed NCMD/DCMD";
        }

        private void ProcessCommands(SimpleMqttClient client)
        {
            if (!_settings.AcceptCommands || _commandHandler == null) return;
            string topic;
            byte[] payload;
            while (client.TryReadPublish(out topic, out payload))
            {
                var metrics = SparkplugPayloadEncoder.DecodeMetrics(payload);
                foreach (var metric in metrics)
                {
                    if (string.IsNullOrWhiteSpace(metric.Name) || metric.ValueText == null) continue;
                    string plc;
                    string target;
                    SplitMetricName(metric.Name, out plc, out target);
                    _commandHandler(plc, target, metric.Type, metric.ValueText);
                    lock (_lock)
                    {
                        _status.CommandCount++;
                        _status.Message = "Command " + metric.Name + " = " + metric.ValueText;
                    }
                }
            }
        }

        private string Topic(string verb)
        {
            string group = Clean(_settings.GroupId, "SLMP");
            string edge = Clean(_settings.EdgeNodeId, "Runtime");
            string device = Clean(_settings.DeviceId, "");
            if (!string.IsNullOrEmpty(device) && (verb == "DBIRTH" || verb == "DDATA" || verb == "DDEATH"))
                return "spBv1.0/" + group + "/" + verb + "/" + edge + "/" + device;
            return "spBv1.0/" + group + "/" + verb + "/" + edge;
        }

        private static string Clean(string value, string fallback)
        {
            value = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
            return value.Replace("+", "_").Replace("#", "_").Replace("/", "_");
        }

        private static void SplitMetricName(string metricName, out string plcName, out string target)
        {
            string text = (metricName ?? "").Trim().Replace("\\", "/");
            int slash = text.IndexOf('/');
            if (slash > 0)
            {
                plcName = text.Substring(0, slash);
                target = text.Substring(slash + 1);
            }
            else
            {
                plcName = "PLC1";
                target = text;
            }
        }

        private void SetStatus(bool running, string message, string error)
        {
            lock (_lock)
            {
                _status.Running = running;
                _status.Message = message ?? "";
                _status.LastError = error;
            }
        }

        private void SleepInterval()
        {
            int interval = Math.Max(250, _settings.PublishIntervalMs);
            int slept = 0;
            while (_running && slept < interval)
            {
                Thread.Sleep(Math.Min(100, interval - slept));
                slept += 100;
            }
        }

        private void SleepRetry()
        {
            int slept = 0;
            while (_running && slept < 3000)
            {
                Thread.Sleep(100);
                slept += 100;
            }
        }
    }

    internal sealed class OpcUaGateway : IDisposable
    {
        private readonly OpcUaGatewaySettings _settings;
        private readonly Func<PlcTag[]> _tags;
        private readonly Action<string, string> _log;
        private readonly GatewayStatus _status = new GatewayStatus { Name = "OPC UA" };
        private readonly object _lock = new object();
        private ApplicationInstance _application;
        private SlmpOpcUaServer _server;

        public OpcUaGateway(OpcUaGatewaySettings settings, Func<PlcTag[]> tags, Action<string, string> log)
        {
            _settings = settings ?? new OpcUaGatewaySettings();
            _tags = tags ?? (() => new PlcTag[0]);
            _log = log;
            _status.Enabled = _settings.Enabled;
            _status.Endpoint = _settings.EndpointUrl;
            _status.Message = _settings.Enabled ? "Starting" : "Disabled";
        }

        public void Start()
        {
            if (!_settings.Enabled) return;
            try
            {
                var configuration = BuildConfiguration();
                _application = new ApplicationInstance((ITelemetryContext)null)
                {
                    ApplicationName = "SLMP Studio Runtime",
                    ApplicationType = ApplicationType.Server,
                    ApplicationConfiguration = configuration
                };

                try
                {
                    _application.CheckApplicationInstanceCertificatesAsync(false, null, CancellationToken.None).GetAwaiter().GetResult();
                }
                catch
                {
                    // SecurityPolicy=None remains available even when certificate auto-creation is unavailable.
                }

                _server = new SlmpOpcUaServer(NamespaceUri, _tags);
                _application.StartAsync(_server).GetAwaiter().GetResult();
                SetStatus(true, "Serving tags under Objects/SLMP", null);
                if (_log != null) _log("Gateway", "OPC UA listening on " + _settings.EndpointUrl);
            }
            catch (Exception ex)
            {
                SetStatus(false, "Start failed", ex.Message);
                if (_log != null) _log("Gateway", "OPC UA: " + ex.Message);
            }
        }

        public GatewayStatus Snapshot()
        {
            lock (_lock)
            {
                return new GatewayStatus
                {
                    Name = _status.Name,
                    Enabled = _status.Enabled,
                    Running = _status.Running,
                    Endpoint = _status.Endpoint,
                    Message = _status.Message,
                    LastPublish = _status.LastPublish,
                    PublishCount = _server == null ? _status.PublishCount : _server.ValueUpdateCount,
                    LastError = _status.LastError
                };
            }
        }

        public void Dispose()
        {
            try
            {
                if (_application != null) _application.StopAsync().GetAwaiter().GetResult();
            }
            catch { }
            try
            {
                if (_server != null) _server.Dispose();
            }
            catch { }
            _application = null;
            _server = null;
            SetStatus(false, _settings.Enabled ? "Stopped" : "Disabled", null);
        }

        private ApplicationConfiguration BuildConfiguration()
        {
            string endpoint = string.IsNullOrWhiteSpace(_settings.EndpointUrl)
                ? "opc.tcp://localhost:4840/SlmpStudio"
                : _settings.EndpointUrl.Trim();
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string pki = Path.Combine(baseDir, "runtime-data", "opcua", "pki");
            string host = Dns.GetHostName();

            var configuration = new ApplicationConfiguration
            {
                ApplicationName = "SLMP Studio Runtime",
                ApplicationUri = "urn:" + host + ":SlmpStudio.Runtime",
                ProductUri = "urn:slmpstudio:runtime",
                ApplicationType = ApplicationType.Server,
                ServerConfiguration = new ServerConfiguration
                {
                    BaseAddresses = new StringCollection { endpoint },
                    SecurityPolicies = new ServerSecurityPolicyCollection
                    {
                        new ServerSecurityPolicy
                        {
                            SecurityMode = MessageSecurityMode.None,
                            SecurityPolicyUri = SecurityPolicies.None
                        }
                    },
                    UserTokenPolicies = new UserTokenPolicyCollection
                    {
                        new UserTokenPolicy(UserTokenType.Anonymous)
                    },
                    DiagnosticsEnabled = false
                },
                SecurityConfiguration = new SecurityConfiguration
                {
                    ApplicationCertificate = new CertificateIdentifier
                    {
                        StoreType = CertificateStoreType.Directory,
                        StorePath = Path.Combine(pki, "own"),
                        SubjectName = "CN=SLMP Studio Runtime, O=SLMP Studio"
                    },
                    TrustedIssuerCertificates = new CertificateTrustList
                    {
                        StoreType = CertificateStoreType.Directory,
                        StorePath = Path.Combine(pki, "issuer")
                    },
                    TrustedPeerCertificates = new CertificateTrustList
                    {
                        StoreType = CertificateStoreType.Directory,
                        StorePath = Path.Combine(pki, "trusted")
                    },
                    RejectedCertificateStore = new CertificateStoreIdentifier
                    {
                        StoreType = CertificateStoreType.Directory,
                        StorePath = Path.Combine(pki, "rejected")
                    },
                    AutoAcceptUntrustedCertificates = true,
                    AddAppCertToTrustedStore = true,
                    MinimumCertificateKeySize = 1024
                },
                TransportConfigurations = new TransportConfigurationCollection(),
                TransportQuotas = new TransportQuotas
                {
                    OperationTimeout = 15000,
                    MaxStringLength = 1024 * 1024,
                    MaxByteStringLength = 1024 * 1024,
                    MaxArrayLength = 65535,
                    MaxMessageSize = 4 * 1024 * 1024,
                    MaxBufferSize = 65535,
                    ChannelLifetime = 300000,
                    SecurityTokenLifetime = 3600000
                },
                ClientConfiguration = new ClientConfiguration(),
                TraceConfiguration = new TraceConfiguration()
            };

            Directory.CreateDirectory(Path.Combine(pki, "own"));
            Directory.CreateDirectory(Path.Combine(pki, "issuer"));
            Directory.CreateDirectory(Path.Combine(pki, "trusted"));
            Directory.CreateDirectory(Path.Combine(pki, "rejected"));
            configuration.ValidateAsync(ApplicationType.Server, CancellationToken.None).GetAwaiter().GetResult();
            return configuration;
        }

        private string NamespaceUri
        {
            get
            {
                return string.IsNullOrWhiteSpace(_settings.NamespaceUri)
                    ? "urn:slmpstudio:runtime"
                    : _settings.NamespaceUri.Trim();
            }
        }

        private void SetStatus(bool running, string message, string error)
        {
            lock (_lock)
            {
                _status.Running = running;
                _status.Message = message ?? "";
                _status.LastError = error;
                _status.LastPublish = DateTime.Now;
            }
        }

        private sealed class SlmpOpcUaServer : StandardServer
        {
            private readonly string _namespaceUri;
            private readonly Func<PlcTag[]> _tags;
            private SlmpNodeManager _nodeManager;

            public SlmpOpcUaServer(string namespaceUri, Func<PlcTag[]> tags)
            {
                _namespaceUri = namespaceUri;
                _tags = tags;
            }

            public long ValueUpdateCount
            {
                get { return _nodeManager == null ? 0 : _nodeManager.ValueUpdateCount; }
            }

            protected override MasterNodeManager CreateMasterNodeManager(IServerInternal server, ApplicationConfiguration configuration)
            {
                _nodeManager = new SlmpNodeManager(server, configuration, _namespaceUri, _tags);
                return new MasterNodeManager(server, configuration, null, new INodeManager[] { _nodeManager });
            }
        }

        private sealed class SlmpNodeManager : CustomNodeManager2
        {
            private readonly string _namespaceUri;
            private readonly Func<PlcTag[]> _tags;
            private readonly Dictionary<string, FolderState> _plcFolders = new Dictionary<string, FolderState>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, BaseDataVariableState> _variables = new Dictionary<string, BaseDataVariableState>(StringComparer.OrdinalIgnoreCase);
            private FolderState _root;
            private Timer _timer;
            private long _valueUpdateCount;

            public SlmpNodeManager(IServerInternal server, ApplicationConfiguration configuration, string namespaceUri, Func<PlcTag[]> tags)
                : base(server, configuration, new[] { namespaceUri })
            {
                _namespaceUri = namespaceUri;
                _tags = tags;
                SystemContext.NodeIdFactory = this;
            }

            public long ValueUpdateCount
            {
                get { return Interlocked.Read(ref _valueUpdateCount); }
            }

            public override void CreateAddressSpace(IDictionary<NodeId, IList<IReference>> externalReferences)
            {
                lock (Lock)
                {
                    _root = CreateFolder(null, "SLMP", "SLMP");
                    _root.AddReference(ReferenceTypeIds.Organizes, true, ObjectIds.ObjectsFolder);

                    IList<IReference> refs;
                    if (!externalReferences.TryGetValue(ObjectIds.ObjectsFolder, out refs))
                    {
                        refs = new List<IReference>();
                        externalReferences[ObjectIds.ObjectsFolder] = refs;
                    }
                    refs.Add(new NodeStateReference(ReferenceTypeIds.Organizes, false, _root.NodeId));
                    AddPredefinedNode(SystemContext, _root);

                    RefreshValues(null);
                    _timer = new Timer(RefreshValues, null, 500, 500);
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _timer != null)
                {
                    _timer.Dispose();
                    _timer = null;
                }
                base.Dispose(disposing);
            }

            private void RefreshValues(object state)
            {
                PlcTag[] tags;
                try { tags = _tags() ?? new PlcTag[0]; }
                catch { return; }

                lock (Lock)
                {
                    foreach (var tag in tags)
                    {
                        if (tag == null) continue;
                        var variable = EnsureVariable(tag);
                        UpdateVariable(variable, tag);
                    }
                }
            }

            private BaseDataVariableState EnsureVariable(PlcTag tag)
            {
                string plc = NormPlc(tag.PlcName);
                string displayName = string.IsNullOrWhiteSpace(tag.Name) ? (tag.Address ?? "") : tag.Name.Trim();
                string address = tag.Address ?? "";
                string key = plc + "|" + displayName + "|" + address + "|" + tag.Type;

                BaseDataVariableState variable;
                if (_variables.TryGetValue(key, out variable)) return variable;

                var plcFolder = EnsurePlcFolder(plc);
                variable = new BaseDataVariableState(plcFolder)
                {
                    NodeId = new NodeId("SLMP/" + NodePart(plc) + "/" + NodePart(displayName) + "/" + NodePart(address) + "/" + tag.Type, NamespaceIndex),
                    BrowseName = new QualifiedName(displayName, NamespaceIndex),
                    DisplayName = displayName,
                    Description = tag.Description ?? "",
                    TypeDefinitionId = VariableTypeIds.BaseDataVariableType,
                    ReferenceTypeId = ReferenceTypeIds.Organizes,
                    DataType = OpcDataType(tag.Type),
                    ValueRank = ValueRanks.Scalar,
                    AccessLevel = AccessLevels.CurrentRead,
                    UserAccessLevel = AccessLevels.CurrentRead,
                    Historizing = false
                };
                plcFolder.AddChild(variable);
                AddPredefinedNode(SystemContext, variable);
                _variables[key] = variable;
                return variable;
            }

            private FolderState EnsurePlcFolder(string plc)
            {
                FolderState folder;
                if (_plcFolders.TryGetValue(plc, out folder)) return folder;

                folder = CreateFolder(_root, "SLMP/" + NodePart(plc), plc);
                _root.AddChild(folder);
                AddPredefinedNode(SystemContext, folder);
                _plcFolders[plc] = folder;
                return folder;
            }

            private FolderState CreateFolder(NodeState parent, string nodeId, string name)
            {
                return new FolderState(parent)
                {
                    NodeId = new NodeId(nodeId, NamespaceIndex),
                    BrowseName = new QualifiedName(name, NamespaceIndex),
                    DisplayName = name,
                    TypeDefinitionId = ObjectTypeIds.FolderType,
                    ReferenceTypeId = ReferenceTypeIds.Organizes,
                    EventNotifier = EventNotifiers.None
                };
            }

            private void UpdateVariable(BaseDataVariableState variable, PlcTag tag)
            {
                variable.Value = OpcValue(tag.Type, tag.Value);
                variable.StatusCode = tag.Ok ? StatusCodes.Good : StatusCodes.BadWaitingForInitialData;
                variable.Timestamp = tag.Timestamp == default(DateTime) ? DateTime.UtcNow : tag.Timestamp.ToUniversalTime();
                variable.ClearChangeMasks(SystemContext, false);
                Interlocked.Increment(ref _valueUpdateCount);
            }

            private static NodeId OpcDataType(MitsubishiSlmp.DataType type)
            {
                switch (type)
                {
                    case MitsubishiSlmp.DataType.Bool:
                        return DataTypeIds.Boolean;
                    case MitsubishiSlmp.DataType.Int16:
                        return DataTypeIds.Int16;
                    case MitsubishiSlmp.DataType.UInt16:
                        return DataTypeIds.UInt16;
                    case MitsubishiSlmp.DataType.Int32:
                        return DataTypeIds.Int32;
                    case MitsubishiSlmp.DataType.Real:
                        return DataTypeIds.Float;
                    case MitsubishiSlmp.DataType.Str:
                        return DataTypeIds.String;
                    default:
                        return DataTypeIds.String;
                }
            }

            private static object OpcValue(MitsubishiSlmp.DataType type, object value)
            {
                try
                {
                    switch (type)
                    {
                        case MitsubishiSlmp.DataType.Bool:
                            return ToBool(value);
                        case MitsubishiSlmp.DataType.Int16:
                            return value == null ? (short)0 : Convert.ToInt16(value, CultureInfo.InvariantCulture);
                        case MitsubishiSlmp.DataType.UInt16:
                            return value == null ? (ushort)0 : Convert.ToUInt16(value, CultureInfo.InvariantCulture);
                        case MitsubishiSlmp.DataType.Int32:
                            return value == null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
                        case MitsubishiSlmp.DataType.Real:
                            return value == null ? 0f : Convert.ToSingle(value, CultureInfo.InvariantCulture);
                        case MitsubishiSlmp.DataType.Str:
                            return value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture);
                        default:
                            return value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture);
                    }
                }
                catch
                {
                    return type == MitsubishiSlmp.DataType.Bool ? (object)false : "";
                }
            }

            private static bool ToBool(object value)
            {
                if (value == null) return false;
                if (value is bool) return (bool)value;
                string text = Convert.ToString(value, CultureInfo.InvariantCulture).Trim();
                return text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase) || text.Equals("on", StringComparison.OrdinalIgnoreCase) || text == "開";
            }

            private static string NormPlc(string text)
            {
                return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
            }

            private static string NodePart(string text)
            {
                text = string.IsNullOrWhiteSpace(text) ? "unnamed" : text.Trim();
                return text.Replace("\\", "_").Replace("/", "_").Replace(":", "_").Replace("|", "_");
            }
        }
    }
}
