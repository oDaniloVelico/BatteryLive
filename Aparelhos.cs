// Leitura da bateria por marca. O HyperX Cloud III Wireless fica em BateriaTray.cs (HeadsetMonitor).
// Cada driver so fala com VID/PID e interface conhecidos, e so envia pedidos de leitura.
// Testado em aparelho de verdade: Logitech. Os outros seguem protocolos publicados e foram testados com respostas simuladas.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

static class Scanner
{
    // Trocados nos testes por aparelhos simulados
    public static Func<HidInfo, bool, IHid> Open = delegate(HidInfo i, bool features) { return HidDev.Open(i, features); };
    public static Func<List<HidInfo>> ListHid = HidEnum.List;
    public static Action<string> Trace;   // ligado pelo Diagnostico

    delegate void Driver(List<HidInfo> hid, List<Reading> res);
    static readonly Driver[] drivers = {
        Logitech.Scan, Razer.Scan, Compx.Scan, RedragonM999.Scan, AttackShark.Scan, Jbl.Scan, Bluetooth.Scan, HeadsetControl.Scan
    };
    static readonly object gate = new object();

    public static List<Reading> Scan()
    {
        lock (gate)
        {
            List<Reading> all = new List<Reading>();
            List<HidInfo> hid = ListHid();
            foreach (Driver d in drivers)
            {
                List<Reading> res = new List<Reading>();
                try { d(hid, res); }
                catch (Exception e) { Log(d.Method.DeclaringType.Name + " falhou: " + e.Message); } // uma marca nao derruba as outras
                // o mesmo aparelho pode aparecer por dois caminhos (cabo e dongle, HID++ e Bluetooth): vale o primeiro
                foreach (Reading r in res) if (!Has(all, r.Key)) all.Add(r);
            }
            return all;
        }
    }

    public static bool Has(List<Reading> rs, string key)
    {
        return rs.Exists(delegate(Reading r) { return string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase); });
    }

    public static void Log(string s) { Action<string> t = Trace; if (t != null) t(s); }

    public static void Log(string who, byte[] r)
    {
        if (Trace == null) return;
        if (r == null) { Log(who + " sem resposta"); return; }
        Log(who + " " + BitConverter.ToString(r, 0, Math.Min(r.Length, 24)).Replace('-', ' '));
    }

    // Le ate o prazo, ate aparecer o relatorio procurado. null = nao veio.
    public static byte[] ReadUntil(IHid d, int timeoutMs, Predicate<byte[]> wanted)
    {
        int deadline = Environment.TickCount + timeoutMs;
        while (true)
        {
            int left = deadline - Environment.TickCount;
            if (left <= 0) return null;
            byte[] r = d.Read(left);
            if (r != null && wanted(r)) return r;
            if (r == null) Thread.Sleep(10); // erro imediato (aparelho removido) nao pode virar laco apertado
        }
    }
}

// ====================== Logitech (HID++ 2.0) ======================
static class Logitech
{
    public static void Scan(List<HidInfo> hid, List<Reading> res)
    {
        foreach (HidInfo i in hid)
        {
            if (i.Vid != 0x046D || i.UsagePage < 0xFF00 || i.OutLen != 20 || i.InLen != 20) continue;
            using (IHid dev = Scanner.Open(i, false))
            {
                if (dev == null) continue;
                Hidpp hp = new Hidpp(dev);
                foreach (byte di in hp.Awake(500))
                {
                    int pct; bool chg;
                    if (!hp.ReadBattery(di, out pct, out chg)) continue;
                    string name = hp.ReadName(di) ?? "Logitech " + di;
                    if (!Scanner.Has(res, name)) res.Add(new Reading(name, pct, chg, hp.ReadKind(di)));
                }
            }
        }
    }
}

// ====================== Razer (mouses) ======================
// Relatorio "feature" de 90 bytes (+ 1 do id 0): [1] estado, [2] transacao, [6] tamanho, [7] classe, [8] comando,
// [9..] dados, [89] XOR de 3..88. Classe 07: comando 80 = bateria (dado 1, 0..255), 84 = carregando (dado 1).
// O id de transacao muda conforme o modelo; com o errado o mouse so responde que nao entendeu.
static class Razer
{
    const int LEN = 91;
    static readonly byte[] txIds = { 0x1F, 0x3F, 0xFF };
    static readonly Dictionary<ushort, byte> known = new Dictionary<ushort, byte>(); // transacao que funcionou em cada PID

    // Modelos sem fio e o mesmo mouse no cabo
    static readonly Dictionary<ushort, string> names = Table(
        "0024 0025 Mamba 2012|0032 Ouroboros|0044 0045 Mamba|0059 005A 006F 0070 Lancehead|0062 Atheris|0072 0073 Mamba Wireless|" +
        "0077 0080 Pro Click|007A 007B Viper Ultimate|007C 007D DeathAdder V2 Pro|0083 Basilisk X HyperSpeed|0086 0088 Basilisk Ultimate|" +
        "008F 0090 Naga Pro|0094 00E0 Orochi V2|009A Pro Click Mini|009C DeathAdder V2 X HyperSpeed|009E 009F Viper Mini SE|" +
        "00A5 00A6 Viper V2 Pro|00A7 00A8 Naga V2 Pro|00AA 00AB 00CC 00CD 00D6 00D7 Basilisk V3 Pro|00AF 00B0 Cobra Pro|" +
        "00B3 HyperPolling Dongle|00B4 Naga V2 HyperSpeed|00B6 00B7 00C2 00C3 DeathAdder V3 Pro|00B8 Viper V3 HyperSpeed|" +
        "00B9 Basilisk V3 X HyperSpeed|00BE 00BF DeathAdder V4 Pro|00C0 00C1 00DE 00DF Viper V3 Pro|00C4 00C5 DeathAdder V3 HyperSpeed|" +
        "00C7 00C8 Pro Click V2 Vertical|00D0 00D1 Pro Click V2|00D3 00D4 Basilisk Mobile|00DA 00DB Cobra HyperSpeed|00E5 00E6 Viper V4 Pro");

    static Dictionary<ushort, string> Table(string s)
    {
        Dictionary<ushort, string> t = new Dictionary<ushort, string>();
        foreach (string item in s.Split('|'))
        {
            string rest = item;
            List<ushort> pids = new List<ushort>();
            while (rest.StartsWith("00")) { pids.Add(Convert.ToUInt16(rest.Substring(0, 4), 16)); rest = rest.Substring(5); }
            foreach (ushort p in pids) t.Add(p, "Razer " + rest);
        }
        return t;
    }

    public static void Scan(List<HidInfo> hid, List<Reading> res)
    {
        foreach (HidInfo i in hid)
        {
            string name;
            if (i.Vid != 0x1532 || i.FeatLen != LEN || !names.TryGetValue(i.Pid, out name) || Scanner.Has(res, name)) continue;
            using (IHid d = Scanner.Open(i, true))
            {
                int pct; bool chg;
                if (d != null && Read(d, i.Pid, name, out pct, out chg)) res.Add(new Reading(name, pct, chg, Kind.Mouse));
            }
        }
    }

    static bool Read(IHid d, ushort pid, string name, out int pct, out bool chg)
    {
        pct = 0; chg = false;
        List<byte> order = new List<byte>(txIds);
        byte good;
        if (known.TryGetValue(pid, out good)) { order.Remove(good); order.Insert(0, good); }
        foreach (byte tx in order)
        {
            byte[] r = Ask(d, tx, 0x80);
            Scanner.Log(name + " bateria (" + tx.ToString("X2") + ")", r);
            if (r == null) continue;
            if (r[1] == 4) return false;   // o dongle respondeu que o mouse esta desligado ou longe
            if (r[1] != 2) continue;       // 3 = falha, 5 = nao entendeu
            pct = (r[10] * 100 + 127) / 255;
            if (pct == 0) return false;    // dormindo
            known[pid] = tx;
            r = Ask(d, tx, 0x84);
            Scanner.Log(name + " carga", r);
            chg = r != null && r[1] == 2 && r[10] != 0;
            return true;
        }
        return false;
    }

    static byte[] Ask(IHid d, byte tx, byte cmd)
    {
        byte[] q = new byte[LEN];
        q[2] = tx; q[6] = 2; q[7] = 7; q[8] = cmd;
        for (int k = 3; k <= 88; k++) q[89] ^= q[k];
        if (!d.SetFeature(q)) return null;
        for (int t = 0; t < 10; t++)
        {
            Thread.Sleep(40);
            byte[] r = d.GetFeature(0);
            if (r == null || r.Length < LEN) return null;
            if (r[1] >= 2 && r[7] == 7 && r[8] == cmd) return r; // 0 e 1 = ainda processando
        }
        return null;
    }
}

// ====================== Compx (Redragon, VXE e outros) ======================
// Relatorios de 17 bytes que somam 55 (hex). Pedido 08 04; resposta: [6] %, [7] carregando, [8..9] mV. Dormindo vem zerada.
// O Redragon M913 (25A7:FA07/FA08) usa o mesmo pedido por "feature", responde em outra interface e com nivel de 0 a 10.
static class Compx
{
    const int LEN = 17;

    public static void Scan(List<HidInfo> hid, List<Reading> res)
    {
        foreach (HidInfo i in hid)
        {
            if (i.Vid != 0x3554 && i.Vid != 0x248A && i.Vid != 0x25A7) continue;
            string name = NameOf(i);
            if (Scanner.Has(res, name)) continue;
            byte[] r;
            bool m913 = name == "Redragon M913";
            if (m913)
            {
                if (!On(i, "mi_01&col07")) continue;
                HidInfo input = hid.Find(delegate(HidInfo x) { return x.Vid == i.Vid && x.Pid == i.Pid && On(x, "mi_01&col05"); });
                if (input == null) continue;
                using (IHid rd = Scanner.Open(input, false))  // aberto antes do pedido, para a resposta ficar guardada
                using (IHid wr = Scanner.Open(i, true))
                {
                    if (rd == null || wr == null || !wr.SetFeature(Query())) continue;
                    r = Scanner.ReadUntil(rd, 1800, delegate(byte[] b) { return Valid(b, 9); });
                }
            }
            else
            {
                if (i.UsagePage != 0xFF02 || i.Usage != 2 || i.InLen != LEN || i.OutLen != LEN) continue;
                using (IHid d = Scanner.Open(i, false))
                {
                    if (d == null || !d.Write(Query())) continue;
                    r = Scanner.ReadUntil(d, 600, delegate(byte[] b) { return Valid(b, 8); });
                }
            }
            Scanner.Log(name + " " + i.Pid.ToString("X4"), r);
            if (r == null || r[6] == 0) continue;
            int pct = m913 ? r[6] * 10 : r[6];
            if (pct <= 100) res.Add(new Reading(name, pct, !m913 && r[7] != 0, Kind.Mouse));
        }
    }

    static bool On(HidInfo i, string part) { return i.Path.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; }

    static byte[] Query()
    {
        byte[] q = new byte[LEN];
        q[0] = 8; q[1] = 4; q[16] = 0x49;
        return q;
    }

    static bool Valid(byte[] r, byte id)
    {
        if (r.Length < LEN || r[0] != id || r[1] != 4) return false;
        int sum = 0;
        for (int k = 0; k < LEN; k++) sum += r[k];
        return (sum & 0xFF) == 0x55;
    }

    // O chip e usado por varias marcas e o nome USB costuma ser generico. O nome precisa ser igual no cabo e no dongle.
    static string NameOf(HidInfo i)
    {
        if (i.Vid == 0x25A7 && (i.Pid == 0xFA07 || i.Pid == 0xFA08)) return "Redragon M913";
        if (i.Vid == 0x3554 && (i.Pid == 0xF5D5 || i.Pid == 0xF55E || i.Pid == 0xF55F)) return "Redragon M916 PRO";
        if (i.Vid == 0x3554 && i.Pid == 0xF58E) return "VXE R1";
        return "Mouse sem fio";
    }
}

// ====================== Redragon M999 (chip Evision) ======================
// Pedido de 64 bytes: 04 <soma> 00 <cmd> <len> <endereco>. O comando 1A devolve a % no byte 8.
// Depois de ligar o receptor ele so responde se antes receber a mesma sequencia de leituras do programa oficial.
static class RedragonM999
{
    static readonly byte[][] init = {
        C(0xAA, 0, 0), C(0x01, 0, 0), C(0x03, 0x18, 0), C(0x03, 0x0A, 0x18), C(0x02, 0, 0),
        C(0x01, 0, 0), C(0x07, 0x18, 0), C(0x07, 0x18, 0x18), C(0x07, 0x18, 0x30), C(0x07, 0x18, 0x48), C(0x07, 0x18, 0x60), C(0x07, 0x06, 0x78), C(0x02, 0, 0),
        C(0xAA, 0, 0), C(0x05, 0x01, 0), C(0x05, 0x18, 0), C(0x05, 0x18, 0x18), C(0x05, 0x18, 0x30), C(0x05, 0x0F, 0x48), C19(), C(0xAA, 0, 0)
    };
    static int lastInit;
    static bool didInit;

    static byte[] C(byte cmd, byte len, byte addr)
    {
        byte[] q = new byte[64];
        q[0] = 4; q[1] = (byte)(cmd + len + addr); q[3] = cmd; q[4] = len; q[5] = addr;
        return q;
    }

    static byte[] C19() { byte[] q = C(0x19, 0, 0); q[1] = 0; return q; } // o programa oficial manda este sem a soma

    public static void Scan(List<HidInfo> hid, List<Reading> res)
    {
        const string name = "Redragon M999";
        foreach (HidInfo i in hid)
        {
            if (i.Vid != 0x320F || i.Pid != 0x226F || i.InLen != 64 || i.OutLen != 64 ||
                i.Path.IndexOf("mi_01&col02", StringComparison.OrdinalIgnoreCase) < 0) continue;
            using (IHid d = Scanner.Open(i, false))
            {
                if (d == null) continue;
                Ask(d, C(0xAA, 0, 0), 500);
                byte[] r = Ask(d, C(0x1A, 2, 0), 1000);
                Scanner.Log(name, r);
                // com o mouse desligado a resposta tambem vem zerada: nao repete a sequencia toda hora
                if ((r == null || r[8] == 0) && (!didInit || Environment.TickCount - lastInit > 5 * 60 * 1000))
                {
                    didInit = true; lastInit = Environment.TickCount;
                    foreach (byte[] q in init) Ask(d, q, 300);
                    r = Ask(d, C(0x1A, 2, 0), 1000);
                    Scanner.Log(name + " apos iniciar", r);
                }
                if (r != null && r[8] > 0 && r[8] <= 100) { res.Add(new Reading(name, r[8], false, Kind.Mouse)); return; }
            }
        }
    }

    static byte[] Ask(IHid d, byte[] q, int timeoutMs)
    {
        if (!d.Write(q)) return null;
        return Scanner.ReadUntil(d, timeoutMs, delegate(byte[] r) { return r.Length > 8 && r[0] == 4 && r[3] == q[3]; });
    }
}

// ====================== Attack Shark (X3, X6, X11, R1) ======================
// So escuta: o mouse avisa sozinho a cada poucos segundos. 03 <modelo> 40 <estado> <pct>; estado 1 = uso, 2 = completo, 3 = carregando.
static class AttackShark
{
    static string ByModel(byte id)
    {
        switch (id)
        {
            case 0x55: return "Attack Shark X11";
            case 0xBE: return "Attack Shark X11 Pro";
            case 0x07: return "Attack Shark X11 SE";
            case 0x10: return "Attack Shark R1";
            case 0x85: return "Attack Shark X6";
            case 0x4D: return "Attack Shark X3";
            default: return "Attack Shark";
        }
    }

    // Nome pelo PID quando esta no cabo; null = dongle, o nome vem do aviso. "" = nao e um destes.
    static string Wired(ushort pid)
    {
        switch (pid)
        {
            case 0xFA55: return "Attack Shark X11";
            case 0xFA61: return "Attack Shark R1";
            case 0xFA50: return "Attack Shark X3";
            case 0xFA56: return "Attack Shark X6";
            case 0xFA60: case 0xFA62: return null;
            default: return "";
        }
    }

    public static void Scan(List<HidInfo> hid, List<Reading> res)
    {
        foreach (HidInfo i in hid)
        {
            if (i.Vid != 0x1D57 || i.UsagePage != 0x000A || i.InLen < 5) continue;
            string cable = Wired(i.Pid);
            if (cable == "") continue;
            using (IHid d = Scanner.Open(i, false))
            {
                if (d == null) continue;
                byte[] r = Scanner.ReadUntil(d, 7000, delegate(byte[] b) { return b.Length >= 5 && b[0] == 3 && b[2] == 0x40; });
                Scanner.Log("Attack Shark " + i.Pid.ToString("X4"), r);
                if (r == null) continue;
                string name = cable ?? ByModel(r[1]);
                bool full = r[3] == 2;
                int pct = r[1] == 0x85 && r[4] <= 10 ? r[4] * 10 : r[4]; // o X6 usa escala de 0 a 10
                if (full) pct = 100;
                else if (cable != null || pct > 100) pct = 0;            // no cabo so informa que esta carregando
                bool chg = !full && (cable != null || r[3] == 3);
                if ((pct > 0 || chg) && !Scanner.Has(res, name)) res.Add(new Reading(name, pct, chg, Kind.Mouse));
            }
        }
    }
}

// ====================== JBL Quantum (dongle 2.4G) ======================
static class Jbl
{
    public static void Scan(List<HidInfo> hid, List<Reading> res)
    {
        foreach (HidInfo i in hid)
        {
            if (i.Vid != 0x0ECB) continue;
            if (i.Pid == 0x2125 && i.UsagePage == 0xFF12 && i.FeatLen >= 11 && i.InLen >= 16) Quantum650(i, res);
            else if (i.Pid == 0x2115 && i.UsagePage >= 0xFF00 && i.FeatLen >= 2) Quantum360(i, res);
        }
    }

    // Pedido 88 00 DD ... 0D 00; resposta 86 00 DD ... 0D 00 .. .. <carregando no bit 7 + pct>
    static void Quantum650(HidInfo i, List<Reading> res)
    {
        const string name = "JBL Quantum 650";
        if (Scanner.Has(res, name)) return;
        using (IHid d = Scanner.Open(i, false))
        {
            if (d == null || !d.SetFeature(new byte[] { 0x88, 0, 0xDD, 1, 0, 1, 0, 2, 0, 0x0D, 0 })) return;
            byte[] r = Scanner.ReadUntil(d, 1000, delegate(byte[] b)
            {
                return b.Length >= 16 && b[0] == 0x86 && b[1] == 0 && b[2] == 0xDD && b[11] == 0x0D && b[12] == 0;
            });
            Scanner.Log(name, r);
            if (r == null || (r[10] & 0x80) != 0) return; // fone desligado
            int pct = r[15] & 0x7F;
            if (pct > 0 && pct <= 100) res.Add(new Reading(name, pct, (r[15] & 0x80) != 0, Kind.Headset));
        }
    }

    // Relatorios "feature" 68 = fone ligado, 49 = %. O dongle nao informa a carga.
    static void Quantum360(HidInfo i, List<Reading> res)
    {
        const string name = "JBL Quantum 360";
        if (Scanner.Has(res, name)) return;
        using (IHid d = Scanner.Open(i, true))
        {
            if (d == null) return;
            byte[] link = d.GetFeature(0x68), bat = d.GetFeature(0x49);
            Scanner.Log(name + " ligado", link);
            Scanner.Log(name + " bateria", bat);
            if (link != null && bat != null && link[1] == 1 && bat[1] > 0 && bat[1] <= 100)
                res.Add(new Reading(name, bat[1], false, Kind.Headset));
        }
    }
}

// ====================== Bluetooth ======================
// O Windows guarda a % que o aparelho informou. Ela fica la mesmo depois de desconectar, entao so vale com o aparelho conectado.
class BtNode
{
    public string Id, Name, Category;
    public int Pct;
    public bool Charging, Connected;
}

static class Bluetooth
{
    [StructLayout(LayoutKind.Sequential)]
    struct PropKey { public Guid Fmt; public uint Pid; public PropKey(string g, uint p) { Fmt = new Guid(g); Pid = p; } }
    [StructLayout(LayoutKind.Sequential)]
    struct DevInfo { public int Size; public Guid Class; public uint Inst; public IntPtr Reserved; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetClassDevsW")]
    static extern IntPtr SetupDiGetClassDevs(IntPtr cls, string enumerator, IntPtr hwnd, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DevInfo d);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref DevInfo d, ref PropKey key, out uint type, byte[] buf, int size, out int required, uint flags);

    static readonly PropKey KPct = new PropKey("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
    static readonly PropKey KCharging = new PropKey("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 3);
    static readonly PropKey KConnected = new PropKey("83DA6326-97A6-4088-9453-A1923F573B29", 15);
    static readonly PropKey KName = new PropKey("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14);
    static readonly PropKey KId = new PropKey("78C34FC8-104A-4ACA-9EA4-524D52996E57", 256);
    static readonly PropKey KCategory = new PropKey("78C34FC8-104A-4ACA-9EA4-524D52996E57", 90);

    public static Func<List<BtNode>> Source = delegate
    {
        List<BtNode> all = Nodes("BTHENUM");   // Bluetooth classico (fones)
        all.AddRange(Nodes("BTHLE"));          // Bluetooth LE (mouses, teclados, controles)
        return all;
    };

    public static List<BtNode> Nodes(string enumerator)
    {
        List<BtNode> res = new List<BtNode>();
        IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, enumerator, IntPtr.Zero, 6); // PRESENT | ALLCLASSES
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return res;
        try
        {
            for (uint i = 0; ; i++)
            {
                DevInfo d = new DevInfo();
                d.Size = Marshal.SizeOf(typeof(DevInfo));
                if (!SetupDiEnumDeviceInfo(set, i, ref d)) break;
                BtNode n = new BtNode();
                n.Id = Text(set, ref d, KId);
                if (n.Id == null) continue;
                n.Name = Text(set, ref d, KName);
                n.Category = Text(set, ref d, KCategory);
                n.Pct = Byte(set, ref d, KPct, 3);
                n.Charging = Byte(set, ref d, KCharging, 0x11) != 0;
                n.Connected = Byte(set, ref d, KConnected, 0x11) != 0;
                res.Add(n);
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(set); }
        return res;
    }

    static byte[] Get(IntPtr set, ref DevInfo d, PropKey key, out uint type)
    {
        int n;
        byte[] b = new byte[1024];
        if (!SetupDiGetDevicePropertyW(set, ref d, ref key, out type, b, b.Length, out n, 0)) return null;
        Array.Resize(ref b, n);
        return b;
    }

    // Texto ou lista de textos (separados por espaco)
    static string Text(IntPtr set, ref DevInfo d, PropKey key)
    {
        uint type;
        byte[] b = Get(set, ref d, key, out type);
        return b == null ? null : Encoding.Unicode.GetString(b).Replace('\0', ' ').Trim();
    }

    static int Byte(IntPtr set, ref DevInfo d, PropKey key, uint wantedType)
    {
        uint type;
        byte[] b = Get(set, ref d, key, out type);
        return b != null && b.Length > 0 && type == wantedType ? b[0] : 0;
    }

    public static void Scan(List<HidInfo> hid, List<Reading> res)
    {
        // Um aparelho tem varios nos (o proprio e um por servico): junta pelo endereco, que esta no id de todos
        List<string> addrs = new List<string>();
        Dictionary<string, List<BtNode>> by = new Dictionary<string, List<BtNode>>();
        foreach (BtNode n in Source())
        {
            Match m = Regex.Match(n.Id.ToUpperInvariant(), @"(?:DEV_|&)([0-9A-F]{12})(?:_|\\|$)");
            if (!m.Success) continue;
            string a = m.Groups[1].Value;
            if (!by.ContainsKey(a)) { by[a] = new List<BtNode>(); addrs.Add(a); }
            by[a].Add(n);
        }
        foreach (string a in addrs)
        {
            BtNode bat = by[a].Find(delegate(BtNode n) { return n.Pct > 0 && n.Pct <= 100; });
            if (bat == null) continue;
            BtNode self = by[a].Find(delegate(BtNode n) { return n.Id.IndexOf(@"\DEV_", StringComparison.OrdinalIgnoreCase) >= 0 && !string.IsNullOrEmpty(n.Name); });
            string name = self != null ? self.Name : Regex.Replace(bat.Name ?? "", @"\s+Hands-Free.*$", "");
            if (name == "") name = "Bluetooth";
            bool on = by[a].Exists(delegate(BtNode n) { return n.Connected; });
            string cat = "";
            foreach (BtNode n in by[a]) cat += " " + n.Category;
            int kind = KindOf(a, bat, name, cat, hid);
            Scanner.Log("Bluetooth " + name + ": " + bat.Pct + "%" + (bat.Charging ? " carregando" : "") + (on ? " conectado" : " desconectado") + " tipo " + kind + " categoria" + cat);
            if (on && kind >= 0) res.Add(new Reading(name, bat.Pct, bat.Charging, kind));
        }
    }

    // -1 = celular ou computador pareado, que nao interessa aqui
    static int KindOf(string addr, BtNode bat, string name, string cat, List<HidInfo> hid)
    {
        if (bat.Id.IndexOf("{0000111F", StringComparison.OrdinalIgnoreCase) >= 0) return -1; // servico "telefone"
        if (Regex.IsMatch(cat, @"\.Phone\b|\bComputer\b", RegexOptions.IgnoreCase)) return -1;
        if (bat.Id.IndexOf("{0000111E", StringComparison.OrdinalIgnoreCase) >= 0) return Kind.Headset; // servico "viva-voz"
        int k = ByWords(cat);
        if (k != Kind.Other) return k;
        // Bluetooth LE: o caminho HID traz o endereco, e a primeira colecao diz o que o aparelho e
        List<HidInfo> own = hid.FindAll(delegate(HidInfo i)
        {
            return i.UsagePage == 1 && (i.Usage == 2 || i.Usage == 6) && i.Path.IndexOf(addr, StringComparison.OrdinalIgnoreCase) >= 0;
        });
        own.Sort(delegate(HidInfo x, HidInfo y) { return string.CompareOrdinal(x.Path, y.Path); });
        if (own.Count > 0) return own[0].Usage == 2 ? Kind.Mouse : Kind.Keyboard;
        return ByWords(name);
    }

    static int ByWords(string s)
    {
        if (Regex.IsMatch(s, "mouse|mice", RegexOptions.IgnoreCase)) return Kind.Mouse;
        if (Regex.IsMatch(s, "keyboard|teclado|keys", RegexOptions.IgnoreCase)) return Kind.Keyboard;
        if (Regex.IsMatch(s, "head|ear|buds|pods|audio|speaker|fone", RegexOptions.IgnoreCase)) return Kind.Headset;
        return Kind.Other;
    }
}

// ====================== Outros fones, pelo HeadsetControl ======================
// Programa separado (GPL v3, https://github.com/Sapd/HeadsetControl), instalado ao lado do BateriaTray.exe.
// Le fones Logitech, Corsair, SteelSeries, HyperX, Sony e outros.
static class HeadsetControl
{
    public static string Exe = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "headsetcontrol.exe");
    public static string Args = "-b -o env";
    static string emptyWith; // aparelhos USB presentes quando ele nao achou nenhum fone

    public static void Scan(List<HidInfo> hid, List<Reading> res)
    {
        // Sem fone conhecido entre os mesmos aparelhos de antes, nao ha por que abrir o programa de novo
        List<string> paths = new List<string>();
        foreach (HidInfo i in hid) paths.Add(i.Path);
        paths.Sort(StringComparer.Ordinal);
        string now = string.Join("|", paths.ToArray());
        if (now == emptyWith || !File.Exists(Exe)) return;
        string text = Run();
        if (text == null) { Scanner.Log("HeadsetControl nao terminou"); return; }
        emptyWith = Parse(text, res) == 0 ? now : null;
    }

    static string Run()
    {
        ProcessStartInfo si = new ProcessStartInfo(Exe, Args);
        si.UseShellExecute = false; si.CreateNoWindow = true;
        si.RedirectStandardOutput = true; si.StandardOutputEncoding = Encoding.UTF8;
        StringBuilder sb = new StringBuilder();
        using (Process p = new Process())
        {
            p.StartInfo = si;
            p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null) sb.AppendLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine();
            if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } return null; }
            p.WaitForExit(); // espera chegar o resto do texto
        }
        return sb.ToString();
    }

    // Linhas NOME=valor. Devolve quantos fones o programa encontrou (-1 = resposta estranha), com ou sem bateria.
    public static int Parse(string text, List<Reading> res)
    {
        Dictionary<string, string> v = new Dictionary<string, string>();
        foreach (string line in text.Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (eq > 0) v[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim().Trim('"');
        }
        string s;
        int count;
        if (!v.TryGetValue("DEVICE_COUNT", out s) || !int.TryParse(s, out count)) return -1;
        Scanner.Log("HeadsetControl: " + count + " fone(s)");
        for (int i = 0; i < count; i++)
        {
            string name, st, lv;
            if (!v.TryGetValue("DEVICE_" + i, out name) || !v.TryGetValue("DEVICE_" + i + "_BATTERY_STATUS", out st)) continue;
            int pct;
            if (!v.TryGetValue("DEVICE_" + i + "_BATTERY_LEVEL", out lv) || !int.TryParse(lv, out pct) || pct < 0 || pct > 100) pct = 0;
            Scanner.Log("HeadsetControl " + name + ": " + st + " " + lv);
            bool chg = st == "BATTERY_CHARGING"; // carregando, a % pode nao vir
            if (chg || (st == "BATTERY_AVAILABLE" && pct > 0)) res.Add(new Reading(name, pct, chg, Kind.Headset));
        }
        return count;
    }
}
