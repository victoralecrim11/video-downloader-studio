using System.Globalization;
using System.Text;

namespace CourseDownloader.Core;

/// <summary>Busca tolerante usada nos seletores pesquisáveis (playlists etc.).</summary>
public static class TextSearch
{
    /// <summary>Remove acentos e caixa para comparar "Eletrônica" com "eletronica".</summary>
    public static string Fold(string? text)
    {
        if(string.IsNullOrEmpty(text))return "";
        var builder=new StringBuilder(text.Length);
        foreach(var c in text.Normalize(NormalizationForm.FormD))
            if(CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark)builder.Append(char.ToLowerInvariant(c));
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Cada palavra da busca precisa aparecer em algum dos campos, em qualquer ordem.</summary>
    public static bool Matches(string? query,params string?[] fields)
    {
        var terms=Fold(query).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(terms.Length==0)return true;
        var haystack=string.Join('\n',fields.Select(Fold));
        return terms.All(t=>haystack.Contains(t,StringComparison.Ordinal));
    }

    /// <summary>Filtra mantendo a ordem original; títulos que começam com a busca vêm primeiro.</summary>
    public static IReadOnlyList<T> Filter<T>(IEnumerable<T> items,string? query,Func<T,string?> title,params Func<T,string?>[] others)
    {
        var folded=Fold(query).Trim();
        var matches=items.Where(i=>Matches(query,[title(i),..others.Select(f=>f(i))])).ToList();
        if(folded.Length==0)return matches;
        return matches.OrderBy(i=>Fold(title(i)).StartsWith(folded,StringComparison.Ordinal)?0:1).ToList();
    }
}
