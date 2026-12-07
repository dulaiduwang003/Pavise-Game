# Pavise — guia inicial em português brasileiro

> Este guia acompanha a versão 3.3.2.1 do código-fonte. Selecione **PT-BR** em **Configurações → Geral** para exibir a interface em português. A exportação do registro de diagnóstico preserva o formato original. Consulte o [README em inglês](README.md) para a documentação completa e possíveis atualizações.

O Pavise é um aplicativo gratuito e de código aberto para Windows que gerencia recursos durante jogos. De acordo com as configurações escolhidas, ele pode reduzir a competição de aplicativos em segundo plano por CPU, disco e GPU, e restaurar as alterações temporárias ao final da partida.

**Grupo 6 no QQ** · `1103525768` · [Todos os grupos QQ](https://pavise.club/en/about/)

## Antes de começar

- Requisitos: Windows 10 versão 2004 (compilação 19041) ou superior, .NET Framework 4.7.2 ou superior e privilégios de administrador.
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

## Afinidade da thread de renderização

| Modo | O que faz |
| --- | --- |
| **Núcleo duplo automático** | Fixa a thread de renderização nos dois núcleos físicos mais adequados (quatro processadores lógicos com SMT). Com menos de três núcleos físicos disponíveis, nada é fixado. |
| **Manual** | Fixa a thread de renderização em um a quatro processadores lógicos escolhidos na grade de CPUs. Se a topologia ou a faixa de CPUs do jogo mudar, refaça a seleção. |

Os dois modos identificam a thread de renderização com amostragem leve dos eventos de apresentação de quadros. O modo Núcleo duplo automático dá prioridade aos núcleos de desempenho e depois aos preferidos pelo Windows (nos processadores X3D, ao grupo com mais cache L3). Em caso de empate, evita a CPU 0 e escolhe os núcleos de menor número, dois no total.

Cada coleta dura cerca de 1,6 segundo. Se a primeira coleta no início da partida registrar quadros de uma única fonte em quantidade insuficiente para identificar a thread de renderização, o Pavise tenta novamente após 5 segundos. Se essa tentativa ou outra tentativa de identificação falhar, as próximas ocorrem a cada 30 segundos. A coleta só acontece com o jogo em primeiro plano. Sair da janela interrompe a coleta sem contar como falha. Se as sessões de coleta do sistema estiverem ocupadas, o Pavise aguarda uma vaga. Sair da partida ou desativar a afinidade cancela as tentativas pendentes.

As configurações valem na próxima partida. Desativar a opção ou sair do jogo restaura os ajustes. As configurações salvas como Automático ou Coordenação multicore são tratadas como desativadas.

## Alterações na versão 3.3.2.1

Quando o Windows concede apenas a prioridade Alta em vez de Tempo real, o Pavise passa a mostrar Alta como o nível efetivo e para de tentar novamente. Jogos em Tempo real não recebem mais o ajuste de prioridade de threads por cima, para não atrasar a entrada, o áudio e as threads do sistema.

O ajuste de prioridade de threads agora começa depois que o jogo roda por 120 segundos, ignorando a fase de carregamento. O Pavise não identifica mais a thread de renderização periodicamente durante a partida; se uma thread ajustada for encerrada, por exemplo ao trocar de mapa, ela ainda é identificada novamente na hora.

Corrigida a estratégia de ociosidade do processador do laboratório e a recuperação do plano de energia alternando repetidamente o esquema de energia durante a partida quando o plano de energia do Pavise está desligado, o que gerava sobrecarga no sistema.

O Pavise usa menos CPU: menos varreduras repetidas de processos em segundo plano e consultas de prioridade de processos ociosos, e janelas como as notas de versão param de redesenhar quando você volta para o jogo.

Na Lista de permissões, as isenções integradas de voz, transmissão, sobreposição e acelerador agora podem ser desativadas e restauradas individualmente; os grupos desativados seguem as regras normais de segundo plano. As proteções do sistema, anti-cheat e segurança continuam bloqueadas. A lista ganhou um novo layout de linhas, e as regras adicionadas manualmente mostram o ícone do programa.

O modo de desempenho do fabricante do laptop agora oferece suporte a laptops com chassi Clevo: o driver OEM InsydeDCHU só é carregado depois que o recurso é ativado, alterna o modo de desempenho durante a partida e restaura o modo original ao final.

Corrigidos vários problemas de recuperação: a configuração original é restaurada com exatidão ao desativar o CFG, a desinstalação também remove configurações residuais do driver NVIDIA, a remoção de planos de energia não falha mais sempre no modo portátil e as leituras de energia usam o canal correto.

Corrigida a limpeza de memória que tratava um programa em segundo plano com o mesmo nome de um jogo, mas fora da pasta do jogo, como jogo em execução e limpava apenas a memória do próprio Pavise; agora os jogos são identificados pelo caminho completo, como na tela principal. Corrigido o aviso de "falha na atualização automática" que aparecia a cada inicialização, mesmo após atualizar manualmente, quando uma atualização automática parava antes de substituir o programa.

## Alterações na versão 3.3.2.0

Na Biblioteca, abra Ajuste avançado para escolher a prioridade de CPU de cada jogo. As opções são Alta (padrão) e Tempo real. Na próxima partida, o Pavise verifica a prioridade efetiva e mostra se ela foi aplicada, se ainda aguarda verificação ou se o Windows negou a solicitação.

A geração de quadros na GPU integrada agora oferece os multiplicadores 2× e 3×. Escolha o multiplicador de cada jogo em Ajuste avançado.

O Pavise identifica mais cedo as threads usadas na afinidade de renderização e no ajuste de prioridade. Por padrão, usa os eventos de apresentação de quadros. Se a primeira amostra registrar poucos quadros no início da partida, o Pavise pode repetir a coleta após 5 segundos. No modo Manual, a thread identificada usa os núcleos selecionados. No modo Núcleo duplo automático, com a opção Preservar núcleo físico inteiro desativada, o Pavise mede o uso de CPU da thread por 10 segundos antes de decidir se deve fixá-la. O Pavise verifica periodicamente se a thread que apresenta os quadros mudou.

As Configurações ganham a guia Créditos, com o autor, os colaboradores de código e os apoiadores. A lista é atualizada pelo site.

As Configurações ganham Desativar verificação de atualizações. Quando ativado, o Pavise não procura novas versões nem mostra avisos de atualização. Ainda é possível verificar e atualizar manualmente na página Sobre.

A guia Manutenção foi incorporada à guia Geral.

A fixação do thread de renderização e a liberação de núcleos dos threads comuns agora são tratadas separadamente, corrigindo a fixação que deixava de funcionar em partidas longas.

A liberação de núcleos agora registra e restaura threads em lote, com menos gravações em disco, e novos threads são detectados a cada 3 segundos.

A supressão focada agora usa um limite rígido de CPU de 0,01% do tempo total de CPU do sistema em todos os PCs.

O limite de tamanho do ReBAR é gravado como o valor de 64 bits do driver, valores antigos de 32 bits continuam sendo lidos e é possível escolher 1 GB ou 1,5 GB.

Os itens de virtualização em Aprimoramentos do sistema mostram o estado real do sistema e informam quando uma política ou o UEFI os bloqueia. Se a aplicação falhar, você pode desligar o item ou clicar no texto de status para tentar novamente.

Se a Biblioteca não puder ser salva, o Pavise a restaura e fecha, sem apagar dados. Se o arquivo não puder ser lido, o Pavise pergunta antes e, com sua permissão, faz backup da biblioteca antiga antes de criar uma nova.

Os threads em segundo plano do League of Legends agora só iniciam quando necessários.

Falhas na leitura do uso da GPU na Visão geral e identificações de threads sem sucesso agora são registradas como entradas normais, não como avisos.

Corrigida a resolução do temporizador que não era aumentada em versões do Windows que não conseguem consultar a isenção de limitação de energia.

## Alterações na versão 3.3.1.7

> **O Pavise é gratuito e de código aberto, existe somente para Windows, e você pode continuar usando a versão que preferir. O único site oficial é https://pavise.club/. Sites falsos como pavise.com.cn estão distribuindo cópias piratas com malware. Não baixe nada deles e cuidado com o trojan Silver Fox. Se o uso da CPU ficar em 100% enquanto o Pavise estiver em execução, faça imediatamente uma verificação antivírus completa.**

- O controle em segundo plano agora tem um único interruptor. Processos comuns em segundo plano ficam sem limites de CPU ou disco. O controle reforçado funciona quando o controle em segundo plano está ativo.
- Os modos Núcleo duplo automático e Manual voltam a identificar a thread de renderização com captura completa. Quando todas as vagas de captura do sistema estão ocupadas, o Pavise avisa e tenta novamente assim que uma vaga é liberada.
- A afinidade da thread de renderização troca Um núcleo de renderização por Núcleo duplo automático, que fixa a thread nos dois núcleos físicos mais adequados. As configurações salvas são mantidas.
- O Pavise agora identifica threads de renderização em jogos Vulkan e OpenGL.
- Ao sair da janela do jogo durante a amostragem, o Pavise descarta a amostra e inicia uma nova coleta quando você volta.
- A afinidade da thread de renderização tenta a identificação novamente a cada 30 segundos até conseguir, e sair da janela do jogo não consome mais as tentativas de identificação do aumento de prioridade das threads.
- O aumento de prioridade das threads do jogo usa coleta leve de apresentações de quadros. Após uma interrupção, a coleta é retomada quando o jogo volta ao primeiro plano e permanece nele por 5 segundos.
- A supressão do ACE volta a alocar o ACE em dois núcleos físicos.
- O Agendamento de núcleos marca os processadores lógicos usados pelo ACE e pela thread de renderização com rótulos ACE em cinza e REN em verde.
- O Ajuste avançado da Biblioteca mostra o motivo da falha na linha do recurso afetado.
- Melhorias do sistema agora abre a janela Ajustar com 11 interruptores individuais e sem confirmação de risco.
- Melhorias que falharam em uma versão anterior mostram Clique para tentar novamente e são reaplicadas com um clique.
- A opção exclusiva do cartão do League of Legends agora é Suprimir processos da família, ao lado de Partida sem cabeça.
- Os caminhos de carregamento de DLL foram reforçados.
- Corrigido o Control Flow Guard indicando falha quando outro programa tem uma configuração por programa na Segurança do Windows.
- Corrigida a observação de threads dos Núcleos exclusivos sendo marcada como falha.
- Corrigidos vários problemas de estabilidade na restauração ao fim de uma sessão de jogo ou ao fechar o Pavise.
- Corrigidos vários problemas de restauração no script de resgate.
- O registro foi organizado, com menos avisos e erros repetidos ou sem utilidade.

## Alterações na versão 3.3.1.6

- Ao relatar problemas, seja educado. O Pavise é gratuito e de código aberto, e o autor não deve nada a ninguém.
- Após a atualização, o controle em segundo plano volta ao nível Normal.
- O nível Insano foi removido; o controle em segundo plano mantém Normal e Agressivo.
- Normal aplica ajustes por processo, sem limites de CPU ou disco.
- Os dois níveis continuam verificando o modo de eficiência, a prioridade de E/S 0 e a prioridade de memória 1.
- A prioridade de CPU e a supressão de pedidos do temporizador em processos comuns são definidas na primeira aplicação de cada partida. Se um aplicativo voltar a prioridade de CPU para abaixo do normal, normal ou acima do normal e continuar usando mais de 5% de um núcleo, a prioridade ociosa é aplicada de novo; alta ou tempo real é mantida como escolha intencional. No modo Inteligente, só são reaplicados os ajustes restaurados ao sair da janela.
- Aplicativos comuns em segundo plano mantêm os aumentos dinâmicos de prioridade do Windows e seus núcleos originais.
- Agressivo limita cada processo comum em segundo plano a três núcleos lógicos e 10 MiB/s de disco. Em máquinas com até quatro núcleos lógicos, só o limite de disco é aplicado.
- A lista de permissões ganhou o controle reforçado. No nível Agressivo, cada grupo divide um núcleo lógico e 10 MiB/s com prioridade ociosa fixa. Processos que não entrarem no grupo recebem limites individuais. Em máquinas com até dois núcleos lógicos, só o limite de disco e a prioridade fixa são aplicados.
- Os processos filhos do jogo continuam protegidos depois que o processo pai é encerrado.
- Os drivers de periféricos agora são reconhecidos por palavras-chave do processo e do programa, e não mais pela conexão HID.
- A proteção de periféricos adiciona palavras-chave para Incott, GearLink, ATK Hub, Attack Shark, G-Wolves, Endgame Gear, INZONE, 3Dconnexion e outros.
- As palavras-chave de periféricos e aceleradores ficaram mais específicas para reduzir isenções indevidas de aplicativos comuns.
- Adicionar processo na lista de permissões mostra processos sem janela, com os controlados no topo.
- A página Ambiente ganhou o disfarce da GPU, que permite exibir os nomes das GPUs dedicadas como modelos de entrada, de alto desempenho ou topo de linha.
- O Ajuste avançado ganhou a opção Baixa latência NVIDIA por jogo, desativada por padrão.
- O Ajuste avançado da Biblioteca agora usa um layout de duas colunas.
- A supressão de anti-cheat se aplica somente ao ACE e usa objetos Job para fixar a prioridade e a afinidade da CPU.
- Melhorias do sistema agora inclui o agendamento multimídia, que exige reiniciar o PC.
- As confirmações com contagem regressiva podem ser canceladas a qualquer momento.
- Corrigido o caminho rápido de início de processos, que nunca era acionado.
- O modo Automático foi removido da afinidade da thread de renderização. Permanecem os modos Um núcleo de renderização e Manual.
- O modo Um núcleo de renderização agora usa amostragem leve para identificar a thread de renderização mesmo quando há poucas sessões de coleta do sistema disponíveis.
- O aumento de prioridade das threads do jogo reserva uma sessão de rastreamento do sistema para reduzir falhas de identificação quando há poucas sessões disponíveis.
- Redução de coletas desnecessárias durante as partidas, ao sair da janela e na interface.
- Corrigida a contagem imprecisa de processos que usam a camada adicional do League of Legends.
- A gravação dos registros de recuperação é repetida quando o arquivo está em uso.
- Os registros pós-partida incluem o resultado da restauração do ReBAR.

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
