using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MitsubishiSlmp
{
    public enum ScenarioIssueSeverity { Info, Warning, Error }

    public sealed class ScenarioValidationIssue
    {
        public ScenarioIssueSeverity Severity { get; set; }
        public string Target { get; set; }
        public string Message { get; set; }

        public override string ToString()
        {
            return Severity + " [" + Target + "] " + Message;
        }
    }

    public sealed class ScenarioValidationResult
    {
        private readonly List<ScenarioValidationIssue> _issues = new List<ScenarioValidationIssue>();

        public IList<ScenarioValidationIssue> Issues { get { return _issues; } }
        public bool IsValid { get { return !_issues.Any(i => i.Severity == ScenarioIssueSeverity.Error); } }

        public void Add(ScenarioIssueSeverity severity, string target, string message)
        {
            _issues.Add(new ScenarioValidationIssue { Severity = severity, Target = target, Message = message });
        }
    }

    public static class TagResolver
    {
        public static string ResolveAddress(string text, IEnumerable<PlcTag> tags)
        {
            PlcTag tag;
            return ResolveAddress(text, "PLC1", tags, out tag);
        }

        public static string ResolveAddress(string text, IEnumerable<PlcTag> tags, out PlcTag matchedTag)
        {
            return ResolveAddress(text, "PLC1", tags, out matchedTag);
        }

        public static string ResolveAddress(string text, string plcName, IEnumerable<PlcTag> tags, out PlcTag matchedTag)
        {
            matchedTag = null;
            string key = (text ?? "").Trim();
            if (key.Length == 0) return "";
            if (key[0] == '@' || key[0] == '$') key = key.Substring(1).Trim();
            string plc = NormPlc(plcName);

            if (tags != null)
            {
                foreach (var t in tags)
                {
                    if (t == null || string.IsNullOrWhiteSpace(t.Name)) continue;
                    string tagPlc = NormPlc(t.PlcName);
                    bool samePlc = string.Equals(tagPlc, plc, StringComparison.OrdinalIgnoreCase);
                    bool localMatch = samePlc && string.Equals(t.Name.Trim(), key, StringComparison.OrdinalIgnoreCase);
                    bool qualifiedMatch = string.Equals(tagPlc + "." + t.Name.Trim(), key, StringComparison.OrdinalIgnoreCase);
                    if (localMatch || qualifiedMatch)
                    {
                        matchedTag = t;
                        return (t.Address ?? "").Trim();
                    }
                }
            }
            return key;
        }

        public static ScenarioRule ResolveRule(ScenarioRule rule, IEnumerable<PlcTag> tags)
        {
            if (rule == null) return null;
            PlcTag triggerTag;
            PlcTag actionTag;
            var copy = rule.Clone();
            copy.TriggerPlcName = NormPlc(copy.TriggerPlcName);
            copy.ActionPlcName = NormPlc(copy.ActionPlcName);
            copy.TriggerAddress = ResolveAddress(copy.TriggerAddress, copy.TriggerPlcName, tags, out triggerTag);
            copy.ActionAddress = ResolveAddress(copy.ActionAddress, copy.ActionPlcName, tags, out actionTag);
            if (triggerTag != null)
            {
                copy.TriggerPlcName = NormPlc(triggerTag.PlcName);
                copy.TriggerType = triggerTag.Type;
                copy.TriggerStringWords = triggerTag.StringWords;
            }
            if (actionTag != null)
            {
                copy.ActionPlcName = NormPlc(actionTag.PlcName);
                copy.ActionType = actionTag.Type;
                copy.ActionStringWords = actionTag.StringWords;
            }
            foreach (var condition in copy.Conditions)
                ResolveCondition(condition, tags);
            if (copy.WaitCondition != null)
                ResolveCondition(copy.WaitCondition, tags);
            foreach (var action in copy.Actions)
                ResolveAction(action, tags);
            return copy;
        }

        private static void ResolveCondition(ScenarioCondition condition, IEnumerable<PlcTag> tags)
        {
            if (condition == null) return;
            PlcTag tag;
            condition.PlcName = NormPlc(condition.PlcName);
            condition.Address = ResolveAddress(condition.Address, condition.PlcName, tags, out tag);
            if (tag == null) return;
            condition.PlcName = NormPlc(tag.PlcName);
            condition.Type = tag.Type;
            condition.StringWords = tag.StringWords;
        }

        private static void ResolveAction(ScenarioActionStep action, IEnumerable<PlcTag> tags)
        {
            if (action == null) return;
            PlcTag tag;
            action.PlcName = NormPlc(action.PlcName);
            action.Address = ResolveAddress(action.Address, action.PlcName, tags, out tag);
            if (tag == null) return;
            action.PlcName = NormPlc(tag.PlcName);
            action.Type = tag.Type;
            action.StringWords = tag.StringWords;
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }
    }

    public static class ScenarioValidator
    {
        public static ScenarioValidationResult ValidateTags(IEnumerable<PlcTag> tags, PlcProfile profile)
        {
            return ValidateTags(tags, delegate { return profile; });
        }

        public static ScenarioValidationResult ValidateTags(IEnumerable<PlcTag> tags, Func<string, PlcProfile> profileResolver)
        {
            var result = new ScenarioValidationResult();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tag in tags ?? Enumerable.Empty<PlcTag>())
            {
                if (tag == null) continue;
                string plcName = NormPlc(tag.PlcName);
                string target = "Tag " + plcName + "." + (tag.Name ?? "");
                if (string.IsNullOrWhiteSpace(tag.Name))
                {
                    result.Add(ScenarioIssueSeverity.Error, target, "Tag 名稱不可空白");
                    continue;
                }
                if (!names.Add(plcName + "|" + tag.Name.Trim()))
                    result.Add(ScenarioIssueSeverity.Error, target, "同一台 PLC 內 Tag 名稱重複");
                if (string.IsNullOrWhiteSpace(tag.Address))
                {
                    result.Add(ScenarioIssueSeverity.Error, target, "PLC 位址不可空白");
                    continue;
                }
                try
                {
                    var profile = ResolveProfile(profileResolver, plcName);
                    profile.ValidateAddress(tag.Address, tag.Type, tag.StringWords);
                }
                catch (Exception ex)
                {
                    result.Add(ScenarioIssueSeverity.Error, target, ex.Message);
                }
            }
            return result;
        }

        public static ScenarioValidationResult ValidateRules(IEnumerable<ScenarioRule> rules, IEnumerable<PlcTag> tags, PlcProfile profile)
        {
            return ValidateRules(rules, tags, delegate { return profile; });
        }

        public static ScenarioValidationResult ValidateRules(IEnumerable<ScenarioRule> rules, IEnumerable<PlcTag> tags, Func<string, PlcProfile> profileResolver)
        {
            var result = new ScenarioValidationResult();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in rules ?? Enumerable.Empty<ScenarioRule>())
                ValidateRule(rule, tags, profileResolver, names, result);
            return result;
        }

        public static ScenarioValidationResult ValidateRule(ScenarioRule rule, IEnumerable<PlcTag> tags, PlcProfile profile)
        {
            return ValidateRule(rule, tags, delegate { return profile; });
        }

        public static ScenarioValidationResult ValidateRule(ScenarioRule rule, IEnumerable<PlcTag> tags, Func<string, PlcProfile> profileResolver)
        {
            var result = new ScenarioValidationResult();
            ValidateRule(rule, tags, profileResolver, new HashSet<string>(StringComparer.OrdinalIgnoreCase), result);
            return result;
        }

        private static void ValidateRule(ScenarioRule rule, IEnumerable<PlcTag> tags, Func<string, PlcProfile> profileResolver, HashSet<string> names, ScenarioValidationResult result)
        {
            if (rule == null)
            {
                result.Add(ScenarioIssueSeverity.Error, "Rule", "劇本為空");
                return;
            }

            string target = "Rule " + (rule.Name ?? "");
            if (string.IsNullOrWhiteSpace(rule.Name))
                result.Add(ScenarioIssueSeverity.Error, target, "劇本名稱不可空白");
            else if (!names.Add(rule.Name.Trim()))
                result.Add(ScenarioIssueSeverity.Error, target, "劇本名稱重複");

            if (rule.DelayMs < 0)
                result.Add(ScenarioIssueSeverity.Error, target, "延遲不可小於 0");
            if (rule.ExecutionTimeoutMs < 0)
                result.Add(ScenarioIssueSeverity.Error, target, "超時不可小於 0");
            if (rule.RetryCount < 0)
                result.Add(ScenarioIssueSeverity.Error, target, "重試次數不可小於 0");
            if (rule.RetryDelayMs < 0)
                result.Add(ScenarioIssueSeverity.Error, target, "重試間隔不可小於 0");
            if (!rule.Enabled)
                result.Add(ScenarioIssueSeverity.Info, target, "此劇本目前停用");

            PlcTag triggerTag;
            PlcTag actionTag;
            string triggerPlc = NormPlc(rule.TriggerPlcName);
            string actionPlc = NormPlc(rule.ActionPlcName);
            string triggerAddress = TagResolver.ResolveAddress(rule.TriggerAddress, triggerPlc, tags, out triggerTag);
            string actionAddress = TagResolver.ResolveAddress(rule.ActionAddress, actionPlc, tags, out actionTag);
            if (triggerTag != null) triggerPlc = NormPlc(triggerTag.PlcName);
            if (actionTag != null) actionPlc = NormPlc(actionTag.PlcName);

            if (triggerTag != null && triggerTag.Type != rule.TriggerType)
                result.Add(ScenarioIssueSeverity.Warning, target, "觸發 Tag 型別會覆蓋劇本型別: " + triggerTag.Type);
            if (actionTag != null && actionTag.Type != rule.ActionType)
                result.Add(ScenarioIssueSeverity.Warning, target, "動作 Tag 型別會覆蓋劇本型別: " + actionTag.Type);
            if (actionTag != null && !actionTag.Writable)
                result.Add(ScenarioIssueSeverity.Error, target, "動作 Tag 未開啟可寫入: " + actionTag.Name);

            DataType triggerType = triggerTag != null ? triggerTag.Type : rule.TriggerType;
            DataType actionType = actionTag != null ? actionTag.Type : rule.ActionType;
            int triggerWords = triggerTag != null ? triggerTag.StringWords : SafeWords(rule.TriggerStringWords);
            int actionWords = actionTag != null ? actionTag.StringWords : SafeWords(rule.ActionStringWords);

            try { ResolveProfile(profileResolver, triggerPlc).ValidateAddress(triggerAddress, triggerType, triggerWords); }
            catch (Exception ex) { result.Add(ScenarioIssueSeverity.Error, target, "觸發位址: " + ex.Message); }

            try { ResolveProfile(profileResolver, actionPlc).ValidateWriteAddress(actionAddress, actionType, actionWords); }
            catch (Exception ex) { result.Add(ScenarioIssueSeverity.Error, target, "動作位址: " + ex.Message); }

            ValidateValue("觸發值", rule.TriggerMode, triggerType, rule.TriggerValue, result, target);
            ValidateWriteValue("動作值", actionType, rule.ActionValue, result, target);

            foreach (var condition in rule.Conditions)
                ValidateCondition("條件", condition, tags, profileResolver, result, target);
            if (rule.WaitCondition != null && !string.IsNullOrWhiteSpace(rule.WaitCondition.Address))
            {
                if (rule.WaitTimeoutMs < 0)
                    result.Add(ScenarioIssueSeverity.Error, target, "等待逾時不可小於 0");
                ValidateCondition("等待條件", rule.WaitCondition, tags, profileResolver, result, target);
            }
            foreach (var action in rule.Actions)
                ValidateAction("動作", action, tags, profileResolver, result, target);
        }

        private static void ValidateCondition(string label, ScenarioCondition condition, IEnumerable<PlcTag> tags, Func<string, PlcProfile> profileResolver, ScenarioValidationResult result, string target)
        {
            if (condition == null || string.IsNullOrWhiteSpace(condition.Address)) return;
            PlcTag tag;
            string plc = NormPlc(condition.PlcName);
            string address = TagResolver.ResolveAddress(condition.Address, plc, tags, out tag);
            if (tag != null) plc = NormPlc(tag.PlcName);
            DataType type = tag == null ? condition.Type : tag.Type;
            int words = tag == null ? SafeWords(condition.StringWords) : tag.StringWords;
            try { ResolveProfile(profileResolver, plc).ValidateAddress(address, type, words); }
            catch (Exception ex) { result.Add(ScenarioIssueSeverity.Error, target, label + "位址: " + ex.Message); }
            ValidateValue(label + "值", condition.Mode, type, condition.Value, result, target);
        }

        private static void ValidateAction(string label, ScenarioActionStep action, IEnumerable<PlcTag> tags, Func<string, PlcProfile> profileResolver, ScenarioValidationResult result, string target)
        {
            if (action == null) return;
            if (action.Kind == ScenarioActionKind.SetVariable || action.Kind == ScenarioActionKind.Calculate)
            {
                if (string.IsNullOrWhiteSpace(action.Address))
                    result.Add(ScenarioIssueSeverity.Error, target, label + "變數名稱不可空白");
                if (action.Kind == ScenarioActionKind.Calculate && string.IsNullOrWhiteSpace(action.Value))
                    result.Add(ScenarioIssueSeverity.Error, target, label + "計算式不可空白");
                return;
            }
            if (action.Kind == ScenarioActionKind.ApplyRecipe)
            {
                if (string.IsNullOrWhiteSpace(action.Address) && string.IsNullOrWhiteSpace(action.Value))
                    result.Add(ScenarioIssueSeverity.Error, target, "配方名稱不可空白");
                return;
            }
            if (action.Kind == ScenarioActionKind.DbRecord)
            {
                if (string.IsNullOrWhiteSpace(action.Value))
                    result.Add(ScenarioIssueSeverity.Warning, target, "DB 記錄內容為空");
                return;
            }
            if (action.Kind == ScenarioActionKind.MqttPublish)
            {
                if (string.IsNullOrWhiteSpace(action.Address))
                    result.Add(ScenarioIssueSeverity.Error, target, "MQTT topic 不可空白");
                return;
            }
            if (action.Kind == ScenarioActionKind.OpcUaWrite)
            {
                if (string.IsNullOrWhiteSpace(action.Address))
                    result.Add(ScenarioIssueSeverity.Error, target, "OPC UA NodeId 不可空白");
                return;
            }
            if (action.Kind == ScenarioActionKind.HttpRequest)
            {
                Uri uri;
                if (string.IsNullOrWhiteSpace(action.Address) || !Uri.TryCreate(action.Address, UriKind.Absolute, out uri))
                    result.Add(ScenarioIssueSeverity.Error, target, "HTTP URL 格式錯誤");
                return;
            }
            if (action.Kind == ScenarioActionKind.RaiseAlarm)
            {
                if (string.IsNullOrWhiteSpace(action.Value))
                    result.Add(ScenarioIssueSeverity.Warning, target, "告警訊息為空");
                return;
            }
            if (string.IsNullOrWhiteSpace(action.Address)) return;
            PlcTag tag;
            string plc = NormPlc(action.PlcName);
            string address = TagResolver.ResolveAddress(action.Address, plc, tags, out tag);
            if (tag != null) plc = NormPlc(tag.PlcName);
            if (tag != null && !tag.Writable)
                result.Add(ScenarioIssueSeverity.Error, target, label + " Tag 未開啟可寫入: " + tag.Name);
            DataType type = tag == null ? action.Type : tag.Type;
            int words = tag == null ? SafeWords(action.StringWords) : tag.StringWords;
            try { ResolveProfile(profileResolver, plc).ValidateWriteAddress(address, type, words); }
            catch (Exception ex) { result.Add(ScenarioIssueSeverity.Error, target, label + "位址: " + ex.Message); }
            ValidateWriteValue(label + "值", type, action.Value, result, target);
            if (action.Kind == ScenarioActionKind.Pulse)
            {
                if (action.PulseWidthMs < 0)
                    result.Add(ScenarioIssueSeverity.Error, target, "脈衝時間不可小於 0");
                ValidateWriteValue(label + "復歸值", type, string.IsNullOrWhiteSpace(action.PulseOffValue) ? (type == DataType.Bool ? "OFF" : "0") : action.PulseOffValue, result, target);
            }
        }

        private static void ValidateValue(string label, ScenarioTriggerMode mode, DataType type, string value, ScenarioValidationResult result, string target)
        {
            if (mode != ScenarioTriggerMode.Equals && mode != ScenarioTriggerMode.NotEquals) return;
            ValidateWriteValue(label, type, value, result, target);
        }

        private static void ValidateWriteValue(string label, DataType type, string value, ScenarioValidationResult result, string target)
        {
            try
            {
                switch (type)
                {
                    case DataType.Bool:
                        ParseBool(value);
                        break;
                    case DataType.Int16:
                        short.Parse((value ?? "").Trim(), CultureInfo.InvariantCulture);
                        break;
                    case DataType.UInt16:
                        ushort.Parse((value ?? "").Trim(), CultureInfo.InvariantCulture);
                        break;
                    case DataType.Int32:
                        int.Parse((value ?? "").Trim(), CultureInfo.InvariantCulture);
                        break;
                    case DataType.Real:
                        float.Parse((value ?? "").Trim(), CultureInfo.InvariantCulture);
                        break;
                }
            }
            catch
            {
                result.Add(ScenarioIssueSeverity.Error, target, label + " 格式不符合 " + type);
            }
        }

        private static bool ParseBool(string text)
        {
            string v = (text ?? "").Trim();
            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)
                || v.Equals("on", StringComparison.OrdinalIgnoreCase)
                || v.Equals("yes", StringComparison.OrdinalIgnoreCase)
                || v == "開")
                return true;
            if (v == "0" || v.Length == 0 || v.Equals("false", StringComparison.OrdinalIgnoreCase)
                || v.Equals("off", StringComparison.OrdinalIgnoreCase)
                || v.Equals("no", StringComparison.OrdinalIgnoreCase)
                || v == "關")
                return false;
            throw new FormatException();
        }

        private static int SafeWords(int value)
        {
            return value <= 0 ? 8 : value;
        }

        private static PlcProfile ResolveProfile(Func<string, PlcProfile> profileResolver, string plcName)
        {
            if (profileResolver == null) return PlcProfileCatalog.Get(PlcSeries.Fx5u);
            var profile = profileResolver(NormPlc(plcName));
            if (profile == null) throw new SlmpException("找不到 PLC Profile: " + NormPlc(plcName));
            return profile;
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }
    }
}
