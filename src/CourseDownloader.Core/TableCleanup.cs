namespace CourseDownloader.Core;

// Regras compartilhadas pelas edições WPF e Linux para limpar tabelas e gerenciar playlists do canal.
// Nada aqui apaga arquivos locais: só decide textos, bloqueios e quais linhas mudam.
public static class TableCleanup
{
    public static string? LibraryBlocker(bool running,int active) =>
        running||active>0?$"Há {Math.Max(active,1)} item(ns) em andamento. Cancele ou aguarde terminar antes de limpar a tabela.":null;

    public static string LibraryPrompt(int rows,int pending) =>
        $"Limpar a tabela com {rows} vídeo(s)? Só a lista some da tela; nenhum vídeo baixado ou arquivo será apagado." +
        (pending>0?$" Atenção: {pending} vídeo(s) ainda não foram baixados e sairão da lista.":"");

    public static string LibraryDone(int rows) =>
        $"Tabela limpa: {rows} vídeo(s) removido(s) da lista. Os arquivos baixados continuam na pasta. Use Carregar MP4 da pasta para vê-los de novo.";

    /// <summary>Nome e módulo de uma lista que entra no lugar da atual. O que está nos campos só vale se foi digitado:
    /// se veio com a tabela anterior, é do outro curso. Reimportar a mesma lista (algum link igual) mantém os dois.</summary>
    public static CourseManifest NewList(CourseManifest list,string? course,string? module,(string? Course,string? Module) table,IEnumerable<Lesson> current)
    {
        var links=current.Select(a=>a.Url).Where(u=>!string.IsNullOrWhiteSpace(u)).ToHashSet(StringComparer.Ordinal);
        var same=list.Aulas.Any(a=>links.Contains(a.Url));
        string? Typed(string? field,string? own)=>string.IsNullOrWhiteSpace(field)||!same&&field.Trim()==own?.Trim()?null:field.Trim();
        return list with{Curso=Typed(course,table.Course)??list.Curso,Modulo=Typed(module,table.Module)??list.Modulo};
    }

    public static string QueuePrompt(int rows,int sent) =>
        $"Limpar a fila do YouTube Studio com {rows} vídeo(s)? Só a tabela fica vazia: nenhum MP4 e nenhum vídeo do YouTube será apagado." +
        (sent>0?$" O app guarda os {sent} envio(s) já feitos; se o mesmo MP4 voltar à fila, ele aparece como já enviado e não é publicado de novo.":"");

    public static string QueueDone(int rows) =>
        $"Fila limpa: {rows} vídeo(s) removido(s) da tabela. Nada foi apagado no YouTube nem no disco.";

    // Chave do arquivo usada para reconhecer um MP4 já enviado depois de a fila ser limpa.
    public static bool SameFile(string pathA,long lengthA,long writeA,string pathB,long lengthB,long writeB,
        StringComparison comparison=StringComparison.Ordinal) =>
        lengthA>0&&lengthA==lengthB&&writeA==writeB&&string.Equals(pathA,pathB,comparison);
}

public static class PlaylistCleanup
{
    public static string RemovePrompt(int count,string playlist) =>
        $"Remover {count} vídeo(s) da playlist '{playlist}'? Os vídeos continuam no canal; só saem desta playlist.";

    public static string DeletePrompt(string playlist,int items) =>
        $"Excluir a playlist '{playlist}' do canal? Ela tem {items} vídeo(s). Os vídeos continuam no canal, mas a playlist " +
        "é apagada no YouTube e não pode ser recuperada.";

    // Linhas da fila que deixam de apontar para a playlist depois de uma remoção (removedVideos)
    // ou da exclusão da playlist inteira (removedVideos == null).
    public static bool Detaches(string? rowPlaylistId,string? rowVideoId,string playlistId,IReadOnlySet<string>? removedVideos) =>
        rowPlaylistId==playlistId&&(removedVideos==null||rowVideoId!=null&&removedVideos.Contains(rowVideoId));

    // The mutation response is authoritative. A follow-up list can lag behind a successful delete,
    // or fail independently due to quota/network conditions; it must not block local reconciliation.
    public static async Task DeleteAndReconcileAsync(Func<CancellationToken,Task> delete,Action reconcile,CancellationToken token)
    {
        await delete(token);
        reconcile();
    }

    public static string Explain(string? reason,string fallback) => reason switch
    {
        "insufficientPermissions" or "ACCESS_TOKEN_SCOPE_INSUFFICIENT" or "HTTP_403" =>
            "O Google não autorizou a alteração. Use Renovar permissões e aceite o acesso ao YouTube; depois tente de novo.",
        "playlistNotFound" or "playlistItemNotFound" or "HTTP_404" => "A playlist ou o vídeo já não existe. Atualize a lista.",
        "quotaExceeded" or "dailyLimitExceeded" => "Cota diária da API do YouTube esgotada. Tente amanhã.",
        _ => fallback
    };

    public static string RemoveDone(int removed,int failed,string playlist) =>
        failed==0?$"{removed} vídeo(s) removido(s) da playlist '{playlist}', confirmado pelo YouTube."
            :$"{removed} vídeo(s) removido(s) da playlist '{playlist}'; {failed} não confirmado(s). Atualize a lista e confira.";
}
