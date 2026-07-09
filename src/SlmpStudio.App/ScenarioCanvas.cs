using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using MitsubishiSlmp;

namespace SlmpStudio.App
{
    public enum ScenarioNodeKind
    {
        Start,
        End,
        Trigger,
        Branch,
        WaitCondition,
        Delay,
        Read,
        Action,
        MultiWrite,
        Pulse,
        Variable,
        Calculate,
        Recipe,
        DbRecord,
        Timeout,
        Retry,
        Alarm,
        Mqtt,
        OpcUa,
        Http,
        And,
        Or,
        Compare,
        EdgeTrigger
    }

    public sealed class ScenarioNode
    {
        public ScenarioNodeKind Kind { get; set; }
        public Rectangle Bounds { get; set; }
        public string PlcName { get; set; }
        public string Address { get; set; }
        public DataType Type { get; set; }
        public ScenarioTriggerMode Mode { get; set; }
        public string Value { get; set; }
        public int DelayMs { get; set; }
        public string PulseOffValue { get; set; }
        public string Options { get; set; }

        public ScenarioNode Clone()
        {
            return new ScenarioNode
            {
                Kind = Kind,
                Bounds = Bounds,
                PlcName = PlcName,
                Address = Address,
                Type = Type,
                Mode = Mode,
                Value = Value,
                DelayMs = DelayMs,
                PulseOffValue = PulseOffValue,
                Options = Options
            };
        }
    }

    public sealed class ScenarioNodeEventArgs : EventArgs
    {
        public ScenarioNode Node { get; private set; }
        public ScenarioNodeEventArgs(ScenarioNode node) { Node = node; }
    }

    public class ScenarioCanvas : Control
    {
        private readonly List<ScenarioNode> _nodes = new List<ScenarioNode>();
        private ScenarioNode _selected;
        private bool _dragging;
        private Point _dragOffset;
        private int _nextY = 34;

        public event EventHandler<ScenarioNodeEventArgs> SelectedNodeChanged;
        public event EventHandler CanvasChanged;

        public ScenarioCanvas()
        {
            AllowDrop = true;
            BackColor = UiPalette.PanelBack;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DragEnter += ScenarioCanvas_DragEnter;
            DragDrop += ScenarioCanvas_DragDrop;
            MouseDown += ScenarioCanvas_MouseDown;
            MouseMove += ScenarioCanvas_MouseMove;
            MouseUp += ScenarioCanvas_MouseUp;
            DoubleClick += delegate { RaiseSelected(); };
        }

        public ScenarioNode SelectedNode { get { return _selected; } }

        public ScenarioNode[] Nodes
        {
            get { return _nodes.Select(n => n.Clone()).ToArray(); }
        }

        public void Clear()
        {
            _nodes.Clear();
            _selected = null;
            _nextY = 34;
            Invalidate();
            RaiseSelected();
            RaiseChanged();
        }

        public void DeleteSelected()
        {
            if (_selected == null) return;
            _nodes.Remove(_selected);
            _selected = null;
            Invalidate();
            RaiseSelected();
            RaiseChanged();
        }

        public ScenarioNode AddNode(ScenarioNodeKind kind)
        {
            int x = DefaultX(kind);
            int y = Math.Min(Math.Max(_nextY, 24), Math.Max(24, Height - 98));
            _nextY += 86;
            return AddNode(kind, new Point(x, y));
        }

        public ScenarioNode AddNode(ScenarioNodeKind kind, Point location)
        {
            var node = CreateDefaultNode(kind);
            node.Bounds = new Rectangle(location.X, location.Y, 214, 74);
            ClampNode(node);
            _nodes.Add(node);
            _selected = node;
            Invalidate();
            RaiseSelected();
            RaiseChanged();
            return node;
        }

        public void ApplySelected(Action<ScenarioNode> update)
        {
            if (_selected == null || update == null) return;
            update(_selected);
            Invalidate();
            RaiseChanged();
            RaiseSelected();
        }

        public void LoadRule(ScenarioRule rule)
        {
            Clear();
            if (rule == null) return;

            AddNode(ScenarioNodeKind.Start, new Point(22, 46));

            var trigger = AddNode(rule.EdgeMode == ScenarioEdgeMode.None ? ScenarioNodeKind.Trigger : ScenarioNodeKind.EdgeTrigger, new Point(252, 46));
            trigger.PlcName = rule.TriggerPlcName;
            trigger.Address = rule.TriggerAddress;
            trigger.Type = rule.TriggerType;
            trigger.Mode = rule.TriggerMode;
            trigger.Value = rule.TriggerValue;

            int x = 482;
            if (rule.LogicOperator == ScenarioLogicOperator.Or)
                AddNode(ScenarioNodeKind.Or, new Point(x, 46));
            else if (rule.Conditions.Count > 0)
                AddNode(ScenarioNodeKind.And, new Point(x, 46));

            foreach (var condition in rule.Conditions)
            {
                x += 230;
                var c = AddNode(ScenarioNodeKind.Compare, new Point(x, 46));
                c.PlcName = condition.PlcName;
                c.Address = condition.Address;
                c.Type = condition.Type;
                c.Mode = condition.Mode;
                c.Value = condition.Value;
            }

            if (rule.DelayMs > 0)
            {
                x += 230;
                var delay = AddNode(ScenarioNodeKind.Delay, new Point(x, 46));
                delay.DelayMs = rule.DelayMs;
            }

            if (rule.WaitCondition != null && !string.IsNullOrWhiteSpace(rule.WaitCondition.Address))
            {
                x += 230;
                var wait = AddNode(ScenarioNodeKind.WaitCondition, new Point(x, 46));
                wait.PlcName = rule.WaitCondition.PlcName;
                wait.Address = rule.WaitCondition.Address;
                wait.Type = rule.WaitCondition.Type;
                wait.Mode = rule.WaitCondition.Mode;
                wait.Value = rule.WaitCondition.Value;
                wait.DelayMs = rule.WaitTimeoutMs;
            }

            if (rule.ExecutionTimeoutMs > 0)
            {
                x += 230;
                var timeout = AddNode(ScenarioNodeKind.Timeout, new Point(x, 46));
                timeout.DelayMs = rule.ExecutionTimeoutMs;
            }

            if (rule.RetryCount > 0)
            {
                x += 230;
                var retry = AddNode(ScenarioNodeKind.Retry, new Point(x, 46));
                retry.Value = rule.RetryCount.ToString(CultureInfo.InvariantCulture);
                retry.DelayMs = rule.RetryDelayMs;
            }

            if (rule.RaiseAlarmOnError)
            {
                x += 230;
                var alarm = AddNode(ScenarioNodeKind.Alarm, new Point(x, 46));
                alarm.Value = rule.ErrorAlarmMessage;
                alarm.Options = "Critical";
            }

            var actions = EffectiveActionNodes(rule);
            foreach (var step in actions)
            {
                x += 230;
                var action = AddNode(NodeKindFromAction(step.Kind), new Point(x, 46));
                action.PlcName = step.PlcName;
                action.Address = step.Address;
                action.Type = step.Type;
                action.Value = step.Value;
                action.DelayMs = step.PulseWidthMs;
                action.PulseOffValue = step.PulseOffValue;
                action.Options = step.Options;
            }

            AddNode(ScenarioNodeKind.End, new Point(x + 230, 46));

            _selected = trigger;
            Invalidate();
            RaiseSelected();
            RaiseChanged();
        }

        public ScenarioRule BuildRule(string name, bool enabled)
        {
            var ordered = OrderedNodes();
            var trigger = ordered.FirstOrDefault(IsTriggerNode);
            var action = ordered.FirstOrDefault(IsActionNode);
            var delay = OrderedNodes().FirstOrDefault(n => n.Kind == ScenarioNodeKind.Delay);
            var wait = OrderedNodes().FirstOrDefault(n => n.Kind == ScenarioNodeKind.WaitCondition);
            var timeout = OrderedNodes().FirstOrDefault(n => n.Kind == ScenarioNodeKind.Timeout);
            var retry = OrderedNodes().FirstOrDefault(n => n.Kind == ScenarioNodeKind.Retry);
            var alarm = OrderedNodes().FirstOrDefault(n => n.Kind == ScenarioNodeKind.Alarm);

            if (trigger == null) throw new InvalidOperationException("請拖入一個條件節點");
            if (action == null) throw new InvalidOperationException("請拖入一個寫入節點");
            if (string.IsNullOrWhiteSpace(trigger.Address)) throw new InvalidOperationException("條件節點需要位址");
            if (action.Kind != ScenarioNodeKind.MultiWrite && string.IsNullOrWhiteSpace(action.Address)) throw new InvalidOperationException("寫入節點需要位址");

            var rule = new ScenarioRule
            {
                Name = name,
                Enabled = enabled,
                TriggerPlcName = NormPlc(trigger.PlcName),
                TriggerAddress = trigger.Address,
                TriggerType = trigger.Type,
                TriggerMode = trigger.Mode,
                TriggerValue = trigger.Value,
                TriggerStringWords = 8,
                ActionPlcName = NormPlc(action.PlcName),
                ActionAddress = action.Address,
                ActionType = action.Type,
                ActionValue = action.Value,
                ActionStringWords = 8,
                DelayMs = delay != null ? Math.Max(0, delay.DelayMs) : 0,
                LogicOperator = ordered.Any(n => n.Kind == ScenarioNodeKind.Or) ? ScenarioLogicOperator.Or : ScenarioLogicOperator.And,
                EdgeMode = trigger.Kind == ScenarioNodeKind.EdgeTrigger ? EdgeFromNode(trigger) : ScenarioEdgeMode.None,
                ExecutionTimeoutMs = timeout != null ? Math.Max(0, timeout.DelayMs) : 0,
                RetryCount = retry == null ? 0 : Math.Max(0, SafeInt(retry.Value, 1)),
                RetryDelayMs = retry == null ? 500 : Math.Max(0, retry.DelayMs),
                RaiseAlarmOnError = alarm != null,
                ErrorAlarmMessage = alarm == null ? "" : (alarm.Value ?? "")
            };

            foreach (var node in ordered.Where(n => IsTriggerNode(n) && !ReferenceEquals(n, trigger)))
                rule.Conditions.Add(ToCondition(node));

            if (wait != null)
            {
                rule.WaitCondition = ToCondition(wait);
                rule.WaitTimeoutMs = Math.Max(0, wait.DelayMs);
            }

            foreach (var node in ordered.Where(IsActionNode))
            {
                foreach (var step in ToActions(node))
                    rule.Actions.Add(step);
            }
            if (rule.Actions.Count > 0)
            {
                var first = rule.Actions[0];
                rule.ActionPlcName = NormPlc(first.PlcName);
                rule.ActionAddress = first.Address;
                rule.ActionType = first.Type;
                rule.ActionValue = first.Value;
                rule.ActionStringWords = first.StringWords;
            }
            return rule;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(BackColor)) g.FillRectangle(fill, ClientRectangle);
            DrawGrid(g);
            DrawConnections(g);
            foreach (var node in OrderedNodes()) DrawNode(g, node);

            if (_nodes.Count == 0)
            {
                using (var b = new SolidBrush(UiPalette.Muted))
                using (var title = new Font("Segoe UI Semibold", 12F, FontStyle.Bold))
                using (var sub = new Font("Segoe UI", 9F))
                {
                    var center = new Rectangle(0, 0, Width, Height);
                    TextRenderer.DrawText(g, "拖入節點建立劇本流程", title, center, UiPalette.Text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    var subRect = new Rectangle(0, Height / 2 + 18, Width, 24);
                    TextRenderer.DrawText(g, "開始 → 條件/邏輯 → 等待/延遲 → PLC 動作 → 結束", sub, subRect, UiPalette.Muted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }

        private void ScenarioCanvas_DragEnter(object sender, DragEventArgs e)
        {
            e.Effect = e.Data.GetDataPresent(typeof(ScenarioNodeKind)) || e.Data.GetDataPresent(DataFormats.Text)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        private void ScenarioCanvas_DragDrop(object sender, DragEventArgs e)
        {
            ScenarioNodeKind kind;
            if (e.Data.GetDataPresent(typeof(ScenarioNodeKind)))
                kind = (ScenarioNodeKind)e.Data.GetData(typeof(ScenarioNodeKind));
            else if (e.Data.GetDataPresent(DataFormats.Text))
                kind = ParseKind(Convert.ToString(e.Data.GetData(DataFormats.Text)));
            else
                return;
            Point p = PointToClient(new Point(e.X, e.Y));
            AddNode(kind, new Point(p.X - 107, p.Y - 37));
        }

        private void ScenarioCanvas_MouseDown(object sender, MouseEventArgs e)
        {
            _selected = HitTest(e.Location);
            _dragging = _selected != null && e.Button == MouseButtons.Left;
            if (_dragging)
            {
                _dragOffset = new Point(e.X - _selected.Bounds.X, e.Y - _selected.Bounds.Y);
                Cursor = Cursors.SizeAll;
            }
            Invalidate();
            RaiseSelected();
        }

        private void ScenarioCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging || _selected == null) return;
            _selected.Bounds = new Rectangle(e.X - _dragOffset.X, e.Y - _dragOffset.Y,
                _selected.Bounds.Width, _selected.Bounds.Height);
            ClampNode(_selected);
            Invalidate();
        }

        private void ScenarioCanvas_MouseUp(object sender, MouseEventArgs e)
        {
            if (_dragging) RaiseChanged();
            _dragging = false;
            Cursor = Cursors.Default;
        }

        private ScenarioNode HitTest(Point p)
        {
            for (int i = _nodes.Count - 1; i >= 0; i--)
                if (_nodes[i].Bounds.Contains(p)) return _nodes[i];
            return null;
        }

        private ScenarioNode[] OrderedNodes()
        {
            return _nodes.OrderBy(n => n.Bounds.Left).ThenBy(n => n.Bounds.Top).ToArray();
        }

        private static bool IsTriggerNode(ScenarioNode node)
        {
            if (node == null) return false;
            switch (node.Kind)
            {
                case ScenarioNodeKind.Trigger:
                case ScenarioNodeKind.Branch:
                case ScenarioNodeKind.Read:
                case ScenarioNodeKind.Compare:
                case ScenarioNodeKind.EdgeTrigger:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsActionNode(ScenarioNode node)
        {
            if (node == null) return false;
            return node.Kind == ScenarioNodeKind.Action
                || node.Kind == ScenarioNodeKind.MultiWrite
                || node.Kind == ScenarioNodeKind.Pulse
                || node.Kind == ScenarioNodeKind.Variable
                || node.Kind == ScenarioNodeKind.Calculate
                || node.Kind == ScenarioNodeKind.Recipe
                || node.Kind == ScenarioNodeKind.DbRecord
                || node.Kind == ScenarioNodeKind.Mqtt
                || node.Kind == ScenarioNodeKind.OpcUa
                || node.Kind == ScenarioNodeKind.Http;
        }

        private static ScenarioCondition ToCondition(ScenarioNode node)
        {
            return new ScenarioCondition
            {
                PlcName = NormPlc(node.PlcName),
                Address = node.Address,
                Type = node.Type,
                Mode = node.Mode,
                Value = node.Value,
                StringWords = 8
            };
        }

        private static IEnumerable<ScenarioActionStep> ToActions(ScenarioNode node)
        {
            if (node.Kind == ScenarioNodeKind.MultiWrite)
                return ParseMultiWrite(node);

            return new[]
            {
                new ScenarioActionStep
                {
                    Kind = ActionKindFromNode(node.Kind),
                    PlcName = NormPlc(node.PlcName),
                    Address = node.Address,
                    Type = node.Type,
                    Value = node.Value,
                    StringWords = 8,
                    PulseWidthMs = node.Kind == ScenarioNodeKind.Pulse ? Math.Max(1, node.DelayMs) : 0,
                    PulseOffValue = string.IsNullOrWhiteSpace(node.PulseOffValue) ? DefaultOffValue(node.Type) : node.PulseOffValue,
                    Options = node.Options
                }
            };
        }

        private static IEnumerable<ScenarioActionStep> ParseMultiWrite(ScenarioNode node)
        {
            var steps = new List<ScenarioActionStep>();
            string text = string.IsNullOrWhiteSpace(node.Value) ? node.Address : node.Value;
            foreach (var raw in (text ?? "").Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string item = raw.Trim();
                int eq = item.IndexOf('=');
                if (eq <= 0) continue;
                string left = item.Substring(0, eq).Trim();
                string value = item.Substring(eq + 1).Trim();
                string plc = NormPlc(node.PlcName);
                string address = left;
                DataType type = node.Type;

                int colon = left.LastIndexOf(':');
                if (colon > 0)
                {
                    DataType parsed;
                    if (Enum.TryParse(left.Substring(colon + 1).Trim(), true, out parsed))
                    {
                        type = parsed;
                        address = left.Substring(0, colon).Trim();
                    }
                }

                int dot = address.IndexOf('.');
                if (dot > 0 && !address.Substring(0, dot).Contains("D") && !address.Substring(0, dot).Contains("M"))
                {
                    plc = NormPlc(address.Substring(0, dot));
                    address = address.Substring(dot + 1).Trim();
                }

                steps.Add(new ScenarioActionStep
                {
                    Kind = ScenarioActionKind.Write,
                    PlcName = plc,
                    Address = address,
                    Type = type,
                    Value = value,
                    StringWords = 8
                });
            }

            if (steps.Count == 0 && !string.IsNullOrWhiteSpace(node.Address))
                steps.AddRange(ToActions(new ScenarioNode { Kind = ScenarioNodeKind.Action, PlcName = node.PlcName, Address = node.Address, Type = node.Type, Value = node.Value }));
            return steps;
        }

        private static ScenarioEdgeMode EdgeFromNode(ScenarioNode node)
        {
            if (node.Mode == ScenarioTriggerMode.Off) return ScenarioEdgeMode.Falling;
            if (node.Mode == ScenarioTriggerMode.AnyChange) return ScenarioEdgeMode.AnyChange;
            return ScenarioEdgeMode.Rising;
        }

        private static ScenarioActionKind ActionKindFromNode(ScenarioNodeKind kind)
        {
            switch (kind)
            {
                case ScenarioNodeKind.Pulse: return ScenarioActionKind.Pulse;
                case ScenarioNodeKind.Variable: return ScenarioActionKind.SetVariable;
                case ScenarioNodeKind.Calculate: return ScenarioActionKind.Calculate;
                case ScenarioNodeKind.Recipe: return ScenarioActionKind.ApplyRecipe;
                case ScenarioNodeKind.DbRecord: return ScenarioActionKind.DbRecord;
                case ScenarioNodeKind.Mqtt: return ScenarioActionKind.MqttPublish;
                case ScenarioNodeKind.OpcUa: return ScenarioActionKind.OpcUaWrite;
                case ScenarioNodeKind.Http: return ScenarioActionKind.HttpRequest;
                default: return ScenarioActionKind.Write;
            }
        }

        private static ScenarioNodeKind NodeKindFromAction(ScenarioActionKind kind)
        {
            switch (kind)
            {
                case ScenarioActionKind.Pulse: return ScenarioNodeKind.Pulse;
                case ScenarioActionKind.SetVariable: return ScenarioNodeKind.Variable;
                case ScenarioActionKind.Calculate: return ScenarioNodeKind.Calculate;
                case ScenarioActionKind.ApplyRecipe: return ScenarioNodeKind.Recipe;
                case ScenarioActionKind.DbRecord: return ScenarioNodeKind.DbRecord;
                case ScenarioActionKind.RaiseAlarm: return ScenarioNodeKind.Alarm;
                case ScenarioActionKind.MqttPublish: return ScenarioNodeKind.Mqtt;
                case ScenarioActionKind.OpcUaWrite: return ScenarioNodeKind.OpcUa;
                case ScenarioActionKind.HttpRequest: return ScenarioNodeKind.Http;
                default: return ScenarioNodeKind.Action;
            }
        }

        private static ScenarioActionStep[] EffectiveActionNodes(ScenarioRule rule)
        {
            if (rule.Actions.Count > 0) return rule.Actions.Select(a => a.Clone()).ToArray();
            return new[]
            {
                new ScenarioActionStep
                {
                    Kind = ScenarioActionKind.Write,
                    PlcName = rule.ActionPlcName,
                    Address = rule.ActionAddress,
                    Type = rule.ActionType,
                    Value = rule.ActionValue,
                    StringWords = rule.ActionStringWords
                }
            };
        }

        private static ScenarioNode CreateDefaultNode(ScenarioNodeKind kind)
        {
            switch (kind)
            {
                case ScenarioNodeKind.Start:
                    return new ScenarioNode { Kind = kind };
                case ScenarioNodeKind.End:
                    return new ScenarioNode { Kind = kind };
                case ScenarioNodeKind.Trigger:
                case ScenarioNodeKind.Branch:
                case ScenarioNodeKind.Read:
                case ScenarioNodeKind.Compare:
                    return new ScenarioNode { Kind = kind, PlcName = "PLC1", Address = "D100", Type = DataType.Bool, Mode = ScenarioTriggerMode.On, Value = "ON" };
                case ScenarioNodeKind.EdgeTrigger:
                    return new ScenarioNode { Kind = kind, PlcName = "PLC1", Address = "D100", Type = DataType.Bool, Mode = ScenarioTriggerMode.On, Value = "ON" };
                case ScenarioNodeKind.WaitCondition:
                    return new ScenarioNode { Kind = kind, PlcName = "PLC1", Address = "M0", Type = DataType.Bool, Mode = ScenarioTriggerMode.On, Value = "ON", DelayMs = 30000 };
                case ScenarioNodeKind.Delay:
                    return new ScenarioNode { Kind = kind, DelayMs = 200 };
                case ScenarioNodeKind.MultiWrite:
                    return new ScenarioNode { Kind = kind, PlcName = "PLC1", Address = "", Type = DataType.Bool, Value = "PLC1.M0:Bool=ON; PLC1.D100:Int16=1" };
                case ScenarioNodeKind.Pulse:
                    return new ScenarioNode { Kind = kind, PlcName = "PLC1", Address = "M0", Type = DataType.Bool, Value = "ON", DelayMs = 300, PulseOffValue = "OFF" };
                case ScenarioNodeKind.Variable:
                    return new ScenarioNode { Kind = kind, Address = "lot", Type = DataType.Str, Value = "A001" };
                case ScenarioNodeKind.Calculate:
                    return new ScenarioNode { Kind = kind, Address = "total", Type = DataType.Real, Value = "$count + 1" };
                case ScenarioNodeKind.Recipe:
                    return new ScenarioNode { Kind = kind, Address = "default_recipe", Type = DataType.Str, Value = "" };
                case ScenarioNodeKind.DbRecord:
                    return new ScenarioNode { Kind = kind, Address = "production", Type = DataType.Str, Value = "lot=$lot; total=$total" };
                case ScenarioNodeKind.Timeout:
                    return new ScenarioNode { Kind = kind, DelayMs = 5000 };
                case ScenarioNodeKind.Retry:
                    return new ScenarioNode { Kind = kind, Value = "3", DelayMs = 500 };
                case ScenarioNodeKind.Alarm:
                    return new ScenarioNode { Kind = kind, Address = "ScenarioAlarm", Type = DataType.Str, Value = "劇本異常", Options = "Critical" };
                case ScenarioNodeKind.Mqtt:
                    return new ScenarioNode { Kind = kind, Address = "slmp/scenario/event", Type = DataType.Str, Value = "{\"rule\":\"$lot\"}" };
                case ScenarioNodeKind.OpcUa:
                    return new ScenarioNode { Kind = kind, Address = "ns=2;s=SLMP/PLC1/M0", Type = DataType.Bool, Value = "ON" };
                case ScenarioNodeKind.Http:
                    return new ScenarioNode { Kind = kind, Address = "http://localhost:8080/api/event", Type = DataType.Str, Value = "{\"event\":\"scenario\"}", Options = "POST" };
                default:
                    return new ScenarioNode { Kind = kind, PlcName = "PLC1", Address = "D101", Type = DataType.Bool, Mode = ScenarioTriggerMode.On, Value = "ON" };
            }
        }

        private static int DefaultX(ScenarioNodeKind kind)
        {
            switch (kind)
            {
                case ScenarioNodeKind.Start: return 24;
                case ScenarioNodeKind.Trigger:
                case ScenarioNodeKind.Branch:
                case ScenarioNodeKind.Read:
                case ScenarioNodeKind.Compare:
                case ScenarioNodeKind.EdgeTrigger:
                    return 252;
                case ScenarioNodeKind.And:
                case ScenarioNodeKind.Or:
                    return 482;
                case ScenarioNodeKind.Delay:
                case ScenarioNodeKind.WaitCondition:
                case ScenarioNodeKind.Timeout:
                case ScenarioNodeKind.Retry:
                    return 712;
                case ScenarioNodeKind.End:
                    return 1172;
                default:
                    return 942;
            }
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }

        private static string DefaultOffValue(DataType type)
        {
            return type == DataType.Bool ? "OFF" : "0";
        }

        private static int SafeInt(string text, int def)
        {
            int value;
            return int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : def;
        }

        private void ClampNode(ScenarioNode node)
        {
            int maxX = Math.Max(0, Width - node.Bounds.Width - 10);
            int maxY = Math.Max(0, Height - node.Bounds.Height - 10);
            int x = Math.Min(Math.Max(10, node.Bounds.X), maxX);
            int y = Math.Min(Math.Max(10, node.Bounds.Y), maxY);
            node.Bounds = new Rectangle(x, y, node.Bounds.Width, node.Bounds.Height);
        }

        private void DrawGrid(Graphics g)
        {
            using (var dot = new SolidBrush(Color.FromArgb(216, 224, 235)))
            {
                for (int x = 14; x < Width; x += 24)
                    for (int y = 14; y < Height; y += 24)
                        g.FillEllipse(dot, x, y, 2, 2);
            }
        }

        private void DrawConnections(Graphics g)
        {
            var nodes = OrderedNodes();
            if (nodes.Length < 2) return;
            using (var pen = new Pen(Color.FromArgb(79, 96, 122), 2.4F))
            {
                pen.CustomEndCap = new AdjustableArrowCap(5.5F, 5.5F);
                for (int i = 0; i < nodes.Length - 1; i++)
                {
                    Point a = new Point(nodes[i].Bounds.Right, nodes[i].Bounds.Top + nodes[i].Bounds.Height / 2);
                    Point b = new Point(nodes[i + 1].Bounds.Left, nodes[i + 1].Bounds.Top + nodes[i + 1].Bounds.Height / 2);
                    int mid = a.X + Math.Max(26, (b.X - a.X) / 2);
                    using (var path = new GraphicsPath())
                    {
                        path.AddBezier(a, new Point(mid, a.Y), new Point(mid, b.Y), b);
                        g.DrawPath(pen, path);
                    }
                }
            }
        }

        private void DrawNode(Graphics g, ScenarioNode node)
        {
            Color accent = NodeColor(node.Kind);
            Rectangle r = node.Bounds;
            using (var path = RoundedRect(r, 12))
            using (var shadow = new SolidBrush(Color.FromArgb(30, 15, 23, 42)))
            using (var fill = new LinearGradientBrush(r, node == _selected ? Color.FromArgb(248, 251, 255) : Color.White, Color.FromArgb(244, 247, 251), 90F))
            using (var border = new Pen(node == _selected ? accent : UiPalette.Border, node == _selected ? 2.2F : 1F))
            {
                var shadowRect = new Rectangle(r.X + 4, r.Y + 6, r.Width, r.Height);
                using (var shadowPath = RoundedRect(shadowRect, 12)) g.FillPath(shadow, shadowPath);
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }

            using (var accentBrush = new SolidBrush(accent))
            using (var topPath = RoundedTopRect(new Rectangle(r.Left, r.Top, r.Width, 24), 12))
                g.FillPath(accentBrush, topPath);

            using (var badgeBrush = new SolidBrush(Color.FromArgb(245, 248, 252)))
            using (var badgePath = RoundedRect(new Rectangle(r.Left + 12, r.Top + 8, 34, 28), 9))
                g.FillPath(badgeBrush, badgePath);

            string code = NodeCode(node.Kind);
            using (var codeFont = new Font("Segoe UI", 7.5F, FontStyle.Bold))
                TextRenderer.DrawText(g, code, codeFont,
                    new Rectangle(r.Left + 12, r.Top + 8, 34, 28), accent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            using (var titleFont = new Font("Segoe UI Semibold", 9.3F, FontStyle.Bold))
            using (var textFont = new Font("Segoe UI", 8.6F))
            using (var titleBrush = new SolidBrush(Color.White))
            using (var textBrush = new SolidBrush(UiPalette.Muted))
            {
                g.DrawString(NodeTitle(node.Kind), titleFont, titleBrush, r.Left + 54, r.Top + 4);
                g.DrawString(NodeDetail(node), textFont, textBrush,
                    new RectangleF(r.Left + 16, r.Top + 42, r.Width - 28, r.Height - 45));
            }
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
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

        private static GraphicsPath RoundedTopRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddLine(r.Right, r.Bottom, r.Left, r.Bottom);
            path.CloseFigure();
            return path;
        }

        private static Color NodeColor(ScenarioNodeKind kind)
        {
            switch (kind)
            {
                case ScenarioNodeKind.Start: return Color.FromArgb(15, 118, 110);
                case ScenarioNodeKind.End: return Color.FromArgb(100, 116, 139);
                case ScenarioNodeKind.Trigger: return Color.FromArgb(37, 99, 235);
                case ScenarioNodeKind.Branch: return Color.FromArgb(79, 70, 229);
                case ScenarioNodeKind.WaitCondition: return Color.FromArgb(202, 138, 4);
                case ScenarioNodeKind.Delay: return Color.FromArgb(217, 119, 6);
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
                default: return Color.FromArgb(22, 163, 74);
            }
        }

        private static ScenarioNodeKind ParseKind(string text)
        {
            switch ((text ?? "").Trim())
            {
                case "Trigger":
                case "條件": return ScenarioNodeKind.Trigger;
                case "開始": return ScenarioNodeKind.Start;
                case "結束": return ScenarioNodeKind.End;
                case "分支": return ScenarioNodeKind.Branch;
                case "等待條件": return ScenarioNodeKind.WaitCondition;
                case "Delay":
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

        private static string NodeTitle(ScenarioNodeKind kind)
        {
            switch (kind)
            {
                case ScenarioNodeKind.Start: return "開始";
                case ScenarioNodeKind.End: return "結束";
                case ScenarioNodeKind.Trigger: return "條件";
                case ScenarioNodeKind.Branch: return "分支";
                case ScenarioNodeKind.WaitCondition: return "等待條件";
                case ScenarioNodeKind.Delay: return "延遲";
                case ScenarioNodeKind.Read: return "讀取";
                case ScenarioNodeKind.MultiWrite: return "多點寫入";
                case ScenarioNodeKind.Pulse: return "脈衝";
                case ScenarioNodeKind.Variable: return "變數";
                case ScenarioNodeKind.Calculate: return "計算";
                case ScenarioNodeKind.Recipe: return "配方";
                case ScenarioNodeKind.DbRecord: return "DB記錄";
                case ScenarioNodeKind.Timeout: return "超時";
                case ScenarioNodeKind.Retry: return "重試";
                case ScenarioNodeKind.Alarm: return "告警";
                case ScenarioNodeKind.Mqtt: return "MQTT";
                case ScenarioNodeKind.OpcUa: return "OPC UA";
                case ScenarioNodeKind.Http: return "HTTP";
                case ScenarioNodeKind.And: return "AND";
                case ScenarioNodeKind.Or: return "OR";
                case ScenarioNodeKind.Compare: return "比較";
                case ScenarioNodeKind.EdgeTrigger: return "邊緣觸發";
                default: return "寫入";
            }
        }

        private static string NodeDetail(ScenarioNode node)
        {
            if (node.Kind == ScenarioNodeKind.Start) return "流程進入點";
            if (node.Kind == ScenarioNodeKind.End) return "流程完成";
            if (node.Kind == ScenarioNodeKind.And) return "所有條件成立";
            if (node.Kind == ScenarioNodeKind.Or) return "任一條件成立";
            if (node.Kind == ScenarioNodeKind.Delay) return node.DelayMs + " ms";
            if (node.Kind == ScenarioNodeKind.WaitCondition)
                return "等 " + NormPlc(node.PlcName) + "." + (node.Address ?? "") + " " + ModeText(node.Mode) + "，逾時 " + node.DelayMs + " ms";
            if (node.Kind == ScenarioNodeKind.Timeout) return "整段流程 " + node.DelayMs + " ms 內完成";
            if (node.Kind == ScenarioNodeKind.Retry) return "失敗重試 " + (node.Value ?? "0") + " 次，間隔 " + node.DelayMs + " ms";
            if (node.Kind == ScenarioNodeKind.Alarm) return (node.Options ?? "Critical") + ": " + (node.Value ?? "");
            if (IsTriggerNode(node))
                return NormPlc(node.PlcName) + "." + (node.Address ?? "") + " " + node.Type + " " + ModeText(node.Mode)
                    + (node.Mode == ScenarioTriggerMode.Equals || node.Mode == ScenarioTriggerMode.NotEquals ? " " + node.Value : "");
            if (node.Kind == ScenarioNodeKind.MultiWrite) return node.Value ?? "";
            if (node.Kind == ScenarioNodeKind.Pulse) return NormPlc(node.PlcName) + "." + (node.Address ?? "") + " " + node.Value + " → " + DefaultOffValue(node.Type) + " / " + node.DelayMs + " ms";
            if (node.Kind == ScenarioNodeKind.Variable) return "$" + (node.Address ?? "") + " = " + (node.Value ?? "");
            if (node.Kind == ScenarioNodeKind.Calculate) return "$" + (node.Address ?? "") + " = " + (node.Value ?? "");
            if (node.Kind == ScenarioNodeKind.Recipe) return "套用配方 " + (node.Address ?? node.Value ?? "");
            if (node.Kind == ScenarioNodeKind.DbRecord) return (node.Address ?? "scenario") + ": " + (node.Value ?? "");
            if (node.Kind == ScenarioNodeKind.Mqtt) return (node.Address ?? "") + " <= " + (node.Value ?? "");
            if (node.Kind == ScenarioNodeKind.OpcUa) return (node.Address ?? "") + " = " + (node.Value ?? "");
            if (node.Kind == ScenarioNodeKind.Http) return (string.IsNullOrWhiteSpace(node.Options) ? "POST" : node.Options) + " " + (node.Address ?? "");
            return NormPlc(node.PlcName) + "." + (node.Address ?? "") + " " + node.Type + " = " + (node.Value ?? "");
        }

        public static string NodeCode(ScenarioNodeKind kind)
        {
            switch (kind)
            {
                case ScenarioNodeKind.Start: return "GO";
                case ScenarioNodeKind.End: return "END";
                case ScenarioNodeKind.Trigger: return "IF";
                case ScenarioNodeKind.Branch: return "BR";
                case ScenarioNodeKind.WaitCondition: return "WAIT";
                case ScenarioNodeKind.Delay: return "T";
                case ScenarioNodeKind.Read: return "RD";
                case ScenarioNodeKind.MultiWrite: return "MSET";
                case ScenarioNodeKind.Pulse: return "PLS";
                case ScenarioNodeKind.Variable: return "VAR";
                case ScenarioNodeKind.Calculate: return "CALC";
                case ScenarioNodeKind.Recipe: return "RCP";
                case ScenarioNodeKind.DbRecord: return "DB";
                case ScenarioNodeKind.Timeout: return "TO";
                case ScenarioNodeKind.Retry: return "TRY";
                case ScenarioNodeKind.Alarm: return "ALM";
                case ScenarioNodeKind.Mqtt: return "MQTT";
                case ScenarioNodeKind.OpcUa: return "OPC";
                case ScenarioNodeKind.Http: return "HTTP";
                case ScenarioNodeKind.And: return "AND";
                case ScenarioNodeKind.Or: return "OR";
                case ScenarioNodeKind.Compare: return "CMP";
                case ScenarioNodeKind.EdgeTrigger: return "EDGE";
                default: return "SET";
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

        private void RaiseSelected()
        {
            var h = SelectedNodeChanged;
            if (h != null) h(this, new ScenarioNodeEventArgs(_selected));
        }

        private void RaiseChanged()
        {
            var h = CanvasChanged;
            if (h != null) h(this, EventArgs.Empty);
        }
    }
}
