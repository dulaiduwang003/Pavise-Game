const int LabelRow = 52;

enum Caption
{
    Sprint, Sliding, WarmUp, AudioMissing, MenuTitle, MenuMove, MenuFight, MenuSkill, MenuOther, MenuPad, MenuPad2, MenuHint,
    Reloading, LeftLean, RightLean, StartPrompt, Ducking, Proning, TakeSupply, SupplyFull, GotSupply, OutOfAmmo, SkillBomb, SkillJet, MapTitle,
    Victory, TimeUp, StoryDone, ResultKills, ResultDeaths, ResultStreak, ResultFps, ResultLatency, GameName, Deploying, MatchRule, KilledByLabel,
    RedSoldier, BlastDeath, SelfDeath, TankDeath,
    WeaponRifleName, WeaponScarName, WeaponShotgunName, WeaponLmgName, WeaponEmName,
    ObjectivesDone, MenuStart, MenuSettings,
    MenuHelp, MenuQuit, MenuResume, MenuMain, MenuAgain, MenuBack, SetDisplay, SetFull, SetWindow, SetMouse, SetVolume, SetRotorVolume, SetFootVolume, FrontHint, PausedTitle,
    MenuOtherFull, PaviseWord, PadNoneText, PadXboxText, PadSonyText, IntroLine, DangerNear, MissionHeader,
    WarnLanes, WarnAcid, WarnRings, WarnOutside, WarnInside, WarnLeap, WarnDrowned, BossOpening,
    MissingCrew, CrewHint, CrewPump, CrewPlant, CrewLab, CrewVault, RecordPump, RecordPlant, RecordLab, RecordVault,
    FinalList, FinalLost, MissionTime,
    CineSkipHint, TankBoardHint, TankHudTitle, TankCannonReady, TankCannonLoad, TankArmorLabel, ThermiteTag, GotWeapon,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    Slash, Percent, KeyG, KeyV, Point, Dash, Meters, CaptionCount
};

int GameLanguage()
{
    wchar_t code[12] = {};
    DWORD n = GetEnvironmentVariableW(L"PAVISE_BENCH_LANG", code, 12);
    if (n == 0 || n >= 12) return 0;
    if (lstrcmpiW(code,L"en") == 0) return 1;
    if (lstrcmpiW(code,L"pt-BR") == 0) return 2;
    if (lstrcmpiW(code,L"zh-TW") == 0) return 3;
    return 0;
}

const wchar_t* GameTitle(int language)
{
    static const wchar_t* titles[] = {
        L"四角州行动    ·    点击开始    /    M 地图    /    Tab 暂停    /    Esc 退出",
        L"Four Corners    ·    Click to play    /    M Map    /    Tab Pause    /    Esc Exit",
        L"Quatro Cantos    ·    Clique para jogar    /    M Mapa    /    Tab Pausar    /    Esc Sair",
        L"四角州行動    ·    點擊開始    /    M 地圖    /    Tab 暫停    /    Esc 離開"
    };
    return titles[language];
}

const wchar_t* CaptionText(int id, int language)
{
    static const wchar_t* captions[][4] = {
        {L"冲刺中", L"SPRINT", L"CORRIDA", L"衝刺中"},
        {L"滑铲", L"SLIDE", L"DESLIZE", L"滑鏟"},
        {L"正在预热", L"WARM UP", L"AQUECIMENTO", L"正在暖機"},
        {L"音频不可用", L"AUDIO UNAVAILABLE", L"ÁUDIO INDISPONÍVEL", L"音訊無法使用"},
        {L"菜单    ·    Tab 关闭", L"MENU    ·    TAB TO CLOSE", L"MENU    ·    TAB FECHA", L"選單    ·    Tab 關閉"},
        {L"WASD 移动    Shift 冲刺    空格 跳    C 蹲下 / 冲刺中滑铲    Z 趴下    Q/E 探头",
         L"WASD Move    Shift Sprint    Space Jump    C Crouch / Slide    Z Prone    Q/E Lean",
         L"WASD Mover    Shift Correr    Espaço Pular    C Agachar / Deslizar    Z Deitar    Q/E Inclinar",
         L"WASD 移動    Shift 衝刺    空白 跳    C 蹲下 / 衝刺中滑鏟    Z 趴下    Q/E 探頭"},
        {L"左键 开火    右键 瞄准    R 换弹    1–5 或滚轮 切换已解锁武器",
         L"Left Fire    Right Aim    R Reload    1–5 or Wheel  Switch Weapons",
         L"Esquerdo Atirar    Direito Mirar    R Recarregar    1–5 ou Roda  Armas",
         L"左鍵 開火    右鍵 瞄準    R 換彈    1–5 或滾輪 切換已解鎖武器"},
        {L"G 磁吸/铝热炸弹（按住蓄力，松开投掷）    V 推进    H 急救针", L"G Mag/Thermite bomb (hold, release)    V Thruster    H Stim", L"G Bomba magnética (segure e solte)    V Propulsor    H Estimulante", L"G 磁吸/鋁熱炸彈（按住蓄力，放開投擲）    V 推進    H 急救針"},
        {L"F 互动（马库斯补给，驾驶载具）    M 地图    Esc 退出", L"F Interact (Marcus resupply, vehicles)    M Map    Esc Quit", L"F Usar (suprimentos com Marcus, veículos)    M Mapa    Esc Sair", L"F 互動（馬庫斯補給，駕駛載具）    M 地圖    Esc 退出"},
        {L"手柄    左摇杆 移动 按下冲刺    右摇杆 视角 按下 F    RT 开火    LT 瞄准",
         L"Pad    LS Move, click Sprint    RS Look, click F    RT Fire    LT Aim",
         L"Controle    LS Mover, Correr    RS Olhar, F    RT Atirar    LT Mirar",
         L"手把    左搖桿 移動 按下衝刺    右搖桿 視角 按下 F    RT 開火    LT 瞄準"},
        {L"A 跳    B 蹲    X 换弹    Y 换枪    LB 磁吸    RB 推进    十字键 上急救 下趴下 左右探头", L"A Jump    B Crouch    X Reload    Y Weapon    LB Mag bomb    RB Thruster    D-pad Up Stim / Down Prone / Lean", L"A Pular    B Agachar    X Recarga    Y Arma    LB Bomba    RB Propulsor    Direcional Cima Estimulante / Baixo Deitar / Inclinar", L"A 跳    B 蹲    X 換彈    Y 換槍    LB 磁吸    RB 推進    十字鍵 上急救 下趴下 左右探頭"},
        {L"Tab  菜单", L"Tab  Menu", L"Tab  Menu", L"Tab  選單"},
        {L"换弹中", L"RELOADING", L"RECARREGANDO", L"換彈中"},
        {L"左探头", L"LEAN LEFT", L"À ESQUERDA", L"向左探頭"},
        {L"右探头", L"LEAN RIGHT", L"À DIREITA", L"向右探頭"},
        {L"点击画面继续", L"CLICK TO PLAY", L"CLIQUE PARA JOGAR", L"點擊畫面繼續"},
        {L"蹲下", L"CROUCH", L"AGACHADO", L"蹲下"},
        {L"趴下", L"PRONE", L"DEITADO", L"趴下"},
        {L"F    找马库斯补充弹药", L"F    RESUPPLY FROM MARCUS", L"F    REABASTECER COM MARCUS", L"F    找馬庫斯補充彈藥"},
        {L"备弹已满", L"AMMO FULL", L"MUNIÇÃO CHEIA", L"備彈已滿"},
        {L"补给完成", L"RESUPPLIED", L"REABASTECIDO", L"補給完成"},
        {L"弹药用尽  ·  找马库斯补给", L"EMPTY  /  GET AMMO FROM MARCUS", L"SEM MUNIÇÃO  /  PEÇA AO MARCUS", L"彈藥用盡  ·  找馬庫斯補給"},
        {L"磁吸炸弹", L"MAG BOMB", L"BOMBA MAGNÉTICA", L"磁吸炸彈"},
        {L"推进背包", L"THRUSTER", L"PROPULSOR", L"推進背包"},
        {L"地图    ·    M 关闭", L"MAP    ·    M CLOSE", L"MAPA    ·    M FECHAR", L"地圖    ·    M 關閉"},
        {L"胜利", L"VICTORY", L"VITÓRIA", L"勝利"},
        {L"时间到", L"TIME UP", L"TEMPO ESGOTADO", L"時間到"},
        {L"完成全部任务", L"ALL OBJECTIVES COMPLETE", L"TODOS OS OBJETIVOS CONCLUÍDOS", L"完成全部任務"},
        {L"击杀", L"KILLS", L"ABATES", L"擊殺"},
        {L"死亡", L"DEATHS", L"MORTES", L"死亡"},
        {L"最高连杀", L"BEST STREAK", L"MELHOR SEQUÊNCIA", L"最高連殺"},
        {L"平均帧率", L"AVERAGE FPS", L"FPS MÉDIO", L"平均幀率"},
        {L"平均输入延迟  ms", L"AVG INPUT LATENCY  ms", L"LATÊNCIA MÉDIA  ms", L"平均輸入延遲  ms"},
        {L"四角州行动", L"FOUR CORNERS", L"QUATRO CANTOS", L"四角州行動"},
        {L"正在登岛", L"HEADING TO THE ISLAND", L"A CAMINHO DA ILHA", L"正在登島"},
        {L"队友正在救援   返回任务集结点", L"Squad rescue   Returning to the rally point", L"Resgate   Voltando ao ponto de encontro", L"隊友正在救援   返回任務集結點"},
        {L"击杀你的是", L"KILLED BY", L"ABATIDO POR", L"擊殺你的是"},
        {L"铁脊佣兵", L"IRONRIDGE MERCENARY", L"MERCENÁRIO IRONRIDGE", L"鐵脊傭兵"},
        {L"爆炸", L"EXPLOSION", L"EXPLOSÃO", L"爆炸"},
        {L"你自己的爆炸", L"YOUR OWN BLAST", L"SUA PRÓPRIA EXPLOSÃO", L"你自己的爆炸"},
        {L"铁脊坦克", L"IRONRIDGE TANK", L"TANQUE IRONRIDGE", L"鐵脊坦克"},
        {L"HK416 突击步枪", L"HK416 ASSAULT", L"HK416 ASSALTO", L"HK416 突擊步槍"},
        {L"SCAR-H  4× 射手步枪", L"SCAR-H  4× DMR", L"SCAR-H  4× DMR", L"SCAR-H  4× 射手步槍"},
        {L"M870 战术霰弹枪", L"M870 SHOTGUN", L"M870 ESCOPETA", L"M870 戰術霰彈槍"},
        {L"M249 班用轻机枪", L"M249 SAW LMG", L"M249 METRALHADORA", L"M249 班用輕機槍"},
        {L"HELIX 电磁穿甲枪", L"HELIX EM-RAIL", L"HELIX EM-RAIL", L"HELIX 電磁穿甲槍"},
        {L"完成任务", L"OBJECTIVES", L"OBJETIVOS", L"完成任務"},
        {L"开始游戏", L"START GAME", L"JOGAR", L"開始遊戲"},
        {L"设置", L"SETTINGS", L"OPÇÕES", L"設定"},
        {L"操作说明", L"CONTROLS", L"CONTROLES", L"操作說明"},
        {L"退出游戏", L"QUIT", L"SAIR", L"離開遊戲"},
        {L"继续游戏", L"RESUME", L"CONTINUAR", L"繼續遊戲"},
        {L"返回主菜单", L"MAIN MENU", L"MENU PRINCIPAL", L"返回主選單"},
        {L"再来一局", L"PLAY AGAIN", L"JOGAR DE NOVO", L"再來一局"},
        {L"返回", L"BACK", L"VOLTAR", L"返回"},
        {L"显示模式", L"DISPLAY", L"TELA", L"顯示模式"},
        {L"全屏", L"FULLSCREEN", L"TELA CHEIA", L"全螢幕"},
        {L"窗口", L"WINDOWED", L"JANELA", L"視窗"},
        {L"鼠标灵敏度", L"MOUSE SENSITIVITY", L"SENSIBILIDADE", L"滑鼠靈敏度"},
        {L"主音量", L"MASTER VOLUME", L"VOLUME GERAL", L"主音量"},
        {L"直升机音量", L"HELICOPTER", L"HELICÓPTERO", L"直升機音量"},
        {L"脚步音量", L"FOOTSTEPS", L"PASSOS", L"腳步音量"},
        {L"W/S 选择    A/D 调整    Enter 确认    Esc 返回    F11 全屏    手柄 A 确认  B 返回",
         L"W/S SELECT    A/D ADJUST    ENTER CONFIRM    ESC BACK    F11 FULLSCREEN    PAD A / B",
         L"W/S ESCOLHER    A/D AJUSTAR    ENTER CONFIRMA    ESC VOLTA    F11 TELA CHEIA    CONTROLE A / B",
         L"W/S 選擇    A/D 調整    Enter 確認    Esc 返回    F11 全螢幕    手把 A 確認  B 返回"},
        {L"已暂停", L"PAUSED", L"PAUSADO", L"已暫停"},
        {L"F 互动（马库斯补给）    M 地图    Tab 操作    Esc 暂停    F11 全屏", L"F Interact (Marcus resupply)    M Map    Tab Controls    Esc Pause    F11 Fullscreen", L"F Usar (suprimentos com Marcus)    M Mapa    Tab Controles    Esc Pausa    F11 Tela cheia", L"F 互動（馬庫斯補給）    M 地圖    Tab 操作    Esc 暫停    F11 全螢幕"},
        {L"Pavise", L"Pavise", L"Pavise", L"Pavise"},
        {L"手柄检测    未检测到手柄", L"GAMEPAD    NONE DETECTED", L"CONTROLE    NÃO DETECTADO", L"手把偵測    未偵測到手把"},
        {L"手柄检测    已连接 Xbox 类手柄", L"GAMEPAD    XBOX-STYLE CONNECTED", L"CONTROLE    TIPO XBOX CONECTADO", L"手把偵測    已連接 Xbox 類手把"},
        {L"手柄检测    已连接 PlayStation 类手柄", L"GAMEPAD    PLAYSTATION-STYLE CONNECTED", L"CONTROLE    TIPO PLAYSTATION CONECTADO", L"手把偵測    已連接 PlayStation 類手把"},
        {L"黑礁岛  ·  先锋小队机降突袭", L"BLACK REEF ISLAND  ·  VANGUARD INSERTION", L"RECIFE NEGRO  ·  INSERÇÃO VANGUARD", L"黑礁島  ·  先鋒小隊機降突襲"},
        {L"附近有爆炸物    ·    快离开", L"EXPLOSIVE NEARBY    ·    MOVE AWAY", L"EXPLOSIVO PRÓXIMO    ·    AFASTE-SE", L"附近有爆炸物    ·    快離開"},
        {L"当前任务", L"OBJECTIVE", L"OBJETIVO", L"當前任務"},
        {L"地面冲击   移到蓝色通道", L"Shock lanes   Move to blue", L"Impacto   Vá para a faixa azul", L"地面衝擊   移到藍色通道"},
        {L"酸液将落下   离开黄绿色圆圈", L"Acid rain   Leave the lime circles", L"Chuva ácida   Saia dos círculos verdes", L"酸液將落下   離開黃綠色圓圈"},
        {L"两次冲击   看准波纹起跳", L"Two shockwaves   Jump over each wave", L"Duas ondas   Pule sobre cada uma", L"兩次衝擊   看準波紋起跳"},
        {L"内圈过载   退到蓝圈", L"Core overload   Move out to blue", L"Sobrecarga central   Recue até o azul", L"內圈過載   退到藍圈"},
        {L"外圈过载   靠近蓝色中心", L"Outer overload   Move into the blue core", L"Sobrecarga externa   Entre no centro azul", L"外圈過載   靠近藍色中心"},
        {L"重装扑击锁定   机动离开红圈", L"Siege leap locked   Evade the red circle", L"Salto pesado   Saia do círculo vermelho", L"重裝撲擊鎖定   機動離開紅圈"},
        {L"涡轮潮汐放电   退向蓝色安全环", L"Turbine surge   Move to blue safe ring", L"Descarga da turbina   Vá ao anel azul", L"渦輪潮汐放電   退向藍色安全環"},
        {L"破绽暴露   伤害提高 25%", L"Armor broken   25% bonus damage", L"Brecha   25% de dano extra", L"破綻暴露   傷害提高 25%"},
        {L"主线档案   13号信号失踪名单", L"Dossier   Signal 13 Missing Crew", L"Dossiê   Desaparecidos do Sinal 13", L"主線檔案   13號訊號失蹤名單"},
        {L"按主线指引进入紫圈取证核实身份", L"Follow the violet markers to recover Signal 13 evidence.", L"Siga os sinais roxos para recuperar provas.", L"按主線指引進入紫圈取證核實身分"},
        {L"地下泵站   西南配电档案室", L"Pump facility   SW substation archive", L"Estação   Arquivo da subestação SO", L"地下泵站   西南配電檔案室"},
        {L"深山基地   山腹主培养厅东廊", L"Mountain base   Inner culture hall east", L"Base da montanha   Ala leste interna", L"深山基地   山腹主培養廳東廊"},
        {L"静默之翼   地下拘留区西厅", L"Silent Wing   Detention block west", L"Ala Silenciosa   Bloco de detenção oeste", L"靜默之翼   地下拘留區西廳"},
        {L"零号圣殿   深渊反应堆西侧", L"Zero Sanctuary   West of reactor core", L"Santuário Zero   Oeste do reator", L"零號聖殿   深淵反應堆西側"},
        {L"泵站值班表   末班车开走时，弗兰克工头和十二名工人还被锁在井下。", L"Shift log   Foreman Frank and twelve workers were locked below when the last bus left.", L"Turno   O mestre Frank e doze operários ficaram presos no poço quando o ônibus partiu.", L"泵站值班表   末班車開走時，弗蘭克工頭和十二名工人還被鎖在井下。"},
        {L"深山冷链运单   同一晚，默瑟博士将十二名活人登记为深环特种冷藏货物。", L"Manifest   That night, Dr. Mercer logged twelve living workers as DeepRing cryo-freight.", L"Manifesto   Naquela noite, o Dr. Mercer registrou doze trabalhadores como carga criogênica.", L"深山冷鏈運單   同一晚，默瑟博士將十二名活人登記為深環特種冷藏貨物。"},
        {L"艾琳娜护士袖口   他们剪掉了腕带。我把十二个人的名字一针针缝进了袖口。", L"Elena's cuff   They cut off the wristbands. I stitched all twelve names into my sleeve.", L"Punho de Elena   Cortaram as pulseiras. Bordei os doze nomes na minha manga.", L"艾琳娜護士袖口   他們剪掉了腕帶。我把十二個人的名字一針針縫進了袖口。"},
        {L"圣殿求救录音   我是艾琳娜·罗素。只要还有人记得我们的名字，别关掉13号求救信号。", L"SOS tape   This is Elena Russo. While anyone remembers our names, keep Signal 13 alive.", L"Gravação SOS   Aqui é Elena Russo. Enquanto lembrarem nossos nomes, mantenham o Sinal 13.", L"聖殿求救錄音   我是艾琳娜·羅素。只要還有人記得我們的名字，別關掉13號求救訊號。"},
        {L"黎明时，疯狗与科尔在公共频道公布了黑幕与十二个名字。大陆海岸有人回应了。", L"At dawn, Mad Dog and Cole broadcast the cover-up and twelve names. Someone onshore answered.", L"Ao amanhecer, Mad Dog e Cole transmitiram a verdade e os doze nomes. Alguém em terra respondeu.", L"黎明時，瘋狗與科爾在公共頻道公布了黑幕與十二個名字。大陸海岸有人回應了。"},
        {L"带回的证据残缺不全。瑞克的直升机飞入风暴后，深井下的13号求救信号又响了。", L"The dossier was incomplete. As Rick's chopper vanished into the storm, Signal 13 pulsed again.", L"O dossiê ficou incompleto. Quando o helicóptero de Rick partiu, o Sinal 13 voltou a soar.", L"帶回的證據殘缺不全。瑞克的直升機飛入風暴後，深井下的13號求救訊號又響了。"},
        {L"战役用时", L"Campaign time", L"Tempo de campanha", L"戰役用時"},
        {L"空格  跳过过场动画", L"SPACE  SKIP CUTSCENE", L"ESPAÇO  PULAR CENA", L"空白鍵  跳過過場動畫"},
        {L"F    驾驶 M1A3“先锋号”主战坦克", L"F    BOARD M1A3 VANGUARD BATTLE TANK", L"F    PILOTAR TANQUE M1A3 VANGUARD", L"F    駕駛 M1A3「先鋒號」主戰坦克"},
        {L"M1A3 主战坦克  ·  WASD 驾驶转向   左键 120mm主炮   空格 同轴重机枪   右键 火控观瞄", L"M1A3 MBT  ·  WASD Drive   LMB 120mm Cannon   SPACE Coax HMG   RMB Fire-Control Optic", L"M1A3 MBT  ·  WASD Dirigir   ESQ Canhão 120mm   ESPAÇO Metralhadora   DIR Mira", L"M1A3 主戰坦克  ·  WASD 駕駛轉向   左鍵 120mm主砲   空白鍵 同軸重機槍   右鍵 火控觀瞄"},
        {L"120MM 破甲高爆主炮  ·  就绪", L"120MM HEAT-MP CANNON  ·  READY", L"CANHÃO 120MM HEAT-MP  ·  PRONTO", L"120MM 破甲高爆主砲  ·  就緒"},
        {L"120MM 自动装弹机装填中...", L"120MM AUTOLOADER CYCLING...", L"CARREGADOR AUTOMÁTICO 120MM...", L"120MM 自動裝彈機裝填中..."},
        {L"M1A3 复合装甲耐久", L"M1A3 COMPOSITE ARMOR", L"BLINDAGEM COMPOSTA M1A3", L"M1A3 複合裝甲耐久"},
        {L"铝热磁吸弹", L"THERMITE", L"TERMITA", L"鋁熱磁吸彈"},
        {L"已解锁新武器与战术补给", L"NEW WEAPON & TACTICAL GEAR UNLOCKED", L"NOVA ARMA E EQUIPAMENTO DESBLOQUEADOS", L"已解鎖新武器與戰術補給"}
    };
    static_assert(sizeof(captions) / sizeof(captions[0]) == D0, "localized HUD");
    static const wchar_t* symbols[] = { L"0",L"1",L"2",L"3",L"4",L"5",L"6",L"7",L"8",L"9",L"/",L"%",L"G",L"V",L".",L"—",L"m" };
    static_assert(sizeof(symbols) / sizeof(symbols[0]) == CaptionCount - D0, "HUD symbols");
    return id < D0 ? captions[id][language] : symbols[id - D0];
}

bool BuildTextAtlas(Bench& b, int count, const wchar_t* (*text)(int, int), int32_t* widths, ID3D11ShaderResourceView** view, int rowHeight = LabelRow, int columns = 1)
{
    int maxRows = 8192 / rowHeight;
    int colWidth = 2048 / columns;
    int maxTextWidth = colWidth - 8;
    if (count > maxRows * columns) return false;
    HMODULE dll = LoadSystem(L"gdi32.dll");
    if (!dll) return false;
#define HUD_API(name) decltype(&::name) fn##name = nullptr; if (!Resolve(dll,#name,fn##name)) { FreeLibrary(dll); return false; }
    HUD_API(CreateCompatibleDC)
    HUD_API(CreateDIBSection)
    HUD_API(CreateFontW)
    HUD_API(SelectObject)
    HUD_API(SetTextColor)
    HUD_API(SetBkMode)
    HUD_API(GetTextExtentPoint32W)
    HUD_API(TextOutW)
    HUD_API(GdiFlush)
    HUD_API(DeleteObject)
    HUD_API(DeleteDC)
#undef HUD_API
    HDC dc = fnCreateCompatibleDC(nullptr);
    BITMAPINFO bmi = {};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = 2048;
    bmi.bmiHeader.biHeight = -8192;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    void* pixels = nullptr;
    HBITMAP image = fnCreateDIBSection(dc, &bmi, DIB_RGB_COLORS, &pixels, nullptr, 0);
    const wchar_t* face = b.Language == 0 ? L"Microsoft YaHei UI" : b.Language == 3 ? L"Microsoft JhengHei UI" : L"Segoe UI";
    const int heights[4] = {
        MaxI(11, rowHeight * 42 / 64),
        MaxI(10, rowHeight * 33 / 64),
        MaxI(9, rowHeight * 26 / 64),
        MaxI(8, rowHeight * 20 / 64)
    };
    HFONT fonts[4] = {};
    for (int k = 0; k < 4; k++)
        fonts[k] = fnCreateFontW(-heights[k],0,0,0,600,FALSE,FALSE,FALSE,DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,
            CLIP_DEFAULT_PRECIS,ANTIALIASED_QUALITY,DEFAULT_PITCH,face);
    bool ok = dc && image && pixels && fonts[0] && fonts[1] && fonts[2] && fonts[3];
    if (ok)
    {
        HGDIOBJ oldImage = fnSelectObject(dc, image);
        HGDIOBJ oldFont = fnSelectObject(dc, fonts[0]);
        fnSetBkMode(dc, TRANSPARENT);
        fnSetTextColor(dc, RGB(255,255,255));
        for (int i = 0; i < count; i++)
        {
            const wchar_t* word = text(i, b.Language);
            int length = lstrlenW(word);
            SIZE size = {};
            for (int k = 0; k < 4; k++)
            {
                fnSelectObject(dc, fonts[k]);
                if (!fnGetTextExtentPoint32W(dc,word,length,&size)) { ok = false; break; }
                if (size.cx <= maxTextWidth) break;
            }
            int col = columns > 1 ? (i % columns) : 0;
            int row = columns > 1 ? (i / columns) : i;
            int baseX = col * colWidth;
            if (!ok || size.cx > maxTextWidth || size.cy > rowHeight ||
                !fnTextOutW(dc, baseX + 2, row * rowHeight + (rowHeight - size.cy) / 2, word, length))
            {
                ok = false;
                break;
            }
            widths[i] = size.cx + 4;
        }
        fnGdiFlush();
        fnSelectObject(dc, oldFont);
        fnSelectObject(dc, oldImage);
        if (ok)
        {
            uint8_t* data = static_cast<uint8_t*>(pixels);
            for (int i = 0; i < 2048 * 8192; i++) data[i] = data[i * 4 + 1];
            D3D11_TEXTURE2D_DESC desc = {};
            desc.Width = 2048;
            desc.Height = 8192;
            desc.Format = DXGI_FORMAT_R8_UNORM;
            desc.Usage = D3D11_USAGE_IMMUTABLE;
            desc.MipLevels = desc.ArraySize = desc.SampleDesc.Count = 1;
            desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
            D3D11_SUBRESOURCE_DATA initial = { data, 2048, 0 };
            ID3D11Texture2D* texture = nullptr;
            ok = SUCCEEDED(b.Device->CreateTexture2D(&desc, &initial, &texture)) &&
                SUCCEEDED(b.Device->CreateShaderResourceView(texture, nullptr, view));
            SafeRelease(texture);
        }
    }
    for (HFONT each : fonts) if (each) fnDeleteObject(each);
    if (image) fnDeleteObject(image);
    if (dc) fnDeleteDC(dc);
    FreeLibrary(dll);
    return ok;
}

bool CreateCaptions(Bench& b)
{
    static_assert(CaptionCount <= (8192 / LabelRow) && CaptionCount <= sizeof(b.WordWidths) / sizeof(b.WordWidths[0]), "atlas height");
    if (!BuildTextAtlas(b, CaptionCount, CaptionText, b.WordWidths, &b.Labels, LabelRow, 1)) return false;
    if (!BuildTextAtlas(b, IslandLineCount, IslandLineText, b.LineWidths, &b.Lines, LineRow, LineColumns)) return false;
    return true;
}

float Label(Bench& b, int id, float x, float y, float h, float maxWidth,
    float r, float g, float blue, float alpha, bool center = false)
{
    if (!b.Labels || id < 0 || id >= CaptionCount || b.HudCount + 6 > b.HudCapacity) return x;
    float w = Min(maxWidth, h * b.WordWidths[id] * b.Height / (static_cast<float>(LabelRow) * b.Width));
    if (center) x -= w * 0.5f;
    float u = static_cast<float>(b.WordWidths[id]);
    float top = static_cast<float>(id * LabelRow * 2048 + 1), bottom = top + (LabelRow - 1) * 2048;
    FxQuad(b.HudVertices + b.HudCount, V(x, y - h, bottom), V(x+w, y - h, bottom+u),
        V(x+w, y, top+u), V(x, y, top), r, g, blue, alpha);
    b.HudCount += 6;
    return x + w;
}

float LineLabel(Bench& b, int id, float x, float y, float h, float maxWidth, float r, float g, float blue, float alpha, bool center = false)
{
    if (!b.Lines || id < 0 || id >= IslandLineCount || b.HudCount + 6 > b.HudCapacity) return x;
    float w = Min(maxWidth, h * b.LineWidths[id] * b.Height / (static_cast<float>(LineRow) * b.Width));
    if (center) x -= w * 0.5f;
    float u = static_cast<float>(b.LineWidths[id]);
    int col = id % LineColumns, row = id / LineColumns;
    int baseU = col * (2048 / LineColumns);
    float top = -static_cast<float>(row * LineRow * 2048 + baseU + 1), bottom = top - (LineRow - 1) * 2048;
    FxQuad(b.HudVertices + b.HudCount, V(x, y - h, bottom), V(x+w, y - h, bottom-u),
        V(x+w, y, top-u), V(x, y, top), r, g, blue, alpha);
    b.HudCount += 6;
    return x + w;
}
