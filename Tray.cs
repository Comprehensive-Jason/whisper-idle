using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal sealed class Tray : ApplicationContext {
    delegate IntPtr KeyProc(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetWindowsHookExW(int id,KeyProc cb,IntPtr mod,uint tid);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h,int code,IntPtr msg,IntPtr data);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandleW(IntPtr name);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
    readonly Target target;
    readonly NotifyIcon icon=new NotifyIcon();
    readonly Icon iconAwake, iconWait, iconPaused, iconOff;
    readonly IntPtr hAwake, hWait, hPaused, hOff;
    readonly Timer timer=new Timer {Interval=500};
    readonly Timer reloadTimer=new Timer {Interval=250};
    readonly Timer trialEnd=new Timer {Interval=90000};
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Cycle cycle=new Cycle();
    readonly Control dispatcher=new Control();
    readonly FileSystemWatcher watch;
    readonly FileSystemWatcher prefsWatch;
    readonly KeyProc key;
    readonly IntPtr hook;
    readonly long[] modHookDown=new long[11];
    HotkeyConfig hotkeys;
    int reloadRetries;
    bool enabled=true, trimOnPause=Settings.LoadTrim(Settings.Key), failed, closing;
    DateTime started;
    string status="";
    long Now {get{return clock.ElapsedMilliseconds;}}
    static Bitmap LoadLogoMask(string installDir){
        string p=Path.Combine(installDir,"icons","tray-icons","Ready.png");
        if(File.Exists(p)){
            try {
                using(var img=Image.FromFile(p)){
                    var copy=new Bitmap(img.Width,img.Height,PixelFormat.Format32bppArgb);
                    using(var g=Graphics.FromImage(copy))g.DrawImage(img,0,0,img.Width,img.Height);
                    return copy;
                }
            }catch{}
        }
        return null;
    }
    static Icon MakeBadge(Bitmap mask,Color fill,bool pauseBars,out IntPtr handle){
        const int sz=32;
        using(var bmp=new Bitmap(sz,sz,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(bmp)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            if(mask!=null){
                var cm=new ColorMatrix(new float[][]{
                    new float[]{0,0,0,0,0},
                    new float[]{0,0,0,0,0},
                    new float[]{0,0,0,0,0},
                    new float[]{0,0,0,1,0},
                    new float[]{fill.R/255f,fill.G/255f,fill.B/255f,0,1}
                });
                using(var ia=new ImageAttributes()){
                    ia.SetColorMatrix(cm,ColorMatrixFlag.Default,ColorAdjustType.Bitmap);
                    g.DrawImage(mask,new Rectangle(1,1,sz-2,sz-2),0,0,mask.Width,mask.Height,GraphicsUnit.Pixel,ia);
                }
            }else{
                using(var pen=new Pen(fill,5f){LineJoin=LineJoin.Round}){
                    g.DrawPolygon(pen,new PointF[]{new PointF(16f,4f),new PointF(28f,26f),new PointF(4f,26f)});
                }
            }
            if(pauseBars){
                using(var bg=new SolidBrush(Color.FromArgb(235,15,23,42)))g.FillEllipse(bg,15,15,16,16);
                using(var ring=new Pen(Color.FromArgb(240,255,255,255),1.5f))g.DrawEllipse(ring,16,16,14,14);
                using(var w=new SolidBrush(Color.White)){
                    g.FillRectangle(w,20,19,2,8);
                    g.FillRectangle(w,24,19,2,8);
                }
            }
            handle=bmp.GetHicon();
            return Icon.FromHandle(handle);
        }
    }
    static int ModSlot(int vk){
        switch(vk){
            case 0xA0: return 0;
            case 0xA1: return 1;
            case 0xA2: return 2;
            case 0xA3: return 3;
            case 0xA4: return 4;
            case 0xA5: return 5;
            case 0x5B: return 6;
            case 0x5C: return 7;
            case 0x10: return 8;
            case 0x11: return 9;
            case 0x12: return 10;
            default: return -1;
        }
    }
    bool SlotDown(int slot,int vk){
        if((GetAsyncKeyState(vk)&0x8000)!=0)return true;
        long at=modHookDown[slot];
        return at!=0 && (Now-(at-1))<500;
    }
    Mods ActiveModsExcluding(int vk){
        Mods m=Mods.None;
        if((vk!=0xA0 && SlotDown(0,0xA0)) || (vk!=0xA1 && SlotDown(1,0xA1)) || (vk!=0x10 && vk!=0xA0 && vk!=0xA1 && SlotDown(8,0x10)))m|=Mods.Shift;
        if((vk!=0xA2 && SlotDown(2,0xA2)) || (vk!=0xA3 && SlotDown(3,0xA3)) || (vk!=0x11 && vk!=0xA2 && vk!=0xA3 && SlotDown(9,0x11)))m|=Mods.Control;
        if((vk!=0xA4 && SlotDown(4,0xA4)) || (vk!=0xA5 && SlotDown(5,0xA5)) || (vk!=0x12 && vk!=0xA4 && vk!=0xA5 && SlotDown(10,0x12)))m|=Mods.Alt;
        if((vk!=0x5B && SlotDown(6,0x5B)) || (vk!=0x5C && SlotDown(7,0x5C)))m|=Mods.Meta;
        return m;
    }
    bool InApp(){
        uint id;
        return GetWindowThreadProcessId(GetForegroundWindow(),out id)==0 || target.Owns(id);
    }
    public Tray(Target t){
        target=t;
        hotkeys=HotkeyConfig.LoadFile(t.PreferencesPath);
        using(var mask=LoadLogoMask(t.InstallDir)){
            iconAwake=MakeBadge(mask,Color.FromArgb(52,211,153),false,out hAwake);
            iconWait=MakeBadge(mask,Color.FromArgb(251,191,36),false,out hWait);
            iconPaused=MakeBadge(mask,Color.FromArgb(96,165,250),true,out hPaused);
            iconOff=MakeBadge(mask,Color.FromArgb(156,163,175),false,out hOff);
        }
        dispatcher.CreateControl();
        key=OnKey;
        watch=new FileSystemWatcher(t.Root,"performance.json"){
            IncludeSubdirectories=true, SynchronizingObject=dispatcher,
            NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite
        };
        watch.Created+=History;
        watch.Changed+=History;
        watch.Renamed+=History;
        watch.Error+=delegate {Disable();};
        watch.EnableRaisingEvents=true;
        prefsWatch=new FileSystemWatcher(t.AppDataRoot,"preferences.json"){
            IncludeSubdirectories=false, SynchronizingObject=dispatcher,
            NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size
        };
        prefsWatch.Created+=PrefsChanged;
        prefsWatch.Changed+=PrefsChanged;
        prefsWatch.Renamed+=PrefsChanged;
        prefsWatch.Error+=delegate {ScheduleReload();};
        prefsWatch.EnableRaisingEvents=true;
        reloadTimer.Tick+=ReloadTick;
        var menu=new ContextMenuStrip();
        menu.Items.Add("Keep awake",null,delegate {Disable();});
        menu.Items.Add("Auto after next dictation",null,delegate {Disable();enabled=true;Refresh();});
        menu.Items.Add("Pause now (only if idle)",null,delegate {
            if(hotkeys.Error==null && !cycle.Held && !cycle.Waiting && !InApp() && !target.MicBusy() && !target.Gone){
                enabled=true; PauseAndTrim(); Refresh();
            }
        });
        var trimItem=new ToolStripMenuItem("Trim RAM when paused"){Checked=trimOnPause,CheckOnClick=true};
        trimItem.CheckedChanged+=delegate {
            trimOnPause=trimItem.Checked;
            if(!Settings.SaveTrim(Settings.Key,trimOnPause))
                icon.ShowBalloonTip(5000,"WhisperIdle","Could not save the trim setting. It applies until WhisperIdle exits.",ToolTipIcon.Warning);
        };
        menu.Items.Add(trimItem);
        menu.Items.Add("Wake and exit",null,delegate {ExitThread();});
        icon.ContextMenuStrip=menu;
        icon.MouseClick+=delegate(object o,MouseEventArgs e){if(e.Button==MouseButtons.Left)Disable();};
        hook=SetWindowsHookExW(13,key,GetModuleHandleW(IntPtr.Zero),0);
        if(hook==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
        SystemEvents.PowerModeChanged+=Power;
        SystemEvents.SessionSwitch+=Session;
        timer.Tick+=Tick;
        timer.Start();
        if(trace)Console.WriteLine(Now+" ms Hotkeys "+hotkeys.Summary());
        Refresh();
        icon.Visible=true;
    }
    void PrefsChanged(object sender,FileSystemEventArgs e){ScheduleReload();}
    void ScheduleReload(){
        if(closing)return;
        reloadRetries=3;
        reloadTimer.Stop();
        reloadTimer.Start();
    }
    void ReloadTick(object sender,EventArgs e){
        reloadTimer.Stop();
        if(closing)return;
        var loaded=HotkeyConfig.LoadFile(target.PreferencesPath);
        if(loaded.Error!=null && reloadRetries>0){
            reloadRetries--;
            reloadTimer.Start();
            return;
        }
        string prev=hotkeys.Summary();
        hotkeys=loaded;
        cycle.Cancel();
        if(!target.View.Wake())failed=true;
        if(trace && prev!=hotkeys.Summary())Console.WriteLine(Now+" ms Hotkeys "+hotkeys.Summary());
        Refresh();
    }
    void Power(object sender,PowerModeChangedEventArgs e){ResetLater();}
    void Session(object sender,SessionSwitchEventArgs e){ResetLater();}
    void ResetLater(){if(!closing)dispatcher.BeginInvoke(new Action(Disable));}
    void Disable(){
        if(closing)return;
        enabled=false;
        cycle.Cancel();
        if(!target.View.Wake())failed=true;
        Refresh();
    }
    IntPtr OnKey(int code,IntPtr message,IntPtr data){
        try {
            if(code==0){
                int vk=Marshal.ReadInt32(data);
                int m=message.ToInt32();
                bool down=m==256 || m==260;
                bool up=m==257 || m==261;
                int slot=ModSlot(vk);
                if(slot>=0){
                    if(down)modHookDown[slot]=Now+1;
                    else if(up)modHookDown[slot]=0;
                }
                if(enabled || target.View.Paused){
                    if(down){
                        if(hotkeys.CaresAboutDown(vk)){
                            Shortcut matched;
                            KeyAction action=hotkeys.MatchDown(vk,ActiveModsExcluding(vk),out matched);
                            if(action==KeyAction.PushToTalkDown){
                                if(!cycle.Held){
                                    bool wasPaused=target.View.Paused;
                                    if(!target.View.Wake())failed=true;
                                    started=DateTime.UtcNow;
                                    if(enabled)cycle.Down(false);
                                    if(trace && wasPaused)Console.WriteLine(Now+" ms Woke on PTT ("+matched.Raw+")");
                                }
                            }else if(action==KeyAction.WakeOnly){
                                bool wasPaused=target.View.Paused;
                                if(!target.View.Wake())failed=true;
                                cycle.Down(true);
                                if(trace)Console.WriteLine(Now+" ms Wake only ("+matched.Raw+(wasPaused?", from pause":"")+")");
                            }else if(action==KeyAction.Cancel){
                                if(cycle.Held || cycle.Waiting){
                                    cycle.Cancel();
                                    if(trace)Console.WriteLine(Now+" ms Cancelled ("+matched.Raw+")");
                                }
                            }
                        }
                    }else if(up && cycle.Held && hotkeys.IsPushToTalkUp(vk)){
                        cycle.Up(Now,GetClipboardSequenceNumber());
                    }
                }
            }
        }catch{failed=true;}
        return CallNextHookEx(IntPtr.Zero,code,message,data);
    }
    void History(object sender,FileSystemEventArgs e){
        if(closing || !cycle.Waiting)return;
        try {
            var report=new FileInfo(e.FullPath);
            var audio=new FileInfo(Path.Combine(report.DirectoryName,"Output.wav"));
            if(report.Exists && report.Length>0 && audio.Exists && audio.Length>0 &&
                audio.CreationTimeUtc>=started && report.LastWriteTimeUtc>=audio.CreationTimeUtc)
                cycle.Completed(Now);
        }catch(IOException){cycle.Cancel();}
    }
    void PauseAndTrim(){
        target.View.Pause();
        if(trimOnPause){
            bool trimmed=target.View.Trim();
            if(trace)Console.WriteLine(Now+" ms Working set trim "+(trimmed?"ok":"failed"));
        }
    }
    void Tick(object sender,EventArgs args){
        if(failed || target.Gone){ExitThread();return;}
        if(hotkeys.Error!=null){
            if(cycle.Held || cycle.Waiting)cycle.Cancel();
            if(target.View.Paused && !target.View.Wake())failed=true;
        }else{
            if(!hotkeys.CanAutoPause && (cycle.Held || cycle.Waiting))cycle.Cancel();
            if(target.View.Paused && (InApp() || target.MicBusy())){
                cycle.Cancel();
                if(!target.View.Wake())failed=true;
            }else if(enabled && hotkeys.CanAutoPause && cycle.Waiting){
                if(InApp()){
                    cycle.Cancel();
                }else if(cycle.Ready(Now,GetClipboardSequenceNumber(),target.MicBusy())){
                    PauseAndTrim();
                }
            }
        }
        Refresh();
    }
    void Refresh(){
        string next=!enabled?"Off, awake":
            hotkeys.Error!=null?"Hotkey config error, awake":
            !hotkeys.CanAutoPause?"PTT off, awake":
            target.View.Paused?"Renderer paused":
            cycle.Held?(hotkeys.PushToTalkLabel+" held"):
            cycle.Waiting?(cycle.History?(cycle.Paste?"Cooling down":"Waiting for clipboard"):"Waiting for history"):"Auto, awake";
        if(status==next)return;
        status=next;
        string tip="WhisperIdle | "+status;
        if(tip.Length>63)tip=tip.Substring(0,63);
        icon.Text=tip;
        icon.Icon=target.View.Paused?iconPaused:
            (!enabled || !hotkeys.CanAutoPause)?iconOff:
            (cycle.Held || cycle.Waiting)?iconWait:iconAwake;
        if(trace)Console.WriteLine(Now+" ms "+status);
    }
    protected override void ExitThreadCore(){
        if(!closing){
            closing=true;
            target.View.Wake();
            UnhookWindowsHookEx(hook);
            timer.Stop();
            reloadTimer.Stop();
            trialEnd.Stop();
            SystemEvents.PowerModeChanged-=Power;
            SystemEvents.SessionSwitch-=Session;
            watch.Dispose();
            prefsWatch.Dispose();
            reloadTimer.Dispose();
            icon.Visible=false;
            icon.Dispose();
            iconAwake.Dispose(); DestroyIcon(hAwake);
            iconWait.Dispose(); DestroyIcon(hWait);
            iconPaused.Dispose(); DestroyIcon(hPaused);
            iconOff.Dispose(); DestroyIcon(hOff);
            dispatcher.Dispose();
        }
        base.ExitThreadCore();
    }
    static Target AcquireTarget(int waitSeconds){
        if(waitSeconds<=0)return new Target();
        var sw=Stopwatch.StartNew();
        while(true){
            if(Process.GetProcessesByName("Superwhisper").Length==1){
                try{return new Target();}catch{}
            }
            if(sw.ElapsedMilliseconds>=(long)waitSeconds*1000)return null;
            System.Threading.Thread.Sleep(2000);
        }
    }
    static bool trace;
    [STAThread] public static int Main(string[] args){
        trace=args.Length>0 && args[0]=="--trial";
        int trialSeconds=90;
        int waitSeconds=0;
        if(trace && args.Length>1){
            int parsed;
            if(int.TryParse(args[1],out parsed) && parsed>=10 && parsed<=600)trialSeconds=parsed;
        }
        for(int i=0;i<args.Length;i++){
            if(args[i]=="--wait"){
                waitSeconds=120;
                int parsed;
                if(i+1<args.Length && int.TryParse(args[i+1],out parsed) && parsed>0 && parsed<=600)waitSeconds=parsed;
            }
        }
        if(args.Length>0 && args[0]=="--check"){
            try{
                var ct=new Target();
                using(ct.View){
                    var hk=HotkeyConfig.LoadFile(ct.PreferencesPath);
                    Console.WriteLine("Renderer "+ct.View.Id+", microphone veto "+ct.MicBusy()+", "+hk.Summary());
                    return hk.Error==null?0:1;
                }
            }catch(Exception ex){
                Console.Error.WriteLine(ex);
                return 1;
            }
        }
        bool first;
        using(var mutex=new System.Threading.Mutex(true,@"Local\WhisperIdle-20261226",out first)){
            if(!first)return 2;
            try{
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Application.EnableVisualStyles();
                var t=AcquireTarget(waitSeconds);
                if(t==null)return 0;
                using(t.View){
                    var tray=new Tray(t);
                    if(trace){
                        tray.trialEnd.Interval=trialSeconds*1000;
                        tray.trialEnd.Tick+=delegate{tray.ExitThread();};
                        tray.trialEnd.Start();
                    }
                    Application.Run(tray);
                }
                return 0;
            }catch(Exception ex){
                if(args.Length>0)Console.Error.WriteLine(ex);
                else MessageBox.Show(ex.Message,"WhisperIdle stopped");
                return 1;
            }
        }
    }
}