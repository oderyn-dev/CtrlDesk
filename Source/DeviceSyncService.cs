using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace WorkCalendar
{
    internal sealed class DevicePeer
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string TokenHash { get; set; }
        public override string ToString() { return Name; }
    }
    internal sealed class DeviceParcel
    {
        public string Id { get; set; }
        public string Device { get; set; }
        public string Text { get; set; }
        public long Utc { get; set; }
        public bool ToPhone { get; set; }
        public string Receipt { get; set; }
    }
    internal sealed class DeviceConfig
    {
        public bool Enabled { get; set; }
        public string Address { get; set; }
        public int Port { get; set; }
        public string Certificate { get; set; }
        public string IdentityKey { get; set; }
        public List<DevicePeer> Peers { get; set; }
        public List<DeviceParcel> Parcels { get; set; }
    }
    internal sealed class DeviceRequest
    {
        internal string Method, Path, Bearer;
        internal Dictionary<string,string> Query;
        internal Dictionary<string,object> Body;
        internal string Field(string key)
        {
            object value;
            if (Body == null || !Body.TryGetValue(key,out value) || !(value is string)) throw new DeviceSyncError(400);
            return (string)value;
        }
        internal bool Flag(string key)
        {
            object value;
            if (Body == null || !Body.TryGetValue(key,out value) || !(value is bool)) throw new DeviceSyncError(400);
            return (bool)value;
        }
    }

    internal sealed partial class DeviceSyncService : IDisposable
    {
        internal const int DefaultPort = 37841;
        internal static DeviceSyncService Current { get; set; }
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CtrlDesk.DeviceSync.v1");
        private readonly object gate = new object();
        private readonly string path;
        private readonly PlannerStore planner;
        private readonly CloudLibrary cloud;
        private readonly Dispatcher ui;
        private readonly Func<DateTime> utc;
        private DeviceConfig config;
        private TcpListener listener;
        private X509Certificate2 certificate;
        private DeviceSyncData data;
        private string pin, grantHash;
        private DateTime grantExpiry;
        private Timer maintenance;
        private bool disposed, pendingDisable;
        private readonly HashSet<TcpClient> clients = new HashSet<TcpClient>();
        internal string Problem { get; private set; }
        internal event EventHandler Changed;

        internal DeviceSyncService(PlannerStore planner, CloudLibrary cloud, Dispatcher ui, string path, Func<DateTime> clock = null)
        {
            this.planner = planner; this.cloud = cloud; this.ui = ui; this.path = path;
            utc = clock ?? (() => DateTime.UtcNow);
            config = Empty();
            if (!File.Exists(path)) return;
            try
            {
                var clear = ProtectedData.Unprotect(File.ReadAllBytes(path),Entropy,DataProtectionScope.CurrentUser);
                try { config = CloudJson.Read<DeviceConfig>(Encoding.UTF8.GetString(clear)); }
                finally { Array.Clear(clear,0,clear.Length); }
                if (config == null || config.Peers == null || config.Parcels == null || String.IsNullOrEmpty(config.IdentityKey))
                    throw new InvalidDataException();
                if (config.Enabled)
                {
                    IPAddress address;
                    if (!IPAddress.TryParse(config.Address,out address) || !Permitted(address)) throw new InvalidDataException();
                    Start(address,config.Port,config);
                }
            }
            catch (Exception)
            {
                if (config == null || config.Peers == null || config.Parcels == null || String.IsNullOrEmpty(config.IdentityKey)) config = Empty();
                StopTransport();
                Problem = "기기 연결을 열 수 없습니다. 현재 Wi-Fi 주소를 선택해 다시 켜세요.";
            }
            ScheduleMaintenance();
        }
        private static DeviceConfig Empty()
        {
            return new DeviceConfig { Peers = new List<DevicePeer>(), Parcels = new List<DeviceParcel>(), Port = DefaultPort };
        }
        internal static IEnumerable<IPAddress> Addresses()
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
                .Where(a => Permitted(a) && !IPAddress.IsLoopback(a)).Distinct().ToArray();
        }
        private static bool Permitted(IPAddress ip)
        {
            if (ip == null || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            var a = ip.GetAddressBytes();
            return IPAddress.IsLoopback(ip) || a[0] == 10 || a[0] == 192 && a[1] == 168 ||
                a[0] == 172 && a[1] >= 16 && a[1] <= 31 || a[0] == 169 && a[1] == 254;
        }
        internal bool Enabled { get { lock (gate) return listener != null; } }
        internal bool Requested { get { lock (gate) return config.Enabled && !pendingDisable; } }
        internal string Host { get { lock (gate) return config.Address; } }
        internal int Port { get { lock (gate) return listener == null ? config.Port : ((IPEndPoint)listener.LocalEndpoint).Port; } }
        internal bool PairAvailable { get { lock (gate) return listener != null && grantHash != null && utc() < grantExpiry; } }
        internal DateTime PairExpiry { get { lock (gate) return grantExpiry; } }
        internal DevicePeer[] Peers()
        {
            lock (gate) return config.Peers.Select(p => new DevicePeer { Id=p.Id,Name=p.Name }).ToArray();
        }

        private static byte[] CreateCertificate()
        {
            using (var rsa = RSA.Create(2048))
            {
                var request = new CertificateRequest("CN=CtrlDesk device link",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,true));
                request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") },false));
                using (var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddYears(5)))
                    return cert.Export(X509ContentType.Pfx);
            }
        }

        private void Save(DeviceConfig next)
        {
            var bytes = Encoding.UTF8.GetBytes(CloudJson.Write(next));
            byte[] encrypted;
            try { encrypted = ProtectedData.Protect(bytes,Entropy,DataProtectionScope.CurrentUser); }
            finally { Array.Clear(bytes,0,bytes.Length); }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                { output.Write(encrypted,0,encrypted.Length); output.Flush(true); }
                if (File.Exists(path)) File.Replace(staged,path,null); else File.Move(staged,path);
                config = next;
            }
            finally { if (File.Exists(staged)) File.Delete(staged); }
        }

        // Keep expired text off disk while CtrlDesk runs and recover the selected address after a Wi-Fi reconnect.
        private void ScheduleMaintenance()
        {
            if (disposed) return;
            if (!config.Enabled && config.Parcels.Count == 0)
            {
                if (maintenance != null) maintenance.Dispose();
                maintenance = null;
            }
            else if (maintenance == null) maintenance = new Timer(Maintain,null,1000,60000);
        }
        private void Maintain(object unused)
        {
            lock (gate)
            {
                if (disposed) return;
                try
                {
                    if (pendingDisable)
                    {
                        var next = Copy(); next.Enabled = false; Save(next); pendingDisable = false; Notify();
                    }
                    if (config.Parcels.Any(p => p.Utc <= utc().AddHours(-24).Ticks)) { Save(Copy()); Notify(); }
                    if (config.Enabled && listener == null)
                    {
                        IPAddress address;
                        if (IPAddress.TryParse(config.Address,out address) && Permitted(address) &&
                            (IPAddress.IsLoopback(address) || Addresses().Contains(address)))
                        { Start(address,config.Port,config); Problem = null; Notify(); }
                    }
                }
                catch (Exception) { /* A missing interface or locked store is retried on the next tick. */ }
                ScheduleMaintenance();
            }
        }

        private DeviceConfig Copy()
        {
            var next = CloudJson.Read<DeviceConfig>(CloudJson.Write(config));
            next.Parcels.RemoveAll(p => p.Utc <= utc().AddHours(-24).Ticks);
            return next;
        }

        private void Notify()
        {
            if (!ui.HasShutdownStarted) ui.BeginInvoke(new Action(delegate { var c = Changed; if (c != null) c(this,EventArgs.Empty); }));
        }

        internal void Enable(IPAddress address, int port = DefaultPort)
        {
            if (!Permitted(address) || port < 0 || port > 65535) throw new ArgumentException("사설 네트워크 주소를 선택하세요.");
            lock (gate)
            {
                var next = Copy();
                if (String.IsNullOrEmpty(next.IdentityKey)) next.IdentityKey = DeviceSecrets.RandomToken();
                if (String.IsNullOrEmpty(next.Certificate)) next.Certificate = Convert.ToBase64String(CreateCertificate());
                next.Enabled = true; next.Address = address.ToString(); next.Port = port;
                StopTransport();
                try
                {
                    Start(address,port,next);
                    next.Port = Port;
                    Save(next);
                    pendingDisable = false; ScheduleMaintenance(); Problem = null;
                }
                catch { StopTransport(); throw; }
            }
            Notify();
        }
        private void Start(IPAddress address, int port, DeviceConfig saved)
        {
            var cert = new X509Certificate2(Convert.FromBase64String(saved.Certificate), (string)null,X509KeyStorageFlags.UserKeySet);
            var server = new TcpListener(address,port);
            try
            {
                server.ExclusiveAddressUse = true;
                server.Start(12);
                certificate = cert;
                pin = DeviceSecrets.Hash(cert.RawData);
                listener = server;
                data = new DeviceSyncData(planner,cloud,saved.IdentityKey);
                ThreadPool.QueueUserWorkItem(delegate { Accept(server); });
            }
            catch { server.Stop(); cert.Dispose(); throw; }
        }
        private void StopTransport()
        {
            grantHash = null;
            var previous = listener; listener = null;
            if (previous != null) previous.Stop();
            foreach (var client in clients.ToArray()) client.Close();
            clients.Clear();
            if (certificate != null) certificate.Dispose();
            certificate = null; data = null; pin = null;
        }
        internal void Disable()
        {
            lock (gate)
            {
                if (listener == null && !config.Enabled) return;
                StopTransport();
                pendingDisable = true;
                var next = Copy(); next.Enabled = false;
                Save(next); pendingDisable = false; ScheduleMaintenance(); Problem = null;
            }
            Notify();
        }
        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                if (maintenance != null) maintenance.Dispose();
                maintenance = null; StopTransport();
            }
            if (Object.ReferenceEquals(Current,this)) Current = null;
        }

        internal string NewLink()
        {
            lock (gate)
            {
                if (listener == null) throw new InvalidOperationException("기기 연결을 먼저 켜세요.");
                string code = DeviceSecrets.RandomToken();
                grantHash = DeviceSecrets.Hash(Encoding.UTF8.GetBytes(code));
                grantExpiry = utc().AddMinutes(5);
                return "ctrldesk://pair?host=" + config.Address + "&port=" + Port.ToString(CultureInfo.InvariantCulture) +
                    "&pin=" + pin + "&code=" + code;
            }
        }
        internal void CancelLink() { lock (gate) grantHash = null; }
        internal void RemovePeer(string id)
        {
            lock (gate)
            {
                var next = Copy(); next.Peers.RemoveAll(p => p.Id == id);
                next.Parcels.RemoveAll(p => p.Device == id); Save(next);
            }
            Notify();
        }

        private object Pair(DeviceRequest request)
        {
            string code = request.Field("code"), name = request.Field("name").Trim();
            if (name.Length == 0 || name.Length > 80 || name.Any(Char.IsControl) || code.Length > 100) throw new DeviceSyncError(400);
            if (grantHash == null || utc() >= grantExpiry ||
                !DeviceSecrets.Equal(grantHash,DeviceSecrets.Hash(Encoding.UTF8.GetBytes(code)))) throw new DeviceSyncError(403);
            if (config.Peers.Count >= 16) throw new DeviceSyncError(429);
            var next = Copy();
            var token = DeviceSecrets.RandomToken();
            next.Peers.Add(new DevicePeer { Id = Guid.NewGuid().ToString("N"), Name = name,
                TokenHash = DeviceSecrets.Hash(Encoding.UTF8.GetBytes(token)) });
            Save(next); grantHash = null; Notify();
            return new { token = token };
        }

        private object Handle(TcpListener server, DeviceRequest request)
        {
            // Connection changes, exports and mutations complete in order with all desktop planner edits.
            return ui.Invoke(new Func<object>(delegate {
                lock (gate)
                {
                    if (listener != server) throw new DeviceSyncError(503);
                    if (request.Method == "POST" && request.Path == "/v1/pair") return Pair(request);
                    if (String.IsNullOrEmpty(request.Bearer) || request.Bearer.Length != 43) throw new DeviceSyncError(401);
                    string digest = DeviceSecrets.Hash(Encoding.UTF8.GetBytes(request.Bearer));
                    var peer = config.Peers.FirstOrDefault(p => DeviceSecrets.Equal(p.TokenHash,digest));
                    if (peer == null) throw new DeviceSyncError(401);
                    if (request.Method == "GET" && request.Path == "/v1/agenda")
                    {
                        string from,to;
                        if (!request.Query.TryGetValue("from",out from) || !request.Query.TryGetValue("to",out to))
                            throw new DeviceSyncError(400);
                        return data.Snapshot(from,to);
                    }
                    if (request.Method == "PUT" && request.Path.StartsWith("/v1/tasks/",StringComparison.Ordinal))
                        data.SetTask(request.Path.Substring(10),request.Flag("done"),request.Field("stamp"));
                    else if (request.Method == "POST" && request.Path == "/v1/entries")
                        data.Capture(request.Field("id"),request.Field("day"),request.Field("title"),request.Field("start"),request.Field("kind"));
                    else if (request.Path == "/v1/handoffs" && request.Method == "GET")
                        return new { items = Parcels(peer.Id,true).Select(p => new { id=p.Id, text=p.Text,
                            createdUtc=new DateTime(p.Utc,DateTimeKind.Utc).ToString("o",CultureInfo.InvariantCulture) }).ToArray() };
                    else if (request.Path == "/v1/handoffs" && request.Method == "POST")
                        AddParcel(peer.Id,request.Field("id"),request.Field("text"),false);
                    else if (request.Path.StartsWith("/v1/handoffs/",StringComparison.Ordinal) && request.Method == "DELETE")
                        RemoveParcel(peer.Id,request.Path.Substring(13),true);
                    else throw new DeviceSyncError(404);
                    return new { ok = true };
                }
            }));
        }

        private static string ParcelId(string value)
        {
            Guid id;
            if (!Guid.TryParseExact(value,"D",out id) || id == Guid.Empty) throw new DeviceSyncError(400);
            return id.ToString("D");
        }
        private DeviceParcel[] Parcels(string device,bool toPhone)
        {
            return config.Parcels.Where(p => p.ToPhone == toPhone && p.Text != null && (device == null || p.Device == device) &&
                p.Utc > utc().AddHours(-24).Ticks).OrderByDescending(p => p.Utc).ToArray();
        }
        internal DeviceParcel[] Inbox() { lock (gate) return Parcels(null,false); }
        internal void SendText(string device,string text)
        {
            lock (gate)
            {
                if (listener == null || !config.Peers.Any(p => p.Id == device)) throw new InvalidOperationException("연결된 기기를 선택하세요.");
                AddParcel(device,Guid.NewGuid().ToString("D"),text,true);
            }
        }
        internal void DismissText(string device, string id) { lock (gate) RemoveParcel(device,id,false); }
        private void AddParcel(string device,string id,string text,bool toPhone)
        {
            id = ParcelId(id);
            if (String.IsNullOrWhiteSpace(text) || text.Length > 4000 ||
                text.Any(c => Char.IsControl(c) && c != '\n' && c != '\r' && c != '\t')) throw new DeviceSyncError(400);
            var next = Copy();
            var digest = DeviceSecrets.Hash(Encoding.UTF8.GetBytes(text));
            var same = next.Parcels.FirstOrDefault(p => p.Device == device && p.ToPhone == toPhone && p.Id == id);
            if (same != null)
            {
                if (same.Receipt != digest) throw new DeviceSyncError(409);
                return;
            }
            if (next.Parcels.Count(p => p.Device == device && p.ToPhone == toPhone && p.Text != null) >= 32 ||
                next.Parcels.Count(p => p.Device == device && p.ToPhone == toPhone) >= 256) throw new DeviceSyncError(429);
            next.Parcels.Add(new DeviceParcel { Id = id, Device = device, Text = text, ToPhone = toPhone, Utc = utc().Ticks, Receipt=digest });
            Save(next); Notify();
        }
        private void RemoveParcel(string device,string id,bool toPhone)
        {
            id = ParcelId(id);
            var next = Copy();
            var item = next.Parcels.FirstOrDefault(p => p.Device == device && p.Id == id && p.ToPhone == toPhone && p.Text != null);
            if (item == null) return;
            item.Text = null; // A retry during the receipt lifetime must not re-deliver a dismissed note.
            Save(next); Notify();
        }
    }
}
