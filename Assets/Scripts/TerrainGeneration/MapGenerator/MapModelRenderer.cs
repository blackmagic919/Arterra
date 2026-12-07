using System.Collections.Generic;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Arterra.Data.Models;
using Arterra.Utils;
using Unity.Mathematics;
using UnityEngine;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Engine.Terrain.MeshGeneration {
    public sealed class CustomModelRenderer {
        private static ComputeShader shader;
        private static int modelCount;
        private static int scatterKernel;
        private static ModelKernels terrainKernels;

        private readonly struct ModelKernels {
            public readonly int Collect;
            public readonly int Emit;
            public readonly bool ExternalMap;

            public ModelKernels(ComputeShader shader, bool externalMap) {
                ExternalMap = externalMap && !ComputeBindings.SupportsDynamicTypedBindings;
                Collect = ExternalMap ? shader.FindKernel("CollectModelsExternalMap")
                    : ComputeBindings.FindKernel(shader, "CollectModels");
                Emit = ExternalMap ? shader.FindKernel("EmitModelsExternalMap")
                    : ComputeBindings.FindKernel(shader, "EmitModels");
            }
        }

        static CustomModelRenderer() {
            shader = Resources.Load<ComputeShader>("Compute/TerrainGeneration/BaseGeneration/CustomModels");
            scatterKernel = ComputeBindings.FindKernel(shader, "ScatterMetadata");
            terrainKernels = new ModelKernels(shader, externalMap: false);
        }

        // Called with the mesh generator's other presets, after Map.Creator establishes its offsets.
        public static void PresetData(GraphicsContextId graphicsContext = GraphicsContextId.Rendering) {
            var context = Graphics(graphicsContext);
            var offsets = Map.Creator.bufferOffsets;
            BindPreset(context, shader, terrainKernels, offsets, context.Work.Scratch, offsets.mapStart, 0);
        }

        private ComputeShader regionShader;
        private ModelKernels regionKernels;
        private Map.Creator.GeoGenOffsets regionOffsets;
        private int metadataStart;

        public CustomModelRenderer() { }

        public CustomModelRenderer(GraphicsResourceContext context, Map.Creator.GeoGenOffsets offsets,
            ComputeBuffer map, int mapStart, int metadataStart, bool compactVertices = false, int flagsStart = -1, float? isoLevel = null) {
            regionShader = Object.Instantiate(shader);
            if (compactVertices) regionShader.EnableKeyword("COMPACT_MODEL_VERTICES");
            regionOffsets = offsets;
            this.metadataStart = metadataStart;
            regionKernels = new ModelKernels(regionShader, externalMap: !ReferenceEquals(map, context.Work.Scratch));
            BindPreset(context, regionShader, regionKernels, offsets, map, mapStart, metadataStart, flagsStart, isoLevel);
        }

        public void Release() {
            if (regionShader != null) Object.DestroyImmediate(regionShader);
            regionShader = null;
        }

        private static void BindPreset(GraphicsResourceContext context, ComputeShader shader, ModelKernels kernels,
            Map.Creator.GeoGenOffsets offsets, ComputeBuffer map, int mapStart, int metadataStart, int flagsStart = -1, float? isoLevel = null) {
            context.SetFloat(shader, "IsoLevel", isoLevel ?? Config.CURRENT.Quality.Terrain.value.IsoLevel);
            modelCount = Config.CURRENT.Generation.Models.Reg.Count;
            context.SetInt(shader, "numModels", modelCount);
            context.SetInt(shader, "numMaterials", Config.CURRENT.Generation.Materials.value.MaterialDictionary.Count());
            context.SetInt(shader, "useModelFlags", flagsStart >= 0 ? 1 : 0);
            context.SetInt(shader, "bSTART_modelFlags", math.max(0, flagsStart));
            context.SetInt(shader, "bSTART_map", mapStart);
            context.SetInt(shader, "bSTART_metadata", metadataStart);
            context.SetInt(shader, "bSTART_modelDict", offsets.modelLutStart);
            context.SetInt(shader, "bSTART_models", offsets.modelStart);
            context.SetInt(shader, "bSTART_verts", offsets.vertStart);
            context.SetInt(shader, "bSTART_modelT", offsets.modelTriStart);
            context.SetInt(shader, "bCOUNT_models", offsets.modelCounter);
            context.SetInts(shader, "counterInd", new int[] { offsets.vertexCounter, offsets.modelTriCounter });

            ComputeBindings.BindShared(context, shader, scatterKernel, context.Work.Scratch, "modelDict");
            context.SetBuffer(shader, scatterKernel, "Metadata", context.Work.Transfer);
            if (ComputeBindings.SupportsDynamicTypedBindings || kernels.ExternalMap) {
                context.SetBuffer(shader, kernels.Collect, "MapData", map);
                context.SetBuffer(shader, kernels.Emit, "MapData", map);
            }
            context.SetBuffer(shader, kernels.Collect, "Metadata", context.Work.Transfer);
            ComputeBindings.BindShared(context, shader, kernels.Collect, context.Work.Scratch,
                "modelDict", "chunkModels", "counter");
            context.SetBuffer(shader, kernels.Emit, "ModelFlags", context.Work.Transfer);
            ComputeBindings.BindShared(context, shader, kernels.Emit, context.Work.Scratch,
                "chunkModels", "vertexes", "triangles", "counter");
        }

        public void GenerateRegion(GraphicsResourceContext context, int3 size, List<uint> entries = null,
            int3? mapSize = null, int3? mapOffset = null) {
            if (modelCount <= 2) return;
            if (entries != null && entries.Count != 0)
                context.SetBufferData(context.Work.Transfer, entries.ToArray(), 0, metadataStart * 2, entries.Count);
            Dispatch(context, regionShader, regionKernels, regionOffsets, size, mapSize ?? size, mapOffset ?? int3.zero,
                (entries?.Count ?? 0) / 2, mapOffset ?? int3.zero);
        }

        public void Generate(GraphicsResourceContext context, int chunkSize, int3? chunkCoord = null) {
            if (modelCount <= 2) return;

            var entries = new List<uint>();
            if (chunkCoord.HasValue && CPUMapManager.TryGetChunkInfo(chunkCoord.Value, out var chunk)) {
                foreach (var pair in chunk.MapMetaData) {
                    if (!pair.Value.TryGet(out ModelRenderInfo info)) continue;
                    entries.Add(pair.Key);
                    entries.Add(info.Data);
                }
            }

            int count = entries.Count / 2;
            if (entries.Count != 0) context.SetBufferData(context.Work.Transfer, entries.ToArray());
            Dispatch(context, shader, terrainKernels, Map.Creator.bufferOffsets, chunkSize, chunkSize + 3, new int3(1), count);
        }

        private static void Dispatch(GraphicsResourceContext context, ComputeShader shader, ModelKernels kernels,
            Map.Creator.GeoGenOffsets offsets, int3 size, int3 mapSize, int3 mapOffset, int count, int3 positionOffset = default) {
            context.SetInts(shader, ShaderIDProps.ModelPositionOffset, new int[] { positionOffset.x, positionOffset.y, positionOffset.z });
            context.SetInt(shader, ShaderIDProps.MetadataCount, count);
            context.SetInts(shader, ShaderIDProps.ModelGridSize, new int[] { size.x, size.y, size.z });
            context.SetInts(shader, ShaderIDProps.ModelMapSize, new int[] { mapSize.x, mapSize.y, mapSize.z });
            context.SetInts(shader, ShaderIDProps.ModelMapOffset, new int[] { mapOffset.x, mapOffset.y, mapOffset.z });

            if (count != 0) {
                shader.GetKernelThreadGroupSizes(scatterKernel, out uint threadGroupSize, out _, out _);
                int numThreads = Mathf.CeilToInt(count / (float)threadGroupSize);
                context.Dispatch(shader, scatterKernel, numThreads, 1, 1);
            }

            shader.GetKernelThreadGroupSizes(kernels.Collect, out uint tx, out uint ty, out uint tz);
            int3 groups = (int3)math.ceil((float3)size / new float3(tx, ty, tz));
            context.Dispatch(shader, kernels.Collect, groups.x, groups.y, groups.z);

            ComputeBuffer args = context.Args.CountToArgs(shader, context.Work.Scratch,
                countOffset: offsets.modelCounter, kernel: kernels.Emit);
            context.DispatchIndirect(shader, kernels.Emit, args);
        }
    }
}
