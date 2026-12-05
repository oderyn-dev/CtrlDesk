using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

namespace CtrlDesk
{
    internal sealed partial class DeviceSyncService
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false,true);

        private void Accept(TcpListener server)
        {
            while (true)
            {
                TcpClient client;
                try { client = server.AcceptTcpClient(); }
                catch (SocketException) { ListenerStopped(server); return; }
                catch (ObjectDisposedException) { ListenerStopped(server); return; }
                catch (InvalidOperationException) { ListenerStopped(server); return; }
                lock (gate)
                {
                    if (listener != server || clients.Count >= 8) { client.Close(); continue; }
                    clients.Add(client);
                    var cert = certificate;
                    ThreadPool.QueueUserWorkItem(delegate { Serve(server,client,cert); });
                }
            }
        }

        private void ListenerStopped(TcpListener server)
        {
            lock (gate)
            {
                if (listener != server) return;
                StopTransport();
                Problem = "선택한 네트워크에 다시 연결하고 있습니다.";
                Notify();
            }
        }

        private void Serve(TcpListener server,TcpClient client,X509Certificate2 cert)
        {
            try
            {
                using (client)
                using (var deadline = new Timer(delegate { client.Close(); },null,25000,Timeout.Infinite))
                {
                    client.ReceiveTimeout = 10000;
                    client.SendTimeout = 10000;
                    using (var tls = new SslStream(client.GetStream(),false))
                    {
                        tls.AuthenticateAsServer(cert,false,SslProtocols.Tls12,false);
                        object reply;
                        int status;
                        try
                        {
                            var request = ReadRequest(tls);
                            reply = Handle(server,request);
                            status = 200;
                        }
                        catch (Exception ex)
                        {
                            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
                            var invalid = ex as DeviceSyncError;
                            status = invalid != null ? invalid.Status : ex is PlannerInputException ? 409 : 503;
                            reply = new { error = StatusText(status) };
                        }
                        var payload = StrictUtf8.GetBytes(CloudJson.Write(reply));
                        var header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " " + StatusText(status) + "\r\n" +
                            "Content-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\nConnection: close\r\n" +
                            "X-Content-Type-Options: nosniff\r\nContent-Length: " + payload.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n");
                        tls.Write(header,0,header.Length);
                        tls.Write(payload,0,payload.Length);
                        tls.Flush();
                    }
                }
            }
            catch (Exception) { /* The peer may disconnect during the handshake, timeout or response. */ }
            finally { lock (gate) clients.Remove(client); }
        }

        private static string StatusText(int status)
        {
            switch (status)
            {
                case 200: return "OK";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 409: return "Conflict";
                case 413: return "Content Too Large";
                case 415: return "Unsupported Media Type";
                case 429: return "Too Many Requests";
                default: return "Service Unavailable";
            }
        }

        private static DeviceRequest ReadRequest(Stream stream)
        {
            var buffer = new List<byte>();
            while (true)
            {
                int value = stream.ReadByte();
                if (value < 0 || buffer.Count >= 8192 || value >= 127 || (value < 32 && value != 13 && value != 10 && value != 9))
                    throw new DeviceSyncError(400);
                buffer.Add((byte)value);
                int length = buffer.Count;
                if (length >= 4 && buffer[length-4] == 13 && buffer[length-3] == 10 && buffer[length-2] == 13 && buffer[length-1] == 10) break;
            }
            var lines = Encoding.ASCII.GetString(buffer.ToArray()).Split(new[]{"\r\n"},StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length != 3 || first[2] != "HTTP/1.1" || !first[1].StartsWith("/v1/",StringComparison.Ordinal) ||
                first[1].Length > 1024) throw new DeviceSyncError(400);
            var parts = first[1].Split('?');
            if (parts.Length > 2) throw new DeviceSyncError(400);
            var request = new DeviceRequest { Method = first[0], Path = parts[0],
                Query = new Dictionary<string,string>(StringComparer.Ordinal) };
            if (parts.Length == 2)
                foreach (var pair in parts[1].Split('&'))
                {
                    var kv = pair.Split('=');
                    if (kv.Length != 2 || request.Query.ContainsKey(kv[0])) throw new DeviceSyncError(400);
                    request.Query.Add(kv[0],kv[1]);
                }
            var headers = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length-2; i++)
            {
                int split = lines[i].IndexOf(':');
                if (split < 1 || Char.IsWhiteSpace(lines[i][0])) throw new DeviceSyncError(400);
                var name = lines[i].Substring(0,split);
                if (headers.ContainsKey(name)) throw new DeviceSyncError(400);
                headers.Add(name,lines[i].Substring(split+1).Trim());
            }
            string auth;
            if (headers.TryGetValue("Authorization",out auth) && auth.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase))
                request.Bearer = auth.Substring(7);
            string contentLength,contentType;
            int bytes = 0;
            if (headers.ContainsKey("Transfer-Encoding") || headers.TryGetValue("Content-Length",out contentLength) &&
                (!Int32.TryParse(contentLength,NumberStyles.None,CultureInfo.InvariantCulture,out bytes) || bytes < 0)) throw new DeviceSyncError(400);
            if (bytes > 32768) throw new DeviceSyncError(413);
            if (request.Method != "POST" && request.Method != "PUT")
            {
                if (bytes != 0) throw new DeviceSyncError(400);
                return request;
            }
            if (!headers.TryGetValue("Content-Type",out contentType) ||
                !String.Equals(contentType.Split(';')[0].Trim(),"application/json",StringComparison.OrdinalIgnoreCase)) throw new DeviceSyncError(415);
            if (bytes == 0) throw new DeviceSyncError(400);
            if (headers.ContainsKey("Expect"))
            {
                if (!String.Equals(headers["Expect"],"100-continue",StringComparison.OrdinalIgnoreCase)) throw new DeviceSyncError(400);
                var ready = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                stream.Write(ready,0,ready.Length);
                stream.Flush();
            }
            var content = new byte[bytes];
            for (int offset=0; offset < bytes;)
            {
                var read = stream.Read(content,offset,bytes-offset);
                if (read == 0) throw new DeviceSyncError(400);
                offset += read;
            }
            try
            {
                request.Body = CloudJson.Read<Dictionary<string,object>>(StrictUtf8.GetString(content));
                if (request.Body == null) throw new InvalidDataException();
            }
            catch (Exception) { throw new DeviceSyncError(400); }
            return request;
        }
    }
}
