using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace WorkCalendar
{
    internal sealed class DesktopOAuth
    {
        internal const string GoogleScope = "https://www.googleapis.com/auth/calendar.events.readonly https://www.googleapis.com/auth/calendar.calendarlist.readonly";
        private const string GoogleAuthorize = "https://accounts.google.com/o/oauth2/v2/auth";
        private readonly HttpClient http;

        internal DesktopOAuth(HttpClient http) { this.http = http; }

        internal async Task<CloudSession> SignIn(CloudCredentials credentials, CancellationToken cancel)
        {
            var verifier = RandomText();
            var state = RandomText();
            string challenge;
            using (var sha = SHA256.Create())
                challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            using (var callback = new OAuthCallback())
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(TimeSpan.FromMinutes(4));
                var parameters = new Dictionary<string, string>
                {
                    { "client_id", credentials.ClientId }, { "redirect_uri", callback.Redirect },
                    { "response_type", "code" }, { "scope", GoogleScope }, { "state", state },
                    { "code_challenge", challenge }, { "code_challenge_method", "S256" },
                    { "access_type", "offline" }, { "prompt", "consent" }
                };
                Process.Start(new ProcessStartInfo(GoogleAuthorize + "?" + Query(parameters)) { UseShellExecute = true });
                string code;
                try
                {
                    code = await callback.ReceiveCode(state, deadline.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new CloudRequestException("로그인 시간이 지났어요. 연결을 다시 시작하세요.");
                }

                var fields = new Dictionary<string, string>
                {
                    { "grant_type", "authorization_code" }, { "code", code },
                    { "redirect_uri", callback.Redirect }, { "code_verifier", verifier }
                };
                return await Exchange(credentials, fields, null, cancel).ConfigureAwait(false);
            }
        }

        internal Task<CloudSession> Refresh(CloudCredentials credentials, CancellationToken cancel)
        {
            var refresh = credentials.Session == null ? null : credentials.Session.RefreshToken;
            if (String.IsNullOrEmpty(refresh))
                throw new CloudRequestException("계정 연결을 다시 완료하세요.");
            return Exchange(credentials, new Dictionary<string, string>
            {
                { "grant_type", "refresh_token" }, { "refresh_token", refresh }
            }, refresh, cancel);
        }

        private async Task<CloudSession> Exchange(CloudCredentials credentials,
            Dictionary<string, string> fields, string previousRefresh, CancellationToken cancel)
        {
            fields.Add("client_id", credentials.ClientId);
            if (!String.IsNullOrEmpty(credentials.ClientSecret))
                fields.Add("client_secret", credentials.ClientSecret);
            const string endpoint = "https://oauth2.googleapis.com/token";
            using (var content = new FormUrlEncodedContent(fields))
            using (var response = await http.PostAsync(endpoint, content, cancel).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    if (response.StatusCode == HttpStatusCode.BadRequest || response.StatusCode == HttpStatusCode.Unauthorized)
                        throw new CloudRequestException("앱 등록 정보와 계정 권한을 확인한 뒤 다시 연결하세요.");
                    throw new CloudRequestException(response.StatusCode);
                }
                var token = CloudJson.Read<TokenResult>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                if (token == null || String.IsNullOrEmpty(token.access_token))
                    throw new CloudRequestException("계정 인증 응답을 확인하지 못했어요.");
                return new CloudSession
                {
                    AccessToken = token.access_token,
                    RefreshToken = String.IsNullOrEmpty(token.refresh_token) ? previousRefresh : token.refresh_token,
                    ExpiresUtc = DateTime.UtcNow.AddSeconds(token.expires_in > 0 ? token.expires_in : 3600)
                };
            }
        }

        private static string Query(Dictionary<string, string> parameters)
        {
            return String.Join("&", parameters.Select(field => CloudApi.Escape(field.Key) + "=" + CloudApi.Escape(field.Value)));
        }

        private static string RandomText()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create())
                random.GetBytes(bytes);
            return Base64Url(bytes);
        }

        private static string Base64Url(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public sealed class TokenResult
        {
            public string access_token { get; set; }
            public string refresh_token { get; set; }
            public int expires_in { get; set; }
        }
    }

    internal sealed class OAuthCallback : IDisposable
    {
        private readonly TcpListener listener;
        internal string Redirect { get; private set; }

        internal OAuthCallback()
        {
            listener = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
            try { listener.Start(3); }
            catch { listener.Stop(); throw; }
            Redirect = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";
        }

        internal async Task<string> ReceiveCode(string expectedState, CancellationToken cancel)
        {
            using (cancel.Register(Dispose))
            {
                try
                {
                    while (true)
                    {
                        using (var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false))
                        {
                            using (var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                            {
                                requestTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                                using (requestTimeout.Token.Register(client.Close))
                                {
                                    try
                                    {
                                        var result = await ReadResponse(client, expectedState, requestTimeout.Token).ConfigureAwait(false);
                                        if (result != null) return result;
                                    }
                                    catch (IOException) { cancel.ThrowIfCancellationRequested(); }
                                    catch (ObjectDisposedException) { cancel.ThrowIfCancellationRequested(); }
                                    catch (OperationCanceledException) { cancel.ThrowIfCancellationRequested(); }
                                }
                            }
                        }
                        cancel.ThrowIfCancellationRequested();
                    }
                }
                catch (SocketException) { cancel.ThrowIfCancellationRequested(); throw; }
                catch (ObjectDisposedException) { cancel.ThrowIfCancellationRequested(); throw; }
                finally { Dispose(); }
            }
        }

        private static async Task<string> ReadResponse(TcpClient client, string expectedState, CancellationToken cancel)
        {
            var bytes = new byte[8192];
            var length = 0;
            var request = "";
            using (var stream = client.GetStream())
            {
                while (length < bytes.Length && !request.Contains("\r\n\r\n"))
                {
                    var received = await stream.ReadAsync(bytes, length, bytes.Length - length, cancel).ConfigureAwait(false);
                    if (received == 0) break;
                    length += received;
                    request = Encoding.ASCII.GetString(bytes, 0, length);
                }
                var line = request.Split(new[] { "\r\n" }, 2, StringSplitOptions.None)[0].Split(' ');
                var query = line.Length == 3 && line[0] == "GET" && line[1].StartsWith("/?", StringComparison.Ordinal)
                    ? HttpUtility.ParseQueryString(line[1].Substring(2)) : null;
                var trusted = query != null && String.Equals(query["state"], expectedState, StringComparison.Ordinal);
                var code = trusted ? query["code"] : null;
                var rejected = trusted && !String.IsNullOrEmpty(query["error"]);
                var body = Encoding.UTF8.GetBytes(trusted
                    ? "응답을 받았어요. 업무 달력에서 연결 결과를 확인하세요."
                    : "유효한 로그인 응답이 아닙니다.");
                var header = Encoding.ASCII.GetBytes((trusted ? "HTTP/1.1 200 OK" : "HTTP/1.1 400 Bad Request") +
                    "\r\nContent-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer" +
                    "\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n");
                await stream.WriteAsync(header, 0, header.Length, cancel).ConfigureAwait(false);
                await stream.WriteAsync(body, 0, body.Length, cancel).ConfigureAwait(false);
                if (rejected) throw new CloudRequestException("로그인이 취소됐거나 계정 권한 승인이 필요해요.");
                return String.IsNullOrEmpty(code) ? null : code;
            }
        }

        public void Dispose()
        {
            listener.Stop();
        }
    }
}
