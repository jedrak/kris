using System.Collections.Generic;
using UnityEngine;

/// <summary>A world: an ordered list of levels, played one after another.</summary>
[CreateAssetMenu(fileName = "World", menuName = "Kris/WorldData")]
public class WorldData : ScriptableObject
{
    [Tooltip("Name shown in the game.")]
    public string Title;
    [TextArea(2, 4)]
    public string Description;
    public List<LevelData> Levels = new List<LevelData>();

    public string DisplayName => string.IsNullOrWhiteSpace(Title) ? name : Title;
}
