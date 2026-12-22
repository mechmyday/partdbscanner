using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

/// <summary>
/// Copies files to the Dolphin over USB, through Windows Mobile Device Center (RAPI),
/// and reads and changes its registry.
///   Deploy.exe find NAME          finds NAME anywhere on the device
///   Deploy.exe list DEVICEFOLDER  lists a folder on the device
///   Deploy.exe copy PCFILE DEVICEFILE
///   Deploy.exe get DEVICEFILE PCFILE
///   Deploy.exe delete DEVICEFILE  deletes one file (no wildcards)
///   Deploy.exe reg KEY [DEPTH]    lists a registry key, and its subkeys DEPTH levels down (default 0)
///   Deploy.exe setreg KEY NAME VALUE  sets one string value of an existing key: prints the old
///                                 value, writes, then reads it back. NAME "@" is the default value.
/// KEY starts with HKLM, HKCU, HKCR or HKU, such as HKLM\Software\Microsoft\Shell\Keys.
/// Exit code 0 on success, 1 on failure, 2 when the device is not connected.
/// </summary>
public static class Deploy
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RapiInit { public int cbSize; public IntPtr heRapiInit; public int hrRapiInit; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)] // FILETIMEs are not 8-aligned
    private struct FindData
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint SizeHigh, SizeLow, Oid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("rapi.dll")] private static extern int CeRapiInitEx(ref RapiInit init);
    [DllImport("rapi.dll")] private static extern int CeRapiUninit();
    [DllImport("rapi.dll")] private static extern int CeGetLastError();
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CeFindFirstFile(string name, out FindData data);
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern bool CeFindNextFile(IntPtr h, out FindData data);
    [DllImport("rapi.dll")] private static extern bool CeFindClose(IntPtr h);
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CeCreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("rapi.dll")] private static extern bool CeWriteFile(IntPtr h, byte[] buffer, int count, out int written, IntPtr overlapped);
    [DllImport("rapi.dll")] private static extern bool CeReadFile(IntPtr h, byte[] buffer, int count, out int read, IntPtr overlapped);
    [DllImport("rapi.dll")] private static extern bool CeCloseHandle(IntPtr h);
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern bool CeDeleteFile(string name);
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern bool CeMoveFile(string from, string to);
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern uint CeGetFileAttributes(string name);

    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern int CeRegOpenKeyEx(IntPtr root, string key, int reserved, int access, out IntPtr h);
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern int CeRegEnumKeyEx(IntPtr h, int index, StringBuilder name, ref int nameLength, IntPtr reserved, IntPtr className, IntPtr classLength, IntPtr written);
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern int CeRegEnumValue(IntPtr h, int index, StringBuilder name, ref int nameLength, IntPtr reserved, out int type, byte[] data, ref int size);
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern int CeRegQueryValueEx(IntPtr h, string name, IntPtr reserved, out int type, byte[] data, ref int size);
    [DllImport("rapi.dll", CharSet = CharSet.Unicode)] private static extern int CeRegSetValueEx(IntPtr h, string name, int reserved, int type, byte[] data, int size);
    [DllImport("rapi.dll")] private static extern int CeRegCloseKey(IntPtr h);

    private static readonly IntPtr Invalid = new IntPtr(-1);
    private const uint Directory = 0x10;

    public static int Main(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("Usage: Deploy find NAME | list FOLDER | copy PCFILE DEVICEFILE | get DEVICEFILE PCFILE | delete DEVICEFILE | reg KEY [DEPTH] | setreg KEY NAME VALUE"); return 1; }
        if (!Connect()) return 2;
        try
        {
            switch (args[0])
            {
                case "find": Find(args[1]); return 0;
                case "list": foreach (FindData f in Entries(args[1])) Console.WriteLine(Describe(f)); return 0;
                case "copy": return Copy(args[1], args[2]) ? 0 : 1;
                case "get": return Get(args[1], args[2]) ? 0 : 1;
                case "delete": return Delete(args[1]) ? 0 : 1;
                case "reg": return ListKey(args[1], args.Length > 2 ? int.Parse(args[2]) : 0) ? 0 : 1;
                case "setreg": return SetValue(args[1], args[2], args[3]) ? 0 : 1;
                default: Console.Error.WriteLine("Unknown command " + args[0]); return 1;
            }
        }
        finally { CeRapiUninit(); }
    }

    private static bool Connect()
    {
        RapiInit init = new RapiInit();
        init.cbSize = Marshal.SizeOf(typeof(RapiInit));
        int hr = CeRapiInitEx(ref init);
        if (hr < 0) { Console.Error.WriteLine("RAPI could not start (0x" + hr.ToString("X8") + "). Is Windows Mobile Device Center installed?"); return false; }
        using (ManualResetEvent ready = new ManualResetEvent(false))
        {
            ready.SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(init.heRapiInit, false);
            if (!ready.WaitOne(15000) || init.hrRapiInit < 0)
            {
                Console.Error.WriteLine("The Dolphin is not connected. Plug it in by USB and wait until Windows Mobile Device Center shows it as connected.");
                CeRapiUninit();
                return false;
            }
        }
        return true;
    }

    private static System.Collections.Generic.List<FindData> Entries(string folder)
    {
        var list = new System.Collections.Generic.List<FindData>();
        FindData f;
        IntPtr h = CeFindFirstFile(folder.TrimEnd('\\') + "\\*", out f);
        if (h == Invalid) return list;
        do list.Add(f); while (CeFindNextFile(h, out f));
        CeFindClose(h);
        return list;
    }

    private static string Describe(FindData f)
    {
        if ((f.Attributes & Directory) != 0) return "  <dir>       " + f.Name;
        return (((long)f.SizeHigh << 32) + f.SizeLow).ToString("N0").PadLeft(12) + " " + DateTime.FromFileTime(f.Written).ToString("yyyy-MM-dd HH:mm") + " " + f.Name;
    }

    /// <summary>Searches the whole device.</summary>
    private static void Find(string name)
    {
        int found = 0;
        foreach (FindData top in Entries("\\"))
        {
            if ((top.Attributes & Directory) == 0)
            {
                if (string.Equals(top.Name, name, StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("\\" + top.Name); found++; }
                continue;
            }
            found += FindIn("\\" + top.Name, name, 8);
        }
        if (found == 0) Console.WriteLine("(not found)");
    }

    private static int FindIn(string folder, string name, int depth)
    {
        int found = 0;
        foreach (FindData f in Entries(folder))
        {
            string path = folder + "\\" + f.Name;
            if ((f.Attributes & Directory) != 0) { if (depth > 0) found += FindIn(path, name, depth - 1); }
            else if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) { Console.WriteLine(path + "   " + Describe(f).Trim()); found++; }
        }
        return found;
    }

    /// <summary>Writes a .new file first, then swaps it in, so a failed copy leaves the old file.</summary>
    private static bool Copy(string pcFile, string deviceFile)
    {
        byte[] data = File.ReadAllBytes(pcFile);
        string temp = deviceFile + ".new";
        IntPtr h = CeCreateFile(temp, 0x40000000, 0, IntPtr.Zero, 2 /* CREATE_ALWAYS */, 0x80, IntPtr.Zero);
        if (h == Invalid) { Console.Error.WriteLine("Cannot create " + temp + " (error " + CeGetLastError() + "). Does the folder exist?"); return false; }
        bool ok = true;
        for (int at = 0; at < data.Length && ok; )
        {
            int n = Math.Min(64 * 1024, data.Length - at), written;
            byte[] part = new byte[n];
            Array.Copy(data, at, part, 0, n);
            ok = CeWriteFile(h, part, n, out written, IntPtr.Zero) && written == n;
            at += n;
        }
        CeCloseHandle(h);
        if (!ok) { Console.Error.WriteLine("Writing failed (error " + CeGetLastError() + ")."); CeDeleteFile(temp); return false; }
        if (CeGetFileAttributes(deviceFile) != 0xFFFFFFFF && !CeDeleteFile(deviceFile))
        {
            int err = CeGetLastError();
            CeDeleteFile(temp);
            Console.Error.WriteLine(err == 32 || err == 5 ? "Cannot replace the file (error " + err + "). Close the app on the Dolphin (Menu > Exit), then try again."
                : "Cannot replace " + deviceFile + " (error " + err + ").");
            return false;
        }
        if (!CeMoveFile(temp, deviceFile)) { Console.Error.WriteLine("Cannot rename " + temp + " (error " + CeGetLastError() + ")."); return false; }
        Console.WriteLine("Copied " + data.Length.ToString("N0") + " bytes to " + deviceFile);
        return true;
    }

    private static bool Delete(string deviceFile)
    {
        if (!CeDeleteFile(deviceFile)) { Console.Error.WriteLine("Cannot delete " + deviceFile + " (error " + CeGetLastError() + ")."); return false; }
        Console.WriteLine("Deleted " + deviceFile);
        return true;
    }

    private static bool Get(string deviceFile, string pcFile)
    {
        IntPtr h = CeCreateFile(deviceFile, 0x80000000, 1, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0x80, IntPtr.Zero);
        if (h == Invalid) { Console.Error.WriteLine("Cannot open " + deviceFile + " (error " + CeGetLastError() + ")."); return false; }
        using (FileStream o = File.Create(pcFile))
        {
            byte[] buffer = new byte[64 * 1024];
            int read;
            while (CeReadFile(h, buffer, buffer.Length, out read, IntPtr.Zero) && read > 0) o.Write(buffer, 0, read);
        }
        CeCloseHandle(h);
        Console.WriteLine("Copied " + deviceFile + " to " + pcFile);
        return true;
    }

    /// <summary>Opens a key for reading or writing. Never creates one.</summary>
    private static bool OpenKey(string path, out IntPtr h)
    {
        h = IntPtr.Zero;
        int slash = path.IndexOf('\\');
        string root = (slash < 0 ? path : path.Substring(0, slash)).ToUpperInvariant();
        uint id;
        switch (root)
        {
            case "HKCR": id = 0x80000000; break;
            case "HKCU": id = 0x80000001; break;
            case "HKLM": id = 0x80000002; break;
            case "HKU": id = 0x80000003; break;
            default: Console.Error.WriteLine("The key must start with HKLM, HKCU, HKCR or HKU: " + path); return false;
        }
        int err = CeRegOpenKeyEx(new IntPtr(unchecked((int)id)), slash < 0 ? "" : path.Substring(slash + 1), 0, 0, out h);
        if (err != 0) Console.Error.WriteLine("Cannot open " + path + " (error " + err + ").");
        return err == 0;
    }

    /// <summary>Prints [key], then a line for each value: name, type and data, separated by tabs.</summary>
    private static bool ListKey(string path, int depth)
    {
        IntPtr h;
        if (!OpenKey(path, out h)) return false;
        var subkeys = new System.Collections.Generic.List<string>();
        bool ok = true;
        try
        {
            Console.WriteLine("[" + path + "]");
            for (int i = 0; ; i++)
            {
                StringBuilder name = new StringBuilder(260);
                byte[] data = new byte[8 * 1024];
                int length = name.Capacity, size = data.Length, type;
                int err = CeRegEnumValue(h, i, name, ref length, IntPtr.Zero, out type, data, ref size);
                if (err == 259 /* ERROR_NO_MORE_ITEMS */) break;
                if (err != 0) { Console.Error.WriteLine("Cannot read value " + i + " of " + path + " (error " + err + ")."); ok = false; break; }
                string shown = name.ToString();
                if (shown == "" || shown == "Default") shown = "@"; // Windows CE names the default value "Default"
                Console.WriteLine(shown + "\t" + Describe(type, data, size));
            }
            for (int i = 0; ; i++)
            {
                StringBuilder name = new StringBuilder(260);
                int length = name.Capacity;
                int err = CeRegEnumKeyEx(h, i, name, ref length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (err == 259) break;
                if (err != 0) { Console.Error.WriteLine("Cannot read subkey " + i + " of " + path + " (error " + err + ")."); ok = false; break; }
                subkeys.Add(name.ToString());
            }
        }
        finally { CeRegCloseKey(h); }
        foreach (string s in subkeys)
        {
            if (depth > 0) ok &= ListKey(path + "\\" + s, depth - 1);
            else Console.WriteLine("[" + path + "\\" + s + "] ...");
        }
        return ok;
    }

    private static string Describe(int type, byte[] data, int size)
    {
        switch (type)
        {
            case 1: return "string\t" + Text(data, size);
            case 2: return "expand\t" + Text(data, size);
            case 4: return "dword\t" + (size == 4 ? BitConverter.ToUInt32(data, 0).ToString() : "?");
            case 7: return "multi\t" + Encoding.Unicode.GetString(data, 0, size).TrimEnd('\0').Replace('\0', '|');
            default: return "type " + type + "\t" + BitConverter.ToString(data, 0, size);
        }
    }

    private static string Text(byte[] data, int size)
    {
        string s = Encoding.Unicode.GetString(data, 0, size);
        int end = s.IndexOf('\0');
        return end < 0 ? s : s.Substring(0, end);
    }

    /// <summary>Replaces or adds a string value. Leaves values of other types alone.</summary>
    private static bool SetValue(string path, string name, string value)
    {
        IntPtr h;
        if (!OpenKey(path, out h)) return false;
        try
        {
            string valueName = name == "@" ? "" : name, old;
            bool exists;
            if (!ReadString(h, valueName, out exists, out old)) return false;
            Console.WriteLine("Old\t" + (exists ? old : "(not set)"));
            byte[] data = Encoding.Unicode.GetBytes(value + "\0");
            int err = CeRegSetValueEx(h, valueName, 0, 1, data, data.Length);
            if (err != 0) { Console.Error.WriteLine("Cannot set " + name + " in " + path + " (error " + err + ")."); return false; }
            string now;
            if (!ReadString(h, valueName, out exists, out now)) return false;
            Console.WriteLine("New\t" + (exists ? now : "(not set)"));
            if (!exists || now != value) { Console.Error.WriteLine("The value read back is not the one written."); return false; }
            return true;
        }
        finally { CeRegCloseKey(h); }
    }

    private static bool ReadString(IntPtr h, string name, out bool exists, out string value)
    {
        byte[] data = new byte[8 * 1024];
        int size = data.Length, type;
        value = "";
        int err = CeRegQueryValueEx(h, name, IntPtr.Zero, out type, data, ref size);
        exists = err == 0;
        if (err == 2 /* ERROR_FILE_NOT_FOUND */) return true;
        if (err != 0) { Console.Error.WriteLine("Cannot read the value (error " + err + ")."); return false; }
        if (type != 1) { Console.Error.WriteLine("The value is not a string (type " + type + "), so it is left alone."); return false; }
        value = Text(data, size);
        return true;
    }
}
