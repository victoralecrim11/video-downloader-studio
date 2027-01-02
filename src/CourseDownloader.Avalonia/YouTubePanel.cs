using CourseDownloader.Shared;
using System.Diagnostics;
using CourseDownloader.Core;
using System.Net.Http;
using System.IO;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Layout;
using Google.Apis.Auth.OAuth2.Responses;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using Avalonia.Controls;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Services;
using Google.Apis.Util.Store;
using Google.Apis.Upload;
using Google.Apis.YouTube.v3;
using Google.Apis.YouTube.v3.Data;


namespace CourseDownloader.AvaloniaDesktop;

public sealed class UploadRow(int order, string title, string module, string path) : INotifyPropertyChanged
{
    public int Ordem { get; } = order;
    public string Title { get; set; } = title;
    public string Module { get; set; } = module;
    public string Path { get; } = path;
    private bool selected = true;
    public bool Selected { get => selected; set { selected = value; PropertyChanged?.Invoke(this,new(nameof(Selected))); } }
    /// <summary>Adicionado pelo botão Adicionar MP4: não depende da pasta da biblioteca.</summary>
    public bool Manual { get; init; }
    public string? VideoId { get; set; }
    public string? ChannelId { get; set; }
    public string? PlaylistId { get; set; }
    public bool PlaylistPending { get; set; }
    public string PlaylistIssue { get; set; } = "";
    public string PlaylistStatus => VideoId==null ? "—" : PlaylistPending ? "Pendente" : !string.IsNullOrEmpty(PlaylistId) ? "Associado" : "Sem playlist";
    public long Length { get; set; }
    public long LastWriteUtc { get; set; }
    public string? PlaylistKey { get; set; }
    public string? PlaylistTitle { get; set; }
    public string? PlaylistPrivacy { get; set; }
    public string DurationText { get; private set; } = "—";
    public void SetDuration(TimeSpan duration) { DurationText=duration.ToString(@"hh\:mm\:ss"); Changed(); }
    internal SavedUpload Snapshot() => new(Ordem,Title,Module,Path,Selected,VideoId,ChannelId,PlaylistId,PlaylistPending,PlaylistIssue,State,Detail,Length,LastWriteUtc,PlaylistKey,PlaylistTitle,PlaylistPrivacy,Manual);
    internal static UploadRow Restore(SavedUpload s)
    {
        var row=new UploadRow(s.Order,s.Title,s.Module,s.Path){Selected=s.Selected,VideoId=s.VideoId,ChannelId=s.ChannelId,PlaylistId=s.PlaylistId,PlaylistPending=s.PlaylistPending,PlaylistIssue=s.PlaylistIssue,Length=s.Length,LastWriteUtc=s.LastWriteUtc,PlaylistKey=s.PlaylistKey,PlaylistTitle=s.PlaylistTitle,PlaylistPrivacy=s.PlaylistPrivacy,Manual=s.Manual};
        row.SetState(s.State==UploadState.Sending?UploadState.Unconfirmed:s.State,s.State==UploadState.Sending?"Aplicação fechada durante envio. Confira no canal antes de repetir.":s.Detail);
        return row;
    }
    public UploadState State { get; private set; } = UploadState.Waiting;
    public string Status => State switch {
        UploadState.Sending => "Enviando ao YouTube",
        UploadState.Received => "Recebido / processando",
        UploadState.Processed => "Processado",
        UploadState.Failed => "Falhou",
        UploadState.Rejected => "Rejeitado",
        UploadState.Unconfirmed => "Envio não confirmado",
        UploadState.Cancelled => "Cancelado",
        UploadState.WaitingLimit => "Aguardando limite",
        _ => "Aguardando"
    };
    public bool CanSelect { get; private set; } = true;
    internal void SetBusy(bool busy){CanSelect=!busy;Changed();}
    public string Display => $"{Ordem:D3} · {Title} | {Status} | {PlaylistStatus} | {PercentText} | {Speed} | {Remaining} | {DurationText}" + (string.IsNullOrEmpty(Detail)?"":" — "+Detail);
    public string Detail { get; private set; } = "";
    public long Sent { get; private set; }
    public long Total { get; private set; }
    public double Percent => VideoId != null ? 100 : Total > 0 ? Math.Clamp(100d * Sent / Total,0,100) : 0;
    public string PercentText => $"{Percent:0}%";
    public string Speed { get; private set; } = "—";
    public string Remaining { get; private set; } = "—";
    public void SetState(UploadState state, string detail = "")
    {
        State=state; Detail=detail;
        if(state != UploadState.Sending) { Speed="—"; Remaining="—"; }
        Changed();
    }
    public void SetProgress(long sent,long total,double speed)
    {
        Sent=Math.Clamp(sent,0,total);Total=total;
        Speed=speed>0?$"{speed/1048576:0.00} MB/s":"—";
        var seconds=speed>0?(total-Sent)/speed:double.PositiveInfinity;
        Remaining=seconds>=0&&seconds<864000?TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss"):"—";
        Changed();
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed() => PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
}

internal sealed record AccountChoice(string Id,string Label) { public override string ToString()=>Label; }
internal sealed record PlaylistChoice(string Id,string Title,string Privacy) { public string Label => $"{Title} ({CourseDownloader.Core.MediaSources.PlaylistPrivacyLabel(Privacy)}) · {Id}"; public override string ToString()=>Label; }
public partial class YouTubePanel : UserControl
{
    private readonly ObservableCollection<UploadRow> rows = new();
    private readonly Dictionary<string,string> uploaded = new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> playlists = new(StringComparer.Ordinal);
    private NewPlaylists newPlaylists = new();
    // Envios já feitos de linhas apagadas por "Limpar tabela": evita publicar o mesmo MP4 de novo.
    private List<SavedUpload> cleared = [];
    private YouTubeService? service;
    private CancellationTokenSource? operation;
    private string channelId = "";
    // Só o autoteste troca a rede por um servidor simulado.
    private HttpMessageHandler? network;
    private ProtectedStudioStore? disk;
    private ProtectedOAuthStore? oauth;
    private DateTimeOffset? blockedUntil;
    private readonly DispatcherTimer refreshTimer=new(){Interval=TimeSpan.FromMinutes(1)};
    private bool loading;
    private bool restoring;
    private bool updatingPlaylists;
    private string? selectedPlaylistId;
    private List<PlaylistChoice> catalog = [];
    internal Func<IEnumerable<UploadRow>>? Library { get; set; }
    internal Func<string>? Course { get; set; }
    internal bool IsBusy => operation != null;
    /// <summary>Envio da fila em andamento; consultas rápidas ao canal não contam como trabalho de segundo plano.</summary>
    internal bool IsUploading { get; private set; }
    internal void CancelUpload() { if(IsUploading)operation?.Cancel(); }
    internal Func<string?>? Ffmpeg { get; set; }
    private readonly StackPanel Options=new(){Spacing=12,HorizontalAlignment=HorizontalAlignment.Stretch};
    private Expander? SettingsExpander;
    private StackPanel? ToolbarHost;
    private ScrollViewer? queueSettings;
    private Grid? queueTableArea;
    private Grid? queueLayout;
    private ScrollViewer? queueUpper;
    private Control? queueTop,queueFooter;
    // Minimum height kept for the upload queue (header + rows + margins) so small windows never hide it.
    private const double MinimumQueueHeight=150;
    private readonly Button focusQueue=new(){Content="Expandir tabela",Margin=new Thickness(0,0,10,8)};
    private readonly Button hideQueue=new(){Content="Ocultar tabela",Margin=new Thickness(0,0,10,8)};
    private readonly TextBlock EmptyQueue=new(){Text="Nenhum vídeo na fila. Conecte sua conta e carregue a biblioteca ou adicione MP4.",TextWrapping=Avalonia.Media.TextWrapping.Wrap,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(18,40,18,12),IsHitTestVisible=false};
    private readonly ComboBox LoginBrowser=new(){ItemsSource=GoogleLogin.Browsers,SelectedIndex=0,MinWidth=200};
    private readonly ComboBox SavedAccounts=new(){MinWidth=270,SelectedValueBinding=new Binding(nameof(AccountChoice.Id))};
    private readonly PlaylistSearchBox ExistingPlaylists=new(){MinWidth=320,HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox Privacy=new(){ItemsSource=new[]{new ComboBoxItem{Content="Privado",Tag="private"},new ComboBoxItem{Content="Não listado",Tag="unlisted"},new ComboBoxItem{Content="Público",Tag="public"}},SelectedIndex=0};
    private readonly ComboBox PlaylistMode=new(){ItemsSource=new[]{"Sem playlist","Nova por curso","Nova por módulo","Selecionar existente"},SelectedIndex=0};
    private readonly ComboBox Audience=new(){ItemsSource=new[]{"Selecione público infantil","Sim","Não"},SelectedIndex=0};
    private readonly TextBox PlaylistName=new();
    private readonly TextBlock PlaylistLabel=new(){FontWeight=Avalonia.Media.FontWeight.SemiBold,TextWrapping=Avalonia.Media.TextWrapping.Wrap,IsVisible=false};
    private readonly TextBox ExistingVideoId=new(){Watermark="Ex.: identificador de 11 caracteres",MinWidth=180};
    private readonly Grid PlaylistPicker=new(){ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=10};
    private readonly TextBlock PlaylistNotice=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly TextBlock Channel=new(){Text="Nenhuma conta conectada",FontWeight=Avalonia.Media.FontWeight.SemiBold};
    private readonly WrapPanel Counters=new();
    private readonly TextBlock LimitNotice=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap,IsVisible=false};
    private readonly TextBlock Status=new(){Text="Conecte o Google para iniciar.",TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly CheckBox LongVideos=new(){Content="Canal autorizado para vídeos acima de 15 minutos",IsChecked=false};
    private readonly CheckBox AutoOrder=new(){Content="Organizar por ordem da fila após envio",IsChecked=true};
    private readonly CheckBox Authorized=new(){Content="Tenho os direitos necessários para publicar os vídeos selecionados."};
    private readonly DataGrid Queue=new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserSortColumns=false,CanUserReorderColumns=false,CanUserResizeColumns=true,RowHeight=38,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,HeadersVisibility=DataGridHeadersVisibility.Column,GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,VerticalScrollBarVisibility=ScrollBarVisibility.Visible,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
    private readonly ProgressBar OverallProgress=new(){Minimum=0,Maximum=100,Height=8};
    private readonly Button Upload=new(){Content="Enviar / retomar selecionados",IsEnabled=false};
    private readonly Button Cancel=new(){Content="Cancelar operação",IsEnabled=false};
    private Button Btn(string label,EventHandler<RoutedEventArgs> handler){var b=new Button{Content=label,Margin=new Thickness(0,0,10,8)};ToolTip.SetTip(b,CourseDownloader.Core.StudioHelp.Describe(label));b.Classes.Add(label.StartsWith("Conectar")?"green":label.StartsWith("Remover")||label.StartsWith("Desconectar")||label.StartsWith("Limpar")?"red":label.StartsWith("Renovar")||label.StartsWith("Configurar")||label.StartsWith("Organizar")?"purple":label.StartsWith("Regularizar")?"amber":"blue");b.Click+=handler;return b;}
    private static StackPanel Labelled(string title,Control control)
    {
        control.HorizontalAlignment=HorizontalAlignment.Stretch;ToolTip.SetTip(control,CourseDownloader.Core.StudioHelp.Describe(title));
        return new StackPanel{Spacing=5,Margin=new Thickness(0,0,10,0),Children={new TextBlock{Text=title,FontWeight=Avalonia.Media.FontWeight.SemiBold},control}};
    }
    private void BuildUi()
    {
        Options.Children.Add(new TextBlock{Text="Publique vídeos próprios ou licenciados. Configure o canal, a visibilidade e a playlist, depois selecione os vídeos na fila. Passe o mouse nas opções para ver a ajuda.",TextWrapping=Avalonia.Media.TextWrapping.Wrap,FontSize=12});
        Options.Children.Add(new WrapPanel{Children={Btn("Conectar com Google",ConnectClick),Btn("Configurar OAuth (.json)",ConfigureOAuthClick),Btn("Remover configuração OAuth",ForgetOAuthClick),Btn("Adicionar conta",AddAccountClick),Btn("Desconectar",DisconnectClick)}});
        Channel.TextWrapping=Avalonia.Media.TextWrapping.Wrap;
        var renew=Btn("Renovar permissões",RenewPermissionsClick);renew.VerticalAlignment=VerticalAlignment.Bottom;renew.Margin=new Thickness(0,0,10,0);
        Options.Children.Add(new WrapPanel{Children={Labelled("Navegador para login",LoginBrowser),renew}});
        Options.Children.Add(Channel);
        var accounts=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};
        accounts.Children.Add(Labelled("Canal salvo",SavedAccounts));
        var switchButton=Btn("Trocar canal",SwitchAccountClick);switchButton.VerticalAlignment=VerticalAlignment.Bottom;switchButton.Margin=new Thickness(0,0,0,0);
        Grid.SetColumn(switchButton,1);accounts.Children.Add(switchButton);Options.Children.Add(accounts);
        var fields=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*,*")};
        int index=0;
        foreach(var field in new[]{Labelled("Visibilidade",Privacy),Labelled("Playlist",PlaylistMode),Labelled("Conteúdo para crianças?",Audience)})
        {Grid.SetColumn(field,index++);fields.Children.Add(field);}
        Options.Children.Add(fields);
        Options.Children.Add(PlaylistLabel);Options.Children.Add(PlaylistName);
        PlaylistPicker.Children.Add(ExistingPlaylists);
        var refreshPlaylists=Btn("Atualizar playlists",RefreshPlaylistsClick);
        refreshPlaylists.Margin=new Thickness(0);refreshPlaylists.Height=PlaylistSearchBox.FieldHeight;refreshPlaylists.MinHeight=PlaylistSearchBox.FieldHeight;refreshPlaylists.VerticalAlignment=VerticalAlignment.Center;
        Grid.SetColumn(refreshPlaylists,1);PlaylistPicker.Children.Add(refreshPlaylists);
        Options.Children.Add(PlaylistPicker);Options.Children.Add(PlaylistNotice);
        Options.Children.Add(new WrapPanel{Children={Btn("Organizar playlist",OrderPlaylistClick),Btn("Regularizar pendências",RepairPlaylistClick),Btn("Gerenciar playlists",ManagePlaylistsClick)}});
        var linkRow=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=12};
        linkRow.Children.Add(ExistingVideoId);
        var linkButton=Btn("Vincular vídeo",LinkExistingClick);linkButton.Classes.Remove("blue");linkButton.Classes.Add("purple");linkButton.Margin=new Thickness(0);linkButton.VerticalAlignment=VerticalAlignment.Stretch;
        Grid.SetColumn(linkButton,1);linkRow.Children.Add(linkButton);
        Options.Children.Add(new StackPanel{Spacing=6,Children={new TextBlock{Text="Vincular vídeo já publicado (ID)",FontWeight=Avalonia.Media.FontWeight.SemiBold},linkRow,
            new TextBlock{Text="Selecione uma linha da fila e informe o ID de 11 caracteres do vídeo existente no canal.",TextWrapping=Avalonia.Media.TextWrapping.Wrap,FontSize=12}}});
        Options.Children.Add(new WrapPanel{Children={LongVideos,AutoOrder}});
        Queue.Columns.Add(new DataGridTemplateColumn{Header="Enviar",Width=new DataGridLength(84),MinWidth=84,CellTemplate=new FuncDataTemplate<UploadRow>((_,_)=>{
            var check=new CheckBox{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};check.Classes.Add("table-check");
            check.Bind(ToggleButton.IsCheckedProperty,new Binding(nameof(UploadRow.Selected)){Mode=BindingMode.TwoWay});
            check.Bind(IsEnabledProperty,new Binding(nameof(UploadRow.CanSelect)));return check;
        })});
        void TextColumn(string header,string property,double width,bool star=false)
        {
            Queue.Columns.Add(new DataGridTextColumn{Header=header,Binding=new Binding(property){Mode=BindingMode.OneWay},Width=new DataGridLength(width,star?DataGridLengthUnitType.Star:DataGridLengthUnitType.Pixel),MinWidth=star?150:width,IsReadOnly=true});
        }
        TextColumn("Ordem",nameof(UploadRow.Ordem),84);
        TextColumn("Vídeo",nameof(UploadRow.Title),3,true);
        TextColumn("Módulo",nameof(UploadRow.Module),1,true);
        TextColumn("Situação",nameof(UploadRow.Status),172);
        Queue.Columns.Add(new DataGridTemplateColumn{Header="Upload",Width=new DataGridLength(130),MinWidth=130,CellTemplate=new FuncDataTemplate<UploadRow>((_,_)=>{
            var bar=new ProgressBar{Minimum=0,Maximum=100,Height=18,VerticalAlignment=VerticalAlignment.Center};
            bar.Bind(ProgressBar.ValueProperty,new Binding(nameof(UploadRow.Percent)){Mode=BindingMode.OneWay});
            var label=new TextBlock{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            label.Bind(TextBlock.TextProperty,new Binding(nameof(UploadRow.PercentText)){Mode=BindingMode.OneWay});
            return new Grid{Margin=new Thickness(6,0),Children={bar,label}};
        })});
        TextColumn("Velocidade",nameof(UploadRow.Speed),116);
        TextColumn("Restante",nameof(UploadRow.Remaining),104);
        TextColumn("Duração",nameof(UploadRow.DurationText),104);
        TextColumn("Playlist",nameof(UploadRow.PlaylistStatus),110);
        TextColumn("Detalhes",nameof(UploadRow.Detail),2,true);
        ToolTip.SetTip(Upload,StudioHelp.Describe("Enviar / retomar selecionados"));
        ToolTip.SetTip(Cancel,StudioHelp.Describe("Cancelar operação"));
        ToolTip.SetTip(focusQueue,StudioHelp.Describe("Expandir tabela"));
        ToolTip.SetTip(hideQueue,StudioHelp.Describe("Ocultar tabela"));
        ToolTip.SetTip(PlaylistName,"Nome da playlist a criar. Em branco, usa o nome do curso da biblioteca.");
        ToolTip.SetTip(ExistingVideoId,"Identificador de um vídeo já publicado no canal.");
        ToolTip.SetTip(ExistingPlaylists,"Digite parte do nome ou do ID e escolha a playlist existente que receberá os vídeos.");
        ToolTip.SetTip(LongVideos,"O Studio consulta o YouTube ao conectar e marca sozinho. Marque só se a consulta não responder e o canal já estiver verificado.");
        ToolTip.SetTip(AutoOrder,"Organiza a playlist conforme a ordem da fila.");
        ToolTip.SetTip(Authorized,"Confirme que você possui direitos de publicação.");
        Upload.Classes.Add("green");Cancel.Classes.Add("red");focusQueue.Classes.Add("blue");hideQueue.Classes.Add("purple");
        Upload.Click+=UploadClick;Cancel.Click+=CancelClick;
        var bottom=new StackPanel{Spacing=8,Children={Authorized,OverallProgress,Counters,LimitNotice,Status,new WrapPanel{Children={Upload,Cancel}}}};
        var tools=new WrapPanel{Children={Btn("Carregar vídeos da biblioteca",LoadClick),Btn("Adicionar MP4",FilesClick),Btn("Atualizar situação no YouTube",RefreshClick),Btn("Verificar canal",VerifyChannelClick),Btn("Limpar tabela",ClearQueueClick)}};
        // Keep all actions disabled while an operation is active, including the toolbar.
        var toolbarHost=new StackPanel{Margin=new Thickness(0,12,0,6),Children={tools}};
        ToolbarHost=toolbarHost;
        var grid=new Grid{Margin=new Thickness(14),RowDefinitions=new RowDefinitions("Auto,Auto,Auto,*,Auto,0")};
        SettingsExpander=new Expander{Header="Conta e configurações de publicação",IsExpanded=true,Content=Options,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var scroll=new ScrollViewer{Content=SettingsExpander,VerticalAlignment=VerticalAlignment.Top,MaxHeight=300,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        queueLayout=grid;
        grid.SizeChanged+=(_,_)=>ResizeQueueSettings();
        toolbarHost.SizeChanged+=(_,_)=>ResizeQueueSettings();
        bottom.SizeChanged+=(_,_)=>ResizeQueueSettings();
        queueSettings=scroll;
        focusQueue.Click+=(_,_)=>SetQueueView(scroll.IsVisible?"expanded":"normal");
        hideQueue.Click+=(_,_)=>SetQueueView(queueTableArea?.IsVisible==false?"normal":"hidden");
        var viewButtons=new WrapPanel{Margin=new Thickness(0,0,0,6),Children={focusQueue,hideQueue}};
        queueTop=viewButtons;queueFooter=bottom;
        // View buttons, settings and toolbar share one vertical scroll region: in short windows it scrolls instead of
        // squeezing the queue to a single row or pushing the fixed upload actions below the window.
        queueUpper=new ScrollViewer{AllowAutoHide=false,VerticalAlignment=VerticalAlignment.Top,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Content=new StackPanel{Children={viewButtons,scroll,toolbarHost}}};
        grid.Children.Add(queueUpper);
        var queueArea=new Grid{Children={Queue,EmptyQueue},Margin=new Thickness(0,6,0,6),MinHeight=MinimumQueueHeight-12};
        queueTableArea=queueArea;Grid.SetRow(queueArea,3);grid.Children.Add(queueArea);
        Grid.SetRow(bottom,4);grid.Children.Add(bottom);Content=grid;
        rows.CollectionChanged+=(_,_)=>EmptyQueue.IsVisible=rows.Count==0;
    }
    private void ResizeQueueSettings()
    {
        if(queueLayout==null||queueSettings==null||queueTableArea==null)return;
        var height=queueLayout.Bounds.Height;if(height<=0)return;
        var footer=queueFooter?.Bounds.Height??0;
        var top=(queueTop?.Bounds.Height??0)+(queueTop?.Margin.Bottom??0);
        var toolbar=(ToolbarHost?.Bounds.Height??0)+(ToolbarHost?.Margin.Top??0)+(ToolbarHost?.Margin.Bottom??0);
        var available=height-footer-top-toolbar;
        var limit=queueTableArea.IsVisible?Math.Clamp(Math.Min(height*0.37,available-MinimumQueueHeight),90,330):Math.Max(48,available);
        if(Math.Abs(queueSettings.MaxHeight-limit)>0.5)queueSettings.MaxHeight=limit;
        if(queueUpper!=null)
        {
            var upper=Math.Max(0,height-footer-(queueTableArea.IsVisible?MinimumQueueHeight:0));
            if(Math.Abs(queueUpper.MaxHeight-upper)>0.5||double.IsPositiveInfinity(queueUpper.MaxHeight))queueUpper.MaxHeight=upper;
        }
    }
    private void SetQueueView(string mode)
    {
        if(queueSettings==null||queueTableArea==null)return;
        queueSettings.IsVisible=mode!="expanded";
        queueTableArea.IsVisible=mode!="hidden";
        if(queueLayout!=null)
        {
            queueLayout.RowDefinitions[1].Height=GridLength.Auto;
            queueLayout.RowDefinitions[5].Height=mode=="hidden"?new GridLength(1,GridUnitType.Star):new GridLength(0);
            queueLayout.RowDefinitions[3].Height=mode=="hidden"?new GridLength(0):new GridLength(1,GridUnitType.Star);
            ResizeQueueSettings();
        }
        focusQueue.Content=mode=="expanded"?"Restaurar configurações":"Expandir tabela";
        hideQueue.Content=mode=="hidden"?"Mostrar tabela":"Ocultar tabela";
    }
    private async Task<List<string>> PickFiles(string title,string pattern,bool multiple)
    {
        if(TopLevel.GetTopLevel(this) is not TopLevel top)return [];
        var result=await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title=title,AllowMultiple=multiple,FileTypeFilter=[new FilePickerFileType(title){Patterns=[pattern]}]});
        return result.Select(f=>f.TryGetLocalPath()).OfType<string>().ToList();
    }
    private async Task<bool> Confirm(string message,string title,Window? parent=null,string yesLabel="Sim")
    {
        if((parent??TopLevel.GetTopLevel(this)) is not Window owner)return false;
        var dialog=new Window{Title=title,Width=480,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var yes=new Button{Content=yesLabel};var no=new Button{Content="Não",IsDefault=true,IsCancel=true};
        if(yesLabel!="Sim")yes.Classes.Add("red");
        yes.Click+=(_,_)=>dialog.Close(true);no.Click+=(_,_)=>dialog.Close(false);
        dialog.Content=new StackPanel{Margin=new Thickness(18),Spacing=12,Children={new TextBlock{Text=message,TextWrapping=Avalonia.Media.TextWrapping.Wrap},new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8,Children={no,yes}}}};
        StudioTray.EnsureVisible(owner);WindowResize.EnableNotice(dialog);return await dialog.ShowDialog<bool>(owner);
    }
    public YouTubePanel()
    {
        BuildUi(); Queue.ItemsSource=rows; RefreshCounters();
        refreshTimer.Tick+=async (_,_)=>{if(IsVisible&&!IsBusy&&service!=null&&rows.Any(r=>r.VideoId!=null&&r.State==UploadState.Received))await QueryStatus(false);};
        Privacy.SelectionChanged+=(_,_)=>{FollowPrivacy();SaveQuietly();};SavedAccounts.DropDownClosed+=async(_,_)=>{if(PendingChannel!=null)await SwitchToSelected();};
        PlaylistMode.SelectionChanged+=(_,_)=>{UpdatePlaylistPicker();SaveQuietly();};
        ExistingPlaylists.SelectionChanged+=(_,_)=>{if(!loading&&!updatingPlaylists){selectedPlaylistId=ExistingPlaylists.SelectedValue as string;PlaylistNotice.Text=selectedPlaylistId==null?"Selecione uma playlist do canal.":"Playlist selecionada.";SaveQuietly();}}; UpdatePlaylistPicker();
        Audience.SelectionChanged+=(_,_)=>SaveQuietly();PlaylistName.LostFocus+=(_,_)=>SaveQuietly();
        LongVideos.IsCheckedChanged+=(_,_)=>SaveQuietly();AutoOrder.IsCheckedChanged+=(_,_)=>SaveQuietly();
    }
    private void Busy(bool value) { if(!value)IsUploading=false; Options.IsEnabled=Authorized.IsEnabled=!value;if(ToolbarHost!=null)ToolbarHost.IsEnabled=!value; Upload.IsEnabled=!value&&service!=null; foreach(var row in rows)row.SetBusy(value); Cancel.IsEnabled=value; }
    private int window=1;
    /// <summary>A janela extra usa as mesmas contas salvas, com fila própria.</summary>
    internal async void InitializePersistence(int windowNumber=1)
    {
        window=windowNumber;
        if(!OperatingSystem.IsLinux()){Status.Text="Use a edição WPF no Windows.";IsEnabled=false;return;}
        disk=new(ProtectedStudioStore.DefaultDirectory);
        refreshTimer.Start();
        Busy(false);
        RefreshAccounts();
        await RestoreConnection();
    }
    private void Persist()
    {
        if(disk==null||string.IsNullOrEmpty(channelId)||loading)return;
        disk.Save(ProtectedStudioStore.QueueName(channelId,window),new SavedQueue(rows.Select(r=>r.Snapshot()).ToList(),new(playlists),blockedUntil,Privacy.SelectedIndex,PlaylistMode.SelectedIndex,PlaylistName.Text??"",Audience.SelectedIndex,LongVideos.IsChecked==true,selectedPlaylistId,AutoOrder.IsChecked==true,cleared,libraryRoot));
    }
    private void SaveQuietly()
    {
        try{Persist();}catch{Status.Text="Não foi possível salvar a fila local. Confira espaço e permissões; não envie novos vídeos até corrigir.";}
    }
    internal bool SaveForClose()
    {
        if(IsBusy)return false;
        try{Persist();return true;}
        catch{Status.Text="Não foi possível salvar a fila. Desbloqueie o cofre antes de fechar.";return false;}
    }
    private void LoadQueue(string id)
    {
        if(disk==null)return;
        var saved=disk.Read<SavedQueue>(ProtectedStudioStore.QueueName(id,window));
        // Opção marcada antes da primeira conexão: o canal novo ainda não tem fila salva e não pode desmarcá-la.
        bool longVideos=channelId==""&&LongVideos.IsChecked==true;
        loading=true;
        try
        {
            rows.Clear();uploaded.Clear();playlists.Clear();blockedUntil=null;cleared=[];
            Authorized.IsChecked=false;
            selectedPlaylistId=null;catalog=[];Privacy.SelectedIndex=0;PlaylistMode.SelectedIndex=0;PlaylistName.Text="";Audience.SelectedIndex=0;LongVideos.IsChecked=longVideos;AutoOrder.IsChecked=true;
            if(saved!=null)
            {
                foreach(var entry in saved.Rows)
                {
                    if(entry.ChannelId!=null&&entry.ChannelId!=id)throw new InvalidDataException("Fila de outro canal.");
                    Add(UploadRow.Restore(entry));
                }
                foreach(var pair in saved.Playlists)playlists[pair.Key]=pair.Value;
                cleared=(saved.Cleared??[]).Where(c=>c.ChannelId==null||c.ChannelId==id).ToList();
                blockedUntil=saved.BlockedUntil;Privacy.SelectedIndex=Math.Clamp(saved.Privacy,0,2);
                selectedPlaylistId=saved.ExistingPlaylistId??(saved.Mode==3?saved.Name:null);PlaylistName.Text=saved.Mode==3&&saved.ExistingPlaylistId==null?"":saved.Name;PlaylistMode.SelectedIndex=Math.Clamp(saved.Mode,0,3);
                Audience.SelectedIndex=Math.Clamp(saved.Audience,0,2);LongVideos.IsChecked=saved.LongVideos;AutoOrder.IsChecked=saved.AutoOrder;
            }
            // A pasta mudou enquanto este canal estava desconectado. Janela extra não guarda a pasta: a fila dela volta inteira.
            var root=LibraryPlace?.Invoke().Root;
            if(window==1&&saved?.LibraryRoot is {} before&&Directory.Exists(root)&&!LocalLibrary.SameFolder(before,root))DropOutside(root);
            if(Directory.Exists(root))libraryRoot=root;
        }
        finally{loading=false;FollowPrivacy();UpdatePlaylistPicker();RefreshCounters();}
    }
    private async Task RestoreConnection(SavedOAuth? chosen=null)
    {
        if(IsBusy||disk==null||(service!=null&&chosen==null))return;
        operation=new CancellationTokenSource(TimeSpan.FromSeconds(45));Busy(true);restoring=true;
        try
        {
            var saved=chosen??ProtectedOAuthStore.Load(disk);
            if(saved==null){Status.Text="Conecte o Google uma vez para salvar a sessão no cofre Linux.";return;}
            if(service==null)Channel.Text="Restaurando sessão Google...";
            Persist();
            var secrets=new ClientSecrets{ClientId=saved.ClientId,ClientSecret=saved.ClientSecret};
            var token=Newtonsoft.Json.JsonConvert.DeserializeObject<TokenResponse>(saved.TokenJson)??throw new InvalidDataException();
            var store=new ProtectedOAuthStore(disk,secrets);
            await store.StoreAsync(ProtectedOAuthStore.User,token);
            var flow=new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer{ClientSecrets=secrets,Scopes=[YouTubeService.Scope.YoutubeForceSsl],DataStore=store,HttpClientFactory=GoogleLogin.Network(network)});
            var credential=new UserCredential(flow,ProtectedOAuthStore.User,token);
            await AcceptCredential(credential,store,saved.ChannelId,operation.Token);
        }
        catch(OperationCanceledException){if(service==null)Channel.Text="Sessão não confirmada";Status.Text="Restauração cancelada ou sem resposta. Tente Conectar com Google novamente; se a autorização expirou, use Renovar permissões."+StillConnected();}
        catch(Exception ex) when(LinuxSecrets.Explain(ex) is { } vault){if(service==null)Channel.Text="Sessão não confirmada";Status.Text=vault+(LinuxSecrets.IsLost(ex)?" Clique em Conectar com Google para resolver.":"")+StillConnected();}
        catch(Exception ex){if(service==null)Channel.Text="Sessão não confirmada";Status.Text=(ex is Google.Apis.Auth.OAuth2.Responses.TokenResponseException?"Autorização expirada ou revogada. Use Renovar permissões, sem importar o JSON novamente.":"Não foi possível restaurar a sessão. Confira conexão ou reconecte. A fila local foi preservada.")+StillConnected();}
        finally{restoring=false;operation.Dispose();operation=null;Busy(false);RefreshCounters();}
    }
    private string StillConnected()=>service==null?"":" O canal não foi trocado; continua conectado: "+connectedAs;
    private async Task AcceptCredential(UserCredential credential,ProtectedOAuthStore? store,string? expected,CancellationToken token)
    {
        var candidate=new YouTubeService(new BaseClientService.Initializer{HttpClientInitializer=credential,ApplicationName="Video Downloader Studio",HttpClientFactory=GoogleLogin.Network(network)});
        bool accepted=false;
        try
        {
            var request=candidate.Channels.List("snippet,status");request.Mine=true;
            var result=await request.ExecuteAsync(token);
            var channel=result.Items?.SingleOrDefault()??throw new InvalidOperationException("Canal não identificado.");
            if(expected!=null&&expected!=channel.Id)throw new InvalidOperationException("Canal diferente da sessão salva.");
            if(disk!=null)
            {
                Persist();
                var savedQueue=disk.Read<SavedQueue>(ProtectedStudioStore.QueueName(channel.Id,window));
                if(savedQueue?.Rows.Any(r=>r.ChannelId!=null&&r.ChannelId!=channel.Id)==true)throw new InvalidDataException("Fila de outro canal.");
                store?.Activate(channel.Id,credential.Token,channel.Snippet.Title??channel.Id,channel.Snippet.CustomUrl??"");
                LoadQueue(channel.Id);
            }
            bool switched=service!=null&&channelId!=channel.Id;
            oauth?.Deactivate();service?.Dispose();
            oauth=store;service=candidate;channelId=channel.Id;accepted=true;
            ShowLongUploads(channel.Status?.LongUploadsStatus);
            RefreshAccounts();
            connectedAs=ChannelName.Label(channel.Snippet.Title,channel.Snippet.CustomUrl,channel.Id);
            Channel.Text=ChannelName.Connected(connectedAs);ToolTip.SetTip(Channel,"ID do canal: "+channel.Id);
            Status.Text=switched?$"Canal trocado para {connectedAs}. A fila deste canal foi aberta; nenhum envio automático.":restoring?"Sessão restaurada. Fila recuperada; nenhum envio automático.":"Conta conectada. Sessão protegida no Linux.";
            if(string.IsNullOrEmpty(credential.Token.RefreshToken))Status.Text+=" Google não forneceu token de renovação. Use Renovar permissões se precisar manter a sessão após reiniciar.";
            if(UploadPreflight.LongVideos(longUploads)==false)Status.Text+=" Vídeos acima de 15 minutos: "+UploadPreflight.LongVideosHelp(longUploads);
            await DescribeOtherAccounts(token);
            try{await RefreshCatalog(token);Status.Text+=$" {catalog.Count} playlists carregadas.";}
            catch(Exception){Status.Text+=" Não foi possível carregar as playlists; atualize a lista de playlists.";}
            try{await RefreshRemote(token);await RefreshPendingMembership(token);Persist();}
            catch(Exception){Status.Text+=" Consulta de processamento indisponível; use Atualizar situação.";}
        }
        finally{if(!accepted)candidate.Dispose();}
    }
    // O próprio YouTube informa se o canal aceita vídeos acima de 15 minutos; a opção da tela acompanha a resposta.
    private string? longUploads;
    private void ShowLongUploads(string? status)
    {
        longUploads=status;
        if(UploadPreflight.LongVideos(status) is bool allowed)LongVideos.IsChecked=allowed;
    }
    // O canal pode ter sido verificado depois da conexão: consulta de novo antes de enviar.
    private async Task RefreshLongUploads(CancellationToken token)
    {
        if(service==null||longUploads==UploadPreflight.LongAllowed)return;
        try
        {
            var request=service.Channels.List("status");request.Mine=true;
            ShowLongUploads((await request.ExecuteAsync(token)).Items?.SingleOrDefault()?.Status?.LongUploadsStatus);
        }
        catch(Exception) when(!token.IsCancellationRequested){/* Sem resposta, vale a última situação conhecida. */}
    }
    // Contas salvas por versões antigas não têm o @. O canal conectado consulta o nome público das outras.
    private async Task DescribeOtherAccounts(CancellationToken token)
    {
        if(disk==null||oauth==null||service==null)return;
        try
        {
            var missing=ProtectedOAuthStore.Accounts(disk).Where(a=>a.ChannelId!=channelId&&string.IsNullOrEmpty(a.Handle)).Select(a=>a.ChannelId).Take(50).ToArray();
            if(missing.Length==0)return;
            var request=service.Channels.List("snippet");request.Id=missing;
            var names=((await request.ExecuteAsync(token)).Items??[]).Where(c=>!string.IsNullOrWhiteSpace(c.Snippet?.CustomUrl))
                .ToDictionary(c=>c.Id,c=>(c.Snippet.Title??c.Id,c.Snippet.CustomUrl));
            if(names.Count>0){oauth.Describe(names);RefreshAccounts();}
        }
        catch(Exception){/* Só muda o texto da lista; a conta continua com o ID. */}
    }
    private string connectedAs="";
    private void RefreshAccounts(string? select=null)
    {
        if(disk==null)return;
        try
        {
            SavedAccounts.ItemsSource=ProtectedOAuthStore.Accounts(disk).Select(a=>new AccountChoice(a.ChannelId,ChannelName.Label(a.Title,a.Handle,a.ChannelId))).OrderBy(a=>a.Label).ToList();
            SavedAccounts.SelectedValue=select??(string.IsNullOrEmpty(channelId)?ProtectedOAuthStore.Load(disk)?.ChannelId:channelId);
        }
        catch(Exception ex){Status.Text=LinuxSecrets.Explain(ex)??"Não foi possível ler as contas salvas. As filas foram preservadas.";}
    }
    // Canal escolhido na lista que ainda não é o canal conectado.
    private string? PendingChannel=>SavedAccounts.SelectedValue is string id&&(service==null||id!=channelId)?id:null;
    private async void SwitchAccountClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy)return;
        if(service!=null&&PendingChannel==null){Status.Text="Este canal já está conectado. Escolha outro em Canal salvo.";return;}
        await SwitchToSelected();
    }
    private async Task<bool> SwitchToSelected()
    {
        if(IsBusy||disk==null||PendingChannel is not string id)return false;
        SavedOAuth? saved;try{saved=ProtectedOAuthStore.Accounts(disk).SingleOrDefault(a=>a.ChannelId==id);}catch{Status.Text="Não foi possível ler a conta salva.";return false;}
        if(saved==null){RefreshAccounts();Status.Text="A conta escolhida não está mais salva. Use Adicionar conta.";return false;}
        // Se a troca falhar, a escolha permanece na lista: Renovar permissões age sobre o canal selecionado.
        await RestoreConnection(saved);
        return service!=null&&channelId==id;
    }
    // Impede publicar ou gerenciar no canal antigo enquanto a lista mostra outro.
    private bool OtherChannelSelected()
    {
        if(service==null||PendingChannel==null)return false;
        Status.Text="O canal selecionado ainda não está conectado. Clique em Trocar canal, ou selecione de novo o canal conectado: "+connectedAs;
        return true;
    }
    private async void ConnectClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy||disk==null)return;
        if(PendingChannel!=null){await SwitchToSelected();return;}
        if(service!=null){Status.Text="Conta já conectada. Use Adicionar conta Google para outra conta ou Renovar permissões se necessário.";return;}
        try
        {
            var saved=ProtectedOAuthStore.Load(disk);
            if(saved!=null){await RestoreConnection(saved);return;}
        }
        catch(Exception ex){if(!await StartVaultOver(ex)||DesktopOAuthConfig.Bundled(typeof(YouTubePanel).Assembly)==null)return;}
        await BeginAuthorization(false);
    }
    private async void AddAccountClick(object sender,RoutedEventArgs e)=>await BeginAuthorization(false);
    private async void RenewPermissionsClick(object sender,RoutedEventArgs e)=>await BeginAuthorization(true);
    private async Task BeginAuthorization(bool renew)
    {
        if(IsBusy||disk==null)return;
        try
        {
            var expected=renew?(SavedAccounts.SelectedValue as string??ProtectedOAuthStore.Load(disk)?.ChannelId):null;
            var saved=expected==null?null:ProtectedOAuthStore.Accounts(disk).SingleOrDefault(a=>a.ChannelId==expected);
            var config=saved!=null?new DesktopOAuthConfig(saved.ClientId,saved.ClientSecret):
                ProtectedOAuthStore.ReadClient(disk)??DesktopOAuthConfig.Bundled(typeof(YouTubePanel).Assembly);
            if(config==null){Status.Text=DesktopOAuthConfig.Missing;return;}
            await AuthorizeNew(new ClientSecrets{ClientId=config.ClientId,ClientSecret=config.ClientSecret},renew,expected);
        }
        catch(Exception ex)
        {
            if(!await StartVaultOver(ex))return;
            var bundled=DesktopOAuthConfig.Bundled(typeof(YouTubePanel).Assembly);
            if(bundled!=null)await AuthorizeNew(new ClientSecrets{ClientId=bundled.ClientId,ClientSecret=bundled.ClientSecret},true,null);
        }
    }
    /// <summary>Explica por que o cofre não abriu. Se a chave se perdeu, oferece recomeçar, guardando os arquivos antigos.</summary>
    private async Task<bool> StartVaultOver(Exception cause)
    {
        Status.Text=LinuxSecrets.Explain(cause)??(cause is IOException?cause.Message:"Não foi possível ler a configuração protegida. Confira o cofre do sistema.");
        if(!LinuxSecrets.IsLost(cause))return false;
        if(!await Confirm(Status.Text+" Isso costuma acontecer depois de reinstalar o sistema ou trocar o chaveiro.\n\nPara conectar de novo, o Studio precisa recomeçar as contas, as filas do YouTube, a tabela guardada e o histórico que não abrem mais. Os vídeos não mudam, e os arquivos antigos vão para uma pasta separada, sem apagar nada.","Recomeçar contas salvas",null,"Recomeçar"))return false;
        try
        {
            var aside=await Task.Run(LinuxSecrets.SetAsideUnreadable);
            RefreshAccounts();if(service==null)Channel.Text="Nenhuma conta conectada";
            Status.Text="Pronto. Clique em Configurar OAuth (.json), escolha o arquivo do Google Cloud e autorize a conta. Os arquivos antigos ficaram em "+aside;
            return true;
        }
        catch(Exception ex){Status.Text="Não foi possível recomeçar as contas: "+(LinuxSecrets.Explain(ex)??ex.Message);return false;}
    }
    private async void ConfigureOAuthClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy||disk==null)return;
        try
        {
            var paths=await PickFiles("Credenciais OAuth desktop","*.json",false);
            if(paths.Count==0||IsBusy)return;
            using var stream=File.OpenRead(paths[0]);
            if(stream.Length>65536)throw new FormatException("Arquivo OAuth muito grande.");
            var config=DesktopOAuthConfig.Parse(stream);
            try{ProtectedOAuthStore.SaveClient(disk,config);ProtectedOAuthStore.Accounts(disk);}
            catch(Exception ex) when(ex is not UnauthorizedAccessException)
            {
                if(!await StartVaultOver(ex))return;
                ProtectedOAuthStore.SaveClient(disk,config);
            }
            await AuthorizeNew(new ClientSecrets{ClientId=config.ClientId,ClientSecret=config.ClientSecret},true,null);
        }
        catch{Status.Text="Não foi possível salvar a configuração OAuth desktop. Confira o JSON e o armazenamento protegido.";}
    }
    private void ForgetOAuthClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy||disk==null)return;
        try
        {
            if(ProtectedOAuthStore.Accounts(disk).Count!=0){Status.Text="Desconecte os canais salvos antes de remover o cliente OAuth local.";return;}
            ProtectedOAuthStore.ForgetClient(disk);Status.Text="Configuração OAuth local removida. O cliente incorporado, se houver, continua disponível.";
        }
        catch{Status.Text="Não foi possível remover a configuração local.";}
    }
    private async Task AuthorizeNew(ClientSecrets secrets,bool renew,string? expected)
    {
        operation=new CancellationTokenSource(GoogleLogin.Timeout);Busy(true);
        try
        {
            if(disk==null){Status.Text="Armazenamento seguro não inicializado.";return;}
            Status.Text="Verificando o cofre Linux. Desbloqueie a carteira se solicitado.";
            try{await Task.Run(()=>LinuxSecrets.Protect([]),operation.Token);}
            catch(OperationCanceledException){throw;}
            catch(Exception ex){Status.Text=(LinuxSecrets.Explain(ex)??(ex is IOException?ex.Message:"Cofre Linux indisponível. Desbloqueie KWallet/Secret Service."))+" Nenhuma credencial foi salva.";return;}
            operation.Token.ThrowIfCancellationRequested();
            Persist();
            Status.Text="Autorize sua conta Google no navegador e retorne ao Studio.";
            var store=new ProtectedOAuthStore(disk,secrets);
            var receiver=new StudioCodeReceiver(GoogleLogin.FindBrowser(Math.Max(0,LoginBrowser.SelectedIndex)));
            Status.Text="Conclua a autorização no navegador escolhido. O Google define os métodos de verificação de identidade. Você tem até 15 minutos.";
            var credential=await GoogleWebAuthorizationBroker.AuthorizeAsync(new GoogleAuthorizationCodeFlow.Initializer{ClientSecrets=secrets,Prompt=GoogleLogin.Prompt(renew)},[YouTubeService.Scope.YoutubeForceSsl],ProtectedOAuthStore.User,true,operation.Token,(IDataStore?)store??new NullDataStore(),receiver);
            await AcceptCredential(credential,store,expected,operation.Token);
        }
        catch(OperationCanceledException){Status.Text="Conexão cancelada ou tempo de 15 minutos excedido. Nenhuma troca de canal realizada.";}
        catch(Exception ex){Status.Text=GoogleLogin.Explain(ex);}
        finally{operation.Dispose();operation=null;Busy(false);RefreshCounters();RefreshAccounts(expected);}
    }
    private void DisconnectClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy)return;
        try
        {
            Persist();
            if(disk!=null)ProtectedOAuthStore.Forget(disk,channelId);
            oauth?.Deactivate();oauth=null;service?.Dispose();service=null;channelId="";
            rows.Clear();uploaded.Clear();playlists.Clear();blockedUntil=null;cleared=[];Authorized.IsChecked=false;LongVideos.IsChecked=false;longUploads=null;catalog=[];selectedPlaylistId=null;UpdatePlaylistPicker();
            RefreshAccounts();Channel.Text="Nenhuma conta conectada";Status.Text="Sessão local removida. Fila preservada por canal. Revogue a concessão no Google se desejar.";
            Busy(false);RefreshCounters();
        }
        catch{Status.Text="Não foi possível salvar a fila ou remover as credenciais. Confira o armazenamento local.";}
    }
    private void Add(UploadRow row)
    {
                if(rows.Any(x=>string.Equals(x.Path,row.Path,StringComparison.Ordinal)))return;
        if(row.Length==0&&!loading)
        {
            try{var f=new FileInfo(row.Path);if(f.Exists){row.Length=f.Length;row.LastWriteUtc=f.LastWriteTimeUtc.Ticks;}}catch{}
        }
        if(!loading&&cleared.FirstOrDefault(c=>TableCleanup.SameFile(c.Path,c.Length,c.LastWriteUtc,row.Path,row.Length,row.LastWriteUtc)) is SavedUpload sent)
        {
            // Mesmo arquivo já enviado antes de limpar a fila: volta com o ID do YouTube, sem novo upload.
            cleared.Remove(sent);
            row=UploadRow.Restore(sent with {Order=row.Ordem,Title=row.Title,Module=row.Module,Selected=true,Manual=row.Manual});
        }
        rows.Add(row);row.PropertyChanged+=(_,e)=>{RefreshCounters();if(e.PropertyName==nameof(UploadRow.Selected))SaveQuietly();};
        RefreshCounters();SaveQuietly();
    }
    // Pasta da biblioteca a que a fila pertence e a da última confirmação de direitos.
    private string? libraryRoot,rightsRoot;
    /// <summary>A pasta da biblioteca mudou: os vídeos da anterior saem da fila e os direitos precisam ser confirmados de novo.
    /// Com um envio em andamento, ou se a pasta ainda não existe, a fila fica como está e é acertada na próxima verificação.</summary>
    internal void LibraryFolderChanged(string root)
    {
        if(rightsRoot!=null&&!LocalLibrary.SameFolder(rightsRoot,root))Authorized.IsChecked=false;
        rightsRoot=root;
        if(libraryRoot==null){libraryRoot=root;return;}
        if(LocalLibrary.SameFolder(libraryRoot,root)||IsBusy||!Directory.Exists(root))return;
        libraryRoot=root;
        var removed=DropOutside(root);
        if(removed>0)Status.Text=UploadSources.FolderChanged(removed);
        SaveQuietly();
    }
    private int DropOutside(string folder)
    {
        var old=rows.Where(r=>UploadSources.Leaves(r.Manual,r.Path,folder)).ToList();
        // Envio feito ou não confirmado fica registrado: se o MP4 voltar à fila, não é publicado de novo.
        Remember(old.Where(r=>r.VideoId!=null||r.State is UploadState.Unconfirmed or UploadState.Cancelled));
        foreach(var row in old)rows.Remove(row);
        if(old.Count>0)RefreshCounters();
        return old.Count;
    }
    /// <summary>Pasta de destino e número de aulas da biblioteca desta janela.</summary>
    internal Func<(int Lessons,string? Root)>? LibraryPlace { get; set; }
    // Só o autoteste responde no lugar das caixas de diálogo.
    private Action<string>? noticeProbe;
    private Func<string,string?>? folderProbe;
    /// <summary>Um clique que não pode continuar sempre avisa o motivo em uma caixa, além da linha de situação.</summary>
    private async Task Refuse(string reason)
    {
        Status.Text=reason.ReplaceLineEndings(" ");
        if(noticeProbe!=null){noticeProbe(reason);return;}
        if(TopLevel.GetTopLevel(this) is not Window owner)return;
        var dialog=new Window{Title="YouTube Studio",Width=480,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var ok=new Button{Content="OK",IsDefault=true,IsCancel=true,HorizontalAlignment=HorizontalAlignment.Right};ok.Click+=(_,_)=>dialog.Close();
        dialog.Content=new StackPanel{Margin=new Thickness(18),Spacing=12,Children={new TextBlock{Text=reason,TextWrapping=Avalonia.Media.TextWrapping.Wrap},ok}};
        StudioTray.EnsureVisible(owner);WindowResize.EnableNotice(dialog);await dialog.ShowDialog(owner);
    }
    private async Task<string?> AskFolder()
    {
        var (lessons,root)=LibraryPlace?.Invoke()??(0,null);
        var prompt=UploadSources.FolderPrompt(lessons,root);
        if(folderProbe!=null)return folderProbe(prompt);
        if(TopLevel.GetTopLevel(this) is not { } top||!await Confirm(prompt,UploadSources.FolderTitle))return null;
        var start=Directory.Exists(root)?await top.StorageProvider.TryGetFolderFromPathAsync(root):null;
        var picked=await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{Title=UploadSources.FolderTitle,AllowMultiple=false,SuggestedStartLocation=start});
        return picked.FirstOrDefault()?.TryGetLocalPath();
    }
    private async void LoadClick(object sender, RoutedEventArgs e)
    {
        if(service==null){await Refuse(UploadSources.NotConnected);return;}
        try
        {
            var found=(Library?.Invoke()??[]).ToList();var source=LibraryPlace?.Invoke().Root;
            if(found.Count==0)
            {
                // Nada na biblioteca desta janela: sem isto o botão parecia não fazer nada.
                if(await AskFolder() is not { } folder){Status.Text=UploadSources.NothingAdded;return;}
                found=LocalLibrary.Read(folder,true).Select(v=>new UploadRow(v.Lesson.Ordem,CourseManifest.FileStem(v.Lesson),v.Lesson.Modulo??"",v.Path)).ToList();
                if(found.Count==0){await Refuse(LocalLibrary.NoVideos);return;}
                source=folder;
            }
            var removed=!IsBusy&&Directory.Exists(source)?DropOutside(source):0;
            if(removed>0)Authorized.IsChecked=false;
            foreach(var row in found)Add(row);
            Status.Text=$"{rows.Count} MP4 na fila."+(removed>0?$" {removed} de outra pasta saíram.":"");
        }
        catch(Exception ex){await Refuse("Não foi possível montar a fila: "+ex.Message);}
    }
    private async void FilesClick(object sender, RoutedEventArgs e)
    {
        if(service==null){Status.Text="Conecte o canal antes de montar a fila.";return;}
        var paths=await PickFiles("Vídeos MP4","*.mp4",true);
        if(!IsBusy&&service!=null)
            foreach (var path in paths) Add(new(rows.Count + 1, System.IO.Path.GetFileNameWithoutExtension(path), "", path){Manual=true});
    }
    private string counterSnapshot="";
    private void RefreshCounters()
    {
        var selected=rows.Where(r=>r.Selected).ToList();
        int received=selected.Count(r=>r.VideoId!=null);
        int processed=selected.Count(r=>r.State==UploadState.Processed);
        int pending=selected.Count(r=>r.State==UploadState.Received);
        int failed=selected.Count(r=>r.State is UploadState.Failed or UploadState.Rejected);
        int uncertain=selected.Count(r=>r.State is UploadState.Unconfirmed or UploadState.Cancelled);
        int waiting=selected.Count(r=>r.State==UploadState.Waiting);
        int limited=selected.Count(r=>r.State==UploadState.WaitingLimit);
        int active=selected.Count(r=>r.State==UploadState.Sending);
        counterSnapshot=$"Selecionados: {selected.Count} | Recebidos (total): {received} | Processados: {processed} | Processando: {pending} | Falhas/rejeições: {failed} | Não confirmados/cancelados: {uncertain} | Aguardando: {waiting} | Aguardando limite: {limited} | Enviando: {active} | Playlists pendentes: {selected.Count(r=>r.PlaylistPending&&r.VideoId!=null)}";
        IEnumerable<FailedItem> Why(Func<UploadRow,bool> match,Func<UploadRow,string> reason)=>selected.Where(match).Select(r=>new FailedItem(r.Ordem,r.Title,reason(r)));
        StudioCounters.Render(Counters,counterSnapshot,part=>
            part.StartsWith("Falhas")?FailureReport.Uploads(Why(r=>r.State is UploadState.Failed or UploadState.Rejected,r=>r.Detail)):
            part.StartsWith("Não confirmados")?FailureReport.Unconfirmed(Why(r=>r.State is UploadState.Unconfirmed or UploadState.Cancelled,r=>r.Detail)):
            part.StartsWith("Aguardando limite")?FailureReport.Limited(Why(r=>r.State==UploadState.WaitingLimit,r=>r.Detail)):
            part.StartsWith("Playlists pendentes")?FailureReport.Playlists(Why(r=>r.PlaylistPending&&r.VideoId!=null,r=>r.PlaylistIssue)):null);
        OverallProgress.Value=selected.Count==0?0:selected.Average(r=>r.Percent);
        LimitNotice.Text=blockedUntil is DateTimeOffset until?$"Limite do canal: nova tentativa manual sugerida após {until.ToLocalTime():dd/MM HH:mm}. O horário é estimado, não confirmado pelo YouTube.":limited>0?"Há vídeos aguardando liberação de limite. Retome manualmente quando resolvido.":"";
        LimitNotice.IsVisible=LimitNotice.Text.Length>0;
    }
    private static string? Reason(Exception? ex)
    {
        if(ex is Google.GoogleApiException api)
        {
            var reason=api.Error?.Errors?.FirstOrDefault()?.Reason;
            if(reason!=null && System.Text.RegularExpressions.Regex.IsMatch(reason,@"^[a-zA-Z0-9_]{1,80}$"))return reason;
            return "HTTP_"+(int)api.HttpStatusCode;
        }
        return null;
    }
    private static string Describe(Exception? ex) => ex is InvalidOperationException op && (op.Message.StartsWith("Playlist")||op.Message.StartsWith("Há playlists")||op.Message.StartsWith("Reutilização")||op.Message.StartsWith("Informe o ID")||op.Message.StartsWith("O vídeo não pertence")) ? op.Message : Reason(ex) is string reason
        ? UploadOutcome.Explain(reason) + " (" + reason + ")"
        : ex is IOException ? "Falha de arquivo ou comunicação; confirme no YouTube antes de repetir."
        : "Resposta não confirmada; confira a conta e o YouTube Studio.";
    private async Task RefreshRemote(CancellationToken token)
    {
        if(service==null)return;
        foreach(var batch in rows.Where(r=>r.VideoId!=null&&r.ChannelId==channelId).Chunk(50))
        {
            var req=service.Videos.List("status,processingDetails");
            req.Id=string.Join(",",batch.Select(r=>r.VideoId));
            var response=await req.ExecuteAsync(token);
            foreach(var row in batch)
            {
                var video=response.Items?.FirstOrDefault(v=>v.Id==row.VideoId);
                if(video==null){row.SetState(UploadState.Unconfirmed,"ID não encontrado; confira o canal. Não reenviar automaticamente.");continue;}
                var state=UploadOutcome.FromRemote(video.Status?.UploadStatus,video.ProcessingDetails?.ProcessingStatus);
                var reason=video.Status?.RejectionReason??video.Status?.FailureReason??video.ProcessingDetails?.ProcessingFailureReason;
                var detail=state is UploadState.Failed or UploadState.Rejected?UploadOutcome.Explain(reason):state==UploadState.Received?"Arquivo recebido; processamento remoto pendente.":"Processamento confirmado pelo YouTube.";
                if(row.PlaylistPending)detail+=" Playlist pendente: "+row.PlaylistIssue;
                row.SetState(state,detail);
            }
        }
    }
    private async void RefreshClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy)return;if(PendingChannel!=null){await SwitchToSelected();return;}
        if(service==null){await RestoreConnection();return;}
        await QueryStatus(true);
    }
    private async Task QueryStatus(bool manual)
    {
        if(IsBusy||service==null)return;
        operation=new CancellationTokenSource(TimeSpan.FromSeconds(45));Busy(true);
        try{if(manual){var check=service.Channels.List("snippet");check.Mine=true;var result=await check.ExecuteAsync(operation.Token);if(result.Items?.SingleOrDefault()?.Id!=channelId)throw new InvalidOperationException("Canal diferente da sessão salva.");}if(manual)await RefreshCatalog(operation.Token);await RefreshRemote(operation.Token);if(manual)await RefreshPendingMembership(operation.Token);Persist();if(manual)Status.Text="Situações dos IDs conhecidos atualizadas. Nenhum upload realizado.";}
        catch(OperationCanceledException){if(manual)Status.Text="Consulta cancelada.";}
        catch(Exception ex)
        {
            if(IsAuthenticationError(ex)){InvalidateConnection();Status.Text="Autorização indisponível. Atualize a situação ou conecte novamente. Fila preservada.";}
            else if(manual)Status.Text="Consulta interrompida: "+Describe(ex);
        }
        finally{operation.Dispose();operation=null;Busy(false);RefreshCounters();}
    }
    private static bool IsAuthenticationError(Exception? ex)=>ex is TokenResponseException||ex is Google.GoogleApiException api&&api.HttpStatusCode==System.Net.HttpStatusCode.Unauthorized;
    private void InvalidateConnection(){oauth?.Deactivate();oauth=null;service?.Dispose();service=null;catalog=[];UpdatePlaylistPicker();Authorized.IsChecked=false;Channel.Text="Sessão não confirmada";}
    private void VerifyChannelClick(object sender,RoutedEventArgs e)
    {
        try{Process.Start(new ProcessStartInfo("https://www.youtube.com/verify"){UseShellExecute=true});}
        catch{Status.Text="Abra https://www.youtube.com/verify no navegador.";}
    }
    private void ApplyLimit(string? reason,IEnumerable<UploadRow> selected)
    {
        if(!UploadPreflight.IsLimit(reason))return;
        blockedUntil=UploadPreflight.SuggestedRetry(reason,DateTimeOffset.UtcNow)??blockedUntil;
        foreach(var row in selected.Where(r=>r.VideoId==null&&r.State is UploadState.Waiting or UploadState.WaitingLimit or UploadState.Failed))
            row.SetState(UploadState.WaitingLimit,UploadOutcome.Explain(reason));
        Persist();
    }
    // A lista de playlists acompanha a visibilidade escolhida; o filtro ao lado dela permite ver as demais.
    private void FollowPrivacy()=>ExistingPlaylists.PrivacyFilter=Privacy.SelectedIndex+1;
    private void UpdatePlaylistPicker()
    {
        bool existing=PlaylistMode.SelectedIndex==3;
        PlaylistPicker.IsVisible=existing;
        PlaylistName.IsVisible=PlaylistMode.SelectedIndex is 1 or 2;PlaylistName.Watermark=PlaylistField.Example(PlaylistMode.SelectedIndex);
        PlaylistLabel.Text=PlaylistField.Label(PlaylistMode.SelectedIndex);PlaylistLabel.IsVisible=PlaylistMode.SelectedIndex>0;
        updatingPlaylists=true;
        try
        {
            ExistingPlaylists.ItemsSource=catalog;
            ExistingPlaylists.SelectedValue=existing?selectedPlaylistId:null;
            PlaylistNotice.Text=existing?(ExistingPlaylists.SelectedItem!=null?"Playlist selecionada.":selectedPlaylistId!=null?"A playlist salva não está na lista atual. Atualize e selecione outra.":"Selecione uma playlist do canal; atualize a lista se necessário."):"";
        }
        finally{updatingPlaylists=false;}
    }
    internal string DownloadCatalogChannel=>service==null?"":channelId;
    internal async Task<CourseManifest> InspectOwnedPlaylist(PlaylistChoice choice,CancellationToken token)
    {
        if(IsBusy||service==null)throw new InvalidOperationException("Conecte a conta proprietária da playlist.");
        var active=service;var channel=channelId;
        var check=active.Playlists.List("id,snippet,status");check.Id=choice.Id;
        var verified=(await check.ExecuteAsync(token)).Items?.FirstOrDefault(p=>p.Id==choice.Id&&p.Snippet?.ChannelId==channel);
        if(verified==null)throw new InvalidOperationException("Playlist não pertence ao canal conectado. Atualize a lista.");
        var lessons=new List<Lesson>();string? next=null;
        do
        {
            var req=active.PlaylistItems.List("snippet,contentDetails");req.PlaylistId=choice.Id;req.MaxResults=50;req.PageToken=next;
            var page=await req.ExecuteAsync(token);
            foreach(var item in page.Items??[])
            {
                var id=item.ContentDetails?.VideoId??item.Snippet?.ResourceId?.VideoId;
                if(string.IsNullOrWhiteSpace(id)||item.Snippet?.Title=="Deleted video")continue;
                string link;
                try{link=MediaSources.YouTubeUrl("https://www.youtube.com/watch?v="+id,false);}catch(FormatException){continue;}
                lessons.Add(new Lesson(lessons.Count+1,item.Snippet?.Title??id,link));
                if(lessons.Count>MediaSources.MaxPlaylistVideos)break;
            }
            next=page.NextPageToken;
        }while(!string.IsNullOrEmpty(next)&&lessons.Count<=MediaSources.MaxPlaylistVideos);
        if(active!=service||channel!=channelId)throw new InvalidOperationException("O canal conectado mudou. Atualize a lista.");
        if(lessons.Count==0)throw new FormatException("Nenhum vídeo encontrado na playlist.");
        return new CourseManifest(verified.Snippet?.Title??choice.Title,null,lessons.Take(MediaSources.MaxPlaylistVideos).ToList()){ConsultaLimitada=lessons.Count>MediaSources.MaxPlaylistVideos};
    }
    internal async Task<IReadOnlyList<PlaylistChoice>> DownloadPlaylistCatalog(CancellationToken token)
    {
        if(IsBusy||service==null)throw new InvalidOperationException("Conecte uma conta no YouTube Studio e aguarde operações em andamento.");
        var currentService=service;
        var currentChannel=channelId;
        var found=new List<PlaylistChoice>();string? next=null;
        do
        {
            var request=currentService.Playlists.List("id,snippet,status");request.Mine=true;request.MaxResults=50;request.PageToken=next;
            var response=await request.ExecuteAsync(token);
            foreach(var p in response.Items??[])
                if(p.Snippet?.ChannelId==currentChannel&&!string.IsNullOrWhiteSpace(p.Id))
                    found.Add(new(p.Id,p.Snippet.Title??p.Id,p.Status?.PrivacyStatus??"indefinida"));
            next=response.NextPageToken;
        }while(!string.IsNullOrEmpty(next));
        if(service!=currentService||channelId!=currentChannel)throw new InvalidOperationException("O canal conectado mudou. Atualize a lista.");
        return found.DistinctBy(p=>p.Id).OrderBy(p=>p.Title).ToList();
    }
    private async Task RefreshCatalog(CancellationToken token)
    {
        var found=new List<PlaylistChoice>();string? next=null;
        do
        {
            var request=service!.Playlists.List("id,snippet,status");request.Mine=true;request.MaxResults=50;request.PageToken=next;
            var response=await request.ExecuteAsync(token);
            foreach(var p in response.Items??[])
                if(p.Snippet?.ChannelId==channelId&&!string.IsNullOrWhiteSpace(p.Id))
                    found.Add(new(p.Id,p.Snippet.Title??p.Id,p.Status?.PrivacyStatus??"indefinida"));
            next=response.NextPageToken;
        }while(!string.IsNullOrEmpty(next));
        catalog=found.DistinctBy(p=>p.Id).OrderBy(p=>p.Title).ThenBy(p=>p.Id).ToList();
        UpdatePlaylistPicker();
    }
    private async void RefreshPlaylistsClick(object sender,RoutedEventArgs e)=>await ReloadPlaylists();
    private async Task ReloadPlaylists()
    {
        if(IsBusy)return;
        // Conectar o canal escolhido já carrega as playlists dele.
        if(PendingChannel!=null){await SwitchToSelected();return;}
        if(service==null){Status.Text="Conecte a conta antes de atualizar as playlists.";return;}
        operation=new CancellationTokenSource(TimeSpan.FromSeconds(45));Busy(true);
        try{await RefreshCatalog(operation.Token);Status.Text=$"{catalog.Count} playlists disponíveis no canal.";}
        catch(Exception ex){Status.Text="Não foi possível atualizar as playlists: "+Describe(ex);}
        finally{operation.Dispose();operation=null;Busy(false);}
    }
    private async Task ValidatePlaylist(string id,CancellationToken token)
    {
        if(!await PlaylistExists(id,token)&&!newPlaylists.MayBeHidden(id))throw new InvalidOperationException(ForeignPlaylist);
    }
    private const string ForeignPlaylist="Playlist não pertence ao canal conectado ou não existe. Atualize a lista e selecione outra.";
    private async Task<bool> PlaylistExists(string id,CancellationToken token)
    {
        var check=service!.Playlists.List("id,snippet,status");check.Id=id;
        var result=await check.ExecuteAsync(token);
        var actual=result.Items?.SingleOrDefault(p=>p.Id==id);
        if(actual==null)return false;
        if(actual.Snippet?.ChannelId!=channelId)throw new InvalidOperationException(ForeignPlaylist);
        newPlaylists.Seen(id);
        return true;
    }
    private const string UnansweredPlaylist="Playlist sem confirmação do YouTube na última tentativa. Aguarde 10 minutos e envie de novo; se ela já aparecer no canal, o Studio oferece reutilizar.";
    private Task<Playlist> CreatePlaylist(UploadRow row,CancellationToken token)=>
        service!.Playlists.Insert(new Playlist{Snippet=new PlaylistSnippet{Title=row.PlaylistTitle},Status=new PlaylistStatus{PrivacyStatus=row.PlaylistPrivacy}},"id,snippet,status").ExecuteAsync(token);
    private async Task<string> ResolvePlaylist(UploadRow row,CancellationToken token,bool allowCreate)
    {
        if(!string.IsNullOrWhiteSpace(row.PlaylistId)){await ValidatePlaylist(row.PlaylistId,token);return row.PlaylistId;}
        if(string.IsNullOrWhiteSpace(row.PlaylistKey)||string.IsNullOrWhiteSpace(row.PlaylistTitle))
            throw new InvalidOperationException("Playlist não selecionada. Atualize a lista e escolha o destino.");
        var key=row.PlaylistKey;
        if(playlists.TryGetValue(key,out var known)&&!string.IsNullOrEmpty(known))
        {
            if(!allowCreate){await ValidatePlaylist(known,token);return known;}
            if(await PlaylistExists(known,token)||newPlaylists.MayBeHidden(known))return known;
            // A playlist criada em outro envio foi excluída no YouTube: o pedido é por uma nova, então o registro antigo não vale mais.
            playlists.Remove(key);Persist();
        }
        await RefreshCatalog(token);
        var matches=catalog.Where(p=>p.Title==row.PlaylistTitle&&p.Privacy==row.PlaylistPrivacy).ToList();
        if(matches.Count>1)throw new InvalidOperationException("Há playlists com o mesmo nome. Selecione a playlist existente pelo identificador exibido.");
        if(matches.Count==1)
        {
            var existing=matches[0];
            if(!await Confirm($"Reutilizar a playlist existente '{existing.Title}'?","Reutilizar playlist"))
                throw new InvalidOperationException("Reutilização não confirmada.");
            await ValidatePlaylist(existing.Id,token);
            playlists[key]=existing.Id;Persist();return existing.Id;
        }
        if(!allowCreate)throw new InvalidOperationException("Playlist não confirmada. Atualize a lista e selecione uma existente. Não será criada outra automaticamente.");
        // Sem resposta na última tentativa, a playlist pode existir e ainda não aparecer na lista: criar já poderia duplicar.
        if(newPlaylists.MayBeHidden(key))throw new InvalidOperationException(UnansweredPlaylist);
        playlists[key]="";newPlaylists.Add(key);Persist();
        Playlist created;
        try{created=await CreatePlaylist(row,token);}
        catch(Exception ex) when(NewPlaylists.IsRefusal(ex is Google.GoogleApiException api?(int)api.HttpStatusCode:null))
        {
            // O YouTube recusou, então nada foi criado: a próxima tentativa pode criar.
            playlists.Remove(key);newPlaylists.Seen(key);Persist();throw;
        }
        newPlaylists.Seen(key);
        if(string.IsNullOrWhiteSpace(created.Id))throw new IOException("Criação de playlist não confirmada.");
        if(created.Snippet?.ChannelId is { } owner&&owner!=channelId)throw new InvalidOperationException(ForeignPlaylist);
        // A resposta já confirma a criação; consultar agora pode não encontrar a playlist, que demora a aparecer.
        newPlaylists.Add(created.Id);
        playlists[key]=created.Id;Persist();
        return created.Id;
    }
    private async Task<bool> PlaylistContains(string id,string videoId,CancellationToken token)
    {
        var list=service!.PlaylistItems.List("id,snippet");list.PlaylistId=id;list.VideoId=videoId;
        var existing=await list.ExecuteAsync(token);
        if(existing.Items==null)throw new IOException("Não foi possível confirmar os itens da playlist.");
        return existing.Items.Any(i=>i.Snippet?.PlaylistId==id&&i.Snippet?.ResourceId?.VideoId==videoId);
    }
    private async Task EnsurePlaylistItem(UploadRow row,CancellationToken token,bool allowCreate)
    {
        var id=await ResolvePlaylist(row,token,allowCreate);
        row.PlaylistId=id;Persist();
        await newPlaylists.RunAsync(id,async()=>
        {
            if(await PlaylistContains(id,row.VideoId!,token))return true;
            var inserted=await service!.PlaylistItems.Insert(new PlaylistItem{Snippet=new PlaylistItemSnippet{PlaylistId=id,ResourceId=new ResourceId{Kind="youtube#video",VideoId=row.VideoId}}},"id,snippet").ExecuteAsync(token);
            if(string.IsNullOrWhiteSpace(inserted.Id))throw new IOException("Associação não confirmada.");
            return true;
        },ex=>Reason(ex) is "playlistNotFound" or "HTTP_404",token);
        row.PlaylistPending=false;row.PlaylistIssue="";row.SetState(row.State,"Vídeo associado à playlist.");Persist();
    }
    private async Task RefreshPendingMembership(CancellationToken token)
    {
        foreach(var row in rows.Where(r=>r.VideoId!=null&&r.ChannelId==channelId&&r.PlaylistPending&&!string.IsNullOrWhiteSpace(r.PlaylistId)).ToList())
        {
            try
            {
                await ValidatePlaylist(row.PlaylistId!,token);
                if(await PlaylistContains(row.PlaylistId!,row.VideoId!,token))
                {
                    row.PlaylistPending=false;row.PlaylistIssue="";row.SetState(row.State,"Associação confirmada pelo YouTube.");Persist();
                }
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex)
            {
                row.PlaylistIssue=Describe(ex);row.SetState(row.State,"Playlist pendente: "+row.PlaylistIssue);Persist();
                if(UploadPreflight.IsLimit(Reason(ex))||IsAuthenticationError(ex))throw;
            }
        }
    }
    private async void RepairPlaylistClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy||service==null)return;
        var pending=rows.Where(r=>r.Selected&&r.VideoId!=null&&r.PlaylistPending&&r.State is UploadState.Received or UploadState.Processed).OrderBy(r=>r.Ordem).ToList();
        if(pending.Count==0){Status.Text="Marque os vídeos recebidos com playlist pendente na coluna Enviar.";return;}
        var target=PlaylistMode.SelectedIndex==3?ExistingPlaylists.SelectedItem as PlaylistChoice:null;
        if(PlaylistMode.SelectedIndex==3&&target==null){Status.Text="Selecione a playlist de destino.";return;}
        if(!await Confirm($"Conferir e regularizar {pending.Count} associação(ões) {(target==null?"nos destinos registrados":"em "+target.Title)}? Nenhum arquivo será reenviado.","Playlist"))return;
        operation=new();Busy(true);int done=0,failed=0;
        try
        {
            if(target!=null)await ValidatePlaylist(target.Id,operation.Token);
            foreach(var row in pending)
            {
                operation.Token.ThrowIfCancellationRequested();
                try
                {
                    if(target!=null)
                    {
                        // Replace only this explicitly selected association. Never remove remote items.
                        row.PlaylistId=target.Id;row.PlaylistTitle=target.Title;row.PlaylistPrivacy=target.Privacy;row.PlaylistKey=null;Persist();
                    }
                    await EnsurePlaylistItem(row,operation.Token,false);done++;
                }
                catch(OperationCanceledException){throw;}
                catch(Exception ex)
                {
                    failed++;row.PlaylistIssue=Describe(ex);row.SetState(row.State,"Playlist pendente: "+row.PlaylistIssue);Persist();
                    if(UploadPreflight.IsLimit(Reason(ex))||IsAuthenticationError(ex))break;
                }
            }
            Status.Text=$"Associações regularizadas: {done}; falhas: {failed}; restantes: {pending.Count-done-failed}. Nenhum MP4 reenviado.";
            if(done>0&&AutoOrder.IsChecked==true){try{foreach(var id in pending.Where(r=>!r.PlaylistPending&&r.PlaylistId!=null).Select(r=>r.PlaylistId!).Distinct())await OrderRemote(id,false,operation.Token);}catch(OperationCanceledException){throw;}catch(Exception ex){Status.Text+=" | Ordenação pendente: "+Describe(ex);}}
        }
        catch(OperationCanceledException){Status.Text=$"Regularização cancelada. {done} concluídas.";}
        catch(Exception ex){Status.Text="Regularização interrompida: "+Describe(ex);}
        finally{SaveQuietly();operation.Dispose();operation=null;Busy(false);RefreshCounters();}
    }
    private async void LinkExistingClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy||service==null||Queue.SelectedItem is not UploadRow row||row.VideoId!=null)
        {Status.Text="Selecione uma linha sem ID confirmado.";return;}
        var id=(ExistingVideoId.Text??"").Trim();
        if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"^[A-Za-z0-9_-]{11}$")||rows.Any(r=>r.VideoId==id))
        {Status.Text="Informe um ID de vídeo válido e ainda não associado.";return;}
        operation=new();Busy(true);
        try
        {
            var req=service.Videos.List("snippet,status,processingDetails");req.Id=id;
            var response=await req.ExecuteAsync(operation.Token);
            var video=response.Items?.SingleOrDefault();
            if(video?.Snippet?.ChannelId!=channelId)throw new InvalidOperationException("O vídeo não pertence ao canal conectado.");
            if(!await Confirm($"Associar o MP4 '{row.Title}' ao vídeo remoto '{video.Snippet.Title}'? Confirme que são o mesmo conteúdo.","Vincular vídeo existente"))return;
            row.VideoId=id;row.ChannelId=channelId;
            row.SetState(UploadOutcome.FromRemote(video.Status?.UploadStatus,video.ProcessingDetails?.ProcessingStatus),"Vinculado por confirmação manual.");
            Persist();ExistingVideoId.Text="";Status.Text="Vídeo vinculado. Não será reenviado pela fila.";
        }
        catch(Exception ex){Status.Text="Vínculo não confirmado: "+Describe(ex);}
        finally{operation.Dispose();operation=null;Busy(false);RefreshCounters();}
    }
    private async Task<List<OrderedPlaylistItem>> ReadPlaylistOrder(string id,CancellationToken token)
    {
        await ValidatePlaylist(id,token);
        var items=new List<OrderedPlaylistItem>();string? next=null;
        do
        {
            var req=service!.PlaylistItems.List("id,snippet");req.PlaylistId=id;req.MaxResults=50;req.PageToken=next;
            var result=await req.ExecuteAsync(token);
            foreach(var item in result.Items??[])
            {
                if(string.IsNullOrEmpty(item.Id)||item.Snippet?.Position==null||item.Snippet.PlaylistId!=id)
                    throw new InvalidOperationException("Playlist contém posições não confirmadas.");
                items.Add(new(item.Id,item.Snippet.ResourceId?.VideoId??"",item.Snippet.Title??"",checked((int)item.Snippet.Position.Value)));
            }
            next=result.NextPageToken;
        }while(!string.IsNullOrEmpty(next));
        return items;
    }
    private async Task<int> OrderRemote(string id,bool manual,CancellationToken token)
    {
        var items=await ReadPlaylistOrder(id,token);
        var ranks=rows.Where(r=>r.VideoId!=null&&r.ChannelId==channelId&&r.PlaylistId==id&&!r.PlaylistPending)
            .GroupBy(r=>r.VideoId!).ToDictionary(g=>g.Key,g=>g.Min(r=>r.Ordem));
        var moves=PlaylistOrdering.Plan(items,item=>manual?PlaylistOrdering.Number(item.Title):ranks.TryGetValue(item.VideoId,out var n)?n:null);
        if(moves.Count==0)return 0;
        if(manual&&!await Confirm($"Organizar os títulos numerados desta playlist? {moves.Count} ajuste(s) de posição. Vídeos sem número conservarão seus lugares. Nenhum MP4 será reenviado.","Ordenar playlist"))return 0;
        foreach(var move in moves)
        {
            token.ThrowIfCancellationRequested();
            var item=items.Single(i=>i.Id==move.Id);
            if(string.IsNullOrEmpty(item.VideoId))throw new InvalidOperationException("Playlist contém vídeo sem ID confirmado.");
            await service!.PlaylistItems.Update(new PlaylistItem{Id=item.Id,Snippet=new PlaylistItemSnippet{PlaylistId=id,ResourceId=new ResourceId{Kind="youtube#video",VideoId=item.VideoId},Position=move.Position}},"snippet").ExecuteAsync(token);
        }
        var verified=await ReadPlaylistOrder(id,token);
        if(PlaylistOrdering.Plan(verified,item=>manual?PlaylistOrdering.Number(item.Title):ranks.TryGetValue(item.VideoId,out var n)?n:null).Count!=0)
            throw new InvalidOperationException("Playlist não confirmou a ordem final. Confira a classificação manual no YouTube.");
        return moves.Count;
    }
    private async void OrderPlaylistClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy||service==null)return;
        if(PlaylistMode.SelectedIndex!=3||ExistingPlaylists.SelectedItem is not PlaylistChoice target)
        {Status.Text="Selecione a opção de playlist existente e escolha o destino.";return;}
        operation=new CancellationTokenSource(TimeSpan.FromMinutes(3));Busy(true);
        try{var moves=await OrderRemote(target.Id,true,operation.Token);Status.Text=moves==0?"Nenhuma alteração realizada (já ordenada, sem títulos numerados ou cancelada).":$"Ordem confirmada: {moves} ajuste(s). Nenhum vídeo reenviado.";}
        catch(OperationCanceledException){Status.Text="Ordenação cancelada. Atualize a playlist para conferir alterações parciais.";}
        catch(Exception ex){Status.Text="Ordenação não concluída: "+Describe(ex)+" Confira o YouTube; alterações parciais podem ter sido aplicadas.";}
        finally{operation.Dispose();operation=null;Busy(false);}
    }
    private async void ClearQueueClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy){Status.Text="Há uma operação em andamento. Cancele ou aguarde antes de limpar a tabela.";return;}
        if(rows.Count==0){Status.Text="A fila já está vazia.";return;}
        int total=rows.Count,sent=rows.Count(r=>r.VideoId!=null);
        if(!await Confirm(TableCleanup.QueuePrompt(total,sent),"Limpar tabela",null,"Limpar tabela"))return;
        if(IsBusy)return;
        ClearQueue();
        Status.Text=TableCleanup.QueueDone(total);
    }
    internal void ClearQueue()
    {
        // Limpar é um pedido explícito: libera também os envios não confirmados guardados na troca de pasta.
        cleared.RemoveAll(c=>c.VideoId==null);
        Remember(rows.Where(r=>r.VideoId!=null));
        rows.Clear();SaveQuietly();RefreshCounters();
    }
    private void Remember(IEnumerable<UploadRow> kept)
    {
        foreach(var row in kept)
        {
            var snap=row.Snapshot();
            cleared.RemoveAll(c=>c.Path==snap.Path&&c.Length==snap.Length&&c.LastWriteUtc==snap.LastWriteUtc);
            cleared.Add(snap);
        }
    }
    private sealed class PlaylistEntry(OrderedPlaylistItem item) : INotifyPropertyChanged
    {
        public OrderedPlaylistItem Item { get; } = item;
        private bool marked;
        public bool Marked { get => marked; set { marked=value; PropertyChanged?.Invoke(this,new(nameof(Marked))); } }
        public string Label => $"{Item.Position+1:D3} · {Item.Title} ({Item.VideoId})";
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    private string Explain(Exception ex)=>PlaylistCleanup.Explain(Reason(ex),Describe(ex));
    private void DetachRows(string playlistId,IReadOnlySet<string>? removedVideos,string detail)
    {
        foreach(var row in rows.Where(r=>PlaylistCleanup.Detaches(r.PlaylistId,r.VideoId,playlistId,removedVideos)).ToList())
        {
            row.PlaylistId=null;row.PlaylistPending=false;row.PlaylistIssue="";row.PlaylistKey=null;row.PlaylistTitle=null;row.PlaylistPrivacy=null;
            row.SetState(row.State,detail);
        }
        if(removedVideos==null)
        {
            foreach(var key in playlists.Where(p=>p.Value==playlistId).Select(p=>p.Key).ToList())playlists.Remove(key);
            if(selectedPlaylistId==playlistId)selectedPlaylistId=null;
            catalog=catalog.Where(p=>p.Id!=playlistId).ToList();UpdatePlaylistPicker();
        }
        SaveQuietly();RefreshCounters();
    }
    private void ReconcileDeletedPlaylist(string id,PlaylistSearchBox picker,Action clearItems)
    {
        clearItems();
        DetachRows(id,null,"Playlist excluída pelo Studio.");
        picker.ItemsSource=catalog;picker.SelectedItem=null;
    }
    private async void ManagePlaylistsClick(object sender,RoutedEventArgs e)
    {
        if(IsBusy||service==null){Status.Text="Conecte a conta antes de gerenciar playlists.";return;}
        if(OtherChannelSelected())return;
        if(TopLevel.GetTopLevel(this) is not Window owner)return;
        operation=new();Busy(true);
        var entries=new ObservableCollection<PlaylistEntry>();
        var picker=new PlaylistSearchBox{MinWidth=160,HorizontalAlignment=HorizontalAlignment.Stretch};
        var info=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap,Text="Escolha uma playlist do canal."};
        var items=new ListBox{ItemsSource=entries,ItemTemplate=new FuncDataTemplate<PlaylistEntry>((_,_)=>{
            var check=new CheckBox();check.Bind(ToggleButton.IsCheckedProperty,new Binding(nameof(PlaylistEntry.Marked)){Mode=BindingMode.TwoWay});
            check.Bind(ContentControl.ContentProperty,new Binding(nameof(PlaylistEntry.Label)));return check;})};
        var refresh=new Button{Content="Atualizar playlists",Margin=new Thickness(0),VerticalAlignment=VerticalAlignment.Stretch};refresh.Classes.Add("blue");
        var all=new Button{Content="Marcar todos"};all.Classes.Add("blue");
        var remove=new Button{Content="Remover da playlist"};remove.Classes.Add("red");ToolTip.SetTip(remove,"Tira os vídeos marcados desta playlist. Os vídeos continuam no canal.");
        var delete=new Button{Content="Excluir playlist"};delete.Classes.Add("red");ToolTip.SetTip(delete,"Apaga a playlist inteira no YouTube. Os vídeos continuam no canal.");
        var close=new Button{Content="Fechar"};
        var dialog=new Window{Title="Gerenciar playlists do canal",Width=720,Height=560,MinWidth=580,MinHeight=420,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new Grid{Margin=new Thickness(18),RowSpacing=10,RowDefinitions=new RowDefinitions("Auto,Auto,*,Auto,Auto"),Children={
                new TextBlock{Text="Remova vídeos de uma playlist ou exclua a playlist. Nenhum vídeo é apagado do canal e nenhum MP4 local é alterado.",TextWrapping=Avalonia.Media.TextWrapping.Wrap},
                new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=10,Children={picker,refresh}},
                items,info,
                new WrapPanel{Children={all,remove,delete,close}}}}};
        Grid.SetColumn(refresh,1);
        var rows=((Grid)dialog.Content!).Children;for(var i=0;i<rows.Count;i++)Grid.SetRow(rows[i],i);
        WindowResize.Enable(dialog);
        foreach(var b in new[]{all,remove,delete,close})b.Margin=new Thickness(0,0,10,0);
        bool working=false;
        PlaylistChoice? Current()=>picker.SelectedItem as PlaylistChoice;
        void Lock(bool value){working=value;picker.IsEnabled=refresh.IsEnabled=close.IsEnabled=!value;all.IsEnabled=!value&&entries.Count>0;remove.IsEnabled=!value&&Current()!=null&&entries.Count>0;delete.IsEnabled=!value&&Current()!=null;}
        async Task Run(Func<CancellationToken,Task> work)
        {
            if(working||operation==null)return;
            Lock(true);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(operation.Token);timeout.CancelAfter(TimeSpan.FromMinutes(5));
            try{await work(timeout.Token);}
            catch(OperationCanceledException){info.Text="Operação sem resposta do YouTube. Atualize e confira.";}
            catch(Exception ex)
            {
                info.Text=Explain(ex);
                if(IsAuthenticationError(ex)){InvalidateConnection();Status.Text="Autorização indisponível. Conecte novamente ou use Renovar permissões. Fila preservada.";working=false;dialog.Close();return;}
            }
            finally{if(working)Lock(false);}
        }
        async Task LoadItems(CancellationToken token)
        {
            entries.Clear();
            if(Current() is not PlaylistChoice target){info.Text="Escolha uma playlist do canal.";return;}
            info.Text="Carregando vídeos da playlist...";
            foreach(var item in (await ReadPlaylistOrder(target.Id,token)).OrderBy(i=>i.Position))entries.Add(new(item));
            info.Text=entries.Count==0?"Esta playlist está vazia.":$"{entries.Count} vídeo(s) na playlist. Marque os que devem sair dela.";
        }
        async Task ReloadCatalog(CancellationToken token)
        {
            var keep=Current()?.Id??selectedPlaylistId;
            await RefreshCatalog(token);
            picker.ItemsSource=catalog;picker.SelectedItem=catalog.FirstOrDefault(p=>p.Id==keep);
            if(picker.SelectedItem==null){entries.Clear();info.Text=catalog.Count==0?"O canal não tem playlists.":$"{catalog.Count} playlist(s) no canal. Escolha uma.";}
            else await LoadItems(token);
        }
        picker.SelectionChanged+=async(_,_)=>{if(!working)await Run(LoadItems);else entries.Clear();};
        refresh.Click+=async(_,_)=>await Run(ReloadCatalog);
        all.Click+=(_,_)=>{var mark=entries.Any(x=>!x.Marked);foreach(var x in entries)x.Marked=mark;};
        close.Click+=(_,_)=>dialog.Close();
        dialog.Closing+=(_,args)=>{if(working){args.Cancel=true;info.Text="Aguarde a operação terminar.";}};
        remove.Click+=async(_,_)=>await Run(async token=>
        {
            if(Current() is not PlaylistChoice target)return;
            var marked=entries.Where(x=>x.Marked).Select(x=>x.Item).ToList();
            if(marked.Count==0){info.Text="Marque ao menos um vídeo.";return;}
            if(!await Confirm(PlaylistCleanup.RemovePrompt(marked.Count,target.Title),"Remover da playlist",dialog,"Remover"))return;
            int failed=0;
            foreach(var item in marked)
            {
                token.ThrowIfCancellationRequested();
                info.Text=$"Removendo {item.Title}...";
                try{await service!.PlaylistItems.Delete(item.Id).ExecuteAsync(token);}
                catch(Google.GoogleApiException ex) when(Reason(ex)=="playlistItemNotFound"){}
                catch(Google.GoogleApiException ex) when(!IsAuthenticationError(ex)&&Reason(ex) is not ("insufficientPermissions" or "quotaExceeded" or "dailyLimitExceeded")){failed++;}
            }
            var remaining=await ReadPlaylistOrder(target.Id,token);
            var left=remaining.Select(i=>i.Id).ToHashSet();var stillThere=remaining.Select(i=>i.VideoId).ToHashSet();
            var gone=marked.Where(i=>!left.Contains(i.Id)).ToList();
            DetachRows(target.Id,gone.Select(i=>i.VideoId).Where(v=>!stillThere.Contains(v)).ToHashSet(),"Removido da playlist pelo Studio.");
            entries.Clear();foreach(var item in remaining.OrderBy(i=>i.Position))entries.Add(new(item));
            info.Text=PlaylistCleanup.RemoveDone(gone.Count,marked.Count-gone.Count,target.Title);Status.Text=info.Text;
        });
        delete.Click+=async(_,_)=>await Run(async token=>
        {
            if(Current() is not PlaylistChoice target)return;
            await ValidatePlaylist(target.Id,token);
            if(!await Confirm(PlaylistCleanup.DeletePrompt(target.Title,entries.Count),"Excluir playlist",dialog,"Excluir playlist"))return;
            await PlaylistCleanup.DeleteAndReconcileAsync(async ct=>
            {
                try{await service!.Playlists.Delete(target.Id).ExecuteAsync(ct);}
                catch(Google.GoogleApiException ex) when(Reason(ex)=="playlistNotFound"){}
            },()=>
            {
                ReconcileDeletedPlaylist(target.Id,picker,entries.Clear);
                info.Text=$"Playlist '{target.Title}' excluída do canal, confirmado pelo YouTube.";Status.Text=info.Text;
            },token);
        });
        try
        {
            dialog.Opened+=async(_,_)=>{picker.ItemsSource=catalog;await Run(ReloadCatalog);};
            Lock(false);
            await dialog.ShowDialog(owner);
        }
        finally{operation?.Dispose();operation=null;Busy(false);RefreshCounters();}
    }
    private async void UploadClick(object sender, RoutedEventArgs e)
    {
        if(IsBusy)return;

        if(OtherChannelSelected())return;
        if(UploadSources.Blocked(service!=null,rows.Count,Authorized.IsChecked==true,Audience.SelectedIndex>0) is { } blocked){await Refuse(blocked);return;}
        if(service==null)return;
        if(blockedUntil is DateTimeOffset until&&until>DateTimeOffset.UtcNow)
        {await Refuse("Aguardando o intervalo sugerido após limite diário. Nenhum upload iniciado.");return;}
        var selected=rows.Where(r=>r.Selected&&r.VideoId==null&&r.State is UploadState.Waiting or UploadState.Failed or UploadState.WaitingLimit).OrderBy(r=>r.Ordem).ToList();
        if(selected.Count==0){await Refuse("Nenhum vídeo elegível: marque na coluna Enviar os que ainda não foram enviados. Confira os envios não confirmados no YouTube antes de repetir.");return;}
        var privacy=((ComboBoxItem)Privacy.SelectedItem).Tag.ToString()!;
        var mode=PlaylistMode.SelectedIndex;var name=mode==3?(ExistingPlaylists.SelectedItem as PlaylistChoice)?.Id??"":(PlaylistName.Text??"").Trim();var kids=Audience.SelectedIndex==1;
        if(mode==3&&string.IsNullOrWhiteSpace(name)){await Refuse("Selecione uma playlist existente e atualize a lista se necessário.");return;}
        if(!await Confirm($"Enviar {selected.Count} vídeos autorizados para {connectedAs}? Visibilidade: {privacy}. Confira se já existem no canal.","Confirmar publicação"))return;
        operation=new();Busy(true);IsUploading=true;
        var token=operation.Token;
        string? stopped=null;
        try
        {
            var resolved=new Dictionary<string,string>(StringComparer.Ordinal);
            await RefreshLongUploads(token);
            // Resolve every destination before transferring any file. No upload on invalid playlist.
            if(mode>0)
            {
                foreach(var row in selected)
                {
                    var course=string.IsNullOrWhiteSpace(name)?Course?.Invoke()??"Curso":name;
                    row.PlaylistTitle=mode==2?$"{course} - {(string.IsNullOrWhiteSpace(row.Module)?"Sem módulo":row.Module)}":course;
                    row.PlaylistPrivacy=privacy;
                    row.PlaylistKey=mode!=3?channelId+"|"+privacy+"|"+mode+"|"+row.PlaylistTitle:null;
                    row.PlaylistId=mode==3?name:null;
                    var groupKey=mode==3?name:row.PlaylistKey!;
                    if(!resolved.TryGetValue(groupKey,out var id)){id=await ResolvePlaylist(row,token,true);resolved[groupKey]=id;}
                    row.PlaylistId=id;
                }
                Persist();
            }
            blockedUntil=null;Persist();
            var credential=service.HttpClientInitializer;
            var monitor=new UploadMonitor();
            // Tudo roda na thread da interface; só a rede e o disco trabalham em paralelo.
            async Task<bool> Transfer(UploadRow row)
            {
                token.ThrowIfCancellationRequested();
                FileInfo info;
                FileStream stream;
                TimeSpan duration;
                try
                {
                    info=new FileInfo(row.Path);
                    if(!info.Exists||info.Length==0||string.IsNullOrWhiteSpace(row.Title)||row.Title.Length>100)throw new IOException();
                    if(row.Length>0&&(row.Length!=info.Length||row.LastWriteUtc!=info.LastWriteTimeUtc.Ticks))
                    {row.SetState(UploadState.Unconfirmed,"Arquivo alterado desde a inclusão. Confira e adicione o novo arquivo com outro nome.");Persist();return false;}
                    duration=await UploadPreflight.ProbeAsync(ToolPaths.Resolve(Ffmpeg?.Invoke(),"ffmpeg"),row.Path,token);
                    row.SetDuration(duration);
                    var validation=UploadPreflight.Validate(info.Length,duration,LongVideos.IsChecked==true,longUploads);
                    if(validation!=null){row.SetState(UploadState.Failed,validation);Persist();return false;}
                    row.Length=info.Length;row.LastWriteUtc=info.LastWriteTimeUtc.Ticks;
                    stream=new FileStream(row.Path,FileMode.Open,FileAccess.Read,FileShare.Read,1<<20,FileOptions.Asynchronous|FileOptions.SequentialScan);
                    var after=new FileInfo(row.Path);if(stream.Length!=row.Length||after.LastWriteTimeUtc.Ticks!=row.LastWriteUtc){stream.Dispose();row.SetState(UploadState.Unconfirmed,"Arquivo alterado durante a verificação.");Persist();return false;}
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException)
                {row.SetState(UploadState.Failed,"Arquivo ausente, duração ilegível, inacessível ou título inválido (1 a 100 caracteres).");Persist();return false;}
                using(stream)
                {
                    // Outro envio pode ter encontrado um limite durante a verificação deste arquivo.
                    if(stopped!=null)return false;
                    var key=$"{channelId}|{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
                    if(uploaded.TryGetValue(key,out var previous)){row.VideoId=previous;row.ChannelId=channelId;row.SetState(UploadState.Received,"Já recebido nesta sessão.");Persist();return false;}
                    var claim=UploadClaims.Key(channelId,info.FullName,info.Length,info.LastWriteTimeUtc.Ticks);
                    if(!UploadClaims.TryStart(claim,out var other))
                    {
                        if(other==null)row.SetState(UploadState.Waiting,UploadClaims.Busy);
                        else{row.VideoId=other;row.ChannelId=channelId;row.SetState(UploadState.Received,"Já enviado por outra janela do Studio.");}
                        Persist();return false;
                    }
                    try
                    {
                    var elapsed=Stopwatch.StartNew();
                    row.SetProgress(0,info.Length,0);
                    row.SetState(UploadState.Sending,"Aguardando confirmação do servidor.");
                    row.PlaylistPending=mode>0;
                    if(mode==0){row.PlaylistId=null;row.PlaylistKey=null;row.PlaylistTitle=null;row.PlaylistPrivacy=null;}
                    Persist();
                    ShowSending();
                    var video=new Video{Snippet=new VideoSnippet{Title=row.Title,CategoryId="27"},Status=new VideoStatus{PrivacyStatus=privacy,SelfDeclaredMadeForKids=kids}};
                    var progress=new Progress<long>(bytes=>{if(row.State!=UploadState.Sending)return;monitor.Report(row,bytes);row.SetProgress(bytes,info.Length,monitor.Rate(row));});
                    var notice=new Progress<string>(text=>{if(row.State==UploadState.Sending)row.SetState(UploadState.Sending,text);});
                    YouTubeUploader.Outcome sent;
                    try {sent=await YouTubeUploader.SendAsync(credential,video,stream,((IProgress<long>)progress).Report,((IProgress<string>)notice).Report,token,route:()=>monitor.Route);}
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex)
                    {
                        var reason=Reason(ex);var safe=UploadOutcome.ContinueAfterUploadError(reason);
                        row.SetState(UploadOutcome.IsDefiniteFailure(reason)?UploadState.Failed:UploadState.Unconfirmed,Describe(ex));
                        ApplyLimit(reason,selected);Persist();
                        if(!safe)stopped=row.Detail;
                        return false;
                    }
                    if(sent.Progress.Status!=UploadStatus.Completed||string.IsNullOrEmpty(sent.VideoId))
                    {
                        var reason=Reason(sent.Progress.Exception);var safe=UploadOutcome.ContinueAfterUploadError(reason);
                        row.SetState(UploadOutcome.IsDefiniteFailure(reason)?UploadState.Failed:UploadState.Unconfirmed,Describe(sent.Progress.Exception));
                        ApplyLimit(reason,selected);Persist();
                        if(!safe)stopped=row.Detail;
                        return false;
                    }
                    row.VideoId=sent.VideoId;row.ChannelId=channelId;uploaded[key]=row.VideoId;
                    row.SetProgress(info.Length,info.Length,info.Length/Math.Max(0.001,elapsed.Elapsed.TotalSeconds));
                    row.SetState(UploadState.Received,"Arquivo recebido; processamento remoto pendente.");Persist();
                    }
                    finally{UploadClaims.Finish(claim,row.VideoId);}
                }
                ShowSending();
                return true;
            }
            // A associação segue a ordem da fila, mesmo que um vídeo menor termine antes.
            bool associate=true;
            async Task Associate(UploadRow row)
            {
                if(mode==0||!row.PlaylistPending)return;
                if(!associate)
                {row.PlaylistIssue="Associação não tentada. Use Regularizar playlists pendentes.";row.SetState(UploadState.Received,"Playlist pendente: "+row.PlaylistIssue);Persist();return;}
                try{await EnsurePlaylistItem(row,token,true);}
                catch(OperationCanceledException){throw;}
                catch(Exception ex)
                {
                    associate=false;
                    row.PlaylistIssue=Describe(ex);row.SetState(UploadState.Received,"Playlist pendente: "+row.PlaylistIssue);
                    ApplyLimit(Reason(ex),selected);Persist();stopped=row.Detail;
                }
            }
            void ShowSending()
            {
                var sending=selected.Where(r=>r.State==UploadState.Sending).ToList();
                if(sending.Count>0)Status.Text=(sending.Count==1?$"Enviando {sending[0].Ordem}: {sending[0].Title}":$"Enviando {sending.Count} vídeos ao mesmo tempo: {string.Join(", ",sending.Select(r=>r.Ordem))}")+monitor.Summary;
            }
            using(var watching=new CancellationTokenSource())
            {
                var watch=Task.CompletedTask;
                void Refresh()
                {
                    // Sem esta atualização, um envio parado continuaria mostrando a última velocidade.
                    foreach(var row in selected.Where(r=>r.State==UploadState.Sending&&r.Sent>0))row.SetProgress(row.Sent,row.Total,monitor.Rate(row));
                    ShowSending();
                }
                try{await UploadTransfer.RunAsync(selected,UploadTransfer.Parallel,Transfer,Associate,()=>stopped!=null,add=>watch=monitor.WatchAsync(add,Refresh,watching.Token));}
                finally{watching.Cancel();await watch;}
            }
            string? orderNotice=null;
            if(AutoOrder.IsChecked==true&&mode>0&&stopped==null&&!token.IsCancellationRequested)
            {
                try
                {
                    foreach(var id in resolved.Values.Distinct())
                        if(rows.Count(r=>r.VideoId!=null&&r.PlaylistId==id&&!r.PlaylistPending)>1)await OrderRemote(id,false,token);
                }
                catch(OperationCanceledException){throw;}
                catch(Exception ex){orderNotice=" | Ordenação pendente: "+Describe(ex);}
            }
            try{await RefreshRemote(token);}
            catch(OperationCanceledException){throw;}
            catch(Exception ex){if(IsAuthenticationError(ex))InvalidateConnection();stopped=(stopped==null?"":stopped+" | ")+"Consulta de processamento indisponível: "+Describe(ex);}
            Persist();
            Status.Text=(stopped==null?UploadOutcome.QueueDone(selected.Where(r=>r.State==UploadState.Failed).Select(r=>r.Detail).ToList()):"Fila interrompida: "+stopped+" Vídeos restantes não foram enviados.")+orderNotice;
        }
        catch(OperationCanceledException)
        {
            foreach(var row in selected.Where(r=>r.VideoId==null&&r.State==UploadState.Sending))row.SetState(UploadState.Cancelled,"Envio cancelado; confirme no canal antes de repetir.");
            SaveQuietly();Status.Text="Operação cancelada. Confira os envios não confirmados no YouTube.";
        }
        catch(Exception ex)
        {
            foreach(var row in selected.Where(r=>r.State==UploadState.Sending))row.SetState(UploadState.Unconfirmed,Describe(ex));
            SaveQuietly();if(IsAuthenticationError(ex))InvalidateConnection();Status.Text="Fila interrompida: "+Describe(ex);
        }
        finally{operation.Dispose();operation=null;Busy(false);RefreshCounters();}
    }
    internal void VerifyPersistence()
    {
        GoogleLogin.VerifyPolicy();
        YouTubeUploader.VerifyTransfer();
        var folder=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"studio-youtube-"+Guid.NewGuid());
        try
        {
            var local=new ProtectedStudioStore(folder);
            ProtectedOAuthStore.SaveClient(local,new DesktopOAuthConfig("synthetic-client","synthetic-secret"));
            if(ProtectedOAuthStore.ReadClient(local)?.ClientId!="synthetic-client")throw new InvalidOperationException("OAuth client persistence failed.");
            var secrets=new ClientSecrets{ClientId="synthetic-client",ClientSecret="synthetic-secret"};
            var issued=DateTime.UtcNow.AddMinutes(-2);
            var token=new TokenResponse{AccessToken="synthetic-access",RefreshToken="synthetic-refresh",ExpiresInSeconds=3600,IssuedUtc=issued};
            var writer=new ProtectedOAuthStore(local,secrets);
            writer.StoreAsync(ProtectedOAuthStore.User,token).GetAwaiter().GetResult();
            if(ProtectedOAuthStore.Load(local)!=null)throw new InvalidOperationException("Unverified credentials persisted.");
            writer.Activate("channel-a",token);
            var saved=ProtectedOAuthStore.Load(local)??throw new InvalidOperationException("OAuth not restored.");
            var restored=Newtonsoft.Json.JsonConvert.DeserializeObject<TokenResponse>(saved.TokenJson)!;
            if(restored.RefreshToken!=token.RefreshToken||restored.IssuedUtc!=issued||saved.ChannelId!="channel-a")throw new InvalidOperationException("OAuth round trip failed.");
            var raw=System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(System.IO.Path.Combine(folder,"oauth.bin")));
            if(raw.Contains("synthetic-refresh")||raw.Contains("synthetic-secret"))throw new InvalidOperationException("Credentials not encrypted.");
            token.AccessToken="synthetic-refreshed";writer.StoreAsync(ProtectedOAuthStore.User,token).GetAwaiter().GetResult();
            if(!ProtectedOAuthStore.Load(local)!.TokenJson.Contains("synthetic-refreshed"))throw new InvalidOperationException("Refreshed token not persisted.");
            var a=new UploadRow(1,"Synthetic","Module","C:\\synthetic.mp4"){VideoId="synthetic-id",ChannelId="channel-a",PlaylistId="playlist-a",PlaylistPending=true,Length=12,LastWriteUtc=42};
            a.SetState(UploadState.Received);
            var b=new UploadRow(2,"Pending","","C:\\pending.mp4");b.SetState(UploadState.Sending);
            var c=new UploadRow(3,"Limited","","C:\\limited.mp4");c.SetState(UploadState.WaitingLimit);
            var until=DateTimeOffset.UtcNow.AddHours(24);
            local.Save(ProtectedStudioStore.QueueName("channel-a"),new SavedQueue([a.Snapshot(),b.Snapshot(),c.Snapshot()],new(){["key"]="playlist-a"},until,0,1,"Test",2,true));
            var queue=local.Read<SavedQueue>(ProtectedStudioStore.QueueName("channel-a"))!;
            if(queue.BlockedUntil!=until||queue.Playlists["key"]!="playlist-a"||!queue.LongVideos||UploadRow.Restore(queue.Rows[0]).VideoId!="synthetic-id"||!UploadRow.Restore(queue.Rows[0]).PlaylistPending||UploadRow.Restore(queue.Rows[1]).State!=UploadState.Unconfirmed||UploadRow.Restore(queue.Rows[2]).State!=UploadState.WaitingLimit)throw new InvalidOperationException("Queue persistence regression.");
            if(local.Read<SavedQueue>(ProtectedStudioStore.QueueName("channel-b"))!=null)throw new InvalidOperationException("Channel isolation failed.");
            writer.Deactivate();
            // Legacy file migration and separate encrypted channel sessions.
            local.Save("oauth.bin",saved);
            ProtectedOAuthStore.ForgetClient(local);
            if(ProtectedOAuthStore.ReadClient(local)?.ClientId!="synthetic-client")throw new InvalidOperationException("Legacy OAuth client migration failed.");
            if(ProtectedOAuthStore.Load(local)?.ChannelId!="channel-a")throw new InvalidOperationException("Legacy session not recovered.");
            var second=new ProtectedOAuthStore(local,secrets);
            second.Activate("channel-b",new TokenResponse{AccessToken="second-access",RefreshToken="second-refresh"},"Second channel");
            if(ProtectedOAuthStore.Accounts(local).Count!=2||ProtectedOAuthStore.Load(local)?.ChannelId!="channel-b")throw new InvalidOperationException("Multi-account persistence failed.");
            second.Deactivate();ProtectedOAuthStore.Forget(local);
            if(ProtectedOAuthStore.Accounts(local).Count!=1||ProtectedOAuthStore.Load(local)!=null)throw new InvalidOperationException("Disconnect removed another account.");
            writer.Activate("channel-a",token,"First channel");
            if(ProtectedOAuthStore.Load(local)?.ChannelId!="channel-a")throw new InvalidOperationException("Account switch failed.");
            // Janelas extras: fila própria por canal, e desconectar um canal não derruba o que outra janela ativou.
            if(ProtectedStudioStore.QueueName("channel-a",2)==ProtectedStudioStore.QueueName("channel-a")||ProtectedStudioStore.QueueName("channel-a",1)!=ProtectedStudioStore.QueueName("channel-a"))throw new InvalidOperationException("Window queues are shared.");
            ProtectedOAuthStore.Forget(local,"channel-b");
            if(ProtectedOAuthStore.Load(local)?.ChannelId!="channel-a")throw new InvalidOperationException("Disconnecting another channel changed the active one.");
            writer.Deactivate();ProtectedOAuthStore.Forget(local);
            if(ProtectedOAuthStore.Load(local)!=null||local.Read<SavedQueue>(ProtectedStudioStore.QueueName("channel-a"))==null)throw new InvalidOperationException("Disconnect did not preserve queue.");
            if(ProtectedOAuthStore.ReadClient(local)?.ClientId!="synthetic-client")throw new InvalidOperationException("Client config lost on disconnect.");
            ProtectedOAuthStore.ForgetClient(local);
            if(ProtectedOAuthStore.ReadClient(local)!=null)throw new InvalidOperationException("Client config not removed.");
            var priorStore=new ProtectedOAuthStore(local,secrets);
            priorStore.Activate("channel-a",new TokenResponse{AccessToken="prior",RefreshToken="keep-this"});
            priorStore.Deactivate();
            var same=new TokenResponse{AccessToken="new"};
            var nextStore=new ProtectedOAuthStore(local,secrets);
            nextStore.Activate("channel-a",same);
            if(same.RefreshToken!="keep-this")throw new InvalidOperationException("Prior refresh token lost.");
            nextStore.Deactivate();
            var otherChannel=new TokenResponse{AccessToken="other"};
            new ProtectedOAuthStore(local,secrets).Activate("channel-b",otherChannel);
            if(!string.IsNullOrEmpty(otherChannel.RefreshToken))throw new InvalidOperationException("Cross-channel refresh token reuse.");
            var otherClient=new TokenResponse{AccessToken="other-client"};
            new ProtectedOAuthStore(local,new ClientSecrets{ClientId="different",ClientSecret="different"}).Activate("channel-a",otherClient);
            if(!string.IsNullOrEmpty(otherClient.RefreshToken))throw new InvalidOperationException("Cross-client refresh token reuse.");

        }
        finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
    }
    private void VerifyPrivacyFilter()
    {
        try
        {
            catalog=[new("PL-a","Eletrônica","private"),new("PL-b","Curso Python","unlisted"),new("PL-c","Boxe","public")];
            selectedPlaylistId="PL-a";PlaylistMode.SelectedIndex=3;UpdatePlaylistPicker();
            foreach(var (index,id) in new[]{(1,"PL-b"),(2,"PL-c"),(0,"PL-a")})
            {
                Privacy.SelectedIndex=index;ExistingPlaylists.Query="";
                if(ExistingPlaylists.VisibleItems.Count!=1||ExistingPlaylists.VisibleItems[0].Id!=id)throw new InvalidOperationException("Playlist list must follow the chosen visibility.");
            }
            Privacy.SelectedIndex=1;
            if(ExistingPlaylists.SelectedValue!="PL-a"||selectedPlaylistId!="PL-a")throw new InvalidOperationException("Visibility filter must not change the chosen playlist.");
            ExistingPlaylists.PrivacyFilter=0;ExistingPlaylists.Query="";
            if(ExistingPlaylists.VisibleItems.Count!=3)throw new InvalidOperationException("The filter must allow every playlist.");
            ExistingPlaylists.Query="não listada";
            if(ExistingPlaylists.VisibleItems.Count!=1||ExistingPlaylists.VisibleItems[0].Id!="PL-b")throw new InvalidOperationException("Typed visibility must filter playlists.");
            Console.WriteLine("PASS: playlist list follows the chosen visibility");
        }
        finally{catalog=[];selectedPlaylistId=null;Privacy.SelectedIndex=0;PlaylistMode.SelectedIndex=0;UpdatePlaylistPicker();}
    }
    internal void VerifyCleanupUi()
    {
        var file=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"studio-clear-"+Guid.NewGuid()+".mp4");
        File.WriteAllText(file,"synthetic");
        try
        {
            rows.Clear();cleared=[];
            var sent=new UploadRow(1,"Enviado","",file){VideoId="abcdefghijk",ChannelId="",PlaylistId="pl-1"};sent.SetState(UploadState.Processed);
            Add(sent);Add(new UploadRow(2,"Pendente","",file+".other"));
            ClearQueue();
            if(rows.Count!=0||cleared.Count!=1||!File.Exists(file))throw new InvalidOperationException("Clear queue regression.");
            Add(new UploadRow(7,"De volta","",file));
            if(rows.Count!=1||rows[0].VideoId!="abcdefghijk"||rows[0].State!=UploadState.Processed||rows[0].Ordem!=7||cleared.Count!=0)
                throw new InvalidOperationException("Cleared upload not recognized when re-added.");
            DetachRows("pl-1",new HashSet<string>{"abcdefghijk"},"Removido da playlist pelo Studio.");
            if(rows[0].PlaylistId!=null||rows[0].PlaylistStatus!="Sem playlist")throw new InvalidOperationException("Playlist removal did not detach row.");
            // Reconcile the exact same local view used by the management dialog, with no network.
            var previousCatalog=catalog;var previousSelection=selectedPlaylistId;
            try
            {
                catalog=[new("pl-delete","Excluir","private"),new("pl-keep","Manter","private")];
                selectedPlaylistId="pl-delete";
                rows[0].PlaylistId="pl-delete";
                var picker=new PlaylistSearchBox{ItemsSource=catalog,SelectedValue="pl-delete"};
                var displayed=new List<OrderedPlaylistItem>{new("item","abcdefghijk","Enviado",0)};
                ReconcileDeletedPlaylist("pl-delete",picker,displayed.Clear);
                if(displayed.Count!=0||picker.SelectedItem!=null||selectedPlaylistId!=null||
                   catalog.Count!=1||catalog[0].Id!="pl-keep"||rows[0].PlaylistId!=null||
                   rows[0].VideoId!="abcdefghijk"||rows[0].State!=UploadState.Processed||!File.Exists(file))
                    throw new InvalidOperationException("Confirmed playlist deletion did not immediately clear the dialog and preserve videos.");
                Console.WriteLine("PASS: deleted playlist immediately clears management list and preserves uploaded videos");
            }
            finally{catalog=previousCatalog;selectedPlaylistId=previousSelection;UpdatePlaylistPicker();}
            var legacy=JsonSerializer.Deserialize<SavedQueue>("""{"Rows":[],"Playlists":{},"BlockedUntil":null,"Privacy":0,"Mode":0,"Name":"","Audience":0,"LongVideos":false}""")!;
            if(legacy.Cleared!=null)throw new InvalidOperationException("Legacy queue compatibility regression.");
            rows.Clear();cleared=[];
            Console.WriteLine("PASS: YouTube queue clear keeps sent IDs and playlist removal detaches rows");
        }
        finally{File.Delete(file);}
    }
    // "Uma nova por curso": playlist que demora a aparecer no YouTube e playlist de um envio anterior já excluída.
    private void VerifyNewPlaylist(SyntheticYouTube youtube,Action<Task> wait)
    {
        var original=newPlaylists;
        try
        {
            newPlaylists=new(_=>TimeSpan.Zero);
            var row=new UploadRow(1,"Aula","","synthetic.mp4"){VideoId="video-1",ChannelId=channelId,PlaylistPending=true,PlaylistTitle="Curso novo",PlaylistPrivacy="unlisted",PlaylistKey=channelId+"|unlisted|1|Curso novo"};
            string Resolve(bool allowCreate=true){row.PlaylistId=null;var task=ResolvePlaylist(row,CancellationToken.None,allowCreate);wait(task);return task.Result;}
            youtube.HiddenReads=4;
            var first=Resolve();
            if(youtube.Created.Count!=1||Resolve()!=first||youtube.Created.Count!=1)throw new InvalidOperationException("A playlist just created must be accepted once, even before YouTube shows it.");
            row.PlaylistId=first;wait(EnsurePlaylistItem(row,CancellationToken.None,true));
            if(youtube.HiddenReads!=0||row.PlaylistPending||!youtube.Items.SequenceEqual(new[]{(first,"video-1")}))throw new InvalidOperationException("The video must join the new playlist once it appears.");
            if(Resolve()!=first)throw new InvalidOperationException("The playlist of an earlier upload must be reused.");
            // Excluída no YouTube: o envio cria outra; a regularização não cria nada.
            youtube.Created.Clear();
            try{Resolve(false);throw new InvalidOperationException("A deleted playlist must not be recreated when repairing.");}
            catch(InvalidOperationException ex) when(ex.Message==ForeignPlaylist){}
            var second=Resolve();
            if(second==first||youtube.Created.Count!=1||playlists[row.PlaylistKey]!=second)throw new InvalidOperationException("A deleted playlist must be replaced by a new one.");
            // Criação recusada (cota): a tentativa seguinte cria. Sem resposta: só depois do prazo, para não duplicar.
            void Fails(Func<Exception,bool> expected,string message)
            {
                try{Resolve();}
                catch(Exception ex) when(expected(ex)){return;}
                throw new InvalidOperationException(message);
            }
            youtube.Created.Clear();playlists.Clear();
            youtube.CreateFailure="quotaExceeded";Fails(ex=>Reason(ex)=="quotaExceeded","The refusal must be reported.");
            youtube.CreateFailure=null;
            if(playlists.Count!=0||Resolve()!=youtube.Created.Single().Id)throw new InvalidOperationException("A refused playlist must be created on the next attempt.");
            youtube.Created.Clear();playlists.Clear();
            youtube.CreateFailure="offline";Fails(ex=>ex is HttpRequestException,"The lost answer must be reported.");
            youtube.CreateFailure=null;
            Fails(ex=>ex.Message==UnansweredPlaylist&&Describe(ex)==UnansweredPlaylist&&youtube.Created.Count==0,"An unanswered creation must not be repeated at once.");
            newPlaylists=new(_=>TimeSpan.Zero);
            if(Resolve()!=youtube.Created.Single().Id)throw new InvalidOperationException("An old unanswered creation must not block a new playlist.");
            // Playlist escolhida na lista continua exigindo que ela exista.
            try{row.PlaylistId="deleted";wait(ResolvePlaylist(row,CancellationToken.None,true));throw new InvalidOperationException("A missing chosen playlist must be refused.");}
            catch(InvalidOperationException ex) when(ex.Message==ForeignPlaylist){}
            Console.WriteLine("PASS: new playlist accepted before YouTube shows it; deleted playlist replaced by a new one; refused creation can be repeated");
        }
        finally{newPlaylists=original;youtube.Created.Clear();youtube.Items.Clear();youtube.HiddenReads=0;youtube.CreateFailure=null;playlists.Clear();}
    }
    // Troca de canal com o SDK real do Google contra um servidor simulado, sem rede.
    internal void VerifyChannelSwitch()
    {
        var folder=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"studio-switch-"+Guid.NewGuid());
        var previousDisk=disk;
        void Wait(Task task)
        {
            var frame=new DispatcherFrame();
            _=task.ContinueWith(_=>frame.Continue=false,TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.UIThread.PushFrame(frame);
            task.GetAwaiter().GetResult();
        }
        try
        {
            var youtube=new SyntheticYouTube();disk=new(folder);network=youtube;
            LongVideos.IsChecked=true;
            var secrets=new ClientSecrets{ClientId="synthetic-client",ClientSecret="synthetic-secret"};
            foreach(var id in new[]{"channel-expired","channel-b","channel-a"})
                new ProtectedOAuthStore(disk,secrets).Activate(id,new TokenResponse{AccessToken=id,RefreshToken="refresh-"+id,ExpiresInSeconds=3600,IssuedUtc=DateTime.UtcNow.AddHours(id=="channel-expired"?-3:0)},"Title "+id);
            RefreshAccounts();Wait(RestoreConnection());
            if(channelId!="channel-a"||catalog.Count!=3||catalog.Any(p=>!p.Id.StartsWith("channel-a")))throw new InvalidOperationException("Saved channel was not restored: "+Status.Text);
            if(LongVideos.IsChecked!=true)throw new InvalidOperationException("Connecting a new channel must keep the long video option chosen before.");
            foreach(var (status,allowed) in new[]{("eligible",false),("longUploadsUnspecified",false),("allowed",true)})
            {
                youtube.LongUploads=status;Wait(RefreshLongUploads(CancellationToken.None));
                if(longUploads!=status||LongVideos.IsChecked!=allowed)throw new InvalidOperationException("Long video option must follow YouTube: "+status);
            }
            youtube.LongUploads="eligible";
            // As contas que não estão conectadas também mostram o @, sem perder a própria credencial.
            if(!SavedAccounts.ItemsSource!.Cast<AccountChoice>().Select(a=>a.Label).SequenceEqual(new[]{"a","b","expired"}.Select(x=>$"@handle-channel-{x} — Title channel-{x}"))||
                ProtectedOAuthStore.Accounts(disk).Any(a=>!a.TokenJson.Contains("refresh-"+a.ChannelId))||ProtectedOAuthStore.Load(disk)?.ChannelId!="channel-a")
                throw new InvalidOperationException("Saved channels must show their handle: "+string.Join(" | ",SavedAccounts.ItemsSource!.Cast<AccountChoice>().Select(a=>a.Label)));
            VerifyNewPlaylist(youtube,Wait);
            // Escolher outro canal e atualizar as playlists precisa trocar o canal.
            SavedAccounts.SelectedValue="channel-b";
            if(!OtherChannelSelected())throw new InvalidOperationException("Publishing must be refused while another channel is selected.");
            Wait(ReloadPlaylists());
            if(channelId!="channel-b"||PendingChannel!=null||catalog.Count!=3||catalog.Any(p=>!p.Id.StartsWith("channel-b"))||ProtectedOAuthStore.Load(disk)?.ChannelId!="channel-b"||Channel.Text!="Conectado como: @handle-channel-b — Title channel-b")
                throw new InvalidOperationException("Refreshing playlists did not switch to the selected channel: "+Status.Text);
            if(LongVideos.IsChecked!=false||!Status.Text!.Contains("Verificar canal"))throw new InvalidOperationException("Unverified channel must be reported on connection: "+Status.Text);
            // Sessão expirada: continua no canal atual, avisa e mantém a escolha para Renovar permissões.
            SavedAccounts.SelectedValue="channel-expired";
            Wait(ReloadPlaylists());
            if(channelId!="channel-b"||service==null||PendingChannel!="channel-expired"||catalog.Any(p=>!p.Id.StartsWith("channel-b"))||!Status.Text!.Contains("Renovar permissões")||!Status.Text.Contains("não foi trocado"))
                throw new InvalidOperationException("Failed switch must keep the connected channel and the selection: "+Status.Text);
            Console.WriteLine("PASS: refreshing playlists switches to the selected channel; expired session keeps the current one");
        }
        finally
        {
            oauth?.Deactivate();oauth=null;service?.Dispose();service=null;channelId="";network=null;disk=previousDisk;LongVideos.IsChecked=false;longUploads=null;
            rows.Clear();uploaded.Clear();playlists.Clear();cleared=[];catalog=[];selectedPlaylistId=null;UpdatePlaylistPicker();
            SavedAccounts.ItemsSource=null;Channel.Text="Nenhuma conta conectada";Status.Text="";Busy(false);RefreshCounters();
            if(Directory.Exists(folder))Directory.Delete(folder,true);
        }
    }
    internal void VerifyPlaylistUi()
    {
        VerifyChannelSwitch();
        VerifyPrivacyFilter();
        var search=new PlaylistSearchBox{ItemsSource=[new("PL-a","Eletrônica","private"),new("PL-b","Curso Python Voitto","unlisted"),new("PL-c","Boxe","private")]};
        search.VerifyChrome();
        search.Query="eletronica";
        if(search.VisibleItems.Count!=1||search.VisibleItems[0].Id!="PL-a")throw new InvalidOperationException("Playlist search must ignore accents.");
        search.Query="voitto não listada";
        if(search.VisibleItems.Count!=1)throw new InvalidOperationException("Playlist search must match words and privacy.");
        var changed=0;search.SelectionChanged+=(_,_)=>changed++;
        search.ChooseFirstVisible();
        if(search.SelectedValue!="PL-b"||changed!=1||search.Query!=search.SelectedItem?.Label)throw new InvalidOperationException("Playlist search selection failed.");
        search.Query="PL-c";
        if(search.VisibleItems.Count!=1||search.SelectedValue!="PL-b")throw new InvalidOperationException("Typing must not change the selection before choosing.");
        search.ItemsSource=[new("PL-c","Boxe","private")];
        if(search.SelectedItem!=null||changed!=2)throw new InvalidOperationException("Removed playlist must clear the selection.");
        Console.WriteLine("PASS: searchable playlist picker filters by name, privacy and ID");
        try
        {
            catalog=[new("PL-test-one","Mesmo nome","private"),new("PL-test-two","Mesmo nome","private")];
            PlaylistName.Text="Novo curso";selectedPlaylistId="PL-test-two";
            PlaylistMode.SelectedIndex=3;UpdatePlaylistPicker();
            if(ExistingPlaylists.SelectedValue as string!="PL-test-two"||!PlaylistPicker.IsVisible||PlaylistName.IsVisible)
                throw new InvalidOperationException("Existing playlist selector failed.");
            catalog=[new("PL-test-one","Mesmo nome","private")];UpdatePlaylistPicker();
            if(ExistingPlaylists.SelectedItem!=null||selectedPlaylistId!="PL-test-two")
                throw new InvalidOperationException("Missing playlist must not silently select another.");
            PlaylistMode.SelectedIndex=1;
            if(PlaylistName.Text!="Novo curso"||!PlaylistName.IsVisible||PlaylistPicker.IsVisible)
                throw new InvalidOperationException("New playlist name must be independent of selected ID.");
            foreach(var mode in new[]{2,1})
            {
                PlaylistMode.SelectedIndex=mode;
                if(!PlaylistLabel.IsVisible||PlaylistLabel.Text!=PlaylistField.Label(mode)||PlaylistName.Watermark!=PlaylistField.Example(mode))
                    throw new InvalidOperationException("New playlist field must be identified.");
            }
            var row=new UploadRow(1,"Synthetic","",""){VideoId="test",PlaylistId="PL-test-one",PlaylistPending=true};
            row.SetState(UploadState.Processed);
            if(row.PlaylistStatus!="Pendente"||row.State!=UploadState.Processed)throw new InvalidOperationException("Association state regression.");
            row.PlaylistPending=false;
            if(row.PlaylistStatus!="Associado")throw new InvalidOperationException("Association success regression.");
        }
        finally { catalog=[];selectedPlaylistId=null;PlaylistName.Text="";PlaylistMode.SelectedIndex=0;UpdatePlaylistPicker(); }
    }
    internal void VerifyCompactWindow()=>StudioWindow.VerifyCompactLayout("YouTube Studio",queueLayout!,queueTableArea!,queueFooter!,ResizeQueueSettings,MinimumQueueHeight);
    private void VerifyVisibleRefusals()
    {
        var folder=Directory.CreateTempSubdirectory("studio-fila-").FullName;
        var (library,place,connected,rights,kids,text)=(Library,LibraryPlace,service,Authorized.IsChecked,Audience.SelectedIndex,Status.Text);
        string? notice=null,asked=null;
        noticeProbe=reason=>notice=reason;folderProbe=prompt=>{asked=prompt;return folder;};
        try
        {
            void Require(bool ok,string what){if(!ok)throw new InvalidOperationException("Silent YouTube button: "+what);}
            service=null;LoadClick(this,new RoutedEventArgs());
            Require(notice==UploadSources.NotConnected,"load without a channel");
            service=new YouTubeService(new BaseClientService.Initializer());
            Authorized.IsChecked=true;Audience.SelectedIndex=0;notice=null;UploadClick(this,new RoutedEventArgs());
            Require(notice?.Contains("monte a fila")==true&&notice.Contains("público infantil")&&!notice.Contains("direitos"),"upload with an empty queue: "+notice);
            // Janela nova: a biblioteca ainda não tem vídeos, mas a pasta escolhida tem.
            Library=()=>[];LibraryPlace=()=>(2,folder);notice=null;LoadClick(this,new RoutedEventArgs());
            Require(asked?.Contains("Os 2 vídeos")==true&&asked.Contains(folder)&&notice==LocalLibrary.NoVideos&&rows.Count==0,"empty folder: "+notice);
            var module=Directory.CreateDirectory(Path.Combine(folder,"Modulo 1")).FullName;
            File.WriteAllText(Path.Combine(module,"1 - Aula.mp4"),"sintético");notice=null;LoadClick(this,new RoutedEventArgs());
            Require(notice==null&&rows.Count==1&&rows[0].Module=="Modulo 1"&&Status.Text=="1 MP4 na fila.","folder videos: "+Status.Text);
            folderProbe=_=>null;Library=()=>throw new FormatException("motivo real");LoadClick(this,new RoutedEventArgs());
            Require(notice?.Contains("motivo real")==true,"library error: "+notice);
            UpdateLayout();
            Require(Status.IsEffectivelyVisible,"status line hidden");
        }
        finally
        {
            noticeProbe=null;folderProbe=null;rows.Clear();if(service!=connected)service?.Dispose();service=connected;
            (Library,LibraryPlace)=(library,place);Authorized.IsChecked=rights;Audience.SelectedIndex=kids;Status.Text=text;
            Busy(false);RefreshCounters();Directory.Delete(folder,true);
        }
        Console.WriteLine("PASS: YouTube buttons always explain why nothing was queued or sent");
    }
    // Trocar a pasta tira da fila os vídeos da anterior, desmarca os direitos e não esquece o que já foi enviado.
    private void VerifyFolderChange()
    {
        var folder=Directory.CreateTempSubdirectory("studio-troca-").FullName;
        var (saved,savedRights,rights,text,kept)=(libraryRoot,rightsRoot,Authorized.IsChecked,Status.Text,cleared);
        void Require(bool ok,string what){if(!ok)throw new InvalidOperationException($"YouTube queue after changing folders: {what} [{Status.Text}]");}
        string File(string name){var path=Path.Combine(folder,name);Directory.CreateDirectory(Path.GetDirectoryName(path)!);System.IO.File.WriteAllText(path,"sintético");return path;}
        try
        {
            string a=Path.Combine(folder,"A"),b=Path.Combine(folder,"B");
            var (sent,unsure,waiting,manual,other)=(File("A/1.mp4"),File("A/2.mp4"),File("A/3.mp4"),File("avulso.mp4"),File("B/1.mp4"));
            rows.Clear();cleared=[];libraryRoot=rightsRoot=null;LibraryFolderChanged(a);
            var done=new UploadRow(1,"Enviado","",sent){VideoId="abcdefghijk"};done.SetState(UploadState.Processed);Add(done);
            var doubt=new UploadRow(2,"Dúvida","",unsure);Add(doubt);doubt.SetState(UploadState.Unconfirmed);
            Add(new UploadRow(3,"Pendente","",waiting));Add(new UploadRow(4,"Avulso","",manual){Manual=true});
            Authorized.IsChecked=true;
            LibraryFolderChanged(a+Path.DirectorySeparatorChar);
            Require(rows.Count==4&&Authorized.IsChecked==true,"same folder must change nothing");
            LibraryFolderChanged(Path.Combine(folder,"não existe"));
            Require(rows.Count==4&&Authorized.IsChecked==false,"missing folder must keep the queue");
            Authorized.IsChecked=true;LibraryFolderChanged(b);
            Require(rows.Count==1&&rows[0].Path==manual&&Authorized.IsChecked==false&&Status.Text==UploadSources.FolderChanged(3),"old videos stayed");
            Add(new UploadRow(1,"Outro","",other));LibraryFolderChanged(a);
            foreach(var path in new[]{sent,unsure,waiting})Add(new UploadRow(1,"De volta","",path));
            Require(rows.Count==4&&rows[1].VideoId=="abcdefghijk"&&rows[2].State==UploadState.Unconfirmed&&rows[3].State==UploadState.Waiting,"finished uploads forgotten");
            Require(System.IO.File.Exists(sent),"file deleted");
        }
        finally{rows.Clear();(libraryRoot,rightsRoot,Authorized.IsChecked,Status.Text,cleared)=(saved,savedRights,rights,text,kept);RefreshCounters();Directory.Delete(folder,true);}
        Console.WriteLine("PASS: changing folders clears the YouTube queue and the rights checkbox");
    }
    internal void VerifyUploadUi()
    {
        VerifyVisibleRefusals();
        VerifyFolderChange();
        if(Queue.Columns.Count!=11||SettingsExpander?.HorizontalContentAlignment!=HorizontalAlignment.Stretch||!EmptyQueue.IsVisible)throw new InvalidOperationException("Upload layout regression.");
        if(ToolbarHost?.Margin.Top<10||Options.Spacing<10||Authorized.Margin.Right<12||focusQueue.MinHeight<36)throw new InvalidOperationException("YouTube toolbar spacing/style regression.");
        var sample = new UploadRow(1,"Teste sintético","Módulo","");
        Add(sample);
        try
        {
            Busy(true);
            if(EmptyQueue.IsVisible)throw new InvalidOperationException("Empty queue overlay not hidden.");
            if (!Queue.IsEnabled || sample.CanSelect) throw new InvalidOperationException("Upload grid must remain enabled and read-only during transfer.");
            SetQueueView("expanded");UpdateLayout();
            if(queueSettings?.IsVisible!=false||queueTableArea?.IsVisible!=true||!focusQueue.IsEnabled)throw new InvalidOperationException("Upload expand regression.");
            SetQueueView("hidden");UpdateLayout();
            if(queueTableArea?.IsVisible!=false||queueLayout?.RowDefinitions[3].Height.Value!=0||queueLayout?.RowDefinitions[1].Height.IsAuto!=true||queueLayout?.RowDefinitions[5].Height.IsStar!=true||!hideQueue.IsEnabled||!Cancel.IsVisible)throw new InvalidOperationException("Upload hide regression.");
            SettingsExpander!.IsExpanded=false;UpdateLayout();
            if(SettingsExpander.Bounds.Height>90||queueSettings!.Bounds.Height>90)throw new InvalidOperationException("YouTube collapsed settings reserve unused height.");
            SettingsExpander.IsExpanded=true;UpdateLayout();
            SetQueueView("expanded");UpdateLayout();
            if(queueTableArea?.IsVisible!=true||queueLayout?.RowDefinitions[3].Height.IsStar!=true)throw new InvalidOperationException("Upload expand from hidden regression.");
            SetQueueView("normal");UpdateLayout();
            if(!rows.Contains(sample)||queueSettings?.IsVisible!=true)throw new InvalidOperationException("Upload view lost queue.");
            sample.SetState(UploadState.Sending);
            sample.SetProgress(50,100,25);
            if (sample.Percent != 50 || OverallProgress.Value != 50 || !counterSnapshot.Contains("Enviando: 1"))
                throw new InvalidOperationException("Upload progress regression.");
            sample.VideoId="synthetic";sample.SetState(UploadState.Received);
            if (!counterSnapshot.Contains("Recebidos (total): 1") || !counterSnapshot.Contains("Processando: 1") || sample.Percent != 100)
                throw new InvalidOperationException("Upload receipt regression.");
            sample.SetState(UploadState.Rejected,UploadOutcome.Explain("length"));
            if (!counterSnapshot.Contains("Falhas/rejeições: 1") || !counterSnapshot.Contains("Processados: 0"))
                throw new InvalidOperationException("Remote rejection counter regression.");
            if (!Counters.Children.OfType<Border>().Any(c=>StudioCounters.Tip(c)?.Contains(UploadOutcome.Explain("length"))==true))
                throw new InvalidOperationException("Failure notice missing in the upload totals.");
        }
        finally { SetQueueView("normal");rows.Remove(sample); Busy(false); RefreshCounters(); }
    }
    private void CancelClick(object sender,RoutedEventArgs e)=>operation?.Cancel();
}