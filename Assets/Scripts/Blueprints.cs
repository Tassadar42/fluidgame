using System;
using System.Collections.Generic;
using UnityEngine;

/// A saved piece of the player's own buildings. Positions are cubes from its bottom left corner.
public class Blueprint
{
    public struct CubeAt { public Vector2Int at; public int mat, flags; }
    public class MachineAt { public Vector2Int at; public MachineKind kind; public int turn, mat; public Recipe recipe; public ulong[] masks; }
    public struct DrillAt { public Vector2Int at; public int mat; }
    public class ValveAt { public Vector2Int at; public int rot, mat, belt; public bool filter; public ulong mask, cells; }
    public struct WheelAt { public Vector2 center; public float radius; public int mat; }

    public string name;
    public Vector2Int size;
    public readonly List<CubeAt> cubes = new List<CubeAt>();
    public readonly List<MachineAt> machines = new List<MachineAt>();
    public readonly List<DrillAt> drills = new List<DrillAt>();
    public readonly List<ValveAt> valves = new List<ValveAt>();
    public readonly List<WheelAt> wheels = new List<WheelAt>();
    public readonly SortedDictionary<int, int> price = new SortedDictionary<int, int>();    // item -> pieces, about
    public Texture2D picture;                                                              // one pixel per cube
    public bool Empty => cubes.Count + machines.Count + drills.Count + valves.Count + wheels.Count == 0;
}

/// Blueprints: a frame dragged over buildings saves what the player built there, a click puts all of it up elsewhere.
/// - Saved are walls and lines with their looks, and the machines, drills, valves and turbines wholly inside the frame
///   with their recipes and filters; natural ground, goods and liquids are not.
/// - Placing is all or nothing: every cube has to be free. It makes ordinary orders (Site), paid like any other.
/// - How many can be kept is an upgrade. They live as long as the game runs.
public partial class BuildUI
{
    public const int MaxPrintSide = 96;
    const int PrintsPerPage = 7;
    public static int PrintsCategory => BuildCatalog.Categories.Count - 1;

    public readonly List<Blueprint> Prints = new List<Blueprint>();
    public Upgrades Ups;
    Blueprint stamp;                // the one on the cursor
    bool capturing, framing;
    Vector2Int frameFrom, frameTo;
    int printNo, printPage;

    public bool PrintMode => capturing || stamp != null;

    void EndPrint() { capturing = framing = false; stamp = null; }

    public void StartCapture()
    {
        if (Ups.BlueprintSlots == 0) { Flash("Сначала откройте «Чертежи» в улучшениях (U)"); return; }
        if (Prints.Count >= Ups.BlueprintSlots) { Flash($"Все места заняты ({Prints.Count}): удалите ненужный чертёж или улучшите «Чертежи» (U)"); return; }
        Deselect();
        capturing = true;
        Picked?.Invoke();
    }

    public void PickPrint(Blueprint b)
    {
        Deselect();
        stamp = b;
        Picked?.Invoke();
    }

    /// Mouse in the world while framing or placing.
    public void HandlePrint(Vector2 world, bool down, bool held)
    {
        if (!frozenHover) hoverWorld = world;
        if (stamp != null)
        {
            RefreshPrintHover();
            if (!down) return;
            doing = act = new Deed { free = Free, gen = Sites.Generation };
            PlacePrint(stamp, StampAt);
            doing = null;
            return;
        }
        var q = CubeAt(world);
        if (down) { frameFrom = q; framing = true; }
        if (!framing) return;
        frameTo = new Vector2Int(Mathf.Clamp(q.x, frameFrom.x - MaxPrintSide + 1, frameFrom.x + MaxPrintSide - 1), Mathf.Clamp(q.y, frameFrom.y - MaxPrintSide + 1, frameFrom.y + MaxPrintSide - 1));
        if (held) return;
        framing = false;
        Capture(Framed);
    }

    RectInt Framed { get { var lo = Vector2Int.Min(frameFrom, frameTo); return new RectInt(lo, Vector2Int.Max(frameFrom, frameTo) - lo + Vector2Int.one); } }

    public void RefreshPrintHover() { if (stamp != null) view.Follow(StampAt.y - 1, StampAt.y + stamp.size.y + 1); }

    public Vector2Int StampAt => BlockAt(hoverWorld, stamp.size.x, stamp.size.y);

    static bool Inside(RectInt r, RectInt o) => o.xMin >= r.xMin && o.yMin >= r.yMin && o.xMax <= r.xMax && o.yMax <= r.yMax;

    // ------------------------------------------------------------ saving
    public void Capture(RectInt r)
    {
        int gen = Sites.Generation;
        var v = new CubeView(sim);
        v.Read(r.yMin, r.yMax - 1, ok =>
        {
            if (!ok || gen != Sites.Generation || Prints.Count >= Ups.BlueprintSlots) return;
            var b = new Blueprint();
            bool cutOff = false;
            Vector2Int lo = r.max, hi = r.min;
            void Grow(RectInt o) { lo = Vector2Int.Min(lo, o.min); hi = Vector2Int.Max(hi, o.max); }
            bool Take(RectInt o)
            {
                if (Inside(r, o)) { Grow(o); return true; }
                cutOff |= r.Overlaps(o);
                return false;
            }
            foreach (var m in Machines.List)
                if (Take(m.Rect)) b.machines.Add(new Blueprint.MachineAt { at = m.origin, kind = m.kind, turn = m.turn, mat = m.mat, recipe = m.recipe, masks = m.ports.ConvertAll(p => p.mask).ToArray() });
            foreach (var d in Drills.List) if (Take(DrillSystem.Footprint(d.pos))) b.drills.Add(new Blueprint.DrillAt { at = d.pos, mat = d.mat });
            foreach (var l in Valves.List)
                if (Take(ValveSystem.Bounds(l))) b.valves.Add(new Blueprint.ValveAt { at = l.pos, rot = l.rot, mat = l.mat, filter = l.filter, mask = l.mask, cells = l.cells, belt = l.belt });
            foreach (var w in sim.Wheels.List)
            {
                const float C = FluidSim.Cube;
                var a = new Vector2Int(Mathf.FloorToInt((w.center.x - w.radius) / C), Mathf.FloorToInt((w.center.y - w.radius) / C));
                var z = new Vector2Int(Mathf.CeilToInt((w.center.x + w.radius) / C), Mathf.CeilToInt((w.center.y + w.radius) / C));
                if (Take(new RectInt(a, z - a))) b.wheels.Add(new Blueprint.WheelAt { center = w.center, radius = w.radius, mat = w.mat });
            }
            for (int y = Mathf.Max(0, r.yMin); y < Mathf.Min(r.yMax, FluidSim.CubesH); y++)
            for (int x = Mathf.Max(0, r.xMin); x < Mathf.Min(r.xMax, FluidSim.CubesW); x++)
            {
                var q = new Vector2Int(x, y);
                uint m = v.MatAt(q), f = v.FlagsAt(q);
                if (Buildable(m) || (f & BuildCatalog.FlagBuilt) == 0 || (f & BuildCatalog.FlagValve) != 0 || Taken(q)) continue;
                b.cubes.Add(new Blueprint.CubeAt { at = q, mat = (int)m, flags = (int)(f & (LookFlags | BuildCatalog.FlagBuilt)) });
                Grow(new RectInt(q, Vector2Int.one));
            }
            if (b.Empty) { Flash("В рамке нет ничего построенного"); return; }
            // from here on everything counts from the corner
            b.size = hi - lo;
            for (int i = 0; i < b.cubes.Count; i++) { var c = b.cubes[i]; c.at -= lo; b.cubes[i] = c; }
            foreach (var m in b.machines) m.at -= lo;
            for (int i = 0; i < b.drills.Count; i++) { var d = b.drills[i]; d.at -= lo; b.drills[i] = d; }
            foreach (var l in b.valves) l.at -= lo;
            for (int i = 0; i < b.wheels.Count; i++) { var w = b.wheels[i]; w.center -= (Vector2)lo * FluidSim.Cube; b.wheels[i] = w; }
            Reckon(b);
            b.picture = Paint(b);
            b.name = $"Чертёж {++printNo}";
            Prints.Add(b);
            printPage = (Prints.Count - 1) / PrintsPerPage;
            OpenCategory = PrintsCategory;
            capturing = false;
            if (cutOff) Flash("Механизмы, которые попали в рамку не целиком, в чертёж не вошли");
        });
    }

    static void Reckon(Blueprint b)
    {
        void Pay(int item, int n) { b.price.TryGetValue(item, out int had); b.price[item] = had + n; }
        var byItem = new Dictionary<int, int>();
        foreach (var c in b.cubes) { int item = MaterialDB.ItemOf[c.mat]; byItem.TryGetValue(item, out int had); byItem[item] = had + 1; }
        foreach (var kv in byItem) Pay(kv.Key, BuildCatalog.CubePrice(kv.Value));
        foreach (var m in b.machines) { var o = MachineSystem.PriceOf(m.kind, m.mat); Pay(o.item, o.count); }
        foreach (var d in b.drills) { var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Drill, d.mat); Pay(o.item, o.count); }
        foreach (var l in b.valves) Pay(MaterialDB.ItemOf[l.mat], ValvePrice);
        foreach (var w in b.wheels) Pay(MaterialDB.ItemOf[w.mat], TurbinePrice(w.radius));
    }

    Texture2D Paint(Blueprint b)
    {
        int w = b.size.x, h = b.size.y;
        var px = new Color[w * h];
        void Dot(int x, int y, Color c) { if (x >= 0 && y >= 0 && x < w && y < h) { c.a = 1f; px[y * w + x] = c; } }
        Color Col(int mat) => sim.MatTable[mat].color;
        foreach (var l in b.wheels)
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var d = new Vector2(x + 0.5f, y + 0.5f) * FluidSim.Cube - l.center;
                float r = d.magnitude, a = Mathf.Atan2(d.y, d.x);
                if (r < Mathf.Max(4f, l.radius * 0.15f) || (r < l.radius && Mathf.Abs(Mathf.Repeat(a, Mathf.PI / 3f) - Mathf.PI / 6f) * r < 1.6f)) Dot(x, y, Col(l.mat));
            }
        foreach (var c in b.cubes) Dot(c.at.x, c.at.y, (c.flags & BuildCatalog.FlagConveyor) != 0 && ((c.at.x + c.at.y) & 1) == 0 ? Gfx.Shade(Col(c.mat), 0.6f) : Col(c.mat));
        foreach (var m in b.machines)
        {
            var s = MachineSystem.CubesOf(m.kind);
            for (int y = 0; y < s.y; y++)
            for (int x = 0; x < s.x; x++) if (MachineSystem.Body(m.kind, (m.turn & 1) == 1, x, y)) Dot(m.at.x + x, m.at.y + y, Color.Lerp(Col(m.mat), Color.white, 0.15f));
            foreach (var p in MachineSystem.LayoutPorts(m.kind, m.at, m.turn)) Dot(p.cube.x, p.cube.y, p.output ? MachineSystem.OutCol : MachineSystem.InCol);
        }
        foreach (var d in b.drills)
        {
            var f = DrillSystem.Footprint(d.at);
            for (int y = 0; y < f.height; y++)
            for (int x = 0; x < f.width; x++) if (DrillSystem.Body(x, y)) Dot(f.x + x, f.y + y, Col(d.mat));
        }
        foreach (var l in b.valves)
            for (int i = 0; i < N * N; i++) if (((l.cells >> i) & 1ul) != 0) Dot(l.at.x + i % N, l.at.y + i / N, Color.Lerp(Col(l.mat), new Color(1f, 0.8f, 0.3f), 0.35f));
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        t.SetPixels(px);
        t.Apply();
        return t;
    }

    void DeletePrint(Blueprint b)
    {
        if (stamp == b) stamp = null;
        Prints.Remove(b);
        UnityEngine.Object.Destroy(b.picture);
        printPage = Mathf.Clamp(printPage, 0, Mathf.Max(0, (Prints.Count - 1) / PrintsPerPage));
    }

    // ------------------------------------------------------------ placing
    static BuildCatalog.Item ItemOf(BuildCatalog.Kind kind, bool filter = false)
    {
        foreach (var c in BuildCatalog.Categories) { var it = c.items.Find(i => i.kind == kind && i.filter == filter); if (it != null) return it; }
        return null;
    }

    /// What cubes with these flags are ordered as.
    static BuildCatalog.Item ItemOf(int flags)
    {
        List<BuildCatalog.Item> plat = BuildCatalog.Categories[0].items, logi = BuildCatalog.Categories[6].items;
        return (flags & BuildCatalog.FlagConveyor) != 0 ? logi[0] : (flags & BuildCatalog.FlagTrough) != 0 ? logi[4]
            : (flags & BuildCatalog.FlagSlope) != 0 ? plat[plat.Count - 1] : plat[0];
    }

    /// The first building in it that is not opened yet.
    BuildCatalog.Item LockedIn(Blueprint b)
    {
        bool Shut(BuildCatalog.Item it) => it != null && Ups.Locked(it);
        if (b.drills.Count > 0 && Shut(ItemOf(BuildCatalog.Kind.Drill))) return ItemOf(BuildCatalog.Kind.Drill);
        if (b.wheels.Count > 0 && Shut(ItemOf(BuildCatalog.Kind.Turbine))) return ItemOf(BuildCatalog.Kind.Turbine);
        foreach (var l in b.valves) if (Shut(ItemOf(BuildCatalog.Kind.Valve, l.filter))) return ItemOf(BuildCatalog.Kind.Valve, l.filter);
        foreach (var m in b.machines) if (Shut(ItemOf(MachineSystem.CatalogKind(m.kind)))) return ItemOf(MachineSystem.CatalogKind(m.kind));
        return null;
    }

    /// Why it cannot stand at `o` (its bottom left corner), null if it can. `bad` gets the cubes in the way.
    string PrintBlocked(Blueprint b, Vector2Int o, List<Vector2Int> bad)
    {
        bad?.Clear();
        if (!Free && LockedIn(b) is BuildCatalog.Item shut) return $"в нём есть закрытое: {shut.name}. Откройте в улучшениях (U)";
        if (o.x < 1 || o.y < 1 || o.x + b.size.x >= FluidSim.CubesW || o.y + b.size.y >= FluidSim.CubesH) return "край мира";
        if (!view.Covers(o.y, o.y + b.size.y - 1)) return "";         // not read yet
        int taken = 0;
        bool lane = false, clash = false;
        void Test(Vector2Int q)
        {
            bool inLane = OnShotLane(q);
            lane |= inLane;
            if (!inLane && Buildable(view.MatAt(q)) && !Sites.Covers(q)) return;
            taken++;
            bad?.Add(q);
        }
        void Body(RectInt r, Func<int, int, bool> cell)
        {
            for (int y = 0; y < r.height; y++)
            for (int x = 0; x < r.width; x++) if (cell(x, y)) Test(r.min + new Vector2Int(x, y));
        }
        foreach (var c in b.cubes) Test(o + c.at);
        string sky = null;
        foreach (var m in b.machines)
        {
            Body(new RectInt(o + m.at, MachineSystem.CubesOf(m.kind)), (x, y) => MachineSystem.Body(m.kind, (m.turn & 1) == 1, x, y));
            foreach (var p in MachineSystem.Parts(m.kind, o + m.at)) clash |= Machines.Overlaps(p) || Drills.Overlaps(p) || Sites.Overlaps(p);
            if (m.kind == MachineKind.Launcher) sky ??= SkyBlocked(o + m.at);
        }
        foreach (var d in b.drills)
        {
            var f = DrillSystem.Footprint(o + d.at);
            Body(f, DrillSystem.Body);
            clash |= Machines.Overlaps(f) || Drills.Overlaps(f) || Sites.Overlaps(f);
        }
        foreach (var l in b.valves) Body(new RectInt(o + l.at, new Vector2Int(N, N)), (x, y) => ((l.cells >> (y * N + x)) & 1ul) != 0);
        foreach (var w in b.wheels) lane |= LaneHit((Vector2)o * FluidSim.Cube + w.center, w.radius);
        if (lane) return "здесь пролетает снаряд масс-драйвера";
        if (sky != null) return sky;
        if (clash) return "мешает другой механизм или стройка";
        if (taken > 0) return $"занято {taken} куб.";
        if (b.valves.Count > 0 && Valves.List.Count + b.valves.Count >= FluidSim.MaxValves) return "слишком много клапанов";
        if (b.wheels.Count > 0 && sim.Wheels.Count + b.wheels.Count > WheelSystem.Max) return "слишком много турбин";
        return null;
    }

    public bool PlacePrint(Blueprint b, Vector2Int o)
    {
        string why = PrintBlocked(b, o, null);
        if (why != null) { if (why != "") Flash($"{b.name}: {why}"); return false; }
        foreach (var m in b.machines)
            PlaceMachine(o + m.at, m.kind, m.turn, m.mat, made =>
            {
                if (m.recipe != null) Machines.SetRecipe(made, m.recipe);
                for (int i = 0; i < made.ports.Count; i++) made.ports[i].mask = m.masks[i];
            });
        foreach (var d in b.drills) PlaceDrill(o + d.at, d.mat);
        foreach (var l in b.valves) PlaceValve(o + l.at, ItemOf(BuildCatalog.Kind.Valve, l.filter), l.rot, l.mat, made => Valves.SetMask(made, l.mask), l.belt);
        foreach (var w in b.wheels) PlaceTurbine((Vector2)o * FluidSim.Cube + w.center, w.radius, w.mat);
        // cubes: a site for every 8 x 8 square of one material and kind
        var pieces = new Dictionary<(int, int, int, BuildCatalog.Item), List<Step>>();
        foreach (var c in b.cubes)
        {
            var it = ItemOf(c.flags);
            var key = (c.at.x / 8, c.at.y / 8, c.mat, it);
            if (!pieces.TryGetValue(key, out var list)) pieces[key] = list = new List<Step>();
            list.Add(new Step { q = o + c.at, act = Act.Fill, flags = c.flags });
        }
        foreach (var p in pieces) OrderPiece(p.Value, p.Key.Item4, p.Key.Item3, view, Free, doing);
        return true;
    }

    // ------------------------------------------------------------ drawing
    readonly List<Vector2Int> badCubes = new List<Vector2Int>();
    (Blueprint, Vector2Int, int, int, int, bool, int) printKey;
    string printWhy;

    void DrawPrintPreview(bool mouseOverUI)
    {
        if (capturing)
        {
            var c = new Color(0.45f, 0.75f, 1f);
            if (framing)
            {
                var f = Framed;
                var r = MachineSystem.GuiRect(f);
                Gfx.Fill(r, new Color(c.r, c.g, c.b, 0.14f));
                Gfx.Frame(r, c, 2f);
                DrawCursorLabel($"{f.width}×{f.height} куб." + (f.width >= MaxPrintSide || f.height >= MaxPrintSide ? " (больше нельзя)" : ""));
            }
            else if (!mouseOverUI) DrawCursorLabel("Обведите постройки рамкой: зажмите ЛКМ и ведите");
            return;
        }
        DrawLanes(null);
        if (mouseOverUI && !frozenHover) return;
        var o = StampAt;
        // thousands of cubes: looked at again only when something may have changed
        var key = (stamp, o, view.Stamp, Sites.List.Count, Machines.List.Count, Free, hardFrame);
        if (!key.Equals(printKey) || printWhy == "") { printKey = key; printWhy = PrintBlocked(stamp, o, badCubes); }
        if (stamp.machines.Exists(m => m.kind == MachineKind.Launcher)) FollowSky();
        var box = MachineSystem.GuiRect(new RectInt(o, stamp.size));
        bool bad = !string.IsNullOrEmpty(printWhy);
        var prev = GUI.color;
        GUI.color = bad ? new Color(1f, 0.6f, 0.55f, 0.55f) : new Color(1f, 1f, 1f, 0.7f);
        GUI.DrawTexture(box, stamp.picture);
        GUI.color = prev;
        for (int i = 0; i < badCubes.Count && i < 600; i++) Gfx.Fill(Gfx.CubeRect(badCubes[i].x, badCubes[i].y), new Color(1f, 0.25f, 0.2f, 0.6f));
        Gfx.Frame(box, bad ? new Color(1f, 0.3f, 0.25f, 0.8f) : new Color(0.45f, 0.75f, 1f, 0.8f), 1f);
        DrawCursorLabel(bad ? $"<color=#ff7a6a>{printWhy}</color>" : Free ? $"{stamp.name}: бесплатно" : $"{stamp.name}: {PrintPrice(stamp, ", ")}");
    }

    string PrintPrice(Blueprint b, string sep)
    {
        var s = new List<string>();
        foreach (var kv in b.price)
        {
            int have = Machines.InStorages(kv.Key);
            s.Add($"<color={(have >= kv.Value ? "#8fe08f" : "#ffd070")}>{kv.Value} × {MaterialDB.Names[kv.Key]}</color>");
        }
        return string.Join(sep, s);
    }

    int PrintSlotsShown => Mathf.Max(6, 1 + Mathf.Clamp(Prints.Count - printPage * PrintsPerPage, 0, PrintsPerPage));     // 6: room for the heading

    /// The section of the build menu: the button that saves, then the saved ones.
    void DrawPrints(Vector2 mouse, ref string hoverText, ref Rect hoverAnchor)
    {
        int slots = Ups.BlueprintSlots;
        var first = new Rect(itemsRect.x + 8, itemsRect.y + 26, ItemW, ItemH);
        var prev = GUI.backgroundColor;
        GUI.backgroundColor = capturing ? new Color(1f, 0.8f, 0.35f) : slots == 0 ? new Color(0.5f, 0.5f, 0.52f) : Color.white;
        if (GUI.Button(first, GUIContent.none, itemButton)) { if (capturing) EndPrint(); else StartCapture(); }
        GUI.backgroundColor = prev;
        if (capturing) Frame(first, Gold, 2f);
        GUI.DrawTexture(new Rect(first.center.x - 20, first.y + 6, 40, 40), ToolIcons.Blueprint);
        if (slots == 0) GUI.DrawTexture(new Rect(first.center.x + 6, first.y + 26, 22, 22), ToolIcons.Lock);
        DrawSlotKey(first, 0);
        GUI.Label(new Rect(first.x + 2, first.y + 48, first.width - 4, 34), "Сохранить чертёж", labelCenter);
        if (first.Contains(mouse))
        {
            hoverText = "<b>Сохранить чертёж</b>\nОбведите рамкой свои постройки: стены, ленты, желоба и механизмы целиком вместе с рецептами и фильтрами. " +
                (slots == 0 ? "\n<color=#ffb060>Откройте «Чертежи» в улучшениях (U)</color>" : $"\nЗанято мест: <b>{Prints.Count} из {slots}</b>");
            hoverAnchor = first;
        }
        for (int k = 0; k < PrintsPerPage && printPage * PrintsPerPage + k < Prints.Count; k++)
        {
            var b = Prints[printPage * PrintsPerPage + k];
            var r = new Rect(itemsRect.x + 8 + (k + 1) * (ItemW + 4), itemsRect.y + 26, ItemW, ItemH);
            var del = new Rect(r.xMax - 18, r.y + 2, 16, 16);
            if (GUI.Button(del, "×", labelCenter)) { DeletePrint(b); return; }      // before the big button: it is on top of it
            GUI.backgroundColor = stamp == b ? new Color(1f, 0.8f, 0.35f) : Color.white;
            if (GUI.Button(r, GUIContent.none, itemButton)) { if (stamp == b) EndPrint(); else PickPrint(b); }
            GUI.backgroundColor = prev;
            if (stamp == b) Frame(r, Gold, 2f);
            float s = Mathf.Min((r.width - 14f) / b.size.x, 44f / b.size.y);
            GUI.DrawTexture(new Rect(r.center.x - b.size.x * s * 0.5f, r.y + 27 - b.size.y * s * 0.5f, b.size.x * s, b.size.y * s), b.picture);
            GUI.Label(new Rect(r.x + 2, r.y + 54, r.width - 4, 28), b.name, labelCenter);
            DrawSlotKey(r, k + 1);
            Fill(del, new Color(0.35f, 0.1f, 0.08f, del.Contains(mouse) ? 1f : 0.7f));
            GUI.Label(new Rect(del.x, del.y - 1, del.width, 18), "×", labelCenter);
            if (r.Contains(mouse))
            {
                hoverText = del.Contains(mouse) ? $"Удалить «{b.name}»" : $"<b>{b.name}</b>  <color=#aaa>{b.size.x}×{b.size.y} кубов</color>\n<b>Цена:</b>\n{PrintPrice(b, "\n")}\n<color=#aaa>Клик — взять, потом ЛКМ в мире — поставить целиком</color>";
                hoverAnchor = r;
            }
        }
        int pages = (Prints.Count + PrintsPerPage - 1) / PrintsPerPage;
        if (pages < 2) return;
        var pr = new Rect(itemsRect.xMax - 96, itemsRect.y + 4, 88, 20);
        if (GUI.Button(new Rect(pr.x, pr.y, 22, 20), "<")) printPage = Mathf.Max(0, printPage - 1);
        GUI.Label(new Rect(pr.x + 22, pr.y + 2, 44, 18), $"{printPage + 1}/{pages}", labelCenter);
        if (GUI.Button(new Rect(pr.x + 66, pr.y, 22, 20), ">")) printPage = Mathf.Min(pages - 1, printPage + 1);
    }
}
