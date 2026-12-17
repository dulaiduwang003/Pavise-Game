
float IslandGauss(float x, float z, float cx, float cz, float sx, float sz)
{
    float dx = (x - cx) / sx, dz = (z - cz) / sz;
    float e = dx * dx + dz * dz;
    return e > 12 ? 0.0f : 1.0f / (1.0f + e + e * e * 0.5f + e * e * e / 6.0f);
}

float IslandFlatten(float h, float x, float z, float cx, float cz, float r, float fade, float level)
{
    float d = Length(V(x - cx, 0, z - cz));
    float t = 1 - Smooth((d - r) / fade);
    return Lerp(h, level, t);
}

float IslandCoast(float x, float z)
{
    float ex = x / 600.0f, ez = (z - 40.0f) / 690.0f;
    float e = Sqrt(ex * ex + ez * ez);
    float n = WorldFbm(x * 0.0035f, z * 0.0035f, 77, 4) - 0.5f;
    float south = Smooth((-z - 520) / 80) * Smooth((260 - Abs(x)) / 120);
    return (1 - e) * 650.0f + n * 110.0f * (1 - south * 0.7f);
}

float RoadX(float z) { return Sin(z * 0.012f) * 14; }

float RoadLevel(float z)
{
    const float zs[] = { -600, -545, -480, -245, -210, -160, -95, -72, 12, 60, 190, 214, 304, 330, 440 };
    const float hs[] = { 3.4f, 3.4f, 5.2f, 5.2f, 6.8f, 9.0f, 8.0f, 7.5f, 7.5f, 9.0f, 9.0f, 24.0f, 24.0f, 36.0f, 36.0f };
    if (z <= zs[0]) return hs[0];
    for (int i = 0; i + 1 < 15; i++)
        if (z <= zs[i + 1]) return Lerp(hs[i], hs[i + 1], (z - zs[i]) / (zs[i + 1] - zs[i]));
    return hs[14];
}

float IslandHeight(float x, float z)
{
    float coast = IslandCoast(x, z);
    if (coast < 0) return Max(-30.0f, -1.3f + coast * 0.07f);
    float h = -1.3f + Min(coast, 70.0f) * 0.056f;
    if (coast > 70) h += (coast - 70) * 0.025f;
    float inland = Smooth((coast - 80) / 140);
    float hills = (WorldFbm(x * 0.0065f, z * 0.0065f, 91, 4) - 0.33f) * 46;
    h += Max(hills, -6.0f) * inland;
    h += 42 * IslandGauss(x, z, -310, -300, 150, 200) * inland;
    h += 38 * IslandGauss(x, z, 300, -280, 160, 190) * inland;
    float massif = IslandGauss(x, z, 0, 560, 240, 150);
    float rid = WorldFbm(x * 0.009f + 3.1f, z * 0.009f - 1.7f, 44, 4);
    rid = 1 - Abs(rid * 2 - 1);
    h += 150 * massif + rid * rid * 50 * Smooth((massif - 0.15f) / 0.5f);
    h += 30 * Smooth((z + 100) / 400) * inland;
    h += (WorldFbm(x * 0.03f, z * 0.03f, 13, 3) - 0.5f) * 2.2f * inland;
    h = IslandFlatten(h, x, z, 0, -545, 46, 36, 3.4f);
    h = IslandFlatten(h, x, z, 0, -360, 130, 60, 5.2f);
    float road = 1 - Smooth((Abs(x - RoadX(z)) - 9) / 16);
    float span = Smooth((z + 600) / 40) * Smooth((432 - z) / 30);
    h = Lerp(h, RoadLevel(z), road * span);
    h = IslandFlatten(h, x, z, RoadX(-212), -212, 36, 16, RoadLevel(-212));
    h = IslandFlatten(h, x, z, RoadX(-150) + 24, -150, 34, 16, RoadLevel(-150));
    float riverZ = -30 + Sin(x * 0.012f) * 8;
    float across = Abs(z - riverZ);
    if (coast > 0)
    {
        float bank = Smooth((across - 22) / 16);
        h = Lerp(Min(h, -4.5f + across * 0.08f), h, bank);
    }
    auto rect = [&](float h0, float x0, float x1, float z0, float z1, float fade, float level) {
        float dx = Max(Max(x0 - x, x - x1), 0.0f), dz = Max(Max(z0 - z, z - z1), 0.0f);
        float d = Sqrt(dx * dx + dz * dz);
        return Lerp(level, h0, Smooth(d / fade));
    };
    h = rect(h, -168, -36, -520, -390, 14, 3.6f);
    if (x > -218 && x < -148 && z > -566 && z < -402) h = -4.2f;
    if (x > -170 && x < -76 && z > -568 && z < -518) h = -4.2f;
    h = rect(h, -52, 26, -234, -194, 14, 6.8f);
    h = rect(h, 22, 62, -206, -184, 12, 7.5f);
    h = rect(h, 46, 178, -222, -152, 16, 8.2f);
    h = rect(h, 114, 164, -156, -138, 12, 7.9f);
    h = rect(h, 96, 186, -146, -98, 14, 7.6f);
    h = rect(h, 34, 100, -158, -134, 14, 8.4f);
    h = rect(h, -104, -26, -144, -96, 14, 6.2f);
    h = rect(h, -256, -90, -174, -52, 12, 15.0f);
    if (x > -250 && x < -106 && z > -169 && z < -57) h = 2.0f;
    h = rect(h, -40, 40, -102, -74, 12, 7.6f);
    h = rect(h, -90, -24, -88, -46, 10, 7.6f);
    h = rect(h, -184, -88, -48, -32, 10, 11.5f);
    if (x > -175 && x < -51 && z > -45.5f && z < -34.5f) h = 4.2f;
    h = rect(h, 32, 192, -86, -34, 14, 8.4f);
    h = rect(h, -68, 68, 10, 58, 14, 7.5f);
    h += 48 * IslandGauss(x, z, -128, 108, 36, 58);
    h += 48 * IslandGauss(x, z, 128, 108, 36, 58);
    h = rect(h, -92, 92, 60, 115, 18, 9.0f);
    h = rect(h, -56, 56, 114, 190, 12, 9.0f);
    h = rect(h, -48, 48, 214, 304, 10, 24.0f);
    if (z > 188 && z < 216)
    {
        float passRoad = 1 - Smooth((Abs(x - RoadX(z)) - 10) / 14);
        h = Lerp(h, RoadLevel(z), passRoad);
    }
    if (x > -53 && x < 53 && z > 113.5f && z <= 190.5f) h = 9.0f;
    if (x > -38 && x < 38 && z > 212 && z < 292) h = 6.0f;
    if (x > -74 && x < -23 && z > 216 && z < 282) h = 6.0f;
    h = rect(h, -66, 66, 322, 430, 26, 36.0f);
    if (x > -360 && x < -61 && z > 193 && z < 395) h = 6.0f;
    if (x > -30 && x < 30 && z > 356 && z < 416) h = 16.0f;
    return h;
}

void GenerateIslandTerrain(float* grid)
{
    for (int32_t z = 0; z < TerrainSide; z++)
        for (int32_t x = 0; x < TerrainSide; x++)
            grid[z * TerrainSide + x] = IslandHeight(-WorldHalf + x * TerrainStep, -WorldHalf + z * TerrainStep);
}

float IslandGrenadeGap = 0;
float IslandLookNorth = 0;

bool IslandRestartPending = false;
bool IslandBenchMode = false;
Vec IslandFires[256];
int32_t IslandFireCount = 0;
Vec IslandBulbs[512];
int32_t IslandBulbCount = 0;

void BuildFireBarrel(Bench& b, Vec at)
{
    float g = Ground(b, at.X, at.Z);
    Vec c = V(at.X, g + 0.45f, at.Z);
    DrawItem* drum = Static(b, Place(c, V(0.62f, 0.9f, 0.62f)), 0.32f, 0.17f, 0.1f, MeshCylinder);
    Surface(drum, MaterialRust, 2);
    for (int k = 0; k < 2; k++) Static(b, Place(V(c.X, g + 0.2f + k * 0.5f, c.Z), V(0.65f, 0.04f, 0.65f)), 0.22f, 0.12f, 0.08f, MeshCylinder);
    DrawItem* coal = Static(b, Place(V(c.X, g + 0.86f, c.Z), V(0.5f, 0.06f, 0.5f)), 1.0f, 0.4f, 0.1f, MeshRock);
    if (coal) coal->Params[0] = 0.9f;
    AddOuter(*b.Fps, c, V(0.62f, 0.9f, 0.62f));
    if (IslandFireCount < 256) IslandFires[IslandFireCount++] = V(c.X, g + 0.95f, c.Z);
}

void BuildBulb(Bench& b, Vec at, float ceiling)
{
    Static(b, Place(V(at.X, (at.Y + ceiling) * 0.5f, at.Z), V(0.015f, ceiling - at.Y, 0.015f)), 0.05f, 0.05f, 0.05f, MeshCube);
    DrawItem* bulb = Static(b, Place(at, V(0.12f, 0.15f, 0.12f)), 1.0f, 0.82f, 0.5f, MeshSphere);
    if (bulb) bulb->Params[0] = 1.0f;
    if (IslandBulbCount < 512) IslandBulbs[IslandBulbCount++] = at;
}
double IslandSupplyCool = 0;
int32_t IslandSupplyCount = 0;
const float IslandSupplyGap = 180;

struct IslandGuardPost { Vec P; int32_t Hold; Vec P2; int32_t Chapter, Kind, Look, Tag; };
const int32_t MaxPosts = 1536;
IslandGuardPost IslandPosts[MaxPosts];
int32_t IslandPostCount = 0;
int32_t PostChapter = 1, PostKind = 0, PostLook = 10, PostTag = 0;
void AddPost(Vec p, int32_t hold) { if (IslandPostCount < MaxPosts) IslandPosts[IslandPostCount++] = { p, hold, V(0, 0, 0), PostChapter, PostKind, PostLook, PostTag }; }
void AddPatrol(Vec a, Vec b) { if (IslandPostCount < MaxPosts) IslandPosts[IslandPostCount++] = { a, 0, b, PostChapter, PostKind, PostLook, PostTag }; }
void AddUnit(Vec p, int32_t kind, int32_t look, int32_t tag, int32_t hold = 0) { if (IslandPostCount < MaxPosts) IslandPosts[IslandPostCount++] = { p, hold, V(0, 0, 0), PostChapter, kind, look, tag }; }

int32_t IslandOpen = 1;
bool IslandAllowed(float x, float z)
{
    if (Length(V(x, 0, z + 545)) < 75) return true;
    if (Abs(x - RoadX(z)) < 24 && z > -580 && z < -468) return true;
    if (x > -196 && x < -30 && z > -558 && z < -382) return true;
    if (x > -36 && x < 36 && z > -486 && z < -246) return true;
    if (x > -98 && x < 98 && z > -390 && z < -321.5f) return true;
    if (IslandOpen >= 2)
    {
        if (x > -249 && x < -98 && z > -169 && z < -57) return true;
        if (x > -108 && x < -86 && z > -122 && z < -104) return true;
        if (x > -54 && x < 28 && z > -236 && z < -192) return true;
        if (x > 20 && x < 186 && z > -224 && z < -96) return true;
        if (x > -106 && x < -26 && z > -146 && z < -94) return true;
        if (Abs(x - RoadX(z)) < 38 && z > -262 && z < -62) return true;
        if (Length(V(x - RoadX(-150) - 24, 0, z + 150)) < 38) return true;
    }
    if (IslandOpen >= 3)
    {
        if (x > -92 && x < 42 && z > -104 && z < -44) return true;
        if (x > -186 && x < -24 && z > -50 && z < -28) return true;
        if (x > 30 && x < 194 && z > -88 && z < -32) return true;
        if (Abs(x - RoadX(z)) < 10.6f && z > -78 && z < 15) return true;
        if (x > -68 && x < 68 && z > 8 && z < 60) return true;
    }
    if (IslandOpen >= 4)
    {
        if (Abs(x - RoadX(z)) < 20 && z > 40 && z < 208) return true;
        if (x > -90 && x < 90 && z > 58 && z < 115) return true;
        if (x > -55 && x < 55 && z > 113 && z < 194) return true;
    }
    if (IslandOpen >= 5 && x > -358 && x < -62 && z > 195 && z < 393) return true;
    if (IslandOpen >= 5 && x > -70 && x < -26 && (Abs(z - 225) < 4.5f || Abs(z - 273) < 4.5f)) return true;
    if (IslandOpen >= 5 && x > -46 && x < 46 && z > 196 && z < 304) return true;
    if (IslandOpen >= 6)
    {
        if (Abs(x - RoadX(z)) < 24 && z > 298 && z < 338) return true;
        if (x > -64 && x < 64 && z > 322 && z < 430) return true;
    }
    return false;
}

bool InStory(float x, float z, float margin)
{
    if (z > -262 && z < 432 && Abs(x - RoadX(z)) < 12 + margin) return true;
    if (Length(V(x - RoadX(-212), 0, z + 212)) < 40 + margin) return true;
    if (Length(V(x - RoadX(-150) - 24, 0, z + 150)) < 38 + margin) return true;
    if (x > -56 - margin && x < 28 + margin && z > -238 - margin && z < -190 + margin) return true;
    if (x > 20 - margin && x < 190 + margin && z > -226 - margin && z < -94 + margin) return true;
    if (x > -188 - margin && x < 196 + margin && z > -106 - margin && z < -28 + margin) return true;
    if (x > -72 - margin && x < 72 + margin && z > 8 - margin && z < 60 + margin) return true;
    if (x > -94 - margin && x < 94 + margin && z > 58 - margin && z < 194 + margin) return true;
    if (x > -364 - margin && x < -25 + margin && z > 190 - margin && z < 398 + margin) return true;
    if (x > -50 - margin && x < 50 + margin && z > 194 - margin && z < 306 + margin) return true;
    if (x > -68 - margin && x < 68 + margin && z > 320 - margin && z < 432 + margin) return true;
    if (x > -254 - margin && x < -90 && z > -172 - margin && z < -54 + margin) return true;
    if (x > -108 - margin && x < -24 + margin && z > -148 - margin && z < -92 + margin) return true;
    return false;
}

const float IslandRain = 0.3f;
float IslandFlash = 0, IslandLightning = 12, IslandThunder = -1;

bool InTown(float x, float z, float margin)
{
    if (x > -206 - margin && x < -30 + margin && z > -566 - margin && z < -382 + margin) return true;
    return x > -104 - margin && x < 104 + margin && z > -488 - margin && z < -244 + margin;
}

const int32_t MaxRooms = 2048;
Vec IslandRoomMin[MaxRooms], IslandRoomMax[MaxRooms];
int32_t IslandRoomCount = 0;

void AddRoom(Vec mn, Vec mx)
{
    if (IslandRoomCount >= MaxRooms) return;
    IslandRoomMin[IslandRoomCount] = mn;
    IslandRoomMax[IslandRoomCount] = mx;
    IslandRoomCount++;
}

void SelectRooms(Vec eye, float* info, float (*mn)[4], float (*mx)[4])
{
    int32_t chosen[32];
    float dist[32];
    int32_t count = 0;
    for (int32_t i = 0; i < IslandRoomCount; i++)
    {
        Vec a = IslandRoomMin[i], c = IslandRoomMax[i];
        float dx = Max(Max(a.X - eye.X, eye.X - c.X), 0.0f), dz = Max(Max(a.Z - eye.Z, eye.Z - c.Z), 0.0f);
        float d = dx * dx + dz * dz;
        if (d > 160 * 160) continue;
        int32_t at;
        if (count < 32) at = count++;
        else { if (d >= dist[31]) continue; at = 31; }
        while (at > 0 && dist[at - 1] > d) { dist[at] = dist[at - 1]; chosen[at] = chosen[at - 1]; at--; }
        dist[at] = d;
        chosen[at] = i;
    }
    info[0] = static_cast<float>(count);
    for (int32_t k = 0; k < count; k++)
    {
        Vec a = IslandRoomMin[chosen[k]], c = IslandRoomMax[chosen[k]];
        mn[k][0] = a.X; mn[k][1] = a.Y; mn[k][2] = a.Z; mn[k][3] = 0;
        mx[k][0] = c.X; mx[k][1] = c.Y; mx[k][2] = c.Z; mx[k][3] = 0;
    }
}

inline void SetItem(DrawItem* d, int color, int idx, float v) { if (d) { if (color) d->Color[idx] = v; else d->Params[idx] = v; } }

bool IslandEmitDynamic = false;
DrawItem* IslandItem(Bench& b, const Matrix& m, float r, float g, float bl, int32_t mesh)
{
    return IslandEmitDynamic ? Dynamic(b, m, r, g, bl, mesh) : Static(b, m, r, g, bl, mesh);
}

DrawItem* IslandBeam(Bench& b, Vec from, Vec to, float width, float depth, int32_t mesh, float r, float g, float bl)
{
    Vec axis = Sub(to, from);
    float len = Length(axis);
    if (len < 1e-3f) return nullptr;
    Vec y = Mul(axis, 1 / len);
    Vec ref = Abs(y.Y) > 0.9f ? V(1, 0, 0) : V(0, 1, 0);
    Vec x = Normalize(Cross(ref, y)), z = Cross(x, y);
    return IslandItem(b, Orient(x, y, z, Mul(Add(from, to), 0.5f), V(width, len, depth)), r, g, bl, mesh);
}

void IslandGloss(DrawItem* item, float gloss) { if (item) item->Params[1] = gloss; }

void BuildPalm(Bench& b, Random& rng, Vec base, float height, Vec lean)
{
    const int segs = 8;
    float bend = rng.Range(0.12f, 0.32f) * height;
    Vec prev = base;
    for (int k = 1; k <= segs; k++)
    {
        float t = static_cast<float>(k) / segs;
        Vec p = Add(base, Add(V(0, t * height, 0), Mul(lean, bend * t * t)));
        float w = Lerp(0.5f, 0.3f, t);
        float tone = k % 2 ? 1.0f : 0.9f;
        DrawItem* seg = IslandBeam(b, prev, Mad(p, Normalize(Sub(p, prev)), 0.06f), w, w, MeshTaper, 0.44f * tone, 0.4f * tone, 0.35f * tone);
        Surface(seg, MaterialConcrete, 1.8f);
        prev = p;
    }
    Vec top = prev;
    Vec tipDir = Normalize(Add(Mul(lean, bend * 2 / height), V(0, 1, 0)));
    Static(b, Place(Add(top, V(0, 0.15f, 0)), V(0.75f, 0.55f, 0.75f)), 0.36f, 0.33f, 0.2f, MeshSphere);
    int fronds = 11 + static_cast<int>(rng.Next() % 4);
    float spin = rng.Range(0, 2 * Pi);
    for (int i = 0; i < fronds; i++)
    {
        float a = spin + i * (2 * Pi / fronds) + rng.Range(-0.15f, 0.15f);
        float lift = (i % 3 == 0) ? rng.Range(0.25f, 0.55f) : rng.Range(-0.25f, 0.15f);
        Vec out = Normalize(V(Cos(a), lift, Sin(a)));
        Vec right = Normalize(Cross(V(0, 1, 0), out));
        Vec up = Cross(out, right);
        float length = rng.Range(3.2f, 4.6f) * (height / 9.0f + 0.2f);
        float tone = rng.Range(0.82f, 1.12f);
        float dry = (i % 7 == 0) ? 1.0f : 0.0f;
        DrawItem* f = Static(b, Orient(right, up, out, Add(top, V(0, 0.2f, 0)), V(length * 1.25f, length, length)),
            Lerp(0.2f, 0.46f, dry) * tone, Lerp(0.42f, 0.38f, dry) * tone, Lerp(0.12f, 0.16f, dry) * tone, MeshFrond);
        IslandGloss(f, 0.35f);
    }
    int nuts = 2 + static_cast<int>(rng.Next() % 4);
    for (int i = 0; i < nuts; i++)
    {
        float a = rng.Range(0, 2 * Pi);
        Static(b, Place(Add(top, V(Cos(a) * 0.32f, -0.25f - rng.Unit() * 0.15f, Sin(a) * 0.32f)), V(0.26f, 0.3f, 0.26f)), 0.3f, 0.36f, 0.12f, MeshSphere);
    }
    AddOuter(*b.Fps, Add(base, V(0, height * 0.4f, 0)), V(0.6f, height * 0.8f, 0.6f));
    (void)tipDir;
}

void BuildShrub(Bench& b, Random& rng, Vec at, float size)
{
    int leaves = 7 + static_cast<int>(rng.Next() % 5);
    for (int i = 0; i < leaves; i++)
    {
        float a = rng.Range(0, 2 * Pi);
        Vec out = Normalize(V(Cos(a), rng.Range(0.35f, 0.9f), Sin(a)));
        Vec right = Normalize(Cross(V(0, 1, 0), out));
        Vec up = Cross(out, right);
        float len = size * rng.Range(0.7f, 1.2f);
        float tone = rng.Range(0.8f, 1.15f);
        IslandGloss(Static(b, Orient(right, up, out, Add(at, V(0, 0.05f, 0)), V(len * 1.6f, len, len)), 0.16f * tone, 0.36f * tone, 0.12f * tone, MeshFrond), 0.3f);
    }
}

void BuildBeachRock(Bench& b, Random& rng, Vec at, float size)
{
    float yaw = rng.Range(0, 2 * Pi);
    float tone = rng.Range(0.85f, 1.1f);
    DrawItem* rock = Static(b, Orient(V(Cos(yaw), 0, Sin(yaw)), V(0, 1, 0), V(-Sin(yaw), 0, Cos(yaw)), Add(at, V(0, size * 0.18f, 0)),
        V(size * rng.Range(1.0f, 1.6f), size * rng.Range(0.55f, 0.9f), size)), 0.46f * tone, 0.44f * tone, 0.4f * tone, MeshRock);
    Surface(rock, MaterialConcrete, 0.6f);
    if (size > 1.2f) AddOuter(*b.Fps, Add(at, V(0, size * 0.3f, 0)), V(size * 1.2f, size * 0.7f, size));
}

void BuildSandbags(Bench& b, Random& rng, Vec from, Vec to, int layers)
{
    Vec dir = Sub(to, from);
    float len = Length(V(dir.X, 0, dir.Z));
    Vec f = Normalize(V(dir.X, 0, dir.Z)), side = V(-f.Z, 0, f.X);
    int count = static_cast<int>(len / 0.62f);
    for (int layer = 0; layer < layers; layer++)
        for (int i = 0; i < count; i++)
        {
            float t = (i + (layer % 2 ? 0.5f : 0.0f)) * 0.62f;
            if (t > len - 0.2f) continue;
            Vec p = Mad(from, f, t + 0.3f);
            p.Y = Ground(b, p.X, p.Z) + 0.13f + layer * 0.22f;
            float tone = rng.Range(0.86f, 1.08f);
            DrawItem* bag = Static(b, Orient(side, V(0, 1, 0), f, p, V(0.42f, 0.26f, 0.62f)), 0.55f * tone, 0.49f * tone, 0.36f * tone, MeshCapsule);
            Surface(bag, MaterialFabric, 3.0f);
        }
    Vec mid = Mul(Add(from, to), 0.5f);
    mid.Y = Ground(b, mid.X, mid.Z) + layers * 0.11f;
    AddOuter(*b.Fps, mid, V(Max(Abs(dir.X), 0.5f), layers * 0.22f, Max(Abs(dir.Z), 0.5f)));
}

void BuildHedgehog(Bench& b, Random& rng, Vec at)
{
    float g = Ground(b, at.X, at.Z);
    Vec c = V(at.X, g + 0.75f, at.Z);
    float yaw = rng.Range(0, Pi);
    Vec axes[3] = { Normalize(V(Cos(yaw), 0.75f, Sin(yaw))), Normalize(V(Cos(yaw + 2.1f), 0.75f, Sin(yaw + 2.1f))), Normalize(V(Cos(yaw + 4.2f), -0.2f, Sin(yaw + 4.2f))) };
    for (int i = 0; i < 3; i++)
    {
        DrawItem* beam = IslandBeam(b, Mad(c, axes[i], -1.05f), Mad(c, axes[i], 1.05f), 0.16f, 0.16f, MeshRounded, 0.36f, 0.24f, 0.17f);
        Surface(beam, MaterialRust, 1.2f);
    }
    AddOuter(*b.Fps, c, V(1.4f, 1.5f, 1.4f));
}

void BuildBarbedWire(Bench& b, Vec from, Vec to)
{
    Vec dir = Sub(to, from);
    float len = Length(V(dir.X, 0, dir.Z));
    Vec f = Normalize(V(dir.X, 0, dir.Z));
    int posts = MaxI(2, static_cast<int>(len / 3.0f) + 1);
    for (int i = 0; i < posts; i++)
    {
        Vec p = Mad(from, f, len * i / (posts - 1));
        float g = Ground(b, p.X, p.Z);
        Surface(Static(b, Place(V(p.X, g + 0.55f, p.Z), V(0.09f, 1.1f, 0.09f)), 0.4f, 0.32f, 0.24f, MeshTaper), MaterialWood, 2);
    }
    int loops = static_cast<int>(len / 0.45f);
    Vec side = V(-f.Z, 0, f.X);
    for (int i = 0; i < loops; i++)
    {
        Vec p = Mad(from, f, i * 0.45f);
        float g = Ground(b, p.X, p.Z);
        Vec c = V(p.X, g + 0.45f, p.Z);
        Vec prevPt = Add(c, Add(Mul(side, 0.42f), V(0, 0, 0)));
        for (int k = 1; k <= 8; k++)
        {
            float a = k * (2 * Pi / 8);
            Vec pt = Add(Add(c, Mul(f, 0.12f * k / 8)), Add(Mul(side, Cos(a) * 0.42f), V(0, Sin(a) * 0.42f, 0)));
            IslandGloss(IslandBeam(b, prevPt, pt, 0.016f, 0.016f, MeshCylinder, 0.24f, 0.23f, 0.22f), 1.0f);
            prevPt = pt;
        }
    }
}

void BuildBunker(Bench& b, Random& rng, Vec at, float yaw)
{
    float g = Ground(b, at.X, at.Z);
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw)), u = V(0, 1, 0);
    auto part = [&](float x, float y, float z, float sx, float sy, float sz, float tone) {
        Vec c = Add(at, Add(Add(Mul(r, x), Mul(f, z)), V(0, g + y, 0)));
        DrawItem* d = Static(b, Orient(r, u, f, c, V(sx, sy, sz)), 0.58f * tone, 0.57f * tone, 0.53f * tone, MeshRounded);
        Surface(d, MaterialConcrete, 0.7f);
        return d;
    };
    part(0, -0.2f, 0, 6.6f, 0.6f, 5.4f, 0.9f);
    part(0, 2.45f, 0, 6.8f, 0.7f, 5.6f, 1.0f);
    part(-3.05f, 1.1f, 0, 0.7f, 2.2f, 5.2f, 0.95f);
    part(3.05f, 1.1f, 0, 0.7f, 2.2f, 5.2f, 0.95f);
    part(0, 0.55f, 2.55f, 5.6f, 1.1f, 0.7f, 0.97f);
    part(-2.0f, 1.85f, 2.55f, 1.6f, 0.5f, 0.7f, 0.97f);
    part(2.0f, 1.85f, 2.55f, 1.6f, 0.5f, 0.7f, 0.97f);
    part(-1.7f, 1.1f, -2.55f, 2.2f, 2.2f, 0.7f, 0.93f);
    part(2.4f, 1.1f, -2.55f, 1.0f, 2.2f, 0.7f, 0.93f);
    Static(b, Orient(r, u, f, Add(at, Add(Mul(f, 2.2f), V(0, g + 1.75f, 0))), V(2.2f, 0.35f, 0.3f)), 0.03f, 0.03f, 0.03f, MeshCube);
    IslandGloss(IslandBeam(b, Add(at, Add(Mul(f, 2.0f), V(0, g + 1.72f, 0))), Add(at, Add(Mul(f, 3.3f), V(0, g + 1.7f, 0))), 0.06f, 0.06f, MeshCylinder, 0.08f, 0.08f, 0.08f), 1.4f);
    for (int i = 0; i < 9; i++)
    {
        float x = -2.6f + i * 0.65f;
        Vec c = Add(at, Add(Mul(r, x), Add(Mul(f, 2.4f), V(0, g + 2.95f, 0))));
        Surface(Static(b, Orient(f, u, r, c, V(0.42f, 0.26f, 0.62f)), 0.55f, 0.49f, 0.36f, MeshCapsule), MaterialFabric, 3);
    }
    DrawItem* net = Static(b, Orient(r, u, f, Add(at, V(0, g + 2.95f, -0.6f)), V(6.2f, 0.12f, 4.0f)), 0.3f, 0.33f, 0.2f, MeshRounded);
    Surface(net, MaterialFabric, 1.6f);
    AddOuter(*b.Fps, Add(at, V(0, g + 1.3f, 0)), V(7.0f, 2.8f, 5.8f));
    (void)rng;
}

void BuildDriftwood(Bench& b, Random& rng, Vec at)
{
    float yaw = rng.Range(0, Pi);
    Vec f = V(Cos(yaw), 0, Sin(yaw));
    float len = rng.Range(2.5f, 5.5f);
    float g = Ground(b, at.X, at.Z);
    Vec from = Mad(V(at.X, g + 0.12f, at.Z), f, -len * 0.5f), to = Mad(V(at.X, g + 0.2f, at.Z), f, len * 0.5f);
    DrawItem* log = IslandBeam(b, from, to, 0.34f, 0.3f, MeshCapsule, 0.62f, 0.57f, 0.5f);
    Surface(log, MaterialWood, 1.6f);
    IslandBeam(b, Mad(to, f, -len * 0.3f), Add(Mad(to, f, -len * 0.1f), V(0.4f, 0.35f, 0.6f)), 0.12f, 0.12f, MeshTaper, 0.6f, 0.55f, 0.48f);
}

void BuildPier(Bench& b, Vec from, Vec to)
{
    Vec dir = Sub(to, from);
    float len = Length(V(dir.X, 0, dir.Z));
    Vec f = Normalize(V(dir.X, 0, dir.Z)), side = V(-f.Z, 0, f.X);
    int planks = static_cast<int>(len / 0.32f);
    for (int i = 0; i < planks; i++)
    {
        Vec p = Mad(from, f, i * 0.32f);
        float tone = 0.85f + 0.15f * WorldLattice(i, 3, 7);
        if (i > planks - 6 && i % 3 == 1) continue;
        DrawItem* plank = Static(b, Orient(side, V(0, 1, 0), f, V(p.X, 1.25f, p.Z), V(2.4f, 0.07f, 0.28f)), 0.46f * tone, 0.37f * tone, 0.28f * tone, MeshRounded);
        Surface(plank, MaterialWood, 1.8f);
    }
    for (float t = 0; t <= len; t += 2.4f)
        for (int s = -1; s <= 1; s += 2)
        {
            Vec p = Add(Mad(from, f, t), Mul(side, s * 1.15f));
            Surface(Static(b, Place(V(p.X, -0.2f, p.Z), V(0.22f, 3.0f, 0.22f)), 0.33f, 0.27f, 0.21f, MeshTaper), MaterialWood, 2);
        }
}

void BuildTransportHelicopter(Bench& b, Vec at, float yaw, float rotorAngle, bool landed)
{
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw)), u = V(0, 1, 0);
    float base = landed ? Ground(b, at.X, at.Z) : at.Y;
    const float paint[3] = { 0.16f, 0.19f, 0.15f };
    auto part = [&](int32_t mesh, float x, float y, float z, float sx, float sy, float sz, float tone, float gloss) {
        Vec c = Add(V(at.X, base + y, at.Z), Add(Mul(r, x), Mul(f, z)));
        DrawItem* d = IslandItem(b, Orient(r, u, f, c, V(sx, sy, sz)), paint[0] * tone, paint[1] * tone, paint[2] * tone, mesh);
        IslandGloss(d, gloss);
        if (d) d->Color[3] = 2.35f;
        return d;
    };
    part(MeshRounded, 0, 1.75f, 0.3f, 2.4f, 2.0f, 5.2f, 1.0f, 0.9f);
    part(MeshCapsule, 0, 1.6f, 3.0f, 2.2f, 1.7f, 2.8f, 1.0f, 0.9f);
    part(MeshCapsule, 0, 2.05f, 3.6f, 1.9f, 1.1f, 1.6f, 0.95f, 0.9f);
    DrawItem* glass = IslandItem(b, Orient(r, u, f, Add(V(at.X, base + 2.25f, at.Z), Mul(f, 3.55f)), V(2.0f, 0.85f, 1.5f)), 0.03f, 0.05f, 0.06f, MeshCapsule);
    IslandGloss(glass, 1.9f);
    part(MeshCapsule, 0, 3.05f, 0.4f, 1.6f, 0.75f, 3.6f, 1.05f, 0.9f);
    for (int s = -1; s <= 1; s += 2)
    {
        part(MeshCapsule, s * 0.62f, 3.0f, 0.2f, 0.62f, 0.62f, 2.6f, 0.9f, 0.9f);
        part(MeshTaper, s * 0.62f, 3.02f, -1.2f, 0.42f, 0.5f, 0.42f, 0.4f, 0.5f);
    }
    {
        Vec from = Add(V(at.X, base + 2.0f, at.Z), Mul(f, -2.0f)), to = Add(V(at.X, base + 2.45f, at.Z), Mul(f, -8.6f));
        DrawItem* boom = IslandBeam(b, from, to, 1.0f, 1.0f, MeshTaper, paint[0], paint[1], paint[2]);
        IslandGloss(boom, 0.9f);
        if (boom) boom->Color[3] = 2.35f;
    }
    part(MeshRounded, 0, 3.4f, -8.9f, 0.25f, 2.6f, 1.2f, 1.0f, 0.9f);
    part(MeshRounded, 0, 2.5f, -8.4f, 3.4f, 0.12f, 0.8f, 1.0f, 0.9f);
    for (int k = 0; k < 4; k++)
    {
        float a = rotorAngle * 1.7f + k * (Pi * 0.5f);
        Vec hub = Add(V(at.X, base + 4.2f, at.Z), Add(Mul(f, -9.0f), Mul(r, 0.22f)));
        Vec dir = Add(Mul(u, Cos(a)), Mul(f, Sin(a)));
        IslandBeam(b, hub, Mad(hub, dir, 1.4f), 0.05f, 0.2f, MeshRounded, 0.1f, 0.1f, 0.1f);
    }
    Vec hub = V(at.X, base + 3.75f, at.Z);
    hub = Add(hub, Mul(f, 0.4f));
    IslandItem(b, Place(hub, V(0.6f, 0.5f, 0.6f)), 0.1f, 0.1f, 0.1f, MeshCylinder);
    IslandItem(b, Place(Add(hub, V(0, -0.35f, 0)), V(0.25f, 0.5f, 0.25f)), 0.1f, 0.1f, 0.1f, MeshCylinder);
    for (int k = 0; k < 4; k++)
    {
        float a = rotorAngle + k * (Pi * 0.5f);
        Vec dir = V(Cos(a), 0, Sin(a));
        Vec tip = Add(Mad(hub, dir, 8.2f), V(0, landed ? -0.45f : 0.1f, 0));
        DrawItem* blade = IslandBeam(b, Mad(hub, dir, 0.3f), tip, 0.06f, 0.55f, MeshRounded, 0.09f, 0.09f, 0.09f);
        IslandGloss(blade, 0.6f);
    }
    for (int s = -1; s <= 1; s += 2)
    {
        Vec wheel = Add(V(at.X, base + 0.42f, at.Z), Add(Mul(r, s * 1.45f), Mul(f, 1.6f)));
        IslandItem(b, Orient(V(0, 1, 0), Cross(f, V(0, 1, 0)), f, wheel, V(0.82f, 0.32f, 0.82f)), 0.05f, 0.05f, 0.05f, MeshCylinder);
        IslandBeam(b, Add(wheel, V(0, 0.2f, 0)), Add(V(at.X, base + 1.1f, at.Z), Add(Mul(r, s * 1.05f), Mul(f, 1.4f))), 0.12f, 0.12f, MeshCylinder, 0.2f, 0.2f, 0.2f);
    }
    IslandItem(b, Place(Add(V(at.X, base + 0.25f, at.Z), Mul(f, -7.8f)), V(0.4f, 0.4f, 0.2f)), 0.05f, 0.05f, 0.05f, MeshCylinder);
    for (int s = -1; s <= 1; s += 2)
    {
        if (s < 0) IslandItem(b, Orient(r, u, f, Add(V(at.X, base + 1.75f, at.Z), Add(Mul(r, s * 1.19f), Mul(f, 0.9f))), V(0.06f, 1.5f, 1.9f)), 0.02f, 0.02f, 0.025f, MeshRounded);
        else part(MeshRounded, s * 1.29f, 1.78f, -2.75f, 0.08f, 1.55f, 1.85f, 0.92f, 0.9f);
        {
            Vec mount = Add(V(at.X, base + 1.62f, at.Z), Add(Mul(r, s * 1.12f), Mul(f, 2.05f)));
            Vec aim = Normalize(Add(Mul(r, (float)s), Mul(f, 0.35f)));
            IslandBeam(b, Add(V(at.X, base + 0.85f, at.Z), Add(Mul(r, s * 1.12f), Mul(f, 2.05f))), mount, 0.06f, 0.06f, MeshCylinder, 0.12f, 0.12f, 0.13f);
            IslandGloss(IslandBeam(b, Mad(mount, aim, -0.32f), Mad(mount, aim, 0.3f), 0.13f, 0.16f, MeshRounded, 0.07f, 0.07f, 0.075f), 1.2f);
            IslandGloss(IslandBeam(b, Mad(mount, aim, 0.3f), Mad(mount, aim, 0.78f), 0.045f, 0.045f, MeshCylinder, 0.05f, 0.05f, 0.05f), 1.4f);
            IslandBeam(b, Add(Mad(mount, aim, -0.45f), V(0, 0.02f, 0)), Add(Mad(mount, aim, -0.3f), V(0, -0.05f, 0)), 0.05f, 0.1f, MeshRounded, 0.08f, 0.08f, 0.08f);
            Vec side = V(aim.Z, 0, -aim.X);
            IslandBeam(b, Add(Mad(mount, side, -0.14f), V(0, -0.12f, 0)), Add(Mad(Mad(mount, side, -0.14f), aim, 0.22f), V(0, -0.12f, 0)), 0.12f, 0.16f, MeshRounded, 0.22f, 0.25f, 0.16f);
        }
    }
    for (int s = -1; s <= 1; s += 2)
        IslandItem(b, Orient(r, u, f, Add(V(at.X, base + 2.3f, at.Z), Add(Mul(r, s * 0.5f), Mul(f, -5.5f))), V(0.9f, 0.18f, 1.4f)), 0.55f, 0.55f, 0.48f, MeshRounded);
    {
        const float inner[3] = { 0.12f, 0.13f, 0.12f };
        auto cabin = [&](float x, float y, float z, float sx, float sy, float sz, float tone) {
            Vec c = Add(V(at.X, base + y, at.Z), Add(Mul(r, x), Mul(f, z)));
            IslandItem(b, Orient(r, u, f, c, V(sx, sy, sz)), inner[0] * tone, inner[1] * tone, inner[2] * tone, MeshCube);
        };
        cabin(0, 0.8f, 0.3f, 2.1f, 0.08f, 4.8f, 1.0f);
        cabin(0, 2.68f, 0.3f, 2.1f, 0.06f, 4.8f, 0.8f);
        cabin(-1.08f, 1.75f, 0.3f, 0.06f, 1.9f, 4.8f, 1.1f);
        cabin(0, 1.75f, 2.62f, 2.1f, 1.9f, 0.06f, 0.9f);
        cabin(0, 1.75f, -2.2f, 2.1f, 1.9f, 0.06f, 0.9f);
        cabin(-0.75f, 1.2f, 0.3f, 0.5f, 0.1f, 4.2f, 1.6f);
        cabin(-0.98f, 1.55f, 0.3f, 0.08f, 0.6f, 4.2f, 1.6f);
        IslandBeam(b, Add(V(at.X, base + 2.5f, at.Z), Add(Mul(r, 0.4f), Mul(f, -1.8f))), Add(V(at.X, base + 2.5f, at.Z), Add(Mul(r, 0.4f), Mul(f, 2.3f))), 0.04f, 0.04f, MeshCylinder, 0.3f, 0.3f, 0.3f);
        for (int k = 0; k < 2; k++)
        {
            DrawItem* lamp = IslandItem(b, Place(Add(V(at.X, base + 2.6f, at.Z), Mul(f, -1.0f + k * 2.2f)), V(0.18f, 0.06f, 0.18f)), 1.0f, 0.15f, 0.1f, MeshSphere);
            if (lamp) lamp->Params[0] = 0.8f;
        }
    }
    if (!IslandEmitDynamic) AddOuter(*b.Fps, Add(V(at.X, base + 1.6f, at.Z), Mul(f, 0.5f)), V(3.0f, 3.2f, 7.5f));
}

void BuildIslandShore(Bench& b, Random& rng)
{
    for (int i = 0; i < 260; i++)
    {
        float x = rng.Range(-560, 560), z = rng.Range(-700, -420);
        float h = IslandHeight(x, z);
        if (h < -0.3f || h > 2.6f) continue;
        float roll = rng.Unit();
        if (roll < 0.35f) BuildBeachRock(b, rng, V(x, h, z), rng.Range(0.3f, 1.4f));
        else if (roll < 0.47f) BuildDriftwood(b, rng, V(x, h, z));
        else if (roll < 0.58f && Abs(x) > 40) BuildHedgehog(b, rng, V(x, h, z));
    }
    for (int i = 0; i < 80; i++)
    {
        float side = i % 2 ? 1.0f : -1.0f;
        float x = side * rng.Range(260, 520), z = rng.Range(-700, -560);
        float h = IslandHeight(x, z);
        if (h > 1.5f || h < -4.0f) continue;
        BuildBeachRock(b, rng, V(x, Max(h, -1.5f), z), rng.Range(1.2f, 3.8f));
    }
    float bunkerX[3] = { -150, 30, 190 };
    for (int i = 0; i < 3; i++)
    {
        float x = bunkerX[i];
        float z = -575;
        for (int k = 0; k < 40 && IslandHeight(x, z) < 2.3f; k++) z += 2;
        BuildBunker(b, rng, V(x, 0, z), Pi + rng.Range(-0.2f, 0.2f));
        BuildSandbags(b, rng, V(x + 4.5f, 0, z - 1), V(x + 14, 0, z - 3), 3);
        BuildSandbags(b, rng, V(x - 14, 0, z - 3), V(x - 4.5f, 0, z - 1), 3);
    }
    for (float x = -260; x < 260; x += 26)
    {
        float z = -585;
        for (int k = 0; k < 40 && IslandHeight(x, z) < 1.6f; k++) z += 2;
        if (rng.Unit() < 0.75f) BuildBarbedWire(b, V(x, 0, z), V(x + 20, 0, z + rng.Range(-2, 2)));
    }
    BuildPier(b, V(-330, 0, -600), V(-330, 0, -680));
}

void BuildIslandVegetation(Bench& b, Random& rng)
{
    for (int i = 0; i < 2600; i++)
    {
        float x = rng.Range(-600, 600), z = rng.Range(-660, 120);
        float h = IslandHeight(x, z);
        if (h < 1.7f) continue;
        if (Length(V(x, 0, z + 545)) < 40 || InTown(x, z, 4) || InStory(x, z, 4)) continue;
        if (Abs(x - Sin(z * 0.012f) * 14) < 10 && z < -250) continue;
        float coast = IslandCoast(x, z);
        bool palmBand = coast < 150;
        float density = WorldFbm(x * 0.01f, z * 0.01f, 5, 3);
        if (!palmBand && density < 0.42f) continue;
        if (rng.Unit() < (palmBand ? 0.55f : 0.42f))
        {
            float a = rng.Range(0, 2 * Pi);
            Vec lean = palmBand ? Normalize(V(rng.Range(-0.4f, 0.4f), 0, -1)) : V(Cos(a), 0, Sin(a));
            BuildPalm(b, rng, V(x, h - 0.2f, z), rng.Range(6.5f, 12.5f), lean);
        }
        else BuildShrub(b, rng, V(x, h, z), rng.Range(0.9f, 1.8f));
    }
}

void BuildCanopyTree(Bench& b, Random& rng, Vec base, float size)
{
    float h = size * rng.Range(1.1f, 1.6f);
    Surface(Static(b, Place(Add(base, V(0, h * 0.5f, 0)), V(size * 0.11f, h, size * 0.11f)), 0.2f, 0.17f, 0.13f, MeshTaper), MaterialWood, 1.5f);
    int blobs = 2 + static_cast<int>(rng.Next() % 2);
    float tone = rng.Range(0.75f, 1.1f);
    for (int k = 0; k < blobs; k++)
    {
        float r = size * rng.Range(0.55f, 0.8f);
        Vec c = Add(base, V(rng.Range(-0.4f, 0.4f) * size, h + rng.Range(-0.15f, 0.3f) * size, rng.Range(-0.4f, 0.4f) * size));
        DrawItem* d = Static(b, Place(c, V(r * 2, r * 1.4f, r * 2)), 0.1f * tone, 0.21f * tone, 0.08f * tone, MeshRock);
        Surface(d, MaterialGrass, 0.5f);
    }
    AddOuter(*b.Fps, Add(base, V(0, h * 0.5f, 0)), V(size * 0.12f, h, size * 0.12f));
}

void BuildJungle(Bench& b, Random& rng)
{
    for (int i = 0; i < 26000 && b.StaticCount < b.StaticCapacity - 4000; i++)
    {
        float x = rng.Range(-620, 620), z = rng.Range(-560, 720);
        float coast = IslandCoast(x, z);
        if (coast < 140) continue;
        float h = IslandHeight(x, z);
        if (h < 3 || h > 150) continue;
        if (Length(V(x, 0, z + 545)) < 55 || InTown(x, z, 10) || InStory(x, z, 6)) continue;
        if (Abs(x - RoadX(z)) < 14 && z < -250) continue;
        float density = WorldFbm(x * 0.008f, z * 0.008f, 21, 3);
        if (density < 0.3f || rng.Unit() > 0.6f) continue;
        BuildCanopyTree(b, rng, V(x, h - 0.3f, z), rng.Range(7.0f, 12.0f));
    }
}

void BuildTown(Bench& b, Random& rng);
void BuildNorth(Bench& b, Random& rng);

void BuildTownEdge(Bench& b, Random& rng)
{
    for (int i = 0; i < 5000 && b.StaticCount < b.StaticCapacity - 3000; i++)
    {
        float x = rng.Range(-190, 190), z = rng.Range(-600, -200);
        if (InTown(x, z, 3)) continue;
        bool nearTown = InTown(x, z, 70);
        bool nearPad = Length(V(x, 0, z + 545)) > 36 && Length(V(x, 0, z + 545)) < 95;
        if (!nearTown && !nearPad) continue;
        if (Abs(x - Sin(z * 0.012f) * 14) < 9 && z < -250) continue;
        float h = IslandHeight(x, z);
        if (h < 1.8f) continue;
        float roll = rng.Unit();
        if (roll < 0.35f) BuildCanopyTree(b, rng, V(x, h - 0.3f, z), rng.Range(5.0f, 9.0f));
        else if (roll < 0.6f) BuildPalm(b, rng, V(x, h - 0.2f, z), rng.Range(6.0f, 12.0f), Normalize(V(rng.Range(-1, 1), 0, rng.Range(-1, 1))));
        else BuildShrub(b, rng, V(x, h, z), rng.Range(1.0f, 2.2f));
    }
}

void BuildTownWoods(Bench& b, Random& rng)
{
    for (int i = 0; i < 2600 && b.StaticCount < b.StaticCapacity - 4000; i++)
    {
        float x = rng.Range(-104, 104), z = rng.Range(-486, -254);
        bool corridor = Abs(x) < 38.5f;
        bool band = Abs(x) < 99.5f && z > -391.5f && z < -319;
        bool harbor = x < -32 && z < -382;
        if (corridor || band || harbor) continue;
        float h = IslandHeight(x, z);
        if (h < 1.8f) continue;
        float roll = rng.Unit();
        if (roll < 0.42f) BuildCanopyTree(b, rng, V(x, h - 0.3f, z), rng.Range(5.5f, 9.5f));
        else if (roll < 0.66f) BuildPalm(b, rng, V(x, h - 0.2f, z), rng.Range(7.0f, 13.0f), Normalize(V(rng.Range(-1, 1), 0, rng.Range(-1, 1))));
        else BuildShrub(b, rng, V(x, h, z), rng.Range(1.2f, 2.6f));
    }
}

void BuildIsland(Bench& b)
{
    Random rng = { 20261216u };
    IslandFireCount = IslandBulbCount = IslandPostCount = IslandRoomCount = 0;
    BuildIslandShore(b, rng);
    BuildTown(b, rng);
    BuildNorth(b, rng);
    BuildIslandVegetation(b, rng);
    BuildJungle(b, rng);
    BuildTownEdge(b, rng);
    BuildTownWoods(b, rng);
}

const float HeliCine = 12.0f, HeliDrop = 3.0f;
float IslandAfter = 0;
bool IslandMatesLanded = false;

void UpdateRotorSound(Bench& b, Vec pos, float fade = 1)
{
    int level = 0;
    if (b.Front.Enabled && b.Front.Screen == FrontNone && !b.Player.MatchOver && fade > 0)
    {
        float distance = Length(Sub(pos, b.Eye));
        float attenuation = 1 - Smooth(distance / 85);
        level = static_cast<int>(10 * b.Front.Volume * b.Front.RotorVolume * attenuation * fade + 0.5f);
    }
    __atomic_store_n(&b.Sounds.RotorLevel, level, __ATOMIC_RELEASE);
}

void IslandHeliPose(Bench& b, float t, Vec& pos, float& yaw)
{
    float g = Ground(b, 4, -547);
    Vec p0 = V(70, 60, -1000), mid = V(36, 52, -760), p1 = V(4, g + 38, -552), p2 = V(4, g + 0.9f, -547), p3 = V(280, 110, -940);
    float sway = Sin(t * 1.7f) * 0.25f;
    const float approach = 7.5f;
    if (t < approach)
    {
        float k = Smooth(t / approach);
        Vec a = LerpVec(p0, mid, k), c = LerpVec(mid, p1, k);
        pos = LerpVec(a, c, k);
        Vec dir = Sub(LerpVec(mid, p1, Min(1.0f, k + 0.05f)), LerpVec(p0, mid, Min(1.0f, k + 0.05f)));
        yaw = Atan2Approx(dir.X, dir.Z);
    }
    else if (t < HeliCine)
    {
        float k = (t - approach) / (HeliCine - approach);
        k = 1 - (1 - k) * (1 - k);
        pos = LerpVec(p1, p2, k);
        yaw = Lerp(Atan2Approx(p1.X - mid.X, p1.Z - mid.Z), 0.0f, Smooth(Min(1.0f, k * 2)));
    }
    else if (t < HeliCine + HeliDrop + 1.5f)
    {
        pos = p2;
        yaw = 0;
    }
    else
    {
        float k = Clamp((t - HeliCine - HeliDrop - 1.5f) / 14, 0, 1);
        Vec up = Add(p2, V(0, 42, 4));
        if (k < 0.35f) { pos = LerpVec(p2, up, Smooth(k / 0.35f)); yaw = 0; }
        else { float q = Smooth((k - 0.35f) / 0.65f); pos = LerpVec(up, p3, q); yaw = Lerp(0.0f, 2.5f, Smooth(Min(1.0f, q * 2))); }
    }
    pos.Y += sway;
}

Vec IslandHeliDoor(Bench& b, float t, float& yaw)
{
    Vec pos;
    IslandHeliPose(b, t, pos, yaw);
    Vec f = V(Sin(yaw), 0, Cos(yaw)), r = V(Cos(yaw), 0, -Sin(yaw));
    return Add(pos, Add(Add(Mul(r, 0.9f), Mul(f, 0.6f)), V(0, 0.85f, 0)));
}

float IslandHeliTime(Bench& b) { return b.Player.Playing ? HeliCine + HeliDrop + IslandAfter : b.Player.IntroTime; }

void DrawIslandHeli(Bench& b)
{
    if (b.Fps->Ending)
    {
        float te = b.Fps->EndingTime;
        float g = Ground(b, 42, 348);
        Vec pos = V(42, g + Max(0.9f, 45 - te * 7.5f), 352);
        IslandEmitDynamic = true;
        BuildTransportHelicopter(b, pos, -1.2f, b.Time * 28, false);
        IslandEmitDynamic = false;
        UpdateRotorSound(b, pos, 1 - Smooth((te - 6) / 3));
        return;
    }
    float t = IslandHeliTime(b);
    if (!b.Player.Playing) { IslandAfter = 0; IslandMatesLanded = false; }
    else if (!FrontFrozen(b.Front)) IslandAfter += b.Dt;
    if (t > HeliCine + HeliDrop + 18)
    {
        UpdateRotorSound(b, {}, 0);
        return;
    }
    Vec pos;
    float yaw;
    IslandHeliPose(b, t, pos, yaw);
    IslandEmitDynamic = true;
    BuildTransportHelicopter(b, pos, yaw, t * 28, false);
    IslandEmitDynamic = false;
    UpdateRotorSound(b, pos);
}

enum Speaker : int32_t { SpkAnvil, SpkEgret, SpkWrench, SpkBeacon, SpkRaven, SpkQin, SpkTape, SpkVulcan, SpkLin, SpkObjective, SpkVance, SpkRoss, SpkGraves };
const float SpeakerColor[13][3] = { { 1.0f, 0.86f, 0.55f }, { 1.0f, 0.62f, 0.66f }, { 1.0f, 0.68f, 0.32f }, { 0.55f, 0.92f, 0.55f }, { 0.5f, 0.82f, 1.0f }, { 0.88f, 0.86f, 0.7f },
    { 0.72f, 0.74f, 0.76f }, { 1.0f, 0.38f, 0.3f }, { 0.78f, 1.0f, 0.55f }, { 1.0f, 1.0f, 1.0f }, { 0.45f, 0.88f, 1.0f }, { 1.0f, 0.45f, 0.14f }, { 0.92f, 0.35f, 0.72f } };

enum IslandLine : int32_t
{
    LQin1, LRaven1, LEgret1, LWrench1, LQin2,
    LRavenTown, LBeaconCheckpoint, LWrenchCheckpointDone, LWrenchAmmo, LWrenchAmmoDone,
    LBeaconStreet, LAnvilStreet, LBeaconTower, LRavenNorth, LEgretNorth, LAnvilClear, LRavenDone, LWrenchDone,
    LSpot1, LSpot2, LSpot3, LSpot4, LSpot5,
    LHit1, LHit2, LHit3,
    LKill1, LKill2, LKill3, LKill4,
    LNade1, LNade2,
    LHurt1, LHurt2,
    LAmmoLow,
    LIdle1, LIdle2, LIdle3, LIdle4,
    LBeaconJungle, LEgretZombie, LWrenchZombie, LBeaconOutpost, LTape1, LRavenLin, LEgretHorde, LWrenchHold, LEgretExploder, LBeaconHoldDone, LRavenCreek,
    LBeaconBridge, LWrenchAmbush, LVulcanIntro, LAnvilCore, LBeaconDrones, LEgretCharge, LVulcanDeath, LRavenVulcan,
    LEgretSmell, LBeaconInside, LWrenchSpitter, LRavenValve, LWrenchValve, LEgretBrood, LAnvilSacs, LBeaconRegrow, LWrenchBroodDead, LTapeLog, LEgretLog,
    LRavenLab, LWrenchLift, LEgretLift, LBeaconGuards, LWrenchCharger, LEgretChains, LAnvilTumors, LBeaconQuake, LWrenchStunned, LRavenKey,
    LRavenFinal, LLinZero, LLinEvolve, LAnvilHeart, LEgretCollapse, LEgretOver, LAnvilSample, LQinPad, LRavenEnd, LAnvilEnd,
    LZombie1, LZombie2, LZombie3,
    OFollow, OCheckpoint, OAmmo, OStreet, OTower, OClearTown,
    ONorthGate, OTrail, OOutpost, ORecorder, OHoldOutpost, OCreek,
    OBridgeHead, OCross, OVulcan,
    OFactory, OValve, OHoldValve, OBrood, OLog,
    OLabGate, OElevator, OLabClear, OMatriarch, OKey, OLiftUp,
    OHQ, OVault, OZero, OSample, OExtract, OEnd,
    NVulcan, NBrood, NMatriarch, NZero,
    LTankIntro, LTankAnvil, LTankDecoy1, LTankDecoy2, LTankWarn, LTankHalf, LTankDead, LTankRecharge, OTank, NTank,
    LWrenchReady, OSupplyReady, OSupplyWait,
    OHealName, OKeyH,
    LRavenSwamp,
    LEgretSwamp,
    LPumpPower,
    LPumpRecord,
    OSwamp,
    OPumpLift,
    OPump,
    OArchive,
    OPumpReturn,
    LPumpExit,
    LBridgeSurge,
    OLabSeal,
    LLabSeal,
    LLabMemory,
    OExtractionHold,
    LExtractionHold,
    OAreaReturn,
    LBeaconKennel, LEgretHound, LAnvilHoundTip, LWrenchHoundDead, OKennel, OHound, NHound,
    OStaff1,
    OStaff2,
    OStaff3,
    OStaff4,
    OIntake,
    OWard,
    OTransfer,
    OEvac,
    OCold,
    OThaw,
    OChill,
    OFrozen,
    OGarden,
    OToxin,
    OSeed,
    OFilter,
    OArchiveRow,
    ORelayCart,
    OOverride,
    OTrace,
    OGrid,
    OTurbine,
    OCell,
    OGridLoop,
    OSignal,
    OBroadcast,
    OCrewCall,
    OHoldAir,
    OBackToLab,
    OLabScan,
    OLabCart,
    OLabHold,
    OLabLink,
    OLabLinkEnd,
    OLabSecure,
    OLabGateWest,
    LIntake,
    LCold,
    LGarden,
    LArchiveRow,
    LGrid,
    LSignal,
    LReturnLab,
    OHarbor, ORadarTower, OSchoolRadio, ONorthBreach,
    LHarborIntro, LHarborShip, LVultureTaunt, LVultureDead, LSchoolIntercept, LNorthBreach, LGasExplosion,
    OLoggingCamp, ODrowned, NDrowned,
    LLoggingShotgun, LDrownedIntro, LDrownedTip, LDrownedDead,
    ODamPower, ODamBreaker, OVanceRadio,
    LDamIntro, LDamLmg, LDamBreakerDone, LVanceMutiny,
    OQuarantine, OBoardTank, OTankBoss, OBlastDoor, OCraneHint,
    LCanyonIntro, LThermiteUnlock, LTankBoard, LIronjawIntro, LIronjawDead, LBlastDoorOpen, LCraneDrop,
    OArmoryEm, LArmoryEm, LBlackoutStart, LBlackoutClear, LHelixClash,
    OCrashBlackbox, ORotunda, OReactorEscape,
    LCrashBlackbox, LWardenIntro, LWardenDead, LTurretHacked, LReactorEscape,
    OSawmillClear, OOtisLog, OSawmillGen, OCamp14Reach, OCamp14Autopsy, OCamp14Jammers, OCamp14Outbreak,
    OSluiceReach, ORossBoss, OSluiceGate, OSwampNests, OPumpEntryClear,
    NRoss,
    LSawmillIntro, LOtisTape, LSawmillGenDone, LCamp14Intro, LCamp14Autopsy, LCamp14JammersDone, LCamp14Clash,
    LRossTaunt, LRossDead, LSluiceOpened, LSwampNestsIntro, LSwampNestsDone, LDrownedCoilShock,
    OSouthTrench, OVanceBroadcast, ODamCrest, ODamGallery, ODamTransformers,
    OEastCliffReach, OEastHowitzers, OGravesBoss, OGravesCodes,
    OBridgeMidPush, OBridgeUnderBombs, OBridgeNorthExit,
    OCitadelOuter, OCitadelRamparts, OCitadelArmory, OCitadelNorthGate,
    NGraves,
    LSouthTrenchIntro, LVanceSos1, LDamCrestIntro, LDamGalleryDone, LDamTransDone,
    LEastCliffIntro, LHowitzerBlown, LGravesTaunt, LGravesDead,
    LBridgePush, LBridgeBombCrisis, LBridgeBombsSafe,
    LCitadelOuterIntro, LCitadelArmoryDone, LVanceDying, LVulcanCryoShock, LCitadelGateOpen,
    IslandLineCount
};

struct LineDef { int32_t Speaker; const wchar_t* Text[4]; };
const LineDef IslandLines[] = {
    { SpkQin, { L"瑞克：还有九十秒抵达黑礁岛。风暴太猛，疯狗，我只能在降落点悬停五秒！", L"Rick: Ninety seconds to Black Reef. Storm's brutal, Mad Dog — five-second hover, tops!", L"Rick: Noventa segundos até o Recife Negro. Tempestade brava, Mad Dog — cinco segundos no ar!", L"瑞克：還有九十秒抵達黑礁島。風暴太猛，瘋狗，我只能在降落點懸停五秒！" } },
    { SpkRaven, { L"海耶斯上校：疯狗，铁脊佣兵团封锁了沉港危镇。突破防线，把零号原初样本完整带回来。", L"Col. Hayes: Mad Dog, Ironridge PMC locked down Sunken Harbor. Break through and secure Zero.", L"Cel. Hayes: Mad Dog, a Ironridge PMC fechou o Porto Afundado. Rompam e tragam a amostra Zero.", L"海耶斯上校：瘋狗，鐵脊傭兵團封鎖了沉港危鎮。突破防線，把零號原初樣本完整帶回來。" } },
    { SpkEgret, { L"克莱尔：我和科尔在电台上照应。马库斯跟你落地，杰克。", L"Claire: Cole and I will stay on comms. Marcus is landing with you, Jack.", L"Claire: Eu e Cole ficamos no rádio. Marcus desembarca com você, Jack.", L"克萊爾：我和科爾在電台上照應。馬庫斯跟你落地，傑克。" } },
    { SpkWrench, { L"马库斯：弹药带齐了。杰克，落地我跟你走！", L"Marcus: Ammo's packed. Right behind you on the ground, Jack!", L"Marcus: Munição pronta. Em terra eu vou com você, Jack!", L"馬庫斯：彈藥帶齊了。傑克，落地我跟你走！" } },
    { SpkQin, { L"瑞克：全员落地！祝你们好运，疯狗小队，保持频道畅通！", L"Rick: Boots on deck! Good hunting, Mad Dog squad — keep your channel open!", L"Rick: Todos em terra! Boa caça, esquadrão Mad Dog — mantenham o rádio aberto!", L"瑞克：全員落地！祝你們好運，瘋狗小隊，保持頻道暢通！" } },
    { SpkRaven, { L"海耶斯上校：沉港危镇卡死了北上山谷的咽喉。西南泊位还有铁脊的雷达塔，先拔掉外圍。", L"Col. Hayes: Sunken Harbor chokes the northern valley. Ironridge holds the dock radar tower.", L"Cel. Hayes: O Porto Afundado bloqueia o vale norte. A Ironridge controla a torre de radar.", L"海耶斯上校：沉港危鎮卡死了北上山谷的咽喉。西南泊位還有鐵脊的雷達塔，先拔掉外圍。" } },
    { SpkBeacon, { L"科尔：南口检查站发现铁脊哨兵，沙袋后架着重机枪，还有防暴盾兵。", L"Cole: Ironridge sentries at the south checkpoint. Heavy MG behind sandbags, plus riot shields.", L"Cole: Sentinelas da Ironridge no posto sul. Metralhadora pesada e escudos balísticos.", L"科爾：南口檢查站發現鐵脊哨兵，沙袋後架著重機槍，還有防暴盾兵。" } },
    { SpkWrench, { L"马库斯：南口哨卡解决！铁脊这帮雇佣兵装备不赖。", L"Marcus: South checkpoint cleared! Ironridge spared no expense on gear.", L"Marcus: Posto sul limpo! A Ironridge veio bem equipada.", L"馬庫斯：南口哨卡解決！鐵脊這幫僱傭兵裝備不賴。" } },
    { SpkWrench, { L"马库斯：杰克，备用弹匣和磁吸炸药都在我包里。打空了按 F 找我领，每三分钟整备一包。", L"Marcus: Jack, spare mags and mag-charges are in my pack. Press F on me — one resupply every 3 min.", L"Marcus: Jack, munição e bombas estão comigo. Aperte F perto de mim — um pacote a cada 3 min.", L"馬庫斯：傑克，備用彈匣和磁吸炸藥都在我包裡。打空了按 F 找我領，每三分鐘整備一包。" } },
    { SpkWrench, { L"马库斯：弹药和炸药补满了，疯狗！下一包三分钟后就绪。", L"Marcus: Topped off, Mad Dog! Next pack ready in three minutes.", L"Marcus: Tudo cheio, Mad Dog! Próximo pacote em três minutos.", L"馬庫斯：彈藥和炸藥補滿了，瘋狗！下一包三分鐘後就緒。" } },
    { SpkBeacon, { L"科尔：主街路障和加油站两侧全是火力点，注意高处狙击手的红外激光线！", L"Cole: Hostiles on Main Street and the gas station. Watch for sniper laser beams up high!", L"Cole: Inimigos na rua principal e no posto. Olho nos lasers dos snipers no alto!", L"科爾：主街路障和加油站兩側全是火力點，注意高處狙擊手的紅外激光線！" } },
    { SpkAnvil, { L"疯狗：科尔，报高处枪手的位置。马库斯，压制正面！", L"Mad Dog: Cole, call out shooters above us. Marcus, cover the street!", L"Mad Dog: Cole, avise onde estão os atiradores. Marcus, cubra a rua!", L"瘋狗：科爾，報高處槍手的位置。馬庫斯，壓制正面！" } },
    { SpkBeacon, { L"科尔：港口雷达塔顶的狙击手压制住了整个街区，必须端掉那座塔楼！", L"Cole: A marksman atop the harbor radar tower has the Docks zeroed. We need that tower!", L"Cole: Um atirador na torre de radar domina o porto. Precisamos tomar aquela torre!", L"科爾：港口雷達塔頂的狙擊手壓制住了整個街區，必須端掉那座塔樓！" } },
    { SpkRaven, { L"海耶斯上校：看到北方山脊上的探照灯了吗？那就是深环生物与铁脊的联合主堡。", L"Col. Hayes: See those searchlights on the northern ridge? That's the DeepRing-Ironridge citadel.", L"Cel. Hayes: Veem os holofotes na crista norte? É a cidadela da DeepRing e Ironridge.", L"海耶斯上校：看到北方山脊上的探照燈了嗎？那就是深環生物與鐵脊的聯合主堡。" } },
    { SpkEgret, { L"克莱尔：……等等，杰克，北边隧道口外的雨林里有东西在嚎叫。", L"Claire: ...Hold on, Jack. Something inhuman is howling beyond the north tunnel.", L"Claire: ...Espera, Jack. Tem algo uivando além do túnel norte.", L"克萊爾：……等等，傑克，北邊隧道口外的雨林裡有東西在嚎叫。" } },
    { SpkAnvil, { L"疯狗：先把危镇里的铁脊残部彻底清干净，一个活口不留。", L"Mad Dog: Sweep the last Ironridge squads out of town first. Leave nobody behind us.", L"Mad Dog: Varram os últimos esquadrões da Ironridge primeiro. Ninguém fica nas nossas costas.", L"瘋狗：先把危鎮裡的鐵脊殘部徹底清乾淨，一個活口不留。" } },
    { SpkRaven, { L"海耶斯上校：干得漂亮，疯狗。炸开北口山体隧道，进入内陆雨林——小心，岛上已经失控了。", L"Col. Hayes: Solid work, Mad Dog. Breach the north tunnel into the jungle — stay sharp, it's loose.", L"Cel. Hayes: Bom trabalho, Mad Dog. Explodam o túnel norte rumo à selva — cuidado lá dentro.", L"海耶斯上校：幹得漂亮，瘋狗。炸開北口山體隧道，進入內陸雨林——小心，島上已經失控了。" } },
    { SpkWrench, { L"马库斯：失控？上校，深环生物到底在山里养了什么鬼东西？", L"Marcus: Loose? Colonel, what the hell was DeepRing breeding inside that mountain?", L"Marcus: Solto? Coronel, o que diabos a DeepRing estava criando naquela montanha?", L"馬庫斯：失控？上校，深環生物到底在山裡養了什麼鬼東西？" } },
    { SpkBeacon, { L"科尔：发现铁脊佣兵！", L"Cole: Ironridge contact!", L"Cole: Contato da Ironridge!", L"科爾：發現鐵脊傭兵！" } },
    { SpkEgret, { L"克莱尔：二楼窗口有枪手！", L"Claire: Shooter in the second-floor window!", L"Claire: Atirador na janela do segundo andar!", L"克萊爾：二樓窗口有槍手！" } },
    { SpkWrench, { L"马库斯：正面接敌，火力压制！", L"Marcus: Hostiles up front, pinning 'em down!", L"Marcus: Inimigos à frente, segurando no fogo!", L"馬庫斯：正面接敵，火力壓制！" } },
    { SpkBeacon, { L"科尔：左侧高台有目标！", L"Cole: Target on the left elevation!", L"Cole: Alvo no alto à esquerda!", L"科爾：左側高台有目標！" } },
    { SpkEgret, { L"克莱尔：右翼包抄过来了！", L"Claire: Flanking movement on the right!", L"Claire: Flanqueando pela direita!", L"克萊爾：右翼包抄過來了！" } },
    { SpkWrench, { L"马库斯：擦破点皮，小意思！", L"Marcus: Just a graze, I'm good!", L"Marcus: Só de raspão, tô inteiro!", L"馬庫斯：擦破點皮，小意思！" } },
    { SpkEgret, { L"克莱尔：马库斯在被压制，帮他看住侧翼！", L"Claire: Marcus is pinned down. Watch his flank!", L"Claire: Marcus está sob fogo. Cubra o flanco dele!", L"克萊爾：馬庫斯在被壓制，幫他看住側翼！" } },
    { SpkBeacon, { L"科尔：马库斯中弹了，先找掩体。", L"Cole: Marcus is hit. Get to cover first.", L"Cole: Marcus foi atingido. Procurem cobertura.", L"科爾：馬庫斯中彈了，先找掩體。" } },
    { SpkBeacon, { L"科尔：目标确认击毙。", L"Cole: Tango down.", L"Cole: Alvo eliminado.", L"科爾：目標確認擊斃。" } },
    { SpkWrench, { L"马库斯：倒下！下一个！", L"Marcus: Dropped him! Next!", L"Marcus: Caiu! Próximo!", L"馬庫斯：倒下！下一個！" } },
    { SpkEgret, { L"克莱尔：击倒一个！", L"Claire: Hostile down!", L"Claire: Um a menos!", L"克萊爾：擊倒一個！" } },
    { SpkWrench, { L"马库斯：又干掉一个！", L"Marcus: Scratch another!", L"Marcus: Mais um pro chão!", L"馬庫斯：又幹掉一個！" } },
    { SpkEgret, { L"克莱尔：手雷！快散开！", L"Claire: Grenade! Move!", L"Claire: Granada! Saiam!", L"克萊爾：手雷！快散開！" } },
    { SpkWrench, { L"马库斯：小心脚下，爆炸预警！", L"Marcus: Incoming blast, clear out!", L"Marcus: Explosão vindo, afastem!", L"馬庫斯：小心腳下，爆炸預警！" } },
    { SpkEgret, { L"克莱尔：杰克，你流血了！找掩体扎急救针！", L"Claire: Jack, you're bleeding! Take cover and pop a stim!", L"Claire: Jack, você tá sangrando! Cobertura e usa o estimulante!", L"克萊爾：傑克，你流血了！找掩體扎急救針！" } },
    { SpkWrench, { L"马库斯：疯狗，别硬扛，退回掩体！", L"Marcus: Mad Dog, don't tank it — fall back to cover!", L"Marcus: Mad Dog, não força — volta pra cobertura!", L"馬庫斯：瘋狗，別硬扛，退回掩體！" } },
    { SpkWrench, { L"马库斯：疯狗，你弹匣快见底了，过来按 F 拿补给！", L"Marcus: Mad Dog, you're running dry — hit me up for ammo!", L"Marcus: Mad Dog, sua munição tá acabando — vem pegar comigo!", L"馬庫斯：瘋狗，你彈匣快見底了，過來按 F 拿補給！" } },
    { SpkEgret, { L"克莱尔：这鬼风暴把整座港口都泡进海水里了。", L"Claire: This storm drowned half the harbor in seawater.", L"Claire: Essa tempestade afundou metade do porto no mar.", L"克萊爾：這鬼風暴把整座港口都泡進海水裡了。" } },
    { SpkWrench, { L"马库斯：镇上的居民全被铁脊清空了……一艘撤离船都没留。", L"Marcus: Ironridge cleared out every civilian... didn't leave a single boat.", L"Marcus: A Ironridge sumiu com os civis... não deixaram um barco.", L"馬庫斯：鎮上的居民全被鐵脊清空了……一艘撤離船都沒留。" } },
    { SpkBeacon, { L"科尔：……看码头集装箱上的抓痕。这不是枪弹打出来的。", L"Cole: ...Check the claw marks on those containers. Bullets didn't make those.", L"Cole: ...Vejam as marcas de garras nos contêineres. Não foram tiros.", L"科爾：……看碼頭集裝箱上的抓痕。這不是槍彈打出來的。" } },
    { SpkEgret, { L"克莱尔：隔离封条是从里面被硬生生撕开的。", L"Claire: Those quarantine seals were ripped open from the inside.", L"Claire: Os lacres de quarentena foram rasgados por dentro.", L"克萊爾：隔離封條是從裡面被硬生生撕開的。" } },
    { SpkBeacon, { L"科尔：雨林浓雾能见度不到四十米，跟紧队形。", L"Cole: Jungle fog cuts visibility under forty meters. Keep tight spacing.", L"Cole: A névoa na selva corta a visão. Mantenham a formação.", L"科爾：雨林濃霧能見度不到四十米，跟緊隊形。" } },
    { SpkEgret, { L"克莱尔：天哪……它们身上还穿着深环员工的工装！", L"Claire: God... they're still wearing DeepRing work jumpsuits!", L"Claire: Meu Deus... ainda vestem os uniformes da DeepRing!", L"克萊爾：天哪……它們身上還穿著深環員工的工裝！" } },
    { SpkWrench, { L"马库斯：它们已经不是人了！瞄准头部打！", L"Marcus: Nothing human left in 'em! Aim for the head!", L"Marcus: Não são mais humanos! Fogo na cabeça!", L"馬庫斯：它們已經不是人了！瞄準頭部打！" } },
    { SpkBeacon, { L"科尔：前方铁脊河谷哨所，岗亭全毁，没有活人通讯。", L"Cole: Ironridge river outpost ahead. Guardhouse is wrecked — radio silence.", L"Cole: Posto do rio à frente. Guarita destruída — silêncio no rádio.", L"科爾：前方鐵脊河谷哨所，崗亭全毀，沒有活人通訊。" } },
    { SpkTape, { L"录音：……泄漏绝不是事故！维克多·默瑟博士亲自锁死了地下排水闸门……", L"Recording: ...no accident! Dr. Victor Mercer locked the underground floodgates himself...", L"Gravação: ...não foi acidente! O Dr. Victor Mercer trancou as comportas pessoalmente...", L"錄音：……洩漏絕不是事故！維克多·默瑟博士親自鎖死了地下排水閘門……" } },
    { SpkRaven, { L"海耶斯上校：维克多·默瑟，深环生物首席科学家。五角大楼的简报里隐瞒了他的名字。", L"Col. Hayes: Victor Mercer, DeepRing's chief scientist. Langley scrubbed his name from our brief.", L"Cel. Hayes: Victor Mercer, cientista-chefe da DeepRing. Omitiram o nome dele do briefing.", L"海耶斯上校：維克多·默瑟，深環生物首席科學家。五角大樓的簡報裡隱瞞了他的名字。" } },
    { SpkEgret, { L"克莱尔：尸潮！它们顺着河滩雾气扑过来了！", L"Claire: Horde incoming! They're charging out of the river fog!", L"Claire: Horda vindo! Estão saindo da névoa do rio!", L"克萊爾：屍潮！它們順著河灘霧氣撲過來了！" } },
    { SpkWrench, { L"马库斯：依托哨所沙袋结阵！别让畸变体冲垮防线！", L"Marcus: Man the outpost sandbags! Don't let 'em breach the perimeter!", L"Marcus: Atrás dos sacos de areia! Não deixem romper o perímetro!", L"馬庫斯：依託哨所沙袋結陣！別讓畸變體衝垮防線！" } },
    { SpkEgret, { L"克莱尔：小心自爆囊体！腹腔发绿光的那只会在近身炸开！", L"Claire: Bloater! Its abdomen's glowing green — drop it before it gets close!", L"Claire: Inchado! A barriga brilha verde — derrubem antes que encoste!", L"克萊爾：小心自爆囊體！腹腔發綠光的那隻會在近身炸開！" } },
    { SpkBeacon, { L"科尔：哨所周边净空。暂时安全。", L"Cole: Outpost perimeter clear. Catch your breath.", L"Cole: Perímetro limpo. Por enquanto.", L"科爾：哨所周邊淨空。暫時安全。" } },
    { SpkRaven, { L"海耶斯上校：地下水力网已恢复。沿峡谷北上，夺取悬崖水坝与跨谷大桥！", L"Col. Hayes: Subterranean grid restored. Push north to the cliffside dam and canyon bridge!", L"Cel. Hayes: Rede subterrânea ativa. Avancem para a represa e a ponte do cânion!", L"海耶斯上校：地下水力網已恢復。沿峽谷北上，奪取懸崖水壩與跨谷大橋！" } },
    { SpkBeacon, { L"科尔：大桥南岸有阶梯炮台，桥面还架设了高压电磁脉冲网！", L"Cole: Terraced gun pits on the south bank, and high-voltage EM barriers across the bridge deck!", L"Cole: Casamatas na margem sul e barreiras eletromagnéticas no convés da ponte!", L"科爾：大橋南岸有階梯砲台，橋面還架設了高壓電磁脈衝網！" } },
    { SpkWrench, { L"马库斯：对岸高台有迫击炮手和激光狙击手！盯紧地面红圈预警！", L"Marcus: Mortar teams and laser snipers on the far bunkers! Watch the red blast rings!", L"Marcus: Morteiros e snipers a laser do outro lado! Olho nos círculos vermelhos no chão!", L"馬庫斯：對岸高台有迫擊砲手和激光狙擊手！盯緊地面紅圈預警！" } },
    { SpkVulcan, { L"火神·沃尔坎：疯狗沃克……默瑟博士给了我全新的血清装甲。这座要塞就是你们的坟墓！", L"Vulcan: Mad Dog Walker... Dr. Mercer forged me in serum and steel. Nobody crosses my fortress!", L"Vulcan: Mad Dog Walker... O Dr. Mercer me forjou em soro e aço. Ninguém passa desta fortaleza!", L"火神·沃爾坎：瘋狗沃克……默瑟博士給了我全新的血清裝甲。這座要塞就是你們的墳墓！" } },
    { SpkAnvil, { L"疯狗：他背上焊着橙色血清抑制罐！科尔引开正面，绕到背后打爆抑制器！", L"Mad Dog: Orange serum canisters welded to his spine! Draw his fire, flank and crack that rig!", L"Mad Dog: Cilindros laranja soldados nas costas dele! Distraiam e flanqueiem para destruir!", L"瘋狗：他背上焊著橙色血清抑制罐！科爾引開正面，繞到背後打爆抑制器！" } },
    { SpkBeacon, { L"科尔：他甩出了活体再生孢子囊！先清掉地上的孢子，否则他的护甲打不穿！", L"Cole: He hurled regenerative spore pods! Shoot the pods first or his armor shrugs us off!", L"Cole: Ele lançou cápsulas regenerativas! Destruam as cápsulas primeiro!", L"科爾：他甩出了活體再生孢子囊！先清掉地上的孢子，否則他的護甲打不穿！" } },
    { SpkEgret, { L"克莱尔：重装冲撞！快横向推进闪避！", L"Claire: Heavy bull-charge! Thruster-dash sideways!", L"Claire: Investida pesada! Usem o propulsor pro lado!", L"克萊爾：重裝衝撞！快橫向推進閃避！" } },
    { SpkVulcan, { L"火神·沃尔坎：别打开深山巨门……默瑟在山体里面……造了真正的地狱……", L"Vulcan: Don't breach the mountain gate... Mercer built... real hell inside that rock...", L"Vulcan: Não abram o portão da montanha... Mercer criou... o inferno dentro da rocha...", L"火神·沃爾坎：別打開深山巨門……默瑟在山體裡面……造了真正的地獄……" } },
    { SpkRaven, { L"海耶斯上校：火神倒了，铁脊北岸防线崩溃！继续推进，目标深山峡谷巨门基地！", L"Col. Hayes: Vulcan's down, Ironridge's line is broken! Push into the deep-mountain fortress!", L"Cel. Hayes: Vulcan caiu! Avancem para a base do cânion e o superportão da montanha!", L"海耶斯上校：火神倒了，鐵脊北岸防線崩潰！繼續推進，目標深山峽谷巨門基地！" } },
    { SpkEgret, { L"克莱尔：整座山体被掏空了……空气里全是培养液和焦油的恶臭。", L"Claire: They hollowed out the whole mountain... the air reeks of bio-fluid and cordite.", L"Claire: Escavaram a montanha inteira... o ar fede a fluido biológico.", L"克萊爾：整座山體被掏空了……空氣裡全是培養液和焦油的惡臭。" } },
    { SpkBeacon, { L"科尔：山体巨厅内部全是培养槽和畸变体，制高点在二楼横跨天桥。", L"Cole: Subterranean megahall's crawling with bio-vats and mutants. Control bridge is on level two.", L"Cole: O megassalão subterrâneo está cheio de tanques e mutantes. Ponte de controle no 2º nível.", L"科爾：山體巨廳內部全是培養槽和畸變體，制高點在二樓橫跨天橋。" } },
    { SpkWrench, { L"马库斯：当心强酸喷吐者！别踩进地上的荧光毒液池！", L"Marcus: Acid spitters! Stay clear of those glowing green pools!", L"Marcus: Cuspidores de ácido! Fiquem fora das poças verdes!", L"馬庫斯：當心強酸噴吐者！別踩進地上的螢光毒液池！" } },
    { SpkRaven, { L"海耶斯上校：登上巨厅二层控制天桥，锁死培养液主泄压阀，阻止生化毒雾扩散！", L"Col. Hayes: Take the level-two control bridge and seal the main bio-valve before the mist spreads!", L"Cel. Hayes: Subam na ponte de controle e fechem a válvula principal antes que o gás vaze!", L"海耶斯上校：登上巨廳二層控制天橋，鎖死培養液主洩壓閥，阻止生化毒霧擴散！" } },
    { SpkWrench, { L"马库斯：液压阀卡得很死，正在强行闭锁！疯狗，守住天桥楼梯口！", L"Marcus: Hydraulic valve is seized — cranking it shut! Mad Dog, hold those bridge stairs!", L"Marcus: A válvula travou — forçando o fechamento! Mad Dog, segure as escadas!", L"馬庫斯：液壓閥卡得很死，正在強行閉鎖！瘋狗，守住天橋樓梯口！" } },
    { SpkEgret, { L"克莱尔：天哪……中央培养井裂开了，母巢巨兽爬出来了！", L"Claire: My God... the central bio-pit ruptured! The Brood Behemoth is loose!", L"Claire: Meu Deus... o poço central rompeu! A Mãe da Ninhada saiu!", L"克萊爾：天哪……中央培養井裂開了，母巢巨獸爬出來了！" } },
    { SpkAnvil, { L"疯狗：瞄准它体表发光的孵化卵囊！天桥上有重型行车开关，能砸它一下狠的！", L"Mad Dog: Shoot its glowing brood sacs! And check the bridge crane console — drop the load on it!", L"Mad Dog: Atirem nos sacos brilhantes! E usem o painel do guindaste na ponte para esmagá-la!", L"瘋狗：瞄準它體表發光的孵化卵囊！天橋上有重型行車開關，能砸它一下狠的！" } },
    { SpkBeacon, { L"科尔：它的孵化囊再生了，继续集火弱点！", L"Cole: Brood sacs regenerated — focus fire on the glowing nodes!", L"Cole: Os sacos regeneraram — concentrem fogo nos pontos brilhantes!", L"科爾：它的孵化囊再生了，繼續集火弱點！" } },
    { SpkWrench, { L"马库斯：这头几吨重的烂肉总算彻底趴窝了！", L"Marcus: That multi-ton freak is finally down for the count!", L"Marcus: Esse monstro de toneladas finalmente caiu de vez!", L"馬庫斯：這頭幾噸重的爛肉總算徹底趴窩了！" } },
    { SpkTape, { L"默瑟博士日志：十二名受试者只是筛选。原初零号的完美宿主……从一开始就是我自己。", L"Dr. Mercer's Log: The twelve subjects were mere trials. Primordial Zero's true host... is me.", L"Diário do Dr. Mercer: Os doze sujeitos foram testes. O verdadeiro hospedeiro do Zero... sou eu.", L"默瑟博士日誌：十二名受試者只是篩選。原初零號的完美宿主……從一開始就是我自己。" } },
    { SpkEgret, { L"克莱尔：默瑟把自己变成了零号母体？！他疯了！", L"Claire: Mercer fused himself into Primordial Zero?! He's completely insane!", L"Claire: Mercer fundiu a si mesmo no Zero?! Ele enlouqueceu!", L"克萊爾：默瑟把自己變成了零號母體？！他瘋了！" } },
    { SpkRaven, { L"海耶斯上校：核心研究所深藏在地下断层裂谷里，乘重型矿井货梯深入下层！", L"Col. Hayes: The core research wings sit inside a deep subterranean chasm. Take the shaft lift down!", L"Cel. Hayes: As alas de pesquisa ficam numa fenda subterrânea. Desçam pelo elevador de carga!", L"海耶斯上校：核心研究所深藏在地下斷層裂谷裡，乘重型礦井貨梯深入下層！" } },
    { SpkWrench, { L"马库斯：这台矿井升降机直通地下百米岩层，千万别在这时候断缆。", L"Marcus: Hundred meters of solid basalt around this shaft... pray the cables hold.", L"Marcus: Cem metros de basalto neste poço... torçam pros cabos aguentarem.", L"馬庫斯：這台礦井升降機直通地下百米岩層，千萬別在這時候斷纜。" } },
    { SpkEgret, { L"克莱尔：马库斯，闭上你的乌鸦嘴，准备迎战。", L"Claire: Don't jinx it, Marcus. Weapons up.", L"Claire: Vira essa boca pra lá, Marcus. Armas prontas.", L"克萊爾：馬庫斯，閉上你的烏鴉嘴，準備迎戰。" } },
    { SpkBeacon, { L"科尔：螺旋卫队！深环的私属重装灭口部队，全套防弹甲——用爆头或电磁步枪击穿！", L"Cole: Helix Guard! DeepRing's black-ops clean-up squad in full plate — headshots or EM rail!", L"Cole: Guarda Hélice! Tropas de extermínio da DeepRing — tiros na cabeça ou rifle EM!", L"科爾：螺旋衛隊！深環的私屬重裝滅口部隊，全套防彈甲——用爆頭或電磁步槍擊穿！" } },
    { SpkWrench, { L"马库斯：重甲狂暴体冲出来了！小心正面钢板！", L"Marcus: Armored juggernaut charging! Watch that welded front plate!", L"Marcus: Bruto blindado avançando! Cuidado com a placa frontal!", L"馬庫斯：重甲狂暴體衝出來了！小心正面鋼板！" } },
    { SpkEgret, { L"克莱尔：主厅深渊的钛合金锁链崩断了……裂颚暴君挣脱束缚了！", L"Claire: The titanium chains in the central pit snapped... the Matriarch Tyrant broke loose!", L"Claire: As correntes de titânio arrebentaram... a Matriarca Tirana se soltou!", L"克萊爾：主廳深淵的鈦合金鎖鏈崩斷了……裂顎暴君掙脫束縛了！" } },
    { SpkAnvil, { L"疯狗：集火它背脊和肩部的三处发光神经瘤！全部击破就能打出硬直！", L"Mad Dog: Focus fire on the three glowing neural tumors! Pop all three to stagger it!", L"Mad Dog: Concentrem fogo nos três tumores neurais brilhantes para atordoá-la!", L"瘋狗：集火它背脊和肩部的三處發光神經瘤！全部擊破就能打出硬直！" } },
    { SpkBeacon, { L"科尔：双段震地冲击波！跳开或者看准地面黄圈扩散间隙！", L"Cole: Double seismic shockwave! Jump the rings or read the amber ground pulse!", L"Cole: Dupla onda sísmica! Pulem os anéis ou desviem do pulso âmbar!", L"科爾：雙段震地衝擊波！跳開或者看準地面黃圈擴散間隙！" } },
    { SpkWrench, { L"马库斯：它撞柱眩晕了！趁现在全力倾泻火力打头！", L"Marcus: It slammed a pillar — stunned! Dump everything into its skull!", L"Marcus: Bateu na coluna — está tonta! Descarreguem tudo na cabeça!", L"馬庫斯：它撞柱眩暈了！趁現在全力傾瀉火力打頭！" } },
    { SpkRaven, { L"海耶斯上校：夺取圣殿密钥，搭乘北侧高速井梯直抵山顶悬崖主堡！", L"Col. Hayes: Grab the sanctuary key and ride the north shaft lift straight to the summit citadel!", L"Cel. Hayes: Peguem a chave do santuário e subam pelo elevador norte até a cidadela!", L"海耶斯上校：奪取聖殿密鑰，搭乘北側高速井梯直抵山頂懸崖主堡！" } },
    { SpkRaven, { L"海耶斯上校：最后一战了，疯狗。攻破悬崖主堡，终结维克多·默瑟的疯狂计划！", L"Col. Hayes: Final push, Mad Dog. Storm the cliffside citadel and end Victor Mercer's madness!", L"Cel. Hayes: Último ataque, Mad Dog. Invadam a cidadela e acabem com a loucura de Mercer!", L"海耶斯上校：最後一戰了，瘋狗。攻破懸崖主堡，終結維克多·默瑟的瘋狂計劃！" } },
    { SpkLin, { L"维克多·默瑟：沃克队长，你们以为是来回收一支试管？看看我——我就是原初零号！", L"Victor Mercer: Capt. Walker, you thought you came for a vial? Behold — I AM Primordial Zero!", L"Victor Mercer: Cap. Walker, acharam que vieram buscar um frasco? Vejam — EU SOU o Zero!", L"維克多·默瑟：沃克隊長，你們以為是來回收一支試管？看看我——我就是原初零號！" } },
    { SpkLin, { L"维克多·默瑟：旧人类脆弱不堪……唯有吞噬与进化，才是永恒！", L"Victor Mercer: Old humanity is brittle... only assimilation and evolution endure!", L"Victor Mercer: A velha humanidade é frágil... só a evolução é eterna!", L"維克多·默瑟：舊人類脆弱不堪……唯有吞噬與進化，才是永恆！" } },
    { SpkAnvil, { L"疯狗：切断四根反应堆能量导管，集火他胸腔暴露的原初核心！两边炮塔终端也能骇入助战！", L"Mad Dog: Sever the four reactor conduits and hammer his exposed core! Hack the ceiling turrets too!", L"Mad Dog: Cortem os quatro dutos do reator e atirem no núcleo! Hackeiem as torretas também!", L"瘋狗：切斷四根反應堆能量導管，集火他胸腔暴露的原初核心！兩邊砲塔終端也能駭入助戰！" } },
    { SpkEgret, { L"克莱尔：反应堆自毁倒计时启动了！整座地下圣殿要在六十秒内塌陷！", L"Claire: Reactor self-destruct triggered! The whole subterranean dome collapses in sixty seconds!", L"Claire: Autodestruição do reator ativada! O domo subterrâneo vai ruir em sessenta segundos!", L"克萊爾：反應堆自毀倒計時啟動了！整座地下聖殿要在六十秒內塌陷！" } },
    { SpkEgret, { L"克莱尔：默瑟倒下了……原初核心停止跳动了！", L"Claire: Mercer's down... the Primordial core stopped pulsing!", L"Claire: Mercer caiu... o núcleo primordial parou!", L"克萊爾：默瑟倒下了……原初核心停止跳動了！" } },
    { SpkAnvil, { L"疯狗：零号核心样本已提取！全员冲出反应堆，撤往悬崖停机坪！", L"Mad Dog: Zero core sample extracted! Sprint out of the reactor — move to the cliff helipad!", L"Mad Dog: Amostra Zero extraída! Corram do reator — direto pro heliponto do penhasco!", L"瘋狗：零號核心樣本已提取！全員衝出反應堆，撤往懸崖停機坪！" } },
    { SpkQin, { L"瑞克：疯狗！我的黑鹰正顶着狂风进场！点亮悬崖停机坪信标，死守最后四十五秒！", L"Rick: Mad Dog! Pushing through the gale now! Light the cliff pad beacon and hold 45 seconds!", L"Rick: Mad Dog! Entrando contra o vendaval! Acendam o sinal do heliponto e segurem 45 segundos!", L"瑞克：瘋狗！我的黑鷹正頂著狂風進場！點亮懸崖停機坪信標，死守最後四十五秒！" } },
    { SpkRaven, { L"海耶斯上校：疯狗小队，确认全员登机。零号样本与黑礁岛证据都在你们手上？", L"Col. Hayes: Mad Dog squad, confirm all aboard. Do you have Zero and the Black Reef files?", L"Cel. Hayes: Esquadrão Mad Dog, todos a bordo? Estão com o Zero e os arquivos da ilha?", L"海耶斯上校：瘋狗小隊，確認全員登機。零號樣本與黑礁島證據都在你們手上？" } },
    { SpkAnvil, { L"疯狗：全拿到了，上校。告诉五角大楼——黑礁岛的真相，谁也别想掩盖。", L"Mad Dog: Every last piece, Colonel. Tell command nobody's burying the truth of Black Reef.", L"Mad Dog: Tudo conosco, Coronel. Avise ao comando que ninguém vai enterrar a verdade.", L"瘋狗：全拿到了，上校。告訴五角大樓——黑礁島的真相，誰也別想掩蓋。" } },
    { SpkEgret, { L"克莱尔：变异体扑过来了！", L"Claire: Mutants incoming!", L"Claire: Mutantes vindo!", L"克萊爾：變異體撲過來了！" } },
    { SpkWrench, { L"马库斯：尸群冲锋，稳住火线！", L"Marcus: Swarm rushing in, hold the line!", L"Marcus: Enxame avançando, segurem a linha!", L"馬庫斯：屍群衝鋒，穩住火線！" } },
    { SpkBeacon, { L"科尔：注意近身那只，动作很快。", L"Cole: Watch the runner right next to you. It's fast.", L"Cole: Cuidado com o corredor aí do lado. É rápido.", L"科爾：注意近身那隻，動作很快。" } },
    { SpkObjective, { L"跟随小队，推进至危镇南口", L"Advance with the squad to the south checkpoint", L"Avance com o esquadrão até o posto sul", L"跟隨小隊，推進至危鎮南口" } },
    { SpkObjective, { L"肃清铁脊南口检查站", L"Clear the Ironridge south checkpoint", L"Limpe o posto sul da Ironridge", L"肅清鐵脊南口檢查站" } },
    { SpkObjective, { L"找马库斯整备弹药与磁吸炸弹（按 F）", L"Resupply ammo & mag-bombs from Marcus (press F)", L"Pegue munição e bombas com Marcus (tecla F)", L"找馬庫斯整備彈藥與磁吸炸彈（按 F）" } },
    { SpkObjective, { L"突破危镇主街与加油站防线", L"Break through Main Street & the gas station", L"Rompa a rua principal e o posto", L"突破危鎮主街與加油站防線" } },
    { SpkObjective, { L"攻占港口雷达塔制高点", L"Storm the Harbor Radar Control Tower", L"Tome a Torre de Radar do Porto", L"攻佔港口雷達塔制高點" } },
    { SpkObjective, { L"清剿危镇与滨海酒店铁脊残敌", L"Eliminate remaining Ironridge forces in town", L"Elimine as forças restantes da Ironridge", L"清剿危鎮與濱海酒店鐵脊殘敵" } },
    { SpkObjective, { L"穿过北口山体隧道进入雨林", L"Push through the north mountain tunnel", L"Atravesse o túnel norte rumo à selva", L"穿過北口山體隧道進入雨林" } },
    { SpkObjective, { L"沿雨林雾道突进", L"Advance along the fogbound jungle trail", L"Avance pela trilha na névoa da selva", L"沿雨林霧道突進" } },
    { SpkObjective, { L"搜索沦陷的铁脊河谷哨所", L"Search the overrun Ironridge river outpost", L"Vasculhe o posto avançado do rio", L"搜索淪陷的鐵脊河谷哨所" } },
    { SpkObjective, { L"勘查深环研究员遗体录音（按 F）", L"Inspect the DeepRing researcher's recorder (F)", L"Examine o gravador do pesquisador (F)", L"勘查深環研究員遺體錄音（按 F）" } },
    { SpkObjective, { L"死守河谷哨所，击退迷雾尸潮", L"Defend the river outpost against the fog horde", L"Defenda o posto contra a horda da névoa", L"死守河谷哨所，擊退迷霧屍潮" } },
    { SpkObjective, { L"沿峡谷前往悬崖水坝与大桥", L"Advance up the gorge to the dam & bridge", L"Siga pelo desfiladeiro até a represa e ponte", L"沿峽谷前往懸崖水壩與大橋" } },
    { SpkObjective, { L"夺取大桥南岸阶梯炮台阵地", L"Capture the south bridgehead artillery terraces", L"Tome as baterias da cabeceira sul", L"奪取大橋南岸階梯砲台陣地" } },
    { SpkObjective, { L"突击横跨双拱钢铁大桥", L"Storm across the double-arch canyon bridge", L"Atravesse a ponte de arco duplo do cânion", L"突擊橫跨雙拱鋼鐵大橋" } },
    { SpkObjective, { L"击败铁脊重甲队长·火神", L"Defeat Ironridge Heavy Captain Vulcan", L"Derrote o Capitão Pesado Vulcan", L"擊敗鐵脊重甲隊長·火神" } },
    { SpkObjective, { L"突入深山峡谷基地外围防线", L"Enter the Deep-Mountain Canyon Fortress", L"Entre na Fortaleza do Cânion Profundo", L"突入深山峽谷基地外圍防線" } },
    { SpkObjective, { L"登上山体巨厅二层天桥，关闭主阀（按 F）", L"Reach the 2F Megahall bridge & shut valve (F)", L"Suba na ponte 2F e feche a válvula (F)", L"登上山體巨廳二層天橋，關閉主閥（按 F）" } },
    { SpkObjective, { L"死守二层控制天桥直至阀门锁死", L"Defend the control bridge until valve locks", L"Defenda a ponte até a válvula travar", L"死守二層控制天橋直至閥門鎖死" } },
    { SpkObjective, { L"击败畸变巨兽·母巢卫（可用天桥行车重砸）", L"Defeat Brood Behemoth (Overhead Crane ready)", L"Derrote a Mãe da Ninhada (Guindaste ativo)", L"擊敗畸變巨獸·母巢衛（可用天橋行車重砸）" } },
    { SpkObjective, { L"调查默瑟博士悬挑玻璃主控室（按 F）", L"Inspect Dr. Mercer's glass executive suite (F)", L"Investigue a sala de vidro do Dr. Mercer (F)", L"調查默瑟博士懸挑玻璃主控室（按 F）" } },
    { SpkObjective, { L"抵达深层断层研究所矿井入口", L"Reach the deep-chasm research shaft entrance", L"Chegue ao poço do laboratório subterrâneo", L"抵達深層斷層研究所礦井入口" } },
    { SpkObjective, { L"启动重型矿井升降机（按 F）", L"Activate the deep-shaft freight lift (press F)", L"Ative o elevador do poço profundo (tecla F)", L"啟動重型礦井升降機（按 F）" } },
    { SpkObjective, { L"突破螺旋卫队与变异体混战大厅", L"Fight through the Helix vs. Mutant core clash", L"Atravesse o confronto Hélice vs. Mutantes", L"突破螺旋衛隊與變異體混戰大廳" } },
    { SpkObjective, { L"击败裂颚母体·暴君", L"Defeat the Split-Jaw Matriarch Tyrant", L"Derrote a Matriarca Tirana", L"擊敗裂顎母體·暴君" } },
    { SpkObjective, { L"夺取零号圣殿密钥（按 F）", L"Take the Zero Sanctuary security key (press F)", L"Pegue a chave do Santuário Zero (tecla F)", L"奪取零號聖殿密鑰（按 F）" } },
    { SpkObjective, { L"乘北侧高速井梯升向山顶主堡（按 F）", L"Ride the north lift to the summit citadel (F)", L"Suba pelo elevador norte até a cidadela (F)", L"乘北側高速井梯升向山頂主堡（按 F）" } },
    { SpkObjective, { L"攻破悬崖多层铁脊防空阵地", L"Storm the terraced cliffside AA defenses", L"Rompa as defesas antiaéreas do penhasco", L"攻破懸崖多層鐵脊防空陣地" } },
    { SpkObjective, { L"开启地下零号反应堆圣殿大门（按 F）", L"Unseal the Zero Reactor Sanctuary (press F)", L"Abra o Santuário do Reator Zero (tecla F)", L"開啟地下零號反應堆聖殿大門（按 F）" } },
    { SpkObjective, { L"击败原初体·零号（维克多·默瑟博士）", L"Defeat Primordial Zero (Dr. Victor Mercer)", L"Derrote o Primordial Zero (Dr. Victor Mercer)", L"擊敗原初體·零號（維克多·默瑟博士）" } },
    { SpkObjective, { L"从反应堆核心提取零号原初样本（按 F）", L"Extract the Primordial Zero core sample (F)", L"Extraia a amostra primordial Zero (tecla F)", L"從反應堆核心提取零號原初樣本（按 F）" } },
    { SpkObjective, { L"冲向悬崖风暴停机坪撤离", L"Sprint to the cantilevered storm helipad", L"Corra para o heliponto do penhasco", L"衝向懸崖風暴停機坪撤離" } },
    { SpkObjective, { L"四角州行动 · 完", L"Operation Four Corners · Complete", L"Operação Quatro Cantos · Fim", L"四角州行動 · 完" } },
    { SpkObjective, { L"铁脊重甲队长 · 火神沃尔坎", L"IRONRIDGE HEAVY CAPTAIN · VULCAN", L"CAPITÃO PESADO IRONRIDGE · VULCAN", L"鐵脊重甲隊長 · 火神沃爾坎" } },
    { SpkObjective, { L"深山培养巨兽 · 母巢卫", L"MEGAVAT BEHEMOTH · BROOD GUARDIAN", L"COLOSSO DA INCUBADORA · MÃE DA NINHADA", L"深山培養巨獸 · 母巢衛" } },
    { SpkObjective, { L"地下裂谷主宰 · 裂颚暴君", L"CHASM APEX · SPLIT-JAW MATRIARCH", L"PREDADORA DO ABISMO · MATRIARCA TIRANA", L"地下裂谷主宰 · 裂顎暴君" } },
    { SpkObjective, { L"原初体 · 零号（维克多·默瑟）", L"PRIMORDIAL · ZERO (DR. VICTOR MERCER)", L"PRIMORDIAL · ZERO (DR. VICTOR MERCER)", L"原初體 · 零號（維克多·默瑟）" } },
    { SpkBeacon, { L"科尔：地面在震动！北街冲出铁脊重型主战坦克“铁锤号”！全体进掩体！", L"Cole: Ground's shaking! Ironridge heavy tank 'Hammer' rolling down North Street! Cover!", L"Cole: O chão treme! Tanque pesado 'Martelo' da Ironridge na rua norte! Cobertura!", L"科爾：地面在震動！北街衝出鐵脊重型主戰坦克「鐵錘號」！全體進掩體！" } },
    { SpkAnvil, { L"疯狗：步枪打不穿复合装甲！贴两颗磁吸炸弹炸毁它（按住 G 蓄力，松开投掷）！", L"Mad Dog: Rifle rounds bounce right off! Stick two mag-bombs on its hull (hold G, release)!", L"Mad Dog: Balas não furam! Grudem duas bombas magnéticas no casco (segure G e solte)!", L"瘋狗：步槍打不穿複合裝甲！貼兩顆磁吸炸彈炸毀它（按住 G 蓄力，鬆開投擲）！" } },
    { SpkWrench, { L"马库斯：我吸引炮塔主炮！疯狗，趁它转头冲上去贴炸药！", L"Marcus: I'll bait the main turret! Mad Dog, flank and slap a charge on it!", L"Marcus: Eu atraio a torre! Mad Dog, flanqueie e cole a carga!", L"馬庫斯：我吸引砲塔主砲！瘋狗，趁它轉頭衝上去貼炸藥！" } },
    { SpkWrench, { L"马库斯：看这边，铁皮罐头！杰克，就是现在，绕到侧后方！", L"Marcus: Eyes on me, tin can! Jack, now, hit its flank!", L"Marcus: Olha pra cá, lata velha! Jack, agora, pelo flanco!", L"馬庫斯：看這邊，鐵皮罐頭！傑克，就是現在，繞到側後方！" } },
    { SpkBeacon, { L"科尔：主炮锁定你了！快撤出地面的红色弹着圈！", L"Cole: 120mm locked on you! Sprint out of the red impact ring!", L"Cole: Canhão travado em você! Saia do círculo vermelho!", L"科爾：主砲鎖定你了！快撤出地面的紅色彈著圈！" } },
    { SpkWrench, { L"马库斯：命中一发磁吸炸药！装甲裂了，广场铁脊步兵压上来了！", L"Marcus: First mag-charge hit home! Armor's cracked — Ironridge infantry closing in!", L"Marcus: Primeira bomba explodiu! Blindagem rachada — infantaria chegando!", L"馬庫斯：命中一發磁吸炸藥！裝甲裂了，廣場鐵脊步兵壓上來了！" } },
    { SpkEgret, { L"克莱尔：“铁锤号”殉爆了！干得太漂亮了，疯狗！", L"Claire: Hammer cooked off! Hell of a throw, Mad Dog!", L"Claire: O Martelo explodiu! Belo lançamento, Mad Dog!", L"克萊爾：「鐵錘號」殉爆了！幹得太漂亮了，瘋狗！" } },
    { SpkAnvil, { L"疯狗：磁吸炸弹还在充能，利用柱廊周旋！", L"Mad Dog: Mag-charge still recharging — use the plaza pillars for cover!", L"Mad Dog: Bomba recarregando — usem as colunas de cobertura!", L"瘋狗：磁吸炸彈還在充能，利用柱廊周旋！" } },
    { SpkObjective, { L"炸毁铁脊“铁锤号”坦克（磁吸炸弹 G ×2）", L"Destroy Ironridge Tank 'Hammer' (Mag-Bomb G x2)", L"Destrua o Tanque 'Martelo' (Bomba G x2)", L"炸毀鐵脊「鐵錘號」坦克（磁吸炸彈 G ×2）" } },
    { SpkObjective, { L"铁脊重型主战坦克 · 铁锤号", L"IRONRIDGE HEAVY MBT · HAMMER", L"TANQUE PESADO IRONRIDGE · MARTELO", L"鐵脊重型主戰坦克 · 鐵錘號" } },
    { SpkWrench, { L"马库斯：疯狗，新一批弹药包整备完毕，随时过来按 F 领！", L"Marcus: Fresh ammo pack's rigged and ready, Mad Dog — press F anytime!", L"Marcus: Pacote novo de munição pronto, Mad Dog — aperte F quando quiser!", L"馬庫斯：瘋狗，新一批彈藥包整備完畢，隨時過來按 F 領！" } },
    { SpkObjective, { L"马库斯补给：就绪", L"Marcus resupply: ready", L"Munição (Marcus): pronta", L"馬庫斯補給：就緒" } },
    { SpkObjective, { L"马库斯补给", L"Marcus resupply", L"Munição (Marcus)", L"馬庫斯補給" } },
    { SpkObjective, { L"急救针", L"Stim", L"Estimulante", L"急救針" } },
    { SpkObjective, { L"H", L"H", L"H", L"H" } },
    { SpkRaven, { L"海耶斯上校：主路被山洪冲毁了。西侧红树林沼泽深处有深环地下水力站还在发求救信标。", L"Col. Hayes: Landslide took the main road. A subterranean hydro plant west of the swamp sends SOS.", L"Cel. Hayes: A estrada ruiu. Uma usina subterrânea a oeste do pântano emite SOS.", L"海耶斯上校：主路被山洪沖毀了。西側紅樹林沼澤深處有深環地下水力站還在發求救信標。" } },
    { SpkEgret, { L"克莱尔：穿沼泽找回两组应急电池才能启动井梯……求救广播在我们脚下几十米深处。", L"Claire: Recover two power cells in the swamp for the lift... that SOS is coming from deep below.", L"Claire: Precisamos das células no pântano... o SOS vem de dezenas de metros abaixo.", L"克萊爾：穿沼澤找回兩組應急電池才能啟動井梯……求救廣播在我們腳下幾十米深處。" } },
    { SpkWrench, { L"马库斯：水力大坝双涡轮厅断电了！站进两座涡轮机的蓝色灯圈完成并网重启。", L"Marcus: Twin turbine halls are dark! Stand inside both blue rings to synchronize the hydro generators.", L"Marcus: As duas turbinas apagaram! Fiquem nos círculos azuis para religar a usina.", L"馬庫斯：水力大壩雙渦輪廳斷電了！站進兩座渦輪機的藍色燈圈完成並網重啟。" } },
    { SpkBeacon, { L"科尔：求救信号是弗兰克·霍尔工头留下的自动循环！撤离名单被删了，查西南变电档案室！", L"Cole: Automated SOS from Foreman Frank Hall! Someone wiped the roster — check the SW archive!", L"Cole: SOS automático do encarregado Frank Hall! Apagaram a lista — chequem o arquivo SO!", L"科爾：求救訊號是弗蘭克·霍爾工頭留下的自動循環！撤離名單被刪了，查西南變電檔案室！" } },
    { SpkObjective, { L"穿越荧光红树林沼泽，抵达水力井梯", L"Cross the mangrove swamp to the hydro shaft lift", L"Atravesse o manguezal até o elevador", L"穿越螢光紅樹林沼澤，抵達水力井梯" } },
    { SpkObjective, { L"按 F 乘重型井梯深入地下水力发电设施", L"Press F to descend into the Underground Hydro Plant", L"Use F para descer à Usina Hidrelétrica Subterrânea", L"按 F 乘重型井梯深入地下水力發電設施" } },
    { SpkObjective, { L"站进双涡轮大厅灯圈，重启两台水轮发电机", L"Synchronize both hydro turbines inside the lit rings", L"Religue as duas turbinas nos círculos marcados", L"站進雙渦輪大廳燈圈，重啟兩台水輪發電機" } },
    { SpkObjective, { L"按 F 调取西南变电室的工头撤离备份", L"Press F to read Foreman Hall's archive backup", L"Use F para ler o backup do arquivo oeste", L"按 F 調取西南變電室的工頭撤離備份" } },
    { SpkObjective, { L"避开高压漏电水道，回东侧井梯按 F 返回地表", L"Avoid electrified water & take the east lift up (F)", L"Evite a água eletrificada e suba no elevador leste (F)", L"避開高壓漏電水道，回東側井梯按 F 返回地表" } },
    { SpkEgret, { L"克莱尔：工头霍尔的记录写着，十二名工人被当成试验体押去了地下翼区！积水带电了，走干道！", L"Claire: Hall's log says twelve workers were shipped to the lab as subjects! Water's live — stay high!", L"Claire: O diário diz que doze operários viraram cobaias! A água está energizada — pelo seco!", L"克萊爾：工頭霍爾的記錄寫著，十二名工人被當成試驗體押去了地下翼區！積水帶電了，走乾道！" } },
    { SpkWrench, { L"马库斯：大桥高压电缆漏电脉冲！黄灯闪烁是预警，红灯放电时立刻切到对面栈桥！", L"Marcus: High-voltage arc surges on the bridge! Amber warns — swap lanes before it flashes red!", L"Marcus: Descargas elétricas na ponte! Âmbar avisa — mude de lado antes do vermelho!", L"馬庫斯：大橋高壓電纜漏電脈衝！黃燈閃爍是預警，紅燈放電時立刻切到對面棧橋！" } },
    { SpkObjective, { L"按墙面灯组数字顺序，按 F 破译隔离门锁", L"Match the wall light sequence on the 3 panels (F)", L"Siga a sequência de luzes nos 3 painéis (F)", L"按牆面燈組數字順序，按 F 破譯隔離門鎖" } },
    { SpkBeacon, { L"科尔：前厅三台终端控制西翼防爆门。数清墙上从左到右的亮灯数量，依次输入！", L"Cole: Three terminals unlock the west blast door. Read the wall light counts left-to-right!", L"Cole: Três terminais abrem a ala oeste. Contem as luzes da esquerda para a direita!", L"科爾：前廳三台終端控制西翼防爆門。數清牆上從左到右的亮燈數量，依次輸入！" } },
    { SpkEgret, { L"克莱尔：收容走廊旁边是军械室！而且你看编号——失踪的水力站工人全被关进了深渊翼区！", L"Claire: Detention armory's right off this hall! And the IDs match — the missing crew was held here!", L"Claire: O arsenal fica ao lado! E os códigos batem — a equipe sumida ficou presa aqui!", L"克萊爾：收容走廊旁邊是軍械室！而且你看編號——失蹤的水力站工人全被關進了深淵翼區！" } },
    { SpkObjective, { L"死守悬崖风暴停机坪信标（45 秒）", L"Hold the storm helipad beacon until extraction (45s)", L"Defenda o sinal do heliponto na tempestade (45s)", L"死守懸崖風暴停機坪信標（45 秒）" } },
    { SpkRaven, { L"海耶斯上校：瑞克的黑鹰已进入最后航线！留在绿色信标圈内，挡住最后的反扑！", L"Col. Hayes: Rick's Black Hawk is on final approach! Hold inside the beacon ring — don't yield!", L"Cel. Hayes: O helicóptero do Rick está na aproximação final! Segurem o círculo do sinal!", L"海耶斯上校：瑞克的黑鷹已進入最後航線！留在綠色信標圈內，擋住最後的反撲！" } },
    { SpkObjective, { L"返回高亮战区继续当前行动", L"Return to the active combat zone", L"Volte para a zona de missão", L"返回高亮戰區繼續當前行動" } },
    { SpkBeacon, { L"科尔：深山峡谷正前方是四十米厚的诺拉德级山体超级防爆巨门！东侧车库有一辆 M1A3 主战坦克！", L"Cole: A 40-meter NORAD-grade mountain blast gate blocks the gorge! Allied M1A3 MBT in the east bay!", L"Cole: Um superportão blindado de 40m fecha a montanha! Há um tanque M1A3 aliado no hangar leste!", L"科爾：深山峽谷正前方是四十米厚的諾拉德級山體超級防爆巨門！東側車庫有一輛 M1A3 主戰坦克！" } },
    { SpkEgret, { L"克莱尔：大地震得太厉害了……巨门外闸冲出了一头披着焊接装甲钢板的攻城巨兽！", L"Claire: The canyon's shaking... an armor-plated Siege Behemoth just smashed into the valley!", L"Claire: O cânion está tremendo... um Colosso de Cerco blindado invadiu o vale!", L"克萊爾：大地震得太厲害了……巨門外閘衝出了一頭披著焊接裝甲鋼板的攻城巨獸！" } },
    { SpkAnvil, { L"疯狗：驾驶 M1A3“先锋号”正面迎战！左键 120 毫米主炮轰碎它的装甲，空格重机枪扫清杂兵！", L"Mad Dog: Roll out in the M1A3 Vanguard! Left-click 120mm cannon on Ironjaw, Space HMG on swarmers!", L"Mad Dog: Avancem com o M1A3 Vanguard! Canhão 120mm no Mandíbula de Ferro, Espaço na metralhadora!", L"瘋狗：駕駛 M1A3「先鋒號」正面迎戰！左鍵 120 毫米主砲轟碎它的裝甲，空格重機槍掃清雜兵！" } },
    { SpkWrench, { L"马库斯：“铁颚”被主炮轰成筛子了！疯狗，调转 120 毫米炮口，轰开那扇山体超级巨门！", L"Marcus: Ironjaw's blown to scrap! Mad Dog, swing that 120mm gun onto the Super Blast Door and fire!", L"Marcus: Mandíbula de Ferro virou sucata! Mad Dog, mire o canhão 120mm no Superportão e atire!", L"馬庫斯：「鐵顎」被主砲轟成篩子了！瘋狗，調轉 120 毫米砲口，轟開那扇山體超級巨門！" } },
    { SpkObjective, { L"肃清深山峡谷东侧装甲车库", L"Secure the east armored motor pool in the canyon", L"Domine o hangar blindado leste do cânion", L"肅清深山峽谷東側裝甲車庫" } },
    { SpkObjective, { L"驾驶 M1A3 坦克击败重装攻城巨兽·铁颚", L"Drive M1A3 Vanguard & destroy Siege Behemoth Ironjaw", L"Pilote o M1A3 e destrua o Colosso Mandíbula de Ferro", L"駕駛 M1A3 坦克擊敗重裝攻城巨獸·鐵顎" } },
    { SpkObjective, { L"重装攻城巨兽 · 铁颚", L"ARMORED SIEGE BEHEMOTH · IRONJAW", L"COLOSSO DE CERCO · MANDÍBULA DE FERRO", L"重裝攻城巨獸 · 鐵顎" } },
    { SpkObjective, { L"找回弗兰克·霍尔工头值班日志", L"Recover Foreman Frank Hall's shift log", L"Recupere o diário de Frank Hall", L"找回弗蘭克·霍爾工頭值班日誌" } },
    { SpkObjective, { L"核对默瑟博士冷链受试体运单", L"Recover Dr. Mercer's cold-chain manifest", L"Recupere o manifesto do Dr. Mercer", L"核對默瑟博士冷鏈受試體運單" } },
    { SpkObjective, { L"寻找艾琳娜·罗素护士刺绣袖口", L"Find Nurse Elena Russo's stitched cuff", L"Ache o punho bordado de Elena Russo", L"尋找艾琳娜·羅素護士刺繡袖口" } },
    { SpkObjective, { L"夺取四角州零号计划最高授权书", L"Secure Project Four Corners authorization", L"Garanta a autorização Quatro Cantos", L"奪取四角州零號計劃最高授權書" } },
    { SpkObjective, { L"弧形外科剧场：护送神经扫描转运床", L"Surgical Amphitheater • Escort neural scan gurney", L"Anfiteatro Cirúrgico • Escolte a maca neural", L"弧形外科劇場：護送神經掃描轉運床" } },
    { SpkObjective, { L"弧形外科剧场：接通神经扫描仪", L"Surgical Amphitheater • Link scanner", L"Anfiteatro • Ligue o scanner", L"弧形外科劇場：接通神經掃描儀" } },
    { SpkObjective, { L"弧形外科剧场：护送隔离扫描床", L"Surgical Amphitheater • Escort gurney", L"Anfiteatro • Escolte a maca", L"弧形外科劇場：護送隔離掃描床" } },
    { SpkObjective, { L"弧形外科剧场：肃清手术看台", L"Surgical Amphitheater • Clear gallery", L"Anfiteatro • Limpe a galeria", L"弧形外科劇場：肅清手術看台" } },
    { SpkObjective, { L"极寒液氮长廊：解除低温封存锁并核验舱体", L"Cryo Tunnel • Release cryo-locks & verify pods", L"Túnel Criogênico • Destrave as cápsulas", L"極寒液氮長廊：解除低溫封存鎖並核驗艙體" } },
    { SpkObjective, { L"极寒液氮长廊：读取受试者冷冻编号", L"Cryo Tunnel • Read subject pod IDs", L"Túnel Crio • Leia os códigos", L"極寒液氮長廊：讀取受試者冷凍編號" } },
    { SpkObjective, { L"极寒液氮长廊：切断异常解冻阀", L"Cryo Tunnel • Halt breach thaw", L"Túnel Crio • Pare o degelo", L"極寒液氮長廊：切斷異常解凍閥" } },
    { SpkObjective, { L"极寒液氮长廊：封存极寒样本", L"Cryo Tunnel • Lock cryo samples", L"Túnel Crio • Trave amostras", L"極寒液氮長廊：封存極寒樣本" } },
    { SpkObjective, { L"破裂生态穹顶：净化中央孢子洗气塔", L"Ruptured Bio-Dome • Purge central spore scrubber", L"Biodomo Rompido • Purgue a torre de esporos", L"破裂生態穹頂：淨化中央孢子洗氣塔" } },
    { SpkObjective, { L"破裂生态穹顶：切断毒根培养管", L"Bio-Dome • Sever toxic root conduits", L"Biodomo • Corte dutos tóxicos", L"破裂生態穹頂：切斷毒根培養管" } },
    { SpkObjective, { L"破裂生态穹顶：护送洗气净化车", L"Bio-Dome • Escort purge scrubber", L"Biodomo • Escolte o purificador", L"破裂生態穹頂：護送洗氣淨化車" } },
    { SpkObjective, { L"破裂生态穹顶：守护高压滤芯", L"Bio-Dome • Defend air filters", L"Biodomo • Defenda os filtros", L"破裂生態穹頂：守護高壓濾芯" } },
    { SpkObjective, { L"深渊悬挑数据桥：追踪艾琳娜护士 13 号心电信号", L"Chasm Data Skybridge • Trace Nurse Elena's Signal 13", L"Ponte do Abismo • Rastreie o Sinal 13 de Elena", L"深淵懸挑數據橋：追蹤艾琳娜護士 13 號心電訊號" } },
    { SpkObjective, { L"深渊悬挑数据桥：转运黑匣服务器", L"Data Skybridge • Escort blackbox cart", L"Ponte de Dados • Escolte o servidor", L"深淵懸挑數據橋：轉運黑匣伺服器" } },
    { SpkObjective, { L"深渊悬挑数据桥：拦截螺旋远程销毁", L"Data Skybridge • Block Helix data wipe", L"Ponte de Dados • Bloqueie o expurgo", L"深淵懸挑數據橋：攔截螺旋遠端銷毀" } },
    { SpkObjective, { L"深渊悬挑数据桥：锁定 13 号心电波形", L"Data Skybridge • Lock Signal 13 ECG", L"Ponte de Dados • Trave o Sinal 13", L"深淵懸挑數據橋：鎖定 13 號心電波形" } },
    { SpkObjective, { L"地热断电岩洞：黑暗频闪下合上地热总闸", L"Blackout Geothermal Cavern • Restore main breaker", L"Caverna Geotérmica • Religue a força no escuro", L"地熱斷電岩洞：黑暗頻閃下合上地熱總閘" } },
    { SpkObjective, { L"地热断电岩洞：保护地热汽轮机", L"Geothermal Cavern • Hold steam turbines", L"Caverna • Defenda as turbinas", L"地熱斷電岩洞：保護地熱汽輪機" } },
    { SpkObjective, { L"地热断电岩洞：押运高压电容车", L"Geothermal Cavern • Escort capacitor", L"Caverna • Escolte o capacitor", L"地熱斷電岩洞：押運高壓電容車" } },
    { SpkObjective, { L"地热断电岩洞：并网接通深渊阵列", L"Geothermal Cavern • Energize comms", L"Caverna • Energize a antena", L"地熱斷電岩洞：並網接通深淵陣列" } },
    { SpkObjective, { L"地下穹顶通讯塔：向海耶斯上校公频广播十二人名单", L"Cavern Comms Spire • Broadcast the 12 names offshore", L"Torre de Rádio • Transmita os 12 nomes à frota", L"地下穹頂通訊塔：向海耶斯上校公頻廣播十二人名單" } },
    { SpkObjective, { L"地下穹顶通讯塔：护送高频发射机", L"Comms Spire • Escort transmitter", L"Torre • Escolte o transmissor", L"地下穹頂通訊塔：護送高頻發射機" } },
    { SpkObjective, { L"地下穹顶通讯塔：上传十二名受害者档案", L"Comms Spire • Upload 12 victim files", L"Torre • Envie os 12 arquivos", L"地下穹頂通訊塔：上傳十二名受害者檔案" } },
    { SpkObjective, { L"地下穹顶通讯塔：死守信号发射塔台", L"Comms Spire • Defend live broadcast", L"Torre • Defenda a transmissão", L"地下穹頂通訊塔：死守訊號發射塔台" } },
    { SpkObjective, { L"沿裂谷通道返回中央核心大厅", L"Return through the chasm tunnel to the Core Hall", L"Volte pelo túnel do abismo ao Salão Central", L"沿裂谷通道返回中央核心大廳" } },
    { SpkObjective, { L"靠近高亮终端按 F，压制本翼敌军", L"Press F at the lit console and clear this cavern wing", L"Use F no terminal iluminado e limpe esta ala", L"靠近高亮終端按 F，壓制本翼敵軍" } },
    { SpkObjective, { L"紧跟轨道转运车，离开蓝圈将暂停推进", L"Stay inside the blue ring to escort the rail cart", L"Fique no círculo azul para escoltar o carro", L"緊跟軌道轉運車，離開藍圈將暫停推進" } },
    { SpkObjective, { L"固守蓝色扫描圈，直至波形同步完成", L"Hold the blue ring until signal sync completes", L"Mantenha o círculo azul até sincronizar", L"固守藍色掃描圈，直至波形同步完成" } },
    { SpkObjective, { L"按 F 拔出能量核心，送往下一座耦合座", L"Press F to pull the core module for the next socket", L"Use F para levar o módulo ao próximo conector", L"按 F 拔出能量核心，送往下一座耦合座" } },
    { SpkObjective, { L"靠近目标耦合座按 F 锁定模块", L"Press F at the target socket to lock the module", L"Use F no conector alvo para travar o módulo", L"靠近目標耦合座按 F 鎖定模組" } },
    { SpkObjective, { L"敌军反扑！死守正在传输的主控终端", L"Counterattack! Defend the transmitting terminal", L"Contra-ataque! Proteja o terminal ativo", L"敵軍反撲！死守正在傳輸的主控終端" } },
    { SpkObjective, { L"沿洞窟导引灯带进入目标实验翼区", L"Follow the cavern guide lights into the target wing", L"Siga as luzes-guia até a ala alvo", L"沿洞窟導引燈帶進入目標實驗翼區" } },
    { SpkEgret, { L"克莱尔：艾琳娜护士的袖口上绣着十二个名字……弧形手术台上的标签却全写着“零号耗材”。", L"Claire: Nurse Elena stitched twelve names on her cuff... yet every surgical table reads 'Zero Stock'.", L"Claire: Elena bordou doze nomes no punho... mas cada mesa cirúrgica diz 'Insumo Zero'.", L"克萊爾：艾琳娜護士的袖口上繡著十二個名字……弧形手術台上的標籤卻全寫著「零號耗材」。" } },
    { SpkWrench, { L"马库斯：极寒长廊的液氮管全裂了，小心冻气减速！这批冷冻舱在泄漏前三天就通电待命了！", L"Marcus: LN2 pipes burst — watch the frost slow! These cryo-pods were powered 3 days BEFORE the leak!", L"Marcus: Tubos de nitrogênio rompidos — cuidado com o gelo! Ligaram as cápsulas antes do acidente!", L"馬庫斯：極寒長廊的液氮管全裂了，小心凍氣減速！這批冷凍艙在洩漏前三天就通電待命了！" } },
    { SpkBeacon, { L"科尔：生态穹顶被变异藤蔓撑裂了！别踩地上的毒液，启动中央洗气塔把孢子抽干！", L"Cole: Mutant roots shattered the geodesic dome! Stay out of the acid and fire up the spore scrubber!", L"Cole: Raízes mutantes romperam o biodomo! Evitem o ácido e liguem a torre purificadora!", L"科爾：生態穹頂被變異藤蔓撐裂了！別踩地上的毒液，啟動中央洗氣塔把孢子抽乾！" } },
    { SpkEgret, { L"克莱尔：深渊悬桥下就是万丈裂谷！找到了——13 号信号是艾琳娜把十二份病历藏进了心电图！", L"Claire: Bottomless chasm below this skybridge! Found it — Elena hid all 12 files in her ECG trace!", L"Claire: Abismo sem fundo sob esta ponte! Achei — Elena escondeu 12 fichas no próprio ECG!", L"克萊爾：深淵懸橋下就是萬丈裂谷！找到了——13 號訊號是艾琳娜把十二份病歷藏進了心電圖！" } },
    { SpkWrench, { L"马库斯：螺旋卫队拉闸断电了！借着红光警示灯和枪口火光杀过去，合上地热总断路器！", L"Marcus: Helix cut the cavern grid! Fight by red strobes and muzzle flash — throw the main breaker!", L"Marcus: A Hélice cortou a luz! Lutem sob os alertas vermelhos e religuem o disjuntor geotérmico!", L"馬庫斯：螺旋衛隊拉閘斷電了！借著紅光警示燈和槍口火光殺過去，合上地熱總斷路器！" } },
    { SpkBeacon, { L"科尔：地热电力接通了穹顶发射塔！把十二名受害者的真名发往海耶斯上校的旗舰公频！", L"Cole: Geothermal power's feeding the comms spire! Broadcast all twelve names to Hayes's flagship!", L"Cole: Energia geotérmica na torre! Transmitam os doze nomes para a nau-capitânia do Cel. Hayes!", L"科爾：地熱電力接通了穹頂發射塔！把十二名受害者的真名發往海耶斯上校的旗艦公頻！" } },
    { SpkEgret, { L"克莱尔：舰队收到完整名单了！等等……核心大厅传来螺旋卫队的惨叫，铁链断了！", L"Claire: Offshore confirmed the roster! Wait... Helix guards screaming in the Core Hall — chains broke!", L"Claire: A frota recebeu a lista! Esperem... gritos da Hélice no Salão Central — correntes partiram!", L"克萊爾：艦隊收到完整名單了！等等……核心大廳傳來螺旋衛隊的慘叫，鐵鏈斷了！" } },
    { SpkObjective, { L"突袭深水沉港与搁浅货轮，肃清泊位守军", L"Raid Sunken Harbor & the grounded cargo freighter", L"Ataque o Porto Afundado e o cargueiro encalhado", L"突襲深水沉港與擱淺貨輪，肅清泊位守軍" } },
    { SpkObjective, { L"攻入四层港口雷达塔，击毙狙击头目“秃鹫”", L"Storm the 4F Radar Tower & eliminate Sniper 'Vulture'", L"Suba a Torre de Radar 4F e elimine o Sniper 'Abutre'", L"攻入四層港口雷達塔，擊斃狙擊頭目「禿鷲」" } },
    { SpkObjective, { L"攻占学校铁脊指挥所，截获加密电台（按 F）", L"Clear the School Command Post & tap Ironridge radio (F)", L"Tome o Comando na Escola e intercepte o rádio (F)", L"攻佔學校鐵脊指揮所，截獲加密電台（按 F）" } },
    { SpkObjective, { L"在北口山体隧道防爆闸门安放炸药突入（按 F）", L"Plant breach charge on the North Tunnel Blast Gate (F)", L"Plante explosivos no Portão do Túnel Norte (F)", L"在北口山體隧道防爆閘門安放炸藥突入（按 F）" } },
    { SpkBeacon, { L"科尔：西南深水泊位停着一艘搁浅的六十五米钢铁货轮，两座龙门吊下面全是铁脊巡逻队。", L"Cole: A 65-meter steel freighter's grounded in the SW basin. Ironridge patrols under both gantry cranes.", L"Cole: Um cargueiro de 65m encalhou na bacia SO. Patrulhas da Ironridge sob os dois guindastes.", L"科爾：西南深水泊位停著一艘擱淺的六十五米鋼鐵貨輪，兩座龍門吊下面全是鐵脊巡邏隊。" } },
    { SpkAnvil, { L"疯狗：借冷库拱顶仓库掩护推进，冲上搁浅货轮甲板，把港区的铁脊火力点连根拔起！", L"Mad Dog: Push past the barrel-vault cold storage, board that freighter deck, and sweep the quay!", L"Mad Dog: Avancem pelo armazém frigorífico, subam no convés do cargueiro e limpem o cais!", L"瘋狗：借冷庫拱頂倉庫掩護推進，衝上擱淺貨輪甲板，把港區的鐵脊火力點連根拔起！" } },
    { SpkVulcan, { L"狙击手“秃鹫”克劳斯：欢迎来到沉港，疯狗沃克！只要我还在雷达塔顶，你们谁也别想活着进城！", L"Wade 'Vulture' Krause: Welcome to Sunken Harbor, Mad Dog! Long as I hold this radar spire, you're dead!", L"Wade 'Abutre' Krause: Bem-vindo ao Porto, Mad Dog! Enquanto eu estiver nesta torre, ninguém passa!", L"狙擊手「禿鷲」克勞斯：歡迎來到沉港，瘋狗沃克！只要我還在雷達塔頂，你們誰也別想活著進城！" } },
    { SpkBeacon, { L"科尔：“秃鹫”克劳斯毙命！港口制高点安全，可以向危镇主街推进了！", L"Cole: 'Vulture' Krause is down! Harbor overwatch is ours — clear to push into Main Street!", L"Cole: 'Abutre' Krause eliminado! Visão do porto garantida — avancem para a rua principal!", L"科爾：「禿鷲」克勞斯斃命！港口制高點安全，可以向危鎮主街推進了！" } },
    { SpkTape, { L"铁脊电台：……各小队注意，“铁锤号”主战坦克已驶入喷泉广场，务必把灰隼小队碾碎在镇中心！", L"Ironridge Radio: ...All units, MBT 'Hammer' has entered Fountain Plaza. Crush Walker's team in town!", L"Rádio Ironridge: ...Todas as unidades, o tanque 'Martelo' entrou na praça. Esmaguem o esquadrão!", L"鐵脊電台：……各小隊注意，「鐵錘號」主戰坦克已駛入噴泉廣場，務必把灰隼小隊碾碎在鎮中心！" } },
    { SpkWrench, { L"马库斯：北口山体隧道钢闸炸开了！走，钻过隧道就是内陆伐木场！", L"Marcus: North tunnel blast gate's blown wide open! Move — inland logging camp's right through here!", L"Marcus: Portão do túnel norte explodido! Vamos — a serraria fica logo depois!", L"馬庫斯：北口山體隧道鋼閘炸開了！走，鑽過隧道就是內陸伐木場！" } },
    { SpkWrench, { L"马库斯：轰！加油站储油罐连环殉爆，半条街的铁脊哨兵全上天了！", L"Marcus: BOOM! Gas station fuel tanks cooked off — wiped half their street garrison!", L"Marcus: BUM! Os tanques do posto explodiram em cadeia — varreram a rua!", L"馬庫斯：轟！加油站儲油罐連環殉爆，半條街的鐵脊哨兵全上天了！" } },
    { SpkObjective, { L"肃清雨林伐木场伏击，获取 M870 战术霰弹枪（按 F）", L"Clear the Logging Camp & claim the M870 Shotgun (F)", L"Limpe a Serraria e pegue a Escopeta M870 (F)", L"肅清雨林伐木場伏擊，獲取 M870 戰術霰彈槍（按 F）" } },
    { SpkObjective, { L"击败深井巨尸·溺亡者", L"Defeat the Deep-Well Abomination · The Drowned", L"Derrote a Abominação do Poço · O Afogado", L"擊敗深井巨屍·溺亡者" } },
    { SpkObjective, { L"深井巨尸 · 溺亡者", L"HYDRO ABOMINATION · THE DROWNED", L"ABOMINAÇÃO HIDRELÉTRICA · O AFOGADO", L"深井巨屍 · 溺亡者" } },
    { SpkWrench, { L"马库斯：伐木场武器箱里有把 M870 泵动霰弹枪！按 3 切换，近距离轰那些扑脸的怪物一枪一个！", L"Marcus: M870 pump shotgun in the logging crate! Hit 3 — eight pellets up close shreds rushers!", L"Marcus: Escopeta M870 na caixa da serraria! Tecla 3 — destroça mutantes de perto!", L"馬庫斯：伐木場武器箱裡有把 M870 泵動霰彈槍！按 3 切換，近距離轟那些撲臉的怪物一槍一個！" } },
    { SpkEgret, { L"克莱尔：主水轮井的深水翻涌起来了……天哪，一头缠满船锚铁链的深井巨尸爬上来了！", L"Claire: The main turbine pit is boiling... God, a giant corpse wrapped in anchor chains is rising!", L"Claire: O poço principal está fervendo... Um colosso envolto em correntes de âncora emergiu!", L"克萊爾：主水輪井的深水翻湧起來了……天哪，一頭纏滿船錨鐵鏈的深井巨屍爬上來了！" } },
    { SpkAnvil, { L"疯狗：打碎它背脊上插着的三块发光涡轮碎片！看到它抡起船锚掀起浊浪就跳上干台规避！", L"Mad Dog: Shatter the three glowing turbine shards in its back! Watch its anchor sweep and tidal ring!", L"Mad Dog: Quebrem os três fragmentos brilhantes nas costas dele! Desviem da âncora e da onda!", L"瘋狗：打碎它背脊上插著的三塊發光渦輪碎片！看到它掄起船錨掀起濁浪就跳上乾台規避！" } },
    { SpkWrench, { L"马库斯：“溺亡者”沉底死透了！快去西南变电室拿完撤离记录撤回地面！", L"Marcus: The Drowned sank for good! Grab the SW substation archive before the floor shorts out!", L"Marcus: O Afogado afundou de vez! Peguem o arquivo SO antes que o piso energize!", L"馬庫斯：「溺亡者」沉底死透了！快去西南變電室拿完撤離記錄撤回地面！" } },
    { SpkObjective, { L"攻入西侧悬崖水电站机房，夺取 M249 轻机枪（按 F）", L"Storm the West Cliffside Dam & claim M249 SAW (F)", L"Tome a Represa Oeste e pegue a M249 SAW (F)", L"攻入西側懸崖水電站機房，奪取 M249 輕機槍（按 F）" } },
    { SpkObjective, { L"拉下水电站泄洪断路闸，瘫痪大桥电磁脉冲网（按 F）", L"Trip the Dam Spillway Breaker to cut bridge EM grid (F)", L"Desarme o Disjuntor da Represa para cortar a rede EM (F)", L"拉下水電站洩洪斷路閘，癱瘓大橋電磁脈衝網（按 F）" } },
    { SpkObjective, { L"攻入北岸双层指挥碉堡，检查叛军电台（按 F）", L"Breach the North Command Blockhouse & check radio (F)", L"Entre no Bunker de Comando Norte e ouça o rádio (F)", L"攻入北岸雙層指揮碉堡，檢查叛軍電台（按 F）" } },
    { SpkBeacon, { L"科尔：桥面电磁脉冲太强！先绕进西侧悬崖上的水电站大坝，从机房切断大桥供电！", L"Cole: Bridge EM grid's lethal! Flank into the West Cliffside Dam powerhouse and cut its feed!", L"Cole: A grade EM da ponte é letal! Flanqueiem pela Represa Oeste e cortem a força!", L"科爾：橋面電磁脈衝太強！先繞進西側懸崖上的水電站大壩，從機房切斷大橋供電！" } },
    { SpkWrench, { L"马库斯：大坝重武器箱！M249 班用轻机枪到手，按 4 切换，一百发弹链足够把桥面扫平！", L"Marcus: Heavy weapons crate! M249 SAW unlocked — hit 4, a 100-round belt will sweep that bridge!", L"Marcus: Caixa pesada! M249 SAW desbloqueada — tecla 4, cinta de 100 tiros pra varrer a ponte!", L"馬庫斯：大壩重武器箱！M249 班用輕機槍到手，按 4 切換，一百發彈鏈足夠把橋面掃平！" } },
    { SpkAnvil, { L"疯狗：泄洪闸断电完成，大桥电磁网瘫痪了！全小队沿双拱钢桥与侧挂猫道突击北岸要塞！", L"Mad Dog: Dam breaker tripped — bridge EM barrier is dead! Storm across the double-arch truss!", L"Mad Dog: Disjuntor desligado — barreira EM caiu! Avancem pela ponte de arco duplo!", L"瘋狗：洩洪閘斷電完成，大橋電磁網癱瘓了！全小隊沿雙拱鋼橋與側掛貓道突擊北岸要塞！" } },
    { SpkTape, { L"雷·万斯上尉电台：……去他妈的默瑟博士！他把我的铁脊弟兄全喂了培养槽，我们抢直升机自己撤！", L"Capt. Ray Vance Radio: ...Screw Dr. Mercer! He fed my Ironridge men to the vats — we're stealing a chopper!", L"Rádio Cap. Ray Vance: ...Dane-se o Dr. Mercer! Ele jogou meus homens nos tanques — vamos roubar um heli!", L"雷·萬斯上尉電台：……去他媽的默瑟博士！他把我的鐵脊弟兄全餵了培養槽，我們搶直升機自己撤！" } },
    { SpkObjective, { L"攻占深山峡谷西侧检疫楼，升级铝热磁吸炸弹（按 F）", L"Clear West Quarantine Complex & upgrade Thermite C4 (F)", L"Limpe o Complexo Oeste e melhore a Bomba Térmite (F)", L"攻佔深山峽谷西側檢疫樓，升級鋁熱磁吸炸彈（按 F）" } },
    { SpkObjective, { L"登上东侧车库 M1A3“先锋号”主战坦克（靠近按 F）", L"Board the M1A3 'Vanguard' Main Battle Tank (press F)", L"Embarque no Tanque M1A3 'Vanguard' (aperte F)", L"登上東側車庫 M1A3「先鋒號」主戰坦克（靠近按 F）" } },
    { SpkObjective, { L"驾驶 M1A3 坦克轰碎重装攻城巨兽·铁颚", L"Command M1A3 Tank: Destroy Siege Behemoth Ironjaw", L"No comando do M1A3: Destrua o Colosso Mandíbula de Ferro", L"駕駛 M1A3 坦克轟碎重裝攻城巨獸·鐵顎" } },
    { SpkObjective, { L"用坦克 120mm 主炮轰开 40 米山体超级防爆巨门", L"Fire 120mm Tank Cannon to breach the 40m Super Blast Door", L"Dispare o Canhão 120mm para abrir o Superportão de 40m", L"用坦克 120mm 主砲轟開 40 米山體超級防爆巨門" } },
    { SpkObjective, { L"天桥行车就绪：按 F 砸落重型货柜重创母巢卫", L"Overhead Crane ready: Press F on bridge to smash Brood", L"Guindaste pronto: Aperte F na ponte para esmagar o chefe", L"天橋行車就緒：按 F 砸落重型貨櫃重創母巢衛" } },
    { SpkRaven, { L"海耶斯上校：前方就是深山基地的四十米防爆巨门！常规炸药炸不开，先夺取峡谷两侧设施！", L"Col. Hayes: That's the 40m mountain blast gate! Standard C4 won't dent it — take the canyon wings!", L"Cel. Hayes: Aquele é o superportão de 40m! C4 comum não abre — tomem as alas do cânion!", L"海耶斯上校：前方就是深山基地的四十米防爆巨門！常規炸藥炸不開，先奪取峽谷兩側設施！" } },
    { SpkWrench, { L"马库斯：检疫军火库里找到了军用铝热剂芯！你的磁吸炸弹全部升级为高温铝热熔池炸弹了！", L"Marcus: Found military thermite cores! Your G mag-charges now detonate with molten thermite pools!", L"Marcus: Achei núcleos de térmite militar! Suas bombas G agora deixam poças de metal fundido!", L"馬庫斯：檢疫軍火庫裡找到了軍用鋁熱劑芯！你的磁吸炸彈全部升級為高溫鋁熱熔池炸彈了！" } },
    { SpkAnvil, { L"疯狗：M1A3“先锋号”动力全开！主炮装填高爆穿甲弹——准备正面迎击攻城巨兽！", L"Mad Dog: M1A3 Vanguard turbine online! 120mm HEAT-MP loaded — bring on that Siege Behemoth!", L"Mad Dog: Turbina do M1A3 Vanguard ativa! Canhão 120mm carregado — que venha o Colosso!", L"瘋狗：M1A3「先鋒號」動力全開！主砲裝填高爆穿甲彈——準備正面迎擊攻城巨獸！" } },
    { SpkBeacon, { L"科尔：“铁颚”背上长着装甲孢子炮台！用 120 毫米主炮轰击它的红光裂口，空格机枪压制冲锋！", L"Cole: Ironjaw's firing spine-mortars! Hammer its glowing armor seams with 120mm, Space for .50 cal!", L"Cole: Mandíbula dispara morteiros dorsais! Usem o 120mm nas fendas brilhantes e Espaço na .50!", L"科爾：「鐵顎」背上長著裝甲孢子砲台！用 120 毫米主砲轟擊它的紅光裂口，空格機槍壓制衝鋒！" } },
    { SpkEgret, { L"克莱尔：攻城巨兽“铁颚”被主炮彻底撕碎了！现在瞄准正北方的山体超级巨门液压锁开炮！", L"Claire: Ironjaw is obliterated! Aim the 120mm main gun at the Super Blast Door's center lock!", L"Claire: Mandíbula de Ferro destruído! Mirem o canhão 120mm na trava central do Superportão!", L"克萊爾：攻城巨獸「鐵顎」被主砲徹底撕碎了！現在瞄準正北方的山體超級巨門液壓鎖開砲！" } },
    { SpkWrench, { L"马库斯：轰得好！四十米山体超级防爆巨门破开了！下坦克（按 F），杀进山体生物巨厅！", L"Marcus: Direct hit! The 40-meter Super Blast Door is breached! Dismount and storm the megahall!", L"Marcus: Na mosca! O Superportão de 40m abriu! Desembarquem e invadam o megassalão!", L"馬庫斯：轟得好！四十米山體超級防爆巨門破開了！下坦克（按 F），殺進山體生物巨廳！" } },
    { SpkWrench, { L"马库斯：二十吨重型冷链集装箱脱钩砸中了！母巢卫护甲粉碎，趁它瘫痪全力输出！", L"Marcus: Twenty-ton container dropped right on its spine! Brood's crushed and stunned — light it up!", L"Marcus: Contêiner de vinte toneladas bem no lombo! Está esmagada e tonta — fogo total!", L"馬庫斯：二十噸重型冷鏈集裝箱脫鉤砸中了！母巢衛護甲粉碎，趁它癱瘓全力輸出！" } },
    { SpkObjective, { L"前往隔离走廊军械柜，获取螺旋电磁轨道步枪（按 F）", L"Open the Detention Armory crate for Helix EM-Rail (F)", L"Abra o arsenal da ala para pegar o Rifle EM Hélice (F)", L"前往隔離走廊軍械櫃，獲取螺旋電磁軌道步槍（按 F）" } },
    { SpkBeacon, { L"科尔：螺旋原型电磁轨道步枪！按 5 切换，高能磁轨弹能直接击穿一切防暴盾牌与重甲正面！", L"Cole: Helix prototype EM-Rail Rifle! Hit 5 — hyper-velocity slugs punch straight through riot shields!", L"Cole: Protótipo de Rifle EM Hélice! Tecla 5 — projéteis magnéticos atravessam escudos e blindagens!", L"科爾：螺旋原型電磁軌道步槍！按 5 切換，高能磁軌彈能直接擊穿一切防暴盾牌與重甲正面！" } },
    { SpkEgret, { L"克莱尔：地热岩洞彻底漆黑一片，只有红色警示频闪灯！盯紧敌人的枪口火光和护目镜！", L"Claire: Pitch-black blackout in the geothermal cavern — only red strobes! Shoot their visors & flashes!", L"Claire: Escuridão total na caverna — só luzes vermelhas! Mirem nos visores e clarões!", L"克萊爾：地熱岩洞徹底漆黑一片，只有紅色警示頻閃燈！盯緊敵人的槍口火光和護目鏡！" } },
    { SpkWrench, { L"马库斯：地热主断路器合闸！岩洞照明全亮，把剩下的螺旋灭口队清理干净！", L"Marcus: Geothermal main breaker's thrown! Floodlights online — mop up the remaining Helix squad!", L"Marcus: Disjuntor geotérmico ligado! Luzes acesas — eliminem o resto da Guarda Hélice!", L"馬庫斯：地熱主斷路器合閘！岩洞照明全亮，把剩下的螺旋滅口隊清理乾淨！" } },
    { SpkAnvil, { L"疯狗：核心大厅里螺旋卫队正和冲出牢笼的变异体混战！趁乱突进去收割全场！", L"Mad Dog: Helix guards and escaped mutants are tearing each other apart in the Core Hall! Push in!", L"Mad Dog: Guardas Hélice e mutantes estão se matando no Salão Central! Avancem!", L"瘋狗：核心大廳裡螺旋衛隊正和衝出牢籠的變異體混戰！趁亂突進去收割全場！" } },
    { SpkObjective, { L"勘查山道坠毁的铁脊叛军直升机黑匣子（按 F）", L"Inspect the crashed Ironridge mutineer chopper (F)", L"Examine a caixa-preta do helicóptero caído (F)", L"勘查山道墜毀的鐵脊叛軍直升機黑匣子（按 F）" } },
    { SpkObjective, { L"攻占双层全景指挥圆厅，击败典狱长凯恩并解锁圣殿", L"Clear the 2F Command Rotunda & defeat Warden Kane", L"Tome a Rotunda de Comando 2F e derrote o Diretor Kane", L"攻佔雙層全景指揮圓廳，擊敗典獄長凱恩並解鎖聖殿" } },
    { SpkObjective, { L"反应堆 60 秒自毁倒计时！全速逃回地面悬崖平台！", L"60s Reactor Meltdown! Escape up the ramp to the surface!", L"60s para o Colapso do Reator! Fuja para a superfície!", L"反應堆 60 秒自毀倒計時！全速逃回地面懸崖平台！" } },
    { SpkTape, { L"黑匣子录音：……万斯上尉呼叫全队，螺旋防空导弹击中了我们的尾桨！默瑟要拿整座岛殉葬——", L"Black-Box Audio: ...Capt. Vance here — Helix AA missile clipped our tail rotor! Mercer's burning us all—", L"Caixa-Preta: ...Cap. Vance falando — míssil da Hélice atingiu nosso rotor! Mercer quer matar todos—", L"黑匣子錄音：……萬斯上尉呼叫全隊，螺旋防空導彈擊中了我們的尾槳！默瑟要拿整座島殉葬——" } },
    { SpkVulcan, { L"螺旋典狱长·凯恩：万斯那帮蠢货想逃，已经被我打下来了。至于你们——谁也别想踏进零号圣殿！", L"Warden Kane: Vance's traitors tried to run and burned. As for you — nobody enters Zero Sanctuary!", L"Diretor Kane: Os traidores de Vance queimaram. Quanto a vocês — ninguém entra no Santuário Zero!", L"螺旋典獄長·凱恩：萬斯那幫蠢貨想逃，已經被我打下來了。至於你們——誰也別想踏進零號聖殿！" } },
    { SpkBeacon, { L"科尔：典狱长凯恩倒下了！圆厅双联安全锁已解除，通往地下零号反应堆的环形坡道打开了！", L"Cole: Warden Kane's down! Dual security locks released — the spiral ramp to Zero Reactor is open!", L"Cole: Diretor Kane eliminado! Travas liberadas — a rampa para o Reator Zero está aberta!", L"科爾：典獄長凱恩倒下了！圓廳雙聯安全鎖已解除，通往地下零號反應堆的環形坡道打開了！" } },
    { SpkWrench, { L"马库斯：防卫炮塔改写敌我识别成功！看看头顶，自动机炮正在集火轰击默瑟！", L"Marcus: Defense turret IFF overridden! Look up — ceiling autocannons are lighting Mercer up!", L"Marcus: Torretas reprogramadas! Olhem pra cima — os canhões automáticos estão atirando em Mercer!", L"馬庫斯：防衛砲塔改寫敵我識別成功！看看頭頂，自動機砲正在集火轟擊默瑟！" } },
    { SpkAnvil, { L"疯狗：反应堆核心过载，六十秒内整座地下穹顶就要炸塌！别恋战，顺着坡道冲回悬崖停机坪！", L"Mad Dog: Reactor core's going critical in 60 seconds! Don't look back — sprint up to the cliff pad!", L"Mad Dog: Núcleo em colapso em 60 segundos! Sem olhar pra trás — subam correndo pro heliponto!", L"瘋狗：反應堆核心過載，六十秒內整座地下穹頂就要炸塌！別戀戰，順著坡道衝回懸崖停機坪！" } },
    { SpkObjective, { L"清剿黑松工业锯木厂双层车间与输送栈桥铁脊清扫队", L"Clear Ironridge Sweepers in Blackpine Industrial Sawmill", L"Limpe a Serraria Industrial Blackpine da Ironridge", L"清剿黑松工業鋸木廠雙層車間與輸送棧橋鐵脊清掃隊" } },
    { SpkObjective, { L"调查机修工奥蒂斯·格林遗留录音（按 F）", L"Inspect mechanic Otis Green's distress tape (press F)", L"Examine a gravação do mecânico Otis Green (tecla F)", L"調查機修工奧蒂斯·格林遺留錄音（按 F）" } },
    { SpkObjective, { L"启动锯木厂柴油发电机，开启东谷货运大门（按 F）", L"Start Sawmill generator to open East Haul Gate (F)", L"Ligue o gerador da serraria para abrir o portão leste (F)", L"啟動鋸木廠柴油發電機，開啟東谷貨運大門（按 F）" } },
    { SpkObjective, { L"沿东谷货运道突入第十四野战检疫营", L"Push down the east haul road to Quarantine Camp 14", L"Avance pela estrada leste até o Campo de Quarentena 14", L"沿東谷貨運道突入第十四野戰檢疫營" } },
    { SpkObjective, { L"潜入二层病毒分诊楼，夺取汉娜医师解剖台账（按 F）", L"Recover Dr. Hannah Cole's autopsy ledger in 2F Lab (F)", L"Recupere o registro da Dra. Hannah no laboratório 2F (F)", L"潛入二層病毒分診樓，奪取漢娜醫師解剖台帳（按 F）" } },
    { SpkObjective, { L"摧毁检疫营 2 座生物信号干扰塔（射击 / C4 / 按 F）", L"Destroy 2 Bio-Signal Jammer Relays (Shoot / C4 / F)", L"Destrua 2 Torres de Interferência (Atire / C4 / F)", L"摧毀檢疫營 2 座生物信號干擾塔（射擊 / C4 / 按 F）" } },
    { SpkObjective, { L"在检疫营隔离笼暴动三方混战中杀出重围", L"Survive the Camp 14 containment breach three-way clash", L"Sobreviva ao caos do rompimento no Campo 14", L"在檢疫營隔離籠暴動三方混戰中殺出重圍" } },
    { SpkObjective, { L"强攻东岸黑水排污船坞与三联泄洪闸楼", L"Storm the East Blackwater Barge Dock & Sluice House", L"Invada o Cais Leste de Rejeitos e a Casa das Comportas", L"強攻東岸黑水排污船塢與三聯洩洪閘樓" } },
    { SpkObjective, { L"击败“焦土”罗斯少校及其防化重盾卫队", L"Defeat Major Caleb 'Scorch' Ross & Hazmat Phalanx", L"Derrote o Major Caleb 'Scorch' Ross e sua guarda", L"擊敗「焦土」羅斯少校及其防化重盾衛隊" } },
    { SpkObjective, { L"登上二层闸控台，拉下东岸三联应急泄洪闸（按 F）", L"Climb to 2F Sluice Control & drain Blackwater flood (F)", L"Suba ao controle 2F e abra as comportas de drenagem (F)", L"登上二層閘控台，拉下東岸三聯應急洩洪閘（按 F）" } },
    { SpkObjective, { L"清剿沉没车队沼泽中的 3 座剧毒孢子母巢（射击 / C4）", L"Destroy 3 Toxic Spore Brood Nests in Sunken Swamp", L"Destrua 3 Ninhos de Esporos Tóxicos no Pântano", L"清剿沉沒車隊沼澤中的 3 座劇毒孢子母巢（射擊 / C4）" } },
    { SpkObjective, { L"肃清地下水电站东侧高压开关站前厅", L"Clear the Underground Hydro-Power East Switchyard", L"Limpe o Pátio Elétrico Leste da Usina Subterrânea", L"肅清地下水電站東側高壓開關站前廳" } },
    { SpkObjective, { L"铁脊防化清扫营长 · “焦土”凯勒布·罗斯少校", L"IRONRIDGE HAZMAT COMMANDER · MAJ. CALEB 'SCORCH' ROSS", L"COMANDANTE QUÍMICO · MAJ. CALEB 'SCORCH' ROSS", L"鐵脊防化清掃營長 · 「焦土」凱勒布·羅斯少校" } },
    { SpkAnvil, { L"疯狗：主谷道被黑水毒洪淹没了！先杀进黑松工业锯木厂，拿重家伙打开通往东谷的大门！", L"Mad Dog: Valley road's flooded with black bio-sludge! Hit Blackpine Sawmill and open the east road!", L"Mad Dog: A estrada alagou com rejeito tóxico! Invadam a Serraria Blackpine e abram o portão leste!", L"瘋狗：主谷道被黑水毒洪淹沒了！先殺進黑松工業鋸木廠，拿重傢伙打開通往東谷的大門！" } },
    { SpkTape, { L"奥蒂斯录音：……铁脊的罗斯少校关死了东岸泄洪闸，把四万加仑黑水原液倒进山谷，要把我们全淹死在雾里！", L"Otis's Tape: ...Major Ross sealed the east sluice and dumped 40,000 gallons of Blackwater to drown us all!", L"Fita de Otis: ...O Major Ross fechou a comporta leste e despejou rejeito negro para afogar todo o vale!", L"奧蒂斯錄音：……鐵脊的羅斯少校關死了東岸洩洪閘，把四萬加侖黑水原液倒進山谷，要把我們全淹死在霧裡！" } },
    { SpkWrench, { L"马库斯：柴油发电机轰鸣启动！东侧货运铁门升起来了，全队杀向东谷第十四检疫营！", L"Marcus: Diesel genny's roaring! East haul gate's open — move out for Quarantine Camp 14!", L"Marcus: Gerador ligado! Portão leste aberto — avancem para o Campo de Quarentena 14!", L"馬庫斯：柴油發電機轟鳴啟動！東側貨運鐵門升起來了，全隊殺向東谷第十四檢疫營！" } },
    { SpkEgret, { L"克莱尔：天哪……看焚化坑里的火光，第十四检疫营根本不是野战医院，这是默瑟的灭口屠宰场！", L"Claire: God... look at that mass incinerator pit. Camp 14 wasn't a hospital — it was a slaughterhouse!", L"Claire: Meu Deus... olhem o fosso incinerador. O Campo 14 não era hospital — era um matadouro!", L"克萊爾：天哪……看焚化坑裡的火光，第十四檢疫營根本不是野戰醫院，這是默瑟的滅口屠宰場！" } },
    { SpkTape, { L"汉娜医师台账：受试者三百人，无一获准离开。东岸三联排污闸门钥匙由焦土营罗斯少校随身保管。", L"Dr. Hannah's Ledger: Three hundred patients, zero releases. Maj. Ross holds the east sluice override key.", L"Diário da Dra. Hannah: Trezentos internos, nenhuma alta. O Maj. Ross guarda a chave das comportas leste.", L"漢娜醫師台帳：受試者三百人，無一獲准離開。東岸三聯排污閘門鑰匙由焦土營羅斯少校隨身保管。" } },
    { SpkRaven, { L"海耶斯上校：两座干扰塔摧毁，卫星链路恢复！小心——断电把检疫病房的隔离铁笼全部弹开了！", L"Col. Hayes: Both jammers down, sat-link restored! Watch out — the power drop popped every containment cage!", L"Cel. Hayes: Interferência destruída! Cuidado — a queda de energia abriu todas as celas de contenção!", L"海耶斯上校：兩座干擾塔摧毀，衛星鏈路恢復！小心——斷電把檢疫病房的隔離鐵籠全部彈開了！" } },
    { SpkBeacon, { L"科尔：狂奔者和酸液怪正和铁脊佣兵撕咬在一起！趁乱收割，杀出检疫营！", L"Cole: Runners and spitters are tearing right into Ironridge! Exploit the crossfire and break out!", L"Cole: Corredores e cuspidores atacando a Ironridge! Aproveitem o fogo cruzado e rompam!", L"科爾：狂奔者和酸液怪正和鐵脊傭兵撕咬在一起！趁亂收割，殺出檢疫營！" } },
    { SpkRoss, { L"罗斯少校：敢闯东岸泄洪船坞？疯狗，今天连同这三百个死鬼，我把你们一块儿烧成灰冲进河谷！", L"Maj. Ross: Trespassing at my sluice dock? Mad Dog, I'll burn you to ash and flush you with the rest!", L"Maj. Ross: Invadindo meu cais? Mad Dog, vou queimar vocês e jogar tudo no fundo do vale!", L"羅斯少校：敢闖東岸洩洪船塢？瘋狗，今天連同這三百個死鬼，我把你們一塊兒燒成灰衝進河谷！" } },
    { SpkWrench, { L"马库斯：“焦土”罗斯少校完蛋了！拿到液压总闸钥匙，冲上二层闸控台开闸放水！", L"Marcus: Major 'Scorch' Ross is toast! Grabbed his hydraulic key — hit the 2F sluice lever!", L"Marcus: Major Ross eliminado! Chave hidráulica na mão — subam para abrir as comportas!", L"馬庫斯：「焦土」羅斯少校完蛋了！拿到液壓總閘鑰匙，衝上二層閘控台開閘放水！" } },
    { SpkAnvil, { L"疯狗：三联泄洪闸全开！中央山谷的黑水正在急速消退，沉没军用公路露出来了——直插河湾前哨！", L"Mad Dog: Triple sluice gates open! Blackwater's draining fast — sunken highway's clear to the FOB!", L"Mad Dog: Comportas abertas! A água tóxica está baixando — avancem pela estrada até o posto central!", L"瘋狗：三聯洩洪閘全開！中央山谷的黑水正在急速消退，沉沒軍用公路露出來了——直插河灣前哨！" } },
    { SpkEgret, { L"克莱尔：沼泽里的三座发光孢子母巢堵死了地下水电站气密井，必须全部轰碎！", L"Claire: Three glowing spore brood nests choked the hydro-shaft intake! Blast every last one!", L"Claire: Três ninhos de esporos bloquearam a entrada da usina subterrânea! Destruam todos!", L"克萊爾：沼澤裡的三座發光孢子母巢堵死了地下水電站氣密井，必須全部轟碎！" } },
    { SpkBeacon, { L"科尔：三座毒孢母巢全灭，迷雾变稀了！西端钢筋货运竖井已经解锁！", L"Cole: All three spore nests wiped — fog's thinning! West concrete freight shaft is clear!", L"Cole: Os três ninhos destruídos — a névoa está dissipando! Poço de carga oeste liberado!", L"科爾：三座毒孢母巢全滅，迷霧變稀了！西端鋼筋貨運豎井已經解鎖！" } },
    { SpkWrench, { L"马库斯：头顶高压电容线圈炸裂放电了！整片深水区全带电，溺亡者被电得动弹不得，快打胸口转子！", L"Marcus: Overhead HV capacitor coil blew! The flooded pit's electrified — The Drowned is stunned, fire!", L"Marcus: Bobina de alta tensão explodiu! O poço eletrificou e paralisou o Afogado — fogo no rotor!", L"馬庫斯：頭頂高壓電容線圈炸裂放電了！整片深水區全帶電，溺亡者被電得動彈不得，快打胸口轉子！" } },
    { SpkObjective, { L"强攻南岸交通壕与双层机枪暗堡防线", L"Storm the South Rim Trenches & Twin MG Bunkers", L"Tome as Trincheiras Sul e as Casamatas Duplas", L"強攻南岸交通壕與雙層機槍暗堡防線" } },
    { SpkObjective, { L"接入南桥头应急通信台，回应万斯上尉求救信号（按 F）", L"Answer Capt. Ray Vance's live SOS at South Bunker (F)", L"Responda ao SOS ao vivo do Cap. Ray Vance (tecla F)", L"接入南橋頭應急通信台，回應萬斯上尉求救信號（按 F）" } },
    { SpkObjective, { L"攻上 165m 西崖重力大坝坝顶公路与进水塔防线", L"Capture the 165m West Gravity Dam Crest & Intake Towers", L"Tome o Topo da Represa Oeste de 165m e as Torres", L"攻上 165m 西崖重力大壩壩頂公路與進水塔防線" } },
    { SpkObjective, { L"深入大坝混凝土坝心检修廊道，清除螺旋爆破工兵", L"Clear Helix Saboteurs inside the Dam Interior Gallery", L"Limpe os Sabotadores dentro da Galeria Interna da Represa", L"深入大壩混凝土壩心檢修廊道，清除螺旋爆破工兵" } },
    { SpkObjective, { L"摧毁西崖变电院 2 座高压变压器核心（射击 / C4）", L"Destroy 2 High-Voltage Transformer Cores at West Dam", L"Destrua 2 Núcleos de Transformadores na Represa Oeste", L"摧毀西崖變電院 2 座高壓變壓器核心（射擊 / C4）" } },
    { SpkObjective, { L"绕行南岸峭壁，突入 160m 东崖重炮要塞与弹药坑道", L"Flank east into the 160m Cliffside Howitzer Fortress", L"Flanqueie a leste até a Fortaleza de Obuses de 160m", L"繞行南岸峭壁，突入 160m 東崖重砲要塞與彈藥坑道" } },
    { SpkObjective, { L"炸毁东崖 2 门 155mm 重型榴弹炮（C4 / 射击 / 按 F）", L"Sabotage 2 East Cliff 155mm Howitzers (C4 / Shoot / F)", L"Sabote os 2 Obuses 155mm no Penhasco Leste (C4 / F)", L"炸毀東崖 2 門 155mm 重型榴彈砲（C4 / 射擊 / 按 F）" } },
    { SpkObjective, { L"攻占三层火控塔与索道站，击败督战官格雷夫斯中校", L"Storm 3F Fire-Control Tower & defeat Lt. Col. Graves", L"Tome a Torre 3F e derrote o Ten-Cel. Nolan Graves", L"攻佔三層火控塔與索道站，擊敗督戰官格雷夫斯中校" } },
    { SpkObjective, { L"从火控终端夺取大桥桥墩炸药解除码（按 F）", L"Extract Bridge Pier Disarm Codes at Fire-Control (F)", L"Extraia os Códigos de Desarme dos Pilares da Ponte (F)", L"從火控終端奪取大橋橋墩炸藥解除碼（按 F）" } },
    { SpkObjective, { L"端起 M249 强攻双拱钢桥上层盾墙至桥心", L"Push through the Twin-Arch Bridge Shield Phalanx to midspan", L"Rompa a Falange de Escudos até o meio da Ponte", L"端起 M249 強攻雙拱鋼橋上層盾牆至橋心" } },
    { SpkObjective, { L"下至 3.2m 桥底悬空钢梁猫道，拆除 2 组桥墩炸药（按 F / 射击）", L"Descend to Under-Bridge Catwalk & disarm 2 Pier C4s", L"Desça à Passarela sob a Ponte e desarme 2 C4s", L"下至 3.2m 橋底懸空鋼梁貓道，拆除 2 組橋墩炸藥（按 F / 射擊）" } },
    { SpkObjective, { L"沿北端悬挑钢梯奇袭登上北岸桥头阵地", L"Ascend the North Catwalk Stairs onto the North Bank", L"Suba a escada norte da passarela até a Margem Norte", L"沿北端懸挑鋼梯奇襲登上北岸橋頭陣地" } },
    { SpkObjective, { L"攻破北岸三层棱堡反坦克外院防线", L"Breach the North Citadel Tier-1 Anti-Tank Courtyard", L"Rompa o Pátio Externo da Cidadela Norte", L"攻破北岸三層稜堡反坦克外院防線" } },
    { SpkObjective, { L"仰攻夺取北岸棱堡二层火炮胸墙高台", L"Capture the Tier-2 Elevated Casemate Ramparts", L"Tome as Muralhas Elevadas do 2º Nível da Cidadela", L"仰攻奪取北岸稜堡二層火砲胸牆高台" } },
    { SpkObjective, { L"在要塞二层军械库补充弹药与炸药（按 F）", L"Restock ammo and charges at the Citadel 2F Armory (F)", L"Pegue munição e cargas no arsenal do 2º andar (F)", L"在要塞二層軍械庫補充彈藥與炸藥（按 F）" } },
    { SpkObjective, { L"拉下北岸要塞闸机，开启深山峡谷装甲巨门通道（按 F）", L"Open the North Canyon Gate toward Deep-Mountain Base (F)", L"Abra o Portão Norte rumo à Base na Montanha (tecla F)", L"拉下北岸要塞閘機，開啟深山峽谷裝甲巨門通道（按 F）" } },
    { SpkObjective, { L"螺旋内务督战官 · 诺兰·格雷夫斯中校", L"HELIX PURGE INQUISITOR · LT. COL. NOLAN GRAVES", L"INQUISIDOR DA HÉLICE · TEN-CEL. NOLAN GRAVES", L"螺旋內務督戰官 · 諾蘭·格雷夫斯中校" } },
    { SpkBeacon, { L"科尔：东崖峭壁上的 155 毫米重炮正在轰击南桥头，桥面钢梁还通着高压电——先拿南岸堑壕！", L"Cole: East cliff 155mm howitzers are shelling the south rim and the deck's electrified — take the trenches!", L"Cole: Obuses de 155mm no penhasco leste bombardeiam a ponte eletrificada — tomem as trincheiras!", L"科爾：東崖峭壁上的 155 毫米重砲正在轟擊南橋頭，橋面鋼梁還通著高壓電——先拿南岸塹壕！" } },
    { SpkVance, { L"雷·万斯上尉：任何过桥的小队听着！我率第 3 连哗变了！先去西崖重力大坝断电，再去东崖拔炮，我还在北岸死守！", L"Capt. Ray Vance: Any squad south of the gorge! My 3rd Company mutinied! Cut west dam power, knock out east guns — I'm holding north!", L"Cap. Ray Vance: Esquadrão no sul! Minha companhia se rebelou! Cortem a represa oeste e destruam os obuses leste — estou resistindo!", L"雷·萬斯上尉：任何過橋的小隊聽著！我率第 3 連嘩變了！先去西崖重力大壩斷電，再去東崖拔砲，我還在北岸死守！" } },
    { SpkAnvil, { L"疯狗：听见了吗，万斯上尉还活着！全队先攻占 165 米西崖重力大坝，把桥面的十万伏高压电彻底切掉！", L"Mad Dog: You heard him — Capt. Vance is still alive! Storm the 165m West Gravity Dam and kill the bridge grid!", L"Mad Dog: Ouviram — o Cap. Vance está vivo! Invadam a Represa Oeste de 165m e desliguem a rede da ponte!", L"瘋狗：聽見了嗎，萬斯上尉還活著！全隊先攻佔 165 米西崖重力大壩，把橋面的十萬伏高壓電徹底切掉！" } },
    { SpkWrench, { L"马库斯：大坝坝心检修廊道肃清！螺旋工兵在变电院藏了两座备用变压器，冲出去全给轰烂！", L"Marcus: Dam interior gallery clear! Helix wired two backup transformers in the switchyard — blow 'em both!", L"Marcus: Galeria interna limpa! A Hélice ligou dois transformadores extras no pátio — destruam ambos!", L"馬庫斯：大壩壩心檢修廊道肅清！螺旋工兵在變電院藏了兩座備用變壓器，衝出去全給轟爛！" } },
    { SpkEgret, { L"克莱尔：两座高压变压器核心全部烧毁！现在去大坝总控台拉下溢洪断电总闸！", L"Claire: Both high-voltage transformer cores fried! Now throw the master spillway breaker!", L"Claire: Os dois transformadores foram destruídos! Agora puxem o disjuntor principal do vertedouro!", L"克萊爾：兩座高壓變壓器核心全部燒毀！現在去大壩總控台拉下溢洪斷電總閘！" } },
    { SpkVance, { L"雷·万斯上尉：大桥电流断了！但东崖格雷夫斯中校的两门 155 重炮还在轰我北岸外墙，快去拔掉炮台！", L"Capt. Ray Vance: Bridge grid's down! But Lt. Col. Graves's twin 155mm guns on the east cliff are shredding my walls — take 'em out!", L"Cap. Ray Vance: A rede da ponte caiu! Mas os obuses 155mm de Graves no penhasco leste estão destruindo meus muros!", L"雷·萬斯上尉：大橋電流斷了！但東崖格雷夫斯中校的兩門 155 重砲還在轟我北岸外牆，快去拔掉砲台！" } },
    { SpkWrench, { L"马库斯：弹药殉爆！东崖两门 155 毫米巨炮彻底哑火了！火控塔顶的督战官格雷夫斯跑不了了！", L"Marcus: Ammo cook-off! Both East Cliff 155mm howitzers are scrap! Now finish Lt. Col. Graves in the tower!", L"Marcus: Munição detonada! Os dois obuses 155mm viraram sucata! Agora peguem Graves na torre!", L"馬庫斯：彈藥殉爆！東崖兩門 155 毫米巨砲徹底啞火了！火控塔頂的督戰官格雷夫斯跑不了了！" } },
    { SpkGraves, { L"格雷夫斯中校：叛徒万斯和你们这帮外人一样，全都要喂峡谷鲨鱼！督战队狙击组，给我锁死索道站！", L"Lt. Col. Graves: Traitor Vance and you outsiders are all shark bait! Helix snipers, lock down the cable terminal!", L"Ten-Cel. Graves: O traidor Vance e vocês vão virar comida de tubarão! Snipers da Hélice, travem a estação!", L"格雷夫斯中校：叛徒萬斯和你們這幫外人一樣，全都要餵峽谷鯊魚！督戰隊狙擊組，給我鎖死索道站！" } },
    { SpkBeacon, { L"科尔：督战官格雷夫斯确认击毙！快在三楼火控台下载大桥主桥墩炸药的解除密码！", L"Cole: Lt. Col. Graves eliminated! Grab the bridge pier demolition disarm codes from his console!", L"Cole: Ten-Cel. Graves abatido! Baixem os códigos de desarme dos pilares da ponte no painel!", L"科爾：督戰官格雷夫斯確認擊斃！快在三樓火控台下載大橋主橋墩炸藥的解除密碼！" } },
    { SpkAnvil, { L"疯狗：断电了，重炮哑火了，现在轮到我们横推双拱钢桥！马库斯架好 M249 火力开道！", L"Mad Dog: Power's dead, guns are scrap — time to storm the Twin-Arch Bridge! Marcus, open up with that SAW!", L"Mad Dog: Sem energia e sem artilharia — hora de invadir a Ponte de Arco Duplo! Fogo total com a M249!", L"瘋狗：斷電了，重砲啞火了，現在輪到我們橫推雙拱鋼橋！馬庫斯架好 M249 火力開道！" } },
    { SpkVance, { L"雷·万斯上尉：疯狗小心！格雷夫斯死前远程激活了桥底两座主桥墩的 C4！快从东侧钢梯下到桥底猫道拆弹！", L"Capt. Ray Vance: Mad Dog, look out! Graves tripped the under-bridge pier C4! Drop down the east ladder to the lower catwalk!", L"Cap. Ray Vance: Mad Dog, cuidado! Graves ativou as C4 sob a ponte! Desçam à passarela inferior e desarmem!", L"雷·萬斯上尉：瘋狗小心！格雷夫斯死前遠程激活了橋底兩座主橋墩的 C4！快從東側鋼梯下到橋底貓道拆彈！" } },
    { SpkEgret, { L"克莱尔：两枚桥墩结构炸药全部拆除，大桥保住了！顺着北端悬挑钢梯直接突袭北岸要塞！", L"Claire: Both pier demolition charges disarmed — bridge is saved! Climb the north catwalk stairs and hit their flank!", L"Claire: As duas cargas dos pilares foram desarmadas! Subam a escada norte e flanqueiem a cidadela!", L"克萊爾：兩枚橋墩結構炸藥全部拆除，大橋保住了！順著北端懸挑鋼梯直接突襲北岸要塞！" } },
    { SpkBeacon, { L"科尔：外院满是系着白袖标的铁脊起义军遗体……他们为掩护平民战至了最后一人。杀上二层胸墙！", L"Cole: White-armband Ironridge mutineers fell holding this yard... fought to the last man. Push up to Tier 2!", L"Cole: Os rebeldes da Ironridge caíram segurando o pátio... lutaram até o fim. Subam ao 2º nível!", L"科爾：外院滿是繫著白袖標的鐵脊起義軍遺體……他們為掩護平民戰至了最後一人。殺上二層胸牆！" } },
    { SpkWrench, { L"马库斯：弹药和炸药补齐了。进西侧指挥掩体，救万斯上尉！", L"Marcus: Ammo and charges topped off. Into the west command bunker. Let's get Vance!", L"Marcus: Munição e cargas prontas. Vamos ao bunker oeste buscar Vance!", L"馬庫斯：彈藥和炸藥補齊了。進西側指揮掩體，救萬斯上尉！" } },
    { SpkVance, { L"雷·万斯上尉（重伤）：疯狗……你真杀过来了……拿着第四章东机库 M1A3“先锋号”坦克启动密钥……沃尔坎破门了，打爆院里的液氮罐冻住他……", L"Capt. Ray Vance (dying): Mad Dog... you made it... take the M1A3 Vanguard Tank transponder for Ch.4's east hangar... shoot the cryo tanks to freeze Vulcan...", L"Cap. Ray Vance (ferido): Mad Dog... você chegou... leve a chave do tanque M1A3 do hangar leste... atire nos tanques criogênicos para congelar Vulcan...", L"雷·萬斯上尉（重傷）：瘋狗……你真殺過來了……拿著第四章東機庫 M1A3「先鋒號」坦克啟動密鑰……沃爾坎破門了，打爆院裡的液氮罐凍住他……" } },
    { SpkEgret, { L"克莱尔：高压液氮冷却罐炸裂！超低温白雾直接把沃尔坎冻僵了，背部散热核心彻底暴露，全力集火！", L"Claire: Liquid-nitrogen tank ruptured! Cryo blast froze Vulcan solid — his dorsal core is wide open, light him up!", L"Claire: Tanque de nitrogênio líquido explodiu! Vulcan congelou — núcleo dorsal exposto, fogo total!", L"克萊爾：高壓液氮冷卻罐炸裂！超低溫白霧直接把沃爾坎凍僵了，背部散熱核心徹底暴露，全力集火！" } },
    { SpkAnvil, { L"疯狗：安息吧，万斯上尉。北岸峡谷巨门开了——拿你的坦克密钥，去深山基地替你讨回公道！", L"Mad Dog: Rest easy, Capt. Vance. North canyon gate's open — we're taking your tank key into the mountain to settle the score!", L"Mad Dog: Descanse em paz, Cap. Vance. Portão norte aberto — vamos cobrar essa dívida na montanha com seu tanque!", L"瘋狗：安息吧，萬斯上尉。北岸峽谷巨門開了——拿你的坦克密鑰，去深山基地替你討回公道！" } },
};
static_assert(sizeof(IslandLines) / sizeof(IslandLines[0]) == IslandLineCount, "island lines");

const wchar_t* IslandLineText(int id, int language) { return IslandLines[id].Text[language]; }
const int LineRow = 30, LineColumns = 2;
static_assert(IslandLineCount <= (8192 / LineRow) * LineColumns && IslandLineCount <= 640, "line atlas rows");

struct IslandSay { int32_t Queue[12]; int32_t Count; int32_t Current; float Timer; float BarkGap; uint8_t Said[640]; float IdleTimer; int32_t MateEnemy[BenchmarkSquadSize]; float HurtGap; int32_t LastIntro; };
IslandSay IslandTalk = {};

float LineSeconds(int id) { return 1.8f + lstrlenW(IslandLines[id].Text[0]) * 0.11f; }

void Say(int id, bool once = true)
{
    if (once && IslandTalk.Said[id]) return;
    if (IslandTalk.Count >= 12) return;
    IslandTalk.Said[id] = 1;
    IslandTalk.Queue[IslandTalk.Count++] = id;
}

void Bark(Bench& b, int first, int count)
{
    if (IslandTalk.Count > 0 || IslandTalk.Timer > 0 || IslandTalk.BarkGap > 0) return;
    IslandTalk.Queue[IslandTalk.Count++] = first + static_cast<int>(b.Rng.Next() % static_cast<uint32_t>(count));
    IslandTalk.BarkGap = b.Rng.Range(9, 16);
}

void UpdateTalk(Bench& b)
{
    IslandTalk.BarkGap = Max(0.0f, IslandTalk.BarkGap - b.Dt);
    if (IslandTalk.Timer > 0) { IslandTalk.Timer -= b.Dt; return; }
    IslandTalk.Current = -1;
    if (IslandTalk.Count == 0) return;
    IslandTalk.Current = IslandTalk.Queue[0];
    for (int i = 1; i < IslandTalk.Count; i++) IslandTalk.Queue[i - 1] = IslandTalk.Queue[i];
    IslandTalk.Count--;
    IslandTalk.Timer = LineSeconds(IslandTalk.Current);
}

void ResetTalk() { IslandTalk = {}; IslandTalk.Current = -1; IslandTalk.IdleTimer = 40; for (int32_t& enemy : IslandTalk.MateEnemy) enemy = -1; }

void KillBark(Bench& b, int32_t killer);
void UpdateIslandMission(Bench& b);

void DrawIslandTerrain(Bench& b)
{
    for (int32_t cz = 0; cz < TerrainChunks; cz++)
        for (int32_t cx = 0; cx < TerrainChunks; cx++)
        {
            float x = -WorldHalf + (cx + 0.5f) * ChunkSize, z = -WorldHalf + (cz + 0.5f) * ChunkSize;
            float distance = DistanceXZ(V(x, 0, z), b.Eye);
            int32_t lod = distance < 260 ? 0 : distance < 600 ? 1 : 2;
            DrawItem* item = Dynamic(b, Place(V(x, 0, z), V(1, 1, 1)), 0.56f, 0.56f, 0.56f, MeshTerrain + (cz * TerrainChunks + cx) * TerrainLods + lod);
            if (!item) continue;
            item->Params[2] = 0.11f;
            item->Params[3] = static_cast<float>(201 + MaterialGrass);
            item->Radius = ChunkSize * 0.75f + 90;
        }
    IslandLightning -= b.Dt;
    IslandFlash *= ExpNeg(b.Dt * 7);
    if (IslandLightning <= 0)
    {
        IslandFlash = 0.24f;
        IslandLightning = b.Rng.Range(32, 65);
        IslandThunder = b.Rng.Range(0.8f, 2.8f);
    }
    if (IslandThunder > 0 && !FrontFrozen(b.Front))
    {
        IslandThunder -= b.Dt;
        if (IslandThunder <= 0)
        {
            bool flying = b.Front.Enabled && (!b.Player.Playing || IslandAfter < 8 || b.Fps->Ending);
            Emit(b.Sounds, Boom, flying ? 0.06f : 0.14f, b.Rng.Range(-0.6f, 0.6f));
        }
    }
    if (IslandRain > 0.01f)
    {
        int32_t nearRooms[64], nearCount = 0;
        for (int32_t i = 0; i < IslandRoomCount && nearCount < 64; i++)
        {
            Vec a = IslandRoomMin[i], c = IslandRoomMax[i];
            if (a.X < b.Eye.X + 32 && c.X > b.Eye.X - 32 && a.Z < b.Eye.Z + 32 && c.Z > b.Eye.Z - 32) nearRooms[nearCount++] = i;
        }
        int count = static_cast<int>(320 * IslandRain * Clamp(b.Dt * 60, 0.25f, 3.0f));
        for (int k = 0; k < count; k++)
        {
            float a = b.Rng.Range(0, 2 * Pi), r = Sqrt(16 + b.Rng.Unit() * 884);
            float x = b.Eye.X + Cos(a) * r, z = b.Eye.Z + Sin(a) * r;
            bool roof = false;
            for (int32_t i = 0; i < nearCount && !roof; i++)
            {
                Vec mn = IslandRoomMin[nearRooms[i]], mx = IslandRoomMax[nearRooms[i]];
                roof = x > mn.X - 0.3f && x < mx.X + 0.3f && z > mn.Z - 0.3f && z < mx.Z + 0.3f;
            }
            if (roof) continue;
            float ground = Max(TerrainAt(b.Fps->Terrain, x, z), 0.0f);
            float y = b.Eye.Y + b.Rng.Range(-2, 12);
            if (y < ground + 0.3f) continue;
            float speed = 17;
            Particle* drop = Spawn(b, ParticleRain, V(x, y, z), V(2.0f, -speed, 0.8f), 0.6f, 0.64f, 0.7f, 0.007f, (y - ground) / speed);
            drop->Stretch = 0.017f;
        }
    }
    DrawIslandHeli(b);
    for (int k = 0; k < 3; k++)
    {
        Vec base = V(-30.0f + k * 30.0f, IslandHeight(-30.0f + k * 30.0f, 380) + 6, 380);
        float a = b.Time * (0.35f + k * 0.1f) + k * 2.1f;
        Vec dir = Normalize(V(Sin(a) * 0.8f, 0.55f + 0.2f * Sin(a * 1.7f), -Cos(a) * 0.6f - 0.4f));
        Particle* beam = Spawn(b, ParticleTracer, Mad(base, dir, 110), Mul(dir, 400), 0.16f, 0.17f, 0.19f, 1.6f, Max(b.Dt, 0.016f));
        beam->Stretch = 0.27f;
    }
    DrawItem* sea = Dynamic(b, Place(V(0, 0, 0), V(1, 1, 1)), 1, 1, 1, MeshSea);
    if (sea) { sea->Params[3] = 50; sea->Radius = 20000; }
}
