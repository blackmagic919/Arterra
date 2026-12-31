using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Arterra.Data.Entity;
using Arterra.Data.Entity.Behavior;
using Arterra.Engine.Terrain;
using Unity.Mathematics;
using UnityEngine;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Utils {
    public static class StartupPlacer {
        [Serializable]
        public sealed class Settings : ICloneable{
            public int SearchRadius = 2000;
            public int RegionCount = 16;
            public int RegionSize = 24;
            public int LocalRadius = 6;
            public string SolidMaterial = "Stone";
            public string LiquidMaterial = "Water";
            public string GasMaterial = "Air";

            public object Clone() {
                return new Settings {
                    SearchRadius = SearchRadius,
                    RegionCount = RegionCount,
                    RegionSize = RegionSize,
                    LocalRadius = LocalRadius,
                    SolidMaterial = SolidMaterial,
                    LiquidMaterial = LiquidMaterial,
                    GasMaterial = GasMaterial,
                };
            }
        }

        [Serializable]
        public struct SpawnCoordinate {
            public int X;
            public int Y;
            public int Z;

            public SpawnCoordinate(int3 position) {
                X = position.x;
                Y = position.y;
                Z = position.z;
            }

            public readonly int3 ToGrid() => new(X, Y, Z);
        }

        // The profile starts one sample below the player's feet, on the support layer.
        private static readonly int3 ProfileOriginOffset = new(0, -1, 0);

        private static readonly ComputeShader SurfaceFinder =
            Resources.Load<ComputeShader>("Compute/StartupPlacement/SurfaceFinder");
        private static readonly ComputeShader WeightedPlacement =
            Resources.Load<ComputeShader>("Compute/StartupPlacement/WeightedPlacement");
        private static CancellationTokenSource lifetime;
        private static TaskCompletionSource<bool> chunkStreamingReady;
        private static Task<int3> initialSearch;
        private static Settings settings;
        private static int playerIndex;
        private static readonly HashSet<ChunkGenerationDriver> stagingDrivers = new();

        internal static CancellationToken Token => lifetime?.Token ?? new CancellationToken(true);

        public static void Initialize() {
            lifetime = new CancellationTokenSource();
            chunkStreamingReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            initialSearch = null;
            settings = Config.CURRENT.System.StartupPlacement.value ?? new Settings();
            playerIndex = Config.CURRENT.Generation.Entities.RetrieveIndex("Player");

            var context = GraphicsGeneration;
            var surface = Config.CURRENT.Generation.Surface.value;
            context.SetInt(SurfaceFinder, "continentalSampler", surface.ContinentalIndex);
            context.SetInt(SurfaceFinder, "majorWarpSampler", surface.MajorWarpIndex);
            context.SetInt(SurfaceFinder, "minorWarpSampler", surface.MinorWarpIndex);
            context.SetInt(SurfaceFinder, "erosionSampler", surface.ErosionIndex);
            context.SetInt(SurfaceFinder, "skipInc", 1);
            context.SetFloats(SurfaceFinder, "sOffset", 0, 0, 0);
            context.SetFloat(SurfaceFinder, "maxTerrainHeight", surface.MaxTerrainHeight);
            context.SetFloat(SurfaceFinder, "heightOffset", surface.terrainOffset);
            context.SetBuffer(SurfaceFinder, 0, "Result", context.Work.Scratch);
            context.SetInt(SurfaceFinder, "bSTART", 0);
        }

        internal static void NotifyChunkStreamingReady() => chunkStreamingReady?.TrySetResult(true);

        public static void Release() {
            lifetime?.Cancel();
            chunkStreamingReady?.TrySetCanceled();
            foreach (var driver in stagingDrivers) driver.Release();
            stagingDrivers.Clear();
            lifetime?.Dispose();
            lifetime = null;
            chunkStreamingReady = null;
            initialSearch = null;
        }

        internal static async Task<int3> GetAnchorAsync() {
            Token.ThrowIfCancellationRequested();
            if (Config.CURRENT.WorldSpawn is SpawnCoordinate saved) return saved.ToGrid();

            Task<int3> search = initialSearch ??= FindInitialAnchorAsync(Token);
            try {
                return await search;
            } catch {
                if (ReferenceEquals(initialSearch, search)) initialSearch = null;
                throw;
            }
        }

        private static async Task<int3> FindInitialAnchorAsync(CancellationToken token) {
            int regionSize = math.clamp(settings.RegionSize, 1, 128);
            int radius = math.clamp(settings.SearchRadius, 0, 1_000_000);
            int regionCount = radius == 0 ? 1 : math.max(settings.RegionCount, 1);
            uint seed = unchecked((uint)Config.CURRENT.Seed) ^ 0xA26E4D21u;
            var random = Unity.Mathematics.Random.CreateFromIndex(seed == uint.MaxValue ? 0u : seed);
            int3 bounds = PlayerBounds();
            int paddedSize = regionSize + math.cmax(bounds) - 1;
            int3 fallback = default;
            int3? winner = null;
            long bestDistance = long.MaxValue;

            for (int i = 0; i < regionCount; i++) {
                token.ThrowIfCancellationRequested();
                int2 location = i == 0 ? int2.zero : random.NextInt2(-radius, radius + 1);
                int3 center = new(location.x, await FindSurfaceAsync(location, token), location.y);
                token.ThrowIfCancellationRequested();
                if (i == 0) fallback = center;
                int3 origin = center - regionSize / 2 + ProfileOriginOffset;

                var pipeline = MapGenerationPipeline.Build(origin, mapChunkSize: paddedSize);
                try {
                    await pipeline.Start();
                    token.ThrowIfCancellationRequested();
                    int3? offset = await FindInGeneratedMapAsync(pipeline, regionSize, token);
                    token.ThrowIfCancellationRequested();
                    if (!offset.HasValue) continue;

                    int3 candidate = origin + offset.Value - ProfileOriginOffset;
                    if (i == 0) return candidate;
                    long distance = (long)candidate.x * candidate.x + (long)candidate.z * candidate.z;
                    if (distance >= bestDistance) continue;
                    bestDistance = distance;
                    winner = candidate;
                } finally {
                    pipeline.Release();
                }
            }
            return winner ?? fallback;
        }

        private static async Task<int> FindSurfaceAsync(int2 location, CancellationToken token) {
            var context = GraphicsGeneration;
            context.SetFloats(SurfaceFinder, "startPosXZ", location.x, location.y);
            context.Dispatch(SurfaceFinder, 0, 1, 1, 1);
            uint[] result = await ReadResultAsync(1, token);
            float height = math.asfloat(result[0]);
            return math.isfinite(height) ? (int)math.round(height) : 0;
        }

        private static async Task<int3?> FindInGeneratedMapAsync(MapGenerationPipeline pipeline, int regionSize, CancellationToken token) {
            var context = GraphicsGeneration;
            pipeline.GetMap(out ComputeBuffer map, out int mapStart);
            context.SetBufferData(context.Work.Transfer, new[] { uint.MaxValue, uint.MaxValue }, 0, 0, 2);
            context.Work.CopyBuffer(context.Work.Transfer, context.Work.Scratch, count: 2);
            context.SetInt(WeightedPlacement, "MapStart", mapStart);
            context.SetInt(WeightedPlacement, "numPointsPerAxis", pipeline.SampleSize);
            context.SetInt(WeightedPlacement, "RegionSize", regionSize);
            context.SetInt(WeightedPlacement, "ProfileEntity", playerIndex);

            foreach (string name in new[] { "WeightedPlace", "FindSmallest" }) {
                int kernel = WeightedPlacement.FindKernel(name);
                context.SetBuffer(WeightedPlacement, kernel, "Map", map);
                context.SetBuffer(WeightedPlacement, kernel, "Result", context.Work.Scratch);
                WeightedPlacement.GetKernelThreadGroupSizes(kernel, out uint x, out uint y, out uint z);
                context.Dispatch(WeightedPlacement, kernel, Groups(x), Groups(y), Groups(z));
            }
            uint[] result = await ReadResultAsync(2, token);
            if (result[1] == uint.MaxValue) return null;
            int index = (int)result[1];
            return ProfileOffset(index, new int3(regionSize));

            int Groups(uint threads) => (regionSize + (int)threads - 1) / (int)threads;
        }

        private static async Task<uint[]> ReadResultAsync(int count, CancellationToken token) {
            var completion = new TaskCompletionSource<uint[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellation = token.Register(() => completion.TrySetCanceled());
            var context = GraphicsGeneration;
            context.RequestAsyncReadback(context.Work.Scratch, count * sizeof(uint), 0, request => {
                if (request.hasError) {
                    completion.TrySetException(new InvalidOperationException("Could not read spawn search results."));
                    return;
                }
                completion.TrySetResult(request.GetData<uint>().ToArray());
            });
            return await completion.Task;
        }

        internal static Task ResolveAsync(int3 anchor, BehaviorEntity.Animal player, Func<bool> playerIsCurrent,
            CancellationToken token, Action placed = null) =>
            ResolvePositionAsync(anchor, () => player.active && playerIsCurrent(), token, position => {
                player.origin = position;
                player.velocity = float3.zero;
                player.controller?.Update();
                placed?.Invoke();
                return Task.CompletedTask;
            });

        internal static async Task ResolvePositionAsync(int3 anchor, Func<bool> isCurrent,
            CancellationToken token, Func<int3, Task> place) {
            token.ThrowIfCancellationRequested();
            await chunkStreamingReady.Task;
            CheckCurrent();
            var config = Config.CURRENT;
            var profile = config.Generation.Entities.Reg[playerIndex].Profile.value;
            int3 bounds = PlayerBounds();
            int radius = math.clamp(settings.LocalRadius, 0, 16);
            int3 profileOrigin = anchor + ProfileOriginOffset;
            int3 profileEnd = profileOrigin + bounds - 1;
            int3 minimum = CPUMapManager.GSToCS(profileOrigin - radius);
            int3 maximum = CPUMapManager.GSToCS(profileEnd + radius);
            var leases = new ChunkGenerationDriver(math.cmax(maximum - minimum) + 1, SpawnChunkSource.Instance);
            stagingDrivers.Add(leases);
            try {
                await LoadAsync(profileOrigin, profileEnd);
                CheckCurrent();
                if (await PlaceAsync(searchNearby: false)) return;
                await LoadAsync(profileOrigin - radius, profileEnd + radius);
                CheckCurrent();
                await PlaceAsync(searchNearby: true);
            } finally {
                if (stagingDrivers.Remove(leases)) leases.Release();
            }

            async Task<bool> PlaceAsync(bool searchNearby) {
                var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var cancellation = token.Register(() => completed.TrySetCanceled());
                EntityManager.AddHandlerEvent(async () => {
                    try {
                        CheckCurrent();
                        int3 position = anchor;
                        if (!FitsProfile(anchor, bounds, profile)) {
                            if (!searchNearby) {
                                completed.TrySetResult(false);
                                return;
                            }
                            position = FindNearby(anchor, radius, bounds, profile) ?? anchor;
                            if (math.all(position == anchor)) Stamp(anchor, bounds, profile);
                        }

                        if (!config.WorldSpawn.HasValue) {
                            config.WorldSpawn = new SpawnCoordinate(position);
                            try { World.SaveOptionsSync(); }
                            catch {
                                config.WorldSpawn = null;
                                throw;
                            }
                        }
                        await place(position);
                        completed.TrySetResult(true);
                    } catch (Exception exception) {
                        completed.TrySetException(exception);
                    }
                });
                return await completed.Task;
            }

            Task LoadAsync(int3 first, int3 last) {
                int3 low = CPUMapManager.GSToCS(first);
                int3 high = CPUMapManager.GSToCS(last);
                var loads = new List<Task>();
                for (int x = low.x; x <= high.x; x++)
                for (int y = low.y; y <= high.y; y++)
                for (int z = low.z; z <= high.z; z++)
                    loads.Add(leases.Allocate(SpawnChunkSource.Instance, new int3(x, y, z)).Ready);
                return Task.WhenAll(loads);
            }

            void CheckCurrent() {
                token.ThrowIfCancellationRequested();
                if (!isCurrent()) throw new OperationCanceledException();
            }
        }

        // These subscriptions pin authoritative data without granting local visibility.
        private sealed class SpawnChunkSource : LocalChunkSource, IChunkConsumer {
            internal static readonly SpawnChunkSource Instance = new();
            public void ReflectChunk() { }
            public override void EnterEntity(Entity entity) { }
            public override void LeaveEntity(Guid entityId) { }
            public override void ReflectChunk(int3 CCoord, IReadOnlyDictionary<uint, MapData> changes) { }
        }

        private static int3 PlayerBounds() {
            var player = Config.CURRENT.Generation.Entities.Reg[playerIndex];
            int3 bounds = (int3)player.Setting.profile.bounds;
            if (math.any(bounds <= 0) || (long)bounds.x * bounds.y * bounds.z != player.Profile.value.Count)
                throw new InvalidOperationException("The player spawn profile has invalid dimensions.");
            return bounds;
        }

        private static int3 ProfileOffset(int index, int3 size) =>
            new(index / (size.y * size.z), index / size.z % size.y, index % size.z);

        private static bool FitsProfile(int3 position, int3 bounds, IReadOnlyList<ProfileE> profile) {
            bool needsAny = false;
            bool matchedAny = false;
            for (int i = 0; i < profile.Count; i++) {
                ProfileE check = profile[i];
                if (!check.AndFlag && !check.OrFlag) continue;
                var sample = CPUMapManager.SampleMap(position + ProfileOriginOffset + ProfileOffset(i, bounds));
                bool matched = !sample.IsNull && check.bounds.Contains(sample);
                if (check.AndFlag && !matched) return false;
                if (check.OrFlag) {
                    needsAny = true;
                    matchedAny |= matched;
                }
            }
            return !needsAny || matchedAny;
        }

        private static int3? FindNearby(int3 anchor, int radius, int3 bounds, IReadOnlyList<ProfileE> profile) {
            int3? best = null;
            int bestDistance = int.MaxValue;
            for (int x = -radius; x <= radius; x++)
            for (int y = -radius; y <= radius; y++)
            for (int z = -radius; z <= radius; z++) {
                int distance = x * x + y * y + z * z;
                if (distance >= bestDistance) continue;
                int3 position = anchor + new int3(x, y, z);
                if (!FitsProfile(position, bounds, profile)) continue;
                best = position;
                bestDistance = distance;
            }
            return best;
        }

        private static void Stamp(int3 position, int3 bounds, IReadOnlyList<ProfileE> profile) {
            var edits = new List<(int3 coordinate, MapData sample)>();
            bool needsAny = false;
            bool matchedAny = false;
            (int3 coordinate, MapData sample)? support = null;

            for (int i = 0; i < profile.Count; i++) {
                ProfileE check = profile[i];
                if (!check.AndFlag && !check.OrFlag) continue;
                int3 coordinate = position + ProfileOriginOffset + ProfileOffset(i, bounds);
                MapData sample = CPUMapManager.SampleMap(coordinate);
                if (sample.IsNull) throw new InvalidOperationException("Spawn sample is unavailable after chunk load.");

                if (check.AndFlag && !check.bounds.Contains(sample)) {
                    if (!TryCreateStampSample(check, out sample))
                        throw new InvalidOperationException("A required player profile entry has no valid stamp densities.");
                    edits.Add((coordinate, sample));
                }
                if (!check.OrFlag) continue;
                needsAny = true;
                if (check.bounds.Contains(sample)) matchedAny = true;
                else if (!support.HasValue && TryCreateStampSample(check, out var candidate))
                    support = (coordinate, candidate);
            }

            if (needsAny && !matchedAny) {
                if (!support.HasValue)
                    throw new InvalidOperationException("The player profile has no valid support stamp densities.");
                edits.Add(support.Value);
            }
            foreach (var edit in edits) {
                if (!CPUMapManager.SetMap(edit.sample, edit.coordinate))
                    throw new InvalidOperationException("Could not write the spawn stamp to the world map.");
            }
            if (!FitsProfile(position, bounds, profile))
                throw new InvalidOperationException("The spawn stamp did not satisfy the player profile.");
        }

        private static bool TryCreateStampSample(ProfileE check, out MapData sample) {
            sample = default;
            var range = check.bounds;
            int iso = (int)CPUMapManager.IsoValue;
            int solidMin = (int)range.MinSolid;
            int solidMax = (int)range.MaxSolid;
            int liquidMin = (int)range.MinLiquid;
            int liquidMax = (int)range.MaxLiquid;

            bool solidSupport = solidMin >= iso || (check.OrFlag && solidMin > 0 && solidMax >= iso
                && iso + liquidMin <= MapData.MaxDensity);
            if (solidSupport) solidMin = math.max(solidMin, iso);
            else solidMax = math.min(solidMax, iso - 1);
            if (liquidMin < iso) liquidMax = math.min(liquidMax, iso - 1);

            solidMax = math.min(solidMax, MapData.MaxDensity - liquidMin);
            if (solidMin > solidMax || liquidMin > liquidMax) return false;

            int solid = (solidMin + solidMax) / 2;
            int liquid = (liquidMin + math.min(liquidMax, MapData.MaxDensity - solid)) / 2;
            string material = solid >= iso ? settings.SolidMaterial
                : liquid >= iso ? settings.LiquidMaterial : settings.GasMaterial;
            var materials = Config.CURRENT.Generation.Materials.value.MaterialDictionary;
            sample = new MapData { density = solid + liquid, viscosity = solid, material = materials.RetrieveIndex(material) };
            return true;
        }
    }
}
