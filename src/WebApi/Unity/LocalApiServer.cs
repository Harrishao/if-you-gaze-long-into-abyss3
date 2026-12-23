using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using BepInEx;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using IfYouGazeLongIntoAbyss3.WebApi.Core;

namespace IfYouGazeLongIntoAbyss3.WebApi.Unity;

public static class LocalApiServer
{
    private const int MainThreadTimeoutMs = 5000;

    private sealed class PendingApiCall : IDisposable
    {
        private int _cancelled;

        public ApiRequest Request { get; }
        public ManualResetEventSlim Done { get; } = new(false);
        public ApiResponse? Response { get; set; }

        public bool IsCancelled => Volatile.Read(ref _cancelled) != 0;

        public PendingApiCall(ApiRequest request)
        {
            Request = request;
        }

        public void Cancel() => Interlocked.Exchange(ref _cancelled, 1);

        public void Dispose() => Done.Dispose();
    }

    private static readonly ConcurrentQueue<PendingApiCall> PendingQueue = new();

    private static bool _started;
    private static volatile bool _stopping;
    private static TcpListener? _listener;
    private static Thread? _acceptThread;
    private static ApiRouter? _router;

    public static int Port { get; private set; }

    public static void Start(IApiBackend backend)
    {
        if (_started)
        {
            return;
        }

        if (!PluginConfig.EnableLocalApi.Value)
        {
            Plugin.Log.LogInfo("[WebApi] Disabled by configuration.");
            return;
        }

        _router = new ApiRouter(backend);
        _stopping = false;

        int preferredPort = Math.Clamp(PluginConfig.PreferredPort.Value, 1024, 65535);
        IPAddress bindAddr = PluginConfig.AllowLan.Value ? IPAddress.Any : IPAddress.Loopback;

        try
        {
            try
            {
                _listener = new TcpListener(bindAddr, preferredPort);
                _listener.Start();
            }
            catch (SocketException)
            {
                _listener = new TcpListener(bindAddr, 0);
                _listener.Start();
            }

            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _started = true;

            WritePortFiles(Port);

            _acceptThread = new Thread(AcceptLoop)
            {
                IsBackground = true,
                Name = "IfYouGazeLongIntoAbyss3LocalApi"
            };
            _acceptThread.Start();

            Plugin.Log.LogInfo($"[WebApi] Local HTTP API listening on http://{(PluginConfig.AllowLan.Value ? "0.0.0.0" : "127.0.0.1")}:{Port}/api/v1/");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[WebApi] Failed to start local HTTP API: {ex.Message}");
            _listener = null;
            _started = false;
        }
    }

    public static void PumpMainThread()
    {
        ApiRouter? router = _router;
        if (router == null)
        {
            return;
        }

        while (PendingQueue.TryDequeue(out PendingApiCall? call))
        {
            if (call.IsCancelled)
            {
                continue;
            }

            try
            {
                call.Response = router.Handle(call.Request);
            }
            catch (Exception ex)
            {
                call.Response = new ApiResponse(
                    500,
                    JsonSerializer.Serialize(new ApiErrorBody { Error = ex.Message }, SlJsonOptions.Compact));
            }
            finally
            {
                try
                {
                    call.Done.Set();
                }
                catch (ObjectDisposedException)
                {
                    // Caller already timed out and disposed.
                }
            }
        }
    }

    public static void Stop()
    {
        if (!_started)
        {
            return;
        }

        _stopping = true;
        _started = false;

        try
        {
            _listener?.Stop();
        }
        catch
        {
            // Ignore shutdown errors.
        }

        _listener = null;

        while (PendingQueue.TryDequeue(out PendingApiCall? call))
        {
            call.Cancel();
            try
            {
                call.Done.Set();
            }
            catch (ObjectDisposedException)
            {
                // Ignore.
            }
        }
    }

    private static void AcceptLoop()
    {
        while (!_stopping)
        {
            TcpClient? client = null;
            try
            {
                TcpListener? listener = _listener;
                if (listener == null)
                {
                    break;
                }

                client = listener.AcceptTcpClient();
            }
            catch (SocketException)
            {
                if (_stopping)
                {
                    break;
                }

                continue;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (!_stopping)
                {
                    Plugin.Log.LogWarning($"[WebApi] Accept error: {ex.Message}");
                }

                continue;
            }

            TcpClient captured = client;
            ThreadPool.QueueUserWorkItem(_ => HandleClient(captured));
        }
    }

    private static void HandleClient(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                using NetworkStream stream = client.GetStream();

                ApiRequest? req = HttpWireCodec.TryParseRequest(stream, out string? parseError);
                ApiResponse response;
                if (req == null)
                {
                    if (string.IsNullOrEmpty(parseError))
                    {
                        return;
                    }

                    response = new ApiResponse(
                        400,
                        JsonSerializer.Serialize(new ApiErrorBody { Error = parseError }, SlJsonOptions.Compact));
                }
                else if (string.Equals(req.Method, "OPTIONS", StringComparison.OrdinalIgnoreCase))
                {
                    response = new ApiResponse(204, string.Empty);
                }
                else
                {
                    response = DispatchToMainThread(req);
                }

                byte[] wire = HttpWireCodec.FormatResponse(response);
                stream.Write(wire, 0, wire.Length);
                stream.Flush();
            }
            catch
            {
                // Client disconnected or network error; ignore.
            }
        }
    }

    private static ApiResponse DispatchToMainThread(ApiRequest request)
    {
        if (_stopping)
        {
            return new ApiResponse(
                503,
                JsonSerializer.Serialize(new ApiErrorBody { Error = "Server is stopping." }, SlJsonOptions.Compact));
        }

        using var pending = new PendingApiCall(request);
        PendingQueue.Enqueue(pending);

        if (!pending.Done.Wait(MainThreadTimeoutMs))
        {
            pending.Cancel();
            return new ApiResponse(
                504,
                JsonSerializer.Serialize(new ApiErrorBody { Error = "Main thread API dispatch timed out." }, SlJsonOptions.Compact));
        }

        return pending.Response ?? new ApiResponse(
            500,
            JsonSerializer.Serialize(new ApiErrorBody { Error = "No response produced." }, SlJsonOptions.Compact));
    }

    private static void WritePortFiles(int port)
    {
        string text = port.ToString();
        TryWritePortFile(Path.Combine(Paths.PluginPath, MyPluginInfo.PLUGIN_NAME, "api-port.txt"), text);

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            TryWritePortFile(Path.Combine(appData, MyPluginInfo.PLUGIN_NAME, "api-port.txt"), text);
        }
    }

    private static void TryWritePortFile(string path, string contents)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(path, contents);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[WebApi] Failed to write port file {path}: {ex.Message}");
        }
    }
}
