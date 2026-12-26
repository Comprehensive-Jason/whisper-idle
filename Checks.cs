using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
internal class Checks {
    static void Assert(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static Process Child(string args){
        return Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,args){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true});
    }
    static void CheckHotkeys(){
        var cfg=HotkeyConfig.FromJson(@"{
            ""p2t"": true,
            ""pushToTalkShortcut"": ""CapsLock"",
            ""toggleRecordingShortcut"": ""Shift+CapsLock"",
            ""modeSelectShortcut"": ""Control+Shift+KeyM"",
            ""cancelRecordingShortcut"": ""Escape"",
            ""clickToTalkShortcut"": """"
        }");
        Assert(cfg.Error==null && cfg.CanAutoPause && cfg.PushToTalkLabel=="CapsLock","preferences json parse");
        Assert(cfg.MatchDown(0x14,Mods.None)==KeyAction.PushToTalkDown,"capslock ptt down");
        Assert(cfg.IsPushToTalkUp(0x14) && !cfg.IsPushToTalkUp(0x1B),"capslock ptt release");
        Assert(cfg.MatchDown(0x14,Mods.Shift)==KeyAction.WakeOnly,"shift+capslock wake only");
        Assert(cfg.MatchDown(0x14,Mods.Control)==KeyAction.None,"unbound modifier ignored");
        Assert(cfg.MatchDown(0x4D,Mods.Control|Mods.Shift)==KeyAction.WakeOnly,"mode select wake only");
        Assert(cfg.MatchDown(0x1B,Mods.None)==KeyAction.Cancel,"escape cancels");
        Assert(!cfg.CaresAboutDown(0x41),"unrelated key fast-skipped");

        var chord=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""Control+Space""}");
        Assert(chord.CanAutoPause && chord.MatchDown(0x20,Mods.Control)==KeyAction.PushToTalkDown,"chord ptt down");
        Assert(chord.MatchDown(0x20,Mods.None)==KeyAction.None,"chord requires modifier");
        Assert(chord.IsPushToTalkUp(0x20) && chord.IsPushToTalkUp(0xA2) && chord.IsPushToTalkUp(0xA3),"chord release on key or mod");

        var sided=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""AltRight""}");
        Assert(sided.CanAutoPause && sided.MatchDown(0xA5,Mods.None)==KeyAction.PushToTalkDown,"sided modifier ptt");
        Assert(sided.MatchDown(0xA4,Mods.None)==KeyAction.None && sided.MatchDown(0xA5,Mods.Shift)==KeyAction.None,"sided modifier ignores other side or extra mod");
        Assert(sided.IsPushToTalkUp(0xA5) && !sided.IsPushToTalkUp(0xA4),"sided modifier release");

        var genericMod=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""Alt""}");
        Assert(genericMod.MatchDown(0xA4,Mods.None)==KeyAction.PushToTalkDown && genericMod.MatchDown(0xA5,Mods.None)==KeyAction.PushToTalkDown,"generic modifier matches either side");

        var modChord=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""Control+Alt""}");
        Assert(modChord.CanAutoPause && modChord.MatchDown(0xA4,Mods.Control)==KeyAction.PushToTalkDown && modChord.MatchDown(0xA2,Mods.Alt)==KeyAction.PushToTalkDown,"modifier-only chord both orders");
        Assert(modChord.IsPushToTalkUp(0xA2) && modChord.IsPushToTalkUp(0xA5),"modifier-only chord release");

        var disabled=HotkeyConfig.FromJson(@"{""p2t"":false,""pushToTalkShortcut"":""CapsLock"",""toggleRecordingShortcut"":""Shift+CapsLock""}");
        Assert(disabled.Error==null && !disabled.CanAutoPause && disabled.MatchDown(0x14,Mods.Shift)==KeyAction.WakeOnly,"p2t disabled stays awake");

        var sameKey=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""F8"",""toggleRecordingShortcut"":""F8""}");
        Assert(sameKey.MatchDown(0x77,Mods.None)==KeyAction.WakeOnly,"toggle beats ptt on duplicate");

        var unsupported=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""Mouse4""}");
        Assert(unsupported.Error!=null && !unsupported.CanAutoPause,"unsupported hotkey fails safe");

        var badJson=HotkeyConfig.FromJson("{not json");
        Assert(badJson.Error!=null && !badJson.CanAutoPause,"malformed json fails safe");

        string tmp=Path.Combine(Path.GetTempPath(),"whisperidle-prefs-"+Guid.NewGuid().ToString("N")+".json");
        try {
            File.WriteAllText(tmp,@"{""p2t"":true,""pushToTalkShortcut"":""F9""}");
            var loaded=HotkeyConfig.LoadFile(tmp);
            Assert(loaded.CanAutoPause && loaded.MatchDown(0x78,Mods.None)==KeyAction.PushToTalkDown,"load preferences from file");
        } finally { if(File.Exists(tmp))File.Delete(tmp); }
    }
    static void CheckSettings(){
        string sub=@"Software\WhisperIdleCheck"+Guid.NewGuid().ToString("N"), key=@"HKEY_CURRENT_USER\"+sub;
        try{
            Assert(Settings.LoadTrim(key),"trim defaults on");
            Assert(Settings.SaveTrim(key,false) && !Settings.LoadTrim(key),"trim off is remembered");
            Assert(Settings.SaveTrim(key,true) && Settings.LoadTrim(key),"trim on is remembered");
        }finally{Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(sub,false);}
    }
    static void Main(string[] args){
        if(args.Length>0 && args[0]=="worker"){
            byte[] buf=new byte[12*1024*1024];
            for(int i=0;i<buf.Length;i+=4096)buf[i]=(byte)(i&255);
            var t=Stopwatch.StartNew(); var beat=EventWaitHandle.OpenExisting(args[1]);
            while(t.ElapsedMilliseconds<15000){beat.Set();Thread.Sleep(20);}
            GC.KeepAlive(buf);
            return;
        }
        if(args.Length>0 && args[0]=="owner"){
            var worker=Process.GetProcessById(int.Parse(args[1]));
            if(worker.ProcessName!=Process.GetCurrentProcess().ProcessName)throw new Exception();
            var r=new Renderer(worker);
            r.Pause();
            Console.WriteLine("paused");
            Thread.Sleep(5000);
            return;
        }
        var c=new Cycle();
        CheckHotkeys();
        CheckSettings();
        c.Down(false);c.Down(false);c.Completed(5);
        Assert(c.Held && !c.Ready(60000,2,false),"held and repeat");
        c.Up(0,1);
        Assert(!c.Ready(100,2,false) && !c.Ready(12000,2,false),"clipboard alone");
        c.Completed(13000);
        Assert(!c.Ready(20000,2,false) && !c.Ready(22500,3,false) && !c.Ready(32000,3,false),"clipboard restoration resets grace");
        Assert(c.Ready(32500,3,false) && !c.Ready(36000,3,false),"one pause after both signals");
        c.Down(false);c.Up(0,1);c.Completed(1);
        Assert(!c.Ready(12000,1,false) && !c.Ready(90000,2,false) && !c.Waiting,"no clipboard or timeout");
        c.Down(false);c.Up(0,1);c.Completed(1);c.Ready(100,2,false);c.Down(false);
        Assert(!c.Ready(12000,2,false) && !c.History && !c.Paste,"new hold invalidates old evidence");
        c.Cancel();c.Down(true);c.Up(0,1);
        Assert(!c.Waiting,"toggle stays awake");
        c.Down(false);c.Up(0,1);c.Completed(1);c.Ready(100,2,false);
        Assert(!c.Ready(15000,2,true) && !c.Waiting,"unsafe cancels");
        string name="WhisperIdleCheck"+Guid.NewGuid().ToString("N");
        using(var beat=new EventWaitHandle(false,EventResetMode.AutoReset,name))
        using(var child=Child("worker "+name)){
            try{
                Assert(beat.WaitOne(3000),"initial heartbeat");
                using(var r=new Renderer(Process.GetProcessById(child.Id))){
                    for(int i=0;i<2;i++){
                        r.Pause();beat.Reset();
                        Assert(!beat.WaitOne(350),"paused worker");
                        if(i==0){
                            child.Refresh();
                            long beforeWs=child.WorkingSet64;
                            Assert(r.Trim(),"trim working set");
                            child.Refresh();
                            Assert(child.WorkingSet64<beforeWs/2,"working set dropped ("+(beforeWs/1048576)+"MB -> "+(child.WorkingSet64/1048576)+"MB)");
                        }
                        Assert(r.Wake(),"resume status");
                        Assert(beat.WaitOne(2000),"worker runs again");
                    }
                }
                using(var owner=Child("owner "+child.Id)){
                    Assert(owner.StandardOutput.ReadLine()=="paused","owner suspended worker");
                    beat.Reset();
                    Assert(!beat.WaitOne(350),"worker stationary");
                    owner.Kill();owner.WaitForExit();
                    Assert(beat.WaitOne(2000),"Windows releases pause on owner crash");
                }
            }finally{if(!child.HasExited)child.Kill();}
        }
    }
}