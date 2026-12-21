using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Which levels the player has passed, saved between sessions in PlayerPrefs.
/// Levels are remembered by their LevelData asset name, so renaming a level asset forgets that it was passed.
/// </summary>
public static class LevelProgress
{
    private const string PrefsKey = "Kris.Progress.Passed";
    private static HashSet<string> s_Passed;

    private static HashSet<string> Passed
    {
        get
        {
            if (s_Passed == null)
                s_Passed = new HashSet<string>(PlayerPrefs.GetString(PrefsKey, string.Empty)
                    .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
            return s_Passed;
        }
    }

    public static bool IsPassed(string levelKey) => !string.IsNullOrEmpty(levelKey) && Passed.Contains(levelKey);

    public static void MarkPassed(string levelKey)
    {
        if (string.IsNullOrEmpty(levelKey) || !Passed.Add(levelKey)) return;
        Save();
    }

    /// <summary>Forgets every passed level, so only the first level is open again.</summary>
    public static void ResetAll()
    {
        Passed.Clear();
        Save();
    }

    private static void Save()
    {
        PlayerPrefs.SetString(PrefsKey, string.Join("\n", Passed));
        PlayerPrefs.Save();
    }
}
