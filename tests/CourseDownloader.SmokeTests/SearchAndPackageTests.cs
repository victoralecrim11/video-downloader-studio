using CourseDownloader.Core;

internal static class SearchAndPackageTests
{
    public static void Run(Action<bool,string> check)
    {
        check(TextSearch.Matches("eletronica","Eletrônica"),"Busca ignora acentos e maiúsculas");
        check(TextSearch.Matches("rocketseat prompt","Curso Eng de prompt Rocketseat"),"Busca aceita palavras em qualquer ordem");
        check(!TextSearch.Matches("rocketseat php","Curso Eng de prompt Rocketseat"),"Busca exige todas as palavras");
        check(TextSearch.Matches("PL4bZxZIN7xyOWVb","Eletrônica","PL4bZxZIN7xyOWVb6h41wD3TC81SDWSO3_"),"Busca encontra pelo ID da playlist");
        check(PlaylistPrivacyFilter.Matches(2,"unlisted")&&!PlaylistPrivacyFilter.Matches(2,"private")&&!PlaylistPrivacyFilter.Matches(2,"public")&&PlaylistPrivacyFilter.Matches(0,"private"),"Filtro de playlists respeita a visibilidade");
        check(TextSearch.Matches("nao listada",PlaylistPrivacyFilter.SearchWords("unlisted"))&&!TextSearch.Matches("nao listada",PlaylistPrivacyFilter.SearchWords("public")),"Busca encontra playlists não listadas");
        check(ChannelName.Label("Ana","@ana2","UC1")=="@ana2 — Ana"&&ChannelName.Label("Ana",null,"UC1")=="Ana (UC1)"&&ChannelName.Label("","","UC1")=="UC1"&&ChannelName.Label("UC1","@ana2","UC1")=="@ana2","Canal salvo mostra o @ ou, sem ele, o ID");
        check(TextSearch.Matches("  ","qualquer"),"Busca vazia mostra tudo");
        var ordered=TextSearch.Filter(new[]{"Curso Python Voitto","Python avançado","Boxe"},"python",t=>t);
        check(ordered.Count==2&&ordered[0]=="Python avançado","Título que começa com a busca vem primeiro");
        bool Has(string path,params string[] files)=>files.Contains(path);
        check(ReleaseUpdater.DetectPackageManager(p=>Has(p,"/etc/arch-release","/usr/bin/rpm"))==LinuxPackageManager.Pacman,"Arch/CachyOS usa pacman");
        check(ReleaseUpdater.DetectPackageManager(p=>Has(p,"/etc/debian_version"))==LinuxPackageManager.Apt,"Ubuntu/Kubuntu/Debian usam apt");
        check(ReleaseUpdater.DetectPackageManager(p=>Has(p,"/etc/fedora-release","/usr/bin/dnf","/usr/bin/rpm"))==LinuxPackageManager.Dnf,"Fedora usa dnf");
        check(ReleaseUpdater.DetectPackageManager(p=>Has(p,"/usr/bin/rpm"))==LinuxPackageManager.Rpm,"RPM sem dnf é reconhecido");
        check(ReleaseUpdater.DetectPackageManager(_=>false)==null,"Distribuição desconhecida não inventa comando");
        check(ReleaseUpdater.TerminalUpdateCommand(LinuxPackageManager.Dnf)=="sudo dnf upgrade --refresh video-downloader-studio","Comando DNF usa o nome atual do pacote");
        check(ReleaseUpdater.TerminalUpdateCommand(LinuxPackageManager.Apt).StartsWith("sudo apt update",StringComparison.Ordinal),"Comando APT atualiza os índices");
    }
}
