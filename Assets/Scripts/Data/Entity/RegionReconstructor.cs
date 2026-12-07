using System;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Arterra.Engine.Terrain.Readback;
using static Arterra.Engine.Terrain.Readback.IVertFormat;
using Arterra.Configuration;
using System.Collections.Generic;
using Arterra.Data.Material;
using Arterra.Utils;
using Arterra.Data.Models;
using Arterra.Engine.Terrain.MeshGeneration;
using Arterra.Core.Storage;
using static Arterra.Core.Storage.SharedResourceManager;

public class RegionReconstructor{
    private static ComputeShader MarchRegion;
    private static int marchRegionKernel;
    private static RegionOffsets bufferOffsets;
    private static Material EditTerrainMat;
    private static Material EditLiquidMat;
    private static Material EditModelMat;
    private static CustomModelRenderer modelRenderer;
    private AsyncMeshReadback meshHandler;
    private GameObject regionObj;

    public static void PresetData() {
        GraphicsResourceContext gpuContext = GraphicsRendering;
        MarchRegion = Resources.Load<ComputeShader>("Compute/CGeometry/RegionMarch/MarchingCubes");
        marchRegionKernel = ComputeBindings.FindKernel(MarchRegion, "March");
        bufferOffsets = new RegionOffsets(Config.CURRENT.Quality.Terrain.value.mapChunkSize + 1, 0);
        Arterra.Engine.Terrain.Map.Creator.GeoGenOffsets wOffsets = Arterra.Engine.Terrain.Map.Creator.bufferOffsets;
        gpuContext.SetBuffer(MarchRegion, marchRegionKernel, "MapData", gpuContext.Work.Transfer);
        gpuContext.SetBuffer(MarchRegion, marchRegionKernel, "MapFlags", gpuContext.Work.Transfer);
        ComputeBindings.BindShared(gpuContext, MarchRegion, marchRegionKernel, gpuContext.Work.Scratch,
            "vertexes", "triangles", "triangleDict", "counter");
        gpuContext.SetInts(MarchRegion, "counterInd", new int[3]{wOffsets.vertexCounter, wOffsets.baseTriCounter, wOffsets.waterTriCounter});
        gpuContext.SetInt(MarchRegion, "meshSkipInc", 1); //we are only dealing with same size chunks in this model

        gpuContext.SetInt(MarchRegion, "bSTART_map", bufferOffsets.regionMapStart);
        gpuContext.SetInt(MarchRegion, "bSTART_flags", bufferOffsets.mapFlagStart);
        gpuContext.SetInt(MarchRegion, "bSTART_dict", wOffsets.dictStart);
        gpuContext.SetInt(MarchRegion, "bSTART_verts", wOffsets.vertStart);
        gpuContext.SetInt(MarchRegion, "bSTART_baseT", wOffsets.baseTriStart);
        gpuContext.SetInt(MarchRegion, "bSTART_waterT", wOffsets.waterTriStart);

        modelRenderer?.Release();
        modelRenderer = new CustomModelRenderer(gpuContext, wOffsets, gpuContext.Work.Transfer,
            bufferOffsets.regionMapStart, bufferOffsets.modelMetadataStart, flagsStart: bufferOffsets.mapFlagStart);
        if (EditModelMat == null) {
            EditModelMat = CoreUtils.CreateEngineMaterial("Arterra/Custom Model Preview");
            EditModelMat.EnableKeyword("INDIRECT");
        }

        if(EditTerrainMat == null) EditTerrainMat = CoreUtils.CreateEngineMaterial("Unlit/EditTerrain");
        if (EditLiquidMat == null) EditLiquidMat = CoreUtils.CreateEngineMaterial("Unlit/EditLiquid");

    }

    public RegionReconstructor() {
        regionObj = new GameObject("EditRegion");
    }

    public void ClearMesh() => meshHandler?.ReleaseAllGeometry();

    public void Release() {
        ClearMesh();
        GameObject.Destroy(regionObj);
    }

    // Metadata keys index the reconstructed map relative to cMin, after placement rotation.
    public void ReflectMesh(List<MapPlacement> change, int3 GCoord, int3 rot,
        Dictionary<uint, ModelRenderInfo> metadata = null) {
        GraphicsResourceContext gpuContext = GraphicsRendering;
        int3 cMin; int3 cMax; (cMin, cMax) = FindModificationMinMax(change, GCoord, rot);
        int3 cAxis = cMax - cMin; MapData[] map = CaptureBaseMap(cMin, cMax);
        metadata = metadata == null ? new() : new(metadata);
        uint[] flags = ApplyModificationToMap(change, map, metadata, GCoord, rot, cMax, cMin);
        gpuContext.SetBufferData(gpuContext.Work.Transfer, map, 0, bufferOffsets.regionMapStart, map.Length);
        gpuContext.SetBufferData(gpuContext.Work.Transfer, flags, 0, bufferOffsets.mapFlagStart, flags.Length);

        Arterra.Configuration.Quality.Terrain rSettings = Config.CURRENT.Quality.Terrain;
        regionObj.transform.localScale = Vector3.one * rSettings.lerpScale;
        regionObj.transform.position = CPUMapManager.GSToWS(cMin);

        GenerateRegionMesh(cAxis, rSettings.IsoLevel);
        modelRenderer.GenerateRegion(gpuContext, cAxis + 1, FlattenModelMetadata(metadata));
        meshHandler?.ReleaseAllGeometry();
        Bounds boundsOS = new((float3)cAxis / 2.0f, (float3)cAxis + 1);
        meshHandler = new AsyncMeshReadback(regionObj.transform, boundsOS);
        var wOffsets = Arterra.Engine.Terrain.Map.Creator.bufferOffsets;
        meshHandler.OffloadVerticesToGPU(wOffsets.vertexCounter);
        meshHandler.OffloadTrisToGPUNoRender(wOffsets.baseTriCounter, wOffsets.baseTriStart, (int)ReadbackMaterial.terrain);
        meshHandler.OffloadTrisToGPUNoRender(wOffsets.waterTriCounter, wOffsets.waterTriStart, (int)ReadbackMaterial.water);
        meshHandler.CreateRenderParamsForMaterial(wOffsets.baseTriCounter, (int)ReadbackMaterial.terrain, EditTerrainMat);
        meshHandler.CreateRenderParamsForMaterial(wOffsets.waterTriCounter, (int)ReadbackMaterial.water, EditLiquidMat);
        meshHandler.OffloadTrisToGPUNoRender(wOffsets.modelTriCounter, wOffsets.modelTriStart, (int)ReadbackMaterial.customModel);
        meshHandler.CreateRenderParamsForMaterial(wOffsets.modelTriCounter, (int)ReadbackMaterial.customModel, EditModelMat);
    }

    // Metadata keys index the supplied map, before its border padding is added.
    public void ReflectChunk(MapData[] map, int3 cSize, int3 GCoord,
        Dictionary<uint, ModelRenderInfo> metadata = null) {
        GraphicsResourceContext gpuContext = GraphicsRendering;
        map = CustomUtility.RescaleLinearMap(map, cSize, 2, 1); //Rescale so edges are gas
        cSize += 2;

        gpuContext.SetBufferData(gpuContext.Work.Transfer, map, 0, bufferOffsets.regionMapStart, map.Length);
        Arterra.Configuration.Quality.Terrain rSettings = Config.CURRENT.Quality.Terrain;
        uint[] flags = new uint[Mathf.CeilToInt(map.Length / 4.0f)];
        gpuContext.SetBufferData(gpuContext.Work.Transfer, flags, 0, bufferOffsets.mapFlagStart, flags.Length);
        GenerateRegionMesh(cSize - 1, rSettings.IsoLevel);
        modelRenderer.GenerateRegion(gpuContext, cSize - 2, FlattenModelMetadata(metadata), cSize, new int3(1));
        meshHandler?.ReleaseAllGeometry();

        regionObj.transform.localScale = Vector3.one * rSettings.lerpScale;
        regionObj.transform.position = CPUMapManager.GSToWS(GCoord - 1);

        Bounds boundsOS = new((float3)cSize / 2.0f, (float3)cSize);
        meshHandler = new AsyncMeshReadback(regionObj.transform, boundsOS);
        var wOffsets = Arterra.Engine.Terrain.Map.Creator.bufferOffsets;
        meshHandler.OffloadVerticesToGPU(wOffsets.vertexCounter);
        meshHandler.OffloadTrisToGPU(wOffsets.baseTriCounter, wOffsets.baseTriStart, (int)ReadbackMaterial.terrain);
        meshHandler.OffloadTrisToGPU(wOffsets.waterTriCounter, wOffsets.waterTriStart, (int)ReadbackMaterial.water);
        meshHandler.OffloadTrisToGPU(wOffsets.modelTriCounter, wOffsets.modelTriStart, (int)ReadbackMaterial.customModel);
    }

    public void BeginMeshReadback(Action<ReadbackTask<TVert>.SharedMeshInfo> cb) {
        if (meshHandler == null) return;
        meshHandler.BeginMeshReadback(cb);
    }

    private static (int3, int3) FindModificationMinMax(List<MapPlacement> change, int3 GCoord, int3 rot) {
        int3 min = int3.zero; int3 max = int3.zero;
        foreach (MapPlacement pt in change) {
            min = math.min(pt.map.Offset, min);
            max = math.max(pt.map.Offset, max);
        }
        int3 c1 = GCoord + math.mul(CustomUtility.RotationLookupTable[rot.y, rot.x, rot.z], min);
        int3 c2 = GCoord + math.mul(CustomUtility.RotationLookupTable[rot.y, rot.x, rot.z], max);
        return (math.min(c1, c2) - 1, math.max(c1, c2) + 1);
    }

    private static MapData[] CaptureBaseMap(int3 cMin, int3 cMax) {
        int3 cAxis = cMax - cMin + 1; int3 GCoord;
        MapData[] map = new MapData[cAxis.x * cAxis.y * cAxis.z];
        for (GCoord.x = cMin.x + 1; GCoord.x < cMax.x; GCoord.x++) {
            for (GCoord.y = cMin.y + 1; GCoord.y < cMax.y; GCoord.y++) {
                for (GCoord.z = cMin.z + 1; GCoord.z < cMax.z; GCoord.z++) {
                    int index = CustomUtility.irregularIndexFromCoord(GCoord - cMin, cAxis.yz);
                    map[index] = CPUMapManager.SampleMap(GCoord);
                } } }
        return map;
    }

    private static uint[] ApplyModificationToMap(List<MapPlacement> change, MapData[] map, Dictionary<uint, ModelRenderInfo> metadata, int3 GCoord, int3 rot, int3 cMax, int3 cMin) {
        bool any0 = false;
        int3 cAxis = cMax - cMin + 1;
        int numPoints = Mathf.CeilToInt(cAxis.x * cAxis.y * cAxis.z / 4.0f);
        uint[] flags = new uint[numPoints];
        foreach (MapPlacement placement in change) {
            MapSamplePoint pt = placement.map;
            int3 sCoord = GCoord + math.mul(CustomUtility.RotationLookupTable[rot.y, rot.x, rot.z], pt.Offset);
            int index = CustomUtility.irregularIndexFromCoord(sCoord - cMin, cAxis.yz);
            if (pt.check.OrFlag) {
                if (any0) continue;
                else any0 = true;
            }

            byte flag = 0;
            MapData sample = map[index];
            uint targetLiquid = pt.check.bounds.MinLiquid;
            uint targetSolid = pt.check.bounds.MinSolid + (pt.check.bounds.MaxSolid - pt.check.bounds.MinSolid) / 2;
            if (pt.HasMaterialCheck && !sample.IsGaseous && pt.material != sample.material)
                flag |= 0x2;
            else if (pt.check.bounds.MaxSolid < sample.SolidDensity || pt.check.bounds.MaxLiquid < sample.LiquidDensity)
                flag |= 0x2;
            else if (sample.SolidDensity < targetSolid || sample.LiquidDensity < targetLiquid) {
                flag |= 0x1;
                int placeMaterial = pt.HasMaterialCheck ? (int)pt.material : sample.material;
                map[index] = new MapData {
                    material = placeMaterial,
                    viscosity = (int)targetSolid,
                    density = (int)math.min(MapData.MaxDensity, targetSolid + targetLiquid)
                };
            };
            if (placement.modelInfo.Enabled && (flag & 1) != 0 && map[index].SolidDensity > sample.SolidDensity)
                metadata[(uint)index] = placement.modelInfo.Value.Rotate(rot);
            flags[index / 4] |= ((uint)flag & 0xFF) << ((index % 4) * 8);
        }
        return flags;
    }

    private static List<uint> FlattenModelMetadata(Dictionary<uint, ModelRenderInfo> metadata) {
        return metadata?.SelectMany(pair => new[] { pair.Key, pair.Value.Data }).ToList();
    }

    private static void GenerateRegionMesh(int3 regionSize, float IsoLevel) {
        GraphicsResourceContext gpuContext = GraphicsRendering;
        gpuContext.Work.ClearRange(gpuContext.Work.Scratch, 5, 0);
        gpuContext.SetInts(MarchRegion, ShaderIDProps.NumCubesPerAxis, new int[] { regionSize.x, regionSize.y, regionSize.z });
        gpuContext.SetFloat(MarchRegion, ShaderIDProps.IsoLevel, IsoLevel);

        MarchRegion.GetKernelThreadGroupSizes(marchRegionKernel, out uint tGSx, out uint tGSy, out uint tGSz);
        int3 numThreadsPerAxis = (int3)math.ceil((float3)(regionSize+1) / new float3(tGSx, tGSy, tGSz));
        gpuContext.Dispatch(MarchRegion, marchRegionKernel, numThreadsPerAxis.x, numThreadsPerAxis.y, numThreadsPerAxis.z);
    }

    public struct RegionOffsets : BufferOffsets {
        public int regionMapStart;
        public int mapFlagStart;
        public int modelMetadataStart;
        private int offsetStart; private int offsetEnd;
        /// <summary> The start of the buffer region that is used by the Regional Mesh generator.
        /// See <see cref="BufferOffsets.bufferStart"/> for more info. </summary>
        public int bufferStart{get{return offsetStart;}}
        /// <summary> The end of the buffer region that is used by the Regional Mesh generator.
        /// See <see cref="BufferOffsets.bufferEnd"/> for more info. </summary>
        public int bufferEnd{get{return offsetEnd;}}
        public RegionOffsets(int3 GridSize, int bufferStart) {
            int numOfPoints = (GridSize.x + 1) * (GridSize.y + 1) * (GridSize.z + 1);
            this.offsetStart = bufferStart;
            this.regionMapStart = bufferStart;
            this.mapFlagStart = regionMapStart + numOfPoints;
            modelMetadataStart = (mapFlagStart + Mathf.CeilToInt(numOfPoints / 4.0f) + 1) / 2;
            this.offsetEnd = (modelMetadataStart + numOfPoints) * 2;
        }
    }
}
