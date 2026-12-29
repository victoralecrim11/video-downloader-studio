namespace CourseDownloader.Core;

/// <summary>
/// Decide quando consultar atualizações de novo com o Studio aberto e o que avisar. Uma consulta só ao abrir
/// não vê a versão publicada depois, e uma falha de rede na abertura escondia a atualização até o próximo início.
/// </summary>
public sealed class UpdateWatch
{
    /// <summary>De quanto em quanto tempo a janela pergunta se já está na hora de consultar.</summary>
    public static readonly TimeSpan Tick=TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Interval=TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ActivatedInterval=TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RetryInterval=TimeSpan.FromMinutes(2);
    public const string ShowLabel="Ver atualização";
    public const string ShowTip="Abre as Configurações para baixar e instalar a nova versão.";
    public const string LaterLabel="Depois";
    public const string LaterTip="Esconde este aviso até sair outra versão ou o Studio ser reaberto.";
    private DateTimeOffset? last;
    private bool failed;
    private Version? available,dismissed;

    public static bool Failed(ReleaseCheckState state)=>
        state is not (ReleaseCheckState.Available or ReleaseCheckState.NoCompatibleUpdate or ReleaseCheckState.NoPublishedRelease);
    /// <param name="activated">A janela acabou de voltar para a frente: a pessoa está olhando.</param>
    public bool Due(DateTimeOffset now,bool activated=false)
    {
        if(last is not { } previous)return false; // A primeira consulta é a da abertura.
        var elapsed=now-previous;
        // Relógio do sistema atrasado: não esperar até ele alcançar a última consulta.
        return elapsed<TimeSpan.Zero||elapsed>=(failed?RetryInterval:activated?ActivatedInterval:Interval);
    }
    public void Record(ReleaseCheckResult result,DateTimeOffset now)
    {
        last=now;failed=Failed(result.State);
        // Uma falha passageira não apaga a versão já encontrada.
        if(!failed)available=result.Update?.Version;
    }
    public void Dismiss()=>dismissed=available;
    public bool HasUpdate=>available!=null;
    /// <summary>Texto da faixa de aviso (null quando não há o que mostrar).</summary>
    public string? Notice(Version installed)=>available==null||available==dismissed?null:
        $"Nova versão {available} disponível. Você está na {installed.ToString(3)}.";
}
