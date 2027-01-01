using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using Arterra.Utils;
using System.Linq;
using Newtonsoft.Json;
using System;
using UnityEngine;
using System.Threading.Tasks;
using Arterra.Configuration;
using Arterra.Data.Entity;
using Arterra.Engine.Terrain;

/*
Chunk File Layout:
Header: [Material Size][Entity Offset]
//Material List 
+Material Offset:
//Chunk Data
//Lists and headers are zipped, offsets are not zipped
*/

namespace Arterra.Core.Storage {

    /// <summary> Manages the access, loading and storage of world-specific data from an external file system location
    /// to in-game memory. Concurrently, it also defines the structure of the data that is stored in terms of both
    /// format, encoding, and file-structure within the file system.
    /// </summary>
    public static partial class Chunk {

        private static int maxChunkSize;
        private static ChunkFinder chunkFinder;

        /// <summary> Initializes the Chunk Storage Manager. This should be called once at the start of the game.
        /// Sets up information relavent to file formatting, and the <see cref="ChunkFinder"/>. </summary>
        public static void Initialize() {
            maxChunkSize = Config.CURRENT.Quality.Terrain.value.mapChunkSize;
            chunkFinder = new ChunkFinder();
            chunkFinder.TrackRegions();
        }

        /// <summary> Initializes the Chunk Storage Manager for minimal chunk I/O operations without complex
        /// lookup structures. </summary>
        public static void MinimalInitialze() {
            maxChunkSize = Config.CURRENT.Quality.Terrain.value.mapChunkSize;
            chunkFinder = new ChunkFinder();
        }

        /// <summary>Saves a list of entities associated with a chunk to the file system at the appropriate location.
        /// Entities associated with a chunk are saved in a compressed json format to the correct location for
        /// the chunk within the world's file system. See <see cref="ChunkFinder.entityPath"/> for more information </summary>
        /// <remarks>The function saves the chunk data with background task to avoid blocking the main thread. </remarks>
        /// <param name="entities">A list containing all <see cref="Entity">Entities</see> associated with the chunk(typically within its bounds). </param>
        /// <param name="CCoord">The coordinate in chunk space of the Chunk associated with the entities. 
        /// This information used to identify the location to store the resulting file(s). </param>
        public static Task SaveEntitiesToJsonAsync(List<Entity> entities, int3 CCoord) => Task.Run(async () => {
            Directory.CreateDirectory(chunkFinder.GetEntityRegionPath(CCoord));
            string fileAdd;
            while (!chunkFinder.TryGetEntityChunk(CCoord, out fileAdd, AcquireLock: true))
                await Task.Delay(1).ConfigureAwait(false);
            try { SaveEntityToJson(fileAdd, entities); }
            finally { chunkFinder.ReleaseEntityChunk(CCoord, File.Exists(fileAdd)); }
        });

        /// <summary>Saves offloaded CPU data. The caller retains ownership until this task completes.</summary>
        public static Task SaveChunkToBinAsync(CPUMapManager.ChunkMapInfo chunk, int3 CCoord) => Task.Run(async () => {
            Directory.CreateDirectory(chunkFinder.GetMapRegionPath(CCoord));
            string fileAdd;
            while (!chunkFinder.TryGetMapChunk(CCoord, out fileAdd, AcquireLock: true))
                await Task.Delay(1).ConfigureAwait(false);
            try { SaveChunkToBin(fileAdd, chunk); }
            finally { chunkFinder.TryAddMap(CCoord); }
        });

        private static void SaveChunkToBin(string fileAdd, CPUMapManager.ChunkMapInfo chunk) {
            using FileStream fs = File.Create(fileAdd);
            ChunkMapCodec.Write(fs, chunk, includeResolutions: true, includeMetadata: true);
        }

        private static void SaveEntityToJson(string fileAdd, List<Entity> entities) {
            using MemoryStream headerStream = ChunkMapCodec.WriteHeader(SerializeEntities(entities));
            headerStream.Position = 0;
            string temporaryPath = fileAdd + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                using (FileStream fs = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write)) {
                    headerStream.CopyTo(fs);
                }
                if (File.Exists(fileAdd)) File.Replace(temporaryPath, fileAdd, null);
                else File.Move(temporaryPath, fileAdd);
            } finally {
                File.Delete(temporaryPath);
            }
        }

        /// <summary> Reads a virtual(<see cref="TerrainChunk.VisualChunk"/>) chunk's map information from the file system
        /// and returns it as a linear encoded map. Involves reading multiple files associated with different chunks
        /// with the appropriate resolution and merging them into a single map for the chunk(which spans the collective region).
        /// If a chunk is not found, the map is skipped and a bit is set to indicate that the map information is not dirty and 
        /// should be replaced by any default information. </summary>
        /// <param name="CCoord">The coordinate of the origin of the chunk in chunk space. Used to determine locations
        /// of files containing overlapping chunks in the file system</param>
        /// <param name="depth">The <see cref="TerrainChunk.depth"/> of the visual chunk. Used to determine the size of the chunk, 
        /// and equivalently how many chunks and which resolution levels to sample. A depth of 0 corresponds to a real chunk. </param>
        /// <returns>The linearly encoded map information associated with the chunk. </returns>
        public static MapData[] ReadVisualChunkMap(int3 CCoord, int depth) {
            int numPoints = maxChunkSize * maxChunkSize * maxChunkSize;
            MapData[] map = new MapData[numPoints]; //automatically zeored(not dirty)
            int clampedDepth = math.min(depth, (int)math.log2(maxChunkSize));
            int chunkSkip = math.max(maxChunkSize >> depth, 1);
            int3 dSC = new(); int3 dCC;
            for (dSC.x = 0; dSC.x < maxChunkSize; dSC.x += chunkSkip) {
                for (dSC.y = 0; dSC.y < maxChunkSize; dSC.y += chunkSkip) {
                    for (dSC.z = 0; dSC.z < maxChunkSize; dSC.z += chunkSkip) {
                        dCC = (dSC << depth) / maxChunkSize;
                        int3 sCC = CCoord + dCC;
                        if (!chunkFinder.TryGetMapChunk(sCC, out string chunkAdd)) continue;
                        MapData[] chunkMap = ReadChunkBin(chunkAdd, clampedDepth, out _);
                        CopyTo(map, chunkMap, dSC, clampedDepth);
                        chunkFinder.TryAddMap(sCC);
                    }
                }
            }
            return map;

            static void CopyTo(MapData[] map, MapData[] chunkMap, int3 oWC, int depth) {
                int3 rSC = new();
                int chunkSize = maxChunkSize >> depth;
                for (rSC.x = 0; rSC.x < chunkSize; rSC.x++) {
                    for (rSC.y = 0; rSC.y < chunkSize; rSC.y++) {
                        for (rSC.z = 0; rSC.z < chunkSize; rSC.z++) {
                            int wIndex = CustomUtility.indexFromCoord(oWC + rSC, maxChunkSize);
                            int rIndex = CustomUtility.indexFromCoord(rSC, chunkSize);
                            map[wIndex] = chunkMap[rIndex];
                        }
                    }
                }
            }
        }

        /// <summary> Reads all information(entity and map) associated with a <see cref="TerrainChunk.RealChunk"> Real Chunk</see> from the file system 
        /// and returns it as a <see cref="ReadbackInfo"/>. This includes the map information and the entities associated with the chunk.
        /// This functionality is not available for visual chunks as entities for visual chunks is not supported. </summary>
        /// <param name="CCoord">The coordinate in chunk space of the real chunk to be read. Used to locate the
        /// chunk's information in the file system.</param>
        /// <returns>The aggregate information associated with the chunk as a <see cref="ReadbackInfo"/>. </returns>
        public static ReadbackInfo ReadChunkInfo(int3 CCoord) {
            var data = new ReadbackInfo {
                map = ReadChunkMap(CCoord),
                entity = ReadChunkEntities(CCoord)
            };
            return data;
        }

        public static ReadbackInfo.MapInfo ReadChunkMap(int3 CCoord) {
            if (!chunkFinder.TryGetMapChunk(CCoord, out string address, waitForAccess: true)) return default;
            try {
                var map = ReadChunkBin(address, 0, out ChunkHeader header);
                if (map == null) throw new IOException($"Could not read saved chunk {CCoord}.");
                return new ReadbackInfo.MapInfo { map = map, mapMeta = header.MapEntryMetaData };
            } finally { chunkFinder.TryAddMap(CCoord); }
        }

        public static ReadbackInfo.EntityInfo ReadChunkEntities(int3 CCoord) {
            if (!chunkFinder.TryGetEntityChunk(CCoord, out string address, waitForAccess: true)) return default;
            try {
                return new ReadbackInfo.EntityInfo { entities = ReadEntityJson(address) };
            } catch (Exception e) {
                throw new IOException($"Could not read saved entities for {CCoord} from '{address}'.", e);
            } finally { chunkFinder.ReleaseEntityChunk(CCoord); }
        }

        /// <summary>Reads the map data of a chunk at the given address with a certain depth. </summary>
        /// <param name="fileAdd">The address of the chunk</param>
        /// <param name="depth">The detail level of the chunk to read</param>
        /// <param name="header">The Chunk Header of the read chunk</param>
        /// <returns>An array of the map data at the given level within the chunk, or null if not found.</returns>
        public static MapData[] ReadChunkBin(string fileAdd, int depth, out ChunkHeader header) {
            try {
                MapData[] map = null;
                //Caller has to copy for persistence
                using (FileStream fs = File.Open(fileAdd, FileMode.Open, FileAccess.Read)) {
                    map = ChunkMapCodec.Read(fs, maxChunkSize, depth, out header);
                }
                return map;
            } catch (Exception e) {
                Debug.Log($"Failed on Reading Chunk Data for Chunk: {fileAdd} with exception {e}");
                header = default;
                return null;
            }
        }


        /// <summary>
        /// Reads the entity information associated with a chunk file at the specified address.
        /// Loads and deserializes the entity information by recoupling it to the current 
        /// game instance.
        /// </summary>
        /// <param name="fileAdd">The path of the entity file in the file system to be read.  Caller should ensure a 
        /// properly formatted entity file exists at this location. </param>
        /// <returns>The list of saved entities, or null for a zero-byte file from an interrupted save.</returns>
        public static List<Entity> ReadEntityJson(string fileAdd) {
            using FileStream fs = File.Open(fileAdd, FileMode.Open, FileAccess.Read);
            if (fs.Length == 0) {
                Debug.LogWarning($"Entity save '{fileAdd}' is empty. The chunk will use generated entities.");
                return null;
            }

            ChunkMapCodec.ReadHeader(fs, out List<Registerable<Entity>> serializedEntities);
            return DeserializeEntities(serializedEntities);
        }

        /// <summary> If the world has a saved map chunk, finds any saved map chunk and returns
        /// the coordinate of the chunk. Otherwise returns false. </summary>
        /// <param name="CCoord">The coordinate of a saved map chunk</param>
        /// <returns>Whether or not a map chunk is saved for this world. </returns>
        public static bool TryFindSavedMapChunk(out int3 CCoord) {
            CCoord = 0;
            if (!Directory.Exists(ChunkFinder.chunkPath)) return false;
            string[] regions = Directory.GetDirectories(ChunkFinder.chunkPath);
            Dictionary<int3, bool> foundChunks = new();

            foreach (string region in regions) {
                ChunkFinder.PopulateChunkDict(ref foundChunks, region);
                if (foundChunks.Count > 0) {
                    CCoord = foundChunks.First().Key;
                    return true;
                }
                ;
            }
            return false;
        }

        /// <summary> If the world has a saved entity chunk, finds any saved entity chunk and returns
        /// the coordinate of the chunk. Otherwise returns false. </summary>
        /// <param name="CCoord">The coordinate of a saved entity chunk</param>
        /// <returns>Whether or not a entity chunk is saved for this world. </returns>
        public static bool TryFindSavedEntityChunk(out int3 CCoord) {
            CCoord = 0;
            if (!Directory.Exists(ChunkFinder.chunkPath)) return false;
            string[] regions = Directory.GetDirectories(ChunkFinder.entityPath);
            Dictionary<int3, bool> foundChunks = new();

            foreach (string region in regions) {
                ChunkFinder.PopulateChunkDict(ref foundChunks, region);
                if (foundChunks.Count > 0) {
                    CCoord = foundChunks.First().Key;
                    return true;
                }
                ;
            }
            return false;
        }

        static List<Registerable<Entity>> SerializeEntities(List<Entity> entities) {
            List<Registerable<Entity>> eSerial = new List<Registerable<Entity>>();
            foreach (Entity entity in entities) { eSerial.Add(new Registerable<Entity>(entity)); }
            return eSerial;
        }
        static List<Entity> DeserializeEntities(List<Registerable<Entity>> eSerial) {
            List<Entity> entities = new List<Entity>();
            foreach (Registerable<Entity> sEntity in eSerial) { entities.Add(sEntity.Value); }
            return entities;
        }

        /// <summary> A struct representing the header of a chunk's map information file. 
        /// Map information is stored in a multi-resolution compressed binary format. This format is divided in the following way:
        /// - 4Byte-Int(Uncompressed): The exact size of the compressed header in bytes 
        /// - Header(Compressed): The current object 
        /// - Map Data(Compressed): The map data of the chunk, compressed seperately by resolution and stored sequentially starting with the lowest resolution.
        /// The header contains the following two types of information: RegisterNames and ResolutionOffsets </summary>
        public struct ChunkHeader {
            /// <summary>A list of the names of all unique materials used in the chunk. This is used to 
            /// decouple the chunk's materials from the current game-version, allowing the same material to be reloaded
            /// even if the exact index of the material changes.</summary>
            public List<string> RegisterNames;
            /// <summary> A list of offsets in bytes from the end of the compressed header to the start
            /// of each resolution's compressed map data. This can be used to selectively jump to a specific resolution's
            /// map information and only decompress/process it if other resolutions are not needed. </summary>
            public List<int> ResolutionOffsets;
            /// <summary> The map-entry specific meta data and the index identifying its location 
            /// flattened out in the same format it will be represented when stored. </summary>
            public KeyValuePair<uint, object>[] MapEntryMetaData;
        }


        /*
        Checking whether a file exists through the file system(i.e. File.Exists)
        can be very slow because of exception handling, multi-path links, etc.
        so we enumerate all files in our viewable region and cache it so we can
        check whether it exists faster.

        This is also why the file region architechture exists
        */
        private class ChunkFinder {
            private ChunkRegion[] regions;
            private readonly int numChunksAxis;
            private readonly int regionChunkSize;
            public static string chunkPath;
            public static string entityPath;
            private bool IsTrackRegions;
            private const string fileExtension = ".bin";
            public ChunkFinder() {
                chunkPath = World.WORLD_SELECTION.First.Value.Local.Path + "/MapData/";
                entityPath = World.WORLD_SELECTION.First.Value.Local.Path + "/EntityData/";

                Configuration.Quality.Terrain rSettings = Config.CURRENT.Quality.Terrain.value;
                regionChunkSize = 1 << rSettings.FileRegionDepth;
                int rootSize = 1 << rSettings.MaxDepth;
                // The outgoing root can still have writes in flight during a root-window shift.
                int rootWidth = (OctreeTerrain.BalancedOctree.GetRootAxis(rSettings.Balance) + 1) * rootSize;
                int rootOffset = OctreeTerrain.BalancedOctree.GetRootOffset(rootSize, rSettings.Balance);
                int alignment = math.min(rootSize, regionChunkSize);
                // Count the file regions touched at the largest possible offset within the first region.
                int leading = regionChunkSize - alignment + rootOffset % alignment;
                numChunksAxis = 1 + (leading + rootWidth - 1) / regionChunkSize;
                IsTrackRegions = false;
            }

            public void TrackRegions() {
                int numChunks = numChunksAxis * numChunksAxis * numChunksAxis;
                regions = new ChunkRegion[numChunks];
                IsTrackRegions = true;
            }


            private int HashCoord(int3 RCoord) {
                int3 hashCoord = ((RCoord % numChunksAxis) + numChunksAxis) % numChunksAxis;
                int hash = (hashCoord.x * numChunksAxis * numChunksAxis) + (hashCoord.y * numChunksAxis) + hashCoord.z;
                return hash;
            }

            private int3 CSToRS(int3 CCoord) {
                int3 MCoord = ((CCoord % regionChunkSize) + regionChunkSize) % regionChunkSize;
                int3 RCoord = (CCoord - MCoord) / regionChunkSize;
                return RCoord;
            }

            public bool TryGetMapChunk(int3 CCoord, out string address, bool AcquireLock = false, bool waitForAccess = false) {
                address = null;
                int3 RCoord = CSToRS(CCoord);
                int hash = HashCoord(RCoord);

                if (!IsTrackRegions) {
                    address = GetMapPath(CCoord);
                    return File.Exists(address);
                }

                lock (this) {
                    while (true) {
                        if (!regions[hash].active || math.any(regions[hash].RCoord != RCoord))
                            ReconstructRegion(RCoord);
                        if (!regions[hash].MapChunks.TryGetValue(CCoord, out bool isModifying)) {
                            if (!AcquireLock) return false;
                        } else if (isModifying) {
                            if (!waitForAccess) return false;
                            System.Threading.Monitor.Wait(this);
                            continue;
                        }
                        regions[hash].MapChunks[CCoord] = true;
                        break;
                    }
                }
                address = GetMapPath(CCoord);
                return true;
            }

            public bool TryGetEntityChunk(int3 CCoord, out string address, bool AcquireLock = false, bool waitForAccess = false) {
                address = null;
                int3 RCoord = CSToRS(CCoord);
                int hash = HashCoord(RCoord);

                if (!IsTrackRegions) {
                    address = GetEntityPath(CCoord);
                    return File.Exists(address);
                }

                lock (this) {
                    while (true) {
                        if (!regions[hash].active || math.any(regions[hash].RCoord != RCoord))
                            ReconstructRegion(RCoord);
                        if (!regions[hash].EntityChunks.TryGetValue(CCoord, out bool isModifying)) {
                            if (!AcquireLock) return false;
                        } else if (isModifying) {
                            if (!waitForAccess) return false;
                            System.Threading.Monitor.Wait(this);
                            continue;
                        }
                        regions[hash].EntityChunks[CCoord] = true;
                        break;
                    }
                }
                address = GetEntityPath(CCoord);
                return true;
            }

            public void TryAddMap(int3 CCoord) {
                if (!IsTrackRegions) return;
                int3 RCoord = CSToRS(CCoord);
                int hash = HashCoord(RCoord);

                lock (this) {
                    if (!regions[hash].active || math.any(regions[hash].RCoord != RCoord))
                        ReconstructRegion(RCoord);
                    regions[hash].MapChunks[CCoord] = false;
                    System.Threading.Monitor.PulseAll(this);
                }
            }

            public void ReleaseEntityChunk(int3 CCoord, bool exists = true) {
                if (!IsTrackRegions) return;
                int3 RCoord = CSToRS(CCoord);
                int hash = HashCoord(RCoord);

                lock (this) {
                    if (!regions[hash].active || math.any(regions[hash].RCoord != RCoord))
                        ReconstructRegion(RCoord);
                    if (exists) regions[hash].EntityChunks[CCoord] = false;
                    else regions[hash].EntityChunks.Remove(CCoord);
                    System.Threading.Monitor.PulseAll(this);
                }
            }

            public bool TryRemoveMap(int3 CCoord) {
                int3 RCoord = CSToRS(CCoord);
                int hash = HashCoord(RCoord);

                lock (this) {
                    if (!regions[hash].active || math.any(regions[hash].RCoord != RCoord))
                        return false;
                    return regions[hash].MapChunks.Remove(CCoord);
                }
            }

            public bool TryRemoveEntity(int3 CCoord) {
                int3 RCoord = CSToRS(CCoord); int hash = HashCoord(RCoord);

                lock (this) {
                    if (!regions[hash].active || math.any(regions[hash].RCoord != RCoord))
                        return false;
                    return regions[hash].EntityChunks.Remove(CCoord);
                }
            }

            public string GetMapPath(int3 CCoord) {
                int3 RCoord = CSToRS(CCoord);
                return chunkPath + "Region_" + RCoord.x + "_" + RCoord.y + "_" + RCoord.z + '/' +
                       "Chunk_" + CCoord.x + "_" + CCoord.y + "_" + CCoord.z + fileExtension;
            }

            public string GetEntityPath(int3 CCoord) {
                int3 RCoord = CSToRS(CCoord);
                return entityPath + "Region_" + RCoord.x + "_" + RCoord.y + "_" + RCoord.z + '/' +
                       "Chunk_" + CCoord.x + "_" + CCoord.y + "_" + CCoord.z + fileExtension;
            }

            public string GetMapRegionPath(int3 CCoord) => MapRegionPath(CSToRS(CCoord));
            public string GetEntityRegionPath(int3 CCoord) => EntityRegionPath(CSToRS(CCoord));

            private string MapRegionPath(int3 RCoord) => chunkPath + "Region_" + RCoord.x + "_" + RCoord.y + "_" + RCoord.z + '/';
            private string EntityRegionPath(int3 RCoord) => entityPath + "Region_" + RCoord.x + "_" + RCoord.y + "_" + RCoord.z + '/';

            private void ReconstructRegion(int3 RCoord) {
                string RegionAddress = MapRegionPath(RCoord);
                string EntityAddress = EntityRegionPath(RCoord);
                ChunkRegion region = new(RCoord);
                PopulateChunkDict(ref region.MapChunks, RegionAddress);
                PopulateChunkDict(ref region.EntityChunks, EntityAddress);
                regions[HashCoord(RCoord)] = region;
            }

            public static void PopulateChunkDict(ref Dictionary<int3, bool> dict, string regionAddress) {
                if (!Directory.Exists(regionAddress)) return;
                string[] chunkFiles = Directory.GetFiles(regionAddress, "Chunk*" + fileExtension);
                foreach (string chunkFile in chunkFiles) {
                    try {
                        string[] split = Path.GetRelativePath(regionAddress, chunkFile).Split('_', '.');
                        int3 CCoord = new(int.Parse(split[1]), int.Parse(split[2]), int.Parse(split[3]));
                        dict.Add(CCoord, false);
                    } catch (Exception) { }
                    //We ignore the file if it's not in the correct format
                }
            }
        }

        private struct ChunkRegion {
            public int3 RCoord;
            public Dictionary<int3, bool> MapChunks;
            public Dictionary<int3, bool> EntityChunks;
            public bool active;

            public ChunkRegion(int3 RCoord) {
                this.RCoord = RCoord;
                MapChunks = new Dictionary<int3, bool>();
                EntityChunks = new Dictionary<int3, bool>();
                active = true;
            }
        }
    }
}
