using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using System;
using System.Collections.Concurrent;
using UnityEngine.Profiling;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Arterra.Core;
using Arterra.Engine.Rendering;

namespace Arterra.Engine.Terrain{
    /// <summary>
    /// Octree Terrain is a singleton class that drives all generation and generation
    /// based events in the game. It is responsible for scheduling when generation 
    /// tasks are executed and identifying when the current generation needs to update.
    /// 
    /// System tasks connected to the games frame-by-frame update loop should hook into either
    /// MainLoopUpdateTasks, MainLateUpdateTasks, or MainFixedUpdateTasks. This is so that
    /// these static systems can hook into the update loop without needing to be a MonoBehaviour.
    /// </summary>
    public class OctreeTerrain : Core.ArterraRuntime.IUpdateSubscriber {
        public static OctreeTerrain instance {get; private set;}
        private static Configuration.Quality.Terrain s;
        /// <summary> The root octree structure responsible for dividing the world into
        /// <see cref="TerrainChunk"/>s in a manner according to the rules defined by
        /// <see cref="BalancedOctree"/> </summary>
        public static BalancedOctree octree;
        /// <summary>
        /// The last tracked position of the viewer in chunk space.
        /// This value is only updated when the viewer's position
        /// exceeds the viewDistUpdate threshold.
        /// </summary>
        public static int3 ViewPosCS;
        /// <summary>
        /// The last tracked position of the viewer in grid space.
        /// This value is only updated when the viewer's position
        /// exceeds the viewDistUpdate threshold.
        /// </summary>
        public static int3 ViewPosGS => ViewPosCS * s.mapChunkSize + s.mapChunkSize / 2;
        /// <summary> 
        /// The transform of the viewer around which
        /// generation(the octree) is centered.
        /// </summary>
        public static Transform viewer;
        public static Transform root;
        private int3 prevViewerPos;
        public bool Active {get => true; set{ return; }}

        public static void Initialize() {
            s = Config.CURRENT.Quality.Terrain.value;
            root = new GameObject("GeneratedContent").transform;

            instance = new OctreeTerrain();
            octree = new BalancedOctree(
                s.MaxDepth, s.Balance,
                s.MinChunkRadius, s.mapChunkSize
            );

            UpdateViewerPos();
            octree.Initialize();
            octree.ForEachChunk(chunk => chunk.Update());
            ArterraRuntime.MainLoopUpdateTasks.Enqueue(instance);
        }

        public static void Disable() {
            octree?.ForEachChunk(chunk => chunk.Destroy());
        }

#if UNITY_EDITOR
        public static void OnDrawGizmos() {
            UnityEditor.SceneView sceneView = UnityEditor.SceneView.lastActiveSceneView;
            Camera octreeCamera = sceneView != null ? sceneView.camera : Camera.main;
            if (octreeCamera == null) {
                return;
            }

            float3 sceneViewPos = octreeCamera.transform.position;
            int3 GCoord = (int3)CPUMapManager.WSToGS(math.floor(sceneViewPos));
            BalancedOctree.Node node = new() { };
            for (int depth = s.MaxDepth; depth >= 0; depth--) {
                int size = s.mapChunkSize * (1 << depth);
                node.origin = octree.AlignOrigin(GCoord, size);
                node.size = (uint)size;
                if (octree.IsBalanced(ref node)) break;
            }

            Gizmos.color = Color.white;
            Gizmos.DrawWireCube(CPUMapManager.GSToWS(node.origin + (float3)node.size / 2), (float3)node.size * s.lerpScale);

            Vector3 lightDirection = RenderSettings.sun == null ? Vector3.up : -RenderSettings.sun.transform.forward;
            float atmosphereRadius = s.lerpScale * s.mapChunkSize * GPUMapManager.numChunksRadius;
            Camera gameCamera = Camera.main != null ? Camera.main : octreeCamera;
            FrustumLightVolumeBuilder.DrawFrustumShadowFootprintGizmos(gameCamera, lightDirection, atmosphereRadius, Color.yellow);

            //Debug.Log(node.origin/s.mapChunkSize);
            Indicators.OnDrawGizmos();
        }
#endif

        public void Update(MonoBehaviour mono) {
            VerifyChunks();
            octree.ForEachChunk(chunk => chunk.Update());
        }

        private void VerifyChunks() {
            int3 ViewerPosition = (int3)((float3)viewer.position / s.lerpScale);
            if (math.distance(prevViewerPos, ViewerPosition) < s.viewDistUpdate) return;
            prevViewerPos = ViewerPosition;
            UpdateViewerPos();

            //This is buffered because Verifying Leaf Chunks may change octree structure
            Queue<TerrainChunk> frameChunks = new Queue<TerrainChunk>();
            octree.ForEachChunk(chunk => frameChunks.Enqueue(chunk));
            while (frameChunks.Count > 0) {
                TerrainChunk chunk = frameChunks.Dequeue();
                if (!chunk.active) continue;
                chunk.VerifyChunk();
            }
        }

        private static void UpdateViewerPos() {
            int3 ViewerPosition = (int3)((float3)viewer.position / s.lerpScale + s.mapChunkSize / 2);
            int3 intraOffset = ((ViewerPosition % s.mapChunkSize) + s.mapChunkSize) % s.mapChunkSize;
            ViewPosCS = (ViewerPosition - intraOffset) / s.mapChunkSize;
            octree.SetViewerPosition(ViewPosGS);
        }

        /// <summary>Gets the lowest/first state any chunk in the dependent region is blocked on.
        /// This means for any given chunk in the processed region, the returned status for any
        /// sub-state can never be greater than the sub-state of that chunk. </summary>
        /// <param name="MinGCoord">The minimum coordinate in grid space of the dependent region</param>
        /// <param name="MaxGCoord">The maximum coordinate in grid space of the dependent region</param>
        /// <returns>The aggregate minimal status</returns>
        public static TerrainChunk.Status GetRegionMinimalStatus(int3 MinGCoord, int3 MaxGCoord) {
            TerrainChunk.Status status  = new () {
                ReadSaveState = TerrainChunk.Status.State.Finished,
                PublishMap = TerrainChunk.Status.State.Finished,
                SetMap = TerrainChunk.Status.State.Finished,
                ShrinkMap = TerrainChunk.Status.State.Finished,
                UpdateMesh = TerrainChunk.Status.State.Finished,
            };
            
            int3 size = MaxGCoord - MinGCoord;
            int3 center = MinGCoord + size/2;
            Bounds region = new Bounds((float3)center, (float3)size);
            octree.IterateChunksInRegion(region, c => {
                status.ReadSaveState = (TerrainChunk.Status.State)math.min((int)c.status.ReadSaveState, (int)status.ReadSaveState);
                status.PublishMap = (TerrainChunk.Status.State)math.min((int)c.status.PublishMap, (int)status.PublishMap);
                status.SetMap = (TerrainChunk.Status.State)math.min((int)c.status.SetMap, (int)status.SetMap);
                status.ShrinkMap = (TerrainChunk.Status.State)math.min((int)c.status.ShrinkMap, (int)status.ShrinkMap);
                status.UpdateMesh = (TerrainChunk.Status.State)math.min((int)c.status.UpdateMesh, (int)status.UpdateMesh);
            });
            return status;
        }


        /// <summary>
        /// An <see cref="Octree{T}"/> that tiles <see cref="TerrainChunk"/>s around the viewer and limits the
        /// difference in depth across shared faces.
        /// See <see cref="Octree{T}"/> for more information.
        /// </summary>
        public class BalancedOctree : Octree<TerrainChunk> {
            private readonly int Balance;
            private readonly int finestParentSize;
            private readonly int finestSplitRadius;
            private readonly int rootSize;
            private readonly int latticeOffset;
            private int3 finestSplitMin;
            private int3 finestSplitMax;
            private int3 rootWindowOrigin;
            private uint[] roots;
            private int RootDim => GetRootAxis(Balance);

            internal static int GetRootAxis(int balance) => balance == 1 ? 3 : 2;
            internal static int GetRootOffset(int rootSize, int balance) => balance == 1 ? rootSize / 2 : 0;
            /// <summary> Creates an octree with the specified settings--depth, balance factor, and chunk radius. </summary>
            /// <param name="depth">The maximum depth of the octree</param>
            /// <param name="balanceF">The balance factor of the octree. See <see cref="Quality.Terrain.Balance"/> for more info.</param>
            /// <param name="chunksRadius">The minimum radius of the smallest chunks within the octree. See <see cref="Quality.Terrain.MinChunkRadius"/> for more info.</param>
            /// <param name="minChunkSize"> The size in grid space of the smallest chunk(depth = 0) handled by the octree, see <see cref="Quality.Terrain.mapChunkSize"/> for more info. </param>
            /// <remarks>Consecutive viewer moves can retain chunks from earlier layouts until their replacements mesh.</remarks>
            public BalancedOctree(int depth, int balanceF, int chunksRadius, int minChunkSize)
                : base(depth, minChunkSize, checked(2 * GetMaxLeafCount(depth, balanceF, chunksRadius, minChunkSize))) {
                Balance = balanceF;
                finestParentSize = 2 * minChunkSize;
                finestSplitRadius = GetFinestSplitRadius(minChunkSize, chunksRadius, Balance);
                rootSize = minChunkSize * (1 << depth);
                latticeOffset = GetRootOffset(rootSize, Balance);
            }

            /// <summary> Populates the initial octree with root nodes (may not be 8) </summary>
            public void Initialize() {
                rootWindowOrigin = new int3(-rootSize * RootDim / 2);
                Initialize(RootDim);
                roots = new uint[RootDim * RootDim * RootDim];
                int count = 0;
                for (uint index = 1; count < roots.Length && index < nodes.Length; index++) {
                    if (nodes[index].parent == 0 && nodes[index].size == rootSize) roots[count++] = index;
                }
            }

            internal void SetViewerPosition(int3 position) {
                // Keep the same set of finest parents, with an exclusive upper bound.
                finestSplitMin = AlignOrigin(position - finestSplitRadius, finestParentSize);
                finestSplitMax = AlignOrigin(position + finestSplitRadius - 1, finestParentSize) + finestParentSize;
                rootWindowOrigin = AlignOrigin(position - rootSize / 2, rootSize);
            }

            internal int3 AlignOrigin(int3 position, int size) => FloorCCoord(position - latticeOffset, size) * size + latticeOffset;

            internal bool TryGetLeafStatus(int3 origin, int depth, out TerrainChunk.Status status) {
                status = default;
                if (roots == null) return false;
                int size = MinChunkSize << depth;
                foreach (uint rootIndex in roots) {
                    if (rootIndex == 0 || !Contains(nodes[rootIndex], origin)) continue;
                    uint index = rootIndex;
                    while (nodes[index].size > size && !nodes[index].IsLeaf) {
                        uint first = nodes[index].child;
                        index = first;
                        while (!Contains(nodes[index], origin)) {
                            index = nodes[index].sibling;
                            if (index == first) return false;
                        }
                    }

                    ref Node node = ref nodes[index];
                    if (node.size != size || !node.origin.Equals(origin) || !node.HasChunk) return false;
                    var chunk = chunks.nodes[node.Chunk].Value;
                    if (!chunk.Active) return false;
                    status = chunk.status;
                    return true;
                }
                return false;
            }

            private static bool Contains(Node node, int3 coordinate) =>
                math.all((coordinate >= node.origin) & (coordinate < node.origin + (int)node.size));

            /// <summary>Visits predicted leaves intersecting the half-open grid region.</summary>
            internal bool VisitLeaves(int3 min, int3 end, Func<int3, int, bool> visit) {
                int3 firstRoot = AlignOrigin(min, rootSize);
                for (int x = firstRoot.x; x < end.x; x += rootSize)
                    for (int y = firstRoot.y; y < end.y; y += rootSize)
                        for (int z = firstRoot.z; z < end.z; z += rootSize)
                            if (!VisitLeaves(new int3(x, y, z), rootSize, MaxDepth, min, end, visit)) return false;
                return true;
            }

            private bool VisitLeaves(int3 origin, int size, int depth, int3 min, int3 end, Func<int3, int, bool> visit) {
                if (math.any((origin + size <= min) | (origin >= end))) return true;
                Node node = new Node { origin = origin, size = (uint)size };
                if (IsBalanced(ref node)) return visit(origin, depth);

                int half = size / 2;
                for (int i = 0; i < 8; i++) {
                    int3 offset = new int3(i & 1, (i >> 1) & 1, i >> 2) * half;
                    if (!VisitLeaves(origin + offset, half, depth - 1, min, end, visit)) return false;
                }
                return true;
            }

            /// <summary>Maximum lattice span of nodes at a given depth, in units of those nodes.</summary>
            internal static int GetChunkAxisSpan(int maxDepth, int balance, int chunksRadius, int chunkSize, int depth) {
                int rootAxis = GetRootAxis(balance);
                if (depth == maxDepth) return rootAxis;

                int rootSize = checked(chunkSize * (1 << maxDepth));
                int offset = GetRootOffset(rootSize, balance);
                int seed = checked(2 * chunkSize);
                int finestRadius = GetFinestSplitRadius(chunkSize, chunksRadius, balance);
                if (finestRadius <= 0) return 1;

                int parentSize = checked(seed * (1 << depth));
                int reach = GetSplitReach(parentSize, seed, balance);
                int maximum = 1;
                for (int phase = 0; phase < (1 << maxDepth); phase++) {
                    int viewer = phase * chunkSize + chunkSize / 2;
                    int rootStart = Align(viewer - rootSize / 2, rootSize, offset);
                    var (min, end) = GetFinestSplitRange(viewer, finestRadius, seed, offset);
                    var (first, last) = GetSplitAxisRange(min, end, parentSize, seed, reach, offset);
                    first = Math.Max(first, rootStart);
                    last = Math.Min(last, rootStart + rootAxis * rootSize);
                    // Each parent that can split on this axis contributes two node positions.
                    if (first < last) maximum = Math.Max(maximum, 2 * ((last - first) / parentSize));
                }
                return maximum;
            }

            /// <summary>
            /// Maximum leaf count over viewer alignments. An optional cache radius clips the count
            /// to the map window, and an optional leaf depth limits which leaves count toward it.
            /// </summary>
            internal static int GetMaxLeafCount(int maxDepth, int balance, int chunksRadius, int chunkSize,
                int? cacheRadius = null, int? maxLeafDepth = null) {
                int leafDepth = Math.Min(maxLeafDepth ?? maxDepth, maxDepth);
                if (leafDepth < 0) return 0;

                int rootAxis = GetRootAxis(balance);
                int rootSize = checked(chunkSize * (1 << maxDepth));
                int offset = GetRootOffset(rootSize, balance);
                int seed = checked(2 * chunkSize);
                int finestRadius = GetFinestSplitRadius(chunkSize, chunksRadius, balance);
                int phaseCount = 1 << maxDepth;
                // The cache and the two-root window have reflective symmetry about the viewer.
                if (chunkSize % 2 == 0 && phaseCount > 1 && (cacheRadius.HasValue || rootAxis == 2))
                    phaseCount /= 2;

                int layerCount = Math.Min(leafDepth + 1, maxDepth);
                var reach = new int[layerCount];
                for (int layer = 0; layer < reach.Length; layer++)
                    reach[layer] = GetSplitReach(seed << layer, seed, balance);

                var profiles = new List<AxisProfile>();
                for (int phase = 0; phase < phaseCount; phase++) {
                    int viewer = phase * chunkSize + chunkSize / 2;
                    int low = Align(viewer - rootSize / 2, rootSize, offset);
                    int high = low + rootAxis * rootSize;
                    if (cacheRadius is int radius) {
                        low = (phase - radius) * chunkSize;
                        high = (phase + radius + 1) * chunkSize;
                    }
                    int roots = leafDepth == maxDepth
                        ? 1 + (Align(high - 1, rootSize, offset) - Align(low, rootSize, offset)) / rootSize
                        : 0;
                    var (min, end) = GetFinestSplitRange(viewer, finestRadius, seed, offset);
                    var layers = new AxisSlice[layerCount][];
                    for (int layer = 0; layer < layers.Length; layer++) {
                        var slices = new List<AxisSlice>();
                        if (finestRadius > 0) {
                            int size = seed << layer;
                            var (first, last) = GetSplitAxisRange(min, end, size, seed, reach[layer], offset);
                            first = Math.Max(first, Align(low, size, offset));
                            last = Math.Min(last, high);
                            for (int origin = first; origin < last; origin += size) {
                                int gap = Math.Max(min - (origin + size), origin - end) + seed;
                                int middle = origin + size / 2;
                                int children = (middle > low ? 1 : 0) + (middle < high ? 1 : 0);
                                slices.Add(new AxisSlice(Math.Max(0, gap), children));
                            }
                        }
                        slices.Sort((a, b) => a.Gap != b.Gap ? a.Gap.CompareTo(b.Gap) : a.Children.CompareTo(b.Children));
                        layers[layer] = slices.ToArray();
                    }
                    var profile = new AxisProfile(roots, layers);
                    if (!profiles.Exists(other => SameProfile(profile, other))) profiles.Add(profile);
                }

                int maximum = 0;
                for (int x = 0; x < profiles.Count; x++) {
                    for (int y = x; y < profiles.Count; y++) {
                        for (int z = y; z < profiles.Count; z++) {
                            var a = profiles[x];
                            var b = profiles[y];
                            var c = profiles[z];
                            int total = a.Roots * b.Roots * c.Roots;
                            for (int layer = 0; layer < layerCount; layer++) {
                                int stride = (seed << layer) >> balance;
                                // The parent only counts if it is also within the requested depth range.
                                int parent = layer < leafDepth ? 1 : 0;
                                foreach (var sx in a.Layers[layer])
                                    foreach (var sy in b.Layers[layer])
                                        foreach (var sz in c.Layers[layer]) {
                                            int extra = sx.Children * sy.Children * sz.Children - parent;
                                            if (extra != 0 && NeedsSplit(sx.Gap, sy.Gap, sz.Gap, stride, seed, balance))
                                                total += extra;
                                        }
                            }
                            maximum = Math.Max(maximum, total);
                        }
                    }
                }
                return maximum;
            }

            private readonly struct AxisSlice {
                internal readonly int Gap;
                internal readonly int Children;

                internal AxisSlice(int gap, int children) {
                    Gap = gap;
                    Children = children;
                }
            }

            private sealed class AxisProfile {
                internal readonly int Roots;
                internal readonly AxisSlice[][] Layers;

                internal AxisProfile(int roots, AxisSlice[][] layers) {
                    Roots = roots;
                    Layers = layers;
                }
            }

            private static bool SameProfile(AxisProfile left, AxisProfile right) {
                if (left.Roots != right.Roots) return false;
                for (int layer = 0; layer < left.Layers.Length; layer++) {
                    var a = left.Layers[layer];
                    var b = right.Layers[layer];
                    if (a.Length != b.Length) return false;
                    for (int i = 0; i < a.Length; i++)
                        if (a[i].Gap != b[i].Gap || a[i].Children != b[i].Children) return false;
                }
                return true;
            }

            private static int GetFinestSplitRadius(int chunkSize, int chunksRadius, int balance) {
                if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
                if (balance < 1 || balance > 31) throw new ArgumentOutOfRangeException(nameof(balance));
                return checked(chunkSize * chunksRadius + ((2 * chunkSize) >> (balance - 1)));
            }

            private static (int Min, int End) GetFinestSplitRange(int viewer, int radius, int seed, int offset) =>
                (Align(viewer - radius, seed, offset), Align(viewer + radius - 1, seed, offset) + seed);

            private static int GetSplitReach(int size, int seed, int balance) {
                int reach = 0;
                for (int step = size >> balance; step >= seed; step >>= balance) reach += step;
                return reach;
            }

            private static (int Start, int End) GetSplitAxisRange(int min, int end, int size, int seed, int reach, int offset) {
                // A split candidate has an axis gap of at most the sum of the remaining strides.
                int first = Align(min + seed - reach - 1, size, offset);
                int last = Align(end + reach - seed, size, offset);
                return (first, last + size);
            }

            private static int Align(int value, int size, int offset) {
                int remainder = (value - offset) % size;
                return value - (remainder < 0 ? remainder + size : remainder);
            }

            /// <summary>
            /// Determines whether a node can remain a leaf while preserving the finest region and
            /// allowing at most <see cref="Quality.Terrain.Balance"/> levels of difference across a face.
            /// </summary>
            /// <param name="node">The octree node whose current state is tested to be balanced</param>
            /// <returns>Whether or not the node is balanced</returns>
            public override bool IsBalanced(ref Node node) {
                int size = (int)node.size;
                if (size < finestParentSize || finestSplitRadius <= 0) return true;

                // Close the gaps far enough for one finest parent to overlap the node.
                int3 gap = math.max(finestSplitMin - (node.origin + size), node.origin - finestSplitMax) + finestParentSize;
                // A split node Balance levels down forces subdivision across its face.
                // Each step extends the split region along one axis by that finer node's width.
                // Take the largest available stride first. All smaller strides together are shorter.
                return !NeedsSplit(gap.x, gap.y, gap.z, size >> Balance, finestParentSize, Balance);
            }

            internal static bool NeedsSplit(int x, int y, int z, int stride, int seed, int balance) {
                for (; stride >= seed; stride >>= balance) {
                    int largest = math.max(x, math.max(y, z));
                    if (largest <= 0) return true;
                    if (largest >= 2 * stride) return false;
                    if (x == largest) x -= stride;
                    else if (y == largest) y -= stride;
                    else z -= stride;
                }
                return math.max(x, math.max(y, z)) <= 0;
            }

            /// <summary> Associates a <see cref="TerrainChunk"/> to the given octree node.
            /// See <see cref="Octree{T}.AddTerrainChunk(uint)"/> for more info. </summary>
            /// <param name="octreeIndex">The index within <see cref="Octree{T}.nodes"/> of the node whose chunk is being created.</param>
            protected override void AddTerrainChunk(uint octreeIndex) {
                ref Node node = ref nodes[octreeIndex];
                TerrainChunk nChunk;
                if (node.size == MinChunkSize) {
                    nChunk = new TerrainChunk.RealChunk(root, node.origin, (int)node.size, octreeIndex);
                } else {
                    nChunk = new TerrainChunk.VisualChunk(root, node.origin, (int)node.size, octreeIndex);
                }
                node.Chunk = chunks.Enqueue(nChunk);
                node.IsComplete = false;
            }

            /// <summary> Remaps the root node of the <see cref="BalancedOctree"/> to
            /// the closest exclusive(non-overlapping) position around the viewer.
            /// See <see cref="Octree{T}.RemapRoot(uint)"/> for more info. </summary>
            /// <param name="octreeNode">The index within <see cref="Octree{T}.nodes"/> of the 
            /// root node being remapped</param>
            /// <returns>Whether the chunk was remapped or not. A chunk is not remapped
            /// if it currently occupies the closest exclusive position. </returns>
            protected override bool RemapRoot(uint octreeNode) {
                ref Node node = ref nodes[octreeNode];
                int3 rootCoord = (node.origin - rootWindowOrigin) / rootSize;
                int3 offset = (rootCoord % RootDim + RootDim) % RootDim;

                int3 newOrigin = rootWindowOrigin + offset * rootSize;
                if (newOrigin.Equals(node.origin)) return true;

                //Force destroy it without creating zombies
                if (!node.IsLeaf) DestroySubtree(node.child);
                if (node.HasChunk) {
                    chunks.nodes[node.Chunk].Value.Destroy();
                    chunks.RemoveNode(node.Chunk);
                    node.ClearChunk();
                }
                node.origin = newOrigin;
                BuildTree(octreeNode);
                return false;
            }

            /// <summary>
            /// Predicts coarser face neighbors from the chunk lattice and the current split rule.
            /// </summary> <param name="index">The index of the octree node within the
            /// <see cref="octree">octree</see> structure. </param>
            /// <returns>A bitmask of 3 bytes describing the positive depth difference between the chunk and its neighbor in the
            /// <c>x, y, z</c> directions. The highest bit of every byte is set if describing the positive face</returns>
            public uint GetNeighborDepths(uint index) {
                Node node = nodes[index];
                int size = (int)node.size;
                if (size >= rootSize) return 0;

                int3 parentOrigin = AlignOrigin(node.origin, 2 * size);
                int3 rootWindowEnd = rootWindowOrigin + rootSize * RootDim;
                int maxDifference = math.min(Balance, math.floorlog2(rootSize / size));
                uint neighborDepths = 0;
                for (int axis = 0; axis < 3; axis++) {
                    // The face inside the parent borders a sibling or its descendants.
                    bool upperFace = node.origin[axis] != parentOrigin[axis];
                    int face = node.origin[axis] + (upperFace ? size : 0);
                    int3 acrossFace = node.origin;
                    acrossFace[axis] = upperFace ? face : face - 1;
                    if (math.any((acrossFace < rootWindowOrigin) | (acrossFace >= rootWindowEnd))) continue;

                    int difference = 0;
                    for (int level = 1; level <= maxDifference; level++) {
                        int neighborSize = size << level;
                        int3 neighborOrigin = AlignOrigin(acrossFace, neighborSize);
                        int neighborFace = neighborOrigin[axis] + (upperFace ? 0 : neighborSize);
                        if (neighborFace != face) break;

                        Node neighbor = new Node { origin = neighborOrigin, size = (uint)neighborSize };
                        if (!IsBalanced(ref neighbor)) break;
                        difference = level;
                    }
                    if (difference > 0)
                        neighborDepths |= (uint)(difference | (upperFace ? 0x80 : 0)) << (axis * 8);
                }
                return neighborDepths;
            }

            /// <summary>
            /// Determines whether an octree node has a coarser face neighbor.
            /// </summary> <param name="index"> The index of the octree node within the
            /// <see cref="octree">octree</see> structure.  </param>
            /// <returns>Whether or not the node is bordering a larger chunk</returns>
            public bool IsBordering(int index) => GetNeighborDepths((uint)index) != 0;
        }
    }
}

