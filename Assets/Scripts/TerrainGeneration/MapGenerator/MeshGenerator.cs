using Unity.Mathematics;
using UnityEngine;
using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Arterra.Utils;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Engine.Terrain.MeshGeneration {
public class Creator {
    public GraphicsContextId GraphicsContext;

    private readonly CustomModelRenderer customModels = new();

    static ComputeShader dMeshGenerator;
    static ComputeShader transVoxelGenerator;
    static ComputeShader meshInfoCollector;
    private static readonly int marchKernel;
    private static readonly int transitionKernel;

    static Creator() {
        dMeshGenerator = Resources.Load<ComputeShader>("Compute/TerrainGeneration/BaseGeneration/CMarchingCubes");
        meshInfoCollector = Resources.Load<ComputeShader>("Compute/TerrainGeneration/BaseGeneration/BaseMapCollector");
        transVoxelGenerator = Resources.Load<ComputeShader>("Compute/TerrainGeneration/BaseGeneration/MarchTransitionCells");
        marchKernel = dMeshGenerator.FindKernel("March");
        transitionKernel = transVoxelGenerator.FindKernel("MarchTransition");
    }

    public Creator(GraphicsContextId graphicsContext = GraphicsContextId.Rendering) {
        GraphicsContext = graphicsContext;
    }

    public GraphicsResourceContext GetGraphicsContext() => Graphics(GraphicsContext);

    internal static bool AreBorderMapsReady(int3 origin, int depth, int chunkSize) =>
        VisitBorderMaps(origin, depth, chunkSize, null);

    internal void CollectMaps(GPUMapManager.Input input, int3 origin, int depth, int chunkSize) {
        var context = GetGraphicsContext();
        int kernel = meshInfoCollector.FindKernel("CollectOwn");
        BindMapSource(context, kernel, input, chunkSize);
        context.SetInt(meshInfoCollector, "_Visual", depth != 0 ? 1 : 0);
        DispatchCollector(context, kernel, new int3(chunkSize + 3));
        VisitBorderMaps(origin, depth, chunkSize, context);
    }

    private static bool VisitBorderMaps(int3 origin, int depth, int chunkSize, GraphicsResourceContext context) {
        bool visual = depth != 0;
        if (visual && !GPUMapManager.IsChunkRegisterable(origin / chunkSize, depth)) return true;

        int step = 1 << depth;
        int3 sampleOrigin = origin - step;
        int axis = chunkSize + 3;
        int3 sampleEnd = sampleOrigin + (axis - 1) * step + 1;
        return OctreeTerrain.octree.VisitLeaves(sampleOrigin, sampleEnd, (sourceOrigin, sourceDepth) => {
            if ((sourceDepth == depth && sourceOrigin.Equals(origin)) || (visual && sourceDepth > depth) ||
                !GPUMapManager.IsChunkRegisterable(sourceOrigin / chunkSize, sourceDepth)) return true;

            int sourceSize = chunkSize << sourceDepth;
            int3 first = (math.max(sourceOrigin - sampleOrigin, 0) + step - 1) / step;
            int3 limit = math.min((sourceOrigin + sourceSize - sampleOrigin + step - 1) / step, axis);
            if (math.any(first >= limit)) return true;

            if (context == null) {
                if (!OctreeTerrain.octree.TryGetLeafStatus(sourceOrigin, sourceDepth, out var status) ||
                    status.PublishMap == TerrainChunk.Status.State.Failed) return true;
                return status.PublishMap == TerrainChunk.Status.State.Finished &&
                    status.SetMap == TerrainChunk.Status.State.Finished &&
                    GPUMapManager.TryGetMeshSource(sourceOrigin, sourceDepth, out _);
            }
            if (GPUMapManager.TryGetMeshSource(sourceOrigin, sourceDepth, out var input))
                CollectNeighbor(context, input, sampleOrigin, step, sourceOrigin, 1 << sourceDepth,
                    first, limit - first, chunkSize, visual);
            return true;
        });
    }

    private static void CollectNeighbor(GraphicsResourceContext context, GPUMapManager.Input input, int3 sampleOrigin,
        int step, int3 sourceOrigin, int sourceStep, int3 first, int3 count, int chunkSize, bool visual) {
        int kernel = meshInfoCollector.FindKernel("CollectNeighbor");
        BindMapSource(context, kernel, input, chunkSize);
        context.SetInts(meshInfoCollector, "_SampleOrigin", ToInts(sampleOrigin));
        context.SetInt(meshInfoCollector, "_SampleStep", step);
        context.SetInts(meshInfoCollector, "_SourceOrigin", ToInts(sourceOrigin));
        context.SetInt(meshInfoCollector, "_SourceStep", sourceStep);
        context.SetInts(meshInfoCollector, "_FirstSample", ToInts(first));
        context.SetInts(meshInfoCollector, "_SampleCount", ToInts(count));
        context.SetInt(meshInfoCollector, "_Visual", visual ? 1 : 0);
        int radius = GPUMapManager.numChunksRadius;
        context.SetInts(meshInfoCollector, "_CacheMin", ToInts(OctreeTerrain.ViewPosCS - radius));
        context.SetInts(meshInfoCollector, "_CacheEnd", ToInts(OctreeTerrain.ViewPosCS + radius + 1));
        DispatchCollector(context, kernel, count);
    }

    private static int[] ToInts(int3 v) => new[] { v.x, v.y, v.z };

    private static void BindMapSource(GraphicsResourceContext context, int kernel, GPUMapManager.Input input, int chunkSize) {
        context.SetBuffer(meshInfoCollector, kernel, "_SourceMap", input.Buffer);
        context.SetBuffer(meshInfoCollector, kernel, "MapData", context.Work.Scratch);
        context.SetInt(meshInfoCollector, "bSTART_map", Map.Creator.bufferOffsets.mapStart);
        context.SetInt(meshInfoCollector, "numPointsPerAxis", chunkSize + 3);
        context.SetInt(meshInfoCollector, "mapChunkSize", chunkSize);
        context.SetInt(meshInfoCollector, "_SourceOffset", input.Offset);
        context.SetInt(meshInfoCollector, "_SourcePadded", input.Padded ? 1 : 0);
        context.SetInt(meshInfoCollector, "_SourcePacked", input.Packed ? 1 : 0);
    }

    private static void DispatchCollector(GraphicsResourceContext context, int kernel, int3 count) {
        meshInfoCollector.GetKernelThreadGroupSizes(kernel, out uint x, out uint y, out uint z);
        var group = new int3((int)x, (int)y, (int)z);
        int3 dispatch = (count + group - 1) / group;
        context.Dispatch(meshInfoCollector, kernel, dispatch.x, dispatch.y, dispatch.z);
    }

    public static void PresetData(GraphicsContextId graphicsContext = GraphicsContextId.Rendering) {
        GraphicsResourceContext gpuContext = Graphics(graphicsContext);
        Configuration.Quality.Terrain rSettings = Config.CURRENT.Quality.Terrain;
        Map.Creator.GeoGenOffsets bufferOffsets = Map.Creator.bufferOffsets;
        BindMeshScratch(gpuContext, dMeshGenerator, marchKernel);
        gpuContext.SetInts(dMeshGenerator, "counterInd", new int[3]{bufferOffsets.vertexCounter, bufferOffsets.baseTriCounter, bufferOffsets.waterTriCounter});
        gpuContext.SetInt(dMeshGenerator, "meshSkipInc", 1); //we are only dealing with same size chunks in this model

        gpuContext.SetInt(dMeshGenerator, "bSTART_map", bufferOffsets.mapStart);
        gpuContext.SetInt(dMeshGenerator, "bSTART_dict", bufferOffsets.dictStart);
        gpuContext.SetInt(dMeshGenerator, "bSTART_verts", bufferOffsets.vertStart);
        gpuContext.SetInt(dMeshGenerator, "bSTART_baseT", bufferOffsets.baseTriStart);
        gpuContext.SetInt(dMeshGenerator, "bSTART_waterT", bufferOffsets.waterTriStart);

        BindMeshScratch(gpuContext, transVoxelGenerator, transitionKernel);
        gpuContext.SetBuffer(transVoxelGenerator, transitionKernel, "FaceProperty", gpuContext.Work.Transfer);
        gpuContext.SetInts(transVoxelGenerator, "counterInd", new int[3]{bufferOffsets.vertexCounter, bufferOffsets.baseTriCounter, bufferOffsets.waterTriCounter});

        gpuContext.SetInt(transVoxelGenerator, "bSTART_map", bufferOffsets.mapStart);
        gpuContext.SetInt(transVoxelGenerator, "bSTART_dict", bufferOffsets.dictStart);
        gpuContext.SetInt(transVoxelGenerator, "bSTART_verts", bufferOffsets.vertStart);
        gpuContext.SetInt(transVoxelGenerator, "bSTART_baseT", bufferOffsets.baseTriStart);
        gpuContext.SetInt(transVoxelGenerator, "bSTART_waterT", bufferOffsets.waterTriStart);


        CustomModelRenderer.PresetData(graphicsContext);
    }

    private static void BindMeshScratch(GraphicsResourceContext context, ComputeShader shader, int kernel) {
        ComputeBuffer scratch = context.Work.Scratch;
        context.SetBuffer(shader, kernel, "MeshScratch", scratch);
    }
    public void GenerateModels(int chunkSize, int3? chunkCoord = null) =>
        customModels.Generate(GetGraphicsContext(), chunkSize, chunkCoord);

    /// <summary> Generates the visual mesh for a chunk based off the map data stored in the <see cref="GraphicsGeneration.Work.Scratch">working buffer</see>.
    /// The mesh is generated using the marching cubes algorithm and is stored in a distributed form within the buffer in a way that avoids
    /// duplicated vertex information. Terrain and liquid triangles are generated here; custom model geometry is appended afterward. </summary>
    /// <remarks>See <see href="https://paulbourke.net/geometry/polygonise/">here</see> to learn about marching cubes. </remarks>
    /// <param name="chunkSize">The resolution of the mesh generated for the chunk; the amount of cubes marched per axis of the chunk.</param>
    /// <param name="IsoLevel">The density of the surface of the terrain. See <see cref="Quality.Terrain.IsoLevel"/> for more info.</param>
    public void GenerateMesh(int chunkSize, float IsoLevel, bool customModels = true)
    {
        GraphicsResourceContext gpuContext = GetGraphicsContext();
        int numCubesAxes = chunkSize;
        int numPointsAxes = numCubesAxes + 1;
        gpuContext.Work.ClearRange(gpuContext.Work.Scratch, 5, 0);
        gpuContext.SetInt(dMeshGenerator, ShaderIDProps.RenderCustomModels, customModels ? 1 : 0);
        gpuContext.SetInt(transVoxelGenerator, ShaderIDProps.RenderCustomModels, customModels ? 1 : 0);

        gpuContext.SetFloat(dMeshGenerator, ShaderIDProps.IsoLevel, IsoLevel);
        gpuContext.SetInt(dMeshGenerator, ShaderIDProps.NumCubesPerAxis, numCubesAxes);
        gpuContext.SetInt(dMeshGenerator, ShaderIDProps.NumPointsPerAxis, numPointsAxes);

        dMeshGenerator.GetKernelThreadGroupSizes(marchKernel, out uint threadGroupSize, out _, out _);
        int numThreadsPerAxis = Mathf.CeilToInt(numPointsAxes / (float)threadGroupSize);

        gpuContext.Dispatch(dMeshGenerator, marchKernel, numThreadsPerAxis, numThreadsPerAxis, numThreadsPerAxis);
    }

    /// <summary> Generates the transition mesh for a chunk based off the map data stored in the <see cref="GraphicsGeneration.Work.Scratch">working buffer</see>
    /// and the resolution of the neighboring chunks that the current chunk is to blend with. The transition mesh is generated using the <see href="https://transvoxel.org/">
    /// transvoxel algorithm </see> which allows for smooth transitions between chunks of exactly twice the resolution. This function layers multiple transition
    /// meshes to allow for transitions between chunks of any power of 2 difference in resolution, thus supporting any octree <see cref="Quality.Terrain.Balance">
    /// balance factor</see>. </summary>
    /// <remarks> The time complexity of this function is O(m*n^2) where n is the resolution of the chunk and
    /// m the number of transition faces necessary to blend between a chunk and all of its neighbors. </remarks>
    /// <param name="neighborDepths">A bitmap describing the potential difference in depth between this chunk and its neighbors,
    /// used in generating transition information. See <see cref="OctreeTerrain.BalancedOctree.GetNeighborDepths(uint)"/> and <see cref="Generator.GenerateTransition(uint, int, float)"/>
    /// for more info.</param>
    /// <param name="chunkSize">The resolution of the mesh generated for the transition face; the amount of cubes marched per axis of the face.</param>
    /// <param name="IsoLevel">The density of the surface of the terrain. See <see cref="Quality.Terrain.IsoLevel"/> for more info.</param>
    public void GenerateTransition(uint neighborDepths, int chunkSize, float IsoLevel){
        GraphicsResourceContext gpuContext = GetGraphicsContext();
        int numCubesAxis = chunkSize;
        int numPointsAxis = numCubesAxis + 1;
        TransFaceInfo[] transFaces = GetNeighborFaces(neighborDepths, numPointsAxis);
        int numTransFaces = transFaces.Length; if(numTransFaces == 0) return;
        gpuContext.SetBufferData(
            gpuContext.Work.Transfer,
            transFaces, 0, 0, numTransFaces);

        gpuContext.SetFloat(transVoxelGenerator, ShaderIDProps.IsoLevel, IsoLevel);
        gpuContext.SetInt(transVoxelGenerator, ShaderIDProps.NumCubesPerAxis, numCubesAxis);
        gpuContext.SetInt(transVoxelGenerator, ShaderIDProps.NumPointsPerAxis, numPointsAxis);
        gpuContext.SetInt(transVoxelGenerator, ShaderIDProps.NumTransFaces, numTransFaces);
        transVoxelGenerator.GetKernelThreadGroupSizes(transitionKernel, out uint threadGroupSize, out _, out _);
        //Only half the threads are used because each grid covers 2^2 faces
        int numThreadsPerAxis = Mathf.CeilToInt(numPointsAxis / ((float)threadGroupSize * 2));
        gpuContext.Dispatch(transVoxelGenerator, transitionKernel, numThreadsPerAxis, numThreadsPerAxis, numTransFaces);
    }

    private TransFaceInfo[] GetNeighborFaces(uint neighborDepths, int numPointsAxes){
        int dictSizeBase = numPointsAxes * numPointsAxes * numPointsAxes * 3;
        int dictSizeFace = numPointsAxes * numPointsAxes * 2;

        float transWidth = Config.CURRENT.Quality.Terrain.value.transitionWidth;
        List<TransFaceInfo> transFaces = new List<TransFaceInfo>();
        for(int n = 0; n < 3; n++){
            uint nDepth = (neighborDepths >> (8 * n)) & 0x7F;
            bool isUpper = ((neighborDepths >> (8 * n)) & 0x80) != 0;
            for(int i = 0; i < nDepth; i++){
                TransFaceInfo faceInfo = new ();
                faceInfo.transWidth = transWidth / nDepth;
                faceInfo.transStart = (nDepth-i) * faceInfo.transWidth;
                faceInfo.dictStart = (uint)((transFaces.Count + n) * dictSizeFace + dictSizeBase);

                faceInfo.Align((uint)((isUpper ? 3 : 0) + n));
                faceInfo.SkipInc((uint)(1 << i));
                faceInfo.MergeFace(i == 0);
                faceInfo.IsEnd(i == nDepth - 1);
                transFaces.Add(faceInfo);
            }
        } return transFaces.ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TransFaceInfo{
        public float transWidth;
        public float transStart;
        public uint dictStart;
        public uint data;

        public void Align(uint value){
            data = (data & 0xFFFFFF00) | (value & 0xFF);
        }
        public void SkipInc(uint value){
            data = (data & 0xFFFF00FF) | ((value & 0xFF) << 8);
        }
        public void IsEnd(bool value) {
            data = (data & 0x7FFFFFFF) | (value ? 0x80000000 : 0);
        }
        public void MergeFace(bool value){
            data = (data & 0xBFFFFFFF) | (value ? 0x40000000u : 0);
        }
    }


}}
