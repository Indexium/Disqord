using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Disqord.Utilities.Threading;
using Microsoft.Extensions.Logging;
using Qommon.Threading;
#if NET6_0_OR_GREATER
using System.IO.Compression;
#endif

namespace Disqord.WebSocket.Default.Discord
{
    internal sealed class DiscordWebSocket : IAsyncDisposable
    {
        public const int ReceiveBufferSize = 32768;

        private const int MaxRetainedStreamCapacity = 4 * 1024 * 1024;

        private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);

        public ILogger Logger { get; }

        private readonly IWebSocketClientFactory _webSocketClientFactory;
        private readonly bool _supportsZLib;

        private Connection? _connection;

        private readonly SemaphoreSlim _sendSemaphore;

        private readonly SemaphoreSlim _receiveSemaphore;
        private readonly MemoryStream _receiveStream;
        private readonly MemoryStream? _decompressedStream;
        private Stream? _receiveZLibStream;

        private bool _isDisposed;

        public DiscordWebSocket(
            ILogger logger,
            IWebSocketClientFactory webSocketClientFactory,
            bool supportsZLib = true)
        {
            Logger = logger;
            _webSocketClientFactory = webSocketClientFactory;
            _supportsZLib = supportsZLib;

            _sendSemaphore = new SemaphoreSlim(1, 1);

            _receiveSemaphore = new SemaphoreSlim(1, 1);
            _receiveStream = new MemoryStream(ReceiveBufferSize * 2);
            if (_supportsZLib)
            {
                _decompressedStream = new MemoryStream(ReceiveBufferSize * 2);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
                throw new ObjectDisposedException(null, "The Discord web socket client has been disposed.");
        }

        private Connection GetConnection()
        {
            var connection = _connection;
            if (connection == null)
            {
                throw new WebSocketClosedException(null, "The web socket is not connected.");
            }

            return connection;
        }

        public async ValueTask ConnectAsync(Uri url, CancellationToken cancellationToken)
        {
            using (await _sendSemaphore.EnterAsync(cancellationToken).ConfigureAwait(false))
            using (await _receiveSemaphore.EnterAsync(cancellationToken).ConfigureAwait(false))
            {
                ThrowIfDisposed();

                _connection?.Dispose();
                _connection = null;
                if (_supportsZLib)
                {
                    _receiveZLibStream?.Dispose();
                    _receiveZLibStream = new ZLibStream(_receiveStream, CompressionMode.Decompress, true);
                }

                var connection = new Connection(_webSocketClientFactory.CreateClient());
                try
                {
                    await connection.WebSocket.ConnectAsync(url, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    connection.Dispose();
                    throw;
                }

                _connection = connection;
            }
        }

        public async ValueTask SendAsync(Memory<byte> memory, CancellationToken cancellationToken)
        {
            using (await _sendSemaphore.EnterAsync(cancellationToken).ConfigureAwait(false))
            {
                ThrowIfDisposed();

                var connection = GetConnection();
                var webSocket = connection.WebSocket;

                // See Connection.LimboCts for more info on cancellation.
                var sendTask = webSocket.SendAsync(memory, WebSocketMessageType.Text, true, connection.LimboCts.Token);
                if (!sendTask.IsCompletedSuccessfully)
                {
                    await WaitAsync(sendTask.AsTask(), webSocket, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        ///     Waits for a send or receive that was started with <see cref="Connection.LimboCts"/>,
        ///     observing the actual cancellation token without passing it to the web socket.
        /// </summary>
        private static async Task WaitAsync(Task task, IWebSocketClient webSocket, CancellationToken cancellationToken)
        {
            try
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The operation is left to end with the connection, so its outcome is observed here.
                _ = task.ContinueWith(static task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
                throw new OperationCanceledException(cancellationToken);
            }
            catch (OperationCanceledException ex)
            {
                throw new WebSocketClosedException(webSocket.CloseStatus, webSocket.CloseMessage, ex);
            }
        }

        public async ValueTask<Stream> ReceiveAsync(CancellationToken cancellationToken)
        {
            using (await _receiveSemaphore.EnterAsync(cancellationToken).ConfigureAwait(false))
            {
                ThrowIfDisposed();

                var connection = GetConnection();
                var webSocket = connection.WebSocket;
                var receiveBuffer = connection.ReceiveBuffer;

                _receiveStream.Position = 0;
                _receiveStream.SetLength(0);
                if (_receiveStream.Capacity > MaxRetainedStreamCapacity)
                {
                    _receiveStream.Capacity = ReceiveBufferSize * 2;
                }

                do
                {
                    // See Connection.LimboCts for more info on cancellation.
                    var receiveTask = webSocket.ReceiveAsync(receiveBuffer, connection.LimboCts.Token);
                    WebSocketResult result;
                    if (receiveTask.IsCompletedSuccessfully)
                    {
                        result = receiveTask.Result;
                    }
                    else
                    {
                        var task = receiveTask.AsTask();
                        await WaitAsync(task, webSocket, cancellationToken).ConfigureAwait(false);
                        result = await task.ConfigureAwait(false);
                    }

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        var closeStatus = webSocket.CloseStatus;
                        var closeMessage = webSocket.CloseMessage;
                        try
                        {
                            using (var cts = new Cts(CloseTimeout))
                            {
                                await webSocket.CloseOutputAsync(closeStatus.GetValueOrDefault(), closeMessage, cts.Token).ConfigureAwait(false);
                            }
                        }
                        catch { }

                        throw new WebSocketClosedException(closeStatus, closeMessage);
                    }

                    _receiveStream.Write(receiveBuffer.AsSpan(0, result.Count));
                    if (!result.EndOfMessage)
                        continue;

                    if (result.MessageType != WebSocketMessageType.Binary)
                    {
                        _receiveStream.Position = 0;
                        return _receiveStream;
                    }

                    _receiveStream.TryGetBuffer(out var streamBuffer);

                    // We check the data for the ZLib flush which marks the end of the actual message.
                    if (streamBuffer.Count < 4 || BinaryPrimitives.ReadUInt32BigEndian(streamBuffer[^4..]) != 0x0000FFFF)
                        continue;

                    _receiveStream.Position = 0;
                    var decompressedStream = _decompressedStream!;
                    decompressedStream.Position = 0;
                    decompressedStream.SetLength(0);
                    if (decompressedStream.Capacity > MaxRetainedStreamCapacity)
                    {
                        decompressedStream.Capacity = ReceiveBufferSize * 2;
                    }

                    int bytesRead;
                    while ((bytesRead = _receiveZLibStream!.Read(receiveBuffer, 0, receiveBuffer.Length)) > 0)
                    {
                        decompressedStream.Write(receiveBuffer, 0, bytesRead);
                    }

                    decompressedStream.Position = 0;
                    return decompressedStream;
                }
                while (!cancellationToken.IsCancellationRequested);

                throw new OperationCanceledException(cancellationToken);
            }
        }

        public async ValueTask CloseAsync(int closeStatus, string? closeMessage = null, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            var connection = _connection;
            if (connection == null)
            {
                return;
            }

            // A peer that never answers the close frame, or a send that never completes, must not hold the close forever.
            using (var cts = Cts.Linked(cancellationToken))
            {
                cts.CancelAfter(CloseTimeout);
                try
                {
                    using (await _sendSemaphore.EnterAsync(cts.Token).ConfigureAwait(false))
                    using (await _receiveSemaphore.EnterAsync(cts.Token).ConfigureAwait(false))
                    {
                        if (_connection != connection)
                        {
                            return;
                        }

                        _connection = null;
                        if (connection.WebSocket.State != WebSocketState.Aborted)
                        {
                            try
                            {
                                await connection.WebSocket.CloseAsync(closeStatus, closeMessage, cts.Token).ConfigureAwait(false);
                            }
                            catch { }
                        }

                        connection.Dispose();
                        return;
                    }
                }
                catch (OperationCanceledException)
                { }
            }

            // The graceful close did not get its turn in time, so the connection is dropped,
            // which also ends whichever send or receive was in its way.
            Interlocked.CompareExchange(ref _connection, null, connection);
            connection.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            if (_isDisposed)
                return;

            using (await _sendSemaphore.EnterAsync().ConfigureAwait(false))
            using (await _receiveSemaphore.EnterAsync().ConfigureAwait(false))
            {
                if (_isDisposed)
                    return;

                _isDisposed = true;
                _receiveZLibStream?.Dispose();
                _decompressedStream?.Dispose();
                _receiveStream.Dispose();
                _connection?.Dispose();
                _connection = null;
            }
        }

        private sealed class Connection : IDisposable
        {
            public IWebSocketClient WebSocket { get; }

            /// <summary>
            ///     This is a fix for the ClientWebSocket being garbage and aborting itself on a cancelled ReceiveAsync (and possibly SendAsync)
            ///     rendering us unable to close the connection gracefully.
            ///     1. We create an infinite task that runs alongside the Send/ReceiveAsync() tasks and pass it the actual cancellation token just to signal cancellation.
            ///     2. We pass the Send/ReceiveAsync() task an essentially bogus cancellation token that gets cancelled when we close the connection,
            ///        allowing us to gracefully close and then have the websocket abort or whatever as we don't care about the state of it anymore.
            /// </summary>
            public Cts LimboCts { get; }

            /// <summary>
            ///     Owned by the connection, as a receive that was cancelled keeps the buffer until the connection is gone.
            /// </summary>
            public byte[] ReceiveBuffer { get; }

            public Connection(IWebSocketClient webSocket)
            {
                WebSocket = webSocket;
                LimboCts = new Cts();
                ReceiveBuffer = new byte[ReceiveBufferSize];
            }

            public void Dispose()
            {
                LimboCts.Cancel();
                LimboCts.Dispose();
                WebSocket.Dispose();
            }
        }
    }
}
