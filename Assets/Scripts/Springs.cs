using System.Collections.Generic;
using UnityEngine;

/// Springs: a stone with a mouth on the bed of every lake (WorldGen.Spout). It gives water, a little at a time, until the
/// lake stands at its level again, and the water around it dries up slower. Anything on its mouth stops it, solid or
/// loose; dug free it runs again. It has to sit in the ground: on a piece cut out of it, it runs dry. Nothing of this is
/// saved: the stones are cubes of the world, the rest is found again by looking.
public class Springs
{
    const int C = FluidSim.Cube, Side = 2;
    const float LookEvery = 2f, GroundEvery = 30f, GiveEvery = 0.5f;
    const int Around = 32;                  // cubes to each side in which the ground is counted
    public const int Most = 16;             // SPRINGS in FluidSim.compute

    public class Spring
    {
        public Vector2Int at;               // bottom left of its 2 x 2 cubes
        public int level;                   // the cube row the water may stand up to (not including)
        public bool open, full, rooted = true;
        public float owed;                  // particles
        public float nextLook, nextGround;
        public int given;                   // particles so far (tests)
        public bool Runs => open && rooted && !full;
        public Vector2 Mouth => new Vector2(at.x + Side * 0.5f, at.y + Side) * C;
        public string About => !rooted ? "Высох: не держится за землю" : !open ? "Закрыт: освободите место над ним" : full ? "Озеро полно, ждёт" : "Бьёт, наполняет озеро";
    }

    public readonly List<Spring> List = new List<Spring>();
    readonly FluidSim sim;
    readonly FluidSim.SpoutGpu[] spouts = new FluidSim.SpoutGpu[Most];
    readonly Vector4[] auras = new Vector4[Most];
    float give;
    int gen;

    static WorldConfig.Springs Cfg => WorldConfig.Current.springs;

    public Springs(FluidSim sim) { this.sim = sim; }

    /// Those of the world that has just been put in; `there`: none in an empty test world.
    public void Reset(bool there = true)
    {
        gen++;
        List.Clear();
        give = 0f;
        if (there && ScenePresets.World != null)
            foreach (var q in ScenePresets.World.SpringList)
            {
                if (List.Count >= Most) break;
                var lake = ScenePresets.World.LakeList.Find(l => q.x >= l.x0 && q.x <= l.x1);
                // not all at once, and the ground is looked at when the world has settled
                List.Add(new Spring { at = q, level = lake != null ? lake.level : q.y + 12, nextLook = GameClock.Now + 1f + List.Count * 0.2f, nextGround = GameClock.Now + 5f + List.Count });
            }
        Shade();
    }

    /// Where water dries up slower.
    void Shade()
    {
        int n = 0;
        foreach (var s in List) if (s.rooted) auras[n++] = new Vector4(s.Mouth.x, s.Mouth.y, Cfg.aura * C * Cfg.aura * C, Cfg.drying);
        sim.SetSprings(auras, n);
    }

    public Spring At(Vector2 world)
    {
        var q = BuildUI.CubeAt(world);
        return List.Find(s => q.x >= s.at.x && q.x < s.at.x + Side && q.y >= s.at.y && q.y < s.at.y + Side);
    }

    public void Update(float dt)
    {
        if (List.Count == 0) return;
        foreach (var s in List)
        {
            if (GameClock.Now >= s.nextLook) Look(s);
            if (GameClock.Now >= s.nextGround) Ground(s);
        }
        give -= dt;
        if (give > 0f) return;
        give += GiveEvery;
        int n = 0;
        foreach (var s in List)
        {
            if (!s.Runs) { s.owed = 0f; continue; }
            s.owed += Cfg.rate * FluidSim.PartPerCube * GiveEvery;
            int k = (int)s.owed;
            if (k == 0) continue;
            s.owed -= k;
            spouts[n++] = new FluidSim.SpoutGpu { x0 = s.at.x, y0 = s.at.y + Side, x1 = s.at.x + Side - 1, y1 = s.at.y + Side + 1, mat = Mat.Water, count = (uint)k, temp = sim.GroundTemp((ScenePresets.BaseSurface - s.Mouth.y) / C), full = PipeSystem.SpoutFull };
            s.given += k;
        }
        if (n > 0) sim.RunSpouts(spouts, n, _ => { });
    }

    /// Is the mouth free, and how high does the water over it stand?
    void Look(Spring s)
    {
        s.nextLook = GameClock.Now + LookEvery;
        int g = gen, y0 = s.at.y + Side, h = Mathf.Clamp(s.level - y0, 1, FluidSim.BlockCubes / Side);
        if (y0 + h >= FluidSim.CubesH) return;
        sim.ReadBlock(s.at.x, y0, Side, h, (mats, flags) =>
        {
            if (g != gen) return;
            s.open = false;
            for (int x = 0; x < Side; x++) s.open |= mats[x] == 0;
            int top = (h - 1) * Side;       // the highest row of the lake: a full one leaves it wet
            s.full = false;
            for (int x = 0; x < Side; x++) s.full |= (flags[top + x] & FluidSim.BlockWet) != 0;
        });
    }

    /// Does it still sit in the ground? Enough cubes in one piece with it, whatever holds that piece.
    void Ground(Spring s)
    {
        s.nextGround = GameClock.Now + GroundEvery;
        const int W = 2 * Around;
        int x0 = Mathf.Clamp(s.at.x - Around, 0, FluidSim.CubesW - W), y0 = Mathf.Clamp(s.at.y - Around - Around / 2, 0, FluidSim.CubesH - W), g = gen;
        sim.ReadBlock(x0, y0, W, W, (mats, _) =>
        {
            if (g != gen) return;
            int start = (s.at.y - y0) * W + s.at.x - x0;
            bool was = s.rooted;
            if (mats[start] != Mat.Spring) { List.Remove(s); Shade(); return; }
            s.rooted = Piece(mats, W, start, Cfg.ground) >= Cfg.ground;
            if (s.rooted != was) Shade();
        });
    }

    /// Cubes of ground in one piece with `start`, counted up to `enough`.
    static int Piece(uint[] mats, int w, int start, int enough)
    {
        var met = new bool[mats.Length];
        var queue = new Queue<int>();
        met[start] = true;
        queue.Enqueue(start);
        int n = 0;
        while (queue.Count > 0 && n < enough)
        {
            int i = queue.Dequeue(), x = i % w;
            n++;
            if (x > 0) Meet(i - 1);
            if (x < w - 1) Meet(i + 1);
            Meet(i - w); Meet(i + w);
        }
        return n;

        void Meet(int j)
        {
            if (j < 0 || j >= mats.Length || met[j] || mats[j] == 0 || (MaterialDB.IsPowder((int)mats[j]) && !MaterialDB.IsGround((int)mats[j]))) return;
            met[j] = true;
            queue.Enqueue(j);
        }
    }
}
