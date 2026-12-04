using System;
using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using OneBrain.Game.Rooms;

namespace OneBrain.Server
{
    /// <summary>
    /// Hosts the browser client (wwwroot) and the authoritative game over WebSockets at /ws.
    /// PORT (default 5080) sets the port; ONEBRAIN_TURBO=1 forces 40-second demo matches.
    /// </summary>
    public static class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);
            string port = Environment.GetEnvironmentVariable("PORT") ?? "5080";
            builder.WebHost.UseUrls("http://0.0.0.0:" + port);
            var app = builder.Build();

            var server = new GameServer();
            if (Environment.GetEnvironmentVariable("ONEBRAIN_TURBO") == "1") server.ForcedLength = MatchLength.Turbo;
            server.Start();
            app.Lifetime.ApplicationStopping.Register(server.Dispose);

            app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
            app.UseDefaultFiles();
            app.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = ctx => ctx.Context.Response.Headers["Cache-Control"] = "no-cache",
            });

            app.MapGet("/layout.json", () => Results.Json(GameRoom.LayoutJson()));
            app.MapGet("/healthz", () => Results.Json(new { ok = true, rooms = server.RoomCount, ticks = server.TicksRun }));

            app.Map("/ws", async context =>
            {
                if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 400; return; }
                using var socket = await context.WebSockets.AcceptWebSocketAsync();
                var conn = new SocketConnection(socket);
                var sender = conn.PumpAsync(context.RequestAborted);
                try { await ReceiveLoop(socket, conn, server, context.RequestAborted); }
                catch (WebSocketException) { }
                catch (OperationCanceledException) { }
                finally
                {
                    server.OnDisconnected(conn);
                    conn.Close();
                    try { await sender; } catch (Exception) { }
                }
            });

            app.Run();
        }

        private static async Task ReceiveLoop(WebSocket socket, SocketConnection conn, GameServer server, CancellationToken ct)
        {
            var buffer = new byte[8192];
            var message = new ArrayBufferWriter<byte>();
            while (socket.State == WebSocketState.Open)
            {
                var r = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (r.MessageType == WebSocketMessageType.Close) break;
                message.Write(new ReadOnlySpan<byte>(buffer, 0, r.Count));
                if (message.WrittenCount > 8192) break; // nothing legitimate is this big
                if (!r.EndOfMessage) continue;
                if (r.MessageType == WebSocketMessageType.Text) server.OnMessage(conn, Encoding.UTF8.GetString(message.WrittenSpan));
                message.Clear();
            }
        }
    }

    /// <summary>Thread-safe sender: the game loop enqueues, one pump task writes to the socket.</summary>
    internal sealed class SocketConnection : IClientConnection
    {
        private static int _next;
        private readonly WebSocket _socket;
        private readonly Channel<string> _out = Channel.CreateBounded<string>(new BoundedChannelOptions(512) { FullMode = BoundedChannelFullMode.DropOldest });

        public int ConnectionId { get; } = Interlocked.Increment(ref _next);

        public SocketConnection(WebSocket socket) { _socket = socket; }

        public void Send(string json) => _out.Writer.TryWrite(json);

        public void Close() => _out.Writer.TryComplete();

        public async Task PumpAsync(CancellationToken ct)
        {
            try
            {
                await foreach (var json in _out.Reader.ReadAllAsync(ct))
                {
                    if (_socket.State != WebSocketState.Open) break;
                    await _socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);
                }
                if (_socket.State == WebSocketState.Open)
                    await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
            }
            catch (WebSocketException) { }
            catch (OperationCanceledException) { }
        }
    }
}
