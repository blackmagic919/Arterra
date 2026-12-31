using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Arterra.Engine.Rendering;

namespace Arterra.Configuration.Quality {
    /// <summary>
    /// Settings controlling the quality of the atmosphere. 
    /// The atmosphere is a purely visual effect and does not affect gameplay.
    /// </summary>
    [Serializable]
    public struct Atmosphere {
        /// <summary>
        /// The size of the baked texture in pixels. The baked texture is
        /// the resolution used to actually raymarch and sample the map information made
        /// available by <see cref="GPUDensityManager"/> which is an expensive operation.
        /// The result is upscaled to the screen resolution.
        /// </summary>
        public int BakedTextureSizePX; // 128
        /// <summary>
        /// The detail of the optical in-scatter. An in-scatter point is a point along the pixel's ray 
        /// in which the in-scattered light is calculated through calculating the optical depth along other
        /// rays with a resolution of <see cref="NumOpticalDepthPoints"/>. The amount of in-scatter points
        /// is 2^<see cref="InScatterDetail"/>. It must be a power of 2 for an acceleration step to work.
        /// </summary>
        public int InScatterDetail; // 6
        /// <summary>
        /// Concentrates in-scatter samples near the camera. Zero gives uniform spacing;
        /// larger values increase segment lengths with distance while preserving the total sample count.
        /// </summary>
        [Range(0f, 8f)]
        [System.ComponentModel.DefaultValue(2f)]
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Populate)]
        public float InScatterConcentration;
        /// <summary>
        /// The number of optical depth points to sample along rays used to calculate in-scatter.
        /// The number of optical depth points is exactly <see cref="NumOpticalDepthPoints"/>. 
        /// </summary>
        public int NumOpticalDepthPoints; // 8
        /// <summary>
        /// The number of optical depth points used to correct each pixel of the upscaled texture.
        /// </summary>
        public int NumRemainderOpticalDepthPoints; // 4
        /// <summary>
        /// The initial column count per axis of the luminance grid. World-space spacing
        /// stays fixed; later views can require more or fewer columns.
        /// </summary>
        public int LuminanceTextureSizePX; // 128
        /// <summary>
        /// The initial depth resolution used to establish fixed world-space layer spacing.
        /// The grid includes additional boundary layers as needed and does not use power-of-two expansion.
        /// </summary>
        public int LuminanceDetail; // 64
        /// <summary>
        /// Number of optical depth samples taken per luminance depth segment.
        /// Higher values reduce integration error at additional compute cost.
        /// </summary>
        public int LuminanceOpticalDepthPoints; // 8
        /// <summary>Scales optical depth when compositing fog over scene geometry.</summary>
        [Min(0f)]
        [System.ComponentModel.DefaultValue(10f)]
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Populate)]
        public float GroundExtinctionMultiplier;
    }

}

namespace Arterra.Engine.Rendering {
    public class AtmosphereBake {
        private const int ScatterDataStride = sizeof(float) * 6;
        private const int DepthPixelsPerThread = 4;
        private const GraphicsFormat LuminanceFormat = GraphicsFormat.R16G16B16A16_SFloat;

        private ComputeBuffer OpticalInfo;
        private ComputeBuffer maxRayLengths;
        private ComputeBuffer inScatterDistances;
        private Vector4 inScatterDistribution;
        private RenderTexture sunLuminance;
        private ComputeBuffer singleOriginLuminanceAccum;

        private ComputeShader LuminanceCompute;
        private ComputeShader OpticalDataCompute;
        private int luminanceBakeKernel;
        private int opticalBakeKernel;
        private int clearBakeBoundsKernel;
        private int collectBakeBoundsKernel;
        private int opticalBakeGroupsX;
        private int opticalBakeGroupsY;
        private int depthGroupWidth;
        private int depthGroupHeight;
        private bool luminanceReady;
        private Vector3 luminanceSpacing;
        private bool singleOriginReadbackPending;
        private Vector3 singleOriginLuminanceCached = Vector3.one;
        private Arterra.Configuration.Quality.Atmosphere settings;
        public int NumInScatterPoints => 1 << settings.InScatterDetail;
        int LuminanceTextureSizePX => Mathf.Max(settings.LuminanceTextureSizePX, 1);
        int NumLuminancePoints => Mathf.Max(settings.LuminanceDetail, 1);
        int NumLuminanceOpticalDepthPoints => Mathf.Max(settings.LuminanceOpticalDepthPoints, 1);

        internal static bool SupportsLuminanceVolume => SystemInfo.supports3DRenderTextures &&
            SystemInfo.IsFormatSupported(LuminanceFormat, GraphicsFormatUsage.Sample) &&
            SystemInfo.IsFormatSupported(LuminanceFormat, GraphicsFormatUsage.Linear) &&
            SystemInfo.IsFormatSupported(LuminanceFormat, GraphicsFormatUsage.LoadStore);

        private float atmosphereRadius;
        public bool initialized = false;

        public AtmosphereBake(float atmosphereRadius) {
            this.settings = Config.CURRENT.Quality.Atmosphere.value;
            this.atmosphereRadius = atmosphereRadius;
            LuminanceCompute = Resources.Load<ComputeShader>("Compute/Atmosphere/Luminance");
            OpticalDataCompute = Resources.Load<ComputeShader>("Compute/Atmosphere/OpticalData");

            int numPixels = settings.BakedTextureSizePX * settings.BakedTextureSizePX;
            singleOriginLuminanceAccum = new ComputeBuffer(3, sizeof(uint), ComputeBufferType.Raw, ComputeBufferMode.Immutable);

            int numOpticalSamples = numPixels * NumInScatterPoints;
            this.OpticalInfo = new ComputeBuffer(numOpticalSamples, ScatterDataStride, ComputeBufferType.Structured, ComputeBufferMode.Immutable);
            maxRayLengths = new ComputeBuffer(numPixels, sizeof(uint), ComputeBufferType.Structured);
            var distances = GetDistances();
            inScatterDistances = new ComputeBuffer(distances.Length, sizeof(float), ComputeBufferType.Structured, ComputeBufferMode.Immutable);
            inScatterDistances.SetData(distances);
            SetupData();
        }

        float[] GetDistances() {
            float concentration = Mathf.Clamp(settings.InScatterConcentration, 0f, 8f);
            if (concentration < 0.0001f) concentration = 0f;
            double scale = Math.Exp(concentration) - 1.0;
            inScatterDistribution = new Vector4(concentration, (float)scale, concentration > 0f ? 1f / concentration : 0f, 0f);
            var distances = new float[NumInScatterPoints];
            for (int i = 0; i < distances.Length; i++) {
                double progress = (double)i / Math.Max(distances.Length - 1, 1);
                distances[i] = atmosphereRadius * (float)(concentration > 0f
                    ? (Math.Exp(concentration * progress) - 1.0) / scale : progress);
            }
            return distances;
        }

        public void ReleaseData() {
            initialized = false;
            OpticalInfo?.Release();
            maxRayLengths?.Release();
            inScatterDistances?.Release();
            CoreUtils.Destroy(sunLuminance);
            sunLuminance = null;
            singleOriginLuminanceAccum?.Release();
            luminanceReady = false;
            singleOriginReadbackPending = false;
            singleOriginLuminanceCached = Vector3.one;
        }

        public bool ExecuteLuminance(CommandBuffer cmd, Vector3 lightDirection) {
            luminanceReady = false;
            if (!GPUMapManager.initialized || !initialized || settings.BakedTextureSizePX == 0)
                return false;
            if (!UpdateFrustumLightVolumeData(cmd, lightDirection, out Vector3Int size))
                return false;

            ExecuteLuminanceMarch(cmd, size);
            luminanceReady = true;
            return true;
        }

        public bool ExecuteOptical(CommandBuffer cmd, RTHandle depthTexture, int width, int height) {
            if (!GPUMapManager.initialized || !initialized || !luminanceReady)
                return false;

            cmd.SetGlobalVector("_AtmospherePixelSize", new Vector4(width, height, 1f / width, 1f / height));
            cmd.SetComputeTextureParam(OpticalDataCompute, collectBakeBoundsKernel, "_CameraDepthTexture", depthTexture);
            cmd.DispatchCompute(OpticalDataCompute, clearBakeBoundsKernel, opticalBakeGroupsX, opticalBakeGroupsY, 1);
            cmd.DispatchCompute(OpticalDataCompute, collectBakeBoundsKernel,
                (width + depthGroupWidth - 1) / depthGroupWidth, (height + depthGroupHeight - 1) / depthGroupHeight, 1);
            cmd.DispatchCompute(OpticalDataCompute, opticalBakeKernel, opticalBakeGroupsX, opticalBakeGroupsY, 1);
            return true;
        }

        public void SetupData() {
            SetupLuminanceMarch();
            SetupOpticalMarch();
            initialized = true;
        }

        public void SetBakedData(Material material) {
            var terrain = Config.CURRENT.Quality.Terrain.value;
            GPUMapManager.SetDensitySampleData(material);
            material.SetBuffer("_OpticalInfo", OpticalInfo);
            material.SetBuffer("_InScatterDistances", inScatterDistances);
            material.SetVector("_InScatterDistribution", inScatterDistribution);
            material.SetFloat("_AtmosphereRadius", atmosphereRadius);
            material.SetFloat("_GroundExtinctionMultiplier", Mathf.Max(settings.GroundExtinctionMultiplier, 0f));
            material.SetInteger("IsoLevel", Mathf.RoundToInt(terrain.IsoLevel * 255.0f));
            material.SetInteger("_NumRemainderOpticalDepthPoints", settings.NumRemainderOpticalDepthPoints);
            material.SetInt("_NumInScatterPoints", NumInScatterPoints);
            material.SetInt("SampleTextureHeight", settings.BakedTextureSizePX);
            material.SetInt("SampleTextureWidth", settings.BakedTextureSizePX);
        }

        void SetupLuminanceMarch() {
            var tSettings = Config.CURRENT.Quality.Terrain.value;
            int IsoValue = Mathf.RoundToInt(tSettings.IsoLevel * 255.0f);

            LuminanceCompute.SetFloat("_AtmosphereRadius", atmosphereRadius);

            LuminanceCompute.SetInt("_NumLuminanceOpticalDepthPoints", NumLuminanceOpticalDepthPoints);
            LuminanceCompute.SetInt("_NumSingleOriginDepthPoints", NumLuminancePoints);

            LuminanceCompute.SetInt("IsoLevel", IsoValue);

            luminanceBakeKernel = LuminanceCompute.FindKernel("Bake");
            int sampleSingleOriginKernel = LuminanceCompute.FindKernel("SampleSingleOrigin");

            LuminanceCompute.SetBuffer(sampleSingleOriginKernel, "singleOriginLuminanceAccum", singleOriginLuminanceAccum);

            GPUMapManager.SetDensitySampleData(LuminanceCompute, luminanceBakeKernel);
            GPUMapManager.SetDensitySampleData(LuminanceCompute, sampleSingleOriginKernel);
        }

        bool UpdateFrustumLightVolumeData(CommandBuffer cmd, Vector3 lightDirection, out Vector3Int size) {
            size = default;
            Camera camera = Camera.main;
            if (camera == null)
                return false;

            if (luminanceSpacing.x <= 0f)
                luminanceSpacing = FrustumLightVolumeBuilder.GetGridSpacing(camera, lightDirection,
                    atmosphereRadius, LuminanceTextureSizePX, NumLuminancePoints);
            int maxSize = SystemInfo.maxTexture3DSize;
            FrustumLightVolumeCpuData volume = FrustumLightVolumeBuilder.Build(camera, lightDirection, atmosphereRadius, luminanceSpacing, maxSize);
            size = volume.size;
            if (!EnsureLuminanceTexture(size, maxSize))
                return false;

            cmd.SetComputeMatrixParam(LuminanceCompute, "_FrustumLightFSToWS", volume.fsToWs);
            cmd.SetComputeIntParam(LuminanceCompute, "sunWidth", size.x);
            cmd.SetComputeIntParam(LuminanceCompute, "sunHeight", size.y);
            cmd.SetComputeIntParam(LuminanceCompute, "_NumSunDepthPoints", size.z);
            cmd.SetComputeFloatParam(LuminanceCompute, "_FrustumLightDepthStep", volume.depthStep);

            cmd.SetComputeTextureParam(LuminanceCompute, luminanceBakeKernel, "_SunLuminanceWrite", sunLuminance);
            cmd.SetComputeTextureParam(OpticalDataCompute, opticalBakeKernel, "_SunLuminance", sunLuminance);
            cmd.SetGlobalTexture("_SunLuminance", sunLuminance);
            cmd.SetGlobalMatrix("_FrustumLightWSToFS", volume.wsToFs);
            var texelSize = new Vector3(1f / sunLuminance.width, 1f / sunLuminance.height, 1f / sunLuminance.volumeDepth);
            cmd.SetGlobalVector("_SunLuminanceUVScale", new Vector3(size.x * texelSize.x, size.y * texelSize.y, texelSize.z));
            cmd.SetGlobalVector("_SunLuminanceUVMin", 0.5f * texelSize);
            cmd.SetGlobalVector("_SunLuminanceUVMax", Vector3.Scale((Vector3)size - 0.5f * Vector3.one, texelSize));
            return true;
        }

        bool EnsureLuminanceTexture(Vector3Int size, int maxSize) {
            if (sunLuminance != null && sunLuminance.IsCreated() &&
                sunLuminance.width >= size.x && sunLuminance.height >= size.y && sunLuminance.volumeDepth >= size.z)
                return true;

            // Leave room for small changes in the camera and light footprint.
            var sizeWithHeadroom = new Vector3Int(
                Mathf.Min(maxSize, size.x + size.x / 8),
                Mathf.Min(maxSize, size.y + size.y / 8),
                Mathf.Min(maxSize, size.z + size.z / 8));
            var descriptor = new RenderTextureDescriptor(sizeWithHeadroom.x, sizeWithHeadroom.y, LuminanceFormat, 0) {
                dimension = TextureDimension.Tex3D,
                volumeDepth = sizeWithHeadroom.z,
                enableRandomWrite = true,
                useMipMap = false,
                autoGenerateMips = false
            };
            var texture = new RenderTexture(descriptor) {
                name = "Atmosphere Sun Luminance",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            if (!texture.Create()) {
                CoreUtils.Destroy(texture);
                return false;
            }
            CoreUtils.Destroy(sunLuminance);
            sunLuminance = texture;
            return true;
        }

        void SetupOpticalMarch() {
            var tSettings = Config.CURRENT.Quality.Terrain.value;
            int IsoValue = Mathf.RoundToInt(tSettings.IsoLevel * 255.0f);

            OpticalDataCompute.SetFloat("_AtmosphereRadius", atmosphereRadius);

            OpticalDataCompute.SetInt("_NumInScatterPoints", NumInScatterPoints);
            OpticalDataCompute.SetVector("_InScatterDistribution", inScatterDistribution);
            OpticalDataCompute.SetInt("_NumOpticalDepthPoints", settings.NumOpticalDepthPoints);
            OpticalDataCompute.SetInt("SampleTextureHeight", settings.BakedTextureSizePX);
            OpticalDataCompute.SetInt("SampleTextureWidth", settings.BakedTextureSizePX);
            OpticalDataCompute.SetInt("IsoLevel", IsoValue);

            opticalBakeKernel = OpticalDataCompute.FindKernel("Bake");
            clearBakeBoundsKernel = OpticalDataCompute.FindKernel("ClearBakeBounds");
            collectBakeBoundsKernel = OpticalDataCompute.FindKernel("CollectBakeBounds");
            OpticalDataCompute.SetBuffer(clearBakeBoundsKernel, "_MaxRayLengths", maxRayLengths);
            OpticalDataCompute.SetBuffer(collectBakeBoundsKernel, "_MaxRayLengths", maxRayLengths);
            OpticalDataCompute.SetBuffer(opticalBakeKernel, "_MaxRayLengths", maxRayLengths);
            OpticalDataCompute.SetBuffer(opticalBakeKernel, "mapData", OpticalInfo);
            OpticalDataCompute.SetBuffer(opticalBakeKernel, "_InScatterDistances", inScatterDistances);
            GPUMapManager.SetDensitySampleData(OpticalDataCompute, opticalBakeKernel);

            OpticalDataCompute.GetKernelThreadGroupSizes(opticalBakeKernel, out uint bakeSizeX, out uint bakeSizeY, out _);
            opticalBakeGroupsX = Mathf.CeilToInt(settings.BakedTextureSizePX / (float)bakeSizeX);
            opticalBakeGroupsY = Mathf.CeilToInt(settings.BakedTextureSizePX / (float)bakeSizeY);
            OpticalDataCompute.GetKernelThreadGroupSizes(collectBakeBoundsKernel, out uint depthSizeX, out uint depthSizeY, out _);
            depthGroupWidth = (int)depthSizeX * DepthPixelsPerThread;
            depthGroupHeight = (int)depthSizeY * DepthPixelsPerThread;
        }

        void ExecuteLuminanceMarch(CommandBuffer cmd, Vector3Int size) {
            LuminanceCompute.GetKernelThreadGroupSizes(luminanceBakeKernel, out uint threadGroupSizeX, out uint threadGroupSizeY, out _);
            int numThreadsPerAxisX = Mathf.CeilToInt(size.x / (float)threadGroupSizeX);
            int numThreadsPerAxisY = Mathf.CeilToInt(size.y / (float)threadGroupSizeY);
            cmd.DispatchCompute(LuminanceCompute, luminanceBakeKernel, numThreadsPerAxisX, numThreadsPerAxisY, 1);
        }

        public bool TrySampleSingleOriginLuminance(Vector3 rayOriginWS, Vector3 lightDirection, out Vector3 luminanceSample) {
            luminanceSample = singleOriginLuminanceCached;
            if (!initialized || !GPUMapManager.initialized)
                return false;

            GraphicsResourceContext renderContext = SharedResourceManager.GraphicsRendering;
            if (renderContext == null)
                return false;

            if (singleOriginReadbackPending)
                return true;

            renderContext.SetVector(LuminanceCompute, "_SingleRayOriginWS", new Vector4(rayOriginWS.x, rayOriginWS.y, rayOriginWS.z, 1.0f));
            renderContext.SetVector(LuminanceCompute, "_SingleRayDirectionWS", lightDirection);
            renderContext.SetBufferData(singleOriginLuminanceAccum, new uint[3]);

            int totalSamples = Mathf.Max(NumLuminancePoints + NumLuminanceOpticalDepthPoints, 1);
            int sampleSingleOriginKernel = LuminanceCompute.FindKernel("SampleSingleOrigin");
            LuminanceCompute.GetKernelThreadGroupSizes(sampleSingleOriginKernel, out uint threadGroupSize, out _, out _);
            int threadGroupsX = Mathf.CeilToInt(totalSamples / (float)threadGroupSize);
            renderContext.Dispatch(LuminanceCompute, sampleSingleOriginKernel, threadGroupsX, 1, 1);

            singleOriginReadbackPending = true;
            renderContext.RequestAsyncReadback(singleOriginLuminanceAccum, sizeof(uint) * 3, 0, OnSingleOriginLuminanceReadback);
            luminanceSample = singleOriginLuminanceCached;
            return true;
        }

        void OnSingleOriginLuminanceReadback(AsyncGPUReadbackRequest request) {
            singleOriginReadbackPending = false;
            if (!initialized || request.hasError)
                return;

            var data = request.GetData<uint>();
            if (data.Length < 3)
                return;

            Vector3 sunDepth = new Vector3(data[0], data[1], data[2]) / 65536.0f;
            singleOriginLuminanceCached = new Vector3(
                Mathf.Exp(-sunDepth.x),
                Mathf.Exp(-sunDepth.y),
                Mathf.Exp(-sunDepth.z)
            );
        }

    }
}
