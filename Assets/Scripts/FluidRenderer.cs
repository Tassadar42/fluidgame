using System;
using UnityEngine;

/// Dispatches FluidRender.compute and produces the final screen image.
/// The world is much larger than the screen, so every field covers only a window around the camera.
/// Windows are snapped to the world grid; textures grow when needed and are never shrunk.
public class FluidRenderer : IDisposable
{
    const int GlowCells = 2, AccStride = 14;
    const int LightIterations = 10;     // light travels 10 cells per frame; the field persists between frames
    const int LightCells = 500000;      // on a grid larger than this there are fewer passes, see Render
    const int FieldMargin = 24;         // cells around the view (refraction, offscreen lava light)
    const int LightMargin = 64;         // cells around the view (offscreen light sources)
    const int Snap = 8;

    readonly ComputeShader cs;
    readonly FluidSim sim;
    readonly Texture2D blockArt;
    ComputeBuffer acc, accGas;
    RenderTexture fluidTex, extraTex, tempTex, flowTex, glowA, glowB, gasTex, lightSrc, lightA, lightB;
    RenderTexture sceneTex;
    public RenderTexture Output;
    readonly int kSplat, kResolve, kResolveGas, kGlow, kBlurH, kBlurV, kLightPrep, kLightStep, kScene, kFinal;
    readonly int[] allKernels;
    Vector2Int lastLightOrigin;
    public Vector4 Storm;      // see Weather.Storm
    public float LineGrid;     // 0..1: grid of cubes on the background (laying belts)
    bool lightValid;

    /// World position of the cursor: the wall of a trough under it is see-through (off the world: none is).
    public Vector2 HoverPos = new Vector2(-1000, -1000);
    public float GlowStrength = 1f;
    public float LightGain = 1.6f;
    public float Ambient = 0.32f;
    public float SkyLight = 1.0f;
    public float Exposure = 1.0f;

    public FluidRenderer(ComputeShader shader, FluidSim sim)
    {
        cs = shader;
        this.sim = sim;
        kSplat = cs.FindKernel("Splat");
        kResolve = cs.FindKernel("ResolveField");
        kResolveGas = cs.FindKernel("ResolveGas");
        kGlow = cs.FindKernel("GlowDown");
        kBlurH = cs.FindKernel("BlurH");
        kBlurV = cs.FindKernel("BlurV");
        kLightPrep = cs.FindKernel("LightPrep");
        kLightStep = cs.FindKernel("LightStep");
        kScene = cs.FindKernel("ScenePass");
        blockArt = MakeBlockArt();
        cs.SetTexture(kScene,"BlockArt",blockArt);
        kFinal = cs.FindKernel("FinalPass");
        allKernels = new[] { kSplat, kResolve, kResolveGas, kGlow, kBlurH, kBlurV, kLightPrep, kLightStep, kScene, kFinal };

        cs.SetInt("GridW", FluidSim.GridW);
        cs.SetInt("GridH", FluidSim.GridH);
        cs.SetInt("CubesW", FluidSim.CubesW);
        cs.SetInt("CubesH", FluidSim.CubesH);
        cs.SetInt("Capacity", FluidSim.Capacity);
        cs.SetFloat("GasRadius", 2.5f);      // gas texels (1 texel = 2 cells)
        cs.SetFloat("GasDensity", 0.045f);
        cs.SetVector("Sight", new Vector2(FluidSim.SightClear, FluidSim.SightEnd));
        cs.SetFloat("LiqLo", 0.6f);
        cs.SetFloat("LiqHi", 1.6f);
        foreach (int k in allKernels)
        {
            cs.SetBuffer(k, "Particles", sim.Particles);
            cs.SetBuffer(k, "Counters", sim.Counters);
            cs.SetBuffer(k, "Mats", sim.Mats);
            cs.SetBuffer(k, "CellMat", sim.CellMat);
            cs.SetBuffer(k, "CellTemp", sim.CellTemp);
            cs.SetBuffer(k, "CellFlags", sim.CellFlags);
            cs.SetBuffer(k, "Wheels", sim.WheelBuf);
            cs.SetBuffer(k, "SkyMax", sim.SkyMax);
            cs.SetBuffer(k, "SkyRaw", sim.SkyRaw);
            cs.SetBuffer(k, "Surface", sim.Surface);
            cs.SetBuffer(k, "WheelTemp", sim.WheelTemp);
            cs.SetBuffer(k, "AirVelR", sim.AirVel);
            cs.SetBuffer(k, "RevealR", sim.Reveal);
        }
    }

    static RenderTexture MakeRT(int w, int h, RenderTextureFormat f)
    {
        var rt = new RenderTexture(w, h, 0, f, RenderTextureReadWrite.Linear)
        {
            enableRandomWrite = true, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
        };
        rt.Create();
        return rt;
    }

    static bool Grow(ref RenderTexture rt, int w, int h, RenderTextureFormat f)
    {
        if (rt != null && rt.width >= w && rt.height >= h) return false;
        int nw = Mathf.Max(w, rt != null ? rt.width : 0), nh = Mathf.Max(h, rt != null ? rt.height : 0);
        if (rt != null) rt.Release();
        rt = MakeRT(nw + 64, nh + 64, f);
        return true;
    }

    static bool GrowBuffer(ref ComputeBuffer b, int count)
    {
        if (b != null && b.count >= count) return false;
        b?.Release();
        b = new ComputeBuffer(count + 4096, 4);
        b.SetData(new int[b.count]);
        return true;
    }

    void EnsureResources(int fieldW, int fieldH, int cellsW, int cellsH, int lightW, int lightH)
    {
        bool changed = false;
        changed |= Grow(ref fluidTex, fieldW, fieldH, RenderTextureFormat.ARGBHalf);
        changed |= Grow(ref extraTex, fieldW, fieldH, RenderTextureFormat.ARGBHalf);
        changed |= Grow(ref tempTex, fieldW, fieldH, RenderTextureFormat.ARGBHalf);
        changed |= Grow(ref flowTex, fieldW, fieldH, RenderTextureFormat.RGHalf);
        changed |= Grow(ref glowA, cellsW / GlowCells, cellsH / GlowCells, RenderTextureFormat.ARGBHalf);
        changed |= Grow(ref glowB, cellsW / GlowCells, cellsH / GlowCells, RenderTextureFormat.ARGBHalf);
        changed |= Grow(ref gasTex, cellsW / 2, cellsH / 2, RenderTextureFormat.RHalf);
        bool lightChanged = Grow(ref lightSrc, lightW, lightH, RenderTextureFormat.ARGBHalf);
        lightChanged |= Grow(ref lightA, lightW, lightH, RenderTextureFormat.ARGBHalf);
        lightChanged |= Grow(ref lightB, lightW, lightH, RenderTextureFormat.ARGBHalf);
        if (lightChanged) lightValid = false;
        changed |= lightChanged;
        changed |= GrowBuffer(ref acc, fluidTex.width * fluidTex.height * AccStride);
        changed |= GrowBuffer(ref accGas, gasTex.width * gasTex.height);
        if (!changed) return;

        foreach (int k in allKernels)
        {
            cs.SetBuffer(k, "Acc", acc);
            cs.SetBuffer(k, "AccGas", accGas);
        }
        cs.SetTexture(kResolveGas, "GasTex", gasTex);
        cs.SetTexture(kResolve, "FluidTex", fluidTex);
        cs.SetTexture(kResolve, "ExtraTex", extraTex);
        cs.SetTexture(kResolve, "TempTex", tempTex);
        cs.SetTexture(kResolve, "FlowTex", flowTex);
        cs.SetTexture(kGlow, "FluidTexR", fluidTex);
        cs.SetTexture(kGlow, "ExtraTexR", extraTex);
        cs.SetTexture(kGlow, "GlowOut", glowA);
        cs.SetTexture(kBlurH, "GlowIn", glowA);
        cs.SetTexture(kBlurH, "GlowOut", glowB);
        cs.SetTexture(kBlurV, "GlowIn", glowB);
        cs.SetTexture(kBlurV, "GlowOut", glowA);
        cs.SetTexture(kLightPrep, "FluidTexR", fluidTex);
        cs.SetTexture(kLightPrep, "ExtraTexR", extraTex);
        cs.SetTexture(kLightPrep, "TempTexR", tempTex);
        cs.SetTexture(kLightPrep, "GasTexR", gasTex);
        cs.SetTexture(kLightPrep, "LightSrc", lightSrc);
        cs.SetTexture(kLightStep, "LightSrcR", lightSrc);
        cs.SetTexture(kScene, "LightTexR", lightA);
        cs.SetTexture(kFinal, "FluidTexR", fluidTex);
        cs.SetTexture(kFinal, "ExtraTexR", extraTex);
        cs.SetTexture(kFinal, "TempTexR", tempTex);
        cs.SetTexture(kFinal, "FlowTexR", flowTex);
        cs.SetTexture(kFinal, "GasTexR", gasTex);
        cs.SetTexture(kFinal, "GlowTexR", glowA);
        cs.SetTexture(kFinal, "LightTexR", lightA);
        cs.SetVector("FieldInv", new Vector2(1f / fluidTex.width, 1f / fluidTex.height));
        cs.SetVector("GasInv", new Vector2(1f / gasTex.width, 1f / gasTex.height));
        cs.SetVector("GlowInv", new Vector2(1f / glowA.width, 1f / glowA.height));
        cs.SetVector("LightInv", new Vector2(1f / lightA.width, 1f / lightA.height));
    }

    static int FloorSnap(float v) => Mathf.FloorToInt(v / Snap) * Snap;
    static int CeilSnap(float v) => Mathf.CeilToInt(v / Snap) * Snap;

    public void Render(Vector2 camPos, float pixelsPerCell, int viewMode, int width, int height, float baseSurface)
    {
        if (Output == null || Output.width != width || Output.height != height)
        {
            if (Output != null) Output.Release();
            if (sceneTex != null) sceneTex.Release();
            Output = MakeRT(width, height, RenderTextureFormat.ARGB32);
            Output.filterMode = FilterMode.Point;
            sceneTex = MakeRT(width, height, RenderTextureFormat.ARGBHalf);
            cs.SetTexture(kScene, "SceneTex", sceneTex);
            cs.SetTexture(kFinal, "SceneTexR", sceneTex);
            cs.SetTexture(kFinal, "Output", Output);
        }
        Vector2 view = new Vector2(width, height) / pixelsPerCell;

        // windows (world cells), snapped so texels stay put while the camera moves
        int fieldScale = pixelsPerCell >= 3f ? 2 : 1;
        var fo = new Vector2Int(FloorSnap(camPos.x - FieldMargin), FloorSnap(camPos.y - FieldMargin));
        int cellsW = CeilSnap(camPos.x + view.x + FieldMargin) - fo.x;
        int cellsH = CeilSnap(camPos.y + view.y + FieldMargin) - fo.y;
        var lo = new Vector2Int(FloorSnap(camPos.x - LightMargin), FloorSnap(camPos.y - LightMargin));
        int lightW = CeilSnap(camPos.x + view.x + LightMargin) - lo.x;
        int lightH = CeilSnap(camPos.y + view.y + LightMargin) - lo.y;
        int fieldW = cellsW * fieldScale, fieldH = cellsH * fieldScale;
        int gasW = cellsW / 2, gasH = cellsH / 2, glowW = cellsW / GlowCells, glowH = cellsH / GlowCells;
        EnsureResources(fieldW, fieldH, cellsW, cellsH, lightW, lightH);

        cs.SetInt("FieldScale", fieldScale);
        cs.SetFloat("LiquidRadius", 1.3f * fieldScale);   // particles are ~0.8 cell apart
        cs.SetInts("FieldOrigin", fo.x, fo.y);
        cs.SetInt("FieldW", fieldW);
        cs.SetInt("FieldH", fieldH);
        cs.SetInt("GasW", gasW);
        cs.SetInt("GasH", gasH);
        cs.SetInt("GlowW", glowW);
        cs.SetInt("GlowH", glowH);
        cs.SetInts("LightOrigin", lo.x, lo.y);
        cs.SetInt("LightW", lightW);
        cs.SetInt("LightH", lightH);
        cs.SetFloat("BaseSurface", baseSurface);
        cs.SetInt("OutW", width);
        cs.SetInt("OutH", height);
        cs.SetInt("ViewMode", viewMode);
        cs.SetInt("WheelCount", sim.Wheels.Count);
        cs.SetFloat("GlowStrength", GlowStrength);
        cs.SetFloat("LightGain", LightGain);
        cs.SetFloat("Ambient", Ambient);
        cs.SetFloat("SkyLight", SkyLight);
        cs.SetFloat("Exposure", Exposure);
        cs.SetFloat("Time", Time.time);
        cs.SetVector("HoverPos", HoverPos);
        cs.SetVector("Storm", Storm);
        cs.SetFloat("LineGrid", LineGrid);
        cs.SetFloat("CloudBase", baseSurface + Weather.CloudBase);
        cs.SetVector("CamPos", camPos);
        cs.SetVector("CamCenter", camPos + view * 0.5f);
        cs.SetFloat("PixelsPerCell", pixelsPerCell);
        sim.Wheels.Upload(sim.WheelBuf, sim.MatTable);

        cs.DispatchIndirect(kSplat, sim.Args, 0);
        GpuTimer.Mark("R:Splat");
        cs.Dispatch(kResolve, (fieldW + 7) / 8, (fieldH + 7) / 8, 1);
        GpuTimer.Mark("R:Resolve");
        cs.Dispatch(kResolveGas, (gasW + 7) / 8, (gasH + 7) / 8, 1);
        cs.Dispatch(kGlow, (glowW + 7) / 8, (glowH + 7) / 8, 1);
        cs.Dispatch(kBlurH, (glowW + 7) / 8, (glowH + 7) / 8, 1);
        cs.Dispatch(kBlurV, (glowW + 7) / 8, (glowH + 7) / 8, 1);
        GpuTimer.Mark("R:Gas+Glow");

        int gx = (lightW + 7) / 8, gy = (lightH + 7) / 8;
        cs.Dispatch(kLightPrep, gx, gy, 1);
        // the light field persists between frames; if the window moved, the first step reads it shifted
        Vector2Int shift = lightValid ? lo - lastLightOrigin : new Vector2Int(1 << 20, 0);
        lastLightOrigin = lo;
        lightValid = true;
        RenderTexture a = lightA, b = lightB;
        // zoomed out the grid is huge and a cell is a pixel or two: slower light is not noticed there
        int passes = Mathf.Clamp(2 * Mathf.RoundToInt(LightIterations * 0.5f * LightCells / (lightW * (float)lightH)), 4, LightIterations);
        for (int i = 0; i < passes; i++)       // even count: the result ends up in lightA
        {
            cs.SetInts("LightShift", i == 0 ? shift.x : 0, i == 0 ? shift.y : 0);
            cs.SetTexture(kLightStep, "LightIn", a);
            cs.SetTexture(kLightStep, "LightOut", b);
            cs.Dispatch(kLightStep, gx, gy, 1);
            (a, b) = (b, a);
        }
        GpuTimer.Mark("R:Light");

        cs.Dispatch(kScene, (width + 7) / 8, (height + 7) / 8, 1);
        GpuTimer.Mark("R:Scene");
        cs.Dispatch(kFinal, (width + 7) / 8, (height + 7) / 8, 1);
        GpuTimer.Mark("R:Final");
    }

    // Wrapped stamps. Each material owns a 64x64 swatch, sampled with point loads.
    Texture2D MakeBlockArt()
    {
        var atlas = new Texture2D(64,64*Mat.Count,TextureFormat.RGBA32,false,true);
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
        for (int m=1;m<Mat.Count;m++)
        {
            bool seam = m==Mat.Copper || m==Mat.Tin || m==Mat.IronVein || m==Mat.Coal;
            bool green = m==Mat.Leaves || m==Mat.Litter;
            bool fine = m==Mat.LooseDirt || m==Mat.Sand || m==Mat.Ash;
            if (!seam && !green && !fine && m!=Mat.Gravel && m!=Mat.BasaltGravel &&
                m!=Mat.CoalLump && m!=Mat.CopperOre && m!=Mat.TinOre && m!=Mat.IronOre && m!=Mat.BronzeScrap) continue;
            Color b = (Color)sim.MatTable[m].color;
            if (m==Mat.Leaves) b = new Color(.21f,.365f,.263f);
            Color shadow = b * (fine ? .95f : .82f);
            for (int i=0;i<4096;i++) pixels[m*4096+i]=shadow;
            var rng = new System.Random(317*m);
            var rows = seam ? vein : fine ? flake : m==Mat.Leaves ? fan : m==Mat.Litter ? twig : chip;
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
        }
        atlas.SetPixels32(pixels);
        atlas.Apply(false,true);
        return atlas;
    }

    public void Dispose()
    {
        UnityEngine.Object.Destroy(blockArt);
        acc?.Release();
        accGas?.Release();
        foreach (var rt in new[] { fluidTex, extraTex, tempTex, flowTex, glowA, glowB, gasTex, lightSrc, lightA, lightB, sceneTex, Output })
            if (rt != null) rt.Release();
    }
}
