// ScriptableRenderPass template created for URP 12 and Unity 2021.2
// Made by Alexander Ameye
// https://alexanderameye.github.io/

using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;
using Arterra.Configuration;
using Arterra.Core.Storage;
using Arterra.GamePlay;

namespace Arterra.Engine.Rendering
{
    public class AtmospherePass : ScriptableRenderPass
    {
#pragma warning disable 0618
        const string ProfilerTag = "Atmosphere Pass";

        static AtmosphereBake AtmosphereSettings;
        static Material material;
        static bool initialized = false;
        static CopyDepthPass depthCopyPass;
        const string DeferredKeyword = "ATMOSPHERE_DEFERRED";

        private class PassData
        {
            public AtmosphereBake atmosphereSettings;
            public Vector3 lightDirection;
            public Vector4 lightColor;
            public TextureHandle source;
            public TextureHandle depth;
            public TextureHandle destination;
            public int width;
            public int height;
        }

        public AtmospherePass(AtmosphereFeature.PassSettings passSettings)
        {
            renderPassEvent = passSettings.renderPassEvent;
            ConfigureInput(ScriptableRenderPassInput.Color);
        }

        public static void Initialize()
        {
            if (!AtmosphereBake.SupportsLuminanceVolume)
            {
                Debug.LogWarning("Atmosphere requires a writable, filterable RGBA16F 3D texture.");
                return;
            }

            if (depthCopyPass == null)
            {
                Shader copyDepthShader = Shader.Find("Hidden/Universal Render Pipeline/CopyDepth");
                if (copyDepthShader == null)
                {
                    Debug.LogError("AtmospherePass: URP CopyDepth shader was not found.");
                    return;
                }

                depthCopyPass = new CopyDepthPass(RenderPassEvent.AfterRenderingTransparents, copyDepthShader, customPassName: "Atmosphere Depth Copy");
            }

            if (material == null) material = CoreUtils.CreateEngineMaterial("Hidden/Fog");

            Arterra.Configuration.Quality.Terrain rSettings = Config.CURRENT.Quality.Terrain.value;
            float atmosphereRadius = rSettings.lerpScale * rSettings.mapChunkSize * GPUMapManager.numChunksRadius;
            AtmosphereSettings = new AtmosphereBake(atmosphereRadius);

            AtmosphereSettings.SetBakedData(material);
            initialized = true;
        }

        public static void Release()
        {
            CoreUtils.Destroy(material);
            material = null;
            Shader.DisableKeyword(DeferredKeyword);
            depthCopyPass?.Dispose();
            depthCopyPass = null;
            AtmosphereSettings?.ReleaseData();
            initialized = false;
        }

        public static bool TrySampleSingleOriginLuminance(Vector3 rayOriginWS, Vector3 lightDirection, out Vector3 luminanceSample) {
            luminanceSample = Vector3.one;
            if (!initialized || AtmosphereSettings == null || !GPUMapManager.initialized)
                return false;

            return AtmosphereSettings.TrySampleSingleOriginLuminance(rayOriginWS, lightDirection, out luminanceSample);
        }

        internal static bool ShouldEnableDeferredForCamera(Camera camera)
        {
            return initialized &&
                   camera != null &&
                   Camera.main != null &&
                   camera == Camera.main &&
                   GPUMapManager.initialized &&
                   AtmosphereSettings != null &&
                   AtmosphereSettings.initialized;
        }

        internal static void EnableDeferredState(CommandBuffer cmd, Vector3 lightDirection, Vector4 lightColor)
        {
            if (!ShouldEnableDeferredForCamera(Camera.main))
            {
                DisableDeferredState(cmd);
                return;
            }

            SetGlobalLightProperties(cmd, lightDirection, lightColor);
            if (AtmosphereSettings.ExecuteLuminance(cmd, lightDirection))
                cmd.EnableShaderKeyword(DeferredKeyword);
            else
                DisableDeferredState(cmd);
        }

        internal static void DisableDeferredState(CommandBuffer cmd)
        {
            cmd.DisableShaderKeyword(DeferredKeyword);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!initialized || Camera.main == null) return;

            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            if (cameraData.camera != Camera.main) return;
            if (!GPUMapManager.initialized || !AtmosphereSettings.initialized) return;

            UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
            if (resourceData.isActiveTargetBackBuffer) return;

            RenderTextureDescriptor descriptor = cameraData.cameraTargetDescriptor;
            descriptor.depthBufferBits = 0;
            descriptor.msaaSamples = 1;

            TextureHandle colorTexture = resourceData.activeColorTexture;
            TextureHandle activeDepthTexture = resourceData.activeDepthTexture;
            if (!activeDepthTexture.IsValid()) return;
            RenderTextureDescriptor depthDescriptor = cameraData.cameraTargetDescriptor;
            depthDescriptor.depthBufferBits = 0;
            depthDescriptor.depthStencilFormat = GraphicsFormat.None;
            depthDescriptor.graphicsFormat = GraphicsFormat.R32_SFloat;
            depthDescriptor.msaaSamples = 1;
            TextureHandle depthTexture = UniversalRenderer.CreateRenderGraphTexture(renderGraph, depthDescriptor, "Atmosphere Depth After Transparents", false);
            TextureHandle temporaryTexture = UniversalRenderer.CreateRenderGraphTexture(renderGraph, descriptor, "Atmosphere Temporary", false);
            depthCopyPass.Render(renderGraph, frameData, depthTexture, activeDepthTexture, true, "Atmosphere Depth Copy");

            using (var builder = renderGraph.AddUnsafePass<PassData>(ProfilerTag, out var passData))
            {
                UniversalLightData lightData = frameData.Get<UniversalLightData>();
                passData.atmosphereSettings = AtmosphereSettings;
                passData.source = colorTexture;
                passData.depth = depthTexture;
                passData.destination = temporaryTexture;
                passData.width = descriptor.width;
                passData.height = descriptor.height;
                passData.lightDirection = Vector3.up;
                passData.lightColor = Color.white;
                if (lightData.mainLightIndex >= 0 && lightData.mainLightIndex < lightData.visibleLights.Length)
                {
                    var mainLight = lightData.visibleLights[lightData.mainLightIndex];
                    passData.lightDirection = -mainLight.localToWorldMatrix.GetColumn(2);
                    passData.lightColor = mainLight.finalColor;
                }

                builder.UseTexture(colorTexture, AccessFlags.Read);
                builder.UseTexture(depthTexture, AccessFlags.Read);
                builder.UseTexture(temporaryTexture, AccessFlags.Write);
                builder.AllowGlobalStateModification(true);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((PassData data, UnsafeGraphContext context) =>
                {
                    CommandBuffer cmd = CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
                    SetGlobalLightProperties(cmd, data);
                    bool baked = data.atmosphereSettings.ExecuteOptical(cmd, data.depth, data.width, data.height);
                    context.cmd.SetRenderTarget(data.destination, 0, CubemapFace.Unknown, -1);
                    var scaleBias = new Vector4(1f, 1f, 0f, 0f);
                    if (baked)
                        Blitter.BlitTexture(cmd, data.source, scaleBias, material, 0);
                    else
                        Blitter.BlitTexture(cmd, data.source, scaleBias, 0f, false);
                });
            }

            resourceData.cameraColor = temporaryTexture;
        }

        private static void SetGlobalLightProperties(CommandBuffer cmd, PassData passData)
        {
            cmd.SetGlobalVector("_LightDirection", passData.lightDirection);
            cmd.SetGlobalVector("_MainLightColor", passData.lightColor);
            cmd.SetGlobalVector("_MainLightPosition", passData.lightDirection);
        }

        private static void SetGlobalLightProperties(CommandBuffer cmd, Vector3 lightDirection, Vector4 lightColor)
        {
            cmd.SetGlobalVector("_LightDirection", lightDirection);
            cmd.SetGlobalVector("_MainLightColor", lightColor);
            cmd.SetGlobalVector("_MainLightPosition", lightDirection);
        }
    }
}
