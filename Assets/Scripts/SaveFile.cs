using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using CompressionLevel = System.IO.Compression.CompressionLevel;

/// A system with something to keep in a saved game writes a piece of its own. A missing piece leaves the system as a new
/// world has it, one that nobody knows is skipped: saves outlive new versions of the game.
public interface ISaved
{
    string Id { get; }
    int Version { get; }        // raise it when the layout changes, SaveReader.Version is the one that was written
    void Write(SaveWriter w);
    void Read(SaveReader r);
}

/// Numbers of materials are those of the game that saved: the file has their names (SaveFile.Names), reading translates.
public class SaveWriter : BinaryWriter
{
    public SaveWriter(Stream s) : base(s, Encoding.UTF8, true) { }

    public void Write(Vector2 v) { Write(v.x); Write(v.y); }
    public void Write(Vector2Int v) { Write(v.x); Write(v.y); }
    public void WriteMat(int m) => Write((byte)m);

    /// Numbers by material, only those that are not 0.
    public void WriteCounts(int[] n)
    {
        int some = 0;
        foreach (int v in n) if (v != 0) some++;
        Write((byte)some);
        for (int m = 0; m < n.Length; m++) if (n[m] != 0) { WriteMat(m); Write(n[m]); }
    }

    /// A set of materials; `all`: what it is when nothing was left out, materials of later versions belong to it then.
    public void WriteMask(ulong mask, ulong all) { Write(mask == all); Write(mask); }
}

public class SaveReader : BinaryReader
{
    public readonly int Version;
    readonly int[] mats;

    public SaveReader(byte[] data, int version, int[] mats) : base(new MemoryStream(data), Encoding.UTF8) { Version = version; this.mats = mats; }

    public Vector2 ReadVector2() => new Vector2(ReadSingle(), ReadSingle());
    public Vector2Int ReadVector2Int() => new Vector2Int(ReadInt32(), ReadInt32());
    public int ReadMat() => mats[ReadByte()];
    public int MatNow(int inFile) => mats[inFile];

    public void ReadCounts(int[] n)
    {
        Array.Clear(n, 0, n.Length);
        for (int k = ReadByte(); k > 0; k--) { int m = ReadMat(), v = ReadInt32(); if (m != 0) n[m] += v; }
    }

    public ulong ReadMask(ulong all)
    {
        bool whole = ReadBoolean();
        ulong was = ReadUInt64(), now = 0;
        for (int m = 1; m < mats.Length && m < 64; m++) if (((was >> m) & 1ul) != 0 && mats[m] > 0 && mats[m] < 64) now |= 1ul << mats[m];
        return whole ? all : now;
    }
}

/// What the list of saved games shows, readable without the rest.
[Serializable]
public class SaveInfo
{
    public string name = "", kind = "";     // kind: SaveSystem.Kind
    public long time;                       // DateTime.UtcNow.Ticks
    public float seconds;                   // of play
    public int coins;
    [NonSerialized] public string path;
    [NonSerialized] public byte[] picture;  // JPG
    [NonSerialized] public string broken;   // why it cannot be loaded, null if nothing is wrong so far
}

/// Something is wrong with the file: the message is for the player.
public class SaveException : Exception { public SaveException(string why) : base(why) { } }

/// A saved game on the disk:
///   "FGSV" · version · length of the file · picture · SaveInfo (JSON) · number of chunks, then each chunk:
///   name · version · size unpacked · size · CRC32 · data (Deflate)
/// It is written next to its place and moved there when it is whole, so a power cut does not spoil the older one.
public static class SaveFile
{
    public const int Version = 1;
    const uint Magic = 0x56534746;      // "FGSV"
    public const string Extension = ".fgs";

    public class Chunk
    {
        public string id;
        public int version, size;       // size: unpacked
        public byte[] packed;

        public static Chunk Of(string id, int version, byte[] data, int size, CompressionLevel level = CompressionLevel.Fastest)
        {
            var s = new MemoryStream();
            using (var z = new DeflateStream(s, level, true)) z.Write(data, 0, size);
            return new Chunk { id = id, version = version, size = size, packed = s.ToArray() };
        }

        public byte[] Unpack()
        {
            var data = new byte[size];
            using (var z = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
            {
                int at = 0;
                while (at < size)
                {
                    int n = z.Read(data, at, size - at);
                    if (n <= 0) throw new SaveException("файл повреждён");
                    at += n;
                }
            }
            return data;
        }
    }

    public static void Write(string path, SaveInfo info, byte[] picture, List<Chunk> chunks)
    {
        var s = new MemoryStream();
        using (var w = new BinaryWriter(s, Encoding.UTF8, true))
        {
            w.Write(Magic);
            w.Write(Version);
            w.Write(0L);
            w.Write(picture.Length);
            w.Write(picture);
            w.Write(JsonUtility.ToJson(info));
            w.Write(chunks.Count);
            foreach (var c in chunks)
            {
                w.Write(c.id);
                w.Write(c.version);
                w.Write(c.size);
                w.Write(c.packed.Length);
                w.Write(Crc(c.packed));
                w.Write(c.packed);
            }
            s.Position = 8;
            w.Write(s.Length);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string part = path + ".part";
        using (var f = new FileStream(part, FileMode.Create, FileAccess.Write)) { f.Write(s.GetBuffer(), 0, (int)s.Length); f.Flush(true); }
        if (new FileInfo(part).Length != s.Length) throw new IOException("записано не всё");
        // an antivirus or an indexer may hold the old file for a moment
        for (int k = 0; ; k++)
            try { if (File.Exists(path)) File.Replace(part, path, null); else File.Move(part, path); break; }
            catch (IOException) when (k < 5) { System.Threading.Thread.Sleep(200); }
    }

    static SaveInfo Head(BinaryReader r, string path)
    {
        long real = r.BaseStream.Length;
        if (real < 24 || r.ReadUInt32() != Magic) throw new SaveException("это не сохранение игры");
        int version = r.ReadInt32();
        if (version > Version) throw new SaveException("сохранено более новой версией игры");
        if (r.ReadInt64() != real) throw new SaveException("файл обрезан");
        int size = r.ReadInt32();
        if (size < 0 || size > real) throw new SaveException("файл повреждён");
        var picture = r.ReadBytes(size);
        var info = JsonUtility.FromJson<SaveInfo>(r.ReadString()) ?? new SaveInfo();
        info.picture = picture;
        info.path = path;
        return info;
    }

    /// Only what the list shows. Never throws: a broken file is listed as such.
    public static SaveInfo ReadInfo(string path)
    {
        try { using (var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8)) return Head(r, path); }
        catch (Exception e)
        {
            var i = new SaveInfo { name = Path.GetFileNameWithoutExtension(path), path = path, broken = e is SaveException ? e.Message : "файл повреждён" };
            try { i.time = File.GetLastWriteTimeUtc(path).Ticks; } catch { }
            return i;
        }
    }

    /// The whole file; throws SaveException with what to tell the player.
    public static Dictionary<string, Chunk> Read(string path, out SaveInfo info)
    {
        try
        {
            using (var r = new BinaryReader(new MemoryStream(File.ReadAllBytes(path)), Encoding.UTF8))
            {
                info = Head(r, path);
                var chunks = new Dictionary<string, Chunk>();
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    var c = new Chunk { id = r.ReadString(), version = r.ReadInt32(), size = r.ReadInt32() };
                    int size = r.ReadInt32();
                    uint crc = r.ReadUInt32();
                    if (size < 0 || c.size < 0 || size > r.BaseStream.Length - r.BaseStream.Position) throw new SaveException("файл повреждён");
                    c.packed = r.ReadBytes(size);
                    if (Crc(c.packed) != crc) throw new SaveException("файл повреждён");
                    chunks[c.id] = c;
                }
                return chunks;
            }
        }
        catch (SaveException) { throw; }
        catch (FileNotFoundException) { throw new SaveException("файла нет"); }
        catch (Exception) { throw new SaveException("файл повреждён"); }
    }

    // ------------------------------------------------------------ helpers
    static uint[] table;
    static uint Crc(byte[] d)
    {
        if (table == null)
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[i] = c; }
            table = t;
        }
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in d) crc = table[(crc ^ b) & 255] ^ (crc >> 8);
        return ~crc;
    }

    /// Names of the materials, in the order of their numbers in this game ...
    public static byte[] Names()
    {
        var s = new MemoryStream();
        using (var w = new BinaryWriter(s, Encoding.UTF8, true)) { w.Write(MaterialDB.Ids.Length); foreach (var n in MaterialDB.Ids) w.Write(n); }
        return s.ToArray();
    }

    /// Materials taken out of the game and what stands in their place, so that the walls and veins of old worlds do not
    /// leave holes. What is not here turns into nothing.
    static readonly Dictionary<string, string> Gone = new Dictionary<string, string>
    {
        ["Bronze"] = nameof(Mat.Copper), ["MoltenBronze"] = nameof(Mat.MoltenCopper), ["BronzeIngot"] = nameof(Mat.CopperIngot), ["BronzeScrap"] = nameof(Mat.CopperOre),
        ["Tin"] = nameof(Mat.Stone), ["Granite"] = nameof(Mat.Limestone), ["GraniteRubble"] = nameof(Mat.LimestoneRubble),
    };

    /// ... and the numbers now of those a file was saved with.
    public static int[] Translate(byte[] names)
    {
        using (var r = new BinaryReader(new MemoryStream(names), Encoding.UTF8))
        {
            var map = new int[256];
            int n = r.ReadInt32();
            for (int i = 0; i < n && i < map.Length; i++) { string id = r.ReadString(); if (Gone.TryGetValue(id, out var now)) id = now; map[i] = id == "" ? 0 : Mathf.Max(0, Array.IndexOf(MaterialDB.Ids, id)); }
            return map;
        }
    }

    /// Words as four planes of bytes, those of field 0 of every record first: numbers that are alike then stand side by side,
    /// which Deflate packs several times better.
    public static byte[] Split(List<Unity.Collections.NativeArray<uint>> parts, int count, int fields)
    {
        var o = new byte[count * 4];
        int records = count / Mathf.Max(1, fields), at = 0;
        foreach (var p in parts)
            for (int i = 0; i < p.Length && at < count; i++, at++)
            {
                uint v = p[i];
                int q = at % fields * records * 4 + at / fields;
                o[q] = (byte)v; o[q + records] = (byte)(v >> 8); o[q + 2 * records] = (byte)(v >> 16); o[q + 3 * records] = (byte)(v >> 24);
            }
        return o;
    }

    public static uint[] Join(byte[] o, int fields)
    {
        int count = o.Length / 4, records = count / Mathf.Max(1, fields);
        var w = new uint[count];
        for (int at = 0; at < count; at++)
        {
            int q = at % fields * records * 4 + at / fields;
            w[at] = o[q] | (uint)o[q + records] << 8 | (uint)o[q + 2 * records] << 16 | (uint)o[q + 3 * records] << 24;
        }
        return w;
    }
}
