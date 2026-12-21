using Arterra.Utils;
using UnityEngine;

namespace Arterra.Core.Storage {
    internal static class ComputeBindings {
        internal static int BindCopy(GraphicsResourceContext context, ComputeShader shader, string name,
            ComputeBuffer source, ComputeBuffer destination) {
            if (ReferenceEquals(source, destination)) {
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
