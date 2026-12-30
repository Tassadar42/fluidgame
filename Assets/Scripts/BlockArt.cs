using UnityEngine;

/// The pixels of loose cubes and veins, 16 to a cube, repeated every 4 cubes: an atlas for the renderer (BlockPaint in
/// FluidRender.compute), the same drawn by the CPU for what lies in a storage.
public static class BlockArt
{
    const int Side = 64;
    static Color32[] pixels;
    static readonly bool[] stamped = new bool[Mat.Count];

    public static Texture2D Atlas(MatProps[] table)
    {
        pixels ??= Stamp(table);
        var atlas = new Texture2D(Side, Side * Mat.Count, TextureFormat.RGBA32, false, true);
        atlas.SetPixels32(pixels);
        atlas.Apply(false, true);
        return atlas;
    }

    /// One pixel of a loose cube; x and y in pixels, 16 to a cube. Logs, planks, ingots, bricks and saplings follow the formulas of
    /// BlockPaint and ShadeSolid, all else comes from the atlas.
    public static Color Texel(MatProps p, int m, int x, int y)
    {
        if (stamped[m]) return pixels[(m * Side + (y & 63)) * Side + (x & 63)];
        Color c = p.color;
        float u = ((x & 15) + 0.5f) / 16f, v = ((y & 15) + 0.5f) / 16f;
        float Frac(float a) => a - Mathf.Floor(a);
        if (m == Mat.Logs)
        {
            float r = new Vector2((u - 0.78f) * 1.95f, v - 0.5f).magnitude, grain = Frac(v * 4f + Mathf.Floor(u * 3f) * 0.12f);
            if (r < 0.425f) return new Color(0.688f, 0.452f, 0.25f) * (r < 0.14f || (r > 0.23f && r < 0.31f) ? 0.81f : 1f);
            return c * (grain < 0.21f ? 0.78f : grain > 0.72f ? 1.1f : 1f) * (v < 0.08f || v > 0.92f || u > 0.91f ? 0.64f : 1f);
        }
        if (m == Mat.Sapling)
        {
            float Leaf(float a, float b) => new Vector2(u - 0.5f - a, (v - b) * 1.6f).magnitude;
            if (new Vector2(u - 0.5f, v - 0.17f).magnitude < 0.24f) return new Color(0.42f, 0.28f, 0.17f);
            if (Mathf.Min(Leaf(-0.2f, 0.62f), Leaf(0.2f, 0.7f), new Vector2(u - 0.5f, v - 0.85f).magnitude) < 0.17f) return new Color(0.46f, 0.56f, 0.22f);
            return Mathf.Abs(u - 0.5f) < 0.05f && v < 0.8f ? new Color(0.45f, 0.33f, 0.18f) : new Color(0.10f, 0.16f, 0.08f);
        }
        bool board = m == Mat.Planks;
        float row = Frac(v * (board ? 3f : 2f)), col = board ? u : Frac(u + (v >= 0.5f ? 0.5f : 0f));
        c *= row < 0.16f || col < 0.06f ? 0.65f : row > 0.76f ? 1.18f : 0.95f;
        return board && Mathf.Abs(row - 0.53f) < 0.11f && Frac(col + Mathf.Floor(v * 3f) * 0.38f) < 0.4f ? c * 0.88f : c;
    }

    // Wrapped stamps. Each material owns a 64x64 swatch, sampled with point loads.
    static Color32[] Stamp(MatProps[] table)
    {
        var pixels = new Color32[4096*Mat.Count];
        string[] vein = {
            "        33333332","      3332222221","    33222222221","   32222222221",
            "  32222222211"," 2222222211","122222211","1111111" };
        string[] slab = {
            "     3333333","    32222222333","  33222222222221"," 322222222222211",
            "322222222222111","222222222211","1222222221"," 11222211","   1111" };
        string[] chip = {
            "   33333","  3322221"," 32222221","2222222211","222222211",
            "12222111"," 11111" };
        string[] fan = {
            "      33","     3333  333"," 33  3222 3322"," 3322222232222",
            "  32222222221","  22222222211","   222222211","    1122111","      11" };
        string[] twig = {
            " 33      333"," 332    3322","  222  4222","   22442","    44  222",
            "  24422222"," 244 2221"," 44","44" };
        string[] flake = {" 3333","222221"," 1111"};
        string[] tablet = { " 33333", "3333333", "1333331", "2211112", "2222221", "2222221", " 11111" };     // a short cylinder
        for (int m=1;m<Mat.Count;m++)
        {
            bool wet = m==Mat.WaterSand, oily = m==Mat.OilRock;      // ground with something in its pores
            bool seam = oily || m==Mat.Copper || m==Mat.IronVein || m==Mat.GoldVein || m==Mat.Coal || m==Mat.BauxiteVein || m==Mat.UraniumVein;
            bool green = m==Mat.Leaves || m==Mat.Litter, pellet = m==Mat.Uranium || m==Mat.SpentFuel;
            bool fine = wet || m==Mat.LooseDirt || m==Mat.Sand || m==Mat.CleanSand || m==Mat.GlassMix || m==Mat.Ash;
            if (!seam && !green && !fine && m!=Mat.Gravel && m!=Mat.BasaltGravel && !(m>=Mat.SlateRubble && m<=Mat.ObsidianRubble) &&
                m!=Mat.CoalLump && m!=Mat.Charcoal && m!=Mat.CopperOre && m!=Mat.IronOre && m!=Mat.GoldOre && m!=Mat.SteelScrap &&
                m!=Mat.Coke && m!=Mat.Graphite && m!=Mat.Plastic && m!=Mat.Bauxite && m!=Mat.UraniumOre && m!=Mat.CleanOre && m!=Mat.PressedClay && !pellet) continue;
            stamped[m] = true;
            Color b = (Color)table[m].color;
            if (m==Mat.Leaves) b = new Color(.21f,.365f,.263f);
            Color shadow = b * (fine ? .95f : .82f);
            for (int i=0;i<4096;i++) pixels[m*4096+i]=shadow;
            var rng = new System.Random(317*m);
            var rows = seam ? vein : fine ? flake : m==Mat.Leaves ? fan : m==Mat.Litter ? twig : pellet ? tablet : chip;
            int nx = seam || green ? 5 : 8, ny = m==Mat.Leaves ? 8 : 10;
            for (int j=0;j<ny;j++)
            for (int i=0;i<nx;i++)
            {
                int x0=(i*64+j*29)/nx+rng.Next(3), y0=j*64/ny+rng.Next(3);
                int stretch = seam ? rng.Next(8,17) : 10;
                if (seam)
                {
                    rows = rng.Next(3)==0 ? vein : slab;
                    y0 += rng.Next(4);
                }
                int sign = !seam && rng.Next(2)==0 ? -1 : 1;
                Color face = b*(.96f+.04f*rng.Next(3));
                Color top = green ? Color.Lerp(face,new Color(.58f,.63f,.24f),.34f) :
                    Color.Lerp(face,Color.white,fine ? .045f : seam ? .104f : .136f);
                for (int y=0;y<rows.Length;y++)
                for (int x=0;x*10<rows[y].Length*stretch;x++)
                {
                    char k=rows[y][x*10/stretch];
                    if (k==' ') continue;
                    Color ink = k=='4' ? new Color(.49f,.33f,.18f) : k=='3' ? top : k=='2' ? face : face*.88f;
                    pixels[m*4096+((y0-y)&63)*64+((x0+x*sign)&63)]=ink;
                }
            }
            if (!wet && !oily) continue;
            // drops between the grains, or dark stains with a shine
            Color liquid = wet ? new Color(.20f,.47f,.70f) : new Color(.055f,.045f,.05f), shine = wet ? new Color(.56f,.80f,.94f) : new Color(.36f,.30f,.38f);
            for (int k=0;k<(wet ? 26 : 20);k++)
            {
                int cx=rng.Next(64), cy=rng.Next(64), r=wet ? 1+rng.Next(2) : 2+rng.Next(4);
                for (int y=-r;y<=r;y++)
                for (int x=-2*r;x<=2*r;x++)
                {
                    if (x*x/(wet ? 1f : 3.2f)+y*y>r*r+.6f) continue;
                    pixels[m*4096+((cy+y)&63)*64+((cx+x)&63)]= y==r-1 && x<=0 && x>-r ? shine : liquid;
                }
            }
        }
        return pixels;
    }
}
