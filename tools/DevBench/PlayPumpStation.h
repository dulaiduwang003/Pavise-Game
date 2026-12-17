const float PumpRoof = 15, PumpFloor = 2, PumpSeconds = 8;
const Vec PumpSites[2] = { { -152, PumpFloor, -138 }, { -152, PumpFloor, -88 } };
const Vec DrownedArenaCenter = { -220.0f, PumpFloor, -113.0f };

void BuildPumpStation(Bench& b)
{
    const float concrete[3] = { 0.39f, 0.45f, 0.48f }, darkConc[3] = { 0.28f, 0.33f, 0.36f }, steel[3] = { 0.23f, 0.29f, 0.32f };
    const float blue[3] = { 0.08f, 0.68f, 0.88f }, orange[3] = { 0.95f, 0.42f, 0.08f }, craneYellow[3] = { 0.82f, 0.62f, 0.12f };
    const float y = PumpFloor, roof = PumpRoof;
    TownGround = y;
    auto solid = [&](Vec at, Vec size, const float* c) {
        TownSlab(b, at, size, c, (c == concrete || c == darkConc) ? MaterialConcrete : MaterialMetal, 1.0f, true);
    };
    auto trim = [&](Vec at, Vec size, const float* c, float glow = 0.0f) {
        DrawItem* item = Static(b, Place(at, size), c[0], c[1], c[2], MeshCube);
        if (item) item->Params[0] = glow;
    };
    auto lid = [&](float x0, float x1, float z0, float z1) {
        solid(V((x0 + x1) * 0.5f, roof - 0.38f, (z0 + z1) * 0.5f), V(x1 - x0, 0.76f, z1 - z0), concrete);
    };
    lid(-252.0f, -95.0f, -170.0f, -115.2f);
    lid(-252.0f, -95.0f, -110.8f, -56.0f);
    lid(-252.0f, -119.2f, -115.2f, -110.8f);
    lid(-114.8f, -95.0f, -115.2f, -110.8f);
    for (int side = -1; side <= 1; side += 2)
    {
        float z = -113.0f + side * 5.5f;
        solid(V(-114.0f, roof + 0.65f, z), V(26.0f, 1.3f, 0.5f), steel);
        trim(V(-114.0f, roof + 1.32f, z), V(26.0f, 0.06f, 0.5f), orange, 0.32f);
        for (int n = 0; n < 2; ++n)
            solid(V(-120.0f + n * 6.0f, roof + 2.2f, -113.0f + side * 3.2f), V(0.4f, 4.4f, 0.4f), steel);
        trim(V(-113.75f, roof + 3.8f, -113.0f + side * 1.45f), V(0.16f, 0.24f, 2.5f), blue, 0.68f);
    }
    solid(V(-117.0f, roof + 4.3f, -113.0f), V(7.0f, 0.36f, 7.5f), steel);
    solid(V(-126.0f, roof + 0.65f, -113.0f), V(0.5f, 1.3f, 11.0f), steel);
    solid(V(-176.0f, y - 0.07f, -113.0f), V(144.0f, 0.14f, 106.0f), concrete);
    solid(V(-104.0f, 8.3f, -113.0f), V(0.7f, 12.8f, 106.0f), concrete);
    solid(V(-248.0f, 8.3f, -113.0f), V(0.9f, 12.8f, 106.0f), darkConc);
    solid(V(-176.0f, 8.3f, -166.0f), V(144.0f, 12.8f, 0.7f), concrete);
    solid(V(-176.0f, 8.3f, -60.0f), V(144.0f, 12.8f, 0.7f), concrete);
    AddRoom(V(-247.5f, y - 0.3f, -165.5f), V(-104.5f, roof - 0.5f, -60.5f));

    auto digit = [&](float x, float z, int view, int number, const float* tint) {
        const int masks[] = { 0x3f, 0x06, 0x5b };
        for (int j = 0; j < 7; ++j)
        {
            if (!(masks[number] & (1 << j))) continue;
            bool line = j == 0 || j == 3 || j == 6;
            float dz = line ? 0 : (j == 1 || j == 2 ? 0.56f : -0.56f);
            float dy = line ? (j == 0 ? 1.15f : j == 3 ? -1.15f : 0) : (j == 1 || j == 5 ? 0.58f : -0.58f);
            trim(V(x, 8.86f + dy, z + view * dz),
                line ? V(0.09f, 0.16f, 1.04f) : V(0.09f, 0.98f, 0.16f), tint, 0.58f);
        }
    };
    const float gateXs[3] = { -128.0f, -173.0f, -194.0f };
    for (int gate = 0; gate < 3; ++gate)
    {
        float x = gateXs[gate];
        float openW = gate == 2 ? 9.6f : 7.6f;
        const float piersZ[4] = { -152.5f, -125.5f, -100.5f, -73.5f };
        const float piersW[4] = { 27.0f - openW, 25.0f - openW, 25.0f - openW, 27.0f - openW };
        for (int k = 0; k < 4; ++k)
            solid(V(x, 8.3f, piersZ[k]), V(0.85f, 12.6f, piersW[k]), gate == 2 ? darkConc : concrete);
        for (int k = -1; k <= 1; ++k)
        {
            float z = -113.0f + k * 25.0f;
            const float* c = k < 0 ? orange : (k > 0 ? blue : craneYellow);
            solid(V(x, 10.9f, z), V(1.05f, 7.4f, openW + 0.6f), steel);
            for (int side = -1; side <= 1; side += 2)
                trim(V(x, 4.5f, z + side * (openW * 0.5f - 0.12f)), V(1.1f, 5.0f, 0.18f), c, 0.35f);
            trim(V(x, 7.15f, z), V(1.18f, 0.18f, openW - 0.2f), c, 0.62f);
            if (gate < 2)
            {
                for (int face = -1; face <= 1; face += 2)
                {
                    float front = x + face * 0.58f;
                    trim(V(front, 8.86f, z), V(0.16f, 3.2f, 5.4f), steel);
                    if (k != 0)
                    {
                        digit(front + face * 0.18f, z - face * 0.88f, face, 0, c);
                        digit(front + face * 0.18f, z + face * 0.88f, face, k < 0 ? 1 : 2, c);
                    }
                }
            }
        }
    }

    for (int side = -1; side <= 1; side += 2)
    {
        const float* c = side < 0 ? orange : blue;
        float lane = -113.0f + side * 25.0f;
        trim(V(-123.0f, y + 0.03f, -113.0f + side * 12.5f), V(0.24f, 0.025f, 24.5f), c, 0.36f);
        solid(V(-150.5f, y + 0.06f, lane - side * 5.6f), V(38.0f, 0.12f, 3.2f), steel);
        trim(V(-150.5f, y + 0.13f, lane - side * 4.05f), V(38.0f, 0.03f, 0.12f), c, 0.42f);
        float tz = lane + side * 10.5f;
        solid(V(-152.0f, y + 0.6f, tz), V(22.0f, 1.2f, 6.2f), darkConc);
        Surface(Static(b, Orient(V(0, 1, 0), V(0, 0, 1), V(1, 0, 0), V(-152.0f, y + 3.1f, tz), V(4.6f, 16.0f, 4.6f)), 0.28f, 0.35f, 0.38f, MeshCylinder), MaterialMetal, 0.9f);
        AddOuter(*b.Fps, V(-152.0f, y + 3.1f, tz), V(16.0f, 4.8f, 4.8f));
        for (int ring = -3; ring <= 3; ++ring)
            Static(b, Orient(V(0, 1, 0), V(0, 0, 1), V(1, 0, 0), V(-152.0f + ring * 2.2f, y + 3.1f, tz), V(4.95f, 0.28f, 4.95f)), c[0], c[1], c[2], MeshCylinder);
        Surface(IslandBeam(b, V(-164.0f, roof - 0.8f, tz + side * 4.5f), V(-158.0f, y + 3.4f, tz), 2.5f, 2.5f, MeshCylinder, 0.22f, 0.28f, 0.31f), MaterialMetal, 1.0f);
        float pz = lane + side * 3.8f;
        solid(V(-152.0f, 3.4f, pz), V(4.4f, 2.8f, 1.5f), steel);
        for (int j = -1; j <= 1; ++j)
        {
            float px = -152.0f + j * 1.2f;
            Static(b, Place(V(px, 8.8f, pz), V(0.48f, 8.2f, 0.48f)), c[0], c[1], c[2], MeshCylinder);
            trim(V(px, 3.82f, pz - side * 0.78f), V(0.86f, 0.58f, 0.08f), c, 0.48f);
        }
        float cx = side < 0 ? -146.0f : -158.0f;
        trim(V(cx, 12.6f, lane + side * 4.0f), V(3.4f, 0.85f, 24.0f), craneYellow, 0.08f);
        trim(V(cx, 11.7f, lane + side * 2.0f), V(2.4f, 1.1f, 2.8f), steel);
        float wall = -113.0f + side * 52.3f;
        for (int i = 0; i < 6; ++i)
        {
            float wx = -124.0f - i * 11.0f;
            trim(V(wx, 8.4f, wall - side * 1.2f), V(10.8f, 0.3f, 2.6f), steel);
            trim(V(wx, 9.2f, wall - side * 2.4f), V(10.8f, 0.1f, 0.1f), c, 0.25f);
            trim(V(wx, 5.2f, wall), V(7.5f, 2.6f, 0.35f), steel);
        }
        for (int row = 0; row < 2; ++row)
        {
            float rx = -178.5f - row * 7.0f;
            solid(V(rx, 4.1f, -113.0f + side * 13.5f), V(2.2f, 4.2f, 9.5f), steel);
            trim(V(rx + 1.14f, 5.4f, -113.0f + side * 13.5f), V(0.06f, 0.12f, 7.6f), c, 0.55f);
        }
    }
    solid(V(-188.0f, 3.1f, -113.0f), V(1.6f, 2.2f, 5.6f), steel);
    for (int k = -2; k <= 2; ++k)
        trim(V(-187.15f, 3.5f, -113.0f + k * 1.05f), V(0.12f, 0.85f, 0.88f), blue, 0.52f);
    solid(V(-192.7f, 2.55f, -135.0f), V(1.1f, 1.1f, 2.8f), steel);
    trim(V(-192.2f, 3.18f, -135.0f), V(0.55f, 0.08f, 0.85f), orange, 0.7f);

    for (int k = 0; k < 5; ++k)
    {
        float bz = -153.0f + k * 20.0f;
        solid(V(-245.2f, 8.2f, bz), V(4.8f, 12.6f, 2.6f), darkConc);
        if (k < 4)
        {
            float pz = bz + 10.0f;
            trim(V(-247.3f, 7.6f, pz), V(0.25f, 6.8f, 8.4f), steel);
            trim(V(-247.1f, 5.8f, pz), V(0.12f, 4.2f, 0.28f), blue, 0.85f);
            Surface(IslandBeam(b, V(-247.5f, 12.2f, pz), V(-239.5f, 3.2f, pz), 3.1f, 2.8f, MeshCylinder, 0.2f, 0.26f, 0.29f), MaterialMetal, 0.9f);
            AddOuter(*b.Fps, V(-243.5f, 4.8f, pz), V(7.5f, 5.6f, 3.2f));
        }
    }
    {
        DrawItem* pool = Static(b, Place(V(-220.0f, y + 0.035f, -113.0f), V(48.0f, 0.03f, 96.0f)), 0.04f, 0.09f, 0.11f, MeshCube);
        if (pool) pool->Params[1] = 2.1f;
        Surface(Static(b, Place(V(-220.0f, y + 0.14f, -113.0f), V(7.6f, 0.28f, 7.6f)), 0.18f, 0.22f, 0.24f, MeshCylinder), MaterialRust, 1.1f);
        trim(V(-220.0f, y + 0.3f, -113.0f), V(4.2f, 0.06f, 4.2f), blue, 0.65f);
    }
    for (int i = 0; i < 8; ++i)
    {
        float a = i * (Pi * 0.25f) + Pi * 0.125f;
        float cx = -220.0f + Cos(a) * 21.5f, cz = -113.0f + Sin(a) * 25.0f;
        solid(V(cx, 8.3f, cz), V(2.8f, 12.8f, 2.8f), darkConc);
        trim(V(cx, 5.2f, cz), V(3.05f, 0.22f, 3.05f), i % 2 ? blue : orange, 0.62f);
        IslandBeam(b, V(cx, 13.8f, cz), V(-220.0f, 14.1f, -113.0f), 0.55f, 0.55f, MeshCube, 0.22f, 0.27f, 0.3f);
    }
    for (int ix = -1; ix <= 1; ix += 2)
        for (int iz = -1; iz <= 1; iz += 2)
        {
            Vec pad = V(-220.0f + ix * 12.5f, y, -113.0f + iz * 14.0f);
            solid(V(pad.X, y + 0.06f, pad.Z), V(7.4f, 0.12f, 7.4f), steel);
            solid(V(pad.X, y + 0.18f, pad.Z), V(6.2f, 0.12f, 6.2f), concrete);
            trim(V(pad.X, y + 0.25f, pad.Z), V(6.25f, 0.03f, 0.16f), orange, 0.45f);
        }
    for (int i = 0; i < 12; ++i)
    {
        float x = -116.0f - 11.2f * i;
        trim(V(x, 13.6f, -113.0f), V(0.45f, 0.7f, 104.0f), steel);
        for (int k = -1; k <= 1; ++k)
        {
            float z = -113.0f + k * 25.0f;
            trim(V(x, 10.6f, z), V(0.85f, 0.18f, 5.2f), steel);
            trim(V(x, 10.48f, z), V(0.52f, 0.08f, 4.6f), k < 0 ? orange : (k > 0 ? blue : craneYellow), 0.72f);
        }
    }
    for (int side = -1; side <= 1; side += 2)
    {
        float cz = -113.0f + side * 12.0f;
        trim(V(-220.0f, 10.6f, cz), V(0.55f, 6.6f, 0.55f), steel);
        trim(V(-220.0f, 7.6f, cz), V(2.4f, 0.35f, 2.4f), craneYellow, 0.15f);
    }
    for (int k = 0; k < 4; ++k)
    {
        float x = -135.0f - k * 10.0f, z = -113.0f + (k % 2 ? 3.2f : -3.2f);
        solid(V(x, 2.78f, z), V(3.1f, 1.56f, 2.25f), steel);
        for (int j = -1; j <= 1; j += 2)
            trim(V(x + j, 2.8f, z), V(0.12f, 1.62f, 2.31f), orange);
    }
}
