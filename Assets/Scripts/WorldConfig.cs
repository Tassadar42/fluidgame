using System;
using System.IO;
using UnityEngine;

/// What the world is made of: StreamingAssets/world.json, read at start and on every reset (F5), so it can be tuned
/// without a build. Lengths are in cubes, depths count down from the surface right above. The file explains its fields.
[Serializable]
public class WorldConfig
{
    [Serializable]
    public class Ore
    {
        public string material = "";
        public int minDepth, maxDepth, minSize = 60, maxSize = 200;
        public float perArea, topBias = 1f, flatness = 1f;
        [NonSerialized] public int mat;      // `material` as an id
    }

    [Serializable] public class Rich { public int every, yield = 1; }
    [Serializable] public class Lakes { public int count, minWidth = 90, maxWidth = 150, minDepth = 10, maxDepth = 15; }
    [Serializable] public class Rain { public float everyMinutes, minSeconds = 20, maxSeconds = 40, width = 450, depth = 1.5f; }
    [Serializable] public class Evaporation { public float puddleMinutes = 5, fromDegrees = 10, shallowCubes = 2; }
    [Serializable] public class Ground { public float cubesPerDegree = 2, deepDegrees = 8; }

    public int seed;
    public Ore[] ores = new Ore[0];
    public Rich rich = new Rich();
    public Lakes lakes = new Lakes();
    public Rain rain = new Rain();
    public Evaporation evaporation = new Evaporation();
    public Ground ground = new Ground();

    public static WorldConfig Current { get; private set; } = new WorldConfig();
    static string text;

    static string FilePath => Path.Combine(Application.streamingAssetsPath, "world.json");

    /// Reads the file again; true if it changed. A file that is missing or broken leaves the last good settings (at first
    /// start: a world without ores, lakes and rain) and says so in the log.
    public static bool Reload()
    {
        try
        {
            string now = File.ReadAllText(FilePath);
            if (now == text) return false;
            var c = JsonUtility.FromJson<WorldConfig>(now);
            foreach (var o in c.ores)
            {
                var id = typeof(Mat).GetField(o.material);
                if (id == null) throw new Exception($"нет материала «{o.material}» (имена — в Mat, Materials.cs)");
                o.mat = (int)id.GetRawConstantValue();
                o.minSize = Mathf.Max(1, o.minSize);
                o.maxSize = Mathf.Max(o.minSize, o.maxSize);
            }
            Current = c;
            text = now;
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError($"world.json: {e.Message}");
            return false;
        }
    }
}
