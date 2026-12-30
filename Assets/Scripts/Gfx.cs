using System.Collections.Generic;
using UnityEngine;

/// Immediate-mode drawing helpers for OnGUI overlays in world space (y up) and screen space (GUI, y down),
/// plus small debris particles flying off hit blocks.
public static class Gfx
{
    /// Turns what is drawn next about a point. GUIUtility.RotateAroundPivot takes the point in pixels: wrong on scaled panels.
    public static void Rotate(float degrees, Vector2 pivot) =>
        Ui.Matrix = Ui.Matrix * Matrix4x4.TRS(pivot, Quaternion.Euler(0, 0, degrees), Vector3.one) * Matrix4x4.Translate(-pivot);

    public static void FlowArrow(Vector2 center,Vector2 direction,float length,Color tint,bool filtered=false)
    {
        var matrix = Ui.Matrix;
        var color = GUI.color;
        Gfx.Rotate(Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg,center);
        GUI.color = color*tint;
        GUI.DrawTexture(new Rect(center.x-length*.5f,center.y-length*.5f,length,length),
            filtered ? ToolIcons.FilterArrow : ToolIcons.FlowArrow);
        GUI.color = color;
        Ui.Matrix = matrix;
    }

    public static Vector2 Cam;      // world position of the screen's bottom-left corner
    public static float Ppc = 1f;   // pixels per world unit

    public static void SetView(Vector2 camPos, float ppc) { Cam = camPos; Ppc = ppc; }

    public static Vector2 ToGui(Vector2 w) => new Vector2((w.x - Cam.x) * Ppc, Screen.height - (w.y - Cam.y) * Ppc);

    /// World rectangle (x0, y0 bottom-left) to a GUI rect.
    public static Rect WorldRect(float x0, float y0, float x1, float y1)
    {
        var a = ToGui(new Vector2(x0, y1));
        return new Rect(a.x, a.y, (x1 - x0) * Ppc, (y1 - y0) * Ppc);
    }

    public static Rect CubeRect(int cx, int cy, int n = 1) =>
        WorldRect(cx * FluidSim.Cube, cy * FluidSim.Cube, (cx + n) * FluidSim.Cube, (cy + n) * FluidSim.Cube);

    public static void Fill(Rect r, Color c)
    {
        var prev = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = prev;
    }

    public static void Frame(Rect r, Color c, float t = 1f)
    {
        Fill(new Rect(r.x, r.y, r.width, t), c);
        Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
        Fill(new Rect(r.x, r.y, t, r.height), c);
        Fill(new Rect(r.xMax - t, r.y, t, r.height), c);
    }

    /// Line between two GUI points.
    public static void Line(Vector2 a, Vector2 b, float width, Color c)
    {
        var d = b - a;
        float len = d.magnitude;
        if (len < 0.01f) return;
        var m = Ui.Matrix;
        Gfx.Rotate(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
        Fill(new Rect(a.x, a.y - width * 0.5f, len, width), c);
        Ui.Matrix = m;
    }

    public static void WorldLine(Vector2 a, Vector2 b, float widthUnits, Color c) =>
        Line(ToGui(a), ToGui(b), Mathf.Max(1f, widthUnits * Ppc), c);

    public static void Ring(Vector2 center, float radius, float widthUnits, Color c)
    {
        const int Sides = 40;
        for (int k = 0; k < Sides; k++) WorldLine(center + Turn(k) * radius, center + Turn(k + 1) * radius, widthUnits, c);
        static Vector2 Turn(int k) => new Vector2(Mathf.Cos(k * Mathf.PI * 2f / Sides), Mathf.Sin(k * Mathf.PI * 2f / Sides));
    }

    public static void Rotor(Vector2 world, float diameter, float degrees, Texture2D sprite)
    {
        var pivot = ToGui(world);
        float side = diameter * Ppc;
        var old = Ui.Matrix;
        Gfx.Rotate(degrees,pivot);
        GUI.DrawTexture(new Rect(pivot.x-side/2,pivot.y-side/2,side,side),sprite);
        Ui.Matrix = old;
    }

    public static Color Shade(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

    // ------------------------------------------------------------ debris
    struct Bit { public Vector2 p, v; public Color c; public float life, size; public bool free; }
    static readonly List<Bit> bits = new List<Bit>();

    /// Chips flying off a hit point (world units).
    public static void Debris(Vector2 world, Color c, int n, float speed = 22f)
    {
        for (int i = 0; i < n && bits.Count < 400; i++)
        {
            float a = Random.Range(0.15f, 2.99f);
            float s = speed * Random.Range(0.4f, 1.1f);
            var col = Color.Lerp(c, Color.black, Random.Range(0f, 0.35f));
            col.a = 1f;
            bits.Add(new Bit { p = world, v = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * s, c = col, life = Random.Range(0.35f, 0.7f), size = Random.Range(0.4f, 0.9f), free = GameClock.Paused });
        }
    }

    /// In a pause chips hang in the air, except those the player knocks off meanwhile.
    public static void UpdateDebris(float dt)
    {
        for (int i = bits.Count - 1; i >= 0; i--)
        {
            var b = bits[i];
            if (GameClock.Paused && !b.free) continue;
            b.life -= dt;
            if (b.life <= 0) { bits.RemoveAt(i); continue; }
            b.v.y -= 70f * dt;
            b.p += b.v * dt;
            bits[i] = b;
        }
    }

    public static void DrawDebris()
    {
        foreach (var b in bits)
        {
            var g = ToGui(b.p);
            float s = Mathf.Max(2f, b.size * Ppc);
            var c = b.c;
            c.a = Mathf.Clamp01(b.life * 4f);
            Fill(new Rect(g.x - s * 0.5f, g.y - s * 0.5f, s, s), c);
        }
    }
}

// Fixed parts are baked once per material in local world units. Transparent cutouts
// keep the real belts, charge indicators, molten metal and inventory visible.
public static class WorkshopArt
{
    static readonly Dictionary<(MachineKind, int), Texture2D> skins = new Dictionary<(MachineKind, int), Texture2D>();
    static readonly Color Ink = new Color32(22,30,43,255), Iron = new Color32(66,82,106,255),
        Edge = new Color32(155,173,187,255), Rust = new Color32(186,88,37,255),
        Light = new Color32(255,194,84,255), Glass = new Color32(74,111,124,255);

    sealed class Plate
    {
        const int Scale = 5;
        readonly int w, h;
        readonly Color32[] color;
        public Plate(int width, int height)
        {
            w = width * Scale; h = height * Scale;
            color = new Color32[w * h];
        }

        public void Rect(float x, float y, float right, float top, Color c)
        {
            int a = Mathf.Max(0, Mathf.RoundToInt(x * Scale)), b = Mathf.Min(w, Mathf.RoundToInt(right * Scale));
            int low = Mathf.Max(0, Mathf.RoundToInt(y * Scale)), high = Mathf.Min(h, Mathf.RoundToInt(top * Scale));
            Color32 value = c;
            for (int j = low; j < high; j++)
                for (int i = a; i < b; i++) color[j*w+i] = value;
        }

        public void Panel(float x, float y, float right, float top, Color c)
        {
            Rect(x,y,right,top,Ink);
            Rect(x+0.18f,y+0.2f,right-0.18f,top-0.18f,c);
            if (top-y>2 && right-x>2)
            {
                Rect(x+0.2f,y+0.4f,right-0.2f,y+(top-y)*0.29f,Gfx.Shade(c,0.83f));
                Rect(x+0.2f,y+0.48f,x+0.52f,top-0.4f,Color.Lerp(c,Edge,0.26f));
                Rect(right-0.68f,y+0.4f,right-0.2f,top-0.4f,Gfx.Shade(c,0.73f));
            }
            Rect(x+0.2f,top-0.42f,right-0.2f,top-0.2f,Color.Lerp(c,Edge,0.55f));
            Rect(x+0.2f,y+0.2f,right-0.2f,y+0.48f,Gfx.Shade(c,0.60f));
        }

        public void Beam(float x, float y, float right, float top, float half, Color c)
        {
            int count = Mathf.CeilToInt(Mathf.Max(Mathf.Abs(right-x), Mathf.Abs(top-y)) * Scale);
            for (int i=0; i<=count; i++)
            {
                float u = (float)i / Mathf.Max(1,count);
                float a = Mathf.Lerp(x,right,u), b = Mathf.Lerp(y,top,u);
                Rect(a-half,b-half,a+half,b+half,c);
            }
        }

        public void Bolt(float x, float y)
        {
            Rect(x-0.52f,y-0.52f,x+0.52f,y+0.52f,Ink);
            Rect(x-0.34f,y-0.20f,x+0.27f,y+0.36f,Edge);
        }

        public Texture2D Finish()
        {
            var t = new Texture2D(w,h,TextureFormat.RGBA32,true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(color);
            t.Apply(true, true);
            return t;
        }
    }

    static readonly Dictionary<(int,int),Texture2D> frames = new Dictionary<(int,int),Texture2D>();
    static readonly Texture2D[] bits = new Texture2D[6];

    /// `shaft`: its width, cubes.
    public static Texture2D DrillFrame(int mat,Color material,int shaft)
    {
        if (frames.TryGetValue((mat,shaft),out var t)) return t;
        int w = 2*shaft+4; float c = w*.5f;
        var p = new Plate(w,20);
        Color trim = mat==Mat.Wood ? new Color32(161,94,49,255) : Color.Lerp(material,Edge,.26f);
        for (int i=0;i<2;i++)
        {
            float x = i*(w-2), sign = 1-i*2;
            p.Beam(x+1,4,x+1+sign*3,8,.57f,Ink);
            p.Beam(x+1,4,x+1+sign*3,8,.33f,Rust);
            p.Panel(x,0,x+2,20,trim);
            p.Rect(x+.4f,1,x+.75f,19,Gfx.Shade(trim,1.28f));
            p.Panel(x,0,x+2,1.8f,Iron);
            p.Panel(x,18,x+2,20,Iron);
            p.Bolt(x+1,19);
            p.Bolt(x+1,1);
            for(int k=0;k<3;k++) p.Rect(x+.2f,11+2*k,x+1.8f,11.55f+2*k,Iron);
        }
        p.Panel(0,8,w,10,trim);
        p.Panel(2,7,w-2,8.6f,Iron);
        p.Panel(c-2,6.2f,c+2,9.6f,Ink);
        for(int k=0;k<5;k++) p.Rect(c-1.4f+k*.6f,6.8f,c-1+k*.6f,9,Edge);
        p.Panel(c-2.4f,6,c-1.4f,9.7f,Rust);
        p.Panel(c+1.4f,6,c+2.4f,9.7f,Rust);
        p.Bolt(1,9); p.Bolt(w-1,9);
        for(int i=-1;i<=1 && shaft>4;i+=2)      // two motors help the winch of the big one
        {
            p.Panel(c+i*7-2.4f,6.4f,c+i*7+2.4f,9.4f,Rust);
            p.Panel(c+i*7-1.7f,7,c+i*7+1.7f,8.8f,Ink);
            for(int k=0;k<4;k++) p.Rect(c+i*7-1.35f+k*.75f,7.2f,c+i*7-1f+k*.75f,8.6f,Edge);
        }
        return frames[(mat,shaft)]=p.Finish();
    }

    public static Texture2D DrillBit(int phase)
    {
        if (bits[phase]!=null) return bits[phase];
        var p = new Plate(14,12);
        p.Panel(4,9,10,12,Iron);
        p.Panel(1,6,13,10.5f,Rust);
        p.Panel(0,5,14,7,Iron);
        p.Bolt(2,8.7f); p.Bolt(12,8.7f);
        p.Rect(3.4f,7.5f,10.6f,9.7f,Ink);
        for(int k=0;k<3;k++) p.Beam(4+k*2.3f,8,4.9f+k*2.3f,9.3f,.42f,Light);
        for(int k=0;k<3;k++)
        {
            float x=1+4*k, y=k==1 ? 0 : .8f;
            p.Panel(x,y+1,x+4,5.6f,Iron);
            p.Panel(x+.7f,y,x+3.3f,y+1.8f,Edge);
            for(int j=0;j<3;j++)
            {
                float h=y+1.6f+j*1.36f;
                float dx=Mathf.Repeat(phase*.6f+j*1.1f,3.4f);
                p.Beam(x+.3f+dx,h,x+.96f+dx,h+.8f,.27f,Edge);
            }
        }
        return bits[phase]=p.Finish();
    }

    public static Texture2D Skin(MachineKind kind, int mat, Color material)
    {
        if (skins.TryGetValue((kind,mat),out var texture)) return texture;
        var size = MachineSystem.CubesOf(kind) * FluidSim.Cube;
        int w = size.x, h = size.y;
        var p = new Plate(w,h);
        Color trim = mat == Mat.Wood ? new Color32(161,94,49,255) : Color.Lerp(material,Edge,0.26f);
        Color low = Color.Lerp(trim,Ink,0.45f);
        if (kind == MachineKind.Storage || kind == MachineKind.Launcher)
        {
            bool depot = kind == MachineKind.Storage;
            float roof = MachineSystem.StorageH * MachineSystem.TileUnits;
            p.Panel(0,0,w,roof,low);
            p.Panel(0,0,w,2.6f,Iron);
            p.Panel(0,2.6f,w,6.6f,trim);
            p.Panel(6,6,w-6,roof-6,Iron);
            p.Rect(7,7,w-7,roof-7,Ink);
            for (int side=0; side<2; side++)
            {
                float x = side == 0 ? 0 : w-6;
                p.Panel(x,1,x+6,roof-4,trim);
                p.Panel(x+1,5,x+5,roof-7,low);
                for (int j=0; j<5; j++) p.Rect(x+1.6f,9+j*2,x+4.4f,9.8f+j*2,Ink);
                for (int j=0; j<2; j++)
                {
                    float y = j == 0 ? 1 : roof-8;
                    p.Panel(x,y,x+6,y+3,Iron);
                    p.Bolt(x+3,y+1.5f);
                }
            }
            if (depot)
            {
                // Recessed rolling shutter and pair of folding door braces behind the stock.
                for (int j=0;j<8;j++)
                {
                    int y=8+j*2;
                    p.Rect(8,y,40,y+1.8f,Color.Lerp(Ink,Iron,0.46f-0.027f*j));
                    p.Rect(8,y+1.5f,40,y+1.8f,Color.Lerp(Ink,Iron,0.57f));
                }
                for (int x=8; x<=24; x+=16)
                {
                    p.Beam(x+1,9,x+15,23,0.59f,Ink);
                    p.Beam(x+1,9,x+15,23,0.32f,low);
                    p.Beam(x+1,23,x+15,9,0.58f,Ink);
                    p.Beam(x+1,23,x+15,9,0.32f,low);
                    p.Bolt(x+8,16);
                }
                p.Panel(23.3f,7.5f,24.7f,24.5f,Iron);
                p.Rect(22,14.6f,26,17.4f,Ink);
                p.Rect(22.6f,15.2f,25.4f,16.8f,Rust);
                // Clerestory glazing above the cargo door.
                for (int x=6;x<w-6;x+=6)
                {
                    p.Panel(x,roof-7,x+6,roof-2,Glass);
                    p.Beam(x+1,roof-5.8f,x+3,roof-3.8f,0.23f,Edge);
                }
                p.Panel(0,roof-2.6f,w,roof,Iron);
                for (int x=2;x<w;x+=5) p.Rect(x,roof-2.3f,x+0.44f,roof-0.4f,Ink);
                for (int x=8;x<w-8;x+=4) p.Beam(x,3,x+2,5,0.44f,Rust);
                p.Panel(w/2-4,roof-8,w/2+4,roof-5,Ink);
                p.Rect(w/2-2,roof-7,w/2+2,roof-6,Light);
            }
            else
            {
                p.Panel(0,roof-5,w,roof,Iron);
                // Stacked accelerators and breech behind the variable charge lights.
                p.Rect(w/2-4,roof-7,w/2+4,h,Ink);
                p.Panel(w/2-9,roof-7,w/2+9,roof+1,Iron);
                for (int side=0;side<2;side++)
                {
                    float x = side == 0 ? 3 : w-15;
                    p.Panel(x,roof-6,x+12,roof-1,low);
                    for (int k=1;k<5;k++) p.Rect(x+2*k,roof-5,x+2*k+1,roof-2,Rust);
                    float rail = side==0 ? w/2-8 : w/2+4;
                    p.Rect(rail,roof,rail+4,h,Iron);
                    p.Rect(rail+1,roof,rail+1.7f,h,Edge);
                    p.Panel(rail,roof,rail+4,roof+6,trim);
                    float foot = side==0 ? 7 : w-7, shoulder=side==0 ? w/2-8 : w/2+8;
                    p.Beam(foot,roof,shoulder,roof+14,0.9f,Ink);
                    p.Beam(foot,roof,shoulder,roof+14,0.54f,trim);
                    p.Panel(rail-0.6f,h-1.6f,rail+4.6f,h,Edge);
                }
                for (int k=0;k<7;k++)
                {
                    float y = Mathf.Lerp(roof+2,h-2.6f,k/6f);
                    p.Panel(w/2-9,y-1.5f,w/2-3.5f,y+1.5f,Rust);
                    p.Panel(w/2+3.5f,y-1.5f,w/2+9,y+1.5f,Rust);
                }
                p.Panel(w/2-6,1,w/2+6,6,Iron);
                for (int k=-2;k<=2;k++) p.Rect(w/2+k*2-0.5f,2,w/2+k*2+0.5f,5,Rust);
            }
        }
        else if (kind == MachineKind.Nursery)
        {
            p.Panel(0,2,w,h,low);
            for (int i=0;i<3;i++)
            {
                float x=4+i*8;
                p.Panel(x,3.3f,x+8,14,Glass);
                p.Beam(x+1,10,x+3.5f,12.5f,0.2f,Edge);
                p.Rect(x+1,4,x+7,7.5f,new Color32(43,68,74,255));
                p.Panel(x+1.4f,3.8f,x+6.6f,6.5f,new Color32(146,68,41,255));
                p.Panel(x+0.9f,6,x+7.1f,7.3f,Rust);
                p.Rect(x+1.6f,7,x+6.4f,7.5f,new Color32(67,43,37,255));
                p.Rect(x+2,12.7f,x+6,13.2f,Light);
            }
            p.Panel(0,2,w,3.7f,trim);
            for (int u=6;u<w;u+=4) p.Bolt(u,2.8f);
            p.Panel(0,13.5f,w,h,Iron);
            for (int k=0;k<2;k++)
            {
                float x = k*(w-4);
                p.Panel(x,2,x+4,14,trim);
                p.Panel(x+0.25f,3,x+3.75f,9,Ink);
                p.Bolt(x+2,11.5f);
            }
        }
        else if (kind == MachineKind.Enricher)
        {
            // a frame around a dark window with the drums on their axles (their turning is drawn over it), a pipe along the top
            p.Panel(0,0,w,h,low);
            p.Rect(4,3,w-4,13.6f,Ink);
            p.Rect(4.4f,3.4f,w-4.4f,13.2f,Color.Lerp(Ink,Iron,0.18f));
            for (int k=0;k<MachineSystem.Drums;k++)
            {
                float x=MachineSystem.DrumAt(k);
                p.Panel(x-1.7f,11.6f,x+1.7f,12.4f,Iron);
                p.Rect(x-0.4f,12.4f,x+0.4f,13.6f,Edge);
                p.Rect(x-1.7f,3,x+1.7f,3.4f,Iron);
            }
            p.Rect(5,12.7f,w-5,13.2f,Rust);
            p.Panel(0,0,w,3,trim);
            for (int u=6;u<w-4;u+=4) p.Bolt(u,1.5f);
            p.Panel(0,13.6f,w,h,Iron);
            for (int k=0;k<2;k++)
            {
                float x=k*(w-4);
                p.Panel(x,0,x+4,h,trim);
                p.Panel(x+0.25f,3.2f,x+3.75f,8.2f,Ink);
                if (k==1) p.Panel(x+0.25f,10.8f,x+3.75f,15.2f,Ink);
                else p.Bolt(x+2,12);
            }
        }
        else if (kind == MachineKind.Mixer)
        {
            // a drum in a frame (what is in it and its paddles are drawn over it), feet, a motor on top, a pipe to a tank at either side
            p.Panel(0,0,w,h,low);
            p.Panel(4,2.4f,w-4,20.8f,Iron);
            float R0 = MachineSystem.DrumR;
            for (float v=-R0-0.9f; v<R0+0.9f; v+=0.2f)
            {
                float a=Mathf.Sqrt(Mathf.Max(0,(R0+0.9f)*(R0+0.9f)-v*v)), b=Mathf.Sqrt(Mathf.Max(0,R0*R0-v*v)), y=MachineSystem.DrumY+v, c0=MachineSystem.DrumX;
                p.Rect(c0-a,y,c0+a,y+0.2f,Rust);
                if (Mathf.Abs(v)<R0) p.Rect(c0-b,y,c0+b,y+0.2f,Color.Lerp(Ink,Iron,0.15f));
            }
            for (int k=0;k<8;k++)
            {
                float a=k*Mathf.PI/4+0.39f;
                p.Rect(MachineSystem.DrumX+Mathf.Cos(a)*(R0+0.45f)-0.25f,MachineSystem.DrumY+Mathf.Sin(a)*(R0+0.45f)-0.25f,MachineSystem.DrumX+Mathf.Cos(a)*(R0+0.45f)+0.25f,MachineSystem.DrumY+Mathf.Sin(a)*(R0+0.45f)+0.25f,Edge);
            }
            p.Panel(0,0,w,2.4f,trim);
            for (int u=6;u<w-4;u+=4) p.Bolt(u,1.2f);
            p.Panel(4,20.8f,w-4,h,trim);
            for (int k=0;k<2;k++)
            {
                float x=k*(w-4);
                p.Panel(x,0,x+4,h,trim);
                p.Panel(x+0.25f,3.2f,x+3.75f,8.2f,Ink);
                p.Panel(x+0.25f,11.2f,x+3.75f,16.2f,Ink);
                p.Panel(x+(k==0 ? 0 : 2.6f),18.8f,x+(k==0 ? 1.4f : 4),21.2f,Rust);
            }
        }
        else if (kind == MachineKind.Caster)
        {
            p.Panel(0,0,16,8,trim);
            p.Panel(12,8,16,h,Iron);
            p.Panel(16,4,40,8,low);
            p.Panel(40,0,48,h,trim);
            p.Panel(41,4,47,14,Iron);
            for (int k=0;k<4;k++) p.Rect(42,6+1.6f*k,46,6.6f+1.6f*k,Ink);
            p.Panel(1,1,15,7,Iron);
            for (int k=0;k<5;k++) p.Rect(3+2.2f*k,2,4+2.2f*k,6,Rust);
            for (int k=0;k<6;k++) p.Bolt(18+k*4,6);
        }
        else if (kind == MachineKind.Column)
        {
            // a boiler on feet, a tall shell with four windows, a stub of a pipe at every outlet
            p.Panel(1,0,w-1,h-1,trim);
            p.Panel(0,0,w,4,Rust);
            p.Panel(0,3.4f,w,14.6f,low);
            p.Panel(0,h-3,w,h,Iron);
            p.Rect(3.6f,4.6f,12.4f,12.6f,Ink);
            for (int k=0;k<4;k++)
            {
                float y = new[]{4f,12f,20f,28f}[k]*2f;
                float wy = y-2f+(k==0 ? 8f : 0f);
                p.Panel(0.6f,wy-0.8f,w-0.6f,wy+0.1f,Iron);
                p.Rect(3.6f,wy,12.4f,wy+5.4f,Ink);
                p.Bolt(2.1f,wy+2.6f); p.Bolt(w-2.1f,wy+2.6f);
                p.Panel(w-2.4f,y-1.3f,w,y+1.3f,Rust);
                p.Rect(w-0.7f,y-1.8f,w,y+1.8f,Edge);
            }
            p.Panel(0,8.7f,2.4f,11.3f,Rust);
            p.Rect(0,8.2f,0.7f,11.8f,Edge);
            for (int k=0;k<4;k++) p.Bolt(2+k*4,2);
            for (float y=16;y<h-4;y+=1.6f) p.Rect(0.2f,y,0.9f,y+0.5f,Edge);     // the ladder
        }
        else if (kind == MachineKind.Burner)
        {
            p.Panel(0,0,w,2.9f,trim);
            p.Rect(2.2f,0.6f,5.8f,1.8f,Ink);
            for (int k=0;k<3;k++) p.Panel(0.7f+k*2.2f,2.7f,2.9f+k*2.2f,h,Iron);
            p.Panel(0,1f,1.6f,2.9f,Rust);
            p.Bolt(w-1f,1.2f);
        }
        else if (kind == MachineKind.Crusher)
        {
            // a heavy case with a window onto the rotors, over it the plates of the hopper; the hopper itself stays open
            p.Panel(0,0,w,8,trim);
            p.Rect(2,2,w-2,8,Ink);
            p.Rect(2.4f,2.4f,w-2.4f,7.8f,Color.Lerp(Ink,Iron,0.22f));
            p.Panel(0,0,w,2,Iron);
            for (int k=0;k<5;k++) p.Beam(2.2f+k*2.6f,0.45f,3.4f+k*2.6f,1.55f,0.32f,Rust);
            for (int side=0;side<2;side++)
            {
                float x=side*(w-2);
                p.Panel(x,8,x+2,h,trim);
                p.Panel(x,h-1.6f,x+2,h,Rust);
                p.Rect(x+0.7f,9.4f,x+1.3f,h-2.4f,low);
                p.Rect(side==0 ? 0 : w-1.8f,2,side==0 ? 1.8f : w,4,Ink);        // the outlet
                p.Bolt(x+1,8.7f);
            }
        }
        else if (kind == MachineKind.Well)
        {
            // a derrick on a pump house: two legs leaning in, crossed braces, a crown block
            for (int side=0;side<2;side++)
            {
                float X(float u) => side==0 ? u : w-u;
                p.Beam(X(1.6f),7,X(3.6f),h-1.6f,0.75f,Ink);
                p.Beam(X(1.6f),7,X(3.6f),h-1.6f,0.48f,trim);
                for (int k=0;k<3;k++)
                {
                    float y0=8+k*3.5f, y1=y0+3.5f, a=2f+k*0.55f, b=2f+(k+1)*0.55f;
                    p.Beam(X(a),y0,X(w-b),y1,0.17f,Edge);
                    p.Beam(X(a),y0,X(w-a),y0,0.2f,Iron);
                }
            }
            p.Panel(2,h-2.2f,w-2,h,Rust);
            p.Panel(0,0,w,8,trim);
            p.Panel(1.4f,2.2f,w-1.4f,6.6f,Iron);
            p.Rect(4.4f,0,7.6f,8,Ink);
            p.Rect(4.8f,0,5.2f,8,Iron);
            for (int k=0;k<3;k++) p.Rect(1.9f,2.8f+k*1.2f,3.9f,3.4f+k*1.2f,Ink);
            // the outlet on the right: a stub of a pipe with a flange
            p.Panel(w-3.4f,2.8f,w,5.2f,Rust);
            p.Rect(w-0.9f,2.3f,w,5.7f,Edge);
            p.Bolt(1,1); p.Bolt(w-1,1); p.Bolt(1,7); p.Bolt(w-1,7);
        }
        else if (kind == MachineKind.Forester)
        {
            // open in the middle for the tree; below it earth with the way of the saplings, above it the hoppers beside the shaft
            const int soil = MachineSystem.ForesterSoil*2, top = MachineSystem.ForesterTop*2;
            Color earth = new Color32(98,68,46,255), deep = new Color32(74,51,37,255), grass = new Color32(104,132,52,255);
            p.Rect(0,0,w,soil,earth);
            p.Rect(2,1,w-2,5,Ink);
            for (int k=0;k<26;k++)
            {
                float x=2.6f+Mathf.Repeat(Mathf.Sin(k*12.99f)*437.5f,1)*(w-6), y=5.6f+Mathf.Repeat(Mathf.Sin(k*78.2f)*437.5f,1)*(soil-7.4f);
                p.Rect(x,y,x+0.8f+0.25f*(k%3),y+0.55f,k%4==0 ? Color.Lerp(earth,Edge,0.28f) : deep);
            }
            p.Rect(2,soil-0.5f,w-2,soil,grass);
            for (int k=0;k<14;k++) p.Rect(2.4f+k*2,soil-0.9f-0.4f*(k%2),3.2f+k*2,soil-0.5f,grass);
            // the hatch the claw takes the saplings from
            p.Panel(3.2f,4.6f,8.6f,soil,low);
            p.Rect(3.8f,5f,8f,soil,Ink);
            p.Panel(0,0,w,1,trim);
            // the roof with the hoppers
            p.Rect(0,top,w,h,low);
            for (int k=0;k<8;k++) p.Rect(0,top+2+k*2,w,top+2.25f+k*2,Color.Lerp(low,Ink,0.45f));
            p.Rect(10.6f,top,w-10.6f,h-2,Color.Lerp(Ink,low,0.28f));
            for (int side=0;side<2;side++)
            {
                float x=side==0 ? 2 : w-10;
                p.Panel(x-0.4f,top+3.6f,x+8.4f,top+4.6f,trim);
                p.Rect(x,top+4,x+8,top+10,Ink);
                p.Rect(x+0.3f,top+4,x+7.7f,top+9.7f,Color.Lerp(Ink,low,0.35f));
                float lip=side==0 ? x+8 : x-0.7f;
                p.Panel(lip,top+3,lip+0.7f,top+10,trim);
            }
            p.Rect(0,top-1,w,top+3,Ink);
            p.Panel(0,h-2,w,h,trim);
            p.Rect(2,h-2.5f,w-2,h-2,Iron);
            for (int side=0;side<2;side++)
            {
                float x=side*(w-2);
                p.Panel(x,0,x+2,h,trim);
                for (int k=1;k<h/8;k++) p.Panel(x,k*8-0.5f,x+2,k*8+0.5f,low);
                for (int k=0;k<h/8;k++) p.Bolt(x+1,k*8+4);
                p.Rect(x,1.6f,x+2,4.4f,Ink);
                p.Rect(x,top+1.6f,x+2,top+4.4f,Ink);
            }
        }
        else if (kind == MachineKind.Planter)
        {
            p.Panel(0,0,w,8,low);
            p.Panel(0,6,w,8,trim);
            for (int k=0;k<2;k++)
            {
                float x=k*(w-2);
                p.Panel(x,0,x+2,h,trim);
                p.Panel(x,h-2,x+2,h,Iron);
                p.Bolt(x+1,7);
            }
        }
        else if (kind == MachineKind.Sawmill)
        {
            p.Panel(0,2,w,h,trim);
            p.Rect(2,2,w-2,h-2,Ink);
            p.Rect(2,2.1f,w-2,2.5f,Iron);
            p.Panel(0,h-2,w,h,Iron);
            p.Rect(1,h-2,w-1,h-1.55f,Rust);
            p.Bolt(1,h-1);
            p.Bolt(w-1,h-1);
        }
        return skins[(kind,mat)] = p.Finish();
    }
}
