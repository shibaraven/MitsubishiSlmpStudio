using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using MitsubishiSlmp;

namespace SlmpStudio.Runtime
{
    internal sealed class DashboardServer : IDisposable
    {
        private readonly string _prefix;
        private readonly Func<Dictionary<string, object>> _stateProvider;
        private readonly AccessControl _access;
        private readonly Func<string, RuntimeUser, bool> _ackAlarm;
        private readonly Func<string, string, DataType, string, int, RuntimeUser, RuntimeWriteResult> _writeValue;
        private readonly Func<string, string, RuntimeUser, RuntimeScenarioDebugSession> _debugScenario;
        private readonly Func<string, string, RuntimeUser, RuntimeScenarioDebugSession> _simulateScenario;
        private readonly Func<string, RuntimeUser, RuntimeWriteResult> _restartGateway;
        private readonly Func<string[]> _listRecipes;
        private readonly Func<string, RuntimeUser, RuntimeRecipeApplyResult> _applyRecipe;
        private readonly Func<string, string, int, int, RuntimeHistoryResult> _queryHistory;
        private readonly Func<Dictionary<string, object>> _reportSummary;
        private readonly Func<Dictionary<string, object>> _systemInfo;
        private readonly Func<List<object>> _diagnostics;
        private readonly Func<List<object>> _maintenance;
        private readonly Func<List<object>> _deploymentCheck;
        private readonly Func<RuntimeUser, RuntimeBackupResult> _exportBackup;
        private readonly HttpListener _listener = new HttpListener();
        private Thread _thread;
        private volatile bool _running;

        public DashboardServer(
            string prefix,
            Func<Dictionary<string, object>> stateProvider,
            AccessControl access,
            Func<string, RuntimeUser, bool> ackAlarm,
            Func<string, string, DataType, string, int, RuntimeUser, RuntimeWriteResult> writeValue,
            Func<string, string, RuntimeUser, RuntimeScenarioDebugSession> debugScenario,
            Func<string, string, RuntimeUser, RuntimeScenarioDebugSession> simulateScenario,
            Func<string, RuntimeUser, RuntimeWriteResult> restartGateway,
            Func<string[]> listRecipes,
            Func<string, RuntimeUser, RuntimeRecipeApplyResult> applyRecipe,
            Func<string, string, int, int, RuntimeHistoryResult> queryHistory,
            Func<Dictionary<string, object>> reportSummary,
            Func<Dictionary<string, object>> systemInfo,
            Func<List<object>> diagnostics,
            Func<List<object>> maintenance,
            Func<List<object>> deploymentCheck,
            Func<RuntimeUser, RuntimeBackupResult> exportBackup)
        {
            _prefix = string.IsNullOrWhiteSpace(prefix) ? "http://localhost:5055/" : prefix;
            _stateProvider = stateProvider;
            _access = access;
            _ackAlarm = ackAlarm;
            _writeValue = writeValue;
            _debugScenario = debugScenario;
            _simulateScenario = simulateScenario;
            _restartGateway = restartGateway;
            _listRecipes = listRecipes;
            _applyRecipe = applyRecipe;
            _queryHistory = queryHistory;
            _reportSummary = reportSummary;
            _systemInfo = systemInfo;
            _diagnostics = diagnostics;
            _maintenance = maintenance;
            _deploymentCheck = deploymentCheck;
            _exportBackup = exportBackup;
        }

        public void Start()
        {
            if (_running) return;
            _listener.Prefixes.Add(_prefix);
            _listener.Start();
            _running = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        public void Dispose()
        {
            _running = false;
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            if (_thread != null && _thread.IsAlive)
            {
                try { _thread.Join(1000); } catch { }
            }
        }

        private void Loop()
        {
            while (_running)
            {
                try
                {
                    var context = _listener.GetContext();
                    ThreadPool.QueueUserWorkItem(delegate { Handle(context); });
                }
                catch
                {
                    if (_running) Thread.Sleep(200);
                }
            }
        }

        private void Handle(HttpListenerContext context)
        {
            try
            {
                AddCommonHeaders(context.Response);
                if (context.Request.HttpMethod == "OPTIONS")
                {
                    WriteText(context, 204, "text/plain", "");
                    return;
                }

                string path = (context.Request.Url.AbsolutePath ?? "/").TrimEnd('/');
                if (path.Length == 0) path = "/";

                if (path == "/")
                {
                    WriteText(context, 200, "text/html; charset=utf-8", Html());
                    return;
                }
                if (path.Equals("/health", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(context, 200, new Dictionary<string, object> { { "ok", true } });
                    return;
                }
                if (path.Equals("/api/state", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(context, 200, _stateProvider());
                    return;
                }
                if (path.Equals("/api/alarms/ack", StringComparison.OrdinalIgnoreCase))
                {
                    HandleAck(context);
                    return;
                }
                if (path.Equals("/api/write", StringComparison.OrdinalIgnoreCase))
                {
                    HandleWrite(context);
                    return;
                }
                if (path.Equals("/api/scenario/debug", StringComparison.OrdinalIgnoreCase))
                {
                    HandleScenarioDebug(context, false);
                    return;
                }
                if (path.Equals("/api/scenario/simulate", StringComparison.OrdinalIgnoreCase))
                {
                    HandleScenarioDebug(context, true);
                    return;
                }
                if (path.Equals("/api/gateways/restart", StringComparison.OrdinalIgnoreCase))
                {
                    HandleGatewayRestart(context);
                    return;
                }
                if (path.Equals("/api/recipes", StringComparison.OrdinalIgnoreCase))
                {
                    HandleRecipes(context);
                    return;
                }
                if (path.Equals("/api/recipes/apply", StringComparison.OrdinalIgnoreCase))
                {
                    HandleRecipeApply(context);
                    return;
                }
                if (path.Equals("/api/history", StringComparison.OrdinalIgnoreCase))
                {
                    HandleHistory(context);
                    return;
                }
                if (path.Equals("/api/report/summary", StringComparison.OrdinalIgnoreCase))
                {
                    RuntimeUser user;
                    if (!Authorize(context, RuntimePermission.View, out user)) return;
                    WriteJson(context, 200, _reportSummary == null ? new Dictionary<string, object>() : _reportSummary());
                    return;
                }
                if (path.Equals("/api/system", StringComparison.OrdinalIgnoreCase))
                {
                    RuntimeUser user;
                    if (!Authorize(context, RuntimePermission.View, out user)) return;
                    WriteJson(context, 200, _systemInfo == null ? new Dictionary<string, object>() : _systemInfo());
                    return;
                }
                if (path.Equals("/api/diagnostics", StringComparison.OrdinalIgnoreCase))
                {
                    RuntimeUser user;
                    if (!Authorize(context, RuntimePermission.View, out user)) return;
                    WriteJson(context, 200, new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "checks", _diagnostics == null ? new List<object>() : _diagnostics() }
                    });
                    return;
                }
                if (path.Equals("/api/maintenance", StringComparison.OrdinalIgnoreCase))
                {
                    RuntimeUser user;
                    if (!Authorize(context, RuntimePermission.View, out user)) return;
                    WriteJson(context, 200, new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "items", _maintenance == null ? new List<object>() : _maintenance() }
                    });
                    return;
                }
                if (path.Equals("/api/deployment/check", StringComparison.OrdinalIgnoreCase))
                {
                    RuntimeUser user;
                    if (!Authorize(context, RuntimePermission.View, out user)) return;
                    WriteJson(context, 200, new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "checks", _deploymentCheck == null ? new List<object>() : _deploymentCheck() }
                    });
                    return;
                }
                if (path.Equals("/api/backup/export", StringComparison.OrdinalIgnoreCase))
                {
                    HandleBackupExport(context);
                    return;
                }
                if (path.Equals("/api/docs", StringComparison.OrdinalIgnoreCase))
                {
                    RuntimeUser user;
                    if (!Authorize(context, RuntimePermission.View, out user)) return;
                    WriteJson(context, 200, ApiDocs());
                    return;
                }

                WriteJson(context, 404, new Dictionary<string, object> { { "ok", false }, { "message", "Not found" } });
            }
            catch (Exception ex)
            {
                try
                {
                    WriteJson(context, 500, new Dictionary<string, object> { { "ok", false }, { "message", ex.Message } });
                }
                catch { }
            }
        }

        private void HandleAck(HttpListenerContext context)
        {
            RuntimeUser user;
            if (!Authorize(context, RuntimePermission.AcknowledgeAlarm, out user)) return;
            var body = ReadJsonBody(context);
            string id = GetString(body, "id");
            if (string.IsNullOrWhiteSpace(id)) id = context.Request.QueryString["id"];
            bool ok = _ackAlarm != null && _ackAlarm(id, user);
            WriteJson(context, ok ? 200 : 404, new Dictionary<string, object>
            {
                { "ok", ok },
                { "message", ok ? "Acknowledged" : "Alarm not found" }
            });
        }

        private void HandleWrite(HttpListenerContext context)
        {
            RuntimeUser user;
            if (!Authorize(context, RuntimePermission.WriteTag, out user)) return;
            var body = ReadJsonBody(context);
            string plc = GetString(body, "plc");
            string address = GetString(body, "address");
            string typeText = GetString(body, "type");
            string value = GetString(body, "value");
            int words = GetInt(body, "stringWords", 8);

            DataType type;
            if (!Enum.TryParse(typeText, true, out type)) type = DataType.Bool;
            if (string.IsNullOrWhiteSpace(address))
            {
                WriteJson(context, 400, new Dictionary<string, object> { { "ok", false }, { "message", "Address is required" } });
                return;
            }

            RuntimeWriteResult result = _writeValue == null
                ? RuntimeWriteResult.Fail("Write API unavailable")
                : _writeValue(plc, address, type, value, words, user);
            WriteJson(context, result.Success ? 200 : 400, new Dictionary<string, object>
            {
                { "ok", result.Success },
                { "message", result.Message }
            });
        }

        private void HandleScenarioDebug(HttpListenerContext context, bool simulate)
        {
            RuntimeUser user;
            if (!Authorize(context, RuntimePermission.ScenarioDebug, out user)) return;
            var body = ReadJsonBody(context);
            string rule = GetString(body, "rule");
            string triggerValue = GetString(body, "triggerValue");
            var session = simulate
                ? (_simulateScenario == null ? null : _simulateScenario(rule, triggerValue, user))
                : (_debugScenario == null ? null : _debugScenario(rule, triggerValue, user));
            if (session == null)
            {
                WriteJson(context, 500, new Dictionary<string, object> { { "ok", false }, { "message", "Debugger unavailable" } });
                return;
            }
            WriteJson(context, 200, new Dictionary<string, object>
            {
                { "ok", session.Success },
                { "session", DebugSessionToJson(session) }
            });
        }

        private void HandleGatewayRestart(HttpListenerContext context)
        {
            RuntimeUser user;
            if (!Authorize(context, RuntimePermission.GatewayControl, out user)) return;
            var body = ReadJsonBody(context);
            string gateway = GetString(body, "gateway");
            RuntimeWriteResult result = _restartGateway == null
                ? RuntimeWriteResult.Fail("Gateway control unavailable")
                : _restartGateway(gateway, user);
            WriteJson(context, result.Success ? 200 : 400, new Dictionary<string, object>
            {
                { "ok", result.Success },
                { "message", result.Message }
            });
        }

        private void HandleRecipes(HttpListenerContext context)
        {
            RuntimeUser user;
            if (!Authorize(context, RuntimePermission.View, out user)) return;
            string[] names = _listRecipes == null ? new string[0] : _listRecipes();
            WriteJson(context, 200, new Dictionary<string, object>
            {
                { "ok", true },
                { "recipes", names }
            });
        }

        private void HandleRecipeApply(HttpListenerContext context)
        {
            RuntimeUser user;
            if (!Authorize(context, RuntimePermission.WriteTag, out user)) return;
            var body = ReadJsonBody(context);
            string name = GetString(body, "name");
            RuntimeRecipeApplyResult result = _applyRecipe == null
                ? new RuntimeRecipeApplyResult { RecipeName = name, Success = false, Message = "Recipe API unavailable" }
                : _applyRecipe(name, user);
            WriteJson(context, result.Success ? 200 : 400, RecipeResultToJson(result));
        }

        private void HandleHistory(HttpListenerContext context)
        {
            RuntimeUser user;
            if (!Authorize(context, RuntimePermission.View, out user)) return;
            string plc = context.Request.QueryString["plc"] ?? "";
            string target = context.Request.QueryString["target"] ?? "";
            int minutes = QueryInt(context, "minutes", 30);
            int limit = QueryInt(context, "limit", 240);
            RuntimeHistoryResult result = _queryHistory == null
                ? new RuntimeHistoryResult { PlcName = plc, Target = target, Minutes = minutes }
                : _queryHistory(plc, target, minutes, limit);
            WriteJson(context, 200, HistoryResultToJson(result));
        }

        private void HandleBackupExport(HttpListenerContext context)
        {
            RuntimeUser user;
            if (!Authorize(context, RuntimePermission.Admin, out user)) return;
            RuntimeBackupResult result = _exportBackup == null
                ? new RuntimeBackupResult { Success = false, Message = "Backup API unavailable" }
                : _exportBackup(user);
            WriteJson(context, result.Success ? 200 : 500, BackupResultToJson(result));
        }

        private bool Authorize(HttpListenerContext context, RuntimePermission permission, out RuntimeUser user)
        {
            user = _access == null ? RuntimeUser.LocalAdmin() : _access.Resolve(context.Request);
            if (_access == null || _access.IsAllowed(user, permission)) return true;
            WriteJson(context, 403, new Dictionary<string, object>
            {
                { "ok", false },
                { "message", "Permission denied: " + permission },
                { "role", user.Role ?? "Viewer" }
            });
            return false;
        }

        private static Dictionary<string, object> DebugSessionToJson(RuntimeScenarioDebugSession session)
        {
            var steps = new List<object>();
            foreach (var step in session.Steps)
            {
                steps.Add(new Dictionary<string, object>
                {
                    { "name", step.Name ?? "" },
                    { "ok", step.Ok },
                    { "message", step.Message ?? "" }
                });
            }
            return new Dictionary<string, object>
            {
                { "id", session.Id ?? "" },
                { "time", session.Time.ToString("yyyy-MM-dd HH:mm:ss.fff") },
                { "rule", session.RuleName ?? "" },
                { "mode", session.Mode ?? "" },
                { "success", session.Success },
                { "message", session.Message ?? "" },
                { "steps", steps }
            };
        }

        private static Dictionary<string, object> RecipeResultToJson(RuntimeRecipeApplyResult result)
        {
            result = result ?? new RuntimeRecipeApplyResult();
            var steps = new List<object>();
            foreach (var step in result.Steps)
            {
                steps.Add(new Dictionary<string, object>
                {
                    { "plc", step.PlcName ?? "" },
                    { "target", step.Target ?? "" },
                    { "type", step.Type ?? "" },
                    { "value", step.Value ?? "" },
                    { "success", step.Success },
                    { "message", step.Message ?? "" }
                });
            }
            return new Dictionary<string, object>
            {
                { "ok", result.Success },
                { "recipe", result.RecipeName ?? "" },
                { "message", result.Message ?? "" },
                { "steps", steps }
            };
        }

        private static Dictionary<string, object> HistoryResultToJson(RuntimeHistoryResult result)
        {
            result = result ?? new RuntimeHistoryResult();
            var points = new List<object>();
            foreach (var point in result.Points)
            {
                points.Add(new Dictionary<string, object>
                {
                    { "time", point.Time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) },
                    { "plc", point.PlcName ?? "" },
                    { "tag", point.TagName ?? "" },
                    { "address", point.Address ?? "" },
                    { "type", point.Type ?? "" },
                    { "value", point.Value ?? "" },
                    { "quality", point.Quality ?? "" }
                });
            }
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "plc", result.PlcName ?? "" },
                { "target", result.Target ?? "" },
                { "minutes", result.Minutes },
                { "points", points }
            };
        }

        private static Dictionary<string, object> BackupResultToJson(RuntimeBackupResult result)
        {
            result = result ?? new RuntimeBackupResult();
            return new Dictionary<string, object>
            {
                { "ok", result.Success },
                { "path", result.Path ?? "" },
                { "message", result.Message ?? "" },
                { "bytes", result.Bytes }
            };
        }

        private static Dictionary<string, object> ApiDocs()
        {
            var endpoints = new List<object>();
            AddEndpoint(endpoints, "GET", "/health", "Public", "Liveness check");
            AddEndpoint(endpoints, "GET", "/api/state", "Public", "Dashboard state snapshot");
            AddEndpoint(endpoints, "POST", "/api/alarms/ack", "AcknowledgeAlarm", "Acknowledge an active alarm by id");
            AddEndpoint(endpoints, "POST", "/api/write", "WriteTag", "Write a tag or direct SLMP address");
            AddEndpoint(endpoints, "POST", "/api/scenario/debug", "ScenarioDebug", "Validate one scenario with an optional trigger override");
            AddEndpoint(endpoints, "POST", "/api/scenario/simulate", "ScenarioDebug", "Run scenario simulation without PLC write");
            AddEndpoint(endpoints, "POST", "/api/gateways/restart", "GatewayControl", "Restart MQTT Sparkplug or OPC UA gateway");
            AddEndpoint(endpoints, "GET", "/api/recipes", "View", "List recipe names from MySQL");
            AddEndpoint(endpoints, "POST", "/api/recipes/apply", "WriteTag", "Apply a MySQL recipe to PLC tags");
            AddEndpoint(endpoints, "GET", "/api/history", "View", "Query tag trend history");
            AddEndpoint(endpoints, "GET", "/api/report/summary", "View", "Runtime report summary");
            AddEndpoint(endpoints, "GET", "/api/system", "View", "System and process information");
            AddEndpoint(endpoints, "GET", "/api/diagnostics", "View", "Health diagnostic checks");
            AddEndpoint(endpoints, "GET", "/api/maintenance", "View", "Maintenance queue");
            AddEndpoint(endpoints, "GET", "/api/deployment/check", "View", "Deployment readiness checklist");
            AddEndpoint(endpoints, "POST", "/api/backup/export", "Admin", "Export runtime backup JSON");
            AddEndpoint(endpoints, "GET", "/api/docs", "View", "This endpoint catalog");
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "authHeader", "X-SLMP-Token" },
                { "endpoints", endpoints }
            };
        }

        private static void AddEndpoint(List<object> endpoints, string method, string path, string permission, string description)
        {
            endpoints.Add(new Dictionary<string, object>
            {
                { "method", method },
                { "path", path },
                { "permission", permission },
                { "description", description }
            });
        }

        private Dictionary<string, object> ReadJsonBody(HttpListenerContext context)
        {
            if (!context.Request.HasEntityBody) return new Dictionary<string, object>();
            using (var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding ?? Encoding.UTF8))
            {
                string text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text)) return new Dictionary<string, object>();
                var obj = MiniJson.Parse(text) as Dictionary<string, object>;
                return obj ?? new Dictionary<string, object>();
            }
        }

        private static string GetString(Dictionary<string, object> body, string key)
        {
            object value;
            return body != null && body.TryGetValue(key, out value) && value != null ? value.ToString() : "";
        }

        private static int GetInt(Dictionary<string, object> body, string key, int def)
        {
            object value;
            if (body == null || !body.TryGetValue(key, out value) || value == null) return def;
            int i;
            if (int.TryParse(value.ToString(), out i)) return i;
            double d;
            return double.TryParse(value.ToString(), out d) ? (int)d : def;
        }

        private static int QueryInt(HttpListenerContext context, string key, int def)
        {
            int value;
            return int.TryParse(context.Request.QueryString[key] ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                ? value
                : def;
        }

        private static void AddCommonHeaders(HttpListenerResponse response)
        {
            response.Headers["Access-Control-Allow-Origin"] = "*";
            response.Headers["Access-Control-Allow-Headers"] = "content-type,x-slmp-token,authorization";
            response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
            response.Headers["Cache-Control"] = "no-store";
        }

        private static void WriteJson(HttpListenerContext context, int status, object payload)
        {
            WriteText(context, status, "application/json; charset=utf-8", MiniJson.Serialize(payload));
        }

        private static void WriteText(HttpListenerContext context, int status, string contentType, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
            context.Response.StatusCode = status;
            context.Response.ContentType = contentType;
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.OutputStream.Close();
        }

        private static string Html()
        {
            return @"<!doctype html>
<html lang='zh-Hant'>
<head>
<meta charset='utf-8'>
<meta name='viewport' content='width=device-width, initial-scale=1'>
<title>SLMP Runtime Dashboard</title>
<style>
:root {
  --bg: #f4f6f8;
  --surface: #ffffff;
  --surface-2: #eef3f5;
  --text: #17202a;
  --muted: #667085;
  --line: #d9e1e5;
  --accent: #0f766e;
  --accent-2: #175c8a;
  --good: #1f7a4d;
  --warn: #ad6b00;
  --bad: #b42318;
  --shadow: 0 10px 24px rgba(20, 34, 45, .08);
}
* { box-sizing: border-box; }
body {
  margin: 0;
  background: var(--bg);
  color: var(--text);
  font-family: 'Segoe UI', 'Noto Sans TC', Arial, sans-serif;
}
header {
  min-height: 76px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 18px 24px;
  background: var(--surface);
  border-bottom: 1px solid var(--line);
}
h1 { margin: 0; font-size: 22px; font-weight: 700; letter-spacing: 0; }
.subtitle { color: var(--muted); margin-top: 4px; font-size: 13px; }
.toolbar { display: flex; gap: 10px; align-items: center; flex-wrap: wrap; justify-content: flex-end; }
.pill { border: 1px solid var(--line); background: var(--surface-2); border-radius: 999px; padding: 7px 11px; font-size: 13px; color: var(--muted); }
.token-input { width: 170px; border-radius: 999px; background: #fbfcfd; }
.layout { padding: 18px 24px 28px; display: grid; grid-template-columns: 1.15fr .85fr; gap: 16px; }
.panel {
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: 8px;
  box-shadow: var(--shadow);
  overflow: hidden;
}
.panel h2 { margin: 0; padding: 13px 14px; font-size: 15px; border-bottom: 1px solid var(--line); }
.metrics { display: grid; grid-template-columns: repeat(5, 1fr); gap: 12px; grid-column: 1 / -1; }
.metric { padding: 14px; background: var(--surface); border: 1px solid var(--line); border-radius: 8px; box-shadow: var(--shadow); }
.metric label { display: block; color: var(--muted); font-size: 12px; margin-bottom: 8px; }
.metric strong { font-size: 25px; line-height: 1; }
.metric.good strong { color: var(--good); }
.metric.warn strong { color: var(--warn); }
.metric.bad strong { color: var(--bad); }
table { width: 100%; border-collapse: collapse; }
th, td { text-align: left; padding: 10px 12px; border-bottom: 1px solid var(--line); font-size: 13px; vertical-align: middle; }
th { color: var(--muted); font-weight: 600; background: #f8fafb; }
tbody tr:hover { background: #f6fbfb; }
.status-dot { display: inline-block; width: 9px; height: 9px; border-radius: 50%; margin-right: 8px; background: var(--muted); }
.status-dot.on { background: var(--good); }
.status-dot.off { background: var(--bad); }
.value { font-family: Consolas, 'Cascadia Mono', monospace; font-weight: 600; }
.quality-good { color: var(--good); }
.quality-bad { color: var(--bad); }
.severity-Critical { color: var(--bad); font-weight: 700; }
.severity-Warning { color: var(--warn); font-weight: 700; }
.severity-Info { color: var(--accent-2); font-weight: 700; }
.stack { display: grid; gap: 16px; }
.scroll { max-height: 420px; overflow: auto; }
.alarm-list { display: grid; gap: 10px; padding: 12px; }
.alarm {
  border: 1px solid var(--line);
  border-left: 4px solid var(--warn);
  border-radius: 8px;
  padding: 11px 12px;
  display: grid;
  gap: 6px;
}
.alarm.Critical { border-left-color: var(--bad); }
.alarm.Info { border-left-color: var(--accent-2); }
.alarm-head { display: flex; justify-content: space-between; gap: 10px; align-items: center; }
.alarm-title { font-weight: 700; }
.alarm-meta { color: var(--muted); font-size: 12px; display: flex; gap: 10px; flex-wrap: wrap; }
button {
  height: 32px;
  padding: 0 12px;
  border: 1px solid var(--line);
  border-radius: 7px;
  background: var(--surface);
  color: var(--text);
  cursor: pointer;
  font-weight: 600;
}
button.primary { background: var(--accent); color: #fff; border-color: var(--accent); }
button:hover { filter: brightness(.98); }
.write-panel button { width: 100%; padding: 0; }
.write-panel {
  padding: 12px;
  display: grid;
  grid-template-columns: minmax(82px, 1fr) minmax(118px, 1.25fr) 92px minmax(88px, 1fr) 68px;
  gap: 10px;
}
.debug-panel {
  padding: 12px;
  display: grid;
  grid-template-columns: minmax(140px, 1fr) minmax(88px, 1fr) 72px 88px;
  gap: 10px;
}
.recipe-panel {
  padding: 12px;
  display: grid;
  grid-template-columns: minmax(150px, 1fr) 96px;
  gap: 10px;
}
.history-panel {
  padding: 12px;
  display: grid;
  grid-template-columns: minmax(82px, 1fr) minmax(120px, 1.4fr) 86px 78px;
  gap: 10px;
}
.summary-grid {
  padding: 12px;
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 10px;
}
.summary-item { border: 1px solid var(--line); border-radius: 8px; padding: 10px; background: #fbfcfd; }
.summary-item label { display: block; color: var(--muted); font-size: 11px; margin-bottom: 6px; }
.summary-item strong { font-size: 18px; word-break: break-word; }
.mini-chart { height: 140px; padding: 10px 12px; border-top: 1px solid var(--line); background: #fbfcfd; }
.mini-chart svg { width: 100%; height: 120px; display: block; }
.escalated { color: var(--bad); font-weight: 700; }
.pending { color: var(--warn); font-weight: 700; }
.gateway-actions { padding: 12px; display: grid; grid-template-columns: 1fr auto; gap: 10px; align-items: center; }
.step-ok { color: var(--good); font-weight: 700; }
.step-fail { color: var(--bad); font-weight: 700; }
.status-Good { color: var(--good); font-weight: 700; }
.status-Warning, .severity-Warning { color: var(--warn); font-weight: 700; }
.status-Bad, .severity-Critical { color: var(--bad); font-weight: 700; }
.status-Info, .severity-Info { color: var(--accent-2); font-weight: 700; }
.path-text { font-family: Consolas, 'Cascadia Mono', monospace; word-break: break-all; color: var(--muted); }
input, select {
  height: 32px;
  border: 1px solid var(--line);
  border-radius: 7px;
  padding: 0 10px;
  background: #fff;
  min-width: 0;
  width: 100%;
}
.empty { padding: 18px; color: var(--muted); }
@media (max-width: 980px) {
  .layout { grid-template-columns: 1fr; padding: 14px; }
  .metrics { grid-template-columns: repeat(2, 1fr); }
  header { align-items: flex-start; flex-direction: column; }
  .write-panel { grid-template-columns: 1fr 1fr; }
  .history-panel, .debug-panel { grid-template-columns: 1fr 1fr; }
}
</style>
</head>
<body>
<header>
  <div>
    <h1>SLMP Runtime Dashboard</h1>
    <div class='subtitle' id='projectLine'>Loading runtime state</div>
  </div>
  <div class='toolbar'>
    <span class='pill' id='modePill'>Mode</span>
    <span class='pill' id='timePill'>--</span>
    <input id='apiToken' class='token-input' placeholder='API token'>
  </div>
</header>
<main class='layout'>
  <section class='metrics'>
    <div class='metric good'><label>Connected PLC</label><strong id='mConnected'>0</strong></div>
    <div class='metric'><label>Tags</label><strong id='mTags'>0</strong></div>
    <div class='metric bad'><label>Active Alarms</label><strong id='mAlarms'>0</strong></div>
    <div class='metric warn'><label>Scenario Runs</label><strong id='mRuns'>0</strong></div>
    <div class='metric'><label>Store Queue</label><strong id='mStore'>0</strong></div>
  </section>
  <section class='panel'>
    <h2>PLC Fleet</h2>
    <div class='scroll'><table><thead><tr><th>PLC</th><th>Endpoint</th><th>Status</th><th>Tags</th><th>Last Update</th></tr></thead><tbody id='plcRows'></tbody></table></div>
  </section>
  <section class='panel'>
    <h2>Alarm Center</h2>
    <div id='alarmList' class='alarm-list'></div>
  </section>
  <section class='panel'>
    <h2>Live Tags</h2>
    <div class='scroll'><table><thead><tr><th>PLC</th><th>Tag</th><th>Address</th><th>Type</th><th>Value</th><th>Quality</th></tr></thead><tbody id='tagRows'></tbody></table></div>
  </section>
  <section class='stack'>
    <section class='panel'>
      <h2>Manual Write</h2>
      <div class='write-panel'>
        <input id='wPlc' placeholder='PLC'>
        <input id='wAddress' placeholder='Tag or address'>
        <select id='wType'><option>Bool</option><option>Int16</option><option>UInt16</option><option>Int32</option><option>Real</option><option>Str</option></select>
        <input id='wValue' placeholder='Value'>
        <button class='primary' onclick='writeValue()'>Write</button>
      </div>
    </section>
    <section class='panel'>
      <h2>Scenario Debugger</h2>
      <div class='debug-panel'>
        <select id='dbgRule'></select>
        <input id='dbgValue' placeholder='Trigger value'>
        <button onclick='debugScenario(false)'>Debug</button>
        <button class='primary' onclick='debugScenario(true)'>Simulate</button>
      </div>
      <div class='scroll'><table><thead><tr><th>Time</th><th>Rule</th><th>Mode</th><th>Result</th></tr></thead><tbody id='debugRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Recipe Apply</h2>
      <div class='recipe-panel'>
        <select id='recipeName'></select>
        <button class='primary' onclick='applyRecipe()'>Apply</button>
      </div>
      <div class='scroll'><table><thead><tr><th>PLC</th><th>Target</th><th>Value</th><th>Result</th></tr></thead><tbody id='recipeRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Trend History</h2>
      <div class='history-panel'>
        <input id='histPlc' placeholder='PLC'>
        <input id='histTarget' placeholder='Tag or address'>
        <input id='histMinutes' placeholder='Minutes' value='30'>
        <button onclick='loadHistory()'>Load</button>
      </div>
      <div id='historyChart' class='mini-chart'></div>
      <div class='scroll'><table><thead><tr><th>Time</th><th>PLC</th><th>Tag</th><th>Value</th><th>Quality</th></tr></thead><tbody id='historyRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Alarm Escalation</h2>
      <div class='scroll'><table><thead><tr><th>Rule</th><th>Severity</th><th>Age</th><th>Level</th></tr></thead><tbody id='escalationRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Report Summary</h2>
      <div id='reportSummary' class='summary-grid'></div>
    </section>
    <section class='panel'>
      <h2>Health Diagnostics</h2>
      <div class='scroll'><table><thead><tr><th>Check</th><th>Status</th><th>Message</th></tr></thead><tbody id='diagnosticRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Maintenance Queue</h2>
      <div class='scroll'><table><thead><tr><th>Item</th><th>Severity</th><th>Source</th></tr></thead><tbody id='maintenanceRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Deployment Check</h2>
      <div class='scroll'><table><thead><tr><th>Check</th><th>Status</th><th>Detail</th></tr></thead><tbody id='deploymentRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>System Info</h2>
      <div id='systemInfo' class='summary-grid'></div>
    </section>
    <section class='panel'>
      <h2>Backup Export</h2>
      <div class='gateway-actions'>
        <div>
          <strong id='backupTime'>No backup</strong>
          <div id='backupPath' class='path-text'></div>
        </div>
        <button class='primary' onclick='exportBackup()'>Export</button>
      </div>
    </section>
    <section class='panel'>
      <h2>API Docs</h2>
      <div class='scroll'><table><thead><tr><th>Method</th><th>Endpoint</th><th>Permission</th></tr></thead><tbody id='apiRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Gateway Status</h2>
      <div class='scroll'><table><thead><tr><th>Gateway</th><th>Endpoint</th><th>Status</th><th>Pub / Cmd</th><th>Action</th></tr></thead><tbody id='gatewayRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Store Forward</h2>
      <div class='scroll'><table><thead><tr><th>Channel</th><th>Pending</th><th>Status</th></tr></thead><tbody id='storeRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Scenario Runs</h2>
      <div class='scroll'><table><thead><tr><th>Time</th><th>Rule</th><th>Action</th></tr></thead><tbody id='runRows'></tbody></table></div>
    </section>
    <section class='panel'>
      <h2>Audit Log</h2>
      <div class='scroll'><table><thead><tr><th>Time</th><th>Level</th><th>Message</th></tr></thead><tbody id='auditRows'></tbody></table></div>
    </section>
  </section>
</main>
<script>
const h = s => String(s ?? '').replace(/[&<>'""]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;',""'"":'&#39;','""':'&quot;'}[c]));
let recipesLoaded = false;
let docsLoaded = false;

async function loadState() {
  const res = await fetch('/api/state', { cache: 'no-store' });
  const s = await res.json();
  document.getElementById('projectLine').textContent = `${s.projectName} · ${s.time}`;
  document.getElementById('modePill').textContent = s.mode;
  document.getElementById('timePill').textContent = s.time;
  const connected = s.plcs.filter(p => p.connected).length;
  document.getElementById('mConnected').textContent = `${connected}/${s.plcs.length}`;
  document.getElementById('mTags').textContent = s.tags.length;
  document.getElementById('mAlarms').textContent = s.activeAlarms.length;
  document.getElementById('mRuns').textContent = s.scenarioRuns.length;
  const storePending = (s.storeForward?.dbPending || 0) + (s.storeForward?.mqttPending || 0);
  document.getElementById('mStore').textContent = storePending;
  renderPlcs(s.plcs);
  renderTags(s.tags);
  renderAlarms(s.activeAlarms);
  renderRules(s.scenarioRules);
  renderGateways(s.gateways);
  renderStoreForward(s.storeForward);
  renderEscalations(s.alarmEscalations || []);
  renderReport(s.reportSummary || {});
  renderDiagnostics(s.diagnostics || []);
  renderMaintenance(s.maintenance || []);
  renderDeployment(s.deployment || []);
  renderSystemInfo(s.systemInfo || {});
  renderBackup(s.lastBackup || {});
  renderDebug(s.scenarioDebug);
  renderRuns(s.scenarioRuns);
  renderAudit(s.audit);
  if (!recipesLoaded) await loadRecipes();
  if (!docsLoaded) await loadDocs();
}

function renderPlcs(plcs) {
  document.getElementById('plcRows').innerHTML = plcs.map(p => `
    <tr>
      <td><span class='status-dot ${p.connected ? 'on' : 'off'}'></span>${h(p.name)}</td>
      <td>${h(p.ip)}:${h(p.port)}</td>
      <td>${h(p.message)}</td>
      <td>${h(p.tagCount)}</td>
      <td>${h(p.lastUpdate || p.lastChange)}</td>
    </tr>`).join('') || `<tr><td colspan='5' class='empty'>No PLC configured</td></tr>`;
}

function renderTags(tags) {
  document.getElementById('tagRows').innerHTML = tags.map(t => `
    <tr>
      <td>${h(t.plc)}</td>
      <td>${h(t.name)}</td>
      <td>${h(t.address)}</td>
      <td>${h(t.type)}</td>
      <td class='value'>${h(t.ok ? t.value : t.error)}</td>
      <td class='${t.ok ? 'quality-good' : 'quality-bad'}'>${t.ok ? 'Good' : 'Bad'}</td>
    </tr>`).join('') || `<tr><td colspan='6' class='empty'>No tags</td></tr>`;
}

function renderAlarms(alarms) {
  const target = document.getElementById('alarmList');
  if (!alarms.length) {
    target.innerHTML = `<div class='empty'>No active alarms</div>`;
    return;
  }
  target.innerHTML = alarms.map(a => `
    <article class='alarm ${h(a.severity)}'>
      <div class='alarm-head'>
        <div><span class='severity-${h(a.severity)}'>${h(a.severity)}</span> <span class='alarm-title'>${h(a.rule)}</span></div>
        <button onclick='ackAlarm(""${h(a.id)}"")'>Ack</button>
      </div>
      <div>${h(a.message)}</div>
      <div class='alarm-meta'><span>${h(a.plc)}.${h(a.tag || a.address)}</span><span>${h(a.value)}</span><span>${h(a.raisedAt)}</span></div>
    </article>`).join('');
}

function renderRules(rules) {
  const select = document.getElementById('dbgRule');
  const current = select.value;
  select.innerHTML = (rules || []).map(r => `<option value='${h(r.name)}'>${h(r.name)} · ${h(r.trigger)} -> ${h(r.action)}</option>`).join('');
  if ([...select.options].some(o => o.value === current)) select.value = current;
}

function renderGateways(gateways) {
  document.getElementById('gatewayRows').innerHTML = (gateways || []).map(g => `
    <tr>
      <td><span class='status-dot ${g.running ? 'on' : 'off'}'></span>${h(g.name)}</td>
      <td>${h(g.endpoint)}</td>
      <td>${h(g.message || g.lastError)}</td>
      <td>${h(g.publishCount)} / ${h(g.commandCount || 0)}</td>
      <td>${g.name.includes('MQTT') ? `<button onclick='restartGateway(""mqtt"")'>Restart</button>` : (g.name.includes('OPC') ? `<button onclick='restartGateway(""opcua"")'>Restart</button>` : '')}</td>
    </tr>`).join('') || `<tr><td colspan='5' class='empty'>No gateways configured</td></tr>`;
}

function renderStoreForward(sf) {
  if (!sf || !sf.enabled) {
    document.getElementById('storeRows').innerHTML = `<tr><td colspan='3' class='empty'>Store-forward disabled</td></tr>`;
    return;
  }
  document.getElementById('storeRows').innerHTML = `
    <tr><td>Database</td><td class='value'>${h(sf.dbPending || 0)}</td><td>${h(sf.lastError || sf.path || 'Ready')}</td></tr>
    <tr><td>MQTT</td><td class='value'>${h(sf.mqttPending || 0)}</td><td>${h(sf.lastError || sf.path || 'Ready')}</td></tr>`;
}

function renderEscalations(rows) {
  document.getElementById('escalationRows').innerHTML = rows.map(a => `
    <tr>
      <td>${h(a.rule)}<div class='alarm-meta'>${h(a.plc)} · ${h(a.message)}</div></td>
      <td class='severity-${h(a.severity)}'>${h(a.severity)}</td>
      <td>${h(a.ageSeconds)}s</td>
      <td class='${a.level === 'Escalated' ? 'escalated' : 'pending'}'>${h(a.level)}</td>
    </tr>`).join('') || `<tr><td colspan='4' class='empty'>No active escalation</td></tr>`;
}

function renderReport(r) {
  const items = [
    ['PLC', `${r.plcConnected || 0}/${r.plcTotal || 0}`],
    ['Tag Good', `${r.tagGood || 0}/${r.tagTotal || 0}`],
    ['Tag Bad', r.tagBad || 0],
    ['Active Alarm', r.activeAlarms || 0],
    ['Critical', r.criticalAlarms || 0],
    ['Scenario / h', r.scenarioRunsLastHour || 0],
    ['DB Queue', r.dbQueue || 0],
    ['MQTT Queue', r.mqttQueue || 0],
    ['Warning', r.warningAlarms || 0]
  ];
  document.getElementById('reportSummary').innerHTML = items.map(x => `
    <div class='summary-item'><label>${h(x[0])}</label><strong>${h(x[1])}</strong></div>`).join('');
}

function renderDiagnostics(rows) {
  document.getElementById('diagnosticRows').innerHTML = (rows || []).map(r => `
    <tr>
      <td>${h(r.name)}<div class='alarm-meta'>${h(r.detail)}</div></td>
      <td class='status-${h(r.status)}'>${h(r.status)}</td>
      <td>${h(r.message)}</td>
    </tr>`).join('') || `<tr><td colspan='3' class='empty'>No diagnostics</td></tr>`;
}

function renderMaintenance(rows) {
  document.getElementById('maintenanceRows').innerHTML = (rows || []).map(r => `
    <tr>
      <td>${h(r.name)}<div class='alarm-meta'>${h(r.message)} · ${h(r.dueAt)}</div></td>
      <td class='severity-${h(r.severity)}'>${h(r.severity)}</td>
      <td>${h(r.source)}</td>
    </tr>`).join('') || `<tr><td colspan='3' class='empty'>No maintenance items</td></tr>`;
}

function renderDeployment(rows) {
  document.getElementById('deploymentRows').innerHTML = (rows || []).map(r => `
    <tr>
      <td>${h(r.name)}<div class='alarm-meta'>${h(r.message)}</div></td>
      <td class='status-${h(r.status)}'>${h(r.status)}</td>
      <td>${h(r.detail)}</td>
    </tr>`).join('') || `<tr><td colspan='3' class='empty'>No deployment checks</td></tr>`;
}

function renderSystemInfo(info) {
  const items = [
    ['Machine', info.machineName || ''],
    ['Process', `${info.processName || ''} #${info.processId || 0}`],
    ['Uptime', `${info.uptimeSeconds || 0}s`],
    ['Mode', info.mode || ''],
    ['CLR', info.clrVersion || ''],
    ['Memory', `${Math.round((info.privateMemoryBytes || 0) / 1024 / 1024)} MB`],
    ['Web', info.webPrefix || ''],
    ['Project', info.projectPath || ''],
    ['Base', info.baseDirectory || '']
  ];
  document.getElementById('systemInfo').innerHTML = items.map(x => `
    <div class='summary-item'><label>${h(x[0])}</label><strong>${h(x[1])}</strong></div>`).join('');
}

function renderBackup(backup) {
  document.getElementById('backupTime').textContent = backup.at ? `Last backup ${backup.at}` : 'No backup';
  document.getElementById('backupPath').textContent = backup.path || 'runtime-data\\backups';
}

function renderDebug(rows) {
  document.getElementById('debugRows').innerHTML = (rows || []).map(d => `
    <tr>
      <td>${h(d.time)}</td>
      <td>${h(d.rule)}</td>
      <td>${h(d.mode)}</td>
      <td class='${d.success ? 'step-ok' : 'step-fail'}'>${h(d.message)}</td>
    </tr>`).join('') || `<tr><td colspan='4' class='empty'>No debugger sessions</td></tr>`;
}

function renderRuns(runs) {
  document.getElementById('runRows').innerHTML = runs.map(r => `
    <tr><td>${h(r.time)}</td><td>${h(r.rule)}</td><td>${h(r.message)}</td></tr>`).join('') ||
    `<tr><td colspan='3' class='empty'>No scenario runs</td></tr>`;
}

function renderAudit(rows) {
  document.getElementById('auditRows').innerHTML = rows.map(r => `
    <tr><td>${h(r.time)}</td><td>${h(r.level)}</td><td>${h(r.message)}</td></tr>`).join('') ||
    `<tr><td colspan='3' class='empty'>No audit entries</td></tr>`;
}

async function ackAlarm(id) {
  await fetch('/api/alarms/ack', { method: 'POST', headers: authHeaders(), body: JSON.stringify({ id }) });
  await loadState();
}

async function writeValue() {
  const payload = {
    plc: document.getElementById('wPlc').value,
    address: document.getElementById('wAddress').value,
    type: document.getElementById('wType').value,
    value: document.getElementById('wValue').value,
    stringWords: 8
  };
  const res = await fetch('/api/write', { method: 'POST', headers: authHeaders(), body: JSON.stringify(payload) });
  const out = await res.json();
  if (!out.ok) alert(out.message);
  await loadState();
}

async function debugScenario(simulate) {
  const payload = { rule: document.getElementById('dbgRule').value, triggerValue: document.getElementById('dbgValue').value };
  const res = await fetch(simulate ? '/api/scenario/simulate' : '/api/scenario/debug', { method: 'POST', headers: authHeaders(), body: JSON.stringify(payload) });
  const out = await res.json();
  if (!res.ok && out.message) alert(out.message);
  await loadState();
}

async function restartGateway(gateway) {
  const res = await fetch('/api/gateways/restart', { method: 'POST', headers: authHeaders(), body: JSON.stringify({ gateway }) });
  const out = await res.json();
  if (!out.ok) alert(out.message);
  await loadState();
}

async function loadRecipes() {
  try {
    const res = await fetch('/api/recipes', { cache: 'no-store' });
    const out = await res.json();
    const select = document.getElementById('recipeName');
    select.innerHTML = (out.recipes || []).map(name => `<option value='${h(name)}'>${h(name)}</option>`).join('');
    if (!select.innerHTML) select.innerHTML = `<option value=''>No recipe</option>`;
    recipesLoaded = true;
  } catch {
    document.getElementById('recipeName').innerHTML = `<option value=''>Recipe unavailable</option>`;
  }
}

async function applyRecipe() {
  const name = document.getElementById('recipeName').value;
  const res = await fetch('/api/recipes/apply', { method: 'POST', headers: authHeaders(), body: JSON.stringify({ name }) });
  const out = await res.json();
  renderRecipeResult(out.steps || []);
  if (!out.ok) alert(out.message || 'Recipe failed');
  await loadState();
}

function renderRecipeResult(steps) {
  document.getElementById('recipeRows').innerHTML = steps.map(s => `
    <tr>
      <td>${h(s.plc)}</td>
      <td>${h(s.target)}</td>
      <td class='value'>${h(s.value)}</td>
      <td class='${s.success ? 'step-ok' : 'step-fail'}'>${h(s.message)}</td>
    </tr>`).join('') || `<tr><td colspan='4' class='empty'>No recipe result</td></tr>`;
}

async function exportBackup() {
  const res = await fetch('/api/backup/export', { method: 'POST', headers: authHeaders(), body: '{}' });
  const out = await res.json();
  if (!out.ok) {
    alert(out.message || 'Backup failed');
    return;
  }
  document.getElementById('backupTime').textContent = `Exported ${out.bytes || 0} bytes`;
  document.getElementById('backupPath').textContent = out.path || '';
  await loadState();
}

async function loadDocs() {
  try {
    const res = await fetch('/api/docs', { cache: 'no-store' });
    const out = await res.json();
    renderApiDocs(out.endpoints || []);
    docsLoaded = true;
  } catch {
    document.getElementById('apiRows').innerHTML = `<tr><td colspan='3' class='empty'>API docs unavailable</td></tr>`;
  }
}

function renderApiDocs(rows) {
  document.getElementById('apiRows').innerHTML = (rows || []).map(r => `
    <tr>
      <td class='value'>${h(r.method)}</td>
      <td>${h(r.path)}<div class='alarm-meta'>${h(r.description)}</div></td>
      <td>${h(r.permission)}</td>
    </tr>`).join('') || `<tr><td colspan='3' class='empty'>No API docs</td></tr>`;
}

async function loadHistory() {
  const plc = encodeURIComponent(document.getElementById('histPlc').value.trim());
  const target = encodeURIComponent(document.getElementById('histTarget').value.trim());
  const minutes = encodeURIComponent(document.getElementById('histMinutes').value.trim() || '30');
  const res = await fetch(`/api/history?plc=${plc}&target=${target}&minutes=${minutes}&limit=240`, { cache: 'no-store' });
  const out = await res.json();
  renderHistory(out.points || []);
}

function renderHistory(points) {
  document.getElementById('historyRows').innerHTML = points.slice(-80).reverse().map(p => `
    <tr>
      <td>${h(p.time)}</td>
      <td>${h(p.plc)}</td>
      <td>${h(p.tag || p.address)}</td>
      <td class='value'>${h(p.value)}</td>
      <td>${h(p.quality)}</td>
    </tr>`).join('') || `<tr><td colspan='5' class='empty'>No history points</td></tr>`;
  renderHistoryChart(points);
}

function renderHistoryChart(points) {
  const nums = points.map(p => Number(p.value)).filter(n => Number.isFinite(n));
  if (nums.length < 2) {
    document.getElementById('historyChart').innerHTML = `<div class='empty'>No numeric trend</div>`;
    return;
  }
  const min = Math.min(...nums);
  const max = Math.max(...nums);
  const span = Math.max(0.000001, max - min);
  const d = nums.map((n, i) => {
    const x = nums.length === 1 ? 0 : (i / (nums.length - 1)) * 100;
    const y = 110 - ((n - min) / span) * 100;
    return `${i === 0 ? 'M' : 'L'}${x.toFixed(2)},${y.toFixed(2)}`;
  }).join(' ');
  document.getElementById('historyChart').innerHTML = `<svg viewBox='0 0 100 120' preserveAspectRatio='none'><path d='${d}' fill='none' stroke='#0f766e' stroke-width='2'/></svg>`;
}

function authHeaders() {
  const token = document.getElementById('apiToken').value.trim();
  const headers = {'content-type':'application/json'};
  if (token) headers['X-SLMP-Token'] = token;
  return headers;
}

loadState();
setInterval(loadState, 1000);
</script>
</body>
</html>";
        }
    }
}
