
const TeamLook IslandLooks[19] = {
    { { 0.26f, 0.3f, 0.38f }, { 0.07f, 0.08f, 0.09f }, { 0.24f, 0.28f, 0.35f }, { 0.09f, 0.1f, 0.11f }, { 0.15f, 0.45f, 1.0f }, MaterialCamoUrban },
    { { 0.5f, 0.52f, 0.53f }, { 0.22f, 0.24f, 0.25f }, { 0.4f, 0.42f, 0.43f }, { 0.36f, 0.38f, 0.38f }, { 0.95f, 0.95f, 0.95f }, MaterialCamoUrban },
    { { 0.07f, 0.07f, 0.08f }, { 0.12f, 0.13f, 0.12f }, { 0.16f, 0.17f, 0.15f }, { 0.1f, 0.1f, 0.1f }, { 0.9f, 0.55f, 0.1f }, MaterialFabric },
    { { 0.28f, 0.32f, 0.19f }, { 0.2f, 0.23f, 0.14f }, { 0.27f, 0.3f, 0.19f }, { 0.3f, 0.33f, 0.2f }, { 0.4f, 0.6f, 0.25f }, MaterialCamoDesert },
    {}, {}, {}, {}, {}, {},
    { { 0.46f, 0.48f, 0.45f }, { 0.24f, 0.25f, 0.22f }, { 0.4f, 0.42f, 0.39f }, { 0.28f, 0.29f, 0.27f }, { 0.92f, 0.38f, 0.08f }, MaterialCamoUrban },
    { { 0.32f, 0.34f, 0.28f }, { 0.22f, 0.22f, 0.18f }, { 0.38f, 0.39f, 0.34f }, { 0.52f, 0.22f, 0.08f }, { 0.92f, 0.38f, 0.08f }, MaterialFabric },
    {},
    { { 0.24f, 0.26f, 0.29f }, { 0.2f, 0.22f, 0.25f }, { 0.16f, 0.17f, 0.19f }, { 0.08f, 0.08f, 0.09f }, { 0.95f, 0.42f, 0.1f }, MaterialFabric },
    {},
    { { 0.06f, 0.06f, 0.07f }, { 0.09f, 0.09f, 0.1f }, { 0.07f, 0.07f, 0.08f }, { 0.08f, 0.08f, 0.09f }, { 0.2f, 0.6f, 1.0f }, MaterialMetal },
    { { 0.22f, 0.25f, 0.28f }, { 0.14f, 0.16f, 0.18f }, { 0.2f, 0.22f, 0.25f }, { 0.15f, 0.17f, 0.2f }, { 0.95f, 0.45f, 0.1f }, MaterialMetal },
    { { 0.25f, 0.3f, 0.22f }, { 0.18f, 0.21f, 0.15f }, { 0.24f, 0.28f, 0.2f }, { 0.22f, 0.26f, 0.18f }, { 0.95f, 0.18f, 0.12f }, MaterialCamoDesert },
    { { 0.38f, 0.36f, 0.3f }, { 0.26f, 0.24f, 0.18f }, { 0.34f, 0.32f, 0.26f }, { 0.28f, 0.26f, 0.2f }, { 0.95f, 0.62f, 0.12f }, MaterialCamoUrban },
};

const TeamLook& IslandLook(int32_t look) { return IslandLooks[look > 0 && look < 19 ? look : 0]; }

bool LookBareHead(int32_t look) { return look == LookWrench || look == LookBeacon || look == LookGunner || look == LookOfficer || look == LookSniper; }

void DrawLookExtras(Bench& b, const Actor& a, Vec head, Vec hr, Vec hu, Vec hf, Vec hip, Vec spineUp, Vec rs, Vec cf)
{
    auto part = [&](Vec c, Vec size, float r, float g, float bl, int32_t mesh) { return Dynamic(b, Orient(hr, hu, hf, c, size), r, g, bl, mesh); };
    auto body = [&](Vec c, Vec size, float r, float g, float bl, int32_t mesh) { return Dynamic(b, Orient(rs, spineUp, cf, c, size), r, g, bl, mesh); };
    Vec back = Add(Mad(hip, spineUp, 0.45f), Mul(cf, -0.25f));
    Vec shoulderL = Mad(Mad(hip, spineUp, 0.55f), rs, -0.29f);
    switch (a.Look)
    {
    case LookEgret:
        SetItem(part(Add(Mad(head, hu, 0.17f), Mul(hf, 0.11f)), V(0.22f, 0.05f, 0.06f), 0.05f, 0.06f, 0.07f, MeshRounded), 0, 1, 1.6f);
        part(Add(Mad(head, hu, 0.02f), Mul(hf, -0.17f)), V(0.07f, 0.2f, 0.07f), 0.18f, 0.12f, 0.08f, MeshCapsule);
        body(back, V(0.34f, 0.4f, 0.2f), 0.32f, 0.33f, 0.3f, MeshRounded);
        body(Add(back, Mul(cf, -0.1f)), V(0.12f, 0.12f, 0.02f), 0.8f, 0.1f, 0.08f, MeshCube);
        body(shoulderL, V(0.09f, 0.1f, 0.12f), 0.92f, 0.92f, 0.92f, MeshRounded);
        body(Mad(shoulderL, rs, -0.05f), V(0.02f, 0.06f, 0.02f), 0.8f, 0.08f, 0.06f, MeshCube);
        break;
    case LookWrench:
        part(Mad(head, hu, 0.05f), V(0.25f, 0.2f, 0.26f), 0.06f, 0.05f, 0.04f, MeshSphere);
        part(Add(Mad(head, hu, -0.07f), Mul(hf, 0.05f)), V(0.24f, 0.13f, 0.23f), 0.82f, 0.8f, 0.74f, MeshSphere);
        for (int k = -1; k <= 1; k++) part(Add(Add(Mad(head, hu, -0.08f), Mul(hf, 0.165f)), Mul(hr, k * 0.045f)), V(0.018f, 0.06f, 0.012f), 0.05f, 0.05f, 0.05f, MeshCube);
        body(back, V(0.44f, 0.5f, 0.26f), 0.16f, 0.15f, 0.12f, MeshRounded);
        body(Add(Mad(back, spineUp, 0.3f), Mul(cf, -0.02f)), V(0.4f, 0.12f, 0.2f), 0.22f, 0.2f, 0.16f, MeshCapsule);
        break;
    case LookBeacon:
    {
        part(Mad(head, hu, 0.1f), V(0.26f, 0.13f, 0.28f), 0.28f, 0.3f, 0.18f, MeshSphere);
        part(Mad(head, hu, 0.06f), V(0.46f, 0.02f, 0.48f), 0.26f, 0.28f, 0.17f, MeshCylinder);
        for (int k = -1; k <= 1; k += 2) part(Add(Add(head, Mul(hf, 0.12f)), Mul(hr, k * 0.07f)), V(0.06f, 0.025f, 0.02f), 0.1f, 0.16f, 0.08f, MeshCube);
        for (int k = 0; k < 7; k++)
        {
            float t = k / 6.0f;
            Vec at = Add(Add(Mad(hip, spineUp, 0.66f), Mul(cf, -0.16f)), Mul(rs, (t - 0.5f) * 0.5f));
            Vec dn = Normalize(Add(Mul(spineUp, -1), Mul(cf, -0.3f)));
            Vec side = Normalize(Cross(dn, rs));
            Dynamic(b, Orient(rs, side, dn, at, V(0.9f, 0.6f, 0.75f)), 0.16f + 0.04f * (k % 2), 0.22f, 0.1f, MeshFrond);
        }
        break;
    }
    case LookGunner:
        part(Mad(head, hu, 0.07f), V(0.27f, 0.17f, 0.28f), 0.75f, 0.32f, 0.08f, MeshSphere);
        part(Add(Mad(head, hu, 0.05f), Mul(hf, -0.16f)), V(0.06f, 0.14f, 0.04f), 0.75f, 0.32f, 0.08f, MeshCube);
        SetItem(Dynamic(b, Segment(Add(Mad(hip, spineUp, 0.66f), Mul(rs, 0.18f)), Add(Mad(hip, spineUp, 0.15f), Mul(rs, -0.2f)), 0.06f, 0.04f, cf), 0.5f, 0.38f, 0.12f, MeshCube), 1, 3, 2.5f);
        break;
    case LookOfficer:
        part(Add(Add(Mad(head, hu, 0.12f), Mul(hr, 0.04f)), Mul(hf, -0.01f)), V(0.3f, 0.07f, 0.3f), 0.08f, 0.09f, 0.11f, MeshSphere);
        for (int k = -1; k <= 1; k += 2) body(Add(Mad(hip, spineUp, 0.64f), Mul(rs, k * 0.2f)), V(0.12f, 0.03f, 0.1f), 0.9f, 0.38f, 0.08f, MeshRounded);
        break;
    case LookHelix:
    {
        DrawItem* visor = part(Add(head, Mul(hf, 0.08f)), V(0.25f, 0.2f, 0.2f), 0.04f, 0.04f, 0.05f, MeshRounded);
        if (visor) visor->Params[1] = 1.5f;
        DrawItem* strip = part(Add(head, Mul(hf, 0.18f)), V(0.2f, 0.025f, 0.02f), 0.2f, 0.6f, 1.0f, MeshCube);
        if (strip) strip->Params[0] = 0.9f;
        for (int k = -1; k <= 1; k += 2) body(Add(Mad(hip, spineUp, 0.62f), Mul(rs, k * 0.26f)), V(0.16f, 0.12f, 0.2f), 0.08f, 0.08f, 0.09f, MeshRounded);
        break;
    }
    case LookShield:
    {
        Vec sh = Add(Add(Mad(hip, spineUp, 0.38f), Mul(cf, 0.36f)), Mul(rs, -0.14f));
        SetItem(body(sh, V(0.64f, 1.16f, 0.07f), 0.15f, 0.18f, 0.21f, MeshRounded), 1, 3, 2.2f);
        SetItem(body(Add(sh, Add(Mul(spineUp, 0.32f), Mul(cf, 0.03f))), V(0.42f, 0.16f, 0.04f), 0.18f, 0.55f, 0.72f, MeshCube), 0, 1, 1.9f);
        Glow(body(Add(sh, Add(Mul(spineUp, -0.12f), Mul(cf, 0.036f))), V(0.52f, 0.07f, 0.02f), 0.95f, 0.42f, 0.08f, MeshCube), 0.55f);
        break;
    }
    case LookSniper:
    {
        part(Mad(head, hu, 0.08f), V(0.30f, 0.22f, 0.32f), 0.20f, 0.24f, 0.16f, MeshSphere);
        Glow(part(Add(Add(head, Mul(hf, 0.16f)), Mul(hr, 0.06f)), V(0.065f, 0.055f, 0.08f), 1.0f, 0.14f, 0.10f, MeshCylinder), 1.6f);
        if (a.Dead <= 0 && a.Windup > 0)
        {
            Vec muzzle = Add(Mad(head, hu, -0.14f), Mul(hf, 0.55f));
            Glow(Dynamic(b, Segment(muzzle, a.ThrowAt, 0.028f, 0.028f, hu), 1.0f, 0.08f, 0.06f, MeshCylinder), 2.4f);
        }
        break;
    }
    case LookMortar:
    {
        SetItem(Dynamic(b, Segment(Add(back, Mad(rs, spineUp, -0.35f)), Add(back, Mad(Mul(rs, -0.08f), spineUp, 0.68f)), 0.15f, 0.15f, cf), 0.24f, 0.26f, 0.22f, MeshCylinder), 1, 3, 2.0f);
        Glow(body(Add(back, Mul(spineUp, 0.32f)), V(0.18f, 0.08f, 0.24f), 0.95f, 0.58f, 0.1f, MeshCube), 0.7f);
        if (a.Dead <= 0 && a.SpecialTimer > 0)
        {
            float blink = 0.5f + 0.5f * Sin(b.Time * 16.0f);
            for (int n = 0; n < 20; ++n)
            {
                float ang = n * (2.0f * Pi / 20.0f);
                Glow(Dynamic(b, Place(Add(a.CoverAt, V(Cos(ang) * 3.4f, 0.08f, Sin(ang) * 3.4f)), V(0.38f, 0.05f, 0.38f)), 1.0f, 0.18f, 0.08f, MeshCylinder), 0.6f + 0.8f * blink);
            }
        }
        break;
    }
    }
}

float LookGunScale(int32_t look)
{
    switch (look)
    {
    case LookEgret: return RifleScale * 0.78f;
    case LookWrench: return RifleScale * 0.92f;
    case LookGunner: return RifleScale * 1.15f;
    case LookSniper: return RifleScale * 1.24f;
    default: return RifleScale;
    }
}

void BuildTrailDetails(Bench& b, Random& rng)
{
    float gx = RoadX(-258);
    const float stone[3] = { 0.5f, 0.48f, 0.44f };
    for (int s = -1; s <= 1; s += 2) TownSlab(b, V(gx + s * 7, Ground(b, gx, -258) + 2.5f, -258), V(1.2f, 5.0f, 1.2f), stone, MaterialConcrete, 0.8f, true);
    BuildRubble(b, rng, V(gx + 3, 0, -259), 1.4f);

    for (int i = 0; i < 9; i++)
    {
        float z = -236 + i * 18 + rng.Range(-3, 3);
        if (z < -238.0f || Abs(z + 212.0f) < 18.0f) continue;
        float x = RoadX(z) + rng.Range(-5, 5);
        float g = Ground(b, x, z);
        float roll = rng.Unit();
        if (roll < 0.4f)
        {
            float yaw = rng.Range(-0.4f, 0.4f);
            Vec f = V(Cos(yaw), 0, Sin(yaw));
            Surface(IslandBeam(b, Add(V(x, g + 0.3f, z), Mul(f, -6)), Add(V(x, g + 0.45f, z), Mul(f, 6)), 0.7f, 0.65f, MeshTaper, 0.3f, 0.24f, 0.18f), MaterialWood, 1.4f);
            AddOuter(*b.Fps, V(x, g + 0.35f, z), V(Abs(f.X) * 12 + 0.5f, 0.7f, Abs(f.Z) * 12 + 0.5f));
            for (int k = 0; k < 4; k++) BuildShrub(b, rng, V(x + rng.Range(-5, 5), g, z + rng.Range(-1, 1)), 1.0f);
        }
        else if (roll < 0.6f) BuildWreckCar(b, rng, V(x, 0, z), rng.Range(0, 3), true);
        else BuildCorpse(b, rng, V(x, 0, z), rng.Range(0, 6.28f), true);
    }
    for (int i = 0; i < 6; i++)
    {
        float z = -240 + i * 30;
        float x = RoadX(z) + (i % 2 ? 6.5f : -6.5f);
        float g = Ground(b, x, z);
        Surface(Static(b, Place(V(x, g + 3.5f, z), V(0.22f, 7.0f, 0.22f)), 0.3f, 0.24f, 0.18f, MeshTaper), MaterialWood, 1.5f);
        AddOuter(*b.Fps, V(x, g + 3.5f, z), V(0.3f, 7, 0.3f));
    }
}

Vec OutpostCenter() { return V(RoadX(-150) + 24, 0, -150); }
Vec ResearcherSpot() { Vec c = OutpostCenter(); return V(c.X + 4, 0, c.Z + 3); }

void BuildOutpost2(Bench& b, Random& rng)
{
    Vec c = OutpostCenter();
    float g = Ground(b, c.X, c.Z);
    TownStyle shed = { { 0.36f, 0.38f, 0.3f }, { 0.28f, 0.3f, 0.24f }, { 0.3f, 0.3f, 0.28f }, false, false };
    BuildTownHouse(b, rng, c.X - 12, c.Z + 2, 8.0f, 7.0f, 1, 3, shed);
    BuildTownHouse(b, rng, c.X + 4, c.Z + 8, 7.0f, 6.4f, 1, 0, shed);
    Vec t = V(c.X - 8, g, c.Z - 10);
    for (int k = 0; k < 4; k++) Surface(Static(b, Place(V(t.X + (k % 2 ? 1.4f : -1.4f), g + 3.0f, t.Z + (k / 2 ? 1.4f : -1.4f)), V(0.22f, 6.0f, 0.22f)), 0.34f, 0.27f, 0.2f, MeshCube), MaterialWood, 2);
    TownSlab(b, V(t.X, g + 6.05f, t.Z), V(3.4f, 0.2f, 3.4f), floorC(), MaterialWood, 1.4f, true);
    Surface(Static(b, Place(V(t.X, g + 8.3f, t.Z), V(3.8f, 0.15f, 3.8f)), 0.36f, 0.3f, 0.22f, MeshRounded), MaterialRoof, 0.6f);
    for (int k = 0; k < 4; k++) Static(b, Place(V(t.X + (k % 2 ? 1.6f : -1.6f), g + 7.2f, t.Z + (k / 2 ? 1.6f : -1.6f)), V(0.1f, 2.2f, 0.1f)), 0.3f, 0.24f, 0.18f, MeshCube);
    for (int side = 0; side < 4; side++)
    {
        float r = 19;
        Vec a = side == 0 ? V(c.X - r, 0, c.Z - r) : side == 1 ? V(c.X + r, 0, c.Z - r) : side == 2 ? V(c.X + r, 0, c.Z + r) : V(c.X - r, 0, c.Z + r);
        Vec e = side == 0 ? V(c.X + r, 0, c.Z - r) : side == 1 ? V(c.X + r, 0, c.Z + r) : side == 2 ? V(c.X - r, 0, c.Z + r) : V(c.X - r, 0, c.Z - r);
        if (side == 3) { BuildBarbedWire(b, a, V(c.X - r, 0, c.Z - 4)); BuildBarbedWire(b, V(c.X - r, 0, c.Z + 4), e); }
        else BuildBarbedWire(b, a, e);
    }
    BuildSandbags(b, rng, V(c.X - 4, 0, c.Z - 6), V(c.X + 4, 0, c.Z - 6), 3);
    BuildSandbags(b, rng, V(c.X + 8, 0, c.Z - 2), V(c.X + 8, 0, c.Z + 5), 3);
    Static(b, Place(V(c.X + 10, g + 6, c.Z + 10), V(0.12f, 12, 0.12f)), 0.3f, 0.3f, 0.3f, MeshCylinder);
    BuildCrates(b, rng, V(c.X + 2, 0, c.Z - 10));
    BuildCrates(b, rng, V(c.X - 2, 0, c.Z + 12));
    Vec r = ResearcherSpot();
    BuildCorpse(b, rng, V(r.X, 0, r.Z), 1.2f, false);
    Static(b, Place(V(r.X + 0.6f, g + 0.06f, r.Z + 0.4f), V(0.2f, 0.06f, 0.12f)), 0.1f, 0.1f, 0.1f, MeshRounded);
    Static(b, Place(V(r.X, g + 0.2f, r.Z), V(0.5f, 0.06f, 0.7f)), 0.85f, 0.85f, 0.82f, MeshRounded);
    for (int i = 0; i < 8; i++) BuildCorpse(b, rng, V(c.X + rng.Range(-16, 16), 0, c.Z + rng.Range(-16, 16)), rng.Range(0, 6.28f), rng.Unit() < 0.6f);
}

float BridgeDeck = 7.5f;
void BuildBridge(Bench& b, Random& rng)
{
    const float steel[3] = { 0.30f, 0.33f, 0.36f }, rustArch[3] = { 0.52f, 0.22f, 0.15f };
    const float deckC[3] = { 0.33f, 0.33f, 0.32f }, conc[3] = { 0.44f, 0.45f, 0.43f };

    for (float z = -78; z < 14; z += 4)
    {
        float x = RoadX(z + 2);
        TownSlab(b, V(x, BridgeDeck - 0.32f, z + 2), V(12.8f, 0.64f, 4.08f), deckC, MaterialAsphalt, 0.4f, true);
        TownSlab(b, V(x + 7.4f, BridgeDeck - 0.14f, z + 2), V(2.0f, 0.28f, 4.04f), steel, MaterialMetal, 1.4f, true);
        TownSlab(b, V(x - 6.3f, BridgeDeck + 0.6f, z + 2), V(0.22f, 1.2f, 4.0f), steel, MaterialMetal, 1.5f, true);
        TownSlab(b, V(x + 8.35f, BridgeDeck + 0.6f, z + 2), V(0.18f, 1.2f, 4.0f), steel, MaterialMetal, 1.5f, true);
        for (int s = -1; s <= 1; s += 2)
            Surface(Static(b, Place(V(x + s * 6.3f, BridgeDeck + 4.2f, z + 2), V(0.38f, 8.4f, 0.38f)), rustArch[0], rustArch[1], rustArch[2], MeshCube), MaterialMetal, 1.1f);
        if (static_cast<int>(z) % 12 == 2)
            Surface(Static(b, Place(V(x, BridgeDeck + 8.3f, z + 2), V(13.0f, 0.45f, 0.48f)), rustArch[0], rustArch[1], rustArch[2], MeshCube), MaterialMetal, 1.1f);
        if (static_cast<int>(z) % 16 == 2)
            for (int s = -1; s <= 1; s += 2)
                Surface(Static(b, Place(V(x + s * 4.2f, BridgeDeck - 6.5f, z + 2), V(2.1f, 12.5f, 2.1f)), conc[0], conc[1], conc[2], MeshCylinder), MaterialConcrete, 0.8f);
    }
    for (int s = -1; s <= 1; s += 2)
    {
        Vec prev = V(RoadX(-78) + s * 6.3f, BridgeDeck + 7.0f, -78);
        for (int k = 1; k <= 12; k++)
        {
            float z = -78 + k * 92.0f / 12.0f;
            Vec p = V(RoadX(z) + s * 6.3f, BridgeDeck + 7.0f + Sin(Pi * k / 12.0f) * 7.5f, z);
            Surface(IslandBeam(b, prev, p, 0.65f, 0.75f, MeshRounded, rustArch[0], rustArch[1], rustArch[2]), MaterialMetal, 1.0f);
            prev = p;
        }
    }
    BuildWreckCar(b, rng, V(RoadX(-42) - 3.6f, BridgeDeck, -42), 0.25f, true);
    BuildJersey(b, V(RoadX(-22) + 3.4f, BridgeDeck, -22), 0.18f);

    {
        float dy = 7.6f;
        TownGround = dy;
        TownSlab(b, V(-57.0f, dy - 0.3f, -66.0f), V(58.0f, 0.6f, 40.0f), conc, MaterialConcrete, 0.7f, true);
        TownSlab(b, V(-78.0f, dy + 3.4f, -67.0f), V(0.6f, 6.8f, 22.0f), conc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(-66.0f, dy + 3.4f, -56.0f), V(24.0f, 6.8f, 0.6f), conc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(-72.5f, dy + 3.4f, -78.0f), V(11.0f, 6.8f, 0.6f), conc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(-54.0f, dy + 3.4f, -61.5f), V(0.6f, 6.8f, 11.0f), conc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(-66.0f, dy + 6.95f, -67.0f), V(25.0f, 0.5f, 23.0f), steel, MaterialMetal, 0.9f, true);
        AddRoom(V(-77.5f, dy - 0.3f, -77.5f), V(-54.5f, dy + 6.6f, -56.5f));
        TownSlab(b, V(-66.0f, dy + 1.1f, -59.6f), V(4.2f, 2.2f, 1.4f), steel, MaterialMetal, 1.4f, true);
        Glow(Static(b, Place(V(-66.0f, dy + 1.55f, -60.35f), V(2.6f, 0.75f, 0.08f)), 1.0f, 0.36f, 0.08f, MeshCube), 1.4f);
        BuildBulb(b, V(-66.0f, dy + 5.8f, -67.0f), dy + 6.6f);
        for (int tr = 0; tr < 2; ++tr)
        {
            Vec xf = V(-40.0f, dy, -62.0f - tr * 10.0f);
            TownSlab(b, Add(xf, V(0, 1.8f, 0)), V(3.6f, 3.6f, 3.6f), steel, MaterialMetal, 1.2f, true);
            IslandBeam(b, Add(xf, V(0, 4.2f, 0)), V(RoadX(-52.0f) - 6.3f, BridgeDeck + 7.2f, -52.0f), 0.08f, 0.08f, MeshCylinder, 0.12f, 0.14f, 0.16f);
        }
    }

    float sx = RoadX(-92);
    BuildBunker(b, rng, V(sx - 14, 0, -95), 0.2f);
    BuildBunker(b, rng, V(sx + 15, 0, -92), -0.25f);
    BuildSandbags(b, rng, V(sx - 6, 0, -88), V(sx - 1.5f, 0, -88), 3);
    BuildSandbags(b, rng, V(sx + 1.5f, 0, -88), V(sx + 6, 0, -88), 3);
    BuildCheckpoint(b, rng, sx, -100);

    float ny = 7.5f;
    for (int s = -1; s <= 1; s += 2)
        BuildBunker(b, rng, V(s * 26.0f, 0, 24.0f), s < 0 ? 0.35f : -0.35f);

    for (int i = 0; i < 4; i++)
    {
        float x = (i % 2 ? 22.0f : -22.0f), z = 34.0f + (i / 2) * 12.0f;
        const float box[3] = { i % 2 ? 0.55f : 0.2f, 0.25f, i % 2 ? 0.18f : 0.4f };
        TownSlab(b, V(x, ny + 1.3f, z), V(2.5f, 2.6f, 6.0f), box, MaterialMetal, 1.2f, true);
    }
    BuildSandbags(b, rng, V(-12, 0, 15), V(-4, 0, 15), 3);
    BuildSandbags(b, rng, V(4, 0, 15), V(12, 0, 15), 3);
    BuildOverturnedCar(b, rng, V(20, 0, 30), 1.0f);
    for (int i = 0; i < 6; i++) BuildCorpse(b, rng, V(rng.Range(-20, 20), 0, rng.Range(14, 42)), rng.Range(0, 6.28f), rng.Unit() < 0.3f);
}

const Vec FactoryValve = { 36, 0, 126 }, FactoryDesk = { -36, 0, 174 }, HallCenter = { 0, 0, 152 };
const Vec LabLiftDown = { 0, 0, 222 }, LabLiftUp = { 0, 0, 286 }, LabKey = { 0, 0, 279 }, LabHall = { 0, 0, 262 };
const Vec VaultLift = { 0, 0, 364 }, VaultCenter = { 0, 0, 388 }, VaultSample = { 0, 0, 402 }, Helipad = { 42, 0, 348 };
const float LabFloor = 6.0f, LabRoof = 24.0f, HqLevel = 36.0f, VaultFloor = 16.0f;
const float SwampMud = 6.2f, SwampWater = 6.45f;

void BuildTank(Bench& b, Vec at, float radius, float height)
{
    float g = Ground(b, at.X, at.Z);
    Surface(Static(b, Place(V(at.X, g + height * 0.5f, at.Z), V(radius * 2, height, radius * 2)), 0.62f, 0.64f, 0.62f, MeshCylinder), MaterialMetal, 1.0f);
    Surface(Static(b, Place(V(at.X, g + height + 0.4f, at.Z), V(radius * 2, 0.8f, radius * 2)), 0.6f, 0.62f, 0.6f, MeshSphere), MaterialMetal, 1.0f);
    for (int k = 0; k < 3; k++) Static(b, Place(V(at.X, g + height * (0.25f + k * 0.3f), at.Z), V(radius * 2.04f, 0.12f, radius * 2.04f)), 0.85f, 0.7f, 0.1f, MeshCylinder);
    Static(b, Place(V(at.X, g + height * 0.5f, at.Z - radius - 0.02f), V(1.2f, 1.2f, 0.04f)), 0.9f, 0.75f, 0.1f, MeshCube);
    AddOuter(*b.Fps, V(at.X, g + height * 0.5f, at.Z), V(radius * 1.8f, height, radius * 1.8f));
}

Vec FactoryFloods[12];
int32_t FactoryFloodCount = 0;
Vec FactoryChimney = { -74, 0, 104 };

void BuildBiomass(Bench& b, Random& rng, Vec at, Vec normal, float size)
{
    Vec n = Normalize(normal);
    Vec t1 = Normalize(Cross(Abs(n.Y) > 0.9f ? V(1, 0, 0) : V(0, 1, 0), n)), t2 = Cross(n, t1);
    for (int k = 0; k < 5; k++)
    {
        Vec c = Add(at, Add(Mul(t1, rng.Range(-0.6f, 0.6f) * size), Mul(t2, rng.Range(-0.6f, 0.6f) * size)));
        float s1 = size * rng.Range(0.35f, 0.7f);
        DrawItem* d = Static(b, Orient(t1, n, t2, Add(c, Mul(n, s1 * 0.15f)), V(s1, s1 * 0.4f, s1 * rng.Range(0.7f, 1.2f))), rng.Range(0.3f, 0.42f), 0.08f, rng.Range(0.1f, 0.2f), MeshRock);
        if (d) d->Params[1] = 1.5f;
    }
    for (int k = 0; k < 3; k++)
    {
        Vec c = Add(at, Add(Mul(t1, rng.Range(-0.5f, 0.5f) * size), Mul(t2, rng.Range(-0.5f, 0.5f) * size)));
        float s1 = size * rng.Range(0.12f, 0.22f);
        DrawItem* d = Static(b, Place(Add(c, Mul(n, size * 0.18f)), V(s1, s1, s1)), 0.78f, 0.74f, 0.3f, MeshSphere);
        if (d) { d->Params[0] = 0.25f; d->Params[1] = 1.8f; }
    }
    for (int k = 0; k < 4; k++)
    {
        float a = rng.Range(0, 6.28f);
        Vec dir = Add(Mul(t1, Cos(a)), Mul(t2, Sin(a)));
        Static(b, Segment(Add(at, Mul(n, 0.04f)), Add(Mad(at, dir, size * rng.Range(1.0f, 2.2f)), Mul(n, 0.02f)), 0.07f * size, 0.03f * size, n), 0.26f, 0.06f, 0.14f, MeshTaper);
    }
}

void BuildHazardDrums(Bench& b, Random& rng, Vec at, int count)
{
    for (int k = 0; k < count; k++)
    {
        Vec p = V(at.X + (k % 3) * 0.75f + rng.Range(-0.1f, 0.1f), 0, at.Z + (k / 3) * 0.75f + rng.Range(-0.1f, 0.1f));
        float g = Ground(b, p.X, p.Z);
        if (rng.Unit() < 0.2f)
        {
            float yaw = rng.Range(0, 6.28f);
            Vec d = V(Sin(yaw), 0, Cos(yaw));
            Surface(Static(b, Segment(V(p.X, g + 0.3f, p.Z), Add(V(p.X, g + 0.3f, p.Z), Mul(d, 0.9f)), 0.6f, 0.6f, V(0, 1, 0)), 0.75f, 0.6f, 0.08f, MeshCylinder), MaterialRust, 1.5f);
            DrawItem* ooze = Static(b, Place(V(p.X + d.X * 1.6f, g + 0.02f, p.Z + d.Z * 1.6f), V(1.8f, 0.03f, 1.4f)), 0.35f, 0.8f, 0.15f, MeshRock);
            if (ooze) { ooze->Params[0] = 0.35f; ooze->Params[1] = 1.9f; }
            continue;
        }
        Surface(Static(b, Place(V(p.X, g + 0.45f, p.Z), V(0.6f, 0.9f, 0.6f)), 0.78f, 0.62f, 0.08f, MeshCylinder), MaterialRust, 1.5f);
        for (int r = 0; r < 2; r++) Static(b, Place(V(p.X, g + 0.25f + r * 0.4f, p.Z), V(0.62f, 0.05f, 0.62f)), 0.08f, 0.08f, 0.07f, MeshCylinder);
        AddOuter(*b.Fps, V(p.X, g + 0.45f, p.Z), V(0.6f, 0.9f, 0.6f));
    }
}

void BuildFactory(Bench& b, Random& rng)
{
    const float conc[3] = { 0.44f, 0.46f, 0.47f }, darkSteel[3] = { 0.20f, 0.23f, 0.26f }, rockC[3] = { 0.26f, 0.25f, 0.23f };
    const float yellow[3] = { 0.88f, 0.66f, 0.10f }, white[3] = { 0.82f, 0.82f, 0.8f }, red[3] = { 0.68f, 0.14f, 0.11f };
    float g = 9.0f;
    TownGround = g;
    FactoryFloodCount = 0;

    float southGate = RoadX(61.0f);
    for (float x = -84; x < 84; x += 4)
        if (Abs(x + 2 - southGate) > 8.5f)
            TownSlab(b, V(x + 2, g + 2.4f, 61.0f), V(4.0f, 4.8f, 1.2f), conc, MaterialConcrete, 0.8f, true);
    for (int s = -1; s <= 1; s += 2)
    {
        TownSlab(b, V(southGate + s * 9.5f, g + 4.2f, 61.5f), V(3.6f, 8.4f, 3.6f), darkSteel, MaterialMetal, 1.1f, true);
        Glow(Static(b, Place(V(southGate + s * 9.5f, g + 8.6f, 60.0f), V(1.2f, 0.45f, 0.4f)), 1.0f, 0.55f, 0.12f, MeshRounded), 1.3f);
        for (float z = 64.0f; z <= 112.0f; z += 12.0f)
        {
            TownSlab(b, V(s * 86.0f, g + 11.0f, z), V(4.0f, 22.0f, 12.5f), rockC, MaterialConcrete, 0.5f, true);
            Surface(Static(b, Place(V(s * 83.0f, g + 13.0f + (static_cast<int>(z) % 7), z), V(11.0f, 26.0f, 14.0f)), rockC[0], rockC[1], rockC[2], MeshRock), MaterialConcrete, 0.55f);
        }
    }

    {
        TownStyle qst = { { 0.56f, 0.60f, 0.62f }, { 0.85f, 0.55f, 0.12f }, { 0.32f, 0.34f, 0.36f }, false, false };
        BuildTownHouse(b, rng, -74.0f, 70.0f, 18.0f, 14.0f, 2, 3, qst);
        BuildHazardDrums(b, rng, V(-52.0f, 0, 88.0f), 6);
        BuildTank(b, V(-68.0f, 0, 96.0f), 3.2f, 8.5f);
        BuildTank(b, V(-58.0f, 0, 96.0f), 3.2f, 8.5f);
        for (int k = 0; k < 10; k++)
            Surface(Static(b, Place(V(FactoryChimney.X, g + 1.5f + k * 3.0f, FactoryChimney.Z), V(3.4f - k * 0.08f, 3.0f, 3.4f - k * 0.08f)), k % 2 ? white[0] : red[0], k % 2 ? white[1] : red[1], k % 2 ? white[2] : red[2], MeshCylinder), MaterialConcrete, 1.0f);
        AddOuter(*b.Fps, V(FactoryChimney.X, g + 15.0f, FactoryChimney.Z), V(3.4f, 30.0f, 3.4f));
    }

    {
        TownSlab(b, V(62.0f, g + 0.04f, 79.0f), V(32.0f, 0.1f, 22.0f), conc, MaterialConcrete, 0.7f, true);
        TownSlab(b, V(77.5f, g + 4.2f, 79.0f), V(0.8f, 8.4f, 22.0f), darkSteel, MaterialMetal, 1.0f, true);
        TownSlab(b, V(62.0f, g + 4.2f, 68.2f), V(32.0f, 8.4f, 0.8f), darkSteel, MaterialMetal, 1.0f, true);
        TownSlab(b, V(62.0f, g + 8.6f, 79.0f), V(33.0f, 0.6f, 23.0f), darkSteel, MaterialMetal, 0.9f, true);
        for (int col = 0; col < 3; ++col)
            TownSlab(b, V(47.0f + col * 14.0f, g + 4.2f, 89.6f), V(0.9f, 8.4f, 0.9f), yellow, MaterialMetal, 1.2f, true);
        AddRoom(V(47.0f, g - 0.2f, 68.8f), V(77.0f, g + 8.2f, 89.2f));
        Glow(Static(b, Place(V(56.0f, g + 7.9f, 78.0f), V(12.0f, 0.18f, 0.45f)), 0.85f, 0.95f, 1.0f, MeshCube), 1.5f);
        BuildHazardDrums(b, rng, V(72.0f, 0, 73.0f), 6);
    }

    {
        for (int s = -1; s <= 1; s += 2)
        {
            TownSlab(b, V(s * 49.0f, g + 13.0f, 114.0f), V(78.0f, 26.0f, 3.2f), conc, MaterialConcrete, 0.6f, true);
            TownSlab(b, V(s * 14.5f, g + 9.0f, 112.4f), V(9.0f, 18.0f, 4.2f), darkSteel, MaterialMetal, 0.85f, true);
            Surface(Static(b, Place(V(s * 38.0f, g + 26.0f, 115.0f), V(62.0f, 22.0f, 14.0f)), rockC[0], rockC[1], rockC[2], MeshRock), MaterialConcrete, 0.5f);
            Glow(Static(b, Place(V(s * 11.8f, g + 10.5f, 110.2f), V(0.45f, 11.0f, 0.25f)), 1.0f, 0.45f, 0.08f, MeshCube), 1.6f);
        }
        TownSlab(b, V(0, g + 17.5f, 114.0f), V(24.0f, 11.0f, 4.4f), darkSteel, MaterialMetal, 0.8f, true);
        Surface(Static(b, Place(V(0, g + 28.0f, 116.0f), V(46.0f, 16.0f, 14.0f)), rockC[0], rockC[1], rockC[2], MeshRock), MaterialConcrete, 0.5f);
        for (int k = 0; k < 24; k++)
        {
            float a = k * (2 * Pi / 24);
            Glow(Static(b, Place(V(Cos(a) * 3.4f, g + 17.2f + Sin(a) * 3.4f, 111.65f), V(0.48f, 0.48f, 0.16f)), 0.18f, 0.86f, 0.98f, MeshCube), 1.4f);
        }
        for (int k = -4; k <= 4; ++k)
            Static(b, Place(V(k * 2.2f, g + 12.4f, 111.7f), V(1.1f, 0.45f, 0.12f)), k % 2 ? 0.12f : yellow[0], k % 2 ? 0.12f : yellow[1], 0.08f, MeshCube);
    }

    const float floods[6][2] = { { -46, 66 }, { 46, 66 }, { -46, 106 }, { 46, 106 }, { -78, 92 }, { 78, 92 } };
    for (const auto& fl : floods)
    {
        Vec p = V(fl[0], g, fl[1]);
        TownSlab(b, V(p.X, g + 5.0f, p.Z), V(0.32f, 10.0f, 0.32f), darkSteel, MaterialMetal, 1.0f, true);
        Glow(Static(b, Place(V(p.X, g + 10.2f, p.Z), V(1.4f, 0.42f, 0.5f)), 0.95f, 0.95f, 0.9f, MeshRounded), 1.2f);
        if (FactoryFloodCount < 12) FactoryFloods[FactoryFloodCount++] = V(p.X, g + 9.8f, p.Z);
    }

    const float hallH = 16.0f;
    TownSlab(b, V(0, g - 0.05f, 152.0f), V(104.0f, 0.12f, 76.0f), conc, MaterialConcrete, 0.55f, true);
    TownSlab(b, V(0, g + hallH + 0.35f, 152.0f), V(106.0f, 0.7f, 78.0f), darkSteel, MaterialConcrete, 0.6f, true);
    for (int s = -1; s <= 1; s += 2)
    {
        TownSlab(b, V(s * 52.0f, g + hallH * 0.5f, 152.0f), V(1.2f, hallH, 76.0f), conc, MaterialConcrete, 0.7f, true);
        for (float z = 122.0f; z <= 184.0f; z += 12.0f)
            TownSlab(b, V(s * 49.5f, g + hallH * 0.5f, z), V(3.8f, hallH, 1.8f), darkSteel, MaterialMetal, 0.9f, true);
    }
    TownSlab(b, V(-33.5f, g + hallH * 0.5f, 190.0f), V(37.0f, hallH, 1.2f), conc, MaterialConcrete, 0.7f, true);
    TownSlab(b, V(38.5f, g + hallH * 0.5f, 190.0f), V(27.0f, hallH, 1.2f), conc, MaterialConcrete, 0.7f, true);
    TownSlab(b, V(5.0f, g + 11.5f, 190.0f), V(40.0f, 9.0f, 1.2f), darkSteel, MaterialMetal, 0.9f, true);
    AddRoom(V(-51.2f, g - 0.3f, 115.0f), V(51.2f, g + hallH - 0.2f, 189.2f));

    for (int side = -1; side <= 1; side += 2)
        for (int k = 0; k < 6; ++k)
        {
            float vx = side * 42.5f, vz = 124.0f + k * 10.5f;
            Static(b, Place(V(vx, g + 0.4f, vz), V(3.6f, 0.8f, 3.6f)), darkSteel[0], darkSteel[1], darkSteel[2], MeshCylinder);
            DrawItem* vat = Static(b, Place(V(vx, g + 3.6f, vz), V(3.1f, 5.6f, 3.1f)), 0.16f, 0.68f, 0.38f, MeshCylinder);
            if (vat) { vat->Params[0] = 0.42f; vat->Params[1] = 1.9f; }
            Static(b, Place(V(vx, g + 6.7f, vz), V(3.6f, 0.6f, 3.6f)), darkSteel[0], darkSteel[1], darkSteel[2], MeshCylinder);
            AddOuter(*b.Fps, V(vx, g + 3.5f, vz), V(3.4f, 7.0f, 3.4f));
        }

    {
        float py = g + 3.2f;
        TownSlab(b, V(36.0f, py - 0.15f, 126.5f), V(9.0f, 0.3f, 9.0f), darkSteel, MaterialMetal, 1.2f, true);
        for (int ix = -1; ix <= 1; ix += 2)
            for (int iz = -1; iz <= 1; iz += 2)
                TownSlab(b, V(36.0f + ix * 4.1f, g + 1.55f, 126.5f + iz * 4.1f), V(0.45f, 3.1f, 0.45f), darkSteel, MaterialMetal, 1.2f, true);
        FpsState& s = *b.Fps;
        Surface(IslandBeam(b, V(36.0f, g + 0.05f, 115.5f), V(36.0f, g + 1.6f, 118.5f), 3.4f, 0.22f, MeshCube, 0.32f, 0.35f, 0.38f), MaterialMetal, 1.3f);
        TownSlab(b, V(36.0f, g + 1.52f, 119.2f), V(3.4f, 0.2f, 1.5f), darkSteel, MaterialMetal, 1.3f, true);
        Surface(IslandBeam(b, V(36.0f, g + 1.6f, 119.8f), V(36.0f, py - 0.05f, 122.4f), 3.4f, 0.22f, MeshCube, 0.32f, 0.35f, 0.38f), MaterialMetal, 1.3f);
        if (s.RampCount + 2 < MaxRamps)
        {
            s.Ramps[s.RampCount++] = { 34.3f, 37.7f, 115.5f, 118.6f, g, g + 1.6f };
            s.Ramps[s.RampCount++] = { 34.3f, 37.7f, 119.7f, 122.4f, g + 1.6f, py };
        }
        TownSlab(b, V(36.0f, py + 0.8f, 129.8f), V(2.4f, 1.6f, 0.8f), conc, MaterialMetal, 1.4f, true);
        Static(b, Orient(V(1, 0, 0), V(0, 0, -1), V(0, 1, 0), V(36.0f, py + 1.35f, 129.32f), V(1.05f, 0.1f, 1.05f)), 0.85f, 0.12f, 0.1f, MeshCylinder);
    }

    for (int k = 0; k < 14; k++)
    {
        float a = k * (2 * Pi / 14);
        float hgt = 0.85f + ((k * 37) % 5) * 0.4f;
        Vec c = V(Cos(a) * 4.8f, g + hgt * 0.5f, 152.0f + Sin(a) * 4.8f);
        Surface(Static(b, Orient(V(-Sin(a), 0, Cos(a)), V(0, 1, 0), V(Cos(a), 0, Sin(a)), c, V(2.1f, hgt, 0.25f)), 0.5f, 0.55f, 0.55f, MeshCube), MaterialMetal, 1.0f);
    }
    for (int k = 0; k < 10; k++)
    {
        float a = rng.Range(0, 6.28f), d = rng.Range(4.0f, 11.0f);
        BuildBiomass(b, rng, V(Cos(a) * d, g + 0.08f, 152.0f + Sin(a) * d), V(0, 1, 0), rng.Range(1.0f, 2.2f));
    }
    TownSlab(b, V(0.0f, g + 0.6f, 130.4f), V(1.8f, 1.2f, 0.9f), darkSteel, MaterialMetal, 1.4f, true);
    Glow(Static(b, Place(V(0.0f, g + 1.28f, 130.4f), V(1.2f, 0.16f, 0.55f)), 1.0f, 0.65f, 0.12f, MeshCube), 1.4f);
    Static(b, Place(V(0.0f, g + 14.2f, 152.0f), V(98.0f, 0.95f, 1.6f)), yellow[0], yellow[1], yellow[2], MeshCube);

    {
        TownSlab(b, V(-36.0f, g + 0.05f, 176.0f), V(20.0f, 0.12f, 16.0f), white, MaterialTiles, 1.0f, true);
        TownSlab(b, V(-46.0f, g + 2.4f, 176.0f), V(0.4f, 4.8f, 16.0f), conc, MaterialConcrete, 1.0f, true);
        TownSlab(b, V(-36.0f, g + 2.4f, 184.0f), V(20.0f, 4.8f, 0.4f), conc, MaterialConcrete, 1.0f, true);
        DrawItem* gl = Static(b, Place(V(-36.0f, g + 2.4f, 168.0f), V(19.6f, 4.6f, 0.12f)), 0.08f, 0.22f, 0.26f, MeshCube);
        if (gl) gl->Params[1] = 2.0f;
        TownSlab(b, V(-36.0f, g + 4.9f, 176.0f), V(20.4f, 0.3f, 16.4f), darkSteel, MaterialMetal, 1.0f, true);
        Furniture(b, V(FactoryDesk.X, g + 0.45f, FactoryDesk.Z), V(2.4f, 0.9f, 1.1f), 0.35f, 0.24f, 0.16f, MaterialWood, 1.8f, true);
        Glow(Static(b, Place(V(FactoryDesk.X, g + 0.98f, FactoryDesk.Z), V(0.42f, 0.12f, 0.28f)), 0.2f, 0.9f, 0.45f, MeshRounded), 1.1f);
        BuildBulb(b, V(-36.0f, g + 4.2f, 176.0f), g + 4.75f);
    }
}

Vec StoryFloods[16];
int32_t StoryFloodCount = 0;

void BuildDeck(Bench& b, float x0, float x1, float z0, float z1, float y)
{
    const float wood[3] = { 0.36f, 0.27f, 0.18f };
    Surface(Static(b, Place(V((x0 + x1) * 0.5f, y - 0.06f, (z0 + z1) * 0.5f), V(x1 - x0, 0.12f, z1 - z0)), wood[0], wood[1], wood[2], MeshCube), MaterialWood, 2);
    bool alongX = x1 - x0 > z1 - z0;
    int n = static_cast<int>((alongX ? x1 - x0 : z1 - z0) / 1.6f) + 1;
    for (int k = 0; k <= n; k++)
        for (int s2 = 0; s2 < 2; s2++)
        {
            float u = k / static_cast<float>(n);
            float x = alongX ? Lerp(x0, x1, u) : (s2 ? x1 - 0.1f : x0 + 0.1f), z = alongX ? (s2 ? z1 - 0.1f : z0 + 0.1f) : Lerp(z0, z1, u);
            Static(b, Place(V(x, y - 0.6f, z), V(0.14f, 1.2f, 0.14f)), 0.22f, 0.17f, 0.12f, MeshCylinder);
        }
    FpsState& s = *b.Fps;
    if (s.RampCount < MaxRamps) s.Ramps[s.RampCount++] = { x0, x1, z0, z1, y, y };
}

void BuildMangrove(Bench& b, Random& rng, Vec at, float size)
{
    const float bark[3] = { 0.26f, 0.22f, 0.17f };
    Vec base = V(at.X, SwampWater + 1.2f * size, at.Z);
    for (int k = 0; k < 7; k++)
    {
        float a = k * 0.9f + rng.Range(-0.3f, 0.3f);
        Vec mid = Add(base, V(Cos(a) * 0.9f * size, 0.5f * size, Sin(a) * 0.9f * size));
        Vec foot = V(at.X + Cos(a) * 2.0f * size, SwampMud, at.Z + Sin(a) * 2.0f * size);
        Static(b, Segment(base, mid, 0.18f * size, 0.18f * size, V(1, 0, 0)), bark[0], bark[1], bark[2], MeshCapsule);
        Static(b, Segment(mid, foot, 0.14f * size, 0.14f * size, V(1, 0, 0)), bark[0], bark[1], bark[2], MeshTaper);
    }
    Static(b, Segment(base, Add(base, V(rng.Range(-0.4f, 0.4f), 3.2f * size, rng.Range(-0.4f, 0.4f))), 0.4f * size, 0.4f * size, V(1, 0, 0)), bark[0], bark[1], bark[2], MeshTaper);
    BuildCanopyTree(b, rng, Add(base, V(0, 1.2f * size, 0)), 3.6f * size);
    for (int k = 0; k < 5; k++)
    {
        Vec top = Add(base, V(rng.Range(-2.5f, 2.5f) * size, 3.4f * size, rng.Range(-2.5f, 2.5f) * size));
        Static(b, Segment(top, Add(top, V(0, -rng.Range(1.5f, 3.0f) * size, 0)), 0.05f, 0.05f, V(1, 0, 0)), 0.16f, 0.2f, 0.12f, MeshTaper);
    }
    AddOuter(*b.Fps, V(at.X, SwampWater + 1.5f, at.Z), V(1.0f * size, 3.0f, 1.0f * size));
}

void BuildStiltHut(Bench& b, Random& rng, Vec c, float floorY)
{
    const float plank[3] = { 0.4f, 0.32f, 0.22f }, tin[3] = { 0.38f, 0.36f, 0.32f };
    float w = 5.0f, d = 4.4f;
    for (int k = 0; k < 4; k++) Static(b, Place(V(c.X + (k % 2 ? w * 0.45f : -w * 0.45f), (SwampMud + floorY) * 0.5f, c.Z + (k / 2 ? d * 0.45f : -d * 0.45f)), V(0.25f, floorY - SwampMud, 0.25f)), 0.24f, 0.18f, 0.12f, MeshCylinder);
    BuildDeck(b, c.X - w * 0.5f, c.X + w * 0.5f, c.Z - d * 0.5f, c.Z + d * 0.5f, floorY);
    TownSlab(b, V(c.X - w * 0.33f, floorY + 1.2f, c.Z - d * 0.5f), V(w * 0.34f, 2.4f, 0.12f), plank, MaterialWood, 2, true);
    TownSlab(b, V(c.X + w * 0.33f, floorY + 1.2f, c.Z - d * 0.5f), V(w * 0.34f, 2.4f, 0.12f), plank, MaterialWood, 2, true);
    TownSlab(b, V(c.X, floorY + 2.2f, c.Z - d * 0.5f), V(w * 0.32f, 0.4f, 0.12f), plank, MaterialWood, 2, true);
    TownSlab(b, V(c.X, floorY + 1.2f, c.Z + d * 0.5f), V(w, 2.4f, 0.12f), plank, MaterialWood, 2, true);
    for (int s2 = -1; s2 <= 1; s2 += 2) TownSlab(b, V(c.X + s2 * w * 0.5f, floorY + 1.2f, c.Z), V(0.12f, 2.4f, d), plank, MaterialWood, 2, true);
    TownSlab(b, V(c.X, floorY + 2.55f, c.Z), V(w + 0.8f, 0.08f, d + 0.8f), tin, MaterialRust, 1.5f, false);
    Static(b, Place(V(c.X - 1.4f, floorY + 0.78f, c.Z + 1.4f), V(1.6f, 0.08f, 0.8f)), 0.3f, 0.24f, 0.16f, MeshCube);
    for (int k = 0; k < 2; k++)
    {
        Vec cage = V(c.X + 1.2f, floorY + 0.4f + k * 0.8f, c.Z + 1.5f);
        for (int e = 0; e < 4; e++) Static(b, Place(Add(cage, V(e % 2 ? 0.35f : -0.35f, 0, e / 2 ? 0.3f : -0.3f)), V(0.03f, 0.7f, 0.03f)), 0.5f, 0.5f, 0.52f, MeshCube);
        Static(b, Place(Add(cage, V(0, -0.35f, 0)), V(0.75f, 0.03f, 0.65f)), 0.4f, 0.4f, 0.42f, MeshCube);
        Static(b, Place(Add(cage, V(0, -0.25f, 0)), V(0.3f, 0.15f, 0.2f)), 0.3f, 0.08f, 0.08f, MeshRock);
    }
    BuildBulb(b, V(c.X, floorY + 2.0f, c.Z), floorY + 2.5f);
    BuildCorpse(b, rng, V(c.X - 0.5f, floorY, c.Z - 0.2f), rng.Range(0, 6.28f), rng.Unit() < 0.5f);
    FpsState& s = *b.Fps;
    if (s.RampCount < MaxRamps) s.Ramps[s.RampCount++] = { c.X - 0.7f, c.X + 0.7f, c.Z - d * 0.5f - 2.2f, c.Z - d * 0.5f, SwampWater + 0.3f, floorY };
    Static(b, Segment(V(c.X, SwampWater + 0.3f, c.Z - d * 0.5f - 2.2f), V(c.X, floorY, c.Z - d * 0.5f), 1.4f, 0.1f, V(1, 0, 0)), plank[0], plank[1], plank[2], MeshCube);
}

void BuildSwamp(Bench& b, Random& rng)
{
    DrawItem* water = Static(b, Place(V(-62, SwampWater, -113), V(68, 0.04f, 48)), 0.1f, 0.12f, 0.07f, MeshCube);
    if (water) water->Params[1] = 1.95f;
    float y = SwampWater + 0.3f;
    BuildDeck(b, -46, -32, -113.8f, -112.2f, y);
    BuildDeck(b, -78, -46, -113.8f, -112.2f, y);
    BuildDeck(b, -58.8f, -57.2f, -124, -113.8f, y);
    BuildDeck(b, -72.8f, -71.2f, -112.2f, -101, y);
    BuildStiltHut(b, rng, V(-58, 0, -126.2f), SwampMud + 1.9f);
    BuildStiltHut(b, rng, V(-72, 0, -98.8f), SwampMud + 1.9f);
    BuildStiltHut(b, rng, V(-84, 0, -113), SwampMud + 1.9f);
    for (int k = 0; k < 26; k++)
    {
        float x = rng.Range(-90, -34), z = rng.Range(-131, -95);
        if (Abs(z + 113) < 3.5f && x > -80) continue;
        if (DistanceXZ(V(x, 0, z), V(-62, 0, -112)) < 9) continue;
        BuildMangrove(b, rng, V(x, 0, z), rng.Range(0.7f, 1.2f));
    }
    for (int k = 0; k < 8; k++)
    {
        float x = rng.Range(-88, -36), z = rng.Range(-130, -96);
        Vec base = V(x, SwampMud, z);
        Vec top = Add(base, V(rng.Range(-1, 1), rng.Range(5, 8), rng.Range(-1, 1)));
        Static(b, Segment(base, top, 0.35f, 0.35f, V(1, 0, 0)), 0.18f, 0.16f, 0.14f, MeshTaper);
    }
    for (int k = 0; k < 48; k++)
    {
        float x = rng.Range(-90, -34), z = rng.Range(-131, -95);
        if (rng.Unit() < 0.5f)
            for (int q = 0; q < 5; q++) Static(b, Segment(V(x + rng.Range(-0.4f, 0.4f), SwampMud, z + rng.Range(-0.4f, 0.4f)), V(x + rng.Range(-0.6f, 0.6f), SwampWater + rng.Range(0.8f, 1.6f), z + rng.Range(-0.6f, 0.6f)), 0.04f, 0.04f, V(1, 0, 0)), 0.3f, 0.38f, 0.18f, MeshTaper);
        else
            for (int q = 0; q < 3; q++) Glow(Static(b, Place(V(x + rng.Range(-1, 1), SwampWater + 0.04f, z + rng.Range(-1, 1)), V(0.55f, 0.04f, 0.55f)), 0.16f, 0.72f, 0.58f, MeshCylinder), 0.45f);
    }
    {
        Vec c = V(-48, SwampMud + 0.2f, -101);
        Static(b, Orient(Normalize(V(1, 0.2f, 0.3f)), Normalize(V(-0.2f, 1, 0)), Normalize(V(-0.3f, 0, 1)), c, V(1.6f, 0.6f, 4.2f)), 0.55f, 0.55f, 0.5f, MeshRounded);
    }
    for (int k = 0; k < 7; k++) BuildCorpse(b, rng, V(rng.Range(-86, -40), SwampMud + 0.1f, rng.Range(-128, -98)), rng.Range(0, 6.28f), rng.Unit() < 0.5f);
    BuildFireBarrel(b, V(-46, 0, -110.8f));
    BuildFireBarrel(b, V(-73.6f, 0, -110.8f));
    PostChapter = 2;
    for (int k = 0; k < 10; k++) { float x = rng.Range(-86, -40), z = rng.Range(-128, -98); AddUnit(V(x, SwampMud, z), k < 2 ? 5 : 1, 20 + static_cast<int>(rng.Next() % 6), 23); }
    PostChapter = 1;
}

const int32_t MaxLabLamps = 24;
Vec LabLamps[MaxLabLamps];
int32_t LabLampCount = 0;

void BuildLiftHut(Bench& b, Vec at, float floor, bool northOpen)
{
    const float c[3] = { 0.48f, 0.5f, 0.5f };
    float y = floor;
    TownSlab(b, V(at.X - 3.2f, y + 1.6f, at.Z), V(0.3f, 3.2f, 6.0f), c, -1, 1, true);
    TownSlab(b, V(at.X + 3.2f, y + 1.6f, at.Z), V(0.3f, 3.2f, 6.0f), c, -1, 1, true);
    TownSlab(b, V(at.X, y + 1.6f, northOpen ? at.Z - 3.0f : at.Z + 3.0f), V(6.6f, 3.2f, 0.3f), c, -1, 1, true);
    TownSlab(b, V(at.X, y + 3.35f, at.Z), V(6.8f, 0.3f, 6.4f), c, MaterialConcrete, 1, false);
    for (int k = 0; k < 6; k++) Static(b, Place(V(at.X - 2.5f + k, y + 3.0f, northOpen ? at.Z - 2.82f : at.Z + 2.82f), V(0.5f, 0.2f, 0.04f)), k % 2 ? 0.1f : 0.9f, k % 2 ? 0.1f : 0.75f, 0.05f, MeshCube);
}

void BuildLab(Bench& b, Random& rng)
{
    const float roofC[3] = { 0.38f, 0.40f, 0.42f }, wallC[3] = { 0.32f, 0.36f, 0.39f }, tile[3] = { 0.26f, 0.30f, 0.33f };
    float y = LabFloor;
    TownGround = y;
    auto roof = [&](float x0, float x1, float z0, float z1) { if (x1 - x0 > 0.1f && z1 - z0 > 0.1f) TownSlab(b, V((x0 + x1) * 0.5f, LabRoof - 0.3f, (z0 + z1) * 0.5f), V(x1 - x0, 0.6f, z1 - z0), roofC, MaterialConcrete, 0.7f, true); };
    roof(-40, 40, 210, LabLiftDown.Z - 2.2f);
    roof(-40, -2.2f, LabLiftDown.Z - 2.2f, LabLiftDown.Z + 2.2f);
    roof(2.2f, 40, LabLiftDown.Z - 2.2f, LabLiftDown.Z + 2.2f);
    roof(-40, 40, LabLiftDown.Z + 2.2f, LabLiftUp.Z - 2.2f);
    roof(-40, -2.2f, LabLiftUp.Z - 2.2f, LabLiftUp.Z + 2.2f);
    roof(2.2f, 40, LabLiftUp.Z - 2.2f, LabLiftUp.Z + 2.2f);
    roof(-40, 40, LabLiftUp.Z + 2.2f, 294);
    BuildLiftHut(b, LabLiftDown, LabRoof, true);
    BuildLiftHut(b, LabLiftUp, LabRoof, false);
    for (float z = 216; z < 290; z += 6)
        for (int s = -1; s <= 1; s += 2)
        {
            if (s < 0 && (z == 222 || z == 270))
            {
                TownSlab(b, V(-30, 19.5f, z + 3), V(0.6f, 9, 6), wallC, MaterialMetal, 1);
                continue;
            }
            TownSlab(b, V(s * 30.0f, (y + LabRoof) * 0.5f, z + 3), V(0.6f, LabRoof - y, 6.0f), wallC, -1, 1, true);
        }
    for (float x = -30; x < 30; x += 6) { TownSlab(b, V(x + 3, (y + LabRoof) * 0.5f, 216), V(6.0f, LabRoof - y, 0.6f), wallC, -1, 1, true); TownSlab(b, V(x + 3, (y + LabRoof) * 0.5f, 290), V(6.0f, LabRoof - y, 0.6f), wallC, -1, 1, true); }
    TownSlab(b, V(0, y - 0.05f, 253), V(60, 0.12f, 74), tile, MaterialConcrete, 0.7f, true);
    Static(b, Place(V(0, y + 14.2f, 254), V(60, 0.25f, 58)), 0.13f, 0.15f, 0.17f, MeshCube);
    AddRoom(V(-29.7f, y - 0.4f, 216.3f), V(29.7f, LabRoof - 0.7f, 289.7f));
    TownSlab(b, V(18.0f, y + 0.45f, 226.2f), V(3.6f, 0.9f, 1.2f), roofC, MaterialMetal, 1.4f, true);
    Glow(Static(b, Place(V(18.0f, y + 0.95f, 226.2f), V(2.8f, 0.12f, 0.75f)), 0.15f, 0.88f, 1.0f, MeshCube), 1.6f);

    for (float x = -30; x < 30; x += 4) if (Abs(x + 2) > 4) TownSlab(b, V(x + 2, y + 2.5f, 232), V(4.0f, 5.0f, 0.4f), wallC, -1, 1, true);
    TownSlab(b, V(0, y + 4.5f, 232), V(8.0f, 1.0f, 0.4f), wallC, -1, 1, true);
    for (int s = -1; s <= 1; s += 2)
    {
        for (int bay = 0; bay < 2; ++bay)
        {
            float mid = 235.5f + bay * 7;
            for (int side = -1; side <= 1; side += 2)
            {
                float edge = mid + side * 2.5f;
                AddOuter(*b.Fps, V(s * 6.0f, y + 1.6f, edge), V(0.2f, 3.2f, 2));
                for (int bar = -2; bar <= 2; ++bar)
                    Static(b, Place(V(s * 6.0f, y + 1.6f, edge + bar * 0.48f), V(0.07f, 3.2f, 0.07f)), 0.3f, 0.32f, 0.34f, MeshCylinder);
            }
            Glow(Static(b, Place(V(s * 6.0f, y + 3.2f, mid), V(0.24f, 0.12f, 3.1f)), 0.94f, 0.42f, 0.14f), 1.25f);
        }
        for (float z = 232; z <= 246; z += 7) TownSlab(b, V(s * 18.0f, y + 2.0f, z), V(24.0f, 4.0f, 0.3f), wallC, -1, 1, true);
        for (int k = 0; k < 2; k++) BuildCorpse(b, rng, V(s * rng.Range(9, 26), y + 0.05f, rng.Range(234, 244)), rng.Range(0, 6.28f), true);
    }
    for (float x = -30; x < 30; x += 4) if (Abs(x + 2) > 6) TownSlab(b, V(x + 2, y + 2.5f, 246), V(4.0f, 5.0f, 0.4f), wallC, -1, 1, true);
    for (int k = 0; k < 4; k++)
    {
        float x = k % 2 ? 14.0f : -14.0f, z = k / 2 ? 274.0f : 252.0f;
        Surface(Static(b, Place(V(x, y + 0.6f, z), V(1.6f, 1.2f, 1.6f)), 0.25f, 0.26f, 0.27f, MeshCylinder), MaterialMetal, 1);
        AddOuter(*b.Fps, V(x, y + 0.6f, z), V(1.6f, 1.2f, 1.6f));
    }
    for (int k = 0; k < 8; k++)
    {
        float x = k % 2 ? 26.0f : -26.0f, z = 252 + (k / 2) * 9.0f;
        DrawItem* glass = Static(b, Place(V(x, y + 2.0f, z), V(2.2f, 4.0f, 2.2f)), 0.12f, 0.45f, 0.3f, MeshCylinder);
        if (glass) { glass->Params[0] = 0.25f; glass->Params[1] = 1.8f; }
        Static(b, Place(V(x, y + 4.15f, z), V(2.4f, 0.3f, 2.4f)), 0.3f, 0.32f, 0.33f, MeshCylinder);
        AddOuter(*b.Fps, V(x, y + 2, z), V(2.2f, 4, 2.2f));
    }
    Static(b, Place(V(LabKey.X, y + 0.55f, LabKey.Z), V(1.6f, 1.1f, 1.0f)), 0.3f, 0.32f, 0.34f, MeshRounded);
    DrawItem* key = Static(b, Place(V(LabKey.X, y + 1.18f, LabKey.Z), V(0.3f, 0.05f, 0.2f)), 0.9f, 0.7f, 0.2f, MeshRounded);
    if (key) key->Params[0] = 0.4f;
    for (int i = 0; i < 10; i++) BuildCorpse(b, rng, V(rng.Range(-24, 24), y + 0.05f, rng.Range(250, 284)), rng.Range(0, 6.28f), rng.Unit() < 0.8f);
    LabLampCount = 0;
    for (int k = 0; k < 6 && LabLampCount < MaxLabLamps; k++) LabLamps[LabLampCount++] = V(k % 2 ? 12.0f : -12.0f, y + 12.5f, 252 + (k / 2) * 12.0f);
    for (int k = 0; k < 4 && LabLampCount < MaxLabLamps; k++) LabLamps[LabLampCount++] = V(0, y + 3.8f, 220 + k * 7.0f);
    for (int k = 0; k < LabLampCount; k++)
    {
        DrawItem* tube = Static(b, Place(LabLamps[k], V(k < 6 ? 2.4f : 0.4f, 0.12f, 0.3f)), k < 6 ? 0.7f : 1.0f, k < 6 ? 0.9f : 0.15f, k < 6 ? 1.0f : 0.1f, MeshRounded);
        if (tube) tube->Params[0] = 0.9f;
    }
}

void BuildHQ(Bench& b, Random& rng)
{
    (void)rng;
    const float wallC[3] = { 0.46f, 0.49f, 0.51f }, darkC[3] = { 0.18f, 0.21f, 0.24f }, accent[3] = { 0.08f, 0.72f, 0.92f };
    StoryFloodCount = 0;

    {
        float cg = Ground(b, -15.0f, 316.0f);
        IslandEmitDynamic = false;
        BuildTransportHelicopter(b, V(-15.5f, cg, 316.5f), 2.15f, 0.4f, false);
        AddOuter(*b.Fps, V(-15.5f, cg + 1.5f, 316.5f), V(4.8f, 3.0f, 7.5f));
        BuildFireBarrel(b, V(-13.2f, 0, 318.2f));
        Glow(Static(b, Place(V(-11.8f, Ground(b, -11.8f, 315.0f) + 0.22f, 315.0f), V(0.58f, 0.36f, 0.42f)), 1.0f, 0.42f, 0.08f, MeshRounded), 1.6f);
    }

    float y = HqLevel;
    TownGround = y;
    float gate = RoadX(334);
    for (float x = -62; x < 62; x += 4)
    {
        if (Abs(x + 2 - gate) > 8.0f) TownSlab(b, V(x + 2, y + 3.0f, 334), V(4.0f, 6.0f, 1.4f), wallC, MaterialConcrete, 0.7f, true);
        TownSlab(b, V(x + 2, y + 3.0f, 426), V(4.0f, 6.0f, 1.4f), wallC, MaterialConcrete, 0.7f, true);
    }
    for (float z = 334; z < 426; z += 4)
        for (int s = -1; s <= 1; s += 2)
            TownSlab(b, V(s * 62.0f, y + 3.0f, z + 2), V(1.4f, 6.0f, 4.0f), wallC, MaterialConcrete, 0.7f, true);
    for (int s = -1; s <= 1; s += 2)
        TownSlab(b, V(gate + s * 9.2f, y + 4.8f, 334.0f), V(3.6f, 9.6f, 3.8f), darkC, MaterialMetal, 1.0f, true);
    TownSlab(b, V(gate, y + 8.4f, 334.0f), V(22.0f, 2.4f, 3.4f), darkC, MaterialMetal, 1.0f, true);

    for (int k = 0; k < 4; k++)
    {
        float x = k % 2 ? 57.5f : -57.5f, z = k / 2 ? 421.0f : 339.0f;
        TownSlab(b, V(x, y + 5.5f, z), V(4.8f, 11.0f, 4.8f), darkC, MaterialConcrete, 0.8f, true);
        TownSlab(b, V(x, y + 11.2f, z), V(5.8f, 0.45f, 5.8f), wallC, MaterialMetal, 1.0f, true);
        Glow(Static(b, Place(V(x, y + 12.1f, z), V(1.4f, 0.9f, 1.4f)), 0.85f, 0.92f, 1.0f, MeshCylinder), 1.6f);
        if (StoryFloodCount < 16) StoryFloods[StoryFloodCount++] = V(x, y + 11.8f, z);
    }

    const float hall[3] = { 0.58f, 0.62f, 0.65f };
    float x0 = -28, x1 = 28, z0 = 358, z1 = 414;
    for (float x = x0; x < x1; x += 4)
    {
        bool door = Abs(x + 2) < 7.0f;
        if (door) TownSlab(b, V(x + 2, y + 8.5f, z0), V(4, 5.0f, 0.7f), hall, MaterialConcrete, 0.8f, true);
        else TownSlab(b, V(x + 2, y + 5.5f, z0), V(4, 11.0f, 0.7f), hall, MaterialConcrete, 0.8f, true);
        TownSlab(b, V(x + 2, y + 5.5f, z1), V(4, 11.0f, 0.7f), hall, MaterialConcrete, 0.8f, true);
        if (!door) SetItem(Static(b, Place(V(x + 2, y + 7.2f, z0 - 0.38f), V(2.8f, 2.4f, 0.06f)), 0.08f, 0.16f, 0.22f, MeshCube), 0, 1, 1.9f);
    }
    for (float z = z0; z < z1; z += 4)
        for (int s = -1; s <= 1; s += 2)
            TownSlab(b, V(s * 28.0f, y + 5.5f, z + 2), V(0.7f, 11.0f, 4.0f), hall, MaterialConcrete, 0.8f, true);
    TownSlab(b, V(0, y + 11.25f, (z0 + z1) * 0.5f), V(57.0f, 0.55f, 57.0f), darkC, MaterialConcrete, 0.8f, true);

    auto slab = [&](float a0, float a1, float c0, float c1) {
        if (a1 - a0 > 0.1f && c1 - c0 > 0.1f)
            TownSlab(b, V((a0 + a1) * 0.5f, y - 0.2f, (c0 + c1) * 0.5f), V(a1 - a0, 0.4f, c1 - c0), wallC, MaterialTiles, 0.7f, true);
    };
    slab(x0, x1, z0, VaultLift.Z - 2.2f);
    slab(x0, -2.2f, VaultLift.Z - 2.2f, VaultLift.Z + 2.2f);
    slab(2.2f, x1, VaultLift.Z - 2.2f, VaultLift.Z + 2.2f);
    slab(x0, x1, VaultLift.Z + 2.2f, z1);
    AddRoom(V(x0 + 0.4f, y - 0.5f, z0 + 0.4f), V(x1 - 0.4f, y + 10.8f, z1 - 0.4f));

    {
        float mz = y + 3.6f;
        TownSlab(b, V(0, mz - 0.15f, 404.0f), V(54.0f, 0.3f, 16.0f), darkC, MaterialMetal, 1.1f, true);
        FpsState& s = *b.Fps;
        for (int side = -1; side <= 1; side += 2)
        {
            float sxp = side * 21.0f;
            Surface(IslandBeam(b, V(sxp, y + 0.05f, 382.0f), V(sxp, y + 1.8f, 388.0f), 3.6f, 0.24f, MeshCube, 0.25f, 0.28f, 0.31f), MaterialMetal, 1.2f);
            TownSlab(b, V(sxp, y + 1.72f, 389.2f), V(3.6f, 0.2f, 2.4f), darkC, MaterialMetal, 1.2f, true);
            Surface(IslandBeam(b, V(sxp, y + 1.8f, 390.4f), V(sxp, mz - 0.05f, 396.2f), 3.6f, 0.24f, MeshCube, 0.25f, 0.28f, 0.31f), MaterialMetal, 1.2f);
            if (s.RampCount + 2 < MaxRamps)
            {
                s.Ramps[s.RampCount++] = { sxp - 1.8f, sxp + 1.8f, 382.0f, 388.0f, y, y + 1.8f };
                s.Ramps[s.RampCount++] = { sxp - 1.8f, sxp + 1.8f, 390.4f, 396.2f, y + 1.8f, mz };
            }
        }
        TownSlab(b, V(0, y + 0.6f, 382.0f), V(4.8f, 1.2f, 4.8f), darkC, MaterialMetal, 1.3f, true);
        Glow(Static(b, Place(V(0, y + 1.35f, 382.0f), V(3.6f, 0.25f, 3.6f)), accent[0], accent[1], accent[2], MeshCylinder), 1.4f);
        for (int k = -2; k <= 2; ++k)
            Glow(Static(b, Place(V(k * 9.0f, mz + 2.8f, 412.8f), V(6.4f, 3.0f, 0.12f)), 0.08f, 0.32f, 0.45f, MeshCube), 0.75f);
    }

    {
        float pg = Ground(b, Helipad.X, Helipad.Z);
        Surface(Static(b, Place(V(Helipad.X, pg + 0.08f, Helipad.Z), V(20.0f, 0.16f, 20.0f)), 0.24f, 0.27f, 0.30f, MeshCylinder), MaterialMetal, 0.9f);
        for (int k = 0; k < 12; ++k)
        {
            float a = k * (2 * Pi / 12);
            Glow(Static(b, Place(V(Helipad.X + Cos(a) * 9.4f, pg + 0.2f, Helipad.Z + Sin(a) * 9.4f), V(0.42f, 0.18f, 0.42f)), k % 2 ? 0.1f : 1.0f, k % 2 ? 0.8f : 0.65f, k % 2 ? 1.0f : 0.12f, MeshCylinder), 1.6f);
        }
        Static(b, Place(V(Helipad.X - 1.8f, pg + 0.17f, Helipad.Z), V(0.7f, 0.02f, 5.6f)), 0.95f, 0.95f, 0.9f, MeshCube);
        Static(b, Place(V(Helipad.X + 1.8f, pg + 0.17f, Helipad.Z), V(0.7f, 0.02f, 5.6f)), 0.95f, 0.95f, 0.9f, MeshCube);
        Static(b, Place(V(Helipad.X, pg + 0.17f, Helipad.Z), V(3.0f, 0.02f, 0.7f)), 0.95f, 0.95f, 0.9f, MeshCube);
    }

    float v = VaultFloor;
    TownGround = v;
    TownSlab(b, V(0, v - 0.06f, 386.0f), V(56.0f, 0.14f, 56.0f), darkC, MaterialMetal, 0.55f, true);
    for (int s = -1; s <= 1; s += 2)
    {
        TownSlab(b, V(s * 27.5f, (v + y) * 0.5f, 386.0f), V(1.0f, y - v, 56.0f), darkC, MaterialConcrete, 0.8f, true);
        TownSlab(b, V(0, (v + y) * 0.5f, 386.0f + s * 27.5f), V(56.0f, y - v, 1.0f), darkC, MaterialConcrete, 0.8f, true);
    }
    for (int seg = 0; seg < 16; ++seg)
    {
        float a0 = seg * (2 * Pi / 16), a1 = (seg + 1) * (2 * Pi / 16), am = (a0 + a1) * 0.5f;
        Vec p = V(Cos(am) * 25.2f, (v + y) * 0.5f, 386.0f + Sin(am) * 25.2f);
        Vec tangent = V(-Sin(am), 0, Cos(am)), inward = V(-Cos(am), 0, -Sin(am));
        float chord = 2.0f * 25.2f * Sin(Pi / 16) + 0.4f;
        Surface(Static(b, Orient(tangent, V(0, 1, 0), inward, p, V(chord, y - v, 1.1f)), 0.16f, 0.20f, 0.24f, MeshCube), MaterialMetal, 0.8f);
        AddOuter(*b.Fps, p, V(Abs(tangent.X) * chord + 1.1f, y - v, Abs(tangent.Z) * chord + 1.1f));
        IslandBeam(b, V(Cos(a0) * 24.5f, y - 1.2f, 386.0f + Sin(a0) * 24.5f), V(Cos(a0) * 5.5f, y - 0.8f, 386.0f + Sin(a0) * 5.5f), 0.55f, 0.65f, MeshCube, 0.20f, 0.26f, 0.30f);
        Glow(Static(b, Place(V(Cos(am) * 24.2f, v + 5.5f, 386.0f + Sin(am) * 24.2f), V(0.35f, 8.5f, 0.35f)), accent[0], accent[1], accent[2], MeshCylinder), 1.3f);
    }
    Glow(Static(b, Place(V(0, y - 1.0f, 386.0f), V(12.0f, 0.35f, 12.0f)), accent[0], accent[1], accent[2], MeshCylinder), 1.6f);
    AddRoom(V(-26.5f, v - 0.5f, 359.5f), V(26.5f, y - 0.5f, 412.5f));

    Static(b, Place(V(VaultCenter.X, v + 0.32f, VaultCenter.Z), V(11.0f, 0.64f, 11.0f)), 0.18f, 0.22f, 0.25f, MeshCylinder);
    Glow(Static(b, Place(V(VaultCenter.X, v + 0.66f, VaultCenter.Z), V(8.2f, 0.08f, 8.2f)), accent[0], accent[1], accent[2], MeshCylinder), 1.1f);
    for (int side = -1; side <= 1; side += 2)
    {
        TownSlab(b, V(side * 15.5f, v + 0.6f, 373.0f), V(1.6f, 1.2f, 0.9f), darkC, MaterialMetal, 1.4f, true);
        Glow(Static(b, Place(V(side * 15.5f, v + 1.26f, 373.0f), V(1.1f, 0.16f, 0.55f)), accent[0], accent[1], accent[2], MeshCube), 1.5f);
    }
    TownSlab(b, V(VaultSample.X, v + 0.65f, VaultSample.Z), V(1.8f, 1.3f, 1.2f), wallC, MaterialMetal, 1.3f, true);
    Glow(Static(b, Place(V(VaultSample.X, v + 1.42f, VaultSample.Z), V(0.38f, 0.55f, 0.38f)), 0.2f, 0.95f, 0.85f, MeshCylinder), 1.8f);
    for (int k = 0; k < 6 && LabLampCount < MaxLabLamps; k++)
        LabLamps[LabLampCount++] = V(k % 2 ? 17.0f : -17.0f, y - 2.0f, 372 + (k / 2) * 14.0f);
}

void PlaceChapterUnits(Bench& b, Random& rng)
{
    PostChapter = 2;
    for (int i = 0; i < 34; i++)
    {
        float z = rng.Range(-245, -95);
        float x = RoadX(z) + rng.Range(-14, 14);
        int kind = rng.Unit() < 0.22f ? 2 : 1;
        AddUnit(V(x, Ground(b, x, z), z), kind, 20 + static_cast<int>(rng.Next() % 6), 21);
    }
    Vec oc = OutpostCenter();
    for (int i = 0; i < 6; i++) { float x = oc.X + rng.Range(-14, 14), z = oc.Z + rng.Range(-14, 14); AddUnit(V(x, Ground(b, x, z), z), 1, 20 + static_cast<int>(rng.Next() % 6), 22); }
    {
        const float sm[10][3] = {
            { -30.0f, 6.8f, -206.0f }, { -20.0f, 6.8f, -214.0f }, { -36.0f, 6.8f, -210.0f }, { -16.0f, 6.8f, -204.0f },
            { -34.0f, 10.2f, -221.0f }, { -20.0f, 10.2f, -221.0f }, { 4.0f, 6.8f, -206.0f }, { 14.0f, 6.8f, -204.0f },
            { 8.0f, 6.8f, -198.0f }, { 18.0f, 6.8f, -196.0f }
        };
        const int smL[10] = { LookShield, LookRifle, LookGunner, LookRifle, LookSniper, LookSniper, LookShield, LookMortar, LookRifle, LookOfficer };
        for (int k = 0; k < 10; ++k) AddUnit(V(sm[k][0], sm[k][1], sm[k][2]), 0, smL[k], 70, sm[k][1] > 9.0f ? 1 : 0);
    }
    {
        const float cp[10][3] = {
            { 64.0f, 8.2f, -178.0f }, { 86.0f, 8.2f, -172.0f }, { 96.0f, 8.2f, -186.0f }, { 112.0f, 8.2f, -162.0f },
            { 138.0f, 8.2f, -182.0f }, { 144.0f, 11.6f, -184.0f }, { 154.0f, 8.2f, -168.0f },
            { 52.0f, 14.3f, -214.0f }, { 166.0f, 14.3f, -212.0f }, { 168.0f, 14.3f, -158.0f }
        };
        const int cpL[10] = { LookRifle, LookShield, LookGunner, LookMortar, LookShield, LookOfficer, LookRifle, LookSniper, LookSniper, LookSniper };
        for (int k = 0; k < 10; ++k) AddUnit(V(cp[k][0], cp[k][1], cp[k][2]), 0, cpL[k], 71, cp[k][1] > 12.0f ? 1 : 0);
    }
    {
        AddUnit(V(135.0f, 11.2f, -120.0f), 0, LookOfficer, 72, 1);
        const float sl[11][3] = {
            { 126.0f, 11.2f, -118.0f }, { 142.0f, 11.2f, -118.0f }, { 132.0f, 11.2f, -128.0f },
            { 118.0f, 7.6f, -114.0f }, { 118.0f, 7.6f, -128.0f }, { 128.0f, 7.6f, -106.0f },
            { 148.0f, 7.6f, -114.0f }, { 152.0f, 7.6f, -126.0f }, { 160.0f, 7.6f, -114.0f },
            { 160.0f, 7.6f, -132.0f }, { 140.0f, 7.6f, -138.0f }
        };
        const int slL[11] = { LookShield, LookShield, LookMortar, LookGunner, LookRifle, LookShield, LookRifle, LookMortar, LookSniper, LookGunner, LookRifle };
        for (int k = 0; k < 11; ++k) AddUnit(V(sl[k][0], sl[k][1], sl[k][2]), 0, slL[k], 72, 0);
    }
    for (int k = 0; k < 10; ++k)
    {
        float x = -124.0f - (k % 5) * 4.5f, z = -128.0f + (k / 5) * 30.0f;
        AddUnit(V(x, 2.0f, z), k < 4 ? 0 : (k % 3 == 0 ? 5 : 2), k < 4 ? (k % 2 ? LookShield : LookRifle) : 20 + (k % 6), 73);
    }

    PostChapter = 3;
    float sx = RoadX(-92);
    const int lookS[5] = { LookGunner, LookShield, LookRifle, LookOfficer, LookMortar };
    for (int i = 0; i < 5; i++) { float x = sx - 6 + i * 2.4f, z = -86 - (i % 2) * 6.0f; AddUnit(V(x, Ground(b, x, z), z), 0, lookS[i], 31); }
    for (int i = 0; i < 4; i++) { float x = sx + rng.Range(-14, 14), z = rng.Range(-118, -100); AddUnit(V(x, Ground(b, x, z), z), 0, i == 0 ? LookSniper : LookRifle, 31); }
    const int lookN[7] = { LookShield, LookRifle, LookSniper, LookGunner, LookRifle, LookMortar, LookShield };
    for (int i = 0; i < 7; i++) { float x = -12.0f + i * 4.0f, z = 17.0f + (i % 2) * 3.0f; AddUnit(V(x, Ground(b, x, z), z), 0, lookN[i], 32); }
    for (int k = 0; k < 10; ++k)
    {
        float x = sx + (k < 5 ? -24.0f + k * 3.8f : 10.0f + (k - 5) * 4.2f), z = -86.0f - (k % 3) * 4.0f;
        AddUnit(V(x, 7.6f, z), 0, k % 4 == 0 ? LookShield : k % 4 == 1 ? LookMortar : k % 4 == 2 ? LookGunner : LookRifle, 80);
    }
    for (int k = 0; k < 12; ++k)
    {
        float x = -46.0f - k * 11.2f;
        AddUnit(V(x, 11.5f, -40.0f + (k % 2 ? 2.4f : -2.4f)), 0, k % 4 == 0 ? LookShield : k % 4 == 1 ? LookSniper : k % 4 == 2 ? LookHelix : LookGunner, 81, k % 4 == 1 ? 1 : 0);
    }
    for (int k = 0; k < 10; ++k)
    {
        float x = -62.0f - k * 10.2f;
        AddUnit(V(x, 4.2f, -40.0f + (k % 2 ? 1.5f : -1.5f)), 0, k % 3 == 0 ? LookShield : LookHelix, 82);
    }
    AddUnit(V(-46.0f, 7.6f, -54.0f), 0, LookShield, 33);
    AddUnit(V(-50.0f, 7.6f, -68.0f), 0, LookGunner, 33);
    AddUnit(V(-62.0f, 7.6f, -66.0f), 0, LookOfficer, 33);
    AddUnit(V(-42.0f, 7.6f, -76.0f), 0, LookSniper, 33, 1);
    {
        AddUnit(V(168.0f, 15.6f, -66.0f), 0, LookHelix, 83, 1);
        const float ef[12][3] = {
            { 162.0f, 15.6f, -62.0f }, { 174.0f, 15.6f, -62.0f }, { 164.0f, 12.0f, -66.0f }, { 172.0f, 12.0f, -68.0f },
            { 166.0f, 8.4f, -66.0f }, { 146.0f, 8.4f, -58.0f }, { 124.0f, 8.4f, -68.0f }, { 108.0f, 8.4f, -68.0f },
            { 86.0f, 8.4f, -60.0f }, { 70.0f, 8.4f, -64.0f }, { 174.0f, 8.4f, -44.0f }, { 150.0f, 8.4f, -74.0f }
        };
        const int efL[12] = { LookSniper, LookShield, LookHelix, LookShield, LookGunner, LookMortar, LookShield, LookHelix, LookGunner, LookRifle, LookSniper, LookMortar };
        for (int k = 0; k < 12; ++k) AddUnit(V(ef[k][0], ef[k][1], ef[k][2]), 0, efL[k], 83, 0);
    }
    for (int k = 0; k < 10; ++k)
    {
        float z = -62.0f + k * 7.2f;
        bool lower = (k == 4 || k == 7);
        float x = lower ? (RoadX(z) + 5.8f) : (RoadX(z) + (k % 2 ? 2.6f : -2.6f));
        AddUnit(V(x, lower ? 3.2f : BridgeDeck, z), 0, k % 3 == 0 ? LookShield : k % 3 == 1 ? LookHelix : LookGunner, 84);
    }
    for (int k = 0; k < 14; ++k)
    {
        float x = -28.0f + (k % 7) * 9.2f, z = 16.0f + (k / 7) * 14.0f;
        AddUnit(V(x, 7.5f, z), 0, k % 4 == 0 ? LookShield : k % 4 == 1 ? LookHelix : k % 4 == 2 ? LookMortar : LookGunner, 85);
    }
    for (int k = 0; k < 12; ++k)
    {
        float s = k < 6 ? -1.0f : 1.0f;
        float x = s * (42.0f + (k % 3) * 5.0f), z = 20.0f + ((k % 6) / 3) * 20.0f;
        AddUnit(V(x, 11.2f, z), 0, k % 3 == 0 ? LookSniper : k % 3 == 1 ? LookShield : LookHelix, 86, k % 3 == 0 ? 1 : 0);
    }

    PostChapter = 4;
    for (int i = 0; i < 38; i++)
    {
        float x = rng.Range(-44, 44), z = rng.Range(118, 182);
        float roll = rng.Unit();
        int kind = roll < 0.14f ? 5 : roll < 0.24f ? 6 : roll < 0.38f ? 2 : roll < 0.45f ? 4 : 1;
        AddUnit(V(x, Ground(b, x, z), z), kind, 20 + static_cast<int>(rng.Next() % 6), 41);
    }

    PostChapter = 5;
    for (int i = 0; i < 8; i++) { float x = -10.0f + (i % 4) * 6.6f, z = 226.0f + (i / 4) * 12.0f; AddUnit(V(x, LabFloor, z), 0, i % 3 == 0 ? LookShield : LookHelix, 51); }
    for (int i = 0; i < 16; i++)
    {
        float s = i % 2 ? 1.0f : -1.0f;
        float x = s * rng.Range(9, 27), z = rng.Range(234, 245);
        if (Abs(z - 239) < 1) z = z < 239 ? 237.6f : 240.4f;
        float roll = rng.Unit();
        AddUnit(V(x, LabFloor, z), roll < 0.2f ? 3 : roll < 0.32f ? 6 : roll < 0.5f ? 2 : 1, 20 + static_cast<int>(rng.Next() % 6), 51);
    }

    PostChapter = 6;
    for (int i = 0; i < 20; i++)
    {
        float x = rng.Range(-52, 52), z = rng.Range(338, 356);
        float roll = rng.Unit();
        int look = roll < 0.25f ? LookHelix : roll < 0.42f ? LookShield : roll < 0.58f ? LookGunner : roll < 0.72f ? LookSniper : roll < 0.84f ? LookMortar : LookRifle;
        AddUnit(V(x, Ground(b, x, z), z), 0, look, 61);
    }
    AddUnit(V(-10.0f, HqLevel, 376.0f), 0, LookShield, 64);
    AddUnit(V(10.0f, HqLevel, 376.0f), 0, LookShield, 64);
    AddUnit(V(-14.0f, HqLevel, 392.0f), 0, LookHelix, 64);
    AddUnit(V(14.0f, HqLevel, 392.0f), 0, LookHelix, 64);
    AddUnit(V(0.0f, HqLevel + 3.6f, 402.0f), 0, LookHelix, 64, 1);
    AddUnit(V(-12.0f, HqLevel + 3.6f, 404.0f), 0, LookSniper, 64, 1);
    PostChapter = 1;
}

void TagTownPosts(Bench& b, Random& rng)
{
    int count = 0;
    for (int i = 0; i < IslandPostCount; i++)
    {
        const IslandGuardPost& source = IslandPosts[i];
        Vec t = source.P;
        if (source.Chapter == 1 && source.Tag == 0 && source.Hold && t.Y > Ground(b, t.X, t.Z) + 4.5f) continue;
        IslandGuardPost& p = IslandPosts[count++];
        p = source;
        if (p.Chapter != 1 || p.Tag >= 10) continue;
        p.Tag = DistanceXZ(t, V(0, 0, -478)) <= 24 ? 1 : (Abs(t.X) < 24 && t.Z < -372 && t.Z > -468) ? 2 : 3;
        float roll = rng.Unit();
        if (roll < 0.08f) p.Look = LookShield;
        else if (roll < 0.24f) p.Look = LookGunner;
        else if (roll < 0.32f) p.Look = LookOfficer;
        else p.Look = LookRifle;
    }
    IslandPostCount = count;
}

void BuildStoryAmmo(Bench& b, Random& rng)
{
    const float spots[][2] = {
        { -24, -204 }, { 74, -182 }, { 136, -182 }, { 124, -124 },
        { 11, -145 }, { 7, -154 }, { -6, -100 }, { -60, -64 }, { 116, -68 }, { 164, -70 }, { 10, 25 },
        { -20, 20 }, { 22, 40 }, { -22, 42 }, { 20, 16 },
        { 16, 66 }, { 34, 72 }, { -40, 72 },
        { -26, 134 }, { 26, 134 }, { -26, 168 }, { 26, 168 },
        { 6, 205 }, { -4, 236 }, { 4, 244 },
        { -20, 252 }, { 20, 252 }, { -20, 282 }, { 20, 280 },
        { -15, 342 }, { 15, 342 }, { 6, 362 },
        { -18, 372 }, { 18, 372 }, { -18, 400 }, { 18, 400 },
    };
    for (const auto& p : spots) BuildAmmoCache(b, rng, V(p[0], Ground(b, p[0], p[1]), p[1]));
}

void BuildStoryFires(Bench& b)
{
    const float spots[][2] = {
        { 5.5f, -484 }, { -5.5f, -472 }, { 6.5f, -445 }, { -6.5f, -418 }, { 6.5f, -398 },
        { 15, -346 }, { -15, -374 }, { 15, -375 }, { -14.5f, -346 },
        { -6.5f, -322 }, { 6.5f, -296 }, { 30, -356 }, { -30, -364 },
        { 4, -146 }, { 17, -156 }, { -5, -104 }, { 12, 22 },
        { 3, 66 }, { 17, 66 }, { -18, 122 }, { 18, 122 },
        { -8, 340 }, { 8, 340 }, { 30, 350 }, { -30, 352 },
    };
    for (const auto& p : spots) BuildFireBarrel(b, V(p[0], 0, p[1]));
}

void BuildTownWallRun(Bench& b, Random& rng, Vec a, Vec c)
{
    const float wallC[3] = { 0.58f, 0.55f, 0.5f }, capC[3] = { 0.48f, 0.46f, 0.42f };
    Vec d = Sub(c, a);
    float len = Length(V(d.X, 0, d.Z));
    if (len < 0.5f) return;
    Vec dir = Mul(V(d.X, 0, d.Z), 1.0f / len);
    int n = MaxI(1, static_cast<int>(len / 3.0f));
    float seg = len / n;
    bool alongX = Abs(dir.X) > 0.5f;
    for (int k = 0; k < n; k++)
    {
        Vec m = Mad(a, dir, (k + 0.5f) * seg);
        float g = Ground(b, m.X, m.Z);
        float h = rng.Unit() < 0.15f ? rng.Range(2.3f, 2.6f) : 2.9f;
        Vec size = alongX ? V(seg + 0.02f, h + 0.6f, 0.3f) : V(0.3f, h + 0.6f, seg + 0.02f);
        TownSlab(b, V(m.X, g - 0.6f + (h + 0.6f) * 0.5f, m.Z), size, wallC, MaterialConcrete, 1.2f, true);
        TownSlab(b, V(m.X, g + h + 0.05f, m.Z), alongX ? V(seg + 0.05f, 0.1f, 0.38f) : V(0.38f, 0.1f, seg + 0.05f), capC, MaterialConcrete, 1, false);
        for (int q = 0; q < 4; q++)
        {
            Vec gp = Mad(Mad(a, dir, k * seg + rng.Range(0.2f, seg - 0.2f)), V(0, 1, 0), g + h + 0.12f);
            DrawItem* shard = Static(b, Orient(alongX ? V(1, 0, 0) : V(0, 0, 1), V(0, 1, 0), alongX ? V(0, 0, 1) : V(1, 0, 0), gp, V(0.12f, rng.Range(0.1f, 0.22f), 0.02f)), 0.3f, 0.45f, 0.35f, MeshTaper);
            if (shard) shard->Params[1] = 1.6f;
        }
        if (k % 2 == 0) TownSlab(b, V(m.X - (alongX ? seg * 0.5f : 0), g + h * 0.5f + 0.1f, m.Z - (alongX ? 0 : seg * 0.5f)), V(0.45f, h + 0.2f, 0.45f), capC, MaterialConcrete, 1, true);
        if (rng.Unit() < 0.12f) BloodWall(b, rng, V(m.X, g + rng.Range(0.6f, 1.6f), m.Z), alongX ? 0 : 1, 1);
        if (rng.Unit() < 0.3f) BuildStreetTrash(b, rng, V(m.X, g, m.Z), 0.8f, 3);
    }
}

void BuildBackyards(Bench& b, Random& rng)
{
    auto clear = [&](float x, float z, float r) {
        for (int h = 0; h < TownHouseCount; h++)
        {
            const HouseRect& q = TownHouses[h];
            if (x > q.X0 - r && x < q.X1 + r && z > q.Z0 - r && z < q.Z1 + r) return false;
        }
        if (Abs(x) < 9.5f) return false;
        if (Abs(x) < 38.5f && z > -386.5f && z < -328.5f) return false;
        if (x > 18 && x < 35 && z > -466 && z < -448) return false;
        if (x > -68 && x < -44 && z > -396 && z < -370) return false;
        if (x > -42 && x < -26 && z > -349 && z < -323) return false;
        if (z > -386 && z < -324 && Abs(z + 360) < 8) return false;
        return IslandAllowed(x, z) && IslandAllowed(x + r, z) && IslandAllowed(x - r, z) && IslandAllowed(x, z + r) && IslandAllowed(x, z - r);
    };
    for (int i = 0, placed = 0; i < 4000 && placed < 130; i++)
    {
        float x = rng.Range(-97, 97), z = rng.Range(-484, -256);
        float roll = rng.Unit();
        float need = roll < 0.12f ? 3.2f : roll < 0.3f ? 2.6f : 1.4f;
        if (!clear(x, z, need)) continue;
        placed++;
        float g = Ground(b, x, z);
        if (roll < 0.12f)
        {
            const float tin[3] = { 0.42f, 0.4f, 0.36f };
            TownSlab(b, V(x, g + 1.1f, z - 1.2f), V(2.4f, 2.2f, 0.1f), tin, MaterialRust, 1.5f, true);
            TownSlab(b, V(x - 1.2f, g + 1.1f, z), V(0.1f, 2.2f, 2.4f), tin, MaterialRust, 1.5f, true);
            TownSlab(b, V(x + 1.2f, g + 1.1f, z), V(0.1f, 2.2f, 2.4f), tin, MaterialRust, 1.5f, true);
            TownSlab(b, V(x, g + 2.3f, z), V(2.7f, 0.08f, 2.8f), tin, MaterialRust, 1.5f, false);
            BuildCrates(b, rng, V(x, g, z - 0.4f));
        }
        else if (roll < 0.22f) BuildWreckCar(b, rng, V(x, 0, z), rng.Range(0, 6.28f), rng.Unit() < 0.5f);
        else if (roll < 0.34f)
        {
            float span = rng.Range(3.0f, 4.5f);
            Vec p0 = V(x - span * 0.5f, g, z), p1 = V(x + span * 0.5f, g, z);
            const Vec poles[2] = { p0, p1 };
            for (const Vec& pole : poles) Static(b, Place(Add(pole, V(0, 1.1f, 0)), V(0.06f, 2.2f, 0.06f)), 0.3f, 0.28f, 0.25f, MeshCylinder);
            Static(b, Place(V(x, g + 2.1f, z), V(span, 0.015f, 0.015f)), 0.2f, 0.2f, 0.2f, MeshCube);
            for (int c = 0; c < 4; c++)
            {
                float u = (c + 0.5f) / 4 - 0.5f;
                float tone = rng.Range(0.3f, 0.75f);
                Surface(Static(b, Place(V(x + u * span * 0.85f, g + 1.75f, z), V(0.5f, 0.7f, 0.03f)), tone, tone * rng.Range(0.7f, 1.0f), tone * rng.Range(0.6f, 1.0f), MeshCube), MaterialFabric, 3);
            }
        }
        else if (roll < 0.48f) BuildCrates(b, rng, V(x, g, z));
        else if (roll < 0.62f) BuildStreetTrash(b, rng, V(x, g, z), 1.4f, 6);
        else if (roll < 0.7f)
        {
            for (int c = 0; c < 6; c++) Static(b, Orient(V(1, 0, 0), V(0, 1, 0), V(0, 0, 1), V(x, g + 0.12f + (c / 3) * 0.2f, z + (c % 3) * 0.22f - 0.22f), V(1.4f, 0.18f, 0.18f)), 0.4f, 0.28f, 0.18f, MeshCylinder);
            AddOuter(*b.Fps, V(x, g + 0.25f, z), V(1.4f, 0.5f, 0.7f));
        }
        else if (roll < 0.82f) BuildCanopyTree(b, rng, V(x, g - 0.3f, z), rng.Range(4.0f, 6.5f));
        else if (roll < 0.9f) BuildPalm(b, rng, V(x, g - 0.2f, z), rng.Range(6.0f, 10.0f), Normalize(V(rng.Range(-1, 1), 0, rng.Range(-1, 1))));
        else BuildShrub(b, rng, V(x, g, z), rng.Range(0.9f, 1.8f));
    }
}

void ClampTownPosts()
{
    for (int i = 0; i < IslandPostCount; i++)
    {
        IslandGuardPost& p = IslandPosts[i];
        if (p.Chapter != 1 || p.Tag >= 10) continue;
        auto fix = [](Vec& v) {
            if (v.X < -36.0f && v.Z < -386.0f) return;
            bool band = v.Z > -388 && v.Z < -322.5f;
            float lim = band ? 95.5f : 33.5f;
            v.X = Clamp(v.X, -lim, lim);
        };
        fix(p.P);
        if (Dot(p.P2, p.P2) > 0.01f) fix(p.P2);
    }
}

void BuildTownWalls(Bench& b, Random& rng)
{
    BuildTownWallRun(b, rng, V(-35.5f, 0, -456.0f), V(-35.5f, 0, -389.5f));
    BuildTownWallRun(b, rng, V(-35.5f, 0, -389.5f), V(-45.0f, 0, -389.5f));
    BuildTownWallRun(b, rng, V(-67.0f, 0, -389.5f), V(-97.5f, 0, -389.5f));
    BuildTownWallRun(b, rng, V(-97.5f, 0, -389.5f), V(-97.5f, 0, -321.0f));
    BuildTownWallRun(b, rng, V(-97.5f, 0, -321.0f), V(-35.5f, 0, -321.0f));
    BuildTownWallRun(b, rng, V(-35.5f, 0, -321.0f), V(-35.5f, 0, -252.0f));

    BuildTownWallRun(b, rng, V(35.5f, 0, -485.0f), V(35.5f, 0, -389.5f));
    BuildTownWallRun(b, rng, V(35.5f, 0, -389.5f), V(97.5f, 0, -389.5f));
    BuildTownWallRun(b, rng, V(97.5f, 0, -389.5f), V(97.5f, 0, -321.0f));
    BuildTownWallRun(b, rng, V(97.5f, 0, -321.0f), V(35.5f, 0, -321.0f));
    BuildTownWallRun(b, rng, V(35.5f, 0, -321.0f), V(35.5f, 0, -252.0f));
    BuildBackyards(b, rng);
    ClampTownPosts();
}

#include "PlayPumpStation.h"
#include "PlayWestWing.h"
#include "PlayCh2Ch3.h"

void BuildNorth(Bench& b, Random& rng)
{
    BuildTownWalls(b, rng);
    BuildSwamp(b, rng);
    BuildPumpStation(b);
    BuildStoryAmmo(b, rng);
    BuildStoryFires(b);
    TagTownPosts(b, rng);
    BuildTrailDetails(b, rng);
    BuildSawmillComplex(b, rng);
    BuildQuarantineCamp14(b, rng);
    BuildEastSluiceDock(b, rng);
    BuildOutpost2(b, rng);
    BuildCh2FobAndSwampUpgrades(b, rng);
    BuildBridge(b, rng);
    BuildCh3ExpandedComplexes(b, rng);
    BuildFactory(b, rng);
    BuildLab(b, rng);
    BuildWestWing(b);
    BuildHQ(b, rng);
    PlaceChapterUnits(b, rng);
}

void StartStoryCine(FpsState& s, int32_t id, const FpsState::CineShot* shots, int32_t count);
void ExitPlayerTank(Bench& b);

enum StepType : int32_t { SReach, SKill, SAmmo, SUse, SDefend, SBoss, SLift, SKillAll, STower, SEnd, STank, SPumps, SIsolation, SExtract, SRecord, SResearch, SWeapon, SBoardTank, SBlastDoor, SDestroy };
struct StoryStep { int32_t Chapter, Type, Text, Arg; float X, Z, Radius, Y; int32_t Start[3], Done[3]; };
const StoryStep Steps[] = {
    { 1, SReach, OFollow, 0, 0, -480, 20, 2.5f, { LRavenTown, -1, -1 }, { -1, -1, -1 } },
    { 1, SKill, OCheckpoint, 1, 0, -478, 0, 2.5f, { LBeaconCheckpoint, -1, -1 }, { LWrenchCheckpointDone, -1, -1 } },
    { 1, SAmmo, OAmmo, 0, 0, 0, 0, 0, { LWrenchAmmo, -1, -1 }, { LWrenchAmmoDone, -1, -1 } },
    { 1, SKill, OHarbor, 10, -110, -465, 0, 2.5f, { LHarborIntro, LHarborShip, -1 }, { -1, -1, -1 } },
    { 1, SKill, ORadarTower, 11, -75, -429, 0, 14.5f, { LBeaconTower, LVultureTaunt, -1 }, { LVultureDead, LRavenNorth, LEgretNorth } },
    { 1, SKill, OStreet, 2, 0, -420, 0, 2.5f, { LBeaconStreet, LAnvilStreet, -1 }, { -1, -1, -1 } },
    { 1, STank, OTank, 0, 0, -360, 0, 3.0f, { LTankIntro, LTankAnvil, -1 }, { LTankDead, -1, -1 } },
    { 1, SKill, OSchoolRadio, 12, 42, -344, 0, 1.5f, { -1, -1, -1 }, { LSchoolIntercept, -1, -1 } },
    { 1, SKill, OClearTown, 3, 0, -330, 0, 2.5f, { LAnvilClear, -1, -1 }, { LRavenDone, LWrenchDone, -1 } },
    { 1, SUse, ONorthBreach, 0, -2.31f, -250.5f, 4.5f, 1.0f, { -1, -1, -1 }, { LNorthBreach, -1, -1 } },

    { 2, SReach, ONorthGate, 0, -3.8f, -238.0f, 12, 2.5f, { LSawmillIntro, LBeaconJungle, -1 }, { -1, -1, -1 } },
    { 2, SWeapon, OLoggingCamp, 0, -17.8f, -212.0f, 3.2f, 1.15f, { -1, -1, -1 }, { LLoggingShotgun, -1, -1 } },
    { 2, SKill, OSawmillClear, 70, -28.0f, -213.0f, 0, 2.5f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 2, SUse, OOtisLog, 0, -34.0f, -214.0f, 3.4f, 1.15f, { -1, -1, -1 }, { LOtisTape, -1, -1 } },
    { 2, SUse, OSawmillGen, 0, 18.6f, -198.0f, 3.6f, 1.15f, { -1, -1, -1 }, { LSawmillGenDone, -1, -1 } },
    { 2, SReach, OCamp14Reach, 0, 64.0f, -192.0f, 16, 2.5f, { LCamp14Intro, -1, -1 }, { -1, -1, -1 } },
    { 2, SUse, OCamp14Autopsy, 0, 142.0f, -190.0f, 3.4f, 4.55f, { -1, -1, -1 }, { LCamp14Autopsy, -1, -1 } },
    { 2, SDestroy, OCamp14Jammers, (1 << 4) | (1 << 5), 122.0f, -164.0f, 3.2f, 1.0f, { -1, -1, -1 }, { LCamp14JammersDone, -1, -1 } },
    { 2, SKill, OCamp14Outbreak, 71, 102.0f, -176.0f, 0, 2.5f, { LCamp14Clash, -1, -1 }, { -1, -1, -1 } },
    { 2, SReach, OSluiceReach, 0, 134.0f, -138.0f, 16, 2.5f, { LRossTaunt, -1, -1 }, { -1, -1, -1 } },
    { 2, SKill, ORossBoss, 72, 135.0f, -122.0f, 0, 4.0f, { -1, -1, -1 }, { LRossDead, -1, -1 } },
    { 2, SUse, OSluiceGate, 0, 136.0f, -122.0f, 3.4f, 4.78f, { -1, -1, -1 }, { LSluiceOpened, -1, -1 } },
    { 2, SReach, OOutpost, 0, 10.4f, -150.0f, 12, 2.5f, { LBeaconOutpost, -1, -1 }, { -1, -1, -1 } },
    { 2, SUse, ORecorder, 0, 14.4f, -147.0f, 2.6f, 0.6f, { -1, -1, -1 }, { LTape1, LRavenLin, -1 } },
    { 2, SDefend, OHoldOutpost, 70, 10.4f, -150.0f, 0, 2.5f, { LEgretHorde, LWrenchHold, -1 }, { LBeaconHoldDone, -1, -1 } },
    { 2, SReach, OSwamp, 0, -40.0f, -112.0f, 12, 2.0f, { LRavenSwamp, LSwampNestsIntro, -1 }, { -1, -1, -1 } },
    { 2, SDestroy, OSwampNests, (1 << 7) | (1 << 8) | (1 << 9), -68.0f, -116.0f, 3.2f, 1.0f, { -1, -1, -1 }, { LSwampNestsDone, -1, -1 } },
    { 2, SLift, OPumpLift, 6, -117.0f, -113.0f, 2, 1.5f, { LEgretSwamp, -1, -1 }, { -1, -1, -1 } },
    { 2, SKill, OPumpEntryClear, 73, -134.0f, -113.0f, 0, 2.0f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 2, SPumps, OPump, 2, -152.0f, -113.0f, 4, 1.5f, { LPumpPower, -1, -1 }, { LPumpRecord, -1, -1 } },
    { 2, SRecord, OStaff1, 0, -191.0f, -135.0f, 2, 1.0f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 2, SUse, OArchive, 0, -186.0f, -113.0f, 3.2f, 1.4f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 2, SBoss, ODrowned, BossDrowned, -220.0f, -113.0f, 0, 3.5f, { LDrownedIntro, LDrownedTip, -1 }, { LDrownedDead, LPumpExit, -1 } },
    { 2, SLift, OPumpReturn, 7, -117.0f, -113.0f, 2, 1.5f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 2, SReach, OCreek, 0, -11.5f, -80.0f, 14, 2.5f, { LRavenCreek, -1, -1 }, { -1, -1, -1 } },

    { 3, SKill, OSouthTrench, 80, -10.0f, -90.0f, 0, 2.5f, { LSouthTrenchIntro, -1, -1 }, { -1, -1, -1 } },
    { 3, SKill, OBridgeHead, 31, -12.5f, -90.0f, 0, 2.5f, { LBeaconBridge, -1, -1 }, { -1, -1, -1 } },
    { 3, SUse, OVanceBroadcast, 0, -0.6f, -84.0f, 3.8f, 1.15f, { -1, -1, -1 }, { LVanceSos1, LDamIntro, -1 } },
    { 3, SReach, ODamCrest, 0, -36.0f, -44.0f, 14, 4.9f, { LDamCrestIntro, -1, -1 }, { -1, -1, -1 } },
    { 3, SKill, ODamCrest, 81, -110.0f, -40.0f, 0, 9.5f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 3, SWeapon, ODamPower, 1, -66.0f, -70.0f, 3.2f, 1.0f, { -1, -1, -1 }, { LDamLmg, -1, -1 } },
    { 3, SKill, ODamGallery, 82, -106.0f, -40.0f, 0, 2.0f, { -1, -1, -1 }, { LDamGalleryDone, -1, -1 } },
    { 3, SDestroy, ODamTransformers, (1 << 12) | (1 << 13), -40.0f, -67.0f, 3.4f, 1.0f, { -1, -1, -1 }, { LDamTransDone, -1, -1 } },
    { 3, SUse, ODamBreaker, 0, -66.0f, -61.8f, 3.2f, 1.2f, { -1, -1, -1 }, { LDamBreakerDone, LEastCliffIntro, -1 } },
    { 3, SReach, OEastCliffReach, 0, 66.0f, -62.0f, 16, 2.5f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 3, SDestroy, OEastHowitzers, (1 << 14) | (1 << 15), 116.0f, -52.0f, 4.0f, 1.0f, { -1, -1, -1 }, { LHowitzerBlown, -1, -1 } },
    { 3, SKill, OGravesBoss, 83, 168.0f, -66.0f, 0, 8.2f, { LGravesTaunt, -1, -1 }, { LGravesDead, -1, -1 } },
    { 3, SUse, OGravesCodes, 0, 168.0f, -66.0f, 3.6f, 8.38f, { -1, -1, -1 }, { LBridgePush, -1, -1 } },
    { 3, SKill, OBridgeMidPush, 84, -6.0f, -42.0f, 0, 14.0f, { LWrenchAmbush, LBridgeSurge, -1 }, { -1, -1, -1 } },
    { 3, SReach, OBridgeMidPush, 0, -5.5f, -34.0f, 12, 14.0f, { -1, -1, -1 }, { LBridgeBombCrisis, -1, -1 } },
    { 3, SDestroy, OBridgeUnderBombs, (1 << 16) | (1 << 17), 0.0f, -32.0f, 3.2f, 1.0f, { -1, -1, -1 }, { LBridgeBombsSafe, -1, -1 } },
    { 3, SReach, OBridgeNorthExit, 0, 4.0f, 12.0f, 12, 2.5f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 3, SKill, OCross, 32, 0.0f, 18.0f, 0, 2.5f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 3, SKill, OCitadelOuter, 85, 0.0f, 26.0f, 0, 2.5f, { LCitadelOuterIntro, -1, -1 }, { -1, -1, -1 } },
    { 3, SKill, OCitadelRamparts, 86, 42.0f, 32.0f, 0, 4.7f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 3, SUse, OCitadelArmory, 0, 46.0f, 34.0f, 3.6f, 4.88f, { -1, -1, -1 }, { LCitadelArmoryDone, -1, -1 } },
    { 3, SUse, OVanceRadio, 0, -46.0f, 34.0f, 3.6f, 4.88f, { -1, -1, -1 }, { LVanceDying, LVanceMutiny, -1 } },
    { 3, SReach, OCitadelOuter, 0, 0.0f, 22.0f, 14, 2.5f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 3, SBoss, OVulcan, BossVulcan, 0.0f, 32.0f, 0, 3.0f, { LVulcanIntro, LAnvilCore, -1 }, { LVulcanDeath, LRavenVulcan, -1 } },
    { 3, SUse, OCitadelNorthGate, 0, 0.0f, 54.0f, 4.2f, 1.15f, { -1, -1, -1 }, { LCitadelGateOpen, -1, -1 } },

    { 4, SReach, OFactory, 0, 9.5f, 64, 12, 2.5f, { LCanyonIntro, LEgretSmell, -1 }, { -1, -1, -1 } },
    { 4, SWeapon, OQuarantine, 2, -48.0f, 78.0f, 3.2f, 1.0f, { -1, -1, -1 }, { LThermiteUnlock, -1, -1 } },
    { 4, SBoardTank, OBoardTank, 0, 54.0f, 78.0f, 5.2f, 2.2f, { -1, -1, -1 }, { LTankBoard, -1, -1 } },
    { 4, SBoss, OTankBoss, BossHound, 0, 92, 0, 3.2f, { LIronjawIntro, -1, -1 }, { LIronjawDead, -1, -1 } },
    { 4, SBlastDoor, OBlastDoor, 0, 0, 114.0f, 14.0f, 5.0f, { -1, -1, -1 }, { LBlastDoorOpen, LBeaconInside, -1 } },
    { 4, SUse, OValve, 0, 36.0f, 128.0f, 3.4f, 4.2f, { LRavenValve, -1, -1 }, { -1, -1, -1 } },
    { 4, SDefend, OHoldValve, 55, 0, 134, 0, 2.5f, { LWrenchValve, LWrenchSpitter, -1 }, { -1, -1, -1 } },
    { 4, SRecord, OStaff2, 1, 24, 134, 2, 1, { -1, -1, -1 }, { -1, -1, -1 } },
    { 4, SBoss, OBrood, BossBrood, 0, 152, 0, 4.0f, { LEgretBrood, LAnvilSacs, -1 }, { LWrenchBroodDead, -1, -1 } },
    { 4, SUse, OLog, 0, -36.0f, 172.4f, 3.2f, 1.1f, { -1, -1, -1 }, { LTapeLog, LEgretLog, -1 } },

    { 5, SReach, OLabGate, 0, 0, 216, 9, 2.0f, { LRavenLab, -1, -1 }, { -1, -1, -1 } },
    { 5, SLift, OElevator, 0, 0, 222, 2.0f, 1.5f, { LWrenchLift, LEgretLift, -1 }, { -1, -1, -1 } },
    { 5, SWeapon, OArmoryEm, 3, 18.0f, 224.2f, 3.2f, 1.0f, { -1, -1, -1 }, { LArmoryEm, -1, -1 } },
    { 5, SRecord, OStaff3, 2, -21, 222, 2, 1, { -1, -1, -1 }, { -1, -1, -1 } },
    { 5, SIsolation, OLabSeal, 3, 0, 230, 2.4f, 1.3f, { LLabSeal, -1, -1 }, { LLabMemory, -1, -1 } },
    { 5, SKill, OLabClear, 51, 0, 240, 0, 2.0f, { LBeaconGuards, LHelixClash, -1 }, { -1, -1, -1 } },
    { 5, SResearch, OIntake, 0, -114, 246, 10, 1.5f, { LIntake, -1, -1 }, { -1, -1, -1 } },
    { 5, SResearch, OCold, 1, -210, 246, 10, 1.5f, { LCold, -1, -1 }, { -1, -1, -1 } },
    { 5, SResearch, OGarden, 2, -306, 246, 10, 1.5f, { LGarden, -1, -1 }, { -1, -1, -1 } },
    { 5, SResearch, OArchiveRow, 3, -306, 342, 10, 1.5f, { LArchiveRow, -1, -1 }, { -1, -1, -1 } },
    { 5, SResearch, OGrid, 4, -210, 342, 10, 1.5f, { LGrid, LBlackoutStart, -1 }, { LBlackoutClear, -1, -1 } },
    { 5, SResearch, OSignal, 5, -114, 342, 10, 1.5f, { LSignal, -1, -1 }, { -1, -1, -1 } },
    { 5, SReach, OBackToLab, 0, -22, 273, 5, 1, { LReturnLab, -1, -1 }, { -1, -1, -1 } },
    { 5, SBoss, OMatriarch, BossMatriarch, 0, 262, 0, 5.0f, { LEgretChains, LAnvilTumors, -1 }, { -1, -1, -1 } },
    { 5, SUse, OKey, 0, 0, 279, 2.6f, 1.5f, { -1, -1, -1 }, { LRavenKey, -1, -1 } },
    { 5, SLift, OLiftUp, 3, 0, 286, 2.0f, 1.5f, { -1, -1, -1 }, { -1, -1, -1 } },

    { 6, SUse, OCrashBlackbox, 0, -11.4f, 315.0f, 3.4f, 1.0f, { -1, -1, -1 }, { LCrashBlackbox, -1, -1 } },
    { 6, SKill, OHQ, 61, -10.8f, 345, 0, 2.5f, { LRavenFinal, -1, -1 }, { -1, -1, -1 } },
    { 6, SKill, ORotunda, 64, 0, 390, 0, 3.0f, { LWardenIntro, -1, -1 }, { LWardenDead, -1, -1 } },
    { 6, SLift, OVault, 4, 0, 364, 2.0f, 1.5f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 6, SRecord, OStaff4, 3, -14, 378, 2, 1, { -1, -1, -1 }, { -1, -1, -1 } },
    { 6, SBoss, OZero, BossZero, 0, 388, 0, 4.0f, { LLinZero, -1, -1 }, { -1, -1, -1 } },
    { 6, SUse, OSample, 0, 0, 400.0f, 3.2f, 1.4f, { -1, -1, -1 }, { LEgretOver, LAnvilSample, LReactorEscape } },
    { 6, SLift, OReactorEscape, 5, 0, 364, 2.0f, 1.5f, { -1, -1, -1 }, { -1, -1, -1 } },
    { 6, SReach, OExtract, 0, 42, 348, 8, 2.0f, { LQinPad, -1, -1 }, { -1, -1, -1 } },
    { 6, SExtract, OExtractionHold, 45, 42, 348, 10, 1, { LExtractionHold, -1, -1 }, { -1, -1, -1 } },
    { 6, SEnd, OEnd, 0, 42, 348, 0, 2.0f, { LRavenEnd, LAnvilEnd, -1 }, { -1, -1, -1 } },
};
const int32_t StepCount = sizeof(Steps) / sizeof(Steps[0]);

struct LiftDef { float X, Z, Top, Bottom; };
const int LiftCount = 4;
const LiftDef Lifts[LiftCount] = { { 0, 222, LabRoof, LabFloor }, { 0, 286, LabRoof, LabFloor }, { 0, 364, HqLevel, VaultFloor }, { -117, -113, PumpRoof, PumpFloor } };
float LiftY[LiftCount] = { LabRoof, LabFloor, HqLevel, PumpRoof };
struct LiftRide { int32_t Active, Lift; float T, From, To; };
LiftRide IslandRide = {};

struct PlazaStop { float X, Z; int Next[6]; };
const PlazaStop PlazaStops[] = {
    {    0, -335, { 1 } },
    {    0, -352, { 2, 8 } },
    {  -19, -357, { 1, 3, 8, 9 } },
    {  -21, -379, { 2, 4, 5, 9 } },
    {  -10, -376, { 3, 5, 6, 7, 11 } },
    {    0, -374, { 3, 4, 6, 11 } },
    { 18.5f, -380, { 4, 5, 7 } },
    {   19, -359, { 4, 6, 8, 10, 11 } },
    {   10, -352, { 1, 2, 7, 9, 10 } },
    {  -29, -357, { 2, 3, 8 } },
    {   28, -362, { 7, 8 } },
    {    1, -368, { 4, 5, 7 } },
};
const int PlazaStopCount = sizeof(PlazaStops) / sizeof(PlazaStops[0]);
struct StoryTankState
{
    int32_t Active, Hits, Infantry, Decoy, Warned;
    float Fire, Shell, Mg, MgBurst, DecoyTimer, DeadTime;
    Vec Spot;
    uint8_t Tracked[64];
    int From, To, Visit, LastVisit[PlazaStopCount];
    float Pause, Blocked;
};
StoryTankState StoryTank = {};
float IslandRally = 0;
struct RocketShot { Vec P, V; float Life; int32_t Active, Kind; };
RocketShot Rockets[8];
const float LiftSeconds = 7.0f;

float LiftGround(float x, float z, float feet, float ground)
{
    for (int k = 0; k < LiftCount; k++)
        if (Abs(x - Lifts[k].X) < 1.9f && Abs(z - Lifts[k].Z) < 1.9f && LiftY[k] <= feet + 0.05f && LiftY[k] > ground) ground = LiftY[k];
    return ground;
}

bool IslandLiftPlayer(Bench& b)
{
    if (!IslandRide.Active) return false;
    const LiftDef& l = Lifts[IslandRide.Lift];
    float k = Smooth(Clamp(IslandRide.T / LiftSeconds, 0, 1));
    float y = Lerp(IslandRide.From, IslandRide.To, k);
    LiftY[IslandRide.Lift] = y;
    b.Player.Feet = V(l.X + 0.6f, y, l.Z - 0.4f);
    b.Player.Vertical = 0;
    b.Player.Grounded = true;
    b.Player.Keys = {};
    return true;
}

struct AcidShot { Vec P, V; float Life; int32_t Active; };
AcidShot AcidShots[32];

void ResetStory()
{
    IslandRide = {};
    StoryTank = {};
    IslandSupplyCool = 0;
    IslandSupplyCount = 0;
    IslandGrenadeGap = 0;
    LiftY[0] = LabRoof; LiftY[1] = LabFloor; LiftY[2] = HqLevel; LiftY[3] = PumpRoof;
    for (int k = 0; k < 32; k++) AcidShots[k] = {};
    for (int k = 0; k < 8; k++) Rockets[k] = {};
    IslandOpen = 1;
}

void AddAcid(FpsState& s, Vec p, float radius, float life, int32_t kind)
{
    for (int k = 0; k < 24; k++)
        if (s.Acids[k].Life <= 0) { s.Acids[k] = { p, radius, life, kind }; return; }
}

void AddRing(FpsState& s, Vec p, float speed, float life)
{
    for (int k = 0; k < 6; k++)
        if (s.Rings[k].Life <= 0) { s.Rings[k] = { p, 0.5f, speed, life, 0 }; return; }
}

void UnlockWeapon(Bench& b, int32_t arg)
{
    FpsState& s = *b.Fps;
    if (arg == 2)
    {
        s.ThermiteUnlocked = true;
        b.Player.Bombs = SkillCharges;
        s.UnlockedWeapon = -1;
        s.WeaponPopup = 4.2f;
        Emit(b.Sounds, Ding, 0.55f);
        return;
    }
    int32_t slot = arg == 0 ? WeaponShotgun : arg == 1 ? WeaponLmg : WeaponEm;
    if (s.WeaponMask == 0) s.WeaponMask = 0x03;
    s.WeaponMask |= (1 << slot);
    s.Mags[slot] = Weapons[slot].Mag;
    s.Spares[slot] = Weapons[slot].Spare;
    if (!s.InTank && s.Throw <= 0)
    {
        s.Mags[s.Weapon] = s.Ammo;
        s.Spares[s.Weapon] = s.Reserve;
        s.Weapon = slot;
        s.Ammo = s.Mags[slot];
        s.Reserve = s.Spares[slot];
        s.Reload = s.Zoom = s.Queued = s.Flash = 0;
        s.Switch = SwitchTime;
        s.FireTimer = Max(s.FireTimer, SwitchTime * 0.8f);
    }
    s.UnlockedWeapon = slot;
    s.WeaponPopup = 4.2f;
    Emit(b.Sounds, Ding, 0.55f);
}

void BreachSuperBlastDoor(Bench& b)
{
    FpsState& s = *b.Fps;
    if (s.BlastDoorOpen) return;
    s.BlastDoorOpen = true;
    for (int k = -1; k <= 1; ++k)
        Explosion(b, V(k * 5.2f, 13.5f, 113.0f), 2.8f);
    Emit(b.Sounds, Boom, 0.95f);
    s.Shake = Max(s.Shake, 0.85f);
    s.BlastFlash = Max(s.BlastFlash, 0.45f);
}

int ReleaseGroup(Bench& b, int tag, int wave);

void OnIslandBlast(Bench& b, Vec p, float radius, float scale, int32_t killer)
{
    FpsState& s = *b.Fps;
    if (!s.Terrain) return;
    for (int k = 0; k < 2; ++k)
    {
        if (s.DestructMask & (1u << k)) continue;
        Vec tp = GasTankPos[k];
        float tg = Ground(b, tp.X, tp.Z);
        if (DistanceXZ(p, tp) < radius + 2.1f && Abs(p.Y - (tg + 0.95f)) < radius + 1.5f)
        {
            s.DestructMask |= (1u << k);
            Say(LGasExplosion);
            Blast(b, V(tp.X, tg + 1.0f, tp.Z), 1, 9.5f, 1.9f, killer, false, true);
            AddAcid(s, V(tp.X, tg + 0.03f, tp.Z), 3.6f, 9.5f, 3);
        }
    }
    for (int k = 0; k < Ch23TargetCount; ++k)
    {
        const Ch23Target& t = Ch23Targets[k];
        if (s.DestructMask & (1u << t.Bit)) continue;
        if (t.Kind == 2 && (!s.Bosses[BossDrowned].Active || s.Bosses[BossDrowned].Dead)) continue;
        if (t.Kind == 6 && (!s.Bosses[BossVulcan].Active || s.Bosses[BossVulcan].Dead)) continue;
        if (DistanceXZ(p, t.Pos) < radius + t.Radius && Abs(p.Y - (t.Pos.Y + (t.Kind == 2 ? 0.0f : 1.4f))) < radius + 2.8f)
        {
            s.DestructMask |= (1u << t.Bit);
            if (t.Kind == 5)
            {
                Emit(b.Sounds, Ding, 0.55f);
                for (int q = 0; q < 8; ++q)
                    Spawn(b, ParticleSpark, Add(t.Pos, V(0, 1.2f, 0)), V(b.Rng.Range(-3, 3), b.Rng.Range(1, 4), b.Rng.Range(-3, 3)), 0.25f, 0.95f, 1.0f, 0.05f, 0.4f);
            }
            else if (t.Kind == 2)
            {
                FpsState::BossState& dr = s.Bosses[BossDrowned];
                Say(LDrownedCoilShock, false);
                Explosion(b, t.Pos, 2.2f);
                Emit(b.Sounds, Boom, 0.85f);
                s.Shake = Max(s.Shake, 0.65f);
                dr.Recovery = Max(dr.Recovery, 3.5f);
                dr.Windup = 0;
                dr.Hp = Max(180.0f, dr.Hp - dr.MaxHp * 0.22f);
            }
            else if (t.Kind == 6)
            {
                FpsState::BossState& vu = s.Bosses[BossVulcan];
                Say(LVulcanCryoShock, false);
                Explosion(b, Add(t.Pos, V(0, 1.2f, 0)), 2.0f);
                Emit(b.Sounds, Boom, 0.80f);
                s.Shake = Max(s.Shake, 0.55f);
                vu.Weak[0] = vu.Weak[1] = 0;
                vu.Recovery = Max(vu.Recovery, 3.8f);
                vu.Windup = 0;
                vu.Hp = Max(220.0f, vu.Hp - vu.MaxHp * 0.18f);
            }
            else
            {
                float blastScale = t.Kind == 4 ? 2.4f : t.Kind == 3 ? 2.0f : 1.7f;
                Blast(b, Add(t.Pos, V(0, 1.4f, 0)), 1, t.Kind == 4 ? 10.0f : 7.5f, blastScale, killer, false, true);
                if (t.Kind == 4 || t.Kind == 3) AddAcid(s, Add(t.Pos, V(0, 0.05f, 0)), 3.2f, 8.5f, 3);
                if (t.Kind == 0 && ((s.DestructMask & ((1u << 4) | (1u << 5))) == ((1u << 4) | (1u << 5))))
                    ReleaseGroup(b, 71, 1);
            }
        }
    }
    if (!s.BlastDoorOpen && scale >= 1.7f && Abs(p.Z - 113.5f) < radius + 2.4f && Abs(p.X) < 12.0f && p.Y > 7.5f && p.Y < 23.0f)
        BreachSuperBlastDoor(b);
}

void OnTankCannonHit(Bench& b, Vec muzzle, Vec dir, Vec hit)
{
    (void)muzzle; (void)dir;
    if (!b.Fps->BlastDoorOpen && Abs(hit.Z - 113.5f) < 4.8f && Abs(hit.X) < 12.8f && hit.Y > 8.0f && hit.Y < 22.8f)
        BreachSuperBlastDoor(b);
}

float ZombieHp(int32_t kind, bool manual)
{
    const float hp[] = { 0, 90, 76, 320, 68, 104, 250, 56, 132, 112, 155, 215 };
    static_assert(sizeof(hp) / sizeof(hp[0]) == Quaker + 1, "mutation health");
    float base = kind > 0 && kind <= Quaker ? hp[kind] : 65;
    return base * (manual ? 1.15f : 1.0f);
}

float ZombieSpeed(int kind, int index)
{
    const float speed[] = { 0, 5.25f, 6.65f, 4.9f, 5.5f, 5.05f, 4.85f, 7.1f, 5.6f, 6.35f, 5.1f, 4.95f };
    static_assert(sizeof(speed) / sizeof(speed[0]) == Quaker + 1, "mutation speed");
    return speed[kind > 0 && kind <= Quaker ? kind : 1] + (index % 4) * 0.14f;
}

void InitUnit(Bench& b, Actor& a, Vec p, int32_t kind, int32_t look, int32_t tag, int32_t hold)
{
    const bool manual = (b.Config.Flags & FlagInteractive) != 0;
    a = {};
    a.Team = kind > 0 ? 2 : 0;
    a.Kind = kind;
    a.Look = look;
    a.Tag = tag;
    a.Post = hold;
    a.P = p;
    a.PostA = p;
    a.Target = p;
    a.Facing = Normalize(V(b.Rng.Range(-1, 1), 0, -1));
    a.Stride = kind == 2 ? 2.6f : kind > 0 ? 1.9f : 2.25f;
    float soldierHp = look == LookHelix ? 175.0f : look == LookShield ? 150.0f : look == LookMortar ? 120.0f : look == LookSniper ? 115.0f : 100.0f;
    a.Hp = kind > 0 ? ZombieHp(kind, manual) : soldierHp * (manual ? 1.15f : 1.0f);
    a.Ammo = 30;
    a.Enemy = -1;
    a.Cooldown = manual ? b.Rng.Range(0.2f, 0.8f) : b.Rng.Range(0.3f, 1.2f);
    a.GrenadeTimer = manual ? b.Rng.Range(14, 28) : b.Rng.Range(20, 40);
    a.SlideTimer = 10;
    a.Think = b.Rng.Range(0, 0.3f);
    a.Phase = b.Rng.Range(0, 6.28f);
    a.ChargeTimer = -b.Rng.Range(2, 6);
    a.SkillTime = 1.5f + a.Phase * 0.4f;
}

int DefenseTag(int chapter) { return chapter == 2 ? 99 : 100; }

void PrepareOutpost(Bench& b)
{
    FpsState& s = *b.Fps;
    Vec center = OutpostCenter();
    for (int i = s.SquadCount; i < s.Actors; ++i)
    {
        Actor& a = s.Bots[i];
        if (a.Team != 2) continue;
        if (a.Tag == 21 || a.Tag == 22 || a.Tag == 27)
        {
            if (DistanceXZ(a.P, center) > 45) continue;
            a.Post = 1;
        }
        else if (a.Tag != DefenseTag(2)) continue;

        auto clear = [&](Vec p) {
            if (p.Y < 0.55f || ActorBlocked(s, p, 0.6f)) return false;
            for (int j = s.SquadCount; j < s.Actors; ++j)
                if (j != i && DistanceXZ(p, s.Bots[j].P) < 1.4f) return false;
            return true;
        };
        if (clear(a.P)) continue;
        for (int n = 0; n < 80; ++n)
        {
            float angle = n * (Pi / 8), d = 0.8f * (1 + n / 16);
            Vec p = Add(a.P, V(Cos(angle) * d, 0, Sin(angle) * d));
            p.Y = Ground(b, p.X, p.Z);
            if (!clear(p)) continue;
            a.P = a.PostA = a.Target = p;
            break;
        }
    }
}

void PrepareSetPieces(Bench& b);
void PrepareRoster(Bench& b)
{
    FpsState& s = *b.Fps;
    bool campaign = (b.Config.Flags & FlagInteractive) != 0;
    s.Actors = s.SquadCount;
    for (int i = 0; i < IslandPostCount && s.Actors < MaxActors; i++)
    {
        const IslandGuardPost& post = IslandPosts[i];
        if (!campaign && (post.Chapter != 1 || post.Tag >= 10)) continue;
        Actor& a = s.Bots[s.Actors++];
        InitUnit(b, a, post.P, post.Kind, post.Look, post.Tag, post.Hold);
        a.PostB = post.P2;
        if (post.Tag == 51 && post.P.Z > 232) a.Wave = 1;
        if (post.Kind == 0) a.Facing = V(0, 0, -1);
        if (post.Tag == 11 && post.Look == LookSniper) a.Hp = 320.0f;
        if (post.Tag == 72 && post.Hold && post.Look == LookOfficer) a.Hp = 1250.0f;
        if (post.Tag == 83 && post.Hold && post.Look == LookHelix) a.Hp = 1450.0f;
        if (post.Tag == 64 && post.Hold && post.Look == LookHelix) a.Hp = 480.0f;
    }
    if (!campaign) return;
    PrepareSetPieces(b);
    AddAcid(s, V(-34, 9.05f, 140), 3.5f, 1e9f, 1);
    AddAcid(s, V(34, 9.05f, 162), 3.0f, 1e9f, 1);
    AddAcid(s, V(-12, 9.05f, 126), 2.6f, 1e9f, 1);

    Random rng = { 43173 };
    auto group = [&](Vec center, float inner, float outer, int count, int tag, int wave, int special) {
        for (int n = 0; n < count && s.Actors < MaxActors; ++n)
        {
            for (int trial = 0; trial < 48; ++trial)
            {
                float angle = rng.Range(0, 2 * Pi), d = rng.Range(inner, outer);
                Vec p = Add(center, V(Cos(angle) * d, 0, Sin(angle) * d));
                p.Y = Ground(b, p.X, p.Z);
                if (p.Y < 0.55f || ActorBlocked(s, p, 0.5f)) continue;
                bool clear = true;
                for (int j = s.SquadCount; j < s.Actors; ++j)
                    if (DistanceXZ(s.Bots[j].P, p) < 1.4f) { clear = false; break; }
                if (!clear) continue;
                int kind = special;
                if (kind < 0)
                {
                    int roll = rng.Next() % 100;
                    kind = n % 7 == 0 ? Howler + (n / 7 + wave + tag) % 4 :
                        roll < 55 ? 1 : roll < 78 ? 2 : roll < 85 ? 3 : roll < 90 ? 4 : roll < 95 ? 5 : 6;
                }
                Actor& a = s.Bots[s.Actors++];
                InitUnit(b, a, p, kind, kind ? 20 + static_cast<int>(rng.Next() % 6) : LookRifle, tag, 0);
                a.Wave = wave;
                break;
            }
        }
    };
    for (int wing = 0; wing < LabWingCount; ++wing)
    {
        for (int wave = 1; wave <= LabLegs; ++wave)
        {
            int cell = (wing * 3 + wave * 5) % 9;
            Vec base = Add(WardCenters[wing], V((cell % 3 - 1) * 32.0f, 0, (cell / 3 - 1) * 32.0f));
            group(base, 4.5f, 13.5f, 22, 200 + wing, wave, -1);
        }
    }
    group(V(0, 0, -344), 8, 14, 3, 4, 1, 0);
    group(V(-11, 0, -210), 7, 21, 42, 21, 0, -1);
    group(V(102, 0, -176), 8, 24, 16, 71, 1, -1);
    group(V(-64, 0, -112), 12, 22, 32, 23, 0, -1);
    group(V(-149, 0, -113), 8, 25, 44, 24, 0, -1);
    group(V(-152, 0, -138), 5, 11, 18, 26, 1, -1);
    group(V(-152, 0, -88), 5, 11, 18, 26, 2, -1);
    group(V(-181, 0, -113), 6, 18, 32, 25, 1, -1);
    group(V(-220, 0, -113), 9, 19, 16, 28, 1, -1);
    group(V(0, 0, 150), 10, 28, 42, 41, 0, -1);
    group(V(26, 0, 355), 14, 26, 48, 96, 1, -1);
    group(V(-18, 0, 96), 8, 16, 4, 97, 1, 7);
    group(V(18, 0, 96), 8, 16, 4, 97, 2, 7);
    group(V(-6, 0, -185), 7, 18, 26, 27, 0, -1);
    group(V(0, 0, 37), 8, 21, 28, 35, 1, -1);
    group(V(10, 0, 196), 5, 15, 22, 46, 0, -1);
    group(V(-12, 0, 324), 6, 15, 18, 63, 1, -1);
    for (const StoryStep& st : Steps)
        if (st.Type == SDefend)
            for (int wave = 0; wave * 14 < st.Arg - 6; ++wave)
                group(V(st.X, 0, st.Z), 26, 39, 23 + wave * 4, DefenseTag(st.Chapter), wave + 1, -1);
    PrepareOutpost(b);
}

bool ActorOnStandby(const Bench& b, Actor& a, Vec gap)
{
    bool sentry = a.Team == 2 && a.Post && a.Enemy < 0;
    if ((!a.Wave && !sentry) || a.Dead > 0) return false;
    const FpsState& s = *b.Fps;
    if (a.Tag == 51 && s.Sealed) return true;
    bool reserve = a.Wave && a.Tag == DefenseTag(2);
    if (a.Hit <= 0 && (reserve || (sentry && b.Player.Respawn > 0) || Dot(gap, gap) > 8 * 8 ||
        !ClearSegment(s, s.Eye, Add(a.P, V(0, 1.2f, 0))))) return true;
    a.Wave = 0;
    if (sentry || reserve) a.Think = 0;
    a.AttackTimer = 1.2f;
    return false;
}

int ReleaseGroup(Bench& b, int tag, int wave)
{
    FpsState& s = *b.Fps;
    int count = 0;
    for (int i = s.SquadCount; i < s.Actors; ++i)
    {
        Actor& a = s.Bots[i];
        if (a.Dead > 0 || a.Tag != tag || a.Wave != wave) continue;
        a.Wave = 0;
        a.Think = 0.25f + (i % 7) * 0.12f;
        a.AttackTimer = 1.3f;
        a.LastSeen = a.Target = b.Player.Feet;
        a.Chase = 10;
        if (a.Team == 2) a.RallyTime = 16;
        ++count;
    }
    return count;
}

int32_t CountTag(const FpsState& s, int32_t tag)
{
    int n = 0;
    for (int i = s.SquadCount; i < s.Actors; ++i) if (s.Bots[i].Tag == tag && s.Bots[i].Dead <= 0) n++;
    return n;
}

Vec DefenseCenter(const Bench& b, const StoryStep& st);
float DefenseRadius(const StoryStep& st);
bool DefenseThreat(const Actor& a, const StoryStep& st, Vec center)
{
    return a.Tag == DefenseTag(st.Chapter) && a.Dead <= 0 && !a.Wave &&
        Abs(a.P.Y - center.Y) < 5 && DistanceXZ(a.P, center) < DefenseRadius(st) + 5;
}

int LocalThreats(const Bench& b, const StoryStep& st)
{
    Vec center = DefenseCenter(b, st);
    int total = 0;
    for (int i = b.Fps->SquadCount; i < b.Fps->Actors; ++i)
        if (DefenseThreat(b.Fps->Bots[i], st, center)) ++total;
    return total;
}

int32_t IslandMissionCount(const Bench& b)
{
    const FpsState& s = *b.Fps;
    if (s.Mission >= StepCount) return -1;
    const StoryStep& st = Steps[s.Mission];
    if (st.Type == SKill) return CountTag(s, st.Arg);
    if (st.Type == SDefend && s.StepTimer >= st.Arg) return LocalThreats(b, st);
    if (st.Type == SDefend || st.Type == SExtract) return MaxI(0, static_cast<int>(st.Arg - s.StepTimer + 0.99f));
    if (st.Type == SPumps) return 2 - (s.PumpMask & 1) - ((s.PumpMask >> 1) & 1);
    if (st.Type == SDestroy)
    {
        uint32_t rem = static_cast<uint32_t>(st.Arg) & ~s.DestructMask;
        int c = 0;
        for (int bit = 0; bit < 32; ++bit) if (rem & (1u << bit)) ++c;
        return c;
    }
    if (st.Type == SIsolation) return 3 - s.StepWaves;
    if (st.Type == SResearch) return 3 - s.LabStage;
    return -1;
}

void ZombieThink(Bench& b, Actor& a, int32_t index)
{
    FpsState& s = *b.Fps;
    if (a.Think > 0) return;
    a.Think = 0.35f + (index % 5) * 0.03f;
    if (!b.Player.Playing) { a.Enemy = -1; return; }
    float reach = a.Tag >= 99 || a.RallyTime > 0 ? 100.0f : a.Kind == 1 ? 38.0f : 42.0f;
    if (a.Hit > 0) reach = Max(reach, 60.0f);
    int32_t best = -1;
    float bestD = reach;
    if (b.Player.Respawn <= 0)
    {
        float d = DistanceXZ(a.P, b.Player.Feet);
        if (d < bestD && Abs(b.Player.Feet.Y - a.P.Y) < 4.5f &&
            (!a.Post || ClearSegment(s, ActorChest(a), s.Eye))) { bestD = d; best = s.Actors; }
    }
    for (int k = 0; k < s.NearbyCount; k++)
    {
        int j = s.Nearby[k];
        const Actor& o = s.Bots[j];
        if (o.Team == 2 || o.Dead > 0) continue;
        float d = DistanceXZ(a.P, o.P) + (o.Team == 1 ? 4.0f : 0.0f);
        if (d < bestD && Abs(o.P.Y - a.P.Y) < 4.5f &&
            (!a.Post || ClearSegment(s, ActorChest(a), ActorChest(o)))) { bestD = d; best = j; }
    }
    a.Enemy = best;
}

void ZombieHit(Bench& b, Actor& a, int32_t index, int32_t target, float amount)
{
    FpsState& s = *b.Fps;
    Vec at = target == s.Actors ? b.Player.Feet : s.Bots[target].P;
    if (Abs(at.Y - a.P.Y) > 1.8f || !ClearSegment(s, Add(a.P, V(0, 1, 0)), Add(at, V(0, 1, 0)))) return;
    if (target == s.Actors && b.Player.Shield > 0) return;
    Vec dir = Normalize(V(at.X - a.P.X, 0, at.Z - a.P.Z));
    if (target == s.Actors)
    {
        HurtPlayer(b, amount * 1.3f, index, DistanceXZ(a.P, at));
        s.Shake = Max(s.Shake, 0.35f);
        Emit(b.Sounds, Thud, 0.5f);
    }
    else Damage(b, target, amount, index, false, dir);
}

void UpdateZombie(Bench& b, Actor& a, int32_t index, float dt)
{
    FpsState& s = *b.Fps;
    const bool manual = (b.Config.Flags & FlagInteractive) != 0;
    a.AttackTimer -= dt;
    Vec flat = Normalize(V(a.Facing.X, 0, a.Facing.Z));
    Vec velocity = V(0, 0, 0);
    bool hasTarget = a.Enemy >= 0 && (a.Enemy == s.Actors ? b.Player.Respawn <= 0 : (a.Enemy < s.Actors && s.Bots[a.Enemy].Dead <= 0));
    if (a.Post && !hasTarget)
    {
        a.Enemy = -1;
        a.Speed = a.SpecialTimer = a.Windup = 0;
        a.ChargeTimer = Min(a.ChargeTimer, 0);
        a.Move = {};
        a.Route = {};
        return;
    }
    Vec target = hasTarget ? (a.Enemy == s.Actors ? b.Player.Feet : s.Bots[a.Enemy].P) : a.Target;
    float dist = DistanceXZ(a.P, target);
    Vec to = dist > 0.01f ? Mul(V(target.X - a.P.X, 0, target.Z - a.P.Z), 1.0f / dist) : flat;
    float walk = ZombieSpeed(a.Kind, index) * (manual ? 1.08f : 1.0f);
    a.RallyTime = Max(0, a.RallyTime - dt);
    if (a.RallyTime > 0) walk *= 1.22f;
    if (a.Kind >= Howler)
    {
        a.SkillTime -= dt;
        if ((a.Kind == Howler || a.Kind == Mender || a.Kind == Quaker) && hasTarget && a.SkillTime <= 0
            && a.SpecialTimer <= 0 && dist < (a.Kind == Quaker ? 9.0f : 24.0f))
        {
            a.SkillTime = a.Kind == Mender ? 9 : 7;
            a.Windup = a.Kind == Quaker ? 1.4f : 1.0f;
            EmitAt(b, Groan, 0.33f, a.P, 26);
        }
        if (a.Windup > 0)
        {
            a.Windup -= dt;
            SteerActor(s, a, V(0, 0, 0), dt);
            if (a.Windup > 0) return;
            if (a.Kind == Quaker) AddRing(s, Add(a.P, V(0, 0.12f, 0)), 7.5f, 1.35f);
            else for (int k = 0; k < s.NearbyCount; ++k)
            {
                Actor& ally = s.Bots[s.Nearby[k]];
                if (ally.Team != 2 || ally.Dead > 0 || &ally == &a || Abs(a.P.Y - ally.P.Y) > 2 ||
                    DistanceXZ(a.P, ally.P) > 11 || !ClearSegment(s, ActorChest(a), ActorChest(ally))) continue;
                if (a.Kind == Mender) ally.Hp = Min(ZombieHp(ally.Kind, manual), ally.Hp + 24);
                else ally.RallyTime = 4;
            }
            a.AttackTimer = 0.8f;
            return;
        }
        if (a.Kind == Flanker && hasTarget && dist > 3 && dist < 18)
        {
            if (a.SkillTime <= 0) { a.Strafe = a.Strafe > 0 ? -1 : 1; a.SkillTime = 1.5f; }
            to = Normalize(Mad(to, V(to.Z, 0, -to.X), (a.Strafe ? a.Strafe : (index & 1 ? 1.0f : -1.0f)) * 0.85f));
        }
    }
    float reachAttack = a.Kind == 3 || a.Kind == 6 || a.Kind == Quaker ? 2.05f : 1.35f;
    if (a.Enemy == s.Actors) reachAttack = Max(reachAttack, 1.85f);
    if (a.Kind == 3)
    {
        if (a.ChargeTimer > 0)
        {
            a.ChargeTimer -= dt;
            velocity = Mul(a.ChargeDir, 10.5f);
            a.Facing = a.ChargeDir;
            if (hasTarget && dist < 1.9f)
            {
                ZombieHit(b, a, index, a.Enemy, 34);
                a.ChargeTimer = manual ? -3.4f : -4.0f;
                a.AttackTimer = 1.4f;
            }
            Vec next = Mad(a.P, velocity, dt * 2);
            if (ActorBlocked(s, next, 0.6f)) { a.ChargeTimer = -4; a.AttackTimer = 1.8f; s.Shake = Max(s.Shake, DistanceXZ(a.P, b.Player.Feet) < 15 ? 0.3f : 0.0f); }
        }
        else
        {
            a.ChargeTimer = Min(0.0f, a.ChargeTimer + dt);
            if (hasTarget && a.ChargeTimer >= 0 && dist > 5 && dist < 17 && a.AttackTimer <= 0)
            {
                if (a.SpecialTimer <= 0) a.SpecialTimer = manual ? 0.68f : 0.8f;
            }
        }
        if (a.SpecialTimer > 0 && a.ChargeTimer <= 0)
        {
            a.SpecialTimer -= dt;
            a.Facing = Normalize(LerpVec(flat, to, 1 - ExpNeg(dt * 8)));
            velocity = V(0, 0, 0);
            if (a.SpecialTimer <= 0) { a.ChargeTimer = 1.3f; a.ChargeDir = to; }
            SteerActor(s, a, velocity, dt);
            a.P.Y = GroundUnder(s, V(a.P.X, a.P.Y + 0.4f, a.P.Z), 0.25f);
            return;
        }
        if (a.ChargeTimer > 0)
        {
            SteerActor(s, a, velocity, dt);
            a.P.Y = GroundUnder(s, V(a.P.X, a.P.Y + 0.4f, a.P.Z), 0.25f);
            if (b.Rng.Unit() < dt * 12) Spawn(b, ParticleSmoke, Add(a.P, V(0, 0.2f, 0)), V(b.Rng.Range(-0.5f, 0.5f), 0.6f, b.Rng.Range(-0.5f, 0.5f)), 0.35f, 0.3f, 0.25f, 0.5f, 1.0f);
            return;
        }
    }
    if (a.Kind == 5 && hasTarget)
    {
        if (a.SpecialTimer > 0)
        {
            a.SpecialTimer -= dt;
            a.Facing = Normalize(LerpVec(flat, to, 1 - ExpNeg(dt * 6)));
            if (a.SpecialTimer <= 0)
            {
                for (int k = 0; k < 32; k++)
                    if (!AcidShots[k].Active)
                    {
                        Vec from = Add(a.P, V(0, 1.6f, 0));
                        Vec land = V(target.X + b.Rng.Range(-1.2f, 1.2f), target.Y, target.Z + b.Rng.Range(-1.2f, 1.2f));
                        float t = 0.6f + dist * 0.035f;
                        AcidShots[k] = { from, V((land.X - from.X) / t, (land.Y - from.Y + 4.9f * t * t) / t, (land.Z - from.Z) / t), 3, 1 };
                        break;
                    }
                a.AttackTimer = manual ? b.Rng.Range(2.8f, 4.2f) : b.Rng.Range(3.5f, 5.0f);
            }
            SteerActor(s, a, V(0, 0, 0), dt);
            a.P.Y = GroundUnder(s, V(a.P.X, a.P.Y + 0.4f, a.P.Z), 0.25f);
            return;
        }
        if (dist < 22 && dist > 5 && a.AttackTimer <= 0) a.SpecialTimer = manual ? 0.6f : 0.7f;
        if (dist < 6 && a.AttackTimer <= 0) walk = -walk;
    }
    if (a.Kind == 4 && hasTarget && dist < 2.0f)
    {
        a.Hp = 0;
        Kill(b, index, index, false, to);
        return;
    }
    if (hasTarget)
    {
        a.Facing = Normalize(LerpVec(flat, to, 1 - ExpNeg(dt * (a.Kind == 2 ? 8.0f : 4.0f))));
        if (a.SpecialTimer > 0)
        {
            a.SpecialTimer -= dt;
            if (a.SpecialTimer <= 0 && dist < reachAttack + 0.5f)
                ZombieHit(b, a, index, a.Enemy, a.Kind == 6 ? 22.0f : a.Kind == 2 || a.Kind == 7 ? 11.0f : 16.0f);
            velocity = Mul(to, 0.4f);
        }
        else if (dist < reachAttack && a.AttackTimer <= 0)
        {
            a.SpecialTimer = (a.Kind == 2 ? 0.3f : 0.5f) * (manual ? 0.85f : 1.0f);
            a.AttackTimer = (a.Kind == 2 ? 0.75f : 1.15f) * (manual ? 0.88f : 1.0f);
        }
        else if (dist > reachAttack * 0.8f)
        {
            Vec run = to;
            if (s.Navigation && dist > 3.5f)
            {
                Vec goal = a.Route.Goal;
                if (DistanceXZ(goal, target) > (dist > 13 ? 4.0f : 1.6f)) goal = target;
                Vec corner = Approach(s, a.Route, a.P, goal, dt, NavFoot);
                Vec path = V(corner.X - a.P.X, 0, corner.Z - a.P.Z);
                if (Dot(path, path) > 0.25f) run = Normalize(path);
            }
            velocity = Mul(run, walk * (1 + 0.06f * Sin(a.Phase * 0.5f + index)));
            a.Facing = Normalize(LerpVec(a.Facing, run, Min(1.0f, dt * 9)));
        }
        if (a.Hit > 0.1f) velocity = Mul(velocity, 0.2f);
    }
    else
    {
        if (DistanceXZ(a.P, a.Target) < 1.0f || a.AttackTimer < -12)
        {
            a.Target = V(a.PostA.X + b.Rng.Range(-6, 6), a.PostA.Y, a.PostA.Z + b.Rng.Range(-6, 6));
            a.AttackTimer = 0;
        }
        float d = DistanceXZ(a.P, a.Target);
        Vec w = d > 0.01f ? Mul(V(a.Target.X - a.P.X, 0, a.Target.Z - a.P.Z), 1.0f / d) : flat;
        a.Facing = Normalize(LerpVec(flat, w, 1 - ExpNeg(dt * 2)));
        velocity = Mul(w, walk * 0.82f);
    }
    if (!SteerActor(s, a, velocity, dt) && !hasTarget) a.Target = a.P;
    a.P.Y = GroundUnder(s, V(a.P.X, a.P.Y + 0.4f, a.P.Z), 0.25f);
}

void ZombieClothes(int32_t look, int32_t index, float* shirt, float* pants)
{
    const float shirts[6][3] = { { 0.3f, 0.33f, 0.36f }, { 0.75f, 0.36f, 0.1f }, { 0.78f, 0.78f, 0.74f }, { 0.58f, 0.5f, 0.36f }, { 0.2f, 0.42f, 0.58f }, { 0.6f, 0.62f, 0.66f } };
    const float pantsC[6][3] = { { 0.15f, 0.15f, 0.17f }, { 0.72f, 0.34f, 0.1f }, { 0.35f, 0.35f, 0.38f }, { 0.55f, 0.48f, 0.35f }, { 0.3f, 0.27f, 0.22f }, { 0.08f, 0.08f, 0.09f } };
    int k = (look >= 20 && look <= 25) ? look - 20 : index % 6;
    float dirt = 0.55f + (index % 5) * 0.05f;
    for (int c = 0; c < 3; c++) { shirt[c] = shirts[k][c] * dirt; pants[c] = pantsC[k][c] * dirt; }
    if (k == 4 && index % 2) { shirt[0] = 0.6f * dirt; shirt[1] = 0.25f * dirt; shirt[2] = 0.28f * dirt; }
}

struct ZombiePalette { float Skin[3], Bruise[3], Flesh[3], Blood[3], Bone[3], Pus[3], Vein[3]; };

ZombiePalette ZombieColors(int32_t index)
{
    float k = 0.66f + (index % 7) * 0.03f;
    int tone = index % 3;
    float sr = tone == 0 ? 0.46f : tone == 1 ? 0.42f : 0.44f;
    float sg = tone == 0 ? 0.44f : tone == 1 ? 0.42f : 0.42f;
    float sb = tone == 0 ? 0.37f : tone == 1 ? 0.41f : 0.36f;
    return { { sr * k, sg * k, sb * k }, { 0.26f * k, 0.2f * k, 0.24f * k }, { 0.42f, 0.07f, 0.06f }, { 0.14f, 0.01f, 0.01f },
             { 0.8f, 0.76f, 0.62f }, { 0.74f, 0.72f, 0.3f }, { 0.22f, 0.1f, 0.22f } };
}

DrawItem* Wet(Bench& b, const Matrix& m, const float* c, int32_t mesh, float gloss)
{
    DrawItem* d = Dynamic(b, m, c[0], c[1], c[2], mesh);
    SetItem(d, 0, 1, gloss);
    return d;
}

void ZombieArm(Bench& b, Vec shoulder, Vec hand, Vec bendDir, const float* shirt, const ZombiePalette& z, bool bony, bool detail, float clawSpread)
{
    const float upper = 0.32f, fore = 0.31f;
    Vec reach = Sub(hand, shoulder);
    float distance = Length(reach);
    if (distance > upper + fore - 0.01f) { hand = Mad(shoulder, reach, (upper + fore - 0.01f) / distance); distance = upper + fore - 0.01f; }
    float along = (upper * upper - fore * fore + distance * distance) / (2 * Max(distance, 0.01f));
    float out = Sqrt(Max(0.0f, upper * upper - along * along));
    Vec axis = distance > 1e-4f ? Mul(reach, 1.0f / distance) : V(0, -1, 0);
    Vec bend = Normalize(Sub(bendDir, Mul(axis, Dot(bendDir, axis))));
    Vec elbow = Add(Mad(shoulder, axis, along), Mul(bend, out));
    Vec side = Normalize(Cross(axis, bend));
    Surface(Dynamic(b, Place(shoulder, V(0.17f, 0.17f, 0.17f)), shirt[0], shirt[1], shirt[2], MeshSphere), MaterialFabric, 3);
    Surface(Dynamic(b, Segment(shoulder, Mad(shoulder, Sub(elbow, shoulder), 0.45f), 0.15f, 0.14f, side), shirt[0], shirt[1], shirt[2], MeshCylinder), MaterialFabric, 3);
    if (detail)
        for (int k = 0; k < 3; k++)
        {
            Vec root = Add(Mad(shoulder, Sub(elbow, shoulder), 0.42f), Mul(side, (k - 1) * 0.05f));
            Surface(Dynamic(b, Segment(root, Add(Mad(root, Sub(elbow, shoulder), 0.18f + k * 0.05f), Mul(side, (k - 1) * 0.02f)), 0.035f, 0.01f, side), shirt[0] * 0.8f, shirt[1] * 0.8f, shirt[2] * 0.8f, MeshTaper), MaterialFabric, 3);
        }
    Dynamic(b, Segment(Mad(shoulder, Sub(elbow, shoulder), 0.4f), elbow, 0.095f, 0.09f, side), z.Skin[0], z.Skin[1], z.Skin[2], MeshCapsule);
    Dynamic(b, Place(elbow, V(0.1f, 0.1f, 0.1f)), z.Bruise[0], z.Bruise[1], z.Bruise[2], MeshSphere);
    Vec foreDir = Normalize(Sub(hand, elbow));
    if (bony)
    {
        for (int s2 = -1; s2 <= 1; s2 += 2) Dynamic(b, Segment(Add(elbow, Mul(side, s2 * 0.022f)), Add(hand, Mul(side, s2 * 0.018f)), 0.026f, 0.026f, side), z.Bone[0], z.Bone[1], z.Bone[2], MeshCylinder);
        if (detail) for (int k = 0; k < 2; k++) Wet(b, Segment(Mad(elbow, foreDir, 0.05f), Add(Mad(elbow, foreDir, 0.14f + k * 0.06f), V(0, -0.06f - k * 0.03f, 0)), 0.018f, 0.012f, side), z.Flesh, MeshTaper, 1.6f);
        Wet(b, Segment(elbow, Mad(elbow, foreDir, 0.07f), 0.075f, 0.07f, side), z.Flesh, MeshCapsule, 1.4f);
    }
    else
    {
        Dynamic(b, Segment(elbow, hand, 0.082f, 0.07f, side), z.Skin[0] * 0.95f, z.Skin[1] * 0.95f, z.Skin[2] * 0.95f, MeshCapsule);
        if (detail) for (int k = 0; k < 2; k++)
            Dynamic(b, Segment(Add(Mad(elbow, foreDir, 0.05f + k * 0.08f), Mul(bend, 0.036f)), Add(Mad(elbow, foreDir, 0.16f + k * 0.08f), Add(Mul(bend, 0.034f), Mul(side, (k ? 0.02f : -0.02f)))), 0.012f, 0.012f, side), z.Vein[0], z.Vein[1], z.Vein[2], MeshCylinder);
    }
    Dynamic(b, Orient(side, foreDir, Cross(side, foreDir), hand, V(0.08f, 0.09f, 0.045f)), z.Skin[0] * 0.9f, z.Skin[1] * 0.88f, z.Skin[2] * 0.85f, MeshSphere);
    if (!detail) return;
    for (int k = 0; k < 4; k++)
    {
        Vec root = Add(Mad(hand, foreDir, 0.04f), Mul(side, (k - 1.5f) * (0.022f + clawSpread * 0.01f)));
        Vec knuckle = Add(Mad(root, foreDir, 0.05f), Mul(side, (k - 1.5f) * clawSpread * 0.015f));
        Vec tip = Add(Mad(knuckle, foreDir, 0.045f), Mul(bend, -0.03f));
        Dynamic(b, Segment(root, knuckle, 0.016f, 0.016f, side), z.Skin[0] * 0.88f, z.Skin[1] * 0.85f, z.Skin[2] * 0.82f, MeshCapsule);
        Dynamic(b, Segment(knuckle, tip, 0.011f, 0.011f, side), 0.12f, 0.1f, 0.08f, MeshTaper);
    }
}

void DrawCanine(Bench& b, Vec root, Vec facing, float k, float gait, float speed, float crouch, float jaw, bool boss, bool detail, int32_t index);

void DrawZombie(Bench& b, const Actor& a, int32_t index)
{
    if (a.Kind == 7)
    {
        float lunge = a.SpecialTimer > 0 ? 1.0f : 0.0f;
        DrawCanine(b, a.P, a.Facing, 0.42f, a.Phase, Length(V(a.Move.X, 0, a.Move.Z)), a.Dead > 0 ? 1.0f : 0.0f, 0.3f + lunge * 0.6f, false, DistanceXZ(a.P, b.Eye) < 28, index);
        return;
    }
    ActorPose pose = PoseOf(a);
    Vec up = pose.Up, f = pose.Forward, r = pose.Right;
    bool detail = DistanceXZ(a.P, b.Eye) < 32;
    float shirt[3], pants[3];
    ZombieClothes(a.Look, index, shirt, pants);
    ZombiePalette z = ZombieColors(index);
    uint32_t h = static_cast<uint32_t>(index) * 2654435761u;
    auto bit = [&](int k) { return ((h >> k) & 1u) != 0; };
    float t = b.Time + index * 0.37f;
    if (a.Kind >= Howler && a.Dead <= 0)
    {
        const Vec tint[] = { V(1, 0.4f, 0.06f), V(0.15f, 0.65f, 1), V(0.14f, 0.96f, 0.43f), V(0.83f, 0.2f, 0.85f) };
        Vec c = tint[a.Kind - Howler];
        float pulse = a.Windup > 0 ? 0.55f + 0.18f * Sin(t * 12) : 0.26f;
        Vec shoulder = Mad(pose.Root, up, 1.4f);
        auto node = [&](Vec p, Vec size) { SetItem(Dynamic(b, Orient(r, up, f, p, size), c.X, c.Y, c.Z, MeshSphere), 0, 0, pulse); };
        if (a.Kind == Howler) node(Mad(shoulder, f, 0.37f), V(0.33f, 0.36f + 0.12f * pulse, 0.29f));
        for (int side = -1; side <= 1; side += 2)
        {
            Vec p = Mad(shoulder, r, side * 0.29f);
            if (a.Kind == Quaker) node(p, V(0.41f, 0.48f, 0.52f));
            if (a.Kind == Mender) for (int j = 0; j < 3; ++j)
                node(Mad(Mad(p, up, -0.24f + j * 0.23f), f, -0.08f), V(0.22f, 0.23f, 0.28f));
            if (a.Kind == Flanker) SetItem(Dynamic(b, Segment(p, Mad(Mad(p, r, side * 0.35f), up, 0.43f),
                0.14f, 0.12f, f), c.X, c.Y, c.Z, MeshTaper), 0, 0, pulse);
        }
    }
    float bulk = a.Kind == Quaker ? 1.32f : a.Kind == 3 ? 1.25f : a.Kind == 6 ? 1.15f : a.Kind == 2 ? 0.86f : 0.95f;
    float forwardShare = 1, sideShare = 0;
    if (pose.Moving > 0.05f)
    {
        Vec move = Normalize(V(a.Move.X, 0, a.Move.Z));
        Vec flat = Normalize(V(a.Facing.X, 0, a.Facing.Z));
        forwardShare = Dot(move, flat);
        sideShare = Dot(move, V(flat.Z, 0, -flat.X));
    }
    float limp = Sin(a.Phase * 0.5f + index) * 0.08f * pose.Moving;
    float twitch = Max(0.0f, Sin(t * 1.7f) * Sin(t * 5.3f + index) - 0.85f) * 0.6f;
    Vec hip = Add(Mad(pose.Root, up, pose.HipHeight - 0.04f), Mul(r, limp));
    for (int side = -1; side <= 1; side += 2) DrawLeg(b, a, pose, hip, side, forwardShare, sideShare, pants[0], pants[1], pants[2], MaterialFabric, detail);
    float lean = a.Kind == 2 ? 0.75f : a.Kind == 3 ? 0.55f : a.Kind == 4 ? 0.15f : a.Kind == 5 ? 0.3f : 0.45f;
    if (a.Dead > 0) lean = 0.1f;
    if (a.Kind == 3 && a.SpecialTimer > 0) lean = 0.9f;
    Vec spineUp = Normalize(Mad(Mad(up, f, lean), r, limp * 1.5f + twitch * 0.3f));
    Vec rs = Normalize(Add(r, Mul(up, limp)));
    Vec cf = Normalize(Cross(rs, spineUp));
    Surface(Dynamic(b, Orient(rs, spineUp, cf, Mad(hip, spineUp, 0.08f), V(0.38f * bulk, 0.25f, 0.26f * bulk)), pants[0], pants[1], pants[2], MeshCylinder), MaterialFabric, 3);
    Dynamic(b, Orient(rs, spineUp, cf, Mad(hip, spineUp, 0.36f), V(0.34f * bulk, 0.42f, 0.23f * bulk)), z.Skin[0] * 0.9f, z.Skin[1] * 0.9f, z.Skin[2] * 0.9f, MeshCylinder);
    Surface(Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.46f), Mul(cf, -0.02f)), V(0.4f * bulk, 0.42f, 0.25f * bulk)), shirt[0], shirt[1], shirt[2], MeshCylinder), MaterialFabric, 3);
    Dynamic(b, Orient(rs, spineUp, cf, Mad(hip, spineUp, 0.63f), V(0.46f * bulk, 0.16f, 0.27f * bulk)), shirt[0], shirt[1], shirt[2], MeshSphere);
    if (a.Look == 20) Surface(Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.3f), Mul(cf, 0.14f)), V(0.38f, 0.6f, 0.04f)), 0.55f, 0.45f, 0.1f, MeshRounded), MaterialFabric, 3);
    if (a.Look == 22) Surface(Dynamic(b, Orient(rs, spineUp, cf, Mad(hip, spineUp, 0.05f), V(0.44f, 0.5f, 0.28f)), shirt[0], shirt[1], shirt[2], MeshCylinder), MaterialFabric, 3);
    Vec chest = Add(Mad(hip, spineUp, 0.45f), Mul(cf, 0.12f * bulk));
    if (detail)
    {
        if (bit(1) || a.Kind == 5)
        {
            Wet(b, Orient(rs, spineUp, cf, Add(chest, Mul(cf, 0.015f)), V(0.22f, 0.26f, 0.05f)), z.Flesh, MeshRock, 1.5f);
            for (int k = 0; k < 4; k++)
            {
                float y = 0.36f + k * 0.065f, w = 0.1f - k * 0.008f;
                Vec mid = Add(Mad(hip, spineUp, y), Mul(cf, 0.15f * bulk));
                Dynamic(b, Segment(Add(mid, Mul(rs, -w)), Add(Add(mid, Mul(rs, w)), Mul(spineUp, -0.02f)), 0.018f, 0.018f, cf), z.Bone[0], z.Bone[1], z.Bone[2], MeshCylinder);
            }
            Dynamic(b, Segment(Add(Mad(hip, spineUp, 0.34f), Mul(cf, 0.155f * bulk)), Add(Mad(hip, spineUp, 0.6f), Mul(cf, 0.15f * bulk)), 0.026f, 0.02f, rs), z.Bone[0] * 0.95f, z.Bone[1] * 0.95f, z.Bone[2] * 0.95f, MeshCylinder);
        }
        if (bit(2) && a.Kind != 4)
        {
            Vec hole = Add(Mad(hip, spineUp, 0.2f), Add(Mul(cf, 0.14f * bulk), Mul(rs, 0.05f)));
            Dynamic(b, Orient(rs, spineUp, cf, hole, V(0.16f, 0.13f, 0.04f)), 0.08f, 0.01f, 0.01f, MeshRock);
            Vec prev = hole;
            float sw = Sin(a.Phase + index) * 0.06f;
            for (int k = 0; k < 4; k++)
            {
                Vec next = Add(Add(prev, Mul(spineUp, -0.09f)), Add(Mul(cf, 0.03f - k * 0.01f), Mul(rs, (k % 2 ? 0.05f : -0.04f) + sw * k * 0.3f)));
                Wet(b, Segment(prev, next, 0.045f, 0.045f, rs), z.Flesh, MeshCapsule, 1.7f);
                prev = next;
            }
        }
        for (int k = 0; k < 4; k++)
        {
            float u = ((index * 7 + k * 13) % 10) / 10.0f - 0.5f, v = ((index * 3 + k * 5) % 10) / 10.0f;
            Vec spot = Add(Add(Mad(hip, spineUp, 0.2f + v * 0.45f), Mul(cf, 0.13f * bulk)), Mul(rs, u * 0.3f));
            Dynamic(b, Orient(rs, spineUp, cf, spot, V(0.09f, 0.07f, 0.02f)), z.Blood[0], z.Blood[1], z.Blood[2], MeshRock);
            Wet(b, Segment(spot, Mad(spot, spineUp, -0.12f - v * 0.1f), 0.03f, 0.008f, rs), z.Blood, MeshTaper, 1.4f);
        }
        if (bit(3) || a.Kind == 2)
            for (int k = 0; k < 6; k++)
                Dynamic(b, Place(Add(Mad(hip, spineUp, 0.22f + k * 0.075f), Mul(cf, -0.13f * bulk - 0.015f)), V(0.055f, 0.04f, 0.05f)), z.Bone[0] * 0.9f, z.Bone[1] * 0.88f, z.Bone[2] * 0.85f, MeshSphere);
        if (bit(4) || a.Kind >= 3)
        {
            int n = 3 + static_cast<int>((h >> 8) % 3);
            float side = bit(5) ? 1.0f : -1.0f;
            for (int k = 0; k < n; k++)
            {
                float pulse = 0.5f + 0.5f * Sin(t * 3.1f + k * 1.7f);
                float size = 0.07f + ((h >> (10 + k)) % 4) * 0.018f + pulse * 0.01f;
                Vec at = Add(Add(Mad(hip, spineUp, 0.6f + (k % 3) * 0.05f), Mul(rs, side * (0.17f + (k % 2) * 0.06f) * bulk)), Mul(cf, -0.04f + (k / 2) * 0.04f));
                DrawItem* sac = Wet(b, Place(at, V(size, size * 0.9f, size)), z.Pus, MeshSphere, 1.8f);
                SetItem(sac, 0, 0, 0.12f + pulse * 0.12f);
                Dynamic(b, Place(Add(at, Mul(Normalize(Sub(at, Mad(hip, spineUp, 0.55f))), -size * 0.35f)), V(size * 1.1f, size * 0.7f, size * 1.1f)), z.Bruise[0], z.Bruise[1], z.Bruise[2], MeshSphere);
            }
        }
        if ((h >> 6) % 5 == 0 || a.Kind == 5)
            for (int k = 0; k < 2; k++)
            {
                Vec root = Add(Mad(hip, spineUp, 0.55f), Add(Mul(cf, -0.14f * bulk), Mul(rs, (k ? 0.1f : -0.1f))));
                Vec mid = Add(root, Add(Add(Mul(cf, -0.25f), Mul(spineUp, 0.18f)), Mul(rs, (k ? 0.15f : -0.15f) + Sin(t * 2 + k) * 0.08f)));
                Vec tip = Add(mid, Add(Add(Mul(cf, -0.2f + Sin(t * 2.6f + k) * 0.08f), Mul(spineUp, -0.1f + Sin(t * 1.8f + k) * 0.1f)), Mul(rs, (k ? 0.1f : -0.1f))));
                Wet(b, Segment(root, mid, 0.06f, 0.06f, rs), z.Flesh, MeshTaper, 1.6f);
                Wet(b, Segment(mid, tip, 0.04f, 0.04f, rs), z.Bruise, MeshTaper, 1.6f);
            }
    }
    if (a.Kind == 4)
    {
        float pulse = 0.5f + 0.5f * Sin(b.Time * 6 + index);
        Vec belly = Add(Mad(hip, spineUp, 0.3f), Mul(cf, 0.18f));
        const float gut[3] = { 0.42f, 0.48f, 0.22f };
        DrawItem* d = Wet(b, Orient(rs, spineUp, cf, belly, V(0.64f + pulse * 0.05f, 0.62f, 0.58f)), gut, MeshSphere, 2.0f);
        SetItem(d, 0, 0, 0.06f + pulse * 0.1f);
        if (detail)
            for (int k = 0; k < 7; k++)
            {
                float ang = k * 0.9f;
                Vec a0 = Add(belly, Add(Mul(rs, Cos(ang) * 0.12f), Add(Mul(spineUp, Sin(ang) * 0.12f), Mul(cf, 0.28f))));
                Vec a1 = Add(belly, Add(Mul(rs, Cos(ang) * 0.26f), Add(Mul(spineUp, Sin(ang) * 0.24f), Mul(cf, 0.18f))));
                DrawItem* v = Dynamic(b, Segment(a0, a1, 0.026f, 0.026f, cf), 0.5f, 0.9f, 0.2f, MeshCylinder);
                SetItem(v, 0, 0, 0.35f + pulse * 0.45f);
            }
    }
    if (a.Kind == 6)
    {
        Vec plate = Add(Mad(hip, spineUp, 0.42f), Mul(cf, 0.2f));
        Surface(Dynamic(b, Orient(rs, spineUp, cf, plate, V(0.52f, 0.55f, 0.06f)), 0.35f, 0.3f, 0.26f, MeshRounded), MaterialRust, 2);
        for (int s2 = -1; s2 <= 1; s2 += 2) Surface(Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.66f), Mul(rs, s2 * 0.3f)), V(0.24f, 0.08f, 0.3f)), 0.33f, 0.28f, 0.24f, MeshRounded), MaterialRust, 2);
        if (detail)
        {
            for (int k = 0; k < 6; k++) Dynamic(b, Place(Add(plate, Add(Mul(rs, (k % 3 - 1) * 0.2f), Add(Mul(spineUp, (k / 3 ? 0.22f : -0.22f)), Mul(cf, 0.035f)))), V(0.035f, 0.035f, 0.035f)), 0.5f, 0.48f, 0.45f, MeshSphere);
            for (int s2 = -1; s2 <= 1; s2 += 2) Wet(b, Orient(rs, spineUp, cf, Add(plate, Add(Mul(rs, s2 * 0.28f), Mul(cf, -0.01f))), V(0.07f, 0.5f, 0.1f)), z.Flesh, MeshRock, 1.5f);
        }
    }
    Vec neck = Mad(hip, spineUp, 0.7f);
    float tilt = ((index % 5) - 2) * 0.12f + twitch * 0.8f;
    float spit = a.Kind == 5 && a.SpecialTimer > 0 ? Clamp(1 - a.SpecialTimer / 0.7f, 0, 1) : 0;
    float bite = a.SpecialTimer > 0 && a.Kind != 5 && a.Kind != 3 ? 1.0f : 0.0f;
    Vec lookF = Normalize(V(f.X, 0, f.Z));
    Vec headF = Normalize(Add(Add(lookF, Mul(up, -0.12f + spit * 0.9f)), Mul(rs, tilt)));
    Vec hu = Normalize(Cross(headF, rs));
    Vec hr = Normalize(Cross(hu, headF));
    Dynamic(b, Segment(neck, Mad(neck, spineUp, 0.13f), 0.1f, 0.1f, rs), z.Skin[0] * 0.85f, z.Skin[1] * 0.85f, z.Skin[2] * 0.85f, MeshCylinder);
    if (detail) for (int k = 0; k < 2; k++) Dynamic(b, Segment(Add(Mad(neck, spineUp, 0.02f), Mul(rs, (k ? 0.04f : -0.05f))), Add(Mad(neck, spineUp, 0.13f), Mul(rs, (k ? 0.02f : -0.03f))), 0.016f, 0.016f, cf), z.Vein[0], z.Vein[1], z.Vein[2], MeshCylinder);
    Vec head = Add(Mad(neck, spineUp, 0.22f), Mul(headF, 0.04f));
    Surface(Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.03f), Mul(headF, -0.015f)), V(0.17f, 0.21f, 0.21f)), z.Skin[0], z.Skin[1], z.Skin[2], MeshSphere), MaterialConcrete, 3.5f);
    Surface(Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.055f), Mul(headF, 0.035f)), V(0.135f, 0.13f, 0.17f)), z.Skin[0] * 0.94f, z.Skin[1] * 0.93f, z.Skin[2] * 0.92f, MeshSphere), MaterialConcrete, 3.5f);
    if (!bit(7) && !bit(14)) Surface(Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.06f), Mul(headF, -0.04f)), V(0.185f, 0.17f, 0.22f)), 0.07f, 0.06f, 0.05f, MeshSphere), MaterialFabric, 6);
    if (detail)
    {
        if (bit(7)) Dynamic(b, Orient(hr, hu, headF, Add(Add(Mad(head, hu, 0.1f), Mul(hr, 0.035f)), Mul(headF, -0.01f)), V(0.11f, 0.07f, 0.12f)), z.Bone[0] * 0.9f, z.Bone[1] * 0.86f, z.Bone[2] * 0.72f, MeshSphere);
        if (bit(8))
            for (int k = 0; k < 7; k++)
            {
                float u = (k - 3) * 0.028f;
                Vec root = Add(Mad(head, hu, 0.12f - Abs(u) * 0.4f), Add(Mul(hr, u), Mul(headF, -0.04f - (k % 2) * 0.03f)));
                Vec tip = Add(Add(root, Mul(hu, -0.13f - (k % 3) * 0.04f)), Add(Mul(headF, -0.06f), Mul(hr, u * 0.25f)));
                Dynamic(b, Segment(root, tip, 0.016f, 0.006f, headF), 0.06f, 0.05f, 0.045f, MeshTaper);
            }
        Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.05f), Mul(headF, 0.095f)), V(0.16f, 0.04f, 0.06f)), z.Skin[0] * 0.85f, z.Skin[1] * 0.84f, z.Skin[2] * 0.82f, MeshSphere);
        for (int s2 = -1; s2 <= 1; s2 += 2)
        {
            Dynamic(b, Orient(hr, hu, headF, Add(Add(Mad(head, hu, -0.015f), Mul(headF, 0.085f)), Mul(hr, s2 * 0.065f)), V(0.04f, 0.03f, 0.04f)), z.Skin[0] * 0.98f, z.Skin[1] * 0.96f, z.Skin[2] * 0.94f, MeshSphere);
            Dynamic(b, Orient(hr, hu, headF, Add(Add(Mad(head, hu, -0.055f), Mul(headF, 0.072f)), Mul(hr, s2 * 0.062f)), V(0.03f, 0.045f, 0.02f)), z.Skin[0] * 0.72f, z.Skin[1] * 0.7f, z.Skin[2] * 0.7f, MeshSphere);
            Vec socket = Add(Add(Mad(head, hu, 0.018f), Mul(headF, 0.088f)), Mul(hr, s2 * 0.042f));
            Dynamic(b, Orient(hr, hu, headF, socket, V(0.042f, 0.026f, 0.025f)), 0.06f, 0.04f, 0.04f, MeshSphere);
            if (!(bit(9) && s2 > 0))
            {
                DrawItem* eye = Dynamic(b, Orient(hr, hu, headF, Add(Mad(socket, headF, 0.006f), Mul(hu, -0.003f)), V(0.016f, 0.012f, 0.012f)), 0.5f, 0.5f, 0.44f, MeshSphere);
                SetItem(eye, 0, 1, 1.7f);
                Dynamic(b, Orient(hr, hu, headF, Add(Mad(socket, headF, 0.008f), Mul(hu, 0.008f)), V(0.04f, 0.014f, 0.022f)), z.Skin[0] * 0.85f, z.Skin[1] * 0.83f, z.Skin[2] * 0.82f, MeshSphere);
            }
            Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.0f), Mul(hr, s2 * 0.09f)), V(0.02f, 0.05f, 0.035f)), z.Skin[0] * 0.9f, z.Skin[1] * 0.88f, z.Skin[2] * 0.86f, MeshSphere);
        }
        Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.01f), Mul(headF, 0.105f)), V(0.026f, 0.05f, 0.03f)), z.Skin[0] * 0.9f, z.Skin[1] * 0.88f, z.Skin[2] * 0.86f, MeshSphere);
        for (int s2 = -1; s2 <= 1; s2 += 2) Dynamic(b, Orient(hr, hu, headF, Add(Add(Mad(head, hu, -0.035f), Mul(headF, 0.112f)), Mul(hr, s2 * 0.012f)), V(0.012f, 0.012f, 0.01f)), 0.03f, 0.01f, 0.01f, MeshSphere);
        for (int s2 = -1; s2 <= 1; s2 += 2) Dynamic(b, Segment(Add(Mad(neck, spineUp, 0.02f), Add(Mul(rs, s2 * 0.035f), Mul(cf, 0.05f))), Add(Mad(neck, spineUp, 0.15f), Add(Mul(rs, s2 * 0.05f), Mul(cf, 0.03f))), 0.022f, 0.018f, cf), z.Skin[0] * 0.92f, z.Skin[1] * 0.9f, z.Skin[2] * 0.88f, MeshCylinder);
    }
    float jawOpen = 0.35f + 0.2f * Sin(t * 2.3f) + bite * 0.5f + spit * 0.6f + (bit(10) ? 0.25f : 0.0f);
    Vec jawPivot = Add(Mad(head, hu, -0.07f), Mul(headF, 0.02f));
    Vec jawDir = Normalize(Add(Mul(headF, Cos(jawOpen)), Mul(hu, -Sin(jawOpen))));
    if (a.Kind == 5)
        for (int s2 = -1; s2 <= 1; s2 += 2)
        {
            Vec jd = Normalize(Add(jawDir, Mul(hr, s2 * (0.25f + spit * 0.5f))));
            Dynamic(b, Segment(Add(jawPivot, Mul(hr, s2 * 0.05f)), Add(Mad(jawPivot, jd, 0.12f), Mul(hr, s2 * 0.05f)), 0.05f, 0.03f, hu), z.Skin[0] * 0.9f, z.Skin[1] * 0.9f, z.Skin[2] * 0.9f, MeshTaper);
        }
    else
    {
        Dynamic(b, Orient(hr, Normalize(Cross(jawDir, hr)), jawDir, Mad(jawPivot, jawDir, 0.055f), V(0.11f, 0.045f, 0.12f)), z.Skin[0] * 0.92f, z.Skin[1] * 0.9f, z.Skin[2] * 0.88f, MeshSphere);
    }
    if (detail)
    {
        Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.07f), Mul(headF, 0.085f)), V(0.085f, 0.04f + jawOpen * 0.05f, 0.04f)), 0.07f, 0.01f, 0.01f, MeshSphere);
        Wet(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.07f), Mul(headF, 0.095f)), V(0.1f, 0.06f + jawOpen * 0.04f, 0.02f)), z.Blood, MeshRock, 1.5f);
        for (int k = 0; k < 6; k++)
        {
            if ((h >> (k + 12)) & 1u) continue;
            float x = (k - 2.5f) * 0.014f, len = 0.014f + ((h >> (k + 18)) % 3) * 0.006f;
            float tooth[3] = { 0.62f - k * 0.02f, 0.55f - k * 0.02f, 0.36f };
            Dynamic(b, Orient(hr, hu, headF, Add(Add(Mad(head, hu, -0.052f - len * 0.4f), Mul(headF, 0.104f)), Mul(hr, x)), V(0.01f, len, 0.008f)), tooth[0], tooth[1], tooth[2], MeshRounded);
            if (k % 2) Dynamic(b, Orient(hr, hu, headF, Add(Mad(jawPivot, jawDir, 0.105f), Add(Mul(hr, x), Mul(hu, 0.01f))), V(0.01f, len * 0.8f, 0.008f)), tooth[0] * 0.9f, tooth[1] * 0.9f, tooth[2] * 0.9f, MeshRounded);
        }
        Vec mouth = Add(Mad(head, hu, -0.09f), Mul(headF, 0.1f));
        Wet(b, Segment(mouth, Add(mouth, Add(Mul(spineUp, -0.16f), Mul(cf, 0.02f))), 0.03f, 0.012f, hr), z.Blood, MeshTaper, 1.8f);
    }
    if (a.Kind == 5)
    {
        for (int k = 0; k < 5; k++)
        {
            float ang = k * 1.26f;
            float pulse = 0.5f + 0.5f * Sin(t * 4 + k);
            DrawItem* sac = Wet(b, Place(Add(Mad(neck, spineUp, 0.05f), Add(Mul(rs, Cos(ang) * 0.13f), Mul(cf, Sin(ang) * 0.11f))), V(0.13f + pulse * 0.02f, 0.12f, 0.13f)), z.Pus, MeshSphere, 1.9f);
            SetItem(sac, 0, 0, 0.3f + spit * 0.5f + pulse * 0.1f);
        }
    }
    if (a.Kind == 6) Surface(Dynamic(b, Orient(hr, hu, headF, Mad(head, hu, 0.1f), V(0.27f, 0.11f, 0.29f)), 0.32f, 0.28f, 0.24f, MeshRounded), MaterialRust, 2);
    Vec shoulderR = Mad(Mad(hip, spineUp, 0.62f), rs, 0.24f * bulk), shoulderL = Mad(Mad(hip, spineUp, 0.62f), rs, -0.24f * bulk);
    float swing = Sin(a.Phase) * 0.1f;
    Vec reachR = Add(Add(Mad(shoulderR, cf, 0.52f), Mul(spineUp, -0.05f + swing)), Mul(rs, -0.05f));
    Vec reachL = Add(Add(Mad(shoulderL, cf, 0.5f), Mul(spineUp, -0.1f - swing)), Mul(rs, 0.05f));
    if (bit(11) && a.Kind == 1) reachL = Add(Mad(shoulderL, spineUp, -0.55f), Mul(cf, 0.08f));
    if (a.Dead > 0) { reachR = Mad(shoulderR, spineUp, -0.5f); reachL = Mad(shoulderL, spineUp, -0.5f); }
    if (a.SpecialTimer > 0 && a.Kind != 5 && a.Kind != 3)
    {
        float total = a.Kind == 2 ? 0.3f : 0.5f;
        float k = Clamp(1 - a.SpecialTimer / total, 0, 1);
        Vec raised = Add(Mad(shoulderR, spineUp, 0.45f), Mul(cf, 0.15f)), slash = Add(Mad(shoulderR, cf, 0.6f), Mul(spineUp, -0.35f));
        reachR = k < 0.6f ? LerpVec(reachR, raised, k / 0.6f) : LerpVec(raised, slash, (k - 0.6f) / 0.4f);
        Vec raisedL = Add(Mad(shoulderL, spineUp, 0.4f), Mul(cf, 0.15f)), slashL = Add(Mad(shoulderL, cf, 0.6f), Mul(spineUp, -0.3f));
        reachL = k < 0.6f ? LerpVec(reachL, raisedL, k / 0.6f) : LerpVec(raisedL, slashL, (k - 0.6f) / 0.4f);
    }
    float claw = a.Kind == 2 ? 1.0f : 0.5f + 0.5f * Sin(t * 1.3f);
    if (a.Kind == 3)
    {
        Vec end = Add(Mad(shoulderR, cf, 0.6f), Mul(spineUp, -0.55f));
        if (a.ChargeTimer > 0) end = Add(Mad(shoulderR, cf, 1.0f), Mul(spineUp, -0.1f));
        Dynamic(b, Segment(shoulderR, end, 0.34f, 0.34f, cf), z.Skin[0] * 0.9f, z.Skin[1] * 0.85f, z.Skin[2] * 0.8f, MeshCapsule);
        Wet(b, Place(Mad(shoulderR, spineUp, 0.05f), V(0.36f, 0.3f, 0.34f)), z.Flesh, MeshRock, 1.5f);
        Surface(Dynamic(b, Place(end, V(0.52f, 0.46f, 0.52f)), z.Bone[0], z.Bone[1], z.Bone[2], MeshRock), MaterialConcrete, 2);
        if (detail)
        {
            Vec dirH = Normalize(Sub(end, shoulderR));
            for (int k = 0; k < 4; k++)
            {
                Vec base = Mad(shoulderR, dirH, 0.3f + k * 0.12f);
                Vec spikeDir = Normalize(Add(Mul(rs, (k % 2 ? 1.0f : 0.3f)), Mul(spineUp, 0.6f)));
                Dynamic(b, Segment(base, Mad(base, spikeDir, 0.2f + (k % 2) * 0.08f), 0.06f, 0.06f, cf), z.Bone[0], z.Bone[1], z.Bone[2], MeshTaper);
            }
            for (int k = 0; k < 3; k++) Dynamic(b, Segment(end, Mad(end, Normalize(Add(Mul(cf, 1), Mul(rs, (k - 1) * 0.6f))), 0.3f), 0.07f, 0.07f, rs), z.Bone[0] * 0.9f, z.Bone[1] * 0.9f, z.Bone[2] * 0.85f, MeshTaper);
        }
        Dynamic(b, Place(Add(Mad(hip, spineUp, 0.72f), Mul(rs, 0.18f)), V(0.45f, 0.35f, 0.4f)), z.Skin[0] * 0.85f, z.Skin[1] * 0.8f, z.Skin[2] * 0.75f, MeshRock);
    }
    else ZombieArm(b, shoulderR, reachR, Normalize(Add(Mul(spineUp, -0.6f), Mul(rs, 0.6f))), shirt, z, bit(12), detail, claw);
    ZombieArm(b, shoulderL, reachL, Normalize(Add(Mul(spineUp, -0.6f), Mul(rs, -0.6f))), shirt, z, bit(13) && !bit(12), detail, claw);
}

void IslandActorVoice(Bench& b, Actor& a, int32_t i)
{
    if (i < 3 || a.Dead > 0) return;
    float dt = b.Dt;
    float d = DistanceXZ(a.P, b.Player.Feet);
    a.StepDist += a.Speed * dt;
    float stride = a.Team == 2 ? 1.85f : 1.5f;
    if (a.StepDist > stride)
    {
        a.StepDist = 0;
        if (d < 30) EmitAt(b, Foot, a.Team == 2 ? 0.055f : 0.06f, a.P, 30);
    }
    a.VoiceTimer -= dt;
    bool seen = a.Enemy >= 0;
    if (a.Team == 0)
    {
        a.SpecialTimer -= dt;
        if (a.Look == LookOfficer && seen && !a.SeenWas)
        {
            FpsState& s = *b.Fps;
            Vec at = a.Enemy == s.Actors ? b.Player.Feet : (a.Enemy < s.Actors ? s.Bots[a.Enemy].P : a.P);
            for (int j = s.SquadCount; j < s.Actors; ++j)
            {
                Actor& o = s.Bots[j];
                if (o.Team != 0 || o.Dead > 0 || o.Enemy >= 0 || DistanceXZ(o.P, a.P) > 25) continue;
                o.Post = 0; o.Chase = 12; o.LastSeen = at; o.Think = 0;
            }
        }
        if (seen && !a.SeenWas && d < 80) { EmitAt(b, Shout, 0.42f, a.P, 80); a.VoiceTimer = 4.0f + (i % 4); }
        else if (seen && a.VoiceTimer <= 0 && d < 60) { EmitAt(b, Shout, 0.3f, a.P, 60); a.VoiceTimer = 6.0f + (i % 5) * 1.5f; }
        a.SeenWas = seen || a.Chase > 0;
    }
    else if (a.Team == 2)
    {
        bool shrill = a.Kind == 2 || a.Kind == 5;
        if (seen && !a.SeenWas && d < 45) { EmitAt(b, shrill ? Screech : Groan, 0.42f, a.P, 45); a.VoiceTimer = 3.0f + (i % 4); }
        else if (a.VoiceTimer <= 0 && d < 35) { EmitAt(b, shrill && seen ? Screech : Groan, seen ? 0.3f : 0.15f, a.P, 35); a.VoiceTimer = (seen ? 3.5f : 7.0f) + (i % 5) * 1.2f; }
        a.SeenWas = seen;
    }
}

void OnIslandKill(Bench& b, Actor& a, int32_t killer)
{
    (void)killer;
    if (a.Team == 2 && a.Kind == 4 && a.SpecialTimer > -0.5f)
    {
        a.SpecialTimer = -1;
        Vec at = Add(a.P, V(0, 0.9f, 0));
        Blast(b, at, 2, 5.5f, 1.4f, -2);
        AddAcid(*b.Fps, V(a.P.X, a.P.Y + 0.02f, a.P.Z), 2.4f, 7, 0);
    }
}

const float BossMaxHp[BossCount] = { 3800, 5200, 7700, 9200, 3600, 3400 };
const int32_t BossName[BossCount] = { NVulcan, NBrood, NMatriarch, NZero, NHound, NDrowned };

typedef FpsState::BossState BossState;

void PrepareBoss(Bench& b, int32_t type, Vec at)
{
    BossState& o = b.Fps->Bosses[type];
    o = {};
    o.Type = type;
    o.SkillDelay = 2.8f;
    o.MaxHp = o.Hp = BossMaxHp[type];
    o.P = V(at.X, Ground(b, at.X, at.Z), at.Z);
    o.Facing = V(0, 0, -1);
    if (type == BossVulcan) { o.Weak[0] = o.Weak[1] = 220; o.T[0] = 2; o.T[6] = 4; o.T[7] = 4; o.Aux[2] = V(4, 0, 0); }
    if (type == BossBrood) { o.T[1] = 4; o.T[3] = 2; for (int k = 0; k < 4; k++) o.Weak[k] = 260; o.P.Y = 9.1f; }
    if (type == BossMatriarch) { for (int k = 0; k < 3; k++) o.Weak[k] = 380; o.P.Y = LabFloor; o.T[7] = 3.2f; }
    if (type == BossZero) { o.T[0] = 2; o.T[2] = 4; for (int k = 0; k < 4; k++) o.Weak[k] = 420; o.P.Y = VaultFloor; }
    if (type == BossHound) { o.P = V(0.0f, 9.0f, 92.0f); o.Facing = V(0, 0, -1); o.Aux[3] = V(0, 0, 0); o.T[1] = 1.2f; o.T[6] = 2.8f; }
    if (type == BossDrowned) { o.P = DrownedArenaCenter; o.Facing = V(1, 0, 0); for (int k = 0; k < 3; k++) o.Weak[k] = 220; o.T[1] = 2.2f; o.T[3] = 2.8f; }
}

bool BossAlive(const FpsState& s, int32_t type) { return s.Bosses[type].Active && !s.Bosses[type].Dead; }

bool TankLockedIn(const Bench& b)
{
    const FpsState& s = *b.Fps;
    return s.Mission < StepCount && Steps[s.Mission].Text == OTankBoss && BossAlive(s, BossHound);
}

int32_t BossSpheres(const BossState& o, Vec* c, float* r, int32_t* part)
{
    int n = 0;
    Vec f = o.Facing, rt = V(f.Z, 0, -f.X);
    auto add = [&](Vec p, float rad, int32_t id) { if (n < 16) { c[n] = p; r[n] = rad; part[n] = id; n++; } };
    switch (o.Type)
    {
    case BossVulcan:
        add(Add(o.P, V(0, 1.9f, 0)), 1.05f, 10);
        add(Add(o.P, V(0, 0.8f, 0)), 0.8f, 10);
        add(Add(Mad(o.P, f, 0.15f), V(0, 3.05f, 0)), 0.38f, 11);
        add(Add(Mad(o.P, f, -0.75f), V(0, 2.2f, 0)), 0.5f, 12);
        for (int k = 0; k < 2; k++) if (o.Weak[k] > 0 && o.Phase >= 1) add(o.Aux[k], 0.9f, 20 + k);
        break;
    case BossBrood:
        add(Add(o.P, V(0, 3.0f, 0)), 3.2f, 10);
        add(Add(Mad(o.P, f, 2.2f), V(0, 4.0f, 0)), 1.0f, 11);
        for (int k = 0; k < 4; k++) if (o.Weak[k] > 0) add(o.Aux[k], 0.75f, k);
        break;
    case BossMatriarch:
        add(Add(o.P, V(0, 2.2f, 0)), 1.5f, 10);
        add(Add(o.P, V(0, 4.8f, 0)), 1.8f, 10);
        add(Add(Mad(o.P, f, 0.8f), V(0, 7.6f, 0)), 0.9f, 11);
        for (int k = 0; k < 3; k++) if (o.Weak[k] > 0) add(o.Aux[k], 0.6f, k);
        break;
    case BossHound:
        add(Add(o.P, V(0, 1.85f, 0)), 1.65f, 10);
        add(Add(Mad(o.P, f, 1.85f), V(0, 2.1f, 0)), 1.35f, 10);
        add(Add(Mad(o.P, f, 3.45f), V(0, 2.4f - (static_cast<int>(o.Aux[3].X) == 1 ? 0.7f : 0.0f), 0)), 0.92f, 11);
        add(Add(Mad(o.P, f, -0.35f), V(0, 3.05f, 0)), 0.82f, 12);
        break;
    case BossZero:
        if (o.Phase == 0)
        {
            add(Add(o.P, V(0, 3.5f, 0)), 2.6f, 10);
            for (int k = 0; k < 4; k++) if (o.Weak[k] > 0) add(o.Aux[k], 0.7f, k);
        }
        else
        {
            add(Add(o.P, V(0, 3.0f, 0)), 2.0f, 10);
            add(Add(Mad(o.P, f, 0.9f), V(0, 3.4f, 0)), 0.65f, 12);
            add(Add(o.P, V(0, 5.6f, 0)), 0.9f, 11);
        }
        break;
    case BossDrowned:
        add(Add(o.P, V(0, 1.65f, 0)), 1.45f, 10);
        add(Add(o.P, V(0, 3.25f, 0)), 1.55f, 10);
        add(Add(Mad(o.P, f, 0.75f), V(0, 4.35f, 0)), 0.78f, 11);
        add(Add(Mad(o.P, f, 0.95f), V(0, 2.85f, 0)), 0.68f, 12);
        for (int k = 0; k < 3; k++) if (o.Weak[k] > 0) add(o.Aux[k], 0.68f, k);
        break;
    }
    (void)rt;
    return n;
}

bool SquadBossAim(const FpsState& s, int index, Vec eye, Vec& target)
{
    if (index < 0 || index >= BossCount || !BossAlive(s, index)) return false;
    const BossState& o = s.Bosses[index];
    if (DistanceXZ(eye, o.P) > 62 || Abs(eye.Y - o.P.Y) > 8) return false;
    Vec centers[16]; float radii[16]; int32_t parts[16];
    int n = BossSpheres(o, centers, radii, parts);
    float best = 1e6f;
    for (int j = 0; j < n; ++j)
    {
        Vec d = Sub(centers[j], eye);
        float score = Length(d) - (parts[j] < 4 || parts[j] >= 20 ? 15.0f : 0.0f);
        if (score >= best || Abs(d.Y) > DistanceXZ(eye, centers[j]) * 0.72f + 0.5f ||
            !ClearSegment(s, eye, centers[j])) continue;
        target = centers[j];
        best = score;
    }
    return best < 1e6f;
}

bool BossRay(Bench& b, Vec o2, Vec d, float limit, float& t, int32_t& boss, int32_t& part)
{
    const FpsState& s = *b.Fps;
    bool found = false;
    t = limit;
    for (int i = 0; i < BossCount; i++)
    {
        const BossState& o = s.Bosses[i];
        if (!o.Active || o.Dead) continue;
        Vec c[16]; float r[16]; int32_t id[16];
        int n = BossSpheres(o, c, r, id);
        for (int k = 0; k < n; k++)
        {
            float h;
            if (RaySphere(o2, d, c[k], r[k], h) && h > 0.3f && h < t)
            {
                t = h; boss = i; part = id[k]; found = true;
            }
        }
    }
    return found;
}

void s2Flesh(Bench& b, const BossState& o)
{
    for (int k = 0; k < 2; k++) Blood(b, Add(o.P, V(k ? 1.0f : -1.0f, 2.4f, 0)), V(k ? 1.0f : -1.0f, 0.5f, 0), 20);
    Emit(b.Sounds, Groan, 0.9f);
}

void BossPhase(Bench& b, BossState& o, int32_t phase)
{
    if (o.Phase >= phase) return;
    o.Phase = phase;
    if (o.Type == BossVulcan && phase == 1) { Say(LBeaconDrones); o.Weak[0] = o.Weak[1] = 220; s2Flesh(b, o); }
    if (o.Type == BossVulcan && phase == 2) Say(LEgretCharge);
    if (o.Type == BossBrood && phase == 1) { Say(LBeaconRegrow); o.Weak[0] = o.Weak[1] = 260; }
    if (o.Type == BossMatriarch && phase == 2) Say(LBeaconQuake);
    if (o.Type == BossZero && phase == 1) { Say(LLinEvolve); Say(LAnvilHeart); Explosion(b, Add(o.P, V(0, 3, 0)), 2.0f); }
    if (o.Type == BossZero && phase == 2) { Say(LEgretCollapse); o.T[6] = 0; }
    if (o.Type == BossHound)
    {
        Emit(b.Sounds, Screech, 1.0f);
        b.Fps->Shake = Max(b.Fps->Shake, 0.35f);
        ReleaseGroup(b, 97, phase);
    }
    if (o.Type == BossDrowned && phase == 1)
    {
        Emit(b.Sounds, Groan, 1.0f);
        b.Fps->Shake = Max(b.Fps->Shake, 0.42f);
        ReleaseGroup(b, 28, 1);
    }
}

void BossDamage(Bench& b, int32_t index, int32_t part, float amount, Vec dir, Vec hit)
{
    FpsState& s = *b.Fps;
    BossState& o = s.Bosses[index];
    if (!o.Active || o.Dead) return;
    float mult = 1;
    bool weak = part >= 0 && part < 4;
    bool armorSpark = false;
    switch (o.Type)
    {
    case BossVulcan:
        if (part >= 20) { o.Weak[part - 20] -= amount; Blood(b, hit, dir, 8); if (o.Weak[part - 20] <= 0) { Blood(b, o.Aux[part - 20], V(0, 1, 0), 30); AddAcid(*b.Fps, V(o.Aux[part - 20].X, o.Aux[part - 20].Y - 1.15f, o.Aux[part - 20].Z), 2.2f, 6, 0); } return; }
        mult = part == 12 ? 1.8f : part == 11 ? 0.45f : 0.1f;
        if (o.Phase >= 1 && (o.Weak[0] > 0 || o.Weak[1] > 0)) mult *= 0.25f;
        if (o.T[2] > 0 && part == 12) mult *= 1.5f;
        armorSpark = part == 10;
        break;
    case BossBrood:
        if (weak) { o.Weak[part] -= amount; Blood(b, hit, dir, 10); if (o.Weak[part] <= 0) { Explosion(b, o.Aux[part], 0.7f); AddAcid(s, V(o.Aux[part].X, o.P.Y + 0.02f, o.Aux[part].Z), 2.0f, 6, 0); } return; }
        {
            bool any = false;
            for (int k = 0; k < 4; k++) any = any || o.Weak[k] > 0;
            mult = any ? 0.0f : part == 11 ? 1.6f : 1.0f;
        }
        break;
    case BossMatriarch:
        if (o.T[7] > 0) return;
        if (weak) { o.Weak[part] -= amount; Blood(b, hit, dir, 10); if (o.Weak[part] <= 0) Explosion(b, o.Aux[part], 0.7f); return; }
        {
            bool any = o.Weak[0] > 0 || o.Weak[1] > 0 || o.Weak[2] > 0;
            mult = any ? 0.15f : part == 11 ? (o.T[5] > 0 ? 4.0f : 2.0f) : 1.0f;
        }
        break;
    case BossHound:
    {
        int state = static_cast<int>(o.Aux[3].X);
        mult = (part == 12 ? 2.2f : part == 11 ? 1.85f : 0.85f) * (state == 3 ? 1.45f : 1.0f);
        armorSpark = part == 10;
        break;
    }
    case BossZero:
        if (o.Phase == 0)
        {
            if (weak) { o.Weak[part] -= amount; armorSpark = true; if (o.Weak[part] <= 0) Explosion(b, o.Aux[part], 1.0f); }
            else armorSpark = true;
            if (armorSpark)
                for (int k = 0; k < 4; k++) { Particle* sp = Spawn(b, ParticleSpark, hit, Mul(Normalize(Add(Mul(dir, -1), V(b.Rng.Range(-1, 1), b.Rng.Range(0, 1), b.Rng.Range(-1, 1)))), 5), 1, 0.8f, 0.4f, 0.02f, 0.2f); sp->Gravity = 9; }
            return;
        }
        mult = part == 12 ? 3.0f : part == 11 ? 1.2f : 0.4f;
        if (part == 12) { o.T[4] = 2.5f; o.T[5] += amount; }
        break;
    case BossDrowned:
        if (weak && part < 3 && o.Weak[part] > 0)
        {
            o.Weak[part] -= amount;
            armorSpark = true;
            if (o.Weak[part] <= 0)
            {
                Explosion(b, o.Aux[part], 1.1f);
                o.Hp = Max(1.0f, o.Hp - 180.0f);
            }
            else
            {
                for (int k = 0; k < 4; k++) { Particle* sp = Spawn(b, ParticleSpark, hit, Mul(Normalize(Add(Mul(dir, -1), V(b.Rng.Range(-1, 1), b.Rng.Range(0, 1), b.Rng.Range(-1, 1)))), 5), 0.3f, 0.9f, 1.0f, 0.025f, 0.22f); sp->Gravity = 8; }
                return;
            }
        }
        {
            bool any = o.Weak[0] > 0 || o.Weak[1] > 0 || o.Weak[2] > 0;
            mult = any ? (part == 11 ? 0.65f : 0.35f) : (part == 12 ? 2.4f : part == 11 ? 1.7f : 1.0f);
            armorSpark = any && part == 10;
        }
        break;
    }
    if (armorSpark)
    {
        for (int k = 0; k < 5; k++)
        {
            Particle* sp = Spawn(b, ParticleSpark, hit, Mul(Normalize(Add(Mul(dir, -1), V(b.Rng.Range(-1, 1), b.Rng.Range(0, 1), b.Rng.Range(-1, 1)))), b.Rng.Range(3, 7)), 1.0f, 0.75f, 0.35f, 0.02f, 0.25f);
            sp->Gravity = 9; sp->Stretch = 0.02f;
        }
        Emit(b.Sounds, Ping, 0.25f);
    }
    else Blood(b, hit, dir, 8);
    o.Hp -= amount * mult * (o.Recovery > 0 ? 1.25f : 1.0f);
    float k = o.Hp / o.MaxHp;
    if (o.Type == BossVulcan) { if (k < 0.75f) BossPhase(b, o, 1); if (k < 0.5f) BossPhase(b, o, 2); if (k < 0.25f) BossPhase(b, o, 3); }
    if (o.Type == BossBrood && k < 0.5f) BossPhase(b, o, 1);
    if (o.Type == BossMatriarch) { if (k < 0.5f) BossPhase(b, o, 2); if (k < 0.2f) BossPhase(b, o, 3); }
    if (o.Type == BossZero && k < 0.25f) BossPhase(b, o, 2);
    if (o.Type == BossHound) { if (k < 0.66f) BossPhase(b, o, 1); if (k < 0.33f) BossPhase(b, o, 2); }
    if (o.Type == BossDrowned) { if (k < 0.66f) BossPhase(b, o, 1); if (k < 0.33f) BossPhase(b, o, 2); }
    if (o.Hp <= 0)
    {
        o.Hp = 0;
        o.Dead = 1;
        o.T[0] = 0;
        for (int e = 0; e < 4; e++) Explosion(b, Add(o.P, V(b.Rng.Range(-2, 2), b.Rng.Range(1, 5), b.Rng.Range(-2, 2))), 1.6f);
        Emit(b.Sounds, Boom, 0.8f);
        s.Shake = Max(s.Shake, 0.6f);
    }
}

void BossFire(Bench& b, Vec muzzle, float spread, float damage)
{
    FpsState& s = *b.Fps;
    Vec target = Sub(s.Eye, V(0, 0.4f, 0));
    Vec dir = Normalize(Add(Sub(target, muzzle), V(b.Rng.Range(-spread, spread), b.Rng.Range(-spread, spread), b.Rng.Range(-spread, spread))));
    FpsShoot(b, muzzle, dir, BossShooter, damage, damage, 140);
}

void TurnToward(BossState& o, Vec target, float rate, float dt)
{
    Vec want = Normalize(V(target.X - o.P.X, 0, target.Z - o.P.Z));
    float angle = Atan2Approx(o.Facing.X * want.Z - o.Facing.Z * want.X, Dot(o.Facing, want));
    o.Facing = Normalize(RotateY(o.Facing, Clamp(angle, -rate * dt, rate * dt)));
}

bool WalkBoss(Bench& b, BossState& o, Vec direction, float distance, float radius, float x0, float x1, float z0, float z1)
{
    if (o.DetourSign == 0) o.DetourSign = 1.0f;
    for (int j = 0; j < 9; ++j)
    {
        float angle = ((j + 1) / 2) * (j % 2 ? o.DetourSign : -o.DetourSign) * 0.76f;
        Vec step = RotateY(direction, angle);
        Vec p = Mad(o.P, step, distance);
        if (p.X < x0 || p.X > x1 || p.Z < z0 || p.Z > z1 || ActorBlocked(*b.Fps, p, radius)) continue;
        if (j > 0)
        {
            if (o.DetourTime <= 0 && j % 2 == 0) o.DetourSign = -o.DetourSign;
            o.DetourTime = 0.65f;
            o.Facing = Normalize(LerpVec(o.Facing, step, Min(1, 5 * b.Dt)));
        }
        o.P = p;
        return true;
    }
    return false;
}

void UpdateVulcan(Bench& b, BossState& o, float dt)
{
    FpsState& s = *b.Fps;
    Vec player = b.Player.Feet;
    float dist = DistanceXZ(o.P, player);
    bool enraged = o.Phase >= 3;
    auto inArena = [](Vec p) { return Abs(p.X) < 32 && p.Z > 5 && p.Z < 50; };
    bool contact = Abs(player.Y - o.P.Y) < 3 &&
        ClearSegment(s, Add(o.P, V(0, 1.4f, 0)), Add(player, V(0, 1, 0)));
    if (o.T[2] > 0) { o.T[2] -= dt; }
    else if (o.T[3] > 0)
    {
        o.T[3] -= dt;
        Vec next = Mad(o.P, o.Aux[3], 13 * dt);
        if (inArena(next) && !ActorBlocked(s, next, 0.78f)) o.P = next; else o.T[3] = 0;
        if (contact && dist < 2.4f && o.T[4] <= 0) { HurtPlayer(b, 45, -2, dist); o.T[4] = 1; s.Shake = Max(s.Shake, 0.7f); }
        if (o.T[3] <= 0) { o.T[2] = 2.6f; Emit(b.Sounds, Thud, 0.7f); s.Shake = Max(s.Shake, DistanceXZ(o.P, player) < 20 ? 0.4f : 0.0f); }
        if (b.Rng.Unit() < dt * 20) Spawn(b, ParticleSmoke, o.P, V(b.Rng.Range(-1, 1), 1, b.Rng.Range(-1, 1)), 0.4f, 0.38f, 0.35f, 0.8f, 1.2f);
    }
    else if (o.T[5] > 0)
    {
        o.T[5] -= dt;
        TurnToward(o, player, 3, dt);
        if (o.T[5] <= 0) { o.T[3] = 1.5f; o.Aux[3] = Normalize(V(player.X - o.P.X, 0, player.Z - o.P.Z)); o.T[4] = 0; Emit(b.Sounds, Groan, 0.8f); }
    }
    else
    {
        TurnToward(o, player, enraged ? 3.4f : 2.5f, dt);
        o.T[0] -= dt;
        if (o.T[1] > 0)
        {
            o.T[1] -= dt;
            if (contact && o.T[1] <= 0 && dist < 3.8f && Dot(o.Facing, Normalize(V(player.X - o.P.X, 0, player.Z - o.P.Z))) > 0.3f)
            {
                HurtPlayer(b, 45, -2, dist);
                s.Shake = Max(s.Shake, 0.7f);
                Emit(b.Sounds, Thud, 0.8f);
            }
        }
        else if (contact && dist < 3.2f && o.T[0] <= 0) { o.T[1] = enraged ? 0.5f : 0.7f; o.T[0] = enraged ? 1.4f : 2.2f; Emit(b.Sounds, Groan, 0.6f); }
        else if (dist > 2.45f || !contact)
        {
            float pace = enraged ? 5.3f : (o.Phase >= 1 ? 4.25f : 3.65f);
            WalkBoss(b, o, o.Facing, pace * dt, 0.78f, -32, 32, 5, 50);
        }
        o.T[6] -= dt;
        if (dist > 10 && dist < 55 && o.T[6] <= 0 && o.T[1] <= 0)
        {
            for (int k = 0; k < 8; k++)
                if (!Rockets[k].Active)
                {
                    Vec from = Add(o.P, Add(Mul(o.Facing, 0.8f), V(0, 3.4f, 0)));
                    Vec to = Add(player, V(b.Rng.Range(-1.5f, 1.5f), 0.5f, b.Rng.Range(-1.5f, 1.5f)));
                    float tt = 0.7f + dist * 0.025f;
                    Rockets[k] = { from, V((to.X - from.X) / tt, (to.Y - from.Y + 4.9f * tt * tt) / tt, (to.Z - from.Z) / tt), 4, 1, 1 };
                    break;
                }
            o.T[6] = enraged ? 2.9f : 4.2f;
        }
        if (o.Phase >= 1)
        {
            o.T[7] -= dt;
            if (o.T[7] <= 0 && dist > 6) { o.T[5] = 1.0f; o.T[7] = enraged ? 5.8f : 8; }
        }
        if (enraged)
        {
            o.Aux[2].X -= dt;
            if (o.Aux[2].X <= 0) { AddRing(s, V(o.P.X, o.P.Y + 0.1f, o.P.Z), 11, 1.8f); o.Aux[2].X = 6; s.Shake = Max(s.Shake, 0.5f); Emit(b.Sounds, Boom, 0.5f); }
        }
    }
    o.P.Y = Ground(b, o.P.X, o.P.Z);
    if (o.Phase >= 1)
        for (int k = 0; k < 2; k++)
        {
            if (o.Weak[k] <= 0) continue;
            float x = k ? 16.0f : -16.0f;
            o.Aux[k] = V(x, Ground(b, x, 30) + 1.2f, 30);
            if (b.Rng.Unit() < dt / 3.2f)
                for (int q = 0; q < 32; q++)
                    if (!AcidShots[q].Active)
                    {
                        Vec from = Add(o.Aux[k], V(0, 0.6f, 0));
                        float d2 = DistanceXZ(from, player), tt = 0.8f + d2 * 0.03f;
                        AcidShots[q] = { from, V((player.X - from.X) / tt, (player.Y - from.Y + 4.9f * tt * tt) / tt, (player.Z - from.Z) / tt), 3, 1 };
                        break;
                    }
        }
}

void UpdateBrood(Bench& b, BossState& o, float dt)
{
    FpsState& s = *b.Fps;
    Vec player = b.Player.Feet;
    float dist = DistanceXZ(o.P, player);
    TurnToward(o, player, 1.1f, dt);
    if (dist > 6)
        WalkBoss(b, o, o.Facing, dt * (o.Phase ? 2.8f : 1.85f), 1.4f, -34, 34, 120, 178);
    for (int k = 0; k < 4; k++)
    {
        float a = k * (Pi * 0.5f) + 0.6f;
        o.Aux[k] = Add(o.P, V(Cos(a) * 3.0f, 3.2f + Sin(b.Time * 2 + k) * 0.15f + (k % 2) * 1.2f, Sin(a) * 3.0f));
    }
    o.T[1] -= dt;
    if (o.T[1] <= 0 && dist < 11) { AddRing(s, V(o.P.X, o.P.Y + 0.1f, o.P.Z), 9, 1.3f); o.T[1] = 5; s.Shake = Max(s.Shake, 0.3f); }
    o.T[3] -= dt;
    if (o.T[3] <= 0 && dist > 9)
    {
        for (int k = 0; k < 32; k++)
            if (!AcidShots[k].Active)
            {
                Vec from = Add(Mad(o.P, o.Facing, 2.2f), V(0, 4.0f, 0));
                float t = 0.9f + dist * 0.02f;
                AcidShots[k] = { from, V((player.X - from.X) / t, (player.Y - from.Y + 4.9f * t * t) / t, (player.Z - from.Z) / t), 3, 1 };
                break;
            }
        o.T[3] = o.Phase ? 1.9f : 2.6f;
    }
}

void UpdateMatriarch(Bench& b, BossState& o, float dt)
{
    FpsState& s = *b.Fps;
    Vec player = b.Player.Feet;
    if (o.T[7] > 0) { o.T[7] -= dt; if (o.T[7] <= 0) { Explosion(b, Add(o.P, V(0, 2, 0)), 1.2f); s.Shake = Max(s.Shake, 0.5f); } return; }
    float dist = DistanceXZ(o.P, player);
    Vec f = o.Facing;
    for (int k = 0; k < 3; k++)
    {
        Vec right = V(f.Z, 0, -f.X);
        o.Aux[k] = Add(o.P, Add(Mul(right, (k - 1) * 1.1f), V(0, 4.2f + (k == 1 ? 1.4f : 0), 0)));
        o.Aux[k] = Mad(o.Aux[k], f, 1.0f);
    }
    auto clampArena = [&](Vec p) { return V(Clamp(p.X, -24, 24), p.Y, Clamp(p.Z, 249, 284)); };
    if (o.T[5] > 0) { o.T[5] -= dt; return; }
    if (o.T[4] > 0)
    {
        o.T[4] -= dt;
        Vec next = Mad(o.P, o.Aux[3], 12 * dt);
        Vec held = clampArena(next);
        if (ActorBlocked(s, held, 1.05f)) held = o.P;
        if (held.X != next.X || held.Z != next.Z) { o.T[4] = 0; o.T[5] = 3.5f; Say(LWrenchStunned); s.Shake = Max(s.Shake, 0.7f); Emit(b.Sounds, Boom, 0.6f); }
        o.P = held;
        if (dist < 3.0f && o.T[6] <= 0 && ClearSegment(s, Add(o.P, V(0, 1, 0)), Add(player, V(0, 1, 0)))) { HurtPlayer(b, 45, -2, dist); o.T[6] = 1; }
        return;
    }
    TurnToward(o, player, 2.15f, dt);
    if (dist > 4.8f && o.T[1] <= 0)
        WalkBoss(b, o, o.Facing, dt * (o.Phase >= 2 ? 4.7f : 3.4f), 1.05f, -24, 24, 249, 284);
    o.T[6] = Max(0.0f, o.T[6] - dt);
    o.T[0] -= dt;
    if (o.T[1] > 0)
    {
        o.T[1] -= dt;
        if (o.T[1] <= 0 && dist < 10 && ClearSegment(s, Add(o.P, V(0, 1.6f, 0)), Add(player, V(0, 1, 0))) && Dot(f, Normalize(V(player.X - o.P.X, 0, player.Z - o.P.Z))) > 0.35f) { HurtPlayer(b, 40, -2, dist); s.Shake = Max(s.Shake, 0.5f); }
    }
    else if (dist < 9 && o.T[0] <= 0) { o.T[1] = 0.9f; o.T[0] = 3.2f; }
    if (o.Phase >= 2 && dist > 8 && o.T[1] <= 0 && b.Rng.Unit() < dt / 4) { o.T[4] = 1.8f; o.Aux[3] = Normalize(V(player.X - o.P.X, 0, player.Z - o.P.Z)); }
}

void UpdateZero(Bench& b, BossState& o, float dt)
{
    FpsState& s = *b.Fps;
    Vec player = b.Player.Feet;
    float dist = DistanceXZ(o.P, player);
    o.T[0] -= dt;
    if (o.Phase == 0)
    {
        for (int k = 0; k < 4; k++) { float a = k * (Pi * 0.5f) + Pi * 0.25f; o.Aux[k] = Add(o.P, V(Cos(a) * 4.0f, 2.2f, Sin(a) * 4.0f)); }
        if (o.T[0] <= 0)
        {
            for (int k = 0; k < 2; k++)
            {
                Vec tur = V(k ? 18.5f : -18.5f, VaultFloor + 8, 376);
                if (s.TurretMask & (1 << k))
                {
                    for (int w = 0; w < 4; ++w)
                        if (o.Weak[w] > 0)
                        {
                            Vec dir = Normalize(Sub(o.Aux[w], tur));
                            Particle* tr = Spawn(b, ParticleTracer, tur, Mul(dir, 240.0f), 0.15f, 0.95f, 1.0f, 0.05f, 0.16f);
                            if (tr) tr->Stretch = 0.03f;
                            BossDamage(b, BossZero, w, 34.0f, dir, o.Aux[w]);
                            break;
                        }
                }
                else BossFire(b, tur, 0.09f, 5);
            }
            o.T[0] = 0.6f;
        }
        if (o.Weak[0] <= 0 && o.Weak[1] <= 0 && o.Weak[2] <= 0 && o.Weak[3] <= 0) BossPhase(b, o, 1);
        return;
    }
    if (o.T[0] <= 0)
    {
        for (int k = 0; k < 2; ++k)
            if ((s.TurretMask & (1 << k)) && !o.Dead)
            {
                Vec tur = V(k ? 18.5f : -18.5f, VaultFloor + 8, 376);
                Vec core = Add(Mad(o.P, o.Facing, 0.9f), V(0, 3.4f, 0));
                Vec dir = Normalize(Sub(core, tur));
                Particle* tr = Spawn(b, ParticleTracer, tur, Mul(dir, 250.0f), 0.15f, 0.95f, 1.0f, 0.05f, 0.16f);
                if (tr) tr->Stretch = 0.03f;
                BossDamage(b, BossZero, 12, 30.0f, dir, core);
            }
        o.T[0] = 0.65f;
    }
    TurnToward(o, player, 1.8f, dt);
    if (dist > 6 && o.T[3] <= 0)
        WalkBoss(b, o, o.Facing, dt * (o.Phase >= 2 ? 3.2f : 2.0f), 1.05f, -18, 18, 369, 403);
    o.T[4] -= dt;
    if (o.T[4] <= 0) o.Hp = Min(o.MaxHp, o.Hp + 32 * dt);
    o.T[2] -= dt;
    if (o.T[3] > 0)
    {
        o.T[3] -= dt;
        Vec pull = Normalize(V(o.P.X - player.X, 0, o.P.Z - player.Z));
        Vec next = Mad(player, pull, 4.0f * dt);
        if (!PlayerBlocked(s, next, 0.4f, player.Y) && dist > 3) b.Player.Feet = next;
        HurtPlayer(b, 9 * dt, -2, dist);
        if (o.T[5] >= 120) { o.T[3] = 0; Emit(b.Sounds, Thud, 0.6f); }
    }
    else if (o.T[2] <= 0 && dist < 20 && ClearSegment(s, Add(o.P, V(0, 1, 0)), Add(player, V(0, 1, 0)))) { o.T[3] = 2.6f; o.T[5] = 0; o.T[2] = 10; Emit(b.Sounds, Skid, 0.5f); }
    if (o.Phase >= 2)
    {
        o.T[6] += dt;
        float safe = Lerp(19.0f, 8.5f, Clamp(o.T[6] / 40, 0, 1));
        if (dist > safe && b.Player.Shield <= 0) HurtPlayer(b, 8 * dt, -2, dist);
    }
}

void UpdateHound(Bench& b, BossState& o, float dt)
{
    FpsState& s = *b.Fps;
    const float floorY = 9.0f;
    Vec player = b.Player.Feet;
    int state = static_cast<int>(o.Aux[3].X);
    o.T[1] += dt;
    o.T[2] -= dt;
    o.T[6] -= dt;
    auto next = [&](int st) { o.Aux[3].X = static_cast<float>(st); o.T[1] = 0; };
    auto clampYard = [](Vec p) { return V(Clamp(p.X, -70.0f, 70.0f), p.Y, Clamp(p.Z, 65.0f, 108.0f)); };
    Vec to = V(player.X - o.P.X, 0, player.Z - o.P.Z);
    float dist = Length(to);
    Vec dirTo = dist > 0.01f ? Mul(to, 1.0f / dist) : o.Facing;
    switch (state)
    {
    case 0:
    {
        Vec side = V(-dirTo.Z, 0, dirTo.X);
        float keepDist = s.InTank ? 15.0f : 10.0f;
        Vec want = Normalize(Add(Mul(side, o.Phase >= 1 ? 1.25f : 1.0f), Mul(dirTo, (dist - keepDist) * 0.14f)));
        o.Facing = Normalize(LerpVec(o.Facing, want, 1 - ExpNeg(dt * 4.2f)));
        WalkBoss(b, o, o.Facing, dt * (o.Phase >= 1 ? 10.4f : 8.4f), 0.85f, -70.0f, 70.0f, 65.0f, 108.0f);
        float biteReach = s.InTank ? 5.6f : 3.6f;
        if (dist < biteReach && o.T[2] <= 0)
        {
            o.Facing = dirTo;
            HurtPlayer(b, 42, -2, dist);
            s.Shake = Max(s.Shake, 0.45f);
            Emit(b.Sounds, Thud, 0.7f);
            o.T[2] = 1.5f;
        }
        if (dist > 13.0f && dist < 64.0f && o.T[6] <= 0)
        {
            for (int k = 0; k < 8; ++k)
                if (!Rockets[k].Active)
                {
                    Vec from = Add(o.P, V(0, 3.4f, 0));
                    Vec lead = Add(V(player.X, floorY + 0.8f, player.Z), V(b.Rng.Range(-1.8f, 1.8f), 0, b.Rng.Range(-1.8f, 1.8f)));
                    Vec launch = Normalize(Add(Sub(lead, from), V(0, dist * 0.06f, 0)));
                    Rockets[k] = { from, Mul(launch, 28.0f), 4.2f, 1, 0 };
                    MuzzleBlast(b, from, launch);
                    EmitAt(b, Boom, 0.45f, from, 95);
                    break;
                }
            o.T[6] = o.Phase >= 2 ? 2.4f : 3.3f;
        }
        if (o.T[1] > (o.Phase >= 1 ? 2.2f : 3.2f)) { next(1); o.Aux[2].X = o.Phase >= 1 ? 1.0f : 0.0f; Emit(b.Sounds, Groan, 0.9f); }
        break;
    }
    case 1:
        o.Facing = Normalize(LerpVec(o.Facing, dirTo, 1 - ExpNeg(dt * 10)));
        if (o.T[1] > 0.75f)
        {
            o.Aux[0] = o.P;
            Vec aimLand = Sub(V(player.X, floorY, player.Z), Mul(dirTo, s.InTank ? 4.4f : 0.0f));
            o.Aux[1] = clampYard(aimLand);
            if (!ClearSegment(s, Add(o.P, V(0, 1.4f, 0)), Add(o.Aux[1], V(0, 1.4f, 0))) || ActorBlocked(s, o.Aux[1], 0.6f))
            {
                next(0);
                break;
            }
            next(2);
            Emit(b.Sounds, Screech, 0.85f);
        }
        break;
    case 2:
    {
        float k = Clamp(o.T[1] / 0.8f, 0, 1);
        o.P = LerpVec(o.Aux[0], o.Aux[1], k);
        o.P.Y = floorY + Sin(k * Pi) * 3.8f;
        if (k >= 1)
        {
            o.P.Y = floorY;
            float d = DistanceXZ(player, o.P);
            if (d < (s.InTank ? 6.2f : 3.5f) && b.Player.Respawn <= 0 && b.Player.Shield <= 0 && Abs(player.Y - o.P.Y) < 2.5f)
                HurtPlayer(b, 58, -2, d);
            AddRing(s, V(o.P.X, floorY + 0.1f, o.P.Z), 9.5f, 1.2f);
            s.Shake = Max(s.Shake, 0.65f);
            Emit(b.Sounds, Thud, 0.9f);
            if (o.Aux[2].X > 0) { o.Aux[2].X = 0; next(1); o.T[1] = 0.4f; }
            else next(3);
        }
        break;
    }
    case 3:
        if (o.T[1] > 1.35f) next(0);
        break;
    }
    if (state != 2) o.P.Y = floorY;
}

void UpdateDrowned(Bench& b, BossState& o, float dt)
{
    FpsState& s = *b.Fps;
    Vec player = b.Player.Feet;
    float dist = DistanceXZ(o.P, player);
    Vec f = o.Facing, rt = V(f.Z, 0, -f.X);
    for (int k = 0; k < 3; ++k)
    {
        float a = k * (2 * Pi / 3) + b.Time * (o.Phase ? 2.1f : 1.3f);
        o.Aux[k] = Add(Mad(o.P, f, -0.15f), Add(Mul(rt, Cos(a) * 1.45f), V(0, 3.15f + Sin(a) * 1.15f, 0)));
    }
    TurnToward(o, player, o.Phase ? 2.2f : 1.65f, dt);
    if (dist > 3.8f && o.T[2] <= 0)
        WalkBoss(b, o, o.Facing, dt * (o.Phase ? 4.2f : 3.1f), 1.15f, -242.0f, -197.0f, -156.0f, -70.0f);
    o.P.Y = PumpFloor;
    o.T[1] -= dt;
    if (o.T[2] > 0)
    {
        o.T[2] -= dt;
        if (o.T[2] <= 0 && dist < 4.8f && Abs(player.Y - o.P.Y) < 2.2f &&
            ClearSegment(s, Add(o.P, V(0, 1.8f, 0)), Add(player, V(0, 1.0f, 0))))
        {
            HurtPlayer(b, 38, -2, dist);
            s.Shake = Max(s.Shake, 0.55f);
            Emit(b.Sounds, Thud, 0.85f);
        }
    }
    else if (dist < 4.4f && o.T[1] <= 0)
    {
        o.T[2] = 0.65f;
        o.T[1] = o.Phase ? 1.8f : 2.5f;
        Emit(b.Sounds, Groan, 0.75f);
    }
    o.T[3] -= dt;
    if (o.T[3] <= 0 && dist > 6.5f && dist < 48.0f)
    {
        int volley = o.Phase ? 2 : 1;
        for (int v = 0; v < volley; ++v)
            for (int k = 0; k < 32; ++k)
                if (!AcidShots[k].Active)
                {
                    Vec from = Add(Mad(o.P, f, 1.2f), V(0, 3.8f, 0));
                    Vec aim = Add(player, V(b.Rng.Range(-1.4f, 1.4f) * (v + 1), 0, b.Rng.Range(-1.4f, 1.4f) * (v + 1)));
                    float tt = 0.75f + dist * 0.024f;
                    AcidShots[k] = { from, V((aim.X - from.X) / tt, (aim.Y - from.Y + 4.9f * tt * tt) / tt, (aim.Z - from.Z) / tt), 3.2f, 1 };
                    break;
                }
        o.T[3] = o.Phase ? 2.2f : 3.1f;
    }
}

#include "PlayBossSkills.h"

void UpdateBosses(Bench& b)
{
    FpsState& s = *b.Fps;
    float dt = b.Dt;
    for (int i = 0; i < BossCount; i++)
    {
        BossState& o = s.Bosses[i];
        if (!o.Active) continue;
        if (o.Dead) { o.T[0] += dt; continue; }
        if (b.Player.Respawn > 0 || b.Player.MatchOver || FrontFrozen(b.Front)) continue;
        Vec before = o.P;
        o.DetourTime = Max(0, o.DetourTime - dt);
        if (!UpdateSignature(b, o, dt))
        {
            switch (o.Type)
            {
            case BossVulcan: UpdateVulcan(b, o, dt); break;
            case BossBrood: UpdateBrood(b, o, dt); break;
            case BossMatriarch: UpdateMatriarch(b, o, dt); break;
            case BossZero: UpdateZero(b, o, dt); break;
            case BossHound: UpdateHound(b, o, dt); break;
            case BossDrowned: UpdateDrowned(b, o, dt); break;
            }
        }
        float moved = DistanceXZ(before, o.P);
        o.TravelSpeed = moved / Max(0.0001f, dt);
        float cycle = o.Type == BossMatriarch ? 4.8f : o.Type == BossHound ? 4.2f : 3.1f;
        float previous = o.Gait;
        o.Gait += moved * 2 * Pi / cycle;
        o.Stride = Lerp(o.Stride, Min(1.0f, o.TravelSpeed * 0.62f), Min(1.0f, dt * 14));
        if (o.Type != BossHound && static_cast<int>((o.Gait + Pi * 0.5f) / Pi) != static_cast<int>((previous + Pi * 0.5f) / Pi))
        {
            EmitAt(b, Foot, 0.24f, o.P, 29);
            if (DistanceXZ(o.P, b.Player.Feet) < 9) s.Shake = Max(s.Shake, 0.055f);
        }
        if (o.Gait >= 2 * Pi) o.Gait -= 2 * Pi;
    }
}

void UpdateRockets(Bench& b)
{
    FpsState& s = *b.Fps;
    for (int k = 0; k < 8; k++)
    {
        RocketShot& r = Rockets[k];
        if (!r.Active) continue;
        if (r.Kind == 1)
        {
            Vec chest = Add(b.Player.Feet, V(0, 1, 0));
            r.V.Y -= 9.8f * b.Dt;
            float travel = Length(r.V) * b.Dt;
            Vec dir = Normalize(r.V);
            float wall = FpsRayCover(s, r.P, dir, travel);
            float t = 0;
            bool contact = Length(Sub(r.P, chest)) < 0.98f ||
                (RaySphere(r.P, dir, chest, 0.98f, t) && t >= 0 && t <= travel && t < wall);
            Vec next = Mad(r.P, dir, contact ? t : Min(travel, wall));
            bool floor = next.Y <= GroundUnder(s, next, 0.05f) + 0.33f;
            r.Life -= b.Dt;
            if (contact || floor || wall < travel)
            {
                if (contact && !floor && b.Player.Respawn <= 0 && b.Player.Shield <= 0 &&
                    ClearSegment(s, r.P, chest)) HurtPlayer(b, 32, -2, Length(Sub(chest, next)));
                for (int j = 0; j < 12; ++j)
                {
                    Vec v = V(b.Rng.Range(-3, 3), b.Rng.Range(0.7f, 3), b.Rng.Range(-3, 3));
                    Particle* chip = Spawn(b, ParticleDebris, next, v, 0.39f, 0.36f, 0.32f, b.Rng.Range(0.06f, 0.17f), 0.52f);
                    chip->Gravity = 11;
                }
                EmitAt(b, Thud, 0.25f, next, 24);
                r.Active = 0;
            }
            if (r.Life <= 0) r.Active = 0;
            r.P = next;
            continue;
        }
        float dt = b.Dt;
        r.V.Y -= 5.2f * dt;
        float speed = Max(0.1f, Length(r.V));
        Vec dir = Mul(r.V, 1.0f / speed);
        float step = speed * dt;
        float hit = FpsRayCover(s, r.P, dir, step);
        Vec next = Mad(r.P, dir, Min(hit, step));
        r.Life -= dt;
        bool boom = hit < step || r.Life <= 0 || next.Y <= GroundUnder(s, V(next.X, next.Y + 0.1f, next.Z), 0.05f) || Length(Sub(next, Add(b.Player.Feet, V(0, 1, 0)))) < (s.InTank ? 3.2f : 1.2f);
        r.P = next;
        if (b.Rng.Unit() < 0.8f)
        {
            Particle* smoke = Spawn(b, ParticleSmoke, Mad(r.P, dir, -0.4f), V(b.Rng.Range(-0.2f, 0.2f), 0.3f, b.Rng.Range(-0.2f, 0.2f)), 0.85f, 0.45f, 0.18f, 0.45f, 1.4f);
            smoke->Drag = 1.5f;
        }
        if (!boom) continue;
        r.Active = 0;
        Explosion(b, r.P, 1.15f);
        Emit(b.Sounds, Boom, 0.55f);
        Vec chest = Add(b.Player.Feet, V(0, 1, 0));
        float d = Length(Sub(chest, r.P));
        float splash = s.InTank ? 6.5f : 4.0f;
        if (b.Player.Respawn <= 0 && b.Player.Shield <= 0 && d < splash && (s.InTank || ClearSegment(s, Mad(r.P, dir, -0.04f), chest)))
            HurtPlayer(b, d < 1.8f ? 46.0f : 46.0f * (splash - d) / Max(0.5f, splash - 1.8f), DeathBlast, d);
        if (d < 14) s.Shake = Max(s.Shake, 0.4f);
    }
}

void UpdateHazards(Bench& b)
{
    UpdateRockets(b);
    FpsState& s = *b.Fps;
    float dt = b.Dt;
    Vec feet = b.Player.Feet;
    for (int k = 0; k < 24; k++)
    {
        FpsState::AcidPool& a = s.Acids[k];
        if (a.Life <= 0) continue;
        a.Life -= dt;
        if (a.Kind == 3)
        {
            for (int i = s.SquadCount; i < s.Actors; ++i)
            {
                Actor& e = s.Bots[i];
                if (e.Team == 1 || e.Dead > 0) continue;
                if (DistanceXZ(e.P, a.P) < a.Radius && Abs(e.P.Y - a.P.Y) < 1.6f)
                    Damage(b, i, 65.0f * dt, -1, false, V(0, 0, 1));
            }
            for (int bi = 0; bi < BossCount; ++bi)
            {
                const BossState& o = s.Bosses[bi];
                if (o.Active && !o.Dead && DistanceXZ(o.P, a.P) < a.Radius + 1.8f && Abs(o.P.Y - a.P.Y) < 2.2f)
                    BossDamage(b, bi, 10, 150.0f * dt, V(0, 0, 1), Add(o.P, V(0, 1.2f, 0)));
            }
            if (b.Rng.Unit() < dt * 14.0f)
            {
                float ang = b.Rng.Range(0, 2 * Pi), d = Sqrt(b.Rng.Unit()) * a.Radius;
                Vec p = V(a.P.X + Cos(ang) * d, a.P.Y + 0.08f, a.P.Z + Sin(ang) * d);
                Particle* fl = Spawn(b, ParticleFire, p, V(b.Rng.Range(-0.25f, 0.25f), b.Rng.Range(0.9f, 1.9f), b.Rng.Range(-0.25f, 0.25f)), 1.0f, 0.55f, 0.14f, 0.42f, 0.48f);
                if (fl) fl->Drag = 1.2f;
            }
            continue;
        }
        if (DistanceXZ(feet, a.P) < a.Radius && Abs(feet.Y - a.P.Y) < (a.Kind == 2 ? 2.5f : 0.6f) && b.Player.Respawn <= 0) HurtPlayer(b, (a.Kind == 2 ? 9.0f : 14.0f) * dt, -2, 1);
        if (b.Rng.Unit() < dt * (a.Kind == 2 ? 10.0f : 4.0f))
        {
            float ang = b.Rng.Range(0, 2 * Pi), d = Sqrt(b.Rng.Unit()) * a.Radius;
            Vec p = V(a.P.X + Cos(ang) * d, a.P.Y + 0.05f, a.P.Z + Sin(ang) * d);
            if (a.Kind == 2) Spawn(b, ParticleSmoke, p, V(b.Rng.Range(-0.3f, 0.3f), 0.4f, b.Rng.Range(-0.3f, 0.3f)), 0.4f, 0.65f, 0.2f, 1.2f, 2.5f);
            else Spawn(b, ParticleGlow, p, V(0, 0.6f, 0), 0.4f, 0.9f, 0.2f, 0.08f, 0.5f);
        }
    }
    for (int k = 0; k < 6; k++)
    {
        FpsState::ShockRing& r = s.Rings[k];
        if (r.Life <= 0) continue;
        r.Life -= dt;
        if (r.Speed <= 0)
        {
            if (r.Life <= 0) { Blast(b, Add(r.P, V(0, 0.3f, 0)), 2, 5.0f, 1.4f, -2); Emit(b.Sounds, Boom, 0.5f); }
            continue;
        }
        r.Radius += r.Speed * dt;
        float d = DistanceXZ(feet, r.P);
        if (!r.Hit && !s.InTank && Abs(d - r.Radius) < 0.9f && feet.Y - r.P.Y < 0.14f && feet.Y - r.P.Y > -0.6f && b.Player.Grounded && b.Player.Respawn <= 0
            && b.Player.Shield <= 0 && ClearSegment(s, Add(r.P, V(0, 0.45f, 0)), Add(feet, V(0, 0.6f, 0)))) { r.Hit = 1; HurtPlayer(b, 28, -2, d); s.Shake = Max(s.Shake, 0.4f); }
    }
    for (int k = 0; k < 32; k++)
    {
        AcidShot& a = AcidShots[k];
        if (!a.Active) continue;
        a.V.Y -= 9.8f * dt;
        a.P = Mad(a.P, a.V, dt);
        a.Life -= dt;
        float g = GroundUnder(s, V(a.P.X, a.P.Y + 0.2f, a.P.Z), 0.1f);
        if (a.P.Y <= g || a.Life <= 0)
        {
            a.Active = 0;
            AddAcid(s, V(a.P.X, g + 0.02f, a.P.Z), 2.3f, 7, 0);
            for (int n = 0; n < 8; n++) Spawn(b, ParticleGlow, V(a.P.X, g + 0.2f, a.P.Z), V(b.Rng.Range(-2, 2), b.Rng.Range(1, 3), b.Rng.Range(-2, 2)), 0.5f, 1.0f, 0.2f, 0.12f, 0.5f);
            if (DistanceXZ(a.P, feet) < 1.6f) HurtPlayer(b, 12, -2, 1);
        }
        else if (b.Rng.Unit() < dt * 30) Spawn(b, ParticleGlow, a.P, V(0, 0, 0), 0.4f, 0.9f, 0.2f, 0.1f, 0.3f);
    }
}

const float TankShellWarn = 1.5f, TankRange = 30, TankShellDamage = 45;

bool TankSheltered(Vec p)
{
    for (int i = 0; i < IslandRoomCount; i++)
        if (InsideBox({ IslandRoomMin[i], IslandRoomMax[i] }, p)) return true;
    return false;
}

void PrepareSetPieces(Bench& b)
{
    FpsState& s = *b.Fps;
    const Vec at[BossCount] = { V(0, 0, 32), HallCenter, LabHall, VaultCenter, V(0, 9.0f, 92.0f), DrownedArenaCenter };
    for (int k = 0; k < BossCount; ++k) PrepareBoss(b, k, at[k]);
    for (int k = 0; k < 4; ++k)
    {
        float angle = k * Pi * 0.5f;
        BossState& brood = s.Bosses[BossBrood];
        brood.Aux[k] = Add(brood.P, V(Cos(angle + 0.6f) * 3, 3.2f + (k % 2) * 1.2f, Sin(angle + 0.6f) * 3));
        BossState& zero = s.Bosses[BossZero];
        zero.Aux[k] = Add(zero.P, V(Cos(angle + Pi * 0.25f) * 4, 2.2f, Sin(angle + Pi * 0.25f) * 4));
    }
    {
        BossState& drowned = s.Bosses[BossDrowned];
        Vec df = drowned.Facing, drt = V(df.Z, 0, -df.X);
        for (int k = 0; k < 3; ++k)
        {
            float a = k * (2 * Pi / 3);
            drowned.Aux[k] = Add(Mad(drowned.P, df, -0.15f), Add(Mul(drt, Cos(a) * 1.45f), V(0, 3.15f + Sin(a) * 1.15f, 0)));
        }
    }
    Tank& t0 = s.Tanks[0];
    t0 = {};
    t0.Team = 0;
    const PlazaStop& entry = PlazaStops[0];
    t0.P = V(entry.X, Ground(b, entry.X, entry.Z), entry.Z);
    t0.Heading = t0.Turret = V(0, 0, -1);
    t0.Hp = TankHp;
    t0.Attacker = -2;
    Tank& t1 = s.Tanks[1];
    t1 = {};
    t1.Team = 1;
    t1.P = V(54.0f, 9.0f, 78.0f);
    t1.Heading = t1.Turret = V(-1, 0, 0);
    t1.Hp = 1600.0f;
    t1.Attacker = -1;
    s.TankCount = 2;
}

void StartStoryTank(Bench& b)
{
    StoryTank = {};
    StoryTank.Active = 1;
    StoryTank.Fire = 6;
    StoryTank.DecoyTimer = 10;
    StoryTank.To = 1;
    b.Player.Bombs = SkillCharges;
}

void TurnTurret(Tank& t, Vec at, float rate, float dt)
{
    Vec want = Normalize(V(at.X - t.P.X, 0, at.Z - t.P.Z));
    Vec cur = Normalize(V(t.Turret.X, 0, t.Turret.Z));
    float angle = Atan2Approx(cur.X * want.Z - cur.Z * want.X, Dot(cur, want));
    t.Turret = Normalize(RotateY(cur, Clamp(angle, -rate * dt, rate * dt)));
}

Vec PlazaPoint(int i) { return V(PlazaStops[i].X, 0, PlazaStops[i].Z); }

int ChoosePlazaStop(Bench& b)
{
    const StoryTankState& m = StoryTank;
    float preferred = m.Hits ? 7.0f : 11.0f;
    auto cost = [&](int i) { return Abs(DistanceXZ(PlazaPoint(i), b.Player.Feet) - preferred); };
    int best = m.From;
    float lowest = 1e9f;
    for (int i : PlazaStops[m.From].Next)
    {
        if (!i) break;
        float here = cost(i), onward = here;
        for (int j : PlazaStops[i].Next)
        {
            if (!j) break;
            if (j != m.From) onward = Min(onward, cost(j));
        }
        float score = here * 0.45f + onward * 0.55f;
        if (m.LastVisit[i]) score += Max(0.0f, 20.0f - 5.0f * (m.Visit - m.LastVisit[i]));
        if (m.Visit > 2) score += b.Rng.Range(0, 12);
        if (score < lowest) { best = i; lowest = score; }
    }
    return best;
}

void MoveStoryTank(Bench& b, Tank& t)
{
    StoryTankState& m = StoryTank;
    float dt = b.Dt, speed = m.Hits ? 6.4f : 4.8f;
    float previous = t.Moving;
    t.Moving = 0;
    if (m.Pause > 0) { m.Pause -= dt; return; }
    if (m.From == m.To) m.To = ChoosePlazaStop(b);
    Vec goal = PlazaPoint(m.To);
    float distance = DistanceXZ(goal, t.P);
    if (distance < 0.01f)
    {
        m.From = m.To;
        m.LastVisit[m.From] = ++m.Visit;
        m.Pause = DistanceXZ(t.P, b.Player.Feet) < 21 ? (m.Hits ? 0.65f : 1.15f) : 0.15f;
        return;
    }
    Vec dir = Mul(V(goal.X - t.P.X, 0, goal.Z - t.P.Z), 1 / distance);
    float sign = Dot(t.Heading, dir) < 0 ? -1.0f : 1.0f;
    Vec want = Mul(dir, sign);
    float angle = Atan2Approx(t.Heading.X * want.Z - t.Heading.Z * want.X, Dot(t.Heading, want));
    float turn = (m.Hits ? 1.95f : 1.5f) * dt;
    if (Abs(angle) > turn)
    {
        t.Heading = Normalize(RotateY(t.Heading, Clamp(angle, -turn, turn)));
        return;
    }
    t.Heading = want;
    float pace = Min(Min(previous + dt * 9, speed), Sqrt(18 * distance));
    float step = Min(distance, pace * dt);
    Vec next = Mad(t.P, dir, step);
    if (DistanceXZ(Mad(next, dir, 3.2f), b.Player.Feet) < 1.6f)
    {
        m.Blocked += dt;
        if (m.Blocked >= 1.0f)
        {
            m.LastVisit[m.To] = ++m.Visit;
            int from = m.From;
            m.From = m.To;
            m.To = from;
            m.Blocked = 0;
        }
        return;
    }
    m.Blocked = 0;
    t.P = next;
    t.P.Y = Ground(b, next.X, next.Z);
    t.Moving = pace;
    t.Tread += sign * step;
}

void UpdateStoryTank(Bench& b)
{
    FpsState& s = *b.Fps;
    if (!StoryTank.Active || s.TankCount < 1) return;
    Tank& t = s.Tanks[0];
    float dt = b.Dt;
    t.Recoil = Max(0.0f, t.Recoil - dt * 2.5f);
    for (int k = 0; k < MaxGrenades && k < 64; k++)
    {
        const Grenade& g = s.Grenades[k];
        if (g.Active && g.Sticky && g.Stuck && g.Attached == 1000) StoryTank.Tracked[k] = 1;
        else if (StoryTank.Tracked[k] && !g.Active)
        {
            StoryTank.Tracked[k] = 0;
            if (t.Dead > 0) continue;
            StoryTank.Hits++;
            s.Shake = Max(s.Shake, 0.5f);
            if (StoryTank.Hits >= 2)
            {
                t.Dead = 0.001f;
                StoryTank.Shell = 0;
                b.Player.Hurt = Min(b.Player.Hurt, 5.0f);
                t.Moving = 0;
                Explosion(b, Add(t.P, V(0, 1.5f, 0)), 2.4f);
                Emit(b.Sounds, Boom, 0.9f);
                CraterFire& fire = s.CraterFires[s.CraterCursor];
                s.CraterCursor = (s.CraterCursor + 1) % MaxCraterFires;
                fire.P = t.P;
                fire.Life = 60;
            }
            else Say(LTankHalf);
        }
    }
    if (t.Dead > 0)
    {
        float before = t.Dead;
        t.Dead += dt;
        StoryTank.DeadTime = t.Dead;
        if (before < 0.8f && t.Dead >= 0.8f) { Explosion(b, Add(t.P, V(0, 2.6f, 0)), 2.0f); Emit(b.Sounds, Boom, 0.7f); }
        if (b.Rng.Unit() < dt * 10)
        {
            float tone = b.Rng.Range(0.06f, 0.12f);
            Particle* smoke = Spawn(b, ParticleSmoke, Add(t.P, V(b.Rng.Range(-1, 1), 2.4f, b.Rng.Range(-1, 1))), V(b.Rng.Range(-0.4f, 0.4f), b.Rng.Range(2, 3.5f), b.Rng.Range(-0.4f, 0.4f)), tone, tone, tone, 1.4f, 6);
            smoke->Drag = 0.3f;
        }
        return;
    }
    if (StoryTank.Hits >= 1)
    {
        if (b.Rng.Unit() < dt * 8)
        {
            Particle* smoke = Spawn(b, ParticleSmoke, Add(Mad(t.P, t.Heading, -2.8f), V(0, 1.8f, 0)), V(b.Rng.Range(-0.3f, 0.3f), 2.2f, b.Rng.Range(-0.3f, 0.3f)), 0.08f, 0.08f, 0.08f, 1.0f, 4);
            smoke->Drag = 0.4f;
        }
        if (!StoryTank.Infantry)
        {
            StoryTank.Infantry = 1;
            ReleaseGroup(b, 4, 1);
            for (int k = 0; k < 30; k++)
            {
                float a = k * 0.21f;
                Particle* smoke = Spawn(b, ParticleSmoke, Add(t.P, V(Cos(a) * 4, 1.0f, Sin(a) * 4)), V(Cos(a) * 1.5f, 0.4f, Sin(a) * 1.5f), 0.7f, 0.7f, 0.68f, 3.0f, 9);
                smoke->Drag = 0.8f;
            }
        }
    }
    MoveStoryTank(b, t);
    t.Engine -= dt;
    if (t.Engine <= 0) { EmitAt(b, Engine, 0.3f, t.P, 120); t.Engine = 0.38f; }
    if (t.Moving > 0 && b.Player.Respawn <= 0 && b.Player.Shield <= 0
        && InsideHull(t.P, t.Heading, b.Player.Feet, 3.6f, 1.9f, 2.4f, 0.1f)
        && !TankSheltered(Add(b.Player.Feet, V(0, 0.4f, 0)))
        && ClearSegment(s, Add(t.P, V(0, 1, 0)), Add(b.Player.Feet, V(0, 1, 0))))
        HurtPlayer(b, 200, DeathTank, 0);
    StoryTank.DecoyTimer -= dt;
    if (StoryTank.DecoyTimer <= 0)
    {
        if (StoryTank.Decoy) { StoryTank.Decoy = 0; StoryTank.DecoyTimer = 14; }
        else
        {
            StoryTank.Decoy = 1;
            StoryTank.DecoyTimer = 7;
            Say((b.Rng.Next() % 2) ? LTankDecoy1 : LTankDecoy2, false);
        }
    }
    Vec pivot = Add(t.P, V(0, 2.35f, 0));
    Vec player = Add(b.Player.Feet, V(0, 0.4f, 0));
    bool exposed = b.Player.Respawn <= 0 && b.Player.Shield <= 0 && Length(Sub(b.Player.Feet, t.P)) <= TankRange
        && !TankSheltered(player) && ClearSegment(s, pivot, player);
    if (!exposed)
    {
        StoryTank.Shell = 0;
        b.Player.Hurt = Min(b.Player.Hurt, 5.0f);
    }
    bool decoy = StoryTank.Decoy && StoryTank.Shell <= 0;
    Vec aim = decoy ? Add(s.Bots[0].P, V(0, 1.2f, 0))
                    : StoryTank.Shell > 0 ? Add(StoryTank.Spot, V(0, 0.4f, 0)) : player;
    if (decoy || exposed) TurnTurret(t, aim, decoy ? 1.6f : 0.55f, dt);
    Vec delta = Sub(aim, pivot);
    t.Pitch = Clamp(delta.Y / Max(1.0f, DistanceXZ(aim, pivot)), -0.15f, 0.25f);
    Vec muzzle = TankMuzzle(t);
    Vec toAim = Sub(aim, muzzle);
    bool facing = Dot(t.Turret, Normalize(V(toAim.X, 0, toAim.Z))) > 0.97f;
    if (decoy)
    {
        StoryTank.Mg -= dt;
        if (facing && StoryTank.Mg <= 0 && Length(delta) < 22 && exposed && !TankSheltered(aim))
        {
            Vec gun = Add(Mad(t.P, t.Turret, 2.4f), V(0, 2.1f, 0));
            if (ClearSegment(s, pivot, gun) && ClearSegment(s, gun, aim))
            {
                Vec dir = Normalize(Add(Sub(aim, gun), V(b.Rng.Range(-0.5f, 0.5f), b.Rng.Range(-0.3f, 0.4f), b.Rng.Range(-0.5f, 0.5f))));
                FpsShoot(b, gun, dir, DeathTank, 1, 1, Min(22.0f, Length(Sub(aim, gun)) + 0.5f));
                StoryTank.MgBurst += 1;
                StoryTank.Mg = StoryTank.MgBurst >= 3 ? 2.6f : 0.15f;
                if (StoryTank.MgBurst >= 3) StoryTank.MgBurst = 0;
            }
        }
    }
    else if (StoryTank.Shell > 0)
    {
        StoryTank.Shell -= dt;
        if (StoryTank.Shell <= 0)
        {
            if (facing && Length(Sub(StoryTank.Spot, t.P)) <= TankRange && ClearSegment(s, pivot, muzzle) && ClearSegment(s, muzzle, aim))
            {
                t.Recoil = 1;
                MuzzleBlast(b, muzzle, t.Turret);
                Explosion(b, aim, 1.4f);
                EmitAt(b, CannonShot, 1.0f, aim, 65);
                s.Shake = Max(s.Shake, 0.5f);
                float d = Length(Sub(player, aim));
                if (exposed && d < 5 && ClearSegment(s, aim, player) && ClearSegment(s, muzzle, player))
                {
                    HurtPlayer(b, TankShellDamage * Clamp((5 - d) / 2.2f, 0, 1), DeathTank, d);
                    if (d <= 2.8f) b.Player.Hurt = 15;
                }
            }
            StoryTank.Fire = StoryTank.Hits ? 4.5f : 6.0f;
        }
    }
    else
    {
        StoryTank.Fire = Max(0.0f, StoryTank.Fire - dt);
        if (exposed && StoryTank.Fire <= 0 && facing && ClearSegment(s, pivot, muzzle) && ClearSegment(s, muzzle, player))
        {
            StoryTank.Shell = TankShellWarn;
            StoryTank.Spot = b.Player.Feet;
            if (!StoryTank.Warned) { Say(LTankWarn); StoryTank.Warned = 1; }
            Emit(b.Sounds, Click, 0.4f);
        }
    }
    b.Player.Bombs = Min(SkillCharges, b.Player.Bombs + dt / 14);
    if (b.Player.Bombs < 1 && !IslandTalk.Said[LTankRecharge]) Say(LTankRecharge);
}

void DrawStoryTank(Bench& b)
{
    if (!StoryTank.Active || StoryTank.Shell <= 0) return;
    float k = Clamp(StoryTank.Shell / TankShellWarn, 0, 1);
    float blink = 0.5f + 0.5f * Sin(b.Time * (12 + (1 - k) * 30));
    Vec c = StoryTank.Spot;
    float r = 2.8f + k * 1.5f;
    for (int n = 0; n < 24; n++)
    {
        float a = n * (2 * Pi / 24);
        DrawItem* d = Dynamic(b, Place(V(c.X + Cos(a) * r, c.Y + 0.06f, c.Z + Sin(a) * r), V(0.45f, 0.05f, 0.45f)), 1, 0.12f, 0.08f, MeshCylinder);
        SetItem(d, 0, 0, blink);
    }
    SetItem(Dynamic(b, Place(V(c.X, c.Y + 0.05f, c.Z), V(0.5f, 0.04f, 0.5f)), 1, 0.12f, 0.08f, MeshCylinder), 0, 0, blink);
}

void StepLines(const int32_t* lines) { for (int k = 0; k < 3; k++) if (lines[k] >= 0) Say(lines[k]); }

void UpdateDefend(Bench& b, const StoryStep& st)
{
    FpsState& s = *b.Fps;
    float t = s.StepTimer;
    int wave = static_cast<int>(t / 14);
    if (wave >= s.StepWaves && t < st.Arg - 6)
    {
        s.StepWaves = wave + 1;
        s.StepSpawned += ReleaseGroup(b, DefenseTag(st.Chapter), wave + 1);
        if (wave == 1 && st.Chapter == 2) Say(LEgretExploder);
    }
}

bool StepDone(Bench& b, const StoryStep& st)
{
    FpsState& s = *b.Fps;
    Vec feet = b.Player.Feet;
    float g = Ground(b, st.X, st.Z);
    switch (st.Type)
    {
    case SRecord: return (s.EvidenceMask & (1 << st.Arg)) != 0;
    case SResearch: return s.LabStage >= 3;
    case SPumps: return s.PumpMask == 3;
    case SDestroy: return (s.DestructMask & static_cast<uint32_t>(st.Arg)) == static_cast<uint32_t>(st.Arg);
    case SIsolation: return s.StepWaves >= 3;
    case SExtract: return s.StepTimer >= st.Arg;
    case SReach: return DistanceXZ(feet, V(st.X, 0, st.Z)) < st.Radius;
    case SKill: return CountTag(s, st.Arg) <= (st.Arg == 3 ? 2 : 0);
    case SAmmo: return IslandSupplyCount > 0;
    case SUse:
        if (b.Player.Keys.Use && DistanceXZ(feet, V(st.X, 0, st.Z)) < st.Radius && Abs(feet.Y - (g + st.Y - 1.0f)) < 2.2f)
        {
            if (st.Text == ONorthBreach)
            {
                Explosion(b, NorthTunnelGatePos(), 2.2f);
                Emit(b.Sounds, Boom, 0.85f);
                s.Shake = Max(s.Shake, 0.55f);
            }
            else if (st.Text == OSawmillGen)
            {
                s.DestructMask |= (1u << 3);
                Emit(b.Sounds, Engine, 0.65f);
                s.Shake = Max(s.Shake, 0.25f);
            }
            else if (st.Text == OSluiceGate)
            {
                s.DestructMask |= (1u << 6);
                Emit(b.Sounds, Boom, 0.70f);
                s.Shake = Max(s.Shake, 0.45f);
            }
            else if (st.Text == ODamBreaker)
            {
                s.DestructMask |= (1u << 2);
                Emit(b.Sounds, Boom, 0.55f);
                s.Shake = Max(s.Shake, 0.35f);
            }
            else if (st.Text == OCitadelArmory)
            {
                for (int wk = 0; wk < WeaponCount; ++wk) { s.Mags[wk] = Weapons[wk].Mag; s.Spares[wk] = Weapons[wk].Spare; }
                s.Ammo = Weapons[s.Weapon].Mag;
                s.Reserve = Weapons[s.Weapon].Spare;
                b.Player.Bombs = SkillCharges;
                Emit(b.Sounds, Click, 0.36f);
            }
            else if (st.Text == OCitadelNorthGate)
            {
                s.DestructMask |= (1u << 20);
                Emit(b.Sounds, Engine, 0.65f);
                s.Shake = Max(s.Shake, 0.35f);
            }
            return true;
        }
        return false;
    case SWeapon:
        if (b.Player.Keys.Use && DistanceXZ(feet, V(st.X, 0, st.Z)) < st.Radius && Abs(feet.Y - (g + st.Y - 1.0f)) < 2.2f)
        {
            UnlockWeapon(b, st.Arg);
            return true;
        }
        return false;
    case SBoardTank: return s.InTank;
    case SBlastDoor: return s.BlastDoorOpen;
    case SDefend: return s.StepTimer >= st.Arg && LocalThreats(b, st) <= 2;
    case SBoss: return s.Bosses[st.Arg].Active && s.Bosses[st.Arg].Dead && s.Bosses[st.Arg].T[0] > 2.5f;
    case SLift:
    {
        const LiftDef& l = Lifts[st.Arg / 2];
        bool down = st.Arg % 2 == 0;
        float want = down ? l.Bottom : l.Top;
        if (!IslandRide.Active && Abs(feet.Y - want) < 1.0f && DistanceXZ(feet, V(l.X, 0, l.Z)) < 30) return true;
        if (!IslandRide.Active && b.Player.Keys.Use && DistanceXZ(feet, V(l.X, 0, l.Z)) < 2.4f && Abs(feet.Y - (down ? l.Top : l.Bottom)) < 1.5f)
        {
            IslandRide = { 1, st.Arg / 2, 0, down ? l.Top : l.Bottom, want };
            Emit(b.Sounds, Engine, 0.4f);
        }
        return false;
    }
    case STower: return DistanceXZ(feet, V(st.X, 0, st.Z)) < st.Radius && feet.Y > Ground(b, st.X, st.Z) + 10.5f;
    case SKillAll: return CountTag(s, st.Arg) == 0;
    case STank: return StoryTank.Hits >= 2 && StoryTank.DeadTime > 3.0f && CountTag(s, 4) <= 1;
    default: return false;
    }
}

void EnterStep(Bench& b)
{
    FpsState& s = *b.Fps;
    if (s.Mission >= StepCount) return;
    const StoryStep& st = Steps[s.Mission];
    s.StepTimer = 0;
    s.StepWaves = 0;
    s.StepSpawned = 0;
    s.LabStage = s.LabSwitches = 0;
    s.LabTime = 0;
    s.LabActive = false;
    if (b.Front.Enabled && b.Player.Respawn <= 0 && !IslandRide.Active)
    {
        Vec at = b.Player.Feet;
        if (s.Mission > 0 && Steps[s.Mission - 1].Type == SLift)
        {
            int lift = Steps[s.Mission - 1].Arg / 2;
            at = V(Lifts[lift].X, LiftY[lift], Lifts[lift].Z);
        }
        else at.Y = GroundUnder(s, Add(at, V(0, 0.2f, 0)), 0.3f);
        if (IslandAllowed(at.X, at.Z) && !PlayerBlocked(s, at, 0.4f, at.Y + 0.05f))
        {
            s.HasRally = true;
            s.RallyPoint = at;
            s.RallyYaw = b.Player.Yaw;
        }
    }
    s.SurgeTime = s.SurgeHit = 0;
    if (s.InTank && st.Text != OTankBoss && st.Text != OBlastDoor) ExitPlayerTank(b);
    if (st.Type == SIsolation)
    {
        s.LockPattern = b.Rng.Next() % 4;
        s.Sealed = true;
    }
    if (st.Type == SKill && st.Arg == 51) ReleaseGroup(b, 51, 1);
    if (st.Type == SKill && st.Arg == 71) ReleaseGroup(b, 71, 1);
    if (st.Type == SExtract) ReleaseGroup(b, 96, 1);
    if (st.Type == SBoss && st.Arg == BossVulcan) ReleaseGroup(b, 35, 1);
    if (st.Text == OCrashBlackbox) ReleaseGroup(b, 63, 1);
    if (st.Text == OPumpReturn) ReleaseGroup(b, 25, 1);
    s.Chapter = st.Chapter;
    if (st.Type == SBoss) s.Bosses[st.Arg].Active = 1;
    if (st.Type == SEnd) { s.Ending = 1; s.EndingTime = 0; }
    if (st.Type == STank) StartStoryTank(b);
    if (b.Front.Enabled && !IslandBenchMode)
    {
        if (st.Text == OHarbor)
        {
            const FpsState::CineShot shots[2] = {
                { V(-68, 22, -488), V(-82, 18, -468), V(-118, 9, -455), V(-120, 11, -438), 1.05f, 0.90f, 2.2f },
                { V(-92, 14, -444), V(-84, 15.5f, -436), V(-75, 14.5f, -429), V(-75, 14.5f, -429), 0.78f, 0.62f, 2.0f }
            };
            StartStoryCine(s, 1, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.6f);
        }
        else if (st.Text == OTank)
        {
            const FpsState::CineShot shots[2] = {
                { V(-12, 9.2f, -372), V(-8, 8.8f, -366), V(19, 8.8f, -359), V(12, 8.5f, -356), 0.95f, 0.82f, 2.0f },
                { V(10, 9.8f, -350), V(6, 9.5f, -354), V(19, 8.8f, -359), V(16, 8.6f, -358), 0.68f, 0.58f, 1.7f }
            };
            StartStoryCine(s, 2, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.2f);
        }
        else if (st.Text == ORossBoss)
        {
            const FpsState::CineShot shots[2] = {
                { V(114, 17.5f, -142), V(124, 15.0f, -134), V(135, 12.8f, -120), V(135, 12.6f, -120), 1.02f, 0.84f, 2.1f },
                { V(152, 14.5f, -112), V(146, 13.8f, -116), V(104, 10.5f, -122), V(135, 12.6f, -120), 0.80f, 0.68f, 2.0f }
            };
            StartStoryCine(s, 9, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.6f);
        }
        else if (st.Text == ODrowned)
        {
            const FpsState::CineShot shots[2] = {
                { V(-198, 7.5f, -126), V(-204, 6.0f, -118), V(-220, 3.5f, -113), V(-220, 4.8f, -113), 1.02f, 0.86f, 2.2f },
                { V(-208, 3.4f, -106), V(-210, 3.8f, -109), V(-220, 4.5f, -113), V(-220, 5.4f, -113), 0.76f, 0.66f, 2.0f }
            };
            StartStoryCine(s, 3, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.6f);
        }
        else if (st.Text == OEastCliffReach)
        {
            const FpsState::CineShot shots[2] = {
                { V(-50, 22.0f, -58), V(-85, 20.0f, -48), V(-120, 12.0f, -34), V(-110, 6.0f, -26), 1.04f, 0.88f, 2.1f },
                { V(-18, 16.5f, -52), V(-8, 15.0f, -46), V(0, 11.0f, -30), V(86, 10.5f, -52), 0.90f, 0.76f, 2.0f }
            };
            StartStoryCine(s, 10, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.5f);
        }
        else if (st.Text == OGravesBoss)
        {
            const FpsState::CineShot shots[2] = {
                { V(134, 18.0f, -82), V(148, 18.5f, -74), V(168, 16.5f, -66), V(168, 17.0f, -66), 1.00f, 0.82f, 2.0f },
                { V(184, 21.0f, -52), V(178, 19.0f, -44), V(166, 14.0f, -22), V(168, 17.0f, -66), 0.84f, 0.70f, 1.9f }
            };
            StartStoryCine(s, 11, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.4f);
        }
        else if (st.Text == OBridgeUnderBombs)
        {
            const FpsState::CineShot shots[2] = {
                { V(12, 8.2f, -56), V(8, 5.2f, -48), V(-2.2f, 4.2f, -46), V(-2.2f, 4.2f, -46), 0.96f, 0.78f, 2.0f },
                { V(14, 5.6f, -24), V(10, 4.8f, -19), V(2.2f, 4.2f, -18), V(2.2f, 4.2f, -18), 0.84f, 0.68f, 1.8f }
            };
            StartStoryCine(s, 12, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.3f);
        }
        else if (st.Text == OVulcan)
        {
            const FpsState::CineShot shots[2] = {
                { V(-14, 20.0f, -6), V(-9, 14.5f, 6), V(0, 10.5f, 28), V(0, 10.2f, 30), 1.04f, 0.85f, 2.1f },
                { V(5.5f, 10.2f, 20.5f), V(3.8f, 10.4f, 23.0f), V(0, 10.2f, 30), V(0, 10.4f, 30), 0.72f, 0.60f, 1.9f }
            };
            StartStoryCine(s, 4, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.5f);
        }
        else if (st.Text == OTankBoss)
        {
            const FpsState::CineShot shots[2] = {
                { V(44, 14.5f, 74), V(32, 13.5f, 78), V(-18, 12.0f, 92), V(-8, 14.5f, 108), 1.05f, 0.88f, 2.3f },
                { V(-8, 11.4f, 77), V(-11, 11.8f, 80), V(-18, 11.8f, 86), V(-18, 12.2f, 86), 0.74f, 0.62f, 2.0f }
            };
            StartStoryCine(s, 5, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.8f);
        }
        else if (st.Text == OBrood)
        {
            const FpsState::CineShot shots[2] = {
                { V(-24, 21.5f, 126), V(-16, 19.5f, 134), V(0, 13.5f, 152), V(0, 14.5f, 152), 1.08f, 0.90f, 2.2f },
                { V(10, 11.5f, 138), V(7, 12.0f, 142), V(0, 13.0f, 152), V(0, 13.4f, 152), 0.75f, 0.65f, 1.9f }
            };
            StartStoryCine(s, 6, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.5f);
        }
        else if (st.Text == OMatriarch)
        {
            const FpsState::CineShot shots[2] = {
                { V(-14, LabFloor + 7.5f, 244), V(-8, LabFloor + 6.0f, 248), V(0, LabFloor + 5.5f, 263), V(0, LabFloor + 6.2f, 263), 1.02f, 0.86f, 2.2f },
                { V(6, LabFloor + 2.4f, 253), V(5, LabFloor + 4.2f, 255), V(0, LabFloor + 6.4f, 263), V(0, LabFloor + 7.0f, 263), 0.74f, 0.62f, 1.9f }
            };
            StartStoryCine(s, 7, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.5f);
        }
        else if (st.Text == OZero)
        {
            const FpsState::CineShot shots[2] = {
                { V(-18, VaultFloor + 9.5f, 362), V(-10, VaultFloor + 7.0f, 368), V(0, VaultFloor + 4.2f, 388), V(0, VaultFloor + 4.5f, 388), 1.06f, 0.88f, 2.4f },
                { V(8, VaultFloor + 4.0f, 378), V(5, VaultFloor + 4.5f, 380), V(0, VaultFloor + 4.0f, 388), V(0, VaultFloor + 4.4f, 388), 0.72f, 0.60f, 2.1f }
            };
            StartStoryCine(s, 8, shots, 2);
            b.Player.Shield = Max(b.Player.Shield, 4.8f);
        }
    }
    StepLines(st.Start);
}

#include "PlayObjectives.h"

void UpdateIslandMission(Bench& b)
{
    FpsState& s = *b.Fps;
    if (!b.Player.Playing)
    {
        if (b.Player.IntroTime < 0.2f) ResetTalk();
        float t = b.Player.IntroTime;
        if (t > 0.8f) Say(LQin1);
        if (t > 4.6f) Say(LRaven1);
        if (t > 9.4f) Say(LEgret1);
        if (t > 9.5f) Say(LWrench1);
        UpdateTalk(b);
        return;
    }
    Say(LQin2);
    if (s.StepTimer == 0 && s.Mission == 0 && !IslandTalk.Said[LRavenTown]) EnterStep(b);
    IslandOpen = MaxI(1, s.Chapter);
    UpdateTalk(b);
    IslandLookNorth = Max(0.0f, IslandLookNorth - b.Dt);
    s.MissionFlash = Max(0.0f, s.MissionFlash - b.Dt);
    IslandGrenadeGap = Max(0.0f, IslandGrenadeGap - b.Dt);
    if (IslandRide.Active)
    {
        IslandRide.T += b.Dt;
        if (IslandRide.T >= LiftSeconds)
        {
            IslandRide.Active = 0;
            LiftY[IslandRide.Lift] = IslandRide.To;
            const LiftDef& l = Lifts[IslandRide.Lift];
            for (int i = 0; i < s.SquadCount; ++i) { s.Bots[i].P = V(l.X - 1.2f + i * 1.2f, IslandRide.To, l.Z + (IslandRide.To < IslandRide.From ? 2.6f : -2.6f)); s.Bots[i].Route.Count = 0; }
        }
    }
    UpdateHazards(b);
    UpdateBosses(b);
    UpdateStoryTank(b);
    if (b.Player.Feet.Y < -1.2f && b.Player.Respawn <= 0) HurtPlayer(b, 999, -2, 0);
    const bool manual = (b.Config.Flags & FlagInteractive) != 0;
    for (int i = 0; i < s.SquadCount; ++i)
    {
        const Actor& a = s.Bots[i];
        if (a.Enemy >= 0 && IslandTalk.MateEnemy[i] < 0)
        {
            bool zombie = a.Enemy < s.Actors && s.Bots[a.Enemy].Team == 2;
            if (zombie && !IslandTalk.Said[LEgretZombie]) { Say(LEgretZombie); Say(LWrenchZombie); }
            else if (zombie) Bark(b, manual ? LZombie2 : LZombie1, manual ? 1 : 3);
            else Bark(b, manual ? LSpot3 : LSpot1, manual ? 1 : 5);
        }
        IslandTalk.MateEnemy[i] = a.Enemy;
        if (a.Hit > 0.3f) Bark(b, LHit1, manual ? 1 : 3);
    }
    for (int k = 0; k < MaxGrenades; k++)
    {
        const Grenade& g = s.Grenades[k];
        if (g.Active && !g.Sticky && g.Team == 0 && DistanceXZ(g.P, b.Player.Feet) < 10) { Bark(b, manual ? LNade2 : LNade1, manual ? 1 : 2); break; }
    }
    IslandTalk.HurtGap = Max(0.0f, IslandTalk.HurtGap - b.Dt);
    if (s.PlayerHp < 45 && IslandTalk.HurtGap <= 0) { Bark(b, LHurt1, 2); IslandTalk.HurtGap = 30; }
    if (s.Reserve + s.Ammo < 40 && IslandSupplyCool <= 0) { if (!IslandTalk.Said[LAmmoLow]) Say(LAmmoLow); }
    else IslandTalk.Said[LAmmoLow] = 0;
    IslandTalk.IdleTimer -= b.Dt;
    if (IslandTalk.IdleTimer <= 0)
    {
        bool calm = true;
        for (int i = 0; i < s.SquadCount; ++i) calm = calm && s.Bots[i].Enemy < 0;
        if (calm && s.Chapter <= 2) Bark(b, LIdle1, 4);
        IslandTalk.IdleTimer = b.Rng.Range(35, 60);
    }
    if (BossAlive(s, BossVulcan)) Say(LAnvilCore);
    if (BossAlive(s, BossMatriarch) && s.Bosses[BossMatriarch].T[7] <= 0) Say(LAnvilTumors);
    if (s.Mission >= StepCount) return;
    const StoryStep& st = Steps[s.Mission];
    UpdateObjectives(b, st);
    if (st.Type == SDefend && !AreaPaused(b, st)) UpdateDefend(b, st);
    if (st.Type == SKill && (st.Arg == 3 || s.StepTimer > 25))
    {
        IslandRally -= b.Dt;
        if (IslandRally <= 0)
        {
            IslandRally = 3;
            for (int i = s.SquadCount; i < s.Actors; ++i)
            {
                Actor& a = s.Bots[i];
                if (a.Tag != st.Arg || a.Dead > 0 || a.Team == 2) continue;
                Vec spot = V(b.Player.Feet.X + b.Rng.Range(-6, 6), b.Player.Feet.Y, b.Player.Feet.Z + b.Rng.Range(-6, 6));
                a.Post = 0;
                a.PostA = a.PostB = a.Target = spot;
            }
        }
    }
    if (st.Type == SEnd) { s.EndingTime += b.Dt; return; }
    if (b.Player.Respawn <= 0 && StepDone(b, st))
    {
        b.Player.Keys.Use = false;
        StepLines(st.Done);
        if (st.Type == STower) IslandLookNorth = 5.0f;
        s.Mission++;
        s.MissionFlash = 3.5f;
        Emit(b.Sounds, Ding, 0.5f);
        EnterStep(b);
    }
}

void KillBark(Bench& b, int32_t killer)
{
    if (killer < 0 || killer >= b.Fps->SquadCount) return;
    if (b.Config.Flags & FlagInteractive) Bark(b, LKill2, 1);
    else Bark(b, LKill1, 4);
}

bool StepTarget(Bench& b, Vec& at)
{
    const FpsState& s = *b.Fps;
    if (s.Mission >= StepCount) return false;
    const StoryStep& st = Steps[s.Mission];
    auto nearestTag = [&](int32_t tag, Vec& out) {
        float best = 1e9f;
        bool found = false;
        for (int i = s.SquadCount; i < s.Actors; ++i)
        {
            const Actor& a = s.Bots[i];
            if (a.Tag != tag || a.Dead > 0) continue;
            if (st.Type == SDefend && !DefenseThreat(a, st, DefenseCenter(b, st))) continue;
            float d = DistanceXZ(a.P, b.Player.Feet);
            if (d < best) { best = d; out = Add(a.P, V(0, 2.2f, 0)); found = true; }
        }
        return found;
    };
    switch (st.Type)
    {
    case SKill: case SKillAll: if (nearestTag(st.Arg, at)) return true; break;
    case SRecord: at = Add(Evidence[st.Arg].At, V(0, 1.25f, 0)); return true;
    case SReach:
        if (st.Text == OBackToLab)
        {
            Vec feet = b.Player.Feet;
            int wing = ResearchWing(feet);
            if (wing > 0) at = LerpVec(WardCenters[wing], WardCenters[(wing == 1 || wing == 5) ? 0 : wing + 1], 0.55f);
            else at = feet.X < -66 ? V(-62, LabFloor, 273) : V(-22, LabFloor, 273);
            at.Y += 1.6f;
            return true;
        }
        break;
    case SResearch: at = Add(ResearchGuide(b, st), V(0, 1.8f, 0)); return true;
    case SPumps: at = Add(PumpSites[NearestPump(s, b.Player.Feet)], V(0, 1.8f, 0)); return true;
    case SDestroy:
    {
        float best = 1e9f;
        bool found = false;
        uint32_t mask = static_cast<uint32_t>(st.Arg);
        for (int k = 0; k < Ch23TargetCount; ++k)
        {
            const Ch23Target& t = Ch23Targets[k];
            if (!(mask & (1u << t.Bit)) || (s.DestructMask & (1u << t.Bit))) continue;
            float d = DistanceXZ(t.Pos, b.Player.Feet);
            if (d < best) { best = d; at = Add(t.Pos, V(0, 2.4f, 0)); found = true; }
        }
        if (found) return true;
        break;
    }
    case SIsolation: at = V(0, LabFloor + 2.8f, 230); return true;
    case SAmmo: at = Add(s.Bots[0].P, V(0, 2.4f, 0)); return true;
    case SBoss:
    {
        const BossState& o = s.Bosses[st.Arg];
        if (o.Active && !o.Dead) { at = Add(o.P, V(0, 4, 0)); return true; }
        return false;
    }
    case SDefend:
        if (s.StepTimer >= st.Arg && nearestTag(DefenseTag(st.Chapter), at)) return true;
        at = Add(DefenseCenter(b, st), V(0, 1.0f, 0)); return true;
    case SEnd: return false;
    case STank:
        if (StoryTank.Active && s.TankCount > 0 && s.Tanks[0].Dead <= 0) { at = Add(s.Tanks[0].P, V(0, 4.0f, 0)); return true; }
        if (nearestTag(4, at)) return true;
        return false;
    case SBoardTank:
        if (s.TankCount > 1 && s.Tanks[1].Dead <= 0) { at = Add(s.Tanks[1].P, V(0, 3.4f, 0)); return true; }
        break;
    case SBlastDoor:
        at = V(0.0f, 14.2f, 113.0f);
        return true;
    case SLift:
    {
        const LiftDef& l = Lifts[st.Arg / 2];
        bool down = st.Arg % 2 == 0;
        at = V(l.X, (down ? l.Top : l.Bottom) + 1.5f, l.Z);
        return true;
    }
    default: break;
    }
    at = V(st.X, Ground(b, st.X, st.Z) + st.Y, st.Z);
    return true;
}

void DrawCanine(Bench& b, Vec root, Vec facing, float k, float gait, float speed, float crouch, float jaw, bool boss, bool detail, int32_t index)
{
    Vec f = Normalize(V(facing.X, 0, facing.Z)), r = V(f.Z, 0, -f.X), u = V(0, 1, 0);
    const float meat[3] = { 0.33f, 0.1f, 0.09f }, tendon[3] = { 0.66f, 0.56f, 0.5f }, fur[3] = { 0.13f, 0.1f, 0.08f }, bone[3] = { 0.78f, 0.74f, 0.62f };
    const float throat[3] = { 0.08f, 0.01f, 0.01f }, drool[3] = { 0.75f, 0.72f, 0.5f };
    auto at = [&](float x, float y, float z) { return Add(root, Mul(Add(Add(Mul(r, x), Mul(f, z)), V(0, y, 0)), k)); };
    auto part = [&](Vec c, Vec size, const float* col, int32_t mesh) { return Dynamic(b, Orient(r, u, f, c, Mul(size, k)), col[0], col[1], col[2], mesh); };
    auto seg = [&](Vec a, Vec c, float w, const float* col, int32_t mesh) { return Dynamic(b, Segment(a, c, w * k, w * k, r), col[0], col[1], col[2], mesh); };
    auto wet = [&](DrawItem* d) { Surface(d, MaterialConcrete, 3.0f); SetItem(d, 0, 1, 1.2f); return d; };
    float low = crouch * 0.7f;
    float run = Clamp(speed / 6.0f, 0, 1);
    float bob = Sin(gait * 2) * 0.12f * run;
    Vec chest = at(0, 2.0f - low + bob, 1.1f), waist = at(0, 2.05f - low * 0.8f + bob, -0.2f), hips = at(0, 2.1f - low * 0.6f - bob, -1.3f);
    wet(part(chest, V(1.1f, 1.55f, 1.7f), meat, MeshSphere));
    wet(part(waist, V(0.72f, 0.85f, 1.7f), meat, MeshSphere));
    wet(part(hips, V(0.95f, 1.1f, 1.2f), meat, MeshSphere));
    for (int s2 = -1; s2 <= 1; s2 += 2)
    {
        wet(part(at(s2 * 0.42f, 2.15f - low + bob, 1.35f), V(0.35f, 0.9f, 0.7f), meat, MeshSphere));
        wet(part(at(s2 * 0.4f, 1.95f - low * 0.6f - bob, -1.35f), V(0.35f, 0.85f, 0.8f), meat, MeshSphere));
        for (int q = 0; q < 3; q++) seg(at(s2 * 0.5f, 2.3f - q * 0.25f - low + bob, 1.6f), at(s2 * 0.48f, 2.25f - q * 0.25f - low, -1.2f), 0.04f, tendon, MeshCylinder);
    }
    if (detail)
    {
        for (int i = 0; i < 5; i++)
            for (int s2 = -1; s2 <= 1; s2 += 2)
                seg(at(s2 * 0.62f, 2.6f - low + bob, 1.6f - i * 0.28f), at(s2 * 0.7f, 1.4f - low + bob, 1.5f - i * 0.3f), 0.07f, bone, MeshCapsule);
        for (int i = 0; i < 3; i++) seg(at(-0.3f + i * 0.3f, 2.55f - low, 0.4f), at(-0.25f + i * 0.25f, 2.5f - low, -1.2f), 0.05f, tendon, MeshCylinder);
        int spikes = boss ? 9 : 5;
        for (int i = 0; i < spikes; i++)
        {
            float z = 1.6f - i * (3.0f / spikes);
            Vec base = at(0, 2.75f - low * 0.8f + bob * 0.5f, z);
            seg(base, Add(base, Mul(Add(V(0, 0.55f + (i % 2) * 0.2f, 0), Mul(f, -0.25f)), k)), 0.12f, bone, MeshTaper);
        }
        for (int i = 0; i < 4; i++)
        {
            float z = 1.2f - i * 0.8f;
            part(at((i % 2 ? 0.4f : -0.45f), 2.5f - low, z), V(0.6f, 0.35f, 0.7f), fur, MeshRock);
        }
    }
    for (int leg = 0; leg < 4; leg++)
    {
        bool front = leg < 2;
        float side = leg % 2 ? 1.0f : -1.0f;
        float phase = gait * 2 + (front ? 0 : Pi) + (side > 0 ? 0.6f : 0);
        float swing = Sin(phase) * 0.55f * run;
        float lift = Max(0.0f, Cos(phase)) * 0.35f * run;
        Vec top = at(side * 0.55f, front ? 1.75f - low : 1.85f - low * 0.6f, front ? 1.3f : -1.4f);
        Vec knee = at(side * 0.6f, front ? 0.95f - low * 0.4f : 1.2f - low * 0.4f, (front ? 1.45f : -1.9f) + swing * 0.5f);
        Vec paw = at(side * 0.6f, lift + 0.12f, (front ? 1.5f : -1.4f) + swing);
        if (crouch > 0.9f) { knee = at(side * 0.9f, 0.4f, front ? 1.6f : -1.7f); paw = at(side * 1.3f, 0.1f, front ? 2.0f : -1.6f); }
        wet(seg(top, knee, front ? 0.32f : 0.38f, meat, MeshCapsule));
        seg(knee, paw, 0.18f, tendon, MeshCapsule);
        wet(part(paw, V(0.28f, 0.16f, 0.4f), meat, MeshSphere));
        if (detail) for (int c = -1; c <= 1; c++) seg(Add(paw, Mul(Add(Mul(r, c * 0.1f), Mul(f, 0.15f)), k)), Add(paw, Mul(Add(Add(Mul(r, c * 0.12f), Mul(f, 0.42f)), V(0, -0.12f, 0)), k)), 0.05f, bone, MeshTaper);
    }
    seg(at(0, 2.2f - low * 0.6f, -1.85f), at(0, 1.6f + Sin(gait) * 0.2f, -2.8f), 0.12f, bone, MeshTaper);
    Vec neck = at(0, 2.55f - low * 1.2f + bob, 2.0f);
    Vec head = at(0, 2.75f - low * 1.6f + bob, 2.7f);
    wet(seg(chest, neck, 0.7f, meat, MeshCapsule));
    wet(part(head, V(0.6f, 0.58f, 0.78f), meat, MeshSphere));
    Vec snoutDir = Normalize(Add(f, V(0, -0.15f, 0)));
    Vec upperJaw = Mad(head, snoutDir, 0.95f * k), lowerDir = Normalize(Add(snoutDir, V(0, -0.35f - jaw * 0.6f, 0)));
    wet(seg(Mad(head, snoutDir, 0.2f * k), upperJaw, 0.3f, meat, MeshTaper));
    wet(seg(Add(Mad(head, snoutDir, 0.1f * k), Mul(V(0, -0.2f, 0), k)), Add(Mad(head, lowerDir, 0.85f * k), Mul(V(0, -0.2f, 0), k)), 0.22f, meat, MeshTaper));
    if (detail)
    {
        part(Add(Mad(head, snoutDir, 0.45f * k), Mul(V(0, -0.2f - jaw * 0.15f, 0), k)), V(0.35f, 0.15f + jaw * 0.2f, 0.5f), throat, MeshSphere);
        for (int t = 0; t < 6; t++)
        {
            float a2 = (t - 2.5f) * 0.09f;
            Vec tu = Add(Mad(head, snoutDir, (0.35f + t * 0.06f) * k), Mul(Add(Mul(r, a2), V(0, -0.12f, 0)), k));
            seg(tu, Add(tu, Mul(V(0, -0.14f, 0), k)), 0.035f, bone, MeshTaper);
            Vec tl = Add(Mad(head, lowerDir, (0.3f + t * 0.06f) * k), Mul(Add(Mul(r, a2), V(0, -0.15f, 0)), k));
            seg(tl, Add(tl, Mul(V(0, 0.13f, 0), k)), 0.035f, bone, MeshTaper);
        }
        int eyes = boss ? 3 : 1;
        for (int e = 0; e < eyes; e++)
            for (int s2 = -1; s2 <= 1; s2 += 2)
                SetItem(Dynamic(b, Place(Add(head, Mul(Add(Mul(r, s2 * (0.25f + e * 0.08f)), Add(Mul(f, 0.28f - e * 0.12f), V(0, 0.18f + e * 0.08f, 0))), k)), Mul(V(0.08f, 0.07f, 0.06f), k)), 0.95f, 0.8f, 0.3f, MeshSphere), 0, 0, 0.6f);
        for (int s2 = -1; s2 <= 1; s2 += 2) seg(Add(head, Mul(Add(Mul(r, s2 * 0.22f), V(0, 0.25f, -0.2f)), k)), Add(head, Mul(Add(Mul(r, s2 * 0.32f), V(0, 0.5f, -0.4f)), k)), 0.08f, meat, MeshTaper);
        for (int d = 0; d < 2; d++) wet(seg(Add(upperJaw, Mul(Add(Mul(r, d ? 0.12f : -0.1f), V(0, -0.15f, -0.1f)), k)), Add(upperJaw, Mul(Add(Mul(r, d ? 0.12f : -0.1f), V(0, -0.55f - Sin(b.Time * 3 + d + index) * 0.15f, -0.1f)), k)), 0.025f, drool, MeshTaper));
        Dynamic(b, Segment(Mad(neck, f, -0.15f * k), Mad(neck, f, 0.1f * k), 0.85f * k, 0.85f * k, r), 0.4f, 0.06f, 0.05f, MeshCylinder);
        for (int c = 0; c < 3; c++) Dynamic(b, Orient(c % 2 ? r : f, u, c % 2 ? f : r, Add(neck, Mul(V(0, -0.5f - c * 0.18f, 0.1f), k)), Mul(V(0.08f, 0.12f, 0.03f), k)), 0.3f, 0.3f, 0.32f, MeshRounded);
    }
}

void DrawBoss(Bench& b, const BossState& o)
{
    Vec f = o.Facing, r = V(f.Z, 0, -f.X), u = V(0, 1, 0);
    float sink = o.Dead ? Min(1.0f, o.T[0] * 0.4f) : 0;
    float stride = o.Dead ? 0 : o.Stride;
    float swing = Sin(o.Gait) * stride, lift = Cos(o.Gait) * stride;
    float bob = Abs(lift) * (o.Type == BossMatriarch ? 0.19f : 0.105f);
    auto at = [&](float x, float y, float z) { return Add(o.P, Add(Add(Mul(r, x), Mul(f, z)), V(0, y - sink * 2 + bob * Clamp(y - 0.5f, 0, 1), 0))); };
    auto part = [&](Vec c, Vec size, float cr, float cg, float cb, int32_t mesh) { return Dynamic(b, Orient(r, u, f, c, size), cr, cg, cb, mesh); };
    auto seg = [&](Vec a, Vec c, float w, float h, float cr, float cg, float cb, int32_t mesh) { return Dynamic(b, Segment(a, c, w, h, r), cr, cg, cb, mesh); };
    auto metal = [&](DrawItem* d) { SetItem(d, 1, 3, 2.4f); return d; };
    auto glow = [&](DrawItem* d, float v) { SetItem(d, 0, 0, v); return d; };
    auto wet = [&](DrawItem* d) { SetItem(d, 0, 1, 1.7f); return d; };
    float t = b.Time;
    bool closeBy = DistanceXZ(o.P, b.Eye) < 70;
    if (o.Type == BossBrood || (o.Type == BossZero && o.Phase > 0))
    {
        for (int j = -1; j <= 1; ++j)
            for (int side = -1; side <= 1; side += 2)
            {
                float phase = o.Gait + j * 2.09f;
                float reach = side * Sin(phase) * stride, up = Max(0, side * Cos(phase)) * stride;
                Vec root = at(1.1f * side, 1.5f, j * 0.95f);
                Vec joint = at(3.0f * side, 1.9f + up * 0.5f, j * 1.5f + reach * 0.35f);
                Vec claw = at(3.6f * side, 0.09f + up * 0.55f, j * 1.9f + reach * 0.74f);
                wet(seg(root, joint, 0.42f, 0.38f, 0.34f, 0.095f, 0.12f, MeshCapsule));
                seg(joint, claw, 0.32f, 0.3f, 0.62f, 0.51f, 0.41f, MeshTaper);
            }
    }
    switch (o.Type)
    {
    case BossVulcan:
    {
        const float skin[3] = { 0.5f, 0.48f, 0.5f }, vein[3] = { 0.3f, 0.2f, 0.3f }, plate[3] = { 0.4f, 0.36f, 0.27f }, cloth[3] = { 0.36f, 0.32f, 0.24f }, red[3] = { 0.55f, 0.08f, 0.06f }, bone[3] = { 0.8f, 0.76f, 0.64f }, iron[3] = { 0.25f, 0.25f, 0.27f };
        float walk = swing * (o.T[3] > 0 ? 0.92f : 0.64f);
        float hunch = o.T[5] > 0 || o.T[3] > 0 ? 0.35f : 0.12f;
        bool hot = o.T[5] > 0 || o.T[2] > 0 || o.Phase >= 3;
        auto skinPart = [&](DrawItem* d) { Surface(d, MaterialConcrete, 4); return d; };
        for (int s2 = -1; s2 <= 1; s2 += 2)
        {
            float step = s2 * walk;
            float up = Max(0, lift * s2) * 0.42f;
            Vec hip = at(s2 * 0.42f, 1.5f, -0.05f), knee = at(s2 * 0.48f, 0.85f + up * 0.72f, 0.2f + step * 0.55f + up);
            Vec ankle = at(s2 * 0.5f, 0.18f + up, step);
            Surface(seg(hip, knee, 0.5f, 0.5f, cloth[0], cloth[1], cloth[2], MeshCapsule), MaterialFabric, 3);
            Surface(seg(knee, ankle, 0.4f, 0.4f, cloth[0] * 0.9f, cloth[1] * 0.9f, cloth[2] * 0.9f, MeshCapsule), MaterialFabric, 3);
            if (closeBy) for (int k = 0; k < 2; k++) skinPart(part(Add(Mad(hip, Sub(knee, hip), 0.4f + k * 0.3f), Mul(r, s2 * 0.2f)), V(0.16f, 0.22f, 0.3f), skin[0], skin[1], skin[2], MeshSphere));
            metal(part(Add(ankle, Mul(f, 0.15f)), V(0.5f, 0.32f, 0.8f), 0.12f, 0.1f, 0.08f, MeshRounded));
            for (int k = -1; k <= 1; k++) skinPart(part(Add(ankle, Add(Mul(f, 0.55f), Add(Mul(r, k * 0.13f), V(0, -0.05f, 0)))), V(0.13f, 0.12f, 0.18f), skin[0], skin[1], skin[2], MeshSphere));
        }
        part(at(0, 1.55f, -0.05f), V(1.1f, 0.25f, 0.75f), 0.12f, 0.1f, 0.08f, MeshCylinder);
        Vec chest = at(0, 2.2f, 0.05f + hunch * 0.6f);
        skinPart(part(at(0, 1.85f, 0), V(1.25f, 0.8f, 0.85f), skin[0], skin[1], skin[2], MeshSphere));
        skinPart(part(chest, V(1.75f, 1.0f, 1.05f), skin[0], skin[1], skin[2], MeshSphere));
        for (int s2 = -1; s2 <= 1; s2 += 2) skinPart(part(Add(chest, Add(Mul(r, s2 * 0.42f), Add(Mul(f, 0.35f), V(0, 0.15f, 0)))), V(0.7f, 0.55f, 0.4f), skin[0] * 1.03f, skin[1] * 1.03f, skin[2] * 1.03f, MeshSphere));
        metal(part(Add(chest, Add(Mul(f, 0.5f), Mul(r, -0.2f))), V(0.85f, 0.7f, 0.12f), plate[0], plate[1], plate[2], MeshRounded));
        if (closeBy)
        {
            for (int k = 0; k < 6; k++) metal(part(Add(chest, Add(Mul(f, 0.57f), Add(Mul(r, -0.55f + (k % 3) * 0.35f), V(0, k / 3 ? 0.3f : -0.3f, 0)))), V(0.06f, 0.06f, 0.06f), 0.6f, 0.6f, 0.62f, MeshSphere));
            wet(part(Add(chest, Add(Mul(f, 0.52f), Add(Mul(r, 0.3f), V(0, -0.15f, 0)))), V(0.25f, 0.55f, 0.1f), 0.5f, 0.1f, 0.1f, MeshRock));
            part(Add(chest, Add(Mul(f, 0.58f), Add(Mul(r, -0.35f), V(0, 0.18f, 0)))), V(0.2f, 0.07f, 0.02f), red[0], red[1], red[2], MeshCube);
            for (int k = 0; k < 6; k++)
            {
                Vec a0 = Add(chest, Add(Mul(r, (k - 2.5f) * 0.25f), Add(Mul(f, 0.48f), V(0, -0.35f, 0)))), a1 = Add(a0, Add(Mul(r, (k % 2 ? 0.2f : -0.2f)), V(0, 0.4f, -0.1f)));
                DrawItem* v = seg(a0, a1, 0.04f, 0.03f, hot ? 0.9f : vein[0], hot ? 0.4f : vein[1], hot ? 0.1f : vein[2], MeshCylinder);
                if (hot) glow(v, 0.5f);
            }
        }
        metal(part(at(-0.95f, 2.75f, 0.05f), V(0.75f, 0.35f, 0.85f), plate[0], plate[1], plate[2], MeshRounded));
        part(at(-0.95f, 2.82f, 0.45f), V(0.3f, 0.18f, 0.04f), red[0], red[1], red[2], MeshCube);
        Vec head = at(0, 3.05f, 0.15f + hunch * 0.9f);
        skinPart(part(Add(head, V(0, -0.25f, -0.05f)), V(0.62f, 0.45f, 0.55f), skin[0], skin[1], skin[2], MeshCylinder));
        skinPart(Dynamic(b, Orient(r, u, f, head, V(0.5f, 0.58f, 0.54f)), skin[0] * 1.02f, skin[1] * 1.02f, skin[2] * 1.02f, MeshSphere));
        skinPart(Dynamic(b, Orient(r, u, f, Add(head, Add(Mul(f, 0.12f), V(0, -0.14f, 0))), V(0.44f, 0.3f, 0.42f)), skin[0], skin[1], skin[2], MeshSphere));
        Dynamic(b, Orient(r, u, f, Add(head, Add(Mul(f, 0.22f), V(0, 0.06f, 0))), V(0.42f, 0.07f, 0.12f)), skin[0] * 0.8f, skin[1] * 0.8f, skin[2] * 0.8f, MeshSphere);
        glow(Dynamic(b, Place(Add(head, Add(Mul(f, 0.25f), Add(Mul(r, -0.11f), V(0, 0.0f, 0)))), V(0.06f, 0.045f, 0.03f)), 0.85f, 0.75f, 0.55f, MeshSphere), 0.25f);
        metal(Dynamic(b, Orient(r, u, f, Add(head, Add(Mul(f, 0.24f), Add(Mul(r, 0.12f), V(0, 0.02f, 0)))), V(0.2f, 0.16f, 0.08f)), plate[0], plate[1], plate[2], MeshRounded));
        part(Add(head, Add(Mul(f, 0.26f), V(0, -0.17f, 0))), V(0.24f, 0.05f, 0.05f), 0.08f, 0.02f, 0.02f, MeshRounded);
        if (closeBy)
        {
            for (int k = 0; k < 7; k++) part(Add(head, Add(Mul(r, -0.05f + Sin(k * 0.7f) * 0.03f), V(0, 0.27f - k * 0.0f, 0.18f - k * 0.07f))), V(0.03f, 0.02f, 0.06f), 0.15f, 0.08f, 0.08f, MeshCube);
            if (b.Rng.Unit() < b.Dt * 1.5f)
            {
                Particle* p = Spawn(b, ParticleSmoke, Add(head, Add(Mul(f, 0.4f), V(0, -0.2f, 0))), Add(Mul(f, 0.8f), V(0, 0.2f, 0)), 0.5f, 0.5f, 0.5f, 0.08f, 0.6f);
                if (p) p->Drag = 1.5f;
            }
        }
        Vec back = at(0, 2.25f, -0.55f);
        metal(part(back, V(0.9f, 1.1f, 0.25f), iron[0], iron[1], iron[2], MeshRounded));
        for (int k = 0; k < 3; k++)
        {
            Vec can = Add(back, Add(Mul(r, (k - 1) * 0.28f), Mul(f, -0.25f)));
            metal(part(Add(can, V(0, 0.38f, 0)), V(0.22f, 0.08f, 0.22f), iron[0], iron[1], iron[2], MeshCylinder));
            glow(part(can, V(0.18f, 0.65f, 0.18f), 1.0f, hot ? 0.35f : 0.55f, 0.1f, MeshCylinder), hot ? 1.0f : 0.6f);
            if (closeBy) seg(Add(can, V(0, -0.35f, 0)), at((k - 1) * 0.15f, 1.65f, -0.35f), 0.05f, 0.05f, 0.15f, 0.15f, 0.16f, MeshCylinder);
        }
        for (int k = 0; k < 4; k++) metal(part(at(0, 1.8f + k * 0.28f, -0.48f), V(0.25f, 0.12f, 0.12f), iron[0], iron[1], iron[2], MeshRounded));
        Vec shoulderL = at(-0.95f, 2.6f, 0.05f), elbowL = at(-1.15f, 1.9f, 0.3f), handL = at(-1.1f, 1.25f, 0.55f + walk * 0.83f);
        skinPart(seg(shoulderL, elbowL, 0.48f, 0.48f, skin[0], skin[1], skin[2], MeshCapsule));
        skinPart(seg(elbowL, handL, 0.4f, 0.4f, skin[0], skin[1], skin[2], MeshCapsule));
        skinPart(part(handL, V(0.32f, 0.36f, 0.3f), skin[0] * 0.95f, skin[1] * 0.95f, skin[2] * 0.95f, MeshSphere));
        metal(seg(Mad(handL, Normalize(Sub(elbowL, handL)), 0.2f), Mad(handL, Normalize(Sub(elbowL, handL)), 0.36f), 0.45f, 0.45f, iron[0], iron[1], iron[2], MeshCylinder));
        if (closeBy) for (int k = 0; k < 4; k++) metal(Dynamic(b, Orient(k % 2 ? r : f, u, k % 2 ? f : r, Add(handL, V(Sin(b.Time * 2 + k) * 0.05f, -0.2f - k * 0.13f, 0)), V(0.08f, 0.13f, 0.03f)), iron[0], iron[1], iron[2], MeshRounded));
        float raise = o.T[1] > 0 ? Clamp(1 - o.T[1] / (o.Phase >= 3 ? 0.5f : 0.7f), 0, 1) : 0;
        Vec shoulderR = at(0.95f, 2.6f, 0.05f);
        Vec handR = raise < 0.65f ? LerpVec(at(1.15f, 1.0f, 0.6f), at(1.0f, 3.9f, 0.3f), raise / 0.65f) : LerpVec(at(1.0f, 3.9f, 0.3f), at(0.6f, 0.9f, 1.8f), (raise - 0.65f) / 0.35f);
        if (raise == 0) handR = Mad(handR, f, -walk * 0.83f);
        if (o.T[3] > 0) handR = at(1.0f, 1.5f, 1.3f);
        Vec elbowR = Add(Mul(Add(shoulderR, handR), 0.5f), Add(Mul(r, 0.35f), V(0, -0.15f, 0)));
        skinPart(seg(shoulderR, elbowR, 0.55f, 0.55f, skin[0], skin[1], skin[2], MeshCapsule));
        skinPart(seg(elbowR, handR, 0.68f, 0.62f, skin[0] * 0.96f, skin[1] * 0.94f, skin[2] * 0.96f, MeshCapsule));
        skinPart(part(handR, V(0.62f, 0.6f, 0.62f), skin[0] * 0.92f, skin[1] * 0.9f, skin[2] * 0.92f, MeshSphere));
        if (closeBy)
        {
            Vec fore = Normalize(Sub(handR, elbowR));
            for (int k = 0; k < 4; k++)
            {
                Vec base = Mad(elbowR, fore, 0.15f + k * 0.15f);
                seg(Add(base, Mul(r, 0.25f)), Add(Add(base, Mul(r, 0.42f)), Mul(fore, 0.1f)), 0.07f, 0.07f, bone[0], bone[1], bone[2], MeshTaper);
            }
            for (int k = 0; k < 3; k++) seg(Add(handR, Mul(r, (k - 1) * 0.15f)), Add(Mad(handR, fore, 0.35f), Mul(r, (k - 1) * 0.15f)), 0.08f, 0.08f, bone[0], bone[1], bone[2], MeshTaper);
        }
        for (int k = 0; k < 2; k++)
        {
            if (o.Weak[k] <= 0 || o.Phase < 1) continue;
            Vec d = o.Aux[k];
            float pulse = 0.5f + 0.5f * Sin(b.Time * 4 + k);
            wet(Dynamic(b, Place(d, V(1.6f + pulse * 0.15f, 1.4f + pulse * 0.1f, 1.5f)), 0.42f, 0.14f, 0.16f, MeshRock));
            for (int q = 0; q < 4; q++) glow(wet(Dynamic(b, Place(Add(d, V(Cos(q * 1.6f + k) * 0.45f, 0.35f + (q % 2) * 0.2f, Sin(q * 1.6f + k) * 0.45f)), V(0.28f, 0.28f, 0.28f)), 0.75f, 0.72f, 0.3f, MeshSphere)), 0.2f + pulse * 0.25f);
            for (int q = 0; q < 5; q++)
            {
                float a2 = q * 1.25f + Sin(b.Time * 1.5f + q) * 0.3f;
                Dynamic(b, Segment(Add(d, V(0, -0.4f, 0)), Add(d, V(Cos(a2) * 1.4f, -1.1f, Sin(a2) * 1.4f)), 0.12f, 0.12f, V(1, 0, 0)), 0.35f, 0.08f, 0.12f, MeshTaper);
            }
        }
        break;
    }
    case BossBrood:
    {
        float breathe = 1 + 0.05f * Sin(t * 2.2f);
        const float flesh[3] = { 0.5f, 0.24f, 0.24f }, deep[3] = { 0.3f, 0.08f, 0.1f }, bone[3] = { 0.78f, 0.74f, 0.6f };
        {
            DrawItem* body = part(at(0, 2.6f, 0), V(6.0f * breathe, 4.6f * breathe, 5.6f * breathe), flesh[0], flesh[1], flesh[2], MeshRock);
            wet(body); glow(body, 0.06f);
        }
        wet(part(at(1.2f, 4.2f, 0.6f), V(3.2f, 2.6f, 3.0f), flesh[0] * 1.05f, flesh[1], flesh[2], MeshRock));
        wet(part(at(-1.5f, 3.6f, -0.8f), V(3.0f, 2.4f, 2.8f), flesh[0] * 0.9f, flesh[1] * 0.9f, flesh[2], MeshRock));
        wet(part(at(0.4f, 1.0f, 1.8f), V(3.4f, 1.6f, 2.2f), deep[0] * 1.3f, deep[1], deep[2], MeshRock));
        if (closeBy)
        {
            for (int k = 0; k < 6; k++)
            {
                float zz = -1.8f + k * 0.65f;
                for (int s2 = -1; s2 <= 1; s2 += 2)
                {
                    Vec a0 = at(s2 * 0.6f, 4.8f, zz), a1 = at(s2 * 2.0f, 5.4f + Sin(t + k) * 0.05f, zz - 0.2f), a2 = at(s2 * 2.8f, 4.0f, zz - 0.3f);
                    seg(a0, a1, 0.16f, 0.16f, bone[0], bone[1], bone[2], MeshCapsule);
                    seg(a1, a2, 0.13f, 0.13f, bone[0], bone[1], bone[2], MeshTaper);
                }
            }
            const float bodies[4][4] = { { 2.4f, 3.0f, 1.2f, 0.6f }, { -2.5f, 2.6f, 1.0f, -0.5f }, { 1.6f, 4.6f, -1.4f, 0.3f }, { -0.8f, 1.8f, 2.6f, 0.0f } };
            for (int k = 0; k < 4; k++)
            {
                Vec base = at(bodies[k][0], bodies[k][1], bodies[k][2]);
                Vec out = Normalize(Add(Sub(base, at(0, 2.8f, 0)), V(0, 0.4f, 0)));
                Vec chestP = Mad(base, out, 0.45f), headP = Mad(base, out, 0.95f);
                seg(base, chestP, 0.42f, 0.32f, 0.72f, 0.33f, 0.08f, MeshCapsule);
                part(headP, V(0.26f, 0.3f, 0.27f), 0.42f, 0.42f, 0.36f, MeshSphere);
                part(Add(headP, V(0, 0.12f, 0)), V(0.32f, 0.14f, 0.34f), 0.85f, 0.7f, 0.1f, MeshSphere);
                part(Mad(headP, Normalize(V(out.X, 0, out.Z)), 0.12f), V(0.08f, 0.06f, 0.04f), 0.05f, 0.01f, 0.01f, MeshSphere);
                float reach = Sin(t * 1.4f + k * 1.7f) * 0.3f;
                Vec hand = Add(Mad(chestP, out, 0.7f), V(0, 0.3f + reach, 0));
                seg(Mad(chestP, out, 0.1f), hand, 0.1f, 0.1f, 0.4f, 0.4f, 0.34f, MeshCapsule);
                for (int c = 0; c < 3; c++) seg(hand, Add(hand, Add(Mul(out, 0.12f), V((c - 1) * 0.05f, 0.08f, 0))), 0.025f, 0.025f, 0.35f, 0.35f, 0.3f, MeshTaper);
            }
            Vec mouth = at(0, 3.9f, 2.55f);
            part(mouth, V(1.6f, 1.3f, 0.6f), 0.08f, 0.01f, 0.02f, MeshSphere);
            for (int k = 0; k < 12; k++)
            {
                float a2 = k * 0.5236f;
                Vec rim = Add(mouth, Add(Mul(r, Cos(a2) * 0.78f), V(0, Sin(a2) * 0.62f, 0)));
                seg(Add(rim, Mul(f, 0.15f)), Add(Mad(rim, Normalize(Sub(mouth, rim)), 0.32f), Mul(f, 0.1f)), 0.09f, 0.09f, bone[0], bone[1], bone[2] * 0.8f, MeshTaper);
            }
            for (int k = 0; k < 4; k++)
            {
                Vec top = Add(mouth, Add(Mul(r, (k - 1.5f) * 0.35f), V(0, -0.55f, 0.2f)));
                wet(seg(top, Add(top, V(0, -0.6f - (k % 2) * 0.5f - 0.2f * Sin(t * 2 + k), 0)), 0.05f, 0.05f, 0.75f, 0.72f, 0.45f, MeshTaper));
            }
        }
        for (int k = 0; k < 4; k++)
        {
            if (o.Weak[k] <= 0) continue;
            float pulse = 0.5f + 0.5f * Sin(t * 5 + k);
            glow(wet(Dynamic(b, Place(o.Aux[k], V(1.4f + pulse * 0.15f, 1.6f + pulse * 0.15f, 1.4f)), 0.75f, 0.8f, 0.3f, MeshSphere)), 0.3f + pulse * 0.25f);
            Dynamic(b, Place(Add(o.Aux[k], V(0, -0.1f, 0)), V(0.55f, 0.7f, 0.5f)), 0.25f, 0.22f, 0.1f, MeshCapsule);
            for (int v = 0; v < 3; v++) Dynamic(b, Segment(Add(o.Aux[k], V(0, -0.8f, 0)), Add(o.Aux[k], V(Cos(v * 2.1f) * 0.6f, 0.3f, Sin(v * 2.1f) * 0.6f)), 0.05f, 0.05f, V(1, 0, 0)), 0.35f, 0.08f, 0.15f, MeshCylinder);
        }
        for (int k = 0; k < 6; k++)
        {
            float a2 = k * 1.05f + Sin(t * 1.3f + k) * 0.4f;
            Vec base = at(Cos(a2) * 2.6f, 1.2f, Sin(a2) * 2.6f);
            Vec mid = Add(base, V(Cos(a2) * 2.0f, 1.5f + Sin(t * 2 + k) * 0.8f, Sin(a2) * 2.0f));
            Vec tip = Add(mid, V(Cos(a2 + Sin(t + k)) * 2.0f, -1.2f, Sin(a2 + Sin(t + k)) * 2.0f));
            wet(seg(base, mid, 0.5f, 0.5f, flesh[0] * 0.85f, flesh[1], flesh[2], MeshTaper));
            wet(seg(mid, tip, 0.32f, 0.32f, deep[0] * 1.4f, deep[1], deep[2], MeshTaper));
            if (closeBy) for (int q = 1; q < 4; q++) part(Add(LerpVec(mid, tip, q / 4.0f), V(0, -0.12f, 0)), V(0.12f, 0.08f, 0.12f), 0.75f, 0.55f, 0.55f, MeshSphere);
        }
        break;
    }
    case BossMatriarch:
    {
        float rise = o.Windup > 0 || o.T[7] > 0 ? -0.4f : 0.0f;
        float raise = o.T[1] > 0 ? 1 - o.T[1] / 0.9f : 0;
        auto at2 = [&](float x, float y, float z) { return at(x, y + rise, z); };
        float step = swing * 1.08f;
        const float skin[3] = { 0.36f, 0.33f, 0.36f }, bone[3] = { 0.78f, 0.74f, 0.62f }, iron[3] = { 0.22f, 0.22f, 0.23f }, jump[3] = { 0.7f, 0.32f, 0.08f };
        for (int s2 = -1; s2 <= 1; s2 += 2)
        {
            float up = Max(0, lift * s2) * 0.74f;
            Vec hip = at2(s2 * 0.9f, 3.3f, 0), knee = at2(s2 * 1.2f, 1.7f + up * 0.75f, 0.8f + s2 * step * 0.57f + up);
            Vec ankle = at(s2 * 1.0f, 0.35f + up, s2 * step - 0.3f);
            seg(hip, knee, 0.85f, 0.85f, skin[0], skin[1], skin[2], MeshCapsule);
            seg(knee, ankle, 0.55f, 0.55f, skin[0], skin[1], skin[2], MeshCapsule);
            part(knee, V(0.55f, 0.55f, 0.55f), bone[0], bone[1], bone[2], MeshSphere);
            for (int c = -1; c <= 1; c++) seg(ankle, Add(ankle, Add(Mul(f, 0.9f), Add(Mul(r, c * 0.35f), V(0, -0.3f, 0)))), 0.16f, 0.16f, bone[0] * 0.9f, bone[1] * 0.9f, bone[2] * 0.85f, MeshTaper);
            metal(part(Add(ankle, V(0, 0.35f, 0)), V(0.75f, 0.3f, 0.75f), iron[0], iron[1], iron[2], MeshCylinder));
        }
        part(at2(0, 3.4f, 0.1f), V(2.2f, 0.7f, 1.6f), jump[0], jump[1], jump[2], MeshCylinder);
        for (int k = 0; k < 6; k++) seg(at2(-0.9f + k * 0.36f, 3.15f, 0.75f), at2(-0.9f + k * 0.36f + Sin(t * 2 + k) * 0.05f, 2.4f - (k % 3) * 0.2f, 0.8f), 0.25f, 0.04f, jump[0] * 0.8f, jump[1] * 0.8f, jump[2], MeshTaper);
        part(at2(0, 4.4f, 0.4f), V(2.6f, 2.8f, 2.0f), skin[0], skin[1], skin[2], MeshRock);
        part(at2(0, 5.9f, 0.85f), V(3.0f, 1.4f, 1.9f), skin[0] * 0.95f, skin[1] * 0.95f, skin[2] * 0.95f, MeshRock);
        if (closeBy)
            for (int k = 0; k < 5; k++)
                for (int s2 = -1; s2 <= 1; s2 += 2)
                {
                    float y = 4.0f + k * 0.38f;
                    seg(at2(s2 * 0.1f, y, 1.42f), at2(s2 * 0.95f, y - 0.2f, 1.05f), 0.13f, 0.13f, bone[0], bone[1], bone[2], MeshCapsule);
                }
        part(at2(0.6f, 3.8f, 1.35f), V(0.5f, 0.4f, 0.06f), 0.85f, 0.85f, 0.8f, MeshCube);
        for (int k = 0; k < 6; k++)
        {
            Vec base = at2(0, 3.8f + k * 0.45f, -0.6f + k * 0.12f);
            seg(base, Add(base, Add(Mul(f, -0.9f), V(0, 0.6f, 0))), 0.25f - k * 0.02f, 0.25f - k * 0.02f, bone[0], bone[1], bone[2], MeshTaper);
        }
        Vec head = at2(0, 7.4f, 1.3f);
        Dynamic(b, Orient(r, u, f, head, V(1.2f, 1.6f, 1.5f)), skin[0] * 0.95f, skin[1] * 0.9f, skin[2] * 0.9f, MeshSphere);
        Dynamic(b, Orient(r, u, f, Add(head, V(0, -0.5f, 0.45f)), V(0.9f, 0.6f, 0.8f)), skin[0] * 0.9f, skin[1] * 0.85f, skin[2] * 0.85f, MeshSphere);
        for (int k = 0; k < 3; k++)
        {
            Vec c0 = Add(head, V(0, 0.75f, -0.4f + k * 0.35f));
            glow(Dynamic(b, Orient(r, u, f, c0, V(0.1f + (k == 1) * 0.08f, 0.5f, 0.45f)), 1.0f, 0.85f, 0.65f, MeshCube), 1.0f);
            glow(Dynamic(b, Segment(c0, Add(c0, V((k - 1) * 0.35f, -0.35f, 0.2f)), 0.05f, 0.05f, r), 1.0f, 0.8f, 0.6f, MeshCylinder), 0.8f);
        }
        for (int s2 = -1; s2 <= 1; s2 += 2) glow(Dynamic(b, Place(Add(head, Add(Mul(r, s2 * 0.28f), Mul(f, 0.68f))), V(0.12f, 0.08f, 0.08f)), 0.95f, 0.92f, 0.85f, MeshSphere), 0.7f);
        part(Add(head, Mad(V(0, -0.55f, 0), f, 0.7f)), V(0.8f, 0.3f, 0.35f), 0.08f, 0.01f, 0.01f, MeshRounded);
        for (int k = 0; k < 6; k++)
        {
            float x = (k - 2.5f) * 0.12f;
            seg(Add(head, Add(Mul(r, x), Add(Mul(f, 0.78f), V(0, -0.42f, 0)))), Add(head, Add(Mul(r, x * 0.9f), Add(Mul(f, 0.8f), V(0, -0.72f, 0)))), 0.06f, 0.06f, bone[0], bone[1], bone[2], MeshTaper);
        }
        for (int s2 = -1; s2 <= 1; s2 += 2)
        {
            Vec shoulder = at2(s2 * 1.6f, 6.0f, 0.6f);
            Vec hand = s2 > 0 ? (raise > 0 ? at2(2.2f, 8.5f - raise * 6, 2.5f + raise * 2) : at2(2.4f, 1.4f, 2.6f + Sin(t * 1.5f) * 0.4f)) : at2(-2.4f, 1.2f, 2.2f + Sin(t * 1.5f + 1) * 0.4f);
            if (raise == 0) hand = Mad(hand, f, -s2 * step);
            Vec elbow = Add(Mul(Add(shoulder, hand), 0.5f), Mul(r, s2 * 1.2f));
            seg(shoulder, elbow, 0.7f, 0.7f, skin[0], skin[1], skin[2], MeshCapsule);
            seg(elbow, hand, 0.5f, 0.5f, skin[0] * 0.95f, skin[1] * 0.95f, skin[2] * 0.95f, MeshCapsule);
            part(elbow, V(0.55f, 0.55f, 0.55f), bone[0], bone[1], bone[2], MeshSphere);
            Vec fore = Normalize(Sub(hand, elbow));
            seg(Mad(elbow, fore, 0.3f), Add(Mad(hand, fore, 1.4f), Mul(r, s2 * 0.2f)), 0.18f, 0.35f, bone[0], bone[1], bone[2], MeshTaper);
            for (int c = -1; c <= 1; c++) seg(hand, Add(hand, Add(Mul(fore, 0.9f), Mul(r, c * 0.3f))), 0.12f, 0.12f, 0.15f, 0.13f, 0.12f, MeshTaper);
            Vec cuff = Mad(hand, fore, -0.6f);
            metal(Dynamic(b, Segment(Mad(cuff, fore, -0.2f), Mad(cuff, fore, 0.2f), 0.7f, 0.7f, r), iron[0], iron[1], iron[2], MeshCylinder));
            for (int k = 0; k < 5; k++)
            {
                Vec link = Add(cuff, V(Sin(t * 2 + k + s2) * 0.1f, -0.35f - k * 0.28f, 0));
                metal(Dynamic(b, Orient(k % 2 ? r : f, u, k % 2 ? f : r, link, V(0.2f, 0.3f, 0.06f)), iron[0], iron[1], iron[2], MeshRounded));
            }
        }
        for (int k = 0; k < 3; k++)
        {
            if (o.Weak[k] <= 0) continue;
            float pulse = 0.5f + 0.5f * Sin(t * 4 + k * 2);
            glow(wet(Dynamic(b, Place(Add(o.Aux[k], V(0, rise, 0)), V(1.0f + pulse * 0.12f, 1.0f, 1.0f)), 1.0f, 0.62f, 0.25f, MeshSphere)), 0.4f + pulse * 0.4f);
            for (int v = 0; v < 3; v++) Dynamic(b, Segment(Add(o.Aux[k], V(0, rise, 0)), Add(o.Aux[k], V(Cos(v * 2.1f) * 0.9f, rise - 0.4f, Sin(v * 2.1f) * 0.9f)), 0.06f, 0.06f, r), 0.4f, 0.1f, 0.18f, MeshTaper);
        }
        if (o.T[7] > 0 || o.Dead)
        {
            const Vec anchors[4] = { V(-14, LabFloor + 1.2f, 252), V(14, LabFloor + 1.2f, 252), V(-14, LabFloor + 1.2f, 274), V(14, LabFloor + 1.2f, 274) };
            for (int k = 0; k < 4; k++) metal(Dynamic(b, Segment(anchors[k], at2(k % 2 ? 1.2f : -1.2f, 4.0f, k / 2 ? -0.5f : 0.8f), 0.18f, 0.18f, r), 0.25f, 0.25f, 0.26f, MeshCylinder));
        }
        if (o.T[3] > 0) for (int k = 0; k < 3; k++) Spawn(b, ParticleSmoke, V(o.P.X + b.Rng.Range(-2, 2), LabFloor + 0.2f, o.P.Z + b.Rng.Range(-2, 2)), V(0, 1, 0), 0.3f, 0.3f, 0.3f, 1.0f, 1.0f);
        break;
    }
    case BossHound:
    {
        int state = static_cast<int>(o.Aux[3].X);
        float crouch = state == 1 || o.Windup > 1 ? 0.8f : state == 3 ? 0.5f : 0.0f;
        float speed = state == 2 ? 0 : o.TravelSpeed;
        float jaw = state == 2 ? 1.0f : state == 3 ? 0.6f + 0.3f * Sin(b.Time * 6) : 0.35f;
        float sc = 1.32f;
        float low = crouch * 0.7f * sc;
        DrawCanine(b, Add(o.P, V(0, -sink * 2, 0)), o.Facing, sc, o.Gait * 0.5f, speed, crouch, jaw, true, closeBy, 0);
        for (int side = -1; side <= 1; side += 2)
        {
            metal(part(at(side * 0.86f, 2.75f - low, 1.45f), V(0.45f, 1.15f, 1.55f), 0.2f, 0.22f, 0.25f, MeshRounded));
            part(at(side * 0.92f, 2.85f - low, 1.55f), V(0.48f, 0.16f, 0.85f), 0.88f, 0.64f, 0.12f, MeshCube);
            Vec pod = at(side * 0.48f, 3.45f - low * 0.8f, 0.35f);
            metal(part(pod, V(0.48f, 0.62f, 0.92f), 0.18f, 0.2f, 0.22f, MeshCylinder));
            glow(part(Add(pod, V(0, 0.34f, 0)), V(0.34f, 0.12f, 0.34f), 1.0f, 0.48f, 0.12f, MeshCylinder), 0.75f + 0.35f * Sin(t * 7 + side));
        }
        metal(part(at(0, 3.82f - low * 1.4f, 3.55f), V(0.88f, 0.36f, 1.05f), 0.22f, 0.24f, 0.27f, MeshRounded));
        metal(seg(at(0, 3.72f - low * 1.4f, 3.9f), at(0, 3.55f - low * 1.4f, 4.55f), 0.34f, 0.24f, 0.32f, 0.34f, 0.38f, MeshTaper));
        if (state == 3 && closeBy && b.Rng.Unit() < b.Dt * 6)
        {
            Particle* p = Spawn(b, ParticleSmoke, Add(o.P, Add(Mul(o.Facing, 4.2f), V(0, 2.0f, 0))), Add(Mul(o.Facing, 0.9f), V(0, 0.5f, 0)), 0.8f, 0.8f, 0.8f, 0.38f, 0.85f);
            if (p) p->Drag = 1.2f;
        }
        break;
    }
    case BossDrowned:
    {
        const FpsState& s = *b.Fps;
        (void)s;
        const float skin[3] = { 0.25f, 0.34f, 0.36f }, kelp[3] = { 0.09f, 0.17f, 0.12f }, rust[3] = { 0.34f, 0.21f, 0.13f }, brass[3] = { 0.56f, 0.44f, 0.2f }, iron[3] = { 0.2f, 0.22f, 0.24f };
        float walk = swing * 0.72f;
        float slam = o.Windup > 0 ? Clamp(1.0f - o.Windup / 1.85f, 0.0f, 1.0f) : (o.T[1] > 0 ? Clamp(1.0f - o.T[1] / 0.85f, 0.0f, 1.0f) : 0.0f);
        for (int s2 = -1; s2 <= 1; s2 += 2)
        {
            float up = Max(0.0f, lift * s2) * 0.45f;
            Vec hip = at(s2 * 0.68f, 1.85f, -0.08f);
            Vec knee = at(s2 * 0.76f, 1.02f + up * 0.6f, 0.24f + s2 * walk * 0.55f);
            Vec ankle = at(s2 * 0.78f, 0.22f + up, s2 * walk);
            wet(seg(hip, knee, 0.68f, 0.68f, skin[0], skin[1], skin[2], MeshCapsule));
            wet(seg(knee, ankle, 0.56f, 0.56f, kelp[0] * 1.4f, kelp[1] * 1.4f, kelp[2] * 1.4f, MeshCapsule));
            metal(part(Add(ankle, Mul(f, 0.18f)), V(0.68f, 0.38f, 1.05f), iron[0], iron[1], iron[2], MeshRounded));
        }
        Vec torso = at(0, 2.55f, 0.08f);
        wet(part(at(0, 1.95f, 0), V(1.85f, 1.15f, 1.45f), skin[0], skin[1], skin[2], MeshRock));
        wet(part(torso, V(2.45f, 1.65f, 1.68f), skin[0] * 0.96f, skin[1], skin[2], MeshRock));
        for (int k = 0; k < 5; ++k)
            wet(part(at((k % 2 ? 0.85f : -0.85f), 2.1f + k * 0.26f, 0.35f - k * 0.14f), V(0.65f, 0.35f, 0.55f), kelp[0], kelp[1], kelp[2], MeshRock));
        Vec rotorC = at(0, 2.55f, 0.62f);
        metal(Dynamic(b, Segment(Mad(rotorC, f, -0.35f), Mad(rotorC, f, 0.32f), 1.95f, 1.95f, r), rust[0], rust[1], rust[2], MeshCylinder));
        glow(Dynamic(b, Place(Mad(rotorC, f, 0.22f), V(0.72f, 0.72f, 0.32f)), 0.18f, 0.85f, 0.98f, MeshSphere), o.Phase >= 1 ? 1.15f : 0.75f);
        float spin = t * (o.Phase >= 1 ? 5.2f : 2.8f);
        for (int bl = 0; bl < 8; ++bl)
        {
            float ang = spin + bl * (2 * Pi / 8);
            Vec tip = Add(Mad(rotorC, f, 0.26f), Add(Mul(r, Cos(ang) * 1.12f), V(0, Sin(ang) * 1.12f, 0)));
            metal(seg(Mad(rotorC, f, 0.2f), tip, 0.18f, 0.08f, iron[0] * 1.3f, iron[1] * 1.3f, iron[2] * 1.3f, MeshCube));
        }
        for (int k = 0; k < 3; ++k)
        {
            if (o.Weak[k] <= 0)
            {
                metal(Dynamic(b, Place(o.Aux[k], V(0.45f, 0.45f, 0.45f)), 0.12f, 0.12f, 0.13f, MeshRock));
                continue;
            }
            float pulse = 0.55f + 0.45f * Sin(t * 8 + k * 2.1f);
            metal(Dynamic(b, Place(o.Aux[k], V(0.62f, 0.88f, 0.62f)), brass[0], brass[1], brass[2], MeshCylinder));
            glow(Dynamic(b, Place(o.Aux[k], V(0.52f + pulse * 0.08f, 0.64f, 0.52f + pulse * 0.08f)), 0.22f, 0.88f, 1.0f, MeshCylinder), 0.7f + pulse * 0.5f);
            seg(o.Aux[k], torso, 0.09f, 0.09f, rust[0], rust[1], rust[2], MeshCylinder);
        }
        Vec head = at(0, 4.05f, 0.34f);
        metal(part(Add(head, V(0, -0.38f, 0)), V(1.05f, 0.26f, 1.05f), brass[0], brass[1], brass[2], MeshCylinder));
        metal(Dynamic(b, Orient(r, u, f, head, V(0.96f, 1.02f, 0.96f)), brass[0], brass[1], brass[2], MeshSphere));
        part(Add(head, Mul(f, 0.42f)), V(0.54f, 0.46f, 0.18f), 0.05f, 0.08f, 0.1f, MeshCylinder);
        for (int e = -1; e <= 1; e += 2)
            glow(Dynamic(b, Place(Add(head, Add(Mul(f, 0.46f), Add(Mul(r, e * 0.14f), V(0, 0.04f, 0)))), V(0.11f, 0.09f, 0.07f)), 0.25f, 0.95f, 1.0f, MeshSphere), 1.1f);
        Vec shL = at(-1.32f, 3.35f, 0.12f), elL = at(-1.75f, 2.35f, 0.55f), hdL = at(-1.62f, 1.45f, 1.25f + walk * 0.7f);
        wet(seg(shL, elL, 0.56f, 0.56f, skin[0], skin[1], skin[2], MeshCapsule));
        wet(seg(elL, hdL, 0.48f, 0.48f, kelp[0] * 1.5f, kelp[1] * 1.5f, kelp[2] * 1.5f, MeshCapsule));
        for (int c = -1; c <= 1; c += 2)
            wet(seg(hdL, Add(hdL, Add(Mul(f, 0.85f), Add(Mul(r, c * 0.26f), V(0, -0.25f, 0)))), 0.22f, 0.16f, rust[0], rust[1], rust[2], MeshTaper));
        Vec shR = at(1.35f, 3.4f, 0.15f);
        Vec hdR = slam < 0.65f ? LerpVec(at(1.65f, 1.55f, 0.95f), at(1.45f, 4.85f, 0.45f), slam / 0.65f)
                               : LerpVec(at(1.45f, 4.85f, 0.45f), at(0.75f, 0.75f, 2.35f), (slam - 0.65f) / 0.35f);
        if (slam <= 0.001f) hdR = Mad(hdR, f, -walk * 0.75f);
        Vec elR = Add(Mul(Add(shR, hdR), 0.5f), Add(Mul(r, 0.42f), V(0, -0.12f, 0)));
        wet(seg(shR, elR, 0.62f, 0.62f, skin[0], skin[1], skin[2], MeshCapsule));
        wet(seg(elR, hdR, 0.56f, 0.56f, skin[0], skin[1], skin[2], MeshCapsule));
        Vec anchorTip = Add(hdR, Add(Mul(f, 1.45f), V(0, -1.05f, 0)));
        Vec shankDir = Normalize(Sub(anchorTip, hdR));
        metal(seg(Mad(hdR, shankDir, -0.45f), anchorTip, 0.22f, 0.22f, rust[0], rust[1], rust[2], MeshCylinder));
        metal(part(Mad(hdR, shankDir, 0.15f), V(1.35f, 0.16f, 0.16f), rust[0], rust[1], rust[2], MeshCylinder));
        for (int fl = -1; fl <= 1; fl += 2)
        {
            Vec fluke = Add(anchorTip, Add(Mul(r, fl * 0.92f), Mul(shankDir, -0.55f)));
            metal(seg(anchorTip, fluke, 0.24f, 0.18f, rust[0], rust[1], rust[2], MeshTaper));
        }
        for (int lk = 0; lk < 5; ++lk)
        {
            Vec lp = LerpVec(shR, hdR, lk / 4.0f);
            metal(part(lp, V(0.34f, 0.22f, 0.34f), iron[0], iron[1], iron[2], MeshRounded));
        }
        break;
    }
    case BossZero:
    {
        const FpsState& s = *b.Fps;
        for (int k = 0; k < 2; k++)
        {
            bool hacked = (s.TurretMask & (1 << k)) != 0;
            Vec tur = V(k ? 18.5f : -18.5f, VaultFloor + 8, 376);
            Vec aimAt = hacked ? Add(o.P, V(0, 2.8f, 0)) : b.Eye;
            Vec aimDir = Normalize(Sub(aimAt, tur));
            metal(Dynamic(b, Place(tur, V(1.15f, 0.85f, 1.15f)), 0.2f, 0.22f, 0.25f, MeshRounded));
            metal(Dynamic(b, Segment(tur, Add(tur, Mul(aimDir, 1.55f)), 0.16f, 0.16f, r), 0.12f, 0.14f, 0.16f, MeshCylinder));
            glow(Dynamic(b, Place(Add(tur, V(0, -0.46f, 0)), V(0.45f, 0.14f, 0.45f)), hacked ? 0.18f : 1.0f, hacked ? 0.92f : 0.15f, hacked ? 1.0f : 0.1f, MeshCylinder), 1.15f);
        }
        if (o.Phase == 0)
        {
            SetItem(part(at(0, 3.5f, 0), V(5.0f, 7.0f, 5.0f), 0.15f, 0.4f, 0.35f, MeshCylinder), 0, 0, 0.18f);
            Vec body = at(0, 3.6f, 0);
            part(Add(body, V(0, 0.9f, 0)), V(0.45f, 0.55f, 0.5f), 0.45f, 0.44f, 0.4f, MeshSphere);
            seg(Add(body, V(0, 0.6f, 0)), Add(body, V(0, -0.5f, 0)), 0.7f, 0.45f, 0.82f, 0.82f, 0.8f, MeshCapsule);
            for (int s2 = -1; s2 <= 1; s2 += 2)
            {
                seg(Add(body, Add(Mul(r, s2 * 0.35f), V(0, 0.5f, 0))), Add(body, Add(Mul(r, s2 * 0.5f), V(0, -0.5f, 0.1f))), 0.16f, 0.16f, 0.45f, 0.44f, 0.4f, MeshCapsule);
                seg(Add(body, Add(Mul(r, s2 * 0.18f), V(0, -0.5f, 0))), Add(body, Add(Mul(r, s2 * 0.22f), V(0, -1.8f, 0.1f))), 0.2f, 0.2f, 0.45f, 0.44f, 0.4f, MeshCapsule);
            }
            for (int k = 0; k < 5; k++) seg(at(Cos(k * 1.26f) * 0.4f, 6.9f, Sin(k * 1.26f) * 0.4f), Add(body, Add(Mul(r, (k - 2) * 0.15f), V(0, 0.3f - (k % 2) * 0.4f, 0))), 0.05f, 0.05f, 0.2f, 0.22f, 0.24f, MeshCylinder);
            part(at(0, 7.2f, 0), V(5.6f, 0.6f, 5.6f), 0.25f, 0.27f, 0.28f, MeshCylinder);
            for (int k = 0; k < 2; k++)
            {
                float a2 = t * 3 + k * Pi;
                glow(part(at(Cos(a2) * 1.8f, 7.6f, Sin(a2) * 1.8f), V(0.35f, 0.3f, 0.35f), 1, 0.1f, 0.08f, MeshSphere), 0.6f + 0.4f * Sin(t * 12));
            }
            for (int k = 0; k < 4; k++)
            {
                float a2 = k * 1.571f + 0.3f;
                Vec c = at(Cos(a2) * 7.0f, 0.6f, Sin(a2) * 7.0f);
                metal(part(c, V(1.4f, 1.2f, 0.8f), 0.18f, 0.19f, 0.2f, MeshRounded));
                glow(part(Add(c, V(0, 0.45f, 0)), V(1.1f, 0.5f, 0.82f), 0.25f, 0.75f, 0.9f, MeshCube), 0.5f + 0.2f * Sin(t * 5 + k));
            }
            for (int k = 0; k < 4; k++)
            {
                if (o.Weak[k] <= 0) { part(o.Aux[k], V(0.6f, 0.4f, 0.6f), 0.1f, 0.1f, 0.1f, MeshRock); continue; }
                SetItem(Dynamic(b, Segment(V(o.Aux[k].X, VaultFloor, o.Aux[k].Z), Add(o.Aux[k], V(0, 2.5f, 0)), 0.5f, 0.5f, r), 0.3f, 0.7f, 1.0f, MeshCylinder), 0, 0, 0.6f + 0.3f * Sin(t * 6 + k));
            }
        }
        else
        {
            float pulse = 0.5f + 0.5f * Sin(t * 7);
            const float flesh[3] = { 0.45f, 0.3f, 0.3f }, coat[3] = { 0.78f, 0.78f, 0.74f }, skin[3] = { 0.55f, 0.5f, 0.45f }, bone[3] = { 0.8f, 0.76f, 0.64f };
            wet(part(at(0, 1.4f, 0), V(4.2f, 2.6f, 3.8f), flesh[0], flesh[1], flesh[2], MeshRock));
            wet(part(at(0.5f, 2.4f, -0.4f), V(3.0f, 2.0f, 2.8f), flesh[0] * 0.85f, flesh[1] * 0.8f, flesh[2] * 0.85f, MeshRock));
            part(at(0, 3.2f, 0.1f), V(1.6f, 1.8f, 1.2f), coat[0], coat[1], coat[2], MeshCylinder);
            for (int k = 0; k < 7; k++) seg(at(-0.7f + k * 0.23f, 2.5f, 0.55f), at(-0.7f + k * 0.23f + Sin(t * 2 + k) * 0.05f, 1.6f - (k % 3) * 0.25f, 0.7f), 0.3f, 0.04f, coat[0] * 0.85f, coat[1] * 0.85f, coat[2] * 0.82f, MeshTaper);
            part(at(0, 3.0f, 0.62f), V(0.9f, 1.0f, 0.3f), 0.1f, 0.01f, 0.02f, MeshSphere);
            glow(wet(part(at(0, 3.4f, 0.95f), V(0.9f + pulse * 0.15f, 0.9f + pulse * 0.15f, 0.6f), 1.0f, 0.2f, 0.2f, MeshSphere)), 0.4f + pulse * 0.5f);
            for (int k = 0; k < 4; k++)
                for (int s2 = -1; s2 <= 1; s2 += 2)
                {
                    float y = 2.8f + k * 0.28f;
                    seg(at(s2 * 0.25f, y, 0.75f), at(s2 * (0.85f + k * 0.04f), y + 0.15f, 1.15f), 0.1f, 0.1f, bone[0], bone[1], bone[2], MeshTaper);
                }
            Vec head = at(0, 4.6f, 0.25f);
            part(Add(head, V(0, -0.45f, 0)), V(0.4f, 0.4f, 0.4f), skin[0], skin[1], skin[2], MeshCylinder);
            Dynamic(b, Orient(r, u, f, head, V(0.62f, 0.75f, 0.68f)), skin[0], skin[1], skin[2], MeshSphere);
            wet(Dynamic(b, Orient(r, u, f, Add(head, Add(Mul(r, 0.15f), Mul(f, 0.15f))), V(0.4f, 0.65f, 0.5f)), 0.55f, 0.15f, 0.14f, MeshRock));
            for (int k = 0; k < 4; k++) glow(Dynamic(b, Place(Add(head, Add(Mul(r, 0.12f + (k % 2) * 0.12f), Add(Mul(f, 0.33f), V(0, 0.15f - (k / 2) * 0.22f, 0)))), V(0.07f, 0.07f, 0.05f)), 0.75f, 1.0f, 0.4f, MeshSphere), 0.9f);
            Dynamic(b, Place(Add(head, Add(Mul(r, -0.14f), Add(Mul(f, 0.31f), V(0, 0.06f, 0)))), V(0.07f, 0.05f, 0.04f)), 0.85f, 0.85f, 0.8f, MeshSphere);
            Dynamic(b, Orient(r, u, f, Add(head, Add(Mul(r, -0.15f), Add(Mul(f, 0.24f), V(0, 0.18f, 0)))), V(0.24f, 0.06f, 0.12f)), 0.1f, 0.12f, 0.12f, MeshRounded);
            for (int k = 0; k < 7; k++)
            {
                float a2 = k * 0.9f - 2.7f;
                Vec base = Add(head, V(Sin(a2) * 0.28f, 0.28f, Cos(a2) * 0.25f - 0.05f));
                seg(base, Add(base, V(Sin(a2) * 0.25f, 0.45f + (k % 2) * 0.25f, Cos(a2) * 0.1f - 0.1f)), 0.08f, 0.08f, bone[0], bone[1], bone[2], MeshTaper);
            }
            seg(at(0.55f, 3.9f, 0.1f), at(0.9f, 3.0f, 0.55f), 0.2f, 0.2f, coat[0], coat[1], coat[2], MeshCapsule);
            seg(at(0.9f, 3.0f, 0.55f), at(0.95f, 2.4f, 1.1f), 0.15f, 0.15f, skin[0], skin[1], skin[2], MeshCapsule);
            Vec claw0 = at(-0.6f, 3.9f, 0.1f), claw1 = at(-1.8f, 3.5f, 0.9f), claw2 = at(-2.4f, 2.2f, 1.9f + Sin(t * 1.4f) * 0.3f);
            wet(seg(claw0, claw1, 0.55f, 0.55f, flesh[0], flesh[1], flesh[2], MeshCapsule));
            wet(seg(claw1, claw2, 0.42f, 0.42f, flesh[0] * 0.9f, flesh[1] * 0.85f, flesh[2] * 0.85f, MeshCapsule));
            for (int c = -1; c <= 1; c++) seg(claw2, Add(claw2, Add(Mul(f, 1.0f), Add(Mul(r, c * 0.3f), V(0, -0.4f, 0)))), 0.14f, 0.14f, bone[0], bone[1], bone[2], MeshTaper);
            for (int k = 0; k < 8; k++)
            {
                float a2 = k * 0.78f + Sin(t * 1.5f + k) * 0.5f;
                Vec base = at(Cos(a2) * 1.4f, 1.6f, Sin(a2) * 1.4f);
                Vec mid = Add(base, V(Cos(a2) * 2.5f, 1.5f + Sin(t * 2.5f + k), Sin(a2) * 2.5f));
                Vec tip = Add(mid, V(Cos(a2 + 0.6f) * 2.5f, -2.0f + Sin(t * 3 + k) * 0.8f, Sin(a2 + 0.6f) * 2.5f));
                wet(Dynamic(b, Segment(base, mid, 0.45f, 0.45f, r), 0.5f, 0.32f, 0.32f, MeshTaper));
                wet(Dynamic(b, Segment(mid, tip, 0.28f, 0.28f, r), 0.42f, 0.24f, 0.26f, MeshTaper));
                Dynamic(b, Segment(tip, Add(tip, Add(Mul(Normalize(Sub(tip, mid)), 0.35f), V(0, -0.25f, 0))), 0.08f, 0.08f, r), bone[0], bone[1], bone[2], MeshTaper);
            }
            if (o.T[3] > 0)
            {
                Vec from = at(-1.0f, 3.0f, 1.0f), to = Add(b.Player.Feet, V(0, 0.8f, 0));
                wet(Dynamic(b, Segment(from, Mul(Add(from, to), 0.5f), 0.4f, 0.4f, r), 0.55f, 0.48f, 0.44f, MeshTaper));
                wet(Dynamic(b, Segment(Mul(Add(from, to), 0.5f), to, 0.28f, 0.28f, r), 0.55f, 0.48f, 0.44f, MeshTaper));
            }
            if (o.Phase >= 2)
            {
                float safe = Lerp(18.0f, 8.0f, Clamp(o.T[6] / 40, 0, 1));
                for (int k = 0; k < 32; k++) { float a2 = k * (2 * Pi / 32); SetItem(Dynamic(b, Place(V(o.P.X + Cos(a2) * safe, VaultFloor + 0.1f, o.P.Z + Sin(a2) * safe), V(0.4f, 0.05f, 0.4f)), 1, 0.15f, 0.1f, MeshCylinder), 0, 0, 0.9f); }
            }
        }
        part(at(0, 0.2f, 0), V(7, 0.4f, 7), 0.15f, 0.16f, 0.17f, MeshCylinder);
        break;
    }
    }
    if (o.Type == BossVulcan && o.T[5] > 0)
        for (int k = 0; k < 16; k++) { float a2 = k * (2 * Pi / 16); SetItem(Dynamic(b, Place(Add(o.P, V(Cos(a2) * 2.5f, 0.08f, Sin(a2) * 2.5f)), V(0.3f, 0.04f, 0.3f)), 1, 0.2f, 0.1f, MeshCylinder), 0, 0, 0.9f); }
}

void DrawStory(Bench& b)
{
    FpsState& s = *b.Fps;
    DrawStoryTank(b);
    DrawObjectives(b);
    for (int k = 0; k < IslandFireCount; k++)
    {
        Vec p = IslandFires[k];
        float d = Length(Sub(p, b.Eye));
        if (d > 70) continue;
        float flicker = 0.75f + 0.15f * Sin(b.Time * 11 + k * 3.1f) + 0.1f * Sin(b.Time * 23 + k);
        if (d < 50) FrameLight(b, Add(p, V(0, 0.6f, 0)), 11, 1.0f, 0.52f, 0.18f, 2.6f * flicker);
        if (b.Rng.Unit() < b.Dt * 22)
        {
            Particle* f = Spawn(b, ParticleFire, Add(p, V(b.Rng.Range(-0.18f, 0.18f), 0, b.Rng.Range(-0.18f, 0.18f))), V(b.Rng.Range(-0.15f, 0.15f), b.Rng.Range(1.0f, 1.8f), b.Rng.Range(-0.15f, 0.15f)), 1, 0.6f, 0.25f, b.Rng.Range(0.35f, 0.6f), b.Rng.Range(0.35f, 0.6f));
            if (f) f->Drag = 1.2f;
        }
        if (b.Rng.Unit() < b.Dt * 3)
        {
            Particle* smoke = Spawn(b, ParticleSmoke, Add(p, V(0, 0.8f, 0)), V(b.Rng.Range(-0.2f, 0.2f), 1.4f, b.Rng.Range(-0.2f, 0.2f)), 0.1f, 0.1f, 0.1f, 0.8f, 3.5f);
            if (smoke) smoke->Drag = 0.5f;
        }
    }
    for (int k = 0; k < IslandBulbCount; k++)
    {
        Vec p = IslandBulbs[k];
        float d = Length(Sub(p, b.Eye));
        if (d > 34) continue;
        float flicker = (k % 5 == 0) ? (Sin(b.Time * 17 + k) > -0.3f ? 1.0f : 0.15f) : 0.92f + 0.08f * Sin(b.Time * 41 + k);
        FrameLight(b, p, 8, 1.0f, 0.78f, 0.48f, 1.7f * flicker);
    }
    for (const BossState& o : s.Bosses)
        if (o.MaxHp > 0 && (!o.Dead || o.T[0] < 6) && DistanceXZ(o.P, b.Eye) < 95)
        {
            DrawBoss(b, o);
            DrawSignature(b, o);
        }
    for (int k = 0; k < 24; k++)
    {
        const FpsState::AcidPool& a = s.Acids[k];
        if (a.Life <= 0 || DistanceXZ(a.P, b.Eye) > 80) continue;
        float fade = Clamp(a.Life / 1.5f, 0, 1);
        if (a.Kind == 2) continue;
        if (a.Kind == 3)
        {
            float pulse = 0.8f + 0.2f * Sin(b.Time * 14 + k);
            SetItem(Dynamic(b, Place(Add(a.P, V(0, 0.02f, 0)), V(a.Radius * 2.0f * fade, 0.025f, a.Radius * 1.9f * fade)), 0.95f, 0.32f, 0.06f, MeshRock), 0, 0, 0.85f * pulse);
            SetItem(Dynamic(b, Place(Add(a.P, V(0, 0.032f, 0)), V(a.Radius * 1.15f * fade, 0.02f, a.Radius * 1.1f * fade)), 1.0f, 0.78f, 0.28f, MeshCylinder), 0, 0, 1.35f * pulse);
            if (DistanceXZ(a.P, b.Eye) < 42) FrameLight(b, Add(a.P, V(0, 0.55f, 0)), 9.5f, 1.0f, 0.48f, 0.12f, 2.2f * fade * pulse);
            if (b.Rng.Unit() < b.Dt * 18)
                Spawn(b, ParticleEmber, Add(a.P, V(b.Rng.Range(-a.Radius * 0.7f, a.Radius * 0.7f), 0.12f, b.Rng.Range(-a.Radius * 0.7f, a.Radius * 0.7f))), V(b.Rng.Range(-0.5f, 0.5f), b.Rng.Range(1.4f, 3.2f), b.Rng.Range(-0.5f, 0.5f)), 1.0f, 0.6f, 0.18f, 0.04f, 0.9f);
            continue;
        }
        SetItem(Dynamic(b, Place(Add(a.P, V(0, 0.015f, 0)), V(a.Radius * 2 * fade, 0.02f, a.Radius * 1.8f * fade)), 0.3f, 0.75f, 0.15f, MeshRock), 0, 0, 0.45f);
    }
    for (int k = 0; k < 6; k++)
    {
        const FpsState::ShockRing& r = s.Rings[k];
        if (r.Life <= 0) continue;
        if (r.Speed <= 0)
        {
            float wr = r.Radius > 0.5f ? r.Radius : 4.5f;
            float blink = 0.5f + 0.5f * Sin(b.Time * 18);
            for (int n = 0; n < 16; n++) { float a2 = n * (2 * Pi / 16); SetItem(Dynamic(b, Place(Add(r.P, V(Cos(a2) * wr, 0.05f, Sin(a2) * wr)), V(0.35f, 0.04f, 0.35f)), 1, 0.15f, 0.1f, MeshCylinder), 0, 0, blink); }
            SetItem(Dynamic(b, Place(Add(r.P, V(0, 0.05f, 0)), V(0.45f, 0.04f, 0.45f)), 1, 0.15f, 0.1f, MeshCylinder), 0, 0, blink);
            continue;
        }
        for (int n = 0; n < 40; n++)
        {
            float a2 = n * (2 * Pi / 40);
            Vec p = Add(r.P, V(Cos(a2) * r.Radius, 0.25f, Sin(a2) * r.Radius));
            SetItem(Dynamic(b, Place(p, V(0.55f, 0.5f, 0.55f)), 1.0f, 0.75f, 0.45f, MeshRock), 0, 0, 0.6f);
        }
    }
    for (int k = 0; k < 2; ++k)
    {
        Vec gp = GasTankPos[k];
        if (DistanceXZ(gp, b.Eye) > 110) continue;
        bool blown = (s.DestructMask & (1u << k)) != 0;
        if (!blown)
        {
            DrawItem* cyl = Dynamic(b, Segment(Add(gp, V(0, 0, -1.6f)), Add(gp, V(0, 0, 1.6f)), 1.55f, 1.55f, V(1, 0, 0)), 0.76f, 0.14f, 0.11f, MeshCylinder);
            SetItem(cyl, 1, 2, 1.6f);
            Dynamic(b, Place(Add(gp, V(0, 0.02f, 0)), V(1.62f, 1.58f, 0.42f)), 0.92f, 0.72f, 0.12f, MeshCylinder);
            SetItem(Dynamic(b, Place(Add(gp, V(0, 0.88f, 0)), V(0.26f, 0.22f, 0.26f)), 1.0f, 0.3f, 0.1f, MeshCylinder), 0, 0, 0.8f);
        }
        else
        {
            Surface(Dynamic(b, Place(Add(gp, V(0, -0.35f, 0)), V(1.9f, 0.75f, 2.8f)), 0.1f, 0.09f, 0.08f, MeshRock), MaterialRust, 1.5f);
            if (b.Rng.Unit() < b.Dt * 12)
                Spawn(b, ParticleFire, Add(gp, V(b.Rng.Range(-0.5f, 0.5f), -0.1f, b.Rng.Range(-0.8f, 0.8f))), V(0, b.Rng.Range(1.2f, 2.4f), 0), 1.0f, 0.52f, 0.18f, 0.55f, 0.7f);
        }
    }
    {
        Vec ng = NorthTunnelGatePos();
        if (DistanceXZ(ng, b.Eye) < 130)
        {
            bool open = s.Chapter >= 2;
            for (int side = -1; side <= 1; side += 2)
            {
                float xOff = open ? side * 5.8f : side * 2.55f;
                DrawItem* leaf = Dynamic(b, Place(V(ng.X + xOff, ng.Y + 1.2f, ng.Z), V(5.1f, 5.2f, 0.55f)), 0.22f, 0.24f, 0.26f, MeshCube);
                SetItem(leaf, 1, 2, 1.8f);
                Dynamic(b, Place(V(ng.X + xOff, ng.Y + 0.8f, ng.Z - 0.3f), V(4.6f, 0.48f, 0.05f)), 0.88f, 0.68f, 0.12f, MeshCube);
            }
            if (!open)
                SetItem(Dynamic(b, Place(V(ng.X, ng.Y + 0.8f, ng.Z - 0.34f), V(0.45f, 0.45f, 0.12f)), 1.0f, 0.18f, 0.1f, MeshSphere), 0, 0, 0.7f + 0.3f * Sin(b.Time * 8));
        }
    }
    if (DistanceXZ(V(0, 9, 114), b.Eye) < 175)
    {
        float gy = 9.0f;
        float slide = s.BlastDoorOpen ? 9.6f : 0.0f;
        for (int side = -1; side <= 1; side += 2)
        {
            float lx = side * (5.05f + slide);
            DrawItem* leaf = Dynamic(b, Place(V(lx, gy + 6.1f, 114.0f), V(10.1f, 12.2f, 2.2f)), 0.24f, 0.26f, 0.29f, MeshCube);
            SetItem(leaf, 1, 3, 2.2f);
            for (int rib = 0; rib < 3; ++rib)
                SetItem(Dynamic(b, Place(V(lx, gy + 2.5f + rib * 3.6f, 112.82f), V(9.4f, 0.55f, 0.24f)), 0.16f, 0.18f, 0.2f, MeshCube), 1, 3, 2.0f);
            Dynamic(b, Place(V(lx, gy + 4.3f, 112.85f), V(8.8f, 0.65f, 0.08f)), 0.9f, 0.68f, 0.1f, MeshCube);
        }
        if (!s.BlastDoorOpen)
        {
            float pulse = 0.65f + 0.35f * Sin(b.Time * 7.5f);
            SetItem(Dynamic(b, Place(V(0, gy + 5.2f, 112.78f), V(2.2f, 2.2f, 0.18f)), 1.0f, 0.28f, 0.08f, MeshCylinder), 0, 0, 1.15f * pulse);
            FrameLight(b, V(0, gy + 5.2f, 111.5f), 14.0f, 1.0f, 0.35f, 0.1f, 2.0f * pulse);
        }
    }
    DrawCh2Ch3Props(b);
    if (s.Chapter >= 4 && DistanceXZ(V(0, 9, 152), b.Eye) < 120)
    {
        float cy = s.CraneDropped ? 10.25f : 18.2f;
        DrawItem* cargo = Dynamic(b, Place(V(0, cy, 152.0f), V(4.6f, 2.5f, 2.8f)), 0.72f, 0.48f, 0.1f, MeshCube);
        SetItem(cargo, 1, 2, 1.8f);
        Dynamic(b, Place(V(0, cy, 152.0f), V(4.66f, 0.42f, 2.86f)), 0.14f, 0.15f, 0.16f, MeshCube);
        if (!s.CraneDropped)
        {
            for (int c = 0; c < 4; ++c)
            {
                Vec hook = V(c % 2 ? 1.9f : -1.9f, cy + 1.25f, 152.0f + (c / 2 ? 1.1f : -1.1f));
                Dynamic(b, Segment(hook, V(hook.X, 23.1f, hook.Z), 0.08f, 0.08f, V(1, 0, 0)), 0.25f, 0.26f, 0.28f, MeshCylinder);
            }
        }
    }
    {
        const float crates[4][4] = {
            { -17.8f, -212.0f, 0.2f, 0.85f },
            { -66.0f, -70.0f, 0.95f, 0.72f },
            { -48.0f, 78.0f, 1.0f, 0.38f },
            { 18.0f, 224.2f, 0.25f, 0.92f }
        };
        for (int k = 0; k < 4; ++k)
        {
            Vec cp = V(crates[k][0], Ground(b, crates[k][0], crates[k][1]), crates[k][1]);
            if (DistanceXZ(cp, b.Eye) > 75) continue;
            bool unlocked = (k == 0 && (s.WeaponMask & (1 << WeaponShotgun))) ||
                            (k == 1 && (s.WeaponMask & (1 << WeaponLmg))) ||
                            (k == 2 && s.ThermiteUnlocked) ||
                            (k == 3 && (s.WeaponMask & (1 << WeaponEm)));
            DrawItem* box = Dynamic(b, Place(Add(cp, V(0, 0.34f, 0)), V(1.35f, 0.68f, 0.82f)), 0.18f, 0.22f, 0.17f, MeshRounded);
            SetItem(box, 1, 2, 1.6f);
            if (!unlocked)
            {
                float pulse = 0.65f + 0.35f * Sin(b.Time * 6 + k);
                SetItem(Dynamic(b, Place(Add(cp, V(0, 0.72f, 0)), V(1.1f, 0.08f, 0.45f)), crates[k][2], crates[k][3], 0.95f - crates[k][2] * 0.6f, MeshCube), 0, 0, 1.2f * pulse);
                DrawGroundRing(b, Add(cp, V(0, 0.04f, 0)), 1.55f, 0.15f, V(crates[k][2], crates[k][3], 0.9f));
            }
        }
    }
    for (int k = 0; k < 8; k++)
        if (Rockets[k].Active && Rockets[k].Kind == 1)
        {
            Surface(Dynamic(b, Place(Rockets[k].P, V(1.1f, 0.8f, 1.0f)), 0.45f, 0.43f, 0.4f, MeshRock), MaterialConcrete, 1.5f);
        }
        else if (Rockets[k].Active)
        {
            Vec dir = Normalize(Rockets[k].V);
            Dynamic(b, Segment(Mad(Rockets[k].P, dir, -0.5f), Rockets[k].P, 0.1f, 0.1f, V(dir.Z, 0, -dir.X)), 0.3f, 0.32f, 0.22f, MeshCylinder);
            SetItem(Dynamic(b, Place(Mad(Rockets[k].P, dir, -0.6f), V(0.22f, 0.22f, 0.22f)), 1, 0.6f, 0.2f, MeshSphere), 0, 0, 1);
            FrameLight(b, Rockets[k].P, 6, 1, 0.6f, 0.25f, 1.2f);
        }
    for (int k = 0; k < 32; k++) if (AcidShots[k].Active) SetItem(Dynamic(b, Place(AcidShots[k].P, V(0.35f, 0.35f, 0.35f)), 0.45f, 0.9f, 0.2f, MeshSphere), 0, 0, 0.8f);
    for (int k = 0; k < LiftCount; k++)
    {
        const LiftDef& l = Lifts[k];
        if (DistanceXZ(V(l.X, 0, l.Z), b.Eye) > 60) continue;
        float y = LiftY[k];
        Dynamic(b, Place(V(l.X, y - 0.1f, l.Z), V(3.8f, 0.2f, 3.8f)), 0.3f, 0.3f, 0.32f, MeshCube);
        for (int c = 0; c < 4; c++) Dynamic(b, Place(V(l.X + (c % 2 ? 1.85f : -1.85f), y + 1.4f, l.Z + (c / 2 ? 1.85f : -1.85f)), V(0.1f, 2.8f, 0.1f)), 0.6f, 0.5f, 0.1f, MeshCube);
        Dynamic(b, Place(V(l.X, y + 2.8f, l.Z), V(3.8f, 0.1f, 3.8f)), 0.3f, 0.3f, 0.32f, MeshCube);
        SetItem(Dynamic(b, Place(V(l.X, y + 2.7f, l.Z), V(0.3f, 0.1f, 0.3f)), 1, 0.6f, 0.2f, MeshSphere), 0, 0, 0.9f);
        FrameLight(b, V(l.X, y + 2.4f, l.Z), 8, 1.0f, 0.7f, 0.3f, 1.2f);
    }
    if (b.Eye.X > -100 && b.Eye.X < -24 && b.Eye.Z > -140 && b.Eye.Z < -86)
    {
        if (b.Rng.Unit() < b.Dt * 8)
        {
            Particle* p = Spawn(b, ParticleSmoke, V(b.Eye.X + b.Rng.Range(-25, 25), SwampWater + 0.4f, b.Eye.Z + b.Rng.Range(-25, 25)), V(b.Rng.Range(-0.2f, 0.2f), 0.05f, b.Rng.Range(-0.2f, 0.2f)), 0.42f, 0.46f, 0.42f, 4.0f, 9);
            if (p) p->Drag = 0.1f;
        }
        if (b.Rng.Unit() < b.Dt * 10) Spawn(b, ParticleGlow, V(b.Eye.X + b.Rng.Range(-15, 15), SwampWater + b.Rng.Range(0.5f, 2.5f), b.Eye.Z + b.Rng.Range(-15, 15)), V(b.Rng.Range(-0.3f, 0.3f), b.Rng.Range(-0.1f, 0.2f), b.Rng.Range(-0.3f, 0.3f)), 0.7f, 0.95f, 0.35f, 0.025f, 2.5f);
    }
    for (int k = 0; k < StoryFloodCount; k++)
    {
        Vec p = StoryFloods[k];
        if (Length(Sub(p, b.Eye)) > 70) continue;
        float on = k == 3 ? (Sin(b.Time * 11) + Sin(b.Time * 27) > 0 ? 1.0f : 0.1f) : 1.0f;
        FrameLight(b, Add(p, V(0, -1.5f, 0)), 18, 0.75f, 0.85f, 1.0f, 2.2f * on);
    }
    if (s.Chapter >= 3 && b.Eye.Z > 40 && b.Eye.Z < 180)
    {
        for (int k = 0; k < FactoryFloodCount; k++)
        {
            Vec p = FactoryFloods[k];
            if (Length(Sub(p, b.Eye)) > 75) continue;
            float on = (k == 2 || k == 5) ? (Sin(b.Time * 9 + k) + Sin(b.Time * 23 + k * 2) > 0.2f ? 1.0f : 0.1f) : 1.0f;
            FrameLight(b, Add(p, V(0, -1.5f, 0)), 20, 0.75f, 0.85f, 1.0f, 2.4f * on);
        }
        if (b.Rng.Unit() < b.Dt * 6)
        {
            Particle* smoke = Spawn(b, ParticleSmoke, V(FactoryChimney.X + b.Rng.Range(-0.8f, 0.8f), 9 + 30.5f, FactoryChimney.Z + b.Rng.Range(-0.8f, 0.8f)), V(b.Rng.Range(0.5f, 1.5f), 2.2f, b.Rng.Range(-0.3f, 0.3f)), 0.18f, 0.19f, 0.2f, 3.0f, 9);
            if (smoke) smoke->Drag = 0.2f;
        }
    }
    if (s.Chapter == 4 && Abs(b.Eye.X) < 85 && b.Eye.Z > 50 && b.Eye.Z < 195)
    {
        for (int k = 0; k < 6; k++) FrameLight(b, V(k % 2 ? 22.0f : -22.0f, 22.5f, 126.0f + (k / 2) * 26.0f), 28, 1.0f, 0.84f, 0.58f, 2.3f + 0.2f * Sin(b.Time * 13 + k));
        const FpsState::BossState& o = s.Bosses[BossBrood];
        if (o.Active && !o.Dead) FrameLight(b, Add(o.P, V(0, 4, 3)), 16, 0.7f, 0.9f, 0.3f, 1.9f);
        FrameLight(b, V(56, 15.5f, 78), 16, 0.85f, 0.92f, 1.0f, 1.8f);
    }
    for (int k = 0; k < LabLampCount; k++)
    {
        if (DistanceXZ(LabLamps[k], b.Eye) > 45 || Abs(LabLamps[k].Y - b.Eye.Y) > 20) continue;
        bool red = k >= 6;
        float flicker = red ? 0.6f + 0.4f * Sin(b.Time * 3 + k) : 0.9f + 0.1f * Sin(b.Time * 37 + k * 3);
        FrameLight(b, LabLamps[k], red ? 10.0f : 18.0f, red ? 1.0f : 0.7f, red ? 0.15f : 0.85f, red ? 0.1f : 1.0f, (red ? 1.6f : 2.0f) * flicker);
    }
}

void SetupIslandBench(Bench& b)
{
    FpsState& s = *b.Fps;
    IslandBenchMode = true;
    const float route[PathCount][2] = {
        { 0, -468 }, { 0, -448 }, { 0, -428 }, { 0, -405 }, { 1, -386 }, { 7, -372 }, { 25, -363 }, { 50, -362 }, { 78, -361 }, { 50, -359 },
        { 22, -356 }, { 9, -347 }, { 0, -330 }, { 0, -306 }, { -1, -330 }, { -9, -347 }, { -30, -358 }, { -70, -361 }, { -30, -364 }, { -8, -374 } };
    s.PathTotal = 0;
    for (int i = 0; i < PathCount; i++) s.Path[i] = V(route[i][0], Ground(b, route[i][0], route[i][1]), route[i][1]);
    for (int i = 0; i < PathCount; i++)
    {
        s.PathLengths[i] = DistanceXZ(s.Path[i], s.Path[(i + 1) % PathCount]);
        s.PathTotal += s.PathLengths[i];
    }
    s.Travel = 0;
    s.Pace = 4.8f;
    s.Mission = StepCount;
    s.Chapter = 1;
    b.Player.Playing = true;
    b.Player.IntroTime = 1e4f;
    IslandAfter = 60;
    IslandMatesLanded = true;
    b.Player.Shield = 1e9f;
    b.Player.Feet = s.Path[0];
    s.Eye = Add(s.Path[0], V(0, 1.7f, 0));
    s.Ammo = Weapons[WeaponRifle].Mag;
    s.Reserve = 99999;
    for (int i = 0; i < s.SquadCount; ++i) { s.Bots[i].P = V(s.Path[0].X - 2 + i * 2, s.Path[0].Y, s.Path[0].Z - 3); s.Bots[i].Target = s.Bots[i].P; }
    Random rng = { 4242 };
    for (int side = -1; side <= 1; side += 2)
        for (int k = 0; k < 9; k++)
        {
            float x = side * rng.Range(66, 90), z = -360 + rng.Range(-6, 6);
            int kind = k % 5 == 0 ? 2 : k % 7 == 3 ? 4 : 1;
            if (s.Actors < MaxActors)
                InitUnit(b, s.Bots[s.Actors++], V(x, Ground(b, x, z), z), kind, 20 + static_cast<int>(rng.Next() % 6), 90, 0);
        }
    if (!(b.Config.Flags & FlagDpc)) return;

    const int soldierLooks[] = { LookRifle, LookGunner, LookRifle, LookOfficer, LookRifle };
    const int monsterKinds[] = { 1, 2, 3, 4, 6 };
    for (int side = -1; side <= 1; side += 2)
        for (int stage = 0; stage < 3; ++stage)
        {
            const int soldiers = stage < 2 ? 5 : 0;
            for (int n = 0; n < soldiers + 5 && s.Actors < MaxActors; ++n)
            {
                const bool monster = n >= soldiers;
                for (int trial = 0; trial < 48; ++trial)
                {
                    const float x = side * (rng.Range(9, 29) + (monster ? 3 : 0));
                    const float z = -446 + stage * 38 + rng.Range(-10, 10);
                    const Vec p = V(x, Ground(b, x, z), z);
                    if (p.Y < 0.55f || ActorBlocked(s, p, 0.6f)) continue;
                    bool clear = true;
                    for (int i = 0; i < s.Actors; ++i)
                        if (DistanceXZ(s.Bots[i].P, p) < 1.8f) { clear = false; break; }
                    if (!clear) continue;
                    const int kind = monster ? monsterKinds[n - soldiers] : 0;
                    const int look = monster ? 20 + static_cast<int>(rng.Next() % 6) : soldierLooks[n];
                    InitUnit(b, s.Bots[s.Actors++], p, kind, look, 90, 0);
                    break;
                }
            }
        }
}
