
const float TownX = 0, TownZ = -360, StoreyHeight = 3.0f, WallThick = 0.25f;

struct TownStyle
{
    float Wall[3];
    float Trim[3];
    float Base[3];
    bool Pitched;
    bool Shop;
};

float TownGround = 0;

DrawItem* TownSlab(Bench& b, Vec center, Vec size, const float* color, int32_t material, float scale, bool collide = true, int32_t mesh = MeshCube)
{
    DrawItem* d = Static(b, Place(center, size), color[0], color[1], color[2], mesh);
    if (material >= 0) Surface(d, material, scale);
    else if (d) d->Params[2] = 1000 + TownGround;
    if (collide) AddOuter(*b.Fps, center, size);
    return d;
}

const int32_t MaxAmmoCaches = 256;
Vec IslandAmmo[MaxAmmoCaches];
int32_t IslandAmmoCount = 0;

void BuildAmmoCache(Bench& b, Random& rng, Vec at)
{
    (void)b; (void)at;
    rng.Range(0, Pi); rng.Range(-0.1f, 0.1f); rng.Range(-0.1f, 0.1f);
}

void BloodWall(Bench& b, Random& rng, Vec center, int axis, float outward)
{
    float s = rng.Range(0.4f, 1.1f);
    Vec off = axis == 0 ? V(0, 0, outward * 0.015f) : V(outward * 0.015f, 0, 0);
    Vec size = axis == 0 ? V(s, s * rng.Range(0.6f, 1.4f), 0.01f) : V(0.01f, s * rng.Range(0.6f, 1.4f), s);
    DrawItem* d = Static(b, Place(Add(center, off), size), 0.22f, 0.02f, 0.02f, MeshRock);
    if (d) d->Params[1] = 0.9f;
    if (rng.Unit() < 0.6f)
    {
        Vec drip = Add(Add(center, off), V(0, -s * 0.6f, 0));
        Static(b, Place(drip, axis == 0 ? V(0.08f, s * 0.9f, 0.012f) : V(0.012f, s * 0.9f, 0.08f)), 0.2f, 0.02f, 0.02f, MeshRounded);
    }
}

void BloodPool(Bench& b, Random& rng, Vec at, float size)
{
    DrawItem* d = Static(b, Place(Add(at, V(0, 0.015f, 0)), V(size * rng.Range(0.8f, 1.4f), 0.012f, size)), 0.18f, 0.015f, 0.015f, MeshCylinder);
    if (d) d->Params[1] = 1.4f;
    if (rng.Unit() < 0.5f)
    {
        float a = rng.Range(0, 2 * Pi);
        Vec dir = V(Cos(a), 0, Sin(a));
        Static(b, Orient(V(-dir.Z, 0, dir.X), V(0, 1, 0), dir, Add(Mad(at, dir, size * 1.4f), V(0, 0.012f, 0)), V(size * 0.35f, 0.01f, size * 2.2f)), 0.16f, 0.015f, 0.015f, MeshRounded);
    }
}

void TownBay(Bench& b, Random& rng, const TownStyle& st, Vec start, int axis, float width, float y, int kind, float outward)
{
    Vec along = axis == 0 ? V(1, 0, 0) : V(0, 0, 1);
    Vec out = axis == 0 ? V(0, 0, outward) : V(outward, 0, 0);
    auto piece = [&](float u0, float u1, float y0, float y1, const float* c, int32_t mat) {
        if (u1 - u0 < 0.02f || y1 - y0 < 0.02f) return;
        Vec center = Add(Mad(start, along, (u0 + u1) * 0.5f), V(0, y + (y0 + y1) * 0.5f, 0));
        Vec size = axis == 0 ? V(u1 - u0, y1 - y0, WallThick) : V(WallThick, y1 - y0, u1 - u0);
        TownSlab(b, center, size, c, mat, 0.8f);
    };
    const float H = StoreyHeight;
    if (kind == 0) { piece(0, width, 0, H, st.Wall, -1); return; }
    float half = width * 0.5f;
    float ow = kind == 2 ? 1.1f : kind == 3 ? width - 0.6f : Min(1.5f, width - 0.5f);
    float sill = kind == 1 ? 0.95f : 0.0f, head = kind == 3 ? 2.6f : 2.25f;
    if (kind == 4) { ow = 1.6f; sill = 0.3f; head = 2.0f; }
    float u0 = half - ow * 0.5f, u1 = half + ow * 0.5f;
    piece(0, u0, 0, H, st.Wall, -1);
    piece(u1, width, 0, H, st.Wall, -1);
    piece(u0, u1, head, H, st.Wall, -1);
    if (sill > 0) piece(u0, u1, 0, sill, st.Wall, -1);
    if (kind == 4) return;
    auto trim = [&](float a0, float a1, float b0, float b1) {
        Vec center = Add(Mad(Add(start, Mul(out, WallThick * 0.5f + 0.02f)), along, (a0 + a1) * 0.5f), V(0, y + (b0 + b1) * 0.5f, 0));
        Vec size = axis == 0 ? V(a1 - a0, b1 - b0, 0.08f) : V(0.08f, b1 - b0, a1 - a0);
        Static(b, Place(center, size), st.Trim[0], st.Trim[1], st.Trim[2], MeshRounded);
    };
    trim(u0 - 0.08f, u0, sill, head + 0.08f);
    trim(u1, u1 + 0.08f, sill, head + 0.08f);
    trim(u0 - 0.12f, u1 + 0.12f, head, head + 0.12f);
    if ((kind == 1 || kind == 4) && rng.Unit() < 0.18f)
    {
        Vec c = Add(Mad(Add(start, Mul(out, WallThick * 0.5f + 0.012f)), along, half), V(0, y + head + 0.45f, 0));
        Static(b, Place(c, axis == 0 ? V(ow + 0.6f, 1.1f, 0.012f) : V(0.012f, 1.1f, ow + 0.6f)), 0.05f, 0.045f, 0.04f, MeshRock);
    }
    if (kind == 1)
    {
        trim(u0 - 0.15f, u1 + 0.15f, sill - 0.08f, sill);
        float r = rng.Unit();
        Vec mid = Add(Mad(start, along, half), V(0, y + (sill + head) * 0.5f, 0));
        if (r < 0.45f)
        {
            float top = r < 0.15f ? (sill + head) * 0.5f : head;
            Vec gc = Add(Mad(start, along, half), V(0, y + (sill + top) * 0.5f, 0));
            DrawItem* glass = Static(b, Place(gc, axis == 0 ? V(ow, top - sill, 0.03f) : V(0.03f, top - sill, ow)), 0.05f, 0.08f, 0.09f, MeshCube);
            if (glass) glass->Params[1] = 1.9f;
        }
        else if (r < 0.8f)
        {
            for (int s = -1; s <= 1; s += 2)
            {
                bool open = rng.Unit() < 0.5f;
                Vec hinge = Mad(Add(mid, Mul(out, WallThick * 0.5f + 0.05f)), along, s * ow * 0.5f);
                Vec c = open ? Add(Mad(hinge, along, s * 0.32f), Mul(out, 0.05f)) : Mad(hinge, along, -s * ow * 0.25f);
                Vec size = axis == 0 ? V(ow * 0.5f, head - sill - 0.05f, 0.05f) : V(0.05f, head - sill - 0.05f, ow * 0.5f);
                float tone = rng.Range(0.8f, 1.1f);
                Surface(Static(b, Place(c, size), 0.26f * tone, 0.38f * tone, 0.36f * tone, MeshRounded), MaterialWood, 2.5f);
            }
        }
        if (rng.Unit() < 0.2f)
            Surface(Static(b, Place(Add(Mad(start, along, half), Add(Mul(out, WallThick * 0.5f + 0.12f), V(0, y + sill + 0.12f, 0))), V(0.3f, 0.24f, 0.3f)), 0.55f, 0.3f, 0.2f, MeshTaper), MaterialBrick, 2);
    }
    if (kind == 2 && rng.Unit() < 0.5f)
    {
        Vec hinge = Add(Mad(start, along, u0 + 0.05f), V(0, y + head * 0.5f, 0));
        Vec c = Add(hinge, Mul(out, -0.5f));
        Vec size = axis == 0 ? V(0.06f, head - 0.05f, 1.0f) : V(1.0f, head - 0.05f, 0.06f);
        Surface(Static(b, Place(c, size), 0.32f, 0.22f, 0.15f, MeshRounded), MaterialWood, 2);
    }
    if (kind == 3)
    {
        float roll = rng.Range(1.0f, 2.3f);
        Vec rc = Add(Mad(start, along, half), V(0, y + head - (head - roll) * 0.5f, 0));
        Surface(Static(b, Place(rc, axis == 0 ? V(ow, head - roll, 0.06f) : V(0.06f, head - roll, ow)), 0.45f, 0.47f, 0.48f, MeshCube), MaterialMetal, 1.5f);
    }
}

void TownWall(Bench& b, Random& rng, const TownStyle& st, Vec a, Vec bpt, float y, const int* kinds, int bays, float outward)
{
    int axis = Abs(bpt.X - a.X) > Abs(bpt.Z - a.Z) ? 0 : 1;
    float length = axis == 0 ? bpt.X - a.X : bpt.Z - a.Z;
    float width = length / bays;
    Vec along = axis == 0 ? V(1, 0, 0) : V(0, 0, 1);
    for (int i = 0; i < bays; i++) TownBay(b, rng, st, Mad(a, along, i * width), axis, width, y, kinds[i], outward);
}

void Furniture(Bench& b, Vec c, Vec size, float r, float g, float bl, int32_t material = MaterialWood, float scale = 2.0f, bool collide = false)
{
    DrawItem* d = Static(b, Place(c, size), r, g, bl, MeshRounded);
    if (material >= 0) Surface(d, material, scale);
    if (collide) AddOuter(*b.Fps, c, size);
}

void BuildTable(Bench& b, Random& rng, Vec at, bool tipped)
{
    float tone = rng.Range(0.8f, 1.1f);
    if (tipped)
    {
        Furniture(b, Add(at, V(0, 0.45f, 0)), V(1.4f, 0.9f, 0.06f), 0.42f * tone, 0.3f * tone, 0.2f * tone, MaterialWood, 2, true);
        return;
    }
    Furniture(b, Add(at, V(0, 0.75f, 0)), V(1.4f, 0.06f, 0.85f), 0.42f * tone, 0.3f * tone, 0.2f * tone, MaterialWood, 2, true);
    for (int i = 0; i < 4; i++)
        Furniture(b, Add(at, V(i % 2 ? 0.62f : -0.62f, 0.37f, i / 2 ? 0.36f : -0.36f)), V(0.06f, 0.74f, 0.06f), 0.36f * tone, 0.26f * tone, 0.18f * tone);
    if (rng.Unit() < 0.6f) Static(b, Place(Add(at, V(rng.Range(-0.4f, 0.4f), 0.9f, rng.Range(-0.2f, 0.2f))), V(0.08f, 0.24f, 0.08f)), 0.15f, 0.35f, 0.2f, MeshTaper);
    if (rng.Unit() < 0.5f) Static(b, Place(Add(at, V(rng.Range(-0.4f, 0.4f), 0.79f, rng.Range(-0.2f, 0.2f))), V(0.3f, 0.01f, 0.22f)), 0.85f, 0.83f, 0.75f, MeshCube);
}

void BuildChair(Bench& b, Random& rng, Vec at, float yaw)
{
    float tone = rng.Range(0.8f, 1.1f);
    bool fallen = rng.Unit() < 0.3f;
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw));
    if (fallen)
    {
        Static(b, Orient(r, f, V(0, -1, 0), Add(at, V(0, 0.22f, 0)), V(0.45f, 0.45f, 0.42f)), 0.38f * tone, 0.27f * tone, 0.18f * tone, MeshRounded);
        return;
    }
    Static(b, Orient(r, V(0, 1, 0), f, Add(at, V(0, 0.45f, 0)), V(0.45f, 0.05f, 0.45f)), 0.38f * tone, 0.27f * tone, 0.18f * tone, MeshRounded);
    Static(b, Orient(r, V(0, 1, 0), f, Add(Mad(at, f, -0.2f), V(0, 0.75f, 0)), V(0.45f, 0.55f, 0.05f)), 0.38f * tone, 0.27f * tone, 0.18f * tone, MeshRounded);
    for (int i = 0; i < 4; i++)
        Static(b, Place(Add(Add(Mad(at, r, i % 2 ? 0.18f : -0.18f), Mul(f, i / 2 ? 0.18f : -0.18f)), V(0, 0.22f, 0)), V(0.04f, 0.44f, 0.04f)), 0.3f, 0.22f, 0.15f, MeshCube);
}

void BuildBed(Bench& b, Random& rng, Vec at, int axis)
{
    Vec size = axis == 0 ? V(2.0f, 0.4f, 1.3f) : V(1.3f, 0.4f, 2.0f);
    Furniture(b, Add(at, V(0, 0.2f, 0)), size, 0.35f, 0.26f, 0.18f, MaterialWood, 2, true);
    float tone = rng.Range(0.8f, 1.1f);
    Vec mattress = axis == 0 ? V(1.9f, 0.22f, 1.2f) : V(1.2f, 0.22f, 1.9f);
    Furniture(b, Add(at, V(0, 0.5f, 0)), mattress, 0.7f * tone, 0.68f * tone, 0.6f * tone, MaterialFabric, 2.5f);
    Furniture(b, Add(at, V(axis == 0 ? 0.3f : 0, 0.65f, axis == 1 ? 0.3f : 0)), axis == 0 ? V(1.1f, 0.12f, 1.25f) : V(1.25f, 0.12f, 1.1f), 0.5f * tone, 0.25f * tone, 0.22f * tone, MaterialFabric, 2);
}

void BuildShelf(Bench& b, Random& rng, Vec at, int axis)
{
    Vec size = axis == 0 ? V(1.6f, 2.0f, 0.4f) : V(0.4f, 2.0f, 1.6f);
    Furniture(b, Add(at, V(0, 1.0f, 0)), size, 0.33f, 0.24f, 0.17f, MaterialWood, 2, true);
    for (int k = 0; k < 4; k++)
        for (int i = 0; i < 5; i++)
        {
            if (rng.Unit() < 0.4f) continue;
            float u = -0.6f + i * 0.3f;
            Vec c = Add(at, V(axis == 0 ? u : 0.25f, 0.25f + k * 0.48f, axis == 1 ? u : 0.25f));
            Static(b, Place(c, V(0.18f, rng.Range(0.18f, 0.3f), 0.18f)), rng.Range(0.3f, 0.7f), rng.Range(0.25f, 0.55f), rng.Range(0.2f, 0.5f), MeshRounded);
        }
}

void BuildSofa(Bench& b, Random& rng, Vec at, int axis)
{
    float tone = rng.Range(0.75f, 1.1f);
    float cr = 0.32f * tone, cg = 0.42f * tone, cb = 0.5f * tone;
    Vec seat = axis == 0 ? V(2.0f, 0.45f, 0.9f) : V(0.9f, 0.45f, 2.0f);
    Furniture(b, Add(at, V(0, 0.25f, 0)), seat, cr, cg, cb, MaterialFabric, 2.5f, true);
    Vec back = axis == 0 ? V(2.0f, 0.55f, 0.25f) : V(0.25f, 0.55f, 2.0f);
    Furniture(b, Add(at, V(axis == 1 ? -0.33f : 0, 0.72f, axis == 0 ? -0.33f : 0)), back, cr, cg, cb, MaterialFabric, 2.5f);
}

void BuildDebris(Bench& b, Random& rng, Vec at, float radius, int count)
{
    for (int i = 0; i < count; i++)
    {
        float a = rng.Range(0, 2 * Pi), d = Sqrt(rng.Unit()) * radius;
        Vec p = Add(at, V(Cos(a) * d, 0.04f, Sin(a) * d));
        float roll = rng.Unit();
        if (roll < 0.5f) Static(b, Place(p, V(rng.Range(0.15f, 0.4f), 0.02f, rng.Range(0.2f, 0.32f))), 0.86f, 0.84f, 0.76f, MeshCube);
        else if (roll < 0.8f) Surface(Static(b, Place(Add(p, V(0, 0.06f, 0)), V(rng.Range(0.2f, 0.5f), 0.14f, rng.Range(0.2f, 0.5f))), 0.6f, 0.58f, 0.54f, MeshRock), MaterialConcrete, 1);
        else Static(b, Orient(V(1, 0, 0), V(0, 0, 1), V(0, -1, 0), Add(p, V(0, 0.08f, 0)), V(0.16f, 0.3f, 0.16f)), 0.2f, 0.4f, 0.25f, MeshTaper);
    }
}

inline const float* floorC() { static const float c[3] = { 0.5f, 0.42f, 0.33f }; return c; }

const float StairRun = 15 * 0.28f;
void BuildStairs(Bench& b, float x0, float x1, float zStart, float dir, float y0, float rise)
{
    const int steps = 15;
    float run = StairRun / steps;
    for (int i = 0; i < steps; i++)
    {
        float y = y0 + (i + 1) * (rise / steps);
        float z = zStart + dir * (i + 0.5f) * run;
        Static(b, Place(V((x0 + x1) * 0.5f, y - 0.04f, z), V(x1 - x0, 0.08f, run + 0.04f)), 0.52f, 0.45f, 0.36f, MeshRounded);
        Static(b, Place(V((x0 + x1) * 0.5f, y - 0.12f, z - dir * (run * 0.5f - 0.02f)), V(x1 - x0 - 0.04f, 0.16f, 0.04f)), 0.42f, 0.4f, 0.37f, MeshCube);
    }
    Vec from = V((x0 + x1) * 0.5f, y0 - 0.05f, zStart), to = V((x0 + x1) * 0.5f, y0 + rise - 0.25f, zStart + dir * StairRun);
    IslandBeam(b, from, to, x1 - x0 - 0.1f, 0.18f, MeshCube, 0.4f, 0.38f, 0.35f);
    FpsState& s = *b.Fps;
    const float flat = 0.6f;
    if (s.RampCount < MaxRamps) s.Ramps[s.RampCount++] = { x0, x1, zStart, zStart + dir * (StairRun - flat), y0, y0 + rise };
    if (s.RampCount < MaxRamps) s.Ramps[s.RampCount++] = { x0, x1, zStart + dir * (StairRun - flat - 0.05f), zStart + dir * (StairRun + flat), y0 + rise, y0 + rise };
}

struct StairPlan { float A0, A1, B0, B1, S; };
const float StairWidth = 1.5f;
StairPlan PlanStairs(float x1, float z0) { StairPlan p; p.A1 = x1 - WallThick - 0.05f; p.A0 = p.A1 - StairWidth; p.B1 = p.A0 - 0.05f; p.B0 = p.B1 - StairWidth; p.S = z0 + WallThick + 0.45f; return p; }
void FlightOf(const StairPlan& p, int k, float& x0, float& x1, float& zStart, float& dir)
{
    bool even = k % 2 == 0;
    x0 = even ? p.A0 : p.B0; x1 = even ? p.A1 : p.B1;
    zStart = even ? p.S : p.S + StairRun; dir = even ? 1.0f : -1.0f;
}

void SlabWithHole(Bench& b, float y, float x0, float x1, float z0, float z1, float hx0, float hx1, float hz0, float hz1, const float* color, int32_t mat, float scale, bool ceiling)
{
    auto piece = [&](float a0, float a1, float c0, float c1) {
        if (a1 - a0 < 0.05f || c1 - c0 < 0.05f) return;
        TownSlab(b, V((a0 + a1) * 0.5f, y - 0.1f, (c0 + c1) * 0.5f), V(a1 - a0, 0.22f, c1 - c0), color, mat, scale, true);
        if (ceiling) Static(b, Place(V((a0 + a1) * 0.5f, y - 0.22f, (c0 + c1) * 0.5f), V(a1 - a0, 0.02f, c1 - c0)), 0.75f, 0.72f, 0.66f, MeshCube);
    };
    piece(x0, hx0, z0, z1);
    piece(hx1, x1, z0, z1);
    piece(hx0, hx1, z0, hz0);
    piece(hx0, hx1, hz1, z1);
}

void BuildCorpse(Bench& b, Random& rng, Vec at, float yaw, bool zombie);
struct HouseRect { float X0, Z0, X1, Z1; };
HouseRect TownHouses[256];
int32_t TownHouseCount = 0;

void BuildTownHouse(Bench& b, Random& rng, float x0, float z0, float w, float d, int floors, int doorSide, const TownStyle& st)
{
    if (TownHouseCount < 256) TownHouses[TownHouseCount++] = { x0, z0, x0 + w, z0 + d };
    if (d < StairRun + 1.6f) floors = 1;
    float x1 = x0 + w, z1 = z0 + d;
    float g = Max(Max(Ground(b, x0, z0), Ground(b, x1, z0)), Max(Ground(b, x0, z1), Ground(b, x1, z1)));
    float y0 = g + 0.03f;
    TownGround = g;
    TownSlab(b, V((x0 + x1) * 0.5f, y0 - 0.45f, (z0 + z1) * 0.5f), V(w + 0.3f, 0.9f, d + 0.3f), st.Base, MaterialConcrete, 1, true);
    int baysX = ClampI(static_cast<int>(w / 2.6f), 2, 16), baysZ = ClampI(static_cast<int>(d / 2.6f), 2, 16);
    StairPlan stairs = PlanStairs(x1, z0);
    float stairX0 = stairs.B0;
    for (int f = 0; f < floors; f++)
    {
        float y = y0 + f * StoreyHeight;
        int south[16] = {}, north[16] = {}, west[16] = {}, east[16] = {};
        int bayCap = MaxI(8, MaxI(baysX, baysZ));
        for (int i = 0; i < bayCap; i++)
        {
            south[i] = north[i] = rng.Unit() < 0.7f ? 1 : 0;
            west[i] = east[i] = rng.Unit() < 0.55f ? 1 : 0;
            if (rng.Unit() < 0.06f) south[i] = 4;
        }
        if (f == 0)
        {
            int* door = doorSide == 0 ? south : doorSide == 1 ? north : doorSide == 2 ? west : east;
            int bays = doorSide < 2 ? baysX : baysZ;
            for (int i = 0; i < bays; i++) if (st.Shop && i != bays / 2) door[i] = 3;
            door[bays / 2] = 2;
            int* back = doorSide == 0 ? north : doorSide == 1 ? south : doorSide == 2 ? east : west;
            back[0] = 2;
        }
        TownWall(b, rng, st, V(x0, 0, z0), V(x1, 0, z0), y, south, baysX, -1);
        TownWall(b, rng, st, V(x0, 0, z1 - WallThick), V(x1, 0, z1 - WallThick), y, north, baysX, 1);
        TownWall(b, rng, st, V(x0, 0, z0 + WallThick), V(x0, 0, z1 - WallThick), y, west, baysZ, -1);
        TownWall(b, rng, st, V(x1 - WallThick, 0, z0 + WallThick), V(x1 - WallThick, 0, z1 - WallThick), y, east, baysZ, 1);
        const float tileC[3] = { 0.5f, 0.4f, 0.32f };
        if (f == 0) TownSlab(b, V((x0 + x1) * 0.5f, y0 - 0.06f, (z0 + z1) * 0.5f), V(w - 0.1f, 0.12f, d - 0.1f), tileC, MaterialWood, 1.6f, true);
        else
        {
            SlabWithHole(b, y, x0, x1, z0, z1, stairs.B0 - 0.05f, stairs.A1 + 0.05f, stairs.S - 0.05f, stairs.S + StairRun + 0.05f, floorC(), MaterialWood, 1.4f, true);
        }
        if (f + 1 < floors)
        {
            float sx0, sx1, sz, sd;
            FlightOf(stairs, f, sx0, sx1, sz, sd);
            BuildStairs(b, sx0, sx1, sz, sd, y, StoreyHeight);
        }
        if (f > 0)
        {
            auto trim = [&](float x, float z, float width, float depth) {
                Static(b, Place(V(x, y + 0.02f, z), V(width, 0.16f, depth)), st.Trim[0], st.Trim[1], st.Trim[2], MeshRounded);
            };
            trim(x0 + w * 0.5f, z0, w + 0.18f, 0.18f);
            trim(x0 + w * 0.5f, z1, w + 0.18f, 0.18f);
            trim(x0, z0 + d * 0.5f, 0.18f, d - 0.18f);
            trim(x1, z0 + d * 0.5f, 0.18f, d - 0.18f);
        }
        float cx = (x0 + stairX0) * 0.5f, cz = (z0 + z1) * 0.5f;
        if (f == 0)
        {
            if (st.Shop)
            {
                Furniture(b, V(cx, y + 0.55f, z0 + d * 0.35f), V(w * 0.45f, 1.1f, 0.6f), 0.45f, 0.36f, 0.26f, MaterialWood, 2, true);
                BuildShelf(b, rng, V(x0 + 1.0f, y, z1 - 0.9f), 0);
                BuildShelf(b, rng, V(x0 + 2.9f, y, z1 - 0.9f), 0);
            }
            else
            {
                BuildTable(b, rng, V(cx, y, cz), rng.Unit() < 0.25f);
                BuildChair(b, rng, V(cx - 0.9f, y, cz), 1.57f);
                BuildChair(b, rng, V(cx + 0.9f, y, cz), -1.57f);
                BuildSofa(b, rng, V(x0 + 1.0f, y, cz + 0.4f), 1);
                if (w > 8) BuildShelf(b, rng, V(cx, y, z1 - 0.6f), 0);
            }
        }
        else
        {
            BuildBed(b, rng, V(x0 + 1.4f, y, z1 - 1.6f), 0);
            if (rng.Unit() < 0.7f) BuildShelf(b, rng, V(x0 + 0.5f, y, z0 + 1.6f), 1);
            if (rng.Unit() < 0.6f) BuildChair(b, rng, V(cx + 0.8f, y, z0 + 1.2f), rng.Range(0, 6));
        }
        BuildDebris(b, rng, V(cx, y, cz), Min(w, d) * 0.35f, 18);
        if (rng.Unit() < 0.34f) BuildBulb(b, V(cx + rng.Range(-0.8f, 0.8f), y + StoreyHeight - 0.75f, cz + rng.Range(-0.8f, 0.8f)), y + StoreyHeight - 0.25f);
        if (rng.Unit() < 0.55f) BloodPool(b, rng, V(cx + rng.Range(-1.5f, 1.5f), y, cz + rng.Range(-1.5f, 1.5f)), rng.Range(0.4f, 0.9f));
        if (rng.Unit() < 0.5f) BloodWall(b, rng, V(x0 + WallThick, y + rng.Range(0.6f, 1.8f), z0 + d * rng.Range(0.2f, 0.8f)), 1, 1);
        if (rng.Unit() < 0.45f) BuildAmmoCache(b, rng, V(cx + rng.Range(-1.2f, 1.2f), y, z0 + 0.8f));
        if (rng.Unit() < 0.25f) BuildCorpse(b, rng, V(cx + rng.Range(-1.0f, 1.0f), y, cz + rng.Range(-1.0f, 1.0f)), rng.Range(0, 6.28f), rng.Unit() < 0.4f);
        if (rng.Unit() < (f == 0 ? 0.06f : 0.12f)) AddPost(V(cx, y, f == 0 ? cz : z0 + 1.2f), f > 0 ? 1 : 0);
    }
    if (rng.Unit() < 0.45f) BloodWall(b, rng, V(x0 + w * rng.Range(0.2f, 0.8f), y0 + rng.Range(0.5f, 1.7f), z0), 0, -1);
    float top = y0 + floors * StoreyHeight;
    AddRoom(V(x0 + 0.12f, y0 - 0.3f, z0 + 0.12f), V(x1 - 0.12f, top - 0.15f, z1 - 0.12f));
    if (st.Pitched)
    {
        const float roofC[3] = { 0.55f, 0.28f, 0.2f };
        float rise = d * 0.32f, half = d * 0.5f + 0.5f;
        float slope = Sqrt(half * half + rise * rise);
        for (int s = -1; s <= 1; s += 2)
        {
            Vec c = V((x0 + x1) * 0.5f, top + rise * 0.5f, (z0 + z1) * 0.5f + s * half * 0.5f);
            Vec along = V(1, 0, 0), dn = Normalize(V(0, -rise, s * half));
            Vec nrm = Normalize(Cross(dn, along));
            if (nrm.Y < 0) nrm = Mul(nrm, -1);
            DrawItem* roof = Static(b, Orient(along, nrm, dn, c, V(w + 0.8f, 0.14f, slope)), roofC[0], roofC[1], roofC[2], MeshCube);
            Surface(roof, MaterialRoof, 0.5f);
        }
        for (int s = -1; s <= 1; s += 2)
            for (int k = 0; k < 4; k++)
            {
                float hgt = rise * (1 - k / 4.0f);
                Static(b, Place(V(s < 0 ? x0 + WallThick * 0.5f : x1 - WallThick * 0.5f, top + hgt * 0.5f, (z0 + z1) * 0.5f), V(WallThick, hgt, d * (1 - k / 4.0f) * 0.92f)), st.Wall[0], st.Wall[1], st.Wall[2], MeshCube);
            }
        TownSlab(b, V((x0 + x1) * 0.5f, top + 0.05f, (z0 + z1) * 0.5f), V(w, 0.1f, d), floorC(), -1, 1, true);
    }
    else
    {
        const float roofC[3] = { 0.5f, 0.48f, 0.45f };
        bool roofStairs = d >= 6.4f && w >= 5.0f;
        float hx0 = stairs.A0, hx1 = stairs.A1, hz = 0, hd = 1;
        if (roofStairs) FlightOf(stairs, floors - 1, hx0, hx1, hz, hd);
        if (roofStairs) SlabWithHole(b, top, x0, x1, z0, z1, hx0, hx1, stairs.S - 0.05f, stairs.S + StairRun + 0.05f, roofC, MaterialConcrete, 1, false);
        else TownSlab(b, V((x0 + x1) * 0.5f, top - 0.1f, (z0 + z1) * 0.5f), V(w, 0.22f, d), roofC, MaterialConcrete, 1, true);
        if (roofStairs)
        {
            BuildStairs(b, hx0, hx1, hz, hd, top - StoreyHeight, StoreyHeight);
            for (int k = 0; k < 4; k++)
                Static(b, Place(V(k % 2 ? hx1 : hx0, top + 1.2f, k / 2 ? stairs.S + StairRun : stairs.S), V(0.08f, 2.4f, 0.08f)), 0.3f, 0.3f, 0.3f, MeshCube);
            TownSlab(b, V((hx0 + hx1) * 0.5f, top + 2.45f, stairs.S + StairRun * 0.5f), V(hx1 - hx0 + 0.4f, 0.12f, StairRun + 0.4f), roofC, MaterialConcrete, 1, false);
        }
        for (int s = 0; s < 4; s++)
        {
            Vec c = s == 0 ? V((x0 + x1) * 0.5f, top + 0.5f, z0 + 0.1f) : s == 1 ? V((x0 + x1) * 0.5f, top + 0.5f, z1 - 0.1f)
                : s == 2 ? V(x0 + 0.1f, top + 0.5f, (z0 + z1) * 0.5f) : V(x1 - 0.1f, top + 0.5f, (z0 + z1) * 0.5f);
            Vec size = s < 2 ? V(w, 1.0f, 0.2f) : V(0.2f, 1.0f, d);
            TownSlab(b, c, size, st.Wall, MaterialConcrete, 0.8f, true);
            Static(b, Place(Add(c, V(0, 0.52f, 0)), Add(size, V(0.1f, -0.92f, 0.1f))), st.Trim[0], st.Trim[1], st.Trim[2], MeshRounded);
        }
        if (rng.Unit() < 0.18f) AddPost(V(x0 + w * 0.4f, top, z0 + 1.0f), 1);
        if (rng.Unit() < 0.6f)
        {
            Vec tank = V(x0 + 1.5f, top + 0.9f, z0 + 1.5f);
            Surface(Static(b, Place(tank, V(1.3f, 1.4f, 1.3f)), 0.3f, 0.32f, 0.35f, MeshCylinder), MaterialMetal, 1.2f);
            AddOuter(*b.Fps, tank, V(1.3f, 1.4f, 1.3f));
        }
        if (rng.Unit() < 0.5f)
            Static(b, Place(V(x0 + w * 0.6f, top + 1.6f, z1 - 0.6f), V(0.04f, 3.2f, 0.04f)), 0.3f, 0.3f, 0.3f, MeshCylinder);
    }
    if (rng.Unit() < 0.5f && floors > 1)
    {
        Vec ac = V(x0 + w * 0.3f, y0 + StoreyHeight + 0.6f, z0 - 0.35f);
        Surface(Static(b, Place(ac, V(0.8f, 0.55f, 0.35f)), 0.7f, 0.7f, 0.68f, MeshRounded), MaterialMetal, 2);
    }
    Static(b, Place(V(x0 + 0.25f, y0 + floors * StoreyHeight * 0.5f, z0 - 0.15f), V(0.1f, floors * StoreyHeight, 0.1f)), 0.35f, 0.35f, 0.33f, MeshCylinder);
    int vines = static_cast<int>(rng.Next() % 6);
    for (int i = 0; i < vines; i++)
    {
        float u = rng.Range(0.1f, 0.9f);
        int side = static_cast<int>(rng.Next() % 4);
        Vec at = side == 0 ? V(x0 + w * u, 0, z0 - 0.15f) : side == 1 ? V(x0 + w * u, 0, z1 + 0.15f) : side == 2 ? V(x0 - 0.15f, 0, z0 + d * u) : V(x1 + 0.15f, 0, z0 + d * u);
        float hgt = rng.Range(1.0f, floors * StoreyHeight - 0.4f);
        for (int k = 0; k < 6; k++)
        {
            Vec p = Add(at, V(rng.Range(-0.3f, 0.3f), y0 + hgt - k * 0.45f, rng.Range(-0.1f, 0.1f)));
            if (p.Y < y0) break;
            float a = rng.Range(0, 2 * Pi);
            Vec o = Normalize(V(Cos(a), -0.8f, Sin(a)));
            Vec rr = Normalize(Cross(V(0, 1, 0), o));
            Static(b, Orient(rr, Cross(o, rr), o, p, V(1.2f, 0.9f, 0.9f)), 0.07f, 0.16f, 0.05f, MeshFrond);
        }
    }
    if (floors > 1 && doorSide < 2 && rng.Unit() < 0.55f)
    {
        float zf = doorSide == 0 ? z0 - 0.75f : z1 + 0.75f;
        float bx = x0 + w * 0.5f;
        float by = y0 + StoreyHeight;
        TownSlab(b, V(bx, by - 0.08f, zf), V(3.0f, 0.16f, 1.5f), st.Base, MaterialConcrete, 1, true);
        for (int i = 0; i <= 10; i++)
            Static(b, Place(V(bx - 1.45f + i * 0.29f, by + 0.5f, zf + (doorSide == 0 ? -0.7f : 0.7f)), V(0.04f, 1.0f, 0.04f)), 0.18f, 0.18f, 0.18f, MeshCylinder);
        Static(b, Place(V(bx, by + 1.0f, zf + (doorSide == 0 ? -0.7f : 0.7f)), V(3.0f, 0.06f, 0.06f)), 0.18f, 0.18f, 0.18f, MeshRounded);
    }
}


void BuildWreckCar(Bench& b, Random& rng, Vec at, float yaw, bool burned)
{
    float g = Ground(b, at.X, at.Z);
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw)), u = V(0, 1, 0);
    const float palette[5][3] = { { 0.55f, 0.12f, 0.1f }, { 0.15f, 0.3f, 0.5f }, { 0.75f, 0.73f, 0.68f }, { 0.25f, 0.42f, 0.3f }, { 0.7f, 0.55f, 0.2f } };
    const float* c = palette[rng.Next() % 5];
    float cr = burned ? 0.08f : c[0], cg = burned ? 0.07f : c[1], cb = burned ? 0.07f : c[2];
    auto part = [&](float x, float y, float z, float sx, float sy, float sz, float rr, float gg, float bb, float gloss) {
        DrawItem* d = Static(b, Orient(r, u, f, Add(V(at.X, g + y, at.Z), Add(Mul(r, x), Mul(f, z))), V(sx, sy, sz)), rr, gg, bb, MeshRounded);
        if (d) { d->Params[1] = gloss; if (!burned) d->Color[3] = 2.3f; }
        if (burned) Surface(d, MaterialRust, 1.2f);
    };
    part(0, 0.62f, 0, 1.8f, 0.62f, 4.3f, cr, cg, cb, 1.1f);
    part(0, 1.2f, -0.25f, 1.6f, 0.62f, 2.2f, cr, cg, cb, 1.1f);
    if (!burned)
    {
        part(0, 1.2f, 0.9f, 1.5f, 0.5f, 0.05f, 0.05f, 0.07f, 0.08f, 1.9f);
        part(0, 1.2f, -1.38f, 1.5f, 0.48f, 0.05f, 0.05f, 0.07f, 0.08f, 1.9f);
        part(0.81f, 1.2f, -0.25f, 0.04f, 0.42f, 1.9f, 0.05f, 0.07f, 0.08f, 1.9f);
        part(-0.81f, 1.2f, -0.25f, 0.04f, 0.42f, 1.9f, 0.05f, 0.07f, 0.08f, 1.9f);
    }
    for (int i = 0; i < 4; i++)
    {
        Vec w = Add(V(at.X, g + 0.34f, at.Z), Add(Mul(r, i % 2 ? 0.82f : -0.82f), Mul(f, i / 2 ? 1.35f : -1.35f)));
        if (burned && i == 1) w.Y -= 0.2f;
        Static(b, Orient(u, Cross(f, u), f, w, V(0.68f, 0.24f, 0.68f)), 0.05f, 0.05f, 0.05f, MeshCylinder);
    }
    AddOuter(*b.Fps, V(at.X, g + 0.8f, at.Z), V(Abs(f.X) * 4.3f + Abs(r.X) * 1.8f, 1.6f, Abs(f.Z) * 4.3f + Abs(r.Z) * 1.8f));
}

void BuildStreetLamp(Bench& b, Vec at)
{
    float g = Ground(b, at.X, at.Z);
    Surface(Static(b, Place(V(at.X, g + 2.6f, at.Z), V(0.14f, 5.2f, 0.14f)), 0.2f, 0.22f, 0.22f, MeshTaper), MaterialMetal, 2);
    Static(b, Place(V(at.X + 0.5f, g + 5.15f, at.Z), V(1.0f, 0.08f, 0.08f)), 0.2f, 0.22f, 0.22f, MeshRounded);
    Static(b, Place(V(at.X + 0.95f, g + 5.0f, at.Z), V(0.35f, 0.18f, 0.25f)), 0.25f, 0.26f, 0.26f, MeshCapsule);
    AddOuter(*b.Fps, V(at.X, g + 2.6f, at.Z), V(0.25f, 5.2f, 0.25f));
}

void BuildPowerLine(Bench& b, Vec from, Vec to, int poles)
{
    Vec prev[3] = {};
    for (int i = 0; i < poles; i++)
    {
        Vec p = Add(from, Mul(Sub(to, from), static_cast<float>(i) / (poles - 1)));
        float g = Ground(b, p.X, p.Z);
        bool leaning = i == poles / 2;
        Vec top = V(p.X + (leaning ? 0.8f : 0), g + 7.5f, p.Z);
        Surface(IslandBeam(b, V(p.X, g - 0.3f, p.Z), top, 0.24f, 0.24f, MeshTaper, 0.32f, 0.26f, 0.2f), MaterialWood, 1.5f);
        Surface(Static(b, Place(Add(top, V(0, -0.4f, 0)), V(1.8f, 0.12f, 0.12f)), 0.3f, 0.24f, 0.18f, MeshRounded), MaterialWood, 2);
        AddOuter(*b.Fps, V(p.X, g + 3.5f, p.Z), V(0.3f, 7.0f, 0.3f));
        for (int k = 0; k < 3; k++)
        {
            Vec end = Add(top, V(-0.75f + k * 0.75f, -0.35f, 0));
            if (i > 0)
            {
                Vec m = Mul(Add(prev[k], end), 0.5f);
                m.Y -= 0.9f;
                IslandBeam(b, prev[k], m, 0.025f, 0.025f, MeshCylinder, 0.05f, 0.05f, 0.05f);
                IslandBeam(b, m, end, 0.025f, 0.025f, MeshCylinder, 0.05f, 0.05f, 0.05f);
            }
            prev[k] = end;
        }
    }
}

void BuildStall(Bench& b, Random& rng, Vec at)
{
    float g = Ground(b, at.X, at.Z);
    const float cloth[4][3] = { { 0.7f, 0.25f, 0.2f }, { 0.2f, 0.45f, 0.55f }, { 0.75f, 0.6f, 0.25f }, { 0.35f, 0.5f, 0.3f } };
    const float* c = cloth[rng.Next() % 4];
    for (int i = 0; i < 4; i++)
        Surface(Static(b, Place(V(at.X + (i % 2 ? 1.3f : -1.3f), g + 1.2f, at.Z + (i / 2 ? 1.0f : -1.0f)), V(0.08f, 2.4f, 0.08f)), 0.35f, 0.27f, 0.2f, MeshRounded), MaterialWood, 2);
    DrawItem* roof = Static(b, Orient(V(1, 0, 0), Normalize(V(0, 1, 0.25f)), Normalize(V(0, -0.25f, 1)), V(at.X, g + 2.45f, at.Z), V(3.0f, 0.05f, 2.5f)), c[0], c[1], c[2], MeshRounded);
    Surface(roof, MaterialFabric, 2);
    Furniture(b, V(at.X, g + 0.45f, at.Z - 0.5f), V(2.5f, 0.9f, 0.8f), 0.4f, 0.31f, 0.22f, MaterialWood, 2, true);
    for (int i = 0; i < 5; i++)
        Static(b, Place(V(at.X - 1.0f + i * 0.5f, g + 0.98f, at.Z - 0.5f), V(0.4f, 0.18f, 0.4f)), rng.Range(0.4f, 0.8f), rng.Range(0.3f, 0.6f), 0.2f, MeshRounded);
}

void BuildCrates(Bench& b, Random& rng, Vec at)
{
    float g = Ground(b, at.X, at.Z);
    int n = 2 + static_cast<int>(rng.Next() % 3);
    for (int i = 0; i < n; i++)
    {
        float s = rng.Range(0.6f, 1.0f);
        Vec c = V(at.X + rng.Range(-0.8f, 0.8f), g + s * 0.5f + (i == n - 1 && n > 2 ? s : 0), at.Z + rng.Range(-0.8f, 0.8f));
        Furniture(b, c, V(s, s, s), 0.5f, 0.4f, 0.27f, MaterialWood, 2, true);
    }
    if (rng.Unit() < 0.6f)
    {
        Vec c = V(at.X + 1.2f, g + 0.45f, at.Z + 0.6f);
        Surface(Static(b, Place(c, V(0.6f, 0.9f, 0.6f)), rng.Unit() < 0.5f ? 0.25f : 0.5f, 0.3f, rng.Unit() < 0.5f ? 0.45f : 0.18f, MeshTaper), MaterialRust, 1.5f);
        AddOuter(*b.Fps, c, V(0.6f, 0.9f, 0.6f));
    }
}

void BuildChurch(Bench& b, Random& rng, float x0, float z0)
{
    TownStyle st = { { 0.86f, 0.83f, 0.76f }, { 0.7f, 0.66f, 0.58f }, { 0.5f, 0.48f, 0.44f }, true, false };
    float w = 12, d = 22;
    float g = Max(Ground(b, x0, z0), Ground(b, x0 + w, z0 + d));
    float y0 = g + 0.03f;
    TownGround = g;
    TownSlab(b, V(x0 + w * 0.5f, y0 - 0.45f, z0 + d * 0.5f), V(w + 0.6f, 0.9f, d + 0.6f), st.Base, MaterialConcrete, 1, true);
    const int sideKinds[8] = { 0, 1, 0, 1, 0, 1, 0, 0 };
    for (int level = 0; level < 2; level++)
    {
        float y = y0 + level * StoreyHeight;
        int front[4] = { 0, level == 0 ? 2 : 1, 0, 0 };
        if (level == 0) { front[1] = 2; front[2] = 2; }
        TownWall(b, rng, st, V(x0, 0, z0), V(x0 + w, 0, z0), y, front, 4, -1);
        int back[4] = { 0, 0, 0, 0 };
        TownWall(b, rng, st, V(x0, 0, z0 + d - WallThick), V(x0 + w, 0, z0 + d - WallThick), y, back, 4, 1);
        TownWall(b, rng, st, V(x0, 0, z0 + WallThick), V(x0, 0, z0 + d - WallThick), y, sideKinds, 8, -1);
        TownWall(b, rng, st, V(x0 + w - WallThick, 0, z0 + WallThick), V(x0 + w - WallThick, 0, z0 + d - WallThick), y, sideKinds, 8, 1);
    }
    TownSlab(b, V(x0 + w * 0.5f, y0 - 0.1f, z0 + d * 0.5f), V(w - 0.2f, 0.12f, d - 0.2f), st.Trim, MaterialTiles, 0.8f, true);
    AddRoom(V(x0 + 0.12f, y0 - 0.3f, z0 + 0.12f), V(x0 + w - 0.12f, y0 + 2 * StoreyHeight + w * 0.3f, z0 + d - 0.12f));
    float top = y0 + 2 * StoreyHeight, rise = w * 0.38f, half = w * 0.5f + 0.5f, slope = Sqrt(half * half + rise * rise);
    for (int s = -1; s <= 1; s += 2)
    {
        Vec c = V(x0 + w * 0.5f + s * half * 0.5f, top + rise * 0.5f, z0 + d * 0.5f);
        Vec dn = Normalize(V(s * half, -rise, 0)), along = V(0, 0, 1);
        Vec nrm = Normalize(Cross(along, dn));
        if (nrm.Y < 0) nrm = Mul(nrm, -1);
        Surface(Static(b, Orient(dn, nrm, along, c, V(slope, 0.16f, d + 0.8f)), 0.45f, 0.24f, 0.18f, MeshCube), MaterialRoof, 0.5f);
    }
    for (int k = 0; k < 5; k++)
    {
        float hgt = rise * (1 - k / 5.0f);
        Static(b, Place(V(x0 + w * 0.5f, top + hgt * 0.5f, z0 + 0.12f), V(w * (1 - k / 5.0f) * 0.95f, hgt, WallThick)), st.Wall[0], st.Wall[1], st.Wall[2], MeshCube);
        Static(b, Place(V(x0 + w * 0.5f, top + hgt * 0.5f, z0 + d - 0.12f), V(w * (1 - k / 5.0f) * 0.95f, hgt, WallThick)), st.Wall[0], st.Wall[1], st.Wall[2], MeshCube);
    }
    Static(b, Orient(V(1, 0, 0), V(0, 0, 1), V(0, -1, 0), V(x0 + w * 0.5f, top + rise * 0.45f, z0 - 0.02f), V(1.6f, 0.1f, 1.6f)), 0.12f, 0.2f, 0.3f, MeshCylinder);
    for (int row = 0; row < 7; row++)
        for (int s = -1; s <= 1; s += 2)
        {
            Vec c = V(x0 + w * 0.5f + s * 2.6f, y0 + 0.45f, z0 + 4.5f + row * 2.0f);
            bool tipped = rng.Unit() < 0.25f;
            if (tipped) Furniture(b, Add(c, V(0, -0.25f, 0.3f)), V(3.6f, 0.5f, 0.3f), 0.38f, 0.26f, 0.17f, MaterialWood, 2, true);
            else Furniture(b, c, V(3.6f, 0.1f, 0.5f), 0.38f, 0.26f, 0.17f, MaterialWood, 2, true);
        }
    Furniture(b, V(x0 + w * 0.5f, y0 + 0.6f, z0 + d - 2.2f), V(3.0f, 1.2f, 1.2f), 0.75f, 0.72f, 0.66f, MaterialConcrete, 1, true);
    BuildDebris(b, rng, V(x0 + w * 0.5f, y0, z0 + d * 0.5f), 4, 25);
    float tx0 = x0 - 5.0f, tz0 = z0 - 0.5f, tw = 5.0f;
    TownStyle ts = st;
    ts.Pitched = false;
    for (int level = 0; level < 5; level++)
    {
        float y = y0 + level * StoreyHeight;
        int k1[2] = { level == 0 ? 2 : level == 4 ? 4 : 0, level == 4 ? 4 : 1 };
        int k2[2] = { level == 4 ? 4 : 1, level == 4 ? 4 : 0 };
        TownWall(b, rng, ts, V(tx0, 0, tz0), V(tx0 + tw, 0, tz0), y, k1, 2, -1);
        TownWall(b, rng, ts, V(tx0, 0, tz0 + tw - WallThick), V(tx0 + tw, 0, tz0 + tw - WallThick), y, k2, 2, 1);
        TownWall(b, rng, ts, V(tx0, 0, tz0 + WallThick), V(tx0, 0, tz0 + tw - WallThick), y, k2, 2, -1);
        int inner[2] = { 0, 0 };
        TownWall(b, rng, ts, V(tx0 + tw - WallThick, 0, tz0 + WallThick), V(tx0 + tw - WallThick, 0, tz0 + tw - WallThick), y, level == 4 ? k2 : inner, 2, 1);
        StairPlan ts2 = PlanStairs(tx0 + tw, tz0 - 0.15f);
        if (level < 4)
        {
            float sx0, sx1, sz, sd;
            FlightOf(ts2, level, sx0, sx1, sz, sd);
            BuildStairs(b, sx0, sx1, sz, sd, y, StoreyHeight);
        }
        if (level > 0)
        {
            float hx0, hx1, hz, hd;
            FlightOf(ts2, level - 1, hx0, hx1, hz, hd);
            SlabWithHole(b, y, tx0 + WallThick, tx0 + tw - WallThick, tz0 + WallThick, tz0 + tw - WallThick, hx0, hx1, ts2.S - 0.05f, ts2.S + StairRun + 0.05f, floorC(), MaterialWood, 1.4f, false);
        }
    }
    float ty = y0 + 5 * StoreyHeight;
    AddPost(V(tx0 + 1.5f, ty, tz0 + 1.2f), 1);
    AddRoom(V(tx0 + 0.12f, y0 - 0.3f, tz0 + 0.12f), V(tx0 + tw - 0.12f, ty - 3.2f, tz0 + tw - 0.12f));
    TownSlab(b, V(tx0 + (tw - 1.3f) * 0.5f, ty - 0.1f, tz0 + tw * 0.5f), V(tw - 1.3f, 0.2f, tw), st.Trim, MaterialConcrete, 1, true);
    Surface(Static(b, Place(V(tx0 + tw * 0.5f, ty + 2.6f, tz0 + tw * 0.5f), V(tw * 1.1f, 5.2f, tw * 1.1f)), 0.45f, 0.24f, 0.18f, MeshCone), MaterialRoof, 0.6f);
    for (int i = 0; i < 4; i++)
        TownSlab(b, V(i % 2 ? tx0 + tw - 0.3f : tx0 + 0.3f, ty + 0.7f, i / 2 ? tz0 + tw - 0.3f : tz0 + 0.3f), V(0.6f, 1.4f, 0.6f), st.Wall, MaterialConcrete, 0.8f, true);
    SetItem(Static(b, Place(V(tx0 + tw * 0.5f, y0 + 4 * StoreyHeight + 1.6f, tz0 + tw * 0.5f), V(1.1f, 1.2f, 1.1f)), 0.42f, 0.32f, 0.16f, MeshCone), 1, 3, 2.6f);
    Static(b, Place(V(tx0 + tw * 0.5f, ty + 5.6f, tz0 + tw * 0.5f), V(0.12f, 1.4f, 0.12f)), 0.3f, 0.3f, 0.3f, MeshCylinder);
    Static(b, Place(V(tx0 + tw * 0.5f, ty + 5.9f, tz0 + tw * 0.5f), V(0.8f, 0.12f, 0.12f)), 0.3f, 0.3f, 0.3f, MeshCube);
}

const Vec GasTankPos[2] = { { 25.0f, 6.15f, -462.2f }, { 30.8f, 6.15f, -462.2f } };
inline Vec NorthTunnelGatePos() { return V(RoadX(-248.0f), RoadLevel(-248.0f), -248.0f); }

void BuildGasStation(Bench& b, Random& rng, float x, float z)
{
    float g = Ground(b, x, z);
    for (int i = 0; i < 4; i++)
        TownSlab(b, V(x + (i % 2 ? 4.5f : -4.5f), g + 2.4f, z + (i / 2 ? 3.0f : -3.0f)), V(0.4f, 4.8f, 0.4f), floorC(), -1, 1, true);
    const float canopy[3] = { 0.82f, 0.82f, 0.8f };
    TownSlab(b, V(x, g + 4.95f, z), V(12.0f, 0.5f, 8.5f), canopy, MaterialMetal, 1.5f, false);
    Static(b, Place(V(x, g + 4.95f, z - 4.27f), V(12.0f, 0.5f, 0.05f)), 0.75f, 0.2f, 0.12f, MeshCube);
    Static(b, Place(V(x, g + 4.95f, z + 4.27f), V(12.0f, 0.5f, 0.05f)), 0.75f, 0.2f, 0.12f, MeshCube);
    for (int i = -1; i <= 1; i += 2)
    {
        Furniture(b, V(x + i * 2.0f, g + 0.9f, z), V(0.8f, 1.8f, 0.6f), 0.8f, 0.78f, 0.72f, MaterialMetal, 2, true);
        Static(b, Place(V(x + i * 2.0f, g + 1.3f, z - 0.31f), V(0.5f, 0.4f, 0.02f)), 0.08f, 0.1f, 0.1f, MeshCube);
        Static(b, Place(V(x + i * 2.0f, g + 0.1f, z), V(1.6f, 0.2f, 1.2f)), 0.55f, 0.55f, 0.52f, MeshRounded);
    }
    const float cradleC[3] = { 0.46f, 0.45f, 0.43f };
    for (int k = 0; k < 2; k++)
    {
        Vec tp = GasTankPos[k];
        float tg = Ground(b, tp.X, tp.Z);
        for (int s = -1; s <= 1; s += 2)
            TownSlab(b, V(tp.X + s * 1.15f, tg + 0.32f, tp.Z), V(0.36f, 0.64f, 1.7f), cradleC, MaterialConcrete, 1.0f, true);
        Static(b, Place(V(tp.X, tg + 0.08f, tp.Z), V(4.2f, 0.16f, 2.2f)), 0.32f, 0.31f, 0.29f, MeshCube);
    }
    TownStyle st = { { 0.85f, 0.85f, 0.8f }, { 0.75f, 0.2f, 0.12f }, { 0.4f, 0.4f, 0.4f }, false, true };
    BuildTownHouse(b, rng, x + 8.0f, z - 4.0f, 7.0f, 8.0f, 1, 2, st);
    BuildWreckCar(b, rng, V(x - 2.5f, 0, z + 1.5f), 0.3f, true);
    Static(b, Place(V(x - 7.5f, g + 3.0f, z - 5.0f), V(0.25f, 6.0f, 0.25f)), 0.3f, 0.3f, 0.3f, MeshCylinder);
    Static(b, Place(V(x - 7.5f, g + 6.3f, z - 5.0f), V(1.8f, 1.2f, 0.2f)), 0.75f, 0.2f, 0.12f, MeshRounded);
}

void BuildFountain(Bench& b, Vec c)
{
    float g = Ground(b, c.X, c.Z);
    const float stone[3] = { 0.7f, 0.67f, 0.6f };
    Surface(Static(b, Place(V(c.X, g + 0.35f, c.Z), V(6.0f, 0.7f, 6.0f)), stone[0], stone[1], stone[2], MeshCylinder), MaterialConcrete, 0.8f);
    Static(b, Place(V(c.X, g + 0.62f, c.Z), V(5.3f, 0.2f, 5.3f)), 0.18f, 0.25f, 0.2f, MeshCylinder);
    Surface(Static(b, Place(V(c.X, g + 1.4f, c.Z), V(0.8f, 2.0f, 0.8f)), stone[0], stone[1], stone[2], MeshTaper), MaterialConcrete, 1);
    Surface(Static(b, Place(V(c.X, g + 2.4f, c.Z), V(2.0f, 0.3f, 2.0f)), stone[0], stone[1], stone[2], MeshCylinder), MaterialConcrete, 1);
    AddOuter(*b.Fps, V(c.X, g + 0.35f, c.Z), V(5.0f, 0.7f, 5.0f));
    AddOuter(*b.Fps, V(c.X, g + 1.4f, c.Z), V(0.8f, 2.0f, 0.8f));
    AddOuter(*b.Fps, V(c.X, g + 2.4f, c.Z), V(2.0f, 0.3f, 2.0f));
}

void BuildCheckpoint(Bench& b, Random& rng, float x, float z)
{
    BuildSandbags(b, rng, V(x - 9, 0, z), V(x - 3.5f, 0, z), 3);
    BuildSandbags(b, rng, V(x + 3.5f, 0, z), V(x + 9, 0, z), 3);
    float g = Ground(b, x, z);
    Static(b, Place(V(x - 3.2f, g + 0.6f, z), V(0.3f, 1.2f, 0.3f)), 0.6f, 0.6f, 0.58f, MeshRounded);
    DrawItem* bar = Static(b, Orient(Normalize(V(1, 0.35f, 0)), Normalize(V(-0.35f, 1, 0)), V(0, 0, 1), V(x - 0.4f, g + 1.6f, z), V(6.0f, 0.12f, 0.12f)), 0.8f, 0.2f, 0.15f, MeshRounded);
    if (bar) bar->Params[1] = 0.8f;
    for (int i = 0; i < 4; i++) AddPost(V(x - 6.0f + i * 4.0f, Ground(b, x, z + 1.5f), z + 1.5f), 0);
    BuildBarbedWire(b, V(x - 16, 0, z + 2), V(x - 9.5f, 0, z + 2));
    BuildBarbedWire(b, V(x + 9.5f, 0, z + 2), V(x + 16, 0, z + 2));
    TownStyle st = { { 0.42f, 0.45f, 0.38f }, { 0.3f, 0.32f, 0.27f }, { 0.35f, 0.35f, 0.32f }, false, false };
    BuildTownHouse(b, rng, x + 10.5f, z - 5.0f, 3.2f, 3.2f, 1, 2, st);
}

void BuildCorpse(Bench& b, Random& rng, Vec at, float yaw, bool zombie)
{
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw));
    const float shirts[6][3] = { { 0.55f, 0.18f, 0.15f }, { 0.2f, 0.3f, 0.45f }, { 0.75f, 0.72f, 0.62f }, { 0.35f, 0.38f, 0.22f }, { 0.48f, 0.4f, 0.3f }, { 0.15f, 0.15f, 0.17f } };
    const float pantsC[4][3] = { { 0.18f, 0.2f, 0.28f }, { 0.35f, 0.3f, 0.22f }, { 0.12f, 0.12f, 0.12f }, { 0.4f, 0.38f, 0.32f } };
    const float* shirt = shirts[rng.Next() % 6];
    const float* pants = pantsC[rng.Next() % 4];
    bool soldier = !zombie && rng.Unit() < 0.4f;
    float skin[3] = { 0.55f, 0.4f, 0.32f };
    float tone = rng.Range(0.75f, 1.1f);
    if (zombie) { skin[0] = 0.4f; skin[1] = 0.45f; skin[2] = 0.36f; }
    float sr = shirt[0] * tone, sg = shirt[1] * tone, sb = shirt[2] * tone;
    if (soldier) { sr = 0.5f; sg = 0.44f; sb = 0.3f; }
    if (zombie) { sr *= 0.55f; sg *= 0.55f; sb *= 0.5f; }
    float g = at.Y > 0.01f ? at.Y : Ground(b, at.X, at.Z);
    Vec base = V(at.X, g, at.Z);
    bool faceDown = rng.Unit() < 0.5f;
    auto limb = [&](Vec from, Vec to, float w, float rr, float gg, float bb, int32_t mat) {
        DrawItem* d = IslandBeam(b, Add(base, from), Add(base, to), w, w * 0.85f, MeshCapsule, rr, gg, bb);
        if (mat >= 0) Surface(d, mat, 3);
    };
    auto at3 = [&](float x, float y, float z) { return Add(Add(Mul(r, x), Mul(f, z)), V(0, y, 0)); };
    limb(at3(0, 0.15f, -0.25f), at3(0, 0.16f, 0.35f), 0.42f, sr, sg, sb, MaterialFabric);
    float tilt = rng.Range(-0.25f, 0.25f);
    DrawItem* head = Static(b, Place(Add(base, at3(tilt, 0.13f, 0.62f)), V(0.22f, 0.22f, 0.26f)), skin[0], skin[1], skin[2], MeshSphere);
    (void)head;
    if (soldier) Static(b, Place(Add(base, at3(tilt, 0.2f, 0.64f)), V(0.27f, 0.16f, 0.3f)), 0.3f, 0.32f, 0.24f, MeshSphere);
    else if (rng.Unit() < 0.6f) Static(b, Place(Add(base, at3(tilt, 0.2f, 0.66f)), V(0.24f, 0.12f, 0.24f)), zombie ? 0.12f : 0.15f, zombie ? 0.1f : 0.1f, 0.08f, MeshSphere);
    float spread = rng.Range(0.3f, 1.0f);
    limb(at3(0.22f, 0.12f, 0.3f), at3(0.22f + spread * 0.55f, 0.08f, 0.3f - spread * 0.2f + (faceDown ? 0.3f : 0)), 0.13f, sr, sg, sb, MaterialFabric);
    limb(at3(0.22f + spread * 0.55f, 0.08f, 0.3f - spread * 0.2f + (faceDown ? 0.3f : 0)), at3(0.3f + spread * 0.75f, 0.07f, 0.0f + spread * 0.3f), 0.1f, skin[0], skin[1], skin[2], -1);
    if (!(zombie && rng.Unit() < 0.35f))
    {
        float up = rng.Unit() < 0.5f ? 1.0f : -0.4f;
        limb(at3(-0.22f, 0.12f, 0.3f), at3(-0.45f, 0.08f, 0.3f + up * 0.45f), 0.13f, sr, sg, sb, MaterialFabric);
        limb(at3(-0.45f, 0.08f, 0.3f + up * 0.45f), at3(-0.5f, 0.07f, 0.3f + up * 0.85f), 0.1f, skin[0], skin[1], skin[2], -1);
    }
    float bend = rng.Range(0.1f, 0.5f);
    limb(at3(0.12f, 0.12f, -0.3f), at3(0.18f + bend * 0.4f, 0.1f, -0.72f), 0.17f, pants[0], pants[1], pants[2], MaterialFabric);
    limb(at3(0.18f + bend * 0.4f, 0.1f, -0.72f), at3(0.2f, 0.09f, -1.1f), 0.14f, pants[0], pants[1], pants[2], MaterialFabric);
    limb(at3(-0.12f, 0.12f, -0.3f), at3(-0.16f, 0.1f, -0.75f), 0.17f, pants[0], pants[1], pants[2], MaterialFabric);
    limb(at3(-0.16f, 0.1f, -0.75f), at3(-0.15f, 0.09f, -1.15f), 0.14f, pants[0], pants[1], pants[2], MaterialFabric);
    Static(b, Place(Add(base, at3(0.2f, 0.08f, -1.18f)), V(0.12f, 0.12f, 0.24f)), 0.1f, 0.08f, 0.06f, MeshRounded);
    Static(b, Place(Add(base, at3(-0.15f, 0.08f, -1.22f)), V(0.12f, 0.12f, 0.24f)), 0.1f, 0.08f, 0.06f, MeshRounded);
    if (zombie)
    {
        for (int i = 0; i < 3; i++)
            Static(b, Place(Add(base, at3(rng.Range(-0.15f, 0.15f), 0.27f, rng.Range(-0.15f, 0.35f))), V(0.14f, 0.04f, 0.12f)), 0.12f, 0.03f, 0.02f, MeshRock);
    }
    BloodPool(b, rng, V(base.X, g, base.Z), rng.Range(0.6f, 1.2f));
}

void BuildRubble(Bench& b, Random& rng, Vec at, float size)
{
    float g = Ground(b, at.X, at.Z);
    int pieces = static_cast<int>(10 + size * 10);
    for (int i = 0; i < pieces; i++)
    {
        float a = rng.Range(0, 2 * Pi), d = Sqrt(rng.Unit()) * size;
        float h = (1 - d / size) * size * 0.45f;
        Vec p = V(at.X + Cos(a) * d, g + h * rng.Unit() + 0.05f, at.Z + Sin(a) * d);
        float roll = rng.Unit();
        if (roll < 0.6f)
        {
            float s = rng.Range(0.2f, 0.7f);
            Surface(Static(b, Place(p, V(s, s * 0.6f, s * rng.Range(0.7f, 1.3f))), 0.55f, 0.53f, 0.5f, MeshRock), MaterialConcrete, 0.8f);
        }
        else if (roll < 0.8f) Surface(Static(b, Rotated(Normalize(V(rng.Range(-1, 1), rng.Range(-1, 1), rng.Range(-1, 1))), rng.Range(0, 3), p, V(0.22f, 0.07f, 0.11f)), 0.55f, 0.28f, 0.2f, MeshCube), MaterialBrick, 2);
        else if (roll < 0.92f) Surface(Static(b, Rotated(Normalize(V(rng.Range(-1, 1), rng.Range(-0.3f, 0.3f), rng.Range(-1, 1))), rng.Range(0, 3), p, V(0.12f, 0.04f, rng.Range(0.8f, 1.8f))), 0.38f, 0.3f, 0.22f, MeshRounded), MaterialWood, 2);
        else IslandBeam(b, p, Add(p, V(rng.Range(-0.6f, 0.6f), rng.Range(0.3f, 0.9f), rng.Range(-0.6f, 0.6f))), 0.02f, 0.02f, MeshCylinder, 0.3f, 0.18f, 0.12f);
    }
}

void BuildStreetTrash(Bench& b, Random& rng, Vec at, float radius, int count)
{
    for (int i = 0; i < count; i++)
    {
        float a = rng.Range(0, 2 * Pi), d = Sqrt(rng.Unit()) * radius;
        Vec p = V(at.X + Cos(a) * d, 0, at.Z + Sin(a) * d);
        float g = Ground(b, p.X, p.Z) + 0.08f;
        float roll = rng.Unit();
        if (roll < 0.3f) Static(b, Place(V(p.X, g + 0.06f, p.Z), V(rng.Range(0.25f, 0.5f), 0.18f, rng.Range(0.25f, 0.45f))), 0.12f, 0.12f, 0.13f, MeshRock);
        else if (roll < 0.55f) Static(b, Place(V(p.X, g + 0.01f, p.Z), V(rng.Range(0.15f, 0.35f), 0.01f, rng.Range(0.2f, 0.3f))), 0.8f, 0.78f, 0.7f, MeshCube);
        else if (roll < 0.7f) SetItem(Static(b, Orient(V(1, 0, 0), V(0, 0, 1), V(0, -1, 0), V(p.X, g + 0.04f, p.Z), V(0.07f, 0.12f, 0.07f)), rng.Range(0.3f, 0.7f), 0.2f, 0.15f, MeshCylinder), 1, 3, 2.4f);
        else if (roll < 0.74f)
        {
            Static(b, Orient(V(1, 0, 0), V(0, 1, 0), V(0, 0, 1), V(p.X, g + 0.1f, p.Z), V(0.7f, 0.22f, 0.7f)), 0.05f, 0.05f, 0.05f, MeshCylinder);
        }
        else
        {
            float aa = rng.Range(0, 2 * Pi);
            Vec o = Normalize(V(Cos(aa), 0.9f, Sin(aa)));
            Vec rr = Normalize(Cross(V(0, 1, 0), o));
            for (int k = 0; k < 4; k++)
            {
                Vec oo = Normalize(Add(o, V(rng.Range(-0.5f, 0.5f), 0, rng.Range(-0.5f, 0.5f))));
                Vec r2 = Normalize(Cross(V(0, 1, 0), oo));
                Static(b, Orient(r2, Cross(oo, r2), oo, V(p.X, g - 0.06f, p.Z), V(0.9f, 0.6f, 0.6f)), 0.16f, 0.24f, 0.08f, MeshFrond);
            }
            (void)rr;
        }
    }
}

void BuildBarricade(Bench& b, Random& rng, Vec at, float yaw)
{
    float g = Ground(b, at.X, at.Z);
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw));
    for (int i = 0; i < 5; i++)
    {
        Vec c = Add(V(at.X, g, at.Z), Add(Mul(r, rng.Range(-2.5f, 2.5f)), V(0, rng.Range(0.3f, 1.0f), rng.Range(-0.3f, 0.3f))));
        Surface(Static(b, Rotated(Normalize(V(rng.Range(-1, 1), rng.Range(-1, 1), rng.Range(-1, 1))), rng.Range(0, 2), c, V(rng.Range(0.6f, 1.4f), rng.Range(0.4f, 0.9f), rng.Range(0.6f, 1.2f))), 0.4f, 0.3f, 0.22f, MeshRounded), MaterialWood, 2);
    }
    for (int i = 0; i < 3; i++)
        Surface(Static(b, Place(Add(V(at.X, g + 0.45f, at.Z), Mul(r, -3.2f + i * 0.75f)), V(0.6f, 0.9f, 0.6f)), 0.3f, 0.3f, 0.32f, MeshTaper), MaterialRust, 1.5f);
    AddOuter(*b.Fps, V(at.X, g + 0.7f, at.Z), V(Abs(r.X) * 6 + 0.6f, 1.4f, Abs(r.Z) * 6 + 0.6f));
    for (int i = -1; i <= 1; i += 2) AddPost(Add(V(at.X, g, at.Z), Add(Mul(r, i * 1.5f), Mul(f, 1.4f))), 0);
}

void BuildJersey(Bench& b, Vec at, float yaw)
{
    float g = Ground(b, at.X, at.Z);
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw));
    Surface(Static(b, Orient(r, V(0, 1, 0), f, V(at.X, g + 0.2f, at.Z), V(0.62f, 0.4f, 3.0f)), 0.6f, 0.58f, 0.54f, MeshRounded), MaterialConcrete, 1);
    Surface(Static(b, Orient(r, V(0, 1, 0), f, V(at.X, g + 0.6f, at.Z), V(0.3f, 0.5f, 3.0f)), 0.62f, 0.6f, 0.56f, MeshRounded), MaterialConcrete, 1);
    for (int i = 0; i < 3; i++) Static(b, Orient(r, V(0, 1, 0), f, Add(V(at.X, g + 0.62f, at.Z), Mul(f, -1.0f + i)), V(0.32f, 0.08f, 0.5f)), 0.75f, 0.2f, 0.12f, MeshCube);
    AddOuter(*b.Fps, V(at.X, g + 0.45f, at.Z), V(Abs(f.X) * 3 + Abs(r.X) * 0.62f, 0.9f, Abs(f.Z) * 3 + Abs(r.Z) * 0.62f));
}

void BuildBus(Bench& b, Vec at, float yaw)
{
    float g = Ground(b, at.X, at.Z);
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw)), u = V(0, 1, 0);
    auto part = [&](float x, float y, float z, float sx, float sy, float sz, float c) {
        Surface(Static(b, Orient(r, u, f, Add(V(at.X, g + y, at.Z), Add(Mul(r, x), Mul(f, z))), V(sx, sy, sz)), c, c * 0.9f, c * 0.8f, MeshRounded), MaterialRust, 1.2f);
    };
    part(0, 0.9f, 0, 2.5f, 1.2f, 10.5f, 0.16f);
    for (int s = -1; s <= 1; s += 2)
        for (int k = 0; k < 6; k++) part(s * 1.2f, 2.05f, -4.5f + k * 1.8f, 0.1f, 1.1f, 0.25f, 0.12f);
    part(0, 2.7f, 0, 2.5f, 0.15f, 10.5f, 0.14f);
    for (int i = 0; i < 4; i++)
        Static(b, Orient(V(0, 1, 0), Cross(f, V(0, 1, 0)), f, Add(V(at.X, g + 0.32f, at.Z), Add(Mul(r, i % 2 ? 1.2f : -1.2f), Mul(f, i / 2 ? 3.6f : -3.6f))), V(0.9f, 0.3f, 0.9f)), 0.04f, 0.04f, 0.04f, MeshCylinder);
    AddOuter(*b.Fps, V(at.X, g + 1.4f, at.Z), V(Abs(f.X) * 10.5f + Abs(r.X) * 2.5f, 2.8f, Abs(f.Z) * 10.5f + Abs(r.Z) * 2.5f));
}

void BuildOverturnedCar(Bench& b, Random& rng, Vec at, float yaw)
{
    float g = Ground(b, at.X, at.Z);
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw)), down = V(0, -1, 0);
    Surface(Static(b, Orient(r, down, f, V(at.X, g + 0.75f, at.Z), V(1.8f, 0.62f, 4.3f)), 0.2f, 0.18f, 0.16f, MeshRounded), MaterialRust, 1.2f);
    Surface(Static(b, Orient(r, down, Mul(f, 1), V(at.X, g + 0.25f, at.Z), V(1.6f, 0.55f, 2.1f)), 0.18f, 0.16f, 0.14f, MeshRounded), MaterialRust, 1.2f);
    for (int i = 0; i < 4; i++)
        Static(b, Orient(V(0, 1, 0), Cross(f, V(0, 1, 0)), f, Add(V(at.X, g + 1.15f, at.Z), Add(Mul(r, i % 2 ? 0.82f : -0.82f), Mul(f, i / 2 ? 1.35f : -1.35f))), V(0.68f, 0.24f, 0.68f)), 0.05f, 0.05f, 0.05f, MeshCylinder);
    AddOuter(*b.Fps, V(at.X, g + 0.7f, at.Z), V(Abs(f.X) * 4.3f + Abs(r.X) * 1.8f, 1.4f, Abs(f.Z) * 4.3f + Abs(r.Z) * 1.8f));
    (void)rng;
}

void BuildFallenPole(Bench& b, Vec at, float yaw)
{
    float g = Ground(b, at.X, at.Z);
    Vec f = V(Cos(yaw), 0, Sin(yaw));
    Vec from = Add(V(at.X, g + 0.2f, at.Z), Mul(f, -7)), to = Add(V(at.X, g + 0.35f, at.Z), Mul(f, 7));
    Surface(IslandBeam(b, from, to, 0.28f, 0.28f, MeshTaper, 0.32f, 0.26f, 0.2f), MaterialWood, 1.5f);
    AddOuter(*b.Fps, V(at.X, g + 0.28f, at.Z), V(Abs(f.X) * 14 + 0.3f, 0.55f, Abs(f.Z) * 14 + 0.3f));
}

void BuildBench(Bench& b, Vec at, float yaw)
{
    float g = Ground(b, at.X, at.Z);
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw));
    Surface(Static(b, Orient(r, V(0, 1, 0), f, V(at.X, g + 0.45f, at.Z), V(1.8f, 0.06f, 0.45f)), 0.42f, 0.32f, 0.22f, MeshRounded), MaterialWood, 2);
    Surface(Static(b, Orient(r, V(0, 1, 0), f, Add(V(at.X, g + 0.75f, at.Z), Mul(f, -0.22f)), V(1.8f, 0.4f, 0.05f)), 0.42f, 0.32f, 0.22f, MeshRounded), MaterialWood, 2);
    for (int s = -1; s <= 1; s += 2) Static(b, Orient(r, V(0, 1, 0), f, Add(V(at.X, g + 0.22f, at.Z), Mul(r, s * 0.8f)), V(0.06f, 0.45f, 0.45f)), 0.15f, 0.15f, 0.15f, MeshCube);
    AddOuter(*b.Fps, V(at.X, g + 0.4f, at.Z), V(Abs(r.X) * 1.8f + Abs(f.X) * 0.5f, 0.8f, Abs(r.Z) * 1.8f + Abs(f.Z) * 0.5f));
}

void BuildBin(Bench& b, Vec at)
{
    float g = Ground(b, at.X, at.Z);
    Surface(Static(b, Place(V(at.X, g + 0.5f, at.Z), V(0.6f, 1.0f, 0.6f)), 0.2f, 0.3f, 0.24f, MeshTaper), MaterialMetal, 2);
    Static(b, Place(V(at.X, g + 1.02f, at.Z), V(0.66f, 0.05f, 0.66f)), 0.16f, 0.24f, 0.2f, MeshCylinder);
    AddOuter(*b.Fps, V(at.X, g + 0.5f, at.Z), V(0.6f, 1.0f, 0.6f));
}

void BuildContainer(Bench& b, Vec c, float len, bool alongZ, const float* col)
{
    Vec size = alongZ ? V(2.48f, 2.62f, len) : V(len, 2.62f, 2.48f);
    TownSlab(b, c, size, col, MaterialMetal, 1.3f, true);
    const float frameC[3] = { col[0] * 0.68f, col[1] * 0.68f, col[2] * 0.68f };
    int ribs = MaxI(4, static_cast<int>(len / 1.15f));
    for (int i = 0; i <= ribs; i++)
    {
        float u = -len * 0.46f + (len * 0.92f) * i / ribs;
        Vec rc = alongZ ? V(c.X, c.Y, c.Z + u) : V(c.X + u, c.Y, c.Z);
        Vec rs = alongZ ? V(2.56f, 2.46f, 0.08f) : V(0.08f, 2.46f, 2.56f);
        Static(b, Place(rc, rs), frameC[0], frameC[1], frameC[2], MeshCube);
    }
    for (int s = -1; s <= 1; s += 2)
        for (int k = -1; k <= 1; k += 2)
        {
            Vec bar = alongZ ? V(c.X + k * 0.48f, c.Y, c.Z + s * (len * 0.5f + 0.03f)) : V(c.X + s * (len * 0.5f + 0.03f), c.Y, c.Z + k * 0.48f);
            Static(b, Place(bar, V(0.06f, 2.38f, 0.06f)), 0.62f, 0.64f, 0.66f, MeshCylinder);
        }
}

void BuildGantryCrane(Bench& b, float xQuay, float zCenter)
{
    const float orange[3] = { 0.82f, 0.34f, 0.09f }, steel[3] = { 0.24f, 0.27f, 0.3f }, dark[3] = { 0.14f, 0.16f, 0.18f };
    float y = 3.64f;
    for (int ix = 0; ix < 2; ix++)
        for (int iz = -1; iz <= 1; iz += 2)
        {
            float lx = xQuay + 3.0f + ix * 12.0f, lz = zCenter + iz * 6.5f;
            TownSlab(b, V(lx, y + 1.2f, lz), V(1.6f, 2.4f, 1.6f), dark, MaterialMetal, 1.2f, true);
            Surface(IslandBeam(b, V(lx, y + 2.2f, lz), V(lx - ix * 1.4f, y + 18.0f, lz * 0.2f + zCenter * 0.8f), 0.85f, 0.68f, MeshCube, orange[0], orange[1], orange[2]), MaterialMetal, 1.1f);
        }
    for (int iz = -1; iz <= 1; iz += 2)
        TownSlab(b, V(xQuay + 8.5f, y + 9.2f, zCenter + iz * 5.2f), V(12.2f, 0.75f, 0.75f), orange, MaterialMetal, 1.1f, false);
    TownSlab(b, V(xQuay + 8.2f, y + 18.4f, zCenter), V(13.5f, 1.3f, 8.2f), steel, MaterialMetal, 1.2f, false);
    TownSlab(b, V(xQuay + 10.5f, y + 20.2f, zCenter), V(7.5f, 2.6f, 5.4f), dark, MaterialMetal, 1.3f, false);
    TownSlab(b, V(xQuay - 5.0f, y + 18.6f, zCenter), V(38.0f, 0.95f, 3.2f), orange, MaterialMetal, 1.0f, false);
    TownSlab(b, V(xQuay + 8.2f, y + 25.0f, zCenter), V(1.4f, 12.0f, 3.4f), orange, MaterialMetal, 1.0f, false);
    IslandBeam(b, V(xQuay + 8.2f, y + 30.5f, zCenter - 1.2f), V(xQuay - 21.0f, y + 19.0f, zCenter - 1.2f), 0.14f, 0.14f, MeshCylinder, 0.22f, 0.24f, 0.26f);
    IslandBeam(b, V(xQuay + 8.2f, y + 30.5f, zCenter + 1.2f), V(xQuay - 21.0f, y + 19.0f, zCenter + 1.2f), 0.14f, 0.14f, MeshCylinder, 0.22f, 0.24f, 0.26f);
    IslandBeam(b, V(xQuay + 8.2f, y + 30.5f, zCenter), V(xQuay + 18.5f, y + 19.0f, zCenter), 0.16f, 0.16f, MeshCylinder, 0.22f, 0.24f, 0.26f);
    float sx = xQuay - 14.5f;
    for (int k = -1; k <= 1; k += 2)
        Static(b, Place(V(sx, y + 13.8f, zCenter + k * 1.4f), V(0.06f, 9.2f, 0.06f)), 0.18f, 0.2f, 0.22f, MeshCylinder);
    TownSlab(b, V(sx, y + 9.0f, zCenter), V(2.6f, 0.55f, 6.2f), dark, MaterialMetal, 1.2f, false);
    Glow(Static(b, Place(V(xQuay - 23.5f, y + 19.3f, zCenter), V(0.45f, 0.45f, 0.45f)), 1.0f, 0.22f, 0.12f, MeshSphere), 1.4f);
}

void BuildGroundedFreighter(Bench& b, Random& rng)
{
    const float hullLow[3] = { 0.44f, 0.13f, 0.11f }, hullTop[3] = { 0.18f, 0.21f, 0.24f };
    const float deckC[3] = { 0.31f, 0.27f, 0.25f }, superC[3] = { 0.78f, 0.8f, 0.81f }, railC[3] = { 0.25f, 0.28f, 0.3f };
    const float cRed[3] = { 0.62f, 0.18f, 0.14f }, cBlue[3] = { 0.14f, 0.31f, 0.48f }, cTeal[3] = { 0.15f, 0.42f, 0.4f };
    float cx = -166.0f, deckY = 4.08f;
    TownSlab(b, V(cx, -1.6f, -469.0f), V(23.2f, 5.2f, 58.0f), hullLow, MaterialRust, 0.9f, true);
    TownSlab(b, V(cx, 2.48f, -469.0f), V(24.0f, 3.2f, 60.0f), hullTop, MaterialMetal, 0.9f, true);
    for (int k = 0; k < 4; k++)
    {
        float w = 22.0f - k * 4.6f, z = -437.5f + k * 3.6f;
        TownSlab(b, V(cx, 1.4f + k * 0.22f, z), V(w, 6.2f - k * 0.35f, 4.0f), hullTop, MaterialMetal, 1.0f, true);
    }
    TownSlab(b, V(cx, deckY + 1.1f, -430.0f), V(14.0f, 0.35f, 12.0f), deckC, MaterialRust, 1.1f, true);
    TownSlab(b, V(cx, deckY - 0.16f, -469.0f), V(23.6f, 0.32f, 60.0f), deckC, MaterialRust, 1.1f, true);
    TownSlab(b, V(-177.6f, deckY + 0.58f, -469.0f), V(0.45f, 1.16f, 59.0f), railC, MaterialMetal, 1.3f, true);
    TownSlab(b, V(-154.4f, deckY + 0.58f, -494.5f), V(0.45f, 1.16f, 15.0f), railC, MaterialMetal, 1.3f, true);
    TownSlab(b, V(-154.4f, deckY + 0.58f, -469.0f), V(0.45f, 1.16f, 23.8f), railC, MaterialMetal, 1.3f, true);
    TownSlab(b, V(-154.4f, deckY + 0.58f, -444.5f), V(0.45f, 1.16f, 13.0f), railC, MaterialMetal, 1.3f, true);
    const float gangZ[2] = { -484.5f, -454.5f };
    for (float gz : gangZ)
    {
        for (int step = 0; step < 4; step++)
        {
            float sx = -148.9f - step * 1.65f, sy = 3.64f + (step + 1) * 0.11f;
            TownSlab(b, V(sx, sy - 0.12f, gz), V(1.85f, 0.24f, 4.2f), railC, MaterialMetal, 1.4f, true);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            IslandBeam(b, V(-148.0f, 4.65f, gz + s * 2.05f), V(-154.8f, 5.1f, gz + s * 2.05f), 0.1f, 0.1f, MeshCylinder, 0.85f, 0.65f, 0.12f);
            for (int p = 0; p < 4; p++)
                Static(b, Place(V(-148.8f - p * 1.8f, 4.25f + p * 0.11f, gz + s * 2.05f), V(0.08f, 1.05f, 0.08f)), 0.85f, 0.65f, 0.12f, MeshCylinder);
        }
    }
    TownSlab(b, V(cx - 2.2f, deckY + 0.55f, -474.0f), V(11.0f, 1.1f, 12.5f), hullLow, MaterialRust, 1.2f, true);
    TownSlab(b, V(cx - 2.2f, deckY + 0.55f, -450.0f), V(11.0f, 1.1f, 12.5f), hullLow, MaterialRust, 1.2f, true);
    BuildContainer(b, V(cx - 3.0f, deckY + 2.41f, -474.0f), 11.5f, true, cRed);
    BuildContainer(b, V(cx + 5.2f, deckY + 1.31f, -468.5f), 9.5f, true, cBlue);
    BuildContainer(b, V(cx - 3.2f, deckY + 2.41f, -450.0f), 11.5f, true, cTeal);
    BuildContainer(b, V(cx + 5.0f, deckY + 1.31f, -445.0f), 8.5f, true, cRed);
    TownSlab(b, V(cx, deckY + 1.6f, -493.5f), V(19.0f, 3.2f, 11.5f), superC, MaterialMetal, 1.1f, true);
    TownSlab(b, V(cx, deckY + 4.6f, -494.0f), V(16.0f, 2.8f, 9.5f), superC, MaterialMetal, 1.1f, true);
    TownSlab(b, V(cx, deckY + 7.2f, -493.5f), V(18.5f, 2.4f, 8.2f), superC, MaterialMetal, 1.1f, true);
    for (int i = -3; i <= 3; i++)
    {
        DrawItem* win = Static(b, Place(V(cx + i * 2.3f, deckY + 7.4f, -489.35f), V(1.7f, 1.05f, 0.08f)), 0.05f, 0.1f, 0.13f, MeshCube);
        if (win) win->Params[1] = 1.9f;
    }
    TownSlab(b, V(cx, deckY + 10.6f, -496.5f), V(3.6f, 4.6f, 5.2f), cRed, MaterialMetal, 1.2f, false);
    TownSlab(b, V(cx, deckY + 12.6f, -496.5f), V(3.7f, 0.9f, 5.3f), hullTop, MaterialMetal, 1.2f, false);
    Static(b, Place(V(cx, deckY + 12.4f, -492.5f), V(0.22f, 8.0f, 0.22f)), 0.72f, 0.74f, 0.76f, MeshCylinder);
    Static(b, Place(V(cx, deckY + 15.8f, -492.5f), V(3.8f, 0.35f, 0.45f)), 0.85f, 0.86f, 0.88f, MeshRounded);
    BuildFireBarrel(b, V(-159.5f, deckY, -461.5f));
    for (int i = 0; i < 4; i++)
        BuildCorpse(b, rng, V(cx + rng.Range(-7.0f, 7.0f), deckY, rng.Range(-482.0f, -442.0f)), rng.Range(0, 6.28f), false);
    AddUnit(V(-160.5f, deckY, -481.0f), 0, 16, 10);
    AddUnit(V(-161.0f, deckY, -463.0f), 0, 11, 10);
    AddUnit(V(-162.0f, deckY, -448.0f), 0, 10, 10);
    AddUnit(V(-169.5f, deckY, -458.0f), 0, 10, 10, 1);
}

void BuildColdWarehouse(Bench& b, Random& rng, float x0, float z0)
{
    float w = 30.0f, d = 38.0f, x1 = x0 + w, z1 = z0 + d, y0 = 3.66f, wallH = 6.2f;
    const float wallC[3] = { 0.46f, 0.53f, 0.58f }, baseC[3] = { 0.35f, 0.37f, 0.38f }, roofC[3] = { 0.32f, 0.38f, 0.42f };
    TownGround = 3.64f;
    TownSlab(b, V((x0 + x1) * 0.5f, y0 - 0.15f, (z0 + z1) * 0.5f), V(w + 0.6f, 0.3f, d + 0.6f), baseC, MaterialConcrete, 1.0f, true);
    TownSlab(b, V(x0 + 0.2f, y0 + wallH * 0.5f, (z0 + z1) * 0.5f), V(0.4f, wallH, d), wallC, MaterialMetal, 1.2f, true);
    TownSlab(b, V((x0 + x1) * 0.5f, y0 + wallH * 0.5f, z0 + 0.2f), V(w, wallH, 0.4f), wallC, MaterialMetal, 1.2f, true);
    for (int s = -1; s <= 1; s += 2)
    {
        TownSlab(b, V((x0 + x1) * 0.5f + s * 9.25f, y0 + wallH * 0.5f, z1 - 0.2f), V(11.5f, wallH, 0.4f), wallC, MaterialMetal, 1.2f, true);
        TownSlab(b, V(x1 - 0.2f, y0 + wallH * 0.5f, (z0 + z1) * 0.5f + s * 11.25f), V(0.4f, wallH, 15.5f), wallC, MaterialMetal, 1.2f, true);
    }
    TownSlab(b, V((x0 + x1) * 0.5f, y0 + 5.1f, z1 - 0.2f), V(7.2f, 2.2f, 0.42f), roofC, MaterialMetal, 1.4f, true);
    TownSlab(b, V(x1 - 0.2f, y0 + 5.1f, (z0 + z1) * 0.5f), V(0.42f, 2.2f, 7.2f), roofC, MaterialMetal, 1.4f, true);
    for (int seg = 0; seg < 6; seg++)
    {
        float a0 = -Pi * 0.5f + seg * (Pi / 6.0f), a1 = a0 + (Pi / 6.0f), am = (a0 + a1) * 0.5f;
        Vec p0 = V((x0 + x1) * 0.5f + Sin(a0) * (w * 0.51f), y0 + wallH + Cos(a0) * 3.6f, (z0 + z1) * 0.5f);
        Vec p1 = V((x0 + x1) * 0.5f + Sin(a1) * (w * 0.51f), y0 + wallH + Cos(a1) * 3.6f, (z0 + z1) * 0.5f);
        Vec along = Normalize(Sub(p1, p0)), up = Normalize(V(Sin(am), Cos(am), 0));
        Surface(Static(b, Orient(along, up, V(0, 0, 1), Mul(Add(p0, p1), 0.5f), V(Length(Sub(p1, p0)) + 0.12f, 0.22f, d + 0.8f)), roofC[0], roofC[1], roofC[2], MeshCube), MaterialMetal, 0.9f);
    }
    AddRoom(V(x0 + 0.4f, y0 - 0.2f, z0 + 0.4f), V(x1 - 0.4f, y0 + wallH + 3.2f, z1 - 0.4f));
    for (int k = 0; k < 3; k++)
    {
        float px = x0 + 6.5f + k * 8.5f;
        Surface(Static(b, Segment(V(px, y0 + 5.6f, z0 + 1.2f), V(px, y0 + 5.6f, z1 - 1.2f), 0.42f, 0.42f, V(1, 0, 0)), 0.72f, 0.78f, 0.82f, MeshCylinder), MaterialMetal, 1.3f);
        BuildBulb(b, V(px, y0 + 5.1f, (z0 + z1) * 0.5f - 8.0f), y0 + 5.8f);
        BuildBulb(b, V(px, y0 + 5.1f, (z0 + z1) * 0.5f + 8.0f), y0 + 5.8f);
    }
    for (int row = 0; row < 3; row++)
    {
        Furniture(b, V(x0 + 8.5f, y0 + 0.52f, z0 + 8.5f + row * 10.0f), V(6.4f, 1.04f, 1.6f), 0.68f, 0.72f, 0.75f, MaterialMetal, 1.8f, true);
        BuildCrates(b, rng, V(x1 - 7.5f, y0, z0 + 8.5f + row * 10.0f));
    }
    AddUnit(V((x0 + x1) * 0.5f, y0, (z0 + z1) * 0.5f - 4.0f), 0, 11, 10);
    AddUnit(V(x1 - 4.5f, y0, (z0 + z1) * 0.5f + 5.0f), 0, 10, 10);
}

void BuildHarborRadarTower(Bench& b, Random& rng, float x0, float z0)
{
    float w = 14.0f, d = 14.0f, x1 = x0 + w, z1 = z0 + d, g = 3.64f, y0 = g + 0.03f;
    TownStyle st = { { 0.48f, 0.51f, 0.54f }, { 0.78f, 0.45f, 0.14f }, { 0.31f, 0.33f, 0.35f }, false, false };
    const float floorConcrete[3] = { 0.42f, 0.44f, 0.46f }, roofC[3] = { 0.36f, 0.38f, 0.4f };
    TownGround = g;
    TownSlab(b, V((x0 + x1) * 0.5f, y0 - 0.45f, (z0 + z1) * 0.5f), V(w + 0.8f, 0.9f, d + 0.8f), st.Base, MaterialConcrete, 1.0f, true);
    StairPlan stairs = PlanStairs(x1, z0);
    const int floors = 4;
    for (int f = 0; f < floors; f++)
    {
        float y = y0 + f * StoreyHeight;
        int south[5] = { 1, 0, f == 0 ? 2 : 1, 0, 1 };
        int north[5] = { 1, f == 3 ? 1 : 0, f == 0 ? 2 : 1, f == 3 ? 1 : 0, 1 };
        int west[5] = { 1, f == 3 ? 1 : 0, 1, f == 3 ? 1 : 0, 1 };
        int east[5] = { 0, 1, f == 0 ? 2 : 1, 0, 0 };
        TownWall(b, rng, st, V(x0, 0, z0), V(x1, 0, z0), y, south, 5, -1);
        TownWall(b, rng, st, V(x0, 0, z1 - WallThick), V(x1, 0, z1 - WallThick), y, north, 5, 1);
        TownWall(b, rng, st, V(x0, 0, z0 + WallThick), V(x0, 0, z1 - WallThick), y, west, 5, -1);
        TownWall(b, rng, st, V(x1 - WallThick, 0, z0 + WallThick), V(x1 - WallThick, 0, z1 - WallThick), y, east, 5, 1);
        if (f == 0)
            TownSlab(b, V((x0 + x1) * 0.5f, y0 - 0.06f, (z0 + z1) * 0.5f), V(w - 0.1f, 0.12f, d - 0.1f), floorConcrete, MaterialConcrete, 1.2f, true);
        else
            SlabWithHole(b, y, x0, x1, z0, z1, stairs.B0 - 0.05f, stairs.A1 + 0.05f, stairs.S - 0.05f, stairs.S + StairRun + 0.05f, floorConcrete, MaterialConcrete, 1.2f, true);
        if (f + 1 < floors)
        {
            float sx0, sx1, sz, sd;
            FlightOf(stairs, f, sx0, sx1, sz, sd);
            BuildStairs(b, sx0, sx1, sz, sd, y, StoreyHeight);
        }
        float cx = (x0 + stairs.B0) * 0.5f, cz = (z0 + z1) * 0.5f;
        Furniture(b, V(cx, y + 0.55f, cz), V(3.2f, 1.1f, 0.9f), 0.22f, 0.25f, 0.28f, MaterialMetal, 1.8f, true);
        Glow(Static(b, Place(V(cx, y + 1.25f, cz), V(2.4f, 0.36f, 0.08f)), 0.12f, 0.85f, 0.48f, MeshCube), 0.75f);
        BuildBulb(b, V(cx, y + StoreyHeight - 0.65f, cz), y + StoreyHeight - 0.22f);
    }
    float top = y0 + floors * StoreyHeight;
    AddRoom(V(x0 + 0.12f, y0 - 0.3f, z0 + 0.12f), V(x1 - 0.12f, top - 0.15f, z1 - 0.12f));
    float hx0 = stairs.A0, hx1 = stairs.A1, hz = 0, hd = 1;
    FlightOf(stairs, floors - 1, hx0, hx1, hz, hd);
    SlabWithHole(b, top, x0, x1, z0, z1, hx0, hx1, stairs.S - 0.05f, stairs.S + StairRun + 0.05f, roofC, MaterialConcrete, 1.0f, false);
    BuildStairs(b, hx0, hx1, hz, hd, top - StoreyHeight, StoreyHeight);
    for (int s = 0; s < 4; s++)
    {
        Vec c = s == 0 ? V((x0 + x1) * 0.5f, top + 0.48f, z0 + 0.12f) : s == 1 ? V((x0 + x1) * 0.5f, top + 0.48f, z1 - 0.12f)
            : s == 2 ? V(x0 + 0.12f, top + 0.48f, (z0 + z1) * 0.5f) : V(x1 - 0.12f, top + 0.48f, (z0 + z1) * 0.5f);
        Vec size = s < 2 ? V(w, 0.96f, 0.24f) : V(0.24f, 0.96f, d);
        TownSlab(b, c, size, st.Wall, MaterialConcrete, 0.9f, true);
    }
    Vec ped = V(x0 + 3.6f, top + 1.8f, z1 - 3.6f);
    TownSlab(b, ped, V(2.4f, 3.6f, 2.4f), st.Base, MaterialMetal, 1.2f, true);
    Surface(Static(b, Place(Add(ped, V(0, 2.5f, 0)), V(6.8f, 1.3f, 0.65f)), 0.85f, 0.42f, 0.12f, MeshRounded), MaterialMetal, 1.0f);
    Static(b, Place(Add(ped, V(0, 3.9f, 0)), V(0.16f, 3.2f, 0.16f)), 0.35f, 0.37f, 0.39f, MeshCylinder);
    Glow(Static(b, Place(Add(ped, V(0, 5.6f, 0)), V(0.36f, 0.36f, 0.36f)), 1.0f, 0.18f, 0.12f, MeshSphere), 1.6f);
    AddUnit(V(x0 + 4.5f, y0, z0 + 4.5f), 0, 16, 11);
    AddUnit(V(x0 + 4.2f, y0 + 2 * StoreyHeight, z0 + 4.2f), 0, 10, 11, 1);
    AddUnit(V(x0 + 4.5f, top, z0 + 3.2f), 0, 17, 11, 1);
    AddUnit(V(x0 + 7.2f, top, z0 + 5.8f), 0, 11, 11, 1);
}

void BuildSunkenHarbor(Bench& b, Random& rng)
{
    const float quayC[3] = { 0.39f, 0.4f, 0.41f }, wallC[3] = { 0.31f, 0.33f, 0.35f }, hazardC[3] = { 0.84f, 0.64f, 0.12f };
    const float cOrange[3] = { 0.72f, 0.33f, 0.12f }, cNavy[3] = { 0.16f, 0.28f, 0.44f }, cRust[3] = { 0.48f, 0.23f, 0.16f };
    float y = 3.64f;
    TownSlab(b, V(-93.0f, y - 0.35f, -455.0f), V(110.0f, 0.7f, 126.0f), quayC, MaterialConcrete, 0.6f, true);
    TownSlab(b, V(-147.6f, -0.35f, -455.0f), V(1.2f, 8.0f, 126.0f), wallC, MaterialConcrete, 0.8f, true);
    TownSlab(b, V(-81.0f, -0.35f, -517.6f), V(86.0f, 8.0f, 1.2f), wallC, MaterialConcrete, 0.8f, true);
    Static(b, Place(V(-147.2f, y + 0.04f, -455.0f), V(0.55f, 0.06f, 124.0f)), hazardC[0], hazardC[1], hazardC[2], MeshCube);
    for (float z = -510.0f; z <= -398.0f; z += 14.0f)
    {
        Vec bol = V(-146.6f, y + 0.38f, z);
        Surface(Static(b, Place(bol, V(0.55f, 0.76f, 0.55f)), 0.16f, 0.17f, 0.18f, MeshCylinder), MaterialMetal, 1.5f);
        Static(b, Place(Add(bol, V(0, 0.36f, 0)), V(0.75f, 0.16f, 0.75f)), 0.18f, 0.19f, 0.2f, MeshCylinder);
        AddOuter(*b.Fps, bol, V(0.55f, 0.76f, 0.55f));
        Static(b, Place(V(-148.35f, 1.8f, z + 5.0f), V(0.65f, 2.6f, 1.1f)), 0.08f, 0.08f, 0.09f, MeshCylinder);
    }
    {
        FpsState& s = *b.Fps;
        Surface(IslandBeam(b, V(-56.0f, 3.56f, -392.0f), V(-56.0f, 5.16f, -372.0f), 18.0f, 0.24f, MeshCube, 0.36f, 0.35f, 0.33f), MaterialAsphalt, 0.4f);
        if (s.RampCount < MaxRamps) s.Ramps[s.RampCount++] = { -65.0f, -47.0f, -392.0f, -372.0f, 3.64f, 5.22f };
        Surface(IslandBeam(b, V(-41.0f, 3.36f, -536.0f), V(-41.0f, 3.58f, -518.0f), 14.0f, 0.24f, MeshCube, 0.38f, 0.37f, 0.34f), MaterialConcrete, 0.7f);
        if (s.RampCount < MaxRamps) s.Ramps[s.RampCount++] = { -48.0f, -34.0f, -536.0f, -518.0f, 3.4f, 3.64f };
    }
    TownSlab(b, V(-136.0f, 1.2f, -534.0f), V(16.0f, 4.9f, 34.0f), wallC, MaterialConcrete, 0.7f, true);
    for (int i = 0; i < 16; i++)
    {
        float side = i % 2 ? 1.0f : -1.0f, rz = -550.0f + (i / 2) * 4.2f;
        Surface(Static(b, Place(V(-136.0f + side * 9.2f, 0.8f, rz), V(3.8f, 2.8f, 3.6f)), 0.28f, 0.29f, 0.3f, MeshRock), MaterialConcrete, 0.9f);
    }
    {
        Vec lh = V(-136.0f, y, -544.0f);
        TownSlab(b, Add(lh, V(0, 1.1f, 0)), V(6.4f, 2.2f, 6.4f), wallC, MaterialConcrete, 1.0f, true);
        for (int band = 0; band < 5; band++)
        {
            float r0 = 4.4f - band * 0.35f, by = y + 2.2f + band * 2.8f + 1.4f;
            bool red = (band % 2) == 0;
            Surface(Static(b, Place(V(lh.X, by, lh.Z), V(r0, 2.82f, r0)), red ? 0.76f : 0.88f, red ? 0.16f : 0.87f, red ? 0.13f : 0.84f, MeshCylinder), MaterialConcrete, 1.1f);
        }
        AddOuter(*b.Fps, V(lh.X, y + 8.5f, lh.Z), V(4.2f, 15.0f, 4.2f));
        Static(b, Place(V(lh.X, y + 16.4f, lh.Z), V(4.2f, 0.32f, 4.2f)), 0.16f, 0.18f, 0.2f, MeshCylinder);
        DrawItem* glass = Static(b, Place(V(lh.X, y + 17.6f, lh.Z), V(2.5f, 2.2f, 2.5f)), 1.0f, 0.86f, 0.45f, MeshCylinder);
        Glow(glass, 1.8f);
        Surface(Static(b, Place(V(lh.X, y + 19.3f, lh.Z), V(3.1f, 1.3f, 3.1f)), 0.68f, 0.14f, 0.12f, MeshCone), MaterialMetal, 1.2f);
        BuildBulb(b, V(lh.X, y + 17.6f, lh.Z), y + 18.5f);
    }
    BuildGroundedFreighter(b, rng);
    BuildGantryCrane(b, -146.0f, -480.0f);
    BuildGantryCrane(b, -146.0f, -448.0f);
    BuildColdWarehouse(b, rng, -118.0f, -506.0f);
    BuildHarborRadarTower(b, rng, -82.0f, -436.0f);
    BuildContainer(b, V(-131.0f, y + 1.31f, -496.0f), 12.0f, true, cOrange);
    BuildContainer(b, V(-131.0f, y + 3.93f, -496.0f), 12.0f, true, cNavy);
    BuildContainer(b, V(-131.0f, y + 1.31f, -464.0f), 12.0f, true, cNavy);
    BuildContainer(b, V(-131.0f, y + 1.31f, -430.0f), 12.0f, true, cRust);
    BuildContainer(b, V(-104.0f, y + 1.31f, -446.0f), 12.0f, false, cOrange);
    BuildContainer(b, V(-104.0f, y + 1.31f, -416.0f), 12.0f, false, cNavy);
    BuildContainer(b, V(-62.0f, y + 1.31f, -486.0f), 12.0f, true, cRust);
    BuildContainer(b, V(-58.5f, y + 1.31f, -486.0f), 12.0f, true, cOrange);
    const float masts[4][2] = { { -138.0f, -510.0f }, { -138.0f, -412.0f }, { -52.0f, -504.0f }, { -52.0f, -412.0f } };
    for (const auto& m : masts)
    {
        Static(b, Place(V(m[0], y + 6.5f, m[1]), V(0.32f, 13.0f, 0.32f)), 0.25f, 0.27f, 0.29f, MeshTaper);
        AddOuter(*b.Fps, V(m[0], y + 6.5f, m[1]), V(0.45f, 13.0f, 0.45f));
        Glow(Static(b, Place(V(m[0], y + 13.1f, m[1]), V(1.6f, 0.42f, 0.7f)), 1.0f, 0.92f, 0.76f, MeshRounded), 1.3f);
    }
    BuildFireBarrel(b, V(-124.0f, y, -472.0f));
    BuildFireBarrel(b, V(-66.0f, y, -442.0f));
    AddUnit(V(-126.0f, y, -482.0f), 0, 10, 10);
    AddUnit(V(-126.0f, y, -452.0f), 0, 16, 10);
    AddUnit(V(-96.0f, y, -456.0f), 0, 10, 10);
    AddUnit(V(-64.0f, y, -464.0f), 0, 11, 10);
}

void BuildNorthTunnelPortal(Bench& b, Random& rng)
{
    Vec gp = NorthTunnelGatePos();
    const float conc[3] = { 0.43f, 0.44f, 0.42f }, dark[3] = { 0.22f, 0.24f, 0.26f }, rock[3] = { 0.31f, 0.3f, 0.27f };
    for (int s = -1; s <= 1; s += 2)
    {
        TownSlab(b, V(gp.X + s * 9.4f, gp.Y + 4.4f, gp.Z), V(8.0f, 8.8f, 5.4f), conc, MaterialConcrete, 0.8f, true);
        TownSlab(b, V(gp.X + s * 5.75f, gp.Y + 3.2f, gp.Z), V(0.75f, 6.4f, 5.8f), dark, MaterialMetal, 1.2f, true);
        Surface(Static(b, Place(V(gp.X + s * 15.5f, gp.Y + 5.2f, gp.Z + 1.5f), V(9.5f, 11.0f, 10.0f)), rock[0], rock[1], rock[2], MeshRock), MaterialConcrete, 0.6f);
        BuildSandbags(b, rng, V(gp.X + s * 6.5f, 0, gp.Z - 5.2f), V(gp.X + s * 11.5f, 0, gp.Z - 5.2f), 3);
        Glow(Static(b, Place(V(gp.X + s * 5.6f, gp.Y + 5.6f, gp.Z - 2.95f), V(0.32f, 0.32f, 0.16f)), 1.0f, 0.32f, 0.08f, MeshSphere), 1.3f);
    }
    TownSlab(b, V(gp.X, gp.Y + 7.4f, gp.Z), V(26.0f, 2.8f, 5.8f), conc, MaterialConcrete, 0.8f, true);
    Surface(Static(b, Place(V(gp.X, gp.Y + 10.8f, gp.Z + 1.8f), V(30.0f, 5.5f, 11.0f)), rock[0], rock[1], rock[2], MeshRock), MaterialConcrete, 0.6f);
    AddUnit(V(gp.X - 3.2f, gp.Y, gp.Z - 6.5f), 0, 16, 3);
    AddUnit(V(gp.X + 3.2f, gp.Y, gp.Z - 6.5f), 0, 11, 3);
    AddUnit(V(gp.X + 8.0f, gp.Y, gp.Z - 6.2f), 0, 18, 3);
}

void BuildTown(Bench& b, Random& rng)
{
    TownHouseCount = 0;
    const TownStyle palette[6] = {
        { { 0.66f, 0.45f, 0.33f }, { 0.82f, 0.8f, 0.74f }, { 0.36f, 0.33f, 0.3f }, true, false },
        { { 0.4f, 0.56f, 0.52f }, { 0.8f, 0.8f, 0.76f }, { 0.34f, 0.34f, 0.32f }, false, false },
        { { 0.72f, 0.62f, 0.38f }, { 0.45f, 0.32f, 0.22f }, { 0.36f, 0.33f, 0.28f }, true, true },
        { { 0.7f, 0.68f, 0.62f }, { 0.28f, 0.38f, 0.48f }, { 0.33f, 0.33f, 0.32f }, false, true },
        { { 0.6f, 0.36f, 0.32f }, { 0.8f, 0.78f, 0.72f }, { 0.33f, 0.3f, 0.28f }, true, false },
        { { 0.46f, 0.52f, 0.62f }, { 0.82f, 0.82f, 0.78f }, { 0.34f, 0.34f, 0.34f }, false, false },
    };
    for (int side = -1; side <= 1; side += 2)
    {
        float z = -462;
        while (z < -262)
        {
            float d = rng.Range(9.0f, 12.5f);
            if (z + d > -384.0f && z < -338.0f) { z = -338.0f; continue; }
            if (side > 0 && z + d > -320 && z < -304) { z = -304; continue; }
            float w = rng.Range(9.0f, 11.5f);
            float x0 = side < 0 ? -9.0f - w : 9.0f;
            int floors = rng.Unit() < 0.3f ? 3 : 2;
            if (z < -440) floors = 1 + (rng.Unit() < 0.5f ? 1 : 0);
            const TownStyle& st = palette[rng.Next() % 6];
            if (!(side > 0 && z < -440)) BuildTownHouse(b, rng, x0, z, w, d - 1.2f, floors, side < 0 ? 3 : 2, st);
            z += d + rng.Range(1.0f, 3.5f);
        }
    }
    for (int side = -1; side <= 1; side += 2)
        for (int row = -1; row <= 1; row += 2)
        {
            float x = side < 0 ? -95.0f : 24.5f;
            float limit = side < 0 ? -26.0f : 95.0f;
            while (x < limit)
            {
                float w = rng.Range(9.0f, 12.0f);
                if (x + w > limit) break;
                float d = rng.Range(9.0f, 11.0f);
                float z0 = row < 0 ? -369.0f - d : -351.0f;
                bool church = side < 0 && row > 0 && x > -50;
                bool harborRoad = side < 0 && row < 0 && x + w > -67.0f && x < -45.0f;
                bool school = side > 0 && row > 0 && x < 62;
                bool grandHotel = side > 0 && row > 0 && x + w > 64.0f;
                if (!church && !harborRoad && !school && !grandHotel)
                    BuildTownHouse(b, rng, x, z0, w, d, rng.Unit() < 0.35f ? 3 : 2, row < 0 ? 1 : 0, palette[rng.Next() % 6]);
                x += w + rng.Range(1.5f, 4.0f);
            }
        }
    BuildChurch(b, rng, -40.0f, -347.0f);
    {
        TownStyle st = { { 0.88f, 0.84f, 0.7f }, { 0.4f, 0.55f, 0.4f }, { 0.45f, 0.42f, 0.36f }, false, false };
        BuildTownHouse(b, rng, 26.0f, -349.0f, 34.0f, 10.0f, 2, 0, st);
        float sy = Ground(b, 42.0f, -344.0f) + 0.05f;
        Furniture(b, V(42.0f, sy + 0.55f, -344.0f), V(2.8f, 1.1f, 0.95f), 0.2f, 0.23f, 0.22f, MaterialMetal, 1.8f, true);
        Glow(Static(b, Place(V(41.4f, sy + 1.28f, -344.0f), V(0.85f, 0.42f, 0.45f)), 0.14f, 0.9f, 0.42f, MeshRounded), 0.95f);
        Glow(Static(b, Place(V(42.6f, sy + 1.24f, -344.0f), V(0.75f, 0.34f, 0.42f)), 0.95f, 0.52f, 0.14f, MeshRounded), 0.85f);
        Static(b, Place(V(43.2f, sy + 5.2f, -350.2f), V(0.08f, 10.4f, 0.08f)), 0.32f, 0.34f, 0.36f, MeshCylinder);
        AddUnit(V(39.0f, sy, -344.0f), 0, 16, 12);
        AddUnit(V(45.5f, sy, -344.0f), 0, 13, 12);
        AddUnit(V(36.0f, sy + StoreyHeight, -347.2f), 0, 11, 12, 1);
    }
    {
        TownStyle st = { { 0.86f, 0.81f, 0.72f }, { 0.22f, 0.36f, 0.48f }, { 0.38f, 0.37f, 0.36f }, false, true };
        BuildTownHouse(b, rng, 66.0f, -350.0f, 26.0f, 16.0f, 3, 0, st);
        float hy = Ground(b, 79.0f, -351.0f);
        const float porticoC[3] = { 0.9f, 0.87f, 0.8f };
        TownSlab(b, V(79.0f, hy + 3.25f, -351.8f), V(10.0f, 0.32f, 3.2f), porticoC, MaterialConcrete, 1.0f, false);
        for (int s = -1; s <= 1; s += 2)
            TownSlab(b, V(79.0f + s * 4.2f, hy + 1.6f, -353.1f), V(0.45f, 3.2f, 0.45f), porticoC, MaterialConcrete, 1.0f, true);
        Static(b, Place(V(79.0f, hy + 0.05f, -351.8f), V(3.4f, 0.03f, 3.6f)), 0.58f, 0.12f, 0.12f, MeshCube);
        float hTop = hy + 3 * StoreyHeight + 1.2f;
        Static(b, Place(V(79.0f, hTop + 1.1f, -349.6f), V(12.0f, 1.8f, 0.22f)), 0.14f, 0.18f, 0.24f, MeshRounded);
        Glow(Static(b, Place(V(79.0f, hTop + 1.1f, -349.74f), V(10.6f, 0.55f, 0.06f)), 0.95f, 0.68f, 0.22f, MeshCube), 1.1f);
        AddUnit(V(76.0f, hy + 2 * StoreyHeight, -348.5f), 0, 17, 3, 1);
    }
    {
        TownStyle st = { { 0.62f, 0.72f, 0.78f }, { 0.92f, 0.9f, 0.85f }, { 0.4f, 0.4f, 0.42f }, false, true };
        BuildTownHouse(b, rng, 12.0f, -318.0f, 16.0f, 12.0f, 3, 2, st);
    }
    BuildSunkenHarbor(b, rng);
    BuildNorthTunnelPortal(b, rng);
    BuildFountain(b, V(0, 0, -360));
    BuildGasStation(b, rng, 26.0f, -455.0f);
    BuildCheckpoint(b, rng, 0.0f, -478.0f);
    const float road[3] = { 0.42f, 0.38f, 0.32f };
    for (float z = -480; z < -248; z += 6)
    {
        float g = Ground(b, 0, z + 3);
        Surface(Static(b, Place(V(0, g + 0.02f, z + 3), V(12.0f, 0.06f, 6.2f)), road[0], road[1], road[2], MeshCube), MaterialAsphalt, 0.3f);
        for (int s = -1; s <= 1; s += 2)
            Surface(Static(b, Place(V(s * 6.2f, g + 0.1f, z + 3), V(0.4f, 0.2f, 6.0f)), 0.6f, 0.58f, 0.54f, MeshRounded), MaterialConcrete, 1);
    }
    for (float x = -96; x < 96; x += 6)
    {
        float g = Ground(b, x + 3, -360);
        Surface(Static(b, Place(V(x + 3, g + 0.02f, -360), V(6.2f, 0.06f, 10.0f)), road[0], road[1], road[2], MeshCube), MaterialAsphalt, 0.3f);
    }
    {
        float g = Ground(b, 0, -360);
        Surface(Static(b, Place(V(0, g + 0.04f, -360), V(36.0f, 0.06f, 36.0f)), 0.45f, 0.42f, 0.38f, MeshCube), MaterialTiles, 0.9f);
    }
    auto inPlazaTankZone = [](float px, float pz) { return Abs(px) < 38.5f && pz > -386.5f && pz < -328.5f; };
    for (int i = 0; i < 16; i++)
    {
        float z = rng.Range(-450, -270);
        if (inPlazaTankZone(0.0f, z)) continue;
        BuildWreckCar(b, rng, V(rng.Unit() < 0.5f ? -3.2f : 3.2f, 0, z), rng.Range(-0.4f, 0.4f) + (rng.Unit() < 0.5f ? Pi : 0), rng.Unit() < 0.35f);
    }
    for (int i = 0; i < 10; i++)
    {
        float x = rng.Range(-85, 85);
        if (Abs(x) < 38.5f) continue;
        BuildWreckCar(b, rng, V(x, 0, rng.Unit() < 0.5f ? -362.5f : -357.5f), Pi * 0.5f + rng.Range(-0.3f, 0.3f), rng.Unit() < 0.4f);
    }
    for (float z = -460; z < -260; z += 24) BuildStreetLamp(b, V(z < -360 ? -7.0f : 7.0f, 0, z));
    BuildPowerLine(b, V(-7.6f, 0, -470), V(-7.6f, 0, -262), 8);
    const float stallXs[4] = { -21.5f, -15.0f, 15.0f, 21.5f };
    for (int i = 0; i < 4; i++) BuildStall(b, rng, V(stallXs[i], 0, -344.5f));
    auto G = [&](float x, float z) { return V(x, Ground(b, x, z), z); };
    const float patrolZ[5] = { -455.0f, -425.0f, -395.0f, -335.0f, -305.0f };
    for (float z : patrolZ)
        AddPatrol(G(z < -360 ? -3.0f : 3.0f, z), G(z < -360 ? -3.0f : 3.0f, z + 20));
    AddPatrol(G(-80, -363), G(-52, -363));
    AddPatrol(G(-46, -357), G(-24, -357));
    AddPatrol(G(26, -363), G(52, -363));
    AddPatrol(G(60, -357), G(86, -357));
    for (int i = 0; i < 4; i++) AddPost(G(i % 2 ? 7.5f : -7.5f, -360 + (i / 2 ? 7.5f : -7.5f)), 0);
    AddPost(G(22, -452), 0);
    AddPost(G(29, -458), 0);
    AddPost(G(-31, -352), 0);
    AddPost(G(-26, -352), 0);
    AddPatrol(G(-22.5f, -455), G(-22.5f, -405));
    AddPatrol(G(22.5f, -455), G(22.5f, -405));
    AddPatrol(G(-22.5f, -330), G(-22.5f, -280));
    AddPatrol(G(22.5f, -330), G(22.5f, -280));
    for (int i = 0; i < 70; i++)
    {
        bool cross = rng.Unit() < 0.35f;
        float x = cross ? rng.Range(-85, 85) : rng.Range(-5.5f, 5.5f), z = cross ? -360 + rng.Range(-4.5f, 4.5f) : rng.Range(-470, -265);
        BuildCorpse(b, rng, V(x, 0, z), rng.Range(0, 6.28f), rng.Unit() < 0.5f);
    }
    for (int i = 0; i < 16; i++)
    {
        float side = rng.Unit() < 0.5f ? -1.0f : 1.0f;
        BuildRubble(b, rng, V(side * rng.Range(6.5f, 8.5f), 0, rng.Range(-465, -270)), rng.Range(0.8f, 2.0f));
    }
    for (int i = 0; i < 8; i++) BuildRubble(b, rng, V(rng.Range(-85, 85), 0, -360 + (rng.Unit() < 0.5f ? -6.5f : 6.5f)), rng.Range(0.8f, 1.8f));
    for (float z = -470; z < -262; z += 8) BuildStreetTrash(b, rng, V(0, 0, z), 7, 12);
    for (float x = -90; x < 90; x += 8) BuildStreetTrash(b, rng, V(x, 0, -360), 6, 8);
    for (int i = 0; i < 12; i++) BuildCorpse(b, rng, V(rng.Range(-14, 14), 0, -360 + rng.Range(-14, 14)), rng.Range(0, 6.28f), rng.Unit() < 0.5f);
    for (int i = 0; i < 8; i++) BuildCorpse(b, rng, V(rng.Range(-8, 8), 0, rng.Range(-500, -482)), rng.Range(0, 6.28f), rng.Unit() < 0.3f);
    for (int i = 0; i < 10; i++)
    {
        float z = rng.Range(-465, -275);
        if (inPlazaTankZone(0.0f, z)) continue;
        BuildJersey(b, V(rng.Unit() < 0.5f ? -1.5f : 1.5f, 0, z), rng.Range(-0.4f, 0.4f) + Pi * 0.5f * (rng.Unit() < 0.5f ? 1 : 0));
    }
    BuildBus(b, V(-62, 0, -361), 1.45f);
    BuildOverturnedCar(b, rng, V(2.0f, 0, -440), 0.4f);
    BuildOverturnedCar(b, rng, V(38, 0, -359), 1.8f);
    BuildFallenPole(b, V(-4, 0, -318), 0.25f);
    for (float z = -465; z < -270; z += 11)
    {
        if (inPlazaTankZone(0.0f, z) || inPlazaTankZone(0.0f, z + 4)) continue;
        BuildBench(b, V(z < -360 ? -6.6f : 6.6f, 0, z + 4), z < -360 ? 1.57f : -1.57f);
        BuildBin(b, V(z < -360 ? 6.6f : -6.6f, 0, z));
    }
    BuildBarricade(b, rng, V(0, 0, -420), 0.1f);
    BuildBarricade(b, rng, V(-40, 0, -360), 1.57f);
    BuildBarricade(b, rng, V(55, 0, -360), 1.6f);
    for (int i = 0; i < 24; i++)
    {
        bool cross = rng.Unit() < 0.4f;
        float x = cross ? rng.Range(-85, 85) : (rng.Unit() < 0.5f ? -5.0f : 5.0f), z = cross ? -360 + (rng.Unit() < 0.5f ? -4.0f : 4.0f) : rng.Range(-470, -265);
        if (inPlazaTankZone(x, z)) continue;
        float g = Ground(b, x, z);
        (void)g;
        BuildCrates(b, rng, V(x, 0, z));
    }
}
