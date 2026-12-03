using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Data;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using MediaState = BrimDeck.Core.MediaState;
namespace BrimDeck.Music;
public sealed partial class MusicPlugin : IDesktopToolbarContent
{
    bool IDesktopToolbarContent.HasToolbarContent(string contributionId,string slot)=>contributionId==Page&&slot=="right";
    private void SelectPlaybackSource(string id)
    {
        if(_pinnedSource is not null)PinPlaybackSource(id);else {_selected=id;Changed?.Invoke();}
    }
    private void PinPlaybackSource(string? id)
    {
        if(id is not null && AvailableSessions().FirstOrDefault(source=>source.Track.Id==id) is {} source)
        {_pinnedSource=id;_pinnedSourceName=source.Track.Source;_selected=null;}
        else {_selected=_pinnedSource;_pinnedSource=_pinnedSourceName=null;}
        Changed?.Invoke();
    }
    private FrameworkElement CreateSourceToolbar(DesktopViewRequest request,DeckSettings settings)
    {
        double scale=request.Scale;
        var button=new Button {Width=double.NaN,MaxWidth=150*scale,Height=24*scale,Padding=new Thickness(8*scale,0,8*scale,0),
            FontFamily=request.PanelFont,FontSize=12*scale,Margin=new Thickness(0,0,2*scale,0)};
        button.SetResourceReference(FrameworkElement.StyleProperty,"PanelSourceButton");
        AutomationProperties.SetAutomationId(button,"music.source");
        var header=new Grid();header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});header.ColumnDefinitions.Add(new());header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var label=new TextBlock {FontFamily=request.PanelFont,FontSize=12*scale,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center};
        label.SetBinding(TextBlock.ForegroundProperty,new Binding(nameof(Button.Foreground)){Source=button});
        var chevron=new TextBlock {Text="\uE96E",FontFamily=new FontFamily(UiFonts.IconChain),FontSize=12*scale,Margin=new Thickness(5*scale,scale,0,-scale),VerticalAlignment=VerticalAlignment.Center};
        chevron.SetBinding(TextBlock.ForegroundProperty,new Binding(nameof(Button.Foreground)){Source=button});
        var pin=new Viewbox {Width=10*scale,Height=10*scale,Margin=new Thickness(0,0,4*scale,0),VerticalAlignment=VerticalAlignment.Center,RenderTransform=new TranslateTransform(0,scale)};
        var canvas=new Canvas {Width=16,Height=16};
        foreach(string data in new[]{"M9.6,1.6 L14.4,6.4 L12.2,7.3 L9.3,10.2 L9.7,12.8 L8.4,14.1 L1.9,7.6 L3.2,6.3 L5.8,6.7 L8.7,3.8 Z","M5.1,10.9 L1.6,14.4"})
        {var path=new System.Windows.Shapes.Path {Data=Geometry.Parse(data),StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new Binding(nameof(Button.Foreground)){Source=button});if(canvas.Children.Count==0)path.SetBinding(System.Windows.Shapes.Shape.FillProperty,new Binding(nameof(Button.Foreground)){Source=button});canvas.Children.Add(path);}
        pin.Child=canvas;header.Children.Add(pin);Grid.SetColumn(label,1);header.Children.Add(label);Grid.SetColumn(chevron,2);header.Children.Add(chevron);button.Content=header;
        bool Entry()=>settings.NeteaseFullControlEntry&&_netease?.Installed==true;
        void Update()
        {
            if(_disposed)return;
            var all=AvailableSessions();var current=Playing(all);bool alone=current is null&&Entry();
            button.Visibility=current is not null||alone?Visibility.Visible:Visibility.Collapsed;
            button.IsEnabled=!alone||_netease?.Restarting!=true;
            label.Text=current is not null?Loc.Label(current.Track.Source):alone?Loc.T("网易云音乐 · 完整控制","NetEase full control"):"";
            AutomationProperties.SetName(button,alone?label.Text:Loc.T("切换播放来源","Switch playback source"));
            pin.Visibility=current is not null&&current.Track.Id==_pinnedSource?Visibility.Visible:Visibility.Collapsed;
            chevron.Visibility=current is not null&&(all.Length>1||Entry())?Visibility.Visible:Visibility.Collapsed;
            if(button.ContextMenu is {IsOpen:true} menu)foreach(var item in menu.Items.OfType<MenuItem>().Where(item=>Equals(item.Tag,"action")))item.IsEnabled=_netease?.Restarting!=true;
        }
        async Task StartFullControl()
        {
            if(_netease is not {} connection||connection.Restarting)return;
            var action=connection.Snapshot is null?NeteaseControlAction.Start:connection.IsLogMode?NeteaseControlAction.Restart:NeteaseControlAction.Reconnect;
            var dialog=new NeteaseControlWindow(settings.Theme,action);
            bool? accepted;
            if(request.ShowDialog is {} show)accepted=show(button,dialog);else {dialog.Owner=Window.GetWindow(button);accepted=dialog.ShowDialog();}
            if(accepted!=true||_disposed||!ReferenceEquals(connection,_netease)||connection.Restarting)return;
            try {var pending=connection.EnableFullControlAsync(quiet:true);Update();await pending;}finally {Update();}
        }
        button.Click+=(_,_)=>
        {
            if(button.ContextMenu is {IsOpen:true} old){old.IsOpen=false;return;}
            var sources=AvailableSessions();var selected=Playing(sources);
            if(selected is null){if(Entry())_context.Track(StartFullControl());return;}
            var menu=new ContextMenu();menu.SetResourceReference(FrameworkElement.StyleProperty,"MediaSourceMenu");
            foreach(var source in sources)
            {
                var track=source.Track;
                string state=track.State switch {MediaState.Playing=>Loc.T("播放中","Playing"),MediaState.Paused=>Loc.T("已暂停","Paused"),MediaState.Stopped=>Loc.T("已停止","Stopped"),_=>Loc.T("状态未知","Unknown state")};
                var row=new Grid();row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                var look=new MusicPageLook(request);
                var name=new TextBlock {Text=Loc.Label(track.Source),Foreground=MusicControlUi.Brush(look.Primary),TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis};
                var title=new MusicMarquee {Text=track.Title,PanelFont=request.PanelFont,Foreground=MusicControlUi.Brush(look.Hex("menuDetail")),CenterWhenFits=false,IsHitTestVisible=false};
                var status=new TextBlock {Text=state,Foreground=MusicControlUi.Brush(look.Tertiary),TextWrapping=TextWrapping.NoWrap};
                foreach(var text in new FrameworkElement[]{name,title,status})text.VerticalAlignment=VerticalAlignment.Center;
                row.Children.Add(name);Grid.SetColumn(title,1);row.Children.Add(title);Grid.SetColumn(status,2);row.Children.Add(status);
                var item=new MenuItem {Header=row,IsCheckable=true,IsChecked=selected.Track.Id==track.Id,Tag=track.Id==_pinnedSource?"pinned":sources.Length<2?"single":null};
                item.SetResourceReference(FrameworkElement.StyleProperty,"MediaSourceMenuItem");
                AutomationProperties.SetName(item,$"{name.Text} · {track.Title} · {state}");
                item.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((_,e)=>
                {
                    e.Handled=true;PinPlaybackSource(_pinnedSource==track.Id?null:track.Id);
                    foreach(var other in menu.Items.OfType<MenuItem>().Where(other=>!Equals(other.Tag,"action"))){other.Tag=ReferenceEquals(other,item)&&_pinnedSource==track.Id?"pinned":sources.Length<2?"single":null;if(_pinnedSource is not null)other.IsChecked=ReferenceEquals(other,item);}
                }));
                item.Click+=(_,_)=>SelectPlaybackSource(track.Id);menu.Items.Add(item);
            }
            if(Entry())
            {
                var separator=new Separator();separator.SetResourceReference(FrameworkElement.StyleProperty,"MediaSourceMenuSeparator");menu.Items.Add(separator);
                var entry=new MenuItem {Header=new TextBlock {Text=Loc.T("网易云音乐 · 完整控制","NetEase Cloud Music · Full control"),TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis},Tag="action",IsEnabled=_netease?.Restarting!=true};
                entry.SetResourceReference(FrameworkElement.StyleProperty,"MediaSourceMenuItem");entry.Click+=(_,_)=>_context.Track(StartFullControl());menu.Items.Add(entry);
            }
            void Fit()
            {
                var window=Window.GetWindow(button);
                double w=window?.ActualWidth/scale??settings.MusicWidth,h=settings.MusicHeight;
                if(request.RelatedView is MusicPageView page){w=page.PageWidth;h=page.PageHeight;}
                static double Step(double v,double small,double mid,double large)=>Math.Clamp(v<=mid?(mid>small?(v-small)/(mid-small):1):1+(v-mid)/(large-mid),0,3);
                var compact=MusicSizes.For(PanelSize.Compact);var standard=MusicSizes.For(PanelSize.Standard);var spacious=MusicSizes.For(PanelSize.Spacious);
                double ws=Step(w,compact.Width,standard.Width,spacious.Width),hs=Step(h,compact.Height,standard.Height,spacious.Height),density=Math.Min(ws,hs),font=10.5+density,gap=3+1.5*density;
                menu.Padding=new Thickness(2+Math.Min(1,density));menu.Width=Math.Min(172+28*Math.Min(1,ws)+32*Math.Max(0,ws-1),Math.Max(120,w-40));
                menu.MaxHeight=Math.Clamp(h-32-6-8,18+2*density+2*menu.Padding.Top+2,400);
                menu.HorizontalOffset=SystemParameters.MenuDropAlignment?0:button.ActualWidth/scale-menu.Width;
                foreach(var separator in menu.Items.OfType<Separator>())separator.Margin=new Thickness(4+density,2+density,6+density,2+density);
                foreach(var item in menu.Items.OfType<MenuItem>())
                {
                    item.Height=18+2*density;item.Padding=new Thickness(4+density,0,6+density,0);
                    if(item.Header is TextBlock action){action.FontSize=font;continue;}
                    var row=(Grid)item.Header;var name=(TextBlock)row.Children[0];var title=(MusicMarquee)row.Children[1];var status=(TextBlock)row.Children[2];
                    name.FontSize=font;name.MaxWidth=font*8;name.Margin=new Thickness(0,0,gap,0);title.FontSize=font-.5;title.Height=item.Height;title.Margin=new Thickness(0,0,gap*2,0);status.FontSize=font-1.5;
                }
            }
            button.ContextMenu=menu;
            if(request.ShowToolbarMenu is {} show)show(button,menu,Fit);else {Fit();menu.PlacementTarget=button;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;}
        };
        button.Loaded+=(_,_)=>{Changed+=Update;Update();};button.Unloaded+=(_,_)=>Changed-=Update;Update();return button;
    }
}
