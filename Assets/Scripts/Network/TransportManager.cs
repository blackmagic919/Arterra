using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Arterra.Core.Network.Service;
using LiteNetLib;
using UnityEngine;

namespace Arterra.Core.Network {
    /// <summary>Reliable game traffic on the same UDP socket used for NAT introduction.</summary>
    public sealed partial class TransportManager {
        public static TransportManager Instance { get; } = new();
        private const int PollIntervalMilliseconds = 5;
        private NetManager driver;
        private readonly List<NetPeer> peers = new();
        private volatile NetPeer server;
        private volatile IReadOnlyList<NetPeer> peerSnapshot = Array.Empty<NetPeer>();
        private readonly ConcurrentDictionary<NetPeer, Guid> connectedUsers = new();
        private TaskCompletionSource<int> connected;
        private volatile int generation;
        private volatile bool isStarted, isRunning, isServer;
        private volatile uint sessionVersion;
        private readonly ConcurrentQueue<Action> commands = new();
        private readonly AutoResetEvent wakeWorker = new(false);
        private Thread worker;
        private SynchronizationContext unityContext;
        private bool exitWorker;

        public bool IsRunning { get => isRunning; private set => isRunning = value; }
        public bool IsStarted => isStarted;
        public bool IsServer { get => isServer; private set => isServer = value; }
        public uint SessionVersion { get => sessionVersion; private set => sessionVersion = value; }
        public NetPeer Server => server;
        public event Action<NetPeer> PeerDisconnected;
        public event Action<Exception> Stopped;
        public IReadOnlyList<NetPeer> Peers => peerSnapshot;

        private TransportManager() { }

        internal void Initialize() {
            unityContext = SynchronizationContext.Current
                ?? throw new InvalidOperationException("Initialize transport on Unity's main thread.");
            registrations.Clear();
            if (worker == null) {
                exitWorker = false;
                worker = new Thread(RunWorker) { IsBackground = true, Name = "Arterra Transport" };
                worker.Start();
                Application.quitting += OnQuit;
            }
            Post(InitializeEvents);
        }

        private void Post(Action command) {
            commands.Enqueue(command);
            wakeWorker.Set();
        }

        private void PostToUnity(Action callback) => unityContext.Post(_ => callback(), null);

        private void RunWorker() {
            while (!exitWorker) {
                int count = commands.Count;
                while (count-- > 0 && commands.TryDequeue(out var command)) {
                    try { command(); }
                    catch (Exception exception) { Fail(exception); }
                    if (exitWorker) return;
                }
                PollTransport();
                if (commands.IsEmpty) wakeWorker.WaitOne(IsStarted ? PollIntervalMilliseconds : Timeout.Infinite);
            }
        }

        internal async Task StartAsync(Guid sessionId, ConnectionTicket ticket, bool host, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var cancellation = timeout.Token.Register(() => Post(() => {
                if (!completion.TrySetCanceled()) return;
                if (ReferenceEquals(connected, completion)) Stop(null);
            }));
            Post(() => Start(sessionId, ticket, host, completion));
            int epoch = await completion.Task;
            if (epoch != generation) throw new OperationCanceledException("Transport stopped while connecting.");
        }

        private void Start(Guid sessionId, ConnectionTicket ticket, bool host, TaskCompletionSource<int> completion) {
            if (completion.Task.IsCompleted) return;
            if (IsStarted || ticket.ExpiresAt <= DateTimeOffset.UtcNow) {
                completion.TrySetException(new InvalidOperationException(IsStarted
                    ? "Transport already started." : "Connection ticket expired."));
                return;
            }
            ++generation;
            IsServer = host;
            if (!host) ++SessionVersion;
            connected = completion;

            var listener = new EventBasedNetListener();
            driver = new NetManager(listener) {
                IPv6Enabled = false, NatPunchEnabled = true, AutoRecycle = true, EnableStatistics = true,
                DisconnectTimeout = 10000
            };
            listener.PeerConnectedEvent += OnPeerConnected;
            listener.PeerDisconnectedEvent += OnPeerDisconnected;
            listener.DeliveryEvent += OnVariableDelivered;
            listener.ConnectionRequestEvent += OnConnectionRequest;
            listener.NetworkReceiveEvent += (peer, reader, channel, method) => {
                try {
                    if (peer == discoveryPeer) ReceiveDiscovery(reader.GetRemainingBytes());
                    else if (peers.Contains(peer)) ReceiveMessage(peer, reader, method);
                } catch (Exception exception) {
                    Debug.LogException(exception);
                    if (peer == discoveryPeer) Fail(exception);
                    else DisconnectPeer(peer, exception);
                }
            };
            listener.NetworkErrorEvent += (endpoint, error) => {
                Debug.LogWarning($"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff} UTC] [Network Transport] Socket error: {error}.");
                if (!IsServer && IsRunning) Fail(new System.Net.Sockets.SocketException((int)error));
            };

            try {
                if (!driver.Start()) throw new IOException("Could not bind the game UDP socket.");
                isStarted = true;
                // Uncomment and replace with this machine's Meshnet IPv4 address to override automatic selection.
                // LocalAddressOverride = "100.x.x.x";
                BeginDiscovery(sessionId, ticket);
            } catch (Exception exception) { Fail(exception); }
        }

        private void OnPeerConnected(NetPeer peer) {
            if (peer == discoveryPeer) { AuthenticateDiscovery(); return; }
            if (peer.Tag is not Guid userId || userId == Guid.Empty) { peer.Disconnect(); return; }
            if (!IsServer) {
                if (server != null && server != peer) { peer.Disconnect(); return; }
                server = peer;
            }
            peers.Add(peer);
            connectedUsers.TryAdd(peer, userId);
            peerSnapshot = peers.ToArray();
            if (!IsServer) IsRunning = true;
            RegisterPeer(peer);
            if (IsServer) return;

            ReportIntroduction(true);
            connected.TrySetResult(generation);
        }

        private void OnPeerDisconnected(NetPeer peer, DisconnectInfo info) {
            if (peer == discoveryPeer) {
                discoveryPeer = null;
                if (!IsServer && server != null) return; // Introduction finished; the game socket stays open.
                string detail = info.AdditionalData.AvailableBytes > 0
                    ? System.Text.Encoding.UTF8.GetString(info.AdditionalData.GetRemainingBytes()) : info.Reason.ToString();
                Fail(new IOException("Discovery connection ended: " + detail));
                return;
            }
            if (IsServer) ReportDeparture(peer);
            Exception reason = info.Reason == DisconnectReason.Timeout
                ? new TimeoutException("Connection to host timed out.")
                : new IOException($"Host disconnected: {info.Reason}.");
            RemovePeer(peer, reason);
        }

        public void Disconnect(NetPeer peer, Exception reason = null) {
            int epoch = generation;
            Post(() => {
                if (epoch == generation) DisconnectPeer(peer, reason);
            });
        }

        private void DisconnectPeer(NetPeer peer, Exception reason = null) {
            if (!IsStarted || !peers.Contains(peer)) return;
            if (IsServer) { ReportDeparture(peer); peer.Disconnect(); }
            RemovePeer(peer, reason ?? new IOException("Disconnected from host."));
        }

        private void RemovePeer(NetPeer peer, Exception reason) {
            peer.Tag = null;
            if (!peers.Remove(peer)) return; // An unsuccessful NAT candidate isn't a game connection.
            connectedUsers.TryRemove(peer, out _);
            peerSnapshot = peers.ToArray();
            if (!IsServer) { Fail(reason); return; }

            ForgetPeer(peer, new IOException("Peer disconnected."));
            // Run peer cleanup before the Stopped callback, even when Stop is already queued.
            PostToUnity(() => PeerDisconnected?.Invoke(peer));
        }

        public Task StopAsync() {
            if (worker == null) return Task.CompletedTask;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(() => Stop(null, completion));
            return completion.Task;
        }

        private void Stop(Exception reason, TaskCompletionSource<bool> completion = null, bool notifyUnity = true) {
            ++SessionVersion;
            int epoch = ++generation;
            IsRunning = false;
            connected?.TrySetCanceled();
            connected = null;
            driver?.Stop();
            driver = null;
            isStarted = false;
            foreach (var peer in peers) peer.Tag = null;
            peers.Clear();
            peerSnapshot = Array.Empty<NetPeer>();
            connectedUsers.Clear();
            server = null;
            IsServer = false;
            ResetDiscovery();
            ResetEvents(reason);
            if (!notifyUnity) return;
            PostToUnity(() => {
                try {
                    if (epoch == generation) Stopped?.Invoke(reason);
                } finally {
                    completion?.TrySetResult(true);
                }
            });
        }

        private void PollTransport() {
            if (!IsStarted) return;
            try {
                long pollStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                driver.PollEvents();
                if (!IsStarted) return;
                sendTiming.RecordPoll(pollStarted);
                driver.NatPunchModule.PollEvents();
                if (!IsStarted) return;
                ExpireIntroductions();
                if (IsRunning) UpdateEvents();
            } catch (Exception exception) { Fail(exception); }
        }

        private void Fail(Exception exception) {
            connected?.TrySetException(exception);
            Debug.LogException(exception);
            Stop(exception);
        }

        private void OnQuit() {
            Application.quitting -= OnQuit;
            Post(() => {
                try { Stop(null, notifyUnity: false); }
                finally { exitWorker = true; }
            });
            worker.Join();
            worker = null;
            Stopped?.Invoke(null);
        }
    }
}
