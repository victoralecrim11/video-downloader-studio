# Componentes de terceiros e publicação

## Motores externos

A distribuição atual não incorpora nem redistribui os executáveis FFmpeg e N_m3u8DL-RE. O usuário instala essas ferramentas pelas fontes oficiais, manualmente ou pelo botão Instalar dependências, respeitando suas licenças. Os motores não são redistribuídos pelo Studio.

- FFmpeg: https://ffmpeg.org/download.html ; licenciamento: https://ffmpeg.org/legal.html
- N_m3u8DL-RE: https://github.com/nilaoda/N_m3u8DL-RE/releases ; upstream MIT: https://github.com/nilaoda/N_m3u8DL-RE/blob/main/LICENSE
- N_m3u8DL_RE_GUI (base original): https://github.com/naravid19/N_m3u8DL_RE_GUI ; licença MIT original preservada em LICENSE.
- .NET/WPF: https://github.com/dotnet/runtime e https://github.com/dotnet/wpf
- Avalonia: https://github.com/AvaloniaUI/Avalonia
- Google APIs .NET: https://github.com/googleapis/google-api-dotnet-client
- Tmds.DBus: https://github.com/tmds/Tmds.DBus
- AppImage runtime: https://github.com/AppImage/type2-runtime (a imagem final contém o runtime; verificar os avisos e as obrigações específicas antes de publicar).

## Registro histórico

As versões de desenvolvimento anteriores incluíam N_m3u8DL-RE 0.6.0+df70f0b3da0c630bd413bf617e758051f6b64757 e FFmpeg 2026-07-30-git-2ae2413488-essentials_build-www.gyan.dev, compilado com --enable-gpl e --enable-version3. As fontes de referência são https://github.com/nilaoda/N_m3u8DL-RE/tree/df70f0b3da0c630bd413bf617e758051f6b64757 e https://github.com/FFmpeg/FFmpeg/tree/2ae2413488. A correspondência integral das fontes, dependências e scripts desses binários não foi comprovada.

Os dois executáveis foram removidos da árvore atual, inclusive para que os arquivos de código-fonte automáticos de uma nova tag não os incluam. O histórico Git e artefatos antigos não são modificados por essa remoção. Não publique versões antigas como releases oficiais sem comprovar a conformidade.

## Revisão antes da publicação

A remoção dos motores elimina sua inclusão nos novos pacotes, mas não certifica o licenciamento dos demais componentes. O mantenedor deve conferir as licenças e avisos do runtime .NET/WPF, dependências NuGet diretas e transitivas, bibliotecas nativas e runtime AppImage, com as versões efetivamente utilizadas. Preserve os textos de licença e créditos exigidos, e disponibilize fontes correspondentes quando aplicável. Confirme também que a credencial OAuth desktop publicada é adequada à distribuição e que os termos do Google são respeitados.

O workflow de preparação continua exigindo confirmação explícita da revisão; os testes técnicos não substituem essa avaliação. Não reutilize os artefatos anteriores à retirada dos motores.

Os pipelines geram os artefatos `Studio-license-evidence-windows` e `Studio-license-evidence-linux` com inventário do grafo NuGet restaurado, versões, metadados .nuspec e textos de licença/avisos presentes no pacote. `review_required` indica revisão manual; a ausência de texto local deve ser investigada no upstream da versão correspondente. O rascunho inclui `THIRD-PARTY-NOTICES.zip`, com as evidências disponíveis, sem dispensar complementação para componentes nativos, AppImage ou avisos ausentes. Revise o conteúdo antes da publicação.

O AppImage continua sendo construído e testado pelo CI. A inclusão na release oficial é opcional e desativada por padrão até a revisão específica do runtime. O modo prepare_only do workflow não cria tags nem releases, permitindo revisar os arquivos e checksums antes de autorizar a distribuição.

O arquivo de avisos acompanha cada pacote publicado. No Windows EXE, exporte-o em Configurações > Salvar avisos de licenças; no ZIP Windows e nos pacotes Linux ele também é um arquivo junto ao aplicativo. A coleta ocorre após restore dos pacotes e inclui os avisos upstream versionados, sem indicar aprovação automática.

### Native library attribution and source availability

This software is based in part on the work of the FreeType Team (https://freetype.org/). The source for the MPL-covered GIF codec is included in the notices archive under upstream-licenses/libgifcodec-d06d2a6-source.zip; see upstream-licenses/NATIVE-SOURCES.md and MPL-1.1.txt for provenance and terms. The original alternative license notices are preserved. The binary package carries these notices (export them in the Studio settings). This is not a certification of all remaining native runtime components.
