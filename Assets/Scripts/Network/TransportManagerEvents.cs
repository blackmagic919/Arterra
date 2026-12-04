using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteNetLib;
using LiteNetLib.Utils;
using Arterra.Core.Events;

namespace Arterra.Core.Network {
    /// <summary>A complete application message delivered by LiteNetLib.</summary>
    public readonly struct TransportEvent {
        public readonly NetPeer Peer;
        public readonly Guid ReferenceId;
        // Only requests carry MessageId; only replies carry ReplyTo. Ordinary events use zero.
        public readonly uint MessageId, ReplyTo;
        public readonly ushort EventId;
        public readonly byte[] Payload;
        internal TransportEvent(NetPeer peer, Guid referenceId, ushort eventId,
            uint messageId, uint replyTo, byte[] payload) {
            Peer = peer; ReferenceId = referenceId; EventId = eventId;
            MessageId = messageId; ReplyTo = replyTo; Payload = payload;
        }
    }

    public interface ITransportEventListener {
        // Default: deliver every event in reference order. Variables retain only the newest state.
        bool LatestOnly => false;
        // Temporary traffic diagnostics; absent for streams without gameplay events.
        Func<byte[], GameEvent?> GameEventTypeGetter => null;
        void OnEvent(TransportEvent message);
        void OnSubscribed(NetPeer peer) { }
    }

    public sealed partial class TransportManager {
        // Guid.Empty is reserved for transport subscription control.
        private const ushort Subscribe = 1, Unsubscribe = 2;
        private Dictionary<NetPeer, ConnectionControl> connections;
        private const int ReferenceIdBytes = 16;
        private const int ControlHeaderBytes = sizeof(uint) + sizeof(ushort);
        private const int DataHeaderBytes = ControlHeaderBytes + sizeof(uint) + sizeof(byte);
        private enum MessageKind : byte { Event, Request, Reply }
        private enum DeliveryMode { All, LatestPending, LatestAfterAck }
        // Keep overflow here, where variable updates can still be replaced. A fragmented
        // message is submitted whole, so it may temporarily exceed this soft queue limit.
        private const int MaxQueuedPackets = 1024;
        public static readonly TimeSpan DefaultEventTimeout = TimeSpan.FromSeconds(60);
        private Dictionary<Guid, ReferenceCommunication> references;
        private Dictionary<(NetPeer, uint), EventRequest> requests;
        // These are published handles for Unity callers. The worker owns the protocol dictionaries.
        private readonly ConcurrentDictionary<Guid, ListenerRegistration> registrations = new();
        private readonly ConcurrentDictionary<(NetPeer, Guid), byte> subscriptions = new();
        private readonly object submission = new();
        private int nextMessageId;
        private readonly NetDataWriter messageWriter = new();
        private readonly List<ReferenceCommunication> sendReferences = new();
        private SendTiming sendTiming;

        private void InitializeEvents() {
            references = new();
            requests = new();
            connections = new();
            subscriptions.Clear();
            sendTiming = default;
            ++SessionVersion;
        }

        /// <summary>One listener per reference, regardless of the listener's value type.</summary>
        public void Register(Guid referenceId, ITransportEventListener listener) {
            if (referenceId == Guid.Empty) throw new ArgumentException("Reference ID zero is reserved for transport control.", nameof(referenceId));
            if (listener == null) throw new ArgumentNullException(nameof(listener));
            var registration = new ListenerRegistration(listener);
            lock (submission) {
                if (!registrations.TryAdd(referenceId, registration))
                    throw new InvalidOperationException($"Reference {referenceId} is already registered.");
                Post(() => RegisterReference(referenceId, registration));
            }
        }

        private void RegisterReference(Guid referenceId, ListenerRegistration registration) {
            references.TryGetValue(referenceId, out var previous);
            references[referenceId] = new ReferenceCommunication(registration, previous?.Peers);
            if (!IsRunning) return;
            foreach (var peer in peers) {
                AnnounceReference(peer, referenceId);
                if (IsServer && IsSubscribed(peer, referenceId)) NotifySubscribed(peer, referenceId, registration);
            }
        }

        private void RegisterPeer(NetPeer peer) {
            connections.Add(peer, new ConnectionControl());
            foreach (var pair in references)
                if (pair.Value.Listener != null) AnnounceReference(peer, pair.Key);
        }

        private void AnnounceReference(NetPeer peer, Guid referenceId) {
            var connection = connections[peer];
            var reference = references[referenceId];
            var state = reference.GetPipeline(peer);
            if (state.RemoteStreamId != 0 && state.RemoteLatestOnly != reference.Registration.LatestOnly)
                throw new InvalidDataException("Reference ordering policies disagree.");
            if (state.ReceiveStreamId == 0) {
                // Never reuse a stream ID within a connection, even after unregistering.
                state.ReceiveStreamId = checked(++connection.NextStreamId);
                connection.Receivers.Add(state.ReceiveStreamId, referenceId);
            }
            SendSubscription(peer, referenceId, Subscribe, state.ReceiveStreamId, reference.Registration.LatestOnly, state.RemoteStreamId);
        }

        private void SendSubscription(NetPeer peer, Guid referenceId, ushort operation, uint receiveStreamId, bool latestOnly = false, uint acknowledgedStreamId = 0) {
            var writer = new NetDataWriter();
            writer.Put(referenceId);
            writer.Put(receiveStreamId);
            writer.Put(latestOnly);
            writer.Put(acknowledgedStreamId);
            EnqueueEvent(peer, new OutgoingEvent(Guid.Empty, null, MessageKind.Event, 0, DeliveryMode.All,
                requiresSubscription: false, EventDeadline(), (operation, writer.CopyData())));
        }

        public bool IsSubscribed(NetPeer peer, Guid referenceId) => subscriptions.ContainsKey((peer, referenceId));

        private void NotifySubscribed(NetPeer peer, Guid referenceId, ListenerRegistration registration) {
            int epoch = generation;
            PostToUnity(() => {
                if (epoch == generation && IsCurrentRegistration(referenceId, registration) && IsSubscribed(peer, referenceId))
                    registration.Listener.OnSubscribed(peer);
            });
        }

        private bool IsCurrentRegistration(Guid referenceId, ListenerRegistration registration) =>
            registrations.TryGetValue(referenceId, out var current) && ReferenceEquals(current, registration);

        private void ReceiveSubscription(TransportEvent message) {
            if (message.ReplyTo != 0 || message.Payload.Length != ReferenceIdBytes + 2 * sizeof(uint) + sizeof(byte)
                || (message.EventId != Subscribe && message.EventId != Unsubscribe))
                throw new InvalidDataException("Invalid subscription control message.");
            var reader = new NetDataReader(message.Payload);
            var referenceId = reader.GetGuid();
            uint receiveStreamId = reader.GetUInt();
            bool latestOnly = reader.GetBool();
            uint acknowledgedStreamId = reader.GetUInt();
            if (referenceId == Guid.Empty || receiveStreamId == 0)
                throw new InvalidDataException("Invalid reference registration.");

            references.TryGetValue(referenceId, out var reference);
            PeerPipeline state = null;
            reference?.Peers.TryGetValue(message.Peer, out state);
            if (message.EventId == Unsubscribe) {
                if (state == null || state.RemoteStreamId != receiveStreamId) return;
                subscriptions.TryRemove((message.Peer, referenceId), out _);
                state.CancelSubscriptionDeliveries();
                if (state.ReceiveStreamId != 0 && acknowledgedStreamId != state.ReceiveStreamId) {
                    state.RemoteStreamId = 0;
                    state.RemoteReady = false;
                    return;
                }
                if (state.ReceiveStreamId != 0)
                    SendSubscription(message.Peer, referenceId, Unsubscribe, state.ReceiveStreamId, acknowledgedStreamId: state.RemoteStreamId);
                ForgetReference(message.Peer, referenceId);
                return;
            }

            // A reply to a registration already removed locally must not recreate its state.
            if (reference?.Listener == null && acknowledgedStreamId != 0) return;
            if (reference == null) references.Add(referenceId, reference = new ReferenceCommunication());
            state ??= reference.GetPipeline(message.Peer);
            bool ready = state.ReceiveStreamId != 0 && acknowledgedStreamId == state.ReceiveStreamId;
            if (state.RemoteStreamId == receiveStreamId) {
                state.RemoteReady |= ready;
                return;
            }
            // A new destination lifetime cannot inherit previously queued sends or sequence numbers.
            if (state.RemoteReady) {
                state.CancelOutgoing();
                CancelReferenceRequests(message.Peer, referenceId);
                state.NextSendSequence = 0;
            }
            state.RemoteStreamId = receiveStreamId;
            subscriptions.TryAdd((message.Peer, referenceId), 0);
            state.RemoteReady = ready;
            state.RemoteLatestOnly = latestOnly;
            if (reference.Listener == null) return;
            AnnounceReference(message.Peer, referenceId);
            if (IsServer) NotifySubscribed(message.Peer, referenceId, reference.Registration);
        }

        public void Unregister(Guid referenceId, ITransportEventListener listener) {
            lock (submission) {
                if (!registrations.TryGetValue(referenceId, out var registration) || !ReferenceEquals(registration.Listener, listener)) return;
                registrations.TryRemove(referenceId, out _);
                Post(() => UnregisterReference(referenceId, registration));
            }
        }

        private void UnregisterReference(Guid referenceId, ListenerRegistration registration) {
            if (!references.TryGetValue(referenceId, out var reference) || !ReferenceEquals(reference.Registration, registration)) return;
            foreach (var pair in new List<KeyValuePair<NetPeer, PeerPipeline>>(reference.Peers)) {
                var pipeline = pair.Value;
                if (IsRunning && pipeline.ReceiveStreamId != 0)
                    SendSubscription(pair.Key, referenceId, Unsubscribe, pipeline.ReceiveStreamId, acknowledgedStreamId: pipeline.RemoteStreamId);
                ForgetReference(pair.Key, referenceId);
            }
            references.Remove(referenceId);
        }

        private void CancelReferenceRequests(NetPeer peer, Guid referenceId) {
            foreach (var pair in new List<KeyValuePair<(NetPeer, uint), EventRequest>>(requests)) {
                if (pair.Key.Item1 != peer || pair.Value.ReferenceId != referenceId) continue;
                pair.Value.Response.TrySetException(new ObjectDisposedException($"Reference {referenceId}"));
                requests.Remove(pair.Key);
            }
        }

        private void ForgetReference(NetPeer peer, Guid referenceId) {
            subscriptions.TryRemove((peer, referenceId), out _);
            var reference = references[referenceId];
            if (reference.Peers.Remove(peer, out var pipeline)) {
                connections[peer].Receivers.Remove(pipeline.ReceiveStreamId);
                pipeline.Clear();
            }
            CancelReferenceRequests(peer, referenceId);
            if (reference.Listener == null && reference.Peers.Count == 0) references.Remove(referenceId);
        }

        /// <summary>Queue a complete event. LiteNetLib owns fragmentation and packet delivery.</summary>
        public uint SendEvent(NetPeer peer, Guid referenceId, ushort eventId,
            byte[] payload, uint replyTo = 0, bool waitForDelivery = false, bool coalescePending = false) {
            return QueueEvent(peer, referenceId, (eventId, payload), replyTo,
                GetDeliveryMode(waitForDelivery, coalescePending));
        }

        /// <summary>Queue a transient delivery, discarded if the peer is no longer subscribed when drained.</summary>
        public uint SendToSubscriber(NetPeer peer, Guid referenceId, ushort eventId, byte[] payload,
            bool waitForDelivery = false, bool coalescePending = false) {
            return QueueEvent(peer, referenceId, (eventId, payload), 0,
                GetDeliveryMode(waitForDelivery, coalescePending), requiresSubscription: true);
        }

        /// <summary>Prepare a subscriber delivery on the transport worker when it can be sent. Cleanup is worker-safe too.</summary>
        public uint SendToSubscriber(NetPeer peer, Guid referenceId, ushort eventId, Func<byte[]> getMessage,
            bool waitForDelivery = false, bool coalescePending = false, Action abandoned = null) =>
            SendToSubscriber(peer, referenceId, eventId, AsAsyncPayload(getMessage), waitForDelivery, coalescePending, abandoned);

        public uint SendToSubscriber(NetPeer peer, Guid referenceId, ushort eventId, Func<ValueTask<byte[]>> getMessage,
            bool waitForDelivery = false, bool coalescePending = false, Action abandoned = null) =>
            QueueEvent(peer, referenceId, (eventId, null), 0, GetDeliveryMode(waitForDelivery, coalescePending),
                requiresSubscription: true, deferred: new DeferredPayload(getMessage, abandoned));

        /// <summary>Encode on submission, after coalescing and delivery gates. Capture values safe to read then.</summary>
        public uint SendEvent(NetPeer peer, Guid referenceId, ushort eventId,
            Func<byte[]> getMessage, uint replyTo = 0, bool waitForDelivery = false, bool coalescePending = false,
            Action abandoned = null, CancellationToken token = default, ushort failureEventId = 0) =>
            SendEvent(peer, referenceId, eventId, AsAsyncPayload(getMessage),
                replyTo, waitForDelivery, coalescePending, abandoned, token, failureEventId);

        /// <summary>The worker waits for the payload before sending. Callbacks must work without Unity or transport dispatch.</summary>
        public uint SendEvent(NetPeer peer, Guid referenceId, ushort eventId,
            Func<ValueTask<byte[]>> getMessage, uint replyTo = 0, bool waitForDelivery = false, bool coalescePending = false,
            Action abandoned = null, CancellationToken token = default, ushort failureEventId = 0) =>
            QueueEvent(peer, referenceId, (eventId, null), replyTo, GetDeliveryMode(waitForDelivery, coalescePending),
                isCanceled: token.CanBeCanceled ? () => token.IsCancellationRequested : null,
                deferred: new DeferredPayload(getMessage, abandoned, failureEventId));

        private static Func<ValueTask<byte[]>> AsAsyncPayload(Func<byte[]> getMessage) {
            if (getMessage == null) throw new ArgumentNullException(nameof(getMessage));
            return () => new ValueTask<byte[]>(getMessage());
        }

        public void Broadcast(Guid referenceId, ushort eventId, byte[] payload,
            NetPeer replyPeer = default, uint replyTo = 0, bool waitForDelivery = false, bool coalescePending = false) {
            if (!IsServer) throw new InvalidOperationException("Only the server can broadcast to its peers.");
            QueueEvent(replyPeer, referenceId, (eventId, payload), replyTo,
                GetDeliveryMode(waitForDelivery, coalescePending), broadcast: true);
        }

        /// <summary>Await a correlated reply. Cancellation stops waiting; it does not undo remote execution.</summary>
        public async Task<TransportEvent> RequestEventAsync(NetPeer peer, Guid referenceId,
            ushort eventId, byte[] payload, CancellationToken token = default, TimeSpan? timeout = null,
            Action<TransportEvent> responseReceived = null) {
            token.ThrowIfCancellationRequested();
            var duration = timeout ?? DefaultEventTimeout;
            ValidateTimeout(duration);
            var request = new EventRequest(referenceId, responseReceived);
            uint id = QueueEvent(peer, referenceId, (eventId, payload), 0, DeliveryMode.All,
                request: request, isCanceled: () => token.IsCancellationRequested || request.Response.Task.IsCompleted);
            var key = (peer, id);
            using var timer = new CancellationTokenSource();
            try {
                using var cancellation = token.Register(() => request.Response.TrySetCanceled());
                var delay = Task.Delay(duration, timer.Token);

                if (await Task.WhenAny(request.Response.Task, delay) != request.Response.Task && request.Response.TrySetCanceled())
                    throw new TimeoutException($"Event request for reference {referenceId} timed out.");
                return await request.Response.Task;
            } finally {
                timer.Cancel();
                Post(() => {
                    if (requests.TryGetValue(key, out var current) && ReferenceEquals(current, request))
                        requests.Remove(key);
                });
            }
        }

        private static void ValidateTimeout(TimeSpan duration) {
            if (duration.TotalMilliseconds < 1 || duration.TotalMilliseconds > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(duration));
        }

        private static DeliveryMode GetDeliveryMode(bool waitForDelivery, bool coalescePending) =>
            waitForDelivery ? DeliveryMode.LatestAfterAck : coalescePending ? DeliveryMode.LatestPending : DeliveryMode.All;

        private uint QueueEvent(NetPeer peer, Guid referenceId, (ushort EventId, byte[] Bytes) payload,
            uint replyTo, DeliveryMode delivery, bool broadcast = false, bool requiresSubscription = false,
            EventRequest request = null, Func<bool> isCanceled = null, DeferredPayload deferred = null) {
            if (delivery != DeliveryMode.All && replyTo != 0)
                throw new ArgumentException("Correlated replies cannot be replaced.", nameof(delivery));
            int epoch = generation;
            if (!IsRunning) throw new InvalidOperationException("Peer is not connected.");
            if (payload.EventId == 0) throw new ArgumentOutOfRangeException(nameof(payload), "Event ID zero is reserved.");
            if (payload.Bytes == null && deferred == null) throw new ArgumentNullException(nameof(payload));
            if (payload.Bytes != null) payload.Bytes = (byte[])payload.Bytes.Clone();
            uint id;
            do { id = unchecked((uint)Interlocked.Increment(ref nextMessageId)); } while (id == 0);
            var kind = request != null ? MessageKind.Request : replyTo != 0 ? MessageKind.Reply : MessageKind.Event;
            lock (submission) {
                registrations.TryGetValue(referenceId, out var sender);
                var message = new OutgoingEvent(referenceId, sender, kind, request != null ? id : replyTo,
                    delivery, requiresSubscription, EventDeadline(), payload, isCanceled, deferred);
                Post(() => QueueOutgoing(peer, message, epoch, request, broadcast));
            }
            return id;
        }

        private static long EventDeadline() => Stopwatch.GetTimestamp() + (long)(DefaultEventTimeout.TotalSeconds * Stopwatch.Frequency);

        private void QueueOutgoing(NetPeer peer, OutgoingEvent message, int epoch, EventRequest request, bool broadcast) {
            if (epoch != generation || !IsRunning || message.IsCanceled
                || !IsCurrentSender(message) || (!broadcast && !peers.Contains(peer))) {
                message.Cancel();
                request?.Response.TrySetException(new IOException("The connection or reference is no longer active."));
                return;
            }
            if (request != null) requests.Add((peer, message.CorrelationId), request);
            if (!broadcast) {
                EnqueueEvent(peer, message);
                return;
            }
            if (!IsServer) return;
            foreach (var recipient in peers) {
                bool isReply = recipient == peer && message.Kind == MessageKind.Reply;
                if (!isReply && !IsSubscribed(recipient, message.ReferenceId)) continue;
                EnqueueEvent(recipient, message.ForBroadcastRecipient(isReply));
            }
        }

        private bool IsCurrentSender(OutgoingEvent message) => message.ReferenceId == Guid.Empty
            || (references.TryGetValue(message.ReferenceId, out var reference)
                && message.Sender != null && ReferenceEquals(reference.Registration, message.Sender)
                && IsCurrentRegistration(message.ReferenceId, message.Sender));

        private void EnqueueEvent(NetPeer peer, OutgoingEvent message) {
            if (message.ReferenceId == Guid.Empty) {
                connections[peer].Control.Enqueue(message);
                return;
            }
            var reference = references[message.ReferenceId];
            reference.Peers.TryGetValue(peer, out var pipeline);
            // Recheck on the transport tick: unsubscribe may have arrived after the producer queued this delivery.
            if (message.RequiresSubscription && (pipeline == null || pipeline.RemoteStreamId == 0)) {
                message.Cancel();
                return;
            }
            if (pipeline == null) {
                AnnounceReference(peer, message.ReferenceId);
                pipeline = reference.Peers[peer];
            }
            pipeline.Enqueue(message);
        }

        private void OnVariableDelivered(NetPeer peer, object userData) {
            if (userData is ValueTuple<PeerPipeline, OutgoingEvent> receipt) receipt.Item1.Delivered(receipt.Item2);
        }

        private void UpdateEvents() {
            if (connections.Count == 0) return;
            long started = Stopwatch.GetTimestamp();
            NetPeer sendingPeer = null;
            try {
                foreach (var pair in connections) {
                    sendingPeer = pair.Key;
                    while (pair.Value.Control.TryPeek(out var message)) {
                        if (!SendMessage(sendingPeer, message)) break;
                        pair.Value.Control.Dequeue();
                    }
                }
                sendReferences.Clear();
                sendReferences.AddRange(references.Values);
                foreach (var pair in connections) {
                    sendingPeer = pair.Key;
                    bool progressed;
                    do {
                        progressed = false;
                        int start = pair.Value.NextReference;
                        for (int i = 0; i < sendReferences.Count; i++) {
                            int index = (start + i) % sendReferences.Count;
                            if (!sendReferences[index].Peers.TryGetValue(sendingPeer, out var pipeline)) continue;
                            if (!pipeline.TrySendNext(this, sendingPeer)) continue;

                            // Resume after the last successful submission when capacity returns.
                            pair.Value.NextReference = (index + 1) % sendReferences.Count;
                            progressed = true;
                        }
                    } while (progressed && sendingPeer.GetPacketsCountInReliableQueue(false) < MaxQueuedPackets);
                }
            } catch (IOException exception) {
                UnityEngine.Debug.LogException(exception);
                DisconnectPeer(sendingPeer, exception);
            } finally {
                sendReferences.Clear();
                sendTiming.Record(started, peers);
            }
        }

        private bool SendMessage(NetPeer peer, OutgoingEvent message, PeerPipeline pipeline = null) {
            if (Stopwatch.GetTimestamp() >= message.Deadline)
                throw new IOException($"Outgoing event {message.Payload.EventId}, correlation {message.CorrelationId}, reference {message.ReferenceId} to {peer} expired before submission (remoteReady={pipeline?.RemoteReady}).");
            if (pipeline != null && !pipeline.RemoteReady) {
                sendTiming.registrationBlocks++;
                return false;
            }
            bool ordered = pipeline == null;
            var delivery = ordered ? DeliveryMethod.ReliableOrdered : DeliveryMethod.ReliableUnordered;
            int queued = peer.GetPacketsCountInReliableQueue(ordered);
            if (queued >= MaxQueuedPackets) {
                sendTiming.capacityBlocks++;
                return false;
            }

            message.PreparePayload();
            if (message.IsCanceled || !IsCurrentSender(message)) {
                message.Cancel();
                return true;
            }

            messageWriter.Reset();
            messageWriter.Put(pipeline?.RemoteStreamId ?? 0);
            if (pipeline != null) messageWriter.Put(pipeline.NextSendSequence);
            var (eventId, bytes) = message.Payload;
            messageWriter.Put(eventId);
            if (pipeline != null) {
                messageWriter.Put((byte)message.Kind);
                if (message.Kind != MessageKind.Event)
                    messageWriter.Put(message.CorrelationId);
            }
            messageWriter.Put(bytes);
            if (pipeline != null && message.Delivery == DeliveryMode.LatestAfterAck) {
                peer.SendWithDeliveryEvent(messageWriter, delivery, (pipeline, message));
                pipeline.AwaitDelivery(message);
            } else peer.Send(messageWriter, delivery);
            if (pipeline != null) pipeline.NextSendSequence = unchecked(pipeline.NextSendSequence + 1);

            var gameEvent = message.Sender?.GameEventTypeGetter?.Invoke(bytes);
            sendTiming.Count(message.Sender?.Listener.GetType(), eventId, gameEvent, messageWriter.Length);
            return true;
        }

        private void ReceiveMessage(NetPeer peer, NetDataReader reader, DeliveryMethod delivery) {
            if (reader.AvailableBytes < ControlHeaderBytes)
                throw new InvalidDataException("Incomplete event header.");
            uint streamId = reader.GetUInt();
            if (streamId == 0) {
                if (delivery != DeliveryMethod.ReliableOrdered) throw new InvalidDataException("Control must be ordered.");
                ushort operation = reader.GetUShort();
                DispatchEvent(new TransportEvent(peer, Guid.Empty, operation, 0, 0, reader.GetRemainingBytes()));
                return;
            }
            if (delivery != DeliveryMethod.ReliableUnordered || reader.AvailableBytes < DataHeaderBytes - sizeof(uint))
                throw new InvalidDataException("Invalid reference data header.");
            uint sequence = reader.GetUInt();
            ushort eventId = reader.GetUShort();
            var kind = (MessageKind)reader.GetByte();
            if (eventId == 0 || kind > MessageKind.Reply)
                throw new InvalidDataException("Invalid event ID or message kind.");
            uint correlationId = 0;
            if (kind != MessageKind.Event) {
                if (reader.AvailableBytes < sizeof(uint) || (correlationId = reader.GetUInt()) == 0)
                    throw new InvalidDataException("Missing request/reply correlation ID.");
            }
            if (!connections.TryGetValue(peer, out var connection)
                || !connection.Receivers.TryGetValue(streamId, out var referenceId)
                || !references.TryGetValue(referenceId, out var reference) || reference.Listener == null
                || !reference.Peers.TryGetValue(peer, out var pipeline) || pipeline.ReceiveStreamId != streamId) return;

            bool isRequest = kind == MessageKind.Request;
            var message = new TransportEvent(peer, referenceId, eventId,
                isRequest ? correlationId : 0, kind == MessageKind.Reply ? correlationId : 0, reader.GetRemainingBytes());
            pipeline.Receive(this, reference.Registration.LatestOnly, sequence, message);
        }

        private void DispatchEvent(TransportEvent message, bool apply = true) {
            if (message.ReferenceId == Guid.Empty) {
                ReceiveSubscription(message);
                return;
            }
            var peer = message.Peer;
            requests.TryGetValue((peer, message.ReplyTo), out var request);
            // Ordinary writes/rejections have no correlation ID. Late replies to canceled
            // requests must not update a reference or revive the abandoned operation.
            if (message.ReplyTo != 0 && (request == null || request.ReplyQueued || request.Response.Task.IsCompleted)) return;
            if (request != null && request.ReferenceId != message.ReferenceId)
                throw new InvalidDataException("Reply targets the wrong reference.");
            if (request != null) request.ReplyQueued = true;
            references.TryGetValue(message.ReferenceId, out var reference);
            var registration = reference?.Registration;
            int epoch = generation;
            // Apply state before waking a caller awaiting this response.
            PostToUnity(() => {
                if (epoch != generation || !connectedUsers.ContainsKey(peer)
                    || !IsCurrentRegistration(message.ReferenceId, registration)
                    || request?.Response.Task.IsCompleted == true) return;
                try {
                    request?.ResponseReceived?.Invoke(message);
                    if (apply && IsCurrentRegistration(message.ReferenceId, registration)) registration.Listener.OnEvent(message);
                    request?.Response.TrySetResult(message);
                } catch (Exception exception) {
                    request?.Response.TrySetException(exception);
                    UnityEngine.Debug.LogException(exception);
                }
            });
        }

        private void ForgetPeer(NetPeer peer, Exception reason) {
            connections.Remove(peer);
            foreach (var pair in new List<KeyValuePair<Guid, ReferenceCommunication>>(references)) {
                subscriptions.TryRemove((peer, pair.Key), out _);
                if (pair.Value.Peers.Remove(peer, out var pipeline)) pipeline.Clear();
                if (pair.Value.Listener == null && pair.Value.Peers.Count == 0) references.Remove(pair.Key);
            }
            foreach (var pair in new List<KeyValuePair<(NetPeer, uint), EventRequest>>(requests)) {
                if (pair.Key.Item1 != peer) continue;
                pair.Value.Response.TrySetException(reason);
                requests.Remove(pair.Key);
            }
        }

        private void ResetEvents(Exception reason) {
            if (references == null) return;
            foreach (var request in requests.Values) {
                if (reason == null) request.Response.TrySetCanceled();
                else request.Response.TrySetException(reason);
            }
            requests.Clear();
            connections.Clear();
            subscriptions.Clear();
            foreach (var pair in new List<KeyValuePair<Guid, ReferenceCommunication>>(references)) {
                foreach (var pipeline in pair.Value.Peers.Values) pipeline.Clear();
                pair.Value.Peers.Clear();
                if (pair.Value.Listener == null) references.Remove(pair.Key);
            }
            sendTiming = default;
        }

        // Aggregate once per second; this measures polling, payload preparation and submission,
        // not LiteNetLib's background retransmissions or network delivery latency.
        private struct SendTiming {
            private long bytes;
            private int messages;
            public long registrationBlocks, capacityBlocks;
            private long windowStart, totalTicks, peakTicks;
            private long lastPollStart, pollTicks, peakPollTicks, peakPollGap;
            private int polls;
            private Dictionary<NetPeer, (int Queue, long Sent, long Received, long BytesSent, long BytesReceived, long Loss)> peerSamples;
            private Dictionary<(Type Type, ushort Event, GameEvent? GameEvent), (long Bytes, int Messages)> composition;

            public void RecordPoll(long started) {
                long elapsed = Stopwatch.GetTimestamp() - started;
                if (lastPollStart != 0) peakPollGap = Math.Max(peakPollGap, started - lastPollStart);
                lastPollStart = started;
                pollTicks += elapsed;
                peakPollTicks = Math.Max(peakPollTicks, elapsed);
                polls++;
            }

            public void Count(Type type, ushort eventId, GameEvent? gameEvent, int length) {
                bytes += length;
                messages++;
                composition ??= new();
                var key = (type, eventId, gameEvent);
                composition.TryGetValue(key, out var count);
                composition[key] = (count.Bytes + length, count.Messages + 1);
            }

            public void Record(long started, List<NetPeer> peers) {
                long now = Stopwatch.GetTimestamp();
                long elapsed = now - started;
                if (windowStart == 0) windowStart = started;
                totalTicks += elapsed;
                peakTicks = Math.Max(peakTicks, elapsed);
                if (now - windowStart < Stopwatch.Frequency) return;

                if (messages > 0 || peers.Count > 0) {
                    double milliseconds = 1000.0 / Stopwatch.Frequency;
                    var breakdown = new StringBuilder();
                    breakdown.Append($"\n  Submission blocked attempts: registration={registrationBlocks}, reliable queue capacity={capacityBlocks} (attempt counts, not unique messages).");
                    breakdown.Append($"\n  PollEvents: {polls} calls, {pollTicks * milliseconds:F2} ms total, {peakPollTicks * milliseconds:F2} ms peak/call, {peakPollGap * milliseconds:F2} ms maximum start-to-start gap.");
                    peerSamples ??= new();
                    foreach (var peer in new List<NetPeer>(peerSamples.Keys))
                        if (!peers.Contains(peer)) peerSamples.Remove(peer);

                    foreach (var peer in peers) {
                        var stats = peer.Statistics;
                        var current = (Queue: peer.GetPacketsCountInReliableQueue(false),
                            Sent: stats.PacketsSent, Received: stats.PacketsReceived,
                            BytesSent: stats.BytesSent, BytesReceived: stats.BytesReceived, Loss: stats.PacketLoss);
                        bool sampled = peerSamples.TryGetValue(peer, out var previous);
                        string interval = sampled ? "since previous log" : "since connection (first sample)";
                        breakdown.Append($"\n  Peer {peer}: {current.Queue} packets waiting in LiteNetLib's ReliableUnordered queue (change {current.Queue - previous.Queue:+0;-0;0}); RTT {peer.RoundTripTime} ms; ordered control queue={peer.GetPacketsCountInReliableQueue(true)}.");
                        breakdown.Append($"\n    LiteNetLib {interval}: sent {current.Sent - previous.Sent} packets / {(current.BytesSent - previous.BytesSent) / 1048576.0:F3} MiB; received {current.Received - previous.Received} packets / {(current.BytesReceived - previous.BytesReceived) / 1048576.0:F3} MiB; loss counter +{current.Loss - previous.Loss}.");
                        peerSamples[peer] = current;
                    }

                    var entries = composition == null
                        ? new List<KeyValuePair<(Type Type, ushort Event, GameEvent? GameEvent), (long Bytes, int Messages)>>()
                        : new List<KeyValuePair<(Type Type, ushort Event, GameEvent? GameEvent), (long Bytes, int Messages)>>(composition);
                    entries.Sort((a, b) => b.Value.Bytes.CompareTo(a.Value.Bytes));
                    foreach (var entry in entries) {
                        var count = entry.Value;
                        string gameEvent = entry.Key.GameEvent.HasValue ? $" [{entry.Key.GameEvent.Value}]" : "";
                        breakdown.Append($"\n  {TypeLabel(entry.Key.Type)} event {entry.Key.Event}{gameEvent}: {count.Bytes / 1048576.0:F3} MiB ({100.0 * count.Bytes / bytes:F1}%), {count.Messages} messages, {count.Bytes / count.Messages} B/message");
                    }
                    UnityEngine.Debug.Log($"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff} UTC] [Network Transport] Outgoing work over {(now - windowStart) * milliseconds:F0} ms: {totalTicks * milliseconds:F2} ms total, {peakTicks * milliseconds:F2} ms peak/update; {messages} messages, {bytes / 1048576.0:F2} MiB submitted.{breakdown}");
                }
                composition?.Clear();
                this = new SendTiming { composition = composition, peerSamples = peerSamples, lastPollStart = lastPollStart };
            }

            private static string TypeLabel(Type type) {
                if (type == null) return "Control/unregistered";
                if (!type.IsGenericType) return type.Name;
                var arguments = Array.ConvertAll(type.GetGenericArguments(), TypeLabel);
                return type.Name.Split('`')[0] + "<" + string.Join(",", arguments) + ">";
            }
        }

        private sealed class ListenerRegistration {
            public readonly ITransportEventListener Listener;
            public readonly bool LatestOnly;
            public readonly Func<byte[], GameEvent?> GameEventTypeGetter;

            public ListenerRegistration(ITransportEventListener listener) {
                Listener = listener;
                LatestOnly = listener.LatestOnly;
                GameEventTypeGetter = listener.GameEventTypeGetter;
            }
        }

        private sealed class ReferenceCommunication {
            public readonly ListenerRegistration Registration;
            public ITransportEventListener Listener => Registration?.Listener;
            public readonly Dictionary<NetPeer, PeerPipeline> Peers;

            public ReferenceCommunication(ListenerRegistration registration = null, Dictionary<NetPeer, PeerPipeline> peers = null) {
                Registration = registration;
                Peers = peers ?? new();
            }

            public PeerPipeline GetPipeline(NetPeer peer) {
                if (!Peers.TryGetValue(peer, out var pipeline)) Peers.Add(peer, pipeline = new PeerPipeline());
                return pipeline;
            }
        }

        private sealed class ConnectionControl {
            public uint NextStreamId;
            public readonly Dictionary<uint, Guid> Receivers = new();
            public int NextReference;
            public readonly Queue<OutgoingEvent> Control = new();
        }

        private sealed class PeerPipeline {
            public uint ReceiveStreamId, RemoteStreamId;
            public uint NextSendSequence;
            private uint nextReceiveSequence;
            // The peer must confirm our current registration before queued data can leave.
            public bool RemoteLatestOnly, RemoteReady;
            private Dictionary<uint, TransportEvent> buffered;
            private readonly Queue<OutgoingEvent> outgoing = new();
            private OutgoingEvent queuedLatest, awaitingDelivery, waitingLatest;

            public void Enqueue(OutgoingEvent message) {
                if (message.Delivery == DeliveryMode.LatestAfterAck && awaitingDelivery != null) {
                    waitingLatest?.Cancel();
                    waitingLatest = message;
                    return;
                }
                if (message.Delivery != DeliveryMode.All) {
                    waitingLatest?.Cancel();
                    waitingLatest = null;
                    queuedLatest?.Cancel();
                    queuedLatest = message;
                }
                outgoing.Enqueue(message);
            }

            public void AwaitDelivery(OutgoingEvent message) => awaitingDelivery = message;

            public void Delivered(OutgoingEvent message) {
                if (awaitingDelivery != message) return;
                awaitingDelivery = null;
                var pending = waitingLatest;
                waitingLatest = null;
                if (pending != null) Enqueue(pending);
            }

            public bool TrySendNext(TransportManager transport, NetPeer peer) {
                while (outgoing.TryPeek(out var message)) {
                    if (message.IsCanceled || !transport.IsCurrentSender(message)) {
                        outgoing.Dequeue();
                        message.Cancel();
                        if (queuedLatest == message) queuedLatest = null;
                        continue;
                    }
                    if (!transport.SendMessage(peer, message, this)) return false;
                    outgoing.Dequeue();
                    if (queuedLatest == message) queuedLatest = null;
                    return true;
                }
                return false;
            }

            public void Receive(TransportManager transport, bool latestOnly, uint sequence, TransportEvent message) {
                bool fresh = unchecked((int)(sequence - nextReceiveSequence)) >= 0;
                if (latestOnly) {
                    bool isRequest = message.MessageId != 0;
                    if (fresh && !isRequest) nextReceiveSequence = unchecked(sequence + 1);
                    // Reads must be answered; stale replies resolve waiters without rolling back state.
                    transport.DispatchEvent(message, apply: fresh || isRequest);
                    return;
                }
                if (!fresh) return;
                buffered ??= new();
                buffered.TryAdd(sequence, message);
                while (buffered.Remove(nextReceiveSequence, out var next)) {
                    nextReceiveSequence = unchecked(nextReceiveSequence + 1);
                    transport.DispatchEvent(next);
                    if (!transport.references.TryGetValue(message.ReferenceId, out var reference)
                        || !reference.Peers.TryGetValue(message.Peer, out var current) || current != this) break;
                }
            }

            public void CancelSubscriptionDeliveries() {
                foreach (var message in outgoing)
                    if (message.RequiresSubscription) message.Cancel();
                if (queuedLatest?.RequiresSubscription == true) queuedLatest = null;
                if (waitingLatest?.RequiresSubscription == true) {
                    waitingLatest.Cancel();
                    waitingLatest = null;
                }
                if (awaitingDelivery?.RequiresSubscription == true) {
                    awaitingDelivery.Cancel();
                    Delivered(awaitingDelivery);
                }
            }

            public void CancelOutgoing() {
                while (outgoing.TryDequeue(out var message)) message.Cancel();
                awaitingDelivery?.Cancel();
                waitingLatest?.Cancel();
                queuedLatest = null;
                awaitingDelivery = null;
                waitingLatest = null;
            }

            public void Clear() {
                CancelOutgoing();
                buffered?.Clear();
            }
        }

        private sealed class EventRequest {
            public readonly Guid ReferenceId;
            public readonly Action<TransportEvent> ResponseReceived;
            public bool ReplyQueued;
            public readonly TaskCompletionSource<TransportEvent> Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public EventRequest(Guid referenceId, Action<TransportEvent> responseReceived) {
                ReferenceId = referenceId;
                ResponseReceived = responseReceived;
            }
        }

        private sealed class OutgoingEvent {
            public readonly Guid ReferenceId;
            public readonly ListenerRegistration Sender;
            public readonly MessageKind Kind;
            public readonly uint CorrelationId;
            public readonly DeliveryMode Delivery;
            public readonly bool RequiresSubscription;
            public readonly long Deadline;
            public (ushort EventId, byte[] Bytes) Payload { get; private set; }

            private readonly Func<bool> isCanceled;
            private DeferredPayload deferred;
            private bool canceled;
            public bool IsCanceled => canceled || isCanceled?.Invoke() == true;

            public OutgoingEvent(Guid referenceId, ListenerRegistration sender, MessageKind kind, uint correlationId,
                DeliveryMode delivery, bool requiresSubscription, long deadline, (ushort EventId, byte[] Bytes) payload,
                Func<bool> isCanceled = null, DeferredPayload deferred = null) {
                ReferenceId = referenceId;
                Sender = sender;
                Kind = kind;
                CorrelationId = correlationId;
                Delivery = delivery;
                RequiresSubscription = requiresSubscription;
                Deadline = deadline;
                Payload = payload;
                this.isCanceled = isCanceled;
                this.deferred = deferred;
            }

            public void PreparePayload() {
                if (deferred == null) return;
                Payload = deferred.Prepare(Payload.EventId);
                deferred = null;
            }

            public void Cancel() {
                canceled = true;
                var pending = deferred;
                deferred = null;
                pending?.Abandon();
            }

            // Broadcasts carry an eager payload. Recipients share its bytes but can cancel independently.
            public OutgoingEvent ForBroadcastRecipient(bool isReply) =>
                new(ReferenceId, Sender, isReply ? MessageKind.Reply : MessageKind.Event, isReply ? CorrelationId : 0,
                    Delivery, requiresSubscription: !isReply, Deadline, Payload);
        }

        private sealed class DeferredPayload {
            private readonly Func<ValueTask<byte[]>> getMessage;
            private Action abandon;
            private readonly ushort failureEventId;

            public DeferredPayload(Func<ValueTask<byte[]>> getMessage, Action abandon, ushort failureEventId = 0) {
                this.getMessage = getMessage ?? throw new ArgumentNullException(nameof(getMessage));
                this.abandon = abandon;
                this.failureEventId = failureEventId;
            }

            public (ushort EventId, byte[] Bytes) Prepare(ushort eventId) {
                try {
                    var work = getMessage();
                    // Keep send state on the dedicated worker even when the payload completes asynchronously.
                    var bytes = work.IsCompletedSuccessfully ? work.Result : work.AsTask().GetAwaiter().GetResult();
                    return (eventId, bytes ?? throw new InvalidDataException("Deferred event payload cannot be null."));
                } catch (Exception exception) when (failureEventId != 0) {
                    UnityEngine.Debug.LogException(exception);
                    Abandon();
                    return (failureEventId, Encoding.UTF8.GetBytes(exception.Message));
                }
            }

            public void Abandon() {
                var callback = abandon;
                abandon = null;
                try { callback?.Invoke(); }
                catch (Exception exception) { UnityEngine.Debug.LogException(exception); }
            }
        }
    }
}
