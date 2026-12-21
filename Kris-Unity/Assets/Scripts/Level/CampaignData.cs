using System.Collections.Generic;
using UnityEngine;

/// <summary>The whole game: an ordered list of worlds. Finishing the last level of a world moves on to the next world.</summary>
[CreateAssetMenu(fileName = "Campaign", menuName = "Kris/CampaignData")]
public class CampaignData : ScriptableObject
{
    public List<WorldData> Worlds = new List<WorldData>();
}
