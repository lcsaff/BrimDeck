using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.Native;
namespace BrimDeck.Music;
public sealed partial class MusicPlugin
{
    private sealed partial class MusicSettingsForm
    {
        private bool? ConfirmDialog(Window dialog) {Controls.ShowDialog(dialog);return dialog.DialogResult;}
        private void NeteaseAutoFullControl(bool on)
        {
            if(on && ConfirmDialog(new NeteaseControlWindow(S.Theme,NeteaseControlAction.Auto))!=true)
            { _content.Dispatcher.BeginInvoke(()=>ShowPage(_page));return; }
            Change(s=>s.NeteaseAutoFullControl=on);
        }
        private FrameworkElement NeteaseSwitch()=>FileControl(true);
        private FrameworkElement KugouSwitch()=>FileControl(false);
        private FrameworkElement FileControl(bool netease)
        {
            string title=Loc.T("始终启用完整控制","Always enable full control");
            LibcefPatchState? ReadState()=>netease?owner._netease?.FilePatchState??NeteaseInstall.State():KugouInstall.State();
            var state=ReadState();
            bool enabled=netease?S.NeteaseFullControl:S.KugouFullControl;
            bool busy=false,quiet=false;
            string? failure=null;
            var toggle=new CheckBox {Style=Controls.Style("SettingsToggle"),IsChecked=enabled||state==LibcefPatchState.Patched,VerticalAlignment=VerticalAlignment.Center};
            AutomationProperties.SetName(toggle,title);
            AutomationProperties.SetAutomationId(toggle,netease?nameof(DeckSettings.NeteaseFullControl):nameof(DeckSettings.KugouFullControl));
            var note=TextLine("",11,TextTertiary);note.TextWrapping=TextWrapping.Wrap;
            void Set(bool on){quiet=true;toggle.IsChecked=on;quiet=false;}
            void Save(bool on){Change(s=>{if(netease)s.NeteaseFullControl=on;else s.KugouFullControl=on;});}
            void Update()
            {
                bool working=busy||(netease&&owner._netease?.Restarting==true);
                bool supported=state is LibcefPatchState.Original or LibcefPatchState.Patched or LibcefPatchState.Partial;
                bool installed=state is not null||(netease&&owner._netease?.Installed==true);
                toggle.IsEnabled=(supported||state is null&&installed)&&!working&&S.MusicPage;
                bool active=netease?owner._netease?.Snapshot is not null&&owner._netease.IsLogMode==false:owner._kugou?.Ready==true;
                bool pending=supported&&(state==LibcefPatchState.Patched)!=active&&(netease?NeteaseInstall.Running():KugouInstall.Running());
                string? error=working?null:failure;
                note.Text=working?Loc.T("正在处理…","Working…"):error is not null?Loc.T("启用失败：","Could not turn on: ")+error
                    :!installed?(netease?Loc.T("未安装网易云音乐","NetEase Cloud Music is not installed"):Loc.T("未安装酷狗音乐","KuGou Music is not installed"))
                    :!supported?Loc.T("不支持此版本","This version is not supported")
                    :pending?(netease?Loc.T("网易云重启后生效","Takes effect when NetEase Cloud Music restarts"):Loc.T("酷狗重启后生效","Takes effect when KuGou restarts")):"";
                note.Foreground=MusicControlUi.Brush(error is not null||state is not null&&!supported?new MusicControlPalette(Controls.IsDark).Negative:TextTertiary);
                note.Visibility=note.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
            }
            async Task Switch(bool on)
            {
                if(quiet||busy||owner._disposed)return;
                if(on && ConfirmDialog(netease?new NeteaseFileControlWindow(S.Theme):new KugouControlWindow(S.Theme))!=true){Set(false);return;}
                var binding=owner._environment;
                var net=netease?owner._netease:null;
                var kug=netease?null:owner._kugou;
                bool previous=netease?S.NeteaseFullControl:S.KugouFullControl;
                bool committed=false;
                if(net is not null)net.FileFullControl=false;
                if(kug is not null)kug.FileFullControl=false;
                busy=true;failure=null;Update();
                try
                {
                    await Task.Run(async()=>
                    {
                        if(netease)
                        {
                            if(net is not null)
                            {string? error=await(on?net.EnableFileControlAsync():net.DisableFileControlAsync());if(error is not null)throw new InvalidOperationException(error);}
                            else if(on)await NeteaseInstall.EnableAsync(false,owner._context.Lifetime);
                            else await NeteaseInstall.ChangeFileAsync(false,owner._context.Lifetime);
                        }
                        else if(kug is not null)await kug.ChangeFileControlAsync(on,owner._context.Lifetime);
                        else if(on)await KugouInstall.EnableAsync(false,owner._context.Lifetime);
                        else await KugouInstall.ChangeFileAsync(false,owner._context.Lifetime);
                    },owner._context.Lifetime);
                    if(owner._disposed||owner._context.Lifetime.IsCancellationRequested||!ReferenceEquals(binding,owner._environment))return;
                    Save(on);committed=true;
                }
                catch(OperationCanceledException){}
                catch(Exception error)
                {
                    state=await Task.Run(ReadState);
                    if(!owner._disposed&&!owner._context.Lifetime.IsCancellationRequested&&ReferenceEquals(binding,owner._environment)&&state is LibcefPatchState.Original or LibcefPatchState.Patched)
                    {on=state==LibcefPatchState.Patched;Save(on);committed=true;}
                    failure=error.Message;Set(committed?on:previous);
                }
                finally
                {
                    if(net is not null&&ReferenceEquals(net,owner._netease))net.FileFullControl=committed?on:previous;
                    if(kug is not null&&ReferenceEquals(kug,owner._kugou))kug.FileFullControl=committed?on:previous;
                    busy=false;
                    if(!owner._disposed&&ReferenceEquals(binding,owner._environment)){state=ReadState();Update();}
                }
            }
            toggle.Checked+=(_,_)=>owner._context.Track(Switch(true));
            toggle.Unchecked+=(_,_)=>owner._context.Track(Switch(false));
            string help=netease?Loc.T("会修改网易云的 libcef.dll，之后网易云每次启动都是完整控制模式。","Changes NetEase Cloud Music's libcef.dll; it then starts in full control mode every time.")
                :Loc.T("与上面勾选酷狗选项的方式相比，还会显示实际播放进度和更清晰的封面，歌词随进度滚动。\n启用时会修改酷狗的 libcef.dll，之后酷狗每次启动都是完整控制模式。","Compared with checking the KuGou option above, the actual progress and a sharper cover are also shown, and the lyrics follow the song.\nTurning it on changes KuGou's libcef.dll; KuGou then starts in full control mode every time.");
            var result=new Grid {MinHeight=44};
            result.ColumnDefinitions.Add(new());result.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var labels=new StackPanel {VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,10,12,10)};
            var label=TextLine(title,13,TextPrimary,System.Windows.FontWeights.SemiBold);
            labels.Children.Add(new HelpHeading(label,Controls.HelpMark(title,help,14)){HorizontalAlignment=HorizontalAlignment.Left});
            labels.Children.Add(note);result.Children.Add(labels);Grid.SetColumn(toggle,1);result.Children.Add(toggle);
            void Changed()=>_content.Dispatcher.BeginInvoke(()=>{state=ReadState();Update();});
            result.Loaded+=(_,_)=>owner.Changed+=Changed;
            result.Unloaded+=(_,_)=>owner.Changed-=Changed;
            Update();return result;
        }
    }
}
