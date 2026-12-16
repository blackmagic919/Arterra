using System;
using System.Collections.Generic;
using Unity.Mathematics;

internal sealed class JigsawReachability {
    private const int FaceCount = 6;
    private const int BakeVersion = 4;
    // Zero is unreachable. Positive ranks store the piece count plus one, saturated at 15.
    private const int MaxRank = 15;
    private static readonly int[] YawFaces = { 5, 1, 0, 2, 4, 3 };

    private static readonly int[] YawPairs = BuildYawPairs();

    private readonly int side;
    private readonly int volume;
    private readonly HashSet<int4>[] incomingMoves = new HashSet<int4>[FaceCount];

    public int ByteCount { get; }

    public JigsawReachability(int connectionDistance) {
        if (connectionDistance < 1)
            throw new ArgumentOutOfRangeException(nameof(connectionDistance), "Connection distance must be positive.");

        checked {
            side = connectionDistance;
            volume = side * side * side;
            ByteCount = (FaceCount * FaceCount * volume + 1) / 2;
        }

        for (int face = 0; face < FaceCount; face++)
            incomingMoves[face] = new HashSet<int4>();
    }

    public void AddTransition(int from, int to, int3 delta) {
        if (math.all(delta == 0) || math.any(math.abs(delta) > 2 * (side - 1)))
            return;

        // Lookup frames can yaw even when an individual piece cannot. Keeping the
        // yaw orbit makes the bitmap a safe superset for those restricted pieces.
        for (int yaw = 0; yaw < 4; yaw++) {
            incomingMoves[to].Add(new int4(delta, from));
            delta = new int3(delta.z, delta.y, -delta.x);
            from = YawFaces[from];
            to = YawFaces[to];
        }
    }

    public uint Signature {
        get {
            uint hash = Mix(2166136261u, BakeVersion);
            foreach (HashSet<int4> list in incomingMoves) {
                int4[] sorted = new int4[list.Count];
                list.CopyTo(sorted);
                Array.Sort(sorted, CompareMoves);
                hash = Mix(hash, list.Count);
                foreach (int4 move in sorted) {
                    hash = Mix(hash, move.x);
                    hash = Mix(hash, move.y);
                    hash = Mix(hash, move.z);
                    hash = Mix(hash, move.w);
                }
            }
            return hash;
        }
    }

    private static uint Mix(uint hash, int value) => unchecked((hash ^ (uint)value) * 16777619u);

    private static int CompareMoves(int4 a, int4 b) {
        int comparison = a.x.CompareTo(b.x);
        if (comparison == 0) comparison = a.y.CompareTo(b.y);
        if (comparison == 0) comparison = a.z.CompareTo(b.z);
        return comparison == 0 ? a.w.CompareTo(b.w) : comparison;
    }

    public byte[] Bake() {
        byte[] bitmap = new byte[ByteCount];
        int4[][] transitions = new int4[FaceCount][];
        for (int face = 0; face < FaceCount; face++) {
            transitions[face] = new int4[incomingMoves[face].Count];
            incomingMoves[face].CopyTo(transitions[face]);
        }

        Queue<int> frontier = new();
        for (int face = 0; face < FaceCount; face++) {
            int pair = face * FaceCount + (face + 3) % FaceCount;
            MarkReachable(bitmap, frontier, Index(int3.zero, pair), 1);
        }

        // Breadth-first from compatible docks discovers each minimum piece count first.
        // Keep visiting predecessors after ranks saturate to preserve reachability.
        while (frontier.TryDequeue(out int entry)) {
            int rank = (bitmap[entry >> 1] >> ((entry & 1) * 4)) & MaxRank;
            int nextRank = math.min(rank + 1, MaxRank);
            int pair = entry / volume;
            int start = pair / FaceCount;
            int end = pair % FaceCount;
            int position = entry % volume;
            int column = position / side;
            int3 gap = new(column / side, column % side, position % side);
            int distance = SquaredDistance(gap);

            foreach (int4 move in transitions[start])
                MarkPredecessor(bitmap, frontier, gap + move.xyz, move.w * FaceCount + end, distance, nextRank);
            foreach (int4 move in transitions[end])
                MarkPredecessor(bitmap, frontier, gap - move.xyz, start * FaceCount + move.w, distance, nextRank);
        }
        return bitmap;
    }

    private void MarkPredecessor(byte[] bitmap, Queue<int> frontier, int3 gap, int pair, int distance, int rank) {
        if (math.any(math.abs(gap) >= side) || SquaredDistance(gap) <= distance)
            return;

        MarkReachable(bitmap, frontier, Index(gap, pair), rank);
    }

    private static void MarkReachable(byte[] bitmap, Queue<int> frontier, int entry, int rank) {
        int index = entry >> 1;
        int shift = (entry & 1) * 4;
        int mask = MaxRank << shift;
        if ((bitmap[index] & mask) != 0)
            return;

        bitmap[index] |= (byte)(rank << shift);
        frontier.Enqueue(entry);
    }

    private static int SquaredDistance(int3 gap) => gap.x * gap.x + gap.y * gap.y + gap.z * gap.z;

    private int Index(int3 gap, int pair) {
        // Either tip can advance, so swapping them also preserves reachability.
        int swappedPair = pair % FaceCount * FaceCount + pair / FaceCount;
        if (gap.y < 0)
            return YawIndex(-gap, swappedPair);

        int index = YawIndex(gap, pair);
        return gap.y == 0 ? math.min(index, YawIndex(-gap, swappedPair)) : index;
    }

    private int YawIndex(int3 gap, int pair) {
        // Fold X/Z by yaw. Use the positive Z edge for
        // horizontal axes and the lowest rotated facing pair for vertical gaps.
        int rotations = pair * 4;
        int x = gap.x;
        int z = gap.z;
        if (x == 0 && z == 0) {
            pair = math.min(math.min(YawPairs[rotations], YawPairs[rotations + 1]),
                            math.min(YawPairs[rotations + 2], YawPairs[rotations + 3]));
        } else if (x < 0 && z >= 0) {
            pair = YawPairs[rotations + 1];
            gap.x = z;
            gap.z = -x;
        } else if (x <= 0 && z < 0) {
            pair = YawPairs[rotations + 2];
            gap.x = -x;
            gap.z = -z;
        } else if (x > 0 && z <= 0) {
            pair = YawPairs[rotations + 3];
            gap.x = -z;
            gap.z = x;
        }

        return ((pair * side + gap.x) * side + gap.y) * side + gap.z;
    }

    private static int[] BuildYawPairs() {
        int[] pairs = new int[FaceCount * FaceCount * 4];
        for (int start = 0; start < FaceCount; start++)
        for (int end = 0; end < FaceCount; end++) {
            int a = start;
            int b = end;
            int offset = (start * FaceCount + end) * 4;
            for (int yaw = 0; yaw < 4; yaw++) {
                pairs[offset + yaw] = a * FaceCount + b;
                a = YawFaces[a];
                b = YawFaces[b];
            }
        }
        return pairs;
    }
}
