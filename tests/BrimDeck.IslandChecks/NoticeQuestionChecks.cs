using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Protocol;

internal static class NoticeQuestionChecks
{
    internal static int Run(string host)
    {
        var temp=Directory.CreateTempSubdirectory("BrimDeck-question-form-");
        string data=Path.Combine(temp.FullName,"data"),install=Path.Combine(temp.FullName,"install");
        foreach(var source in Directory.EnumerateFiles(Path.Combine(host,"plugins"),"*",SearchOption.AllDirectories))
        {
            string target=Path.Combine(install,"plugins",Path.GetRelativePath(Path.Combine(host,"plugins"),source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target);
        }
        var settings=new DeckSettings();
        foreach(var id in File.ReadAllLines("plugins/official.txt").Where(line=>line.StartsWith("brimdeck.")))settings.SetPluginEnabled(id,id=="brimdeck.notices");
        new SettingsStore(data,"1.4.0-alpha.2").Save(settings);
        var app=new App(data,install,Guid.NewGuid().ToString("N")){Offline=true};app.InitializeComponent();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var stop=timeout.Token.Register(()=>app.Dispatcher.InvokeAsync(()=>app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(()=>
        {
            try
            {
                var owner=app.Plugins!.GetProvider<INoticesDesktop>()!;owner.WindowsSource.Stop();
                var platform=(IDesktopPlatform)owner.GetType().GetField("_desktop",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(owner)!;
                var notice=new Notice {Id="question-fixture",Questions=[new NoticeQuestion{Id="one",Question="First choice",AllowOther=true,Options=[new NoticeOption{Key="a",Label="Option A",Description="Description A"},new NoticeOption{Key="b",Label="Option B"}]},new NoticeQuestion{Id="many",Question="Multiple choices",MultiSelect=true,AllowOther=true,Options=[new NoticeOption{Key="x",Label="Option X"},new NoticeOption{Key="y",Label="Option Y"}]}]};
                var method=owner.GetType().GetMethod("Questions",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var form=(FrameworkElement)method.Invoke(owner,method.GetParameters().Length==1?[notice]:[notice,platform.Controls(null)])!;
                Assert(!Walk(form).OfType<ListBox>().Any()&&Walk(form).OfType<Border>().Count(border=>border.Padding==new Thickness(10,7,10,7))==4,"question answers use the original rounded option cards instead of default list boxes");
                var type=form.GetType();List<NoticeAnswer>? answers=null;
                var owned=(FrameworkElement)Activator.CreateInstance(type,notice,platform.Controls(null),(Action<List<NoticeAnswer>>)(value=>answers=value))!;
                var rows=Walk(owned).OfType<Border>().Where(border=>border.Padding==new Thickness(10,7,10,7)).ToArray();
                var inputs=Walk(owned).OfType<TextBox>().Where(box=>box.Focusable).ToArray();
                var submit=Walk(owned).OfType<Button>().Single();
                Assert(!submit.IsEnabled&&inputs.Length==2&&inputs.All(box=>!box.AcceptsReturn&&box.MinHeight==32&&box.Padding==new Thickness(9,6,9,6)),"original question inputs retain their compact geometry and submission waits for every question");
                Pick(rows[0]);Pick(rows[2]);Pick(rows[3]);
                Assert(submit.IsEnabled,"single and multiple choices enable submission only after all questions are answered");
                inputs[0].Text="  typed answer  ";inputs[1].Text="extra detail";
                submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert(answers is {Count:2}&&answers[0].Keys is {Count:0}&&answers[0].Text=="typed answer"&&answers[1].Keys!.Order().SequenceEqual(new[]{"x","y"})&&answers[1].Text=="extra detail","typed single answers replace picks while multiple choices retain both selected keys and free text");
                Pick(rows[1]);Assert(inputs[0].Text.Length==0,"picking a single option clears the previous typed answer");
                Pick(rows[1]);Assert(!submit.IsEnabled,"clicking an existing single choice again clears it and disables submission");
                Assert(Walk(owned).OfType<TextBlock>().Any(block=>block.Text=="First choice"&&block.FontSize==13.5)&&rows.All(row=>row.CornerRadius==new CornerRadius(platform.Controls(null).Corner(10))),"question heading and option corners retain original typography and theme geometry");
                app.ExitApplication();
            }
            catch(Exception error){Console.Error.WriteLine(error);app.Shutdown(1);}
        },DispatcherPriority.ApplicationIdle);
        int result=app.Run();temp.Delete(true);return result;
    }
    private static void Pick(Border row)=>row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});
    private static void Assert(bool pass,string label){if(!pass)throw new InvalidOperationException(label);Console.WriteLine("PASS "+label);}
    private static IEnumerable<DependencyObject> Walk(DependencyObject root){yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var item in Walk(child))yield return item;}
}
