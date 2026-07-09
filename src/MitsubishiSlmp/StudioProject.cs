using System.Collections.Generic;

namespace MitsubishiSlmp
{
    public sealed class PlcConnectionSettings
    {
        public string Name { get; set; }
        public string Ip { get; set; }
        public int Port { get; set; }
        public PlcSeries Series { get; set; }
        public FrameType Frame { get; set; }
        public bool UsePingBeforeConnect { get; set; }
        public bool Enabled { get; set; }

        public PlcConnectionSettings()
        {
            Name = "PLC1";
            Ip = "192.168.1.4";
            Port = 2050;
            Series = PlcSeries.Fx5u;
            Frame = FrameType.Binary;
            Enabled = true;
        }
    }

    public sealed class ManualPoint
    {
        public string PlcName { get; set; }
        public string Device { get; set; }
        public string Number { get; set; }
        public string Bit { get; set; }
        public DataType Type { get; set; }
        public string Value { get; set; }

        public ManualPoint()
        {
            PlcName = "PLC1";
            Device = "D";
            Number = "0";
            Bit = "";
            Type = DataType.Int16;
            Value = "";
        }
    }

    public sealed class IoListBlockSetting
    {
        public bool Enabled { get; set; }
        public string PlcName { get; set; }
        public string Device { get; set; }
        public string Start { get; set; }
        public int Count { get; set; }
        public string Title { get; set; }

        public IoListBlockSetting()
        {
            Enabled = true;
            PlcName = "PLC1";
            Device = "X";
            Start = "0";
            Count = 32;
            Title = "";
        }
    }

    public sealed class StudioProject
    {
        public int FormatVersion { get; set; }
        public string ProjectName { get; set; }
        public string ProfileId { get; set; }
        public MySqlSettings MySql { get; set; }
        public SecuritySettings Security { get; set; }
        public GatewaySettings Gateways { get; set; }
        public StoreForwardSettings StoreForward { get; set; }
        public PlcConnectionSettings Connection { get; set; }
        public List<PlcConnectionSettings> Connections { get; private set; }
        public List<PlcTag> Tags { get; private set; }
        public List<ScenarioRule> ScenarioRules { get; private set; }
        public List<AlarmRule> AlarmRules { get; private set; }
        public List<ManualPoint> ManualPoints { get; private set; }
        public List<IoListBlockSetting> IoListBlocks { get; private set; }

        public StudioProject()
        {
            FormatVersion = 1;
            ProjectName = "新專案";
            ProfileId = "FX5U";
            Connection = new PlcConnectionSettings();
            Connections = new List<PlcConnectionSettings>();
            Tags = new List<PlcTag>();
            ScenarioRules = new List<ScenarioRule>();
            AlarmRules = new List<AlarmRule>();
            ManualPoints = new List<ManualPoint>();
            IoListBlocks = new List<IoListBlockSetting>();
            MySql = new MySqlSettings();
            Security = new SecuritySettings();
            Gateways = new GatewaySettings();
            StoreForward = new StoreForwardSettings();
        }
    }

    public sealed class MySqlSettings
    {
        public string Host { get; set; }
        public int Port { get; set; }
        public string User { get; set; }
        public string Password { get; set; }
        public string Database { get; set; }
        public bool Enabled { get; set; }

        public MySqlSettings()
        {
            Host = "127.0.0.1";
            Port = 3306;
            User = "root";
            Password = "";
            Database = "slmp_studio_test";
            Enabled = false;
        }
    }

    public sealed class SecuritySettings
    {
        public bool Enabled { get; set; }
        public List<UserAccount> Users { get; private set; }

        public SecuritySettings()
        {
            Enabled = false;
            Users = new List<UserAccount>();
        }
    }

    public sealed class UserAccount
    {
        public string UserName { get; set; }
        public string DisplayName { get; set; }
        public string Role { get; set; }
        public string ApiToken { get; set; }
        public bool Enabled { get; set; }

        public UserAccount()
        {
            Role = "Viewer";
            Enabled = true;
        }
    }

    public sealed class GatewaySettings
    {
        public MqttSparkplugSettings MqttSparkplug { get; set; }
        public OpcUaGatewaySettings OpcUa { get; set; }

        public GatewaySettings()
        {
            MqttSparkplug = new MqttSparkplugSettings();
            OpcUa = new OpcUaGatewaySettings();
        }
    }

    public sealed class StoreForwardSettings
    {
        public bool Enabled { get; set; }
        public string Directory { get; set; }
        public int RetryIntervalMs { get; set; }
        public int MaxDrainBatch { get; set; }

        public StoreForwardSettings()
        {
            Enabled = true;
            Directory = "runtime-data\\store-forward";
            RetryIntervalMs = 5000;
            MaxDrainBatch = 200;
        }
    }

    public sealed class MqttSparkplugSettings
    {
        public bool Enabled { get; set; }
        public string Host { get; set; }
        public int Port { get; set; }
        public string ClientId { get; set; }
        public string GroupId { get; set; }
        public string EdgeNodeId { get; set; }
        public string DeviceId { get; set; }
        public string UserName { get; set; }
        public string Password { get; set; }
        public bool AcceptCommands { get; set; }
        public int PublishIntervalMs { get; set; }

        public MqttSparkplugSettings()
        {
            Host = "127.0.0.1";
            Port = 1883;
            ClientId = "SlmpStudioRuntime";
            GroupId = "SLMP";
            EdgeNodeId = "Runtime";
            DeviceId = "";
            AcceptCommands = false;
            PublishIntervalMs = 1000;
        }
    }

    public sealed class OpcUaGatewaySettings
    {
        public bool Enabled { get; set; }
        public string EndpointUrl { get; set; }
        public string NamespaceUri { get; set; }

        public OpcUaGatewaySettings()
        {
            EndpointUrl = "opc.tcp://localhost:4840/SlmpStudio";
            NamespaceUri = "urn:slmpstudio:runtime";
        }
    }
}
