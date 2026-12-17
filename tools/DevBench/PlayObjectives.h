struct EvidenceSite { int Chapter; Vec At; };
const EvidenceSite Evidence[] = {
    { 2, { -191, PumpFloor, -135 } }, { 4, { 24, 9.1f, 134 } },
    { 5, { -21, LabFloor, 222 } }, { 6, { -14, VaultFloor, 378 } }
};
const int EvidenceCount = sizeof(Evidence) / sizeof(Evidence[0]);
bool EvidenceComplete(const FpsState& s) { return s.EvidenceMask == (1 << EvidenceCount) - 1; }
bool EvidenceNearby(const FpsState& s, Vec feet, int i)
{
    return s.Mission < StepCount && Steps[s.Mission].Type == SRecord && Steps[s.Mission].Arg == i &&
        s.Chapter >= Evidence[i].Chapter && !(s.EvidenceMask & (1 << i)) &&
        Abs(feet.Y - Evidence[i].At.Y) < 4 && DistanceXZ(Evidence[i].At, feet) < 75;
}

void CheckEvidence(Bench& b)
{
    FpsState& s = *b.Fps;
    s.EvidenceTime = Max(0, s.EvidenceTime - b.Dt);
    for (int k = 0; k < EvidenceCount; ++k)
    {
        Vec p = Evidence[k].At;
        if (!EvidenceNearby(s, b.Player.Feet, k) || DistanceXZ(b.Player.Feet, p) > 2 ||
            Abs(b.Player.Feet.Y - p.Y) > 1.5f ||
            !ClearSegment(s, Add(b.Player.Feet, V(0, 1.3f, 0)), Add(p, V(0, 0.94f, 0)))) continue;
        s.EvidenceMask |= 1 << k;
        s.LastEvidence = k;
        s.EvidenceTime = 7;
        Emit(b.Sounds, Ding, 0.36f);
    }
}

void DrawEvidence(Bench& b)
{
    FpsState& s = *b.Fps;
    for (int k = 0; k < EvidenceCount; ++k)
    {
        if (!EvidenceNearby(s, b.Player.Feet, k)) continue;
        Vec p = Evidence[k].At;
        float pulse = 0.55f + 0.17f * Sin(3 * b.Time);
        Dynamic(b, Place(Add(p, V(0, 0.34f, 0)), V(1.02f, 0.66f, 0.76f)), 0.19f, 0.23f, 0.29f, MeshRounded);
        for (int i = -1; i <= 1; i += 2)
            Dynamic(b, Place(Add(p, V(i * 0.33f, 0.36f, 0)), V(0.08f, 0.69f, 0.79f)), 0.6f, 0.63f, 0.65f);
        SetItem(Dynamic(b, Place(Add(p, V(0, 0.77f, 0)), V(0.48f, 0.15f, 0.3f)), 0.72f, 0.2f, 1, MeshRounded), 0, 0, pulse);
        for (int i = 0; i < 3; ++i)
        {
            float h = 1.22f + 0.18f * i + 0.07f * Sin(3 * b.Time);
            SetItem(Dynamic(b, Place(Add(p, V(0, h, 0)), V(0.17f + 0.11f * i, 0.07f, 0.17f + 0.11f * i)), 0.79f, 0.26f, 1, MeshCylinder), 0, 0, pulse);
        }
        FrameLight(b, Add(p, V(0, 1.6f, 0)), 4.5f, 0.7f, 0.2f, 1, 3.0f);
        DrawGroundRing(b, p, 2, 0, V(0.77f, 0.23f, 1));
    }
}

int NearestPump(const FpsState& s, Vec feet)
{
    if (s.PumpMask & 1) return 1;
    if (s.PumpMask & 2) return 0;
    return DistanceXZ(feet, PumpSites[0]) < DistanceXZ(feet, PumpSites[1]) ? 0 : 1;
}

Vec DefenseCenter(const Bench& b, const StoryStep& st)
{
    float x = st.X, z = st.Z;
    if (st.Text == OHoldValve)
    {
        int section = MinI(2, static_cast<int>(b.Fps->StepTimer / 18));
        x += section == 1 ? 10 : section == 2 ? -10 : 0;
        z += section == 1 ? 8 : section == 2 ? 4 : 0;
    }
    return V(x, Ground(b, x, z), z);
}
float DefenseRadius(const StoryStep& st) { return st.Type == SExtract ? 11.0f : st.Chapter == 4 ? 10.5f : 16.0f; }
bool AreaPaused(const Bench& b, const StoryStep& st)
{
    return (st.Type == SExtract || st.Type == SDefend) && b.Fps->StepTimer < st.Arg &&
           DistanceXZ(b.Player.Feet, DefenseCenter(b, st)) > DefenseRadius(st);
}

void DrawGroundRing(Bench& b, Vec center, float radius, float fill, Vec color)
{
    const int count = 32;
    for (int k = 0; k < count; ++k)
    {
        float a = k * (2 * Pi / count);
        Vec r = V(Cos(a), 0, Sin(a));
        Vec p = Mad(center, r, radius);
        p.Y += 0.08f;
        bool done = k < fill * count;
        SetItem(Dynamic(b, Orient(r, V(0, 1, 0), V(-r.Z, 0, r.X), p,
            V(0.18f, 0.075f, radius * 0.17f)), done ? 0.15f : color.X, done ? 1 : color.Y,
            done ? 0.45f : color.Z), 0, 0, done ? 0.64f : 0.42f);
    }
}

Vec LockPanel(int slot) { return V((slot - 1) * 4.0f, LabFloor, 229.5f); }
int LockCode(const FpsState& s, int slot)
{
    const int order[4][3] = { { 2, 0, 1 }, { 1, 2, 0 }, { 0, 2, 1 }, { 1, 0, 2 } };
    return order[s.LockPattern][slot];
}

inline Vec CraneConsolePos() { return V(0.0f, 9.1f, 131.5f); }
inline Vec ReactorTurretConsole(int slot) { return V(slot ? 15.5f : -15.5f, VaultFloor, 374.0f); }

void FloorSurge(Bench& b, const StoryStep& st, bool draw)
{
    bool bridge = st.Text == OCross || st.Text == OBridgeMidPush;
    if (!bridge && st.Text != OPumpReturn) return;
    FpsState& s = *b.Fps;
    bool damDisabled = bridge && ((s.DestructMask & (1u << 2)) != 0);
    Vec feet = b.Player.Feet;
    for (int k = 0; k < 3; ++k)
    {
        float cycle = s.SurgeTime + k * 1.3f;
        int turn = static_cast<int>(cycle / 6);
        float phase = cycle - turn * 6;
        float side = (turn + k) % 2 ? -1.0f : 1.0f;
        float z = -61 + 24.0f * k;
        Vec center = bridge ? V(RoadX(z) + side * 2.4f, BridgeDeck, z) : V(-168 + 17.0f * k, PumpFloor, -113 + 2.6f * side);
        float hx = bridge ? 2.4f : 3.4f, hz = bridge ? 3.8f : 2.6f;
        bool live = !damDisabled && (phase >= 2 && phase < 5);
        if (!draw)
        {
            if (live && s.SurgeHit <= 0 && b.Player.Grounded && b.Player.Shield <= 0 && Abs(feet.Y - center.Y) < 0.65f
                && Abs(feet.X - center.X) < hx && Abs(feet.Z - center.Z) < hz)
            {
                HurtPlayer(b, 12, DeathBlast, 0);
                s.SurgeHit = 1.2f;
                s.Damage = 0.45f;
                Emit(b.Sounds, Click, 0.25f);
            }
            continue;
        }
        if (DistanceXZ(b.Eye, center) > 70) continue;
        if (damDisabled)
        {
            SetItem(Dynamic(b, Place(Add(center, V(0, 0.08f, 0)), V(0.28f, 0.05f, 6.8f)), 0.08f, 0.78f, 0.95f), 0, 0, 0.55f);
            continue;
        }
        if (phase >= 5) continue;
        for (int j = 0; j <= 8; ++j)
        {
            Vec p = Add(center, V(0, 0.09f, hz * (0.25f * j - 1)));
            SetItem(Dynamic(b, Place(p, V(hx * 2, 0.06f, live ? 0.2f : 0.1f)), 1, live ? 0.05f : 0.67f, 0.06f), 0, 0, 0.43f);
        }
        Vec safe = Add(center, bridge ? V(-side * 4.8f, 0.08f, 0) : V(0, 0.08f, -side * 5.2f));
        SetItem(Dynamic(b, Place(safe, bridge ? V(0.26f, 0.05f, 6.5f) : V(6.5f, 0.05f, 0.26f)), 0.04f, 0.64f, 1), 0, 0, 0.5f);
    }
}

#include "PlayResearch.h"

void UpdateObjectives(Bench& b, const StoryStep& st)
{
    FpsState& s = *b.Fps;
    if (b.Player.Respawn > 0 || b.Player.MatchOver || FrontFrozen(b.Front)) return;
    if (!AreaPaused(b, st)) s.StepTimer += b.Dt;
    s.SurgeTime += b.Dt;
    s.SurgeHit = Max(0, s.SurgeHit - b.Dt);
    if (IslandRide.Active) return;
    CheckEvidence(b);
    if (st.Type == SResearch) UpdateResearch(b, st);
    FloorSurge(b, st, false);
    if (st.Type == SPumps)
    {
        for (int k = 0; k < 2; ++k)
        {
            if ((s.PumpMask & (1 << k)) || DistanceXZ(b.Player.Feet, PumpSites[k]) > st.Radius ||
                Abs(b.Player.Feet.Y - PumpFloor) > 1.8f) continue;
            s.PumpProgress[k] = Min(PumpSeconds, s.PumpProgress[k] + b.Dt);
            if (s.PumpProgress[k] < PumpSeconds) continue;
            s.PumpMask |= 1 << k;
            Emit(b.Sounds, Ding, 0.42f);
            ReleaseGroup(b, 26, k + 1);
        }
    }
    if (st.Type == SIsolation && b.Player.Keys.Use)
    {
        for (int i = 0; i < 3; ++i)
        {
            if (DistanceXZ(b.Player.Feet, LockPanel(i)) > 1.95f || Abs(b.Player.Feet.Y - LabFloor) > 1.8f) continue;
            bool ok = i == LockCode(s, s.StepWaves);
            s.StepWaves = ok ? s.StepWaves + 1 : 0;
            s.SurgeHit = ok ? 0.0f : 0.7f;
            b.Player.Keys.Use = false;
            Emit(b.Sounds, ok ? Ding : Beep, 0.4f);
            if (s.StepWaves == 3) s.Sealed = false;
            break;
        }
    }
    if (st.Type == SBoss && st.Arg == BossBrood && !s.CraneDropped && BossAlive(s, BossBrood) && b.Player.Keys.Use)
    {
        Vec cp = CraneConsolePos();
        if (DistanceXZ(b.Player.Feet, cp) < 3.4f && Abs(b.Player.Feet.Y - cp.Y) < 2.2f)
        {
            b.Player.Keys.Use = false;
            s.CraneDropped = true;
            BossState& brood = s.Bosses[BossBrood];
            Say(LCraneDrop);
            Explosion(b, Add(brood.P, V(0, 3.2f, 0)), 2.8f);
            Emit(b.Sounds, Boom, 0.9f);
            s.Shake = Max(s.Shake, 0.75f);
            brood.Weak[0] = brood.Weak[1] = 0;
            brood.Recovery = Max(brood.Recovery, 3.8f);
            brood.Hp = Max(220.0f, brood.Hp - brood.MaxHp * 0.35f);
        }
    }
    if (st.Type == SDestroy && b.Player.Keys.Use)
    {
        uint32_t mask = static_cast<uint32_t>(st.Arg);
        for (int k = 0; k < Ch23TargetCount; ++k)
        {
            const Ch23Target& t = Ch23Targets[k];
            if (!(mask & (1u << t.Bit)) || (s.DestructMask & (1u << t.Bit))) continue;
            if (DistanceXZ(b.Player.Feet, t.Pos) < t.Radius + 2.2f && Abs(b.Player.Feet.Y - t.Pos.Y) < 2.8f)
            {
                b.Player.Keys.Use = false;
                OnIslandBlast(b, t.Pos, t.Radius + 0.5f, 1.4f, -1);
                break;
            }
        }
    }
    if (st.Type == SBoss && st.Arg == BossZero && BossAlive(s, BossZero) && b.Player.Keys.Use)
    {
        for (int k = 0; k < 2; ++k)
        {
            if (s.TurretMask & (1 << k)) continue;
            Vec tp = ReactorTurretConsole(k);
            if (DistanceXZ(b.Player.Feet, tp) < 3.0f && Abs(b.Player.Feet.Y - tp.Y) < 2.0f)
            {
                b.Player.Keys.Use = false;
                s.TurretMask |= (1 << k);
                IslandTalk.Said[LTurretHacked] = 0;
                Say(LTurretHacked);
                Emit(b.Sounds, Ding, 0.48f);
                break;
            }
        }
    }
}

void DrawObjectives(Bench& b)
{
    const FpsState& s = *b.Fps;
    if (s.Mission >= StepCount) return;
    const StoryStep& st = Steps[s.Mission];
    if (b.Eye.X < -96 && b.Eye.Z > -168 && b.Eye.Z < -58)
    {
        for (int j = 0; j < 2; ++j)
        {
            Vec at = PumpSites[j];
            bool on = (s.PumpMask & (1 << j)) != 0;
            float r = on ? 0.16f : j ? 0.1f : 1.0f, g = on ? 0.95f : 0.61f, bl = on ? 0.43f : j ? 1.0f : 0.08f;
            FrameLight(b, Add(at, V(0, 4, 0)), 15, r, g, bl, 3.4f);
            if (st.Type == SPumps) DrawGroundRing(b, at, 4, s.PumpProgress[j] / PumpSeconds, V(r, g, bl));
            for (int n = 0; n < 3; ++n)
            {
                Vec rotor = V(-152, 5.5f, j ? -84.2f : -141.8f);
                float a = n * 2.0944f + (on ? b.Time * 4 : 0.0f);
                Vec end = Add(rotor, V(Cos(a) * 1.18f, Sin(a) * 1.18f, 0));
                Dynamic(b, Segment(rotor, end, 0.3f, 0.12f, V(0, 0, 1)), r, g, bl, MeshRounded);
            }
        }
        for (int k = 0; k < 8; ++k)
        {
            float x = -117 - k * 14.5f;
            if (st.Text == OPumpReturn && k % 2)
                FrameLight(b, V(x, 6, -113), 15, 1, 0.33f, 0.06f, 3.3f + 0.8f * Sin(2.4f * b.Time + k));
            else FrameLight(b, V(x, 8, -113), 15, 0.54f, 0.79f, 0.99f, 3.6f);
        }
        if (st.Text == OArchive) DrawGroundRing(b, V(-186, PumpFloor, -113), 2.2f, 0, V(1, 0.72f, 0.05f));
    }
    if (st.Type == SIsolation)
    {
        Dynamic(b, Place(V(0, LabFloor + 1.9f, 232), V(7.9f, 3.8f, 0.35f)), 0.13f, 0.2f, 0.23f);
        for (int i = 0; i < 3; ++i)
        {
            Vec p = LockPanel(i);
            int value = LockCode(s, i);
            bool solved = i < s.StepWaves;
            Dynamic(b, Place(Add(p, V(0, 0.65f, 0)), V(1.45f, 1.3f, 0.58f)), 0.23f, 0.29f, 0.32f, MeshRounded);
            for (int j = 0; j <= i; ++j)
                SetItem(Dynamic(b, Place(Add(p, V((j - i * 0.5f) * 0.37f, 1.06f, -0.325f)), V(0.19f, 0.22f, 0.04f)), 0.12f, 0.75f, 1), 0, 0, 0.6f);
            for (int j = 0; j <= value; ++j)
                SetItem(Dynamic(b, Place(V((i - 1) * 2.4f + (j - value * 0.5f) * 0.52f, LabFloor + 3.05f, 231.76f),
                    V(0.32f, 0.45f, 0.06f)), solved ? 0.12f : 1, s.SurgeHit > 0 ? 0.08f : 0.76f, 0.16f), 0, 0, 0.6f);
            DrawGroundRing(b, p, 1.9f, 0, V(0.1f, 0.72f, 1));
        }
        FrameLight(b, V(0, LabFloor + 3.3f, 227), 11, 0.52f, 0.8f, 1, 3.0f);
    }
    if (st.Type == SBoss && st.Arg == BossBrood && !s.CraneDropped && BossAlive(s, BossBrood))
    {
        Vec cp = CraneConsolePos();
        DrawGroundRing(b, cp, 2.4f, 0, V(1.0f, 0.68f, 0.12f));
        FrameLight(b, Add(cp, V(0, 1.8f, 0)), 7.0f, 1.0f, 0.68f, 0.15f, 3.0f);
    }
    if (st.Type == SBoss && st.Arg == BossZero && BossAlive(s, BossZero))
    {
        for (int k = 0; k < 2; ++k)
        {
            Vec tp = ReactorTurretConsole(k);
            bool hacked = (s.TurretMask & (1 << k)) != 0;
            DrawGroundRing(b, tp, 2.1f, hacked ? 1.0f : 0.0f, hacked ? V(0.15f, 0.95f, 0.45f) : V(0.12f, 0.82f, 1.0f));
        }
    }
    if (st.Text == OReactorEscape || st.Type == SExtract)
    {
        float alarm = 0.45f + 0.55f * Abs(Sin(b.Time * 6.5f));
        FrameLight(b, Add(b.Eye, V(0, 2.5f, 0)), 18.0f, 1.0f, 0.15f, 0.06f, 2.6f * alarm);
    }
    if (st.Type == SDefend || st.Type == SExtract)
    {
        Vec c = DefenseCenter(b, st);
        c.Y = GroundUnder(s, Add(c, V(0, 4, 0)), 0.2f);
        DrawGroundRing(b, c, DefenseRadius(st), Clamp(s.StepTimer / st.Arg, 0, 1), V(0.14f, 0.75f, 1));
    }
    DrawEvidence(b);
    if (st.Type == SResearch) DrawResearch(b, st);
    FloorSurge(b, st, true);
}
