# Repositórios Linux assinados (x86_64)

O Studio mantém o mesmo aplicativo e identificador de pacote em todos os formatos. Os repositórios abaixo são próprios do projeto, não fazem parte dos repositórios oficiais das distribuições.

**Situação:** ativos e publicados em https://victoralecrim11.github.io/video-downloader-studio/ desde a v1.1.25. A workflow `Signed Linux package repositories` roda depois de cada release estável, instala o pacote pelos repositórios em contêineres Arch, Debian 13, Ubuntu 24.04, Ubuntu 26.04 e Fedora 44 (sem desligar verificação de assinatura) e só então publica no GitHub Pages. Fingerprint da chave de assinatura:

```text
A082E68B63055EDF5AAA062957FFA837E15AB2FA
```

| Distribuição | Formato | Instalação após configurar | Atualização |
| --- | --- | --- | --- |
| Arch/CachyOS/Manjaro | pkg.tar.zst | sudo pacman -Syu video-downloader-studio | sudo pacman -Syu |
| Debian 13 / Ubuntu 24.04+ / Kubuntu 24.04+ / Linux Mint 22/27 | DEB | sudo apt update && sudo apt install video-downloader-studio | sudo apt update && sudo apt full-upgrade |
| Fedora 44 | RPM | sudo dnf install video-downloader-studio | sudo dnf upgrade --refresh video-downloader-studio |

Kubuntu, Xubuntu, Pop!_OS e Linux Mint usam o repositório APT (o script detecta `/etc/debian_version`). O pacote DEB declara as alternativas ICU 78, 76, 74 e 72. Linux Mint 27 (base Ubuntu 26.04) usa ICU 78; Ubuntu 22.04 (ICU 70) e derivados antigos não instalam; use um binário portátil compatível nesses casos. Novas versões do ICU devem ser validadas e adicionadas explicitamente. Fedora usa o repositório DNF (o script detecta `/etc/fedora-release`); RHEL, Alma, Rocky e openSUSE não são configurados automaticamente. A validação CI usa contêineres Arch, Debian 13, Ubuntu 24.04, Ubuntu 26.04 e Fedora 44. Isso não certifica todas as versões, outros derivados, ARM, nem o ambiente gráfico de cada distribuição. Fedora pode exigir uma instalação de FFmpeg com suporte aos codecs desejados para compilação; o RPM depende de /usr/bin/ffmpeg, não força um repositório de codecs de terceiros. N_m3u8DL-RE permanece externo.


> A compatibilidade com Mint 27 depende de uma release que inclua a alternativa `libicu78`. O pacote oficial v1.1.63 ainda não a declara. Não force a instalação de ICU de outra distribuição.

## Instalação pelo usuário

Como usuário normal (não root), baixe o script do repositório, revise-o e execute com o fingerprint acima:

```bash
curl -fsSLO https://raw.githubusercontent.com/victoralecrim11/video-downloader-studio/main/scripts/configure-linux-repository.sh
less configure-linux-repository.sh
bash configure-linux-repository.sh A082E68B63055EDF5AAA062957FFA837E15AB2FA
```

O script recusa chave diferente, instala apenas a chave pública e configura o gerenciador detectado, usando sudo normal. Depois feche o Studio e execute o comando de instalação da tabela. Em Arch, não execute pacman -Sy isoladamente (evita atualização parcial). Após a instalação inicial, as atualizações chegam pelos comandos habituais do sistema (`sudo pacman -Syu`, `sudo apt full-upgrade`, `sudo dnf upgrade`), junto com o resto do sistema ou isoladamente.

### Atualizador interno x terminal

| Instalação | Botão Verificar atualizações | Terminal |
| --- | --- | --- |
| Arch/CachyOS (pacote) | Baixa o pkg.tar.zst da release e abre um terminal com `sudo pacman -U` | `sudo pacman -Syu` com o repositório configurado |
| Debian/Ubuntu/Kubuntu (pacote) | Baixa o .deb da release e abre um terminal com `sudo apt install` | `sudo apt update && sudo apt full-upgrade` com o repositório configurado |
| Fedora (RPM) | Só informa se há versão nova; não instala RPM | `sudo dnf upgrade --refresh video-downloader-studio` |
| Binário portátil / TAR.GZ / AppImage | Substitui ou extrai sem sudo | Não se aplica |

Nas instalações por pacote, o botão **Copiar comando de atualização** (aba Configurações) copia o comando certo para o terminal. O terminal gráfico usado pelo atualizador interno é procurado entre konsole, gnome-terminal, ptyxis, kgx, xfce4-terminal e xterm; se nenhum existir, use o comando do terminal.

Para atualizar uma instalação nativa já existente, não é necessário desinstalá-la: o gerenciador migra o pacote antigo para video-downloader-studio. Em Arch/CachyOS, aceite a substituição em pacman -Syu. Em APT, sudo apt full-upgrade instala o novo pacote via pacote transitório; em Fedora, sudo dnf upgrade usa Obsoletes. O caminho /opt/course-downloader-studio, os dados e o comando antigo continuam compatíveis. O novo comando é video-downloader-studio. Não apague a pasta de dados do usuário. Em caso de metadados desatualizados após nova publicação, atualize os índices (`--refresh` no DNF, `apt update` no APT) e tente novamente. A chave não é importada automaticamente sem verificação do fingerprint.

## Remoção

Desinstale com sudo pacman -R video-downloader-studio, sudo apt remove video-downloader-studio course-downloader-studio ou sudo dnf remove video-downloader-studio. Para desativar o repositório, remova somente a seção [video-downloader-studio] de /etc/pacman.conf, ou o arquivo /etc/apt/sources.list.d/video-downloader-studio.sources, ou /etc/yum.repos.d/video-downloader-studio.repo. Remova a chave específica se não for mais usada. Os vídeos, o OAuth e as preferências permanecem separados. Nunca desabilite a verificação de assinatura para resolver problemas de configuração.

## Ativação pelo mantenedor (feita)

Estes passos já foram concluídos (chave dedicada, secret, variáveis e GitHub Pages); ficam aqui para rotação de chave ou recriação do site. A workflow `Signed Linux package repositories` valida com uma chave descartável nas PRs; não publica nem usa o segredo de produção nelas.

1. Em Settings > Pages > Build and deployment, escolha GitHub Actions. O site fica em https://victoralecrim11.github.io/video-downloader-studio/.
2. Gere uma chave OpenPGP RSA 3072 ou superior dedicada exclusivamente à assinatura dos pacotes (assinatura SHA-256, chave v4 compatível com RPM). Mantenha backup seguro, plano de revogação/rotação e limite o acesso às configurações do repositório. Não use uma chave pessoal. O processo automatizado requer uma chave de assinatura utilizável sem interação; proteja sua cópia privada e jamais a grave no Git.
3. Crie o secret de Actions `STUDIO_PACKAGE_REPO_SIGNING_KEY` com a chave privada ASCII-armored. Crie a variável `STUDIO_PACKAGE_REPO_KEY_FINGERPRINT` com o fingerprint completo (40 caracteres hexadecimais). Não envie a chave privada por chat ou logs.
4. Após revisar e aprovar os formatos e seus avisos de terceiros, crie a variável `STUDIO_PACKAGE_REPOS_ENABLED` com valor `true`. Execute a workflow manualmente na main ou aguarde a conclusão de uma publicação oficial. A configuração das aprovações de licenças de releases continua separada; somente releases estáveis já aprovadas são usadas.
5. Divulgue o fingerprint por um canal confiável independente do download da chave e verifique o site publicado. Não habilite os repositórios dos clientes antes de uma publicação com assinatura válida.

A workflow é acionada por workflow_run após a automação de release (eventos de release gerados pelo GITHUB_TOKEN não disparam outras workflows diretamente). Ela baixa os assets oficiais da última release, verifica seus digests SHA-256 pela API, utiliza os pacotes Arch/DEB existentes e recria o RPM a partir do mesmo TAR.GZ aprovado, verificando versão, commit e avisos. Gera o índice Pacman, o InRelease APT, os metadados RPM e assinaturas dos pacotes Arch/RPM. Os cinco clientes em contêineres instalam o pacote pelos respectivos repositórios sem desabilitar verificação de assinatura. Somente após os testes o site é enviado ao GitHub Pages. A publicação não substitui releases anteriores, mas o índice dos repositórios contém somente a versão estável atual.

### Validação das dependências DEB

O pacote declara as bibliotecas nativas do .NET, inclusive ICU (78/76/74/72), OpenSSL, Kerberos e zlib. A validação sem publicação recompõe Arch e DEB usando o empacotador candidato e o TAR.GZ oficial verificado; não altera releases publicadas. A publicação usa exclusivamente o DEB da release oficial e recusa metadados sem a dependência ICU. Mudanças na política de empacotamento exigem nova revisão do fingerprint de licenças.

A publicação de produção só ocorre quando o commit da última release oficial corresponde ao checkout utilizado para construir os repositórios. Diferenças só no README.md e no CHANGELOG.md, gravadas pelo registro automático de versões, são aceitas. Enquanto a revisão de uma versão nova estiver pendente, a execução apenas valida os pacotes candidatos com uma chave descartável e preserva o site já publicado.
