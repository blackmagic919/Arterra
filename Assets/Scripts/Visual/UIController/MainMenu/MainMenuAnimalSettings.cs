using UnityEngine;

namespace Arterra.GamePlay.UI {
    [CreateAssetMenu(menuName = "Arterra/Main Menu/Animal Events")]
    public class MainMenuAnimalSettings : ScriptableObject {
        public Material vertexColorMaterial;
        public Material textureMaterial;
        public MainMenuAnimals.AnimalSet[] sets;
    }
}
