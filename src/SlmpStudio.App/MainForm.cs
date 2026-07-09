using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MitsubishiSlmp;

namespace SlmpStudio.App
{
    public class MainForm : Form
    {
        private SlmpClient _client;
        private PollingMonitor _monitor;
        private ScenarioEngine _scenarioEngine;
        private readonly List<PlcConnectionSettings> _plcConnections = new List<PlcConnectionSettings>();
        private readonly Dictionary<string, SlmpClient> _clients = new Dictionary<string, SlmpClient>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PollingMonitor> _monitors = new Dictionary<string, PollingMonitor>(StringComparer.OrdinalIgnoreCase);
        private readonly List<PlcTag> _tags = new List<PlcTag>();
        private readonly List<ScenarioRule> _scenarioRules = new List<ScenarioRule>();
        private readonly List<AlarmRule> _alarmRules = new List<AlarmRule>();
        private string _currentProjectPath;
        private MySqlSettings _mySqlSettings = new MySqlSettings();
        private SecuritySettings _securitySettings = new SecuritySettings();
        private GatewaySettings _gatewaySettings = new GatewaySettings();
        private StoreForwardSettings _storeForwardSettings = new StoreForwardSettings();
        private MySqlDataRecorder _dbRecorder;
        private bool _loggingAuditToDb;

        // 連線列
        private TextBox _txtIp, _txtPort;
        private ComboBox _cmbSeries, _cmbFrame;
        private CheckBox _chkPing;
        private Button _btnConnect;
        private Label _lblStatus;

        // 多 PLC
        private DataGridView _plcGrid;
        private TextBox _txtPlcName, _txtPlcIp, _txtPlcPort;
        private ComboBox _cmbPlcSeries, _cmbPlcFrame;
        private CheckBox _chkPlcPing, _chkPlcEnabled;
        private Button _btnPlcAdd, _btnPlcDel, _btnPlcApply, _btnPlcConnectAll, _btnPlcDisconnectAll;

        // 監控
        private DataGridView _grid;
        private TextBox _txtProjectName, _txtTagName, _txtTagAddr, _txtTagDesc;
        private ComboBox _cmbTagPlc, _cmbTagType, _cmbTagCategory;
        private CheckBox _chkTagWritable;
        private NumericUpDown _numStrWords, _numInterval;
        private Button _btnProjectNew, _btnProjectOpen, _btnProjectSave, _btnProjectSaveAs, _btnValidateProject;
        private Button _btnAddTag, _btnDelTag, _btnStart, _btnStop, _btnSave, _btnLoad;

        // 曲線圖
        private TrendChart _chart;
        private NumericUpDown _numWindow;
        private CheckBox _chkPause;
        private System.Windows.Forms.Timer _chartTimer;

        // 手動讀寫
        private DataGridView _manualGrid;
        private Button _btnManualAdd, _btnManualDel, _btnManualRead, _btnManualWrite, _btnManualReadAll, _btnManualWriteAll;
        private Label _lblRwResult;

        // IO LIST
        private DataGridView _ioBlockGrid, _ioListGrid;
        private ComboBox _cmbIoPlc, _cmbIoDevice;
        private TextBox _txtIoStart, _txtIoTitle;
        private NumericUpDown _numIoCount, _numIoInterval;
        private Button _btnIoAddBlock, _btnIoDefaults, _btnIoRemoveBlock, _btnIoBuild, _btnIoReadOnce, _btnIoStart, _btnIoStop, _btnIoExport;
        private Label _lblIoStatus;
        private System.Windows.Forms.Timer _ioTimer;
        private readonly List<IoListPoint> _ioListPoints = new List<IoListPoint>();
        private bool _ioRefreshing;

        // 劇本控制
        private DataGridView _scenarioGrid;
        private ScenarioCanvas _scenarioCanvas;
        private ListBox _scenarioToolbox;
        private Label _lblCanvasSelection;
        private TextBox _txtRuleName, _txtTriggerAddr, _txtTriggerValue, _txtActionAddr, _txtActionValue;
        private ComboBox _cmbTriggerPlc, _cmbTriggerType, _cmbTriggerMode, _cmbActionPlc, _cmbActionType;
        private NumericUpDown _numScenarioDelay;
        private CheckBox _chkRuleEnabled;
        private CheckBox _chkScenarioSimulation;
        private Button _btnAddRule, _btnDelRule, _btnSaveRules, _btnLoadRules, _btnValidateRules, _btnSimulateRule;
        private Button _btnApplyNode, _btnClearCanvas, _btnDeleteNode;

        // 原始報文
        private TextBox _txtRawSend, _txtRawResp;
        private NumericUpDown _numRawLen;

        // 通訊診斷
        private TextBox _txtDiagIp, _txtDiagPort, _txtDiagAddress, _txtDiagSummary, _txtDiagRawSend, _txtDiagRawResp, _txtDiagAdvice;
        private ComboBox _cmbDiagSeries;
        private NumericUpDown _numDiagTimeout;
        private Button _btnDiagFromTop, _btnDiagRun, _btnDiagClear;
        private DataGridView _diagGrid;
        private Label _lblDiagStatus;

        // MySQL / 配方
        private TextBox _txtDbHost, _txtDbPort, _txtDbUser, _txtDbPassword, _txtDbName, _txtRecipeName;
        private CheckBox _chkDbEnabled;
        private Button _btnDbTest, _btnDbInit, _btnRecipeSaveManual, _btnRecipeWritePlc;

        // 日誌
        private TextBox _txtLog;
        private Label _lblStatusLeft, _lblStatusCenter, _lblStatusRight;

        private sealed class IoListPoint
        {
            public int BlockId;
            public int RowIndex;
            public string PlcName;
            public string Device;
            public string Address;
            public int Number;
            public int Offset;
            public bool IsBit;
        }

        private sealed class ProbeResult
        {
            public bool Ok;
            public int ElapsedMs;
            public string Message;

            public ProbeResult()
            {
                Message = "";
            }
        }

        private sealed class FrameProbeResult
        {
            public FrameType Frame;
            public bool ConnectOk;
            public int ConnectMs;
            public string ConnectMessage;
            public SlmpDiagnosticResult Slmp;

            public FrameProbeResult()
            {
                ConnectMessage = "";
                Slmp = new SlmpDiagnosticResult();
            }
        }

        private sealed class CommunicationDiagnosticReport
        {
            public ProbeResult Ping = new ProbeResult();
            public ProbeResult Tcp = new ProbeResult();
            public FrameProbeResult Binary = new FrameProbeResult { Frame = FrameType.Binary };
            public FrameProbeResult Ascii = new FrameProbeResult { Frame = FrameType.Ascii };
            public string Summary = "";
            public string Advice = "";
        }

        public MainForm()
        {
            Text = "Mitsubishi SLMP Studio";
            Width = 1220;
            Height = 820;
            MinimumSize = new Size(1060, 720);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F);
            _plcConnections.Add(new PlcConnectionSettings());
            _dbRecorder = new MySqlDataRecorder(_mySqlSettings);
            BuildUi();
            ApplyTheme(this);
            SetStatus(false);
            UpdateStatusSummary();
            FormClosing += delegate { StopMonitorSafe(); CloseAllClients(); };
        }

        // =========================================================
        //  UI 建構
        // =========================================================
        private void BuildUi()
        {
            var header = new HeaderPanel { Dock = DockStyle.Top };
            var top = BuildConnectionBar();
            top.Dock = DockStyle.Top;

            var tabs = new ModernTabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildPlcTab());
            tabs.TabPages.Add(BuildDiagnosticsTab());
            tabs.TabPages.Add(BuildIoListTab());
            tabs.TabPages.Add(BuildMonitorTab());
            tabs.TabPages.Add(BuildTrendTab());
            tabs.TabPages.Add(BuildScenarioTab());
            tabs.TabPages.Add(BuildManualTab());
            tabs.TabPages.Add(BuildDatabaseTab());
            tabs.TabPages.Add(BuildRawTab());

            _chartTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _chartTimer.Tick += ChartTimer_Tick;
            _ioTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _ioTimer.Tick += IoTimer_Tick;

            var logPanel = BuildLogPanel();
            logPanel.Dock = DockStyle.Bottom;

            var status = BuildStatusBar();
            status.Dock = DockStyle.Bottom;

            Controls.Add(tabs);
            Controls.Add(logPanel);
            Controls.Add(status);
            Controls.Add(top);
            Controls.Add(header);
        }

        private Control BuildConnectionBar()
        {
            var panel = new Panel { Height = 58, Padding = new Padding(12, 10, 12, 8), BackColor = UiPalette.PanelBack };
            int x = 14;
            panel.Controls.Add(MakeLabel("PLC IP", ref x, 48, 20));
            _txtIp = MakeText("192.168.1.4", ref x, 124, 17);
            panel.Controls.Add(_txtIp);
            panel.Controls.Add(MakeLabel("Port", ref x, 36, 20));
            _txtPort = MakeText("2050", ref x, 62, 17);
            panel.Controls.Add(_txtPort);

            panel.Controls.Add(MakeLabel("系列", ref x, 34, 20));
            _cmbSeries = MakeCombo(new object[] { "FX5U", "Q/R/L" }, ref x, 78, 17);
            panel.Controls.Add(_cmbSeries);

            panel.Controls.Add(MakeLabel("幀", ref x, 24, 20));
            _cmbFrame = MakeCombo(new object[] { "Binary", "ASCII" }, ref x, 86, 17);
            panel.Controls.Add(_cmbFrame);

            _chkPing = new CheckBox { Text = "Ping", Left = x + 4, Top = 20, Width = 62, Checked = false };
            panel.Controls.Add(_chkPing);
            x += 74;

            _btnConnect = new Button { Text = "連線", Left = x, Top = 14, Width = 92, Height = 32 };
            _btnConnect.Click += BtnConnect_Click;
            x += 104;
            panel.Controls.Add(_btnConnect);

            _lblStatus = new Label { Text = "● 未連線", Left = x + 8, Top = 20, Width = 200, ForeColor = Color.Gray, AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            panel.Controls.Add(_lblStatus);
            return panel;
        }

        private Control BuildLogPanel()
        {
            var panel = new Panel { Height = 124, Padding = new Padding(10, 4, 10, 10), BackColor = UiPalette.AppBack };
            var title = new Label { Text = "事件日誌", Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = UiPalette.Text };
            _txtLog = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                BackColor = UiPalette.Surface,
                Font = new Font("Consolas", 9F),
                BorderStyle = BorderStyle.FixedSingle
            };
            panel.Controls.Add(_txtLog);
            panel.Controls.Add(title);
            return panel;
        }

        private Control BuildStatusBar()
        {
            var panel = new StatusLine { Padding = new Padding(10, 3, 10, 0) };
            _lblStatusLeft = new Label { Text = "Ready", Left = 12, Top = 5, Width = 260, Height = 18, ForeColor = UiPalette.Muted };
            _lblStatusCenter = new Label { Text = "Tags: 0", Left = 300, Top = 5, Width = 180, Height = 18, ForeColor = UiPalette.Muted };
            _lblStatusRight = new Label { Text = "Rules: 0", Left = 500, Top = 5, Width = 180, Height = 18, ForeColor = UiPalette.Muted };
            panel.Controls.Add(_lblStatusLeft);
            panel.Controls.Add(_lblStatusCenter);
            panel.Controls.Add(_lblStatusRight);
            return panel;
        }

        private TabPage BuildPlcTab()
        {
            var page = new TabPage("PLC 連線") { Padding = new Padding(8) };

            var edit = new Panel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(0, 6, 0, 6) };
            int x = 0;
            edit.Controls.Add(MakeLabel("名稱", ref x, 32));
            _txtPlcName = MakeText("PLC1", ref x, 82); edit.Controls.Add(_txtPlcName);
            edit.Controls.Add(MakeLabel("IP", ref x, 20));
            _txtPlcIp = MakeText("192.168.1.4", ref x, 116); edit.Controls.Add(_txtPlcIp);
            edit.Controls.Add(MakeLabel("Port", ref x, 36));
            _txtPlcPort = MakeText("2050", ref x, 58); edit.Controls.Add(_txtPlcPort);
            edit.Controls.Add(MakeLabel("系列", ref x, 34));
            _cmbPlcSeries = MakeCombo(new object[] { "FX5U", "Q/R/L" }, ref x, 78); edit.Controls.Add(_cmbPlcSeries);
            edit.Controls.Add(MakeLabel("幀", ref x, 24));
            _cmbPlcFrame = MakeCombo(new object[] { "Binary", "ASCII" }, ref x, 82); edit.Controls.Add(_cmbPlcFrame);
            _chkPlcPing = new CheckBox { Text = "Ping", Left = x, Top = 10, Width = 58 }; x += 62; edit.Controls.Add(_chkPlcPing);
            _chkPlcEnabled = new CheckBox { Text = "啟用", Left = x, Top = 10, Width = 58, Checked = true }; x += 64; edit.Controls.Add(_chkPlcEnabled);
            _btnPlcAdd = new Button { Text = "加入/更新", Left = x, Top = 6, Width = 88, Height = 28 }; x += 96;
            _btnPlcAdd.Click += BtnPlcAdd_Click; edit.Controls.Add(_btnPlcAdd);
            _btnPlcDel = new Button { Text = "移除", Left = x, Top = 6, Width = 68, Height = 28 }; x += 76;
            _btnPlcDel.Click += BtnPlcDel_Click; edit.Controls.Add(_btnPlcDel);
            _btnPlcApply = new Button { Text = "套用表格", Left = x, Top = 6, Width = 82, Height = 28 }; x += 90;
            _btnPlcApply.Click += delegate { ReadPlcGridIntoConnections(); RefreshPlcChoices(); Log("PLC 表格已套用"); };
            edit.Controls.Add(_btnPlcApply);
            _btnPlcConnectAll = new Button { Text = "連線全部", Left = x, Top = 6, Width = 82, Height = 28 }; x += 90;
            _btnPlcConnectAll.Click += delegate { ConnectAllPlcs(); };
            edit.Controls.Add(_btnPlcConnectAll);
            _btnPlcDisconnectAll = new Button { Text = "中斷全部", Left = x, Top = 6, Width = 82, Height = 28 };
            _btnPlcDisconnectAll.Click += delegate { StopMonitorSafe(); CloseAllClients(); SetStatus(false); Log("已中斷全部 PLC"); };
            edit.Controls.Add(_btnPlcDisconnectAll);

            _plcGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                GridColor = UiPalette.Border
            };
            _plcGrid.Columns.Add("Name", "名稱");
            _plcGrid.Columns.Add("Ip", "IP");
            _plcGrid.Columns.Add("Port", "Port");
            var series = new DataGridViewComboBoxColumn { Name = "Series", HeaderText = "系列", DataSource = new object[] { "FX5U", "Q/R/L" }, FlatStyle = FlatStyle.Flat };
            var frame = new DataGridViewComboBoxColumn { Name = "Frame", HeaderText = "幀", DataSource = new object[] { "Binary", "ASCII" }, FlatStyle = FlatStyle.Flat };
            var ping = new DataGridViewCheckBoxColumn { Name = "Ping", HeaderText = "Ping" };
            var enabled = new DataGridViewCheckBoxColumn { Name = "Enabled", HeaderText = "啟用" };
            _plcGrid.Columns.Add(series);
            _plcGrid.Columns.Add(frame);
            _plcGrid.Columns.Add(ping);
            _plcGrid.Columns.Add(enabled);
            _plcGrid.Columns.Add("Status", "狀態");
            _plcGrid.Columns["Name"].FillWeight = 75;
            _plcGrid.Columns["Ip"].FillWeight = 105;
            _plcGrid.Columns["Port"].FillWeight = 55;
            _plcGrid.Columns["Series"].FillWeight = 70;
            _plcGrid.Columns["Frame"].FillWeight = 70;
            _plcGrid.Columns["Ping"].FillWeight = 45;
            _plcGrid.Columns["Enabled"].FillWeight = 45;
            _plcGrid.Columns["Status"].FillWeight = 120;
            _plcGrid.CellDoubleClick += PlcGrid_CellDoubleClick;
            _plcGrid.DataError += delegate { };

            page.Controls.Add(_plcGrid);
            page.Controls.Add(edit);
            RefreshPlcGrid();
            return page;
        }

        private TabPage BuildDiagnosticsTab()
        {
            var page = new TabPage("通訊診斷") { Padding = new Padding(8) };

            var top = new Panel { Dock = DockStyle.Top, Height = 104, Padding = new Padding(0, 4, 0, 8) };
            int x = 0;
            top.Controls.Add(MakeLabel("IP", ref x, 22, 12));
            _txtDiagIp = MakeText("192.168.1.4", ref x, 124, 9);
            top.Controls.Add(_txtDiagIp);
            top.Controls.Add(MakeLabel("Port", ref x, 36, 12));
            _txtDiagPort = MakeText("2050", ref x, 62, 9);
            top.Controls.Add(_txtDiagPort);
            top.Controls.Add(MakeLabel("系列", ref x, 34, 12));
            _cmbDiagSeries = MakeCombo(new object[] { "FX5U", "Q/R/L" }, ref x, 78, 9);
            top.Controls.Add(_cmbDiagSeries);
            top.Controls.Add(MakeLabel("測試位址", ref x, 58, 12));
            _txtDiagAddress = MakeText("D0", ref x, 78, 9);
            top.Controls.Add(_txtDiagAddress);
            top.Controls.Add(MakeLabel("Timeout", ref x, 54, 12));
            _numDiagTimeout = new NumericUpDown { Left = x, Top = 9, Width = 72, Minimum = 100, Maximum = 10000, Increment = 100, Value = 1500 };
            x += 80;
            top.Controls.Add(_numDiagTimeout);
            _btnDiagFromTop = new Button { Text = "帶入上方設定", Left = x, Top = 7, Width = 104, Height = 30 };
            _btnDiagFromTop.Click += BtnDiagFromTop_Click;
            x += 112;
            top.Controls.Add(_btnDiagFromTop);
            _btnDiagRun = new Button { Text = "開始診斷", Left = x, Top = 7, Width = 86, Height = 30 };
            _btnDiagRun.Click += BtnDiagRun_Click;
            x += 94;
            top.Controls.Add(_btnDiagRun);
            _btnDiagClear = new Button { Text = "清除", Left = x, Top = 7, Width = 68, Height = 30 };
            _btnDiagClear.Click += delegate { ClearDiagnostics(); };
            top.Controls.Add(_btnDiagClear);

            _lblDiagStatus = new Label
            {
                Left = 0,
                Top = 48,
                Width = 760,
                Height = 22,
                Text = "輸入 PLC IP/Port 後按開始診斷，系統會自動測 Binary / ASCII",
                ForeColor = UiPalette.Muted,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            top.Controls.Add(_lblDiagStatus);

            _txtDiagSummary = new TextBox
            {
                Left = 0,
                Top = 72,
                Width = 1080,
                Height = 24,
                ReadOnly = true,
                Text = "尚未診斷"
            };
            top.Controls.Add(_txtDiagSummary);

            _diagGrid = new DataGridView
            {
                Dock = DockStyle.Top,
                Height = 132,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                GridColor = UiPalette.Border
            };
            _diagGrid.Columns.Add("Step", "項目");
            _diagGrid.Columns.Add("Binary", "Binary");
            _diagGrid.Columns.Add("Ascii", "ASCII");
            _diagGrid.Columns.Add("Meaning", "判斷");
            _diagGrid.Columns["Step"].FillWeight = 80;
            _diagGrid.Columns["Binary"].FillWeight = 115;
            _diagGrid.Columns["Ascii"].FillWeight = 115;
            _diagGrid.Columns["Meaning"].FillWeight = 230;

            var lower = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = 180,
                Panel1MinSize = 120,
                Panel2MinSize = 120
            };

            var rawPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                Padding = new Padding(0, 8, 0, 0)
            };
            rawPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            rawPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            rawPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            rawPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            rawPanel.Controls.Add(new Label { Text = "原始送出 HEX", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = UiPalette.Text }, 0, 0);
            rawPanel.Controls.Add(new Label { Text = "原始回應 HEX", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = UiPalette.Text }, 1, 0);
            _txtDiagRawSend = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9F) };
            _txtDiagRawResp = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9F) };
            rawPanel.Controls.Add(_txtDiagRawSend, 0, 1);
            rawPanel.Controls.Add(_txtDiagRawResp, 1, 1);

            _txtDiagAdvice = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Segoe UI", 9F),
                Text = "常見錯誤建議會顯示在這裡"
            };

            lower.Panel1.Controls.Add(rawPanel);
            lower.Panel2.Controls.Add(_txtDiagAdvice);

            page.Controls.Add(lower);
            page.Controls.Add(_diagGrid);
            page.Controls.Add(top);
            return page;
        }

        private TabPage BuildIoListTab()
        {
            var page = new TabPage("IO LIST") { Padding = new Padding(8) };

            var configPanel = new Panel { Dock = DockStyle.Top, Height = 176, Padding = new Padding(0, 0, 0, 8) };
            var add = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(0, 6, 0, 6) };
            int x = 0;
            add.Controls.Add(MakeLabel("PLC", ref x, 28));
            _cmbIoPlc = MakeCombo(PlcNameItems(), ref x, 76);
            add.Controls.Add(_cmbIoPlc);
            add.Controls.Add(MakeLabel("裝置", ref x, 34));
            _cmbIoDevice = MakeCombo(DeviceItems(), ref x, 76);
            add.Controls.Add(_cmbIoDevice);
            add.Controls.Add(MakeLabel("起始", ref x, 34));
            _txtIoStart = MakeText("0", ref x, 72);
            add.Controls.Add(_txtIoStart);
            add.Controls.Add(MakeLabel("點數", ref x, 34));
            _numIoCount = new NumericUpDown { Left = x, Top = 7, Width = 70, Minimum = 1, Maximum = 4096, Increment = 16, Value = 32 };
            x += 78;
            add.Controls.Add(_numIoCount);
            add.Controls.Add(MakeLabel("名稱", ref x, 34));
            _txtIoTitle = MakeText("Remote IO", ref x, 130);
            add.Controls.Add(_txtIoTitle);
            _btnIoAddBlock = new Button { Text = "加入區塊", Left = x, Top = 5, Width = 82, Height = 30 };
            _btnIoAddBlock.Click += BtnIoAddBlock_Click;
            x += 90;
            add.Controls.Add(_btnIoAddBlock);
            _btnIoDefaults = new Button { Text = "預設 X/Y/D/W", Left = x, Top = 5, Width = 104, Height = 30 };
            _btnIoDefaults.Click += delegate { AddDefaultIoBlockRows(true); BuildIoListRows(); };
            x += 112;
            add.Controls.Add(_btnIoDefaults);
            _btnIoRemoveBlock = new Button { Text = "移除區塊", Left = x, Top = 5, Width = 82, Height = 30 };
            _btnIoRemoveBlock.Click += BtnIoRemoveBlock_Click;
            add.Controls.Add(_btnIoRemoveBlock);

            _ioBlockGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                EditMode = DataGridViewEditMode.EditOnEnter,
                GridColor = UiPalette.Border
            };
            _ioBlockGrid.CurrentCellDirtyStateChanged += delegate
            {
                if (_ioBlockGrid.IsCurrentCellDirty)
                    _ioBlockGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _ioBlockGrid.DataError += delegate { };
            _ioBlockGrid.CellValueChanged += delegate { if (!_ioRefreshing) _lblIoStatus.Text = "設定已變更，請重新建立清單"; };

            var enabled = new DataGridViewCheckBoxColumn { Name = "Enabled", HeaderText = "啟用", FillWeight = 46 };
            var plc = new DataGridViewComboBoxColumn { Name = "Plc", HeaderText = "PLC", DataSource = PlcNameItems(), FillWeight = 70, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat };
            var device = new DataGridViewComboBoxColumn { Name = "Device", HeaderText = "裝置", DataSource = DeviceItems(), FillWeight = 58, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat };
            var start = new DataGridViewTextBoxColumn { Name = "Start", HeaderText = "起始", FillWeight = 62 };
            var count = new DataGridViewTextBoxColumn { Name = "Count", HeaderText = "點數", FillWeight = 56 };
            var title = new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "說明", FillWeight = 170 };
            _ioBlockGrid.Columns.AddRange(enabled, plc, device, start, count, title);

            configPanel.Controls.Add(_ioBlockGrid);
            configPanel.Controls.Add(add);

            _ioListGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                GridColor = UiPalette.Border
            };
            _ioListGrid.Columns.Add("Block", "區塊");
            _ioListGrid.Columns.Add("Plc", "PLC");
            _ioListGrid.Columns.Add("Address", "位址");
            _ioListGrid.Columns.Add("Type", "型別");
            _ioListGrid.Columns.Add("Value", "狀態/值");
            _ioListGrid.Columns.Add("Dec", "DEC");
            _ioListGrid.Columns.Add("Hex", "HEX");
            _ioListGrid.Columns.Add("Binary", "Bit 明細");
            _ioListGrid.Columns.Add("Tag", "Tag");
            _ioListGrid.Columns.Add("Description", "說明");
            _ioListGrid.Columns.Add("Time", "更新時間");
            _ioListGrid.Columns.Add("Quality", "品質");
            _ioListGrid.Columns["Block"].FillWeight = 110;
            _ioListGrid.Columns["Plc"].FillWeight = 60;
            _ioListGrid.Columns["Address"].FillWeight = 74;
            _ioListGrid.Columns["Type"].FillWeight = 56;
            _ioListGrid.Columns["Value"].FillWeight = 76;
            _ioListGrid.Columns["Dec"].FillWeight = 70;
            _ioListGrid.Columns["Hex"].FillWeight = 70;
            _ioListGrid.Columns["Binary"].FillWeight = 132;
            _ioListGrid.Columns["Tag"].FillWeight = 100;
            _ioListGrid.Columns["Description"].FillWeight = 140;
            _ioListGrid.Columns["Time"].FillWeight = 84;
            _ioListGrid.Columns["Quality"].FillWeight = 76;

            var ctl = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(0, 6, 0, 0) };
            x = 0;
            ctl.Controls.Add(MakeLabel("週期(ms)", ref x, 58));
            _numIoInterval = new NumericUpDown { Left = x, Top = 7, Width = 76, Minimum = 100, Maximum = 10000, Increment = 100, Value = 500 };
            x += 84;
            ctl.Controls.Add(_numIoInterval);
            _btnIoBuild = new Button { Text = "建立清單", Left = x, Top = 5, Width = 82, Height = 30 };
            _btnIoBuild.Click += delegate { BuildIoListRows(); };
            x += 90;
            ctl.Controls.Add(_btnIoBuild);
            _btnIoReadOnce = new Button { Text = "讀取一次", Left = x, Top = 5, Width = 82, Height = 30 };
            _btnIoReadOnce.Click += delegate { ReadIoListOnce(true); };
            x += 90;
            ctl.Controls.Add(_btnIoReadOnce);
            _btnIoStart = new Button { Text = "開始監看", Left = x, Top = 5, Width = 82, Height = 30 };
            _btnIoStart.Click += BtnIoStart_Click;
            x += 90;
            ctl.Controls.Add(_btnIoStart);
            _btnIoStop = new Button { Text = "停止", Left = x, Top = 5, Width = 68, Height = 30, Enabled = false };
            _btnIoStop.Click += BtnIoStop_Click;
            x += 76;
            ctl.Controls.Add(_btnIoStop);
            _btnIoExport = new Button { Text = "匯出 CSV", Left = x, Top = 5, Width = 82, Height = 30 };
            _btnIoExport.Click += BtnIoExport_Click;
            x += 90;
            ctl.Controls.Add(_btnIoExport);
            _lblIoStatus = new Label
            {
                Left = x + 6,
                Top = 11,
                Width = 520,
                Height = 22,
                Font = new Font("Consolas", 9.3F),
                ForeColor = UiPalette.Muted,
                Text = "可建立 GX Works 風格 IO LIST 監看"
            };
            ctl.Controls.Add(_lblIoStatus);

            page.Controls.Add(_ioListGrid);
            page.Controls.Add(ctl);
            page.Controls.Add(configPanel);

            AddDefaultIoBlockRows(false);
            BuildIoListRows();
            return page;
        }

        private TabPage BuildMonitorTab()
        {
            var page = new TabPage("Tag/DIO 管理");
            page.Padding = new Padding(6);

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White
            };
            _grid.Columns.Add("Name", "名稱");
            _grid.Columns.Add("Plc", "PLC");
            _grid.Columns.Add("Address", "位址");
            _grid.Columns.Add("Type", "型別");
            _grid.Columns.Add("Category", "分類");
            _grid.Columns.Add("Writable", "可寫");
            _grid.Columns.Add("Value", "值");
            _grid.Columns.Add("Time", "更新時間");
            _grid.Columns.Add("Quality", "品質");
            _grid.Columns.Add("Description", "說明");
            _grid.Columns["Name"].FillWeight = 95;
            _grid.Columns["Plc"].FillWeight = 65;
            _grid.Columns["Address"].FillWeight = 85;
            _grid.Columns["Type"].FillWeight = 70;
            _grid.Columns["Category"].FillWeight = 70;
            _grid.Columns["Writable"].FillWeight = 48;
            _grid.Columns["Value"].FillWeight = 105;
            _grid.Columns["Time"].FillWeight = 85;
            _grid.Columns["Quality"].FillWeight = 70;
            _grid.Columns["Description"].FillWeight = 140;

            var project = BuildProjectBar();

            // 新增標籤列
            var add = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 6, 0, 6) };
            int x = 0;
            add.Controls.Add(MakeLabel("PLC", ref x, 28));
            _cmbTagPlc = MakeCombo(PlcNameItems(), ref x, 76); add.Controls.Add(_cmbTagPlc);
            add.Controls.Add(MakeLabel("名稱", ref x, 32));
            _txtTagName = MakeText("StartSignal", ref x, 92); add.Controls.Add(_txtTagName);
            add.Controls.Add(MakeLabel("位址", ref x, 32));
            _txtTagAddr = MakeText("D100", ref x, 80); add.Controls.Add(_txtTagAddr);
            add.Controls.Add(MakeLabel("型別", ref x, 32));
            _cmbTagType = MakeCombo(new object[] { "Bool", "Int16", "UInt16", "Int32", "Real", "Str" }, ref x, 75); add.Controls.Add(_cmbTagType);
            add.Controls.Add(MakeLabel("字數", ref x, 32));
            _numStrWords = new NumericUpDown { Left = x, Top = 8, Width = 45, Minimum = 1, Maximum = 64, Value = 8 }; x += 52; add.Controls.Add(_numStrWords);
            add.Controls.Add(MakeLabel("分類", ref x, 32));
            _cmbTagCategory = MakeCombo(new object[] { "DIO", "資料", "系統", "配方", "警報" }, ref x, 70); add.Controls.Add(_cmbTagCategory);
            _chkTagWritable = new CheckBox { Text = "可寫", Left = x, Top = 9, Width = 54, Checked = true }; x += 58; add.Controls.Add(_chkTagWritable);
            _txtTagDesc = MakeText("", ref x, 130); add.Controls.Add(_txtTagDesc);
            _btnAddTag = new Button { Text = "加入", Left = x, Top = 6, Width = 60, Height = 26 }; x += 66; _btnAddTag.Click += BtnAddTag_Click; add.Controls.Add(_btnAddTag);
            _btnDelTag = new Button { Text = "移除選取", Left = x, Top = 6, Width = 78, Height = 26 }; x += 84; _btnDelTag.Click += BtnDelTag_Click; add.Controls.Add(_btnDelTag);

            // 監控控制列
            var ctl = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(0, 6, 0, 0) };
            x = 0;
            ctl.Controls.Add(MakeLabel("週期(ms)", ref x, 55));
            _numInterval = new NumericUpDown { Left = x, Top = 6, Width = 70, Minimum = 50, Maximum = 10000, Increment = 50, Value = 500 }; x += 80; ctl.Controls.Add(_numInterval);
            _btnStart = new Button { Text = "開始監控", Left = x, Top = 4, Width = 90, Height = 28 }; x += 96; _btnStart.Click += BtnStart_Click; ctl.Controls.Add(_btnStart);
            _btnStop = new Button { Text = "停止", Left = x, Top = 4, Width = 70, Height = 28, Enabled = false }; x += 76; _btnStop.Click += BtnStop_Click; ctl.Controls.Add(_btnStop);
            _btnSave = new Button { Text = "存檔…", Left = x, Top = 4, Width = 72, Height = 28 }; x += 78; _btnSave.Click += BtnSave_Click; ctl.Controls.Add(_btnSave);
            _btnLoad = new Button { Text = "載入…", Left = x, Top = 4, Width = 72, Height = 28 }; x += 78; _btnLoad.Click += BtnLoad_Click; ctl.Controls.Add(_btnLoad);

            page.Controls.Add(_grid);
            page.Controls.Add(ctl);
            page.Controls.Add(add);
            page.Controls.Add(project);
            return page;
        }

        private Control BuildProjectBar()
        {
            var panel = new Panel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(0, 6, 0, 6), BackColor = UiPalette.PanelBack };
            int x = 0;
            panel.Controls.Add(MakeLabel("專案", ref x, 34));
            _txtProjectName = MakeText("新專案", ref x, 150); panel.Controls.Add(_txtProjectName);
            _btnProjectNew = new Button { Text = "新專案", Left = x, Top = 6, Width = 72, Height = 28 }; x += 78;
            _btnProjectNew.Click += BtnProjectNew_Click; panel.Controls.Add(_btnProjectNew);
            _btnProjectOpen = new Button { Text = "開啟…", Left = x, Top = 6, Width = 72, Height = 28 }; x += 78;
            _btnProjectOpen.Click += BtnProjectOpen_Click; panel.Controls.Add(_btnProjectOpen);
            _btnProjectSave = new Button { Text = "儲存", Left = x, Top = 6, Width = 68, Height = 28 }; x += 74;
            _btnProjectSave.Click += BtnProjectSave_Click; panel.Controls.Add(_btnProjectSave);
            _btnProjectSaveAs = new Button { Text = "另存…", Left = x, Top = 6, Width = 72, Height = 28 }; x += 78;
            _btnProjectSaveAs.Click += BtnProjectSaveAs_Click; panel.Controls.Add(_btnProjectSaveAs);
            _btnValidateProject = new Button { Text = "驗證專案", Left = x, Top = 6, Width = 88, Height = 28 }; x += 96;
            _btnValidateProject.Click += BtnValidateProject_Click; panel.Controls.Add(_btnValidateProject);
            panel.Controls.Add(new Label { Text = "Profile 依上方 PLC 系列決定", Left = x + 6, Top = 12, Width = 220, Height = 20, ForeColor = UiPalette.Muted });
            return panel;
        }

        private TabPage BuildTrendTab()
        {
            var page = new TabPage("曲線圖") { Padding = new Padding(6) };
            _chart = new TrendChart { Dock = DockStyle.Fill };

            var bar = new Panel { Dock = DockStyle.Bottom, Height = 38, Padding = new Padding(0, 6, 0, 0) };
            int x = 0;
            bar.Controls.Add(MakeLabel("視窗(秒)", ref x, 55));
            _numWindow = new NumericUpDown { Left = x, Top = 6, Width = 70, Minimum = 10, Maximum = 3600, Value = 60 };
            _numWindow.ValueChanged += delegate { if (_chart != null) _chart.WindowSeconds = (double)_numWindow.Value; };
            x += 80; bar.Controls.Add(_numWindow);
            _chkPause = new CheckBox { Text = "暫停", Left = x, Top = 8, Width = 60 }; x += 66; bar.Controls.Add(_chkPause);
            var btnClear = new Button { Text = "清除", Left = x, Top = 4, Width = 70, Height = 28 };
            btnClear.Click += delegate { if (_chart != null) _chart.ClearAll(); };
            bar.Controls.Add(btnClear);
            bar.Controls.Add(new Label { Left = x + 84, Top = 10, Width = 360, ForeColor = Color.Gray,
                Text = "監控中會自動取樣數值型標籤(Bool 以 0/1 呈現，字串略過)。" });

            page.Controls.Add(_chart);
            page.Controls.Add(bar);
            return page;
        }

        private void ChartTimer_Tick(object sender, EventArgs e)
        {
            if (_chart == null || _chkPause.Checked) return;
            if (!_monitors.Values.Any(m => m.Running)) return;
            PlcTag[] snap;
            lock (_tags) { snap = _tags.ToArray(); }
            bool any = false;
            foreach (var t in snap)
            {
                if (t.Type == DataType.Str || !t.Ok || t.Value == null) continue;
                try { _chart.AddSample(NormPlc(t.PlcName) + "." + t.Name, Convert.ToDouble(t.Value)); any = true; }
                catch { }
            }
            _chart.KeepOnly(snap.Select(t => NormPlc(t.PlcName) + "." + t.Name));
            if (any) _chart.Invalidate();
        }

        private void BtnProjectNew_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "要清空目前專案並建立新專案嗎？", "新專案",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            _currentProjectPath = null;
            LoadProjectIntoUi(new StudioProject());
            Log("已建立新專案");
        }

        private void BtnProjectOpen_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = "SLMP Studio 專案 (*.slmpproj;*.json)|*.slmpproj;*.json|所有檔案 (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var project = ProjectStore.Load(dlg.FileName);
                    _currentProjectPath = dlg.FileName;
                    LoadProjectIntoUi(project);
                    Log("已開啟專案 ← " + dlg.FileName);
                }
                catch (Exception ex) { Log("開啟專案失敗: " + ex.Message); }
            }
        }

        private void BtnProjectSave_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_currentProjectPath))
            {
                BtnProjectSaveAs_Click(sender, e);
                return;
            }
            SaveProjectToPath(_currentProjectPath);
        }

        private void BtnProjectSaveAs_Click(object sender, EventArgs e)
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "SLMP Studio 專案 (*.slmpproj)|*.slmpproj|JSON 檔 (*.json)|*.json";
                dlg.FileName = SafeFileName(_txtProjectName.Text) + ".slmpproj";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _currentProjectPath = dlg.FileName;
                SaveProjectToPath(dlg.FileName);
            }
        }

        private void BtnValidateProject_Click(object sender, EventArgs e)
        {
            ValidateCurrentProject(true);
        }

        private void BtnDbTest_Click(object sender, EventArgs e)
        {
            try
            {
                ApplyDbSettingsFromUi();
                Log("MySQL 測試成功: " + _dbRecorder.TestConnection());
            }
            catch (Exception ex) { Log("MySQL 測試失敗: " + ex.Message); }
        }

        private void BtnDbInit_Click(object sender, EventArgs e)
        {
            try
            {
                ApplyDbSettingsFromUi();
                _dbRecorder.EnsureDatabaseAndSchema();
                Log("MySQL DB/schema 已建立或更新: " + _mySqlSettings.Database);
            }
            catch (Exception ex) { Log("MySQL 建立/更新失敗: " + ex.Message); }
        }

        private void BtnRecipeSaveManual_Click(object sender, EventArgs e)
        {
            try
            {
                ApplyDbSettingsFromUi();
                _dbRecorder.EnsureDatabaseAndSchema();
                var items = BuildRecipeItemsFromManualGrid();
                _dbRecorder.SaveRecipe(_txtRecipeName.Text.Trim(), items);
                Log("已將手動表保存為配方 " + _txtRecipeName.Text.Trim() + "，共 " + items.Count + " 筆");
            }
            catch (Exception ex) { Log("保存配方失敗: " + ex.Message); }
        }

        private void BtnRecipeWritePlc_Click(object sender, EventArgs e)
        {
            try
            {
                ApplyDbSettingsFromUi();
                var items = _dbRecorder.LoadRecipe(_txtRecipeName.Text.Trim());
                if (items.Count == 0) { Log("配方沒有項目: " + _txtRecipeName.Text.Trim()); return; }
                int ok = 0;
                foreach (var item in items)
                {
                    string plcName = NormPlc(item.PlcName);
                    string address = ResolveRecipeAddress(item);
                    GetRequiredClient(plcName).WriteValue(address, item.Type, item.Value, item.StringWords <= 0 ? 8 : item.StringWords);
                    ok++;
                    Log("配方寫入 " + plcName + "." + address + " = " + item.Value);
                }
                Log("配方寫入完成 " + ok + "/" + items.Count);
            }
            catch (Exception ex) { Log("配方寫入失敗: " + ex.Message); }
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "CSV 檔 (*.csv)|*.csv|JSON 檔 (*.json)|*.json";
                dlg.FileName = "tags.csv";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    PlcTag[] snap;
                    lock (_tags) { snap = _tags.ToArray(); }
                    TagStore.Save(dlg.FileName, snap);
                    Log("已存檔 " + snap.Length + " 個標籤 → " + dlg.FileName);
                }
                catch (Exception ex) { Log("存檔失敗: " + ex.Message); }
            }
        }

        private void BtnLoad_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = "標籤檔 (*.csv;*.json)|*.csv;*.json|所有檔案 (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var loaded = TagStore.Load(dlg.FileName);
                    foreach (var t in loaded) ValidateTagForUi(t);
                    lock (_tags) { _tags.Clear(); _tags.AddRange(loaded); }
                    RefreshTagGrid();
                    UpdateStatusSummary();
                    if (_chart != null) _chart.ClearAll();
                    SetMonitorTagsForAll();
                    Log("已載入 " + loaded.Count + " 個標籤 ← " + dlg.FileName);
                }
                catch (Exception ex) { Log("載入失敗: " + ex.Message); }
            }
        }

        private TabPage BuildScenarioTab()
        {
            var page = new TabPage("劇本控制") { Padding = new Padding(8) };

            var visual = new Panel { Dock = DockStyle.Top, Height = 370, Padding = new Padding(0, 0, 0, 8) };

            var toolboxPanel = new Panel { Dock = DockStyle.Left, Width = 156, Padding = new Padding(0, 0, 8, 0) };
            _scenarioToolbox = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 54, BorderStyle = BorderStyle.None };
            _scenarioToolbox.Items.AddRange(new object[] { "開始", "結束", "分支", "等待條件", "讀取", "寫入", "多點寫入", "脈衝", "變數", "計算", "配方", "DB記錄", "超時", "重試", "告警", "MQTT", "OPC UA", "HTTP", "AND", "OR", "比較", "邊緣觸發" });
            _scenarioToolbox.MouseDown += ScenarioToolbox_MouseDown;
            _scenarioToolbox.DrawItem += ScenarioToolbox_DrawItem;
            toolboxPanel.Controls.Add(_scenarioToolbox);

            var propertyPanel = new Panel { Dock = DockStyle.Right, Width = 344, Padding = new Padding(10, 0, 0, 0) };
            _lblCanvasSelection = new Label { Text = "未選取節點", Left = 10, Top = 4, Width = 260, Height = 24, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            propertyPanel.Controls.Add(_lblCanvasSelection);

            int px = 10;
            _chkRuleEnabled = new CheckBox { Text = "啟用", Left = px, Top = 34, Width = 58, Checked = true }; px += 64; propertyPanel.Controls.Add(_chkRuleEnabled);
            propertyPanel.Controls.Add(MakeLabel("名稱", ref px, 34, 36));
            _txtRuleName = MakeText("回應DIO", ref px, 112, 33); propertyPanel.Controls.Add(_txtRuleName);

            px = 10;
            propertyPanel.Controls.Add(MakeLabel("條件", ref px, 38, 72));
            _cmbTriggerPlc = MakeCombo(PlcNameItems(), ref px, 68, 69); propertyPanel.Controls.Add(_cmbTriggerPlc);
            _txtTriggerAddr = MakeText("StartSignal", ref px, 92, 69); propertyPanel.Controls.Add(_txtTriggerAddr);
            _cmbTriggerType = MakeCombo(TypeItems(), ref px, 78, 69); _cmbTriggerType.SelectedItem = "Bool"; propertyPanel.Controls.Add(_cmbTriggerType);

            px = 10;
            propertyPanel.Controls.Add(MakeLabel("條件", ref px, 40, 108));
            _cmbTriggerMode = MakeCombo(new object[] { "ON", "OFF", "等於", "不等於", "變化" }, ref px, 76, 105); propertyPanel.Controls.Add(_cmbTriggerMode);
            propertyPanel.Controls.Add(MakeLabel("值", ref px, 24, 108));
            _txtTriggerValue = MakeText("ON", ref px, 90, 105); propertyPanel.Controls.Add(_txtTriggerValue);

            px = 10;
            propertyPanel.Controls.Add(MakeLabel("寫入", ref px, 38, 144));
            _cmbActionPlc = MakeCombo(PlcNameItems(), ref px, 68, 141); propertyPanel.Controls.Add(_cmbActionPlc);
            _txtActionAddr = MakeText("ReplySignal", ref px, 92, 141); propertyPanel.Controls.Add(_txtActionAddr);
            _cmbActionType = MakeCombo(TypeItems(), ref px, 78, 141); _cmbActionType.SelectedItem = "Bool"; propertyPanel.Controls.Add(_cmbActionType);

            px = 10;
            propertyPanel.Controls.Add(MakeLabel("寫入值", ref px, 50, 180));
            _txtActionValue = MakeText("ON", ref px, 90, 177); propertyPanel.Controls.Add(_txtActionValue);
            propertyPanel.Controls.Add(MakeLabel("延遲", ref px, 36, 180));
            _numScenarioDelay = new NumericUpDown { Left = px, Top = 177, Width = 76, Minimum = 0, Maximum = 600000, Increment = 100, Value = 0 }; propertyPanel.Controls.Add(_numScenarioDelay);

            _btnApplyNode = new Button { Text = "套用節點", Left = 10, Top = 218, Width = 88, Height = 30 };
            _btnApplyNode.Click += BtnApplyNode_Click;
            propertyPanel.Controls.Add(_btnApplyNode);
            _btnDeleteNode = new Button { Text = "刪節點", Left = 106, Top = 218, Width = 88, Height = 30 };
            _btnDeleteNode.Click += delegate { if (_scenarioCanvas != null) _scenarioCanvas.DeleteSelected(); };
            propertyPanel.Controls.Add(_btnDeleteNode);
            _btnClearCanvas = new Button { Text = "清空畫布", Left = 202, Top = 218, Width = 82, Height = 30 };
            _btnClearCanvas.Click += delegate { if (_scenarioCanvas != null) _scenarioCanvas.Clear(); };
            propertyPanel.Controls.Add(_btnClearCanvas);

            _btnAddRule = new Button { Text = "加入劇本", Left = 10, Top = 258, Width = 88, Height = 30 };
            _btnAddRule.Click += BtnAddRule_Click;
            propertyPanel.Controls.Add(_btnAddRule);
            _btnDelRule = new Button { Text = "移除選取", Left = 106, Top = 258, Width = 88, Height = 30 };
            _btnDelRule.Click += BtnDelRule_Click;
            propertyPanel.Controls.Add(_btnDelRule);
            _btnSaveRules = new Button { Text = "存劇本…", Left = 202, Top = 258, Width = 82, Height = 30 };
            _btnSaveRules.Click += BtnSaveRules_Click;
            propertyPanel.Controls.Add(_btnSaveRules);
            _btnLoadRules = new Button { Text = "載劇本…", Left = 10, Top = 294, Width = 88, Height = 28 };
            _btnLoadRules.Click += BtnLoadRules_Click;
            propertyPanel.Controls.Add(_btnLoadRules);
            _btnValidateRules = new Button { Text = "驗證劇本", Left = 106, Top = 294, Width = 88, Height = 28 };
            _btnValidateRules.Click += BtnValidateRules_Click;
            propertyPanel.Controls.Add(_btnValidateRules);
            _btnSimulateRule = new Button { Text = "模擬選取", Left = 202, Top = 294, Width = 88, Height = 28 };
            _btnSimulateRule.Click += BtnSimulateRule_Click;
            propertyPanel.Controls.Add(_btnSimulateRule);
            _chkScenarioSimulation = new CheckBox { Text = "模擬模式，不寫入 PLC", Left = 10, Top = 330, Width = 180, Height = 24 };
            _chkScenarioSimulation.CheckedChanged += delegate
            {
                if (_scenarioEngine != null) _scenarioEngine.SimulationMode = _chkScenarioSimulation.Checked;
                Log(_chkScenarioSimulation.Checked ? "劇本模擬模式已啟用" : "劇本模擬模式已關閉");
            };
            propertyPanel.Controls.Add(_chkScenarioSimulation);

            _scenarioCanvas = new ScenarioCanvas { Dock = DockStyle.Fill };
            _scenarioCanvas.SelectedNodeChanged += ScenarioCanvas_SelectedNodeChanged;

            visual.Controls.Add(_scenarioCanvas);
            visual.Controls.Add(propertyPanel);
            visual.Controls.Add(toolboxPanel);

            _scenarioGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White
            };
            _scenarioGrid.CellDoubleClick += ScenarioGrid_CellDoubleClick;
            _scenarioGrid.Columns.Add("Enabled", "啟用");
            _scenarioGrid.Columns.Add("Name", "名稱");
            _scenarioGrid.Columns.Add("When", "條件");
            _scenarioGrid.Columns.Add("Then", "動作");
            _scenarioGrid.Columns.Add("Delay", "延遲");
            _scenarioGrid.Columns.Add("Status", "狀態");
            _scenarioGrid.Columns[0].FillWeight = 42;
            _scenarioGrid.Columns[1].FillWeight = 90;
            _scenarioGrid.Columns[2].FillWeight = 190;
            _scenarioGrid.Columns[3].FillWeight = 150;
            _scenarioGrid.Columns[4].FillWeight = 55;
            _scenarioGrid.Columns[5].FillWeight = 85;

            page.Controls.Add(_scenarioGrid);
            page.Controls.Add(visual);
            return page;
        }

        private TabPage BuildManualTab()
        {
            var page = new TabPage("手動讀寫") { Padding = new Padding(10) };

            var bar = new Panel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(0, 4, 0, 8) };
            int x = 0;
            _btnManualAdd = new Button { Text = "新增列", Left = x, Top = 6, Width = 78, Height = 30 }; x += 86;
            _btnManualAdd.Click += BtnManualAdd_Click; bar.Controls.Add(_btnManualAdd);
            _btnManualDel = new Button { Text = "移除列", Left = x, Top = 6, Width = 78, Height = 30 }; x += 86;
            _btnManualDel.Click += BtnManualDel_Click; bar.Controls.Add(_btnManualDel);
            _btnManualRead = new Button { Text = "讀取選取", Left = x, Top = 6, Width = 88, Height = 30 }; x += 96;
            _btnManualRead.Click += BtnRead_Click; bar.Controls.Add(_btnManualRead);
            _btnManualWrite = new Button { Text = "寫入選取", Left = x, Top = 6, Width = 88, Height = 30 }; x += 96;
            _btnManualWrite.Click += BtnWrite_Click; bar.Controls.Add(_btnManualWrite);
            _btnManualReadAll = new Button { Text = "讀取全部", Left = x, Top = 6, Width = 88, Height = 30 }; x += 96;
            _btnManualReadAll.Click += delegate { ReadManualRows(GetManualRows(false)); }; bar.Controls.Add(_btnManualReadAll);
            _btnManualWriteAll = new Button { Text = "寫入全部", Left = x, Top = 6, Width = 88, Height = 30 }; x += 96;
            _btnManualWriteAll.Click += delegate { WriteManualRows(GetManualRows(false)); }; bar.Controls.Add(_btnManualWriteAll);

            _lblRwResult = new Label
            {
                Left = x + 8,
                Top = 11,
                Width = 360,
                Height = 22,
                Font = new Font("Consolas", 9.5F),
                ForeColor = UiPalette.Muted,
                Text = "可建立多組手動讀寫點位"
            };
            bar.Controls.Add(_lblRwResult);

            _manualGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                EditMode = DataGridViewEditMode.EditOnEnter,
                GridColor = UiPalette.Border
            };
            _manualGrid.CurrentCellDirtyStateChanged += ManualGrid_CurrentCellDirtyStateChanged;
            _manualGrid.CellValueChanged += ManualGrid_CellValueChanged;
            _manualGrid.CellEndEdit += ManualGrid_CellEndEdit;
            _manualGrid.DataError += ManualGrid_DataError;

            var plc = new DataGridViewComboBoxColumn { Name = "Plc", HeaderText = "PLC", DataSource = PlcNameItems(), FillWeight = 68, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat };
            var dev = new DataGridViewComboBoxColumn { Name = "Device", HeaderText = "記憶體", DataSource = DeviceItems(), FillWeight = 70, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat };
            var num = new DataGridViewTextBoxColumn { Name = "Number", HeaderText = "編號", FillWeight = 90 };
            var bit = new DataGridViewTextBoxColumn { Name = "Bit", HeaderText = "Bit", FillWeight = 55 };
            var addr = new DataGridViewTextBoxColumn { Name = "Address", HeaderText = "實際位址", FillWeight = 110, ReadOnly = true };
            var type = new DataGridViewComboBoxColumn { Name = "Type", HeaderText = "型別", DataSource = TypeItems(), FillWeight = 88, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat };
            var value = new DataGridViewTextBoxColumn { Name = "Value", HeaderText = "值", FillWeight = 130 };
            var result = new DataGridViewTextBoxColumn { Name = "Result", HeaderText = "結果", FillWeight = 180, ReadOnly = true };
            _manualGrid.Columns.AddRange(plc, dev, num, bit, addr, type, value, result);

            AddDefaultManualRows();

            page.Controls.Add(_manualGrid);
            page.Controls.Add(bar);
            return page;
        }

        private TabPage BuildDatabaseTab()
        {
            var page = new TabPage("MySQL/配方") { Padding = new Padding(10) };

            var panel = new Panel { Dock = DockStyle.Top, Height = 96, Padding = new Padding(0, 6, 0, 6) };
            int x = 0;
            panel.Controls.Add(MakeLabel("Host", ref x, 34));
            _txtDbHost = MakeText(_mySqlSettings.Host, ref x, 118); panel.Controls.Add(_txtDbHost);
            panel.Controls.Add(MakeLabel("Port", ref x, 36));
            _txtDbPort = MakeText(_mySqlSettings.Port.ToString(CultureInfo.InvariantCulture), ref x, 58); panel.Controls.Add(_txtDbPort);
            panel.Controls.Add(MakeLabel("User", ref x, 34));
            _txtDbUser = MakeText(_mySqlSettings.User, ref x, 82); panel.Controls.Add(_txtDbUser);
            panel.Controls.Add(MakeLabel("Pwd", ref x, 30));
            _txtDbPassword = MakeText(_mySqlSettings.Password, ref x, 92); _txtDbPassword.PasswordChar = '*'; panel.Controls.Add(_txtDbPassword);
            panel.Controls.Add(MakeLabel("DB", ref x, 24));
            _txtDbName = MakeText(_mySqlSettings.Database, ref x, 140); panel.Controls.Add(_txtDbName);
            _chkDbEnabled = new CheckBox { Text = "啟用資料紀錄", Left = x, Top = 10, Width = 112, Checked = _mySqlSettings.Enabled };
            _chkDbEnabled.CheckedChanged += delegate { ApplyDbSettingsFromUi(); Log(_chkDbEnabled.Checked ? "MySQL 資料紀錄已啟用" : "MySQL 資料紀錄已關閉"); };
            panel.Controls.Add(_chkDbEnabled);

            x = 0;
            _btnDbTest = new Button { Text = "測試連線", Left = x, Top = 52, Width = 86, Height = 30 }; x += 94;
            _btnDbTest.Click += BtnDbTest_Click; panel.Controls.Add(_btnDbTest);
            _btnDbInit = new Button { Text = "建立/更新 DB", Left = x, Top = 52, Width = 104, Height = 30 }; x += 112;
            _btnDbInit.Click += BtnDbInit_Click; panel.Controls.Add(_btnDbInit);
            panel.Controls.Add(MakeLabel("配方", ref x, 34, 58));
            _txtRecipeName = MakeText("default_recipe", ref x, 150, 55); panel.Controls.Add(_txtRecipeName);
            _btnRecipeSaveManual = new Button { Text = "手動表存配方", Left = x, Top = 52, Width = 108, Height = 30 }; x += 116;
            _btnRecipeSaveManual.Click += BtnRecipeSaveManual_Click; panel.Controls.Add(_btnRecipeSaveManual);
            _btnRecipeWritePlc = new Button { Text = "配方寫入 PLC", Left = x, Top = 52, Width = 108, Height = 30 };
            _btnRecipeWritePlc.Click += BtnRecipeWritePlc_Click; panel.Controls.Add(_btnRecipeWritePlc);

            var schema = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9F),
                Text = "資料表:\r\n"
                    + "tag_values      - PLC Tag 即時/歷史值\r\n"
                    + "scenario_runs   - 劇本執行紀錄\r\n"
                    + "audit_logs      - 操作與系統事件\r\n"
                    + "recipe_items    - 配方項目，可寫回 PLC\r\n\r\n"
                    + "流程:\r\n"
                    + "1. 輸入 MySQL 帳密後按「建立/更新 DB」\r\n"
                    + "2. 勾選「啟用資料紀錄」後開始監控\r\n"
                    + "3. 手動讀寫表填好值後，可存成配方，再用「配方寫入 PLC」批次寫回"
            };

            page.Controls.Add(schema);
            page.Controls.Add(panel);
            return page;
        }

        private TabPage BuildRawTab()
        {
            var page = new TabPage("原始報文") { Padding = new Padding(12) };
            int y = 16;
            page.Controls.Add(new Label { Text = "送出(十六進位)", Left = 0, Top = y, Width = 110 });
            _txtRawSend = new TextBox { Left = 0, Top = y + 22, Width = 820, Text = "500000FFFF03000C00000001040000000000A80100" };
            page.Controls.Add(_txtRawSend);
            page.Controls.Add(new Label { Text = "預期回應位元組數", Left = 0, Top = y + 56, Width = 120 });
            _numRawLen = new NumericUpDown { Left = 125, Top = y + 52, Width = 70, Minimum = 1, Maximum = 4096, Value = 13 };
            page.Controls.Add(_numRawLen);
            var btnSend = new Button { Text = "送出", Left = 210, Top = y + 50, Width = 90, Height = 28 }; btnSend.Click += BtnRaw_Click; page.Controls.Add(btnSend);
            page.Controls.Add(new Label { Text = "回應", Left = 0, Top = y + 90, Width = 60 });
            _txtRawResp = new TextBox { Left = 0, Top = y + 112, Width = 820, Height = 120, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 10F) };
            page.Controls.Add(_txtRawResp);
            return page;
        }

        // =========================================================
        //  事件處理
        // =========================================================
        private void BtnConnect_Click(object sender, EventArgs e)
        {
            if (_clients.Count > 0)
            {
                StopMonitorSafe();
                CloseAllClients();
                SetStatus(false);
                _btnConnect.Text = "連線";
                Log("已中斷全部 PLC");
                return;
            }
            SyncDefaultPlcFromTopBar();
            RefreshPlcGrid();
            ConnectAllPlcs();
        }

        private PollingMonitor SetupMonitor(string plcName, SlmpClient client)
        {
            var monitor = new PollingMonitor(client);
            monitor.TagChanged += Monitor_TagChanged;
            monitor.ConnectionChanged += delegate (object s, bool connected) { Monitor_ConnectionChanged(plcName, connected); };
            monitor.Error += delegate (object s, Exception ex) { Monitor_Error(plcName, ex); };

            if (_scenarioEngine == null)
            {
                _scenarioEngine = new ScenarioEngine(GetClient);
                _scenarioEngine.ExternalActionHandler = HandleScenarioExternalAction;
                _scenarioEngine.RuleFired += Scenario_RuleFired;
                _scenarioEngine.Error += Scenario_Error;
            }
            _scenarioEngine.SimulationMode = _chkScenarioSimulation != null && _chkScenarioSimulation.Checked;
            ApplyScenarioRules();
            return monitor;
        }

        private void BtnAddTag_Click(object sender, EventArgs e)
        {
            try
            {
                var tag = new PlcTag(_txtTagName.Text.Trim(), _txtTagAddr.Text.Trim(),
                    (DataType)Enum.Parse(typeof(DataType), FixTypeName(_cmbTagType.Text)));
                tag.PlcName = NormPlc(_cmbTagPlc.Text);
                tag.StringWords = (int)_numStrWords.Value;
                tag.Category = string.IsNullOrWhiteSpace(_cmbTagCategory.Text) ? "DIO" : _cmbTagCategory.Text.Trim();
                tag.Writable = _chkTagWritable.Checked;
                tag.Description = _txtTagDesc.Text.Trim();
                ValidateTagForUi(tag);
                lock (_tags)
                {
                    if (_tags.Any(t => string.Equals(t.Name, tag.Name, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(NormPlc(t.PlcName), NormPlc(tag.PlcName), StringComparison.OrdinalIgnoreCase)))
                        throw new Exception("同一台 PLC 內 Tag 名稱重複: " + tag.PlcName + "." + tag.Name);
                }
                lock (_tags) { _tags.Add(tag); }
                AddTagRow(tag);
                UpdateStatusSummary();
                SetMonitorTagsForAll();
                Log("新增標籤 " + tag.PlcName + "." + tag.Name + " = " + tag.Address);
            }
            catch (Exception ex) { Log("新增標籤失敗: " + ex.Message); }
        }

        private void BtnDelTag_Click(object sender, EventArgs e)
        {
            foreach (DataGridViewRow row in _grid.SelectedRows)
            {
                var t = row.Tag as PlcTag;
                if (t != null) lock (_tags) { _tags.Remove(t); }
                _grid.Rows.Remove(row);
            }
            UpdateStatusSummary();
            SetMonitorTagsForAll();
        }

        private void BtnStart_Click(object sender, EventArgs e)
        {
            if (_clients.Count == 0) { Log("請先連線 PLC"); return; }
            var validation = ValidateCurrentProject(false);
            if (validation != null && !validation.IsValid)
            {
                ValidateCurrentProject(true);
                Log("專案驗證未通過，已取消開始監控");
                return;
            }
            ApplyScenarioRules();
            foreach (var pair in _monitors)
            {
                pair.Value.IntervalMs = (int)_numInterval.Value;
                pair.Value.SetTags(GetPollingTagsSnapshot(pair.Key));
                pair.Value.Start();
            }
            if (_chart != null) _chart.WindowSeconds = (double)_numWindow.Value;
            _chartTimer.Interval = Math.Max(200, (int)_numInterval.Value);
            _chartTimer.Start();
            _btnStart.Enabled = false;
            _btnStop.Enabled = true;
            Log("開始監控 " + _monitors.Count + " 台 PLC，週期 " + (int)_numInterval.Value + " ms");
        }

        private void BtnStop_Click(object sender, EventArgs e)
        {
            StopMonitorSafe();
            _btnStart.Enabled = true;
            _btnStop.Enabled = false;
            Log("已停止監控");
        }

        private void BtnManualAdd_Click(object sender, EventArgs e)
        {
            AddManualRow("D", "0", "", "Int16", "");
        }

        private void BtnManualDel_Click(object sender, EventArgs e)
        {
            foreach (DataGridViewRow row in _manualGrid.SelectedRows)
                if (!row.IsNewRow) _manualGrid.Rows.Remove(row);
            _lblRwResult.Text = "剩餘 " + _manualGrid.Rows.Count + " 組";
        }

        private void ManualGrid_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (_manualGrid.IsCurrentCellDirty) _manualGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void ManualGrid_CellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0) UpdateManualAddress(_manualGrid.Rows[e.RowIndex]);
        }

        private void ManualGrid_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (_manualGrid == null || e.RowIndex < 0) return;
            string name = _manualGrid.Columns[e.ColumnIndex].Name;
            if (name == "Device" || name == "Number" || name == "Bit") UpdateManualAddress(_manualGrid.Rows[e.RowIndex]);
        }

        private void ManualGrid_DataError(object sender, DataGridViewDataErrorEventArgs e)
        {
            e.ThrowException = false;
            if (_manualGrid == null || e.RowIndex < 0 || e.RowIndex >= _manualGrid.Rows.Count) return;
            SetManualResult(_manualGrid.Rows[e.RowIndex], "下拉欄位選項不合法", false);
        }

        private void BtnRead_Click(object sender, EventArgs e)
        {
            ReadManualRows(GetManualRows(true));
        }

        private void BtnWrite_Click(object sender, EventArgs e)
        {
            WriteManualRows(GetManualRows(true));
        }

        private void BtnIoAddBlock_Click(object sender, EventArgs e)
        {
            AddIoBlockRow(true, NormPlc(_cmbIoPlc.Text), _cmbIoDevice.Text, _txtIoStart.Text, (int)_numIoCount.Value, _txtIoTitle.Text);
            BuildIoListRows();
        }

        private void BtnIoRemoveBlock_Click(object sender, EventArgs e)
        {
            if (_ioBlockGrid == null) return;
            foreach (DataGridViewRow row in _ioBlockGrid.SelectedRows)
                if (!row.IsNewRow) _ioBlockGrid.Rows.Remove(row);
            BuildIoListRows();
        }

        private void BtnIoStart_Click(object sender, EventArgs e)
        {
            if (_clients.Count == 0) { Log("請先連線 PLC，再啟動 IO LIST 監看"); return; }
            if (_ioListPoints.Count == 0) BuildIoListRows();
            if (_ioListPoints.Count == 0) { Log("IO LIST 沒有可監看的點位"); return; }

            _ioTimer.Interval = Math.Max(100, (int)_numIoInterval.Value);
            _ioTimer.Start();
            _btnIoStart.Enabled = false;
            _btnIoStop.Enabled = true;
            ReadIoListOnce(true);
            Log("IO LIST 開始監看，週期 " + _ioTimer.Interval + " ms");
        }

        private void BtnIoStop_Click(object sender, EventArgs e)
        {
            StopIoMonitor();
            Log("IO LIST 已停止監看");
        }

        private void IoTimer_Tick(object sender, EventArgs e)
        {
            ReadIoListOnce(false);
        }

        private void BtnIoExport_Click(object sender, EventArgs e)
        {
            if (_ioListGrid == null || _ioListGrid.Rows.Count == 0) BuildIoListRows();
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "CSV 檔 (*.csv)|*.csv";
                dlg.FileName = "io-list.csv";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    var sb = new StringBuilder();
                    var headers = _ioListGrid.Columns.Cast<DataGridViewColumn>().Select(c => Csv(c.HeaderText));
                    sb.AppendLine(string.Join(",", headers.ToArray()));
                    foreach (DataGridViewRow row in _ioListGrid.Rows)
                    {
                        if (row.IsNewRow) continue;
                        var cells = _ioListGrid.Columns.Cast<DataGridViewColumn>()
                            .Select(c => Csv(CellText(row, c.Name)));
                        sb.AppendLine(string.Join(",", cells.ToArray()));
                    }
                    File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
                    Log("IO LIST 已匯出 CSV → " + dlg.FileName);
                }
                catch (Exception ex) { Log("IO LIST 匯出失敗: " + ex.Message); }
            }
        }

        private void AddDefaultIoBlockRows(bool clear)
        {
            if (_ioBlockGrid == null) return;
            if (clear) _ioBlockGrid.Rows.Clear();
            if (!clear && _ioBlockGrid.Rows.Count > 0) return;

            string plc = _cmbIoPlc == null ? "PLC1" : NormPlc(_cmbIoPlc.Text);
            AddIoBlockRow(true, plc, "X", "0", 32, "Remote Input (RX)");
            AddIoBlockRow(true, plc, "Y", "0", 32, "Remote Output (RY)");
            AddIoBlockRow(true, plc, "M", "0", 32, "Internal Relay");
            AddIoBlockRow(true, plc, "D", "0", 20, "Data Register");
            AddIoBlockRow(true, plc, "W", "0", 16, "Link Register");
        }

        private void AddIoBlockRow(bool enabled, string plcName, string device, string start, int count, string title)
        {
            if (_ioBlockGrid == null) return;
            int row = _ioBlockGrid.Rows.Add(enabled, NormPlc(plcName), NormalizeDevice(device),
                string.IsNullOrWhiteSpace(start) ? "0" : start.Trim(),
                Math.Max(1, Math.Min(4096, count)).ToString(CultureInfo.InvariantCulture),
                title ?? "");
            _ioBlockGrid.ClearSelection();
            _ioBlockGrid.Rows[row].Selected = true;
        }

        private void BuildIoListRows()
        {
            if (_ioBlockGrid == null || _ioListGrid == null) return;
            _ioBlockGrid.EndEdit();
            _ioListGrid.Rows.Clear();
            _ioListPoints.Clear();

            int blockId = 0;
            int validBlocks = 0;
            foreach (DataGridViewRow blockRow in _ioBlockGrid.Rows)
            {
                if (blockRow.IsNewRow) continue;
                if (!SafeBool(CellText(blockRow, "Enabled"), true)) continue;

                string plcName = NormPlc(CellText(blockRow, "Plc"));
                string deviceName = NormalizeDevice(CellText(blockRow, "Device"));
                string title = CellText(blockRow, "Title");
                if (string.IsNullOrWhiteSpace(title)) title = deviceName + " Monitor";
                int count = Math.Max(1, Math.Min(4096, SafeInt(CellText(blockRow, "Count"), 32)));

                try
                {
                    DeviceInfo device = GetDeviceInfoForPlc(plcName, deviceName);
                    int startNumber = ParseIoStartNumber(device, CellText(blockRow, "Start"));
                    ValidateIoBlockRange(plcName, device, startNumber, count);

                    for (int i = 0; i < count; i++)
                    {
                        int number = startNumber + i;
                        string address = FormatIoAddress(device, number);
                        PlcTag tag = FindIoTag(plcName, address);
                        int row = _ioListGrid.Rows.Add(title, plcName, address, device.IsBit ? "Bit" : "Word",
                            "", "", "", "", tag == null ? "" : tag.Name, tag == null ? "" : tag.Description, "", "Idle");
                        _ioListGrid.Rows[row].Tag = address;
                        _ioListGrid.Rows[row].Cells["Address"].Style.BackColor = Color.FromArgb(224, 247, 250);
                        _ioListGrid.Rows[row].Cells["Quality"].Style.ForeColor = UiPalette.Muted;
                        _ioListPoints.Add(new IoListPoint
                        {
                            BlockId = blockId,
                            RowIndex = row,
                            PlcName = plcName,
                            Device = device.Name,
                            Address = address,
                            Number = number,
                            Offset = i,
                            IsBit = device.IsBit
                        });
                    }
                    validBlocks++;
                }
                catch (Exception ex)
                {
                    int row = _ioListGrid.Rows.Add(title, plcName, deviceName, "", "", "", "", "", "", ex.Message, "", "設定錯誤");
                    _ioListGrid.Rows[row].Cells["Quality"].Style.ForeColor = UiPalette.Danger;
                }
                blockId++;
            }

            _lblIoStatus.Text = "已建立 " + validBlocks + " 個區塊 / " + _ioListPoints.Count + " 點";
        }

        private void ReadIoListOnce(bool logResult)
        {
            if (_ioRefreshing) return;
            if (_ioListPoints.Count == 0) BuildIoListRows();
            if (_ioListPoints.Count == 0) return;
            if (_clients.Count == 0)
            {
                if (logResult) Log("請先連線 PLC，再讀取 IO LIST");
                return;
            }

            _ioRefreshing = true;
            int okPoints = 0;
            int badBlocks = 0;
            try
            {
                foreach (var group in _ioListPoints.GroupBy(p => p.BlockId).ToArray())
                {
                    var points = group.OrderBy(p => p.Number).ToArray();
                    if (points.Length == 0) continue;
                    var first = points[0];
                    try
                    {
                        var client = GetRequiredClient(first.PlcName);
                        DeviceInfo device = GetDeviceInfoForPlc(first.PlcName, first.Device);
                        int min = points.Min(p => p.Number);
                        int max = points.Max(p => p.Number);
                        int count = max - min + 1;

                        if (first.IsBit)
                        {
                            bool[] values = client.ReadBoolArray(device, min, count);
                            foreach (var p in points)
                            {
                                UpdateIoPointValue(p, values[p.Number - min]);
                                okPoints++;
                            }
                        }
                        else
                        {
                            ushort[] values = client.ReadUInt16Array(device, min, count);
                            foreach (var p in points)
                            {
                                UpdateIoPointValue(p, values[p.Number - min]);
                                okPoints++;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        badBlocks++;
                        MarkIoBlockBad(points, ex.Message);
                    }
                }
                _lblIoStatus.ForeColor = badBlocks == 0 ? UiPalette.Good : UiPalette.Warning;
                _lblIoStatus.Text = "更新 " + okPoints + "/" + _ioListPoints.Count + " 點  "
                    + DateTime.Now.ToString("HH:mm:ss.fff") + (badBlocks > 0 ? "  Bad blocks: " + badBlocks : "");
            }
            finally
            {
                _ioRefreshing = false;
            }
        }

        private void UpdateIoPointValue(IoListPoint point, bool value)
        {
            if (point.RowIndex < 0 || point.RowIndex >= _ioListGrid.Rows.Count) return;
            var row = _ioListGrid.Rows[point.RowIndex];
            row.Cells["Value"].Value = value ? "ON" : "OFF";
            row.Cells["Dec"].Value = value ? "1" : "0";
            row.Cells["Hex"].Value = "";
            row.Cells["Binary"].Value = "";
            row.Cells["Time"].Value = DateTime.Now.ToString("HH:mm:ss.fff");
            row.Cells["Quality"].Value = "Good";
            row.Cells["Quality"].Style.ForeColor = UiPalette.Good;
            row.Cells["Value"].Style.BackColor = value ? UiPalette.Good : UiPalette.Surface;
            row.Cells["Value"].Style.ForeColor = value ? Color.White : UiPalette.Muted;
        }

        private void UpdateIoPointValue(IoListPoint point, ushort value)
        {
            if (point.RowIndex < 0 || point.RowIndex >= _ioListGrid.Rows.Count) return;
            var row = _ioListGrid.Rows[point.RowIndex];
            row.Cells["Value"].Value = value.ToString(CultureInfo.InvariantCulture);
            row.Cells["Dec"].Value = value.ToString(CultureInfo.InvariantCulture);
            row.Cells["Hex"].Value = "0x" + value.ToString("X4", CultureInfo.InvariantCulture);
            row.Cells["Binary"].Value = FormatWordBits(value);
            row.Cells["Time"].Value = DateTime.Now.ToString("HH:mm:ss.fff");
            row.Cells["Quality"].Value = "Good";
            row.Cells["Quality"].Style.ForeColor = UiPalette.Good;
            row.Cells["Value"].Style.BackColor = value == 0 ? UiPalette.Surface : UiPalette.AccentSoft;
            row.Cells["Value"].Style.ForeColor = UiPalette.Text;
        }

        private void MarkIoBlockBad(IEnumerable<IoListPoint> points, string message)
        {
            foreach (var point in points)
            {
                if (point.RowIndex < 0 || point.RowIndex >= _ioListGrid.Rows.Count) continue;
                var row = _ioListGrid.Rows[point.RowIndex];
                row.Cells["Time"].Value = DateTime.Now.ToString("HH:mm:ss.fff");
                row.Cells["Quality"].Value = "Bad";
                row.Cells["Quality"].ToolTipText = message;
                row.Cells["Quality"].Style.ForeColor = UiPalette.Danger;
                row.Cells["Value"].Style.BackColor = Color.FromArgb(254, 226, 226);
                row.Cells["Value"].Style.ForeColor = UiPalette.Danger;
            }
        }

        private void BtnRaw_Click(object sender, EventArgs e)
        {
            if (!EnsureConnected()) return;
            try { _txtRawResp.Text = _client.SendRawHex(_txtRawSend.Text, (int)_numRawLen.Value); }
            catch (Exception ex) { _txtRawResp.Text = "錯誤: " + ex.Message; }
        }

        private void BtnDiagFromTop_Click(object sender, EventArgs e)
        {
            _txtDiagIp.Text = _txtIp.Text.Trim();
            _txtDiagPort.Text = _txtPort.Text.Trim();
            SetCombo(_cmbDiagSeries, _cmbSeries.Text);
            if (string.IsNullOrWhiteSpace(_txtDiagAddress.Text)) _txtDiagAddress.Text = "D0";
        }

        private void BtnDiagRun_Click(object sender, EventArgs e)
        {
            string ip = _txtDiagIp.Text.Trim();
            string portText = _txtDiagPort.Text.Trim();
            string address = _txtDiagAddress.Text.Trim();
            int port;
            if (string.IsNullOrWhiteSpace(ip)) { Log("通訊診斷失敗: IP 不可空白"); return; }
            if (!int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) || port <= 0 || port > 65535)
            {
                Log("通訊診斷失敗: Port 格式錯誤");
                return;
            }
            if (string.IsNullOrWhiteSpace(address)) { Log("通訊診斷失敗: 測試位址不可空白"); return; }

            PlcSeries series = ParseSeriesText(_cmbDiagSeries.Text);
            int timeout = (int)_numDiagTimeout.Value;
            ClearDiagnostics();
            _btnDiagRun.Enabled = false;
            _lblDiagStatus.ForeColor = UiPalette.Warning;
            _lblDiagStatus.Text = "診斷中...";
            _txtDiagSummary.Text = "正在測試 Ping / TCP / SLMP Binary / SLMP ASCII";

            ThreadPool.QueueUserWorkItem(delegate
            {
                var report = RunCommunicationDiagnostic(ip, port, series, address, timeout);
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        RenderCommunicationDiagnostic(report);
                        _btnDiagRun.Enabled = true;
                        Log("通訊診斷完成: " + report.Summary);
                    });
                }
                catch { }
            });
        }

        private void ClearDiagnostics()
        {
            if (_diagGrid != null) _diagGrid.Rows.Clear();
            if (_txtDiagRawSend != null) _txtDiagRawSend.Clear();
            if (_txtDiagRawResp != null) _txtDiagRawResp.Clear();
            if (_txtDiagAdvice != null) _txtDiagAdvice.Text = "";
            if (_txtDiagSummary != null) _txtDiagSummary.Text = "尚未診斷";
            if (_lblDiagStatus != null)
            {
                _lblDiagStatus.ForeColor = UiPalette.Muted;
                _lblDiagStatus.Text = "輸入 PLC IP/Port 後按開始診斷，系統會自動測 Binary / ASCII";
            }
        }

        private CommunicationDiagnosticReport RunCommunicationDiagnostic(string ip, int port, PlcSeries series, string address, int timeoutMs)
        {
            var report = new CommunicationDiagnosticReport();
            report.Ping = ProbePing(ip, timeoutMs);
            report.Tcp = ProbeTcpPort(ip, port, timeoutMs);
            if (report.Tcp.Ok)
            {
                report.Binary = ProbeSlmpFrame(ip, port, series, FrameType.Binary, address, timeoutMs);
                report.Ascii = ProbeSlmpFrame(ip, port, series, FrameType.Ascii, address, timeoutMs);
            }
            else
            {
                report.Binary.ConnectMessage = "略過，TCP Port 未通";
                report.Ascii.ConnectMessage = "略過，TCP Port 未通";
            }
            report.Summary = BuildDiagnosticSummary(report);
            report.Advice = BuildDiagnosticAdvice(report);
            return report;
        }

        private static ProbeResult ProbePing(string ip, int timeoutMs)
        {
            var result = new ProbeResult();
            var sw = Stopwatch.StartNew();
            try
            {
                using (var ping = new Ping())
                {
                    var reply = ping.Send(ip, Math.Max(100, Math.Min(timeoutMs, 5000)));
                    sw.Stop();
                    result.ElapsedMs = (int)sw.ElapsedMilliseconds;
                    result.Ok = reply != null && reply.Status == IPStatus.Success;
                    result.Message = result.Ok
                        ? "OK " + result.ElapsedMs + " ms"
                        : "NG " + (reply == null ? "No reply" : reply.Status.ToString());
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                result.ElapsedMs = (int)sw.ElapsedMilliseconds;
                result.Ok = false;
                result.Message = "NG " + ex.Message;
            }
            return result;
        }

        private static ProbeResult ProbeTcpPort(string ip, int port, int timeoutMs)
        {
            var result = new ProbeResult();
            var sw = Stopwatch.StartNew();
            Socket socket = null;
            IAsyncResult async = null;
            try
            {
                socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                async = socket.BeginConnect(ip, port, null, null);
                bool completed = async.AsyncWaitHandle.WaitOne(Math.Max(100, timeoutMs), false);
                sw.Stop();
                result.ElapsedMs = (int)sw.ElapsedMilliseconds;
                if (!completed)
                {
                    result.Ok = false;
                    result.Message = "Timeout " + result.ElapsedMs + " ms";
                    return result;
                }
                socket.EndConnect(async);
                result.Ok = true;
                result.Message = "OK " + result.ElapsedMs + " ms";
            }
            catch (Exception ex)
            {
                sw.Stop();
                result.ElapsedMs = (int)sw.ElapsedMilliseconds;
                result.Ok = false;
                result.Message = "NG " + ex.Message;
            }
            finally
            {
                try { if (async != null && async.AsyncWaitHandle != null) async.AsyncWaitHandle.Close(); } catch { }
                try { if (socket != null) socket.Close(); } catch { }
            }
            return result;
        }

        private FrameProbeResult ProbeSlmpFrame(string ip, int port, PlcSeries series, FrameType frame, string address, int timeoutMs)
        {
            var result = new FrameProbeResult { Frame = frame };
            var sw = Stopwatch.StartNew();
            SlmpClient client = null;
            try
            {
                client = new SlmpClient(ip, port, series)
                {
                    Frame = frame,
                    TimeoutMs = Math.Max(100, timeoutMs),
                    UsePingBeforeConnect = false
                };
                bool connected = client.Connect();
                sw.Stop();
                result.ConnectMs = (int)sw.ElapsedMilliseconds;
                result.ConnectOk = connected;
                result.ConnectMessage = connected ? "OK " + result.ConnectMs + " ms" : "NG " + result.ConnectMs + " ms";
                if (connected)
                {
                    result.Slmp = client.DiagnosticReadUInt16(address);
                }
                else
                {
                    result.Slmp = new SlmpDiagnosticResult
                    {
                        Frame = frame,
                        ErrorMessage = "TCP connect failed",
                        EndCodeDescription = "TCP 連線失敗"
                    };
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                result.ConnectMs = (int)sw.ElapsedMilliseconds;
                result.ConnectOk = false;
                result.ConnectMessage = "NG " + ex.Message;
                result.Slmp = new SlmpDiagnosticResult
                {
                    Frame = frame,
                    ErrorMessage = ex.Message,
                    EndCodeDescription = "本地例外"
                };
            }
            finally
            {
                try { if (client != null) client.Close(); } catch { }
            }
            return result;
        }

        private void RenderCommunicationDiagnostic(CommunicationDiagnosticReport report)
        {
            if (_diagGrid == null) return;
            _diagGrid.Rows.Clear();

            AddDiagnosticRow("Ping", report.Ping.Message, report.Ping.Message,
                report.Ping.Ok ? "ICMP 有回應" : "ICMP 無回應；若 TCP 正常，可能只是禁止 Ping",
                report.Ping.Ok, report.Ping.Ok);
            AddDiagnosticRow("TCP Port", report.Tcp.Message, report.Tcp.Message,
                report.Tcp.Ok ? "IP/Port 可建立 TCP 連線" : "Port 不通，優先檢查 PLC Ethernet/防火牆/IP/Port",
                report.Tcp.Ok, report.Tcp.Ok);
            AddDiagnosticRow("Connect", report.Binary.ConnectMessage, report.Ascii.ConnectMessage,
                "比較兩種幀在同一 Port 的 TCP connect 耗時",
                report.Binary.ConnectOk, report.Ascii.ConnectOk);
            AddDiagnosticRow("SLMP 讀取", FormatSlmpStatus(report.Binary.Slmp), FormatSlmpStatus(report.Ascii.Slmp),
                "哪一種幀成功，就使用那一種 Frame 設定",
                report.Binary.Slmp.Success, report.Ascii.Slmp.Success);
            AddDiagnosticRow("EndCode", FormatEndCode(report.Binary.Slmp), FormatEndCode(report.Ascii.Slmp),
                "有 EndCode 代表 PLC 有回應，可依代碼查位址/指令/點數",
                report.Binary.Slmp.EndCode == 0, report.Ascii.Slmp.EndCode == 0);
            AddDiagnosticRow("讀值", EmptyDash(report.Binary.Slmp.ValueText), EmptyDash(report.Ascii.Slmp.ValueText),
                "測試位址 UInt16 讀取結果",
                report.Binary.Slmp.Success, report.Ascii.Slmp.Success);

            _txtDiagRawSend.Text = "Binary:\r\n" + EmptyDash(report.Binary.Slmp.RequestHex)
                + "\r\n\r\nASCII:\r\n" + EmptyDash(report.Ascii.Slmp.RequestHex);
            _txtDiagRawResp.Text = "Binary:\r\n" + EmptyDash(report.Binary.Slmp.ResponseHex)
                + "\r\n\r\nASCII:\r\n" + EmptyDash(report.Ascii.Slmp.ResponseHex);
            _txtDiagAdvice.Text = report.Advice;
            _txtDiagSummary.Text = report.Summary;
            _lblDiagStatus.ForeColor = (report.Binary.Slmp.Success || report.Ascii.Slmp.Success) ? UiPalette.Good : UiPalette.Warning;
            _lblDiagStatus.Text = "診斷完成 " + DateTime.Now.ToString("HH:mm:ss");
        }

        private void AddDiagnosticRow(string step, string binary, string ascii, string meaning, bool binaryOk, bool asciiOk)
        {
            int rowIndex = _diagGrid.Rows.Add(step, binary, ascii, meaning);
            var row = _diagGrid.Rows[rowIndex];
            row.Cells["Binary"].Style.ForeColor = binaryOk ? UiPalette.Good : UiPalette.Danger;
            row.Cells["Ascii"].Style.ForeColor = asciiOk ? UiPalette.Good : UiPalette.Danger;
        }

        private static string FormatSlmpStatus(SlmpDiagnosticResult result)
        {
            if (result == null) return "-";
            if (result.Success) return "OK " + result.ElapsedMs + " ms";
            if (!string.IsNullOrWhiteSpace(result.ErrorMessage)) return "NG " + result.ErrorMessage;
            return "NG";
        }

        private static string FormatEndCode(SlmpDiagnosticResult result)
        {
            if (result == null) return "-";
            if (result.EndCode >= 0)
                return "0x" + result.EndCode.ToString("X4", CultureInfo.InvariantCulture) + " " + result.EndCodeDescription;
            return string.IsNullOrWhiteSpace(result.EndCodeDescription) ? "-" : result.EndCodeDescription;
        }

        private static string EmptyDash(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "-" : text;
        }

        private static string BuildDiagnosticSummary(CommunicationDiagnosticReport report)
        {
            if (!report.Tcp.Ok)
                return "TCP Port 未通，優先判斷為對方 Port/網路/防火牆/PLC Ethernet 設定問題";
            if (report.Binary.Slmp.Success && !report.Ascii.Slmp.Success)
                return "Binary 成功，請使用 Binary 幀";
            if (!report.Binary.Slmp.Success && report.Ascii.Slmp.Success)
                return "ASCII 成功，請使用 ASCII 幀";
            if (report.Binary.Slmp.Success && report.Ascii.Slmp.Success)
                return "Binary/ASCII 都有回應，請依 PLC 設定固定使用其中一種";
            if (HasPlcEndCode(report.Binary.Slmp) || HasPlcEndCode(report.Ascii.Slmp))
                return "PLC 有回 EndCode，代表對方收到封包，請依 EndCode 檢查位址/指令/點數/權限";
            return "TCP 可連但 SLMP 無有效回應，請檢查 SLMP/MC 協定啟用、Port、幀格式與 PLC 允許來源";
        }

        private static string BuildDiagnosticAdvice(CommunicationDiagnosticReport report)
        {
            var sb = new StringBuilder();
            sb.AppendLine("判讀建議");
            sb.AppendLine("");

            if (!report.Ping.Ok)
            {
                sb.AppendLine("- Ping 無回應：可能是 IP 錯、不同網段、線路/交換器問題、PLC 關閉，或現場禁止 ICMP。");
                if (report.Tcp.Ok) sb.AppendLine("- 但 TCP Port 有通，所以 Ping 不通不一定是問題，可能只是 ICMP 被擋。");
            }
            else
            {
                sb.AppendLine("- Ping OK：網路路徑大致存在。");
            }

            if (!report.Tcp.Ok)
            {
                sb.AppendLine("- TCP Port 不通：優先檢查 PLC IP、Port、Ethernet 模組設定、SLMP/MC Protocol 是否啟用、防火牆或網段。");
                sb.AppendLine("- 這種情況通常不是我方封包內容問題，因為連 TCP 都沒有建立。");
                return sb.ToString();
            }

            sb.AppendLine("- TCP Port OK：你的電腦可以連到對方 Port。");

            if (!report.Binary.ConnectOk && !report.Ascii.ConnectOk)
            {
                sb.AppendLine("- TCP 探測成功但正式連線失敗：可能 PLC 同時連線數已滿、既有監控連線佔用，或對方在握手後立即關閉連線。");
            }

            bool binaryOk = report.Binary.Slmp.Success;
            bool asciiOk = report.Ascii.Slmp.Success;
            if (binaryOk || asciiOk)
            {
                sb.AppendLine("- SLMP 測試讀取成功：PLC 有收到並正確回應。");
                sb.AppendLine(binaryOk && !asciiOk ? "- 建議目前 PLC 連線設定使用 Binary。" :
                    !binaryOk && asciiOk ? "- 建議目前 PLC 連線設定使用 ASCII。" :
                    "- Binary/ASCII 都成功，現場仍建議固定一種設定避免混淆。");
                return sb.ToString();
            }

            AppendEndCodeAdvice(sb, "Binary", report.Binary.Slmp);
            AppendEndCodeAdvice(sb, "ASCII", report.Ascii.Slmp);

            if (HasPlcEndCode(report.Binary.Slmp) || HasPlcEndCode(report.Ascii.Slmp))
            {
                sb.AppendLine("- 有 EndCode 表示 PLC 有回應，所以不是「對方完全沒收到」。");
                sb.AppendLine("- 請優先檢查測試位址是否存在、讀取點數是否超出、軟元件是否支援、Frame/CPU 型號是否匹配。");
            }
            else
            {
                sb.AppendLine("- TCP 已通但兩種幀都沒有有效 SLMP 回應：常見原因是 PLC Port 不是 SLMP/MC、MC 協定未啟用、幀格式與 PLC 設定不一致、或 PLC 只允許指定來源 IP。");
                sb.AppendLine("- 若 Wireshark 看得到 request 送出但完全無 response，偏向對方 PLC/Ethernet 設定或現場網路過濾。");
                sb.AppendLine("- 若 Wireshark 看得到 response 但本系統沒顯示，才偏向我方接收/解析問題。");
            }

            return sb.ToString();
        }

        private static void AppendEndCodeAdvice(StringBuilder sb, string frameName, SlmpDiagnosticResult result)
        {
            if (!HasPlcEndCode(result)) return;
            sb.AppendLine("- " + frameName + " EndCode "
                + "0x" + result.EndCode.ToString("X4", CultureInfo.InvariantCulture)
                + "：" + result.EndCodeDescription);
        }

        private static bool HasPlcEndCode(SlmpDiagnosticResult result)
        {
            return result != null && result.EndCode > 0;
        }

        private void ScenarioToolbox_MouseDown(object sender, MouseEventArgs e)
        {
            int index = _scenarioToolbox.IndexFromPoint(e.Location);
            if (index < 0) return;
            var kind = NodeKindFromText(Convert.ToString(_scenarioToolbox.Items[index]));
            _scenarioToolbox.DoDragDrop(kind, DragDropEffects.Copy);
        }

        private void ScenarioToolbox_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            string text = Convert.ToString(_scenarioToolbox.Items[e.Index]);
            var kind = NodeKindFromText(text);
            Color accent = NodeAccent(kind);
            Rectangle r = e.Bounds;
            r.Inflate(-7, -6);

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var back = new SolidBrush(Color.White))
            using (var border = new Pen(Color.FromArgb(210, 218, 229)))
            using (var path = RoundRect(r, 8))
            {
                e.Graphics.FillPath(back, path);
                e.Graphics.DrawPath(border, path);
            }

            using (var b = new SolidBrush(accent))
            using (var badge = RoundRect(new Rectangle(r.Left + 9, r.Top + 12, 28, 24), 7))
                e.Graphics.FillPath(b, badge);

            string code = ScenarioCanvas.NodeCode(kind);
            using (var codeFont = new Font("Segoe UI", 7.5F, FontStyle.Bold))
            using (var titleFont = new Font("Segoe UI", 9.5F, FontStyle.Bold))
            using (var hintFont = new Font("Segoe UI", 7.8F))
            {
                TextRenderer.DrawText(e.Graphics, code, codeFont,
                    new Rectangle(r.Left + 8, r.Top + 12, 30, 24), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(e.Graphics, text, titleFont,
                    new Rectangle(r.Left + 46, r.Top + 10, r.Width - 52, 18), UiPalette.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(e.Graphics, "拖曳到畫布", hintFont,
                    new Rectangle(r.Left + 46, r.Top + 29, r.Width - 52, 16), UiPalette.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
        }

        private void ScenarioCanvas_SelectedNodeChanged(object sender, ScenarioNodeEventArgs e)
        {
            PopulateNodeEditor(e.Node);
        }

        private void BtnApplyNode_Click(object sender, EventArgs e)
        {
            if (_scenarioCanvas == null || _scenarioCanvas.SelectedNode == null)
            {
                Log("請先選取畫布上的節點");
                return;
            }

            try
            {
                _scenarioCanvas.ApplySelected(delegate (ScenarioNode node)
                {
                    if (IsConditionNode(node.Kind))
                    {
                        node.PlcName = NormPlc(_cmbTriggerPlc.Text);
                        node.Address = _txtTriggerAddr.Text.Trim();
                        node.Type = ParseType(_cmbTriggerType.Text);
                        node.Mode = ParseMode(_cmbTriggerMode.Text);
                        node.Value = _txtTriggerValue.Text.Trim();
                        if (node.Kind == ScenarioNodeKind.WaitCondition)
                            node.DelayMs = (int)_numScenarioDelay.Value;
                    }
                    else if (IsActionNode(node.Kind))
                    {
                        node.PlcName = NormPlc(_cmbActionPlc.Text);
                        node.Address = _txtActionAddr.Text.Trim();
                        node.Type = ParseType(_cmbActionType.Text);
                        node.Value = _txtActionValue.Text.Trim();
                        node.Options = node.Kind == ScenarioNodeKind.Http ? "POST" : node.Options;
                        if (node.Kind == ScenarioNodeKind.Pulse)
                        {
                            node.DelayMs = (int)_numScenarioDelay.Value;
                            node.PulseOffValue = node.Type == DataType.Bool ? "OFF" : "0";
                        }
                    }
                    else if (node.Kind == ScenarioNodeKind.Delay || node.Kind == ScenarioNodeKind.Timeout)
                    {
                        node.DelayMs = (int)_numScenarioDelay.Value;
                    }
                    else if (node.Kind == ScenarioNodeKind.Retry)
                    {
                        node.Value = _txtActionValue.Text.Trim();
                        node.DelayMs = (int)_numScenarioDelay.Value;
                    }
                    else if (node.Kind == ScenarioNodeKind.Alarm)
                    {
                        node.Address = _txtActionAddr.Text.Trim();
                        node.Value = _txtActionValue.Text.Trim();
                        node.Options = "Critical";
                    }
                });
            }
            catch (Exception ex) { Log("套用節點失敗: " + ex.Message); }
        }

        private void ScenarioGrid_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var rule = _scenarioGrid.Rows[e.RowIndex].Tag as ScenarioRule;
            if (rule == null || _scenarioCanvas == null) return;
            LoadRuleToEditor(rule);
        }

        private void BtnAddRule_Click(object sender, EventArgs e)
        {
            try
            {
                var rule = BuildScenarioRuleFromEditor();
                ValidateScenarioRule(rule);
                lock (_scenarioRules) { _scenarioRules.Add(rule); }
                RefreshScenarioGrid();
                ApplyScenarioRules();
                UpdateStatusSummary();
                Log("新增劇本 " + rule.Name + ": " + FormatRuleWhen(rule) + " → " + FormatRuleThen(rule));
            }
            catch (Exception ex) { Log("新增劇本失敗: " + ex.Message); }
        }

        private void BtnDelRule_Click(object sender, EventArgs e)
        {
            foreach (DataGridViewRow row in _scenarioGrid.SelectedRows)
            {
                var r = row.Tag as ScenarioRule;
                if (r != null) lock (_scenarioRules) { _scenarioRules.Remove(r); }
            }
            RefreshScenarioGrid();
            ApplyScenarioRules();
            UpdateStatusSummary();
        }

        private void BtnSaveRules_Click(object sender, EventArgs e)
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "劇本檔 (*.json)|*.json";
                dlg.FileName = "scenario.json";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    ScenarioRule[] snap;
                    lock (_scenarioRules) { snap = _scenarioRules.ToArray(); }
                    ScenarioStore.Save(dlg.FileName, snap);
                    Log("已存劇本 " + snap.Length + " 條 → " + dlg.FileName);
                }
                catch (Exception ex) { Log("存劇本失敗: " + ex.Message); }
            }
        }

        private void BtnLoadRules_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = "劇本檔 (*.json)|*.json|所有檔案 (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var loaded = ScenarioStore.Load(dlg.FileName);
                    foreach (var r in loaded) ValidateScenarioRule(r);
                    lock (_scenarioRules) { _scenarioRules.Clear(); _scenarioRules.AddRange(loaded); }
                    RefreshScenarioGrid();
                    if (loaded.Count > 0) LoadRuleToEditor(loaded[0]);
                    ApplyScenarioRules();
                    Log("已載入劇本 " + loaded.Count + " 條 ← " + dlg.FileName);
                }
                catch (Exception ex) { Log("載劇本失敗: " + ex.Message); }
            }
        }

        private void BtnValidateRules_Click(object sender, EventArgs e)
        {
            var result = ValidateScenarioRulesForUi(true);
            if (result != null && result.IsValid)
                Log("劇本驗證通過");
        }

        private void BtnSimulateRule_Click(object sender, EventArgs e)
        {
            try
            {
                ScenarioRule rule = null;
                if (_scenarioGrid != null && _scenarioGrid.SelectedRows.Count > 0)
                    rule = _scenarioGrid.SelectedRows[0].Tag as ScenarioRule;
                if (rule == null) rule = BuildScenarioRuleFromEditor();

                ValidateScenarioRule(rule);
                var resolved = TagResolver.ResolveRule(rule, GetTagsSnapshot());
                string message = "模擬劇本 " + resolved.Name + ": " + FormatRuleThen(resolved) + "，未寫入 PLC";
                Log(message);
                UpdateScenarioStatus(rule.Name, "模擬 " + DateTime.Now.ToString("HH:mm:ss"));
            }
            catch (Exception ex) { Log("模擬劇本失敗: " + ex.Message); }
        }

        // =========================================================
        //  監控事件(背景執行緒 → UI 需 Invoke)
        // =========================================================
        private void Monitor_TagChanged(object sender, TagChangedEventArgs e)
        {
            if (_scenarioEngine != null) _scenarioEngine.Evaluate(e.Tag);
            RecordTagValueSafe(e.Tag);
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    foreach (DataGridViewRow row in _grid.Rows)
                    {
                        if (ReferenceEquals(row.Tag, e.Tag))
                        {
                            row.Cells["Value"].Value = e.Tag.ValueText;
                            row.Cells["Time"].Value = e.Tag.Timestamp.ToString("HH:mm:ss.fff");
                            row.Cells["Quality"].Value = e.Tag.Ok ? "Good" : "Bad";
                            row.Cells["Quality"].Style.ForeColor = e.Tag.Ok ? Color.DarkGreen : Color.Red;
                            break;
                        }
                    }
                });
            }
            catch { }
        }

        private void Monitor_ConnectionChanged(string plcName, bool connected)
        {
            if (IsDisposed) return;
            try { BeginInvoke((Action)delegate { SetPlcStatus(plcName, connected ? "Connected" : "Disconnected"); SetStatus(_clients.Count > 0); Log(NormPlc(plcName) + (connected ? " 連線恢復" : " 連線中斷，嘗試重連…")); }); }
            catch { }
        }

        private void Monitor_Error(string plcName, Exception ex)
        {
            if (IsDisposed) return;
            try { BeginInvoke((Action)delegate { Log(NormPlc(plcName) + " 監控錯誤: " + ex.Message); }); }
            catch { }
        }

        private void Scenario_RuleFired(object sender, ScenarioRuleEventArgs e)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    UpdateScenarioStatus(e.Rule.Name, "已執行 " + DateTime.Now.ToString("HH:mm:ss"));
                    Log("劇本執行 " + e.Rule.Name + ": " + e.Message);
                    RecordScenarioRunSafe(e.Rule, e.Message);
                });
            }
            catch { }
        }

        private void Scenario_Error(object sender, Exception ex)
        {
            if (IsDisposed) return;
            try { BeginInvoke((Action)delegate { Log("劇本錯誤: " + ex.Message); }); }
            catch { }
        }

        private string HandleScenarioExternalAction(ScenarioRule rule, ScenarioActionStep action)
        {
            if (action == null) return "";
            switch (action.Kind)
            {
                case ScenarioActionKind.ApplyRecipe:
                    return ApplyRecipeFromScenario(action.Address, action.Value);
                case ScenarioActionKind.DbRecord:
                    ApplyDbSettingsFromUi();
                    _dbRecorder.InsertScenarioData(rule == null ? "" : rule.Name, action.Address ?? "", action.Value ?? "");
                    return "DB record " + (action.Address ?? "");
                case ScenarioActionKind.RaiseAlarm:
                    Log("劇本告警 " + (action.Address ?? rule.Name) + ": " + (action.Value ?? ""));
                    return "Alarm " + (action.Address ?? "");
                case ScenarioActionKind.MqttPublish:
                    Log("劇本 MQTT publish " + (action.Address ?? "") + ": " + (action.Value ?? ""));
                    return "MQTT " + (action.Address ?? "");
                case ScenarioActionKind.OpcUaWrite:
                    Log("劇本 OPC UA write " + (action.Address ?? "") + " = " + (action.Value ?? ""));
                    return "OPC UA " + (action.Address ?? "");
                default:
                    throw new NotSupportedException("不支援的劇本外部動作: " + action.Kind);
            }
        }

        private string ApplyRecipeFromScenario(string address, string value)
        {
            ApplyDbSettingsFromUi();
            string recipeName = string.IsNullOrWhiteSpace(address) ? value : address;
            var items = _dbRecorder.LoadRecipe(recipeName);
            if (items.Count == 0) throw new InvalidOperationException("配方沒有項目: " + recipeName);
            int ok = 0;
            foreach (var item in items)
            {
                string plcName = NormPlc(item.PlcName);
                string target = ResolveRecipeAddress(item);
                GetRequiredClient(plcName).WriteValue(target, item.Type, item.Value, item.StringWords <= 0 ? 8 : item.StringWords);
                ok++;
            }
            return "Recipe " + recipeName + " applied " + ok + " items";
        }

        // =========================================================
        //  輔助
        // =========================================================
        private bool EnsureConnected()
        {
            if (_clients.Count > 0) return true;
            Log("請先連線");
            return false;
        }

        private PlcSeries SelectedSeries()
        {
            return _cmbSeries.SelectedIndex == 0 ? PlcSeries.Fx5u : PlcSeries.QrL;
        }

        private PlcProfile GetCurrentProfile()
        {
            return PlcProfileCatalog.Get(SelectedSeries());
        }

        private object[] PlcNameItems()
        {
            var names = _plcConnections.Select(c => NormPlc(c.Name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return names.Length == 0 ? new object[] { "PLC1" } : names.Cast<object>().ToArray();
        }

        private PlcProfile GetProfileForPlc(string plcName)
        {
            string name = NormPlc(plcName);
            var conn = _plcConnections.FirstOrDefault(c => string.Equals(NormPlc(c.Name), name, StringComparison.OrdinalIgnoreCase));
            return PlcProfileCatalog.Get(conn == null ? SelectedSeries() : conn.Series);
        }

        private void BtnPlcAdd_Click(object sender, EventArgs e)
        {
            try
            {
                var conn = new PlcConnectionSettings
                {
                    Name = NormPlc(_txtPlcName.Text),
                    Ip = _txtPlcIp.Text.Trim(),
                    Port = int.Parse(_txtPlcPort.Text.Trim(), CultureInfo.InvariantCulture),
                    Series = ParseSeriesText(_cmbPlcSeries.Text),
                    Frame = ParseFrameText(_cmbPlcFrame.Text),
                    UsePingBeforeConnect = _chkPlcPing.Checked,
                    Enabled = _chkPlcEnabled.Checked
                };
                UpsertPlcConnection(conn);
                RefreshPlcGrid();
                RefreshPlcChoices();
                Log("已加入/更新 PLC " + conn.Name);
            }
            catch (Exception ex) { Log("PLC 設定失敗: " + ex.Message); }
        }

        private void BtnPlcDel_Click(object sender, EventArgs e)
        {
            if (_plcGrid == null) return;
            foreach (DataGridViewRow row in _plcGrid.SelectedRows)
            {
                string name = NormPlc(CellText(row, "Name"));
                _plcConnections.RemoveAll(c => string.Equals(NormPlc(c.Name), name, StringComparison.OrdinalIgnoreCase));
                if (_clients.ContainsKey(name)) { try { _clients[name].Close(); } catch { } _clients.Remove(name); }
                if (_monitors.ContainsKey(name)) { try { _monitors[name].Stop(); } catch { } _monitors.Remove(name); }
            }
            if (_plcConnections.Count == 0) _plcConnections.Add(new PlcConnectionSettings());
            RefreshPlcGrid();
            RefreshPlcChoices();
        }

        private void PlcGrid_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var row = _plcGrid.Rows[e.RowIndex];
            _txtPlcName.Text = CellText(row, "Name");
            _txtPlcIp.Text = CellText(row, "Ip");
            _txtPlcPort.Text = CellText(row, "Port");
            SetCombo(_cmbPlcSeries, CellText(row, "Series"));
            SetCombo(_cmbPlcFrame, CellText(row, "Frame"));
            _chkPlcPing.Checked = SafeBool(CellText(row, "Ping"), false);
            _chkPlcEnabled.Checked = SafeBool(CellText(row, "Enabled"), true);
        }

        private void RefreshPlcGrid()
        {
            if (_plcGrid == null) return;
            _plcGrid.Rows.Clear();
            foreach (var c in _plcConnections)
            {
                int row = _plcGrid.Rows.Add(NormPlc(c.Name), c.Ip, c.Port.ToString(CultureInfo.InvariantCulture),
                    SeriesText(c.Series), c.Frame == FrameType.Ascii ? "ASCII" : "Binary",
                    c.UsePingBeforeConnect, c.Enabled, _clients.ContainsKey(NormPlc(c.Name)) ? "Connected" : "Idle");
                _plcGrid.Rows[row].Cells["Status"].Style.ForeColor = _clients.ContainsKey(NormPlc(c.Name)) ? UiPalette.Good : UiPalette.Muted;
            }
        }

        private void ReadPlcGridIntoConnections()
        {
            if (_plcGrid == null) return;
            _plcGrid.EndEdit();
            var list = new List<PlcConnectionSettings>();
            foreach (DataGridViewRow row in _plcGrid.Rows)
            {
                if (row.IsNewRow) continue;
                string name = NormPlc(CellText(row, "Name"));
                if (string.IsNullOrWhiteSpace(name)) continue;
                list.Add(new PlcConnectionSettings
                {
                    Name = name,
                    Ip = string.IsNullOrWhiteSpace(CellText(row, "Ip")) ? "127.0.0.1" : CellText(row, "Ip").Trim(),
                    Port = SafeInt(CellText(row, "Port"), 2050),
                    Series = ParseSeriesText(CellText(row, "Series")),
                    Frame = ParseFrameText(CellText(row, "Frame")),
                    UsePingBeforeConnect = SafeBool(CellText(row, "Ping"), false),
                    Enabled = SafeBool(CellText(row, "Enabled"), true)
                });
            }
            _plcConnections.Clear();
            _plcConnections.AddRange(list);
            if (_plcConnections.Count == 0) _plcConnections.Add(new PlcConnectionSettings());
            RefreshPlcChoices();
        }

        private void UpsertPlcConnection(PlcConnectionSettings conn)
        {
            string name = NormPlc(conn.Name);
            for (int i = 0; i < _plcConnections.Count; i++)
            {
                if (string.Equals(NormPlc(_plcConnections[i].Name), name, StringComparison.OrdinalIgnoreCase))
                {
                    _plcConnections[i] = conn;
                    return;
                }
            }
            _plcConnections.Add(conn);
        }

        private void SyncDefaultPlcFromTopBar()
        {
            try
            {
                UpsertPlcConnection(new PlcConnectionSettings
                {
                    Name = "PLC1",
                    Ip = _txtIp.Text.Trim(),
                    Port = int.Parse(_txtPort.Text.Trim(), CultureInfo.InvariantCulture),
                    Series = SelectedSeries(),
                    Frame = _cmbFrame.SelectedIndex == 0 ? FrameType.Binary : FrameType.Ascii,
                    UsePingBeforeConnect = _chkPing.Checked,
                    Enabled = true
                });
                RefreshPlcChoices();
            }
            catch { }
        }

        private void RefreshPlcChoices()
        {
            object[] names = PlcNameItems();
            SetComboItems(_cmbTagPlc, names);
            SetComboItems(_cmbTriggerPlc, names);
            SetComboItems(_cmbActionPlc, names);
            SetComboItems(_cmbIoPlc, names);
            if (_manualGrid != null && _manualGrid.Columns.Contains("Plc"))
            {
                var col = _manualGrid.Columns["Plc"] as DataGridViewComboBoxColumn;
                if (col != null) col.DataSource = names;
            }
            if (_ioBlockGrid != null && _ioBlockGrid.Columns.Contains("Plc"))
            {
                var col = _ioBlockGrid.Columns["Plc"] as DataGridViewComboBoxColumn;
                if (col != null) col.DataSource = names;
            }
        }

        private void ConnectAllPlcs()
        {
            try
            {
                ReadPlcGridIntoConnections();
                CloseAllClients();
                _scenarioEngine = new ScenarioEngine(GetClient);
                _scenarioEngine.ExternalActionHandler = HandleScenarioExternalAction;
                _scenarioEngine.SimulationMode = _chkScenarioSimulation != null && _chkScenarioSimulation.Checked;
                _scenarioEngine.RuleFired += Scenario_RuleFired;
                _scenarioEngine.Error += Scenario_Error;

                foreach (var c in _plcConnections.Where(p => p.Enabled))
                {
                    var client = new SlmpClient(c.Ip, c.Port, c.Series)
                    {
                        Frame = c.Frame,
                        UsePingBeforeConnect = c.UsePingBeforeConnect
                    };
                    bool ok = client.Connect();
                    SetPlcStatus(c.Name, ok ? "Connected" : "Failed");
                    if (!ok)
                    {
                        Log(c.Name + " 連線失敗");
                        continue;
                    }

                    string name = NormPlc(c.Name);
                    _clients[name] = client;
                    var monitor = SetupMonitor(name, client);
                    _monitors[name] = monitor;
                    if (_client == null)
                    {
                        _client = client;
                        _monitor = monitor;
                    }
                    Log("已連線 " + name + " → " + c.Ip + ":" + c.Port + " (" + (c.Frame == FrameType.Ascii ? "ASCII" : "Binary") + ")");
                }

                SetStatus(_clients.Count > 0);
                _btnConnect.Text = _clients.Count > 0 ? "中斷" : "連線";
                ApplyScenarioRules();
            }
            catch (Exception ex) { Log("連線錯誤: " + ex.Message); }
        }

        private SlmpClient GetClient(string plcName)
        {
            SlmpClient client;
            return _clients.TryGetValue(NormPlc(plcName), out client) ? client : null;
        }

        private SlmpClient GetRequiredClient(string plcName)
        {
            var client = GetClient(plcName);
            if (client == null || !client.Connected) throw new Exception("PLC 未連線: " + NormPlc(plcName));
            return client;
        }

        private void CloseAllClients()
        {
            StopIoMonitor();
            foreach (var monitor in _monitors.Values)
                try { monitor.Stop(); } catch { }
            foreach (var client in _clients.Values)
                try { client.Close(); } catch { }
            _monitors.Clear();
            _clients.Clear();
            _client = null;
            _monitor = null;
            _scenarioEngine = null;
            RefreshPlcGrid();
        }

        private void SetMonitorTagsForAll()
        {
            foreach (var pair in _monitors)
                pair.Value.SetTags(GetPollingTagsSnapshot(pair.Key));
        }

        private void SetPlcStatus(string plcName, string status)
        {
            if (_plcGrid == null) return;
            string name = NormPlc(plcName);
            foreach (DataGridViewRow row in _plcGrid.Rows)
            {
                if (!string.Equals(NormPlc(CellText(row, "Name")), name, StringComparison.OrdinalIgnoreCase)) continue;
                row.Cells["Status"].Value = status;
                row.Cells["Status"].Style.ForeColor = status == "Connected" ? UiPalette.Good : status == "Failed" ? UiPalette.Danger : UiPalette.Muted;
                break;
            }
        }

        private PlcTag[] GetTagsSnapshot()
        {
            lock (_tags) { return _tags.ToArray(); }
        }

        private PlcTag[] GetPollingTagsSnapshot(string plcName)
        {
            string name = NormPlc(plcName);
            var tags = GetTagsSnapshot();
            var list = tags.Where(t => string.Equals(NormPlc(t.PlcName), name, StringComparison.OrdinalIgnoreCase)).ToList();
            var keys = new HashSet<string>(list.Select(TagKey), StringComparer.OrdinalIgnoreCase);
            ScenarioRule[] rules;
            lock (_scenarioRules) { rules = _scenarioRules.ToArray(); }
            foreach (var r in rules)
            {
                if (r == null || !r.Enabled) continue;
                ScenarioRule resolved;
                try { resolved = TagResolver.ResolveRule(r, tags); }
                catch { resolved = r; }
                if (!string.Equals(NormPlc(resolved.TriggerPlcName), name, StringComparison.OrdinalIgnoreCase)) continue;
                var tag = new PlcTag("__SCN_" + (r.Name ?? "Rule"), resolved.TriggerAddress, resolved.TriggerType)
                {
                    PlcName = name,
                    StringWords = resolved.TriggerStringWords <= 0 ? 8 : resolved.TriggerStringWords
                };
                string key = TagKey(tag);
                if (keys.Add(key)) list.Add(tag);
            }
            return list.ToArray();
        }

        private static string TagKey(PlcTag tag)
        {
            return NormPlc(tag.PlcName) + "|" + (tag.Address ?? "").Trim().ToUpperInvariant() + "|" + tag.Type + "|" + tag.StringWords;
        }

        private void ApplyScenarioRules()
        {
            if (_scenarioEngine != null)
            {
                ScenarioRule[] snap;
                lock (_scenarioRules) { snap = _scenarioRules.ToArray(); }
                var tags = GetTagsSnapshot();
                _scenarioEngine.SimulationMode = _chkScenarioSimulation != null && _chkScenarioSimulation.Checked;
                _scenarioEngine.SetRules(snap.Select(r => TagResolver.ResolveRule(r, tags)).ToArray());
            }
            SetMonitorTagsForAll();
        }

        private void ValidateTagForUi(PlcTag tag)
        {
            if (tag == null) throw new Exception("標籤為空");
            if (string.IsNullOrWhiteSpace(tag.Name)) throw new Exception("請輸入標籤名稱");
            if (string.IsNullOrWhiteSpace(tag.Address)) throw new Exception("請輸入 PLC 位址");

            GetProfileForPlc(tag.PlcName).ValidateAddress(tag.Address, tag.Type, tag.StringWords);
        }

        private void ValidateScenarioRule(ScenarioRule rule)
        {
            var result = ScenarioValidator.ValidateRule(rule, GetTagsSnapshot(), GetProfileForPlc);
            if (!result.IsValid)
                throw new Exception(string.Join("; ", result.Issues.Where(i => i.Severity == ScenarioIssueSeverity.Error).Select(i => i.Message).ToArray()));
        }

        private void RefreshScenarioGrid()
        {
            if (_scenarioGrid == null) return;
            _scenarioGrid.Rows.Clear();
            ScenarioRule[] rules;
            lock (_scenarioRules) { rules = _scenarioRules.ToArray(); }
            foreach (var r in rules)
            {
                int row = _scenarioGrid.Rows.Add(r.Enabled ? "是" : "否", r.Name,
                    FormatRuleWhen(r), FormatRuleThen(r), r.DelayMs + " ms", "待命");
                _scenarioGrid.Rows[row].Tag = r;
                _scenarioGrid.Rows[row].Cells[0].Style.ForeColor = r.Enabled ? Color.SeaGreen : Color.Gray;
            }
            UpdateStatusSummary();
        }

        private void AddTagRow(PlcTag tag)
        {
            int r = _grid.Rows.Add(tag.Name, NormPlc(tag.PlcName), tag.Address, tag.Type.ToString(), tag.Category,
                tag.Writable ? "是" : "否", "", "", "", tag.Description);
            _grid.Rows[r].Tag = tag;
            _grid.Rows[r].Cells["Writable"].Style.ForeColor = tag.Writable ? UiPalette.Good : UiPalette.Muted;
        }

        private void RefreshTagGrid()
        {
            if (_grid == null) return;
            _grid.Rows.Clear();
            PlcTag[] tags = GetTagsSnapshot();
            foreach (var tag in tags) AddTagRow(tag);
            UpdateStatusSummary();
        }

        private StudioProject CaptureProject()
        {
            ReadPlcGridIntoConnections();
            ApplyDbSettingsFromUi();
            var project = new StudioProject();
            project.ProjectName = string.IsNullOrWhiteSpace(_txtProjectName.Text) ? "新專案" : _txtProjectName.Text.Trim();
            project.ProfileId = _plcConnections.Count > 0 ? PlcProfileCatalog.Get(_plcConnections[0].Series).Id : GetCurrentProfile().Id;
            project.Connections.Clear();
            foreach (var conn in _plcConnections) project.Connections.Add(CloneConnection(conn));
            project.Connection = project.Connections.Count > 0 ? CloneConnection(project.Connections[0]) : new PlcConnectionSettings();
            project.MySql = CloneMySql(_mySqlSettings);
            project.Security = CloneSecurity(_securitySettings);
            project.Gateways = CloneGateways(_gatewaySettings);
            project.StoreForward = CloneStoreForward(_storeForwardSettings);

            lock (_tags)
            {
                foreach (var tag in _tags) project.Tags.Add(CloneTag(tag));
            }
            lock (_scenarioRules)
            {
                foreach (var rule in _scenarioRules) project.ScenarioRules.Add(rule.Clone());
            }
            lock (_alarmRules)
            {
                foreach (var rule in _alarmRules) project.AlarmRules.Add(rule.Clone());
            }
            if (_manualGrid != null)
            {
                foreach (var row in GetManualRows(false))
                {
                    project.ManualPoints.Add(new ManualPoint
                    {
                        PlcName = NormPlc(CellText(row, "Plc")),
                        Device = CellText(row, "Device"),
                        Number = CellText(row, "Number"),
                        Bit = CellText(row, "Bit"),
                        Type = ParseType(CellText(row, "Type")),
                        Value = CellText(row, "Value")
                    });
                }
            }
            if (_ioBlockGrid != null)
            {
                _ioBlockGrid.EndEdit();
                foreach (DataGridViewRow row in _ioBlockGrid.Rows)
                {
                    if (row.IsNewRow) continue;
                    project.IoListBlocks.Add(new IoListBlockSetting
                    {
                        Enabled = SafeBool(CellText(row, "Enabled"), true),
                        PlcName = NormPlc(CellText(row, "Plc")),
                        Device = NormalizeDevice(CellText(row, "Device")),
                        Start = string.IsNullOrWhiteSpace(CellText(row, "Start")) ? "0" : CellText(row, "Start").Trim(),
                        Count = Math.Max(1, Math.Min(4096, SafeInt(CellText(row, "Count"), 32))),
                        Title = CellText(row, "Title")
                    });
                }
            }
            return project;
        }

        private void LoadProjectIntoUi(StudioProject project)
        {
            if (project == null) project = new StudioProject();
            StopMonitorSafe();
            _btnStart.Enabled = true;
            _btnStop.Enabled = false;
            CloseAllClients();

            _txtProjectName.Text = project.ProjectName ?? "新專案";
            _plcConnections.Clear();
            if (project.Connections.Count > 0)
                foreach (var conn in project.Connections) _plcConnections.Add(CloneConnection(conn));
            else
                _plcConnections.Add(CloneConnection(project.Connection));
            var first = _plcConnections.Count > 0 ? _plcConnections[0] : new PlcConnectionSettings();
            _txtIp.Text = first.Ip ?? "192.168.1.4";
            _txtPort.Text = first.Port.ToString(CultureInfo.InvariantCulture);
            SetCombo(_cmbSeries, SeriesText(first.Series));
            SetCombo(_cmbFrame, first.Frame == FrameType.Ascii ? "ASCII" : "Binary");
            _chkPing.Checked = first.UsePingBeforeConnect;
            RefreshPlcGrid();
            RefreshPlcChoices();
            _mySqlSettings = CloneMySql(project.MySql);
            _securitySettings = CloneSecurity(project.Security);
            _gatewaySettings = CloneGateways(project.Gateways);
            _storeForwardSettings = CloneStoreForward(project.StoreForward);
            _dbRecorder = new MySqlDataRecorder(_mySqlSettings);
            LoadDbSettingsToUi();

            lock (_tags)
            {
                _tags.Clear();
                foreach (var tag in project.Tags) _tags.Add(CloneTag(tag));
            }
            RefreshTagGrid();

            lock (_scenarioRules)
            {
                _scenarioRules.Clear();
                foreach (var rule in project.ScenarioRules) _scenarioRules.Add(rule.Clone());
            }
            lock (_alarmRules)
            {
                _alarmRules.Clear();
                foreach (var rule in project.AlarmRules) _alarmRules.Add(rule.Clone());
            }
            RefreshScenarioGrid();
            if (_scenarioRules.Count > 0) LoadRuleToEditor(_scenarioRules[0]);

            if (_manualGrid != null)
            {
                _manualGrid.Rows.Clear();
                if (project.ManualPoints.Count == 0)
                {
                    AddDefaultManualRows();
                }
                else
                {
                    foreach (var p in project.ManualPoints)
                        AddManualRow(p.PlcName, p.Device, p.Number, p.Bit, p.Type.ToString(), p.Value);
                }
            }

            if (_ioBlockGrid != null)
            {
                _ioBlockGrid.Rows.Clear();
                if (project.IoListBlocks.Count == 0)
                {
                    AddDefaultIoBlockRows(false);
                }
                else
                {
                    foreach (var block in project.IoListBlocks)
                        AddIoBlockRow(block.Enabled, block.PlcName, block.Device, block.Start, block.Count, block.Title);
                }
                BuildIoListRows();
            }

            if (_chart != null) _chart.ClearAll();
            ApplyScenarioRules();
            UpdateStatusSummary();
        }

        private void SaveProjectToPath(string path)
        {
            try
            {
                var project = CaptureProject();
                var result = ValidateCurrentProject(false);
                if (result != null && !result.IsValid)
                {
                    Log("專案有驗證錯誤，仍已保存草稿；請查看上方驗證訊息");
                }
                ProjectStore.Save(path, project);
                Log("已儲存專案 → " + path);
            }
            catch (Exception ex) { Log("儲存專案失敗: " + ex.Message); }
        }

        private ScenarioValidationResult ValidateCurrentProject(bool verbose)
        {
            var tags = GetTagsSnapshot();
            var tagResult = ScenarioValidator.ValidateTags(tags, GetProfileForPlc);
            ScenarioRule[] rules;
            lock (_scenarioRules) { rules = _scenarioRules.ToArray(); }
            var ruleResult = ScenarioValidator.ValidateRules(rules, tags, GetProfileForPlc);
            foreach (var issue in ruleResult.Issues) tagResult.Issues.Add(issue);

            if (verbose || !tagResult.IsValid)
            {
                if (tagResult.Issues.Count == 0) Log("專案驗證通過 (" + _plcConnections.Count + " PLC)");
                foreach (var issue in tagResult.Issues)
                    Log("驗證 " + issue.Severity + ": " + issue.Target + " - " + issue.Message);
            }
            return tagResult;
        }

        private ScenarioValidationResult ValidateScenarioRulesForUi(bool verbose)
        {
            ScenarioRule[] rules;
            lock (_scenarioRules) { rules = _scenarioRules.ToArray(); }
            var result = ScenarioValidator.ValidateRules(rules, GetTagsSnapshot(), GetProfileForPlc);
            if (verbose || !result.IsValid)
            {
                if (result.Issues.Count == 0) Log("劇本驗證通過");
                foreach (var issue in result.Issues)
                    Log("劇本驗證 " + issue.Severity + ": " + issue.Target + " - " + issue.Message);
            }
            return result;
        }

        private static PlcTag CloneTag(PlcTag tag)
        {
            return new PlcTag
            {
                Name = tag.Name,
                PlcName = NormPlc(tag.PlcName),
                Address = tag.Address,
                Type = tag.Type,
                StringWords = tag.StringWords,
                Category = tag.Category,
                Description = tag.Description,
                Writable = tag.Writable
            };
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

        private static MySqlSettings CloneMySql(MySqlSettings source)
        {
            if (source == null) source = new MySqlSettings();
            return new MySqlSettings
            {
                Host = source.Host,
                Port = source.Port,
                User = source.User,
                Password = source.Password,
                Database = source.Database,
                Enabled = source.Enabled
            };
        }

        private static SecuritySettings CloneSecurity(SecuritySettings source)
        {
            var copy = new SecuritySettings();
            if (source == null) return copy;
            copy.Enabled = source.Enabled;
            foreach (var user in source.Users)
            {
                if (user == null) continue;
                copy.Users.Add(new UserAccount
                {
                    UserName = user.UserName,
                    DisplayName = user.DisplayName,
                    Role = user.Role,
                    ApiToken = user.ApiToken,
                    Enabled = user.Enabled
                });
            }
            return copy;
        }

        private static GatewaySettings CloneGateways(GatewaySettings source)
        {
            if (source == null) source = new GatewaySettings();
            return new GatewaySettings
            {
                MqttSparkplug = new MqttSparkplugSettings
                {
                    Enabled = source.MqttSparkplug != null && source.MqttSparkplug.Enabled,
                    Host = source.MqttSparkplug == null ? "127.0.0.1" : source.MqttSparkplug.Host,
                    Port = source.MqttSparkplug == null ? 1883 : source.MqttSparkplug.Port,
                    ClientId = source.MqttSparkplug == null ? "SlmpStudioRuntime" : source.MqttSparkplug.ClientId,
                    GroupId = source.MqttSparkplug == null ? "SLMP" : source.MqttSparkplug.GroupId,
                    EdgeNodeId = source.MqttSparkplug == null ? "Runtime" : source.MqttSparkplug.EdgeNodeId,
                    DeviceId = source.MqttSparkplug == null ? "" : source.MqttSparkplug.DeviceId,
                    UserName = source.MqttSparkplug == null ? "" : source.MqttSparkplug.UserName,
                    Password = source.MqttSparkplug == null ? "" : source.MqttSparkplug.Password,
                    AcceptCommands = source.MqttSparkplug != null && source.MqttSparkplug.AcceptCommands,
                    PublishIntervalMs = source.MqttSparkplug == null ? 1000 : source.MqttSparkplug.PublishIntervalMs
                },
                OpcUa = new OpcUaGatewaySettings
                {
                    Enabled = source.OpcUa != null && source.OpcUa.Enabled,
                    EndpointUrl = source.OpcUa == null ? "opc.tcp://localhost:4840/SlmpStudio" : source.OpcUa.EndpointUrl,
                    NamespaceUri = source.OpcUa == null ? "urn:slmpstudio:runtime" : source.OpcUa.NamespaceUri
                }
            };
        }

        private static StoreForwardSettings CloneStoreForward(StoreForwardSettings source)
        {
            if (source == null) source = new StoreForwardSettings();
            return new StoreForwardSettings
            {
                Enabled = source.Enabled,
                Directory = source.Directory,
                RetryIntervalMs = source.RetryIntervalMs,
                MaxDrainBatch = source.MaxDrainBatch
            };
        }

        private void ApplyDbSettingsFromUi()
        {
            if (_txtDbHost == null) return;
            _mySqlSettings.Host = string.IsNullOrWhiteSpace(_txtDbHost.Text) ? "127.0.0.1" : _txtDbHost.Text.Trim();
            _mySqlSettings.Port = SafeInt(_txtDbPort.Text, 3306);
            _mySqlSettings.User = string.IsNullOrWhiteSpace(_txtDbUser.Text) ? "root" : _txtDbUser.Text.Trim();
            _mySqlSettings.Password = _txtDbPassword.Text;
            _mySqlSettings.Database = string.IsNullOrWhiteSpace(_txtDbName.Text) ? "slmp_studio_test" : _txtDbName.Text.Trim();
            _mySqlSettings.Enabled = _chkDbEnabled != null && _chkDbEnabled.Checked;
            _dbRecorder = new MySqlDataRecorder(_mySqlSettings);
        }

        private void LoadDbSettingsToUi()
        {
            if (_txtDbHost == null) return;
            _txtDbHost.Text = _mySqlSettings.Host;
            _txtDbPort.Text = _mySqlSettings.Port.ToString(CultureInfo.InvariantCulture);
            _txtDbUser.Text = _mySqlSettings.User;
            _txtDbPassword.Text = _mySqlSettings.Password;
            _txtDbName.Text = _mySqlSettings.Database;
            _chkDbEnabled.Checked = _mySqlSettings.Enabled;
        }

        private void RecordTagValueSafe(PlcTag tag)
        {
            if (_dbRecorder == null || !_dbRecorder.Enabled || tag == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { _dbRecorder.InsertTagValue(tag); }
                catch (Exception ex) { LogDbFailure("Tag 紀錄失敗: " + ex.Message); }
            });
        }

        private void RecordScenarioRunSafe(ScenarioRule rule, string message)
        {
            if (_dbRecorder == null || !_dbRecorder.Enabled || rule == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { _dbRecorder.InsertScenarioRun(rule, message); }
                catch (Exception ex) { LogDbFailure("劇本紀錄失敗: " + ex.Message); }
            });
        }

        private void RecordAuditSafe(string message)
        {
            if (_dbRecorder == null || !_dbRecorder.Enabled || string.IsNullOrWhiteSpace(message)) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { _dbRecorder.InsertAudit("Info", message); }
                catch { }
            });
        }

        private void LogDbFailure(string message)
        {
            if (IsDisposed) return;
            try { BeginInvoke((Action)delegate { Log(message); }); }
            catch { }
        }

        private List<RecipeItem> BuildRecipeItemsFromManualGrid()
        {
            var items = new List<RecipeItem>();
            foreach (var row in GetManualRows(false))
            {
                string value = CellText(row, "Value");
                if (string.IsNullOrWhiteSpace(value)) continue;
                items.Add(new RecipeItem
                {
                    PlcName = NormPlc(CellText(row, "Plc")),
                    Address = BuildManualAddress(row),
                    Type = ParseType(CellText(row, "Type")),
                    Value = value,
                    StringWords = 8
                });
            }
            if (items.Count == 0) throw new Exception("手動表沒有可保存的值");
            return items;
        }

        private string ResolveRecipeAddress(RecipeItem item)
        {
            if (!string.IsNullOrWhiteSpace(item.Address)) return item.Address.Trim();
            if (!string.IsNullOrWhiteSpace(item.TagName))
            {
                PlcTag matched;
                return TagResolver.ResolveAddress(item.TagName, item.PlcName, GetTagsSnapshot(), out matched);
            }
            throw new Exception("配方項目缺少位址或 TagName");
        }

        private void AddManualRow(string device, string number, string bit, string type, string value)
        {
            AddManualRow("PLC1", device, number, bit, type, value);
        }

        private void AddManualRow(string plcName, string device, string number, string bit, string type, string value)
        {
            int row = _manualGrid.Rows.Add(NormPlc(plcName), device, number, bit, "", type, value, "");
            UpdateManualAddress(_manualGrid.Rows[row]);
            _manualGrid.ClearSelection();
            _manualGrid.Rows[row].Selected = true;
        }

        private void AddDefaultManualRows()
        {
            AddManualRow("D", "0", "", "Int16", "");
            AddManualRow("D", "1", "", "Int16", "");
            AddManualRow("D", "100", "0", "Bool", "ON");
            AddManualRow("D", "100", "1", "Bool", "OFF");
            AddManualRow("M", "0", "", "Bool", "ON");
            AddManualRow("M", "1", "", "Bool", "OFF");
            AddManualRow("X", "0", "", "Bool", "");
            AddManualRow("Y", "0", "", "Bool", "ON");
            AddManualRow("W", "0", "", "UInt16", "");
            AddManualRow("ZR", "0", "", "Int32", "");
        }

        private void UpdateManualAddress(DataGridViewRow row)
        {
            if (row == null || row.IsNewRow) return;
            try
            {
                row.Cells["Address"].Value = BuildManualAddress(row);
                row.Cells["Result"].Value = "";
            }
            catch
            {
                row.Cells["Address"].Value = "";
            }
        }

        private DataGridViewRow[] GetManualRows(bool selectedOnly)
        {
            if (_manualGrid == null) return new DataGridViewRow[0];
            _manualGrid.EndEdit();
            var rows = selectedOnly && _manualGrid.SelectedRows.Count > 0
                ? _manualGrid.SelectedRows.Cast<DataGridViewRow>()
                : _manualGrid.Rows.Cast<DataGridViewRow>();
            return rows.Where(r => !r.IsNewRow).OrderBy(r => r.Index).ToArray();
        }

        private void ReadManualRows(DataGridViewRow[] rows)
        {
            if (rows.Length == 0) { _lblRwResult.Text = "沒有可讀取的列"; return; }
            if (!EnsureConnected()) return;

            int ok = 0;
            foreach (var row in rows)
            {
                try
                {
                    string address = BuildManualAddress(row);
                    DataType type = ParseType(CellText(row, "Type"));
                    string plcName = NormPlc(CellText(row, "Plc"));
                    object value = GetRequiredClient(plcName).ReadValue(address, type, 8);
                    row.Cells["Address"].Value = address;
                    row.Cells["Value"].Value = Convert.ToString(value, CultureInfo.InvariantCulture);
                    SetManualResult(row, "OK " + DateTime.Now.ToString("HH:mm:ss"), true);
                    ok++;
                }
                catch (Exception ex)
                {
                    SetManualResult(row, ex.Message, false);
                }
            }
            _lblRwResult.ForeColor = ok == rows.Length ? UiPalette.Good : UiPalette.Warning;
            _lblRwResult.Text = "讀取完成 " + ok + "/" + rows.Length;
        }

        private void WriteManualRows(DataGridViewRow[] rows)
        {
            if (rows.Length == 0) { _lblRwResult.Text = "沒有可寫入的列"; return; }
            if (!EnsureConnected()) return;

            int ok = 0;
            foreach (var row in rows)
            {
                try
                {
                    string address = BuildManualAddress(row);
                    DataType type = ParseType(CellText(row, "Type"));
                    string value = CellText(row, "Value");
                    string plcName = NormPlc(CellText(row, "Plc"));
                    GetRequiredClient(plcName).WriteValue(address, type, value, 8);
                    row.Cells["Address"].Value = address;
                    SetManualResult(row, "已寫入 " + DateTime.Now.ToString("HH:mm:ss"), true);
                    Log("手動寫入 " + plcName + "." + address + " = " + value);
                    ok++;
                }
                catch (Exception ex)
                {
                    SetManualResult(row, ex.Message, false);
                }
            }
            _lblRwResult.ForeColor = ok == rows.Length ? UiPalette.Good : UiPalette.Warning;
            _lblRwResult.Text = "寫入完成 " + ok + "/" + rows.Length;
        }

        private string BuildManualAddress(DataGridViewRow row)
        {
            string device = CellText(row, "Device").Trim();
            string number = CellText(row, "Number").Trim();
            string bit = CellText(row, "Bit").Trim();
            if (string.IsNullOrWhiteSpace(device)) throw new Exception("請選擇記憶體");
            if (string.IsNullOrWhiteSpace(number)) throw new Exception("請輸入編號");

            string address = char.IsLetter(number[0]) ? number.ToUpperInvariant() : device.ToUpperInvariant() + number;
            if (!string.IsNullOrWhiteSpace(bit))
            {
                string prefix = GetDevicePrefix(address);
                if (IsBitDeviceName(prefix)) throw new Exception(prefix + " 是位元元件，不需填 Bit 欄位");
                if (address.IndexOf('.') >= 0) throw new Exception("Bit 已包含在位址中");
                address += "." + bit;
            }
            return address;
        }

        private static string CellText(DataGridViewRow row, string columnName)
        {
            object value = row.Cells[columnName].Value;
            return value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static void SetManualResult(DataGridViewRow row, string text, bool ok)
        {
            row.Cells["Result"].Value = text;
            row.Cells["Result"].Style.ForeColor = ok ? UiPalette.Good : UiPalette.Danger;
        }

        private static bool IsBitDeviceName(string device)
        {
            switch ((device ?? "").Trim().ToUpperInvariant())
            {
                case "X": case "Y": case "M": case "L": case "F": case "V":
                case "B": case "S": case "SM": case "SB": case "DX": case "DY":
                case "TS": case "TC": case "SS": case "SC": case "CS": case "CC":
                    return true;
                default:
                    return false;
            }
        }

        private static string GetDevicePrefix(string address)
        {
            string text = (address ?? "").Trim().ToUpperInvariant();
            foreach (string dev in DeviceItems().Cast<string>().OrderByDescending(s => s.Length))
                if (text.StartsWith(dev, StringComparison.Ordinal)) return dev;
            return "";
        }

        private void UpdateScenarioStatus(string ruleName, string status)
        {
            if (_scenarioGrid == null) return;
            foreach (DataGridViewRow row in _scenarioGrid.Rows)
            {
                var r = row.Tag as ScenarioRule;
                if (r != null && string.Equals(r.Name, ruleName, StringComparison.Ordinal))
                {
                    row.Cells[5].Value = status;
                    row.Cells[5].Style.ForeColor = Color.SeaGreen;
                    break;
                }
            }
        }

        private static string FormatRuleWhen(ScenarioRule r)
        {
            string mode = ModeText(r.TriggerMode);
            string text = NormPlc(r.TriggerPlcName) + "." + r.TriggerAddress + " " + r.TriggerType + " " + mode
                + (r.TriggerMode == ScenarioTriggerMode.Equals || r.TriggerMode == ScenarioTriggerMode.NotEquals ? " " + r.TriggerValue : "");
            if (r.Conditions.Count > 0)
                text += " " + r.LogicOperator + " +" + r.Conditions.Count;
            if (r.EdgeMode != ScenarioEdgeMode.None)
                text += " [" + r.EdgeMode + "]";
            if (r.WaitCondition != null && !string.IsNullOrWhiteSpace(r.WaitCondition.Address))
                text += " / Wait " + NormPlc(r.WaitCondition.PlcName) + "." + r.WaitCondition.Address;
            return text;
        }

        private static string FormatRuleThen(ScenarioRule r)
        {
            if (r.Actions.Count > 1) return r.Actions.Count + " 筆 PLC 動作";
            if (r.Actions.Count == 1)
            {
                var a = r.Actions[0];
                string text = NormPlc(a.PlcName) + "." + a.Address + " " + a.Type + " = " + a.Value;
                if (a.Kind == ScenarioActionKind.Pulse) text += " pulse " + a.PulseWidthMs + "ms";
                return text;
            }
            return NormPlc(r.ActionPlcName) + "." + r.ActionAddress + " " + r.ActionType + " = " + r.ActionValue;
        }

        private ScenarioRule BuildScenarioRuleFromEditor()
        {
            ApplySelectedNodeValues();
            string name = _txtRuleName.Text.Trim();
            bool enabled = _chkRuleEnabled.Checked;

            if (_scenarioCanvas != null && _scenarioCanvas.Nodes.Length > 0)
            {
                var canvasRule = _scenarioCanvas.BuildRule(name, enabled);
                if (string.IsNullOrWhiteSpace(canvasRule.TriggerPlcName)) canvasRule.TriggerPlcName = NormPlc(_cmbTriggerPlc.Text);
                if (string.IsNullOrWhiteSpace(canvasRule.ActionPlcName)) canvasRule.ActionPlcName = NormPlc(_cmbActionPlc.Text);
                return canvasRule;
            }

            return new ScenarioRule
            {
                Enabled = enabled,
                Name = name,
                TriggerPlcName = NormPlc(_cmbTriggerPlc.Text),
                TriggerAddress = _txtTriggerAddr.Text.Trim(),
                TriggerType = ParseType(_cmbTriggerType.Text),
                TriggerMode = ParseMode(_cmbTriggerMode.Text),
                TriggerValue = _txtTriggerValue.Text.Trim(),
                ActionPlcName = NormPlc(_cmbActionPlc.Text),
                ActionAddress = _txtActionAddr.Text.Trim(),
                ActionType = ParseType(_cmbActionType.Text),
                ActionValue = _txtActionValue.Text.Trim(),
                DelayMs = (int)_numScenarioDelay.Value
            };
        }

        private void ApplySelectedNodeValues()
        {
            if (_scenarioCanvas == null || _scenarioCanvas.SelectedNode == null) return;

            _scenarioCanvas.ApplySelected(delegate (ScenarioNode node)
            {
                if (IsConditionNode(node.Kind))
                {
                    node.PlcName = NormPlc(_cmbTriggerPlc.Text);
                    node.Address = _txtTriggerAddr.Text.Trim();
                    node.Type = ParseType(_cmbTriggerType.Text);
                    node.Mode = ParseMode(_cmbTriggerMode.Text);
                    node.Value = _txtTriggerValue.Text.Trim();
                    if (node.Kind == ScenarioNodeKind.WaitCondition)
                        node.DelayMs = (int)_numScenarioDelay.Value;
                }
                else if (IsActionNode(node.Kind))
                {
                    node.PlcName = NormPlc(_cmbActionPlc.Text);
                    node.Address = _txtActionAddr.Text.Trim();
                    node.Type = ParseType(_cmbActionType.Text);
                    node.Value = _txtActionValue.Text.Trim();
                    node.Options = node.Kind == ScenarioNodeKind.Http ? "POST" : node.Options;
                    if (node.Kind == ScenarioNodeKind.Pulse)
                    {
                        node.DelayMs = (int)_numScenarioDelay.Value;
                        node.PulseOffValue = node.Type == DataType.Bool ? "OFF" : "0";
                    }
                }
                else if (node.Kind == ScenarioNodeKind.Delay || node.Kind == ScenarioNodeKind.Timeout)
                {
                    node.DelayMs = (int)_numScenarioDelay.Value;
                }
                else if (node.Kind == ScenarioNodeKind.Retry)
                {
                    node.Value = _txtActionValue.Text.Trim();
                    node.DelayMs = (int)_numScenarioDelay.Value;
                }
                else if (node.Kind == ScenarioNodeKind.Alarm)
                {
                    node.Address = _txtActionAddr.Text.Trim();
                    node.Value = _txtActionValue.Text.Trim();
                    node.Options = "Critical";
                }
            });
        }

        private void PopulateNodeEditor(ScenarioNode node)
        {
            if (_lblCanvasSelection != null)
                _lblCanvasSelection.Text = node == null ? "未選取節點" : NodeKindText(node.Kind);

            if (node == null)
            {
                SetNodeEditorEnabled(false, false, false);
                return;
            }

            if (IsConditionNode(node.Kind))
            {
                SetCombo(_cmbTriggerPlc, NormPlc(node.PlcName));
                _txtTriggerAddr.Text = node.Address ?? "";
                SetCombo(_cmbTriggerType, node.Type.ToString());
                SetCombo(_cmbTriggerMode, ModeText(node.Mode));
                _txtTriggerValue.Text = node.Value ?? "";
                if (node.Kind == ScenarioNodeKind.WaitCondition)
                    _numScenarioDelay.Value = Math.Min(_numScenarioDelay.Maximum, Math.Max(_numScenarioDelay.Minimum, node.DelayMs));
                SetNodeEditorEnabled(true, false, node.Kind == ScenarioNodeKind.WaitCondition);
            }
            else if (IsActionNode(node.Kind))
            {
                SetCombo(_cmbActionPlc, NormPlc(node.PlcName));
                _txtActionAddr.Text = node.Address ?? "";
                SetCombo(_cmbActionType, node.Type.ToString());
                _txtActionValue.Text = node.Value ?? "";
                if (node.Kind == ScenarioNodeKind.Pulse)
                    _numScenarioDelay.Value = Math.Min(_numScenarioDelay.Maximum, Math.Max(_numScenarioDelay.Minimum, node.DelayMs));
                SetNodeEditorEnabled(false, true, node.Kind == ScenarioNodeKind.Pulse);
            }
            else if (node.Kind == ScenarioNodeKind.Delay || node.Kind == ScenarioNodeKind.Timeout)
            {
                _numScenarioDelay.Value = Math.Min(_numScenarioDelay.Maximum, Math.Max(_numScenarioDelay.Minimum, node.DelayMs));
                SetNodeEditorEnabled(false, false, true);
            }
            else if (node.Kind == ScenarioNodeKind.Retry)
            {
                _txtActionValue.Text = string.IsNullOrWhiteSpace(node.Value) ? "3" : node.Value;
                _numScenarioDelay.Value = Math.Min(_numScenarioDelay.Maximum, Math.Max(_numScenarioDelay.Minimum, node.DelayMs));
                SetNodeEditorEnabled(false, true, true);
                _txtActionAddr.Enabled = false;
                _cmbActionPlc.Enabled = false;
                _cmbActionType.Enabled = false;
            }
            else if (node.Kind == ScenarioNodeKind.Alarm)
            {
                _txtActionAddr.Text = node.Address ?? "ScenarioAlarm";
                _txtActionValue.Text = node.Value ?? "";
                SetNodeEditorEnabled(false, true, false);
                _cmbActionPlc.Enabled = false;
                _cmbActionType.Enabled = false;
            }
            else
            {
                SetNodeEditorEnabled(false, false, false);
            }
        }

        private void SetNodeEditorEnabled(bool trigger, bool action, bool delay)
        {
            if (_txtTriggerAddr == null) return;
            _txtTriggerAddr.Enabled = trigger;
            _cmbTriggerType.Enabled = trigger;
            _cmbTriggerMode.Enabled = trigger;
            _txtTriggerValue.Enabled = trigger;
            _txtActionAddr.Enabled = action;
            _cmbActionType.Enabled = action;
            _txtActionValue.Enabled = action;
            _numScenarioDelay.Enabled = delay;
            _btnApplyNode.Enabled = trigger || action || delay;
            _btnDeleteNode.Enabled = _scenarioCanvas != null && _scenarioCanvas.SelectedNode != null;
        }

        private void LoadRuleToEditor(ScenarioRule rule)
        {
            if (rule == null) return;
            _chkRuleEnabled.Checked = rule.Enabled;
            _txtRuleName.Text = rule.Name ?? "";
            SetCombo(_cmbTriggerPlc, NormPlc(rule.TriggerPlcName));
            _txtTriggerAddr.Text = rule.TriggerAddress ?? "";
            SetCombo(_cmbTriggerType, rule.TriggerType.ToString());
            SetCombo(_cmbTriggerMode, ModeText(rule.TriggerMode));
            _txtTriggerValue.Text = rule.TriggerValue ?? "";
            SetCombo(_cmbActionPlc, NormPlc(rule.ActionPlcName));
            _txtActionAddr.Text = rule.ActionAddress ?? "";
            SetCombo(_cmbActionType, rule.ActionType.ToString());
            _txtActionValue.Text = rule.ActionValue ?? "";
            _numScenarioDelay.Value = Math.Min(_numScenarioDelay.Maximum, Math.Max(_numScenarioDelay.Minimum, rule.DelayMs));
            if (_scenarioCanvas != null) _scenarioCanvas.LoadRule(rule);
            Log("已載入劇本到畫布: " + rule.Name);
        }

        private static ScenarioNodeKind NodeKindFromText(string text)
        {
            switch ((text ?? "").Trim())
            {
                case "開始": return ScenarioNodeKind.Start;
                case "結束": return ScenarioNodeKind.End;
                case "條件": return ScenarioNodeKind.Trigger;
                case "分支": return ScenarioNodeKind.Branch;
                case "等待條件": return ScenarioNodeKind.WaitCondition;
                case "延遲": return ScenarioNodeKind.Delay;
                case "讀取": return ScenarioNodeKind.Read;
                case "寫入": return ScenarioNodeKind.Action;
                case "多點寫入": return ScenarioNodeKind.MultiWrite;
                case "脈衝": return ScenarioNodeKind.Pulse;
                case "變數": return ScenarioNodeKind.Variable;
                case "計算": return ScenarioNodeKind.Calculate;
                case "配方": return ScenarioNodeKind.Recipe;
                case "DB記錄": return ScenarioNodeKind.DbRecord;
                case "超時": return ScenarioNodeKind.Timeout;
                case "重試": return ScenarioNodeKind.Retry;
                case "告警": return ScenarioNodeKind.Alarm;
                case "MQTT": return ScenarioNodeKind.Mqtt;
                case "OPC UA": return ScenarioNodeKind.OpcUa;
                case "HTTP": return ScenarioNodeKind.Http;
                case "AND": return ScenarioNodeKind.And;
                case "OR": return ScenarioNodeKind.Or;
                case "比較": return ScenarioNodeKind.Compare;
                case "邊緣觸發": return ScenarioNodeKind.EdgeTrigger;
                default: return ScenarioNodeKind.Action;
            }
        }

        private static string NodeKindText(ScenarioNodeKind kind)
        {
            switch (kind)
            {
                case ScenarioNodeKind.Start: return "開始節點";
                case ScenarioNodeKind.End: return "結束節點";
                case ScenarioNodeKind.Trigger: return "條件節點";
                case ScenarioNodeKind.Branch: return "分支節點";
                case ScenarioNodeKind.WaitCondition: return "等待條件節點";
                case ScenarioNodeKind.Delay: return "延遲節點";
                case ScenarioNodeKind.Read: return "讀取節點";
                case ScenarioNodeKind.MultiWrite: return "多點寫入節點";
                case ScenarioNodeKind.Pulse: return "脈衝節點";
                case ScenarioNodeKind.Variable: return "變數節點";
                case ScenarioNodeKind.Calculate: return "計算節點";
                case ScenarioNodeKind.Recipe: return "配方節點";
                case ScenarioNodeKind.DbRecord: return "DB 記錄節點";
                case ScenarioNodeKind.Timeout: return "超時節點";
                case ScenarioNodeKind.Retry: return "重試節點";
                case ScenarioNodeKind.Alarm: return "告警節點";
                case ScenarioNodeKind.Mqtt: return "MQTT 節點";
                case ScenarioNodeKind.OpcUa: return "OPC UA 節點";
                case ScenarioNodeKind.Http: return "HTTP 節點";
                case ScenarioNodeKind.And: return "AND 邏輯節點";
                case ScenarioNodeKind.Or: return "OR 邏輯節點";
                case ScenarioNodeKind.Compare: return "比較節點";
                case ScenarioNodeKind.EdgeTrigger: return "邊緣觸發節點";
                default: return "寫入節點";
            }
        }

        private static Color NodeAccent(ScenarioNodeKind kind)
        {
            switch (kind)
            {
                case ScenarioNodeKind.Start: return UiPalette.Accent;
                case ScenarioNodeKind.End: return UiPalette.Muted;
                case ScenarioNodeKind.Trigger: return UiPalette.Accent;
                case ScenarioNodeKind.Branch: return Color.FromArgb(79, 70, 229);
                case ScenarioNodeKind.WaitCondition: return UiPalette.Warning;
                case ScenarioNodeKind.Delay: return UiPalette.Warning;
                case ScenarioNodeKind.Read: return Color.FromArgb(8, 145, 178);
                case ScenarioNodeKind.MultiWrite: return Color.FromArgb(21, 128, 61);
                case ScenarioNodeKind.Pulse: return Color.FromArgb(190, 24, 93);
                case ScenarioNodeKind.Variable:
                case ScenarioNodeKind.Calculate:
                case ScenarioNodeKind.Recipe:
                case ScenarioNodeKind.DbRecord:
                    return Color.FromArgb(13, 148, 136);
                case ScenarioNodeKind.Timeout:
                case ScenarioNodeKind.Retry:
                case ScenarioNodeKind.Alarm:
                    return Color.FromArgb(220, 38, 38);
                case ScenarioNodeKind.Mqtt:
                case ScenarioNodeKind.OpcUa:
                case ScenarioNodeKind.Http:
                    return Color.FromArgb(2, 132, 199);
                case ScenarioNodeKind.And:
                case ScenarioNodeKind.Or:
                case ScenarioNodeKind.Compare:
                case ScenarioNodeKind.EdgeTrigger:
                    return Color.FromArgb(124, 58, 237);
                default: return UiPalette.Good;
            }
        }

        private static bool IsConditionNode(ScenarioNodeKind kind)
        {
            return kind == ScenarioNodeKind.Trigger
                || kind == ScenarioNodeKind.Branch
                || kind == ScenarioNodeKind.WaitCondition
                || kind == ScenarioNodeKind.Read
                || kind == ScenarioNodeKind.Compare
                || kind == ScenarioNodeKind.EdgeTrigger;
        }

        private static bool IsActionNode(ScenarioNodeKind kind)
        {
            return kind == ScenarioNodeKind.Action
                || kind == ScenarioNodeKind.MultiWrite
                || kind == ScenarioNodeKind.Pulse
                || kind == ScenarioNodeKind.Variable
                || kind == ScenarioNodeKind.Calculate
                || kind == ScenarioNodeKind.Recipe
                || kind == ScenarioNodeKind.DbRecord
                || kind == ScenarioNodeKind.Mqtt
                || kind == ScenarioNodeKind.OpcUa
                || kind == ScenarioNodeKind.Http;
        }

        private static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void SetCombo(ComboBox combo, string value)
        {
            if (combo == null) return;
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (string.Equals(Convert.ToString(combo.Items[i]), value, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private static void SetComboItems(ComboBox combo, object[] items)
        {
            if (combo == null) return;
            string current = combo.Text;
            combo.Items.Clear();
            combo.Items.AddRange(items);
            SetCombo(combo, string.IsNullOrWhiteSpace(current) ? Convert.ToString(items.Length > 0 ? items[0] : "") : current);
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }

        private static PlcSeries ParseSeriesText(string text)
        {
            return string.Equals((text ?? "").Trim(), "Q/R/L", StringComparison.OrdinalIgnoreCase)
                ? PlcSeries.QrL
                : PlcSeries.Fx5u;
        }

        private static string SeriesText(PlcSeries series)
        {
            return series == PlcSeries.QrL ? "Q/R/L" : "FX5U";
        }

        private static FrameType ParseFrameText(string text)
        {
            return string.Equals((text ?? "").Trim(), "ASCII", StringComparison.OrdinalIgnoreCase)
                ? FrameType.Ascii
                : FrameType.Binary;
        }

        private static int SafeInt(string text, int def)
        {
            int value;
            if (int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return value;
            double d;
            return double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (int)d : def;
        }

        private static bool SafeBool(string text, bool def)
        {
            bool value;
            if (bool.TryParse((text ?? "").Trim(), out value)) return value;
            string v = (text ?? "").Trim();
            if (v == "1" || v == "是" || v.Equals("on", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || v == "否" || v.Equals("off", StringComparison.OrdinalIgnoreCase) || v.Equals("no", StringComparison.OrdinalIgnoreCase)) return false;
            return def;
        }

        private static string NormalizeDevice(string device)
        {
            string text = (device ?? "").Trim().ToUpperInvariant();
            foreach (string item in DeviceItems().Cast<string>())
                if (string.Equals(item, text, StringComparison.OrdinalIgnoreCase)) return item;
            return string.IsNullOrWhiteSpace(text) ? "X" : text;
        }

        private DeviceInfo GetDeviceInfoForPlc(string plcName, string device)
        {
            string name = NormalizeDevice(device);
            var client = GetClient(plcName);
            Dictionary<string, DeviceInfo> devices = client == null ? DeviceTables.Create(GetProfileForPlc(plcName).Series) : client.Devices;
            DeviceInfo info;
            if (!devices.TryGetValue(name, out info))
                throw new Exception("PLC 不支援軟元件: " + name);
            return info;
        }

        private int ParseIoStartNumber(DeviceInfo device, string start)
        {
            string text = (start ?? "").Trim().ToUpperInvariant();
            if (text.Length == 0) text = "0";
            int dot = text.IndexOfAny(new[] { '.', '/' });
            if (dot >= 0) text = text.Substring(0, dot);
            if (text.StartsWith(device.Name, StringComparison.OrdinalIgnoreCase))
                text = text.Substring(device.Name.Length);
            if (text.StartsWith("0X", StringComparison.OrdinalIgnoreCase))
                return Convert.ToInt32(text.Substring(2), 16);
            try { return Convert.ToInt32(text, device.Radix); }
            catch { throw new Exception("起始位址格式不符合 " + device.Name + " 基數 " + device.Radix + ": " + start); }
        }

        private void ValidateIoBlockRange(string plcName, DeviceInfo device, int start, int count)
        {
            var range = GetProfileForPlc(plcName).GetRange(device.Name);
            if (range == null) throw new Exception(GetProfileForPlc(plcName).DisplayName + " 不支援軟元件 " + device.Name);
            int end = start + count - 1;
            if (start < range.Min || end > range.Max)
                throw new Exception(device.Name + " 超出範圍: " + FormatIoAddress(device, start) + ".." + FormatIoAddress(device, end));
        }

        private static string FormatIoAddress(DeviceInfo device, int number)
        {
            return device.Name + Convert.ToString(number, device.Radix).ToUpperInvariant();
        }

        private PlcTag FindIoTag(string plcName, string address)
        {
            string plc = NormPlc(plcName);
            string addr = (address ?? "").Trim();
            lock (_tags)
            {
                return _tags.FirstOrDefault(t =>
                    string.Equals(NormPlc(t.PlcName), plc, StringComparison.OrdinalIgnoreCase)
                    && string.Equals((t.Address ?? "").Trim(), addr, StringComparison.OrdinalIgnoreCase));
            }
        }

        private static string FormatWordBits(ushort value)
        {
            string bits = Convert.ToString(value, 2).PadLeft(16, '0');
            return bits.Substring(0, 4) + " " + bits.Substring(4, 4) + " " + bits.Substring(8, 4) + " " + bits.Substring(12, 4);
        }

        private static string Csv(string text)
        {
            text = text ?? "";
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        private void StopIoMonitor()
        {
            if (_ioTimer != null) _ioTimer.Stop();
            if (_btnIoStart != null) _btnIoStart.Enabled = true;
            if (_btnIoStop != null) _btnIoStop.Enabled = false;
            if (_lblIoStatus != null && _ioListPoints.Count > 0)
            {
                _lblIoStatus.ForeColor = UiPalette.Muted;
                _lblIoStatus.Text = "IO LIST stopped";
            }
        }

        private static string SafeFileName(string text)
        {
            string name = string.IsNullOrWhiteSpace(text) ? "project" : text.Trim();
            foreach (char c in System.IO.Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return string.IsNullOrWhiteSpace(name) ? "project" : name;
        }

        private void StopMonitorSafe()
        {
            if (_chartTimer != null) _chartTimer.Stop();
            StopIoMonitor();
            foreach (var monitor in _monitors.Values)
                try { monitor.Stop(); } catch { }
            if (_monitor != null) _monitor.Stop();
        }

        private void SetStatus(bool connected)
        {
            _lblStatus.Text = connected ? "● 已連線" : "● 未連線";
            _lblStatus.ForeColor = connected ? UiPalette.Good : UiPalette.Muted;
            if (_lblStatusLeft != null)
                _lblStatusLeft.Text = connected ? "PLC connected" : "PLC disconnected";
        }

        private void UpdateStatusSummary()
        {
            int tagCount;
            int ruleCount;
            lock (_tags) { tagCount = _tags.Count; }
            lock (_scenarioRules) { ruleCount = _scenarioRules.Count; }
            if (_lblStatusCenter != null) _lblStatusCenter.Text = "Tags: " + tagCount;
            if (_lblStatusRight != null) _lblStatusRight.Text = "Rules: " + ruleCount;
        }

        private void Log(string msg)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + msg + Environment.NewLine;
            if (_txtLog.TextLength > 12000) _txtLog.Clear();
            _txtLog.AppendText(line);
            if (!_loggingAuditToDb)
            {
                _loggingAuditToDb = true;
                try { RecordAuditSafe(msg); }
                finally { _loggingAuditToDb = false; }
            }
        }

        private static object[] TypeItems()
        {
            return new object[] { "Bool", "Int16", "UInt16", "Int32", "Real", "Str" };
        }

        private static object[] DeviceItems()
        {
            return new object[]
            {
                "D", "M", "X", "Y", "L", "F", "V", "B", "S", "SM", "SB", "DX", "DY",
                "W", "R", "ZR", "SD", "SW", "Z", "TN", "SN", "CN", "TS", "TC", "SS", "SC", "CS", "CC"
            };
        }

        private static DataType ParseType(string ui)
        {
            return (DataType)Enum.Parse(typeof(DataType), FixTypeName(ui));
        }

        private static ScenarioTriggerMode ParseMode(string ui)
        {
            switch ((ui ?? "").Trim())
            {
                case "ON": return ScenarioTriggerMode.On;
                case "OFF": return ScenarioTriggerMode.Off;
                case "等於": return ScenarioTriggerMode.Equals;
                case "不等於": return ScenarioTriggerMode.NotEquals;
                case "變化": return ScenarioTriggerMode.AnyChange;
                default: return ScenarioTriggerMode.On;
            }
        }

        private static string ModeText(ScenarioTriggerMode mode)
        {
            switch (mode)
            {
                case ScenarioTriggerMode.On: return "ON";
                case ScenarioTriggerMode.Off: return "OFF";
                case ScenarioTriggerMode.Equals: return "等於";
                case ScenarioTriggerMode.NotEquals: return "不等於";
                case ScenarioTriggerMode.AnyChange: return "變化";
                default: return mode.ToString();
            }
        }

        private static string FixTypeName(string ui) { return ui == "Str" ? "Str" : ui; }

        private Label MakeLabel(string text, ref int x, int w)
        {
            return MakeLabel(text, ref x, w, 10);
        }

        private Label MakeLabel(string text, ref int x, int w, int top)
        {
            var l = new Label { Text = text, Left = x, Top = top, Width = w, TextAlign = ContentAlignment.MiddleLeft };
            x += w + 2;
            return l;
        }

        private TextBox MakeText(string text, ref int x, int w)
        {
            return MakeText(text, ref x, w, 7);
        }

        private TextBox MakeText(string text, ref int x, int w, int top)
        {
            var t = new TextBox { Text = text, Left = x, Top = top, Width = w };
            x += w + 6;
            return t;
        }

        private ComboBox MakeCombo(object[] items, ref int x, int w)
        {
            return MakeCombo(items, ref x, w, 7);
        }

        private ComboBox MakeCombo(object[] items, ref int x, int w, int top)
        {
            var c = new ComboBox { Left = x, Top = top, Width = w, DropDownStyle = ComboBoxStyle.DropDownList };
            c.Items.AddRange(items);
            c.SelectedIndex = 0;
            x += w + 6;
            return c;
        }

        private void ApplyTheme(Control root)
        {
            BackColor = UiPalette.AppBack;
            foreach (Control c in root.Controls)
            {
                if (c is Button) StyleButton((Button)c);
                else if (c is DataGridView) StyleGrid((DataGridView)c);
                else if (c is TabControl)
                {
                    ((TabControl)c).Appearance = TabAppearance.Normal;
                    c.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
                }
                else if (c is GroupBox)
                {
                    c.BackColor = UiPalette.AppBack;
                    c.ForeColor = UiPalette.Text;
                }
                else if (c is Panel || c is TabPage)
                {
                    if (!(c is HeaderPanel) && !(c is StatusLine)) c.BackColor = UiPalette.AppBack;
                }
                else if (c is TextBox)
                {
                    ((TextBox)c).BorderStyle = BorderStyle.FixedSingle;
                    c.BackColor = UiPalette.Surface;
                    c.ForeColor = UiPalette.Text;
                }
                else if (c is ComboBox)
                {
                    c.BackColor = UiPalette.Surface;
                    c.ForeColor = UiPalette.Text;
                }
                else if (c is NumericUpDown)
                {
                    c.BackColor = UiPalette.Surface;
                    c.ForeColor = UiPalette.Text;
                }
                else if (c is ListBox)
                {
                    var lb = (ListBox)c;
                    lb.BorderStyle = BorderStyle.FixedSingle;
                    lb.BackColor = UiPalette.Surface;
                    lb.ForeColor = UiPalette.Text;
                    lb.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
                }
                else if (c is Label)
                {
                    if (c.ForeColor == Color.Empty || c.ForeColor == Color.Black || c.ForeColor == SystemColors.ControlText)
                        c.ForeColor = UiPalette.Muted;
                }
                ApplyTheme(c);
            }
        }

        private static void StyleButton(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = b.Text.Contains("停止") || b.Text.Contains("移除") || b.Text.Contains("刪")
                ? UiPalette.Danger
                : UiPalette.Accent;
            b.FlatAppearance.MouseOverBackColor = b.BackColor == UiPalette.Danger
                ? Color.FromArgb(153, 27, 27)
                : Color.FromArgb(29, 78, 216);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(15, 23, 42);
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            b.Cursor = Cursors.Hand;
        }

        private static void StyleGrid(DataGridView g)
        {
            g.BorderStyle = BorderStyle.None;
            g.EnableHeadersVisualStyles = false;
            g.GridColor = UiPalette.GridLine;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.ColumnHeadersHeight = 30;
            g.ColumnHeadersDefaultCellStyle.BackColor = UiPalette.Header2;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            g.DefaultCellStyle.BackColor = UiPalette.Surface;
            g.DefaultCellStyle.ForeColor = UiPalette.Text;
            g.DefaultCellStyle.SelectionBackColor = UiPalette.AccentSoft;
            g.DefaultCellStyle.SelectionForeColor = UiPalette.Text;
            g.AlternatingRowsDefaultCellStyle.BackColor = UiPalette.PanelBack;
            g.RowTemplate.Height = 28;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        }
    }
}
