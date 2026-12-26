// Pure shortcut parsing and matching for Superwhisper preferences.json.
using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

[Flags]
internal enum Mods {
    None = 0,
    Shift = 1,
    Control = 2,
    Alt = 4,
    Meta = 8
}

internal enum KeyAction {
    None,
    PushToTalkDown,
    WakeOnly,
    Cancel
}

internal sealed class Shortcut {
    public readonly string Raw;
    public readonly Mods RequiredMods;
    public readonly int Key;
    public readonly bool GenericModKey;
    public readonly bool IsModChord;

    Shortcut(string raw, Mods requiredMods, int key, bool genericModKey, bool isModChord) {
        Raw = raw;
        RequiredMods = requiredMods;
        Key = key;
        GenericModKey = genericModKey;
        IsModChord = isModChord;
    }

    public static Mods ModForVk(int vk) {
        switch (vk) {
            case 0x10:
            case 0xA0:
            case 0xA1:
                return Mods.Shift;
            case 0x11:
            case 0xA2:
            case 0xA3:
                return Mods.Control;
            case 0x12:
            case 0xA4:
            case 0xA5:
                return Mods.Alt;
            case 0x5B:
            case 0x5C:
                return Mods.Meta;
            default:
                return Mods.None;
        }
    }

    public bool CaresAboutDown(int vk) {
        if (IsModChord) return (RequiredMods & ModForVk(vk)) != 0;
        return MatchesKey(vk);
    }

    public bool MatchesDown(int vk, Mods otherMods) {
        if (IsModChord) {
            Mods self = ModForVk(vk);
            return self != Mods.None && (RequiredMods & self) != 0 && (otherMods | self) == RequiredMods;
        }
        return MatchesKey(vk) && otherMods == RequiredMods;
    }

    public bool MatchesRelease(int vk) {
        if (IsModChord) return (RequiredMods & ModForVk(vk)) != 0;
        return MatchesKey(vk) || (RequiredMods != Mods.None && (RequiredMods & ModForVk(vk)) != 0);
    }

    bool MatchesKey(int vk) {
        if (GenericModKey) return ModForVk(vk) == ModForVk(Key);
        return vk == Key;
    }

    public static bool TryParse(string text, out Shortcut shortcut) {
        shortcut = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string raw = text.Trim();
        string[] parts = raw.Split('+');
        if (parts.Length == 0) return false;

        if (parts.Length == 1) {
            string tok = parts[0].Trim();
            if (tok.Length == 0) return false;
            int sidedVk;
            if (TryParseSidedMod(tok, out sidedVk)) {
                shortcut = new Shortcut(raw, Mods.None, sidedVk, false, false);
                return true;
            }
            Mods genericMod;
            int genericVk;
            if (TryParseGenericMod(tok, out genericMod, out genericVk)) {
                shortcut = new Shortcut(raw, Mods.None, genericVk, true, false);
                return true;
            }
            int keyVk;
            if (TryParseKey(tok, out keyVk)) {
                shortcut = new Shortcut(raw, Mods.None, keyVk, false, false);
                return true;
            }
            return false;
        }

        Mods mods = Mods.None;
        int modCount = 0;
        int mainKey = 0;
        for (int i = 0; i < parts.Length; i++) {
            string tok = parts[i].Trim();
            if (tok.Length == 0) return false;
            Mods m;
            int unusedVk;
            if (TryParseAnyMod(tok, out m, out unusedVk)) {
                if ((mods & m) != 0) return false;
                mods |= m;
                modCount++;
            } else {
                int vk;
                if (mainKey != 0 || !TryParseKey(tok, out vk)) return false;
                mainKey = vk;
            }
        }

        if (mainKey == 0) {
            if (modCount < 2) return false;
            shortcut = new Shortcut(raw, mods, 0, false, true);
            return true;
        }

        shortcut = new Shortcut(raw, mods, mainKey, false, false);
        return true;
    }

    static bool TryParseAnyMod(string tok, out Mods mod, out int vk) {
        if (TryParseGenericMod(tok, out mod, out vk)) return true;
        int sidedVk;
        if (TryParseSidedMod(tok, out sidedVk)) {
            mod = ModForVk(sidedVk);
            vk = sidedVk;
            return true;
        }
        mod = Mods.None;
        vk = 0;
        return false;
    }

    static bool TryParseSidedMod(string tok, out int vk) {
        switch (tok.ToLowerInvariant()) {
            case "shiftleft":
            case "lshift":
                vk = 0xA0; return true;
            case "shiftright":
            case "rshift":
                vk = 0xA1; return true;
            case "controlleft":
            case "ctrlleft":
            case "lcontrol":
            case "lctrl":
                vk = 0xA2; return true;
            case "controlright":
            case "ctrlright":
            case "rcontrol":
            case "rctrl":
                vk = 0xA3; return true;
            case "altleft":
            case "optionleft":
            case "lalt":
                vk = 0xA4; return true;
            case "altright":
            case "optionright":
            case "ralt":
            case "altgr":
                vk = 0xA5; return true;
            case "metaleft":
            case "osleft":
            case "superleft":
            case "winleft":
            case "lwin":
                vk = 0x5B; return true;
            case "metaright":
            case "osright":
            case "superright":
            case "winright":
            case "rwin":
                vk = 0x5C; return true;
            default:
                vk = 0; return false;
        }
    }

    static bool TryParseGenericMod(string tok, out Mods mod, out int vk) {
        switch (tok.ToLowerInvariant()) {
            case "shift":
                mod = Mods.Shift; vk = 0x10; return true;
            case "control":
            case "ctrl":
            case "commandorcontrol":
            case "cmdorctrl":
                mod = Mods.Control; vk = 0x11; return true;
            case "alt":
            case "option":
                mod = Mods.Alt; vk = 0x12; return true;
            case "meta":
            case "super":
            case "win":
            case "windows":
            case "command":
            case "cmd":
                mod = Mods.Meta; vk = 0x5B; return true;
            default:
                mod = Mods.None; vk = 0; return false;
        }
    }

    static bool TryParseKey(string tok, out int vk) {
        string lower = tok.ToLowerInvariant();
        if (lower.Length == 4 && lower.StartsWith("key")) {
            char c = lower[3];
            if (c >= 'a' && c <= 'z') { vk = 'A' + (c - 'a'); return true; }
        }
        if (lower.Length == 1) {
            char c = lower[0];
            if (c >= 'a' && c <= 'z') { vk = 'A' + (c - 'a'); return true; }
            if (c >= '0' && c <= '9') { vk = '0' + (c - '0'); return true; }
        }
        if (lower.Length == 6 && lower.StartsWith("digit")) {
            char c = lower[5];
            if (c >= '0' && c <= '9') { vk = '0' + (c - '0'); return true; }
        }
        if (lower.Length == 7 && lower.StartsWith("numpad")) {
            char c = lower[6];
            if (c >= '0' && c <= '9') { vk = 0x60 + (c - '0'); return true; }
        }
        if (lower.Length >= 2 && lower.Length <= 3 && lower[0] == 'f') {
            int n;
            if (int.TryParse(lower.Substring(1), out n) && n >= 1 && n <= 24) {
                vk = 0x6F + n;
                return true;
            }
        }
        switch (lower) {
            case "capslock": vk = 0x14; return true;
            case "space":
            case "spacebar": vk = 0x20; return true;
            case "tab": vk = 0x09; return true;
            case "enter":
            case "return":
            case "numpadenter": vk = 0x0D; return true;
            case "escape":
            case "esc": vk = 0x1B; return true;
            case "backspace": vk = 0x08; return true;
            case "delete":
            case "del": vk = 0x2E; return true;
            case "insert":
            case "ins": vk = 0x2D; return true;
            case "home": vk = 0x24; return true;
            case "end": vk = 0x23; return true;
            case "pageup": vk = 0x21; return true;
            case "pagedown": vk = 0x22; return true;
            case "arrowleft":
            case "left": vk = 0x25; return true;
            case "arrowup":
            case "up": vk = 0x26; return true;
            case "arrowright":
            case "right": vk = 0x27; return true;
            case "arrowdown":
            case "down": vk = 0x28; return true;
            case "numlock": vk = 0x90; return true;
            case "scrolllock": vk = 0x91; return true;
            case "pause": vk = 0x13; return true;
            case "printscreen": vk = 0x2C; return true;
            case "contextmenu": vk = 0x5D; return true;
            case "backquote":
            case "`": vk = 0xC0; return true;
            case "minus":
            case "-": vk = 0xBD; return true;
            case "equal":
            case "=": vk = 0xBB; return true;
            case "bracketleft":
            case "[": vk = 0xDB; return true;
            case "bracketright":
            case "]": vk = 0xDD; return true;
            case "backslash":
            case "\\": vk = 0xDC; return true;
            case "semicolon":
            case ";": vk = 0xBA; return true;
            case "quote":
            case "'": vk = 0xDE; return true;
            case "comma":
            case ",": vk = 0xBC; return true;
            case "period":
            case ".": vk = 0xBE; return true;
            case "slash":
            case "/": vk = 0xBF; return true;
            case "intlbackslash": vk = 0xE2; return true;
            case "numpadmultiply": vk = 0x6A; return true;
            case "numpadadd": vk = 0x6B; return true;
            case "numpadsubtract": vk = 0x6D; return true;
            case "numpaddecimal": vk = 0x6E; return true;
            case "numpaddivide": vk = 0x6F; return true;
            default: vk = 0; return false;
        }
    }
}

internal sealed class HotkeyConfig {
    public readonly Shortcut PushToTalk;
    public readonly Shortcut[] WakeOnly;
    public readonly Shortcut Cancel;
    public readonly bool PushToTalkEnabled;
    public readonly string Error;

    public bool CanAutoPause { get { return Error == null && PushToTalkEnabled && PushToTalk != null; } }
    public string PushToTalkLabel { get { return PushToTalk != null ? PushToTalk.Raw : "None"; } }

    HotkeyConfig(Shortcut ptt, Shortcut[] wakeOnly, Shortcut cancel, bool pttEnabled, string error) {
        PushToTalk = ptt;
        WakeOnly = wakeOnly ?? new Shortcut[0];
        Cancel = cancel;
        PushToTalkEnabled = pttEnabled;
        Error = error;
    }

    public static HotkeyConfig Failed(string error) {
        return new HotkeyConfig(null, new Shortcut[0], null, false, error);
    }

    public static HotkeyConfig LoadFile(string path) {
        try {
            if (!File.Exists(path)) return Failed("preferences.json not found");
            return FromJson(File.ReadAllText(path));
        } catch (Exception ex) {
            return Failed("Read failed: " + ex.Message);
        }
    }

    public static HotkeyConfig FromJson(string json) {
        try {
            var serializer = new JavaScriptSerializer();
            var map = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (map == null) return Failed("preferences.json is not an object");

            bool p2t = ReadBool(map, "p2t", true);
            var errors = new List<string>();
            Shortcut ptt = ParseOptional(map, "pushToTalkShortcut", errors);
            var wake = new List<Shortcut>();
            AddOptional(map, "toggleRecordingShortcut", wake, errors);
            AddOptional(map, "clickToTalkShortcut", wake, errors);
            AddOptional(map, "modeSelectShortcut", wake, errors);
            Shortcut cancel = ParseOptional(map, "cancelRecordingShortcut", errors);

            string err = errors.Count > 0 ? string.Join("; ", errors.ToArray()) : null;
            return new HotkeyConfig(ptt, wake.ToArray(), cancel, p2t, err);
        } catch (Exception ex) {
            return Failed("JSON parse failed: " + ex.Message);
        }
    }

    static bool ReadBool(Dictionary<string, object> map, string key, bool fallback) {
        object val;
        if (map.TryGetValue(key, out val) && val is bool) return (bool)val;
        return fallback;
    }

    static Shortcut ParseOptional(Dictionary<string, object> map, string key, List<string> errors) {
        object val;
        if (!map.TryGetValue(key, out val) || val == null) return null;
        string s = val as string;
        if (s == null) {
            errors.Add(key + " is not a string");
            return null;
        }
        if (string.IsNullOrWhiteSpace(s)) return null;
        Shortcut parsed;
        if (!Shortcut.TryParse(s, out parsed)) {
            errors.Add("Unsupported " + key + " \"" + s + "\"");
            return null;
        }
        return parsed;
    }

    static void AddOptional(Dictionary<string, object> map, string key, List<Shortcut> list, List<string> errors) {
        Shortcut parsed = ParseOptional(map, key, errors);
        if (parsed != null) list.Add(parsed);
    }

    public bool CaresAboutDown(int vk) {
        if (PushToTalk != null && PushToTalk.CaresAboutDown(vk)) return true;
        for (int i = 0; i < WakeOnly.Length; i++) {
            if (WakeOnly[i].CaresAboutDown(vk)) return true;
        }
        if (Cancel != null && Cancel.CaresAboutDown(vk)) return true;
        return false;
    }

    public KeyAction MatchDown(int vk, Mods otherMods) {
        Shortcut unused;
        return MatchDown(vk, otherMods, out unused);
    }

    public KeyAction MatchDown(int vk, Mods otherMods, out Shortcut matched) {
        for (int i = 0; i < WakeOnly.Length; i++) {
            if (WakeOnly[i].MatchesDown(vk, otherMods)) {
                matched = WakeOnly[i];
                return KeyAction.WakeOnly;
            }
        }
        if (CanAutoPause && PushToTalk.MatchesDown(vk, otherMods)) {
            matched = PushToTalk;
            return KeyAction.PushToTalkDown;
        }
        if (PushToTalk != null && PushToTalk.MatchesDown(vk, otherMods)) {
            matched = PushToTalk;
            return KeyAction.WakeOnly;
        }
        if (Cancel != null && Cancel.MatchesDown(vk, otherMods)) {
            matched = Cancel;
            return KeyAction.Cancel;
        }
        matched = null;
        return KeyAction.None;
    }

    public bool IsPushToTalkUp(int vk) {
        return PushToTalk != null && PushToTalk.MatchesRelease(vk);
    }

    public string Summary() {
        var wakeNames = new string[WakeOnly.Length];
        for (int i = 0; i < WakeOnly.Length; i++) wakeNames[i] = WakeOnly[i].Raw;
        string pttText = PushToTalkEnabled
            ? (PushToTalk != null ? PushToTalk.Raw : "none")
            : "disabled";
        string baseText = "PTT=" + pttText + ", wake=[" + string.Join(", ", wakeNames) + "]";
        if (Cancel != null) baseText += ", cancel=" + Cancel.Raw;
        if (Error != null) baseText += ", ERROR=" + Error;
        return baseText;
    }
}
