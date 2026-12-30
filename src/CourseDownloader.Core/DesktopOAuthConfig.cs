using System.Reflection;
using System.Text.Json;

namespace CourseDownloader.Core;

// Only native desktop OAuth configuration, never web/server credentials or access tokens.
public sealed record DesktopOAuthConfig(string ClientId,string ClientSecret)
{
    public const string Missing="Este computador ainda não tem a configuração OAuth. Clique em Configurar OAuth (.json) e escolha o arquivo do Google Cloud; as contas de outro computador não vêm junto.";
    public static DesktopOAuthConfig Parse(Stream stream)
    {
        using var doc=JsonDocument.Parse(stream);
        if(!doc.RootElement.TryGetProperty("installed",out var installed))
            throw new FormatException("Use credenciais OAuth do tipo aplicativo para computador.");
        var id=installed.GetProperty("client_id").GetString();
        var secret=installed.GetProperty("client_secret").GetString();
        if(string.IsNullOrWhiteSpace(id)||!id.EndsWith(".apps.googleusercontent.com",StringComparison.Ordinal)
           ||string.IsNullOrWhiteSpace(secret)||id.Any(char.IsWhiteSpace)||secret.Any(char.IsWhiteSpace))
            throw new FormatException("Configuração OAuth desktop inválida.");
        return new(id,secret);
    }
    public static DesktopOAuthConfig? Bundled(Assembly assembly)
    {
        using var stream=assembly.GetManifestResourceStream("CourseStudio.OAuth.Desktop.json");
        return FromBundle(stream);
    }
    /// <summary>Configuração embutida ausente ou malformada vale como nenhuma: o usuário ainda pode importar o próprio JSON.</summary>
    public static DesktopOAuthConfig? FromBundle(Stream? stream)
    {
        if(stream==null)return null;
        try{return Parse(stream);}
        catch(Exception ex) when(ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException){return null;}
    }
}
