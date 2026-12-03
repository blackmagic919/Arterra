using UnityEngine;
using Arterra.Configuration;
using Arterra.Data.Structure.Jigsaw;

namespace Arterra.Data.Structure{
/// <summary>
/// A collection of settings that describe how structures are generated. 
/// Any terrain not generated through noise-based generation should be created 
/// through a structure. See <seealso href="https://blackmagic919.github.io/AboutMe/2024/06/08/Structure%20Planning/">
/// here</seealso> for more information.
/// </summary>
[CreateAssetMenu(menuName = "Generation/Structure/Structure Settings")]
public class Generation : ScriptableObject
{
    private const int DefaultStructureGridSize = 16;

    /// <summary> Side length of each structure sampling cell in grid units. </summary>
    [Min(1)]
    [UISetting(Message = "Sets the side length of a structure sampling cell in grid units")]
    public int StructureGridSize = DefaultStructureGridSize;

    internal int EffectiveGridSize => StructureGridSize > 0 ? StructureGridSize : DefaultStructureGridSize;
    /// <summary>
    /// A registry containing all structures that can be generated. 
    /// The number of structures that can be generated is limited by this registry.
    /// See <see cref="StructureData"/> for more info.
    /// </summary>
    public Catalogue<StructureData> StructureDictionary;
    /// <summary> A registry containing all structure systems that can be generated.
    /// Jigsaw systems can be used to dynamic groups of structures for
    /// labyrinths, villages, ruins or mazes. </summary>
    public Catalogue<JigsawSystem> SystemDictionary;
    /// <summary> Settings controlling how structure systems are generated./ </summary>
    public Option<StructureSystem> StructureSystemSettings;
    /// <summary>
    /// Number of placement attempts per structure generation region
    /// Each fixed structure sampling cell receives a proportional share.
    /// </summary>
    [UISetting(Message = "Describes How Dense & Large Structures Generate At the Cost of Performance")]
    public int StructureChecksPerChunk;
    /// <summary>
    /// How quickly the amount of structure checks falls off with the size of the structure. The size of a structure
    /// is categorized by <see cref="StructureData.Settings.GetMinimumLOD"/>, which reflects the size in structure sampling cells
    /// of the largest side-length of the structure. See <see href="https://blackmagic919.github.io/AboutMe/2024/06/08/Structure%20Planning/"> 
    /// here </see> for more information.
    /// </summary>
    [Range(1, 5)]
    public float LoDFalloff;
    /// <summary>
    /// The maximum LoD that a structure can generate from. The LoD of a structure is determined by <see cref="StructureData.Settings.GetMinimumLOD"/>.
    /// The largest supported side length is ((maxLoD + 1) * StructureGridSize) - 1 grid units.
    /// </summary>
    public int maxLoD;
}}
