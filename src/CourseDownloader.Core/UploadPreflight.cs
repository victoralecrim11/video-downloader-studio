using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CourseDownloader.Core;
public static class UploadPreflight
{
    public static bool IsLimit(string? reason)=>reason is "uploadLimitExceeded" or "quotaExceeded" or "dailyLimitExceeded" or "rateLimitExceeded" or "userRateLimitExceeded";
    public static DateTimeOffset? SuggestedRetry(string? reason,DateTimeOffset now)=>reason=="uploadLimitExceeded"?now.AddHours(24):null;
    public const string LongAllowed="allowed";
    // status.longUploadsStatus do canal. Quando o YouTube responde, vale a resposta dele; a opção da tela só decide sem resposta.
    public static bool? LongVideos(string? channelStatus)=>channelStatus switch{LongAllowed=>true,"eligible" or "disallowed"=>false,_=>null};
    public static string LongVideosHelp(string? channelStatus)=>channelStatus switch
    {
        "eligible"=>"O canal ainda não foi verificado no YouTube. Clique em Verificar canal, confirme o telefone e envie de novo.",
        "disallowed"=>"O YouTube não libera vídeos longos neste canal. Veja o motivo no YouTube Studio, em Configurações > Canal > Qualificação para recursos.",
        _=>"Se o canal já foi verificado no YouTube, marque \"Canal autorizado para vídeos acima de 15 minutos\" e envie de novo."
    };
    public static string? Validate(long bytes,TimeSpan duration,bool longVideos,string? channelStatus=null)
    {
        if(bytes<=0||duration<=TimeSpan.Zero)return "Arquivo vazio ou duração inválida.";
        if(bytes>256_000_000_000L||duration>TimeSpan.FromHours(12))return "Acima do limite de 256 GB ou 12 horas.";
        if(duration>TimeSpan.FromMinutes(15)&&!(LongVideos(channelStatus)??longVideos))return "Vídeo acima de 15 minutos. "+LongVideosHelp(channelStatus);
        return null;
    }
    public static TimeSpan? ParseDuration(string stderr)
    {
        var m=Regex.Match(stderr,@"Duration:\s*(\d{2,}:\d{2}:\d{2}\.\d+)");
        return m.Success&&TimeSpan.TryParse(m.Groups[1].Value,CultureInfo.InvariantCulture,out var t)&&t>TimeSpan.Zero?t:null;
    }
    public static async Task<TimeSpan> ProbeAsync(string ffmpeg,string path,CancellationToken token)
    {
        var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        foreach(var arg in new[]{"-hide_banner","-nostdin","-i",path})info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("FFmpeg indisponível.");
        var error=process.StandardError.ReadToEndAsync();var stdout=process.StandardOutput.ReadToEndAsync();
        using var cancel=token.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}});
        await process.WaitForExitAsync();var result=await error;await stdout;token.ThrowIfCancellationRequested();
        return ParseDuration(result)??throw new IOException("Não foi possível identificar a duração.");
    }
}
