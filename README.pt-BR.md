# Pavise — guia inicial em português brasileiro

[English](README.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.zh-TW.md) · **Guia em português**

> Selecione **PT-BR** em **Configurações → Geral** para exibir a interface em português. A exportação do registro de diagnóstico preserva o formato original. Consulte o [README em inglês](README.md) para a documentação completa. As notas de cada versão estão na [página de lançamentos](https://github.com/dulaiduwang003/Pavise-Game/releases/latest).

O Pavise é um aplicativo gratuito e de código aberto para Windows que gerencia recursos durante jogos. De acordo com as configurações escolhidas, ele pode reduzir a competição de aplicativos em segundo plano por CPU, disco e GPU, e restaurar as alterações temporárias ao final da partida.

**Grupo 6 no QQ** · `1103525768` · [Todos os grupos QQ](https://pavise.club/en/about/)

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

Ative ou desative o **Controle em segundo plano** nas configurações de estratégia. O controle comum verifica o EcoQoS, a prioridade de E/S 0 e a prioridade de página de memória 1 por processo, sem limites de CPU ou disco. Na primeira aplicação por processo em cada partida, o Pavise define a prioridade de CPU como ociosa e ignora pedidos de resolução do temporizador. Alterações posteriores do aplicativo nesses dois ajustes são preservadas. Ao voltar no modo Inteligente, só são reaplicados os ajustes restaurados ao sair da janela.

Em **Regras de processos → Controle reforçado**, os limites funcionam com o controle em segundo plano ativo. Os processos agrupados de cada aplicativo compartilham um objeto Job com limite rígido de 0,01% do tempo total de CPU do sistema e prioridade ociosa fixa. O Pavise solicita um limite de disco de 10 MiB/s por Job. Processos que não entrarem no grupo recebem os mesmos limites individualmente, e a entrada mostra Limite por processo. A lista começa vazia, usa o nome e o caminho do executável e continua valendo quando ele é reiniciado. O mesmo limite se aplica a máquinas com um ou dois núcleos lógicos. Esses limites também se aplicam a jogos e processos descendentes adicionados manualmente. A lista de permissões, a proteção de clientes de plataformas e as demais proteções independentes continuam valendo. Elas impedem a inclusão de aplicativos protegidos e tornam inativa uma entrada que passe a ter proteção. Remover o aplicativo, desativar o controle, sair da partida ou mudar de janela no modo Inteligente libera os limites. Reprodutores de música e aplicativos semelhantes podem engasgar.

## Supressão do anti-cheat ACE

Na Biblioteca, o **Ajuste avançado** oferece a supressão do anti-cheat ACE por jogo, desativada por padrão. Durante a partida, ela se aplica somente aos serviços ACE qualificados e seus clientes verificados instalados em Program Files\AntiCheatExpert. Usa as menores prioridades de CPU e E/S, prioridade de memória 1 e modo de eficiência, e ignora pedidos de resolução do temporizador. Um objeto Job por processo fixa a prioridade ociosa e o último processador lógico disponível. Se o processo não puder entrar no Job, são usados ajustes individuais. As configurações são restauradas ao encerrar a partida, sair do jogo ou desativar a opção, e na próxima inicialização após um encerramento inesperado. EasyAntiCheat, BattlEye, Vanguard e componentes incluídos na pasta do jogo recebem apenas proteção. Os anti-cheats ficam fora do controle comum em segundo plano.

## Recursos

| Recurso | Descrição |
| --- | --- |
| **Prioridade de desempenho** | No Ajuste avançado, cada jogo pode usar prioridade de CPU Alta (padrão) ou Tempo real a partir da próxima partida. Tempo real pode atrasar a resposta do mouse e do teclado. Com o recurso ativado, o Pavise também eleva as prioridades de E/S de disco e de agendamento da GPU e mantém a QoS de alto desempenho. O Pavise verifica os valores e restaura suas alterações ao final da partida. |
| **Aumento de prioridade das threads do jogo** | Controle por jogo no Ajuste avançado da Biblioteca, ativado por padrão. O Pavise reserva uma sessão de rastreamento do Windows ao iniciar quando algum jogo pode usar o recurso. A coleta leve identifica a thread de apresentação de quadros enquanto o jogo está em primeiro plano. Após uma interrupção, a coleta é retomada quando o jogo volta ao primeiro plano e permanece nele por 5 segundos. |
| **Afinidade da thread de renderização** | Controle por jogo no Ajuste avançado da Biblioteca, desativado por padrão. Ao ativar, o Pavise pede confirmação e usa o modo salvo. Se não houver um modo salvo compatível, seleciona Núcleo duplo automático. Os dois modos permitem preservar o núcleo físico inteiro. |
| **Suprimir processos da família (LoL)** | Adicione League of Legends.exe à Biblioteca e entre em uma partida para o Pavise observar a renderização. Após a ativação, os aplicativos relacionados e inicializadores elegíveis seguem as regras comuns de segundo plano durante as partidas e são restaurados ao final. A proteção do jogo, da lista de permissões e da plataforma continua valendo. |
| **Disfarce da GPU** | Na página Ambiente, escolha o modelo da GPU na lista para alterar no Windows os nomes das GPUs PCI dedicadas compatíveis. Os modelos dependem do fabricante da GPU e do tipo de dispositivo. GPUs Intel dedicadas usam nomes da NVIDIA. Notebooks e consoles portáteis usam modelos de notebook. Desktops e dispositivos de tipo desconhecido usam modelos de desktop. O cartão mostra o nome original e o nome visível de cada GPU. Todos os aplicativos veem os novos nomes. Confirme para reiniciar os drivers de vídeo ao trocar de modelo ou escolher Sem disfarce para restaurar os nomes originais. A seleção fica desativada durante a preparação ou execução de um jogo. Se a alteração estiver pendente, use Tentar novamente, exceto quando o Windows exigir a reinicialização do PC. Uma atualização do driver pode restaurar os nomes originais. |
| **Servidor MCP** | Ative em Configurações → IA. Clientes de IA como Claude e Cursor leem via MCP o hardware, todos os recursos e as configurações atuais e os ajustam diretamente: proteção e modo, políticas, biblioteca e configurações por jogo, lista de permissões, supressão reforçada e reparos da verificação. É possível listar os processos em execução para a IA escolher o processo de renderização antes de adicionar um jogo. Escuta somente em 127.0.0.1, exige uma chave de conexão e vem desativado; escolha Agent (Claude Code, Codex, WorkBuddy e similares) ou IA na web e copie para a IA com um clique. Toda alteração pode ser desfeita desativando a opção. Redefinição de configurações, limpeza de cache, remoção de complementos, desinstalação e instalação de atualizações não ficam disponíveis. |
| **Bancada de desempenho** | Na página Verificação do sistema, mude para Bancada de desempenho para executar um teste em primeira pessoa e comparar taxa de quadros, 1% Low, engasgos e latência de entrada com e sem o Pavise; cada resultado é salvo automaticamente como registro e também pode ser consultado por ferramentas de IA via MCP. |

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
