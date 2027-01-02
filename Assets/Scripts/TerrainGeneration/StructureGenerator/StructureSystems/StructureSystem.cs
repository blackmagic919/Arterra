using System.Collections.Generic;
using UnityEngine;
using Arterra.Configuration;
using Arterra.Data.Structure;
using Arterra.Utils;
using Unity.Mathematics;
using Arterra.Data.Structure.Jigsaw;
using Arterra.Core.Storage;
using static Arterra.Core.Storage.SharedResourceManager;

/// <summary>
/// Stores the static jigsaw-system topology used by the structure-system path shaders.
/// </summary>
public struct StructSystem {
    internal static int MaxStepCandidatesPerTip { get; private set; }
    internal static int MaxStructureSpan { get; private set; }
    internal static int MaxTransitionOffset { get; private set; }
    internal static int WalkCacheCoordinateLimit { get; private set; }

    ComputeBuffer StructureSystems;
    ComputeBuffer SystemStructures;
    ComputeBuffer StructurePorts;
    ComputeBuffer PortAllowedSockets;

    ComputeBuffer PortSocketOptions;
    ComputeBuffer SocketPortAtlas;
    ComputeBuffer TransitionDeltasAtlas;
    ComputeBuffer WalkPlacementLut;
    ComputeBuffer SocketPlacementLut;
    ComputeBuffer TerminalCapRanges;
    ComputeBuffer TerminalCapPlacementLut;
    ComputeBuffer ReachabilityBitmaps;

    private sealed class SystemAtlasBuilder
    {
        private readonly JigsawSystem system;
        private readonly Catalogue<StructureData> structureDictionary;
        private readonly List<JigsawSystem.SystemStructure> structures;
        private readonly List<StructurePort> structurePorts;
        private readonly List<uint> portAllowedSockets;
        private readonly List<PortSocketOption> portSocketOptions;
        private readonly List<SocketPortTransitions> socketPortAtlas;
        private readonly List<TransDeltas> transitionDeltasAtlas;
        private readonly List<uint> walkPlacementLut;
        private readonly List<uint> socketPlacementStarts;
        private readonly List<uint> socketPlacementIndices;
        private readonly List<int2> terminalCapRanges;
        private readonly List<uint> terminalPlacementStarts;
        private readonly List<uint> terminalPlacementIndices;

        private readonly Dictionary<string, int> socketNameIds = new();
        private readonly Dictionary<string, uint> socketFlags = new();
        private readonly Dictionary<(uint inputFace, int socketNameId), SocketPortTransitions> socketBuckets = new();

        private readonly List<JigsawSystem.JigsawStructure> sourceStructures;
        private readonly List<StructureAuthoring> authoredStructures = new();

        private int systemStructureStart;
        private int systemStructureEnd;
        public int MaxStepCandidatesPerTip { get; private set; }
        public int MaxStructureSpan { get; private set; }

        private readonly struct StructureAuthoring
        {
            public readonly JigsawSystem.JigsawStructure Source;
            public readonly StructureData.Settings Settings;
            public readonly JigsawSystem.JigsawSocket[] SocketsByFace;
            public readonly uint BasePorts;
            public readonly uint MaxY;
            public readonly uint MaxX;
            public readonly uint RotationCount;

            public StructureAuthoring(
                JigsawSystem.JigsawStructure source,
                StructureData.Settings settings,
                JigsawSystem.JigsawSocket[] socketsByFace,
                uint basePorts,
                uint maxY,
                uint maxX,
                uint rotationCount)
            {
                Source = source;
                Settings = settings;
                SocketsByFace = socketsByFace;
                BasePorts = basePorts;
                MaxY = maxY;
                MaxX = maxX;
                RotationCount = rotationCount;
            }
        }

        public SystemAtlasBuilder(
            JigsawSystem system,
            Catalogue<StructureData> structureDictionary,
            List<JigsawSystem.SystemStructure> structures,
            List<StructurePort> structurePorts,
            List<uint> portAllowedSockets,
            List<PortSocketOption> portSocketOptions,
            List<SocketPortTransitions> socketPortAtlas,
            List<TransDeltas> transitionDeltasAtlas,
            List<uint> walkPlacementLut = null,
            List<uint> socketPlacementStarts = null,
            List<uint> socketPlacementIndices = null,
            List<int2> terminalCapRanges = null,
            List<uint> terminalPlacementStarts = null,
            List<uint> terminalPlacementIndices = null)
        {
            this.system = system;
            this.structureDictionary = structureDictionary;
            this.structures = structures;
            this.structurePorts = structurePorts;
            this.portAllowedSockets = portAllowedSockets;
            this.portSocketOptions = portSocketOptions;
            this.socketPortAtlas = socketPortAtlas;
            this.transitionDeltasAtlas = transitionDeltasAtlas;
            this.walkPlacementLut = walkPlacementLut;
            this.socketPlacementStarts = socketPlacementStarts;
            this.socketPlacementIndices = socketPlacementIndices;
            this.terminalCapRanges = terminalCapRanges;
            this.terminalPlacementStarts = terminalPlacementStarts;
            this.terminalPlacementIndices = terminalPlacementIndices;
            sourceStructures = system.Structures.value ?? new List<JigsawSystem.JigsawStructure>();
            if (system.SocketClasses.value != null) {
                foreach (JigsawSystem.SocketClass socketClass in system.SocketClasses.value) {
                    if (!string.IsNullOrEmpty(socketClass.Name))
                        socketFlags[socketClass.Name] = (uint)socketClass.Flags;
                }
            }
        }

        private uint GetSocketFlags(string name) => socketFlags.TryGetValue(name, out uint flags) ? flags : 0u;

        public uint2 Build()
        {
            systemStructureStart = structures.Count;
            if (sourceStructures.Count == 0)
                return new uint2((uint)systemStructureStart, (uint)systemStructureStart);

            BuildStructureMetadata();
            systemStructureEnd = structures.Count;
            BuildTransitionAtlas();
            BuildPortAllowedSockets();
            return new uint2((uint)systemStructureStart, (uint)systemStructureEnd);
        }

        private void BuildStructureMetadata()
        {
            for (int localIndex = 0; localIndex < sourceStructures.Count; localIndex++) {
                JigsawSystem.JigsawStructure sourceStructure = sourceStructures[localIndex];
                string structureName = system.Names.value[sourceStructure.Structure];
                uint structureIndex = (uint)structureDictionary.RetrieveIndex(structureName);
                StructureData.Settings settings = structureDictionary.Reg[(int)structureIndex].settings.value;
                MaxStructureSpan = math.max(MaxStructureSpan, (int)math.cmax(settings.GridSize));

                JigsawSystem.JigsawSocket[] socketsByFace = IndexSocketsByFace(sourceStructure.Sockets.value);
                StructurePort[] baseStructurePorts = new StructurePort[6];
                for (int face = 0; face < baseStructurePorts.Length; face++) {
                    baseStructurePorts[face] = new StructurePort {
                        socketSystemId = -1,
                        localSocket = int3.zero,
                        sockets = int2.zero,
                    };
                }
                uint basePorts = 0u;
                // An anchor has no incoming socket, so all of its ports must opt into a flag.
                uint anchorSocketFlags = uint.MaxValue;

                for (int face = 0; face < socketsByFace.Length; face++) {
                    JigsawSystem.JigsawSocket socket = socketsByFace[face];
                    if (string.IsNullOrEmpty(socket.Name))
                        continue;

                    basePorts |= FaceBit((uint)face);
                    anchorSocketFlags &= GetSocketFlags(socket.Name);
                    baseStructurePorts[face] = new StructurePort {
                        socketSystemId = GetOrAddSocketNameId(socket.Name),
                        localSocket = (int3)GetSocketBasePosition(settings.GridSize, socket.UV, (uint)face),
                        sockets = int2.zero,
                    };
                }

                uint maxY = HadRandYRot(settings.config) ? 4u : 1u;
                uint maxX = HadRandXRot(settings.config) ? 4u : 1u;
                uint rotationCount = GetRotationStateCount(settings.config, maxY, maxX);

                authoredStructures.Add(new StructureAuthoring(
                    sourceStructure,
                    settings,
                    socketsByFace,
                    basePorts,
                    maxY,
                    maxX,
                    rotationCount));

                structurePorts.AddRange(baseStructurePorts);
                structures.Add(new JigsawSystem.SystemStructure {
                    structureIndex = structureIndex,
                    basePorts = basePorts,
                    socketFlags = basePorts == 0u ? 0u : anchorSocketFlags,
                });
            }
        }

        private void BuildTransitionAtlas()
        {
            CollectTargetSocketIds();

            int systemSocketAtlasStart = socketPortAtlas.Count;
            int socketBucketCount = socketNameIds.Count * 6;
            for (int bucketIndex = 0; bucketIndex < socketBucketCount; bucketIndex++) {
                socketPortAtlas.Add(default);
                terminalCapRanges?.Add(default);
            }

            for (int structureIndex = systemStructureStart; structureIndex < systemStructureEnd; structureIndex++) {
                JigsawSystem.SystemStructure systemStructure = structures[structureIndex];
                systemStructure.socketAtlasStart = (uint)systemSocketAtlasStart;
                structures[structureIndex] = systemStructure;
            }

            for (int localIndex = 0; localIndex < authoredStructures.Count; localIndex++) {
                int systemStructIndex = systemStructureStart + localIndex;
                StructureAuthoring authored = authoredStructures[localIndex];
                for (uint baseFace = 0u; baseFace < 6u; baseFace++) {
                    if ((authored.BasePorts & FaceBit(baseFace)) == 0u)
                        continue;

                    int basePortIndex = GetBasePortIndex((uint)systemStructIndex, baseFace);
                    JigsawSystem.JigsawSocket sourceSocket = authored.SocketsByFace[baseFace];
                    List<JigsawSystem.JigsawConnection> connections = sourceSocket.Transitions.value;
                    if (string.IsNullOrEmpty(sourceSocket.Name) || connections == null || connections.Count == 0)
                        continue;

                    int optionStart = portSocketOptions.Count;
                    for (int connectionIndex = 0; connectionIndex < connections.Count; connectionIndex++) {
                        JigsawSystem.JigsawConnection connection = connections[connectionIndex];
                        int targetSocketSystemId = GetOrAddSocketNameId(connection.TargetName);
                        if (targetSocketSystemId < 0)
                            continue;

                        portSocketOptions.Add(new PortSocketOption {
                            chance = connection.chance,
                            socketSystemId = targetSocketSystemId,
                        });

                        for (uint inputFace = 0u; inputFace < 6u; inputFace++) {
                            BuildSocketBucket(systemSocketAtlasStart, inputFace, targetSocketSystemId, connection.TargetName);
                        }
                    }

                    StructurePort basePort = structurePorts[basePortIndex];
                    basePort.sockets = new int2(optionStart, portSocketOptions.Count);
                    structurePorts[basePortIndex] = basePort;
                    ConvertChanceRangeToSequential(portSocketOptions, optionStart, portSocketOptions.Count);
                }
            }
        }

        private void BuildPortAllowedSockets()
        {
            for (int localIndex = 0; localIndex < authoredStructures.Count; localIndex++) {
                int systemStructIndex = systemStructureStart + localIndex;
                for (uint baseFace = 0u; baseFace < 6u; baseFace++) {
                    int basePortIndex = GetBasePortIndex((uint)systemStructIndex, baseFace);
                    StructurePort basePort = structurePorts[basePortIndex];

                    for (uint objectFace = 0u; objectFace < 6u; objectFace++) {
                        uint allowedMask = 0u;
                        uint oppFace = (objectFace + 3u) % 6u;
                        int placements = 0;

                        for (int optionIndex = basePort.sockets.x; optionIndex < basePort.sockets.y; optionIndex++) {
                            PortSocketOption option = portSocketOptions[optionIndex];
                            int targetSocketId = option.socketSystemId;
                            if (!socketBuckets.TryGetValue((oppFace, targetSocketId), out SocketPortTransitions bucket))
                                continue;

                            if (option.chance > 0.0f)
                                placements = checked(placements + (bucket.walkPlacements.y - bucket.walkPlacements.x));
                            if (targetSocketId < 32 && bucket.range.x < bucket.range.y)
                                allowedMask |= (1u << targetSocketId);
                        }

                        portAllowedSockets.Add(allowedMask);
                        MaxStepCandidatesPerTip = math.max(MaxStepCandidatesPerTip, placements);
                    }
                }
            }
        }

        private void CollectTargetSocketIds()
        {
            for (int localIndex = 0; localIndex < authoredStructures.Count; localIndex++) {
                JigsawSystem.JigsawSocket[] socketsByFace = authoredStructures[localIndex].SocketsByFace;
                for (int face = 0; face < socketsByFace.Length; face++) {
                    List<JigsawSystem.JigsawConnection> connections = socketsByFace[face].Transitions.value;
                    if (connections == null)
                        continue;

                    for (int connectionIndex = 0; connectionIndex < connections.Count; connectionIndex++)
                        GetOrAddSocketNameId(connections[connectionIndex].TargetName);
                }
            }
        }

        private void BuildSocketBucket(int systemSocketAtlasStart, uint inputFace, int socketNameId, string targetName)
        {
            (uint inputFace, int socketNameId) bucketKey = (inputFace, socketNameId);
            if (socketBuckets.ContainsKey(bucketKey))
                return;

            int transitionStart = transitionDeltasAtlas.Count;
            uint flags = GetSocketFlags(targetName);

            for (int nextLocalIndex = 0; nextLocalIndex < authoredStructures.Count; nextLocalIndex++) {
                int nextSystemStructIndex = systemStructureStart + nextLocalIndex;
                StructureAuthoring nextAuthored = authoredStructures[nextLocalIndex];

                for (uint nextRotIndex = 0u; nextRotIndex < nextAuthored.RotationCount; nextRotIndex++) {
                    uint nextRotMeta = RotMetaFromIndex(nextRotIndex, nextAuthored.MaxY, nextAuthored.MaxX);
                    uint nextBaseFace = GetBaseFaceFromObjectFace(inputFace, nextRotMeta);
                    JigsawSystem.JigsawSocket inputSocket = nextAuthored.SocketsByFace[nextBaseFace];
                    if (!SocketMatchesName(inputSocket, targetName))
                        continue;

                    int3 inputOffset = GetSocketOffset((uint)nextSystemStructIndex, nextAuthored.Settings, nextRotMeta, inputFace);
                    int3 originDelta = -inputOffset;

                    int structMeta = unchecked((int)PackAtlasStructMeta(nextRotMeta, (uint)nextSystemStructIndex));
                    uint nextRotatedPorts = GetRotatedPortMask(nextAuthored.BasePorts, nextRotMeta) & ~FaceBit(inputFace);
                    uint inputPort = (uint)GetBasePortIndex((uint)nextSystemStructIndex, nextBaseFace);

                    if (nextRotatedPorts == 0u) {
                        transitionDeltasAtlas.Add(new TransDeltas {
                            deltaPosition = int3.zero,
                            originDelta = originDelta,
                            structMeta = structMeta,
                            nextPort = (int)inputPort,
                            faceInfo = TransDeltas.PackFaces(inputFace, inputFace),
                            socketFlags = flags,
                        });
                        continue;
                    }

                    for (uint outgoingFace = 0u; outgoingFace < 6u; outgoingFace++) {
                        if ((nextRotatedPorts & FaceBit(outgoingFace)) == 0u)
                            continue;

                        int3 deltaPosition = GetSocketOffset((uint)nextSystemStructIndex, nextAuthored.Settings, nextRotMeta, outgoingFace) - inputOffset;
                        int nextPort = GetBasePortIndex((uint)nextSystemStructIndex, GetBaseFaceFromObjectFace(outgoingFace, nextRotMeta));
                        transitionDeltasAtlas.Add(new TransDeltas {
                            deltaPosition = deltaPosition,
                            originDelta = originDelta,
                            structMeta = structMeta,
                            nextPort = nextPort,
                            faceInfo = TransDeltas.PackFaces(inputFace, outgoingFace),
                            socketFlags = flags,
                        });
                    }
                }
            }

            int2 range = new int2(transitionStart, transitionDeltasAtlas.Count);
            SocketPortTransitions bucket = new SocketPortTransitions {
                range = range,
                capPlacements = BuildCapPlacements(range, socketPlacementStarts, socketPlacementIndices, 2),
                walkPlacements = BuildWalkPlacements(range),
            };

            socketBuckets[bucketKey] = bucket;
            int bucketIndex = GetSocketAtlasIndex(systemSocketAtlasStart, socketNameId, inputFace);
            socketPortAtlas[bucketIndex] = bucket;
            if (terminalCapRanges != null)
                terminalCapRanges[bucketIndex] = BuildCapPlacements(range, terminalPlacementStarts, terminalPlacementIndices, 1);
        }

        private int2 BuildWalkPlacements(int2 transitions)
        {
            if (walkPlacementLut == null || transitions.x == transitions.y)
                return int2.zero;

            Dictionary<(uint asset, uint rotation, int3 origin), List<uint>> byPlacement = new();
            List<List<uint>> placements = new();
            for (int index = transitions.x; index < transitions.y; index++) {
                TransDeltas move = transitionDeltasAtlas[index];
                if (math.all(move.deltaPosition == 0))
                    continue; // A walk step must close some of the gap.

                uint meta = (uint)move.structMeta;
                uint asset = structures[(int)(meta & 0xFFFFFFu)].structureIndex;
                var key = (asset, meta >> 24, move.originDelta);
                if (!byPlacement.TryGetValue(key, out List<uint> exits)) {
                    exits = new();
                    byPlacement.Add(key, exits);
                    placements.Add(exits);
                }
                exits.Add((uint)index);
            }
            if (placements.Count == 0)
                return int2.zero;

            // Store the group offsets and an end sentinel, followed by the original atlas row indices.
            int start = walkPlacementLut.Count;
            int end = start + placements.Count;
            uint nextExit = (uint)(end + 1);
            foreach (List<uint> exits in placements) {
                walkPlacementLut.Add(nextExit);
                nextExit += (uint)exits.Count;
            }
            walkPlacementLut.Add(nextExit);
            foreach (List<uint> exits in placements)
                walkPlacementLut.AddRange(exits);
            return new int2(start, end);
        }

        private int2 BuildCapPlacements(int2 transitions, List<uint> starts, List<uint> indices, int maxPorts)
        {
            if (starts == null)
                return int2.zero;
            if (transitions.x == transitions.y)
                return int2.zero;

            // Group by asset so extra rotations or authored variants don't increase its odds.
            SortedDictionary<uint, List<uint>> groups = new();
            for (int index = transitions.x; index < transitions.y; index++) {
                uint systemIndex = (uint)transitionDeltasAtlas[index].structMeta & 0xFFFFFFu;
                JigsawSystem.SystemStructure structure = structures[(int)systemIndex];
                int ports = math.countbits(structure.basePorts);
                if (ports == 0 || ports > maxPorts)
                    continue;

                if (!groups.TryGetValue(structure.structureIndex, out List<uint> candidates)) {
                    candidates = new();
                    groups.Add(structure.structureIndex, candidates);
                }
                candidates.Add((uint)index);
            }

            int start = starts.Count;
            foreach (List<uint> candidates in groups.Values) {
                starts.Add((uint)indices.Count);
                indices.AddRange(candidates);
            }
            return new int2(start, starts.Count);
        }

        private static int GetSocketAtlasIndex(int systemSocketAtlasStart, int socketSystemId, uint inputFace)
        {
            return systemSocketAtlasStart + socketSystemId * 6 + (int)inputFace;
        }

        private int GetOrAddSocketNameId(string name)
        {
            if (string.IsNullOrEmpty(name))
                return -1;

            if (socketNameIds.TryGetValue(name, out int nameId))
                return nameId;

            nameId = socketNameIds.Count;
            socketNameIds.Add(name, nameId);
            return nameId;
        }

        private static int GetBasePortIndex(uint systemStructIndex, uint baseFace)
        {
            return (int)(systemStructIndex * 6u + baseFace);
        }

        private int3 GetSocketOffset(uint systemStructIndex, StructureData.Settings settings, uint rotMeta, uint objectFace)
        {
            uint baseFace = GetBaseFaceFromObjectFace(objectFace, rotMeta);
            StructurePort port = structurePorts[GetBasePortIndex(systemStructIndex, baseFace)];
            uint3 rot = GetRot(rotMeta);
            int3x3 rotMatrix = CustomUtility.RotationLookupTable[rot.y, rot.x, rot.z];
            int3 length = math.mul(rotMatrix, (int3)settings.GridSize);
            return math.mul(rotMatrix, port.localSocket) - math.min(length, int3.zero);
        }

        private static JigsawSystem.JigsawSocket[] IndexSocketsByFace(List<JigsawSystem.JigsawSocket> sockets)
        {
            JigsawSystem.JigsawSocket[] socketsByFace = new JigsawSystem.JigsawSocket[6];
            if (sockets == null)
                return socketsByFace;

            for (int index = 0; index < sockets.Count; index++)
                socketsByFace[(int)sockets[index].Connection] = sockets[index];

            return socketsByFace;
        }

        private static bool SocketMatchesName(JigsawSystem.JigsawSocket socket, string targetName)
        {
            return !string.IsNullOrEmpty(targetName) && socket.Name == targetName;
        }
    }

    /// <summary>
    /// Initializes the static jigsaw-system data and uploads the transition atlas used by pathfinding.
    /// </summary>
    public void Initialize() {
        MaxStepCandidatesPerTip = 0;
        MaxStructureSpan = 1;
        MaxTransitionOffset = 0;
        WalkCacheCoordinateLimit = 0;
        GraphicsResourceContext gpuContext = GraphicsGeneration;
        Generation generation = Config.CURRENT.Generation.Structures.value;
        List<JigsawSystem> systemDictionary = generation.SystemDictionary.Reg;
        Catalogue<StructureData> structureDictionary = generation.StructureDictionary;
        int reachabilityRadius = generation.StructureSystemSettings.value.MaxConnectionDist;
        List<uint> reachabilityWords = new();

        StructSystemInfo[] systems = new StructSystemInfo[systemDictionary.Count];
        List<JigsawSystem.SystemStructure> structures = new ();
        List<StructurePort> structurePorts = new ();
        List<uint> portAllowedSockets = new ();
        List<PortSocketOption> portSocketOptions = new ();
        List<SocketPortTransitions> socketPortAtlas = new ();
        List<TransDeltas> transitionDeltasAtlas = new ();
        List<uint> walkPlacementLut = new();
        List<uint> socketPlacementStarts = new();
        List<uint> socketPlacementIndices = new();
        List<int2> terminalCapRanges = new();
        List<uint> terminalPlacementStarts = new();
        List<uint> terminalPlacementIndices = new();

        for (int i = 0; i < systems.Length; i++) {
            JigsawSystem system = systemDictionary[i];
            List<JigsawSystem.JigsawStructure> sysStructs = system == null ? null : system.Structures.value;
            if (sysStructs == null || sysStructs.Count == 0)
                continue;

            int transitionStart = transitionDeltasAtlas.Count;

            SystemAtlasBuilder builder = new(
                system, structureDictionary, structures,
                structurePorts,
                portAllowedSockets,
                portSocketOptions,
                socketPortAtlas,
                transitionDeltasAtlas,
                walkPlacementLut,
                socketPlacementStarts,
                socketPlacementIndices,
                terminalCapRanges,
                terminalPlacementStarts,
                terminalPlacementIndices);

            uint2 systemStructRange = builder.Build();
            BuildAnchorWeights(structures, systemStructRange);
            MaxStepCandidatesPerTip = math.max(MaxStepCandidatesPerTip, builder.MaxStepCandidatesPerTip);
            MaxStructureSpan = math.max(MaxStructureSpan, builder.MaxStructureSpan);

            JigsawReachability reachability = GetReachability(transitionDeltasAtlas, transitionStart, reachabilityRadius);
            byte[] bitmap = system.GetReachability(reachabilityRadius, reachability.Signature, reachability.ByteCount)
                ?? reachability.Bake();
            uint bitmapStart = (uint)reachabilityWords.Count;
            for (int index = 0; index < bitmap.Length; index += sizeof(uint)) {
                uint word = 0;
                for (int offset = 0; offset < sizeof(uint) && index + offset < bitmap.Length; offset++)
                    word |= (uint)bitmap[index + offset] << (offset * 8);
                reachabilityWords.Add(word);
            }

            systems[i] = new StructSystemInfo {
                edgeFrequency = system.edgeFrequency,
                cullIsolatedAnchors = system.cullIsolatedAnchors ? 1u : 0u,
                structures = systemStructRange,
                reachabilityWords = new uint2(bitmapStart, (uint)reachabilityWords.Count)
            };
        }

        if (structures.Count == 0) return;

        if (portAllowedSockets.Count == 0)
            portAllowedSockets.Add(default);
        if (portSocketOptions.Count == 0)
            portSocketOptions.Add(default);
        if (socketPortAtlas.Count == 0) {
            socketPortAtlas.Add(default);
            terminalCapRanges.Add(default);
        }
        if (transitionDeltasAtlas.Count == 0)
            transitionDeltasAtlas.Add(default);
        if (walkPlacementLut.Count == 0)
            walkPlacementLut.Add(default);
        PackCapPlacementLut(socketPlacementStarts, socketPlacementIndices);
        PackCapPlacementLut(terminalPlacementStarts, terminalPlacementIndices);

        StructureSystems = new ComputeBuffer(systems.Length, StructSystemInfo.size, ComputeBufferType.Structured);
        SystemStructures = new ComputeBuffer(structures.Count, JigsawSystem.SystemStructure.size, ComputeBufferType.Structured);
        StructurePorts = new ComputeBuffer(structurePorts.Count, StructurePort.size, ComputeBufferType.Structured);
        PortAllowedSockets = new ComputeBuffer(portAllowedSockets.Count, sizeof(uint), ComputeBufferType.Structured);
        PortSocketOptions = new ComputeBuffer(portSocketOptions.Count, PortSocketOption.size, ComputeBufferType.Structured);
        SocketPortAtlas = new ComputeBuffer(socketPortAtlas.Count, SocketPortTransitions.size, ComputeBufferType.Structured);
        foreach (var transition in transitionDeltasAtlas)
            MaxTransitionOffset = math.max(MaxTransitionOffset, math.cmax(math.abs(transition.originDelta)));
        WalkCacheCoordinateLimit = GetWalkCacheCoordinateLimit(structures, structureDictionary);

        TransitionDeltasAtlas = new ComputeBuffer(transitionDeltasAtlas.Count, TransDeltas.size, ComputeBufferType.Structured);
        WalkPlacementLut = new ComputeBuffer(walkPlacementLut.Count, sizeof(uint), ComputeBufferType.Structured);
        SocketPlacementLut = new ComputeBuffer(socketPlacementStarts.Count, sizeof(uint), ComputeBufferType.Structured);
        TerminalCapRanges = new ComputeBuffer(terminalCapRanges.Count, sizeof(int) * 2, ComputeBufferType.Structured);
        TerminalCapPlacementLut = new ComputeBuffer(terminalPlacementStarts.Count, sizeof(uint), ComputeBufferType.Structured);
        ReachabilityBitmaps = new ComputeBuffer(reachabilityWords.Count, sizeof(uint), ComputeBufferType.Structured);

        gpuContext.SetBufferData(StructureSystems, systems);
        gpuContext.SetBufferData(SystemStructures, structures);
        gpuContext.SetBufferData(StructurePorts, structurePorts);
        gpuContext.SetBufferData(PortAllowedSockets, portAllowedSockets);
        gpuContext.SetBufferData(PortSocketOptions, portSocketOptions);
        gpuContext.SetBufferData(SocketPortAtlas, socketPortAtlas);
        gpuContext.SetBufferData(TransitionDeltasAtlas, transitionDeltasAtlas);
        gpuContext.SetBufferData(WalkPlacementLut, walkPlacementLut);
        gpuContext.SetBufferData(SocketPlacementLut, socketPlacementStarts);
        gpuContext.SetBufferData(TerminalCapRanges, terminalCapRanges);
        gpuContext.SetBufferData(TerminalCapPlacementLut, terminalPlacementStarts);
        gpuContext.SetBufferData(ReachabilityBitmaps, reachabilityWords);

        Shader.SetGlobalBuffer("_SystemInfo", StructureSystems);
        Shader.SetGlobalBuffer("_SystemStructures", SystemStructures);
        Shader.SetGlobalBuffer("_StructurePorts", StructurePorts);
        Shader.SetGlobalBuffer("_PortAllowedSockets", PortAllowedSockets);
        Shader.SetGlobalBuffer("_PortSocketOptions", PortSocketOptions);
        Shader.SetGlobalBuffer("_SocketPortAtlas", SocketPortAtlas);
        Shader.SetGlobalBuffer("_TransitionDeltasAtlas", TransitionDeltasAtlas);
        Shader.SetGlobalBuffer("_WalkPlacementLut", WalkPlacementLut);
        Shader.SetGlobalBuffer("_SocketPlacementLut", SocketPlacementLut);
        Shader.SetGlobalBuffer("_TerminalCapRanges", TerminalCapRanges);
        Shader.SetGlobalBuffer("_TerminalCapPlacementLut", TerminalCapPlacementLut);
        Shader.SetGlobalBuffer("_JigsawReachability", ReachabilityBitmaps);
    }

    private static int GetWalkCacheCoordinateLimit(List<JigsawSystem.SystemStructure> structures,
        Catalogue<StructureData> structureDictionary) {
        int scale = 1;
        float maxCheckOffset = 0;
        foreach (var structure in structures) {
            var checks = structureDictionary.Reg[(int)structure.structureIndex].checks.value;
            if (checks == null)
                continue;

            foreach (var check in checks) {
                if (!math.all(math.isfinite(check.position)))
                    return 0;
                maxCheckOffset = math.max(maxCheckOffset, math.cmax(math.abs(check.position)));
                float3 scaled = check.position * scale;
                while (!math.all(scaled == math.floor(scaled))) {
                    scale *= 2;
                    if (scale > 256)
                        return 0;
                    scaled *= 2;
                }
            }
        }

        // Account for both the world coordinate and the plan origin, plus
        // the rotated checkpoint and extent, in float's exact integer range.
        float range = ((1 << 23) / scale - maxCheckOffset - MaxStructureSpan) * 0.5f;
        return (int)math.max(0, math.floor(range));
    }

    private static void PackCapPlacementLut(List<uint> starts, List<uint> indices) {
        // Store one offset per group plus a sentinel, then the atlas row indices.
        uint firstPlacement = (uint)starts.Count + 1u;
        for (int i = 0; i < starts.Count; i++)
            starts[i] += firstPlacement;
        starts.Add(firstPlacement + (uint)indices.Count);
        starts.AddRange(indices);
    }

    private static void BuildAnchorWeights(List<JigsawSystem.SystemStructure> structures, uint2 range) {
        int start = (int)range.x;
        int end = (int)range.y;
        int maximumPorts = 0;
        for (int index = start; index < end; index++)
            maximumPorts = math.max(maximumPorts, math.countbits(structures[index].basePorts));

        int minimumPorts = math.min(3, maximumPorts);
        uint cumulativeWeight = 0;
        for (int index = start; index < end; index++) {
            JigsawSystem.SystemStructure entry = structures[index];
            int portCount = math.countbits(entry.basePorts);
            if (portCount >= minimumPorts)
                cumulativeWeight += (uint)math.max(1, portCount);
            entry.anchorWeightEnd = cumulativeWeight;
            structures[index] = entry;
        }
    }

    public static void BakeReachability(JigsawSystem system, Catalogue<StructureData> structureDictionary, int radius) {
        List<TransDeltas> transitions = new();
        SystemAtlasBuilder builder = new(system, structureDictionary, new(), new(), new(), new(), new(), transitions);
        builder.Build();
        JigsawReachability reachability = GetReachability(transitions, 0, radius);
        byte[] bitmap = reachability.Bake();
        system.SetReachability(radius, reachability.Signature, bitmap);
    }

    private static JigsawReachability GetReachability(List<TransDeltas> transitions, int start, int radius) {
        JigsawReachability result = new(radius);
        for (int index = start; index < transitions.Count; index++) {
            TransDeltas transition = transitions[index];
            uint from = (transition.InputFace + 3u) % 6u;
            result.AddTransition((int)from, (int)transition.ExitFace, transition.deltaPosition);
        }
        return result;
    }

    private static void ConvertChanceRangeToSequential(
        List<PortSocketOption> portSocketOptions,
        int start,
        int end)
    {
        if (end <= start)
            return;

        float totalPositiveWeight = 0.0f;
        int positiveCount = 0;

        for (int index = start; index < end; index++) {
            float weight = math.max(portSocketOptions[index].chance, 0.0f);
            totalPositiveWeight += weight;
            if (weight > 0.0f)
                positiveCount++;
        }

        if (positiveCount == 0) {
            int remainingCount = end - start;
            for (int index = start; index < end; index++) {
                PortSocketOption entry = portSocketOptions[index];
                entry.chance = 1.0f / remainingCount;
                portSocketOptions[index] = entry;
                remainingCount--;
            }
            return;
        }

        float remainingWeight = totalPositiveWeight;
        int lastPositiveIndex = -1;
        for (int index = end - 1; index >= start; index--) {
            if (portSocketOptions[index].chance > 0.0f) {
                lastPositiveIndex = index;
                break;
            }
        }

        for (int index = start; index < end; index++) {
            PortSocketOption entry = portSocketOptions[index];
            float weight = math.max(entry.chance, 0.0f);

            if (weight <= 0.0f) {
                entry.chance = 0.0f;
            } else if (index == lastPositiveIndex || remainingWeight <= weight) {
                entry.chance = 1.0f;
            } else {
                entry.chance = weight / remainingWeight;
            }

            portSocketOptions[index] = entry;
            remainingWeight -= weight;
        }
    }

    private static bool HadRandYRot(uint config) => (config & 0x1u) != 0u;

    private static bool HadRandXRot(uint config) => (config & 0x2u) != 0u;

    private static bool HadRandZRot(uint config) => (config & 0x4u) != 0u;

    private static uint GetRotationStateCount(uint config, uint maxY, uint maxX) => maxY * maxX * (HadRandZRot(config) ? 4u : 1u);

    private static uint PackAtlasStructMeta(uint rotMeta, uint sysStructIndex) => (rotMeta << 24) | (sysStructIndex & 0xFFFFFFu);

    private static uint RotMetaFromIndex(uint rotIndex, uint maxY, uint maxX) {
        uint rotY = rotIndex % maxY;
        uint rotX = (rotIndex / maxY) % maxX;
        uint rotZ = rotIndex / (maxY * maxX);
        return (rotY & 0x3u) | ((rotX & 0x3u) << 2) | ((rotZ & 0x3u) << 4);
    }

    private static uint FaceBit(uint face) => 1u << (int)face;

    private static uint3 GetRot(uint meta) => new((meta >> 2) & 0x3u, meta & 0x3u, (meta >> 4) & 0x3u);

    private static uint GetObjectFaceFromBaseFace(uint baseFace, uint rotMeta) {
        uint3 rot = GetRot(rotMeta);
        int3x3 rotMatrix = CustomUtility.RotationLookupTable[rot.y, rot.x, rot.z];
        return DirToFaceIdx(math.mul(rotMatrix, FaceIdxToDir(baseFace)));
    }

    private static uint GetBaseFaceFromObjectFace(uint objectFace, uint rotMeta) {
        uint3 rot = GetRot(rotMeta);
        int3x3 rotMatrix = CustomUtility.RotationLookupTable[rot.y, rot.x, rot.z];
        int3 baseDirection = math.mul(math.transpose(rotMatrix), FaceIdxToDir(objectFace));
        return DirToFaceIdx(baseDirection);
    }

    private static int3 FaceIdxToDir(uint face) {
        int axis = (int)(face % 3u);
        int sign = face / 3u == 0u ? -1 : 1;
        return axis switch {
            0 => new int3(sign, 0, 0),
            1 => new int3(0, sign, 0),
            _ => new int3(0, 0, sign),
        };
    }

    private static uint DirToFaceIdx(int3 dir) {
        if (math.abs(dir.x) == 1)
            return dir.x > 0 ? 3u : 0u;
        if (math.abs(dir.y) == 1)
            return dir.y > 0 ? 4u : 1u;
        return dir.z > 0 ? 5u : 2u;
    }

    private static uint GetRotatedPortMask(uint basePorts, uint rotMeta) {
        uint rotatedMask = 0u;
        for (uint baseFace = 0u; baseFace < 6u; baseFace++) {
            if ((basePorts & FaceBit(baseFace)) == 0u)
                continue;
            rotatedMask |= FaceBit(GetObjectFaceFromBaseFace(baseFace, rotMeta));
        }

        return rotatedMask;
    }

    private static float3 GetSocketBasePosition(uint3 size, float2 uv, uint baseFace) {
        float align = baseFace < 3u ? 0.0f : 1.0f;

        return baseFace switch { //y is up, people don't expect up to ever be x axis
            0u or 3u => new float3(align, uv.y, uv.x) * size,
            1u or 4u => new float3(uv.x, align, uv.y) * size,
            _ => new float3(uv.x, uv.y, align) * size,
        };
    }

    /// <summary>
    /// A source-port-specific option used to choose a target socket id by chance.
    /// </summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct PortSocketOption {
        /// <summary>The sequential chance used when selecting this option from the source port.</summary>
        public float chance;
        /// <summary>The system-local socket id of the target socket name.</summary>
        public int socketSystemId;

        /// <summary>The GPU stride for <see cref="PortSocketOption"/>.</summary>
        public static int size => sizeof(float) + sizeof(int);
    }

    /// <summary>
    /// A shared lookup table entry for one system-local (socket id, input face) bucket.
    /// </summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct SocketPortTransitions {
        /// <summary>The range within <see cref="TransitionDeltasAtlas"/>.</summary>
        public int2 range;
        /// <summary>The range of cap placement groups in <see cref="SocketPlacementLut"/>.</summary>
        public int2 capPlacements;
        /// <summary>The range of placement offsets within <see cref="WalkPlacementLut"/>.</summary>
        public int2 walkPlacements;

        /// <summary>The GPU stride for <see cref="SocketPortTransitions"/>.</summary>
        public static int size => sizeof(int) * 6;
    }
    /// <summary>
    /// A concrete transition candidate emitted by the CPU atlas builder.
    /// </summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct TransDeltas {
        /// <summary>
        /// The offset from the current input socket to the emitted output socket.
        /// </summary>
        public int3 deltaPosition;
        /// <summary>The offset from the current input socket to the structure origin.</summary>
        public int3 originDelta;
        /// <summary>The packed system-structure index and rotation of the next structure.</summary>
        public int structMeta;
        /// <summary>The index of the emitted base-space output port.</summary>
        public int nextPort;
        /// <summary>The packed object-space input and exit faces.</summary>
        public uint faceInfo;
        public uint socketFlags;

        public uint InputFace => faceInfo & 7u;
        public uint ExitFace => (faceInfo >> 3) & 7u;

        public static uint PackFaces(uint inputFace, uint exitFace) => inputFace | (exitFace << 3);

        /// <summary>The GPU stride for <see cref="TransDeltas"/>.</summary>
        public static int size => sizeof(int) * 10;
    }

    /// <summary>
    /// A base-space port definition. There are exactly six of these per system structure.
    /// </summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct StructurePort {
        /// <summary>The system-local socket id associated with this base-space port.</summary>
        public int socketSystemId;
        /// <summary>The snapped base-space socket position.</summary>
        public int3 localSocket;
        /// <summary>The range of per-port options in <see cref="PortSocketOption"/> for this port.</summary>
        public int2 sockets;

        /// <summary>The GPU stride for <see cref="StructurePort"/>.</summary>
        public static int size => sizeof(int) * 6;
    }

    /// <summary>
    /// Metadata describing each jigsaw system and the range of structures it owns.
    /// </summary>
    public struct StructSystemInfo {
        /// <summary>The GPU stride for <see cref="StructSystemInfo"/>.</summary>
        public static int size => sizeof(float) + 5 * sizeof(uint);
        /// <summary>The probability weighting used when seeding edges from biomes.</summary>
        public float edgeFrequency;
        /// <summary>When true, anchors with no successful path connections are dropped.</summary>
        public uint cullIsolatedAnchors;
        /// <summary>The range of system-structure entries belonging to this system.</summary>
        public uint2 structures;
        public uint2 reachabilityWords;
    };

    /// <summary>
    /// Releases all GPU buffers owned by the jigsaw-system preset.
    /// </summary>
    public void Release()
    {
        StructureSystems?.Release();
        SystemStructures?.Release();
        StructurePorts?.Release();
        PortAllowedSockets?.Release();
        PortSocketOptions?.Release();
        SocketPortAtlas?.Release();
        TransitionDeltasAtlas?.Release();
        WalkPlacementLut?.Release();
        SocketPlacementLut?.Release();
        TerminalCapRanges?.Release();
        TerminalCapPlacementLut?.Release();
        ReachabilityBitmaps?.Release();
    }
}
