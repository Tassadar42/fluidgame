using System;
using UnityEngine;

/// Building sensors, logic and signal wires (SignalSystem has the rules).
public partial class BuildUI
{
    public SignalSystem Signals;
    Vector2Int? linkFrom, linkBack;     // the device a signal wire starts at, and where the one before it did (see wireBack)

    bool DeviceItem => Selected != null && Selected.kind == BuildCatalog.Kind.Device;
    bool LinkItem => Selected != null && Selected.kind == BuildCatalog.Kind.Signal;
    /// The section is open or something of it is on the cursor: signal wires are shown over everything.
    public bool Signalling => DeviceItem || LinkItem || (OpenCategory >= 0 && OpenCategory != PrintsCategory && BuildCatalog.Categories[OpenCategory].items.Exists(i => i.kind == BuildCatalog.Kind.Signal));

    /// The panel of a device: a wire from here.
    public void WireFromDevice(SignalSystem.Device d)
    {
        Select(BuildCatalog.Find(BuildCatalog.Kind.Signal));
        if (LinkItem) linkFrom = d.pos;
    }

    string DeviceBlocked(Vector2Int pos)
    {
        var r = new RectInt(pos, new Vector2Int(SignalSystem.Side, SignalSystem.Side));
        if (pos.x < 1 || pos.y < 1 || r.xMax >= FluidSim.CubesW || r.yMax >= FluidSim.CubesH) return "край мира";
        if (Signals.Overlaps(r)) return "здесь уже стоит прибор";
        if (Lamps.Overlaps(r)) return "здесь висит лампа";
        if (Signals.List.Count >= SignalSystem.Most) return $"не больше {SignalSystem.Most} приборов";
        if (Sites.Overlaps(r) || Sites.List.Exists(s => s.behind && s.order == OrderKind.Device && s.cubes.Overlaps(r))) return "здесь уже идёт стройка";
        if (Machines.Overlaps(r) || Drills.Overlaps(r)) return "мешает механизм, поставьте рядом";
        if (!view.Covers(r.yMin, r.yMax - 1)) return null;
        foreach (var q in r.allPositionsWithin)
            if (!Buildable(view.MatAt(q)) && (view.FlagsAt(q) & BuildCatalog.FlagBuilt) == 0) return "мешает порода";
        return null;
    }

    public bool PlaceDevice(Vector2Int pos, DeviceKind kind, SignalSystem.Setup set = null, Action<SignalSystem.Device> ready = null)
    {
        if (OnForeign(new RectInt(pos, new Vector2Int(SignalSystem.Side, SignalSystem.Side)))) return false;
        var it = BuildCatalog.DeviceItem(kind);
        string why = paid != null ? null : DeviceBlocked(pos);
        if (why != null) { Flash($"{it.name}: {why}"); return false; }
        set = set?.Copy() ?? SignalSystem.Setup.Of(kind);
        var o = it.options[0];
        var site = new Site { name = it.name, cubes = new RectInt(pos, new Vector2Int(SignalSystem.Side, SignalSystem.Side)), cell = (x, y) => true, behind = true };
        site.spill = site.Center;
        site.order = OrderKind.Device;
        site.write = w => { w.Write(pos); w.Write((byte)kind); SignalSystem.WriteSetup(w, set); };
        bool free = Free;
        SignalSystem.Device made = null;
        site.finish = () =>
        {
            if ((made = Signals.Add(pos, kind, set)) == null) { Sites.Return(site); return; }
            ready?.Invoke(made);
        };
        site.revert = () =>
        {
            if (made == null || !Signals.List.Contains(made)) return;
            int copper = Signals.Remove(made);
            GiveBack(site.Center, o, true, free);
            GiveBack(site.Center, Mat.CopperIngot, copper, true, free);
        };
        Order(site, o, o.count);
        return true;
    }

    static Vector2 DeviceMid(Vector2Int pos) => ((Vector2)pos + Vector2.one * (SignalSystem.Side * 0.5f)) * FluidSim.Cube;
    SignalSystem.Device DeviceOn(Vector2Int pos) => Signals.List.Find(d => d.pos == pos);
    bool DevicePlanned(Vector2Int pos) => Sites.List.Exists(s => s.order == OrderKind.Device && s.behind && s.cubes.position == pos);
    bool TargetPlanned(Vector2 to) => Sites.List.Exists(s => s.order != OrderKind.Wire && s.order != OrderKind.Link
        && (s.IsWheel ? Vector2.Distance(s.wheelCenter, to) < s.wheelRadius : ((RectInt)s.cubes).Contains(CubeAt(to))));

    string LinkBlocked(Vector2Int from, Vector2 to)
    {
        float n = SignalSystem.Length(DeviceMid(from), to);
        if (n > SignalSystem.WireReach) return $"слишком далеко: {n:0} куб. из {SignalSystem.WireReach}, поставьте посередине «Логику»";
        var d = DeviceOn(from);
        if (d == null) return null;
        if (!d.Gives) return $"{SignalSystem.NameOf(d)}: сигнала не даёт";
        var o = Signals.ThingAt(to);
        if (o == null) return null;
        if (o == d) return "это тот же прибор";
        return Signals.Between(d, o) != null ? "такой провод уже есть" : null;
    }

    /// `to`: a point on what is told.
    public bool PlaceLink(Vector2Int from, Vector2 to, int port = -1, bool? off = null)
    {
        if (OnForeign(Between(from, CubeAt(to)))) return false;
        string why = paid != null ? null : LinkBlocked(from, to);
        if (why != null) { Flash("Сигнальный провод: " + why); return false; }
        Vector2 a = DeviceMid(from), mid = PowerSystem.At(a, to, 0.5f);
        int price = SignalSystem.WirePrice(a, to);
        var site = new Site { name = "Сигнальный провод", cubes = new RectInt(BlockAt(mid, 2, 2), new Vector2Int(2, 2)), cell = (x, y) => true, behind = true, spill = mid };
        site.sketch = c => { for (int i = 0; i < 12; i++) Gfx.WorldLine(PowerSystem.At(a, to, i / 12f), PowerSystem.At(a, to, (i + 1) / 12f), 0.4f, new Color(c.r, c.g, c.b, 0.8f)); };
        site.order = OrderKind.Link;
        site.write = w => { w.Write(from); w.Write(to); w.Write((sbyte)port); w.Write((sbyte)(off == null ? -1 : off.Value ? 1 : 0)); };
        site.ready = () => DeviceOn(from) != null && Signals.ThingAt(to) != null;
        site.alive = () => (DeviceOn(from) != null || DevicePlanned(from)) && (Signals.ThingAt(to) != null || TargetPlanned(to));
        bool free = Free;
        SignalSystem.Link made = null;
        site.finish = () => { made = Signals.Connect(DeviceOn(from), to, port, off); if (made == null) Sites.Return(site); };
        site.revert = () =>
        {
            if (made == null || !Signals.Links.Contains(made)) return;
            Signals.Disconnect(made);
            GiveBack(mid, Mat.CopperIngot, price, true, free);
        };
        Order(site, BuildCatalog.OptionOf(BuildCatalog.Kind.Signal, Mat.Copper), price);
        return true;
    }

    /// A device under the cursor, built or ordered, that can give a signal.
    Vector2Int? SourceAt(Vector2 world)
    {
        var d = Signals.At(world);
        if (d != null) return d.Gives ? d.pos : (Vector2Int?)null;
        var q = CubeAt(world);
        return Sites.List.Find(s => s.order == OrderKind.Device && s.behind && s.cubes.Contains(q))?.cubes.position;
    }

    void PlaceLinking(Vector2 world)
    {
        if (linkFrom == null)
        {
            linkFrom = SourceAt(world);
            linkBack = null;
            if (linkFrom == null) Flash("Сигнальный провод начинается от датчика, рычага или логики");
            return;
        }
        var from = linkFrom.Value;
        var o = Signals.ThingAt(world);
        if (new RectInt(from, Vector2Int.one * SignalSystem.Side).Contains(CubeAt(world))) { linkFrom = null; return; }
        if (o == null && !TargetPlanned(world)) { Flash("Второй конец — на то, чем управлять: бур, насос, вентиль, клапан, заслонку, механизм, лампу, турбину или прибор со входом"); return; }
        if (!PlaceLink(from, o == null ? world : SignalSystem.Fix(o, world))) return;
        linkBack = o is SignalSystem.Device l && l.Gives ? linkFrom : null;
        linkFrom = o is SignalSystem.Device d && d.Gives ? d.pos : (Vector2Int?)null;       // on from another device, else it has arrived
    }

    void DrawDeviceGhost(Color border)
    {
        var pos = HoverPos;
        string why = DeviceBlocked(pos);
        var kind = Selected.device;
        SignalSystem.DrawAt(pos, kind, false, 0.75f);
        Frame(Gfx.CubeRect(pos.x, pos.y, SignalSystem.Side), why != null ? BadCol : border, 1f);
        DrawCursorLabel(why != null ? $"<color=#ff7a6a>{why}</color>" : CostText(Option.count));
    }

    void DrawLinkGhost()
    {
        var src = SourceAt(hoverWorld);
        if (linkFrom == null)
        {
            if (src != null) Frame(Gfx.CubeRect(src.Value.x, src.Value.y, SignalSystem.Side), SignalSystem.OnCol, 2f);
            DrawCursorLabel(src != null ? "отсюда" : "<color=#aaa>кликните по датчику, рычагу или логике</color>");
            return;
        }
        var o = Signals.ThingAt(hoverWorld);
        Vector2 a = DeviceMid(linkFrom.Value), to = o == null ? hoverWorld : SignalSystem.Fix(o, hoverWorld);
        string why = LinkBlocked(linkFrom.Value, to);
        var col = why != null ? BadCol : new Color(0.36f, 1f, 0.45f, 0.85f);
        for (int i = 0; i < 16; i++) Gfx.WorldLine(PowerSystem.At(a, to, i / 16f), PowerSystem.At(a, to, (i + 1) / 16f), 0.45f, col);
        string what = o == null ? "<color=#aaa>ведите к тому, чем управлять</color>" : o is SignalSystem.Device ? SignalSystem.NameOf(o) : $"{SignalSystem.NameOf(o)}: сигнал {SignalSystem.Verb(o, SignalSystem.Stops(o))}";
        DrawCursorLabel(why != null ? $"<color=#ff7a6a>{why}</color>" : $"{what}   {CostText(SignalSystem.WirePrice(a, to))}");
    }
}
