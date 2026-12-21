using System;
using System.Collections.Generic;
using System.Linq;
using Arterra.Configuration;
using Arterra.Editor;
using Unity.Mathematics;
using UnityEngine;

namespace Arterra.Data.Structure.Jigsaw {
    [CreateAssetMenu(menuName = "Generation/Structure/Jigsaw/System")]
    public class JigsawSystem : Category<JigsawSystem>{
        /// <summary>The names of all structures within the external <see cref="Config.GenerationSettings.Structures"/> registry that
        /// are used in the system. All entries that require references to a structure may indicate the index within
        /// this list of the name of the material in the external registry. </summary>
        public Option<List<string>> Names;
        public Option<List<JigsawStructure>> Structures;
        public Option<List<SocketClass>> SocketClassOptions = new List<SocketClass>();
        public float edgeFrequency;
        public bool cullIsolatedAnchors = false;
        // Preserve authored branch settings while linear capping is active.
        [HideInInspector] public int branchDepth = 2;
        [HideInInspector] public int branchPieceBudget = 8;

        [SerializeField, HideInInspector] private int reachabilityRadius;
        [SerializeField, HideInInspector] private uint reachabilitySignature;
        [SerializeField, HideInInspector] private byte[] reachabilityBitmap;

        public int BakedReachabilityRadius => reachabilityRadius;
        public int BakedReachabilityBytes => reachabilityBitmap?.Length ?? 0;

        internal byte[] GetReachability(int radius, uint signature, int byteCount) =>
            reachabilityRadius == radius && reachabilitySignature == signature
            && BakedReachabilityBytes == byteCount ? reachabilityBitmap : null;

        internal void SetReachability(int radius, uint signature, byte[] bitmap) {
            reachabilityRadius = radius;
            reachabilitySignature = signature;
            reachabilityBitmap = bitmap;
        }

        [Serializable]
        public struct SocketClass {
            public string Name;
            public SocketFlags Flags;
        }

        [Flags]
        public enum SocketFlags : uint {
            None = 0,
            AllowIntersections = 1u << 0
        }

        [Serializable]
        public struct JigsawStructure {
            [RegistryReference("Structures")]
            public int Structure;
            public Option<List<JigsawSocket>> Sockets;
        }

        [Serializable]
        public struct JigsawSocket {
            public string Name;
            public Facing Connection;
            public float2 UV;
            public Option<List<JigsawConnection>> Transitions;
            public enum Facing : uint {
                Left = 0, Right = 3,
                Bottom = 1, Top = 4,
                Back = 2, Forward = 5,
            }
        };

        [Serializable]
        public struct JigsawConnection {
            public string TargetName;
            public float chance;
        };

        public struct SystemStructure {
            public static int size => 5 * sizeof(uint);
            public uint structureIndex;
            public uint basePorts;
            public uint socketAtlasStart;
            public uint anchorWeightEnd;
            public uint socketFlags;
        };
    }
}
