# Configurar o login Google (cliente OAuth)

Guia da configuração inicial. O Studio usa um **cliente OAuth do tipo aplicativo para computador**, criado por você no Google Cloud, para entrar na sua conta e enviar vídeos ao YouTube. Só é preciso criar uma vez: o mesmo arquivo JSON serve para todas as suas contas e todos os seus computadores, no Windows e no Linux.

Os nomes dos menus seguem o Google Cloud em português, conferidos em dezembro de 2026. O Google pode mudá-los.

## 1. Preparar o projeto no Google Cloud

1. Abra o [Google Cloud Console](https://console.cloud.google.com/) e escolha ou crie um projeto.
2. Ative a [YouTube Data API v3](https://console.cloud.google.com/apis/library/youtube.googleapis.com) nesse mesmo projeto.
3. Abra o [Google Auth Platform](https://console.cloud.google.com/auth/overview). No primeiro acesso, informe o nome do app e um e-mail de contato e escolha o público **Externo**.
4. Em **Público-alvo**, adicione em **Usuários de teste** o e-mail de **cada** conta Google que vai entrar no Studio.

## 2. Criar o cliente e baixar o JSON

1. Abra [Clientes](https://console.cloud.google.com/auth/clients) e clique em **Criar cliente**.
2. Em **Tipo de aplicativo**, troque para **App para computador** (ou "Aplicativo para computador"). O formulário pode abrir em **Aplicativo da Web**, que **não funciona** no Studio. Se a tela pedir origens JavaScript ou URIs de redirecionamento, o tipo está errado.
3. Dê um nome, como `Video Downloader Studio`, e clique em **Criar**.
4. Na janela que aparece, clique em **Baixar JSON** antes de fechar. O Google mostra a chave secreta completa **só nesse momento**.
5. Guarde o arquivo em um lugar seguro, como um gerenciador de senhas. Não o publique, não o envie em conversas e não o coloque no repositório.

O arquivo certo começa com `{"installed":`. Se começar com `{"web":`, foi criado com o tipo errado.

### Perdi o JSON de um cliente antigo

O Google não mostra de novo a chave secreta; na tela do cliente aparecem só os quatro últimos caracteres. O caminho mais simples é **criar outro cliente** pelos passos acima. Não exclua o antigo enquanto outro computador ainda o usar: as contas conectadas com ele deixariam de funcionar.

## 3. Conectar no Studio

1. Abra a aba **YouTube Studio** e clique em **Configurar OAuth (.json)**.
2. Escolha o arquivo baixado. O navegador abre para você entrar na primeira conta.
3. Se aparecer o aviso de que o Google não verificou o app, confira se o nome é o do seu projeto e continue. É esperado em um projeto pessoal.
4. Aceite a permissão do YouTube e volte ao Studio, que passa a mostrar **Conectado como**.
5. Para outra conta, clique em **Adicionar conta**. Não é preciso importar o JSON de novo.

Em outro computador, repita esta etapa com o mesmo JSON. As contas conectadas não passam de um computador para outro.

## 4. Login sem importar o JSON (só para quem publica o Studio)

Esta etapa é opcional e só serve ao mantenedor do repositório. Ela embute o cliente nas versões publicadas, para que uma instalação nova não peça o arquivo.

1. No GitHub, abra **Settings > Secrets and variables > Actions**, na aba **Secrets** (não em **Variables**).
2. Crie ou edite o segredo `COURSE_STUDIO_OAUTH_DESKTOP_JSON`.
3. Abra o JSON em um editor de texto, copie **o conteúdo inteiro**, de `{` até `}`, e cole como valor. Não cole só o ID do cliente nem só a chave secreta.
4. O valor entra na próxima versão publicada a partir da `main`. Versões já publicadas não mudam.

Quem baixar o programa consegue extrair esse cliente do executável. Isso é esperado em aplicativos para computador; cada pessoa ainda precisa autorizar a própria conta. Detalhes em [Atualizações e login Google](UPDATES.md).

## Problemas comuns

| O que aparece | O que fazer |
| --- | --- |
| "Este computador ainda não tem a configuração OAuth" | Faça a etapa 3 com o seu JSON. |
| "Não foi possível ler a configuração protegida" em uma instalação nova | Atualize para a v1.1.89 ou mais nova, ou faça a etapa 3 mesmo assim. |
| "Não foi possível salvar a configuração OAuth desktop" | Confira se o JSON começa com `{"installed":` e se está completo. |
| Acesso bloqueado ou erro `access_denied` no navegador | Adicione o e-mail em **Usuários de teste** (etapa 1). |
| Erro dizendo que a YouTube Data API não foi usada ou está desativada | Ative a API no mesmo projeto do cliente (etapa 1) e espere alguns minutos. |
| "Autorização expirada ou revogada" | Clique em **Renovar permissões**. Não é preciso importar o JSON. |
| O login expira toda semana | É o limite do Google para projetos com status **Em teste**: a autorização vale sete dias. |

Para sair do limite de sete dias, o status do app em **Público-alvo** precisa passar para produção. Sem a verificação do Google, o aviso de app não verificado continua e há um limite de 100 usuários novos.

Referências do Google: [clientes OAuth](https://support.google.com/cloud/answer/15549257), [público e usuários de teste](https://support.google.com/cloud/answer/15549945) e [validade dos tokens](https://developers.google.com/identity/protocols/oauth2).
