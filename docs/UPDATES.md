# Atualizações e login Google

## Conectar com Google

Para criar o cliente OAuth e conectar pela primeira vez, siga [Configurar o login Google](GOOGLE-OAUTH.md).

O botão Conectar com Google reutiliza a configuração OAuth local, migra o cliente dos canais salvos de versões anteriores ou utiliza o cliente desktop incorporado no build. Na ausência de um cliente, use Configurar OAuth (.json) uma única vez. A configuração do cliente fica separada dos tokens, protegida por DPAPI (Windows) ou AES-GCM com chave no Secret Service (Linux). Desconectar remove a sessão ativa, não o cliente; Remover configuração OAuth apaga o cliente local depois de desconectar todos os canais. Os tokens podem expirar/revogar e exigir consentimento novamente.

Para permitir login direto desde a primeira instalação, o mantenedor configura uma credencial Google Cloud do tipo Desktop app, habilita YouTube Data API v3 e adiciona os usuários de teste, quando aplicável. No GitHub, configure Settings > Secrets and variables > Actions > New repository secret, com nome COURSE_STUDIO_OAUTH_DESKTOP_JSON e o conteúdo inteiro do arquivo JSON, não só o ID do cliente. Nunca use credenciais web, service account ou tokens de usuário. O cliente OAuth desktop é público: mesmo usando secret no CI, os valores incorporados ao executável são recuperáveis; a segurança usa o fluxo nativo PKCE e o consentimento do usuário, não o sigilo desse client_secret. Não publique o JSON diretamente no repositório. A configuração só é incorporada nos pacotes produzidos na main; PRs e branches de desenvolvimento não recebem o valor.

Para publicação local, defina a variável de ambiente CourseStudioOAuthConfig com caminho absoluto de um JSON desktop autorizado antes de chamar o script de publish. Sem configuração incorporada, o botão continua funcional para clientes locais existentes.

### Se o Google pedir confirmação de identidade

- **Conectar com Google** tenta primeiro restaurar a sessão salva; se já estiver conectado, não inicia outro login. **Adicionar conta Google** abre a seleção de conta sem forçar a tela de consentimento. O Google ainda pode solicitar consentimento quando necessário.
- **Renovar permissões** solicita explicitamente novo consentimento para recuperar um refresh token perdido ou expirado; se houver canal salvo selecionado, o canal retornado deve corresponder ao escolhido.
- Em **Navegador para login**, escolha o navegador padrão do sistema, Chrome, Edge ou Firefox (instalações convencionais detectadas). Use seu perfil normal; não é necessário mudar o navegador padrão. O aplicativo usa o receptor local e PKCE do SDK, com até 15 minutos e cancelamento.
- O código de segurança Android, a chave de acesso e os demais métodos de confirmação são gerenciados exclusivamente pelo Google. O Studio não recebe nem valida esses códigos. Se a confirmação falhar também em https://myaccount.google.com/security, siga a ajuda oficial: https://support.google.com/accounts/answer/6046815?hl=pt-BR e https://support.google.com/accounts/answer/185834?hl=pt-BR. Não remova suas sessões locais para tentar resolver esse erro.
- Projetos OAuth externos com status **Em teste** podem emitir tokens de renovação de sete dias para os escopos do YouTube. Alterar o status de publicação é uma decisão do mantenedor e pode exigir verificação do Google; não é uma forma de desativar a confirmação de identidade.

## Atualizador

A versão instalada aparece no cabeçalho do Studio, em todas as abas, e em Configurações como **Versão instalada**, no Windows e no Linux.

A consulta lê o arquivo `SHA256SUMS.txt` da última release estável pelo endereço público de download (`releases/latest/download/SHA256SUMS.txt`), que não usa a API REST do GitHub e, por isso, não consome a cota de 60 consultas por hora por IP. O redirecionamento informa a versão, o arquivo informa o SHA-256 de cada pacote e o tamanho vem do cabeçalho do próprio pacote. A API continua apenas como reserva, quando esse caminho não dá uma resposta definitiva (por exemplo, repositório renomeado). Todas as releases precisam continuar publicando `SHA256SUMS.txt`. Versões instaladas anteriores a essa mudança ainda consultam somente a API até serem atualizadas. A instalação de motores externos (FFmpeg, N_m3u8DL-RE e yt-dlp) também continua usando a API.

Na reserva pela API, a consulta distingue ausência de release oficial (HTTP 404), ausência de atualização compatível, limite da API (HTTP 403 com cota esgotada ou 429), acesso recusado, indisponibilidade, falha de rede e resposta inválida. Quando a cota se esgota, exibe o horário de nova tentativa informado pelo GitHub e evita novas consultas até esse horário durante a execução do Studio. Não use tokens pessoais embutidos. A página de releases pode abrir normalmente mesmo quando a API está temporariamente limitada. Builds do Actions não são releases estáveis.

A consulta automática usa apenas GitHub Releases oficial. Ela roda ao abrir o Studio e se repete com ele aberto: a cada 15 minutos, ao voltar para a janela depois de 5 minutos e 2 minutos depois de uma falha. Quando há versão nova, uma faixa verde aparece no topo com Ver atualização e Depois. Um pacote já baixado ou uma transferência em andamento não são interrompidos. Configurações > Verificar atualizações consulta novamente. O aplicativo compara a versão numérica, ignora prévias/rascunhos e seleciona o formato instalado (Windows EXE ou ZIP, Linux tar.gz, AppImage, Arch ou DEB). Ao clicar em Baixar atualização verificada, o pacote é baixado automaticamente no cache do usuário; ZIP/TAR.GZ legados pedem um destino separado para preservar a instalação portátil anterior. O pacote fica em CourseDownloaderStudio-vX.Y.Z; uma cópia existente é reutilizada somente após revalidação de tamanho e SHA-256, sem sobrescrever arquivos divergentes. O download confere o tamanho e o SHA-256 publicados na release; pacote parcial, alterado ou sem digest é recusado. Baixar não instala nem executa o pacote. SHA-256 protege a integridade em relação ao release; não equivale a assinatura independente do mantenedor.

### Aplicar a atualização pelo Studio

Após baixar, o botão **Instalar atualização** fica habilitado nos formatos suportados. A tabela da biblioteca é guardada ao fechar e volta quando o Studio reabre; finalize downloads e uploads antes de usar. O aplicativo copia o pacote para uma pasta temporária privada e verifica novamente tamanho e SHA-256. Nos formatos de substituição ou gerenciador de pacotes, só abre o instalador após validar o fechamento normal e salvar a fila. O processo externo aguarda a saída do Studio e verifica mais uma vez o pacote.

| Formato | Ação |
| --- | --- |
| Windows EXE único | Substituição pelo PowerShell e backup do executável anterior na mesma pasta, usando File.Replace. |
| Arch/CachyOS | Terminal gráfico com sudo pacman -U; exige consentimento e autenticação normais do sistema. |
| Debian/Ubuntu/Kubuntu/Mint | Terminal gráfico com sudo apt install; exige consentimento e autenticação normais do sistema. |
| Fedora (RPM) | Não instala: a consulta informa se há versão nova e mostra o comando `sudo dnf upgrade --refresh video-downloader-studio`. |
| AppImage | Substituição do arquivo e backup ao lado do original, sem sudo. |
| Windows ZIP / Linux TAR.GZ | Extração em uma pasta nova `CourseDownloaderStudio-VERSÃO` ao lado do pacote baixado; preserva a instalação anterior. O Studio exibe o caminho do novo executável. |

Para Arch e DEB, o Studio abre o primeiro terminal gráfico encontrado entre Konsole (KDE, Kubuntu), GNOME Terminal, Ptyxis (padrão no Fedora 41+ e Ubuntu 25.10+), GNOME Console (kgx), Xfce Terminal, MATE Terminal e xterm. Se nenhum deles existir, usa o terminal padrão do sistema (`x-terminal-emulator`, presente no Debian, Ubuntu e Linux Mint).

O instalador tenta reabrir o Studio depois de uma atualização bem-sucedida dos formatos de substituição e gerenciador de pacotes. Em caso de falha, mantenha a versão anterior e confira a saída. Nos formatos Arch/DEB, a transação substitui o pacote antigo e remove os arquivos obsoletos gerenciados pelo pacote; dependências compartilhadas e dados pessoais são preservados. No próximo início, os instaladores obsoletos do cache automático são removidos; pacotes salvos manualmente, backups de segurança e dados pessoais não são apagados. A instalação nunca ignora regras de assinatura do gerenciador de pacotes nem tenta obter privilégios silenciosamente. Se não houver terminal compatível, se o destino estiver protegido ou se o fechamento for cancelado, use a instalação manual. Em EXE/AppImage, preserve o backup até confirmar o funcionamento da nova versão; não há rollback automático após a inicialização. Pacotes Arch/DEB dependem dos mecanismos da distribuição para recuperação. Não são alterados vídeos, configurações ou credenciais pessoais.

Para ZIP/TAR.GZ, a extração valida caminhos, recusa links e arquivos especiais, limita o tamanho expandido e não sobrescreve uma pasta existente. Após a extração, feche a edição anterior e abra o novo executável. Se usar Native Messaging, registre novamente o host no novo caminho quando aplicável. O instalador não muda atalhos nem transfere arquivos pessoais da pasta antiga. A validação entre releases oficiais permanece necessária.

## Publicação oficial

A distribuição Windows usa motores externos. Antes de migrar de uma build antiga com motores incorporados, instale FFmpeg e N_m3u8DL-RE de acordo com [PORTABLE.md](PORTABLE.md). A nova tag não deve conter os binários herdados. O workflow rejeita esses executáveis na árvore de fontes e nos assets de distribuição; não considere builds antigas candidatas à publicação.

### Publicação contínua

O workflow **Prepare official release (automatic or manual)** é disparado após a conclusão dos pipelines Windows e Linux de pushes ou execuções manuais na main. Ele identifica dois runs aprovados do mesmo SHA, confere a versão, metadados e integridade dos pacotes e prepara os assets. Não utiliza builds de PRs, branches externas ou commits superados por uma main mais recente. Uma falha de CI impede a publicação; um segundo evento de conclusão não substitui uma release já publicada.

A versão inicial da automação é 1.1.1 (primeiro commit da main após 3c8530a); os próximos commits incrementam o patch de forma determinística pelo histórico first-parent. Commits que só registram o changelog (linha `Changelog-Release:` na mensagem) não contam. O script `python scripts/ci-release-version.py --apply` aplica a versão aos dois projetos e ao Directory.Build.props no checkout de build, com histórico completo; a versão não é gravada na main. A versão gravada nos csproj do código-fonte é a base da série; para reproduzir um tag oficial, faça checkout com histórico completo e execute esse comando antes do build. Os pipelines verificam a versão real dos executáveis e os metadados dos pacotes.

Quando o inventário de licenças muda, a execução gera **Studio-release-review**, incluindo `REVIEW-FINGERPRINT.txt`, e não publica. Depois de revisar as dependências, avisos e fontes correspondentes dos formatos incluídos, o mantenedor configura em Settings > Secrets and variables > Actions > Variables a variável de repositório `STUDIO_RELEASE_APPROVED_FINGERPRINT` com o SHA-256 exato do inventário aprovado. Não é uma senha e não é uma aprovação automática. O fingerprint também abrange as políticas de empacotamento; alterações de dependências, runtime, avisos ou políticas bloqueiam novamente a publicação até revisão do novo inventário. Atualizações só do patch do runtime .NET não mudam o fingerprint. A aprovação do OAuth foi confirmada pelo mantenedor em 11/12/2026; não implica aprovação de licenças de terceiros.

Com o fingerprint aprovado, a automação cria o rascunho, verifica os digests dos assets enviados ao GitHub e publica uma release estável. Para publicar uma versão que estava retida, depois de atualizar a variável, execute novamente um dos dois CIs da main (o outro run aprovado do mesmo commit é reaproveitado) ou faça um novo push. Não reutilize um fingerprint sem revisar os componentes. Caso a publicação seja interrompida após criar um rascunho, revise o rascunho manualmente; não haverá sobrescrita automática. Commits rapidamente superados podem não receber release, para que o atualizador não retroceda.

### Changelog e README

O [CHANGELOG.md](../CHANGELOG.md) guarda todas as versões publicadas. Depois de cada release, o workflow **Changelog e README** (`.github/workflows/changelog.yml`) executa `scripts/update-changelog.py`, que:

1. acha as releases que ainda não estão no changelog e lista as PRs de cada uma pelo histórico da main;
2. acrescenta a versão no topo, com a data e o link de cada PR;
3. atualiza no README a versão atual, a versão da extensão e a seção **O que mudou**, com as cinco versões mais recentes;
4. grava as duas mudanças num commit na main. Esse commit não gera release nem muda a numeração.

Para escolher o texto, inclua na descrição da PR uma seção assim; sem ela, vale o título da PR:

```markdown
## Changelog

- Adiciona ...
- Corrige ...
```

Se outra PR entrar na main antes do registro, o workflow não grava nada e a release seguinte registra as duas versões. Para refazer, use **Run workflow** na aba Actions. Versões já registradas não são reescritas: corrija o texto direto no CHANGELOG.md. No README, não edite os trechos entre os comentários `inicio` e `fim`; para refazê-los na sua cópia, execute `python scripts/update-changelog.py`.

### Modo manual e formatos

O modo manual continua disponível: `prepare_only=true` gera apenas um artefato de revisão; `prepare_only=false` exige `licenses_reviewed=true` e cria somente um rascunho. AppImage fica fora por padrão, inclusive no modo automático, até a revisão separada do runtime. A distribuição inclui Windows EXE/ZIP, Linux single-file/TAR.GZ/Arch/DEB, extensão, avisos e SHA256SUMS.txt. Não existe token GitHub distribuído ao cliente.

A primeira revisão com atualizador é 1.1.0; versões anteriores podem exigir a primeira instalação manual devido à mudança de nome do repositório. Os identificadores de dados e pacotes continuam iguais.

No Linux portátil, a distribuição single-file usa o asset `video-downloader-studio-linux-x64-single` (ELF x64). A instalação automática substitui o executável reconhecido após encerrar o Studio e mantém backup, sem sudo. Builds multifile antigas continuam consultando `video-downloader-studio-linux-x64.tar.gz`, que agora contém o executável único e documentação; Arch/DEB e AppImage mantêm seus próprios formatos.

## Atualizações pelos gerenciadores Linux

Os canais Pacman, APT e DNF estão publicados desde a v1.1.25 e usam pacotes assinados, separados do atualizador interno. Com o repositório configurado, a instalação nativa atualiza pelo terminal: `sudo pacman -Syu` (Arch/CachyOS), `sudo apt update && sudo apt full-upgrade` (Debian, Ubuntu, Kubuntu, Mint) ou `sudo dnf upgrade --refresh video-downloader-studio` (Fedora). Em instalações por pacote, Configurações > **Copiar comando de atualização** copia o comando certo. A edição RPM do Fedora só é atualizada pelo DNF. Consulte [Repositórios Linux](LINUX-REPOSITORIES.md) para configuração, fingerprint da chave e versões suportadas.

## Tabela preservada entre versões

Desde a v1.1.52, a tabela da biblioteca (títulos, ordem, módulos, links, aulas ainda não baixadas e formato escolhido) é gravada após cada alteração e ao fechar, em `CourseDownloaderStudio/library-table.bin` no perfil do usuário (`avalonia-linux/library-table.bin` no Linux). O arquivo fica fora da pasta do programa, por isso sobrevive à troca de versão, e é protegido pela conta do Windows (DPAPI) ou pelo cofre Secret Service no Linux, porque os links podem conter credenciais temporárias.

- Ao reabrir, o Studio confere os arquivos na pasta e recalcula a situação de cada aula; downloads interrompidos voltam para a fila.
- **Limpar tabela** apaga também a cópia guardada e esvazia o nome do curso e o módulo padrão. A pasta de destino fica. Na abertura seguinte, os MP4 da pasta voltam a ser procurados.
- Se a cópia não puder ser lida, ela é preservada e o Studio avisa; só é substituída ao importar outra lista ou limpar a tabela.
- A tabela das janelas extras (**Nova janela**) não é guardada; a fila do YouTube delas é.
- As versões anteriores não gravavam a tabela: ao sair de uma delas, exporte a lista em JSON antes de atualizar.

## Interface da biblioteca

A preferência da pasta de destino é independente da instalação e do cache de atualizações; o arquivo library-destination.json fica no diretório de dados por usuário.

Em Colar links e títulos, use Importar TXT para abrir o arquivo no editor, revise o conteúdo e confirme a importação. Listas sem URLs devem ser usadas em edição de títulos em lote. A tabela tem rolagem própria; Acompanhar vídeo ativo leva à próxima aula iniciada e pode ser desligado. Passe o mouse sobre as abas e opções para consultar a ajuda contextual.

### Migração dos nomes dos assets

Os arquivos novos da release usam video-downloader-studio-* e video-downloader-capture-chrome-edge.zip. O atualizador novo reconhece também os nomes históricos e prefere os atuais. Versões portáteis anteriores à migração precisam de uma atualização manual única, usando os assets da release oficial e SHA256SUMS.txt; as instalações via Pacman/APT/DNF continuam recebendo atualizações normalmente. As releases antigas e seus hashes não são alterados. A identidade do assembly, a raiz interna do TAR e os diretórios de dados permanecem compatíveis.
