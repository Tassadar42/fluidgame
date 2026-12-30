using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using CompressionLevel = System.IO.Compression.CompressionLevel;

/// Saves and loads the game without stopping it.
/// Saving: machines start no new exchanges with the GPU for a few frames until those under way are over (FluidSim.Hold); then
/// in one frame a kernel packs the tiles that differ from the generated terrain and the particles, and every system writes
/// what it has into memory (ISaved); the packed buffers are read 8 MB a frame, packing and the disk are a background task.
/// Loading: the file is read and checked in the background, the game under way is only touched when it proved to be whole.
public class SaveSystem
{
    public enum Kind { Named, Quick, Auto }

    readonly FluidSim sim;
    readonly FluidRenderer render;
    /// In the order they are loaded: what refers to others comes after them.
    public readonly List<ISaved> Parts = new List<ISaved>();
    public Action Reset = () => { };            // an empty world: nothing built, the clock at 0
    public Action<string> Say = _ => { };
    public Func<int> Coins = () => 0;

    public SaveSystem(FluidSim sim, FluidRenderer render) { this.sim = sim; this.render = render; }

    public static string Folder = Path.Combine(Application.persistentDataPath, "saves");
    /// Worlds made for tests (Tools/make_saves.ps1).
    public static string TestFolder => Path.Combine(Application.streamingAssetsPath, "saves");

    // ------------------------------------------------------------ saving
    const int PatienceFrames = 60, Tries = 5;           // for a quiet moment
    const int PicW = 320, PicH = 180;

    class Job
    {
        public string path, keep;               // keep: where the file that is there now goes
        public SaveInfo info;
        public Action<bool> done;
        public int held, tries, wait, room = -1;
        public FluidSim.Snapshot shot;
        public readonly List<(string id, int version, byte[] data, int size)> parts = new List<(string, int, byte[], int)>();
        public byte[] picture;
        public bool pictureAsked, quiet;
        public Task task;
    }
    Job job;

    /// For tests: the longest frame while saving, how long the last one took, its size.
    public float Took { get; private set; }
    public long Size { get; private set; }
    float began;

    public bool Saving => job != null;
    public bool Loading => loading != null;

    /// Saves under a name of its own / over the last quick save / over the oldest of the automatic ones.
    public void SaveNamed(string name, Action<bool> done = null) => Save(NamedPath(name), null, Kind.Named, name, done);
    public static string NamedPath(string name)
    {
        string file = name;
        foreach (char c in Path.GetInvalidFileNameChars()) file = file.Replace(c, '_');
        return Path.Combine(Folder, "мир " + file.Trim().TrimEnd('.') + SaveFile.Extension);
    }

    /// Once at the start of the game: the first save would show as a hitch, for the code of all parts is compiled then.
    public void Warm()
    {
        foreach (var p in Parts) using (var w = new SaveWriter(new MemoryStream())) p.Write(w);
        sim.SnapRoom(0);
    }

    static string QuickPath => Path.Combine(Folder, "quick" + SaveFile.Extension);
    public void Quick() => Save(QuickPath, Path.Combine(Folder, "quick-before" + SaveFile.Extension), Kind.Quick, "Быстрое сохранение", ok => { if (ok) Alerts.Tell(Alerts.Kind.Save, Alerts.Level.White, "Игра сохранена. F9 — вернуться сюда", key: "save", instead: true); });

    const int AutoSlots = 3;
    public void Auto(Action<bool> done = null)
    {
        string best = null;
        DateTime oldest = DateTime.MaxValue;
        for (int i = 1; i <= AutoSlots; i++)
        {
            string p = Path.Combine(Folder, $"auto{i}" + SaveFile.Extension);
            var when = File.Exists(p) ? File.GetLastWriteTimeUtc(p) : DateTime.MinValue;
            if (when < oldest) { oldest = when; best = p; }
        }
        Save(best, null, Kind.Auto, "Автосохранение", done);
    }

    public void Save(string path, string keep, Kind kind, string name, Action<bool> done = null)
    {
        if (job != null || loading != null) { done?.Invoke(false); return; }
        sinceAuto = 0f;
        began = Time.realtimeSinceStartup;
        job = new Job { path = path, keep = keep, done = done, quiet = kind == Kind.Auto, info = new SaveInfo { name = name, kind = kind.ToString() } };
    }

    float sinceAuto;
    /// Seconds of play that would be lost.
    public float Unsaved => sinceAuto;
    /// Counts the minutes of play to the next automatic save.
    public void AutoTick(float dt, int minutes)
    {
        sinceAuto += dt;
        if (minutes <= 0) return;
        if (sinceAuto >= minutes * 60f) Auto();
    }

    /// Once a frame after the world has made its step.
    public void Update()
    {
        if (job != null) StepSave();
        if (loading != null) StepLoad();
    }

    void StepSave()
    {
        var j = job;
        if (j.task != null)
        {
            if (!j.task.IsCompleted) return;
            Finish(j.task.IsFaulted ? j.task.Exception.InnerException?.Message ?? "?" : null);
            return;
        }
        if (j.shot != null)
        {
            if (j.shot.failed) { j.shot.Free(); Finish("видеокарта не отдала мир"); return; }
            if (j.shot.small) { j.shot.Free(); j.shot = null; j.parts.Clear(); j.room = -1; j.held = 0; return; }       // a lot has just changed: again
            if (j.shot.words < 0) return;
            sim.ReadNext(j.shot);
            if (j.shot.Ready && j.picture != null) j.task = Task.Run(() => Pack(j));
            return;
        }
        if (j.wait > 0) { j.wait--; return; }
        sim.Hold = true;
        if (j.held++ == 0) sim.SnapSize(w => { if (w < 0) j.shot = new FluidSim.Snapshot { failed = true }; else j.room = w + w / 4 + 200000; });
        if (j.shot == null && j.room >= 0 && !sim.Exchanging && sim.SnapRoom(j.room)) { Take(j); sim.Hold = false; return; }
        if (j.held <= PatienceFrames) return;
        // someone builds without a pause: let the machines go on for a while
        sim.Hold = false;
        j.held = 0; j.wait = PatienceFrames; j.room = -1;
        if (++j.tries >= Tries) Finish("механизмы заняты, попробуйте ещё раз");
    }

    /// Everything of one and the same frame.
    void Take(Job j)
    {
        j.shot = sim.Snap(j.room);
        foreach (var p in Parts)
        {
            var s = new MemoryStream();
            using (var w = new SaveWriter(s)) p.Write(w);
            j.parts.Add((p.Id, p.Version, s.GetBuffer(), (int)s.Length));
        }
        j.info.time = DateTime.UtcNow.Ticks;
        j.info.seconds = GameClock.Now;
        j.info.coins = Coins();
        if (render.Output == null) { j.picture = new byte[PicW * PicH * 4]; return; }
        var rt = RenderTexture.GetTemporary(PicW, PicH, 0, RenderTextureFormat.ARGB32);
        float wide = render.Output.width / (float)render.Output.height * PicH / PicW;       // the middle of the screen, 16 : 9
        var cut = wide > 1f ? new Vector2(1f / wide, 1f) : new Vector2(1f, wide);
        Graphics.Blit(render.Output, rt, cut, (Vector2.one - cut) * 0.5f);
        AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, r => j.picture = r.hasError ? new byte[PicW * PicH * 4] : r.GetData<byte>().ToArray());
        RenderTexture.ReleaseTemporary(rt);
    }

    // the terrain as generated never changes while a world is played: packed once
    static uint[] packedOf;
    static SaveFile.Chunk packedWorld;

    void Pack(Job j)
    {
        try
        {
            var names = SaveFile.Names();
            var chunks = new List<SaveFile.Chunk> { SaveFile.Chunk.Of("names", 1, names, names.Length) };
            if (sim.OriginMats != null)
            {
                if (packedOf != sim.OriginMats) { packedWorld = PackWorld(sim, ScenePresets.World); packedOf = sim.OriginMats; }
                chunks.Add(packedWorld);
            }
            void Add(string id, List<Unity.Collections.NativeArray<uint>> data, int words, int fields)
            {
                var b = SaveFile.Split(data, words, fields);
                chunks.Add(SaveFile.Chunk.Of(id, 1, b, b.Length));
            }
            Add("tiles", j.shot.tiles, j.shot.words, 1);
            Add("fluid", j.shot.parts, j.shot.count * FluidSim.PartWords, FluidSim.PartWords);
            foreach (var p in j.parts) chunks.Add(SaveFile.Chunk.Of(p.id, p.version, p.data, p.size));
            var jpg = ImageConversion.EncodeArrayToJPG(j.picture, GraphicsFormat.R8G8B8A8_UNorm, PicW, PicH, 0, 82);
            if (j.keep != null && File.Exists(j.path)) { File.Copy(j.path, j.keep + ".part", true); if (File.Exists(j.keep)) File.Delete(j.keep); File.Move(j.keep + ".part", j.keep); }
            SaveFile.Write(j.path, j.info, jpg, chunks);
            Size = new FileInfo(j.path).Length;
        }
        finally { j.shot.Free(); }
    }

    void Finish(string error)
    {
        var j = job;
        job = null;
        sim.Hold = false;
        Took = Time.realtimeSinceStartup - began;
        if (error != null) { Debug.LogWarning("save: " + error); Alerts.Tell(Alerts.Kind.Save, Alerts.Level.Yellow, $"Сохранить не удалось: {error}"); }
        j.done?.Invoke(error == null);
    }

    static SaveFile.Chunk PackWorld(FluidSim sim, WorldGen world)
    {
        var s = new MemoryStream();
        using (var w = new BinaryWriter(s, System.Text.Encoding.UTF8, true))
        {
            // natural cubes have flags only in the highest byte (FlagRich)
            var plane = new byte[FluidSim.Cubes];
            for (int i = 0; i < plane.Length; i++) plane[i] = (byte)sim.OriginMats[i];
            w.Write(plane);
            for (int i = 0; i < plane.Length; i++) plane[i] = (byte)(sim.OriginFlags[i] >> 24);
            w.Write(plane);
            foreach (int y in sim.OriginSurface) w.Write((short)y);
            w.Write(sim.OriginGround.cubesPerDegree);
            w.Write(sim.OriginGround.deepDegrees);
            w.Write(world.Veins.Count);
            foreach (var v in world.Veins) { w.Write((byte)v.mat); w.Write(v.size); w.Write(v.depth); w.Write(v.rich); w.Write(v.at.x); w.Write(v.at.y); }
            w.Write(world.LakeList.Count);
            foreach (var l in world.LakeList) { w.Write(l.x0); w.Write(l.x1); w.Write(l.bed); w.Write(l.level); }
            w.Write(world.DepositList.Count);
            foreach (var d in world.DepositList)
            {
                w.Write((byte)d.mat); w.Write((byte)d.liquid); w.Write(d.depth); w.Write(d.perCube); w.Write(d.refill); w.Write(d.at.x); w.Write(d.at.y);
                w.Write(d.cubes.Length);
                for (int i = 0; i < d.cubes.Length;)        // runs of neighbours
                {
                    int n = 1;
                    while (i + n < d.cubes.Length && d.cubes[i + n] == d.cubes[i] + n) n++;
                    w.Write(d.cubes[i]); w.Write((short)n);
                    i += n;
                }
            }
            foreach (uint h in world.hot) w.Write(h);
        }
        return SaveFile.Chunk.Of("world", 1, s.GetBuffer(), (int)s.Length, CompressionLevel.Optimal);
    }

    // ------------------------------------------------------------ loading
    class Loaded
    {
        public SaveInfo info;
        public Dictionary<string, SaveFile.Chunk> chunks;
        public int[] mats;
        public WorldGen world;
        public WorldConfig.Ground ground;
        public uint[] tiles;
        public int[] at;
        public FluidSim.ParticleGpu[] parts;
        public float[] latent;
        public int count;
        public readonly Dictionary<string, byte[]> data = new Dictionary<string, byte[]>();
    }

    Task<Loaded> loading;
    Action<string> loadDone;
    int loadFrames;

    public void QuickLoad(Action<string> done = null)
    {
        if (!File.Exists(QuickPath)) { Say("Быстрого сохранения ещё нет: его делает F5"); return; }
        Load(QuickPath, done);
    }

    /// done(null) when the world stands, done(why) if the file is no good: the game goes on as it was then.
    public void Load(string path, Action<string> done = null)
    {
        if (job != null || loading != null) { done?.Invoke("занято"); return; }
        began = Time.realtimeSinceStartup;
        loadDone = done;
        loadFrames = 0;
        loading = Task.Run(() => Parse(path));
    }

    static Loaded Parse(string path)
    {
        var l = new Loaded { chunks = SaveFile.Read(path, out var info) };
        l.info = info;
        try
        {
            if (!l.chunks.TryGetValue("names", out var names)) throw new SaveException("файл повреждён");
            l.mats = SaveFile.Translate(names.Unpack());
            if (l.chunks.TryGetValue("world", out var w)) ParseWorld(w.Unpack(), l);
            l.at = new int[0];
            if (l.chunks.TryGetValue("tiles", out var t)) ParseTiles(SaveFile.Join(t.Unpack(), 1), l);
            if (l.chunks.TryGetValue("fluid", out var f)) ParseFluid(SaveFile.Join(f.Unpack(), FluidSim.PartWords), l);
            foreach (var c in l.chunks) if (c.Key != "names" && c.Key != "world" && c.Key != "tiles" && c.Key != "fluid") l.data[c.Key] = c.Value.Unpack();
        }
        catch (SaveException) { throw; }
        catch (Exception e) { Debug.LogException(e); throw new SaveException("файл повреждён"); }
        return l;
    }

    static void ParseWorld(byte[] d, Loaded l)
    {
        const int N = FluidSim.Cubes;
        var mats = new uint[N];
        var flags = new uint[N];
        for (int i = 0; i < N; i++) { mats[i] = (uint)l.mats[d[i]]; if (mats[i] != Mat.Stone) flags[i] = (uint)d[N + i] << 24; }       // stone where a rich vein of tin was is stone
        using (var r = new BinaryReader(new MemoryStream(d)))
        {
            r.BaseStream.Position = 2 * N;
            var surface = new int[FluidSim.GridW];
            for (int i = 0; i < surface.Length; i++) surface[i] = r.ReadInt16();
            l.ground = new WorldConfig.Ground { cubesPerDegree = r.ReadSingle(), deepDegrees = r.ReadSingle() };
            l.world = new WorldGen(mats, flags, surface);
            for (int n = r.ReadInt32(); n > 0; n--)
                l.world.Veins.Add(new WorldGen.Vein { mat = l.mats[r.ReadByte()], size = r.ReadInt32(), depth = r.ReadInt32(), rich = r.ReadBoolean(), at = new Vector2Int(r.ReadInt32(), r.ReadInt32()) });
            for (int n = r.ReadInt32(); n > 0; n--)
                l.world.LakeList.Add(new WorldGen.Lake { x0 = r.ReadInt32(), x1 = r.ReadInt32(), bed = r.ReadInt32(), level = r.ReadInt32() });
            // worlds of older versions end here
            for (int n = r.BaseStream.Position < r.BaseStream.Length ? r.ReadInt32() : 0; n > 0; n--)
            {
                var dep = new WorldGen.Deposit { mat = l.mats[r.ReadByte()], liquid = l.mats[r.ReadByte()], depth = r.ReadInt32(), perCube = r.ReadSingle(), refill = r.ReadSingle(), at = new Vector2Int(r.ReadInt32(), r.ReadInt32()) };
                dep.cubes = new int[r.ReadInt32()];
                for (int i = 0; i < dep.cubes.Length;)
                {
                    int from = r.ReadInt32(), run = r.ReadInt16();
                    if (run <= 0 || i + run > dep.cubes.Length) throw new SaveException("файл повреждён");
                    for (int k = 0; k < run; k++) dep.cubes[i++] = from + k;
                }
                l.world.DepositList.Add(dep);
            }
            if (r.BaseStream.Position < r.BaseStream.Length) for (int x = 0; x < l.world.hot.Length; x++) l.world.hot[x] = r.ReadUInt32();
        }
    }

    static void ParseTiles(uint[] w, Loaded l)
    {
        const int P = FluidSim.Tile * FluidSim.Tile;
        var at = new List<int>();
        for (int i = 0; i < w.Length;)
        {
            int planes = (int)(w[i] >> 24), tile = (int)(w[i] & 0xFFFFFF);
            if (planes < 2 || planes > 6 || tile >= FluidSim.Tiles || i + 1 + planes * P > w.Length) throw new SaveException("файл повреждён");
            at.Add(i);
            for (int k = 1; k <= P; k++)
            {
                w[i + k] = (uint)l.mats[w[i + k] & 255];
                if (w[i + k] == Mat.Stone && (w[i + k + P] & (uint)BuildCatalog.FlagHousing) == 0u) w[i + k + P] &= ~FluidSim.FlagRich;
            }
            i += 1 + planes * P;
        }
        l.tiles = w;
        l.at = at.ToArray();
    }

    static void ParseFluid(uint[] w, Loaded l)
    {
        const int F = FluidSim.PartWords;
        int n = w.Length / F;
        l.parts = new FluidSim.ParticleGpu[n];
        l.latent = new float[n];
        for (int i = 0; i < n; i++)
        {
            int o = i * F, mat = l.mats[w[o + 5] & 255];
            if (mat == 0) continue;             // dead, or of a kind that is no more
            var pos = new Vector2(Real(w[o]), Real(w[o + 1]));
            l.parts[l.count] = new FluidSim.ParticleGpu { pos = pos, pred = pos, vel = new Vector2(Real(w[o + 2]), Real(w[o + 3])), temp = Real(w[o + 4]), mat = (uint)mat };
            l.latent[l.count++] = Real(w[o + 6]);
        }
    }

    static float Real(uint bits) => BitConverter.Int32BitsToSingle(unchecked((int)bits));

    void StepLoad()
    {
        loadFrames++;
        if (!loading.IsCompleted || loadFrames < 3) return;         // the player has seen that something is going on
        var task = loading;
        var done = loadDone;
        loading = null;
        loadDone = null;
        string why = null;
        if (task.IsFaulted) why = task.Exception.InnerException is SaveException e ? e.Message : "файл повреждён";
        else
            try { Apply(task.Result); }
            catch (Exception ex)
            {
                Debug.LogException(ex);         // a fault of the game, not of the file: what was read of it stays
                why = "не всё удалось прочитать";
            }
        Took = Time.realtimeSinceStartup - began;
        if (why != null) Say($"Загрузить не удалось: {why}");
        done?.Invoke(why);
    }

    public Action NewDeposits = () => { };        // of the world that has just been put in
    public Action<string> Lacks = _ => { };       // a game from before this piece was saved, all the others are read

    void Apply(Loaded l)
    {
        Reset();
        if (l.world != null)
        {
            ScenePresets.Use(l.world);
            sim.LoadCells(l.world.mats, l.world.flags, l.world.surface, l.ground, l.world.hot);
            packedOf = l.world.mats;
            packedWorld = l.chunks["world"];
            for (int i = 0; i < Mat.Count; i++) if (l.mats[i] != i && (MaterialDB.Ids[i] != "" || l.mats[i] != 0)) packedOf = null;     // numbers have changed since
        }
        NewDeposits();
        sim.Unsnap(l.tiles, l.at, l.parts, l.latent, l.count);
        foreach (var p in Parts)
            if (l.data.TryGetValue(p.Id, out var d)) p.Read(new SaveReader(d, l.chunks[p.Id].version, l.mats));
        foreach (var p in Parts) if (!l.data.ContainsKey(p.Id)) Lacks(p.Id);
        sinceAuto = 0f;
    }

    // ------------------------------------------------------------ the list
    /// Newest first.
    public static List<SaveInfo> All(bool tests)
    {
        var list = new List<SaveInfo>();
        void Look(string folder)
        {
            if (Directory.Exists(folder)) foreach (var f in Directory.GetFiles(folder, "*" + SaveFile.Extension)) list.Add(SaveFile.ReadInfo(f));
        }
        Look(Folder);
        list.Sort((a, b) => b.time.CompareTo(a.time));
        if (tests) Look(TestFolder);
        return list;
    }
}
