
void DrawGroundRing(Bench& b, Vec center, float radius, float fill, Vec color);

struct Ch23Target
{
    int32_t Bit;
    Vec Pos;
    float Radius;
    int32_t Kind;
};

const Ch23Target Ch23Targets[] = {
    { 4,  {  86.0f,  8.2f, -166.0f }, 2.6f, 0 },
    { 5,  { 158.0f,  8.2f, -162.0f }, 2.6f, 0 },
    { 7,  { -50.0f,  6.45f,-128.0f }, 2.5f, 1 },
    { 8,  { -68.0f,  6.45f,-102.0f }, 2.5f, 1 },
    { 9,  { -74.0f,  6.45f,-122.0f }, 2.5f, 1 },
    { 10, { -220.0f, 6.2f, -125.0f }, 2.6f, 2 },
    { 11, { -220.0f, 6.2f, -101.0f }, 2.6f, 2 },
    { 12, { -40.0f,  7.6f,  -62.0f }, 2.8f, 3 },
    { 13, { -40.0f,  7.6f,  -72.0f }, 2.8f, 3 },
    { 14, {  86.0f,  8.4f,  -52.0f }, 3.4f, 4 },
    { 15, { 146.0f,  8.4f,  -50.0f }, 3.4f, 4 },
    { 16, {  -2.2f,  3.2f,  -46.0f }, 2.4f, 5 },
    { 17, {   2.2f,  3.2f,  -18.0f }, 2.4f, 5 },
    { 18, { -18.0f,  7.5f,   36.0f }, 2.5f, 6 },
    { 19, {  18.0f,  7.5f,   36.0f }, 2.5f, 6 },
};
const int32_t Ch23TargetCount = sizeof(Ch23Targets) / sizeof(Ch23Targets[0]);

void BuildTwoStageRampZ(Bench& b, float x, float w, float z0, float z1, float y0, float y1)
{
    const float steel[3] = { 0.30f, 0.33f, 0.36f };
    float zm = (z0 + z1) * 0.5f, ym = (y0 + y1) * 0.5f;
    float sgn = z1 >= z0 ? 1.0f : -1.0f;
    float a0 = z0, a1 = zm - sgn * 0.55f, b0 = zm + sgn * 0.55f, b1 = z1;
    Surface(IslandBeam(b, V(x, y0 + 0.04f, a0), V(x, ym - 0.04f, a1), w, 0.22f, MeshCube, steel[0], steel[1], steel[2]), MaterialMetal, 1.3f);
    TownSlab(b, V(x, ym - 0.1f, zm), V(w, 0.2f, 1.25f), steel, MaterialMetal, 1.3f, true);
    Surface(IslandBeam(b, V(x, ym + 0.04f, b0), V(x, y1 - 0.04f, b1), w, 0.22f, MeshCube, steel[0], steel[1], steel[2]), MaterialMetal, 1.3f);
    FpsState& s = *b.Fps;
    if (s.RampCount + 2 < MaxRamps)
    {
        s.Ramps[s.RampCount++] = { x - w * 0.5f, x + w * 0.5f, Min(a0, a1), Max(a0, a1), z1 >= z0 ? y0 : ym, z1 >= z0 ? ym : y0 };
        s.Ramps[s.RampCount++] = { x - w * 0.5f, x + w * 0.5f, Min(b0, b1), Max(b0, b1), z1 >= z0 ? ym : y1, z1 >= z0 ? y1 : ym };
    }
}

void BuildTwoStageRampX(Bench& b, float z, float w, float x0, float x1, float y0, float y1)
{
    const float steel[3] = { 0.30f, 0.33f, 0.36f };
    float xm = (x0 + x1) * 0.5f, ym = (y0 + y1) * 0.5f;
    float sgn = x1 >= x0 ? 1.0f : -1.0f;
    float a0 = x0, a1 = xm - sgn * 0.55f, b0 = xm + sgn * 0.55f, b1 = x1;
    int steps = 10;
    float dx = (x1 - x0) / steps;
    for (int k = 0; k < steps; ++k)
    {
        float cx = x0 + (k + 0.5f) * dx;
        float cy = Lerp(y0, y1, (k + 1.0f) / steps);
        float sh = Max(0.24f, cy - y0);
        TownSlab(b, V(cx, y0 + sh * 0.5f, z), V(Abs(dx) + 0.08f, sh, w), steel, MaterialMetal, 1.3f, true);
    }
    (void)a0; (void)a1; (void)b0; (void)b1; (void)xm; (void)ym;
}

void BuildSawmillComplex(Bench& b, Random& rng)
{
    const float conc[3] = { 0.43f, 0.45f, 0.44f }, steel[3] = { 0.24f, 0.27f, 0.30f }, rustTin[3] = { 0.40f, 0.34f, 0.28f };
    const float wood[3] = { 0.38f, 0.26f, 0.16f }, yellow[3] = { 0.86f, 0.64f, 0.12f };
    const float g = 6.8f;
    TownGround = g;

    TownSlab(b, V(-28.0f, g - 0.08f, -213.0f), V(29.0f, 0.16f, 27.0f), conc, MaterialConcrete, 0.9f, true);
    for (int side = -1; side <= 1; side += 2)
    {
        float z = -213.0f + side * 13.0f;
        TownSlab(b, V(-34.0f, g + 3.6f, z), V(16.0f, 7.2f, 0.45f), rustTin, MaterialRust, 1.1f, true);
        TownSlab(b, V(-17.0f, g + 5.6f, z), V(6.0f, 3.2f, 0.45f), rustTin, MaterialRust, 1.1f, true);
    }
    TownSlab(b, V(-42.0f, g + 3.6f, -213.0f), V(0.45f, 7.2f, 26.0f), rustTin, MaterialRust, 1.1f, true);
    TownSlab(b, V(-28.0f, g + 7.35f, -213.0f), V(30.0f, 0.35f, 28.0f), steel, MaterialMetal, 0.9f, false);
    AddRoom(V(-41.5f, g - 0.3f, -225.5f), V(-14.5f, g + 7.1f, -200.5f));
    for (int col = 0; col < 3; ++col)
    {
        float px = -39.0f + col * 11.0f;
        for (int s = -1; s <= 1; s += 2)
            TownSlab(b, V(px, g + 3.6f, -213.0f + s * 11.2f), V(0.5f, 7.2f, 0.5f), yellow, MaterialMetal, 1.2f, true);
        BuildBulb(b, V(px, g + 6.4f, -213.0f), g + 7.15f);
    }
    TownSlab(b, V(-28.0f, g + 3.3f, -221.0f), V(24.0f, 0.24f, 5.6f), steel, MaterialMetal, 1.3f, true);
    TownSlab(b, V(-28.0f, g + 4.1f, -218.25f), V(24.0f, 0.14f, 0.14f), yellow, MaterialMetal, 1.4f, false);
    BuildTwoStageRampZ(b, -26.0f, 3.0f, -208.0f, -218.2f, g, g + 3.4f);

    TownSlab(b, V(-36.4f, g + 0.55f, -214.0f), V(1.8f, 1.1f, 3.6f), wood, MaterialWood, 1.6f, true);
    Glow(Static(b, Place(V(-35.8f, g + 1.18f, -214.0f), V(0.55f, 0.14f, 0.42f)), 0.22f, 0.92f, 0.45f, MeshRounded), 1.3f);
    TownSlab(b, V(-22.0f, g + 0.55f, -206.0f), V(2.0f, 1.1f, 5.0f), steel, MaterialMetal, 1.4f, true);
    SetItem(Static(b, Orient(V(0, 1, 0), V(0, 0, 1), V(1, 0, 0), V(-22.0f, g + 1.28f, -206.0f), V(1.5f, 0.06f, 1.5f)), 0.78f, 0.8f, 0.82f, MeshCylinder), 1, 3, 2.5f);

    for (int pile = 0; pile < 2; ++pile)
    {
        float bx = 8.0f + pile * 9.5f, bz = -222.0f + pile * 11.0f;
        for (int row = 0; row < 3; ++row)
            for (int c = 0; c < 4 - row; ++c)
                Surface(Static(b, Place(V(bx + c * 1.1f + row * 0.55f, g + 0.55f + row * 0.95f, bz), V(1.02f, 1.02f, 8.2f)), wood[0], wood[1], wood[2], MeshCylinder), MaterialWood, 1.4f);
        AddOuter(*b.Fps, V(bx + 1.8f, g + 1.35f, bz), V(4.6f, 2.7f, 8.4f));
    }
    for (int s = -1; s <= 1; s += 2)
        TownSlab(b, V(12.0f + s * 6.5f, g + 4.4f, -214.0f), V(0.55f, 8.8f, 0.55f), yellow, MaterialMetal, 1.2f, true);
    TownSlab(b, V(12.0f, g + 8.6f, -214.0f), V(14.5f, 0.7f, 1.1f), yellow, MaterialMetal, 1.1f, false);
    TownSlab(b, V(21.2f, g + 0.95f, -199.5f), V(2.4f, 1.9f, 1.8f), yellow, MaterialMetal, 1.3f, true);
    Glow(Static(b, Place(V(19.95f, g + 1.35f, -199.5f), V(0.12f, 0.55f, 0.85f)), 0.98f, 0.45f, 0.10f, MeshCube), 1.3f);
    for (int s = -1; s <= 1; s += 2)
        TownSlab(b, V(25.5f, g + 3.2f, -194.5f + s * 6.2f), V(1.2f, 6.4f, 1.2f), conc, MaterialConcrete, 0.9f, true);
    TownSlab(b, V(25.5f, g + 6.4f, -194.5f), V(1.4f, 0.8f, 13.6f), steel, MaterialMetal, 1.1f, false);
    BuildFireBarrel(b, V(-10.0f, 0, -204.0f));
    BuildFireBarrel(b, V(15.0f, 0, -202.0f));
    (void)rng;
}

void BuildQuarantineCamp14(Bench& b, Random& rng)
{
    const float conc[3] = { 0.46f, 0.47f, 0.45f }, olive[3] = { 0.30f, 0.34f, 0.25f }, medWhite[3] = { 0.78f, 0.80f, 0.78f };
    const float steel[3] = { 0.24f, 0.27f, 0.30f }, red[3] = { 0.78f, 0.14f, 0.12f }, yellow[3] = { 0.88f, 0.68f, 0.12f };
    const float g = 8.2f;
    TownGround = g;

    const float wards[3][3] = { { 64.0f, -178.0f, 16.0f }, { 96.0f, -186.0f, 18.0f }, { 112.0f, -162.0f, 16.0f } };
    for (int w = 0; w < 3; ++w)
    {
        float wx = wards[w][0], wz = wards[w][1], len = wards[w][2];
        TownSlab(b, V(wx, g - 0.06f, wz), V(len, 0.12f, 9.4f), conc, MaterialConcrete, 1.0f, true);
        for (int s = -1; s <= 1; s += 2)
        {
            TownSlab(b, V(wx - len * 0.31f, g + 1.8f, wz + s * 4.6f), V(len * 0.38f, 3.6f, 0.26f), w == 1 ? medWhite : olive, MaterialConcrete, 1.2f, true);
            TownSlab(b, V(wx + len * 0.31f, g + 1.8f, wz + s * 4.6f), V(len * 0.38f, 3.6f, 0.26f), w == 1 ? medWhite : olive, MaterialConcrete, 1.2f, true);
            TownSlab(b, V(wx, g + 3.2f, wz + s * 4.6f), V(len * 0.26f, 0.8f, 0.26f), red, MaterialMetal, 1.3f, true);
        }
        TownSlab(b, V(wx, g + 3.72f, wz), V(len + 0.8f, 0.24f, 10.2f), olive, MaterialRust, 1.1f, false);
        AddRoom(V(wx - len * 0.48f, g - 0.2f, wz - 4.4f), V(wx + len * 0.48f, g + 3.55f, wz + 4.4f));
        Static(b, Place(V(wx, g + 3.88f, wz), V(3.4f, 0.06f, 0.9f)), red[0], red[1], red[2], MeshCube);
        Static(b, Place(V(wx, g + 3.88f, wz), V(0.9f, 0.06f, 3.4f)), red[0], red[1], red[2], MeshCube);
        for (int bed = -1; bed <= 1; bed += 2)
        {
            Furniture(b, V(wx + bed * (len * 0.28f), g + 0.38f, wz - 2.6f), V(2.1f, 0.72f, 1.0f), 0.76f, 0.78f, 0.76f, MaterialFabric, 2.0f, true);
            Furniture(b, V(wx + bed * (len * 0.28f), g + 0.38f, wz + 2.6f), V(2.1f, 0.72f, 1.0f), 0.76f, 0.78f, 0.76f, MaterialFabric, 2.0f, true);
        }
        BuildBulb(b, V(wx, g + 3.15f, wz), g + 3.6f);
    }

    TownSlab(b, V(80.0f, g + 0.06f, -202.0f), V(22.0f, 0.14f, 14.0f), steel, MaterialRust, 1.3f, true);
    Glow(Static(b, Place(V(80.0f, g + 0.16f, -202.0f), V(18.5f, 0.08f, 10.5f)), 0.96f, 0.30f, 0.06f, MeshRock), 1.15f);
    for (int s = -1; s <= 1; s += 2)
    {
        TownSlab(b, V(80.0f, g + 0.65f, -202.0f + s * 7.2f), V(22.6f, 1.3f, 0.45f), conc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(80.0f + s * 11.2f, g + 0.65f, -202.0f), V(0.45f, 1.3f, 14.8f), conc, MaterialConcrete, 0.9f, true);
    }
    BuildHazardDrums(b, rng, V(62.0f, 0, -204.0f), 6);
    BuildHazardDrums(b, rng, V(95.0f, 0, -204.0f), 6);
    BuildFireBarrel(b, V(72.0f, 0, -193.0f));
    BuildFireBarrel(b, V(88.0f, 0, -193.0f));

    {
        float lx = 142.0f, lz = -190.0f;
        TownSlab(b, V(lx, g - 0.06f, lz), V(28.0f, 0.12f, 28.0f), conc, MaterialConcrete, 0.8f, true);
        TownSlab(b, V(lx + 13.8f, g + 3.4f, lz), V(0.45f, 6.8f, 28.0f), medWhite, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(lx, g + 3.4f, lz - 13.8f), V(28.0f, 6.8f, 0.45f), medWhite, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(lx - 13.8f, g + 3.4f, lz - 8.5f), V(0.45f, 6.8f, 11.0f), medWhite, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(lx + 7.5f, g + 3.4f, lz + 13.8f), V(13.0f, 6.8f, 0.45f), medWhite, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(lx, g + 3.3f, lz), V(27.4f, 0.24f, 27.4f), conc, MaterialTiles, 1.0f, true);
        TownSlab(b, V(lx, g + 6.95f, lz), V(28.8f, 0.35f, 28.8f), steel, MaterialMetal, 0.9f, false);
        AddRoom(V(lx - 13.4f, g - 0.2f, lz - 13.4f), V(lx + 13.4f, g + 6.7f, lz + 13.4f));
        BuildTwoStageRampZ(b, 125.6f, 3.4f, -175.0f, -187.5f, g, g + 3.4f);
        TownSlab(b, V(127.0f, g + 3.3f, -189.2f), V(4.6f, 0.24f, 3.8f), steel, MaterialMetal, 1.2f, true);
        Furniture(b, V(145.6f, g + 3.85f, -190.0f), V(1.8f, 0.9f, 4.2f), 0.78f, 0.80f, 0.78f, MaterialTiles, 1.4f, true);
        Glow(Static(b, Place(V(145.2f, g + 4.38f, -190.0f), V(0.55f, 0.14f, 0.75f)), 0.18f, 0.88f, 1.0f, MeshRounded), 1.5f);
        BuildBulb(b, V(lx, g + 2.8f, lz), g + 3.18f);
        BuildBulb(b, V(lx, g + 6.2f, lz), g + 6.75f);
    }

    const float towers[3][2] = { { 52.0f, -214.0f }, { 166.0f, -212.0f }, { 168.0f, -158.0f } };
    for (int t = 0; t < 3; ++t)
    {
        Vec p = V(towers[t][0], g, towers[t][1]);
        for (int k = 0; k < 4; ++k)
            TownSlab(b, Add(p, V((k % 2 ? 1.5f : -1.5f), 3.0f, (k / 2 ? 1.5f : -1.5f))), V(0.28f, 6.0f, 0.28f), steel, MaterialMetal, 1.5f, true);
        TownSlab(b, Add(p, V(0, 6.1f, 0)), V(3.8f, 0.24f, 3.8f), conc, MaterialConcrete, 1.1f, true);
        TownSlab(b, Add(p, V(0, 8.4f, 0)), V(4.2f, 0.18f, 4.2f), olive, MaterialRust, 1.2f, false);
        Glow(Static(b, Place(Add(p, V(0, 7.9f, 0)), V(0.9f, 0.45f, 0.9f)), yellow[0], yellow[1], yellow[2], MeshCylinder), 1.2f);
    }
    BuildSandbags(b, rng, V(54.0f, 0, -190.0f), V(54.0f, 0, -180.0f), 3);
    BuildSandbags(b, rng, V(112.0f, 0, -212.0f), V(124.0f, 0, -212.0f), 3);
    BuildBarbedWire(b, V(48.0f, 0, -218.0f), V(172.0f, 0, -218.0f));
    BuildBarbedWire(b, V(174.0f, 0, -218.0f), V(174.0f, 0, -156.0f));
    for (int i = 0; i < 8; ++i)
        BuildCorpse(b, rng, V(rng.Range(58.0f, 162.0f), g, rng.Range(-214.0f, -158.0f)), rng.Range(0, 6.28f), true);
}

void BuildEastSluiceDock(Bench& b, Random& rng)
{
    const float conc[3] = { 0.40f, 0.43f, 0.44f }, darkConc[3] = { 0.28f, 0.31f, 0.33f }, steel[3] = { 0.22f, 0.26f, 0.29f };
    const float yellow[3] = { 0.88f, 0.64f, 0.10f }, orange[3] = { 0.92f, 0.40f, 0.08f };
    const float g = 7.6f;
    TownGround = g;

    TownSlab(b, V(142.0f, g - 0.14f, -122.0f), V(76.0f, 0.28f, 40.0f), conc, MaterialConcrete, 0.8f, true);

    for (int k = 0; k < 4; ++k)
    {
        float pz = -139.0f + k * 11.4f;
        TownSlab(b, V(104.0f, g + 3.4f, pz), V(4.2f, 6.8f, 2.4f), darkConc, MaterialConcrete, 0.8f, true);
        if (k < 3)
            TownSlab(b, V(104.0f, g + 6.6f, pz + 5.7f), V(4.6f, 1.0f, 9.2f), yellow, MaterialMetal, 1.1f, false);
    }

    {
        float hx = 135.0f, hz = -122.0f;
        TownSlab(b, V(hx, g + 1.8f, hz - 11.8f), V(26.0f, 3.6f, 0.5f), darkConc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(hx + 12.8f, g + 1.8f, hz), V(0.5f, 3.6f, 24.0f), darkConc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(hx - 12.8f, g + 1.8f, hz - 6.0f), V(0.5f, 3.6f, 12.0f), darkConc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(hx, g + 3.5f, hz), V(26.4f, 0.28f, 24.4f), conc, MaterialConcrete, 0.9f, true);
        for (int s = -1; s <= 1; s += 2)
        {
            TownSlab(b, V(hx + s * 12.6f, g + 4.15f, hz), V(0.45f, 1.1f, 23.6f), steel, MaterialMetal, 1.2f, true);
            TownSlab(b, V(hx, g + 4.15f, hz - 11.6f), V(24.8f, 1.1f, 0.45f), steel, MaterialMetal, 1.2f, true);
        }
        TownSlab(b, V(hx, g + 7.1f, hz - 4.0f), V(18.0f, 0.32f, 12.0f), steel, MaterialMetal, 1.0f, false);
        for (int ix = -1; ix <= 1; ix += 2)
            for (int iz = -1; iz <= 1; iz += 2)
                TownSlab(b, V(hx + ix * 8.4f, g + 5.3f, hz - 4.0f + iz * 5.4f), V(0.4f, 3.6f, 0.4f), yellow, MaterialMetal, 1.2f, true);
        TownSlab(b, V(136.0f, g + 4.45f, -124.6f), V(3.8f, 1.7f, 1.2f), steel, MaterialMetal, 1.3f, true);
        Glow(Static(b, Place(V(136.0f, g + 4.95f, -123.95f), V(1.6f, 0.65f, 0.12f)), orange[0], orange[1], orange[2], MeshCube), 1.5f);
        BuildTwoStageRampZ(b, 129.0f, 3.6f, -101.0f, -110.2f, g, g + 3.6f);
        BuildBulb(b, V(hx, g + 2.9f, hz), g + 3.35f);
        BuildBulb(b, V(hx, g + 6.4f, hz - 4.0f), g + 6.95f);
    }

    for (int bg = 0; bg < 2; ++bg)
    {
        float bx = 166.0f, bz = -132.0f + bg * 19.0f;
        TownSlab(b, V(bx, g + 0.85f, bz), V(16.0f, 1.7f, 7.6f), darkConc, MaterialRust, 1.1f, true);
        TownSlab(b, V(bx - 1.5f, g + 2.2f, bz), V(10.5f, 1.1f, 5.6f), yellow, MaterialMetal, 1.2f, true);
        for (int tank = -1; tank <= 1; ++tank)
            Surface(Static(b, Place(V(bx + tank * 3.2f, g + 2.95f, bz), V(2.4f, 1.6f, 4.4f)), 0.86f, 0.70f, 0.12f, MeshCylinder), MaterialMetal, 1.1f);
        TownSlab(b, V(bx + 6.0f, g + 2.65f, bz), V(3.2f, 2.2f, 4.8f), steel, MaterialMetal, 1.2f, true);
    }
    TownSlab(b, V(154.0f, g + 4.2f, -122.0f), V(2.2f, 8.4f, 2.2f), yellow, MaterialMetal, 1.1f, true);
    Surface(IslandBeam(b, V(154.0f, g + 8.0f, -122.0f), V(168.0f, g + 13.5f, -122.0f), 0.7f, 0.7f, MeshCube, yellow[0], yellow[1], yellow[2]), MaterialMetal, 1.1f);
    BuildHazardDrums(b, rng, V(115.0f, 0, -118.0f), 6);
    BuildHazardDrums(b, rng, V(152.0f, 0, -135.0f), 6);
    BuildFireBarrel(b, V(116.0f, 0, -134.0f));
    BuildFireBarrel(b, V(150.0f, 0, -108.0f));
}

void BuildCh2FobAndSwampUpgrades(Bench& b, Random& rng)
{
    const float conc[3] = { 0.44f, 0.45f, 0.43f }, olive[3] = { 0.28f, 0.32f, 0.24f }, steel[3] = { 0.25f, 0.28f, 0.30f };
    Vec oc = OutpostCenter();
    float g = Ground(b, oc.X, oc.Z);
    {
        float bx = oc.X + 18.0f, bz = oc.Z - 14.0f;
        TownSlab(b, V(bx, g + 1.8f, bz), V(10.0f, 3.6f, 8.5f), conc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(bx, g + 4.1f, bz - 4.0f), V(10.2f, 1.0f, 0.45f), conc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(bx, g + 4.1f, bz + 4.0f), V(10.2f, 1.0f, 0.45f), conc, MaterialConcrete, 0.9f, true);
        BuildTwoStageRampZ(b, bx - 6.6f, 2.8f, bz + 4.0f, bz - 4.0f, g, g + 3.6f);
        Static(b, Place(V(bx + 3.0f, g + 6.4f, bz + 2.5f), V(0.18f, 5.2f, 0.18f)), 0.32f, 0.34f, 0.36f, MeshCylinder);
        Glow(Static(b, Place(V(bx + 3.0f, g + 9.2f, bz + 2.5f), V(1.6f, 0.22f, 1.6f)), 0.18f, 0.82f, 1.0f, MeshCylinder), 1.1f);
        Vec tw = V(oc.X - 18.0f, g, oc.Z - 15.0f);
        for (int k = 0; k < 4; ++k)
            TownSlab(b, Add(tw, V((k % 2 ? 1.4f : -1.4f), 3.2f, (k / 2 ? 1.4f : -1.4f))), V(0.24f, 6.4f, 0.24f), steel, MaterialMetal, 1.4f, true);
        TownSlab(b, Add(tw, V(0, 6.5f, 0)), V(3.6f, 0.24f, 3.6f), olive, MaterialMetal, 1.2f, true);
        Glow(Static(b, Place(Add(tw, V(0, 7.6f, 0)), V(1.0f, 0.5f, 1.0f)), 0.96f, 0.92f, 0.78f, MeshCylinder), 1.4f);
    }

    const float swY = SwampWater + 0.3f;
    BuildDeck(b, -62.0f, -40.0f, -131.5f, -129.8f, swY);
    BuildDeck(b, -92.0f, -76.0f, -120.5f, -118.8f, swY);
    BuildStiltHut(b, rng, V(-42.0f, 0, -133.5f), SwampMud + 1.9f);
    const float trucks[3][3] = { { -46.0f, -120.0f, 0.28f }, { -64.0f, -106.0f, -0.35f }, { -84.0f, -125.0f, 0.18f } };
    for (int tk = 0; tk < 3; ++tk)
    {
        float tx = trucks[tk][0], tz = trucks[tk][1];
        TownSlab(b, V(tx, SwampMud + 1.0f, tz), V(2.7f, 2.0f, 6.2f), olive, MaterialRust, 1.2f, true);
        TownSlab(b, V(tx, SwampMud + 1.35f, tz + 2.3f), V(2.4f, 1.6f, 1.8f), steel, MaterialMetal, 1.2f, true);
        for (int s = -1; s <= 1; s += 2)
            Glow(Static(b, Place(V(tx + s * 0.82f, SwampMud + 0.95f, tz + 3.25f), V(0.32f, 0.22f, 0.12f)), 0.96f, 0.84f, 0.42f, MeshCube), 1.2f);
    }
    BuildFireBarrel(b, V(-52.0f, 0, -125.0f));
    BuildFireBarrel(b, V(-85.0f, 0, -116.0f));
}

void BuildCh3ExpandedComplexes(Bench& b, Random& rng)
{
    const float conc[3] = { 0.44f, 0.45f, 0.43f }, darkConc[3] = { 0.28f, 0.30f, 0.32f }, steel[3] = { 0.24f, 0.27f, 0.30f };
    const float yellow[3] = { 0.88f, 0.66f, 0.10f }, rust[3] = { 0.48f, 0.24f, 0.16f }, olive[3] = { 0.30f, 0.34f, 0.25f };

    {
        float sx = RoadX(-86.0f), g = 7.6f;
        TownGround = g;
        for (int s = -1; s <= 1; s += 2)
        {
            TownSlab(b, V(sx + s * 16.0f, g + 0.85f, -82.0f), V(16.0f, 1.7f, 0.65f), conc, MaterialConcrete, 0.9f, true);
            TownSlab(b, V(sx + s * 22.0f, g + 1.9f, -92.0f), V(7.6f, 3.8f, 6.2f), darkConc, MaterialConcrete, 0.9f, true);
            TownSlab(b, V(sx + s * 22.0f, g + 4.4f, -89.2f), V(7.8f, 1.1f, 0.4f), conc, MaterialConcrete, 0.9f, true);
            for (int dt = 0; dt < 4; ++dt)
                Surface(Static(b, Place(V(sx + s * (10.0f + dt * 3.4f), g + 0.55f, -78.5f), V(1.1f, 1.1f, 1.1f)), conc[0], conc[1], conc[2], MeshTaper), MaterialConcrete, 1.1f);
        }
        float rx = sx + 12.0f;
        TownSlab(b, V(rx + 1.8f, g + 0.6f, -84.0f), V(1.2f, 1.2f, 2.4f), steel, MaterialMetal, 1.4f, true);
        Glow(Static(b, Place(V(rx + 1.25f, g + 1.28f, -84.0f), V(0.55f, 0.35f, 0.95f)), 0.20f, 0.88f, 1.0f, MeshRounded), 1.4f);
        Static(b, Place(V(rx + 2.0f, g + 3.4f, -84.0f), V(0.08f, 6.4f, 0.08f)), 0.35f, 0.37f, 0.40f, MeshCylinder);
    }

    {
        const float dy = 7.6f, crestY = 11.5f, galY = 4.2f;
        TownGround = dy;
        TownSlab(b, V(-108.0f, 4.0f, -33.2f), V(150.0f, 15.2f, 3.4f), conc, MaterialConcrete, 0.65f, true);
        TownSlab(b, V(-120.0f, 4.0f, -46.8f), V(126.0f, 15.2f, 3.4f), conc, MaterialConcrete, 0.65f, true);
        TownSlab(b, V(-42.0f, 4.0f, -46.8f), V(18.0f, 15.2f, 3.4f), conc, MaterialConcrete, 0.65f, true);
        TownSlab(b, V(-54.0f, 9.8f, -46.8f), V(6.4f, 3.4f, 3.4f), conc, MaterialConcrete, 0.65f, true);
        TownSlab(b, V(-113.0f, galY - 0.3f, -40.0f), V(124.0f, 0.6f, 10.6f), darkConc, MaterialConcrete, 0.8f, true);
        TownSlab(b, V(-110.0f, crestY - 0.35f, -40.0f), V(146.0f, 0.7f, 13.6f), conc, MaterialAsphalt, 0.6f, true);
        AddRoom(V(-172.0f, galY - 0.2f, -44.8f), V(-54.0f, crestY - 0.8f, -35.2f));
        for (int p = 0; p < 7; ++p)
        {
            float px = -64.0f - p * 16.0f;
            TownSlab(b, V(px, galY + 3.4f, -44.2f), V(1.2f, 6.8f, 1.4f), darkConc, MaterialConcrete, 0.9f, true);
            TownSlab(b, V(px, galY + 3.4f, -35.8f), V(1.2f, 6.8f, 1.4f), darkConc, MaterialConcrete, 0.9f, true);
            Surface(Static(b, Place(V(px + 8.0f, galY + 5.8f, -40.0f), V(1.8f, 1.8f, 9.6f)), 0.20f, 0.26f, 0.30f, MeshCylinder), MaterialMetal, 1.0f);
            BuildBulb(b, V(px + 4.0f, galY + 5.4f, -40.0f), crestY - 0.75f);
        }
        BuildTwoStageRampZ(b, -36.0f, 3.8f, -56.0f, -46.2f, dy, crestY);
        BuildTwoStageRampZ(b, -54.0f, 3.6f, -54.0f, -44.2f, dy, galY);
        BuildTwoStageRampX(b, -40.0f, 4.4f, -162.0f, -178.0f, galY, crestY);
        for (int tw = 0; tw < 3; ++tw)
        {
            float tx = -68.0f - tw * 44.0f;
            TownSlab(b, V(tx, crestY + 4.8f, -33.2f), V(5.2f, 9.6f, 4.2f), conc, MaterialConcrete, 0.8f, true);
            TownSlab(b, V(tx, crestY + 9.8f, -33.2f), V(5.8f, 0.6f, 4.8f), steel, MaterialMetal, 1.1f, false);
            Glow(Static(b, Place(V(tx, crestY + 7.2f, -35.4f), V(2.4f, 0.55f, 0.14f)), 0.18f, 0.82f, 1.0f, MeshCube), 1.3f);
            TownSlab(b, V(tx - 16.0f, crestY + 0.65f, -33.6f), V(26.0f, 1.3f, 0.45f), conc, MaterialConcrete, 0.9f, true);
            TownSlab(b, V(tx - 16.0f, crestY + 0.65f, -46.4f), V(26.0f, 1.3f, 0.45f), conc, MaterialConcrete, 0.9f, true);
        }
        for (int sp = 0; sp < 4; ++sp)
        {
            float sxp = -96.0f - sp * 22.0f;
            Surface(IslandBeam(b, V(sxp, crestY - 0.5f, -31.8f), V(sxp, -3.5f, -20.0f), 7.5f, 0.7f, MeshCube, 0.34f, 0.37f, 0.38f), MaterialConcrete, 0.8f);
            Glow(Static(b, Place(V(sxp, 4.5f, -26.5f), V(5.6f, 0.14f, 8.2f)), 0.55f, 0.88f, 0.98f, MeshCube), 0.48f);
        }
        BuildFireBarrel(b, V(-88.0f, 0, -40.0f));
        BuildFireBarrel(b, V(-138.0f, 0, -40.0f));
    }

    {
        const float eg = 8.4f;
        TownGround = eg;
        for (int h = 0; h < 2; ++h)
        {
            float hx = h == 0 ? 86.0f : 146.0f, hz = h == 0 ? -52.0f : -50.0f;
            TownSlab(b, V(hx, eg - 0.08f, hz), V(18.0f, 0.16f, 16.0f), conc, MaterialConcrete, 0.8f, true);
            TownSlab(b, V(hx - 8.6f, eg + 2.2f, hz), V(1.0f, 4.4f, 15.6f), darkConc, MaterialConcrete, 0.85f, true);
            TownSlab(b, V(hx + 8.6f, eg + 2.2f, hz), V(1.0f, 4.4f, 15.6f), darkConc, MaterialConcrete, 0.85f, true);
            TownSlab(b, V(hx, eg + 1.15f, hz + 7.6f), V(16.4f, 2.3f, 1.0f), darkConc, MaterialConcrete, 0.85f, true);
            TownSlab(b, V(hx, eg + 4.55f, hz + 1.5f), V(18.6f, 0.5f, 12.0f), conc, MaterialConcrete, 0.8f, false);
            BuildCrates(b, rng, V(hx - 5.5f, eg, hz - 4.0f));
            BuildCrates(b, rng, V(hx + 5.5f, eg, hz - 4.0f));
            BuildFireBarrel(b, V(hx - 6.0f, 0, hz - 6.5f));
        }

        TownSlab(b, V(116.0f, eg - 0.06f, -68.0f), V(36.0f, 0.12f, 12.0f), conc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(116.0f, eg + 2.2f, -74.0f), V(36.0f, 4.4f, 0.65f), darkConc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(116.0f, eg + 2.2f, -62.0f), V(36.0f, 4.4f, 0.65f), darkConc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(116.0f, eg + 4.55f, -68.0f), V(36.8f, 0.45f, 13.0f), conc, MaterialConcrete, 0.8f, false);
        AddRoom(V(98.5f, eg - 0.2f, -73.4f), V(133.5f, eg + 4.3f, -62.6f));
        for (int k = 0; k < 4; ++k)
        {
            BuildCrates(b, rng, V(104.0f + k * 8.0f, eg, -71.2f));
            BuildBulb(b, V(104.0f + k * 8.0f, eg + 3.8f, -68.0f), eg + 4.35f);
        }

        {
            float tx = 168.0f, tz = -66.0f;
            TownSlab(b, V(tx, eg - 0.08f, tz), V(20.0f, 0.16f, 20.0f), conc, MaterialConcrete, 0.8f, true);
            TownSlab(b, V(tx, eg + 3.5f, tz), V(19.4f, 0.26f, 19.4f), conc, MaterialConcrete, 0.9f, true);
            TownSlab(b, V(tx, eg + 7.1f, tz), V(19.4f, 0.26f, 19.4f), steel, MaterialMetal, 1.0f, true);
            for (int ix = -1; ix <= 1; ix += 2)
                for (int iz = -1; iz <= 1; iz += 2)
                    TownSlab(b, V(tx + ix * 9.0f, eg + 5.4f, tz + iz * 9.0f), V(1.2f, 10.8f, 1.2f), darkConc, MaterialConcrete, 0.9f, true);
            TownSlab(b, V(tx, eg + 10.9f, tz), V(20.8f, 0.35f, 20.8f), steel, MaterialMetal, 1.0f, false);
            BuildTwoStageRampZ(b, 156.2f, 3.2f, -58.0f, -72.0f, eg, eg + 3.6f);
            TownSlab(b, V(157.8f, eg + 3.5f, -73.8f), V(4.2f, 0.26f, 3.6f), steel, MaterialMetal, 1.2f, true);
            BuildTwoStageRampX(b, -77.6f, 3.2f, 158.0f, 174.0f, eg + 3.6f, eg + 7.2f);
            TownSlab(b, V(175.6f, eg + 7.1f, -75.8f), V(3.8f, 0.26f, 3.8f), steel, MaterialMetal, 1.2f, true);
            for (int s = -1; s <= 1; s += 2)
                TownSlab(b, V(tx + s * 9.2f, eg + 7.8f, tz), V(0.45f, 1.2f, 18.0f), steel, MaterialMetal, 1.2f, true);
            TownSlab(b, V(tx, eg + 7.8f, tz + 9.2f), V(18.0f, 1.2f, 0.45f), steel, MaterialMetal, 1.2f, true);
            TownSlab(b, V(168.0f, eg + 8.05f, -63.0f), V(4.2f, 1.7f, 1.2f), steel, MaterialMetal, 1.4f, true);
            Glow(Static(b, Place(V(168.0f, eg + 8.55f, -63.65f), V(2.4f, 0.65f, 0.12f)), 0.96f, 0.22f, 0.35f, MeshCube), 1.6f);
            BuildBulb(b, V(tx, eg + 2.9f, tz), eg + 3.35f);
            BuildBulb(b, V(tx, eg + 6.5f, tz), eg + 6.95f);
            BuildBulb(b, V(tx, eg + 10.2f, tz), eg + 10.7f);
        }

        {
            TownSlab(b, V(174.0f, eg + 4.5f, -40.0f), V(14.0f, 0.5f, 8.0f), steel, MaterialMetal, 1.1f, false);
            for (int ix = -1; ix <= 1; ix += 2)
                TownSlab(b, V(174.0f + ix * 6.0f, eg + 6.0f, -38.0f), V(1.1f, 12.0f, 1.1f), yellow, MaterialMetal, 1.1f, true);
            TownSlab(b, V(174.0f, eg + 12.2f, -38.0f), V(14.2f, 1.0f, 1.6f), yellow, MaterialMetal, 1.1f, false);
            for (int c = -1; c <= 1; c += 2)
            {
                float cx = 174.0f + c * 3.8f;
                Surface(IslandBeam(b, V(cx, eg + 11.8f, -38.0f), V(cx - 24.0f, 18.0f, 26.0f), 0.12f, 0.12f, MeshCylinder, 0.14f, 0.15f, 0.16f), MaterialMetal, 1.0f);
                float t = c < 0 ? 0.34f : 0.68f;
                Vec gp = LerpVec(V(cx, eg + 11.8f, -38.0f), V(cx - 24.0f, 18.0f, 26.0f), t);
                Static(b, Segment(gp, Add(gp, V(0, -2.2f, 0)), 0.14f, 0.14f, V(1, 0, 0)), 0.22f, 0.24f, 0.26f, MeshCylinder);
                Static(b, Place(Add(gp, V(0, -3.5f, 0)), V(2.8f, 2.4f, 4.4f)), yellow[0], yellow[1], yellow[2], MeshCube);
                Glow(Static(b, Place(Add(gp, V(0, -3.2f, 0)), V(2.9f, 0.7f, 2.4f)), 0.85f, 0.92f, 0.98f, MeshCube), 0.4f);
            }
        }
        BuildSandbags(b, rng, V(52.0f, 0, -68.0f), V(64.0f, 0, -68.0f), 3);
        BuildWreckCar(b, rng, V(62.0f, 0, -56.0f), 0.6f, true);
    }

    {
        const float catY = 3.2f;
        for (float z = -68.0f; z < 8.0f; z += 4.0f)
        {
            float cx = RoadX(z + 2.0f) + 5.8f;
            TownSlab(b, V(cx, catY - 0.14f, z + 2.0f), V(3.6f, 0.28f, 4.1f), steel, MaterialMetal, 1.35f, true);
            TownSlab(b, V(cx + 1.72f, catY + 0.55f, z + 2.0f), V(0.14f, 1.1f, 4.0f), yellow, MaterialMetal, 1.4f, true);
            TownSlab(b, V(cx - 1.72f, catY + 0.55f, z + 2.0f), V(0.14f, 1.1f, 4.0f), steel, MaterialMetal, 1.4f, false);
            if (static_cast<int>(z) % 8 == 0)
            {
                Static(b, Segment(V(cx + 1.65f, catY + 0.1f, z + 2.0f), V(RoadX(z + 2.0f) + 7.4f, BridgeDeck - 0.1f, z + 2.0f), 0.14f, 0.14f, V(0, 0, 1)), 0.26f, 0.28f, 0.30f, MeshCylinder);
                Glow(Static(b, Place(V(cx - 1.55f, catY + 2.2f, z + 2.0f), V(0.18f, 0.18f, 0.55f)), 1.0f, 0.56f, 0.12f, MeshCube), 1.1f);
            }
        }
        float sx = RoadX(-72.0f) + 7.2f;
        BuildTwoStageRampZ(b, sx, 2.4f, -77.2f, -67.8f, BridgeDeck, catY);
        TownSlab(b, V(sx - 0.7f, catY - 0.14f, -67.5f), V(4.2f, 0.28f, 2.8f), steel, MaterialMetal, 1.35f, true);
        float nx = RoadX(10.0f) + 7.2f;
        TownSlab(b, V(nx - 0.7f, catY - 0.14f, 7.5f), V(4.2f, 0.28f, 2.8f), steel, MaterialMetal, 1.35f, true);
        BuildTwoStageRampZ(b, nx, 2.4f, 7.8f, 16.8f, catY, BridgeDeck);
        BuildWreckCar(b, rng, V(RoadX(-56.0f) + 3.2f, BridgeDeck, -56.0f), -0.3f, true);
        BuildSandbags(b, rng, V(RoadX(-32.0f) - 4.5f, BridgeDeck, -32.0f), V(RoadX(-32.0f) + 1.5f, BridgeDeck, -32.0f), 3);
        BuildWreckCar(b, rng, V(RoadX(-8.0f) - 3.0f, BridgeDeck, -8.0f), 0.4f, true);
    }

    {
        const float ny = 7.5f, t2 = 11.2f, t3 = 14.8f;
        TownGround = ny;
        for (int s = -1; s <= 1; s += 2)
        {
            float cx = s * 47.0f;
            TownSlab(b, V(cx, t2 - 0.25f, 32.0f), V(26.0f, 0.5f, 32.0f), conc, MaterialConcrete, 0.8f, true);
            for (int k = 0; k < 4; ++k)
                TownSlab(b, V(cx - s * 11.5f, ny + 1.75f, 19.0f + k * 8.6f), V(1.6f, 3.5f, 1.6f), darkConc, MaterialConcrete, 0.9f, true);
            TownSlab(b, V(cx + s * 12.6f, t2 + 0.65f, 32.0f), V(0.6f, 1.3f, 32.0f), darkConc, MaterialConcrete, 0.85f, true);
            TownSlab(b, V(cx - s * 12.6f, t2 + 0.58f, 24.0f), V(0.55f, 1.15f, 14.0f), conc, MaterialConcrete, 0.9f, true);
            TownSlab(b, V(cx - s * 12.6f, t2 + 0.58f, 41.0f), V(0.55f, 1.15f, 12.0f), conc, MaterialConcrete, 0.9f, true);
            BuildTwoStageRampZ(b, s * 39.0f, 4.2f, 10.5f, 16.5f, ny, t2);
            for (int c = 0; c < 2; ++c)
            {
                float tz = c == 0 ? 19.0f : 45.0f;
                TownSlab(b, V(s * 55.0f, (t2 + t3) * 0.5f, tz), V(6.4f, t3 - t2, 6.4f), darkConc, MaterialConcrete, 0.85f, true);
                TownSlab(b, V(s * 55.0f, t3 + 0.7f, tz), V(6.8f, 1.4f, 0.45f), steel, MaterialMetal, 1.2f, true);
                Glow(Static(b, Place(V(s * 55.0f, t3 + 1.7f, tz), V(1.4f, 0.65f, 1.4f)), 0.92f, 0.96f, 1.0f, MeshCylinder), 1.5f);
            }
        }
        TownSlab(b, V(49.5f, t2 + 0.55f, 34.0f), V(1.8f, 1.1f, 5.2f), olive, MaterialMetal, 1.3f, true);
        Glow(Static(b, Place(V(48.8f, t2 + 1.2f, 34.0f), V(0.65f, 0.22f, 2.2f)), 0.25f, 0.95f, 0.45f, MeshCube), 1.4f);
        TownSlab(b, V(47.0f, t2 + 3.8f, 34.0f), V(14.0f, 0.35f, 11.0f), steel, MaterialMetal, 1.0f, false);
        BuildBulb(b, V(46.0f, t2 + 3.2f, 34.0f), t2 + 3.65f);

        TownSlab(b, V(-52.0f, t2 + 2.0f, 34.0f), V(0.6f, 4.0f, 12.0f), darkConc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(-47.0f, t2 + 2.0f, 40.0f), V(10.6f, 4.0f, 0.6f), darkConc, MaterialConcrete, 0.9f, true);
        TownSlab(b, V(-47.0f, t2 + 4.1f, 34.0f), V(11.4f, 0.35f, 12.6f), steel, MaterialMetal, 1.0f, false);
        TownSlab(b, V(-49.2f, t2 + 0.55f, 34.0f), V(1.6f, 1.1f, 3.6f), steel, MaterialMetal, 1.4f, true);
        Glow(Static(b, Place(V(-48.6f, t2 + 1.24f, 34.0f), V(0.65f, 0.36f, 1.1f)), 0.20f, 0.92f, 1.0f, MeshRounded), 1.6f);
        BuildBulb(b, V(-46.5f, t2 + 3.4f, 34.0f), t2 + 3.9f);
        for (int s = -1; s <= 1; s += 2)
            TownSlab(b, V(s * 10.5f, ny + 3.6f, 56.5f), V(4.2f, 7.2f, 3.4f), darkConc, MaterialConcrete, 0.85f, true);
        TownSlab(b, V(0.0f, ny + 7.4f, 56.5f), V(25.2f, 1.2f, 3.6f), steel, MaterialMetal, 1.0f, false);
        BuildFireBarrel(b, V(-12.0f, 0, 52.0f));
        BuildFireBarrel(b, V(12.0f, 0, 52.0f));
        for (int i = 0; i < 6; ++i)
            BuildCorpse(b, rng, V(rng.Range(-32.0f, 32.0f), ny, rng.Range(14.0f, 26.0f)), rng.Range(0, 6.28f), false);
    }
    (void)rust;
}

void DrawCh2Ch3Props(Bench& b)
{
    const FpsState& s = *b.Fps;
    if (DistanceXZ(V(25.5f, 6.8f, -194.5f), b.Eye) < 110.0f)
    {
        bool open = (s.DestructMask & (1u << 3)) != 0;
        float gy = open ? 11.8f : 9.1f;
        SetItem(Dynamic(b, Place(V(25.5f, gy, -194.5f), V(0.45f, 4.6f, 11.2f)), 0.24f, 0.26f, 0.28f, MeshCube), 1, 2, 1.8f);
        Dynamic(b, Place(V(25.15f, gy - 0.6f, -194.5f), V(0.08f, 0.45f, 10.2f)), 0.90f, 0.68f, 0.10f, MeshCube);
    }
    if (DistanceXZ(V(104.0f, 7.6f, -122.0f), b.Eye) < 160.0f)
    {
        bool drained = (s.DestructMask & (1u << 6)) != 0;
        for (int k = 0; k < 3; ++k)
        {
            float gz = -133.3f + k * 11.4f;
            float gy = drained ? 12.6f : 9.6f;
            SetItem(Dynamic(b, Place(V(104.0f, gy, gz), V(0.65f, 4.4f, 8.8f)), 0.20f, 0.24f, 0.27f, MeshCube), 1, 3, 2.0f);
            if (drained)
                SetItem(Dynamic(b, Place(V(98.5f, 7.75f, gz), V(10.0f, 0.16f, 7.4f)), 0.22f, 0.85f, 0.72f, MeshCube), 0, 0, 0.55f);
        }
        if (!drained)
        {
            DrawItem* flood = Dynamic(b, Place(V(72.0f, 8.52f, -142.0f), V(56.0f, 0.08f, 34.0f)), 0.06f, 0.16f, 0.10f, MeshCube);
            SetItem(flood, 0, 1, 2.0f);
        }
    }
    if (DistanceXZ(V(0.0f, 7.5f, 56.5f), b.Eye) < 110.0f)
    {
        bool open = (s.DestructMask & (1u << 20)) != 0 || s.Chapter >= 4;
        for (int side = -1; side <= 1; side += 2)
        {
            float lx = side * (open ? 8.2f : 4.1f);
            SetItem(Dynamic(b, Place(V(lx, 10.9f, 56.5f), V(8.1f, 6.8f, 0.9f)), 0.22f, 0.25f, 0.28f, MeshCube), 1, 3, 2.1f);
            Dynamic(b, Place(V(lx, 10.2f, 55.98f), V(7.4f, 0.55f, 0.08f)), 0.90f, 0.66f, 0.10f, MeshCube);
        }
    }
    if (s.Chapter == 3 && DistanceXZ(V(-46.0f, 11.2f, 34.0f), b.Eye) < 85.0f)
    {
        Vec vp = V(-47.8f, 11.2f, 34.0f);
        Dynamic(b, Place(Add(vp, V(0, 0.55f, 0)), V(0.46f, 0.95f, 0.36f)), 0.28f, 0.32f, 0.38f, MeshCapsule);
        Dynamic(b, Place(Add(vp, V(0, 1.18f, 0)), V(0.24f, 0.26f, 0.24f)), 0.72f, 0.58f, 0.48f, MeshSphere);
        Dynamic(b, Place(Add(vp, V(0.22f, 0.72f, 0.14f)), V(0.14f, 0.22f, 0.14f)), 0.94f, 0.94f, 0.92f, MeshCylinder);
        float p = 0.65f + 0.35f * Sin(b.Time * 6.0f);
        SetItem(Dynamic(b, Place(Add(vp, V(0.55f, 0.18f, 0.0f)), V(0.32f, 0.14f, 0.24f)), 0.20f, 0.95f, 1.0f, MeshRounded), 0, 0, 1.2f * p);
        FrameLight(b, Add(vp, V(0.4f, 0.8f, 0)), 7.0f, 0.22f, 0.88f, 1.0f, 1.5f);
    }

    for (int k = 0; k < Ch23TargetCount; ++k)
    {
        const Ch23Target& t = Ch23Targets[k];
        if (DistanceXZ(t.Pos, b.Eye) > 135.0f) continue;
        bool dead = (s.DestructMask & (1u << t.Bit)) != 0;
        float pulse = 0.55f + 0.45f * Sin(b.Time * 7.5f + k * 1.3f);
        Vec p = t.Pos;

        if (t.Kind == 0)
        {
            SetItem(Dynamic(b, Place(Add(p, V(0, 1.15f, 0)), V(2.4f, 2.3f, 4.4f)), dead ? 0.12f : 0.24f, dead ? 0.12f : 0.28f, dead ? 0.11f : 0.25f, MeshCube), 1, 2, 1.5f);
            if (!dead)
            {
                Dynamic(b, Place(Add(p, V(0, 3.6f, 0)), V(0.28f, 2.8f, 0.28f)), 0.36f, 0.38f, 0.40f, MeshCylinder);
                float a = b.Time * 2.2f + k;
                Vec df = V(Cos(a), 0, Sin(a)), dr = V(-df.Z, 0, df.X);
                SetItem(Dynamic(b, Orient(dr, V(0, 1, 0), df, Add(p, V(0, 4.9f, 0)), V(2.2f, 1.1f, 0.25f)), 0.18f, 0.86f, 1.0f, MeshRounded), 0, 0, 0.8f + 0.4f * pulse);
                FrameLight(b, Add(p, V(0, 4.8f, 0)), 11.0f, 0.2f, 0.85f, 1.0f, 1.8f * pulse);
            }
            else if (b.Rng.Unit() < b.Dt * 8.0f)
                Spawn(b, ParticleSmoke, Add(p, V(0, 2.2f, 0)), V(0, 1.4f, 0), 0.16f, 0.16f, 0.15f, 0.7f, 1.5f);
        }
        else if (t.Kind == 1)
        {
            if (!dead)
            {
                SetItem(Dynamic(b, Place(Add(p, V(0, 1.05f, 0)), V(2.6f + 0.16f * pulse, 2.2f, 2.6f + 0.16f * pulse)), 0.32f, 0.12f, 0.18f, MeshRock), 0, 1, 1.8f);
                for (int q = 0; q < 4; ++q)
                {
                    float a = q * 1.57f + b.Time * 0.6f;
                    SetItem(Dynamic(b, Place(Add(p, V(Cos(a) * 0.95f, 1.65f, Sin(a) * 0.95f)), V(0.65f, 0.72f, 0.65f)), 0.42f, 0.98f, 0.22f, MeshSphere), 0, 0, 0.95f * pulse);
                }
                FrameLight(b, Add(p, V(0, 2.0f, 0)), 12.0f, 0.35f, 0.95f, 0.20f, 2.0f * pulse);
            }
            else
                Dynamic(b, Place(Add(p, V(0, 0.22f, 0)), V(2.4f, 0.45f, 2.4f)), 0.14f, 0.10f, 0.10f, MeshRock);
        }
        else if (t.Kind == 2)
        {
            SetItem(Dynamic(b, Place(p, V(1.65f, 2.2f, 1.65f)), dead ? 0.14f : 0.24f, dead ? 0.14f : 0.30f, dead ? 0.15f : 0.36f, MeshCylinder), 1, 3, 2.2f);
            if (!dead)
            {
                SetItem(Dynamic(b, Place(p, V(1.9f, 0.45f, 1.9f)), 0.18f, 0.92f, 1.0f, MeshCylinder), 0, 0, 1.25f * pulse);
                SetItem(Dynamic(b, Place(Add(p, V(0, -0.7f, 0)), V(1.9f, 0.35f, 1.9f)), 0.18f, 0.92f, 1.0f, MeshCylinder), 0, 0, 1.25f * pulse);
                FrameLight(b, p, 14.0f, 0.2f, 0.9f, 1.0f, 2.2f * pulse);
            }
        }
        else if (t.Kind == 3)
        {
            if (!dead)
            {
                SetItem(Dynamic(b, Place(Add(p, V(0, 3.8f, 0)), V(1.9f, 1.6f, 1.9f)), 0.15f, 0.85f, 1.0f, MeshCylinder), 0, 0, 1.2f * pulse);
                FrameLight(b, Add(p, V(0, 4.0f, 0)), 14.0f, 0.18f, 0.85f, 1.0f, 2.4f * pulse);
            }
            else if (b.Rng.Unit() < b.Dt * 10.0f)
                Spawn(b, ParticleFire, Add(p, V(0, 3.5f, 0)), V(0, 1.6f, 0), 1.0f, 0.48f, 0.12f, 0.55f, 0.8f);
        }
        else if (t.Kind == 4)
        {
            Vec barrelDir = Normalize(V(-0.45f, 0.24f, 0.86f));
            Vec side = Normalize(Cross(V(0, 1, 0), barrelDir));
            SetItem(Dynamic(b, Place(Add(p, V(0, 0.85f, 0)), V(3.6f, 1.4f, 3.6f)), dead ? 0.12f : 0.24f, dead ? 0.12f : 0.28f, dead ? 0.11f : 0.22f, MeshCylinder), 1, 2, 1.8f);
            if (!dead)
            {
                Vec breech = Add(p, V(0, 1.65f, 0));
                SetItem(Dynamic(b, Segment(Mad(breech, barrelDir, -1.6f), Mad(breech, barrelDir, 6.2f), 0.46f, 0.46f, side), 0.28f, 0.30f, 0.26f, MeshCylinder), 1, 3, 2.2f);
                SetItem(Dynamic(b, Place(Mad(breech, barrelDir, -1.8f), V(1.6f, 1.1f, 1.4f)), 0.96f, 0.42f, 0.10f, MeshCube), 0, 0, 0.75f * pulse);
                FrameLight(b, Add(p, V(0, 2.2f, 0)), 10.0f, 1.0f, 0.52f, 0.12f, 1.6f * pulse);
            }
            else
            {
                Surface(Dynamic(b, Place(Add(p, V(0, 1.2f, 0)), V(3.2f, 1.2f, 3.0f)), 0.10f, 0.09f, 0.08f, MeshRock), MaterialRust, 1.5f);
                if (b.Rng.Unit() < b.Dt * 12.0f)
                    Spawn(b, ParticleFire, Add(p, V(b.Rng.Range(-1.0f, 1.0f), 1.4f, b.Rng.Range(-1.0f, 1.0f))), V(0, 2.2f, 0), 1.0f, 0.50f, 0.14f, 0.75f, 0.9f);
            }
        }
        else if (t.Kind == 5)
        {
            if (!dead)
            {
                SetItem(Dynamic(b, Place(Add(p, V(0, 1.15f, 0)), V(0.75f, 0.95f, 0.42f)), 0.18f, 0.20f, 0.22f, MeshRounded), 1, 2, 1.8f);
                SetItem(Dynamic(b, Place(Add(p, V(0.32f, 1.32f, 0)), V(0.18f, 0.22f, 0.22f)), 1.0f, 0.10f, 0.08f, MeshSphere), 0, 0, 1.5f * pulse);
                FrameLight(b, Add(p, V(0.4f, 1.3f, 0)), 9.0f, 1.0f, 0.14f, 0.10f, 2.2f * pulse);
                DrawGroundRing(b, Add(p, V(0.6f, 0.04f, 0)), 1.9f, 0.0f, V(1.0f, 0.22f, 0.12f));
            }
            else
                SetItem(Dynamic(b, Place(Add(p, V(0, 1.15f, 0)), V(0.65f, 0.85f, 0.38f)), 0.15f, 0.65f, 0.35f, MeshRounded), 0, 0, 0.4f);
        }
        else if (t.Kind == 6)
        {
            if (!dead)
            {
                SetItem(Dynamic(b, Place(Add(p, V(0, 1.45f, 0)), V(1.65f, 2.9f, 1.65f)), 0.72f, 0.88f, 0.96f, MeshCylinder), 1, 2, 2.0f);
                SetItem(Dynamic(b, Place(Add(p, V(0, 1.85f, 0)), V(1.72f, 0.38f, 1.72f)), 0.18f, 0.85f, 1.0f, MeshCylinder), 0, 0, 1.15f * pulse);
                FrameLight(b, Add(p, V(0, 2.0f, 0)), 11.0f, 0.25f, 0.88f, 1.0f, 1.8f * pulse);
            }
            else if (b.Rng.Unit() < b.Dt * 12.0f)
                Spawn(b, ParticleSmoke, Add(p, V(b.Rng.Range(-1.2f, 1.2f), 0.6f, b.Rng.Range(-1.2f, 1.2f))), V(b.Rng.Range(-0.8f, 0.8f), 0.8f, b.Rng.Range(-0.8f, 0.8f)), 0.72f, 0.90f, 1.0f, 1.4f, 1.6f);
        }
    }
}
