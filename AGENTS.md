# Como trabalhar neste projeto

Instruções para agentes de IA (Google Antigravity, Codex e outros) que trabalham no Video Downloader Studio a pedido do Victor, o mantenedor. O repositório é público: não escreva aqui segredos, caminhos pessoais nem conteúdo de notas privadas.

## Regras principais

- Responda, documente e escreva commits e PRs em português do Brasil, de forma curta e direta.
- Não invente resultados, versões, datas ou testes. Diga sempre o que foi testado e o que não foi. CI verde não é teste em uso real.
- Faça só o que foi pedido. Se achar outro problema, avise em vez de corrigir junto.
- Corrija a causa do erro, não o sintoma, e crie um teste que falhe sem a correção, nos dois sistemas quando a tela muda. Depois acrescente o erro em `tests/release/test_known_regressions.py`: esse teste falha se a verificação de um erro antigo sumir do Windows ou do Linux.
- Confira Windows e Linux em toda mudança. As duas interfaces são separadas e precisam ter o mesmo comportamento.
- Trabalhe só com conteúdo próprio ou autorizado. O Studio não contorna DRM nem controle de acesso. Nos testes, use mídia sintética e servidores locais.
- Peça autorização antes de: enviar vídeo real ao YouTube, mudar conta ou canal, apagar dados do usuário ou fazer algo que não dá para desfazer.
- Nunca grave no repositório tokens, cookies, credenciais OAuth, `.env`, URLs privadas nem o JSON de um curso capturado (ele leva cookies da sessão).

## Antes de começar

1. Atualize a `main` (`git fetch origin main`). Depois de cada release, um robô grava nela um commit de changelog.
2. Veja as PRs e branches abertas. Outro agente pode estar na mesma tarefa: se houver sobreposição, avise o Victor antes de continuar.
3. Leia o `README.md`, as versões recentes do `CHANGELOG.md` e o guia de `docs/` ligado à tarefa.
4. Se tiver acesso ao Obsidian do Victor, leia lá o estado atual, as decisões e as armadilhas do Studio.

## Mapa do código

| Caminho | O que é |
| --- | --- |
| `src/CourseDownloader.Core/` | Regras de negócio: fila, motores, captura, união, atualizador. Regra nova entra aqui, com teste. |
| `src/CourseDownloader.Desktop/` | Interface do Windows (WPF). |
| `src/CourseDownloader.Avalonia/` | Interface do Linux (Avalonia). **Não está na `CourseDownloader.sln`.** |
| `src/Shared/` | Login Google e ícone, usados pelas duas interfaces. |
| `tools/course-scraper/` | Captura de cursos pelo navegador (Node + `playwright-core`). O Studio baixa estes arquivos da tag da própria versão. |
| `extensions/course-downloader-capture/` | Extensão opcional do navegador. O caminho principal é a captura pelo navegador. |
| `tests/CourseDownloader.SmokeTests/` | Testes do Core: um programa de console, não use `dotnet test`. |
| `tests/release/` | Testes de versão, changelog e licença (Python). |
| `N_m3u8DL_RE_GUI.Core/` | Código herdado, compilado pelo Core por link. Não mova. |

O projeto se chamava Course Downloader Studio. Não renomeie executáveis, pastas de dados, pacotes nem o host nativo: as instalações existentes dependem desses nomes.

## Compilar e testar

Requisitos: SDK .NET 10, FFmpeg, Python 3 e Node.js 20 ou mais novo.

Windows (PowerShell):

```powershell
dotnet build CourseDownloader.sln -c Release
dotnet build src/CourseDownloader.Avalonia/CourseDownloader.Avalonia.csproj -c Release
$env:COURSE_STUDIO_TEST_FFMPEG = (Get-Command ffmpeg.exe -CommandType Application | Select-Object -First 1).Source
dotnet run --project tests/CourseDownloader.SmokeTests -c Release --no-build
```

Regressão da interface WPF, só no Windows. Sai com código 0 quando passa:

```powershell
$env:COURSE_STUDIO_TEST_LOG = Join-Path $env:TEMP "studio-wpf-verify.txt"
$p = Start-Process "src/CourseDownloader.Desktop/bin/Release/net10.0-windows/CourseDownloaderStudio.exe" -ArgumentList "--verify-import" -PassThru -Wait
$p.ExitCode; Get-Content $env:COURSE_STUDIO_TEST_LOG
```

Linux:

```bash
dotnet build src/CourseDownloader.Avalonia/CourseDownloader.Avalonia.csproj -c Release
dotnet build CourseDownloader.sln -c Release -p:EnableWindowsTargeting=true   # só compila o WPF, não abre
COURSE_STUDIO_TEST_FFMPEG="$(command -v ffmpeg)" dotnet run --project tests/CourseDownloader.SmokeTests -c Release --no-build
xvfb-run -a dotnet run --project src/CourseDownloader.Avalonia -c Release --no-build -- --verify-ui
```

Conforme o que mudou, nos dois sistemas:

```bash
python -m unittest discover -s tests/release -p "test_*.py"     # scripts, versão, changelog (no Linux, python3)
cd tools/course-scraper && npm ci && npm test                   # captura de cursos; usa o Chrome instalado
```

Os testes da captura com navegador rodam vários ao mesmo tempo, cada um no próprio processo (um por núcleo no Windows e um e meio no Linux, porque acima disso os testes falham por lentidão; `COURSE_SCRAPER_JOBS=1` roda um por vez). Para repetir só um, com a saída completa: `COURSE_SCRAPER_TEST="nome exato do teste" node course-scraper.test.js`. Teste novo deve ter servidor, pasta temporária e perfil próprios. Se um passar de um minuto, divida-o: o mais longo define o tempo de todos.

Os testes da extensão estão no comando `node --test` do `README.md`; se mexer na detecção ou no download dela, rode também `tests/browser/extension-detect.cjs` (navegador real, fora do CI; o uso está no topo do arquivo). Enquanto corrige, repita só o que falhou; rode tudo uma vez no fim.

## Branch, PR e merge

1. Uma branch por tarefa, criada da `main` atualizada. Commit direto na `main` só quando o Victor pedir naquela tarefa. Nunca use `push --force` nem reescreva histórico.
2. Abra a PR para a `main` com: o problema, o que mudou, o que foi testado, o que não foi e a seção de changelog.
3. **Toda PR leva a seção `## Changelog`**, com itens em português na voz "Adiciona", "Corrige" ou "Melhora". Eles viram o texto da release; sem a seção, entra o título da PR. A lista termina na primeira linha que não é item.

   ```markdown
   ## Changelog

   - Corrige a velocidade da união de vídeos, que ficava em "—" ao trocar de aula
   ```

4. Espere os testes. O **Course Studio CI** (Windows) roda em toda PR; o **Course Studio Linux preview**, só quando a mudança toca nos caminhos dele. Se não aparecerem, dispare os dois à mão na branch: `gh workflow run course-studio-ci.yml --ref <branch>` e `gh workflow run course-studio-linux.yml --ref <branch>`. Mudança em `tools/course-scraper/` ou `extensions/` também precisa do **Course capture** (`course-capture.yml`), que testa a captura no Windows e no Linux.
5. O Victor já autorizou abrir a PR, testar e fazer o merge neste projeto sem perguntar a cada vez, **só com os testes passando**. Se a ferramenta bloquear o merge, peça a confirmação dele; não contorne.
6. Nunca desative, pule ou afrouxe um teste para o CI passar. Se algo quebrar depois do merge, corrija em outra branch e outra PR.

## Release

- Cada merge na `main` publica uma versão sozinho, depois que os testes de Windows e Linux passam. Não crie tag nem release à mão e não mude o número da versão: `1.1.1` nos projetos é só a base.
- Acompanhe até o fim: os dois CIs, **Prepare official release** e **Changelog e README**.
- Não edite à mão o `CHANGELOG.md` nem os trechos do `README.md` entre os marcadores `versao`, `extensao` e `novidades` (`<!-- nome:inicio -->` a `<!-- nome:fim -->`). Não use a linha `Changelog-Release:` em commits.
- Toda release precisa conter `SHA256SUMS.txt`: o atualizador do Studio depende dele.

### Trava de licenças

A release para quando muda algo coberto pela revisão de licenças: dependências, arquivos `.csproj`, `Directory.Build.props`, `LICENSE`, `docs/THIRD-PARTY.md`, `docs/licenses/`, `packaging/linux/` (inclusive o ícone), os scripts de publicação e pacote, e os workflows `course-studio-ci.yml`, `course-studio-linux.yml` e `prepare-release.yml`. A lista exata está em `scripts/release-license-fingerprint.py`.

- Evite mexer nesses arquivos sem necessidade. Se precisar, avise o Victor antes do merge.
- **Nunca altere a variável `STUDIO_RELEASE_APPROVED_FINGERPRINT` nem contorne a trava.** Só o Victor aprova.
- Quando ela parar a release, explique o que mudou e passe a ele o valor "Dependency review fingerprint" do log. Ele deve colar sem espaço no final. Depois, repita a execução.

## Armadilhas conhecidas

Git:
- `docs/` está no `.gitignore`: arquivo novo ali precisa de `git add -f <arquivo>`. Pastas `release/` também são ignoradas. Nunca use `git add -f` numa pasta inteira de `tests/`, porque leva `bin/` e `obj/` junto.
- Sem uma pasta `~/.config`, o Studio no Linux grava `CourseDownloaderStudio/` na pasta atual. Confira o `git status` antes do commit.

Windows (WPF):
- `ShowDialog` trava todas as janelas do Studio. Em janela que fica aberta por muito tempo, use `Show`.
- Botão criado em código herda a margem `0,0,8,6`: defina `Margin` em todos os botões da linha.
- O `TabPanel` ignora a `Margin` do `TabItem`: o espaço vai dentro do template.
- Em teste, espere a `Task` da operação, nunca um `DispatcherTimer`, que já travou o CI.
- Janela auxiliar alta passa por `WindowFocus.Fit` (Windows) ou `WindowFocus.FitToScreen` (Linux): com escala de 125% num notebook, até o tamanho mínimo pode passar da tela e esconder os botões.

Janelas, nos dois sistemas:
- Nos textos da tela, cada item é "vídeo", nunca "aula" (`tests/release/test_visible_texts.py` confere). O campo `aulas` do JSON, a pasta `.aulas` e os eventos do capturador não mudam.
- Toda janela pode ser aumentada e reduzida. Depois de definir o conteúdo, chame `WindowResize.Enable` (ou `EnableNotice` nos avisos) e use `WindowResize.Body` no lugar de `Content`. `MinWidth` e `MinHeight` declarados são o tamanho em que nada rola.
- As janelas de captura e de detecção não têm dona (`WindowFocus.ShowBeside`): com dona, minimizar o Studio leva as duas. Por isso, quem fecha o Studio precisa fechá-las (`CloseSiteWindows`).
- Fechar com captura, detecção, download ou envio em andamento esconde as janelas (`StudioTray`) em vez de parar o trabalho. Aviso que pode surgir durante o trabalho no Linux chama `StudioTray.EnsureVisible` antes do `ShowDialog`, porque o Avalonia não abre diálogo sobre janela escondida.

Linux (Avalonia):
- `Opened` se repete quando a janela volta do segundo plano: o que deve rodar uma vez só vai em `OnFirstOpened`.
- Trocar de aba com o cursor num campo de texto derruba o app. Dê foco ao `TabItem` antes de mudar o `SelectedIndex`.
- Com o IBus, o Avalonia 11.3 perde as teclas de acento. `LinuxInputMethod` desliga essa ponte; para testar digitação de verdade, use `xdotool` com `ibus-daemon` e teclado `br`.
- O `DataGrid` deixa linhas antigas por cima das novas quando a lista cresce ou perde itens no meio com o foco numa linha. Na detecção, `ShowRows` tira o foco da linha, troca todas de uma vez (`Reset`) e devolve o foco.
- Lista suspensa usa `Placement=BottomEdgeAlignedLeft`; `Bottom` a deixa fora do lugar.
- Arrastar arquivos para a janela só existe no Windows. O Avalonia 11.3 não recebe arquivos no X11, e migrar para o 12 aciona a trava de licenças.

Downloads e união:
- Não use `--concurrent-download` no N_m3u8DL-RE: na 0.5.1 ele perdeu faixas de áudio ou vídeo e terminou sem erro.
- O N_m3u8DL-RE pode sair com código 0 mesmo com a gravação interrompida. Confira o resultado, não só o código.
- Com a saída redirecionada, o N_m3u8DL-RE 0.6.0 não quebra linhas. A leitura fica em `EngineOutput.cs`.
- O YouTube recusa a rede por excesso de pedidos ("not a bot"). Não aumente o número de consultas por vídeo nem tire o intervalo e a pausa de `YouTubePace`.
- FFmpeg, N_m3u8DL-RE e yt-dlp não vão dentro do pacote, por causa das licenças.
- Aulas compatíveis são unidas por cópia, sem recodificar. Não volte a converter o curso todo por causa de uma aula diferente.
- Operação nova que grave na pasta do curso deve reservar a pasta com `DestinationClaims`, porque outra janela pode estar usando.
- O Studio só apaga arquivos que ele mesmo criou. "Limpar tabela" nunca apaga vídeos.

Captura de cursos:
- O Chrome não aceita automação no perfil padrão. O capturador usa o navegador já aberto ou um perfil próprio.
- O JSON sempre traz o módulo de cada aula. Usar subpastas é escolha da hora de baixar.
- O formato do endereço não diz se ele é de um módulo ou de uma aula. Confira com a lista da página (`isListedLesson` e `addPage`, no `course-scraper.js`).
- Não use os cliques do Playwright (`locator.click`, `page.mouse`): eles trazem o navegador para a frente do programa em uso. Clique por dentro da página (`press`, no `course-scraper.js`).
- Na detecção automática, a aula em dúvida é conferida na hora (`settle`), e não numa segunda passada, e nenhuma aula anterior é reaberta. `parar` encerra a procura, mas o capturador continua vivo com os links até a escolha.
- Quando o site para de entregar os vídeos (429, recusa, erro na página, login), a detecção automática espera, tenta a mesma aula com uma aba só e, se não der, para com o motivo (`siteTrouble` e `rest`). Não troque isso por insistência, mais abas ou disfarce da automação.
- Vídeo com DRM só recebe um aviso. Não procure alternativa sem proteção.

## Ao terminar

Avise o Victor com: o resultado, o link da PR, a versão publicada, o que foi testado e o que ele ainda precisa conferir no computador dele.

Depois, documente nos três lugares, se as conexões estiverem disponíveis. Se faltar alguma, diga qual ficou pendente e entregue o texto pronto.

- **Obsidian** (fonte principal): siga o `AGENTS.md` do próprio cofre. Crie um checkpoint do Studio e atualize o estado atual, os próximos passos e o diário do dia. Bug resolvido entra na nota de bugs que já existe para o assunto.
- **AI Brain:** atualize uma nota existente do Studio em vez de criar outra. O plano tem limite de 100 notas, somando todos os projetos. Não apague notas sem o Victor confirmar a lista.
- **Notion:** uma página por entrega no banco **Checkpoints**, ligada ao projeto. Pendências vão na página de roadmap do Studio.

Notas do Obsidian marcadas como `private` ou `restricted` não vão para o AI Brain, o Notion, o GitHub nem outro serviço.

Se descobrir uma armadilha nova ou se um comando daqui mudar, atualize este arquivo na mesma PR. Mantenha-o abaixo de 24.000 bytes, porque o Antigravity corta o que passar disso.
