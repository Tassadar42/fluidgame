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
    RenderTexture fluidTex, extraTex, tempTex, flowTex, glowA, glowB, lightSrc, lightA, lightB;
    RenderTexture gasRaw, gasTex, gasOld, airTex, airOld;       // the smoothed ones go on from the frame before
    Vector2Int gasOrigin, gasSize;                              // their window then
    double gasAt = -1;                                          // GameClock.Exact then
    const float AirBlend = 0.2f, GasBlend = 0.15f;              // seconds over which they are averaged
    RenderTexture sceneTex;
    public RenderTexture Output;
    readonly int kSplat, kResolve, kResolveGas, kAir, kGas, kGlow, kBlurH, kBlurV, kLightPrep, kLightStep, kScene, kFinal;
    readonly int[] allKernels;
    Vector2Int lastLightOrigin, lastLightSize;
    public Vector4 Storm;      // see Weather.Storm
    public Vector4 Thunder;    // see Weather.Look
    public float LineGrid;     // 0..1: grid of cubes on the background (laying belts)
    bool lightValid;
    int lightToSettle;          // passes still to do at once after the world stopped
    bool stood;
    const int SettlePasses = 120;

    /// Wires, poles and pipes in view (filled anew for every picture) and how strongly they shine through what is in front.
    public readonly System.Collections.Generic.List<BackLine> Back = new System.Collections.Generic.List<BackLine>();
    public float BackOver;
    ComputeBuffer backBuf;
    RenderTexture backTex;
    readonly int kBackClear, kBackLine;
    BackLine[] backUp = new BackLine[256];

    /// World position of the cursor: the wall of a trough under it is see-through (off the world: none is).
    public Vector2 HoverPos = new Vector2(-1000, -1000);
    public float GlowStrength = 1f;
    public float LightGain = 1.6f;
    public float Ambient = 0.32f;
    public float SkyLight = 1.0f;
    public float ShadowFloor = 0.15f;      // share of the sky light left in shadows above the ground
    public float Exposure = 1.0f;

    public FluidRenderer(ComputeShader shader, FluidSim sim)
    {
        cs = shader;
        this.sim = sim;
        kSplat = cs.FindKernel("Splat");
        kResolve = cs.FindKernel("ResolveField");
        kResolveGas = cs.FindKernel("ResolveGas");
        kAir = cs.FindKernel("AirField");
        kGas = cs.FindKernel("GasSmooth");
        kGlow = cs.FindKernel("GlowDown");
        kBlurH = cs.FindKernel("BlurH");
        kBlurV = cs.FindKernel("BlurV");
        kLightPrep = cs.FindKernel("LightPrep");
        kLightStep = cs.FindKernel("LightStep");
        kScene = cs.FindKernel("ScenePass");
        kBackClear = cs.FindKernel("BackClearK");
        kBackLine = cs.FindKernel("BackLineK");
        blockArt = BlockArt.Atlas(sim.MatTable);
        cs.SetTexture(kScene,"BlockArt",blockArt);
        kFinal = cs.FindKernel("FinalPass");
        allKernels = new[] { kSplat, kResolve, kResolveGas, kAir, kGas, kGlow, kBlurH, kBlurV, kLightPrep, kLightStep, kScene, kFinal };

        cs.SetInt("GridW", FluidSim.GridW);
        cs.SetInt("GridH", FluidSim.GridH);
        cs.SetInt("CubesW", FluidSim.CubesW);
        cs.SetInt("CubesH", FluidSim.CubesH);
        cs.SetInt("Capacity", FluidSim.Capacity);
        cs.SetFloat("GasRadius", 2.5f);      // gas texels (1 texel = 2 cells)
        cs.SetFloat("GasDensity", 0.045f);
        cs.SetFloat("LiqLo", 0.6f);
        cs.SetFloat("LiqHi", 1.6f);
        foreach (int k in allKernels)
        {
            cs.SetBuffer(k, "Particles", sim.Particles);
            cs.SetBuffer(k, "Counters", sim.Counters);
            cs.SetBuffer(k, "Mats", sim.Mats);
            cs.SetBuffer(k, "CellMat", sim.CellMat);
            cs.SetBuffer(k, "CellTemp", sim.CellTemp);
            cs.SetBuffer(k, "Flux", sim.Flux);
            cs.SetBuffer(k, "CellFlags", sim.CellFlags);
            cs.SetBuffer(k, "Wheels", sim.WheelBuf);
            cs.SetBuffer(k, "SkyMax", sim.SkyMax);
            cs.SetBuffer(k, "SkyRaw", sim.SkyRaw);
            cs.SetBuffer(k, "Surface", sim.Surface);
            cs.SetBuffer(k, "WheelTemp", sim.WheelTemp);
            cs.SetBuffer(k, "AirVelR", sim.AirVel);
            cs.SetBuffer(k, "AirPartR", sim.AirPart);
            cs.SetBuffer(k, "RevealR", sim.Reveal);
        }
    }

    /// The light of the last picture: one texel per unit of the world from LightOrigin on (tests).
    public RenderTexture LightTex => lightA;
    public Vector2Int LightOrigin => lastLightOrigin;
    public Vector2Int LightSize => lastLightSize;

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
        changed |= Grow(ref gasRaw, cellsW / 2, cellsH / 2, RenderTextureFormat.ARGBHalf);
        bool lightChanged = Grow(ref lightSrc, lightW, lightH, RenderTextureFormat.ARGBHalf);
        var lit = lightA;
        if (lightA == null || lightA.width < lightW || lightA.height < lightH)      // zoomed out: the light goes on from what there was
        {
            lightA = null;
            lightChanged |= Grow(ref lightA, Mathf.Max(lightW, lit != null ? lit.width : 0), Mathf.Max(lightH, lit != null ? lit.height : 0), RenderTextureFormat.ARGBHalf);
            if (lit != null) { Graphics.CopyTexture(lit, 0, 0, 0, 0, lit.width, lit.height, lightA, 0, 0, 0, 0); lit.Release(); }
        }
        lightChanged |= Grow(ref lightB, lightW, lightH, RenderTextureFormat.ARGBHalf);
        changed |= lightChanged;
        changed |= GrowBuffer(ref acc, fluidTex.width * fluidTex.height * AccStride);
        changed |= GrowBuffer(ref accGas, gasRaw.width * gasRaw.height * 4);
        if (!changed) return;

        foreach (int k in allKernels)
        {
            cs.SetBuffer(k, "Acc", acc);
            cs.SetBuffer(k, "AccGas", accGas);
        }
        cs.SetTexture(kResolveGas, "GasRaw", gasRaw);
        cs.SetTexture(kGas, "GasRawR", gasRaw);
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
        cs.SetTexture(kLightPrep, "LightSrc", lightSrc);
        cs.SetTexture(kLightStep, "LightSrcR", lightSrc);
        cs.SetTexture(kScene, "LightTexR", lightA);
        cs.SetTexture(kFinal, "FluidTexR", fluidTex);
        cs.SetTexture(kFinal, "ExtraTexR", extraTex);
        cs.SetTexture(kFinal, "TempTexR", tempTex);
        cs.SetTexture(kFinal, "FlowTexR", flowTex);
        cs.SetTexture(kFinal, "GlowTexR", glowA);
        cs.SetTexture(kFinal, "LightTexR", lightA);
        cs.SetVector("FieldInv", new Vector2(1f / fluidTex.width, 1f / fluidTex.height));
        cs.SetVector("GlowInv", new Vector2(1f / glowA.width, 1f / glowA.height));
        cs.SetVector("LightInv", new Vector2(1f / lightA.width, 1f / lightA.height));
    }

    /// Air and steam averaged over neighbours and a little time (AirField, GasSmooth). Without a tick since the last picture
    /// they stay as they are; another world or a jump in time starts them anew.
    void SmoothGas(Vector2Int origin, int w, int h)
    {
        (gasTex, gasOld) = (gasOld, gasTex);
        (airTex, airOld) = (airOld, airTex);
        Grow(ref gasTex, w, h, RenderTextureFormat.ARGBHalf);
        Grow(ref airTex, w, h, RenderTextureFormat.ARGBHalf);
        double passed = GameClock.Exact - gasAt;
        bool goesOn = gasOld != null && passed >= 0 && passed < 0.5;
        float dt = goesOn ? (float)passed : 0f;
        var shift = goesOn ? (origin - gasOrigin) / 2 : Vector2Int.zero;       // both snapped to whole cubes
        cs.SetInts("GasShift", shift.x, shift.y);
        cs.SetInts("GasOldSize", goesOn ? gasSize.x : 0, goesOn ? gasSize.y : 0);
        cs.SetVector("GasOldInv", goesOn ? new Vector2(1f / gasOld.width, 1f / gasOld.height) : Vector2.one);
        cs.SetVector("GasInv", new Vector2(1f / gasTex.width, 1f / gasTex.height));
        cs.SetFloat("AirMix", 1f - Mathf.Exp(-dt / AirBlend));
        cs.SetFloat("GasMix", 1f - Mathf.Exp(-dt / GasBlend));
        cs.SetFloat("GasStep", dt);
        gasOrigin = origin;
        gasSize = new Vector2Int(w, h);
        gasAt = GameClock.Exact;

        cs.SetTexture(kAir, "AirTex", airTex);
        cs.SetTexture(kAir, "AirOldR", goesOn ? airOld : (Texture)Texture2D.blackTexture);
        cs.Dispatch(kAir, (w + 7) / 8, (h + 7) / 8, 1);
        cs.SetTexture(kGas, "GasTex", gasTex);
        cs.SetTexture(kGas, "GasOldR", goesOn ? gasOld : (Texture)Texture2D.blackTexture);
        cs.SetTexture(kGas, "AirTexR", airTex);
        cs.Dispatch(kGas, (w + 7) / 8, (h + 7) / 8, 1);
        cs.SetTexture(kLightPrep, "GasTexR", gasTex);
        cs.SetTexture(kFinal, "GasTexR", gasTex);
        cs.SetTexture(kFinal, "AirTexR", airTex);
    }

    static int FloorSnap(float v) => Mathf.FloorToInt(v / Snap) * Snap;
    static int CeilSnap(float v) => Mathf.CeilToInt(v / Snap) * Snap;

    public void Render(Vector2 camPos, float pixelsPerCell, int viewMode, int width, int height, float baseSurface)
    {
        if (Output == null || Output.width != width || Output.height != height)
        {
            if (Output != null) Output.Release();
            if (sceneTex != null) sceneTex.Release();
            if (backTex != null) backTex.Release();
            Output = MakeRT(width, height, RenderTextureFormat.ARGB32);
            Output.filterMode = FilterMode.Point;
            sceneTex = MakeRT(width, height, RenderTextureFormat.ARGBHalf);
            cs.SetTexture(kScene, "SceneTex", sceneTex);
            cs.SetTexture(kFinal, "SceneTexR", sceneTex);
            cs.SetTexture(kFinal, "Output", Output);
            backTex = MakeRT(width, height, RenderTextureFormat.ARGB32);
            foreach (int k in new[] { kBackClear, kBackLine }) cs.SetTexture(k, "BackTex", backTex);
            foreach (int k in new[] { kScene, kFinal }) cs.SetTexture(k, "BackTexR", backTex);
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
        cs.SetInt("Reactors", sim.Fission > 0.5f ? 1 : 0);
        cs.SetInt("WheelCount", sim.Wheels.Count);
        cs.SetFloat("GlowStrength", GlowStrength);
        cs.SetFloat("LightGain", LightGain);
        cs.SetFloat("Ambient", Ambient);
        cs.SetFloat("SkyLight", SkyLight);
        cs.SetFloat("ShadowFloor", ShadowFloor);
        cs.SetFloat("Exposure", Exposure);
        cs.SetFloat("Time", GameClock.Look);
        cs.SetFloat("SkyTime", GameClock.Now);
        cs.SetVector("HoverPos", HoverPos);
        cs.SetVector("Storm", Storm);
        cs.SetVector("Thunder", Thunder);
        cs.SetFloat("LineGrid", LineGrid);
        cs.SetFloat("CloudBase", baseSurface + Weather.CloudBase);
        cs.SetVector("CamPos", camPos);
        cs.SetVector("CamCenter", camPos + view * 0.5f);
        cs.SetFloat("PixelsPerCell", pixelsPerCell);

        cs.DispatchIndirect(kSplat, sim.Args, 0);
        GpuTimer.Mark("R:Splat");
        cs.Dispatch(kResolve, (fieldW + 7) / 8, (fieldH + 7) / 8, 1);
        GpuTimer.Mark("R:Resolve");
        cs.Dispatch(kResolveGas, (gasW + 7) / 8, (gasH + 7) / 8, 1);
        SmoothGas(fo, gasW, gasH);
        cs.Dispatch(kGlow, (glowW + 7) / 8, (glowH + 7) / 8, 1);
        cs.Dispatch(kBlurH, (glowW + 7) / 8, (glowH + 7) / 8, 1);
        cs.Dispatch(kBlurV, (glowW + 7) / 8, (glowH + 7) / 8, 1);
        GpuTimer.Mark("R:Gas+Glow");

        int gx = (lightW + 7) / 8, gy = (lightH + 7) / 8;
        cs.Dispatch(kLightPrep, gx, gy, 1);
        // the light field persists between frames; if the window moved, the first step reads it shifted
        // and a cell that was not in it takes the light of the sky from the map of the whole world (SunOf)
        Vector2Int shift = lightValid ? lo - lastLightOrigin : new Vector2Int(1 << 20, 0);
        var old = lightValid ? lastLightSize : Vector2Int.one;
        lastLightOrigin = lo;
        lastLightSize = new Vector2Int(lightW, lightH);
        lightValid = true;
        RenderTexture a = lightA, b = lightB;
        // zoomed out the grid is huge and a cell is a pixel or two: slower light is not noticed there
        int passes = Mathf.Clamp(2 * Mathf.RoundToInt(LightIterations * 0.5f * LightCells / (lightW * (float)lightH)), 4, LightIterations);
        // shadows of what has just moved are still on their way down: in a pause they arrive at once and then stand still
        if (GameClock.Paused && !stood) lightToSettle = lightW + lightH;
        stood = GameClock.Paused;
        if (!stood) lightToSettle = 0;
        if (lightToSettle > 0) { passes = SettlePasses; lightToSettle -= passes; }
        for (int i = 0; i < passes; i++)       // even count: the result ends up in lightA
        {
            cs.SetInts("LightShift", i == 0 ? shift.x : 0, i == 0 ? shift.y : 0);
            cs.SetInts("PrevSize", i == 0 ? old.x : 0, i == 0 ? old.y : 0);
            cs.SetTexture(kLightStep, "LightIn", a);
            cs.SetTexture(kLightStep, "LightOut", b);
            cs.Dispatch(kLightStep, gx, gy, 1);
            (a, b) = (b, a);
        }
        GpuTimer.Mark("R:Light");

        DrawBack(pixelsPerCell, width, height);
        cs.Dispatch(kScene, (width + 7) / 8, (height + 7) / 8, 1);
        GpuTimer.Mark("R:Scene");
        cs.Dispatch(kFinal, (width + 7) / 8, (height + 7) / 8, 1);
        GpuTimer.Mark("R:Final");
    }

    /// Layer by layer; lines of about the same length go in one dispatch.
    void DrawBack(float ppc, int width, int height)
    {
        int n = Back.Count;
        cs.SetInt("BackOn", n);
        cs.SetFloat("BackOver", n > 0 ? BackOver : 0f);
        if (n == 0) return;
        if (backUp.Length < n) backUp = new BackLine[n * 2];
        if (backBuf == null || backBuf.count < backUp.Length)
        {
            backBuf?.Release();
            backBuf = new ComputeBuffer(backUp.Length, 48);
            cs.SetBuffer(kBackLine, "BackLines", backBuf);
        }
        int Samples(in BackLine l) { float w = Mathf.Max(1f, l.shape.x * ppc); return (int)l.shape.w * (w < 1.6f ? 1 : Mathf.CeilToInt(w * 1.42f)); }
        for (int i = 0; i < n; i++)
        {
            var l = Back[i];
            l.shape.w = Mathf.Ceil((new Vector2(l.ends.z - l.ends.x, l.ends.w - l.ends.y).magnitude + 4f * l.shape.y) * ppc * 1.42f) + 1f;
            Back[i] = l;
        }
        Back.Sort((a, b) => a.shape.z != b.shape.z ? a.shape.z.CompareTo(b.shape.z) : Samples(b).CompareTo(Samples(a)));
        Back.CopyTo(backUp);
        backBuf.SetData(backUp, 0, 0, n);
        cs.Dispatch(kBackClear, (width + 7) / 8, (height + 7) / 8, 1);
        for (int i = 0; i < n;)
        {
            int most = Samples(backUp[i]), j = i + 1;
            while (j < n && backUp[j].shape.z == backUp[i].shape.z && Samples(backUp[j]) * 2 > most) j++;
            cs.SetInt("BackFirst", i);
            cs.Dispatch(kBackLine, Mathf.Min(65535, (most + 63) / 64), j - i, 1);
            i = j;
        }
        GpuTimer.Mark("R:Back");
    }

    public void Dispose()
    {
        UnityEngine.Object.Destroy(blockArt);
        acc?.Release();
        accGas?.Release();
        backBuf?.Release();
        if (backTex != null) backTex.Release();
        foreach (var rt in new[] { fluidTex, extraTex, tempTex, flowTex, glowA, glowB, gasRaw, gasTex, gasOld, airTex, airOld, lightSrc, lightA, lightB, sceneTex, Output })
            if (rt != null) rt.Release();
    }
}
