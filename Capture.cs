using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Enumeration;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Text;
using System.Management;

static class Desktop {
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(int flags,bool inherit,int access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h,int n,StringBuilder s,int len,out int needed);
    [DllImport("kernel32.dll")] static extern int WTSGetActiveConsoleSessionId();
    internal static bool Ready(){
        using(var process=Process.GetCurrentProcess())if(process.SessionId!=WTSGetActiveConsoleSessionId())return false;
        var h=OpenInputDesktop(0,false,1);
        if(h==IntPtr.Zero)return false;
        try {int n;var s=new StringBuilder(256);return GetUserObjectInformation(h,2,s,512,out n)&&s.ToString()=="Default";}
        finally {CloseDesktop(h);}
    }
}
static class PanelLight {
#if CHECKS
    public static int Fake=31;
#endif
    public static int Get(){
#if CHECKS
        if(Fake>=0)return Fake;
#endif
        using(var q=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightness WHERE Active=TRUE"))
        using(var list=q.Get())foreach(ManagementObject m in list)using(m)return Convert.ToInt32(m["CurrentBrightness"]);
        throw new Exception("未找到亮起的内屏");
    }
    public static void Set(int value){
#if CHECKS
        Fake=value;return;
#else
        using(var q=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
        using(var list=q.Get())foreach(ManagementObject m in list)using(m){
            using(var inputs=m.GetMethodParameters("WmiSetBrightness")){
                inputs["Timeout"]=(uint)0;inputs["Brightness"]=(byte)value;
                // Some ACPI providers apply the change but supply no output object.
                // Let WMI exceptions propagate. Adjust verifies the panel by reading it back.
                using(var output=m.InvokeMethod("WmiSetBrightness",inputs,null)){}
            }
            return;
        }
        throw new Exception("内屏不可用");
#endif
    }
}
static class Capture {
    internal static int Luma(byte[] pixels,int w,int h){
        bool clipped;
        return Luma(pixels,w,h,out clipped);
    }
    internal static int Luma(byte[] pixels,int w,int h,out bool clipped){
        int[] hist=new int[256];int count=0;
        for(int y=h/12;y<h-h/12;y+=Math.Max(1,h/96))
        for(int x=w/12;x<w-w/12;x+=Math.Max(1,w/128)){
            int i=(y*w+x)*4;
            int v=(pixels[i]*19+pixels[i+1]*183+pixels[i+2]*54)>>8;
            hist[v]++;count++;
        }
        clipped=hist.Skip(250).Sum()*2>=count;
        int skip=count/12,seen=0,total=0;
        for(int j=0;j<256;j++){
            total+=j*Math.Max(0,Math.Min(seen+hist[j],count-skip)-Math.Max(seen,skip));seen+=hist[j];
        }
        return total/(count-skip*2);
    }
    internal const int WindowSize=11;
    internal static bool Stable(System.Collections.Generic.IList<int> values,out int level){
        level=-1;
        if(values.Count<WindowSize)return false;
        var window=values.Skip(values.Count-WindowSize).ToArray();
        int first=window.Take(5).OrderBy(z=>z).ElementAt(2);
        int last=window.Skip(6).OrderBy(z=>z).ElementAt(2);
        Array.Sort(window);
        if(window[9]-window[1]>12||Math.Abs(first-last)>5)return false;
        level=window[5];
        return true;
    }
    internal static string Assess(int level,int clippedFrames){
        if(level<4)return "DARK";
        if(level>=235||clippedFrames>=6)return "BRIGHT";
        return "OK";
    }
    internal static string Key(string id){return Convert.ToBase64String(Encoding.UTF8.GetBytes(id));}
    static async Task<string> Run(string key,bool check){
        var devices=await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        var d=key=="auto"?devices.OrderByDescending(v=>v.Name=="HD Webcam").ThenBy(v=>v.Name.ToLowerInvariant().Contains("ir ")).FirstOrDefault():devices.FirstOrDefault(v=>Key(v.Id)==key);
        if(check)return "desktop="+Desktop.Ready()+" brightness="+PanelLight.Get()+" cameras="+String.Join(",",devices.Select(v=>v.Name));
        if(d==null)return "MISSING";
        if(!Desktop.Ready())return "LOCK";
        using(var cam=new MediaCapture()){
            var settings=new MediaCaptureInitializationSettings{VideoDeviceId=d.Id,StreamingCaptureMode=StreamingCaptureMode.Video,MemoryPreference=MediaCaptureMemoryPreference.Cpu,SharingMode=MediaCaptureSharingMode.ExclusiveControl};
            await cam.InitializeAsync(settings);
            var src=cam.FrameSources.Values.Where(v=>v.Info.SourceKind==MediaFrameSourceKind.Color && (v.Info.MediaStreamType==MediaStreamType.VideoRecord||v.Info.MediaStreamType==MediaStreamType.VideoPreview)).OrderByDescending(v=>v.Info.MediaStreamType==MediaStreamType.VideoRecord).FirstOrDefault();
            if(src==null)return "FORMAT";
            var fmt=src.SupportedFormats.Where(f=>f.VideoFormat!=null&&f.VideoFormat.Width>=320&&f.VideoFormat.Width<=800&&f.FrameRate.Numerator>=15*f.FrameRate.Denominator).OrderBy(f=>Math.Abs((int)f.VideoFormat.Width-640)).FirstOrDefault();
            if(fmt!=null)try{await src.SetFormatAsync(fmt);}catch{}
            using(var reader=await cam.CreateFrameReaderAsync(src)){
                if(await reader.StartAsync()!=MediaFrameReaderStartStatus.Success)return "BUSY";
                try{
                    var sw=Stopwatch.StartNew();var values=new System.Collections.Generic.List<int>();
                    var clipping=new System.Collections.Generic.Queue<bool>();
                    int level=-1;string quality="UNSTABLE";
                    byte[] bytes=null;
                    await Task.Delay(850);
                    while(sw.ElapsedMilliseconds<5100){
                        await Task.Delay(105);
                        if(!Desktop.Ready())return "LOCK";
                        using(var frame=reader.TryAcquireLatestFrame()){
                            if(frame==null||frame.VideoMediaFrame==null)continue;
                            using(var raw=frame.VideoMediaFrame.SoftwareBitmap){
                                if(raw==null)continue;
                                using(var img=SoftwareBitmap.Convert(raw,BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore)){
                                    int size=img.PixelWidth*img.PixelHeight*4;
                                    if(bytes==null||bytes.Length!=size)bytes=new byte[size];
                                    img.CopyToBuffer(bytes.AsBuffer());
                                    bool clipped;
                                    values.Add(Luma(bytes,img.PixelWidth,img.PixelHeight,out clipped));
                                    clipping.Enqueue(clipped);
                                    if(clipping.Count>WindowSize)clipping.Dequeue();
                                }
                            }
                        }
                        if(!Stable(values,out level)){quality="UNSTABLE";continue;}
                        quality=Assess(level,clipping.Count(c=>c));
                        if(quality=="OK")break;
                    }
                    if(values.Count<WindowSize)return "EMPTY";
                    if(quality!="OK")return quality;
                    return "OK "+level;
                }finally{reader.StopAsync().AsTask().Wait(1200);}
            }
        }
    }
    internal static string Execute(string key,bool check){
        try{return Task.Run(()=>Run(key,check)).GetAwaiter().GetResult();}
        catch(UnauthorizedAccessException){return "DENIED";}
        catch(Exception e){return "ERR "+e.HResult.ToString("X8");}
    }
    public static void Main(string[] a){
        var t=new Thread(()=>{Thread.Sleep(13000);Environment.Exit(10);});t.IsBackground=true;t.Start();
        #if CHECKS
        var result="OK 140 0 0";
#else
        var result=Execute(a.Length>1?a[1]:"auto",a[0]=="--check");
#endif
        using(var writer=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))writer.WriteLine(result);
    }
}
