using System;
using System.Collections.Generic;
using System.Globalization;
using MitsubishiSlmp;
using MySqlConnector;

namespace SlmpStudio.App
{
    internal sealed class RecipeItem
    {
        public string PlcName { get; set; }
        public string TagName { get; set; }
        public string Address { get; set; }
        public DataType Type { get; set; }
        public string Value { get; set; }
        public int StringWords { get; set; }
    }

    internal sealed class MySqlDataRecorder
    {
        private readonly MySqlSettings _settings;

        public MySqlDataRecorder(MySqlSettings settings)
        {
            _settings = settings ?? new MySqlSettings();
        }

        public bool Enabled { get { return _settings.Enabled; } }

        public string TestConnection()
        {
            using (var conn = new MySqlConnection(BuildConnectionString(true)))
            {
                conn.Open();
                return "MySQL " + conn.ServerVersion + " @ " + _settings.Host + ":" + _settings.Port;
            }
        }

        public void EnsureDatabaseAndSchema()
        {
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
            using (var conn = new MySqlConnection(BuildConnectionString(true)))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO tag_values
(ts, plc_name, tag_name, address, data_type, value_text, quality, error_text)
VALUES (@ts, @plc, @tag, @address, @type, @value, @quality, @error)";
                    cmd.Parameters.AddWithValue("@ts", tag.Timestamp == default(DateTime) ? DateTime.Now : tag.Timestamp);
                    cmd.Parameters.AddWithValue("@plc", NormPlc(tag.PlcName));
                    cmd.Parameters.AddWithValue("@tag", tag.Name ?? "");
                    cmd.Parameters.AddWithValue("@address", tag.Address ?? "");
                    cmd.Parameters.AddWithValue("@type", tag.Type.ToString());
                    cmd.Parameters.AddWithValue("@value", tag.Value == null ? "" : Convert.ToString(tag.Value, CultureInfo.InvariantCulture));
                    cmd.Parameters.AddWithValue("@quality", tag.Ok ? "Good" : "Bad");
                    cmd.Parameters.AddWithValue("@error", tag.Error ?? "");
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public void InsertScenarioRun(ScenarioRule rule, string message)
        {
            if (!Enabled || rule == null) return;
            using (var conn = new MySqlConnection(BuildConnectionString(true)))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO scenario_runs
(ts, rule_name, trigger_plc, trigger_address, action_plc, action_address, action_value, message)
VALUES (@ts, @name, @tplc, @taddr, @aplc, @aaddr, @value, @message)";
                    cmd.Parameters.AddWithValue("@ts", DateTime.Now);
                    cmd.Parameters.AddWithValue("@name", rule.Name ?? "");
                    cmd.Parameters.AddWithValue("@tplc", NormPlc(rule.TriggerPlcName));
                    cmd.Parameters.AddWithValue("@taddr", rule.TriggerAddress ?? "");
                    cmd.Parameters.AddWithValue("@aplc", NormPlc(rule.ActionPlcName));
                    cmd.Parameters.AddWithValue("@aaddr", rule.ActionAddress ?? "");
                    cmd.Parameters.AddWithValue("@value", rule.ActionValue ?? "");
                    cmd.Parameters.AddWithValue("@message", message ?? "");
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public void InsertAudit(string level, string message)
        {
            if (!Enabled || string.IsNullOrWhiteSpace(message)) return;
            using (var conn = new MySqlConnection(BuildConnectionString(true)))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "INSERT INTO audit_logs (ts, level, message) VALUES (@ts, @level, @message)";
                    cmd.Parameters.AddWithValue("@ts", DateTime.Now);
                    cmd.Parameters.AddWithValue("@level", level ?? "Info");
                    cmd.Parameters.AddWithValue("@message", message);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public void InsertScenarioData(string ruleName, string dataKey, string dataValue)
        {
            if (!Enabled) return;
            using (var conn = new MySqlConnection(BuildConnectionString(true)))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "INSERT INTO scenario_data_logs (ts, rule_name, data_key, data_value) VALUES (@ts, @rule, @key, @value)";
                    cmd.Parameters.AddWithValue("@ts", DateTime.Now);
                    cmd.Parameters.AddWithValue("@rule", ruleName ?? "");
                    cmd.Parameters.AddWithValue("@key", dataKey ?? "");
                    cmd.Parameters.AddWithValue("@value", dataValue ?? "");
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public void SaveRecipe(string recipeName, IEnumerable<RecipeItem> items)
        {
            if (string.IsNullOrWhiteSpace(recipeName)) throw new InvalidOperationException("請輸入配方名稱");
            using (var conn = new MySqlConnection(BuildConnectionString(true)))
            {
                conn.Open();
                using (var tx = conn.BeginTransaction())
                {
                    using (var del = conn.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = "DELETE FROM recipe_items WHERE recipe_name=@name";
                        del.Parameters.AddWithValue("@name", recipeName.Trim());
                        del.ExecuteNonQuery();
                    }

                    int order = 0;
                    foreach (var item in items)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"INSERT INTO recipe_items
(recipe_name, plc_name, tag_name, address, data_type, value_text, string_words, sort_order)
VALUES (@recipe, @plc, @tag, @address, @type, @value, @words, @order)";
                            cmd.Parameters.AddWithValue("@recipe", recipeName.Trim());
                            cmd.Parameters.AddWithValue("@plc", NormPlc(item.PlcName));
                            cmd.Parameters.AddWithValue("@tag", item.TagName ?? "");
                            cmd.Parameters.AddWithValue("@address", item.Address ?? "");
                            cmd.Parameters.AddWithValue("@type", item.Type.ToString());
                            cmd.Parameters.AddWithValue("@value", item.Value ?? "");
                            cmd.Parameters.AddWithValue("@words", item.StringWords <= 0 ? 8 : item.StringWords);
                            cmd.Parameters.AddWithValue("@order", order++);
                            cmd.ExecuteNonQuery();
                        }
                    }
                    tx.Commit();
                }
            }
        }

        public List<RecipeItem> LoadRecipe(string recipeName)
        {
            var list = new List<RecipeItem>();
            if (string.IsNullOrWhiteSpace(recipeName)) throw new InvalidOperationException("請輸入配方名稱");
            using (var conn = new MySqlConnection(BuildConnectionString(true)))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT plc_name, tag_name, address, data_type, value_text, string_words
FROM recipe_items WHERE recipe_name=@name ORDER BY sort_order, id";
                    cmd.Parameters.AddWithValue("@name", recipeName.Trim());
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new RecipeItem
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
            }
            return list;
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
    }
}
