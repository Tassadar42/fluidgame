using System;
using System.IO;
using UnityEngine;

/// What the world is made of: StreamingAssets/world.json, read at start and on every new world, so it can be tuned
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

    /// Rock with a liquid in it, for wells. `perCube`: cubes of liquid in one cube of it, `refill`: how many come back a second.
    [Serializable] public class DepositKind : Ore { public string liquid = ""; public int count; public float perCube = 1f, refill; [NonSerialized] public int fluid; }
    [Serializable] public class Rich { public int every, yield = 1; }
    [Serializable] public class Lakes { public int count, minWidth = 90, maxWidth = 150, minDepth = 10, maxDepth = 15; }
    [Serializable] public class Rain { public float everyMinutes, minSeconds = 20, maxSeconds = 40, width = 450, depth = 1.5f; public Storm storm = new Storm(); }
    [Serializable] public class Storm { public float chance = 0.1f; public int skipFirst = 5, strikesMin = 2, strikesMax = 5; public float heat = 4000, degrees = 1400, radius = 4.5f, reach = 60, metal = 15; }
    [Serializable] public class Evaporation { public float puddleMinutes = 5, fromDegrees = 10, shallowCubes = 2; }
    [Serializable] public class Ground { public float cubesPerDegree = 2, deepDegrees = 8; }

    public int seed;
    public Ore[] ores = new Ore[0];
    public DepositKind[] deposits = new DepositKind[0];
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
            int IdOf(string name) => (int)(typeof(Mat).GetField(name) ?? throw new Exception($"нет материала «{name}» (имена — в Mat, Materials.cs)")).GetRawConstantValue();
            foreach (var d in c.deposits) d.fluid = IdOf(d.liquid);
            foreach (var o in System.Linq.Enumerable.Concat(c.ores, c.deposits))
            {
                o.mat = IdOf(o.material);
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
