namespace CourseDownloader.Core;

/// <summary>
/// Playlists que o Studio acabou de criar. O YouTube confirma a criação na hora, mas pode levar alguns segundos
/// para mostrar a playlist nas consultas; nesse intervalo, "não encontrada" não quer dizer que ela não existe.
/// </summary>
public sealed class NewPlaylists(Func<int, TimeSpan?>? pause = null, TimeProvider? clock = null)
{
    // Depois deste prazo, uma playlist que não aparece foi excluída.
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);
    private readonly Dictionary<string, DateTimeOffset> created = new(StringComparer.Ordinal);
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    public static TimeSpan? DefaultPause(int failures) => failures < 5 ? TimeSpan.FromSeconds(1 << failures) : null;

    /// <summary>Resposta 4xx: o YouTube recusou o pedido e nada foi criado. Queda de rede, 408 ou 5xx não garantem isso.</summary>
    public static bool IsRefusal(int? status) => status is >= 400 and < 500 and not 408;

    public void Add(string id) => created[id] = clock.GetUtcNow();
    /// <summary>O YouTube já mostrou a playlist: se ela sumir daqui em diante, foi excluída.</summary>
    public void Seen(string id) => created.Remove(id);
    public bool MayBeHidden(string id) => created.TryGetValue(id, out var at) && clock.GetUtcNow() - at < Grace;

    /// <summary>Repete a operação enquanto o YouTube ainda não mostra uma playlist recém-criada. As demais falham na primeira vez.</summary>
    public async Task<T> RunAsync<T>(string id, Func<Task<T>> action, Func<Exception, bool> notFound, CancellationToken token)
    {
        for (int failures = 0; ; failures++)
        {
            TimeSpan wait;
            try { return await action(); }
            catch (Exception ex) when (notFound(ex) && MayBeHidden(id) && (pause ?? DefaultPause)(failures) is TimeSpan next) { wait = next; }
            await Task.Delay(wait, token);
        }
    }
}
