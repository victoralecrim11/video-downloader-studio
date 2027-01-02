# Changelog

Versões publicadas do Video Downloader Studio, da mais nova para a mais antiga. Depois de cada release, o workflow **Changelog e README** acrescenta a versão aqui e atualiza o README. Números que faltam na sequência não tiveram release própria: as mudanças saíram na versão seguinte.

## 1.1.131 - 02/01/2027

- Adiciona a pausa automática na detecção de vídeos: quando a página para de carregar os vídeos, o Studio espera, tenta de novo e continua do mesmo vídeo ([#149](https://github.com/victoralecrim11/video-downloader-studio/pull/149))
- Adiciona um aviso em destaque na detecção com o motivo da parada, quantos vídeos faltam e a hora da próxima tentativa ([#149](https://github.com/victoralecrim11/video-downloader-studio/pull/149))
- Adiciona o botão "Continuar de onde parou", que lê só os vídeos que faltam sem esvaziar a lista ([#149](https://github.com/victoralecrim11/video-downloader-studio/pull/149))
- Melhora a velocidade da detecção em cursos com arquivo de vídeo direto e em páginas com erro ([#149](https://github.com/victoralecrim11/video-downloader-studio/pull/149))

## 1.1.130 - 02/01/2027

- Melhora o tempo de publicação: a captura no Firefox é testada ao lado dos pacotes do Linux ([#148](https://github.com/victoralecrim11/video-downloader-studio/pull/148))

## 1.1.129 - 02/01/2027

- No Linux, a lista de vídeos detectados não mostra mais linhas sobrepostas ou sem os botões enquanto cresce. ([#147](https://github.com/victoralecrim11/video-downloader-studio/pull/147))
- A detecção automática não reabre mais vídeos anteriores para conferir um vídeo repetido. ([#147](https://github.com/victoralecrim11/video-downloader-studio/pull/147))

## 1.1.128 - 02/01/2027

- Corrige vídeos que apareciam sem as qualidades na detecção quando o computador ou o site estava lento. ([#146](https://github.com/victoralecrim11/video-downloader-studio/pull/146))

## 1.1.127 - 02/01/2027

- Adiciona o segundo plano: fechar a janela durante uma captura, uma detecção, um download ou um envio não interrompe o trabalho, e um ícone perto do relógio reabre ou encerra o Studio ([#144](https://github.com/victoralecrim11/video-downloader-studio/pull/144))
- Corrige a janela de captura, que era minimizada junto com a janela principal ([#144](https://github.com/victoralecrim11/video-downloader-studio/pull/144))
- Melhora a abertura do programa: abrir o Studio de novo mostra o que já está aberto ([#144](https://github.com/victoralecrim11/video-downloader-studio/pull/144))
- Melhora a estabilidade dos testes da captura no Windows ([#145](https://github.com/victoralecrim11/video-downloader-studio/pull/145))

## 1.1.125 - 02/01/2027

- Melhora o tempo de publicação: os testes da captura rodam em paralelo e a versão nova sai mais cedo depois de cada mudança ([#143](https://github.com/victoralecrim11/video-downloader-studio/pull/143))

## 1.1.124 - 02/01/2027

- Corrige a detecção de vídeos, que voltava ao começo depois de terminar ([#142](https://github.com/victoralecrim11/video-downloader-studio/pull/142))
- Corrige o navegador, que passava para a frente do Studio durante a detecção e a captura de cursos ([#142](https://github.com/victoralecrim11/video-downloader-studio/pull/142))
- Melhora o botão Parar da detecção: os vídeos já encontrados continuam na lista, prontos para adicionar à tabela ([#142](https://github.com/victoralecrim11/video-downloader-studio/pull/142))
- Adiciona o botão Detectar de novo quando a detecção termina ou é parada ([#142](https://github.com/victoralecrim11/video-downloader-studio/pull/142))
- Renomeia o botão de captura para "Capturar vídeos pelo navegador" ([#141](https://github.com/victoralecrim11/video-downloader-studio/pull/141))
- Melhora a edição em lote, com instruções mais claras, exemplo de títulos no campo e aviso de quantos títulos faltam ou sobram ([#140](https://github.com/victoralecrim11/video-downloader-studio/pull/140))
- Melhora o "Distribuir módulos" da edição em lote no Linux, que já abre dividido pela quantidade de vídeos por módulo ([#140](https://github.com/victoralecrim11/video-downloader-studio/pull/140))

## 1.1.121 - 02/01/2027

- Renomeia os botões para "Pausar download" e "Retomar download" ([#139](https://github.com/victoralecrim11/video-downloader-studio/pull/139))

## 1.1.120 - 01/01/2027

- Adiciona em "Distribuir módulos" a divisão de todos os vídeos pelo número de módulos do curso ([#138](https://github.com/victoralecrim11/video-downloader-studio/pull/138))
- Corrige o botão "Cancelar" desalinhado na janela "Distribuir módulos" no Linux ([#138](https://github.com/victoralecrim11/video-downloader-studio/pull/138))
- A detecção de vídeos identifica os módulos do curso em qualquer formato de página, inclusive os que só aparecem ao clicar. ([#137](https://github.com/victoralecrim11/video-downloader-studio/pull/137))
- A quantidade de aulas não aparece mais colada ao nome do módulo. ([#137](https://github.com/victoralecrim11/video-downloader-studio/pull/137))
- Troca "aula" por "vídeo" nos textos do Studio, no Windows e no Linux ([#136](https://github.com/victoralecrim11/video-downloader-studio/pull/136))

## 1.1.117 - 01/01/2027

- Adiciona o botão para levar à tabela os vídeos já capturados quando você para a captura de um curso no meio ([#135](https://github.com/victoralecrim11/video-downloader-studio/pull/135))

## 1.1.116 - 01/01/2027

- Adiciona a captura de cursos com o Google Chrome e outros navegadores instalados pelo Flatpak no Linux ([#134](https://github.com/victoralecrim11/video-downloader-studio/pull/134))
- Corrige o login do YouTube quando o navegador escolhido está instalado pelo Flatpak ([#134](https://github.com/victoralecrim11/video-downloader-studio/pull/134))

## 1.1.115 - 01/01/2027

- Corrige a fila do YouTube, que marcava todos os vídeos como falha quando o YouTube limitava os pedidos: agora ela pausa, mostra o horário de volta e continua sozinha ([#133](https://github.com/victoralecrim11/video-downloader-studio/pull/133))
- Corrige o motivo mostrado nesse caso, que dizia que o vídeo exigia login ([#133](https://github.com/victoralecrim11/video-downloader-studio/pull/133))
- Melhora o ritmo dos downloads do YouTube, com intervalo entre os vídeos e metade das consultas ([#133](https://github.com/victoralecrim11/video-downloader-studio/pull/133))

## 1.1.114 - 01/01/2027

- Melhora o botão Baixar: o Studio baixa só os vídeos que faltam e ignora os que já estão na pasta, mesmo com outro número ou nome ([#132](https://github.com/victoralecrim11/video-downloader-studio/pull/132))
- Corrige o aviso de possíveis correspondências, que aparecia só porque outro vídeo da pasta tinha o mesmo número ([#132](https://github.com/victoralecrim11/video-downloader-studio/pull/132))

## 1.1.113 - 01/01/2027

- Adiciona a porcentagem e o número de aulas concluídas na barra geral da biblioteca, no Windows e no Linux ([#131](https://github.com/victoralecrim11/video-downloader-studio/pull/131))
- Melhora a barra geral no Windows, que agora avança durante cada download e não conta falhas como andamento ([#131](https://github.com/victoralecrim11/video-downloader-studio/pull/131))
- Corrige o botão Baixar no Linux, que não deixava claro que faltava marcar a caixa de autorização ([#130](https://github.com/victoralecrim11/video-downloader-studio/pull/130))
- Corrige as falhas de download que voltavam para "Aguardando" no Linux, escondendo o motivo ([#130](https://github.com/victoralecrim11/video-downloader-studio/pull/130))

## 1.1.111 - 01/01/2027

- Adiciona a escolha entre adicionar à lista atual ou substituí-la ao enviar vídeos consultados para a biblioteca, descartando os links repetidos ([#129](https://github.com/victoralecrim11/video-downloader-studio/pull/129))

## 1.1.110 - 31/12/2026

- Quando a captura falha, a janela mostra o motivo em português. ([#128](https://github.com/victoralecrim11/video-downloader-studio/pull/128))
- Página que demora a terminar de carregar não interrompe mais a captura. ([#128](https://github.com/victoralecrim11/video-downloader-studio/pull/128))

## 1.1.109 - 31/12/2026

- Corrige a publicação automática de versões, que parava quando o GitHub não listava um build já aprovado ([#127](https://github.com/victoralecrim11/video-downloader-studio/pull/127))
- Adiciona um filtro pela situação do arquivo (em dúvida, sem arquivo, com arquivo) em Montar JSON com vídeos já baixados. ([#126](https://github.com/victoralecrim11/video-downloader-studio/pull/126))
- Corrige o texto cortado da quantidade de dúvidas de cada módulo. ([#126](https://github.com/victoralecrim11/video-downloader-studio/pull/126))
- Detectar vídeos de uma página lê antes os módulos do curso, mostra quantas aulas cada um tem, atribui cada vídeo por essa lista e avisa quando a página não informa os módulos ([#125](https://github.com/victoralecrim11/video-downloader-studio/pull/125))

## 1.1.106 - 31/12/2026

- Corrige a coluna Vídeo da janela Detectar vídeos de uma página, que podia encolher até esconder o nome da aula ([#124](https://github.com/victoralecrim11/video-downloader-studio/pull/124))
- Corrige as outras tabelas do Studio, que agora mantêm uma largura mínima legível em cada coluna ([#124](https://github.com/victoralecrim11/video-downloader-studio/pull/124))

## 1.1.105 - 31/12/2026

- Corrige a tabela de aulas, que ficava branca e ilegível no Windows enquanto a janela "Montar JSON com vídeos baixados" estava aberta ([#123](https://github.com/victoralecrim11/video-downloader-studio/pull/123))

## 1.1.104 - 31/12/2026

- Melhora o aviso quando a pasta de destino foi renomeada ou movida: o Studio explica e já abre a escolha da pasta nova, sem perder a tabela ([#122](https://github.com/victoralecrim11/video-downloader-studio/pull/122))

## 1.1.103 - 31/12/2026

- Corrige a captura de cursos que contava cada aula como um módulo e repetia a lista de aulas ([#121](https://github.com/victoralecrim11/video-downloader-studio/pull/121))
- Melhora a leitura dos módulos conforme a página de cada plataforma, com o total de módulos e aulas na tela ([#121](https://github.com/victoralecrim11/video-downloader-studio/pull/121))
- Adiciona o redimensionamento de todas as janelas do Studio, com rolagem quando o espaço é pequeno ([#121](https://github.com/victoralecrim11/video-downloader-studio/pull/121))

## 1.1.102 - 30/12/2026

- Corrige os campos de texto no Linux com IBus, que não aceitavam acentos, como no Nome do curso ([#120](https://github.com/victoralecrim11/video-downloader-studio/pull/120))

## 1.1.101 - 30/12/2026

- Adiciona a coluna Módulo à janela Detectar vídeos de uma página, preenchida pelo site quando possível e editável ([#119](https://github.com/victoralecrim11/video-downloader-studio/pull/119))
- Adiciona Aplicar aos marcados e Numerar os módulos à detecção de vídeos, continuando a numeração da tabela ([#119](https://github.com/victoralecrim11/video-downloader-studio/pull/119))

## 1.1.100 - 30/12/2026

- Corrige o nome do curso anterior, que continuava no campo depois de limpar a tabela ([#118](https://github.com/victoralecrim11/video-downloader-studio/pull/118))
- Corrige listas novas, que entravam com o nome e o módulo do curso anterior ([#118](https://github.com/victoralecrim11/video-downloader-studio/pull/118))

## 1.1.99 - 30/12/2026

- Adiciona a escolha entre captura Manual e Automática à janela Detectar vídeos de uma página ([#116](https://github.com/victoralecrim11/video-downloader-studio/pull/116))
- Adiciona Marcar todos, Remover marcados e ✕ por linha à janela Detectar vídeos de uma página, no Windows e no Linux ([#116](https://github.com/victoralecrim11/video-downloader-studio/pull/116))
- Corrige vídeos que a extensão não detectava: MP4 grande, página que termina de carregar depois do vídeo e player com service worker (0.5.1) ([#116](https://github.com/victoralecrim11/video-downloader-studio/pull/116))
- Adiciona à extensão os players incorporados do YouTube, Vimeo, Loom, Wistia e outros, para enviar ao Studio ([#116](https://github.com/victoralecrim11/video-downloader-studio/pull/116))
- Corrige a captura de curso, que começava pela aula aberta: agora começa sempre pela primeira ([#116](https://github.com/victoralecrim11/video-downloader-studio/pull/116))
- Melhora a captura de curso, que passa a ignorar PDFs, documentos e aulas só de texto ([#116](https://github.com/victoralecrim11/video-downloader-studio/pull/116))

## 1.1.98 - 30/12/2026

- Corrige o motivo da falha cortado na tabela: a coluna Situação mostra o motivo inteiro e cresce quando há falha ([#117](https://github.com/victoralecrim11/video-downloader-studio/pull/117))
- Adiciona no Linux a explicação completa da falha ao passar o cursor na coluna Situação ([#117](https://github.com/victoralecrim11/video-downloader-studio/pull/117))
- Melhora o texto dos motivos de falha, como "Link expirado ou removido (HTTP 404)" ([#117](https://github.com/victoralecrim11/video-downloader-studio/pull/117))

## 1.1.97 - 30/12/2026

- Adiciona à extensão a detecção automática dos vídeos da página, com escolha de qualidade e download direto em MP4 (HLS, ao vivo e arquivo direto) ([#115](https://github.com/victoralecrim11/video-downloader-studio/pull/115))
- Adiciona ao Studio o botão "Detectar vídeos de uma página", que lista os vídeos de qualquer site e coloca os escolhidos na tabela, sem precisar da extensão ([#115](https://github.com/victoralecrim11/video-downloader-studio/pull/115))

## 1.1.96 - 30/12/2026

- Corrige a janela de captura que podia ficar maior que a tela em notebooks, escondendo os botões ([#114](https://github.com/victoralecrim11/video-downloader-studio/pull/114))
- Melhora a proteção contra a volta de erros já corrigidos, com as mesmas verificações no Windows e no Linux ([#114](https://github.com/victoralecrim11/video-downloader-studio/pull/114))

## 1.1.95 - 30/12/2026

- Corrige a Biblioteca, que mantinha as aulas baixadas, o nome do curso e as caixas marcadas da pasta anterior ao trocar de pasta. ([#113](https://github.com/victoralecrim11/video-downloader-studio/pull/113))
- Corrige a fila do YouTube Studio, que mantinha os vídeos da pasta anterior. ([#113](https://github.com/victoralecrim11/video-downloader-studio/pull/113))

## 1.1.94 - 30/12/2026

- Corrige a criação de playlist que ficava bloqueada depois de uma recusa do YouTube, como a de limite de cota ([#112](https://github.com/victoralecrim11/video-downloader-studio/pull/112))

## 1.1.93 - 30/12/2026

- Corrige o aviso "Playlist não pertence ao canal conectado ou não existe" ao enviar com a opção de criar uma nova playlist ([#111](https://github.com/victoralecrim11/video-downloader-studio/pull/111))

## 1.1.92 - 30/12/2026

- Corrige os botões Carregar vídeos da biblioteca e Enviar, que pareciam não responder em uma janela nova: agora o Studio sempre mostra o motivo ([#110](https://github.com/victoralecrim11/video-downloader-studio/pull/110))
- Adiciona a escolha da pasta dos vídeos para montar a fila do YouTube quando a biblioteca da janela não tem MP4 ([#110](https://github.com/victoralecrim11/video-downloader-studio/pull/110))
- Melhora a linha de situação do YouTube Studio no Windows, que agora fica sempre visível ([#110](https://github.com/victoralecrim11/video-downloader-studio/pull/110))

## 1.1.91 - 30/12/2026

- Corrige a recusa de vídeos acima de 15 minutos em canal recém-conectado: o Studio desmarcava sozinho a opção de vídeos longos ([#109](https://github.com/victoralecrim11/video-downloader-studio/pull/109))
- Adiciona a consulta ao YouTube para saber se o canal aceita vídeos acima de 15 minutos ([#109](https://github.com/victoralecrim11/video-downloader-studio/pull/109))
- Melhora o aviso de falha no envio, que agora mostra o motivo completo no fim da fila ([#109](https://github.com/victoralecrim11/video-downloader-studio/pull/109))
- Adiciona um guia para configurar o login Google pela primeira vez, com a criação do cliente OAuth e a solução de erros comuns ([#108](https://github.com/victoralecrim11/video-downloader-studio/pull/108))

## 1.1.89 - 29/12/2026

- Corrige a conexão da conta Google em instalações novas: sem configuração OAuth válida, o Studio pede o arquivo JSON em vez de mostrar um erro do cofre ([#107](https://github.com/victoralecrim11/video-downloader-studio/pull/107))
- Corrige a conexão da conta Google no Linux quando a chave do chaveiro se perde: o Studio explica a causa e permite recomeçar sem apagar os arquivos antigos ([#107](https://github.com/victoralecrim11/video-downloader-studio/pull/107))
- Melhora os avisos de chaveiro bloqueado, sem resposta ou sem o secret-tool no Linux ([#107](https://github.com/victoralecrim11/video-downloader-studio/pull/107))

## 1.1.88 - 29/12/2026

- Adiciona instruções para agentes de IA no repositório, sem mudança no aplicativo ([#106](https://github.com/victoralecrim11/video-downloader-studio/pull/106))

## 1.1.87 - 29/12/2026

- Adiciona ao capturador de cursos o reconhecimento de vídeos em arquivo direto (MP4, WebM, MOV e outros) e de players do YouTube, Vimeo, Dailymotion, Loom, Wistia e outras hospedagens ([#105](https://github.com/victoralecrim11/video-downloader-studio/pull/105))
- Adiciona o motivo "vídeo protegido por DRM" às aulas que não podem ser baixadas ([#105](https://github.com/victoralecrim11/video-downloader-studio/pull/105))
- Corrige a velocidade da união de vídeos, que ficava em "—" ao ajustar o áudio e ao trocar de aula.

## 1.1.85 - 29/12/2026

- Adiciona captura de cursos em paralelo: cada janela do Studio captura o seu curso ao mesmo tempo que as outras. ([#104](https://github.com/victoralecrim11/video-downloader-studio/pull/104))
- Adiciona o YouTube Studio, o botão de tema e o botão Atualizações nas janelas extras; cada janela tem a própria fila de envio. ([#104](https://github.com/victoralecrim11/video-downloader-studio/pull/104))
- Corrige a leitura dos nomes do site no Windows, que travava também as outras janelas do Studio. ([#104](https://github.com/victoralecrim11/video-downloader-studio/pull/104))
- Remove da aba Configurações o texto sobre a extensão Chrome / Edge. ([#104](https://github.com/victoralecrim11/video-downloader-studio/pull/104))

## 1.1.84 - 29/12/2026

- Acelera o envio ao YouTube em redes que limitam cada conexão: até seis vídeos ao mesmo tempo, só quando isso aumenta a velocidade total. ([#103](https://github.com/victoralecrim11/video-downloader-studio/pull/103))
- Continua o envio pela nova rede quando o cabo é conectado no meio do caminho, sem recomeçar o vídeo. ([#103](https://github.com/victoralecrim11/video-downloader-studio/pull/103))
- Mostra a velocidade atual e a total do envio, e avisa quando o Wi-Fi está lento. ([#103](https://github.com/victoralecrim11/video-downloader-studio/pull/103))
- Corrige "Exportar JSON": o arquivo sugerido leva o nome do curso. ([#102](https://github.com/victoralecrim11/video-downloader-studio/pull/102))
- Adiciona um ícone próprio do Studio no executável, nas janelas, na barra de tarefas e no menu de aplicativos do Linux. ([#102](https://github.com/victoralecrim11/video-downloader-studio/pull/102))
- Melhora os totais do download no Windows: etiquetas com cantos arredondados e espaçamento, iguais às do envio ao YouTube. ([#102](https://github.com/victoralecrim11/video-downloader-studio/pull/102))

## 1.1.82 - 29/12/2026

- Adiciona o motivo das falhas ao passar o cursor nos totais de download e de envio ao YouTube. ([#101](https://github.com/victoralecrim11/video-downloader-studio/pull/101))
- Adiciona a busca de vídeos em subpastas: escolha a pasta raiz do curso e cada subpasta vira um módulo, na ordem certa. ([#101](https://github.com/victoralecrim11/video-downloader-studio/pull/101))
- Corrige a ordem das aulas quando a numeração recomeça em cada subpasta. ([#101](https://github.com/victoralecrim11/video-downloader-studio/pull/101))
- Melhora "Montar JSON com vídeos baixados": procura nas subpastas e usa o nome delas para separar aulas com o mesmo título. ([#101](https://github.com/victoralecrim11/video-downloader-studio/pull/101))
- Corrige a tabela no Windows: Velocidade e Restante alinhados, e coluna Progresso sem bloco azul solto nem caixa escura. ([#101](https://github.com/victoralecrim11/video-downloader-studio/pull/101))

## 1.1.81 - 29/12/2026

- Corrige o aviso de atualização, que só era consultado ao abrir: agora o Studio também verifica enquanto está aberto e tenta de novo quando a rede falha ([#100](https://github.com/victoralecrim11/video-downloader-studio/pull/100))
- Adiciona uma faixa no topo avisando da nova versão, com "Ver atualização" e "Depois" ([#100](https://github.com/victoralecrim11/video-downloader-studio/pull/100))
- Corrige o campo vazio do nome da nova playlist, que agora tem título e explica o que acontece quando fica em branco ([#99](https://github.com/victoralecrim11/video-downloader-studio/pull/99))

## 1.1.79 - 29/12/2026

- Adiciona o texto "Conectado como: @conta" no YouTube Studio, para saber qual conta está em uso ([#98](https://github.com/victoralecrim11/video-downloader-studio/pull/98))
- Melhora a lista de canais salvos, que agora mostra o @ de cada conta no lugar do ID ([#98](https://github.com/victoralecrim11/video-downloader-studio/pull/98))

## 1.1.78 - 29/12/2026

- Corrige a verificação automática do Windows que travava às vezes e atrasava a publicação de versões ([#97](https://github.com/victoralecrim11/video-downloader-studio/pull/97))
- Corrige a troca de canal do YouTube: escolher outro canal, ou atualizar as playlists depois de escolher, agora troca de verdade ([#96](https://github.com/victoralecrim11/video-downloader-studio/pull/96))
- Corrige a lista de playlists, que agora segue a visibilidade escolhida, e adiciona um filtro ao lado da busca ([#96](https://github.com/victoralecrim11/video-downloader-studio/pull/96))
- Corrige o cursor, que aparecia dentro do texto de exemplo nos campos de busca do Windows ([#96](https://github.com/victoralecrim11/video-downloader-studio/pull/96))

## 1.1.76 - 28/12/2026

- Acelera o envio ao YouTube: até três vídeos ao mesmo tempo, em blocos maiores e com menos esperas. ([#95](https://github.com/victoralecrim11/video-downloader-studio/pull/95))
- Adiciona a retomada do envio de onde parou quando a conexão cai, sem duplicar o vídeo. ([#95](https://github.com/victoralecrim11/video-downloader-studio/pull/95))
- Corrige o progresso e a velocidade do envio, que só eram atualizados ao fim de cada bloco. ([#95](https://github.com/victoralecrim11/video-downloader-studio/pull/95))

## 1.1.75 - 28/12/2026

- Corrige os campos sem explicação na janela de montar JSON: a busca, o filtro de catálogo e o nome da lista agora dizem para que servem

## 1.1.74 - 28/12/2026

- Adiciona a leitura dos nomes de módulos e aulas de outras plataformas (Alura, Udemy, DIO, Coursera, Domestika, balta.io, Platzi, Hotmart, YouTube e parecidas) em "Montar JSON com vídeos baixados". ([#94](https://github.com/victoralecrim11/video-downloader-studio/pull/94))
- Adiciona "Marcar todos" e a opção de usar o Chrome ou o Edge já aberto nessa janela. ([#94](https://github.com/victoralecrim11/video-downloader-studio/pull/94))
- Corrige a comparação de duração quando o site só mostra minutos inteiros. ([#94](https://github.com/victoralecrim11/video-downloader-studio/pull/94))

## 1.1.73 - 28/12/2026

- Corrige o alinhamento dos botões e campos da janela "Montar JSON com vídeos baixados" e os cabeçalhos cortados da tabela. ([#93](https://github.com/victoralecrim11/video-downloader-studio/pull/93))

## 1.1.72 - 28/12/2026

- Adiciona o botão "Montar JSON com vídeos baixados", que monta a lista do curso com os MP4 da pasta e os nomes do catálogo do site, mesmo com as aulas bloqueadas. ([#92](https://github.com/victoralecrim11/video-downloader-studio/pull/92))
- Adiciona a escolha de várias trilhas e da sequência entre elas, para unir tudo em um arquivo só ou em um por trilha. ([#92](https://github.com/victoralecrim11/video-downloader-studio/pull/92))
- Adiciona ao JSON do curso o caminho dos vídeos já baixados, para reabrir a lista sem os links. ([#92](https://github.com/victoralecrim11/video-downloader-studio/pull/92))

## 1.1.71 - 28/12/2026

- Adiciona a mudança da ordem das aulas direto na tabela: selecione uma ou várias e arraste pela alça ≡, use Alt+setas, Subir e Descer ou Mover para o nº. Os downloads e a união seguem a nova ordem. ([#91](https://github.com/victoralecrim11/video-downloader-studio/pull/91))
- Adiciona o vínculo entre a aula e o vídeo já baixado: mudar a ordem não renomeia arquivos nem baixa de novo. ([#91](https://github.com/victoralecrim11/video-downloader-studio/pull/91))

## 1.1.70 - 28/12/2026

- Adiciona a remoção automática das aulas depois da união: com MP4 único por módulo ou do curso, a pasta fica só com os vídeos unidos, e a opção "Manter também as aulas separadas" guarda os dois. ([#90](https://github.com/victoralecrim11/video-downloader-studio/pull/90))
- Corrige o novo download de um curso já unido: módulos com MP4 em `.compilados` não são baixados de novo. ([#90](https://github.com/victoralecrim11/video-downloader-studio/pull/90))

## 1.1.69 - 28/12/2026

- Acelera a captura de cursos: três aulas ao mesmo tempo, em abas de segundo plano que fecham sozinhas, e sem baixar os vídeos durante a captura ([#89](https://github.com/victoralecrim11/video-downloader-studio/pull/89))
- Corrige esperas desnecessárias em cada aula da captura, principalmente em players que só carregam o vídeo depois do play ([#89](https://github.com/victoralecrim11/video-downloader-studio/pull/89))
- Adiciona o tempo de cada aula ao registro da captura ([#89](https://github.com/victoralecrim11/video-downloader-studio/pull/89))

## 1.1.68 - 26/12/2026

- Corrige a instalação de atualizações no Linux quando o sistema usa o MATE Terminal ou outro terminal padrão, como em algumas instalações do Linux Mint ([#88](https://github.com/victoralecrim11/video-downloader-studio/pull/88))

## 1.1.67 - 26/12/2026

- fix: detectar Node.js do NVM na captura aberta pelo menu ([#86](https://github.com/victoralecrim11/video-downloader-studio/pull/86))

## 1.1.66 - 26/12/2026

- fix: remover fluxo legado de extensão da captura de cursos ([#87](https://github.com/victoralecrim11/video-downloader-studio/pull/87))

## 1.1.65 - 26/12/2026

- feat: captura com mais navegadores e integração Firefox ([#84](https://github.com/victoralecrim11/video-downloader-studio/pull/84))
- fix(linux): support ICU 78 on Mint 27 and Ubuntu 26.04 ([#83](https://github.com/victoralecrim11/video-downloader-studio/pull/83))

## 1.1.63 - 24/12/2026

- Cria o changelog com todas as versões publicadas e passa a registrar cada nova versão nele e no README automaticamente. ([#82](https://github.com/victoralecrim11/video-downloader-studio/pull/82))
- Atualiza o README e os guias do Studio, da extensão, do Linux, do YouTube e das atualizações. ([#82](https://github.com/victoralecrim11/video-downloader-studio/pull/82))

## 1.1.62 - 24/12/2026

- Traz o módulo de cada aula sempre na coluna **Módulo da aula** e no JSON do curso, quando a plataforma mostra a divisão. ([#81](https://github.com/victoralecrim11/video-downloader-studio/pull/81))
- Move a escolha **Separar os downloads em subpastas por módulo** para a Biblioteca, na hora de baixar; o padrão é aulas soltas na pasta do curso. Listas importadas com módulo não criam mais subpastas sozinhas. ([#81](https://github.com/victoralecrim11/video-downloader-studio/pull/81))
- Gera um MP4 por módulo, com o nome do módulo, e permite buscar no site os módulos de um curso já baixado, sem capturar links nem baixar de novo. ([#81](https://github.com/victoralecrim11/video-downloader-studio/pull/81))

## 1.1.61 - 24/12/2026

- Corrige **MP4 único por módulo**, que juntava tudo num arquivo só quando o curso não tinha subpastas. ([#80](https://github.com/victoralecrim11/video-downloader-studio/pull/80))
- Pergunta quais aulas formam cada módulo quando nenhuma tem essa informação e mostra, antes de unir, quantos MP4 serão gerados. ([#80](https://github.com/victoralecrim11/video-downloader-studio/pull/80))

## 1.1.60 - 24/12/2026

- Remove a aba **Extensão** do Studio. As listas enviadas pela extensão abrem pelo botão **Ver lista recebida**, que aparece na Biblioteca quando chega uma. ([#79](https://github.com/victoralecrim11/video-downloader-studio/pull/79))
- Alinha os botões de **Gerenciar playlists** no Windows. ([#79](https://github.com/victoralecrim11/video-downloader-studio/pull/79))

## 1.1.59 - 24/12/2026

- Converte aulas pelo chip de vídeo Intel (Quick Sync) ao unir, duas por vez, e volta para o processador se o chip não existir ou falhar. ([#78](https://github.com/victoralecrim11/video-downloader-studio/pull/78))

## 1.1.58 - 23/12/2026

- Junta as aulas copiando os dados direto, sem passar pelo FFmpeg quando o formato permite, o que acelera a união de cursos grandes. ([#77](https://github.com/victoralecrim11/video-downloader-studio/pull/77))

## 1.1.57 - 23/12/2026

- Une sem recodificar mesmo quando algumas aulas são diferentes: só as de outro tamanho ou codec são convertidas. ([#76](https://github.com/victoralecrim11/video-downloader-studio/pull/76))
- Mostra progresso, velocidade e tempo restante da união no rodapé. ([#76](https://github.com/victoralecrim11/video-downloader-studio/pull/76))

## 1.1.56 - 23/12/2026

- Acelera o download HLS, com até 16 conexões por aula. ([#75](https://github.com/victoralecrim11/video-downloader-studio/pull/75))
- Une aulas compatíveis sem recodificar e copia H.264 e AAC em arquivos diretos e DASH. ([#75](https://github.com/victoralecrim11/video-downloader-studio/pull/75))

## 1.1.55 - 23/12/2026

- Mostra porcentagem, velocidade e tempo restante durante o download, inclusive com o N_m3u8DL-RE 0.6.0. ([#74](https://github.com/victoralecrim11/video-downloader-studio/pull/74))

## 1.1.54 - 23/12/2026

- Troca de aba pelo teclado, como no navegador: **Ctrl + número**, **Ctrl+9**, **Ctrl+Tab** e **Ctrl+Shift+Tab**. ([#73](https://github.com/victoralecrim11/video-downloader-studio/pull/73))

## 1.1.53 - 23/12/2026

- Importa listas arrastando o arquivo do Explorador para a janela (Windows). ([#72](https://github.com/victoralecrim11/video-downloader-studio/pull/72))

## 1.1.52 - 23/12/2026

- Mantém a tabela da biblioteca ao fechar e atualizar o Studio, em arquivo protegido no perfil do usuário. ([#71](https://github.com/victoralecrim11/video-downloader-studio/pull/71))

## 1.1.51 - 23/12/2026

- Traz o Studio de volta para a frente ao fechar a janela de captura. ([#70](https://github.com/victoralecrim11/video-downloader-studio/pull/70))

## 1.1.50 - 23/12/2026

- Salva sozinho o JSON do curso no fim da captura e deixa escolher a pasta de destino na própria janela. ([#69](https://github.com/victoralecrim11/video-downloader-studio/pull/69))

## 1.1.49 - 23/12/2026

- Captura na aba do curso que já estiver aberta e aceita o endereço da página do curso, além do de uma aula. ([#68](https://github.com/victoralecrim11/video-downloader-studio/pull/68))

## 1.1.48 - 22/12/2026

- Alinha os botões da janela de captura e volta para o Studio quando ela termina. ([#67](https://github.com/victoralecrim11/video-downloader-studio/pull/67))

## 1.1.47 - 22/12/2026

- Captura usando o Chrome ou o Edge já aberto e com o seu login. ([#66](https://github.com/victoralecrim11/video-downloader-studio/pull/66))

## 1.1.46 - 22/12/2026

- Extensão 0.4.2: mostra as origens ignoradas e explica por que a exportação sem capturas não funciona. ([#65](https://github.com/victoralecrim11/video-downloader-studio/pull/65))

## 1.1.45 - 22/12/2026

- Adiciona **Nova janela**, para baixar em várias pastas ao mesmo tempo. ([#64](https://github.com/victoralecrim11/video-downloader-studio/pull/64))

## 1.1.44 - 22/12/2026

- Mostra a versão instalada no cabeçalho e nas Configurações. ([#63](https://github.com/victoralecrim11/video-downloader-studio/pull/63))

## 1.1.43 - 22/12/2026

- Verifica atualizações sem depender do limite de consultas da API do GitHub. ([#62](https://github.com/victoralecrim11/video-downloader-studio/pull/62))

## 1.1.42 - 21/12/2026

- Corrige a numeração das subpastas de módulos, que repetia o número já existente. ([#61](https://github.com/victoralecrim11/video-downloader-studio/pull/61))

## 1.1.41 - 21/12/2026

- Numera as subpastas dos módulos na ordem do curso e deixa usar o Studio durante a captura. ([#60](https://github.com/victoralecrim11/video-downloader-studio/pull/60))

## 1.1.40 - 21/12/2026

- Adiciona o botão **Capturar curso pelo navegador**, que lê a lista de aulas e traz os links prontos para baixar. ([#59](https://github.com/victoralecrim11/video-downloader-studio/pull/59))

## 1.1.39 - 21/12/2026

- Deixa de criar a subpasta "Conteúdo" nos cursos capturados. ([#58](https://github.com/victoralecrim11/video-downloader-studio/pull/58))

## 1.1.38 - 21/12/2026

- Adiciona o Course Scraper (Node e Playwright), alternativa à extensão para capturar cursos. ([#57](https://github.com/victoralecrim11/video-downloader-studio/pull/57))

## 1.1.37 - 21/12/2026

- Extensão 0.4.1: sugere as origens do player e da CDN da Bunny ao ler a estrutura do curso. ([#56](https://github.com/victoralecrim11/video-downloader-studio/pull/56))

## 1.1.36 - 21/12/2026

- Extensão 0.4.0: lê a estrutura do curso e guia a captura aula por aula. ([#54](https://github.com/victoralecrim11/video-downloader-studio/pull/54))

## 1.1.35 - 21/12/2026

- Evita que uma atualização de manutenção do .NET segure a publicação de novas versões. ([#55](https://github.com/victoralecrim11/video-downloader-studio/pull/55))

## 1.1.34 - 21/12/2026

- Remove links repetidos ao importar listas, em vez de recusar o arquivo. ([#53](https://github.com/victoralecrim11/video-downloader-studio/pull/53))

## 1.1.33 - 14/12/2026

- Instala os motores ausentes (FFmpeg, N_m3u8DL-RE e yt-dlp) pelo botão **Instalar dependências**. ([#49](https://github.com/victoralecrim11/video-downloader-studio/pull/49))
- Permite distribuir módulos manualmente e consulta também as playlists particulares do canal conectado. ([#50](https://github.com/victoralecrim11/video-downloader-studio/pull/50))
- Explica no resumo da publicação quando uma versão espera a revisão de licenças. ([#51](https://github.com/victoralecrim11/video-downloader-studio/pull/51), [#52](https://github.com/victoralecrim11/video-downloader-studio/pull/52))

## 1.1.29 - 14/12/2026

- Melhora o diagnóstico de origens HLS e DASH na extensão. ([#48](https://github.com/victoralecrim11/video-downloader-studio/pull/48))

## 1.1.28 - 13/12/2026

- Atualiza a lista logo após excluir uma playlist e alinha a seta do campo de busca. ([#47](https://github.com/victoralecrim11/video-downloader-studio/pull/47))

## 1.1.27 - 13/12/2026

- Leva a busca de playlists ao Windows e alinha as listas suspensas no Linux. ([#46](https://github.com/victoralecrim11/video-downloader-studio/pull/46))
- Reconhece os terminais Ptyxis e GNOME Console no atualizador do Linux. ([#46](https://github.com/victoralecrim11/video-downloader-studio/pull/46))

## 1.1.26 - 13/12/2026

- Adiciona a busca de playlists no Linux e o botão **Copiar comando de atualização**. ([#45](https://github.com/victoralecrim11/video-downloader-studio/pull/45))

## 1.1.25 - 13/12/2026

- Adiciona **Gerenciar playlists**, para remover vídeos de uma playlist ou excluí-la, e **Limpar tabela**. ([#44](https://github.com/victoralecrim11/video-downloader-studio/pull/44))

## 1.1.24 - 13/12/2026

- Aceita playlists com mais de 500 vídeos (até 5000). ([#43](https://github.com/victoralecrim11/video-downloader-studio/pull/43))

## 1.1.23 - 13/12/2026

- Baixa vídeos de páginas de outros sites, como Vimeo e Twitch, pelo yt-dlp. ([#41](https://github.com/victoralecrim11/video-downloader-studio/pull/41))
- Grava lives do YouTube que estão em playlists e não perde o final ao parar. ([#40](https://github.com/victoralecrim11/video-downloader-studio/pull/40))

## 1.1.21 - 13/12/2026

- Grava transmissões ao vivo em DASH. ([#39](https://github.com/victoralecrim11/video-downloader-studio/pull/39))
- Avisa quando a gravação ao vivo para no meio porque o servidor recusou o acesso. ([#42](https://github.com/victoralecrim11/video-downloader-studio/pull/42))

## 1.1.19 - 13/12/2026

- Mostra o motivo quando um link é recusado ou não existe mais (403, 404 e outros). ([#38](https://github.com/victoralecrim11/video-downloader-studio/pull/38))
- Remove o código antigo do projeto original que não entrava no aplicativo. ([#37](https://github.com/victoralecrim11/video-downloader-studio/pull/37))

## 1.1.17 - 13/12/2026

- Grava transmissões ao vivo HLS e do YouTube, com **Parar e salvar**. ([#34](https://github.com/victoralecrim11/video-downloader-studio/pull/34))
- Corrige abas cortadas e sobreposição no YouTube Studio (Windows). ([#36](https://github.com/victoralecrim11/video-downloader-studio/pull/36))

## 1.1.15 - 12/12/2026

- Detecta o tipo do link pelo conteúdo e repassa ao download os cabeçalhos capturados. Extensão 0.3.0. ([#35](https://github.com/victoralecrim11/video-downloader-studio/pull/35))

## 1.1.14 - 12/12/2026

- Adiciona os formatos MKV, WebM, MP3, M4A e Opus. ([#33](https://github.com/victoralecrim11/video-downloader-studio/pull/33))
- Extensão 0.2.0: captura DASH, vídeo e áudio diretos e permite cadastrar origens. ([#33](https://github.com/victoralecrim11/video-downloader-studio/pull/33))

## 1.1.13 - 12/12/2026

- Mantém a tabela e os botões principais visíveis em janelas baixas (Linux). ([#32](https://github.com/victoralecrim11/video-downloader-studio/pull/32))

## 1.1.12 - 12/12/2026

- Aproxima as edições Windows e Linux: formatos de saída, associação por ordem e consulta de vídeos do YouTube nas duas. ([#31](https://github.com/victoralecrim11/video-downloader-studio/pull/31))

## 1.1.11 - 12/12/2026

- Corrige listas suspensas, cores e layout em janelas menores (Windows). ([#30](https://github.com/victoralecrim11/video-downloader-studio/pull/30))

## 1.1.10 - 12/12/2026

- Padroniza os arquivos da release com o nome `video-downloader-studio`. ([#28](https://github.com/victoralecrim11/video-downloader-studio/pull/28), [#29](https://github.com/victoralecrim11/video-downloader-studio/pull/29))

## 1.1.8 - 12/12/2026

- Importa títulos em lote de um TXT, melhora a tabela do YouTube e suaviza o tema claro. ([#27](https://github.com/victoralecrim11/video-downloader-studio/pull/27))

## 1.1.7 - 12/12/2026

- Aceita DASH, arquivos diretos e vídeos do YouTube, com seleção do que baixar. ([#25](https://github.com/victoralecrim11/video-downloader-studio/pull/25))
- Renomeia os pacotes Linux para `video-downloader-studio`, com migração do nome antigo. ([#26](https://github.com/victoralecrim11/video-downloader-studio/pull/26))

## 1.1.5 - 11/12/2026

- Permite downloads simultâneos ilimitados no Linux. ([#24](https://github.com/victoralecrim11/video-downloader-studio/pull/24))

## 1.1.4 - 11/12/2026

- Detecta os MP4 da pasta escolhida e lembra o último destino. ([#23](https://github.com/victoralecrim11/video-downloader-studio/pull/23))
- Prepara os repositórios Linux assinados (Pacman, APT e DNF). ([#23](https://github.com/victoralecrim11/video-downloader-studio/pull/23))

## 1.1.3 - 11/12/2026

- Automatiza o download da atualização e a limpeza de instaladores antigos. ([#22](https://github.com/victoralecrim11/video-downloader-studio/pull/22))

## 1.1.2 - 11/12/2026

- Primeira release oficial, com publicação automática depois dos testes no Windows e no Linux ([#20](https://github.com/victoralecrim11/video-downloader-studio/pull/20), [#21](https://github.com/victoralecrim11/video-downloader-studio/pull/21)).
- Reúne a base do aplicativo: biblioteca e fila de downloads, extensão para Chrome e Edge, YouTube Studio, edição Linux em Avalonia e atualizador interno ([#1](https://github.com/victoralecrim11/video-downloader-studio/pull/1) a [#19](https://github.com/victoralecrim11/video-downloader-studio/pull/19)).
