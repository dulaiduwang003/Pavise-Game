void DrawGroundRing(Bench& b, Vec center, float radius, float fill, Vec color);

Vec SkillForward(const BossState& o)
{
    Vec d = V(o.Mark.X - o.Origin.X, 0, o.Mark.Z - o.Origin.Z);
    return Dot(d, d) > 0.01f ? Normalize(d) : o.Facing;
}

Vec AcidMark(const BossState& o, int k)
{
    Vec f = SkillForward(o), side = V(f.Z, 0, -f.X);
    float x = (k - 1.5f) * 4.2f, z = (k % 2 ? 1.0f : -1.0f) * 1.4f;
    if (o.Phase && o.Pattern % 2 == 0) return Mad(Mad(o.Mark, f, x), side, z);
    return Mad(Mad(o.Mark, side, x), f, z);
}

bool InImpactLane(const BossState& o, Vec p)
{
    Vec f = SkillForward(o), rel = Sub(p, o.Origin);
    float ahead = Dot(f, rel), across = Dot(V(f.Z, 0, -f.X), rel);
    if (ahead < 0 || ahead > 26) return false;
    int gap = o.Pattern % 2 ? 1 : -1;
    for (int lane = -1; lane <= 1; ++lane)
        if (lane != gap && Abs(across - lane * 4.0f) < 1.65f) return true;
    return false;
}

void SkillImpact(Bench& b, Vec at, float amount)
{
    Vec player = b.Player.Feet;
    if (b.Player.Shield > 0 || b.Player.Respawn > 0 || Abs(player.Y - at.Y) > 2.2f ||
        !ClearSegment(*b.Fps, Add(at, V(0, 1, 0)), Add(player, V(0, 1, 0)))) return;
    HurtPlayer(b, amount, DeathBlast, DistanceXZ(player, at));
    b.Fps->Damage = Max(b.Fps->Damage, 0.45f);
}

bool UpdateSignature(Bench& b, BossState& o, float dt)
{
    FpsState& s = *b.Fps;
    if (o.Recovery > 0)
    {
        if (o.Type == BossMatriarch && o.Recovery > 1 && o.Recovery - dt <= 1)
        {
            AddRing(s, Add(o.Mark, V(0, 0.1f, 0)), 8.5f, 1.65f);
            EmitAt(b, Thud, 0.42f, o.Mark, 25);
        }
        o.Recovery = Max(0, o.Recovery - dt);
        return true;
    }
    if (o.Windup <= 0)
    {
        if (o.Type == BossMatriarch && o.T[7] > 0) return false;
        o.SkillDelay -= dt;
        float maxDist = o.Type == BossHound ? 46.0f : 30.0f;
        if (o.SkillDelay > 0 || DistanceXZ(o.P, b.Player.Feet) > maxDist || Abs(o.P.Y - b.Player.Feet.Y) > 4.5f) return false;
        if ((o.Type == BossVulcan && (o.T[1] > 0 || o.T[2] > 0 || o.T[3] > 0 || o.T[5] > 0)) ||
            (o.Type == BossMatriarch && (o.T[7] > 0 || o.T[4] > 0 || o.T[5] > 0 || o.T[1] > 0)) ||
            (o.Type == BossHound && o.Aux[3].X != 0) || (o.Type == BossZero && o.T[3] > 0)) return false;
        if (o.Type == BossHound && (ActorBlocked(s, b.Player.Feet, 0.55f) ||
            !ClearSegment(s, Add(o.P, V(0, 1.4f, 0)), Add(b.Player.Feet, V(0, 1.4f, 0))))) return false;
        o.Origin = o.P;
        o.Mark = V(b.Player.Feet.X, o.P.Y, b.Player.Feet.Z);
        ++o.Pattern;
        o.Windup = o.Type == BossZero ? 2.6f : (o.Type == BossDrowned ? 1.85f : 1.8f);
        if (o.Type == BossHound)
        {
            o.Mark.X = Clamp(o.Mark.X, -72.0f, 72.0f);
            o.Mark.Z = Clamp(o.Mark.Z, 65.0f, 108.0f);
            Vec f = SkillForward(o);
            Vec bend = Mad(o.Origin, V(f.Z, 0, -f.X), o.Pattern % 2 ? 6.5f : -6.5f);
            bend.X = Clamp(bend.X, -72.0f, 72.0f);
            bend.Z = Clamp(bend.Z, 65.0f, 108.0f);
            Vec mid = Add(bend, V(0, 1.4f, 0));
            o.Aux[0] = !ActorBlocked(s, bend, 0.8f) && ClearSegment(s, Add(o.P, V(0, 1.4f, 0)), mid) &&
                ClearSegment(s, mid, Add(o.Mark, V(0, 1.4f, 0))) ? bend : o.Origin;
        }
        else if (o.Type == BossDrowned)
        {
            o.Mark.X = Clamp(o.Mark.X, -242.0f, -198.0f);
            o.Mark.Z = Clamp(o.Mark.Z, -156.0f, -70.0f);
        }
        EmitAt(b, o.Type == BossZero ? Beep : Groan, 0.44f, o.P, 42);
        return true;
    }
    o.Windup -= dt;
    if (o.Type == BossHound)
    {
        float t = Clamp(1 - o.Windup / 1.8f, 0, 1);
        Vec bend = o.Aux[0];
        float k = Clamp((t - 0.45f) / 0.55f, 0, 1);
        o.P = k <= 0 ? LerpVec(o.Origin, bend, Smooth(t / 0.45f)) : LerpVec(bend, o.Mark, k);
        o.P.Y += Sin(k * Pi) * 4.2f;
        TurnToward(o, o.Mark, 6, dt);
    }
    if (o.Windup > 0) return true;
    o.Windup = 0;
    o.Recovery = 1.05f;
    o.SkillDelay = o.Phase ? 3.7f : 5.3f;
    Vec feet = b.Player.Feet;
    switch (o.Type)
    {
    case BossVulcan:
        if (InImpactLane(o, feet) && b.Player.Grounded) SkillImpact(b, o.Origin, 32);
        for (int k = 1; k <= 12; ++k)
        {
            Vec f = SkillForward(o);
            Vec p = Mad(o.Origin, f, k * 2.0f);
            for (int j = 0; j < 2; ++j)
                Spawn(b, ParticleSmoke, Mad(p, V(f.Z, 0, -f.X), j * (o.Pattern % 2 ? -4.0f : 4.0f)), V(0, 3, 0), 0.55f, 0.45f, 0.4f, 0.8f, 0.6f);
        }
        break;
    case BossBrood:
        for (int k = 0; k < 4; ++k)
        {
            Vec p = AcidMark(o, k);
            if (o.Weak[k] > 0 && !ActorBlocked(s, p, 0.35f)) AddAcid(s, p, 2.55f, 6, 0);
        }
        break;
    case BossMatriarch:
        AddRing(s, Add(o.Origin, V(0, 0.1f, 0)), 11, 2.35f);
        o.Recovery = 2.3f;
        break;
    case BossHound:
        if (DistanceXZ(feet, o.P) < 3.75f) SkillImpact(b, o.P, 42);
        AddRing(s, Add(o.P, V(0, 0.12f, 0)), 10.5f, 1.4f);
        o.Aux[3].X = 3;
        o.T[1] = 1.1f;
        break;
    case BossZero:
    {
        float d = DistanceXZ(o.Origin, feet);
        if ((o.Pattern % 2 && d < 7) || (!(o.Pattern % 2) && d > 7 && d < 17)) SkillImpact(b, o.Origin, 30);
        o.T[2] = Max(o.T[2], 2.0f);
        break;
    }
    case BossDrowned:
        if (DistanceXZ(feet, o.Mark) < 3.6f) SkillImpact(b, o.Mark, 34);
        AddRing(s, Add(o.Origin, V(0, 0.12f, 0)), 9.5f, 1.85f);
        for (int k = 0; k < 10; ++k)
            Spawn(b, ParticleSmoke, Add(o.Mark, V(b.Rng.Range(-2.5f, 2.5f), 0.3f, b.Rng.Range(-2.5f, 2.5f))), V(0, 2.6f, 0), 0.32f, 0.65f, 0.78f, 0.9f, 0.8f);
        break;
    }
    s.Shake = Max(s.Shake, 0.32f);
    EmitAt(b, Thud, 0.52f, o.P, 38);
    return true;
}

void DrawSignature(Bench& b, const BossState& o)
{
    if (o.Dead || !o.Active) return;
    Vec warning = V(1, 0.15f, 0.035f);
    if (o.Type == BossMatriarch && o.Recovery > 1)
        DrawGroundRing(b, o.Mark, 2, 0, warning);
    if (o.Windup <= 0) return;
    float blink = 0.48f + 0.12f * Sin(11 * b.Time);
    if (o.Type == BossVulcan)
    {
        Vec f = SkillForward(o), r = V(f.Z, 0, -f.X);
        for (int k = -1; k <= 1; ++k)
            for (int n = 0; n < 13; ++n)
            {
                Vec p = Mad(Mad(o.Origin, f, 1 + 2.0f * n), r, k * 4.0f);
                p.Y = Ground(b, p.X, p.Z) + 0.15f;
                bool risk = InImpactLane(o, p);
                SetItem(Dynamic(b, Orient(r, V(0, 1, 0), f, p, V(3.3f, 0.065f, 0.26f)),
                    risk ? 1 : 0.1f, risk ? 0.15f : 0.68f, risk ? 0.04f : 1), 0, 0, blink);
            }
    }
    else if (o.Type == BossBrood)
    {
        for (int k = 0; k < 4; ++k)
            if (o.Weak[k] > 0 && !ActorBlocked(*b.Fps, AcidMark(o, k), 0.35f)) DrawGroundRing(b, AcidMark(o, k), 2.55f, 0, V(0.86f, 0.95f, 0.04f));
    }
    else if (o.Type == BossZero)
    {
        bool inner = (o.Pattern % 2) != 0;
        for (int k = 0; k < 9; ++k)
        {
            float radius = 1.0f + 2.0f * k;
            DrawGroundRing(b, o.Origin, radius, 0, ((radius < 7) == inner) ? warning : V(0.05f, 0.66f, 1));
        }
    }
    else if (o.Type == BossMatriarch)
    {
        DrawGroundRing(b, o.Origin, 3.0f, 0, warning);
        DrawGroundRing(b, o.Mark, 2.0f, 0, V(1, 0.68f, 0.1f));
    }
    else if (o.Type == BossDrowned)
    {
        DrawGroundRing(b, o.Mark, 3.6f, 1.0f - Clamp(o.Windup / 1.85f, 0.0f, 1.0f), warning);
        DrawGroundRing(b, o.Origin, 4.5f, 0, V(0.08f, 0.78f, 0.95f));
    }
    else DrawGroundRing(b, o.Mark, 4.2f, 0, warning);
}
