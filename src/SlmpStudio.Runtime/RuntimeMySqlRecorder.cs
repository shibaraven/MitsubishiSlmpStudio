using System;
using System.Collections.Generic;
using System.Globalization;
using MitsubishiSlmp;
using MySqlConnector;

namespace SlmpStudio.Runtime
{
    internal sealed class RuntimeMySqlRecorder
    {
        private readonly MySqlSettings _settings;

        public RuntimeMySqlRecorder(MySqlSettings settings)
        {
            _settings = settings ?? new MySqlSettings();
        }

        public bool Enabled { get { return _settings.Enabled; } }

        public void EnsureDatabaseAndSchema()
        {
            if (!Enabled) return;
            using (var conn = new MySqlConnection(BuildConnectionString(false)))
            {
                conn.Open();
                Execute(conn, "CREATE DATABASE IF NOT EXISTS `" + EscapeIdentifier(_settings.Database) + "` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
            }

            using (var conn = new MySqlConnection(BuildConnectionString(true)))
            {
                conn.Open();
                Execute(conn, @"
CREATE TABLE IF NOT EXISTS tag_values (
  id BIGINT AUTO_INCREMENT PRIMARY KEY,
  ts DATETIME(3) NOT NULL,
  plc_name VARCHAR(64) NOT NULL,
  tag_name VARCHAR(128) NOT NULL,
  address VARCHAR(64) NOT NULL,
  data_type VARCHAR(32) NOT NULL,
  value_text TEXT NULL,
  quality VARCHAR(32) NOT NULL,
  error_text TEXT NULL,
  INDEX ix_tag_values_ts (ts),
  INDEX ix_tag_values_tag (plc_name, tag_name, ts)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");

                Execute(conn, @"
CREATE TABLE IF NOT EXISTS scenario_runs (
  id BIGINT AUTO_INCREMENT PRIMARY KEY,
  ts DATETIME(3) NOT NULL,
  rule_name VARCHAR(128) NOT NULL,
  trigger_plc VARCHAR(64) NOT NULL,
  trigger_address VARCHAR(64) NOT NULL,
  action_plc VARCHAR(64) NOT NULL,
  action_address VARCHAR(64) NOT NULL,
  action_value TEXT NULL,
  message TEXT NULL,
  INDEX ix_scenario_runs_ts (ts)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");

                Execute(conn, @"
CREATE TABLE IF NOT EXISTS audit_logs (
  id BIGINT AUTO_INCREMENT PRIMARY KEY,
  ts DATETIME(3) NOT NULL,
  level VARCHAR(32) NOT NULL,
  message TEXT NOT NULL,
  INDEX ix_audit_logs_ts (ts)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");

                Execute(conn, @"
CREATE TABLE IF NOT EXISTS alarm_events (
  id BIGINT AUTO_INCREMENT PRIMARY KEY,
  event_uid VARCHAR(64) NOT NULL,
  ts DATETIME(3) NOT NULL,
  state VARCHAR(32) NOT NULL,
  severity VARCHAR(32) NOT NULL,
  rule_name VARCHAR(128) NOT NULL,
  plc_name VARCHAR(64) NOT NULL,
  tag_name VARCHAR(128) NULL,
  address VARCHAR(64) NULL,
  value_text TEXT NULL,
  message TEXT NULL,
  acknowledged TINYINT(1) NOT NULL DEFAULT 0,
  ack_user VARCHAR(128) NULL,
  ack_ts DATETIME(3) NULL,
  clear_ts DATETIME(3) NULL,
  INDEX ix_alarm_events_ts (ts),
  INDEX ix_alarm_events_uid (event_uid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");

                Execute(conn, @"
CREATE TABLE IF NOT EXISTS recipe_items (
  id BIGINT AUTO_INCREMENT PRIMARY KEY,
  recipe_name VARCHAR(128) NOT NULL,
  plc_name VARCHAR(64) NOT NULL,
  tag_name VARCHAR(128) NULL,
  address VARCHAR(64) NULL,
  data_type VARCHAR(32) NOT NULL,
  value_text TEXT NOT NULL,
  string_words INT NOT NULL DEFAULT 8,
  sort_order INT NOT NULL DEFAULT 0,
  UNIQUE KEY ux_recipe_item (recipe_name, plc_name, tag_name, address)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");

                Execute(conn, @"
CREATE TABLE IF NOT EXISTS recipe_runs (
  id BIGINT AUTO_INCREMENT PRIMARY KEY,
  ts DATETIME(3) NOT NULL,
  recipe_name VARCHAR(128) NOT NULL,
  user_name VARCHAR(128) NOT NULL,
  success TINYINT(1) NOT NULL,
  item_count INT NOT NULL DEFAULT 0,
  message TEXT NULL,
  INDEX ix_recipe_runs_ts (ts),
  INDEX ix_recipe_runs_name (recipe_name, ts)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");

                Execute(conn, @"
CREATE TABLE IF NOT EXISTS scenario_data_logs (
  id BIGINT AUTO_INCREMENT PRIMARY KEY,
  ts DATETIME(3) NOT NULL,
  rule_name VARCHAR(128) NOT NULL,
  data_key VARCHAR(128) NOT NULL,
  data_value TEXT NULL,
  INDEX ix_scenario_data_ts (ts),
  INDEX ix_scenario_data_rule (rule_name, ts)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
            }
        }

        public void InsertTagValue(PlcTag tag)
        {
            if (!Enabled || tag == null) return;
            InsertQueuedRecord(StoreForwardRecord.DbTagValue(tag));
        }

        public void InsertQueuedRecord(StoreForwardRecord record)
        {
            if (!Enabled || record == null) return;
            ExecuteWithConnection(delegate(MySqlConnection conn)
            {
                InsertRecord(conn, record);
            });
        }

        public void InsertScenarioRun(ScenarioRule rule, string message)
        {
            if (!Enabled || rule == null) return;
            InsertQueuedRecord(StoreForwardRecord.DbScenarioRun(rule, message));
        }

        public void InsertAlarmEvent(AlarmEvent alarmEvent)
        {
            if (!Enabled || alarmEvent == null) return;
            InsertQueuedRecord(StoreForwardRecord.DbAlarmEvent(alarmEvent));
        }

        public void InsertAudit(string level, string message)
        {
            if (!Enabled || string.IsNullOrWhiteSpace(message)) return;
            InsertQueuedRecord(StoreForwardRecord.DbAudit(level, message));
        }

        public void InsertRecipeRun(string recipeName, string userName, bool success, int itemCount, string message)
        {
            if (!Enabled) return;
            InsertQueuedRecord(StoreForwardRecord.DbRecipeRun(recipeName, userName, success, itemCount, message));
        }

        public void InsertScenarioData(string ruleName, string dataKey, string dataValue)
        {
            if (!Enabled) return;
            InsertQueuedRecord(StoreForwardRecord.DbScenarioData(ruleName, dataKey, dataValue));
        }

        public string[] ListRecipeNames()
        {
            var list = new List<string>();
            if (!Enabled) return list.ToArray();
            ExecuteWithConnection(delegate(MySqlConnection conn)
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT DISTINCT recipe_name FROM recipe_items ORDER BY recipe_name";
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                            list.Add(reader.GetString(0));
                    }
                }
            });
            return list.ToArray();
        }

        public List<RuntimeRecipeItem> LoadRecipe(string recipeName)
        {
            var list = new List<RuntimeRecipeItem>();
            if (!Enabled || string.IsNullOrWhiteSpace(recipeName)) return list;
            ExecuteWithConnection(delegate(MySqlConnection conn)
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT plc_name, tag_name, address, data_type, value_text, string_words
FROM recipe_items WHERE recipe_name=@name ORDER BY sort_order, id";
                    cmd.Parameters.AddWithValue("@name", recipeName.Trim());
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new RuntimeRecipeItem
                            {
                                PlcName = reader.GetString(0),
                                TagName = reader.IsDBNull(1) ? "" : reader.GetString(1),
                                Address = reader.IsDBNull(2) ? "" : reader.GetString(2),
                                Type = ParseType(reader.GetString(3)),
                                Value = reader.GetString(4),
                                StringWords = reader.GetInt32(5)
                            });
                        }
                    }
                }
            });
            return list;
        }

        public List<RuntimeHistoryPoint> QueryTagHistory(string plcName, string target, int minutes, int limit)
        {
            var list = new List<RuntimeHistoryPoint>();
            if (!Enabled) return list;
            minutes = Math.Max(1, Math.Min(1440, minutes));
            limit = Math.Max(1, Math.Min(2000, limit));
            string plc = NormPlc(plcName);
            string text = (target ?? "").Trim();

            ExecuteWithConnection(delegate(MySqlConnection conn)
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
SELECT ts, plc_name, tag_name, address, data_type, value_text, quality
FROM tag_values
WHERE ts >= DATE_SUB(NOW(3), INTERVAL @minutes MINUTE)
  AND (@plc = '' OR plc_name = @plc)
  AND (@target = '' OR tag_name = @target OR address = @target)
ORDER BY ts DESC
LIMIT @limit";
                    cmd.Parameters.AddWithValue("@minutes", minutes);
                    cmd.Parameters.AddWithValue("@plc", string.IsNullOrWhiteSpace(plcName) ? "" : plc);
                    cmd.Parameters.AddWithValue("@target", text);
                    cmd.Parameters.AddWithValue("@limit", limit);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new RuntimeHistoryPoint
                            {
                                Time = reader.GetDateTime(0),
                                PlcName = reader.GetString(1),
                                TagName = reader.GetString(2),
                                Address = reader.GetString(3),
                                Type = reader.GetString(4),
                                Value = reader.IsDBNull(5) ? "" : reader.GetString(5),
                                Quality = reader.GetString(6)
                            });
                        }
                    }
                }
            });
            list.Reverse();
            return list;
        }

        private void InsertRecord(MySqlConnection conn, StoreForwardRecord record)
        {
            if (record.Type == "tag_values")
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO tag_values
(ts, plc_name, tag_name, address, data_type, value_text, quality, error_text)
VALUES (@ts, @plc, @tag, @address, @type, @value, @quality, @error)";
                    cmd.Parameters.AddWithValue("@ts", Date(record, "ts"));
                    cmd.Parameters.AddWithValue("@plc", Text(record, "plc_name"));
                    cmd.Parameters.AddWithValue("@tag", Text(record, "tag_name"));
                    cmd.Parameters.AddWithValue("@address", Text(record, "address"));
                    cmd.Parameters.AddWithValue("@type", Text(record, "data_type"));
                    cmd.Parameters.AddWithValue("@value", Text(record, "value_text"));
                    cmd.Parameters.AddWithValue("@quality", Text(record, "quality"));
                    cmd.Parameters.AddWithValue("@error", Text(record, "error_text"));
                    cmd.ExecuteNonQuery();
                }
                return;
            }

            if (record.Type == "scenario_runs")
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO scenario_runs
(ts, rule_name, trigger_plc, trigger_address, action_plc, action_address, action_value, message)
VALUES (@ts, @name, @tplc, @taddr, @aplc, @aaddr, @value, @message)";
                    cmd.Parameters.AddWithValue("@ts", Date(record, "ts"));
                    cmd.Parameters.AddWithValue("@name", Text(record, "rule_name"));
                    cmd.Parameters.AddWithValue("@tplc", Text(record, "trigger_plc"));
                    cmd.Parameters.AddWithValue("@taddr", Text(record, "trigger_address"));
                    cmd.Parameters.AddWithValue("@aplc", Text(record, "action_plc"));
                    cmd.Parameters.AddWithValue("@aaddr", Text(record, "action_address"));
                    cmd.Parameters.AddWithValue("@value", Text(record, "action_value"));
                    cmd.Parameters.AddWithValue("@message", Text(record, "message"));
                    cmd.ExecuteNonQuery();
                }
                return;
            }

            if (record.Type == "alarm_events")
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO alarm_events
(event_uid, ts, state, severity, rule_name, plc_name, tag_name, address, value_text, message,
 acknowledged, ack_user, ack_ts, clear_ts)
VALUES (@uid, @ts, @state, @severity, @rule, @plc, @tag, @address, @value, @message,
 @acked, @ackUser, @ackTs, @clearTs)";
                    cmd.Parameters.AddWithValue("@uid", Text(record, "event_uid"));
                    cmd.Parameters.AddWithValue("@ts", Date(record, "ts"));
                    cmd.Parameters.AddWithValue("@state", Text(record, "state"));
                    cmd.Parameters.AddWithValue("@severity", Text(record, "severity"));
                    cmd.Parameters.AddWithValue("@rule", Text(record, "rule_name"));
                    cmd.Parameters.AddWithValue("@plc", Text(record, "plc_name"));
                    cmd.Parameters.AddWithValue("@tag", Text(record, "tag_name"));
                    cmd.Parameters.AddWithValue("@address", Text(record, "address"));
                    cmd.Parameters.AddWithValue("@value", Text(record, "value_text"));
                    cmd.Parameters.AddWithValue("@message", Text(record, "message"));
                    cmd.Parameters.AddWithValue("@acked", Text(record, "acknowledged") == "1" ? 1 : 0);
                    cmd.Parameters.AddWithValue("@ackUser", Text(record, "ack_user"));
                    cmd.Parameters.AddWithValue("@ackTs", NullableDate(record, "ack_ts"));
                    cmd.Parameters.AddWithValue("@clearTs", NullableDate(record, "clear_ts"));
                    cmd.ExecuteNonQuery();
                }
                return;
            }

            if (record.Type == "audit_logs")
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "INSERT INTO audit_logs (ts, level, message) VALUES (@ts, @level, @message)";
                    cmd.Parameters.AddWithValue("@ts", Date(record, "ts"));
                    cmd.Parameters.AddWithValue("@level", Text(record, "level"));
                    cmd.Parameters.AddWithValue("@message", Text(record, "message"));
                    cmd.ExecuteNonQuery();
                }
                return;
            }

            if (record.Type == "recipe_runs")
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO recipe_runs
(ts, recipe_name, user_name, success, item_count, message)
VALUES (@ts, @name, @user, @success, @count, @message)";
                    cmd.Parameters.AddWithValue("@ts", Date(record, "ts"));
                    cmd.Parameters.AddWithValue("@name", Text(record, "recipe_name"));
                    cmd.Parameters.AddWithValue("@user", Text(record, "user_name"));
                    cmd.Parameters.AddWithValue("@success", Text(record, "success") == "1" ? 1 : 0);
                    cmd.Parameters.AddWithValue("@count", SafeInt(Text(record, "item_count")));
                    cmd.Parameters.AddWithValue("@message", Text(record, "message"));
                    cmd.ExecuteNonQuery();
                }
                return;
            }

            if (record.Type == "scenario_data_logs")
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO scenario_data_logs
(ts, rule_name, data_key, data_value)
VALUES (@ts, @rule, @key, @value)";
                    cmd.Parameters.AddWithValue("@ts", Date(record, "ts"));
                    cmd.Parameters.AddWithValue("@rule", Text(record, "rule_name"));
                    cmd.Parameters.AddWithValue("@key", Text(record, "data_key"));
                    cmd.Parameters.AddWithValue("@value", Text(record, "data_value"));
                    cmd.ExecuteNonQuery();
                }
                return;
            }

            throw new InvalidOperationException("Unsupported DB queue record: " + record.Type);
        }

        private void ExecuteWithConnection(Action<MySqlConnection> action)
        {
            using (var conn = new MySqlConnection(BuildConnectionString(true)))
            {
                conn.Open();
                action(conn);
            }
        }

        private string BuildConnectionString(bool includeDatabase)
        {
            var builder = new MySqlConnectionStringBuilder
            {
                Server = _settings.Host,
                Port = (uint)_settings.Port,
                UserID = _settings.User,
                Password = _settings.Password,
                ConnectionTimeout = 5,
                DefaultCommandTimeout = 5,
                SslMode = MySqlSslMode.Preferred,
                AllowUserVariables = true
            };
            if (includeDatabase) builder.Database = _settings.Database;
            return builder.ConnectionString;
        }

        private static void Execute(MySqlConnection conn, string sql)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        private static string EscapeIdentifier(string value)
        {
            string text = string.IsNullOrWhiteSpace(value) ? "slmp_studio_test" : value.Trim();
            return text.Replace("`", "``");
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }

        private static DataType ParseType(string text)
        {
            DataType type;
            return Enum.TryParse((text ?? "").Trim(), true, out type) ? type : DataType.Int16;
        }

        private static int SafeInt(string text)
        {
            int value;
            return int.TryParse(text ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : 0;
        }

        private static string Text(StoreForwardRecord record, string key)
        {
            string value;
            return record.Fields.TryGetValue(key, out value) ? value : "";
        }

        private static DateTime Date(StoreForwardRecord record, string key)
        {
            DateTime value;
            return DateTime.TryParse(Text(record, key), null, DateTimeStyles.RoundtripKind, out value)
                ? value
                : DateTime.Now;
        }

        private static object NullableDate(StoreForwardRecord record, string key)
        {
            string text = Text(record, key);
            if (string.IsNullOrWhiteSpace(text)) return DBNull.Value;
            DateTime value;
            return DateTime.TryParse(text, null, DateTimeStyles.RoundtripKind, out value) ? (object)value : DBNull.Value;
        }
    }
}
