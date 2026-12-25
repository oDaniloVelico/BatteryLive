// BatteryLive - mostra a bateria de mouses, fones e teclados sem fio na barra de tarefas do Windows.
// Aqui ficam o acesso USB, o Logitech, o HyperX Cloud III e o widget; as outras marcas estao em Aparelhos.cs e o painel em Painel.cs.
// Compila com o csc.exe que ja vem no Windows (C# 5 / .NET Framework 4). Gerar o instalador: build.ps1
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: AssemblyTitle("BatteryLive")]
[assembly: AssemblyProduct("BatteryLive")]
[assembly: AssemblyDescription("Bateria de mouses e fones na barra de tarefas")]
[assembly: AssemblyVersion("1.4.0")]   // unica versao a mudar: o instalador le daqui

// ====================== Acesso HID (P/Invoke) ======================
static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll", SetLastError = true)] public static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS caps);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buf, uint len);

    [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, uint len);
    [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, uint len);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevs(ref Guid g, string enumerator, IntPtr hwnd, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, uint index, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")]
    public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, uint size, out uint required, IntPtr info);
    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool ReadFile(SafeFileHandle h, IntPtr buf, uint n, IntPtr read, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool WriteFile(SafeFileHandle h, IntPtr buf, uint n, IntPtr written, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr ov, out uint transferred, bool wait);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CancelIoEx(SafeFileHandle h, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr CreateEvent(IntPtr sa, bool manual, bool initial, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();
}

class HidInfo
{
    public string Path;
    public ushort Vid, Pid, UsagePage, Usage;
    public int InLen, OutLen, FeatLen;
    public string Product;
}

static class HidEnum
{
    public static List<HidInfo> List()
    {
        List<HidInfo> res = new List<HidInfo>();
        Guid g;
        Native.HidD_GetHidGuid(out g);
        IntPtr set = Native.SetupDiGetClassDevs(ref g, null, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return res;
        try
        {
            for (uint i = 0; ; i++)
            {
                Native.SP_DEVICE_INTERFACE_DATA d = new Native.SP_DEVICE_INTERFACE_DATA();
                d.cbSize = Marshal.SizeOf(typeof(Native.SP_DEVICE_INTERFACE_DATA));
                if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
                uint req;
                Native.SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                if (req == 0) continue;
                IntPtr buf = Marshal.AllocHGlobal((int)req);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!Native.SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero)) continue;
                    string path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                    HidInfo info = Describe(path);
                    if (info != null) res.Add(info);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(set); }
        return res;
    }

    static HidInfo Describe(string path)
    {
        SafeFileHandle h = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;
        try
        {
            Native.HIDD_ATTRIBUTES a = new Native.HIDD_ATTRIBUTES();
            a.Size = Marshal.SizeOf(typeof(Native.HIDD_ATTRIBUTES));
            if (!Native.HidD_GetAttributes(h, ref a)) return null;
            HidInfo i = new HidInfo();
            i.Path = path; i.Vid = a.VendorID; i.Pid = a.ProductID;
            IntPtr pp;
            if (Native.HidD_GetPreparsedData(h, out pp))
            {
                Native.HIDP_CAPS caps;
                if (Native.HidP_GetCaps(pp, out caps) >= 0)
                {
                    i.UsagePage = caps.UsagePage; i.Usage = caps.Usage;
                    i.InLen = caps.InputReportByteLength; i.OutLen = caps.OutputReportByteLength; i.FeatLen = caps.FeatureReportByteLength;
                }
                Native.HidD_FreePreparsedData(pp);
            }
            byte[] sb = new byte[256];
            if (Native.HidD_GetProductString(h, sb, 256))
            {
                string s = Encoding.Unicode.GetString(sb);
                int z = s.IndexOf('\0');
                i.Product = z >= 0 ? s.Substring(0, z) : s;
            }
            return i;
        }
        finally { h.Dispose(); }
    }
}

// O que os drivers usam de um aparelho USB (interface para os testes poderem simular um)
interface IHid : IDisposable
{
    bool Write(byte[] data);
    byte[] Read(int timeoutMs);          // null = nada chegou no prazo
    bool SetFeature(byte[] data);
    byte[] GetFeature(byte reportId);    // null = erro
}

// Handle HID com E/S assincrona e timeout
class HidDev : IHid
{
    SafeFileHandle h;
    IntPtr ev, ov, inBuf, outBuf;
    public int InLen, OutLen, FeatLen;
    int evOffset;

    public static HidDev Open(HidInfo i) { return Open(i, false); }

    // features = vai usar so SetFeature/GetFeature. Funciona ate na interface que o Windows reserva para
    // si (a do proprio mouse), que recusa leitura e escrita mas aceita um handle sem acesso.
    public static HidDev Open(HidInfo i, bool features)
    {
        SafeFileHandle h = Native.CreateFile(i.Path, 0xC0000000, 3, IntPtr.Zero, 3, features ? 0u : 0x40000000u, IntPtr.Zero);
        if (h.IsInvalid && features) h = Native.CreateFile(i.Path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;
        HidDev d = new HidDev();
        d.h = h; d.InLen = Math.Max(i.InLen, 1); d.OutLen = Math.Max(i.OutLen, 1); d.FeatLen = Math.Max(i.FeatLen, 1);
        d.ev = Native.CreateEvent(IntPtr.Zero, true, false, null);
        int ovSize = IntPtr.Size == 8 ? 32 : 20;
        d.evOffset = IntPtr.Size == 8 ? 24 : 16;
        d.ov = Marshal.AllocHGlobal(ovSize);
        d.inBuf = Marshal.AllocHGlobal(d.InLen);
        d.outBuf = Marshal.AllocHGlobal(d.OutLen);
        return d;
    }

    void InitOv()
    {
        int ovSize = IntPtr.Size == 8 ? 32 : 20;
        for (int k = 0; k < ovSize; k++) Marshal.WriteByte(ov, k, 0);
        Marshal.WriteIntPtr(ov, evOffset, ev);
    }

    public bool Write(byte[] data)
    {
        for (int k = 0; k < OutLen; k++) Marshal.WriteByte(outBuf, k, k < data.Length ? data[k] : (byte)0);
        InitOv();
        bool ok = Native.WriteFile(h, outBuf, (uint)OutLen, IntPtr.Zero, ov);
        if (!ok)
        {
            if (Marshal.GetLastWin32Error() != 997) return false;
            if (Native.WaitForSingleObject(ev, 1000) != 0)
            {
                Native.CancelIoEx(h, ov);
                uint t0; Native.GetOverlappedResult(h, ov, out t0, true);
                return false;
            }
        }
        return true;
    }

    public byte[] Read(int timeoutMs)
    {
        InitOv();
        bool ok = Native.ReadFile(h, inBuf, (uint)InLen, IntPtr.Zero, ov);
        if (!ok)
        {
            if (Marshal.GetLastWin32Error() != 997) return null;
            if (Native.WaitForSingleObject(ev, (uint)timeoutMs) != 0)
            {
                Native.CancelIoEx(h, ov);
                uint t0; Native.GetOverlappedResult(h, ov, out t0, true);
                return null;
            }
        }
        uint n;
        if (!Native.GetOverlappedResult(h, ov, out n, false)) return null;
        byte[] r = new byte[n];
        Marshal.Copy(inBuf, r, 0, (int)n);
        return r;
    }

    public bool SetFeature(byte[] data)
    {
        byte[] b = new byte[FeatLen];
        Array.Copy(data, b, Math.Min(data.Length, b.Length));
        return Native.HidD_SetFeature(h, b, (uint)b.Length);
    }

    public byte[] GetFeature(byte reportId)
    {
        byte[] b = new byte[FeatLen];
        b[0] = reportId;
        return Native.HidD_GetFeature(h, b, (uint)b.Length) ? b : null;
    }

    public void Dispose()
    {
        if (h != null)
        {
            Native.CancelIoEx(h, IntPtr.Zero);
            Thread.Sleep(20);
            h.Dispose(); h = null;
            Native.CloseHandle(ev);
            Marshal.FreeHGlobal(ov); Marshal.FreeHGlobal(inBuf); Marshal.FreeHGlobal(outBuf);
        }
    }
}

// ====================== Logitech HID++ 2.0 ======================
class Hidpp
{
    IHid d;
    public bool LastTimedOut;
    public Hidpp(IHid dev) { d = dev; }

    // Envia uma requisicao HID++ longa e espera a resposta. Retorna null em timeout/erro.
    public byte[] Request(byte dev, byte feat, int func, byte[] prm, int timeoutMs)
    {
        byte[] req = new byte[20];
        req[0] = 0x11; req[1] = dev; req[2] = feat; req[3] = (byte)((func << 4) | 0x0A);
        if (prm != null) for (int k = 0; k < prm.Length && 4 + k < 20; k++) req[4 + k] = prm[k];
        LastTimedOut = false;
        if (!d.Write(req)) { LastTimedOut = true; return null; }
        int deadline = Environment.TickCount + timeoutMs;
        while (true)
        {
            int left = deadline - Environment.TickCount;
            if (left <= 0) { LastTimedOut = true; return null; }
            byte[] r = d.Read(left);
            if (r == null || r.Length < 5) continue;
            if (r[0] != 0x11 && r[0] != 0x10) continue;
            if (r[1] != dev) continue;
            if (r[2] == feat && r[3] == req[3]) return r;
            if (r[2] == 0xFF && r[3] == feat) return null;   // erro HID++ 2.0
            if (r[2] == 0x8F) return null;                   // erro HID++ 1.0
        }
    }

    // Posicoes do receptor com um aparelho acordado. Pergunta a todas de uma vez e espera uma vez so:
    // as vazias nao respondem, e uma por uma cada uma gastaria o prazo inteiro.
    // Parado, o mouse so escuta de vez em quando: se ninguem respondeu, pergunta mais uma vez.
    public List<byte> Awake(int timeoutMs)
    {
        List<byte> res = new List<byte>();
        for (int round = 0; round < 2 && res.Count == 0; round++)
        {
            foreach (byte dev in new byte[] { 1, 2, 3, 4, 5, 6, 0xFF })
            {
                byte[] ping = new byte[20];
                ping[0] = 0x11; ping[1] = dev; ping[3] = 0x1A; ping[6] = 0x5A; // IRoot, funcao 1
                if (!d.Write(ping)) return res;
            }
            Scanner.ReadUntil(d, timeoutMs, delegate(byte[] r)
            {
                if (r.Length >= 5 && (r[0] == 0x11 || r[0] == 0x10) && r[2] == 0 && r[3] == 0x1A && !res.Contains(r[1])) res.Add(r[1]);
                return false; // segue ate o fim do prazo: pode haver mais de um
            });
        }
        res.Sort();
        return res;
    }

    // -2 = sem resposta, -1 = recurso nao existe, >0 = indice do recurso
    public int FeatureIndex(byte dev, ushort id)
    {
        byte[] r = Request(dev, 0x00, 0, new byte[] { (byte)(id >> 8), (byte)(id & 0xFF) }, 500);
        if (r == null) return LastTimedOut ? -2 : -1;
        return r[4] == 0 ? -1 : r[4];
    }

    static readonly int[][] VoltTable = new int[][] {
        new int[]{4186,100}, new int[]{4067,90}, new int[]{3989,80}, new int[]{3922,70}, new int[]{3859,60},
        new int[]{3811,50}, new int[]{3778,40}, new int[]{3751,30}, new int[]{3722,20}, new int[]{3677,10},
        new int[]{3600,5}, new int[]{3500,0}
    };

    static int VoltToPct(int mv)
    {
        if (mv >= VoltTable[0][0]) return 100;
        for (int k = 1; k < VoltTable.Length; k++)
        {
            if (mv >= VoltTable[k][0])
            {
                int hi = VoltTable[k - 1][0], lo = VoltTable[k][0];
                int ph = VoltTable[k - 1][1], pl = VoltTable[k][1];
                return pl + (ph - pl) * (mv - lo) / (hi - lo);
            }
        }
        return 0;
    }

    // Retorna true se leu a bateria do dispositivo no indice 'dev'
    public bool ReadBattery(byte dev, out int pct, out bool charging)
    {
        pct = 0; charging = false;
        int idx = FeatureIndex(dev, 0x1004); // UNIFIED_BATTERY
        if (idx == -2) return false;
        if (idx > 0)
        {
            byte[] r = Request(dev, (byte)idx, 1, null, 600);
            if (r != null)
            {
                pct = r[4];
                int level = r[5];
                int st = r[6];
                if (pct == 0)
                {
                    if ((level & 8) != 0) pct = 100;
                    else if ((level & 4) != 0) pct = 60;
                    else if ((level & 2) != 0) pct = 25;
                    else if ((level & 1) != 0) pct = 10;
                }
                charging = st == 1 || st == 2;
                return true;
            }
        }
        idx = FeatureIndex(dev, 0x1000); // BATTERY_STATUS
        if (idx > 0)
        {
            byte[] r = Request(dev, (byte)idx, 0, null, 600);
            if (r != null)
            {
                pct = r[4];
                int st = r[6];
                charging = st == 1 || st == 2 || st == 4;
                return true;
            }
        }
        idx = FeatureIndex(dev, 0x1001); // BATTERY_VOLTAGE
        if (idx > 0)
        {
            byte[] r = Request(dev, (byte)idx, 0, null, 600);
            if (r != null)
            {
                int mv = (r[4] << 8) | r[5];
                pct = VoltToPct(mv);
                charging = (r[6] & 0x80) != 0;
                return true;
            }
        }
        return false;
    }

    public string ReadName(byte dev)
    {
        try
        {
            int idx = FeatureIndex(dev, 0x0005); // DEVICE_NAME
            if (idx <= 0) return null;
            byte[] r = Request(dev, (byte)idx, 0, null, 500);
            if (r == null) return null;
            int count = Math.Min((int)r[4], 40);
            StringBuilder sb = new StringBuilder();
            while (sb.Length < count)
            {
                r = Request(dev, (byte)idx, 1, new byte[] { (byte)sb.Length }, 500);
                if (r == null) break;
                int before = sb.Length;
                for (int k = 4; k < r.Length && sb.Length < count; k++)
                {
                    if (r[k] == 0) break;
                    sb.Append((char)r[k]);
                }
                if (sb.Length == before) break;
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }
        catch { return null; }
    }

    // Tipo do aparelho, para escolher o desenho. Sem resposta = mouse.
    public int ReadKind(byte dev)
    {
        int idx = FeatureIndex(dev, 0x0005); // DEVICE_NAME, funcao 2 = tipo
        byte[] r = idx > 0 ? Request(dev, (byte)idx, 2, null, 500) : null;
        if (r == null) return Kind.Mouse;
        switch (r[4])
        {
            case 0: case 2: return Kind.Keyboard;            // teclado, teclado numerico
            case 3: case 4: case 5: return Kind.Mouse;       // mouse, touchpad, trackball
            case 8: return Kind.Headset;
            default: return Kind.Other;
        }
    }
}

static class Kind
{
    public const int Mouse = 0, Headset = 1, Keyboard = 2, Other = 3; // tambem e a ordem no widget
}

class Reading
{
    public string Key;
    public int Pct;          // 0 = o aparelho respondeu, mas sem dizer a % (ex.: carregando)
    public bool Charging;
    public int Kind;
    public DateTime When;    // hora da leitura

    public Reading() { }
    public Reading(string key, int pct, bool charging, int kind) { Key = key; Pct = pct; Charging = charging; Kind = kind; }
}

// ====================== HyperX Cloud III Wireless ======================
// O dongle envia relatorios 0x66 pela interface vendor (UP FF13). Observado:
//   66 0D <mV_hi> <mV_lo> <pct>   bateria (aviso espontaneo)
//   66 0F <0|1>                   fone desconectado / conectado
// Consultas (a resposta repete o comando; com o fone desligado vem zerada):
//   66 89 -> 66 89 <mV_hi> <mV_lo> <pct>    bateria
//   66 8A -> 66 8A <0|1|2>                  sem carga / carregando / completo (66 0C = aviso espontaneo)
class HeadsetMonitor
{
    public int Pct = -1;
    public bool Connected;
    public bool Charging;
    public volatile bool Present;
    public DateTime LastRead; // ultima % recebida do fone
    int zeros; // respostas de bateria zeradas em seguida
    public Action Changed;
    public AutoResetEvent Reopen = new AutoResetEvent(false);
    volatile bool stop;
    Thread t;

    public static string SaveFile()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BatteryLive", "fone.txt");
    }

    public void Load()
    {
        try { int p; if (int.TryParse(File.ReadAllText(SaveFile()).Trim(), out p) && p > 0 && p <= 100) Pct = p; } catch { }
    }

    public void Start()
    {
        t = new Thread(Loop);
        t.IsBackground = true;
        t.Start();
    }

    public void Stop() { stop = true; Reopen.Set(); }

    // So o Cloud III Wireless: outros HyperX (ex.: Cloud Alpha 2, 08BE) tem a mesma interface com outros comandos.
    static bool IsCloud3(HidInfo i)
    {
        return i.Vid == 0x03F0 && (i.Pid == 0x05B7 || i.Pid == 0x0C9D) && i.UsagePage == 0xFF13 && i.InLen >= 5;
    }

    void Loop()
    {
        while (!stop)
        {
            HidDev d = null;
            try
            {
                HidInfo info = null;
                foreach (HidInfo i in HidEnum.List())
                    if (IsCloud3(i)) { info = i; break; }
                if (info == null) { Lost(); Reopen.WaitOne(30000); continue; }
                d = HidDev.Open(info);
                if (d == null) { Lost(); Reopen.WaitOne(30000); continue; }
                Present = true;
                if (Changed != null) Changed();
                int until = Environment.TickCount + 5 * 60 * 1000;
                int fails = 0;
                int lastQ = Environment.TickCount - 60000;
                while (!stop && Environment.TickCount - until < 0)
                {
                    if (Reopen.WaitOne(0)) break;
                    if (Environment.TickCount - lastQ >= 30000)
                    {
                        d.Write(new byte[] { 0x66, 0x89 });
                        d.Write(new byte[] { 0x66, 0x8A });
                        lastQ = Environment.TickCount;
                    }
                    int t0 = Environment.TickCount;
                    byte[] r = d.Read(1000);
                    if (r != null)
                    {
                        bool was = Connected;
                        fails = 0; Parse(r);
                        if (Connected && !was) lastQ = Environment.TickCount - 30000; // acabou de ligar: pergunta ja
                    }
                    else if (Environment.TickCount - t0 < 500)
                    {
                        Thread.Sleep(1000);
                        if (++fails > 5) { Lost(); break; }
                    }
                }
            }
            catch { Thread.Sleep(5000); }
            finally { if (d != null) d.Dispose(); }
        }
    }

    // Dongle removido ou sem resposta: o fone nao pode continuar aparecendo como conectado.
    void Lost()
    {
        if (!Present && !Connected) return;
        Present = false; Connected = false; Charging = false;
        if (Changed != null) Changed();
    }

    void Parse(byte[] r)
    {
        if (r.Length < 5 || r[0] != 0x66) return;
        bool changed = false;
        if (r[1] == 0x0F)
        {
            bool c = r[2] != 0;
            if (c != Connected) { Connected = c; changed = true; }
            if (!c) Charging = false;
            zeros = 0;
        }
        else if (r[1] == 0x0C || r[1] == 0x8A)
        {
            bool c = r[2] == 1;
            if (c != Charging) { Charging = c; changed = true; }
        }
        else if (r[1] == 0x0D || r[1] == 0x89)
        {
            int p = r[4];
            if (r[1] == 0x89)
            {
                // zerada = desligado; so vale na segunda seguida, para uma resposta ruim nao piscar o widget
                zeros = r[2] == 0 && r[3] == 0 && p == 0 ? zeros + 1 : 0;
                if (zeros == 0 && !Connected) { Connected = true; changed = true; }
                if (zeros >= 2 && Connected) { Connected = false; Charging = false; changed = true; }
            }
            if (p > 0 && p <= 100) LastRead = DateTime.Now;
            if (p > 0 && p <= 100 && p != Pct)
            {
                Pct = p; changed = true;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SaveFile()));
                    File.WriteAllText(SaveFile(), p.ToString());
                }
                catch { }
            }
        }
        if (changed && Changed != null) Changed();
    }
}

// Decide quais dispositivos ainda tem sinal e quando ler de novo.
// Uma falha isolada nao derruba o dispositivo: tenta outra vez em 5 s antes de marcar "sem sinal".
class SignalTracker
{
    Dictionary<string, int> misses = new Dictionary<string, int>();
    public int NextWaitMs;

    public List<string> Update(List<Reading> rs)
    {
        foreach (string key in new List<string>(misses.Keys)) misses[key]++;
        foreach (Reading r in rs) misses[r.Key] = 0;
        List<string> ok = new List<string>();
        NextWaitMs = misses.Count == 0 ? 30000 : 5 * 60 * 1000;
        foreach (KeyValuePair<string, int> kv in misses)
        {
            if (kv.Value < 2) ok.Add(kv.Key);
            if (kv.Value > 0) NextWaitMs = Math.Min(NextWaitMs, kv.Value == 1 ? 5000 : 30000);
        }
        return ok;
    }
}

// ====================== Diagnostico ======================
static class Diag
{
    static StringBuilder log;
    static int t0;

    static void Add(string s)
    {
        lock (log) { log.AppendLine(string.Format("[{0,6:0.0}s] {1}", (Environment.TickCount - t0) / 1000.0, s)); }
    }

    public static void Run()
    {
        log = new StringBuilder();
        t0 = Environment.TickCount;
        List<HidInfo> all = HidEnum.List();
        log.AppendLine("== Dispositivos HID ==");
        foreach (HidInfo i in all)
            log.AppendLine(string.Format("VID {0:X4} PID {1:X4} UP {2:X4} U {3:X4} in {4} out {5} feat {6} '{7}'",
                i.Vid, i.Pid, i.UsagePage, i.Usage, i.InLen, i.OutLen, i.FeatLen, i.Product));

        bool any = all.Exists(IsHyper);
        MessageBox.Show("Vou gravar num arquivo os aparelhos encontrados e o que cada um respondeu sobre a bateria (alguns segundos).\r\n\r\n" +
            "Deixe o mouse e o fone ligados e mexa o mouse durante a leitura." + (!any ? "" :
            "\r\n\r\nDepois, por 45 segundos, com o fone HyperX conectado ao dongle: " +
            "desligue e ligue o fone, aperte o botao de microfone, mexa no volume e, se puder, plugue/desplugue o cabo de carga.\r\n\r\n" +
            "Anote a % de bateria que o NGENUITY mostra agora."), "BatteryLive", MessageBoxButtons.OK, MessageBoxIcon.Information);

        t0 = Environment.TickCount;
        log.AppendLine();
        log.AppendLine("== Leitura da bateria ==");
        Scanner.Trace = Add;
        List<Reading> found = Scanner.Scan();
        Scanner.Trace = null;
        foreach (Reading r in found) Add("RESULTADO " + r.Key + ": " + r.Pct + "%" + (r.Charging ? " carregando" : "") + " tipo " + r.Kind);
        if (found.Count == 0) Add("RESULTADO nenhum aparelho");
        if (any) ListenAll(all);

        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "BatteryLive-diag.txt");
        try { File.WriteAllText(file, log.ToString(), Encoding.UTF8); } catch { }
        MessageBox.Show("Pronto! Arquivo salvo na \u00c1rea de Trabalho:\r\nBatteryLive-diag.txt\r\n\r\n" +
            "Ele lista os aparelhos ligados ao PC. Para ajudar a melhorar a leitura, envie em:\r\ngithub.com/oDaniloVelico/BatteryLive/issues" +
            (any ? "\r\n\r\nInclua a % que o NGENUITY mostrava." : ""),
            "BatteryLive", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    static bool IsHyper(HidInfo i)
    {
        return i.Vid == 0x03F0 || i.Vid == 0x0951 ||
            (i.Product != null && (i.Product.IndexOf("HyperX", StringComparison.OrdinalIgnoreCase) >= 0 || i.Product.IndexOf("Cloud", StringComparison.OrdinalIgnoreCase) >= 0));
    }

    static void ListenAll(List<HidInfo> all)
    {
        t0 = Environment.TickCount;
        log.AppendLine();
        log.AppendLine("== Relatorios recebidos (HyperX/HP/Kingston) ==");
        int deadline = Environment.TickCount + 45000;
        List<Thread> ths = new List<Thread>();
        foreach (HidInfo i in all)
        {
            if (!IsHyper(i) || i.InLen <= 1) continue;
            HidInfo cur = i;
            Thread t = new Thread(delegate() { Listen(cur, deadline); });
            t.IsBackground = true;
            t.Start();
            ths.Add(t);
        }
        foreach (Thread t in ths) t.Join();
    }

    static void Listen(HidInfo i, int deadline)
    {
        string tag = string.Format("{0:X4}:{1:X4} UP{2:X4}/U{3:X4}", i.Vid, i.Pid, i.UsagePage, i.Usage);
        HidDev d = HidDev.Open(i);
        if (d == null) { Add(tag + " nao foi possivel abrir (acesso negado)"); return; }
        try
        {
            while (Environment.TickCount < deadline)
            {
                byte[] r = d.Read(500);
                if (r == null) continue;
                StringBuilder sb = new StringBuilder();
                for (int k = 0; k < r.Length; k++) sb.Append(r[k].ToString("X2")).Append(' ');
                Add(tag + " " + sb.ToString().Trim());
            }
        }
        finally { d.Dispose(); }
    }
}

// ====================== Aplicativo de bandeja ======================
class WidgetItem
{
    public int Kind;      // constantes de Kind
    public int Pct;
    public bool Active;
    public bool Low;
    public bool Charging;
    public string Name, Status; // so no painel
}

// Chip pequeno ancorado a esquerda da area de notificacao: [icone] 69%  [icone] 39%
class Widget : Form
{
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string win);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string win);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObj, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    delegate bool EnumProc(IntPtr h, IntPtr lp);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);

    bool wanted;

    WinEventProc winProc;
    IntPtr hook;
    System.Windows.Forms.Timer fast = new System.Windows.Forms.Timer();
    int burst;

    List<WidgetItem> items = new List<WidgetItem>();
    float k = 1f;
    Font font;
    System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    public Action Clicked;
    public Action HardwareChanged;
    public Action ShowAsked;      // o programa foi aberto de novo
    static readonly int showMsg = RegisterWindowMessage("BatteryLive.Abrir");
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

    // Chamado pela segunda copia do programa: pede para a que ja esta rodando abrir o painel
    public static void AskToShow()
    {
        AllowSetForegroundWindow(-1);
        PostMessage(FindWindow(null, "BatteryLiveWidget"), showMsg, IntPtr.Zero, IntPtr.Zero);
    }
    System.Windows.Forms.Timer settle = new System.Windows.Forms.Timer();

    public Widget(ContextMenuStrip menu)
    {
        Text = "BatteryLiveWidget"; // o instalador acha a janela por este nome para pedir que o programa feche
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        ContextMenuStrip = menu;
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
        font = new Font("Segoe UI Semibold", 13f * k, FontStyle.Regular, GraphicsUnit.Pixel);
        timer.Interval = 5000;
        timer.Tick += delegate { Place(); };
        timer.Start();

        // Quando outra janela assume o foco a barra de tarefas se coloca por cima do widget:
        // reposiciona logo depois (so reage ao evento, sem ficar checando o tempo todo).
        fast.Interval = 500;
        fast.Tick += delegate { Place(); if (--burst <= 0) fast.Stop(); };
        winProc = delegate(IntPtr hk, uint ev, IntPtr hwnd, int idObj, int idChild, uint thread, uint time)
        {
            burst = 12;
            Place();
            fast.Start();
        };
        hook = SetWinEventHook(3, 3, IntPtr.Zero, winProc, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND, fora de processo
        MouseUp += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Clicked != null) Clicked();
        };
        settle.Interval = 1500;
        settle.Tick += delegate { settle.Stop(); if (HardwareChanged != null) HardwareChanged(); };
        IntPtr unused = Handle; // a janela precisa existir para receber os avisos, mesmo com o widget desligado
    }

    // Dispositivo conectado/removido ou PC voltando da suspensao: le tudo de novo.
    // O Windows manda varios avisos seguidos, entao espera eles pararem.
    protected override void WndProc(ref Message m)
    {
        if ((m.Msg == 0x0219 && m.WParam == new IntPtr(7)) ||    // WM_DEVICECHANGE, DBT_DEVNODES_CHANGED
            (m.Msg == 0x0218 && m.WParam == new IntPtr(0x12)))   // WM_POWERBROADCAST, PBT_APMRESUMEAUTOMATIC
        {
            settle.Stop(); settle.Start();
        }
        if (m.Msg == showMsg && showMsg != 0 && ShowAsked != null) ShowAsked();
        base.WndProc(ref m);
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80; // NOACTIVATE | TOOLWINDOW
            return cp;
        }
    }

    public static string TextOf(WidgetItem it) { return it.Pct > 0 ? it.Pct + "%" : "--"; }

    public static System.Drawing.Drawing2D.GraphicsPath RoundRect(float x, float y, float w, float h, float r)
    {
        System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public void SetItems(List<WidgetItem> its)
    {
        items = its;
        float w = 10 * k;
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
        {
            for (int i = 0; i < items.Count; i++)
            {
                w += 18 * k + 5 * k + g.MeasureString(TextOf(items[i]), font, 1000, StringFormat.GenericTypographic).Width + BoltWidth(items[i]);
                if (i < items.Count - 1) w += 14 * k;
            }
        }
        w += 10 * k;
        Size = new Size((int)Math.Ceiling(w), (int)(28 * k));
        using (System.Drawing.Drawing2D.GraphicsPath gp = RoundRect(0, 0, Width, Height, 8 * k))
            Region = new Region(gp);
        wanted = true;
        Place();
        Invalidate();
    }

    public void Suppress()
    {
        wanted = false;
        if (Visible) Hide();
    }

    // Jogo / video / app em tela cheia no monitor da barra de tarefas: o widget se esconde.
    static bool FullscreenOn(IntPtr tray)
    {
        IntPtr mon = MonitorFromWindow(tray, 2);
        if (Covers(GetForegroundWindow(), mon)) return true;
        // O Windows avisa que ha algo em tela cheia, mas nao em qual monitor: procura a janela.
        int st;
        if (SHQueryUserNotificationState(out st) != 0 || (st != 2 && st != 3 && st != 4)) return false;
        bool found = false;
        EnumWindows(delegate(IntPtr h, IntPtr lp)
        {
            if (!IsWindowVisible(h)) return true;
            // sobreposicoes invisiveis (TRANSPARENT | TOOLWINDOW | NOACTIVATE) ocupam a tela sem ser tela cheia
            if ((GetWindowLong(h, -20) & (0x20 | 0x80 | 0x08000000)) != 0) return true;
            int cloaked;
            if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
            found = Covers(h, mon);
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    static bool Covers(IntPtr h, IntPtr mon)
    {
        if (h == IntPtr.Zero || MonitorFromWindow(h, 2) != mon) return false;
        StringBuilder sb = new StringBuilder(64);
        GetClassName(h, sb, 64);
        string cls = sb.ToString();
        if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") return false;
        MONITORINFO mi = new MONITORINFO();
        mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
        RECT wr;
        if (!GetMonitorInfo(mon, ref mi) || !GetWindowRect(h, out wr)) return false;
        return wr.Left <= mi.rcMonitor.Left && wr.Top <= mi.rcMonitor.Top &&
               wr.Right >= mi.rcMonitor.Right && wr.Bottom >= mi.rcMonitor.Bottom;
    }

    void Place()
    {
        if (!wanted || items.Count == 0) return;
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero) return;
        if (FullscreenOn(tray)) { if (Visible) Hide(); return; }
        if (!Visible) Show();
        RECT tr;
        if (!GetWindowRect(tray, out tr)) return;
        if (tr.Right - tr.Left < tr.Bottom - tr.Top) return; // barra vertical nao suportada
        int left = tr.Right - (int)(220 * k);
        IntPtr n = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
        RECT nr;
        if (n != IntPtr.Zero && GetWindowRect(n, out nr) && nr.Right > nr.Left) left = nr.Left;
        int x = left - Width - (int)(8 * k);
        int y = tr.Top + ((tr.Bottom - tr.Top) - Height) / 2;
        SetWindowPos(Handle, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0010 | 0x0040); // NOSIZE | NOACTIVATE | SHOWWINDOW
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Theme th = Theme.Now();
        g.Clear(th.Back);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        float x = 10 * k;
        float cy = Height / 2f;
        foreach (WidgetItem it in items)
        {
            Color col = !it.Active ? th.Gray : it.Low ? th.Red : th.Blue;
            DrawGlyph(g, it.Kind, col, x, cy - 9 * k, k);
            string t = TextOf(it);
            SizeF sz = g.MeasureString(t, font, 1000, StringFormat.GenericTypographic);
            using (SolidBrush b = new SolidBrush(col))
                g.DrawString(t, font, b, x + 23 * k, cy - sz.Height / 2f, StringFormat.GenericTypographic);
            if (it.Charging) DrawBolt(g, col, x + 23 * k + sz.Width + 4 * k, cy - 6 * k, k);
            x += 23 * k + sz.Width + BoltWidth(it) + 14 * k;
        }
    }

    float BoltWidth(WidgetItem it) { return it.Charging ? 11 * k : 0; }

    // raio de "carregando", 7 x 12
    public static void DrawBolt(Graphics g, Color col, float x, float y, float k)
    {
        PointF[] pts = {
            new PointF(x + 4.5f * k, y), new PointF(x, y + 7 * k), new PointF(x + 3 * k, y + 7 * k),
            new PointF(x + 2.5f * k, y + 12 * k), new PointF(x + 7 * k, y + 5 * k), new PointF(x + 4 * k, y + 5 * k)
        };
        using (SolidBrush b = new SolidBrush(col)) g.FillPolygon(b, pts);
    }

    public static void DrawGlyph(Graphics g, int kind, Color col, float x, float y, float k)
    {
        using (Pen p = new Pen(col, 1.7f * k))
        using (SolidBrush b = new SolidBrush(col))
        {
            p.StartCap = System.Drawing.Drawing2D.LineCap.Round;
            p.EndCap = System.Drawing.Drawing2D.LineCap.Round;
            if (kind == Kind.Mouse)
            {
                using (System.Drawing.Drawing2D.GraphicsPath gp = RoundRect(x + 4 * k, y + 1 * k, 10 * k, 16 * k, 5 * k))
                    g.DrawPath(p, gp);
                g.DrawLine(p, x + 9 * k, y + 1.5f * k, x + 9 * k, y + 7 * k);
            }
            else if (kind == Kind.Keyboard)
            {
                using (System.Drawing.Drawing2D.GraphicsPath gp = RoundRect(x + 1 * k, y + 4 * k, 16 * k, 10 * k, 2 * k))
                    g.DrawPath(p, gp);
                for (int c = 0; c < 4; c++) g.FillRectangle(b, x + (3.6f + 3 * c) * k, y + 6.6f * k, 1.8f * k, 1.8f * k);
                g.DrawLine(p, x + 6 * k, y + 11 * k, x + 12 * k, y + 11 * k);
            }
            else if (kind == Kind.Other)
            {
                using (System.Drawing.Drawing2D.GraphicsPath gp = RoundRect(x + 1 * k, y + 4.5f * k, 14 * k, 9 * k, 2 * k))
                    g.DrawPath(p, gp);
                g.FillRectangle(b, x + 16 * k, y + 7.5f * k, 1.6f * k, 3 * k);
                g.FillRectangle(b, x + 3.5f * k, y + 7 * k, 6 * k, 4 * k);
            }
            else
            {
                g.DrawArc(p, x + 2 * k, y + 1.5f * k, 14 * k, 14 * k, 180, 180);
                using (System.Drawing.Drawing2D.GraphicsPath l = RoundRect(x + 0.5f * k, y + 9 * k, 4 * k, 7 * k, 1.5f * k))
                    g.FillPath(b, l);
                using (System.Drawing.Drawing2D.GraphicsPath r = RoundRect(x + 13.5f * k, y + 9 * k, 4 * k, 7 * k, 1.5f * k))
                    g.FillPath(b, r);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            fast.Stop(); fast.Dispose(); settle.Dispose(); timer.Stop(); timer.Dispose(); font.Dispose();
        }
        base.Dispose(disposing);
    }
}

class TrayApp : ApplicationContext
{
    Dictionary<string, NotifyIcon> icons = new Dictionary<string, NotifyIcon>();
    Dictionary<string, Reading> last = new Dictionary<string, Reading>();
    ContextMenuStrip menu = new ContextMenuStrip();
    AutoResetEvent refresh = new AutoResetEvent(false);
    Control ui = new Control();
    volatile bool quit;
    Thread worker;
    const string NONE = "Nenhum dispositivo";
    const string HS = "HyperX Cloud III";
    HeadsetMonitor headset = new HeadsetMonitor();
    List<string> present = new List<string>();
    List<string> shown = new List<string>();   // icones usados no ultimo desenho
    List<string> warned = new List<string>();  // ja avisados de bateria fraca
    const int LOW = 15;
    Widget widget;
    bool widgetMode = true;
    Flyout panel;               // null = fechado
    int panelClosed;
    bool busy;                  // lendo os aparelhos
    DateTime scanned;           // fim da ultima leitura
    List<WidgetItem> view = new List<WidgetItem>(); // o que esta na tela

    static bool ReadWidgetSetting()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\BatteryLive"))
            {
                object v = k == null ? null : k.GetValue("Widget");
                return !(v is int) || (int)v != 0;
            }
        }
        catch { return true; }
    }

    static void SaveWidgetSetting(bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\BatteryLive"))
                k.SetValue("Widget", on ? 1 : 0);
        }
        catch { }
    }

    public TrayApp()
    {
        IntPtr unused = ui.Handle;
        widgetMode = ReadWidgetSetting();
        widget = new Widget(menu);
        widget.Clicked = delegate { TogglePanel(widget.Bounds); };
        widget.ShowAsked = delegate
        {
            Rectangle a = Screen.PrimaryScreen.WorkingArea;
            if (panel == null) TogglePanel(widget.Visible ? widget.Bounds : new Rectangle(a.Right, a.Bottom, 0, 0));
        };
        widget.HardwareChanged = RefreshAll;
        widget.FormClosed += delegate { Quit(); };
        MenuLook.Attach(menu);
        menu.Items.Add(MenuLook.Item("Atualizar agora", delegate { RefreshAll(); }));
        ToolStripMenuItem miWidget = MenuLook.Item("Widget na barra de tarefas", null);
        miWidget.Checked = widgetMode;
        miWidget.Click += delegate
        {
            widgetMode = !widgetMode;
            miWidget.Checked = widgetMode;
            SaveWidgetSetting(widgetMode);
            Render();
        };
        menu.Items.Add(miWidget);
        menu.Items.Add(MenuLook.Item("Diagn\u00f3stico", delegate
        {
            Thread t = new Thread(delegate() { Diag.Run(); });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }));
        menu.Items.Add(MenuLook.Item("Sair", delegate { widget.Close(); }));

        worker = new Thread(Work);
        worker.IsBackground = true;
        worker.Start();

        headset.Load();
        headset.Changed = delegate { ui.BeginInvoke(new Action(HeadsetChanged)); };
        headset.Start();
        HeadsetChanged();
    }

    void Quit()
    {
        quit = true;
        if (panel != null) panel.Close();
        headset.Stop();
        refresh.Set();
        foreach (NotifyIcon n in icons.Values) { n.Visible = false; n.Dispose(); }
        icons.Clear();
        ExitThread();
    }

    void Work()
    {
        SignalTracker tracker = new SignalTracker();
        while (!quit)
        {
            ui.BeginInvoke(new Action(delegate { busy = true; UpdatePanel(); }));
            List<Reading> rs;
            try { rs = Scanner.Scan(); } catch { rs = new List<Reading>(); }
            if (quit) return;
            List<string> ok = tracker.Update(rs);
            ui.BeginInvoke(new Action(delegate { Apply(rs, ok); }));
            refresh.WaitOne(tracker.NextWaitMs);
        }
    }

    void RefreshAll()
    {
        busy = true;
        UpdatePanel();
        refresh.Set(); headset.Reopen.Set();
    }

    // Abre o painel junto do widget (ou do icone clicado); clicar de novo fecha.
    void TogglePanel(Rectangle anchor)
    {
        if (panel != null) { panel.Close(); return; }
        if (panelClosed != 0 && Environment.TickCount - panelClosed < 300) return; // este clique foi o que fechou o painel
        panel = new Flyout(Theme.Now(), menu, anchor);
        panel.RefreshClicked = RefreshAll;
        panel.FormClosed += delegate
        {
            panel = null; panelClosed = Environment.TickCount;
            ui.BeginInvoke(new Action(delegate { GC.Collect(); })); // devolve a memoria do painel ja, em vez de esperar o app precisar
        };
        RefreshAll();
        panel.Show();
        panel.Activate();
    }

    void UpdatePanel()
    {
        if (panel != null) panel.SetData(view, "Atualizado " + Ago(scanned), busy);
    }

    static string Ago(DateTime t)
    {
        double m = (DateTime.Now - t).TotalMinutes;
        if (m < 1) return "agora";
        if (m < 60) return "h\u00e1 " + (int)m + " min";
        if (m < 60 * 24) return "h\u00e1 " + (int)(m / 60) + " h";
        return "h\u00e1 " + (int)(m / 60 / 24) + " d";
    }

    // Texto pequeno do cartao
    static string StatusOf(Reading r, bool ok, bool low, bool isHs)
    {
        if (ok) return r.Charging ? "Carregando" : low ? "Bateria fraca" : "Conectado";
        return (isHs ? "Desligado" : "Sem sinal") + (r.When == DateTime.MinValue ? "" : " \u00b7 lido " + Ago(r.When));
    }

    void Apply(List<Reading> rs, List<string> ok)
    {
        if (quit) return;
        present = ok;
        busy = false; scanned = DateTime.Now;
        foreach (Reading r in rs)
        {
            Reading old;
            if (r.Pct <= 0 && last.TryGetValue(r.Key, out old)) r.Pct = old.Pct; // so disse que esta carregando: vale a ultima %
            r.When = scanned;
            last[r.Key] = r;
        }
        Render();
    }

    void HeadsetChanged()
    {
        if (quit) return;
        if (headset.Pct > 0)
        {
            last[HS] = new Reading(HS, headset.Pct, headset.Charging, Kind.Headset);
            last[HS].When = headset.LastRead;
        }
        Render();
    }

    void Render()
    {
        shown.Clear();
        RenderItems();
        foreach (string key in new List<string>(icons.Keys)) if (!shown.Contains(key)) RemoveIcon(key);
        UpdatePanel();
        WarnLow();
    }

    static string PctText(Reading r) { return r.Pct > 0 ? r.Pct + "%" : "--"; }

    bool HasSignal(string key) { return key == HS ? headset.Connected : present.Contains(key); }

    // Avisa uma vez quando a bateria fica fraca; so volta a avisar depois de carregar.
    void WarnLow()
    {
        string first = null;
        StringBuilder sb = new StringBuilder();
        foreach (KeyValuePair<string, Reading> kv in last)
        {
            Reading r = kv.Value;
            if (!HasSignal(kv.Key) || r.Pct <= 0) continue;
            if (r.Charging || r.Pct >= LOW + 5) warned.Remove(kv.Key);
            else if (r.Pct <= LOW && !warned.Contains(kv.Key))
            {
                warned.Add(kv.Key);
                if (first == null) first = kv.Key;
                sb.AppendLine(kv.Key + ": " + r.Pct + "%");
            }
        }
        if (first == null) return;
        icons[widgetMode ? "app" : first].ShowBalloonTip(10000, "Bateria fraca", sb.ToString().TrimEnd(), ToolTipIcon.Warning);
    }

    void RenderItems()
    {
        bool hsWait = headset.Present && !last.ContainsKey(HS);
        bool empty = last.Count == 0 && !hsWait;
        List<WidgetItem> items = view = new List<WidgetItem>();
        Color blue = Color.FromArgb(80, 150, 255);
        Color gray = Color.FromArgb(140, 140, 140);
        Color red = Color.FromArgb(240, 70, 70);

        if (empty)
        {
            widget.Suppress();
            if (widgetMode) Show("app", "", gray, "Nenhum dispositivo com bateria encontrado");
            else Show(NONE, "--", gray, "Nenhum dispositivo com bateria encontrado");
            return;
        }

        if (hsWait)
        {
            WidgetItem w = new WidgetItem(); w.Kind = Kind.Headset; w.Pct = 0; w.Active = false;
            w.Name = HS; w.Status = "Ligue o fone para ler";
            items.Add(w);
            if (!widgetMode) Show(HS, "--", gray, "HyperX Cloud III: aguardando leitura (ligue o fone)");
        }
        foreach (KeyValuePair<string, Reading> kv in last)
        {
            Reading r = kv.Value;
            bool isHs = kv.Key == HS;
            bool ok = HasSignal(kv.Key);
            bool low = ok && r.Pct > 0 && r.Pct <= LOW;
            Color c = !ok ? gray : low ? red : blue;
            string tip = kv.Key + ": " + PctText(r) + (r.Charging ? " (carregando)" : "") +
                (ok ? "" : (isHs ? " (desligado, \u00faltima leitura)" : " (sem sinal)"));
            WidgetItem w = new WidgetItem();
            w.Kind = r.Kind; w.Pct = r.Pct; w.Active = ok; w.Low = low; w.Charging = ok && r.Charging;
            w.Name = kv.Key; w.Status = StatusOf(r, ok, low, isHs);
            items.Add(w);
            if (!widgetMode) Show(kv.Key, r.Pct > 0 ? r.Pct.ToString() : "--", c, tip);
        }

        items.Sort(delegate(WidgetItem x, WidgetItem y) { return x.Kind.CompareTo(y.Kind); });
        if (widgetMode)
        {
            StringBuilder sb = new StringBuilder("Bateria");
            foreach (KeyValuePair<string, Reading> kv in last) sb.Append("  |  " + kv.Key + " " + PctText(kv.Value));
            Show("app", "", blue, sb.ToString());
            widget.SetItems(items);
        }
        else widget.Suppress();
    }

    void RemoveIcon(string key)
    {
        NotifyIcon n;
        if (icons.TryGetValue(key, out n)) { n.Visible = false; n.Dispose(); icons.Remove(key); }
    }

    void Show(string key, string text, Color c, string tip)
    {
        shown.Add(key);
        NotifyIcon n;
        if (!icons.TryGetValue(key, out n))
        {
            n = new NotifyIcon();
            n.ContextMenuStrip = menu;
            n.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) TogglePanel(new Rectangle(Cursor.Position, Size.Empty));
            };
            n.Visible = true;
            icons[key] = n;
        }
        Icon old = n.Icon;
        n.Icon = key == "app" ? MakeBatteryIcon(c) : MakeIcon(text, c);
        if (tip.Length > 63) tip = tip.Substring(0, 63);
        n.Text = tip;
        if (old != null) old.Dispose();
    }

    public static bool LightTaskbar()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                return v is int && (int)v == 1;
            }
        }
        catch { return false; }
    }

    static Icon MakeBatteryIcon(Color c)
    {
        int s = SystemInformation.SmallIconSize.Width;
        if (s < 16) s = 16;
        using (Bitmap bmp = new Bitmap(s, s))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float w = Math.Max(1.5f, s / 10f);
            float bw = s * 0.82f, by = s * 0.28f, bh = s * 0.44f;
            using (Pen p = new Pen(c, w))
            using (SolidBrush b = new SolidBrush(c))
            {
                g.DrawRectangle(p, 1f + w / 2f, by, bw, bh);
                g.FillRectangle(b, 1f + w + bw + 0.5f, by + bh * 0.3f, s * 0.07f, bh * 0.4f);
                g.FillRectangle(b, 1f + w * 2f, by + w + 1f, (bw - w * 2f) * 0.6f, bh - w * 2f - 2f);
            }
            IntPtr h = bmp.GetHicon();
            Icon ic = (Icon)Icon.FromHandle(h).Clone();
            Native.DestroyIcon(h);
            return ic;
        }
    }

    // O numero ocupa o icone todo; uma barra fina embaixo mostra o nivel na cor do estado.
    static Icon MakeIcon(string text, Color accent)
    {
        int s = SystemInformation.SmallIconSize.Width;
        if (s < 16) s = 16;
        bool light = LightTaskbar();
        Color fg = accent;
        int pct = 0;
        int.TryParse(text, out pct);
        float barH = Math.Max(2f, s / 8f);
        using (Bitmap bmp = new Bitmap(s, s))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            // barra de nivel
            using (SolidBrush track = new SolidBrush(Color.FromArgb(70, 128, 128, 128)))
            using (SolidBrush fill = new SolidBrush(accent))
            {
                g.FillRectangle(track, 0, s - barH, s, barH);
                g.FillRectangle(fill, 0, s - barH, s * Math.Max(0, Math.Min(100, pct)) / 100f, barH);
            }
            // numero grande
            float area = s - barH;
            using (Font f = new Font("Segoe UI", area * 1.02f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush tb = new SolidBrush(fg))
            {
                StringFormat sf = StringFormat.GenericTypographic;
                SizeF sz = g.MeasureString(text, f, 1000, sf);
                float sx = Math.Min(1f, (s - 0.5f) / sz.Width);
                g.TranslateTransform(s / 2f, area / 2f + area * 0.06f);
                g.ScaleTransform(sx, 1f);
                g.DrawString(text, f, tb, -sz.Width / 2f, -sz.Height / 2f, sf);
            }
            IntPtr h = bmp.GetHicon();
            Icon ic = (Icon)Icon.FromHandle(h).Clone();
            Native.DestroyIcon(h);
            return ic;
        }
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        try { Native.SetProcessDPIAware(); } catch { }
        string a = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        if (a == "--diag")
        {
            Application.EnableVisualStyles();
            Diag.Run();
            return;
        }

        bool created;
        Mutex m = new Mutex(true, "Global\\BatteryLiveExe", out created);
        if (!created) { Widget.AskToShow(); return; }
        Application.EnableVisualStyles();
        Application.Run(new TrayApp());
        GC.KeepAlive(m);
    }
}
