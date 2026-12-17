
float WorldLattice(int32_t x, int32_t z, uint32_t seed)
{
    uint32_t h = static_cast<uint32_t>(x) * 374761393u + static_cast<uint32_t>(z) * 668265263u + seed * 2246822519u;
    h = (h ^ (h >> 13)) * 1274126177u;
    return static_cast<float>((h ^ (h >> 16)) & 0xffffff) / 16777216.0f;
}

float WorldNoise(float x, float z, uint32_t seed)
{
    float fx = x - static_cast<float>(static_cast<int32_t>(x)), fz = z - static_cast<float>(static_cast<int32_t>(z));
    int32_t ix = static_cast<int32_t>(x), iz = static_cast<int32_t>(z);
    if (fx < 0) { fx += 1; ix--; }
    if (fz < 0) { fz += 1; iz--; }
    fx = fx * fx * (3 - 2 * fx);
    fz = fz * fz * (3 - 2 * fz);
    float a = WorldLattice(ix, iz, seed), b = WorldLattice(ix + 1, iz, seed);
    float c = WorldLattice(ix, iz + 1, seed), d = WorldLattice(ix + 1, iz + 1, seed);
    return Lerp(Lerp(a, b, fx), Lerp(c, d, fx), fz);
}

float WorldFbm(float x, float z, uint32_t seed, int octaves)
{
    float sum = 0, amplitude = 0.5f, total = 0;
    for (int i = 0; i < octaves; i++)
    {
        sum += WorldNoise(x, z, seed + i * 101) * amplitude;
        total += amplitude;
        x = x * 2.03f + 17.1f;
        z = z * 2.03f + 9.3f;
        amplitude *= 0.5f;
    }
    return sum / total;
}


float Atan2Approx(float y, float x)
{
    float ax = Abs(x), ay = Abs(y);
    if (ax < 1e-6f && ay < 1e-6f) return 0;
    float a = Min(ax, ay) / Max(ax, ay), s = a * a;
    float r = ((-0.0464964749f * s + 0.15931422f) * s - 0.327622764f) * s * a + a;
    if (ay > ax) r = 1.57079637f - r;
    if (x < 0) r = 3.14159274f - r;
    return y < 0 ? -r : r;
}

float Ground(const Bench& b, float x, float z) { return TerrainAt(b.Fps->Terrain, x, z); }

void AddOuter(FpsState& s, Vec center, Vec size)
{
    if (s.OuterCount >= MaxOuter) return;
    Box& box = s.Outer[s.OuterCount++];
    box.Min = Sub(center, Mul(size, 0.5f));
    box.Max = Add(center, Mul(size, 0.5f));
}


const int32_t DeathBlast = -2, DeathSelf = -3, DeathTank = -5;

bool ActorBlocked(const FpsState& s, Vec p, float radius)
{
    if (Abs(p.X) > WorldHalf - 15 || Abs(p.Z) > WorldHalf - 15) return true;
    bool blocked = false;
    float ground = TerrainAt(s.Terrain, p.X, p.Z);
    if (p.Y > ground + 0.3f) ground = p.Y;
    else if (ground < 0.2f) return true;
    ForOuterAt(s, p.X, p.Z, [&](const Box& c) { blocked = blocked || (c.Min.Y <= ground + 1.0f && c.Max.Y > ground + 0.4f && Touches(c, p, radius)); });
    return blocked;
}

Vec FindCover(const FpsState& s, Vec at, Vec enemy)
{
    const Box* best = nullptr;
    float bestDistance = 16;
    auto consider = [&](const Box& c)
    {
        float hx = c.Max.X - c.Min.X, hz = c.Max.Z - c.Min.Z;
        if (c.Max.Y - c.Min.Y < 0.9f || hx > 30 || hz > 30 || c.Min.Y > TerrainAt(s.Terrain, at.X, at.Z) + 1) return;
        float d = DistanceXZ(Mul(Add(c.Min, c.Max), 0.5f), at);
        if (d < bestDistance) { bestDistance = d; best = &c; }
    };
    ForOuterAt(s, at.X, at.Z, consider);
    if (!best) return at;
    Vec center = Mul(Add(best->Min, best->Max), 0.5f);
    Vec away = Normalize(V(center.X - enemy.X, 0, center.Z - enemy.Z));
    float reach = Max(best->Max.X - best->Min.X, best->Max.Z - best->Min.Z) * 0.5f + 1.0f;
    Vec spot = V(center.X + away.X * reach, 0, center.Z + away.Z * reach);
    return ActorBlocked(s, spot, 0.7f) ? at : spot;
}


const float TankHp = 800;
bool InsideHull(Vec center, Vec heading, Vec p, float halfLength, float halfWidth, float height, float pad)
{
    Vec rel = Sub(p, center);
    Vec side = V(heading.Z, 0, -heading.X);
    return Abs(Dot(rel, heading)) < halfLength + pad && Abs(Dot(rel, side)) < halfWidth + pad && rel.Y > -0.3f && rel.Y < height + pad;
}

bool InsideVehicle(const FpsState& s, Vec p, float pad)
{
    for (int32_t k = 0; k < s.TankCount; k++)
        if (InsideHull(s.Tanks[k].P, s.Tanks[k].Heading, p, 3.6f, 1.9f, 2.4f, pad)) return true;
    return false;
}

float RayVehicles(const FpsState& s, Vec o, Vec d, float limit)
{
    float best = limit;
    for (int32_t k = 0; k < s.TankCount; k++)
    {
        const Tank& t = s.Tanks[k];
        Vec side = V(t.Heading.Z, 0, -t.Heading.X);
        Vec rel = Sub(o, t.P);
        Vec lo = V(Dot(rel, side), rel.Y, Dot(rel, t.Heading)), dir = V(Dot(d, side), d.Y, Dot(d, t.Heading));
        Box box = { V(-1.9f, 0, -3.6f), V(1.9f, 2.4f, 3.6f) };
        float hit;
        if (RayBox(lo, dir, box, hit) && hit < best && hit > 0.2f) best = hit;
    }
    return best;
}
