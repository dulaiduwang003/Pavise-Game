enum Cue
{
    Shot, Distant, Impact, Boom, Foot, Skid, Click, Jet, Stick, Beep,
    ScarShot, Engine, Thud, Ding, Ping, Groan, Shout, Screech, Rotor,
    ShotgunShot, LmgShot, RailShot, CannonShot,
    CueCount
};
struct SoundEvent { Cue Kind; float Volume, Pan; };
struct SoundBus
{
    SoundEvent Events[128];
    volatile int32_t Read, Write;
    volatile long Active, Failed;
    volatile int32_t Quiet;
    int32_t FootQuiet;
    volatile int32_t RotorLevel;
};

void Emit(SoundBus& bus, Cue kind, float volume, float pan = 0)
{
    if (!__atomic_load_n(&bus.Active, __ATOMIC_ACQUIRE)) return;
    int32_t i = __atomic_load_n(&bus.Write, __ATOMIC_RELAXED);
    int32_t next = (i + 1) & 127;
    if (next == __atomic_load_n(&bus.Read, __ATOMIC_ACQUIRE)) return;
    if (bus.Quiet >= 10) return;
    if (kind == Foot)
    {
        if (bus.FootQuiet >= 10) return;
        volume *= 1 - 0.1f * bus.FootQuiet;
    }
    bus.Events[i] = { kind, volume * (1 - 0.1f * bus.Quiet), Clamp(pan, -1, 1) };
    __atomic_store_n(&bus.Write, next, __ATOMIC_RELEASE);
}

const int Rate = 48000, Block = 384, BankLength = Rate;
struct SoundBank
{
    float Sample[CueCount][BankLength];
    int Length[CueCount];
};
struct Voice { int Offset, End; float Left, Right; const float* Data; };
struct SoundMixer
{
    SoundBank Bank;
    Voice Voices[20];
    int RotorCursor;
    float RotorGain;
};

bool IsGunshot(Cue cue)
{
    return cue == Shot || cue == Distant || cue == ScarShot || (cue >= ShotgunShot && cue <= CannonShot);
}

void MakeOriginalEffects(SoundBank& bank)
{
    Random rng = { 0x6e2b37 };
    const float duration[] = { 0.42f, 0.36f, 0.12f, 0.96f, 0.16f, 0.83f, 0.12f, 0.26f, 0.14f, 0.07f, 0.6f, 0.45f, 0.22f, 0.45f, 0.3f, 0.92f, 0.5f, 0.66f, 1.0f };
    static_assert(sizeof(duration) / sizeof(duration[0]) == Rotor + 1, "cue lengths");
    for (int k = 0; k <= Rotor; ++k) bank.Length[k] = static_cast<int>(duration[k] * Rate);
    float low = 0, mid = 0, bass = 0, sole = 0, fabric = 0;
    for (int i = 0; i < bank.Length[Boom]; ++i)
    {
        float t = static_cast<float>(i) / Rate;
        float noise = rng.Range(-1, 1);
        low += 0.035f * (noise - low);
        mid += 0.32f * (noise - mid);
        bass += 0.012f * (low - bass);
        float hit = Sin(2 * Pi * (90 * t + 1.85f * (1 - ExpNeg(65 * t))));
        float attack = Smooth(t * 650);
        float echo = i > 3610 ? bank.Sample[Shot][i - 3610] * 0.19f : 0;
        if (i > 5870) echo += bank.Sample[Shot][i - 5870] * 0.10f;
        float body = Sin(t * 697 + 0.35f * Sin(t * 194)) * 0.47f + Sin(t * 415) * 0.38f;
        float click = 0.21f * Sin(t * 4100) + 0.1f * Sin(t * 6100);
        float snap = (mid - low) * 0.4f + click + 0.38f * Sin(t * 1971);
        bank.Sample[Shot][i] = attack * (snap * ExpNeg(170 * t) + (hit * 0.52f + body) * ExpNeg(29 * t)
            + (low * 1.25f + 0.22f * Sin(t * 1260)) * ExpNeg(38 * t) + bass * 1.5f * ExpNeg(14 * t)) + echo;
        bank.Sample[Distant][i] = attack * (mid * 0.18f * ExpNeg(72 * t) + (1.1f * low + body * 0.72f) * ExpNeg(24 * t));
        float confirm = Max(0, t - 0.015f);
        bank.Sample[Impact][i] = Smooth(confirm * 400) * (0.65f * Sin(confirm * 3600)
            + 0.24f * Sin(confirm * 5400) + low) * ExpNeg(52 * confirm);
        bank.Sample[Boom][i] = Smooth(t * 160) * ((bass * 5 + Sin(t * 318) * 0.36f) * ExpNeg(5.8f * t)
            + (low * 2 + mid * 0.45f) * ExpNeg(9 * t));
        sole += 0.045f * (low - sole);
        fabric += 0.04f * (sole - fabric);
        float toe = Max(0.0f, t - 0.044f);
        float heel = Smooth(t * 85) * ExpNeg(t * 30);
        float roll = Smooth(toe * 65) * ExpNeg(toe * 30);
        bank.Sample[Foot][i] = heel * (0.30f * Sin(t * 2 * Pi * 78) + 1.65f * fabric)
            + roll * (0.13f * Sin(toe * 2 * Pi * 105) + 1.2f * sole);
        bank.Sample[Skid][i] = (mid * 0.25f + low + bass) * Smooth(t * 55) * Smooth((0.83f - t) * 3.5f)
            * (0.85f + 0.15f * Sin(t * 87));
        bank.Sample[Click][i] = (0.36f * mid + 0.42f * Sin(t * 3900)) * ExpNeg(t * 122);
        if (i > 2450) bank.Sample[Click][i] += bank.Sample[Click][i-2450] * 0.55f;
        bank.Sample[Jet][i] = (mid * 0.24f + low * 1.35f + 0.18f * Sin(t * 520 + 0.8f * Sin(t * 61)))
            * Smooth(t * 30) * Smooth((0.26f - t) * 30);
        bank.Sample[Stick][i] = (low * 2.2f + 0.5f * Sin(t * 1150) + 0.3f * Sin(t * 2930)) * ExpNeg(t * 38) * Smooth(t * 900);
        bank.Sample[ScarShot][i] = attack * ((mid * 0.42f + low * 1.8f + 0.29f * Sin(t * 1420)) * ExpNeg(34 * t)
            + (0.74f * hit + 0.56f * Sin(t * 445) + 1.4f * bass) * ExpNeg(17 * t)) + echo * 0.5f;
        float edge = Smooth(t * 25) * Smooth((0.45f - t) * 25);
        bank.Sample[Engine][i] = edge * (Sin(t * 2 * Pi * 38 + 0.6f * Sin(t * 2 * Pi * 19)) * 0.55f + low * 1.8f) * (0.75f + 0.25f * Sin(t * 2 * Pi * 12));
        bank.Sample[Beep][i] = 0.38f * Sin(t * 2 * Pi * 880) * Smooth(t * 130) * Smooth((0.07f - t) * 95);
        bank.Sample[Thud][i] = attack * ((low * 3.2f + Sin(t * 2 * Pi * 140) * 0.9f) * ExpNeg(22 * t) + mid * 0.5f * ExpNeg(90 * t)) * Smooth((0.22f - t) * 40);
        float later = Max(0, t - 0.07f);
        bank.Sample[Ding][i] = (0.29f * Sin(t * 2 * Pi * 550) * ExpNeg(13 * t) * Smooth(t * 170)
            + (t > 0.07f ? 0.23f * Sin(later * 2 * Pi * 825) * ExpNeg(12 * later) * Smooth(later * 170) : 0) + low * 1.4f * ExpNeg(25 * t)) * Smooth((0.45f - t) * 30);
        bank.Sample[Ping][i] = 0.35f * (Sin(t * 2 * Pi * 980) + 0.22f * Sin(t * 2 * Pi * 1470)) * ExpNeg(18 * t) * Smooth(t * 200) * Smooth((0.3f - t) * 30);
    }
    auto formant = [](float f, float center, float width) { float d = (f - center) / width; return 1.0f / (1.0f + d * d); };
    struct VoiceSpec { Cue Kind; float F0, F1, Jitter, A, B, C, Noise; };
    const VoiceSpec specs[3] = { { Groan, 92, 64, 0.18f, 480, 1050, 2400, 0.55f }, { Shout, 185, 140, 0.04f, 760, 1250, 2650, 0.25f }, { Screech, 215, 280, 0.08f, 740, 1450, 2150, 0.39f } };
    for (const VoiceSpec& v : specs)
    {
        int length = bank.Length[v.Kind];
        float phase = 0, rough = 0, breath = 0;
        for (int i = 0; i < length; ++i)
        {
            float t = static_cast<float>(i) / Rate, k = t / (length / static_cast<float>(Rate));
            float wobble = Sin(t * 2 * Pi * 5.5f) * 0.04f + Sin(t * 2 * Pi * 13) * v.Jitter * 0.5f;
            float f0 = Lerp(v.F0, v.F1, k) * (1 + wobble);
            phase += f0 / Rate;
            if (phase > 1) phase -= 1;
            float sum = 0;
            for (int h = 1; h <= 24; ++h)
            {
                float f = h * f0;
                if (f > 5000) break;
                float gain = formant(f, v.A, 120) + 0.55f * formant(f, v.B, 180) + 0.19f * formant(f, v.C, 260);
                sum += gain * Sin(2 * Pi * h * phase) / Sqrt(static_cast<float>(h));
            }
            float noise = rng.Range(-1, 1);
            rough += 0.25f * (noise - rough);
            breath += 0.6f * (noise - breath);
            float rattle = v.Kind == Groan ? 0.6f + 0.4f * Sin(t * 2 * Pi * 23 + 3 * Sin(t * 7)) : 1;
            float env = Smooth(k * (v.Kind == Shout ? 14.0f : 5.0f)) * Smooth((1 - k) * (v.Kind == Shout ? 5.0f : 3.0f));
            bank.Sample[v.Kind][i] = env * rattle * (sum * 0.16f + (rough * 0.68f + breath * 0.12f) * v.Noise * (0.6f + 0.4f * Sin(2 * Pi * phase)));
        }
    }

    for (int i = 0; i < bank.Length[Rotor]; ++i)
    {
        float a = (2 * Pi / Rate) * i;
        float blade = 18 * a + 0.28f * Sin(2 * a) + 0.10f * Sin(3 * a);
        float pulse = 0.5f - 0.5f * Cos(blade);
        float beat = 0.79f + 0.21f * Sin(9 * a + 0.34f * Sin(a));
        float rumble = 0.40f * Sin(3 * blade) + 0.14f * Sin(89 * a + 0.75f * Sin(3 * a))
            + 0.08f * Sin(119 * a + 0.5f * Sin(2 * a));
        bank.Sample[Rotor][i] = pulse * beat * rumble;
    }
    bank.Sample[Rotor][0] = bank.Sample[Rotor][bank.Length[Rotor] - 1] = 0;

    for (int k = 0; k <= Rotor; ++k)
    {
        if (k == Rotor) continue;
        float dc = 0, first = 0, second = 0;
        float amount = k == Foot ? 0.055f : k == Skid ? 0.11f : k == Screech || k == Shout || k == Groan ? 0.23f : 0.33f;
        float gain = k == Boom || k == Engine || k == Screech ? 0.68f : k == Foot || k == Distant ? 1.0f : 0.86f;
        for (int i = 0; i < bank.Length[k]; ++i)
        {
            float& sample = bank.Sample[k][i];
            dc += 0.003f * (sample - dc);
            first += amount * (sample - dc - first);
            second += amount * (first - second);
            sample = gain * second * Smooth(i / 72.0f) * Smooth((bank.Length[k] - i - 1) / 480.0f);
        }
    }
}

struct SvfFilter
{
    float Ic1, Ic2;
    void Step(float in, float cutoffHz, float q, float& lp, float& bp, float& hp)
    {
        float f = Clamp(cutoffHz, 18.0f, 17500.0f) * (1.0f / Rate);
        float w = Pi * f;
        float w2 = w * w;
        float g = w * (1.0f + w2 * (0.3333333f + 0.1333333f * w2));
        float k = 1.0f / Max(0.25f, q);
        float a1 = 1.0f / (1.0f + g * (g + k));
        float a2 = g * a1;
        float v3 = in - Ic2;
        float v1 = a1 * Ic1 + a2 * v3;
        float v2 = Ic2 + g * v1;
        Ic1 = 2.0f * v1 - Ic1;
        Ic2 = 2.0f * v2 - Ic2;
        lp = v2;
        bp = v1;
        hp = in - k * v1 - v2;
    }
};

float SoftSat(float x) { return x / Sqrt(1.0f + x * x); }

void MakeGunshots(SoundBank& bank)
{
    {
        Random rng = { 0x006e2b37 };
        bank.Length[Shot] = static_cast<int>(0.38f * Rate);
        SvfFilter crackF = {}, blastF = {}, tailF = {};
        float phPunch = 0, phCrack = 0;
        for (int i = 0; i < bank.Length[Shot]; ++i)
        {
            float t = static_cast<float>(i) / Rate;
            float n = rng.Range(-1.0f, 1.0f);
            float fPunch = 54.0f + 235.0f * ExpNeg(115.0f * t);
            phPunch += fPunch / Rate;
            float fCrack = 900.0f + 2200.0f * ExpNeg(680.0f * t);
            phCrack += fCrack / Rate;

            float lp, bpCrack, hp, lpBlast, bpBlast;
            crackF.Step(n, 2450.0f, 1.4f, lp, bpCrack, hp);
            blastF.Step(n, 420.0f + 1650.0f * ExpNeg(75.0f * t), 0.9f, lpBlast, bpBlast, hp);

            float nWave = (bpCrack * 1.15f + 0.65f * Sin(2 * Pi * phCrack)) * ExpNeg(540.0f * t);
            float chest = Sin(2 * Pi * phPunch) * ExpNeg(42.0f * t);
            float powder = (lpBlast * 0.85f + bpBlast * 0.70f) * ExpNeg(58.0f * t);
            float bt = Max(0.0f, t - 0.036f);
            float bolt = t > 0.036f ? Smooth(bt * 1200.0f) * (0.14f * Sin(2 * Pi * 1920.0f * bt) + 0.09f * Sin(2 * Pi * 3140.0f * bt)) * ExpNeg(170.0f * bt) : 0.0f;

            float raw = SoftSat((nWave * 1.45f + chest * 1.35f + powder * 1.25f) * Smooth(t * 1400.0f)) * 0.92f + bolt;
            float refl = 0.0f;
            if (i > 2496) refl += bank.Sample[Shot][i - 2496] * 0.22f;
            if (i > 5184) refl += bank.Sample[Shot][i - 5184] * 0.13f;
            if (i > 8640) refl += bank.Sample[Shot][i - 8640] * 0.07f;
            float rlp, rbp, rhp;
            tailF.Step(refl, 1150.0f, 0.7f, rlp, rbp, rhp);
            bank.Sample[Shot][i] = raw + rlp;
        }
    }

    {
        Random rng = { 0x69027380 };
        bank.Length[Distant] = static_cast<int>(0.44f * Rate);
        SvfFilter airF = {}, echoF = {};
        float ph = 0;
        for (int i = 0; i < bank.Length[Distant]; ++i)
        {
            float t = static_cast<float>(i) / Rate;
            float n = rng.Range(-1.0f, 1.0f);
            ph += (66.0f + 145.0f * ExpNeg(105.0f * t)) / Rate;
            float lp, bp, hp;
            airF.Step(n, 380.0f + 820.0f * ExpNeg(90.0f * t), 1.1f, lp, bp, hp);
            float pop = Smooth(t * 900.0f) * (0.72f * Sin(2 * Pi * ph) * ExpNeg(46.0f * t) + (lp * 0.65f + bp * 0.55f) * ExpNeg(64.0f * t));
            float refl = (i > 3950 ? bank.Sample[Distant][i - 3950] * 0.30f : 0.0f) + (i > 8150 ? bank.Sample[Distant][i - 8150] * 0.16f : 0.0f);
            float elp, ebp, ehp;
            echoF.Step(refl, 520.0f, 0.7f, elp, ebp, ehp);
            bank.Sample[Distant][i] = SoftSat(pop * 1.15f) * 0.72f + elp;
        }
    }

    {
        Random rng = { 0xca2c4fe3 };
        bank.Length[ScarShot] = static_cast<int>(0.50f * Rate);
        SvfFilter crackF = {}, bodyF = {}, tailF = {};
        float phSub = 0, phSnap = 0;
        for (int i = 0; i < bank.Length[ScarShot]; ++i)
        {
            float t = static_cast<float>(i) / Rate;
            float n = rng.Range(-1.0f, 1.0f);
            phSub += (40.0f + 185.0f * ExpNeg(82.0f * t)) / Rate;
            phSnap += (720.0f + 1900.0f * ExpNeg(520.0f * t)) / Rate;

            float lpC, bpC, hpC, lpB, bpB, hpB;
            crackF.Step(n, 2150.0f, 1.5f, lpC, bpC, hpC);
            bodyF.Step(n, 320.0f + 1350.0f * ExpNeg(55.0f * t), 0.95f, lpB, bpB, hpB);

            float crack = (bpC * 1.1f + 0.6f * Sin(2 * Pi * phSnap)) * ExpNeg(430.0f * t);
            float heavy = 1.45f * Sin(2 * Pi * phSub) * ExpNeg(27.0f * t) + (lpB * 1.05f + bpB * 0.65f) * ExpNeg(42.0f * t);
            float rt = Max(0.0f, t - 0.042f);
            float ring = t > 0.042f ? Smooth(rt * 1100.0f) * (0.13f * Sin(2 * Pi * 1460.0f * rt) + 0.08f * Sin(2 * Pi * 2380.0f * rt)) * ExpNeg(95.0f * rt) : 0.0f;

            float raw = SoftSat(Smooth(t * 1300.0f) * (crack * 1.35f + heavy * 1.25f)) * 0.94f + ring;
            float refl = (i > 2950 ? bank.Sample[ScarShot][i - 2950] * 0.24f : 0.0f)
                       + (i > 6400 ? bank.Sample[ScarShot][i - 6400] * 0.14f : 0.0f)
                       + (i > 10800 ? bank.Sample[ScarShot][i - 10800] * 0.08f : 0.0f);
            float rlp, rbp, rhp;
            tailF.Step(refl, 880.0f, 0.7f, rlp, rbp, rhp);
            bank.Sample[ScarShot][i] = raw + rlp;
        }
    }

    {
        Random rng = { 0x7bbdd3ba };
        bank.Length[ShotgunShot] = static_cast<int>(0.58f * Rate);
        SvfFilter blastF = {}, pumpF = {}, tailF = {};
        float phBoom = 0;
        for (int i = 0; i < bank.Length[ShotgunShot]; ++i)
        {
            float t = static_cast<float>(i) / Rate;
            float n = rng.Range(-1.0f, 1.0f);
            phBoom += (36.0f + 160.0f * ExpNeg(70.0f * t)) / Rate;
            float lp, bp, hp;
            blastF.Step(n, 360.0f + 2100.0f * ExpNeg(52.0f * t), 0.85f, lp, bp, hp);

            float shot = Smooth(t * 1500.0f) * (1.45f * Sin(2 * Pi * phBoom) * ExpNeg(24.0f * t)
                + (lp * 1.15f + bp * 0.95f) * ExpNeg(36.0f * t));
            float pump = 0.0f;
            float plp, pbp, php;
            pumpF.Step(n, t < 0.31f ? 1650.0f : 2350.0f, 2.4f, plp, pbp, php);
            if (t >= 0.255f && t < 0.320f)
            {
                float u = t - 0.255f;
                pump += Smooth(u * 900.0f) * (pbp * 0.45f + 0.22f * Sin(2 * Pi * 1420.0f * u)) * ExpNeg(75.0f * u);
            }
            else if (t >= 0.335f && t < 0.410f)
            {
                float u = t - 0.335f;
                pump += Smooth(u * 1100.0f) * (pbp * 0.42f + 0.26f * Sin(2 * Pi * 2180.0f * u)) * ExpNeg(85.0f * u);
            }
            float refl = (i > 2700 ? bank.Sample[ShotgunShot][i - 2700] * 0.20f : 0.0f)
                       + (i > 5900 ? bank.Sample[ShotgunShot][i - 5900] * 0.11f : 0.0f);
            float rlp, rbp, rhp;
            tailF.Step(refl, 820.0f, 0.7f, rlp, rbp, rhp);
            bank.Sample[ShotgunShot][i] = SoftSat(shot * 1.25f) * 0.92f + pump + rlp;
        }
    }

    {
        Random rng = { 0xd7b35ee7 };
        bank.Length[LmgShot] = static_cast<int>(0.32f * Rate);
        SvfFilter barkF = {};
        float ph = 0;
        for (int i = 0; i < bank.Length[LmgShot]; ++i)
        {
            float t = static_cast<float>(i) / Rate;
            float n = rng.Range(-1.0f, 1.0f);
            ph += (58.0f + 210.0f * ExpNeg(125.0f * t)) / Rate;
            float lp, bp, hp;
            barkF.Step(n, 520.0f + 1900.0f * ExpNeg(90.0f * t), 1.15f, lp, bp, hp);

            float bark = Smooth(t * 1500.0f) * (1.25f * Sin(2 * Pi * ph) * ExpNeg(48.0f * t) + (lp * 0.85f + bp * 0.85f) * ExpNeg(68.0f * t));
            float lt = Max(0.0f, t - 0.024f);
            float link = t > 0.024f ? Smooth(lt * 1400.0f) * (0.16f * Sin(2 * Pi * 3280.0f * lt) + 0.11f * Sin(2 * Pi * 4820.0f * lt)) * ExpNeg(180.0f * lt) : 0.0f;
            float echo = i > 2600 ? bank.Sample[LmgShot][i - 2600] * 0.16f : 0.0f;
            bank.Sample[LmgShot][i] = SoftSat(bark * 1.3f) * 0.90f + link + echo;
        }
    }

    {
        Random rng = { 0x641c77ae };
        bank.Length[RailShot] = static_cast<int>(0.56f * Rate);
        SvfFilter plasmaF = {};
        float phZip = 0, phSlam = 0;
        for (int i = 0; i < bank.Length[RailShot]; ++i)
        {
            float t = static_cast<float>(i) / Rate;
            float n = rng.Range(-1.0f, 1.0f);
            float out = 0.0f;
            if (t < 0.020f)
            {
                float k = t / 0.020f;
                phZip += Lerp(780.0f, 4600.0f, k * k) / Rate;
                out += 0.42f * Sin(2 * Pi * phZip) * Smooth(k * 4.0f);
            }
            if (t >= 0.016f)
            {
                float u = t - 0.016f;
                phSlam += (42.0f + 310.0f * ExpNeg(95.0f * u)) / Rate;
                float lp, bp, hp;
                plasmaF.Step(n, 950.0f + 3800.0f * ExpNeg(110.0f * u), 2.2f, lp, bp, hp);
                float whip = (bp * 1.25f + 0.55f * Sin(2 * Pi * 3650.0f * u)) * ExpNeg(145.0f * u);
                float recoil = 1.35f * Sin(2 * Pi * phSlam) * ExpNeg(28.0f * u);
                float rails = (0.24f * Sin(2 * Pi * 1345.0f * u) + 0.16f * Sin(2 * Pi * 2022.0f * u) + 0.09f * Sin(2 * Pi * 3370.0f * u)) * ExpNeg(11.5f * u);
                out += Smooth(u * 1800.0f) * (SoftSat((whip + recoil) * 1.3f) * 0.88f + rails);
            }
            bank.Sample[RailShot][i] = out;
        }
    }

    {
        Random rng = { 0x87379348 };
        bank.Length[CannonShot] = static_cast<int>(0.96f * Rate);
        SvfFilter blastF = {}, crackF = {};
        float phSub = 0;
        for (int i = 0; i < bank.Length[CannonShot]; ++i)
        {
            float t = static_cast<float>(i) / Rate;
            float n = rng.Range(-1.0f, 1.0f);
            phSub += (23.0f + 125.0f * ExpNeg(28.0f * t)) / Rate;
            float lpC, bpC, hpC, lpB, bpB, hpB;
            crackF.Step(n, 2800.0f, 1.3f, lpC, bpC, hpC);
            blastF.Step(n, 140.0f + 1600.0f * ExpNeg(10.0f * t), 0.9f, lpB, bpB, hpB);

            float shock = (lpC + bpC * 0.8f) * ExpNeg(140.0f * t);
            float boom = 1.35f * Sin(2 * Pi * phSub) * ExpNeg(5.5f * t) + (lpB * 1.25f + bpB * 0.55f) * ExpNeg(3.8f * t);
            float bt = Max(0.0f, t - 0.068f);
            float breech = t > 0.068f ? Smooth(bt * 900.0f) * (
                0.24f * Sin(2 * Pi * 665.0f * bt) +
                0.18f * Sin(2 * Pi * 1130.0f * bt) +
                0.12f * Sin(2 * Pi * 1755.0f * bt)) * ExpNeg(22.0f * bt) : 0.0f;
            bank.Sample[CannonShot][i] = SoftSat(Smooth(t * 900.0f) * (shock * 1.35f + boom * 1.15f) + breech) * 0.94f;
        }
    }

    for (int k = 0; k < CueCount; ++k)
    {
        if (!IsGunshot(static_cast<Cue>(k))) continue;
        int len = bank.Length[k];
        float dc = 0.0f, peak = 0.0f;
        for (int i = 0; i < len; ++i)
        {
            float s = bank.Sample[k][i];
            dc += 0.0025f * (s - dc);
            float env = Smooth(i / 36.0f) * Smooth((len - 1 - i) / 280.0f);
            float v = (s - dc) * env;
            bank.Sample[k][i] = v;
            peak = Max(peak, Abs(v));
        }
        if (peak > 0.001f)
        {
            const float drive = 1.95f;
            const float invSat = 0.96f / SoftSat(drive);
            const float invPeak = 1.0f / peak;
            for (int i = 0; i < len; ++i)
                bank.Sample[k][i] = SoftSat(bank.Sample[k][i] * invPeak * drive) * invSat;
        }
        bank.Sample[k][0] = bank.Sample[k][len - 1] = 0.0f;
    }
}

void MakeSounds(SoundBank& bank)
{
    MakeOriginalEffects(bank);
    MakeGunshots(bank);
}

void MixSounds(SoundBus& bus, SoundMixer& mixer, int16_t* samples)
{
    int32_t read = __atomic_load_n(&bus.Read, __ATOMIC_RELAXED);
    int32_t write = __atomic_load_n(&bus.Write, __ATOMIC_ACQUIRE);
    while (read != write)
    {
        SoundEvent e = bus.Events[read];
        read = (read + 1) & 127;
        int first = (e.Kind == Distant || e.Kind == Boom) ? 6 : 0;
        int slot = first;
        for (int j = first; j < 20; ++j)
        {
            const Voice& v = mixer.Voices[j];
            if (v.Offset >= v.End) { slot = j; break; }
            if (v.Offset > mixer.Voices[slot].Offset) slot = j;
        }
        if (e.Kind == Foot)
        {
            if (mixer.Voices[slot].Offset < mixer.Voices[slot].End) continue;
            int feet = 0;
            for (const Voice& v : mixer.Voices)
                if (v.Offset < v.End && v.Data == mixer.Bank.Sample[Foot]) ++feet;
            if (feet >= 3) continue;
            if (feet) e.Volume *= 0.5f;
        }
        float volume = e.Volume * (IsGunshot(e.Kind) ? 1.65f : 1.0f);
        mixer.Voices[slot] = { 0, mixer.Bank.Length[e.Kind], volume * (1 - 0.65f * e.Pan),
            volume * (1 + 0.65f * e.Pan), mixer.Bank.Sample[e.Kind] };
    }
    __atomic_store_n(&bus.Read, read, __ATOMIC_RELEASE);
    float output[Block * 2] = {};
    const float target = __atomic_load_n(&bus.RotorLevel, __ATOMIC_ACQUIRE) * 0.00020f;
    if (target > 0 || mixer.RotorGain > 0)
    {
        float next = Lerp(mixer.RotorGain, target, target > mixer.RotorGain ? 0.055f : 0.24f);
        if (next < 0.00001f) next = 0;
        float step = (next - mixer.RotorGain) / Block;
        for (int i = 0; i < Block; ++i)
        {
            float level = mixer.RotorGain + step * (i + 1);
            float sample = mixer.Bank.Sample[Rotor][mixer.RotorCursor++] * level;
            output[i * 2] = output[i * 2 + 1] = sample;
            if (mixer.RotorCursor == mixer.Bank.Length[Rotor]) mixer.RotorCursor = 0;
        }
        mixer.RotorGain = next;
        if (next == 0) mixer.RotorCursor = 0;
    }
    for (Voice& voice : mixer.Voices)
        for (int i = 0; i < Block && voice.Offset < voice.End; ++i)
        {
            float v = voice.Data[voice.Offset++];
            output[i * 2] += voice.Left * v;
            output[i * 2 + 1] += voice.Right * v;
        }
    for (int i = 0; i < Block * 2; ++i)
    {
        float v = output[i] * 0.68f;
        samples[i] = static_cast<int16_t>(v * 20500 / Sqrt(1 + v * v));
    }
}

struct AudioDevice
{
    decltype(&::waveOutOpen) Open;
    decltype(&::waveOutPrepareHeader) Prepare;
    decltype(&::waveOutWrite) Write;
    decltype(&::waveOutReset) Reset;
    decltype(&::waveOutUnprepareHeader) Unprepare;
    decltype(&::waveOutClose) Close;
    WAVEHDR Headers[3];
    int16_t Pcm[3][Block * 2];
    SoundMixer Mixer;
};

bool OutputSounds(AudioDevice& d, HMODULE dll, HANDLE event, SoundBus& bus, volatile long& stop)
{
    if (!Resolve(dll, "waveOutOpen", d.Open) || !Resolve(dll, "waveOutPrepareHeader", d.Prepare)
        || !Resolve(dll, "waveOutWrite", d.Write) || !Resolve(dll, "waveOutReset", d.Reset)
        || !Resolve(dll, "waveOutUnprepareHeader", d.Unprepare) || !Resolve(dll, "waveOutClose", d.Close)) return false;
    MakeSounds(d.Mixer.Bank);
    HWAVEOUT device = nullptr;
    WAVEFORMATEX format = { WAVE_FORMAT_PCM, 2, Rate, Rate * 4, 4, 16, 0 };
    if (d.Open(&device, WAVE_MAPPER, &format, reinterpret_cast<DWORD_PTR>(event), 0, CALLBACK_EVENT) != MMSYSERR_NOERROR)
        return false;
    bool ok = true, running = false;
    int prepared = 0;
    for (int i = 0; i < 3; ++i)
    {
        WAVEHDR& h = d.Headers[i];
        h.lpData = reinterpret_cast<LPSTR>(d.Pcm[i]);
        h.dwBufferLength = sizeof(d.Pcm[i]);
        if (d.Prepare(device, &h, sizeof(h)) != MMSYSERR_NOERROR) { ok = false; break; }
        prepared++;
    }
    int head = 0;
    while (ok && !__atomic_load_n(&stop, __ATOMIC_ACQUIRE))
    {
        if (!__atomic_load_n(&bus.Active, __ATOMIC_ACQUIRE))
        {
            if (running)
            {
                d.Reset(device);
                for (Voice& v : d.Mixer.Voices) v = {};
                d.Mixer.RotorCursor = 0;
                d.Mixer.RotorGain = 0;
                __atomic_store_n(&bus.Read, __atomic_load_n(&bus.Write, __ATOMIC_ACQUIRE), __ATOMIC_RELEASE);
                running = false;
            }
            Sleep(15);
            continue;
        }
        running = true;
        for (int i = 0; i < 3; i++)
        {
            WAVEHDR& h = d.Headers[head];
            if (h.dwFlags & WHDR_INQUEUE) break;
            MixSounds(bus, d.Mixer, d.Pcm[head]);
            if (d.Write(device, &h, sizeof(h)) != MMSYSERR_NOERROR) { ok = false; break; }
            head = (head + 1) % 3;
        }
        WaitForSingleObject(event, 16);
    }
    d.Reset(device);
    for (int i = 0; i < prepared; ++i) d.Unprepare(device, &d.Headers[i], sizeof(WAVEHDR));
    d.Close(device);
    return ok;
}

void RunSounds(SoundBus& bus, volatile long& stop)
{
    HMODULE dll = LoadSystem(L"winmm.dll");
    HANDLE event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    AudioDevice* d = AllocateArray<AudioDevice>(1);
    if (!dll || !d || !event || !OutputSounds(*d, dll, event, bus, stop))
        __atomic_store_n(&bus.Failed, 1, __ATOMIC_RELEASE);
    Release(d);
    if (event) CloseHandle(event);
    if (dll) FreeLibrary(dll);
}
