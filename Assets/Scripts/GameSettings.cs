using System;
using System.IO;
using UnityEngine;

/// What the player has set for all worlds: a small JSON file next to the saves. Autotests neither read nor write it.
[Serializable]
public class GameSettings
{
    public float volume = 0.6f;
    public float uiScale = 1f;
    public bool autoSlow = true;          // drop from x3 / x2 when the frame rate falls
    public bool guide = true;             // the list of first steps
    public bool tips = true;              // the card of the block under the cursor
    public int autosaveMinutes = 5;       // 0: off
    public bool softFlashes;              // lightning without a bright flash, the fire alarm and the log without blinking

    public static GameSettings Current { get; private set; } = new GameSettings();
    static bool keep;

    static string FilePath => Path.Combine(Application.persistentDataPath, "settings.json");

    public static void Load()
    {
        keep = true;
        try { if (File.Exists(FilePath)) Current = JsonUtility.FromJson<GameSettings>(File.ReadAllText(FilePath)) ?? new GameSettings(); }
        catch (Exception e) { Debug.LogWarning($"settings.json: {e.Message}"); Current = new GameSettings(); }
        Current.volume = Mathf.Clamp01(Current.volume);
        Current.uiScale = Mathf.Clamp(Current.uiScale, 1f, 2f);
    }

    public static void Save()
    {
        if (!keep) return;
        try { File.WriteAllText(FilePath, JsonUtility.ToJson(Current, true)); }
        catch (Exception e) { Debug.LogWarning($"settings.json: {e.Message}"); }
    }
}
