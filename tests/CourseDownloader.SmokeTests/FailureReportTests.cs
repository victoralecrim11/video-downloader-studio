using CourseDownloader.Core;

internal static class FailureReportTests
{
    internal static void Run(Action<bool, string> check)
    {
        var expired = FailureReport.Status(DownloadFailures.ForStatus(403, false));
        check(expired.StartsWith("Falhou: Acesso negado pelo servidor (HTTP 403)"), "Situação guarda o motivo da falha");
        var secret = FailureReport.Status(new InvalidOperationException("https://example.com/a.m3u8?token=segredo"));
        check(FailureReport.IsFailure(secret) && secret.Contains("InvalidOperationException") && !secret.Contains("segredo"), "Erro inesperado não mostra o link");
        check(FailureReport.Status(new UnauthorizedAccessException("x")).Contains("permissão da pasta") && FailureReport.Status(new HttpRequestException("x")).Contains("internet"), "Pasta sem permissão e falta de conexão explicadas");
        check(FailureReport.Short(DownloadFailures.KnownStatuses().ElementAt(3)) == "Falhou: Link expirado ou removido (HTTP 404)", "Tabela mostra só o motivo da falha");
        check(DownloadFailures.KnownStatuses().All(s => FailureReport.Short(s) is { Length: > 12 and <= 50 } shown && s.Length > shown.Length + 1), "Todo motivo conhecido é curto e tem explicação completa");
        check(FailureReport.Short("Concluído (a gravação parou. Antes)") == "Concluído (a gravação parou. Antes)" && FailureReport.Short("Falhou") == "Falhou"
            && FailureReport.Short("Falhou: FFmpeg 7.1 não abriu.") == "Falhou: FFmpeg 7.1 não abriu", "Só a falha é resumida");
        check(FailureReport.Downloads([(1, "A", "Concluído"), (2, "B", "Cancelado")]) == null, "Sem falha não há aviso");
        check(FailureReport.Downloads([(1, "A", "Falhou: Motivo X"), (2, "B", "Concluído")]) == "1 vídeo falhou ao baixar:\n\nMotivo X\n• 1 - A", "Aviso com uma falha");
        check(FailureReport.Downloads([(3, "C", "Falhou: X"), (2, "B", "Falhou: Y"), (1, "A", "Falhou: Y"), (4, "D", "Falhou")])
            == "4 vídeos falharam ao baixar:\n\nY\n• 1 - A\n• 2 - B\n\nX\n• 3 - C\n\nMotivo não informado.\n• 4 - D", "Falhas agrupadas pelo motivo mais comum");
        var many = FailureReport.Uploads(Enumerable.Range(1, 25).Select(i => new FailedItem(i, "Aula " + i, "Cota da API atingida.")))!;
        check(many.StartsWith("25 vídeos falharam ao enviar:") && many.Contains("• 10 - Aula 10") && !many.Contains("• 11 -") && many.Contains("e mais 15"), "Aviso limitado a 10 vídeos");
    }
}
