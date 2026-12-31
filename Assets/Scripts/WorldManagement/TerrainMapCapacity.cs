using System;
using System.Collections.Generic;
using Arterra.Engine.Terrain;

namespace Arterra.Core.Storage {
    internal static class TerrainMapCapacity {
        private readonly struct Slice {
            internal readonly int Gap;
            internal readonly int Children;

            internal Slice(int gap, int children) {
                Gap = gap;
                Children = children;
            }
        }

        private sealed class AxisProfile {
            internal readonly int RootCount;
            internal readonly Slice[][] Layers;

            internal AxisProfile(int rootCount, Slice[][] layers) {
                RootCount = rootCount;
                Layers = layers;
            }
        }

        // A split adds the number of its children intersecting the cache, minus the parent.
        // Group viewer phases with identical one-dimensional profiles before combining the axes.
        internal static int GetMaxMaps(int depth, int balance, int radius, int chunkSize, int cacheRadius) {
            int rootSize = checked(chunkSize * (1 << depth));
            int offset = balance == 1 ? rootSize / 2 : 0;
            int seed = checked(2 * chunkSize);
            int threshold = checked(radius * chunkSize + (seed >> (balance - 1)));
            int phaseCount = 1 << depth;
            // For centered samples, reflecting an axis gives the same child counts and gaps.
            if (chunkSize % 2 == 0 && phaseCount > 1) phaseCount /= 2;
            var profiles = new List<AxisProfile>();

            for (int phase = 0; phase < phaseCount; phase++) {
                int viewer = phase * chunkSize + chunkSize / 2;
                int low = (phase - cacheRadius) * chunkSize;
                int high = (phase + cacheRadius + 1) * chunkSize;
                int rootCount = 1 + (Align(high - 1, rootSize, offset) - Align(low, rootSize, offset)) / rootSize;
                int seedMin = Align(viewer - threshold, seed, offset);
                int seedMax = Align(viewer + threshold - 1, seed, offset) + seed;
                var layers = new Slice[depth][];

                for (int layer = 0; layer < depth; layer++) {
                    int size = seed << layer;
                    int half = size / 2;
                    var slices = new List<Slice>();
                    int stride = size >> balance;
                    int reach = 0;
                    for (int step = stride; step >= seed; step >>= balance) reach += step;

                    if (threshold > 0) {
                        int start = Align(Math.Max(low, seedMin - reach), size, offset);
                        int end = Math.Min(high, seedMax + reach);
                        for (int origin = start; origin < end; origin += size) {
                            int gap = Math.Max(seedMin - (origin + size), origin - seedMax) + seed;
                            if (gap > reach) continue;
                            int middle = origin + half;
                            int count = (middle > low ? 1 : 0) + (middle < high ? 1 : 0);
                            slices.Add(new Slice(Math.Max(0, gap), count));
                        }
                    }
                    slices.Sort((left, right) => left.Gap != right.Gap
                        ? left.Gap.CompareTo(right.Gap) : left.Children.CompareTo(right.Children));
                    layers[layer] = slices.ToArray();
                }

                var profile = new AxisProfile(rootCount, layers);
                if (!profiles.Exists(other => SameProfile(profile, other))) profiles.Add(profile);
            }

            int maximum = 0;
            for (int x = 0; x < profiles.Count; x++) {
                for (int y = x; y < profiles.Count; y++) {
                    for (int z = y; z < profiles.Count; z++) {
                        var a = profiles[x]; var b = profiles[y]; var c = profiles[z];
                        int total = a.RootCount * b.RootCount * c.RootCount;
                        for (int layer = 0; layer < depth; layer++) {
                            int stride = (seed << layer) >> balance;
                            foreach (var sx in a.Layers[layer])
                                foreach (var sy in b.Layers[layer])
                                    foreach (var sz in c.Layers[layer]) {
                                        int extra = sx.Children * sy.Children * sz.Children - 1;
                                        if (extra != 0 && OctreeTerrain.BalancedOctree.NeedsSplit(sx.Gap, sy.Gap, sz.Gap, stride, seed, balance))
                                            total += extra;
                                    }
                        }
                        maximum = Math.Max(maximum, total);
                    }
                }
            }
            return maximum;
        }

        private static bool SameProfile(AxisProfile left, AxisProfile right) {
            if (left.RootCount != right.RootCount) return false;
            for (int layer = 0; layer < left.Layers.Length; layer++) {
                var a = left.Layers[layer]; var b = right.Layers[layer];
                if (a.Length != b.Length) return false;
                for (int i = 0; i < a.Length; i++)
                    if (a[i].Gap != b[i].Gap || a[i].Children != b[i].Children) return false;
            }
            return true;
        }

        private static int Align(int value, int size, int offset) {
            int remainder = (value - offset) % size;
            return value - (remainder < 0 ? remainder + size : remainder);
        }

    }
}
