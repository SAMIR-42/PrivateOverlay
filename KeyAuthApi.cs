using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;
using System.Linq;

namespace Windows.Storage.Service
{
    // Minimal KeyAuth API wrapper matching the example usage in the project.
    // This implementation performs simple HTTP requests to KeyAuth endpoints and
    // parses common response fields used by the example code. It is intentionally
    // small and only implements the features needed for startup license checking.
    public class api
    {
        private readonly string name;
        private readonly string ownerid;
        private readonly string secret;
        private readonly string version;
        private readonly HttpClient _http = new HttpClient();
        private readonly string baseUrl = "https://keyauth.win/api/1.1/";
        // HWID sent to KeyAuth server (hashed). Implemented to enable server-side HWID binding
        // and Force HWID enforcement. To revert: remove the _hwid field and the payload["hwid"]
        // entries in init/license/check methods.
        private readonly string _hwid;

        public Response response { get; private set; } = new Response();
        public AppData? app_data { get; private set; }
        public UserData? user_data { get; private set; }
        public string? sessionid { get; private set; }
        // Expose a safe boolean and prefix accessor for diagnostics without revealing full HWID
        public bool HasHwid => !string.IsNullOrEmpty(_hwid);
        public string GetHwidPrefix(int count)
        {
            if (string.IsNullOrEmpty(_hwid)) return string.Empty;
            int take = Math.Min(count, _hwid.Length);
            return _hwid.Substring(0, take);
        }

        public api(string name, string ownerid, string secret, string version)
        {
            this.name = name;
            this.ownerid = ownerid;
            this.secret = secret;
            this.version = version;
            // compute HWID once and reuse for all requests
            _hwid = ComputeHwid();
        }

        // Compute a stable, hashed HWID to send to KeyAuth server.
        // New behavior: use ONLY MachineGuid (RegistryView.Registry64) and return
        // lowercase SHA256("ByPass|" + MachineGuid). If MachineGuid is missing, return empty string.
        // This avoids unstable HWID sources (MAC, volume serial, machine name) that can change.
        // NOTE: do not expose the full HWID; helper methods provide prefixes only.
        public const bool DebugMode = false;

        private static string ComputeHwid()
        {
            try
            {
                string machineGuid = string.Empty;
                try
                {
                    using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                        .OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                    if (key != null)
                        machineGuid = key.GetValue("MachineGuid")?.ToString() ?? string.Empty;
                }
                catch { /* ignore */ }

                if (string.IsNullOrEmpty(machineGuid))
                    return string.Empty;

                string input = "ByPass|" + machineGuid;
                using var sha = SHA256.Create();
                var bytes = Encoding.UTF8.GetBytes(input);
                var hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
            catch
            {
                return string.Empty;
            }
        }

        // Removed volume serial and native calls — HWID now relies solely on MachineGuid (RegistryView.Registry64).


        // init: initialize application (server reachability / basic handshake)
        public void init()
        {
            var payload = new Dictionary<string, string>
            {
                { "type", "init" },
                { "name", name },
                { "ownerid", ownerid },
                { "secret", secret },
                { "version", version }
            };
            // include HWID so server can bind this device to a license if configured
            if (!string.IsNullOrEmpty(_hwid))
            {
                payload["hwid"] = _hwid;
            }

            var doc = SendRequest(payload).GetAwaiter().GetResult();
            ParseCommon(doc);
            try { Log($"init: success={response.success} message={response.message}"); } catch { }
        }

        // license: attempt to login using license key
        public void license(string key)
        {
            var payload = new Dictionary<string, string>
            {
                { "type", "license" },
                { "name", name },
                { "ownerid", ownerid },
                { "secret", secret },
                { "version", version },
                { "key", key }
            };

            // include session id returned by init() if available
            if (!string.IsNullOrEmpty(sessionid))
            {
                payload["sessionid"] = sessionid!;
            }
            // include HWID so server can bind or verify this device (always send value)
            payload["hwid"] = _hwid ?? string.Empty;

            var doc = SendRequest(payload).GetAwaiter().GetResult();
            ParseCommon(doc);

            try
            {
                // Log license attempts (do not include full key raw)
                string safeKey = key?.Length > 6 ? key.Substring(key.Length - 6) : key;
                string hwidShort = GetHwidPrefix(8);
                Log($"license_attempt: keySuffix={safeKey} hwid={hwidShort} success={response.success} message={response.message}");
                if (DebugMode)
                {
                    try
                    {
                        Console.WriteLine($"[DEBUG] HWID(12)={GetHwidPrefix(12)} SessionPresent={!string.IsNullOrEmpty(sessionid)}");
                        if (!response.success)
                        {
                            Console.WriteLine($"[DEBUG] License failure message: {response.message}");
                        }
                    }
                    catch { }
                }
            }
            catch { }

            // populate user_data if present
            try
            {
                if (doc.RootElement.TryGetProperty("user_data", out var ud))
                {
                    user_data = JsonSerializer.Deserialize<UserData>(ud.GetRawText());
                }

                if (doc.RootElement.TryGetProperty("app_data", out var ad))
                {
                    app_data = JsonSerializer.Deserialize<AppData>(ad.GetRawText());
                }
            }
            catch
            {
                // ignore parsing errors for optional fields
            }
        }

        // check: validate current session
        public void check()
        {
            var payload = new Dictionary<string, string>
            {
                { "type", "check" },
                { "name", name },
                { "ownerid", ownerid },
                { "secret", secret },
                { "version", version }
            };

            if (!string.IsNullOrEmpty(sessionid))
                payload["sessionid"] = sessionid!;
            // include HWID on checks as well (always send value)
            payload["hwid"] = _hwid ?? string.Empty;

            var doc = SendRequest(payload).GetAwaiter().GetResult();
            ParseCommon(doc);
            try { Log($"check: success={response.success} message={response.message}"); } catch { }
        }

        // send a small log entry to KeyAuth server so entries appear in dashboard logs
        public void Log(string message)
        {
            try
            {
                var payload = new Dictionary<string, string>
                {
                    { "type", "log" },
                    { "name", name },
                    { "ownerid", ownerid },
                    { "secret", secret },
                    { "version", version },
                    { "message", message }
                };

                if (!string.IsNullOrEmpty(sessionid)) payload["sessionid"] = sessionid!;
                payload["hwid"] = _hwid ?? string.Empty;

                // fire-and-forget but wait a short time synchronously to ensure delivery
                var _ = SendRequest(payload).GetAwaiter().GetResult();
            }
            catch
            {
                // do not throw on logging failures
            }
        }

        private void ParseCommon(JsonDocument doc)
        {
            try
            {
                var root = doc.RootElement;
                response = new Response();

                if (root.TryGetProperty("success", out var successProp) && successProp.ValueKind == JsonValueKind.True)
                {
                    response.success = true;
                }
                else
                {
                    response.success = false;
                }

                if (root.TryGetProperty("message", out var msg))
                {
                    response.message = msg.GetString() ?? string.Empty;
                }

                if (root.TryGetProperty("app_data", out var ad))
                {
                    try { app_data = JsonSerializer.Deserialize<AppData>(ad.GetRawText()); } catch { }
                }

                // capture session id if provided by server (used in subsequent requests)
                if (root.TryGetProperty("sessionid", out var s1))
                {
                    sessionid = s1.GetString();
                }
                else if (root.TryGetProperty("session_id", out var s2))
                {
                    sessionid = s2.GetString();
                }
            }
            catch (Exception ex)
            {
                response.success = false;
                response.message = "Failed to parse KeyAuth response: " + ex.Message;
            }
        }

        private async Task<JsonDocument> SendRequest(Dictionary<string, string> data)
        {
            using var content = new FormUrlEncodedContent(data);
            HttpResponseMessage resp;
            try
            {
                resp = await _http.PostAsync(baseUrl, content).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // return a JSON document that indicates failure
                var failure = JsonSerializer.SerializeToUtf8Bytes(new { success = false, message = "Request failed: " + ex.Message });
                return JsonDocument.Parse(failure);
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            try
            {
                return JsonDocument.Parse(bytes);
            }
            catch
            {
                var failure = JsonSerializer.SerializeToUtf8Bytes(new { success = false, message = "Invalid JSON response from server" });
                return JsonDocument.Parse(failure);
            }
        }
    }

    // Helper static login holder to match example usage: Login.KeyAuthApp
    public static class Login
    {
        public static api KeyAuthApp = new api(
            name: "ByPass",
            ownerid: "wP0PtAU48J",
            secret: "db3e183ed3db9a9335f6f00b18eed555a7bc9b994f9aa02b7a738373cb4093b7",
            version: "1.0"
        );
    }

    // Response and data models (partial, only required fields)
    public class Response
    {
        public bool success { get; set; }
        public string? message { get; set; }
    }

    public class AppData
    {
        public string? version { get; set; }
        public string? customerPanelLink { get; set; }
        public int? numUsers { get; set; }
        public int? numOnlineUsers { get; set; }
        public int? numKeys { get; set; }
    }

    public class UserData
    {
        public string? username { get; set; }
        public string? ip { get; set; }
        public string? hwid { get; set; }
        public string? createdate { get; set; }
        public string? lastlogin { get; set; }
        public List<Subscription>? subscriptions { get; set; }
    }

    public class Subscription
    {
        public string? subscription { get; set; }
        public string? expiry { get; set; }
        public long? timeleft { get; set; }
    }
}
