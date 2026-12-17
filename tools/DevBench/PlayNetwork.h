

struct UdpApi
{
    decltype(&::WSAStartup) Startup;
    decltype(&::WSACleanup) Cleanup;
    decltype(&::socket) Socket;
    decltype(&::closesocket) Close;
    decltype(&::bind) Bind;
    decltype(&::connect) Connect;
    decltype(&::getsockname) Name;
    decltype(&::ioctlsocket) Ioctl;
    decltype(&::send) Send;
    decltype(&::recv) Receive;

    bool Load(HMODULE m)
    {
        return m && Resolve(m,"WSAStartup",Startup) && Resolve(m,"WSACleanup",Cleanup)
            && Resolve(m,"socket",Socket) && Resolve(m,"closesocket",Close) && Resolve(m,"bind",Bind)
            && Resolve(m,"connect",Connect) && Resolve(m,"getsockname",Name) && Resolve(m,"ioctlsocket",Ioctl)
            && Resolve(m,"send",Send) && Resolve(m,"recv",Receive);
    }

    bool Endpoint(SOCKET& socket, sockaddr_in& addr)
    {
        socket = Socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
        if (socket == INVALID_SOCKET) return false;
        addr.sin_family = AF_INET;
        addr.sin_addr.S_un.S_un_b.s_b1 = 127;
        addr.sin_addr.S_un.S_un_b.s_b4 = 1;
        int size = sizeof(addr);
        u_long nonblocking = 1;
        return Bind(socket, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) == 0
            && Name(socket, reinterpret_cast<sockaddr*>(&addr), &size) == 0
            && Ioctl(socket, FIONBIO, &nonblocking) == 0;
    }
};

void SimulateLink(Bench& b, UdpApi& api, SOCKET client, SOCKET server)
{
    LocalLink& link = b.Link;
    LARGE_INTEGER clock;
    QueryPerformanceFrequency(&clock);
    int64_t hz = clock.QuadPart, next = 0;
    Random jitter = { 0x3917005 };
    struct Pending { int64_t Due; PlaySnapshot Frame; };
    Pending pending[8] = {};
    PlayCommand state = {};
    PlaySnapshot frame = {};
    int sequence = 0, lastReceived = 0;
    while (!__atomic_load_n(&b.EngineStop, __ATOMIC_ACQUIRE))
    {
        if (!__atomic_load_n(&link.Active, __ATOMIC_ACQUIRE))
        {
            for (Pending& p : pending) p.Due = 0;
            lastReceived = sequence;
            next = 0;
            Sleep(32);
            continue;
        }
        int64_t now = Qpc();
        if (now >= next)
        {
            if (!__atomic_exchange_n(&link.Locked, 1, __ATOMIC_ACQUIRE))
            {
                state = link.Command;
                frame = link.Snapshot;
                __atomic_store_n(&link.Locked, 0, __ATOMIC_RELEASE);
            }
            state.Sequence = ++sequence;
            state.Sent = now;
            if (api.Send(client, reinterpret_cast<const char*>(&state), sizeof(state), 0) == sizeof(state))
                __atomic_add_fetch(&link.Uploads, 1, __ATOMIC_RELEASE);
            next = now + hz / 60;
        }
        PlayCommand command;
        for (int i = 0; i < 4 && api.Receive(server, reinterpret_cast<char*>(&command), sizeof(command), 0) == sizeof(command); i++)
        {
            if (command.Sequence <= lastReceived || command.Sequence > sequence) continue;
            Pending& p = pending[command.Sequence & 7];
            p.Frame = frame;
            p.Frame.Sent = command.Sent;
            p.Frame.Sequence = command.Sequence;
            p.Due = now + hz * (24 + jitter.Next() % 13) / 1000;
        }
        for (Pending& p : pending)
        {
            if (!p.Due || now < p.Due) continue;
            api.Send(server, reinterpret_cast<const char*>(&p.Frame), sizeof(p.Frame), 0);
            p.Due = 0;
        }
        PlaySnapshot reply;
        for (int i = 0; i < 4 && api.Receive(client, reinterpret_cast<char*>(&reply), sizeof(reply), 0) == sizeof(reply); i++)
        {
            if (reply.Sequence <= lastReceived || reply.Sequence > sequence || reply.Sent > now) continue;
            lastReceived = reply.Sequence;
            __atomic_store_n(&link.Rtt, static_cast<long>((Qpc() - reply.Sent) * 1000 / hz), __ATOMIC_RELEASE);
            __atomic_add_fetch(&link.Downloads, 1, __ATOMIC_RELEASE);
        }
        Sleep(3);
    }
}

DWORD WINAPI NetworkMain(LPVOID parameter)
{
    Bench& b = *static_cast<Bench*>(parameter);
    HMODULE dll = LoadSystem(L"ws2_32.dll");
    UdpApi api = {};
    WSADATA data = {};
    bool started = api.Load(dll) && api.Startup(MAKEWORD(2, 2), &data) == 0;
    SOCKET client = INVALID_SOCKET, server = INVALID_SOCKET;
    sockaddr_in a = {}, z = {};
    if (started && api.Endpoint(client, a) && api.Endpoint(server, z)
        && api.Connect(client, reinterpret_cast<sockaddr*>(&z), sizeof(z)) == 0
        && api.Connect(server, reinterpret_cast<sockaddr*>(&a), sizeof(a)) == 0)
        SimulateLink(b, api, client, server);
    else __atomic_store_n(&b.Link.Failed, 1, __ATOMIC_RELEASE);
    if (client != INVALID_SOCKET) api.Close(client);
    if (server != INVALID_SOCKET) api.Close(server);
    if (started) api.Cleanup();
    if (dll) FreeLibrary(dll);
    return 0;
}
