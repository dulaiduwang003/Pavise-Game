const int NavHalf = static_cast<int>(WorldHalf), NavWidth = 2 * NavHalf + 1;
const int NavLimit = 8192;
const uint8_t NavFoot = 1, NavTank = 2, NavSeen = 4, NavTraffic = 8;

struct NavMap
{
    uint8_t Cells[NavWidth * NavWidth];
    struct Node { int Cell, Parent, Cost, Priority; } Nodes[NavLimit];
    int Heap[NavLimit];
    int Parked[MaxTanks * 19 * 19], ParkedCount;
};

int NavCell(Vec p)
{
    int x = static_cast<int>(Clamp(p.X + NavHalf + 0.5f, 0, NavWidth - 1));
    int z = static_cast<int>(Clamp(p.Z + NavHalf + 0.5f, 0, NavWidth - 1));
    return z * NavWidth + x;
}

Vec NavPos(int at)
{
    return V(static_cast<float>(at % NavWidth - NavHalf), 0, static_cast<float>(at / NavWidth - NavHalf));
}

void BuildNavigation(FpsState& s)
{
    NavMap& m = *s.Navigation;
    char both = NavFoot | NavTank;
    memset(m.Cells, 0, sizeof(m.Cells));
    for (int z = 0; z < NavWidth; ++z)
    {
        uint8_t* row = m.Cells + z * NavWidth;
        if (z < 15 || z >= NavWidth - 15) memset(row, both, NavWidth);
        else { memset(row, both, 15); memset(row + NavWidth - 15, both, 15); }
    }
    auto stamp = [&](const Box& c, bool outer)
    {
        if (!outer && c.Min.Y > 1) return;
        int lo = NavCell(Sub(c.Min, V(4, 0, 4))), hi = NavCell(Add(c.Max, V(4, 0, 4)));
        for (int z = lo / NavWidth; z <= hi / NavWidth; ++z)
            for (int x = lo % NavWidth; x <= hi % NavWidth; ++x)
            {
                int i = z * NavWidth + x;
                Vec p = NavPos(i);
                if (outer)
                {
                    float floor = TerrainAt(s.Terrain, p.X, p.Z);
                    if (c.Max.Y <= floor + 0.4f || c.Min.Y > floor + 1) continue;
                }
                if (Touches(c, p, 3.9f)) m.Cells[i] |= NavTank;
                if (Touches(c, p, 0.9f)) m.Cells[i] |= NavFoot;
            }
    };
    for (int i = 0; i < s.OuterCount; ++i) stamp(s.Outer[i], true);
}

void MarkTraffic(FpsState& s, const Tank* driver)
{
    NavMap& m = *s.Navigation;
    auto mark = [&](Vec p, Vec heading, float length, float width)
    {
        Vec side = V(heading.Z, 0, -heading.X);
        float pad = driver ? 3.6f : 0.8f;
        int range = driver ? 9 : 6;
        int center = NavCell(p), cx = center % NavWidth, cz = center / NavWidth;
        for (int z = MaxI(0, cz - range); z <= MinI(NavWidth - 1, cz + range); z++)
            for (int x = MaxI(0, cx - range); x <= MinI(NavWidth - 1, cx + range); x++)
            {
                int at = z * NavWidth + x;
                Vec delta = Sub(NavPos(at), p);
                if ((m.Cells[at] & NavTraffic) || Abs(Dot(delta, heading)) > length + pad || Abs(Dot(delta, side)) > width + pad) continue;
                m.Cells[at] |= NavTraffic;
                m.Parked[m.ParkedCount++] = at;
            }
    };
    for (int i = 0; i < s.TankCount; ++i)
    {
        const Tank& t = s.Tanks[i];
        if (&t != driver && Abs(t.Moving) < 0.5f) mark(t.P, t.Heading, 3.6f, 1.9f);
    }
}

void ClearTraffic(NavMap& m)
{
    while (m.ParkedCount) m.Cells[m.Parked[--m.ParkedCount]] &= ~NavTraffic;
}

bool NavClear(const NavMap& m, Vec from, Vec to, uint8_t mask)
{
    int prior = NavCell(from);
    int steps = static_cast<int>(Max(Abs(to.X - from.X), Abs(to.Z - from.Z)) * 2) + 1;
    for (int k = 1; k <= steps; ++k)
    {
        int at = NavCell(LerpVec(from, to, static_cast<float>(k) / steps));
        if (at == prior) continue;
        if (m.Cells[at] & mask) return false;
        int dx = at % NavWidth - prior % NavWidth;
        if (dx && at - prior != dx && ((m.Cells[prior + dx] | m.Cells[at - dx]) & mask)) return false;
        prior = at;
    }
    return true;
}

void PlanDetour(NavMap& m, NavPath& path, Vec from, Vec goal, uint8_t mask)
{
    path.At = path.Count = 0;
    int start = NavCell(from), end = NavCell(goal);
    int count = 0, size = 0, best = 0, bestH = 0x7fffffff;
    auto push = [&](int cell, int parent, int cost)
    {
        int x = cell % NavWidth, z = cell / NavWidth;
        int dx = MaxI(x - end % NavWidth, end % NavWidth - x);
        int dz = MaxI(z - end / NavWidth, end / NavWidth - z);
        int h = MaxI(dx, dz) * 10 + MinI(dx, dz) * 4;
        int id = count++;
        m.Cells[cell] |= NavSeen;
        m.Nodes[id] = { cell, parent, cost, cost + h * 2 };
        if (h < bestH) { bestH = h; best = id; }
        int pos = size++;
        while (pos)
        {
            int up = (pos - 1) / 2;
            if (m.Nodes[m.Heap[up]].Priority <= m.Nodes[id].Priority) break;
            m.Heap[pos] = m.Heap[up];
            pos = up;
        }
        m.Heap[pos] = id;
    };
    push(start, -1, 0);
    int tolerance = (m.Cells[end] & mask) ? ((mask & NavTank) ? 50 : 10) : 0;
    while (size && count <= NavLimit - 8 && bestH > tolerance)
    {
        int id = m.Heap[0], last = m.Heap[--size], pos = 0;
        while (pos * 2 + 1 < size)
        {
            int child = pos * 2 + 1;
            if (child + 1 < size && m.Nodes[m.Heap[child + 1]].Priority < m.Nodes[m.Heap[child]].Priority) ++child;
            if (m.Nodes[last].Priority <= m.Nodes[m.Heap[child]].Priority) break;
            m.Heap[pos] = m.Heap[child];
            pos = child;
        }
        m.Heap[pos] = last;
        const NavMap::Node& n = m.Nodes[id];
        if (n.Cell < NavWidth || n.Cell >= NavWidth * (NavWidth - 1) ||
            n.Cell % NavWidth == 0 || n.Cell % NavWidth == NavWidth - 1) continue;
        for (int dz = -NavWidth; dz <= NavWidth; dz += NavWidth)
            for (int dx = -1; dx <= 1; dx++)
            {
                int next = n.Cell + dz + dx;
                if (m.Cells[next] & (mask | NavSeen)) continue;
                if (dx && dz && ((m.Cells[n.Cell + dx] | m.Cells[n.Cell + dz]) & mask)) continue;
                push(next, id, n.Cost + (dx && dz ? 14 : 10));
            }
    }
    for (int i = 0; i < count; i++) m.Cells[m.Nodes[i].Cell] &= ~NavSeen;
    int remaining = 0;
    for (int id = best; id > 0; id = m.Nodes[id].Parent) m.Heap[remaining++] = m.Nodes[id].Cell;
    while (remaining && path.Count < static_cast<int>(sizeof(path.Corners) / sizeof(Vec)))
    {
        int next = remaining - 1;
        while (next > 0 && remaining - next < 24 && NavClear(m, from, NavPos(m.Heap[next - 1]), mask)) --next;
        from = NavPos(m.Heap[next]);
        path.Corners[path.Count++] = from;
        remaining = next;
    }
}

Vec Approach(FpsState& s, NavPath& path, Vec from, Vec goal, float dt, uint8_t mask, const Tank* driver = nullptr)
{
    if (!s.Navigation) return goal;
    if (DistanceXZ(path.Goal, goal) > 0.1f) { path.Goal = goal; path.Count = path.At = 0; path.Probe = 0; }
    path.Probe -= dt;
    while (path.At < path.Count)
    {
        float distance = DistanceXZ(from, path.Corners[path.At]);
        if (distance >= (driver ? 0.65f : 0.38f) &&
            (driver || distance > 1.4f || path.At + 1 == path.Count ||
             !NavClear(*s.Navigation, from, path.Corners[path.At + 1], mask | NavTraffic))) break;
        ++path.At;
        path.Probe = 0;
    }
    if (path.Probe <= 0)
    {
        path.Probe = 0.22f;
        NavMap& m = *s.Navigation;
        if (driver) MarkTraffic(s, driver);
        mask |= NavTraffic;
        Vec to = path.At < path.Count ? path.Corners[path.At] : goal;
        float gap = DistanceXZ(from, to);
        if (gap > 1.0f && !NavClear(m, from, LerpVec(from, to, Min(1, 10.0f / gap)), mask))
            PlanDetour(m, path, from, goal, mask);
        if (driver) ClearTraffic(m);
    }
    return path.At < path.Count ? path.Corners[path.At] : goal;
}
