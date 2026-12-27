using UnityEngine;

/// Procedural sound effects (no audio assets): synthesised once at start-up, played with a little random
/// pitch so repeated hits do not sound identical.
public class GameAudio
{
    public enum Sfx { ChopWood, DigDirt, HitStone, Crumble, TreeFall, Pickup, DropPile, Dismantle, Place, Ignite, Launch, Coins, StepDone, Thunder, Rumble, Alarm, Radar, Count }

    const int Rate = 44100;
    readonly AudioClip[] clips = new AudioClip[(int)Sfx.Count];
    readonly AudioSource[] sources;
    int next;
    public float Volume = 0.8f;

    public GameAudio(GameObject host)
    {
        sources = new AudioSource[6];
        for (int i = 0; i < sources.Length; i++)
        {
            sources[i] = host.AddComponent<AudioSource>();
            sources[i].playOnAwake = false;
            sources[i].spatialBlend = 0f;
        }
        clips[(int)Sfx.ChopWood] = Make("chop", 0.22f, ChopWood);
        clips[(int)Sfx.DigDirt] = Make("dig", 0.26f, DigDirt);
        clips[(int)Sfx.HitStone] = Make("stone", 0.32f, HitStone);
        clips[(int)Sfx.Crumble] = Make("crumble", 0.55f, Crumble);
        clips[(int)Sfx.TreeFall] = Make("treefall", 1.4f, TreeFall);
        clips[(int)Sfx.Pickup] = Make("pickup", 0.16f, (t, r) => Shuffle(t, r, 0.16f, 2200f));
        clips[(int)Sfx.DropPile] = Make("drop", 0.3f, (t, r) => Shuffle(t, r, 0.3f, 900f) * 1.2f);
        clips[(int)Sfx.Dismantle] = Make("dismantle", 0.18f, Dismantle);
        clips[(int)Sfx.Ignite] = Make("ignite", 0.6f, Ignite);
        clips[(int)Sfx.Launch] = Make("launch", 1.5f, Launch);
        clips[(int)Sfx.Coins] = Make("coins", 0.9f, Coins);
        clips[(int)Sfx.StepDone] = Make("step", 0.7f, (t, r) => Sin(t, 659.3f) * Mathf.Exp(-t * 9f) + (t > 0.11f ? Sin(t, 987.8f) * Mathf.Exp(-(t - 0.11f) * 7f) * 0.9f : 0f));
        clips[(int)Sfx.Thunder] = Make("thunder", 3f, (t, r) => Thunder(t, r, true));
        clips[(int)Sfx.Rumble] = Make("rumble", 3f, (t, r) => Thunder(t, r, false));
        clips[(int)Sfx.Radar] = Make("radar", 0.9f, (t, r) => Sin(t, 1480f - 520f * t) * Mathf.Exp(-t * 6f) * 0.5f + (t > 0.28f ? Sin(t, 1480f - 520f * t) * Mathf.Exp(-(t - 0.28f) * 9f) * 0.18f : 0f));
        clips[(int)Sfx.Alarm] = Make("alarm", 0.62f, (t, r) => Tone(t, 784f, 0.2f) + Tone(t - 0.27f, 622.3f, 0.32f));
        clips[(int)Sfx.Place] = Make("place", 0.12f, (t, r) => Mathf.Sin(t * 2f * Mathf.PI * 520f) * Mathf.Exp(-t * 45f) * 0.6f + Noise(r) * Mathf.Exp(-t * 300f) * 0.3f);
    }

    public void Play(Sfx s, float volume = 1f, float pitchSpread = 0.08f)
    {
        var src = sources[next];
        next = (next + 1) % sources.Length;
        src.pitch = 1f + Random.Range(-pitchSpread, pitchSpread);
        src.PlayOneShot(clips[(int)s], Volume * volume);
    }

    public void PlayHit(MaterialDB.HitSound h, float volume = 1f)
    {
        switch (h)
        {
            case MaterialDB.HitSound.Wood: Play(Sfx.ChopWood, volume); break;
            case MaterialDB.HitSound.Dirt: Play(Sfx.DigDirt, volume); break;
            case MaterialDB.HitSound.Stone: Play(Sfx.HitStone, volume); break;
        }
    }

    // ------------------------------------------------------------ synthesis
    delegate float Gen(float t, System.Random rng);

    static AudioClip Make(string name, float seconds, Gen g)
    {
        int n = Mathf.CeilToInt(seconds * Rate);
        var data = new float[n];
        var rng = new System.Random(name.GetHashCode());
        float peak = 1e-4f;
        for (int i = 0; i < n; i++) { data[i] = g(i / (float)Rate, rng); peak = Mathf.Max(peak, Mathf.Abs(data[i])); }
        float fade = Rate * 0.01f;
        for (int i = 0; i < n; i++)
        {
            data[i] *= 0.9f / peak;
            if (i > n - fade) data[i] *= (n - i) / fade;   // no click at the end
        }
        var clip = AudioClip.Create(name, n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    static float Noise(System.Random r) => (float)r.NextDouble() * 2f - 1f;

    // one-pole low-pass state per generator (generators run sequentially, one clip at a time)
    static float lp1, lp2;
    static float LowPass(ref float s, float x, float cutoff) { float a = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / Rate); s += a * (x - s); return s; }

    static float Sin(float t, float f) => Mathf.Sin(2f * Mathf.PI * f * t);

    /// One note of the alarm: a soft reed, it starts and ends without a click.
    static float Tone(float t, float f, float len) =>
        t < 0f || t > len ? 0f : (Sin(t, f) + 0.35f * Sin(t, 2f * f) + 0.2f * Sin(t, 3f * f)) * Mathf.Min(1f, t * 90f) * Mathf.Min(1f, (len - t) * 25f);

    /// Axe into wood: a hollow knock (wood resonances), a sharp bite at the start.
    static float ChopWood(float t, System.Random r)
    {
        if (t == 0) lp1 = lp2 = 0;
        float body = Sin(t, 185f) * Mathf.Exp(-t * 30f) + 0.6f * Sin(t, 297f) * Mathf.Exp(-t * 38f) + 0.35f * Sin(t, 476f) * Mathf.Exp(-t * 55f);
        float thump = Sin(t, 85f) * Mathf.Exp(-t * 45f) * 0.8f;
        float n = Noise(r);
        float bite = (n - LowPass(ref lp1, n, 2500f)) * Mathf.Exp(-t * 260f) * 1.4f;
        float crunch = LowPass(ref lp2, n, 1500f) * Mathf.Exp(-t * 25f) * 0.5f;
        return body + thump + bite + crunch;
    }

    /// Shovel into soil: a crunchy burst of low noise made of small grains, a soft thud.
    static float DigDirt(float t, System.Random r)
    {
        if (t == 0) { lp1 = lp2 = 0; }
        float n = Noise(r);
        float grains = 0.55f + 0.45f * Mathf.Sin(t * 2f * Mathf.PI * 70f + Mathf.Sin(t * 400f) * 2f);
        float env = Mathf.Min(1f, t * 200f) * Mathf.Exp(-t * 14f);
        float crunch = LowPass(ref lp1, LowPass(ref lp2, n, 1400f), 1800f) * grains * env * 3f;
        float thud = Sin(t, 65f) * Mathf.Exp(-t * 30f) * 0.9f;
        return crunch + thud;
    }

    /// Pick on rock: a bright inharmonic clink with a short knock.
    static float HitStone(float t, System.Random r)
    {
        if (t == 0) lp1 = 0;
        float ring = Sin(t, 1870f) * Mathf.Exp(-t * 22f) + 0.7f * Sin(t, 2740f) * Mathf.Exp(-t * 30f)
                   + 0.45f * Sin(t, 4130f) * Mathf.Exp(-t * 42f) + 0.25f * Sin(t, 5390f) * Mathf.Exp(-t * 60f);
        float n = Noise(r);
        float tick = (n - LowPass(ref lp1, n, 3000f)) * Mathf.Exp(-t * 400f) * 2f;
        float knock = Sin(t, 310f) * Mathf.Exp(-t * 70f) * 0.8f;
        return ring * 0.55f + tick + knock;
    }

    /// A block giving way: a rumble of falling grains.
    static float Crumble(float t, System.Random r)
    {
        if (t == 0) { lp1 = lp2 = 0; }
        float n = Noise(r);
        float grains = r.NextDouble() < 0.02 ? Noise(r) * 4f : 0f;
        float env = Mathf.Min(1f, t * 60f) * Mathf.Exp(-t * 6f);
        return (LowPass(ref lp1, n, 700f) * 3f + LowPass(ref lp2, grains, 2500f)) * env + Sin(t, 55f) * Mathf.Exp(-t * 12f) * 0.6f;
    }

    /// Felled tree: cracking fibres, a creak, then the crash.
    static float TreeFall(float t, System.Random r)
    {
        if (t == 0) { lp1 = lp2 = 0; }
        float n = Noise(r);
        float crack = (r.NextDouble() < 0.012 * Mathf.Exp(-t * 2f) ? Noise(r) * 6f : 0f);
        float crackle = LowPass(ref lp1, crack, 3000f) * (t < 0.7f ? 1f : 0.3f);
        float creak = Sin(t, 220f - 90f * t + 6f * Mathf.Sin(t * 60f)) * Mathf.Clamp01(t * 4f) * Mathf.Exp(-t * 2.5f) * 0.25f;
        float ct = t - 0.8f;
        float crash = ct > 0 ? (LowPass(ref lp2, n, 600f) * 3f + Sin(ct, 48f)) * Mathf.Exp(-ct * 6f) : 0f;
        return crackle + creak + crash;
    }

    /// Loose material shifting (pickup / drop).
    static float Shuffle(float t, System.Random r, float len, float cutoff)
    {
        if (t == 0) { lp1 = 0; }
        float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / len)) * Mathf.Exp(-t * 6f);
        return LowPass(ref lp1, Noise(r), cutoff) * env * 2f;
    }

    /// Lighting a fire: two quick strikes of flint on steel (bright scrapes and sparks), then the soft whoosh
    /// and crackle of catching flame.
    static float Ignite(float t, System.Random r)
    {
        if (t == 0) { lp1 = lp2 = 0; }
        float n = Noise(r);
        float hi = n - LowPass(ref lp1, n, 3500f);
        float strike = 0f;
        for (int k = 0; k < 2; k++)
        {
            float st = t - k * 0.07f;
            if (st >= 0 && st < 0.05f) strike += hi * Mathf.Exp(-st * 90f) * (1.6f - k * 0.4f) + Sin(st, 3900f + k * 700f) * Mathf.Exp(-st * 120f) * 0.4f;
        }
        float sparks = r.NextDouble() < 0.02 * Mathf.Exp(-t * 5f) ? Noise(r) * 2.5f : 0f;
        float ft = t - 0.12f;
        float whoosh = ft > 0 ? LowPass(ref lp2, n, 500f + 900f * Mathf.Exp(-ft * 6f)) * Mathf.Min(1f, ft * 14f) * Mathf.Exp(-ft * 4.5f) * 3.5f : 0f;
        float crackle = ft > 0 && r.NextDouble() < 0.01 ? Noise(r) * 1.4f : 0f;
        return strike + sparks + whoosh + crackle;
    }

    /// Mass driver: the snap of the coils, a deep thump and the air tearing behind the capsule.
    static float Launch(float t, System.Random r)
    {
        if (t == 0) lp1 = lp2 = 0;
        float n = Noise(r);
        float snap = (n - LowPass(ref lp1, n, 2600f)) * Mathf.Exp(-t * 55f) * 1.3f;
        float zap = Mathf.Sin(2f * Mathf.PI * (70f * t + 100f * (1f - Mathf.Exp(-t * 9f)))) * Mathf.Exp(-t * 7f) * 0.7f;      // 970 -> 70 Hz
        float boom = Mathf.Sin(2f * Mathf.PI * (38f * t + 6.4f * (1f - Mathf.Exp(-t * 14f)))) * Mathf.Exp(-t * 3.6f) * 1.5f;   // 128 -> 38 Hz
        float air = LowPass(ref lp2, n, 300f + 2200f * Mathf.Exp(-t * 3f)) * Mathf.Min(1f, t * 30f) * Mathf.Exp(-t * 3.2f) * 2.2f;
        return snap + zap + boom + air;
    }

    /// Lightning: a dry crack, then a roll that comes in waves and dies away. From afar only the roll is left, and duller.
    static float Thunder(float t, System.Random r, bool near)
    {
        if (t == 0) lp1 = lp2 = 0;
        float n = Noise(r);
        float waves = 0.55f + 0.3f * Sin(t, 1.7f) + 0.25f * Sin(t, 4.3f) * Mathf.Exp(-t * 0.5f);
        float roll = LowPass(ref lp1, n, near ? 160f + 500f * Mathf.Exp(-t * 3f) : 110f) * waves * Mathf.Min(1f, t * (near ? 40f : 3f)) * Mathf.Exp(-t * (near ? 1.5f : 1.2f)) * 5f;
        if (!near) return roll;
        float crack = (n - LowPass(ref lp2, n, 1800f)) * (Mathf.Exp(-t * 16f) + (t > 0.09f ? 0.7f * Mathf.Exp(-(t - 0.09f) * 22f) : 0f)) * 0.9f;
        return roll + crack + Sin(t, 44f) * Mathf.Exp(-t * 3f) * 0.8f;
    }

    /// Money: a few small bells one after the other, up a major chord.
    static float Coins(float t, System.Random r)
    {
        float s = 0f;
        for (int k = 0; k < 4; k++)
        {
            float bt = t - k * 0.075f, f = k == 0 ? 1568f : k == 1 ? 1976f : k == 2 ? 2349f : 3136f;
            if (bt < 0f) continue;
            float hit = Mathf.Min(1f, bt * 900f);
            s += hit * (Sin(bt, f) * Mathf.Exp(-bt * 7f) + 0.45f * Sin(bt, f * 2.76f) * Mathf.Exp(-bt * 16f) + 0.2f * Sin(bt, f * 5.4f) * Mathf.Exp(-bt * 34f)) * (k == 3 ? 1f : 0.65f);
        }
        return s;
    }

    /// Dismantling: a ratchet click and a light metal tap.
    static float Dismantle(float t, System.Random r)
    {
        float clicks = 0f;
        for (int k = 0; k < 3; k++)
        {
            float ct = t - k * 0.035f;
            if (ct >= 0) clicks += Noise(r) * Mathf.Exp(-ct * 600f);
        }
        float tap = Sin(t, 1250f) * Mathf.Exp(-t * 35f) * 0.4f + Sin(t, 640f) * Mathf.Exp(-t * 25f) * 0.4f;
        return clicks + tap;
    }
}
