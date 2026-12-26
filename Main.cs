using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Windows.Devices.Enumeration;
using System.Xml.Serialization;
using System.Collections.Generic;
using System.Reflection;
[assembly:AssemblyTitle("拾光 · 自动亮度")]
[assembly:AssemblyVersion("1.3.0.0")]

public class Prefs {
    public bool UseF2=true;
    public int Mode=0, Seconds=300, Low=12, High=85, Offset=0;
    public bool Pause, OnUnlock=true, Battery=false;
    public string Camera="auto";
    public int[] Points=new int[]{-1,-1,-1,-1,-1,-1,-1,-1,-1};
    public int[] Values=new int[]{-1,-1,-1,-1,-1,-1,-1,-1,-1};
    public bool WantsUnlock {get{return !Pause&&(Mode==0||(Mode==1&&OnUnlock));}}
    public bool WantsTimer {get{return !Pause&&Mode==1;}}
    public int Target(int x){
        // User limits are safety bounds, not observations at black and white.
        int left=-1,right=256,a=0,b=0;
        for(int i=0;i<Points.Length;i++){
            int z=Points[i];if(z<0)continue;
            if(z<=x&&z>=left){left=z;a=Values[i];}
            if(z>=x&&z<=right){right=z;b=Values[i];}
        }
        double estimate;
        if(left<0&&right>255)estimate=Low+(High-Low)*Math.Pow(x/255.0,1.65);
        else if(left==right)estimate=a;
        else if(right>255)estimate=a+Math.Min(10,Math.Max(0,x-left-12)*0.14);
        else if(left<0)estimate=b-Math.Min(20,Math.Max(0,right-x-12)*0.18);
        else{
            double t=(x-left)/(double)(right-left);
            estimate=a+(b-a)*t*t*(3-2*t);
        }
        return Math.Max(Low,Math.Min(High,(int)Math.Round(estimate)+Offset));
    }
    public void Learn(int x,int level){
        int slot=x/30;Points[slot]=x;Values[slot]=level-Offset;
        for(int i=0;i<9;i++)if(Points[i]>=0){
            if(i<slot)Values[i]=Math.Min(Values[i],Values[slot]);
            if(i>slot)Values[i]=Math.Max(Values[i],Values[slot]);
        }
    }
}
class Schedule {
    internal DateTime Once=DateTime.MaxValue,Tick=DateTime.MaxValue,Hold;
    internal bool Locked,Off,Sleeping;
    internal bool Blocked {get{return Locked||Off||Sleeping;}}
    internal void Reset(Prefs p,DateTime now){
        Once=DateTime.MaxValue;Tick=!Blocked&&p.WantsTimer?now.AddSeconds(p.Seconds):DateTime.MaxValue;
    }
    internal void Unlock(Prefs p,DateTime now){
        if(!Locked)return;
        Locked=false;Sleeping=false;Off=false;Hold=DateTime.MinValue;Reset(p,now);
        if(p.WantsUnlock)Once=now.AddSeconds(5);
    }
    internal int Due(Prefs p,DateTime now){
        if(Blocked||p.Pause)return 0;
        if(now>=Once&&p.WantsUnlock){Reset(p,now);return 1;}
        if(now>=Tick&&p.WantsTimer&&now>=Hold){Reset(p,now);return 2;}
        return 0;
    }
}
class Light {
    static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Shiguang","settings.xml");
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Exe {get{return Assembly.GetExecutingAssembly().Location;}}
    static EventWaitHandle signal;
    [STAThread] public static int Main(string[] args){
        if(args.Length>0&&(args[0]=="--check"||args[0]=="--sample")){Capture.Main(args);return 0;}
        #if CHECKS
        if(args.Contains("--test"))return Test();
        if(args.Contains("--smoke"))return Smoke();
#endif
        bool first;
        using(var mutex=new Mutex(true,@"Local\Shiguang.AutoLight.1",out first)){
            signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Shiguang.AutoLight.Show.1");
            if(!first){signal.Set();return 0;}
            try{
                var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                var l=new Light();l.Init(args.Contains("--tray"));app.Run();GC.KeepAlive(l);
            }catch(Exception ex){MessageBox.Show(ex.GetBaseException().Message,"拾光");return 1;}
        }
        return 0;
    }
    static Window Load(){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Panel.xaml"))return (Window)XamlReader.Load(stream);
    }
    Window w;
    T C<T>(string n)where T:class{return (T)w.FindName(n);}
    Button Btn(string n){return C<Button>(n);}
    void Txt(string n,string s){C<TextBlock>(n).Text=s;}
    bool Check(string n){return C<System.Windows.Controls.Primitives.ToggleButton>(n).IsChecked==true;}
    void Check(string n,bool v){C<System.Windows.Controls.Primitives.ToggleButton>(n).IsChecked=v;}
    Prefs p=new Prefs();Schedule plan=new Schedule();
    Forms.NotifyIcon tray;Forms.ToolStripMenuItem pauseMenu;
    readonly int[] intervals={30,60,120,300,600,900,1800,3600};
    List<string> keys=new List<string>{"auto"};
    bool loading=true,busy,quit,registered;int reading=-1,previous=-1,lastSet=-1,version;
    DateTime measured;Process child;DispatcherTimer alarm=new DispatcherTimer();
    IntPtr hwnd,power;
    const int F2Id=0x5312;
    bool bound;
    [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32.dll",SetLastError=true)]static extern bool UnregisterHotKey(IntPtr h,int id);
    void BindF2(bool enable){
        if(enable&&!bound)bound=RegisterHotKey(hwnd,F2Id,0x4000,0x71);
        else if(!enable&&bound&&UnregisterHotKey(hwnd,F2Id))bound=false;
        Check("UseF2",bound);
        Txt("KeyInfo",bound!=enable?(enable?"注册失败，请检查 F2 是否被占用":"释放失败，请退出后重试"):
            (bound?"全局生效，会占用文件重命名键":"已关闭，F2 可供其他程序使用"));
    }
    [DllImport("wtsapi32.dll")]static extern bool WTSRegisterSessionNotification(IntPtr handle,int flags);
    [DllImport("wtsapi32.dll")]static extern bool WTSUnRegisterSessionNotification(IntPtr handle);
    [DllImport("user32.dll")]static extern IntPtr RegisterPowerSettingNotification(IntPtr h,ref Guid g,int flags);
    [DllImport("user32.dll")]static extern bool UnregisterPowerSettingNotification(IntPtr h);
    void Init(bool hidden){
        w=Load();w.MaxHeight=SystemParameters.WorkArea.Height-8;w.Height=Math.Min(w.Height,w.MaxHeight);
        var icon=System.Drawing.Icon.ExtractAssociatedIcon(Exe);
        w.Icon=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        hwnd=new WindowInteropHelper(w).EnsureHandle();HwndSource.FromHwnd(hwnd).AddHook(Hook);
        registered=WTSRegisterSessionNotification(hwnd,0);
        var g=new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
        power=RegisterPowerSettingNotification(hwnd,ref g,0);
        plan.Locked=!Desktop.Ready();
#if !CHECKS
        try{if(File.Exists(FileName))using(var f=File.OpenRead(FileName))p=(Prefs)new XmlSerializer(typeof(Prefs)).Deserialize(f);}
        catch{p=new Prefs{Pause=true};Txt("SaveInfo","设置损坏，已暂停。请检查设置后再开启。");}
#endif
        if(p.Mode<0||p.Mode>2||!intervals.Contains(p.Seconds)||p.Low<1||p.High>100||p.Low+5>p.High||p.Points==null||p.Values==null||p.Points.Length!=9||p.Values.Length!=9||String.IsNullOrEmpty(p.Camera)){
            p=new Prefs{Pause=true};Txt("SaveInfo","设置无效，已暂停。请检查设置后再开启。");
        }
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开拾光",null,(s,e)=>Show());
        menu.Items.Add("测光并调节",null,(s,e)=>Sample(0));
        pauseMenu=new Forms.ToolStripMenuItem();pauseMenu.Click+=(s,e)=>Pause();menu.Items.Add(pauseMenu);
        menu.Items.Add("退出",null,(s,e)=>Exit());
        tray=new Forms.NotifyIcon{Icon=icon,Text="拾光",ContextMenuStrip=menu,Visible=true};
        tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)Show();};
        w.Closing+=(s,e)=>{if(!quit){e.Cancel=true;w.Hide();}};
        w.StateChanged+=(s,e)=>{if(w.WindowState==WindowState.Minimized)w.Hide();};
        Application.Current.SessionEnding+=(s,e)=>{quit=true;if(bound)UnregisterHotKey(hwnd,F2Id);Stop();tray.Dispose();};
        ThreadPool.RegisterWaitForSingleObject(signal,(o,t)=>w.Dispatcher.BeginInvoke(new Action(Show)),null,-1,false);
        Check(new[]{"Unlock","Periodic","Manual"}[p.Mode],true);
        Check("OnUnlock",p.OnUnlock);Check("Battery",p.Battery);
        try{using(var k=Registry.CurrentUser.OpenSubKey(RunKey))Check("Startup",k!=null&&(string)k.GetValue("Shiguang")==Command);}catch{}
        var combo=C<ComboBox>("Interval");
        foreach(var i in intervals)combo.Items.Add(i<60?"30 秒":i/60+" 分钟");
        combo.SelectedIndex=Array.IndexOf(intervals,p.Seconds);
        C<ComboBox>("Device").Items.Add("自动选择（优先 HD Webcam）");C<ComboBox>("Device").SelectedIndex=0;
        Sliders();
        foreach(string n in new[]{"Unlock","Periodic","Manual"})C<RadioButton>(n).Checked+=(s,e)=>Change();
        foreach(string n in new[]{"OnUnlock","Battery"})C<CheckBox>(n).Click+=(s,e)=>Change();
        C<CheckBox>("Startup").Click+=(s,e)=>{
            try{using(var k=Registry.CurrentUser.CreateSubKey(RunKey)){if(Check("Startup"))k.SetValue("Shiguang",Command);else k.DeleteValue("Shiguang",false);}}
            catch{Check("Startup",!Check("Startup"));Status("无法更新 Windows 登录启动项");}
        };
        combo.SelectionChanged+=(s,e)=>Change();
        foreach(string n in new[]{"Low","High","Offset"})C<Slider>(n).ValueChanged+=(s,e)=>{
            if(loading)return;
            p.Low=(int)C<Slider>("Low").Value;p.High=(int)C<Slider>("High").Value;p.Offset=(int)C<Slider>("Offset").Value;
            if(p.High<p.Low+5){if(s==C<Slider>("Low"))p.High=p.Low+5;else p.Low=p.High-5;}
            Sliders();Save();Render();
        };
        Btn("Pause").Click+=(s,e)=>Pause();Btn("Apply").Click+=(s,e)=>Sample(0);Btn("Preview").Click+=(s,e)=>Sample(3);
        Btn("Undo").Click+=async(s,e)=>{if(busy||previous<0||!Safe())return;int old=previous;SetBusy(true);try{await Adjust(old,version,true);}catch(Exception ex){Status(Failure("撤销亮度调节",ex));}finally{SetBusy(false);Refresh();}};
        Btn("Learn").Click+=(s,e)=>{
            if(!Fresh()||busy){Status("请先重新测光，再记住亮度");Render();return;}
            try{int b=PanelLight.Get();Txt("Current",b+"%");if(b<p.Low||b>p.High){Status("当前亮度超出设置范围，请先调整上下限");return;}
                p.Learn(reading,b);lastSet=b;plan.Hold=DateTime.MinValue;Save();Render();Status("已记住读数 "+reading+" 对应的亮度 "+b+"%");Refresh();}
            catch{Status("读取内屏亮度失败");}
        };
        Btn("Reset").Click+=(s,e)=>{var d=new Prefs();p.Points=d.Points;p.Values=d.Values;p.Low=d.Low;p.High=d.High;p.Offset=0;Sliders();Save();Render();Status("已清除校准并恢复默认曲线");};
        loading=false;
        BindF2(p.UseF2);
        C<CheckBox>("UseF2").Click+=(s,e)=>{
            BindF2(Check("UseF2"));p.UseF2=bound;Save();
        };
        Status("尚未测光。可先点「只测光」，不会改变亮度。");
        alarm.Tick+=(s,e)=>{alarm.Stop();int reason=plan.Due(p,DateTime.Now);if(reason!=0)Sample(reason);Arm();};
        plan.Reset(p,DateTime.Now);Render();Arm();Devices();
        w.Activated+=(s,e)=>{if(!busy){Refresh();Render();}};
        if(!hidden||!registered||(p.UseF2&&!bound))Show();
    }
    string Command {get{return "\""+Exe+"\" --tray";}}
    async void Devices(){
        var box=C<ComboBox>("Device");
        box.IsEnabled=false;
        try{
            var devices=await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            foreach(var d in devices){keys.Add(Capture.Key(d.Id));box.Items.Add(d.Name);}
        }catch{}
        if(!keys.Contains(p.Camera)){keys.Add(p.Camera);box.Items.Add("上次选择的设备未连接");}
        box.SelectedIndex=keys.IndexOf(p.Camera);
        box.SelectionChanged+=(s,e)=>{if(box.SelectedIndex<0)return;p.Camera=keys[box.SelectedIndex];reading=-1;Change();};
        box.IsEnabled=!busy;
    }
    void Sliders(){
        bool old=loading;loading=true;
        C<Slider>("Low").Value=p.Low;C<Slider>("High").Value=p.High;C<Slider>("Offset").Value=p.Offset;loading=old;
    }
    void Save(){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            using(var f=File.Create(FileName+".tmp"))new XmlSerializer(typeof(Prefs)).Serialize(f,p);
            if(File.Exists(FileName))File.Replace(FileName+".tmp",FileName,null);else File.Move(FileName+".tmp",FileName);
            Txt("SaveInfo","设置已保存在本机");
        }catch{Txt("SaveInfo","无法写入设置，当前更改只在本次运行有效");}
    }
    void Pause(){p.Pause=!p.Pause;Change();}
    void Change(){
        if(loading)return;
        Stop();
        p.Mode=Check("Unlock")?0:Check("Periodic")?1:2;p.Seconds=intervals[C<ComboBox>("Interval").SelectedIndex];
        p.OnUnlock=Check("OnUnlock");p.Battery=Check("Battery");
        plan.Reset(p,DateTime.Now);Save();Render();Arm();
    }
    void Render(){
        Txt("Lo",p.Low+"%");Txt("Hi",p.High+"%");Txt("Off",p.Offset.ToString("+0;-0;0"));
        Txt("Reading",reading<0?"—":reading.ToString());Txt("Target",reading<0?"—":p.Target(reading)+"%");
        var anchors=Enumerable.Range(0,9).Where(i=>p.Points[i]>=0).Select(i=>p.Points[i]+" → "+p.Target(p.Points[i])+"%").ToArray();
        Txt("Cal",anchors.Length==0?"先点「只测光」，5 分钟内调到舒服的亮度，再点「记住当前亮度」。":"已校准　"+String.Join("　·　",anchors)+"\n高于校准范围时，最多比最亮的校准点增加 10 个百分点。");
        Txt("Explain",new[]{"每次解锁 5 秒后测一次。启动和唤醒不触发，失败不重试。","首次测光在一个间隔后。检测到手动调整时，定时采集暂停 20 分钟。","只在你手动触发测光时使用摄像头。"}[p.Mode]);
        C<StackPanel>("Timing").Visibility=p.Mode==1?Visibility.Visible:Visibility.Collapsed;
        C<CheckBox>("Battery").IsEnabled=p.Mode==1;
        pauseMenu.Text=p.Pause?"恢复自动调节":"暂停自动调节";Btn("Pause").Content=pauseMenu.Text;
        tray.Text="拾光 · "+(p.Pause?"已暂停":new[]{"仅解锁一次","定时采集","仅手动"}[p.Mode]);
        Btn("Learn").IsEnabled=Fresh()&&!busy;Btn("Undo").IsEnabled=previous>=0&&!busy;
    }
    void Status(string text){Txt("Status",DateTime.Now.ToString("HH:mm:ss")+"  "+text);}
    bool Fresh(){return reading>=0&&(DateTime.Now-measured).TotalMinutes<5;}
    void Arm(){
        alarm.Stop();
        var t=plan.Tick>plan.Hold?plan.Tick:plan.Hold;
        if(plan.Once<t)t=plan.Once;
        if(t!=DateTime.MaxValue&&!quit){
            alarm.Interval=TimeSpan.FromMilliseconds(Math.Max(100,Math.Min(3600000,(t-DateTime.Now).TotalMilliseconds)));
            alarm.Start();
        }
        Txt("Next",!registered&&p.WantsUnlock?"无法监听解锁，请退出后重开程序":p.Pause?"自动调节已暂停":plan.Blocked?"屏幕关闭或会话锁定":plan.Once!=DateTime.MaxValue?"等待解锁后的单次测光":p.Mode==0?"等待下一次解锁 · 无定时采集":p.Mode==2?"仅手动 · 无自动采集":(plan.Hold>plan.Tick?"手动保护至 ":"下次定时检查 ")+t.ToString("HH:mm:ss"));
    }
    void Show(){w.Show();w.WindowState=WindowState.Normal;w.Activate();Render();Arm();}
    async void Refresh(){try{var n=await Task.Run(()=>PanelLight.Get());Txt("Current",n+"%");}catch{Txt("Current","—");}}
    void Exit(){quit=true;if(bound)UnregisterHotKey(hwnd,F2Id);Stop();alarm.Stop();tray.Dispose();if(registered)WTSUnRegisterSessionNotification(hwnd);if(power!=IntPtr.Zero)UnregisterPowerSettingNotification(power);Application.Current.Shutdown();}
    bool Safe(){return !quit&&!plan.Blocked&&Desktop.Ready();}
    void Stop(){version++;try{if(child!=null&&!child.HasExited)child.Kill();}catch{}if(busy)Status("本次操作已取消");}
    IntPtr Hook(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if(loading||quit)return IntPtr.Zero;
        if(msg==0x312&&wp.ToInt64()==F2Id&&bound){
            handled=true;
            if(!busy&&Safe()){
                if(plan.Once!=DateTime.MaxValue){plan.Reset(p,DateTime.Now);Arm();}
                Sample(0);
            }
            return IntPtr.Zero;
        }
        if(msg!=0x2b1&&msg!=0x218)return IntPtr.Zero;
        int code=unchecked((int)wp.ToInt64());var now=DateTime.Now;
        if(msg==0x2b1){
            if(code==7||code==2||code==4){plan.Locked=true;Stop();plan.Reset(p,now);}
            if(code==8){plan.Unlock(p,now);lastSet=-1;}
            if(code==1&&Desktop.Ready()&&!plan.Locked&&plan.Once==DateTime.MaxValue)plan.Reset(p,now);
            Arm();
        }
        if(msg==0x218){
            if(code==4){plan.Sleeping=true;Stop();plan.Reset(p,now);}
            if(code==18||code==7){plan.Sleeping=false;if(plan.Once==DateTime.MaxValue)plan.Reset(p,now);}
            if(code==0x8013&&lp!=IntPtr.Zero&&Marshal.ReadInt32(lp,16)==4){
                bool off=Marshal.ReadInt32(lp,20)!=1;
                if(plan.Off!=off){plan.Off=off;if(off)Stop();plan.Reset(p,now);}
            }
            Arm();
        }
        return IntPtr.Zero;
    }
    void SetBusy(bool value){
        busy=value;foreach(string n in new[]{"Apply","Preview","Reset"})Btn(n).IsEnabled=!busy;
        C<ComboBox>("Device").IsEnabled=!busy;Render();
    }
    static string Error(string s){
        switch(s){
            case "DENIED":return "摄像头访问受限，请检查 Windows 相机隐私设置";
            case "MISSING":return "找不到所选摄像头，请检查设备";
            case "DARK":return "画面接近全黑，请检查遮挡或隐私开关";
            case "BRIGHT":return "画面过亮，已保留原亮度。请避开直射镜头的光源。";
            case "UNSTABLE":return "测光波动较大，已保留原亮度。请保持镜头稳定。";
            case "LOCK":return "当前桌面不可用，已跳过";
            case "TIME":return "测光超时，已停止采集";
            case "EMPTY":case "FORMAT":return "未能取得有效画面，请检查相机或驱动";
            default:return "摄像头忙或无法读取，已跳过 "+s;
        }
    }
    static string Failure(string stage,Exception e){
        return stage+"失败（0x"+e.GetBaseException().HResult.ToString("X8")+"）";
    }
    async void Sample(int reason){
        if(busy||!Safe())return;
        if(reason==2&&p.Battery&&Forms.SystemInformation.PowerStatus.PowerLineStatus==Forms.PowerLineStatus.Offline){Status("电池供电，跳过定时采集");return;}
        SetBusy(true);int v=version;string stage="读取内屏亮度";
        try{
            int before=await Task.Run(()=>PanelLight.Get());
            if(v!=version||!Safe())return;
            Txt("Current",before+"%");
            if(reason==2&&lastSet>=0&&Math.Abs(before-lastSet)>=2){
                lastSet=before;plan.Hold=DateTime.Now.AddMinutes(20);Status("检测到手动调节，暂缓定时测光");return;
            }
            stage="启动摄像头测光";reading=-1;Render();Status("正在等待画面亮度稳定…");
            var info=new ProcessStartInfo(Exe,"--sample "+p.Camera){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8};
            string result;
            using(var proc=Process.Start(info)){
                child=proc;
                result=await Task.Run(()=>{if(!proc.WaitForExit(14500)){proc.Kill();return "TIME";}return proc.ExitCode==10?"TIME":proc.StandardOutput.ReadToEnd().Trim();});
                child=null;
            }
            if(v!=version||!Safe())return;
            if(!result.StartsWith("OK ")){Status(Error(result));return;}
            reading=int.Parse(result.Split(' ')[1]);measured=DateTime.Now;Render();
            if(reason==3){Status("测光完成，屏幕亮度未变");return;}
            stage="复查内屏亮度";
            int current=await Task.Run(()=>PanelLight.Get());
            if(v!=version||!Safe())return;
            if(current!=before){lastSet=current;plan.Hold=DateTime.Now.AddMinutes(20);Status("测光期间亮度已改变，本次保留你的设置");return;}
            int target=p.Target(reading);
            if(reason!=0&&Math.Abs(target-before)<4&&before>=p.Low&&before<=p.High){lastSet=before;Status("亮度变化小于 4 个百分点，保持不变");return;}
            stage="调节内屏亮度";
            await Adjust(target,v,false);
        }catch(Exception ex){if(v==version)Status(Failure(stage,ex));}
        finally{child=null;SetBusy(false);Refresh();Arm();}
    }
    async Task Adjust(int goal,int v,bool undo){
        int start=await Task.Run(()=>PanelLight.Get());
        if(v!=version||!Safe())return;
        if(start==goal){if(undo)previous=-1;lastSet=start;Status("已是目标亮度");return;}
        Status((undo?"正在撤销调节":"正在调节内屏亮度")+"  "+start+"% → "+goal+"%");
        if(!undo){previous=start;plan.Hold=DateTime.MinValue;}
        int steps=Math.Min(12,Math.Abs(goal-start));
        for(int j=1;j<=steps;j++){
            if(v!=version||!Safe())return;
            int b=start+(goal-start)*j/steps;
            await Task.Run(()=>PanelLight.Set(b));await Task.Delay(65);
        }
        for(int i=0;i<4;i++){
            if(v!=version||!Safe())return;
            lastSet=await Task.Run(()=>PanelLight.Get());
            if(v!=version)return;
            Txt("Current",lastSet+"%");
            if(lastSet==goal)break;
            if(i<3)await Task.Delay(160);
        }
        if(v!=version)return;
        if(lastSet!=goal){
            if(!undo&&lastSet==start)previous=-1;
            Status("目标 "+goal+"%，内屏实际 "+lastSet+"%。系统未完全应用调节。");
            return;
        }
        if(undo){previous=-1;plan.Hold=DateTime.Now.AddMinutes(20);Arm();}
        Status((undo?"已撤销调节":"已调节内屏亮度")+"  "+start+"% → "+lastSet+"%");
    }
#if CHECKS
    static int Smoke(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var l=new Light();
        using(var o=new StreamWriter(Console.OpenStandardOutput())){
            o.AutoFlush=true;
            try{
                signal=new EventWaitHandle(false,EventResetMode.AutoReset);
                l.Init(true);
                l.alarm.Stop();
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1300)};
                timer.Tick+=async(s,e)=>{
                    timer.Stop();
                    o.WriteLine("WTS="+l.registered+" power="+(l.power!=IntPtr.Zero)+" desktop="+l.Safe()+" devices="+l.keys.Count+"-1");
                    l.Hook(l.hwnd,0x2b1,new IntPtr(7),IntPtr.Zero,ref l.quit);
                    l.Hook(l.hwnd,0x2b1,new IntPtr(8),IntPtr.Zero,ref l.quit);
                    o.WriteLine("unlock scheduled="+l.alarm.IsEnabled+" delay="+l.alarm.Interval.TotalSeconds);
                    await Task.Delay(5400);
                    for(int i=0;l.busy&&i<150;i++)await Task.Delay(100);
                    o.WriteLine("after unlock: reading="+l.reading+" brightness="+PanelLight.Fake+" alarm="+l.alarm.IsEnabled+" "+l.C<TextBlock>("Status").Text);
                    if(l.reading!=140||PanelLight.Fake!=l.p.Target(140)||l.alarm.IsEnabled)Environment.ExitCode=2;
                    l.Btn("Undo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for(int i=0;l.busy&&i<100;i++)await Task.Delay(100);
                    o.WriteLine("after undo: brightness="+PanelLight.Fake);
                    if(PanelLight.Fake!=31)Environment.ExitCode=3;
                    bool hit=false;
                    l.Hook(l.hwnd,0x312,new IntPtr(F2Id),IntPtr.Zero,ref hit);
                    for(int i=0;l.busy&&i<100;i++)await Task.Delay(100);
                    if(!hit||PanelLight.Fake!=l.p.Target(140))Environment.ExitCode=4;
                    o.WriteLine("F2 trigger="+hit+" simulated panel="+PanelLight.Fake);
                    l.BindF2(false);hit=false;
                    l.Hook(l.hwnd,0x312,new IntPtr(F2Id),IntPtr.Zero,ref hit);
                    if(hit||l.busy||l.bound)Environment.ExitCode=5;
                    o.WriteLine("Disabled F2 trigger="+hit);
                    l.BindF2(true);if(!l.bound)Environment.ExitCode=6;
                    l.Exit();
                };
                timer.Start();app.Run();o.WriteLine("Exit "+Environment.ExitCode);return Environment.ExitCode;
            }catch(Exception ex){o.WriteLine(ex);return 1;}
        }
    }
    static int Test(){
        int tests=0;
        Action<bool> ok=b=>{if(!b)throw new Exception("test "+tests);tests++;};
        var p=new Prefs();var s=new Schedule();DateTime n=DateTime.Now;
        s.Reset(p,n);ok(s.Due(p,n.AddDays(1))==0);
        s.Locked=true;s.Unlock(p,n);ok(s.Due(p,n.AddSeconds(4))==0);ok(s.Due(p,n.AddSeconds(5))==1);
        s.Unlock(p,n.AddSeconds(6));ok(s.Due(p,n.AddDays(2))==0);
        p.Mode=1;s.Reset(p,n);ok(s.Due(p,n.AddSeconds(299))==0);ok(s.Due(p,n.AddSeconds(300))==2);
        s.Hold=n.AddHours(1);ok(s.Due(p,n.AddMinutes(20))==0);
        p.Pause=true;s.Locked=true;s.Unlock(p,n);ok(s.Due(p,n.AddHours(3))==0);
        p.Pause=false;p.Mode=2;s.Locked=true;s.Unlock(p,n);ok(s.Due(p,n.AddDays(1))==0);
        p.Mode=1;p.OnUnlock=false;s.Locked=true;s.Unlock(p,n);ok(s.Due(p,n.AddSeconds(10))==0);
        s.Off=true;ok(s.Due(p,n.AddDays(1))==0);
        ok(p.Target(0)==12&&p.Target(255)==85);p.Learn(140,31);ok(p.Target(140)==31);
        for(int i=1;i<256;i++)ok(p.Target(i)>=p.Target(i-1));
        ok(Capture.Luma(Enumerable.Repeat((byte)140,40000).ToArray(),100,100)==140);
        var curve=new Prefs();
        curve.Learn(126,30);curve.Learn(163,45);
        ok(curve.Target(126)==30&&curve.Target(163)==45);
        ok(curve.Target(175)==45&&curve.Target(241)<=55);
        for(int i=1;i<=255;i++){
            ok(curve.Target(i)>=curve.Target(i-1)&&curve.Target(i)<=55);
            if(i>=126&&i<=175)ok(curve.Target(i)>=30&&curve.Target(i)<=45);
        }
        int level;
        ok(!Capture.Stable(new[]{163,163,164,163,164},out level));
        ok(Capture.Stable(new[]{241,163,164,163,164,163,163,162,164,163,163},out level)&&level==163);
        ok(!Capture.Stable(new[]{241,243,242,240,236,210,192,165,161,163,163},out level));
        ok(!Capture.Stable(new[]{140,141,142,143,144,145,146,147,148,149,150},out level));
        ok(Capture.Stable(Enumerable.Repeat(241,11).ToArray(),out level)&&Capture.Assess(level,0)=="BRIGHT");
        ok(Capture.Assess(150,6)=="BRIGHT"&&Capture.Assess(0,0)=="DARK");
        ok(Capture.Assess(163,0)=="OK");
        bool clipped;
        ok(Capture.Luma(Enumerable.Repeat((byte)255,40000).ToArray(),100,100,out clipped)==255&&clipped);
        var stream=new[]{241,241,240,238,212,193,175,164,163,163,163,163,162,163,164,163,163,163,163};
        ok(Capture.Stable(stream,out level)&&level==163&&curve.Target(level)==45);
        p.Mode=0;s=new Schedule{Locked=true};s.Unlock(p,n);s.Locked=true;s.Reset(p,n.AddSeconds(2));ok(s.Due(p,n.AddSeconds(8))==0);
        s.Unlock(p,n.AddSeconds(9));ok(s.Due(p,n.AddSeconds(14))==1);ok(s.Tick==DateTime.MaxValue&&s.Once==DateTime.MaxValue);
        p.Mode=1;p.OnUnlock=true;s.Locked=true;s.Unlock(p,n);ok(s.Due(p,n.AddSeconds(5))==1);ok(s.Due(p,n.AddSeconds(301))==0);ok(s.Due(p,n.AddSeconds(305))==2);
        var serializer=new XmlSerializer(typeof(Prefs));
        using(var ms=new MemoryStream()){serializer.Serialize(ms,p);ms.Position=0;var copy=(Prefs)serializer.Deserialize(ms);ok(copy.Points.Length==9&&copy.Target(140)==31);}
        var win=Load();ok(win.FindName("Device")!=null);
        var test=new Light{w=win,p=curve,tray=new Forms.NotifyIcon(),pauseMenu=new Forms.ToolStripMenuItem()};
        test.registered=true;test.reading=163;test.measured=DateTime.Now;test.previous=32;
        test.Check("Unlock",true);test.Check("UseF2",true);
        test.Txt("KeyInfo","全局生效，会占用文件重命名键");
        test.Sliders();test.Render();test.Arm();
        test.Txt("Current","45%");test.Txt("Status","09:42:15  已调节内屏亮度  32% → 45%");
        test.C<ComboBox>("Device").Items.Add("自动选择（优先 HD Webcam）");test.C<ComboBox>("Device").SelectedIndex=0;
        test.C<ComboBox>("Interval").Items.Add("5 分钟");test.C<ComboBox>("Interval").SelectedIndex=0;
        var root=(ScrollViewer)win.Content;root.Background=win.Background;win.Content=null;root.DataContext=null;
        root.Resources=win.Resources;root.SetValue(TextBlock.FontFamilyProperty,win.FontFamily);root.SetValue(TextBlock.FontSizeProperty,win.FontSize);
        root.Measure(new Size(532,770));root.Arrange(new Rect(0,0,532,770));root.UpdateLayout();
        var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(1064,1540,192,192,System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(root);var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using(var f=File.Create("layout.png"))enc.Save(f);
        using(var writer=new StreamWriter(Console.OpenStandardOutput()))writer.WriteLine("PASS "+tests);return 0;
    }
#endif
}
