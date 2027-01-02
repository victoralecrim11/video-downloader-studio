namespace CourseDownloader.Core;

/// <summary>De onde vem a fila de envio do YouTube e o que falta para enviar. Cada janela do Studio tem a própria biblioteca,
/// então a fila pode ser montada também a partir de uma pasta, sem mexer na lista de aulas da janela.</summary>
public static class UploadSources
{
    public const string FolderTitle = "Escolher a pasta dos vídeos";
    public const string NotConnected = "Conecte o canal antes de montar a fila.";
    public const string NothingAdded = "Nenhum vídeo entrou na fila.";

    /// <summary>Pergunta feita quando a biblioteca desta janela não tem nenhum MP4 para enviar.</summary>
    public static string FolderPrompt(int lessons, string? root)
    {
        var where = string.IsNullOrWhiteSpace(root) ? "." : $":\n{root}";
        var found = lessons switch
        {
            0 => "A biblioteca desta janela está vazia.",
            1 => "O vídeo da biblioteca desta janela ainda não tem MP4 na pasta de destino" + where,
            _ => $"Os {lessons} vídeos da biblioteca desta janela ainda não têm MP4 na pasta de destino" + where
        };
        return found + "\n\nEscolher agora a pasta onde estão os vídeos? As subpastas entram como módulos. A lista de vídeos da biblioteca não muda e nada é enviado ainda.";
    }

    /// <summary>Vídeo que sai da fila quando a pasta passa a ser <paramref name="folder"/>. O que foi adicionado à mão com Adicionar MP4 fica.</summary>
    public static bool Leaves(bool manual, string path, string folder) => !manual && !LocalLibrary.IsInside(folder, path);

    public static string FolderChanged(int removed) =>
        $"Pasta trocada: {removed} {(removed == 1 ? "vídeo da pasta anterior saiu" : "vídeos da pasta anterior saíram")} da fila. Nenhum arquivo foi apagado e os envios já feitos continuam registrados. Use Carregar vídeos da biblioteca para montar a nova fila.";

    /// <summary>O que impede o envio, com tudo o que falta de uma vez; null quando dá para continuar.</summary>
    public static string? Blocked(bool connected, int queued, bool authorized, bool audience)
    {
        var missing = new List<string>();
        if (!connected) missing.Add("conecte o canal em Conta e configurações de publicação");
        if (queued == 0) missing.Add("monte a fila com Carregar vídeos da biblioteca ou Adicionar MP4");
        if (!authorized) missing.Add("marque a caixa que confirma os direitos sobre os vídeos");
        if (!audience) missing.Add("escolha o público infantil (Sim ou Não) em Conta e configurações de publicação");
        return missing.Count == 0 ? null : "Antes de enviar:\n" + string.Join("\n", missing.Select(m => "• " + m)) + "\n\nNenhum vídeo foi enviado.";
    }
}
