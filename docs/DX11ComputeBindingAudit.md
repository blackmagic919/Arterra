# DX11 compute binding audit

## Current bindings

All graphics APIs use the same HLSL accessors under `Assets/Resources/Compute/Bindings`. Each binding declares its buffer and translates record indices to offsets in the underlying array. Shared storage uses four-byte words. The heap address table uses eight-byte `uint2` entries, including during snapshot copies. In-place kernels bind a single writable resource when source and destination share an allocation.

## Historical audit

The inventory below records the earlier DX11 migration. Kernel names and resource slots reflect that revision.

The audit covers all 93 compute shader files under `Assets/Resources/Compute`, including legacy assets. The inventory contains 215 kernel entry points after the migration. The 26 files with outstanding binding conflicts now have mirrored binding files, alongside five files that already had separate binding paths.

The review used compiled SRV (`t`) and UAV (`u`) slots, C# binding and dispatch sites, shared Scratch and Transfer buffers, and heap allocation paths. Read-only aliases were allowed. The conflict list records the original binding setup that the migration addressed. A file without a current caller can still contain latent issues if brought back into use.

FXC was used for Shader Model 5 resource reflection. The four atmosphere entry points use Unity package headers that failed in standalone FXC, so their resource reflection came from DXC. Unity import, live GPU dispatch, and playtesting were outside this audit.

## Conflicts addressed by the migration

### `CGeometry/Deconstructor/GridConstructor.compute`

- `CSMain` binds `counter`, `IndexBuffer`, and `VertexBuffer` as UAVs on `GeoBuffer` (`GridManager.cs`).

### `CGeometry/Deconstructor/ModelConstructor.compute`

- `March` binds `counter`, `vertexes`, `triangles`, and `triangleDict` as UAVs on `GeoBuffer` (`ModelManager.cs`).

### `CGeometry/Deconstructor/ModelIndexLinker.compute`

- `CSMain` reads `triDict` and `counter` and writes `BaseTriangles` on `GeoBuffer` (`ModelManager.cs`).

### `CGeometry/RegionMarch/MarchingCubes.compute`

- `March` in `RegionReconstructor.cs` binds `vertexes` (u1), `triangles` (u2), `triangleDict` (u3), `counter` (u0) to `Scratch`.

### `GeoShader/FilterShaderGeometry.compute`

- `FilterShader` in `SubChunkShaderGraph.cs` binds `filteredIndicies` (u0), `counter` (t4), `triangleIndexOffset` (t5), `shaderPrefix` (t6) to `Scratch`.
- `FilterSubChunks` in `SubChunkShaderGraph.cs` binds `filteredGeometry` (u0), `counter` (t3), `triangleIndexOffset` (t4) to `Scratch`.

### `GeoShader/GeometryMemorySize.compute`

- `GetPrefixSize` in `SubChunkShaderGraph.cs` binds `counter` (u0), `prefixSizes` (t0) to `Scratch`.
- `CountSubChunkSizes` in `SubChunkShaderGraph.cs` binds `prefixSizes` (t0), `DrawTriangles` (t1), `SubChunkInfo` (u0) to `Scratch`.

### `GeoShader/Registry/FoliageQuads.compute`

- `Main` in `ProceduralInsetQuads.cs` binds `Counters` (u0), `DrawTriangles` (u1) to `Scratch`.

### `GeoShader/Registry/GrassLayers.compute`

- `Main` in `ProceduralShellTexturer.cs` binds `Counters` (u0), `DrawTriangles` (u1) to `Scratch`.

### `GeoShader/Registry/MiniMesh.compute`

- `Main` in `ProceduralMiniMesh.cs` binds `Counters` (u0), `DrawTriangles` (u1) to `Scratch`.

### `GeoShader/Registry/SnowTessel.compute`

- `Main` in `ProceduralTesselator.cs` binds `Counters` (u0), `DrawTriangles` (u1) to `Scratch`.

### `GeoShader/ShaderMatSizeCounter.compute`

- `CountShaderSizes` in `SubChunkShaderGraph.cs` binds `counter` (t4), `triangleIndexOffset` (u0), `shaderIndexOffset` (u1) to `Scratch`.
- `CountSubChunkSizes` in `SubChunkShaderGraph.cs` binds `counter` (t3), `triangleIndexOffset` (u0) to `Scratch`.

### `GeoShader/TranscribeGeometry.compute`

- `BatchTranscribe` in `SubChunkShaderGraph.cs` binds `DrawTriangles` (t0), `ShaderPrefixes` (t1), `SubChunkInfo` (u1) to `Scratch`.

### `TerrainGeneration/BaseGeneration/CustomModels.compute`

- `CollectModels` and `EmitModels` alias several writable Scratch regions. On the terrain path `MapData` also reads Scratch. On the region path `MapData` comes from Transfer (`MapModelRenderer.cs`).

### `TerrainGeneration/BaseGeneration/MapCompressor.compute`

- `CSMain` reads `rawData` and writes `chunkData` in Scratch (`MapGenerator.cs`). The public `CompressMap` path selects it. The active terrain pipeline uses `PackRegion` with a distinct retained output.

### `TerrainGeneration/Entities/EntityIdentifier.compute`

- `Identify` reads `BiomeMap` and writes `counter` and `chunkEntities` in Scratch. `InitializeCandidates`, `Prune`, and `AddNeighbor` each bind writable `counter` and `chunkEntities` on Scratch (`EntityGenerator.cs`).

### `TerrainGeneration/Readback/GenPointRealloc.compute`

- `CopyToNewAlloc` reads the old allocation and writes the new allocation. Both handles can resolve to the same physical heap buffer (`AsyncGenInfoReadback.cs`).

### `TerrainGeneration/Structures/StructureIdentifier.compute`

- `Identify` in `StructureGenerator.cs` binds `structurePlan` (t10), `genStructures` (u1), `structureChecks` (u0), `counter` (u2) to `Scratch`.
- `Check` in `StructureGenerator.cs` binds `structureChecks` (u0), `genStructures` (u1), `counter` (u2) to `Scratch`.
- `Prune` in `StructureGenerator.cs` binds `genStructures` (u0), `counter` (u1) to `Scratch`.

### `TerrainGeneration/Structures/StructureLODSampler.compute`

- `CSMain` in `StructureGenerator.cs` binds `structures` (u0), `counter` (u1) to `Scratch`.

### `TerrainGeneration/Structures/StructureSystem/CreatePathStructures.compute`

- `BacktrackGridPath` in `StructureSystemGenerator.cs` binds `batchRanges` (t5), `batchPathList` (t6), `pathPrefix` (t7), `batchVisit` (u2), `endPoints` (t4), `SocketCaps` (u3), `genStructures` (u1), `counters` (u0), `anchorPaths` (t8), `anchors` (t9), `pathMeet` (u4) to `Scratch`.
- `CapDanglingSockets` in `StructureSystemGenerator.cs` binds `counters` (u0), `SocketCaps` (u2), `genStructures` (u1), `danglingDepths` (u3) to `Scratch`.

### `TerrainGeneration/Structures/StructureSystem/GraphConnector.compute`

- `ClearSockets` in `StructureSystemGenerator.cs` binds `counters` (u1), `anchorDict` (t0), `socketUsage` (u0) to `Scratch`.
- `SetSocketConnections` in `StructureSystemGenerator.cs` binds `counters` (u1), `anchorDict` (t1), `socketUsage` (u0), `anchors` (t2) to `Scratch`.
- `ConnectGraph` in `StructureSystemGenerator.cs` binds `counters` (u1), `anchorDict` (t1), `socketUsage` (u0), `anchors` (t2), `anchorPaths` (u2) to `Scratch`.

### `TerrainGeneration/Structures/StructureSystem/PathBatchPlanner.compute`

- `CountPathSizes` in `StructureSystemGenerator.cs` binds `counters` (u0), `endPoints` (t0), `pathPrefix` (u1), `pathMeet` (u2) to `Scratch`.
- `FinalizePathPlanner` in `StructureSystemGenerator.cs` binds `counters` (u0), `pathPrefix` (u1), `batchPrefix` (u2), `batchRanges` (u3), `batchPathList` (u4) to `Scratch`.

### `TerrainGeneration/Structures/StructureSystem/PopulatePaths.compute`

- `BatchPathfind` in `StructureSystemGenerator.cs` binds `batchRanges` (t6), `batchPathList` (t7), `endPoints` (t8), `anchors` (t9), `anchorPaths` (t10), `batchVisit` (u0), `pathMeet` (u1), `frontierBuffer` (u2), `pathPrefix` (t11) to `Scratch`.

### `TerrainGeneration/Structures/StructureSystem/SampleAnchors.compute`

- `PoissonPrune` in `StructureSystemGenerator.cs` binds `anchors` (u0), `anchorDict` (u1), `counters` (u2) to `Scratch`.

### `TerrainGeneration/Structures/StructureSystem/SanitatePathBatches.compute`

- `SelectAnchorPieces` in `StructureSystemGenerator.cs` binds `anchors` (u2), `anchorDict` (t9), `socketUsage` (u0), `counters` (u1) to `Scratch`.
- `GetRealEndpoints` in `StructureSystemGenerator.cs` binds `counters` (u0), `anchors` (u1), `anchorPaths` (u2), `endPoints` (u3) to `Scratch`.
- `CountAnchorConnections` in `StructureSystemGenerator.cs` binds `counters` (u0), `anchorPaths` (u1), `pathMeet` (t0), `anchorConnections` (u2) to `Scratch`.
- `FilterPathAnchors` in `StructureSystemGenerator.cs` binds `counters` (u0), `anchorDict` (t4), `anchors` (u2), `SocketCaps` (u4), `anchorConnections` (u3), `genStructures` (u1) to `Scratch`.

### `TerrainGeneration/Structures/StructureSystem/StructurePostProcess.compute`

- `InitStructurePruneState` in `StructureSystemGenerator.cs` binds `counters` (u0), `binHeads` (u1) to `Scratch`.
- `InitDepthTables` in `StructureSystemGenerator.cs` binds `counters` (u0), `maxDepths` (u1) to `Scratch`.
- `BuildStructureBins` in `StructureSystemGenerator.cs` binds `counters` (u0), `intermediateStructures` (t0), `binHeads` (u1), `binList` (u2) to `Scratch`.
- `CalculateMinDepths` in `StructureSystemGenerator.cs` binds `counters` (u0), `intermediateStructures` (t4), `binHeads` (u1), `binList` (u2), `maxDepths` (u3), `danglingDepths` (u4) to `Scratch`.
- `EmitFinalStructures` in `StructureSystemGenerator.cs` binds `counters` (u0), `intermediateStructures` (t0), `finalStructures` (u1), `maxDepths` (u2), `danglingDepths` (u3) to `Scratch`.

### `TerrainGeneration/Structures/TranscribeStructPoints.compute`

- `Transcribe` aliases Scratch through `structPoints` and `counter`. It also binds `_MemoryBuffer` and `_MetaMemoryBuffer` as two UAVs, which can resolve to the same physical heap buffer (`StructureGenerator.cs`).

## Earlier fixes retained by the migration

- `CGeometry/Deconstructor/MeshDeconstructor.compute` — The GPU writes to temporary distance and output buffers. The output buffer is read back directly.
- `CGeometry/Extruder/SpriteExtruder.compute` — `March` binds one Scratch UAV. DX12 selects `MarchTyped`.
- `GeoShader/SubChunkInfo.compute` — `CollectSubChunkSizes` binds one Scratch UAV. DX12 selects the typed variant.
- `StartupPlacement/SurfaceFinder.compute` — The result UAV points to Scratch.
- `StartupPlacement/WeightedPlacement.compute` — The result UAV points to Scratch. CPU initialization uploads via Transfer and copies the two words to Scratch.
- `TerrainGeneration/BaseGeneration/ChunkDataGen.compute` — `BaseMap` is the sole writable binding.
- `TerrainGeneration/BaseGeneration/CMarchingCubes.compute` — `March` binds one Scratch UAV. DX12 selects `MarchTyped`.
- `TerrainGeneration/BaseGeneration/MarchTransitionCells.compute` — `MarchTransition` binds one Scratch UAV. DX12 selects `MarchTransitionTyped`.
- `Utility/Copy.compute` — `CopyCount`, `CopyBuffer`, `CopyIndirect`, and `CopyFromStorage` select a single-UAV variant for an aliased source and destination on DX11.

## Complete inventory

| Shader under `Assets/Resources/Compute` | Kernel entry points | Binding review |
| --- | --- | --- |
| `Atmosphere/Luminance.compute` | `Bake`, `SampleSingleOrigin` | No conflict found |
| `Atmosphere/OpticalData.compute` | `Bake`, `CorrectRemainder` | No conflict found |
| `CGeometry/Deconstructor/GridConstructor.compute` | `CSMain`, `CSMainTyped` | Migrated |
| `CGeometry/Deconstructor/MeshDeconstructor.compute` | `GetSDF`, `GetMap` | Corrected |
| `CGeometry/Deconstructor/ModelConstructor.compute` | `March`, `MarchTyped` | Migrated |
| `CGeometry/Deconstructor/ModelIndexLinker.compute` | `CSMain`, `CSMainTyped` | Migrated |
| `CGeometry/Extruder/SpriteExtruder.compute` | `March`, `MarchTyped` | Corrected |
| `CGeometry/Extruder/TranscribeTriangles.compute` | `Transcribe` | No conflict found |
| `CGeometry/Extruder/TranscribeVertices.compute` | `Transcribe` | No conflict found |
| `CGeometry/RegionMarch/MarchingCubes.compute` | `March`, `MarchTyped` | Migrated |
| `GeoShader/FilterShaderGeometry.compute` | `FilterShader`, `FilterSubChunks`, `FilterShaderTyped`, `FilterSubChunksTyped` | Migrated |
| `GeoShader/GeoDrawArgs.compute` | `FromPrefix`, `FromSubChunks` | No conflict found |
| `GeoShader/GeoInfoLoader.compute` | `GetBaseSize`, `GetSubChunkSize` | No conflict found |
| `GeoShader/GeometryMemorySize.compute` | `GetPrefixSize`, `CountSubChunkSizes`, `GetPrefixSizeTyped`, `CountSubChunkSizesTyped` | Migrated |
| `GeoShader/Registry/FoliageQuads.compute` | `Main`, `MainTyped` | Migrated |
| `GeoShader/Registry/GrassLayers.compute` | `Main`, `MainTyped` | Migrated |
| `GeoShader/Registry/MiniMesh.compute` | `Main`, `MainTyped` | Migrated |
| `GeoShader/Registry/SnowTessel.compute` | `Main`, `MainTyped` | Migrated |
| `GeoShader/ShaderMatSizeCounter.compute` | `CountShaderSizes`, `CountSubChunkSizes`, `CountShaderSizesTyped`, `CountSubChunkSizesTyped` | Migrated |
| `GeoShader/ShaderPrefixConstructor.compute` | `BuildPrefix` | No conflict found |
| `GeoShader/SubChunkInfo.compute` | `SetSubChunkDetail`, `CollectSubChunkSizes`, `CollectSubChunkSizesTyped`, `SetSubChunkAddress`, `ConstructPrefixSizes`, `SetGlobalDetail` | Corrected |
| `GeoShader/TranscribeGeometry.compute` | `Transcribe`, `BatchTranscribe`, `TranscribeSortedBase`, `TranscribeTyped`, `BatchTranscribeTyped`, `TranscribeSortedBaseTyped` | Migrated |
| `Legacy/BiomeCaveGen.compute` | `CSMain` | No active caller located |
| `Legacy/BiomeGenerator.compute` | `Compute` | No active caller located |
| `Legacy/CheckNoiseSampler.compute` | `Underground` | No active caller located |
| `Legacy/IndirectArgsCreator.compute` | `Main` | No active caller located |
| `Legacy/StructureCheckFilter.compute` | `CSMain` | No active caller located |
| `Legacy/StructureCheckPoint.compute` | `CSMain` | No active caller located |
| `Legacy/StructureCheckVerificator.compute` | `CSMain` | No active caller located |
| `Legacy/TerrainAnalyzerGPU.compute` | `Terrain` | No active caller located |
| `Legacy/TerrainGenerator.compute` | `GenerateFull` | No active caller located |
| `Legacy/TerrainMapCombinerGPU.compute` | `CombineDetails` | No active caller located |
| `Legacy/TriCountToVertCount.compute` | `Main` | No active caller located |
| `LightBaker/ChunkLightPrimer.compute` | `CleanChunk`, `CopyHash` | No conflict found |
| `LightBaker/ObjectLightBaker.compute` | `BakeLights` | No conflict found |
| `LightBaker/ShadowBaker.compute` | `BakeLights` | No conflict found |
| `LightBaker/SubchunkPrimer.compute` | `PrimeSubchunks`, `PrimeQueue` | No conflict found |
| `MapData/DensitySimplificator.compute` | `Simplify` | No conflict found |
| `MapData/MultiMapTranscriber.compute` | `Transcribe` | No conflict found |
| `MapData/ReplaceDictChunk.compute` | `CSMain` | No conflict found |
| `MapData/TranscribeMapInfo.compute` | `TranscribeMap`, `TranscribeFaces` | No conflict found |
| `MemoryStructures/GatherAllocGroup.compute` | `CSMain` | No conflict found |
| `MemoryStructures/Heap/AllocateData.compute` | `CSMain` | No conflict found |
| `MemoryStructures/Heap/DeAllocateData.compute` | `CSMain` | No conflict found |
| `MemoryStructures/Heap/MigrateBalancedBlock.compute` | `Copy`, `Commit`, `ShiftJournalToTemp`, `ShiftJournalFromTemp` | No conflict found |
| `MemoryStructures/Heap/PrepareHeap.compute` | `Prepare` | No conflict found |
| `MemoryStructures/SegmentBin/AllocateChunk.compute` | `CSMain` | No active caller located |
| `MemoryStructures/SegmentBin/ChunkLLConstructor.compute` | `CSMain` | No active caller located |
| `MemoryStructures/SegmentBin/DeAllocateChunk.compute` | `CSMain` | No active caller located |
| `MemoryStructures/SegmentBin/SectionConstructor.compute` | `CSMain` | No active caller located |
| `StartupPlacement/SurfaceFinder.compute` | `FindSurface` | Corrected |
| `StartupPlacement/WeightedPlacement.compute` | `WeightedPlace`, `FindSmallest` | Corrected |
| `TerrainGeneration/BaseGeneration/BaseMapCollector.compute` | `CollectReal`, `CollectVisual` | No conflict found |
| `TerrainGeneration/BaseGeneration/ChunkDataGen.compute` | `Generate` | Corrected |
| `TerrainGeneration/BaseGeneration/CMarchingCubes.compute` | `March`, `MarchTyped` | Corrected |
| `TerrainGeneration/BaseGeneration/CustomModels.compute` | `ScatterMetadata`, `CollectModels`, `EmitModels`, `ScatterMetadataTyped`, `CollectModelsTyped`, `EmitModelsTyped`, `CollectModelsExternalMap`, `EmitModelsExternalMap` | Migrated |
| `TerrainGeneration/BaseGeneration/FullBiomeSampler.compute` | `CSMain` | No conflict found |
| `TerrainGeneration/BaseGeneration/MapCompressor.compute` | `CSMain`, `PackRegion`, `CSMainTyped`, `PackRegionTyped` | Migrated |
| `TerrainGeneration/BaseGeneration/MarchTransitionCells.compute` | `MarchTransition`, `MarchTransitionTyped` | Corrected |
| `TerrainGeneration/Entities/EntityIdentifier.compute` | `Identify`, `PrepareAllocation`, `InitializeCandidates`, `LoadCount`, `Prune`, `AddNeighbor`, `IdentifyTyped`, `PrepareAllocationTyped`, `InitializeCandidatesTyped`, `LoadCountTyped`, `PruneTyped`, `AddNeighborTyped`, `PruneSharedHeap`, `AddNeighborSharedHeap` | Migrated |
| `TerrainGeneration/Entities/EntityTranscriber.compute` | `CSMain` | No conflict found |
| `TerrainGeneration/Readback/BaseMemorySize.compute` | `CSMain` | No active caller located |
| `TerrainGeneration/Readback/DivideByThreads.compute` | `CSMain` | No active caller located |
| `TerrainGeneration/Readback/GenPointRealloc.compute` | `CombineCount`, `CopyToNewAlloc`, `CopyToNewAllocInPlace` | Migrated |
| `TerrainGeneration/Readback/MeshDrawArgs.compute` | `CSMain` | No conflict found |
| `TerrainGeneration/Readback/ReplaceMeshAddress.compute` | `MeshAddress`, `ChunkOffset` | No active caller located |
| `TerrainGeneration/Readback/TranscribeTriangles.compute` | `Transcribe` | No conflict found |
| `TerrainGeneration/Readback/TranscribeVertices.compute` | `Transcribe` | No conflict found |
| `TerrainGeneration/Structures/StructureChunkGenerator.compute` | `CSMain` | No conflict found |
| `TerrainGeneration/Structures/StructureIdentifier.compute` | `Identify`, `Check`, `Prune`, `IdentifyTyped`, `CheckTyped`, `PruneTyped` | Migrated |
| `TerrainGeneration/Structures/StructureLODSampler.compute` | `CSMain`, `CSMainTyped` | Migrated |
| `TerrainGeneration/Structures/StructureMemorySize.compute` | `CSMain` | No active caller located |
| `TerrainGeneration/Structures/StructureSizeCounter.compute` | `CSMain` | No conflict found |
| `TerrainGeneration/Structures/StructureSystem/ComputeBatchSetup.compute` | `InitBins`, `BuildBinClosest`, `SectionGrid`, `BuildFrontierPrefix` | No active caller located |
| `TerrainGeneration/Structures/StructureSystem/CreatePathStructures.compute` | `BacktrackGridPath`, `CapDanglingSockets`, `BacktrackGridPathTyped`, `CapDanglingSocketsTyped` | Migrated |
| `TerrainGeneration/Structures/StructureSystem/GraphConnector.compute` | `ClearSockets`, `SetSocketConnections`, `ConnectGraph`, `ClearSocketsTyped`, `SetSocketConnectionsTyped`, `ConnectGraphTyped` | Migrated |
| `TerrainGeneration/Structures/StructureSystem/PathBatchPlanner.compute` | `CountPathSizes`, `FinalizePathPlanner`, `ClearVisitedPathIds`, `CountPathSizesTyped`, `FinalizePathPlannerTyped`, `ClearVisitedPathIdsTyped` | Migrated |
| `TerrainGeneration/Structures/StructureSystem/PopulatePaths.compute` | `BatchPathfind`, `BatchPathfindTyped` | Migrated |
| `TerrainGeneration/Structures/StructureSystem/SampleAnchors.compute` | `SamplePoints`, `PoissonPrune`, `SamplePointsTyped`, `PoissonPruneTyped` | Migrated |
| `TerrainGeneration/Structures/StructureSystem/SanitatePathBatches.compute` | `SelectAnchorPieces`, `GetRealEndpoints`, `CountAnchorConnections`, `FilterPathAnchors`, `SelectAnchorPiecesTyped`, `GetRealEndpointsTyped`, `CountAnchorConnectionsTyped`, `FilterPathAnchorsTyped` | Migrated |
| `TerrainGeneration/Structures/StructureSystem/StructurePostProcess.compute` | `InitStructurePruneState`, `InitDepthTables`, `BuildStructureBins`, `CalculateMinDepths`, `EmitFinalStructures`, `InitStructurePruneStateTyped`, `InitDepthTablesTyped`, `BuildStructureBinsTyped`, `CalculateMinDepthsTyped`, `EmitFinalStructuresTyped` | Migrated |
| `TerrainGeneration/Structures/TranscribeStructPoints.compute` | `Transcribe`, `TranscribeTyped`, `TranscribeSharedHeap` | Migrated |
| `TerrainGeneration/SurfaceChunk/FullNoiseSampler.compute` | `Generate` | No active caller located |
| `TerrainGeneration/SurfaceChunk/NoiseMapSampler.compute` | `Generate` | No active caller located |
| `TerrainGeneration/SurfaceChunk/SimplifyMap.compute` | `CSMain` | No conflict found |
| `TerrainGeneration/SurfaceChunk/SurfaceMapSampler.compute` | `CSMain` | No conflict found |
| `TerrainGeneration/SurfaceChunk/TerrainMapCombiner.compute` | `CombineDetails` | No active caller located |
| `TerrainGeneration/SurfaceChunk/TranscribeSurfaceMap.compute` | `CSMain` | No conflict found |
| `Utility/ClearCounters.compute` | `CSMain` | No conflict found |
| `Utility/Copy.compute` | `CopyCount`, `CopyBuffer`, `CopyIndirect`, `CopyToStorage`, `CopyDirectToStorage`, `CopyFromStorage`, `CopyCountInPlace`, `CopyBufferInPlace`, `CopyIndirectInPlace`, `CopyFromStorageInPlace` | Corrected |
| `Utility/CountToArgs.compute` | `CSMain` | No conflict found |
| `Utility/IndirectMapInitialize.compute` | `CSMain` | No active caller located |
| `Utility/PrefixArgsCreator.compute` | `CSMain` | No conflict found |
