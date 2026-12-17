const int LabWingCount = 6, LabLegs = 3, LabOrders = 6;
constexpr float LabSeconds = 16;
const Vec WardCenters[LabWingCount] = {
    {-114, 6, 246}, {-210, 6, 246}, {-306, 6, 246},
    {-306, 6, 342}, {-210, 6, 342}, {-114, 6, 342}
};
const Vec WardColors[LabWingCount] = {
    {0.12f, 0.86f, 0.82f}, {0.18f, 0.62f, 1.0f}, {0.48f, 0.92f, 0.26f},
    {1.0f, 0.64f, 0.16f}, {1.0f, 0.28f, 0.10f}, {0.78f, 0.44f, 1.0f}
};

void BuildWestWing(Bench& b)
{
    const float floorDark[3] = {0.22f, 0.25f, 0.27f}, rockC[3] = {0.17f, 0.18f, 0.2f}, ceilingC[3] = {0.13f, 0.15f, 0.17f};
    const Vec steel = {0.20f, 0.25f, 0.29f}, paint = {0.58f, 0.64f, 0.66f}, dark = {0.06f, 0.08f, 0.10f}, basalt = {0.16f, 0.17f, 0.19f};
    auto detail = [&](Vec p, Vec size, Vec color, int mesh = MeshCube, float glow = 0.0f) {
        DrawItem* d = Static(b, Place(p, size), color.X, color.Y, color.Z, mesh);
        if (glow > 0) Glow(d, glow);
        else Surface(d, mesh == MeshRock ? MaterialConcrete : MaterialMetal, 1.0f);
    };
    auto slab = [&](Vec p, Vec size, Vec color, int mesh = MeshCube) {
        detail(p, size, color, mesh);
        AddOuter(*b.Fps, p, size);
    };

    for (int w = 0; w < LabWingCount; ++w)
    {
        Vec c = WardCenters[w], color = WardColors[w];
        float domeH = (w == 2 || w == 5) ? 17.5f : 14.5f;
        AddRoom(Add(c, V(-48, -0.5f, -48)), Add(c, V(48, domeH, 48)));
        auto at = [&](float x, float y, float z) { return Add(c, V(x, y, z)); };

        TownSlab(b, at(0, -0.06f, 0), V(96, 0.12f, 96), floorDark, MaterialConcrete, 0.55f, false);
        TownSlab(b, at(0, domeH + 0.35f, 0), V(98, 0.7f, 98), ceilingC, MaterialConcrete, 0.45f, true);

        auto bulkhead = [&](bool vertical, float line, float mid, float len, bool gate) {
            auto point = [&](float x, float y, float z) { return vertical ? at(line + z, y, mid + x) : at(mid + x, y, line + z); };
            auto size = [&](float x, float y, float z) { return vertical ? V(z, y, x) : V(x, y, z); };
            float opening = gate ? 5.4f : 0.0f;
            for (int side = -1; side <= 1; side += 2)
            {
                float length = len * 0.5f - opening;
                if (length <= 0.2f) continue;
                float offset = side * (opening + length * 0.5f);
                slab(point(offset, domeH * 0.5f, 0), size(length, domeH, 0.85f), basalt);
                for (int r = 0; r < 3; ++r)
                {
                    float rx = offset + (r - 1) * (length * 0.28f);
                    detail(point(rx, 3.2f + (r % 2) * 3.8f, (line > 0 ? -1.1f : 1.1f)), size(6.5f, 6.8f, 2.4f), basalt, MeshRock);
                }
                if (!gate) continue;
                detail(point(side * (opening + 0.2f), 2.8f, 0), size(0.75f, 5.6f, 1.3f), steel);
                detail(point(side * (opening + 0.05f), 2.8f, 0), size(0.22f, 4.4f, 1.4f), color, MeshCube, 1.8f);
            }
            if (!gate) return;
            slab(point(0, 5.8f + (domeH - 5.8f) * 0.5f, 0), size(opening * 2.0f + 0.6f, domeH - 5.8f, 1.1f), steel);
            detail(point(0, 5.65f, 0), size(opening * 2.0f, 0.28f, 1.45f), color, MeshCube, 1.6f);
        };
        if (w == 2 || w == 3) bulkhead(true, -48, 0, 96, false);
        else bulkhead(true, -48, 0, 96, true);
        if (w < 3) bulkhead(false, -48, 0, 96, false);
        bulkhead(false, 48, 0, 96, w == 0 || w == 2);
        if (w == 5) bulkhead(true, 48, 0, 96, false);
        if (w == 0)
        {
            bulkhead(true, 48, -21, 54, true);
            bulkhead(true, 48, 27, 42, true);
        }

        const float rockCorners[4][2] = { {-41, -41}, {41, -39}, {-39, 42}, {42, 40} };
        for (int rc = 0; rc < 4; ++rc)
        {
            Vec rp = at(rockCorners[rc][0], domeH * 0.45f, rockCorners[rc][1]);
            slab(rp, V(6.5f, domeH, 6.5f), basalt, MeshRock);
            Static(b, Segment(at(rockCorners[rc][0], domeH, rockCorners[rc][1]), at(rockCorners[rc][0] * 0.55f, domeH - 2.4f, rockCorners[rc][1] * 0.55f), 1.8f, 1.1f, V(0, 1, 0)), rockC[0], rockC[1], rockC[2], MeshRock);
        }

        if (w == 0)
        {
            Vec hub = at(-14.0f, 0, 12.0f);
            Surface(Static(b, Place(Add(hub, V(0, 0.25f, 0)), V(13.5f, 0.5f, 13.5f)), 0.24f, 0.30f, 0.33f, MeshCylinder), MaterialTiles, 1.0f);
            detail(Add(hub, V(0, 4.4f, 0)), V(9.5f, 0.45f, 9.5f), steel, MeshCylinder);
            detail(Add(hub, V(0, 4.1f, 0)), V(7.8f, 0.16f, 7.8f), color, MeshCylinder, 2.2f);
            slab(Add(hub, V(0, 0.65f, 0)), V(3.4f, 1.3f, 1.8f), paint, MeshRounded);
            for (int seg = 0; seg < 6; ++seg)
            {
                float a = -0.7f + seg * 0.52f;
                Vec arc = Add(hub, V(Cos(a) * 14.5f, 0, Sin(a) * 14.5f));
                slab(Add(arc, V(0, 1.1f, 0)), V(4.4f, 2.2f, 2.6f), steel, MeshRounded);
                DrawItem* gl = Static(b, Place(Add(arc, V(0, 2.8f, 0)), V(4.1f, 1.6f, 0.14f)), 0.10f, 0.38f, 0.42f, MeshCube);
                if (gl) { gl->Params[0] = 0.25f; gl->Params[1] = 1.9f; }
                detail(Add(arc, V(0, 3.7f, 0)), V(4.4f, 0.18f, 0.4f), color, MeshCube, 1.4f);
            }
            const float pods[4][3] = { {18, -16, 0.3f}, {-18, -18, -0.4f}, {20, 18, 0.8f}, {14, -40, 0.1f} };
            for (const auto& pd : pods)
            {
                Vec bp = at(pd[0], 0, pd[1]);
                slab(Add(bp, V(0, 0.55f, 0)), V(3.8f, 1.1f, 2.2f), paint, MeshRounded);
                detail(Add(bp, V(1.4f, 1.6f, 0)), V(0.8f, 1.4f, 0.5f), dark);
                detail(Add(bp, V(1.4f, 1.8f, 0)), V(0.65f, 0.42f, 0.54f), color, MeshCube, 1.8f);
            }
        }
        else if (w == 1)
        {
            for (int rib = -3; rib <= 3; ++rib)
            {
                float rx = rib * 12.5f;
                for (int arch = 0; arch < 7; ++arch)
                {
                    float a0 = -Pi * 0.46f + arch * (Pi * 0.92f / 7.0f), a1 = a0 + (Pi * 0.92f / 7.0f);
                    Vec p0 = at(rx, 1.5f + Cos(a0) * 12.2f, Sin(a0) * 41.0f);
                    Vec p1 = at(rx, 1.5f + Cos(a1) * 12.2f, Sin(a1) * 41.0f);
                    Static(b, Segment(p0, p1, 0.85f, 0.95f, V(1, 0, 0)), steel.X, steel.Y, steel.Z, MeshCube);
                }
                detail(at(rx, 12.8f, 0), V(0.32f, 0.25f, 38.0f), color, MeshCube, 1.7f);
            }
            const float tanks[5][2] = { {-16, -16}, {16, -18}, {-18, 17}, {17, 15}, {0, -16} };
            for (int t = 0; t < 5; ++t)
            {
                Vec tp = at(tanks[t][0], 0, tanks[t][1]);
                slab(Add(tp, V(0, 4.2f, 0)), V(4.4f, 8.4f, 4.4f), V(0.12f, 0.34f, 0.56f), MeshCylinder);
                for (int ring = 0; ring < 4; ++ring)
                    detail(Add(tp, V(0, 1.2f + ring * 2.1f, 0)), V(4.7f, 0.22f, 4.7f), color, MeshCylinder, 1.3f);
                detail(Add(tp, V(2.4f, 0.45f, 0.8f)), V(2.2f, 0.9f, 1.8f), V(0.62f, 0.86f, 1.0f), MeshRock, 0.45f);
            }
            detail(at(0, 0.03f, 0), V(84.0f, 0.04f, 4.6f), V(0.88f, 0.42f, 0.12f), MeshCube, 0.35f);
            detail(at(0, 0.03f, 0), V(4.6f, 0.04f, 84.0f), V(0.88f, 0.42f, 0.12f), MeshCube, 0.35f);
        }
        else if (w == 2)
        {
            Vec hub = at(12.0f, 0, -12.0f);
            slab(Add(hub, V(0, 5.5f, 0)), V(5.2f, 11.0f, 5.2f), steel, MeshCylinder);
            detail(Add(hub, V(0, 8.5f, 0)), V(5.8f, 1.2f, 5.8f), color, MeshCylinder, 1.8f);
            for (int k = 0; k < 8; ++k)
            {
                float a = k * (Pi * 0.25f) + 0.2f;
                Vec rim = at(Cos(a) * 40.0f, 1.0f, Sin(a) * 40.0f);
                Vec apex = Add(hub, V(Cos(a) * 3.0f, 15.8f, Sin(a) * 3.0f));
                if (k == 3 || k == 4) apex = at(Cos(a) * 18.0f, 4.2f, Sin(a) * 18.0f);
                Static(b, Segment(rim, apex, 0.65f, 0.65f, V(0, 1, 0)), 0.24f, 0.34f, 0.26f, MeshCube);
            }
            const float roots[5][4] = { {-44, 9, -20, 14}, {-44, 12, 18, -14}, {-20, 0.8f, -15, 2}, {16, 0.8f, 18, -2}, {-14, 0.8f, 20, 14} };
            for (int r = 0; r < 5; ++r)
            {
                Vec r0 = at(roots[r][0], roots[r][1], roots[r][2]);
                Vec r1 = at(roots[r][3], 0.6f, roots[r][2] * 0.45f);
                Static(b, Segment(r0, r1, 1.6f, 0.85f, V(0, 1, 0)), 0.28f, 0.22f, 0.12f, MeshTaper);
                Vec mid = LerpVec(r0, r1, 0.55f);
                detail(Add(mid, V(0, 0.9f, 0)), V(2.1f, 1.6f, 2.1f), r % 2 ? color : V(0.92f, 0.28f, 0.12f), MeshRock, 0.85f);
            }
            for (int bed = 0; bed < 4; ++bed)
            {
                Vec bp = at(bed < 2 ? -16.0f : 18.0f, 0, bed % 2 ? 16.0f : -16.0f);
                if (DistanceXZ(bp, hub) < 8.0f) continue;
                slab(Add(bp, V(0, 0.55f, 0)), V(6.4f, 1.1f, 3.6f), V(0.18f, 0.24f, 0.16f));
                detail(Add(bp, V(0, 1.35f, 0)), V(5.4f, 0.65f, 2.8f), color, MeshRock, 0.55f);
            }
        }
        else if (w == 3)
        {
            const float pits[4][2] = { {-16, -16}, {16, -16}, {-16, 16}, {16, 16} };
            for (int p = 0; p < 4; ++p)
            {
                Vec cp = at(pits[p][0], 0, pits[p][1]);
                slab(Add(cp, V(0, 5.8f, 0)), V(7.2f, 11.6f, 7.2f), dark);
                for (int lv = 0; lv < 7; ++lv)
                    detail(Add(cp, V(0, 1.1f + lv * 1.55f, 0)), V(7.5f, 0.14f, 7.5f), color, MeshCube, 1.25f);
                Static(b, Segment(Add(cp, V(0, 12.2f, 0)), at(pits[p][0] * 1.85f, 0.4f, pits[p][1]), 0.16f, 0.16f, V(0, 1, 0)), 0.75f, 0.52f, 0.18f, MeshCylinder);
                Static(b, Segment(Add(cp, V(0, 12.2f, 0)), at(0, 0.4f, pits[p][1]), 0.16f, 0.16f, V(0, 1, 0)), 0.75f, 0.52f, 0.18f, MeshCylinder);
            }
            for (int s2 = -1; s2 <= 1; s2 += 2)
            {
                detail(at(s2 * 4.8f, 0.08f, 0), V(0.22f, 0.12f, 88.0f), color, MeshCube, 1.1f);
                detail(at(0, 0.08f, s2 * 4.8f), V(88.0f, 0.12f, 0.22f), color, MeshCube, 1.1f);
            }
            slab(at(-14.5f, 0.85f, 0), V(2.4f, 1.7f, 5.2f), steel, MeshRounded);
            detail(at(-13.2f, 1.45f, 0), V(0.14f, 0.75f, 4.2f), V(0.15f, 0.95f, 0.65f), MeshCube, 2.0f);
        }
        else if (w == 4)
        {
            for (int s2 = -1; s2 <= 1; s2 += 2)
            {
                detail(at(s2 * 43.5f, 0.04f, 0), V(3.2f, 0.06f, 82.0f), V(1.0f, 0.24f, 0.04f), MeshRock, 1.65f);
                detail(at(0, 0.04f, s2 * 43.5f), V(82.0f, 0.06f, 3.2f), V(1.0f, 0.24f, 0.04f), MeshRock, 1.65f);
            }
            const float geo[4][2] = { {-17, -15}, {18, -17}, {-15, 18}, {16, 16} };
            for (int g = 0; g < 4; ++g)
            {
                Vec gp = at(geo[g][0], 0, geo[g][1]);
                slab(Add(gp, V(0, 6.2f, 0)), V(4.8f, 12.4f, 4.8f), steel, MeshCylinder);
                for (int h = 1; h <= 5; ++h)
                    detail(Add(gp, V(0, h * 2.1f, 0)), V(5.3f, 0.24f, 5.3f), color, MeshCylinder, 1.35f);
                Static(b, Segment(Add(gp, V(0, 10.8f, 0)), at(0, 11.6f, 0), 1.15f, 1.15f, V(0, 1, 0)), 0.34f, 0.22f, 0.18f, MeshCylinder);
            }
            slab(at(0, 2.2f, 14.0f), V(6.2f, 4.4f, 3.2f), dark);
            detail(at(0, 3.1f, 12.3f), V(4.8f, 0.35f, 0.12f), color, MeshCube, 2.2f);
        }
        else
        {
            Vec spire = at(14.0f, 0, 14.0f);
            slab(Add(spire, V(0, 1.4f, 0)), V(9.0f, 2.8f, 9.0f), dark, MeshCylinder);
            slab(Add(spire, V(0, 7.5f, 0)), V(3.2f, 12.0f, 3.2f), steel, MeshTaper);
            detail(Add(spire, V(0, 14.8f, 0)), V(0.75f, 4.8f, 0.75f), paint, MeshCylinder);
            for (int ring = 0; ring < 5; ++ring)
                detail(Add(spire, V(0, 3.6f + ring * 2.5f, 0)), V(6.4f - ring * 0.85f, 0.24f, 6.4f - ring * 0.85f), color, MeshCylinder, 1.7f);
            const float dishes[3][2] = { {-18, -16}, {18, -18}, {-16, 18} };
            for (int d = 0; d < 3; ++d)
            {
                Vec dp = at(dishes[d][0], 0, dishes[d][1]);
                slab(Add(dp, V(0, 2.1f, 0)), V(4.2f, 4.2f, 4.2f), steel);
                detail(Add(dp, V(0, 5.4f, 0)), V(7.6f, 1.2f, 7.6f), paint, MeshCylinder);
                detail(Add(dp, V(0, 6.2f, 0)), V(1.4f, 1.8f, 1.4f), color, MeshCone, 1.8f);
            }
        }
    }

    for (int j = 0; j < 2; j++)
    {
        float z = j ? 273.0f : 225.0f;
        AddRoom(V(-66, 5.6f, z - 4), V(-30, 15, z + 4));
        TownSlab(b, V(-48, 5.95f, z), V(36, 0.12f, 8), floorDark, MaterialConcrete, 0.75f, false);
        TownSlab(b, V(-48, 15, z), V(36, 0.55f, 8), ceilingC, MaterialConcrete, 1.0f);
        for (int k = -1; k <= 1; k += 2)
        {
            slab(V(-48, 10.5f, z + k * 3.9f), V(36, 9, 0.38f), basalt);
            detail(V(-48, 7.1f, z + k * 3.68f), V(36, 0.14f, 0.12f), WardColors[j ? 5 : 0], MeshCube, 1.8f);
        }
    }
}
