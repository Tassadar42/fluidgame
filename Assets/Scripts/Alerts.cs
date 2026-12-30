using System;
using System.Collections.Generic;
using UnityEngine;

/// The log of what happens in the world, for things the player may not be looking at. Anything reports with one line:
/// - Tell: something happened once (a shot was paid, a machine burnt down);
/// - Trouble: something is wrong until it is put right (a drill stands). Its source says so again at every check, at least
///   once in Stale seconds of the game; when it stops, the row goes.
/// The same key is one row with a count and all its places. Trouble that was put right and is back within a while keeps
/// quiet, unless it is urgent. Answers to what the player does are not for the log: BuildUI.Flash. Looks: AlertPanel.cs.
public static class Alerts
{
    public enum Level { Red, Yellow, White }        // run and fix it; sort it out some time; good to know
    /// What it is about: picks the icon (ToolIcons.Alert).
    public enum Kind { Fire, Wreck, Lightning, Drill, Flood, Dark, Lamp, Battery, Well, Column, Burner, Storm, Income, Milestone, Slow, Save, Signal, Storage, Radar, Arc, Reactor, Wire, Tube, Photo }

    public class Rule { public Color back; public bool sound, glow; public float once, lasting; }     // seconds on the screen
    static readonly Rule[] Rules =
    {
        new Rule { back = new Color(0.78f, 0.15f, 0.12f), sound = true, glow = true, once = 60f, lasting = float.PositiveInfinity },
        new Rule { back = new Color(0.90f, 0.68f, 0.17f), glow = true, once = 60f, lasting = 60f },
        new Rule { back = new Color(0.86f, 0.89f, 0.93f), once = 10f, lasting = 10f },
    };
    public static Rule Of(Level l) => Rules[(int)l];

    const float Stale = 2.5f;           // s of the game without a word: it has been put right
    const float QuietFor = 120f;        // s it does not come back for
    const float SoundEvery = 10f, SilentStart = 5f;
    const int Keep = 100, MostPlaces = 64;

    public class Place { public Rect area; public Vector2Int id; public double told; }

    public class Entry
    {
        public Kind kind;
        public Level level;
        public string text, key;
        public readonly List<Place> places = new List<Place>();
        public int times = 1;           // how often it happened, or in how many places at once
        public bool counts = true;      // false: the text says it itself
        public bool trouble, glow;
        public double when;             // second of the game
        public float born, until;       // Time.time: on the screen since, till
        public float looked;            // s the place has been on the screen
        public float framed = -99f;     // Time.time its place was found
        public int next;                // the place the next click goes to
        public string Text => times > 1 && counts ? $"{text} ×{times}" : text;
        public bool Shown => Time.time < until;
    }

    /// The oldest first.
    public static readonly List<Entry> History = new List<Entry>();
    static readonly Dictionary<string, Entry> live = new Dictionary<string, Entry>();
    static readonly Dictionary<(string, Vector2Int), float> quiet = new Dictionary<(string, Vector2Int), float>();
    static float silentTill, soundAt = -99f;
    /// What burns, whoever has noticed it first.
    public const string FireKey = "fire";
    public static Action<GameAudio.Sfx, float> Play = (_, __) => { };
    public static int Sounds;           // autotest
    /// Something of the player's melts that has no cubes of its own (a wire, a pipe): Watch slows the world down as for a fire. Said again for as long as it goes on.
    public static Action<string> Melts = _ => { };

    /// A new world, also a loaded one: what is wrong in it reports by itself.
    public static void Clear()
    {
        History.Clear(); live.Clear(); quiet.Clear();
        silentTill = Time.time + SilentStart;
    }

    /// The surroundings of a point, for what has no size of its own.
    public static Rect Spot(Vector2 at, float half = 8f) => new Rect(at.x - half, at.y - half, 2f * half, 2f * half);

    /// `instead`: takes the place of the last one with that key on the screen, the log keeps both.
    public static Entry Tell(Kind kind, Level level, string text, Rect? where = null, string key = null, bool instead = false)
    {
        key ??= text;
        var e = History.FindLast(x => x.key == key && x.Shown);
        if (e != null && instead) { e.until = Time.time; e = null; }
        if (e != null) { e.times++; e.text = text; }
        else e = Add(kind, level, text, key);
        e.until = Time.time + Of(level).once;
        if (where != null) At(e, where.Value);
        Ring(level);
        return e;
    }

    /// null: it is keeping quiet. `id` tells the place from others when `where` moves about.
    public static Entry Trouble(Kind kind, Level level, string text, Rect where, string key = null, Vector2Int? id = null)
    {
        key ??= text;
        var cell = id ?? Cell(where);
        bool hushed = level != Level.Red && quiet.TryGetValue((key, cell), out float till) && Time.time < till;
        if (!live.TryGetValue(key, out var e))
        {
            if (hushed) return null;
            // it may have been told already as something that happened: a lightning that set a house on fire
            e = History.FindLast(x => x.key == key && x.Shown) ?? Add(kind, level, text, key);
            e.trouble = true;
            e.until = Time.time + Of(level).lasting;
            live[key] = e;
            Ring(level);
        }
        var place = e.places.Find(p => p.id == cell);
        if (place == null)
        {
            if (hushed || e.places.Count >= MostPlaces) return e;
            if (e.places.Count > 0) e.until = Mathf.Max(e.until, Time.time + Of(level).lasting);      // one more: worth another look
            place = At(e, where);
            e.glow = Of(level).glow;
            e.looked = 0f;
            e.times = Mathf.Max(e.times, e.places.Count);
        }
        place.area = where;
        place.id = cell;
        place.told = GameClock.Exact;
        return e;
    }

    static Vector2Int Cell(Rect r) => Vector2Int.FloorToInt(r.position / 16f);

    static Entry Add(Kind kind, Level level, string text, string key)
    {
        var e = new Entry { kind = kind, level = level, text = text, key = key, when = GameClock.Exact, born = Time.time, glow = Of(level).glow };
        History.Add(e);
        if (History.Count > Keep) History.RemoveAt(0);
        return e;
    }

    static Place At(Entry e, Rect where)
    {
        var p = new Place { area = where, id = Cell(where), told = GameClock.Exact };
        e.places.Add(p);
        if (e.places.Count > MostPlaces) e.places.RemoveAt(0);
        return p;
    }

    /// The sound of a level, not more often than once in a while, however much has come.
    public static void Ring(Level level)
    {
        if (!Of(level).sound || Time.time < silentTill || Time.time - soundAt < SoundEvery) return;
        soundAt = Time.time;
        Sounds++;
        Play(GameAudio.Sfx.Alarm, 0.8f);
    }

    static readonly List<string> mended = new List<string>();

    /// Every frame: what nobody complains of any more is over.
    public static void Update()
    {
        mended.Clear();
        foreach (var kv in live)
        {
            var e = kv.Value;
            for (int i = e.places.Count - 1; i >= 0; i--)
            {
                if (GameClock.Exact - e.places[i].told <= Stale) continue;
                quiet[(e.key, e.places[i].id)] = Time.time + QuietFor;
                if (e.places.Count > 1) e.places.RemoveAt(i);        // the last one stays: a click in the log still goes there
                else mended.Add(e.key);
            }
        }
        foreach (var key in mended)
        {
            var e = live[key];
            live.Remove(key);
            e.trouble = false;
            e.until = Mathf.Min(e.until, Time.time + 1f);
        }
    }

    public static bool Live(string key) => live.ContainsKey(key);

    /// "5 монет", "2 места": Russian endings by number.
    public static string Count(int n, string one, string few, string many)
    {
        int t = n % 100, d = n % 10;
        return $"{n} {(t > 10 && t < 20 ? many : d == 1 ? one : d > 1 && d < 5 ? few : many)}";
    }
}
