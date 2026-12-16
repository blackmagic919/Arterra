using Arterra.Data.Structure.Jigsaw;
using UnityEngine;

[AddComponentMenu("Arterra/Jigsaw Bitmap Baker")]
public sealed class JigsawBitmapBaker : MonoBehaviour {
    [SerializeField] private JigsawSystem system;

    public JigsawSystem System => system;
}
