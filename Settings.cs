using System;
using Microsoft.Win32;

// Per-user settings, kept in the registry so rebuilding or moving the exe never loses them.
internal static class Settings {
    public const string Key=@"HKEY_CURRENT_USER\Software\WhisperIdle";
    const string TrimName="TrimWhenPaused";
    public static bool LoadTrim(string key){
        try{
            object v=Registry.GetValue(key,TrimName,1);
            return !(v is int) || (int)v!=0;
        }catch{return true;}
    }
    public static bool SaveTrim(string key,bool on){
        try{
            Registry.SetValue(key,TrimName,on?1:0,RegistryValueKind.DWord);
            return true;
        }catch{return false;}
    }
}
