
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Arterra.Utils;
using Arterra.Configuration;
using Arterra.Configuration.Quality;
using Arterra.Engine.Terrain;
using Arterra.Core;
using Arterra.Core.Storage;
using static Arterra.Core.Storage.SharedResourceManager;

namespace Arterra.Engine.Rendering
{
    public class ShaderSubchunk : IOctreeChunk
    {
        /// <exclude />
        public bool Active => active;
        public SubChunkShaderGraph graph;
        public uint index;
        public int3 origin;
        public int size;
        public bool active;
        public int detailLevel;
        private TerrainChunk.Status.State RefreshState;
        private ShaderUpdateTask[] activeRenders;
        private RenderParams[] rps;
        private List<GeoShaderSettings.DetailLevel> Details => Config.CURRENT.Quality.GeoShaders.value.levels;
        private static GeoShaderSettings rSettings => Config.CURRENT.Quality.GeoShaders.value;
        public ShaderSubchunk(SubChunkShaderGraph parent, List<GeoShader> shaders, int3 origin, int size, uint octreeIndex)
        {
            this.index = octreeIndex;
            this.graph = parent;
            this.origin = origin;
            this.size = size;
            this.active = true;
            this.detailLevel = CalculateDetailLevel();
            this.RefreshState = TerrainChunk.Status.State.Pending;
            Transform pTransf = graph.parent.MeshTransform;
            Bounds boundsOS = graph.parent.GetRelativeBoundsOS(origin, size);
            Bounds boundsWS = CustomUtility.TransformBounds(pTransf, boundsOS);
            rps = new RenderParams[shaders.Count];
            for (int i = 0; i < rps.Length; i++)
            {
                rps[i] = new RenderParams(shaders[i].GetMaterial())
                {
                    worldBounds = boundsWS,
                    shadowCastingMode = ShadowCastingMode.Off,
                    matProps = new MaterialPropertyBlock()
                };
                rps[i].matProps.SetMatrix(ShaderIDProps.LocalToWorld, pTransf.localToWorldMatrix);
            }
        }
        public void VerifyChunk()
        {
            if (!active) return;
            //These two functions are self-verifying, so they will only execute if necessary
            graph.tree.SubdivideChunk(index);
            graph.tree.MergeSiblings(index);
            ReassessDetail();
        }
        public void Destroy()
        {
            active = false;
            ReleaseGeometry();
        }
        public void Kill()
        {
            if (!active) return;
            active = false;
            graph.tree.ReapChunk(index);
        }

        //Because Shader Subchunks can't update spontaneously instead only
        //when the viewer has moved, Update doesn't need to be constantly called
        public void Update()
        {
            if (RefreshState == TerrainChunk.Status.State.Pending)
            {
                RefreshState = TerrainChunk.Status.State.InProgress;
                ArterraRuntime.Register(new () {
                    task = RegenerateChunk,
                    id = (int)priorities.geoshader,
                    cancelToken = () => !this.Active
                });
            }
        }

        private void RegenerateChunk()
        {
            RefreshState = TerrainChunk.Status.State.Finished;
            if (IsParentUpdating()) return;
            if (!graph.RecalculateSubChunkGeoShader(this))
            {
                this.graph.tree.ReapChunk(index);
            }
        }

        private bool IsParentUpdating() => graph.parent.status.UpdateMesh != TerrainChunk.Status.State.Finished;

        public void ReleaseGeometry()
        {
            if (activeRenders == null) return;
            foreach (ShaderUpdateTask task in activeRenders)
            {
                if (task == null || !task.Active) continue;
                task.Release();
            }
        }

        private void ReassessDetail()
        {
            int level = CalculateDetailLevel();
            if (detailLevel == level) return;
            RefreshState = TerrainChunk.Status.Initiate(RefreshState);
            detailLevel = level;
        }

        private int CalculateDetailLevel()
        {
            int viewerDist = GetMaxDist(graph.tree.ViewerPosGS);
            int accDist = 0;

            for (int i = 0; i < Details.Count; i++)
            {
                accDist += Details[i].Distance;
                if (viewerDist < accDist)
                {
                    if (Config.CURRENT.Quality.Terrain.value.LowGpuMemory && i + 1 < Details.Count)
                        return Details[i + 1].Level;
                    return Details[i].Level;
                }
            }
            return Details[^1].Level;
        }

        private int GetMaxDist(int3 GCoord)
        {
            int3 origin = this.origin;
            int3 end = this.origin + (int)size;
            int3 dist = math.abs(math.clamp(GCoord, origin, end) - GCoord);
            return math.cmax(dist);
        }

        public int2 GetInfoRegion()
        {
            int SCover = size / graph.tree.MinChunkSize;
            int3 SOrigin = (origin - graph.parent.origin) / graph.tree.MinChunkSize;
            int2 SCInfo;

            SCInfo.x = (int)CustomUtility.EncodeMorton3((uint3)SOrigin);
            SCInfo.y = SCInfo.x + SCover * SCover * SCover;
            return SCInfo;
        }

        public void ApplyAllocToChunk(uint2[] shadInfo)
        {
            GraphicsResourceContext gpuContext = GraphicsRendering;
            graph.tree.ReapChunk(index); ReleaseGeometry();
            RefreshState = TerrainChunk.Status.State.Finished;
            activeRenders = new ShaderUpdateTask[shadInfo.Length];
            for (int i = 0; i < shadInfo.Length; i++)
            {
                uint2 info = shadInfo[i];
                RenderParams rp = SetupShaderMaterials(i, gpuContext.Memory, info.x);
                ShaderUpdateTask shader = new ShaderUpdateTask(gpuContext, info.x, info.y, rp);
                ArterraRuntime.MainLateUpdateTasks.Enqueue(shader);
                activeRenders[i] = shader;

                gpuContext.Memory.TestAllocIsEmpty((int)shader.address, _ => shader.Release());
            }
        }

        public RenderParams SetupShaderMaterials(int shadInd, MemoryOccupancyBalancer memoryHandle, uint addressIndex){
            RenderParams rp = rps[shadInd];
            ComputeBuffer sourceBuffer = memoryHandle.GetBlockBuffer(addressIndex);
            rp.matProps.SetBuffer(ShaderIDProps.StorageMemory, sourceBuffer);
            rp.matProps.SetBuffer(ShaderIDProps.AddressDict, memoryHandle.Address);
            rp.matProps.SetInt(ShaderIDProps.AddressIndex, (int)addressIndex);
            memoryHandle.RegisterRebind(addressIndex, newSource =>
                rp.matProps.SetBuffer(ShaderIDProps.StorageMemory, newSource)
            );
            return rp;
        }



        public class ShaderUpdateTask : Core.ArterraRuntime.IUpdateSubscriber
        {
            private readonly GraphicsResourceContext owner;
            private bool active = false;
            public bool Active
            {
                get => active;
                set => active = value;
            }
            public uint address;
            public uint dispArgs;
            RenderParams rp;
            public ShaderUpdateTask(GraphicsResourceContext owner, uint address, uint dispArgs, RenderParams rp)
            {
                this.owner = owner;
                this.address = address;
                this.dispArgs = dispArgs;
                this.active = true;
                this.rp = rp;
            }

            public void Update(MonoBehaviour mono)
            {
                if (!active || !owner.IsActive) return;
                UnityEngine.Graphics.RenderPrimitivesIndirect(
                    rp, MeshTopology.Triangles,
                    owner.Args.DrawArgs.Get(),
                    1, (int)dispArgs
                );
            }

            public void Release()
            {
                if (!active) return;
                active = false;
                if (!owner.IsActive) return;

                owner.Memory.ReleaseMemory(address);
                owner.Args.DrawArgs.Release(dispArgs);
            }
        }
    }
}
