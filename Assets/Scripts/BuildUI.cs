using System.Text;
using UnityEngine;

/// Build menu in the style of PC strategy games: a bar of categories at the bottom, the open category's
/// items above it, on the right the materials the selected building can be made of (with the stock in the
/// storages and a details popup), a ghost of the item under the cursor. Things stand on any cube; lines and snapping
/// are in BuildLine.cs. A placed building is an order (Site): it
/// is paid from the storages or by hand, unless building is free.
public partial class BuildUI
{
    const int N = BuildCatalog.N;

    readonly FluidSim sim;

    public bool Free;                     // debug: everything is built at once for nothing
    public int OpenCategory = -1;
    public BuildCatalog.Item Selected;
    public int Rotation;                  // clockwise quarter turns
    public int Material = Mat.Wood;       // of the selected building
    float plainRadius = 40f, bigRadius = 60f;
    /// Of the turbine being placed: a big one keeps a size of its own.
    public float TurbineRadius { get => BigSelected ? bigRadius : plainRadius; set { if (BigSelected) bigRadius = value; else plainRadius = value; } }
    bool BigSelected => Selected != null && Selected.kind == BuildCatalog.Kind.BigTurbine;
    int TurbineRows => BigSelected ? WheelSystem.BigRows : 1;
    public int ForceHoverMaterial = -1;   // autotest screenshots: show this material's popup
    bool frozenHover;                     // autotest screenshots: ghost at a fixed point instead of the mouse

    public Vector2Int GhostAt => HoverPos;
    public void Thaw() { frozenHover = false; }
    public void FreezeHover(Vector2 world) { frozenHover = true; hoverWorld = world; }
    public void RefreshHover()
    {
        if (Selected == null) return;
        var q = CubeAt(hoverWorld);
        int low = q.y - 8, high = q.y + 8;
        if (MachineItem || IsDrill(Selected)) high = q.y + GhostHeight + SnapRadius + 1;
        if (Selected.kind == BuildCatalog.Kind.Launcher) FollowSky();
        if (Selected.kind == BuildCatalog.Kind.Planter) low = q.y - MachineSystem.MaxDrop - SnapRadius - 1;      // the ghost looks for the ground
        if (stroke && Selected.line) { low = Mathf.Min(low, strokeFrom.y - 8); high = Mathf.Max(high, strokeFrom.y + 8); }
        if (BeltItem) (low, high) = RouteRows(clicked != null ? CubeAt(clicked.Value) : q);
        view.Follow(Mathf.Max(low, q.y - MaxRun - 8), Mathf.Min(high, q.y + MaxRun + 8));
    }

    public bool Active => Selected != null;
    /// A belt or a trough is on the cursor: the world shows its grid to aim by.
    public bool WantsGrid => Selected != null && Selected.line && (Selected.kind == BuildCatalog.Kind.Conveyor || Selected.trough);
    public bool TurbineSelected => Selected != null && (Selected.kind == BuildCatalog.Kind.Turbine || BigSelected);
    bool TileItem => Selected != null && (Selected.kind == BuildCatalog.Kind.Shape || Selected.kind == BuildCatalog.Kind.Conveyor || Selected.kind == BuildCatalog.Kind.Valve);
    bool WiringItem => Selected != null && (Selected.kind == BuildCatalog.Kind.Wire || Selected.kind == BuildCatalog.Kind.Pole || Selected.kind == BuildCatalog.Kind.Switch || Selected.kind == BuildCatalog.Kind.Dynamo);
    bool LampItem => Selected != null && Selected.kind == BuildCatalog.Kind.Lamp;
    bool MachineItem => Selected != null && IsMachine(Selected);
    static bool IsDrill(BuildCatalog.Item it) => it.kind == BuildCatalog.Kind.Drill || it.kind == BuildCatalog.Kind.BigDrill;
    static int ShaftW(BuildCatalog.Item it) => DrillSystem.ShaftW(it.kind == BuildCatalog.Kind.BigDrill);
    static bool IsMachine(BuildCatalog.Item it) => MachineSystem.IsMachine(it.kind);
    /// R turns a cooler, an emitter and a photocell all the way round: every other time it stands upright.
    MachineKind KindOf(BuildCatalog.Item it) => MachineSystem.KindOf(it.kind) + (AllRound(it) ? Rotation & 1 : 0);
    static bool AllRound(BuildCatalog.Item it) => it.kind == BuildCatalog.Kind.Cooler || it.kind == BuildCatalog.Kind.Emitter || it.kind == BuildCatalog.Kind.Photo;      // their upright kind comes right after the lying one
    static bool Loose(BuildCatalog.Item it) => AllRound(it) || it.kind == BuildCatalog.Kind.Gate || it.kind == BuildCatalog.Kind.Drive || it.kind == BuildCatalog.Kind.Mirrors || it.kind == BuildCatalog.Kind.Transformer || Plain(it);    // no belt has a say in how it is turned
    /// Looks the same both ways: R does nothing.
    static bool Plain(BuildCatalog.Item it) => it.kind == BuildCatalog.Kind.WindTurbine || it.kind == BuildCatalog.Kind.Knife || it.kind == BuildCatalog.Kind.Electrode;
    public int GateLength = 8, DriveLength = 2 * BuildCatalog.N;
    /// Storage and sawmill: R mirrors them (left and right swapped).
    public bool Mirrored => (Rotation & 1) == 1;
    /// Machine.turn of the ghost.
    int Turn => autoTurn >= 0 ? autoTurn : Selected.kind == BuildCatalog.Kind.Crossing ? Rotation & 3 : Selected.kind == BuildCatalog.Kind.Gate ? MachineSystem.GateTurn(Rotation, GateLength) : Selected.kind == BuildCatalog.Kind.Drive ? MachineSystem.DriveTurn(Rotation, DriveLength)
        : AllRound(Selected) ? Rotation >> 1 & 1 : Plain(Selected) ? 0 : Rotation & 1;
    /// The turn of a valve's ghost.
    int ValveTurn => autoTurn >= 0 ? autoTurn : Rotation;

    public DrillSystem Drills;
    public ValveSystem Valves;
    public MachineSystem Machines;
    public ConstructionSystem Sites;
    public LampSystem Lamps;
    public PowerSystem Current;
    public Land Land;
    public System.Action Picked;            // an item was picked: the sandbox drops its other tools

    string flash;
    float flashUntil;
    Vector2 hoverWorld;

    // layout (screen / GUI coordinates, y down), recomputed every OnGUI
    Rect barRect, itemsRect, paletteRect, statusRect, coinRect, upgradesRect, snapRect;
    public float RightTop = 46f;            // where the panel of materials begins: under the money and what else is there
    public System.Action OpenUpgrades;
    public System.Func<string, bool> Marked = _ => false;       // the guide points at a button
    float itemW = 76f, optionH = 44f, catW = 96f;
    int stockColumns = 1;
    const float PaletteW = 186f, CatH = 40f, ItemH = 84f;

    public BuildUI(FluidSim sim) { this.sim = sim; view = new CubeView(sim); }

    public bool IsOverUI(Vector2 gui) =>
        barRect.Contains(gui) || paletteRect.Contains(gui) || coinRect.Contains(gui) || upgradesRect.Contains(gui) || (OpenCategory >= 0 && itemsRect.Contains(gui)) || (Active && (statusRect.Contains(gui) || snapRect.Contains(gui)));

    /// Esc has something to take back here.
    public bool CanCancel => stroke || Routing || framing || PrintMode || Selected != null || OpenCategory >= 0;

    /// The areas of the screen it takes, for popups that must not cover them.
    public void AddRects(System.Collections.Generic.List<Rect> to)
    {
        to.Add(barRect); to.Add(paletteRect); to.Add(coinRect); to.Add(upgradesRect);
        if (OpenCategory >= 0) to.Add(itemsRect);
    }

    public void Flash(string text) { flash = text; flashUntil = Time.unscaledTime + 2.5f; }

    public void Select(BuildCatalog.Item item)
    {
        if (item != null && !Free && Ups.Locked(item))
        {
            var u = Ups.For(item);
            Flash($"{item.name}: откройте в улучшениях (U), до него {u.PathCost} мон.");
            return;
        }
        if (Selected != item) handTurn = false;
        autoTurn = -1;
        Selected = item;
        stroke = false;
        DropRoute();
        EndPrint();
        if (item == null) return;
        // the material picked for this building last time, else the last one picked at all if it can be made of it
        int want = lastMaterial.TryGetValue(item.kind, out int last) ? last : picked;
        Material = System.Array.Exists(item.options, o => o.mat == want && (Free || !Ups.Locked(item, o.mat))) ? want : item.options[0].mat;
        Picked?.Invoke();
    }

    // What the player picked, kept with the world. Not the same as Material: a crusher is of stone only because it
    // cannot be of wood, the wall after it is of wood again.
    readonly System.Collections.Generic.Dictionary<BuildCatalog.Kind, int> lastMaterial = new System.Collections.Generic.Dictionary<BuildCatalog.Kind, int>();
    int picked = Mat.Wood;

    public void PickMaterial(int mat)
    {
        if (Selected != null && !Free && Ups.Locked(Selected, mat))
        {
            var u = Ups.For(Selected, mat);
            Flash($"{u.name}: откройте в улучшениях (U), до него {u.PathCost} мон.");
            return;
        }
        Material = picked = mat;
        if (Selected != null) lastMaterial[Selected.kind] = mat;
    }

    public void Deselect() { Selected = null; stroke = false; DropRoute(); EndPrint(); }
    /// The mouse goes elsewhere (the upgrades screen): a line being drawn is given up.
    public void EndStroke() { stroke = framing = false; clicked = null; wireFrom = wireBack = null; linkFrom = null; }

    public static Vector2Int CubeAt(Vector2 world) =>
        new Vector2Int(Mathf.FloorToInt(world.x / FluidSim.Cube), Mathf.FloorToInt(world.y / FluidSim.Cube));

    /// Bottom-left cube of the w cubes wide, h cubes high block whose middle is nearest to a world point.
    /// A word too long for its button is written smaller instead of being broken.
    static string TileName(BuildCatalog.Item it) => it.name.Length > 11 && it.name.IndexOf(' ') < 0 ? $"<size=9>{it.name}</size>" : it.name;

    public static Vector2Int BlockAt(Vector2 world, int w, int h) =>
        new Vector2Int(Mathf.RoundToInt(world.x / FluidSim.Cube - w * 0.5f), Mathf.RoundToInt(world.y / FluidSim.Cube - h * 0.5f));

    // ------------------------------------------------------------ input (from Update)
    /// Keys of the build mode. Returns true when it used the key so the sandbox does not.
    public void HandleKeys()
    {
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (Input.GetKeyDown(KeyCode.R) && (TileItem || MachineItem))
        {
            if (BeltItem) FlipRoute();
            else if (stroke && Selected.line) strokeFlip = !strokeFlip;       // the way is set by the mouse, R turns the belt round
            else
            {
                if (autoTurn >= 0) Rotation = autoTurn;           // on from what is seen
                Rotation = (Rotation + (shift ? 3 : 1)) & 3;
                handTurn = true;
            }
        }
        if (Input.GetKeyDown(KeyCode.R) && Selected != null && Selected.kind == BuildCatalog.Kind.Pump) pumpBack = !pumpBack;
        if (Input.GetKeyDown(KeyCode.R) && TubeItem) tubeFlip = !tubeFlip;
        if (Input.GetKeyDown(KeyCode.C) && Active && !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) Snap = !Snap;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (Routing) DropRoute();          // gives up the way, the item stays
            else if (stroke) stroke = false;
            else if (framing) framing = false;
            else if (PrintMode) EndPrint();
            else if (Selected != null) Selected = null;
            else OpenCategory = -1;
        }
        for (int i = 0; i < 10; i++)
            if (Input.GetKeyDown(i < 9 ? KeyCode.Alpha1 + i : KeyCode.Alpha0)) { if (shift) PickMaterialSlot(i); else PickSlot(i); }
        if (Selected?.kind == BuildCatalog.Kind.Gate)
        {
            if (Input.GetKeyDown(KeyCode.LeftBracket)) GateLength = Mathf.Max(MachineSystem.GateMin, GateLength - (shift ? 4 : 1));
            if (Input.GetKeyDown(KeyCode.RightBracket)) GateLength = Mathf.Min(MachineSystem.GateMax, GateLength + (shift ? 4 : 1));
        }
        if (Selected?.kind == BuildCatalog.Kind.Drive)
        {
            if (Input.GetKeyDown(KeyCode.LeftBracket)) DriveLength = Mathf.Max(MachineSystem.DriveMin, DriveLength - (shift ? 4 : 1));
            if (Input.GetKeyDown(KeyCode.RightBracket)) DriveLength = Mathf.Min(MachineSystem.DriveMax, DriveLength + (shift ? 4 : 1));
        }
        if (TurbineSelected)
        {
            if (Input.GetKeyDown(KeyCode.LeftBracket)) TurbineRadius = Mathf.Max(BigSelected ? 32f : 12f, TurbineRadius - 4f);
            if (Input.GetKeyDown(KeyCode.RightBracket)) TurbineRadius = Mathf.Min(BigSelected ? 100f : 80f, TurbineRadius + 4f);
        }
    }

    /// The number keys: slot i of the open section (0 is the tenth); in the blueprints the first one saves a new print.
    public void PickSlot(int i)
    {
        if (OpenCategory < 0) return;
        if (OpenCategory == PrintsCategory)
        {
            int k = printPage * PrintsPerPage + i - 1;
            if (i == 0) StartCapture();
            else if (i <= PrintsPerPage && k < Prints.Count) PickPrint(Prints[k]);
            return;
        }
        var items = BuildCatalog.Categories[OpenCategory].Shown;
        if (i < items.Count) Select(items[i]);
    }

    void PickMaterialSlot(int i) { if (Selected != null && i < Selected.options.Length) PickMaterial(Selected.options[i].mat); }

    /// The key of a slot in the corner of its button.
    void DrawSlotKey(Rect r, int i)
    {
        if (i < 10) GUI.Label(new Rect(r.x + 5, r.y + 2, 16, 18), $"<color=#aaa>{(i + 1) % 10}</color>", labelSmall);
    }

    /// Mouse in the world while an item is selected: a click places, holding draws a line or paints shapes block by block.
    public void HandleWorld(Vector2 world, bool down, bool held)
    {
        if (!frozenHover) hoverWorld = world;
        RefreshHover();
        if (frozenHover) return;
        if (down && !Ours(CubeAt(world))) { stroke = false; Land.Ask(CubeAt(world)); return; }
        if (down) act = new Deed { free = Free, gen = Sites.Generation };       // up to the release it is one thing to undo
        doing = act;
        refused = null;
        Place(world, down, held);
        doing = null;
        if (refused != null && (down || !held)) Land.Ask(refused.Value);        // not in the middle of a stroke
    }

    // ------------------------------------------------------------ whose land it is
    Vector2Int? refused;            // the cube something could not be built on because of that

    /// Land that may be built on.
    bool Ours(Vector2Int q) => Free || Land.Owns(q);

    /// Something new would stand on land that is not the player's. What was ordered or undone is let through.
    bool OnForeign(RectInt r)
    {
        if (Free || paid != null || undoing || !(Land.Foreign(r) is Vector2Int q)) return false;
        refused = q;
        Flash("Здесь чужая земля: чтобы строить, её надо купить");
        return true;
    }
    static RectInt Between(Vector2Int a, Vector2Int b) { var lo = Vector2Int.Min(a, b); return new RectInt(lo, Vector2Int.Max(a, b) - lo + Vector2Int.one); }
    static RectInt Between(Vector2 a, Vector2 b) => Between(CubeAt(a), CubeAt(b));
    static RectInt Around(Vector2 center, float radius) => Between(center - Vector2.one * radius, center + Vector2.one * radius);

    /// What the ghost under the cursor covers.
    RectInt GhostArea()
    {
        if (PrintMode) return stamp != null ? new RectInt(StampAt, stamp.size) : new RectInt(CubeAt(hoverWorld), Vector2Int.one);
        if (IsDrill(Selected)) return DrillSystem.Footprint(HoverPos, ShaftW(Selected));
        if (MachineItem) return new RectInt(HoverPos, MachineSystem.CubesOf(KindOf(Selected)));
        if (TurbineSelected) return Around(SnapTurbine(hoverWorld), TurbineRadius);
        if (TileItem && !Selected.line) return new RectInt(HoverPos, new Vector2Int(N, N));
        return new RectInt(CubeAt(hoverWorld), Vector2Int.one);
    }
    Vector2Int? ghostForeign;
    public bool Mute;               // films show the ghost without its caption

    void Place(Vector2 world, bool down, bool held)
    {
        if (BeltItem) PlanBelt(world, down);
        else if (TubeItem) PlanTube(world, down);
        else if (Selected.line) DrawLine(CubeAt(world), down, held);
        else if (Selected.kind == BuildCatalog.Kind.Shape) PaintShape(down, held);
        else if (PipingItem) PlacePiping(world, down);
        else if (!down) return;
        else if (Selected.kind == BuildCatalog.Kind.Valve) PlaceValve(HoverPos, Selected, ValveTurn, Material);
        else if (IsDrill(Selected)) PlaceDrill(HoverPos, Material, ShaftW(Selected));
        else if (LampItem) PlaceLamp(HoverPos, Material);
        else if (DoserItem)
        {
            if (DoserSpot(world) is Vector2Int spot) PlaceDoser(spot); else Flash("Дозатор ставится на ленту: ровную или наклонную");
        }
        else if (DeviceItem) PlaceDevice(HoverPos, Selected.device);
        else if (LinkItem) PlaceLinking(world);
        else if (WiringItem) PlaceWiring(world);
        else if (MachineItem) PlaceMachine(HoverPos, KindOf(Selected), Turn, Material);
        else PlaceTurbine(SnapTurbine(world), TurbineRadius, Material, TurbineRows);
    }

    void DrawLine(Vector2Int cube, bool down, bool held)
    {
        if (down)
        {
            strokeFrom = strokePress = cube;
            strokeAnchor = Grip(Selected, ref strokeFrom);
            strokeX = strokeY = 0;
            strokeFlip = false;
            strokeMoved = false;
            stroke = true;
        }
        if (!stroke) return;
        if (cube != strokePress) strokeMoved = true;
        if (held) return;
        var r = RunTo(Selected, cube, strokeMoved);
        stroke = false;
        PlaceRun(r, Selected, Material);
        Rotation = RotationOf(Selected, r);       // the next piece goes on the same way
    }
    bool strokeMoved;

    /// Walls are painted on a grid of blocks that starts where the button was pressed, in a straight line: every block goes
    /// onto the row or column the mouse is nearest to, and from LockAfter blocks on the line keeps its way whatever the
    /// mouse does. Bevels also go along their slope (SlopeOf). Shift paints freely.
    void PaintShape(bool down, bool held)
    {
        if (down)
        {
            strokeFrom = HoverPos;
            strokeLast = strokeAxis = Vector2Int.zero;
            strokeLocked = false;
            stroke = true;
            PlaceShape(strokeFrom, Selected, Rotation, Material);
            return;
        }
        if (!held) stroke = false;
        if (!stroke) return;
        var d = BlockAt(hoverWorld, N, N) - strokeFrom;
        Vector2Int to;
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || PaintFreely)
        {
            strokeLocked = false;
            strokeAxis = Vector2Int.zero;
            to = new Vector2Int(Mathf.RoundToInt(d.x / (float)N), Mathf.RoundToInt(d.y / (float)N));
        }
        else
        {
            if (!strokeLocked && Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y)) * 2 >= N) strokeAxis = AxisOf(d);
            int steps = strokeAxis == Vector2Int.zero ? 0 : Mathf.RoundToInt((d.x * strokeAxis.x + d.y * strokeAxis.y) / (float)(N * strokeAxis.sqrMagnitude));
            if (Mathf.Abs(steps) >= LockAfter) strokeLocked = true;
            to = strokeAxis * steps;
            if (!strokeLocked && !OnAxis(strokeLast, strokeAxis)) strokeLast = Vector2Int.zero;      // it was one block the other way: begin again from the first
        }
        int n = Mathf.Max(Mathf.Abs(to.x - strokeLast.x), Mathf.Abs(to.y - strokeLast.y));     // a fast mouse skips blocks
        var from = strokeLast;
        for (int k = 1; k <= n; k++)
        {
            var at = Vector2Int.RoundToInt(Vector2.Lerp(from, to, k / (float)n));
            PlaceShape(strokeFrom + at * N, Selected, Rotation, Material);
            if (strokeAxis.x == 0 || strokeAxis.y == 0) continue;
            // the corner between two bevels: under (behind) the one the slope comes down from
            var (along, back) = SlopeOf(Rotation);
            bool forth = (to.x - from.x) * along.x > 0;
            PlaceShape(strokeFrom + ((forth ? at - along : at) + back) * N, BuildCatalog.BevelCorner, Rotation, Material);
        }
        strokeLast = to;
    }

    const int LockAfter = 2;        // blocks away from the first one
    Vector2Int strokeAxis;          // the way a wall goes: (1, 0), (0, 1) or along a bevel's slope
    bool strokeLocked;
    public bool PaintFreely;        // autotest: as if Shift was held

    static bool OnAxis(Vector2Int v, Vector2Int axis) => axis == Vector2Int.zero || v.x * axis.y == v.y * axis.x;

    /// The way of a line of walls to a place `d` cubes from its start.
    Vector2Int AxisOf(Vector2Int d)
    {
        if (Selected == BuildCatalog.Bevel)
        {
            var along = SlopeOf(Rotation).along;
            int main = d.x * along.x + d.y * along.y, off = d.x * along.y - d.y * along.x;
            if (Mathf.Abs(main) > 2 * Mathf.Abs(off)) return along;
        }
        return Mathf.Abs(d.x) >= Mathf.Abs(d.y) ? new Vector2Int(1, 0) : new Vector2Int(0, 1);
    }

    /// The way a turned bevel's slope goes down (in blocks), and where from each of them the corner lies that closes the step to the next.
    static (Vector2Int along, Vector2Int back) SlopeOf(int rot)
    {
        Vector2Int along = new Vector2Int(1, -1), back = new Vector2Int(0, -1);
        for (int k = 0; k < (rot & 3); k++) { along = new Vector2Int(along.y, -along.x); back = new Vector2Int(back.y, -back.x); }
        return (along, back);
    }

    /// Where the selected thing would stand: its bottom-left cube (drill: that of its shaft). Over the same building of
    /// another material that is its place: a click replaces it.
    Vector2Int HoverPos
    {
        get
        {
            Vector2Int raw;
            autoTurn = -1;
            if (PoleItem) return PolePos(hoverWorld);
            if (DoserItem) return DoserSpot(hoverWorld) ?? CubeAt(hoverWorld);
            if (DeviceItem) return BlockAt(hoverWorld, SignalSystem.Side, SignalSystem.Side);
            if (LampItem) return Lamps.At(hoverWorld)?.pos ?? BlockAt(hoverWorld, LampSystem.Side, LampSystem.Side);
            if (IsDrill(Selected))
            {
                var d = Drills.At(hoverWorld);
                if (d != null && d.mat != Material && d.w == ShaftW(Selected)) return d.pos;
                raw = BlockAt(hoverWorld, ShaftW(Selected), 2);
            }
            else if (MachineItem)
            {
                var kind = KindOf(Selected);
                var old = ReplaceTarget(kind);
                if (old != null) return old.origin;
                var s = MachineSystem.CubesOf(kind);
                raw = BlockAt(hoverWorld, s.x, Turnable(kind) ? s.y : 2);       // the cursor is in the middle of its bottom, of a crossing: right in its middle
            }
            else
            {
                var v = Selected.kind == BuildCatalog.Kind.Valve ? Valves.At(hoverWorld) : null;
                if (v != null && v.mat != Material) return v.pos;
                raw = BlockAt(hoverWorld, N, N);
            }
            int rot = MachineItem && !AllRound(Selected) ? Turn : IsDrill(Selected) ? 0 : Rotation;
            return Snap && ViewKnown(raw) ? SnapTurned(Selected, rot, raw) : raw;
        }
    }

    bool ViewKnown(Vector2Int pos) => view.Covers(pos.y - SnapRadius - 1, pos.y + GhostHeight + SnapRadius);

    /// Not a pipe, a wire, a turbine: those are not laid out in blocks.
    bool InBlocks => !DoserItem && !PipingItem && !TubeItem && !LinkItem && (!WiringItem || PoleItem) && !TurbineSelected;

    /// Cubes the ghost of the selected thing is high.
    int GhostHeight => MachineItem ? MachineSystem.CubesOf(KindOf(Selected)).y : IsDrill(Selected) ? DrillSystem.Height : N;

    BuildCatalog.Option Option => Selected != null ? BuildCatalog.OptionOf(Selected, Material) : null;

    /// Places an order: at once if building is free or the storages can pay, else a site waits for the rest.
    void Order(Site s, BuildCatalog.Option o, int cost)
    {
        s.item = o.item;
        s.need = cost;
        if (!s.half) { s.also = o.also; s.alsoNeed = o.alsoCount; }
        if (paid != null) { PutBack(s); return; }
        Note(doing, s);
        Sites.Start(s, Free);
    }

    /// A site from a saved game: as much of it is paid as was then.
    void PutBack(Site s) { s.item = paid.item; s.need = paid.need; s.have = paid.have; s.also = paid.also; s.alsoNeed = paid.alsoNeed; s.alsoHave = paid.alsoHave; s.drops = paid.drops; Sites.List.Add(s); }

    bool SiteInTheWay(RectInt r)
    {
        if (paid != null || !Sites.Overlaps(r)) return false;
        Flash("Здесь уже идёт стройка: отменить её можно «Разбором» (X)");
        return true;
    }

    /// `w`: width of its shaft, cubes.
    public bool PlaceDrill(Vector2Int pos, int mat, int w = N)
    {
        var o = DrillSystem.PriceOf(w, mat);
        var rect = DrillSystem.Footprint(pos, w);
        if (OnForeign(rect)) return false;
        var old = Drills.List.Find(d => d.pos == pos && d.w == w);
        bool Body(int x, int y) => DrillSystem.Body(w, x, y);
        if (SiteInTheWay(rect)) return false;
        if (paid == null && old == null && Drills.Overlaps(rect)) { Flash("Слишком близко к другому буру"); return false; }
        if (paid == null && Machines.Overlaps(rect)) { Flash("Мешает другой механизм"); return false; }
        if (old != null && old.mat == mat) { Flash("Этот бур уже из такого материала"); return false; }
        var site = new Site { name = w > N ? "Большой бур" : "Бур", cubes = rect, replaces = old != null, cell = Body };
        site.order = OrderKind.Drill;
        if (o.watts > 0f) site.clamp = PowerSystem.DrillClamp(pos, w);
        site.write = s => { s.Write(pos); s.WriteMat(mat); s.Write((byte)w); };
        bool undo = undoing, free = Free;
        if (old != null)
        {
            int was = old.mat;
            site.revert = () => { if (Drills.List.Contains(old)) PlaceDrill(pos, was, w); };
            old.site = site;
            site.alive = () => Drills.List.Contains(old);
            site.cancel = () => old.site = null;
            site.finish = () =>
            {
                old.site = null;
                GiveBack(old.Apex, old.body.Kept(old.Price), undo, free);
                Drills.Rebuild(old, mat);
            };
        }
        else
        {
            int blocked = paid != null ? 0 : Blocked(rect, Body);
            if (blocked > 0) { Flash($"{site.name}: нужно свободное место, занято {blocked} куб."); return false; }
            if (paid == null && LaneHit(rect, Body)) { Flash(LaneText); return false; }
            site.finish = () => Drills.Add(pos, mat, counts => Machines.Spill(site.Above, counts), w);
            site.revert = () =>
            {
                var d = Drills.List.Find(l => l.pos == pos && l.w == w);
                if (d == null) return;
                Drills.Remove(d);
                GiveBack(d.Apex, d.body.Kept(d.Price), true, free);
            };
        }
        Order(site, o, o.count);
        return true;
    }

    // ------------------------------------------------------------ storage, sawmill, launcher
    /// Body cubes of a machine or a drill that something solid already fills (0 while not read yet). Loose cubes
    /// do not count: they are moved out of the way.
    int Blocked(RectInt r, System.Func<int, int, bool> body, bool over = false)
    {
        if (!view.Covers(r.yMin, r.yMax - 1)) return 0;
        int c = 0;
        for (int y = 0; y < r.height; y++)
        for (int x = 0; x < r.width; x++)
            if (body(x, y) && !Fits(r.min + new Vector2Int(x, y), over)) c++;
        return c;
    }

    /// These are put over belts and walls as well and take the place of the old cubes: what they are for is mostly there already.
    static bool GoesOver(BuildCatalog.Kind k) => k == BuildCatalog.Kind.Valve || k == BuildCatalog.Kind.Splitter || k == BuildCatalog.Kind.Crossing;

    /// A cube of a wall or a line the player built, no part of a machine, a drill or a valve.
    bool Replaceable(Vector2Int q)
    {
        uint f = view.FlagsAt(q);
        return !Buildable(view.MatAt(q)) && (f & BuildCatalog.FlagBuilt) != 0 && (f & BuildCatalog.FlagValve) == 0 && !Taken(q);
    }

    bool Fits(Vector2Int q, bool over) => Buildable(view.MatAt(q)) || (over && Replaceable(q));

    /// What a building put over them takes the place of, for undoing it.
    System.Collections.Generic.List<CubeEdit> Under(RectInt r, System.Func<int, int, bool> body)
    {
        var l = new System.Collections.Generic.List<CubeEdit>();
        if (!view.Covers(r.yMin, r.yMax - 1)) return l;
        for (int y = 0; y < r.height; y++)
        for (int x = 0; x < r.width; x++)
        {
            var q = r.min + new Vector2Int(x, y);
            if (body(x, y) && Replaceable(q)) l.Add(CubeEdit.Of(q, view.MatAt(q), view.FlagsAt(q), 0, 0));
        }
        return l;
    }

    /// A cube that can be built on: empty or loose.
    static bool Buildable(uint m) => m == 0 || MaterialDB.IsPowder((int)m);

    /// The machine under the cursor if the selected item can replace it (same building, another material).
    Machine ReplaceTarget(MachineKind kind)
    {
        var m = Machines.At(hoverWorld);
        return m != null && m.kind == kind && (m.mat != Material || Turns(m, Turn)) && m.site == null ? m : null;
    }

    /// A crossing that stands already can be told to send its streams another way.
    static bool Turns(Machine m, int turn) => Turnable(m.kind) && m.turn != turn;
    static bool Turnable(MachineKind k) => k == MachineKind.Crossing || k == MachineKind.Gate || k == MachineKind.Drive || MachineSystem.IsCooler(k) || MachineSystem.IsEmitter(k) || MachineSystem.IsPhoto(k);

    public Machine PlaceMachine(Vector2Int origin, MachineKind kind, bool mirrored, int mat, System.Action<Machine> ready = null) =>
        PlaceMachine(origin, kind, mirrored ? 1 : 0, mat, ready);

    /// A machine needs all of its body cubes free (GoesOver: or built of plain cubes) and no other machine in its way; the same
    /// building from another material is replaced, keeping everything it holds. Returns the machine if it stands
    /// at once; `ready` gets a new one whenever it is put up, `like` is where it takes its recipe and filters from.
    public Machine PlaceMachine(Vector2Int origin, MachineKind kind, int turn, int mat, System.Action<Machine> ready = null, Blueprint.MachineAt like = null)
    {
        var rect = new RectInt(origin, MachineSystem.CubesOf(kind));
        var o = MachineSystem.PriceOf(kind, mat);
        string name = MachineSystem.NameOf(kind);
        if (OnForeign(rect)) return null;
        if (System.Array.Exists(MachineSystem.Parts(kind, origin), SiteInTheWay)) return null;
        var old = Machines.List.Find(m => m.kind == kind && m.origin == origin);
        if (old != null && old.mat == mat && !Turns(old, turn)) { Flash($"{name} из этого материала здесь уже стоит"); return null; }
        if (old != null && kind == MachineKind.Storage && old.Total > MachineSystem.CapacityOf(mat)) { Flash($"В складе {old.Total}, а такой вместит только {MachineSystem.CapacityOf(mat)}: сначала вывезите лишнее"); return null; }
        var site = new Site { name = name, cubes = rect, replaces = old != null, cell = (x, y) => MachineSystem.Body(kind, (turn & 1) == 1, x, y), spill = MachineSystem.SpillAt(kind, origin) };
        site.order = OrderKind.Machine;
        if (PowerSystem.Wired(kind, mat)) site.clamp = PowerSystem.MachineClamp(kind, origin);
        if (kind == MachineKind.Transformer) { site.clamp = PowerSystem.TrafoClamp(origin, (turn & 1) == 1, 0); site.clamp2 = PowerSystem.TrafoClamp(origin, (turn & 1) == 1, 1); }
        site.write = w => { w.Write((byte)kind); w.Write(origin); w.Write((byte)turn); w.WriteMat(mat); WriteSetup(w, like); };
        Machine made = null;
        bool undo = undoing, free = Free;
        if (old != null)
        {
            int was = old.mat, wasTurn = old.turn;
            site.revert = () => { if (Machines.List.Contains(old)) PlaceMachine(origin, kind, wasTurn, was); };
            if (old.mat == mat)       // costs nothing
            {
                Machines.Turn(old, turn);
                site.done = true;
                Note(doing, site);
                return old;
            }
            old.site = site;
            site.alive = () => Machines.List.Contains(old);
            site.cancel = () => old.site = null;
            site.finish = () =>
            {
                old.site = null;
                GiveBack(old.Above, old.body.Kept(old.Price), undo, free);
                Machines.Rebuild(old, mat);
                if (Turns(old, turn)) Machines.Turn(old, turn);
                made = old;
            };
        }
        else
        {
            if (paid == null && MachineInTheWay(kind, origin)) { Flash("Мешает другой механизм"); return null; }
            bool over = GoesOver(MachineSystem.CatalogKind(kind));
            // a tree grows inside of a forester
            int blocked = paid != null ? 0 : Blocked(rect, kind == MachineKind.Forester ? (x, y) => true : site.cell, over);
            if (blocked > 0) { Flash($"{name}: нужно свободное место, занято {blocked} куб."); return null; }
            if (paid == null && LaneHit(rect, site.cell)) { Flash(LaneText); return null; }
            if (kind == MachineKind.Launcher)
            {
                string sky = paid != null ? null : SkyBlocked(origin);
                if (sky != null) { Flash($"{name}: {sky}, снаряду нужно чистое небо"); return null; }
                site.lane = MachineSystem.Lane(origin);
            }
            if (over && paid == null) site.edits = Under(rect, (x, y) => true);
            site.finish = () =>
            {
                if (over) ClearUnder(rect, site.Above, free);
                made = Machines.Add(kind, origin, turn, mat);
                if (like != null)
                {
                    if (like.recipe != null) Machines.SetRecipe(made, like.recipe);
                    for (int i = 0; i < made.ports.Count && i < like.masks.Length; i++) made.ports[i].mask = like.masks[i];
                    MachineSystem.SetAs(made, like.set);
                }
                ready?.Invoke(made);
            };
            site.stuck = () => kind == MachineKind.Storage && made != null && Machines.List.Contains(made) && made.Total > 0
                ? $"Отменить нельзя: в складе уже лежит {made.Total}, сначала вывезите всё" : null;
            site.revert = () => { if (Machines.List.Contains(made)) Machines.Remove(made, free); };
        }
        Order(site, o, o.count);
        return made;
    }

    /// Takes the walls and lines inside of a rectangle (up to 8 x 8 cubes) down. Their price goes back, but not when
    /// building is free: without a storage it would lie on the very belt, and a filter there would jam with it.
    void ClearUnder(RectInt r, Vector2 spill, bool free)
    {
        const int M = 8;
        ulong mask = 0;
        for (int y = 0; y < r.height; y++)
        for (int x = 0; x < r.width; x++)
        {
            var q = r.min + new Vector2Int(x, y);
            if (!Taken(q) && Valves.AtCube(q) == null) mask |= 1ul << (y * M + x);
        }
        sim.Deconstruct(r.x, r.y, M, counts => { if (!free) Machines.RefundCubes(spill, counts); }, mask);
    }

    bool MachineInTheWay(MachineKind kind, Vector2Int origin) =>
        System.Array.Exists(MachineSystem.Parts(kind, origin), p => Machines.Overlaps(p) || Drills.Overlaps(p));

    /// What placing a shape would do. It fills the free cubes of its mask; if there are none, the built cubes of
    /// another material are replaced.
    struct Quote
    {
        public ulong fill, swap, lane;      // lane: cubes left out because a launcher shoots through there
        public int cubes;          // new cubes, priced as MachineSystem.CubesCost
        public bool Nothing => (fill | swap) == 0;
    }

    const uint SpecialFlags = LineFlags | BuildCatalog.FlagValve;     // not plain walls

    Quote GetQuote(Vector2Int pos, BuildCatalog.Item item, int rotation, int mat, System.Func<Vector2Int, (uint m, uint f)> cube)
    {
        var q = new Quote();
        var cells = BuildCatalog.CellsFor(item, rotation);
        int fill = 0, swap = 0;
        for (int i = 0; i < N * N; i++)
        {
            var c = pos + new Vector2Int(i % N, i / N);
            if (!cells[i] || Sites.Covers(c)) continue;
            var (m, f) = cube(c);
            if (Buildable(m) && OnShotLane(c)) q.lane |= 1ul << i;
            else if (Buildable(m)) { q.fill |= 1ul << i; fill++; }
            else if ((f & BuildCatalog.FlagBuilt) != 0 && (f & SpecialFlags) == 0 && m != mat && !Taken(c)) { q.swap |= 1ul << i; swap++; }
        }
        if (fill > 0) q.swap = 0;
        q.cubes = fill > 0 ? fill : swap;
        return q;
    }

    readonly System.Collections.Generic.HashSet<Vector2Int> placing = new System.Collections.Generic.HashSet<Vector2Int>();   // blocks being read for an order

    /// Walls: the cubes are read first (a dragged stroke is ahead of the view), then ordered. `pos`: bottom-left cube.
    public void PlaceShape(Vector2Int pos, BuildCatalog.Item item, int rotation, int mat)
    {
        if (item.line) { PlaceRun(PieceIn(pos, item, rotation), item, mat); return; }
        if (OnForeign(new RectInt(pos, new Vector2Int(N, N))) || !placing.Add(pos)) return;
        int gen = Sites.Generation;
        bool free = Free;
        var deed = Reads(doing);
        sim.ReadTile(pos.x, pos.y, N, (mats, flags) =>
        {
            placing.Remove(pos);
            if (!HasRead(deed) || mats == null || gen != Sites.Generation) return;
            var q = GetQuote(pos, item, rotation, mat, c => { int i = (c.y - pos.y) * N + c.x - pos.x; return (mats[i], flags[i]); });
            if (q.lane != 0) Flash(LaneText);
            if (q.Nothing) return;
            int pay = BuildCatalog.OptionOf(item, mat).item, need = free ? 0 : Machines.BookCubes(pay, q.cubes);
            ulong mask = q.fill | q.swap;
            var edits = new System.Collections.Generic.List<CubeEdit>();
            for (int i = 0; i < N * N; i++)
                if (((mask >> i) & 1ul) != 0) edits.Add(CubeEdit.Of(pos + new Vector2Int(i % N, i / N), mats[i], flags[i], mat, BuildCatalog.FlagBuilt));
            OrderWalls(item.name, pos, mask, q.swap != 0, mat, pay, need, q.cubes, edits, deed, free);
        });
    }

    /// Cubes of a mask within a square of N x N, `swap`: instead of the built ones there. `cubes`: how many are paid for.
    void OrderWalls(string name, Vector2Int pos, ulong mask, bool swap, int mat, int pay, int need, int cubes, System.Collections.Generic.List<CubeEdit> edits, Deed deed, bool free)
    {
        var site = new Site { name = name, item = pay, need = need, cubes = new RectInt(pos, new Vector2Int(N, N)), replaces = swap, cell = (x, y) => ((mask >> (y * N + x)) & 1ul) != 0, edits = edits };
        site.order = OrderKind.Walls;
        site.write = w => { w.Write(name); w.Write(pos); w.Write(mask); w.Write(swap); w.WriteMat(mat); w.Write(cubes); };
        if (!free) site.cancel = () => Machines.UnbookCubes(pay, cubes, need);
        void Build() => sim.BuildShape(pos.x, pos.y, N, mask, mat);
        if (!swap) site.finish = () => sim.ClearLoose(pos.x, pos.y, N, N, mask, counts => Machines.Spill(site.Above, counts), Build);
        else site.finish = () => sim.Deconstruct(pos.x, pos.y, N, counts => Machines.RefundCubes(site.Above, counts), mask, Build);
        if (paid != null) { PutBack(site); return; }
        Note(deed, site);
        Sites.Start(site, free);
    }

    public static readonly int ValvePrice = BuildCatalog.CubePrice(2 * N);

    /// The valve standing exactly here if the item is the same one from another material.
    ValveSystem.Valve ReplaceableValve(Vector2Int pos, BuildCatalog.Item item, int rotation, int mat)
    {
        var v = Valves.AtPos(pos);
        return v != null && v.mat != mat && v.filter == item.filter && v.cells == BuildCatalog.Mask(BuildCatalog.CellsFor(item, rotation)) ? v : null;
    }

    bool ValveFits(Vector2Int pos, BuildCatalog.Item item, int rotation)
    {
        var cells = BuildCatalog.CellsFor(item, rotation);
        bool known = view.Covers(pos.y, pos.y + N - 1);
        for (int i = 0; i < cells.Length; i++)
        {
            var q = pos + new Vector2Int(i % N, i / N);
            if (cells[i] && (Valves.AtCube(q) != null || (known && !Fits(q, true)))) return false;
        }
        return true;
    }

    const int ValveTop = N / 2;       // upper row of a valve that points up or down, in its square

    /// Which way a level belt cube runs (-1 left, 1 right), 0: it is none.
    int LevelBelt(Vector2Int q)
    {
        uint f = view.FlagsAt(q);
        return !Replaceable(q) || (f & BuildCatalog.FlagConveyor) == 0 || (f & BuildCatalog.FlagSlope) != 0 ? 0 : (f & BuildCatalog.FlagLeft) != 0 ? -1 : 1;
    }

    /// The belt that a valve pointing up or down would carry on with its top: its direction, 0 if there is none.
    int BeltThrough(Vector2Int pos, int rotation)
    {
        if ((rotation & 1) == 1 || !view.Covers(pos.y, pos.y + N - 1)) return 0;
        int sum = 0;
        for (int x = 0; x < N; x++) sum += LevelBelt(pos + new Vector2Int(x, ValveTop));
        return Mathf.Abs(sum) < N / 2 ? 0 : System.Math.Sign(sum);
    }

    /// A valve needs all of its 8 cubes free or built of plain ones, which it replaces (a half-built valve would leak
    /// around itself). Returns the valve if it stands at once. `belt`: see ValveSystem.Valve (0: found out here).
    public ValveSystem.Valve PlaceValve(Vector2Int pos, BuildCatalog.Item item, int rotation, int mat, System.Action<ValveSystem.Valve> ready = null, int belt = 0, ulong passes = 0ul)
    {
        var rect = new RectInt(pos, new Vector2Int(N, N));
        if (OnForeign(rect) || SiteInTheWay(rect)) return null;
        var o = BuildCatalog.OptionOf(item, mat);
        int cx = pos.x, cy = pos.y;
        ulong mask = BuildCatalog.Mask(BuildCatalog.CellsFor(item, rotation));
        var site = new Site { name = item.name, cubes = rect, cell = (x, y) => ((mask >> (y * N + x)) & 1ul) != 0 };
        site.order = OrderKind.Valve;
        site.write = w => { w.Write(pos); w.Write(item.filter); w.Write((byte)rotation); w.WriteMat(mat); w.Write((sbyte)belt); w.WriteMask(passes, ValveSystem.All); };
        ValveSystem.Valve made = null;
        var old = ReplaceableValve(pos, item, rotation, mat);
        bool undo = undoing, free = Free;
        if (old != null)
        {
            int was = old.mat, wasRot = old.rot;
            site.revert = () => { if (Valves.List.Contains(old)) PlaceValve(pos, item, wasRot, was); };
            old.site = site;
            site.replaces = true;
            site.alive = () => Valves.List.Contains(old);
            site.cancel = () => old.site = null;
            site.finish = () =>
            {
                old.site = null;
                GiveBack(site.Above, MaterialDB.ItemOf[old.mat], old.body.Kept(ValvePrice), undo, free);
                old.mat = mat;
                old.rot = rotation & 3;
                sim.RemoveBuilt(cx, cy, N, mask);
                Valves.Build(old);
                made = old;
            };
        }
        else
        {
            if (paid == null && !ValveFits(pos, item, rotation)) { Flash("Клапану мешает порода, механизм или другой клапан: нужно место 4×2 куба, лента и стены заменяются"); return null; }
            if (paid == null && LaneHit(rect, site.cell)) { Flash(LaneText); return null; }
            if (Valves.List.Count >= FluidSim.MaxValves - 1) { Flash($"Не больше {FluidSim.MaxValves - 1} клапанов"); return null; }
            if (belt == 0 && paid == null) belt = BeltThrough(pos, rotation);
            if (paid == null) site.edits = Under(rect, site.cell);
            site.finish = () =>
            {
                made = Valves.Add(pos, rotation, mat, item.filter, mask, belt);
                if (made == null) { Sites.Return(site); return; }
                if (passes != 0 && item.filter) Valves.SetMask(made, passes);
                ready?.Invoke(made);
                var v = made;
                sim.Deconstruct(cx, cy, N, counts => { if (!free) Machines.RefundCubes(site.Above, counts); }, mask,
                    () => sim.ClearLoose(cx, cy, N, N, mask, counts => Machines.Spill(site.Above, counts), () => Valves.Build(v)));
            };
            site.revert = () =>
            {
                if (made == null || !Valves.List.Contains(made)) return;
                sim.RemoveBuilt(cx, cy, N, mask);
                Valves.Remove(made);
                GiveBack(site.Above, MaterialDB.ItemOf[made.mat], made.body.Kept(ValvePrice), true, free);
            };
        }
        Order(site, o, ValvePrice);
        return made;
    }

    /// Why a lamp cannot hang here (null: it can). It needs a hole in the ground: cubes in front of it are fine as long as they
    /// are not walls or a machine.
    string LampBlocked(Vector2Int pos)
    {
        var r = new RectInt(pos, new Vector2Int(LampSystem.Side, LampSystem.Side));
        if (pos.x < 1 || pos.y < 1 || r.xMax >= FluidSim.CubesW || r.yMax >= FluidSim.CubesH) return "край мира";
        if (Lamps.Overlaps(r)) return "здесь уже висит лампа";
        if (Signals.Overlaps(r)) return "здесь стоит прибор";
        if (Lamps.List.Count >= FluidSim.MaxLamps) return $"не больше {FluidSim.MaxLamps} ламп";
        if (Sites.Overlaps(r) || Sites.List.Exists(s => s.behind && s.cubes.Overlaps(r))) return "здесь уже идёт стройка";
        if (Machines.Overlaps(r) || Drills.Overlaps(r)) return "мешает механизм";
        if (!view.Covers(r.yMin, r.yMax - 1)) return null;
        foreach (var q in r.allPositionsWithin)
            if (!Buildable(view.MatAt(q)) && (view.FlagsAt(q) & BuildCatalog.FlagConveyor) == 0) return "мешает порода или стена";
        return null;
    }

    public bool PlaceLamp(Vector2Int pos, int mat, System.Action<LampSystem.Lamp> ready = null)
    {
        if (OnForeign(new RectInt(pos, new Vector2Int(LampSystem.Side, LampSystem.Side)))) return false;
        var o = BuildCatalog.OptionOf(BuildCatalog.Kind.Lamp, mat);
        var old = Lamps.List.Find(l => l.pos == pos);
        if (old != null && old.mat == mat) { Flash("Такая лампа здесь уже есть"); return false; }
        string why = paid != null ? null : old == null ? LampBlocked(pos) : Sites.List.Exists(s => s.behind && s != old.site && s.cubes.position == pos) ? "здесь уже идёт стройка" : null;
        if (why != null) { Flash("Лампу не повесить: " + why); return false; }
        var site = new Site { name = "Лампа", cubes = new RectInt(pos, new Vector2Int(LampSystem.Side, LampSystem.Side)), cell = (x, y) => true, behind = true, replaces = old != null };
        site.spill = site.Center;
        site.order = OrderKind.Lamp;
        site.write = w => { w.Write(pos); w.WriteMat(mat); };
        var made = old;
        bool free = Free;
        int was = old != null ? old.mat : mat;
        if (old != null) site.alive = () => Lamps.List.Contains(old);
        site.finish = () =>
        {
            if (old != null) Lamps.Rebuild(old, mat);
            else if ((made = Lamps.Add(pos, mat)) == null) { Sites.Return(site); return; }
            ready?.Invoke(made);
        };
        site.revert = () =>
        {
            if (made == null || !Lamps.List.Contains(made)) return;
            if (old != null) { PlaceLamp(pos, was); return; }
            bool whole = made.site == null && made.left > made.Fuel.seconds - LampFresh;
            Lamps.Remove(made);
            if (whole) GiveBack(site.Above, MaterialDB.ItemOf[made.mat], 1, true, free);
        };
        Order(site, o, o.count);
        return true;
    }

    /// Taken down within this many seconds a lamp gives its fuel back.
    public const float LampFresh = 30f;

    void DrawLampGhost(Color border)
    {
        var pos = HoverPos;
        var old = Lamps.List.Find(l => l.pos == pos);
        string why = old == null ? LampBlocked(pos) : old.mat == Material ? "такая лампа уже есть" : null;
        // how far it will shine through the open
        var c = Gfx.ToGui(((Vector2)pos + Vector2.one) * FluidSim.Cube);
        float reach = LampSystem.FuelOf(Material).reach * FluidSim.Cube * Gfx.Ppc;
        const int Dots = 48;
        for (int i = 0; i < Dots; i++)
        {
            float a = i * Mathf.PI * 2f / Dots;
            Gfx.Fill(new Rect(c.x + Mathf.Cos(a) * reach - 1.5f, c.y + Mathf.Sin(a) * reach - 1.5f, 3f, 3f), new Color(1f, 0.8f, 0.45f, 0.5f));
        }
        LampSystem.DrawAt(pos, Material, true, LampSystem.FuelOf(Material).seconds, 0.75f);
        Frame(Gfx.CubeRect(pos.x, pos.y, LampSystem.Side), why != null ? new Color(1f, 0.3f, 0.25f, 0.8f) : border, 1f);
        DrawCursorLabel(why != null ? $"<color=#ff7a6a>{why}</color>"
            : (old != null ? "заменить: " : "") + CostText(Option.count) + $"   светит на {LampSystem.FuelOf(Material).reach:0} куб., горит {LampSystem.Span(LampSystem.FuelOf(Material).seconds)}");
    }

    public static Vector2 SnapTurbine(Vector2 world) =>
        new Vector2(Mathf.Round(world.x / FluidSim.Cube) * FluidSim.Cube, Mathf.Round(world.y / FluidSim.Cube) * FluidSim.Cube);

    public static int TurbinePrice(float radius, int rows = 1)
    {
        var w = new WheelSystem.Wheel { radius = radius, hub = Mathf.Max(3f, radius * 0.12f), rows = rows, blades = BladesOf(rows) };
        return BuildCatalog.CubePrice(w.Area / (FluidSim.Cube * FluidSim.Cube));
    }

    static int BladesOf(int rows) => rows > 1 ? WheelSystem.BigBlades : 6;

    /// The turbine of the same kind whose axle is under the point, if it is made of another material than `mat`.
    WheelSystem.Wheel ReplaceableWheel(Vector2 p, int mat, int rows) =>
        sim.Wheels.List.Find(w => w.mat != mat && w.rows == rows && Vector2.Distance(w.center, p) < Mathf.Max(w.hub, 4f));

    public bool PlaceTurbine(Vector2 center, float radius, int mat, int rows = 1)
    {
        var o = BuildCatalog.OptionOf(rows > 1 ? BuildCatalog.Kind.BigTurbine : BuildCatalog.Kind.Turbine, mat);
        var old = ReplaceableWheel(center, mat, rows);
        if (old != null) { center = old.center; radius = old.radius; }
        if (OnForeign(Around(center, radius))) return false;
        if (paid == null && Sites.List.Exists(s => s.IsWheel && Vector2.Distance(s.wheelCenter, center) < 4f)) { Flash("Здесь уже идёт стройка"); return false; }
        if (paid == null && old == null && sim.Wheels.Count >= WheelSystem.Max) { Flash($"Не больше {WheelSystem.Max} турбин"); return false; }
        if (paid == null && old == null && LaneHit(center, radius)) { Flash(LaneText); return false; }
        if (paid == null && old == null && sim.Wheels.List.Exists(w => w.rows != rows && Vector2.Distance(w.center, center) < 4f)) { Flash("На этой оси уже стоит турбина"); return false; }
        var site = new Site { name = rows > 1 ? "Большая турбина" : "Турбина", wheelCenter = center, wheelRadius = radius, replaces = old != null };
        site.order = OrderKind.Turbine;
        site.write = w => { w.Write(center); w.Write(radius); w.WriteMat(mat); w.Write((byte)rows); };
        bool undo = undoing, free = Free;
        if (old != null)
        {
            int was = old.mat;
            site.revert = () => { if (sim.Wheels.List.Contains(old)) PlaceTurbine(center, radius, was, rows); };
            site.alive = () => sim.Wheels.List.Contains(old);
            site.finish = () =>
            {
                GiveBack(center, MaterialDB.ItemOf[old.mat], TurbinePrice(old.radius, rows), undo, free);
                old.mat = mat;            // keeps spinning
            };
        }
        else
        {
            WheelSystem.Wheel made = null;
            site.finish = () =>
            {
                if (sim.Wheels.Count >= WheelSystem.Max) { Sites.Return(site); return; }
                sim.Wheels.Add(center, radius, BladesOf(rows), mat, rows);
                made = sim.Wheels.List[sim.Wheels.Count - 1];
            };
            site.revert = () =>
            {
                if (made == null || !sim.Wheels.List.Contains(made)) return;
                if (made.dynamo != 0) GiveBack(center, BuildCatalog.OptionOf(BuildCatalog.Kind.Dynamo, made.dynamo), true, free);
                sim.Wheels.Remove(made);
                GiveBack(center, MaterialDB.ItemOf[made.mat], TurbinePrice(radius, rows), true, free);
            };
        }
        Order(site, o, TurbinePrice(radius, rows));
        return true;
    }

    // ------------------------------------------------------------ drawing (from OnGUI)
    GUIStyle label, labelSmall, labelCenter, header, catButton, itemButton;

    void Styles()
    {
        if (label != null) return;
        label = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
        labelSmall = new GUIStyle(GUI.skin.label) { fontSize = 11, richText = true, wordWrap = true };
        labelCenter = new GUIStyle(labelSmall) { alignment = TextAnchor.UpperCenter };
        header = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, richText = true };
        catButton = new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold };
        itemButton = new GUIStyle(GUI.skin.button) { padding = new RectOffset(2, 2, 2, 2) };
    }

    static readonly Color Gold = new Color(1f, 0.78f, 0.3f);

    static void Fill(Rect r, Color c)
    {
        var prev = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = prev;
    }

    static void Frame(Rect r, Color c, float t = 1f)
    {
        Fill(new Rect(r.x, r.y, r.width, t), c);
        Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
        Fill(new Rect(r.x, r.y, t, r.height), c);
        Fill(new Rect(r.xMax - t, r.y, t, r.height), c);
    }

    void Layout(float leftReserved)
    {
        var cats = BuildCatalog.Categories;
        catW = Mathf.Min(96f, (Ui.W - leftReserved - 20f) / cats.Count - 4f);
        catButton.fontSize = catW < 90f ? 11 : 13;
        float barW = cats.Count * (catW + 4) + 12;
        barRect = new Rect(Mathf.Clamp((Ui.W - barW) * 0.5f, leftReserved, Mathf.Max(leftReserved, Ui.W - barW - 8)), Ui.H - CatH - 20, barW, CatH + 12);
        int n = OpenCategory == PrintsCategory ? PrintSlotsShown : OpenCategory >= 0 ? Mathf.Max(1, cats[OpenCategory].Shown.Count) : 1;
        itemW = Mathf.Min(76f, (Ui.W - leftReserved - 24f) / n - 4f);
        float itemsW = Mathf.Max(300f, n * (itemW + 4) + 16);
        itemsRect = new Rect(Mathf.Clamp(barRect.center.x - itemsW * 0.5f, leftReserved, Mathf.Max(leftReserved, Ui.W - itemsW - 8)), barRect.y - ItemH - 34, itemsW, ItemH + 30);
        statusRect = new Rect(itemsRect.x, (OpenCategory >= 0 ? itemsRect.y : barRect.y) - 28, Mathf.Max(itemsRect.width, 520f), 24);
        // the materials and the stock get as much height as there is over the open section
        float room = (Active ? statusRect.y : itemsRect.y) - 8f - RightTop;
        int rows = Active ? Selected.options.Length : StockRows();
        optionH = Mathf.Clamp((room - 30f) / Mathf.Max(1, rows), 18f, 44f);
        stockColumns = !Active && 30f + rows * 20f > room ? 2 : 1;
        paletteRect = new Rect(Ui.W - PaletteW - 8, RightTop, PaletteW, 30f + (Active ? rows * optionH : Mathf.CeilToInt(rows / (float)stockColumns) * 20f + 4f));
        coinRect = new Rect(Ui.W - 108, 8, 100, 30);
        upgradesRect = new Rect(coinRect.x - 138, 8, 132, 30);
    }

    /// Ghost of the selected item over the world; call before the panels.
    public void DrawPreview(Vector2 camPos, float ppc, bool mouseOverUI)
    {
        if (!Active && !PrintMode) return;
        Gfx.SetView(camPos, ppc);
        if (Active) { DrawLanes(null); if (!Mute) DrawTargets(); }
        if (mouseOverUI && !frozenHover && !PrintMode) return;
        cursorGui = frozenHover
            ? new Vector2((hoverWorld.x - camPos.x) * ppc, Screen.height - (hoverWorld.y - camPos.y) * ppc)
            : Event.current.mousePosition;
        ghostForeign = Free ? null : Land.Foreign(GhostArea());
        if (PrintMode) { DrawPrintPreview(mouseOverUI); return; }
        Rect CubeRect(int cx, int cy)
        {
            float s = FluidSim.Cube * ppc;
            float x = (cx * FluidSim.Cube - camPos.x) * ppc, y = (cy * FluidSim.Cube - camPos.y) * ppc;
            return new Rect(x, Screen.height - y - s, s, s);
        }
        Color mc = sim.MatTable[Material].color;
        var fill = new Color(Mathf.Lerp(mc.r, 1f, 0.35f), Mathf.Lerp(mc.g, 1f, 0.35f), Mathf.Lerp(mc.b, 1f, 0.35f), 0.6f);
        var border = Snap ? new Color(1f, 0.8f, 0.35f, 0.75f) : new Color(1, 1, 1, 0.7f);     // gold: snapping is on
        if (BeltItem) DrawRoutePreview(fill);
        else if (TubeItem) DrawTubeGhost();
        else if (Selected.line) DrawLinePreview(CubeRect, fill, camPos, ppc);
        else if (LampItem) DrawLampGhost(border);
        else if (DoserItem) DrawDoserGhost(border);
        else if (DeviceItem) DrawDeviceGhost(border);
        else if (LinkItem) DrawLinkGhost();
        else if (WiringItem) DrawWiringGhost(border);
        else if (PipingItem) DrawPipingGhost();
        else if (TileItem)
        {
            var pos = stroke ? strokeFrom + strokeLast * N : HoverPos;
            int Rotation = ValveTurn;
            var cells = BuildCatalog.CellsFor(Selected, Rotation);
            bool known = view.Covers(pos.y, pos.y + N - 1);
            var q = GetQuote(pos, Selected, Rotation, Material, c => known ? (view.MatAt(c), view.FlagsAt(c)) : (0u, 0u));
            var oldValve = Selected.kind == BuildCatalog.Kind.Valve ? ReplaceableValve(pos, Selected, Rotation, Material) : null;
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                if (!cells[y * N + x]) continue;
                var r = CubeRect(pos.x + x, pos.y + y);
                bool swap = oldValve != null || ((q.swap >> (y * N + x)) & 1ul) != 0 || (known && Selected.kind == BuildCatalog.Kind.Valve && Replaceable(pos + new Vector2Int(x, y)));
                bool taken = !swap && ((known && !Buildable(view.MatAt(pos + new Vector2Int(x, y)))) || OnShotLane(pos + new Vector2Int(x, y)));
                Fill(r, taken ? new Color(1f, 0.3f, 0.25f, 0.28f) : swap ? SwapCol(fill) : fill);
                if (!taken && ppc * FluidSim.Cube >= 6f) Frame(r, new Color(1, 1, 1, 0.25f));
            }
            var a = CubeRect(pos.x, pos.y + N - 1);
            var b = CubeRect(pos.x + N - 1, pos.y);
            var box = new Rect(a.x, a.y, b.xMax - a.x, b.yMax - a.y);
            Frame(box, border, Mathf.Max(1f, ppc * 0.25f));
            if (Selected.kind == BuildCatalog.Kind.Valve)
            {
                var d = ValveSystem.DirOf(Rotation);
                Gfx.FlowArrow(box.center,new Vector2(d.x,-d.y),box.width,DirectionColor,Selected.filter);
            }

            string txt;
            bool lane = LaneHit(new RectInt(pos, new Vector2Int(N, N)), (x, y) => cells[y * N + x]);
            if (lane) { WarnLane(new RectInt(pos, new Vector2Int(N, N))); txt = LaneLabel; }
            else if (q.Nothing && Sites.Overlaps(new RectInt(pos, new Vector2Int(N, N)))) txt = "<color=#aaa>здесь уже идёт стройка</color>";
            else if (Selected.kind == BuildCatalog.Kind.Valve)
                txt = oldValve == null && !ValveFits(pos, Selected, Rotation) ? "<color=#ff7a6a>мешает порода, механизм или другой клапан</color>"
                    : (oldValve != null ? "заменить: " : "") + CostText(ValvePrice) + $"   пропускает {ValveSystem.DirName(Rotation)}"
                        + (oldValve == null && BeltThrough(pos, Rotation) != 0 ? ", лента сверху едет дальше" : "");
            else txt = q.Nothing ? "<color=#aaa>уже построено</color>" : (q.swap != 0 ? "заменить: " : "") + CostText(Machines.CubesCost(Option.item, q.cubes));
            DrawCursorLabel(txt);
        }
        else if (IsDrill(Selected))
        {
            Gfx.SetView(camPos, ppc);
            var pos = HoverPos;
            int wide = ShaftW(Selected);
            bool Body(int x, int y) => DrillSystem.Body(wide, x, y);
            bool swap = Drills.List.Exists(d => d.pos == pos && d.w == wide && d.mat != Material);
            var ghost = new DrillSystem.Drill { pos = pos, mat = Material, w = wide };
            ghost.headY = ghost.ParkY;
            var foot = ghost.Foot;
            bool known = view.Covers(foot.yMin, foot.yMax - 1);
            int blocked = 0;
            for (int y = 0; y < foot.height; y++)
            for (int x = 0; x < foot.width; x++)
            {
                if (!Body(x, y)) continue;
                bool taken = !swap && known && !Buildable(view.MatAt(foot.min + new Vector2Int(x, y)));
                if (taken) blocked++;
                Fill(CubeRect(foot.x + x, foot.y + y), taken ? new Color(1f, 0.3f, 0.25f, 0.5f) : swap ? SwapCol(fill) : fill);
            }
            for (int k = 0; k < wide; k += N) Fill(Gfx.CubeRect(pos.x + k, pos.y, N), new Color(1f, 0.85f, 0.3f, 0.15f));   // shaft
            bool clash = Sites.Overlaps(foot) || Machines.Overlaps(foot) || (!swap && Drills.Overlaps(foot));
            bool lane = !swap && LaneHit(foot, Body);
            if (lane) WarnLane(foot);
            DrillSystem.DrawRig(ghost, mc, false, 0.55f, clash);
            DrillSystem.DrawPorts(pos, wide, true, 0.9f);
            Frame(Gfx.WorldRect(foot.xMin * FluidSim.Cube, foot.yMin * FluidSim.Cube, foot.xMax * FluidSim.Cube, foot.yMax * FluidSim.Cube),
                clash || lane || blocked > 0 ? new Color(1f, 0.3f, 0.25f, 0.8f) : border, 1f);
            DrawCursorLabel(lane ? LaneLabel : clash ? "<color=#ff7a6a>мешает другой механизм или стройка</color>"
                : blocked > 0 ? $"<color=#ff7a6a>занято {blocked} куб.</color>"
                : swap ? "заменить: " + CostText(Option.count) : CostText(Option.count) + (wide > N ? "   бурит вниз от этих блоков" : "   бурит вниз от этого блока"));
        }
        else if (MachineItem)
        {
            Gfx.SetView(camPos, ppc);
            var kind = KindOf(Selected);
            var origin = HoverPos;                 // first: it sets the turn
            var old = ReplaceTarget(kind);
            int turn = old != null && !Turnable(kind) ? old.turn : Turn;
            bool mirrored = (turn & 1) == 1, over = GoesOver(Selected.kind);
            var s = MachineSystem.CubesOf(kind);
            bool known = view.Covers(origin.y, origin.y + s.y - 1);
            int blocked = 0, under = 0;
            for (int y = 0; y < s.y; y++)
            for (int x = 0; x < s.x; x++)
            {
                bool body = MachineSystem.Body(kind, mirrored, x, y);
                if (!body && kind != MachineKind.Forester) continue;
                var q = origin + new Vector2Int(x, y);
                bool taken = old == null && known && !Fits(q, over), swap = old != null || (known && over && Replaceable(q));
                if (taken) blocked++;
                else if (swap) under++;
                if (!body && !taken) continue;
                Fill(CubeRect(origin.x + x, origin.y + y), taken ? new Color(1f, 0.3f, 0.25f, 0.5f) : swap ? SwapCol(fill) : fill);
            }
            var ports = MachineSystem.LayoutPorts(kind, origin, turn);
            foreach (var p in ports) MachineSystem.DrawPort(p, kind != MachineKind.Storage || !p.output, 0.9f);
            for (int i = 0; kind == MachineKind.Crossing && i < ports.Count; i += 2)      // where each stream goes
            {
                Vector2 from = CubeRect(ports[i].cube.x, ports[i].cube.y).center, to = CubeRect(ports[i + 1].cube.x, ports[i + 1].cube.y).center;
                Gfx.FlowArrow((from + to) * 0.5f, (to - from).normalized, (to - from).magnitude, DirectionColor);
            }
            if (kind == MachineKind.Mirrors) MachineSystem.DrawMirrorField(origin, null, 0.5f, 0.75f);
            if (kind == MachineKind.WindTurbine) MachineSystem.DrawWindBase(origin, sim.MatTable[Material].color, 0.75f, true);
            if (kind == MachineKind.Knife) MachineSystem.DrawKnifeBody(origin, 0f, false, 0.75f);
            if (kind == MachineKind.Transformer) MachineSystem.DrawTrafoBody(origin, mirrored, Material, 0.75f);
            if (kind == MachineKind.Electrode) MachineSystem.DrawRod(origin, sim.MatTable[Material].color, 0f, 0.75f);
            if (MachineSystem.IsEmitter(kind)) MachineSystem.DrawEmitterBody(kind, origin, mirrored, sim.MatTable[Material].color, true, 0.75f);
            if (MachineSystem.IsPhoto(kind)) MachineSystem.DrawPhotoBody(kind, origin, mirrored, sim.MatTable[Material].color, Color.white, 0f, 0f, 0.75f, true);
            if (MachineSystem.IsCooler(kind)) MachineSystem.DrawCoolerBody(kind, origin, mirrored, sim.MatTable[Material].color, 0.5f, 0.7f, 0.75f);
            if (kind == MachineKind.Gate)
            {
                MachineSystem.DrawGateBody(origin, turn, MachineSystem.GateLength(turn), sim.MatTable[Material].color, false, 0.75f);
                var way = MachineSystem.GuiRect(MachineSystem.BoltRect(origin, turn, 0, MachineSystem.GateLength(turn)));
                Fill(way, new Color(1f, 0.8f, 0.35f, 0.16f));
                Frame(way, new Color(1f, 0.8f, 0.35f, 0.7f), 1f);
            }
            if (kind == MachineKind.Drive)
            {
                MachineSystem.DrawDriveBody(origin, turn, 0f, sim.MatTable[Material].color, Drive.Why.None, 0.75f);
                var way = MachineSystem.GuiRect(MachineSystem.DriveWay(origin, turn));
                Fill(way, new Color(1f, 0.8f, 0.35f, 0.16f));
                Frame(way, new Color(1f, 0.8f, 0.35f, 0.7f), 1f);
            }
            string ground = kind == MachineKind.Planter && old == null ? DrawDrop(origin) : null;
            var rect = new RectInt(origin, s);
            bool clash = System.Array.Exists(MachineSystem.Parts(kind, origin), p => Sites.Overlaps(p)) || (old == null && MachineInTheWay(kind, origin));
            bool lane = old == null && LaneHit(rect, (x, y) => MachineSystem.Body(kind, mirrored, x, y));
            if (lane) WarnLane(rect);
            string sky = old == null && kind == MachineKind.Launcher ? SkyBlocked(origin) : null;
            if (kind == MachineKind.Launcher) DrawLane(MachineSystem.Lane(origin), sky != null);
            foreach (var p in MachineSystem.Parts(kind, origin)) Frame(MachineSystem.GuiRect(p), clash || lane || sky != null || blocked > 0 ? new Color(1f, 0.3f, 0.25f, 0.8f) : border, 1f);
            DrawCursorLabel(lane ? LaneLabel : sky != null ? $"<color=#ff7a6a>{sky}</color>" : clash ? "<color=#ff7a6a>мешает другой механизм или стройка</color>"
                : blocked > 0 ? $"<color=#ff7a6a>занято {blocked} куб.</color>"
                : ground != null ? $"<color=#ffb060>{ground}</color>"
                : old != null && old.mat == Material ? $"повернуть: {TurnText(Selected)}"
                : old != null ? "заменить, содержимое останется: " + CostText(Option.count)
                : CostText(Option.count) + $"   {(kind == MachineKind.Launcher ? "путь вверх свободен" : TurnText(Selected))}" + (under > 0 ? $"   заменит {under} куб." : ""));
        }
        else
        {
            int rows = TurbineRows, blades = BladesOf(rows);
            var old = ReplaceableWheel(SnapTurbine(hoverWorld), Material, rows);
            var c = old != null ? old.center : SnapTurbine(hoverWorld);
            float radius = old != null ? old.radius : TurbineRadius;
            float hub = Mathf.Max(3f, radius * 0.12f), dot = Mathf.Max(2f, ppc * 1.4f);
            void Dot(Vector2 w)
            {
                float x = (w.x - camPos.x) * ppc, y = Screen.height - (w.y - camPos.y) * ppc;
                Fill(new Rect(x - dot * 0.5f, y - dot * 0.5f, dot, dot), fill);
            }
            for (int k = 0; k < blades; k++)
            {
                var d = new Vector2(Mathf.Cos(k * Mathf.PI * 2f / blades), Mathf.Sin(k * Mathf.PI * 2f / blades));
                for (float r = hub; r <= radius; r += 1.2f) Dot(c + d * r);
            }
            for (float t = 0; t < Mathf.PI * 2f; t += 0.5f / Mathf.Max(hub, 1f)) Dot(c + new Vector2(Mathf.Cos(t), Mathf.Sin(t)) * hub);
            bool lane = old == null && LaneHit(c, radius);
            if (lane) foreach (var l in Lanes) if (Meets(l, c, radius)) DrawLane(l, true);
            DrawCursorLabel(lane ? LaneLabel : (old != null ? "заменить: " : "") + CostText(TurbinePrice(radius, rows)) + $"   радиус {radius:0}");
        }
    }

    string TurnText(BuildCatalog.Item it) => it.kind == BuildCatalog.Kind.Forester ? Machines.JoinsRow(HoverPos) ? "встанет в ряд" : "входы внизу, выходы вверху" : it.kind == BuildCatalog.Kind.Crossing ? MachineSystem.CrossName(Turn) : it.kind == BuildCatalog.Kind.Mirrors ? "наводится после постройки" : it.kind == BuildCatalog.Kind.WindTurbine ? $"ветер на этой высоте ×{MachineSystem.HeightShare(MachineSystem.HubOf(HoverPos).y):0.00}" : it.kind == BuildCatalog.Kind.Knife ? "кабели — после постройки" : it.kind == BuildCatalog.Kind.Electrode ? "дуга — от нижнего конца"
        : it.kind == BuildCatalog.Kind.Gate ? $"выезжает {ValveSystem.DirName(Rotation)} на {GateLength} куб." : it.kind == BuildCatalog.Kind.Drive ? $"толкает {ValveSystem.DirName(Rotation)}, ход {DriveLength} куб." : it.kind == BuildCatalog.Kind.Cooler ? MachineSystem.CoolerWay(KindOf(it), Turn == 1) : AllRound(it) ? MachineSystem.ShineWay(KindOf(it), Turn == 1) : it.kind == BuildCatalog.Kind.Transformer ? $"высокая сторона {(Turn == 1 ? "слева" : "справа")}" : (Turn & 1) == 1 ? "зеркально" : "обычно";

    /// Line from a planter's ghost down to where its tree would stand; returns what is wrong with that place.
    string DrawDrop(Vector2Int origin)
    {
        const float C = FluidSim.Cube;
        if (!view.Covers(origin.y - MachineSystem.MaxDrop, origin.y)) return null;
        string wrong = MachineSystem.GroundUnder(origin, q => view.MatAt(q), q => view.FlagsAt(q), out var root);
        var col = wrong == null ? new Color(0.5f, 1f, 0.5f, 0.75f) : new Color(1f, 0.6f, 0.3f, 0.75f);
        float x = (root.x + 0.5f) * C;
        Gfx.WorldLine(new Vector2(x, origin.y * C), new Vector2(x, root.y * C), 0.3f, col);
        Gfx.WorldLine(new Vector2(x - 6f, root.y * C), new Vector2(x + 6f, root.y * C), 0.5f, col);
        if (wrong == null) Gfx.Frame(Gfx.WorldRect(x - TreeGrowth.Reach * C, root.y * C, x + TreeGrowth.Reach * C, (root.y + TreeGrowth.Height) * C), new Color(0.5f, 1f, 0.5f, 0.3f), 1f);
        return wrong;
    }

    const string LaneLabel = "<color=#ff7a6a>здесь пролетает снаряд пушки доставки</color>";

    /// Shows in red the lanes that cross a rectangle of cubes.
    void WarnLane(RectInt r) { foreach (var l in Lanes) if (l.Overlaps(r)) DrawLane(l, true); }

    static Color SwapCol(Color fill) => Color.Lerp(fill, new Color(1f, 0.8f, 0.3f, 0.75f), 0.45f);

    /// Price of the selected item next to the ghost, with where it will come from.
    string CostText(int cost)
    {
        if (Free) return "бесплатно";
        if (cost == 0) return "без доплаты";
        int have = Machines.InStorages(Option.item);
        string price = $"{cost} × {MaterialDB.Names[Option.item]}";
        if (Option.alsoCount > 0)
        {
            price += $" + {Option.alsoCount} × {MaterialDB.Names[Option.also]}";
            if (MaterialDB.IsLiquid(Option.also)) return $"{price} <color=#ffd070>{(have < cost ? $"на складах {have}, остальное принести, " : "")}жидкое — захватом или трубой</color>";
            int more = Machines.InStorages(Option.also);
            if (have < cost || more < Option.alsoCount) return $"{price} <color=#ffd070>на складах {have} и {more}, остальное принести</color>";
        }
        return have >= cost ? $"{price} <color=#8fe08f>со склада</color>"
            : have > 0 ? $"{price} <color=#ffd070>на складе {have}, остальное принести</color>"
            : $"{price} <color=#ffd070>принести захватом</color>";
    }

    /// Share of the default speed a building of this material works at ("" if the building has no speed).
    string SpeedText(BuildCatalog.Item it, BuildCatalog.Option o)
    {
        bool belt = it.kind == BuildCatalog.Kind.Conveyor || it.kind == BuildCatalog.Kind.Splitter || it.kind == BuildCatalog.Kind.Crossing;
        float k = belt ? sim.MatTable[o.mat].beltSpeed : o.speed;
        bool has = belt || IsDrill(it) || (IsMachine(it) && it.kind != BuildCatalog.Kind.Storage && it.kind != BuildCatalog.Kind.Launcher && it.kind != BuildCatalog.Kind.Accumulator && it.kind != BuildCatalog.Kind.Well && it.kind != BuildCatalog.Kind.Column && it.kind != BuildCatalog.Kind.Burner && !Loose(it)) || it.kind == BuildCatalog.Kind.Dynamo;
        return !has ? "" : o.boost > 1f ? $"{k * 100f:0}→{k * o.boost * 100f:0}%" : $"{k * 100f:0}%";
    }

    /// What its metal means for a wire, an accumulator, a transformer.
    static string Electrics(BuildCatalog.Item it, BuildCatalog.Option o) => it.kind switch
    {
        BuildCatalog.Kind.Wire => $", до {PowerSystem.Amps(PowerSystem.MetalOf(o.mat).amps)}, {PowerSystem.MetalOf(o.mat).ohm * 10f:0.0} Ом на 10 кубов",
        BuildCatalog.Kind.Accumulator => $", {PowerSystem.LevelText(PowerSystem.CellLevel(o.mat))}, {PowerSystem.Joules(PowerSystem.RoomOf(o.mat))}, отдаёт до {PowerSystem.Watts(PowerSystem.GivesOf(o.mat))}",
        BuildCatalog.Kind.Transformer => $", до {PowerSystem.LevelText(PowerSystem.TopOf(o.mat))}, до {PowerSystem.Watts(PowerSystem.WattsOf(o.mat))}",
        _ => "",
    };

    string PriceText(BuildCatalog.Item it, BuildCatalog.Option o)
    {
        string speed = SpeedText(it, o);
        return $"{Mathf.Max(o.count, 1)} × {MaterialDB.Names[o.item]}{(o.count == 0 ? $" за {BuildCatalog.CubesPerItem} куба" : "")}{(o.alsoCount > 0 ? $" + {o.alsoCount} × {MaterialDB.Names[o.also]}" : "")} <color=#aaa>({MaterialDB.Names[o.mat]}{(it.kind == BuildCatalog.Kind.Storage ? $", вмещает {MachineSystem.CapacityOf(o.mat)}" : "")}{(speed != "" ? $", {(it.kind == BuildCatalog.Kind.Dynamo ? "ток" : "скорость")} {speed}" : "")}{(o.watts > 0f ? $", {(o.boost > 1f ? "с током " : "")}{o.watts:0} Вт{(o.level > 0 ? $" при {PowerSystem.LevelText(o.level)}" : "")}" : "")}{Electrics(it, o)})</color>";
    }

    int StockRows()
    {
        int n = 0;
        foreach (int m in MachineSystem.StorageItems) if (Machines.InStorages(m) > 0) n++;
        return Mathf.Max(n, 2);
    }

    void DrawStock(ref string hoverText, ref Rect anchor)
    {
        int i = 0;
        foreach (int m in MachineSystem.StorageItems)
        {
            int have = Machines.InStorages(m);
            if (have == 0) continue;
            float w = (PaletteW - 12f) / stockColumns;
            var r = new Rect(paletteRect.x + 8 + i % stockColumns * w, paletteRect.y + 28 + i / stockColumns * 20, w, 20);
            GUI.DrawTexture(new Rect(r.x, r.y + 1, 18, 18), ToolIcons.Item(m));
            GUI.Label(new Rect(r.x + 20, r.y, w - 20, 20), stockColumns == 1 ? $"{MaterialDB.Names[m]} <b>{have}</b>" : $"<b>{have}</b>", labelSmall);
            if (stockColumns > 1 && r.Contains(Event.current.mousePosition)) { hoverText = $"<b>{MaterialDB.Names[m]}</b>: {have}"; anchor = r; }
            i++;
        }
        if (i == 0) GUI.Label(new Rect(paletteRect.x + 8, paletteRect.y + 28, PaletteW - 16, 38), "<color=#aaa>Пусто. Стройке материалы приносят захватом (G).</color>", labelSmall);
    }

    static readonly Color DirectionColor = new Color(.90f,.71f,.42f,.91f);

    /// While a belt, a platform or a trough is selected: every place in view it can serve. Belts: the ports of all
    /// machines. The others, as floors for liquids: the cups of casting machines and the outlets of valves that let a liquid through.
    void DrawTargets()
    {
        bool belt = Selected.kind == BuildCatalog.Kind.Conveyor;
        if (!belt && Selected.kind != BuildCatalog.Kind.Shape) return;
        Styles();
        foreach (var m in Machines.List)
        {
            MachineSystem.Feet(m.kind, m.origin, m.turn, !belt, feet);
            for (int i = 0; i < feet.Count; i++)
            {
                var (cube, side, output) = feet[i];
                var d = new Vector2Int(output ? side : -side, 0);
                if (!belt)
                    DrawTarget(MachineSystem.Cup(m.origin, m.mirrored), d, false, "вход: расплав");
                else    // the port with the two cubes of the line next to it; feet go in the order of the ports
                    DrawTarget(new RectInt(cube.x - (side > 0 ? 1 : 2), cube.y, 4, 3), d, output,
                        !output ? "вход" : m.kind == MachineKind.Storage && m.ports[i].mask == 0 ? "выход: фильтр пуст" : "выход");
            }
        }
        if (belt)
        {
            foreach (var d in Drills.List)
                for (int side = -1; side <= 1; side += 2)
                {
                    var q = DrillSystem.BeltFoot(d.pos, d.w, side);
                    DrawTarget(new RectInt(q.x - (side > 0 ? 1 : 2), q.y, 4, 3), new Vector2Int(side, 0), true, "выход");
                }
            return;
        }
        foreach (var v in Valves.List)
            if (v.PassesLiquid && v.Dir.y <= 0) DrawTarget(ValveSystem.Outlet(v), v.Dir, true, "выход");     // nothing to catch over a valve that lets up
    }

    /// One pulsing target: green where things go in, orange where they come out; `d`: the way they move.
    /// It keeps a readable size when the camera is far away.
    void DrawTarget(RectInt cubes, Vector2Int d, bool output, string text)
    {
        const float C = FluidSim.Cube;
        var r = Gfx.WorldRect(cubes.xMin * C, cubes.yMin * C, cubes.xMax * C, cubes.yMax * C);
        float grow = Mathf.Max(0f, 14f - Mathf.Min(r.width, r.height)) * 0.5f;
        r = new Rect(r.x - grow, r.y - grow, r.width + 2 * grow, r.height + 2 * grow);
        if (r.xMax < -100 || r.yMax < -100 || r.x > Screen.width + 100 || r.y > Screen.height + 100) return;
        float pulse = 0.5f + 0.5f * Mathf.Sin(GameClock.Real * 5f);
        var c = output ? MachineSystem.OutCol : MachineSystem.InCol;
        Fill(r, new Color(c.r, c.g, c.b, 0.08f + 0.09f * pulse));
        Frame(r, new Color(c.r, c.g, c.b, 0.4f + 0.22f * pulse), 2f);

        // the arrow stands outside: in front of an input, behind an output
        var dir = new Vector2(d.x, -d.y);
        float len = Mathf.Clamp(4f * C * Gfx.Ppc, 18f, 44f);
        var at = r.center + dir * ((output ? 1f : -1f) * ((d.x != 0 ? r.width : r.height) * 0.5f + len * 0.5f + 4f + 3f * pulse));
        Gfx.FlowArrow(at,dir,len,c);
        if (Gfx.Ppc < 1.6f) return;     // from afar the texts would cover the machines
        float w = label.CalcSize(new GUIContent(text)).x + 8;
        float x = d.x == 0 ? r.xMax + 4 : at.x < r.center.x ? r.x - w - 2 : r.xMax + 2;     // away from the machine
        float y = d.x == 0 ? at.y - 10 : Mathf.Min(r.y, at.y - len * 0.2f) - 22;
        Fill(new Rect(x, y, w, 20), new Color(0, 0, 0, 0.6f));
        var prev = GUI.contentColor;
        GUI.contentColor = c;
        GUI.Label(new Rect(x + 4, y, w, 20), text, label);
        GUI.contentColor = prev;
    }

    /// Ghost of a line: what it would fill, replace and take out of the way, arrows along a belt, its length and price.
    void DrawLinePreview(System.Func<int, int, Rect> cubeRect, Color fill, Vector2 camPos, float ppc)
    {
        var it = Selected;
        var r = RunTo(it, CubeAt(hoverWorld), stroke && strokeMoved);
        if (!view.Covers(r.Lowest - 2, r.Highest + 3)) return;
        int cubes = 0, setOff = 0, blocked = 0, open = 0;
        bool lane = false;
        foreach (var s in Plan(r, it, Material, view))
        {
            var c = cubeRect(s.q.x, s.q.y);
            if (s.act == Act.None) continue;
            if (s.act == Act.Blocked && OnShotLane(s.q)) { lane = true; WarnLane(new RectInt(s.q, Vector2Int.one)); }
            if (s.act == Act.Blocked) { blocked++; Fill(c, new Color(1f, 0.3f, 0.25f, 0.45f)); continue; }
            if (s.act != Act.Fill && BuildCatalog.PaidWith((int)view.MatAt(s.q), view.FlagsAt(s.q)) == Option.item) setOff++;
            if (s.act == Act.Open) { open++; Frame(c, new Color(1f, 0.55f, 0.2f, 0.9f), Mathf.Max(1f, ppc * 0.3f)); continue; }
            cubes++;
            Fill(c, s.act == Act.Swap ? SwapCol(fill) : fill);
            if (ppc * FluidSim.Cube >= 6f) Frame(c, Snap ? new Color(1f, 0.8f, 0.35f, 0.4f) : new Color(1, 1, 1, 0.25f));
        }
        float size = FluidSim.Cube * ppc;
        if (it.kind == BuildCatalog.Kind.Conveyor)
        {
            bool along = r.flow == r.dx;
            var d = new Vector2(r.flow, r.Sloped ? (along ? -r.slope : r.slope) : 0).normalized;       // GUI y down
            for (int i = Mathf.Min(1, r.Count - 1); i < r.Count; i += 8)
                Gfx.FlowArrow(cubeRect(r.Main(i).x, r.Main(i).y).center + new Vector2(0, -1.6f * size), i < r.len ? d : new Vector2(r.flow, 0), Mathf.Max(14f, 2.6f * size), DirectionColor);
        }
        string txt = lane ? LaneLabel : cubes + open == 0 ? (blocked > 0 ? "<color=#ff7a6a>здесь занято</color>" : "<color=#aaa>уже построено</color>")
            : CostText(Machines.CubesCost(Option.item, cubes - setOff)) + $"   длина {r.Count}" + (blocked > 0 ? $"   <color=#ff7a6a>занято {blocked}</color>" : "");
        DrawCursorLabel(txt);
    }

    string said;            // the last caption at the cursor
    int saidAt;
    /// What the ghost and the messages say, for a remote player.
    public string InWords => (Selected == null ? OpenCategory >= 0 ? $"открыт раздел {BuildCatalog.Categories[OpenCategory].name}" : "меню стройки закрыто"
        : $"{Selected.name} ({MaterialDB.Names[Material]}) {(InBlocks ? $"@{HoverPos.x},{HoverPos.y}" : "")} {(!InBlocks ? "" : MachineItem ? TurnText(Selected) : $"поворот {(autoTurn >= 0 ? autoTurn : Rotation)}")}{(Snap ? "" : " без прилипания")}") + (saidAt >= Time.frameCount - 2 ? " · " + StripTags(said) : "") + (Time.unscaledTime < flashUntil ? " · !!! " + StripTags(flash) : "");

    void DrawCursorLabel(string txt)
    {
        if (Mute) return;
        if (ghostForeign is Vector2Int far) txt = Land.Hint(far);
        said = txt; saidAt = Time.frameCount;
        Styles();
        var m = cursorGui;
        float w = label.CalcSize(new GUIContent(StripTags(txt))).x + 6f;
        var r = new Rect(Mathf.Max(4f, Mathf.Min(m.x + 18, Screen.width - w - 8)), m.y + 14, w + 4f, 22);
        Fill(new Rect(r.x - 4, r.y, w + 4f, 20), new Color(0, 0, 0, 0.55f));
        GUI.Label(r, txt, label);
    }

    Vector2 cursorGui;

    static string StripTags(string s) => System.Text.RegularExpressions.Regex.Replace(s, "<.*?>", "");

    /// Category bar, items panel, material palette and popups.
    public void Draw(float leftReserved)
    {
        Styles();
        Layout(leftReserved);
        var cats = BuildCatalog.Categories;
        var mouse = Event.current.mousePosition;
        string hoverText = null, hoverFilm = null;
        Rect hoverAnchor = default;

        // ---- category bar
        Hud.Back(barRect);
        for (int i = 0; i < cats.Count; i++)
        {
            var r = new Rect(barRect.x + 8 + i * (catW + 4), barRect.y + 6, catW, CatH);
            var prev = GUI.backgroundColor;
            bool open = OpenCategory == i, empty = cats[i].items.Count == 0 && i != PrintsCategory;
            GUI.backgroundColor = open ? new Color(1f, 0.8f, 0.35f) : empty ? new Color(0.6f, 0.6f, 0.6f) : Color.white;
            if (GUI.Button(r, empty ? $"<color=#999>{cats[i].name}</color>" : cats[i].name, catButton)) OpenCategory = open ? -1 : i;
            GUI.backgroundColor = prev;
            if (open) Frame(r, Gold, 2f);
            if (Marked("cat:" + cats[i].name)) Guide.Mark(r);
            if (r.Contains(mouse)) { hoverText = $"<b>{cats[i].name}</b>\n{cats[i].hint}{(empty ? "\n<color=#aaa>Пока пусто</color>" : "")}"; hoverAnchor = r; }
        }

        // ---- items of the open category
        if (OpenCategory >= 0)
        {
            var cat = cats[OpenCategory];
            Hud.Back(itemsRect);
            GUI.Label(new Rect(itemsRect.x + 8, itemsRect.y + 4, itemsRect.width - 16, 20), $"<b>{cat.name}</b>  <color=#aaa>{cat.hint}</color>", label);
            if (OpenCategory == PrintsCategory) DrawPrints(mouse, ref hoverText, ref hoverAnchor);
            else if (cat.items.Count == 0)
                GUI.Label(new Rect(itemsRect.x + 8, itemsRect.y + 34, itemsRect.width - 16, 40), "<color=#aaa>Здесь пока ничего нет — раздел появится позже.</color>", label);
            for (int i = 0; i < cat.Shown.Count; i++)
            {
                var it = cat.Shown[i];
                var r = new Rect(itemsRect.x + 8 + i * (itemW + 4), itemsRect.y + 26, itemW, ItemH);
                var prev = GUI.backgroundColor;
                bool sel = Selected == it, locked = !Free && Ups.Locked(it);
                GUI.backgroundColor = sel ? new Color(1f, 0.8f, 0.35f) : locked ? new Color(0.5f, 0.5f, 0.52f) : Color.white;
                if (GUI.Button(r, GUIContent.none, itemButton)) { if (sel) Deselect(); else Select(it); }
                GUI.backgroundColor = prev;
                if (sel) Frame(r, Gold, 2f);
                if (!it.diagonal && Marked("item:" + it.kind)) Guide.Mark(r);
                var icon = it.kind == BuildCatalog.Kind.Shape && sel ? null : it.icon;
                var ir = new Rect(r.center.x - 20, r.y + 6, 40, 40);
                if (locked) GUI.color = new Color(0.5f, 0.52f, 0.56f, 0.9f);
                if (icon != null) GUI.DrawTexture(ir, icon);
                else GUI.DrawTexture(ir, RotatedIcon(it));    // the selected shape shows its current rotation
                GUI.color = Color.white;
                if (locked) GUI.DrawTexture(new Rect(ir.xMax - 14, ir.yMax - 18, 22, 22), ToolIcons.Lock);
                DrawSlotKey(r, i);
                GUI.Label(new Rect(r.x + 2, r.y + 48, r.width - 4, 34), locked ? $"<color=#999>{TileName(it)}</color>" : TileName(it), labelCenter);
                string film = Films.Of(it);
                if (Films.Has(film) && Films.Badge(film, r, mouse)) { hoverFilm = film; hoverAnchor = r; }
                else if (r.Contains(mouse))
                {
                    string cost;
                    if (it.options[0].count > 0 || it.kind == BuildCatalog.Kind.Conveyor) cost = string.Join("\n", System.Array.ConvertAll(it.options, o => PriceText(it, o)));
                    else
                    {
                        int n = it.kind == BuildCatalog.Kind.Valve ? ValvePrice : it.kind == BuildCatalog.Kind.Turbine ? TurbinePrice(plainRadius) : it.kind == BuildCatalog.Kind.BigTurbine ? TurbinePrice(bigRadius, WheelSystem.BigRows) : BuildCatalog.CubePrice(it.CellCount);
                        cost = (it.line ? "1 шт. за каждые 4 куба" : $"{n} шт.") + " (брёвна, щебень или слитки — по материалу)";
                    }
                    string keys = it.kind != BuildCatalog.Kind.Conveyor && it.line ? "Зажать ЛКМ и вести — линия" + (it.diagonal ? ", R — наклон" : "") : it.kind == BuildCatalog.Kind.Shape || it.kind == BuildCatalog.Kind.Valve ? "R / Shift+R — поворот" : it.kind == BuildCatalog.Kind.Conveyor ? "ЛКМ — начало, повороты и конец, ПКМ — построить, Esc — сбросить путь, R — направление"
                        : it.kind == BuildCatalog.Kind.Wire ? "ЛКМ по двум зажимам, Esc — отпустить провод, Shift+1–3 — металл" : it.kind == BuildCatalog.Kind.Dynamo ? "ЛКМ по оси турбины, Shift+1–2 — ротор" : it.kind == BuildCatalog.Kind.Accumulator ? "ЛКМ — поставить, Shift+1–2 — материал"
                        : it.kind == BuildCatalog.Kind.Pipe ? "Зажать ЛКМ и вести — труба, Shift+1–2 — материал" : it.kind == BuildCatalog.Kind.Pump ? "ЛКМ по трубе, R — в какую сторону качать" : it.kind == BuildCatalog.Kind.Tap ? "ЛКМ по трубе, клик по готовому — настройки"
                        : it.kind == BuildCatalog.Kind.Signal ? "ЛКМ по прибору, потом по тому, чем управлять" : it.kind == BuildCatalog.Kind.Device ? "ЛКМ — поставить, клик по готовому — настройки"
                        : it.kind == BuildCatalog.Kind.Lamp ? "ЛКМ — повесить, Shift+1–2 — топливо" : it.kind == BuildCatalog.Kind.Turbine || it.kind == BuildCatalog.Kind.BigTurbine ? "[ ] — размер" : IsMachine(it) && it.kind != BuildCatalog.Kind.Launcher ? (it.kind == BuildCatalog.Kind.Crossing ? "R — куда едут потоки" : it.kind == BuildCatalog.Kind.Gate ? "R — куда выезжает, [ ] — длина" : it.kind == BuildCatalog.Kind.Drive ? "R — куда толкает, [ ] — ход" : AllRound(it) ? "R — повернуть" : it.kind == BuildCatalog.Kind.Mirrors || Plain(it) ? "ЛКМ — поставить" : "R — зеркально") + ", Shift+1–9 — материал" : "ЛКМ — поставить";
                    if (locked) keys = $"</color><color=#ffb060>Закрыто: откройте в улучшениях (U), весь путь — {Ups.For(it).PathCost} мон.";
                    hoverText = $"<b>{it.name}</b>\n{it.hint}\n<b>Цена:</b> {cost}\n<color=#aaa>{keys}</color>";
                    hoverAnchor = r;
                }
            }
        }

        // ---- status line of the selected item
        if (Active)
        {
            const string Hold = "зажать ЛКМ и вести — линия, Esc — отмена";
            string s = Selected.line && Selected.kind != BuildCatalog.Kind.Conveyor
                ? $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]}{(!Selected.diagonal ? "" : (Rotation & 1) == 0 ? " · спуск влево" : " · спуск вправо")}   <color=#aaa>{(Selected.diagonal ? "R — наклон, " : "")}{Hold}</color>"
                : Selected.kind == BuildCatalog.Kind.Shape
                ? $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]} · поворот {Rotation * 90}°   <color=#aaa>R — вращать, ЛКМ — ставить или вести прямую, с Shift — как угодно, Esc — отмена</color>"
                : Selected.kind == BuildCatalog.Kind.Conveyor
                ? RouteStatus()
                : TubeItem ? TubeStatus()
                : Selected.kind == BuildCatalog.Kind.Valve
                ? $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]} · пропускает {ValveSystem.DirName(Rotation)}   <color=#aaa>R / Shift+R — повернуть, ЛКМ — поставить, Esc — отмена</color>"
                : MachineItem
                ? $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]} {(Selected.kind == BuildCatalog.Kind.Launcher ? "" : " · " + TurnText(Selected))}   <color=#aaa>{(Selected.kind == BuildCatalog.Kind.Launcher ? "" : Selected.kind == BuildCatalog.Kind.Crossing ? "R — куда едут потоки, " : Selected.kind == BuildCatalog.Kind.Gate ? "R — куда выезжает, [ ] — длина, " : Selected.kind == BuildCatalog.Kind.Drive ? "R — куда толкает, [ ] — ход, " : AllRound(Selected) ? "R — повернуть, " : Selected.kind == BuildCatalog.Kind.Mirrors || Selected.kind == BuildCatalog.Kind.Forester || Plain(Selected) ? "" : "R — зеркально, ")}ЛКМ — поставить (курсор — середина{(Selected.kind == BuildCatalog.Kind.Crossing ? "" : " низа")}), Esc — отмена</color>"
                : WiringItem ? WiringStatus()
                : PipingItem ? PipingStatus()
                : DoserItem ? $"<b>{Selected.name}</b>   <color=#aaa>ЛКМ — надеть на ленту, Esc — отмена; сколько пропускать — клик по готовому дозатору</color>"
                : DeviceItem ? $"<b>{Selected.name}</b>   <color=#aaa>ЛКМ — поставить, Esc — отмена; настройки — клик по готовому прибору</color>"
                : LinkItem ? $"<b>Сигнальный провод</b>   <color=#aaa>{(linkFrom == null ? "кликните по датчику, рычагу или логике" : "кликните по тому, чем управлять, ПКМ — закончить")}</color>"
                : LampItem
                ? $"<b>Лампа</b> {LampSystem.FuelOf(Material).on}   <color=#aaa>ЛКМ — повесить, круг — докуда достаёт свет, Esc — отмена</color>"
                : IsDrill(Selected)
                ? $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]}   <color=#aaa>ЛКМ — поставить над местом бурения, Esc — отмена</color>"
                : $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]} · радиус {TurbineRadius:0}   <color=#aaa>[ ] — размер, ЛКМ — поставить, Esc — отмена</color>";
            float w = label.CalcSize(new GUIContent(s)).x + 20;
            statusRect.width = w;
            const float snapW = 116f;
            statusRect.x = Mathf.Clamp(statusRect.x, leftReserved, Mathf.Max(leftReserved, Ui.W - w - snapW - 12f));
            Fill(statusRect, new Color(0, 0, 0, 0.6f));
            GUI.Label(new Rect(statusRect.x + 8, statusRect.y + 2, w, 20), s, label);
            snapRect = new Rect(statusRect.xMax + 4, statusRect.y, snapW, statusRect.height);
            Fill(snapRect, new Color(0, 0, 0, 0.6f));
            Snap = GUI.Toggle(new Rect(snapRect.x + 6, snapRect.y + 2, snapW - 8, 20), Snap, " Прилипание");
            if (snapRect.Contains(mouse)) { hoverText = SnapHint; hoverAnchor = snapRect; }
        }
        else if (PrintMode)
        {
            string s = capturing ? (copying ? "<b>Копирование</b>" : "<b>Новый чертёж</b>") + "   <color=#aaa>зажать ЛКМ и обвести постройки рамкой, ПКМ или Esc — отмена</color>" : $"<b>{stamp.name}</b>   <color=#aaa>ЛКМ — поставить целиком (курсор — середина), ПКМ или Esc — закончить</color>";
            statusRect.width = label.CalcSize(new GUIContent(s)).x + 20;
            Fill(statusRect, new Color(0, 0, 0, 0.6f));
            GUI.Label(new Rect(statusRect.x + 8, statusRect.y + 2, statusRect.width, 20), s, label);
        }
        if (flash != null && Time.unscaledTime < flashUntil)
        {
            float fw = Mathf.Max(520f, label.CalcSize(new GUIContent(StripTags(flash))).x + 26f);
            var fr = new Rect(barRect.center.x - fw * 0.5f, statusRect.y - 30, fw, 24);
            Fill(fr, new Color(0.35f, 0.05f, 0.03f, 0.85f));
            GUI.Label(new Rect(fr.x + 10, fr.y + 3, fr.width - 20, 20), flash, label);
        }

        // ---- right panel: materials of the selected building, else what the storages hold
        Hud.Back(paletteRect);
        GUI.Label(new Rect(paletteRect.x + 8, paletteRect.y + 4, PaletteW - 16, 20), Active ? "Материал" : "На складах", header);
        if (!Active) DrawStock(ref hoverText, ref hoverAnchor);
        else for (int i = 0; i < Selected.options.Length; i++)
        {
            var o = Selected.options[i];
            int m = o.mat;
            var r = new Rect(paletteRect.x + 6, paletteRect.y + 28 + i * optionH, PaletteW - 12, optionH - (optionH < 22f ? 2 : 4));
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = Material == m ? new Color(1f, 0.8f, 0.35f) : Color.white;
            if (GUI.Button(r, GUIContent.none)) PickMaterial(m);
            GUI.backgroundColor = prev;
            if (Material == m) Frame(r, Gold, 2f);
            Color c = sim.MatTable[m].color;
            bool tight = optionH < 38f;      // many materials on a small screen: a line each
            var sw = tight ? new Rect(r.x + 5, r.center.y - Mathf.Min(8f, r.height * 0.5f - 1f), 16, Mathf.Min(16f, r.height - 2f)) : new Rect(r.x + 6, r.center.y - 13, 26, 26);
            Fill(sw, new Color(c.r, c.g, c.b, 1f));
            Frame(sw, new Color(0, 0, 0, 0.5f));
            bool shut = !Free && Ups.Locked(Selected, m);
            if (shut) GUI.DrawTexture(tight ? sw : new Rect(sw.x + 5, sw.y + 5, 26, 26), ToolIcons.Lock);
            string speed = SpeedText(Selected, o);
            string title = $"{MaterialDB.Names[m]}{(Selected.kind == BuildCatalog.Kind.Storage ? $" <color=#ffd070>{MachineSystem.CapacityOf(m)} шт.</color>" : "")}{(speed != "" ? $" <color=#ffd070>{speed}</color>" : "")}{(o.watts > 0f && o.boost <= 1f ? $" <color=#8fd0ff>{o.watts:0} Вт{(o.level > 0 ? $", {PowerSystem.LevelText(o.level)}" : "")}</color>" : "")}{(Selected.kind == BuildCatalog.Kind.Wire ? $" <color=#8fd0ff>до {PowerSystem.Amps(PowerSystem.MetalOf(m).amps)}</color>" : Selected.kind == BuildCatalog.Kind.Accumulator ? $" <color=#8fd0ff>{PowerSystem.LevelText(PowerSystem.CellLevel(m))}</color>" : Selected.kind == BuildCatalog.Kind.Transformer ? $" <color=#8fd0ff>{PowerSystem.Watts(PowerSystem.WattsOf(m))}</color>" : "")}";
            if (!tight) GUI.Label(new Rect(r.x + 40, r.center.y - 18, r.width - 44, 20), title, label);
            if (!tight && i < 10) GUI.Label(new Rect(r.xMax - (o.alsoCount > 0 ? 42 : 46), o.alsoCount > 0 ? r.center.y - 18 : r.center.y, 44, 18), $"<color=#888>Shift+{(i + 1) % 10}</color>", labelSmall);
            int have = Machines.InStorages(o.item), need = Mathf.Max(1, o.count);
            string Col(int h, int n) => h >= n ? "#8fe08f" : h > 0 ? "#ffd070" : "#ff8a7a";
            string Also(BuildCatalog.Option p) => MaterialDB.IsLiquid(p.also) ? $"<color=#ffd070><b>{p.alsoCount}</b></color>"        // no storage has any
                : $"<color={Col(Machines.InStorages(p.also), p.alsoCount)}><b>{Machines.InStorages(p.also)}</b></color><color=#bbb>/{p.alsoCount}</color>";
            string stock = $"<color={Col(have, need)}>{(have > 999 ? "склад" : "на складе")} <b>{have}</b></color>{(o.count > 0 ? $" <color=#bbb>/ {o.count}</color>" : "")}";
            if (tight)
            {
                string count = $"<color={Col(have, need)}><b>{(have > 999 ? "999+" : have.ToString())}</b></color>{(o.count > 0 ? $"<color=#bbb>/{o.count}</color>" : "")}"
                    + (o.alsoCount > 0 ? " " + Also(o) : "");
                float cw = labelSmall.CalcSize(new GUIContent(count)).x;
                GUI.Label(new Rect(r.x + 26, r.center.y - 10, r.width - 30 - cw, 20), title, label);
                GUI.Label(new Rect(r.xMax - cw - 4, r.center.y - 9, cw + 2, 18), count, labelSmall);
                stock = "";
            }
            else if (o.alsoCount > 0)      // both of its things, the icon tells which
            {
                var ir = new Rect(r.x + 40, r.center.y + 1, 15, 15);
                GUI.DrawTexture(ir, ToolIcons.Item(o.item));
                GUI.DrawTexture(new Rect(ir.x + 52, ir.y, 15, 15), ToolIcons.Item(o.also));
                GUI.Label(new Rect(ir.x + 17, r.center.y - 1, 40, 20), $"<color={Col(have, need)}><b>{have}</b></color><color=#bbb>/{o.count}</color>", labelSmall);
                stock = "";
                GUI.Label(new Rect(ir.x + 69, r.center.y - 1, 40, 20), Also(o), labelSmall);
            }
            GUI.Label(new Rect(r.x + 40, r.center.y - 1, r.width - 42, 20), stock, labelSmall);
            if (r.Contains(mouse) || ForceHoverMaterial == m) { hoverText = (shut ? $"<color=#ffb060>Закрыто: «{Ups.For(Selected, m).name}» в улучшениях (U), весь путь — {Ups.For(Selected, m).PathCost} мон.</color>\n" : "") + MaterialInfo(m, o); hoverAnchor = r; }
        }

        // ---- money
        Fill(coinRect, new Color(0, 0, 0, 0.55f));
        Frame(coinRect, new Color(1f, 0.8f, 0.35f, 0.6f));
        GUI.DrawTexture(new Rect(coinRect.x + 5, coinRect.y + 3, 24, 24), ToolIcons.Coin);
        GUI.Label(new Rect(coinRect.x + 34, coinRect.y + 5, coinRect.width - 36, 20), $"<b>{Machines.Market.Coins}</b>", label);
        if (coinRect.Contains(mouse)) { hoverText = $"<b>Золотые монеты</b>\nПриходят после выстрела пушки доставки за отправленные товары, тратятся в улучшениях. Следующий выстрел через {Machines.Market.Timer}."; hoverAnchor = coinRect; }

        GUI.backgroundColor = Ups.List.Exists(u => u.Unlocked && !u.Maxed && u.Price <= Machines.Market.Coins) ? new Color(1f, 0.85f, 0.45f) : Color.white;
        if (GUI.Button(upgradesRect, "<b>Улучшения</b> <color=#999>U</color>", catButton)) OpenUpgrades?.Invoke();
        GUI.backgroundColor = Color.white;
        if (Marked("btn:upgrades")) Guide.Mark(upgradesRect);
        if (upgradesRect.Contains(mouse)) { hoverText = "<b>Улучшения</b>  <color=#aaa>U</color>\nСетка улучшений и новых зданий, вехи. Кнопка золотая, когда на что-то хватает монет."; hoverAnchor = upgradesRect; }

        // ---- popup (drawn last, on top)
        if (hoverFilm != null) Films.Popup(hoverFilm, hoverAnchor);
        else if (hoverText != null) Ui.Popup(hoverText, hoverAnchor, 270f);
    }

    const string SnapHint = "<b>Прилипание</b>  <color=#aaa>C</color>\nПостройка сама сдвигается на пару кубов туда, где ей место: лента и пневмотруба — к порту механизма или к концу другой ленты, стена — вплотную к соседней, механизм — портом к порту, ленте или клапану. Без него всё встаёт ровно под курсор.";

    readonly System.Collections.Generic.Dictionary<BuildCatalog.Item, Texture2D[]> rotatedIcons = new System.Collections.Generic.Dictionary<BuildCatalog.Item, Texture2D[]>();

    Texture2D RotatedIcon(BuildCatalog.Item it)
    {
        if (!rotatedIcons.TryGetValue(it, out var arr)) rotatedIcons[it] = arr = new Texture2D[4];
        return arr[Rotation] ??= Rotation == 0 ? it.icon : BuildCatalog.ShapeIcon(BuildCatalog.CellsFor(it, Rotation));
    }

    // ------------------------------------------------------------ material details
    static readonly System.Collections.Generic.Dictionary<int, string> Blurb = new System.Collections.Generic.Dictionary<int, string>
    {
        { Mat.Wood, "Лёгкий и дешёвый, почти не проводит тепло — хороший теплоизолятор." },
        { Mat.Stone, "Основной строительный материал. Держит жар, медленно прогревается." },
        { Mat.Basalt, "Застывшая лава. Прочнее камня к жару, но при сильном нагреве снова плавится." },
        { Mat.Slate, "Слоистая порода: не плавится, а тепло держит втрое лучше камня. Для стен печей." },
        { Mat.Limestone, "Мягкая порода под самой поверхностью. Держит тепло как камень; щебень из него нужен для бетона." },
        { Mat.BrickWall, "Пористый: тепло почти не пропускает и копит его в себе вдвое больше камня. Лучшая изоляция, которую можно сделать, не добираясь до обсидиана." },
        { Mat.Quartzite, "Проводит тепло в девять раз лучше камня и не плавится: лучший пол для печи. На стены не годится — всё уйдёт наружу." },
        { Mat.Obsidian, "Самая твёрдая порода. Не плавится и почти не пропускает тепло: лучшая изоляция." },
        { Mat.Metal, "Проводит тепло втрое хуже меди, но держит высокую температуру." },
        { Mat.Copper, "Лучший проводник тепла: для теплообменников и котлов." },
        { Mat.Steel, "Железо с углеродом: прочнее, держит намагниченность." },
        { Mat.Aluminium, "Лёгкий, хорошо проводит тепло и ток, но плавится уже при 660 °C: не для печей." },
    };

    public static string Conductivity(float k) =>
        k < 1f ? "теплоизолятор" : k < 5f ? "низкая" : k < 25f ? "средняя" : k < 60f ? "высокая" : "очень высокая";

    /// What the material means for the thing in the hand: only what makes a difference there. Heat is told of where it matters, in walls and floors.
    public string MaterialInfo(int m, BuildCatalog.Option o)
    {
        var p = sim.MatTable[m];
        var it = Selected;
        var sb = new StringBuilder();
        sb.Append("<b><size=14>").Append(MaterialDB.Names[m]).Append("</size></b>\n");
        bool wall = it == null || it.kind == BuildCatalog.Kind.Shape;
        if (wall)
        {
            if (Blurb.TryGetValue(m, out var b)) sb.Append("<color=#bbb>").Append(b).Append("</color>\n");
        }
        else Means(sb, it, o);
        sb.Append(Withstands(p)).Append('\n');
        if (MaterialDB.Burns(p) && p.ash > 0f && wall) sb.Append(MaterialDB.AshLine(p) + "\n");
        if (wall || it.kind == BuildCatalog.Kind.Gate || it.kind == BuildCatalog.Kind.Valve)
            sb.Append($"Теплопроводность: <b>{p.conductivity:0.#}</b> ({Conductivity(p.conductivity)})\n");
        if (wall) sb.Append($"Теплоёмкость: <b>{p.heatCap:0.#}</b>\n");
        sb.Append($"Цена: {(o.count > 0 ? o.count + " ×" : $"1 за {BuildCatalog.CubesPerItem} куба,")} <b>{MaterialDB.Names[o.item]}</b>, на складах: <b>{Machines.InStorages(o.item)}</b>");
        if (o.alsoCount > 0) sb.Append($"\nи {o.alsoCount} × <b>{MaterialDB.Names[o.also]}</b>, " + (MaterialDB.IsLiquid(o.also) ? "принести захватом (G) или подвести трубой к стройке" : $"на складах: <b>{Machines.InStorages(o.also)}</b>"));
        return sb.ToString();
    }

    static string Withstands(MatProps p) => MaterialDB.Burns(p) ? $"<color=#ffb060>Горит: загорается от <b>{p.igniteT:0}°C</b></color>"
        : p.hotTo != 0 ? $"Не горит, плавится от <b>{p.hotT:0}°C</b>" : "Не горит и не плавится";

    void Means(StringBuilder sb, BuildCatalog.Item it, BuildCatalog.Option o)
    {
        string Percent(float k) => $"{k * 100f:0} %";
        switch (it.kind)
        {
            case BuildCatalog.Kind.Turbine:
                var make = WheelSystem.MakeOf(o.mat);
                sb.Append("<color=#bbb>").Append(char.ToUpper(make.say[0]) + make.say.Substring(1)).Append(".</color>\n");
                sb.Append($"Вес: <b>{Percent(make.weight)}</b> от деревянной\nСила потока на лопастях: <b>{Percent(make.push)}</b>\nТок от того же потока: примерно <b>{Percent(make.current)}</b>\n");
                break;
            case BuildCatalog.Kind.Dynamo:
                sb.Append(o.mat == Mat.Steel ? "<color=#bbb>Сталь держит намагниченность: ротор сам по себе магнит.</color>\n" : "<color=#bbb>Мягкое железо: намагничивается только от тока в обмотке.</color>\n");
                sb.Append($"Ток от той же турбины: <b>{Percent(o.speed)}</b>\nСильнее даёт — сильнее и тормозит колесо.\n");
                break;
            case BuildCatalog.Kind.Wire:
                var metal = PowerSystem.MetalOf(o.mat);
                sb.Append($"Держит до <b>{PowerSystem.Amps(metal.amps)}</b>, дальше плавится. Это:\n");
                foreach (float v in PowerSystem.Volts) sb.Append($"   при {v:0} В — {PowerSystem.Watts(metal.amps * v)}\n");
                sb.Append($"Теряет на 100 кубах при полном токе: <b>{Percent(metal.amps * metal.ohm * 100f / PowerSystem.Volts[0])}</b> при {PowerSystem.Volts[0]:0} В, {Percent(metal.amps * metal.ohm * 100f / PowerSystem.Volts[1])} при {PowerSystem.Volts[1]:0} В\n");
                break;
            case BuildCatalog.Kind.Accumulator:
                int level = PowerSystem.CellLevel(o.mat);
                sb.Append($"Напряжение: <b>{PowerSystem.LevelText(level)}</b>, " + (level == 0 ? "как у динамо: включайте прямо в их сеть. В сети с напряжением выше расплавится.\n" : $"только за трансформатором: от {PowerSystem.LevelText(0)} не заряжается.\n"));
                sb.Append($"Запас: <b>{PowerSystem.Joules(PowerSystem.RoomOf(o.mat))}</b>\nБерёт до <b>{PowerSystem.Watts(PowerSystem.TakesOf(o.mat))}</b>, отдаёт до <b>{PowerSystem.Watts(PowerSystem.GivesOf(o.mat))}</b>\n");
                sb.Append($"КПД: <b>{Percent(PowerSystem.CellKeeps(o.mat))}</b>. На каждый 1 кДж заряда уходит {1f / PowerSystem.CellKeeps(o.mat):0.0#} кДж\n");
                sb.Append($"Провод: {Bears(PowerSystem.TakesOf(o.mat), level)}\n");
                break;
            case BuildCatalog.Kind.Transformer:
                int top = PowerSystem.TopOf(o.mat);
                float watts = PowerSystem.WattsOf(o.mat);
                sb.Append($"Переводит: <b>{PowerSystem.LevelText(0)} ↔ {PowerSystem.LevelText(1)}</b>" + (top > 1 ? $" и <b>{PowerSystem.LevelText(1)} ↔ {PowerSystem.LevelText(2)}</b>" : "") + $"\nПропускает до <b>{PowerSystem.Watts(watts)}</b>, больше — перегреется\nПровода при полной нагрузке:\n");
                for (int k = 0; k <= top; k++) sb.Append($"   {PowerSystem.LevelText(k)}: {Bears(watts, k)}\n");
                break;
            case BuildCatalog.Kind.Storage:
                sb.Append($"Вмещает: <b>{MachineSystem.CapacityOf(o.mat)}</b>\n");
                break;
            case BuildCatalog.Kind.Conveyor:
                sb.Append($"Скорость: до <b>{DoserSystem.Full(sim.MatTable, o.mat):0.##}</b> кубов в секунду\n");
                break;
            default:
                string speed = SpeedText(it, o);
                if (speed != "") sb.Append($"Скорость: <b>{speed}</b>\n");
                break;
        }
        if (o.boost > 1f) sb.Append($"<color=#8fd0ff>Работает и без тока, от тока ({o.watts:0} Вт) в {o.boost:0.#} раза быстрее</color>\n");
    }

    /// The wires that stand that power at that voltage.
    static string Bears(float watts, int level)
    {
        float amps = watts / PowerSystem.Volts[level];
        var fit = new System.Collections.Generic.List<string>();
        foreach (var m in PowerSystem.Metals) if (m.amps >= amps) fit.Add(MaterialDB.Names[m.mat].ToLowerInvariant());
        return $"{PowerSystem.Amps(amps)}, " + (fit.Count == PowerSystem.Metals.Length ? "держит любой" : fit.Count > 0 ? string.Join(", ", fit) : "один провод не держит, тяните несколько");
    }
}
