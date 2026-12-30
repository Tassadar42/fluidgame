using System;
using System.Collections.Generic;
using UnityEngine;

/// Procedural pixel-art icons (tools, cursor, machines) and block crack overlays. Shapes are drawn as
/// signed distance fields on a small grid, then every material layer gets a pixel bevel (light from the
/// top left) and the whole icon a dark outline, in a blocky style a bit finer than classic 16 px art.
public static class ToolIcons
{
    public const int S = 24;   // logical icon grid, sampled at 3x for tool and build silhouettes

    public static Texture2D FlowArrow, FilterArrow;
    public static Texture2D Copy, Drive, Forester, Enricher, Mixer, BigTurbine, Neutrons, Pickaxe, Axe, Shovel, Hook, Wrench, Hammer, Drill, BigDrill, Conveyor, ConveyorDiag, Torch, Valve, ValveFilter, Tap, Crate, Workbench, Sawmill, SawBlade, Launcher, Coin, Lock, Bucket, HotBucket, Blueprint, Info, Menu, Heat, Air, Caster, Trough, TroughDiag, Nursery, Planter, Splitter, Crossing, Doser, Lamp, LampFrame, Disk, Current, NoPower, Dynamo, DynamoRing, RotorIron, RotorSteel, Glow, Accumulator, Pole, Wire, Switch, Transformer, Well, Pipe, Tube, Pump, PumpCase, Impeller, Column, Burner, Crusher, Shredder, Mirrors, Cooler, Gate, Radar, RadarEye, Wind, Emitter, Photo, Knife, Electrode;
    public static Texture2D[] Cracks;   // stages of a breaking block, 32 x 32 over a 4 x 4 cube tile
    static bool ready;

    public static void Init()
    {
        if (ready) return;
        ready = true;
        Sprout = MakeSprout();
        GrappleOpen = MakeGrapple(9f);
        GrappleClosed = MakeGrapple(5.7f);
        Winch = MakeRotor(true);
        Roller = MakeRotor(false);
        Pickaxe = MakePickaxe();
        Axe = MakeAxe();
        Shovel = MakeShovel();
        Hook = MakeHook();
        Wrench = MakeWrench();
        Hammer = MakeHammer();
        Drill = MakeDrill();
        BigDrill = MakeBigDrill();
        Conveyor = MakeConveyor(false);
        ConveyorDiag = MakeConveyor(true);
        Torch = MakeTorch();
        FlowArrow = MakeArrow(false);
        FilterArrow = MakeArrow(true);
        Valve = MakeValve(false);
        ValveFilter = MakeValve(true);
        Crate = MakeCrate();
        Workbench = MakeWorkbench();
        Sawmill = MakeSawmill();
        SawBlade = MakeSawBlade();
        Launcher = MakeLauncher();
        Lock = MakeLock();
        Bucket = MakeBucket(false);
        HotBucket = MakeBucket(true);
        Radar = MakeRadar();
        RadarEye = MakeRadarEye();
        Blueprint = MakeBlueprint();
        Copy = MakeCopy();
        Info = MakeInfo();
        Menu = MakeMenu();
        Heat = MakeHeat();
        Air = MakeAir();
        Neutrons = MakeNeutrons();
        Caster = MakeCaster();
        Trough = MakeTrough(false);
        TroughDiag = MakeTrough(true);
        Nursery = MakeNursery();
        Planter = MakePlanter();
        Forester = MakeForester();
        Splitter = MakeSplitter();
        Crossing = MakeCrossing();
        Doser = MakeDoser();
        Current = MakeBolt(false);
        NoPower = MakeBolt(true);
        DynamoRing = MakeDynamo(true, false);
        RotorIron = MakeMagnet(false);
        RotorSteel = MakeMagnet(true);
        Dynamo = MakeDynamo(true, true);
        Glow = MakeGlow();
        Accumulator = MakeAccumulator();
        Pole = MakePole();
        Wire = MakeWire();
        Switch = MakeSwitch();
        Transformer = MakeTransformer();
        Well = MakeWell();
        Pipe = MakePipe();
        Tube = MakeTube();
        Column = MakeColumn();
        Burner = MakeBurner();
        Crusher = MakeCrusher();
        Mirrors = MakeMirrors();
        Cooler = MakeCooler();
        Gate = MakeGate();
        Drive = MakeDrive();
        Enricher = MakeEnricher();
        Mixer = MakeMixer();
        BigTurbine = MakeBigTurbine();
        Wind = MakeWind();
        Emitter = MakeEmitter();
        Photo = MakePhoto();
        Knife = MakeKnife();
        Electrode = MakeElectrode();
        MakeDevices();
        Shredder = MakeShredder();
        Pump = MakePump(true, true);
        PumpCase = MakePump(true, false);
        Impeller = MakePump(false, true);
        Tap = MakeTap();
        Lamp = MakeLamp(true);
        LampFrame = MakeLamp(false);
        Disk = MakeDisk();
        Coin = MakeCoin();
        Log = MakeLog();
        alerts = new Texture2D[Enum.GetValues(typeof(Alerts.Kind)).Length];
        void Of(Alerts.Kind kind, Texture2D icon) => alerts[(int)kind] = icon;
        Of(Alerts.Kind.Fire, MakeFlame());
        Of(Alerts.Kind.Wreck, MakeWreck());
        Of(Alerts.Kind.Lightning, Current);
        Of(Alerts.Kind.Drill, Drill);
        Of(Alerts.Kind.Flood, MakeFlood());
        Of(Alerts.Kind.Dark, MakeEye());
        Of(Alerts.Kind.Lamp, Lamp);
        Of(Alerts.Kind.Battery, Accumulator);
        Of(Alerts.Kind.Wire, MakeHotWire());
        Of(Alerts.Kind.Well, Well);
        Of(Alerts.Kind.Column, Column);
        Of(Alerts.Kind.Arc, Electrode);
        Of(Alerts.Kind.Photo, Photo);
        Of(Alerts.Kind.Burner, Burner);
        Of(Alerts.Kind.Storm, MakeCloud());
        Of(Alerts.Kind.Income, Coin);
        Of(Alerts.Kind.Milestone, MakeFlag());
        Of(Alerts.Kind.Slow, MakeClock());
        Of(Alerts.Kind.Save, Disk);
        Of(Alerts.Kind.Signal, Devices[(int)DeviceKind.Siren]);
        Of(Alerts.Kind.Storage, Crate);
        Of(Alerts.Kind.Radar, Radar);
        Of(Alerts.Kind.Reactor, Neutrons);
        Of(Alerts.Kind.Tube, Tube);
        Cracks = MakeCracks(5, 32, 1234);
    }

    // ------------------------------------------------------------ palette
    static readonly Color Wood = C(0.64f, 0.37f, 0.20f), WoodDark = C(0.35f, 0.19f, 0.14f);
    static readonly Color Steel = C(0.56f, 0.64f, 0.76f), SteelDark = C(0.29f, 0.35f, 0.46f), SteelEdge = C(0.80f, 0.86f, 0.93f);
    static readonly Color Rope = C(0.84f, 0.74f, 0.50f), Hazard = C(0.87f, 0.46f, 0.18f), Black = C(0.09f, 0.12f, 0.17f);
    static readonly Color Rubber = C(0.14f, 0.17f, 0.235f), Outline = new Color(0.055f, 0.08f, 0.13f, 1f);
    static readonly Color FlameOut = C(0.93f, 0.36f, 0.08f), FlameMid = C(0.99f, 0.62f, 0.14f), FlameCore = C(1f, 0.92f, 0.55f), Cloth = C(0.45f, 0.36f, 0.26f);
    static Color C(float r, float g, float b) => new Color(r, g, b, 1f);

    // ------------------------------------------------------------ canvas
    class Canvas
    {
        readonly Color[] px;
        readonly int[] layer;
        readonly int size;
        readonly float scale;

        public Canvas(int samples = 3)
        {
            size = S * samples;
            scale = 1f / samples;
            px = new Color[size * size];
            layer = new int[px.Length];
        }
        int nextLayer = 1;

        /// sdf < 0 inside; color(p) picks the pixel colour. Each call is one bevelled layer.
        public void Shape(Func<Vector2, float> sdf, Func<Vector2, Color> color)
        {
            int l = nextLayer++;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f) * scale;
                if (sdf(p) >= 0) continue;
                px[y * size + x] = color(p);
                layer[y * size + x] = l;
            }
        }

        public void Shape(Func<Vector2, float> sdf, Color c) => Shape(sdf, _ => c);

        /// Cuts pixels out (holes, jaw openings).
        public void Cut(Func<Vector2, float> sdf)
        {
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (sdf(new Vector2(x + 0.5f, y + 0.5f) * scale) < 0) { layer[y * size + x] = 0; px[y * size + x] = Color.clear; }
        }

        int L(int x, int y) => x < 0 || y < 0 || x >= size || y >= size ? 0 : layer[y * size + x];

        public Texture2D Bake()
        {
            var o = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = y * size + x, l = layer[i];
                if (l == 0)
                {
                    bool edge = L(x - 1, y) != 0 || L(x + 1, y) != 0 || L(x, y - 1) != 0 || L(x, y + 1) != 0;
                    o[i] = edge ? Outline : Color.clear;
                    continue;
                }
                Color c = px[i];
                // Broad facets hold up at toolbar size, even after mip filtering.
                if (size > S)
                {
                    float angle = (x + size - y) / (float)size;
                    c = Gfx.Shade(c, angle < 0.78f ? 1.09f : angle > 1.18f ? 0.82f : 1f);
                    if (L(x, y-3) != l) c = Gfx.Shade(c,0.82f);
                    else if (L(x-3,y) != l) c = Color.Lerp(c,SteelEdge,0.19f);
                }
                bool lit = L(x - 1, y) != l || L(x, y + 1) != l;          // light comes from the top left
                bool shade = L(x + 1, y) != l || L(x, y - 1) != l;
                if (lit && !shade) c = Color.Lerp(c, Color.white, size == S ? 0.28f : 0.21f);
                else if (shade && !lit) c = Color.Lerp(c, Color.black, size == S ? 0.30f : 0.24f);
                // separation line between two different layers
                if (L(x + 1, y) != l && L(x + 1, y) != 0 && L(x + 1, y) < l) c = Color.Lerp(c, Color.black, 0.15f);
                c.a = 1f;
                o[i] = c;
            }
            var t = new Texture2D(size, size, TextureFormat.RGBA32, size > S) { filterMode = size == S ? FilterMode.Point : FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels(o);
            t.Apply();
            return t;
        }
    }

    // ------------------------------------------------------------ geometry helpers (y up)
    static float Seg(Vector2 p, Vector2 a, Vector2 b, float hw)
    {
        var ab = b - a;
        float h = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return (p - a - ab * h).magnitude - hw;
    }

    static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

    static float Box(Vector2 p, float x0, float y0, float x1, float y1) =>
        Mathf.Max(Mathf.Max(x0 - p.x, p.x - x1), Mathf.Max(y0 - p.y, p.y - y1));

    /// Band along an arc (degrees, counter-clockwise from a0 to a1), half-width tapering to the tips.
    static float Arc(Vector2 p, Vector2 c, float r, float a0, float a1, float hw, float taper)
    {
        var d = p - c;
        float a = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
        float span = Mathf.Repeat(a1 - a0, 360f), rel = Mathf.Repeat(a - a0, 360f);
        if (rel > span) return 1f;
        float t = Mathf.Abs(rel / span * 2f - 1f);   // 0 middle, 1 tips
        return Mathf.Abs(d.magnitude - r) - hw * (1f - taper * t);
    }

    static float Poly(Vector2 p, Vector2[] v)
    {
        bool inside = false;
        for (int i = 0, j = v.Length - 1; i < v.Length; j = i++)
            if ((v[i].y > p.y) != (v[j].y > p.y) && p.x < (v[j].x - v[i].x) * (p.y - v[i].y) / (v[j].y - v[i].y) + v[i].x)
                inside = !inside;
        return inside ? -1f : 1f;
    }

    static Color Grain(Vector2 p, Vector2 a, Vector2 b)
    {
        // wood handle: a darker stripe along one side and small knots
        var dir = (b - a).normalized;
        float side = dir.x * (p.y - a.y) - dir.y * (p.x - a.x);
        float along = Vector2.Dot(p - a, dir);
        return side < -0.2f || Mathf.Repeat(along, 5f) < 0.7f ? WoodDark : Wood;
    }

    // ------------------------------------------------------------ tools
    public static Texture2D Sprout, GrappleOpen, GrappleClosed, Winch, Roller;
    static Texture2D MakeSprout()
    {
        var c = new Canvas();
        c.Shape(q => Seg(q,new Vector2(12,1),new Vector2(12,17),1.15f),LeafDark);
        for (int j=0; j<2; j++)
        {
            float sign = j==0 ? -1 : 1;
            var root = new Vector2(12,7+j*5);
            c.Shape(q =>
            {
                Vector2 d=q-root;
                float u=(sign*d.x+d.y)*0.707f, v=(d.y-sign*d.x)*0.707f;
                return Mathf.Abs(v)-3.9f*(1-Mathf.Pow((u-6.2f)/6.7f,2));
            },q => q.y-root.y > sign*(q.x-root.x) ? C(0.68f,0.79f,0.30f) : LeafCol);
        }
        return c.Bake();
    }

    static Texture2D MakeGrapple(float spread)
    {
        var c = new Canvas();
        for (int sign=-1; sign<=1; sign+=2)
        {
            var pin = new Vector2(12+sign*4,15);
            var elbow = new Vector2(12+sign*spread,8);
            var tip = new Vector2(12+sign*(spread-4),2);
            c.Shape(q => Seg(q,pin,elbow,2.16f),SteelDark);
            c.Shape(q => Seg(q,elbow,tip,1.58f),SteelEdge);
            c.Shape(q => Circle(q,elbow,2.1f),Rubber);
            c.Shape(q => Circle(q,elbow,1.05f),Hazard);
        }
        c.Shape(q => Box(q,9,18,15,23),Steel);
        c.Shape(q => Box(q,4,13,20,20),q => q.y>18 ? Hazard : C(0.65f,0.29f,0.12f));
        for (int i=0;i<2;i++)
            c.Shape(q => Circle(q,new Vector2(7+i*10,16.5f),1.4f),SteelEdge);
        return c.Bake();
    }

    static Texture2D MakeRotor(bool drum)
    {
        var c = new Canvas();
        Vector2 mid = new Vector2(12,12);
        c.Shape(q => Circle(q,mid,11),q => (q-mid).magnitude > 9.5f ? SteelDark : Steel);
        if (drum)
        {
            c.Shape(q => Circle(q,mid,8.5f),Rubber);
            for (int i=0;i<3;i++)
            {
                var d = new Vector2(Mathf.Cos(i*1.0472f), Mathf.Sin(i*1.0472f))*8;
                c.Shape(q => Seg(q,mid-d,mid+d,1.23f),Hazard);
            }
        }
        else c.Shape(q => Box(q,3,11,21,13),SteelDark);
        c.Shape(q => Circle(q,mid,4.5f),Black);
        if (drum) c.Shape(q => Circle(q,mid,2.7f),SteelEdge);
        return c.Bake();
    }

    static Texture2D MakePickaxe()
    {
        var c = new Canvas();
        var a = new Vector2(3.4f,3.4f);
        var b = new Vector2(17.4f,17.4f);
        c.Shape(q => Seg(q,a,b,1.43f), q => q.y > q.x ? Wood : WoodDark);
        c.Shape(q => Seg(q,a,new Vector2(7,7),1.51f), Rubber);
        c.Shape(q => Seg(q,new Vector2(7,7),new Vector2(7.7f,7.7f),1.55f), Hazard);
        c.Shape(q => Arc(q,a,17.3f,7,83,2.36f,0.84f),
            q => (q-a).magnitude > 18 ? SteelEdge : (q-a).magnitude < 16.6f ? SteelDark : Steel);
        c.Shape(q => Mathf.Abs(q.x-15.5f)+Mathf.Abs(q.y-15.5f)-3.15f, Hazard);
        c.Shape(q => Circle(q,new Vector2(15.5f,15.5f),1.1f), Black);
        return c.Bake();
    }

    static Texture2D MakeAxe()
    {
        var c = new Canvas();
        var a = new Vector2(5,2.6f);
        var eye = new Vector2(12,18);
        var axis = (eye-a).normalized;
        var normal = new Vector2(axis.y,-axis.x);
        Vector2 Local(Vector2 q) => new Vector2(Vector2.Dot(q-eye,normal),Vector2.Dot(q-eye,axis));
        c.Shape(q=>Seg(q,a,eye+3*axis,1.32f),q=>Grain(q,a,eye));
        var blade = new Vector2[]{new(-4,-2),new(2,-2),new(7,-5),new(8.5f,-2),
            new(8.5f,2),new(7,5),new(2,2),new(-4,2)};
        c.Shape(q=>Poly(Local(q),blade),q=>Local(q).x+.26f*Mathf.Abs(Local(q).y)>6.7f ? SteelEdge : Steel);
        c.Shape(q=>Box(Local(q),-1.7f,-2.5f,1.7f,2.5f),SteelDark);
        c.Shape(q=>Circle(q,eye,.81f),Rope);
        return c.Bake();
    }

    static Texture2D MakeShovel()
    {
        var c = new Canvas();
        Vector2 a = new Vector2(9f, 9f), b = new Vector2(19f, 19f);
        c.Shape(p => Seg(p, a, b, 1.1f), p => Grain(p, a, b));
        c.Shape(p => Seg(p, new Vector2(17.2f, 21.3f), new Vector2(21.3f, 17.2f), 1.05f), WoodDark);   // T-grip
        var ctr = new Vector2(6.4f, 6.4f);
        var du = new Vector2(0.7071f, 0.7071f);
        var dv = new Vector2(-0.7071f, 0.7071f);
        c.Shape(p =>
        {
            float u = Vector2.Dot(p - ctr, du), v = Vector2.Dot(p - ctr, dv);
            float w = 3.9f * (u < -2f ? Mathf.Clamp01(1f - (-2f - u) / 4.2f) : 1f);   // pointed tip
            return Mathf.Max(Mathf.Abs(v) - w, Mathf.Abs(u) - 5.4f);
        }, p => Vector2.Dot(p - ctr, dv) > 2.2f ? SteelEdge : Steel);
        c.Shape(p => Seg(p, new Vector2(9.5f, 9.5f), new Vector2(11.4f, 11.4f), 1.6f), SteelDark);   // socket
        return c.Bake();
    }

    static Texture2D MakeHook()
    {
        var c = new Canvas();
        c.Shape(q => Seg(q,new Vector2(12,12),new Vector2(12,22),1.15f), Steel);
        c.Shape(q => Box(q,6,14,18,20), q => q.y < 15 ? SteelDark : Hazard);
        c.Shape(q => Circle(q,new Vector2(12,17),2.75f), Rubber);
        c.Shape(q => Circle(q,new Vector2(12,17),1.46f), SteelEdge);
        c.Shape(q => Box(q,6,14,7.3f,20),SteelDark);
        c.Shape(q => Box(q,16.7f,14,18,20),SteelDark);
        var pivot = new Vector2(8,7.1f);
        c.Shape(q => Seg(q,new Vector2(12,14),new Vector2(12,7),1.53f), Steel);
        c.Shape(q => Arc(q,pivot,4,153,365,1.65f,0.24f), q => q.y < 3.5f ? SteelDark : SteelEdge);
        c.Shape(q => Box(q,9.45f,11.1f,14.55f,13.1f), SteelDark);
        return c.Bake();
    }

    static Texture2D MakeWrench()
    {
        var c = new Canvas();
        c.Shape(p => Seg(p, new Vector2(4f, 4f), new Vector2(14.5f, 14.5f), 1.5f), p => (p.x - p.y) > 0.6f ? SteelDark : Steel);
        var hc = new Vector2(16.6f, 16.6f);
        c.Shape(p => Circle(p, hc, 4.6f), p => p.x + p.y > 36f ? SteelEdge : Steel);
        var du = new Vector2(0.7071f, 0.7071f);
        var dv = new Vector2(-0.7071f, 0.7071f);
        c.Cut(p => { var d = p - hc; return Mathf.Max(0.3f - Vector2.Dot(d, du), Mathf.Abs(Vector2.Dot(d, dv)) - 1.7f); });   // jaw
        c.Cut(p => Circle(p, new Vector2(4.6f, 4.6f), 0.7f));
        return c.Bake();
    }

    /// Repair tool.
    static Texture2D MakeHammer()
    {
        var c = new Canvas();
        c.Shape(q=>Seg(q,new Vector2(5,4),new Vector2(14.6f,15.6f),1.5f),q=>q.x-q.y*.82f>1.2f ? WoodDark : Wood);
        c.Shape(q=>Seg(q,new Vector2(5,4),new Vector2(7.2f,6.7f),1.75f),Rope);
        var mid = new Vector2(14.8f,15.9f);
        var du = new Vector2(.637f,.771f); var dv = new Vector2(.771f,-.637f);
        c.Shape(q=>{ float u=Vector2.Dot(q-mid,du), v=Vector2.Dot(q-mid,dv); return Mathf.Max(Mathf.Abs(u)-(v<-2 ? 2.4f-(-2-v)*.42f : 2.4f), Mathf.Abs(v+.6f)-6.4f); },
            q=>Vector2.Dot(q-mid,du)>.9f ? SteelEdge : Steel);
        c.Shape(q=>{ float u=Vector2.Dot(q-mid,du), v=Vector2.Dot(q-mid,dv); return Mathf.Max(Mathf.Abs(u)-3, Mathf.Abs(v-5)-1.25f); },SteelDark);
        return c.Bake();
    }

    /// Ground radar: a box on a handle, its waves go down to a nugget.
    static Texture2D MakeRadar()
    {
        var c = new Canvas();
        var from = new Vector2(12f, 15f);
        c.Shape(q => Mathf.Max(Mathf.Abs(Box(q, 8.2f, 17f, 15.8f, 22.4f)) - 0.75f, 17f - q.y), SteelDark);
        for (int i = 0; i < 3; i++)
        {
            float r = 4.6f + i * 3.4f, a = 1f - i * 0.18f;
            c.Shape(q => Mathf.Max(Mathf.Abs((q - from).magnitude - r) - 0.75f, Mathf.Abs(q.x - from.x) * 1.25f - (from.y - q.y)), C(0.35f * a, 0.92f * a, 0.80f * a));
        }
        c.Shape(q => Box(q, 4.5f, 13f, 19.5f, 18.4f), q => q.y > 16.9f ? SteelEdge : Steel);
        c.Shape(q => Box(q, 7f, 14.3f, 13.4f, 17f), C(0.10f, 0.26f, 0.25f));
        c.Shape(q => Seg(q, new Vector2(8f, 15.2f), new Vector2(12.4f, 15.9f), 0.45f), C(0.45f, 1f, 0.85f));
        c.Shape(q => Circle(q, new Vector2(16.5f, 15.7f), 1.2f), C(0.95f, 0.45f, 0.25f));
        c.Shape(q => Poly(q, new Vector2[] { new(9.6f, 1.6f), new(8.8f, 3.4f), new(11f, 5f), new(14f, 4.6f), new(15.2f, 2.8f), new(13.6f, 1.4f) }), q => q.y > 3.4f ? C(1f, 0.85f, 0.35f) : C(0.85f, 0.62f, 0.18f));
        return c.Bake();
    }

    /// What goes down the column: a lens in a ring.
    static Texture2D MakeRadarEye()
    {
        var c = new Canvas();
        var o = new Vector2(12f, 12f);
        c.Shape(q => Circle(q, o, 9.6f), q => q.y > 15f ? SteelEdge : Steel);
        c.Shape(q => Circle(q, o, 6.8f), SteelDark);
        c.Shape(q => Circle(q, o, 5.4f), q => (q - o).magnitude < 2.6f ? C(0.75f, 1f, 0.95f) : C(0.25f, 0.80f, 0.72f));
        c.Shape(q => Circle(q, new Vector2(9.8f, 14.4f), 1.2f), C(1f, 1f, 1f));
        return c.Bake();
    }

    /// Heat tool: a torch held at an angle, the flame at the top right.
    static Texture2D MakeTorch()
    {
        var c = new Canvas();
        c.Shape(q=>Seg(q,new Vector2(9,2),new Vector2(12,12),1.46f),q=>q.x<8.4f+.3f*q.y ? Wood : WoodDark);
        c.Shape(q=>Seg(q,new Vector2(7.8f,3.4f),new Vector2(11,2.5f),.66f),Steel);
        var flame = new Vector2[]{new(9,10),new(6,14),new(6,18),new(9,16),new(9,19),
            new(13,23.5f),new(13,20),new(16,16),new(18,19),new(18,14),new(15,10)};
        var heart = new Vector2[]{new(10,10),new(8,15),new(11,13),new(12,19),new(15.5f,14),new(14,10)};
        c.Shape(q=>Poly(q,flame),FlameOut);
        c.Shape(q=>Poly(q,heart),FlameMid);
        c.Shape(q=>Circle(q,new Vector2(12,12.4f),2),FlameCore);
        var cup = new Vector2[]{new(7,11),new(17,11),new(14,7.5f),new(9,7.5f)};
        c.Shape(q=>Poly(q,cup),SteelDark);
        c.Shape(q=>Box(q,6.7f,10,17.3f,11.5f),Rope);
        c.Shape(q=>Box(q,8.9f,7,14,8.4f),Steel);
        return c.Bake();
    }

    static void ArrowMark(Canvas c,bool filter,Color ink,Func<Vector2,Vector2> local)
    {
        float w = filter ? 3.6f : 6;
        var mark = new Vector2[]{new(-11,-w*.43f),new(1,-w*.43f),new(1,-w),new(11,0),
            new(1,w),new(1,w*.43f),new(-11,w*.43f)};
        c.Shape(q=>Poly(local(q),mark),ink);
        if (filter) c.Shape(q=>Box(new Vector2(local(q).x,Mathf.Abs(local(q).y)),-9,5,9,6.8f),ink);
    }

    static Texture2D MakeArrow(bool filter)
    {
        var c = new Canvas();
        ArrowMark(c,filter,Color.white,q=>q-new Vector2(12,12));
        return c.Bake();
    }

    static Texture2D MakeValve(bool filter)
    {
        var c = new Canvas();
        c.Shape(q=>Box(q,1.5f,4,22.5f,20),Steel);
        c.Shape(q=>Box(q,4,5,20,19),Rubber);
        for(int x=3;x<=21;x+=18)
            for(int y=6;y<=18;y+=12) c.Shape(q=>Circle(q,new Vector2(x,y),1),SteelEdge);
        ArrowMark(c,filter,Hazard,q=>new Vector2((12-q.y)*1.72f,(q.x-12)*1.15f));
        return c.Bake();
    }

    /// Match the warehouse roof, clerestory and stacked crates.
    static Texture2D MakeDisk()
    {
        const int S = 16;
        var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            bool body = x > 0 && x < 15 && y > 0 && y < 15 && x + y < 28;
            var c = !body ? Color.clear : new Color(0.36f, 0.62f, 0.86f);
            if (body && (x == 1 || y == 1 || x == 14 || y == 14 || x + y == 27)) c = new Color(0.09f, 0.13f, 0.2f);
            else if (x >= 4 && x <= 11 && y >= 2 && y <= 7) c = new Color(0.93f, 0.95f, 0.98f);           // label
            else if (x >= 5 && x <= 10 && y >= 10 && y <= 13) c = x >= 8 && x <= 9 && y < 13 ? new Color(0.2f, 0.26f, 0.34f) : new Color(0.72f, 0.77f, 0.84f);
            t.SetPixel(x, y, c);
        }
        t.Apply();
        return t;
    }

    static Texture2D MakeCrate()
    {
        var c = new Canvas();
        c.Shape(q => Box(q,2,2,22,16),Wood);
        c.Shape(q => Box(q,5,2,19,14),Black);
        c.Shape(q => Box(q,1,15,23,17.2f),SteelDark);
        c.Shape(q => Box(q,4,17,20,21), q => Mathf.Repeat(q.x,4)<0.6f ? SteelDark : C(0.52f,0.71f,0.74f));
        c.Shape(q => Box(q,3,20,21,22),Steel);
        for (int i=0;i<3;i++)
        {
            float x = i==2 ? 9 : 6+6.4f*i, y = i==2 ? 8.5f : 2.5f;
            c.Shape(q => Box(q,x,y,x+5.6f,y+5.4f),q => Mathf.Abs(q.y-y-(q.x-x))<0.65f ? WoodDark : Hazard);
        }
        return c.Bake();
    }

    /// Sawmill: a low conveyor with a log going into the saw and planks coming out.
    static Texture2D MakeSawmill()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 1f, 7.5f, 10.5f, 11.5f), p => p.x > 8.8f ? Rope : WoodDark);                                    // log
        c.Shape(p => Mathf.Min(Box(p, 11f, 7.5f, 23f, 9.1f), Box(p, 11f, 9.9f, 23f, 11.5f)), Rope);                         // planks
        c.Shape(p => Circle(p, new Vector2(11.5f, 14.5f), 6f + 0.7f * Mathf.Sign(Mathf.Sin(Mathf.Atan2(p.y - 14.5f, p.x - 11.5f) * 10f))), Steel);
        c.Shape(p => Circle(p, new Vector2(11.5f, 14.5f), 1.7f), Black);
        c.Shape(p => Box(p, 1f, 3.5f, 23f, 7f), p => Mathf.Repeat(p.x, 3f) < 1f ? Rubber : SteelDark);                      // belt
        return c.Bake();
    }

    /// A round saw seen flat, drawn turning on the sawmill.
    static Texture2D MakeSawBlade()
    {
        var c = new Canvas();
        var mid = new Vector2(12f, 12f);
        c.Shape(p => Circle(p, mid, 9.7f + 1.1f * (Mathf.Repeat(Mathf.Atan2(p.y - 12f, p.x - 12f) * 7f / Mathf.PI, 1f) * 2f - 1f)), p => (p - mid).magnitude > 8.4f ? SteelEdge : Steel);
        for (int k = 0; k < 4; k++)      // holes, so the turning is seen
        {
            var h = mid + new Vector2(Mathf.Cos(k * Mathf.PI / 2f), Mathf.Sin(k * Mathf.PI / 2f)) * 5.6f;
            c.Shape(p => Circle(p, h, 1.5f), SteelDark);
        }
        return c.Bake();
    }

    /// The hub of the upgrade web, a workbench: a worktop on two housings with a saw blade sticking out of it.
    static Texture2D MakeWorkbench()
    {
        var c = new Canvas();
        c.Shape(p => Circle(p, new Vector2(10f, 15.5f), 4.6f), p => Mathf.Repeat(Mathf.Atan2(p.y - 15.5f, p.x - 10f) * 8f / Mathf.PI, 2f) < 1f ? SteelEdge : Steel);
        c.Shape(p => Box(p, 1.5f, 11f, 22.5f, 14f), Wood);                                          // worktop
        c.Shape(p => Mathf.Min(Box(p, 2.5f, 2f, 6.5f, 11f), Box(p, 17.5f, 2f, 21.5f, 11f)), WoodDark); // housings
        c.Shape(p => Box(p, 18.5f, 14f, 21.5f, 17f), Hazard);                                        // finished stack
        return c.Bake();
    }

    /// Mass driver: a base with two rails and coils, a capsule leaving the muzzle.
    static Texture2D MakeLauncher()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 10.5f, 3f, 13.5f, 20f), Black);
        c.Shape(p => Mathf.Min(Box(p, 8f, 6f, 10.5f, 18f), Box(p, 13.5f, 6f, 16f, 18f)), Steel);
        for (int k = 0; k < 3; k++) { float y = 9.5f + k * 3f; c.Shape(p => Mathf.Min(Box(p, 7f, y, 10.5f, y + 1.6f), Box(p, 13.5f, y, 17f, y + 1.6f)), C(0.80f, 0.46f, 0.20f)); }
        c.Shape(p => Box(p, 3f, 1.5f, 21f, 8f), p => Mathf.Repeat(p.x, 5f) < 1f ? WoodDark : Wood);
        c.Shape(p => Box(p, 10f, 3f, 14f, 6f), Hazard);
        c.Shape(p => Seg(p,new Vector2(4,8),new Vector2(8,14),0.9f),SteelDark);
        c.Shape(p => Seg(p,new Vector2(20,8),new Vector2(16,14),0.9f),SteelDark);
        c.Shape(p => Box(p,2.6f,7,21.4f,8.7f),Steel);
        c.Shape(p => Mathf.Min(Box(p, 10.7f, 17f, 13.3f, 21f), Circle(p, new Vector2(12f, 21f), 1.3f)), C(0.62f, 0.90f, 1f));
        return c.Bake();
    }

    static Texture2D MakeLock()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Max(Mathf.Abs(Circle(p, new Vector2(12f, 13f), 4.6f)) - 1.2f, 12f - p.y), SteelEdge);
        c.Shape(p => Box(p, 5f, 3f, 19f, 13f), Hazard);
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 8.8f), 1.5f), Box(p, 11.3f, 5.3f, 12.7f, 8.8f)), Black);
        return c.Bake();
    }

    static Texture2D MakeBucket(bool hot)
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Max(Mathf.Abs(Circle(p, new Vector2(12f, 14f), 7f)) - 0.8f, 14f - p.y), SteelDark);
        c.Shape(p => Box(p, 4.8f, 12.5f, 19.2f, 15.6f), hot ? C(1f, 0.62f, 0.16f) : C(0.25f, 0.58f, 0.95f));
        if (hot) foreach (float x in new[] { 8.5f, 12f, 15.5f }) c.Shape(p => Mathf.Max(Mathf.Abs(p.x - x - Mathf.Sin(p.y * 1.3f) * 0.7f) - 0.6f, Mathf.Abs(p.y - 18.6f) - 2.1f), C(1f, 0.45f, 0.12f));
        c.Shape(p => Poly(p, new[] { new Vector2(4f, 13.4f), new Vector2(20f, 13.4f), new Vector2(17.5f, 2f), new Vector2(6.5f, 2f) }), p => p.y > 9.5f && p.y < 11f ? SteelDark : p.x < 8f ? SteelEdge : Steel);
        return c.Bake();
    }

    static Texture2D MakeBlueprint()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 2.5f, 4f, 21.5f, 20f), p => Mathf.Repeat(p.x - 2.5f, 4f) < 0.9f || Mathf.Repeat(p.y - 4f, 4f) < 0.9f ? C(0.26f, 0.50f, 0.80f) : C(0.16f, 0.36f, 0.66f));
        c.Shape(p => Mathf.Max(Box(p, 6f, 7f, 18f, 14f), -Box(p, 7.5f, 8.5f, 16.5f, 12.5f)), C(0.92f, 0.96f, 1f));
        c.Shape(p => Box(p, 10f, 14f, 14f, 17.5f), C(0.92f, 0.96f, 1f));
        return c.Bake();
    }

    /// Two of the same: a dashed frame behind, the copy in front.
    static Texture2D MakeCopy()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Max(Box(p, 2.5f, 8f, 14.5f, 21f), -Box(p, 4.3f, 9.8f, 12.7f, 19.2f)), p => Mathf.Repeat(p.x + p.y, 4f) < 2.4f ? C(0.55f, 0.75f, 0.98f) : C(0.18f, 0.28f, 0.42f));
        c.Shape(p => Box(p, 8.5f, 3f, 21.5f, 16f), C(0.30f, 0.55f, 0.86f));
        c.Shape(p => Box(p, 10.5f, 5f, 19.5f, 8.5f), C(0.92f, 0.96f, 1f));
        c.Shape(p => Box(p, 13f, 8.5f, 17f, 13f), C(0.92f, 0.96f, 1f));
        return c.Bake();
    }

    static Texture2D MakeInfo()
    {
        var c = new Canvas();
        c.Shape(p => Circle(p, new Vector2(12f, 12f), 9.6f), C(0.24f, 0.50f, 0.78f));
        c.Shape(p => Mathf.Min(Box(p, 10.4f, 6f, 13.6f, 13.6f), Circle(p, new Vector2(12f, 17f), 1.8f)), C(0.95f, 0.97f, 1f));
        return c.Bake();
    }

    static Texture2D MakeMenu()
    {
        var c = new Canvas();
        for (int i = 0; i < 3; i++) { float y = 4.5f + i * 6f; c.Shape(p => Box(p, 3.5f, y, 20.5f, y + 3f), SteelEdge); }
        return c.Bake();
    }

    /// A thermometer.
    static Texture2D MakeHeat()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Box(p, 9f, 7f, 15f, 21.5f), Circle(p, new Vector2(12f, 6.5f), 5f)), SteelEdge);
        c.Shape(p => Mathf.Min(Box(p, 10.8f, 7f, 13.2f, 17f), Circle(p, new Vector2(12f, 6.5f), 3.2f)), C(0.93f, 0.25f, 0.16f));
        return c.Bake();
    }

    /// Three streams of wind.
    static Texture2D MakeAir()
    {
        var c = new Canvas();
        for (int i = 0; i < 3; i++)
        {
            float y = 5.5f + i * 6f, x0 = i == 1 ? 2f : 5f, x1 = i == 1 ? 21f : 18f;
            c.Shape(p => Mathf.Max(Mathf.Abs(p.y - y - 1.3f * Mathf.Sin((p.x - x0) * 0.62f)) - 1.15f, Mathf.Max(x0 - p.x, p.x - x1)), i == 1 ? C(0.72f, 0.88f, 0.98f) : C(0.50f, 0.72f, 0.90f));
        }
        return c.Bake();
    }

    /// A cluster in the middle, three that fly off.
    static Texture2D MakeNeutrons()
    {
        var c = new Canvas();
        for (int k = 0; k < 3; k++)
        {
            float a = (90f + 120f * k) * Mathf.Deg2Rad;
            Vector2 mid = new Vector2(12f, 12f), dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a)), at = mid + dir * 9.2f;
            c.Shape(p => Seg(p, mid + dir * 4f, mid + dir * 7.6f, 0.55f), C(0.35f, 0.70f, 0.95f));
            c.Shape(p => Circle(p, at, 2.2f), C(0.72f, 0.95f, 1f));
        }
        for (int k = 0; k < 5; k++)
        {
            float a = (72f * k + 20f) * Mathf.Deg2Rad;
            var at = new Vector2(12f + Mathf.Cos(a) * 2.6f, 12f + Mathf.Sin(a) * 2.6f);
            bool odd = (k & 1) != 0;
            c.Shape(p => Circle(p, at, 2.4f), p => p.y > at.y + 0.7f ? C(0.72f, 0.95f, 0.55f) : odd ? C(0.30f, 0.62f, 0.27f) : C(0.42f, 0.78f, 0.38f));
        }
        return c.Bake();
    }

    // ------------------------------------------------------------ materials
    static readonly Texture2D[] items = new Texture2D[Mat.Count];
    static MatProps[] table;

    /// Icon of a material as goods or in a filter: the outline tells the kind (logs, planks, ingot, ore, heap, drop,
    /// cloud, block), the colour comes from the table. A material without a line of its own gets the shape of its class.
    public static Texture2D Item(int mat)
    {
        if (mat <= 0 || mat >= Mat.Count) return null;
        return items[mat] ??= MakeItem(mat);
    }

    static Texture2D MakeItem(int mat)
    {
        table ??= MaterialDB.Build();
        Color col = table[mat].color, dark = Gfx.Shade(col, 0.68f), light = Color.Lerp(col, Color.white, 0.3f);
        col.a = dark.a = light.a = 1f;
        int flags = table[mat].flags;
        var c = new Canvas();
        switch (mat)
        {
            case Mat.Wood:
                c.Shape(p => Box(p,3,2,21,22), p => Mathf.Repeat(p.x + Mathf.Floor(p.y / 6),7) < 2 ? dark : col);
                break;
            case Mat.Leaves:
                c.Shape(p => Box(p,2,3,22,21), p => p.y > 15 + Mathf.Floor(p.x / 6) ? LeafCol : p.y > 8 ? col : LeafDark);
                break;
            case Mat.Logs:
                c.Shape(p => Box(p,2,5,18,19), p => p.y > 15 ? light : p.y < 9 ? dark : col);
                c.Shape(p => Circle(new Vector2((p.x-17)*1.45f,p.y-12),Vector2.zero,7),
                    p => Mathf.Abs(new Vector2((p.x-17)*1.45f,p.y-12).magnitude-3.6f)<1 ? Wood : C(0.81f,0.55f,0.29f));
                break;
            case Mat.Planks:
                for (int k = 0; k < 3; k++) { float y = 3.5f + k * 6f, x = k == 1 ? 1f : 0f; c.Shape(p => Box(p, 2.5f + x, y, 20.5f + x, y + 4.6f), p => p.x < 5f + x ? light : Mathf.Repeat(p.x + y, 7f) < 0.8f ? dark : col); }
                break;
            case Mat.Litter:
                c.Shape(q=>Seg(q,new Vector2(4,4),new Vector2(18,18),1),Wood);
                for(int i=0;i<2;i++)
                {
                    int d=6*i;
                    var leaf = new Vector2[]{new(8+d,8+d),new(4+d,11+d),new(4+d,16+d),new(8+d,14+d),new(10+d,11+d)};
                    c.Shape(q=>Poly(q,leaf),q=>q.x<6+d ? LeafCol : col);
                    c.Shape(q=>Poly(new Vector2(q.y,q.x),leaf),q=>q.y>6+d ? col : LeafDark);
                }
                break;
            case Mat.Sapling:
                c.Shape(p => Seg(p, new Vector2(12f, 2f), new Vector2(12f, 14f), 0.9f), WoodDark);
                c.Shape(p => Mathf.Min(Circle(p, new Vector2(8.2f, 13f), 3.3f), Mathf.Min(Circle(p, new Vector2(15.8f, 13f), 3.3f), Circle(p, new Vector2(12f, 18.5f), 3.6f))), LeafCol);
                break;
            case Mat.IronIngot: case Mat.CopperIngot: case Mat.SteelIngot: case Mat.GoldIngot: case Mat.AluminiumIngot:
                c.Shape(p => Poly(p, new[] { new Vector2(2f, 5f), new Vector2(22f, 5f), new Vector2(18.5f, 13f), new Vector2(5.5f, 13f) }), col);
                c.Shape(p => Poly(p, new[] { new Vector2(5.5f, 13f), new Vector2(18.5f, 13f), new Vector2(20f, 17.5f), new Vector2(8f, 17.5f) }), light);
                break;
            case Mat.Brick: case Mat.RawBrick:               // two and one on them
                foreach (var h in new[] { new Vector2(1.5f, 4f), new Vector2(12.5f, 4f), new Vector2(7f, 11.5f) })
                    c.Shape(p => Box(p, h.x, h.y, h.x + 10f, h.y + 6.5f), p => p.y > h.y + 4.6f ? light : p.x > h.x + 8.4f ? dark : col);
                break;
            case Mat.GlassIngot: case Mat.Glass:             // clear: light shines through in slanting bands
                c.Shape(p => mat == Mat.Glass ? Box(p, 4f, 4f, 20f, 20f) : Poly(p, new[] { new Vector2(2f, 5f), new Vector2(22f, 5f), new Vector2(18.5f, 17f), new Vector2(5.5f, 17f) }),
                    p => Mathf.Repeat(p.x + p.y, 11f) < 2.6f ? Color.Lerp(light, Color.white, 0.45f) : p.y < 6.6f ? dark : col);
                break;
            case Mat.SteelScrap:       // broken pieces, all metal
                c.Shape(p => Poly(p, new[] { new Vector2(2f, 3f), new Vector2(11f, 3f), new Vector2(12.5f, 9f), new Vector2(6f, 12f) }), dark);
                c.Shape(p => Poly(p, new[] { new Vector2(12.5f, 3f), new Vector2(22f, 4f), new Vector2(20f, 11f), new Vector2(14f, 9.5f) }), col);
                c.Shape(p => Poly(p, new[] { new Vector2(7f, 12f), new Vector2(15f, 10.5f), new Vector2(17.5f, 17f), new Vector2(10f, 20f) }), light);
                break;
            case Mat.CopperOre: case Mat.IronOre: case Mat.GoldOre: case Mat.Bauxite: case Mat.BauxiteVein: case Mat.CleanOre: case Mat.UraniumOre: case Mat.UraniumVein:
                Lump(c, col, dark);
                c.Shape(p => Poly(p, new[] { new Vector2(5,9), new Vector2(9,16), new Vector2(15,16), new Vector2(10,10) }), light);
                c.Shape(p => Box(p,15,5,19,8), RockDark);
                break;
            case Mat.Charcoal:                               // a charred log: its rings still show
                c.Shape(p => Box(p, 2f, 6f, 19f, 17f), p => Mathf.Repeat(p.y + Mathf.Floor(p.x / 5f) * 1.7f, 4.6f) < 1.1f ? C(0.10f, 0.10f, 0.11f) : C(0.23f, 0.22f, 0.23f));
                c.Shape(p => Circle(p, new Vector2(18f, 11.5f), 5.4f), p => Mathf.Repeat(Vector2.Distance(p, new Vector2(18f, 11.5f)), 2.4f) < 0.9f ? C(0.16f, 0.15f, 0.16f) : C(0.36f, 0.34f, 0.35f));
                break;
            case Mat.Coke:                                   // a porous lump
                Lump(c, C(0.33f, 0.32f, 0.36f), C(0.17f, 0.16f, 0.19f));
                foreach (var h in new[] { new Vector2(8f, 8f), new Vector2(13f, 12.5f), new Vector2(8.5f, 14f), new Vector2(15.5f, 7f), new Vector2(12f, 16.5f) }) c.Shape(p => Circle(p, h, 1.5f), C(0.09f, 0.08f, 0.10f));
                break;
            case Mat.Graphite:                               // leaves lying on each other
                for (int k = 0; k < 4; k++) { float y = 3f + k * 4.4f, x = (k & 1) * 2f; bool odd = (k & 1) != 0; c.Shape(p => Poly(p, new[] { new Vector2(2f + x, y), new Vector2(18f + x, y), new Vector2(21.5f + x * 0.4f, y + 3.4f), new Vector2(5f + x, y + 3.4f) }), p => !odd ? dark : p.x < 9f ? light : col); }
                break;
            case Mat.CokeRod: case Mat.GraphiteRod:
                c.Shape(p => Box(p, 7.5f, 5f, 16.5f, 22f), p => p.x < 9.8f ? light : p.x > 14.3f ? dark : col);
                c.Shape(p => Poly(p, new[] { new Vector2(7.5f, 5f), new Vector2(16.5f, 5f), new Vector2(13.5f, 1.5f), new Vector2(10.5f, 1.5f) }), C(1f, 0.62f, 0.20f));
                break;
            case Mat.Uranium: case Mat.SpentFuel:            // tablets, one on two
                foreach (var h in new[] { new Vector2(6.8f, 3f), new Vector2(17.2f, 3f), new Vector2(12f, 12.2f) })
                {
                    c.Shape(p => Box(p, h.x - 4.3f, h.y, h.x + 4.3f, h.y + 6.2f), p => p.x > h.x + 2.2f ? dark : col);
                    c.Shape(p => Circle(new Vector2(p.x, (p.y - h.y - 6.4f) * 2.4f + h.y), h, 4.3f), light);
                }
                break;
            case Mat.Plastic:                                // granules
                foreach (var h in new[] { new Vector2(5f, 5f), new Vector2(11.8f, 4.6f), new Vector2(18.6f, 5f), new Vector2(8.4f, 10.6f), new Vector2(15.4f, 10.6f), new Vector2(12f, 16.6f) })
                { c.Shape(p => Circle(p, h, 3.2f), p => (p - h).magnitude > 2.3f ? dark : p.x + (h.y - p.y) < h.x - 1.1f ? Color.white : col); }
                break;
            case Mat.CoalLump: case Mat.Coal:
                Lump(c, C(0.20f, 0.20f, 0.22f), C(0.11f, 0.11f, 0.12f));
                break;
            default:
                if ((flags & MaterialDB.Gas) != 0)
                    c.Shape(p => Mathf.Min(Circle(p, new Vector2(8f, 10f), 4.8f), Mathf.Min(Circle(p, new Vector2(14.5f, 13f), 5.8f), Mathf.Min(Circle(p, new Vector2(18f, 9f), 4f), Box(p, 6f, 5.4f, 19f, 9f)))), light);
                else if ((flags & (MaterialDB.Fluid | MaterialDB.Granular)) == MaterialDB.Fluid)
                    c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 9f), 6.6f), Poly(p, new[] { new Vector2(6.1f, 12f), new Vector2(17.9f, 12f), new Vector2(12f, 22f) })), p => Circle(p, new Vector2(9.6f, 10f), 1.8f) < 0f ? light : col);
                else if ((flags & MaterialDB.Solid) != 0 && (flags & MaterialDB.Powder) == 0)
                    c.Shape(p => Box(p, 4f, 4f, 20f, 20f), p => Mathf.Repeat(p.x + 3f * Mathf.Floor(p.y / 4f), 8f) < 1f || Mathf.Repeat(p.y, 4f) < 0.9f ? dark : col);
                else
                {
                    var pile = new Vector2[]{new(1,3),new(5,10),new(10,14),new(14,14),new(21,8),new(23,3)};
                    c.Shape(q=>Poly(q,pile),q=>q.x>19-q.y*.5f || q.y<5 ? dark : col);
                    for(int k=0;k<4;k++)
                    {
                        float x=5+4*k,y=k==1 ? 10 : k==2 ? 8 : 6;
                        c.Shape(q=>Box(q,x,y,x+2.5f,y+1.25f),light);
                    }
                }
                break;
        }
        return c.Bake();
    }

    static void Lump(Canvas c, Color col, Color dark) =>
        c.Shape(p => Poly(p, new[] { new Vector2(3f, 7f), new Vector2(8f, 3f), new Vector2(18f, 3f), new Vector2(21.5f, 9f), new Vector2(18.5f, 17f), new Vector2(11f, 20.5f), new Vector2(4.5f, 15.5f) }), p => p.x - p.y > 5f || p.y < 5f ? dark : col);

    static readonly Color LeafCol = C(0.49f, 0.57f, 0.25f), LeafDark = C(0.13f, 0.30f, 0.26f), Clay = C(0.72f, 0.40f, 0.25f);

    static Texture2D MakeNursery()
    {
        var c = new Canvas();
        c.Shape(q => Box(q,2,4,22,20), C(0.105f,0.23f,0.24f));
        c.Shape(q => Box(q,1,19,23,21.5f), Steel);
        c.Shape(q => Box(q,2,2,22,5),Wood);
        foreach (float x in new[] { 7f,17f })
        {
            c.Shape(q => Seg(q,new Vector2(x,9),new Vector2(x,16),0.63f), LeafCol);
            c.Shape(q => Circle(q,new Vector2(x-1.7f,13),1.95f), C(0.51f,0.66f,0.28f));
            c.Shape(q => Circle(q,new Vector2(x+1.75f,15.6f),2.06f), C(0.66f,0.75f,0.34f));
            c.Shape(q => Box(q,x-3,5,x+3,10), Clay);
            c.Shape(q => Box(q,x-3.8f,9,x+3.8f,10.7f), Hazard);
        }
        return c.Bake();
    }

    /// Forester: a box of timber with earth at the bottom, a tree on it and a winch under the roof.
    static Texture2D MakeForester()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 4f, 2f, 20f, 22f), C(0.105f, 0.23f, 0.24f));
        c.Shape(p => Box(p, 4f, 1.5f, 20f, 6f), Clay);
        c.Shape(p => Seg(p, new Vector2(12f, 6f), new Vector2(12f, 11f), 0.9f), WoodDark);
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 12.6f), 3.1f), Mathf.Min(Circle(p, new Vector2(9f, 10.8f), 2.2f), Circle(p, new Vector2(15f, 10.8f), 2.2f))), LeafCol);
        c.Shape(p => Seg(p, new Vector2(12f, 20f), new Vector2(12f, 17.2f), 0.45f), Rope);
        c.Shape(p => Mathf.Min(Seg(p, new Vector2(12f, 17.4f), new Vector2(9.8f, 15.8f), 0.6f), Seg(p, new Vector2(12f, 17.4f), new Vector2(14.2f, 15.8f), 0.6f)), Steel);
        c.Shape(p => Mathf.Min(Box(p, 2.5f, 1f, 5f, 23f), Mathf.Min(Box(p, 19f, 1f, 21.5f, 23f), Box(p, 2.5f, 20.5f, 21.5f, 23f))), Wood);
        return c.Bake();
    }

    /// Planter: a bowl on legs whose rope reaches down to a tree.
    static Texture2D MakePlanter()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 8f, 17.5f, 16f, 21.5f), LeafDark);                                       // goods in the bowl
        c.Shape(p => Mathf.Min(Box(p, 6f, 11f, 8f, 23f), Mathf.Min(Box(p, 16f, 11f, 18f, 23f), Box(p, 6f, 15.5f, 18f, 17.5f))), Wood);
        c.Shape(p => Seg(p, new Vector2(12f, 15.5f), new Vector2(12f, 9f), 0.5f), Rope);
        c.Shape(p => Seg(p, new Vector2(12f, 1f), new Vector2(12f, 5f), 1f), WoodDark);
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 7.2f), 3f), Mathf.Min(Circle(p, new Vector2(8.8f, 5.6f), 2.3f), Circle(p, new Vector2(15.2f, 5.6f), 2.3f))), LeafCol);
        c.Shape(p => Circle(p,new Vector2(12,14),2.75f),SteelDark);
        c.Shape(p => Circle(p,new Vector2(12,14),1.65f),Hazard);
        c.Shape(p => Circle(p,new Vector2(12,14),0.83f),Black);
        c.Shape(p => Seg(p,new Vector2(9,11),new Vector2(6,7),0.81f),Steel);
        c.Shape(p => Seg(p,new Vector2(15,11),new Vector2(18,7),0.81f),Steel);
        return c.Bake();
    }

    /// Splitter: a belt that forks into a level and a rising one.
    static void Belt(Canvas c,Vector2 a,Vector2 b,int count,float radius)
    {
        var d = (b-a).normalized;
        var n = new Vector2(-d.y,d.x);
        c.Shape(q=>Seg(q,a,b,radius),Rubber);
        c.Shape(q=>Seg(q,a+n*radius,b+n*radius,.87f),
            q=>Mathf.Repeat(Vector2.Dot(q-a,d),3)<.5f ? WoodDark : Wood);
        c.Shape(q=>Seg(q,a-n*radius,b-n*radius,.57f),WoodDark);
        for(int i=0;i<count;i++)
        {
            var center=Vector2.Lerp(a,b,i/(count-1f));
            c.Shape(q=>Circle(q,center,radius*.72f),Steel);
            c.Shape(q=>Circle(q,center,radius*.31f),SteelDark);
        }
    }

    static Texture2D MakeSplitter()
    {
        var c = new Canvas();
        Belt(c,new Vector2(8,6),new Vector2(20,18),4,2.45f);
        Belt(c,new Vector2(4,6),new Vector2(20,6),4,2.5f);
        c.Shape(q=>Box(q,3,11,9,17),SteelDark);
        c.Shape(q=>Box(q,4,12,8,16),Hazard);
        return c.Bake();
    }

    /// Doser: a box with a dial on two legs over a belt, a piece on its way under it.
    static Texture2D MakeDoser()
    {
        var c = new Canvas();
        Belt(c,new Vector2(4,4),new Vector2(20,4),4,2.35f);
        c.Shape(q=>Box(q,1.5f,7,4.5f,10),Hazard);
        c.Shape(q=>Box(q,18.5f,7,21.5f,10),Hazard);
        c.Shape(q=>Box(q,5.6f,4,7.4f,14),SteelDark);
        c.Shape(q=>Box(q,16.6f,4,18.4f,14),SteelDark);
        c.Shape(q=>Box(q,4,12,20,22.5f),CopperCol);
        c.Shape(q=>Box(q,5.4f,13.4f,18.6f,21.1f),Rubber);
        c.Shape(q=>Circle(q,new Vector2(12,14.6f),1.1f),Spark);
        c.Shape(q=>Seg(q,new Vector2(12,14.6f),new Vector2(15.4f,19.2f),0.55f),Spark);
        return c.Bake();
    }

    // ------------------------------------------------------------ electricity
    static readonly Color CopperCol = C(0.82f, 0.47f, 0.27f), CopperDark = C(0.52f, 0.27f, 0.17f), Spark = C(1f, 0.83f, 0.27f);

    /// A flash of lightning; `off`: on a red sign, for what stands without current.
    static Texture2D MakeBolt(bool off)
    {
        var c = new Canvas();
        if (off)
        {
            c.Shape(p => Circle(p, new Vector2(12f, 12f), 11f), C(0.72f, 0.16f, 0.12f));
            c.Shape(p => Circle(p, new Vector2(12f, 12f), 8.8f), C(0.16f, 0.09f, 0.10f));
        }
        float k = off ? 0.72f : 1f;
        Vector2 At(float x, float y) => new Vector2(12f, 12f) + new Vector2(x - 12f, y - 12f) * k;
        c.Shape(p => Mathf.Min(Poly(p, new[] { At(13.5f, 23f), At(17.5f, 23f), At(14f, 13f), At(10f, 10f), At(5.5f, 10f) }), Poly(p, new[] { At(10f, 14f), At(18.5f, 14f), At(8.5f, 1f), At(10.8f, 10.5f) })), Spark);
        return c.Bake();
    }

    static Texture2D MakeDynamo(bool coils, bool whole)
    {
        var c = new Canvas(whole ? 3 : 4);
        var mid = new Vector2(12f, 12f);
        c.Shape(p => Mathf.Max(Circle(p, mid, 11.4f), -Circle(p, mid, 7.4f)), p => (p - mid).magnitude > 10.3f ? SteelDark : Steel);
        for (int i = 0; coils && i < 6; i++)
        {
            float a = (i + 0.5f) * Mathf.PI / 3f;
            Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a)), n = new Vector2(-d.y, d.x);
            c.Shape(p => Seg(p, mid + d * 7.6f, mid + d * 10f, 2.2f), p => Mathf.Repeat(Vector2.Dot(p - mid, d) * 1.4f, 1f) < 0.35f ? CopperDark : CopperCol);
        }
        if (whole) Magnet(c, mid, 6.4f, false);
        return c.Bake();
    }

    /// Two halves of a magnet, red with an N and blue with an S.
    static void Magnet(Canvas c, Vector2 mid, float r, bool steel)
    {
        c.Shape(p => Circle(p, mid, r), p => p.x < mid.x ? C(0.80f, 0.20f, 0.17f) : C(0.20f, 0.38f, 0.80f));
        if (steel) c.Shape(p => Mathf.Max(Circle(p, mid, r), -Circle(p, mid, r * 0.88f)), SteelEdge);
        float s = r / 11f;
        var white = C(0.96f, 0.96f, 0.98f);
        Vector2 L(float x, float y) => mid + new Vector2(x, y) * s;
        float w = 0.75f * s;
        c.Shape(p => Mathf.Min(Mathf.Min(Seg(p, L(-8f, -3f), L(-8f, 3f), w), Seg(p, L(-4.4f, -3f), L(-4.4f, 3f), w)), Seg(p, L(-8f, 3f), L(-4.4f, -3f), w)), white);
        c.Shape(p => Mathf.Min(Mathf.Min(Mathf.Min(Seg(p, L(8f, 3f), L(4.6f, 3f), w), Seg(p, L(4.6f, 3f), L(4.6f, 0f), w)), Mathf.Min(Seg(p, L(4.6f, 0f), L(8f, 0f), w), Seg(p, L(8f, 0f), L(8f, -3f), w))), Seg(p, L(8f, -3f), L(4.6f, -3f), w)), white);
        c.Shape(p => Circle(p, mid, 2.4f * s), Black);
    }

    static Texture2D MakeMagnet(bool steel) { var c = new Canvas(4); Magnet(c, new Vector2(12f, 12f), 11f, steel); return c.Bake(); }

    static Texture2D MakeGlow()
    {
        const int S = 32;
        var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            float d = new Vector2(x - 15.5f, y - 15.5f).magnitude / 16f;
            t.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(Mathf.Clamp01(1f - d), 1.5f)));
        }
        t.Apply();
        return t;
    }

    /// Accumulator: a steel case with two copper poles and the level of its charge.
    static Texture2D MakeAccumulator()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Box(p, 5f, 19f, 9f, 23f), Box(p, 15f, 19f, 19f, 23f)), CopperCol);
        c.Shape(p => Box(p, 2f, 1.5f, 22f, 20f), p => p.y > 17.5f ? Steel : SteelDark);
        c.Shape(p => Box(p, 5f, 4f, 13f, 16.5f), Black);
        for (int i = 0; i < 3; i++) { float y = 4.8f + i * 3.8f; c.Shape(p => Box(p, 5.8f, y, 12.2f, y + 2.9f), i < 2 ? Spark : C(0.25f, 0.27f, 0.32f)); }
        c.Shape(p => Mathf.Min(Box(p, 15.4f, 12f, 20f, 13.6f), Box(p, 16.9f, 10.5f, 18.5f, 15.1f)), Spark);
        return c.Bake();
    }

    static Texture2D MakePole()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 10.6f, 1f, 13.4f, 22f), Wood);
        c.Shape(p => Box(p, 4f, 16f, 20f, 18.6f), WoodDark);
        c.Shape(p => Mathf.Min(Box(p, 4.6f, 18.6f, 7f, 21.6f), Box(p, 17f, 18.6f, 19.4f, 21.6f)), SteelEdge);
        c.Shape(p => Mathf.Min(Seg(p, new Vector2(1f, 19.5f), new Vector2(5.8f, 21.5f), 0.5f), Seg(p, new Vector2(18.2f, 21.5f), new Vector2(23f, 19.5f), 0.5f)), CopperCol);
        return c.Bake();
    }

    /// Switch: a pole with a box and its lever, a wire on either side.
    static Texture2D MakeSwitch()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 10.8f, 0.8f, 13.2f, 10f), Wood);
        c.Shape(p => Mathf.Min(Seg(p, new Vector2(0.8f, 19f), new Vector2(6f, 21f), 0.8f), Seg(p, new Vector2(18f, 21f), new Vector2(23.2f, 19f), 0.8f)), CopperCol);
        c.Shape(p => Box(p, 4f, 18f, 20f, 20.4f), WoodDark);
        c.Shape(p => Mathf.Min(Box(p, 4.6f, 20f, 7.2f, 23f), Box(p, 16.8f, 20f, 19.4f, 23f)), SteelEdge);
        c.Shape(p => Box(p, 6.4f, 4.6f, 17.6f, 17.6f), SteelDark);
        c.Shape(p => Circle(p, new Vector2(12f, 9f), 2f), Steel);
        c.Shape(p => Seg(p, new Vector2(12f, 9f), new Vector2(15.4f, 15f), 1.1f), C(0.90f, 0.28f, 0.20f));
        return c.Bake();
    }

    /// Transformer: a ribbed tank with few thick turns on one side and many thin ones on the other.
    static Texture2D MakeTransformer()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Box(p, 4.6f, 16f, 7.4f, 19.4f), Box(p, 16.6f, 16f, 19.4f, 23f)), C(0.86f, 0.84f, 0.78f));
        c.Shape(p => Box(p, 1.5f, 1.5f, 22.5f, 17f), p => p.y > 15f ? Steel : SteelDark);
        c.Shape(p => Box(p, 3.4f, 3.2f, 20.6f, 14f), Black);
        c.Shape(p => Mathf.Max(Box(p, 5f, 4.2f, 19f, 13f), -Box(p, 8.4f, 6.6f, 15.6f, 10.6f)), Steel);
        for (int i = 0; i < 3; i++) { float y = 5f + i * 2.8f; c.Shape(p => Box(p, 3.8f, y, 9f, y + 1.8f), CopperCol); }
        for (int i = 0; i < 6; i++) { float y = 4.6f + i * 1.45f; c.Shape(p => Box(p, 15f, y, 20.2f, y + 0.75f), Spark); }
        return c.Bake();
    }

    /// The log: a wire that gives way in its middle and drips.
    static Texture2D MakeHotWire()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Seg(p, new Vector2(1.5f, 20f), new Vector2(9f, 13.5f), 1.3f), Seg(p, new Vector2(22.5f, 20f), new Vector2(15f, 13.5f), 1.3f)), CopperCol);
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(9.4f, 13f), 2.1f), Circle(p, new Vector2(14.6f, 13f), 2.1f)), C(1f, 0.55f, 0.15f));
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 8f), 1.9f), Circle(p, new Vector2(12.6f, 3.2f), 1.5f)), Spark);
        return c.Bake();
    }

    static Texture2D MakeWire()
    {
        var c = new Canvas();
        for (int i = 0; i < 8; i++)
        {
            Vector2 At(float t) => new Vector2(3.5f + 17f * t, 19f - 44f * t * (1f - t));
            Vector2 a = At(i / 8f), b = At((i + 1) / 8f);
            c.Shape(p => Seg(p, a, b, 1.15f), CopperCol);
        }
        c.Shape(p => Mathf.Min(Box(p, 1.2f, 17f, 5.8f, 22f), Box(p, 18.2f, 17f, 22.8f, 22f)), Spark);
        return c.Bake();
    }

    /// Well: a derrick with crossed braces, the rod down its middle and a drop of oil.
    static Texture2D MakeWell()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Seg(p, new Vector2(6.5f, 6f), new Vector2(10.2f, 21f), 1f), Seg(p, new Vector2(17.5f, 6f), new Vector2(13.8f, 21f), 1f)), Steel);
        c.Shape(p => Mathf.Min(Seg(p, new Vector2(7.6f, 9.5f), new Vector2(15.3f, 15f), 0.6f), Seg(p, new Vector2(16.4f, 9.5f), new Vector2(8.7f, 15f), 0.6f)), SteelDark);
        c.Shape(p => Box(p, 11.2f, 1f, 12.8f, 21f), SteelEdge);
        c.Shape(p => Box(p, 8f, 20f, 16f, 23f), Hazard);
        c.Shape(p => Box(p, 2f, 4.6f, 22f, 7f), WoodDark);
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 2.8f), 2.5f), Poly(p, new[] { new Vector2(9.9f, 3.8f), new Vector2(14.1f, 3.8f), new Vector2(12f, 8f) })), C(0.16f, 0.13f, 0.14f));
        return c.Bake();
    }

    /// Oil column: a tall vessel with a layer of its own colour at every outlet, a flame under it.
    static Texture2D MakeColumn()
    {
        var c = new Canvas();
        var cols = new[] { C(0.16f, 0.13f, 0.14f), C(0.70f, 0.60f, 0.18f), C(0.92f, 0.58f, 0.32f), C(0.62f, 0.80f, 0.92f) };
        for (int k = 0; k < 4; k++) { float y = 7.2f + k * 4f; c.Shape(p => Box(p, 14f, y, 22f, y + 2f), SteelDark); }
        c.Shape(p => Mathf.Min(Box(p, 5.5f, 5f, 15.5f, 20f), Circle(p, new Vector2(10.5f, 19.4f), 4.2f)), Steel);
        for (int k = 0; k < 4; k++) { float y = 6.6f + k * 4f; var col = cols[k]; c.Shape(p => Box(p, 7.2f, y, 13.8f, y + 3f), col); }
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(10.5f, 2.4f), 2.2f), Poly(p, new[] { new Vector2(8.4f, 2.8f), new Vector2(12.6f, 2.8f), new Vector2(10.5f, 6f) })), C(1f, 0.55f, 0.15f));
        return c.Bake();
    }

    /// Burner: a box with a pipe at its side and three tongues of flame.
    static Texture2D MakeBurner()
    {
        var c = new Canvas();
        for (int k = 0; k < 3; k++)
        {
            float x = 6.5f + k * 5.5f, h = k == 1 ? 22f : 18.5f;
            c.Shape(p => Mathf.Min(Circle(p, new Vector2(x, 11.6f), 2.6f), Poly(p, new[] { new Vector2(x - 2.4f, 12.4f), new Vector2(x + 2.4f, 12.4f), new Vector2(x, h) })), C(1f, 0.45f, 0.12f));
            c.Shape(p => Mathf.Min(Circle(p, new Vector2(x, 11f), 1.3f), Poly(p, new[] { new Vector2(x - 1.2f, 11.4f), new Vector2(x + 1.2f, 11.4f), new Vector2(x, h - 5f) })), C(1f, 0.88f, 0.45f));
        }
        c.Shape(p => Box(p, 0.8f, 3.6f, 5f, 6.6f), CopperCol);
        c.Shape(p => Box(p, 3f, 1.6f, 21.4f, 9f), Steel);
        c.Shape(p => Box(p, 5f, 3.6f, 19.4f, 5.4f), SteelDark);
        return c.Bake();
    }

    // hooked teeth of a shredder disc: they rise slowly and break off steeply, so the way it turns is seen
    static float Teeth(Vector2 p, Vector2 mid, float root, float tip, int count, float phase, bool flip)
    {
        var d = p - mid;
        float turn = Mathf.Repeat((flip ? -1f : 1f) * Mathf.Atan2(d.y, d.x) / (2f * Mathf.PI) * count + phase, 1f);
        return d.magnitude - (turn < 0.72f ? Mathf.Lerp(root, tip, turn / 0.72f) : Mathf.Lerp(tip, root, (turn - 0.72f) / 0.12f));
    }

    /// One rotor of the crusher seen from its end: a disc of hooked teeth, a paler one behind it, a square axle.
    static Texture2D MakeShredder()
    {
        var c = new Canvas();
        var mid = new Vector2(12f, 12f);
        c.Shape(p => Teeth(p, mid, 7.4f, 11.2f, 6, 0.5f, true), SteelDark);
        c.Shape(p => Teeth(p, mid, 7.0f, 11.4f, 6, 0f, true), p => (p - mid).magnitude > 8.6f ? SteelEdge : Steel);
        c.Shape(p => Circle(p, mid, 4.9f), SteelDark);
        c.Shape(p => Circle(p, mid, 3.7f), Hazard);
        c.Shape(p => Box(p, 10.4f, 10.4f, 13.6f, 13.6f), Black);
        return c.Bake();
    }

    /// Crusher: a hopper over two rotors that turn towards each other, sand falling out below.
    static Texture2D MakeMirrors()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 20f), 2.7f), Mathf.Min(Box(p, 11.4f, 21f, 12.6f, 24f), Mathf.Min(Seg(p, new Vector2(7f, 22f), new Vector2(8.4f, 21.2f), 0.5f), Seg(p, new Vector2(17f, 22f), new Vector2(15.6f, 21.2f), 0.5f)))), C(1f, 0.82f, 0.3f));
        for (int k = 0; k < 3; k++)
        {
            float x = 4.5f + k * 7.5f, t = (1 - k) * 0.55f;
            var d = new Vector2(Mathf.Cos(t), Mathf.Sin(t)) * 3f;
            var mid = new Vector2(x, 9.5f);
            c.Shape(p => Box(p, x - 0.6f, 2f, x + 0.6f, 9f), SteelDark);
            c.Shape(p => Seg(p, mid - d, mid + d, 1.3f), Steel);
            c.Shape(p => Seg(p, mid - d * 0.92f + Vector2.up * 0.5f, mid + d * 0.92f + Vector2.up * 0.5f, 0.75f), C(0.72f, 0.92f, 0.96f));
        }
        c.Shape(p => Box(p, 1f, 1f, 23f, 3.4f), Steel);
        return c.Bake();
    }

    static Texture2D MakeWind()
    {
        var c = new Canvas();
        Color pale = C(0.90f, 0.93f, 0.96f);
        var hub = new Vector2(12f, 14.5f);
        c.Shape(p => Poly(p, new[] { new Vector2(10.6f, 2f), new Vector2(13.4f, 2f), new Vector2(12.6f, 14f), new Vector2(11.4f, 14f) }), Steel);
        c.Shape(p => Box(p, 5f, 1f, 19f, 3.6f), SteelDark);
        for (int k = 0; k < 3; k++) { float a = Mathf.PI * (0.5f + k * 2f / 3f) + 0.25f; var e = hub + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 8.4f; c.Shape(p => Seg(p, hub, e, 1.15f), pale); }
        c.Shape(p => Circle(p, hub, 2f), Steel);
        return c.Bake();
    }

    static Texture2D MakeEmitter()
    {
        var c = new Canvas();
        Color hot = C(1f, 0.62f, 0.24f), pale = C(1f, 0.88f, 0.55f);
        c.Shape(p => Box(p, 2f, 3f, 22f, 9.5f), SteelDark);
        c.Shape(p => Box(p, 2f, 7f, 22f, 11f), hot);
        for (int k = 0; k < 3; k++)
        {
            float x = 5.5f + 6.5f * k;
            c.Shape(p => Mathf.Min(Box(p, x - 0.8f, 13f, x + 0.8f, 18.5f), Poly(p, new[] { new Vector2(x - 2.4f, 18f), new Vector2(x + 2.4f, 18f), new Vector2(x, 22f) })), pale);
        }
        return c.Bake();
    }

    static Texture2D MakePhoto()
    {
        var c = new Canvas();
        Color blue = C(0.20f, 0.33f, 0.66f), pale = C(0.66f, 0.86f, 0.90f), gold = C(1f, 0.83f, 0.30f);
        c.Shape(p => Box(p, 1.5f, 10f, 22.5f, 22.5f), CopperCol);
        for (int k = 0; k < 3; k++) { float x = 5f + 7f * k; c.Shape(p => Box(p, x - 2.7f, 11.5f, x + 2.7f, 16.5f), blue); }
        c.Shape(p => Box(p, 1f, 7.5f, 23f, 10.5f), pale);
        c.Shape(p => Poly(p, new[] { new Vector2(13.4f, 22.8f), new Vector2(8.6f, 16.6f), new Vector2(11.4f, 16.6f), new Vector2(10.2f, 12.4f), new Vector2(15.4f, 18.4f), new Vector2(12.6f, 18.4f) }), gold);
        for (int k = 0; k < 3; k++) { float x = 5f + 7f * k; c.Shape(p => Poly(p, new[] { new Vector2(x - 2.2f, 1.5f), new Vector2(x + 2.2f, 1.5f), new Vector2(x, 6f) }), C(1f, 0.62f, 0.24f)); }
        return c.Bake();
    }

    static Texture2D MakeKnife()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 4f, 1.5f, 20f, 22.5f), C(0.86f, 0.84f, 0.78f));
        foreach (float x in new[] { 8.2f, 15.8f })
        {
            c.Shape(p => Box(p, x - 1.5f, 17f, x + 1.5f, 20.8f), CopperCol);
            c.Shape(p => Box(p, x - 1.5f, 3.4f, x + 1.5f, 6.6f), CopperCol);
            c.Shape(p => Seg(p, new Vector2(x, 5f), new Vector2(x, 15f), 0.9f), CopperCol);
        }
        c.Shape(p => Seg(p, new Vector2(6.8f, 13f), new Vector2(17.2f, 13f), 1.1f), SteelDark);
        c.Shape(p => Seg(p, new Vector2(12f, 12.4f), new Vector2(12f, 8.2f), 1.5f), C(0.80f, 0.20f, 0.14f));
        return c.Bake();
    }

    static Texture2D MakeElectrode()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 6f, 16f, 18f, 23f), Steel);
        c.Shape(p => Box(p, 6f, 18.4f, 18f, 20.6f), CopperCol);
        c.Shape(p => Box(p, 9.4f, 7.5f, 14.6f, 16f), C(0.30f, 0.31f, 0.35f));
        c.Shape(p => Poly(p, new[] { new Vector2(10f, 8f), new Vector2(14f, 8f), new Vector2(12.6f, 5f), new Vector2(15.4f, 5.4f), new Vector2(9.6f, 0.6f), new Vector2(11.4f, 4f), new Vector2(8.8f, 4f) }), Spark);
        return c.Bake();
    }

    static Texture2D MakeCooler()
    {
        var c = new Canvas();
        Color cold = C(0.36f, 0.66f, 0.92f), hot = C(0.95f, 0.46f, 0.26f);
        c.Shape(p => Box(p, 2f, 5f, 22f, 19f), SteelDark);
        c.Shape(p => Box(p, 1f, 1.5f, 23f, 5.5f), cold);
        c.Shape(p => Box(p, 1f, 18.5f, 23f, 22.5f), hot);
        c.Shape(p => Circle(p, new Vector2(12f, 12f), 5f), Black);
        for (int k = 0; k < 4; k++) { float a = 0.4f + k * Mathf.PI * 0.5f; var e = new Vector2(12f, 12f) + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 3.7f; c.Shape(p => Seg(p, new Vector2(12f, 12f), e, 0.95f), Steel); }
        foreach (float x in new[] { 4.8f, 19.2f }) c.Shape(p => Mathf.Min(Box(p, x - 0.7f, 7f, x + 0.7f, 13.5f), Poly(p, new[] { new Vector2(x - 2.1f, 13f), new Vector2(x + 2.1f, 13f), new Vector2(x, 17f) })), hot);
        return c.Bake();
    }

    /// Sensors and logic: a sign in light lines, for the face of a small box.
    static void MakeDevices()
    {
        Color pale = C(0.90f, 0.93f, 0.96f), hot = C(0.95f, 0.38f, 0.25f), blue = C(0.40f, 0.72f, 0.95f), green = C(0.42f, 0.90f, 0.48f), gold = C(0.96f, 0.78f, 0.34f);
        Devices = new Texture2D[Enum.GetValues(typeof(DeviceKind)).Length];
        void Of(DeviceKind k, Action<Canvas> draw) { var c = new Canvas(); draw(c); Devices[(int)k] = c.Bake(); }
        void Line(Canvas c, Vector2 a, Vector2 b, float hw, Color col) => c.Shape(p => Seg(p, a, b, hw), col);
        Of(DeviceKind.Lever, c =>
        {
            Line(c, new Vector2(12f, 6f), new Vector2(17.5f, 18f), 1.5f, pale);
            c.Shape(p => Circle(p, new Vector2(17.8f, 19f), 3.4f), hot);
            c.Shape(p => Box(p, 4f, 2f, 20f, 7f), CopperCol);
        });
        Of(DeviceKind.Heat, c =>
        {
            Line(c, new Vector2(12f, 8f), new Vector2(12f, 20f), 3.2f, pale);
            c.Shape(p => Circle(p, new Vector2(12f, 6.5f), 5f), pale);
            c.Shape(p => Circle(p, new Vector2(12f, 6.5f), 3.4f), hot);
            Line(c, new Vector2(12f, 7f), new Vector2(12f, 15.5f), 1.5f, hot);
        });
        Of(DeviceKind.Matter, c =>
        {
            c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 9f), 6.6f), Poly(p, new[] { new Vector2(6f, 11.5f), new Vector2(12f, 22f), new Vector2(18f, 11.5f) })), blue);
            c.Shape(p => Circle(p, new Vector2(9.6f, 8f), 1.7f), pale);
        });
        Of(DeviceKind.Gauge, c =>
        {
            c.Shape(p => Mathf.Max(Circle(p, new Vector2(12f, 7f), 10f), 6f - p.y), pale);
            c.Shape(p => Mathf.Max(Circle(p, new Vector2(12f, 7f), 7.6f), 7.6f - p.y), Black);
            Line(c, new Vector2(12f, 8f), new Vector2(17f, 14f), 1.1f, hot);
            c.Shape(p => Circle(p, new Vector2(12f, 8f), 2f), hot);
        });
        Of(DeviceKind.Not, c =>
        {
            c.Shape(p => Poly(p, new[] { new Vector2(3f, 3.5f), new Vector2(3f, 20.5f), new Vector2(16f, 12f) }), pale);
            c.Shape(p => Circle(p, new Vector2(18.6f, 12f), 3.4f), hot);
        });
        Of(DeviceKind.Siren, c =>
        {
            c.Shape(p => Mathf.Min(Circle(p, new Vector2(12f, 14.5f), 6f), Poly(p, new[] { new Vector2(4f, 5.5f), new Vector2(6f, 14.5f), new Vector2(18f, 14.5f), new Vector2(20f, 5.5f) })), gold);
            c.Shape(p => Circle(p, new Vector2(12f, 4f), 2.3f), hot);
            c.Shape(p => Circle(p, new Vector2(12f, 21f), 1.6f), gold);
        });
        Of(DeviceKind.Logic, c =>
        {
            c.Shape(p => Mathf.Min(Box(p, 6f, 4f, 12f, 20f), Mathf.Max(Circle(p, new Vector2(12f, 12f), 8f), 12f - p.x)), gold);
            Line(c, new Vector2(1f, 16f), new Vector2(6f, 16f), 1f, pale);
            Line(c, new Vector2(1f, 8f), new Vector2(6f, 8f), 1f, pale);
            Line(c, new Vector2(20f, 12f), new Vector2(23f, 12f), 1f, pale);
        });
        Of(DeviceKind.Compare, c =>
        {
            Line(c, new Vector2(6f, 20f), new Vector2(18f, 13.5f), 1.6f, gold);
            Line(c, new Vector2(18f, 13.5f), new Vector2(6f, 7f), 1.6f, gold);
            Line(c, new Vector2(6f, 3f), new Vector2(18f, 3f), 1.5f, pale);
        });
        Of(DeviceKind.Math, c =>
        {
            Line(c, new Vector2(7f, 12.5f), new Vector2(7f, 21.5f), 1.3f, gold);
            Line(c, new Vector2(2.5f, 17f), new Vector2(11.5f, 17f), 1.3f, gold);
            Line(c, new Vector2(14f, 17f), new Vector2(21.5f, 17f), 1.3f, pale);
            Line(c, new Vector2(3.5f, 3f), new Vector2(10.5f, 9.5f), 1.3f, pale);
            Line(c, new Vector2(3.5f, 9.5f), new Vector2(10.5f, 3f), 1.3f, pale);
            Line(c, new Vector2(14f, 8f), new Vector2(21.5f, 8f), 1.3f, gold);
            Line(c, new Vector2(14f, 4f), new Vector2(21.5f, 4f), 1.3f, gold);
        });
        Of(DeviceKind.Memory, c =>
        {
            for (int k = 0; k < 3; k++)
            {
                float at = 6.5f + 5.5f * k;
                Line(c, new Vector2(1.5f, at), new Vector2(22.5f, at), 0.8f, pale);
            }
            c.Shape(p => Box(p, 5f, 3f, 19f, 21f), gold);
            c.Shape(p => Box(p, 7.4f, 5.4f, 16.6f, 18.6f), Black);
            c.Shape(p => Box(p, 9.6f, 9f, 14.4f, 15f), green);
        });
        Devices[(int)DeviceKind.Timer] = MakeClock();
        var w = new Canvas();
        Line(w, new Vector2(5f, 18f), new Vector2(12f, 9.5f), 1.1f, green);
        Line(w, new Vector2(12f, 9.5f), new Vector2(18f, 6f), 1.1f, green);
        w.Shape(p => Box(p, 1.5f, 14.5f, 8.5f, 21.5f), Steel);
        w.Shape(p => Circle(p, new Vector2(5f, 18f), 1.7f), green);
        w.Shape(p => Poly(p, new[] { new Vector2(14f, 9.5f), new Vector2(22.5f, 4f), new Vector2(12.5f, 2f) }), green);
        Signal = w.Bake();
    }

    static Texture2D MakeGate()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 9f, 9f, 22.6f, 15f), SteelEdge);
        c.Shape(p => Box(p, 20.4f, 8f, 23.2f, 16f), CopperCol);
        c.Shape(p => Box(p, 1f, 4f, 11f, 20f), Steel);
        c.Shape(p => Box(p, 3f, 9f, 11f, 15f), Black);
        c.Shape(p => Box(p, 4.4f, 10f, 11f, 14f), SteelEdge);
        foreach (var q in new[] { new Vector2(3f, 18f), new Vector2(9f, 18f), new Vector2(3f, 6f), new Vector2(9f, 6f) }) c.Shape(p => Circle(p, q, 0.9f), SteelDark);
        return c.Bake();
    }

    /// Big turbine: rows of blades one behind the other on a shaft.
    static Texture2D MakeBigTurbine()
    {
        var c = new Canvas();
        for (int k = 3; k >= 0; k--)
        {
            var at = new Vector2(8.6f + 2.4f * k, 9.6f + 1.7f * k);
            float size = 8f - 0.45f * k;
            var blade = k == 0 ? SteelEdge : Color.Lerp(Steel, Black, 0.18f * k);
            if (k > 0) c.Shape(p => Mathf.Abs(Circle(p, at, size)) - 0.35f, Color.Lerp(blade, Black, 0.3f));
            for (int b = 0; b < 8; b++)
            {
                float a = (b + k * 0.25f) * Mathf.PI / 4f + 0.2f;
                c.Shape(p => Seg(p, at, at + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * size, 0.8f), blade);
            }
            c.Shape(p => Circle(p, at, 2.4f), k == 0 ? Hazard : SteelDark);
        }
        return c.Bake();
    }

    /// Enricher: centrifuges in a row, what is in them greener from one to the next.
    static Texture2D MakeEnricher()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 1f, 2f, 23f, 5f), Steel);
        c.Shape(p => Box(p, 1f, 19f, 23f, 22f), Steel);
        for (int k = 0; k < 3; k++)
        {
            float x = 5.2f + k * 6.8f;
            c.Shape(p => Box(p, x - 2.4f, 5f, x + 2.4f, 19f), SteelDark);
            c.Shape(p => Box(p, x - 1.5f, 6f, x + 1.5f, 10f + 3.4f * k), Color.Lerp(C(0.47f, 0.52f, 0.36f), C(0.45f, 0.86f, 0.30f), k * 0.5f));
            c.Shape(p => Box(p, x - 1.2f, 19f, x + 1.2f, 20.6f), SteelEdge);
        }
        return c.Bake();
    }

    /// Mixer: a drum on feet, paddles in what it stirs.
    static Texture2D MakeMixer()
    {
        var c = new Canvas();
        var hub = new Vector2(12f, 12.4f);
        foreach (float x in new[] { 5f, 19f }) c.Shape(p => Box(p, x - 2.4f, 1f, x + 2.4f, 6f), SteelDark);
        c.Shape(p => Circle(p, hub, 10f), Steel);
        c.Shape(p => Circle(p, hub, 8f), p => p.y < 13f ? C(0.62f, 0.38f, 0.26f) : C(0.10f, 0.13f, 0.18f));
        for (int k = 0; k < 3; k++)
        {
            float a = 0.5f + k * Mathf.PI * 2f / 3f;
            c.Shape(p => Seg(p, hub, hub + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 6.4f, 1f), SteelEdge);
        }
        c.Shape(p => Circle(p, hub, 1.9f), SteelDark);
        c.Shape(p => Box(p, 1f, 20.6f, 8f, 23f), C(0.25f, 0.62f, 0.88f));
        return c.Bake();
    }

    static Texture2D MakeDrive()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 14.5f, 2f, 22.5f, 22f), C(0.40f, 0.43f, 0.48f));                 // what it pushes
        foreach (float y in new[] { 8.7f, 15.3f }) c.Shape(p => Box(p, 14.5f, y - 0.4f, 22.5f, y + 0.4f), SteelDark);
        c.Shape(p => Box(p, 7f, 9.6f, 13f, 14.4f), SteelEdge);
        c.Shape(p => Box(p, 11.6f, 4f, 14.2f, 20f), CopperCol);
        c.Shape(p => Box(p, 1f, 5.5f, 9f, 18.5f), Steel);
        foreach (float x in new[] { 3f, 6.6f }) c.Shape(p => Box(p, x - 0.6f, 5.5f, x + 0.6f, 18.5f), SteelDark);
        return c.Bake();
    }

    static Texture2D MakeCrusher()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 6.5f, 17.5f, 17.5f, 21.5f), C(0.45f, 0.51f, 0.60f));
        c.Shape(p => Mathf.Min(Poly(p, new[] { new Vector2(1f, 23f), new Vector2(3.6f, 23f), new Vector2(3.6f, 5f), new Vector2(1f, 5f) }), Poly(p, new[] { new Vector2(23f, 23f), new Vector2(20.4f, 23f), new Vector2(20.4f, 5f), new Vector2(23f, 5f) })), Hazard);
        c.Shape(p => Teeth(p, new Vector2(7.7f, 12.5f), 3.4f, 5.6f, 6, 0f, true), SteelEdge);
        c.Shape(p => Teeth(p, new Vector2(16.3f, 12.5f), 3.4f, 5.6f, 6, 0.5f, false), SteelEdge);
        foreach (float x in new[] { 7.7f, 16.3f }) c.Shape(p => Circle(p, new Vector2(x, 12.5f), 1.7f), SteelDark);
        c.Shape(p => Box(p, 1f, 1f, 23f, 3.4f), Steel);
        foreach (var q in new[] { new Vector2(9f, 4.4f), new Vector2(12f, 5.4f), new Vector2(15f, 4.4f), new Vector2(12f, 8f) }) c.Shape(p => Box(p, q.x - 1f, q.y - 1f, q.x + 1f, q.y + 1f), C(0.77f, 0.65f, 0.42f));
        return c.Bake();
    }

    static readonly Color Flow = C(0.25f, 0.62f, 0.88f);

    /// Pipe: an elbow with couplings and the water seen in it.
    static Texture2D MakePipe()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Box(p, 1f, 13f, 17f, 20f), Box(p, 10f, 2f, 17f, 20f)), CopperCol);
        c.Shape(p => Mathf.Min(Box(p, 1f, 14.9f, 15.1f, 18.1f), Box(p, 11.9f, 2f, 15.1f, 18.1f)), Flow);
        c.Shape(p => Mathf.Min(Box(p, 1f, 12f, 3.6f, 21f), Box(p, 9f, 1.4f, 18f, 4f)), SteelDark);
        return c.Bake();
    }

    /// Pneumatic tube: two mouths, a glass bend between them, goods in it.
    static Texture2D MakeTube()
    {
        var c = new Canvas();
        c.Shape(p => Mathf.Min(Box(p, 4f, 4f, 11f, 21f), Box(p, 4f, 14f, 21f, 21f)), Steel);
        c.Shape(p => Mathf.Min(Box(p, 5.7f, 4f, 9.3f, 19.3f), Box(p, 5.7f, 15.7f, 21f, 19.3f)), Black);
        c.Shape(p => Mathf.Min(Box(p, 3f, 9.2f, 12f, 11f), Box(p, 14f, 13f, 15.8f, 22f)), SteelDark);
        c.Shape(p => Mathf.Min(Box(p, 6.2f, 6f, 8.8f, 8.4f), Box(p, 6.2f, 12.2f, 8.8f, 14.6f)), Hazard);
        c.Shape(p => Box(p, 11f, 16.3f, 13.4f, 18.7f), Hazard);
        c.Shape(p => Box(p, 2.4f, 0.8f, 12.6f, 5f), SteelDark);
        c.Shape(p => Box(p, 19f, 12.4f, 23.2f, 22.6f), SteelDark);
        return c.Bake();
    }

    /// Tap: a red hand wheel on a stub over a piece of pipe.
    static Texture2D MakeTap()
    {
        var c = new Canvas();
        c.Shape(p => Box(p, 1f, 4f, 23f, 11f), CopperCol);
        c.Shape(p => Box(p, 1f, 5.9f, 23f, 9.1f), Flow);
        c.Shape(p => Mathf.Min(Box(p, 6.5f, 2.5f, 17.5f, 12.5f), Box(p, 10.6f, 12f, 13.4f, 18f)), SteelDark);
        c.Shape(p => Mathf.Min(Box(p, 5f, 17f, 19f, 20.4f), Circle(p, new Vector2(12f, 18.7f), 2.6f)), C(0.86f, 0.24f, 0.20f));
        return c.Bake();
    }

    static Texture2D MakePump(bool body, bool wheel)
    {
        var c = new Canvas(body && wheel ? 3 : 4);
        if (body)
        {
            c.Shape(p => Mathf.Min(Box(p, 0.8f, 8f, 23.2f, 16f), Box(p, 4f, 1f, 20f, 4f)), SteelDark);
            c.Shape(p => Circle(p, new Vector2(12f, 12f), 10f), Steel);
            c.Shape(p => Circle(p, new Vector2(12f, 12f), 7.6f), Black);
        }
        if (wheel)
        {
            float r = body ? 6.6f : 11.4f;
            for (int k = 0; k < 5; k++)
            {
                float a = k * Mathf.PI * 0.4f;
                Vector2 o = new Vector2(12f, 12f), q = o + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r * 0.86f, m = o + new Vector2(Mathf.Cos(a + 0.6f), Mathf.Sin(a + 0.6f)) * r * 0.5f;
                c.Shape(p => Mathf.Min(Seg(p, o, m, r * 0.13f), Seg(p, m, q, r * 0.12f)), Flow);
            }
            c.Shape(p => Circle(p, new Vector2(12f, 12f), r * 0.27f), SteelEdge);
        }
        return c.Bake();
    }

    static Texture2D MakeCrossing()
    {
        var c = new Canvas();
        Belt(c,new Vector2(4,18),new Vector2(20,6),5,2.5f);
        Belt(c,new Vector2(4,6),new Vector2(20,18),5,2.5f);
        c.Shape(q=>Circle(q,new Vector2(12,12),3.1f),SteelDark);
        c.Shape(q=>Circle(q,new Vector2(12,12),1.9f),Hazard);
        return c.Bake();
    }

    static readonly Color Rock = new Color(0.36f, 0.43f, 0.54f), RockDark = new Color(0.21f, 0.25f, 0.34f), Melt = new Color(1f, 0.62f, 0.18f);

    /// Casting machine: a cup of melt pouring into moulds on a line.
    static Texture2D MakeCaster()
    {
        var c = new Canvas();
        Belt(c,new Vector2(4,4),new Vector2(20,4),4,2.35f);
        var crucible = new Vector2[]{new(1,18),new(12,22),new(16,18),new(13,17),new(12,12),new(6,11)};
        c.Shape(q=>Poly(q,crucible),Rock);
        c.Shape(q=>Seg(q,new Vector2(3,18),new Vector2(12,21),1.3f),SteelDark);
        c.Shape(q=>Circle(q,new Vector2(7,15),2.1f),SteelDark);
        c.Shape(q=>Circle(q,new Vector2(7,15),1.1f),SteelEdge);
        c.Shape(q=>Seg(q,new Vector2(11,21),new Vector2(16,18),1.2f),FlameOut);
        c.Shape(q=>Seg(q,new Vector2(16,18),new Vector2(16,9),1.14f),Melt);
        c.Shape(q=>Box(q,10,6.5f,22,11),Steel);
        c.Shape(q=>Box(q,11.5f,9,20.5f,11),Melt);
        return c.Bake();
    }

    /// Trough: a tall-walled channel with liquid showing over the wall.
    static Texture2D MakeTrough(bool diag)
    {
        var c = new Canvas();
        float K(Vector2 p) => diag ? p.y - (p.x - 12f) * 0.75f : p.y;
        float Band(Vector2 p, float x0, float y0, float x1, float y1) { p.y = K(p); return Box(p, x0, y0, x1, y1); }
        c.Shape(p => Band(p, 1.5f, 12f, 22.5f, 16.5f), Melt);
        c.Shape(p => Band(p, 1f, 7f, 23f, 14f), p => Mathf.Repeat(p.x, 7f) < 1f ? RockDark : Rock);
        c.Shape(p => Band(p, 1f, 5f, 23f, 7f), RockDark);
        return c.Bake();
    }

    /// A closed miner's lamp; without the flame it is the frame drawn over the flickering one in the world.
    static Texture2D MakeLamp(bool flame)
    {
        var c = new Canvas();
        c.Shape(q=>Mathf.Abs(Vector2.Distance(q,new Vector2(12,19.5f))-3.2f)-.6f,SteelDark);
        if (flame)
        {
            c.Shape(q=>Box(q,6,5,18,18),C(.93f,.55f,.20f));
            c.Shape(q=>Circle(q,new Vector2(12,10),3.6f),FlameMid);
            c.Shape(q=>Poly(q,new Vector2[]{new(8.8f,11),new(12,17),new(15.2f,11)}),FlameMid);
            c.Shape(q=>Circle(q,new Vector2(12,9.4f),2),FlameCore);
        }
        c.Shape(q=>Box(q,4,2,20,5.4f),Steel);
        c.Shape(q=>Box(q,4,2,20,3.2f),SteelDark);
        c.Shape(q=>Box(q,5,17.4f,19,20),Steel);
        foreach (float x in new[]{5.6f,18.4f}) c.Shape(q=>Box(q,x-1,4,x+1,19),SteelDark);
        c.Shape(q=>Box(q,11.5f,5,12.5f,18),SteelDark);
        c.Shape(q=>Box(q,5,11,19,12),SteelDark);
        return c.Bake();
    }

    // ------------------------------------------------------------ the log of events
    public static Texture2D Log;
    static Texture2D[] alerts;
    /// By DeviceKind.
    public static Texture2D[] Devices;
    public static Texture2D Signal;
    /// What an entry of the log is about (Alerts).
    public static Texture2D Alert(Alerts.Kind kind) => alerts[(int)kind];

    static Texture2D MakeFlame()
    {
        var c = new Canvas();
        var flame = new Vector2[]{new(8,2),new(3.5f,7),new(3.5f,13),new(7,11),new(7.5f,16),new(12.5f,22.5f),new(13,17),new(16.5f,12.5f),new(18.5f,16),new(20.5f,10),new(19,5),new(15.5f,2)};
        var heart = new Vector2[]{new(9,2.5f),new(6.5f,7.5f),new(10.5f,9),new(12,14.5f),new(16.5f,8.5f),new(15,2.5f)};
        c.Shape(q=>Poly(q,flame),FlameOut);
        c.Shape(q=>Poly(q,heart),FlameMid);
        c.Shape(q=>Circle(q,new Vector2(12,5),2.4f),FlameCore);
        return c.Bake();
    }

    /// A machine with a crack through it.
    static Texture2D MakeWreck()
    {
        var c = new Canvas();
        c.Shape(q=>Box(q,3,3,21,17),Steel);
        c.Shape(q=>Box(q,2,16,22,19.5f),SteelDark);
        c.Shape(q=>Box(q,6,6,18,13),SteelEdge);
        var crack = new Vector2[]{new(13.5f,21),new(10,14.5f),new(14,11.5f),new(9.5f,7),new(12,2)};
        for(int i=1;i<crack.Length;i++){ var a=crack[i-1]; var b=crack[i]; c.Shape(q=>Seg(q,a,b,1.1f),Black); }
        return c.Bake();
    }

    /// Water over a belt.
    static Texture2D MakeFlood()
    {
        var c = new Canvas();
        Belt(c,new Vector2(5,5),new Vector2(19,5),4,3);
        var tip = new Vector2[]{new(8.2f,15),new(12,22.5f),new(15.8f,15)};
        c.Shape(q=>Mathf.Min(Circle(q,new Vector2(12,14),4.2f),Poly(q,tip)),C(0.30f,0.60f,0.95f));
        c.Shape(q=>Circle(q,new Vector2(10.4f,13.4f),1.2f),C(0.80f,0.92f,1f));
        return c.Bake();
    }

    static Texture2D MakeEye()
    {
        var c = new Canvas();
        // two arcs that meet at the corners
        c.Shape(q=>Mathf.Max(Circle(q,new Vector2(12,5),12.4f),Circle(q,new Vector2(12,19),12.4f)),C(0.90f,0.92f,0.95f));
        c.Shape(q=>Circle(q,new Vector2(12,12),4f),C(0.35f,0.42f,0.55f));
        c.Shape(q=>Circle(q,new Vector2(12,12),1.9f),Black);
        c.Shape(q=>Seg(q,new Vector2(4,3.5f),new Vector2(20,20.5f),1.2f),C(0.80f,0.22f,0.16f));
        return c.Bake();
    }

    static Texture2D MakeCloud()
    {
        var c = new Canvas();
        var bolt = new Vector2[]{new(13,12),new(8.5f,6),new(11.5f,6),new(9.5f,1),new(16,7.6f),new(13,7.6f),new(15.5f,12)};
        c.Shape(q=>Poly(q,bolt),C(1f,0.82f,0.28f));
        c.Shape(q=>Mathf.Min(Mathf.Min(Circle(q,new Vector2(7,14),4.2f),Circle(q,new Vector2(12.5f,16.5f),5.2f)),Mathf.Min(Circle(q,new Vector2(18,14),3.8f),Box(q,7,10.2f,18,14))),C(0.42f,0.48f,0.58f));
        return c.Bake();
    }

    static Texture2D MakeFlag()
    {
        var c = new Canvas();
        c.Shape(q=>Box(q,5,2,7.2f,22),Wood);
        var cloth = new Vector2[]{new(7.2f,21.5f),new(20.5f,17.2f),new(7.2f,11.5f)};
        c.Shape(q=>Poly(q,cloth),C(0.30f,0.66f,0.36f));
        return c.Bake();
    }

    static Texture2D MakeClock()
    {
        var c = new Canvas();
        c.Shape(q=>Circle(q,new Vector2(12,12),9.5f),SteelDark);
        c.Shape(q=>Circle(q,new Vector2(12,12),7.4f),C(0.93f,0.94f,0.90f));
        c.Shape(q=>Seg(q,new Vector2(12,12),new Vector2(12,17),0.9f),Black);
        c.Shape(q=>Seg(q,new Vector2(12,12),new Vector2(15.4f,10),0.9f),Black);
        return c.Bake();
    }

    static Texture2D MakeLog()
    {
        var c = new Canvas();
        c.Shape(q=>Box(q,4,2,20,22),C(0.88f,0.86f,0.78f));
        c.Shape(q=>Box(q,4,2,7,22),C(0.62f,0.30f,0.20f));
        for(int k=0;k<4;k++){ float y=17.6f-4*k; c.Shape(q=>Box(q,9,y-0.7f,k==3?14:18,y+0.7f),C(0.42f,0.42f,0.42f)); }
        return c.Bake();
    }

    static Texture2D MakeCoin()
    {
        var c = new Canvas();
        c.Shape(p => Circle(p, new Vector2(12f, 12f), 9.5f), C(0.86f, 0.60f, 0.10f));
        c.Shape(p => Circle(p, new Vector2(12f, 12f), 7f), C(1f, 0.82f, 0.28f));
        c.Shape(p => Box(p, 10.6f, 7.5f, 13.4f, 16.5f), C(0.80f, 0.54f, 0.08f));
        return c.Bake();
    }

    static Texture2D MakeDrill()
    {
        var c = new Canvas();
        for(int x=4;x<=20;x+=16)
        {
            c.Shape(q=>Box(q,x-1.6f,3,x+1.6f,22),Wood);
            c.Shape(q=>Box(q,x-2,2,x+2,5),Steel);
            c.Shape(q=>Box(q,x-2,19,x+2,22),Steel);
        }
        c.Shape(q=>Box(q,4,13,20,16),Steel);
        c.Shape(q=>Box(q,11,7,13,14),Rope);
        c.Shape(q=>Box(q,8,12,16,17),SteelDark);
        c.Shape(q=>Box(q,9,13,15,16),q=>Mathf.Repeat(q.x,2)<.62f ? SteelDark : Steel);
        for(int x=9;x<=15;x+=3)
            c.Shape(q=>Box(q,x-1.25f,x==12 ? 1 : 2,x+1.25f,6),SteelEdge);
        c.Shape(q=>Box(q,7,5,17,9),q=>Mathf.Repeat(q.x-q.y*.55f,4)<2 ? Hazard : Rubber);
        return c.Bake();
    }

    /// The drill with three bits in a row.
    static Texture2D MakeBigDrill()
    {
        var c = new Canvas();
        for(int x=2;x<=22;x+=20)
        {
            c.Shape(q=>Box(q,x-1.4f,3,x+1.4f,22),Steel);
            c.Shape(q=>Box(q,x-1.8f,2,x+1.8f,5),SteelDark);
        }
        c.Shape(q=>Box(q,2,14,22,17),Steel);
        c.Shape(q=>Box(q,9,13,15,18),SteelDark);
        c.Shape(q=>Box(q,10,14,14,17),q=>Mathf.Repeat(q.x,2)<.62f ? SteelDark : Steel);
        c.Shape(q=>Box(q,11,9,13,14),Rope);
        for(int k=0;k<3;k++)
        {
            float x=6.6f+k*5.4f;
            for(int j=-1;j<=1;j++) { float a=x+j*1.5f, low=j==0 ? 1 : 2; c.Shape(q=>Box(q,a-.65f,low,a+.65f,6),SteelEdge); }
        }
        c.Shape(q=>Box(q,4,5,20,9),q=>Mathf.Repeat(q.x-q.y*.55f,4)<2 ? Hazard : Rubber);
        return c.Bake();
    }

    static Texture2D MakeConveyor(bool diagonal)
    {
        var c = new Canvas();
        var a = diagonal ? new Vector2(5,5) : new Vector2(4,9);
        var b = diagonal ? new Vector2(19,17) : new Vector2(20,9);
        Belt(c,a,b,4,3);
        var dir = (b-a).normalized;
        var n = new Vector2(-dir.y,dir.x);
        var center = (a+b)*.5f+n*8;
        ArrowMark(c,false,Hazard,q=>new Vector2(Vector2.Dot(q-center,dir),Vector2.Dot(q-center,n))*1.65f);
        return c.Bake();
    }

    // ------------------------------------------------------------ cracks
    /// Stages of a breaking block: a random crack network grows from a few seeds; stage k shows the first
    /// (k + 1) / stages of it.
    static Texture2D[] MakeCracks(int stages, int size, int seed)
    {
        var rng = new System.Random(seed);
        var order = new List<Vector2Int>();
        var used = new HashSet<int>();
        var walkers = new List<(Vector2 p, Vector2 d, int life)>();
        for (int k = 0; k < 3; k++)
        {
            var p = new Vector2(size * (0.3f + 0.4f * (float)rng.NextDouble()), size * (0.3f + 0.4f * (float)rng.NextDouble()));
            float a = (float)rng.NextDouble() * 6.283f;
            walkers.Add((p, new Vector2(Mathf.Cos(a), Mathf.Sin(a)), 14 + rng.Next(10)));
            walkers.Add((p, -new Vector2(Mathf.Cos(a), Mathf.Sin(a)), 14 + rng.Next(10)));
        }
        while (walkers.Count > 0 && order.Count < size * size / 3)
        {
            var w = walkers[0];
            walkers.RemoveAt(0);
            var ip = new Vector2Int(Mathf.FloorToInt(w.p.x), Mathf.FloorToInt(w.p.y));
            if (ip.x < 0 || ip.y < 0 || ip.x >= size || ip.y >= size || w.life <= 0) continue;
            if (used.Add(ip.y * size + ip.x)) order.Add(ip);
            float turn = ((float)rng.NextDouble() - 0.5f) * 0.9f;
            var d = new Vector2(w.d.x * Mathf.Cos(turn) - w.d.y * Mathf.Sin(turn), w.d.x * Mathf.Sin(turn) + w.d.y * Mathf.Cos(turn));
            walkers.Add((w.p + d, d, w.life - 1));
            if (rng.NextDouble() < 0.09)   // branch
            {
                float bt = (rng.NextDouble() < 0.5 ? 1f : -1f) * (0.6f + 0.5f * (float)rng.NextDouble());
                var bd = new Vector2(d.x * Mathf.Cos(bt) - d.y * Mathf.Sin(bt), d.x * Mathf.Sin(bt) + d.y * Mathf.Cos(bt));
                walkers.Add((w.p + bd, bd, w.life / 2 + 3));
            }
        }
        var tex = new Texture2D[stages];
        for (int s = 0; s < stages; s++)
        {
            int n = Mathf.RoundToInt(order.Count * (s + 1f) / stages);
            var px = new Color[size * size];
            for (int i = 0; i < n; i++)
            {
                var p = order[i];
                px[p.y * size + p.x] = new Color(0.03f, 0.02f, 0.02f, 0.85f);
                int hx = Mathf.Min(size - 1, p.x + 1), hy = Mathf.Max(0, p.y - 1);
                if (px[hy * size + hx].a < 0.1f) px[hy * size + hx] = new Color(1f, 1f, 1f, 0.18f);   // lit lip of the crack
            }
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels(px);
            t.Apply();
            tex[s] = t;
        }
        return tex;
    }
}
