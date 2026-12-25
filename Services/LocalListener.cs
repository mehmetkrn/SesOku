using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace SesOku.Services
{
    /// <summary>127.0.0.1 üzerinde olay tabanlı dinleyici: istek gelene kadar iş yapmaz (yoklama yok).</summary>
    public class LocalListener
    {
        public const int Port = 47615;
        readonly HttpListener _listener = new();
        public event Action<Item>? Received;

        public void Start()
        {
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _ = Accept();
        }

        public void Stop() { try { _listener.Stop(); } catch { } }

        async Task Accept()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { break; }
                try
                {
                    string path = ctx.Request.Url?.AbsolutePath ?? "/";
                    if (ctx.Request.HttpMethod == "POST" && path == "/oku")
                    {
                        using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                        var json = await sr.ReadToEndAsync();
                        using var doc = JsonDocument.Parse(json);
                        string title = doc.RootElement.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                        string text = doc.RootElement.TryGetProperty("text", out var x) ? x.GetString() ?? "" : "";
                        if (text.Trim().Length > 0) Received?.Invoke(new Item(string.IsNullOrWhiteSpace(title) ? "Metin" : title, text));
                        Reply(ctx, 200, "ok");
                    }
                    else Reply(ctx, 200, "SesOku");
                }
                catch { try { Reply(ctx, 400, "bad request"); } catch { } }
            }
        }

        static void Reply(HttpListenerContext ctx, int code, string body)
        {
            var b = Encoding.UTF8.GetBytes(body);
            ctx.Response.StatusCode = code;
            ctx.Response.ContentLength64 = b.Length;
            ctx.Response.OutputStream.Write(b, 0, b.Length);
            ctx.Response.Close();
        }
    }
}
