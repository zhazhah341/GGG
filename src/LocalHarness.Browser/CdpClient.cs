using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;
namespace LocalHarness.Browser
{
    internal sealed class CdpClient : IDisposable
    {
        private readonly ClientWebSocket _socket = new ClientWebSocket();
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private readonly ConcurrentDictionary<int, TaskCompletionSource<Dictionary<string, object>>> _pending = new ConcurrentDictionary<int, TaskCompletionSource<Dictionary<string, object>>>();
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly CancellationTokenSource _life = new CancellationTokenSource();
        private Task _receiver; private int _nextId; private int _disposed;
        public async Task ConnectAsync(Uri uri, CancellationToken token)
        { await _socket.ConnectAsync(uri, token).ConfigureAwait(false); _receiver = Task.Run((Func<Task>)ReceiveLoopAsync); }
        public async Task<Dictionary<string, object>> SendAsync(string method, object parameters, CancellationToken token)
        {
            if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException("CdpClient");
            int id = Interlocked.Increment(ref _nextId);
            var tcs = new TaskCompletionSource<Dictionary<string, object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_pending.TryAdd(id, tcs)) throw new InvalidOperationException("CDP_REQUEST_ID_COLLISION");
            string payload = _json.Serialize(new Dictionary<string, object> { { "id", id }, { "method", method }, { "params", parameters ?? new Dictionary<string, object>() } });
            try
            {
                await _sendLock.WaitAsync(token).ConfigureAwait(false);
                try { if (_socket.State != WebSocketState.Open) throw new WebSocketException("CDP_SOCKET_NOT_OPEN"); byte[] bytes = Encoding.UTF8.GetBytes(payload); await _socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token).ConfigureAwait(false); }
                finally { _sendLock.Release(); }
                using (token.Register(() => tcs.TrySetCanceled()))
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using (timeout.Token.Register(() => tcs.TrySetException(new TimeoutException("CDP_REQUEST_TIMEOUT"))))
                    return await tcs.Task.ConfigureAwait(false);
            }
            finally { TaskCompletionSource<Dictionary<string, object>> ignored; _pending.TryRemove(id, out ignored); }
        }
        private async Task ReceiveLoopAsync()
        {
            byte[] buffer = new byte[8192];
            try
            {
                while (!_life.IsCancellationRequested && _socket.State == WebSocketState.Open)
                {
                    var data = new System.IO.MemoryStream(); WebSocketReceiveResult result;
                    do { result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), _life.Token).ConfigureAwait(false); if (result.MessageType == WebSocketMessageType.Close) throw new WebSocketException("CDP_SOCKET_CLOSED"); data.Write(buffer, 0, result.Count); if (data.Length > 4 * 1024 * 1024) throw new InvalidOperationException("CDP_MESSAGE_TOO_LARGE"); } while (!result.EndOfMessage);
                    var obj = _json.DeserializeObject(Encoding.UTF8.GetString(data.ToArray())) as Dictionary<string, object>; if (obj == null) continue;
                    object idValue; if (!obj.TryGetValue("id", out idValue) || idValue == null) continue;
                    int id; if (!Int32.TryParse(Convert.ToString(idValue), out id)) continue;
                    TaskCompletionSource<Dictionary<string, object>> tcs;
                    if (_pending.TryGetValue(id, out tcs)) { object error; if (obj.TryGetValue("error", out error) && error != null) tcs.TrySetException(new InvalidOperationException("CDP_PROTOCOL_ERROR: " + _json.Serialize(error))); else tcs.TrySetResult(obj); }
                }
            }
            catch (Exception ex) { foreach (var pair in _pending) pair.Value.TrySetException(ex); }
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _life.Cancel(); try { if (_socket.State == WebSocketState.Open || _socket.State == WebSocketState.CloseReceived) _socket.Abort(); } catch { }
            foreach (var pair in _pending) pair.Value.TrySetException(new ObjectDisposedException("CdpClient"));
            _socket.Dispose(); _life.Dispose(); // semaphore intentionally not disposed to avoid concurrent Send/Dispose race
        }
    }
}