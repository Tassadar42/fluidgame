using System.Collections.Generic;
using UnityEngine;

/// One cube a building has changed: what stood there (mat0 = 0: nothing built) and what it was made into (mat = 0: it
/// was only taken away, for a line that crosses there or for a machine).
public struct CubeEdit
{
    public Vector2Int q;
    public int mat0, flags0, mat, flags;

    public static CubeEdit Of(Vector2Int q, uint mat0, uint flags0, int mat, int flags) => new CubeEdit
    {
        q = q, mat = mat, flags = flags,
        mat0 = MaterialDB.IsPowder((int)mat0) ? 0 : (int)mat0, flags0 = (int)flags0,
    };
}

/// Ctrl+Z: takes back the last thing the player had built, be it a click, a whole stroke or a blueprint. Only the last one is kept.
/// - Sites not paid for yet are called off. What stands already is taken down; its price goes to the storages, any that
///   have room, else onto the ground. What was built for nothing gives nothing back.
/// - What it had replaced is put back as an ordinary order: its price was given back back then, so it is paid again.
/// - Cubes that are not as they were built any more (taken down, burnt, built over) are left alone.
public partial class BuildUI
{
    class Deed
    {
        public bool free, undone;
        public int gen;                 // Sites.Generation: another world has nothing to undo
        public int reads;               // orders that still wait for a look at the world
        public readonly List<Site> sites = new List<Site>();
    }

    /// Tests: orders given in `what` are one deed of the player.
    public void AsPlayer(System.Action what) { doing = act = new Deed { free = Free, gen = Sites.Generation }; what(); doing = null; }

    Deed doing;         // what orders given right now belong to (null: not the player's)
    Deed act;           // the click or stroke under way or the last one, also if nothing has come of it
    Deed last;          // the last one that ordered something
    bool undoing;

    static Deed Reads(Deed d) { if (d != null) d.reads++; return d; }
    /// False: undone before it got to order anything.
    static bool HasRead(Deed d) { if (d != null) d.reads--; return d == null || !d.undone; }

    void Note(Deed d, Site s)
    {
        if (d == null) return;
        d.sites.Add(s);
        last = d;
    }

    /// The price of something taken down; undoing looks for room in all storages and gives nothing for what was free.
    void GiveBack(Vector2 pos, BuildCatalog.Option o, bool undo, bool free) { GiveBack(pos, o.item, o.count, undo, free); GiveBack(pos, o.also, o.alsoCount, undo, free); }

    void GiveBack(Vector2 pos, int item, int n, bool undo, bool free)
    {
        if (!undo || !free) Machines.Refund(pos, item, n, undo);
    }

    public bool Undo()
    {
        if (stroke && Selected != null && Selected.line) { stroke = false; return true; }      // still being drawn
        stroke = false;
        var d = act != null && act.reads > 0 && !act.undone ? act : last;
        if (d == null || d.gen != Sites.Generation) { Flash("Отменять нечего: помню только последнюю постройку"); return false; }
        foreach (var s in d.sites)
        {
            string why = s.done ? s.stuck?.Invoke() : null;
            if (why != null) { Flash(why); return false; }
        }
        d.undone = true;
        if (d == last) last = null;
        var edits = new Dictionary<Vector2Int, CubeEdit>();
        bool free = Free;
        Free = d.free;
        undoing = true;
        foreach (var s in d.sites)
        {
            if (!s.done) { Sites.Cancel(s, true); continue; }
            s.revert?.Invoke();
            if (s.edits == null) continue;
            foreach (var e in s.edits)
            {
                var sum = e;
                if (edits.TryGetValue(e.q, out var had)) { sum.mat0 = had.mat0; sum.flags0 = had.flags0; }
                edits[e.q] = sum;
            }
        }
        undoing = false;
        Free = free;
        if (edits.Count > 0) PutBack(edits, d.free);
        return true;
    }

    void PutBack(Dictionary<Vector2Int, CubeEdit> edits, bool free)
    {
        int low = int.MaxValue, high = 0, gen = Sites.Generation;
        foreach (var q in edits.Keys) { low = Mathf.Min(low, q.y); high = Mathf.Max(high, q.y); }
        var v = new CubeView(sim);
        v.Read(low, high, ok =>
        {
            if (!ok || gen != Sites.Generation) return;
            // like a blueprint: a site for every 8 x 8 square of one material and kind
            var pieces = new Dictionary<(int, int, int, BuildCatalog.Item), List<Step>>();
            foreach (var e in edits.Values)
            {
                if (Taken(e.q) || Sites.Covers(e.q)) continue;
                uint m = v.MatAt(e.q), f = v.FlagsAt(e.q);
                bool ours = e.mat != 0 && m == e.mat && (f & BuildCatalog.FlagBuilt) != 0 && (f & (LookFlags | BuildCatalog.FlagValve)) == ((uint)e.flags & LookFlags);
                if (!ours && (e.mat0 == 0 || !Buildable(m))) continue;
                var act = e.mat0 == 0 ? Act.Open : ours ? Act.Swap : Act.Fill;
                var key = (e.q.x / 8, e.q.y / 8, act == Act.Open ? e.mat : e.mat0, ItemOf(act == Act.Open ? e.flags : e.flags0));
                if (!pieces.TryGetValue(key, out var list)) pieces[key] = list = new List<Step>();
                list.Add(new Step { q = e.q, act = act, flags = (e.flags0 & (int)LookFlags) | BuildCatalog.FlagBuilt });
            }
            bool all = true;
            foreach (var p in pieces) all &= OrderPiece(p.Value, p.Key.Item4, p.Key.Item3, v, free, null, true);
            if (!all) Flash("Чтобы вернуть старое, на складах не хватает материала: план ждёт его");
        });
    }
}
