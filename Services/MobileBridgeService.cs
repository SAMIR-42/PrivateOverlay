using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Windows.Storage.Service
{
    public class MobileMessage
    {
        public string Type { get; set; } = "text"; // "text" | "image" | "pdf"
        public string TextContent { get; set; } = "";
        public string? FilePath { get; set; }
        public DateTime Time { get; set; } = DateTime.Now;
    }

    public class MobileBridgeService
    {
        private const int PORT = 5757;
        private TcpListener? _tcpListener;
        private CancellationTokenSource? _cts;
        public event Action<MobileMessage>? OnMessageReceived;

        public string GetLocalUrl()
        {
            return $"http://{GetLocalIPAddress()}:{PORT}/";
        }

        private string GetLocalIPAddress()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
                        {
                            return addr.Address.ToString();
                        }
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        public void Start()
        {
            if (_tcpListener != null) return;
            _cts = new CancellationTokenSource();

            // Raw Socket binding - bypasses Windows HTTP.sys admin locks completely!
            _tcpListener = new TcpListener(IPAddress.Any, PORT);
            try
            {
                _tcpListener.Start();
                _ = Task.Run(() => ListenLoopAsync(_cts.Token));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Server start failed: {ex.Message}");
            }
        }

        public void Stop()
        {
            try
            {
                _cts?.Cancel();
                _tcpListener?.Stop();
            }
            catch { }
            finally
            {
                _tcpListener = null;
            }
        }

        private async Task ListenLoopAsync(CancellationToken token)
        {
            while (_tcpListener != null && !token.IsCancellationRequested)
            {
                try
                {
                    var tcpClient = await _tcpListener.AcceptTcpClientAsync(token);
                    _ = Task.Run(() => HandleTcpClientAsync(tcpClient), token);
                }
                catch
                {
                    break;
                }
            }
        }

        private async Task HandleTcpClientAsync(TcpClient client)
        {
            using (client)
            using (var stream = client.GetStream())
            {
                try
                {
                    // Read HTTP Header chunks rawly
                    var buffer = new byte[8192];
                    var ms = new MemoryStream();
                    int bytesRead;

                    // Simple processing timeout to prevent blocking threads
                    client.ReceiveTimeout = 5000;

                    bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                    if (bytesRead == 0) return;
                    ms.Write(buffer, 0, bytesRead);

                    string initialData = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                    string[] lines = initialData.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    string requestLine = lines[0];
                    string[] parts = requestLine.Split(' ');

                    if (parts.Length < 2) return;
                    string method = parts[0];
                    string path = parts[1];

                    // Find Content-Length if any
                    int contentLength = 0;
                    string contentType = "";
                    foreach (var line in lines)
                    {
                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            int.TryParse(line.Split(':')[1].Trim(), out contentLength);
                        if (line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase))
                            contentType = line.Split(':')[1].Trim();
                    }

                    // Read remaining body if multipart upload data exists
                    int headerEndIndex = initialData.IndexOf("\r\n\r\n");
                    int alreadyReadBody = bytesRead - (headerEndIndex + 4);

                    while (alreadyReadBody < contentLength)
                    {
                        int read = await stream.ReadAsync(buffer, 0, buffer.Length);
                        if (read == 0) break;
                        ms.Write(buffer, 0, read);
                        alreadyReadBody += read;
                    }

                    byte[] fullPayload = ms.ToArray();
                    int payloadHeaderEnd = IndexOf(fullPayload, Encoding.UTF8.GetBytes("\r\n\r\n"), 0);
                    byte[] bodyBytes = fullPayload.Skip(payloadHeaderEnd + 4).ToArray();

                    if (method == "GET" && path == "/")
                    {
                        byte[] page = Encoding.UTF8.GetBytes(BuildHtmlPage());
                        string headers = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\nConnection: close\r\n\r\n";
                        byte[] headerBytes = Encoding.UTF8.GetBytes(headers);
                        await stream.WriteAsync(headerBytes, 0, headerBytes.Length);
                        await stream.WriteAsync(page, 0, page.Length);
                    }
                    else if (method == "POST" && path == "/send-text")
                    {
                        string body = Encoding.UTF8.GetString(bodyBytes);
                        string text = Uri.UnescapeDataString(body.Replace("message=", "").Replace("+", " "));
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            OnMessageReceived?.Invoke(new MobileMessage { Type = "text", TextContent = text });
                        }
                        SendOkTcp(stream);
                    }
                    else if (method == "POST" && path == "/send-file")
                    {
                        string saveFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PrivateOverlay Received");
                        Directory.CreateDirectory(saveFolder);
                        string boundary = contentType.Split("boundary=").LastOrDefault() ?? "";

                        var (fileBytes, fileName) = ExtractFileFromMultipart(bodyBytes, boundary);
                        if (fileBytes != null && fileName != null)
                        {
                            string safeFileName = $"{DateTime.Now:yyyyMMdd_HHmmss}_{fileName}";
                            string fullPath = Path.Combine(saveFolder, safeFileName);
                            await File.WriteAllBytesAsync(fullPath, fileBytes);
                            string ext = Path.GetExtension(fileName).ToLowerInvariant();
                            string type = ext == ".pdf" ? "pdf" : "image";

                            OnMessageReceived?.Invoke(new MobileMessage { Type = type, FilePath = fullPath, TextContent = fileName });
                        }
                        SendOkTcp(stream);
                    }
                    else
                    {
                        string response404 = "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                        byte[] resBytes = Encoding.UTF8.GetBytes(response404);
                        await stream.WriteAsync(resBytes, 0, resBytes.Length);
                    }
                }
                catch { }
            }
        }

        private void SendOkTcp(NetworkStream stream)
        {
            byte[] ok = Encoding.UTF8.GetBytes("OK");
            string response = $"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {ok.Length}\r\nConnection: close\r\n\r\n";
            byte[] resHeaders = Encoding.UTF8.GetBytes(response);
            stream.Write(resHeaders, 0, resHeaders.Length);
            stream.Write(ok, 0, ok.Length);
        }

        private (byte[]? fileBytes, string? fileName) ExtractFileFromMultipart(byte[] data, string boundary)
        {
            try
            {
                byte[] boundaryBytes = Encoding.UTF8.GetBytes("--" + boundary);
                int headerEnd = IndexOf(data, Encoding.UTF8.GetBytes("\r\n\r\n"), 0);
                if (headerEnd < 0) return (null, null);
                string headerText = Encoding.UTF8.GetString(data, 0, headerEnd);
                string? fileName = null;
                int fnIndex = headerText.IndexOf("filename=\"");
                if (fnIndex >= 0)
                {
                    int start = fnIndex + "filename=\"".Length;
                    int end = headerText.IndexOf("\"", start);
                    fileName = headerText.Substring(start, end - start);
                }
                int contentStart = headerEnd + 4;
                int contentEnd = IndexOf(data, boundaryBytes, contentStart);
                if (contentEnd < 0) contentEnd = data.Length;
                int length = contentEnd - contentStart - 2; if (length <= 0) return (null, null); byte[] fileBytes = new byte[length]; Array.Copy(data, contentStart, fileBytes, 0, length); return (fileBytes, fileName);
            }
            catch { return (null, null); }
        }
        private int IndexOf(byte[] haystack, byte[] needle, int start) { for (int i = start; i <= haystack.Length - needle.Length; i++) { bool match = true; for (int j = 0; j < needle.Length; j++) { if (haystack[i + j] != needle[j]) { match = false; break; } } if (match) return i; } return -1; }
        private string BuildHtmlPage()
        {
            return @"<!DOCTYPE html>
<html>
<head>
<meta charset='utf-8'>
<meta name='viewport' content='width=device-width, initial-scale=1'>
<title>Send to PC</title>
<style>
body { font-family: sans-serif; background:#0b0d12; color:#f8faff; padding:20px; margin:0; }
h2 { color:#9b7cff; }
textarea { width:100%; box-sizing:border-box; padding:12px; border-radius:10px; border:1px solid #333; background:#131720; color:#fff; font-size:15px; min-height:80px; }
button { width:100%; padding:14px; margin-top:10px; border:none; border-radius:10px; background:#9b7cff; color:#fff; font-size:16px; font-weight:bold; }
input[type=file] { width:100%; margin-top:14px; color:#ccc; }
.status { margin-top:12px; color:#55e89a; font-size:13px; }
</style>
</head>
<body>
<h2>Send to PC</h2>
<textarea id='msg' placeholder='Type your message...'></textarea>
<button onclick='sendText()'>Send Text</button>
<div class='divider' style='border-top:1px dashed #222; margin:25px 0 15px 0;'></div>
<!-- 🎙️ DIRECT VOICE PIPELINE PANEL -->
<div class='section-title' style='color:#55d9ff; font-size:12px; font-weight:bold; margin-bottom:8px; text-transform:uppercase;'>🎙️ Direct Voice Pipeline</div>
<textarea id='voiceMsg' placeholder='Type question to auto-send into Voice Tab...' style='width:100%; box-sizing:border-box; padding:12px; border-radius:10px; border:1px solid #333; background:#131720; color:#fff; font-size:15px; min-height:80px; resize:none;'></textarea>
<button onclick='sendVoiceText()' style='width:100%; padding:14px; margin-top:10px; border:none; border-radius:10px; background:linear-gradient(135deg, #9b7cff, #55d9ff); color:#fff; font-size:16px; font-weight:bold; cursor:pointer;'>🚀 Inject To Voice Section</button>

<div class='status' id='status'></div>
<script>
function sendText() {
    var text = document.getElementById('msg').value;
    if (!text.trim()) return;
    fetch('/send-text', { method:'POST', headers:{'Content-Type':'application/x-www-form-urlencoded'}, body:'message=' + encodeURIComponent(text) })
        .then(() => { document.getElementById('status').innerText = 'Sent!'; document.getElementById('msg').value=''; });
}
            
// 🌟 MAGIC AUTO-TAGGING NET FUNCTION FOR VOICE BYPASS
function sendVoiceText() {
    var text = document.getElementById('voiceMsg').value;
    if (!text.trim()) return;
    document.getElementById('status').innerText = 'Injecting into Voice...';
    
    // Laptop backup router ko trigger karne ke liye automatic [VOICE] tag add karo
    var encryptedVoicePayload = '[VOICE] ' + text;
    
    fetch('/send-text', { 
        method:'POST', 
        headers:{'Content-Type':'application/x-www-form-urlencoded'}, 
        body:'message=' + encodeURIComponent(encryptedVoicePayload) 
    })
    .then(() => { 
        document.getElementById('status').innerText = 'Injected into Voice View Successfully!'; 
        document.getElementById('voiceMsg').value=''; 
    });
}


function sendFile() {
    var input = document.getElementById('fileInput');
    if (!input.files.length) return;
    var formData = new FormData();
    formData.append('file', input.files[0]);
    fetch('/send-file', { method:'POST', body: formData })
        .then(() => { document.getElementById('status').innerText = 'File sent!'; input.value=''; });
}
</script>
</body>
</html>";
        }
    }
}