using System.Collections.Generic;
using System.Runtime.InteropServices;
using Arterra.Data.Models;
using System.Threading.Tasks;
using Arterra.Core;
using System.Linq;
using UnityEngine;
using Unity.Collections;
using Arterra.Configuration;
using Arterra.Data.Generation;
using Arterra.Data.Material;
using Arterra.Data.Entity;
using Arterra.Data.Biome;
using Arterra.Configuration.Quality;
using Arterra.Core.Storage;
using Arterra.GamePlay;
using Material = Arterra.Data.Material;
using Arterra.Data.Structure;
using Arterra.Utils;
using Arterra.GamePlay.Interaction;
using Arterra.Engine.Audio;
using Arterra.GamePlay.UI;
using Arterra.Engine.Rendering;
using Unity.Mathematics;
using static Arterra.Core.Storage.SharedResourceManager;
using MeshGenerator = Arterra.Engine.Terrain.MeshGeneration.Creator;
using Arterra.Core.Network;
using Arterra.Core.Network.Authentication;

namespace Arterra.Engine.Terrain{
/// <summary>  The factory protocol for the collective game system. This
/// protocol tracks the proper process to facilitate large
/// context switches within the game. Any new systems should
/// be added to this protocol with awareness of its dependencies. </summary>
public static class SystemProtocol{
    private static SystemState state = SystemState.Inactive;
    public static Task ShutdownTask { get; private set; } = Task.CompletedTask;

    static SystemProtocol() {　Reset();　}

    /// <summary> Resets the system state </summary>
    public static void Reset() => state = SystemState.Inactive;

    /// <summary> Performs the proper startup protocol when the <b>world</b> is initialized
    /// (this excludes when the main menu is displayed). This is a static factory protocol and only
    /// changes when modifying the system's functionality through its source code. </summary>
    public static async Task Startup(){
        if (state == SystemState.Active) return;
        if (state != SystemState.Inactive) Shutdown();
        if (!ShutdownTask.IsCompletedSuccessfully)
            throw new System.InvalidOperationException("Await SystemProtocol.ShutdownTask before starting another world.");
        state = SystemState.Active;
        NetworkManager.Initialize();

        IRegister.Setup(Config.CURRENT);
        EntityManager.EnsurePlayerEntity();
        SharedResourceManager.Initialize();
        GenerationPreset.Initialize();

        GPUMapManager.Initialize();
        GPUStructureManager.Initialize();
        CPUMapManager.Initialize();
        WorldDataHandler.Initialize();

        EntityManager.Initialize();
        Rendering.LightBaker.Initialize();
        StartupPlacer.Initialize();

        AudioManager.Instance.Initialize();
        TerrainUpdate.Initialize();
        //We need to make sure keybinds are rebound in the same order
        //as the state they were saved at
        InputPoller.Initialize();
        GameUIManager.Initialize();

        AtmospherePass.Initialize();
        NauseaPass.Initialize();
        DizzinessPass.Initialize();
        BlindnessPass.Initialize();
        if (World.WORLD_SELECTION.First.Value.Local != null) 
            Chunk.Initialize();
        OptionsHandler.RefreshDisplayMap();

        Structure.Creator.PresetData();
        Surface.Creator.PresetData();
        Map.Creator.PresetData();
        EntityGenerator.Initialize();
        MeshGenerator.PresetData();
        SubChunkShaderGraph.PresetData();
        RegionReconstructor.PresetData();
        SpriteExtruder.PresetData();

        Readback.AsyncGenInfoReadback.PresetData();
        Readback.AsyncMeshReadback.PresetData();

        if (!await NetworkManager.StartSessionAsync() || state != SystemState.Active)
            return;
        PlayerHandler.Initialize(InitializePlayerWorld);

        void InitializePlayerWorld() {
            GameUIManager.InitializePlayerUI();
            ChunkGenerationDriver.Initialize(NetworkManager.IsActingServer
                ? new LocalChunkSource() : new ClientSource(PlayerHandler.GetPlayerId()));
            if (NetworkManager.IsActingServer)
                StartupPlacer.NotifyChunkStreamingReady();
            VisualChunkGenerationDriver.Initialize(ChunkGenerationDriver.Local.Source);
            OctreeTerrain.Initialize();
            LoadingHandler.Activate();
        }
    }

    /// <summary>  Sets up the minimal amount of information to operate and use
    /// limited systems without initializing the full capabilities of the game </summary>
    public static void MinimalStartup() {
        if (state == SystemState.Limited) return;
        if (state != SystemState.Inactive) Shutdown();
        if (!ShutdownTask.IsCompletedSuccessfully)
            throw new System.InvalidOperationException("Await SystemProtocol.ShutdownTask before starting another world.");
        state = SystemState.Limited;

        IRegister.Setup(Config.CURRENT);
        SharedResourceManager.Initialize(true);
        GenerationPreset.MinimalInitialize();
        if (World.WORLD_SELECTION.First.Value.Local != null) Chunk.MinimalInitialze();
    }

    /// <summary> Performs the proper shutdown protocol depending on what system state the game is in
    /// returning the system to a clean uninitialized state. This is a static factory protocol and
    /// only changes when modifying the system's functionality through its source code. </summary>
    public static void Shutdown() {
        if (state == SystemState.Active || (state == SystemState.Stopping && ShutdownTask.IsFaulted)) {
            state = SystemState.Stopping;
            ShutdownTask = ShutdownAll();
            _ = ReportShutdown(ShutdownTask);
        } else if (state == SystemState.Limited) {
            ShutdownMinimal();
            state = SystemState.Inactive;
            ShutdownTask = Task.CompletedTask;
        }
    }

    private static async Task ReportShutdown(Task shutdown) {
        try { await shutdown; }
        catch (System.Exception exception) { Debug.LogException(exception); }
    }

    private static async Task ShutdownAll() {
        var shutdownTimer = System.Diagnostics.Stopwatch.StartNew();
        // Startup marks state as Active before all systems are guaranteed initialized.
        // Shutdown must therefore tolerate partially initialized systems.
        static void TryShutdown(System.Action action, string systemName) {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try {
                action?.Invoke();
            } catch (System.Exception ex) {
                Debug.LogWarning($"[{System.DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff} UTC] [Shutdown] Failed {systemName} after {timer.ElapsedMilliseconds} ms: {ex}");
            }
        }

        static async Task TryShutdownAsync(System.Func<Task> action, string systemName) {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try {
                await action();
            } catch (System.Exception ex) {
                Debug.LogWarning($"[{System.DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff} UTC] [Shutdown] Failed {systemName} after {timer.ElapsedMilliseconds} ms: {ex}");
            }
        }

        TryShutdown(() => StartupPlacer.Release(), nameof(StartupPlacer));
        TryShutdown(() => TerrainUpdate.Release(), nameof(TerrainUpdate));
        TryShutdown(() => EntityManager.FlushPendingHandlers(), nameof(EntityManager));
        TryShutdown(() => PlayerConnection.DisconnectPlayers(), nameof(PlayerConnection));
        // Finish disconnect callbacks while player saves and chunk subscriptions are still available.
        await TryShutdownAsync(() => NetworkManager.StopLocalAsync(), nameof(NetworkManager));
        Task networkShutdown = TryShutdownAsync(() => NetworkManager.DisableMultiplayer(), nameof(NetworkManager));
        TryShutdown(() => ChunkGenerationDriver.Local?.Source.Dispose(), nameof(ChunkSource));
        TryShutdown(() => VisualChunkGenerationDriver.Local?.Dispose(), nameof(VisualChunkGenerationDriver));
        TryShutdown(() => CPUMapManager.StopGeneration(), "Stop chunk generation");
        TryShutdown(() => MapGenerationPipeline.ReleaseAll(), nameof(MapGenerationPipeline));
        TryShutdown(() => ArterraRuntime.FinishGraphics(), "Drain submitted GPU work");
        TryShutdown(() => OctreeTerrain.Disable(), nameof(OctreeTerrain));
        TryShutdown(() => ChunkGenerationDriver.Local?.Release(), nameof(ChunkGenerationDriver));
        // Detach chunks and flush entity handlers now; await remaining saves after resource teardown.
        Task cpuMapShutdown = TryShutdownAsync(() => CPUMapManager.ReleaseAsync(), nameof(CPUMapManager));
        TryShutdown(() => AudioManager.Instance?.Release(), nameof(AudioManager));
        TryShutdown(() => PlayerHandler.Release(), nameof(PlayerHandler));
        TryShutdown(() => EntityManager.Release(), nameof(EntityManager));
        TryShutdown(() => Rendering.LightBaker.Release(), nameof(Rendering.LightBaker));
        TryShutdown(() => AtmospherePass.Release(), nameof(AtmospherePass));
        TryShutdown(() => NauseaPass.Release(), nameof(NauseaPass));
        TryShutdown(() => DizzinessPass.Release(), nameof(DizzinessPass));
        TryShutdown(() => BlindnessPass.Release(), nameof(BlindnessPass));
        TryShutdown(() => SubChunkShaderGraph.Unset(), nameof(SubChunkShaderGraph));
        TryShutdown(() => Readback.AsyncMeshReadback.Release(), nameof(Readback.AsyncMeshReadback));
        TryShutdown(() => GPUStructureManager.Release(), nameof(GPUStructureManager));
        TryShutdown(() => GPUMapManager.Release(), nameof(GPUMapManager));
        TryShutdown(() => GenerationPreset.Release(), nameof(GenerationPreset));
        TryShutdown(() => WorldDataHandler.Release(), nameof(WorldDataHandler));
        TryShutdown(() => SharedResourceManager.Release(), nameof(SharedResourceManager));
        await Task.WhenAll(cpuMapShutdown, networkShutdown);
        state = SystemState.Inactive;
    }

    private static void ShutdownMinimal() {
        GenerationPreset.MinimalRelease();
        SharedResourceManager.Release();
    }

    private enum SystemState {
        Inactive,
        Active,
        Limited,
        Stopping,
    }
}


/// <summary>
/// By default,information may be stored in settings or on storage where it is
/// likely serialized to be version independent. This class is responsible for acquiring
/// and deserializing all information pertinent to terrain generation from these locations
/// and copying the necessary information to the GPU for use in the terrain generation, shaders
/// and other systems primarily on the GPU.
/// </summary>
public static class GenerationPreset
{
    private static MaterialHandle materialHandle;
    private static ModelHandle modelHandle;
    private static NoiseHandle noiseHandle;
    private static BiomeHandle biomeHandle;
    private static StructHandle structHandle;
    /// <exclude />
    public static EntityHandle entityHandle;

    /// <summary>
    /// Initializes the GenerationPreset. Must be called before any generation is done.
    /// This process loads all necessary information from the settings and copies it to the GPU.
    /// </summary>
    public static void Initialize(){
        materialHandle.Initialize();
        modelHandle.Initialize();
        noiseHandle.Initialize();
        biomeHandle.Initialize();
        structHandle.Initialize();
        entityHandle.Initialize();
    }

    /// <summary>
    /// Initializes the minimum amount of resources to
    /// display materials and process compute geometry in the same way
    /// </summary>
    public static void MinimalInitialize() {
        materialHandle.Initialize();
        modelHandle.Initialize();
    }

    /// <summary> Releases the minimum amount of resources to display
    /// materials and process compute geometry in the same way </summary>
    public static void MinimalRelease() {
        materialHandle.Release();
        modelHandle.Release();
    }

    /// <summary>
    /// Releases all generation information that has been allocated on the GPU and
    /// elsewhere. Call this method before the program exits to prevent memory leaks.
    /// </summary>
    public static void Release(){
        materialHandle.Release();
        modelHandle.Release();
        noiseHandle.Release();
        biomeHandle.Release();
        structHandle.Release();
        entityHandle.Release();
    }

    /// <summary>Uploads model collections, submodel offsets, and source geometry as global GPU buffers.</summary>
    public struct ModelHandle {
        private ComputeBuffer vertices;
        private ComputeBuffer indices;
        private ComputeBuffer models;
        private ComputeBuffer submodels;

        [StructLayout(LayoutKind.Sequential)]
        private struct ModelVertex {
            public Vector3 Position;
            public Vector3 Normal;
            public uint Color;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ModelDescriptor {
            public uint ModelsStart, ModelsCount, DefaultRenderInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SubmodelDescriptor {
            public uint VertexStart, VertexCount, IndexStart, IndexCount;
        }

        public void Initialize() {
            GraphicsResourceContext gpuContext = GraphicsGeneration;
            Release();
            var catalogue = Config.CURRENT.Generation.Models.Reg;
            if (catalogue.Count < 2 || catalogue[0].Name != "Regular" || catalogue[1].Name != "Flipped")
                throw new System.InvalidOperationException("Model catalogue slots 0 and 1 must be Regular and Flipped.");

            var sourceVertices = new List<ModelVertex>();
            var sourceIndices = new List<uint>();
            var descriptors = new ModelDescriptor[catalogue.Count];
            var submodelDescriptors = new List<SubmodelDescriptor>();
            for (int i = 2; i < catalogue.Count; i++) {
                CustomModel model = catalogue[i];
                model.DefaultRenderInfo.Validate(model.Models.value.Count);
                descriptors[i] = new ModelDescriptor {
                    ModelsStart = (uint)submodelDescriptors.Count,
                    ModelsCount = (uint)model.Models.value.Count,
                    DefaultRenderInfo = model.DefaultRenderInfo.Data
                };

                foreach (var submodel in model.Models.value)
                    AppendSubmodel(
                        submodel,
                        model.Name,
                        sourceVertices,
                        sourceIndices,
                        submodelDescriptors
                    );
            }

            int modelCount = catalogue.Count;
            vertices = new ComputeBuffer(System.Math.Max(1, sourceVertices.Count), 28);
            indices = new ComputeBuffer(System.Math.Max(1, sourceIndices.Count), 4);
            models = new ComputeBuffer(modelCount, 12);
            submodels = new ComputeBuffer(System.Math.Max(1, submodelDescriptors.Count), 16);
            // Upload catalogue data through the generation context, as with the other preset handles.
            if (sourceVertices.Count != 0) gpuContext.SetBufferData(vertices, sourceVertices);
            if (sourceIndices.Count != 0) gpuContext.SetBufferData(indices, sourceIndices);
            gpuContext.SetBufferData(models, descriptors);
            if (submodelDescriptors.Count != 0) gpuContext.SetBufferData(submodels, submodelDescriptors);
            Shader.SetGlobalBuffer("_ModelVertices", vertices);
            Shader.SetGlobalBuffer("_ModelIndices", indices);
            Shader.SetGlobalBuffer("_ModelInfo", models);
            Shader.SetGlobalBuffer("_SubmodelInfo", submodels);
        }

        private static void AppendSubmodel(CustomModel.ModelData model, string collectionName,
            List<ModelVertex> sourceVertices, List<uint> sourceIndices, List<SubmodelDescriptor> descriptors) {
            Mesh mesh = Resources.Load<Mesh>(model.MeshPath);
            if (mesh == null || !mesh.isReadable)
                throw new System.InvalidOperationException($"Custom model {collectionName} requires a readable Mesh at Resources/{model.MeshPath}.");

            var positions = mesh.vertices;
            var normals = mesh.normals;
            var colors = mesh.colors32;
            var triangles = mesh.triangles;
            if (normals.Length != positions.Length)
                throw new System.InvalidOperationException($"Custom model {collectionName} at {model.MeshPath} requires vertex normals.");

            descriptors.Add(new SubmodelDescriptor {
                VertexStart = (uint)sourceVertices.Count, VertexCount = (uint)positions.Length,
                IndexStart = (uint)sourceIndices.Count, IndexCount = (uint)triangles.Length
            });
            for (int v = 0; v < positions.Length; v++) {
                Color32 color = colors.Length == positions.Length ? colors[v] : new Color32(255, 255, 255, 255);
                sourceVertices.Add(new ModelVertex {
                    Position = positions[v], Normal = normals[v],
                    Color = (uint)(color.r | color.g << 8 | color.b << 16 | color.a << 24)
                });
            }
            foreach (int index in triangles) sourceIndices.Add((uint)index);
        }

        public void Release() {
            vertices?.Release(); vertices = null;
            indices?.Release(); indices = null;
            models?.Release(); models = null;
            submodels?.Release(); submodels = null;
        }

    }

    /// <summary>Responsible for deserializing all material display information as well as copying all textures to the GPU.
    /// Material display information includes information on each material's visual representation as a solid, liquid,
    /// and gas <seealso cref="MaterialData"/>. Textures are copied from the <see cref="Config.GenerationSettings.Textures"/>
    /// registry and should be referenced in the GPU by their index in that registry. </summary>
    public struct MaterialHandle{
        const int textureSize = 128;
        const TextureFormat textureFormat = TextureFormat.RGBA32;

        Texture2DArray textureArray;
        ComputeBuffer terrainData;
        ComputeBuffer liquidData;
        ComputeBuffer atmosphericData;

        /// <summary> Initializes the <see cref="MaterialHandle" />. Deserializes and copies all information to
            /// the GPU for use in the terrain generation process. Information is stored in global GPU buffers
            /// <c>_MatTerrainData</c>, <c>_MatAtmosphericData</c>, <c>_MatLiquidData</c>, and <c>_Textures</c>. </summary>
            public void Initialize() {
                GraphicsResourceContext gpuContext = GraphicsGeneration;
                static void SerializeGeoShader(MaterialData mat, ref MaterialData.TerrainData terr) {
                    if (!terr.GeoShaderIndex.HasGeoShader) return;
                    Catalogue<GeoShader> shaderInfo = Config.CURRENT.Quality.GeoShaders.value.Categories;
                    ref MaterialData.TerrainData.GeoShaderInfo info = ref terr.GeoShaderIndex;
                    string Key = mat.RetrieveKey((int)info.MajorIndex);
                    info.HasGeoShader = false; //If we fail any checks here on out, ignore this entry
                    if (!shaderInfo.Contains(Key)) return;

                    info.MajorIndex = (uint)shaderInfo.RetrieveIndex(Key);
                    IRegister subReg = shaderInfo.Retrieve((int)info.MajorIndex).GetRegistry();
                    Key = mat.RetrieveKey((int)info.MinorIndex);
                    if (subReg == null || !subReg.Contains(Key)) return;
                    info.MinorIndex = (uint)subReg.RetrieveIndex(Key);
                    info.HasGeoShader = true;
                }
                Release();
                Material.Generation matInfo = Config.CURRENT.Generation.Materials.value;
                Catalogue<TextureContainer> textureInfo = Config.CURRENT.Generation.Textures;
                Catalogue<CustomModel> modelInfo = Config.CURRENT.Generation.Models;
                List<MaterialData> MaterialDictionary = matInfo.MaterialDictionary.Reg;
                MaterialData.TerrainData[] MaterialTerrain = new MaterialData.TerrainData[MaterialDictionary.Count];

                int numMats = MaterialDictionary.Count;
                terrainData = new ComputeBuffer(numMats, sizeof(float) + sizeof(int) * 3, ComputeBufferType.Structured);
                atmosphericData = new ComputeBuffer(numMats, sizeof(float) * 6 + sizeof(uint), ComputeBufferType.Structured);
                liquidData = new ComputeBuffer(numMats, sizeof(float) * (4 * 2 + 2 * 2 + 3), ComputeBufferType.Structured);

                for (int i = 0; i < MaterialDictionary.Count; i++) {
                    MaterialData material = MaterialDictionary[i];
                    MaterialData.TerrainData terrain = material.terrainData;
                    string Key = material.RetrieveKey(terrain.Texture);
                    if (textureInfo.Contains(Key)) terrain.Texture = textureInfo.RetrieveIndex(Key);
                    Key = material.RetrieveKey((int)terrain.ModelIndex);
                    if (modelInfo.Contains(Key)) terrain.ModelIndex = (uint)modelInfo.RetrieveIndex(Key);
                    SerializeGeoShader(material, ref terrain);
                    material.Preset(material);

                    MaterialTerrain[i] = terrain;
                }

                gpuContext.SetBufferData(atmosphericData, MaterialDictionary.Select(e => e.AtmosphereScatter).ToArray());
                gpuContext.SetBufferData(liquidData, MaterialDictionary.Select(e => e.liquidData).ToArray());
                gpuContext.SetBufferData(terrainData, MaterialTerrain);
                //Bad naming scheme -> (value.texture.value.texture)
                Texture2DArray textures = GenerateTextureArray(textureInfo.Reg.Select(e => e.self.texture).ToArray());
                Shader.SetGlobalTexture("_Textures", textures);
                Shader.SetGlobalBuffer("_MatTerrainData", terrainData);
                Shader.SetGlobalBuffer("_MatAtmosphericData", atmosphericData);
                Shader.SetGlobalBuffer("_MatLiquidData", liquidData);

                Shader.SetGlobalTexture("_LiquidFineWave", matInfo.liquidFineWave.value);
                Shader.SetGlobalTexture("_LiquidCoarseWave", matInfo.liquidCoarseWave.value);
            }

        /// <summary> Releases all buffers and textures used by the MaterialHandle.
        /// Call this method before the program exits to prevent memory leaks. </summary>
        public void Release(){
            terrainData?.Release();
            atmosphericData?.Release();
            liquidData?.Release();
        }

        private Texture2DArray GenerateTextureArray(Texture2D[] textures)
        {
            textureArray = new Texture2DArray(textureSize, textureSize, textures.Length, textureFormat, true);
            for(int i = 0; i < textures.Length; i++)
            {
                textureArray.SetPixels32(textures[i].GetPixels32(), i);
            }
            textureArray.Apply();
            return textureArray;
        }
    }
    /// <summary>
    /// Responsible for deserializing all noise generation settings and copying it to the GPU
    /// for use in the terrain generation process. <seealso cref="Config.GenerationSettings.Noise"/>.
    /// </summary>
    public struct NoiseHandle{
        internal ComputeBuffer indexBuffer;
        internal ComputeBuffer settingsBuffer;
        internal ComputeBuffer offsetsBuffer;
        internal ComputeBuffer splinePointsBuffer;

        /// <summary>
        /// Initializes the <see cref="NoiseHandle"/> . Deserializes and copies all information
        /// contained by <see cref="Config.GenerationSettings.Noise"/> to the GPU.
        /// Information is stored in global GPU buffers <c>_NoiseIndexes</c>, <c>_NoiseSettings</c>,
        /// <c>_NoiseOffsets</c> and <c>_NoiseSplinePoints</c>.
        /// </summary>
        public void Initialize(){
            GraphicsResourceContext gpuContext = GraphicsGeneration;
            Release();
            List<Noise> samplerDict = Config.CURRENT.Generation.Noise.Reg;
            uint[] indexPrefixSum = new uint[(samplerDict.Count + 1) * 2];
            NoiseSettings[] settings = new NoiseSettings[samplerDict.Count];
            List<Vector3> offsets = new List<Vector3>();
            List<Vector4> splinePoints = new List<Vector4>();
            for(int i = 0; i < samplerDict.Count; i++){
                indexPrefixSum[2 * (i+1)] = (uint)samplerDict[i].OctaveOffsets.Length + indexPrefixSum[2*i];
                indexPrefixSum[2 * (i+1) + 1] = (uint)samplerDict[i].SplineKeys.Length + indexPrefixSum[2*i+1];
                settings[i] = new NoiseSettings(samplerDict[i]);
                offsets.AddRange(samplerDict[i].OctaveOffsets);
                splinePoints.AddRange(samplerDict[i].SplineKeys);
            }

            indexBuffer = new ComputeBuffer(samplerDict.Count + 1, sizeof(uint) * 2, ComputeBufferType.Structured);
            settingsBuffer = new ComputeBuffer(samplerDict.Count, sizeof(float) * 3, ComputeBufferType.Structured);
            offsetsBuffer = new ComputeBuffer(offsets.Count, sizeof(float) * 3, ComputeBufferType.Structured);
            splinePointsBuffer = new ComputeBuffer(splinePoints.Count, sizeof(float) * 4, ComputeBufferType.Structured);

            gpuContext.SetBufferData(indexBuffer, indexPrefixSum);
            gpuContext.SetBufferData(settingsBuffer, settings);
            gpuContext.SetBufferData(offsetsBuffer, offsets);
            gpuContext.SetBufferData(splinePointsBuffer, splinePoints);

            Shader.SetGlobalBuffer("_NoiseIndexes", indexBuffer);
            Shader.SetGlobalBuffer("_NoiseSettings", settingsBuffer);
            Shader.SetGlobalBuffer("_NoiseOffsets", offsetsBuffer);
            Shader.SetGlobalBuffer("_NoiseSplinePoints", splinePointsBuffer);
        }

        /// <summary>
        /// Releases all buffers used by the NoiseHandle.
        /// Call this method before the program exits to prevent memory leaks.
        /// </summary>
        public void Release()
        {
            indexBuffer?.Release();
            settingsBuffer?.Release();
            offsetsBuffer?.Release();
            splinePointsBuffer?.Release();
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct NoiseSettings
        {
            public float noiseScale;
            public float persistance;
            public float lacunarity;
            public NoiseSettings(Noise noise){
                noiseScale = noise.noiseScale;
                persistance = noise.persistance;
                lacunarity = noise.lacunarity;
            }
        }
    }


    /// <summary>
    /// Responsible for deserializing all biome generation settings and copying it to the GPU for use
    /// in the terrain generation process. <seealso cref="Config.GenerationSettings.Biomes"/>.
    /// </summary>
    public struct BiomeHandle{
        ComputeBuffer SurfTreeBuffer;
        ComputeBuffer CaveTreeBuffer;
        ComputeBuffer biomePrefCountBuffer;
        ComputeBuffer biomeMatBuffer;
        ComputeBuffer biomeEntityBuffer;
        ComputeBuffer structGenBuffer;
        ComputeBuffer sSysGenBuffer;

        /// <summary>
        /// Initializes the <see cref="BiomeHandle"/>. Deserializes and copies all information
        /// contained by <see cref="Config.GenerationSettings.Biomes"/> to the GPU. Deserializing
        /// the registry involves constructing an R-Tree LUT which is then copied to the GPU. Information
        /// about this LUT is stored in global GPU buffers <c>_BiomeSurfTree</c>, <c>_BiomeCaveTree</c>,
        /// while information on what each biome contains is stored in <c>_BiomeMaterials</c>, <c>_BiomeStructureData</c>,
        /// and <c>_BiomeEntities</c>, referencable through the <c>_BiomePrefCount</c> prefix sum buffer.
        /// </summary>
        public void Initialize()
        {
            GraphicsResourceContext gpuContext = GraphicsGeneration;
            Release();
            List<BiomeVariety> surface = Config.CURRENT.Generation.Biomes.value.SurfaceBiomes.varieties.Reg;
            List<BiomeVariety> seafloor = Config.CURRENT.Generation.Biomes.value.SeafloorBiomes.varieties.Reg;
            List<BiomeVariety> cave = Config.CURRENT.Generation.Biomes.value.CaveBiomes.varieties.Reg;
            List<BiomeVariety> sky = Config.CURRENT.Generation.Biomes.value.SkyBiomes.varieties.Reg;
            List<BiomeVariety> sea = Config.CURRENT.Generation.Biomes.value.SeaBiomes.varieties.Reg;
            List<Info> biomes = new List<Info>();
            biomes.AddRange(surface.Select(e => e.info.value));
            biomes.AddRange(seafloor.Select(e => e.info.value));
            biomes.AddRange(cave.Select(e => e.info.value));
            biomes.AddRange(sky.Select(e => e.info.value));
            biomes.AddRange(sea.Select(e => e.info.value));

            int numBiomes = biomes.Count;
            uint[,] biomePrefSum = new uint[numBiomes + 1, 6]; //Prefix sum
            List<Info.BMaterial> biomeMaterial = new();
            List<Info.TerrainStructure> biomeStructures = new();
            List<Info.EntityGen> biomeEntities = new();
            List<Info.BStructSystem> biomeSSystems = new();

            for (int i = 0; i < numBiomes; i++) {
                biomePrefSum[i+1, 0] = (biomes[i].GroundMaterials.value == null ? 0 : (uint)biomes[i].GroundMaterials.value.Count) + biomePrefSum[i, 2];
                biomePrefSum[i+1, 1] = (biomes[i].SurfaceMaterials.value == null ? 0 : (uint)biomes[i].SurfaceMaterials.value.Count) + biomePrefSum[i + 1, 0];
                biomePrefSum[i+1, 2] = (biomes[i].LiquidMaterials.value == null ? 0 : (uint)biomes[i].LiquidMaterials.value.Count) + biomePrefSum[i + 1, 1];
                biomePrefSum[i+1, 3] = (biomes[i].Structures.value == null ? 0 : (uint)biomes[i].Structures.value.Count) + biomePrefSum[i, 3];
                biomePrefSum[i+1, 4] = (biomes[i].Entities.value == null ? 0 : (uint)biomes[i].Entities.value?.Count) + biomePrefSum[i, 4];
                biomePrefSum[i+1, 5] = (biomes[i].StructureSystems.value == null ? 0 : (uint)biomes[i].StructureSystems.value?.Count) + biomePrefSum[i, 5];
                biomeMaterial.AddRange(biomes[i].MaterialSerial(biomes[i].GroundMaterials));
                biomeMaterial.AddRange(biomes[i].MaterialSerial(biomes[i].SurfaceMaterials));
                biomeMaterial.AddRange(biomes[i].MaterialSerial(biomes[i].LiquidMaterials));
                if(biomes[i].Structures.value != null) biomeStructures.AddRange(biomes[i].StructureSerial);
                if(biomes[i].Entities.value != null) biomeEntities.AddRange(biomes[i].EntitySerial);
                if(biomes[i].StructureSystems.value != null) biomeSSystems.AddRange(biomes[i].StructureSystemSerial);
            }

            int matStride = sizeof(int) + sizeof(float) * 4;
            int structStride = sizeof(uint) + sizeof(float);
            int entityStride = sizeof(uint) + sizeof(float);
            int sSysStride = sizeof(int) + sizeof(float) * 4;
            biomePrefCountBuffer = new ComputeBuffer(numBiomes + 1, sizeof(uint) * 6, ComputeBufferType.Structured);
            if(biomeMaterial.Count > 0) biomeMatBuffer = new ComputeBuffer(biomeMaterial.Count, matStride, ComputeBufferType.Structured);
            if(biomeStructures.Count > 0) structGenBuffer = new ComputeBuffer(biomeStructures.Count, structStride, ComputeBufferType.Structured);
            if(biomeEntities.Count > 0) biomeEntityBuffer = new ComputeBuffer(biomeEntities.Count, entityStride, ComputeBufferType.Structured);
            if(biomeSSystems.Count > 0) sSysGenBuffer = new ComputeBuffer(biomeSSystems.Count, sSysStride, ComputeBufferType.Structured);

            if (biomePrefCountBuffer != null) gpuContext.SetBufferData(biomePrefCountBuffer, biomePrefSum);
            if (biomeMatBuffer != null) gpuContext.SetBufferData(biomeMatBuffer, biomeMaterial);
            if (biomeEntityBuffer != null) gpuContext.SetBufferData(biomeEntityBuffer, biomeEntities);
            if (structGenBuffer != null) gpuContext.SetBufferData(structGenBuffer, biomeStructures);
            if (sSysGenBuffer != null) gpuContext.SetBufferData(sSysGenBuffer, biomeSSystems);

            if(biomeMatBuffer != null) Shader.SetGlobalBuffer("_BiomeMaterials", biomeMatBuffer);
            if(structGenBuffer != null) Shader.SetGlobalBuffer("_BiomeStructureData", structGenBuffer);
            if(biomeEntityBuffer != null) Shader.SetGlobalBuffer("_BiomeEntities", biomeEntityBuffer);
            if(sSysGenBuffer != null) Shader.SetGlobalBuffer("_BiomeSystems", sSysGenBuffer);
            Shader.SetGlobalBuffer("_BiomePrefCount", biomePrefCountBuffer);

            var settings = Config.CURRENT.Generation.Biomes.value;
            int ignoreBiome = 1 + surface.Count + seafloor.Count + cave.Count + sky.Count + sea.Count;
            int offset = 1;
            byte[] surfaceTree = BuildBiomeTree(settings.SurfaceBiomes, 6, offset, -offset); offset += surface.Count;
            byte[] seafloorTree = BuildBiomeTree(settings.SeafloorBiomes, 6, offset, -offset); offset += seafloor.Count;
            byte[] caveTree = BuildBiomeTree(settings.CaveBiomes, 4, offset, -offset); offset += cave.Count;
            byte[] skyTree = BuildBiomeTree(settings.SkyBiomes, 4, offset, -offset); offset += sky.Count;
            byte[] seaTree = BuildBiomeTree(settings.SeaBiomes, 4, offset, -offset);

            const int surfaceStride = sizeof(float) * 6 * 2 + sizeof(int);
            const int caveStride = sizeof(float) * 4 * 2 + sizeof(int);
            SurfTreeBuffer = new ComputeBuffer((surfaceTree.Length + seafloorTree.Length) / surfaceStride, surfaceStride, ComputeBufferType.Structured);
            CaveTreeBuffer = new ComputeBuffer((caveTree.Length + skyTree.Length + seaTree.Length) / caveStride, caveStride, ComputeBufferType.Structured);

            gpuContext.SetBufferData(SurfTreeBuffer, surfaceTree.Concat(seafloorTree).ToArray());
            gpuContext.SetBufferData(CaveTreeBuffer, caveTree.Concat(skyTree).Concat(seaTree).ToArray());

            Shader.SetGlobalBuffer("_BiomeSurfTree", SurfTreeBuffer);
            Shader.SetGlobalBuffer("_BiomeCaveTree", CaveTreeBuffer);
            Shader.SetGlobalInteger("_BSurfaceStart", 0);
            Shader.SetGlobalInteger("_BSeafloorStart", surfaceTree.Length / surfaceStride);
            Shader.SetGlobalInteger("_BCaveStart", 0);
            Shader.SetGlobalInteger("_BSkyStart", caveTree.Length / caveStride);
            Shader.SetGlobalInteger("_BSeaStart", (caveTree.Length + skyTree.Length) / caveStride);
            Shader.SetGlobalInteger("_BIgnoreBiome", ignoreBiome - 1);
        }

        private static byte[] BuildBiomeTree(BiomeSelection selection, int dimensions, int offset, int fallbackIndex) {
            if (selection.placement.value.numDimensions != dimensions) {
                throw new System.ArgumentException($"Expected {dimensions} biome dimensions.");
            }

            var regions = BDict.Create(selection.placement.value).FlattenTree();
            int stride = dimensions * sizeof(float) * 2 + sizeof(int);
            var buffer = new byte[checked(regions.Count * stride)];
            for (int index = 0; index < regions.Count; index++) {
                var region = regions[index];
                region.Serialize(selection.varieties, buffer, index * stride, offset, index == 0 ? fallbackIndex : (int?)null);
            }
            return buffer;
        }

        /// <summary>
        /// Releases all buffers used by the BiomeHandle.
        /// Call this method before the program exits to prevent memory leaks.
        /// </summary>
        public void Release()
        {
            SurfTreeBuffer?.Release();
            CaveTreeBuffer?.Release();
            biomePrefCountBuffer?.Release();
            biomeEntityBuffer?.Release();
            biomeMatBuffer?.Release();
            structGenBuffer?.Release();//
            sSysGenBuffer?.Release();
        }
    }

    /// <summary>
    /// Responsible for deserializing all structure generation settings and copying it to the GPU
    /// for use in the terrain generation process. <seealso cref="Config.GenerationSettings.Structures"/>.
    /// </summary>
    public struct StructHandle{
        StructSystem systems;
        ComputeBuffer indexBuffer; //Prefix sum
        ComputeBuffer mapBuffer;
        ComputeBuffer checksBuffer;
        ComputeBuffer settingsBuffer;
        ComputeBuffer matSetsBuffer;
        ComputeBuffer matRefsBuffer;
        ComputeBuffer matCheckSetsBuffer;
        ComputeBuffer matCheckRefsBuffer;
        ComputeBuffer modificationsBuffer;

        // Keep the density flags and layout in sync with StructureChunkGenerator.compute.
        private struct ModificationData {
            public uint densityFlags;
            public uint denCheck;
            public uint denPlacement;
            public int matCheck;
            public int matPlacement;
        }

        /// <summary>
        /// Initializes the <see cref="StructHandle"/>. Deserializes and copies all information contained by
        /// <see cref="Config.GenerationSettings.Structures"/> to the GPU. Information about a structure's in
        /// generation is stored in global GPU buffers <c>_StructureIndexes</c>, <c>_StructureChecks</c>, and  <c>_StructureSettings</c>.
        /// <c>_StructureIndexes</c> stores the prefix offsets into the map, checks, and modification buffers.
        /// </summary>
        public void Initialize()
        {
            GraphicsResourceContext gpuContext = GraphicsGeneration;
            Release();

            Catalogue<MaterialData> matReg = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
            Dictionary<TagRegistry.Tags, int2> CollapsedTagSpan = new Dictionary<TagRegistry.Tags, int2>();
            List<int> matReferences = Enumerable.Range(0, matReg.Count()).ToList();
            List<int> matCheckReferences = new(matReferences);
            Dictionary<TagRegistry.Tags, int2> tagCheckSpans = new();
            foreach(var tagRange in matReg.TagRanges) {
                // Catalogue ranges are sorted by start and can overlap through nested tags.
                int checkStart = matCheckReferences.Count;
                foreach (int2 range in tagRange.Value) {
                    if (range.x >= range.y) continue;
                    if (matCheckReferences.Count > checkStart && range.x <= matCheckReferences[^1]) {
                        matCheckReferences[^1] = math.max(matCheckReferences[^1], range.y);
                    } else {
                        matCheckReferences.Add(range.x);
                        matCheckReferences.Add(range.y);
                    }
                }
                tagCheckSpans[tagRange.Key] = new int2(checkStart, matCheckReferences.Count);

                if (tagRange.Value.Count() <= 1) {
                    CollapsedTagSpan[tagRange.Key] = tagRange.Value.First();
                    continue;
                }
                int start = matReferences.Count();
                foreach(var range in tagRange.Value)
                    matReferences.AddRange(Enumerable.Range(range.x, range.y - range.x));
                int end = matReferences.Count();
                CollapsedTagSpan[tagRange.Key] = new int2(start, end);
            }

            var generation = Config.CURRENT.Generation.Structures.value;
            int gridSize = generation.EffectiveGridSize;
            List<StructureData> StructureDictionary = generation.StructureDictionary.Reg;
            StructureData.Settings[] settings = new StructureData.Settings[StructureDictionary.Count];
            List<int2> matSets = new ();
            List<int2> matCheckSets = new();
            List<StructureData.PointInfo> map = new ();
            List<StructureData.CheckPoint> checks = new ();
            List<ModificationData> modifications = new();
            uint[,] indexPrefixSum = new uint[StructureDictionary.Count + 1, 3];

            for(int i = 0; i < StructureDictionary.Count; i++)
            {
                StructureData data = StructureDictionary[i];
                settings[i] = data.settings.value;
                settings[i].config = (settings[i].config & 0x7u) | ((uint)settings[i].GetMinimumLOD(gridSize) << 8);
                settings[i].options = StructureData.PlacementOptions.None;
                if (data.MapData.Enabled) settings[i].options |= StructureData.PlacementOptions.MapData;
                if (data.Entities.Enabled) settings[i].options |= StructureData.PlacementOptions.Entities;
                if (data.MapMetaData.Enabled) settings[i].options |= StructureData.PlacementOptions.MapMetaData;
                int matSetStart = settings[i].matSetStart = matSets.Count;
                int nameCount = data.Names.value?.Count ?? 0;
                var rules = data.Modifications.Enabled ? data.Modifications.Value : null;
                int ruleCount = rules?.Count ?? 0;

                if ((data.MapData.Enabled || ruleCount > 0) && nameCount > 0) {
                    foreach (string name in data.Names.value) {
                        int2 range;
                        int2 checkRange;
                        if (name?.StartsWith(StructureData.MATERIAL_PREFIX) == true) {
                            string materialName = StructureData.DecodeMaterialEntry(name);
                            if (matReg.Contains(materialName)) {
                                int materialIndex = matReg.RetrieveIndex(materialName);
                                range = checkRange = new int2(materialIndex, materialIndex + 1);
                            } else {
                                range = checkRange = 0;
                            }
                        } else {
                            TagRegistry.Tags tag = StructureData.DecodeTagEntry(name);
                            tagCheckSpans.TryGetValue(tag, out checkRange);
                            if (!CollapsedTagSpan.TryGetValue(tag, out range))
                                range = new int2(0, matReg.Count());
                        }
                        matSets.Add(range);
                        matCheckSets.Add(checkRange);
                    }
                }

                if (data.MapData.Enabled) {
                    uint3 size = settings[i].GridSize;
                    if (data.MapData.Value == null || data.MapData.Value.Count != (long)size.x * size.y * size.z)
                        throw new System.InvalidOperationException($"Structure '{data.name}' map data must match its grid size.");
                    map.AddRange(data.MapData.Value);
                }

                int modificationStart = modifications.Count;
                for (int j = 0; j < ruleCount; j++) {
                    StructureData.Modification rule = rules[j];
                    if (!TryResolveModificationMaterial(rule.matCheck, matSetStart, nameCount, out int matCheck)
                        || !TryResolveModificationMaterial(rule.matPlacement, matSetStart, nameCount, out int matPlacement)) {
                        Debug.LogWarning($"Structure '{data.name}' modification {j} references a missing material or tag.", data);
                        continue;
                    }

                    StructureData.CheckInfo placement = rule.denPlacement.Value;
                    if (rule.denPlacement.Enabled && (placement.MinSolid > placement.MaxSolid
                        || placement.MinLiquid > placement.MaxLiquid || placement.MinSolid + placement.MinLiquid > 255)) {
                        Debug.LogWarning($"Structure '{data.name}' modification {j} has no valid density placement values.", data);
                        continue;
                    }

                    modifications.Add(new ModificationData {
                        densityFlags = (rule.denCheck.Enabled ? 1u : 0u) | (rule.denPlacement.Enabled ? 2u : 0u),
                        denCheck = rule.denCheck.Value.data,
                        denPlacement = placement.data,
                        matCheck = matCheck,
                        matPlacement = matPlacement,
                    });
                }
                if (modifications.Count > modificationStart)
                    settings[i].options |= StructureData.PlacementOptions.Modifications;

                if (data.checks.value != null) checks.AddRange(data.checks.value);
                indexPrefixSum[i + 1, 0] = (uint)map.Count;
                indexPrefixSum[i + 1, 1] = (uint)checks.Count;
                indexPrefixSum[i + 1, 2] = (uint)modifications.Count;
            }

            indexBuffer = new ComputeBuffer(StructureDictionary.Count + 1, sizeof(uint) * 3, ComputeBufferType.Structured);
            mapBuffer = new ComputeBuffer(math.max(1, map.Count), sizeof(uint), ComputeBufferType.Structured);
            checksBuffer = new ComputeBuffer(math.max(1, checks.Count), sizeof(float) * 3 + sizeof(uint), ComputeBufferType.Structured);
            settingsBuffer = new ComputeBuffer(math.max(1, settings.Length), Marshal.SizeOf<StructureData.Settings>(), ComputeBufferType.Structured);
            matSetsBuffer = new ComputeBuffer(math.max(1, matSets.Count), sizeof(int) * 2, ComputeBufferType.Structured);
            matRefsBuffer = new ComputeBuffer(math.max(1, matReferences.Count), sizeof(uint), ComputeBufferType.Structured);
            matCheckSetsBuffer = new ComputeBuffer(math.max(1, matCheckSets.Count), sizeof(int) * 2, ComputeBufferType.Structured);
            matCheckRefsBuffer = new ComputeBuffer(math.max(1, matCheckReferences.Count), sizeof(int), ComputeBufferType.Structured);
            modificationsBuffer = new ComputeBuffer(math.max(1, modifications.Count), Marshal.SizeOf<ModificationData>(), ComputeBufferType.Structured);

            gpuContext.SetBufferData(indexBuffer, indexPrefixSum);
            if (map.Count > 0) gpuContext.SetBufferData(mapBuffer, map);
            if (checks.Count > 0) gpuContext.SetBufferData(checksBuffer, checks);
            if (settings.Length > 0) gpuContext.SetBufferData(settingsBuffer, settings);
            if (matSets.Count > 0) gpuContext.SetBufferData(matSetsBuffer, matSets);
            if (matReferences.Count > 0) gpuContext.SetBufferData(matRefsBuffer, matReferences);
            if (matCheckSets.Count > 0) gpuContext.SetBufferData(matCheckSetsBuffer, matCheckSets);
            if (matCheckReferences.Count > 0) gpuContext.SetBufferData(matCheckRefsBuffer, matCheckReferences);
            if (modifications.Count > 0) gpuContext.SetBufferData(modificationsBuffer, modifications);


            Shader.SetGlobalBuffer("_StructureIndexes", indexBuffer);
            Shader.SetGlobalBuffer("_StructureMap", mapBuffer);
            Shader.SetGlobalBuffer("_StructureChecks", checksBuffer);
            Shader.SetGlobalBuffer("_StructureSettings", settingsBuffer);
            Shader.SetGlobalBuffer("_StructureMatSets", matSetsBuffer);
            Shader.SetGlobalBuffer("_StructureMatRefs", matRefsBuffer);
            Shader.SetGlobalBuffer("_StructureMatCheckSets", matCheckSetsBuffer);
            Shader.SetGlobalBuffer("_StructureMatCheckRefs", matCheckRefsBuffer);
            Shader.SetGlobalBuffer("_StructureModifications", modificationsBuffer);

            systems = new StructSystem();
            systems.Initialize();

            bool TryResolveModificationMaterial(Optional<int> option, int start, int count, out int index) {
                index = -1;
                if (!option.Enabled) return true;
                if ((uint)option.Value >= (uint)count) return false;
                index = start + option.Value;
                int2 range = matCheckSets[index];
                return range.x < range.y;
            }
        }


        /// <summary>
        /// Releases all buffers used by the StructHandle.
        /// Call this method before the program exits to prevent memory leaks.
        /// </summary>
        public void Release()
        {
            indexBuffer?.Release();
            mapBuffer?.Release();
            checksBuffer?.Release();
            settingsBuffer?.Release();
            matSetsBuffer?.Release();
            matRefsBuffer?.Release();
            matCheckSetsBuffer?.Release();
            matCheckRefsBuffer?.Release();
            modificationsBuffer?.Release();
            systems.Release();
        }
    }

    /// <summary>
    /// Responsible for deserializing all entity generation settings and copying it to the GPU
    /// for use in the terrain generation process. Note that <b>only information
    /// relevant to each entity's placement is copied</b>.
    /// <seealso cref="Config.GenerationSettings.Entities"/>.
    /// </summary>
    public struct EntityHandle{
        private ComputeBuffer entityInfoBuffer;
        private ComputeBuffer entityProfileBuffer; //used by gpu placement
        /// <exclude />
        public NativeArray<ProfileE> entityProfileArray; //used by jobs

        /// <summary>
        /// Initializes the <see cref="EntityHandle"/>. Deserializes and copies all information contained by
        /// <see cref="Config.GenerationSettings.Entities"/> relavent to an entity's placement to the GPU.
        /// This includes information on each entity's size, and <see cref="ProfileE" />.
        /// Information is stored in global GPU buffers <c>_EntityInfo</c> and <c>_EntityProfile</c>.
        /// </summary>
        public void Initialize()
        {
            GraphicsResourceContext gpuContext = GraphicsGeneration;
            Release();

            List<Authoring> EntityDictionary = Config.CURRENT.Generation.Entities.Reg;
            int numEntities = EntityDictionary.Count;
            EntitySetting.ProfileInfo[] entityInfo = new EntitySetting.ProfileInfo[numEntities];
            List<ProfileE> entityProfile = new List<ProfileE>();

            for(int i = 0; i < numEntities; i++)
            {
                ref EntitySetting.ProfileInfo info = ref EntityDictionary[i].Setting.profile;
                info.profileStart = (uint)entityProfile.Count;
                entityInfo[i] = info;
                entityProfile.AddRange(EntityDictionary[i].Profile.value);
            }

            entityInfoBuffer = new ComputeBuffer(numEntities, sizeof(uint) * 4, ComputeBufferType.Structured);
            entityProfileBuffer = new ComputeBuffer(entityProfile.Count, sizeof(uint) * 2, ComputeBufferType.Structured);
            entityProfileArray = new NativeArray<ProfileE>(entityProfile.ToArray(), Allocator.Persistent);

            gpuContext.SetBufferData(entityInfoBuffer, entityInfo);
            gpuContext.SetBufferData(entityProfileBuffer, entityProfile.ToArray());

            Shader.SetGlobalBuffer("_EntityInfo", entityInfoBuffer);
            Shader.SetGlobalBuffer("_EntityProfile", entityProfileBuffer);
        }

        /// <summary>
        /// Releases all buffers used by the EntityHandle.
        /// Call this method before the program exits to prevent memory leaks.s
        /// </summary>
        public void Release(){
            entityInfoBuffer?.Release();
            entityProfileBuffer?.Release();

            //Release Static Entity Data
            if(entityProfileArray.IsCreated) entityProfileArray.Dispose();
        }
    }
}}
