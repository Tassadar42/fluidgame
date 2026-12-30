using System;
using System.IO;
using System.Linq;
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

    /// So many of them in the whole world, `perArea` is not used.
    [Serializable] public class Pocket : Ore { public int count; }
    /// Rock with a liquid in it, for wells. `perCube`: cubes of liquid in one cube of it, `refill`: how many come back a second.
    [Serializable] public class DepositKind : Pocket { public string liquid = ""; public float perCube = 1f, refill; [NonSerialized] public int fluid; }
    /// A layer of rock: from `depth` down to the next one, its top `wave` cubes higher and lower here and there.
    [Serializable] public class Stratum { public string material = ""; public int depth; public float wave; [NonSerialized] public int mat; }
    /// Pools of lava in a shell of basalt, one somewhere in each of `count` equal parts of the world.
    [Serializable] public class Lava { public int count, minDepth = 130, maxDepth = 420, minWidth = 40, maxWidth = 64; }
    [Serializable] public class Caves { public int crust; public float gaps = 0.1f; }
    /// `size`: of a rich vein, times that of an ordinary one. `except`: ores that have no rich veins, all of theirs are ordinary.
    [Serializable] public class Rich { public float every; public int yield = 1; public float size = 1f; public string[] except = new string[0]; [NonSerialized] public int[] exceptMats = new int[0]; }
    [Serializable] public class Lakes { public int count, minWidth = 90, maxWidth = 150, minDepth = 10, maxDepth = 15, sand = 2; }
    /// `rate`: cubes a second, `aura`: cubes around in which water dries up `drying` times as fast, `ground`: cubes it has to hang on to.
    [Serializable] public class Springs { public float rate = 0.5f, aura = 60, drying = 0.1f; public int ground = 400; }
    [Serializable] public class Rain { public float firstMinutes = 30, everyMinutes, minSeconds = 20, maxSeconds = 40, width = 450, depth = 1.5f; public Storm storm = new Storm(); }
    [Serializable] public class Storm { public float chance = 0.1f; public int skipFirst = 5, strikesMin = 2, strikesMax = 5; public float heat = 4000, degrees = 1400, radius = 4.5f, reach = 60, metal = 15; }
    [Serializable] public class Evaporation { public float puddleMinutes = 5, fromDegrees = 10, shallowCubes = 2; }
    [Serializable] public class Ground { public float cubesPerDegree = 2, deepDegrees = 8; }

    public int seed;                     // 0: every new world is another one
    public Ore[] ores = new Ore[0];
    public DepositKind[] deposits = new DepositKind[0];
    public Pocket[] pockets = new Pocket[0];
    public Stratum[] strata = new Stratum[0];
    public Caves caves = new Caves();
    public Rich rich = new Rich();
    public Lakes lakes = new Lakes();
    public Lava lava = new Lava();
    public Springs springs = new Springs();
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
            foreach (var s in c.strata) s.mat = IdOf(s.material);
            c.rich.exceptMats = c.rich.except.Select(IdOf).ToArray();
            foreach (var o in c.ores.Concat(c.deposits).Concat(c.pockets))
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
