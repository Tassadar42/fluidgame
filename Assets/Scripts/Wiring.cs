using UnityEngine;

/// Building what electricity needs: dynamos on axles, poles, wires from clamp to clamp (PowerSystem has the rules).
public partial class BuildUI
{
    Vector2? wireFrom;                  // the clamp a wire starts at
    Vector2? wireBack;                  // ...and where the wire before it began: Ctrl+Z goes back there

    /// The section or a thing of it is open: wires shine through everything, clamps are shown.
    public bool Electric => WiringItem || (Selected != null && (Selected.kind == BuildCatalog.Kind.Accumulator || Selected.kind == BuildCatalog.Kind.Pump || Selected.kind == BuildCatalog.Kind.Well || Selected.kind == BuildCatalog.Kind.Cooler || Selected.kind == BuildCatalog.Kind.WindTurbine || Selected.kind == BuildCatalog.Kind.Photo || Selected.kind == BuildCatalog.Kind.Knife || Selected.kind == BuildCatalog.Kind.Electrode || Selected.kind == BuildCatalog.Kind.Transformer || Selected.kind == BuildCatalog.Kind.Enricher))
        || (OpenCategory >= 0 && OpenCategory != PrintsCategory && BuildCatalog.Categories[OpenCategory].items.Exists(i => i.kind == BuildCatalog.Kind.Wire));

    bool SwitchItem => Selected != null && Selected.kind == BuildCatalog.Kind.Switch;
    /// A pole or a switch is in hand.
    bool PoleItem => SwitchItem || (Selected != null && Selected.kind == BuildCatalog.Kind.Pole);
    static int PoleWide(bool sw) => sw ? PowerSystem.SwitchW : PowerSystem.PoleW;
    Vector2Int PolePos(Vector2 world) => Current.PoleAt(world)?.pos ?? BlockAt(world, PoleWide(SwitchItem), PowerSystem.PoleH);

    void PlaceWiring(Vector2 world)
    {
        if (PoleItem) { PlacePole(HoverPos, SwitchItem); return; }
        if (Selected.kind == BuildCatalog.Kind.Dynamo)
        {
            var w = AxleNear(world);
            if (w == null) Flash("Динамо ставится на ось турбины: наведите курсор на колесо");
            else PlaceDynamo(w.center, Material);
            return;
        }
        var at = Current.Pick(world);
        if (at == null) { Flash(wireFrom == null ? "Провод начинается от зажима: динамо, аккумулятора, опоры, выключателя, трансформатора или бура" : "Здесь нет зажима. Далеко тянуть — поставьте опору"); return; }
        if (wireFrom == null || (wireFrom.Value - at.Value.at).sqrMagnitude < 0.5f) { wireFrom = wireFrom == null ? at.Value.at : (Vector2?)null; wireBack = null; return; }
        if (!PlaceWire(wireFrom.Value, at.Value.at, Material)) return;
        // on from a pole or a switch; at anything else the wire has arrived
        bool on = at.Value.owner is PowerSystem.Pole;
        wireBack = on ? wireFrom : null;
        wireFrom = on ? at.Value.at : (Vector2?)null;
    }

    WheelSystem.Wheel AxleNear(Vector2 p)
    {
        WheelSystem.Wheel best = null;
        foreach (var w in sim.Wheels.List)
            if (Vector2.Distance(w.center, p) < Mathf.Max(w.radius, 8f) && (best == null || Vector2.Distance(w.center, p) < Vector2.Distance(best.center, p))) best = w;
        return best;
    }

    WheelSystem.Wheel AxleAt(Vector2 center) => sim.Wheels.List.Find(w => Vector2.Distance(w.center, center) < 1f);

    /// `radius`: of the wheel, when it is only ordered yet.
    public bool PlaceDynamo(Vector2 center, int mat, float radius = 0f)
    {
        var w = AxleAt(center);
        int was = w?.dynamo ?? 0;
        if (was == mat) { Flash("Такое динамо на этой оси уже стоит"); return false; }
        if (paid == null && Sites.List.Exists(s => s.order == OrderKind.Dynamo && s.behind && Vector2.Distance(s.Center, center) < 1f)) { Flash("Здесь уже идёт стройка"); return false; }
        var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Dynamo, mat);
        float ring = PowerSystem.RingOf(w?.hub ?? WheelSystem.HubOf(radius));
        int n = Mathf.CeilToInt(ring / FluidSim.Cube);
        var mid = Vector2Int.RoundToInt(center / FluidSim.Cube);
        // of another rotor the ring with its coils stays
        var site = new Site { name = "Динамо", cubes = new RectInt(mid - Vector2Int.one * n, Vector2Int.one * 2 * n), behind = true, replaces = was != 0, half = was != 0, spill = center };
        site.cell = (x, y) => new Vector2(x + 0.5f - n, y + 0.5f - n).sqrMagnitude < n * n;
        site.order = OrderKind.Dynamo;
        site.write = s => { s.Write(center); s.WriteMat(mat); s.Write(w?.radius ?? radius); };
        site.clamp = w != null ? PowerSystem.WheelClamp(w.center, w.radius)  : PowerSystem.WheelClamp(center, radius);
        site.ready = () => AxleAt(center) != null;
        site.alive = () => AxleAt(center) != null || Sites.List.Exists(s => s.IsWheel && Vector2.Distance(s.wheelCenter, center) < 1f);
        bool undo = undoing, free = Free;
        WheelSystem.Wheel made = null;
        site.finish = () =>
        {
            made = AxleAt(center);
            if (made == null) { Sites.Return(site); return; }
            var old = made.dynamo != 0 ? BuildCatalog.OptionOf(BuildCatalog.Kind.Dynamo, made.dynamo) : null;
            if (old != null) GiveBack(center, old.item, old.count, undo, free);
            Current.SetDynamo(made, mat);
        };
        site.revert = () =>
        {
            if (made == null || made.dynamo != mat || !sim.Wheels.List.Contains(made)) return;
            if (was != 0) { PlaceDynamo(center, was); return; }
            Current.SetDynamo(made, 0);
            GiveBack(center, o, true, free);
        };
        Order(site, o, o.count);
        return true;
    }

    string PoleBlocked(Vector2Int pos, bool sw = false)
    {
        var r = new RectInt(pos, new Vector2Int(PoleWide(sw), PowerSystem.PoleH));
        if (pos.x < 1 || pos.y < 1 || r.xMax >= FluidSim.CubesW || r.yMax >= FluidSim.CubesH) return "край мира";
        if (Current.Poles.Exists(p => p.Rect.Overlaps(r))) return "здесь уже стоит опора или выключатель";
        if (paid == null && Sites.List.Exists(s => s.order == OrderKind.Pole && s.behind && s.cubes.Overlaps(r))) return "здесь уже идёт стройка";
        return null;
    }

    public static BuildCatalog.Option PolePrice(bool sw) => sw ? BuildCatalog.OptionOf(BuildCatalog.Kind.Switch, Mat.Metal) : BuildCatalog.OptionOf(BuildCatalog.Kind.Pole, Mat.Wood);

    /// `sw`: a switch, one that goes off by itself above `limit` A.
    public bool PlacePole(Vector2Int pos, bool sw = false, float limit = 0f)
    {
        if (OnForeign(new RectInt(pos, new Vector2Int(PoleWide(sw), PowerSystem.PoleH)))) return false;
        string why = PoleBlocked(pos, sw);
        if (why != null) { Flash((sw ? "Выключатель" : "Опору") + " не поставить: " + why); return false; }
        var o = PolePrice(sw);
        var site = new Site { name = sw ? "Выключатель" : "Опора", cubes = new RectInt(pos, new Vector2Int(PoleWide(sw), PowerSystem.PoleH)), cell = (x, y) => true, behind = true, clamp = sw ? PowerSystem.SwitchClamp(pos, 0) : PowerSystem.PoleClamp(pos) };
        if (sw) site.clamp2 = PowerSystem.SwitchClamp(pos, 1);
        site.spill = site.Center;
        site.order = OrderKind.Pole;
        site.write = w => { w.Write(pos); w.Write(sw); w.Write(limit); };
        bool free = Free;
        PowerSystem.Pole made = null;
        site.finish = () => { made = Current.AddPole(pos, sw); if (sw) made.sw.limit = limit; };
        site.revert = () =>
        {
            if (made == null || !Current.Poles.Contains(made)) return;
            Current.RemovePole(made);
            GiveBack(site.Center, o, true, free);
        };
        Order(site, o, o.count);
        return true;
    }

    string WireBlocked(Vector2 a, Vector2 b, int mat)
    {
        float n = PowerSystem.Length(a, b);
        if (n > PowerSystem.WireReach + 0.01f) return $"слишком далеко: {n:0} куб. из {PowerSystem.WireReach}, поставьте опору";
        if (Current.WireBetween(a, b) is PowerSystem.Wire old && old.mat == mat) return "такой провод здесь уже есть";
        if (paid == null && Sites.List.Exists(s => s.order == OrderKind.Wire && s.behind && s.sketch != null && Vector2.Distance(s.Center, PowerSystem.At(a, b, 0.5f)) < 1.5f)) return "здесь уже идёт стройка";
        return null;
    }

    /// Some thing takes wires here, or will when it is built.
    bool Clamps(Vector2 at) => Current.OwnerAt(at) != null || Sites.List.Exists(s => s.clamp is Vector2 c && (c - at).sqrMagnitude < 0.5f || s.clamp2 is Vector2 d && (d - at).sqrMagnitude < 0.5f);

    /// Over a wire of another metal: takes its place, and what was in that comes back.
    public bool PlaceWire(Vector2 a, Vector2 b, int mat = Mat.Copper)
    {
        if (OnForeign(Between(a, b))) return false;
        string why = WireBlocked(a, b, mat);
        if (why != null) { Flash("Провод: " + why); return false; }
        var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Wire, mat);
        var mid = PowerSystem.At(a, b, 0.5f);
        var site = new Site { name = "Провод", cubes = new RectInt(BlockAt(mid, 2, 2), new Vector2Int(2, 2)), cell = (x, y) => true, behind = true, spill = mid, replaces = Current.WireBetween(a, b) != null };
        site.sketch = c => { for (int i = 0; i < 12; i++) Gfx.WorldLine(PowerSystem.At(a, b, i / 12f), PowerSystem.At(a, b, (i + 1) / 12f), 0.5f, new Color(c.r, c.g, c.b, 0.8f)); };
        site.order = OrderKind.Wire;
        site.write = w => { w.Write(a); w.Write(b); w.WriteMat(mat); };
        site.ready = () => Current.OwnerAt(a) != null && Current.OwnerAt(b) != null;
        site.alive = () => Clamps(a) && Clamps(b);
        bool undo = undoing, free = Free;
        int was = 0;
        PowerSystem.Wire made = null;
        site.finish = () =>
        {
            var old = Current.WireBetween(a, b);
            made = Current.AddWire(a, b, mat);
            if (made == null) { Sites.Return(site); return; }
            if (old == null) return;
            was = old.mat;
            Current.RemoveWire(old, false);
            GiveBack(mid, MaterialDB.ItemOf[old.mat], PowerSystem.Kept(old), undo, free);
        };
        site.revert = () =>
        {
            if (made == null || !Current.Wires.Contains(made)) return;
            if (was != 0) { PlaceWire(a, b, was); return; }
            Current.RemoveWire(made, false);
            GiveBack(mid, o.item, PowerSystem.Kept(made), true, free);
        };
        Order(site, o, PowerSystem.WirePrice(a, b));
        return true;
    }

    string WiringStatus()
    {
        string s = Selected.kind == BuildCatalog.Kind.Wire ? (wireFrom == null ? "кликните по зажиму" : "кликните по второму зажиму: от опоры провод пойдёт дальше, ПКМ — закончить")
            : PoleItem ? "ЛКМ — поставить, Esc — отмена" : "ЛКМ по оси турбины, Esc — отмена";
        string rotor = Selected.kind == BuildCatalog.Kind.Dynamo ? $" · ротор: {MaterialDB.Names[Material]}" : Selected.kind == BuildCatalog.Kind.Wire ? $" · {MaterialDB.Names[Material]}, держит до {PowerSystem.Amps(PowerSystem.MetalOf(Material).amps)}" : "";
        return $"<b>{Selected.name}</b>{rotor}   <color=#aaa>{s}</color>";
    }

    /// What a wire here would carry at most, and what it would lose of that.
    string Bears(Vector2 from, Vector2 to)
    {
        var m = PowerSystem.MetalOf(Material);
        int level = Mathf.Max(0, Current.NetOf(Current.OwnerAt(from))?.level ?? 0);
        float volts = PowerSystem.Volts[level], amps = m.amps * PowerSystem.NearLimit;
        return $"<color=#ffd070>до {PowerSystem.Watts(volts * m.amps)} при {PowerSystem.LevelText(level)}, теряет до {amps * m.ohm * PowerSystem.Length(from, to) / volts * 100f:0.#} %</color>";
    }

    static readonly Color BadCol = new Color(1f, 0.3f, 0.25f, 0.8f);

    void DrawWiringGhost(Color border)
    {
        const float C = FluidSim.Cube;
        if (PoleItem)
        {
            var pos = HoverPos;
            string why = PoleBlocked(pos, SwitchItem);
            var col = why != null ? BadCol : new Color(0.75f, 0.52f, 0.36f, 0.8f);
            int wide = PoleWide(SwitchItem);
            float x = (pos.x + wide * 0.5f) * C, y = pos.y * C, top = (pos.y + PowerSystem.PoleH - 0.9f) * C;
            Gfx.WorldLine(new Vector2(x, y), new Vector2(x, y + PowerSystem.PoleH * C), 0.95f, col);
            Gfx.WorldLine(new Vector2(pos.x * C, top), new Vector2((pos.x + wide) * C, top), 0.75f, col);
            if (SwitchItem) Gfx.WorldLine(new Vector2(x, y + 3.2f), new Vector2(x, y + 8.2f), 3.6f, col);
            // how far wires from here reach
            var g = Gfx.ToGui(new Vector2(x, PowerSystem.PoleClamp(pos).y));
            float r = PowerSystem.WireReach * C * Gfx.Ppc;
            for (int k = 0; k < 48; k++)
            {
                float a = k * Mathf.PI / 24f;
                Fill(new Rect(g.x + Mathf.Cos(a) * r - 1.5f, g.y + Mathf.Sin(a) * r - 1.5f, 3f, 3f), new Color(1f, 0.8f, 0.4f, 0.55f));
            }
            DrawCursorLabel(why != null ? $"<color=#ff7a6a>{why}</color>" : CostText(Option.count) + $"   провода до {PowerSystem.WireReach} куб.");
            return;
        }
        if (Selected.kind == BuildCatalog.Kind.Dynamo)
        {
            // every place it can go to
            float glow = 0.55f + 0.25f * Mathf.Sin(Time.unscaledTime * 4f);
            foreach (var o in sim.Wheels.List)
            {
                if (o.dynamo == Material || o.dynamo != 0 && Material != Mat.Steel) continue;
                Gfx.Ring(o.center, Mathf.Max(o.hub + 2.5f, 5f), 0.9f, new Color(0.35f, 1f, 0.4f, glow));
                Gfx.Ring(o.center, o.radius + 1f, 0.35f, new Color(0.35f, 1f, 0.4f, glow * 0.6f));
            }
            var w = AxleNear(hoverWorld);
            var c = w?.center ?? hoverWorld;
            PowerSystem.DrawDynamo(c, w?.hub ?? 3f, w?.angle ?? 0f, Material, 0f, w == null ? 0.35f : 0.7f);
            float kick = Material == Mat.Steel ? PowerSystem.SteelGain : 1f;
            DrawCursorLabel(w == null ? "<color=#ff7a6a>нужна ось турбины</color>"
                : w.dynamo == Material ? "<color=#aaa>такое динамо уже стоит</color>"
                : w.dynamo != 0 ? $"заменить ротор: {Option.count} × {MaterialDB.Names[Option.item]}, катушки останутся, тока ×{kick / (w.dynamo == Mat.Steel ? PowerSystem.SteelGain : 1f):0.##}"
                : CostText(Option.count));
            return;
        }
        var at = Current.Pick(hoverWorld);
        if (at != null) PowerSystem.DrawClamp(at.Value.at, true);
        if (wireFrom == null) { DrawCursorLabel(at == null ? "<color=#aaa>кликните по зажиму</color>" : "отсюда"); return; }
        Vector2 from = wireFrom.Value, to = at?.at ?? hoverWorld;
        bool same = (from - to).sqrMagnitude < 0.5f;
        PowerSystem.DrawClamp(from, true);
        string no = same ? null : WireBlocked(from, to, Material);
        for (int i = 0; i < 16 && !same; i++) Gfx.WorldLine(PowerSystem.At(from, to, i / 16f), PowerSystem.At(from, to, (i + 1) / 16f), 0.5f, no != null ? BadCol : Color.Lerp(PowerSystem.LookOf(Material).c, new Color(1f, 1f, 0.9f, at == null ? 0.5f : 1f), at == null ? 0.2f : 0.35f));
        DrawCursorLabel(same ? "<color=#aaa>ведите ко второму зажиму, ПКМ — закончить</color>" : no != null ? $"<color=#ff7a6a>{no}</color>"
            : $"{(Current.WireBetween(from, to) != null ? "заменить, " : "")}{PowerSystem.Length(from, to):0} куб.: {CostText(PowerSystem.WirePrice(from, to))}   {Bears(from, to)}" + (at == null ? "   <color=#aaa>нужен зажим</color>" : ""));
    }
}
