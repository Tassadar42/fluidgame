using System;
using System.Collections.Generic;
using UnityEngine;

/// The repair tool (B), an upgrade: everything that has lost cubes (Body) is framed with what it takes to mend it, its price
/// times the share that is gone, from the storages. A click puts the lost cubes back; with the button held, one after
/// another. What burns or melts still goes on doing so, only with more of it left.
public partial class PlayerTools
{
    public bool CanRepair => Free() || Ups.Owned("repair");

    public class Damaged
    {
        public string name;
        public Body body;
        public Rect rect;               // world units
        public int item, need, also, alsoNeed;
        public Action mend;
    }

    readonly List<Damaged> damaged = new List<Damaged>();
    readonly HashSet<Body> mended = new HashSet<Body>();       // since the button went down
    public int Repairs;                 // autotest

    /// What there is to mend now.
    public List<Damaged> FindDamaged()
    {
        damaged.Clear();
        void Add(string name, Body b, Rect rect, BuildCatalog.Option price, int count, Action mend)
        {
            int Part(int n) => Mathf.CeilToInt(n * b.Loss - 1e-4f);
            damaged.Add(new Damaged { name = name, body = b, rect = rect, item = price.item, need = Part(count), also = Machines.SetOf(price.also) /* storages keep no liquids: patched with rubble */, alsoNeed = Part(price.alsoCount), mend = mend });
        }
        foreach (var m in Machines.List) if (m.body.lost > 0 && m.site == null) Add(MachineSystem.NameOf(m.kind), m.body, m.WorldRect, m.Price, m.Price.count, () => Machines.Mend(m));
        foreach (var d in drills.List) if (d.body.lost > 0 && d.site == null) Add(d.Name, d.body, DrillSystem.BodyRect(d), d.Price, d.Price.count, () => drills.Mend(d, counts => Machines.Spill(d.Apex, counts)));
        foreach (var v in Valves.List)
            if (v.body.lost > 0 && v.site == null)
            {
                var r = ValveSystem.Bounds(v);
                Add("Клапан", v.body, new Rect(r.x * Cube, r.y * Cube, r.width * Cube, r.height * Cube), BuildCatalog.OptionOf(BuildCatalog.Kind.Valve, v.mat), BuildUI.ValvePrice,
                    () => Valves.Mend(v, counts => Machines.Spill(v.Center + Vector2.up * N * Cube, counts)));
            }
        return damaged;
    }

    int Missing(int item, int need) => need <= 0 || Free() ? 0 : Mathf.Max(0, need - Machines.ReadyInStorages(item));
    bool Payable(Damaged d) => Missing(d.item, d.need) == 0 && Missing(d.also, d.alsoNeed) == 0;

    static string CostOf(Damaged d) => $"{d.need} × {MaterialDB.Names[d.item]}" + (d.alsoNeed > 0 ? $" + {d.alsoNeed} × {MaterialDB.Names[d.also]}" : "");

    string Lacks(Damaged d)
    {
        int a = Missing(d.item, d.need), b = Missing(d.also, d.alsoNeed);
        return "На складах не хватает: " + (a > 0 ? $"{a} × {MaterialDB.Names[d.item]}" : "") + (a > 0 && b > 0 ? " и " : "") + (b > 0 ? $"{b} × {MaterialDB.Names[d.also]}" : "");
    }

    void Repair(Vector2 world, bool down)
    {
        if (down) mended.Clear();
        var d = FindDamaged().Find(x => x.rect.Contains(world));
        if (d == null) { if (down) Flash("Здесь чинить нечего"); return; }
        if (mended.Contains(d.body)) return;
        if (!Payable(d)) { if (down) Flash(Lacks(d)); return; }
        if (!Free()) { Machines.TakeFromStorages(d.item, d.need); Machines.TakeFromStorages(d.also, d.alsoNeed); }
        mended.Add(d.body);
        Repairs++;
        swing = 1f;
        d.mend();
        audio.Play(GameAudio.Sfx.Place, 0.8f, 0.1f);
    }

    /// Frames of the damaged and what each needs. After Gfx.SetView.
    void DrawDamaged()
    {
        Damaged under = null;
        foreach (var d in FindDamaged())
        {
            bool can = Payable(d), over = !overUI && d.rect.Contains(mouseWorld);
            if (over) under = d;
            var c = can ? new Color(0.45f, 1f, 0.5f) : new Color(1f, 0.45f, 0.35f);
            var r = Gfx.WorldRect(d.rect.xMin, d.rect.yMin, d.rect.xMax, d.rect.yMax);
            if (r.xMax < 0 || r.yMax < 0 || r.x > Screen.width || r.y > Screen.height) continue;
            Gfx.Fill(r, new Color(c.r, c.g, c.b, over ? 0.28f : 0.14f));
            Gfx.Frame(r, new Color(c.r, c.g, c.b, 0.95f), over ? 3f : 2f);
            // what it takes, over the frame: icons with numbers
            float s = 20f * Ui.Scale, w = (d.alsoNeed > 0 ? 2 : 1) * s * 2.3f;
            var at = new Rect(r.center.x - w * 0.5f, r.y - s - 6f, w, s + 2f);
            Gfx.Fill(at, new Color(0.06f, 0.06f, 0.08f, 0.88f));
            Need(new Rect(at.x + 2f, at.y + 1f, s, s), d.item, d.need, c);
            if (d.alsoNeed > 0) Need(new Rect(at.x + 2f + s * 2.3f, at.y + 1f, s, s), d.also, d.alsoNeed, c);
        }
        if (overUI) return;
        if (under == null) { if (damaged.Count == 0) Hint("Все механизмы целы", false); return; }
        string state = under.body.burning > 0 ? "\n<color=#ff9050>Горит: потушите, иначе сгорит и новое</color>" : under.body.InDanger ? "\n<color=#ff9050>Раскалён: уберите жар, иначе расплавится и новое</color>" : "";
        Hint($"<b>{under.name}</b>: потеряно {under.body.Loss * 100f:0} %, выдержит {Body.Spare * 100f:0} %\nРемонт: {CostOf(under)}\n" + (Payable(under) ? "Клик — починить" : Lacks(under)) + state, !Payable(under));
    }

    GUIStyle needStyle;

    void Need(Rect icon, int item, int n, Color c)
    {
        needStyle ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
        needStyle.fontSize = Mathf.RoundToInt(icon.height * 0.65f);
        needStyle.normal.textColor = c;
        GUI.DrawTexture(icon, ToolIcons.Item(item));
        GUI.Label(new Rect(icon.xMax + 3f, icon.y - 2f, icon.width * 1.4f, icon.height + 4f), n.ToString(), needStyle);
    }
}
