using UnityEngine;
using Unity.Mathematics;
using Arterra.Configuration;
using Arterra.Engine.Terrain.Readback;
using Arterra.Data.Structure;
using Arterra.Utils;
using Arterra.Core.Storage;
using Arterra.Data.Entity;
using Arterra.Data.Entity.Behavior;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Engine.Terrain.Structure{
/// <summary>
/// A manager unique for every terrain chunk responsible for creating and holding onto
/// intermediate structure information required by the chunk during the terrain generation process.
/// generation process.
/// </summary>
public class Creator
{
    public GraphicsContextId GraphicsContext;

    public Creator(GraphicsContextId graphicsContext = GraphicsContextId.Generation) {
        GraphicsContext = graphicsContext;
    }

    public GraphicsResourceContext GetGraphicsContext() => Graphics(GraphicsContext);

    /// <summary>
    /// The address of the generated structure information for this chunk. The location within
    /// <see cref="Configuration.Quality.MemoryOccupancyBalancer.addressBuffers"/> of the address within
    /// /// <see cref="Configuration.Quality.MemoryOccupancyBalancer.Storage"/>
    /// of the beginning of the structure information for this chunk.
    /// </summary>
    public uint StructureDataIndex;
    public const int STRUCTURE_STRIDE_WORD = 3 + 1;

    /// <summary>  Releases any intermediate structure information sheld by this instance. Call this to ensure
    /// that no memory is being held by a chunk being disposed. See <seealso cref="StructureDataIndex"/>. </summary>
    public void ReleaseStructure()
    {
        if(StructureDataIndex == 0) return;
        GetGraphicsContext().Memory.ReleaseMemory(this.StructureDataIndex);
        StructureDataIndex = 0;
    }

    /// <summary> Finds all structures that intersect with the current chunk's boundaries. Planned structures are represented
    /// through their <i>origin</i>, <i>structure index</i>, and <i>rotation</i> relative to the chunk's origin.
    /// Planning structures encompasses the first two steps of structure generation, <see href="https://blackmagic919.github.io/AboutMe/2024/06/08/Structure%20Planning/">
    /// planning </see> and <see href="https://blackmagic919.github.io/AboutMe/2024/06/16/Structure-Pruning/">>pruning</see>, and is
    /// necessary to ensure structures across chunk boundaries are recognized and generated correctly. </summary>
    /// <remarks>Structures are sampled in a deterministic manner meaning that the same structures
    /// will be generated in the same location in the same world regardless of any other factors. </remarks>
    /// <param name="readback" >The <see cref="AsyncGenInfoReadback"/> task responsible for batching intermediate generation
    /// information to be readback to the CPU.</param>
    /// <param name="offset">The grid-space origin of the Jigsaw planning tile.</param>
    /// <param name="chunkSize">The size of the chunk a <see cref="TerrainChunk.RealChunk">real chunk</see> in grid space. The atomic
    /// unit for guaranteed determinstic sampling of chunk structures. </param>
    /// <param name="IsoLevel">The density of the surface of the terrain. See <see cref="Configuration.Quality.Terrain.IsoLevel"/> for more info. </param>
    /// <param name="depth"> The distance of the chunk from a leaf node within the <see cref="OctreeTerrain.octree">chunk octree</see>. Identifies
    /// the size of the chunk relative to a <see cref="TerrainChunk.RealChunk"> real chunk </see>. See <see cref="TerrainChunk.depth"/> for more info. </param>
    public void PlanStructuresGPU(AsyncGenInfoReadback readback, int3 offset, int chunkSize, float IsoLevel, int depth=0, int3? regionMin = null, int3? regionMax = null)
    {
        GraphicsResourceContext gpuContext = GetGraphicsContext();
        ReleaseStructure();
        //Sample system structures
        int skip = 1 << depth;
        bool plannedSystems = Jigsaw.Generator.PlanStructureSystems(offset, checked(chunkSize * skip), depth, IsoLevel);
        int clearStart = plannedSystems ? offsets.sampleCounter : offsets.structureCounter;
        gpuContext.Work.ClearRange(gpuContext.Work.Scratch, offsets.tempCounter - clearStart + 1, clearStart);

        int3 sampleMin = regionMin ?? offset;
        int3 sampleMax = regionMax ?? (offset + chunkSize * skip);
        bool useCache = GraphicsContext == GraphicsContextId.Generation;
        if (useCache) {
            GPUStructureManager.PrepareRegular(StructureLoDSampler,
                sampleMin - skip / 2, sampleMax + skip / 2, offset, IsoLevel);
            GPUStructureManager.RestoreRegular();
        }
        SampleStructureLoD(Config.CURRENT.Generation.Structures.value.maxLoD,
            sampleMin - skip / 2, sampleMax + skip / 2, offset, useCache);
        IdentifyStructures(offset, IsoLevel, useCache);

        this.StructureDataIndex = gpuContext.Memory.AllocateMemory(
            gpuContext.Work.Scratch,
            STRUCTURE_STRIDE_WORD, offsets.prunedCounter);
        int genPtAddress = readback.AddGenPoints(
            gpuContext.Work.Scratch,
            offsets.genPointCounter, offsets.tempCounter);
        TranscribeStructures(gpuContext.Memory.Address, StructureDataIndex, genPtAddress);
    }

    /// <summary> Applies the planned structures to the current chunk. Structures with <see cref="StructureData.MapData"/>
    /// enabled write their voxel data onto the chunk map in working memory. This must be called after the chunk's base map has been populated through
    /// <see cref="Map.GenerateBaseData(Vector3, uint, int, int, float)"/>. </summary>
    /// <remarks>The time complexity of this operation is O(n) with respect to the size of the largest structure within the chunk.</remarks>
    /// <param name="chunkSize">The size of the chunk a <see cref="TerrainChunk.RealChunk">real chunk</see> in grid space.</param>
    /// <param name="skipInc">The distance in grid space between two adjacent samples in the chunk's terrain map. Used to convert
    /// a structure's coordinate from grid space to map space(the location within the chunk's terrain map). </param>
    /// <param name="mapStart">The start of the chunk's terrain map within the <see cref="GraphicsGeneration.Work.Scratch"/>. See <see cref="Map.GeoGenOffsets.rawMapStart"/>
    /// for more info. </param>
    /// <param name="IsoLevel">The density of the surface of the terrain. See <see cref="Configuration.Quality.Terrain.IsoLevel"/> for more info.</param>
    /// <param name="sampleOffset">The world-space offset used when sampling or seeding structure placement for this chunk.</param>
    /// <param name="wChunkSize">The axis size of the chunk's terrain map as it currently is in <see cref="GenerationBuffer"> working memory </see>.</param>
    /// <param name="wOffset">The offset within the chunk's map generated structures will be transcribed to. If the chunk's map
    /// extends beyond what it exclusively contains, this should be used to indicate the axis offest relative to the chunk map's first
    /// entry of the first entry exclusively contained by the chunk. </param>
    public void GenerateStrucutresGPU(int chunkSize, int skipInc, int mapStart, float IsoLevel, float3 sampleOffset, int wChunkSize = -1, int wOffset = 0, int3? clipStart = null, int3? clipEnd = null)
    {
        if (StructureDataIndex == 0) return;
        GraphicsResourceContext gpuContext = GetGraphicsContext();
        if(wChunkSize == -1) wChunkSize = chunkSize;
        ComputeBuffer blockSource = gpuContext.Memory.GetBlockBuffer(StructureDataIndex);
        ComputeBuffer structCount = GetStructCount(blockSource, gpuContext.Memory.Address, (int)StructureDataIndex, STRUCTURE_STRIDE_WORD);
        ApplyStructures(blockSource, gpuContext.Memory.Address, structCount,
                (int)StructureDataIndex, mapStart, chunkSize, skipInc, sampleOffset, wOffset, wChunkSize, IsoLevel, clipStart ?? 0, clipEnd ?? new int3(chunkSize));

        return;
    }

    /*
    public ComputeBuffer AnalyzeCaveTerrain(ComputeBuffer points, ComputeBuffer count, Vector3 offset, int chunkSize, int maxPoints){
        ComputeBuffer coarseDetail = AnalyzeNoiseMapGPU(points, count, meshSettings.CoarseTerrainNoise, offset, 1, chunkSize, maxPoints, false, true, false, tempBuffers);
        ComputeBuffer fineDetail = AnalyzeNoiseMapGPU(points, count, meshSettings.CoarseTerrainNoise, offset, 1, chunkSize, maxPoints, false, true, false, tempBuffers);

        return null;
    }*/


    static ComputeShader StructureLoDSampler;//
    static int structureLodKernel;
    static ComputeShader StructureIdentifier;//
    static ComputeShader structureChunkGenerator;//
    static ComputeShader structureDataTranscriber;//
    static ComputeShader structureSizeCounter;//

    const int SAMPLE_STRIDE_WORD = 3 + 1;
    const int CHECK_STRIDE_WORD = 2;

    /// <summary> The offsets within the <see cref="GraphicsGeneration.Work.Scratch"> working buffer </see> of different
    /// logical regions used for different tasks during the terrain generation process. See <see cref="StructureOffsets"/>
    /// for more information. </summary>
    public static StructureOffsets offsets;

    static Creator(){
        StructureLoDSampler = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureLODSampler");
        structureLodKernel = ComputeBindings.FindKernel(StructureLoDSampler, "CSMain");
        StructureIdentifier = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureIdentifier");
        structureChunkGenerator = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureChunkGenerator");
        structureDataTranscriber = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/TranscribeStructPoints");
        structureSizeCounter = Resources.Load<ComputeShader>("Compute/TerrainGeneration/Structures/StructureSizeCounter");
    }


    private static int CalculateMaxStructurePoints(int gridSize, int maxLoD, int chunkSize, int depth,
        float checksPerCell, float falloff) {
        int total = 0;
        int skip = 1 << depth;
        for (int lod = 0; lod <= maxLoD; lod++) {
            int span = checked(chunkSize * skip + 2 * (skip / 2) + (lod + 1) * gridSize - 1);
            int axis = checked((span + gridSize - 1) / gridSize + 1);
            int points = Mathf.CeilToInt(checksPerCell * Mathf.Pow(falloff, -lod));
            total = checked(total + axis * axis * axis * points);
        }
        return total;
    }

    /// <summary>
    /// Presets all compute-shaders used in the structure generator by acquiring them and
    /// binding any constant values(information derived from the world's settings that
    /// won't change until the world is unloaded) to them. Referenced by
    /// <see cref="SystemProtocol.Startup"/> </summary>
    public static void PresetData(GraphicsContextId graphicsContext = GraphicsContextId.Generation)
    {
        GraphicsResourceContext gpuContext = Graphics(graphicsContext);
        Generation structures = Config.CURRENT.Generation.Structures.value;
        Configuration.Quality.Terrain rSettings = Config.CURRENT.Quality.Terrain.value;
        int gridSize = structures.EffectiveGridSize;
        float checksPerCell = structures.StructureChecksPerChunk;
        int maxStructurePoints = CalculateMaxStructurePoints(gridSize, structures.maxLoD,
            rSettings.mapChunkSize, rSettings.MaxStructureDepth, checksPerCell, structures.LoDFalloff);
        int systemCapacity = Jigsaw.Generator.MaxStructuresForDepth(rSettings.mapChunkSize, rSettings.MaxStructureDepth);
        int maxChecks = 0;
        foreach (var structure in structures.StructureDictionary.Reg)
            maxChecks = math.max(maxChecks, structure.checks.value?.Count ?? 0);
        offsets = new StructureOffsets(maxStructurePoints, systemCapacity, maxChecks, 0);
        if (offsets.bufferEnd > gpuContext.Work.Scratch.count)
            throw new System.InvalidOperationException("Structure planning exceeds generation scratch capacity.");

        gpuContext.SetInt(StructureLoDSampler, "maxLOD", structures.maxLoD);
        gpuContext.SetInt(StructureLoDSampler, "structureGridSize", gridSize);
        gpuContext.SetFloat(StructureLoDSampler, "numPoints0", checksPerCell);
        gpuContext.SetFloat(StructureLoDSampler, "LoDFalloff", structures.LoDFalloff);
        ComputeBindings.BindShared(gpuContext, StructureLoDSampler, structureLodKernel, gpuContext.Work.Scratch,
            "structures", "counter");
        if (GPUStructureManager.Initialized)
            GPUStructureManager.BindRegularSampler(gpuContext, StructureLoDSampler, structureLodKernel);
        if (graphicsContext == GraphicsContextId.Generation)
            GPUStructureManager.PresetRegularTranscriber(structureDataTranscriber, offsets);
        gpuContext.SetInt(StructureLoDSampler, "bSTART", offsets.sampleStart);
        gpuContext.SetInt(StructureLoDSampler, "bCOUNTER", offsets.sampleCounter);

        SetStructIDSettings(StructureIdentifier, gpuContext);

        int kernel = ComputeBindings.FindKernel(StructureIdentifier, "Identify");
        ComputeBindings.BindShared(gpuContext, StructureIdentifier, kernel, gpuContext.Work.Scratch,
            "structurePlan", "genStructures", "structureChecks", "counter");
        kernel = ComputeBindings.FindKernel(StructureIdentifier, "Check");
        ComputeBindings.BindShared(gpuContext, StructureIdentifier, kernel, gpuContext.Work.Scratch,
            "structureChecks", "genStructures", "counter");
        kernel = ComputeBindings.FindKernel(StructureIdentifier, "Prune");
        ComputeBindings.BindShared(gpuContext, StructureIdentifier, kernel, gpuContext.Work.Scratch,
            "genStructures", "counter");
        gpuContext.SetInt(StructureIdentifier, "bSTART_plan", offsets.sampleStart);
        gpuContext.SetInt(StructureIdentifier, "bSTART_check", offsets.checkStart);
        gpuContext.SetInt(StructureIdentifier, "bSTART_struct", offsets.structureStart);
        gpuContext.SetInt(StructureIdentifier, "bSTART_prune", offsets.prunedStart);
        gpuContext.SetInt(StructureIdentifier, "regularCacheLoDStart", offsets.regularCacheLoDStart);

        gpuContext.SetInt(StructureIdentifier, "bCOUNT_plan", offsets.sampleCounter);
        gpuContext.SetInt(StructureIdentifier, "bCOUNT_check", offsets.checkCounter);
        gpuContext.SetInt(StructureIdentifier, "bCOUNT_struct", offsets.structureCounter);
        gpuContext.SetInt(StructureIdentifier, "bCOUNT_prune", offsets.prunedCounter);
        gpuContext.SetInt(StructureIdentifier, "bCOUNT_genPoints", offsets.genPointCounter);

        kernel = ComputeBindings.FindKernel(structureDataTranscriber, "Transcribe");
        ComputeBindings.BindShared(gpuContext, structureDataTranscriber, kernel, gpuContext.Work.Scratch,
            "counter", "structPoints");
        if (!ComputeBindings.SupportsDynamicTypedBindings) {
            kernel = structureDataTranscriber.FindKernel("TranscribeSharedHeap");
            ComputeBindings.BindShared(gpuContext, structureDataTranscriber, kernel, gpuContext.Work.Scratch);
        }
        gpuContext.SetInt(structureDataTranscriber, "bSTART_struct", offsets.prunedStart);
        gpuContext.SetInt(structureDataTranscriber, "bCOUNT_struct", offsets.prunedCounter);
        gpuContext.SetInt(structureDataTranscriber, "bCOUNT_genPointWrite", offsets.genPointWriteCounter);
        gpuContext.SetInt(structureDataTranscriber, "GPConfig", (int)GenPoint.GenType.StructureMeta);

        kernel = ComputeBindings.FindKernel(structureChunkGenerator, "CollectPlacements");
        ComputeBindings.BindShared(gpuContext, structureChunkGenerator, kernel, gpuContext.Work.Scratch,
            "counter", "mapPlacements");
        kernel = ComputeBindings.FindKernel(structureChunkGenerator, "ApplyMapData");
        ComputeBindings.BindShared(gpuContext, structureChunkGenerator, kernel, gpuContext.Work.Scratch,
            "counter", "mapPlacements", "chunkData");
        kernel = ComputeBindings.FindKernel(structureChunkGenerator, "ApplyModifications");
        ComputeBindings.BindShared(gpuContext, structureChunkGenerator, kernel, gpuContext.Work.Scratch,
            "counter", "mapPlacements", "chunkData");
        kernel = ComputeBindings.FindKernel(structureChunkGenerator, "CopyModifiedMap");
        ComputeBindings.BindShared(gpuContext, structureChunkGenerator, kernel, gpuContext.Work.Scratch,
            "counter", "chunkData");

        if (graphicsContext == GraphicsContextId.Generation)
            Jigsaw.Generator.Initialize();
    }

    public void SetStructIDSettings(ComputeShader cs, float additionalSurfacePenetrationDepth = 0f) {
        SetStructIDSettings(cs, GetGraphicsContext(), additionalSurfacePenetrationDepth);
    }

    private static void SetStructIDSettings(ComputeShader cs, GraphicsResourceContext gpuContext,
        float additionalSurfacePenetrationDepth = 0f) {
        Data.Generation.Map mesh = Config.CURRENT.Generation.Terrain.value;
        Data.Generation.Surface surface = Config.CURRENT.Generation.Surface.value;

        gpuContext.SetInt(cs, "caveFreqSampler", mesh.CaveFrequencyIndex);
        gpuContext.SetInt(cs, "caveSizeSampler", mesh.CaveSizeIndex);
        gpuContext.SetInt(cs, "caveShapeSampler", mesh.CaveShapeIndex);
        gpuContext.SetInt(cs, "caveCoarseSampler", mesh.CoarseTerrainIndex);
        gpuContext.SetInt(cs, "caveFineSampler", mesh.FineTerrainIndex);

        gpuContext.SetInt(cs, "continentalSampler", surface.ContinentalIndex);
        gpuContext.SetInt(cs, "erosionSampler", surface.ErosionIndex);
        gpuContext.SetInt(cs, "majorWarpSampler", surface.MajorWarpIndex);
        gpuContext.SetInt(cs, "minorWarpSampler", surface.MinorWarpIndex);
        gpuContext.SetInt(cs, "squashSampler", surface.SquashIndex);
        gpuContext.SetInt(cs, "InfHeightSampler", surface.InfHeightIndex);
        gpuContext.SetInt(cs, "atmosphereSampler", surface.AtmosphereIndex);

        gpuContext.SetFloat(cs, "maxInfluenceHeight", surface.MaxInfluenceHeight);
        gpuContext.SetFloat(cs, "maxTerrainHeight", surface.MaxTerrainHeight);
        gpuContext.SetFloat(cs, "squashHeight", surface.MaxSquashHeight);
        gpuContext.SetFloat(cs, "heightOffset", surface.terrainOffset);
        gpuContext.SetFloat(cs, "heightSFalloff", mesh.heightFalloff);
        gpuContext.SetFloat(cs, "waterHeight", mesh.waterHeight);
        gpuContext.SetFloat(cs, "atmoStrength", mesh.atmosphereFalloff);
        gpuContext.SetFloat(cs, "densityDistanceBand", mesh.DensityDistanceBand);
        Surface.Creator.BindSurfaceInfluenceMinimum(gpuContext, cs, additionalSurfacePenetrationDepth);
    }

    /// <summary>Samples the fixed structure grid over inclusive grid-space bounds.</summary>
    public void SampleStructureLoD(int maxLoD, int3 gridMin, int3 gridMax, int3 planOrigin, bool useCache = false) {
        GraphicsResourceContext gpuContext = GetGraphicsContext();
        if (!useCache) gpuContext.SetInt(StructureLoDSampler, "readRegularCache", 0);
        int gridSize = Config.CURRENT.Generation.Structures.value.EffectiveGridSize;
        int reach = (maxLoD + 1) * gridSize - 1;
        int3 size = GridCell(gridMax, gridSize) - GridCell(gridMin - reach, gridSize) + 1;
        int numCells = checked(size.x * size.y * size.z);

        gpuContext.SetInts(StructureLoDSampler, "gridMin", gridMin.x, gridMin.y, gridMin.z);
        gpuContext.SetInts(StructureLoDSampler, "gridMax", gridMax.x, gridMax.y, gridMax.z);
        gpuContext.SetInts(StructureLoDSampler, "planOrigin", planOrigin.x, planOrigin.y, planOrigin.z);

        StructureLoDSampler.GetKernelThreadGroupSizes(structureLodKernel, out uint threadChunkSize, out uint threadLoDSize, out _);
        int numThreadsChunk = Mathf.CeilToInt(numCells / (float)threadChunkSize);
        int numThreadsLoD = Mathf.CeilToInt((maxLoD + 1) / (float)threadLoDSize);
        gpuContext.Dispatch(StructureLoDSampler, structureLodKernel, numThreadsChunk, numThreadsLoD, 1);
    }

    private static int3 GridCell(int3 position, int gridSize) {
        // Convert truncating division to floor division for negative coordinates.
        int3 negativeMask = position >> 31;
        return (position - negativeMask) / gridSize + negativeMask;
    }

    /// <summary> Assigns structures to each position given by <see cref="SampleStructureLoD(int, int3, int3, int3)"/> based on
    /// the biome and removes any invalid or trivial structures. This is the <see href="https://blackmagic919.github.io/AboutMe/2024/06/16/Structure-Pruning/">
    /// second step </see> of structure generation and allows for varied and localized structure generation. </summary>
    /// <param name="offset">The offset in grid space of the origin of the chunk</param>
    /// <param name="IsoLevel">The density of the surface of the terrain. See <see cref="Configuration.Quality.Terrain.IsoLevel"/> for more info.</param>
    public void IdentifyStructures(int3 offset, float IsoLevel, bool useCache = false)
    {
        GraphicsResourceContext gpuContext = GetGraphicsContext();
        gpuContext.SetFloat(StructureIdentifier, ShaderIDProps.IsoLevel, IsoLevel);
        gpuContext.SetInts(StructureIdentifier, "planOrigin", offset.x, offset.y, offset.z);
        gpuContext.Work.SetSampleData(StructureIdentifier, (float3)offset, 1);
        gpuContext.SetBool(StructureIdentifier, "recordRegularLoD", useCache && GPUStructureManager.RecordsRegular);

        int kernel = ComputeBindings.FindKernel(StructureIdentifier, "Identify");
        ComputeBuffer args = gpuContext.Args.CountToArgs(StructureIdentifier, gpuContext.Work.Scratch, offsets.sampleCounter, kernel);
        gpuContext.DispatchIndirect(StructureIdentifier, kernel, args);//byte offset

        kernel = ComputeBindings.FindKernel(StructureIdentifier, "Check");
        args = gpuContext.Args.CountToArgs(StructureIdentifier, gpuContext.Work.Scratch, offsets.checkCounter, kernel);
        gpuContext.DispatchIndirect(StructureIdentifier, kernel, args);//byte offset
        if (useCache) GPUStructureManager.TranscribeRegular();

        kernel = ComputeBindings.FindKernel(StructureIdentifier, "Prune");
        args = gpuContext.Args.CountToArgs(StructureIdentifier, gpuContext.Work.Scratch, offsets.structureCounter, kernel);
        gpuContext.DispatchIndirect(StructureIdentifier, kernel, args);
    }

    /// <summary>  Transcribes the generation information of structures instersecting with the chunk from <see cref="GenerationBuffer"> working memory</see> to
    /// long term storage. This is the instance information of structures that <b>will</b> be generated
    /// in the chunk innevitably, following all pruning steps. </summary>
    /// <param name="addresses">The buffer containing the direct address within the associated long term buffer where the information will be stored. </param>
    /// <param name="addressIndex"> >The index within <paramref name="addresses"/> of the location that contains the direct address to the
    /// region within the associated long term buffer where the information will be stored. </param>
    /// <param name="metaAddress"> The index withing <paramref name="addresses"/> of the location that contains the direct address to the
    /// region within the associated long term buffer where structure generation points will be stored. </param>
    public void TranscribeStructures(GraphicsBuffer addresses, uint addressIndex, int metaAddress)
    {
        GraphicsResourceContext gpuContext = GetGraphicsContext();
        ComputeBuffer structMemory = gpuContext.Memory.GetBlockBuffer(addressIndex);
        ComputeBuffer metaMemory = gpuContext.Memory.GetBlockBuffer(metaAddress);
        bool sharedHeap = !ComputeBindings.SupportsDynamicTypedBindings && ReferenceEquals(structMemory, metaMemory);
        int kernel = sharedHeap ? structureDataTranscriber.FindKernel("TranscribeSharedHeap")
            : ComputeBindings.FindKernel(structureDataTranscriber, "Transcribe");
        if (sharedHeap) {
            gpuContext.SetBuffer(structureDataTranscriber, kernel, "SharedHeap", structMemory);
        } else {
            gpuContext.SetBuffer(structureDataTranscriber, kernel, ShaderIDProps.MemoryBuffer, structMemory);
            gpuContext.SetBuffer(structureDataTranscriber, kernel, ShaderIDProps.MetaMemoryBuffer, metaMemory);
        }
        gpuContext.SetBuffer(structureDataTranscriber, kernel, ShaderIDProps.AddressDict, addresses);
        gpuContext.SetInt(structureDataTranscriber, ShaderIDProps.AddressIndex, (int)addressIndex);
        gpuContext.SetInt(structureDataTranscriber, ShaderIDProps.MetaAddressIndex, metaAddress);

        ComputeBuffer args = gpuContext.Args.CountToArgs(structureDataTranscriber, gpuContext.Work.Scratch,
            offsets.prunedCounter, kernel);
        gpuContext.DispatchIndirect(structureDataTranscriber, kernel, args);
    }

    /// <summary> Gets the number of structures saved in the memory block pointed to by a chunk's <paramref name="addressIndex">address handle</paramref> for its structures.
    /// This information is not explicitly stored but can be reconstructed by dividing the size of the allocated memory block by the size of a structure, factoring
    /// in meta data and padding. If the memory block is not represented in a known way or does not contain structure generation information, the result is undefined. </summary>
    /// <param name="memory">The GPU buffer containing the structure generation information that is to be counted.</param>
    /// <param name="address">The buffer containing the direct address within <paramref name="memory"/>where the information is stored. </param>
    /// <param name="addressIndex">The index within <paramref name="address"/> of the location that contains the direct address to the
    /// region within <paramref name="memory"/> where the information is stored.</param>
    /// <param name="STRUCTURE_STRIDE_4BYTE">The size of the generation information of a single structure in units of 4-bytes. The amount of
    /// unique structures can be obtained by dividing the total size of the chunk's structure generation information by this size.</param>
    /// <returns>A buffer containing the amount of structures in its first entry.</returns>
    public ComputeBuffer GetStructCount(ComputeBuffer memory, GraphicsBuffer address, int addressIndex, int STRUCTURE_STRIDE_4BYTE)
    {
        GraphicsResourceContext gpuContext = GetGraphicsContext();
        ComputeBuffer structCount = gpuContext.Args.AppendCount;

        gpuContext.SetBuffer(structureSizeCounter, 0, ShaderIDProps.MemoryBuffer, memory);
        gpuContext.SetBuffer(structureSizeCounter, 0, ShaderIDProps.AddressDict, address);
        gpuContext.SetInt(structureSizeCounter, ShaderIDProps.AddressIndex, addressIndex);
        gpuContext.SetInt(structureSizeCounter, ShaderIDProps.StructureStride, STRUCTURE_STRIDE_4BYTE);

        gpuContext.SetBuffer(structureSizeCounter, 0, ShaderIDProps.StructureCount, structCount);
        gpuContext.Dispatch(structureSizeCounter, 0, 1, 1, 1);

        return structCount;
    }

    /// <summary> Queues structure points, applies their voxel maps, then applies modifications to the resulting terrain. </summary>
    /// <param name="memory">The buffer containing the generation information for all structures generated by the chunk.</param>
    /// <param name="addresses">he buffer containing the direct address within <paramref name="memory"/>where the generation information is stored. </param>
    /// <param name="count">A single entry buffer dictating the amount of structures to place. </param>
    /// <param name="addressIndex">The index within <paramref name="addresses"/> of the location that contains the direct address to the
    /// region within <paramref name="memory"/> where the generation information is stored.</param>
    /// <param name="mapStart">The location within <see cref="GenerationBuffer">working memory</see> of the start of the
    /// chunk's terrain map. See <see cref="Map.GeoGenOffsets.rawMapStart"/> for more info. </param>
    /// <param name="chunkSize">The size of a <see cref="TerrainChunk.RealChunk"/> in grid space. </param>
    /// <param name="skipInc">The distance in grid space between two adjacent samples in the chunk's terrain map. Used to convert
    /// a structure's coordinate from grid space to map space(the location within the chunk's terrain map).</param>
    /// <param name="sampleOffset">The world-space offset used when sampling or seeding structure placement for this chunk.</param>
    /// <param name="wOffset">The offset within the chunk's map generated structures will be transcribed to. If the chunk's map
    /// extends beyond what it exclusively contains, this should be used to indicate the axis offest relative to the chunk map's first
    /// entry of the first entry exclusively contained by the chunk.</param>
    /// <param name="wChunkSize">The axis size of the chunk's terrain map as it currently is in <see cref="GenerationBuffer"> working memory </see>.</param>
    /// <param name="IsoLevel">The density of the surface of the terrain. See <see cref="Configuration.Quality.Terrain.IsoLevel"/> for more info.</param>
    public void ApplyStructures(ComputeBuffer memory, GraphicsBuffer addresses, ComputeBuffer count, int addressIndex, int mapStart, int chunkSize, int skipInc, float3 sampleOffset, int wOffset, int wChunkSize, float IsoLevel, int3 clipStart, int3 clipEnd)
    {
        GraphicsResourceContext gpuContext = GetGraphicsContext();
        ComputeBuffer scratch = gpuContext.Work.Scratch;
        const int mapStride = Map.Creator.GeoGenOffsets.RAW_MAP_STRIDE_WORD;
        const int counterCount = 2;
        int voxelCount = checked(wChunkSize * wChunkSize * wChunkSize);
        // The queues and staged modification results follow the raw map.
        int mapPlacementCounter = checked((mapStart + voxelCount) * mapStride);
        int modPlacementCounter = checked(mapPlacementCounter + 1);
        int mapPlacementStart = checked(mapPlacementCounter + counterCount + STRUCTURE_STRIDE_WORD - 1) / STRUCTURE_STRIDE_WORD;
        int modPlacementStart = checked(mapPlacementStart + offsets.structureCapacity);
        int placementEnd = checked((modPlacementStart + offsets.structureCapacity) * STRUCTURE_STRIDE_WORD);
        int modifiedMapStart = checked(placementEnd + mapStride - 1) / mapStride;
        long scratchEnd = (modifiedMapStart + (long)voxelCount) * mapStride;
        if (scratchEnd > scratch.count)
            throw new System.InvalidOperationException("Structure placement exceeds generation scratch capacity.");

        gpuContext.Work.ClearRange(scratch, counterCount, mapPlacementCounter);
        gpuContext.SetInt(structureChunkGenerator, "bCOUNT_mapPlacements", mapPlacementCounter);
        gpuContext.SetInt(structureChunkGenerator, "bSTART_mapPlacements", mapPlacementStart);
        gpuContext.SetInt(structureChunkGenerator, "bCOUNT_modPlacements", modPlacementCounter);
        gpuContext.SetInt(structureChunkGenerator, "bSTART_modPlacements", modPlacementStart);

        int kernel = ComputeBindings.FindKernel(structureChunkGenerator, "CollectPlacements");
        gpuContext.SetBuffer(structureChunkGenerator, kernel, ShaderIDProps.MemoryBuffer, memory);
        gpuContext.SetBuffer(structureChunkGenerator, kernel, ShaderIDProps.AddressDict, addresses);
        gpuContext.SetBuffer(structureChunkGenerator, kernel, ShaderIDProps.NumPoints, count);
        gpuContext.SetInt(structureChunkGenerator, ShaderIDProps.AddressIndex, addressIndex);
        ComputeBuffer args = gpuContext.Args.CountToArgs(structureChunkGenerator, count, kernel: kernel);
        gpuContext.DispatchIndirect(structureChunkGenerator, kernel, args);

        gpuContext.SetInt(structureChunkGenerator, ShaderIDProps.StartMap, mapStart);
        gpuContext.SetInt(structureChunkGenerator, ShaderIDProps.MapChunkSize, chunkSize);
        gpuContext.Work.SetSampleData(structureChunkGenerator, sampleOffset, skipInc);
        gpuContext.SetFloat(structureChunkGenerator, ShaderIDProps.IsoLevel, IsoLevel);

        gpuContext.SetInt(structureChunkGenerator, ShaderIDProps.WriteOffset, wOffset);
        gpuContext.SetInts(structureChunkGenerator, "clipStart", clipStart.x, clipStart.y, clipStart.z);
        gpuContext.SetInts(structureChunkGenerator, "clipEnd", clipEnd.x, clipEnd.y, clipEnd.z);
        gpuContext.SetInt(structureChunkGenerator, ShaderIDProps.NumPointsPerAxis, wChunkSize);

        kernel = ComputeBindings.FindKernel(structureChunkGenerator, "ApplyMapData");
        args = gpuContext.Args.CountToArgs(structureChunkGenerator, scratch, mapPlacementCounter, kernel);
        gpuContext.DispatchIndirect(structureChunkGenerator, kernel, args);

        gpuContext.Work.ClearRange(scratch, voxelCount * mapStride, modifiedMapStart * mapStride);
        gpuContext.SetInt(structureChunkGenerator, "bSTART_modifiedMap", modifiedMapStart);
        int3 origin = (int3)sampleOffset;
        gpuContext.SetInts(structureChunkGenerator, "modificationOrigin", origin.x, origin.y, origin.z);

        kernel = ComputeBindings.FindKernel(structureChunkGenerator, "ApplyModifications");
        args = gpuContext.Args.CountToArgs(structureChunkGenerator, scratch, modPlacementCounter, kernel);
        gpuContext.DispatchIndirect(structureChunkGenerator, kernel, args);

        kernel = ComputeBindings.FindKernel(structureChunkGenerator, "CopyModifiedMap");
        gpuContext.SetInt(structureChunkGenerator, "modifiedMapSize", voxelCount);
        structureChunkGenerator.GetKernelThreadGroupSizes(kernel, out uint threads, out _, out _);
        gpuContext.Dispatch(structureChunkGenerator, kernel, (voxelCount + (int)threads - 1) / (int)threads, 1, 1);
    }

    /// <summary> Responsible for segmenting a fixed sized <see cref="GenerationBuffer"> working memory </see> buffer
    /// into regions for different purposes within the structure generation process. Only regions that can
    /// exist simultaneously need to occupy exclusive regions, otherwise the memory may be reused. See
    /// <see cref="BufferOffsets"/> for more info. </summary>
    /// <remarks>The locations specified within this structure is relative to the size of the objects that will be occupying
    /// them and not based off a universal atomic unit. </remarks>
    public struct StructureOffsets : BufferOffsets{
        /// <summary> The location storing the amount of concrete structures after pruning non-intersecting structures, provided by <see cref="IdentifyStructures(int3, float)"/>. </summary>
        public int structureCounter;
        /// <summary> The location storing the amount of raw structure origins generated by <see cref="SampleStructureLoD(int, int3, int3, int3)"/>. </summary>
        public int sampleCounter;
        /// <summary> The location storing the total amount of checks of all structures within the chunk, used in <see cref="IdentifyStructures(int3, float)"/>.
        /// See <see cref="Configuration.Generation.Structure.StructureData.CheckPoint"/> for more info. </summary>
        public int checkCounter;
        /// <summary> The location storing the amount of structures after pruning all invalid checks, provided by <see cref="IdentifyStructures(int3, float)"/>. </summary>
        public int prunedCounter;
        /// <summary> The number of pruned structures that require a generation point. </summary>
        public int genPointCounter;
        /// <summary> The number of generation points written during transcription. </summary>
        public int genPointWriteCounter;
        /// <summary>The location of a temporary multipurpose counter.</summary>
        public int tempCounter;
        /// <summary> The location of the pruned structures, the structures that will actually be generated, provided by <see cref="IdentifyStructures(int3, float)"/>.</summary>
        public int prunedStart;
        /// <summary> The location of the raw structure origins provided by <see cref="SampleStructureLoD(int, int3, int3, int3)"/>. </summary>
        public int sampleStart;
        /// <summary> The location of the structure generation information provided by <see cref="IdentifyStructures(int3, float)"/>. </summary>
        public int structureStart;
        /// <summary> The location of the checks of all structures within the chunk, used in <see cref="IdentifyStructures(int3, float)"/>. </summary>
        public int checkStart;
        internal int regularCacheStartCounter;
        internal int regularCacheLoDStart;
        /// <summary> The maximum number of saved structure points from both planners. </summary>
        public readonly int structureCapacity;
        private int offsetStart; private int offsetEnd;
        /// <summary> The start of the buffer region that is used by the structure generator.
        /// See <see cref="BufferOffsets.bufferStart"/> for more info. </summary>
        public int bufferStart{get{return offsetStart;}}
        /// <summary> The end of the buffer region that is used by the structure generator.
        /// See <see cref="BufferOffsets.bufferEnd"/> for more info. </summary>
        public int bufferEnd{get{return offsetEnd;}}

        /// <summary> Creates a new division scheme of working memory based on the maximum amount of structure points
        /// a chunk may need to reference simultaneously. An increased number of points will require more working
        /// memory allocated for the structure generator. The caller should make sure this does not
        /// exceed the capacity of the buffer. </summary>
        /// <param name="maxStructurePoints">The maximum amount of structures that a single chunk may reference at the same time.
        /// This is the maximum possible structures that can be provided by <see cref="SampleStructureLoD(int, int3, int3, int3)"/> for
        /// the <see cref="Configuration.Quality.Terrain.MaxStructureDepth">largest possible chunk requiring structures</see> under the given
        /// world's configuration. A larger chunk will require more structure points as it encompasses a larger region. </param>
        /// <param name="bufferStart">The start of the region within working memory the structure generator may utilize. See
        /// <see cref="BufferOffsets.bufferStart"/> for more info. </param>
        public StructureOffsets(int maxStructurePoints, int systemCapacity, int maxChecks, int bufferStart){
            structureCapacity = checked(maxStructurePoints + systemCapacity);
            this.offsetStart = bufferStart;
            structureCounter = bufferStart; sampleCounter = bufferStart + 1;
            checkCounter = bufferStart + 2; prunedCounter = bufferStart + 3;
            genPointCounter = bufferStart + 4; genPointWriteCounter = bufferStart + 5;
            tempCounter = bufferStart + 6;
            regularCacheStartCounter = bufferStart + 7;

            structureStart = Mathf.CeilToInt((float)(bufferStart + 8)/ STRUCTURE_STRIDE_WORD);
            int StructureEndInd_W = checked((structureStart + structureCapacity) * STRUCTURE_STRIDE_WORD);

            prunedStart = Mathf.CeilToInt((float)StructureEndInd_W / STRUCTURE_STRIDE_WORD);
            int PrunedEndInd_W = checked((prunedStart + structureCapacity) * STRUCTURE_STRIDE_WORD);

            sampleStart = Mathf.CeilToInt((float)StructureEndInd_W / SAMPLE_STRIDE_WORD); //U for unit, W for word
            int SampleEndInd_W = sampleStart * SAMPLE_STRIDE_WORD + maxStructurePoints * SAMPLE_STRIDE_WORD;

            //These two regions can be reused
            checkStart = Mathf.CeilToInt((float)math.max(PrunedEndInd_W, SampleEndInd_W) / CHECK_STRIDE_WORD);
            int CheckEndInd_W = checked((checkStart + maxStructurePoints * maxChecks) * CHECK_STRIDE_WORD);
            regularCacheLoDStart = math.max(CheckEndInd_W, SampleEndInd_W);
            this.offsetEnd = checked(regularCacheLoDStart + structureCapacity);
        }
    }

    /// <summary> Spawns the entities and map metadata enabled on the structure definition. </summary>
    /// <param name="genInfo">The information describing a certain structure placement.</param>
    /// <param name="CCoord">The coordinate in chunk space of the chunk <paramref name="genInfo"/> belongs to</param>
    /// <param name="cxt"> Context on which structure meta to process and which to skip </param>
    public void InitializeStructureMeta(GenPoint genInfo, int3 CCoord, byte cxt) {
        int mapSize = Config.CURRENT.Quality.Terrain.value.mapChunkSize;
        StructureData structure = Config.CURRENT.Generation.Structures.value.StructureDictionary.Retrieve((int)genInfo.index);

        int3 sCoord = CCoord * mapSize + genInfo.position;
        int seed = sCoord.x ^ sCoord.y ^ sCoord.z ^ structure.GetHashCode();
        Unity.Mathematics.Random rng = CustomUtility.SeedRng(seed);
        const int retryCount = 5;

        if ((cxt & AsyncGenInfoReadback.CREATE_ENTITIES) != 0 && structure.Entities.Enabled && structure.Entities.Value != null)
            SpawnEntities();
        if ((cxt & AsyncGenInfoReadback.CREATE_META) != 0 && structure.MapMetaData.Enabled && structure.MapMetaData.Value != null)
            SpawnMeta();

        void SpawnEntities() {
            foreach(var spawn in structure.Entities.Value) {
                int count = Mathf.FloorToInt(spawn.GenCount);
                if (rng.NextFloat() < math.frac(spawn.GenCount))
                    count++;
                if (count <= 0) continue;

                uint index = (uint)Config.CURRENT.Generation.Entities.RetrieveIndex(spawn.Entity);
                EntitySetting.ProfileInfo info = Config.CURRENT.Generation.Entities.Retrieve((int)index).Setting.profile;
                float3x3 rot =  CustomUtility.RotationLookupTable[genInfo.rotY,genInfo.rotX,genInfo.rotZ];
                for(int i = 0; i < count; i++) {
                    for (int attempts = 0; attempts < retryCount; attempts++) {
                        int3 offset = (int3)math.round(rng.NextFloat3() * (spawn.offsetMax - spawn.offsetMin) + spawn.offsetMin);
                        offset = genInfo.position + (int3)math.mul(rot, offset);
                        int3 GCoord = offset + CCoord * mapSize;

                        if (!PathFinderBehavior.VerifyProfile(GCoord, info, EntityJob.cxt))
                            continue;
                        if (math.any(offset < 0) || math.any(offset >= mapSize))
                            break; //Will be generated by adjacent chunk
                        EntityManager.CreateEntity(GCoord, index);
                        break;
                    }
                }
            }
        }

        void SpawnMeta() {
            var materials = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
            int3 rotation = new((int)genInfo.rotX, (int)genInfo.rotY, (int)genInfo.rotZ);
            int3 gridSize = (int3)structure.settings.value.GridSize;
            foreach (var spawn in structure.MapMetaData.Value) {
                if (spawn == null || string.IsNullOrEmpty(spawn.Material) || !materials.Contains(spawn.Material)) continue;
                var placement = spawn.Rotate(rotation, gridSize, structure.Names.value);
                int3 GCoord = genInfo.position + placement.offset;

                if (math.any(GCoord < 0) || math.any(GCoord >= mapSize))
                    continue; //Will be generated by adjacent chunk
                GCoord += CCoord * mapSize;

                int material = materials.RetrieveIndex(spawn.Material);
                var sample = CPUMapManager.SampleMap(GCoord);
                if (sample.IsNull || sample.material != material) continue;
                materials.Retrieve(material).ConstructMetaData(GCoord, placement);
            }
        }
    }
}}
/*
public static ComputeBuffer CalculateStructureSize(ComputeBuffer structureCount, int structureStride, ref Queue<ComputeBuffer> bufferHandle)
{
    ComputeBuffer result = new ComputeBuffer(1, sizeof(uint), ComputeBufferType.Structured);
    bufferHandle.Enqueue(result);

    GraphicsGeneration.SetBuffer(structureMemorySize, 0, "structureCount", structureCount);
    GraphicsGeneration.SetInt(structureMemorySize, "structStride4Byte", structureStride);
    GraphicsGeneration.SetBuffer(structureMemorySize, 0, "byteLength", result);

    GraphicsGeneration.Dispatch(structureMemorySize, 0, 1, 1, 1);

    return result;
}

public static void AnalyzeTerrain(ComputeBuffer checks, ComputeBuffer structs, ComputeBuffer args, ComputeBuffer count, int[] samplers, float[] heights, Vector3 offset, int chunkSize, float IsoLevel)
{
    GraphicsGeneration.SetBuffer(terrainAnalyzerGPU, 0, "numPoints", count);
    GraphicsGeneration.SetBuffer(terrainAnalyzerGPU, 0, "checks", checks);
    GraphicsGeneration.SetBuffer(terrainAnalyzerGPU, 0, "structs", structs);//output
    GraphicsGeneration.SetFloat(terrainAnalyzerGPU, "IsoLevel", IsoLevel);

    GraphicsGeneration.SetInt(terrainAnalyzerGPU, "caveCoarseSampler", samplers[0]);
    GraphicsGeneration.SetInt(terrainAnalyzerGPU, "caveFineSampler", samplers[1]);
    GraphicsGeneration.SetInt(terrainAnalyzerGPU, "continentalSampler", samplers[2]);
    GraphicsGeneration.SetInt(terrainAnalyzerGPU, "erosionSampler", samplers[3]);
    GraphicsGeneration.SetInt(terrainAnalyzerGPU, "PVSampler", samplers[4]);
    GraphicsGeneration.SetInt(terrainAnalyzerGPU, "squashSampler", samplers[5]);

    GraphicsGeneration.SetFloat(terrainAnalyzerGPU, "continentalHeight", heights[0]);
    GraphicsGeneration.SetFloat(terrainAnalyzerGPU, "PVHeight", heights[1]);
    GraphicsGeneration.SetFloat(terrainAnalyzerGPU, "squashHeight", heights[2]);
    GraphicsGeneration.SetFloat(terrainAnalyzerGPU, "heightOffset", heights[3]);
    SetSampleData(terrainAnalyzerGPU, offset, chunkSize, 1);

    GraphicsGeneration.DispatchIndirect(terrainAnalyzerGPU, 0, args);
}

public static ComputeBuffer CreateChecks(ComputeBuffer structures, ComputeBuffer args, ComputeBuffer count, int maxPoints, ref Queue<ComputeBuffer> bufferHandle)
{
    ComputeBuffer results = new ComputeBuffer(maxPoints, sizeof(uint) * 2 + sizeof(float) * 3, ComputeBufferType.Append);
    bufferHandle.Enqueue(results);

    GraphicsGeneration.SetBuffer(StructureChecks, 0, "structures", structures);
    GraphicsGeneration.SetBuffer(StructureChecks, 0, "numPoints", count);
    GraphicsGeneration.SetBuffer(StructureChecks, 0, "checks", results);

    GraphicsGeneration.DispatchIndirect(StructureChecks, 0, args);

    return results;
}
public static ComputeBuffer FilterStructures(ComputeBuffer structures, ComputeBuffer args, ComputeBuffer count, int maxPoints, ref Queue<ComputeBuffer> bufferHandle)
{
    ComputeBuffer result = new ComputeBuffer(maxPoints, sizeof(float) * 3 + sizeof(uint) * 3, ComputeBufferType.Append);
    GraphicsGeneration.SetBufferCounterValue(result, 0);
    bufferHandle.Enqueue(result);

    GraphicsGeneration.SetBuffer(structureCheckFilter, 0, "numPoints", count);
    GraphicsGeneration.SetBuffer(structureCheckFilter, 0, "structureInfos", structures);
    GraphicsGeneration.SetBuffer(structureCheckFilter, 0, "validStructures", result);

    GraphicsGeneration.DispatchIndirect(structureCheckFilter, 0, args);

    return result;
}

public static void PresetSampleShader(ComputeShader sampler, NoiseData noiseData, float maxInfluenceHeight, bool sample2D, bool interp, bool centerNoise){
    GraphicsGeneration.SetFloat(sampler, "influenceHeight", maxInfluenceHeight);

    if(sample2D)
        sampler.EnableKeyword("SAMPLE_2D");
    else
        sampler.DisableKeyword("SAMPLE_2D");

    if(interp)
        sampler.EnableKeyword("INTERP");
    else
        sampler.DisableKeyword("INTERP");

    if (centerNoise)
        sampler.EnableKeyword("CENTER_NOISE");
    else
        sampler.DisableKeyword("CENTER_NOISE");

    PresetNoiseData(sampler, noiseData);
}

public static ComputeBuffer AnalyzeBiome(ComputeBuffer structs, ComputeBuffer args, ComputeBuffer count, int[] samplers, Vector3 offset, int chunkSize, int maxPoints, Queue<ComputeBuffer> bufferHandle)
{
    ComputeBuffer result = new ComputeBuffer(maxPoints, sizeof(int), ComputeBufferType.Structured);
    bufferHandle.Enqueue(result);

    GraphicsGeneration.SetBuffer(biomeMapGenerator, 0, "structOrigins", structs);
    GraphicsGeneration.SetBuffer(biomeMapGenerator, 0, "numPoints", count);
    GraphicsGeneration.SetBuffer(biomeMapGenerator, 0, "biomeMap", result);
    GraphicsGeneration.SetInt(biomeMapGenerator, "continentalSampler", samplers[0]);
    GraphicsGeneration.SetInt(biomeMapGenerator, "erosionSampler", samplers[1]);
    GraphicsGeneration.SetInt(biomeMapGenerator, "PVSampler", samplers[2]);
    GraphicsGeneration.SetInt(biomeMapGenerator, "squashSampler", samplers[3]);
    GraphicsGeneration.SetInt(biomeMapGenerator, "atmosphereSampler", samplers[4]);
    GraphicsGeneration.SetInt(biomeMapGenerator, "humiditySampler", samplers[5]);
    SetSampleData(biomeMapGenerator, offset, chunkSize, 1);

    GraphicsGeneration.DispatchIndirect(biomeMapGenerator, 0, args);

    return result;
}

public static ComputeBuffer AnalyzeNoiseMapGPU(ComputeBuffer checks, ComputeBuffer count, NoiseData noiseData, Vector3 offset, float maxInfluenceHeight, int chunkSize, int maxPoints, bool sample2D, bool interp, bool centerNoise, Queue<ComputeBuffer> bufferHandle){
    ComputeBuffer args = GraphicsGeneration.Args.CountToArgs(checkNoiseSampler, count);
    return AnalyzeNoiseMapGPU(checks, args, count, noiseData, offset, maxInfluenceHeight, chunkSize, maxPoints, sample2D, interp, centerNoise, bufferHandle);
}
public static ComputeBuffer AnalyzeNoiseMapGPU(ComputeBuffer checks, ComputeBuffer args, ComputeBuffer count, NoiseData noiseData, Vector3 offset, float maxInfluenceHeight, int chunkSize, int maxPoints, bool sample2D, bool interp, bool centerNoise, Queue<ComputeBuffer> bufferHandle)
{
    ComputeBuffer result = new ComputeBuffer(maxPoints, sizeof(float), ComputeBufferType.Append);
    bufferHandle.Enqueue(result);

    GraphicsGeneration.SetBuffer(checkNoiseSampler, 0, "CheckPoints", checks);
    GraphicsGeneration.SetBuffer(checkNoiseSampler, 0, "Results", result);
    GraphicsGeneration.SetBuffer(checkNoiseSampler, 0, "numPoints", count);
    GraphicsGeneration.SetFloat(checkNoiseSampler, "influenceHeight", maxInfluenceHeight);

    if(sample2D)
        checkNoiseSampler.EnableKeyword("SAMPLE_2D");
    else
        checkNoiseSampler.DisableKeyword("SAMPLE_2D");

    if(interp)
        checkNoiseSampler.EnableKeyword("INTERP");
    else
        checkNoiseSampler.DisableKeyword("INTERP");

    if (centerNoise)
        checkNoiseSampler.EnableKeyword("CENTER_NOISE");
    else
        checkNoiseSampler.DisableKeyword("CENTER_NOISE");


    SetNoiseData(checkNoiseSampler, chunkSize, 1, noiseData, offset);

    GraphicsGeneration.DispatchIndirect(checkNoiseSampler, 0, args);

    return result;
}

public static void AnalyzeChecks(ComputeBuffer checks, ComputeBuffer args, ComputeBuffer count, ComputeBuffer density, float IsoValue, ref ComputeBuffer valid, ref Queue<ComputeBuffer> bufferHandle)
{
    GraphicsGeneration.SetBuffer(checkVerification, 0, "numPoints", count);
    GraphicsGeneration.SetBuffer(checkVerification, 0, "checks", checks);
    GraphicsGeneration.SetBuffer(checkVerification, 0, "density", density);
    GraphicsGeneration.SetFloat(checkVerification, "IsoValue", IsoValue);

    GraphicsGeneration.SetBuffer(checkVerification, 0, "validity", valid);

    GraphicsGeneration.DispatchIndirect(checkVerification, 0, args);
}

public static ComputeBuffer AnalyzeNoiseMapGPU(ComputeShader sampler, ComputeBuffer checks, ComputeBuffer count, Vector3 offset, int chunkSize, int maxPoints, Queue<ComputeBuffer> bufferHandle){
    ComputeBuffer args = GraphicsGeneration.Args.CountToArgs(sampler, count);
    return AnalyzeNoiseMapGPU(sampler, checks, args, count, offset, chunkSize, maxPoints, bufferHandle);
}
public static ComputeBuffer AnalyzeNoiseMapGPU(ComputeShader sampler, ComputeBuffer checks, ComputeBuffer args, ComputeBuffer count, Vector3 offset, int chunkSize, int maxPoints, Queue<ComputeBuffer> bufferHandle){
    ComputeBuffer result = new ComputeBuffer(maxPoints, sizeof(float), ComputeBufferType.Append);
    bufferHandle.Enqueue(result);

    GraphicsGeneration.SetBuffer(sampler, 0, "CheckPoints", checks);
    GraphicsGeneration.SetBuffer(sampler, 0, "Results", result);
    GraphicsGeneration.SetBuffer(sampler, 0, "numPoints", count);

    SetSampleData(sampler, offset, chunkSize, 1);
    GraphicsGeneration.DispatchIndirect(sampler, 0, args);
    return result;
}

public static ComputeBuffer CombineTerrainMapsGPU(ComputeBuffer args, ComputeBuffer count, ComputeBuffer contBuffer, ComputeBuffer erosionBuffer, ComputeBuffer PVBuffer, int maxPoints, float terrainOffset, Queue<ComputeBuffer> bufferHandle)
{
    ComputeBuffer results = new ComputeBuffer(maxPoints, sizeof(float), ComputeBufferType.Structured);
    bufferHandle.Enqueue(results);

    GraphicsGeneration.SetBuffer(terrainCombinerGPU, 0, "continental", contBuffer);
    GraphicsGeneration.SetBuffer(terrainCombinerGPU, 0, "erosion", erosionBuffer);
    GraphicsGeneration.SetBuffer(terrainCombinerGPU, 0, "peaksValleys", PVBuffer);
    GraphicsGeneration.SetBuffer(terrainCombinerGPU, 0, "Result", results);

    GraphicsGeneration.SetBuffer(terrainCombinerGPU, 0, "numOfPoints", count);
    GraphicsGeneration.SetFloat(terrainCombinerGPU, "heightOffset", terrainOffset);

    GraphicsGeneration.DispatchIndirect(terrainCombinerGPU, 0, args);

    return results;
}


public static ComputeBuffer InitializeIndirect<T>(ComputeBuffer args, ComputeBuffer count, T val, int maxPoints, ref Queue<ComputeBuffer> bufferHandle)
{
    ComputeBuffer map;
    indirectMapInitialize.DisableKeyword("USE_BOOL");
    indirectMapInitialize.DisableKeyword("USE_INT");

    //Size of int and float are technically the same, but it's more unreadable
    if (val.GetType() == typeof(int))
    {
        indirectMapInitialize.EnableKeyword("USE_INT");
        GraphicsGeneration.SetInt(indirectMapInitialize, "value", (int)(object)val);
        map = new ComputeBuffer(maxPoints, sizeof(int), ComputeBufferType.Structured);
    }
    else if (val.GetType() == typeof(bool))
    {
        indirectMapInitialize.EnableKeyword("USE_BOOL");
        indirectMapInitialize.SetBool("value", (bool)(object)val);
        map = new ComputeBuffer(maxPoints, sizeof(bool), ComputeBufferType.Structured);
    }
    else {
        GraphicsGeneration.SetFloat(indirectMapInitialize, "value", (float)(object)val);
        map = new ComputeBuffer(maxPoints, sizeof(float), ComputeBufferType.Structured);
    }

    bufferHandle.Enqueue(map);
    GraphicsGeneration.SetBuffer(indirectMapInitialize, 0, "numPoints", count);
    GraphicsGeneration.SetBuffer(indirectMapInitialize, 0, "map", map);

    GraphicsGeneration.DispatchIndirect(indirectMapInitialize, 0, args);

    return map;
}
*/
