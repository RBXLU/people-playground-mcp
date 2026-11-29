using System;
using System.Collections;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using BepInEx;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace PPGBridge
{
    // Мост: MCP-сервер подключается по TCP (127.0.0.1), шлёт JSON-строки {"id","cmd","args"},
    // команды выполняются в главном потоке Unity, ответ уходит одной строкой {"id","ok","result"|"error"}.
    [BepInPlugin("ppg.mcp.bridge", "PPG MCP Bridge", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Version = "0.1.0";

        static readonly JsonSerializer Json = JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
        readonly ConcurrentQueue<Action> queue = new ConcurrentQueue<Action>();
        TcpListener listener;
        int lastAgent;

        class Reply
        {
            public JToken Result;
            public Exception Error;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim();
        }

        void Awake()
        {
            Application.runInBackground = true; // иначе игра замирает, пока ты печатаешь агенту в другом окне
            int port = Config.Bind("Bridge", "Port", 7777, "TCP-порт, к которому подключается MCP-сервер").Value;
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            new Thread(Accept) { IsBackground = true }.Start();
            Logger.LogInfo($"PPG MCP Bridge {Version} слушает 127.0.0.1:{port}");
        }

        void Update()
        {
            while (queue.TryDequeue(out var action)) action();
            Agents.Tick();
        }

        void OnGUI() => Agents.Draw();

        void OnDestroy() => listener?.Stop();

        void Accept()
        {
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch { return; }
                int agent = Interlocked.Increment(ref lastAgent);
                new Thread(() => Serve(client, agent)) { IsBackground = true }.Start();
            }
        }

        void Serve(TcpClient client, int agent)
        {
            var utf8 = new UTF8Encoding(false);
            using (client)
            using (var reader = new StreamReader(client.GetStream(), utf8))
            using (var writer = new StreamWriter(client.GetStream(), utf8) { AutoFlush = true, NewLine = "\n" })
            {
                try
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                        if (line.Trim().Length > 0) writer.WriteLine(Handle(agent, line));
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
            queue.Enqueue(() => Agents.Remove(agent));
        }

        string Handle(int agent, string line)
        {
            JToken id = null;
            var reply = new Reply();
            try
            {
                var req = JObject.Parse(line);
                id = req["id"];
                queue.Enqueue(() => Execute(agent, req, reply));
                if (!reply.Done.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Игра не ответила за 30 секунд");
            }
            catch (Exception e) { reply.Error = e; }

            var error = reply.Error is TargetInvocationException t && t.InnerException != null ? t.InnerException : reply.Error;
            return JsonConvert.SerializeObject(error == null
                ? (object)new { id, ok = true, result = reply.Result }
                : new { id, ok = false, error = error.GetType() == typeof(Exception) ? error.Message : $"{error.GetType().Name}: {error.Message}" });
        }

        // Выполняется в главном потоке. Сериализуем тоже здесь: Unity-объекты нельзя трогать из других потоков.
        void Execute(int agent, JObject req, Reply reply)
        {
            try
            {
                var result = Commands.Run(Agents.Get(agent), (string)req["cmd"], req["args"] as JObject ?? new JObject());
                if (result is Func<object> late)
                {
                    StartCoroutine(AtEndOfFrame(late, reply));
                    return;
                }
                reply.Result = result == null ? null : JToken.FromObject(result, Json);
            }
            catch (Exception e)
            {
                reply.Error = e;
                Debug.LogWarning("[PPGBridge] " + e);
            }
            reply.Done.Set();
        }

        // Скриншот экрана можно снять только в конце кадра
        static IEnumerator AtEndOfFrame(Func<object> run, Reply reply)
        {
            yield return new WaitForEndOfFrame();
            try { reply.Result = JToken.FromObject(run(), Json); }
            catch (Exception e) { reply.Error = e; }
            reply.Done.Set();
        }
    }
}
