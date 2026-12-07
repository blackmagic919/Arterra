using Arterra.Utils;
using UnityEngine;
using UnityEngine.Rendering;

namespace Arterra.Core.Storage {
    internal static class ComputeBindings {
        internal static bool SupportsDynamicTypedBindings =>
            SystemInfo.graphicsDeviceType is GraphicsDeviceType.Direct3D12
                or GraphicsDeviceType.Metal
                or GraphicsDeviceType.Vulkan;

        // The Typed entry point declares DTYPE_BINDINGS in its kernel pragma.
        internal static int FindKernel(ComputeShader shader, string kernel) =>
            shader.FindKernel(SupportsDynamicTypedBindings ? kernel + "Typed" : kernel);

        internal static void BindShared(GraphicsResourceContext context, ComputeShader shader, int kernel,
            ComputeBuffer buffer, params string[] typedBindings) {
            if (SupportsDynamicTypedBindings) {
                foreach (string binding in typedBindings)
                    context.SetBuffer(shader, kernel, binding, buffer);
            } else {
                context.SetBuffer(shader, kernel, "SharedScratch", buffer);
            }
        }

        internal static int BindCopy(GraphicsResourceContext context, ComputeShader shader, string name,
            ComputeBuffer source, ComputeBuffer destination) {
            if (!SupportsDynamicTypedBindings && ReferenceEquals(source, destination)) {
                int inPlaceKernel = shader.FindKernel(name + "InPlace");
                context.SetBuffer(shader, inPlaceKernel, "CopyScratch", source);
                return inPlaceKernel;
            }

            int kernel = shader.FindKernel(name);
            context.SetBuffer(shader, kernel, ShaderIDProps.Source, source);
            context.SetBuffer(shader, kernel, ShaderIDProps.Destination, destination);
            return kernel;
        }
    }
}
