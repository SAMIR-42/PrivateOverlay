using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using NAudio.Wave;


namespace Windows.Storage.Service
{
    public class AudioRecorderService
    {
        // Ye ab fixed nahi hai — Settings panel se set/change hoga
        public string ApiKey { get; private set; } = "";
        public string Model { get; private set; } = "nova-3";

        public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

        private string BuildWebSocketUrl()
        {
            return "wss://api.deepgram.com/v1/listen?encoding=linear16&sample_rate=16000&channels=1" +
       $"&model={Model}&language=multi&punctuate=true&smart_format=true&interim_results=true&endpointing=300";
        }



        private WasapiLoopbackCapture? _capture;
        private BufferedWaveProvider? _bufferedProvider;
        private MediaFoundationResampler? _resampler;
        private ClientWebSocket? _webSocket;
        private CancellationTokenSource? _cts;

        private string _confirmedTranscript = "";
        private string _currentInterimTranscript = "";
        public void Configure(string apiKey, string model)
        {
            ApiKey = apiKey.Trim();
            Model = string.IsNullOrWhiteSpace(model) ? "nova-3" : model.Trim();
        }

        public void Reset()
        {
            ApiKey = "";
            Model = "nova-3";
        }

        public event Action<string>? OnTranscriptReceived;
        
        public async Task StartStreamingAsync()
        {
            try
            {
                if (!IsConfigured)
                {
                    System.Windows.MessageBox.Show("Voice is not connected yet. Please add your Deepgram API key from Settings.");
                    return;
                }

                _confirmedTranscript = "";
                _currentInterimTranscript = "";


                _cts = new CancellationTokenSource();
                _webSocket = new ClientWebSocket();
                _webSocket.Options.SetRequestHeader("Authorization", $"Token {ApiKey}");

                // Secure handshake connection
                await _webSocket.ConnectAsync(new Uri(BuildWebSocketUrl()), _cts.Token);

                // Speaker output capture (loopback) — system jis format me deta hai
                // (usually 32-bit float, 44.1/48kHz, stereo) usi format se shuru
                _capture = new WasapiLoopbackCapture();

                // Raw capture ko ek buffer me daalte hain
                _bufferedProvider = new BufferedWaveProvider(_capture.WaveFormat)
                {
                    DiscardOnBufferOverflow = true,
                    BufferDuration = TimeSpan.FromSeconds(5)
                };

                // Resampler buffer se padhega aur Deepgram ke required format
                // (16kHz, 16-bit, mono) me convert karega — yehi missing step tha
                var targetFormat = new WaveFormat(16000, 16, 1);
                _resampler = new MediaFoundationResampler(_bufferedProvider, targetFormat)
                {
                    ResamplerQuality = 60
                };

                _capture.DataAvailable += (s, e) =>
                {
                    _bufferedProvider?.AddSamples(e.Buffer, 0, e.BytesRecorded);
                };

                _capture.StartRecording();

                // Teen parallel loops: resampled audio bhejna, transcript sunna, connection zinda rakhna
                _ = Task.Run(() => SendResampledAudioAsync(_cts.Token));
                _ = Task.Run(() => ReceiveStreamingDataAsync(_cts.Token));
                _ = Task.Run(() => StartKeepAliveLoopAsync(_cts.Token));
            }
            catch (OperationCanceledException)
            {
                // Normal cancellation hai (jaldi jaldi mic toggle karne se) — ignore kar
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Streaming Hardware Error: {ex.Message}");
            }
        }

       

      



        private async Task SendResampledAudioAsync(CancellationToken token)
        {
            // 3200 bytes = ~100ms of 16kHz / 16-bit / mono audio
            var buffer = new byte[1280];

            while (_resampler != null &&
                   _webSocket != null &&
                   _webSocket.State == WebSocketState.Open &&
                   !token.IsCancellationRequested)
            {
                int bytesRead;

                try
                {
                    bytesRead = _resampler.Read(buffer, 0, buffer.Length);
                }
                catch
                {
                    break;
                }

                if (bytesRead > 0)
                {
                    try
                    {
                        var segment = new ArraySegment<byte>(buffer, 0, bytesRead);
                        await _webSocket.SendAsync(segment, WebSocketMessageType.Binary, true, CancellationToken.None);
                    }
                    catch
                    {
                        break;
                    }
                }
                else
                {
                    // Abhi naya data nahi aaya, thoda ruk ke phir try karo
                    await Task.Delay(10, token);
                }
            }
        }

        private async Task ReceiveStreamingDataAsync(CancellationToken token)
        {
            var buffer = new byte[8192];

            while (_webSocket != null &&
                   _webSocket.State == WebSocketState.Open &&
                   !token.IsCancellationRequested)
            {
                try
                {
                    var result = await _webSocket.ReceiveAsync(
                        new ArraySegment<byte>(buffer),
                        token);

                    if (result.MessageType != WebSocketMessageType.Text)
                        continue;

                    string json = Encoding.UTF8.GetString(buffer, 0, result.Count);

                    var node = JsonNode.Parse(json);

                    if (node?["type"]?.ToString() != "Results")
                        continue;

                    string text =
                        node?["channel"]?["alternatives"]?[0]?["transcript"]?.ToString() ?? "";

                    bool isFinal =
                        node?["is_final"]?.GetValue<bool>() ?? false;

                    bool speechFinal =
                        node?["speech_final"]?.GetValue<bool>() ?? false;

                    if (string.IsNullOrWhiteSpace(text))
                        continue;

                    if (isFinal)
                    {
                        if (_confirmedTranscript.Length > 0)
                            _confirmedTranscript += " ";

                        _confirmedTranscript += text;

                        _currentInterimTranscript = "";
                    }
                    else
                    {
                        _currentInterimTranscript = text;
                    }

                    string uiText = _confirmedTranscript;

                    if (!string.IsNullOrWhiteSpace(_currentInterimTranscript))
                    {
                        if (uiText.Length > 0)
                            uiText += " ";

                        uiText += _currentInterimTranscript;
                    }

                    OnTranscriptReceived?.Invoke(uiText);

                    if (speechFinal)
                    {
                        // sentence khatam hui
                    }
                }
                catch
                {
                    break;
                }
            }
        }

        // Deepgram connection ko idle timeout se bachane ke liye har 4 second ping
        private async Task StartKeepAliveLoopAsync(CancellationToken token)
        {
            var pingPayload = new ArraySegment<byte>(Encoding.UTF8.GetBytes("{\"type\":\"KeepAlive\"}"));

            while (_webSocket != null && _webSocket.State == WebSocketState.Open && !token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(4000, token);

                    if (_webSocket.State == WebSocketState.Open)
                    {
                        await _webSocket.SendAsync(pingPayload, WebSocketMessageType.Text, true, CancellationToken.None);
                    }
                }
                catch
                {
                    break;
                }
            }
        }

        public async Task StopStreamingAsync()
        {
            try
            {
                _cts?.Cancel();

                if (_capture != null)
                {
                    _capture.StopRecording();
                    _capture.Dispose();
                    _capture = null;
                }

                _resampler?.Dispose();
                _resampler = null;

                _bufferedProvider = null;

                if (_webSocket != null)
                {
                    if (_webSocket.State == WebSocketState.Open)
                    {
                        await _webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Completed", CancellationToken.None);
                    }

                    _webSocket.Dispose();
                    _webSocket = null;
                }
            }
            catch { }
        }
    }
}