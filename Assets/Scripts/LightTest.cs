using UnityEngine;
using UnityEngine.Rendering;

/// -lighttest: the light must be right on the first picture after the camera has moved, not grow into it. `zoom` and `pan`
/// are the shares of half-lit cells that still differ from the settled light; `roof` is the light under a roof before,
/// after it was put up and after it was taken away (1 = open sky).
public partial class SandboxApp
{
    bool lightTest;
    int lightStage, lightWait;
    Vector2 lightAt;
    float[] lightFirst;
    string lightLog = "";
    const float LightNear = 4f, LightFar = 1.5f;

    void LightTest(float t)
    {
        if (t < 2f || lightWait-- > 0) return;
        switch (lightStage++)
        {
            case 0:
                lightAt = Forest();
                LookAt(lightAt, LightNear);
                lightWait = 90;
                return;
            case 1: LookAt(lightAt, LightFar); return;
            case 2: ReadLight(l => lightFirst = l); lightWait = 90; return;
            case 3: ReadLight(l => Compare("zoom", l)); lightWait = 10; return;
            case 4: LookAt(lightAt - new Vector2(1200, 0), 3f); lightWait = 90; return;
            case int s when s < 25: camPos += new Vector2(40, 0); return;
            case 25: ReadLight(l => lightFirst = l); lightWait = 90; return;
            case 26: ReadLight(l => Compare("pan", l)); lightWait = 10; return;
            case 27: LookAt(lightAt + new Vector2(0, 60), 3f); lightWait = 90; return;
            case 28: RoofLight(); lightWait = 10; return;
            case 29: Roof(Mat.Stone); lightWait = 240; return;
            case 30: RoofLight(); lightWait = 10; return;
            case 31: Roof(0); lightWait = 240; return;
            case 32: RoofLight(); lightWait = 10; return;
            case 33: lightLog += " done"; return;
        }
    }

    /// The thickest forest within reach of the start.
    Vector2 Forest()
    {
        const int C = FluidSim.Cube, bin = 64;
        int best = 0, at = FluidSim.CubesW / 2;
        for (int x0 = FluidSim.CubesW / 4; x0 < FluidSim.CubesW * 3 / 4; x0 += bin)
        {
            int n = 0;
            for (int x = x0; x < x0 + bin; x++)
                for (int y = ScenePresets.World.surface[x * C] / C; y < ScenePresets.World.surface[x * C] / C + 40; y++)
                    if (ScenePresets.World.mats[y * FluidSim.CubesW + x] == Mat.Leaves) n++;
            if (n > best) { best = n; at = x0 + bin / 2; }
        }
        return new Vector2(at * C, ScenePresets.World.surface[at * C] + 30);
    }

    RectInt RoofArea => new RectInt((int)lightAt.x - 80, (int)lightAt.y + 90, 160, 8);
    void Roof(int mat) => sim.FillRect(RoofArea, mat);

    void ReadLight(System.Action<float[]> done)
    {
        var size = render.LightSize;
        AsyncGPUReadback.Request(render.LightTex, 0, 0, size.x, 0, size.y, 0, 1, TextureFormat.RGBAFloat, r =>
        {
            if (r.hasError) { lightLog += " error"; return; }
            var px = r.GetData<Color>();
            var l = new float[px.Length];
            for (int i = 0; i < l.Length; i++) l[i] = px[i].g / (0.88f * render.SkyLight * render.LightGain);
            done(l);
        });
    }

    void Compare(string name, float[] settled)
    {
        int half = 0, wrong = 0, edge = 0;
        var size = render.LightSize;
        for (int i = 0; i < settled.Length; i++)
        {
            if (settled[i] < 0.03f || settled[i] > 0.97f) continue;
            half++;
            if (lightFirst != null && lightFirst.Length == settled.Length && Mathf.Abs(lightFirst[i] - settled[i]) > 0.05f)
            {
                // the margin around the picture is not seen: light from beyond it arrives there last
                int x = i % size.x, y = i / size.x;
                if (Mathf.Min(Mathf.Min(x, y), Mathf.Min(size.x - x, size.y - y)) < 60) edge++;
                else wrong++;
            }
        }
        lightLog += $" {name}={100f * wrong / Mathf.Max(1, half):0.0}%/{half} edge={edge}";
    }

    void RoofLight()
    {
        var origin = render.LightOrigin; var size = render.LightSize;
        ReadLight(l =>
        {
            float sum = 0; int n = 0;
            for (int y = RoofArea.yMin - 30; y < RoofArea.yMin - 10; y++)
                for (int x = RoofArea.xMin + 60; x < RoofArea.xMax - 60; x++, n++)
                    sum += l[(y - origin.y) * size.x + x - origin.x];
            lightLog += $" roof={sum / n:0.00}";
        });
    }
}
