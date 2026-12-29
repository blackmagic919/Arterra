using System;
using UnityEngine;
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

        private ComputeBuffer OpticalInfo;
        private ComputeBuffer inScatterDistances;
        private Vector4 inScatterDistribution;
        private ComputeBuffer remainderScatter;
        private ComputeBuffer sunLuminance;
        private ComputeBuffer sunRayDepthBounds;
        private ComputeBuffer singleOriginLuminanceAccum;

        private ComputeShader LuminanceCompute;
        private ComputeShader OpticalDataCompute;
        private int opticalBakeKernel;
        private int correctRemainderKernel;
        private int opticalBakeGroupsX;
        private int opticalBakeGroupsY;
        private int remainderGroupSizeX;
        private int remainderGroupSizeY;
        private int luminanceWidth;
        private int luminanceHeight;
        private int luminanceDepth;
        private Vector3 luminanceSpacing;
        private bool singleOriginReadbackPending;
        private Vector3 singleOriginLuminanceCached = Vector3.one;
        private readonly bool lowGpuMemory;
        private Arterra.Configuration.Quality.Atmosphere settings;
        public int NumInScatterPoints => 1 << settings.InScatterDetail;
        int LuminanceTextureSizePX => Mathf.Max(settings.LuminanceTextureSizePX, 1);
        int NumLuminancePoints => Mathf.Max(settings.LuminanceDetail, 1);
        int NumLuminanceOpticalDepthPoints => Mathf.Max(settings.LuminanceOpticalDepthPoints, 1);

        private float atmosphereRadius;
        public bool initialized = false;

        public AtmosphereBake(float atmosphereRadius) {
            this.settings = Config.CURRENT.Quality.Atmosphere.value;
            lowGpuMemory = Config.CURRENT.Quality.Terrain.value.LowGpuMemory;
            if (lowGpuMemory) {
                // Cap only the local copy; keep depth layers for fog interpolation and single-ray lighting.
                settings.BakedTextureSizePX = Mathf.Min(settings.BakedTextureSizePX, 96);
                settings.LuminanceTextureSizePX = Mathf.Min(settings.LuminanceTextureSizePX, 128);
            }
            this.atmosphereRadius = atmosphereRadius;
            luminanceWidth = LuminanceTextureSizePX;
            luminanceHeight = LuminanceTextureSizePX;
            luminanceDepth = NumLuminancePoints;

            LuminanceCompute = Resources.Load<ComputeShader>("Compute/Atmosphere/Luminance");
            OpticalDataCompute = Resources.Load<ComputeShader>("Compute/Atmosphere/OpticalData");

            int numPixels = settings.BakedTextureSizePX * settings.BakedTextureSizePX;
            int luminancePixels = LuminanceTextureSizePX * LuminanceTextureSizePX;
            sunLuminance = new ComputeBuffer(luminancePixels * NumLuminancePoints, sizeof(float) * 3, ComputeBufferType.Structured, ComputeBufferMode.Immutable);
            sunRayDepthBounds = new ComputeBuffer(luminancePixels, sizeof(float) * 2, ComputeBufferType.Structured, ComputeBufferMode.Immutable);
            singleOriginLuminanceAccum = new ComputeBuffer(3, sizeof(uint), ComputeBufferType.Raw, ComputeBufferMode.Immutable);

            int numOpticalSamples = numPixels * NumInScatterPoints;
            this.OpticalInfo = new ComputeBuffer(numOpticalSamples, ScatterDataStride, ComputeBufferType.Structured, ComputeBufferMode.Immutable);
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
            inScatterDistances?.Release();
            remainderScatter?.Release();
            remainderScatter = null;
            sunLuminance?.Release();
            sunRayDepthBounds?.Release();
            singleOriginLuminanceAccum?.Release();
            singleOriginReadbackPending = false;
            singleOriginLuminanceCached = Vector3.one;
        }

        public void ExecuteLuminance(CommandBuffer cmd, Vector3 lightDirection) {
            if (!GPUMapManager.initialized)
                return;
            if (!initialized)
                return;
            if (settings.BakedTextureSizePX == 0)
                return;

            if (!UpdateFrustumLightVolumeData(cmd, lightDirection)) return;
            SetSunLuminanceGlobalData(cmd);

            ExecuteLuminanceMarch(cmd);
        }

        public void ExecuteOptical(CommandBuffer cmd) {
            if (!GPUMapManager.initialized)
                return;
            if (!initialized)
                return;
            if (settings.BakedTextureSizePX == 0)
                return;

            cmd.DispatchCompute(OpticalDataCompute, opticalBakeKernel, opticalBakeGroupsX, opticalBakeGroupsY, 1);
        }

        public void SetupData() {
            SetupLuminanceMarch();
            SetupOpticalMarch();
            SetSunLuminanceGlobalData();
            initialized = true;
        }

        public void SetBakedData(Material material) {
            CoreUtils.SetKeyword(material, "INTERPOLATE_FOG_LAYERS", lowGpuMemory);
            material.SetBuffer("_OpticalInfo", OpticalInfo);
            material.SetBuffer("_InScatterDistances", inScatterDistances);
            material.SetVector("_InScatterDistribution", inScatterDistribution);
            material.SetFloat("_AtmosphereRadius", atmosphereRadius);
            material.SetFloat("_GroundExtinctionMultiplier", Mathf.Max(settings.GroundExtinctionMultiplier, 0f));
            material.SetInt("_NumInScatterPoints", NumInScatterPoints);
            material.SetInt("SampleTextureHeight", settings.BakedTextureSizePX);
            material.SetInt("SampleTextureWidth", settings.BakedTextureSizePX);
        }

        void SetupLuminanceMarch() {
            var tSettings = Config.CURRENT.Quality.Terrain.value;
            int IsoValue = Mathf.RoundToInt(tSettings.IsoLevel * 255.0f);

            LuminanceCompute.SetFloat("_AtmosphereRadius", atmosphereRadius);

            LuminanceCompute.SetInt("_NumSunDepthPoints", luminanceDepth);
            LuminanceCompute.SetInt("_NumLuminanceOpticalDepthPoints", NumLuminanceOpticalDepthPoints);
            LuminanceCompute.SetInt("_NumSingleOriginDepthPoints", NumLuminancePoints);

            LuminanceCompute.SetInt("sunHeight", luminanceHeight);
            LuminanceCompute.SetInt("sunWidth", luminanceWidth);
            LuminanceCompute.SetInt("IsoLevel", IsoValue);

            int luminanceBakeKernel = LuminanceCompute.FindKernel("Bake");
            int sampleSingleOriginKernel = LuminanceCompute.FindKernel("SampleSingleOrigin");

            LuminanceCompute.SetBuffer(luminanceBakeKernel, "luminance", sunLuminance);
            LuminanceCompute.SetBuffer(luminanceBakeKernel, "sunRayDepthBounds", sunRayDepthBounds);
            LuminanceCompute.SetBuffer(sampleSingleOriginKernel, "singleOriginLuminanceAccum", singleOriginLuminanceAccum);

            GPUMapManager.SetDensitySampleData(LuminanceCompute, 0);
            GPUMapManager.SetDensitySampleData(LuminanceCompute, 1);
        }

        bool UpdateFrustumLightVolumeData(CommandBuffer cmd, Vector3 lightDirection) {
            Camera camera = Camera.main;
            if (camera == null)
                return false;

            if (luminanceSpacing.x <= 0f)
                luminanceSpacing = FrustumLightVolumeBuilder.GetGridSpacing(camera, lightDirection,
                    atmosphereRadius, LuminanceTextureSizePX, NumLuminancePoints);
            FrustumLightVolumeCpuData volume = FrustumLightVolumeBuilder.Build(camera, lightDirection, atmosphereRadius, luminanceSpacing);
            luminanceWidth = volume.size.x;
            luminanceHeight = volume.size.y;
            luminanceDepth = volume.size.z;
            EnsureLuminanceBuffers();
            ApplyFrustumLightVolumeData(cmd, LuminanceCompute, volume);
            ApplyFrustumLightVolumeData(cmd, OpticalDataCompute, volume);
            cmd.SetComputeFloatParam(LuminanceCompute, "_FrustumLightDepthStep", volume.depthStep);

            int bake = LuminanceCompute.FindKernel("Bake");
            cmd.SetComputeBufferParam(LuminanceCompute, bake, "luminance", sunLuminance);
            cmd.SetComputeBufferParam(LuminanceCompute, bake, "sunRayDepthBounds", sunRayDepthBounds);
            cmd.SetComputeBufferParam(OpticalDataCompute, opticalBakeKernel, "sunLuminance", sunLuminance);
            cmd.SetComputeBufferParam(OpticalDataCompute, opticalBakeKernel, "sunRayDepthBounds", sunRayDepthBounds);
            cmd.SetComputeBufferParam(OpticalDataCompute, correctRemainderKernel, "sunLuminance", sunLuminance);
            cmd.SetComputeBufferParam(OpticalDataCompute, correctRemainderKernel, "sunRayDepthBounds", sunRayDepthBounds);

            cmd.SetGlobalMatrix("_FrustumLightWSToFS", volume.wsToFs);
            cmd.SetGlobalMatrix("_FrustumLightFSToWS", volume.fsToWs);
            return true;
        }

        void EnsureLuminanceBuffers() {
            int pixels = luminanceWidth * luminanceHeight;
            GrowBuffer(ref sunLuminance, pixels * luminanceDepth, sizeof(float) * 3);
            GrowBuffer(ref sunRayDepthBounds, pixels, sizeof(float) * 2);

            static void GrowBuffer(ref ComputeBuffer buffer, int count, int stride) {
                if (buffer.count >= count) return;
                // Leave some capacity for small view changes without reallocating every frame.
                var replacement = new ComputeBuffer(Mathf.Max(count, buffer.count + buffer.count / 4), stride,
                    ComputeBufferType.Structured, ComputeBufferMode.Immutable);
                buffer.Release();
                buffer = replacement;
            }
        }

        void SetSunLuminanceGlobalData(CommandBuffer cmd = null) {
            if (cmd == null) {
                Shader.SetGlobalBuffer("sunLuminance", sunLuminance);
                Shader.SetGlobalBuffer("sunRayDepthBounds", sunRayDepthBounds);
                Shader.SetGlobalInt("sunHeight", luminanceHeight);
                Shader.SetGlobalInt("sunWidth", luminanceWidth);
                Shader.SetGlobalInt("_NumSunDepthPoints", luminanceDepth);
                return;
            }
            cmd.SetGlobalBuffer("sunLuminance", sunLuminance);
            cmd.SetGlobalBuffer("sunRayDepthBounds", sunRayDepthBounds);
            cmd.SetGlobalInt("sunHeight", luminanceHeight);
            cmd.SetGlobalInt("sunWidth", luminanceWidth);
            cmd.SetGlobalInt("_NumSunDepthPoints", luminanceDepth);
        }

        static void ApplyFrustumLightVolumeData(CommandBuffer cmd, ComputeShader compute, FrustumLightVolumeCpuData volume) {
            cmd.SetComputeMatrixParam(compute, "_FrustumLightWSToFS", volume.wsToFs);
            cmd.SetComputeMatrixParam(compute, "_FrustumLightFSToWS", volume.fsToWs);
            cmd.SetComputeIntParam(compute, "sunWidth", volume.size.x);
            cmd.SetComputeIntParam(compute, "sunHeight", volume.size.y);
            cmd.SetComputeIntParam(compute, "_NumSunDepthPoints", volume.size.z);
        }

        void SetupOpticalMarch() {
            var tSettings = Config.CURRENT.Quality.Terrain.value;
            int IsoValue = Mathf.RoundToInt(tSettings.IsoLevel * 255.0f);

            OpticalDataCompute.SetFloat("_AtmosphereRadius", atmosphereRadius);

            OpticalDataCompute.SetInt("_NumInScatterPoints", NumInScatterPoints);
            OpticalDataCompute.SetVector("_InScatterDistribution", inScatterDistribution);
            OpticalDataCompute.SetInt("_NumOpticalDepthPoints", settings.NumOpticalDepthPoints);
            OpticalDataCompute.SetInt("_NumRemainderOpticalDepthPoints", settings.NumRemainderOpticalDepthPoints);
            OpticalDataCompute.SetInt("_NumSunDepthPoints", luminanceDepth);

            OpticalDataCompute.SetInt("SampleTextureHeight", settings.BakedTextureSizePX);
            OpticalDataCompute.SetInt("SampleTextureWidth", settings.BakedTextureSizePX);
            OpticalDataCompute.SetInt("sunHeight", luminanceHeight);
            OpticalDataCompute.SetInt("sunWidth", luminanceWidth);
            OpticalDataCompute.SetInt("IsoLevel", IsoValue);

            opticalBakeKernel = OpticalDataCompute.FindKernel("Bake");
            correctRemainderKernel = OpticalDataCompute.FindKernel("CorrectRemainder");
            BindOpticalKernel(opticalBakeKernel);
            BindOpticalKernel(correctRemainderKernel);

            OpticalDataCompute.GetKernelThreadGroupSizes(opticalBakeKernel, out uint bakeSizeX, out uint bakeSizeY, out _);
            opticalBakeGroupsX = Mathf.CeilToInt(settings.BakedTextureSizePX / (float)bakeSizeX);
            opticalBakeGroupsY = Mathf.CeilToInt(settings.BakedTextureSizePX / (float)bakeSizeY);

            OpticalDataCompute.GetKernelThreadGroupSizes(correctRemainderKernel, out uint remainderSizeX, out uint remainderSizeY, out _);
            remainderGroupSizeX = (int)remainderSizeX;
            remainderGroupSizeY = (int)remainderSizeY;
        }

        void BindOpticalKernel(int kernel) {
            OpticalDataCompute.SetBuffer(kernel, "mapData", OpticalInfo);
            OpticalDataCompute.SetBuffer(kernel, "_InScatterDistances", inScatterDistances);
            OpticalDataCompute.SetBuffer(kernel, "sunLuminance", sunLuminance);
            OpticalDataCompute.SetBuffer(kernel, "sunRayDepthBounds", sunRayDepthBounds);
            GPUMapManager.SetDensitySampleData(OpticalDataCompute, kernel);
        }

        void EnsureRemainderBuffer(int width, int height, Material material) {
            int count = width * height;
            if (remainderScatter != null && remainderScatter.count >= count)
                return;

            var buffer = new ComputeBuffer(count, ScatterDataStride, ComputeBufferType.Structured, ComputeBufferMode.Immutable);
            remainderScatter?.Release();
            remainderScatter = buffer;
            OpticalDataCompute.SetBuffer(correctRemainderKernel, "_RemainderScatter", remainderScatter);
            material.SetBuffer("_RemainderScatter", remainderScatter);
        }

        public void PrepareComposite(CommandBuffer cmd, RTHandle depthTexture, int width, int height, Material material) {
            cmd.SetGlobalVector("_AtmospherePixelSize", new Vector4(width, height, 1f / width, 1f / height));
            if (lowGpuMemory) {
                material.SetTexture("_FogDepth", depthTexture.rt);
                return;
            }

            EnsureRemainderBuffer(width, height, material);
            cmd.SetComputeTextureParam(OpticalDataCompute, correctRemainderKernel, "_CameraDepthTexture", depthTexture);
            int groupsX = (width + remainderGroupSizeX - 1) / remainderGroupSizeX;
            int groupsY = (height + remainderGroupSizeY - 1) / remainderGroupSizeY;
            cmd.DispatchCompute(OpticalDataCompute, correctRemainderKernel, groupsX, groupsY, 1);
        }

        void ExecuteLuminanceMarch(CommandBuffer cmd) {
            int luminanceBakeKernel = LuminanceCompute.FindKernel("Bake");
            LuminanceCompute.GetKernelThreadGroupSizes(luminanceBakeKernel, out uint threadGroupSize, out _, out _);
            int numThreadsPerAxisX = Mathf.CeilToInt(luminanceWidth / (float)threadGroupSize);
            int numThreadsPerAxisY = Mathf.CeilToInt(luminanceHeight / (float)threadGroupSize);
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
