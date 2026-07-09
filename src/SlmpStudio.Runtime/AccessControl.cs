using System;
using System.Linq;
using System.Net;
using MitsubishiSlmp;

namespace SlmpStudio.Runtime
{
    internal enum RuntimePermission
    {
        View,
        AcknowledgeAlarm,
        WriteTag,
        ScenarioDebug,
        GatewayControl,
        Admin
    }

    internal sealed class RuntimeUser
    {
        public string UserName { get; set; }
        public string DisplayName { get; set; }
        public string Role { get; set; }
        public bool Authenticated { get; set; }

        public static RuntimeUser LocalAdmin()
        {
            return new RuntimeUser
            {
                UserName = "local",
                DisplayName = "Local Runtime",
                Role = "Admin",
                Authenticated = true
            };
        }

        public static RuntimeUser Anonymous()
        {
            return new RuntimeUser
            {
                UserName = "anonymous",
                DisplayName = "Anonymous",
                Role = "Viewer",
                Authenticated = false
            };
        }
    }

    internal sealed class AccessControl
    {
        private readonly SecuritySettings _settings;

        public AccessControl(SecuritySettings settings)
        {
            _settings = settings ?? new SecuritySettings();
        }

        public bool Enabled { get { return _settings.Enabled; } }

        public RuntimeUser Resolve(HttpListenerRequest request)
        {
            if (!_settings.Enabled) return RuntimeUser.LocalAdmin();
            string token = TokenFrom(request);
            if (string.IsNullOrWhiteSpace(token)) return RuntimeUser.Anonymous();

            var account = _settings.Users.FirstOrDefault(u =>
                u != null && u.Enabled
                && !string.IsNullOrWhiteSpace(u.ApiToken)
                && string.Equals(u.ApiToken.Trim(), token.Trim(), StringComparison.Ordinal));
            if (account == null) return RuntimeUser.Anonymous();

            return new RuntimeUser
            {
                UserName = string.IsNullOrWhiteSpace(account.UserName) ? "user" : account.UserName.Trim(),
                DisplayName = string.IsNullOrWhiteSpace(account.DisplayName) ? account.UserName : account.DisplayName.Trim(),
                Role = string.IsNullOrWhiteSpace(account.Role) ? "Viewer" : account.Role.Trim(),
                Authenticated = true
            };
        }

        public bool IsAllowed(RuntimeUser user, RuntimePermission permission)
        {
            if (!_settings.Enabled) return true;
            user = user ?? RuntimeUser.Anonymous();
            string role = (user.Role ?? "Viewer").Trim();
            if (role.Equals("Admin", StringComparison.OrdinalIgnoreCase)) return true;

            switch (permission)
            {
                case RuntimePermission.View:
                    return true;
                case RuntimePermission.AcknowledgeAlarm:
                    return IsAny(role, "Operator", "Engineer");
                case RuntimePermission.WriteTag:
                    return IsAny(role, "Operator", "Engineer");
                case RuntimePermission.ScenarioDebug:
                case RuntimePermission.GatewayControl:
                    return IsAny(role, "Engineer");
                default:
                    return false;
            }
        }

        private static bool IsAny(string role, params string[] roles)
        {
            foreach (var r in roles)
                if (role.Equals(r, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string TokenFrom(HttpListenerRequest request)
        {
            if (request == null) return "";
            string token = request.Headers["X-SLMP-Token"];
            if (!string.IsNullOrWhiteSpace(token)) return token;
            token = request.Headers["Authorization"];
            if (!string.IsNullOrWhiteSpace(token) && token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                return token.Substring("Bearer ".Length).Trim();
            token = request.QueryString["token"];
            return token ?? "";
        }
    }
}
