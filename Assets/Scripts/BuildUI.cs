using System.Text;
using UnityEngine;

/// Build menu in the style of PC strategy games: a bar of categories at the bottom, the open category's
/// items above it, the palette of building materials on the right (with stock and a details popup),
/// a ghost of the selected item under the cursor. Placement spends the inventory unless Infinite is on.
public class BuildUI
{
    const int N = BuildCatalog.N;

    readonly FluidSim sim;
    readonly float[] inventory;

    public bool Infinite = true;
    public int OpenCategory = -1;
    public BuildCatalog.Item Selected;
    public int Rotation;                  // clockwise quarter turns
    public int Material = Mat.Stone;
    public float TurbineRadius = 40f;
    public int ForceHoverMaterial = -1;   // autotest screenshots: show this material's popup
    bool frozenHover;                     // autotest screenshots: ghost at a fixed point instead of the mouse

    public void FreezeHover(Vector2 world) { frozenHover = true; hoverWorld = world; hoverTile = TileAt(world); }
    public void RefreshHover() { if (TileItem) RequestOccupancy(hoverTile); }

    public bool Active => Selected != null;
    public bool TurbineSelected => Selected != null && Selected.kind == BuildCatalog.Kind.Turbine;
    bool TileItem => Selected != null && (Selected.kind == BuildCatalog.Kind.Shape || Selected.kind == BuildCatalog.Kind.Conveyor || Selected.kind == BuildCatalog.Kind.Valve);

    public DrillSystem Drills;
    public ValveSystem Valves;
    public System.Action Picked;            // an item was picked: the sandbox drops its other tools

    /// Player tool buttons share the bottom bar: LeftSlots before the categories, RightSlots after them.
    public int LeftSlots = 3, RightSlots = 1;
    public Rect LeftToolsRect, RightToolsRect;
    const float SlotGap = 10f;

    string flash;
    float flashUntil;
    Vector2Int lastPlaced = new Vector2Int(int.MinValue, 0);

    // materials of the hovered tile, read back from the GPU (a frame or two late)
    readonly uint[] occ = new uint[N * N];
    readonly Vector2Int[] occRowTile = new Vector2Int[N];
    Vector2Int hoverTile;
    Vector2 hoverWorld;

    // layout (screen / GUI coordinates, y down), recomputed every OnGUI
    Rect barRect, itemsRect, paletteRect, statusRect;
    float catX0;
    const float PaletteW = 186f, CatW = 96f, CatH = 40f, ItemW = 76f, ItemH = 84f;

    public BuildUI(FluidSim sim, float[] inventory)
    {
        this.sim = sim;
        this.inventory = inventory;
        for (int i = 0; i < N; i++) occRowTile[i] = new Vector2Int(int.MinValue, 0);
    }

    public bool IsOverUI(Vector2 gui) =>
        barRect.Contains(gui) || paletteRect.Contains(gui) || (OpenCategory >= 0 && itemsRect.Contains(gui)) || (Active && statusRect.Contains(gui));

    public void Flash(string text) { flash = text; flashUntil = Time.unscaledTime + 2.5f; }

    public void Select(BuildCatalog.Item item)
    {
        Selected = item;
        lastPlaced = new Vector2Int(int.MinValue, 0);
        if (item != null) Picked?.Invoke();
    }

    public void Deselect() => Selected = null;

    public static Vector2Int TileAt(Vector2 world) =>
        new Vector2Int(Mathf.FloorToInt(world.x / (FluidSim.Cube * N)), Mathf.FloorToInt(world.y / (FluidSim.Cube * N)));

    // ------------------------------------------------------------ input (from Update)
    /// Keys of the build mode. Returns true when it used the key so the sandbox does not.
    public void HandleKeys()
    {
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (Input.GetKeyDown(KeyCode.R) && TileItem)
            Rotation = (Rotation + (shift ? 3 : 1)) & 3;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (Selected != null) Selected = null;
            else OpenCategory = -1;
        }
        var mats = BuildCatalog.Materials;
        for (int i = 0; i < mats.Length && i < 10; i++)
            if (Input.GetKeyDown(i == 9 ? KeyCode.Alpha0 : KeyCode.Alpha1 + i)) Material = mats[i];
        if (TurbineSelected)
        {
            if (Input.GetKeyDown(KeyCode.LeftBracket)) TurbineRadius = Mathf.Max(12f, TurbineRadius - 4f);
            if (Input.GetKeyDown(KeyCode.RightBracket)) TurbineRadius = Mathf.Min(80f, TurbineRadius + 4f);
        }
    }

    /// Mouse in the world while an item is selected: click places, holding drags shapes tile by tile.
    public void HandleWorld(Vector2 world, bool down, bool held)
    {
        if (frozenHover) { RefreshHover(); return; }
        hoverWorld = world;
        hoverTile = TileAt(world);
        if (TileItem)
        {
            RequestOccupancy(hoverTile);
            if (down || (held && hoverTile != lastPlaced))
            {
                if (Selected.kind == BuildCatalog.Kind.Valve) PlaceValve(hoverTile, Selected, Rotation, Material);
                else PlaceShape(hoverTile, Selected, Rotation, Material);
                lastPlaced = hoverTile;
            }
        }
        else if (Selected.kind == BuildCatalog.Kind.Drill) { if (down) PlaceDrill(hoverTile, Material); }
        else if (down) PlaceTurbine(SnapTurbine(world), TurbineRadius, Material);
    }

    public bool PlaceDrill(Vector2Int tile, int mat)
    {
        if (Drills.Overlaps(tile)) { Flash("Слишком близко к другому буру"); return false; }
        int cost = DrillSystem.Cost + DrillSystem.PostCubes;
        if (!Infinite && inventory[mat] < cost)
        {
            Flash($"Не хватает материала «{MaterialDB.Names[mat]}»: нужно {cost}, есть {Mathf.FloorToInt(inventory[mat])}");
            return false;
        }
        if (!Infinite) inventory[mat] -= cost;   // the posts' share is settled with the exact count of placed cubes
        Drills.Add(tile, mat, !Infinite);
        return true;
    }

    void RequestOccupancy(Vector2Int tile)
    {
        sim.ReadCubes(tile.x * N, tile.y * N, N, (row, data) =>
        {
            for (int x = 0; x < N; x++) occ[row * N + x] = data[x];
            occRowTile[row] = tile;
        });
    }

    bool OccupancyKnown(Vector2Int tile)
    {
        for (int r = 0; r < N; r++) if (occRowTile[r] != tile) return false;
        return true;
    }

    /// Cubes the shape would add on this tile: its mask minus what already stands there.
    public int EstimateCost(Vector2Int tile, bool[] cells)
    {
        bool known = OccupancyKnown(tile);
        int c = 0;
        for (int i = 0; i < cells.Length; i++) if (cells[i] && (!known || occ[i] == 0)) c++;
        return c;
    }

    public bool PlaceShape(Vector2Int tile, BuildCatalog.Item item, int rotation, int mat)
    {
        var cells = BuildCatalog.CellsFor(item, rotation);
        int cost = EstimateCost(tile, cells);
        if (cost == 0) return false;   // everything already filled: nothing to add
        if (!Infinite && inventory[mat] < cost)
        {
            Flash($"Не хватает материала «{MaterialDB.Names[mat]}»: нужно {cost}, есть {Mathf.FloorToInt(inventory[mat])}");
            return false;
        }
        if (!Infinite) inventory[mat] -= cost;
        sim.BuildShape(tile.x * N, tile.y * N, N, BuildCatalog.Mask(cells), mat, !Infinite, cost, BuildCatalog.FlagsFor(item, rotation));
        return true;
    }

    /// A valve needs all of its 8 cubes free (a half-built valve would leak around itself).
    public ValveSystem.Valve PlaceValve(Vector2Int tile, BuildCatalog.Item item, int rotation, int mat)
    {
        var cells = BuildCatalog.CellsFor(item, rotation);
        int cost = EstimateCost(tile, cells);
        if (cost < item.CellCount || Valves.AtTile(tile) != null) { Flash("Клапану нужно свободное место: 4×2 куба поперёк середины блока"); return null; }
        if (!Infinite && inventory[mat] < cost)
        {
            Flash($"Не хватает материала «{MaterialDB.Names[mat]}»: нужно {cost}, есть {Mathf.FloorToInt(inventory[mat])}");
            return null;
        }
        ulong mask = BuildCatalog.Mask(cells);
        var v = Valves.Add(tile, rotation, mat, item.filter, mask);
        if (v == null) { Flash($"Не больше {FluidSim.MaxValves - 1} клапанов"); return null; }
        if (!Infinite) inventory[mat] -= cost;
        sim.BuildShape(tile.x * N, tile.y * N, N, mask, mat, !Infinite, cost, Valves.Flags(v));
        return v;
    }

    public static Vector2 SnapTurbine(Vector2 world) =>
        new Vector2(Mathf.Round(world.x / FluidSim.Cube) * FluidSim.Cube, Mathf.Round(world.y / FluidSim.Cube) * FluidSim.Cube);

    public static float TurbineCost(float radius)
    {
        var w = new WheelSystem.Wheel { radius = radius, hub = Mathf.Max(3f, radius * 0.12f) };
        return w.Area / (FluidSim.Cube * FluidSim.Cube);
    }

    public bool PlaceTurbine(Vector2 center, float radius, int mat)
    {
        if (sim.Wheels.Count >= WheelSystem.Max) { Flash($"Не больше {WheelSystem.Max} турбин"); return false; }
        float cost = TurbineCost(radius);
        if (!Infinite && inventory[mat] < cost)
        {
            Flash($"Не хватает материала «{MaterialDB.Names[mat]}»: нужно {Mathf.CeilToInt(cost)}, есть {Mathf.FloorToInt(inventory[mat])}");
            return false;
        }
        if (!Infinite) inventory[mat] -= cost;
        sim.Wheels.Add(center, radius, 6, mat);
        return true;
    }

    // ------------------------------------------------------------ drawing (from OnGUI)
    GUIStyle label, labelSmall, labelCenter, header, popup, catButton, itemButton;

    void Styles()
    {
        if (label != null) return;
        label = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
        labelSmall = new GUIStyle(GUI.skin.label) { fontSize = 11, richText = true, wordWrap = true };
        labelCenter = new GUIStyle(labelSmall) { alignment = TextAnchor.UpperCenter };
        header = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, richText = true };
        popup = new GUIStyle(GUI.skin.box) { fontSize = 12, richText = true, wordWrap = true, alignment = TextAnchor.UpperLeft, padding = new RectOffset(10, 10, 8, 8) };
        popup.normal.textColor = new Color(0.92f, 0.92f, 0.9f);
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
        float slot = PlayerTools.ButtonW + 4;
        float leftW = LeftSlots > 0 ? LeftSlots * slot + SlotGap : 0, rightW = RightSlots > 0 ? RightSlots * slot + SlotGap : 0;
        float barW = cats.Count * (CatW + 4) + 12 + leftW + rightW, avail = Screen.width - leftReserved - 8;
        float barX = leftReserved + Mathf.Max(0f, (avail - barW) * 0.5f);
        barRect = new Rect(barX, Screen.height - CatH - 20, barW, CatH + 12);
        catX0 = barX + 8 + leftW;
        LeftToolsRect = new Rect(barX + 8, barRect.y + 4, LeftSlots * slot - 4, CatH + 4);
        RightToolsRect = new Rect(catX0 + cats.Count * (CatW + 4) + SlotGap - 4, barRect.y + 4, RightSlots * slot - 4, CatH + 4);
        int n = OpenCategory >= 0 ? Mathf.Max(1, cats[OpenCategory].items.Count) : 1;
        float itemsW = Mathf.Max(300f, n * (ItemW + 4) + 16);
        itemsRect = new Rect(Mathf.Clamp(barRect.center.x - itemsW * 0.5f, leftReserved, Screen.width - itemsW - 8), barRect.y - ItemH - 34, itemsW, ItemH + 30);
        statusRect = new Rect(itemsRect.x, (OpenCategory >= 0 ? itemsRect.y : barRect.y) - 26, Mathf.Max(itemsRect.width, 520f), 22);
        int pm = BuildCatalog.Materials.Length;
        paletteRect = new Rect(Screen.width - PaletteW - 8, 8, PaletteW, 58 + pm * 44);
    }

    /// Ghost of the selected item over the world; call before the panels.
    public void DrawPreview(Vector2 camPos, float ppc, bool mouseOverUI)
    {
        if (!Active || (mouseOverUI && !frozenHover)) return;
        cursorGui = frozenHover
            ? new Vector2((hoverWorld.x - camPos.x) * ppc, Screen.height - (hoverWorld.y - camPos.y) * ppc)
            : Event.current.mousePosition;
        Rect CubeRect(int cx, int cy)
        {
            float s = FluidSim.Cube * ppc;
            float x = (cx * FluidSim.Cube - camPos.x) * ppc, y = (cy * FluidSim.Cube - camPos.y) * ppc;
            return new Rect(x, Screen.height - y - s, s, s);
        }
        Color mc = sim.MatTable[Material].color;
        var fill = new Color(Mathf.Lerp(mc.r, 1f, 0.35f), Mathf.Lerp(mc.g, 1f, 0.35f), Mathf.Lerp(mc.b, 1f, 0.35f), 0.6f);
        if (TileItem)
        {
            var cells = BuildCatalog.CellsFor(Selected, Rotation);
            bool known = OccupancyKnown(hoverTile);
            int cx0 = hoverTile.x * N, cy0 = hoverTile.y * N;
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                if (!cells[y * N + x]) continue;
                var r = CubeRect(cx0 + x, cy0 + y);
                bool taken = known && occ[y * N + x] != 0;
                Fill(r, taken ? new Color(1f, 0.3f, 0.25f, 0.28f) : fill);
                if (!taken && ppc * FluidSim.Cube >= 6f) Frame(r, new Color(1, 1, 1, 0.25f));
            }
            var a = CubeRect(cx0, cy0 + N - 1);
            var b = CubeRect(cx0 + N - 1, cy0);
            Frame(new Rect(a.x, a.y, b.xMax - a.x, b.yMax - a.y), new Color(1, 1, 1, 0.7f), Mathf.Max(1f, ppc * 0.25f));
            if (Selected.kind == BuildCatalog.Kind.Conveyor) ConveyorArrow(a, b, Selected, Rotation);
            if (Selected.kind == BuildCatalog.Kind.Valve)
            {
                var d = ValveSystem.DirOf(Rotation);
                var box = new Rect(a.x, a.y, b.xMax - a.x, b.yMax - a.y);
                Arrow(box.center, new Vector2(d.x, -d.y), box.width * 1.1f, Mathf.Max(2f, box.width * 0.07f));
            }

            int cost = EstimateCost(hoverTile, cells);
            bool enough = Infinite || inventory[Material] >= cost;
            string txt = cost == 0 ? "<color=#aaa>уже заполнено</color>"
                : $"{(enough ? "" : "<color=#ff7a6a>")}{cost} × {MaterialDB.Names[Material]}{(enough ? "" : "</color>")}";
            if (Selected.kind == BuildCatalog.Kind.Valve)
                txt = cost < Selected.CellCount ? "<color=#ff7a6a>нужно свободное место 4×2</color>" : txt + $"   пропускает {ValveSystem.DirName(Rotation)}";
            DrawCursorLabel(txt);
        }
        else if (Selected.kind == BuildCatalog.Kind.Drill)
        {
            Gfx.SetView(camPos, ppc);
            var ghost = new DrillSystem.Drill { tile = hoverTile, mat = Material };
            ghost.headY = ghost.ParkY;
            for (int side = -1; side <= 1; side += 2)   // the posts
            {
                int px = side < 0 ? hoverTile.x * N - 1 : hoverTile.x * N + N;
                for (int y = 0; y < N; y++) Fill(CubeRect(px, hoverTile.y * N + y), fill);
            }
            Fill(Gfx.CubeRect(hoverTile.x * N, hoverTile.y * N, N), new Color(1f, 0.85f, 0.3f, 0.15f));   // shaft
            bool clash = Drills.Overlaps(hoverTile);
            DrillSystem.DrawRig(ghost, clash ? new Color(1f, 0.3f, 0.25f) : mc, false, 0.55f);
            Frame(Gfx.WorldRect((hoverTile.x * N - N) * FluidSim.Cube, hoverTile.y * N * FluidSim.Cube, (hoverTile.x * N + 2 * N) * FluidSim.Cube, ghost.Apex.y + FluidSim.Cube),
                clash ? new Color(1f, 0.3f, 0.25f, 0.8f) : new Color(1, 1, 1, 0.5f), 1f);
            int cost = DrillSystem.Cost + DrillSystem.PostCubes;
            bool enough = Infinite || inventory[Material] >= cost;
            DrawCursorLabel(clash ? "<color=#ff7a6a>мешает другой бур</color>"
                : $"{(enough ? "" : "<color=#ff7a6a>")}{cost} × {MaterialDB.Names[Material]}{(enough ? "" : "</color>")}   бурит вниз от этого блока");
        }
        else
        {
            var c = SnapTurbine(hoverWorld);
            float hub = Mathf.Max(3f, TurbineRadius * 0.12f), dot = Mathf.Max(2f, ppc * 1.4f);
            void Dot(Vector2 w)
            {
                float x = (w.x - camPos.x) * ppc, y = Screen.height - (w.y - camPos.y) * ppc;
                Fill(new Rect(x - dot * 0.5f, y - dot * 0.5f, dot, dot), fill);
            }
            for (int k = 0; k < 6; k++)
            {
                var d = new Vector2(Mathf.Cos(k * Mathf.PI / 3f), Mathf.Sin(k * Mathf.PI / 3f));
                for (float r = hub; r <= TurbineRadius; r += 1.2f) Dot(c + d * r);
            }
            for (float t = 0; t < Mathf.PI * 2f; t += 0.5f / Mathf.Max(hub, 1f)) Dot(c + new Vector2(Mathf.Cos(t), Mathf.Sin(t)) * hub);
            float cost = TurbineCost(TurbineRadius);
            bool enough = Infinite || inventory[Material] >= cost;
            DrawCursorLabel($"{(enough ? "" : "<color=#ff7a6a>")}{Mathf.CeilToInt(cost)} × {MaterialDB.Names[Material]}{(enough ? "" : "</color>")}   радиус {TurbineRadius:0}");
        }
    }

    static void Arrow(Vector2 c, Vector2 d, float len, float w)
    {
        var col = new Color(1f, 0.8f, 0.3f, 0.95f);
        var tip = c + d * len * 0.5f;
        var n = new Vector2(-d.y, d.x);
        Gfx.Line(c - d * len * 0.5f, tip, w, col);
        Gfx.Line(tip, tip - d * len * 0.25f + n * len * 0.18f, w, col);
        Gfx.Line(tip, tip - d * len * 0.25f - n * len * 0.18f, w, col);
    }

    /// Arrow over a conveyor ghost showing where the belt carries things (a, b: top-left and bottom-right cubes).
    void ConveyorArrow(Rect a, Rect b, BuildCatalog.Item it, int rot)
    {
        var r = new Rect(a.x, a.y, b.xMax - a.x, b.yMax - a.y);
        bool left = BuildCatalog.ConveyorLeft(it, rot);
        Vector2 d, c;
        if (!it.diagonal) { d = new Vector2(left ? -1f : 1f, 0f); c = r.center; }
        else
        {
            bool risesRight = (rot & 3) < 2;
            d = new Vector2(left ? -1f : 1f, (left == risesRight) ? 1f : -1f).normalized;   // GUI y down
            c = r.center + new Vector2(risesRight ? -0.2f : 0.2f, -0.2f) * r.width;
        }
        float len = Mathf.Max(14f, r.width * 0.6f), w = Mathf.Max(2f, r.width * 0.06f);
        var tip = c + d * len * 0.5f;
        var col = new Color(1f, 0.8f, 0.3f, 0.95f);
        var n = new Vector2(-d.y, d.x);
        Gfx.Line(c - d * len * 0.5f, tip, w, col);
        Gfx.Line(tip, tip - d * len * 0.3f + n * len * 0.2f, w, col);
        Gfx.Line(tip, tip - d * len * 0.3f - n * len * 0.2f, w, col);
    }

    void DrawCursorLabel(string txt)
    {
        Styles();
        var m = cursorGui;
        var r = new Rect(m.x + 18, m.y + 14, 240, 22);
        Fill(new Rect(r.x - 4, r.y, label.CalcSize(new GUIContent(StripTags(txt))).x + 10, 20), new Color(0, 0, 0, 0.55f));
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
        string hoverText = null;
        Rect hoverAnchor = default;

        // ---- category bar (player tools sit at its ends)
        GUI.Box(barRect, GUIContent.none);
        if (LeftSlots > 0) Fill(new Rect(catX0 - SlotGap * 0.5f - 3, barRect.y + 8, 1, CatH - 4), new Color(1, 1, 1, 0.25f));
        if (RightSlots > 0) Fill(new Rect(RightToolsRect.x - SlotGap * 0.5f - 1, barRect.y + 8, 1, CatH - 4), new Color(1, 1, 1, 0.25f));
        for (int i = 0; i < cats.Count; i++)
        {
            var r = new Rect(catX0 + i * (CatW + 4), barRect.y + 6, CatW, CatH);
            var prev = GUI.backgroundColor;
            bool open = OpenCategory == i, empty = cats[i].items.Count == 0;
            GUI.backgroundColor = open ? new Color(1f, 0.8f, 0.35f) : empty ? new Color(0.6f, 0.6f, 0.6f) : Color.white;
            if (GUI.Button(r, empty ? $"<color=#999>{cats[i].name}</color>" : cats[i].name, catButton)) OpenCategory = open ? -1 : i;
            GUI.backgroundColor = prev;
            if (open) Frame(r, Gold, 2f);
            if (r.Contains(mouse)) { hoverText = $"<b>{cats[i].name}</b>\n{cats[i].hint}{(empty ? "\n<color=#aaa>Пока пусто</color>" : "")}"; hoverAnchor = r; }
        }

        // ---- items of the open category
        if (OpenCategory >= 0)
        {
            var cat = cats[OpenCategory];
            GUI.Box(itemsRect, GUIContent.none);
            GUI.Label(new Rect(itemsRect.x + 8, itemsRect.y + 4, itemsRect.width - 16, 20), $"<b>{cat.name}</b>  <color=#aaa>{cat.hint}</color>", label);
            if (cat.items.Count == 0)
                GUI.Label(new Rect(itemsRect.x + 8, itemsRect.y + 34, itemsRect.width - 16, 40), "<color=#aaa>Здесь пока ничего нет — раздел появится позже.</color>", label);
            for (int i = 0; i < cat.items.Count; i++)
            {
                var it = cat.items[i];
                var r = new Rect(itemsRect.x + 8 + i * (ItemW + 4), itemsRect.y + 26, ItemW, ItemH);
                var prev = GUI.backgroundColor;
                bool sel = Selected == it;
                GUI.backgroundColor = sel ? new Color(1f, 0.8f, 0.35f) : Color.white;
                if (GUI.Button(r, GUIContent.none, itemButton)) { if (sel) Deselect(); else Select(it); }
                GUI.backgroundColor = prev;
                if (sel) Frame(r, Gold, 2f);
                var icon = it.kind == BuildCatalog.Kind.Shape && sel ? null : it.icon;
                var ir = new Rect(r.center.x - 20, r.y + 6, 40, 40);
                if (icon != null) GUI.DrawTexture(ir, icon);
                else GUI.DrawTexture(ir, RotatedIcon(it));    // the selected shape shows its current rotation
                GUI.Label(new Rect(r.x + 2, r.y + 48, r.width - 4, 34), it.name, labelCenter);
                if (r.Contains(mouse))
                {
                    string cost = it.kind == BuildCatalog.Kind.Valve ? $"{it.CellCount} куб."
                        : it.kind == BuildCatalog.Kind.Shape || it.kind == BuildCatalog.Kind.Conveyor ? $"{it.CellCount} куб. (меньше, если часть уже занята)"
                        : it.kind == BuildCatalog.Kind.Drill ? $"{DrillSystem.Cost + DrillSystem.PostCubes} куб."
                        : $"{Mathf.CeilToInt(TurbineCost(TurbineRadius))} куб. при радиусе {TurbineRadius:0}";
                    string keys = it.kind == BuildCatalog.Kind.Shape || it.kind == BuildCatalog.Kind.Valve ? "R / Shift+R — поворот" : it.kind == BuildCatalog.Kind.Conveyor ? "R — направление" : it.kind == BuildCatalog.Kind.Turbine ? "[ ] — размер" : "ЛКМ — поставить";
                    hoverText = $"<b>{it.name}</b>\n{it.hint}\nСтоимость: {cost}\n<color=#aaa>{keys}</color>";
                    hoverAnchor = r;
                }
            }
        }

        // ---- status line of the selected item
        if (Active)
        {
            string s = Selected.kind == BuildCatalog.Kind.Shape
                ? $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]} · поворот {Rotation * 90}°   <color=#aaa>R / Shift+R — вращать, ЛКМ — ставить (можно вести), Esc — отмена</color>"
                : Selected.kind == BuildCatalog.Kind.Conveyor
                ? $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]} · {ConveyorText(Selected, Rotation)}   <color=#aaa>R — направление, ЛКМ — ставить (можно вести), Esc — отмена</color>"
                : Selected.kind == BuildCatalog.Kind.Valve
                ? $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]} · пропускает {ValveSystem.DirName(Rotation)}   <color=#aaa>R / Shift+R — повернуть, ЛКМ — поставить, Esc — отмена</color>"
                : Selected.kind == BuildCatalog.Kind.Drill
                ? $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]}   <color=#aaa>ЛКМ — поставить над местом бурения, Esc — отмена</color>"
                : $"<b>{Selected.name}</b> · {MaterialDB.Names[Material]} · радиус {TurbineRadius:0}   <color=#aaa>[ ] — размер, ЛКМ — поставить, Esc — отмена</color>";
            float w = label.CalcSize(new GUIContent(StripTags(s))).x + 16;
            statusRect.width = w;
            Fill(statusRect, new Color(0, 0, 0, 0.6f));
            GUI.Label(new Rect(statusRect.x + 8, statusRect.y + 2, w, 20), s, label);
        }
        if (flash != null && Time.unscaledTime < flashUntil)
        {
            var fr = new Rect(barRect.center.x - 260, statusRect.y - 30, 520, 24);
            Fill(fr, new Color(0.35f, 0.05f, 0.03f, 0.85f));
            GUI.Label(new Rect(fr.x + 10, fr.y + 3, fr.width - 20, 20), flash, label);
        }

        // ---- material palette
        GUI.Box(paletteRect, GUIContent.none);
        GUI.Label(new Rect(paletteRect.x + 8, paletteRect.y + 4, PaletteW - 16, 20), "Материалы", header);
        Infinite = GUI.Toggle(new Rect(paletteRect.x + 8, paletteRect.y + 28, PaletteW - 16, 20), Infinite, " Бесконечные");
        var mats = BuildCatalog.Materials;
        for (int i = 0; i < mats.Length; i++)
        {
            int m = mats[i];
            var r = new Rect(paletteRect.x + 6, paletteRect.y + 52 + i * 44, PaletteW - 12, 40);
            var prev = GUI.backgroundColor;
            GUI.backgroundColor = Material == m ? new Color(1f, 0.8f, 0.35f) : Color.white;
            if (GUI.Button(r, GUIContent.none)) Material = m;
            GUI.backgroundColor = prev;
            if (Material == m) Frame(r, Gold, 2f);
            Color c = sim.MatTable[m].color;
            var sw = new Rect(r.x + 6, r.y + 7, 26, 26);
            Fill(sw, new Color(c.r, c.g, c.b, 1f));
            Frame(sw, new Color(0, 0, 0, 0.5f));
            GUI.Label(new Rect(r.x + 40, r.y + 3, r.width - 44, 20), $"{MaterialDB.Names[m]}  <color=#888>{(i < 9 ? (i + 1).ToString() : "0")}</color>", label);
            float have = inventory[m];
            string stock = Infinite ? (have >= 1f ? $"∞  <color=#aaa>(есть {Mathf.FloorToInt(have)})</color>" : "∞")
                : have >= 1f ? Mathf.FloorToInt(have).ToString() : "<color=#ff7a6a>0</color>";
            GUI.Label(new Rect(r.x + 40, r.y + 19, r.width - 44, 20), stock, labelSmall);
            if (r.Contains(mouse) || ForceHoverMaterial == m) { hoverText = MaterialInfo(m); hoverAnchor = r; }
        }

        // ---- popup (drawn last, on top)
        if (hoverText != null) DrawPopup(hoverText, hoverAnchor);
    }

    static string ConveyorText(BuildCatalog.Item it, int rot)
    {
        bool left = BuildCatalog.ConveyorLeft(it, rot);
        if (!it.diagonal) return left ? "везёт влево" : "везёт вправо";
        bool up = (rot & 3) == 0 || (rot & 3) == 2;
        return (up ? "поднимает " : "спускает ") + (left ? "влево" : "вправо");
    }

    readonly System.Collections.Generic.Dictionary<BuildCatalog.Item, Texture2D[]> rotatedIcons = new System.Collections.Generic.Dictionary<BuildCatalog.Item, Texture2D[]>();

    Texture2D RotatedIcon(BuildCatalog.Item it)
    {
        if (!rotatedIcons.TryGetValue(it, out var arr)) rotatedIcons[it] = arr = new Texture2D[4];
        return arr[Rotation] ??= Rotation == 0 ? it.icon : BuildCatalog.ShapeIcon(BuildCatalog.Rotate(it.cells, Rotation));
    }

    void DrawPopup(string text, Rect anchor)
    {
        const float w = 270f;
        float h = popup.CalcHeight(new GUIContent(text), w);
        Rect r;
        if (paletteRect.Contains(anchor.center)) r = new Rect(anchor.x - w - 8, anchor.y, w, h);   // to the left of the palette
        else r = new Rect(Mathf.Clamp(anchor.center.x - w * 0.5f, 4, Screen.width - w - 4), anchor.y - h - 6, w, h);
        r.y = Mathf.Clamp(r.y, 4, Screen.height - h - 4);
        Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.94f));
        Frame(r, new Color(1f, 0.8f, 0.35f, 0.6f));
        GUI.Label(r, text, popup);
    }

    // ------------------------------------------------------------ material details
    static readonly System.Collections.Generic.Dictionary<int, string> Blurb = new System.Collections.Generic.Dictionary<int, string>
    {
        { Mat.Wood, "Лёгкий и дешёвый, почти не проводит тепло — хороший теплоизолятор." },
        { Mat.Stone, "Основной строительный материал. Держит жар, медленно прогревается." },
        { Mat.Basalt, "Застывшая лава. Прочнее камня к жару, но при сильном нагреве снова плавится." },
        { Mat.Metal, "Железо: проводит тепло втрое хуже меди, но держит высокую температуру." },
        { Mat.Copper, "Лучший проводник тепла: для теплообменников и котлов." },
        { Mat.Tin, "Легкоплавкий металл: годится как предохранитель, но не для горячих мест." },
        { Mat.Bronze, "Сплав меди и олова: прочный, проводит тепло средне." },
    };

    static string Conductivity(float k) =>
        k < 1f ? "теплоизолятор" : k < 5f ? "низкая" : k < 25f ? "средняя" : k < 60f ? "высокая" : "очень высокая";

    public string MaterialInfo(int m)
    {
        var p = sim.MatTable[m];
        var sb = new StringBuilder();
        sb.Append("<b><size=14>").Append(MaterialDB.Names[m]).Append("</size></b>\n");
        if (Blurb.TryGetValue(m, out var b)) sb.Append("<color=#bbb>").Append(b).Append("</color>\n");
        bool solid = (p.flags & MaterialDB.Solid) != 0;
        if (solid)
        {
            sb.Append("Плавится: ").Append(p.hotT < 1e8f ? $"<b>{p.hotT:0}°C</b> → {MaterialDB.Names[p.hotTo]}" : "<b>не плавится</b>").Append('\n');
        }
        else
        {
            sb.Append($"Плотность: <b>{p.mass:0.##}</b> (вода = 1)\n");
            if (p.hotT < 1e8f) sb.Append($"Кипит/плавится выше: <b>{p.hotT:0}°C</b> → {MaterialDB.Names[p.hotTo]}\n");
            if (p.coldT > -1e8f) sb.Append($"Застывает ниже: <b>{p.coldT:0}°C</b> → {MaterialDB.Names[p.coldTo]}\n");
            sb.Append($"Вязкость: <b>{p.viscosity:0.#}</b>\n");
        }
        sb.Append($"Теплопроводность: <b>{p.conductivity:0.#}</b> ({Conductivity(p.conductivity)})\n");
        sb.Append($"Теплоёмкость: <b>{p.heatCap:0.#}</b>\n");
        if (Mathf.Abs(p.spawnTemp - 20f) > 1f) sb.Append($"Температура при появлении: <b>{p.spawnTemp:0}°C</b>\n");
        if (solid && p.yield > 1f) sb.Append($"Добыча: природный куб даёт <b>{p.yield:0}</b>\n");
        float have = inventory[m];
        sb.Append(Infinite ? $"На складе: <b>∞</b> (собрано {Mathf.FloorToInt(have)})" : $"На складе: <b>{Mathf.FloorToInt(have)}</b>");
        return sb.ToString();
    }
}
