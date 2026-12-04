using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using BrimDeck;
using static RendererDesktopHarness;

internal static partial class CustomPluginViewChecks
{
    internal static int RunInputProbe(string output)=>RendererDesktopHarness.Run(output,async(app,panel,token)=>
    {
        string archive=Fixture(output,"example.studio");var preview=app.PreviewExternalPackage(archive);await app.ImportExternalPackageAsync(archive,preview.Digest);
        panel.Title="BrimDeck Renderer Input Acceptance";panel.ShowInTaskbar=true;app.ShowExternalPage("example.studio.page",null);
        HoldExpandedPanel(panel);
        await Until(()=>Walk(panel).OfType<ExternalPluginWebView>().Any(v=>v.Ready),token);
        var view=Walk(panel).OfType<ExternalPluginWebView>().Single();var core=view.Browser!.CoreWebView2;
        await core.ExecuteScriptAsync("window.probeKeys=[];document.addEventListener('keydown',e=>probeKeys.push([e.key,e.code,e.isTrusted]));document.querySelector('input').id='probe-input'");
        File.WriteAllText(Path.Combine(output,"ready.txt"),"ready");
        await Until(()=>File.Exists(Path.Combine(output,"done.txt")),token);
        File.WriteAllText(Path.Combine(output,"result.json"),await core.ExecuteScriptAsync("JSON.stringify({value:document.querySelector('input').value,keys:probeKeys,focused:document.hasFocus()})"));
        Capture(panel,Path.Combine(output,"external-input.png"));
    });
    private static async Task InputChecks(App app,RegisteredPanelWindow panel,ExternalPluginWebView view,string output,bool complex,CancellationToken token)
    {
        HoldExpandedPanel(panel);
        var browser=view.Browser!;var core=browser.CoreWebView2;
        var installedLayouts=new nint[GetKeyboardLayoutList(0,null)];GetKeyboardLayoutList(installedLayouts.Length,installedLayouts);
        nint englishLayout=installedLayouts.FirstOrDefault(x=>(x.ToInt64()&0xFFFF)==0x0409);
        nint originalLayout=GetKeyboardLayout(0);panel.Closed+=(_,_)=>ActivateKeyboardLayout(originalLayout,0);
        Console.WriteLine("Initial keyboard layout="+originalLayout.ToInt64().ToString("X"));
        if(englishLayout!=0)ActivateKeyboardLayout(englishLayout,0);
        Console.WriteLine("Physical expand hotkey status="+app.StatusOf(BrimDeck.Core.HotkeyKind.Expand));
        await AcquireKeyboard(panel,token);
        HoldExpandedPanel(panel);await Until(()=>!core.IsSuspended,token);
        Console.WriteLine($"Composition focusability={browser.Focusable}, tabstop={browser.IsTabStop}, focusResult={browser.Focus()}");
        panel.TakeHotkeyKeyboard();browser.Focus();
        await core.ExecuteScriptAsync("window.inputCheck=document.querySelector('textarea,input');inputCheck.value='';inputCheck.focus();window.imeEvents=0;inputCheck.addEventListener('compositionend',()=>window.imeEvents++);window.escapeEvents=0;document.addEventListener('keydown',e=>{if(e.key==='Escape')window.escapeEvents++});let next=document.createElement('button');next.id='input-check-next';next.textContent='Input test';inputCheck.after(next)");
        await browser.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);await Task.Delay(100,token);
        var inputBounds=JsonSerializer.Deserialize<double[]>(await core.ExecuteScriptAsync("(()=>{let r=inputCheck.getBoundingClientRect();return[r.x+r.width/2,r.y+r.height/2]})()"))!;
        OwnForeground(panel);
        await MoveTo(browser,new Point(inputBounds[0],inputBounds[1]),token);
        ClickAt(browser,new Point(inputBounds[0],inputBounds[1]));await Task.Delay(100,token);
        await browser.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        // Native controller focus can restore its previous input locale. Select the
        // ordinary-key test locale after that focus transition has completed.
        if(englishLayout!=0)ActivateKeyboardLayout(englishLayout,0);
        await Task.Delay(100,token);
        Console.WriteLine("Focused keyboard layout="+GetKeyboardLayout(0).ToInt64().ToString("X"));
        await core.ExecuteScriptAsync("window.realKeyEvents=[];document.addEventListener('keydown',e=>realKeyEvents.push([e.key,e.code,e.isTrusted]))");
        OwnForeground(panel);
        Key(0x41,true);Key(0x41,false);await Task.Delay(150,token);
        Console.WriteLine("DOM real key events="+await core.ExecuteScriptAsync("window.realKeyEvents"));
        Console.WriteLine("Native web typed value="+await core.ExecuteScriptAsync("inputCheck.value"));
        Check(await core.ExecuteScriptAsync("inputCheck.value.toLowerCase()")=="\"a\"","native keyboard types into the hosted editable document");
        Console.WriteLine("Tab target exists="+await core.ExecuteScriptAsync("!!document.querySelector('#input-check-next')"));
        ScanKey(0x09,true);ScanKey(0x09,false);await Task.Delay(100,token);
        await Task.Delay(400,token);
        Console.WriteLine("Tab focus result="+await core.ExecuteScriptAsync("JSON.stringify({id:document.activeElement.id,tag:document.activeElement.tagName,value:inputCheck.value,keys:realKeyEvents})"));
        bool tab=await core.ExecuteScriptAsync("document.activeElement.id")=="\"input-check-next\"";
        Console.WriteLine((tab?"PASS ":"UNACCEPTED ")+"Tab is consumed by page focus traversal");
        bool copy=false;
        var previousClipboard=Clipboard.GetDataObject();
        try
        {
            await core.ExecuteScriptAsync("inputCheck.focus();inputCheck.select()");
            OwnForeground(panel);
            Key(0x11,true);Key(0x43,true);Key(0x43,false);Key(0x11,false);await Task.Delay(100,token);
            copy=Clipboard.ContainsText()&&Clipboard.GetText().ToLowerInvariant()=="a";
            Console.WriteLine((copy?"PASS ":"UNACCEPTED ")+"native copy uses the document selection");
        }
        finally
        {
            for(int attempt=0;;attempt++)
            {
                try{if(previousClipboard is not null)Clipboard.SetDataObject(previousClipboard,true);else Clipboard.Clear();break;}
                catch(COMException)when(attempt<30){await Task.Delay(50,token);}
            }
        }
        var layouts=new nint[GetKeyboardLayoutList(0,null)];GetKeyboardLayoutList(layouts.Length,layouts);
        nint chinese=layouts.FirstOrDefault(layout=>(layout.ToInt64()&0xFFFF)==0x0804);
        string ime="not-installed";
        if(chinese!=0)
        {
            nint prior=ActivateKeyboardLayout(chinese,0);
            try
            {
                await core.ExecuteScriptAsync("inputCheck.value='';inputCheck.focus()");
                await Task.Delay(200,token);
                await core.ExecuteScriptAsync("window.imeTrace=[];for(let t of ['compositionstart','compositionupdate','compositionend','beforeinput','input'])document.addEventListener(t,e=>imeTrace.push({type:e.type,data:e.data,inputType:e.inputType,composing:e.isComposing,trusted:e.isTrusted}),true)");
                // Pinyin remembers its Chinese/English mode independently of the HKL.
                // Exercise real keys in both modes, rather than treating an English-mode
                // Pinyin layout as a failed composition route. Restore any mode toggle.
                bool toggled=false;
                try
                {
                    for(int mode=0;mode<2;mode++)
                    {
                        OwnForeground(panel);
                        await core.ExecuteScriptAsync("inputCheck.value='';inputCheck.focus();window.imeEvents=0;window.imeTrace=[]");
                        foreach(ushort key in new ushort[]{0x4E,0x49,0x48,0x41,0x4F,0x20}){Key(key,true);Key(key,false);await Task.Delay(120,token);}
                        Key(0x0D,true);Key(0x0D,false);await Task.Delay(200,token);
                        string trace=JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("JSON.stringify({value:inputCheck.value,compositions:imeEvents,events:imeTrace})"))!;
                        File.WriteAllText(Path.Combine(output,$"ime-attempt-{mode}.json"),trace);
                        if(await core.ExecuteScriptAsync("window.imeEvents>0&&imeTrace.some(e=>e.type==='compositionstart'&&e.trusted)&&imeTrace.some(e=>e.type==='compositionupdate'&&e.trusted)&&/[\\u3400-\\u9fff]/.test(inputCheck.value)")=="true"){ime="passed";break;}
                        ime="composition-not-delivered";
                        if(mode==0){Key(0x10,true);Key(0x10,false);toggled=true;await Task.Delay(200,token);}
                    }
                }
                finally{if(toggled){Key(0x10,true);Key(0x10,false);}}
            }
            finally{ActivateKeyboardLayout(prior,0);}
        }
        Console.WriteLine((ime=="passed"?"PASS ":"UNACCEPTED ")+"real IME composition: "+ime);
        await core.ExecuteScriptAsync("let spacer=document.createElement('div');spacer.id='input-check-spacer';spacer.style.height='2000px';document.body.append(spacer);window.scrollTo(0,0)");
        string pageBeforeWheel=Field<string>(panel,"_page");
        await Wheel(browser,token);await Task.Delay(180,token);
        Check(Field<string>(panel,"_page")==pageBeforeWheel,"custom document wheel does not also switch host pages");
        Console.WriteLine($"Wheel modifier state: WPF={System.Windows.Input.Keyboard.Modifiers}, asyncCtrl={GetAsyncKeyState(0x11)}, asyncShift={GetAsyncKeyState(0x10)}");
        bool wheel=await core.ExecuteScriptAsync("window.scrollY>0")=="true";
        Console.WriteLine((wheel?"PASS ":"UNACCEPTED ")+"real mouse wheel scrolls custom document");
        await core.ExecuteScriptAsync("document.querySelector('#input-check-spacer').remove();document.querySelector('#input-check-next').remove();window.scrollTo(0,0)");
        bool drag=false;
        if(complex)
        {
            string before=await core.ExecuteScriptAsync("cards.firstElementChild.textContent");
            var boxes=JsonSerializer.Deserialize<double[][]>(await core.ExecuteScriptAsync("[cards.firstElementChild,cards.lastElementChild].map(e=>{let r=e.getBoundingClientRect();return[r.x+r.width/2,r.y+r.height/2]})"))!;
            await Drag(browser,new Point(boxes[0][0],boxes[0][1]),new Point(boxes[1][0],boxes[1][1]),token);await Task.Delay(150,token);
            drag=await core.ExecuteScriptAsync("cards.firstElementChild.textContent")!=before;
            Console.WriteLine((drag?"PASS ":"UNACCEPTED ")+"real pointer drag reorders plugin-owned cards");
        }
        string color=await core.ExecuteScriptAsync("(window.lastContext??window.studioContext).colors.surface");
        app.Settings.PanelTheme=app.Settings.PanelTheme=="light"?"dark":"light";panel.Refresh();await Task.Delay(150,token);
        Check(await core.ExecuteScriptAsync("(window.lastContext??window.studioContext).colors.surface")!=color&&ReferenceEquals(browser,view.Browser),"theme updates context in the existing custom document");
        Check(await core.ExecuteScriptAsync("(window.lastContext??window.studioContext).reducedMotion")=="true","custom document receives reduced-motion preference");
        var focusWindow=new Window{Title="Renderer focus ownership check",Width=300,Height=160,Content=new System.Windows.Controls.TextBox()};focusWindow.Show();focusWindow.Activate();
        await Task.Delay(200,token);
        Check(await core.ExecuteScriptAsync("(window.lastContext??window.studioContext).focused")=="false","native controller focus loss updates the public context");
        focusWindow.Close();await AcquireKeyboard(panel,token);await core.ExecuteScriptAsync("inputCheck.focus()");await Task.Delay(200,token);
        Check(await core.ExecuteScriptAsync("(window.lastContext??window.studioContext).focused")=="true","native controller focus return updates the public context");
        OwnForeground(panel);Key(0x1B,true);Key(0x1B,false);await Until(()=>!panel.Expanded,token);
        app.ShowExternalPage("example.studio.page",null);await Until(()=>view.Ready&&!core.IsSuspended,token);await Task.Delay(100,token);
        Check(await core.ExecuteScriptAsync("window.escapeEvents")=="0","Escape belongs exclusively to the host and reattach retains the document");
        File.WriteAllText(Path.Combine(output,"native-input-result.json"),JsonSerializer.Serialize(new{nativeTyping=true,tab,copy,wheel,drag,ime,dpi=Dpi(panel),theme=true,reducedMotion=true,escape=true,keyboardLayouts=layouts.Select(x=>x.ToInt64().ToString("X"))},new JsonSerializerOptions{WriteIndented=true}));
        if(!tab||!copy||!wheel||complex&&!drag||ime!="passed")throw new InvalidOperationException("Native input matrix contains unaccepted cases; see native-input-result.json.");
    }
    [DllImport("user32.dll")]private static extern int GetKeyboardLayoutList(int count,[Out]nint[]? layouts);
    [DllImport("user32.dll")]private static extern nint ActivateKeyboardLayout(nint layout,uint flags);
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]private static extern nint GetKeyboardLayout(uint thread);
}
