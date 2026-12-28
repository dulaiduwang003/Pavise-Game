# Pavise — guia inicial em português brasileiro

[English](README.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.zh-TW.md) · **Português brasileiro**

> Selecione **PT-BR** em **Configurações → Geral** para exibir a interface em português. A exportação do registro de diagnóstico preserva o formato original. Consulte o [README em inglês](README.md) para a documentação completa. As notas de cada versão estão na [página de lançamentos](https://github.com/dulaiduwang003/Pavise-Game/releases/latest).

O Pavise é um aplicativo gratuito e de código aberto para Windows que gerencia recursos durante jogos. De acordo com as configurações escolhidas, ele pode reduzir a competição de aplicativos em segundo plano por CPU, disco e GPU, e restaurar as alterações temporárias ao final da partida.

**Grupo 6 no QQ** · `1103525768` · [Todos os grupos QQ](https://pavise.club/en/about/)

<p align="center">
  <img src="docs/screenshots/overview-pt-BR.png" width="900" alt="Visão geral do Pavise">
</p>

## Antes de começar

- Requisitos: Windows 10 ou superior, .NET Framework 4.7.2 ou superior e privilégios de administrador. Recursos que o sistema não suporta são ignorados.
- A maioria das funções é aplicada durante a partida e restaurada ao sair. As opções persistentes são identificadas separadamente; algumas exigem reinicialização. Arquivos excluídos e caches apagados não são restaurados.
- Evite usar o Pavise junto com outras ferramentas que alteram prioridade ou afinidade de processos: elas podem sobrescrever as configurações umas das outras.
- Dependendo das funções selecionadas, o aplicativo pode alterar serviços, configurações de energia e valores do Registro. Confira as opções antes de ativá-las.
- Os resultados variam conforme o jogo, o hardware, os drivers e a atividade em segundo plano.

## Instalação e uso

1. Baixe a versão no [site oficial](https://pavise.club/en/changelog/#latest) ou na [página de lançamentos do GitHub](https://github.com/dulaiduwang003/Pavise-Game/releases/latest). Extraia todos os arquivos do ZIP em uma pasta permanente.
2. Execute o programa como administrador e adicione o arquivo executável do jogo à biblioteca.
3. Revise a lista de aplicativos protegidos (*whitelist*) e as configurações do jogo. Inclua nela programas que precisam de recursos, como aplicativos de transmissão e de voz.
4. Escolha os recursos, o modo **Inteligente** ou **Competitivo** e o nível de controle de processos em segundo plano. Ative a proteção e inicie o jogo.
5. Ao terminar, confira o estado de restauração. Em **Configurações → Geral → Diagnóstico**, a aba **Alertas e erros** mostra avisos e falhas. **Informações** mostra mensagens informativas e operações bem-sucedidas. Em qualquer aba, é possível escolher onde salvar o registro de diagnóstico completo.

O modo **Inteligente** aplica o alcance completo enquanto o jogo está em primeiro plano, incluindo aplicativos com janelas. Ao sair da janela do jogo, ele libera o controle em segundo plano. O modo **Competitivo** mantém esse controle, o plano de energia, a afinidade e o agendamento de threads durante a partida, inclusive quando você muda de janela. Também mantém as pausas já ativas de serviços do Windows Update e downloads em segundo plano, além do bloqueio de manutenção automática.

## Controle em segundo plano

Ative ou desative o **Controle em segundo plano** nas configurações de estratégia. O controle comum verifica o EcoQoS, a prioridade de E/S 0 e a prioridade de página de memória 1 por processo. Na primeira aplicação por processo em cada partida, o Pavise define a prioridade de CPU como ociosa e ignora pedidos de resolução do temporizador. Alterações posteriores do aplicativo nesses dois ajustes são preservadas. Ao voltar no modo Inteligente, só são reaplicados os ajustes restaurados ao sair da janela.

Quando há processadores disponíveis para isso, o Pavise pode concentrar tarefas em segundo plano em três processadores lógicos. Também pode solicitar ao Windows um limite de leitura e gravação de 10 MiB/s por volume para cada processo elegível.

## Proteção de anti-cheats

ACE, EasyAntiCheat, BattlEye, Vanguard e os demais anti-cheats recebem apenas proteção: o Pavise não os suprime, não fixa seus núcleos e os mantém fora do controle em segundo plano.

## Recursos

| Recurso | Descrição |
| --- | --- |
| **Prioridade de desempenho** | No Ajuste avançado, cada jogo pode ativar ou desativar o recurso; com ele ativado, o jogo usa prioridade de CPU Alta a partir da próxima partida. Com o recurso ativado, o Pavise também eleva as prioridades de E/S de disco e de agendamento da GPU e mantém a QoS de alto desempenho. O Pavise verifica os valores e restaura suas alterações ao final da partida. |
| **Aumento de prioridade das threads do jogo** | Controle por jogo no Ajuste avançado da Biblioteca, ativado por padrão. O Pavise reserva uma sessão de rastreamento do Windows ao iniciar quando algum jogo pode usar o recurso. A coleta leve identifica a thread de apresentação de quadros enquanto o jogo está em primeiro plano. Com carga alta contínua em primeiro plano, o Pavise identifica mais cedo a thread de lógica principal. Até duas threads auxiliares podem passar de Normal para Acima do normal se, nas duas metades da amostra, a espera de cada uma pela CPU bloquear repetidamente as threads de lógica e de apresentação. Após uma interrupção, a coleta é retomada quando o jogo volta ao primeiro plano e permanece nele por 5 segundos. |
| **Afinidade da thread de renderização** | Controle por jogo no Ajuste avançado da Biblioteca, desativado por padrão. Ao ativar, o Pavise pede confirmação e usa as CPUs escolhidas no modo Manual. Sem uma seleção manual, escolha as CPUs primeiro. O Núcleo duplo automático foi removido porque fixar a thread de renderização em dois núcleos aumentava travamentos e reduzia o 0,1% low nos testes. Só o modo Manual permite preservar o núcleo físico inteiro. |
| **Suprimir processos da família (LoL)** | Adicione League of Legends.exe à Biblioteca e entre em uma partida para o Pavise observar a renderização. Após a ativação, os aplicativos relacionados e inicializadores elegíveis seguem as regras comuns de segundo plano durante as partidas e são restaurados ao final. A proteção do jogo, da lista de permissões e da plataforma continua valendo. |
| **Disfarce da GPU** | **Para que serve:** faz os jogos verem a GPU como o modelo escolhido. Alguns jogos, como Delta Force, escolhem o nível de shaders pelo modelo da GPU. Disfarce a GPU como um modelo mais simples, como a GTX 1050 Ti, e recompile os shaders no jogo: ele passa a usar shaders mais leves; jogadores relataram cerca de 60 fps a mais, com alguma perda de detalhes. O resultado depende de como o jogo identifica a GPU. Para voltar aos shaders originais, escolha Sem disfarce e recompile de novo. **Como usar:** na página Ambiente, escolha o modelo da GPU na lista para alterar no Windows os nomes das GPUs PCI dedicadas compatíveis. Os modelos dependem do fabricante da GPU e do tipo de dispositivo. GPUs Intel dedicadas usam nomes da NVIDIA. Notebooks e consoles portáteis usam modelos de notebook. Desktops e dispositivos de tipo desconhecido usam modelos de desktop. O cartão mostra o nome original e o nome visível de cada GPU. Todos os aplicativos veem os novos nomes. Confirme para reiniciar os drivers de vídeo ao trocar de modelo ou escolher Sem disfarce para restaurar os nomes originais. A seleção fica desativada durante a preparação ou execução de um jogo. Se a alteração estiver pendente, use Tentar novamente, exceto quando o Windows exigir a reinicialização do PC. Uma atualização do driver pode restaurar os nomes originais. |
| **Overclock da GPU** | A página Overclock fica oculta por padrão; ative Mostrar página Overclock em Configurações → Avançado. Para GPUs dedicadas NVIDIA e AMD: clocks do núcleo e da memória, tensão do núcleo, limite de energia, limite de temperatura, travamento de clock e ventoinhas (automático, velocidade fixa ou curva); nas NVIDIA também há editor da curva tensão-frequência e undervolt. Cinco perfis com nome trocam com um clique, o overclock pode ser aplicado quando o Pavise inicia e a página mostra gráficos ao vivo de clock, temperatura e energia. Se outro programa mudar os ajustes, o Pavise os restaura. Após uma reinicialização do driver ou uma saída anormal, o Pavise volta ao padrão e pausa o overclock até você confirmar que a GPU está estável; ao sair do Pavise, o padrão é restaurado. |
| **Configuração em um clique** | Na página Ambiente, escolha a predefinição Recomendado ou Extremo, confira cada ajuste e seu impacto e aplique tudo de uma vez; a última configuração pode ser desfeita. As duas ativam controle em segundo plano, prioridade de desempenho, aumento de prioridade das threads do jogo, energia gerenciada na partida, otimizações para jogos em janela, pausa do Windows Update no início da partida e todas as melhorias do sistema, e desligam o Game DVR. Recomendado usa o modo Inteligente, a ociosidade da CPU do plano de energia e o tick padrão. Extremo usa o modo Competitivo, limiar mais alto de ociosidade da CPU e tick do temporizador constante. Voltar de Extremo para Recomendado reverte esses itens. Os itens que exigem reinicialização são indicados. |
| **Tick do temporizador constante** | Interruptor na página Ambiente que grava três parâmetros de inicialização para manter o relógio do sistema em um tick constante. Exige reinicialização; desligar restaura os valores. |
| **Desempenho máximo NVIDIA** | Controle por jogo, desativado por padrão. Grava o modo de energia de desempenho máximo no perfil do driver desse jogo, vale a partir da próxima inicialização e continua após cada partida e após fechar o Pavise; só é restaurado quando você desliga a opção, remove o jogo da biblioteca, desinstala o Pavise ou redefine as configurações. |
| **Otimização encadeada OpenGL NVIDIA** | Integrada e sempre ativa. Quando o Pavise detecta que um jogo usa OpenGL da NVIDIA, ao fim da partida ativa a Otimização encadeada no perfil do driver desse jogo, valendo a partir da próxima inicialização; só é restaurada quando você remove o jogo da biblioteca, desinstala o Pavise ou redefine as configurações. Em um i9-13900K, o Xonotic com 20% de carga em segundo plano passou de cerca de 690 FPS para 745 FPS estáveis. |
| **Modo de desempenho do notebook** | Integração com Lenovo SmartFan, ASUS G-Helper e Clevo InsydeDCHU, com restauração do modo original do fabricante. |
| **Limpeza do cache de shaders** | Em Configurações → Geral, limpa os caches de shaders da NVIDIA, AMD, Intel e DirectX. Pede confirmação toda vez: depois da limpeza, cada jogo precisa recompilar os shaders, e a primeira e a segunda partida terão engasgos perceptíveis. Use só quando uma atualização de driver causar corrupção ou engasgos. |
| **Regras de processos** | A lista de permissões e as proteções ficam na página Regras de processos. |
| **Método de entrada no jogo** | Ative **Teclado americano ao entrar no jogo** em Ambiente para usar o recurso a partir da próxima partida. A opção começa desativada. O Pavise espera até 15 segundos pela janela do jogo em primeiro plano e solicita a mudança para o teclado americano de Inglês (Estados Unidos) uma vez por partida. Ao sair, restaura o método de entrada anterior se o layout aplicado pelo Pavise ainda estiver ativo. Se o layout estiver ausente, escolha **Adicionar teclado americano** no mesmo cartão. O registro de diagnóstico guarda os dois resultados. |
| **Servidor MCP** | Ative em Configurações → IA. Clientes de IA como Claude e Cursor leem via MCP o hardware, todos os recursos e as configurações atuais e os ajustam diretamente: proteção e modo, políticas, biblioteca e configurações por jogo, lista de permissões, supressão reforçada e reparos da verificação. É possível listar os processos em execução para a IA escolher o processo de renderização antes de adicionar um jogo. Escuta somente em 127.0.0.1, exige uma chave de conexão e vem desativado; escolha Agent (Claude Code, Codex, WorkBuddy e similares) ou IA na web e copie para a IA com um clique. Toda alteração pode ser desfeita desativando a opção. Redefinição de configurações, remoção de complementos, desinstalação e instalação de atualizações não ficam disponíveis. |

### Interrupções

A página Interrupções do dispositivo fica oculta por padrão; ative Mostrar página Interrupções do dispositivo em Configurações → Avançado. Nela, você escolhe manualmente as CPUs de um dispositivo compatível. Selecione o dispositivo e as CPUs lógicas, toque em Aplicar fora da partida. O Pavise grava e confere a configuração e reinicia esse dispositivo para aplicar a nova distribuição na hora. O dispositivo se desconecta por instantes: com uma GPU a tela fica preta por alguns segundos, um adaptador de rede perde a conexão e um controlador USB pode desligar teclado e mouse por um momento. Se o dispositivo não puder reiniciar na hora, o Pavise restaura os valores originais automaticamente, sem deixar mudanças pendentes de reinicialização.

A seleção manual de CPUs está disponível para placas de vídeo e de rede, controladores de host USB, controladores e placas de áudio, placas de captura de vídeo e portas seriais e paralelas PCI/PCIe compatíveis. O Pavise verifica a classe do dispositivo e a alocação atual do Windows. O dispositivo deve ter uma única interrupção exclusiva e passar pelas demais verificações. Controladores de armazenamento, pontes e portas raiz PCI continuam protegidos. A página explica o motivo do modo somente leitura. Se a nova alocação ficar fora das CPUs escolhidas ou não puder ser confirmada, toque em Restaurar.

Via MCP, `list_interrupt_devices` mostra os dispositivos compatíveis, as atribuições atuais e o motivo do modo somente leitura (`read_only_reason`). Depois de `preview_interrupt_assignment` e da aprovação do usuário no chat, `apply_interrupt_assignment` ou `restore_interrupt_assignment` aplica ou restaura a atribuição sem diálogo de confirmação local.

## Compilação e testes

A compilação usa o compilador C# do .NET Framework e o Windows PowerShell incluídos no Windows. Instale também o Visual Studio Build Tools com as ferramentas MSVC x64 e um Windows SDK. O script localiza a instalação com `vswhere` e aceita um script de ambiente em `PAVISE_MSVC_ENV`.

```bat
build.cmd -b prod
```

O executável gerado fica em `build\Pavise.exe`. Para executar os testes públicos, incluindo as verificações de idioma e da apresentação dos registros:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/Run-PublicTests.ps1
```

Consulte o [guia de testes](tests/README.md) e o [guia do código-fonte](docs/SOURCE-GUIDE.md) para detalhes e limitações.

## Informar um problema

Ao abrir uma [issue](https://github.com/dulaiduwang003/Pavise-Game/issues), inclua as versões do Pavise e do Windows, CPU e GPU, nome do jogo, configurações relevantes e etapas para reproduzir o problema. Para incluir os eventos anteriores e posteriores a um aviso ou erro, exporte o registro de diagnóstico completo.

Criado e mantido por [bdth](https://github.com/dulaiduwang003). O projeto é licenciado sob [GNU GPL versão 3 somente](LICENSE); consulte também [NOTICE](NOTICE).

A tradução para o português brasileiro é de **Psyducks2**. [Perfil no GitHub](https://github.com/Psyducks2) · [PR #35](https://github.com/dulaiduwang003/Pavise-Game/pull/35)
