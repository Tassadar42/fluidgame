using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// The part of FluidSim that saved games use (SaveSystem): what the GPU knows of the world leaves it in one frame and comes
/// back into a freshly loaded terrain.
public partial class FluidSim
{
    /// A saved game waits for the exchanges under way: nobody starts new ones that only their result would complete.
    public bool Hold;
    int flight;                             // exchanges whose result changes something on the CPU
    public bool Exchanging => flight > 0 || waiting.Count > 0;

    public const int PartWords = 7;         // SNAP_PART
    const int Piece = 2 * 1024 * 1024;      // words read in one frame: 8 MB, more shows as a hitch

    /// The terrain as it was generated (null: an empty world).
    public uint[] OriginMats { get; private set; }
    public uint[] OriginFlags { get; private set; }
    public int[] OriginSurface { get; private set; }
    public WorldConfig.Ground OriginGround { get; private set; }

    ComputeBuffer OriginBuf, TileHash, SnapOut, SnapCount, SnapParts;
    int kHashTiles, kSnapTiles, kSnapParts, kUnsnap;

    void InitSnap()
    {
        kHashTiles = cs.FindKernel("HashTilesK");
        kSnapTiles = cs.FindKernel("SnapTilesK");
        kSnapParts = cs.FindKernel("SnapPartsK");
        kUnsnap = cs.FindKernel("UnsnapTilesK");
        foreach (int k in new[] { kHashTiles, kSnapTiles, kSnapParts, kUnsnap }) BindAll(k);
        TileHash = new ComputeBuffer(Tiles, 4);
        OriginBuf = new ComputeBuffer(CubesW * CubesH / 4, 4);
        cs.SetBuffer(kSight, "OriginMatR", OriginBuf);
        SnapCount = new ComputeBuffer(2, 4);
        cs.SetBuffer(kHashTiles, "TileHash", TileHash);
        cs.SetBuffer(kSnapTiles, "TileHashR", TileHash);
        cs.SetBuffer(kSnapTiles, "SnapCount", SnapCount);
        cs.SetBuffer(kSnapParts, "SnapCount", SnapCount);
    }

    void DisposeSnap() { OriginBuf?.Release(); TileHash?.Release(); SnapOut?.Release(); SnapCount?.Release(); SnapParts?.Release(); }

    void SetOrigin(uint[] mats, uint[] flags, int[] surface, WorldConfig.Ground ground)
    {
        OriginMats = mats; OriginFlags = flags; OriginSurface = surface; OriginGround = ground;
        cs.Dispatch(kHashTiles, TilesW, TilesH, 1);
        var packed = new uint[CubesW * CubesH / 4];
        if (mats != null) for (int i = 0; i < mats.Length; i++) packed[i >> 2] |= mats[i] << ((i & 3) * 8);
        OriginBuf.SetData(packed);
    }

    /// Autotest: rock laid by a test in an empty world counts as the ground the world was made with, or it would not keep the light (SightK).
    public void TestGround(int mat, params RectInt[] cubes)
    {
        var packed = new uint[CubesW * CubesH / 4];
        foreach (var r in cubes)
            for (int y = r.yMin; y < r.yMax; y++)
                for (int x = r.xMin; x < r.xMax; x++) { int i = y * CubesW + x; packed[i >> 2] |= (uint)mat << ((i & 3) * 8); }
        OriginBuf.SetData(packed);
    }

    /// Makes room for a snapshot, a frame before it is taken; false: it was not there yet.
    public bool SnapRoom(int room)
    {
        if (SnapParts == null) { SnapParts = new ComputeBuffer(Capacity * PartWords, 4); cs.SetBuffer(kSnapParts, "SnapParts", SnapParts); }
        if (SnapOut != null && SnapOut.count >= room) return true;
        SnapOut?.Release();
        SnapOut = new ComputeBuffer(Mathf.Max(1 << 20, room), 4);
        return false;
    }

    void PackTiles(int room)
    {
        if (SnapOut == null) SnapRoom(0);
        SnapCount.SetData(new uint[2]);
        cs.SetInt("SnapRoom", room);
        cs.SetBuffer(kSnapTiles, "SnapOut", SnapOut);
        cs.Dispatch(kSnapTiles, TilesW, TilesH, 1);
    }

    /// How many words the tiles of a snapshot taken now would need.
    public void SnapSize(Action<int> done)
    {
        PackTiles(0);
        AsyncGPUReadback.Request(SnapCount, 4, 0, r => done(r.hasError ? -1 : (int)r.GetData<uint>()[0]));
    }

    /// The world as it is at this moment. It is read piece by piece over the next frames.
    public class Snapshot
    {
        public readonly List<NativeArray<uint>> tiles = new List<NativeArray<uint>>(), parts = new List<NativeArray<uint>>();
        public int words = -1, count;       // of the tiles / particles
        public bool failed, small;          // small: more had changed than there was room for
        internal int left = -1;             // pieces still to come
        public bool Ready => left == 0;

        public void Free()
        {
            foreach (var a in tiles) a.Dispose();
            foreach (var a in parts) a.Dispose();
            tiles.Clear(); parts.Clear();
        }
    }

    /// `room`: words there may be, from SnapSize a few frames ago and some to spare.
    public Snapshot Snap(int room)
    {
        var s = new Snapshot();
        PackTiles(room);
        DispatchParticles(kSnapParts);
        AsyncGPUReadback.Request(SnapCount, r =>
        {
            if (r.hasError) { s.failed = true; return; }
            var d = r.GetData<uint>();
            s.words = (int)d[0];
            s.count = (int)d[1];
            s.small = s.words > room;
            if (!s.small) s.left = Pieces(s.words) + Pieces(s.count * PartWords);
        });
        return s;
    }

    static int Pieces(int words) => (words + Piece - 1) / Piece;

    /// Asks for the next piece, one a frame.
    public void ReadNext(Snapshot s)
    {
        bool tile = s.tiles.Count < Pieces(s.words);
        if (!tile && s.parts.Count >= Pieces(s.count * PartWords)) return;
        var list = tile ? s.tiles : s.parts;
        int from = list.Count * Piece, n = Mathf.Min(Piece, (tile ? s.words : s.count * PartWords) - from);
        var a = new NativeArray<uint>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        list.Add(a);
        AsyncGPUReadback.RequestIntoNativeArray(ref a, tile ? SnapOut : SnapParts, n * 4, from * 4, r => { s.failed |= r.hasError; s.left--; });
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ParticleGpu { public Vector2 pos, vel, pred; public float temp; public uint mat; }

    /// Puts a snapshot back over the terrain just loaded: `words` of the tiles, where each of them begins, the particles.
    public void Unsnap(uint[] words, int[] at, ParticleGpu[] parts, float[] latent, int count)
    {
        if (at.Length > 0)
        {
            var data = new ComputeBuffer(words.Length, 4);
            var where = new ComputeBuffer(at.Length, 4);
            data.SetData(words);
            where.SetData(at);
            cs.SetBuffer(kUnsnap, "SnapIn", data);
            cs.SetBuffer(kUnsnap, "SnapAt", where);
            cs.Dispatch(kUnsnap, at.Length, 1, 1);
            data.Release();
            where.Release();
        }
        count = Mathf.Min(count, Capacity);
        if (count > 0) { Particles.SetData(parts, 0, 0, count); Latent.SetData(latent, 0, 0, count); }
        Counters.SetData(new uint[] { (uint)count, (uint)count, 0, 0 });
        RefreshArgs();
        AliveParticles = count;
        neutronsNew = 3;
        skyDirty = true;
        settle = SettlePasses;
    }

    /// The step the world is at: belts and powders take turns by it.
    public int StepNo { get => frame; set => frame = value; }
}
