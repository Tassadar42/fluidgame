using System;
using System.Collections.Generic;
using UnityEngine;

// What every system keeps in a saved game (ISaved, SaveSystem.cs), all in one place. Read finds the system empty, as a
// new world has it. Moments are written as the seconds that are left, materials by SaveWriter.WriteMat.

/// Clock, camera and chance.
public partial class SandboxApp : ISaved
{
    string ISaved.Id => "game";
    int ISaved.Version => 1;

    void ISaved.Write(SaveWriter w)
    {
        w.Write(GameClock.Exact);
        w.Write(sim.SimTime);
        w.Write(sim.StepNo);
        w.Write(camPos + new Vector2(Screen.width, Screen.height) * 0.5f / ppc);
        w.Write(ppc);
        w.Write(JsonUtility.ToJson(UnityEngine.Random.state));
    }

    void ISaved.Read(SaveReader r)
    {
        GameClock.Set(r.ReadDouble());
        sim.SimTime = r.ReadSingle();
        sim.StepNo = r.ReadInt32();
        var mid = r.ReadVector2();
        ppc = Mathf.Clamp(r.ReadSingle(), MinPpc, MaxPpc);
        camPos = mid - new Vector2(Screen.width, Screen.height) * 0.5f / ppc;
        UnityEngine.Random.state = JsonUtility.FromJson<UnityEngine.Random.State>(r.ReadString());
    }
}

public partial class Weather : ISaved
{
    public string Id => "weather";
    public int Version => 2;       // 2: thunderstorms

    public void Write(SaveWriter w)
    {
        w.Write(Raining);
        w.Write(wait); w.Write(x); w.Write(speed); w.Write(dose); w.Write(drops);
        w.Write(dir); w.Write(Count);
        w.Write(Thunder); w.Write(since);
        w.Write(strikes.Count);
        foreach (var s in strikes) { w.Write(s.at); w.Write(s.cube); }
    }

    public void Read(SaveReader r)
    {
        Raining = r.ReadBoolean();
        wait = r.ReadSingle(); x = r.ReadSingle(); speed = r.ReadSingle(); dose = r.ReadSingle(); drops = r.ReadSingle();
        dir = r.ReadInt32(); Count = r.ReadInt32();
        ClearStorm();
        if (r.Version < 2) return;
        Thunder = r.ReadBoolean(); since = r.ReadSingle();
        for (int n = r.ReadInt32(); n > 0; n--) strikes.Add(new Strike { at = r.ReadSingle(), cube = r.ReadSingle() });
    }
}

public partial class Market : ISaved
{
    public string Id => "market";
    public int Version => 1;

    public void Write(SaveWriter w)
    {
        w.Write(Coins); w.Write(Spent); w.Write(Left);
        w.Write((byte)Demands.Length);
        foreach (var d in Demands) { w.WriteMat(d.mat); w.Write(d.loaded); }
    }

    /// Limits and open goods follow from the money spent, by the milestones of today's game.
    public void Read(SaveReader r)
    {
        Clear();
        Coins = r.ReadInt32(); Spent = r.ReadInt32(); Left = r.ReadSingle();
        foreach (var s in Milestones) if (Spent >= s.spent) s.reach(Array.Find(Demands, d => d.mat == s.mat));
        for (int n = r.ReadByte(); n > 0; n--)
        {
            int mat = r.ReadMat(), loaded = r.ReadInt32();
            var d = Array.Find(Demands, o => o.mat == mat);
            if (d != null) d.loaded = loaded;
        }
    }
}

public partial class Upgrades : ISaved
{
    public string Id => "upgrades";
    public int Version => 3;       // 2: turbine and dynamo are one, the electric drill became the materials, 3: the radar does not look for water

    public void Write(SaveWriter w)
    {
        w.Write(List.Count);
        foreach (var u in List) { w.Write(u.id); w.Write(u.level); }
    }

    public void Read(SaveReader r)
    {
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            string id = r.ReadString();
            int level = r.ReadInt32();
            if (r.Version < 2 && level > 0)
            {
                if (id == "turbine") id = "dynamo";
                if (id == "electroDrill") foreach (string make in new[] { "copper", "iron" }) byId[make].level = 1;
            }
            if (r.Version < 3 && id == "radar" && level >= 4) level--;       // water was the fourth
            if (byId.TryGetValue(id, out var u)) u.level = Mathf.Max(u.level, Mathf.Min(level, u.max));
        }
    }
}

public partial class WheelSystem : ISaved
{
    public string Id => "wheels";
    int ISaved.Version => 3;       // 3: big turbines

    public void Write(SaveWriter w)
    {
        w.Write(List.Count);
        foreach (var l in List)
        {
            w.Write(l.center); w.Write(l.angle); w.Write(l.omega); w.Write(l.load);
            w.Write(l.radius); w.Write(l.hub); w.Write(l.halfThick);
            w.Write(l.blades); w.WriteMat(l.mat);
            foreach (float t in l.temps) w.Write(t);
            w.WriteMat(l.dynamo);
            w.Write((byte)l.rows);
        }
    }

    public void Read(SaveReader r)
    {
        List.Clear();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var l = new Wheel { center = r.ReadVector2(), angle = r.ReadSingle(), omega = r.ReadSingle(), load = r.ReadSingle(),
                radius = r.ReadSingle(), hub = r.ReadSingle(), halfThick = r.ReadSingle(), blades = r.ReadInt32(), mat = r.ReadMat() };
            for (int i = 0; i < Sectors; i++) l.temps[i] = r.ReadSingle();
            if (r.Version >= 2) l.dynamo = r.ReadMat();
            if (r.Version >= 3) l.rows = Mathf.Max(1, r.ReadByte());
            if (List.Count < Max) List.Add(l);
        }
        Changed();
    }
}

/// After everything wires are fixed to.
public partial class PowerSystem : ISaved
{
    public string Id => "power";
    public int Version => 2;       // 2: switches, wires of other metals and how hot they are

    public void Write(SaveWriter w)
    {
        w.Write(Poles.Count);
        foreach (var p in Poles) { w.Write(p.pos); w.Write(p.sw != null); if (p.sw != null) { w.Write(p.sw.on); w.Write(p.sw.off); w.Write(p.sw.tripped); w.Write(p.sw.limit); } }
        w.Write(Wires.Count);
        foreach (var l in Wires) { w.Write(l.from); w.Write(l.to); w.WriteMat(l.mat); w.Write(l.heat); w.Write(l.lost); w.Write(l.dripped); }
    }

    public void Read(SaveReader r)
    {
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var p = AddPole(r.ReadVector2Int(), r.Version >= 2 && r.ReadBoolean());
            if (p.sw != null) { p.sw.on = r.ReadBoolean(); p.sw.off = r.ReadBoolean(); p.sw.tripped = r.ReadBoolean(); p.sw.limit = r.ReadSingle(); }
        }
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var from = r.ReadVector2(); var to = r.ReadVector2();
            if (r.Version < 2) { AddWire(from, to); continue; }
            int mat = r.ReadMat(); float heat = r.ReadSingle(), lost = r.ReadSingle(); int dripped = r.ReadInt32();
            if (AddWire(from, to, mat) is Wire l) { l.heat = heat; l.lost = lost; l.dripped = dripped; }
        }
    }
}

public partial class ValveSystem : ISaved
{
    public string Id => "valves";
    public int Version => 1;

    public void Write(SaveWriter w)
    {
        w.Write(List.Count);
        foreach (var v in List)
        {
            w.Write((byte)v.id); w.Write(v.pos); w.Write((byte)v.rot); w.WriteMat(v.mat);
            w.Write(v.filter); w.WriteMask(v.mask, All); w.Write(v.cells); w.Write((sbyte)v.belt);
        }
    }

    public void Read(SaveReader r)
    {
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var v = new Valve { id = r.ReadByte(), pos = r.ReadVector2Int(), rot = r.ReadByte(), mat = r.ReadMat(),
                filter = r.ReadBoolean(), mask = r.ReadMask(All), cells = r.ReadUInt64(), belt = r.ReadSByte() };
            List.Add(v);
            sim.SetValveMask(v.id, v.mask);
        }
    }
}

public partial class DrillSystem : ISaved
{
    public string Id => "drills";
    public int Version => 3;       // 2: big ones, 3: how much lower the head stands

    public void Write(SaveWriter w)
    {
        w.Write(List.Count);
        foreach (var d in List)
        {
            w.Write(d.pos); w.WriteMat(d.mat); w.Write((byte)d.w); w.Write(d.running);
            w.Write((byte)(d.state == State.WaitProbe ? State.Probe : d.state));      // a look at the shaft is taken again
            w.Write(d.headY); w.Write(d.timer); w.Write(d.need); w.Write(d.nextHit);
            w.Write(d.target); w.Write(d.deepest); w.Write((byte)d.lower);
            w.Write(d.rich.Count);
            foreach (int q in d.rich) w.Write(q);
            w.WriteCounts(d.load);
            w.Write((byte)d.digSound);
            w.Write(d.digColor.r); w.Write(d.digColor.g); w.Write(d.digColor.b);
        }
        w.Write(richLeft.Count);
        foreach (var kv in richLeft) { w.Write(kv.Key); w.Write(kv.Value); }
    }

    public void Read(SaveReader r)
    {
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var d = new Drill { pos = r.ReadVector2Int(), mat = r.ReadMat(), w = r.Version >= 2 ? r.ReadByte() : N, running = r.ReadBoolean(), state = (State)r.ReadByte(),
                headY = r.ReadSingle(), timer = r.ReadSingle(), need = r.ReadSingle(), nextHit = r.ReadSingle(), target = r.ReadInt32(), deepest = r.ReadInt32(), lower = r.Version >= 3 ? r.ReadByte() : 0 };
            d.mat = MakeNow(d.w, d.mat);
            for (int k = r.ReadInt32(); k > 0; k--) d.rich.Add(r.ReadInt32());
            r.ReadCounts(d.load);
            d.digSound = (MaterialDB.HitSound)r.ReadByte();
            d.digColor = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            d.speed = d.Price.speed;
            d.body.Rest(1f);
            List.Add(d);
        }
        for (int n = r.ReadInt32(); n > 0; n--) { int q = r.ReadInt32(); richLeft[q] = r.ReadInt32(); }
    }
}

public partial class LampSystem : ISaved
{
    public string Id => "lamps";
    public int Version => 1;

    public void Write(SaveWriter w)
    {
        w.Write(List.Count);
        foreach (var l in List) { w.Write(l.pos); w.WriteMat(l.mat); w.Write(l.left); w.Write(l.site == null); }
    }

    public void Read(SaveReader r)
    {
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var l = new Lamp { pos = r.ReadVector2Int(), mat = r.ReadMat(), left = r.ReadSingle() };
            bool lit = r.ReadBoolean();
            List.Add(l);
            if (!lit) GoOut(l);
        }
        Changed();
    }
}

public partial class DoserSystem : ISaved
{
    public string Id => "dosers";
    public int Version => 1;

    public void Write(SaveWriter w)
    {
        w.Write(List.Count);
        foreach (var d in List) { w.Write(d.at); w.Write((byte)d.id); w.Write(d.rate); w.Write(d.off); }
    }

    public void Read(SaveReader r)
    {
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var at = r.ReadVector2Int();
            int id = r.ReadByte();
            var d = Add(at, r.ReadSingle(), id);
            d.off = r.ReadBoolean();
        }
    }
}

public partial class MachineSystem : ISaved
{
    public string Id => "machines";
    public int Version => 10;       // 10: foresters, 6: ash of the planters, 7: electrodes, switches, coke of the column, 8: casting machines hold several melts and are closed on top, 9: heat of transformers

    public void Write(SaveWriter w)
    {
        w.Write(frame);
        w.WriteCounts(spare);
        w.Write(List.Count);
        foreach (var m in List)
        {
            w.Write((byte)m.kind); w.Write(m.origin); w.Write((byte)m.turn); w.WriteMat(m.mat);
            w.WriteCounts(m.stock); w.WriteCounts(m.output);
            w.Write(m.recipe?.Key ?? ""); w.Write(m.crafting); w.Write(m.progress); w.Write(m.crafted);
            if (m.melts != null) { foreach (var o in Recipes.Caster) { w.WriteMat(o.inMat[0]); w.Write(m.melts[o.inMat[0]]); } w.WriteMat(0); foreach (int of in m.moulds) w.WriteMat(of); }
            w.Write((byte)m.ports.Count);
            foreach (var p in m.ports) { w.WriteMask(p.mask, ItemsMask); w.WriteMat(p.next % Mat.Count); w.Write(p.belt); w.Write(false); }
            if (m.planter != null) Write(w, m.planter);
            if (m.forester != null) Write(w, m.forester);
            if (m.splitter != null) Write(w, m.splitter);
            w.Write(m.byBelt);
            if (m.kind == MachineKind.Accumulator) w.Write(m.charge);
            if (m.trafo != null) w.Write(m.trafo.heat);
            foreach (var f in m.fluids) f.tank.Write(w);
            if (m.well != null) Write(w, m.well);
            if (m.column != null) { w.Write(m.column.settled); w.Write(m.column.budget); w.Write(m.column.temp); w.Write(m.column.made); w.WriteMat(m.column.Feed); w.Write(m.column.coke); }
            if (m.burner != null) { w.Write(m.burner.on); w.Write(m.burner.limit); w.Write(m.burner.level); w.Write(m.burner.heat); w.WriteMat(m.burner.fuel); }
            if (m.crusher != null) { w.WriteMat(m.crusher.now); w.Write(m.crusher.progress); w.Write(m.crusher.crushed); }
            if (m.mirrors != null) { w.Write(m.mirrors.aimed); w.Write(m.mirrors.aim.x); w.Write(m.mirrors.aim.y); }
            if (m.gate != null) { w.Write((byte)m.gate.ext); w.Write((byte)m.gate.want); }
            if (m.wind != null) w.Write(m.wind.angle);
            if (m.knife != null) { w.Write(m.knife.on); foreach (var at in m.knife.at) { w.Write(at != null); w.Write(at ?? Vector2Int.zero); } }
            if (m.electrode != null) { w.Write(m.electrode.worn); w.Write(m.electrode.empty); }
            if (m.drive != null) { var d = m.drive; w.Write((byte)d.ext); w.Write((byte)d.want); w.Write((byte)d.lanes); foreach (int k in d.load) w.Write((byte)k); w.Write(d.tip.worn); w.Write(d.tip.empty); }
        }
        w.Write(drops.Count);
        foreach (var d in drops) { w.Write(d.pos); w.WriteMat(d.mat); w.Write(d.n); w.Write(d.tries); w.Write(d.radius); w.Write(d.temp); }
        w.Write(shots.Count);
        foreach (var s in shots) { w.Write(s.muzzle); w.Write(s.age); w.Write(s.coins); w.Write(s.paid); }
    }

    /// Makes that are not offered any more, by the one that took their place: stone sawmills were as fast as copper ones are.
    public static int MakeNow(MachineKind kind, int mat) => kind == MachineKind.Sawmill && mat == Mat.Stone ? Mat.Copper : mat;

    static void Write(SaveWriter w, Planter p)
    {
        // a look at the world under way is taken again: `waiting` is not written
        w.Write((byte)p.state); w.Write(p.timer); w.Write(p.claw); w.Write(p.target); w.Write(p.sapling);
        w.WriteCounts(p.load);
        w.Write(p.root); w.Write(p.stage); w.Write(p.seed); w.Write(p.hits); w.Write(p.empty); w.Write(p.age);
        w.Write(p.planted); w.Write(p.felled); w.Write(p.fed);
    }

    static void Write(SaveWriter w, Forester p)
    {
        w.Write((byte)p.state); w.Write(p.timer); w.Write(p.claw); w.Write(p.target); w.Write(p.sapling);
        w.WriteCounts(p.load);
        w.Write((byte)p.bin); w.Write(p.stage); w.Write(p.seed); w.Write(p.hits); w.Write(p.empty); w.Write(p.age);
        w.Write(p.planted); w.Write(p.felled);
        void Pieces(List<Splitter.Piece> l) { w.Write((byte)l.Count); foreach (var q in l) { w.WriteMat(q.mat); w.Write(q.t); } }
        foreach (var column in p.heap) Pieces(column);
        Pieces(p.belt);
        w.Write((byte)p.saplings.Count);
        foreach (var s in p.saplings) { w.Write(s.x); w.Write(s.to); }
    }

    static void Read(SaveReader r, Forester p)
    {
        p.state = (Forester.State)r.ReadByte(); p.timer = r.ReadSingle(); p.claw = r.ReadVector2(); p.target = r.ReadVector2(); p.sapling = r.ReadBoolean();
        r.ReadCounts(p.load);
        p.bin = r.ReadByte(); p.stage = r.ReadInt32(); p.seed = r.ReadInt32(); p.hits = r.ReadInt32(); p.empty = r.ReadInt32(); p.age = r.ReadSingle();
        p.planted = r.ReadInt32(); p.felled = r.ReadInt32();
        void Pieces(List<Splitter.Piece> l) { l.Clear(); for (int n = r.ReadByte(); n > 0; n--) l.Add(new Splitter.Piece { mat = r.ReadMat(), t = r.ReadSingle() }); }
        foreach (var column in p.heap) Pieces(column);
        Pieces(p.belt);
        p.saplings.Clear();
        for (int n = r.ReadByte(); n > 0; n--) p.saplings.Add(new Forester.Ride { x = r.ReadSingle(), to = r.ReadInt32() });
    }

    /// The layers are read from the world again; what the player ticked off is remembered by where it is.
    static void Write(SaveWriter w, Well l)
    {
        w.Write(l.depth); w.Write(l.drilling); w.Write(l.rods); w.Write(l.paid); w.Write(l.wet);
        w.Write(l.sources.Count);
        foreach (var s in l.sources) { w.Write(s.top); w.Write(s.bottom); w.WriteMat(s.mat); w.Write(s.on); w.Write(s.deposit != null); }
    }

    void Read(SaveReader r, Machine m)
    {
        var l = m.well;
        l.depth = r.ReadSingle(); l.drilling = r.ReadBoolean(); l.rods = r.ReadInt32(); l.paid = r.ReadInt32(); l.wet = r.ReadSingle();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var s = new Well.Source { top = r.ReadInt32(), bottom = r.ReadInt32(), mat = r.ReadMat(), on = r.ReadBoolean() };
            if (r.ReadBoolean()) s.deposit = Deposits?.At(s.top * FluidSim.CubesW + WellX(m));
            l.sources.Add(s);
        }
    }

    static void Write(SaveWriter w, Splitter s)
    {
        for (int l = 0; l < 2; l++)
        {
            w.Write(s.open[l]); w.Write(s.sent[l]);
            w.Write((byte)s.lanes[l].Count);
            foreach (var p in s.lanes[l]) { w.WriteMat(p.mat); w.Write(p.t); }
        }
        w.WriteCounts(s.turn);
    }

    public void Read(SaveReader r)
    {
        frame = r.ReadInt32();
        r.ReadCounts(spare);
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var kind = (MachineKind)r.ReadByte();
            var m = Make(kind, r.ReadVector2Int(), r.ReadByte(), MakeNow(kind, r.ReadMat()));
            r.ReadCounts(m.stock); r.ReadCounts(m.output);
            string recipe = r.ReadString();
            if (m.Crafts) m.recipe = recipe == "" ? null : Array.Find(Recipes.Of(kind), o => o.Key == recipe) ?? m.recipe;
            if (m.melts != null) m.recipe ??= Recipes.Caster[0];
            m.crafting = r.ReadBoolean(); m.progress = r.ReadSingle(); m.crafted = r.ReadInt32();
            if (r.Version < 8)
            {
                float rest = r.ReadSingle();
                if (m.melts != null) { m.melts[m.recipe.inMat[0]] = rest; m.lid = true; }
            }
            else if (m.melts != null)
            {
                for (int was = r.ReadByte(); was != 0; was = r.ReadByte()) m.melts[r.MatNow(was)] += r.ReadSingle();       // by the number in the file: a melt that is gone is no end of the list
                m.melts[0] = 0f;
                for (int i = 0; i < m.moulds.Length; i++) m.moulds[i] = r.ReadMat();
            }
            for (int i = 0, k = r.ReadByte(); i < k; i++)
            {
                ulong mask = r.ReadMask(ItemsMask);
                int next = r.ReadMat();
                bool belt = r.Version >= 5 && r.ReadBoolean();
                if (r.Version >= 5) r.ReadBoolean();        // was: room in front of it
                if (i < m.ports.Count) { m.ports[i].mask = mask; m.ports[i].next = next; m.ports[i].belt = belt; }
            }
            if (m.planter != null) Read(r, m.planter);
            if (m.forester != null) Read(r, m.forester);
            if (m.splitter != null) Read(r, m.splitter);
            if (r.Version >= 2) m.byBelt = r.ReadInt32();
            if (kind == MachineKind.Doser)
            {
                for (int i = 0; i < 4; i++) r.ReadMat();
                r.ReadBoolean(); r.ReadSingle(); r.ReadInt32();
                List.Remove(m);
                oldDosers.Add(m);
            }
            if (m.kind == MachineKind.Accumulator) m.charge = r.ReadSingle();
            if (m.trafo != null) m.trafo.heat = r.ReadSingle();
            foreach (var f in m.fluids) f.tank.Read(r);
            if (m.well != null) Read(r, m);
            if (m.column != null) { m.column.settled = r.ReadSingle(); m.column.budget = r.ReadSingle(); float t = m.column.temp = r.ReadSingle(); for (int k = 0; k < 3; k++) m.column.at[k] = t; m.column.made = r.ReadInt32(); if (r.Version >= 7) { m.column.Feed = r.ReadMat(); m.column.coke = r.ReadSingle(); } }
            if (m.burner != null) { m.burner.on = r.ReadBoolean(); m.burner.limit = r.ReadInt32(); m.burner.level = r.ReadSingle(); m.burner.heat = r.ReadSingle(); m.burner.fuel = r.ReadMat(); }
            if (m.crusher != null) { m.crusher.now = r.ReadMat(); m.crusher.progress = r.ReadSingle(); m.crusher.crushed = r.ReadInt32(); }
            if (m.mirrors != null) { m.mirrors.aimed = r.ReadBoolean(); m.mirrors.aim = new Vector2(r.ReadSingle(), r.ReadSingle()); }
            if (m.gate != null) { m.gate.ext = r.ReadByte(); m.gate.want = r.ReadByte(); }
            if (m.wind != null) m.wind.angle = r.ReadSingle();
            if (m.knife != null) { m.knife.on = r.ReadBoolean(); m.knife.pull = m.knife.on ? 1f : 0f; for (int k = 0; k < 2; k++) { bool has = r.ReadBoolean(); var at = r.ReadVector2Int(); m.knife.at[k] = has ? at : (Vector2Int?)null; } }
            if (m.electrode != null) { m.electrode.worn = r.ReadSingle(); m.electrode.empty = r.ReadBoolean(); }
            if (m.drive != null) { var d = m.drive; d.ext = r.ReadByte(); d.want = r.ReadByte(); d.lanes = r.ReadByte(); for (int k = 0; k < DriveLanes; k++) d.load[k] = r.ReadByte(); d.tip.worn = r.ReadSingle(); d.tip.empty = r.ReadBoolean(); }
            m.body.Rest(1f);
        }
        for (int n = r.ReadInt32(); n > 0; n--)
            drops.Add(new PendingDrop { pos = r.ReadVector2(), mat = r.ReadMat(), n = r.ReadInt32(), tries = r.ReadInt32(), radius = r.ReadSingle(), temp = r.ReadSingle() });
        for (int n = r.ReadInt32(); n > 0; n--)
            shots.Add(new Shot { muzzle = r.ReadVector2(), age = r.ReadSingle(), coins = r.ReadInt32(), paid = r.ReadBoolean() });
    }

    static void Read(SaveReader r, Planter p)
    {
        p.state = (Planter.State)r.ReadByte(); p.timer = r.ReadSingle(); p.claw = r.ReadVector2(); p.target = r.ReadVector2(); p.sapling = r.ReadBoolean();
        r.ReadCounts(p.load);
        p.root = r.ReadVector2Int(); p.stage = r.ReadInt32(); p.seed = r.ReadInt32(); p.hits = r.ReadInt32(); p.empty = r.ReadInt32(); p.age = r.ReadSingle();
        p.planted = r.ReadInt32(); p.felled = r.ReadInt32();
        if (r.Version >= 6) p.fed = r.ReadSingle();
    }

    static void Read(SaveReader r, Splitter s)
    {
        for (int l = 0; l < 2; l++)
        {
            s.open[l] = r.ReadBoolean(); s.sent[l] = r.ReadInt32();
            for (int n = r.ReadByte(); n > 0; n--) { var p = new Splitter.Piece { mat = r.ReadMat(), t = r.ReadSingle() }; if (p.mat != 0) s.lanes[l].Add(p); }
        }
        r.ReadCounts(s.turn);
    }
}

/// Building sites and blueprints.
public partial class BuildUI : ISaved
{
    public string Id => "build";
    public int Version => 13;      // 13: sites that take a liquid, 12: dosers on belts, settings of machines in blueprints, 5: big drills, 6: sensors and signal wires, 7: taps, pumps that push back, 8: picked materials, 9: big turbines, 10: switches, wires of other metals, 11: pneumatic tubes

    /// What a site is an order for. The numbers are in saved games: new ones go to the end.
    public enum OrderKind : byte { Drill, Machine, Walls, Line, Valve, Lamp, Turbine, Dynamo, Pole, Wire, Pipe, Pump, Device, Link, Tap, Tube, Doser }

    /// Set while an order is put back: nothing is checked or paid, the site is as it was.
    class Paid { public int item, need, have, also, alsoNeed, alsoHave, drops; }
    Paid paid;

    public void Write(SaveWriter w)
    {
        var sites = Sites.List.FindAll(s => s.write != null);       // a lamp without fuel belongs to LampSystem
        w.Write(sites.Count);
        foreach (var s in sites) { s.Drain(); w.Write((byte)s.order); w.WriteMat(s.item); w.Write(s.need); w.Write(s.have); w.WriteMat(s.also); w.Write(s.alsoNeed); w.Write(s.alsoHave); if (s.Wet) w.Write(s.drops); s.write(w); }

        w.Write(printNo);
        w.Write(Prints.Count);
        foreach (var b in Prints)
        {
            w.Write(b.name); w.Write(b.size);
            w.Write(b.cubes.Count);
            foreach (var c in b.cubes) { w.Write(c.at); w.WriteMat(c.mat); w.Write(c.flags); }
            w.Write(b.machines.Count);
            foreach (var m in b.machines) { w.Write(m.at); w.Write((byte)m.kind); w.Write((byte)m.turn); w.WriteMat(m.mat); WriteSetup(w, m); }
            w.Write(b.drills.Count);
            foreach (var d in b.drills) { w.Write(d.at); w.WriteMat(d.mat); w.Write((byte)d.w); }
            w.Write(b.valves.Count);
            foreach (var v in b.valves) { w.Write(v.at); w.Write((byte)v.rot); w.WriteMat(v.mat); w.Write((sbyte)v.belt); w.Write(v.filter); w.WriteMask(v.mask, ValveSystem.All); w.Write(v.cells); }
            w.Write(b.lamps.Count);
            foreach (var l in b.lamps) { w.Write(l.at); w.WriteMat(l.mat); }
            w.Write(b.wheels.Count);
            foreach (var l in b.wheels) { w.Write(l.center); w.Write(l.radius); w.WriteMat(l.mat); w.WriteMat(l.dynamo); w.Write((byte)l.rows); }
            w.Write(b.poles.Count);
            foreach (var p in b.poles) w.Write(p);
            w.Write(b.wires.Count);
            w.Write(b.switches.Count);
            foreach (var s in b.switches) { w.Write(s.at); w.Write(s.limit); }
            foreach (var l in b.wires) { w.Write(l.from); w.Write(l.to); w.WriteMat(l.mat); }
            w.Write(b.pipes.Count);
            foreach (var p in b.pipes) { w.Write(p.a); w.Write(p.b); w.WriteMat(p.mat); w.WriteMask(p.mask, PipeSystem.AllFluids); }
            w.Write(b.pumps.Count);
            foreach (var p in b.pumps) { w.Write(p.at); w.Write(p.back); }
            w.Write(b.taps.Count);
            foreach (var t in b.taps) { w.Write(t.at); w.WriteMask(t.mask, PipeSystem.AllFluids); w.Write(t.hand); }
            w.Write(b.devices.Count);
            foreach (var d in b.devices) { w.Write(d.at); w.Write((byte)d.kind); SignalSystem.WriteSetup(w, d.set); }
            w.Write(b.links.Count);
            foreach (var l in b.links) { w.Write(l.from); w.Write(l.to); w.Write((sbyte)l.port); w.Write(l.off); }
            w.Write(b.tubes.Count);
            foreach (var t in b.tubes) { w.Write((byte)t.way.Length); foreach (var q in t.way) w.Write(q); w.WriteMat(t.mat); }
            w.Write(b.dosers.Count);
            foreach (var d in b.dosers) { w.Write(d.at); w.Write(d.rate); }
        }

        w.WriteMat(picked);
        w.Write(lastMaterial.Count);
        foreach (var l in lastMaterial) { w.Write(l.Key.ToString()); w.WriteMat(l.Value); }     // by name: the order of kinds may change
    }

    static void WriteSetup(SaveWriter w, Blueprint.MachineAt m)
    {
        w.Write(m != null);
        if (m == null) return;
        w.Write(m.recipe?.Key ?? "");
        w.Write((byte)m.masks.Length);
        foreach (ulong k in m.masks) w.WriteMask(k, MachineSystem.ItemsMask);
        w.Write((byte)(m.set?.Length ?? 0));
        if (m.set != null) foreach (float v in m.set) w.Write(v);
    }

    static Blueprint.MachineAt ReadSetup(SaveReader r, MachineKind kind)
    {
        if (!r.ReadBoolean()) return null;
        var m = new Blueprint.MachineAt { kind = kind };
        string recipe = r.ReadString();
        if (recipe != "") m.recipe = Array.Find(Recipes.Of(kind) ?? new Recipe[0], o => o.Key == recipe);
        m.masks = new ulong[r.ReadByte()];
        for (int i = 0; i < m.masks.Length; i++) m.masks[i] = r.ReadMask(MachineSystem.ItemsMask);
        int set = r.Version >= 2 ? r.ReadByte() : 0;
        if (r.Version < 12) { for (; set > 0; set--) r.ReadMat(); return m; }      // the cells of an old doser
        if (set > 0) m.set = new float[set];
        for (int i = 0; i < set; i++) m.set[i] = r.ReadSingle();
        return m;
    }

    public void Read(SaveReader r)
    {
        bool free = Free;
        Free = false;                       // only what has to be paid ever waits
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var kind = (OrderKind)r.ReadByte();
            paid = new Paid { item = r.ReadMat(), need = r.ReadInt32(), have = r.ReadInt32() };
            if (r.Version >= 3) { paid.also = r.ReadMat(); paid.alsoNeed = r.ReadInt32(); paid.alsoHave = r.ReadInt32(); }
            if (r.Version >= 13 && paid.alsoNeed > 0 && MaterialDB.IsLiquid(paid.also)) paid.drops = r.ReadInt32();
            switch (kind)
            {
                case OrderKind.Drill: { var at = r.ReadVector2Int(); int m = r.ReadMat(), w = r.Version >= 5 ? r.ReadByte() : N; PlaceDrill(at, DrillSystem.MakeNow(w, m), w); break; }
                case OrderKind.Machine:
                {
                    var k = (MachineKind)r.ReadByte();
                    var at = r.ReadVector2Int();
                    int turn = r.ReadByte(), mat = MachineSystem.MakeNow(k, r.ReadMat());
                    var like = ReadSetup(r, k);
                    if (k == MachineKind.Doser) Machines.Refund((Vector2)at * FluidSim.Cube, paid.item, paid.have);      // not built any more
                    else PlaceMachine(at, k, turn, mat, null, like);
                    break;
                }
                case OrderKind.Walls: OrderWalls(r.ReadString(), r.ReadVector2Int(), r.ReadUInt64(), r.ReadBoolean(), r.ReadMat(), paid.item, paid.need, r.ReadInt32(), null, null, false); break;
                case OrderKind.Line:
                {
                    var l = new Line { name = r.ReadString(), cubes = new RectInt(r.ReadVector2Int(), r.ReadVector2Int()), remove = r.ReadUInt64(), build = r.ReadUInt64(), mat = r.ReadMat(), net = r.ReadInt32(), setOff = r.ReadInt32(), undo = r.ReadBoolean(), item = paid.item, need = paid.need };
                    for (int k = r.ReadByte(); k > 0; k--) { int flags = r.ReadInt32(); l.looks[flags] = r.ReadUInt64(); }
                    OrderLine(l, null, null, false);
                    break;
                }
                case OrderKind.Valve:
                {
                    var pos = r.ReadVector2Int();
                    bool filter = r.ReadBoolean();
                    PlaceValve(pos, ItemOf(BuildCatalog.Kind.Valve, filter), r.ReadByte(), r.ReadMat(), null, r.ReadSByte(), r.ReadMask(ValveSystem.All));
                    break;
                }
                case OrderKind.Lamp: PlaceLamp(r.ReadVector2Int(), r.ReadMat()); break;
                case OrderKind.Turbine: PlaceTurbine(r.ReadVector2(), r.ReadSingle(), r.ReadMat(), r.Version >= 9 ? Mathf.Max(1, r.ReadByte()) : 1); break;
                case OrderKind.Dynamo: PlaceDynamo(r.ReadVector2(), r.ReadMat(), r.ReadSingle()); break;
                case OrderKind.Pole: { var pos = r.ReadVector2Int(); bool sw = r.Version >= 10 && r.ReadBoolean(); PlacePole(pos, sw, r.Version >= 10 ? r.ReadSingle() : 0f); break; }
                case OrderKind.Wire: PlaceWire(r.ReadVector2(), r.ReadVector2(), r.Version >= 10 ? r.ReadMat() : Mat.Copper); break;
                case OrderKind.Pipe: PlacePipe(r.ReadVector2Int(), r.ReadVector2Int(), r.ReadMat()); break;
                case OrderKind.Pump: PlacePump(r.ReadVector2Int(), r.Version >= 7 && r.ReadBoolean()); break;
                case OrderKind.Tube:
                {
                    var way = new Vector2Int[r.ReadByte()];
                    for (int i = 0; i < way.Length; i++) way[i] = r.ReadVector2Int();
                    OrderTube(way, r.ReadMat());
                    break;
                }
                case OrderKind.Tap: PlaceTap(r.ReadVector2Int(), r.ReadMask(PipeSystem.AllFluids), r.ReadBoolean()); break;
                case OrderKind.Device: PlaceDevice(r.ReadVector2Int(), (DeviceKind)r.ReadByte(), SignalSystem.ReadSetup(r)); break;
                case OrderKind.Link:
                {
                    Vector2Int from = r.ReadVector2Int();
                    var to = r.ReadVector2();
                    int port = r.ReadSByte(), off = r.ReadSByte();
                    PlaceLink(from, to, port, off < 0 ? (bool?)null : off == 1);
                    break;
                }
                case OrderKind.Doser: PlaceDoser(r.ReadVector2Int(), r.ReadSingle()); break;
                default: throw new Exception("unknown order");
            }
        }
        paid = null;
        Free = free;

        foreach (var b in Prints) UnityEngine.Object.Destroy(b.picture);
        Prints.Clear();
        EndPrint();
        printNo = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var b = new Blueprint { name = r.ReadString(), size = r.ReadVector2Int() };
            for (int k = r.ReadInt32(); k > 0; k--) b.cubes.Add(new Blueprint.CubeAt { at = r.ReadVector2Int(), mat = r.ReadMat(), flags = r.ReadInt32() });
            for (int k = r.ReadInt32(); k > 0; k--)
            {
                var at = r.ReadVector2Int();
                var kind = (MachineKind)r.ReadByte();
                int turn = r.ReadByte(), mat = r.ReadMat();
                var m = ReadSetup(r, kind);
                m.at = at; m.turn = turn; m.mat = MachineSystem.MakeNow(kind, mat);
                if (kind != MachineKind.Doser) b.machines.Add(m);
            }
            for (int k = r.ReadInt32(); k > 0; k--) { var a = new Blueprint.DrillAt { at = r.ReadVector2Int(), mat = r.ReadMat(), w = r.Version >= 5 ? r.ReadByte() : N }; a.mat = DrillSystem.MakeNow(a.w, a.mat); b.drills.Add(a); }
            for (int k = r.ReadInt32(); k > 0; k--) b.valves.Add(new Blueprint.ValveAt { at = r.ReadVector2Int(), rot = r.ReadByte(), mat = r.ReadMat(), belt = r.ReadSByte(), filter = r.ReadBoolean(), mask = r.ReadMask(ValveSystem.All), cells = r.ReadUInt64() });
            for (int k = r.ReadInt32(); k > 0; k--) b.lamps.Add(new Blueprint.LampAt { at = r.ReadVector2Int(), mat = r.ReadMat() });
            for (int k = r.ReadInt32(); k > 0; k--) b.wheels.Add(new Blueprint.WheelAt { center = r.ReadVector2(), radius = r.ReadSingle(), mat = r.ReadMat(), dynamo = r.Version >= 3 ? r.ReadMat() : 0, rows = r.Version >= 9 ? Mathf.Max(1, r.ReadByte()) : 1 });
            for (int k = r.Version >= 3 ? r.ReadInt32() : 0; k > 0; k--) b.poles.Add(r.ReadVector2Int());
            int wires = r.Version >= 3 ? r.ReadInt32() : 0;
            for (int k = r.Version >= 10 ? r.ReadInt32() : 0; k > 0; k--) b.switches.Add(new Blueprint.SwitchAt { at = r.ReadVector2Int(), limit = r.ReadSingle() });
            for (int k = wires; k > 0; k--) b.wires.Add(new Blueprint.WireAt { from = r.ReadVector2(), to = r.ReadVector2(), mat = r.Version >= 10 ? r.ReadMat() : Mat.Copper });
            for (int k = r.Version >= 4 ? r.ReadInt32() : 0; k > 0; k--) b.pipes.Add(new Blueprint.PipeAt { a = r.ReadVector2Int(), b = r.ReadVector2Int(), mat = r.ReadMat(), mask = r.ReadMask(PipeSystem.AllFluids) });
            for (int k = r.Version >= 4 ? r.ReadInt32() : 0; k > 0; k--) b.pumps.Add(new Blueprint.PumpAt { at = r.ReadVector2Int(), back = r.Version >= 7 && r.ReadBoolean() });
            for (int k = r.Version >= 7 ? r.ReadInt32() : 0; k > 0; k--) b.taps.Add(new Blueprint.TapAt { at = r.ReadVector2Int(), mask = r.ReadMask(PipeSystem.AllFluids), hand = r.ReadBoolean() });
            for (int k = r.Version >= 6 ? r.ReadInt32() : 0; k > 0; k--) b.devices.Add(new Blueprint.DeviceAt { at = r.ReadVector2Int(), kind = (DeviceKind)r.ReadByte(), set = SignalSystem.ReadSetup(r) });
            for (int k = r.Version >= 6 ? r.ReadInt32() : 0; k > 0; k--) b.links.Add(new Blueprint.LinkAt { from = r.ReadVector2Int(), to = r.ReadVector2(), port = r.ReadSByte(), off = r.ReadBoolean() });
            for (int k = r.Version >= 11 ? r.ReadInt32() : 0; k > 0; k--)
            {
                var way = new Vector2Int[r.ReadByte()];
                for (int i = 0; i < way.Length; i++) way[i] = r.ReadVector2Int();
                b.tubes.Add(new Blueprint.TubeAt { way = way, mat = r.ReadMat() });
            }
            for (int k = r.Version >= 12 ? r.ReadInt32() : 0; k > 0; k--) b.dosers.Add(new Blueprint.DoserAt { at = r.ReadVector2Int(), rate = r.ReadSingle() });
            Reckon(b);
            b.picture = Paint(b);
            Prints.Add(b);
        }

        if (r.Version < 8) return;
        picked = r.ReadMat();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            string kind = r.ReadString();
            int mat = r.ReadMat();
            if (Enum.TryParse(kind, out BuildCatalog.Kind k)) lastMaterial[k] = mat;
        }
    }

    /// A new world has no blueprints of the old one, and everything is built of logs again.
    public void Forget()
    {
        Deselect();
        lastMaterial.Clear();
        Material = picked = Mat.Wood;
        foreach (var b in Prints) UnityEngine.Object.Destroy(b.picture);
        Prints.Clear();
        printNo = 0;
    }
}

/// Sensors, logic and the wires between them. What a wire leads to is found by its place again.
public partial class SignalSystem : ISaved
{
    public string Id => "signals";
    public int Version => 1;

    public static void WriteSetup(SaveWriter w, Setup s)
    {
        w.Write((byte)s.mode); w.Write(s.on); w.Write(s.less); w.Write(s.number); w.Write(s.at); w.Write(s.gap); w.Write(s.eye);
        w.WriteMask(s.mask, ValveSystem.All); w.Write(s.solid); w.Write((byte)s.side); w.WriteMat(s.item); w.Write(s.text ?? "");
    }

    public static Setup ReadSetup(SaveReader r) => new Setup
    {
        mode = r.ReadByte(), on = r.ReadBoolean(), less = r.ReadBoolean(), number = r.ReadBoolean(), at = r.ReadSingle(), gap = r.ReadSingle(), eye = r.ReadVector2Int(),
        mask = r.ReadMask(ValveSystem.All), solid = r.ReadBoolean(), side = r.ReadByte(), item = r.ReadMat(), text = r.ReadString(),
    };

    public void Write(SaveWriter w)
    {
        w.Write(List.Count);
        foreach (var d in List) { w.Write(d.pos); w.Write((byte)d.kind); WriteSetup(w, d.set); w.Write(d.value); w.Write(d.on); w.Write(d.since); }
        w.Write(Links.Count);
        foreach (var l in Links) { w.Write(List.IndexOf(l.from)); w.Write(l.to); w.Write((byte)l.port); w.Write(l.off); }
    }

    public void Read(SaveReader r)
    {
        for (int n = r.ReadInt32(); n > 0; n--)
            List.Add(new Device { pos = r.ReadVector2Int(), kind = (DeviceKind)r.ReadByte(), set = ReadSetup(r), value = r.ReadSingle(), on = r.ReadBoolean(), since = r.ReadSingle() });
        for (int n = r.ReadInt32(); n > 0; n--)
            Links.Add(new Link { from = List[r.ReadInt32()], to = r.ReadVector2(), port = r.ReadByte(), off = r.ReadBoolean() });
        tick = Every * 5 - 1;           // at once: what they lead to
    }
}

/// What the hook holds stays in it.
public partial class PlayerTools : ISaved
{
    public string Id => "hand";
    public int Version => 4;       // 4: no water in the list of the radar

    public void Write(SaveWriter w)
    {
        w.WriteMat(HeldMat); w.Write(Held); w.Write(heldTemp);
        w.Write(radarWait);
        w.Write((byte)picked);
    }
    public void Read(SaveReader r)
    {
        Empty();
        HeldMat = r.ReadMat(); Held = r.ReadInt32(); heldTemp = r.ReadSingle();
        if (Held <= 0 || HeldMat == 0) Held = HeldMat = 0;
        else Current = Tool.Grab;
        if (r.Version < 2) return;
        radarWait = r.ReadSingle();
        if (r.Version >= 3) { picked = r.ReadByte(); if (r.Version < 4 && picked > 3) picked--; return; }
        for (int n = r.ReadInt32(); n > 0; n--) { for (int k = 0; k < 5; k++) r.ReadInt32(); r.ReadString(); }       // columns of the first radar: three ints, two floats, a text
    }

    /// Another world: the hand is empty, no cube is damaged.
    public void Empty()
    {
        Held = HeldMat = 0;
        grabbing = dropping = releasing = deconStroke = buffered = false;
        damage.Clear();
        radarWait = 0f;
        Readings.Clear();
        picked = 0;
    }
}
