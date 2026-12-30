using System;
using System.Collections.Generic;
using UnityEngine;

/// A building that is ordered but not paid for yet. It is only a plan: nothing stands in the world until all
/// of its price has arrived, then `finish` builds it.
public class Site
{
    public string name;
    public int item, need, have;          // price: `need` pieces of the loose material `item`...
    public int also, alsoNeed, alsoHave;  // ...and of a second one, which may be a liquid (cubes)
    public int drops;                     // of a liquid: particles that have come
    public RectInt cubes;                 // footprint
    public Func<int, int, bool> cell;     // what of the footprint it fills (local cubes), for the drawing
    public Vector2 wheelCenter;           // turbine: a disc instead of tiles
    public float wheelRadius;
    public bool behind;                   // a lamp: hangs on the back wall, in nobody's way
    public bool half;                     // a replacement that keeps the second thing of its price
    public bool replaces;                 // rebuilds something that already stands here
    public Func<bool> alive;              // false: what it was to replace is gone
    public Func<bool> ready;              // paid for, but what it is fixed to does not stand yet
    public Action finish, cancel;
    public (Vector2Int, Vector2Int)? ends;   // of a pipe
    public Vector2? clamp, clamp2;        // where wires will be fixed to it (PowerSystem)
    public Action<Color> sketch;          // draws the plan instead of the cubes

    // undoing (Undo.cs)
    public bool done;                     // it stands
    public Action revert;                 // takes it down again
    public Func<string> stuck;            // why that is not possible now (null: it is)
    public List<CubeEdit> edits;          // cubes to put back as they were

    public RectInt lane;                  // launcher: the way of its shot, nothing may be built there (empty: none)
    public Vector2? spill;                // where its loose things go instead of right above it

    // saving: what BuildUI.Read needs to give the same order again (null: whoever made the site makes it again)
    public BuildUI.OrderKind order;
    public Action<SaveWriter> write;

    public bool IsWheel => wheelRadius > 0f;
    public Vector2 Center => IsWheel ? wheelCenter : cubes.center * FluidSim.Cube;
    /// Middle of the space right above it: loose things put there do not end up inside.
    public Vector2 Above => spill ?? (IsWheel ? wheelCenter : new Vector2(cubes.center.x, cubes.yMax + 2f) * FluidSim.Cube);
    public bool Has(int x, int y) => !IsWheel && cubes.Contains(new Vector2Int(x, y)) && cell(x - cubes.x, y - cubes.y);
    public string Progress => $"{MaterialDB.Names[item]} {have}/{need}" + (alsoNeed > 0 ? $", {MaterialDB.Names[also]} {alsoHave}/{alsoNeed}" : "");
    public int Need => need + alsoNeed;
    public int Have => have + alsoHave;
    public bool Paid => have >= need && alsoHave >= alsoNeed;
    /// Pieces of a material it still waits for.
    public int Lacks(int mat) => mat == item ? need - have : alsoNeed > 0 && mat == also ? alsoNeed - alsoHave : 0;
    public bool Takes(int mat) => mat == item || (alsoNeed > 0 && mat == also);
    public void Put(int mat, int n) { if (mat == item) have += n; else alsoHave += n; }

    // ---- a liquid is not kept in storages: it comes by the hook or through a pipe that ends at the site (PipeSystem.Rebuild)
    /// Its price has a liquid in it.
    public bool Wet => alsoNeed > 0 && MaterialDB.IsLiquid(also);
    FluidPort tap;
    public FluidPort Tap
    {
        get
        {
            tap ??= new FluidPort { at = cubes.position, name = name };
            tap.mask = 1ul << also;
            tap.cap = Room;
            return tap;
        }
    }
    /// Particles it still waits for.
    public int Room => Wet ? Mathf.Max(0, Mathf.CeilToInt(alsoNeed * FluidSim.PartPerCube) - drops) : 0;
    /// Returns how many of the particles it took.
    public int Pour(int parts)
    {
        int take = Mathf.Min(parts, Room);
        drops += take;
        alsoHave = Room == 0 ? alsoNeed : Mathf.FloorToInt(drops / FluidSim.PartPerCube);
        return take;
    }
    /// What the pipe has brought since the last time.
    public void Drain()
    {
        if (!Wet) return;
        Pour(Tap.tank.Total);
        tap.tank.Clear();
        tap.cap = Room;
    }
    /// A pipe that ends here, its edges included, feeds the site.
    public bool Drinks(Vector2Int at) => Wet && Touches(cubes, at);
    public static bool Touches(RectInt r, Vector2Int at) => at.x >= r.xMin && at.x <= r.xMax && at.y >= r.yMin && at.y <= r.yMax;
}

/// Building sites. What a building costs comes from the storages by itself, as far as they have it; the rest is
/// brought with the grab hook and dropped onto the site. A site keeps drawing on the storages while it waits.
public class ConstructionSystem
{
    const float PullInterval = 0.25f;

    public readonly List<Site> List = new List<Site>();
    readonly MachineSystem machines;
    float nextPull;

    /// Changes when the world is cleared: read-backs asked for before that are dropped.
    public int Generation { get; private set; }

    public ConstructionSystem(MachineSystem machines) { this.machines = machines; }

    public void Clear() { List.Clear(); Generation++; }

    /// Orders a building: built at once if it is free or the storages can pay for all of it.
    public void Start(Site s, bool free)
    {
        if (free || s.Need <= 0) { s.done = true; s.finish(); return; }
        List.Add(s);
        Pull(s);
    }

    void Pull(Site s)
    {
        s.have += machines.TakeFromStorages(s.item, s.need - s.have);
        if (s.Wet) s.Drain();
        else if (s.alsoNeed > 0) s.alsoHave += machines.TakeFromStorages(s.also, s.alsoNeed - s.alsoHave);
        if (s.Paid && (s.ready == null || s.ready())) Finish(s);
    }

    /// The hook pours a liquid over a site: how many of the particles it took.
    public int Pour(Site s, int parts)
    {
        int used = s.Pour(parts);
        Pull(s);
        return used;
    }

    void Finish(Site s)
    {
        List.Remove(s);
        s.done = true;
        s.finish();
    }

    /// Gives up a site: what was brought goes back to the storages or falls out (MachineSystem.Refund).
    public void Cancel(Site s)
    {
        if (!List.Remove(s)) return;
        Return(s);
        s.cancel?.Invoke();
    }

    /// Everything that was brought goes back.
    public void Return(Site s)
    {
        machines.Refund(s.Above, s.item, s.have);
        if (!s.Wet) { machines.Refund(s.Above, s.also, s.alsoHave); return; }
        s.Drain();
        var back = new Fluid();             // it has not set yet
        back.Put(s.also, s.drops, 20f);
        s.drops = s.alsoHave = 0;
        machines.Pour(s.Above, back);
    }

    /// The hook brings `count` pieces of `mat` to a site. What it does not need goes on to sites of the same
    /// material touching it (a belt laid in one stroke is a row of sites). Returns how many were used.
    public int Deliver(Site first, int mat, int count)
    {
        int left = count;
        var queue = new Queue<Site>();
        var seen = new HashSet<Site> { first };
        queue.Enqueue(first);
        while (queue.Count > 0 && left > 0)
        {
            var s = queue.Dequeue();
            if (!s.Takes(mat)) continue;
            foreach (var o in List)
                if (!s.IsWheel && !o.IsWheel && Touch(s.cubes, o.cubes) && seen.Add(o)) queue.Enqueue(o);
            int take = Mathf.Min(left, s.Lacks(mat));
            s.Put(mat, take);
            left -= take;
            if (s.Paid && (s.ready == null || s.ready())) Finish(s);
        }
        return count - left;
    }

    static bool Touch(RectInt a, RectInt b) => a.xMin <= b.xMax && b.xMin <= a.xMax && a.yMin <= b.yMax && b.yMin <= a.yMax;

    /// A site fills a cube of the rectangle / this cube.
    public bool Overlaps(RectInt r) => List.Exists(s =>
    {
        if (s.IsWheel || s.behind || !s.cubes.Overlaps(r)) return false;
        for (int y = Mathf.Max(r.yMin, s.cubes.yMin); y < Mathf.Min(r.yMax, s.cubes.yMax); y++)
        for (int x = Mathf.Max(r.xMin, s.cubes.xMin); x < Mathf.Min(r.xMax, s.cubes.xMax); x++) if (s.Has(x, y)) return true;
        return false;
    });

    public bool Covers(Vector2Int cube) => List.Exists(s => !s.behind && s.Has(cube.x, cube.y));

    public Site At(Vector2 world)
    {
        var q = BuildUI.CubeAt(world);    // neighbours on a slope overlap with their corners: the one that fills the cube goes first
        return List.Find(s => s.Has(q.x, q.y)) ?? List.Find(s => s.IsWheel ? Vector2.Distance(s.wheelCenter, world) < s.wheelRadius : Reach(s.cubes).Contains(q));
    }

    /// Flat things (a belt is one cube high) are hard to hit: the space right above them counts too.
    static RectInt Reach(RectInt r) => new RectInt(r.x, r.y, r.width, Mathf.Max(r.height, BuildCatalog.N));

    public void Update()
    {
        if (List.Count == 0 || Time.time < nextPull) return;
        nextPull = Time.time + PullInterval;
        foreach (var s in List.ToArray())     // oldest first
        {
            if (!List.Contains(s)) continue;
            if (s.alive != null && !s.alive()) Cancel(s);
            else Pull(s);
        }
    }

    // ------------------------------------------------------------ drawing (OnGUI, after Gfx.SetView)
    static readonly Color Plan = new Color(0.35f, 0.65f, 1f, 0.38f), Edge = new Color(0.6f, 0.82f, 1f, 0.9f), Bar = new Color(1f, 0.8f, 0.3f, 0.95f);
    GUIStyle center;

    public void Draw(Site hover, GUIStyle small)
    {
        if (center == null) center = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
        var screen = new Rect(0, 0, Screen.width, Screen.height);
        foreach (var s in List)
        {
            var r = GuiRect(s);
            if (!r.Overlaps(screen)) continue;
            if (s.sketch != null) s.sketch(Plan);
            else if (s.IsWheel) DrawWheel(s);
            else DrawPlan(s);
            Gfx.Frame(r, s == hover ? new Color(1f, 0.8f, 0.35f) : Edge, s == hover ? 2f : 1f);
            // progress: a bar along the bottom, the count in the middle
            float h = Mathf.Max(3f, Gfx.Ppc * 0.8f);
            Gfx.Fill(new Rect(r.x, r.yMax - h, r.width, h), new Color(0, 0, 0, 0.6f));
            Gfx.Fill(new Rect(r.x, r.yMax - h, r.width * s.Have / Mathf.Max(1, s.Need), h), Bar);
            string txt = r.width > 130f ? s.Progress : $"{s.Have}/{s.Need}";
            float w = center.CalcSize(new GUIContent(txt)).x;
            if (w > r.width + 8f) continue;
            var tr = new Rect(r.center.x - w * 0.5f, r.center.y - 9f, w, 18f);
            Gfx.Fill(new Rect(tr.x - 3, tr.y + 1, w + 6, 16), new Color(0, 0, 0, 0.6f));
            GUI.Label(tr, txt, center);
        }
    }

    static Rect GuiRect(Site s)
    {
        const float T = FluidSim.Cube;
        return s.IsWheel
            ? Gfx.WorldRect(s.wheelCenter.x - s.wheelRadius, s.wheelCenter.y - s.wheelRadius, s.wheelCenter.x + s.wheelRadius, s.wheelCenter.y + s.wheelRadius)
            : Gfx.WorldRect(s.cubes.xMin * T, s.cubes.yMin * T, s.cubes.xMax * T, s.cubes.yMax * T);
    }

    /// The cubes it will fill, whole runs of a row at once.
    static void DrawPlan(Site s)
    {
        const float C = FluidSim.Cube;
        for (int y = 0; y < s.cubes.height; y++)
        for (int x = 0; x < s.cubes.width; x++)
        {
            int x0 = x;
            while (x < s.cubes.width && s.cell(x, y)) x++;
            if (x > x0) Gfx.Fill(Gfx.WorldRect((s.cubes.x + x0) * C, (s.cubes.y + y) * C, (s.cubes.x + x) * C, (s.cubes.y + y + 1) * C), Plan);
        }
    }

    static void DrawWheel(Site s)
    {
        for (int k = 0; k < 6; k++)
        {
            float a = k * Mathf.PI / 3f;
            Gfx.WorldLine(s.wheelCenter, s.wheelCenter + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * s.wheelRadius, 1.6f, Plan);
        }
    }
}

/// What the launchers send off. Limits and money are shared by all of them: every demand takes up to perMinute pieces
/// from any source (belts, the hook). Once a minute they all fire together, that pays for the cargo and starts the
/// limits anew.
public class Demand
{
    public int mat, rate, price;        // rate: pieces a minute at the start of the game
    public bool closed;                 // not bought at the start: a milestone opens it
    public int perMinute;
    public bool open;
    public int loaded;                  // lies in the launchers, waiting for the shot
    public int reserved;                // ports that were told to take one and whose result is not read yet
    public int Room => open ? Mathf.Max(0, perMinute - loaded) : 0;
}

/// Money spent in all opens up new ways to earn: a mark on the bar of the upgrades screen.
public class Milestone
{
    public int spent, mat;
    public string name, text;
    public Action<Demand> reach;        // what it does to the demand for `mat`
}

public partial class Market
{
    public const float Period = 60f;

    /// A new thing the launchers take is a new line here.
    public readonly Demand[] Demands =
    {
        new Demand { mat = Mat.Planks, rate = 60, price = 1 },
        new Demand { mat = Mat.CopperIngot, rate = 60, price = 5, closed = true },
        new Demand { mat = Mat.GlassIngot, rate = 60, price = 5, closed = true },
        new Demand { mat = Mat.SteelIngot, rate = 60, price = 20, closed = true },
        new Demand { mat = Mat.GoldIngot, rate = 30, price = 40, closed = true },
        new Demand { mat = Mat.Plastic, rate = 30, price = 60, closed = true },
        new Demand { mat = Mat.AluminiumIngot, rate = 60, price = 35, closed = true },
    };

    /// In the order of `spent`; a new milestone is a new line.
    public static readonly Milestone[] Milestones =
    {
        new Milestone { spent = 100, mat = Mat.Planks, name = "Доски ×2", text = "Лимит досок удваивается: 120 в минуту", reach = d => d.perMinute *= 2 },
        new Milestone { spent = 500, mat = Mat.CopperIngot, name = "Медь", text = "Можно отправлять медные слитки: 60 в минуту, по 5 монет", reach = d => d.open = true },
        new Milestone { spent = 800, mat = Mat.GlassIngot, name = "Стекло", text = "Можно отправлять стеклянные слитки: 60 в минуту, по 5 монет", reach = d => d.open = true },
        new Milestone { spent = 1200, mat = Mat.Planks, name = "Доски ×2", text = "Лимит досок удваивается ещё раз: 240 в минуту", reach = d => d.perMinute *= 2 },
        new Milestone { spent = 2000, mat = Mat.Planks, name = "Доски ×3", text = "Лимит досок утраивается: 720 в минуту", reach = d => d.perMinute *= 3 },
        new Milestone { spent = 3400, mat = Mat.CopperIngot, name = "Медь ×2", text = "Лимит медных слитков удваивается: 120 в минуту", reach = d => d.perMinute *= 2 },
        new Milestone { spent = 4000, mat = Mat.GlassIngot, name = "Стекло ×2", text = "Лимит стеклянных слитков удваивается: 120 в минуту", reach = d => d.perMinute *= 2 },
        new Milestone { spent = 5000, mat = Mat.SteelIngot, name = "Сталь", text = "Можно отправлять стальные слитки: 60 в минуту, по 20 монет", reach = d => d.open = true },
        new Milestone { spent = 7000, mat = Mat.CopperIngot, name = "Медь ×3", text = "Лимит медных слитков утраивается: 360 в минуту", reach = d => d.perMinute *= 3 },
        new Milestone { spent = 10000, mat = Mat.GoldIngot, name = "Золото", text = "Можно отправлять золотые слитки: 30 в минуту, по 40 монет", reach = d => d.open = true },
        new Milestone { spent = 13000, mat = Mat.Plastic, name = "Пластик", text = "Можно отправлять пластик: 30 в минуту, по 60 монет", reach = d => d.open = true },
        new Milestone { spent = 16000, mat = Mat.SteelIngot, name = "Сталь ×2", text = "Лимит стальных слитков удваивается: 120 в минуту", reach = d => d.perMinute *= 2 },
        new Milestone { spent = 20000, mat = Mat.AluminiumIngot, name = "Алюминий", text = "Можно отправлять алюминиевые слитки: 60 в минуту, по 35 монет", reach = d => d.open = true },
        new Milestone { spent = 26000, mat = Mat.Plastic, name = "Пластик ×2", text = "Лимит пластика удваивается: 60 в минуту", reach = d => d.perMinute *= 2 },
    };

    public int Coins, Spent;
    public float Left = Period;         // seconds until the shot
    public Action<Milestone> Reached = _ => { };

    public Market() { Clear(); }

    public Demand Of(int mat) => Array.Find(Demands, d => d.mat == mat && d.open);

    /// True once a minute: the moment to fire.
    public bool Tick(float dt)
    {
        Left -= dt;
        if (Left > 0f) return false;
        Left += Period;
        return true;
    }

    public void Clear()
    {
        Coins = Spent = 0;
        Left = Period;
        foreach (var d in Demands) { d.loaded = d.reserved = 0; d.perMinute = d.rate; d.open = !d.closed; }
    }

    /// Pays n coins; false if there are not enough.
    public bool Spend(int n)
    {
        if (n > Coins) return false;
        int before = Spent;
        Coins -= n;
        Spent += n;
        foreach (var s in Milestones)
        {
            if (before >= s.spent || Spent < s.spent) continue;
            s.reach(Array.Find(Demands, d => d.mat == s.mat));
            Reached(s);
        }
        return true;
    }

    /// Mask of what one port may take now. All ports together are never told to take more than the limit has left.
    public ulong Reserve()
    {
        ulong mask = 0;
        foreach (var d in Demands) if (d.Room > d.reserved) { d.reserved++; mask |= 1ul << d.mat; }
        return mask;
    }

    public void Release(ulong mask)
    {
        foreach (var d in Demands) if (((mask >> d.mat) & 1ul) != 0) d.reserved--;
    }

    /// Everything it buys now, the limits aside.
    public ulong Open { get { ulong m = 0; foreach (var d in Demands) if (d.open) m |= 1ul << d.mat; return m; } }

    public string Names()
    {
        var n = Array.ConvertAll(Array.FindAll(Demands, d => d.open), d => MaterialDB.Names[d.mat]);
        return string.Join(", ", n);
    }

    public string Timer => $"{Mathf.CeilToInt(Left)} с";
}
