namespace CourseDownloader.Core;

public enum UploadState { Waiting, Sending, Received, Processed, Failed, Rejected, Unconfirmed, Cancelled, WaitingLimit }

public static class UploadOutcome
{
    public static UploadState FromRemote(string? upload, string? processing)
    {
        if (upload is "rejected") return UploadState.Rejected;
        if (upload is "failed" or "deleted" || processing is "failed" or "terminated") return UploadState.Failed;
        if (upload == "processed" || processing == "succeeded") return UploadState.Processed;
        return UploadState.Received;
    }
    public static string Explain(string? reason) => reason switch
    {
        "length" => "Duração rejeitada: confira a verificação do canal e o limite de duração.",
        "uploadLimitExceeded" => "Limite diário de uploads do canal atingido.",
        "quotaExceeded" or "dailyLimitExceeded" => "Cota da API atingida.",
        "rateLimitExceeded" or "userRateLimitExceeded" => "Limite de requisições atingido.",
        "forbidden" or "insufficientPermissions" or "youtubeSignupRequired" => "Permissão ou configuração do canal insuficiente.",
        "manualSortRequired" or "invalidPlaylistItemPosition" => "O YouTube não aceitou a posição. Abra a playlist no YouTube e habilite a classificação manual.",
        "playlistNotFound" => "Playlist não encontrada. Atualize a lista e selecione a playlist correta.",
        "playlistForbidden" or "playlistItemsNotAccessible" => "Acesso à playlist negado pelo YouTube.",
        "invalidTitle" => "Título rejeitado pela API.",
        "invalidCategoryId" => "Categoria rejeitada pela API.",
        "invalidDescription" => "Descrição rejeitada pela API.",
        "copyright" or "claim" or "trademark" => "Restrição de direitos identificada pelo YouTube.",
        "duplicate" => "Vídeo duplicado segundo o YouTube.",
        "invalidFile" or "emptyFile" or "tooSmall" or "codec" => "Arquivo ou codec rejeitado.",
        "conversion" or "transcodeFailed" => "Falha na conversão do YouTube.",
        "uploadAborted" or "uploadFailed" => "Upload interrompido no YouTube.",
        null or "" => "Motivo não informado.",
        _ => "Motivo informado pelo YouTube: " + reason
    };
    // A coluna Detalhes corta o texto; o motivo da falha aparece inteiro no fim da fila.
    public static string QueueDone(IReadOnlyList<string> failures)=>failures.Count switch
    {
        0=>"Fila finalizada. Atualize a situação para acompanhar o processamento.",
        1=>"Fila finalizada com 1 falha: "+failures[0],
        _=>$"Fila finalizada com {failures.Count} falhas. A primeira: {failures[0]}"
    };
    public static bool IsDefiniteFailure(string? reason) => ContinueAfterUploadError(reason) || reason is "uploadLimitExceeded" or "quotaExceeded" or "dailyLimitExceeded" or "rateLimitExceeded" or "userRateLimitExceeded" or "forbidden" or "insufficientPermissions" or "youtubeSignupRequired";
    // Only explicitly rejected metadata errors can safely continue without retrying.
    public static bool ContinueAfterUploadError(string? reason) =>
        reason is "invalidTitle" or "invalidCategoryId" or "invalidDescription";
}
