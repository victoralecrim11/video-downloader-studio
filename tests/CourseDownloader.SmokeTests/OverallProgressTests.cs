using CourseDownloader.Core;

internal static class OverallProgressTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(OverallProgress.Of([]) == new OverallProgress(0, ""), "Barra geral sem texto com a tabela vazia");
        var list = Enumerable.Range(0, 160).Select(i => (i == 0 ? 50d : 0d, i == 0 ? "Baixando" : "Aguardando")).ToList();
        check(OverallProgress.Of(list).Text == "0,3% · 0 de 160 vídeos concluídos", "Barra geral anda já na primeira aula de uma lista longa");
        check(OverallProgress.Of([(100, "Concluído"), (100, "Local"), (100, "Já existe (local)"), (0, "Na fila")]) == new OverallProgress(75, "75% · 3 de 4 vídeos concluídos"), "Barra geral conta as aulas prontas e as que já existiam");
        check(OverallProgress.Of([(100, "Concluído"), (80, "Falhou: Motivo")]) == new OverallProgress(50, "50% · 1 de 2 vídeos concluídos"), "Falha não enche a barra geral");
        check(OverallProgress.Of([(100, "Baixando...")]).Text == "99,9% · 0 de 1 vídeo concluído" && OverallProgress.Of([(100, "Concluído")]).Text == "100% · 1 de 1 vídeo concluído", "Barra geral só chega a 100% com tudo pronto");
        check(OverallProgress.Joining(45.67).Text == "Unindo vídeos: 45,6%" && OverallProgress.Joining(null) == new OverallProgress(0, "Unindo vídeos..."), "Barra geral mostra a união dos vídeos");
    }
}
