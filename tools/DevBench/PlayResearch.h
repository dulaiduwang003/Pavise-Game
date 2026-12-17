enum ResearchMode { ScanRecords, CarryPart, EscortCart, GuardSite };
const int LabModes[LabOrders] = {
    ScanRecords, EscortCart, GuardSite, ScanRecords, CarryPart, GuardSite
};

Vec ResearchCell(int wing, int cell)
{
    return Add(WardCenters[wing], V((cell % 3 - 1) * 32.0f, 0.05f, (cell / 3 - 1) * 32.0f));
}

int ResearchWing(Vec p)
{
    for (int w = 0; w < LabWingCount; ++w)
        if (Abs(p.X - WardCenters[w].X) <= 48 && Abs(p.Z - WardCenters[w].Z) <= 48) return w;
    return -1;
}

Vec ResearchGoal(const FpsState& s, const StoryStep& st)
{
    int wing = ClampI(st.Arg, 0, LabWingCount - 1), mode = LabModes[wing];
    int stage = MinI(LabLegs - 1, s.LabStage);
    const int tracks[6][7] = {
        {2,1,0,3,6,7,8}, {8,5,4,7,6,3,0}, {2,5,8,7,4,3,6},
        {0,3,4,1,2,5,8}, {6,3,0,1,4,5,2}, {8,7,6,3,0,1,2}
    };
    const int* path = tracks[wing];
    if (mode == EscortCart)
    {
        float t = Clamp(s.LabTime / LabSeconds, 0, 1) * 2;
        int edge = t >= 1 ? 1 : 0;
        int from = stage * 2 + edge;
        return LerpVec(ResearchCell(wing, path[from]), ResearchCell(wing, path[from + 1]), t - edge);
    }
    if (mode == CarryPart)
        return ResearchCell(wing, path[stage * 2 + (s.LabSwitches ? 2 : 0)]);
    if (mode == GuardSite)
        return ResearchCell(wing, stage == 1 ? 4 : path[stage == 0 ? 5 : 1]);
    return ResearchCell(wing, path[6 - stage * 2]);
}

Vec ResearchGuide(const Bench& b, const StoryStep& st)
{
    Vec feet = b.Player.Feet;
    int here = ResearchWing(feet), wing = ClampI(st.Arg, 0, LabWingCount - 1);
    if (here < 0) return V(feet.X > -29 ? -32.0f : -73.0f, LabFloor, feet.Z > 252 ? 273.0f : 225.0f);
    if (here == wing) return ResearchGoal(*b.Fps, st);
    int dir = (wing - here + 6) % 6 <= 3 ? 1 : -1;
    Vec next = WardCenters[(here + dir + 6) % 6];
    return LerpVec(WardCenters[here], next, 0.55f);
}

int ResearchHint(const Bench& b, const StoryStep& st)
{
    auto& s = *b.Fps;
    int wing = ClampI(st.Arg, 0, LabWingCount - 1);
    if (ResearchWing(b.Player.Feet) != wing) return OLabGateWest;
    int mode = LabModes[wing];
    if (mode == EscortCart) return OLabCart;
    if (mode == GuardSite) return OLabHold;
    if (mode == CarryPart && s.LabSwitches == 1) return OLabLinkEnd;
    if (s.LabActive) return mode == ScanRecords && DistanceXZ(b.Player.Feet, ResearchGoal(s, st)) > 17 ? OAreaReturn : OLabSecure;
    return mode == CarryPart ? OLabLink : OLabScan;
}

void UpdateResearch(Bench& b, const StoryStep& st)
{
    FpsState& s = *b.Fps;
    int wing = ClampI(st.Arg, 0, LabWingCount - 1), mode = LabModes[wing];
    Vec feet = b.Player.Feet, at = ResearchGoal(s, st);
    if (s.LabStage >= LabLegs || ResearchWing(feet) != wing || Abs(feet.Y - LabFloor) > 2.7f) return;
    float d = DistanceXZ(feet, at);
    bool mobile = mode == EscortCart || mode == GuardSite;
    bool nearby = d < (mode == EscortCart ? 8.5f : 10.0f);
    if (mobile && !nearby) return;
    bool wasActive = s.LabActive;
    if (mobile) s.LabActive = true;
    else if (d < 3.3f && b.Player.Keys.Use && s.LabSwitches < (mode == CarryPart ? 2 : 1) &&
        ClearSegment(s, Add(feet, V(0, 1, 0)), Add(at, V(0, 1, 0))))
    {
        b.Player.Keys.Use = false;
        ++s.LabSwitches;
        s.LabActive = true;
        Emit(b.Sounds, Click, 0.16f);
    }
    if (!s.LabActive) return;
    if (!wasActive)
    {
        int wave = s.LabStage + 1;
        s.StepSpawned += ReleaseGroup(b, 200 + wing, wave);
    }
    if (mode == ScanRecords && d > 17) return;
    s.LabTime = Min(LabSeconds, s.LabTime + b.Dt);
    if (s.LabTime < LabSeconds || (mode == CarryPart && s.LabSwitches < 2)) return;
    ++s.LabStage;
    s.LabTime = 0;
    s.LabActive = false;
    s.LabSwitches = 0;
    if (s.LabStage < LabLegs) Emit(b.Sounds, Ding, 0.22f);
}

void DrawResearch(Bench& b, const StoryStep& st)
{
    FpsState& s = *b.Fps;
    int wing = ClampI(st.Arg, 0, LabWingCount - 1);
    Vec p = ResearchGuide(b, st);
    int here = ResearchWing(b.Player.Feet);
    bool local = here == wing;
    int mode = LabModes[wing];
    Vec cyan = V(0.12f, 0.86f, 1), amber = V(1, 0.62f, 0.13f);
    Vec c = local && (mode == ScanRecords || mode == CarryPart) && !s.LabSwitches ? amber : cyan;
    float radius = !local ? 2.5f : mode == EscortCart ? 8.5f : mode == GuardSite ? 10 :
        mode == ScanRecords && s.LabActive ? 17 : 3.3f;
    DrawGroundRing(b, p, radius, s.LabTime / LabSeconds, c);
    FrameLight(b, Add(p, V(0, 2.4f, 0)), 9, c.X, c.Y, c.Z, 3.2f);
    if (here == 1 && b.Rng.Unit() < b.Dt * 18.0f)
    {
        Vec mist = Add(b.Player.Feet, V(b.Rng.Range(-14, 14), b.Rng.Range(0.2f, 2.4f), b.Rng.Range(-14, 14)));
        Particle* pm = Spawn(b, ParticleSmoke, mist, V(b.Rng.Range(-0.4f, 0.4f), 0.35f, b.Rng.Range(-0.4f, 0.4f)), 0.55f, 0.82f, 1.0f, 1.8f, 3.2f);
        if (pm) pm->Drag = 0.6f;
    }
    if (here == 4 && (wing < 4 || (wing == 4 && s.LabStage < LabLegs)))
    {
        float strobe = Max(0.08f, Sin(b.Time * 9.5f));
        FrameLight(b, Add(WardCenters[4], V(0, 8.5f, 0)), 46.0f, 1.0f, 0.08f, 0.04f, 4.5f * strobe);
        FrameLight(b, Add(b.Player.Feet, V(0, 3.2f, 0)), 14.0f, 1.0f, 0.14f, 0.05f, 2.8f * strobe);
    }
    else if (here >= 0 && here < LabWingCount)
    {
        Vec wc = WardColors[here];
        FrameLight(b, Add(WardCenters[here], V(0, 9.5f, 0)), 42.0f, wc.X, wc.Y, wc.Z, 2.6f);
    }
    if (!local) return;
    auto piece = [&](float x, float y, float z, Vec dim, Vec tint, int mesh = MeshRounded, float glow = 0.0f) {
        DrawItem* d = Dynamic(b, Place(Add(p, V(x, y, z)), dim), tint.X, tint.Y, tint.Z, mesh);
        Glow(d, glow);
    };
    Vec dark = V(0.11f, 0.16f, 0.18f), grey = V(0.57f, 0.64f, 0.66f);
    if (mode == EscortCart)
    {
        piece(0, 0.41f, 0, V(1.64f, 0.38f, 2.25f), dark);
        for (int i = -1; i <= 1; i += 2)
        {
            for (int j = -1; j <= 1; j += 2)
                piece(i * 0.72f, 0.22f, j * 0.79f, V(0.31f, 0.43f, 0.5f), dark);
            piece(i * 0.75f, 0.62f, 0, V(0.08f, 0.12f, 1.75f), cyan, MeshCube, 1.7f);
        }
        piece(0, 0.9f, 0, V(1.26f, 0.64f, 1.93f), grey);
        piece(0, 1.31f, 0, V(1.16f, 0.21f, 1.75f), WardColors[wing], MeshRounded, 0.7f);
        piece(0, 1.45f, 0, V(0.25f, 0.12f, 0.25f), cyan, MeshCylinder, 1.9f);
    }
    else
    {
        piece(0, 0.6f, 0, V(0.92f, 1.2f, 0.76f), dark);
        piece(0, 1.32f, 0, V(1.25f, 0.53f, 0.63f), grey);
        piece(0, 1.32f, 0, V(1.1f, 0.38f, 0.65f), c, MeshCube, 0.7f);
        for (int k = 0; k < LabLegs; ++k)
            piece((k - 1) * 0.3f, 1.66f, 0, V(0.18f, 0.11f, 0.2f), k <= s.LabStage ? cyan : dark, MeshCube, 0.9f);
    }
}
