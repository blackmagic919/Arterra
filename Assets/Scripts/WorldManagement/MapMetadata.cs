using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;

namespace Arterra.Core.Storage {
    public readonly struct MaterialMetaContext {
        public readonly int3 GCoord;
        public readonly MapData VoxelData;

        internal MaterialMetaContext(int3 coord, MapData voxelData) {
            GCoord = coord;
            VoxelData = voxelData;
        }
    }

    /// <summary>Typed metadata at one voxel. Set and Remove return a new snapshot.</summary>
    public readonly struct MapMetadata {
        private readonly Entry[] entries;
        private readonly List<IDisposable> resources;
        internal Entry[] Entries => entries ?? Array.Empty<Entry>();
        public int Count => entries?.Length ?? 0;

        internal MapMetadata(Entry[] entries, List<IDisposable> resources = null) {
            this.entries = entries;
            this.resources = resources;
        }

        [Serializable]
        public struct Entry {
            public object Value;

            public Entry(object value) {
                Value = value;
            }
        }

        // Preserve the array representation used by saves and network messages.
        internal static MapMetadata Normalize(object value) => value switch {
            null => default,
            MapMetadata metadata => metadata,
            Entry[] entries => new(entries),
            _ => new(new[] { new Entry(value) })
        };

        public bool TryGet<T>(out T value) {
            foreach (var entry in Entries) {
                if (entry.Value is T result) {
                    value = result;
                    return true;
                }
            }
            value = default;
            return false;
        }

        public MapMetadata Set<T>(T value) {
            if (value == null) return Remove<T>();
            Type type = value.GetType();
            return new(Entries.Where(entry => entry.Value?.GetType() != type)
                .Append(new Entry(value)).ToArray(), resources);
        }

        public MapMetadata Remove<T>() {
            return new(Entries.Where(entry => !(entry.Value is T)).ToArray(), resources);
        }

        /// <summary>Registers a local resource for the chunk to dispose when the metadata is replaced or unloaded.</summary>
        public MapMetadata TrackResource(IDisposable resource) {
            var tracked = resources ?? new List<IDisposable>();
            tracked.Add(resource);
            return new(entries, tracked);
        }

        internal MapMetadata DetachResources(out List<IDisposable> tracked) {
            tracked = resources;
            return new(entries);
        }
    }
}
